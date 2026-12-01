using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Net.Pkcs11Interop.Common;
using Net.Pkcs11Interop.HighLevelAPI;

namespace Sgdi.FirmadorCli;

/// <summary>
/// Agente de firma de SGDI para Linux y macOS (también corre en Windows). Habla con la tarjeta por PKCS#11 a través del
/// controlador oficial; el PIN lo pide el lector con teclado o el controlador (ruta de autenticación protegida), nunca este
/// programa. Mismo protocolo que el agente de Windows: lista de servidores, código del navegador y certificado por uso.
/// </summary>
internal static class Program
{
    private static readonly string Version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record SesionAgente(string Tipo, string Sitio, string Descripcion, string? Persona, string UsoRequerido, DateTimeOffset VenceEn, string VersionMinima, int Cantidad = 1);
    private sealed record DatoLote(int Indice, string Documento, string DatosAFirmar);
    private sealed record DatosFirma(string? DatosAFirmar, string Algoritmo, List<DatoLote>? Lote);
    private sealed record Config(List<string> Servidores, string? Pkcs11);

    /// <summary>Un certificado utilizable y la forma de firmar con él.</summary>
    private sealed record Firmante(X509Certificate2 Cert, Func<byte[], byte[]> Firmar, string Origen);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            if (args is ["--registrar"]) { Registrar(); return 0; }
            if (args is ["--version"]) { Console.WriteLine(Version); return 0; }
            var enlace = args.FirstOrDefault(a => a.StartsWith("sgdi-firma://", StringComparison.Ordinal));
            if (enlace is null)
            {
                Console.WriteLine($"Agente de firma de SGDI {Version}\nUso: sgdi-firmador <enlace sgdi-firma://…>   |   sgdi-firmador --registrar");
                return 1;
            }
            if (Opcion(args, "--p12") is not null && Environment.GetEnvironmentVariable("SGDI_AGENTE_PRUEBAS") != "1")
                throw new InvalidOperationException("--p12 solo se admite en modo de pruebas (SGDI_AGENTE_PRUEBAS=1).");
            var config = LeerConfig();
            var (servidor, token) = Interpretar(enlace, config.Servidores);
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = servidor, Timeout = TimeSpan.FromSeconds(150) };
            var sesion = await Leer<SesionAgente>(await http.GetAsync($"api/agente/sesiones/{token}"));
            if (Version_(sesion.VersionMinima) > Version_(Version)) throw new InvalidOperationException($"Este agente ({Version}) está desactualizado; se requiere {sesion.VersionMinima}.");
            Console.WriteLine($"\nSitio:  {sesion.Sitio}\nAcción: {sesion.Descripcion}{(sesion.Persona is null ? "" : $"\nPersona: {sesion.Persona}")}\n");

            var codigo = Opcion(args, "--codigo") ?? Preguntar("Digite el código de 6 caracteres que muestra su navegador: ");
            var firmantes = Firmantes(config, sesion.UsoRequerido, args);
            if (firmantes.Count == 0) throw new InvalidOperationException(sesion.UsoRequerido == "nonRepudiation"
                ? "No se encontró un certificado de FIRMA: conecte la tarjeta." : "No se encontró un certificado de AUTENTICACIÓN: conecte la tarjeta.");
            for (var i = 0; i < firmantes.Count; i++) Console.WriteLine($"  [{i}] {firmantes[i].Cert.GetNameInfo(X509NameType.SimpleName, false)} · vence {firmantes[i].Cert.NotAfter:dd/MM/yyyy} · {firmantes[i].Origen}");
            var indice = int.TryParse(Opcion(args, "--indice") ?? (firmantes.Count == 1 ? "0" : Preguntar("Elija el certificado: ")), out var n) ? n : -1;
            if (indice < 0 || indice >= firmantes.Count) throw new InvalidOperationException("Opción inválida.");
            var f = firmantes[indice];

            var cadena = Cadena(f.Cert);
            var datos = await Leer<DatosFirma>(await http.PostAsJsonAsync($"api/agente/sesiones/{token}/certificado",
                new { codigo = codigo.Trim().ToUpperInvariant(), certificado = Convert.ToBase64String(f.Cert.RawData), cadena, versionAgente = Version }, Json));
            if (datos.Algoritmo != "RSA_SHA256") throw new InvalidOperationException($"Algoritmo no admitido: {datos.Algoritmo}.");
            var elementos = datos.Lote is { Count: > 0 } l ? l.OrderBy(x => x.Indice).Select(x => Convert.FromBase64String(x.DatosAFirmar)).ToList() : [Convert.FromBase64String(datos.DatosAFirmar!)];
            Console.WriteLine(elementos.Count > 1 ? $"Firmando {elementos.Count} documentos (el lector o el controlador pedirán el PIN)…" : "Firmando (el lector o el controlador pedirán el PIN)…");
            var valores = elementos.Select(e => Convert.ToBase64String(f.Firmar(e))).ToList();
            var r = await Leer<JsonElement>(await http.PostAsJsonAsync($"api/agente/sesiones/{token}/firma", new { valores }, Json));
            Console.WriteLine($"Listo: {(r.TryGetProperty("resultado", out var res) ? res.GetString() : "completado")}. Vuelva a su navegador.");
            return 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or Pkcs11Exception or CryptographicException or IOException or JsonException)
        {
            Console.Error.WriteLine($"No se completó: {ex.Message}");
            return 2;
        }
    }

    private static Version Version_(string? v) => System.Version.TryParse(v, out var x) ? x : new Version(0, 0);
    private static string? Opcion(string[] a, string n) { var i = Array.IndexOf(a, n); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
    private static string Preguntar(string p) { Console.Write(p); return Console.ReadLine() ?? ""; }

    private static (Uri Servidor, string Token) Interpretar(string enlace, IReadOnlyCollection<string> permitidos)
    {
        var u = new Uri(enlace);
        if (u.Host is not ("firmar" or "ingresar" or "confirmar")) throw new InvalidOperationException("Acción desconocida.");
        var q = u.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        if (!q.TryGetValue("token", out var token) || token.Length is 0 or > 100) throw new InvalidOperationException("Falta el token.");
        if (!q.TryGetValue("servidor", out var s) || !Uri.TryCreate(s, UriKind.Absolute, out var servidor)) throw new InvalidOperationException("Falta el servidor.");
        var origen = servidor.GetLeftPart(UriPartial.Authority).TrimEnd('/');
        // Un servidor local (http://localhost) solo en modo de pruebas: en un equipo compartido otra persona podría suplantarlo.
        if (servidor.IsLoopback && Environment.GetEnvironmentVariable("SGDI_AGENTE_PRUEBAS") != "1") throw new InvalidOperationException("Los servidores locales solo se admiten en modo de pruebas (SGDI_AGENTE_PRUEBAS=1).");
        if (servidor.Scheme != Uri.UriSchemeHttps && !servidor.IsLoopback) throw new InvalidOperationException("El servidor debe usar HTTPS.");
        if (!permitidos.Any(p => string.Equals(p.TrimEnd('/'), origen, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"El sitio {origen} no está autorizado en este equipo.");
        return (new Uri(origen + "/"), token);
    }

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        if (r.IsSuccessStatusCode) return (await r.Content.ReadFromJsonAsync<T>(Json))!;
        string m;
        try { m = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString() ?? r.ReasonPhrase ?? "Error"; }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { m = $"El servidor respondió {(int)r.StatusCode}."; }
        throw new InvalidOperationException(m);
    }

    private static List<string> Cadena(X509Certificate2 cert)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.AllFlags;
        chain.Build(cert);
        return chain.ChainElements.Skip(1).Select(e => Convert.ToBase64String(e.Certificate.RawData)).ToList();
    }

    private static bool UsoCorrecto(X509Certificate2 c, string uso)
    {
        var ku = c.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault()?.KeyUsages ?? X509KeyUsageFlags.None;
        return ku.HasFlag(uso == "nonRepudiation" ? X509KeyUsageFlags.NonRepudiation : X509KeyUsageFlags.DigitalSignature)
            && c.NotBefore <= DateTime.Now && c.NotAfter >= DateTime.Now;
    }

    private static List<Firmante> Firmantes(Config config, string uso, string[] args)
    {
        var lista = new List<Firmante>();
        // Modo de PRUEBAS: certificado en archivo .p12 (nunca una tarjeta real). Exige SGDI_AGENTE_PRUEBAS=1.
        if (Opcion(args, "--p12") is { } p12)
        {
            if (Environment.GetEnvironmentVariable("SGDI_AGENTE_PRUEBAS") != "1") throw new InvalidOperationException("--p12 solo se admite en modo de pruebas (SGDI_AGENTE_PRUEBAS=1).");
            var col = X509CertificateLoader.LoadPkcs12CollectionFromFile(p12, Environment.GetEnvironmentVariable("SGDI_AGENTE_P12_CLAVE"), X509KeyStorageFlags.EphemeralKeySet);
            foreach (var c in col.Where(c => c.HasPrivateKey && UsoCorrecto(c, uso)))
            {
                var rsa = c.GetRSAPrivateKey()!;
                lista.Add(new Firmante(c, d => rsa.SignData(d, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1), "archivo de pruebas"));
            }
            return lista;
        }
        if (string.IsNullOrWhiteSpace(config.Pkcs11) || !File.Exists(config.Pkcs11))
            throw new InvalidOperationException("Configure en firmador.json la biblioteca PKCS#11 del controlador de su tarjeta (campo «pkcs11»).");
        var fabricas = new Pkcs11InteropFactories();
        var biblioteca = fabricas.Pkcs11LibraryFactory.LoadPkcs11Library(fabricas, config.Pkcs11, AppType.MultiThreaded);
        foreach (var ranura in biblioteca.GetSlotList(SlotsType.WithTokenPresent))
        {
            var sesion = ranura.OpenSession(SessionType.ReadOnly);
            var certs = sesion.FindAllObjects([fabricas.ObjectAttributeFactory.Create(CKA.CKA_CLASS, CKO.CKO_CERTIFICATE)]);
            foreach (var h in certs)
            {
                var attrs = sesion.GetAttributeValue(h, [CKA.CKA_VALUE, CKA.CKA_ID]);
                var cert = X509CertificateLoader.LoadCertificate(attrs[0].GetValueAsByteArray());
                if (!UsoCorrecto(cert, uso)) continue;
                var id = attrs[1].GetValueAsByteArray();
                var info = ranura.GetTokenInfo();
                lista.Add(new Firmante(cert, datos =>
                {
                    // El PIN NUNCA lo pide este programa: lo pide el lector con teclado o el controlador (ruta de autenticación protegida).
                    if (!info.TokenFlags.ProtectedAuthenticationPath)
                        throw new InvalidOperationException("Su lector o controlador no ofrece ingreso protegido del PIN; use el controlador oficial que muestra su propio diálogo o un lector con teclado.");
                    using var s = ranura.OpenSession(SessionType.ReadOnly);
                    s.Login(CKU.CKU_USER, (byte[]?)null);
                    try
                    {
                        var llave = s.FindAllObjects([fabricas.ObjectAttributeFactory.Create(CKA.CKA_CLASS, CKO.CKO_PRIVATE_KEY), fabricas.ObjectAttributeFactory.Create(CKA.CKA_ID, id)]).Single();
                        return s.Sign(fabricas.MechanismFactory.Create(CKM.CKM_SHA256_RSA_PKCS), llave, datos);
                    }
                    finally { s.Logout(); }
                }, info.Label.Trim()));
            }
        }
        return lista;
    }

    private static Config LeerConfig()
    {
        var rutas = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "sgdi", "firmador.json"),
            "/etc/sgdi/firmador.json", Path.Combine(AppContext.BaseDirectory, "firmador.json"),
        };
        foreach (var r in rutas.Where(File.Exists))
        {
            using var d = JsonDocument.Parse(File.ReadAllText(r));
            var servidores = d.RootElement.GetProperty("servidores").EnumerateArray().Select(x => x.GetString()!).ToList();
            return new Config(servidores, d.RootElement.TryGetProperty("pkcs11", out var p) ? p.GetString() : null);
        }
        throw new InvalidOperationException("No hay firmador.json con los servidores autorizados.");
    }

    /// <summary>Linux: asocia el esquema sgdi-firma:// con este agente (abre una terminal). macOS: ver la guía.</summary>
    private static void Registrar()
    {
        if (OperatingSystem.IsLinux())
        {
            var exe = Environment.ProcessPath!;
            var carpeta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "applications");
            Directory.CreateDirectory(carpeta);
            File.WriteAllText(Path.Combine(carpeta, "sgdi-firmador.desktop"),
                $"[Desktop Entry]\nType=Application\nName=Agente de firma de SGDI\nExec=\"{exe}\" %u\nTerminal=true\nNoDisplay=true\nMimeType=x-scheme-handler/sgdi-firma;\n");
            System.Diagnostics.Process.Start("xdg-mime", "default sgdi-firmador.desktop x-scheme-handler/sgdi-firma")?.WaitForExit();
            Console.WriteLine("Listo: los enlaces sgdi-firma:// se abrirán con este agente.");
        }
        else if (OperatingSystem.IsMacOS())
            Console.WriteLine("En macOS el esquema se registra con el paquete .app (ver docs/FIRMA-DIGITAL.md, sección del agente).");
        else
            Console.WriteLine("En Windows use el agente de escritorio (SgdiFirmador.exe --registrar).");
    }
}
