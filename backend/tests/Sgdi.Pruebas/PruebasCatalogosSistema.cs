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

    [Fact]
    public void LasMunicipalidadesSonLas84DeCostaRicaMasLosConcejosYSeMantienenLibremente()
    {
        var d = CatalogosSistema.De("municipalidad")!;
        Assert.False(d.Sistema);
        Assert.Equal(84, d.Valores.Count(v => v.Nombre.StartsWith("Municipalidad de ")));
        Assert.Equal(6, d.Valores.Count(v => v.Nombre.StartsWith("Concejo Municipal de Distrito de ")));
        Assert.All(d.Valores, v => Assert.False(string.IsNullOrWhiteSpace(v.Descripcion)));
        // Siete provincias; San José con 20 cantones y Limón con 6.
        Assert.Equal(7, d.Valores.Select(v => v.Descripcion).Distinct().Count());
        Assert.Equal(20, d.Valores.Count(v => v.Codigo.StartsWith('1') && v.Codigo.Length == 3));
        Assert.Contains(d.Valores, v => v.Codigo == "706" && v.Nombre == "Municipalidad de Guácimo");
        Assert.Contains(d.Valores, v => v.Codigo == "216" && v.Nombre == "Municipalidad de Río Cuarto");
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
