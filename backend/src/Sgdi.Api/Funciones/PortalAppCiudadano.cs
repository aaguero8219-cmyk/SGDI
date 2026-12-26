using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record LlaveCiudadanaDto(Guid Id, string Nombre, DateTimeOffset CreadaEn, DateTimeOffset? UltimoUso);

/// <summary>
/// El portal como aplicación del celular, del lado del servidor: notificaciones push de los trámites en los dispositivos de la
/// persona y el ingreso con llave de acceso (huella, rostro o PIN del celular). Reusa el cifrado Web Push y la verificación
/// WebAuthn del personal, con tablas propias: las cuentas del portal no son usuarios del sistema.
/// </summary>
public static class PortalAppCiudadano
{
    public const int MaximoDispositivos = 5;
    public const int MaximoLlaves = 5;
    private static readonly TimeSpan Vigencia = TimeSpan.FromMinutes(5);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var politica = new AuthorizationPolicyBuilder(PortalCiudadanoApi.Esquema).RequireAuthenticatedUser()
            .RequireClaim(PortalCiudadanoApi.ReclamoTipo, "ciudadano").Build();

        var p = app.MapGroup("/api/ciudadano/push").WithTags("Portal ciudadano").RequireAuthorization(politica);
        p.MapGet("/clave", async (ServicioPush push, CancellationToken ct) => Results.Ok(new { clavePublica = await push.ClavePublicaAsync(ct) }));
        p.MapGet("/suscripciones", async (HttpContext h, SgdiDbContext db, CancellationToken ct) =>
        {
            var yo = PortalCiudadanoApi.CuentaDe(h.User);
            return Results.Ok(await db.SuscripcionesPushCiudadanas.AsNoTracking().Where(s => s.CuentaCiudadanaId == yo).OrderByDescending(s => s.CreadoEn)
                .Select(s => new SuscripcionPushDto(s.Id, s.Dispositivo, s.CreadoEn, s.UltimoEnvio)).ToListAsync(ct));
        });
        p.MapPost("/suscripciones", Suscribir);
        p.MapPost("/baja", async (SolicitudBajaPush s, HttpContext h, SgdiDbContext db, CancellationToken ct) =>
        {
            var yo = PortalCiudadanoApi.CuentaDe(h.User);
            var x = await db.SuscripcionesPushCiudadanas.FirstOrDefaultAsync(v => v.Endpoint == s.Endpoint && v.CuentaCiudadanaId == yo, ct);
            if (x is not null) { db.SuscripcionesPushCiudadanas.Remove(x); await db.SaveChangesAsync(ct); }
            return Results.NoContent();
        });
        p.MapPost("/prueba", async (HttpContext h, IServiceProvider sp, CancellationToken ct) =>
        {
            var yo = PortalCiudadanoApi.CuentaDe(h.User);
            var (enviados, fallidos) = await EnviarAsync(sp, yo, "Avisos activados", "Así le llegarán los avisos de sus trámites en este celular.", "/portal/solicitudes", ct);
            return enviados + fallidos == 0 ? Respuestas.Error("No tiene dispositivos con avisos activados.", 409) : Results.Ok(new { enviados, fallidos });
        });

        var l = app.MapGroup("/api/ciudadano/llaves").WithTags("Portal ciudadano").RequireAuthorization(politica);
        l.MapGet("", async (HttpContext h, SgdiDbContext db, CancellationToken ct) =>
        {
            var yo = PortalCiudadanoApi.CuentaDe(h.User);
            return Results.Ok(await db.LlavesAccesoCiudadanas.AsNoTracking().Where(x => x.CuentaCiudadanaId == yo).OrderBy(x => x.CreadaEn)
                .Select(x => new LlaveCiudadanaDto(x.Id, x.Nombre, x.CreadaEn, x.UltimoUso)).ToListAsync(ct));
        });
        l.MapPost("/opciones", OpcionesRegistro).RequireRateLimiting("auth");
        l.MapPost("", Registrar).RequireRateLimiting("auth");
        l.MapDelete("/{id:guid}", Quitar);

        var a = app.MapGroup("/api/ciudadano/llave").WithTags("Portal ciudadano").AllowAnonymous().RequireRateLimiting("auth");
        a.MapPost("/opciones", OpcionesIngreso);
        a.MapPost("", Ingresar);
    }

    // ───────────── Notificaciones push ─────────────

    private static async Task<IResult> Suscribir(SolicitudSuscripcionPush s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var yo = PortalCiudadanoApi.CuentaDe(http.User);
        var endpoint = s.Endpoint.Trim();
        if (!CifradoWebPush.EndpointPermitido(endpoint))
            return Respuestas.Validacion("endpoint", "La dirección no es de un servicio de notificaciones de navegador reconocido.");
        try
        {
            if (CifradoWebPush.DesdeBase64Url(s.Keys.P256dh) is not { Length: 65 } k || k[0] != 0x04 || CifradoWebPush.DesdeBase64Url(s.Keys.Auth).Length != 16)
                return Respuestas.Validacion("keys", "Las llaves de la suscripción no son válidas.");
        }
        catch (FormatException) { return Respuestas.Validacion("keys", "Las llaves de la suscripción no son válidas."); }
        var dispositivo = PushApi.Dispositivo(http.Request.Headers.UserAgent.ToString());
        // Un mismo navegador es un solo dispositivo: si otra cuenta lo había suscrito, ahora es de quien inició sesión.
        var x = await db.SuscripcionesPushCiudadanas.FirstOrDefaultAsync(v => v.Endpoint == endpoint, ct);
        if (x is null) db.SuscripcionesPushCiudadanas.Add(x = new SuscripcionPushCiudadana
            { CuentaCiudadanaId = yo, Endpoint = endpoint, P256dh = s.Keys.P256dh, Auth = s.Keys.Auth, CreadoEn = DateTimeOffset.UtcNow });
        x.CuentaCiudadanaId = yo; x.P256dh = s.Keys.P256dh; x.Auth = s.Keys.Auth; x.Dispositivo = dispositivo; x.Fallos = 0;
        var otras = await db.SuscripcionesPushCiudadanas.Where(v => v.CuentaCiudadanaId == yo && v.Endpoint != endpoint).OrderByDescending(v => v.CreadoEn).ToListAsync(ct);
        db.SuscripcionesPushCiudadanas.RemoveRange(otras.Skip(MaximoDispositivos - 1));
        await db.SaveChangesAsync(ct);
        var correo = await db.CuentasCiudadanas.AsNoTracking().Where(c => c.Id == yo).Select(c => c.Correo).FirstAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "ciudadano.push", Descripcion: $"Activó los avisos push del portal en {dispositivo ?? "un dispositivo"}.",
            EntidadTipo: "CuentaCiudadana", EntidadId: yo.ToString(), Usuario: "ciudadano:" + correo), ct);
        return Results.Ok(new { x.Id });
    }

    /// <summary>
    /// Envía un aviso a todos los dispositivos de la cuenta. Nunca lanza: un aviso push es un complemento del correo, no lo
    /// reemplaza. Las suscripciones que el navegador dio de baja (o que fallan muchas veces) se borran.
    /// </summary>
    public static async Task<(int Enviados, int Fallidos)> EnviarAsync(IServiceProvider sp, Guid cuenta, string titulo, string mensaje, string? enlace, CancellationToken ct)
    {
        int enviados = 0, fallidos = 0;
        try
        {
            var db = sp.GetRequiredService<SgdiDbContext>();
            var lista = await db.SuscripcionesPushCiudadanas.Where(s => s.CuentaCiudadanaId == cuenta).ToListAsync(ct);
            if (lista.Count == 0) return (0, 0);
            var push = sp.GetRequiredService<ServicioPush>();
            var sujeto = await ServicioPush.SujetoAsync(sp.GetRequiredService<IServicioParametros>(), ct);
            var cuerpo = new { titulo, mensaje = mensaje.Length > 240 ? mensaje[..240] + "…" : mensaje, enlace = enlace ?? "/portal", id = Guid.NewGuid() };
            foreach (var s in lista)
            {
                var r = await push.EnviarAsync(new SuscripcionPush { Endpoint = s.Endpoint, P256dh = s.P256dh, Auth = s.Auth }, cuerpo, sujeto, ct);
                if (r == ServicioPush.Resultado.Enviado) { enviados++; s.Fallos = 0; s.UltimoEnvio = DateTimeOffset.UtcNow; }
                else { fallidos++; if (r == ServicioPush.Resultado.Vencida || ++s.Fallos >= EnviadorPush.MaximoFallos) db.SuscripcionesPushCiudadanas.Remove(s); }
            }
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sp.GetRequiredService<ILoggerFactory>().CreateLogger("PortalCiudadano").LogWarning(ex, "No se pudo enviar el aviso push del portal.");
        }
        return (enviados, fallidos);
    }

    // ───────────── Llaves de acceso ─────────────

    private static string Clave(string tipo, string desafio) => $"llave-ciudadana:{tipo}:{desafio}";
    private const string SinOrigen = "Las llaves de acceso solo se pueden usar desde la dirección segura (HTTPS) del portal.";

    private static async Task<IResult> OpcionesRegistro(HttpContext http, SgdiDbContext db, IServicioParametros parametros, IConfiguration config,
        IHostEnvironment entorno, IMemoryCache cache, CancellationToken ct)
    {
        var origen = await LlavesAcceso.OrigenAutorizadoAsync(http, parametros, config, entorno, ct);
        if (origen is null) return Respuestas.Error(SinOrigen, 400);
        var yo = PortalCiudadanoApi.CuentaDe(http.User);
        var c = await db.CuentasCiudadanas.AsNoTracking().FirstAsync(x => x.Id == yo, ct);
        var existentes = await db.LlavesAccesoCiudadanas.AsNoTracking().Where(x => x.CuentaCiudadanaId == yo).Select(x => x.CredencialId).ToListAsync(ct);
        if (existentes.Count >= MaximoLlaves) return Respuestas.Error($"Ya tiene {MaximoLlaves} llaves de acceso. Quite alguna antes de agregar otra.", 400);
        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
        var opciones = LlavesAcceso.Fido(origen, empresa).RequestNewCredential(new RequestNewCredentialParams
        {
            User = new Fido2User { Id = yo.ToByteArray(), Name = c.Correo, DisplayName = c.NombreCompleto + " (portal)" },
            ExcludeCredentials = existentes.Select(x => new PublicKeyCredentialDescriptor(x)).ToList(),
            AuthenticatorSelection = new AuthenticatorSelection { ResidentKey = ResidentKeyRequirement.Required, UserVerification = UserVerificationRequirement.Required },
            AttestationPreference = AttestationConveyancePreference.None,
        });
        var desafio = Guid.NewGuid().ToString("N");
        cache.Set(Clave("registro", desafio), (yo, origen, opciones.ToJson()), Vigencia);
        return Results.Ok(new OpcionesLlave(desafio, JsonElement.Parse(opciones.ToJson())));
    }

    private static async Task<IResult> Registrar(RegistroLlave s, HttpContext http, SgdiDbContext db, IServicioParametros parametros, IMemoryCache cache,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var yo = PortalCiudadanoApi.CuentaDe(http.User);
        if (!cache.TryGetValue(Clave("registro", s.Desafio), out (Guid Cuenta, string Origen, string Opciones) pendiente) || pendiente.Cuenta != yo)
            return Respuestas.Error("La solicitud venció. Intente de nuevo.", 400);
        cache.Remove(Clave("registro", s.Desafio));
        var nombre = s.Nombre.Trim();
        if (nombre.Length == 0) return Respuestas.Error("Póngale un nombre a la llave (por ejemplo, «Mi celular»).", 400);
        RegisteredPublicKeyCredential credencial;
        try
        {
            var respuesta = s.Respuesta.Deserialize<AuthenticatorAttestationRawResponse>() ?? throw new Fido2VerificationException("Respuesta vacía.");
            credencial = await LlavesAcceso.Fido(pendiente.Origen, await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "").MakeNewCredentialAsync(new MakeNewCredentialParams
            {
                AttestationResponse = respuesta,
                OriginalOptions = CredentialCreateOptions.FromJson(pendiente.Opciones),
                IsCredentialIdUniqueToUserCallback = async (a, c) => !await db.LlavesAccesoCiudadanas.AnyAsync(x => x.CredencialId == a.CredentialId, c)
                                                                     && !await db.LlavesAcceso.AnyAsync(x => x.CredencialId == a.CredentialId, c),
            }, ct);
        }
        catch (Exception ex) when (ex is Fido2VerificationException or JsonException or FormatException or ArgumentException)
        {
            return Respuestas.Error("No se pudo verificar la llave de acceso. Intente de nuevo.", 400);
        }
        var llave = new LlaveAccesoCiudadana
        {
            CuentaCiudadanaId = yo, CredencialId = credencial.Id, ClavePublica = credencial.PublicKey, Contador = credencial.SignCount,
            Nombre = nombre.Length > 100 ? nombre[..100] : nombre, CreadaEn = reloj.GetUtcNow(),
        };
        db.LlavesAccesoCiudadanas.Add(llave);
        await db.SaveChangesAsync(ct);
        var correo = await db.CuentasCiudadanas.AsNoTracking().Where(c => c.Id == yo).Select(c => c.Correo).FirstAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "ciudadano.llave_registrada", Severidad: SeveridadEvento.Media,
            Descripcion: $"Registró la llave de acceso del portal «{llave.Nombre}».", EntidadTipo: "CuentaCiudadana", EntidadId: yo.ToString(), Usuario: "ciudadano:" + correo), ct);
        return Results.Ok(new LlaveCiudadanaDto(llave.Id, llave.Nombre, llave.CreadaEn, null));
    }

    private static async Task<IResult> Quitar(Guid id, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var yo = PortalCiudadanoApi.CuentaDe(http.User);
        var llave = await db.LlavesAccesoCiudadanas.FirstOrDefaultAsync(x => x.Id == id && x.CuentaCiudadanaId == yo, ct);
        if (llave is null) return Results.NotFound();
        db.LlavesAccesoCiudadanas.Remove(llave);
        await db.SaveChangesAsync(ct);
        var correo = await db.CuentasCiudadanas.AsNoTracking().Where(c => c.Id == yo).Select(c => c.Correo).FirstAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "ciudadano.llave_quitada", Severidad: SeveridadEvento.Media,
            Descripcion: $"Quitó la llave de acceso del portal «{llave.Nombre}».", EntidadTipo: "CuentaCiudadana", EntidadId: yo.ToString(), Usuario: "ciudadano:" + correo), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> OpcionesIngreso(HttpContext http, IServicioParametros parametros, IConfiguration config, IHostEnvironment entorno,
        IMemoryCache cache, CancellationToken ct)
    {
        var origen = await LlavesAcceso.OrigenAutorizadoAsync(http, parametros, config, entorno, ct);
        if (origen is null) return Respuestas.Error(SinOrigen, 400);
        var opciones = LlavesAcceso.Fido(origen, "").GetAssertionOptions(new GetAssertionOptionsParams
        {
            AllowedCredentials = [],
            UserVerification = UserVerificationRequirement.Required,
        });
        var desafio = Guid.NewGuid().ToString("N");
        cache.Set(Clave("ingreso", desafio), (origen, opciones.ToJson()), Vigencia);
        return Results.Ok(new OpcionesLlave(desafio, JsonElement.Parse(opciones.ToJson())));
    }

    private static async Task<IResult> Ingresar(IngresoLlave s, HttpContext http, SgdiDbContext db, OpcionesJwt jwt, IMemoryCache cache,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        const string generico = "No se pudo ingresar con la llave de acceso.";
        if (!cache.TryGetValue(Clave("ingreso", s.Desafio), out (string Origen, string Opciones) pendiente))
            return Respuestas.Error("La solicitud venció. Intente de nuevo.", 401);
        cache.Remove(Clave("ingreso", s.Desafio));
        AuthenticatorAssertionRawResponse? respuesta;
        try { respuesta = s.Respuesta.Deserialize<AuthenticatorAssertionRawResponse>(); }
        catch (JsonException) { respuesta = null; }
        if (respuesta is null) return Respuestas.Error(generico, 401);

        var idCredencial = respuesta.RawId;
        var llave = await db.LlavesAccesoCiudadanas.Include(x => x.Cuenta).FirstOrDefaultAsync(x => x.CredencialId == idCredencial, ct);
        if (llave?.Cuenta is not { } c)
        {
            // Puede ser una llave del personal en este mismo sitio: el ingreso del portal no la acepta.
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, "ciudadano.llave_desconocida", ResultadoEvento.Fallo, SeveridadEvento.Media,
                "Intento de ingreso al portal con una llave de acceso que no es de una cuenta del portal."), ct);
            return Respuestas.Error(generico + " Use la llave que registró en «Mis solicitudes».", 401);
        }
        var ahora = reloj.GetUtcNow();
        VerifyAssertionResult resultado;
        try
        {
            resultado = await LlavesAcceso.Fido(pendiente.Origen, "").MakeAssertionAsync(new MakeAssertionParams
            {
                AssertionResponse = respuesta,
                OriginalOptions = AssertionOptions.FromJson(pendiente.Opciones),
                StoredPublicKey = llave.ClavePublica,
                StoredSignatureCounter = (uint)llave.Contador,
                IsUserHandleOwnerOfCredentialIdCallback = (a, _) => Task.FromResult(a.UserHandle.AsSpan().SequenceEqual(c.Id.ToByteArray())),
            }, ct);
        }
        catch (Exception ex) when (ex is Fido2VerificationException or FormatException or ArgumentException)
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, "ciudadano.llave_fallida", ResultadoEvento.Fallo, SeveridadEvento.Alta,
                $"La llave de acceso del portal «{llave.Nombre}» no superó la verificación.", "CuentaCiudadana", c.Id.ToString(), Usuario: "ciudadano:" + c.Correo), ct);
            return Respuestas.Error(generico, 401);
        }
        if (!c.Activa || c.CorreoVerificadoEn is null || c.BloqueadaHasta is { } b && b > ahora) return Respuestas.Error(generico, 401);
        llave.Contador = resultado.SignCount;
        llave.UltimoUso = ahora;
        c.IntentosFallidos = 0; c.UltimoIngreso = ahora;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "ciudadano.ingreso", Descripcion: $"Ingreso al portal ciudadano con llave de acceso: {c.Correo}.",
            EntidadTipo: "CuentaCiudadana", EntidadId: c.Id.ToString(), Usuario: "ciudadano:" + c.Correo), ct);
        return Results.Ok(PortalCiudadanoApi.Emitir(c, jwt, ahora));
    }
}
