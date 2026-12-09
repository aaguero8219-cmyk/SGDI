using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Sgdi.Infraestructura.Notificaciones;

/// <summary>El servicio rechazó el correo de forma definitiva (dirección inválida, remitente no autorizado…): no se reintenta.</summary>
public sealed class CorreoRechazadoException(string mensaje) : Exception(mensaje);

/// <summary>El servicio pidió esperar (cuota excedida): se reintenta más tarde sin contar como intento fallido.</summary>
public sealed class CorreoLimitadoException(string mensaje, TimeSpan espera) : Exception(mensaje)
{
    public TimeSpan Espera { get; } = espera;
}

/// <summary>
/// Envío por el servicio central Correo InnovaSoft (<c>https://correo.crinnovasoft.com</c>), API <c>/api/v1/correos</c>.
/// Configuración: <c>Correo:InnovaSoft:Url</c>, <c>Llave</c> (secreto <c>cis_…</c>), <c>Remitente</c> (opcional, una dirección
/// permitida para la aplicación) y <c>SecretoWebhook</c> (opcional, para recibir el estado de entrega).
/// Cada mensaje viaja con su clave de idempotencia: un reintento nunca duplica el correo.
/// </summary>
public sealed class CorreoInnovaSoft(IHttpClientFactory fabrica, IConfiguration config) : IProveedorCorreo
{
    public const string ClienteHttp = "correo-innovasoft";
    private readonly IConfigurationSection _s = config.GetSection("Correo:InnovaSoft");

    public string Nombre => "Correo InnovaSoft";
    public bool Configurado => !string.IsNullOrWhiteSpace(_s["Url"]) && !string.IsNullOrWhiteSpace(_s["Llave"]);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public async Task<string?> EnviarAsync(MensajeCorreo m, string nombreRemitente, CancellationToken ct)
    {
        var remitente = _s["Remitente"];
        var cuerpo = new
        {
            para = new[] { Direccion(m.NombrePara, m.Para) },
            de = string.IsNullOrWhiteSpace(remitente) ? null : Direccion(nombreRemitente, remitente),
            asunto = m.Asunto,
            html = m.Html,
            texto = m.Texto,
            adjuntos = m.Adjuntos is { Count: > 0 } a ? a.Select(x => new { nombre = x.Nombre, tipo = x.TipoContenido, contenidoBase64 = Convert.ToBase64String(x.Datos) }).ToArray() : null,
            etiquetas = m.Etiquetas is { Count: > 0 } e ? e : null,
            idExterno = m.IdExterno,
            prioridad = m.Prioridad,
            marco = false,
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, _s["Url"]!.TrimEnd('/') + "/api/v1/correos") { Content = JsonContent.Create(cuerpo, options: Json) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _s["Llave"]);
        if (m.IdExterno is not null) req.Headers.Add("Idempotency-Key", m.IdExterno);

        using var resp = await fabrica.CreateClient(ClienteHttp).SendAsync(req, ct);
        if (resp.IsSuccessStatusCode)
        {
            var ok = await resp.Content.ReadFromJsonAsync<Aceptado>(Json, ct);
            return ok?.Id?.ToString();
        }
        var problema = await LeerProblemaAsync(resp, ct);
        var detalle = $"Correo InnovaSoft respondió {(int)resp.StatusCode}{(problema?.Title is { } t ? $" {t}" : "")}: {problema?.Detail ?? resp.ReasonPhrase}";
        if (resp.StatusCode == HttpStatusCode.TooManyRequests)
            throw new CorreoLimitadoException(detalle, TimeSpan.FromSeconds(Math.Clamp(problema?.ReintentarEnSegundos ?? 60, 5, 3600)));
        // 400 (datos inválidos), 401/403 (llave) y 404/413/422 no mejoran reintentando; 5xx y 408 sí.
        if ((int)resp.StatusCode is >= 400 and < 500 && resp.StatusCode != HttpStatusCode.RequestTimeout)
            throw new CorreoRechazadoException(detalle);
        throw new HttpRequestException(detalle, null, resp.StatusCode);
    }

    private static string Direccion(string nombre, string correo)
    {
        var limpio = nombre.Replace("\"", "").Replace("<", "").Replace(">", "").Trim();
        return string.IsNullOrEmpty(limpio) ? correo.Trim() : $"\"{limpio}\" <{correo.Trim()}>";
    }

    private static async Task<Problema?> LeerProblemaAsync(HttpResponseMessage r, CancellationToken ct)
    {
        try { return await r.Content.ReadFromJsonAsync<Problema>(Json, ct); }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException) { return null; }
    }

    private sealed record Aceptado(Guid? Id, string? Estado, bool Duplicado);
    private sealed record Problema(string? Title, string? Detail, int? ReintentarEnSegundos);

    /// <summary>true si <c>X-Correo-Firma</c> (<c>sha256=hex</c>) corresponde al cuerpo tal como llegó.</summary>
    public static bool FirmaValida(string cuerpo, string? firma, string? secreto)
    {
        if (string.IsNullOrEmpty(firma) || string.IsNullOrEmpty(secreto)) return false;
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secreto));
        var esperada = "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(cuerpo))).ToLowerInvariant();
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(esperada), Encoding.ASCII.GetBytes(firma.Trim()));
    }
}

/// <summary>Aviso de entrega que manda Correo InnovaSoft al webhook (correo.enviado / correo.fallido).</summary>
public sealed record AvisoEntregaCorreo(string? Evento, Guid? Id, string? IdExterno, string? Estado, string? Error, int? Intentos, DateTimeOffset? Fecha);

/// <summary>
/// Elige el proveedor según <c>Correo:Proveedor</c>: <c>InnovaSoft</c>, <c>Smtp</c> o <c>Auto</c> (por omisión: Correo InnovaSoft
/// si tiene URL y llave; si no, SMTP).
/// </summary>
public static class SelectorProveedorCorreo
{
    public static IProveedorCorreo Crear(IServiceProvider sp)
    {
        var config = sp.GetRequiredService<IConfiguration>();
        var innova = new CorreoInnovaSoft(sp.GetRequiredService<IHttpClientFactory>(), config);
        return (config["Correo:Proveedor"] ?? "Auto").Trim().ToLowerInvariant() switch
        {
            "innovasoft" => innova,
            "smtp" => new CorreoSmtp(config),
            _ => innova.Configurado ? innova : new CorreoSmtp(config),
        };
    }
}
