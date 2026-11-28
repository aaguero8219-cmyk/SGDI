using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using FirmaDoc = Sgdi.Dominio.Produccion.Firma;

namespace Sgdi.Infraestructura.Firmas;

/// <summary>
/// Sella firmas con una clave del sistema. Implementación por defecto: ECDSA P-256 con claves en la configuración.
/// Para firma digital certificada (PKCS#11, HSM, tarjeta de firma, servicio de firma remota) se sustituye esta interfaz.
/// </summary>
public interface IProveedorSello
{
    bool Configurado { get; }
    string ClaveActiva { get; }
    string Algoritmo { get; }
    string Sellar(byte[] datos);
    bool Verificar(byte[] datos, string sello, string claveId);
    /// <summary>Claves públicas (SubjectPublicKeyInfo en PEM) para que terceros verifiquen sin acceder al sistema.</summary>
    IReadOnlyDictionary<string, string> ClavesPublicas();
}

/// <summary>
/// Claves en <c>Firma:Claves:Activa</c> y <c>Firma:Claves:Lista:{id}</c> (PKCS#8 en Base64). Las anteriores se conservan
/// para verificar firmas antiguas: rotar no invalida nada.
/// </summary>
public sealed class SelloEcdsaConfigurado : IProveedorSello, IDisposable
{
    private readonly Dictionary<string, ECDsa> _claves = [];
    public string ClaveActiva { get; }
    public string Algoritmo => "ECDSA-P256-SHA256";
    public bool Configurado => _claves.ContainsKey(ClaveActiva);

    public SelloEcdsaConfigurado(IConfiguration config)
    {
        var s = config.GetSection("Firma:Claves");
        ClaveActiva = s["Activa"] ?? "";
        foreach (var hijo in s.GetSection("Lista").GetChildren())
        {
            if (string.IsNullOrWhiteSpace(hijo.Value)) continue;
            var k = ECDsa.Create();
            try { k.ImportPkcs8PrivateKey(Convert.FromBase64String(hijo.Value), out _); }
            catch (Exception ex) when (ex is FormatException or CryptographicException)
            {
                k.Dispose();
                throw new InvalidOperationException($"La clave de firma «{hijo.Key}» no es una clave PKCS#8 válida en Base64.", ex);
            }
            _claves[hijo.Key] = k;
        }
    }

    public string Sellar(byte[] datos)
    {
        if (!Configurado) throw new InvalidOperationException("No hay clave de firma configurada (Firma:Claves).");
        return Convert.ToBase64String(_claves[ClaveActiva].SignData(datos, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
    }

    public bool Verificar(byte[] datos, string sello, string claveId)
    {
        if (!_claves.TryGetValue(claveId, out var k)) return false;
        try { return k.VerifyData(datos, Convert.FromBase64String(sello), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence); }
        catch (FormatException) { return false; }
    }

    public IReadOnlyDictionary<string, string> ClavesPublicas() => _claves.ToDictionary(c => c.Key, c => c.Value.ExportSubjectPublicKeyInfoPem());

    public void Dispose()
    {
        foreach (var k in _claves.Values) k.Dispose();
    }

    /// <summary>Genera una clave nueva (para configurarla): PKCS#8 en Base64.</summary>
    public static string NuevaClave()
    {
        using var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return Convert.ToBase64String(k.ExportPkcs8PrivateKey());
    }
}

public sealed record SolicitudFirma(Documento Documento, int VersionNumero, string HuellaSha256, Usuario Firmante, string Calidad, string MetodoAutenticacion, string? Ip);

public sealed class ServicioFirma(SgdiDbContext db, IProveedorSello sello, TimeProvider reloj)
{
    private const string Alfabeto = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // sin 0/O ni 1/I: se dicta y transcribe sin errores

    /// <summary>Código público corto (XXXX-XXXX-XXXX), único, para verificar sin iniciar sesión.</summary>
    public async Task<string> NuevoCodigoAsync(CancellationToken ct)
    {
        while (true)
        {
            var b = RandomNumberGenerator.GetBytes(12);
            var s = new StringBuilder();
            for (var i = 0; i < 12; i++)
            {
                if (i is 4 or 8) s.Append('-');
                s.Append(Alfabeto[b[i] % Alfabeto.Length]);
            }
            var codigo = s.ToString();
            if (!await db.Firmas.AnyAsync(f => f.CodigoVerificacion == codigo, ct)) return codigo;
        }
    }

    /// <summary>Crea la firma (sin guardar): el llamador la agrega en la misma transacción que el documento.</summary>
    public FirmaDoc Firmar(SolicitudFirma s, string codigoVerificacion, DateTimeOffset? fecha = null)
    {
        var f = new FirmaDoc
        {
            DocumentoId = s.Documento.Id, VersionNumero = s.VersionNumero, FirmanteId = s.Firmante.Id, NombreFirmante = s.Firmante.NombreCompleto,
            CargoFirmante = s.Firmante.Cargo, Calidad = s.Calidad, HuellaSha256 = s.HuellaSha256, CodigoVerificacion = codigoVerificacion,
            MetodoAutenticacion = s.MetodoAutenticacion, Algoritmo = sello.Algoritmo, ClaveId = sello.ClaveActiva, Sello = "",
            Ip = s.Ip, FirmadoEn = fecha ?? Ahora(),
        };
        f.Sello = sello.Sellar(Encoding.UTF8.GetBytes(f.Canonico(s.Documento.Codigo)));
        return f;
    }

    /// <summary>Hora de firma ya truncada a microsegundos (la que se imprime y se sella).</summary>
    public DateTimeOffset Ahora() => TruncarAMicro(reloj.GetUtcNow());

    public bool Configurado => sello.Configurado;

    public bool Valida(FirmaDoc f, string codigoDocumento)
        => sello.Verificar(Encoding.UTF8.GetBytes(f.Canonico(codigoDocumento)), f.Sello, f.ClaveId);

    /// <summary>PostgreSQL guarda microsegundos: se trunca antes de sellar para que el texto canónico sea idéntico al releerlo.</summary>
    private static DateTimeOffset TruncarAMicro(DateTimeOffset d) => new(d.Ticks - d.Ticks % 10, d.Offset);
}
