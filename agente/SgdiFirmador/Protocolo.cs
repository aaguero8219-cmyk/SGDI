using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sgdi.Firmador;

public sealed record Solicitud(Uri Servidor, string Token, string Accion);
public sealed record SesionAgente(string Tipo, string Sitio, string Descripcion, string? Persona, string UsoRequerido, DateTimeOffset VenceEn, string VersionMinima, int Cantidad = 1);
public sealed record DatoLote(int Indice, string Documento, string DatosAFirmar);
public sealed record DatosFirma(string? DatosAFirmar, string Algoritmo, List<DatoLote>? Lote = null)
{
    /// <summary>Lo que hay que firmar, en orden: un elemento por documento (o el reto del ingreso/confirmación).</summary>
    public List<byte[]> Elementos() => Lote is { Count: > 0 } l ? l.OrderBy(x => x.Indice).Select(x => Convert.FromBase64String(x.DatosAFirmar)).ToList() : [Convert.FromBase64String(DatosAFirmar!)];
}

public sealed class ErrorAgente(string mensaje) : Exception(mensaje);

/// <summary>
/// Protocolo con el servidor. El agente no guarda nada: ni el PIN (lo pide el controlador de la tarjeta o Windows) ni la
/// llave privada (nunca sale del almacén). Solo envía el certificado público y el valor de firma.
/// </summary>
public static class Protocolo
{
    public static readonly string Version = typeof(Protocolo).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    /// <summary>Modo de pruebas (desarrollo): variable de entorno SGDI_AGENTE_PRUEBAS=1 o compilación de depuración.</summary>
#if DEBUG
    public static readonly bool ModoPruebas = true;
#else
    public static readonly bool ModoPruebas = Environment.GetEnvironmentVariable("SGDI_AGENTE_PRUEBAS") == "1";
#endif
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>sgdi-firma://firmar?servidor=https%3A%2F%2Fsgdi.empresa&token=…  (o «ingresar»).</summary>
    public static Solicitud Interpretar(string enlace, IReadOnlyCollection<string> permitidos)
    {
        if (!Uri.TryCreate(enlace, UriKind.Absolute, out var u) || u.Scheme != "sgdi-firma") throw new ErrorAgente("El enlace no es una solicitud de firma de SGDI.");
        var accion = u.Host.ToLowerInvariant();
        if (accion is not ("firmar" or "ingresar" or "confirmar" or "escanear")) throw new ErrorAgente("Acción desconocida.");
        var q = System.Web.HttpUtility.ParseQueryString(u.Query);
        var token = q["token"];
        if (string.IsNullOrWhiteSpace(token) || token.Length > 100) throw new ErrorAgente("Falta el token de la solicitud.");
        if (!Uri.TryCreate(q["servidor"], UriKind.Absolute, out var servidor)) throw new ErrorAgente("Falta el servidor.");
        var origen = servidor.GetLeftPart(UriPartial.Authority).TrimEnd('/');
        // Solo HTTPS. Un servidor en este mismo equipo (http://localhost) se admite únicamente en modo de pruebas: en un
        // servidor de escritorio compartido, otra persona podría escuchar en un puerto local y hacerse pasar por SGDI.
        if (servidor.IsLoopback && !ModoPruebas) throw new ErrorAgente("Los servidores locales solo se admiten en modo de pruebas.");
        if (servidor.Scheme != Uri.UriSchemeHttps && !servidor.IsLoopback) throw new ErrorAgente("El servidor debe usar HTTPS.");
        // El agente solo habla con los servidores fijados al instalarlo: cualquier página puede abrir el enlace.
        if (!permitidos.Any(p => string.Equals(p.TrimEnd('/'), origen, StringComparison.OrdinalIgnoreCase)))
            throw new ErrorAgente($"El sitio {origen} no está autorizado en este equipo. Si es el de su organización, pida que lo agreguen a la configuración del agente.");
        return new Solicitud(new Uri(origen + "/"), token, accion);
    }

    public static HttpClient Cliente(Uri servidor) => new(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = servidor, Timeout = TimeSpan.FromSeconds(150) };

    private static async Task<T> LeerAsync<T>(HttpResponseMessage r, CancellationToken ct)
    {
        if (r.IsSuccessStatusCode) return (await r.Content.ReadFromJsonAsync<T>(Json, ct))!;
        string mensaje;
        try { mensaje = (await r.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("detail").GetString() ?? r.ReasonPhrase ?? "Error"; }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { mensaje = $"El servidor respondió {(int)r.StatusCode}."; }
        throw new ErrorAgente(mensaje);
    }

    public static async Task<SesionAgente> SesionAsync(HttpClient c, string token, CancellationToken ct)
        => await LeerAsync<SesionAgente>(await c.GetAsync($"api/agente/sesiones/{token}", ct), ct);

    public static async Task<DatosFirma> EnviarCertificadoAsync(HttpClient c, string token, string codigo, X509Certificate2 cert, CancellationToken ct)
        => await LeerAsync<DatosFirma>(await c.PostAsJsonAsync($"api/agente/sesiones/{token}/certificado", new
        {
            codigo, certificado = Convert.ToBase64String(cert.RawData), cadena = Cadena(cert), versionAgente = Version,
        }, Json, ct), ct);

    public static async Task<string> EnviarFirmaAsync(HttpClient c, string token, IReadOnlyList<byte[]> valores, CancellationToken ct)
    {
        var r = await c.PostAsJsonAsync($"api/agente/sesiones/{token}/firma", new { valores = valores.Select(Convert.ToBase64String).ToList() }, Json, ct);
        var j = await LeerAsync<JsonElement>(r, ct);
        return j.TryGetProperty("resultado", out var res) ? res.GetString() ?? "Listo" : "Listo";
    }

    /// <summary>Certificados intermedios y raíz que Windows conoce (sin consultar la red); el servidor valida la cadena.</summary>
    private static List<string> Cadena(X509Certificate2 cert)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.AllFlags;
        chain.Build(cert);
        return chain.ChainElements.Skip(1).Select(e => Convert.ToBase64String(e.Certificate.RawData)).ToList();
    }

    /// <summary>
    /// Certificados utilizables del usuario: con llave privada, vigentes y con el uso que pide la solicitud
    /// (no repudio para firmar, firma digital para ingresar).
    /// </summary>
    public static List<X509Certificate2> Certificados(string usoRequerido)
    {
        var flag = usoRequerido == "nonRepudiation" ? X509KeyUsageFlags.NonRepudiation : X509KeyUsageFlags.DigitalSignature;
        using var almacen = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        almacen.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        var ahora = DateTime.Now;
        return almacen.Certificates.Cast<X509Certificate2>()
            .Where(c => c.HasPrivateKey && c.NotBefore <= ahora && c.NotAfter >= ahora)
            .Where(c => (c.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault()?.KeyUsages ?? X509KeyUsageFlags.None).HasFlag(flag))
            .OrderByDescending(c => c.NotAfter).ToList();
    }

    /// <summary>Firma con la llave del certificado. Si es una tarjeta, Windows o el controlador piden el PIN en su propio diálogo.</summary>
    public static byte[] Firmar(X509Certificate2 cert, byte[] datos, string algoritmo)
    {
        if (algoritmo != "RSA_SHA256") throw new ErrorAgente($"Algoritmo no admitido: {algoritmo}.");
        using var rsa = cert.GetRSAPrivateKey() ?? throw new ErrorAgente("El certificado no tiene una llave RSA utilizable.");
        try { return rsa.SignData(datos, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1); }
        catch (CryptographicException ex) { throw new ErrorAgente($"No se pudo firmar con la tarjeta ({ex.Message}). Revise que esté conectada y que el PIN sea correcto."); }
    }
}
