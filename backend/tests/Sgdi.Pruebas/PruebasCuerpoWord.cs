using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using DocumentFormat.OpenXml.Wordprocessing;
using Sgdi.Api.Funciones;
using Sgdi.Infraestructura.Oficina;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace Sgdi.Pruebas;

/// <summary>Cuerpo trabajado en Word de escritorio y su montaje en la plantilla del tipo documental.</summary>
public sealed class PruebasCuerpoWord
{
    /// <summary>Plantilla con membrete, pie, {{cuerpo}} en Times 12 justificado y el bloque de firma.</summary>
    private static byte[] Plantilla()
    {
        using var ms = new MemoryStream();
        using (var d = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = d.AddMainDocumentPart();
            main.AddNewPart<StyleDefinitionsPart>().Styles = new Styles(
                new Style(new StyleName { Val = "Normal" }) { Type = StyleValues.Paragraph, StyleId = "Normal", Default = true });
            var h = main.AddNewPart<HeaderPart>();
            h.Header = new Header(new Paragraph(new Run(new Text("MEMBRETE EMPRESA"))));
            var f = main.AddNewPart<FooterPart>();
            f.Footer = new Footer(new Paragraph(new Run(new Text("Pie: dirección y teléfono"))));
            main.Document = new Document(new Body(
                new Paragraph(new Run(new Text("Asunto: {{asunto}}"))),
                new Paragraph(
                    new ParagraphProperties(new SpacingBetweenLines { After = "240", Line = "360", LineRule = LineSpacingRuleValues.Auto },
                        new Indentation { FirstLine = "567" }, new Justification { Val = JustificationValues.Both }),
                    new Run(new RunProperties(new RunFonts { Ascii = "Times New Roman", HighAnsi = "Times New Roman" }, new FontSize { Val = "24" }), new Text("{{cuerpo}}"))),
                new Paragraph(new Run(new Text("{{bloque_firma}}"))),
                new SectionProperties(
                    new HeaderReference { Type = HeaderFooterValues.Default, Id = main.GetIdOfPart(h) },
                    new FooterReference { Type = HeaderFooterValues.Default, Id = main.GetIdOfPart(f) },
                    new PageSize { Width = 12240U, Height = 15840U },
                    new PageMargin { Top = 1440, Bottom = 1440, Left = 1701U, Right = 1701U, Header = 708U, Footer = 708U })));
            main.Document.Save();
        }
        return ms.ToArray();
    }

    private const string Png1x1 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    /// <summary>Cuerpo como lo dejaría Word: otra fuente, título, lista, tabla, imagen, nota al pie, cambios y un salto de sección.</summary>
    private static byte[] CuerpoDeWord()
    {
        using var ms = new MemoryStream();
        using (var d = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = d.AddMainDocumentPart();
            main.AddNewPart<StyleDefinitionsPart>().Styles = new Styles(
                new Style(new StyleName { Val = "Normal" }) { Type = StyleValues.Paragraph, StyleId = "Normal", Default = true },
                new Style(new StyleName { Val = "heading 1" }, new BasedOn { Val = "Normal" },
                    new StyleRunProperties(new RunFonts { Ascii = "Comic Sans MS" }, new Bold(), new FontSize { Val = "32" })) { Type = StyleValues.Paragraph, StyleId = "Heading1" });
            main.AddNewPart<NumberingDefinitionsPart>().Numbering = new Numbering(
                new AbstractNum(new Nsid { Val = "12345678" },
                    new Level(new StartNumberingValue { Val = 1 }, new NumberingFormat { Val = NumberFormatValues.Decimal }, new LevelText { Val = "%1." },
                        new PreviousParagraphProperties(new Indentation { Left = "720", Hanging = "360" })) { LevelIndex = 0 }) { AbstractNumberId = 0 },
                new NumberingInstance(new AbstractNumId { Val = 0 }) { NumberID = 1 });
            var fp = main.AddNewPart<FootnotesPart>();
            fp.Footnotes = new Footnotes(
                new Footnote(new Paragraph(new Run(new SeparatorMark()))) { Type = FootnoteEndnoteValues.Separator, Id = -1 },
                new Footnote(new Paragraph(new Run(new ContinuationSeparatorMark()))) { Type = FootnoteEndnoteValues.ContinuationSeparator, Id = 0 },
                new Footnote(new Paragraph(new Run(new Text("Fuente de la nota")))) { Id = 1 });
            var img = main.AddImagePart(ImagePartType.Png);
            img.FeedData(new MemoryStream(Convert.FromBase64String(Png1x1)));
            var rid = main.GetIdOfPart(img);
            var enlace = main.AddHyperlinkRelationship(new Uri("https://ifam.go.cr"), true);

            Run Arial(string t, bool negrita = false)
            {
                var rp = new RunProperties(new RunFonts { Ascii = "Arial", HighAnsi = "Arial" });
                if (negrita) rp.Append(new Bold());
                rp.Append(new FontSize { Val = "40" });
                return new Run(rp, new Text(t) { Space = SpaceProcessingModeValues.Preserve });
            }

            main.Document = new Document(new Body(
                new Paragraph(new ParagraphProperties(new ParagraphStyleId { Val = "Heading1" }), new Run(new Text("Antecedentes"))),
                new Paragraph(Arial("Texto con fuente ajena ", true), new Run(new FootnoteReference { Id = 1 })),
                new Paragraph(new InsertedRun(new Run(new Text("texto agregado"))) { Id = "1", Author = "x" },
                    new DeletedRun(new Run(new DeletedText("texto borrado"))) { Id = "2", Author = "x" },
                    new CommentRangeStart { Id = "5" }, new Run(new Text("comentado")), new CommentRangeEnd { Id = "5" }),
                new Paragraph(new ParagraphProperties(new NumberingProperties(new NumberingLevelReference { Val = 0 }, new NumberingId { Val = 1 })), new Run(new Text("Primer punto"))),
                new Paragraph(new ParagraphProperties(new SectionProperties(new PageSize { Width = 15840U, Height = 12240U, Orient = PageOrientationValues.Landscape })),
                    new Hyperlink(new Run(new Text("sitio del IFAM"))) { Id = enlace.Id }),
                new Table(new TableProperties(new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct }), new TableGrid(new GridColumn { Width = "4000" }),
                    new TableRow(new TableCell(new Paragraph(Arial("celda"))))),
                new Paragraph(new Run(new Drawing(new DW.Inline(
                    new DW.Extent { Cx = 9525, Cy = 9525 }, new DW.DocProperties { Id = 1U, Name = "img" },
                    new A.Graphic(new A.GraphicData(new PIC.Picture(
                        new PIC.NonVisualPictureProperties(new PIC.NonVisualDrawingProperties { Id = 0U, Name = "img.png" }, new PIC.NonVisualPictureDrawingProperties()),
                        new PIC.BlipFill(new A.Blip { Embed = rid }, new A.Stretch(new A.FillRectangle())),
                        new PIC.ShapeProperties(new A.Transform2D(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = 9525, Cy = 9525 }),
                            new A.PresetGeometry { Preset = A.ShapeTypeValues.Rectangle }))) { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))))),
                new SectionProperties(new PageSize { Width = 11906U, Height = 16838U })));
            main.Document.Save();
        }
        return ms.ToArray();
    }

    private static void SinErroresDeEsquema(byte[] docx)
    {
        using var ms = new MemoryStream(docx);
        using var d = WordprocessingDocument.Open(ms, false);
        var errores = new OpenXmlValidator(FileFormatVersions.Office2019).Validate(d).Select(e => $"{e.Path?.XPath}: {e.Description}").ToList();
        Assert.True(errores.Count == 0, string.Join("\n", errores));
    }

    private static T Leer<T>(byte[] docx, Func<WordprocessingDocument, T> f)
    {
        using var ms = new MemoryStream(docx);
        using var d = WordprocessingDocument.Open(ms, false);
        return f(d);
    }

    [Fact]
    public void Base_lleva_solo_el_cuerpo_con_la_pagina_de_la_plantilla()
    {
        var docx = CuerpoWord.Base(Plantilla(), "<p>Hola <b>mundo</b></p><ul><li>uno</li></ul>");
        SinErroresDeEsquema(docx);
        Leer(docx, d =>
        {
            var main = d.MainDocumentPart!;
            Assert.Empty(main.HeaderParts);
            Assert.Empty(main.FooterParts);
            var texto = main.Document.Body!.InnerText;
            Assert.Contains("Hola mundo", texto);
            Assert.Contains("uno", texto);
            Assert.DoesNotContain("{{", texto);
            Assert.DoesNotContain("Asunto", texto);
            var sect = main.Document.Body!.Elements<SectionProperties>().Single();
            Assert.Equal(1701U, sect.GetFirstChild<PageMargin>()!.Left!.Value);
            Assert.Empty(sect.Elements<HeaderReference>());
            // El texto corre con la fuente de la plantilla.
            Assert.Contains(main.Document.Body!.Descendants<RunFonts>(), f => f.Ascii?.Value == "Times New Roman");
            return 0;
        });
    }

    [Fact]
    public void Insertar_monta_el_cuerpo_con_la_tipografia_de_la_plantilla_y_conserva_el_resto()
    {
        var docx = CuerpoWord.Insertar(Plantilla(), CuerpoDeWord());
        SinErroresDeEsquema(docx);
        Leer(docx, d =>
        {
            var main = d.MainDocumentPart!;
            var body = main.Document.Body!;
            var texto = body.InnerText;
            // Membrete y pie de la plantilla intactos; el cuerpo entre el asunto y la firma.
            Assert.Single(main.HeaderParts);
            Assert.Single(main.FooterParts);
            Assert.True(texto.IndexOf("Asunto", StringComparison.Ordinal) < texto.IndexOf("Antecedentes", StringComparison.Ordinal));
            Assert.True(texto.IndexOf("celda", StringComparison.Ordinal) < texto.IndexOf("{{bloque_firma}}", StringComparison.Ordinal));
            Assert.DoesNotContain("{{cuerpo}}", texto);
            // Control de cambios aceptado y comentarios fuera.
            Assert.Contains("texto agregado", texto);
            Assert.DoesNotContain("texto borrado", texto);
            Assert.Empty(body.Descendants<CommentRangeStart>());
            Assert.Empty(body.Descendants<InsertedRun>());
            // Tipografía institucional: nada de Arial ni de 20 pt; el texto normal en Times 12.
            Assert.DoesNotContain(body.Descendants<RunFonts>(), f => f.Ascii?.Value == "Arial");
            Assert.DoesNotContain(body.Descendants<FontSize>(), s => s.Val?.Value == "40");
            var ajena = body.Descendants<Run>().First(r => r.InnerText.StartsWith("Texto con fuente ajena"));
            Assert.Equal("Times New Roman", ajena.RunProperties!.RunFonts!.Ascii!.Value);
            Assert.Equal("24", ajena.RunProperties!.FontSize!.Val!.Value);
            Assert.NotNull(ajena.RunProperties!.Bold);
            // El párrafo normal toma el formato del párrafo {{cuerpo}}.
            var p = ajena.Ancestors<Paragraph>().First();
            Assert.Equal(JustificationValues.Both, p.ParagraphProperties!.Justification!.Val!.Value);
            // El título conserva su estilo (copiado sin su fuente) y no recibe el tamaño del texto.
            var estilo = main.StyleDefinitionsPart!.Styles!.Elements<Style>().Single(s => s.StyleId == "Heading1");
            Assert.Empty(estilo.Descendants<RunFonts>());
            var titulo = body.Descendants<Paragraph>().First(x => x.InnerText == "Antecedentes");
            Assert.Null(titulo.Descendants<Run>().First().RunProperties!.FontSize);
            // Lista: la numeración se copió y la referencia apunta a ella.
            var num = body.Descendants<NumberingId>().Single().Val!.Value;
            Assert.Contains(main.NumberingDefinitionsPart!.Numbering!.Elements<NumberingInstance>(), n => n.NumberID!.Value == num);
            // Imagen y enlace con relaciones válidas en el documento final.
            var blip = body.Descendants<A.Blip>().Single();
            Assert.IsType<ImagePart>(main.GetPartById(blip.Embed!.Value!));
            var h = body.Descendants<Hyperlink>().Single();
            Assert.Equal("https://ifam.go.cr/", main.HyperlinkRelationships.Single(r => r.Id == h.Id).Uri.ToString());
            // Nota al pie copiada; la página es la de la plantilla (sin la sección horizontal del cuerpo).
            var refe = body.Descendants<FootnoteReference>().Single();
            Assert.Contains(main.FootnotesPart!.Footnotes!.Elements<Footnote>(), f => f.Id!.Value == refe.Id!.Value && f.InnerText == "Fuente de la nota");
            Assert.Single(body.Descendants<SectionProperties>());
            Assert.Equal(12240U, body.Elements<SectionProperties>().Single().GetFirstChild<PageSize>()!.Width!.Value);
            return 0;
        });
    }

    [Fact]
    public void Ida_y_vuelta_desde_el_cuerpo_del_navegador()
    {
        var plantilla = Plantilla();
        var docx = CuerpoWord.Insertar(plantilla, CuerpoWord.Base(plantilla, "<p>Primer párrafo</p><ol><li>uno</li><li>dos</li></ol><table><tr><td>a</td><td>b</td></tr></table>"));
        SinErroresDeEsquema(docx);
        var texto = Leer(docx, d => d.MainDocumentPart!.Document.Body!.InnerText);
        Assert.Contains("Primer párrafo", texto);
        Assert.Contains("dos", texto);
        Assert.Contains("MEMBRETE", Leer(docx, d => d.MainDocumentPart!.HeaderParts.Single().Header!.InnerText));
        Assert.Contains("{{bloque_firma}}", texto);
    }

    [Fact]
    public void Insertar_un_cuerpo_vacio_deja_un_parrafo()
    {
        var plantilla = Plantilla();
        var docx = CuerpoWord.Insertar(plantilla, CuerpoWord.Base(plantilla, ""));
        SinErroresDeEsquema(docx);
        Assert.DoesNotContain("{{cuerpo}}", Leer(docx, d => d.MainDocumentPart!.Document.Body!.InnerText));
    }

    [Theory]
    [InlineData("Oficio de respuesta: Municipalidad de San José", "Cuerpo-Oficio-de-respuesta-Municipalidad-de-San-Jose.docx")]
    [InlineData("   ", "Cuerpo.docx")]
    [InlineData("Año 2026 / ñandú", "Cuerpo-Ano-2026-nandu.docx")]
    public void Nombre_del_archivo_es_seguro_en_la_direccion(string titulo, string esperado)
        => Assert.Equal(esperado, CuerpoWordApi.NombreArchivo(titulo));
}
