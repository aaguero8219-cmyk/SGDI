using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Pruebas;

/// <summary>
/// Correspondencia en la unidad: la jefatura y el personal administrativo ven lo que llega a su unidad, dan acuse y asignan
/// a un funcionario con indicación y plazo; la asignación llega por correo y genera recordatorios hasta que se atiende.
/// </summary>
public class PruebasAsignacionesUnidad
{
    private static readonly Guid MiUnidad = Guid.NewGuid();
    private static readonly Guid Otra = Guid.NewGuid();
    private static readonly DateOnly Hoy = new(2026, 12, 14);

    private static SgdiDbContext Db() => new(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private sealed class ParametrosCorreo : IServicioParametros
    {
        public Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, Parametro>>(new Dictionary<string, Parametro>());
        public Task<string?> TextoAsync(string clave, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default) => Task.FromResult(clave == ClavesParametro.CorreoHabilitado || porDefecto);
        public void Invalidar() { }
    }

    private sealed class CorreoListo : IProveedorCorreo
    {
        public bool Configurado => true;
        public Task<string?> EnviarAsync(MensajeCorreo m, string nombreRemitente, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    [Fact]
    public void Con_el_permiso_de_unidad_ve_lo_que_llega_a_su_unidad_aunque_vaya_a_otra_persona()
    {
        var dirigido = new Documento { Codigo = "DIR", Titulo = "x", TipoDocumental = "OFI", UnidadId = Otra, NivelAcceso = NivelesAcceso.Restringido, UnidadesDestino = [MiUnidad] };
        var aOtraPersona = new Documento { Codigo = "PER", Titulo = "x", TipoDocumental = "OFI", UnidadId = Otra, NivelAcceso = NivelesAcceso.Confidencial };
        aOtraPersona.Distribuciones.Add(new Distribucion { UnidadDestinoId = MiUnidad, UsuarioDestinoId = Guid.NewGuid() });
        var devuelto = new Documento { Codigo = "DEV", Titulo = "x", TipoDocumental = "OFI", UnidadId = Otra, NivelAcceso = NivelesAcceso.Confidencial };
        devuelto.Distribuciones.Add(new Distribucion { UnidadDestinoId = MiUnidad, Estado = EstadoDistribucion.Devuelta });
        var ajeno = new Documento { Codigo = "AJE", Titulo = "x", TipoDocumental = "OFI", UnidadId = Otra, NivelAcceso = NivelesAcceso.Confidencial, UnidadesDestino = [Otra] };
        var docs = new[] { dirigido, aOtraPersona, devuelto, ajeno }.AsQueryable();
        string[] Ver(params string[] p) => ControlAccesoDocumentos.Filtrar(docs, new Solicitante(Guid.NewGuid(), MiUnidad, p.ToHashSet())).Select(d => d.Codigo).OrderBy(c => c).ToArray();
        Assert.Equal(["DIR", "PER"], Ver(Permisos.DocumentosVer, Permisos.DocumentosUnidad));
        Assert.Empty(Ver(Permisos.DocumentosVer));
        // Sin unidad, el permiso no abre nada.
        Assert.Empty(ControlAccesoDocumentos.Filtrar(docs, new Solicitante(Guid.NewGuid(), null, new HashSet<string> { Permisos.DocumentosUnidad })));
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(2, true)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    [InlineData(-1, true)]
    [InlineData(-2, false)]
    [InlineData(-3, true)]
    [InlineData(-7, true)]
    [InlineData(-10, false)]
    [InlineData(-14, true)]
    public void Recordatorio_dos_dias_antes_el_dia_y_al_vencer(int dias, bool toca) => Assert.Equal(toca, ResumenDiario.TocaRecordatorio(dias));

    [Fact]
    public void El_aviso_de_asignacion_lleva_indicacion_plazo_y_va_siempre_por_correo()
    {
        var a = CorrespondenciaUnidad.AvisoAsignacion("DOC-1", "Cobro de tasas", NivelesAcceso.Interno, "Prepare la respuesta.", Hoy.AddDays(3), Hoy, "Mariela Jiménez");
        Assert.True(a.ForzarCorreo);
        Assert.Equal("distribucion.asignada", a.Tipo);
        Assert.Contains("«Cobro de tasas»", a.Titulo);
        Assert.Contains("Prepare la respuesta.", a.Mensaje);
        Assert.Contains("del 14/12/2026 al 17/12/2026", a.Mensaje);
        Assert.Contains("Mariela Jiménez", a.Mensaje);
        // Lo confidencial no revela el título.
        Assert.DoesNotContain("Cobro", CorrespondenciaUnidad.AvisoAsignacion("DOC-1", "Cobro de tasas", NivelesAcceso.Confidencial, "x", Hoy, Hoy, "M").Titulo);
    }

    [Fact]
    public async Task El_correo_obligatorio_sale_aunque_la_persona_desactivo_la_categoria()
    {
        await using var db = Db();
        var u = new Usuario { NombreUsuario = "f", NombreCompleto = "F", Correo = "f@e", NotificarPorCorreo = false };
        db.Usuarios.Add(u);
        await db.SaveChangesAsync();
        var s = new ServicioNotificaciones(db, new ParametrosCorreo(), new CorreoListo());
        await s.AUsuariosAsync([u.Id], new Aviso("distribucion.recibida", "Normal", null, null), null, CancellationToken.None);
        await s.AUsuariosAsync([u.Id], new Aviso("distribucion.asignada", "Asignada", null, null, ForzarCorreo: true), null, CancellationToken.None);
        var n = await db.Notificaciones.ToListAsync();
        Assert.Equal(EstadoCorreo.NoAplica, n.Single(x => x.Titulo == "Normal").Correo);
        Assert.Equal(EstadoCorreo.Pendiente, n.Single(x => x.Titulo == "Asignada").Correo);
    }

    private static async Task<(SgdiDbContext Db, Usuario Jefa, Usuario Func, Distribucion Asig)> EscenarioAsync(int diasParaVencer)
    {
        var db = Db();
        var jefa = new Usuario { NombreUsuario = "j", NombreCompleto = "Jefa", Correo = "j@e", UnidadId = MiUnidad };
        var func = new Usuario { NombreUsuario = "f", NombreCompleto = "Funcionario", Correo = "f@e", UnidadId = MiUnidad };
        var doc = new Documento { Codigo = "DOC-9", Titulo = "Solicitud", TipoDocumental = "OFI", UnidadId = Otra, NivelAcceso = NivelesAcceso.Interno };
        db.AddRange(jefa, func, doc);
        var asig = new Distribucion
        {
            DocumentoId = doc.Id, UnidadDestinoId = MiUnidad, UsuarioDestinoId = func.Id, EnviadoPor = jefa.Id, Asignacion = true,
            Instruccion = "Responder", FechaLimite = Hoy.AddDays(diasParaVencer),
        };
        db.Distribuciones.Add(asig);
        await db.SaveChangesAsync();
        return (db, jefa, func, asig);
    }

    [Fact]
    public async Task El_recordatorio_sale_una_vez_por_dia_y_solo_cuando_toca()
    {
        var (db, _, func, asig) = await EscenarioAsync(2);
        await using var _db = db;
        var s = new ServicioNotificaciones(db, new ParametrosCorreo(), new CorreoListo());
        Assert.Equal(1, await ResumenDiario.RecordarAsignacionesAsync(db, s, Hoy, CancellationToken.None));
        Assert.Equal(0, await ResumenDiario.RecordarAsignacionesAsync(db, s, Hoy, CancellationToken.None));
        // Al día siguiente vence en 1 día: no toca.
        Assert.Equal(0, await ResumenDiario.RecordarAsignacionesAsync(db, s, Hoy.AddDays(1), CancellationToken.None));
        var n = await db.Notificaciones.SingleAsync();
        Assert.Equal(func.Id, n.UsuarioId);
        Assert.Equal("distribucion.recordatorio", n.Tipo);
        Assert.Equal(EstadoCorreo.Pendiente, n.Correo);
        Assert.Contains("vence en 2 días", n.Titulo);
        // Atendida: no más recordatorios.
        asig.Estado = EstadoDistribucion.Atendida;
        await db.SaveChangesAsync();
        Assert.Equal(0, await ResumenDiario.RecordarAsignacionesAsync(db, s, Hoy.AddDays(2), CancellationToken.None));
    }

    [Fact]
    public async Task Al_vencer_tambien_se_avisa_a_quien_asigno()
    {
        var (db, jefa, func, _) = await EscenarioAsync(-1);
        await using var _db = db;
        var s = new ServicioNotificaciones(db, new ParametrosCorreo(), new CorreoListo());
        await ResumenDiario.RecordarAsignacionesAsync(db, s, Hoy, CancellationToken.None);
        var n = await db.Notificaciones.ToListAsync();
        Assert.Contains(n, x => x.UsuarioId == func.Id && x.Tipo == "distribucion.recordatorio" && x.Titulo.Contains("venció hace 1"));
        Assert.Contains(n, x => x.UsuarioId == jefa.Id && x.Tipo == "distribucion.vencida");
    }

    [Fact]
    public async Task Al_atender_la_ultima_asignacion_se_cierra_la_distribucion_a_la_unidad()
    {
        await using var db = Db();
        var doc = Guid.NewGuid();
        var origen = new Distribucion { DocumentoId = doc, UnidadDestinoId = MiUnidad, EnviadoPor = Guid.NewGuid(), Estado = EstadoDistribucion.Recibida };
        var a1 = new Distribucion { DocumentoId = doc, UnidadDestinoId = MiUnidad, UsuarioDestinoId = Guid.NewGuid(), Asignacion = true, OrigenId = origen.Id };
        var a2 = new Distribucion { DocumentoId = doc, UnidadDestinoId = MiUnidad, UsuarioDestinoId = Guid.NewGuid(), Asignacion = true, OrigenId = origen.Id };
        db.Distribuciones.AddRange(origen, a1, a2);
        await db.SaveChangesAsync();
        var ahora = DateTimeOffset.UtcNow;

        a1.Estado = EstadoDistribucion.Atendida; a1.Respuesta = "Hecho 1"; a1.AtendidoPor = a1.UsuarioDestinoId;
        Assert.Null(await RecepcionDistribucion.CerrarOrigenAsync(db, a1, ahora, CancellationToken.None));
        await db.SaveChangesAsync();

        a2.Estado = EstadoDistribucion.Atendida; a2.Respuesta = "Hecho 2"; a2.AtendidoPor = a2.UsuarioDestinoId;
        var cerrado = await RecepcionDistribucion.CerrarOrigenAsync(db, a2, ahora, CancellationToken.None);
        Assert.NotNull(cerrado);
        Assert.Equal(EstadoDistribucion.Atendida, cerrado.Estado);
        Assert.Equal("Hecho 2", cerrado.Respuesta);
        Assert.Equal(a2.UsuarioDestinoId, cerrado.AtendidoPor);
    }

    [Fact]
    public async Task Lo_asignado_sale_de_la_bandeja_de_la_unidad_y_vuelve_si_se_devuelve()
    {
        await using var db = Db();
        var origen = new Distribucion { DocumentoId = Guid.NewGuid(), UnidadDestinoId = MiUnidad, EnviadoPor = Guid.NewGuid(), Estado = EstadoDistribucion.Recibida };
        var func = Guid.NewGuid();
        var asig = new Distribucion { DocumentoId = origen.DocumentoId, UnidadDestinoId = MiUnidad, UsuarioDestinoId = func, Asignacion = true, OrigenId = origen.Id };
        db.Distribuciones.AddRange(origen, asig);
        await db.SaveChangesAsync();
        var otro = new Solicitante(Guid.NewGuid(), MiUnidad, new HashSet<string>());
        Assert.Empty(await RecepcionDistribucion.Mias(db, otro).ToListAsync());
        Assert.Equal([asig.Id], await RecepcionDistribucion.Mias(db, new Solicitante(func, MiUnidad, new HashSet<string>())).Select(x => x.Id).ToListAsync());
        asig.Estado = EstadoDistribucion.Devuelta;
        await db.SaveChangesAsync();
        Assert.Equal([origen.Id], await RecepcionDistribucion.Mias(db, otro).Select(x => x.Id).ToListAsync());
    }
}
