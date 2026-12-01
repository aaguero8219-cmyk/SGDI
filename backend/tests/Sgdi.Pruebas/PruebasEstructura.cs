using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Pruebas;

public sealed class PruebasEstructura
{
    private sealed class Parametros(string modelo) : IServicioParametros
    {
        public Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, Parametro>>(new Dictionary<string, Parametro>());
        public Task<string?> TextoAsync(string clave, CancellationToken ct = default) => Task.FromResult<string?>(clave == ClavesParametro.ModeloProductor ? modelo : null);
        public void Invalidar() { }
        public Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default) => Task.FromResult(clave == ClavesParametro.ValidarSerieProductor || porDefecto);
    }

    private sealed record Escenario(SgdiDbContext Db, Guid Unidad, Guid Hija, Guid Fondo, Guid Area, Guid Cerrada, Guid Proceso);

    private static async Task<Escenario> CrearAsync()
    {
        var db = new SgdiDbContext(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var unidad = new Unidad { Codigo = "FIN", Nombre = "Finanzas" };
        var hija = new Unidad { Codigo = "TES", Nombre = "Tesorería", UnidadPadreId = unidad.Id };
        var nFondo = new NivelEstructura { Dimension = DimensionProductor.Organica, Orden = 1, Nombre = "Fondo" };
        var nSeccion = new NivelEstructura { Dimension = DimensionProductor.Organica, Orden = 2, Nombre = "Sección", AdmiteDocumentos = true };
        var nProceso = new NivelEstructura { Dimension = DimensionProductor.Procesos, Orden = 1, Nombre = "Proceso", AdmiteDocumentos = true };
        var fondo = new NodoProductor { Dimension = DimensionProductor.Organica, NivelId = nFondo.Id, Codigo = "F", Nombre = "Fondo" };
        var area = new NodoProductor { Dimension = DimensionProductor.Organica, NivelId = nSeccion.Id, Codigo = "FIN", Nombre = "Finanzas", PadreId = fondo.Id, UnidadId = unidad.Id };
        var cerrada = new NodoProductor { Dimension = DimensionProductor.Organica, NivelId = nSeccion.Id, Codigo = "OLD", Nombre = "Antigua", PadreId = fondo.Id,
            VigenteHasta = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1) };
        var proceso = new NodoProductor { Dimension = DimensionProductor.Procesos, NivelId = nProceso.Id, Codigo = "P1", Nombre = "Contratación" };
        db.AddRange(unidad, hija, nFondo, nSeccion, nProceso, fondo, area, cerrada, proceso);
        await db.SaveChangesAsync();
        return new Escenario(db, unidad.Id, hija.Id, fondo.Id, area.Id, cerrada.Id, proceso.Id);
    }

    [Fact]
    public async Task Sugiere_el_area_de_la_unidad_o_de_la_superior()
    {
        var e = await CrearAsync();
        var s = new ServicioProductor(e.Db, new Parametros(ModelosProductor.Organico));
        Assert.Equal(e.Area, (await s.ResolverAsync(null, null, null, e.Unidad, null, default)).AreaId);
        Assert.Equal(e.Area, (await s.ResolverAsync(null, null, null, e.Hija, null, default)).AreaId);
        var sin = await s.ResolverAsync(null, null, null, null, null, default);
        Assert.False(sin.Ok);
        Assert.Equal("areaProductoraId", sin.Campo);
    }

    [Fact]
    public async Task Rechaza_niveles_que_no_admiten_documentos_nodos_cerrados_y_de_otra_estructura()
    {
        var e = await CrearAsync();
        var s = new ServicioProductor(e.Db, new Parametros(ModelosProductor.Cualquiera));
        Assert.Contains("nivel", (await s.ResolverAsync(e.Fondo, null, null, null, null, default)).Error);
        Assert.Contains("vigente", (await s.ResolverAsync(e.Cerrada, null, null, null, null, default)).Error);
        Assert.False((await s.ResolverAsync(e.Proceso, null, null, null, null, default)).Ok);
        // Lo ya asignado se conserva aunque el nodo haya cerrado.
        Assert.True((await s.ResolverAsync(e.Cerrada, null, null, null, null, default, [e.Cerrada])).Ok);
    }

    [Fact]
    public async Task Cada_modelo_exige_lo_suyo()
    {
        var e = await CrearAsync();
        Assert.Equal("procesoProductorId", (await new ServicioProductor(e.Db, new Parametros(ModelosProductor.Procesos)).ResolverAsync(e.Area, null, null, null, null, default)).Campo);
        Assert.Equal("procesoProductorId", (await new ServicioProductor(e.Db, new Parametros(ModelosProductor.Ambos)).ResolverAsync(null, null, null, e.Unidad, null, default)).Campo);
        Assert.True((await new ServicioProductor(e.Db, new Parametros(ModelosProductor.Ambos)).ResolverAsync(null, e.Proceso, null, e.Unidad, null, default)).Ok);
        Assert.True((await new ServicioProductor(e.Db, new Parametros(ModelosProductor.Cualquiera)).ResolverAsync(null, e.Proceso, null, null, null, default)).Ok);
        // Un modelo desconocido se trata como orgánico.
        Assert.Equal(ModelosProductor.Organico, await new ServicioProductor(e.Db, new Parametros("x")).ModeloAsync(default));
    }

    [Fact]
    public async Task El_documento_hereda_el_productor_del_expediente()
    {
        var e = await CrearAsync();
        var exp = new Expediente { Codigo = "EXP-1", Titulo = "Prueba", NivelAcceso = "INT", AreaProductoraId = e.Area, ProcesoProductorId = e.Proceso };
        e.Db.Expedientes.Add(exp);
        await e.Db.SaveChangesAsync();
        var r = await new ServicioProductor(e.Db, new Parametros(ModelosProductor.Ambos)).ResolverAsync(e.Cerrada, null, exp.Id, null, null, default);
        Assert.True(r.Ok);
        Assert.Equal((e.Area, e.Proceso), (r.AreaId!.Value, r.ProcesoId!.Value));
    }

    [Fact]
    public async Task Valida_la_serie_contra_las_del_productor_y_arma_rutas()
    {
        var e = await CrearAsync();
        var serie = new NodoClasificacion { Codigo = "S-1", Nombre = "Contratos", Tipo = TipoNodoClasificacion.Serie };
        e.Db.Add(serie);
        e.Db.Add(new SerieProductor { NodoId = e.Area, SerieId = serie.Id });
        await e.Db.SaveChangesAsync();
        var s = new ServicioProductor(e.Db, new Parametros(ModelosProductor.Organico));
        Assert.True((await s.ResolverAsync(e.Area, null, null, null, "S-1", default)).Ok);
        Assert.Equal("serie", (await s.ResolverAsync(e.Area, null, null, null, "S-9", default)).Campo);
        Assert.Equal("Fondo › Finanzas", (await s.ResumenesAsync(default))[e.Area].Ruta);
        var abajo = await s.ConDescendientesAsync(e.Fondo, default);
        Assert.Equal(3, abajo.Count);
        Assert.Contains(e.Cerrada, abajo);
    }
}
