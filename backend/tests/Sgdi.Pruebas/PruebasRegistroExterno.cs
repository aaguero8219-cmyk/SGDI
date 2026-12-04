using Sgdi.Api.Funciones;
using Sgdi.Dominio.Archivo;

namespace Sgdi.Pruebas;

public sealed class PruebasRegistroExterno
{
    private static CorresponsalRegistro C(string? usuario = null, Guid? ente = null, string? nombre = null)
        => new(usuario, ente, nombre, null, null, null, null, null, null);

    [Fact]
    public void Cada_corresponsal_se_indica_de_una_sola_forma()
    {
        Assert.Equal("usuario", RegistroExternoApi.FormaDe(C(usuario: "ana@empresa.com")));
        Assert.Equal("enteExternoId", RegistroExternoApi.FormaDe(C(ente: Guid.NewGuid())));
        Assert.Equal("nombre", RegistroExternoApi.FormaDe(C(nombre: "Ministerio de Hacienda")));
        Assert.Null(RegistroExternoApi.FormaDe(C()));
        Assert.Null(RegistroExternoApi.FormaDe(C(usuario: "ana", nombre: "Ministerio")));
        Assert.Null(RegistroExternoApi.FormaDe(C(usuario: "  ")));
    }

    [Fact]
    public void Los_destinatarios_se_unen_sin_repetidos_como_en_la_pantalla()
    {
        Assert.Equal("Ana Mora, Directora, Hacienda; Luis Rojas, Jefe, Finanzas",
            RegistroExternoApi.UnirDestinatarios(["Ana Mora, Directora, Hacienda", " Luis Rojas, Jefe, Finanzas ", "ana mora, directora, hacienda", ""]));
    }

    [Fact]
    public void Los_errores_del_nucleo_salen_con_los_nombres_de_la_api()
    {
        var r = RegistroExternoApi.NombresDeLaApi(Sgdi.Api.Web.Respuestas.Validacion("areaProductoraId", "Indique el área productora."));
        var v = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>(r);
        var d = Assert.IsType<Microsoft.AspNetCore.Http.HttpValidationProblemDetails>(v.ProblemDetails);
        Assert.Equal(["areaProductora"], d.Errors.Keys);
    }

    [Theory]
    [InlineData(null, TipoDistribucion.Tramite)]
    [InlineData("tramite", TipoDistribucion.Tramite)]
    [InlineData("Trámite", TipoDistribucion.Tramite)]
    [InlineData("copia", TipoDistribucion.Copia)]
    [InlineData("informacion", TipoDistribucion.Copia)]
    [InlineData("urgente", null)]
    public void El_tipo_de_distribucion_admite_tramite_o_copia(string? texto, TipoDistribucion? esperado)
        => Assert.Equal(esperado, RegistroExternoApi.TipoDistribucionDe(texto));
}
