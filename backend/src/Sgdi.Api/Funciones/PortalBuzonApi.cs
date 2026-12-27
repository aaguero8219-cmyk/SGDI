using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Bitacora;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.FirmaDigital;

namespace Sgdi.Api.Funciones;

public sealed record NotificacionBuzonDto(Guid Id, string Codigo, string Documento, string? Titulo, string? Mensaje, DateTimeOffset EnviadaEn,
    DateTimeOffset? AbiertaEn, DateOnly? TenidaPorNotificadaEl);

/// <summary>
/// Buzón de notificaciones de la cuenta del portal: reúne las notificaciones formales enviadas al correo verificado de la
/// persona. Abrir el documento desde aquí deja el mismo acuse que el enlace del correo (fecha, IP y bitácora).
/// </summary>
public static class PortalBuzonApi
{
    public static void Mapear(RouteGroupBuilder g)
    {
        g.MapGet("/notificaciones", Listar);
        g.MapGet("/notificaciones/{id:guid}/documento", Abrir);
    }

    private static async Task<string?> CorreoAsync(ClaimsPrincipal u, SgdiDbContext db, CancellationToken ct)
    {
        var id = PortalCiudadanoApi.Cuenta(u);
        return await db.CuentasCiudadanas.AsNoTracking().Where(c => c.Id == id && c.CorreoVerificadoEn != null).Select(c => c.Correo).FirstOrDefaultAsync(ct);
    }

    private static async Task<IResult> Listar(HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var correo = await CorreoAsync(http.User, db, ct);
        if (correo is null) return Results.Ok(Array.Empty<NotificacionBuzonDto>());
        var lista = await db.NotificacionesFormales.AsNoTracking()
            .Where(n => n.Correo.ToLower() == correo && n.Error == null)
            .OrderByDescending(n => n.EnviadaEn).Take(200)
            .Join(db.Documentos.AsNoTracking(), n => n.DocumentoId, d => d.Id, (n, d) => new NotificacionBuzonDto(n.Id, n.Codigo, d.NumeroOficial ?? d.Codigo, d.Titulo,
                n.Mensaje, n.EnviadaEn, n.AbiertaEn, n.TenidaPorNotificadaEl))
            .ToListAsync(ct);
        return Results.Ok(lista);
    }

    private static async Task<IResult> Abrir(Guid id, HttpContext http, SgdiDbContext db, VersionesFirmadas versiones, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var correo = await CorreoAsync(http.User, db, ct);
        if (correo is null) return Results.NotFound();
        var n = await db.NotificacionesFormales.FirstOrDefaultAsync(x => x.Id == id && x.Correo.ToLower() == correo && x.Error == null, ct);
        if (n is null) return Results.NotFound();
        var v = await db.Versiones.FirstOrDefaultAsync(x => x.DocumentoId == n.DocumentoId && x.Numero == n.Version && x.DestruidaEn == null, ct);
        if (v is null) return Results.NotFound();
        var primera = n.AbiertaEn is null;
        n.AbiertaEn ??= reloj.GetUtcNow();
        n.AbiertaIp ??= http.Connection.RemoteIpAddress?.ToString();
        n.Aperturas++;
        await db.SaveChangesAsync(ct);
        if (primera)
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.notificacion_acuse",
                Descripcion: $"Acuse de la notificación {n.Codigo}: {n.Destinatario} abrió el documento desde su buzón del portal.",
                EntidadTipo: "Documento", EntidadId: n.DocumentoId.ToString(), Usuario: "ciudadano:" + correo), ct);
        http.Response.Headers.CacheControl = "no-store";
        return Results.File(await versiones.LeerAsync(v, ct), v.TipoContenido, v.NombreArchivo);
    }
}
