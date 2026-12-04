using Sgdi.Api.Funciones;
using Sgdi.Dominio.Parametrizacion;

namespace Sgdi.Pruebas;

public sealed class PruebasEntesExternos
{
    [Fact]
    public void El_ente_externo_se_escribe_contacto_cargo_e_institucion()
    {
        var e = new EnteExterno { Nombre = "Ministerio de Hacienda", Contacto = "Ana Mora", Cargo = "Directora" };
        Assert.Equal("Ana Mora, Directora, Ministerio de Hacienda", e.Texto());
    }

    [Fact]
    public void Sin_contacto_queda_solo_la_institucion()
    {
        Assert.Equal("Proveedora del Sur S.A.", new EnteExterno { Nombre = " Proveedora del Sur S.A. ", Cargo = "  " }.Texto());
    }

    [Fact]
    public void La_persona_interna_se_escribe_nombre_cargo_y_unidad()
    {
        Assert.Equal("Luis Rojas, Jefe, Finanzas", EntesExternosApi.TextoInterno("Luis Rojas", "Jefe", "Finanzas"));
        Assert.Equal("Luis Rojas, Finanzas", EntesExternosApi.TextoInterno("Luis Rojas", null, "Finanzas"));
    }
}
