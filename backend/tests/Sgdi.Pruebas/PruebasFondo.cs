using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Sgdi.Infraestructura.Oficina;
using Sgdi.Infraestructura.Produccion;
using UglyToad.PdfPig;

namespace Sgdi.Pruebas;

/// <summary>Fondo de la plantilla: hoja membretada detrás del texto, con el área del texto que marcan sus márgenes.</summary>
public class PruebasFondo
{
    private static byte[] Pdf(string texto, int paginas, MargenesPagina? fondo = null, string? remitente = null) => GeneradorPdf.Generar(new DatosPdf("Empresa", null, "#1e4fd8", "Oficio", "OFI-1",
        "Oficio", "Destino", "Asunto", string.Join("\n\n", Enumerable.Range(1, paginas * 30).Select(i => $"{texto} {i}.")), DateTimeOffset.UtcNow, "UTC", false, [], null, remitente, fondo));

    [Fact]
    public void El_fondo_queda_detras_en_cada_pagina_y_la_segunda_hoja_usa_la_segunda_pagina()
    {
        var documento = Pdf("Párrafo del oficio", 2, MargenesPagina.Predeterminados, "Ana Rojas, Jefa, TI");
        var fondo = Pdf("MEMBRETE", 2);
        var conFondo = FondoDocumento.Aplicar(documento, fondo);
        using var a = PdfDocument.Open(documento);
        using var b = PdfDocument.Open(conFondo);
        Assert.Equal(a.NumberOfPages, b.NumberOfPages);
        Assert.True(b.NumberOfPages >= 2);
        // El texto del documento sigue y cada hoja tiene además el del fondo.
        Assert.Contains("Párrafo del oficio 1.", b.GetPage(1).Text);
        Assert.Contains("De: Ana Rojas, Jefa, TI", b.GetPage(1).Text);
        Assert.All(Enumerable.Range(1, b.NumberOfPages), n => Assert.Contains("MEMBRETE", b.GetPage(n).Text));
        // El fondo va antes que el texto en el contenido de la página (detrás).
        var letras = b.GetPage(1).Letters.Select(l => l.Value).Aggregate("", (s, l) => s + l);
        Assert.True(letras.IndexOf("MEMBRETE", StringComparison.Ordinal) < letras.IndexOf("Párrafo", StringComparison.Ordinal));
    }

    [Fact]
    public void Recorta_el_fondo_a_dos_paginas_y_rechaza_lo_que_no_es_PDF()
    {
        var fondo = Pdf("Hoja", 4);
        Assert.True(FondoDocumento.Paginas(fondo) > 2);
        Assert.Equal(2, FondoDocumento.Paginas(FondoDocumento.Recortar(fondo)));
        Assert.Equal(0, FondoDocumento.Paginas("no es un pdf"u8.ToArray()));
    }

    [Fact]
    public void Los_margenes_salen_del_Word_y_se_guardan_como_texto()
    {
        var m = new MargenesPagina(4.5, 2, 3, 2.5);
        var docx = DocumentoWord.DesdeTexto(new EncabezadoWord("Empresa", null, "Oficio", "#1e4fd8"), "{{cuerpo}}", m);
        Assert.Equal(m, FondoDocumento.MargenesDeWord(docx));
        Assert.Equal(m, MargenesPagina.Leer(m.ToString()));
        Assert.Null(MargenesPagina.Leer("1;2"));
        Assert.False(new MargenesPagina(13, 2, 2, 2).Validos);

        // Sobre el fondo, el Word no lleva membrete ni pie propios, y siempre trae remitente, destinatario y asunto.
        using var d = WordprocessingDocument.Open(new MemoryStream(docx), false);
        Assert.Empty(d.MainDocumentPart!.HeaderParts);
        var texto = DocumentoWord.Texto(docx);
        Assert.Contains("{{remitente}}", texto);
        Assert.Contains("{{destinatario}}", texto);
        Assert.Contains("{{asunto}}", texto);
        Assert.Contains("{{consecutivo}}", texto);
        Assert.NotNull(d.MainDocumentPart.Document!.Body!.Descendants<PageMargin>().Single());
    }
}
