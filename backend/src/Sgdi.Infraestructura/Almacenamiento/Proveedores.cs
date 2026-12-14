using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Azure.Core;
using Azure;
using Azure.Identity;
using Azure.Storage;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Configuration;

namespace Sgdi.Infraestructura.Almacenamiento;

public sealed record EstadoProveedor(string Codigo, string Nombre, bool Configurado, bool Disponible, string Detalle, long? MilisegundosRespuesta);

/// <summary>Destino donde se guardan los archivos ya cifrados. El proveedor nunca ve el contenido en claro.</summary>
public interface IProveedorAlmacenamiento
{
    string Codigo { get; }
    string Nombre { get; }
    bool Configurado { get; }
    Task GuardarAsync(string ubicacion, Stream contenido, long largo, CancellationToken ct);
    Task<Stream> AbrirAsync(string ubicacion, CancellationToken ct);
    /// <summary>Borra el objeto cifrado. Si ya no existe, no es error.</summary>
    Task EliminarAsync(string ubicacion, CancellationToken ct);
    Task<EstadoProveedor> ProbarAsync(CancellationToken ct);
}

public static class CodigosProveedor
{
    public const string SistemaArchivos = "sistema_archivos";
    public const string S3 = "s3";
    public const string SharePoint = "sharepoint";
    public const string AzureBlob = "azure_blob";
}

/// <summary>Carpeta local o recurso compartido de un NAS (ruta UNC <c>\\nas\sgdi</c> o montaje SMB/NFS).</summary>
public sealed class ProveedorSistemaArchivos(IConfiguration config) : IProveedorAlmacenamiento
{
    // Se lee en cada uso: la ruta se puede cambiar desde la pantalla de integraciones.
    private string? _raiz => config["Almacenamiento:SistemaArchivos:Ruta"];
    public string Codigo => CodigosProveedor.SistemaArchivos;
    public string Nombre => "Sistema de archivos / NAS";
    public bool Configurado => !string.IsNullOrWhiteSpace(_raiz);

    private string Ruta(string ubicacion)
    {
        var raiz = Path.GetFullPath(_raiz!);
        var ruta = Path.GetFullPath(Path.Combine(raiz, ubicacion));
        // Defensa contra rutas que intenten salir de la carpeta raíz.
        if (!ruta.StartsWith(raiz, StringComparison.OrdinalIgnoreCase)) throw new UnauthorizedAccessException("Ubicación fuera del almacenamiento.");
        return ruta;
    }

    public async Task GuardarAsync(string ubicacion, Stream contenido, long largo, CancellationToken ct)
    {
        var destino = Ruta(ubicacion);
        Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
        var temporal = destino + ".tmp";
        await using (var f = new FileStream(temporal, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.WriteThrough))
            await contenido.CopyToAsync(f, ct);
        // Escritura atómica: el archivo definitivo aparece completo o no aparece.
        File.Move(temporal, destino, overwrite: false);
        File.SetAttributes(destino, FileAttributes.ReadOnly);
    }

    public Task<Stream> AbrirAsync(string ubicacion, CancellationToken ct)
        => Task.FromResult<Stream>(new FileStream(Ruta(ubicacion), FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan));

    public Task EliminarAsync(string ubicacion, CancellationToken ct)
    {
        var ruta = Ruta(ubicacion);
        if (File.Exists(ruta))
        {
            File.SetAttributes(ruta, FileAttributes.Normal);
            File.Delete(ruta);
        }
        return Task.CompletedTask;
    }

    public async Task<EstadoProveedor> ProbarAsync(CancellationToken ct)
    {
        if (!Configurado) return new(Codigo, Nombre, false, false, "Sin ruta configurada (Almacenamiento:SistemaArchivos:Ruta).", null);
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var raiz = Path.GetFullPath(_raiz!);
            Directory.CreateDirectory(raiz);
            var prueba = Path.Combine(raiz, $".prueba-{Guid.NewGuid():N}");
            await File.WriteAllBytesAsync(prueba, [1, 2, 3], ct);
            File.Delete(prueba);
            var libre = new DriveInfo(Path.GetPathRoot(raiz)!).AvailableFreeSpace;
            return new(Codigo, Nombre, true, true, $"Escritura correcta en {raiz}. Libre: {libre / 1_073_741_824d:0.#} GiB.", reloj.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new(Codigo, Nombre, true, false, ex.Message, reloj.ElapsedMilliseconds);
        }
    }
}

/// <summary>Amazon S3 o compatible (MinIO, Wasabi, Ceph). Con Object Lock en el bucket, los objetos quedan en modo WORM.</summary>
public sealed class ProveedorS3(IConfiguration config) : IProveedorAlmacenamiento, IDisposable
{
    private readonly Lock _bloqueo = new();
    private (string Firma, AmazonS3Client? Cliente, string? Bucket, string Prefijo) _actual = ("", null, null, "sgdi/");
    public string Codigo => CodigosProveedor.S3;
    public string Nombre => "Amazon S3 (o compatible)";
    public bool Configurado => Actual().Cliente is not null;
    private AmazonS3Client? _cliente => Actual().Cliente;
    private string? _bucket => Actual().Bucket;
    private string _prefijo => Actual().Prefijo;

    /// <summary>El cliente se vuelve a crear si cambió la configuración (por ejemplo, desde la pantalla de integraciones).</summary>
    private (string Firma, AmazonS3Client? Cliente, string? Bucket, string Prefijo) Actual()
    {
        var s = config.GetSection("Almacenamiento:S3");
        var firma = string.Join("|", s["Bucket"], s["Url"], s["Region"], s["RutaEstilo"], s["Prefijo"], s["ClaveAcceso"], s["ClaveSecreta"]);
        lock (_bloqueo)
        {
            if (firma == _actual.Firma) return _actual;
            _actual.Cliente?.Dispose();
            var bucket = s["Bucket"];
            var prefijo = (s["Prefijo"] ?? "sgdi/").TrimStart('/');
            AmazonS3Client? cliente = null;
            if (!string.IsNullOrWhiteSpace(bucket))
            {
                var cfg = new AmazonS3Config { ForcePathStyle = s.GetValue("RutaEstilo", false) };
                if (!string.IsNullOrWhiteSpace(s["Url"])) cfg.ServiceURL = s["Url"];
                else cfg.RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(s["Region"] ?? "us-east-1");
                // Sin claves explícitas se usan las credenciales del entorno (rol de la instancia, OIDC, perfil).
                cliente = string.IsNullOrWhiteSpace(s["ClaveAcceso"])
                    ? new AmazonS3Client(cfg)
                    : new AmazonS3Client(new BasicAWSCredentials(s["ClaveAcceso"], s["ClaveSecreta"]), cfg);
            }
            return _actual = (firma, cliente, bucket, prefijo);
        }
    }

    private string Clave(string ubicacion) => _prefijo + ubicacion.Replace('\\', '/');

    public async Task GuardarAsync(string ubicacion, Stream contenido, long largo, CancellationToken ct)
        => await _cliente!.PutObjectAsync(new PutObjectRequest
        {
            BucketName = _bucket,
            Key = Clave(ubicacion),
            InputStream = contenido,
            ContentType = "application/octet-stream",
            AutoCloseStream = false,
            Headers = { ContentLength = largo },
        }, ct);

    public async Task<Stream> AbrirAsync(string ubicacion, CancellationToken ct)
    {
        var r = await _cliente!.GetObjectAsync(_bucket, Clave(ubicacion), ct);
        return r.ResponseStream;
    }

    public async Task EliminarAsync(string ubicacion, CancellationToken ct)
        => await _cliente!.DeleteObjectAsync(_bucket, Clave(ubicacion), ct);

    public async Task<EstadoProveedor> ProbarAsync(CancellationToken ct)
    {
        if (!Configurado) return new(Codigo, Nombre, false, false, "Sin bucket configurado (Almacenamiento:S3:Bucket).", null);
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var clave = Clave($".prueba-{Guid.NewGuid():N}");
            await _cliente!.PutObjectAsync(new PutObjectRequest { BucketName = _bucket, Key = clave, ContentBody = "ok" }, ct);
            await _cliente.DeleteObjectAsync(_bucket, clave, ct);
            return new(Codigo, Nombre, true, true, $"Escritura correcta en el bucket «{_bucket}».", reloj.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is AmazonServiceException or HttpRequestException)
        {
            return new(Codigo, Nombre, true, false, ex.Message, reloj.ElapsedMilliseconds);
        }
    }

    public void Dispose() => _actual.Cliente?.Dispose();
}

/// <summary>
/// Azure Blob Storage. Acepta cadena de conexión, cuenta y clave, o solo la cuenta (identidad administrada / Entra ID).
/// Con inmutabilidad (WORM) en el contenedor, los objetos no se pueden alterar ni borrar antes de su plazo.
/// </summary>
public sealed class ProveedorAzureBlob(IConfiguration config) : IProveedorAlmacenamiento
{
    private readonly Lock _bloqueo = new();
    private (string Firma, BlobContainerClient? Contenedor, string Prefijo) _actual = ("", null, "sgdi/");
    public string Codigo => CodigosProveedor.AzureBlob;
    public string Nombre => "Azure Blob Storage";
    public bool Configurado => Actual().Contenedor is not null;

    /// <summary>El cliente se vuelve a crear si cambió la configuración (por ejemplo, desde la pantalla de integraciones).</summary>
    private (string Firma, BlobContainerClient? Contenedor, string Prefijo) Actual()
    {
        var s = config.GetSection("Almacenamiento:AzureBlob");
        var firma = string.Join("|", s["CadenaConexion"], s["Cuenta"], s["Clave"], s["Url"], s["Contenedor"], s["Prefijo"]);
        lock (_bloqueo)
        {
            if (firma == _actual.Firma) return _actual;
            _actual = (firma, Crear(s), (s["Prefijo"] ?? "sgdi/").TrimStart('/'));
            return _actual;
        }
    }

    private static BlobContainerClient? Crear(IConfigurationSection s)
    {
        var contenedor = s["Contenedor"];
        if (string.IsNullOrWhiteSpace(contenedor)) return null;
        if (!string.IsNullOrWhiteSpace(s["CadenaConexion"])) return new BlobContainerClient(s["CadenaConexion"], contenedor);
        var cuenta = s["Cuenta"];
        var url = !string.IsNullOrWhiteSpace(s["Url"]) ? s["Url"]!.TrimEnd('/') : string.IsNullOrWhiteSpace(cuenta) ? null : $"https://{cuenta}.blob.core.windows.net";
        if (url is null) return null;
        var uri = new Uri($"{url}/{contenedor}");
        // Con clave de la cuenta, clave compartida; sin ella, la identidad del entorno (identidad administrada, az login).
        return string.IsNullOrWhiteSpace(s["Clave"])
            ? new BlobContainerClient(uri, new DefaultAzureCredential())
            : new BlobContainerClient(uri, new StorageSharedKeyCredential(cuenta, s["Clave"]));
    }

    /// <summary>
    /// Solo para el modo demo: crea el contenedor si no existe y borra los objetos bajo el prefijo, porque la demo recrea su
    /// base en cada arranque y los archivos anteriores quedarían huérfanos. Por seguridad se niega si ni el contenedor ni el
    /// prefijo contienen «demo» (así nunca vacía un repositorio real por un error de configuración). Devuelve lo borrado.
    /// </summary>
    public async Task<int> PrepararDemoAsync(bool vaciar, CancellationToken ct)
    {
        var (_, c, prefijo) = Actual();
        if (c is null) throw new InvalidOperationException("Azure Blob no está configurado.");
        if (!c.Name.Contains("demo", StringComparison.OrdinalIgnoreCase) && !prefijo.Contains("demo", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Por seguridad, la demo solo usa un contenedor o un prefijo que contenga «demo» (contenedor «{c.Name}», prefijo «{prefijo}»).");
        await c.CreateIfNotExistsAsync(cancellationToken: ct);
        if (!vaciar) return 0;
        var borrados = 0;
        await foreach (var b in c.GetBlobsAsync(prefix: prefijo, cancellationToken: ct))
        {
            await c.DeleteBlobIfExistsAsync(b.Name, DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: ct);
            borrados++;
        }
        return borrados;
    }

    private BlobClient Blob(string ubicacion)
    {
        var (_, c, prefijo) = Actual();
        return c!.GetBlobClient(prefijo + ubicacion.Replace('\\', '/'));
    }

    public async Task GuardarAsync(string ubicacion, Stream contenido, long largo, CancellationToken ct)
        // Sin sobrescribir: una ubicación se escribe una sola vez (como en el NAS).
        => await Blob(ubicacion).UploadAsync(contenido, new BlobUploadOptions
        {
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
            HttpHeaders = new BlobHttpHeaders { ContentType = "application/octet-stream" },
        }, ct);

    public async Task<Stream> AbrirAsync(string ubicacion, CancellationToken ct)
        => (await Blob(ubicacion).DownloadStreamingAsync(cancellationToken: ct)).Value.Content;

    public async Task EliminarAsync(string ubicacion, CancellationToken ct)
        => await Blob(ubicacion).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: ct);

    public async Task<EstadoProveedor> ProbarAsync(CancellationToken ct)
    {
        if (!Configurado) return new(Codigo, Nombre, false, false, "Sin contenedor configurado (Almacenamiento:AzureBlob:Contenedor y la cuenta o la cadena de conexión).", null);
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var b = Blob($".prueba-{Guid.NewGuid():N}");
            await b.UploadAsync(BinaryData.FromString("ok"), ct);
            await b.DeleteIfExistsAsync(cancellationToken: ct);
            return new(Codigo, Nombre, true, true, $"Escritura correcta en el contenedor «{Actual().Contenedor!.Name}».", reloj.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is RequestFailedException or AuthenticationFailedException or HttpRequestException)
        {
            return new(Codigo, Nombre, true, false, ex.Message, reloj.ElapsedMilliseconds);
        }
    }
}

/// <summary>
/// SharePoint Online por Microsoft Graph con una aplicación de Entra ID (permiso Sites.Selected sobre un solo sitio).
/// Archivos de más de 4 MiB se suben por sesión de carga en fragmentos.
/// </summary>
public sealed class ProveedorSharePoint(IConfiguration config, IHttpClientFactory http) : IProveedorAlmacenamiento
{
    private readonly IConfigurationSection _s = config.GetSection("Almacenamiento:SharePoint");
    private TokenCredential? _credencial;
    private string? _firmaCredencial;
    public string Codigo => CodigosProveedor.SharePoint;
    public string Nombre => "SharePoint Online";
    public bool Configurado => !string.IsNullOrWhiteSpace(_s["SitioId"]) && !string.IsNullOrWhiteSpace(_s["ClienteId"]);

    private string Base => $"https://graph.microsoft.com/v1.0/sites/{_s["SitioId"]}/drives/{_s["BibliotecaId"]}";
    private string Ruta(string ubicacion) => Uri.EscapeDataString($"{(_s["Carpeta"] ?? "SGDI").Trim('/')}/{ubicacion.Replace('\\', '/')}").Replace("%2F", "/");

    private async Task<HttpClient> ClienteAsync(CancellationToken ct)
    {
        var firma = string.Join("|", _s["InquilinoId"], _s["ClienteId"], _s["ClienteSecreto"]);
        if (_credencial is null || firma != _firmaCredencial)
        {
            _credencial = new ClientSecretCredential(_s["InquilinoId"], _s["ClienteId"], _s["ClienteSecreto"]);
            _firmaCredencial = firma;
        }
        var token = await _credencial.GetTokenAsync(new TokenRequestContext(["https://graph.microsoft.com/.default"]), ct);
        var c = http.CreateClient("graph");
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return c;
    }

    public async Task GuardarAsync(string ubicacion, Stream contenido, long largo, CancellationToken ct)
    {
        var c = await ClienteAsync(ct);
        if (largo <= 4 * 1024 * 1024)
        {
            using var r = await c.PutAsync($"{Base}/root:/{Ruta(ubicacion)}:/content?@microsoft.graph.conflictBehavior=fail", new StreamContent(contenido), ct);
            r.EnsureSuccessStatusCode();
            return;
        }
        using var sesion = await c.PostAsJsonAsync($"{Base}/root:/{Ruta(ubicacion)}:/createUploadSession",
            new { item = new Dictionary<string, string> { ["@microsoft.graph.conflictBehavior"] = "fail" } }, ct);
        sesion.EnsureSuccessStatusCode();
        var url = (await sesion.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("uploadUrl").GetString()!;
        using var subida = new HttpClient();
        var fragmento = new byte[10 * 320 * 1024]; // múltiplo de 320 KiB, como exige Graph
        long enviado = 0;
        while (enviado < largo)
        {
            var n = 0;
            while (n < fragmento.Length && enviado + n < largo)
            {
                var leido = await contenido.ReadAsync(fragmento.AsMemory(n, (int)Math.Min(fragmento.Length - n, largo - enviado - n)), ct);
                if (leido == 0) break;
                n += leido;
            }
            using var parte = new ByteArrayContent(fragmento, 0, n);
            parte.Headers.ContentRange = new ContentRangeHeaderValue(enviado, enviado + n - 1, largo);
            using var r = await subida.PutAsync(url, parte, ct);
            r.EnsureSuccessStatusCode();
            enviado += n;
        }
    }

    public async Task<Stream> AbrirAsync(string ubicacion, CancellationToken ct)
    {
        var c = await ClienteAsync(ct);
        var r = await c.GetAsync($"{Base}/root:/{Ruta(ubicacion)}:/content", HttpCompletionOption.ResponseHeadersRead, ct);
        r.EnsureSuccessStatusCode();
        return await r.Content.ReadAsStreamAsync(ct);
    }

    public async Task EliminarAsync(string ubicacion, CancellationToken ct)
    {
        var c = await ClienteAsync(ct);
        using var r = await c.DeleteAsync($"{Base}/root:/{Ruta(ubicacion)}", ct);
        if (r.StatusCode != System.Net.HttpStatusCode.NotFound) r.EnsureSuccessStatusCode();
    }

    public async Task<EstadoProveedor> ProbarAsync(CancellationToken ct)
    {
        if (!Configurado) return new(Codigo, Nombre, false, false, "Sin sitio o aplicación configurados (Almacenamiento:SharePoint).", null);
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var c = await ClienteAsync(ct);
            using var r = await c.GetAsync(Base, ct);
            return r.IsSuccessStatusCode
                ? new(Codigo, Nombre, true, true, "Conexión correcta con la biblioteca de documentos.", reloj.ElapsedMilliseconds)
                : new(Codigo, Nombre, true, false, $"Graph respondió {(int)r.StatusCode}.", reloj.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is AuthenticationFailedException or HttpRequestException)
        {
            return new(Codigo, Nombre, true, false, ex.Message, reloj.ElapsedMilliseconds);
        }
    }
}
