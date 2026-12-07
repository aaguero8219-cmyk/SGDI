using System.Globalization;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace Sgdi.Infraestructura.Produccion;

/// <summary>Área del texto sobre el fondo, en centímetros.</summary>
public sealed record MargenesPagina(double Superior, double Derecho, double Inferior, double Izquierdo)
{
    /// <summary>Lo usual en una hoja membretada: más espacio arriba y abajo para el encabezado y el pie.</summary>
    public static readonly MargenesPagina Predeterminados = new(4, 2.5, 3, 2.5);

    public const double Maximo = 12;

    public bool Validos => new[] { Superior, Derecho, Inferior, Izquierdo }.All(m => m is >= 0 and <= Maximo) && Superior + Inferior < 24 && Derecho + Izquierdo < 18;

    public override string ToString() => string.Join(';', new[] { Superior, Derecho, Inferior, Izquierdo }.Select(m => Math.Round(m, 2).ToString(CultureInfo.InvariantCulture)));

    public static MargenesPagina? Leer(string? texto)
    {
        var p = texto?.Split(';');
        if (p is not { Length: 4 }) return null;
        var v = new double[4];
        for (var i = 0; i < 4; i++) if (!double.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return null;
        return new(v[0], v[1], v[2], v[3]);
    }

    /// <summary>En vigésimos de punto (twips), como los usa Word.</summary>
    public (int Superior, uint Derecho, int Inferior, uint Izquierdo) Twips()
        => ((int)Math.Round(Superior * 566.93), (uint)Math.Round(Derecho * 566.93), (int)Math.Round(Inferior * 566.93), (uint)Math.Round(Izquierdo * 566.93));
}

/// <summary>
/// Fondo del documento: una hoja membretada (logotipo, encabezado, pie, marca institucional) que se pone detrás del texto
/// en cada página del PDF. La primera página del fondo va en la primera hoja; si el fondo trae una segunda página, esa va
/// en las demás hojas (membrete reducido). Se estampa antes de la firma digital, así la firma cubre el documento completo.
/// </summary>
public static class FondoDocumento
{
    /// <summary>Páginas del PDF, o 0 si no es un PDF que se pueda usar (dañado o cifrado).</summary>
    public static int Paginas(byte[] pdf)
    {
        if (pdf.Length < 5 || !pdf.AsSpan(0, 5).SequenceEqual("%PDF-"u8)) return 0;
        try
        {
            using var ms = new MemoryStream(pdf, writable: false);
            using var doc = PdfReader.Open(ms, PdfDocumentOpenMode.Import);
            return doc.PageCount;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return 0;
        }
    }

    /// <summary>Se queda con las dos primeras páginas (primera hoja y demás hojas).</summary>
    public static byte[] Recortar(byte[] pdf)
    {
        using var ms = new MemoryStream(pdf, writable: false);
        using var origen = PdfReader.Open(ms, PdfDocumentOpenMode.Import);
        if (origen.PageCount <= 2) return pdf;
        using var nuevo = new PdfDocument();
        for (var i = 0; i < 2; i++) nuevo.AddPage(origen.Pages[i]);
        using var salida = new MemoryStream();
        nuevo.Save(salida, closeStream: false);
        return salida.ToArray();
    }

    /// <summary>Pone el fondo detrás del contenido de cada página (escalado al tamaño de la página).</summary>
    public static byte[] Aplicar(byte[] pdf, byte[] fondo)
    {
        using var entrada = new MemoryStream(pdf, writable: false);
        using var doc = PdfReader.Open(entrada, PdfDocumentOpenMode.Modify);
        using var forma = XPdfForm.FromStream(new MemoryStream(fondo, writable: false));
        var paginasFondo = forma.PageCount;
        for (var i = 0; i < doc.PageCount; i++)
        {
            var pagina = doc.Pages[i];
            forma.PageNumber = i == 0 || paginasFondo < 2 ? 1 : 2;
            using var g = XGraphics.FromPdfPage(pagina, XGraphicsPdfPageOptions.Prepend);
            g.DrawImage(forma, 0, 0, pagina.Width.Point, pagina.Height.Point);
        }
        using var salida = new MemoryStream();
        doc.Save(salida, closeStream: false);
        return salida.ToArray();
    }

    /// <summary>Márgenes de la primera sección del Word: el área donde debe ir el texto.</summary>
    public static MargenesPagina? MargenesDeWord(byte[] docx)
    {
        try
        {
            using var ms = new MemoryStream(docx, writable: false);
            using var d = WordprocessingDocument.Open(ms, false);
            var m = d.MainDocumentPart?.Document?.Body?.Descendants<SectionProperties>().LastOrDefault()?.GetFirstChild<PageMargin>();
            if (m is null) return null;
            static double Cm(double? twips) => Math.Round(Math.Abs(twips ?? 0) / 566.93, 2);
            var r = new MargenesPagina(Cm(m.Top?.Value), Cm(m.Right?.Value), Cm(m.Bottom?.Value), Cm(m.Left?.Value));
            return r.Validos ? r : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }
}
