using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Infraestructura.Almacenamiento;

/// <summary>Resultado de una pasada de sincronización hacia un repositorio fuera de línea.</summary>
public sealed record SincronizacionRepositorio(string Rol, string Proveedor, string Nombre, int Copiadas, int Fallidas, long Bytes, int Pendientes, string? Detalle);

public sealed record PasadaSincronizacion(DateTimeOffset IniciadaEn, DateTimeOffset TerminadaEn, bool Completa, IReadOnlyList<SincronizacionRepositorio> Repositorios);

/// <summary>
/// Sincronización nocturna de los repositorios fuera de línea: dentro de la ventana parametrizada (por defecto de 1:00 a
/// 5:00, hora local) copia al repositorio secundario y al terciario las versiones que aún no tienen. La copia es el mismo
/// objeto cifrado, byte a byte y en la misma ubicación: el contenido nunca se descifra. Lo que no alcance a subir en la
/// ventana queda para la noche siguiente. Deja la pasada en la bitácora y avisa si algo falló.
/// </summary>
public sealed class SincronizadorReplicas(IServiceScopeFactory fabrica, TimeProvider reloj, ILogger<SincronizadorReplicas> log) : BackgroundService
{
    public const string Codigo = "sincronizacion_repositorios";
    private const int Lote = 200;
    private readonly SemaphoreSlim _enCurso = new(1, 1);

    /// <summary>Hay una pasada corriendo (programada o manual).</summary>
    public bool EnCurso => _enCurso.CurrentCount == 0;

    /// <summary>Última pasada de este proceso (para la pantalla de estado).</summary>
    public PasadaSincronizacion? Ultima { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromMinutes(2), ct);
        while (!ct.IsCancellationRequested)
        {
            try { await SincronizarAsync(false, null, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo en la sincronización de los repositorios fuera de línea."); }
            await Task.Delay(TimeSpan.FromMinutes(10), ct);
        }
    }

    /// <summary>¿Está la hora local dentro de la ventana? Admite ventanas que cruzan la medianoche (por ejemplo, de 22 a 4).</summary>
    public static bool EnVentana(int hora, int inicio, int fin)
        => inicio == fin || (inicio < fin ? hora >= inicio && hora < fin : hora >= inicio || hora < fin);

    /// <summary>
    /// Corre una pasada. Programada: solo si está activa y es la ventana nocturna (y se detiene al salir de ella).
    /// Manual: siempre, hasta terminar. Devuelve null si no correspondía o si ya había otra pasada en curso.
    /// </summary>
    public async Task<PasadaSincronizacion?> SincronizarAsync(bool manual, Guid? usuario, CancellationToken ct)
    {
        if (!await _enCurso.WaitAsync(0, ct)) return null;
        try { return await PasadaAsync(manual, usuario, ct); }
        finally { _enCurso.Release(); }
    }

    private async Task<PasadaSincronizacion?> PasadaAsync(bool manual, Guid? usuario, CancellationToken ct)
    {
        await using var alcance = fabrica.CreateAsyncScope();
        var sp = alcance.ServiceProvider;
        var db = sp.GetRequiredService<SgdiDbContext>();
        var parametros = sp.GetRequiredService<IServicioParametros>();
        var almacenamiento = sp.GetRequiredService<ServicioAlmacenamiento>();
        var respaldos = await almacenamiento.RespaldosAsync(ct);
        if (respaldos.Count == 0) return null;

        TimeZoneInfo zona;
        try { zona = TimeZoneInfo.FindSystemTimeZoneById(await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC"); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { zona = TimeZoneInfo.Utc; }
        var inicio = await parametros.EnteroAsync(ClavesParametro.SincronizacionHoraInicio, 1, ct);
        var fin = await parametros.EnteroAsync(ClavesParametro.SincronizacionHoraFin, 5, ct);
        bool Dentro() => EnVentana(TimeZoneInfo.ConvertTime(reloj.GetUtcNow(), zona).Hour, inicio, fin);
        if (!manual && (!await parametros.BooleanoAsync(ClavesParametro.SincronizacionActiva, true, ct) || !Dentro())) return null;

        var empezo = reloj.GetUtcNow();
        var resultados = new List<SincronizacionRepositorio>();
        var completa = true;
        foreach (var (rol, destino) in respaldos)
        {
            if (!destino.Configurado)
            {
                resultados.Add(new(rol, destino.Codigo, destino.Nombre, 0, 0, 0, await PendientesAsync(db, destino.Codigo, ct), "El repositorio no está configurado en Integraciones."));
                completa = false;
                continue;
            }
            int copiadas = 0, fallidas = 0; long bytes = 0; string? detalle = null;
            var fallidasIds = new HashSet<Guid>();
            while (manual || Dentro())
            {
                ct.ThrowIfCancellationRequested();
                var lote = await SinCopia(db, destino.Codigo).Where(v => !fallidasIds.Contains(v.Id))
                    .OrderBy(v => v.CreadoEn).Take(Lote).Select(v => new { v.Id, v.Proveedor, v.Ubicacion }).ToListAsync(ct);
                if (lote.Count == 0) break;
                foreach (var v in lote)
                {
                    if (!manual && !Dentro()) break;
                    try
                    {
                        var largo = await CopiarAsync(almacenamiento.Proveedor(v.Proveedor), destino, v.Ubicacion, ct);
                        db.Replicas.Add(new ReplicaVersion { VersionId = v.Id, Proveedor = destino.Codigo, CopiadaEn = reloj.GetUtcNow(), Tamano = largo });
                        await db.SaveChangesAsync(ct);
                        db.ChangeTracker.Clear();
                        copiadas++; bytes += largo;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        db.ChangeTracker.Clear();
                        fallidas++; fallidasIds.Add(v.Id);
                        detalle ??= ex.GetType().Name;
                        log.LogWarning(ex, "No se pudo copiar la versión {Version} al repositorio {Repositorio}.", v.Id, destino.Codigo);
                    }
                }
            }
            var pendientes = await PendientesAsync(db, destino.Codigo, ct);
            if (pendientes > 0) completa = false;
            resultados.Add(new(rol, destino.Codigo, destino.Nombre, copiadas, fallidas, bytes, pendientes, detalle));
        }

        var tarea = await db.Tareas.FirstOrDefaultAsync(t => t.Codigo == Codigo, ct);
        if (tarea is null) db.Tareas.Add(tarea = new TareaProgramada { Codigo = Codigo });
        tarea.UltimaEjecucion = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);

        var pasada = Ultima = new PasadaSincronizacion(empezo, reloj.GetUtcNow(), completa, resultados);
        var copiadasTotal = resultados.Sum(r => r.Copiadas);
        var fallidasTotal = resultados.Sum(r => r.Fallidas);
        // Una pasada programada sin nada que copiar no llena la bitácora cada diez minutos.
        if (manual || copiadasTotal > 0 || fallidasTotal > 0)
        {
            var bitacora = sp.GetRequiredService<IRegistroBitacora>();
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Auditoria, "almacenamiento.sincronizacion",
                fallidasTotal > 0 ? ResultadoEvento.Fallo : ResultadoEvento.Exito, fallidasTotal > 0 ? SeveridadEvento.Alta : SeveridadEvento.Info,
                $"Sincronización {(manual ? "manual" : "nocturna")} de repositorios: " +
                string.Join("; ", resultados.Select(r => $"{r.Rol} ({r.Nombre}): {r.Copiadas} copiada(s), {r.Fallidas} con error, {r.Pendientes} pendiente(s)")) + ".",
                "Almacenamiento", Codigo, resultados, usuario), ct);
        }
        if (fallidasTotal > 0 || resultados.Any(r => r.Detalle is not null && r.Copiadas == 0 && r.Pendientes > 0))
        {
            var avisos = sp.GetRequiredService<ServicioNotificaciones>();
            await avisos.APermisoAsync(Permisos.IntegracionesGestionar, new Aviso("almacenamiento.sincronizacion", "Copias fuera de línea con problemas",
                string.Join(" ", resultados.Where(r => r.Fallidas > 0 || r.Detalle is not null)
                    .Select(r => $"Repositorio {r.Rol} ({r.Nombre}): {(r.Fallidas > 0 ? $"{r.Fallidas} archivo(s) no se pudieron copiar" : r.Detalle)}.")),
                "/almacenamiento"), null, ct);
        }
        return pasada;
    }

    private static IQueryable<VersionDocumento> SinCopia(SgdiDbContext db, string proveedor)
        => db.Versiones.Where(v => v.DestruidaEn == null && v.Proveedor != proveedor && !db.Replicas.Any(r => r.VersionId == v.Id && r.Proveedor == proveedor));

    public static Task<int> PendientesAsync(SgdiDbContext db, string proveedor, CancellationToken ct) => SinCopia(db, proveedor).CountAsync(ct);

    /// <summary>Copia el objeto cifrado tal cual. Pasa por un temporal propio para conocer el largo exacto (lo exigen S3 y Azure).</summary>
    private static async Task<long> CopiarAsync(IProveedorAlmacenamiento origen, IProveedorAlmacenamiento destino, string ubicacion, CancellationToken ct)
    {
        var temporal = Path.Combine(Path.GetTempPath(), $"sgdi-replica-{Guid.NewGuid():N}.tmp");
        await using var buffer = new FileStream(temporal, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        await using (var entrada = await origen.AbrirAsync(ubicacion, ct))
            await entrada.CopyToAsync(buffer, ct);
        buffer.Position = 0;
        try { await destino.GuardarAsync(ubicacion, buffer, buffer.Length, ct); }
        catch (Exception ex) when (YaExiste(ex))
        {
            // Una pasada anterior lo subió pero no alcanzó a registrarlo: el objeto es el mismo (la ubicación es única).
        }
        return buffer.Length;
    }

    private static bool YaExiste(Exception ex) => ex switch
    {
        IOException io when io.HResult == unchecked((int)0x80070050) || io.Message.Contains("exist", StringComparison.OrdinalIgnoreCase) => true,
        Azure.RequestFailedException az => az.Status is 409 or 412,
        _ => false,
    };
}
