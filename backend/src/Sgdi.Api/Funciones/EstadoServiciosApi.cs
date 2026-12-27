using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Antivirus;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record ChequeoDto(bool Ok, string? Detalle, DateTimeOffset RevisadoEn, DateTimeOffset? UltimoOk);
public sealed record EstadoCorreoServicioDto(bool Configurado, string? BuzonPrueba, ChequeoDto? UltimaPrueba, int Enviados24h, int Errores24h, int Pendientes,
    string? UltimoError, DateTimeOffset? UltimoErrorEn);
public sealed record EstadoAntivirusDto(bool Configurado, bool Obligatorio, ChequeoDto? UltimaPrueba, int Bloqueados30d);
public sealed record EstadoServiciosDto(EstadoCorreoServicioDto Correo, EstadoAntivirusDto Antivirus, EstadoMensajeriaDto? Mensajeria = null, EstadoRubricaDto? Rubrica = null,
    EstadoSistemaDto? Sistema = null);
/// <summary>El propio SGDI: lo que mide la vigilancia cada 10 minutos y cuándo arrancó.</summary>
public sealed record EstadoSistemaDto(ChequeoDto? UltimaRevision, string? Arranque, ChequeoDto? Restauracion = null, long? ActaRestauracion = null);
/// <summary>Firma con RÚBRICA: salud y versión publicada (la vigilancia avisa si se vuelve a publicar).</summary>
public sealed record EstadoRubricaDto(bool Configurado, ChequeoDto? UltimaPrueba, string? Version);
/// <summary>Avisos por SMS/WhatsApp: canales habilitados y envíos y fallos de los últimos 30 días.</summary>
public sealed record EstadoMensajeriaDto(IReadOnlyList<string> Canales, int Enviados30d, int Fallidos30d);
public sealed record SolicitudPruebaCorreo([EmailAddress, MaxLength(254)] string? Destino);

/// <summary>Estado de los servicios de los que depende la entrega (correo y antivirus), con su prueba a pedido.</summary>
public static class EstadoServiciosApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/estado-servicios").WithTags("Estado de los servicios").RequireAuthorization();
        g.MapGet("", Estado).RequierePermiso(Permisos.ParametrosVer);
        g.MapPost("/correo/probar", ProbarCorreo).RequierePermiso(Permisos.ParametrosGestionar).RequireRateLimiting("auth");
        g.MapPost("/antivirus/probar", ProbarAntivirus).RequierePermiso(Permisos.ParametrosGestionar);
        g.MapPost("/rubrica/probar", async (SgdiDbContext db, Sgdi.Infraestructura.FirmaDigital.ClienteRubrica rubrica, ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct) =>
        {
            if (!rubrica.FirmaConfigurada) return Respuestas.Error("La firma con RÚBRICA no está configurada.", 409);
            await EstadoServicios.VigilarRubricaAsync(db, rubrica, avisos, reloj.GetUtcNow(), ct);
            return Results.Ok(Dto(await db.ChequeosServicio.AsNoTracking().FirstOrDefaultAsync(c => c.Servicio == EstadoServicios.Rubrica, ct)));
        }).RequierePermiso(Permisos.ParametrosGestionar);
    }

    private static ChequeoDto? Dto(ChequeoServicio? c) => c is null ? null : new(c.Ok, c.Detalle, c.RevisadoEn, c.UltimoOk);

    private static async Task<IResult> Estado(SgdiDbContext db, IProveedorCorreo correo, IAnalizadorAntivirus antivirus, IServicioParametros parametros,
        IProveedorMensajeria mensajeria, Sgdi.Infraestructura.FirmaDigital.ClienteRubrica rubrica, TimeProvider reloj, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var desde = ahora.AddHours(-24);
        var chequeos = await db.ChequeosServicio.AsNoTracking().ToDictionaryAsync(c => c.Servicio, ct);
        var enviados = await db.Notificaciones.CountAsync(n => n.Correo == EstadoCorreo.Enviado && n.CorreoEnviadoEn > desde, ct);
        var errores = await db.Notificaciones.CountAsync(n => n.Correo == EstadoCorreo.Error && n.CreadoEn > desde, ct);
        var pendientes = await db.Notificaciones.CountAsync(n => n.Correo == EstadoCorreo.Pendiente, ct);
        var ultimo = await db.Notificaciones.AsNoTracking().Where(n => n.ErrorCorreo != null).OrderByDescending(n => n.CreadoEn)
            .Select(n => new { n.ErrorCorreo, n.CreadoEn }).FirstOrDefaultAsync(ct);
        var bloqueados = await db.Bitacora.CountAsync(e => e.Accion == "archivo.bloqueado_antivirus" && e.Fecha > ahora.AddDays(-30), ct);
        return Results.Ok(new EstadoServiciosDto(
            new EstadoCorreoServicioDto(correo.Configurado, await parametros.TextoAsync(ClavesParametro.CorreoPruebaDestino, ct) is { Length: > 0 } b ? b : null,
                Dto(chequeos.GetValueOrDefault(EstadoServicios.Correo)), enviados, errores, pendientes,
                ultimo?.ErrorCorreo is { } e ? (e.Length > 300 ? e[..300] : e) : null, ultimo?.CreadoEn),
            new EstadoAntivirusDto(antivirus.Configurado, antivirus.Obligatorio, Dto(chequeos.GetValueOrDefault(EstadoServicios.Antivirus)), bloqueados),
            new EstadoMensajeriaDto(mensajeria.Canales,
                await db.Bitacora.CountAsync(e => e.Accion == "portal.aviso_movil" && e.Fecha > ahora.AddDays(-30), ct),
                await db.Bitacora.CountAsync(e => e.Accion == "portal.aviso_movil_fallido" && e.Fecha > ahora.AddDays(-30), ct)),
            new EstadoRubricaDto(rubrica.FirmaConfigurada, Dto(chequeos.GetValueOrDefault(EstadoServicios.Rubrica)),
                chequeos.GetValueOrDefault(EstadoServicios.RubricaHuella)?.Detalle),
            new EstadoSistemaDto(Dto(chequeos.GetValueOrDefault(EstadoServicios.Sgdi)), chequeos.GetValueOrDefault(EstadoServicios.SgdiArranque)?.Detalle,
                Dto(chequeos.GetValueOrDefault(PruebaRestauracion.Servicio)),
                await db.Bitacora.AsNoTracking().Where(e => e.Accion == PruebaRestauracion.Accion).OrderByDescending(e => e.Fecha).Select(e => (long?)e.Id).FirstOrDefaultAsync(ct))));
    }

    private static async Task<IResult> ProbarCorreo(SolicitudPruebaCorreo s, HttpContext http, SgdiDbContext db, IProveedorCorreo correo, IServicioParametros parametros,
        TimeProvider reloj, CancellationToken ct)
    {
        var destino = s.Destino?.Trim();
        if (string.IsNullOrEmpty(destino)) destino = await parametros.TextoAsync(ClavesParametro.CorreoPruebaDestino, ct);
        if (string.IsNullOrWhiteSpace(destino))
        {
            var yo = http.User.IdObligatorio();
            destino = await db.Usuarios.AsNoTracking().Where(u => u.Id == yo).Select(u => u.Correo).FirstAsync(ct);
        }
        var r = await EstadoServicios.ProbarCorreoAsync(db, correo, parametros, destino.Trim(), reloj.GetUtcNow(), ct);
        return Results.Ok(Dto(r));
    }

    private static async Task<IResult> ProbarAntivirus(SgdiDbContext db, IAnalizadorAntivirus antivirus, TimeProvider reloj, CancellationToken ct)
        => Results.Ok(Dto(await EstadoServicios.ProbarAntivirusAsync(db, antivirus, reloj.GetUtcNow(), ct)));
}
