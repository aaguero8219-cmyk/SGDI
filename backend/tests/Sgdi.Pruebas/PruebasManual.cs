using Sgdi.Api.Manual;

namespace Sgdi.Pruebas;

public sealed class PruebasManual
{
    private static readonly HashSet<string> Todos = ManualApi.Contenido.Capitulos.Select(c => c.Permiso)
        .Concat(ManualApi.Contenido.Recorridos.Select(r => r.Permiso))
        .Where(p => p is not null).SelectMany(p => p!.Split('|')).ToHashSet();

    [Fact]
    public void ElManualCargaYSusLeccionesApuntanASeccionesExistentes()
    {
        var m = ManualApi.Contenido;
        Assert.NotEmpty(m.Capitulos);
        Assert.NotEmpty(m.Recorridos);
        var claves = m.Capitulos.SelectMany(c => c.Secciones).Select(s => s.Clave).ToList();
        Assert.Equal(claves.Count, claves.Distinct().Count());
        foreach (var l in m.Recorridos.SelectMany(r => r.Lecciones))
        {
            Assert.False(string.IsNullOrWhiteSpace(l.Guion));
            Assert.All(l.Secciones, s => Assert.Contains(s, claves));
        }
    }

    [Theory]
    [InlineData(null, "", true)]
    [InlineData("usuarios.ver", "", false)]
    [InlineData("usuarios.ver|parametros.ver", "parametros.ver", true)]
    [InlineData("documentos.crear", "documentos.ver", false)]
    public void Permitido(string? permiso, string tiene, bool esperado)
        => Assert.Equal(esperado, ManualApi.Permitido(permiso, tiene.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet()));

    [Fact]
    public void SinPermisosSoloSeVenLosCapitulosAbiertos()
    {
        var sinNada = ManualApi.Capitulos(new HashSet<string>()).ToList();
        Assert.NotEmpty(sinNada);
        Assert.All(sinNada, c => Assert.True(string.IsNullOrWhiteSpace(c.Permiso)));
        Assert.Equal(ManualApi.Contenido.Capitulos.Length, ManualApi.Capitulos(Todos).Count());
    }

    [Fact]
    public void PalabrasIgnoraTildesYPalabrasVacias()
        => Assert.Equal(["registrar", "documento", "oficio"], ManualApi.Palabras("¿Cómo puedo registrar un documento? (oficio)"));

    [Theory]
    [InlineData("¿Cómo registro un documento nuevo?", "registrar")]
    [InlineData("quiero firmar con firma digital", "firma-digital")]
    [InlineData("préstamos de expedientes", "prestamos")]
    [InlineData("¿cómo creo usuarios?", "usuarios")]
    public void BuscarEncuentraLaSeccionEsperada(string pregunta, string clave)
    {
        var r = ManualApi.Buscar(pregunta, ManualApi.Capitulos(Todos));
        Assert.Contains(r.Take(2), x => x.Seccion.Clave == clave);
    }

    [Fact]
    public void SinIaRespondeConPasosOAvisaQueNoEncontro()
    {
        Assert.Contains("No encontré", ManualApi.SinIa([]));
        var texto = ManualApi.SinIa(ManualApi.Buscar("firmar documento", ManualApi.Capitulos(Todos)));
        Assert.Contains("1. ", texto);
        Assert.StartsWith("**", texto);
    }
}
