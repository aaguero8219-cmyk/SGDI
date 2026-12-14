using Sgdi.Infraestructura.Produccion;

namespace Sgdi.Pruebas;

public sealed class PruebasDatosPersonales
{
    private const string Texto = """
        San José, 3 de marzo de 2026
        Señora Ana Lucía Rodríguez Mora
        Presente

        En atención a la denuncia presentada por el denunciante Carlos Jiménez Vargas, domicilio: Barrio Escalante, 200 m norte de la iglesia.
        Yo, María Fernanda Solís Castro, hago constar que el salario bruto de ₡1.250.000 se depositará en la cuenta CR05 0152 0200 1026 2840 66.
        El vehículo placa BCD-123 y la finca 1-234567-000 quedan como garantía. Fecha de nacimiento: 12/05/1980.
        Diagnóstico: hipertensión arterial controlada.
        Atentamente, Licda. Ana Lucía Rodríguez Mora
        """;

    [Fact]
    public void Detecta_nombres_direcciones_cuentas_y_otros_datos()
    {
        var d = DetectorDatosPersonales.Detectar(Texto);
        string? Cat(string texto) => d.FirstOrDefault(x => x.Texto.Equals(texto, StringComparison.OrdinalIgnoreCase))?.Categoria;
        Assert.Equal("Nombre", Cat("Ana Lucía Rodríguez Mora"));
        Assert.Equal("Nombre", Cat("Carlos Jiménez Vargas"));
        Assert.Equal("Nombre", Cat("María Fernanda Solís Castro"));
        Assert.Equal("Dirección", Cat("Barrio Escalante, 200 m norte de la iglesia"));
        Assert.Equal("Cuenta bancaria", Cat("CR05 0152 0200 1026 2840 66"));
        Assert.Equal("Placa de vehículo", Cat("BCD-123"));
        Assert.Equal("Finca o matrícula", Cat("1-234567-000"));
        Assert.Equal("Fecha de nacimiento", Cat("12/05/1980"));
        Assert.Equal("Dato de salud", Cat("hipertensión arterial controlada"));
        Assert.Contains(d, x => x.Categoria == "Salario o ingreso" && x.Texto.Contains("1.250.000"));
        // El nombre repetido se cuenta, no se duplica.
        Assert.Equal(2, d.Single(x => x.Texto == "Ana Lucía Rodríguez Mora").Apariciones);
    }

    [Fact]
    public void No_confunde_cargos_ni_saludos_con_personas()
    {
        var d = DetectorDatosPersonales.Detectar("Estimado señor Gerente General: Presente. La señora Directora de Archivo Central aprobó el informe.");
        Assert.DoesNotContain(d, x => x.Categoria == "Nombre");
        Assert.Empty(DetectorDatosPersonales.Detectar(""));
    }
}
