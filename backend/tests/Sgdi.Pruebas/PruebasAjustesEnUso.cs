using Sgdi.Infraestructura.Integraciones;

namespace Sgdi.Pruebas;

/// <summary>La pantalla de integraciones muestra la cuenta y la URL de Azure Blob tomadas de la cadena de conexión, nunca la clave.</summary>
public sealed class PruebasAjustesEnUso
{
    private const string Cadena = "DefaultEndpointsProtocol=https;AccountName=stprueba;AccountKey=Q0xBVkUtU0VDUkVUQQ==;EndpointSuffix=core.windows.net";

    private static DefinicionAjuste Campo(string campo) =>
        CatalogoAjustes.Fijos.Single(d => d.Grupo == CatalogoAjustes.GrupoAzureBlob && d.Campo == campo);

    [Fact]
    public void La_cuenta_y_la_url_salen_de_la_cadena_sin_la_clave()
    {
        Assert.Equal("stprueba", ServicioAjustes.EnUso(Campo("Cuenta"), Cadena));
        Assert.Equal("https://stprueba.blob.core.windows.net", ServicioAjustes.EnUso(Campo("Url"), Cadena));
        foreach (var d in CatalogoAjustes.Fijos)
            Assert.DoesNotContain("Q0xBVkUtU0VDUkVUQQ", ServicioAjustes.EnUso(d, Cadena) ?? "");
    }

    [Fact]
    public void Con_punto_de_conexion_explicito_o_sin_cadena()
    {
        Assert.Equal("https://otro.example/blob", ServicioAjustes.EnUso(Campo("Url"), "AccountName=x;AccountKey=k;BlobEndpoint=https://otro.example/blob"));
        Assert.Null(ServicioAjustes.EnUso(Campo("Cuenta"), null));
        Assert.Null(ServicioAjustes.EnUso(Campo("Contenedor"), Cadena));
    }
}
