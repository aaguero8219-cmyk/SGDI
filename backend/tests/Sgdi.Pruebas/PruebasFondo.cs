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

    [Fact]
    public void De_un_Word_con_membrete_se_queda_solo_el_membrete()
    {
        // Un oficio anterior: encabezado con el membrete, primera página distinta y texto en el cuerpo.
        using var ms = new MemoryStream();
        using (var d = WordprocessingDocument.Create(ms, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = d.AddMainDocumentPart();
            var enc = main.AddNewPart<HeaderPart>();
            enc.Header = new Header(new Paragraph(new Run(new Text("MEMBRETE INSTITUCIONAL"))));
            var idEnc = main.GetIdOfPart(enc);
            var pie = main.AddNewPart<FooterPart>();
            pie.Footer = new Footer(new Paragraph(new Run(new Text("Dirección institucional"))),
                new Paragraph(new Run(new Text("Página ") { Space = DocumentFormat.OpenXml.SpaceProcessingModeValues.Preserve }), new SimpleField(new Run(new Text("1"))) { Instruction = " PAGE " }));
            var idPie = main.GetIdOfPart(pie);
            main.Document = new Document(new Body(
                new Paragraph(new Run(new Text("Texto del oficio anterior que no debe quedar."))),
                new Paragraph(new Run(new Text("Atentamente, alguien."))),
                new SectionProperties(new HeaderReference { Type = HeaderFooterValues.First, Id = idEnc }, new HeaderReference { Type = HeaderFooterValues.Default, Id = idEnc },
                    new FooterReference { Type = HeaderFooterValues.Default, Id = idPie },
                    new TitlePage(), new PageMargin { Top = 2835, Right = 1417, Bottom = 1701, Left = 1417 })));
        }
        var original = ms.ToArray();
        var membrete = FondoDocumento.SoloMembrete(original);

        using var r = WordprocessingDocument.Open(new MemoryStream(membrete), false);
        var cuerpo = r.MainDocumentPart!.Document!.Body!;
        Assert.DoesNotContain("oficio anterior", cuerpo.InnerText);
        Assert.DoesNotContain("Atentamente", cuerpo.InnerText);
        Assert.Contains("MEMBRETE INSTITUCIONAL", r.MainDocumentPart.HeaderParts.Single().Header!.InnerText);
        // El pie se queda, sin la numeración de páginas (quedaría fija en el fondo).
        var textoPie = r.MainDocumentPart.FooterParts.Single().Footer!.InnerText;
        Assert.Contains("Dirección institucional", textoPie);
        Assert.DoesNotContain("Página", textoPie);
        // Primera página distinta: trae un salto para que la segunda hoja lleve su propio encabezado.
        Assert.Single(cuerpo.Descendants<Break>(), b => b.Type?.Value == BreakValues.Page);
        Assert.Equal(2, cuerpo.Descendants<HeaderReference>().Count());
        // Los márgenes (el área del texto) siguen saliendo del Word original.
        Assert.Equal(new MargenesPagina(5, 2.5, 3, 2.5), FondoDocumento.MargenesDeWord(original));
    }

    [Fact]
    public void Una_imagen_de_la_hoja_membretada_sirve_de_fondo()
    {
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        Assert.True(FondoDocumento.EsImagen(png));
        Assert.False(FondoDocumento.EsImagen("%PDF-1.7"u8.ToArray()));
        var fondo = FondoDocumento.DesdeImagen(png);
        Assert.Equal(1, FondoDocumento.Paginas(fondo));
        var conFondo = FondoDocumento.Aplicar(Pdf("Texto", 1), fondo);
        using var b = PdfDocument.Open(conFondo);
        Assert.Contains("Texto 1.", b.GetPage(1).Text);
    }
}
