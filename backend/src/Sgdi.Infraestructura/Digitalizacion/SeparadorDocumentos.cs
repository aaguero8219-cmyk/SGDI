using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Sgdi.Dominio.Archivo;
using Sgdi.Infraestructura.Ia;

namespace Sgdi.Infraestructura.Digitalizacion;

public sealed record Tramo(int Desde, int Hasta);
public sealed record PaginaAnalisis(int Numero, string? Texto, byte[]? Miniatura);
public sealed record OpcionTipo(string Codigo, string Nombre);
public sealed record DocumentoDetectado(int Desde, int Hasta, string? Titulo = null, string? TipoDocumental = null, DateOnly? Fecha = null, string? Remitente = null,
    string? Asunto = null, string? PalabrasClave = null, double? Confianza = null, string? Nota = null);

/// <summary>
/// Decide dónde empieza y termina cada documento de una captura: por regla (un solo documento, cada N páginas, hojas
/// separadoras en blanco) o con IA, que además propone título, tipo, fecha, remitente y asunto de cada uno.
/// </summary>
public static class SeparadorDocumentos
{
    /// <summary>Hasta cuántas páginas se envían también como imagen (miniatura en detalle bajo) a la IA.</summary>
    public const int MaxImagenesIa = 50;

    /// <summary>Tramos por regla, numerados sobre las páginas que se conservan (sin las hojas en blanco descartadas).</summary>
    /// <param name="enBlanco">Una entrada por página escaneada, en orden.</param>
    /// <param name="quitarEnBlanco">Si las hojas en blanco se descartan (las separadoras siempre se descartan).</param>
    public static List<Tramo> PorRegla(ModoSeparacion modo, IReadOnlyList<bool> enBlanco, bool quitarEnBlanco, int? cadaN)
    {
        var descartar = modo == ModoSeparacion.HojaSeparadora || quitarEnBlanco;
        var conservadas = descartar ? enBlanco.Count(b => !b) : enBlanco.Count;
        if (conservadas == 0) return [];
        switch (modo)
        {
            case ModoSeparacion.CadaN when cadaN is > 0:
                var l = new List<Tramo>();
                for (var d = 1; d <= conservadas; d += cadaN.Value) l.Add(new Tramo(d, Math.Min(conservadas, d + cadaN.Value - 1)));
                return l;
            case ModoSeparacion.HojaSeparadora:
                var tramos = new List<Tramo>();
                int? inicio = null;
                var n = 0;
                foreach (var blanca in enBlanco)
                {
                    if (blanca)
                    {
                        if (inicio is not null) { tramos.Add(new Tramo(inicio.Value, n)); inicio = null; }
                        continue;
                    }
                    n++;
                    inicio ??= n;
                }
                if (inicio is not null) tramos.Add(new Tramo(inicio.Value, n));
                return tramos;
            default:
                return [new Tramo(1, conservadas)];
        }
    }

    /// <summary>Los tramos son válidos si cubren de 1 a total, en orden, sin huecos ni solapes.</summary>
    public static bool Validos(IReadOnlyList<Tramo> tramos, int total)
    {
        if (tramos.Count == 0 || tramos[0].Desde != 1 || tramos[^1].Hasta != total) return false;
        for (var i = 0; i < tramos.Count; i++)
        {
            if (tramos[i].Desde > tramos[i].Hasta) return false;
            if (i > 0 && tramos[i].Desde != tramos[i - 1].Hasta + 1) return false;
        }
        return true;
    }

    /// <summary>
    /// Pide a la IA la separación (si <paramref name="fijos"/> es null) y los datos de cada documento. Lo que la IA devuelve
    /// se valida: tipos que no existen, fechas imposibles o tramos que no cubren todas las páginas se descartan.
    /// </summary>
    public static async Task<List<DocumentoDetectado>> AnalizarAsync(ClienteIa ia, IReadOnlyList<PaginaAnalisis> paginas, IReadOnlyList<OpcionTipo> tipos,
        IReadOnlyList<Tramo>? fijos, string contexto, DateOnly hoy, CancellationToken ct)
    {
        var total = paginas.Count;
        var instrucciones = new StringBuilder("""
            Eres archivista y preparas la digitalización de documentos de archivo. Recibes las páginas escaneadas, en orden, con el
            texto reconocido por OCR de cada una (puede tener errores) y, si vienen, sus miniaturas en el mismo orden.
            """).AppendLine();
        if (fijos is null)
            instrucciones.AppendLine("""
                Separa las páginas en documentos. Un documento nuevo empieza donde aparece un membrete o encabezado nuevo, un número de
                oficio o consecutivo distinto, una nueva fecha y destinatario, un formulario o acta distinta, una portada o carátula.
                Las páginas de continuación (segundas hojas, anexos que el propio documento menciona, firmas, reversos) van con su documento.
                Si dudas, no partas: es mejor un documento con un anexo que dos documentos incompletos.
                """);
        else
            instrucciones.AppendLine("Los documentos ya están separados en estos tramos de páginas (no los cambies; solo describe cada uno, en el mismo orden): "
                + string.Join(", ", fijos.Select(t => $"{t.Desde}-{t.Hasta}")) + ".");
        instrucciones.AppendLine($$"""
            Devuelve un JSON {"documentos":[{"desde":1,"hasta":2,"titulo":"...","tipoDocumental":"CÓDIGO","fechaDocumento":"AAAA-MM-DD",
            "remitente":"...","asunto":"...","palabrasClave":"a, b","confianza":0.9,"motivo":"..."}]}.
            - desde/hasta: páginas de 1 a {{total}}; los tramos van en orden, sin huecos ni solapes y cubren todas las páginas.
            - titulo: breve y descriptivo, como lo titularía un archivista (por ejemplo «Oficio DAF-123-2026 sobre compra de equipo»).
            - tipoDocumental: un código de la lista, o null.
            - fechaDocumento: la fecha del documento si aparece; remitente: persona u organización que lo emite; asunto: una oración.
            - palabrasClave: hasta 5, separadas por coma. confianza: de 0 a 1, qué tan seguro estás de la separación y de los datos.
            - motivo: en pocas palabras, por qué el documento empieza en esa página.
            Usa null en lo que no aparezca: no inventes datos.
            Tipos documentales (código: nombre): {{string.Join("; ", tipos.Select(t => $"{t.Codigo}: {t.Nombre}"))}}
            """);
        if (!string.IsNullOrWhiteSpace(contexto)) instrucciones.AppendLine("Contexto del lote: " + contexto);

        var porPagina = Math.Clamp(60_000 / Math.Max(1, total), 250, 1500);
        var datos = new StringBuilder($"Total de páginas: {total}\n");
        foreach (var p in paginas)
        {
            var t = p.Texto ?? "";
            datos.Append("\n--- Página ").Append(p.Numero).Append(" ---\n").Append(string.IsNullOrWhiteSpace(t) ? "(sin texto reconocido)" : t.Length > porPagina ? t[..porPagina] : t).Append('\n');
        }
        var imagenes = total <= MaxImagenesIa && paginas.All(p => p.Miniatura is { Length: > 0 }) ? paginas.Select(p => p.Miniatura!).ToList() : [];
        var j = await ia.JsonAsync(instrucciones.ToString(), datos.ToString(), imagenes, ct, maximoTokens: 12_000);
        return Interpretar(j, total, fijos, tipos.Select(t => t.Codigo).ToHashSet(StringComparer.OrdinalIgnoreCase), hoy);
    }

    /// <summary>Convierte la respuesta de la IA en documentos válidos (o un solo documento si la separación no sirve).</summary>
    public static List<DocumentoDetectado> Interpretar(JsonObject j, int total, IReadOnlyList<Tramo>? fijos, HashSet<string> tipos, DateOnly hoy)
    {
        var arr = (j["documentos"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        DocumentoDetectado Datos(JsonObject? o, Tramo t, string? nota = null) => new(t.Desde, t.Hasta,
            Texto(o?["titulo"], 300), Tipo(o?["tipoDocumental"], tipos), Fecha(o?["fechaDocumento"], hoy), Texto(o?["remitente"], 300), Texto(o?["asunto"], 2000),
            Texto(o?["palabrasClave"], 500), Confianza(o?["confianza"]), nota ?? Texto(o?["motivo"], 500));

        if (fijos is not null)
            return fijos.Select((t, i) => Datos(i < arr.Count ? arr[i] : null, t)).ToList();

        var tramos = arr.Select(o => new Tramo(Entero(o["desde"]) ?? 0, Entero(o["hasta"]) ?? 0)).ToList();
        if (Validos(tramos, total)) return arr.Select((o, i) => Datos(o, tramos[i])).ToList();
        // Separación inválida: un solo documento, con una confianza baja para que se revise.
        var unico = Datos(arr.FirstOrDefault(), new Tramo(1, total), "La IA no devolvió una separación válida: revise y divida a mano si hace falta.");
        return [unico with { Confianza = Math.Min(unico.Confianza ?? 0.3, 0.3) }];
    }

    private static string? Texto(JsonNode? n, int max)
    {
        if (n is not JsonValue v || !v.TryGetValue<string>(out var s) || string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        return s.Length <= max ? s : s[..max];
    }

    private static string? Tipo(JsonNode? n, HashSet<string> tipos)
        => Texto(n, 60) is { } t && tipos.TryGetValue(t, out var real) ? real : null;

    private static DateOnly? Fecha(JsonNode? n, DateOnly hoy)
        => Texto(n, 10) is { } t && DateOnly.TryParseExact(t, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f)
           && f.Year >= 1800 && f <= hoy.AddDays(1) ? f : null;

    private static double? Confianza(JsonNode? n)
        => n is JsonValue v && (v.TryGetValue<double>(out var d) || (v.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)))
            ? Math.Clamp(d, 0, 1) : null;

    private static int? Entero(JsonNode? n)
        => n is JsonValue v && (v.TryGetValue<int>(out var i) || (v.TryGetValue<double>(out var d) && (i = (int)d) == d)) ? i : null;
}
