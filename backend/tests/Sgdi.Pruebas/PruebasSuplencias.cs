using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Pruebas;

/// <summary>
/// Suplencias: durante la ausencia del titular, el suplente ve y atiende su bandeja personal y, con jefatura, la correspondencia de la
/// unidad del titular; nunca la de su propia unidad si no la tiene. Los avisos de la bandeja le llegan también al suplente.
/// </summary>
public class PruebasSuplencias
{
    private static readonly Guid UnidadTitular = Guid.NewGuid();
    private static readonly Guid UnidadSuplente = Guid.NewGuid();
    private static readonly Guid Otra = Guid.NewGuid();
    private static readonly Guid Titular = Guid.NewGuid();
    private static readonly Guid Suplente = Guid.NewGuid();

    private sealed class SinCorreo : IServicioParametros
    {
        public Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, Parametro>>(new Dictionary<string, Parametro>());
        public Task<string?> TextoAsync(string clave, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public void Invalidar() { }
    }

    private sealed class CorreoListo : IProveedorCorreo
    {
        public bool Configurado => true;
        public Task<string?> EnviarAsync(MensajeCorreo m, string nombreRemitente, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    private static Documento Doc(string codigo, string nivel, Guid unidad, Guid? aPersona = null, Guid? aUnidad = null)
    {
        var d = new Documento { Codigo = codigo, Titulo = "x", TipoDocumental = "OFI", UnidadId = unidad, NivelAcceso = nivel };
        if (aPersona is not null || aUnidad is not null) d.Distribuciones.Add(new Distribucion { UnidadDestinoId = aUnidad ?? unidad, UsuarioDestinoId = aPersona });
        return d;
    }

    private static string[] Ver(IQueryable<Documento> docs, Solicitante s) => ControlAccesoDocumentos.Filtrar(docs, s).Select(d => d.Codigo).OrderBy(c => c).ToArray();

    [Fact]
    public void El_suplente_ve_lo_confidencial_distribuido_al_titular_pero_no_lo_restringido_sin_su_propio_permiso()
    {
        var docs = new[]
        {
            Doc("CONF", NivelesAcceso.Confidencial, Otra, aPersona: Titular),
            Doc("REST", NivelesAcceso.Restringido, Otra, aPersona: Titular),
            Doc("AJENO", NivelesAcceso.Confidencial, Otra, aPersona: Guid.NewGuid()),
        }.AsQueryable();
        var sinSuplencia = new Solicitante(Suplente, UnidadSuplente, new HashSet<string> { Permisos.DocumentosVer });
        Assert.Empty(Ver(docs, sinSuplencia));
        Assert.Equal(["CONF"], Ver(docs, sinSuplencia with { Suplidos = [Titular] }));
        var conRestringidos = new Solicitante(Suplente, UnidadSuplente, new HashSet<string> { Permisos.DocumentosVer, Permisos.DocumentosRestringidos }) { Suplidos = [Titular] };
        Assert.Equal(["CONF", "REST"], Ver(docs, conRestringidos));
    }

    [Fact]
    public void La_jefatura_suplida_abre_la_unidad_del_titular_y_no_la_propia()
    {
        var docs = new[]
        {
            Doc("DEL-TITULAR", NivelesAcceso.Confidencial, UnidadTitular),
            Doc("LLEGA-AL-TITULAR", NivelesAcceso.Confidencial, Otra, aUnidad: UnidadTitular),
            // Llega a otra persona de la unidad del suplente: solo la jefatura de esa unidad lo vería, y el suplente no la tiene.
            Doc("A-MI-UNIDAD", NivelesAcceso.Confidencial, Otra, aPersona: Guid.NewGuid(), aUnidad: UnidadSuplente),
        }.AsQueryable();
        var s = new Solicitante(Suplente, UnidadSuplente, new HashSet<string> { Permisos.DocumentosVer }) { UnidadesSuplidas = [UnidadTitular] };
        Assert.Equal(["DEL-TITULAR", "LLEGA-AL-TITULAR"], Ver(docs, s));
    }

    private static (ServiceProvider Sp, SgdiDbContext Db) Servicios()
    {
        var nombre = Guid.NewGuid().ToString();
        var sp = new ServiceCollection().AddDbContext<SgdiDbContext>(o => o.UseInMemoryDatabase(nombre)).AddMemoryCache()
            .AddSingleton(TimeProvider.System).AddSingleton<ServicioPermisos>().BuildServiceProvider();
        return (sp, sp.CreateScope().ServiceProvider.GetRequiredService<SgdiDbContext>());
    }

    private static async Task PersonasAsync(SgdiDbContext db, bool titularConJefatura)
    {
        db.Unidades.AddRange(new Unidad { Id = UnidadTitular, Codigo = "T", Nombre = "Finanzas" }, new Unidad { Id = UnidadSuplente, Codigo = "S", Nombre = "Tesorería" });
        db.Usuarios.AddRange(
            new Usuario { Id = Titular, NombreUsuario = "t", NombreCompleto = "Titular", Correo = "t@e", UnidadId = UnidadTitular },
            new Usuario { Id = Suplente, NombreUsuario = "s", NombreCompleto = "Suplente", Correo = "s@e", UnidadId = UnidadSuplente });
        if (titularConJefatura)
        {
            var rol = new Rol { Codigo = "jefatura", Nombre = "Jefatura" };
            rol.Permisos.Add(new RolPermiso { PermisoCodigo = Permisos.DocumentosUnidad });
            db.Roles.Add(rol);
            db.UsuariosRoles.Add(new UsuarioRol { UsuarioId = Titular, RolId = rol.Id });
        }
        await db.SaveChangesAsync();
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task La_jefatura_solo_se_delega_si_el_titular_la_tiene(bool titularConJefatura, bool esperaJefatura)
    {
        var (sp, db) = Servicios();
        await using var _ = sp;
        await PersonasAsync(db, titularConJefatura);
        var hoy = Suplencias.Dia(DateTimeOffset.UtcNow);
        db.Delegaciones.Add(new Delegacion { TitularId = Titular, SuplenteId = Suplente, Desde = hoy, Hasta = hoy.AddDays(3), Jefatura = true, Motivo = "Vacaciones" });
        await db.SaveChangesAsync();
        var r = Assert.Single(await Suplencias.ComoSuplenteAsync(db, sp.GetRequiredService<ServicioPermisos>(), Suplente, DateTimeOffset.UtcNow, CancellationToken.None));
        Assert.Equal(Titular, r.TitularId);
        Assert.Equal(esperaJefatura ? UnidadTitular : null, r.UnidadJefatura);
    }

    [Theory]
    [InlineData(-5, -1, false, false)] // ya terminó
    [InlineData(1, 5, false, false)]   // aún no empieza
    [InlineData(0, 0, true, false)]    // terminada antes de tiempo
    [InlineData(-1, 1, false, true)]   // vigente
    public async Task Solo_cuenta_la_suplencia_vigente_hoy(int desde, int hasta, bool revocada, bool vigente)
    {
        var (sp, db) = Servicios();
        await using var _ = sp;
        await PersonasAsync(db, false);
        var hoy = Suplencias.Dia(DateTimeOffset.UtcNow);
        db.Delegaciones.Add(new Delegacion
        {
            TitularId = Titular, SuplenteId = Suplente, Desde = hoy.AddDays(desde), Hasta = hoy.AddDays(hasta), Motivo = "x",
            RevocadaEn = revocada ? DateTimeOffset.UtcNow : null,
        });
        await db.SaveChangesAsync();
        var r = await Suplencias.ComoSuplenteAsync(db, sp.GetRequiredService<ServicioPermisos>(), Suplente, DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.Equal(vigente, r.Count == 1);
    }

    [Fact]
    public async Task La_bandeja_del_suplente_incluye_lo_personal_del_titular_marcado_en_suplencia()
    {
        var (sp, db) = Servicios();
        await using var _ = sp;
        await PersonasAsync(db, false);
        var doc = Doc("DOC-1", NivelesAcceso.Interno, Otra);
        db.Documentos.Add(doc);
        db.Distribuciones.AddRange(
            new Distribucion { DocumentoId = doc.Id, UnidadDestinoId = UnidadTitular, UsuarioDestinoId = Titular, EnviadoPor = Titular },
            new Distribucion { DocumentoId = doc.Id, UnidadDestinoId = UnidadTitular, EnviadoPor = Titular },             // a la unidad del titular: sin jefatura no
            new Distribucion { DocumentoId = doc.Id, UnidadDestinoId = UnidadSuplente, UsuarioDestinoId = Suplente, EnviadoPor = Titular });
        await db.SaveChangesAsync();
        var hoy = Suplencias.Dia(DateTimeOffset.UtcNow);
        var s = new Solicitante(Suplente, UnidadSuplente, new HashSet<string> { Permisos.DocumentosVer })
        {
            Suplidos = [Titular], Suplencias = [new SuplenciaActiva(Guid.NewGuid(), Titular, "Titular", null, null, hoy)],
        };
        var lista = await RecepcionDistribucion.Proyectar(db, RecepcionDistribucion.Mias(db, s), hoy).ToListAsync();
        Assert.Equal(2, lista.Count);
        var marcadas = RecepcionDistribucion.Marcar(lista, s);
        Assert.Equal("Titular", marcadas.Single(x => x.UsuarioDestinoId == Titular).Suplencia);
        Assert.Null(marcadas.Single(x => x.UsuarioDestinoId == Suplente).Suplencia);
    }

    [Fact]
    public async Task Los_avisos_de_la_bandeja_del_titular_le_llegan_al_suplente()
    {
        var (sp, db) = Servicios();
        await using var _ = sp;
        await PersonasAsync(db, false);
        var hoy = Suplencias.Dia(DateTimeOffset.UtcNow);
        db.Delegaciones.Add(new Delegacion { TitularId = Titular, SuplenteId = Suplente, Desde = hoy, Hasta = hoy, Motivo = "x" });
        await db.SaveChangesAsync();
        var avisos = new ServicioNotificaciones(db, new SinCorreo(), new CorreoListo());
        await avisos.AUsuariosAsync([Titular], new Aviso("distribucion.recibida", "Le distribuyeron DOC-1", null, null), null, CancellationToken.None);
        await avisos.AUsuariosAsync([Titular], new Aviso("seguridad.ingreso", "Nuevo ingreso", null, null), null, CancellationToken.None);
        var n = await db.Notificaciones.AsNoTracking().ToListAsync();
        Assert.Equal(3, n.Count);
        var copia = Assert.Single(n, x => x.UsuarioId == Suplente);
        Assert.Equal("Suplencia de Titular: Le distribuyeron DOC-1", copia.Titulo);
    }

    [Fact]
    public void Los_avisos_de_suplencia_tienen_plantilla_y_van_en_la_categoria_de_bandeja()
    {
        var a = AvisosSuplencia.Asignada("Mariela", new DateOnly(2026, 12, 15), new DateOnly(2026, 12, 31), "Finanzas", "Vacaciones", "Mariela");
        Assert.True(a.ForzarCorreo);
        Assert.Contains("con la jefatura de Finanzas", a.Mensaje);
        Assert.Equal("bandeja", CatalogoAvisos.De(a.Tipo).Codigo);
        foreach (var tipo in new[] { "delegacion.asignada", "delegacion.registrada", "delegacion.revocada" })
            Assert.Contains(CatalogoPlantillas.Todas, p => p.Tipo == tipo);
    }
}
