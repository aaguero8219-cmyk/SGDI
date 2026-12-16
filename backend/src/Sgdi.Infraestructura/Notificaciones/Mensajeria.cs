using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Sgdi.Infraestructura.Notificaciones;

/// <summary>Canales móviles de aviso al ciudadano (además del correo, que siempre se envía).</summary>
public static class CanalesMoviles
{
    public const string Sms = "sms";
    public const string WhatsApp = "whatsapp";
    public static bool Valido(string? c) => c is Sms or WhatsApp;
}

/// <summary>Envía mensajes cortos por SMS o WhatsApp. Sin configuración no hay canal disponible y nada se envía.</summary>
public interface IProveedorMensajeria
{
    IReadOnlyList<string> Canales { get; }
    bool Disponible(string? canal) => canal is not null && Canales.Contains(canal);
    /// <summary>Devuelve el identificador del mensaje en el proveedor; lanza si el proveedor lo rechaza.</summary>
    Task<string?> EnviarAsync(string canal, string telefono, string texto, CancellationToken ct);
}

/// <summary>
/// Mensajería intercambiable, desactivada por defecto. <c>Mensajeria:Proveedor</c> elige:
/// <list type="bullet">
/// <item><c>twilio</c>: API de Twilio (<c>Mensajeria:Twilio:CuentaSid</c>, <c>TokenAutenticacion</c>, <c>RemitenteSms</c>, <c>RemitenteWhatsApp</c>).</item>
/// <item><c>webhook</c>: POST JSON <c>{ canal, telefono, texto }</c> a <c>Mensajeria:Webhook:Url</c> con la cabecera <c>X-Llave</c>, para cualquier
/// otro proveedor (pasarela propia, operador local…). <c>Mensajeria:Webhook:Canales</c> = «sms,whatsapp».</item>
/// </list>
/// Los teléfonos sin código de país toman <c>Mensajeria:CodigoPais</c> (506 por defecto).
/// </summary>
public sealed class ProveedorMensajeria(IConfiguration config, IHttpClientFactory fabrica, ILogger<ProveedorMensajeria> log) : IProveedorMensajeria
{
    private string Proveedor => (config["Mensajeria:Proveedor"] ?? "").Trim().ToLowerInvariant();

    public IReadOnlyList<string> Canales
    {
        get
        {
            switch (Proveedor)
            {
                case "twilio":
                    if (string.IsNullOrWhiteSpace(config["Mensajeria:Twilio:CuentaSid"]) || string.IsNullOrWhiteSpace(config["Mensajeria:Twilio:TokenAutenticacion"])) return [];
                    var t = new List<string>();
                    if (!string.IsNullOrWhiteSpace(config["Mensajeria:Twilio:RemitenteSms"])) t.Add(CanalesMoviles.Sms);
                    if (!string.IsNullOrWhiteSpace(config["Mensajeria:Twilio:RemitenteWhatsApp"])) t.Add(CanalesMoviles.WhatsApp);
                    return t;
                case "webhook":
                    if (!Uri.TryCreate(config["Mensajeria:Webhook:Url"], UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps && !u.IsLoopback) return [];
                    return (config["Mensajeria:Webhook:Canales"] ?? "sms").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(c => c.ToLowerInvariant()).Where(CanalesMoviles.Valido).Distinct().ToList();
                default:
                    return [];
            }
        }
    }

    /// <summary>Número en formato internacional (+50688887777) o null si no parece un teléfono.</summary>
    public static string? Normalizar(string? telefono, string codigoPais = "506")
    {
        if (string.IsNullOrWhiteSpace(telefono)) return null;
        var t = telefono.Trim();
        var internacional = t.StartsWith('+') || t.StartsWith("00", StringComparison.Ordinal);
        var digitos = new string(t.Where(char.IsDigit).ToArray());
        if (t.StartsWith("00", StringComparison.Ordinal)) digitos = digitos[2..];
        if (!internacional) digitos = codigoPais + digitos;
        return digitos.Length is >= 8 and <= 15 ? "+" + digitos : null;
    }

    /// <summary>Para registros: solo los últimos cuatro dígitos.</summary>
    public static string Enmascarar(string telefono) => telefono.Length <= 4 ? "****" : new string('*', telefono.Length - 4) + telefono[^4..];

    public async Task<string?> EnviarAsync(string canal, string telefono, string texto, CancellationToken ct)
    {
        if (!((IProveedorMensajeria)this).Disponible(canal)) throw new InvalidOperationException($"El canal {canal} no está configurado.");
        var numero = Normalizar(telefono, config["Mensajeria:CodigoPais"] ?? "506") ?? throw new ArgumentException("Teléfono no válido.", nameof(telefono));
        if (texto.Length > 600) texto = texto[..597] + "…";
        var http = fabrica.CreateClient("mensajeria");
        if (Proveedor == "twilio")
        {
            var sid = config["Mensajeria:Twilio:CuentaSid"]!;
            var remitente = canal == CanalesMoviles.WhatsApp ? "whatsapp:" + config["Mensajeria:Twilio:RemitenteWhatsApp"] : config["Mensajeria:Twilio:RemitenteSms"]!;
            using var req = new HttpRequestMessage(HttpMethod.Post, $"https://api.twilio.com/2010-04-01/Accounts/{Uri.EscapeDataString(sid)}/Messages.json")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["To"] = canal == CanalesMoviles.WhatsApp ? "whatsapp:" + numero : numero, ["From"] = remitente, ["Body"] = texto,
                }),
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(sid + ":" + config["Mensajeria:Twilio:TokenAutenticacion"])));
            using var r = await http.SendAsync(req, ct);
            if (!r.IsSuccessStatusCode) throw new HttpRequestException($"Twilio respondió {(int)r.StatusCode}.");
            var cuerpo = await r.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(ct);
            return cuerpo.TryGetProperty("sid", out var s) ? s.GetString() : null;
        }
        // Cuerpo con largo conocido (Content-Length): hay pasarelas que no aceptan el envío por partes.
        using (var req = new HttpRequestMessage(HttpMethod.Post, config["Mensajeria:Webhook:Url"])
        {
            Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(new { canal, telefono = numero, texto }), Encoding.UTF8, "application/json"),
        })
        {
            if (config["Mensajeria:Webhook:Llave"] is { Length: > 0 } llave) req.Headers.Add("X-Llave", llave);
            using var r = await http.SendAsync(req, ct);
            if (!r.IsSuccessStatusCode) throw new HttpRequestException($"La pasarela de mensajes respondió {(int)r.StatusCode}.");
            log.LogDebug("Mensaje {Canal} entregado a la pasarela para {Telefono}", canal, Enmascarar(numero));
            return r.Headers.TryGetValues("X-Id-Mensaje", out var ids) ? ids.FirstOrDefault() : null;
        }
    }
}
