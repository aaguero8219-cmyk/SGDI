using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Infraestructura.Archivo;

/// <summary>
/// Purga de los archivos que la ciudadanía adjunta en el portal: cuando la solicitud lleva cerrada el plazo parametrizado
/// (<see cref="ClavesParametro.PortalAdjuntosDias"/>; 0 = nunca), se borran del almacenamiento y de la base, con constancia en la bitácora.
/// </summary>
public static class PurgaAdjuntosPortal
{
    public static async Task<int> PurgarAsync(SgdiDbContext db, ServicioAlmacenamiento almacenamiento, IRegistroBitacora bitacora, IServicioParametros parametros,
        DateTimeOffset ahora, CancellationToken ct)
    {
        var dias = await parametros.EnteroAsync(ClavesParametro.PortalAdjuntosDias, 0, ct);
        if (dias <= 0) return 0;
        var limite = ahora.AddDays(-dias);
        var lote = await db.AdjuntosSolicitud.Where(a => a.SolicitudId != null && db.Solicitudes.Any(s => s.Id == a.SolicitudId
                && (s.Estado == EstadoSolicitud.Atendida || s.Estado == EstadoSolicitud.Rechazada || s.Estado == EstadoSolicitud.Desistida)
                && (s.RespondidaEn ?? s.RecibidaEn) < limite))
            .OrderBy(a => a.CreadoEn).Take(200).ToListAsync(ct);
        if (lote.Count == 0) return 0;
        foreach (var a in lote) await almacenamiento.EliminarArchivoAsync(a.Archivo, ct);
        db.AdjuntosSolicitud.RemoveRange(lote);
        await db.SaveChangesAsync(ct);
        var codigos = await db.Solicitudes.AsNoTracking().Where(s => lote.Select(a => a.SolicitudId).Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Codigo, ct);
        foreach (var g in lote.GroupBy(a => a.SolicitudId!.Value))
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "solicitud.adjuntos_purgados", Severidad: SeveridadEvento.Media,
                Descripcion: $"Se borraron {g.Count()} adjunto(s) del portal de {codigos.GetValueOrDefault(g.Key, "la solicitud")}: lleva más de {dias} días cerrada.",
                EntidadTipo: "SolicitudInformacion", EntidadId: g.Key.ToString(), Detalle: new { archivos = g.Select(a => a.NombreArchivo).ToArray(), dias }), ct);
        return lote.Count;
    }
}
