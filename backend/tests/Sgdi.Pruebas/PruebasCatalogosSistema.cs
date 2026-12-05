using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Parametrizacion;

namespace Sgdi.Pruebas;

public sealed class PruebasCatalogosSistema
{
    [Fact]
    public void LosCatalogosNoSeRepitenYSusCodigosSonUnicos()
    {
        Assert.Equal(CatalogosSistema.Todos.Length, CatalogosSistema.Todos.Select(d => d.Catalogo).Distinct().Count());
        foreach (var d in CatalogosSistema.Todos)
            Assert.Equal(d.Valores.Length, d.Valores.Select(v => v.Codigo).Distinct().Count());
    }

    [Theory]
    [InlineData("tipo_prestamo", true)]
    [InlineData("nivel_acceso", true)]
    [InlineData("canal_solicitud", false)]
    [InlineData("tipo_documental", false)]
    [InlineData("motivo_inventado", false)]
    public void EsSistema(string catalogo, bool esperado) => Assert.Equal(esperado, CatalogosSistema.EsSistema(catalogo));

    [Fact]
    public void LosCatalogosDelSistemaCubrenTodosLosValoresDeSusEnumeraciones()
    {
        static void Cubre<T>(string catalogo) where T : struct, Enum
            => Assert.Equal(Enum.GetNames<T>().Order(), CatalogosSistema.De(catalogo)!.Valores.Select(v => v.Codigo).Order());
        Cubre<TipoPrestamo>("tipo_prestamo");
        Cubre<TipoSolicitud>("tipo_solicitud");
        Cubre<ResultadoSolicitud>("resultado_solicitud");
        Cubre<TipoSesion>("tipo_sesion_comite");
        Cubre<TipoUbicacion>("tipo_ubicacion");
        Cubre<DisposicionFinal>("disposicion_final");
        Cubre<TipoDistribucion>("tipo_distribucion");
    }

    [Fact]
    public void ElTituloDeUnCatalogoDesconocidoEsSuNombreLegible()
        => Assert.Equal("motivo prestamo", CatalogosSistema.Titulo("motivo_prestamo"));
}
