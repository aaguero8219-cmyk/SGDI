using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>
/// El acta como documento de Word (.docx), con el mismo texto, membrete, folio y firmas que el PDF, para que la Secretaría la
/// depure en el editor mientras es borrador. La marca de borrador no va en el Word: se agrega al convertirlo a PDF.
/// </summary>
internal static class WordActa
{
    public const string MarcaBorrador = "BORRADOR — SIN APROBAR";

    // Carta con 2,5 cm a los lados y 2 cm arriba y abajo, como el PDF.
    private const int Ancho = 12240, Alto = 15840, MargenLado = 1417, MargenVertical = 1134;
    private const int AnchoTexto = Ancho - 2 * MargenLado;

    public static byte[] Generar(DatosActa d)
    {
        var color = d.Marca.Color.TrimStart('#');
        if (color.Length != 6 || !color.All(Uri.IsHexDigit)) color = "1E4FD8";
        using var ms = new MemoryStream();
        using (var w = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = w.AddMainDocumentPart();
            Estilos(main);

            var header = main.AddNewPart<HeaderPart>();
            var tab = new Tabs(new TabStop { Val = TabStopValues.Right, Position = AnchoTexto });
            header.Header = new Header(
                new Paragraph(new ParagraphProperties(tab.CloneNode(true), Espacio(0, 0)),
                    Tramo(d.Marca.Empresa, 24, negrita: true, color: color), new Run(new TabChar()), Tramo("Folio ", 18, color: "6B7280"), Campo("PAGE", 18, "6B7280")),
                new Paragraph(new ParagraphProperties(new ParagraphBorders(new BottomBorder { Val = BorderValues.Single, Size = 9, Space = 4, Color = color }),
                        tab.CloneNode(true), Espacio(0, 200)),
                    Tramo(d.Organo, 20, negrita: true)));

            var footer = main.AddNewPart<FooterPart>();
            footer.Footer = new Footer(new Paragraph(new ParagraphProperties(new Justification { Val = JustificationValues.Center }),
                Tramo($"Acta {d.CodigoOrgano}-{d.Sesion.Numero} · página ", 16, color: "9CA3AF"), Campo("PAGE", 16, "9CA3AF"),
                Tramo(" de ", 16, color: "9CA3AF"), Campo("NUMPAGES", 16, "9CA3AF")));

            var body = new Body();
            foreach (var b in DocumentosActas.TextoActa(d, conNota: false)) body.Append(Parrafos(b).ToArray());

            // Firmas: dos por fila, con la línea encima del nombre. El cierre de la sesión va en la misma página que las firmas.
            if (d.Firmantes.Count > 0)
            {
                if (body.Elements<Paragraph>().LastOrDefault()?.ParagraphProperties is { } ultimo) ultimo.KeepNext = new KeepNext();
                var tabla = new Table(new TableProperties(
                    new TableWidth { Width = AnchoTexto.ToString(), Type = TableWidthUnitValues.Dxa },
                    new TableBorders(new TopBorder { Val = BorderValues.None }, new LeftBorder { Val = BorderValues.None }, new BottomBorder { Val = BorderValues.None },
                        new RightBorder { Val = BorderValues.None }, new InsideHorizontalBorder { Val = BorderValues.None }, new InsideVerticalBorder { Val = BorderValues.None }),
                    new TableLayout { Type = TableLayoutValues.Fixed }),
                    new TableGrid(new GridColumn { Width = "4403" }, new GridColumn { Width = "600" }, new GridColumn { Width = "4403" }));
                foreach (var par in d.Firmantes.Chunk(2))
                {
                    var fila = new TableRow(new TableRowProperties(new CantSplit()));
                    fila.Append(Firma(par[0]), Celda(600, new Paragraph()), par.Length > 1 ? Firma(par[1]) : Celda(4403, new Paragraph()));
                    tabla.Append(fila);
                }
                body.Append(tabla);
            }

            body.Append(new SectionProperties(
                new HeaderReference { Type = HeaderFooterValues.Default, Id = main.GetIdOfPart(header) },
                new FooterReference { Type = HeaderFooterValues.Default, Id = main.GetIdOfPart(footer) },
                new PageSize { Width = (UInt32Value)(uint)Ancho, Height = (UInt32Value)(uint)Alto },
                new PageMargin { Top = MargenVertical, Bottom = MargenVertical, Left = (UInt32Value)(uint)MargenLado, Right = (UInt32Value)(uint)MargenLado, Header = 567U, Footer = 567U },
                // Renglones numerados de forma continua en el margen, como en el PDF (la tabla de firmas no se numera).
                new LineNumberType { CountBy = 1, Start = 1, Distance = "284", Restart = LineNumberRestartValues.Continuous }));
            main.Document = new Document(body);
            main.Document.Save();
            w.PackageProperties.Title = $"Acta {d.CodigoOrgano}-{d.Sesion.Numero}";
            w.PackageProperties.Subject = d.Organo;
            w.PackageProperties.Creator = d.Marca.Empresa;
        }
        return ms.ToArray();
    }

    /// <summary>Agrega la nota de corrección antes de las firmas (o al final si se quitó la tabla de firmas).</summary>
    public static byte[] ConNota(byte[] docx, string nota)
    {
        using var ms = new MemoryStream();
        ms.Write(docx);
        using (var w = WordprocessingDocument.Open(ms, true))
        {
            var body = w.MainDocumentPart!.Document.Body!;
            foreach (var p in Parrafos(new DocumentosActas.BloqueActa([new("Nota de corrección: ", DocumentosActas.EstiloTramo.Negrita), new(nota)], 6)))
            {
                if (body.Elements<Table>().LastOrDefault() is { } firmas) firmas.InsertBeforeSelf(p);
                else if (body.Elements<SectionProperties>().LastOrDefault() is { } sect) sect.InsertBeforeSelf(p);
                else body.Append(p);
            }
            w.MainDocumentPart.Document.Save();
        }
        return ms.ToArray();
    }

    /// <summary>Marca de borrador al inicio del texto, para el PDF que se circula a los miembros.</summary>
    public static byte[] ConMarcaBorrador(byte[] docx)
    {
        using var ms = new MemoryStream();
        ms.Write(docx);
        using (var w = WordprocessingDocument.Open(ms, true))
        {
            var body = w.MainDocumentPart!.Document.Body!;
            var marca = new Paragraph(new ParagraphProperties(Espacio(0, 120), new Justification { Val = JustificationValues.Right }),
                Tramo(MarcaBorrador, 18, negrita: true, color: "B91C1C"));
            if (body.FirstChild is { } primero) primero.InsertBeforeSelf(marca); else body.Append(marca);
            w.MainDocumentPart.Document.Save();
        }
        return ms.ToArray();
    }

    /// <summary>
    /// Un párrafo de Word por cada línea del bloque: un salto de línea dentro de un párrafo justificado estira la línea anterior.
    /// </summary>
    private static IEnumerable<Paragraph> Parrafos(DocumentosActas.BloqueActa b)
    {
        var lineas = new List<List<(string Texto, DocumentosActas.EstiloTramo Estilo)>> { new() };
        foreach (var t in b.Tramos)
        {
            var partes = t.Texto.Replace("\r\n", "\n").Split('\n');
            for (var i = 0; i < partes.Length; i++)
            {
                if (i > 0) lineas.Add([]);
                if (partes[i].Length > 0) lineas[^1].Add((partes[i], t.Estilo));
            }
        }
        var tam = (int)(b.Tamano * 2);
        // Como en el PDF, el texto va en renglones exactos y numerados: el espacio antes de un bloque es un renglón en blanco (Word también lo numera).
        if (b.Antes > 0) yield return new Paragraph(new ParagraphProperties(Espacio(0, 0)));
        for (var n = 0; n < lineas.Count; n++)
        {
            // El orden de los elementos lo fija el esquema de Word: espaciado, sangría y alineación.
            var pp = new ParagraphProperties(Espacio(0, 0));
            if (b.Sangria > 0) pp.Append(new Indentation { Left = ((int)(b.Sangria * 20)).ToString() });
            pp.Append(new Justification { Val = b.Centrado ? JustificationValues.Center : JustificationValues.Both });
            var p = new Paragraph(pp);
            foreach (var (texto, estilo) in lineas[n])
                p.Append(Tramo(texto, tam, negrita: estilo is DocumentosActas.EstiloTramo.Negrita or DocumentosActas.EstiloTramo.Seminegrita,
                    cursiva: estilo == DocumentosActas.EstiloTramo.Cursiva));
            yield return p;
        }
    }

    private static TableCell Firma(FirmanteActa f)
        => Celda(4403,
            new Paragraph(new ParagraphProperties(new KeepNext(), new ParagraphBorders(new TopBorder { Val = BorderValues.Single, Size = 6, Space = 1, Color = "111827" }), Espacio(560, 0)),
                Tramo(f.Nombre, 21, negrita: true)),
            new Paragraph(new ParagraphProperties(Espacio(0, 360)), Tramo(f.Calidad, 19, color: "6B7280")));

    private static TableCell Celda(int ancho, params Paragraph[] parrafos)
    {
        var c = new TableCell(new TableCellProperties(new TableCellWidth { Width = ancho.ToString(), Type = TableWidthUnitValues.Dxa }));
        c.Append(parrafos);
        return c;
    }

    private static SpacingBetweenLines Espacio(int antes, int despues)
        => new() { Before = antes.ToString(), After = despues.ToString() };

    private static Run Tramo(string texto, int medioPuntos, bool negrita = false, bool cursiva = false, string? color = null)
    {
        var rp = new RunProperties();
        if (negrita) rp.Append(new Bold());
        if (cursiva) rp.Append(new Italic());
        if (color is not null) rp.Append(new Color { Val = color });
        rp.Append(new FontSize { Val = medioPuntos.ToString() }, new FontSizeComplexScript { Val = medioPuntos.ToString() });
        return new Run(rp, new Text(texto) { Space = SpaceProcessingModeValues.Preserve });
    }

    private static SimpleField Campo(string instruccion, int medioPuntos, string color)
        => new(Tramo("1", medioPuntos, color: color)) { Instruction = $" {instruccion} \\* MERGEFORMAT " };

    /// <summary>Letra de 12 puntos con interlineado exacto de 23 puntos (NTN-006).</summary>
    private static void Estilos(MainDocumentPart main)
    {
        var estilos = main.AddNewPart<StyleDefinitionsPart>();
        estilos.Styles = new Styles(
            new DocDefaults(
                new RunPropertiesDefault(new RunPropertiesBaseStyle(
                    new RunFonts { Ascii = "Arial", HighAnsi = "Arial", ComplexScript = "Arial", EastAsia = "Arial" },
                    new Color { Val = "111827" }, new FontSize { Val = "24" }, new FontSizeComplexScript { Val = "24" }, new Languages { Val = "es-CR" })),
                new ParagraphPropertiesDefault(new ParagraphPropertiesBaseStyle(new SpacingBetweenLines { After = "0", Line = "460", LineRule = LineSpacingRuleValues.Exact }))),
            new Style(new StyleName { Val = "Normal" }, new PrimaryStyle()) { Type = StyleValues.Paragraph, StyleId = "Normal", Default = true },
            // Estilo que Word usa para los números de renglón: pequeños y en gris, como en el PDF.
            new Style(new StyleName { Val = "line number" }, new UIPriority { Val = 99 }, new SemiHidden(),
                new StyleRunProperties(new Color { Val = "6B7280" }, new FontSize { Val = "15" }, new FontSizeComplexScript { Val = "15" }))
            { Type = StyleValues.Character, StyleId = "LineNumber" });
        estilos.Styles.Save();
    }
}
