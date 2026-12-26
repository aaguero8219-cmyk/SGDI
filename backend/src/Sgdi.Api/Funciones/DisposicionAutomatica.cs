using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Disposición automática (Ley 7202 y su reglamento): el primer día hábil de cada mes revisa qué expedientes y documentos ya
/// cumplieron su plazo de conservación y lo propone a Archivo y al Comité de selección y eliminación; además recuerda las
/// transferencias del cronograma a 15, 7 y 1 día de su fecha. Nada se elimina ni transfiere sin el acta aprobada.
/// </summary>
public static class DisposicionAutomatica
{
    private static DateOnly? ultimoDia;

    public static async Task RevisarAsync(IServiceProvider sp, CancellationToken ct)
    {
        var reloj = sp.GetRequiredService<TimeProvider>();
        var ahora = reloj.GetUtcNow();
        if (ahora.ToOffset(TimeSpan.FromHours(-6)).Hour < 7) return;
        var hoy = await SolicitudesApi.HoyAsync(sp.GetRequiredService<IServicioParametros>(), reloj, ct);
        if (ultimoDia == hoy) return;
        ultimoDia = hoy;
        var db = sp.GetRequiredService<SgdiDbContext>();
        var avisos = sp.GetRequiredService<ServicioNotificaciones>();

        // Propuesta mensual: una sola vez por mes (se comprueba en los avisos ya enviados, sobrevive a reinicios).
        var inicioMes = new DateTimeOffset(hoy.Year, hoy.Month, 1, 0, 0, 0, TimeSpan.FromHours(-6)).ToUniversalTime(); // Npgsql solo acepta offset 0
        if (!await db.Notificaciones.AnyAsync(n => n.Tipo == "disposicion.mensual" && n.CreadoEn >= inicioMes, ct))
        {
            var r = await Disposicion.ResumenAsync(db, ahora, ct);
            if (r.PorTransferir + r.PorDisponer + r.ProximosNoventaDias > 0)
            {
                var aviso = new Aviso("disposicion.mensual", $"Disposición del mes: {r.PorTransferir} por transferir y {r.PorDisponer} por disponer",
                    $"Ya cumplieron su plazo de conservación {r.PorTransferir} para transferencia y {r.PorDisponer} para eliminación o conservación permanente; " +
                    $"{r.ProximosNoventaDias} vencen en los próximos 90 días. Prepare las actas para el Comité.", "/retencion");
                await avisos.APermisoAsync(Permisos.DisposicionGestionar, aviso, null, ct);
                if (r.PorDisponer > 0) await avisos.APermisoAsync(Permisos.DisposicionAprobar, aviso, null, ct);
            }
        }

        // Recordatorio del cronograma de transferencias.
        var proximas = await db.Set<Sgdi.Dominio.Archivo.CronogramaTransferencia>().AsNoTracking()
            .Where(c => c.ActaId == null && c.FechaProgramada >= hoy && c.FechaProgramada <= hoy.AddDays(15))
            .Select(c => new { c.FechaProgramada, area = c.Area != null ? c.Area.Nombre : "—" }).ToListAsync(ct);
        foreach (var c in proximas)
        {
            var dias = c.FechaProgramada.DayNumber - hoy.DayNumber;
            if (dias is not (15 or 7 or 1)) continue;
            await avisos.APermisoAsync(Permisos.DisposicionGestionar, new Aviso("transferencia.recordatorio",
                $"Transferencia de {c.area} en {dias} día{(dias == 1 ? "" : "s")}", $"Programada para el {c.FechaProgramada:dd/MM/yyyy}. Prepare la lista de remisión.", "/transferencias"), null, ct);
        }
    }
}
