using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Sgdi.Infraestructura.Almacenamiento;

namespace Sgdi.Pruebas;

public sealed class PruebasCifrado
{
    private static KekConfigurada Kek(params (string id, byte[] clave)[] claves)
    {
        var datos = new Dictionary<string, string?> { ["Almacenamiento:Claves:Activa"] = claves[^1].id };
        foreach (var (id, c) in claves) datos[$"Almacenamiento:Claves:Lista:{id}"] = Convert.ToBase64String(c);
        return new KekConfigurada(new ConfigurationBuilder().AddInMemoryCollection(datos).Build());
    }

    private static readonly byte[] K1 = RandomNumberGenerator.GetBytes(32);

    private static async Task<(byte[] cifrado, ResultadoCifrado r)> CifrarAsync(CifradoEnvolvente c, byte[] datos)
    {
        using var salida = new MemoryStream();
        var r = await c.CifrarAsync(new MemoryStream(datos), salida, default);
        return (salida.ToArray(), r);
    }

    private static async Task<byte[]> DescifrarAsync(CifradoEnvolvente c, byte[] cifrado, ResultadoCifrado r)
    {
        using var salida = new MemoryStream();
        await c.DescifrarAsync(new MemoryStream(cifrado), salida, r.DekEnvuelta, r.KekId, default);
        return salida.ToArray();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(CifradoEnvolvente.Segmento - 1)]
    [InlineData(CifradoEnvolvente.Segmento)]
    [InlineData(CifradoEnvolvente.Segmento + 1)]
    [InlineData(3 * CifradoEnvolvente.Segmento)]
    public async Task Cifra_y_descifra_sin_perdida(int largo)
    {
        var c = new CifradoEnvolvente(Kek(("k1", K1)));
        var datos = RandomNumberGenerator.GetBytes(largo);
        var (cifrado, r) = await CifrarAsync(c, datos);
        Assert.Equal(largo, r.Tamano);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(datos)), r.HuellaSha256);
        Assert.Equal(datos, await DescifrarAsync(c, cifrado, r));
    }

    [Fact]
    public async Task Cada_cifrado_usa_una_clave_distinta()
    {
        var c = new CifradoEnvolvente(Kek(("k1", K1)));
        var datos = "mismo contenido"u8.ToArray();
        var (a, ra) = await CifrarAsync(c, datos);
        var (b, rb) = await CifrarAsync(c, datos);
        Assert.NotEqual(ra.DekEnvuelta, rb.DekEnvuelta);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public async Task Detecta_un_byte_alterado()
    {
        var c = new CifradoEnvolvente(Kek(("k1", K1)));
        var (cifrado, r) = await CifrarAsync(c, RandomNumberGenerator.GetBytes(CifradoEnvolvente.Segmento + 100));
        cifrado[CifradoEnvolvente.Segmento + 40] ^= 1;
        await Assert.ThrowsAnyAsync<CryptographicException>(() => DescifrarAsync(c, cifrado, r));
    }

    [Fact]
    public async Task Detecta_el_truncado_en_el_limite_de_un_segmento()
    {
        var c = new CifradoEnvolvente(Kek(("k1", K1)));
        var (cifrado, r) = await CifrarAsync(c, RandomNumberGenerator.GetBytes(2 * CifradoEnvolvente.Segmento + 10));
        // Se elimina el último segmento completo: el anterior no estaba marcado como final.
        var truncado = cifrado[..(17 + 2 * (CifradoEnvolvente.Segmento + 16))];
        await Assert.ThrowsAnyAsync<CryptographicException>(() => DescifrarAsync(c, truncado, r));
    }

    [Fact]
    public async Task Rotar_la_clave_maestra_conserva_lo_anterior()
    {
        var k2 = RandomNumberGenerator.GetBytes(32);
        var (cifrado, r) = await CifrarAsync(new CifradoEnvolvente(Kek(("k1", K1))), "documento antiguo"u8.ToArray());
        var rotado = new CifradoEnvolvente(Kek(("k1", K1), ("k2", k2)));
        Assert.Equal("documento antiguo"u8.ToArray(), await DescifrarAsync(rotado, cifrado, r));
        var (_, nuevo) = await CifrarAsync(rotado, [1, 2, 3]);
        Assert.Equal("k2", nuevo.KekId);
    }

    [Fact]
    public async Task Sin_la_clave_maestra_no_se_puede_descifrar()
    {
        var (cifrado, r) = await CifrarAsync(new CifradoEnvolvente(Kek(("k1", K1))), [1, 2, 3]);
        var otra = new CifradoEnvolvente(Kek(("k1", RandomNumberGenerator.GetBytes(32))));
        await Assert.ThrowsAnyAsync<CryptographicException>(() => DescifrarAsync(otra, cifrado, r));
    }
}
