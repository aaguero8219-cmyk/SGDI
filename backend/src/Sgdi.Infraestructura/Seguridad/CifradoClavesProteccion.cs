using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Sgdi.Infraestructura.Seguridad;

/// <summary>
/// Cifra con la KEK (AES-256-GCM) las claves de Data Protection que se guardan en la base. Sin esto, un volcado de la base
/// bastaría para descifrar los secretos de integraciones y webhooks. Las claves ya guardadas sin cifrar se siguen leyendo.
/// Al rotar la KEK, conserve la anterior en Almacenamiento:Claves:Lista (como para los archivos).
/// </summary>
public sealed class CifradorXmlKek(string kekId, byte[] kek) : IXmlEncryptor
{
    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        var datos = Encoding.UTF8.GetBytes(plaintextElement.ToString(SaveOptions.DisableFormatting));
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cifrado = new byte[datos.Length];
        var etiqueta = new byte[16];
        using (var aes = new AesGcm(kek, 16)) aes.Encrypt(nonce, datos, cifrado, etiqueta, Encoding.UTF8.GetBytes(kekId));
        CryptographicOperations.ZeroMemory(datos);
        var e = new XElement("cifradoKek", new XAttribute("kek", kekId),
            new XElement("nonce", Convert.ToBase64String(nonce)), new XElement("etiqueta", Convert.ToBase64String(etiqueta)), new XElement("datos", Convert.ToBase64String(cifrado)));
        return new EncryptedXmlInfo(e, typeof(DescifradorXmlKek));
    }

    /// <summary>La KEK activa de la configuración, o null si no hay (en ese caso las claves se guardan como antes).</summary>
    public static (string Id, byte[] Clave)? KekActiva(IConfiguration config)
    {
        var id = config["Almacenamiento:Claves:Activa"];
        return string.IsNullOrEmpty(id) || ClaveDe(config, id) is not { } k ? null : (id, k);
    }

    internal static byte[]? ClaveDe(IConfiguration config, string id)
    {
        try { return config[$"Almacenamiento:Claves:Lista:{id}"] is { Length: > 0 } b && Convert.FromBase64String(b) is { Length: 32 } k ? k : null; }
        catch (FormatException) { return null; }
    }
}

public sealed class DescifradorXmlKek(IServiceProvider servicios) : IXmlDecryptor
{
    public XElement Decrypt(XElement encryptedElement)
    {
        var id = encryptedElement.Attribute("kek")?.Value ?? throw new CryptographicException("Clave de protección sin identificador de KEK.");
        var kek = CifradorXmlKek.ClaveDe(servicios.GetRequiredService<IConfiguration>(), id)
            ?? throw new CryptographicException($"No está configurada la KEK «{id}» con la que se cifraron las claves de protección.");
        var nonce = Convert.FromBase64String(encryptedElement.Element("nonce")!.Value);
        var etiqueta = Convert.FromBase64String(encryptedElement.Element("etiqueta")!.Value);
        var cifrado = Convert.FromBase64String(encryptedElement.Element("datos")!.Value);
        var datos = new byte[cifrado.Length];
        using (var aes = new AesGcm(kek, 16)) aes.Decrypt(nonce, cifrado, etiqueta, datos, Encoding.UTF8.GetBytes(id));
        try { return XElement.Parse(Encoding.UTF8.GetString(datos)); }
        finally { CryptographicOperations.ZeroMemory(datos); }
    }
}
