using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Sgdi.Infraestructura.Oficina;

/// <summary>Datos del membrete y del encabezado para crear un .docx nuevo desde texto.</summary>
public sealed record EncabezadoWord(string Empresa, string? Lema, string TipoDocumental, string ColorPrimario);

/// <summary>
/// Operaciones sobre documentos de Word (.docx) con Open XML: variables {{nombre}} (aunque Word las parta en varios
/// tramos con formato distinto), bloque de firma, texto plano y creación desde el cuerpo de texto de un borrador.
/// </summary>
public static partial class DocumentoWord
{
    public const string TipoContenido = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    public const string VariableFirma = "bloque_firma";

    [GeneratedRegex(@"\{\{\s*([a-zA-Z_]+)\s*\}\}")]
    private static partial Regex Variable();

    /// <summary>¿Es un .docx de Word válido (no una plantilla .dotx ni un documento con macros)?</summary>
    public static bool EsDocx(byte[] datos)
    {
        if (datos.Length < 4 || datos[0] != 'P' || datos[1] != 'K') return false;
        try
        {
            using var ms = new MemoryStream(datos, writable: false);
            using var d = WordprocessingDocument.Open(ms, false);
            return d.DocumentType == WordprocessingDocumentType.Document && d.MainDocumentPart?.Document?.Body is not null;
        }
        catch (Exception ex) when (ex is OpenXmlPackageException or InvalidDataException or IOException or FormatException or System.Xml.XmlException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Partes con texto visible: cuerpo, encabezados y pies de página.</summary>
    private static IEnumerable<OpenXmlPartRootElement> Raices(WordprocessingDocument d)
    {
        var main = d.MainDocumentPart!;
        yield return main.Document;
        foreach (var h in main.HeaderParts) if (h.Header is not null) yield return h.Header;
        foreach (var f in main.FooterParts) if (f.Footer is not null) yield return f.Footer;
    }

    /// <summary>Tramos de texto que pertenecen directamente al párrafo (no a un cuadro de texto anidado).</summary>
    private static List<Text> Tramos(Paragraph p) => p.Descendants<Text>().Where(t => t.Ancestors<Paragraph>().FirstOrDefault() == p).ToList();

    private static string TextoParrafo(Paragraph p)
    {
        var sb = new StringBuilder();
        foreach (var e in p.Descendants().Where(e => e.Ancestors<Paragraph>().FirstOrDefault() == p))
        {
            switch (e)
            {
                case Text t: sb.Append(t.Text); break;
                case TabChar: sb.Append('\t'); break;
                case Break: sb.Append('\n'); break;
            }
        }
        return sb.ToString();
    }

    /// <summary>Texto plano del cuerpo (un párrafo por línea): para buscar, validar y detectar variables pendientes.</summary>
    public static string Texto(byte[] docx)
    {
        using var ms = new MemoryStream(docx, writable: false);
        using var d = WordprocessingDocument.Open(ms, false);
        var body = d.MainDocumentPart?.Document?.Body;
        if (body is null) return "";
        return string.Join("\n", body.Descendants<Paragraph>().Where(p => !p.Ancestors<Paragraph>().Any()).Select(TextoParrafo)).Trim();
    }

    /// <summary>Variables {{...}} que aparecen en el cuerpo, encabezados o pies (sin repetir).</summary>
    public static IReadOnlyList<string> Variables(byte[] docx)
    {
        using var ms = new MemoryStream(docx, writable: false);
        using var d = WordprocessingDocument.Open(ms, false);
        var r = new List<string>();
        foreach (var raiz in Raices(d))
            foreach (var p in raiz.Descendants<Paragraph>())
                foreach (Match m in Variable().Matches(string.Concat(Tramos(p).Select(t => t.Text))))
                    if (!r.Contains(m.Groups[1].Value)) r.Add(m.Groups[1].Value);
        return r;
    }

    private static byte[] Modificar(byte[] docx, Action<WordprocessingDocument> accion)
    {
        using var ms = new MemoryStream();
        ms.Write(docx);
        ms.Position = 0;
        using (var d = WordprocessingDocument.Open(ms, true)) accion(d);
        return ms.ToArray();
    }

    /// <summary>Reemplaza las variables conocidas conservando el formato del primer tramo; las desconocidas quedan igual.</summary>
    public static byte[] Aplicar(byte[] docx, IReadOnlyDictionary<string, string?> valores) => Modificar(docx, d =>
    {
        foreach (var raiz in Raices(d))
        {
            foreach (var p in raiz.Descendants<Paragraph>().ToList())
            {
                var tramos = Tramos(p);
                if (tramos.Count == 0) continue;
                var completo = string.Concat(tramos.Select(t => t.Text));
                var coincidencias = Variable().Matches(completo).Cast<Match>()
                    .Where(m => valores.TryGetValue(m.Groups[1].Value.ToLowerInvariant(), out var v) && v is not null).ToList();
                // De atrás hacia adelante: las posiciones de las anteriores no cambian.
                for (var i = coincidencias.Count - 1; i >= 0; i--)
                {
                    var m = coincidencias[i];
                    Reemplazar(tramos, m.Index, m.Length, valores[m.Groups[1].Value.ToLowerInvariant()]!);
                }
            }
            raiz.Save();
        }
    });

    private static void Reemplazar(List<Text> tramos, int inicio, int largo, string valor)
    {
        // Ubica el tramo donde empieza y el tramo donde termina la variable.
        int pos = 0, iIni = -1, oIni = 0, iFin = -1, oFin = 0;
        for (var i = 0; i < tramos.Count; i++)
        {
            var n = tramos[i].Text.Length;
            if (iIni < 0 && inicio < pos + n) { iIni = i; oIni = inicio - pos; }
            if (inicio + largo <= pos + n) { iFin = i; oFin = inicio + largo - pos; break; }
            pos += n;
        }
        if (iIni < 0 || iFin < 0) return;
        var prefijo = tramos[iIni].Text[..oIni];
        var sufijo = tramos[iFin].Text[oFin..];
        for (var i = iIni + 1; i <= iFin; i++) { tramos[i].Text = ""; }
        var lineas = valor.Replace("\r\n", "\n").Split('\n');
        var t = tramos[iIni];
        if (iIni == iFin) { t.Text = prefijo + lineas[0] + (lineas.Length == 1 ? sufijo : ""); }
        else { t.Text = prefijo + lineas[0]; tramos[iFin].Text = sufijo; tramos[iFin].Space = SpaceProcessingModeValues.Preserve; }
        t.Space = SpaceProcessingModeValues.Preserve;
        // Varias líneas: saltos de línea dentro del mismo tramo (conservan su formato).
        OpenXmlElement ultimo = t;
        for (var k = 1; k < lineas.Length; k++)
        {
            var br = new Break();
            ultimo.InsertAfterSelf(br);
            var nt = new Text(lineas[k] + (k == lineas.Length - 1 && iIni == iFin ? sufijo : "")) { Space = SpaceProcessingModeValues.Preserve };
            br.InsertAfterSelf(nt);
            ultimo = nt;
        }
    }

    /// <summary>
    /// Pone el bloque de firma donde la plantilla tenga {{bloque_firma}}; si no lo tiene, al final del cuerpo.
    /// La primera línea va en negrita (el nombre de quien firma).
    /// </summary>
    public static byte[] ConFirma(byte[] docx, IReadOnlyList<string> lineas) => Modificar(docx, d =>
    {
        var body = d.MainDocumentPart!.Document.Body!;
        var marca = body.Descendants<Paragraph>().FirstOrDefault(p => Variable().Matches(TextoParrafo(p)).Any(m => m.Groups[1].Value.Equals(VariableFirma, StringComparison.OrdinalIgnoreCase)));
        var nuevos = lineas.Select((l, i) =>
        {
            var p = new Paragraph(new Run(new Text(l) { Space = SpaceProcessingModeValues.Preserve }));
            if (marca?.ParagraphProperties is { } pp) p.PrependChild((ParagraphProperties)pp.CloneNode(true));
            else p.PrependChild(new ParagraphProperties(new SpacingBetweenLines { After = "0" }));
            if (i == 0) p.GetFirstChild<Run>()!.PrependChild(new RunProperties(new Bold()));
            return p;
        }).ToList();
        if (marca is not null)
        {
            OpenXmlElement ancla = marca;
            foreach (var p in nuevos) { ancla.InsertAfterSelf(p); ancla = p; }
            marca.Remove();
        }
        else
        {
            var sect = body.Elements<SectionProperties>().LastOrDefault();
            var espacio = new Paragraph();
            if (sect is not null) sect.InsertBeforeSelf(espacio); else body.Append(espacio);
            foreach (var p in nuevos) { if (sect is not null) sect.InsertBeforeSelf(p); else body.Append(p); }
        }
        d.MainDocumentPart.Document.Save();
    });

    /// <summary>
    /// Crea un .docx a partir del cuerpo de texto de un borrador (línea en blanco = párrafo; «- » = viñeta; **negrita**),
    /// con membrete, encabezado con variables y numeración de páginas. Se edita después en el editor de oficina.
    /// Con <paramref name="fondo"/> (la plantilla tiene una hoja membretada de fondo) no lleva membrete ni pie propios y el
    /// texto queda dentro de los márgenes del fondo.
    /// </summary>
    public static byte[] DesdeTexto(EncabezadoWord e, string cuerpo, Produccion.MargenesPagina? fondo = null)
    {
        using var ms = new MemoryStream();
        using (var d = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = d.AddMainDocumentPart();
            Estilos(main);
            var color = e.ColorPrimario.TrimStart('#');
            if (color.Length != 6 || !color.All(Uri.IsHexDigit)) color = "1E4FD8";

            HeaderPart? header = null;
            FooterPart? footer = null;
            if (fondo is null)
            {
                header = main.AddNewPart<HeaderPart>();
                header.Header = new Header(
                    Parrafo(e.Empresa, JustificationValues.Center, negrita: true, tam: 28, color: color),
                    e.Lema is { Length: > 0 } lema ? Parrafo(lema, JustificationValues.Center, tam: 18, color: "666666") : new Paragraph());
                footer = main.AddNewPart<FooterPart>();
                footer.Footer = new Footer(new Paragraph(
                    new ParagraphProperties(new Justification { Val = JustificationValues.Center }),
                    Corrido("Página ", 16), Campo("PAGE"), Corrido(" de ", 16), Campo("NUMPAGES")));
            }

            // Como el PDF de siempre: tipo, consecutivo y fecha a la derecha; «Para» y «Asunto» si el cuerpo no los trae.
            // Las líneas «Para:» o «Asunto:» que queden sin dato se quitan al emitir (QuitarLineasVacias).
            var usadas = VariablesTexto(cuerpo);
            var body = new Body();
            body.Append(Parrafo(e.TipoDocumental.ToUpperInvariant(), JustificationValues.Right, negrita: true, tam: 18, color: "6B7280"));
            if (!usadas.Contains("consecutivo")) body.Append(Parrafo("{{consecutivo}}", JustificationValues.Right, negrita: true));
            if (!usadas.Contains("fecha") && !usadas.Contains("fecha_emision")) body.Append(Parrafo("{{fecha_emision}}", JustificationValues.Right, tam: 18));
            body.Append(new Paragraph());
            // Remitente, destinatario y asunto: siempre presentes (si el cuerpo no los trae, se agregan aquí).
            var sinRemitente = !usadas.Contains("remitente") && !usadas.Contains("autor");
            if (sinRemitente) body.Append(ConEtiqueta("De: ", "{{remitente}}"));
            if (!usadas.Contains("destinatario")) body.Append(ConEtiqueta("Para: ", "{{destinatario}}"));
            if (!usadas.Contains("asunto")) body.Append(ConEtiqueta("Asunto: ", "{{asunto}}"));
            if (sinRemitente || !usadas.Contains("destinatario") || !usadas.Contains("asunto")) body.Append(new Paragraph());
            foreach (var bloque in Regex.Split(cuerpo.Replace("\r\n", "\n").Trim(), @"\n\s*\n"))
            {
                if (string.IsNullOrWhiteSpace(bloque)) continue;
                var lineas = bloque.Split('\n');
                if (lineas.All(l => l.TrimStart().StartsWith("- ")))
                {
                    foreach (var l in lineas) body.Append(Vineta(l.TrimStart()[2..]));
                    continue;
                }
                // Un párrafo corrido se justifica; un bloque de varias líneas (PARA/DE/FECHA, direcciones) va a la
                // izquierda, porque Word estira las líneas que terminan en salto de línea dentro de un párrafo justificado.
                var p = new Paragraph(new ParagraphProperties(new Justification { Val = lineas.Length > 1 ? JustificationValues.Left : JustificationValues.Both }));
                for (var i = 0; i < lineas.Length; i++)
                {
                    if (i > 0) p.Append(new Run(new Break()));
                    foreach (var r in ConNegritas(lineas[i])) p.Append(r);
                }
                body.Append(p);
            }
            body.Append(new Paragraph());
            body.Append(Parrafo("{{" + VariableFirma + "}}", JustificationValues.Left));
            var seccion = new SectionProperties();
            if (header is not null) seccion.Append(new HeaderReference { Type = HeaderFooterValues.Default, Id = main.GetIdOfPart(header) });
            if (footer is not null) seccion.Append(new FooterReference { Type = HeaderFooterValues.Default, Id = main.GetIdOfPart(footer) });
            seccion.Append(new PageSize { Width = 12240U, Height = 15840U });
            if (fondo is null) seccion.Append(new PageMargin { Top = 1440, Bottom = 1440, Left = 1440U, Right = 1440U, Header = 708U, Footer = 708U });
            else
            {
                var (sup, der, inf, izq) = fondo.Twips();
                seccion.Append(new PageMargin { Top = sup, Bottom = inf, Left = izq, Right = der, Header = 708U, Footer = 708U });
            }
            body.Append(seccion);
            main.Document = new Document(body);
            main.Document.Save();
        }
        return ms.ToArray();
    }

    private static HashSet<string> VariablesTexto(string texto)
        => Variable().Matches(texto).Select(m => m.Groups[1].Value.ToLowerInvariant()).ToHashSet();

    /// <summary>
    /// Quita los párrafos que son solo una etiqueta y una variable sin dato (p. ej. «Para: {{destinatario}}» cuando el
    /// borrador no tiene destinatario), para que el documento no quede con líneas vacías ni variables pendientes.
    /// </summary>
    public static byte[] QuitarLineasVacias(byte[] docx, IEnumerable<string> variablesVacias)
    {
        var vacias = variablesVacias.Select(v => v.ToLowerInvariant()).ToHashSet();
        if (vacias.Count == 0) return docx;
        return Modificar(docx, d =>
        {
            var body = d.MainDocumentPart!.Document.Body!;
            foreach (var p in body.Descendants<Paragraph>().ToList())
            {
                var m = LineaEtiqueta().Match(TextoParrafo(p).Trim());
                if (m.Success && vacias.Contains(m.Groups[1].Value.ToLowerInvariant())) p.Remove();
            }
            d.MainDocumentPart.Document.Save();
        });
    }

    [GeneratedRegex(@"^[\p{L} ]{1,30}:\s*\{\{\s*([a-zA-Z_]+)\s*\}\}$")]
    private static partial Regex LineaEtiqueta();

    private static void Estilos(MainDocumentPart main)
    {
        var estilos = main.AddNewPart<StyleDefinitionsPart>();
        estilos.Styles = new Styles(
            new DocDefaults(
                new RunPropertiesDefault(new RunPropertiesBaseStyle(
                    new RunFonts { Ascii = "Arial", HighAnsi = "Arial", ComplexScript = "Arial", EastAsia = "Arial" },
                    new FontSize { Val = "22" }, new FontSizeComplexScript { Val = "22" }, new Languages { Val = "es-CR" })),
                new ParagraphPropertiesDefault(new ParagraphPropertiesBaseStyle(new SpacingBetweenLines { After = "160", Line = "276", LineRule = LineSpacingRuleValues.Auto }))),
            new Style(new StyleName { Val = "Normal" }, new PrimaryStyle()) { Type = StyleValues.Paragraph, StyleId = "Normal", Default = true });
        estilos.Styles.Save();
    }

    private static Run Corrido(string texto, int tam, bool negrita = false, string? color = null)
    {
        var rp = new RunProperties();
        if (negrita) rp.Append(new Bold());
        if (color is not null) rp.Append(new Color { Val = color });
        rp.Append(new FontSize { Val = tam.ToString() });
        return new Run(rp, new Text(texto) { Space = SpaceProcessingModeValues.Preserve });
    }

    private static SimpleField Campo(string instruccion) => new(Corrido("1", 16)) { Instruction = $" {instruccion} " };

    private static Paragraph Parrafo(string texto, JustificationValues alineacion, bool negrita = false, int tam = 22, string? color = null)
        => new(new ParagraphProperties(new Justification { Val = alineacion }), Corrido(texto, tam, negrita, color));

    private static Paragraph ConEtiqueta(string etiqueta, string valor)
        => new(new ParagraphProperties(new SpacingBetweenLines { After = "60" }), Corrido(etiqueta, 22, negrita: true), Corrido(valor, 22));

    private static Paragraph Vineta(string texto)
    {
        var p = new Paragraph(new ParagraphProperties(new Indentation { Left = "720", Hanging = "360" }, new SpacingBetweenLines { After = "60" }));
        p.Append(new Run(new Text("•") { Space = SpaceProcessingModeValues.Preserve }), new Run(new TabChar()));
        foreach (var r in ConNegritas(texto)) p.Append(r);
        return p;
    }

    /// <summary>Parte el texto en tramos normales y en negrita según los **...**.</summary>
    private static IEnumerable<Run> ConNegritas(string linea)
    {
        var partes = linea.Split("**");
        for (var i = 0; i < partes.Length; i++)
        {
            if (partes[i].Length == 0) continue;
            // Un ** sin cerrar se deja como texto.
            var negrita = i % 2 == 1 && i < partes.Length - 1;
            var texto = i % 2 == 1 && !negrita ? "**" + partes[i] : partes[i];
            var r = new Run(new Text(texto) { Space = SpaceProcessingModeValues.Preserve });
            if (negrita) r.PrependChild(new RunProperties(new Bold()));
            yield return r;
        }
    }
}
