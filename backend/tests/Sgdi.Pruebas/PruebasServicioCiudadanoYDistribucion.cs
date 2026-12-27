using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Produccion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Busqueda;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Pruebas;

/// <summary>
/// Comprobante con QR, avisos al ciudadano, reglas de distribución, duplicados, devolución al terminar la suplencia,
/// calendario .ics, informe en PDF, purga de adjuntos y alertas por contenido.
/// </summary>
public class PruebasServicioCiudadanoYDistribucion
{
    private static readonly Guid Finanzas = Guid.NewGuid();
    private static readonly Guid Legal = Guid.NewGuid();
    private static readonly Guid Jose = Guid.NewGuid();
    private static readonly Guid Silvia = Guid.NewGuid();

    private sealed class Parametros(Dictionary<string, int>? enteros = null) : IServicioParametros
    {
        public Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, Parametro>>(new Dictionary<string, Parametro>());
        public Task<string?> TextoAsync(string clave, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default) => Task.FromResult(enteros?.GetValueOrDefault(clave, porDefecto) ?? porDefecto);
        public Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public void Invalidar() { }
    }

    private sealed class SinProveedor : IProveedorCorreo
    {
        public bool Configurado => false;
        public Task<string?> EnviarAsync(MensajeCorreo m, string nombreRemitente, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    private sealed class Bitacora : IRegistroBitacora
    {
        public List<NuevoEvento> Eventos { get; } = [];
        public Task RegistrarAsync(NuevoEvento evento, CancellationToken ct = default) { Eventos.Add(evento); return Task.CompletedTask; }
    }

    private static async Task<(SgdiDbContext Db, ControlAccesoDocumentos Acceso)> EscenarioAsync()
    {
        var nombre = Guid.NewGuid().ToString();
        var sp = new ServiceCollection().AddDbContext<SgdiDbContext>(o => o.UseInMemoryDatabase(nombre)).AddMemoryCache()
            .AddSingleton(TimeProvider.System).AddSingleton<ServicioPermisos>().AddScoped<ControlAccesoDocumentos>()
            .AddSingleton<IServicioParametros>(new Parametros()).BuildServiceProvider();
        var alcance = sp.CreateScope().ServiceProvider;
        var db = alcance.GetRequiredService<SgdiDbContext>();
        db.Unidades.AddRange(new Unidad { Id = Finanzas, Codigo = "FIN", Nombre = "Finanzas" }, new Unidad { Id = Legal, Codigo = "LEG", Nombre = "Asesoría Legal" });
        db.Usuarios.AddRange(new Usuario { Id = Jose, NombreUsuario = "jose", NombreCompleto = "José Chaves", Correo = "j@e", UnidadId = Finanzas },
            new Usuario { Id = Silvia, NombreUsuario = "silvia", NombreCompleto = "Silvia Navarro", Correo = "s@e", UnidadId = Finanzas });
        var rol = new Rol { Codigo = "consulta", Nombre = "Consulta" };
        rol.Permisos.Add(new RolPermiso { PermisoCodigo = Permisos.DocumentosVer });
        db.Roles.Add(rol);
        db.UsuariosRoles.AddRange(new UsuarioRol { UsuarioId = Jose, RolId = rol.Id }, new UsuarioRol { UsuarioId = Silvia, RolId = rol.Id });
        await db.SaveChangesAsync();
        return (db, alcance.GetRequiredService<ControlAccesoDocumentos>());
    }

    private static Documento Doc(string codigo, string? remitente = null, string? numero = null, string nivel = NivelesAcceso.Interno) => new()
    {
        Codigo = codigo, Titulo = "Oficio " + codigo, TipoDocumental = "OFI", NivelAcceso = nivel, UnidadId = Finanzas, CanalRecepcion = "VENTANILLA",
        Remitente = remitente, NumeroRemitente = numero, CreadoEn = DateTimeOffset.UtcNow,
    };

    // ── 1. Comprobante ──

    [Fact]
    public void Comprobante_EsPdfYLaClaveVaEnElFragmentoNoEnLaConsulta()
    {
        var enlace = ComprobanteConsulta.Enlace("https://sgdi.ejemplo/", "DOC-2026-000001", "ABCD-EFGH");
        Assert.Equal("https://sgdi.ejemplo/portal/consulta?codigo=DOC-2026-000001#clave=ABCD-EFGH", enlace);
        Assert.Null(ComprobanteConsulta.Enlace(null, "X", "Y"));
        var pdf = ComprobanteConsulta.Pdf("Empresa", "#1d2958", enlace,
            new ComprobanteConsulta.Datos("Comprobante", "DOC-2026-000001", "ABCD-EFGH", DateTimeOffset.UtcNow, [("Presentado por", "Contraloría")]));
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(pdf[..4]));
    }

    // ── 2. Avisos al ciudadano ──

    [Fact]
    public async Task AvisosCiudadano_SoloAvisaCuandoCambiaElEstadoYDejaDeSeguirAlResponder()
    {
        var (db, _) = await EscenarioAsync();
        var d = Doc("DOC-2026-000010", "Contraloría");
        d.ClaveConsultaHuella = "x"; d.CorreoSeguimiento = "persona@correo.cr"; d.EstadoAvisado = "Recibido";
        db.Documentos.Add(d);
        await db.SaveChangesAsync();
        var enviados = new List<string>();
        Task<bool> Enviar(string c, string? n, ConsultaDocumentoDto e, CancellationToken ct) { enviados.Add(e.Estado); return Task.FromResult(true); }

        Assert.Equal(0, await ClaveConsultaDocumento.AvisarCambiosAsync(db, Enviar, default));   // sigue «Recibido»
        db.Distribuciones.Add(new Distribucion { DocumentoId = d.Id, UnidadDestinoId = Finanzas, Tipo = TipoDistribucion.Tramite, EnviadoPor = Jose,
            FechaLimite = DateOnly.FromDateTime(DateTime.Today).AddDays(5) });
        await db.SaveChangesAsync();
        Assert.Equal(1, await ClaveConsultaDocumento.AvisarCambiosAsync(db, Enviar, default));
        Assert.Equal(0, await ClaveConsultaDocumento.AvisarCambiosAsync(db, Enviar, default));   // no repite
        Assert.Equal(["EnTramite"], enviados);
    }

    // ── 4. Reglas de distribución ──

    [Fact]
    public async Task Reglas_TodasLasCondicionesSinTildesNiMayusculasYUnaPorUnidad()
    {
        var r = new ReglaDistribucion { Nombre = "CGR", RemitenteContiene = "contraloria", TipoDocumental = "REC", UnidadId = Legal };
        Assert.True(r.Cumple("Contraloría General de la República", "x", "REC"));
        Assert.False(r.Cumple("Contraloría General", "x", "OFI"));
        Assert.False(r.Cumple(null, "x", "REC"));
        Assert.False(new ReglaDistribucion { Nombre = "vacía", UnidadId = Legal }.Cumple("a", "b", "c"));

        var (db, _) = await EscenarioAsync();
        db.ReglasDistribucion.AddRange(
            new ReglaDistribucion { Nombre = "Contraloría a Legal", RemitenteContiene = "Contraloría", UnidadId = Legal, PlazoDias = 5, Orden = 1 },
            new ReglaDistribucion { Nombre = "Recursos a Legal", AsuntoContiene = "recurso", UnidadId = Legal, PlazoDias = 3, Orden = 2 },
            new ReglaDistribucion { Nombre = "Copia a Finanzas", RemitenteContiene = "Contraloría", UnidadId = Finanzas, Tipo = TipoDistribucion.Copia, Orden = 3 },
            new ReglaDistribucion { Nombre = "Inactiva", RemitenteContiene = "Contraloría", UnidadId = Finanzas, Orden = 0, Activa = false });
        await db.SaveChangesAsync();
        var s = await ReglasDistribucion.SugerirAsync(db, "CONTRALORIA GENERAL", "Recurso de revocatoria", "OFI", default);
        Assert.Equal(2, s.Count);
        Assert.Equal("Contraloría a Legal", s[0].Regla);            // la de menor orden gana para Legal
        Assert.Equal(5, s[0].PlazoDias);
        Assert.Equal(TipoDistribucion.Copia, s[1].Tipo);
        Assert.Empty(await ReglasDistribucion.SugerirAsync(db, "Municipalidad", "Saludo", "OFI", default));
    }

    // ── 5. Duplicados ──

    [Fact]
    public async Task Duplicados_PorArchivoONumeroYSinDetallesDeLoQueNoSePuedeVer()
    {
        var (db, acceso) = await EscenarioAsync();
        var visible = Doc("DOC-2026-000020", "CGR", "DFOE-0123-2026");
        var reservado = Doc("DOC-2026-000021", "CGR", "dfoe-0123-2026", NivelesAcceso.Restringido);
        visible.CreadoPor = Jose; reservado.CreadoPor = Jose;
        db.Documentos.AddRange(visible, reservado);
        db.Versiones.Add(new VersionDocumento { DocumentoId = visible.Id, Numero = 1, NombreArchivo = "a.pdf", TipoContenido = "application/pdf", HuellaSha256 = new string('a', 64),
            Proveedor = "local", Ubicacion = "u", DekEnvuelta = "d", KekId = "k", Algoritmo = "AES" });
        await db.SaveChangesAsync();
        var sol = await acceso.SolicitanteAsync(Jose, default);

        var porNumero = await Duplicados.BuscarAsync(db, sol, null, " DFOE-0123-2026 ", default);
        Assert.Single(porNumero.Visibles);
        Assert.Equal(1, porNumero.SinAcceso);
        var porArchivo = await Duplicados.BuscarAsync(db, sol, new string('A', 64), null, default);
        Assert.Equal("mismo archivo", Assert.Single(porArchivo.Visibles).Motivo);
        var nada = await Duplicados.BuscarAsync(db, sol, new string('b', 64), "OTRO-1", default);
        Assert.Empty(nada.Visibles);
        Assert.Equal(0, nada.SinAcceso);
    }

    // ── 7. Devolución al terminar la suplencia ──

    [Fact]
    public async Task Suplencia_AlTerminarLoReasignadoPorElla_VuelveALaTitular()
    {
        var (db, _) = await EscenarioAsync();
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        var del = new Delegacion { TitularId = Jose, SuplenteId = Silvia, Desde = hoy.AddDays(-10), Hasta = hoy.AddDays(-1), Motivo = "Vacaciones" };
        db.Delegaciones.Add(del);
        var d1 = Doc("DOC-2026-000030"); var d2 = Doc("DOC-2026-000031"); var d3 = Doc("DOC-2026-000032");
        db.Documentos.AddRange(d1, d2, d3);
        Distribucion A(Documento d, Guid? sup, EstadoDistribucion e = EstadoDistribucion.Pendiente) => new()
        {
            DocumentoId = d.Id, UnidadDestinoId = Finanzas, UsuarioDestinoId = Silvia, Tipo = TipoDistribucion.Tramite, Asignacion = true,
            EnviadoPor = Jose, SuplenciaId = sup, Estado = e, FechaLimite = hoy.AddDays(3),
        };
        db.Distribuciones.AddRange(A(d1, del.Id), A(d2, del.Id, EstadoDistribucion.Atendida), A(d3, null));
        await db.SaveChangesAsync();
        var bitacora = new Bitacora();
        var avisos = new ServicioNotificaciones(db, new Parametros(), new SinProveedor());

        Assert.Equal(1, await DevolucionSuplencia.RevisarAsync(db, bitacora, avisos, hoy, DateTimeOffset.UtcNow, default));
        Assert.True(await db.Distribuciones.AnyAsync(x => x.DocumentoId == d1.Id && x.UsuarioDestinoId == Jose && x.Estado == EstadoDistribucion.Pendiente));
        Assert.False(await db.Distribuciones.AnyAsync(x => x.DocumentoId == d3.Id && x.UsuarioDestinoId == Jose));   // no era por la suplencia
        Assert.Single(bitacora.Eventos, e => e.Accion == "distribucion.devuelta_titular");
        Assert.True(await db.Notificaciones.AnyAsync(n => n.UsuarioId == Jose && n.Tipo == "suplencia.devueltos"));
        Assert.Equal(0, await DevolucionSuplencia.RevisarAsync(db, bitacora, avisos, hoy, DateTimeOffset.UtcNow, default));   // no repite
    }

    // ── 8. Calendario ──

    [Fact]
    public void Ics_EscapaDobladoYSinTitulo()
    {
        var v = new Vencimiento("tramite", Guid.NewGuid(), Guid.NewGuid(), "DFOE-0123; 2026", "Título confidencial que no debe salir", new DateOnly(2026, 12, 18),
            "Asesoría Legal, unidad con un nombre muy largo para que la línea pase de setenta y cinco octetos", "Pendiente", "/documentos/x");
        var ics = CalendarioVencimientos.Generar([v], "SGDI", "https://sgdi.ejemplo", DateTimeOffset.UtcNow);
        Assert.Contains("DTSTART;VALUE=DATE:20261218", ics);
        Assert.Contains("SUMMARY:Vence trámite DFOE-0123\\; 2026", ics);
        Assert.DoesNotContain("confidencial", ics);
        Assert.All(ics.Split("\r\n"), l => Assert.True(Encoding.UTF8.GetByteCount(l) <= 75, l));
        Assert.StartsWith("BEGIN:VCALENDAR", ics);
        Assert.EndsWith("END:VCALENDAR\r\n", ics);
    }

    [Fact]
    public async Task Calendario_MiosYUnidadSinDuplicarLoAsignado()
    {
        var (db, acceso) = await EscenarioAsync();
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        var d = Doc("DOC-2026-000040");
        db.Documentos.Add(d);
        var aUnidad = new Distribucion { DocumentoId = d.Id, UnidadDestinoId = Finanzas, Tipo = TipoDistribucion.Tramite, EnviadoPor = Jose, FechaLimite = hoy.AddDays(4) };
        db.Distribuciones.Add(aUnidad);
        db.Distribuciones.Add(new Distribucion { DocumentoId = d.Id, UnidadDestinoId = Finanzas, UsuarioDestinoId = Silvia, Tipo = TipoDistribucion.Tramite, EnviadoPor = Jose,
            FechaLimite = hoy.AddDays(4), Asignacion = true, OrigenId = aUnidad.Id });
        await db.SaveChangesAsync();
        var silvia = await acceso.SolicitanteAsync(Silvia, default);
        var (mios, _) = await CalendarioVencimientos.ConsultarAsync(db, silvia, "mios", null, hoy, hoy.AddDays(30), default);
        Assert.Contains(mios!, v => v.Responsable == "Silvia Navarro");
        var (_, error) = await CalendarioVencimientos.ConsultarAsync(db, silvia, "unidad", null, hoy, hoy.AddDays(30), default);
        Assert.NotNull(error);   // sin jefatura no ve la unidad
        var jefa = silvia with { Permisos = new HashSet<string>(silvia.Permisos) { Permisos.DocumentosUnidad } };
        var (unidad, _) = await CalendarioVencimientos.ConsultarAsync(db, jefa, "unidad", null, hoy, hoy.AddDays(30), default);
        Assert.Single(unidad!);   // la de la unidad ya asignada no se repite
    }

    // ── 9. Informe con PDF ──

    [Fact]
    public async Task Informe_SeArmaConElPeriodoAnteriorDeIgualDuracion()
    {
        var (db, _) = await EscenarioAsync();
        var i = await InformesUnidad.ArmarAsync(db, new Parametros(), Finanzas, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 15), default);
        Assert.NotNull(i);
        Assert.Contains("01/10/2026 – 31/10/2026", i!.Rango);
        var s = await InformesUnidad.ArmarAsync(db, new Parametros(), Finanzas, new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 14), new DateOnly(2026, 12, 15), default);
        Assert.Contains("01/12/2026 – 07/12/2026", s!.Rango);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(InformesUnidad.Pdf("E", s.Titulo, s.Rango, s.Filas, s.Carga, DateTimeOffset.UtcNow)[..4]));
        Assert.Null(await InformesUnidad.ArmarAsync(db, new Parametros(), Guid.NewGuid(), new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 15), default));
    }

    [Fact]
    public async Task Aviso_ConAdjunto_SoloSeGuardaSiVaPorCorreo()
    {
        var (db, _) = await EscenarioAsync();
        var avisos = new ServicioNotificaciones(db, new Parametros(), new SinProveedor());
        await avisos.AGrupoAsync([Jose], new Aviso("resumen.unidad", "Informe", "x", "/explorador", Adjunto: new AdjuntoCorreo("i.pdf", "application/pdf", [1, 2, 3])), null, default);
        var n = await db.Notificaciones.SingleAsync();
        Assert.Null(n.Adjunto);   // sin correo configurado no se guarda el archivo
    }

    // ── 10. Purga de adjuntos ──

    [Fact]
    public async Task Purga_SoloConPlazoYSoloDeSolicitudesCerradasHaceTiempo()
    {
        var (db, _) = await EscenarioAsync();
        var vieja = DateTimeOffset.UtcNow.AddDays(-100);
        SolicitudInformacion S(string c, EstadoSolicitud e, DateTimeOffset? resp) => new()
        {
            Codigo = c, SolicitanteNombre = "P", Asunto = "A", Detalle = "D", Estado = e, RecibidaEn = vieja, RespondidaEn = resp,
        };
        var cerrada = S("SOL-1", EstadoSolicitud.Atendida, vieja);
        var reciente = S("SOL-2", EstadoSolicitud.Atendida, DateTimeOffset.UtcNow.AddDays(-5));
        var abierta = S("SOL-3", EstadoSolicitud.EnTramite, null);
        db.Solicitudes.AddRange(cerrada, reciente, abierta);
        AdjuntoSolicitud A(Guid s) => new() { SolicitudId = s, NombreArchivo = "a.pdf", TipoContenido = "application/pdf", CreadoEn = vieja,
            Archivo = new ArchivoCifrado { Proveedor = "ninguno", Ubicacion = "u", DekEnvuelta = "d", KekId = "k", HuellaSha256 = "h" } };
        db.AdjuntosSolicitud.AddRange(A(cerrada.Id), A(reciente.Id), A(abierta.Id));
        await db.SaveChangesAsync();
        var bitacora = new Bitacora();
        var alm = new ServicioAlmacenamiento([], null!, new Parametros(), TimeProvider.System);

        Assert.Equal(0, await PurgaAdjuntosPortal.PurgarAsync(db, alm, bitacora, new Parametros(), DateTimeOffset.UtcNow, default));   // 0 = desactivada
        var con30 = new Parametros(new() { [ClavesParametro.PortalAdjuntosDias] = 30 });
        Assert.Equal(1, await PurgaAdjuntosPortal.PurgarAsync(db, alm, bitacora, con30, DateTimeOffset.UtcNow, default));
        Assert.Equal(2, await db.AdjuntosSolicitud.CountAsync());
        Assert.Single(bitacora.Eventos, e => e.Accion == "solicitud.adjuntos_purgados");
    }

    // ── 11. Alertas por contenido ──

    [Fact]
    public void BusquedaDeContenido_SeGuardaConModoYTexto()
    {
        Assert.Equal("modo=contenido&q=reglamento%20interno&tipo=OFI", BusquedasGuardadas.Normalizar("?modo=contenido&q=reglamento interno&texto=x&tipo=OFI&pagina=2"));
        Assert.Equal("", BusquedasGuardadas.Normalizar("modo=contenido&q=a"));
        Assert.Equal("reglamento interno", BusquedasGuardadas.TextoContenido("modo=contenido&q=reglamento%20interno"));
        Assert.Null(BusquedasGuardadas.TextoContenido("texto=reglamento"));
    }

    [Fact]
    public async Task AlertaDeContenido_AvisaLoQueSeExtrajoDespuesYQueCumple()
    {
        var (db, acceso) = await EscenarioAsync();
        var antes = DateTimeOffset.UtcNow.AddHours(-1);
        db.BusquedasGuardadas.Add(new BusquedaGuardada { UsuarioId = Jose, Nombre = "Reglamento", Filtros = "modo=contenido&q=reglamento", Alerta = true,
            UltimaRevision = antes, CreadoEn = antes });
        var si = Doc("DOC-2026-000050"); var no = Doc("DOC-2026-000051");
        si.CreadoPor = Jose; no.CreadoPor = Jose;
        db.Documentos.AddRange(si, no);
        db.Contenidos.AddRange(
            new ContenidoTexto { VersionId = Guid.NewGuid(), DocumentoId = si.Id, VersionNumero = 1, Estado = EstadoExtraccion.Extraido, Texto = "Aprobación del reglamento interno", ProcesadoEn = DateTimeOffset.UtcNow },
            new ContenidoTexto { VersionId = Guid.NewGuid(), DocumentoId = no.Id, VersionNumero = 1, Estado = EstadoExtraccion.Extraido, Texto = "Otro asunto", ProcesadoEn = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        var avisos = new ServicioNotificaciones(db, new Parametros(), new SinProveedor());
        var productor = new ServicioProductor(db, new Parametros());
        Assert.Equal(1, await AlertasBusqueda.RevisarAsync(db, acceso, productor, avisos, DateTimeOffset.UtcNow.AddSeconds(1), default));
        var n = await db.Notificaciones.SingleAsync(x => x.Tipo == "busqueda.alerta");
        Assert.Equal($"/documentos/{si.Id}", n.Enlace);
        Assert.Equal(0, await AlertasBusqueda.RevisarAsync(db, acceso, productor, avisos, DateTimeOffset.UtcNow.AddSeconds(2), default));
    }
}
