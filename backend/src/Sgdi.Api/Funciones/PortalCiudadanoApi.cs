using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record CiudadanoRegistro([Required, MaxLength(200)] string NombreCompleto, [MaxLength(40)] string? Identificacion, [Required, MaxLength(254), EmailAddress] string Correo,
    [MaxLength(40)] string? Telefono, [Required, MaxLength(200)] string Contrasena, bool AceptaCondiciones);
public sealed record CiudadanoCodigo([Required, MaxLength(254)] string Correo, [Required, MaxLength(10)] string Codigo, [MaxLength(200)] string? Contrasena = null);
public sealed record CiudadanoCorreo([Required, MaxLength(254)] string Correo);
public sealed record CiudadanoIngreso([Required, MaxLength(254)] string Correo, [Required, MaxLength(200)] string Contrasena);
public sealed record CiudadanoRestablecer([Required, MaxLength(254)] string Correo, [Required, MaxLength(10)] string Codigo, [Required, MaxLength(200)] string Contrasena);
public sealed record CiudadanoSolicitud(TipoSolicitud Tipo, [Required, MinLength(5), MaxLength(300)] string Asunto, [Required, MinLength(20), MaxLength(4000)] string Detalle,
    [MaxLength(300)] string? MedioNotificacion);

public sealed record CiudadanoSesionDto(string Token, DateTimeOffset ExpiraEn, string Nombre, string Correo);
public sealed record CiudadanoSolicitudDto(string Codigo, TipoSolicitud Tipo, string TipoNombre, string Asunto, EstadoSolicitud Estado, ResultadoSolicitud? Resultado,
    DateTimeOffset RecibidaEn, DateOnly Vence, DateTimeOffset? RespondidaEn, int Documentos);
public sealed record CiudadanoDocumentoDto(Guid Id, string Codigo, string Titulo, string? NombreArchivo, long Tamano);
public sealed record CiudadanoSolicitudDetalleDto(string Codigo, TipoSolicitud Tipo, string TipoNombre, string Asunto, string Detalle, EstadoSolicitud Estado,
    ResultadoSolicitud? Resultado, DateTimeOffset RecibidaEn, DateOnly Vence, int ProrrogaDias, string? MotivoProrroga, DateTimeOffset? RespondidaEn,
    string? Respuesta, string? Fundamento, IReadOnlyList<CiudadanoDocumentoDto> Documentos);

/// <summary>
/// Portal ciudadano: las personas externas crean su cuenta (con verificación del correo), presentan solicitudes de
/// información y, cuando la institución las atiende, ven la respuesta y descargan los documentos entregados.
/// La sesión usa su propio esquema y audiencia: un token ciudadano nunca sirve en la API interna, ni al revés.
/// </summary>
public static class PortalCiudadanoApi
{
    public const string Esquema = "Ciudadano";
    public const string Canal = "Portal ciudadano";
    private const string ReclamoCuenta = "cid";
    private const string ReclamoTipo = "tipo";
    private static readonly PasswordHasher<CuentaCiudadana> Hasher = new(Microsoft.Extensions.Options.Options.Create(new PasswordHasherOptions { IterationCount = ServicioContrasenas.Iteraciones }));
    private static readonly string HashFicticio = Hasher.HashPassword(new CuentaCiudadana { Correo = "-", NombreCompleto = "-", HashContrasena = "-" }, Guid.NewGuid().ToString());
    private static readonly TimeSpan VigenciaCodigo = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan VigenciaSesion = TimeSpan.FromHours(8);

    public static string Audiencia(OpcionesJwt jwt) => jwt.Audiencia + "-ciudadanos";

    /// <summary>Validación del token: la cuenta debe seguir activa y con el mismo sello (cambio de contraseña = cierre de sesiones).</summary>
    public static async Task ValidarAsync(Microsoft.AspNetCore.Authentication.JwtBearer.TokenValidatedContext ctx)
    {
        if (ctx.Principal?.FindFirstValue(ReclamoTipo) != "ciudadano" || !Guid.TryParse(ctx.Principal.FindFirstValue(ReclamoCuenta), out var id)) { ctx.Fail("Token incompleto."); return; }
        var db = ctx.HttpContext.RequestServices.GetRequiredService<SgdiDbContext>();
        var c = await db.CuentasCiudadanas.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Activa, x.Sello, x.CorreoVerificadoEn }).FirstOrDefaultAsync();
        if (c is null || !c.Activa || c.CorreoVerificadoEn is null || ctx.Principal.FindFirstValue(Reclamos.Sello) != c.Sello.ToString(System.Globalization.CultureInfo.InvariantCulture))
            ctx.Fail("Sesión no válida.");
    }

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var p = app.MapGroup("/api/ciudadano").WithTags("Portal ciudadano").AllowAnonymous().RequireRateLimiting("auth");
        p.MapPost("/registro", Registrar);
        p.MapPost("/verificar", Verificar);
        p.MapPost("/reenviar", Reenviar);
        p.MapPost("/ingresar", Ingresar);
        p.MapPost("/recuperar", Recuperar);
        p.MapPost("/restablecer", Restablecer);

        var g = app.MapGroup("/api/ciudadano").WithTags("Portal ciudadano")
            .RequireAuthorization(new AuthorizationPolicyBuilder(Esquema).RequireAuthenticatedUser().RequireClaim(ReclamoTipo, "ciudadano").Build());
        g.MapGet("/yo", Yo);
        g.MapGet("/solicitudes", MisSolicitudes);
        g.MapPost("/solicitudes", Solicitar).RequireRateLimiting("auth");
        g.MapGet("/solicitudes/{codigo}", MiSolicitud);
        g.MapGet("/solicitudes/{codigo}/documentos/{documentoId:guid}", Descargar);
    }

    // ───────────── Cuenta ─────────────

    private static string Normalizar(string correo) => correo.Trim().ToLowerInvariant();

    private static async Task<string?> ValidarContrasenaAsync(string contrasena, IServicioParametros parametros, CancellationToken ct)
    {
        var minimo = Math.Max(10, await parametros.EnteroAsync(ClavesParametro.LongitudMinima, 10, ct));
        if (contrasena.Length < minimo) return $"La contraseña debe tener al menos {minimo} caracteres.";
        if (!contrasena.Any(char.IsLetter) || !contrasena.Any(char.IsDigit)) return "La contraseña debe combinar letras y números.";
        return null;
    }

    /// <summary>
    /// Topes por cuenta en una ventana de una hora: 3 códigos emitidos y 10 códigos errados (sumando todos los códigos).
    /// Así, pedir un código nuevo ya no reinicia los intentos: antes, alternar «recuperar» y «restablecer» permitía
    /// adivinar el código de 6 dígitos y además inundar de correos el buzón de la persona.
    /// </summary>
    internal static class TopesCodigo
    {
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, (DateTimeOffset Inicio, int Emitidos, int Fallos)> Ventanas = new();
        internal const int MaxEmitidos = 3, MaxFallos = 10;
        private static (DateTimeOffset Inicio, int Emitidos, int Fallos) Actual(Guid cuenta, DateTimeOffset ahora)
        {
            if (Ventanas.Count > 50_000) foreach (var k in Ventanas.Where(x => ahora - x.Value.Inicio > TimeSpan.FromHours(1)).Select(x => x.Key).ToList()) Ventanas.TryRemove(k, out _);
            return Ventanas.TryGetValue(cuenta, out var v) && ahora - v.Inicio < TimeSpan.FromHours(1) ? v : (ahora, 0, 0);
        }
        public static bool PuedeEmitir(Guid cuenta, DateTimeOffset ahora)
        {
            var v = Actual(cuenta, ahora);
            if (v.Emitidos >= MaxEmitidos) return false;
            Ventanas[cuenta] = v with { Emitidos = v.Emitidos + 1 };
            return true;
        }
        public static bool PuedeIntentar(Guid cuenta, DateTimeOffset ahora) => Actual(cuenta, ahora).Fallos < MaxFallos;
        public static void Fallo(Guid cuenta, DateTimeOffset ahora) { var v = Actual(cuenta, ahora); Ventanas[cuenta] = v with { Fallos = v.Fallos + 1 }; }
        internal static void Limpiar() => Ventanas.Clear();
    }

    /// <summary>Código nuevo de 6 dígitos, o null si la cuenta ya agotó los códigos de esta hora.</summary>
    private static string? NuevoCodigo(CuentaCiudadana c, string proposito, DateTimeOffset ahora)
    {
        if (!TopesCodigo.PuedeEmitir(c.Id, ahora)) return null;
        var codigo = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        c.CodigoHuella = Huellas.Sha256(c.Id + ":" + proposito + ":" + codigo);
        c.CodigoProposito = proposito;
        c.CodigoExpira = ahora + VigenciaCodigo;
        c.CodigoIntentos = 0;
        return codigo;
    }

    private static bool CodigoValido(CuentaCiudadana c, string proposito, string codigo, DateTimeOffset ahora)
    {
        if (c.CodigoHuella is null || c.CodigoProposito != proposito || c.CodigoExpira is not { } exp || exp < ahora || c.CodigoIntentos >= 5
            || !TopesCodigo.PuedeIntentar(c.Id, ahora)) return false;
        c.CodigoIntentos++;
        var esperado = Huellas.Sha256(c.Id + ":" + proposito + ":" + codigo.Trim());
        if (!CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(esperado), System.Text.Encoding.ASCII.GetBytes(c.CodigoHuella)))
        {
            TopesCodigo.Fallo(c.Id, ahora);
            return false;
        }
        c.CodigoHuella = null; c.CodigoProposito = null; c.CodigoExpira = null; c.CodigoIntentos = 0;
        return true;
    }

    /// <summary>Correo inmediato al ciudadano (no pasa por la cola de avisos internos, que es por usuario del sistema).</summary>
    private static async Task<bool> EnviarAsync(HttpContext http, string para, string nombre, string asunto, string titulo, string cuerpo, string? codigo, string? enlace, CancellationToken ct,
        string tipo = "cuenta", Guid? cuenta = null, Guid? solicitud = null)
    {
        var correo = http.RequestServices.GetRequiredService<IProveedorCorreo>();
        var parametros = http.RequestServices.GetRequiredService<IServicioParametros>();
        var log = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("PortalCiudadano");
        if (!correo.Configurado)
        {
            if (http.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment()) log.LogWarning("Correo sin configurar. Código para {Correo}: {Codigo}", para, codigo);
            await RegistrarCorreoAsync(http, para, nombre, asunto, tipo, cuenta, solicitud, null, "El servicio de correo no está configurado.", ct);
            return false;
        }
        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa";
        var sistema = await parametros.TextoAsync(ClavesParametro.NombreSistema, ct) ?? "SGDI";
        var color = await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8";
        var url = (await parametros.TextoAsync(ClavesParametro.UrlPublica, ct))?.TrimEnd('/');
        string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var bloqueCodigo = codigo is null ? "" :
            $"<p style=\"margin:18px 0;font:700 30px/1 Consolas,monospace;letter-spacing:8px;color:{E(color)}\">{E(codigo)}</p><p style=\"color:#64748b;font-size:13px\">El código vence en 15 minutos. Si usted no lo pidió, ignore este correo.</p>";
        var boton = enlace is null || url is null ? "" :
            $"<p style=\"margin:20px 0\"><a href=\"{E(url + enlace)}\" style=\"background:{E(color)};color:#fff;padding:10px 18px;border-radius:8px;text-decoration:none;font-weight:600\">Abrir el portal</a></p>";
        var html = $"""
            <!doctype html><html lang="es"><body style="margin:0;background:#f3f6fb;font-family:Segoe UI,Arial,sans-serif;color:#0b1f4b">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0"><tr><td align="center" style="padding:24px 12px">
            <table role="presentation" width="560" cellpadding="0" cellspacing="0" style="max-width:560px;background:#fff;border-radius:12px;border:1px solid #e2e7f0">
            <tr><td style="height:4px;background:{E(color)};border-radius:12px 12px 0 0"></td></tr>
            <tr><td style="padding:24px 28px"><p style="margin:0 0 4px;color:#64748b;font-size:12px">{E(empresa)} · Portal de consulta</p>
            <h1 style="margin:0 0 12px;font-size:20px">{E(titulo)}</h1><p style="margin:0;font-size:15px;line-height:1.55">Hola {E(nombre)},<br>{E(cuerpo)}</p>
            {bloqueCodigo}{boton}</td></tr></table></td></tr></table></body></html>
            """;
        var texto = $"Hola {nombre},\n{cuerpo}\n{(codigo is null ? "" : "\nCódigo: " + codigo + " (vence en 15 minutos)\n")}{(enlace is null || url is null ? "" : "\n" + url + enlace)}";
        try
        {
            var idExterno = await correo.EnviarAsync(new MensajeCorreo(para, nombre, asunto, html, texto, Etiquetas: ["portal-ciudadano"]),
                await parametros.TextoAsync(ClavesParametro.CorreoRemitenteNombre, ct) ?? sistema, ct);
            await RegistrarCorreoAsync(http, para, nombre, asunto, tipo, cuenta, solicitud, idExterno ?? "", null, ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "No se pudo enviar el correo del portal ciudadano a {Correo}", para);
            if (codigo is not null && http.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment()) log.LogWarning("Código para {Correo}: {Codigo}", para, codigo);
            await RegistrarCorreoAsync(http, para, nombre, asunto, tipo, cuenta, solicitud, null, ex.Message, ct);
            return false;
        }
    }

    /// <summary>
    /// Deja constancia del envío en «Correos enviados» (pestaña Portal ciudadano). Usa un contexto propio para no guardar por
    /// accidente cambios pendientes de quien llama, y nunca hace fallar la operación del ciudadano.
    /// </summary>
    private static async Task RegistrarCorreoAsync(HttpContext http, string para, string nombre, string asunto, string tipo, Guid? cuenta, Guid? solicitud,
        string? idExterno, string? error, CancellationToken ct)
    {
        try
        {
            await using var alcance = http.RequestServices.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();
            var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
            db.CorreosPortal.Add(new CorreoPortal
            {
                CreadoEn = http.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow(), Para = Corte(para, 254), Nombre = Corte(nombre, 200),
                Asunto = Corte(asunto, 300), Tipo = tipo, Enviado = error is null, Error = error is null ? null : Corte(error, 1000),
                IdCorreoExterno = string.IsNullOrEmpty(idExterno) ? null : Corte(idExterno, 200), CuentaCiudadanaId = cuenta, SolicitudId = solicitud,
            });
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("PortalCiudadano").LogWarning(ex, "No se pudo registrar el correo del portal a {Correo}", para);
        }
        static string Corte(string s, int n) => s.Length <= n ? s : s[..n];
    }

    private static async Task<IResult> Registrar(CiudadanoRegistro s, HttpContext http, SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        if (!s.AceptaCondiciones) return Respuestas.Validacion("aceptaCondiciones", "Debe aceptar el tratamiento de sus datos para crear la cuenta.");
        if (await ValidarContrasenaAsync(s.Contrasena, parametros, ct) is { } malo) return Respuestas.Validacion("contrasena", malo);
        var correo = Normalizar(s.Correo);
        var ahora = reloj.GetUtcNow();
        var c = await db.CuentasCiudadanas.FirstOrDefaultAsync(x => x.Correo == correo, ct);
        // Misma respuesta exista o no la cuenta: no se revela qué correos están registrados.
        var respuesta = Results.Accepted(value: new { mensaje = "Si el correo es válido, recibirá un código para activar la cuenta." });
        if (c is { CorreoVerificadoEn: not null })
        {
            await EnviarAsync(http, c.Correo, c.NombreCompleto, "Ya tiene una cuenta en el portal", "Ya tiene una cuenta",
                "Alguien intentó crear una cuenta con este correo, pero usted ya tiene una. Si olvidó la contraseña, use «¿Olvidó su contraseña?» en el portal.", null, "/portal/ingresar", ct, "cuenta.existente", c.Id, null);
            return respuesta;
        }
        if (c is null)
        {
            c = new CuentaCiudadana { Correo = correo, NombreCompleto = s.NombreCompleto.Trim(), HashContrasena = "-" };
            db.CuentasCiudadanas.Add(c);
        }
        c.NombreCompleto = s.NombreCompleto.Trim();
        c.Identificacion = string.IsNullOrWhiteSpace(s.Identificacion) ? null : s.Identificacion.Trim();
        c.Telefono = string.IsNullOrWhiteSpace(s.Telefono) ? null : s.Telefono.Trim();
        c.HashContrasena = Hasher.HashPassword(c, s.Contrasena);
        var codigo = NuevoCodigo(c, "verificar", ahora);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "ciudadano.registro", Descripcion: $"Registro en el portal ciudadano de {correo}.",
            EntidadTipo: "CuentaCiudadana", EntidadId: c.Id.ToString(), Usuario: "ciudadano:" + correo), ct);
        if (codigo is not null) await EnviarAsync(http, c.Correo, c.NombreCompleto, "Active su cuenta del portal", "Active su cuenta", "Use este código para confirmar su correo y activar la cuenta:", codigo, null, ct, "cuenta.activacion", c.Id, null);
        return respuesta;
    }

    private static async Task<IResult> Verificar(CiudadanoCodigo s, HttpContext http, SgdiDbContext db, OpcionesJwt jwt, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var correo = Normalizar(s.Correo);
        var ahora = reloj.GetUtcNow();
        var c = await db.CuentasCiudadanas.FirstOrDefaultAsync(x => x.Correo == correo, ct);
        if (c is null || c.CorreoVerificadoEn is not null) return Respuestas.Validacion("codigo", "El código no es válido o ya venció.");
        // La contraseña prueba que quien confirma es quien hizo el registro: si otra persona volvió a registrar el mismo correo
        // pendiente con su propia contraseña, el código que llega al buzón legítimo no activa la cuenta con la contraseña ajena.
        if (string.IsNullOrEmpty(s.Contrasena) || Hasher.VerifyHashedPassword(c, c.HashContrasena, s.Contrasena) == PasswordVerificationResult.Failed)
        {
            CodigoValido(c, "verificar", "", ahora); // cuenta como intento fallido del código
            await db.SaveChangesAsync(ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "ciudadano.verificacion_fallida", ResultadoEvento.Fallo, SeveridadEvento.Media,
                $"Confirmación de correo con contraseña distinta a la del registro: {correo}.", "CuentaCiudadana", c.Id.ToString(), Usuario: "ciudadano:" + correo), ct);
            return Respuestas.Validacion("codigo", "El código o la contraseña no coinciden. Si se equivocó al registrarse, regístrese de nuevo.");
        }
        var ok = CodigoValido(c, "verificar", s.Codigo, ahora);
        if (!ok) { await db.SaveChangesAsync(ct); return Respuestas.Validacion("codigo", "El código no es válido o ya venció."); }
        c.CorreoVerificadoEn = ahora;
        c.UltimoIngreso = ahora;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "ciudadano.verificacion", Descripcion: $"Correo verificado en el portal ciudadano: {correo}.",
            EntidadTipo: "CuentaCiudadana", EntidadId: c.Id.ToString(), Usuario: "ciudadano:" + correo), ct);
        return Results.Ok(Emitir(c, jwt, ahora));
    }

    private static async Task<IResult> Reenviar(CiudadanoCorreo s, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var c = await db.CuentasCiudadanas.FirstOrDefaultAsync(x => x.Correo == Normalizar(s.Correo), ct);
        if (c is { CorreoVerificadoEn: null, Activa: true })
        {
            var codigo = NuevoCodigo(c, "verificar", reloj.GetUtcNow());
            await db.SaveChangesAsync(ct);
            if (codigo is not null) await EnviarAsync(http, c.Correo, c.NombreCompleto, "Active su cuenta del portal", "Active su cuenta", "Use este código para confirmar su correo y activar la cuenta:", codigo, null, ct, "cuenta.activacion", c.Id, null);
        }
        return Results.Accepted(value: new { mensaje = "Si hay una cuenta pendiente con ese correo, le enviamos un código nuevo." });
    }

    private static async Task<IResult> Ingresar(CiudadanoIngreso s, HttpContext http, SgdiDbContext db, OpcionesJwt jwt, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var correo = Normalizar(s.Correo);
        var ahora = reloj.GetUtcNow();
        var c = await db.CuentasCiudadanas.FirstOrDefaultAsync(x => x.Correo == correo, ct);
        // Mismo mensaje para correo inexistente, contraseña errada y cuenta bloqueada (no revela qué cuentas existen).
        const string Mal = "Correo o contraseña incorrectos. Tras varios intentos fallidos la cuenta se bloquea unos minutos.";
        if (c is null) { Hasher.VerifyHashedPassword(new CuentaCiudadana { Correo = "-", NombreCompleto = "-", HashContrasena = HashFicticio }, HashFicticio, s.Contrasena); return Respuestas.Error(Mal, 401); }
        if (c.BloqueadaHasta is { } b && b > ahora)
        {
            Hasher.VerifyHashedPassword(new CuentaCiudadana { Correo = "-", NombreCompleto = "-", HashContrasena = HashFicticio }, HashFicticio, s.Contrasena);
            return Respuestas.Error(Mal, 401);
        }
        var r = Hasher.VerifyHashedPassword(c, c.HashContrasena, s.Contrasena);
        if (r == PasswordVerificationResult.Failed || !c.Activa)
        {
            c.IntentosFallidos++;
            if (c.IntentosFallidos >= 5) { c.BloqueadaHasta = ahora.AddMinutes(15); c.IntentosFallidos = 0; }
            await db.SaveChangesAsync(ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "ciudadano.ingreso", ResultadoEvento.Fallo, Descripcion: $"Ingreso fallido al portal ciudadano: {correo}.",
                EntidadTipo: "CuentaCiudadana", EntidadId: c.Id.ToString(), Usuario: "ciudadano:" + correo), ct);
            return Respuestas.Error(Mal, 401);
        }
        if (c.CorreoVerificadoEn is null)
            return Respuestas.Error("Primero confirme su correo con el código que le enviamos.", 403, extra: new Dictionary<string, object?> { ["sinVerificar"] = true });
        if (r == PasswordVerificationResult.SuccessRehashNeeded) c.HashContrasena = Hasher.HashPassword(c, s.Contrasena);
        c.IntentosFallidos = 0; c.BloqueadaHasta = null; c.UltimoIngreso = ahora;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "ciudadano.ingreso", Descripcion: $"Ingreso al portal ciudadano: {correo}.",
            EntidadTipo: "CuentaCiudadana", EntidadId: c.Id.ToString(), Usuario: "ciudadano:" + correo), ct);
        return Results.Ok(Emitir(c, jwt, ahora));
    }

    private static async Task<IResult> Recuperar(CiudadanoCorreo s, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var c = await db.CuentasCiudadanas.FirstOrDefaultAsync(x => x.Correo == Normalizar(s.Correo), ct);
        if (c is { Activa: true, CorreoVerificadoEn: not null })
        {
            var codigo = NuevoCodigo(c, "recuperar", reloj.GetUtcNow());
            await db.SaveChangesAsync(ct);
            if (codigo is not null) await EnviarAsync(http, c.Correo, c.NombreCompleto, "Cambio de contraseña del portal", "Cambie su contraseña", "Use este código para elegir una contraseña nueva:", codigo, null, ct, "cuenta.recuperacion", c.Id, null);
        }
        return Results.Accepted(value: new { mensaje = "Si el correo tiene una cuenta, le enviamos un código para cambiar la contraseña." });
    }

    private static async Task<IResult> Restablecer(CiudadanoRestablecer s, HttpContext http, SgdiDbContext db, OpcionesJwt jwt, IServicioParametros parametros, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        if (await ValidarContrasenaAsync(s.Contrasena, parametros, ct) is { } malo) return Respuestas.Validacion("contrasena", malo);
        var correo = Normalizar(s.Correo);
        var ahora = reloj.GetUtcNow();
        var c = await db.CuentasCiudadanas.FirstOrDefaultAsync(x => x.Correo == correo, ct);
        if (c is null || !c.Activa) return Respuestas.Validacion("codigo", "El código no es válido o ya venció.");
        if (!CodigoValido(c, "recuperar", s.Codigo, ahora)) { await db.SaveChangesAsync(ct); return Respuestas.Validacion("codigo", "El código no es válido o ya venció."); }
        c.HashContrasena = Hasher.HashPassword(c, s.Contrasena);
        c.Sello++;
        c.IntentosFallidos = 0; c.BloqueadaHasta = null; c.UltimoIngreso = ahora;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "ciudadano.contrasena", Descripcion: $"Cambio de contraseña en el portal ciudadano: {correo}.",
            EntidadTipo: "CuentaCiudadana", EntidadId: c.Id.ToString(), Usuario: "ciudadano:" + correo), ct);
        return Results.Ok(Emitir(c, jwt, ahora));
    }

    private static CiudadanoSesionDto Emitir(CuentaCiudadana c, OpcionesJwt jwt, DateTimeOffset ahora)
    {
        var expira = ahora + VigenciaSesion;
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Emisor,
            Audience = Audiencia(jwt),
            IssuedAt = ahora.UtcDateTime,
            NotBefore = ahora.UtcDateTime,
            Expires = expira.UtcDateTime,
            SigningCredentials = new SigningCredentials(jwt.Llave(), SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>
            {
                [ReclamoCuenta] = c.Id.ToString(), [ReclamoTipo] = "ciudadano", [Reclamos.Sello] = c.Sello.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["unique_name"] = "ciudadano:" + c.Correo,
            },
        });
        return new CiudadanoSesionDto(token, expira, c.NombreCompleto, c.Correo);
    }

    private static Guid Cuenta(ClaimsPrincipal u) => Guid.Parse(u.FindFirstValue(ReclamoCuenta)!);

    // ───────────── Solicitudes ─────────────

    private static async Task<IResult> Yo(HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var id = Cuenta(http.User);
        var c = await db.CuentasCiudadanas.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.NombreCompleto, x.Correo, x.Identificacion, x.Telefono, x.CreadoEn }).FirstAsync(ct);
        return Results.Ok(c);
    }

    private static async Task<IResult> MisSolicitudes(HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var id = Cuenta(http.User);
        var lista = await db.Solicitudes.AsNoTracking().Where(s => s.CuentaCiudadanaId == id).OrderByDescending(s => s.RecibidaEn)
            .Select(s => new { s.Codigo, s.Tipo, s.Asunto, s.Estado, s.Resultado, s.RecibidaEn, s.Vence, s.RespondidaEn, Documentos = s.Documentos.Count }).ToListAsync(ct);
        return Results.Ok(lista.Select(s => new CiudadanoSolicitudDto(s.Codigo, s.Tipo, SolicitudesApi.NombreTipo(s.Tipo), s.Asunto, s.Estado, s.Resultado, s.RecibidaEn, s.Vence,
            s.RespondidaEn, s.Estado == EstadoSolicitud.Atendida ? s.Documentos : 0)));
    }

    private static async Task<IResult> Solicitar(CiudadanoSolicitud s, HttpContext http, SgdiDbContext db, ServicioConsecutivos consecutivos, IServicioParametros parametros,
        IRegistroBitacora bitacora, ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        if (!Enum.IsDefined(s.Tipo)) return Respuestas.Validacion("tipo", "Tipo de solicitud no válido.");
        var id = Cuenta(http.User);
        var c = await db.CuentasCiudadanas.AsNoTracking().FirstAsync(x => x.Id == id, ct);
        var ahora = reloj.GetUtcNow();
        // Freno al abuso: como máximo 10 solicitudes por cuenta en 24 horas.
        if (await db.Solicitudes.CountAsync(x => x.CuentaCiudadanaId == id && x.RecibidaEn > ahora.AddDays(-1), ct) >= 10)
            return Respuestas.Error("Alcanzó el máximo de 10 solicitudes en 24 horas. Intente mañana.", 429);
        var hoy = await SolicitudesApi.HoyAsync(parametros, reloj, ct);
        var plazo = await SolicitudesApi.PlazoAsync(s.Tipo, parametros, ct);
        var feriados = await db.Feriados.AsNoTracking().ToListAsync(ct);
        var sol = new SolicitudInformacion
        {
            Codigo = await consecutivos.SiguienteAsync("solicitud", ct), Tipo = s.Tipo, SolicitanteNombre = c.NombreCompleto, SolicitanteIdentificacion = c.Identificacion,
            SolicitanteCorreo = c.Correo, SolicitanteTelefono = c.Telefono, MedioNotificacion = string.IsNullOrWhiteSpace(s.MedioNotificacion) ? "Correo y portal ciudadano" : s.MedioNotificacion.Trim(),
            Canal = Canal, Asunto = s.Asunto.Trim(), Detalle = s.Detalle.Trim(), RecibidaEn = ahora, PlazoDias = plazo, Vence = CalendarioHabil.Sumar(hoy, plazo, feriados),
            CreadoPor = Guid.Empty, CuentaCiudadanaId = id,
        };
        db.Solicitudes.Add(sol);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "solicitud.registro",
            Descripcion: $"Solicitud {sol.Codigo} ({SolicitudesApi.NombreTipo(sol.Tipo)}) presentada en el portal ciudadano por {c.Correo}; vence el {sol.Vence:yyyy-MM-dd} ({plazo} días hábiles).",
            EntidadTipo: "SolicitudInformacion", EntidadId: sol.Id.ToString(), Usuario: "ciudadano:" + c.Correo), ct);
        await avisos.APermisoAsync(Permisos.SolicitudesGestionar, new Aviso("solicitud.portal", $"Solicitud nueva del portal: {sol.Codigo}",
            $"{SolicitudesApi.NombreTipo(sol.Tipo)}: {sol.Asunto}. Vence el {sol.Vence:dd/MM/yyyy}.", $"/solicitudes/{sol.Id}"), null, ct);
        await EnviarAsync(http, c.Correo, c.NombreCompleto, $"Recibimos su solicitud {sol.Codigo}", $"Solicitud {sol.Codigo} recibida",
            $"Registramos su solicitud «{sol.Asunto}». El plazo de respuesta vence el {sol.Vence:dd/MM/yyyy}. Le avisaremos por correo cuando esté atendida.", null, $"/portal/solicitudes/{sol.Codigo}", ct, "solicitud.recibo", c.Id, sol.Id);
        return Results.Created($"/api/ciudadano/solicitudes/{sol.Codigo}", new { sol.Codigo, sol.Vence });
    }

    private static async Task<IResult> MiSolicitud(string codigo, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var id = Cuenta(http.User);
        var s = await db.Solicitudes.AsNoTracking().Include(x => x.Documentos).ThenInclude(d => d.Documento)
            .FirstOrDefaultAsync(x => x.Codigo == codigo && x.CuentaCiudadanaId == id, ct);
        if (s is null) return Respuestas.NoEncontrado("La solicitud");
        var cerrada = s.Estado is EstadoSolicitud.Atendida or EstadoSolicitud.Rechazada or EstadoSolicitud.Desistida;
        var docs = new List<CiudadanoDocumentoDto>();
        if (s.Estado == EstadoSolicitud.Atendida)
        {
            var ids = s.Documentos.Select(d => d.DocumentoId).ToList();
            var versiones = await db.Versiones.AsNoTracking().Where(v => ids.Contains(v.DocumentoId) && v.DestruidaEn == null)
                .GroupBy(v => v.DocumentoId).Select(g => g.OrderByDescending(v => v.Numero).Select(v => new { v.DocumentoId, v.NombreArchivo, v.Tamano }).First()).ToListAsync(ct);
            foreach (var d in s.Documentos.Where(d => d.Documento is { NivelAcceso: NivelesAcceso.Publico, Estado: EstadoDocumento.Registrado }))
                if (versiones.FirstOrDefault(v => v.DocumentoId == d.DocumentoId) is { } v)
                    docs.Add(new CiudadanoDocumentoDto(d.DocumentoId, d.Documento!.Codigo, d.Documento.Titulo, v.NombreArchivo, v.Tamano));
        }
        return Results.Ok(new CiudadanoSolicitudDetalleDto(s.Codigo, s.Tipo, SolicitudesApi.NombreTipo(s.Tipo), s.Asunto, s.Detalle, s.Estado, s.Resultado, s.RecibidaEn, s.Vence,
            s.ProrrogaDias, s.ProrrogaDias > 0 ? s.MotivoProrroga : null, s.RespondidaEn, cerrada ? s.Respuesta : null, cerrada ? s.Fundamento : null, docs));
    }

    /// <summary>Solo documentos entregados en una solicitud atendida de la propia cuenta, de nivel público y vigentes.</summary>
    private static async Task<IResult> Descargar(string codigo, Guid documentoId, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var id = Cuenta(http.User);
        var entregado = await db.Solicitudes.AsNoTracking().AnyAsync(s => s.Codigo == codigo && s.CuentaCiudadanaId == id && s.Estado == EstadoSolicitud.Atendida
            && s.Documentos.Any(d => d.DocumentoId == documentoId && d.Documento!.NivelAcceso == NivelesAcceso.Publico && d.Documento.Estado == EstadoDocumento.Registrado), ct);
        if (!entregado) return Respuestas.NoEncontrado("El documento");
        var v = await db.Versiones.AsNoTracking().Include(x => x.Documento).Where(x => x.DocumentoId == documentoId && x.DestruidaEn == null)
            .OrderByDescending(x => x.Numero).FirstOrDefaultAsync(ct);
        if (v is null) return Respuestas.NoEncontrado("El documento");
        using var ms = new MemoryStream();
        var huella = await almacenamiento.LeerAsync(v, ms, ct);
        if (huella != v.HuellaSha256) return Respuestas.Error("El archivo no pasó la verificación de integridad. Intente más tarde.", 500);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "solicitud.entrega_descarga",
            Descripcion: $"Descarga en el portal ciudadano de {v.Documento!.Codigo} v{v.Numero}, entregado con {codigo}.",
            EntidadTipo: "Documento", EntidadId: documentoId.ToString(), Usuario: http.User.FindFirstValue("unique_name")), ct);
        http.Response.Headers.CacheControl = "no-store";
        return Results.File(ms.ToArray(), v.TipoContenido, v.NombreArchivo);
    }

    /// <summary>Aviso al ciudadano cuando su solicitud se responde (lo llama la atención interna).</summary>
    /// <summary>Avisa al solicitante que se agregaron documentos a una solicitud ya respondida.</summary>
    public static async Task AvisarComplementoAsync(HttpContext http, SolicitudInformacion sol, int cantidad, string? nota, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sol.SolicitanteCorreo)) return;
        var mensaje = $"Agregamos {(cantidad == 1 ? "un documento" : cantidad + " documentos")} a la respuesta de su solicitud «{sol.Asunto}». "
            + (sol.CuentaCiudadanaId is null ? "" : "Puede descargarlos en el portal.") + (nota is null ? "" : " " + nota);
        var enlace = sol.CuentaCiudadanaId is null ? null : $"/portal/solicitudes/{sol.Codigo}";
        await EnviarAsync(http, sol.SolicitanteCorreo, sol.SolicitanteNombre, $"Documentos adicionales para su solicitud {sol.Codigo}", $"Solicitud {sol.Codigo}: documentos adicionales",
            mensaje, null, enlace, ct, "solicitud.complemento", sol.CuentaCiudadanaId, sol.Id);
    }

    public static async Task AvisarRespuestaAsync(HttpContext http, SolicitudInformacion sol, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sol.SolicitanteCorreo)) return;
        var mensaje = sol.Estado switch
        {
            EstadoSolicitud.Atendida => sol.Resultado == ResultadoSolicitud.Parcial
                ? $"Su solicitud «{sol.Asunto}» fue atendida de forma parcial. En el portal puede leer la respuesta, el fundamento y descargar lo entregado."
                : $"Su solicitud «{sol.Asunto}» fue aprobada y atendida. En el portal puede leer la respuesta y descargar los documentos entregados.",
            EstadoSolicitud.Rechazada => $"Su solicitud «{sol.Asunto}» fue resuelta. En el portal puede leer la respuesta y su fundamento.",
            _ => $"Su solicitud «{sol.Asunto}» cambió de estado.",
        };
        var enlace = sol.CuentaCiudadanaId is null ? null : $"/portal/solicitudes/{sol.Codigo}";
        await EnviarAsync(http, sol.SolicitanteCorreo, sol.SolicitanteNombre, $"Respuesta a su solicitud {sol.Codigo}", $"Solicitud {sol.Codigo} respondida", mensaje, null, enlace, ct, "solicitud.respuesta", sol.CuentaCiudadanaId, sol.Id);
    }
}
