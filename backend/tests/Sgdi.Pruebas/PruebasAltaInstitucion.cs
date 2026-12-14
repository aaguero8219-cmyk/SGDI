using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Funciones.AltaInstitucion;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Produccion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Pruebas;

public sealed class PruebasAltaInstitucion
{
    private sealed class SinParametros : IServicioParametros
    {
        public Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, Parametro>>(new Dictionary<string, Parametro>());
        public Task<string?> TextoAsync(string clave, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public void Invalidar() { }
    }

    private sealed class Bitacora : IRegistroBitacora
    {
        public List<NuevoEvento> Eventos { get; } = [];
        public Task RegistrarAsync(NuevoEvento evento, CancellationToken ct = default) { Eventos.Add(evento); return Task.CompletedTask; }
    }

    private static async Task<SgdiDbContext> CrearAsync()
    {
        var db = new SgdiDbContext(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Roles.AddRange(new Rol { Codigo = RolesSistema.Colaborador, Nombre = "Colaborador" }, new Rol { Codigo = RolesSistema.Archivista, Nombre = "Archivista" });
        var nFondo = new NivelEstructura { Dimension = DimensionProductor.Organica, Orden = 1, Nombre = "Fondo" };
        var nSeccion = new NivelEstructura { Dimension = DimensionProductor.Organica, Orden = 3, Nombre = "Sección", AdmiteDocumentos = true };
        var nSub = new NivelEstructura { Dimension = DimensionProductor.Organica, Orden = 4, Nombre = "Subsección", AdmiteDocumentos = true };
        db.AddRange(nFondo, nSeccion, nSub, new NodoProductor { Dimension = DimensionProductor.Organica, NivelId = nFondo.Id, Codigo = "FONDO", Nombre = "Fondo" });
        // Configuración de ejemplo de una instalación nueva.
        db.Unidades.Add(new Unidad { Codigo = "GG", Nombre = "Gerencia General" });
        db.Clasificacion.Add(new NodoClasificacion { Codigo = "CORR", Nombre = "Correspondencia vieja", Tipo = TipoNodoClasificacion.Serie });
        db.Parametros.AddRange(
            new Parametro { Clave = ClavesParametro.NombreEmpresa, Grupo = "General", Nombre = "Empresa", Valor = "Empresa" },
            new Parametro { Clave = ClavesParametro.ColorPrimario, Grupo = "Marca", Nombre = "Color", Valor = "#000000" },
            new Parametro { Clave = ClavesParametro.ColorSecundario, Grupo = "Marca", Nombre = "Color", Valor = "#000000" },
            new Parametro { Clave = ClavesParametro.AltaCompletada, Grupo = "General", Nombre = "Alta" });
        await db.SaveChangesAsync();
        return db;
    }

    private static HttpContext Admin()
        => new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())], "pruebas")) };

    private static SolicitudAlta Solicitud(Sector s, bool reemplazar = true, IReadOnlyList<UsuarioAlta>? usuarios = null)
        => new(new DatosInstitucion("Municipalidad de Prueba", "MP", "#123456", "#abcdef"), s.Codigo, s.Unidades, s.Cuadro, s.Tipos,
            s.Plantillas.Select(p => p.Codigo).ToList(), usuarios, reemplazar);

    private static Task<IResult> Aplicar(SgdiDbContext db, SolicitudAlta s, Bitacora? b = null)
        => AltaInstitucionApi.Aplicar(s, Admin(), db, new SinParametros(), new ServicioContrasenas(new SinParametros()), b ?? new Bitacora(), TimeProvider.System, default);

    [Fact]
    public void Las_plantillas_de_sector_son_coherentes()
    {
        foreach (var s in PlantillasSector.Todos)
        {
            var unidades = s.Unidades.Select(u => u.Codigo).ToHashSet();
            Assert.Equal(unidades.Count, s.Unidades.Count);
            Assert.All(s.Unidades, u => Assert.True(u.Padre is null || unidades.Contains(u.Padre), $"{s.Codigo}: {u.Codigo}"));
            var codigos = s.Cuadro.Select(n => n.Codigo).ToHashSet();
            Assert.Equal(codigos.Count, s.Cuadro.Count);
            Assert.All(s.Cuadro, n => Assert.True(n.Padre is null || codigos.Contains(n.Padre), $"{s.Codigo}: {n.Codigo}"));
            Assert.All(s.Cuadro, n => Assert.True(n.Unidad is null || unidades.Contains(n.Unidad), $"{s.Codigo}: {n.Codigo} → {n.Unidad}"));
            Assert.All(s.Plantillas, p => Assert.Contains(p.TipoDocumental, s.Tipos.Select(t => t.Codigo).Append("INF").Append("RES")));
        }
    }

    [Fact]
    public async Task Aplica_la_plantilla_del_sector_y_reemplaza_el_ejemplo()
    {
        var db = await CrearAsync();
        var b = new Bitacora();
        var sector = PlantillasSector.Buscar("municipalidad")!;
        var r = await Aplicar(db, Solicitud(sector, usuarios: [new UsuarioAlta("Ana Mora", "Ana.Mora@Muni.test", null, "Jefa de Archivo", "ARC", [RolesSistema.Archivista, RolesSistema.Colaborador])]), b);

        var ok = Assert.IsType<Ok<ResultadoAlta>>(r).Value!;
        Assert.Equal(sector.Unidades.Count, ok.Unidades);
        Assert.Single(ok.Usuarios);
        Assert.Equal("ana.mora", ok.Usuarios[0].NombreUsuario);
        Assert.False(string.IsNullOrWhiteSpace(ok.Usuarios[0].ContrasenaTemporal));

        // Identidad
        Assert.Equal("Municipalidad de Prueba", (await db.Parametros.FirstAsync(p => p.Clave == ClavesParametro.NombreEmpresa)).Valor);
        Assert.Equal("#123456", (await db.Parametros.FirstAsync(p => p.Clave == ClavesParametro.ColorPrimario)).Valor);
        Assert.NotNull((await db.Parametros.FirstAsync(p => p.Clave == ClavesParametro.AltaCompletada)).Valor);
        // Estructura: la unidad de ejemplo se desactiva; la jerarquía y los nodos productores quedan creados.
        Assert.False((await db.Unidades.FirstAsync(u => u.Codigo == "GG")).Activa);
        var tri = await db.Unidades.FirstAsync(u => u.Codigo == "TRI");
        Assert.Equal(tri.Id, (await db.Unidades.FirstAsync(u => u.Codigo == "PAT")).UnidadPadreId);
        var nodoPat = await db.NodosProductores.FirstAsync(n => n.Codigo == "PAT");
        Assert.Equal((await db.NodosProductores.FirstAsync(n => n.Codigo == "TRI")).Id, nodoPat.PadreId);
        Assert.Contains("Municipalidad de Prueba", (await db.NodosProductores.FirstAsync(n => n.Codigo == "FONDO")).Nombre);
        // Cuadro: la serie de ejemplo se desactiva; las nuevas quedan con su jerarquía, unidad heredada y productor.
        Assert.False((await db.Clasificacion.FirstAsync(n => n.Codigo == "CORR")).Activo);
        var licencias = await db.Clasificacion.FirstAsync(n => n.Codigo == "TRI.01");
        Assert.Equal((await db.Clasificacion.FirstAsync(n => n.Codigo == "TRI")).Id, licencias.PadreId);
        Assert.Equal((await db.Unidades.FirstAsync(u => u.Codigo == "PAT")).Id, licencias.UnidadId);
        Assert.True(await db.SeriesProductores.AnyAsync(x => x.NodoId == nodoPat.Id && x.SerieId == licencias.Id));
        var actas = await db.Clasificacion.FirstAsync(n => n.Codigo == "CON.01");
        Assert.Equal((await db.Unidades.FirstAsync(u => u.Codigo == "CM")).Id, actas.UnidadId);
        // Tipos, plantillas y cuentas
        Assert.True(await db.Catalogos.AnyAsync(c => c.Catalogo == "tipo_documental" && c.Codigo == "USO"));
        Assert.True(await db.Plantillas.AnyAsync(p => p.Codigo == "USO_SUELO"));
        var ana = await db.Usuarios.Include(u => u.Roles).FirstAsync(u => u.Correo == "ana.mora@muni.test");
        Assert.Equal((await db.Unidades.FirstAsync(u => u.Codigo == "ARC")).Id, ana.UnidadId);
        Assert.Equal(2, ana.Roles.Count);
        Assert.True(ana.DebeCambiarContrasena);
        Assert.Contains(b.Eventos, e => e.Accion == "institucion.alta");
    }

    [Fact]
    public async Task Aplicar_dos_veces_actualiza_sin_duplicar()
    {
        var db = await CrearAsync();
        var sector = PlantillasSector.Buscar("salud")!;
        Assert.IsType<Ok<ResultadoAlta>>(await Aplicar(db, Solicitud(sector)));
        var cambiada = Solicitud(sector) with { Unidades = [.. sector.Unidades.Select(u => u.Codigo == "FAR" ? u with { Nombre = "Farmacia Central" } : u)] };
        Assert.IsType<Ok<ResultadoAlta>>(await Aplicar(db, cambiada));
        Assert.Equal(1, await db.Unidades.CountAsync(u => u.Codigo == "FAR"));
        Assert.Equal("Farmacia Central", (await db.Unidades.FirstAsync(u => u.Codigo == "FAR")).Nombre);
        Assert.Equal(1, await db.NodosProductores.CountAsync(n => n.Codigo == "FAR"));
        Assert.Equal(sector.Cuadro.Count, await db.Clasificacion.CountAsync(n => n.Activo));
        Assert.Equal(sector.Plantillas.Count, await db.Plantillas.CountAsync());
    }

    [Fact]
    public async Task Valida_antes_de_tocar_nada()
    {
        var db = await CrearAsync();
        var sector = PlantillasSector.Buscar("general")!;
        var ciclo = Solicitud(sector) with { Unidades = [new UnidadSector("A", "Uno", "B"), new UnidadSector("B", "Dos", "A")] };
        Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Aplicar(db, ciclo));
        var huerfana = Solicitud(sector) with { Cuadro = [.. sector.Cuadro, new SerieSector("X.01", "Suelta", "Serie", "NOEXISTE", null, 1, 1, "Eliminacion", "INT")] };
        Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Aplicar(db, huerfana));
        var rolMalo = Solicitud(sector, usuarios: [new UsuarioAlta("X", "x@y.test", null, null, null, ["no_existe"])]);
        Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Aplicar(db, rolMalo));
        Assert.Equal("Empresa", (await db.Parametros.FirstAsync(p => p.Clave == ClavesParametro.NombreEmpresa)).Valor);
        Assert.False(await db.Unidades.AnyAsync(u => u.Codigo == "DG"));
    }
}
