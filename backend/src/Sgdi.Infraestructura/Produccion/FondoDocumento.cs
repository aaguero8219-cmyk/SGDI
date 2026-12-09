using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using Dw = DocumentFormat.OpenXml.Drawing.Wordprocessing;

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

    /// <summary>¿Es una imagen PNG o JPEG (por ejemplo, la hoja membretada escaneada o exportada como imagen)?</summary>
    public static bool EsImagen(byte[] datos)
        => datos.Length > 8 && (datos.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })
            || datos.AsSpan(0, 3).SequenceEqual(new byte[] { 0xFF, 0xD8, 0xFF }));

    /// <summary>La imagen de la hoja membretada como fondo: ocupa la hoja carta completa.</summary>
    public static byte[] DesdeImagen(byte[] imagen)
        => QuestPDF.Fluent.Document.Create(c => c.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(0);
            p.Content().Image(imagen).FitUnproportionally();
        })).GeneratePdf();

    /// <summary>
    /// Toma solo el membrete de un Word que ya lo trae (por ejemplo, un oficio anterior): encabezados, pies, logotipos y
    /// formas flotantes. El texto del cuerpo se quita. Si el Word tiene la primera página distinta, el resultado trae dos
    /// páginas (primera hoja y demás hojas) para que cada una lleve su encabezado.
    /// </summary>
    public static byte[] SoloMembrete(byte[] docx)
    {
        try
        {
            using var ms = new MemoryStream();
            ms.Write(docx);
            ms.Position = 0;
            using (var d = WordprocessingDocument.Open(ms, true))
            {
                var cuerpo = d.MainDocumentPart?.Document?.Body;
                if (cuerpo is null) return docx;
                // La primera sección manda en la primera hoja: sus encabezados y márgenes son los del membrete.
                var seccion = (SectionProperties?)cuerpo.Descendants<SectionProperties>().FirstOrDefault()?.CloneNode(true);
                // Logotipos, marcas de agua y formas en posición fija (no las imágenes que van dentro del texto).
                var flotantes = cuerpo.Descendants<Drawing>().Where(x => x.Descendants<Dw.Anchor>().Any())
                    .Select(x => (OpenXmlElement)x.CloneNode(true))
                    .Concat(cuerpo.Descendants<Picture>().Select(x => (OpenXmlElement)x.CloneNode(true))).ToList();
                cuerpo.RemoveAllChildren();
                var parrafo = new Paragraph();
                foreach (var f in flotantes) parrafo.AppendChild(new Run(f));
                cuerpo.AppendChild(parrafo);
                if (seccion?.GetFirstChild<TitlePage>() is { } tp && (tp.Val is null || tp.Val.Value))
                    cuerpo.AppendChild(new Paragraph(new Run(new Break { Type = BreakValues.Page })));
                if (seccion is not null) cuerpo.AppendChild(seccion);
                d.MainDocumentPart!.Document!.Save();
                // La numeración de páginas del encabezado o del pie quedaría fija en el fondo («Página 1 de 1» en todas las
                // hojas): se quita y la pone el documento.
                var partes = d.MainDocumentPart.HeaderParts.Select(h => (OpenXmlPartRootElement?)h.Header)
                    .Concat(d.MainDocumentPart.FooterParts.Select(f => (OpenXmlPartRootElement?)f.Footer)).OfType<OpenXmlPartRootElement>();
                foreach (var raiz in partes)
                {
                    var conNumero = raiz.Descendants<Paragraph>().Where(p => p.Descendants<SimpleField>().Any(f => EsNumeroPagina(f.Instruction?.Value))
                        || p.Descendants<FieldCode>().Any(f => EsNumeroPagina(f.Text))).ToList();
                    if (conNumero.Count == 0) continue;
                    // Se vacía el párrafo (no se borra: una celda de tabla necesita al menos uno).
                    foreach (var p in conNumero)
                        // Los logotipos que compartan el párrafo con el número de página se conservan.
                        foreach (var hijo in p.ChildElements.Where(x => x is not ParagraphProperties && !x.Descendants<Drawing>().Any() && !x.Descendants<Picture>().Any()).ToList()) hijo.Remove();
                    raiz.Save();
                }
            }
            return ms.ToArray();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return docx;
        }
    }

    private static bool EsNumeroPagina(string? instruccion)
        => instruccion is not null && System.Text.RegularExpressions.Regex.IsMatch(instruccion, @"\b(PAGE|NUMPAGES|SECTIONPAGES)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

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
