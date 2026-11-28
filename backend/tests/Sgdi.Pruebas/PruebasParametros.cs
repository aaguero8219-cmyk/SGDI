using Sgdi.Dominio.Parametrizacion;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Pruebas;

public sealed class PruebasParametros
{
    private static Parametro P(TipoParametro tipo, int? min = null, int? max = null, string? opciones = null)
        => new() { Clave = "x", Grupo = "g", Nombre = "n", Tipo = tipo, Minimo = min, Maximo = max, Opciones = opciones };

    [Theory]
    [InlineData(TipoParametro.Entero, "12", true)]
    [InlineData(TipoParametro.Entero, "doce", false)]
    [InlineData(TipoParametro.Booleano, "true", true)]
    [InlineData(TipoParametro.Booleano, "si", false)]
    [InlineData(TipoParametro.Color, "#1e4fd8", true)]
    [InlineData(TipoParametro.Color, "azul", false)]
    [InlineData(TipoParametro.Url, "https://empresa.local/logo.svg", true)]
    [InlineData(TipoParametro.Url, "javascript:alert(1)", false)]
    [InlineData(TipoParametro.Correo, "a@b.cr", true)]
    [InlineData(TipoParametro.Json, "{\"a\":1}", true)]
    [InlineData(TipoParametro.Json, "{a:", false)]
    public void Valida_segun_el_tipo(TipoParametro tipo, string valor, bool valido)
        => Assert.Equal(valido, ServicioParametros.Validar(P(tipo), valor) is null);

    [Fact]
    public void Respeta_minimo_maximo_y_opciones()
    {
        Assert.NotNull(ServicioParametros.Validar(P(TipoParametro.Entero, 8, 128), "3"));
        Assert.NotNull(ServicioParametros.Validar(P(TipoParametro.Entero, 8, 128), "500"));
        Assert.Null(ServicioParametros.Validar(P(TipoParametro.Entero, 8, 128), "16"));
        Assert.NotNull(ServicioParametros.Validar(P(TipoParametro.Lista, opciones: "a|b"), "c"));
        Assert.Null(ServicioParametros.Validar(P(TipoParametro.Lista, opciones: "a|b"), "b"));
    }

    [Fact]
    public void Los_valores_por_defecto_de_la_semilla_son_validos()
    {
        foreach (var p in Semilla.ParametrosBase())
            Assert.True(ServicioParametros.Validar(p, p.Valor) is null, $"{p.Clave}: «{p.Valor}» no pasa su propia validación");
    }

    [Fact]
    public void La_contrasena_temporal_es_fuerte_y_aleatoria()
    {
        var a = ServicioContrasenas.Temporal();
        var b = ServicioContrasenas.Temporal();
        Assert.NotEqual(a, b);
        Assert.Equal(16, a.Length);
        Assert.Contains(a, char.IsUpper);
        Assert.Contains(a, char.IsLower);
        Assert.Contains(a, char.IsDigit);
        Assert.Contains(a, c => !char.IsLetterOrDigit(c));
    }
}
