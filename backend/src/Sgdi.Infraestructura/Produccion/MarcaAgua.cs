using PdfSharp.Drawing;
using PdfSharp.Pdf.IO;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Sgdi.Infraestructura.Produccion;

/// <summary>Cuándo se marcan las descargas: nunca, solo los documentos confidenciales o restringidos, o todos.</summary>
public static class PoliticaMarcaAgua
{
    public const string Ninguna = "Ninguna";
    public const string Confidenciales = "Confidenciales";
    public const string Todas = "Todas";
}

/// <summary>
/// Marca de agua en las copias descargadas de un PDF: un texto en diagonal y un pie con quién la descargó, cuándo y
/// desde dónde, para disuadir y rastrear filtraciones. El texto lo dibuja QuestPDF en una página aparte (con sus fuentes)
/// y PDFsharp la estampa como formulario encima de cada página: no hace falta ninguna fuente en el servidor. Un PDF con
/// firma digital no se marca (se invalidaría la firma) y queda la nota en la bitácora.
/// </summary>
public static class MarcaAgua
{
    /// <summary>¿Lleva firma digital incrustada? (diccionario de firma con /ByteRange).</summary>
    public static bool Firmado(ReadOnlySpan<byte> pdf) => pdf.IndexOf("/ByteRange"u8) >= 0;

    /// <summary>Devuelve el PDF con la marca, o null si no es un PDF que se pueda marcar (firmado, cifrado o dañado).</summary>
    public static byte[]? Aplicar(byte[] pdf, string principal, string pie)
    {
        if (pdf.Length < 5 || !pdf.AsSpan(0, 5).SequenceEqual("%PDF-"u8) || Firmado(pdf)) return null;
        try
        {
            using var entrada = new MemoryStream(pdf, writable: false);
            using var doc = PdfReader.Open(entrada, PdfDocumentOpenMode.Modify);
            var cache = new Dictionary<(int, int), XPdfForm>();
            foreach (var pagina in doc.Pages)
            {
                var (ancho, alto) = ((double)pagina.Width.Point, (double)pagina.Height.Point);
                var clave = ((int)Math.Round(ancho), (int)Math.Round(alto));
                if (!cache.TryGetValue(clave, out var forma))
                    cache[clave] = forma = XPdfForm.FromStream(new MemoryStream(Capa(ancho, alto, principal, pie)));
                using var g = XGraphics.FromPdfPage(pagina, XGraphicsPdfPageOptions.Append);
                g.DrawImage(forma, 0, 0, ancho, alto);
            }
            using var salida = new MemoryStream();
            doc.Save(salida, closeStream: false);
            return salida.ToArray();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>Página transparente con el texto en diagonal y el pie de rastreo.</summary>
    private static byte[] Capa(double ancho, double alto, string principal, string pie)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var diagonal = (float)(Math.Atan2(alto, ancho) * 180 / Math.PI);
        return Document.Create(d => d.Page(p =>
        {
            p.Size((float)ancho, (float)alto, Unit.Point);
            p.Margin(0);
            p.PageColor(Colors.Transparent);
            p.Content().Layers(l =>
            {
                l.PrimaryLayer().AlignCenter().AlignMiddle().Rotate(-diagonal)
                    .Text(principal).FontSize((float)Math.Clamp(ancho / 12, 18, 64)).Bold().FontColor("#33B42318");
                l.Layer().AlignBottom().PaddingBottom(10).PaddingHorizontal(18).AlignCenter()
                    .Text(pie).FontSize(7).FontColor("#99555555");
            });
        })).GeneratePdf();
    }
}
