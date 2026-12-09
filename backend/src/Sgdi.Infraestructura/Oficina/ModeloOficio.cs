using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Sgdi.Infraestructura.Oficina;

/// <summary>Lo que se reconoció en el oficio modelo: qué es y el texto que tenía.</summary>
public sealed record ElementoModelo(string Elemento, string Variable, string Original);

/// <summary>Resultado de convertir un oficio modelo en plantilla.</summary>
public sealed record ResultadoModelo(byte[] Docx, IReadOnlyList<ElementoModelo> Elementos)
{
    public bool TieneCuerpo => Elementos.Any(e => e.Variable == CuerpoHtml.Variable);
}

/// <summary>
/// Convierte un oficio real de Word en plantilla sin tocar su diseño: membrete, logotipos, tablas, márgenes, estilos y
/// acomodo quedan iguales. Solo se reconocen los datos que cambian en cada oficio (número, fecha, De, Para, Asunto, cuerpo
/// y firma) y se cambian por sus variables, con el formato que tenían en el modelo.
/// </summary>
public static partial class ModeloOficio
{
    private const int Corto = 160;

    [GeneratedRegex(@"^\s*(de|remitente|remite)\s*:\s*", RegexOptions.IgnoreCase)]
    private static partial Regex EtiquetaDe();

    [GeneratedRegex(@"^\s*(para|destinatari[oa]s?|dirigido\s+a|señor(?:\(a\)|a|es|as)?|señora|sr[a]?\.?)\s*:\s*", RegexOptions.IgnoreCase)]
    private static partial Regex EtiquetaPara();

    [GeneratedRegex(@"^\s*(asunto|ref(?:erencia)?\.?)\s*:\s*", RegexOptions.IgnoreCase)]
    private static partial Regex EtiquetaAsunto();

    /// <summary>Tratamiento con que empieza el bloque del destinatario cuando no lleva «Para:» (Señor, Señora, Licenciada…).</summary>
    [GeneratedRegex(@"^\s*(señor(?:\(a\)|a|es|as)?|señora|sr[a]?\.|licenciad[oa]|lic(?:da)?\.|ingenier[oa]|ing\.|máster|msc\.|doctor[a]?|dr[a]?\.|presidente|presidenta|director[a]?|alcalde(?:sa)?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Tratamiento();

    [GeneratedRegex(@"^\s*(presente|s\.\s*d\.)\s*\.?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Presente();

    [GeneratedRegex(@"^\s*(estimad[oa]s?|apreciad[oa]s?|respetad[oa]s?|distinguid[oa]s?|señor(?:\(a\)|a|es|as)?|señora)\b[^.]{0,60}[:,]\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Saludo();

    [GeneratedRegex(@"^\s*(atentamente|cordialmente|saludos\s+cordiales|respetuosamente|con\s+toda\s+consideración|se\s+despide|me\s+despido)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Despedida();

    [GeneratedRegex(@"^\s*(?:c\.\s*c\.|cc\s*:|c/c\b|(?:copia|copias|anexo|anexos|adjunto|adjuntos)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex Copias();

    [GeneratedRegex(@"\b\d{1,2}\s+de\s+(enero|febrero|marzo|abril|mayo|junio|julio|agosto|setiembre|septiembre|octubre|noviembre|diciembre)\s+(?:de|del)\s+\d{4}\b|\b\d{1,2}/\d{1,2}/\d{4}\b", RegexOptions.IgnoreCase)]
    private static partial Regex Fecha();

    /// <summary>Número oficial: un código con guiones y al menos una cifra (UTI-0123-2026, IFAM-DE-OF-045-2026, OF-12-2026).</summary>
    [GeneratedRegex(@"(?<![\w-])(?=[\w./-]*\d)(?=[\w./-]*[A-ZÁÉÍÓÚÑ])[A-ZÁÉÍÓÚÑ0-9]{1,10}(?:[-–/][A-ZÁÉÍÓÚÑ0-9]{1,10}){1,6}(?![\w-])")]
    private static partial Regex Codigo();

    [GeneratedRegex(@"\{\{\s*[\w.]+\s*\}\}")]
    private static partial Regex YaVariable();

    public static ResultadoModelo Convertir(byte[] docx)
    {
        using var ms = new MemoryStream();
        ms.Write(docx);
        ms.Position = 0;
        var elementos = new List<ElementoModelo>();
        using (var d = WordprocessingDocument.Open(ms, true))
        {
            var body = d.MainDocumentPart?.Document?.Body ?? throw new InvalidDataException("El documento no tiene contenido.");
            var parrafos = body.Descendants<Paragraph>().ToList();
            string T(Paragraph p) => TextoDe(p);
            void Anotar(string elemento, string variable, string original) => elementos.Add(new(elemento, variable, Recortar(original)));

            int iDe = -1, iPara = -1, iAsunto = -1, iSaludo = -1, iFecha = -1, iNumero = -1;
            // 1. Datos con etiqueta (De:, Para:, Asunto:), en cualquier parte (también dentro de tablas).
            for (var i = 0; i < parrafos.Count; i++)
            {
                var p = parrafos[i];
                var t = T(p);
                if (t.Length == 0 || YaVariable().IsMatch(t)) continue;
                if (iDe < 0 && EtiquetaDe().Match(t) is { Success: true } mDe && t.Length - mDe.Length < Corto * 2)
                {
                    Anotar("Remitente (De)", "remitente", t[mDe.Length..] + Continuacion(p, quitar: false));
                    Poner(p, mDe.Length, "{{remitente}}");
                    QuitarContinuacion(p);
                    iDe = i;
                }
                else if (iPara < 0 && EtiquetaPara().Match(t) is { Success: true } mPara && t.Length - mPara.Length < Corto * 2)
                {
                    Anotar("Destinatario (Para)", "destinatario", t[mPara.Length..] + Continuacion(p, quitar: false));
                    Poner(p, mPara.Length, "{{destinatario}}");
                    QuitarContinuacion(p);
                    iPara = i;
                }
                else if (iAsunto < 0 && EtiquetaAsunto().Match(t) is { Success: true } mAs)
                {
                    Anotar("Asunto", "asunto", t[mAs.Length..]);
                    Poner(p, mAs.Length, "{{asunto}}");
                    iAsunto = i;
                }
            }
            parrafos = body.Descendants<Paragraph>().ToList();
            iDe = parrafos.FindIndex(p => T(p).Contains("{{remitente}}"));
            iPara = parrafos.FindIndex(p => T(p).Contains("{{destinatario}}"));
            iAsunto = parrafos.FindIndex(p => T(p).Contains("{{asunto}}"));

            // 2. Destinatario sin «Para:»: el bloque que empieza con el tratamiento (Señor, Licenciada…) hasta «Presente».
            if (iPara < 0)
            {
                var tope = iAsunto >= 0 ? iAsunto : parrafos.Count;
                for (var i = 0; i < tope; i++)
                {
                    var t = T(parrafos[i]);
                    if (t.Length == 0 || t.Length > Corto || !Tratamiento().IsMatch(t) || Saludo().IsMatch(t) && !EsSoloTratamiento(t)) continue;
                    var p = parrafos[i];
                    Anotar("Destinatario", "destinatario", t + Continuacion(p, quitar: false));
                    Poner(p, 0, "{{destinatario}}");
                    QuitarContinuacion(p);
                    iPara = i;
                    break;
                }
                parrafos = body.Descendants<Paragraph>().ToList();
                iPara = parrafos.FindIndex(p => T(p).Contains("{{destinatario}}"));
                iAsunto = parrafos.FindIndex(p => T(p).Contains("{{asunto}}"));
                iDe = parrafos.FindIndex(p => T(p).Contains("{{remitente}}"));
            }

            // 3. Número y fecha: antes del cuerpo (lo primero que aparezca).
            var antesCuerpo = new[] { iPara, iAsunto, iDe }.Where(x => x >= 0).DefaultIfEmpty(Math.Min(parrafos.Count, 12)).Max();
            // Un poco después de los datos también («Fecha: …» debajo del asunto), sin pasar del saludo.
            for (var i = 0; i <= Math.Min(antesCuerpo + 3, parrafos.Count - 1); i++)
            {
                var p = parrafos[i];
                var t = T(p);
                if (i > antesCuerpo && Saludo().IsMatch(t)) break;
                if (t.Length == 0 || t.Length > Corto * 2 || i > antesCuerpo && t.Length > Corto) continue;
                if (iNumero < 0 && !YaVariable().IsMatch(t) && Codigo().Match(t) is { Success: true } mc && !Fecha().IsMatch(mc.Value) && mc.Value.Length >= 5)
                {
                    Anotar("Número del oficio", "consecutivo", mc.Value);
                    Reemplazar(p, mc.Index, mc.Length, "{{consecutivo}}");
                    iNumero = i;
                    t = T(p);
                }
                if (iFecha < 0 && Fecha().Match(t) is { Success: true } mf)
                {
                    Anotar("Fecha", "fecha", mf.Value);
                    Reemplazar(p, mf.Index, mf.Length, "{{fecha}}");
                    iFecha = i;
                }
            }

            // 4. Cuerpo: después del saludo (o de los datos) y antes de la despedida. Se trabaja con los bloques del cuerpo
            // del documento (párrafos y tablas de primer nivel), para no partir tablas del membrete.
            var bloques = body.ChildElements.Where(e => e is not SectionProperties).ToList();
            int Bloque(int iParrafo) => iParrafo < 0 ? -1 : bloques.FindIndex(b => b == parrafos[iParrafo] || b.Descendants<Paragraph>().Contains(parrafos[iParrafo]));
            var ultimoDato = new[] { Bloque(iPara), Bloque(iAsunto), Bloque(iDe), Bloque(iFecha), Bloque(iNumero) }.Max();
            for (var b = Math.Max(0, ultimoDato + 1); b < bloques.Count && b <= ultimoDato + 6; b++)
            {
                if (bloques[b] is not Paragraph bp) continue;
                var t = T(bp);
                if (t.Length == 0) continue;
                if (Saludo().IsMatch(t) && t.Length < 90) { iSaludo = b; Anotar("Saludo (se conserva)", "", t); }
                break;
            }
            var inicio = Math.Max(ultimoDato, iSaludo) + 1;
            while (inicio < bloques.Count && bloques[inicio] is Paragraph pv && T(pv).Length == 0) inicio++;
            var fin = -1;
            for (var b = inicio; b < bloques.Count; b++)
                if (bloques[b] is Paragraph pd && Despedida().IsMatch(T(pd))) { fin = b; break; }
            var finCuerpo = fin >= 0 ? fin : FinSinDespedida(bloques, inicio);
            while (finCuerpo > inicio && bloques[finCuerpo - 1] is Paragraph pv2 && T(pv2).Length == 0) finCuerpo--;
            if (ultimoDato >= 0 && inicio < finCuerpo)
            {
                var texto = string.Join(" ", bloques.Skip(inicio).Take(finCuerpo - inicio).Select(b => b is Paragraph bp ? T(bp) : "[tabla]"));
                Anotar("Cuerpo", CuerpoHtml.Variable, texto);
                var primero = bloques.Skip(inicio).Take(finCuerpo - inicio).OfType<Paragraph>().FirstOrDefault(x => T(x).Length > 0) ?? new Paragraph();
                var marca = ParrafoCon(primero, "{{" + CuerpoHtml.Variable + "}}");
                bloques[inicio].InsertBeforeSelf(marca);
                for (var b = inicio; b < finCuerpo; b++) bloques[b].Remove();
            }

            // 5. Firma: lo que sigue a la despedida hasta las copias o anexos (nombre, cargo, firma escaneada…).
            if (fin >= 0)
            {
                var resto = body.ChildElements.Where(e => e is not SectionProperties).ToList();
                var iDesp = resto.FindIndex(e => e is Paragraph p && Despedida().IsMatch(T(p)));
                if (iDesp >= 0) Anotar("Despedida (se conserva)", "", T((Paragraph)resto[iDesp]));
                var firma = new List<OpenXmlElement>();
                for (var b = iDesp + 1; iDesp >= 0 && b < resto.Count; b++)
                {
                    if (resto[b] is Paragraph p && Copias().IsMatch(T(p))) break;
                    firma.Add(resto[b]);
                }
                var conTexto = firma.Where(e => (e is Paragraph p ? T(p) : e.InnerText).Trim().Length > 0 || e.Descendants<Drawing>().Any()).ToList();
                if (conTexto.Count > 0)
                {
                    Anotar("Firma", DocumentoWord.VariableFirma, string.Join(" · ", conTexto.Select(e => e is Paragraph p ? T(p) : e.InnerText).Where(x => x.Trim().Length > 0)));
                    var modelo = conTexto.OfType<Paragraph>().FirstOrDefault() ?? new Paragraph();
                    var marca = ParrafoCon(modelo, "{{" + DocumentoWord.VariableFirma + "}}");
                    // Deja un renglón en blanco entre la despedida y la firma.
                    resto[iDesp].InsertAfterSelf(marca);
                    var blancoAlFinal = firma.Count > 0 && firma[^1] is Paragraph ult && T(ult).Length == 0 && !ult.Descendants<Drawing>().Any();
                    foreach (var e in firma) e.Remove();
                    marca.InsertBeforeSelf(new Paragraph());
                    // Si antes de las copias había un renglón en blanco, se conserva.
                    if (blancoAlFinal) marca.InsertAfterSelf(new Paragraph());
                }
            }
            d.MainDocumentPart!.Document!.Save();
        }
        return new ResultadoModelo(ms.ToArray(), elementos.OrderBy(e => Array.IndexOf(Orden, e.Elemento)).ToList());
    }

    /// <summary>Orden en que suelen ir las partes en un oficio (para mostrar lo reconocido).</summary>
    private static readonly string[] Orden = ["Número del oficio", "Fecha", "Remitente (De)", "Destinatario (Para)", "Destinatario", "Asunto", "Saludo (se conserva)", "Cuerpo", "Despedida (se conserva)", "Firma"];

    private static bool EsSoloTratamiento(string t) => t.Trim().TrimEnd(':', ',').Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 2;

    private static int FinSinDespedida(List<OpenXmlElement> bloques, int inicio)
    {
        // Sin despedida, el cuerpo llega hasta las copias o hasta el final.
        for (var b = inicio; b < bloques.Count; b++)
            if (bloques[b] is Paragraph p && Copias().IsMatch(TextoDe(p))) return b;
        return bloques.Count;
    }

    private static string Recortar(string s)
    {
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s.Length > 140 ? s[..140] + "…" : s;
    }

    /// <summary>Texto del párrafo, con los saltos de línea como espacios.</summary>
    public static string TextoDe(Paragraph p)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var e in p.Descendants())
        {
            if (e is Text t) sb.Append(t.Text);
            else if (e is Break or CarriageReturn) sb.Append(' ');
            else if (e is TabChar) sb.Append(' ');
        }
        return sb.ToString().Trim();
    }

    /// <summary>Párrafos que siguen al dato y son parte de él (nombre, cargo, institución): hasta un renglón vacío u otro dato.</summary>
    private static List<Paragraph> Siguientes(Paragraph p)
    {
        var r = new List<Paragraph>();
        for (var s = p.NextSibling(); s is Paragraph sp && r.Count < 5; s = sp.NextSibling())
        {
            var t = TextoDe(sp);
            if (t.Length == 0 || t.Length > Corto || YaVariable().IsMatch(t) || EtiquetaDe().IsMatch(t) || EtiquetaPara().IsMatch(t) || EtiquetaAsunto().IsMatch(t)
                || Saludo().IsMatch(t) || Fecha().IsMatch(t) || Despedida().IsMatch(t)) break;
            if (Presente().IsMatch(t)) break;
            r.Add(sp);
        }
        return r;
    }

    private static string Continuacion(Paragraph p, bool quitar)
    {
        var s = Siguientes(p);
        return s.Count == 0 ? "" : " · " + string.Join(" · ", s.Select(TextoDe));
    }

    private static void QuitarContinuacion(Paragraph p)
    {
        foreach (var s in Siguientes(p)) s.Remove();
    }

    /// <summary>Un párrafo nuevo con el formato del modelo (párrafo y primer tramo de texto) y solo la variable.</summary>
    private static Paragraph ParrafoCon(Paragraph modelo, string texto)
    {
        var p = new Paragraph();
        if (modelo.ParagraphProperties?.CloneNode(true) is ParagraphProperties pp)
        {
            pp.RemoveAllChildren<NumberingProperties>();
            pp.RemoveAllChildren<PageBreakBefore>();
            p.AppendChild(pp);
        }
        var r = new Run();
        if (modelo.Descendants<Run>().FirstOrDefault(x => x.Descendants<Text>().Any(t => t.Text.Trim().Length > 0))?.RunProperties?.CloneNode(true) is RunProperties rp)
        {
            rp.RemoveAllChildren<Bold>();
            r.AppendChild(rp);
        }
        r.AppendChild(new Text(texto) { Space = SpaceProcessingModeValues.Preserve });
        p.AppendChild(r);
        return p;
    }

    /// <summary>Piezas del párrafo en orden (texto, salto o tabulación) con su posición en <see cref="TextoDe"/>.</summary>
    private static (List<(OpenXmlElement E, int Inicio, int Largo)> Piezas, int Sangria) Mapa(Paragraph p)
    {
        var piezas = new List<(OpenXmlElement, int, int)>();
        var pos = 0;
        foreach (var e in p.Descendants())
        {
            var n = e switch { Text t => t.Text.Length, Break or CarriageReturn or TabChar => 1, _ => -1 };
            if (n < 0) continue;
            piezas.Add((e, pos, n));
            pos += n;
        }
        var crudo = string.Concat(piezas.Select(x => x.Item1 is Text t ? t.Text : " "));
        return (piezas, crudo.Length - crudo.TrimStart().Length);
    }

    /// <summary>
    /// Deja el texto hasta <paramref name="desde"/> (la etiqueta «De: », con su formato) y en lugar del valor pone la
    /// variable, con el formato que tenía el valor. Se quitan los saltos de línea que traía el valor.
    /// </summary>
    private static void Poner(Paragraph p, int desde, string variable)
    {
        var (piezas, sangria) = Mapa(p);
        var corte = sangria + desde;
        Text? destino = null;
        var quitar = new List<OpenXmlElement>();
        foreach (var (e, ini, n) in piezas)
        {
            if (ini + n <= corte) continue;
            if (destino is null && e is Text t)
            {
                t.Text = (ini >= corte ? "" : t.Text[..(corte - ini)]) + variable;
                t.Space = SpaceProcessingModeValues.Preserve;
                destino = t;
            }
            else if (e is Text t2) t2.Text = "";
            else quitar.Add(e);
        }
        if (destino is null)
        {
            var ultimo = piezas.Select(x => x.E).OfType<Text>().LastOrDefault();
            if (ultimo is null) { p.AppendChild(new Run(new Text(variable) { Space = SpaceProcessingModeValues.Preserve })); return; }
            ultimo.Text += (ultimo.Text.Length == 0 || char.IsWhiteSpace(ultimo.Text[^1]) ? "" : " ") + variable;
            ultimo.Space = SpaceProcessingModeValues.Preserve;
            destino = ultimo;
        }
        // Saltos y tabulaciones que venían después (el valor de varias líneas) se quitan; los de la etiqueta se conservan.
        foreach (var e in quitar) e.Remove();
    }

    /// <summary>Cambia un trozo del texto del párrafo (por posición en <see cref="TextoDe"/>) por la variable, conservando el formato.</summary>
    private static void Reemplazar(Paragraph p, int inicio, int largo, string variable)
    {
        var (piezas, sangria) = Mapa(p);
        int desde = sangria + inicio, hasta = desde + largo;
        var puesto = false;
        foreach (var (e, ini, n) in piezas)
        {
            int a = Math.Max(desde, ini), b = Math.Min(hasta, ini + n);
            if (a >= b) continue;
            if (e is Text t)
            {
                t.Text = t.Text[..(a - ini)] + (puesto ? "" : variable) + t.Text[(b - ini)..];
                t.Space = SpaceProcessingModeValues.Preserve;
                puesto = true;
            }
            else if (puesto) e.Remove();
        }
    }
}
