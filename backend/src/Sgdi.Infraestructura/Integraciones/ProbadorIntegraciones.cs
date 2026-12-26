using System.Net.Http.Headers;
using System.Text.Json;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Azure.Core;
using Azure.Identity;
using MailKit.Net.Smtp;
using MailKit.Security;

namespace Sgdi.Infraestructura.Integraciones;

public sealed record ResultadoPrueba(bool Ok, string Detalle, long Milisegundos);

/// <summary>
/// Pruebas de conexión de las integraciones, con los valores en pantalla (antes de guardar). Defensas: sin redirecciones,
/// tiempo y tamaño de respuesta acotados, sin autenticación integrada de Windows (NTLM/Kerberos) y sin canalizaciones con
/// nombre; un secreto guardado nunca se usa contra un destino distinto del vigente (ver ServicioAjustes.Efectivos).
/// </summary>
public static class ProbadorIntegraciones
{
    private static readonly TimeSpan Limite = TimeSpan.FromSeconds(12);

    private static HttpClient Cliente() => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, Credentials = null,
        ConnectTimeout = TimeSpan.FromSeconds(8), MaxResponseHeadersLength = 64,
    }) { Timeout = Limite, MaxResponseContentBufferSize = 512 * 1024 };

    public static async Task<ResultadoPrueba> ProbarAsync(string grupo, IReadOnlyDictionary<string, string?> v, CancellationToken ct)
    {
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var detalle = grupo switch
            {
                CatalogoAjustes.GrupoCorreo => await SmtpAsync(v, ct),
                CatalogoAjustes.GrupoNas => Nas(v),
                CatalogoAjustes.GrupoS3 => await S3Async(v, ct),
                CatalogoAjustes.GrupoAzureBlob => await AzureBlobAsync(v, ct),
                CatalogoAjustes.GrupoRubrica => await RubricaAsync(v, ct),
                CatalogoAjustes.GrupoSharePoint => await SharePointAsync(v, ct),
                CatalogoAjustes.GrupoFirma => await FirmaAsync(v, ct),
                CatalogoAjustes.GrupoFirmaRemota => await CscAsync(v, ct),
                CatalogoAjustes.GrupoIa => await Ia.ClienteIa.ProbarAsync(v, ct),
                CatalogoAjustes.GrupoOffice => await OfficeAsync(v, ct),
                CatalogoAjustes.GrupoMigracionSharePoint => await MigracionSharePointAsync(v, ct),
                CatalogoAjustes.GrupoMigracionCarpeta => MigracionCarpeta(v),
                CatalogoAjustes.GrupoTranscripcion => await Ia.ClienteTranscripcion.ProbarAsync(v, ct),
                _ when grupo.StartsWith(CatalogoAjustes.PrefijoOidc + ":", StringComparison.Ordinal) => await OidcAsync(v, ct),
                _ => throw new InvalidOperationException("No hay prueba para este grupo."),
            };
            return new ResultadoPrueba(true, detalle, reloj.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            var m = ex.InnerException?.Message ?? ex.Message;
            return new ResultadoPrueba(false, m.Length > 300 ? m[..300] : m, reloj.ElapsedMilliseconds);
        }
    }

    private static async Task<string> SmtpAsync(IReadOnlyDictionary<string, string?> v, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(v["Servidor"])) throw new InvalidOperationException("Falta el servidor.");
        using var smtp = new SmtpClient { Timeout = (int)Limite.TotalMilliseconds };
        var seguridad = v["Seguridad"] switch
        {
            "StartTls" => SecureSocketOptions.StartTls, "SslOnConnect" => SecureSocketOptions.SslOnConnect, "Ninguna" => SecureSocketOptions.None, _ => SecureSocketOptions.Auto,
        };
        await smtp.ConnectAsync(v["Servidor"]!, int.TryParse(v["Puerto"], out var p) ? p : 587, seguridad, ct);
        // Nunca autenticación integrada de Windows: permitiría relevar credenciales del servidor.
        smtp.AuthenticationMechanisms.Remove("NTLM");
        smtp.AuthenticationMechanisms.Remove("GSSAPI");
        var cifrado = smtp.IsSecure ? "conexión cifrada" : "conexión SIN cifrar";
        if (!string.IsNullOrEmpty(v["Usuario"]))
        {
            if (string.IsNullOrEmpty(v["Contrasena"])) throw new InvalidOperationException("Hay usuario pero falta la contraseña.");
            await smtp.AuthenticateAsync(v["Usuario"]!, v["Contrasena"]!, ct);
        }
        await smtp.DisconnectAsync(true, ct);
        return $"El servidor respondió ({cifrado}){(string.IsNullOrEmpty(v["Usuario"]) ? "" : " y aceptó las credenciales")}. No se envió ningún correo.";
    }

    private static string Nas(IReadOnlyDictionary<string, string?> v)
    {
        var ruta = v["Ruta"];
        if (string.IsNullOrEmpty(ruta)) throw new InvalidOperationException("Falta la ruta.");
        if (!Directory.Exists(ruta)) throw new DirectoryNotFoundException("La carpeta no existe o el servicio no tiene acceso.");
        var prueba = Path.Combine(ruta, $".sgdi-prueba-{Guid.NewGuid():N}");
        File.WriteAllText(prueba, "prueba");
        File.Delete(prueba);
        return "La carpeta existe y el servicio puede escribir en ella.";
    }

    private static async Task<string> S3Async(IReadOnlyDictionary<string, string?> v, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(v["Bucket"])) throw new InvalidOperationException("Falta el bucket.");
        var cfg = new AmazonS3Config { ForcePathStyle = v["RutaEstilo"] == "true", Timeout = Limite, MaxErrorRetry = 0 };
        if (!string.IsNullOrEmpty(v["Url"])) cfg.ServiceURL = v["Url"];
        else cfg.RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(v["Region"] ?? "us-east-1");
        using var c = string.IsNullOrEmpty(v["ClaveAcceso"]) ? new AmazonS3Client(cfg) : new AmazonS3Client(new BasicAWSCredentials(v["ClaveAcceso"], v["ClaveSecreta"] ?? ""), cfg);
        await c.ListObjectsV2Async(new ListObjectsV2Request { BucketName = v["Bucket"], MaxKeys = 1, Prefix = v["Prefijo"] }, ct);
        return $"Se pudo listar el bucket «{v["Bucket"]}».";
    }

    private static async Task<string> RubricaAsync(IReadOnlyDictionary<string, string?> v, CancellationToken ct)
    {
        var url = (string.IsNullOrWhiteSpace(v.GetValueOrDefault("Url")) ? FirmaDigital.ClienteRubrica.UrlPorDefecto : v["Url"]!).TrimEnd('/');
        var partes = new List<string>();
        using var http = Cliente();
        using (var m = await http.GetAsync(url + "/.well-known/openid-configuration", ct))
        {
            if (!m.IsSuccessStatusCode) throw new InvalidOperationException($"{url} no publica la configuración de OpenID Connect ({(int)m.StatusCode}).");
            var emisor = System.Text.Json.Nodes.JsonNode.Parse(await m.Content.ReadAsStringAsync(ct))?["issuer"]?.ToString();
            if (emisor != url + "/") throw new InvalidOperationException($"El emisor publicado ({emisor}) no coincide con {url}/.");
            partes.Add("Ingreso: el emisor responde.");
        }
        if (!string.IsNullOrWhiteSpace(v.GetValueOrDefault("ClaveApi")))
        {
            using var pedido = new HttpRequestMessage(HttpMethod.Get, url + "/api/integracion/ping");
            pedido.Headers.Add("X-Api-Key", v["ClaveApi"]);
            using var r = await http.SendAsync(pedido, ct);
            if (!r.IsSuccessStatusCode) throw new InvalidOperationException(r.StatusCode == System.Net.HttpStatusCode.Unauthorized
                ? "RÚBRICA rechazó la clave de API." : $"La API de integración respondió {(int)r.StatusCode}.");
            var j = System.Text.Json.Nodes.JsonNode.Parse(await r.Content.ReadAsStringAsync(ct));
            partes.Add($"Firma: clave válida para «{j?["nombre"] ?? j?["sistema"]}»; URL de retorno permitida {j?["urlRetornoPermitida"] ?? "(ninguna)"}.");
        }
        else partes.Add("Firma: sin clave de API (no se pueden firmar documentos).");
        return string.Join(" ", partes);
    }

    private static async Task<string> AzureBlobAsync(IReadOnlyDictionary<string, string?> v, CancellationToken ct)
    {
        var contenedor = v.GetValueOrDefault("Contenedor");
        if (string.IsNullOrWhiteSpace(contenedor)) throw new InvalidOperationException("Falta el contenedor.");
        var opciones = new Azure.Storage.Blobs.BlobClientOptions { Retry = { MaxRetries = 0, NetworkTimeout = Limite } };
        Azure.Storage.Blobs.BlobContainerClient c;
        if (!string.IsNullOrWhiteSpace(v.GetValueOrDefault("CadenaConexion")))
            c = new Azure.Storage.Blobs.BlobContainerClient(v["CadenaConexion"], contenedor, opciones);
        else
        {
            var cuenta = v.GetValueOrDefault("Cuenta");
            var url = !string.IsNullOrWhiteSpace(v.GetValueOrDefault("Url")) ? v["Url"]!.TrimEnd('/')
                : string.IsNullOrWhiteSpace(cuenta) ? throw new InvalidOperationException("Falta la cuenta de almacenamiento.") : $"https://{cuenta}.blob.core.windows.net";
            var uri = new Uri($"{url}/{contenedor}");
            c = string.IsNullOrWhiteSpace(v.GetValueOrDefault("Clave"))
                ? new Azure.Storage.Blobs.BlobContainerClient(uri, new Azure.Identity.DefaultAzureCredential(), opciones)
                : new Azure.Storage.Blobs.BlobContainerClient(uri, new Azure.Storage.StorageSharedKeyCredential(cuenta, v["Clave"]), opciones);
        }
        if (!(await c.ExistsAsync(ct)).Value) throw new InvalidOperationException($"El contenedor «{contenedor}» no existe en la cuenta.");
        await foreach (var _ in c.GetBlobsAsync(prefix: v.GetValueOrDefault("Prefijo"), cancellationToken: ct).AsPages(pageSizeHint: 1)) break;
        return $"Se pudo listar el contenedor «{contenedor}».";
    }

    private static async Task<string> SharePointAsync(IReadOnlyDictionary<string, string?> v, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(v["InquilinoId"]) || string.IsNullOrEmpty(v["ClienteId"]) || string.IsNullOrEmpty(v["ClienteSecreto"]))
            throw new InvalidOperationException("Faltan el inquilino, la aplicación o su secreto.");
        var cred = new ClientSecretCredential(v["InquilinoId"], v["ClienteId"], v["ClienteSecreto"]);
        var token = await cred.GetTokenAsync(new TokenRequestContext(["https://graph.microsoft.com/.default"]), ct);
        if (string.IsNullOrEmpty(v["SitioId"])) return "Entra ID entregó un token; falta el id del sitio para probar el acceso.";
        using var c = Cliente();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        var r = await c.GetAsync($"https://graph.microsoft.com/v1.0/sites/{Uri.EscapeDataString(v["SitioId"]!)}?$select=displayName", ct);
        if (!r.IsSuccessStatusCode) throw new InvalidOperationException($"Graph respondió {(int)r.StatusCode}: revise el permiso Sites.Selected sobre el sitio.");
        return "La aplicación accede al sitio.";
    }

    private static async Task<string> OfficeAsync(IReadOnlyDictionary<string, string?> v, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(v["InquilinoId"]) || string.IsNullOrEmpty(v["ClienteId"]) || string.IsNullOrEmpty(v["ClienteSecreto"]))
            throw new InvalidOperationException("Faltan el inquilino, la aplicación o su secreto.");
        if (string.IsNullOrEmpty(v["SitioId"]) || string.IsNullOrEmpty(v["BibliotecaId"])) throw new InvalidOperationException("Faltan el sitio y la biblioteca.");
        var token = await new ClientSecretCredential(v["InquilinoId"], v["ClienteId"], v["ClienteSecreto"]).GetTokenAsync(new TokenRequestContext(["https://graph.microsoft.com/.default"]), ct);
        using var c = Cliente();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        var r = await c.GetAsync($"https://graph.microsoft.com/v1.0/sites/{Uri.EscapeDataString(v["SitioId"]!)}/drives/{Uri.EscapeDataString(v["BibliotecaId"]!)}?$select=name", ct);
        if (!r.IsSuccessStatusCode) throw new InvalidOperationException($"Graph respondió {(int)r.StatusCode}: revise el permiso Sites.Selected (escritura) sobre el sitio.");
        return "La aplicación accede a la biblioteca de edición.";
    }

    private static async Task<string> MigracionSharePointAsync(IReadOnlyDictionary<string, string?> v, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(v["InquilinoId"]) || string.IsNullOrEmpty(v["ClienteId"]) || string.IsNullOrEmpty(v["ClienteSecreto"]))
            throw new InvalidOperationException("Faltan el inquilino, la aplicación o su secreto.");
        var ruta = RutaSitioGraph(v["Sitio"]) ?? throw new InvalidOperationException("Falta la dirección del sitio (https://empresa.sharepoint.com/sites/...).");
        var token = await new ClientSecretCredential(v["InquilinoId"], v["ClienteId"], v["ClienteSecreto"]).GetTokenAsync(new TokenRequestContext(["https://graph.microsoft.com/.default"]), ct);
        using var c = Cliente();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        var r = await c.GetAsync($"https://graph.microsoft.com/v1.0/sites/{ruta}?$select=id,displayName", ct);
        if (!r.IsSuccessStatusCode) throw new InvalidOperationException($"Graph respondió {(int)r.StatusCode}: revise el permiso Sites.Selected (lectura) sobre el sitio.");
        var id = (await r.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(ct)).GetProperty("id").GetString();
        var d = await c.GetAsync($"https://graph.microsoft.com/v1.0/sites/{id}/drives?$select=name", ct);
        if (!d.IsSuccessStatusCode) throw new InvalidOperationException($"Se ve el sitio, pero no sus bibliotecas (Graph {(int)d.StatusCode}).");
        var n = (await d.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(ct)).GetProperty("value").GetArrayLength();
        return $"La aplicación lee el sitio: {n} biblioteca(s) de documentos.";
    }

    private static string MigracionCarpeta(IReadOnlyDictionary<string, string?> v)
    {
        var ruta = v["Ruta"];
        if (string.IsNullOrWhiteSpace(ruta)) throw new InvalidOperationException("Falta la carpeta.");
        if (!Directory.Exists(ruta)) throw new InvalidOperationException("La carpeta no existe o el servidor no la ve (¿está montada en el contenedor?).");
        var carpetas = Directory.EnumerateDirectories(ruta).Take(10001).Count();
        return $"El servidor lee la carpeta: {(carpetas > 10000 ? "más de 10 000" : carpetas.ToString(System.Globalization.CultureInfo.InvariantCulture))} subcarpeta(s) en la raíz.";
    }

    /// <summary>
    /// Convierte la dirección de un sitio (https://empresa.sharepoint.com/sites/X, con o sin la ruta de una biblioteca detrás)
    /// en la forma que entiende Graph: «empresa.sharepoint.com:/sites/X» o solo el host para el sitio raíz.
    /// </summary>
    public static string? RutaSitioGraph(string? direccion)
    {
        if (!Uri.TryCreate(direccion?.Trim(), UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return null;
        var partes = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return partes.Length >= 2 && partes[0].ToLowerInvariant() is "sites" or "teams"
            ? $"{u.Host}:/{partes[0]}/{Uri.EscapeDataString(Uri.UnescapeDataString(partes[1]))}:"
            : u.Host;
    }

    private static async Task<string> FirmaAsync(IReadOnlyDictionary<string, string?> v, CancellationToken ct)
    {
        if (!Uri.TryCreate(v["Servicio"], UriKind.Absolute, out var u)) throw new InvalidOperationException("Falta la URL del servicio.");
        using var c = Cliente();
        using var m = new HttpRequestMessage(HttpMethod.Post, new Uri(u, "/estado")) { Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json") };
        m.Headers.Add("X-Clave-Servicio", v["Clave"] ?? "");
        var r = await c.SendAsync(m, ct);
        if (r.StatusCode == System.Net.HttpStatusCode.Unauthorized) throw new InvalidOperationException("El servicio rechazó la clave compartida.");
        if (!r.IsSuccessStatusCode) throw new InvalidOperationException($"El servicio respondió {(int)r.StatusCode}.");
        var j = JsonElement.Parse(await r.Content.ReadAsStringAsync(ct));
        var puede = j.TryGetProperty("puedeFirmar", out var pf) && pf.GetBoolean();
        var anclas = j.TryGetProperty("anclas", out var a) ? a.GetArrayLength() : 0;
        return $"El servicio responde: {anclas} ancla(s) de confianza; {(puede ? "puede firmar" : "NO puede firmar (falta TSA o anclas)")}.";
    }

    private static async Task<string> CscAsync(IReadOnlyDictionary<string, string?> v, CancellationToken ct)
    {
        if (!Uri.TryCreate(v["UrlApi"], UriKind.Absolute, out var u)) throw new InvalidOperationException("Falta la URL de la API CSC.");
        using var c = Cliente();
        var r = await c.PostAsync(u.ToString().TrimEnd('/') + "/info", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"), ct);
        if (!r.IsSuccessStatusCode) throw new InvalidOperationException($"El proveedor respondió {(int)r.StatusCode} a /info.");
        var j = JsonElement.Parse(await r.Content.ReadAsStringAsync(ct));
        return $"Proveedor CSC «{(j.TryGetProperty("name", out var n) ? n.GetString() : "?")}», especificación {(j.TryGetProperty("specs", out var s) ? s.GetString() : "?")}.";
    }

    private static async Task<string> OidcAsync(IReadOnlyDictionary<string, string?> v, CancellationToken ct)
    {
        if (!Uri.TryCreate(v["Autoridad"], UriKind.Absolute, out var u)) throw new InvalidOperationException("Falta la autoridad.");
        if (u.Scheme != Uri.UriSchemeHttps && v["PermitirHttp"] != "true") throw new InvalidOperationException("La autoridad debe usar HTTPS.");
        using var c = Cliente();
        var r = await c.GetAsync(v["Autoridad"]!.TrimEnd('/') + "/.well-known/openid-configuration", ct);
        if (!r.IsSuccessStatusCode) throw new InvalidOperationException($"El documento de descubrimiento respondió {(int)r.StatusCode}.");
        var j = JsonElement.Parse(await r.Content.ReadAsStringAsync(ct));
        var emisor = j.TryGetProperty("issuer", out var i) ? i.GetString() : null;
        if (!j.TryGetProperty("authorization_endpoint", out _) || !j.TryGetProperty("token_endpoint", out _)) throw new InvalidOperationException("El documento no trae los puntos de autorización y de token.");
        return $"Proveedor encontrado (emisor {emisor}). La validación del secreto ocurre en el primer ingreso.";
    }
}
