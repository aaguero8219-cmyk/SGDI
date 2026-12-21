using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.Configuration;
using Sgdi.Dominio.Acuerdos;

namespace Sgdi.Infraestructura.Ia;

/// <summary>Un tramo reconocido: inicio y duración en milisegundos, hablante («1», «2»… o null si el servicio no separa voces).</summary>
public sealed record SegmentoTranscrito(long Inicio, long Duracion, string? Hablante, string Texto);

public sealed record ResultadoTranscripcion(IReadOnlyList<SegmentoTranscrito> Segmentos, int? DuracionSegundos);

/// <summary>
/// Transcripción de grabaciones de sesiones. Tres proveedores, elegidos en Integraciones › Transcripción de audio:
/// <list type="bullet">
/// <item>Azure AI Speech, transcripción rápida: separa voces, admite la lista de nombres y siglas, audio de hasta 5 horas y 500 MB.</item>
/// <item>Azure OpenAI: gpt-4o-transcribe-diarize (separa voces) o gpt-4o-transcribe / whisper; archivos de hasta 25 MB.</item>
/// <item>Servidor propio compatible con la API de OpenAI (faster-whisper, whisper.cpp…): el audio no sale de la institución.</item>
/// </list>
/// Con la clave vacía se usa la identidad del servidor (Entra ID); en Speech eso exige el subdominio propio del recurso.
/// </summary>
public sealed class ClienteTranscripcion(HttpClient http, IConfiguration config)
{
    public const string Seccion = "Transcripcion";
    public const string VersionSpeech = "2025-10-15";
    public const long MaximoSpeech = 500L * 1024 * 1024;
    public const long MaximoOpenAi = 25L * 1024 * 1024;
    private static readonly TokenCredential Identidad = new DefaultAzureCredential();

    private string? V(string k) => config[$"{Seccion}:{k}"] is { Length: > 0 } v ? v.Trim() : null;

    public ProveedorTranscripcion Proveedor => Enum.TryParse<ProveedorTranscripcion>(V("Proveedor"), true, out var p) ? p : ProveedorTranscripcion.AzureSpeech;
    public bool Configurado => V("Endpoint") is not null && (Proveedor == ProveedorTranscripcion.AzureSpeech || V("Modelo") is not null);
    public long Maximo => Proveedor == ProveedorTranscripcion.AzureOpenAI ? MaximoOpenAi : MaximoSpeech;

    public Task<ResultadoTranscripcion> TranscribirAsync(Stream audio, string archivo, string tipoContenido, IReadOnlyList<string> frases, CancellationToken ct)
        => TranscribirAsync(http, Valores(), audio, archivo, tipoContenido, frases, ct);

    private static readonly string[] Campos = ["Proveedor", "Endpoint", "Clave", "Modelo", "Idioma", "MaximoHablantes", "VersionApi", "Frases"];

    private Dictionary<string, string?> Valores() => Campos.ToDictionary(k => k, V);

    private static async Task<ResultadoTranscripcion> TranscribirAsync(HttpClient http, IReadOnlyDictionary<string, string?> v, Stream audio, string archivo,
        string tipoContenido, IReadOnlyList<string> frases, CancellationToken ct)
    {
        var proveedor = Enum.TryParse<ProveedorTranscripcion>(v.GetValueOrDefault("Proveedor"), true, out var p) ? p : ProveedorTranscripcion.AzureSpeech;
        var endpoint = Endpoint(proveedor, v.GetValueOrDefault("Endpoint"));
        var clave = v.GetValueOrDefault("Clave");
        var idioma = v.GetValueOrDefault("Idioma") is { Length: > 0 } i ? i : "es-CR";
        var hablantes = int.TryParse(v.GetValueOrDefault("MaximoHablantes"), out var h) && h is >= 2 and <= 35 ? h : 12;
        var todas = frases.Concat((v.GetValueOrDefault("Frases") ?? "").Split([';', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Where(x => x.Length is > 1 and <= 100).Distinct(StringComparer.OrdinalIgnoreCase).Take(500).ToList();

        using var contenido = new MultipartFormDataContent();
        var parte = new StreamContent(audio);
        parte.Headers.ContentType = MediaTypeHeaderValue.TryParse(tipoContenido, out var tc) ? tc : new MediaTypeHeaderValue("application/octet-stream");
        string url;
        if (proveedor == ProveedorTranscripcion.AzureSpeech)
        {
            url = $"{endpoint}/speechtotext/transcriptions:transcribe?api-version={VersionSpeech}";
            var definicion = new JsonObject
            {
                ["locales"] = new JsonArray(idioma),
                ["diarization"] = new JsonObject { ["enabled"] = true, ["maxSpeakers"] = hablantes },
                ["profanityFilterMode"] = "None",
            };
            if (todas.Count > 0) definicion["phraseList"] = new JsonObject { ["phrases"] = new JsonArray(todas.Select(x => (JsonNode)x!).ToArray()) };
            contenido.Add(parte, "audio", archivo);
            contenido.Add(new StringContent(definicion.ToJsonString(), Encoding.UTF8, "application/json"), "definition");
        }
        else
        {
            var modelo = v.GetValueOrDefault("Modelo") ?? throw new InvalidOperationException("Indique el modelo o despliegue de transcripción.");
            var separa = modelo.Contains("diarize", StringComparison.OrdinalIgnoreCase);
            url = proveedor == ProveedorTranscripcion.AzureOpenAI
                ? $"{endpoint}/openai/deployments/{Uri.EscapeDataString(modelo)}/audio/transcriptions?api-version={Uri.EscapeDataString(v.GetValueOrDefault("VersionApi") is { Length: > 0 } ver ? ver : "2025-03-01-preview")}"
                : $"{endpoint}/v1/audio/transcriptions";
            contenido.Add(parte, "file", archivo);
            contenido.Add(new StringContent(modelo), "model");
            contenido.Add(new StringContent(idioma.Split('-')[0]), "language");
            // Diarize: segmentos con hablante. Whisper y los servidores propios: segmentos con tiempo. gpt-4o-transcribe: solo texto.
            var formato = separa ? "diarized_json" : proveedor == ProveedorTranscripcion.ServidorPropio || modelo.Contains("whisper", StringComparison.OrdinalIgnoreCase) ? "verbose_json" : "json";
            contenido.Add(new StringContent(formato), "response_format");
            if (separa) contenido.Add(new StringContent("auto"), "chunking_strategy");
            else if (todas.Count > 0) contenido.Add(new StringContent("Vocabulario: " + string.Join(", ", todas.Take(80)) + "."), "prompt");
        }

        using var m = new HttpRequestMessage(HttpMethod.Post, url) { Content = contenido };
        await AutenticarAsync(m, proveedor, clave, ct);
        using var r = await http.SendAsync(m, HttpCompletionOption.ResponseContentRead, ct);
        var texto = await r.Content.ReadAsStringAsync(ct);
        if (!r.IsSuccessStatusCode) throw new InvalidOperationException($"El servicio de transcripción respondió {(int)r.StatusCode}: {Detalle(texto)}");
        var j = JsonNode.Parse(texto) ?? throw new InvalidOperationException("Respuesta vacía del servicio de transcripción.");
        return proveedor == ProveedorTranscripcion.AzureSpeech ? LeerSpeech(j) : LeerOpenAi(j);
    }

    /// <summary>Speech acepta la URL del recurso o solo la región («eastus2»); OpenAI y el servidor propio, la URL.</summary>
    internal static string Endpoint(ProveedorTranscripcion p, string? e)
    {
        e = e?.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(e)) throw new InvalidOperationException("Indique la dirección del servicio de transcripción.");
        if (p == ProveedorTranscripcion.AzureSpeech && !e.Contains("://") && e.All(c => char.IsAsciiLetterOrDigit(c))) return $"https://{e.ToLowerInvariant()}.api.cognitive.microsoft.com";
        if (!Uri.TryCreate(e, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && !(p == ProveedorTranscripcion.ServidorPropio && u.Scheme == Uri.UriSchemeHttp)))
            throw new InvalidOperationException("La dirección del servicio debe ser una URL https (http solo para un servidor propio en la red interna).");
        return e;
    }

    private static async Task AutenticarAsync(HttpRequestMessage m, ProveedorTranscripcion p, string? clave, CancellationToken ct)
    {
        if (p == ProveedorTranscripcion.ServidorPropio)
        {
            if (!string.IsNullOrEmpty(clave)) m.Headers.Authorization = new AuthenticationHeaderValue("Bearer", clave);
            return;
        }
        if (!string.IsNullOrEmpty(clave))
        {
            m.Headers.Add(p == ProveedorTranscripcion.AzureSpeech ? "Ocp-Apim-Subscription-Key" : "api-key", clave);
            return;
        }
        var token = await Identidad.GetTokenAsync(new TokenRequestContext(["https://cognitiveservices.azure.com/.default"]), ct);
        m.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
    }

    private static string Detalle(string texto)
    {
        string? d = null;
        try
        {
            var j = texto.Length > 0 && texto[0] == '{' ? JsonNode.Parse(texto) : null;
            d = j?["error"]?["message"]?.GetValue<string>() ?? j?["message"]?.GetValue<string>() ?? j?["error"]?["innerError"]?["message"]?.GetValue<string>();
        }
        catch (JsonException) { }
        catch (InvalidOperationException) { }
        d ??= texto;
        return d.Length > 300 ? d[..300] : d;
    }

    /// <summary>Respuesta de la transcripción rápida de Speech: phrases[] con offsetMilliseconds, durationMilliseconds, speaker y text.</summary>
    public static ResultadoTranscripcion LeerSpeech(JsonNode j)
    {
        var lista = new List<SegmentoTranscrito>();
        foreach (var f in j["phrases"]?.AsArray() ?? [])
        {
            var t = f?["text"]?.GetValue<string>()?.Trim();
            if (string.IsNullOrEmpty(t)) continue;
            lista.Add(new SegmentoTranscrito(Numero(f!["offsetMilliseconds"]), Numero(f["durationMilliseconds"]), Hablante(f["speaker"]), t));
        }
        var total = Numero(j["durationMilliseconds"]);
        return new ResultadoTranscripcion(lista.OrderBy(s => s.Inicio).ToList(), total > 0 ? (int)(total / 1000) : null);
    }

    /// <summary>Respuesta de OpenAI: segments[] (start/end en segundos, speaker si separa voces) o solo text.</summary>
    public static ResultadoTranscripcion LeerOpenAi(JsonNode j)
    {
        var lista = new List<SegmentoTranscrito>();
        foreach (var s in j["segments"]?.AsArray() ?? [])
        {
            var t = s?["text"]?.GetValue<string>()?.Trim();
            if (string.IsNullOrEmpty(t)) continue;
            var ini = (long)(Decimal(s!["start"]) * 1000);
            var fin = (long)(Decimal(s["end"]) * 1000);
            lista.Add(new SegmentoTranscrito(ini, Math.Max(0, fin - ini), Hablante(s["speaker"]), t));
        }
        if (lista.Count == 0 && j["text"]?.GetValue<string>()?.Trim() is { Length: > 0 } todo)
            lista.Add(new SegmentoTranscrito(0, 0, null, todo));
        var dur = Decimal(j["duration"]);
        return new ResultadoTranscripcion(lista.OrderBy(s => s.Inicio).ToList(), dur > 0 ? (int)dur : null);
    }

    private static long Numero(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? (long)d : 0;
    private static double Decimal(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d
        : n is JsonValue s && s.TryGetValue<string>(out var t) && double.TryParse(t, CultureInfo.InvariantCulture, out var x) ? x : 0;

    /// <summary>Speech devuelve el hablante como número (1, 2…); OpenAI como texto («A», «speaker_0»). Se normaliza a texto corto.</summary>
    private static string? Hablante(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<int>(out var i)) return i.ToString(CultureInfo.InvariantCulture);
        var s = v.TryGetValue<string>(out var t) ? t.Trim() : null;
        if (string.IsNullOrEmpty(s)) return null;
        s = s.Replace("speaker_", "", StringComparison.OrdinalIgnoreCase).Replace("speaker ", "", StringComparison.OrdinalIgnoreCase);
        return s.Length > 20 ? s[..20] : s;
    }

    /// <summary>Prueba de la pantalla de Integraciones: transcribe un segundo de silencio con los valores escritos.</summary>
    public static async Task<string> ProbarAsync(IReadOnlyDictionary<string, string?> v, CancellationToken ct)
    {
        var proveedor = Enum.TryParse<ProveedorTranscripcion>(v.GetValueOrDefault("Proveedor"), true, out var p) ? p : ProveedorTranscripcion.AzureSpeech;
        Endpoint(proveedor, v.GetValueOrDefault("Endpoint"));
        if (proveedor != ProveedorTranscripcion.AzureSpeech && string.IsNullOrWhiteSpace(v.GetValueOrDefault("Modelo")))
            throw new InvalidOperationException("Indique el modelo o despliegue de transcripción.");
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        await using var audio = new MemoryStream(Silencio());
        await TranscribirAsync(http, v, audio, "prueba.wav", "audio/wav", [], ct);
        return proveedor switch
        {
            ProveedorTranscripcion.AzureSpeech => $"Azure AI Speech responde (idioma {(v.GetValueOrDefault("Idioma") is { Length: > 0 } i ? i : "es-CR")}, con separación de voces).",
            ProveedorTranscripcion.AzureOpenAI => $"Azure OpenAI responde con «{v["Modelo"]}».",
            _ => $"El servidor propio responde con «{v["Modelo"]}».",
        };
    }

    /// <summary>WAV PCM de 16 kHz, mono, 16 bits, con un segundo de silencio.</summary>
    public static byte[] Silencio()
    {
        const int muestras = 16000;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + muestras * 2); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(16000); w.Write(32000); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(muestras * 2); w.Write(new byte[muestras * 2]);
        w.Flush();
        return ms.ToArray();
    }
}
