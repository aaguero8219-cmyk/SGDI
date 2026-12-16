using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Infraestructura.Archivo;

/// <summary>
/// Al terminar una suplencia (antes de tiempo o por vencer), los trámites que se reasignaron al suplente «por la suplencia» y
/// siguen abiertos vuelven a la persona titular, con su fecha límite. Si la titular ya no está activa o cambió de unidad, se quedan.
/// </summary>
public static class DevolucionSuplencia
{
    /// <summary>Devuelve los trámites de una suplencia ya terminada. Devuelve cuántos volvieron.</summary>
    public static async Task<int> DevolverAsync(SgdiDbContext db, IRegistroBitacora bitacora, ServicioNotificaciones avisos, Guid delegacionId,
        DateTimeOffset ahora, CancellationToken ct)
    {
        var d = await db.Delegaciones.AsNoTracking().Include(x => x.Titular).Include(x => x.Suplente).FirstOrDefaultAsync(x => x.Id == delegacionId, ct);
        if (d?.Titular is not { Activo: true } titular) return 0;
        var abiertas = await db.Distribuciones.Include(x => x.Documento).Where(x => x.SuplenciaId == delegacionId && x.UsuarioDestinoId == d.SuplenteId
            && (x.Estado == EstadoDistribucion.Pendiente || x.Estado == EstadoDistribucion.Recibida)).ToListAsync(ct);
        var devueltas = new List<(Distribucion Antes, Distribucion Nueva)>();
        foreach (var x in abiertas.Where(x => x.UnidadDestinoId == titular.UnidadId))
        {
            // Si la titular ya tiene ese documento abierto, no se duplica.
            if (await db.Distribuciones.AnyAsync(o => o.DocumentoId == x.DocumentoId && o.UsuarioDestinoId == titular.Id
                && (o.Estado == EstadoDistribucion.Pendiente || o.Estado == EstadoDistribucion.Recibida), ct)) continue;
            x.Estado = EstadoDistribucion.Devuelta; x.AtendidoEn = ahora;
            x.Respuesta = $"Devuelto a {titular.NombreCompleto} al terminar la suplencia de {d.Suplente!.NombreCompleto}.";
            var n = new Distribucion
            {
                DocumentoId = x.DocumentoId, UnidadDestinoId = x.UnidadDestinoId, UsuarioDestinoId = titular.Id, Tipo = TipoDistribucion.Tramite,
                Instruccion = x.Instruccion, FechaLimite = x.FechaLimite, EnviadoPor = x.EnviadoPor, Asignacion = true, OrigenId = x.OrigenId,
            };
            db.Distribuciones.Add(n);
            devueltas.Add((x, n));
        }
        if (devueltas.Count == 0) return 0;
        await db.SaveChangesAsync(ct);
        foreach (var (antes, n) in devueltas)
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "distribucion.devuelta_titular",
                Descripcion: $"{antes.Documento!.NumeroOficial ?? antes.Documento.Codigo} volvió de {d.Suplente!.NombreCompleto} a {titular.NombreCompleto} al terminar la suplencia.",
                EntidadTipo: "Documento", EntidadId: antes.DocumentoId.ToString(), Detalle: new { delegacion = d.Id, anterior = antes.Id, nueva = n.Id }), ct);
        await avisos.AUsuariosAsync([titular.Id], AvisosSuplencia.Devueltos(titular.NombreCompleto, d.Suplente!.NombreCompleto, devueltas.Count, true), null, ct);
        await avisos.AUsuariosAsync([d.SuplenteId], AvisosSuplencia.Devueltos(titular.NombreCompleto, d.Suplente.NombreCompleto, devueltas.Count, false), null, ct);
        return devueltas.Count;
    }

    /// <summary>Tarea diaria: suplencias vencidas o terminadas que aún tienen trámites suyos abiertos en manos del suplente.</summary>
    public static async Task<int> RevisarAsync(SgdiDbContext db, IRegistroBitacora bitacora, ServicioNotificaciones avisos, DateOnly hoy, DateTimeOffset ahora, CancellationToken ct)
    {
        var ids = await db.Delegaciones.AsNoTracking().Where(d => d.RevocadaEn != null || d.Hasta < hoy)
            .Where(d => db.Distribuciones.Any(x => x.SuplenciaId == d.Id && x.UsuarioDestinoId == d.SuplenteId
                && (x.Estado == EstadoDistribucion.Pendiente || x.Estado == EstadoDistribucion.Recibida)))
            .Select(d => d.Id).Take(50).ToListAsync(ct);
        var total = 0;
        foreach (var id in ids) total += await DevolverAsync(db, bitacora, avisos, id, ahora, ct);
        return total;
    }
}
