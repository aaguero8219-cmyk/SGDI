using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;

namespace Sgdi.Infraestructura.FirmaDigital;

public sealed record PaqueteCreado(string Codigo, string UrlFirma);
public sealed record EnlaceFirma(string UrlFirma, DateTimeOffset? Expira);
public sealed record DocumentoPaquete(int Orden, string? NombreArchivo, string Estado, string? MotivoRechazo, string? Sha256);
public sealed record EstadoPaquete(string Codigo, string? ReferenciaExterna, string Estado, IReadOnlyList<DocumentoPaquete> Documentos);

public sealed class RubricaException(string mensaje, int estado) : Exception(mensaje)
{
    public int Estado { get; } = estado;
}

/// <summary>
/// Cliente de RÚBRICA (firma digital con la tarjeta de la persona). El dominio se parametriza en Integraciones
/// (<c>Rubrica:Url</c>, por omisión https://firma.crinnovasoft.com). Dos usos, cada uno con su credencial:
/// <list type="bullet">
/// <item>Ingreso: OpenID Connect con PKCE (<c>Rubrica:ClienteId</c> y <c>Rubrica:ClienteSecreto</c>); la identidad es la cédula.</item>
/// <item>Firma de documentos: API de integración con <c>X-Api-Key</c> (<c>Rubrica:ClaveApi</c>); la entrega llega firmada con
/// HMAC-SHA256 usando <c>Rubrica:SecretoAvisos</c>.</item>
/// </list>
/// </summary>
public sealed class ClienteRubrica(HttpClient http, IConfiguration config)
{
    public const string NombreCliente = "rubrica";
    public const string UrlPorDefecto = "https://firma.crinnovasoft.com";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Url => (string.IsNullOrWhiteSpace(config["Rubrica:Url"]) ? UrlPorDefecto : config["Rubrica:Url"]!).Trim().TrimEnd('/');
    /// <summary>Emisor OpenID Connect: la URL con la barra final.</summary>
    public string Emisor => Url + "/";
    public string? ClienteId => config["Rubrica:ClienteId"];
    public string? ClienteSecreto => config["Rubrica:ClienteSecreto"];
    public string? UrlRetorno => config["Rubrica:UrlRetorno"];
    public bool IngresoConfigurado => !string.IsNullOrWhiteSpace(ClienteId);
    public bool FirmaConfigurada => !string.IsNullOrWhiteSpace(config["Rubrica:ClaveApi"]);
    public bool AvisosConfigurados => !string.IsNullOrWhiteSpace(config["Rubrica:SecretoAvisos"]);

    private HttpRequestMessage Pedido(HttpMethod metodo, string ruta, HttpContent? cuerpo = null)
    {
        if (!FirmaConfigurada) throw new RubricaException("La firma con RÚBRICA no está configurada (Integraciones › RÚBRICA: clave de API).", 503);
        var m = new HttpRequestMessage(metodo, Url + ruta) { Content = cuerpo };
        m.Headers.Add("X-Api-Key", config["Rubrica:ClaveApi"]);
        m.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return m;
    }

    private async Task<HttpResponseMessage> EnviarAsync(HttpRequestMessage m, CancellationToken ct)
    {
        HttpResponseMessage r;
        try { r = await http.SendAsync(m, ct); }
        catch (HttpRequestException ex) { throw new RubricaException($"No se pudo contactar a RÚBRICA ({ex.Message}).", 503); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new RubricaException("RÚBRICA no respondió a tiempo.", 504); }
        if (r.IsSuccessStatusCode) return r;
        var texto = await r.Content.ReadAsStringAsync(ct);
        string? error = null;
        try { error = JsonNode.Parse(texto)?["error"]?.GetValue<string>(); } catch (JsonException) { }
        var estado = (int)r.StatusCode;
        r.Dispose();
        throw new RubricaException(estado switch
        {
            401 => "RÚBRICA rechazó la clave de API (revise Integraciones › RÚBRICA).",
            429 => "RÚBRICA está recibiendo demasiadas solicitudes; intente en un minuto.",
            _ => $"RÚBRICA respondió {estado}: {error ?? (texto.Length > 200 ? texto[..200] : texto)}",
        }, estado == 400 ? 409 : 502);
    }

    /// <summary>
    /// Salud y huella del despliegue de RÚBRICA, con sus direcciones públicas (sin clave): <c>/health</c>, la versión del script de
    /// integración, la del agente de firma y el paquete de la interfaz. Si la huella cambia, RÚBRICA se volvió a publicar y
    /// conviene probar una firma: así se detectó que una publicación había perdido un arreglo.
    /// </summary>
    public async Task<(bool Sano, string? Huella, string Detalle)> DespliegueAsync(CancellationToken ct)
    {
        async Task<string?> Texto(string ruta)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(20));
                using var r = await http.GetAsync(Url + ruta, cts.Token);
                return r.IsSuccessStatusCode ? await r.Content.ReadAsStringAsync(cts.Token) : null;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { return null; }
        }
        var salud = await Texto("/health");
        string? Campo(string? json, string k) { try { return json is null ? null : JsonNode.Parse(json)?[k]?.ToString(); } catch (JsonException) { return null; } }
        var estado = Campo(salud, "status");
        var motor = Campo(salud, "motorDss");
        var sano = string.Equals(estado, "ok", StringComparison.OrdinalIgnoreCase) && (motor is null || string.Equals(motor, "ok", StringComparison.OrdinalIgnoreCase));
        var integracion = Campo(await Texto("/integracion/rubrica.json"), "version");
        var agente = Campo(await Texto("/api/agente/version"), "version");
        var portada = await Texto("/");
        var interfaz = portada is null ? null : System.Text.RegularExpressions.Regex.Match(portada, @"main-([A-Za-z0-9]+)\.js").Groups[1].Value;
        var partes = new[] { integracion is null ? null : "integración " + integracion, agente is null ? null : "agente " + agente,
            string.IsNullOrEmpty(interfaz) ? null : "interfaz " + interfaz }.Where(x => x is not null).ToList();
        var huella = partes.Count == 0 ? null : string.Join(" · ", partes);
        var detalle = salud is null ? "RÚBRICA no respondió." : sano ? "RÚBRICA responde y su motor de firma está en línea." : $"RÚBRICA responde con problemas (estado {estado ?? "?"}, motor {motor ?? "?"}).";
        return (sano, huella, detalle);
    }

    /// <summary>Comprueba la clave de API. Devuelve el nombre del sistema y la URL de retorno permitida.</summary>
    public async Task<(string? Sistema, string? UrlRetornoPermitida)> PingAsync(CancellationToken ct)
    {
        using var r = await EnviarAsync(Pedido(HttpMethod.Get, "/api/integracion/ping"), ct);
        var j = await r.Content.ReadFromJsonAsync<JsonObject>(ct);
        return (j?["nombre"]?.ToString() ?? j?["sistema"]?.ToString(), j?["urlRetornoPermitida"]?.ToString());
    }

    /// <summary>Crea el trámite de firma de un PDF para una persona. La referencia hace idempotente la llamada.</summary>
    public async Task<PaqueteCreado> CrearPaqueteAsync(string titulo, string referenciaExterna, string cedula, byte[] pdf, string nombreArchivo, string? urlRetorno,
        CancellationToken ct)
    {
        using var cuerpo = new MultipartFormDataContent();
        var archivo = new ByteArrayContent(pdf);
        archivo.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        cuerpo.Add(archivo, "archivos", nombreArchivo);
        var datos = new Dictionary<string, object?>
        {
            ["titulo"] = titulo.Length > 200 ? titulo[..200] : titulo, ["referenciaExterna"] = referenciaExterna, ["firmantes"] = new[] { new { cedula } },
        };
        if (!string.IsNullOrWhiteSpace(urlRetorno)) datos["urlRetorno"] = urlRetorno;
        var parte = new StringContent(JsonSerializer.Serialize(datos, Json), Encoding.UTF8);
        parte.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        cuerpo.Add(parte, "datos");
        using var r = await EnviarAsync(Pedido(HttpMethod.Post, "/api/integracion/paquetes", cuerpo), ct);
        var j = await r.Content.ReadFromJsonAsync<JsonObject>(ct) ?? throw new RubricaException("RÚBRICA no devolvió el trámite.", 502);
        return new PaqueteCreado(j["codigo"]?.ToString() ?? throw new RubricaException("RÚBRICA no devolvió el código del trámite.", 502), j["urlFirma"]?.ToString() ?? "");
    }

    /// <summary>Enlace para firmar sin iniciar sesión en RÚBRICA (solo esa cédula, solo ese trámite; la tarjeta y el PIN se piden igual).</summary>
    public async Task<EnlaceFirma> EnlaceAsync(string codigo, string cedula, int horas, CancellationToken ct)
    {
        using var r = await EnviarAsync(Pedido(HttpMethod.Post, $"/api/integracion/paquetes/{Uri.EscapeDataString(codigo)}/enlace", JsonContent.Create(new { cedula, horas }, options: Json)), ct);
        var j = await r.Content.ReadFromJsonAsync<JsonObject>(ct);
        return new EnlaceFirma(j?["urlFirma"]?.ToString() ?? throw new RubricaException("RÚBRICA no devolvió el enlace de firma.", 502),
            DateTimeOffset.TryParse(j?["expira"]?.ToString(), out var e) ? e : null);
    }

    public async Task<EstadoPaquete> EstadoAsync(string codigo, CancellationToken ct)
    {
        using var r = await EnviarAsync(Pedido(HttpMethod.Get, $"/api/integracion/paquetes/{Uri.EscapeDataString(codigo)}"), ct);
        return LeerEstado(await r.Content.ReadFromJsonAsync<JsonObject>(ct) ?? []);
    }

    /// <summary>El resumen del trámite (de la consulta o de la entrega: tienen la misma forma).</summary>
    public static EstadoPaquete LeerEstado(JsonObject j) => new(
        j["codigo"]?.ToString() ?? "", j["referenciaExterna"]?.ToString(), j["estado"]?.ToString() ?? "",
        (j["documentos"] as JsonArray ?? []).OfType<JsonObject>().Select(d => new DocumentoPaquete(
            int.TryParse(d["orden"]?.ToString(), out var o) ? o : 0, d["nombreArchivo"]?.ToString(), d["estado"]?.ToString() ?? "", d["motivoRechazo"]?.ToString(),
            d["sha256"]?.ToString())).ToList());

    public async Task<byte[]> DescargarAsync(string codigo, int orden, CancellationToken ct)
    {
        using var r = await EnviarAsync(Pedido(HttpMethod.Get, $"/api/integracion/paquetes/{Uri.EscapeDataString(codigo)}/documentos/{orden}"), ct);
        return await r.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task CancelarAsync(string codigo, CancellationToken ct)
    {
        try { using var _ = await EnviarAsync(Pedido(HttpMethod.Post, $"/api/integracion/paquetes/{Uri.EscapeDataString(codigo)}/cancelar"), ct); }
        catch (RubricaException ex) when (ex.Estado == 409) { /* ya cerró */ }
    }

    /// <summary>
    /// Comprueba la cabecera <c>X-Rubrica-Firma</c> de una entrega: HMAC-SHA256 de los bytes crudos de la parte «resumen»
    /// con el secreto de avisos (en UTF-8), comparado en tiempo constante.
    /// </summary>
    public bool AvisoAutentico(byte[] resumen, string? cabecera)
    {
        var secreto = config["Rubrica:SecretoAvisos"];
        if (string.IsNullOrEmpty(secreto) || cabecera is null || !cabecera.StartsWith("sha256=", StringComparison.Ordinal)) return false;
        var esperado = Encoding.ASCII.GetBytes("sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secreto), resumen)));
        return CryptographicOperations.FixedTimeEquals(esperado, Encoding.ASCII.GetBytes(cabecera.Trim()));
    }

    public static string Sha256(byte[] datos) => Convert.ToHexStringLower(SHA256.HashData(datos));
}
