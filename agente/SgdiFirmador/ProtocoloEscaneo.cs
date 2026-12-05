using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sgdi.Firmador;

public sealed record SesionEscaneo(string Lote, string Descripcion, string Destino, string NivelAcceso, string? Persona, DateTimeOffset VenceEn,
    string VersionMinima, bool Ia, int MaxPaginas, int PaginasRecibidas);

/// <summary>Cómo se separan los documentos de un escaneo (los mismos nombres que usa el servidor).</summary>
public enum ModoSeparacion { Ia, Unico, HojaSeparadora, CadaN }

/// <summary>Una página lista para enviar: la imagen JPEG, su miniatura y si está en blanco.</summary>
public sealed record PaginaParaEnviar(int Numero, string RutaJpeg, byte[] Miniatura, bool EnBlanco, int Dpi);

/// <summary>Envío de un escaneo al servidor: las páginas por tandas (el proxy acepta hasta 50 MB por pedido) y el cierre.</summary>
public static class ProtocoloEscaneo
{
    private const long MaxTanda = 35L * 1024 * 1024;
    private const int MaxPaginasTanda = 25;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static async Task<SesionEscaneo> SesionAsync(HttpClient c, string token, CancellationToken ct)
        => await LeerAsync<SesionEscaneo>(await c.GetAsync($"api/agente/escaneos/{token}", ct), ct);

    /// <summary>Envía todas las páginas; informa el avance (páginas enviadas) después de cada tanda.</summary>
    public static async Task EnviarPaginasAsync(HttpClient c, string token, string codigo, IReadOnlyList<PaginaParaEnviar> paginas, IProgress<int> avance, CancellationToken ct)
    {
        var enviadas = 0;
        var tanda = new List<PaginaParaEnviar>();
        long tamano = 0;
        foreach (var p in paginas)
        {
            var largo = new FileInfo(p.RutaJpeg).Length + p.Miniatura.Length;
            if (tanda.Count > 0 && (tamano + largo > MaxTanda || tanda.Count >= MaxPaginasTanda))
            {
                await TandaAsync(c, token, codigo, tanda, ct);
                enviadas += tanda.Count;
                avance.Report(enviadas);
                tanda.Clear();
                tamano = 0;
            }
            tanda.Add(p);
            tamano += largo;
        }
        if (tanda.Count > 0)
        {
            await TandaAsync(c, token, codigo, tanda, ct);
            avance.Report(enviadas + tanda.Count);
        }
    }

    private static async Task TandaAsync(HttpClient c, string token, string codigo, List<PaginaParaEnviar> tanda, CancellationToken ct)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(JsonSerializer.Serialize(tanda.Select(p => new { numero = p.Numero, enBlanco = p.EnBlanco, dpi = p.Dpi }), Json)), "datos");
        var flujos = new List<Stream>();
        try
        {
            foreach (var p in tanda)
            {
                var f = File.OpenRead(p.RutaJpeg);
                flujos.Add(f);
                var img = new StreamContent(f);
                img.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
                form.Add(img, $"pagina-{p.Numero}", $"p{p.Numero:0000}.jpg");
                var min = new ByteArrayContent(p.Miniatura);
                min.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
                form.Add(min, $"miniatura-{p.Numero}", $"m{p.Numero:0000}.jpg");
            }
            using var req = new HttpRequestMessage(HttpMethod.Post, $"api/agente/escaneos/{token}/paginas") { Content = form };
            req.Headers.Add("X-Codigo-Escaneo", codigo);
            await LeerAsync<JsonElement>(await c.SendAsync(req, ct), ct);
        }
        finally
        {
            foreach (var f in flujos) await f.DisposeAsync();
        }
    }

    public static async Task<int> FinalizarAsync(HttpClient c, string token, string codigo, ModoSeparacion modo, int? cadaN, bool quitarEnBlanco, string? dispositivo,
        int total, CancellationToken ct)
    {
        var r = await c.PostAsJsonAsync($"api/agente/escaneos/{token}/finalizar",
            new { modo, cadaN, quitarEnBlanco, dispositivo, versionAgente = Protocolo.Version, codigo, total }, Json, ct);
        var j = await LeerAsync<JsonElement>(r, ct);
        return j.TryGetProperty("paginas", out var p) ? p.GetInt32() : 0;
    }

    private static async Task<T> LeerAsync<T>(HttpResponseMessage r, CancellationToken ct)
    {
        if (r.IsSuccessStatusCode) return (await r.Content.ReadFromJsonAsync<T>(Json, ct))!;
        string mensaje;
        try { mensaje = (await r.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("detail").GetString() ?? r.ReasonPhrase ?? "Error"; }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { mensaje = $"El servidor respondió {(int)r.StatusCode}."; }
        throw new ErrorAgente(mensaje);
    }
}
