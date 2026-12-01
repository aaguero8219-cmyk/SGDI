using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Sgdi.Api.Funciones;
using Sgdi.Api.Web;
using Sgdi.Dominio.Comun;
using Sgdi.Infraestructura;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Seguridad;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// Archivos grandes: el límite real por archivo es un parámetro (almacenamiento.tamano_maximo_mb).
const long LimiteCuerpo = 2L * 1024 * 1024 * 1024;
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = LimiteCuerpo);
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MultipartBodyLengthLimit = LimiteCuerpo);

// ── Configuración obligatoria ─────────────────────────────────────────────
var jwt = config.GetSection("Jwt").Get<OpcionesJwt>() ?? new OpcionesJwt();
if (string.IsNullOrWhiteSpace(jwt.Clave) || System.Text.Encoding.UTF8.GetByteCount(jwt.Clave) < 32)
{
    if (!builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Pruebas"))
        throw new InvalidOperationException("Jwt:Clave debe tener al menos 32 bytes (configúrela por variable de entorno o secreto).");
    // Solo en desarrollo: clave efímera (las sesiones se pierden al reiniciar).
    jwt.Clave = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48));
}
builder.Services.AddSingleton(jwt);

// ── Servicios ─────────────────────────────────────────────────────────────
builder.Services.AgregarInfraestructura(config);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ContextoUsuarioHttp>();
builder.Services.AddScoped<IContextoUsuario>(sp => sp.GetRequiredService<ContextoUsuarioHttp>());
builder.Services.AddScoped<ServicioTokens>();

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
});
builder.Services.AddValidation();
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = c =>
    c.ProblemDetails.Extensions["correlacion"] = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? c.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<ManejadorErrores>();
builder.Services.AddOpenApi();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = jwt.Emisor,
        ValidAudience = jwt.Audiencia,
        IssuerSigningKey = jwt.Llave(),
        ValidateIssuerSigningKey = true,
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = "unique_name",
    };
    o.Events = new JwtBearerEvents
    {
        // El token por sí solo no basta: la cuenta debe seguir activa, con el mismo sello y la sesión abierta.
        OnTokenValidated = async ctx =>
        {
            var permisos = ctx.HttpContext.RequestServices.GetRequiredService<ServicioPermisos>();
            var id = ctx.Principal?.UsuarioId();
            var sid = ctx.Principal?.SesionId();
            if (id is null || sid is null) { ctx.Fail("Token incompleto."); return; }
            var estado = await permisos.EstadoAsync(id.Value);
            var sello = ctx.Principal!.FindFirst(Reclamos.Sello)?.Value;
            if (!estado.Activo || sello != estado.Sello.ToString(System.Globalization.CultureInfo.InvariantCulture)) { ctx.Fail("Credenciales revocadas."); return; }
            if (!await permisos.SesionActivaAsync(sid.Value)) ctx.Fail("Sesión cerrada.");
        },
    };
});
builder.Services.AddSingleton<IAuthorizationPolicyProvider, ProveedorPoliticasPermiso>();
builder.Services.AddScoped<IAuthorizationHandler, ManejadorPermiso>();
builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationMiddlewareResultHandler, ResultadoAutorizacionAuditado>();
builder.Services.AddAuthorization();
builder.Services.AddHttpClient("oidc", c => c.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddScoped<ServicioIndice>();
builder.Services.AddHttpClient<Sgdi.Infraestructura.FirmaDigital.ClienteFirmaDigital>(c =>
{
    if (Uri.TryCreate(config["FirmaDigital:Servicio"], UriKind.Absolute, out var u)) c.BaseAddress = u;
    c.DefaultRequestHeaders.Add("X-Clave-Servicio", config["FirmaDigital:Clave"] ?? "");
    // La firma B-LTA consulta revocación y pide sellos de tiempo: puede tardar.
    c.Timeout = TimeSpan.FromSeconds(config.GetValue("FirmaDigital:SegundosEspera", 120));
});

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "anonimo",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("Seguridad:LimiteIngresosPorMinuto", 20), Window = TimeSpan.FromMinutes(1) }));
    // Agente de firma y consulta del ingreso con firma: el navegador consulta cada pocos segundos mientras espera.
    o.AddPolicy("agente", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "anonimo",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("Seguridad:LimiteAgentePorMinuto", 120), Window = TimeSpan.FromMinutes(1) }));
});

var origenes = config.GetSection("Cors:Origenes").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
{
    if (origenes.Length > 0) p.WithOrigins(origenes).AllowAnyHeader().AllowAnyMethod().AllowCredentials();
}));

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

builder.Services.AddHealthChecks().AddDbContextCheck<SgdiDbContext>("base-de-datos");

var app = builder.Build();

// ── Base de datos y datos base ────────────────────────────────────────────
if (config.GetValue("Datos:MigrarAlIniciar", false))
{
    await using var alcance = app.Services.CreateAsyncScope();
    var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
    if (db.Database.IsRelational()) await db.Database.MigrateAsync();
    else await db.Database.EnsureCreatedAsync();
    await alcance.ServiceProvider.GetRequiredService<Semilla>().EjecutarAsync();
}

// ── Canalización HTTP ─────────────────────────────────────────────────────
app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.Use(async (http, siguiente) =>
{
    var h = http.Response.Headers;
    h.XContentTypeOptions = "nosniff";
    h.XFrameOptions = "DENY";
    h["Referrer-Policy"] = "no-referrer";
    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    h["Cross-Origin-Opener-Policy"] = "same-origin";
    if (http.Request.Path.StartsWithSegments("/api")) h.CacheControl = "no-store";
    h["X-Correlacion"] = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? http.TraceIdentifier;
    await siguiente();
});
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment()) app.MapOpenApi();
app.MapHealthChecks("/salud").AllowAnonymous();

Autenticacion.Mapear(app);
Perfil.Mapear(app);
Usuarios.Mapear(app);
Roles.Mapear(app);
Parametrizacion.Mapear(app);
BitacoraApi.Mapear(app);
Expedientes.Mapear(app);
Documentos.Mapear(app);
Clasificacion.Mapear(app);
Disposicion.Mapear(app);
Prestamos.Mapear(app);
RecepcionDistribucion.Mapear(app);
Redaccion.Mapear(app);
Firmas.Mapear(app);
BusquedaReportes.Mapear(app);
NotificacionesApi.Mapear(app);
Oidc.Mapear(app);
Accesos.Mapear(app);
IndiceExpediente.Mapear(app);
ArchivoFisico.Mapear(app);
Digitalizacion.Mapear(app);
FirmaDigitalApi.Mapear(app);
Publico.Mapear(app);

app.Run();

public partial class Program;
