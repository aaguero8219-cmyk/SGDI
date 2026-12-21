using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>
/// Verificación periódica de los libros de actas: una vez al día comprueba la huella de cada acta asentada (y del índice de cierre) en todos
/// los tomos. Si aparece una alteración o un acta ilegible que no estaba en la verificación anterior, avisa a la Auditoría Interna.
/// </summary>
public sealed class VerificadorLibrosActas(IServiceScopeFactory fabrica, TimeProvider reloj, ILogger<VerificadorLibrosActas> log) : BackgroundService
{
    public const string Codigo = "verificacion_libros_actas";

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromMinutes(3), ct);
        while (!ct.IsCancellationRequested)
        {
            try { await RevisarAsync(false, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al verificar los libros de actas."); }
            await Task.Delay(TimeSpan.FromHours(1), ct);
        }
    }

    /// <summary>Verifica todos los tomos (si no se hizo en las últimas 20 horas, salvo <paramref name="forzar"/>). Devuelve cuántos tomos tienen problemas.</summary>
    public async Task<(int Tomos, int ConProblemas)> RevisarAsync(bool forzar, CancellationToken ct)
    {
        await using var alcance = fabrica.CreateAsyncScope();
        var sp = alcance.ServiceProvider;
        var db = sp.GetRequiredService<SgdiDbContext>();
        var ahora = reloj.GetUtcNow();
        var tarea = await db.Tareas.FirstOrDefaultAsync(t => t.Codigo == Codigo, ct);
        if (!forzar && tarea is not null && ahora - tarea.UltimaEjecucion < TimeSpan.FromHours(20)) return (0, 0);
        if (tarea is null) db.Tareas.Add(tarea = new TareaProgramada { Codigo = Codigo });
        tarea.UltimaEjecucion = ahora;
        await db.SaveChangesAsync(ct);

        var actas = sp.GetRequiredService<ServicioActas>();
        var bitacora = sp.GetRequiredService<IRegistroBitacora>();
        var avisos = sp.GetRequiredService<ServicioNotificaciones>();
        var libros = await db.LibrosActas.Where(l => db.AsientosLibro.Any(a => a.LibroId == l.Id)).OrderBy(l => l.OrganoId).ThenBy(l => l.Tomo).ToListAsync(ct);
        var organos = await db.OrganosColegiados.AsNoTracking().ToDictionaryAsync(o => o.Id, ct);
        int conProblemas = 0, actasRevisadas = 0;
        foreach (var l in libros)
        {
            var (antesAlteradas, antesSinLeer) = (l.VerificacionAlteradas, l.VerificacionSinLeer);
            ResultadoVerificacionLibro r;
            try { r = await actas.VerificarLibroAsync(l, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "No se pudo verificar el tomo {Tomo} del libro {Libro}.", l.Tomo, l.Id);
                continue;
            }
            actasRevisadas += r.Asientos.Count;
            if (r.Alteradas == 0 && r.SinLeer == 0) continue;
            conProblemas++;
            // Solo se avisa cuando el resultado empeora: un problema ya avisado no se repite cada día (queda en el tomo y en la bitácora).
            if (r.Alteradas <= antesAlteradas && r.SinLeer <= antesSinLeer) continue;
            var o = organos.GetValueOrDefault(l.OrganoId);
            var nombre = o?.Nombre ?? "órgano";
            var detalle = $"{r.Alteradas} alterada(s), {r.SinLeer} sin leer" + (r.IndiceIntegro == false ? "; el índice de cierre no conserva su huella" : "");
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "libro_actas.verificacion", ResultadoEvento.Fallo,
                r.Alteradas > 0 ? SeveridadEvento.Critica : SeveridadEvento.Alta,
                $"Verificación periódica del tomo {l.Tomo} del libro de actas del {nombre}: {detalle}.", "LibroActas", l.Id.ToString()), ct);
            try
            {
                var auditores = await db.MiembrosOrgano.AsNoTracking().Where(m => m.OrganoId == l.OrganoId && m.Activo && m.Rol == RolOrgano.Auditoria)
                    .Select(m => m.UsuarioId).ToListAsync(ct);
                var aviso = new Aviso("libro_actas.verificacion", $"Libro de actas: revisar el tomo {l.Tomo} del {nombre}",
                    $"La verificación periódica encontró {detalle}. Si el daño se confirma, restituya las actas desde el respaldo o consigne la razón de reposición.",
                    "/acuerdos/libros", ForzarCorreo: true);
                if (auditores.Count > 0) await avisos.AUsuariosAsync(auditores, aviso, null, ct);
                await avisos.APermisoAsync(Permisos.AcuerdosAuditar, aviso, null, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "No se pudo avisar del resultado de la verificación del tomo {Tomo}.", l.Tomo);
            }
        }
        if (libros.Count > 0)
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Sistema, "libro_actas.verificacion_periodica",
                conProblemas > 0 ? ResultadoEvento.Fallo : ResultadoEvento.Exito, conProblemas > 0 ? SeveridadEvento.Alta : SeveridadEvento.Info,
                $"Verificación periódica de los libros de actas: {libros.Count} tomo(s), {actasRevisadas} acta(s), {conProblemas} tomo(s) con problemas."), ct);
        return (libros.Count, conProblemas);
    }
}
