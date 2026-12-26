using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Sgdi.Infraestructura.Oficina;

/// <summary>Para qué sirve un enlace firmado que SGDI entrega al servidor de documentos.</summary>
public enum UsoEnlace { Borrador, Plantilla, Retorno, RetornoPlantilla, Temporal, CuerpoWord, ActaSesion, RetornoActa }

/// <summary>Contenido verificado de un enlace firmado.</summary>
public sealed record EnlaceOficina(UsoEnlace Uso, Guid Id, int Version, Guid? Usuario);

/// <summary>Resultado de pedir a ONLYOFFICE que entregue los cambios abiertos (guardado forzado).</summary>
public enum ResultadoGuardado { Pedido, SinCambios, SinSesion, Error }

/// <summary>
/// Integración con ONLYOFFICE Docs (editor de oficina autoalojado): firma de la configuración del editor (JWT HS256),
/// enlaces firmados para que el servidor de documentos descargue y devuelva archivos, conversión a PDF y guardado forzado.
/// Configuración (sección Oficina):
///   UrlPublica — dónde carga el navegador el editor (p. ej. /oficina o https://docs.empresa.com);
///   UrlInterna — dónde lo llama la API (p. ej. http://oficina);
///   UrlSgdi    — dónde llama el servidor de documentos a la API (p. ej. http://api:8080);
///   Secreto    — el JWT_SECRET compartido con ONLYOFFICE.
/// </summary>
public sealed class ServicioOficina(IConfiguration config, IHttpClientFactory fabrica, TimeProvider reloj, ILogger<ServicioOficina> log)
{
    public const string ClienteHttp = "oficina";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly ConcurrentDictionary<Guid, (byte[] Datos, DateTimeOffset Vence)> Temporales = new();

    private string? V(string k) => config[$"Oficina:{k}"] is { Length: > 0 } v ? v.Trim() : null;
    public string? UrlPublica => V("UrlPublica")?.TrimEnd('/');
    public string? UrlInterna => V("UrlInterna")?.TrimEnd('/');
    public string? UrlSgdi => V("UrlSgdi")?.TrimEnd('/');
    private string? Secreto => V("Secreto");

    public bool Configurado => UrlPublica is not null && UrlInterna is not null && UrlSgdi is not null && Secreto is { Length: >= 32 };

    // ---------- JWT (HS256) compartido con ONLYOFFICE ----------

    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] DeB64(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

    /// <summary>Firma un objeto como JWT HS256 con el secreto compartido (lo exige ONLYOFFICE con JWT activado).</summary>
    public string FirmarJwt(JsonNode carga)
    {
        var cabecera = B64("""{"alg":"HS256","typ":"JWT"}"""u8.ToArray());
        var cuerpo = B64(Encoding.UTF8.GetBytes(carga.ToJsonString()));
        var firma = B64(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secreto!), Encoding.ASCII.GetBytes($"{cabecera}.{cuerpo}")));
        return $"{cabecera}.{cuerpo}.{firma}";
    }

    /// <summary>Verifica un JWT de ONLYOFFICE y devuelve su carga (null si la firma no es válida o venció).</summary>
    public JsonObject? VerificarJwt(string? token)
    {
        if (!Configurado || string.IsNullOrWhiteSpace(token)) return null;
        var partes = token.Split('.');
        if (partes.Length != 3) return null;
        try
        {
            var cab = JsonNode.Parse(DeB64(partes[0]))?["alg"]?.GetValue<string>();
            if (cab != "HS256") return null;
            var esperada = HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secreto!), Encoding.ASCII.GetBytes($"{partes[0]}.{partes[1]}"));
            if (!CryptographicOperations.FixedTimeEquals(esperada, DeB64(partes[2]))) return null;
            var carga = JsonNode.Parse(DeB64(partes[1])) as JsonObject;
            if (carga?["exp"] is JsonValue exp && exp.TryGetValue(out long segundos) && DateTimeOffset.FromUnixTimeSeconds(segundos) < reloj.GetUtcNow().AddMinutes(-1)) return null;
            return carga;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    // ---------- Enlaces firmados (SGDI → ONLYOFFICE → SGDI) ----------

    private byte[] ClaveEnlaces => HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secreto!), "sgdi-oficina-enlaces"u8.ToArray());

    /// <summary>Enlace de un solo propósito, atado al recurso, su versión y (si aplica) a la persona; vence a las horas indicadas.</summary>
    public string Enlace(UsoEnlace uso, Guid id, int version, Guid? usuario = null, TimeSpan? vigencia = null)
    {
        var vence = reloj.GetUtcNow().Add(vigencia ?? TimeSpan.FromHours(12)).ToUnixTimeSeconds();
        var datos = $"{(int)uso}|{id:N}|{version}|{usuario?.ToString("N") ?? "-"}|{vence}";
        var firma = B64(HMACSHA256.HashData(ClaveEnlaces, Encoding.UTF8.GetBytes(datos)));
        return $"{B64(Encoding.UTF8.GetBytes(datos))}.{firma}";
    }

    public EnlaceOficina? LeerEnlace(string? t, UsoEnlace uso)
    {
        if (!Configurado || string.IsNullOrWhiteSpace(t)) return null;
        var partes = t.Split('.');
        if (partes.Length != 2) return null;
        try
        {
            var bytes = DeB64(partes[0]);
            if (!CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(ClaveEnlaces, bytes), DeB64(partes[1]))) return null;
            var c = Encoding.UTF8.GetString(bytes).Split('|');
            if (c.Length != 5 || int.Parse(c[0]) != (int)uso) return null;
            if (DateTimeOffset.FromUnixTimeSeconds(long.Parse(c[4])) < reloj.GetUtcNow()) return null;
            return new EnlaceOficina(uso, Guid.ParseExact(c[1], "N"), int.Parse(c[2]), c[3] == "-" ? null : Guid.ParseExact(c[3], "N"));
        }
        catch (FormatException) { return null; }
    }

    /// <summary>Clave de documento para ONLYOFFICE: cambia cuando cambia el archivo (máx. 128, solo [0-9A-Za-z_-]).</summary>
    public static string ClaveDocumento(string tipo, Guid id, int version) => $"{tipo}-{id:N}-{version}";

    // ---------- Archivos temporales (para convertir a PDF un .docx que no se guarda) ----------

    public string PublicarTemporal(byte[] datos)
    {
        var ahora = reloj.GetUtcNow();
        foreach (var (k, v) in Temporales) if (v.Vence < ahora) Temporales.TryRemove(k, out _);
        var id = Guid.NewGuid();
        Temporales[id] = (datos, ahora.AddMinutes(5));
        return $"{UrlSgdi}/api/oficina/temporal/{id:N}?t={Enlace(UsoEnlace.Temporal, id, 0, vigencia: TimeSpan.FromMinutes(5))}";
    }

    public byte[]? LeerTemporal(Guid id) => Temporales.TryGetValue(id, out var v) && v.Vence >= reloj.GetUtcNow() ? v.Datos : null;

    public void QuitarTemporal(string url)
    {
        var tramo = url.Split("/api/oficina/temporal/").ElementAtOrDefault(1)?.Split('?')[0];
        if (tramo is not null && Guid.TryParseExact(tramo, "N", out var id)) Temporales.TryRemove(id, out _);
    }

    // ---------- Llamadas al servidor de documentos ----------

    /// <summary>
    /// Las direcciones que ONLYOFFICE devuelve se arman con el nombre público (por donde entró el navegador); la API las
    /// descarga por la dirección interna. Solo se aceptan rutas del propio servidor de documentos.
    /// </summary>
    public Uri DireccionInterna(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("El servidor de documentos devolvió una dirección no válida.");
        var interna = new Uri(UrlInterna! + "/");
        var publica = Uri.TryCreate(UrlPublica, UriKind.Absolute, out var p) ? p : null;
        var prefijo = (publica?.AbsolutePath ?? UrlPublica!).TrimEnd('/');
        if (u.Host == interna.Host && u.Port == interna.Port) return u;
        var ruta = u.AbsolutePath;
        if (prefijo.Length > 0 && ruta.StartsWith(prefijo + "/", StringComparison.Ordinal)) ruta = ruta[prefijo.Length..];
        else if (publica is null || u.Host != publica.Host) throw new InvalidOperationException("El servidor de documentos devolvió una dirección de otro sitio.");
        return new Uri(interna, ruta.TrimStart('/') + u.Query);
    }

    public async Task<byte[]> DescargarAsync(string url, CancellationToken ct)
    {
        using var c = fabrica.CreateClient(ClienteHttp);
        using var r = await c.GetAsync(DireccionInterna(url), HttpCompletionOption.ResponseHeadersRead, ct);
        r.EnsureSuccessStatusCode();
        if (r.Content.Headers.ContentLength > 200 * 1024 * 1024) throw new InvalidOperationException("El archivo del editor es demasiado grande.");
        return await r.Content.ReadAsByteArrayAsync(ct);
    }

    /// <summary>Convierte un archivo (accesible para ONLYOFFICE en la URL dada) a PDF y devuelve el PDF.</summary>
    public async Task<byte[]> ConvertirAPdfAsync(string url, string tipoOrigen, string titulo, CancellationToken ct, string salida = "pdf")
    {
        var cuerpo = new JsonObject
        {
            ["async"] = false, ["filetype"] = tipoOrigen, ["outputtype"] = salida, ["key"] = Guid.NewGuid().ToString("N"), ["title"] = titulo, ["url"] = url,
        };
        cuerpo["token"] = FirmarJwt(cuerpo.DeepClone());
        using var c = fabrica.CreateClient(ClienteHttp);
        using var pedido = new HttpRequestMessage(HttpMethod.Post, $"{UrlInterna}/converter") { Content = JsonContent.Create(cuerpo) };
        pedido.Headers.Accept.ParseAdd("application/json");
        using var r = await c.SendAsync(pedido, ct);
        var texto = await r.Content.ReadAsStringAsync(ct);
        if (!r.IsSuccessStatusCode) throw new InvalidOperationException($"El servidor de documentos respondió {(int)r.StatusCode} al convertir.");
        var j = JsonNode.Parse(texto);
        if (j?["error"] is JsonValue e && e.GetValue<int>() != 0) throw new InvalidOperationException($"El servidor de documentos no pudo convertir el archivo (código {e}).");
        var fin = j?["endUrl"]?.GetValue<string>() ?? j?["fileUrl"]?.GetValue<string>();
        if (j?["endConvert"]?.GetValue<bool>() != true || fin is null) throw new InvalidOperationException("La conversión a PDF no terminó a tiempo.");
        return await DescargarAsync(fin, ct);
    }

    /// <summary>Pide al editor abierto que entregue ya los cambios (la respuesta llega luego al retorno con estado 6).</summary>
    public async Task<ResultadoGuardado> ForzarGuardadoAsync(string clave, CancellationToken ct)
    {
        var cuerpo = new JsonObject { ["c"] = "forcesave", ["key"] = clave };
        cuerpo["token"] = FirmarJwt(cuerpo.DeepClone());
        try
        {
            using var c = fabrica.CreateClient(ClienteHttp);
            using var r = await c.PostAsJsonAsync($"{UrlInterna}/command", cuerpo, Json, ct);
            var j = JsonNode.Parse(await r.Content.ReadAsStringAsync(ct));
            return (j?["error"]?.GetValue<int>() ?? -1) switch
            {
                0 => ResultadoGuardado.Pedido,
                4 => ResultadoGuardado.SinCambios,
                1 => ResultadoGuardado.SinSesion,
                _ => ResultadoGuardado.Error,
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            log.LogWarning(ex, "No se pudo pedir el guardado forzado de {Clave}.", clave);
            return ResultadoGuardado.Error;
        }
    }
}
