using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;
using UglyToad.PdfPig;

namespace Sgdi.Infraestructura.Busqueda;

public sealed record TextoExtraido(string? Texto, string Metodo, string? Detalle = null, int? Paginas = null);

/// <summary>Herramientas externas de OCR: Tesseract (reconocimiento) y pdftoppm de Poppler (PDF → imágenes).</summary>
public sealed record HerramientasOcr(string? Tesseract, string? Pdftoppm, int PaginasMaximas)
{
    public bool OcrImagenes => Tesseract is not null;
    public bool OcrPdf => Tesseract is not null && Pdftoppm is not null;
}

/// <summary>Extrae texto de los formatos habituales. El OCR usa Tesseract si está instalado.</summary>
public static partial class Extraccion
{
    public const int MaximoCaracteres = 1_000_000;


    public static async Task<TextoExtraido> ExtraerAsync(byte[] contenido, string nombreArchivo, HerramientasOcr h, bool ocr, CancellationToken ct)
    {
        var rutaTesseract = h.Tesseract;
        var ext = Path.GetExtension(nombreArchivo).TrimStart('.').ToLowerInvariant();
        return ext switch
        {
            "pdf" => await PdfAsync(contenido, h, ocr, ct),
            "docx" or "xlsx" or "pptx" or "odt" or "ods" or "odp" => Office(contenido, ext),
            "txt" or "csv" or "xml" or "json" or "md" or "html" or "htm" or "eml" => new(Limpiar(Decodificar(contenido)), "texto"),
            "png" or "jpg" or "jpeg" or "tif" or "tiff" or "bmp" or "gif" => ocr && rutaTesseract is not null
                ? await OcrAsync(contenido, ext, rutaTesseract, ct)
                : new(null, "ocr", ocr ? "Tesseract no está disponible en el servidor." : "OCR desactivado en Parametrización."),
            _ => new(null, "ninguno", $"Formato «.{ext}» sin extractor."),
        };
    }

    /// <summary>Cantidad de páginas de un PDF (null si no se puede leer).</summary>
    public static int? PaginasPdf(byte[] b)
    {
        try { using var pdf = PdfDocument.Open(b); return pdf.NumberOfPages; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }

    private static async Task<TextoExtraido> PdfAsync(byte[] b, HerramientasOcr h, bool ocr, CancellationToken ct)
    {
        int paginas;
        string texto;
        using (var pdf = PdfDocument.Open(b))
        {
            paginas = pdf.NumberOfPages;
            var sb = new StringBuilder();
            foreach (var p in pdf.GetPages())
            {
                sb.AppendLine(p.Text);
                if (sb.Length > MaximoCaracteres) break;
            }
            texto = Limpiar(sb.ToString());
        }
        if (!string.IsNullOrWhiteSpace(texto)) return new(texto, "pdf", null, paginas);
        // PDF escaneado: se convierte cada página a imagen y se reconoce con Tesseract.
        if (!ocr) return new(null, "pdf", $"PDF sin capa de texto ({paginas} páginas); OCR desactivado en Parametrización.", paginas);
        if (!h.OcrPdf) return new(null, "pdf", $"PDF sin capa de texto ({paginas} páginas): falta Poppler o Tesseract en el servidor para reconocerlo.", paginas);
        return await OcrPdfAsync(b, paginas, h, ct);
    }

    private static async Task<TextoExtraido> OcrPdfAsync(byte[] b, int paginas, HerramientasOcr h, CancellationToken ct)
    {
        var carpeta = Path.Combine(Path.GetTempPath(), $"sgdi-ocrpdf-{Guid.NewGuid():N}");
        Directory.CreateDirectory(carpeta);
        try
        {
            var entrada = Path.Combine(carpeta, "doc.pdf");
            await File.WriteAllBytesAsync(entrada, b, ct);
            var hasta = Math.Min(paginas, Math.Max(1, h.PaginasMaximas));
            var (ok, error) = await EjecutarAsync(h.Pdftoppm!, ["-r", "200", "-gray", "-png", "-f", "1", "-l", hasta.ToString(), entrada, Path.Combine(carpeta, "p")], TimeSpan.FromMinutes(3), ct);
            if (!ok) return new(null, "ocr-pdf", Recortar($"pdftoppm: {error}", 300), paginas);
            var sb = new StringBuilder();
            foreach (var img in Directory.GetFiles(carpeta, "p*.png").Order(StringComparer.Ordinal))
            {
                var r = await OcrAsync(await File.ReadAllBytesAsync(img, ct), "png", h.Tesseract!, ct);
                if (r.Texto is not null) sb.AppendLine(r.Texto);
                if (sb.Length > MaximoCaracteres) break;
            }
            var texto = Limpiar(sb.ToString());
            var nota = hasta < paginas ? $"OCR de las primeras {hasta} de {paginas} páginas." : null;
            return new(string.IsNullOrWhiteSpace(texto) ? null : texto, "ocr-pdf", nota ?? (string.IsNullOrWhiteSpace(texto) ? "El OCR no reconoció texto." : null), paginas);
        }
        finally
        {
            // Las imágenes en claro solo viven lo que dura el OCR.
            try { Directory.Delete(carpeta, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task<(bool Ok, string Error)> EjecutarAsync(string exe, string[] args, TimeSpan limite, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(limite);
        var err = p.StandardError.ReadToEndAsync(cts.Token);
        _ = p.StandardOutput.ReadToEndAsync(cts.Token);
        await p.WaitForExitAsync(cts.Token);
        return (p.ExitCode == 0, await err);
    }

    private const int MaximoParteZip = 64 * 1024 * 1024;
    private const long MaximoTotalZip = 160L * 1024 * 1024;

    /// <summary>Lee como máximo <paramref name="maximo"/> bytes; si el flujo trae más, devuelve null.</summary>
    internal static byte[]? LeerAcotado(Stream s, int maximo)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        int n;
        while ((n = s.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (ms.Length + n > maximo) return null;
            ms.Write(buffer, 0, n);
        }
        return ms.ToArray();
    }

    /// <summary>Office Open XML y OpenDocument: el texto vive en XML dentro del ZIP.</summary>
    private static TextoExtraido Office(byte[] b, string ext)
    {
        using var zip = new ZipArchive(new MemoryStream(b), ZipArchiveMode.Read);
        var partes = ext switch
        {
            "docx" => zip.Entries.Where(e => e.FullName is "word/document.xml" || e.FullName.StartsWith("word/header", StringComparison.Ordinal) || e.FullName.StartsWith("word/footer", StringComparison.Ordinal)),
            "xlsx" => zip.Entries.Where(e => e.FullName is "xl/sharedStrings.xml" || e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal)),
            "pptx" => zip.Entries.Where(e => e.FullName.StartsWith("ppt/slides/slide", StringComparison.Ordinal)),
            _ => zip.Entries.Where(e => e.FullName == "content.xml"),
        };
        var sb = new StringBuilder();
        long total = 0;
        foreach (var e in partes)
        {
            // Defensa contra «bombas ZIP»: tope por parte y en total, contando lo que realmente se descomprime
            // (el tamaño declarado en el ZIP puede mentir).
            using var s = e.Open();
            var parte = LeerAcotado(s, MaximoParteZip);
            if (parte is null || (total += parte.Length) > MaximoTotalZip) break;
            using var lector = System.Xml.XmlReader.Create(new MemoryStream(parte), new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null });
            var xml = XDocument.Load(lector);
            // Cada párrafo o celda en su línea; el resto, el texto de los nodos.
            foreach (var n in xml.Descendants().Where(x => x.Name.LocalName is "p" or "si" or "c" or "h"))
            {
                var t = string.Concat(n.Descendants().Where(x => x.Name.LocalName is "t" or "v" or "span" || x.Name.LocalName == "s").Select(x => x.Nodes().OfType<XText>().FirstOrDefault()?.Value));
                if (t.Length == 0) t = n.Value;
                if (t.Length > 0) sb.AppendLine(t);
                if (sb.Length > MaximoCaracteres) break;
            }
        }
        return new(Limpiar(sb.ToString()), ext);
    }

    private static async Task<TextoExtraido> OcrAsync(byte[] b, string ext, string tesseract, CancellationToken ct)
    {
        var entrada = Path.Combine(Path.GetTempPath(), $"sgdi-ocr-{Guid.NewGuid():N}.{ext}");
        try
        {
            await File.WriteAllBytesAsync(entrada, b, ct);
            var psi = new ProcessStartInfo(tesseract) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 };
            foreach (var a in new[] { entrada, "stdout", "-l", "spa+eng" }) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limite.CancelAfter(TimeSpan.FromMinutes(2));
            var salida = p.StandardOutput.ReadToEndAsync(limite.Token);
            var error = p.StandardError.ReadToEndAsync(limite.Token);
            await p.WaitForExitAsync(limite.Token);
            return p.ExitCode == 0 ? new(Limpiar(await salida), "ocr", null, 1) : new(null, "ocr", Recortar(await error, 300));
        }
        finally
        {
            // El archivo en claro solo vive lo que dura el OCR.
            if (File.Exists(entrada)) File.Delete(entrada);
        }
    }

    private static string Decodificar(byte[] b)
    {
        try { return new UTF8Encoding(false, true).GetString(b); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(b); }
    }

    public static string Limpiar(string t)
    {
        t = Espacios().Replace(t.Replace('\0', ' '), " ");
        t = Saltos().Replace(t, "\n\n").Trim();
        return t.Length > MaximoCaracteres ? t[..MaximoCaracteres] : t;
    }

    private static string Recortar(string t, int n) => t.Length <= n ? t : t[..n];

    [GeneratedRegex(@"[ \t\f\v]+")]
    private static partial Regex Espacios();

    [GeneratedRegex(@"\n\s*\n+")]
    private static partial Regex Saltos();
}

/// <summary>
/// Indexa en segundo plano las versiones nuevas: descifra en memoria, extrae el texto y lo guarda para la búsqueda.
/// Respeta los niveles parametrizados (el resto queda «Omitido») y nunca escribe el contenido en claro a disco, salvo el
/// temporal efímero del OCR.
/// </summary>
public sealed class IndexadorContenido(IServiceScopeFactory fabrica, IConfiguration config, ILogger<IndexadorContenido> log) : BackgroundService
{
    private readonly string? _tesseract = BuscarHerramienta(config["Busqueda:Tesseract"], "tesseract", @"C:\Program Files\Tesseract-OCR");
    private readonly string? _pdftoppm = BuscarHerramienta(config["Busqueda:Pdftoppm"], "pdftoppm", null);

    public bool OcrImagenes => _tesseract is not null;
    public bool OcrPdf => _tesseract is not null && _pdftoppm is not null;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (_tesseract is null) log.LogInformation("Tesseract no está disponible: las imágenes no se indexarán por OCR.");
        else if (_pdftoppm is null) log.LogInformation("Poppler (pdftoppm) no está disponible: los PDF escaneados no se indexarán por OCR.");
        try { await ReintentarSinOcrAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "No se pudieron reprogramar los documentos pendientes de OCR."); }
        while (!ct.IsCancellationRequested)
        {
            var hecho = 0;
            try { hecho = await LoteAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al indexar contenido."); }
            await Task.Delay(hecho > 0 ? TimeSpan.FromMilliseconds(200) : TimeSpan.FromSeconds(5), ct);
        }
    }

    public async Task<int> LoteAsync(CancellationToken ct)
    {
        await using var alcance = fabrica.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
        var parametros = alcance.ServiceProvider.GetRequiredService<IServicioParametros>();
        var almacenamiento = alcance.ServiceProvider.GetRequiredService<ServicioAlmacenamiento>();
        var pendientes = await db.Versiones.AsNoTracking().Include(v => v.Documento)
            .Where(v => v.DestruidaEn == null && !db.Contenidos.Any(c => c.VersionId == v.Id))
            .OrderBy(v => v.CreadoEn).Take(5).ToListAsync(ct);
        if (pendientes.Count == 0) return 0;

        var niveles = (await parametros.TextoAsync(ClavesParametro.NivelesIndexados, ct) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var maxBytes = await parametros.EnteroAsync(ClavesParametro.BusquedaTamanoMaximoMb, 25, ct) * 1024L * 1024L;
        var ocr = await parametros.BooleanoAsync(ClavesParametro.BusquedaOcr, true, ct);
        var ocrPaginas = await parametros.EnteroAsync(ClavesParametro.OcrPaginasMaximas, 30, ct);
        foreach (var v in pendientes)
        {
            var c = new ContenidoTexto { VersionId = v.Id, DocumentoId = v.DocumentoId, VersionNumero = v.Numero, ProcesadoEn = DateTimeOffset.UtcNow };
            if (!niveles.Contains(v.Documento!.NivelAcceso, StringComparer.OrdinalIgnoreCase))
            { c.Estado = EstadoExtraccion.Omitido; c.Detalle = $"Nivel {v.Documento.NivelAcceso} sin búsqueda de contenido."; }
            else if (v.Tamano > maxBytes)
            { c.Estado = EstadoExtraccion.Omitido; c.Detalle = "Supera el tamaño máximo a indexar."; }
            else
            {
                try
                {
                    using var ms = new MemoryStream((int)v.Tamano);
                    var huella = await almacenamiento.LeerAsync(v, ms, ct);
                    if (huella != v.HuellaSha256) throw new InvalidDataException("La huella no coincide.");
                    var r = await Extraccion.ExtraerAsync(ms.ToArray(), v.NombreArchivo, new HerramientasOcr(_tesseract, _pdftoppm, ocrPaginas), ocr, ct);
                    c.Metodo = r.Metodo; c.Detalle = r.Detalle; c.Texto = string.IsNullOrWhiteSpace(r.Texto) ? null : r.Texto;
                    if (r.Paginas is { } pag && v.Paginas is null)
                        await db.Versiones.Where(x => x.Id == v.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Paginas, pag), ct);
                    c.Caracteres = c.Texto?.Length ?? 0;
                    c.Estado = c.Texto is null ? EstadoExtraccion.SinTexto : EstadoExtraccion.Extraido;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    c.Estado = EstadoExtraccion.Error; c.Detalle = $"{ex.GetType().Name}: {ex.Message}";
                    if (c.Detalle.Length > 500) c.Detalle = c.Detalle[..500];
                }
            }
            // Se guarda versión por versión: si otra instancia ya la indexó (clave duplicada), se omite sin perder el resto.
            db.Contenidos.Add(c);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: "23505" })
            {
                db.Entry(c).State = EntityState.Detached;
                log.LogDebug("La versión {Version} ya la indexó otra instancia.", v.Id);
            }
        }
        return pendientes.Count;
    }

    /// <summary>
    /// Vuelve a encolar lo que no se pudo reconocer por falta de herramientas que ahora sí están (imágenes sin Tesseract,
    /// PDF escaneados sin Poppler): se borra su registro de contenido y el indexador lo procesa de nuevo.
    /// </summary>
    public async Task<int> ReintentarSinOcrAsync(CancellationToken ct)
    {
        if (_tesseract is null) return 0;
        await using var alcance = fabrica.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
        var q = db.Contenidos.Where(c => c.Estado == EstadoExtraccion.SinTexto && c.Detalle != null
            && (c.Detalle.StartsWith("Tesseract no está disponible") || (_pdftoppm != null && c.Metodo == "pdf" && c.Detalle.StartsWith("PDF sin capa de texto"))));
        var n = db.Database.IsRelational() ? await q.ExecuteDeleteAsync(ct) : 0;
        if (n > 0) log.LogInformation("{N} documentos vuelven a la cola de OCR.", n);
        return n;
    }

    /// <summary>Vuelve a indexar según el estado (o todo): útil tras cambiar los niveles indexados o instalar herramientas.</summary>
    public async Task<int> ReindexarAsync(EstadoExtraccion? estado, CancellationToken ct)
    {
        await using var alcance = fabrica.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
        var q = db.Contenidos.AsQueryable();
        if (estado is not null) q = q.Where(c => c.Estado == estado);
        return db.Database.IsRelational() ? await q.ExecuteDeleteAsync(ct) : 0;
    }

    internal static string? BuscarHerramienta(string? configurado, string nombre, string? rutaWindows)
    {
        if (!string.IsNullOrWhiteSpace(configurado)) return File.Exists(configurado) ? configurado : null;
        var archivo = OperatingSystem.IsWindows() ? nombre + ".exe" : nombre;
        var rutas = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).AsEnumerable();
        if (rutaWindows is not null) rutas = rutas.Append(rutaWindows);
        return rutas.Where(r => r.Length > 0).Select(r => Path.Combine(r, archivo)).FirstOrDefault(File.Exists);
    }
}
