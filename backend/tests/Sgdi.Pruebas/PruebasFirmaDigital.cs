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
