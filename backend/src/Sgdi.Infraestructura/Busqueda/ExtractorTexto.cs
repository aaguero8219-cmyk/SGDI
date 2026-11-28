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

public sealed record TextoExtraido(string? Texto, string Metodo, string? Detalle = null);

/// <summary>Extrae texto de los formatos habituales. El OCR usa Tesseract si está instalado.</summary>
public static partial class Extraccion
{
    public const int MaximoCaracteres = 1_000_000;

    public static async Task<TextoExtraido> ExtraerAsync(byte[] contenido, string nombreArchivo, string? rutaTesseract, bool ocr, CancellationToken ct)
    {
        var ext = Path.GetExtension(nombreArchivo).TrimStart('.').ToLowerInvariant();
        return ext switch
        {
            "pdf" => Pdf(contenido),
            "docx" or "xlsx" or "pptx" or "odt" or "ods" or "odp" => Office(contenido, ext),
            "txt" or "csv" or "xml" or "json" or "md" or "html" or "htm" or "eml" => new(Limpiar(Decodificar(contenido)), "texto"),
            "png" or "jpg" or "jpeg" or "tif" or "tiff" or "bmp" or "gif" => ocr && rutaTesseract is not null
                ? await OcrAsync(contenido, ext, rutaTesseract, ct)
                : new(null, "ocr", ocr ? "Tesseract no está disponible en el servidor." : "OCR desactivado en Parametrización."),
            _ => new(null, "ninguno", $"Formato «.{ext}» sin extractor."),
        };
    }

    private static TextoExtraido Pdf(byte[] b)
    {
        using var pdf = PdfDocument.Open(b);
        var sb = new StringBuilder();
        foreach (var p in pdf.GetPages())
        {
            sb.AppendLine(p.Text);
            if (sb.Length > MaximoCaracteres) break;
        }
        var texto = Limpiar(sb.ToString());
        return new(texto, "pdf", string.IsNullOrWhiteSpace(texto) ? $"PDF sin capa de texto ({pdf.NumberOfPages} páginas): probablemente escaneado." : null);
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
        foreach (var e in partes)
        {
            using var s = e.Open();
            var xml = XDocument.Load(s);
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
            return p.ExitCode == 0 ? new(Limpiar(await salida), "ocr") : new(null, "ocr", Recortar(await error, 300));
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
    private readonly string? _tesseract = BuscarTesseract(config["Busqueda:Tesseract"]);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (_tesseract is null) log.LogInformation("Tesseract no está disponible: las imágenes no se indexarán por OCR.");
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
                    var r = await Extraccion.ExtraerAsync(ms.ToArray(), v.NombreArchivo, _tesseract, ocr, ct);
                    c.Metodo = r.Metodo; c.Detalle = r.Detalle; c.Texto = string.IsNullOrWhiteSpace(r.Texto) ? null : r.Texto;
                    c.Caracteres = c.Texto?.Length ?? 0;
                    c.Estado = c.Texto is null ? EstadoExtraccion.SinTexto : EstadoExtraccion.Extraido;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    c.Estado = EstadoExtraccion.Error; c.Detalle = $"{ex.GetType().Name}: {ex.Message}";
                    if (c.Detalle.Length > 500) c.Detalle = c.Detalle[..500];
                }
            }
            db.Contenidos.Add(c);
        }
        await db.SaveChangesAsync(ct);
        return pendientes.Count;
    }

    private static string? BuscarTesseract(string? configurado)
    {
        if (!string.IsNullOrWhiteSpace(configurado)) return File.Exists(configurado) ? configurado : null;
        var nombre = OperatingSystem.IsWindows() ? "tesseract.exe" : "tesseract";
        var rutas = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Append(@"C:\Program Files\Tesseract-OCR");
        return rutas.Select(r => Path.Combine(r, nombre)).FirstOrDefault(File.Exists);
    }
}
