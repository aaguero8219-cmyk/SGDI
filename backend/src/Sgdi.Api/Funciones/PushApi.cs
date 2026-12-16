using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record LlavesSuscripcion([Required, MaxLength(200)] string P256dh, [Required, MaxLength(100)] string Auth);
public sealed record SolicitudSuscripcionPush([Required, MaxLength(1000)] string Endpoint, [Required] LlavesSuscripcion Keys);
public sealed record SolicitudBajaPush([Required, MaxLength(1000)] string Endpoint);
public sealed record SuscripcionPushDto(Guid Id, string? Dispositivo, DateTimeOffset CreadoEn, DateTimeOffset? UltimoEnvio);

/// <summary>Notificaciones push: cada persona suscribe sus dispositivos y recibe ahí los avisos de la campana.</summary>
public static class PushApi
{
    public const int MaximoPorPersona = 10;

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/push").WithTags("Notificaciones").RequireAuthorization();
        g.MapGet("/clave", async (ServicioPush push, CancellationToken ct) => Results.Ok(new { clavePublica = await push.ClavePublicaAsync(ct) }));
        g.MapGet("/suscripciones", async (HttpContext h, SgdiDbContext db, CancellationToken ct) =>
        {
            var yo = h.User.IdObligatorio();
            return Results.Ok(await db.SuscripcionesPush.AsNoTracking().Where(s => s.UsuarioId == yo).OrderByDescending(s => s.CreadoEn)
                .Select(s => new SuscripcionPushDto(s.Id, s.Dispositivo, s.CreadoEn, s.UltimoEnvio)).ToListAsync(ct));
        });
        g.MapPost("/suscripciones", Suscribir);
        g.MapDelete("/suscripciones/{id:guid}", async (Guid id, HttpContext h, SgdiDbContext db, CancellationToken ct) =>
        {
            var yo = h.User.IdObligatorio();
            var s = await db.SuscripcionesPush.FirstOrDefaultAsync(x => x.Id == id && x.UsuarioId == yo, ct);
            if (s is null) return Respuestas.NoEncontrado("El dispositivo");
            db.SuscripcionesPush.Remove(s);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
        // Baja del dispositivo actual (al desactivarlas o al cerrar sesión): no hace falta saber el id.
        g.MapPost("/baja", async (SolicitudBajaPush s, HttpContext h, SgdiDbContext db, CancellationToken ct) =>
        {
            var yo = h.User.IdObligatorio();
            var x = await db.SuscripcionesPush.FirstOrDefaultAsync(v => v.Endpoint == s.Endpoint && v.UsuarioId == yo, ct);
            if (x is not null) { db.SuscripcionesPush.Remove(x); await db.SaveChangesAsync(ct); }
            return Results.NoContent();
        });
        g.MapPost("/prueba", Probar);
    }

    private static async Task<IResult> Suscribir(SolicitudSuscripcionPush s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var endpoint = s.Endpoint.Trim();
        if (!CifradoWebPush.EndpointPermitido(endpoint))
            return Respuestas.Validacion("endpoint", "La dirección no es de un servicio de notificaciones de navegador reconocido.");
        try
        {
            if (CifradoWebPush.DesdeBase64Url(s.Keys.P256dh) is not { Length: 65 } p || p[0] != 0x04 || CifradoWebPush.DesdeBase64Url(s.Keys.Auth).Length != 16)
                return Respuestas.Validacion("keys", "Las llaves de la suscripción no son válidas.");
        }
        catch (FormatException) { return Respuestas.Validacion("keys", "Las llaves de la suscripción no son válidas."); }
        var dispositivo = Dispositivo(http.Request.Headers.UserAgent.ToString());
        // Un mismo navegador es un solo dispositivo: si otra cuenta lo había suscrito, ahora es de quien inició sesión.
        var x = await db.SuscripcionesPush.FirstOrDefaultAsync(v => v.Endpoint == endpoint, ct);
        if (x is null) db.SuscripcionesPush.Add(x = new SuscripcionPush { UsuarioId = yo, Endpoint = endpoint, P256dh = s.Keys.P256dh, Auth = s.Keys.Auth });
        x.UsuarioId = yo; x.P256dh = s.Keys.P256dh; x.Auth = s.Keys.Auth; x.Dispositivo = dispositivo; x.Fallos = 0;
        // A lo sumo diez dispositivos por persona: el más antiguo sale.
        var mias = await db.SuscripcionesPush.Where(v => v.UsuarioId == yo && v.Endpoint != endpoint).OrderByDescending(v => v.CreadoEn).ToListAsync(ct);
        db.SuscripcionesPush.RemoveRange(mias.Skip(MaximoPorPersona - 1));
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "push.suscripcion",
            Descripcion: $"Activó las notificaciones push en {dispositivo ?? "un dispositivo"}.", EntidadTipo: "Usuario", EntidadId: yo.ToString()), ct);
        return Results.Ok(new { x.Id });
    }

    /// <summary>Envía en el acto un aviso de prueba a todos los dispositivos de la persona y dice cuántos lo aceptaron.</summary>
    private static async Task<IResult> Probar(HttpContext http, SgdiDbContext db, ServicioPush push, IServicioParametros parametros, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var lista = await db.SuscripcionesPush.Where(s => s.UsuarioId == yo).ToListAsync(ct);
        if (lista.Count == 0) return Respuestas.Error("No tiene dispositivos con notificaciones activadas.", 409);
        var sujeto = await ServicioPush.SujetoAsync(parametros, ct);
        var mensaje = new { titulo = "Notificaciones activadas", mensaje = "Así le llegarán los avisos de SGDI en este dispositivo.", enlace = "/perfil", id = Guid.NewGuid() };
        int enviados = 0, fallidos = 0;
        foreach (var s in lista)
        {
            switch (await push.EnviarAsync(s, mensaje, sujeto, ct))
            {
                case ServicioPush.Resultado.Enviado: enviados++; s.Fallos = 0; s.UltimoEnvio = DateTimeOffset.UtcNow; break;
                case ServicioPush.Resultado.Vencida: fallidos++; db.SuscripcionesPush.Remove(s); break;
                default: fallidos++; s.Fallos++; break;
            }
        }
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { enviados, fallidos });
    }

    /// <summary>«Edge en Windows», «Chrome en Android»…: lo justo para que la persona reconozca el dispositivo.</summary>
    internal static string? Dispositivo(string? agente)
    {
        if (string.IsNullOrWhiteSpace(agente)) return null;
        var a = agente;
        var navegador = a.Contains("Edg/") ? "Edge" : a.Contains("OPR/") ? "Opera" : a.Contains("Firefox/") ? "Firefox"
            : a.Contains("Chrome/") ? "Chrome" : a.Contains("Safari/") ? "Safari" : "Navegador";
        var sistema = a.Contains("Android") ? "Android" : a.Contains("iPhone") || a.Contains("iPad") ? "iPhone o iPad" : a.Contains("Windows") ? "Windows"
            : a.Contains("Mac OS") ? "Mac" : a.Contains("Linux") ? "Linux" : null;
        return sistema is null ? navegador : $"{navegador} en {sistema}";
    }
}
