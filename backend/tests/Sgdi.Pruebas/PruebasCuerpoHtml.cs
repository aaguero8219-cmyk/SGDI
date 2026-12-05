using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using DocumentFormat.OpenXml.Wordprocessing;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Produccion;
using Sgdi.Infraestructura.Oficina;

namespace Sgdi.Pruebas;

public sealed class PruebasCuerpoHtml
{
    private static readonly EncabezadoWord Encabezado = new("Empresa Demo", "Gestión documental", "Oficio", "#1e4fd8");

    /// <summary>Plantilla con encabezado, pie y el párrafo {{cuerpo}} en Times 12, justificado y con sangría de primera línea.</summary>
    private static byte[] Plantilla()
    {
        using var ms = new MemoryStream();
        using (var d = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = d.AddMainDocumentPart();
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

    private static void SinErroresDeEsquema(byte[] docx)
    {
        using var ms = new MemoryStream(docx);
        using var d = WordprocessingDocument.Open(ms, false);
        var errores = new OpenXmlValidator(FileFormatVersions.Office2019).Validate(d).Select(e => $"{e.Path?.XPath}: {e.Description}").ToList();
        Assert.True(errores.Count == 0, string.Join("\n", errores));
    }

    [Fact]
    public void Depurar_quita_lo_peligroso_y_conserva_el_formato()
    {
        var html = CuerpoHtml.Depurar("""
            <p style="text-align:center;position:fixed" onclick="x()">Hola <b>mundo</b><script>alert(1)</script></p>
            <a href="javascript:alert(1)">malo</a> <a href="https://ejemplo.cr">bueno</a>
            <img src="https://rastreo.cr/x.png"><img src="data:image/png;base64,AAAA" onerror="x()">
            <font color="red" size="5">grande</font><o:p></o:p><style>p{}</style>
            """);
        Assert.DoesNotContain("script", html);
        Assert.DoesNotContain("onclick", html);
        Assert.DoesNotContain("onerror", html);
        Assert.DoesNotContain("javascript", html);
        Assert.DoesNotContain("position", html);
        Assert.DoesNotContain("rastreo", html);
        Assert.Contains("<p style=\"text-align:center\">", html);
        Assert.Contains("<b>mundo</b>", html);
        Assert.Contains("href=\"https://ejemplo.cr/\"", html);
        Assert.Contains("<a>malo</a>", html);
        Assert.Contains("<img src=\"data:image/png;base64,AAAA\">", html);
        Assert.Contains("color:#FF0000;font-size:18pt", html);
    }

    [Fact]
    public void Inserta_el_cuerpo_en_su_lugar_con_el_formato_de_la_plantilla()
    {
        var html = """
            <h2>Antecedentes</h2>
            <p>Texto <b>en negrita</b>, <i>cursiva</i>, <u>subrayado</u> y <span style="color:#c00000">rojo</span>.</p>
            <p style="text-align:center">Centrado</p>
            <ol><li>Primero</li><li>Segundo<ul><li>Anidado</li></ul></li></ol>
            <table><thead><tr><th>Columna A</th><th>Columna B</th></tr></thead><tbody><tr><td colspan="2">Celda unida</td></tr></tbody></table>
            <p>Con imagen: <img src="data:image/png;base64,PNG"></p>
            <hr class="salto-pagina"><p style="margin-left:40px">Sangría</p>
            """.Replace("PNG", Png1x1);
        var r = CuerpoHtml.Insertar(Plantilla(), html);
        SinErroresDeEsquema(r);

        using var ms = new MemoryStream(r);
        using var d = WordprocessingDocument.Open(ms, false);
        var main = d.MainDocumentPart!;
        var body = main.Document.Body!;
        var texto = DocumentoWord.Texto(r);
        Assert.DoesNotContain("{{cuerpo}}", texto);
        // El encabezado, el pie y lo que rodea al cuerpo quedan igual.
        Assert.Equal("MEMBRETE EMPRESA", main.HeaderParts.Single().Header.InnerText);
        Assert.Equal("Pie: dirección y teléfono", main.FooterParts.Single().Footer.InnerText);
        Assert.StartsWith("Asunto: {{asunto}}\nAntecedentes\nTexto en negrita, cursiva, subrayado y rojo.\nCentrado", texto);
        Assert.EndsWith("Sangría\n{{bloque_firma}}", texto);

        // Cada párrafo parte del formato del párrafo {{cuerpo}}: fuente, tamaño y espaciado de la plantilla.
        var parrafo = body.Elements<Paragraph>().First(p => p.InnerText.StartsWith("Texto "));
        Assert.Equal("360", parrafo.ParagraphProperties!.SpacingBetweenLines!.Line!.Value);
        Assert.Equal(JustificationValues.Both, parrafo.ParagraphProperties.Justification!.Val!.Value);
        Assert.All(parrafo.Elements<Run>(), run => Assert.Equal("Times New Roman", run.RunProperties!.RunFonts!.Ascii!.Value));
        Assert.NotNull(parrafo.Elements<Run>().First(x => x.InnerText == "en negrita").RunProperties!.Bold);
        Assert.Equal("C00000", parrafo.Elements<Run>().First(x => x.InnerText == "rojo").RunProperties!.Color!.Val!.Value);
        // Encima, lo que marcó la persona.
        Assert.Equal(JustificationValues.Center, body.Elements<Paragraph>().First(p => p.InnerText == "Centrado").ParagraphProperties!.Justification!.Val!.Value);
        var titulo = body.Elements<Paragraph>().First(p => p.InnerText == "Antecedentes");
        Assert.Equal("28", titulo.Elements<Run>().First().RunProperties!.FontSize!.Val!.Value);
        // Listas con numeración propia, anidadas en el nivel siguiente.
        var primero = body.Elements<Paragraph>().First(p => p.InnerText == "Primero").ParagraphProperties!.NumberingProperties!;
        var anidado = body.Elements<Paragraph>().First(p => p.InnerText == "Anidado").ParagraphProperties!.NumberingProperties!;
        Assert.Equal(0, primero.NumberingLevelReference!.Val!.Value);
        Assert.Equal(1, anidado.NumberingLevelReference!.Val!.Value);
        Assert.NotEqual(primero.NumberingId!.Val!.Value, anidado.NumberingId!.Val!.Value);
        // Tabla con encabezado y celda unida; imagen incrustada; salto de página; sangría.
        var tabla = body.Elements<Table>().Single();
        Assert.Equal(2, tabla.Elements<TableRow>().Count());
        Assert.Equal(2, tabla.Descendants<GridSpan>().Single().Val!.Value);
        Assert.Single(main.ImageParts);
        Assert.Single(body.Descendants<Break>(), b => b.Type?.Value == BreakValues.Page);
        var sangria = body.Elements<Paragraph>().First(p => p.InnerText == "Sangría").ParagraphProperties!.Indentation!;
        Assert.Equal("600", sangria.Left!.Value);
        Assert.Equal("567", sangria.FirstLine!.Value);
    }

    [Fact]
    public void Sin_marca_el_cuerpo_va_antes_de_la_firma_y_vacio_deja_un_parrafo()
    {
        var sinMarca = DocumentoWord.Aplicar(Plantilla(), new Dictionary<string, string?> { ["cuerpo"] = "" });
        var r = CuerpoHtml.Insertar(sinMarca, "<p>Uno</p>");
        Assert.Contains("Uno\n{{bloque_firma}}", DocumentoWord.Texto(r));
        SinErroresDeEsquema(CuerpoHtml.Insertar(Plantilla(), ""));
    }

    [Fact]
    public void Texto_plano_para_buscar_y_validar()
    {
        Assert.Equal("Hola mundo\n• uno\n• dos\nA\tB", CuerpoHtml.Texto("<p>Hola <b>mundo</b></p><ul><li>uno</li><li>dos</li></ul><table><tr><td>A</td><td>B</td></tr></table>"));
        Assert.Equal("", CuerpoHtml.Texto("<p><br></p>"));
    }

    [Fact]
    public void Plantilla_de_formulario_por_defecto_quita_datos_vacios_y_arma_el_documento()
    {
        List<CampoPlantilla> campos = [new("referencia", "Referencia", "Texto", true), new("plazo", "Plazo", "Fecha", false)];
        var docx = DocumentoWord.DesdeTexto(Encabezado, RedaccionFormulario.CuerpoBase(campos));
        Assert.Contains("cuerpo", DocumentoWord.Variables(docx));
        docx = DocumentoWord.QuitarLineasVacias(docx, ["plazo"]);
        docx = DocumentoWord.Aplicar(docx, new Dictionary<string, string?> { ["referencia"] = "REF-12" });
        docx = CuerpoHtml.Insertar(docx, "<p>Le informo <b>lo siguiente</b>.</p>");
        var texto = DocumentoWord.Texto(docx);
        Assert.Contains("Referencia: REF-12", texto);
        Assert.DoesNotContain("Plazo", texto);
        Assert.Contains("Le informo lo siguiente.", texto);
        SinErroresDeEsquema(docx);
    }

    [Fact]
    public void Valida_la_definicion_y_los_valores_de_los_datos()
    {
        Assert.Null(RedaccionFormulario.ValidarDefinicion([new("oficio_ref", "Referencia", "Texto", true)]));
        Assert.NotNull(RedaccionFormulario.ValidarDefinicion([new("Malo-1", "X", "Texto", false)]));
        Assert.NotNull(RedaccionFormulario.ValidarDefinicion([new("asunto", "Asunto", "Texto", false)]));
        Assert.NotNull(RedaccionFormulario.ValidarDefinicion([new("tipo", "Tipo", "Lista", false, Opciones: ["Solo una"])]));
        List<CampoPlantilla> defs = [new("plazo", "Plazo", "Fecha", true), new("monto", "Monto", "Numero", false), new("via", "Vía", "Lista", false, Opciones: ["A", "B"])];
        var (v, e) = RedaccionFormulario.ValidarValores(defs, new Dictionary<string, string?> { ["plazo"] = "2026-12-31", ["monto"] = "1500.5", ["via"] = "B", ["intruso"] = "x" });
        Assert.Null(e);
        Assert.False(v.ContainsKey("intruso"));
        Assert.Equal("31 de diciembre de 2026", RedaccionFormulario.Visible(defs[0], v["plazo"]!));
        Assert.NotNull(RedaccionFormulario.ValidarValores(defs, new Dictionary<string, string?> { ["via"] = "C" }).Error);
        Assert.Equal(["Plazo", "Cuerpo del documento"], RedaccionFormulario.Faltantes(defs, new Dictionary<string, string?>(), ""));
        Assert.NotNull(RedaccionFormulario.ValidarEnvio(null, [new("Ana", "ana@ejemplo.cr")], "CON"));
        Assert.NotNull(RedaccionFormulario.ValidarEnvio(null, [new("Ana", "no-es-correo")], "INT"));
        Assert.Null(RedaccionFormulario.ValidarEnvio([new(Guid.NewGuid(), null, "Tramite", null)], [new("Ana", "ana@ejemplo.cr")], "INT"));
    }
}
