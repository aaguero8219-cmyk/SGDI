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
                CatalogoAjustes.GrupoSharePoint => await SharePointAsync(v, ct),
                CatalogoAjustes.GrupoFirma => await FirmaAsync(v, ct),
                CatalogoAjustes.GrupoFirmaRemota => await CscAsync(v, ct),
                CatalogoAjustes.GrupoIa => await Ia.ClienteIa.ProbarAsync(v, ct),
                CatalogoAjustes.GrupoOffice => await OfficeAsync(v, ct),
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
