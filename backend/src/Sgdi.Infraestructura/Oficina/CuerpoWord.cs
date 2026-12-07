using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;

namespace Sgdi.Infraestructura.Oficina;

/// <summary>
/// Cuerpo de un documento trabajado en Word de escritorio: un .docx que solo lleva el cuerpo (con los estilos y márgenes
/// de la plantilla, sin membrete) y su montaje en la plantilla del tipo documental. La plantilla manda en página,
/// encabezado, pie, membrete, bloque de firma y tipografía (fuente y tamaño base); del cuerpo se conserva el resto del
/// formato: negrita, cursiva, colores, listas, tablas, imágenes, gráficos, notas al pie, alineación y sangrías.
/// </summary>
public static partial class CuerpoWord
{
    [System.Text.RegularExpressions.GeneratedRegex("^(heading|title|subtitle|título|titulo|ttulo|subtítulo|subtitulo|subttulo)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex Titulo();

    private const string NsRelaciones = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string NsW = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string NsW14 = "http://schemas.microsoft.com/office/word/2010/wordml";

    /// <summary>Marcas de revisión y comentarios que se quitan con todo su contenido (lo borrado no entra al documento).</summary>
    private static readonly HashSet<string> Quitar =
    [
        "del", "moveFrom", "pPrChange", "rPrChange", "sectPrChange", "tblPrChange", "tblPrExChange", "trPrChange", "tcPrChange", "tblGridChange",
        "numberingChange", "moveFromRangeStart", "moveFromRangeEnd", "moveToRangeStart", "moveToRangeEnd", "commentRangeStart", "commentRangeEnd",
        "commentReference", "customXmlInsRangeStart", "customXmlInsRangeEnd", "customXmlDelRangeStart", "customXmlDelRangeEnd",
        "customXmlMoveFromRangeStart", "customXmlMoveFromRangeEnd", "customXmlMoveToRangeStart", "customXmlMoveToRangeEnd", "altChunk",
        "permStart", "permEnd",
    ];

    /// <summary>Marcas de revisión que se aceptan: se deja su contenido.</summary>
    private static readonly HashSet<string> Aceptar = ["ins", "moveTo"];

    // ─────────────── el .docx que abre la persona ───────────────

    /// <summary>
    /// .docx con solo el cuerpo: parte de la plantilla (estilos, numeración, tamaño de página y márgenes, para que el
    /// texto se vea y corra igual que en el documento final), sin encabezado ni pie, con el cuerpo actual (HTML) adentro.
    /// </summary>
    public static byte[] Base(byte[] plantilla, string? html)
    {
        using var ms = new MemoryStream();
        ms.Write(plantilla);
        ms.Position = 0;
        using (var d = WordprocessingDocument.Open(ms, true))
        {
            var main = d.MainDocumentPart!;
            var body = main.Document.Body!;
            var marca = CuerpoHtml.BuscarMarca(body, CuerpoHtml.Variable);
            var modelo = marca?.CloneNode(true) as Paragraph
                         ?? new Paragraph(new Run(new Text("{{" + CuerpoHtml.Variable + "}}")));
            // Solo el párrafo de la marca (con su formato) y la configuración de página de la última sección.
            var seccion = body.Elements<SectionProperties>().LastOrDefault()?.CloneNode(true) as SectionProperties;
            body.RemoveAllChildren();
            modelo.RemoveAllChildren<BookmarkStart>();
            modelo.RemoveAllChildren<BookmarkEnd>();
            body.Append(modelo);
            if (seccion is not null)
            {
                seccion.RemoveAllChildren<HeaderReference>();
                seccion.RemoveAllChildren<FooterReference>();
                seccion.RemoveAllChildren<TitlePage>();
                body.Append(seccion);
            }
            main.DeleteParts(main.HeaderParts.ToList());
            main.DeleteParts(main.FooterParts.ToList());
            if (main.WordprocessingCommentsPart is { } com) main.DeletePart(com);
            main.Document.Save();
        }
        return CuerpoHtml.Insertar(ms.ToArray(), html);
    }

    // ─────────────── montaje en la plantilla ───────────────

    /// <summary>
    /// Inserta el cuerpo trabajado en Word en el lugar de {{cuerpo}} de la plantilla (si no lo tiene, antes del bloque
    /// de firma o al final). Se aceptan los cambios con control de cambios, se quitan los comentarios y los saltos de
    /// sección, y la fuente y el tamaño del texto pasan a ser los de la plantilla.
    /// </summary>
    public static byte[] Insertar(byte[] plantilla, byte[] cuerpo)
    {
        using var ms = new MemoryStream();
        ms.Write(plantilla);
        ms.Position = 0;
        using var origenMs = new MemoryStream(cuerpo, writable: false);
        using (var origen = WordprocessingDocument.Open(origenMs, false))
        using (var d = WordprocessingDocument.Open(ms, true))
        {
            var main = d.MainDocumentPart!;
            var body = main.Document.Body!;
            var marca = CuerpoHtml.BuscarMarca(body, CuerpoHtml.Variable);
            var firma = marca is null ? CuerpoHtml.BuscarMarca(body, DocumentoWord.VariableFirma) : null;
            var modelo = marca ?? firma;
            var basePp = modelo?.ParagraphProperties?.CloneNode(true) as ParagraphProperties;
            basePp?.RemoveAllChildren<NumberingProperties>();
            basePp?.RemoveAllChildren<PageBreakBefore>();
            basePp?.RemoveAllChildren<ParagraphMarkRunProperties>();
            basePp?.RemoveAllChildren<SectionProperties>();
            var baseRp = modelo?.Descendants<Run>().FirstOrDefault(r => r.Descendants<Text>().Any(t => t.Text.Contains("{{")))?.RunProperties;
            var tipografia = new Tipografia(baseRp?.GetFirstChild<RunFonts>(), baseRp?.GetFirstChild<FontSize>(), baseRp?.GetFirstChild<FontSizeComplexScript>());

            var oMain = origen.MainDocumentPart!;
            var bloques = oMain.Document.Body!.ChildElements
                .Where(e => e is not SectionProperties)
                .Select(e => e.CloneNode(true))
                .ToList();
            var mezcla = new Mezcla(main, oMain, tipografia);
            mezcla.Preparar(bloques, basePp);
            if (bloques.Count == 0 || bloques.All(b => b is Paragraph p && !p.Descendants<Text>().Any() && !p.Descendants<Drawing>().Any()))
                bloques = [new Paragraph(basePp?.CloneNode(true) ?? new ParagraphProperties())];

            if (marca is not null)
            {
                OpenXmlElement ancla = marca;
                foreach (var b in bloques) { ancla.InsertAfterSelf(b); ancla = b; }
                marca.Remove();
            }
            else if (firma is not null)
                foreach (var b in bloques) firma.InsertBeforeSelf(b);
            else
            {
                var sect = body.Elements<SectionProperties>().LastOrDefault();
                foreach (var b in bloques) { if (sect is not null) sect.InsertBeforeSelf(b); else body.Append(b); }
            }
            foreach (var celda in body.Descendants<TableCell>().Where(c => c.LastChild is Table).ToList()) celda.Append(new Paragraph());
            main.Document.Save();
        }
        return ms.ToArray();
    }

    private sealed record Tipografia(RunFonts? Fuente, FontSize? Tamano, FontSizeComplexScript? TamanoCs);

    /// <summary>Copia del contenido del cuerpo a la plantilla: estilos, numeración, imágenes, enlaces y notas.</summary>
    private sealed class Mezcla(MainDocumentPart destino, MainDocumentPart origen, Tipografia tipo)
    {
        private readonly Dictionary<string, string> relaciones = [];
        private readonly Dictionary<int, int> listas = [];
        private int siguienteMarcador = Max(destino.Document.Body!.Descendants<BookmarkStart>().Select(b => b.Id?.Value), 0) + 1000;
        private uint siguienteDibujo = (uint)Max(destino.Document.Descendants<DW.DocProperties>().Select(p => p.Id?.Value.ToString()), 0) + 1000;

        private static IEnumerable<OpenXmlElement> Todos(OpenXmlElement raiz) => raiz.Descendants().Prepend(raiz);

        private static bool Separador(FootnoteEndnoteValues? v)
            => v is { } x && (x == FootnoteEndnoteValues.Separator || x == FootnoteEndnoteValues.ContinuationSeparator);

        private static int Max(IEnumerable<string?> valores, int minimo)
            => valores.Select(v => int.TryParse(v, out var n) ? n : 0).DefaultIfEmpty(minimo).Max();

        public void Preparar(List<OpenXmlElement> bloques, ParagraphProperties? basePp)
        {
            var estilosDestino = destino.StyleDefinitionsPart?.Styles?.Elements<Style>().Select(s => s.StyleId?.Value).OfType<string>().ToHashSet() ?? [];
            var predeterminado = destino.StyleDefinitionsPart?.Styles?.Elements<Style>()
                .FirstOrDefault(s => s.Type?.Value == StyleValues.Paragraph && s.Default?.Value == true)?.StyleId?.Value;
            foreach (var b in bloques) Limpiar(b);
            var notas = CopiarNotas(bloques);
            var todo = bloques.Concat(notas).ToList();
            CopiarEstilos(todo, estilosDestino);
            foreach (var b in todo) Relaciones(b);
            foreach (var b in todo) Numeracion(b);
            foreach (var b in todo) Renumerar(b);
            foreach (var b in bloques) Formato(b, basePp, predeterminado, enNota: false);
            foreach (var n in notas) Formato(n, null, predeterminado, enNota: true);
        }

        // ── limpieza: control de cambios, comentarios, secciones, identificadores de Word ──

        private static void Limpiar(OpenXmlElement raiz)
        {
            foreach (var e in raiz.Descendants().Where(e => e.NamespaceUri == NsW && Quitar.Contains(e.LocalName)).ToList()) e.Remove();
            foreach (var e in raiz.Descendants().Where(e => e.NamespaceUri == NsW && Aceptar.Contains(e.LocalName)).ToList())
            {
                foreach (var h in e.ChildElements.ToList()) { h.Remove(); e.InsertBeforeSelf(h); }
                e.Remove();
            }
            foreach (var t in raiz.Descendants<DeletedText>().ToList()) t.Remove();
            // Los saltos de sección traerían otra página u otros márgenes: manda la plantilla.
            foreach (var s in raiz.Descendants<SectionProperties>().ToList()) s.Remove();
            foreach (var m in raiz.Descendants<BookmarkStart>().Where(m => m.Name?.Value == "_GoBack").ToList())
            {
                var id = m.Id?.Value;
                foreach (var f in raiz.Descendants<BookmarkEnd>().Where(f => f.Id?.Value == id).ToList()) f.Remove();
                m.Remove();
            }
            foreach (var e in Todos(raiz))
                foreach (var a in e.GetAttributes().Where(a => a.NamespaceUri == NsW14 && a.LocalName is "paraId" or "textId").ToList())
                    e.RemoveAttribute(a.LocalName, a.NamespaceUri);
        }

        // ── notas al pie y al final ──

        private List<OpenXmlElement> CopiarNotas(List<OpenXmlElement> bloques)
        {
            var r = new List<OpenXmlElement>();
            var refsPie = bloques.SelectMany(b => b.Descendants<FootnoteReference>()).ToList();
            if (refsPie.Count > 0 && origen.FootnotesPart?.Footnotes is { } fo)
            {
                var fp = destino.FootnotesPart;
                if (fp is null)
                {
                    fp = destino.AddNewPart<FootnotesPart>();
                    fp.Footnotes = new Footnotes(fo.Elements<Footnote>().Where(f => Separador(f.Type?.Value))
                        .Select(f => f.CloneNode(true)));
                }
                var sig = fp.Footnotes.Elements<Footnote>().Select(f => (int)(f.Id?.Value ?? 0)).DefaultIfEmpty(0).Max() + 1;
                foreach (var refe in refsPie)
                {
                    if (fo.Elements<Footnote>().FirstOrDefault(f => f.Id?.Value == refe.Id?.Value) is not { } nota) { refe.Parent?.Remove(); continue; }
                    var copia = (Footnote)nota.CloneNode(true);
                    copia.Id = sig;
                    refe.Id = sig++;
                    Limpiar(copia);
                    QuitarRelaciones(copia);
                    fp.Footnotes.Append(copia);
                    r.Add(copia);
                }
            }
            var refsFin = bloques.SelectMany(b => b.Descendants<EndnoteReference>()).ToList();
            if (refsFin.Count > 0 && origen.EndnotesPart?.Endnotes is { } eo)
            {
                var ep = destino.EndnotesPart;
                if (ep is null)
                {
                    ep = destino.AddNewPart<EndnotesPart>();
                    ep.Endnotes = new Endnotes(eo.Elements<Endnote>().Where(f => Separador(f.Type?.Value))
                        .Select(f => f.CloneNode(true)));
                }
                var sig = ep.Endnotes.Elements<Endnote>().Select(f => (int)(f.Id?.Value ?? 0)).DefaultIfEmpty(0).Max() + 1;
                foreach (var refe in refsFin)
                {
                    if (eo.Elements<Endnote>().FirstOrDefault(f => f.Id?.Value == refe.Id?.Value) is not { } nota) { refe.Parent?.Remove(); continue; }
                    var copia = (Endnote)nota.CloneNode(true);
                    copia.Id = sig;
                    refe.Id = sig++;
                    Limpiar(copia);
                    QuitarRelaciones(copia);
                    ep.Endnotes.Append(copia);
                    r.Add(copia);
                }
            }
            return r;
        }

        /// <summary>Las notas viven en su propia parte: imágenes o enlaces dentro de ellas no se copian.</summary>
        private static void QuitarRelaciones(OpenXmlElement raiz)
        {
            foreach (var dib in raiz.Descendants<Drawing>().ToList()) dib.Remove();
            foreach (var e in Todos(raiz).ToList())
                foreach (var a in e.GetAttributes().Where(a => a.NamespaceUri == NsRelaciones).ToList())
                    e.RemoveAttribute(a.LocalName, a.NamespaceUri);
        }

        // ── estilos ──

        private void CopiarEstilos(List<OpenXmlElement> elementos, HashSet<string> existentes)
        {
            var estilosOrigen = origen.StyleDefinitionsPart?.Styles;
            if (estilosOrigen is null) return;
            var usados = new Queue<string>(elementos.SelectMany(e => e.Descendants())
                .Select(e => e switch { ParagraphStyleId p => p.Val?.Value, RunStyle r => r.Val?.Value, TableStyle t => t.Val?.Value, _ => null })
                .OfType<string>().Distinct());
            var estilos = destino.StyleDefinitionsPart?.Styles;
            if (estilos is null)
            {
                var parte = destino.StyleDefinitionsPart ?? destino.AddNewPart<StyleDefinitionsPart>();
                parte.Styles = estilos = new Styles();
            }
            var vistos = new HashSet<string>();
            while (usados.TryDequeue(out var id))
            {
                if (!vistos.Add(id) || existentes.Contains(id)) continue;
                if (estilosOrigen.Elements<Style>().FirstOrDefault(s => s.StyleId?.Value == id) is not { } s) continue;
                var copia = (Style)s.CloneNode(true);
                // La familia tipográfica la pone la plantilla.
                foreach (var f in copia.Descendants<RunFonts>().ToList()) f.Remove();
                foreach (var pp in copia.Descendants<StyleParagraphProperties>()) pp.RemoveAllChildren<SectionProperties>();
                estilos.Append(copia);
                existentes.Add(id);
                elementos.Add(copia);
                foreach (var dep in new[] { copia.BasedOn?.Val?.Value, copia.LinkedStyle?.Val?.Value, copia.NextParagraphStyle?.Val?.Value }.OfType<string>())
                    usados.Enqueue(dep);
            }
        }

        // ── relaciones: imágenes, gráficos, objetos incrustados, enlaces ──

        private void Relaciones(OpenXmlElement raiz)
        {
            foreach (var e in Todos(raiz).ToList())
                foreach (var a in e.GetAttributes().Where(a => a.NamespaceUri == NsRelaciones && !string.IsNullOrEmpty(a.Value)).ToList())
                {
                    var nuevo = Relacion(a.Value!);
                    if (nuevo is null) e.RemoveAttribute(a.LocalName, a.NamespaceUri);
                    else e.SetAttribute(new OpenXmlAttribute(a.Prefix, a.LocalName, a.NamespaceUri, nuevo));
                }
        }

        private string? Relacion(string id)
        {
            if (relaciones.TryGetValue(id, out var ya)) return ya;
            string? nuevo = null;
            if (origen.Parts.FirstOrDefault(p => p.RelationshipId == id) is { OpenXmlPart: { } parte })
            {
                try { nuevo = destino.GetIdOfPart(destino.AddPart(parte)); }
                catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or OpenXmlPackageException) { nuevo = null; }
            }
            else if (origen.HyperlinkRelationships.FirstOrDefault(h => h.Id == id) is { } h)
                nuevo = destino.AddHyperlinkRelationship(h.Uri, h.IsExternal).Id;
            else if (origen.ExternalRelationships.FirstOrDefault(x => x.Id == id) is { } x)
                nuevo = destino.AddExternalRelationship(x.RelationshipType, x.Uri).Id;
            if (nuevo is not null) relaciones[id] = nuevo;
            return nuevo;
        }

        // ── listas numeradas y con viñetas ──

        private void Numeracion(OpenXmlElement raiz)
        {
            foreach (var n in raiz.Descendants<NumberingId>().ToList())
            {
                if (n.Val?.Value is not { } id || id == 0) continue;
                n.Val = Lista(id) ?? 0;
            }
        }

        private int? Lista(int id)
        {
            if (listas.TryGetValue(id, out var ya)) return ya;
            var no = origen.NumberingDefinitionsPart?.Numbering;
            var inst = no?.Elements<NumberingInstance>().FirstOrDefault(n => n.NumberID?.Value == id);
            var abs = inst?.AbstractNumId?.Val?.Value is { } aid ? no!.Elements<AbstractNum>().FirstOrDefault(a => a.AbstractNumberId?.Value == aid) : null;
            if (inst is null || abs is null) return null;
            var parte = destino.NumberingDefinitionsPart ?? destino.AddNewPart<NumberingDefinitionsPart>();
            parte.Numbering ??= new Numbering();
            var nd = parte.Numbering;
            var nuevoAbs = nd.Elements<AbstractNum>().Select(a => a.AbstractNumberId?.Value ?? 0).DefaultIfEmpty(-1).Max() + 1;
            var nuevoNum = nd.Elements<NumberingInstance>().Select(a => a.NumberID?.Value ?? 0).DefaultIfEmpty(0).Max() + 1;
            var copiaAbs = (AbstractNum)abs.CloneNode(true);
            copiaAbs.AbstractNumberId = nuevoAbs;
            // Sin el identificador de Word, la lista no se confunde con una de la plantilla.
            copiaAbs.RemoveAllChildren<Nsid>();
            copiaAbs.RemoveAllChildren<NumberingStyleLink>();
            copiaAbs.RemoveAllChildren<StyleLink>();
            if (nd.Elements<AbstractNum>().LastOrDefault() is { } ultimo) ultimo.InsertAfterSelf(copiaAbs);
            else nd.PrependChild(copiaAbs);
            var copiaNum = (NumberingInstance)inst.CloneNode(true);
            copiaNum.NumberID = nuevoNum;
            copiaNum.AbstractNumId = new AbstractNumId { Val = nuevoAbs };
            nd.Append(copiaNum);
            listas[id] = nuevoNum;
            return nuevoNum;
        }

        // ── identificadores que deben ser únicos en el documento ──

        private void Renumerar(OpenXmlElement raiz)
        {
            var mapa = new Dictionary<string, string>();
            foreach (var m in raiz.Descendants<BookmarkStart>())
            {
                var nuevo = (siguienteMarcador++).ToString();
                if (m.Id?.Value is { } v) mapa[v] = nuevo;
                m.Id = nuevo;
            }
            foreach (var f in raiz.Descendants<BookmarkEnd>())
                f.Id = f.Id?.Value is { } v && mapa.TryGetValue(v, out var n) ? n : (siguienteMarcador++).ToString();
            foreach (var p in raiz.Descendants<DW.DocProperties>()) p.Id = siguienteDibujo++;
        }

        // ── tipografía institucional ──

        private void Formato(OpenXmlElement raiz, ParagraphProperties? basePp, string? predeterminado, bool enNota)
        {
            foreach (var p in Todos(raiz).OfType<Paragraph>())
            {
                var estilo = p.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
                var normal = estilo is null || estilo == predeterminado;
                // Los títulos conservan el tamaño de su estilo; el resto del texto lleva el de la plantilla.
                var conTamano = !enNota && (estilo is null || !Titulo().IsMatch(estilo));
                // El párrafo de texto corrido toma el formato del párrafo {{cuerpo}} de la plantilla en lo que no defina
                // (en una lista, la sangría la pone la lista).
                if (normal && basePp is not null && !p.Ancestors<Table>().Any())
                {
                    var pp = p.ParagraphProperties ??= new ParagraphProperties();
                    var lista = pp.NumberingProperties is not null;
                    foreach (var h in basePp.ChildElements)
                        if (!(lista && h is Indentation) && !pp.ChildElements.Any(x => x.GetType() == h.GetType())) pp.Append(h.CloneNode(true));
                    CuerpoHtml.Ordenar(pp);
                }
                if (p.ParagraphProperties?.ParagraphMarkRunProperties is { } marca) Tipo(marca, conTamano);
                foreach (var r in p.Descendants<Run>()) Tipo(r.RunProperties ??= new RunProperties(), conTamano);
            }
        }

        private void Tipo(OpenXmlCompositeElement rp, bool conTamano)
        {
            rp.RemoveAllChildren<RunFonts>();
            rp.RemoveAllChildren<FontSize>();
            rp.RemoveAllChildren<FontSizeComplexScript>();
            if (tipo.Fuente is { } f) rp.Append(f.CloneNode(true));
            if (conTamano)
            {
                if (tipo.Tamano is { } t) rp.Append(t.CloneNode(true));
                if (tipo.TamanoCs is { } tc) rp.Append(tc.CloneNode(true));
            }
            if (rp is RunProperties r) CuerpoHtml.Ordenar(r);
            else OrdenarMarca(rp);
        }

        private static void OrdenarMarca(OpenXmlCompositeElement rp)
        {
            // La marca de párrafo sigue el mismo orden que las propiedades del texto.
            var temp = new RunProperties(rp.ChildElements.Select(c => c.CloneNode(true)));
            CuerpoHtml.Ordenar(temp);
            rp.RemoveAllChildren();
            foreach (var c in temp.ChildElements) rp.Append(c.CloneNode(true));
        }
    }
}
