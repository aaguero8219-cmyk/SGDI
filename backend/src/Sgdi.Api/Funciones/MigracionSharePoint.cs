using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Antivirus;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Integraciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

// ── Modelo del inventario leído de SharePoint ──
public sealed record VersionSp(string Id, DateTimeOffset Modificado, long Tamano);
public sealed record ArchivoSp(string Id, string Nombre, string Subcarpeta, long Tamano, DateTimeOffset Fecha, DateTimeOffset Modificado,
    string? Autor, string? CorreoAutor, IReadOnlyDictionary<string, string> Campos);
public sealed record CarpetaSp(string Id, string Nombre, string Ruta, DateTimeOffset Creada, List<ArchivoSp> Archivos);
public sealed record ColumnaSp(string Nombre, string Etiqueta);
public sealed record InventarioSp(Guid Id, string SitioId, string BibliotecaId, string Biblioteca, string Raiz, int Nivel, List<CarpetaSp> Expedientes,
    List<ColumnaSp> Columnas, bool CamposDisponibles, int Sueltos, Guid Usuario, DateTimeOffset Leido, string Origen = "sharepoint")
{
    /// <summary>Prefijo de las referencias de migración: el mismo elemento siempre da la misma referencia (idempotencia).</summary>
    public string Prefijo => Origen == "carpeta" ? "FS-" : "SP-";
    public string Etiqueta => Origen == "carpeta" ? "Carpeta de red" : "SharePoint";
}

// ── Lo que la persona decide en la pantalla ──
public sealed record DefectoSp(string? Serie, string? Nivel, Guid? Unidad, Guid? Responsable, string? Tipo, string? Estado);
public sealed record CarpetaMapeoSp(string Id, bool Incluir, string? Titulo, string? Serie, string? Estado, string? Nivel);
public sealed record MapeoSp(Guid Inventario, DefectoSp Defecto, List<CarpetaMapeoSp>? Carpetas, bool Versiones, string? ColumnaTipo, string? ColumnaFecha, string? ColumnaAsunto);

/// <summary>
/// Migración desde una biblioteca de SharePoint Online: cada carpeta del nivel elegido es un expediente y cada archivo
/// (con sus subcarpetas aplanadas) un documento. No reemplaza la migración por paquete: arma ese mismo paquete
/// (expedientes.csv, documentos.csv y los archivos) y lo procesa con <see cref="ServicioMigracion"/>, así que hereda la
/// simulación, la validación por fila, el foliado por fecha, el cifrado, el antivirus y la idempotencia (la referencia es
/// el id del elemento en SharePoint: volver a correrla omite lo ya migrado). En SharePoint solo se lee.
/// </summary>
public static partial class MigracionSharePoint
{
    private static readonly ConcurrentDictionary<Guid, Trabajo> Trabajos = new();
    private static readonly SemaphoreSlim UnaImportacion = new(1, 1);
    private const long TamanoLote = 1L * 1024 * 1024 * 1024; // cada lote se descarga a un ZIP temporal de hasta ~1 GB
    private static readonly TimeSpan Cr = TimeSpan.FromHours(-6);

    public sealed class Trabajo
    {
        public Guid Id { get; } = Guid.NewGuid();
        public required string Tipo { get; init; }
        public required Guid Usuario { get; init; }
        public DateTimeOffset Inicio { get; } = DateTimeOffset.UtcNow;
        public string Estado { get; set; } = "En curso";
        public string Progreso { get; set; } = "Iniciando…";
        public int Porcentaje { get; set; }
        public string? Error { get; set; }
        public InventarioSp? Inventario { get; set; }
        public List<InformeMigracion> Informes { get; } = [];
    }

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/migracion/sharepoint").WithTags("Migración").RequierePermiso(Permisos.MigracionEjecutar);
        g.MapGet("/estado", (IConfiguration config) => Results.Ok(new { configurado = Configurado(config), sitio = config[$"{CatalogoAjustes.GrupoMigracionSharePoint}:Sitio"] }));
        g.MapGet("/bibliotecas", Bibliotecas);
        g.MapGet("/carpetas", Carpetas);
        g.MapPost("/inventario", Inventario);

        // Carpeta de red o NAS montada en el servidor (Migracion:Carpeta:Ruta): solo se lee, sin salir de esa raíz.
        var c = app.MapGroup("/api/migracion/carpeta").WithTags("Migración").RequierePermiso(Permisos.MigracionEjecutar);
        c.MapGet("/estado", (IConfiguration config) => Results.Ok(new { configurado = BaseCarpeta(config) is not null, ruta = config[ClaveCarpeta] }));
        c.MapGet("/carpetas", CarpetasLocales);
        c.MapPost("/inventario", InventarioCarpeta);

        // Lo común a cualquier origen: seguimiento, inventarios guardados, simulación e importación.
        var x = app.MapGroup("/api/migracion/externa").WithTags("Migración").RequierePermiso(Permisos.MigracionEjecutar);
        x.MapGet("/trabajos/{id:guid}", (Guid id, HttpContext http) =>
            Trabajos.TryGetValue(id, out var t) && t.Usuario == http.User.IdObligatorio() ? Results.Ok(Resumen(t)) : Results.NotFound());
        x.MapGet("/inventarios", Recientes);
        x.MapGet("/inventarios/{id:guid}", Retomar);
        x.MapPost("/simular", Simular);
        x.MapPost("/importar", Importar);
        MapearContinua(x);
        MapearSugerencias(x);
    }

    private const string ClaveCarpeta = CatalogoAjustes.GrupoMigracionCarpeta + ":Ruta";

    /// <summary>Raíz configurada para migrar desde carpetas, o null si no hay o no existe.</summary>
    private static string? BaseCarpeta(IConfiguration c) =>
        c[ClaveCarpeta] is { Length: > 0 } r && Directory.Exists(r) ? Path.GetFullPath(r) : null;

    /// <summary>
    /// Ruta absoluta de <paramref name="relativa"/> dentro de <paramref name="raiz"/>, o null si intenta salir de ella
    /// («..», rutas absolutas) o pasa por un enlace simbólico.
    /// </summary>
    public static string? RutaSegura(string raiz, string? relativa)
    {
        var baseCompleta = Path.GetFullPath(raiz).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var rel = (relativa ?? "").Replace('\\', '/').Trim('/');
        if (rel.Split('/').Any(p => p is ".." or ".") || Path.IsPathRooted(rel)) return null;
        var completa = Path.GetFullPath(Path.Combine(baseCompleta, rel));
        if (completa != baseCompleta && !completa.StartsWith(baseCompleta + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return null;
        for (var d = new DirectoryInfo(completa); d is not null && d.FullName.Length > baseCompleta.Length; d = d.Parent)
            if (d.Exists && d.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
        return completa;
    }

    private static readonly string[] CamposConfig = ["InquilinoId", "ClienteId", "ClienteSecreto", "Sitio"];
    private static readonly string[] FechasArchivo = ["createdDateTime", "lastModifiedDateTime"];
    private static bool Configurado(IConfiguration c) =>
        CamposConfig.All(k => !string.IsNullOrWhiteSpace(c[$"{CatalogoAjustes.GrupoMigracionSharePoint}:{k}"]));

    // ───────────────────────── Endpoints ─────────────────────────

    private static async Task<IResult> Bibliotecas(IConfiguration config, IHttpClientFactory http, CancellationToken ct)
    {
        if (!Configurado(config)) return Respuestas.Error("Configure primero la integración «Migración desde SharePoint» (Administración › Integraciones).", 409);
        try
        {
            var g = new Graph(config, http);
            var sitio = await g.SitioAsync(ct);
            var lista = new List<object>();
            await foreach (var d in g.PaginasAsync($"sites/{sitio}/drives?$select=id,name,webUrl,driveType", ct))
                if (d.Str("driveType") == "documentLibrary") lista.Add(new { id = d.Str("id"), nombre = d.Str("name"), web = d.Str("webUrl") });
            return Results.Ok(lista);
        }
        catch (SharePointException e) { return Respuestas.Error(e.Message, 502); }
    }

    private static async Task<IResult> Carpetas(string biblioteca, string? ruta, IConfiguration config, IHttpClientFactory http, CancellationToken ct)
    {
        if (!Configurado(config)) return Respuestas.Error("Configure primero la integración «Migración desde SharePoint».", 409);
        try
        {
            var g = new Graph(config, http);
            var lista = new List<CarpetaHija>();
            await foreach (var i in g.PaginasAsync($"drives/{Esc(biblioteca)}/{Elemento(ruta)}/children?$select=id,name,folder&$top=999", ct))
                if (i.TryGetProperty("folder", out var f))
                    lista.Add(new CarpetaHija(i.Str("name")!, Unir(ruta, i.Str("name")!), f.TryGetProperty("childCount", out var n) ? n.GetInt32() : 0));
            return Results.Ok(lista.OrderBy(x => x.Nombre, StringComparer.CurrentCultureIgnoreCase));
        }
        catch (SharePointException e) { return Respuestas.Error(e.Message, 502); }
    }

    public sealed record CarpetaHija(string Nombre, string Ruta, int Elementos);
    public sealed record SolicitudInventario(string Biblioteca, string? Raiz, int Nivel);

    private static IResult Inventario(SolicitudInventario s, HttpContext http, IConfiguration config, IHttpClientFactory fabrica, IServiceScopeFactory alcances,
        IHostApplicationLifetime vida, ILoggerFactory logs)
    {
        if (!Configurado(config)) return Respuestas.Error("Configure primero la integración «Migración desde SharePoint».", 409);
        if (string.IsNullOrWhiteSpace(s.Biblioteca)) return Respuestas.Error("Elija la biblioteca.");
        if (s.Nivel is < 1 or > 5) return Respuestas.Error("El nivel de las carpetas de expediente va de 1 a 5.");
        Limpiar();
        var t = new Trabajo { Tipo = "inventario", Usuario = http.User.IdObligatorio() };
        Trabajos[t.Id] = t;
        var log = logs.CreateLogger("MigracionSharePoint");
        _ = Task.Run(async () =>
        {
            try
            {
                var inv = await LeerInventarioAsync(new Graph(config, fabrica), s, t, vida.ApplicationStopping);
                await GuardarInventarioAsync(alcances, inv, $"SharePoint: {inv.Biblioteca}{(inv.Raiz.Length > 0 ? "/" + inv.Raiz : "")} (nivel {inv.Nivel})", vida.ApplicationStopping);
                t.Inventario = inv; t.Estado = "Terminado"; t.Porcentaje = 100;
            }
            catch (Exception e) when (e is SharePointException or HttpRequestException or AuthenticationFailedException or TaskCanceledException)
            {
                t.Estado = "Error"; t.Error = e.Message;
                log.LogWarning(e, "No se pudo leer el inventario de SharePoint.");
            }
        });
        return Results.Accepted($"/api/migracion/externa/trabajos/{t.Id}", new { trabajo = t.Id });
    }

    private static IResult CarpetasLocales(string? ruta, IConfiguration config)
    {
        if (BaseCarpeta(config) is not { } raiz) return Respuestas.Error("Configure primero la integración «Migración desde carpeta de red» (Administración › Integraciones).", 409);
        if (RutaSegura(raiz, ruta) is not { } dir || !Directory.Exists(dir)) return Respuestas.Error("La carpeta no existe dentro de la raíz configurada.", 404);
        var lista = new DirectoryInfo(dir).EnumerateDirectories()
            .Where(d => !d.Attributes.HasFlag(FileAttributes.Hidden) && !d.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .Select(d => new CarpetaHija(d.Name, Unir(ruta?.Trim('/'), d.Name), Contar(d)))
            .OrderBy(d => d.Nombre, StringComparer.CurrentCultureIgnoreCase).Take(2000).ToList();
        return Results.Ok(lista);

        static int Contar(DirectoryInfo d) { try { return d.EnumerateFileSystemInfos().Take(10000).Count(); } catch (UnauthorizedAccessException) { return 0; } }
    }

    public sealed record SolicitudCarpeta(string? Raiz, int Nivel);

    private static IResult InventarioCarpeta(SolicitudCarpeta s, HttpContext http, IConfiguration config, IServiceScopeFactory alcances, IHostApplicationLifetime vida, ILoggerFactory logs)
    {
        if (BaseCarpeta(config) is not { } raiz) return Respuestas.Error("Configure primero la integración «Migración desde carpeta de red».", 409);
        if (s.Nivel is < 1 or > 5) return Respuestas.Error("El nivel de las carpetas de expediente va de 1 a 5.");
        if (RutaSegura(raiz, s.Raiz) is null) return Respuestas.Error("La carpeta no está dentro de la raíz configurada.");
        Limpiar();
        var t = new Trabajo { Tipo = "inventario", Usuario = http.User.IdObligatorio() };
        Trabajos[t.Id] = t;
        var log = logs.CreateLogger("MigracionSharePoint");
        _ = Task.Run(async () =>
        {
            try
            {
                var inv = LeerCarpeta(raiz, s.Raiz, s.Nivel, t.Id, t.Usuario, p => t.Progreso = p, vida.ApplicationStopping);
                await GuardarInventarioAsync(alcances, inv, $"Carpeta: {(inv.Raiz.Length > 0 ? inv.Raiz : "(raíz)")} (nivel {inv.Nivel})", vida.ApplicationStopping);
                t.Inventario = inv; t.Estado = "Terminado"; t.Porcentaje = 100;
                t.Progreso = $"Listo: {inv.Expedientes.Count} carpetas de expediente y {inv.Expedientes.Sum(e => e.Archivos.Count)} archivos.";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                t.Estado = "Error"; t.Error = e is UnauthorizedAccessException ? "El servidor no tiene permiso para leer alguna carpeta: " + e.Message : e.Message;
                log.LogWarning(e, "No se pudo leer el inventario de la carpeta.");
            }
        });
        return Results.Accepted($"/api/migracion/externa/trabajos/{t.Id}", new { trabajo = t.Id });
    }

    /// <summary>Recorre la carpeta: cada subcarpeta del nivel indicado es un expediente y sus archivos (con subcarpetas) sus documentos.</summary>
    public static InventarioSp LeerCarpeta(string raiz, string? relativa, int nivel, Guid id, Guid usuario, Action<string>? progreso = null, CancellationToken ct = default)
    {
        var rel = (relativa ?? "").Replace('\\', '/').Trim('/');
        var inicio = RutaSegura(raiz, rel) ?? throw new IOException("La carpeta no está dentro de la raíz configurada.");
        var expedientes = new List<CarpetaSp>();
        var sueltos = 0;
        var opciones = new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };

        void Archivos(CarpetaSp exp, DirectoryInfo d, string sub)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var f in d.EnumerateFiles("*", opciones).Where(f => !Ignorado(f.Name)).OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                var relArchivo = Unir(Unir(exp.Ruta, sub), f.Name);
                var creado = new DateTimeOffset(f.CreationTimeUtc, TimeSpan.Zero);
                var modificado = new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero);
                exp.Archivos.Add(new ArchivoSp(IdDe(relArchivo), f.Name, sub, f.Length, creado < modificado ? creado : modificado, modificado, null, null, new Dictionary<string, string>()));
            }
            foreach (var h in d.EnumerateDirectories("*", opciones).OrderBy(h => h.Name, StringComparer.Ordinal)) Archivos(exp, h, Unir(sub, h.Name));
            progreso?.Invoke($"{expedientes.Count} carpetas de expediente y {expedientes.Sum(e => e.Archivos.Count)} archivos leídos…");
        }

        void Nivel(DirectoryInfo d, string ruta, int n)
        {
            sueltos += d.EnumerateFiles("*", opciones).Count(f => !Ignorado(f.Name));
            foreach (var h in d.EnumerateDirectories("*", opciones).OrderBy(h => h.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var r = Unir(ruta, h.Name);
                if (n == nivel)
                {
                    var exp = new CarpetaSp(IdDe(r), h.Name, r, new DateTimeOffset(h.CreationTimeUtc, TimeSpan.Zero), []);
                    expedientes.Add(exp);
                    Archivos(exp, h, "");
                }
                else Nivel(h, r, n + 1);
            }
        }

        Nivel(new DirectoryInfo(inicio), rel, 1);
        return new InventarioSp(id, "", "", Path.GetFileName(raiz.TrimEnd('/', '\\')) is { Length: > 0 } nb ? nb : "Carpeta", rel, nivel, expedientes, [], false, sueltos, usuario,
            DateTimeOffset.UtcNow, "carpeta");
    }

    /// <summary>Archivos de sistema o temporales que no son documentos.</summary>
    private static bool Ignorado(string nombre) =>
        nombre.StartsWith("~$", StringComparison.Ordinal) || nombre.StartsWith("._", StringComparison.Ordinal) ||
        nombre.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase) || nombre.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) ||
        nombre.Equals(".DS_Store", StringComparison.Ordinal) || nombre.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || nombre.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);

    /// <summary>Id estable de un elemento de carpeta: huella de su ruta relativa (la misma ruta da siempre la misma referencia).</summary>
    public static string IdDe(string rutaRelativa) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rutaRelativa.Replace('\\', '/').Trim('/'))))[..32];

    // ── Inventarios guardados ──

    private static readonly JsonSerializerOptions JsonInv = new(JsonSerializerDefaults.Web);

    private static async Task GuardarInventarioAsync(IServiceScopeFactory alcances, InventarioSp inv, string descripcion, CancellationToken ct)
    {
        await using var a = alcances.CreateAsyncScope();
        var db = a.ServiceProvider.GetRequiredService<SgdiDbContext>();
        db.InventariosMigracion.Add(new Dominio.Documentos.InventarioMigracion
        {
            Id = inv.Id, Origen = inv.Origen, Descripcion = descripcion.Length > 400 ? descripcion[..400] : descripcion, Carpetas = inv.Expedientes.Count,
            Archivos = inv.Expedientes.Sum(e => e.Archivos.Count), Tamano = inv.Expedientes.Sum(e => e.Archivos.Sum(x => x.Tamano)),
            Datos = JsonSerializer.Serialize(inv, JsonInv), CreadoPor = inv.Usuario,
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>El inventario de la persona: primero en memoria, si no, el guardado en la base (sobrevive a reinicios).</summary>
    private static async Task<InventarioSp?> BuscarAsync(Guid id, Guid usuario, SgdiDbContext db, CancellationToken ct)
    {
        if (Trabajos.TryGetValue(id, out var t) && t.Usuario == usuario && t.Inventario is { } enMemoria) return enMemoria;
        var datos = await db.InventariosMigracion.AsNoTracking().Where(x => x.Id == id && x.CreadoPor == usuario).Select(x => x.Datos).FirstOrDefaultAsync(ct);
        return datos is null ? null : JsonSerializer.Deserialize<InventarioSp>(datos, JsonInv);
    }

    private static async Task GuardarMapeoAsync(SgdiDbContext db, MapeoSp m, CancellationToken ct)
    {
        var fila = await db.InventariosMigracion.FirstOrDefaultAsync(x => x.Id == m.Inventario, ct);
        if (fila is null) return;
        fila.Mapeo = JsonSerializer.Serialize(m, JsonInv);
        await db.SaveChangesAsync(ct);
    }

    private static async Task<IResult> Recientes(HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var u = http.User.IdObligatorio();
        return Results.Ok(await db.InventariosMigracion.AsNoTracking().Where(x => x.CreadoPor == u).OrderByDescending(x => x.CreadoEn).Take(20)
            .Select(x => new { x.Id, x.Origen, x.Descripcion, x.Carpetas, x.Archivos, x.Tamano, x.CreadoEn, conAjuste = x.Mapeo != null }).ToListAsync(ct));
    }

    private static async Task<IResult> Retomar(Guid id, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var u = http.User.IdObligatorio();
        var fila = await db.InventariosMigracion.AsNoTracking().Where(x => x.Id == id && x.CreadoPor == u).Select(x => new { x.Datos, x.Mapeo }).FirstOrDefaultAsync(ct);
        if (fila is null) return Results.NotFound();
        var inv = JsonSerializer.Deserialize<InventarioSp>(fila.Datos, JsonInv)!;
        // Se vuelve a poner en memoria como un trabajo terminado: la pantalla lo trata igual que uno recién leído.
        var t = new Trabajo { Tipo = "inventario", Usuario = u, Estado = "Terminado", Porcentaje = 100, Progreso = "Inventario guardado.", Inventario = inv };
        Trabajos[inv.Id] = t;
        return Results.Ok(new { trabajo = Resumen(t), mapeo = fila.Mapeo is null ? null : JsonSerializer.Deserialize<MapeoSp>(fila.Mapeo, JsonInv) });
    }

    private static async Task<IResult> Simular(MapeoSp m, HttpContext http, SgdiDbContext db, ServicioMigracion migracion, IServicioParametros parametros, CancellationToken ct)
    {
        if (await BuscarAsync(m.Inventario, http.User.IdObligatorio(), db, ct) is not { } inv) return Respuestas.Error("No se encontró el inventario. Vuelva a leer el origen.", 410);
        await GuardarMapeoAsync(db, m, ct);
        var plan = await PlanificarAsync(db, inv, m, ct);
        if (plan.Error is not null) return Respuestas.Error(plan.Error);
        var maximoMb = await parametros.EnteroAsync(ClavesParametro.TamanoMaximoMb, 50, ct);
        var previos = Grandes(plan, maximoMb);
        var temporal = Path.Combine(Path.GetTempPath(), $"sgdi-sp-{Guid.NewGuid():N}.zip");
        try
        {
            // La simulación no descarga nada: los archivos van como entradas vacías y se valida todo lo demás.
            await using (var f = File.Create(temporal))
            using (var zip = new ZipArchive(f, ZipArchiveMode.Create))
            {
                var csv = Csvs(plan, plan.Carpetas.SelectMany(c => c.Archivos).ToDictionary(a => a.Id, a => (IReadOnlyList<string>)[Entrada(a, 1)]));
                Escribir(zip, "expedientes.csv", csv.Expedientes);
                Escribir(zip, "documentos.csv", csv.Documentos);
                foreach (var a in plan.Carpetas.SelectMany(c => c.Archivos)) zip.CreateEntry(Entrada(a, 1), CompressionLevel.NoCompression);
            }
            using var lectura = ZipFile.OpenRead(temporal);
            var r = await migracion.ProcesarAsync(lectura, $"{inv.Etiqueta}: {inv.Biblioteca}", Huella(temporal), http.User.IdObligatorio(), true, ct);
            if (previos.Count == 0) return Results.Ok(r);
            var errores = previos.Concat(r.Errores).Take(500).ToList();
            return Results.Ok(r with { Estado = "Con errores", Errores = errores, TotalErrores = r.TotalErrores + previos.Count });
        }
        finally { Borrar(temporal); }
    }

    private static async Task<IResult> Importar(MapeoSp m, HttpContext http, SgdiDbContext db, IServicioParametros parametros, IConfiguration config,
        IHttpClientFactory fabrica, IServiceScopeFactory alcances, IHostApplicationLifetime vida, ILoggerFactory logs, CancellationToken ct)
    {
        if (await BuscarAsync(m.Inventario, http.User.IdObligatorio(), db, ct) is not { } inv) return Respuestas.Error("No se encontró el inventario. Vuelva a leer el origen.", 410);
        await GuardarMapeoAsync(db, m, ct);
        var plan = await PlanificarAsync(db, inv, m, ct);
        if (plan.Error is not null) return Respuestas.Error(plan.Error);
        var maximoMb = await parametros.EnteroAsync(ClavesParametro.TamanoMaximoMb, 50, ct);
        if (Grandes(plan, maximoMb) is { Count: > 0 } g) return Respuestas.Error($"{g.Count} archivo(s) superan {maximoMb} MB. Simule para ver cuáles.");
        if (inv.Origen == "carpeta" && BaseCarpeta(config) is null) return Respuestas.Error("La carpeta de origen ya no está disponible en el servidor.", 409);
        if (!UnaImportacion.Wait(0)) return Respuestas.Error("Ya hay una migración externa en curso. Espere a que termine.", 409);
        var t = new Trabajo { Tipo = "importacion", Usuario = http.User.IdObligatorio() };
        Trabajos[t.Id] = t;
        var log = logs.CreateLogger("MigracionSharePoint");
        _ = Task.Run(async () =>
        {
            try
            {
                await ImportarAsync(inv.Origen == "carpeta" ? null : new Graph(config, fabrica), BaseCarpeta(config), alcances, plan, inv, m.Versiones, t, vida.ApplicationStopping);
                t.Estado = t.Informes.Any(i => i.TotalErrores > 0) ? "Terminado con errores" : "Terminado";
                t.Porcentaje = 100;
            }
            catch (Exception e)
            {
                t.Estado = "Error"; t.Error = e is SharePointException or HttpRequestException ? e.Message : "La importación se detuvo: " + e.Message;
                log.LogError(e, "Migración externa detenida.");
            }
            finally { UnaImportacion.Release(); }
        });
        return Results.Accepted($"/api/migracion/externa/trabajos/{t.Id}", new { trabajo = t.Id });
    }

    // ───────────────────────── Inventario ─────────────────────────

    private static async Task<InventarioSp> LeerInventarioAsync(Graph g, SolicitudInventario s, Trabajo t, CancellationToken ct)
    {
        var sitio = await g.SitioAsync(ct);
        var drive = await g.JsonAsync($"drives/{Esc(s.Biblioteca)}?$select=id,name", ct);
        var raiz = (s.Raiz ?? "").Trim('/');
        var columnas = new List<ColumnaSp>();
        try
        {
            await foreach (var c in g.PaginasAsync($"drives/{Esc(s.Biblioteca)}/list/columns?$select=name,displayName,hidden,readOnly,columnGroup", ct))
                if (!c.Bool("hidden") && !c.Bool("readOnly") && c.Str("columnGroup") != "_Hidden" && c.Str("name") is { } n && !Sistema.Contains(n))
                    columnas.Add(new ColumnaSp(n, c.Str("displayName") ?? n));
        }
        catch (SharePointException) { /* sin columnas propias visibles */ }

        var expedientes = new List<CarpetaSp>();
        var sueltos = 0;
        var campos = columnas.Count > 0;
        var leidas = 0;

        async Task<List<JsonElement>> HijosAsync(string id)
        {
            const string sel = "$select=id,name,size,folder,file,createdDateTime,lastModifiedDateTime,fileSystemInfo,createdBy&$top=200";
            var lista = new List<JsonElement>();
            if (campos)
            {
                try
                {
                    await foreach (var i in g.PaginasAsync($"drives/{Esc(s.Biblioteca)}/items/{Esc(id)}/children?{sel}&$expand=listItem($expand=fields)", ct)) lista.Add(i);
                    return lista;
                }
                catch (SharePointException e) when (e.Estado == HttpStatusCode.BadRequest) { campos = false; lista.Clear(); }
            }
            await foreach (var i in g.PaginasAsync($"drives/{Esc(s.Biblioteca)}/items/{Esc(id)}/children?{sel}", ct)) lista.Add(i);
            return lista;
        }

        async Task ArchivosAsync(CarpetaSp exp, string id, string sub)
        {
            foreach (var i in await HijosAsync(id))
            {
                if (i.TryGetProperty("folder", out _)) await ArchivosAsync(exp, i.Str("id")!, Unir(sub, i.Str("name")!));
                else if (i.TryGetProperty("file", out _)) exp.Archivos.Add(Archivo(i, sub));
            }
            t.Progreso = $"{expedientes.Count} carpetas de expediente y {expedientes.Sum(e => e.Archivos.Count)} archivos leídos…";
        }

        async Task NivelAsync(string id, string ruta, int nivel)
        {
            foreach (var i in await HijosAsync(id))
            {
                var nombre = i.Str("name")!;
                if (!i.TryGetProperty("folder", out _)) { if (i.TryGetProperty("file", out _)) sueltos++; continue; }
                if (nivel == s.Nivel)
                {
                    var exp = new CarpetaSp(i.Str("id")!, nombre, Unir(ruta, nombre), Fecha(i, "createdDateTime"), []);
                    expedientes.Add(exp);
                    await ArchivosAsync(exp, exp.Id, "");
                    leidas++;
                }
                else await NivelAsync(i.Str("id")!, Unir(ruta, nombre), nivel + 1);
            }
        }

        var inicio = await g.JsonAsync($"drives/{Esc(s.Biblioteca)}/{Elemento(raiz)}?$select=id,folder", ct);
        if (!inicio.TryGetProperty("folder", out _)) throw new SharePointException("La ruta elegida no es una carpeta.", HttpStatusCode.BadRequest);
        await NivelAsync(inicio.Str("id")!, raiz, 1);
        t.Progreso = $"Listo: {expedientes.Count} carpetas de expediente y {expedientes.Sum(e => e.Archivos.Count)} archivos.";
        return new InventarioSp(t.Id, sitio, drive.Str("id")!, drive.Str("name") ?? "Biblioteca", raiz, s.Nivel, expedientes, campos ? columnas : [], campos, sueltos, t.Usuario, DateTimeOffset.UtcNow);
    }

    /// <summary>Columnas internas de SharePoint que no tiene sentido ofrecer.</summary>
    private static readonly HashSet<string> Sistema = new(StringComparer.OrdinalIgnoreCase)
    {
        "ContentType", "Attachments", "Edit", "LinkFilename", "LinkFilenameNoMenu", "DocIcon", "ItemChildCount", "FolderChildCount", "AppAuthor", "AppEditor",
        "ComplianceAssetId", "_ComplianceFlags", "_ComplianceTag", "_ComplianceTagWrittenTime", "_ComplianceTagUserId", "_IsRecord", "_DisplayName",
        "MediaServiceImageTags", "_ExtendedDescription", "FileLeafRef", "Modified", "Created", "Author", "Editor", "_CheckinComment", "FileSizeDisplay",
    };

    private static ArchivoSp Archivo(JsonElement i, string sub)
    {
        // La fecha del documento: la más antigua entre la del archivo original (fileSystemInfo, que conserva la del equipo
        // de origen al subirlo) y la de creación en SharePoint.
        var fechas = new List<DateTimeOffset> { Fecha(i, "createdDateTime") };
        if (i.TryGetProperty("fileSystemInfo", out var fs))
            foreach (var k in FechasArchivo)
                if (fs.TryGetProperty(k, out var v) && v.TryGetDateTimeOffset(out var d) && d.Year > 1980) fechas.Add(d);
        string? autor = null, correo = null;
        if (i.TryGetProperty("createdBy", out var cb) && cb.TryGetProperty("user", out var u)) { autor = u.Str("displayName"); correo = u.Str("email"); }
        var campos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (i.TryGetProperty("listItem", out var li) && li.TryGetProperty("fields", out var f) && f.ValueKind == JsonValueKind.Object)
            foreach (var p in f.EnumerateObject())
                if (Texto(p.Value) is { Length: > 0 } x) campos[p.Name] = x;
        return new ArchivoSp(i.Str("id")!, i.Str("name")!, sub, i.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0, fechas.Min(), Fecha(i, "lastModifiedDateTime"), autor, correo, campos);
    }

    private static string? Texto(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => v.GetString(),
        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => v.ToString(),
        JsonValueKind.Array => string.Join("; ", v.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.Object ? e.Str("LookupValue") ?? e.Str("Label") : Texto(e)).Where(s => !string.IsNullOrEmpty(s))),
        JsonValueKind.Object => v.Str("LookupValue") ?? v.Str("Label") ?? v.Str("Url"),
        _ => null,
    };

    private static DateTimeOffset Fecha(JsonElement i, string k) => i.TryGetProperty(k, out var v) && v.TryGetDateTimeOffset(out var d) ? d : DateTimeOffset.UtcNow;

    // ───────────────────────── Plan y paquete ─────────────────────────

    /// <summary>Lo que se va a migrar, ya resuelto contra los catálogos: carpeta → expediente con sus valores finales.</summary>
    public sealed record CarpetaPlan(string Ref, string Titulo, string Descripcion, string? Serie, string Nivel, bool Cerrado, List<ArchivoSp> Archivos, string Ruta = "");
    public sealed record Plan(List<CarpetaPlan> Carpetas, string? Unidad, string? Responsable, string TipoDefecto, string? ColumnaTipo, string? ColumnaFecha,
        string? ColumnaAsunto, IReadOnlyDictionary<string, string> Tipos, IReadOnlyDictionary<string, string> Usuarios, string? Error = null,
        string Prefijo = "SP-", string Etiqueta = "SharePoint");

    private static async Task<Plan> PlanificarAsync(SgdiDbContext db, InventarioSp inv, MapeoSp m, CancellationToken ct)
    {
        var d = m.Defecto;
        string? unidad = d.Unidad is { } uid ? await db.Unidades.Where(u => u.Id == uid).Select(u => u.Codigo).FirstOrDefaultAsync(ct) : null;
        string? responsable = d.Responsable is { } rid ? await db.Usuarios.Where(u => u.Id == rid).Select(u => u.NombreUsuario).FirstOrDefaultAsync(ct) : null;
        var tipos = await db.Catalogos.AsNoTracking().Where(c => c.Activo && c.Catalogo == "tipo_documental").Select(c => new { c.Codigo, c.Nombre }).ToListAsync(ct);
        var porTexto = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in tipos) { porTexto.TryAdd(x.Codigo, x.Codigo); porTexto.TryAdd(x.Nombre, x.Codigo); }
        var correos = inv.Expedientes.SelectMany(e => e.Archivos).Select(a => a.CorreoAutor).Where(c => !string.IsNullOrEmpty(c)).Select(c => c!.ToLowerInvariant()).Distinct().ToList();
        var usuarios = (await db.Usuarios.AsNoTracking().Where(u => u.Activo && correos.Contains(u.Correo.ToLower())).Select(u => new { u.Correo, u.NombreUsuario }).ToListAsync(ct))
            .GroupBy(u => u.Correo, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().NombreUsuario, StringComparer.OrdinalIgnoreCase);
        var plan = Planificar(inv, m, unidad, responsable, porTexto, usuarios);
        if (string.IsNullOrWhiteSpace(d.Tipo)) return plan with { Error = "Elija el tipo documental por defecto." };
        if (plan.Carpetas.Count == 0) return plan with { Error = "No hay carpetas incluidas." };
        return plan;
    }

    /// <summary>Resuelve el plan sin tocar la base (se prueba por separado).</summary>
    public static Plan Planificar(InventarioSp inv, MapeoSp m, string? unidad, string? responsable, IReadOnlyDictionary<string, string> tipos, IReadOnlyDictionary<string, string> usuarios)
    {
        var d = m.Defecto;
        var porId = (m.Carpetas ?? []).ToDictionary(c => c.Id);
        var carpetas = new List<CarpetaPlan>();
        foreach (var c in inv.Expedientes)
        {
            var x = porId.GetValueOrDefault(c.Id);
            if (x is { Incluir: false }) continue;
            var estado = (x?.Estado is { Length: > 0 } e ? e : d.Estado ?? "cerrado").ToLowerInvariant();
            var titulo = (x?.Titulo is { Length: > 0 } t ? t : c.Nombre).Trim();
            carpetas.Add(new CarpetaPlan($"{inv.Prefijo}{c.Id}", titulo.Length > 300 ? titulo[..300] : titulo, $"Migrado de {inv.Etiqueta}: {inv.Biblioteca}/{c.Ruta}",
                x?.Serie is { Length: > 0 } s ? s : d.Serie, (x?.Nivel is { Length: > 0 } n ? n : d.Nivel ?? "INT").ToUpperInvariant(), estado == "cerrado", c.Archivos, c.Ruta));
        }
        return new Plan(carpetas, unidad, responsable, d.Tipo ?? "", m.ColumnaTipo, m.ColumnaFecha, m.ColumnaAsunto, tipos, usuarios, null, inv.Prefijo, inv.Etiqueta);
    }

    private static List<ErrorMigracion> Grandes(Plan p, int maximoMb) => p.Carpetas.SelectMany(c => c.Archivos)
        .Where(a => a.Tamano > maximoMb * 1024L * 1024L)
        .Select(a => new ErrorMigracion(p.Etiqueta, 0, $"{p.Prefijo}{a.Id}", $"«{a.Nombre}» pesa {a.Tamano / 1048576.0:0.#} MB y el máximo es {maximoMb} MB (parámetro de tamaño máximo).")).ToList();

    /// <summary>Ruta del archivo dentro del ZIP: conserva el nombre original, que es el que queda en la versión.</summary>
    public static string Entrada(ArchivoSp a, int version) => $"archivos/{a.Id}/{version}/{Limpio(a.Nombre)}";

    private static string Limpio(string n)
    {
        var s = new string(n.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) || ch is '|' or '/' or '\\' ? '_' : ch).ToArray()).Trim();
        return s.Length == 0 ? "archivo" : s;
    }

    /// <summary>
    /// Arma expedientes.csv y documentos.csv del plan. <paramref name="archivos"/> da, por id de archivo, sus entradas en el
    /// ZIP de la más antigua a la vigente; un archivo que no esté (rechazado por el antivirus, por ejemplo) no se incluye.
    /// </summary>
    public static (string Expedientes, string Documentos) Csvs(Plan p, IReadOnlyDictionary<string, IReadOnlyList<string>> archivos)
    {
        var ex = new StringBuilder("referencia;titulo;descripcion;serie;nivel;unidad;responsable;estado;fecha_apertura;fecha_cierre;area;proceso\n");
        var dc = new StringBuilder("referencia;expediente;titulo;asunto;tipo;nivel;soporte;fecha;remitente;destinatario;palabras_clave;unidad;serie;archivos;sha256;creado_por;area;proceso\n");
        foreach (var c in p.Carpetas)
        {
            var incluidos = c.Archivos.Where(a => archivos.ContainsKey(a.Id)).ToList();
            var fechas = incluidos.Select(a => FechaDoc(p, a)).ToList();
            var apertura = fechas.Count > 0 ? fechas.Min() : (DateOnly?)null;
            var cierre = incluidos.Count > 0 ? incluidos.Max(a => DateOnly.FromDateTime(a.Modificado.ToOffset(Cr).DateTime)) : apertura;
            if (cierre < apertura) cierre = apertura;
            Fila(ex, c.Ref, c.Titulo, c.Descripcion, c.Serie, c.Nivel, p.Unidad, p.Responsable, c.Cerrado ? "cerrado" : "abierto",
                Iso(apertura), c.Cerrado ? Iso(cierre ?? DateOnly.FromDateTime(DateTime.Today)) : "", "", "");
            foreach (var a in incluidos)
            {
                var titulo = Path.GetFileNameWithoutExtension(a.Nombre).Trim();
                if (titulo.Length == 0) titulo = a.Nombre;
                var asunto = Campo(a, p.ColumnaAsunto) ?? (a.Subcarpeta.Length > 0 ? $"Carpeta: {a.Subcarpeta}" : null);
                var tipo = Campo(a, p.ColumnaTipo) is { } vt && p.Tipos.TryGetValue(vt.Trim(), out var ct) ? ct : p.TipoDefecto;
                Fila(dc, $"{p.Prefijo}{a.Id}", c.Ref, titulo.Length > 300 ? titulo[..300] : titulo, asunto, tipo, c.Nivel, "ELE", Iso(FechaDoc(p, a)),
                    "", "", "", p.Unidad, c.Serie, string.Join('|', archivos[a.Id]), "",
                    a.CorreoAutor is { } co && p.Usuarios.TryGetValue(co, out var un) ? un : "", "", "");
            }
        }
        return (ex.ToString(), dc.ToString());
    }

    private static DateOnly FechaDoc(Plan p, ArchivoSp a)
    {
        if (Campo(a, p.ColumnaFecha) is { } v)
        {
            // Solo fecha (texto «2024-03-15» o «15/03/2024»): se toma tal cual, sin pasar por zonas horarias.
            if (v.Length <= 10 && DateOnly.TryParseExact(v, ["yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var solo)) return solo;
            if (DateTimeOffset.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d)) return DateOnly.FromDateTime(d.ToOffset(Cr).DateTime);
            if (DateTime.TryParse(v, CultureInfo.GetCultureInfo("es-CR"), DateTimeStyles.None, out var l)) return DateOnly.FromDateTime(l);
        }
        return DateOnly.FromDateTime(a.Fecha.ToOffset(Cr).DateTime);
    }

    private static string? Campo(ArchivoSp a, string? columna) => columna is { Length: > 0 } && a.Campos.TryGetValue(columna, out var v) && v.Length > 0 ? v : null;
    private static string Iso(DateOnly? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";

    private static void Fila(StringBuilder sb, params string?[] campos)
    {
        sb.AppendJoin(';', campos.Select(c =>
        {
            var v = (c ?? "").Replace("\r", " ").Replace("\n", " ");
            return v.IndexOfAny([';', '"', ',']) >= 0 ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
        }));
        sb.Append('\n');
    }

    private static void Escribir(ZipArchive zip, string nombre, string texto)
    {
        using var w = new StreamWriter(zip.CreateEntry(nombre).Open(), new UTF8Encoding(true));
        w.Write(texto);
    }

    // ───────────────────────── Importación por lotes ─────────────────────────

    private static async Task ImportarAsync(Graph? g, string? baseCarpeta, IServiceScopeFactory alcances, Plan plan, InventarioSp inv, bool versiones, Trabajo t, CancellationToken ct)
    {
        var pre = plan.Prefijo;
        // Lo ya migrado se salta sin descargarlo: la referencia es el id del elemento en el origen. (Copias: el inventario no se toca.)
        await using (var a0 = alcances.CreateAsyncScope())
        {
            var db0 = a0.ServiceProvider.GetRequiredService<SgdiDbContext>();
            var refs = plan.Carpetas.SelectMany(c => c.Archivos).Select(a => $"{pre}{a.Id}").ToList();
            var ya = (await db0.Documentos.AsNoTracking().Where(d => d.ReferenciaMigracion != null && refs.Contains(d.ReferenciaMigracion)).Select(d => d.ReferenciaMigracion!).ToListAsync(ct)).ToHashSet();
            plan = plan with { Carpetas = plan.Carpetas.Select(c => c with { Archivos = c.Archivos.Where(a => !ya.Contains($"{pre}{a.Id}")).ToList() }).ToList() };
            if (ya.Count > 0) t.Progreso = $"{ya.Count} documento(s) ya migrados antes se omiten.";
        }
        // Lotes por expediente completo: cada lote es un paquete válido por sí mismo y, si uno falla, los demás siguen.
        var lotes = new List<List<CarpetaPlan>>();
        long acumulado = 0;
        foreach (var c in plan.Carpetas)
        {
            var peso = c.Archivos.Sum(a => a.Tamano);
            if (lotes.Count == 0 || (acumulado + peso > TamanoLote && lotes[^1].Count > 0)) { lotes.Add([]); acumulado = 0; }
            lotes[^1].Add(c);
            acumulado += peso;
        }
        var total = plan.Carpetas.Sum(c => c.Archivos.Count);
        var hechos = 0;

        for (var n = 0; n < lotes.Count; n++)
        {
            var temporal = Path.Combine(Path.GetTempPath(), $"sgdi-sp-{Guid.NewGuid():N}.zip");
            var errores = new List<ErrorMigracion>();
            try
            {
                await using var alcance = alcances.CreateAsyncScope();
                var sp = alcance.ServiceProvider;
                var antivirus = sp.GetService<IAnalizadorAntivirus>();
                var entradas = new Dictionary<string, IReadOnlyList<string>>();
                await using (var f = File.Create(temporal))
                using (var zip = new ZipArchive(f, ZipArchiveMode.Create))
                {
                    foreach (var c in lotes[n])
                    foreach (var a in c.Archivos)
                    {
                        t.Progreso = $"Lote {n + 1} de {lotes.Count}: descargando {hechos + 1} de {total} ({a.Nombre})";
                        t.Porcentaje = total == 0 ? 0 : (int)(hechos * 90L / total);
                        var origenes = new List<string?>();
                        if (versiones && g is not null)
                        {
                            var vs = new List<VersionSp>();
                            try
                            {
                                await foreach (var v in g.PaginasAsync($"drives/{Esc(inv.BibliotecaId)}/items/{Esc(a.Id)}/versions?$select=id,lastModifiedDateTime,size", ct))
                                    vs.Add(new VersionSp(v.Str("id")!, Fecha(v, "lastModifiedDateTime"), v.TryGetProperty("size", out var s) ? s.GetInt64() : 0));
                            }
                            catch (SharePointException) { /* la biblioteca no guarda versiones o no se permite leerlas: solo la vigente */ }
                            // Graph las entrega de la más reciente a la más antigua; la primera es la vigente.
                            origenes.AddRange(vs.Skip(1).OrderBy(v => v.Modificado).Select(v => (string?)v.Id));
                        }
                        origenes.Add(null);
                        var rutas = new List<string>();
                        var rechazado = false;
                        for (var i = 0; i < origenes.Count && !rechazado; i++)
                        {
                            var vid = origenes[i];
                            Func<CancellationToken, Task<Stream>> abrir = g is not null
                                ? async k => await (await g.DescargarAsync(vid is not null
                                    ? $"drives/{Esc(inv.BibliotecaId)}/items/{Esc(a.Id)}/versions/{Esc(vid)}/content"
                                    : $"drives/{Esc(inv.BibliotecaId)}/items/{Esc(a.Id)}/content", k)).Content.ReadAsStreamAsync(k)
                                : _ => Task.FromResult<Stream>(File.OpenRead(RutaSegura(baseCarpeta ?? throw new IOException("Sin carpeta de origen."), Unir(Unir(c.Ruta, a.Subcarpeta), a.Nombre))
                                    ?? throw new IOException($"«{a.Nombre}» quedó fuera de la carpeta de origen.")));
                            var entrada = Entrada(a, i + 1);
                            string? amenaza;
                            try { amenaza = await DescargarAsync(abrir, zip, entrada, antivirus, ct); }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                            {
                                // Un archivo que ya no está o no se puede leer no detiene el lote: se informa y se puede reintentar.
                                errores.Add(new ErrorMigracion(plan.Etiqueta, 0, $"{pre}{a.Id}", $"«{c.Titulo}/{a.Nombre}» no se pudo leer: {ex.Message}"));
                                rechazado = true;
                                continue;
                            }
                            if (amenaza is not null)
                            {
                                errores.Add(new ErrorMigracion(plan.Etiqueta, 0, $"{pre}{a.Id}", $"«{c.Titulo}/{a.Nombre}» rechazado por el antivirus ({amenaza}); no se migró."));
                                rechazado = true;
                            }
                            else rutas.Add(entrada);
                        }
                        if (!rechazado) entradas[a.Id] = rutas;
                        hechos++;
                    }
                    var subplan = plan with { Carpetas = lotes[n] };
                    var csv = Csvs(subplan, entradas);
                    Escribir(zip, "expedientes.csv", csv.Expedientes);
                    Escribir(zip, "documentos.csv", csv.Documentos);
                }
                t.Progreso = $"Lote {n + 1} de {lotes.Count}: registrando y cifrando…";
                using var lectura = ZipFile.OpenRead(temporal);
                var r = await sp.GetRequiredService<ServicioMigracion>().ProcesarAsync(lectura, $"{plan.Etiqueta}: {inv.Biblioteca} (lote {n + 1} de {lotes.Count})",
                    Huella(temporal), t.Usuario, false, ct);
                t.Informes.Add(errores.Count == 0 ? r : r with { Errores = errores.Concat(r.Errores).Take(500).ToList(), TotalErrores = r.TotalErrores + errores.Count });
            }
            catch (SharePointException e)
            {
                t.Informes.Add(new InformeMigracion(Guid.Empty, false, "Con errores", 0, 0, 0, 0,
                    [new ErrorMigracion(plan.Etiqueta, 0, null, $"Lote {n + 1}: {e.Message} Vuelva a importar: lo ya migrado se omite.")], 1));
            }
            finally { Borrar(temporal); }
        }

        await using var fin = alcances.CreateAsyncScope();
        await fin.ServiceProvider.GetRequiredService<IRegistroBitacora>().RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, inv.Origen == "carpeta" ? "migracion.carpeta" : "migracion.sharepoint",
            t.Informes.Any(i => i.TotalErrores > 0) ? ResultadoEvento.Fallo : ResultadoEvento.Exito, SeveridadEvento.Alta,
            $"Migración desde {plan.Etiqueta} ({inv.Biblioteca}): {t.Informes.Sum(i => i.ExpedientesNuevos)} expedientes y {t.Informes.Sum(i => i.DocumentosNuevos)} documentos en {lotes.Count} lote(s); {t.Informes.Sum(i => i.TotalErrores)} errores.",
            UsuarioId: t.Usuario), ct);
    }

    /// <summary>Descarga un archivo a un temporal analizándolo con el antivirus (si hay) y, si está limpio, lo agrega al ZIP. Devuelve la amenaza o null.</summary>
    private static async Task<string?> DescargarAsync(Func<CancellationToken, Task<Stream>> abrir, ZipArchive zip, string entrada, IAnalizadorAntivirus? antivirus, CancellationToken ct)
    {
        var temporal = Path.Combine(Path.GetTempPath(), $"sgdi-sp-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var destino = File.Create(temporal))
            await using (var sesion = antivirus is { Configurado: true } ? await antivirus.AbrirAsync(ct) : null)
            {
                await using var origen = await abrir(ct);
                var buffer = new byte[81920];
                int leido;
                while ((leido = await origen.ReadAsync(buffer, ct)) > 0)
                {
                    await destino.WriteAsync(buffer.AsMemory(0, leido), ct);
                    if (sesion is not null) await sesion.EnviarAsync(buffer.AsMemory(0, leido), ct);
                }
                if (sesion is not null && await sesion.TerminarAsync(ct) is { Limpio: false } v) return v.Amenaza ?? "desconocida";
            }
            zip.CreateEntryFromFile(temporal, entrada, CompressionLevel.NoCompression);
            return null;
        }
        finally { Borrar(temporal); }
    }

    // ───────────────────────── Auxiliares ─────────────────────────

    private static InventarioSp? Buscar(Guid id, HttpContext http) =>
        Trabajos.TryGetValue(id, out var t) && t.Usuario == http.User.IdObligatorio() ? t.Inventario : null;

    private static object Resumen(Trabajo t) => new
    {
        t.Id, t.Tipo, t.Estado, t.Progreso, t.Porcentaje, t.Error,
        inventario = t.Inventario is { } i ? new
        {
            i.Id, i.Biblioteca, i.Raiz, i.Nivel, i.Sueltos, i.CamposDisponibles, columnas = i.Columnas,
            expedientes = i.Expedientes.Select(e => new
            {
                e.Id, e.Nombre, e.Ruta, archivos = e.Archivos.Count, tamano = e.Archivos.Sum(a => a.Tamano),
                subcarpetas = e.Archivos.Select(a => a.Subcarpeta).Where(s => s.Length > 0).Distinct().Count(),
                desde = e.Archivos.Count > 0 ? DateOnly.FromDateTime(e.Archivos.Min(a => a.Fecha).ToOffset(Cr).DateTime) : (DateOnly?)null,
                hasta = e.Archivos.Count > 0 ? DateOnly.FromDateTime(e.Archivos.Max(a => a.Modificado).ToOffset(Cr).DateTime) : (DateOnly?)null,
            }),
        } : null,
        informe = t.Informes.Count == 0 ? null : new
        {
            expedientesNuevos = t.Informes.Sum(i => i.ExpedientesNuevos), documentosNuevos = t.Informes.Sum(i => i.DocumentosNuevos),
            versiones = t.Informes.Sum(i => i.Versiones), omitidos = t.Informes.Sum(i => i.Omitidos), totalErrores = t.Informes.Sum(i => i.TotalErrores),
            errores = t.Informes.SelectMany(i => i.Errores).Take(500), lotes = t.Informes.Count, ids = t.Informes.Where(i => i.Id != Guid.Empty).Select(i => i.Id),
        },
    };

    private static void Limpiar()
    {
        foreach (var (id, t) in Trabajos)
            if (t.Estado != "En curso" && DateTimeOffset.UtcNow - t.Inicio > TimeSpan.FromHours(24)) Trabajos.TryRemove(id, out _);
    }

    private static string Huella(string ruta)
    {
        using var f = File.OpenRead(ruta);
        return Convert.ToHexString(SHA256.HashData(f));
    }

    private static void Borrar(string ruta) { try { File.Delete(ruta); } catch (IOException) { /* se limpia con el temporal del sistema */ } }
    private static string Esc(string s) => Uri.EscapeDataString(s);
    private static string Unir(string? a, string b) => string.IsNullOrEmpty(a) ? b : $"{a.TrimEnd('/')}/{b}";
    private static string Elemento(string? ruta) => string.IsNullOrWhiteSpace(ruta?.Trim('/')) ? "root" : $"root:/{string.Join('/', ruta.Trim('/').Split('/').Select(Esc))}:";

    private static string? Str(this JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static bool Bool(this JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;

    public sealed class SharePointException(string mensaje, HttpStatusCode estado) : Exception(mensaje)
    {
        public HttpStatusCode Estado { get; } = estado;
    }

    /// <summary>Cliente mínimo de Microsoft Graph con la aplicación de la integración; reintenta ante 429 y 503.</summary>
    private sealed class Graph(IConfiguration config, IHttpClientFactory fabrica)
    {
        private const string Base = "https://graph.microsoft.com/v1.0/";
        private readonly IConfigurationSection _s = config.GetSection(CatalogoAjustes.GrupoMigracionSharePoint);
        private ClientSecretCredential? _credencial;

        private async Task<HttpResponseMessage> EnviarAsync(string url, HttpCompletionOption opcion, CancellationToken ct)
        {
            _credencial ??= new ClientSecretCredential(_s["InquilinoId"], _s["ClienteId"], _s["ClienteSecreto"]);
            for (var intento = 0; ; intento++)
            {
                var token = await _credencial.GetTokenAsync(new TokenRequestContext(["https://graph.microsoft.com/.default"]), ct);
                var c = fabrica.CreateClient("graph");
                c.Timeout = Timeout.InfiniteTimeSpan;
                using var m = new HttpRequestMessage(HttpMethod.Get, url.StartsWith("https://", StringComparison.Ordinal) ? url : Base + url);
                m.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
                using var corto = CancellationTokenSource.CreateLinkedTokenSource(ct);
                if (opcion == HttpCompletionOption.ResponseContentRead) corto.CancelAfter(TimeSpan.FromSeconds(100));
                var r = await c.SendAsync(m, opcion, corto.Token);
                if (r.IsSuccessStatusCode) return r;
                if (r.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout && intento < 6)
                {
                    var espera = r.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(Math.Pow(2, intento + 1));
                    r.Dispose();
                    await Task.Delay(espera > TimeSpan.FromMinutes(2) ? TimeSpan.FromMinutes(2) : espera, ct);
                    continue;
                }
                var cuerpo = await r.Content.ReadAsStringAsync(ct);
                var estado = r.StatusCode;
                r.Dispose();
                string? detalle = null;
                try { detalle = JsonElement.Parse(cuerpo).GetProperty("error").GetProperty("message").GetString(); } catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { }
                throw new SharePointException(estado switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "La aplicación no tiene permiso de lectura sobre el sitio (Sites.Selected con rol read, o Sites.Read.All).",
                    HttpStatusCode.NotFound => "SharePoint no encontró el sitio, la biblioteca o la carpeta indicada.",
                    _ => $"SharePoint respondió {(int)estado}{(detalle is null ? "" : ": " + detalle)}.",
                }, estado);
            }
        }

        public async Task<JsonElement> JsonAsync(string url, CancellationToken ct)
        {
            using var r = await EnviarAsync(url, HttpCompletionOption.ResponseContentRead, ct);
            return (await r.Content.ReadFromJsonAsync<JsonElement>(ct)).Clone();
        }

        public async IAsyncEnumerable<JsonElement> PaginasAsync(string url, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            string? siguiente = url;
            while (siguiente is not null)
            {
                var j = await JsonAsync(siguiente, ct);
                if (j.TryGetProperty("value", out var v)) foreach (var i in v.EnumerateArray()) yield return i;
                siguiente = j.TryGetProperty("@odata.nextLink", out var n) ? n.GetString() : null;
            }
        }

        public Task<HttpResponseMessage> DescargarAsync(string url, CancellationToken ct) => EnviarAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);

        public async Task<string> SitioAsync(CancellationToken ct)
        {
            var ruta = ProbadorIntegraciones.RutaSitioGraph(_s["Sitio"]) ?? throw new SharePointException("La dirección del sitio no es válida (https://empresa.sharepoint.com/sites/...).", HttpStatusCode.BadRequest);
            return (await JsonAsync($"sites/{ruta}?$select=id", ct)).Str("id")!;
        }
    }
}
