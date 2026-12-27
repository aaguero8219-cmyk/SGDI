using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

/// <summary>Lo que deja el contenedor de respaldos al terminar de restaurar en la base aparte (probar-restauracion.sh).</summary>
public sealed record MarcaRestauracion(DateTimeOffset Fecha, DateTimeOffset? Inicio, bool Ok, string? Respaldo, string? Base, string? Archivos, string? Mensaje);

/// <summary>Una versión revisada de la copia restaurada: si se pudo descifrar y si su huella coincide con la registrada.</summary>
public sealed record MuestraRestauracion(string Documento, int Version, string Proveedor, long Tamano, bool Integra, string? Error);

/// <summary>El resultado completo de una prueba de restauración; queda entero en la bitácora y de ahí sale el acta.</summary>
public sealed record ResultadoRestauracion(string Respaldo, DateTimeOffset RestauradoEn, DateTimeOffset VerificadoEn, bool Ok,
    IReadOnlyDictionary<string, long> ConteosCopia, IReadOnlyDictionary<string, long> ConteosVivos, IReadOnlyList<MuestraRestauracion> Muestras,
    IReadOnlyList<string> Hallazgos);

/// <summary>
/// Prueba de restauración (mensual): el contenedor de respaldos restaura el último respaldo en una base aparte y extrae sus
/// archivos; aquí se toma una muestra de versiones de ESA copia, se descifran con la clave maestra y se compara su huella
/// SHA-256 con la registrada, y se comparan las cantidades con la base real. El resultado queda en la bitácora
/// (respaldo.prueba_restauracion), sale como acta en PDF y, al final, se borran la base y los archivos de prueba.
/// Demuestra que el respaldo sirve para volver a operar, no solo que existe.
/// </summary>
public sealed class PruebaRestauracion(IServiceScopeFactory alcances, IConfiguration config, TimeProvider reloj, ILogger<PruebaRestauracion> log) : BackgroundService
{
    public const string Accion = "respaldo.prueba_restauracion";
    public const string Servicio = "respaldo.restauracion";
    public const int TamanoMuestra = 40;
    private static readonly string[] Tablas = ["documentos", "versiones_documento", "expedientes", "usuarios", "bitacora"];

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var marca = config["Respaldos:Restauracion:Marca"];
        if (string.IsNullOrWhiteSpace(marca)) return;
        await Task.Delay(TimeSpan.FromMinutes(2), ct);
        while (!ct.IsCancellationRequested)
        {
            try { await RevisarAsync(marca, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo la prueba de restauracion."); }
            await Task.Delay(TimeSpan.FromMinutes(15), ct);
        }
    }

    private async Task RevisarAsync(string rutaMarca, CancellationToken ct)
    {
        if (!File.Exists(rutaMarca)) return;
        MarcaRestauracion? m;
        try { m = JsonSerializer.Deserialize<MarcaRestauracion>(await File.ReadAllTextAsync(rutaMarca, ct), new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
        catch (JsonException) { return; }
        if (m is null) return;
        await using var a = alcances.CreateAsyncScope();
        var sp = a.ServiceProvider;
        var db = sp.GetRequiredService<SgdiDbContext>();
        var ultimo = await db.ChequeosServicio.AsNoTracking().FirstOrDefaultAsync(c => c.Servicio == Servicio, ct);
        if (ultimo is not null && ultimo.RevisadoEn >= m.Fecha) return;   // ya se atendió esta marca

        ResultadoRestauracion r;
        if (!m.Ok)
            r = new(m.Respaldo ?? "", m.Fecha, reloj.GetUtcNow(), false, new Dictionary<string, long>(), new Dictionary<string, long>(), [],
                [m.Mensaje ?? "El contenedor de respaldos no pudo restaurar."]);
        else
            r = await VerificarAsync(m, sp, db, ct);
        await RegistrarAsync(r, sp, db, ct);
        if (m.Ok) await LimpiarAsync(m, db, ct);
    }

    /// <summary>Cadena de conexión a la base de prueba: la misma del sistema, con otro nombre de base.</summary>
    public static string ConexionPrueba(string conexion, string basePrueba)
        => new NpgsqlConnectionStringBuilder(conexion) { Database = basePrueba, Pooling = false }.ConnectionString;

    private async Task<ResultadoRestauracion> VerificarAsync(MarcaRestauracion m, IServiceProvider sp, SgdiDbContext db, CancellationToken ct)
    {
        var hallazgos = new List<string>();
        var basePrueba = string.IsNullOrWhiteSpace(m.Base) ? "sgdi_restauracion" : m.Base;
        var archivos = config["Respaldos:Restauracion:Archivos"] ?? m.Archivos ?? "/restauracion/archivos";
        var conexion = db.Database.GetConnectionString()!;
        var copia = new Dictionary<string, long>();
        var vivos = new Dictionary<string, long>();
        var muestras = new List<MuestraRestauracion>();
        var cifrado = sp.GetRequiredService<CifradoEnvolvente>();
        var proveedores = sp.GetServices<IProveedorAlmacenamiento>().ToDictionary(p => p.Codigo);

        await using (var cn = new NpgsqlConnection(ConexionPrueba(conexion, basePrueba)))
        {
            await cn.OpenAsync(ct);
            foreach (var t in Tablas) copia[t] = await ContarAsync(cn, t, ct);
            await using var cmd = new NpgsqlCommand(
                "SELECT d.codigo, v.numero, v.proveedor, v.ubicacion, v.dek_envuelta, v.kek_id, v.huella_sha256, v.tamano " +
                "FROM versiones_documento v JOIN documentos d ON d.id = v.documento_id WHERE v.destruida_en IS NULL ORDER BY random() LIMIT @n", cn);
            cmd.Parameters.AddWithValue("n", TamanoMuestra);
            var filas = new List<(string Codigo, int Numero, string Proveedor, string Ubicacion, string Dek, string Kek, string Huella, long Tamano)>();
            await using (var lector = await cmd.ExecuteReaderAsync(ct))
                while (await lector.ReadAsync(ct))
                    filas.Add((lector.GetString(0), lector.GetInt32(1), lector.GetString(2), lector.GetString(3), lector.GetString(4), lector.GetString(5), lector.GetString(6), lector.GetInt64(7)));
            foreach (var f in filas)
            {
                string? error = null; var integra = false;
                try
                {
                    await using var entrada = await AbrirAsync(f.Proveedor, f.Ubicacion, archivos, proveedores, ct);
                    var huella = await cifrado.DescifrarAsync(entrada, Stream.Null, f.Dek, f.Kek, ct);
                    integra = string.Equals(huella, f.Huella, StringComparison.OrdinalIgnoreCase);
                    if (!integra) error = "La huella no coincide.";
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { error = ex is FileNotFoundException or DirectoryNotFoundException ? "El archivo no está en el respaldo." : ex.Message; }
                muestras.Add(new MuestraRestauracion(f.Codigo, f.Numero, f.Proveedor, f.Tamano, integra, error));
            }
        }
        await using (var cn = new NpgsqlConnection(conexion))
        {
            await cn.OpenAsync(ct);
            foreach (var t in Tablas) vivos[t] = await ContarAsync(cn, t, ct);
        }
        hallazgos.AddRange(Evaluar(copia, vivos, muestras));
        return new(m.Respaldo ?? "", m.Fecha, reloj.GetUtcNow(), hallazgos.Count == 0, copia, vivos, muestras, hallazgos);
    }

    /// <summary>Qué está mal: alguna muestra que no se pudo descifrar o no coincide, una copia vacía o con mucho menos que la real.</summary>
    public static IReadOnlyList<string> Evaluar(IReadOnlyDictionary<string, long> copia, IReadOnlyDictionary<string, long> vivos, IReadOnlyList<MuestraRestauracion> muestras)
    {
        var h = new List<string>();
        var malas = muestras.Where(x => !x.Integra).ToList();
        if (malas.Count > 0) h.Add($"{malas.Count} de {muestras.Count} versiones de la muestra no se pudieron recuperar íntegras: " +
            string.Join("; ", malas.Take(5).Select(x => $"{x.Documento} v{x.Version} ({x.Error})")) + (malas.Count > 5 ? "…" : ""));
        if (copia.GetValueOrDefault("documentos") == 0 && vivos.GetValueOrDefault("documentos") > 0) h.Add("La copia restaurada no tiene documentos.");
        foreach (var (t, n) in vivos)
            if (n >= 100 && copia.GetValueOrDefault(t) * 10 < n * 9)
                h.Add($"La copia tiene {copia.GetValueOrDefault(t):N0} filas en {t} y la base real {n:N0}: falta más del 10 % (¿respaldo viejo o incompleto?).");
        return h;
    }

    private static async Task<Stream> AbrirAsync(string proveedor, string ubicacion, string raizArchivos, Dictionary<string, IProveedorAlmacenamiento> proveedores, CancellationToken ct)
    {
        if (proveedor == CodigosProveedor.SistemaArchivos)
        {
            var raiz = Path.GetFullPath(raizArchivos);
            var ruta = Path.GetFullPath(Path.Combine(raiz, ubicacion));
            if (!ruta.StartsWith(raiz, StringComparison.OrdinalIgnoreCase)) throw new UnauthorizedAccessException("Ubicación fuera de la copia.");
            return new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        // Lo que vive en la nube no viaja en el respaldo: se lee de su proveedor con la clave que trae la copia restaurada.
        if (!proveedores.TryGetValue(proveedor, out var p) || !p.Configurado) throw new InvalidOperationException($"El proveedor «{proveedor}» no está configurado.");
        return await p.AbrirAsync(ubicacion, ct);
    }

    private static async Task<long> ContarAsync(NpgsqlConnection cn, string tabla, CancellationToken ct)
    {
        await using var c = new NpgsqlCommand($"SELECT count(*) FROM {tabla}", cn);
        try { return Convert.ToInt64(await c.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture); }
        catch (PostgresException) { return 0; }
    }

    private static async Task RegistrarAsync(ResultadoRestauracion r, IServiceProvider sp, SgdiDbContext db, CancellationToken ct)
    {
        var bitacora = sp.GetRequiredService<IRegistroBitacora>();
        var integras = r.Muestras.Count(x => x.Integra);
        var texto = r.Ok
            ? $"Prueba de restauración correcta del respaldo {r.Respaldo}: {integras} de {r.Muestras.Count} versiones de la muestra se descifraron con su huella intacta."
            : $"La prueba de restauración del respaldo {r.Respaldo} encontró problemas: {string.Join(" ", r.Hallazgos)}";
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Sistema, Accion, r.Ok ? ResultadoEvento.Exito : ResultadoEvento.Fallo,
            r.Ok ? SeveridadEvento.Info : SeveridadEvento.Alta, texto, Detalle: r, Usuario: "sistema"), ct);
        var c = await db.ChequeosServicio.FirstOrDefaultAsync(x => x.Servicio == Servicio, ct);
        if (c is null) db.ChequeosServicio.Add(c = new ChequeoServicio { Servicio = Servicio });
        c.Ok = r.Ok;
        c.Detalle = texto.Length > 500 ? texto[..500] : texto;
        c.RevisadoEn = r.VerificadoEn;
        if (r.Ok) c.UltimoOk = r.VerificadoEn;
        await db.SaveChangesAsync(ct);
        var admins = await EstadoServicios.ConPermisoAsync(db, Permisos.ParametrosGestionar, r.VerificadoEn, ct);
        await sp.GetRequiredService<ServicioNotificaciones>().AGrupoAsync(admins, r.Ok
            ? new Aviso("respaldo.restauracion_ok", "La prueba de restauración salió bien", texto + " El acta está en el tablero.", "/tablero")
            : new Aviso("respaldo.restauracion_fallida", "La prueba de restauración encontró problemas", texto, "/tablero"), null, ct);
    }

    private async Task LimpiarAsync(MarcaRestauracion m, SgdiDbContext db, CancellationToken ct)
    {
        var basePrueba = string.IsNullOrWhiteSpace(m.Base) ? "sgdi_restauracion" : m.Base;
        // Nunca la base real: el nombre de prueba tiene que ser distinto del de la conexión del sistema.
        var real = new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString()).Database;
        if (string.Equals(basePrueba, real, StringComparison.OrdinalIgnoreCase) || !basePrueba.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_')) return;
        try
        {
            await using var cn = new NpgsqlConnection(db.Database.GetConnectionString());
            await cn.OpenAsync(ct);
            await using var c = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{basePrueba}\" WITH (FORCE)", cn);
            await c.ExecuteNonQueryAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "No se pudo borrar la base de prueba {Base}.", basePrueba); }
        var archivos = config["Respaldos:Restauracion:Archivos"];
        if (!string.IsNullOrWhiteSpace(archivos) && Directory.Exists(archivos))
            try
            {
                foreach (var f in new DirectoryInfo(archivos).EnumerateFiles("*", SearchOption.AllDirectories)) f.Attributes = FileAttributes.Normal;
                Directory.Delete(archivos, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.LogWarning(ex, "No se pudieron borrar los archivos de prueba."); }
    }

    // ───────────── Endpoints y acta ─────────────

    public sealed record FilaPrueba(long Id, DateTimeOffset Fecha, bool Ok, string? Descripcion);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/respaldos/restauraciones").WithTags("Respaldos").RequireAuthorization();
        g.MapGet("", async (SgdiDbContext db, CancellationToken ct) => Results.Ok(await db.Bitacora.AsNoTracking().Where(e => e.Accion == Accion)
            .OrderByDescending(e => e.Fecha).Take(24).Select(e => new FilaPrueba(e.Id, e.Fecha, e.Resultado == ResultadoEvento.Exito, e.Descripcion)).ToListAsync(ct)))
            .RequierePermiso(Permisos.ParametrosVer);
        g.MapGet("/{id:long}/acta", Acta).RequierePermiso(Permisos.ParametrosVer);
    }

    private static async Task<IResult> Acta(long id, SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var e = await db.Bitacora.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Accion == Accion, ct);
        if (e?.Detalle is null) return Respuestas.NoEncontrado("La prueba de restauración");
        var r = JsonSerializer.Deserialize<ResultadoRestauracion>(e.Detalle, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (r is null) return Respuestas.NoEncontrado("La prueba de restauración");
        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
        var color = await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) is { Length: 7 } c && c[0] == '#' ? c : "#1d2958";
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Auditoria, "respaldo.acta_restauracion",
            Descripcion: $"Descargó el acta de la prueba de restauración del respaldo {r.Respaldo}.", EntidadTipo: "EventoBitacora", EntidadId: id.ToString(CultureInfo.InvariantCulture)), ct);
        return Results.File(Pdf(r, empresa, color, e.Id), "application/pdf", $"acta-prueba-restauracion-{r.VerificadoEn.ToOffset(Cr):yyyyMMdd}.pdf");
    }

    private static readonly TimeSpan Cr = TimeSpan.FromHours(-6);
    private static readonly string[] CabMuestra = ["Documento", "Versión", "Proveedor", "Tamaño", "Resultado"];
    private static readonly string[] CabConteo = ["Tabla", "Copia restaurada", "Base en uso"];

    public static byte[] Pdf(ResultadoRestauracion r, string empresa, string color, long id)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        const string gris = "#6b7280";
        var integras = r.Muestras.Count(x => x.Integra);
        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(1.8f, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(9.5f).FontColor("#1f2937"));
            p.Header().PaddingBottom(8).Column(col =>
            {
                if (empresa.Length > 0) col.Item().Text(empresa).FontSize(13).Bold().FontColor(color);
                col.Item().Text("Acta de prueba de restauración de respaldos").FontSize(12).SemiBold();
                col.Item().PaddingTop(5).LineHorizontal(1.2f).LineColor(color);
            });
            p.Content().Column(col =>
            {
                col.Spacing(8);
                col.Item().Text(t =>
                {
                    t.Span("Se deja constancia de que el ");
                    t.Span($"{r.RestauradoEn.ToOffset(Cr):dd/MM/yyyy HH:mm}").SemiBold();
                    t.Span($" se restauró el respaldo «{r.Respaldo}» en una base de datos aparte de la que está en uso, y que el ");
                    t.Span($"{r.VerificadoEn.ToOffset(Cr):dd/MM/yyyy HH:mm}").SemiBold();
                    t.Span($" se descifró una muestra al azar de {r.Muestras.Count} versiones de documentos de esa copia y se comparó la huella SHA-256 de cada una con la registrada al guardarla. ");
                    t.Span("La base y los archivos de prueba se borraron al terminar. La base en uso no se tocó.");
                });
                col.Item().Background(r.Ok ? "#ecfdf5" : "#fef2f2").Padding(8).Text(r.Ok
                    ? $"Resultado: CORRECTO. {integras} de {r.Muestras.Count} versiones se recuperaron íntegras."
                    : "Resultado: CON PROBLEMAS. " + string.Join(" ", r.Hallazgos)).SemiBold().FontColor(r.Ok ? "#065f46" : "#b91c1c");

                col.Item().PaddingTop(4).Text("Cantidades").FontSize(11).SemiBold().FontColor(color);
                col.Item().Table(tb =>
                {
                    tb.ColumnsDefinition(cd => { cd.RelativeColumn(2); cd.RelativeColumn(); cd.RelativeColumn(); });
                    tb.Header(h => { foreach (var x in CabConteo) h.Cell().BorderBottom(1).BorderColor(gris).PaddingBottom(2).Text(x).SemiBold(); });
                    foreach (var t in r.ConteosVivos.Keys.Union(r.ConteosCopia.Keys))
                    {
                        tb.Cell().PaddingVertical(1.5f).Text(t);
                        tb.Cell().PaddingVertical(1.5f).Text(r.ConteosCopia.GetValueOrDefault(t).ToString("N0", CultureInfo.GetCultureInfo("es-CR")));
                        tb.Cell().PaddingVertical(1.5f).Text(r.ConteosVivos.GetValueOrDefault(t).ToString("N0", CultureInfo.GetCultureInfo("es-CR")));
                    }
                });

                if (r.Muestras.Count > 0)
                {
                    col.Item().PaddingTop(4).Text($"Muestra ({r.Muestras.Count})").FontSize(11).SemiBold().FontColor(color);
                    col.Item().Table(tb =>
                    {
                        tb.ColumnsDefinition(cd => { cd.RelativeColumn(2); cd.ConstantColumn(45); cd.RelativeColumn(); cd.ConstantColumn(70); cd.RelativeColumn(2); });
                        tb.Header(h => { foreach (var x in CabMuestra) h.Cell().BorderBottom(1).BorderColor(gris).PaddingBottom(2).Text(x).SemiBold(); });
                        foreach (var m in r.Muestras)
                        {
                            tb.Cell().PaddingVertical(1.5f).Text(m.Documento);
                            tb.Cell().PaddingVertical(1.5f).Text(m.Version.ToString(CultureInfo.InvariantCulture));
                            tb.Cell().PaddingVertical(1.5f).Text(m.Proveedor);
                            tb.Cell().PaddingVertical(1.5f).Text($"{m.Tamano / 1024.0:N0} KB");
                            tb.Cell().PaddingVertical(1.5f).Text(m.Integra ? "Íntegra" : m.Error ?? "Falló").FontColor(m.Integra ? "#065f46" : "#b91c1c");
                        }
                    });
                }

                col.Item().PaddingTop(28).Row(rw =>
                {
                    rw.RelativeItem().Column(x => { x.Item().LineHorizontal(0.8f); x.Item().AlignCenter().Text("Responsable de tecnologías de información").FontColor(gris); });
                    rw.ConstantItem(40);
                    rw.RelativeItem().Column(x => { x.Item().LineHorizontal(0.8f); x.Item().AlignCenter().Text("Archivo Central").FontColor(gris); });
                });
            });
            p.Footer().Row(rw =>
            {
                rw.RelativeItem().Text($"Registro de bitácora n.º {id} · Respaldo {r.Respaldo}").FontSize(7).FontColor(gris);
                rw.ConstantItem(80).AlignRight().Text(t => { t.Span("Página ").FontSize(7).FontColor(gris); t.CurrentPageNumber().FontSize(7).FontColor(gris); t.Span(" de ").FontSize(7).FontColor(gris); t.TotalPages().FontSize(7).FontColor(gris); });
            });
        })).WithMetadata(new DocumentMetadata { Title = "Acta de prueba de restauración", Creator = "SGDI", Producer = "SGDI" }).GeneratePdf();
    }
}
