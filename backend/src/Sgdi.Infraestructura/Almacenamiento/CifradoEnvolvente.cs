using System.Buffers.Binary;
using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;

namespace Sgdi.Infraestructura.Almacenamiento;

/// <summary>
/// Claves maestras (KEK) que envuelven las claves de cada archivo. Se configuran fuera del repositorio:
/// <c>Almacenamiento:Claves:Activa</c> = id y <c>Almacenamiento:Claves:Lista:{id}</c> = 32 bytes en Base64.
/// Para rotar: agregue una clave nueva y márquela activa; las anteriores se conservan para descifrar.
/// En producción esta interfaz puede implementarse con Azure Key Vault o un HSM sin cambiar el resto.
/// </summary>
public interface IProveedorKek
{
    string Activa { get; }
    byte[] Envolver(ReadOnlySpan<byte> dek, out string kekId);
    byte[] Desenvolver(ReadOnlySpan<byte> envuelta, string kekId);
}

public sealed class KekConfigurada : IProveedorKek
{
    private readonly Dictionary<string, byte[]> _claves;
    public string Activa { get; }

    public KekConfigurada(IConfiguration config)
    {
        var s = config.GetSection("Almacenamiento:Claves");
        _claves = s.GetSection("Lista").GetChildren()
            .ToDictionary(c => c.Key, c => Convert.FromBase64String(c.Value ?? ""));
        Activa = s["Activa"] ?? _claves.Keys.FirstOrDefault() ?? "";
        foreach (var (id, k) in _claves)
            if (k.Length != 32) throw new InvalidOperationException($"La clave maestra «{id}» debe tener 32 bytes (Base64 de 44 caracteres).");
    }

    public bool Configurada => _claves.ContainsKey(Activa);

    public byte[] Envolver(ReadOnlySpan<byte> dek, out string kekId)
    {
        kekId = Activa;
        if (!_claves.TryGetValue(Activa, out var kek)) throw new InvalidOperationException("No hay clave maestra configurada (Almacenamiento:Claves).");
        var r = new byte[12 + dek.Length + 16];
        RandomNumberGenerator.Fill(r.AsSpan(0, 12));
        using var gcm = new AesGcm(kek, 16);
        gcm.Encrypt(r.AsSpan(0, 12), dek, r.AsSpan(12, dek.Length), r.AsSpan(12 + dek.Length), System.Text.Encoding.ASCII.GetBytes(kekId));
        return r;
    }

    public byte[] Desenvolver(ReadOnlySpan<byte> envuelta, string kekId)
    {
        if (!_claves.TryGetValue(kekId, out var kek)) throw new CryptographicException($"La clave maestra «{kekId}» no está disponible.");
        var dek = new byte[envuelta.Length - 28];
        using var gcm = new AesGcm(kek, 16);
        gcm.Decrypt(envuelta[..12], envuelta.Slice(12, dek.Length), envuelta[^16..], dek, System.Text.Encoding.ASCII.GetBytes(kekId));
        return dek;
    }
}

public sealed record ResultadoCifrado(string DekEnvuelta, string KekId, long Tamano, string HuellaSha256);

/// <summary>
/// Cifrado de archivos con AES-256-GCM por segmentos de 1 MiB (formato «SGDI1»):
/// encabezado [«SGDI1»][tamaño de segmento][nonce base 8 bytes] y luego, por segmento, texto cifrado + etiqueta de 16 bytes.
/// Cada segmento usa nonce = base ‖ índice y autentica su índice y si es el último: se detecta cualquier alteración,
/// reordenamiento o truncado. Permite cifrar y descifrar en flujo, sin cargar el archivo completo en memoria.
/// </summary>
public sealed class CifradoEnvolvente(IProveedorKek kek)
{
    public const int Segmento = 1024 * 1024;
    private static readonly byte[] Magia = "SGDI1"u8.ToArray();
    private const int LargoEncabezado = 5 + 4 + 8;

    public async Task<ResultadoCifrado> CifrarAsync(Stream entrada, Stream salida, CancellationToken ct)
    {
        var dek = RandomNumberGenerator.GetBytes(32);
        try
        {
            var encabezado = new byte[LargoEncabezado];
            Magia.CopyTo(encabezado, 0);
            BinaryPrimitives.WriteInt32BigEndian(encabezado.AsSpan(5), Segmento);
            RandomNumberGenerator.Fill(encabezado.AsSpan(9, 8));
            await salida.WriteAsync(encabezado, ct);

            using var gcm = new AesGcm(dek, 16);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var actual = new byte[Segmento];
            var siguiente = new byte[Segmento];
            var cifrado = new byte[Segmento + 16];
            var nActual = await LeerCompletoAsync(entrada, actual, ct);
            long total = 0;
            uint indice = 0;
            while (true)
            {
                var nSiguiente = nActual == Segmento ? await LeerCompletoAsync(entrada, siguiente, ct) : 0;
                var final = nSiguiente == 0;
                sha.AppendData(actual, 0, nActual);
                total += nActual;
                gcm.Encrypt(Nonce(encabezado, indice), actual.AsSpan(0, nActual), cifrado.AsSpan(0, nActual), cifrado.AsSpan(nActual, 16), Aad(encabezado, indice, final));
                await salida.WriteAsync(cifrado.AsMemory(0, nActual + 16), ct);
                if (final) break;
                (actual, siguiente) = (siguiente, actual);
                nActual = nSiguiente;
                indice++;
            }
            var envuelta = kek.Envolver(dek, out var kekId);
            return new ResultadoCifrado(Convert.ToBase64String(envuelta), kekId, total, Convert.ToHexStringLower(sha.GetHashAndReset()));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dek);
        }
    }

    /// <summary>Descifra en flujo hacia <paramref name="salida"/> y devuelve la huella SHA-256 del contenido.</summary>
    public async Task<string> DescifrarAsync(Stream entrada, Stream salida, string dekEnvuelta, string kekId, CancellationToken ct)
    {
        var dek = kek.Desenvolver(Convert.FromBase64String(dekEnvuelta), kekId);
        try
        {
            var encabezado = new byte[LargoEncabezado];
            if (await LeerCompletoAsync(entrada, encabezado, ct) != LargoEncabezado || !encabezado.AsSpan(0, 5).SequenceEqual(Magia))
                throw new CryptographicException("El archivo no tiene el formato cifrado del SGDI.");
            var tamSegmento = BinaryPrimitives.ReadInt32BigEndian(encabezado.AsSpan(5));
            if (tamSegmento is <= 0 or > 64 * 1024 * 1024) throw new CryptographicException("Encabezado cifrado no válido.");

            using var gcm = new AesGcm(dek, 16);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var actual = new byte[tamSegmento + 16];
            var siguiente = new byte[tamSegmento + 16];
            var claro = new byte[tamSegmento];
            var nActual = await LeerCompletoAsync(entrada, actual, ct);
            uint indice = 0;
            while (true)
            {
                if (nActual < 16) throw new CryptographicException("El archivo cifrado está truncado.");
                var nSiguiente = nActual == actual.Length ? await LeerCompletoAsync(entrada, siguiente, ct) : 0;
                var final = nSiguiente == 0;
                var largo = nActual - 16;
                gcm.Decrypt(Nonce(encabezado, indice), actual.AsSpan(0, largo), actual.AsSpan(largo, 16), claro.AsSpan(0, largo), Aad(encabezado, indice, final));
                sha.AppendData(claro, 0, largo);
                await salida.WriteAsync(claro.AsMemory(0, largo), ct);
                if (final) break;
                (actual, siguiente) = (siguiente, actual);
                nActual = nSiguiente;
                indice++;
            }
            return Convert.ToHexStringLower(sha.GetHashAndReset());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dek);
        }
    }

    private static byte[] Nonce(byte[] encabezado, uint indice)
    {
        var n = new byte[12];
        encabezado.AsSpan(9, 8).CopyTo(n);
        BinaryPrimitives.WriteUInt32BigEndian(n.AsSpan(8), indice);
        return n;
    }

    private static byte[] Aad(byte[] encabezado, uint indice, bool final)
    {
        var a = new byte[LargoEncabezado + 5];
        encabezado.CopyTo(a, 0);
        BinaryPrimitives.WriteUInt32BigEndian(a.AsSpan(LargoEncabezado), indice);
        a[^1] = final ? (byte)1 : (byte)0;
        return a;
    }

    private static async Task<int> LeerCompletoAsync(Stream s, byte[] buffer, CancellationToken ct)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = await s.ReadAsync(buffer.AsMemory(total), ct);
            if (n == 0) break;
            total += n;
        }
        return total;
    }
}
