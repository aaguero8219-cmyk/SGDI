using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Api.Funciones;

/// <summary>Lo que se midió en una vuelta de la vigilancia de SGDI.</summary>
public sealed record MedicionSalud(int Peticiones, int Errores5xx, long P95Ms, long BdMs, IReadOnlyList<EspacioDisco> Discos);
public sealed record EspacioDisco(string Ruta, long Libres, long Total);

/// <summary>
/// Cuenta las peticiones a /api de la última ventana: cuántas, cuántas terminaron en error del servidor (5xx) y cuánto
/// tardaron. La vigilancia la vacía en cada vuelta. Es un singleton: la anota un middleware de Program.cs.
/// </summary>
public sealed class MonitorPeticiones
{
    private const int Maximo = 50_000;
    private readonly object _cerrojo = new();
    private List<long> _duraciones = new(1024);
    private int _errores;

    public void Anotar(long ms, bool errorServidor)
    {
        lock (_cerrojo)
        {
            if (_duraciones.Count < Maximo) _duraciones.Add(ms);
            if (errorServidor) _errores++;
        }
    }

    /// <summary>Devuelve la ventana y empieza otra.</summary>
    public (int Peticiones, int Errores, long P95) Tomar()
    {
        List<long> d; int e;
        lock (_cerrojo) { d = _duraciones; e = _errores; _duraciones = new(1024); _errores = 0; }
        if (d.Count == 0) return (0, e, 0);
        d.Sort();
        return (d.Count, e, d[Math.Min(d.Count - 1, (int)Math.Ceiling(d.Count * 0.95) - 1)]);
    }

    /// <summary>Rutas que no cuentan: las que se quedan abiertas a propósito (descargas largas, audio) y la salud misma.</summary>
    public static bool Cuenta(PathString ruta) => ruta.StartsWithSegments("/api") && !ruta.StartsWithSegments("/api/salud")
        && !(ruta.Value?.Contains("/descargar", StringComparison.OrdinalIgnoreCase) ?? false)
        && !(ruta.Value?.Contains("/audio", StringComparison.OrdinalIgnoreCase) ?? false);
}

/// <summary>
/// Vigila al propio SGDI cada 10 minutos: errores del servidor, lentitud, la base de datos y el espacio en disco; y al
/// arrancar, si se reinició dos veces en poco tiempo. Avisa en la campana (y por correo) a quien administra los parámetros
/// cuando aparece un problema y cuando se normaliza; no repite el aviso mientras el problema siga igual.
/// </summary>
public sealed class VigilanciaSgdi(IServiceScopeFactory alcances, MonitorPeticiones monitor, IConfiguration config, TimeProvider reloj,
    ILogger<VigilanciaSgdi> log) : BackgroundService
{
    public static readonly TimeSpan Intervalo = TimeSpan.FromMinutes(10);
    public const long DiscoMinimoBytes = 2L * 1024 * 1024 * 1024;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            await using var a = alcances.CreateAsyncScope();
            await EstadoServicios.RegistrarArranqueAsync(a.ServiceProvider.GetRequiredService<SgdiDbContext>(),
                a.ServiceProvider.GetRequiredService<ServicioNotificaciones>(), reloj.GetUtcNow(), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "No se pudo registrar el arranque."); }

        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(Intervalo, ct);
            try
            {
                await using var a = alcances.CreateAsyncScope();
                var sp = a.ServiceProvider;
                var db = sp.GetRequiredService<SgdiDbContext>();
                var reloj0 = Stopwatch.StartNew();
                await db.Database.ExecuteSqlRawAsync("SELECT 1", ct);
                var bd = reloj0.ElapsedMilliseconds;
                var (n, e, p95) = monitor.Tomar();
                var m = new MedicionSalud(n, e, p95, bd, Discos(config));
                var problemas = Problemas(m);
                await EstadoServicios.RegistrarSaludAsync(db, sp.GetRequiredService<ServicioNotificaciones>(), problemas, Resumen(m), reloj.GetUtcNow(), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Fallo al vigilar SGDI.");
                try
                {
                    await using var a = alcances.CreateAsyncScope();
                    await EstadoServicios.RegistrarSaludAsync(a.ServiceProvider.GetRequiredService<SgdiDbContext>(),
                        a.ServiceProvider.GetRequiredService<ServicioNotificaciones>(), [$"La base de datos no respondió: {ex.Message}"], "", reloj.GetUtcNow(), ct);
                }
                catch (Exception ex2) when (ex2 is not OperationCanceledException) { log.LogError(ex2, "La base de datos no responde: no se pudo dejar el aviso."); }
            }
        }
    }

    /// <summary>Las carpetas donde SGDI escribe: la de archivos (si es local) y la temporal.</summary>
    public static IReadOnlyList<EspacioDisco> Discos(IConfiguration config)
    {
        var rutas = new[] { config["Almacenamiento:SistemaArchivos:Ruta"], Path.GetTempPath() }
            .Where(r => !string.IsNullOrWhiteSpace(r) && Directory.Exists(r)).Select(r => r!).ToList();
        var vistas = new HashSet<string>();
        var r = new List<EspacioDisco>();
        foreach (var ruta in rutas)
        {
            try
            {
                var d = new DriveInfo(Path.GetFullPath(ruta));
                if (vistas.Add(d.Name)) r.Add(new EspacioDisco(ruta, d.AvailableFreeSpace, d.TotalSize));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return r;
    }

    /// <summary>Qué está mal en una medición, en palabras para la campana. Vacío = todo en orden.</summary>
    public static IReadOnlyList<string> Problemas(MedicionSalud m)
    {
        var p = new List<string>();
        if (m.Errores5xx >= 5 && m.Peticiones > 0 && m.Errores5xx * 100 >= m.Peticiones * 5)
            p.Add($"{m.Errores5xx} de {m.Peticiones} peticiones de los últimos 10 minutos terminaron en error del servidor.");
        if (m.Peticiones >= 20 && m.P95Ms > 3000)
            p.Add($"Está lento: 1 de cada 20 peticiones tarda más de {m.P95Ms / 1000.0:0.#} s.");
        if (m.BdMs > 2000)
            p.Add($"La base de datos tardó {m.BdMs / 1000.0:0.#} s en responder una consulta mínima.");
        foreach (var d in m.Discos)
            if (d.Total > 0 && (d.Libres < DiscoMinimoBytes || d.Libres * 10 < d.Total))
                p.Add($"Queda poco espacio en {d.Ruta}: {d.Libres / 1073741824.0:0.#} GB libres de {d.Total / 1073741824.0:0.#} GB.");
        return p;
    }

    public static string Resumen(MedicionSalud m) =>
        $"{m.Peticiones} peticiones en 10 min, {m.Errores5xx} con error, 95 % en menos de {m.P95Ms} ms; base de datos {m.BdMs} ms"
        + string.Concat(m.Discos.Select(d => $"; {d.Ruta}: {d.Libres / 1073741824.0:0.#} GB libres"));
}
