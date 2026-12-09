using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Sgdi.Infraestructura.Oficina;

namespace Sgdi.Pruebas;

/// <summary>Un oficio real de Word se convierte en plantilla: se conserva el diseño y se reconocen sus datos.</summary>
public class PruebasModeloOficio
{
    private static Paragraph P(string texto, bool negrita = false, JustificationValues? alineado = null)
    {
        var p = new Paragraph();
        if (alineado is { } a) p.AppendChild(new ParagraphProperties(new Justification { Val = a }));
        var r = new Run();
        if (negrita) r.AppendChild(new RunProperties(new Bold()));
        r.AppendChild(new Text(texto) { Space = SpaceProcessingModeValues.Preserve });
        p.AppendChild(r);
        return p;
    }

    /// <summary>Etiqueta en negrita y valor normal, como suelen venir «De:» o «Asunto:».</summary>
    private static Paragraph Etiqueta(string etiqueta, string valor, bool conTab = false)
    {
        var p = new Paragraph(new Run(new RunProperties(new Bold()), new Text(etiqueta) { Space = SpaceProcessingModeValues.Preserve }));
        if (conTab) p.AppendChild(new Run(new TabChar()));
        p.AppendChild(new Run(new Text(valor) { Space = SpaceProcessingModeValues.Preserve }));
        return p;
    }

    private static byte[] Docx(params OpenXmlElement[] cuerpo)
    {
        using var ms = new MemoryStream();
        using (var d = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = d.AddMainDocumentPart();
            var header = main.AddNewPart<HeaderPart>();
            header.Header = new Header(P("INSTITUTO DE PRUEBA · Unidad de Tecnologías de Información"));
            var rid = main.GetIdOfPart(header);
            var body = new Body(cuerpo);
            body.AppendChild(new SectionProperties(new HeaderReference { Type = HeaderFooterValues.Default, Id = rid },
                new PageMargin { Top = 1800, Bottom = 1440, Left = 1701, Right = 1701 }));
            main.Document = new Document(body);
        }
        return ms.ToArray();
    }

    private static Table Membrete() => new(new TableRow(new TableCell(P("Instituto de Prueba", true)), new TableCell(P("Tel. 2507-1000"))));

    private static (List<string> Parrafos, string Encabezado, int Tablas, int Margen) Leer(byte[] docx)
    {
        using var ms = new MemoryStream(docx);
        using var d = WordprocessingDocument.Open(ms, false);
        var body = d.MainDocumentPart!.Document.Body!;
        var parrafos = body.Elements<Paragraph>().Select(ModeloOficio.TextoDe).ToList();
        var enc = d.MainDocumentPart.HeaderParts.First().Header.InnerText;
        return (parrafos, enc, body.Elements<Table>().Count(), body.Descendants<PageMargin>().First().Top!.Value);
    }

    [Fact]
    public void Un_oficio_real_queda_como_plantilla_con_su_membrete_y_sus_datos_como_variables()
    {
        var modelo = Docx(
            Membrete(),
            P("UTI-0456-2026", true, JustificationValues.Right),
            P("San José, 3 de noviembre de 2026", alineado: JustificationValues.Right),
            P(""),
            P("Señora"), P("María López Arias"), P("Directora Ejecutiva"), P("Presente"),
            P(""),
            Etiqueta("Asunto: ", "Solicitud de información del sistema"),
            P(""),
            P("Estimada señora:"),
            P("Reciba un cordial saludo. Por este medio le solicito la información del sistema.", alineado: JustificationValues.Both),
            P("Quedo atento a su respuesta.", alineado: JustificationValues.Both),
            P(""),
            P("Atentamente,"),
            P(""), P(""),
            P("Juan Pérez Rojas", true), P("Jefe, Unidad de Tecnologías de Información"),
            P(""),
            P("C.c. Archivo"));

        var r = ModeloOficio.Convertir(modelo);
        var (parrafos, encabezado, tablas, margen) = Leer(r.Docx);

        // El diseño se conserva: encabezado, tabla del membrete y márgenes.
        Assert.Contains("INSTITUTO DE PRUEBA", encabezado);
        Assert.Equal(1, tablas);
        Assert.Equal(1800, margen);
        // Datos reconocidos.
        Assert.Contains("{{consecutivo}}", parrafos);
        Assert.Contains("San José, {{fecha}}", parrafos);
        Assert.Contains("{{destinatario}}", parrafos);
        Assert.Contains("Presente", parrafos);
        Assert.Contains("Asunto: {{asunto}}", parrafos);
        Assert.Contains("Estimada señora:", parrafos);
        Assert.Contains("{{cuerpo}}", parrafos);
        Assert.Contains("Atentamente,", parrafos);
        Assert.Contains("{{bloque_firma}}", parrafos);
        Assert.Contains("C.c. Archivo", parrafos);
        // Lo que era del oficio de ejemplo ya no está.
        Assert.DoesNotContain(parrafos, p => p.Contains("María López") || p.Contains("Reciba un cordial") || p.Contains("Juan Pérez") || p.Contains("UTI-0456"));
        Assert.True(r.TieneCuerpo);
        Assert.Equal(["consecutivo", "fecha", "destinatario", "asunto", "cuerpo", "bloque_firma"],
            r.Elementos.Where(e => e.Variable.Length > 0).Select(e => e.Variable).OrderBy(v => Orden(v)).ToList());
        Assert.Contains(r.Elementos, e => e.Variable == "destinatario" && e.Original.Contains("María López Arias"));
    }

    private static readonly string[] OrdenVariables = ["consecutivo", "fecha", "remitente", "destinatario", "asunto", "cuerpo", "bloque_firma"];

    private static int Orden(string v) => Array.IndexOf(OrdenVariables, v);

    [Fact]
    public void Con_etiquetas_De_y_Para_se_conserva_la_etiqueta_y_su_tabulacion()
    {
        var modelo = Docx(
            Etiqueta("DE:", "Juan Pérez Rojas", conTab: true), P("Jefe de TI"),
            Etiqueta("PARA:", "María López Arias", conTab: true),
            Etiqueta("ASUNTO:", "Informe mensual", conTab: true),
            P("Fecha: 3 de noviembre de 2026"),
            P(""),
            P("Le remito el informe del mes."),
            P("Saludos cordiales,"),
            P("Juan Pérez Rojas"));

        var r = ModeloOficio.Convertir(modelo);
        using var ms = new MemoryStream(r.Docx);
        using var d = WordprocessingDocument.Open(ms, false);
        var parrafos = d.MainDocumentPart!.Document.Body!.Elements<Paragraph>().ToList();
        var de = parrafos.First(p => ModeloOficio.TextoDe(p).Contains("{{remitente}}"));
        Assert.Equal("DE: {{remitente}}", ModeloOficio.TextoDe(de));
        Assert.Single(de.Descendants<TabChar>());
        // La etiqueta sigue en negrita y la variable no.
        Assert.NotNull(de.Elements<Run>().First().RunProperties?.Bold);
        var textos = parrafos.Select(ModeloOficio.TextoDe).ToList();
        Assert.DoesNotContain("Jefe de TI", textos);
        Assert.Contains("PARA: {{destinatario}}", textos);
        Assert.Contains("ASUNTO: {{asunto}}", textos);
        Assert.Contains("Fecha: {{fecha}}", textos);
        Assert.Contains("{{cuerpo}}", textos);
        Assert.Contains("{{bloque_firma}}", textos);
    }

    [Fact]
    public void Sin_texto_que_reconocer_no_hay_cuerpo()
    {
        var r = ModeloOficio.Convertir(Docx(P("Solo un título")));
        Assert.False(r.TieneCuerpo);
    }
}
