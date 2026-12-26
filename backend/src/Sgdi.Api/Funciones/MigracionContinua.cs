using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Migración continua: mientras SharePoint o la carpeta de red sigan en uso, cada noche se vuelve a leer el mismo origen con
/// el ajuste guardado (serie por carpeta, valores por defecto) y se importa solo lo nuevo. Lo ya migrado se omite por su
/// referencia, así que no duplica nada. Al terminar avisa a quien la programó, con el acta de lo migrado.
/// </summary>
public static partial class MigracionSharePoint
{
    public sealed record SolicitudProgramar(Guid Inventario, int Hora);
    public sealed record CambioProgramacion(int Hora, bool Activa);
    public sealed record ProgramacionDto(Guid Id, string Origen, string Descripcion, int Hora, bool Activa, DateTimeOffset? UltimaCorrida,
        string? UltimoEstado, string? UltimoResumen, IReadOnlyList<Guid> Importaciones, DateTimeOffset CreadoEn);

    private static void MapearContinua(RouteGroupBuilder x)
    {
        x.MapGet("/programaciones", async (SgdiDbContext db, CancellationToken ct) =>
            Results.Ok((await db.MigracionesProgramadas.AsNoTracking().OrderBy(p => p.CreadoEn).ToListAsync(ct)).Select(Dto)));
        x.MapPost("/programaciones", Programar);
        x.MapPut("/programaciones/{id:guid}", async (Guid id, CambioProgramacion c, SgdiDbContext db, CancellationToken ct) =>
        {
            if (c.Hora is < 0 or > 23) return Respuestas.Validacion("hora", "La hora va de 0 a 23.");
            var p = await db.MigracionesProgramadas.FirstOrDefaultAsync(v => v.Id == id, ct);
            if (p is null) return Results.NotFound();
            p.Hora = c.Hora; p.Activa = c.Activa;
            await db.SaveChangesAsync(ct);
            return Results.Ok(Dto(p));
        });
        x.MapDelete("/programaciones/{id:guid}", async (Guid id, SgdiDbContext db, CancellationToken ct) =>
        {
            var p = await db.MigracionesProgramadas.FirstOrDefaultAsync(v => v.Id == id, ct);
            if (p is null) return Results.NotFound();
            db.MigracionesProgramadas.Remove(p);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
        x.MapPost("/programaciones/{id:guid}/correr", async (Guid id, SgdiDbContext db, IServiceScopeFactory alcances, IHostApplicationLifetime vida, CancellationToken ct) =>
        {
            if (!await db.MigracionesProgramadas.AnyAsync(p => p.Id == id, ct)) return Results.NotFound();
            _ = Task.Run(() => CorrerAsync(alcances, id, vida.ApplicationStopping));
            return Results.Accepted();
        });
    }

    private static ProgramacionDto Dto(MigracionProgramada p) => new(p.Id, p.Origen, p.Descripcion, p.Hora, p.Activa, p.UltimaCorrida, p.UltimoEstado, p.UltimoResumen,
        (p.UltimasImportaciones ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Guid.Parse).ToList(), p.CreadoEn);

    private static async Task<IResult> Programar(SolicitudProgramar s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (s.Hora is < 0 or > 23) return Respuestas.Validacion("hora", "La hora va de 0 a 23.");
        var yo = http.User.IdObligatorio();
        var fila = await db.InventariosMigracion.AsNoTracking().FirstOrDefaultAsync(x => x.Id == s.Inventario && x.CreadoPor == yo, ct);
        if (fila is null) return Respuestas.NoEncontrado("El inventario");
        if (fila.Mapeo is null) return Respuestas.Error("Primero simule o importe ese inventario: la programación usa el último ajuste guardado.", 409);
        var inv = JsonSerializer.Deserialize<InventarioSp>(fila.Datos, JsonInv)!;
        var origen = inv.Origen == "carpeta" ? "carpeta" : "sharepoint";
        if (await db.MigracionesProgramadas.AnyAsync(p => p.Origen == origen && p.Biblioteca == (origen == "carpeta" ? null : inv.BibliotecaId) && p.Raiz == inv.Raiz && p.Nivel == inv.Nivel, ct))
            return Respuestas.Error("Ese origen ya tiene una migración continua programada.", 409);
        var p = new MigracionProgramada
        {
            Origen = origen, Descripcion = fila.Descripcion, Biblioteca = origen == "carpeta" ? null : inv.BibliotecaId, Raiz = inv.Raiz, Nivel = inv.Nivel,
            Mapeo = fila.Mapeo, Hora = s.Hora, CreadoPor = yo, CreadoEn = DateTimeOffset.UtcNow,
        };
        db.MigracionesProgramadas.Add(p);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "migracion.programada",
            Descripcion: $"Programó la migración continua de {p.Descripcion} todos los días a las {p.Hora}:00.", EntidadTipo: "MigracionProgramada", EntidadId: p.Id.ToString()), ct);
        return Results.Ok(Dto(p));
    }

    /// <summary>Las programaciones activas a las que ya les toca hoy (hora de Costa Rica) y que no han corrido hoy.</summary>
    public static IEnumerable<MigracionProgramada> Pendientes(IEnumerable<MigracionProgramada> todas, DateTimeOffset ahora)
    {
        var local = ahora.ToOffset(Cr);
        return todas.Where(p => p.Activa && local.Hour >= p.Hora && (p.UltimaCorrida is null || p.UltimaCorrida.Value.ToOffset(Cr).Date < local.Date));
    }

    /// <summary>Revisa y corre las que tocan (lo llama el servicio en segundo plano cada pocos minutos).</summary>
    public static async Task RevisarProgramadasAsync(IServiceScopeFactory alcances, CancellationToken ct)
    {
        List<Guid> ids;
        await using (var a = alcances.CreateAsyncScope())
        {
            var db = a.ServiceProvider.GetRequiredService<SgdiDbContext>();
            ids = Pendientes(await db.MigracionesProgramadas.AsNoTracking().Where(p => p.Activa).ToListAsync(ct), DateTimeOffset.UtcNow).Select(p => p.Id).ToList();
        }
        foreach (var id in ids) await CorrerAsync(alcances, id, ct);
    }

    /// <summary>Lee el origen otra vez, aplica el ajuste guardado e importa lo nuevo. Deja el resultado en la programación y avisa.</summary>
    public static async Task CorrerAsync(IServiceScopeFactory alcances, Guid id, CancellationToken ct)
    {
        await using var a = alcances.CreateAsyncScope();
        var sp = a.ServiceProvider;
        var db = sp.GetRequiredService<SgdiDbContext>();
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("MigracionContinua");
        var p = await db.MigracionesProgramadas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return;
        if (!UnaImportacion.Wait(0))
        {
            // Otra migración en curso: se reintenta en la próxima revisión (no se marca como corrida).
            p.UltimoEstado = "Pospuesta"; p.UltimoResumen = "Había otra migración en curso; se reintenta en unos minutos.";
            await db.SaveChangesAsync(ct);
            return;
        }
        var config = sp.GetRequiredService<IConfiguration>();
        var t = new Trabajo { Tipo = "programada", Usuario = p.CreadoPor };
        string estado, resumen;
        try
        {
            InventarioSp inv;
            if (p.Origen == "carpeta")
            {
                var raiz = BaseCarpeta(config) ?? throw new IOException("La carpeta de origen ya no está disponible en el servidor.");
                inv = LeerCarpeta(raiz, p.Raiz, p.Nivel, t.Id, p.CreadoPor, null, ct);
            }
            else
            {
                if (!Configurado(config)) throw new IOException("La integración «Migración desde SharePoint» ya no está configurada.");
                inv = await LeerInventarioAsync(new Graph(config, sp.GetRequiredService<IHttpClientFactory>()), new SolicitudInventario(p.Biblioteca!, p.Raiz, p.Nivel), t, ct);
            }
            var m = JsonSerializer.Deserialize<MapeoSp>(p.Mapeo, JsonInv)! with { Inventario = inv.Id };
            var plan = await PlanificarAsync(db, inv, m, ct);
            if (plan.Error is not null) throw new InvalidOperationException(plan.Error);
            plan = await SoloNuevoAsync(db, plan, ct);
            var nuevos = plan.Carpetas.Sum(c => c.Archivos.Count);
            if (nuevos == 0)
            {
                (estado, resumen) = ("Sin novedades", $"Se revisaron {inv.Expedientes.Count} carpetas: no hay archivos nuevos.");
                p.UltimasImportaciones = null;
            }
            else
            {
                await ImportarAsync(p.Origen == "carpeta" ? null : new Graph(config, sp.GetRequiredService<IHttpClientFactory>()), BaseCarpeta(config), alcances, plan, inv, m.Versiones, t, ct);
                var exp = t.Informes.Sum(i => i.ExpedientesNuevos);
                var docs = t.Informes.Sum(i => i.DocumentosNuevos);
                var err = t.Informes.Sum(i => i.TotalErrores);
                estado = err > 0 ? "Terminada con errores" : "Terminada";
                resumen = $"{docs} documento(s) nuevo(s) en {exp} expediente(s) nuevo(s)" + (err > 0 ? $"; {err} error(es)." : ".");
                p.UltimasImportaciones = string.Join(',', t.Informes.Select(i => i.Id));
            }
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            (estado, resumen) = ("Error", e.Message.Length > 900 ? e.Message[..900] : e.Message);
            log.LogWarning(e, "La migración continua {Programacion} falló.", id);
        }
        finally { UnaImportacion.Release(); }

        p.UltimaCorrida = DateTimeOffset.UtcNow; p.UltimoEstado = estado; p.UltimoResumen = resumen;
        await db.SaveChangesAsync(ct);
        // Solo se avisa cuando hay algo que contar: novedades o un problema.
        if (estado != "Sin novedades")
            await sp.GetRequiredService<ServicioNotificaciones>().AUsuariosAsync([p.CreadoPor],
                new Aviso("migracion.continua", estado == "Error" ? $"La migración continua de {p.Descripcion} falló" : $"Migración continua: {p.Descripcion}",
                    resumen + (estado == "Error" ? "" : " Descargue el acta en Migración de datos."), "/migracion"), null, ct);
    }

    /// <summary>
    /// Deja en el plan solo lo nuevo: archivos que no se migraron antes y carpetas que todavía no son expediente. Así la corrida
    /// nocturna no vuelve a descargar todo el origen.
    /// </summary>
    private static async Task<Plan> SoloNuevoAsync(SgdiDbContext db, Plan plan, CancellationToken ct)
    {
        var pre = plan.Prefijo;
        var refsDoc = plan.Carpetas.SelectMany(c => c.Archivos).Select(x => $"{pre}{x.Id}").ToList();
        var refsExp = plan.Carpetas.Select(c => c.Ref).ToList();
        var docs = (await db.Documentos.AsNoTracking().Where(d => d.ReferenciaMigracion != null && refsDoc.Contains(d.ReferenciaMigracion)).Select(d => d.ReferenciaMigracion!).ToListAsync(ct)).ToHashSet();
        var exps = (await db.Expedientes.AsNoTracking().Where(e => e.ReferenciaMigracion != null && refsExp.Contains(e.ReferenciaMigracion)).Select(e => e.ReferenciaMigracion!).ToListAsync(ct)).ToHashSet();
        return plan with
        {
            Carpetas = plan.Carpetas
                .Select(c => c with { Archivos = c.Archivos.Where(x => !docs.Contains($"{pre}{x.Id}")).ToList() })
                .Where(c => c.Archivos.Count > 0 || !exps.Contains(c.Ref))
                .ToList(),
        };
    }
}

/// <summary>Revisa cada 10 minutos si a alguna migración continua le toca correr.</summary>
public sealed class ServicioMigracionContinua(IServiceScopeFactory alcances, ILogger<ServicioMigracionContinua> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromMinutes(2), ct);
        while (!ct.IsCancellationRequested)
        {
            try { await MigracionSharePoint.RevisarProgramadasAsync(alcances, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al revisar las migraciones continuas."); }
            await Task.Delay(TimeSpan.FromMinutes(10), ct);
        }
    }
}
