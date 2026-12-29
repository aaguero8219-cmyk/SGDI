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
using Sgdi.Api.Funciones.Acuerdos;
using Sgdi.Infraestructura;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Seguridad;

var builder = WebApplication.CreateBuilder(args);
// QuestPDF (licencia Community) para todo el proceso; antes dependía de qué generador de PDF se usara primero.
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
var config = builder.Configuration;

// Archivos grandes: el límite real por archivo es un parámetro (almacenamiento.tamano_maximo_mb).
const long LimiteCuerpo = 2L * 1024 * 1024 * 1024;
builder.WebHost.ConfigureKestrel(k => { k.Limits.MaxRequestBodySize = LimiteCuerpo; k.AddServerHeader = false; });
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
builder.Services.AddSingleton<AlertasBusqueda>();
builder.Services.AddSingleton<Sgdi.Api.Funciones.Acuerdos.ProcesadorTranscripciones>();
if (config.GetValue("Transcripcion:Procesar", true)) builder.Services.AddHostedService(sp => sp.GetRequiredService<Sgdi.Api.Funciones.Acuerdos.ProcesadorTranscripciones>());
builder.Services.AddSingleton<Sgdi.Api.Funciones.ProcesadorActasReunion>();
if (config.GetValue("Transcripcion:Procesar", true)) builder.Services.AddHostedService(sp => sp.GetRequiredService<Sgdi.Api.Funciones.ProcesadorActasReunion>());
builder.Services.AddSingleton<Sgdi.Api.Funciones.Acuerdos.VerificadorLibrosActas>();
if (config.GetValue("Actas:VerificarLibros", true)) builder.Services.AddHostedService(sp => sp.GetRequiredService<Sgdi.Api.Funciones.Acuerdos.VerificadorLibrosActas>());
if (config.GetValue("Alertas:Busquedas", true)) builder.Services.AddHostedService(sp => sp.GetRequiredService<AlertasBusqueda>());
if (config.GetValue("Migracion:Continua", true)) builder.Services.AddHostedService<Sgdi.Api.Funciones.ServicioMigracionContinua>();
if (config.GetValue("Rubrica:Vigilar", true)) builder.Services.AddHostedService<Sgdi.Api.Funciones.VigilanciaRubrica>();
builder.Services.AddSingleton<Sgdi.Api.Funciones.MonitorPeticiones>();
if (config.GetValue("Salud:Vigilar", true)) builder.Services.AddHostedService<Sgdi.Api.Funciones.VigilanciaSgdi>();
builder.Services.AddHostedService<Sgdi.Api.Funciones.PruebaRestauracion>();
builder.Services.AddHostedService<Sgdi.Api.Funciones.RecordatoriosFirma>();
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
// Documento OpenAPI propio de la API de acuerdos (HU-30), para sistemas externos (actas, sitio web, ERP). Se sirve también en producción,
// solo con sesión o clave de API; la autorización de cada operación es la misma que para las personas.
builder.Services.AddOpenApi("acuerdos", o =>
{
    o.ShouldInclude = d => d.RelativePath is { } r
        && (r.StartsWith("api/acuerdos", StringComparison.Ordinal) || r.StartsWith("api/mis-acuerdos", StringComparison.Ordinal) || r.StartsWith("api/publico/acuerdos", StringComparison.Ordinal)
            || r.StartsWith("api/actas/importaciones", StringComparison.Ordinal));
    o.AddDocumentTransformer((doc, _, _) =>
    {
        doc.Info.Title = "SGDI · API de control de acuerdos";
        doc.Info.Version = "1";
        doc.Info.Description = "Consulta, registro y seguimiento de acuerdos de órganos colegiados. Autenticación: X-Api-Key: sgdi_… o Authorization: Bearer sgdi_… "
            + "(clave de un sistema conectado). Se aplican los mismos permisos y el mismo ámbito por órgano que a las personas.";
        // Esquemas de seguridad declarados, para que Swagger UI, Postman y los generadores de clientes ofrezcan dónde poner la clave.
        doc.Components ??= new Microsoft.OpenApi.OpenApiComponents();
        doc.Components.SecuritySchemes ??= new Dictionary<string, Microsoft.OpenApi.IOpenApiSecurityScheme>();
        doc.Components.SecuritySchemes["ClaveApi"] = new Microsoft.OpenApi.OpenApiSecurityScheme
        {
            Type = Microsoft.OpenApi.SecuritySchemeType.ApiKey, In = Microsoft.OpenApi.ParameterLocation.Header, Name = "X-Api-Key",
            Description = "Clave de un sistema conectado (sgdi_…), emitida en Sistemas conectados.",
        };
        doc.Components.SecuritySchemes["Portador"] = new Microsoft.OpenApi.OpenApiSecurityScheme
        {
            Type = Microsoft.OpenApi.SecuritySchemeType.Http, Scheme = "bearer",
            Description = "La misma clave sgdi_… en Authorization: Bearer, o el token de sesión de una persona.",
        };
        doc.Security ??= [];
        doc.Security.Add(new Microsoft.OpenApi.OpenApiSecurityRequirement { [new Microsoft.OpenApi.OpenApiSecuritySchemeReference("ClaveApi", doc)] = [] });
        doc.Security.Add(new Microsoft.OpenApi.OpenApiSecurityRequirement { [new Microsoft.OpenApi.OpenApiSecuritySchemeReference("Portador", doc)] = [] });
        return Task.CompletedTask;
    });
    // El portal público de transparencia no pide credenciales.
    o.AddOperationTransformer((op, ctx, _) =>
    {
        if (ctx.Description.RelativePath?.StartsWith("api/publico/", StringComparison.Ordinal) == true) op.Security = [];
        return Task.CompletedTask;
    });
});

// Esquema compuesto: claves de API de sistemas conectados (sgdi_…) o el token de sesión de las personas.
builder.Services.AddAuthentication(o => { o.DefaultScheme = "Sgdi"; o.DefaultChallengeScheme = "Sgdi"; })
    .AddPolicyScheme("Sgdi", "Sesión o clave de API", p => p.ForwardDefaultSelector = ctx =>
        AutenticacionClaveApi.ClaveDe(ctx.Request) is null ? JwtBearerDefaults.AuthenticationScheme : AutenticacionClaveApi.Esquema)
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, AutenticacionClaveApi>(AutenticacionClaveApi.Esquema, null)
    .AddJwtBearer(o =>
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
            if (!await permisos.SesionActivaAsync(sid.Value)) { ctx.Fail("Sesión cerrada."); return; }
            // Obligaciones pendientes (contraseña temporal o vencida, MFA exigido): se anotan y las aplica el filtro de abajo.
            var parametros = ctx.HttpContext.RequestServices.GetRequiredService<Sgdi.Infraestructura.Parametrizacion.IServicioParametros>();
            var vigencia = await parametros.EnteroAsync(Sgdi.Infraestructura.Parametrizacion.ClavesParametro.VigenciaContrasenaDias, 0);
            var vencida = vigencia > 0 && estado.ContrasenaCambiadaEn is { } c && c.AddDays(vigencia) < DateTimeOffset.UtcNow;
            if (estado.DebeCambiarContrasena || vencida) ctx.HttpContext.Items[ObligacionPendiente.Llave] = "contrasena";
            else if (!estado.MfaActivo && await parametros.BooleanoAsync(Sgdi.Infraestructura.Parametrizacion.ClavesParametro.MfaObligatorio, false))
                ctx.HttpContext.Items[ObligacionPendiente.Llave] = "mfa";
        },
    };
})
    // Portal ciudadano: misma firma, otra audiencia. Un token ciudadano no pasa la validación interna (ni al revés).
    .AddJwtBearer(Sgdi.Api.Funciones.PortalCiudadanoApi.Esquema, o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = jwt.Emisor,
        ValidAudience = Sgdi.Api.Funciones.PortalCiudadanoApi.Audiencia(jwt),
        IssuerSigningKey = jwt.Llave(),
        ValidateIssuerSigningKey = true,
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = "unique_name",
    };
    o.Events = new JwtBearerEvents { OnTokenValidated = Sgdi.Api.Funciones.PortalCiudadanoApi.ValidarAsync };
});
builder.Services.AddSingleton<IAuthorizationPolicyProvider, ProveedorPoliticasPermiso>();
builder.Services.AddScoped<IAuthorizationHandler, ManejadorPermiso>();
builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationMiddlewareResultHandler, ResultadoAutorizacionAuditado>();
// Red de seguridad: una ruta nueva que olvide declarar su permiso exige al menos una sesión (las públicas llevan AllowAnonymous).
builder.Services.AddAuthorization(o => o.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
builder.Services.AddHttpClient("oidc", c => c.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddHttpClient("registros", c => c.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddScoped<ServicioIndice>();
builder.Services.AddScoped<CopiaAutenticaDigital>();
builder.Services.AddScoped<ServicioAcuerdos>();
builder.Services.AddScoped<ServicioActas>();
builder.Services.AddScoped<ServicioMigracion>();
builder.Services.AddScoped<Sgdi.Infraestructura.Archivo.ServicioProductor>();
builder.Services.AddScoped<ConfirmacionReforzada>();
// La firma B-LTA consulta revocación y pide sellos de tiempo: puede tardar. URL y clave se leen en cada solicitud.
builder.Services.AddHttpClient<Sgdi.Infraestructura.FirmaDigital.ClienteFirmaDigital>(c => c.Timeout = TimeSpan.FromSeconds(config.GetValue("FirmaDigital:SegundosEspera", 120)))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });

// Ajustes de integraciones guardados desde la pantalla: van al final para ganar a archivos y variables de entorno.
var fuenteAjustes = new Sgdi.Infraestructura.Integraciones.FuenteAjustesBd();
config.Sources.Add(fuenteAjustes);
builder.Services.AddSingleton(fuenteAjustes);
builder.Services.AddScoped<Sgdi.Infraestructura.Integraciones.ServicioAjustes>();

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Cada sistema conectado tiene su cupo (por prefijo de clave); las personas no pasan por este límite global.
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http => AutenticacionClaveApi.ClaveDe(http.Request) is { } k
        ? RateLimitPartition.GetFixedWindowLimiter("api:" + (Sgdi.Infraestructura.Integraciones.ClavesApi.PrefijoDe(k) ?? "invalida"),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("Seguridad:LimiteApiPorMinuto", 600), Window = TimeSpan.FromMinutes(1) })
        : RateLimitPartition.GetNoLimiter("persona"));
    o.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "anonimo",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("Seguridad:LimiteIngresosPorMinuto", 20), Window = TimeSpan.FromMinutes(1) }));
    // Consultas públicas (verificación de documentos, archivo histórico): cupo propio para no gastar el del ingreso.
    o.AddPolicy("publico", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "anonimo",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("Seguridad:LimitePublicoPorMinuto", 60), Window = TimeSpan.FromMinutes(1) }));
    // Agente de firma y consulta del ingreso con firma: el navegador consulta cada pocos segundos mientras espera.
    o.AddPolicy("agente", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "anonimo",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("Seguridad:LimiteAgentePorMinuto", 120), Window = TimeSpan.FromMinutes(1) }));
    // Chat de ayuda del portal (anónimo): cupo propio por dirección IP, cada pregunta puede llamar a la IA.
    o.AddPolicy("ayuda-portal", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "anonimo",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("Seguridad:LimiteAyudaPortalPorMinuto", 8), Window = TimeSpan.FromMinutes(1) }));
    // Asistente del manual: cupo de preguntas por dirección IP (cada una puede llamar a la IA).
    o.AddPolicy("manual", http => RateLimitPartition.GetFixedWindowLimiter(
        (http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier) ?? http.User.FindFirst("sub"))?.Value ?? http.Connection.RemoteIpAddress?.ToString() ?? "anonimo",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("Seguridad:LimitePreguntasManualPorMinuto", 15), Window = TimeSpan.FromMinutes(1) }));
});

var origenes = config.GetSection("Cors:Origenes").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
{
    if (origenes.Length > 0) p.WithOrigins(origenes).AllowAnyHeader().AllowAnyMethod().AllowCredentials();
}));

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // Solo se aceptan X-Forwarded-* de proxies en la red privada o local (nginx/Caddy del despliegue); un cliente
    // que llegara directo no puede falsear su IP para evadir los límites de intentos ni la lista de IP de las claves de API.
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
    foreach (var red in "10.0.0.0/8 172.16.0.0/12 192.168.0.0/16 127.0.0.0/8 ::1/128 fc00::/7".Split(' '))
        o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(red));
});

builder.Services.AddHealthChecks().AddDbContextCheck<SgdiDbContext>("base-de-datos");

// HSTS de un año (el valor por omisión es 30 días).
builder.Services.AddHsts(o => o.MaxAge = TimeSpan.FromDays(365));

var app = builder.Build();

// ── Base de datos y datos base ────────────────────────────────────────────
// Modo demo (Demo:Activo): siempre prepara la base y, después de la semilla normal, carga los datos ficticios.
var modoDemo = config.GetValue("Demo:Activo", false);
if (config.GetValue("Datos:MigrarAlIniciar", false) || modoDemo)
{
    await using var alcance = app.Services.CreateAsyncScope();
    var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
    if (modoDemo && config.GetValue("Demo:ReiniciarAlIniciar", false))
    {
        // Solo en modo demo: la instancia pública vuelve a su estado inicial en cada arranque.
        app.Logger.LogWarning("Modo demo: se borra y se recrea la base de datos (Demo:ReiniciarAlIniciar).");
        await db.Database.EnsureDeletedAsync();
    }
    if (db.Database.IsRelational()) await db.Database.MigrateAsync();
    else await db.Database.EnsureCreatedAsync();
    await alcance.ServiceProvider.GetRequiredService<Semilla>().EjecutarAsync();
    if (modoDemo) await alcance.ServiceProvider.GetRequiredService<SemillaDemo>().EjecutarAsync();
}
// Ajustes de integración guardados desde la pantalla (si la base no está lista, rige la configuración del servidor).
try { await Sgdi.Infraestructura.Integraciones.ServicioAjustes.CargarAsync(app.Services); }
catch (Exception ex) when (ex is not OperationCanceledException) { app.Logger.LogWarning(ex, "No se pudieron cargar los ajustes de integración guardados en la base."); }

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
    h["Permissions-Policy"] = "camera=(), microphone=(self), geolocation=()";
    h["Cross-Origin-Opener-Policy"] = "same-origin";
    if (http.Request.Path.StartsWithSegments("/api")) h.CacheControl = "no-store";
    h["X-Correlacion"] = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? http.TraceIdentifier;
    await siguiente();
});
// Vigilancia: cuánto tarda cada petición a /api y si terminó en error del servidor (VigilanciaSgdi lo revisa cada 10 min).
var monitorPeticiones = app.Services.GetRequiredService<Sgdi.Api.Funciones.MonitorPeticiones>();
app.Use(async (http, siguiente) =>
{
    if (!Sgdi.Api.Funciones.MonitorPeticiones.Cuenta(http.Request.Path)) { await siguiente(); return; }
    var cronometro = System.Diagnostics.Stopwatch.StartNew();
    var fallo = false;
    try { await siguiente(); }
    catch { fallo = true; throw; }
    finally { monitorPeticiones.Anotar(cronometro.ElapsedMilliseconds, fallo || http.Response.StatusCode >= 500); }
});
app.UseCors();
app.UseRateLimiter();
// CMIS: los clientes esperan el desafío Basic (la contraseña es la clave de API del sistema).
app.Use(async (ctx, siguiente) =>
{
    if (ctx.Request.Path.StartsWithSegments("/cmis"))
        ctx.Response.OnStarting(() =>
        {
            if (ctx.Response.StatusCode == StatusCodes.Status401Unauthorized) ctx.Response.Headers.Append("WWW-Authenticate", "Basic realm=\"SGDI CMIS\"");
            return Task.CompletedTask;
        });
    await siguiente();
});
// Exportaciones: con ?hoja=xlsx el CSV de cualquier endpoint sale como hoja de Excel.
app.Use(HojaExcel.Middleware);
app.UseAuthentication();
// Con una obligación pendiente la sesión solo sirve para cumplirla: antes esto lo exigía únicamente la interfaz.
app.Use(async (http, siguiente) =>
{
    if (http.Items[ObligacionPendiente.Llave] is string obligacion && !ObligacionPendiente.Permitida(http.Request.Path))
    {
        http.Response.StatusCode = StatusCodes.Status403Forbidden;
        await http.Response.WriteAsJsonAsync(new
        {
            title = obligacion == "mfa" ? "Debe activar la verificación en dos pasos antes de continuar." : "Debe cambiar su contraseña antes de continuar.",
            status = 403, obligacion,
        }, http.RequestAborted);
        return;
    }
    await siguiente(http);
});
app.UseAuthorization();

if (app.Environment.IsDevelopment()) app.MapOpenApi().AllowAnonymous();
else app.MapOpenApi("/openapi/{documentName:regex(^acuerdos$)}.json");
app.MapHealthChecks("/salud").AllowAnonymous();

Autenticacion.Mapear(app);
Perfil.Mapear(app);
LlavesAcceso.Mapear(app);
Papelera.Mapear(app);
BorradoDocumentos.Mapear(app);
EstadoServiciosApi.Mapear(app);
TableroEtapasApi.Mapear(app);
ModelosExpedienteApi.Mapear(app);
CitasVentanillaApi.Mapear(app);
CongelamientosApi.Mapear(app);
MetadatosApi.Mapear(app);
FirmaExternaApi.Mapear(app);
Usuarios.Mapear(app);
Roles.Mapear(app);
Parametrizacion.Mapear(app);
EntesExternosApi.Mapear(app);
Destinatarios.Mapear(app);
NumeracionApi.Mapear(app);
BitacoraApi.Mapear(app);
Expedientes.Mapear(app);
Documentos.Mapear(app);
Clasificacion.Mapear(app);
Disposicion.Mapear(app);
Prestamos.Mapear(app);
RecepcionDistribucion.Mapear(app);
CorrespondenciaUnidad.Mapear(app);
Reasignacion.Mapear(app);
ClaveConsultaDocumento.Mapear(app);
InformeUnidad.Mapear(app);
BusquedasGuardadas.Mapear(app);
RespuestasTipo.Mapear(app);
ReglasDistribucion.Mapear(app);
Duplicados.Mapear(app);
CalendarioVencimientos.Mapear(app);
PlantillasNotificacionApi.Mapear(app);
SuplenciasApi.Mapear(app);
Redaccion.Mapear(app);
Firmas.Mapear(app);
BusquedaReportes.Mapear(app);
NotificacionesApi.Mapear(app);
PushApi.Mapear(app);
HistorialCorreosApi.Mapear(app);
Oidc.Mapear(app);
Accesos.Mapear(app);
ReglasAccesoTipoApi.Mapear(app);
IndiceExpediente.Mapear(app);
CopiaCertificadaExpediente.Mapear(app);
DatosAbiertosApi.Mapear(app);
PrivacidadApi.Mapear(app);
ReportesProgramadosApi.Mapear(app);
MigracionFormatos.Mapear(app);
BuzonesCapturaApi.Mapear(app);
SolicitudCnsed.Mapear(app);
NotificacionesFormalesApi.Mapear(app);
TomosExpediente.Mapear(app);
RegistrosEstadoApi.Mapear(app);
ArchivoFisico.Mapear(app);
Digitalizacion.Mapear(app);
DigitalizacionCaptura.Mapear(app);
FirmaDigitalApi.Mapear(app);
FirmaRubricaApi.Mapear(app);
Sgdi.Api.Funciones.PruebaRestauracion.Mapear(app);
IntegracionesApi.Mapear(app);
SistemasApi.Mapear(app);
ScimApi.Mapear(app);
MigracionApi.Mapear(app);
MigracionSharePoint.Mapear(app);
EstructuraApi.Mapear(app);
PreparacionApi.Mapear(app);
PlazosApi.Mapear(app);
ValoracionApi.Mapear(app);
SolicitudesApi.Mapear(app);
PortalCiudadanoApi.Mapear(app);
PortalFirmaApi.Mapear(app);
VinculoFirmaApi.Mapear(app);
IngresoFirmaApi.Mapear(app);
IngresoFirmaGestion.Mapear(app);
ConfirmacionRubrica.Mapear(app);
TramitesPortalApi.Mapear(app);
PortalAppCiudadano.Mapear(app);
AccesosMunicipalesApi.Mapear(app);
PermisosEntesApi.Mapear(app);
ResumenIngresoApi.Mapear(app);
TransparenciaPublicaApi.Mapear(app);
Sgdi.Api.Funciones.AltaInstitucion.AltaInstitucionApi.Mapear(app);
TableroGestionApi.Mapear(app);
VersionesPublicasApi.Mapear(app);
ArchivoAutomaticoApi.Mapear(app);
RegistroExternoApi.Mapear(app);
ExploracionArchivo.Mapear(app);
ExploradorUnidadApi.Mapear(app);
PreservacionApi.Mapear(app);
CapturaCorreoApi.Mapear(app);
IaApi.Mapear(app);
BusquedaInteligente.Mapear(app);
EdicionApi.Mapear(app);
OficinaApi.Mapear(app);
FondoPlantillaApi.Mapear(app);
CuerpoWordApi.Mapear(app);
FlujosApi.Mapear(app);
CmisApi.Mapear(app);
DescripcionApi.Mapear(app);
ArchivoPublicoApi.Mapear(app);
ComiteApi.Mapear(app);
Transferencias.Mapear(app);
FirmaRemotaApi.Mapear(app);
SobresFirmaApi.Mapear(app);
OrganosApi.Mapear(app);
AcuerdosApi.Mapear(app);
IndicadoresAcuerdosApi.Mapear(app);
ActasIaApi.Mapear(app);
MatrizAcuerdosApi.Mapear(app);
PortalAcuerdosApi.Mapear(app);
ModificacionesAcuerdoApi.Mapear(app);
AuditoriaAcuerdosApi.Mapear(app);
SeguimientoPeriodicoApi.Mapear(app);
OrdenDelDiaAcuerdosApi.Mapear(app);
ActasApi.Mapear(app);
LibrosActasApi.Mapear(app);
ActaWordApi.Mapear(app);
TranscripcionActasApi.Mapear(app);
ActasReunionApi.Mapear(app);
SalasDatosApi.Mapear(app);
PaqueteLegalApi.Mapear(app);
CumplimientoApi.Mapear(app);
CapturaCamaraApi.Mapear(app);
Publico.Mapear(app);
DemoApi.Mapear(app);
Sgdi.Api.Manual.ManualApi.Mapear(app);
Sgdi.Api.Manual.AyudaPortalApi.Mapear(app);

app.Run();

public partial class Program;

/// <summary>Rutas que siguen disponibles mientras la persona tiene que cambiar la contraseña o activar el MFA.</summary>
internal static class ObligacionPendiente
{
    public const string Llave = "sgdi.obligacion";
    private static readonly string[] Permitidas = ["/api/auth/", "/api/perfil/", "/api/publico/"];
    public static bool Permitida(PathString ruta) =>
        !ruta.StartsWithSegments("/api") || Permitidas.Any(p => ruta.Value!.StartsWith(p, StringComparison.OrdinalIgnoreCase));
}
