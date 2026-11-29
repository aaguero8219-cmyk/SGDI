using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using PdfSharp.Pdf.IO;
using PdfSharp.Pdf.Signatures;

namespace Sgdi.Infraestructura.Firmas;

public sealed record ResultadoPades(byte[] Pdf, string Sujeto, string HuellaCertificado);
public sealed record VerificacionPades(bool Presente, bool Valida, bool CubreTodo, string? Sujeto, string? Detalle);

/// <summary>
/// Firma digital PAdES (PKCS#7/CMS separado, SHA-256) incrustada en el PDF con el certificado de la organización
/// (sello electrónico). Cualquier lector de PDF muestra la firma y detecta modificaciones posteriores.
/// Configuración: <c>Firma:Certificado:Archivo</c> (o <c>Base64</c>) con un PKCS#12 y <c>Firma:Certificado:Contrasena</c>;
/// opcional <c>Firma:Certificado:SelloTiempo</c> (URL de una TSA RFC 3161).
/// </summary>
public sealed partial class FirmaPades : IDisposable
{
    private readonly X509Certificate2? _certificado;
    private readonly Uri? _tsa;
    public bool Configurado => _certificado is not null;
    public string? Sujeto => _certificado?.Subject;

    public FirmaPades(IConfiguration config)
    {
        var s = config.GetSection("Firma:Certificado");
        byte[]? pfx = null;
        if (!string.IsNullOrWhiteSpace(s["Archivo"])) pfx = File.ReadAllBytes(s["Archivo"]!);
        else if (!string.IsNullOrWhiteSpace(s["Base64"])) pfx = Convert.FromBase64String(s["Base64"]!);
        if (pfx is not null)
        {
            try { _certificado = X509CertificateLoader.LoadPkcs12(pfx, s["Contrasena"], X509KeyStorageFlags.EphemeralKeySet); }
            catch (CryptographicException ex) { throw new InvalidOperationException("No se pudo abrir el certificado de firma PAdES (archivo o contraseña incorrectos).", ex); }
            if (!_certificado.HasPrivateKey) throw new InvalidOperationException("El certificado de firma PAdES no incluye la clave privada.");
        }
        if (Uri.TryCreate(s["SelloTiempo"], UriKind.Absolute, out var tsa)) _tsa = tsa;
    }

    public ResultadoPades Firmar(byte[] pdf, string razon, string? lugar, string? contacto)
    {
        if (_certificado is null) throw new InvalidOperationException("No hay certificado PAdES configurado.");
        using var entrada = new MemoryStream(pdf);
        using var doc = PdfReader.Open(entrada, PdfDocumentOpenMode.Modify);
        var opciones = new DigitalSignatureOptions { Reason = razon, Location = lugar ?? "", ContactInfo = contacto ?? "", AppName = "SGDI" };
        DigitalSignatureHandler.ForDocument(doc, new PdfSharpDefaultSigner(_certificado, PdfMessageDigestType.SHA256, _tsa), opciones);
        using var salida = new MemoryStream();
        doc.Save(salida, false);
        return new ResultadoPades(salida.ToArray(), _certificado.Subject, Convert.ToHexStringLower(SHA256.HashData(_certificado.RawData)));
    }

    /// <summary>
    /// Verifica la última firma incrustada: que el CMS sea válido sobre los rangos firmados y que esos rangos cubran todo el
    /// archivo salvo el hueco de la propia firma (si no, hubo cambios agregados después de firmar).
    /// </summary>
    public static VerificacionPades Verificar(byte[] pdf)
    {
        var texto = Encoding.Latin1.GetString(pdf);
        var rangos = RangoBytes().Matches(texto);
        if (rangos.Count == 0) return new(false, false, false, null, "El PDF no tiene firma incrustada.");
        var m = rangos[^1];
        var r = Enumerable.Range(1, 4).Select(i => long.Parse(m.Groups[i].Value)).ToArray();
        if (r[0] != 0 || r[2] + r[3] > pdf.Length || r[1] > r[2]) return new(true, false, false, null, "Rango de bytes inválido.");
        // El hueco contiene «<hex>»: se toma lo que hay entre los delimitadores.
        var hex = texto.Substring((int)r[1] + 1, (int)(r[2] - r[1] - 2)).TrimEnd('0');
        if (hex.Length % 2 == 1) hex += "0";
        var firmado = new byte[r[1] + r[3]];
        Array.Copy(pdf, 0, firmado, 0, r[1]);
        Array.Copy(pdf, r[2], firmado, r[1], r[3]);
        try
        {
            var cms = new SignedCms(new ContentInfo(firmado), detached: true);
            cms.Decode(Convert.FromHexString(hex));
            cms.CheckSignature(verifySignatureOnly: true);
            var sujeto = cms.SignerInfos[0].Certificate?.Subject;
            var cubre = r[2] + r[3] == pdf.Length;
            return new(true, true, cubre, sujeto, cubre ? "Firma PAdES válida; el archivo no cambió después de firmarse." : "La firma es válida, pero el archivo tiene contenido agregado después de firmarse.");
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return new(true, false, false, null, $"La firma incrustada no es válida: {ex.Message}");
        }
    }

    public void Dispose() => _certificado?.Dispose();

    [GeneratedRegex(@"/ByteRange\s*\[\s*(\d+)\s+(\d+)\s+(\d+)\s+(\d+)\s*\]")]
    private static partial Regex RangoBytes();
}
