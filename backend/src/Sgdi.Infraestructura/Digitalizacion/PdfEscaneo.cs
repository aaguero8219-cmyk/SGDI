using System.Diagnostics;
using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;


namespace Sgdi.Infraestructura.Digitalizacion;

/// <summary>Armado, división y reconocimiento de texto de los PDF que salen de un escaneo.</summary>
public static class PdfEscaneo
{
    /// <summary>Un PDF con una imagen por página, del tamaño real del papel según la resolución del escaneo.</summary>
    public static byte[] DesdeImagenes(IReadOnlyList<(string Ruta, int? Dpi)> paginas)
    {
        using var doc = new PdfDocument();
        doc.Info.Creator = "SGDI · digitalización";
        foreach (var (ruta, dpiPagina) in paginas)
        {
            using var img = XImage.FromFile(ruta);
            var dpi = dpiPagina is >= 50 and <= 1200 ? dpiPagina.Value : img.HorizontalResolution is >= 50 and <= 1200 ? img.HorizontalResolution : 200;
            var pagina = doc.AddPage();
            pagina.Width = XUnit.FromPoint(img.PixelWidth * 72.0 / dpi);
            pagina.Height = XUnit.FromPoint(img.PixelHeight * 72.0 / dpi);
            using var g = XGraphics.FromPdfPage(pagina);
            g.DrawImage(img, 0, 0, pagina.Width.Point, pagina.Height.Point);
        }
        using var ms = new MemoryStream();
        doc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>Parte el PDF en tramos de páginas (1-based, inclusivos). Un único tramo que cubre todo devuelve el original.</summary>
    public static List<byte[]> Dividir(byte[] pdf, IReadOnlyList<(int Desde, int Hasta)> tramos)
    {
        using var origen = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import);
        if (tramos.Count == 1 && tramos[0].Desde == 1 && tramos[0].Hasta == origen.PageCount) return [pdf];
        var partes = new List<byte[]>(tramos.Count);
        foreach (var (desde, hasta) in tramos)
        {
            using var d = new PdfDocument();
            d.Info.Creator = "SGDI · digitalización";
            for (var p = desde; p <= hasta; p++) d.AddPage(origen.Pages[p - 1]);
            using var ms = new MemoryStream();
            d.Save(ms);
            partes.Add(ms.ToArray());
        }
        return partes;
    }

    /// <summary>Texto de cada página (vacío si la página no tiene capa de texto).</summary>
    public static List<string> TextoPorPagina(byte[] pdf, int maxPorPagina = 4000)
    {
        using var d = UglyToad.PdfPig.PdfDocument.Open(pdf);
        return d.GetPages().Select(p => Normalizar(p.Text, maxPorPagina)).ToList();
    }

    public static int Paginas(byte[] pdf)
    {
        using var d = UglyToad.PdfPig.PdfDocument.Open(pdf);
        return d.NumberOfPages;
    }

    internal static string Normalizar(string? t, int max)
    {
        if (string.IsNullOrWhiteSpace(t)) return "";
        var limpio = string.Join(' ', t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return limpio.Length <= max ? limpio : limpio[..max];
    }

    /// <summary>
    /// Reconoce las imágenes con Tesseract en una sola pasada y devuelve un PDF con capa de texto (las imágenes JPEG se
    /// incrustan tal cual) y el texto de cada página. Null si Tesseract falla.
    /// </summary>
    public static async Task<(byte[] Pdf, List<string> Textos)?> OcrBuscableAsync(string tesseract, IReadOnlyList<string> imagenes, int? dpi, string carpeta, CancellationToken ct)
    {
        var lista = Path.Combine(carpeta, "ocr-lista.txt");
        await File.WriteAllLinesAsync(lista, imagenes, new UTF8Encoding(false), ct);
        var salida = Path.Combine(carpeta, "ocr-salida");
        var args = new List<string> { lista, salida, "-l", "spa+eng" };
        if (dpi is >= 70 and <= 1200) { args.Add("--dpi"); args.Add(dpi.Value.ToString()); }
        args.AddRange(["pdf", "txt"]);
        var (ok, _) = await EjecutarAsync(tesseract, args, TimeSpan.FromSeconds(Math.Clamp(imagenes.Count * 30, 120, 3600)), ct);
        if (!ok || !File.Exists(salida + ".pdf")) return null;
        var pdf = await File.ReadAllBytesAsync(salida + ".pdf", ct);
        // Tesseract separa las páginas del .txt con un salto de página (\f).
        var textos = File.Exists(salida + ".txt")
            ? (await File.ReadAllTextAsync(salida + ".txt", ct)).Split('\f').Select(t => Normalizar(t, 4000)).ToList()
            : [];
        while (textos.Count < imagenes.Count) textos.Add("");
        return (pdf, textos.Take(imagenes.Count).ToList());
    }

    /// <summary>Texto de una imagen con Tesseract (para un PDF escaneado sin capa de texto).</summary>
    public static async Task<string> OcrImagenAsync(string tesseract, string imagen, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(tesseract) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var a in new[] { imagen, "stdout", "-l", "spa+eng" }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(TimeSpan.FromMinutes(2));
        var texto = p.StandardOutput.ReadToEndAsync(limite.Token);
        _ = p.StandardError.ReadToEndAsync(limite.Token);
        await p.WaitForExitAsync(limite.Token);
        return p.ExitCode == 0 ? Normalizar(await texto, 4000) : "";
    }

    /// <summary>Imágenes de las páginas con pdftoppm (Poppler): «prefijo-N.jpg», ordenadas por número de página.</summary>
    public static async Task<List<string>> RenderizarAsync(string pdftoppm, string pdf, string prefijo, int hasta, IReadOnlyList<string> opciones, CancellationToken ct)
    {
        var args = new List<string>(opciones) { "-jpeg", "-f", "1", "-l", hasta.ToString(), pdf, prefijo };
        var (ok, _) = await EjecutarAsync(pdftoppm, args, TimeSpan.FromMinutes(10), ct);
        if (!ok) return [];
        var dir = Path.GetDirectoryName(prefijo)!;
        var nombre = Path.GetFileName(prefijo);
        return Directory.GetFiles(dir, nombre + "-*.jpg")
            .Select(f => (Ruta: f, N: int.TryParse(Path.GetFileNameWithoutExtension(f)[(nombre.Length + 1)..], out var n) ? n : int.MaxValue))
            .OrderBy(x => x.N).Select(x => x.Ruta).ToList();
    }

    private static async Task<(bool Ok, string Error)> EjecutarAsync(string exe, IReadOnlyList<string> args, TimeSpan limite, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(limite);
        var err = p.StandardError.ReadToEndAsync(cts.Token);
        _ = p.StandardOutput.ReadToEndAsync(cts.Token);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try { p.Kill(true); } catch (InvalidOperationException) { }
            return (false, "Se agotó el tiempo.");
        }
        return (p.ExitCode == 0, await err);
    }
}
