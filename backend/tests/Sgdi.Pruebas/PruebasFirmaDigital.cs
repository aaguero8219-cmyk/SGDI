using Sgdi.Dominio.FirmaDigital;

namespace Sgdi.Pruebas;

public sealed class PruebasFirmaDigital
{
    [Theory]
    [InlineData("CPF-01-0234-0567", "102340567")]
    [InlineData("1-0234-0567", "102340567")]
    [InlineData("01-0234-0567", "102340567")]
    [InlineData("102340567", "102340567")]
    [InlineData(" cpf-09-0001-0002 ", "900010002")]
    [InlineData("CPJ-3-101-123456", "3101123456")]
    public void La_identificacion_del_certificado_y_la_de_la_cuenta_se_normalizan_igual(string entrada, string esperado)
        => Assert.Equal(esperado, Identificaciones.Normalizar(entrada));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("SIN-NUMERO")]
    public void Sin_digitos_no_hay_identificacion(string? entrada) => Assert.Null(Identificaciones.Normalizar(entrada));

    [Fact]
    public void La_verificacion_publica_solo_muestra_los_ultimos_digitos()
    {
        Assert.Equal("••••••567", Identificaciones.Enmascarar("102340567"));
        Assert.Equal("—", Identificaciones.Enmascarar(null));
    }
}

public sealed class PruebasSistemasConectados
{
    [Fact]
    public void El_prefijo_se_lee_aunque_el_secreto_tenga_guiones_bajos()
    {
        Assert.Equal("ab12cd34ef", Sgdi.Infraestructura.Integraciones.ClavesApi.PrefijoDe("sgdi_ab12cd34ef_a_b_c"));
        Assert.Null(Sgdi.Infraestructura.Integraciones.ClavesApi.PrefijoDe("otra_cosa"));
        for (var i = 0; i < 200; i++)
        {
            var (clave, prefijo, _) = Sgdi.Infraestructura.Integraciones.ClavesApi.Nueva();
            Assert.Equal(prefijo, Sgdi.Infraestructura.Integraciones.ClavesApi.PrefijoDe(clave));
        }
    }

    [Theory]
    [InlineData(null, "8.8.8.8", true)]
    [InlineData("10.20.30.0/24", "10.20.30.7", true)]
    [InlineData("10.20.30.0/24", "10.20.31.7", false)]
    [InlineData("192.168.1.5, 10.0.0.0/8", "192.168.1.5", true)]
    public void Redes_permitidas(string? lista, string ip, bool esperado)
        => Assert.Equal(esperado, Sgdi.Infraestructura.Integraciones.ClavesApi.IpPermitida(lista, System.Net.IPAddress.Parse(ip)));

    [Theory]
    [InlineData("10.1.2.3", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("169.254.169.254", true)]
    [InlineData("192.168.0.10", true)]
    [InlineData("::1", true)]
    [InlineData("8.8.8.8", false)]
    public void Los_webhooks_no_alcanzan_la_red_interna(string ip, bool privada)
        => Assert.Equal(privada, Sgdi.Infraestructura.Integraciones.DestinosWebhook.Privada(System.Net.IPAddress.Parse(ip)));

    [Fact]
    public void La_firma_del_webhook_es_reproducible()
        => Assert.Equal(Sgdi.Infraestructura.Integraciones.FirmaWebhook.Calcular("s", 1, "{}"), Sgdi.Infraestructura.Integraciones.FirmaWebhook.Calcular("s", 1, "{}"));
}
