using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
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
using Sgdi.Infraestructura.Antivirus;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record CiudadanoRegistro([Required, MaxLength(200)] string NombreCompleto, [MaxLength(40)] string? Identificacion, [Required, MaxLength(254), EmailAddress] string Correo,
    [MaxLength(40)] string? Telefono, [Required, MaxLength(200)] string Contrasena, bool AceptaCondiciones, [MaxLength(4000)] string? TicketFirma = null);
public sealed record CiudadanoCodigo([Required, MaxLength(254)] string Correo, [Required, MaxLength(10)] string Codigo, [MaxLength(200)] string? Contrasena = null);
public sealed record CiudadanoCorreo([Required, MaxLength(254)] string Correo);
public sealed record CiudadanoIngreso([Required, MaxLength(254)] string Correo, [Required, MaxLength(200)] string Contrasena);
public sealed record CiudadanoRestablecer([Required, MaxLength(254)] string Correo, [Required, MaxLength(10)] string Codigo, [Required, MaxLength(200)] string Contrasena);
public sealed record CiudadanoSolicitud(TipoSolicitud Tipo, [Required, MinLength(5), MaxLength(300)] string Asunto, [Required, MinLength(20), MaxLength(4000)] string Detalle,
    [MaxLength(300)] string? MedioNotificacion, Guid? TramiteId = null, Dictionary<string, string?>? Datos = null);

public sealed record SinCuentaSolicitud(TipoSolicitud Tipo, [Required, MinLength(3), MaxLength(200)] string Nombre, [MaxLength(40)] string? Identificacion,
    [Required, MaxLength(254), EmailAddress] string Correo, [MaxLength(40)] string? Telefono, [Required, MinLength(5), MaxLength(300)] string Asunto,
    [Required, MinLength(20), MaxLength(4000)] string Detalle, [MaxLength(300)] string? MedioNotificacion, bool AceptaCondiciones, [MaxLength(10)] string? CanalAvisoMovil = null);
/// <summary>Preferencia de avisos de la cuenta: teléfono y canal móvil («sms», «whatsapp» o vacío = solo correo).</summary>
public sealed record CiudadanoAvisos([MaxLength(40)] string? Telefono, [MaxLength(10)] string? CanalAvisoMovil);
public sealed record SinCuentaConfirmar([Required, MaxLength(10)] string Codigo);
/// <summary>Encuesta al cerrar: con número y clave (sin cuenta) o, con sesión del portal, solo el número de la solicitud propia.</summary>
public sealed record EncuestaCiudadana([Required, MaxLength(30)] string Codigo, [MaxLength(20)] string? Clave, [Range(1, 5)] int Puntaje, bool? Resuelto, [MaxLength(1000)] string? Comentario);
public sealed record ConsultaSinCuenta([Required, MaxLength(30)] string Codigo, [Required, MaxLength(20)] string Clave);
/// <summary>Estado de un documento recibido, para quien lo presentó (consulta sin cuenta con número y clave).</summary>
public sealed record ConsultaDocumentoDto(string Clase, string Codigo, string? Asunto, DateTimeOffset Recibido, string Estado, IReadOnlyList<string> Unidades,
    DateOnly? FechaLimite, DateTimeOffset? AtendidoEn, string? Respuesta, DateOnly? RespondidoEn, bool PuedeOpinar = false);
public sealed record CiudadanoSesionDto(string Token, DateTimeOffset ExpiraEn, string Nombre, string Correo);
public sealed record CiudadanoSolicitudDto(string Codigo, TipoSolicitud Tipo, string TipoNombre, string Asunto, EstadoSolicitud Estado, ResultadoSolicitud? Resultado,
    DateTimeOffset RecibidaEn, DateOnly Vence, DateTimeOffset? RespondidaEn, int Documentos);
public sealed record CiudadanoDocumentoDto(Guid Id, string Codigo, string Titulo, string? NombreArchivo, long Tamano);
public sealed record CiudadanoSolicitudDetalleDto(string Codigo, TipoSolicitud Tipo, string TipoNombre, string Asunto, string Detalle, EstadoSolicitud Estado,
    ResultadoSolicitud? Resultado, DateTimeOffset RecibidaEn, DateOnly Vence, int ProrrogaDias, string? MotivoProrroga, DateTimeOffset? RespondidaEn,
    string? Respuesta, string? Fundamento, IReadOnlyList<CiudadanoDocumentoDto> Documentos, bool PuedeOpinar = false,
    string? Prevencion = null, DateOnly? SubsanarAntes = null, string? Subsanacion = null,
    IReadOnlyList<HitoSolicitudDto>? Historial = null, string? Siguiente = null);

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
    internal const string ReclamoTipo = "tipo";
    internal static readonly PasswordHasher<CuentaCiudadana> Hasher = new(Microsoft.Extensions.Options.Options.Create(new PasswordHasherOptions { IterationCount = ServicioContrasenas.Iteraciones }));
    internal static readonly string HashFicticio = Hasher.HashPassword(new CuentaCiudadana { Correo = "-", NombreCompleto = "-", HashContrasena = "-" }, Guid.NewGuid().ToString());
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
        // Sin cuenta: presentar (con confirmación del correo) y consultar con número y clave.
        p.MapPost("/sin-cuenta/solicitudes", PresentarSinCuenta);
        p.MapPost("/sin-cuenta/solicitudes/{id:guid}/confirmar", ConfirmarSinCuenta);
        p.MapPost("/sin-cuenta/solicitudes/{id:guid}/adjuntos", AdjuntarSinCuenta).DisableAntiforgery();
        p.MapDelete("/sin-cuenta/solicitudes/{id:guid}/adjuntos/{adjunto:guid}", QuitarAdjuntoSinCuenta);
        p.MapPost("/consulta", ConsultarSinCuenta);
        p.MapPost("/encuesta", Opinar);
        p.MapPost("/consulta/documentos/{documentoId:guid}", DescargarSinCuenta);
        // Canales móviles habilitados (SMS/WhatsApp): el portal solo los ofrece si la institución los configuró.
        app.MapGet("/api/ciudadano/canales", (IProveedorMensajeria m) => Results.Ok(new { canales = m.Canales })).WithTags("Portal ciudadano").AllowAnonymous();

        var g = app.MapGroup("/api/ciudadano").WithTags("Portal ciudadano")
            .RequireAuthorization(new AuthorizationPolicyBuilder(Esquema).RequireAuthenticatedUser().RequireClaim(ReclamoTipo, "ciudadano").Build());
        g.MapGet("/yo", Yo);
        g.MapPut("/yo/avisos", CambiarAvisos);
        g.MapGet("/yo/datos", (HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct) => PrivacidadApi.MisDatosAsync(Cuenta(http.User), db, bitacora, ct));
        g.MapGet("/solicitudes", MisSolicitudes);
        g.MapPost("/solicitudes", Solicitar).RequireRateLimiting("auth");
        g.MapGet("/solicitudes/{codigo}", MiSolicitud);
        g.MapPost("/solicitudes/{codigo}/subsanar", Subsanar);
        g.MapGet("/solicitudes/{codigo}/documentos/{documentoId:guid}", Descargar);
        g.MapPost("/solicitudes/{codigo}/adjuntos", AdjuntarConCuenta).DisableAntiforgery();
        // Gobiernos locales: acceso a expedientes (lista de municipalidades, solicitud, consulta).
        AccesosMunicipalesApi.MapearPortal(p, g);
        PermisosEntesApi.MapearPortal(g);
        PortalBuzonApi.Mapear(g);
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

    private static Task<bool> EnviarAsync(HttpContext http, string para, string nombre, string asunto, string titulo, string cuerpo, string? codigo, string? enlace, CancellationToken ct,
        string tipo = "cuenta", Guid? cuenta = null, Guid? solicitud = null)
        => EnviarAsync(http.RequestServices, para, nombre, asunto, titulo, cuerpo, codigo, enlace, ct, tipo, cuenta, solicitud);

    /// <summary>Correo inmediato al ciudadano (no pasa por la cola de avisos internos, que es por usuario del sistema).</summary>
    internal static async Task<bool> EnviarAsync(IServiceProvider sp, string para, string nombre, string asunto, string titulo, string cuerpo, string? codigo, string? enlace, CancellationToken ct,
        string tipo = "cuenta", Guid? cuenta = null, Guid? solicitud = null, string textoBoton = "Abrir el portal")
    {
        var correo = sp.GetRequiredService<IProveedorCorreo>();
        var parametros = sp.GetRequiredService<IServicioParametros>();
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("PortalCiudadano");
        if (solicitud is { } sid && tipo.StartsWith("solicitud.", StringComparison.Ordinal)) await AvisarMovilAsync(sp, sid, titulo, enlace, log, ct);
        // Push a los celulares de la cuenta (portal instalado como app). Nunca lleva códigos de verificación.
        if (codigo is null && !tipo.StartsWith("cuenta", StringComparison.Ordinal))
        {
            var destino = cuenta;
            if (destino is null && solicitud is { } sol)
                destino = await sp.GetRequiredService<SgdiDbContext>().Solicitudes.AsNoTracking().Where(x => x.Id == sol).Select(x => x.CuentaCiudadanaId).FirstOrDefaultAsync(ct);
            if (destino is { } cid) await PortalAppCiudadano.EnviarAsync(sp, cid, titulo, cuerpo, enlace, ct);
        }
        if (!correo.Configurado)
        {
            if (sp.GetRequiredService<IHostEnvironment>().IsDevelopment()) log.LogWarning("Correo sin configurar. Código para {Correo}: {Codigo} {Enlace}", para, codigo, enlace);
            await RegistrarCorreoAsync(sp, para, nombre, asunto, tipo, cuenta, solicitud, null, "El servicio de correo no está configurado.", ct);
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
            $"<p style=\"margin:20px 0\"><a href=\"{E(url + enlace)}\" style=\"background:{E(color)};color:#fff;padding:10px 18px;border-radius:8px;text-decoration:none;font-weight:600\">{E(textoBoton)}</a></p>";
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
            await RegistrarCorreoAsync(sp, para, nombre, asunto, tipo, cuenta, solicitud, idExterno ?? "", null, ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "No se pudo enviar el correo del portal ciudadano a {Correo}", para);
            if ((codigo is not null || enlace is not null) && sp.GetRequiredService<IHostEnvironment>().IsDevelopment())
                log.LogWarning("Código para {Correo}: {Codigo} {Enlace}", para, codigo, enlace);
            await RegistrarCorreoAsync(sp, para, nombre, asunto, tipo, cuenta, solicitud, null, ex.Message, ct);
            return false;
        }
    }

    /// <summary>
    /// Aviso corto por SMS o WhatsApp a quien eligió ese canal (además del correo). Nunca hace fallar la operación: si el canal
    /// ya no está habilitado o el proveedor rechaza el mensaje, queda en el registro y en la bitácora.
    /// </summary>
    internal static async Task AvisarMovilAsync(IServiceProvider sp, Guid solicitudId, string titulo, string? enlace, ILogger log, CancellationToken ct)
    {
        try
        {
            var mensajeria = sp.GetRequiredService<IProveedorMensajeria>();
            if (mensajeria.Canales.Count == 0) return;
            var db = sp.GetRequiredService<SgdiDbContext>();
            var s = await db.Solicitudes.AsNoTracking().Where(x => x.Id == solicitudId).Select(x => new { x.CanalAvisoMovil, x.SolicitanteTelefono }).FirstOrDefaultAsync(ct);
            if (s?.CanalAvisoMovil is not { } canal || string.IsNullOrWhiteSpace(s.SolicitanteTelefono)) return;
            var parametros = sp.GetRequiredService<IServicioParametros>();
            var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa";
            var url = (await parametros.TextoAsync(ClavesParametro.UrlPublica, ct))?.TrimEnd('/');
            var texto = $"{empresa}: {titulo}." + (enlace is not null && url is not null ? $" Detalle: {url}{enlace}" : " Detalle en el portal.");
            await EnviarMovilAsync(sp, canal, s.SolicitanteTelefono, texto, "Solicitud", solicitudId.ToString(), titulo, log, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al preparar el aviso móvil."); }
    }

    /// <summary>Envía un mensaje por SMS/WhatsApp y deja constancia en la bitácora (sin el número completo). Nunca lanza.</summary>
    internal static async Task<bool> EnviarMovilAsync(IServiceProvider sp, string canal, string telefono, string texto, string entidadTipo, string entidadId, string resumen,
        ILogger log, CancellationToken ct)
    {
        var mensajeria = sp.GetRequiredService<IProveedorMensajeria>();
        var bitacora = sp.GetRequiredService<IRegistroBitacora>();
        var numero = ProveedorMensajeria.Enmascarar(ProveedorMensajeria.Normalizar(telefono) ?? telefono);
        try
        {
            if (!mensajeria.Disponible(canal)) throw new InvalidOperationException($"El canal {canal} ya no está habilitado.");
            await mensajeria.EnviarAsync(canal, telefono, texto, ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "portal.aviso_movil", Descripcion: $"Aviso por {canal} a {numero}: {resumen}.",
                EntidadTipo: entidadTipo, EntidadId: entidadId), ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "No se pudo enviar el aviso por {Canal} ({Entidad} {Id})", canal, entidadTipo, entidadId);
            try
            {
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "portal.aviso_movil_fallido", Resultado: ResultadoEvento.Fallo,
                    Descripcion: $"No se pudo avisar por {canal} a {numero}: {ex.Message}", EntidadTipo: entidadTipo, EntidadId: entidadId), ct);
            }
            catch (Exception ex2) when (ex2 is not OperationCanceledException) { log.LogWarning(ex2, "No se pudo registrar el fallo del aviso móvil."); }
            return false;
        }
    }

    /// <summary>
    /// Deja constancia del envío en «Correos enviados» (pestaña Portal ciudadano). Usa un contexto propio para no guardar por
    /// accidente cambios pendientes de quien llama, y nunca hace fallar la operación del ciudadano.
    /// </summary>
    private static async Task RegistrarCorreoAsync(IServiceProvider sp, string para, string nombre, string asunto, string tipo, Guid? cuenta, Guid? solicitud,
        string? idExterno, string? error, CancellationToken ct)
    {
        try
        {
            await using var alcance = sp.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();
            var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
            db.CorreosPortal.Add(new CorreoPortal
            {
                CreadoEn = sp.GetRequiredService<TimeProvider>().GetUtcNow(), Para = Corte(para, 254), Nombre = Corte(nombre, 200),
                Asunto = Corte(asunto, 300), Tipo = tipo, Enviado = error is null, Error = error is null ? null : Corte(error, 1000),
                IdCorreoExterno = string.IsNullOrEmpty(idExterno) ? null : Corte(idExterno, 200), CuentaCiudadanaId = cuenta, SolicitudId = solicitud,
            });
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sp.GetRequiredService<ILoggerFactory>().CreateLogger("PortalCiudadano").LogWarning(ex, "No se pudo registrar el correo del portal a {Correo}", para);
        }
        static string Corte(string s, int n) => s.Length <= n ? s : s[..n];
    }

    private static async Task<IResult> Registrar(CiudadanoRegistro s, HttpContext http, SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora,
        Microsoft.AspNetCore.DataProtection.IDataProtectionProvider proteccion, TimeProvider reloj, CancellationToken ct)
    {
        if (!s.AceptaCondiciones) return Respuestas.Validacion("aceptaCondiciones", "Debe aceptar el tratamiento de sus datos para crear la cuenta.");
        if (await ValidarContrasenaAsync(s.Contrasena, parametros, ct) is { } malo) return Respuestas.Validacion("contrasena", malo);
        var correo = Normalizar(s.Correo);
        var ahora = reloj.GetUtcNow();
        // Cuenta nueva desde el ingreso con Firma Digital: la cédula y el nombre son los del certificado.
        IdentidadFirma? firma = null;
        if (!string.IsNullOrWhiteSpace(s.TicketFirma))
        {
            firma = PortalFirmaApi.LeerTicket(proteccion, s.TicketFirma);
            if (firma is null) return Respuestas.Validacion("ticketFirma", "La identificación con la tarjeta venció. Vuelva a ingresar con Firma Digital.");
            if (await db.CuentasCiudadanas.AnyAsync(x => x.CedulaFirma == firma.Cedula && x.CorreoVerificadoEn != null, ct))
                return Respuestas.Validacion("ticketFirma", "Su Firma Digital ya está vinculada a una cuenta. Ingrese con la tarjeta.");
        }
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
        c.NombreCompleto = firma is { Nombre.Length: > 0 } ? firma.Nombre : s.NombreCompleto.Trim();
        c.Identificacion = firma?.Cedula ?? (string.IsNullOrWhiteSpace(s.Identificacion) ? null : s.Identificacion.Trim());
        if (firma is not null)
            foreach (var vieja in await db.CuentasCiudadanas.Where(x => x.CedulaFirma == firma.Cedula && x.Id != c.Id).ToListAsync(ct)) { vieja.CedulaFirma = null; vieja.FirmaVinculadaEn = null; }
        c.CedulaFirma = firma?.Cedula;
        c.FirmaVinculadaEn = firma is null ? null : ahora;
        c.Telefono = string.IsNullOrWhiteSpace(s.Telefono) ? null : s.Telefono.Trim();
        c.HashContrasena = Hasher.HashPassword(c, s.Contrasena);
        var codigo = NuevoCodigo(c, "verificar", ahora);
        await db.SaveChangesAsync(ct);
        await PrivacidadApi.RegistrarConsentimientoAsync(db, c.Id, correo, "Cuenta del portal ciudadano: atender sus solicitudes y avisarle de su trámite",
            http.Connection.RemoteIpAddress?.ToString(), reloj.GetUtcNow(), ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "ciudadano.registro", Descripcion: $"Registro en el portal ciudadano de {correo}{(firma is null ? "" : " con Firma Digital")}.",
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

    internal static CiudadanoSesionDto Emitir(CuentaCiudadana c, OpcionesJwt jwt, DateTimeOffset ahora)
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

    internal static Guid Cuenta(ClaimsPrincipal u) => Guid.Parse(u.FindFirstValue(ReclamoCuenta)!);
    internal static Guid CuentaDe(ClaimsPrincipal u) => Cuenta(u);

    // ───────────── Solicitudes ─────────────

    private static async Task<IResult> Yo(HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var id = Cuenta(http.User);
        var c = await db.CuentasCiudadanas.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.NombreCompleto, x.Correo, x.Identificacion, x.Telefono, x.CanalAvisoMovil, x.CreadoEn }).FirstAsync(ct);
        return Results.Ok(c);
    }

    /// <summary>Valida el canal móvil pedido: debe estar habilitado y haber un teléfono válido.</summary>
    private static IResult? ValidarCanal(string? canal, string? telefono, IProveedorMensajeria mensajeria)
    {
        if (string.IsNullOrWhiteSpace(canal)) return null;
        if (!CanalesMoviles.Valido(canal) || !mensajeria.Disponible(canal)) return Respuestas.Validacion("canalAvisoMovil", "Ese canal de aviso no está disponible.");
        if (ProveedorMensajeria.Normalizar(telefono) is null) return Respuestas.Validacion("telefono", "Indique un teléfono válido para recibir los avisos.");
        return null;
    }

    private static async Task<IResult> CambiarAvisos(CiudadanoAvisos s, HttpContext http, SgdiDbContext db, IProveedorMensajeria mensajeria, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (ValidarCanal(s.CanalAvisoMovil, s.Telefono, mensajeria) is { } error) return error;
        var id = Cuenta(http.User);
        var c = await db.CuentasCiudadanas.FirstAsync(x => x.Id == id, ct);
        c.Telefono = string.IsNullOrWhiteSpace(s.Telefono) ? null : s.Telefono.Trim();
        c.CanalAvisoMovil = string.IsNullOrWhiteSpace(s.CanalAvisoMovil) ? null : s.CanalAvisoMovil;
        // Las solicitudes en curso siguen la nueva preferencia.
        foreach (var sol in await db.Solicitudes.Where(x => x.CuentaCiudadanaId == id && x.Estado != EstadoSolicitud.Atendida && x.Estado != EstadoSolicitud.Rechazada).ToListAsync(ct))
        { sol.CanalAvisoMovil = c.CanalAvisoMovil; sol.SolicitanteTelefono = c.Telefono; }
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "portal.avisos", Descripcion: $"La persona ciudadana cambió sus avisos: {c.CanalAvisoMovil ?? "solo correo"}.",
            EntidadTipo: "CuentaCiudadana", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> MisSolicitudes(HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var id = Cuenta(http.User);
        var lista = await db.Solicitudes.AsNoTracking().Where(s => s.CuentaCiudadanaId == id).OrderByDescending(s => s.RecibidaEn)
            .Select(s => new { s.Codigo, s.Tipo, s.Asunto, s.Estado, s.Resultado, s.RecibidaEn, s.Vence, s.RespondidaEn, Documentos = s.Documentos.Count, Tramite = s.Tramite != null ? s.Tramite.Nombre : null }).ToListAsync(ct);
        return Results.Ok(lista.Select(s => new CiudadanoSolicitudDto(s.Codigo, s.Tipo, s.Tramite ?? SolicitudesApi.NombreTipo(s.Tipo), s.Asunto, s.Estado, s.Resultado, s.RecibidaEn, s.Vence,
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
        // Trámite del catálogo: se presenta como derecho de petición, con su plazo, su unidad y sus campos propios.
        TramitePortal? tramite = null;
        string? datosTramite = null, textoTramite = null;
        if (s.TramiteId is { } tid)
        {
            tramite = await db.TramitesPortal.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tid && t.Activo, ct);
            if (tramite is null) return Respuestas.Validacion("tramiteId", "Ese trámite ya no está disponible.");
            var (errores, limpios, texto) = TramitesPortalApi.RevisarDatos(tramite, s.Datos);
            if (errores.Count > 0) return Results.ValidationProblem(errores, title: "Hay datos por corregir.");
            datosTramite = System.Text.Json.JsonSerializer.Serialize(limpios);
            textoTramite = texto;
        }
        var tipo = tramite is null ? s.Tipo : TipoSolicitud.Peticion;
        var plazo = tramite?.PlazoDias ?? await SolicitudesApi.PlazoAsync(tipo, parametros, ct);
        var feriados = await db.Feriados.AsNoTracking().ToListAsync(ct);
        var detalle = s.Detalle.Trim();
        if (textoTramite is not null) detalle = (detalle + "\n\n" + textoTramite)[..Math.Min(8000, detalle.Length + 2 + textoTramite.Length)];
        var sol = new SolicitudInformacion
        {
            Codigo = await consecutivos.SiguienteAsync("solicitud", ct), Tipo = tipo, TramiteId = tramite?.Id, DatosTramite = datosTramite, UnidadId = tramite?.UnidadId, SolicitanteNombre = c.NombreCompleto, SolicitanteIdentificacion = c.Identificacion,
            SolicitanteCorreo = c.Correo, SolicitanteTelefono = c.Telefono, MedioNotificacion = string.IsNullOrWhiteSpace(s.MedioNotificacion) ? "Correo y portal ciudadano" : s.MedioNotificacion.Trim(),
            Canal = Canal, Asunto = s.Asunto.Trim(), Detalle = detalle, RecibidaEn = ahora, PlazoDias = plazo, Vence = CalendarioHabil.Sumar(hoy, plazo, feriados),
            CreadoPor = Guid.Empty, CuentaCiudadanaId = id, CanalAvisoMovil = c.Telefono is null ? null : c.CanalAvisoMovil,
        };
        db.Solicitudes.Add(sol);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "solicitud.registro",
            Descripcion: $"Solicitud {sol.Codigo} ({tramite?.Nombre ?? SolicitudesApi.NombreTipo(sol.Tipo)}) presentada en el portal ciudadano por {c.Correo}; vence el {sol.Vence:yyyy-MM-dd} ({plazo} días hábiles).",
            EntidadTipo: "SolicitudInformacion", EntidadId: sol.Id.ToString(), Usuario: "ciudadano:" + c.Correo), ct);
        await avisos.APermisoAsync(Permisos.SolicitudesGestionar, new Aviso("solicitud.portal", (ClasificadorUrgencia.Evaluar(sol.Asunto, sol.Detalle) is (true, var urg) ? $"URGENTE ({urg}): " : "") + $"Solicitud nueva del portal: {sol.Codigo}",
            $"{tramite?.Nombre ?? SolicitudesApi.NombreTipo(sol.Tipo)}: {sol.Asunto}. Vence el {sol.Vence:dd/MM/yyyy}.", $"/solicitudes/{sol.Id}"), null, ct);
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
        return Results.Ok(await DetalleAsync(db, s, ct));
    }

    private static async Task<CiudadanoSolicitudDetalleDto> DetalleAsync(SgdiDbContext db, SolicitudInformacion s, CancellationToken ct)
    {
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
        var idTexto = s.Id.ToString();
        var eventos = await db.Bitacora.AsNoTracking()
            .Where(e => (e.EntidadTipo == "SolicitudInformacion" || e.EntidadTipo == "Solicitud") && e.EntidadId == idTexto && HistorialSolicitud.Acciones.Contains(e.Accion))
            .OrderBy(e => e.Fecha).Take(100).Select(e => new { e.Accion, e.Fecha }).ToListAsync(ct);
        var unidad = s.UnidadId is { } uid ? await db.Unidades.AsNoTracking().Where(u => u.Id == uid).Select(u => u.Nombre).FirstOrDefaultAsync(ct) : null;
        var (historial, siguiente) = HistorialSolicitud.Armar(s, eventos.Select(e => (e.Accion, e.Fecha)), unidad);
        var nombreTramite = s.TramiteId is { } tr ? await db.TramitesPortal.AsNoTracking().Where(t => t.Id == tr).Select(t => t.Nombre).FirstOrDefaultAsync(ct) : null;
        return new CiudadanoSolicitudDetalleDto(s.Codigo, s.Tipo, nombreTramite ?? SolicitudesApi.NombreTipo(s.Tipo), s.Asunto, s.Detalle, s.Estado, s.Resultado, s.RecibidaEn, s.Vence,
            s.ProrrogaDias, s.ProrrogaDias > 0 ? s.MotivoProrroga : null, s.RespondidaEn, cerrada ? s.Respuesta : null, cerrada ? s.Fundamento : null, docs,
            s.Estado is EstadoSolicitud.Atendida or EstadoSolicitud.Rechazada && !await db.Encuestas.AnyAsync(e => e.SolicitudId == s.Id, ct),
            s.Prevencion, s.SubsanarAntes, s.Subsanacion, historial, siguiente);
    }

    /// <summary>Solo documentos entregados en una solicitud atendida de la propia cuenta, de nivel público y vigentes.</summary>
    private static async Task<IResult> Descargar(string codigo, Guid documentoId, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var id = Cuenta(http.User);
        return await EntregarAsync(db.Solicitudes.AsNoTracking().Where(s => s.Codigo == codigo && s.CuentaCiudadanaId == id), codigo, documentoId, http, db, almacenamiento, bitacora,
            http.User.FindFirstValue("unique_name"), ct);
    }

    private static async Task<IResult> EntregarAsync(IQueryable<SolicitudInformacion> solicitud, string codigo, Guid documentoId, HttpContext http, SgdiDbContext db,
        ServicioAlmacenamiento almacenamiento, IRegistroBitacora bitacora, string? usuario, CancellationToken ct)
    {
        var entregado = await solicitud.AnyAsync(s => s.Estado == EstadoSolicitud.Atendida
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
            EntidadTipo: "Documento", EntidadId: documentoId.ToString(), Usuario: usuario), ct);
        http.Response.Headers.CacheControl = "no-store";
        return Results.File(ms.ToArray(), v.TipoContenido, v.NombreArchivo);
    }

    // ───────────── Sin cuenta ─────────────

    /// <summary>Vigencia del código que confirma una presentación sin cuenta.</summary>
    private static readonly TimeSpan VigenciaPresentacion = TimeSpan.FromMinutes(30);
    private const string AlfabetoClave = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    /// <summary>Clave de consulta nueva (10 caracteres sin ambigüedades: sin 0/O ni 1/I/L) y su huella para guardar.</summary>
    public static (string Clave, string Huella) NuevaClave(string codigo)
    {
        var clave = string.Create(10, 0, (span, _) => { for (var i = 0; i < span.Length; i++) span[i] = AlfabetoClave[RandomNumberGenerator.GetInt32(AlfabetoClave.Length)]; });
        return (clave, HuellaClave(codigo, clave));
    }

    internal static string HuellaClave(string codigo, string clave)
        => Huellas.Sha256("consulta:" + codigo.Trim().ToUpperInvariant() + ":" + clave.Trim().Replace("-", "").Replace(" ", "").ToUpperInvariant());

    /// <summary>Muestra la clave en dos grupos (ABCDE-FGHJK) para dictarla o copiarla sin errores.</summary>
    public static string Formato(string clave) => clave.Length == 10 ? clave[..5] + "-" + clave[5..] : clave;

    /// <summary>
    /// Paso 1 sin cuenta: guarda la solicitud como pendiente y envía un código al correo. Hasta confirmarlo no se registra:
    /// así nadie presenta a nombre de un correo ajeno. Máximo 3 por correo en 24 horas.
    /// </summary>
    private static async Task<IResult> PresentarSinCuenta(SinCuentaSolicitud s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj,
        IProveedorMensajeria mensajeria, CancellationToken ct)
    {
        if (!Enum.IsDefined(s.Tipo)) return Respuestas.Validacion("tipo", "Tipo de solicitud no válido.");
        if (ValidarCanal(s.CanalAvisoMovil, s.Telefono, mensajeria) is { } errorCanal) return errorCanal;
        if (!s.AceptaCondiciones) return Respuestas.Validacion("aceptaCondiciones", "Debe aceptar el tratamiento de sus datos para presentar la solicitud.");
        var correo = Normalizar(s.Correo);
        var ahora = reloj.GetUtcNow();
        if (await db.PresentacionesPortal.CountAsync(x => x.Correo == correo && x.CreadaEn > ahora.AddDays(-1), ct) >= 3)
            return Respuestas.Error("Alcanzó el máximo de 3 solicitudes sin cuenta en 24 horas con este correo. Intente mañana o cree una cuenta en el portal.", 429);
        var id = Guid.NewGuid();
        var codigo = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        db.PresentacionesPortal.Add(new PresentacionPortal
        {
            Id = id, Tipo = s.Tipo, Nombre = s.Nombre.Trim(), Identificacion = s.Identificacion?.Trim(), Correo = correo, Telefono = s.Telefono?.Trim(),
            CanalAvisoMovil = string.IsNullOrWhiteSpace(s.CanalAvisoMovil) ? null : s.CanalAvisoMovil,
            Asunto = s.Asunto.Trim(), Detalle = s.Detalle.Trim(), MedioNotificacion = s.MedioNotificacion?.Trim(),
            CodigoHuella = Huellas.Sha256(id + ":presentar:" + codigo), CreadaEn = ahora, Vence = ahora + VigenciaPresentacion,
        });
        // Limpieza de lo no confirmado que ya venció (con sus adjuntos).
        var vencidas = await db.PresentacionesPortal.Where(x => x.SolicitudId == null && x.Vence < ahora.AddDays(-2)).Take(200).ToListAsync(ct);
        if (vencidas.Count > 0)
        {
            var ids = vencidas.Select(x => (Guid?)x.Id).ToList();
            var huerfanos = await db.AdjuntosSolicitud.Where(a => a.SolicitudId == null && ids.Contains(a.PresentacionId)).ToListAsync(ct);
            var almacenamiento = http.RequestServices.GetRequiredService<ServicioAlmacenamiento>();
            foreach (var a in huerfanos) await almacenamiento.EliminarArchivoAsync(a.Archivo, ct);
            db.AdjuntosSolicitud.RemoveRange(huerfanos);
            db.PresentacionesPortal.RemoveRange(vencidas);
        }
        await db.SaveChangesAsync(ct);
        await EnviarAsync(http, correo, s.Nombre.Trim(), "Confirme su solicitud", "Confirme su solicitud",
            $"Recibimos una solicitud a su nombre: «{s.Asunto.Trim()}». Para registrarla, escriba este código en el portal. Vence en 30 minutos.", codigo, null, ct, "solicitud.confirmacion");
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "solicitud.presentacion_sin_cuenta",
            Descripcion: $"Solicitud sin cuenta pendiente de confirmar el correo {correo}.", EntidadTipo: "PresentacionPortal", EntidadId: id.ToString(), Usuario: "ciudadano:" + correo), ct);
        return Results.Accepted(value: new { id, mensaje = "Le enviamos un código al correo. Escríbalo para registrar la solicitud." });
    }

    /// <summary>Paso 2 sin cuenta: con el código correcto se registra la solicitud y se entrega su número y la clave de consulta.</summary>
    private static async Task<IResult> ConfirmarSinCuenta(Guid id, SinCuentaConfirmar s, HttpContext http, SgdiDbContext db, ServicioConsecutivos consecutivos,
        IServicioParametros parametros, IRegistroBitacora bitacora, ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var pr = await db.PresentacionesPortal.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (pr is null || pr.SolicitudId is not null || pr.Vence < ahora || pr.Intentos >= 5) return Respuestas.Validacion("codigo", "El código no es válido o ya venció. Presente la solicitud de nuevo.");
        pr.Intentos++;
        var esperado = Huellas.Sha256(pr.Id + ":presentar:" + s.Codigo.Trim());
        if (!CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(esperado), System.Text.Encoding.ASCII.GetBytes(pr.CodigoHuella)))
        {
            await db.SaveChangesAsync(ct);
            return Respuestas.Validacion("codigo", pr.Intentos >= 5 ? "Agotó los intentos. Presente la solicitud de nuevo." : "El código no es correcto.");
        }
        var hoy = await SolicitudesApi.HoyAsync(parametros, reloj, ct);
        var plazo = await SolicitudesApi.PlazoAsync(pr.Tipo, parametros, ct);
        var feriados = await db.Feriados.AsNoTracking().ToListAsync(ct);
        var numero = await consecutivos.SiguienteAsync("solicitud", ct);
        var (clave, huella) = NuevaClave(numero);
        var sol = new SolicitudInformacion
        {
            Codigo = numero, Tipo = pr.Tipo, SolicitanteNombre = pr.Nombre, SolicitanteIdentificacion = pr.Identificacion, SolicitanteCorreo = pr.Correo,
            SolicitanteTelefono = pr.Telefono, CanalAvisoMovil = pr.CanalAvisoMovil, MedioNotificacion = string.IsNullOrWhiteSpace(pr.MedioNotificacion) ? "Correo electrónico" : pr.MedioNotificacion,
            Canal = Canal + " (sin cuenta)", Asunto = pr.Asunto, Detalle = pr.Detalle, RecibidaEn = ahora, PlazoDias = plazo, Vence = CalendarioHabil.Sumar(hoy, plazo, feriados),
            CreadoPor = Guid.Empty, ClaveConsultaHuella = huella,
        };
        db.Solicitudes.Add(sol);
        pr.SolicitudId = sol.Id;
        foreach (var a in await db.AdjuntosSolicitud.Where(a => a.PresentacionId == pr.Id).ToListAsync(ct)) a.SolicitudId = sol.Id;
        await db.SaveChangesAsync(ct);
        await PrivacidadApi.RegistrarConsentimientoAsync(db, null, pr.Correo, $"Solicitud {sol.Codigo} presentada sin cuenta: atenderla y comunicar la respuesta",
            http.Connection.RemoteIpAddress?.ToString(), ahora, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "solicitud.registro",
            Descripcion: $"Solicitud {sol.Codigo} ({SolicitudesApi.NombreTipo(sol.Tipo)}) presentada en el portal sin cuenta por {pr.Correo} (correo confirmado); vence el {sol.Vence:yyyy-MM-dd} ({plazo} días hábiles).",
            EntidadTipo: "SolicitudInformacion", EntidadId: sol.Id.ToString(), Usuario: "ciudadano:" + pr.Correo), ct);
        await avisos.APermisoAsync(Permisos.SolicitudesGestionar, new Aviso("solicitud.portal", (ClasificadorUrgencia.Evaluar(sol.Asunto, sol.Detalle) is (true, var urg) ? $"URGENTE ({urg}): " : "") + $"Solicitud nueva del portal: {sol.Codigo}",
            $"{SolicitudesApi.NombreTipo(sol.Tipo)}: {sol.Asunto}. Vence el {sol.Vence:dd/MM/yyyy}.", $"/solicitudes/{sol.Id}"), null, ct);
        await EnviarAsync(http, pr.Correo, pr.Nombre, $"Recibimos su solicitud {sol.Codigo}", $"Solicitud {sol.Codigo} recibida",
            $"Registramos su solicitud «{sol.Asunto}». El plazo de respuesta vence el {sol.Vence:dd/MM/yyyy}. Para consultar su estado sin cuenta use el número {sol.Codigo} y la clave {Formato(clave)}. Guárdela: no se la volveremos a mostrar. Le avisaremos por correo cuando esté atendida.",
            null, "/portal/consulta", ct, "solicitud.recibo", null, sol.Id);
        return Results.Created($"/api/ciudadano/consulta", new { sol.Codigo, clave = Formato(clave), sol.Vence });
    }

    public const int MaxAdjuntos = 3;
    public const int MaxAdjuntoMb = 10;

    /// <summary>PDF, JPG o PNG reconocidos por su contenido (no por el nombre): devuelve la extensión y el tipo, o null.</summary>
    public static (string Ext, string Tipo)? TipoAdjunto(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 5 && b[..5].SequenceEqual("%PDF-"u8)) return ("pdf", "application/pdf");
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return ("jpg", "image/jpeg");
        if (b.Length >= 8 && b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return ("png", "image/png");
        return null;
    }

    /// <summary>
    /// Adjunto de una presentación sin cuenta aún sin confirmar: PDF, JPG o PNG (se verifica el contenido), hasta 3 de 10 MB.
    /// Se guarda cifrado; al confirmar el correo pasa a la solicitud.
    /// </summary>
    private static async Task<IResult> AdjuntarSinCuenta(Guid id, HttpRequest req, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, TimeProvider reloj, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var pr = await db.PresentacionesPortal.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (pr is null || pr.SolicitudId is not null || pr.Vence < ahora) return Respuestas.NoEncontrado("La solicitud pendiente");
        if (!req.HasFormContentType) return Respuestas.Validacion("archivo", "Adjunte un archivo.");
        if (await db.AdjuntosSolicitud.CountAsync(a => a.PresentacionId == id, ct) >= MaxAdjuntos)
            return Respuestas.Validacion("archivo", $"Puede adjuntar hasta {MaxAdjuntos} archivos.");
        var (bytes, original, error) = await ArchivoDelFormularioAsync(await req.ReadFormAsync(ct), ct);
        if (error is not null) return error;
        if (TipoAdjunto(bytes!) is not { } tipo) return Respuestas.Validacion("archivo", "Solo se aceptan archivos PDF, JPG o PNG.");
        if (await RevisarAntivirusAsync(req.HttpContext, db, bytes!, $"portal: adjunto de una solicitud sin cuenta ({pr.Correo})", ct) is { } rechazo) return rechazo;
        var nombre = Documentos.NombreSeguro(original);
        if (!nombre.EndsWith("." + tipo.Ext, StringComparison.OrdinalIgnoreCase) && !(tipo.Ext == "jpg" && nombre.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)))
            nombre = Path.GetFileNameWithoutExtension(nombre) + "." + tipo.Ext;
        // Pueden traer datos personales: se guardan con la regla de lo confidencial.
        var cifrado = await almacenamiento.GuardarArchivoAsync(bytes!, NivelesAcceso.Confidencial, ct);
        var a = new AdjuntoSolicitud { PresentacionId = id, NombreArchivo = nombre, TipoContenido = tipo.Tipo, Archivo = cifrado, CreadoEn = ahora };
        db.AdjuntosSolicitud.Add(a);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { a.Id, a.NombreArchivo, Tamano = bytes!.Length });
    }

    /// <summary>Antivirus obligatorio para lo que llega del portal; si detecta algo, queda en el registro de bloqueos.</summary>
    private static async Task<IResult?> RevisarAntivirusAsync(HttpContext http, SgdiDbContext db, byte[] bytes, string origen, CancellationToken ct)
    {
        if (await AccesosMunicipalesApi.AnalizarAsync(http, bytes, ct) is not { } bloqueo) return null;
        if (bloqueo.Amenaza is { } amenaza)
            await BloqueosAntivirus.RegistrarAsync(db, http.RequestServices.GetRequiredService<IRegistroBitacora>(), http.RequestServices.GetRequiredService<ServicioNotificaciones>(),
                amenaza, origen, null, http.User.FindFirstValue("unique_name"), ct);
        return bloqueo.Resultado;
    }

    public const int MaxPaginasFoto = 20;

    /// <summary>
    /// El archivo del formulario: «archivo» (PDF, JPG o PNG) o varias «paginas» (fotos de un documento tomadas con el celular),
    /// que se unen en un solo PDF, una página por foto.
    /// </summary>
    private static async Task<(byte[]? Bytes, string Nombre, IResult? Error)> ArchivoDelFormularioAsync(IFormCollection form, CancellationToken ct)
    {
        var limite = MaxAdjuntoMb * 1024L * 1024L;
        var paginas = form.Files.GetFiles("paginas");
        if (paginas.Count > 0)
        {
            if (paginas.Count > MaxPaginasFoto) return (null, "", Respuestas.Validacion("archivo", $"Se admiten hasta {MaxPaginasFoto} fotos por documento."));
            var imagenes = new List<byte[]>();
            foreach (var f in paginas)
            {
                if (f.Length == 0 || f.Length > limite) return (null, "", Respuestas.Validacion("archivo", $"Cada foto debe pesar menos de {MaxAdjuntoMb} MB."));
                using var mp = new MemoryStream();
                await f.CopyToAsync(mp, ct);
                var b = mp.ToArray();
                if (!CapturaCamaraApi.EsJpeg(b) && !CapturaCamaraApi.EsPng(b)) return (null, "", Respuestas.Validacion("archivo", "Las fotos deben ser JPG o PNG."));
                imagenes.Add(b);
            }
            var pdf = CapturaCamaraApi.ArmarPdf(imagenes, "Documento fotografiado");
            if (pdf.Length > limite) return (null, "", Respuestas.Validacion("archivo", $"El PDF de las fotos supera {MaxAdjuntoMb} MB. Tome menos fotos o con menor resolución."));
            var titulo = form["titulo"].ToString().Trim();
            return (pdf, (titulo.Length > 0 ? titulo : "documento-fotografiado") + ".pdf", null);
        }
        var archivo = form.Files.GetFile("archivo");
        if (archivo is null || archivo.Length == 0) return (null, "", Respuestas.Validacion("archivo", "Adjunte un archivo."));
        if (archivo.Length > limite) return (null, "", Respuestas.Validacion("archivo", $"El archivo supera el máximo de {MaxAdjuntoMb} MB."));
        using var ms = new MemoryStream();
        await archivo.CopyToAsync(ms, ct);
        return (ms.ToArray(), archivo.FileName, null);
    }

    /// <summary>Máximo de adjuntos de una solicitud con cuenta: los de la presentación y los de una aclaración.</summary>
    public const int MaxAdjuntosConCuenta = 6;

    /// <summary>
    /// Adjunto a una solicitud propia que sigue abierta (al presentarla, o al aclarar una prevención): foto tomada con el
    /// celular, un PDF o un archivo compartido hacia el portal. Pasa por el antivirus y se guarda como confidencial.
    /// </summary>
    private static async Task<IResult> AdjuntarConCuenta(string codigo, HttpRequest req, SgdiDbContext db, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var yo = Cuenta(req.HttpContext.User);
        var sol = await db.Solicitudes.AsNoTracking().FirstOrDefaultAsync(x => x.Codigo == codigo && x.CuentaCiudadanaId == yo, ct);
        if (sol is null) return Respuestas.NoEncontrado("La solicitud");
        if (sol.Estado is not (EstadoSolicitud.Recibida or EstadoSolicitud.EnTramite or EstadoSolicitud.Prevenida))
            return Respuestas.Error("La solicitud ya se cerró: no admite más archivos.", 409);
        if (!req.HasFormContentType) return Respuestas.Validacion("archivo", "Adjunte un archivo.");
        if (await db.AdjuntosSolicitud.CountAsync(a => a.SolicitudId == sol.Id, ct) >= MaxAdjuntosConCuenta)
            return Respuestas.Validacion("archivo", $"La solicitud ya tiene {MaxAdjuntosConCuenta} archivos.");
        var (leido, original, error) = await ArchivoDelFormularioAsync(await req.ReadFormAsync(ct), ct);
        if (error is not null) return error;
        var bytes = leido!;
        if (TipoAdjunto(bytes) is not { } tipo) return Respuestas.Validacion("archivo", "Solo se aceptan archivos PDF, JPG o PNG.");
        if (await RevisarAntivirusAsync(req.HttpContext, db, bytes, $"portal: adjunto de {sol.Codigo}", ct) is { } rechazo) return rechazo;
        var nombre = Documentos.NombreSeguro(original);
        if (!nombre.EndsWith("." + tipo.Ext, StringComparison.OrdinalIgnoreCase) && !(tipo.Ext == "jpg" && nombre.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)))
            nombre = Path.GetFileNameWithoutExtension(nombre) + "." + tipo.Ext;
        var a = new AdjuntoSolicitud { SolicitudId = sol.Id, NombreArchivo = nombre, TipoContenido = tipo.Tipo,
            Archivo = await almacenamiento.GuardarArchivoAsync(bytes, NivelesAcceso.Confidencial, ct), CreadoEn = reloj.GetUtcNow() };
        db.AdjuntosSolicitud.Add(a);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "solicitud.adjunto_portal", Descripcion: $"La persona adjuntó «{nombre}» a {sol.Codigo} desde el portal.",
            EntidadTipo: "Solicitud", EntidadId: sol.Id.ToString(), Usuario: req.HttpContext.User.FindFirstValue("unique_name")), ct);
        return Results.Ok(new { a.Id, a.NombreArchivo, Tamano = bytes.Length });
    }

    private static async Task<IResult> QuitarAdjuntoSinCuenta(Guid id, Guid adjunto, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        var a = await db.AdjuntosSolicitud.FirstOrDefaultAsync(x => x.Id == adjunto && x.PresentacionId == id && x.SolicitudId == null, ct);
        if (a is null) return Respuestas.NoEncontrado("El adjunto");
        await almacenamiento.EliminarArchivoAsync(a.Archivo, ct);
        db.AdjuntosSolicitud.Remove(a);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    /// <summary>Consulta sin cuenta con número y clave. Ante cualquier fallo, la misma respuesta (no revela qué números existen).</summary>
    private static async Task<IResult> ConsultarSinCuenta(ConsultaSinCuenta c, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var s = await PorClaveAsync(db, c, ct);
        if (s is null && await DocumentoPorClaveAsync(db, c, ct) is { } doc)
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "documento.consulta_publica",
                Descripcion: $"Consulta sin cuenta del estado de {doc.Codigo} por quien lo presentó.", EntidadTipo: "Documento", EntidadId: doc.Id.ToString(), Usuario: "consulta:" + doc.Codigo), ct);
            http.Response.Headers.CacheControl = "no-store";
            var e = await EstadoDocumentoAsync(db, doc, ct);
            return Results.Ok(e with { PuedeOpinar = e.Estado is "Atendido" or "Respondido" && !await db.Encuestas.AnyAsync(x => x.DocumentoId == doc.Id, ct) });
        }
        if (s is null)
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "solicitud.consulta_fallida", ResultadoEvento.Fallo, SeveridadEvento.Info,
                $"Consulta sin cuenta con número o clave incorrectos ({Recortar(c.Codigo, 30)}).", Usuario: "anonimo"), ct);
            return Respuestas.Validacion("clave", "El número o la clave no coinciden.");
        }
        http.Response.Headers.CacheControl = "no-store";
        return Results.Ok(await DetalleAsync(db, s, ct));
    }

    private static async Task<IResult> DescargarSinCuenta(Guid documentoId, ConsultaSinCuenta c, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var s = await PorClaveAsync(db, c, ct);
        if (s is null) return Respuestas.NoEncontrado("El documento");
        return await EntregarAsync(db.Solicitudes.AsNoTracking().Where(x => x.Id == s.Id), s.Codigo, documentoId, http, db, almacenamiento, bitacora, "consulta:" + s.Codigo, ct);
    }

    private static async Task<SolicitudInformacion?> PorClaveAsync(SgdiDbContext db, ConsultaSinCuenta c, CancellationToken ct)
    {
        var codigo = c.Codigo.Trim().ToUpperInvariant();
        var s = await db.Solicitudes.AsNoTracking().Include(x => x.Documentos).ThenInclude(d => d.Documento)
            .FirstOrDefaultAsync(x => x.Codigo.ToUpper() == codigo && x.ClaveConsultaHuella != null, ct);
        var esperado = HuellaClave(s?.Codigo ?? codigo, c.Clave);
        // Comparación de tiempo constante incluso si el número no existe.
        var guardada = s?.ClaveConsultaHuella ?? new string('0', esperado.Length);
        return CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(esperado), System.Text.Encoding.ASCII.GetBytes(guardada)) && s is not null ? s : null;
    }

    private static string Recortar(string t, int n) => t.Length <= n ? t : t[..n];

    /// <summary>
    /// Registra la opinión sobre una solicitud cerrada o un documento atendido. Con clave, sin cuenta; sin clave, la sesión del
    /// portal debe ser la dueña de la solicitud. Una sola vez por trámite.
    /// </summary>
    private static async Task<IResult> Opinar(EncuestaCiudadana s, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        Guid? solicitud = null, documento = null, unidad = null;
        if (!string.IsNullOrWhiteSpace(s.Clave))
        {
            var c = new ConsultaSinCuenta(s.Codigo, s.Clave);
            if (await PorClaveAsync(db, c, ct) is { } sol)
            {
                if (sol.Estado is not (EstadoSolicitud.Atendida or EstadoSolicitud.Rechazada)) return Respuestas.Error("Podrá opinar cuando la solicitud esté resuelta.", 409);
                (solicitud, unidad) = (sol.Id, sol.UnidadId);
            }
            else if (await DocumentoPorClaveAsync(db, c, ct) is { } doc)
            {
                var estado = await EstadoDocumentoAsync(db, doc, ct);
                if (estado.Estado is not ("Atendido" or "Respondido")) return Respuestas.Error("Podrá opinar cuando su documento esté atendido.", 409);
                documento = doc.Id;
                unidad = await db.Distribuciones.AsNoTracking().Where(x => x.DocumentoId == doc.Id && x.Tipo == TipoDistribucion.Tramite && x.Estado == EstadoDistribucion.Atendida)
                    .OrderByDescending(x => x.AtendidoEn).Select(x => (Guid?)x.UnidadDestinoId).FirstOrDefaultAsync(ct);
            }
            else return Respuestas.Validacion("clave", "El número o la clave no coinciden.");
        }
        else
        {
            var auth = await http.AuthenticateAsync(Esquema);
            if (!auth.Succeeded || auth.Principal?.FindFirstValue(ReclamoTipo) != "ciudadano") return Results.Unauthorized();
            var cuenta = Cuenta(auth.Principal);
            var codigo = s.Codigo.Trim().ToUpperInvariant();
            var sol = await db.Solicitudes.AsNoTracking().FirstOrDefaultAsync(x => x.Codigo.ToUpper() == codigo && x.CuentaCiudadanaId == cuenta, ct);
            if (sol is null) return Respuestas.NoEncontrado("La solicitud");
            if (sol.Estado is not (EstadoSolicitud.Atendida or EstadoSolicitud.Rechazada)) return Respuestas.Error("Podrá opinar cuando la solicitud esté resuelta.", 409);
            (solicitud, unidad) = (sol.Id, sol.UnidadId);
        }
        if (await db.Encuestas.AnyAsync(e => (solicitud != null && e.SolicitudId == solicitud) || (documento != null && e.DocumentoId == documento), ct))
            return Respuestas.Error("Ya nos dio su opinión sobre este trámite. ¡Gracias!", 409);
        db.Encuestas.Add(new EncuestaSatisfaccion { SolicitudId = solicitud, DocumentoId = documento, UnidadId = unidad, Puntaje = s.Puntaje, Resuelto = s.Resuelto,
            Comentario = string.IsNullOrWhiteSpace(s.Comentario) ? null : s.Comentario.Trim(), CreadoEn = reloj.GetUtcNow() });
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { gracias = true });
    }

    /// <summary>Huella de la clave de un documento: va ligada a su identificador (se consulta por código o número oficial).</summary>
    public static (string Clave, string Huella) NuevaClaveDocumento(Guid documento)
    {
        var (clave, _) = NuevaClave("");
        return (clave, HuellaClave("doc:" + documento, clave));
    }

    private static async Task<Documento?> DocumentoPorClaveAsync(SgdiDbContext db, ConsultaSinCuenta c, CancellationToken ct)
    {
        var codigo = c.Codigo.Trim().ToUpperInvariant();
        var d = await db.Documentos.AsNoTracking().FirstOrDefaultAsync(x => x.ClaveConsultaHuella != null
            && (x.Codigo.ToUpper() == codigo || (x.NumeroOficial != null && x.NumeroOficial.ToUpper() == codigo)), ct);
        var esperado = HuellaClave("doc:" + (d?.Id ?? Guid.Empty), c.Clave);
        var guardada = d?.ClaveConsultaHuella ?? new string('0', esperado.Length);
        return CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(esperado), System.Text.Encoding.ASCII.GetBytes(guardada)) && d is not null
            && d.Estado != EstadoDocumento.Anulado ? d : null;
    }

    /// <summary>
    /// Lo que ve quien presentó el documento: en qué unidades está, la fecha límite y si ya se atendió o se respondió.
    /// Sin nombres de funcionarios; el asunto solo si el documento no es confidencial ni restringido.
    /// </summary>
    internal static async Task<ConsultaDocumentoDto> EstadoDocumentoAsync(SgdiDbContext db, Documento d, CancellationToken ct)
    {
        var tramites = await db.Distribuciones.AsNoTracking().Where(x => x.DocumentoId == d.Id && x.Tipo == TipoDistribucion.Tramite && x.Estado != EstadoDistribucion.Devuelta)
            .Select(x => new { x.Estado, x.FechaLimite, x.AtendidoEn, Unidad = x.UnidadDestino!.Nombre }).ToListAsync(ct);
        var abiertos = tramites.Where(x => x.Estado is EstadoDistribucion.Pendiente or EstadoDistribucion.Recibida).ToList();
        var respuesta = await db.Documentos.AsNoTracking().Where(r => r.RespondeAId == d.Id && r.Estado == EstadoDocumento.Registrado)
            .OrderBy(r => r.CreadoEn).Select(r => new { Numero = r.NumeroOficial ?? r.Codigo, r.FechaDocumento, r.CreadoEn }).FirstOrDefaultAsync(ct);
        var estado = respuesta is not null ? "Respondido" : abiertos.Count > 0 ? "EnTramite" : tramites.Count > 0 ? "Atendido" : "Recibido";
        return new ConsultaDocumentoDto("documento", d.NumeroOficial ?? d.Codigo,
            d.NivelAcceso is NivelesAcceso.Confidencial or NivelesAcceso.Restringido ? null : (d.Asunto ?? d.Titulo), d.CreadoEn, estado,
            abiertos.Select(x => x.Unidad).Distinct().ToList(), abiertos.Where(x => x.FechaLimite != null).Select(x => x.FechaLimite).Max(),
            abiertos.Count == 0 ? tramites.Max(x => x.AtendidoEn) : null, respuesta?.Numero,
            respuesta is null ? null : respuesta.FechaDocumento ?? DateOnly.FromDateTime(respuesta.CreadoEn.UtcDateTime));
    }

    /// <summary>Envía la clave de consulta de un documento recibido al correo que indique recepción.</summary>
    public static Task<bool> EnviarClaveDocumentoAsync(HttpContext http, string correo, string? nombre, string codigo, string clave, CancellationToken ct)
        => EnviarAsync(http, correo, string.IsNullOrWhiteSpace(nombre) ? "remitente" : nombre, $"Consulte el estado de {codigo}", $"Recibimos su documento {codigo}",
            $"Puede consultar en el portal, sin cuenta, en qué unidad está y si ya se atendió, con el número {codigo} y la clave {Formato(clave)}. Guárdela: no se la volveremos a mostrar.",
            null, "/portal/consulta", ct, "documento.clave");

    /// <summary>Aviso al ciudadano cuando su solicitud se responde (lo llama la atención interna).</summary>
    /// <summary>Avisa al solicitante que se agregaron documentos a una solicitud ya respondida.</summary>
    /// <summary>Enlace al portal: el detalle con cuenta, la consulta con clave o ninguno (solicitud de ventanilla sin clave).</summary>
    private static string? Enlace(SolicitudInformacion sol)
        => sol.CuentaCiudadanaId is not null ? $"/portal/solicitudes/{sol.Codigo}" : sol.ClaveConsultaHuella is not null ? "/portal/consulta" : null;

    /// <summary>Envía al solicitante la clave de consulta recién generada en ventanilla. Devuelve si salió el correo.</summary>
    public static Task<bool> EnviarClaveAsync(HttpContext http, SolicitudInformacion sol, string clave, CancellationToken ct)
        => string.IsNullOrWhiteSpace(sol.SolicitanteCorreo) ? Task.FromResult(false)
            : EnviarAsync(http, sol.SolicitanteCorreo, sol.SolicitanteNombre, $"Clave de consulta de su solicitud {sol.Codigo}", $"Consulte su solicitud {sol.Codigo}",
                $"Puede consultar el estado de su solicitud «{sol.Asunto}» en el portal, sin cuenta, con el número {sol.Codigo} y la clave {Formato(clave)}. Guárdela: no se la volveremos a mostrar.",
                null, "/portal/consulta", ct, "solicitud.clave", sol.CuentaCiudadanaId, sol.Id);

    public static async Task AvisarComplementoAsync(HttpContext http, SolicitudInformacion sol, int cantidad, string? nota, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sol.SolicitanteCorreo)) return;
        var mensaje = $"Agregamos {(cantidad == 1 ? "un documento" : cantidad + " documentos")} a la respuesta de su solicitud «{sol.Asunto}». "
            + (sol.CuentaCiudadanaId is not null ? "Puede descargarlos en el portal." : sol.ClaveConsultaHuella is not null ? "Puede descargarlos en el portal con su número y clave de consulta." : "")
            + (nota is null ? "" : " " + nota);
        var enlace = Enlace(sol);
        await EnviarAsync(http, sol.SolicitanteCorreo, sol.SolicitanteNombre, $"Documentos adicionales para su solicitud {sol.Codigo}", $"Solicitud {sol.Codigo}: documentos adicionales",
            mensaje, null, enlace, ct, "solicitud.complemento", sol.CuentaCiudadanaId, sol.Id);
    }

    /// <summary>La persona se entera de la prórroga y de la nueva fecha (la ley exige comunicarla antes del vencimiento).</summary>
    /// <summary>La persona responde la prevención desde el portal: el plazo de respuesta corre de nuevo desde hoy.</summary>
    private static async Task<IResult> Subsanar(string codigo, SolicitudSubsanacion s, HttpContext http, SgdiDbContext db, IServicioParametros parametros,
        IRegistroBitacora bitacora, ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        var id = Cuenta(http.User);
        var sol = await db.Solicitudes.Include(x => x.Documentos).ThenInclude(d => d.Documento).FirstOrDefaultAsync(x => x.Codigo == codigo && x.CuentaCiudadanaId == id, ct);
        if (sol is null) return Respuestas.NoEncontrado("La solicitud");
        var r = await SolicitudesApi.SubsanarAsync(sol, s.Texto, http.User.FindFirstValue("unique_name"), db, parametros, bitacora, avisos, reloj, ct);
        return r is IStatusCodeHttpResult { StatusCode: >= 400 } ? r : Results.Ok(await DetalleAsync(db, sol, ct));
    }

    /// <summary>Correo a la persona con la prevención (qué aclarar o completar y hasta cuándo).</summary>
    public static async Task AvisarPrevencionAsync(IServiceProvider sp, SolicitudInformacion sol, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sol.SolicitanteCorreo)) return;
        await EnviarAsync(sp, sol.SolicitanteCorreo, sol.SolicitanteNombre, $"Su solicitud {sol.Codigo} necesita una aclaración", $"Solicitud {sol.Codigo}: prevención",
            $"Para atender su solicitud «{sol.Asunto}» necesitamos que aclare o complete lo siguiente: {sol.Prevencion} Tiene hasta el {sol.SubsanarAntes:dd/MM/yyyy} (5 días hábiles). " +
            "El plazo de respuesta empieza a correr de nuevo cuando lo haga; si no lo hace a tiempo, la solicitud se archivará (Ley 10554)." +
            (sol.CuentaCiudadanaId is null ? " Puede responder en la ventanilla o por el mismo medio en que la presentó." : " Puede responder desde el portal, en «Mis solicitudes»."),
            null, Enlace(sol), ct, "solicitud.prevencion", sol.CuentaCiudadanaId, sol.Id);
    }

    public static async Task AvisarProrrogaAsync(HttpContext http, SolicitudInformacion sol, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sol.SolicitanteCorreo)) return;
        await EnviarAsync(http, sol.SolicitanteCorreo, sol.SolicitanteNombre, $"Prórroga de su solicitud {sol.Codigo}", $"Solicitud {sol.Codigo}: nueva fecha de respuesta",
            $"La institución amplió el plazo para responder su solicitud «{sol.Asunto}» en {sol.ProrrogaDias} días hábiles. La nueva fecha es el {sol.Vence:dd/MM/yyyy}. Motivo: {sol.MotivoProrroga}",
            null, Enlace(sol), ct, "solicitud.prorroga", sol.CuentaCiudadanaId, sol.Id);
    }

    /// <summary>Correo a quien presentó un documento cuando su estado cambia (en trámite, atendido o respondido).</summary>
    public static Task<bool> AvisarEstadoDocumentoAsync(IServiceProvider sp, string correo, string? nombre, ConsultaDocumentoDto e, CancellationToken ct)
    {
        var (titulo, cuerpo) = e.Estado switch
        {
            "EnTramite" => ($"Su documento {e.Codigo} está en trámite",
                $"Su documento ya está en {string.Join(", ", e.Unidades)}" + (e.FechaLimite is { } f ? $", que tiene como fecha para atenderlo el {f:dd/MM/yyyy}." : ".")),
            "Atendido" => ($"Su documento {e.Codigo} fue atendido", "La unidad responsable atendió su documento" + (e.AtendidoEn is { } a ? $" el {a.ToOffset(TimeSpan.FromHours(-6)):dd/MM/yyyy}." : ".")),
            "Respondido" => ($"Su documento {e.Codigo} fue respondido",
                $"La institución emitió la respuesta {e.Respuesta}" + (e.RespondidoEn is { } r ? $" el {r:dd/MM/yyyy}" : "") + ". Si no la ha recibido, comuníquese con la oficina indicando ese número."),
            _ => ($"Actualización de su documento {e.Codigo}", "El estado de su documento cambió."),
        };
        return EnviarAsync(sp, correo, string.IsNullOrWhiteSpace(nombre) ? "remitente" : nombre, titulo, titulo,
            cuerpo + " Puede consultar el detalle en el portal con su número y clave.", null, "/portal/consulta", ct, "documento.estado");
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
        if (sol.CuentaCiudadanaId is null && sol.ClaveConsultaHuella is not null) mensaje = mensaje.Replace("En el portal", "En el portal, con su número y clave de consulta,");
        var enlace = Enlace(sol);
        await EnviarAsync(http, sol.SolicitanteCorreo, sol.SolicitanteNombre, $"Respuesta a su solicitud {sol.Codigo}", $"Solicitud {sol.Codigo} respondida", mensaje, null, enlace, ct, "solicitud.respuesta", sol.CuentaCiudadanaId, sol.Id);
    }
}
