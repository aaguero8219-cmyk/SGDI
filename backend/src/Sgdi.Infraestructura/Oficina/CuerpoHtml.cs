using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace Sgdi.Infraestructura.Oficina;

/// <summary>
/// Cuerpo con formato que escribe quien redacta (HTML del editor del navegador, o pegado desde Word) y su paso a Word:
/// se depura con una lista blanca y se inserta en el lugar de {{cuerpo}} de la plantilla. Cada párrafo nuevo parte del
/// formato de ese párrafo de la plantilla (estilo, fuente, espaciado) y encima se aplica lo que la persona marcó
/// (negrita, alineación, listas, tablas…), de modo que el encabezado, el pie y los márgenes no se mueven.
/// </summary>
public static partial class CuerpoHtml
{
    public const string Variable = "cuerpo";
    private static readonly HtmlParser Analizador = new();
    private static readonly int[] TamanosFont = [8, 10, 12, 14, 18, 24, 36];

    private static readonly HashSet<string> Bloques = ["p", "div", "h1", "h2", "h3", "h4", "ul", "ol", "li", "table", "blockquote", "hr"];
    private static readonly HashSet<string> Permitidas =
        ["p", "div", "br", "b", "strong", "i", "em", "u", "s", "strike", "del", "sub", "sup", "span", "a", "ul", "ol", "li", "h1", "h2", "h3", "h4",
         "blockquote", "table", "thead", "tbody", "tfoot", "tr", "td", "th", "img", "hr"];
    /// <summary>Se descartan con todo su contenido (no es texto del documento).</summary>
    private static readonly HashSet<string> Descartar =
        ["script", "style", "template", "noscript", "iframe", "object", "embed", "svg", "math", "head", "title", "meta", "link", "xml", "button", "input",
         "select", "textarea", "form", "video", "audio", "canvas"];
    private static readonly HashSet<string> Estilos =
        ["text-align", "margin-left", "padding-left", "text-indent", "color", "background-color", "font-weight", "font-style", "text-decoration",
         "text-decoration-line", "font-size", "font-family", "vertical-align", "width"];

    // ─────────────── depuración ───────────────

    /// <summary>Deja solo etiquetas, atributos y estilos conocidos; lo demás se quita (el texto se conserva).</summary>
    public static string Depurar(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var doc = Analizador.ParseDocument("<!DOCTYPE html><html><body>" + html + "</body></html>");
        var sb = new StringBuilder();
        foreach (var n in doc.Body!.ChildNodes) EscribirDepurado(n, sb);
        return sb.ToString().Trim();
    }

    private static void EscribirDepurado(INode n, StringBuilder sb)
    {
        if (n is IText t) { sb.Append(WebUtility.HtmlEncode(t.Data)); return; }
        if (n is not IElement e) return;
        var etiqueta = e.LocalName.ToLowerInvariant();
        if (Descartar.Contains(etiqueta)) return;
        // <font> (de execCommand o de Word) pasa a <span style>.
        if (etiqueta == "font")
        {
            var st = new List<string>();
            if (Color(e.GetAttribute("color")) is { } c) st.Add($"color:#{c}");
            if (e.GetAttribute("face") is { Length: > 0 } f && Fuente(f) is { } fu) st.Add($"font-family:{fu}");
            if (int.TryParse(e.GetAttribute("size"), out var tam) && tam is >= 1 and <= 7) st.Add($"font-size:{TamanosFont[tam - 1]}pt");
            sb.Append(st.Count > 0 ? $"<span style=\"{string.Join(";", st)}\">" : "<span>");
            foreach (var h in e.ChildNodes) EscribirDepurado(h, sb);
            sb.Append("</span>");
            return;
        }
        if (!Permitidas.Contains(etiqueta))
        {
            foreach (var h in e.ChildNodes) EscribirDepurado(h, sb);
            return;
        }
        // Solo imágenes incrustadas (pegadas o elegidas), nunca enlaces externos.
        if (etiqueta == "img" && !ImagenDatos().IsMatch(e.GetAttribute("src") ?? "")) return;
        sb.Append('<').Append(etiqueta);
        var estilo = EstiloDepurado(e.GetAttribute("style"), etiqueta);
        if (e.GetAttribute("align") is { } al && etiqueta is "p" or "div" or "h1" or "h2" or "h3" or "h4" or "td" or "th" && AlineacionValida(al) is { } alv)
            estilo = $"text-align:{alv}" + (estilo.Length > 0 ? ";" + estilo : "");
        if (estilo.Length > 0) sb.Append(" style=\"").Append(WebUtility.HtmlEncode(estilo)).Append('"');
        switch (etiqueta)
        {
            case "a" when EnlaceSeguro(e.GetAttribute("href")) is { } href:
                sb.Append(" href=\"").Append(WebUtility.HtmlEncode(href)).Append('"');
                break;
            case "td" or "th":
                if (int.TryParse(e.GetAttribute("colspan"), out var cs) && cs is > 1 and <= 50) sb.Append($" colspan=\"{cs}\"");
                break;
            case "img":
                sb.Append(" src=\"").Append(e.GetAttribute("src")).Append('"');
                if (int.TryParse(e.GetAttribute("width"), out var an) && an is > 0 and < 5000) sb.Append($" width=\"{an}\"");
                if (int.TryParse(e.GetAttribute("height"), out var al2) && al2 is > 0 and < 5000) sb.Append($" height=\"{al2}\"");
                break;
            case "hr" when (e.GetAttribute("class") ?? "").Contains("salto-pagina"):
                sb.Append(" class=\"salto-pagina\"");
                break;
            case "ol" when int.TryParse(e.GetAttribute("start"), out var ini) && ini is > 1 and < 10000:
                sb.Append($" start=\"{ini}\"");
                break;
        }
        if (etiqueta is "br" or "img" or "hr") { sb.Append('>'); return; }
        sb.Append('>');
        foreach (var h in e.ChildNodes) EscribirDepurado(h, sb);
        sb.Append("</").Append(etiqueta).Append('>');
    }

    private static string EstiloDepurado(string? estilo, string etiqueta)
    {
        if (string.IsNullOrWhiteSpace(estilo)) return "";
        var r = new List<string>();
        foreach (var (k, v) in Declaraciones(estilo))
        {
            if (!Estilos.Contains(k)) continue;
            string? limpio = k switch
            {
                "color" or "background-color" => Color(v) is { } c && !(k == "background-color" && c is "FFFFFF") ? "#" + c : null,
                "text-align" => AlineacionValida(v),
                "font-weight" => v is "bold" or "bolder" or "600" or "700" or "800" or "900" ? "bold" : v is "normal" or "400" ? "normal" : null,
                "font-style" => v is "italic" or "oblique" ? "italic" : v == "normal" ? "normal" : null,
                "text-decoration" or "text-decoration-line" => Decoracion(v),
                "font-size" => Puntos(v) is { } pt and >= 6 and <= 72 ? pt.ToString("0.#", CultureInfo.InvariantCulture) + "pt" : null,
                "font-family" => Fuente(v),
                "vertical-align" => v is "super" or "sub" ? v : null,
                "width" when etiqueta is "td" or "th" or "table" or "img" => Medida().IsMatch(v) ? v : null,
                "width" => null,
                _ => Medida().IsMatch(v) ? v : null,
            };
            if (limpio is not null) r.Add($"{(k == "text-decoration-line" ? "text-decoration" : k)}:{limpio}");
        }
        return string.Join(";", r);
    }

    private static IEnumerable<(string, string)> Declaraciones(string estilo)
    {
        foreach (var d in estilo.Split(';'))
        {
            var i = d.IndexOf(':');
            if (i <= 0) continue;
            var k = d[..i].Trim().ToLowerInvariant();
            var v = d[(i + 1)..].Replace("!important", "").Trim();
            if (v.Length is > 0 and < 120 && !v.Contains("url(", StringComparison.OrdinalIgnoreCase) && !v.Contains("expression", StringComparison.OrdinalIgnoreCase))
                yield return (k, v.ToLowerInvariant() == v ? v : (k == "font-family" ? v : v.ToLowerInvariant()));
        }
    }

    private static string? AlineacionValida(string? v) => v?.Trim().ToLowerInvariant() switch
    {
        "left" or "start" => "left", "right" or "end" => "right", "center" or "middle" => "center", "justify" or "both" => "justify", _ => null,
    };

    private static string? Decoracion(string v)
    {
        var partes = new List<string>();
        if (v.Contains("underline")) partes.Add("underline");
        if (v.Contains("line-through")) partes.Add("line-through");
        return partes.Count > 0 ? string.Join(" ", partes) : v.Contains("none") ? "none" : null;
    }

    private static string? Fuente(string v)
    {
        var primera = v.Split(',')[0].Trim().Trim('"', '\'');
        return Regex.IsMatch(primera, @"^[\p{L}0-9 \-]{2,40}$") ? primera : null;
    }

    private static string? EnlaceSeguro(string? href)
    {
        if (string.IsNullOrWhiteSpace(href)) return null;
        href = href.Trim();
        return Uri.TryCreate(href, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "mailto" ? u.ToString() : null;
    }

    [GeneratedRegex(@"^data:image/(png|jpeg|jpg|gif);base64,[A-Za-z0-9+/=\s]+$")]
    private static partial Regex ImagenDatos();

    [GeneratedRegex(@"^-?\d+(\.\d+)?(px|pt|em|rem|%|cm|mm|in)?$")]
    private static partial Regex Medida();

    /// <summary>Texto plano (un párrafo por línea): para buscar, validar que no esté vacío y guardar en el documento.</summary>
    public static string Texto(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var doc = Analizador.ParseDocument("<!DOCTYPE html><html><body>" + html + "</body></html>");
        var sb = new StringBuilder();
        void Recorrer(INode n)
        {
            if (n is IText t) { sb.Append(Regex.Replace(t.Data, @"\s+", " ")); return; }
            if (n is not IElement e) return;
            var et = e.LocalName;
            if (et == "br") { sb.Append('\n'); return; }
            if (et == "img") { sb.Append("[imagen]"); return; }
            var bloque = Bloques.Contains(et) || et is "tr";
            if (bloque && sb.Length > 0 && sb[^1] != '\n') sb.Append('\n');
            if (et == "li") sb.Append("• ");
            foreach (var h in e.ChildNodes) Recorrer(h);
            if (et is "td" or "th") sb.Append('\t');
            if (bloque && sb.Length > 0 && sb[^1] != '\n') sb.Append('\n');
        }
        foreach (var n in doc.Body!.ChildNodes) Recorrer(n);
        return Regex.Replace(sb.ToString(), @"[ \t]+\n", "\n").Trim();
    }

    // ─────────────── paso a Word ───────────────

    /// <summary>
    /// Inserta el cuerpo en el párrafo que tiene {{cuerpo}}; si la plantilla no lo tiene, antes del bloque de firma o al
    /// final. El párrafo de la marca se reemplaza completo.
    /// </summary>
    public static byte[] Insertar(byte[] docx, string? html)
    {
        using var ms = new MemoryStream();
        ms.Write(docx);
        ms.Position = 0;
        using (var d = WordprocessingDocument.Open(ms, true))
        {
            var main = d.MainDocumentPart!;
            var body = main.Document.Body!;
            var marca = BuscarMarca(body, Variable);
            var firma = marca is null ? BuscarMarca(body, DocumentoWord.VariableFirma) : null;
            var modelo = marca ?? firma;
            var basePp = modelo?.ParagraphProperties?.CloneNode(true) as ParagraphProperties;
            basePp?.RemoveAllChildren<NumberingProperties>();
            basePp?.RemoveAllChildren<PageBreakBefore>();
            var baseRp = modelo?.Descendants<Run>().FirstOrDefault(r => r.Descendants<Text>().Any(t => t.Text.Contains("{{")))?.RunProperties?.CloneNode(true) as RunProperties;
            var ancho = AnchoUtil(body);

            var conv = new Conversor(main, basePp, baseRp, ancho);
            var bloques = conv.Convertir(Depurar(html));
            if (bloques.Count == 0) bloques.Add(conv.ParrafoVacio());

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
            // Una tabla no puede ser lo último de una celda: Word exige un párrafo después.
            foreach (var celda in body.Descendants<TableCell>().Where(c => c.LastChild is Table).ToList()) celda.Append(new Paragraph());
            main.Document.Save();
        }
        return ms.ToArray();
    }

    internal static Paragraph? BuscarMarca(Body body, string variable)
        => body.Descendants<Paragraph>().FirstOrDefault(p => MarcaRegex().Matches(string.Concat(p.Descendants<Text>().Select(t => t.Text)))
            .Any(m => m.Groups[1].Value.Equals(variable, StringComparison.OrdinalIgnoreCase)));

    [GeneratedRegex(@"\{\{\s*([a-zA-Z_]+)\s*\}\}")]
    private static partial Regex MarcaRegex();

    /// <summary>Ancho útil de la página en EMU (para que una imagen grande no se salga del margen).</summary>
    private static long AnchoUtil(Body body)
    {
        var s = body.Elements<SectionProperties>().LastOrDefault();
        var ancho = (long?)s?.GetFirstChild<PageSize>()?.Width?.Value ?? 12240;
        var m = s?.GetFirstChild<PageMargin>();
        var util = ancho - (long)(m?.Left?.Value ?? 1440) - (long)(m?.Right?.Value ?? 1440);
        return Math.Max(util, 2000) * 635;
    }

    private sealed record Formato(bool Negrita = false, bool Cursiva = false, bool Subrayado = false, bool Tachado = false, string? Vertical = null,
        string? Color = null, string? Fondo = null, double? Puntos = null, string? Fuente = null, string? Enlace = null, bool? SinNegrita = null, bool? SinCursiva = null);

    private sealed record Contexto(string? Alineacion = null, int Izquierda = 0, int Primera = 0, int? Nivel = null, int? NumId = null,
        double? Puntos = null, bool Negrita = false, bool Titulo = false, bool EnCelda = false);

    private sealed class Conversor(MainDocumentPart main, ParagraphProperties? basePp, RunProperties? baseRp, long anchoUtil)
    {
        private readonly List<OpenXmlElement> salida = [];
        private Paragraph? actual;
        private int? numVinetas;
        private int imagenes;

        public List<OpenXmlElement> Convertir(string html)
        {
            if (string.IsNullOrWhiteSpace(html)) return [];
            var doc = Analizador.ParseDocument("<!DOCTYPE html><html><body>" + html + "</body></html>");
            Contenedor(doc.Body!, new Contexto(), new Formato(), salida);
            Cerrar(salida);
            return salida;
        }

        public Paragraph ParrafoVacio() => new(Pp(new Contexto()));

        private void Contenedor(INode padre, Contexto ctx, Formato f, List<OpenXmlElement> destino)
        {
            foreach (var n in padre.ChildNodes)
            {
                if (n is IText t)
                {
                    var texto = Regex.Replace(t.Data, @"[\r\n\t ]+", " ");
                    if (texto.Length == 0) continue;
                    // Espacios sueltos entre bloques no crean párrafos.
                    if (texto == " " && actual is null) continue;
                    Corrido(texto, ctx, f, destino);
                    continue;
                }
                if (n is not IElement e) continue;
                var et = e.LocalName;
                if (Bloques.Contains(et)) { Cerrar(destino); Bloque(e, ctx, f, destino); }
                else Linea(e, ctx, f, destino);
            }
        }

        private void Linea(IElement e, Contexto ctx, Formato f, List<OpenXmlElement> destino)
        {
            switch (e.LocalName)
            {
                case "br":
                    Parrafo(ctx, destino).Append(new Run(RpDe(f, ctx), new Break()));
                    return;
                case "img":
                    if (Imagen(e) is { } dibujo) Parrafo(ctx, destino).Append(new Run(dibujo));
                    return;
                case "a" when e.GetAttribute("href") is { } href:
                    Contenedor(e, ctx, f with { Enlace = href, Subrayado = true, Color = f.Color ?? "0563C1" }, destino);
                    return;
            }
            Contenedor(e, ctx, Aplicar(e, f), destino);
        }

        private static Formato Aplicar(IElement e, Formato f)
        {
            f = e.LocalName switch
            {
                "b" or "strong" => f with { Negrita = true, SinNegrita = null },
                "i" or "em" => f with { Cursiva = true, SinCursiva = null },
                "u" => f with { Subrayado = true },
                "s" or "strike" or "del" => f with { Tachado = true },
                "sup" => f with { Vertical = "super" },
                "sub" => f with { Vertical = "sub" },
                _ => f,
            };
            foreach (var (k, v) in Declaraciones(e.GetAttribute("style") ?? ""))
            {
                f = k switch
                {
                    "font-weight" => v == "bold" ? f with { Negrita = true, SinNegrita = null } : v == "normal" ? f with { Negrita = false, SinNegrita = true } : f,
                    "font-style" => v == "italic" ? f with { Cursiva = true, SinCursiva = null } : v == "normal" ? f with { Cursiva = false, SinCursiva = true } : f,
                    "text-decoration" => f with { Subrayado = f.Subrayado || v.Contains("underline"), Tachado = f.Tachado || v.Contains("line-through") },
                    "color" => Color(v) is { } c ? f with { Color = c } : f,
                    "background-color" => Color(v) is { } c2 ? f with { Fondo = c2 } : f,
                    "font-size" => Puntos(v) is { } pt ? f with { Puntos = pt } : f,
                    "font-family" => Fuente(v) is { } fu ? f with { Fuente = fu } : f,
                    "vertical-align" => v is "super" or "sub" ? f with { Vertical = v } : f,
                    _ => f,
                };
            }
            return f;
        }

        private void Bloque(IElement e, Contexto ctx, Formato f, List<OpenXmlElement> destino)
        {
            var et = e.LocalName;
            var c = ContextoDe(e, ctx);
            switch (et)
            {
                case "hr":
                    if ((e.GetAttribute("class") ?? "").Contains("salto-pagina"))
                        destino.Add(new Paragraph(Pp(ctx), new Run(new Break { Type = BreakValues.Page })));
                    else
                        destino.Add(new Paragraph(Ordenar(new ParagraphProperties(new ParagraphBorders(new BottomBorder { Val = BorderValues.Single, Size = 6, Space = 1, Color = "999999" })))));
                    return;
                case "h1" or "h2" or "h3" or "h4":
                    var tam = et switch { "h1" => 16d, "h2" => 14d, "h3" => 12.5d, _ => 11.5d };
                    Contenedor(e, c with { Titulo = true, Negrita = true, Puntos = tam }, Aplicar(e, f), destino);
                    Cerrar(destino);
                    return;
                case "ul" or "ol":
                    var nivel = (ctx.Nivel ?? -1) + 1;
                    int numId;
                    if (et == "ul") numId = numVinetas ??= Numeracion(false, 1);
                    else numId = Numeracion(true, int.TryParse(e.GetAttribute("start"), out var ini) ? ini : 1);
                    foreach (var li in e.Children)
                    {
                        if (li.LocalName == "li") Bloque(li, c with { Nivel = Math.Min(nivel, 8), NumId = numId }, f, destino);
                        else if (li.LocalName is "ul" or "ol") Bloque(li, c with { Nivel = nivel - 1 }, f, destino);
                    }
                    return;
                case "li":
                    Contenedor(e, c, Aplicar(e, f), destino);
                    Cerrar(destino);
                    return;
                case "blockquote":
                    Contenedor(e, c with { Izquierda = c.Izquierda + 720 }, Aplicar(e, f), destino);
                    Cerrar(destino);
                    return;
                case "table":
                    destino.Add(Tabla(e, f));
                    return;
                default: // p, div
                    var antes = destino.Count;
                    Contenedor(e, c, Aplicar(e, f), destino);
                    // <p></p> o <p><br></p>: un párrafo en blanco (la persona dejó una línea vacía a propósito).
                    if (actual is null && destino.Count == antes) destino.Add(new Paragraph(Pp(c)));
                    Cerrar(destino);
                    return;
            }
        }

        private static Contexto ContextoDe(IElement e, Contexto ctx)
        {
            var c = ctx;
            foreach (var (k, v) in Declaraciones(e.GetAttribute("style") ?? ""))
            {
                c = k switch
                {
                    "text-align" => AlineacionValida(v) is { } a ? c with { Alineacion = a } : c,
                    "margin-left" or "padding-left" => Twips(v) is { } tw and > 0 ? c with { Izquierda = c.Izquierda + tw } : c,
                    "text-indent" => Twips(v) is { } ti ? c with { Primera = ti } : c,
                    _ => c,
                };
            }
            return c;
        }

        private Paragraph Parrafo(Contexto ctx, List<OpenXmlElement> destino)
        {
            if (actual is not null) return actual;
            actual = new Paragraph(Pp(ctx));
            destino.Add(actual);
            return actual;
        }

        private void Cerrar(List<OpenXmlElement> destino)
        {
            if (actual is null) return;
            // Quita espacios del final de la línea, como hace el navegador.
            if (actual.Elements<Run>().LastOrDefault()?.GetFirstChild<Text>() is { } ult) ult.Text = ult.Text.TrimEnd(' ');
            actual = null;
            _ = destino;
        }

        private void Corrido(string texto, Contexto ctx, Formato f, List<OpenXmlElement> destino)
        {
            var p = Parrafo(ctx, destino);
            // Al inicio del párrafo no hay espacio.
            if (!p.Elements<Run>().Any() && !p.Elements<Hyperlink>().Any()) texto = texto.TrimStart(' ');
            if (texto.Length == 0) return;
            var run = new Run(RpDe(f, ctx), new Text(texto) { Space = SpaceProcessingModeValues.Preserve });
            if (f.Enlace is { } href && Uri.TryCreate(href, UriKind.Absolute, out var uri))
            {
                var rel = main.AddHyperlinkRelationship(uri, true);
                if (p.LastChild is Hyperlink h && h.Id?.Value is { } idPrevio && main.HyperlinkRelationships.FirstOrDefault(r => r.Id == idPrevio)?.Uri == uri)
                {
                    main.DeleteReferenceRelationship(rel);
                    h.Append(run);
                }
                else p.Append(new Hyperlink(run) { Id = rel.Id, History = true });
            }
            else p.Append(run);
        }

        private ParagraphProperties Pp(Contexto ctx)
        {
            var pp = basePp?.CloneNode(true) as ParagraphProperties ?? new ParagraphProperties();
            if (ctx.Alineacion is { } a)
            {
                pp.RemoveAllChildren<Justification>();
                pp.Append(new Justification
                {
                    Val = a switch { "center" => JustificationValues.Center, "right" => JustificationValues.Right, "justify" => JustificationValues.Both, _ => JustificationValues.Left },
                });
            }
            if (ctx.NumId is { } num && ctx.Nivel is { } nivel)
            {
                pp.Append(new NumberingProperties(new NumberingLevelReference { Val = nivel }, new NumberingId { Val = num }));
                pp.RemoveAllChildren<Indentation>();
                if (ctx.Izquierda > 0) pp.Append(new Indentation { Left = (720 * (nivel + 1) + ctx.Izquierda).ToString(), Hanging = "360" });
            }
            else if (ctx.Izquierda != 0 || ctx.Primera != 0)
            {
                var previa = pp.GetFirstChild<Indentation>();
                var izq = (int.TryParse(previa?.Left?.Value, out var l) ? l : 0) + ctx.Izquierda;
                pp.RemoveAllChildren<Indentation>();
                var ind = new Indentation { Left = izq.ToString() };
                if (ctx.Primera > 0) ind.FirstLine = ctx.Primera.ToString();
                else if (ctx.Primera < 0) ind.Hanging = (-ctx.Primera).ToString();
                else { ind.FirstLine = previa?.FirstLine; ind.Hanging = previa?.Hanging; } // la sangría de primera línea de la plantilla se conserva
                pp.Append(ind);
            }
            if (ctx.Titulo) { pp.RemoveAllChildren<KeepNext>(); pp.Append(new KeepNext()); }
            return Ordenar(pp);
        }

        private RunProperties RpDe(Formato f, Contexto ctx)
        {
            var rp = baseRp?.CloneNode(true) as RunProperties ?? new RunProperties();
            void Poner<T>(T? nuevo) where T : OpenXmlElement
            {
                rp.RemoveAllChildren<T>();
                if (nuevo is not null) rp.Append(nuevo);
            }
            if (f.Negrita || ctx.Negrita) { Poner(new Bold()); Poner(new BoldComplexScript()); }
            else if (f.SinNegrita == true) { Poner(new Bold { Val = false }); Poner<BoldComplexScript>(null); }
            if (f.Cursiva) { Poner(new Italic()); Poner(new ItalicComplexScript()); }
            else if (f.SinCursiva == true) { Poner(new Italic { Val = false }); Poner<ItalicComplexScript>(null); }
            if (f.Subrayado) Poner(new Underline { Val = UnderlineValues.Single });
            if (f.Tachado) Poner(new Strike());
            if (f.Vertical is { } v) Poner(new VerticalTextAlignment { Val = v == "super" ? VerticalPositionValues.Superscript : VerticalPositionValues.Subscript });
            if (f.Color is { } c) Poner(new Color { Val = c });
            if (f.Fondo is { } fo) Poner(new Shading { Val = ShadingPatternValues.Clear, Color = "auto", Fill = fo });
            if ((f.Puntos ?? ctx.Puntos) is { } pt)
            {
                var medios = ((int)Math.Round(pt * 2)).ToString();
                Poner(new FontSize { Val = medios });
                Poner(new FontSizeComplexScript { Val = medios });
            }
            if (f.Fuente is { } fu) Poner(new RunFonts { Ascii = fu, HighAnsi = fu, ComplexScript = fu, EastAsia = fu });
            return Ordenar(rp);
        }

        /// <summary>Lista nueva: viñetas (una sola definición para todo el cuerpo) o numerada (cada lista empieza en su número).</summary>
        private int Numeracion(bool numerada, int inicio)
        {
            var parte = main.NumberingDefinitionsPart ?? main.AddNewPart<NumberingDefinitionsPart>();
            parte.Numbering ??= new Numbering();
            var n = parte.Numbering;
            var abstractId = n.Elements<AbstractNum>().Select(a => a.AbstractNumberId?.Value ?? 0).DefaultIfEmpty(-1).Max() + 1;
            var numId = n.Elements<NumberingInstance>().Select(a => a.NumberID?.Value ?? 0).DefaultIfEmpty(0).Max() + 1;
            var abs = new AbstractNum(new MultiLevelType { Val = MultiLevelValues.HybridMultilevel }) { AbstractNumberId = abstractId };
            string[] vinetas = ["•", "◦", "▪"];
            NumberFormatValues[] formatos = [NumberFormatValues.Decimal, NumberFormatValues.LowerLetter, NumberFormatValues.LowerRoman];
            for (var i = 0; i < 9; i++)
            {
                var lvl = new Level { LevelIndex = i };
                lvl.Append(new StartNumberingValue { Val = i == 0 ? inicio : 1 });
                lvl.Append(new NumberingFormat { Val = numerada ? formatos[i % 3] : NumberFormatValues.Bullet });
                lvl.Append(new LevelText { Val = numerada ? $"%{i + 1}." : vinetas[i % 3] });
                lvl.Append(new LevelJustification { Val = LevelJustificationValues.Left });
                lvl.Append(new PreviousParagraphProperties(new Indentation { Left = (720 * (i + 1)).ToString(), Hanging = "360" }));
                if (!numerada) lvl.Append(new NumberingSymbolRunProperties(new RunFonts { Ascii = "Arial", HighAnsi = "Arial", Hint = FontTypeHintValues.Default }));
                abs.Append(lvl);
            }
            // En w:numbering todas las definiciones (abstractNum) van antes de las instancias (num).
            if (n.Elements<AbstractNum>().LastOrDefault() is { } ultimo) ultimo.InsertAfterSelf(abs);
            else n.PrependChild(abs);
            n.Append(new NumberingInstance(new AbstractNumId { Val = abstractId }) { NumberID = numId });
            return numId;
        }

        private Table Tabla(IElement e, Formato f)
        {
            var filas = e.QuerySelectorAll("tr").Where(tr => tr.Closest("table") == e).ToList();
            var columnas = Math.Max(1, filas.Select(tr => tr.Children.Where(c => c.LocalName is "td" or "th")
                .Sum(c => int.TryParse(c.GetAttribute("colspan"), out var cs) ? Math.Clamp(cs, 1, 50) : 1)).DefaultIfEmpty(1).Max());
            var anchoTw = (int)(anchoUtil / 635);
            var borde = () => new TableBorders(
                new TopBorder { Val = BorderValues.Single, Size = 4, Color = "808080" }, new LeftBorder { Val = BorderValues.Single, Size = 4, Color = "808080" },
                new BottomBorder { Val = BorderValues.Single, Size = 4, Color = "808080" }, new RightBorder { Val = BorderValues.Single, Size = 4, Color = "808080" },
                new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4, Color = "808080" }, new InsideVerticalBorder { Val = BorderValues.Single, Size = 4, Color = "808080" });
            var t = new Table(new TableProperties(new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct }, borde(),
                new TableLayout { Type = TableLayoutValues.Fixed },
                new TableCellMarginDefault(new TopMargin { Width = "40", Type = TableWidthUnitValues.Dxa }, new TableCellLeftMargin { Width = 100, Type = TableWidthValues.Dxa },
                    new BottomMargin { Width = "40", Type = TableWidthUnitValues.Dxa }, new TableCellRightMargin { Width = 100, Type = TableWidthValues.Dxa })),
                new TableGrid(Enumerable.Range(0, columnas).Select(_ => new GridColumn { Width = (anchoTw / columnas).ToString() })));
            foreach (var tr in filas)
            {
                var fila = new TableRow();
                if (tr.ParentElement?.LocalName == "thead") fila.Append(new TableRowProperties(new TableHeader()));
                foreach (var celda in tr.Children.Where(c => c.LocalName is "td" or "th"))
                {
                    var span = int.TryParse(celda.GetAttribute("colspan"), out var cs) ? Math.Clamp(cs, 1, columnas) : 1;
                    var tcp = new TableCellProperties(new TableCellWidth { Width = (anchoTw * span / columnas).ToString(), Type = TableWidthUnitValues.Dxa });
                    if (span > 1) tcp.Append(new GridSpan { Val = span });
                    var fondo = Declaraciones(celda.GetAttribute("style") ?? "").Where(d => d.Item1 == "background-color").Select(d => Color(d.Item2)).FirstOrDefault(c => c is not null);
                    if (fondo is null && celda.LocalName == "th") fondo = "F2F2F2";
                    if (fondo is not null) tcp.Append(new Shading { Val = ShadingPatternValues.Clear, Color = "auto", Fill = fondo });
                    var contenido = new List<OpenXmlElement>();
                    var previo = actual;
                    actual = null;
                    var ctxCelda = ContextoDe(celda, new Contexto(EnCelda: true, Negrita: celda.LocalName == "th"));
                    Contenedor(celda, ctxCelda, f, contenido);
                    Cerrar(contenido);
                    actual = previo;
                    // En la celda, sin el espaciado del párrafo de la plantilla: compacto.
                    foreach (var p in contenido.OfType<Paragraph>())
                    {
                        var pp = p.ParagraphProperties ?? p.PrependChild(new ParagraphProperties());
                        pp.RemoveAllChildren<SpacingBetweenLines>();
                        pp.RemoveAllChildren<Indentation>();
                        pp.Append(new SpacingBetweenLines { Before = "0", After = "0" });
                        Ordenar(pp);
                    }
                    if (contenido.Count == 0 || contenido[^1] is not Paragraph) contenido.Add(new Paragraph(new ParagraphProperties(new SpacingBetweenLines { Before = "0", After = "0" })));
                    var tc = new TableCell(tcp);
                    foreach (var x in contenido) tc.Append(x);
                    fila.Append(tc);
                }
                if (fila.Elements<TableCell>().Any()) t.Append(fila);
            }
            return t;
        }

        private Drawing? Imagen(IElement e)
        {
            var m = Regex.Match(e.GetAttribute("src") ?? "", @"^data:image/(png|jpeg|jpg|gif);base64,(.+)$", RegexOptions.Singleline);
            if (!m.Success) return null;
            byte[] datos;
            try { datos = Convert.FromBase64String(Regex.Replace(m.Groups[2].Value, @"\s", "")); }
            catch (FormatException) { return null; }
            if (datos.Length is 0 or > 8 * 1024 * 1024 || Dimensiones(datos) is not { } dim || dim.Item1 <= 0 || dim.Item2 <= 0) return null;
            var (anchoPx, altoPx) = dim;
            var tipo = m.Groups[1].Value switch { "png" => ImagePartType.Png, "gif" => ImagePartType.Gif, _ => ImagePartType.Jpeg };
            var parte = main.AddImagePart(tipo);
            using (var flujo = new MemoryStream(datos)) parte.FeedData(flujo);
            var rid = main.GetIdOfPart(parte);
            // Tamaño pedido (atributos) o el natural a 96 ppp, sin pasar del ancho útil.
            double w = int.TryParse(e.GetAttribute("width"), out var aw) && aw > 0 ? aw : anchoPx;
            double h = int.TryParse(e.GetAttribute("height"), out var ah) && ah > 0 ? ah : w * altoPx / anchoPx;
            long cx = (long)(w * 9525), cy = (long)(h * 9525);
            if (cx > anchoUtil) { cy = cy * anchoUtil / cx; cx = anchoUtil; }
            var id = (uint)(1000 + ++imagenes);
            return new Drawing(new DW.Inline(
                new DW.Extent { Cx = cx, Cy = cy },
                new DW.EffectExtent { LeftEdge = 0, TopEdge = 0, RightEdge = 0, BottomEdge = 0 },
                new DW.DocProperties { Id = id, Name = $"Imagen {id}" },
                new DW.NonVisualGraphicFrameDrawingProperties(new A.GraphicFrameLocks { NoChangeAspect = true }),
                new A.Graphic(new A.GraphicData(
                    new PIC.Picture(
                        new PIC.NonVisualPictureProperties(new PIC.NonVisualDrawingProperties { Id = id, Name = $"imagen{id}" }, new PIC.NonVisualPictureDrawingProperties()),
                        new PIC.BlipFill(new A.Blip { Embed = rid }, new A.Stretch(new A.FillRectangle())),
                        new PIC.ShapeProperties(new A.Transform2D(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = cx, Cy = cy }),
                            new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle })))
                { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))
            { DistanceFromTop = 0U, DistanceFromBottom = 0U, DistanceFromLeft = 0U, DistanceFromRight = 0U });
        }
    }

    /// <summary>Ancho y alto en píxeles de un PNG, GIF o JPEG (leídos de la cabecera).</summary>
    internal static (int, int)? Dimensiones(byte[] d)
    {
        if (d.Length > 24 && d[0] == 0x89 && d[1] == 'P' && d[2] == 'N' && d[3] == 'G')
            return ((d[16] << 24) | (d[17] << 16) | (d[18] << 8) | d[19], (d[20] << 24) | (d[21] << 16) | (d[22] << 8) | d[23]);
        if (d.Length > 10 && d[0] == 'G' && d[1] == 'I' && d[2] == 'F') return (d[6] | (d[7] << 8), d[8] | (d[9] << 8));
        if (d.Length > 4 && d[0] == 0xFF && d[1] == 0xD8)
        {
            var i = 2;
            while (i + 9 < d.Length)
            {
                if (d[i] != 0xFF) { i++; continue; }
                var marca = d[i + 1];
                if (marca is >= 0xC0 and <= 0xCF && marca is not (0xC4 or 0xC8 or 0xCC))
                    return ((d[i + 7] << 8) | d[i + 8], (d[i + 5] << 8) | d[i + 6]);
                if (marca is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7)) { i += 2; continue; }
                i += 2 + ((d[i + 2] << 8) | d[i + 3]);
            }
        }
        return null;
    }

    // ─────────────── utilidades ───────────────

    private static readonly Dictionary<string, string> Nombrados = new(StringComparer.OrdinalIgnoreCase)
    {
        ["black"] = "000000", ["white"] = "FFFFFF", ["red"] = "FF0000", ["green"] = "008000", ["blue"] = "0000FF", ["yellow"] = "FFFF00",
        ["gray"] = "808080", ["grey"] = "808080", ["orange"] = "FFA500", ["purple"] = "800080", ["navy"] = "000080", ["maroon"] = "800000",
    };

    /// <summary>Color CSS (#rgb, #rrggbb, rgb(), rgba() opaco o nombre básico) en hexadecimal de Word, sin «#».</summary>
    internal static string? Color(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        v = v.Trim();
        if (Nombrados.TryGetValue(v, out var n)) return n;
        var hex = Regex.Match(v, @"^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$");
        if (hex.Success)
        {
            var h = hex.Groups[1].Value;
            return (h.Length == 3 ? string.Concat(h.Select(c => $"{c}{c}")) : h).ToUpperInvariant();
        }
        var rgb = Regex.Match(v, @"^rgba?\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})\s*(?:,\s*([\d.]+)\s*)?\)$");
        if (!rgb.Success) return null;
        if (rgb.Groups[4].Success && double.TryParse(rgb.Groups[4].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var alfa) && alfa < 0.5) return null;
        return string.Concat(Enumerable.Range(1, 3).Select(i => Math.Clamp(int.Parse(rgb.Groups[i].Value, CultureInfo.InvariantCulture), 0, 255).ToString("X2")));
    }

    /// <summary>Tamaño de letra en puntos (pt, px o palabras clave).</summary>
    internal static double? Puntos(string v)
    {
        var m = Regex.Match(v.Trim(), @"^([\d.]+)(pt|px|em|rem)?$");
        if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
            return m.Groups[2].Value switch { "px" => n * 0.75, "em" or "rem" => n * 11, _ => n };
        return v.Trim() switch { "x-small" => 7.5, "small" => 10, "medium" => 12, "large" => 13.5, "x-large" => 18, "xx-large" => 24, _ => null };
    }

    /// <summary>Medida CSS en twips (1/20 de punto).</summary>
    private static int? Twips(string v)
    {
        var m = Regex.Match(v.Trim(), @"^(-?[\d.]+)(px|pt|em|rem|cm|mm|in)?$");
        if (!m.Success || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return null;
        var tw = m.Groups[2].Value switch { "pt" => n * 20, "em" or "rem" => n * 220, "cm" => n * 567, "mm" => n * 56.7, "in" => n * 1440, _ => n * 15 };
        return (int)Math.Clamp(tw, -5000, 10000);
    }

    // Orden de los elementos que exige el esquema de Word (OnlyOffice es tolerante; Word de escritorio no).
    private static readonly Type[] OrdenPp =
    [
        typeof(ParagraphStyleId), typeof(KeepNext), typeof(KeepLines), typeof(PageBreakBefore), typeof(FrameProperties), typeof(WidowControl),
        typeof(NumberingProperties), typeof(SuppressLineNumbers), typeof(ParagraphBorders), typeof(Shading), typeof(Tabs), typeof(SuppressAutoHyphens),
        typeof(Kinsoku), typeof(WordWrap), typeof(OverflowPunctuation), typeof(TopLinePunctuation), typeof(AutoSpaceDE), typeof(AutoSpaceDN),
        typeof(BiDi), typeof(AdjustRightIndent), typeof(SnapToGrid), typeof(SpacingBetweenLines), typeof(Indentation), typeof(ContextualSpacing),
        typeof(MirrorIndents), typeof(SuppressOverlap), typeof(Justification), typeof(TextDirection), typeof(TextAlignment), typeof(TextBoxTightWrap),
        typeof(OutlineLevel), typeof(DivId), typeof(ConditionalFormatStyle), typeof(ParagraphMarkRunProperties), typeof(SectionProperties),
        typeof(ParagraphPropertiesChange),
    ];

    private static readonly Type[] OrdenRp =
    [
        typeof(RunStyle), typeof(RunFonts), typeof(Bold), typeof(BoldComplexScript), typeof(Italic), typeof(ItalicComplexScript), typeof(Caps),
        typeof(SmallCaps), typeof(Strike), typeof(DoubleStrike), typeof(Outline), typeof(Shadow), typeof(Emboss), typeof(Imprint), typeof(NoProof),
        typeof(SnapToGrid), typeof(Vanish), typeof(WebHidden), typeof(Color), typeof(Spacing), typeof(CharacterScale), typeof(Kern), typeof(Position),
        typeof(FontSize), typeof(FontSizeComplexScript), typeof(Highlight), typeof(Underline), typeof(TextEffect), typeof(Border), typeof(Shading),
        typeof(FitText), typeof(VerticalTextAlignment), typeof(RightToLeftText), typeof(ComplexScript), typeof(Emphasis), typeof(Languages),
        typeof(EastAsianLayout), typeof(SpecVanish), typeof(RunPropertiesChange),
    ];

    internal static T Ordenar<T>(T e) where T : OpenXmlCompositeElement
    {
        var orden = e is RunProperties ? OrdenRp : OrdenPp;
        var hijos = e.ChildElements.ToList();
        // Lo que no está en la lista conserva su lugar relativo detrás del anterior conocido.
        var clave = new Dictionary<OpenXmlElement, double>();
        double ultima = -1;
        for (var i = 0; i < hijos.Count; i++)
        {
            var idx = Array.IndexOf(orden, hijos[i].GetType());
            ultima = idx >= 0 ? idx : ultima + 0.001;
            clave[hijos[i]] = ultima;
        }
        e.RemoveAllChildren();
        foreach (var h in hijos.OrderBy(h => clave[h])) e.Append(h);
        return e;
    }
}
