using Sgdi.Api.Funciones;
using Xunit;

namespace Sgdi.Pruebas;

/// <summary>Manifiesto del portal como aplicación del celular.</summary>
public sealed class PruebasPortalApp
{
    [Fact]
    public void Lleva_el_nombre_y_el_color_de_la_empresa_y_su_propio_id()
    {
        var m = Publico.ManifiestoPortal("Municipalidad de Ejemplo", "#123ABC");
        Assert.Equal("/portal", m["id"]);
        Assert.Equal("Municipalidad de Ejemplo · Portal", m["name"]);
        Assert.Equal("Portal", m["short_name"]);            // nombre largo: el corto es genérico
        Assert.Equal("#123ABC", m["theme_color"]);
        Assert.Equal("/portal?origen=app", m["start_url"]);
        Assert.Equal("standalone", m["display"]);
    }

    [Theory]
    [InlineData(null, "Portal de consulta · Portal", "#0b1f4b")]
    [InlineData("IFAM", "IFAM · Portal", "#0b1f4b")]
    public void Valores_por_defecto_y_color_invalido(string? empresa, string nombre, string color)
    {
        var m = Publico.ManifiestoPortal(empresa, "rojo; background:url(x)");
        Assert.Equal(nombre, m["name"]);
        Assert.Equal(color, m["theme_color"]);
        if (empresa == "IFAM") Assert.Equal("IFAM", m["short_name"]);
    }
}
