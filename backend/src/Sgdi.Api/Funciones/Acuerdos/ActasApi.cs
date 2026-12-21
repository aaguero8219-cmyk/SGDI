using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>
/// Sesiones y actas de los órganos colegiados: programación, orden del día, convocatoria, asistencia y quórum, desarrollo de la
/// sesión (deliberación, intervenciones y votaciones nominales que generan los acuerdos), redacción y circulación del acta,
/// observaciones de los miembros, aprobación en la sesión siguiente, emisión para firma digital y asiento en el libro legalizado.
/// </summary>
public static class ActasApi
{
    public sealed record SolicitudProgramar(TipoSesionOrgano Tipo, DateOnly Fecha, TimeOnly? Hora, ModalidadSesion Modalidad, [MaxLength(300)] string? Lugar,
        [MaxLength(500)] string? EnlaceVirtual, [MaxLength(20)] string? Numero);

    public sealed record SolicitudDatosSesion(TipoSesionOrgano Tipo, DateOnly Fecha, TimeOnly? Hora, ModalidadSesion Modalidad, [MaxLength(300)] string? Lugar,
        [MaxLength(500)] string? EnlaceVirtual, [Required, MaxLength(20)] string Numero, Guid? PresidePorId);

    public sealed record SolicitudMotivo([MaxLength(1000)] string? Motivo);

    public sealed record VotoEntrada(Guid UsuarioId, SentidoVotoSesion Sentido, [MaxLength(10000)] string? Razonamiento);

    public sealed record SolicitudPunto([Required, MaxLength(300)] string Titulo, [MaxLength(4000)] string? Descripcion, TipoPuntoSesion Tipo, [Range(1, 50)] int? Capitulo,
        [MaxLength(200)] string? Expositor, List<VotoEntrada>? VotosUrgencia);

    public sealed record SolicitudEditarPunto([Required, MaxLength(300)] string Titulo, [MaxLength(4000)] string? Descripcion, TipoPuntoSesion Tipo, [Range(1, 50)] int Capitulo,
        [MaxLength(200)] string? Expositor, [MaxLength(200000)] string? Deliberacion, EstadoPunto Estado, [Required, MaxLength(12)] string Numero);

    public sealed record SolicitudOrden([Required] List<Guid> Ids, bool Renumerar);

    public sealed record SolicitudIntervencion(Guid? UsuarioId, [Required, MaxLength(200)] string Orador, [Required, MaxLength(50000)] string Texto, [MaxLength(12)] string? MarcaTiempo);

    public sealed record SolicitudDocumentoSesion([Required] Guid DocumentoId, Guid? PuntoId, TipoDocumentoSesion Tipo);

    public sealed record SolicitudConvocar([MaxLength(2000)] string? Mensaje);

    public sealed record SolicitudAsistente(Guid? UsuarioId, [Required, MaxLength(200)] string Nombre, [MaxLength(120)] string? Cargo, TipoAsistente Tipo, EstadoAsistencia Estado,
        [MaxLength(500)] string? Justificacion, ModalidadSesion Modalidad, [MaxLength(200)] string? Ubicacion, TimeOnly? HoraIngreso, TimeOnly? HoraSalida, bool ConVoto);

    public sealed record SolicitudIniciar(TimeOnly Hora, bool SegundaConvocatoria, bool DispensaUnanime, bool SinQuorum);

    public sealed record AcuerdoEntrada([Required, MaxLength(200)] string Titulo, [Required, MaxLength(20000)] string Texto, [MaxLength(20000)] string? Considerandos,
        TipoAcuerdo Tipo, Guid? TemaId, Guid? ResponsableId, List<Guid>? Corresponsables, PlazoAcuerdo PlazoTipo, int? PlazoDias, DateOnly? FechaFija,
        [Required, MaxLength(10)] string NivelAcceso);

    public sealed record SolicitudVotacion(Guid PuntoId, TipoVotacion Tipo, [MaxLength(500)] string? Objeto, [MaxLength(20000)] string? Texto, MayoriaRequerida Mayoria,
        [Required] List<VotoEntrada> Votos, bool Firmeza, int? VotosFirmeza, AcuerdoEntrada? Acuerdo, List<Guid>? Actas);

    public sealed record SolicitudHora(TimeOnly Hora);

    public sealed record SolicitudCircular(DateOnly? Hasta);

    public sealed record SolicitudObservacion([Required, MaxLength(4000)] string Texto);

    public sealed record SolicitudResolverObservacion(bool Incorporada, [MaxLength(2000)] string? Respuesta);

    public sealed record SolicitudNota([MaxLength(4000)] string? Nota);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/acuerdos").WithTags("Acuerdos · Actas");
        string[] gestion = [Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar];
        g.MapGet("/sesiones", Listar).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/organos/{id:guid}/sesiones/programar", Programar).RequiereAlgunPermiso(gestion);
        g.MapGet("/sesiones/{sid:guid}", Ficha).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPut("/sesiones/{sid:guid}", EditarDatos).RequiereAlgunPermiso(gestion);
        g.MapPost("/sesiones/{sid:guid}/cancelar", Cancelar).RequiereAlgunPermiso(gestion);
        g.MapPost("/sesiones/{sid:guid}/puntos", AgregarPunto).RequiereAlgunPermiso(gestion);
        g.MapPost("/sesiones/{sid:guid}/puntos/seguimiento", PuntoSeguimiento).RequiereAlgunPermiso(gestion);
        g.MapPost("/sesiones/{sid:guid}/puntos/orden", Reordenar).RequiereAlgunPermiso(gestion);
        g.MapPut("/sesiones/{sid:guid}/puntos/{pid:guid}", EditarPunto).RequiereAlgunPermiso(gestion);
        g.MapDelete("/sesiones/{sid:guid}/puntos/{pid:guid}", QuitarPunto).RequiereAlgunPermiso(gestion);
        g.MapPost("/sesiones/{sid:guid}/puntos/{pid:guid}/intervenciones", AgregarIntervencion).RequiereAlgunPermiso(gestion);
        g.MapPut("/sesiones/{sid:guid}/intervenciones/{iid:guid}", EditarIntervencion).RequiereAlgunPermiso(gestion);
        g.MapDelete("/sesiones/{sid:guid}/intervenciones/{iid:guid}", QuitarIntervencion).RequiereAlgunPermiso(gestion);
        g.MapPost("/sesiones/{sid:guid}/documentos", VincularDocumento).RequiereAlgunPermiso(gestion);
        g.MapDelete("/sesiones/{sid:guid}/documentos/{did:guid}", DesvincularDocumento).RequiereAlgunPermiso(gestion);
        g.MapPost("/sesiones/{sid:guid}/convocar", Convocar).RequiereAlgunPermiso(gestion);
        g.MapPut("/sesiones/{sid:guid}/asistencia", Asistencia).RequiereAlgunPermiso(gestion);
        g.MapPost("/sesiones/{sid:guid}/iniciar", Iniciar).RequiereAlgunPermiso(gestion);
        g.MapPost("/sesiones/{sid:guid}/votaciones", Votar).RequiereAlgunPermiso(gestion);
        g.MapDelete("/sesiones/{sid:guid}/votaciones/{vid:guid}", AnularVotacion).RequiereAlgunPermiso(gestion);
        g.MapPost("/sesiones/{sid:guid}/finalizar", Finalizar).RequiereAlgunPermiso(gestion);
        g.MapGet("/sesiones/{sid:guid}/acta.pdf", ActaPdf).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/sesiones/{sid:guid}/acta/circular", Circular).RequiereAlgunPermiso(gestion);
        g.MapPut("/sesiones/{sid:guid}/acta/nota", Nota).RequiereAlgunPermiso(gestion);
        g.MapPost("/sesiones/{sid:guid}/acta/emitir", Emitir).RequiereAlgunPermiso(gestion);
        g.MapPost("/sesiones/{sid:guid}/acta/revisar-firmas", RevisarFirmas).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/sesiones/{sid:guid}/acta/asentar", Asentar).RequiereAlgunPermiso(gestion);
        g.MapPost("/sesiones/{sid:guid}/observaciones", Observar).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/sesiones/{sid:guid}/observaciones/{oid:guid}/resolver", ResolverObservacion).RequiereAlgunPermiso(gestion);
    }

    // ── Carga y permisos ──

    internal sealed record Contexto(SesionOrgano Sesion, OrganoColegiado Organo, AmbitoAcuerdos Ambito)
    {
        public bool Gestiona => Ambito.EsSecretaria(Organo.Id);
        public bool Miembro => Ambito.OrganosMiembro.Contains(Organo.Id);
        public EstadoActaSesion EstadoActa => ReglasActas.EstadoEfectivo(Sesion.EstadoActa, Sesion.ActaAprobada);
        /// <summary>Lo que se redacta (puntos, intervenciones, asistencia) se puede corregir hasta que el órgano aprueba el acta.</summary>
        public bool Redactable => EstadoActa < EstadoActaSesion.Aprobada && Sesion.Estado != EstadoSesionOrgano.Cancelada;
    }

    /// <summary>Carga la sesión (con seguimiento) si la persona la ve; con <paramref name="gestionar"/>, exige ser Secretaría del órgano.</summary>
    internal static async Task<(Contexto? Ctx, IResult? Error)> CargarAsync(Guid sid, bool gestionar, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var s = await db.SesionesOrgano.FirstOrDefaultAsync(x => x.Id == sid, ct);
        if (s is null) return (null, Respuestas.NoEncontrado("La sesión"));
        var o = await db.OrganosColegiados.AsNoTracking().FirstAsync(x => x.Id == s.OrganoId, ct);
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        var ctx = new Contexto(s, o, amb);
        if (!amb.Total && !ctx.Miembro && !ctx.Gestiona) return (null, Respuestas.NoEncontrado("La sesión"));
        if (gestionar && !ctx.Gestiona) return (null, Respuestas.Error("Solo la Secretaría del órgano gestiona sus sesiones y actas.", 403));
        return (ctx, null);
    }

    private static IResult Conflicto(string mensaje) => Respuestas.Error(mensaje, 409);

    internal static async Task BitacoraAsync(IRegistroBitacora bitacora, string accion, string descripcion, SesionOrgano s, CancellationToken ct, SeveridadEvento sev = SeveridadEvento.Info)
        => await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, accion, Severidad: sev, Descripcion: descripcion, EntidadTipo: "SesionOrgano", EntidadId: s.Id.ToString()), ct);

    private static string? Limpio(string? t) => string.IsNullOrWhiteSpace(t) ? null : t.Trim();

    // ── Lista y ficha ──

    private static async Task<IResult> Listar(Guid? organoId, int? anio, string? estado, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        var q = db.SesionesOrgano.AsNoTracking();
        if (!amb.Total && !amb.Admin)
        {
            var visibles = amb.OrganosMiembro.ToArray();
            q = q.Where(s => visibles.Contains(s.OrganoId));
        }
        if (organoId is { } filtroOrgano) q = q.Where(s => s.OrganoId == filtroOrgano);
        if (anio is { } filtroAnio) q = q.Where(s => s.Fecha.Year == filtroAnio);
        var sesiones = await q.OrderByDescending(s => s.Fecha).ThenByDescending(s => s.Consecutivo).Take(500).ToListAsync(ct);
        if (Enum.TryParse<EstadoSesionOrgano>(estado, true, out var filtroEstado)) sesiones = sesiones.Where(s => s.Estado == filtroEstado).ToList();
        var ids = sesiones.Select(s => s.Id).ToList();
        var organos = await db.OrganosColegiados.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
        var puntos = await db.PuntosSesion.AsNoTracking().Where(p => ids.Contains(p.SesionId)).GroupBy(p => p.SesionId).Select(x => new { x.Key, n = x.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.n, ct);
        var acuerdos = await db.Acuerdos.AsNoTracking().Where(x => ids.Contains(x.SesionId)).GroupBy(x => x.SesionId).Select(x => new { x.Key, n = x.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.n, ct);
        var observaciones = await db.ObservacionesActa.AsNoTracking().Where(x => ids.Contains(x.SesionId) && x.Estado == EstadoObservacion.Pendiente)
            .GroupBy(x => x.SesionId).Select(x => new { x.Key, n = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        return Results.Ok(new
        {
            sesiones = sesiones.Select(s =>
            {
                var og = organos[s.OrganoId];
                return new
                {
                    s.Id, s.OrganoId, organo = og.Nombre, codigoOrgano = og.Codigo, s.Numero, s.Tipo, s.Fecha, hora = s.HoraConvocada, s.Modalidad, s.Lugar, s.Estado,
                    estadoActa = ReglasActas.EstadoEfectivo(s.EstadoActa, s.ActaAprobada), s.ActaAprobada, s.ActaDocumentoId, s.Asiento,
                    puntos = puntos.GetValueOrDefault(s.Id), acuerdos = acuerdos.GetValueOrDefault(s.Id), observacionesPendientes = observaciones.GetValueOrDefault(s.Id),
                    gestiona = amb.EsSecretaria(s.OrganoId),
                };
            }),
            organos = organos.Values.Where(o => o.Activo && (amb.Total || amb.Admin || amb.OrganosMiembro.Contains(o.Id))).OrderBy(o => o.Nombre)
                .Select(o => new { o.Id, o.Codigo, o.Nombre, gestiona = amb.EsSecretaria(o.Id) }),
        });
    }

    private static async Task<IResult> Ficha(Guid sid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, false, http, db, acceso, ct);
        if (ctx is null) return error!;
        var (s, o, amb) = (ctx.Sesion, ctx.Organo, ctx.Ambito);
        // Las firmas del acta se revisan al abrirla: cuando firmaron todos, queda firmada y se asienta.
        var aviso = await actas.RevisarFirmasAsync(s, amb.UsuarioId, ct);

        var miembros = await (from m in db.MiembrosOrgano.AsNoTracking()
                              join u in db.Usuarios.AsNoTracking() on m.UsuarioId equals u.Id
                              where m.OrganoId == o.Id && m.Activo
                              orderby m.Orden, m.Rol, u.NombreCompleto
                              select new { m.UsuarioId, nombre = u.NombreCompleto, m.Rol, m.Cargo, conVoto = !m.SinVoto && m.Rol != RolOrgano.Auditoria }).ToListAsync(ct);
        var puntos = await db.PuntosSesion.AsNoTracking().Where(p => p.SesionId == s.Id).OrderBy(p => p.Orden).ToListAsync(ct);
        var pids = puntos.Select(p => p.Id).ToList();
        var interv = (await db.IntervencionesPunto.AsNoTracking().Where(i => pids.Contains(i.PuntoId)).OrderBy(i => i.Orden).ThenBy(i => i.CreadoEn).ToListAsync(ct)).ToLookup(i => i.PuntoId);
        var docs = await (from x in db.DocumentosSesion.AsNoTracking()
                          join d in db.Documentos.AsNoTracking() on x.DocumentoId equals d.Id
                          where x.SesionId == s.Id
                          orderby x.CreadoEn
                          select new { x.Id, x.DocumentoId, x.PuntoId, x.Tipo, d.Codigo, d.Titulo }).ToListAsync(ct);
        var asistentes = await db.AsistentesSesion.AsNoTracking().Where(a => a.SesionId == s.Id).OrderBy(a => a.Orden).ThenBy(a => a.Nombre).ToListAsync(ct);
        // Sesión registrada sin asistencia (antes del módulo de actas): se proponen los miembros, sin guardar.
        if (asistentes.Count == 0 && ctx.Redactable)
            asistentes = miembros.Where(m => m.Rol != RolOrgano.Auditoria).Select((m, i) => new AsistenteSesion
            {
                Id = Guid.Empty, SesionId = s.Id, Orden = i + 1, UsuarioId = m.UsuarioId, Nombre = m.nombre, Cargo = m.Cargo ?? NombreRol(m.Rol), Tipo = TipoAsistente.Miembro,
                Estado = EstadoAsistencia.Presente, Modalidad = s.Modalidad == ModalidadSesion.Virtual ? ModalidadSesion.Virtual : ModalidadSesion.Presencial, ConVoto = m.conVoto,
            }).ToList();
        var votaciones = await db.VotacionesSesion.AsNoTracking().Where(v => v.SesionId == s.Id).OrderBy(v => v.CreadoEn).ToListAsync(ct);
        var vids = votaciones.Select(v => v.Id).ToList();
        var votos = (await db.VotosSesion.AsNoTracking().Where(v => vids.Contains(v.VotacionId)).ToListAsync(ct)).ToLookup(v => v.VotacionId);
        var acIds = votaciones.Where(v => v.AcuerdoId != null).Select(v => v.AcuerdoId!.Value).ToList();
        var acuerdos = await db.Acuerdos.AsNoTracking().Where(a => acIds.Contains(a.Id)).Select(a => new { a.Id, a.Numero, a.Estado, a.Firme }).ToDictionaryAsync(a => a.Id, ct);
        var observaciones = await (from x in db.ObservacionesActa.AsNoTracking()
                                   join u in db.Usuarios.AsNoTracking() on x.UsuarioId equals u.Id
                                   where x.SesionId == s.Id
                                   orderby x.CreadoEn
                                   select new { x.Id, x.UsuarioId, usuario = u.NombreCompleto, x.Texto, x.Estado, x.Respuesta, x.CreadoEn, x.ResueltoEn }).ToListAsync(ct);
        var pendientes = await db.SesionesOrgano.AsNoTracking()
            .Where(x => x.OrganoId == o.Id && x.Id != s.Id && !x.ActaAprobada && x.Fecha <= s.Fecha && x.Estado != EstadoSesionOrgano.Cancelada && x.Estado != EstadoSesionOrgano.Programada
                && x.Estado != EstadoSesionOrgano.Convocada && x.Estado != EstadoSesionOrgano.EnCurso)
            .OrderBy(x => x.Fecha).ThenBy(x => x.Consecutivo).Select(x => new { x.Id, x.Numero, x.Fecha, x.Tipo }).ToListAsync(ct);
        var integrantes = await actas.IntegrantesAsync(o, ct);
        var presentes = asistentes.Count(a => a.Tipo == TipoAsistente.Miembro && a.Estado == EstadoAsistencia.Presente && a.ConVoto);
        var aprobadaEn = s.AprobadaEnSesionId is { } en ? await db.SesionesOrgano.AsNoTracking().Where(x => x.Id == en).Select(x => x.Numero).FirstOrDefaultAsync(ct) : null;
        var libro = s.LibroId is { } lid ? await db.LibrosActas.AsNoTracking().Where(l => l.Id == lid).Select(l => (int?)l.Tomo).FirstOrDefaultAsync(ct) : null;
        var firmantes = s.ActaDocumentoId is not null && ctx.EstadoActa >= EstadoActaSesion.Aprobada ? await actas.FirmantesAsync(s, o, ct) : new List<FirmanteEstado>();
        var inicio = new DateTimeOffset(s.Fecha.ToDateTime(s.HoraConvocada ?? new TimeOnly(0, 0)), TimeSpan.FromHours(-6));
        var advertencias = new List<string>();
        if (s.Estado is EstadoSesionOrgano.Programada or EstadoSesionOrgano.Convocada)
        {
            if (ReglasActas.AdvertenciaConvocatoria(s.Tipo, s.ConvocadaEn, inicio, false) is { } adv) advertencias.Add(adv);
            if (!ReglasActas.HayQuorum(presentes, integrantes, false)) advertencias.Add($"Con la asistencia registrada no hay quórum: {presentes} de {ReglasActas.Quorum(integrantes, false)} miembros con voto requeridos.");
        }
        if (s.Estado == EstadoSesionOrgano.EnCurso && presentes < s.QuorumRequerido)
            advertencias.Add($"Se perdió el quórum: hay {presentes} miembros con voto presentes y se requieren {s.QuorumRequerido}. No se pueden tomar acuerdos.");
        if (ctx.EstadoActa == EstadoActaSesion.Aprobada && s.ActaDocumentoId is null && s.Consecutivo > 0)
            advertencias.Add("El acta está aprobada: emítala para recoger las firmas digitales.");
        if (observaciones.Any(x => x.Estado == EstadoObservacion.Pendiente) && ctx.Gestiona)
            advertencias.Add("Hay observaciones de los miembros sin resolver.");

        return Results.Ok(new
        {
            aviso,
            sesion = new
            {
                s.Id, s.Numero, s.Tipo, s.Fecha, s.Consecutivo, s.Modalidad, s.Lugar, s.EnlaceVirtual, s.HoraConvocada, s.HoraInicio, s.HoraFin, s.Estado,
                estadoActa = ctx.EstadoActa, s.ConvocadaEn, s.SegundaConvocatoria, s.PresidePorId, s.QuorumRequerido, s.PresentesAlIniciar, s.MotivoCancelacion,
                s.ActaCirculadaEn, s.ObservacionesHasta, s.NotaCorreccion, s.ExpedienteId, s.ActaDocumentoId, s.ActaAprobada, s.ActaAprobadaEn, aprobadaEn,
                s.ActaFirmadaEn, tomo = libro, s.Asiento, titulo = ReglasActas.TituloActa(o.Codigo, s),
                actaEnWord = s.ActaDocx is not null, s.ActaDocxGuardadoEn, s.ActaPublicadaEn,
            },
            organo = new { o.Id, o.Codigo, o.Nombre, o.ModalidadActa, o.FirmaSecretariaEnActa, integrantes, o.PublicarEnPortal },
            quorum = new
            {
                integrantes, requerido = s.QuorumRequerido > 0 ? s.QuorumRequerido : ReglasActas.Quorum(integrantes, s.SegundaConvocatoria), presentes,
                hay = ReglasActas.HayQuorum(presentes, integrantes, s.SegundaConvocatoria), dosTercios = ReglasActas.DosTercios(integrantes),
                segunda = ReglasActas.Quorum(integrantes, true),
            },
            miembros,
            puntos = puntos.Select(p => new
            {
                p.Id, p.Orden, p.Capitulo, capituloRomano = ReglasActas.Romano(p.Capitulo), p.Numero, p.Titulo, p.Descripcion, p.Tipo, p.Expositor, p.Estado, p.Urgente, p.Deliberacion,
                intervenciones = interv[p.Id].Select(i => new { i.Id, i.Orden, i.UsuarioId, i.Orador, i.Texto, i.MarcaTiempo }),
            }),
            asistentes = asistentes.Select(a => new
            {
                a.Id, a.UsuarioId, a.Nombre, a.Cargo, a.Tipo, a.Estado, a.Justificacion, a.Modalidad, a.Ubicacion, a.HoraIngreso, a.HoraSalida, a.ConVoto,
            }),
            votaciones = votaciones.Select(v => new
            {
                v.Id, v.PuntoId, v.Tipo, v.Objeto, v.TextoPropuesto, v.Mayoria, v.Presentes, v.AFavor, v.EnContra, v.Inhibidos, v.Resultado, v.VotoCalidad, v.Firme, v.VotosFirmeza,
                v.AcuerdoId, acuerdoNumero = v.AcuerdoId is { } x ? acuerdos.GetValueOrDefault(x)?.Numero : null,
                acuerdoEstado = v.AcuerdoId is { } y ? acuerdos.GetValueOrDefault(y)?.Estado : null, v.NumeroEnActa, v.ActasAprobadas, v.CreadoEn,
                votos = votos[v.Id].Select(o2 => new { o2.UsuarioId, o2.Nombre, o2.Sentido, o2.Razonamiento }),
            }),
            observaciones,
            documentos = docs,
            actasPendientes = pendientes,
            firmantes,
            advertencias,
            puede = new
            {
                gestionar = ctx.Gestiona,
                observar = ctx.Miembro && ctx.EstadoActa is EstadoActaSesion.EnRedaccion or EstadoActaSesion.EnRevision,
                redactar = ctx.Gestiona && ctx.Redactable,
            },
        });
    }

    // ── Programación y datos ──

    private static async Task<IResult> Programar(Guid id, SolicitudProgramar s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        CancellationToken ct)
    {
        var o = await db.OrganosColegiados.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Activo, ct);
        if (o is null) return Respuestas.NoEncontrado("El órgano");
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        if (!amb.EsSecretaria(id)) return Respuestas.Error("Solo la Secretaría del órgano programa sus sesiones.", 403);
        if (s.Modalidad != ModalidadSesion.Virtual && string.IsNullOrWhiteSpace(s.Lugar)) return Respuestas.Validacion("lugar", "Indique el lugar de la sesión.");
        var consecutivo = (await db.SesionesOrgano.Where(x => x.OrganoId == id && x.Fecha.Year == s.Fecha.Year).MaxAsync(x => (int?)x.Consecutivo, ct) ?? 0) + 1;
        var numero = Limpio(s.Numero) ?? ReglasActas.NumeroSesion(consecutivo, s.Fecha.Year);
        if (await db.SesionesOrgano.AnyAsync(x => x.OrganoId == id && x.Numero == numero, ct)) return Respuestas.Validacion("numero", $"Ya hay una sesión {numero} en este órgano.");
        var miembros = await (from m in db.MiembrosOrgano.AsNoTracking()
                              join u in db.Usuarios.AsNoTracking() on m.UsuarioId equals u.Id
                              where m.OrganoId == id && m.Activo && m.Rol != RolOrgano.Auditoria && u.Activo
                              orderby m.Orden, m.Rol, u.NombreCompleto
                              select new { m.UsuarioId, u.NombreCompleto, m.Rol, m.Cargo, m.SinVoto }).ToListAsync(ct);
        var sesion = new SesionOrgano
        {
            OrganoId = id, Numero = numero, Consecutivo = consecutivo, Tipo = s.Tipo, Fecha = s.Fecha, HoraConvocada = s.Hora, Modalidad = s.Modalidad,
            Lugar = Limpio(s.Lugar), EnlaceVirtual = Limpio(s.EnlaceVirtual), Estado = EstadoSesionOrgano.Programada, EstadoActa = EstadoActaSesion.SinIniciar,
            PresidePorId = miembros.FirstOrDefault(m => m.Rol == RolOrgano.Presidencia)?.UsuarioId,
        };
        db.SesionesOrgano.Add(sesion);
        // NTN-006: capítulo I aprobación del orden del día; capítulo II aprobación de actas.
        db.PuntosSesion.Add(new PuntoSesion { SesionId = sesion.Id, Orden = 1, Capitulo = 1, Numero = "1", Titulo = "Comprobación del quórum y aprobación del orden del día", Tipo = TipoPuntoSesion.AprobacionOrdenDelDia });
        if (s.Tipo == TipoSesionOrgano.Ordinaria)
            db.PuntosSesion.Add(new PuntoSesion { SesionId = sesion.Id, Orden = 2, Capitulo = 2, Numero = "2", Titulo = "Lectura, discusión y aprobación de actas anteriores", Tipo = TipoPuntoSesion.AprobacionActas });
        var orden = 0;
        foreach (var m in miembros)
            db.AsistentesSesion.Add(new AsistenteSesion
            {
                SesionId = sesion.Id, Orden = ++orden, UsuarioId = m.UsuarioId, Nombre = m.NombreCompleto, Cargo = m.Cargo ?? NombreRol(m.Rol), Tipo = TipoAsistente.Miembro,
                Estado = EstadoAsistencia.Presente, Modalidad = s.Modalidad == ModalidadSesion.Virtual ? ModalidadSesion.Virtual : ModalidadSesion.Presencial, ConVoto = !m.SinVoto,
            });
        await db.SaveChangesAsync(ct);
        await BitacoraAsync(bitacora, "sesion.programada", $"Se programó la sesión {(s.Tipo == TipoSesionOrgano.Ordinaria ? "ordinaria" : "extraordinaria")} {o.Codigo}-{numero} del {s.Fecha:dd/MM/yyyy}.", sesion, ct);
        return Results.Created($"/api/acuerdos/sesiones/{sesion.Id}", new { sesion.Id, sesion.Numero });
    }

    private static string NombreRol(RolOrgano r) => r switch { RolOrgano.Presidencia => "Presidencia", RolOrgano.Secretaria => "Secretaría", _ => "Miembro" };

    private static async Task<IResult> EditarDatos(Guid sid, SolicitudDatosSesion d, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        var s = ctx.Sesion;
        if (!ctx.Redactable) return Conflicto("El acta ya fue aprobada: los datos de la sesión no se modifican.");
        var planificada = s.Estado is EstadoSesionOrgano.Programada or EstadoSesionOrgano.Convocada;
        if (!planificada && (d.Fecha != s.Fecha || d.Tipo != s.Tipo || d.Numero.Trim() != s.Numero))
            return Conflicto("La sesión ya se inició: su número, tipo y fecha no cambian.");
        if (d.Modalidad != ModalidadSesion.Virtual && string.IsNullOrWhiteSpace(d.Lugar)) return Respuestas.Validacion("lugar", "Indique el lugar de la sesión.");
        var numero = d.Numero.Trim();
        if (numero != s.Numero && await db.SesionesOrgano.AnyAsync(x => x.OrganoId == s.OrganoId && x.Numero == numero && x.Id != s.Id, ct))
            return Respuestas.Validacion("numero", "Ya hay una sesión con ese número.");
        if (numero != s.Numero && await db.Acuerdos.AnyAsync(a => a.SesionId == s.Id, ct))
            return Respuestas.Validacion("numero", "La sesión ya tiene acuerdos numerados: su número no cambia.");
        if (d.PresidePorId is { } p && !await db.MiembrosOrgano.AnyAsync(m => m.OrganoId == s.OrganoId && m.UsuarioId == p && m.Activo, ct))
            return Respuestas.Validacion("presidePorId", "Quien preside debe ser miembro del órgano.");
        s.Tipo = d.Tipo; s.Fecha = d.Fecha; s.HoraConvocada = d.Hora; s.Modalidad = d.Modalidad; s.Lugar = Limpio(d.Lugar); s.EnlaceVirtual = Limpio(d.EnlaceVirtual);
        s.Numero = numero; s.PresidePorId = d.PresidePorId;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Cancelar(Guid sid, SolicitudMotivo m, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioNotificaciones avisos,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        var s = ctx.Sesion;
        if (s.Estado is not (EstadoSesionOrgano.Programada or EstadoSesionOrgano.Convocada)) return Conflicto("Solo se cancela una sesión que no ha iniciado.");
        if (string.IsNullOrWhiteSpace(m.Motivo)) return Respuestas.Validacion("motivo", "Indique el motivo de la cancelación.");
        var convocada = s.Estado == EstadoSesionOrgano.Convocada;
        s.Estado = EstadoSesionOrgano.Cancelada; s.MotivoCancelacion = m.Motivo.Trim();
        await db.SaveChangesAsync(ct);
        await BitacoraAsync(bitacora, "sesion.cancelada", $"Se canceló la sesión {s.Numero}. Motivo: {s.MotivoCancelacion}", s, ct, SeveridadEvento.Media);
        if (convocada)
            await avisos.AUsuariosAsync(await MiembrosAvisoAsync(db, s.OrganoId, ct), new Aviso("sesion.cancelada", $"Se cancela la sesión {ctx.Organo.Codigo}-{s.Numero}",
                $"La sesión del {s.Fecha:dd/MM/yyyy} no se celebrará. Motivo: {s.MotivoCancelacion}", $"/acuerdos/sesiones/{s.Id}", ForzarCorreo: true), ctx.Ambito.UsuarioId, ct);
        return Results.NoContent();
    }

    private static Task<List<Guid>> MiembrosAvisoAsync(SgdiDbContext db, Guid organoId, CancellationToken ct)
        => db.MiembrosOrgano.AsNoTracking().Where(m => m.OrganoId == organoId && m.Activo).Select(m => m.UsuarioId).ToListAsync(ct);

    // ── Orden del día ──

    private static int CapituloPorTipo(TipoPuntoSesion t, int ultimo) => t switch
    {
        TipoPuntoSesion.AprobacionOrdenDelDia => 1,
        TipoPuntoSesion.AprobacionActas => 2,
        _ => Math.Max(3, ultimo),
    };

    private static string SiguienteNumero(IEnumerable<PuntoSesion> puntos)
        => ((puntos.Select(p => int.TryParse(p.Numero.Split('.')[0], out var n) ? n : 0).DefaultIfEmpty(0).Max()) + 1).ToString(ReglasActas.Cr);

    private static async Task<IResult> AgregarPunto(Guid sid, SolicitudPunto p, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        var s = ctx.Sesion;
        var puntos = await db.PuntosSesion.Where(x => x.SesionId == s.Id).OrderBy(x => x.Orden).ToListAsync(ct);
        var nuevo = new PuntoSesion
        {
            SesionId = s.Id, Orden = puntos.Count == 0 ? 1 : puntos.Max(x => x.Orden) + 1,
            Capitulo = p.Capitulo ?? CapituloPorTipo(p.Tipo, puntos.Count == 0 ? 3 : puntos.Max(x => x.Capitulo)),
            Numero = SiguienteNumero(puntos), Titulo = p.Titulo.Trim(), Descripcion = Limpio(p.Descripcion), Tipo = p.Tipo, Expositor = Limpio(p.Expositor),
        };
        if (s.Estado == EstadoSesionOrgano.EnCurso)
        {
            // Asunto fuera del orden del día: dos tercios presentes y urgencia declarada por todos (art. 54.4 LGAP).
            var o = ctx.Organo;
            var integrantes = await actas.IntegrantesAsync(o, ct);
            var presentes = await actas.PresentesConVotoAsync(s.Id, ct);
            var votos = p.VotosUrgencia ?? [];
            if (ReglasActas.ErrorVotos(presentes, votos.Select(v => (v.UsuarioId, v.Sentido, v.Razonamiento)).ToList()) is { } ev) return Respuestas.Validacion("votosUrgencia", ev);
            var unanime = votos.All(v => v.Sentido == SentidoVotoSesion.AFavor);
            if (ReglasActas.ErrorUrgencia(presentes.Count, integrantes, unanime) is { } eu) return Respuestas.Validacion("votosUrgencia", eu);
            nuevo.Urgente = true;
            db.PuntosSesion.Add(nuevo);
            var nombres = await NombresAsistentesAsync(db, s.Id, ct);
            var urg = new VotacionSesion
            {
                SesionId = s.Id, PuntoId = nuevo.Id, Tipo = TipoVotacion.Urgencia, Objeto = $"Declarar la urgencia e incluir el asunto «{nuevo.Titulo}» fuera del orden del día",
                Mayoria = MayoriaRequerida.Unanimidad, Presentes = presentes.Count, AFavor = votos.Count, Resultado = ResultadoVotacion.Aprobada, RegistradoPorId = ctx.Ambito.UsuarioId,
            };
            db.VotacionesSesion.Add(urg);
            foreach (var x in votos) db.VotosSesion.Add(new VotoSesion { VotacionId = urg.Id, UsuarioId = x.UsuarioId, Nombre = nombres.GetValueOrDefault(x.UsuarioId) ?? "—", Sentido = x.Sentido });
            await db.SaveChangesAsync(ct);
            await BitacoraAsync(bitacora, "sesion.punto_urgente", $"En la sesión {s.Numero} se incluyó por urgencia el asunto «{nuevo.Titulo}».", s, ct, SeveridadEvento.Media);
            return Results.Created($"/api/acuerdos/sesiones/{s.Id}", new { nuevo.Id });
        }
        if (s.Estado is not (EstadoSesionOrgano.Programada or EstadoSesionOrgano.Convocada))
            return Conflicto("La sesión ya terminó: no se agregan puntos al orden del día.");
        db.PuntosSesion.Add(nuevo);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/acuerdos/sesiones/{s.Id}", new
        {
            nuevo.Id,
            advertencia = s.Estado == EstadoSesionOrgano.Convocada ? "La sesión ya se convocó: vuelva a enviar la convocatoria para comunicar el orden del día actualizado." : null,
        });
    }

    /// <summary>Agrega un punto con el seguimiento de acuerdos (vencidos, informes, cumplimientos, prórrogas, recursos y suspensiones).</summary>
    private static async Task<IResult> PuntoSeguimiento(Guid sid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioAcuerdos servicio, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        var s = ctx.Sesion;
        if (s.Estado is not (EstadoSesionOrgano.Programada or EstadoSesionOrgano.Convocada)) return Conflicto("El orden del día ya no se modifica.");
        var items = await OrdenDelDiaAcuerdosApi.PuntosAsync(db, s.OrganoId, await servicio.HoyAsync(ct), await servicio.FeriadosAsync(ct), ct);
        if (items.Count == 0) return Conflicto("No hay acuerdos con asuntos de seguimiento pendientes para este órgano.");
        var puntos = await db.PuntosSesion.Where(x => x.SesionId == s.Id).ToListAsync(ct);
        var detalle = string.Join("\n", OrdenDelDiaAcuerdosApi.Secciones.Select(sec => (sec, lista: items.Where(i => i.Seccion == sec).ToList())).Where(x => x.lista.Count > 0)
            .Select(x => $"{x.sec}: " + string.Join("; ", x.lista.Select(i => $"{i.Numero} ({i.Titulo}{(i.Responsable is null ? "" : $", {i.Responsable}")})"))));
        var nuevo = new PuntoSesion
        {
            SesionId = s.Id, Orden = (puntos.Count == 0 ? 0 : puntos.Max(x => x.Orden)) + 1, Capitulo = Math.Max(3, puntos.Count == 0 ? 3 : puntos.Max(x => x.Capitulo)),
            Numero = SiguienteNumero(puntos), Titulo = "Informe de seguimiento de acuerdos", Descripcion = detalle.Length > 4000 ? detalle[..3990] + "…" : detalle,
            Tipo = TipoPuntoSesion.Informe, Expositor = "Secretaría",
        };
        db.PuntosSesion.Add(nuevo);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/acuerdos/sesiones/{s.Id}", new { nuevo.Id, puntos = items.Count });
    }

    private static async Task<IResult> Reordenar(Guid sid, SolicitudOrden o, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        if (ctx.Sesion.Estado is not (EstadoSesionOrgano.Programada or EstadoSesionOrgano.Convocada)) return Conflicto("El orden del día se reordena antes de iniciar la sesión.");
        var puntos = await db.PuntosSesion.Where(x => x.SesionId == sid).ToListAsync(ct);
        if (o.Ids.Count != puntos.Count || puntos.Any(p => !o.Ids.Contains(p.Id))) return Respuestas.Validacion("ids", "Envíe todos los puntos del orden del día.");
        for (var i = 0; i < o.Ids.Count; i++)
        {
            var p = puntos.First(x => x.Id == o.Ids[i]);
            p.Orden = i + 1;
            if (o.Renumerar) p.Numero = (i + 1).ToString(ReglasActas.Cr);
        }
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> EditarPunto(Guid sid, Guid pid, SolicitudEditarPunto e, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        if (!ctx.Redactable) return Conflicto("El acta ya fue aprobada: su contenido no se modifica (las correcciones van en la nota antes de las firmas).");
        var p = await db.PuntosSesion.FirstOrDefaultAsync(x => x.Id == pid && x.SesionId == sid, ct);
        if (p is null) return Respuestas.NoEncontrado("El punto");
        var numero = e.Numero.Trim();
        if (numero != p.Numero && await db.VotacionesSesion.AnyAsync(v => v.PuntoId == pid && v.AcuerdoId != null, ct))
            return Respuestas.Validacion("numero", "El artículo ya tiene acuerdos numerados: su número no cambia.");
        if (numero != p.Numero && await db.PuntosSesion.AnyAsync(x => x.SesionId == sid && x.Id != pid && x.Numero == numero, ct))
            return Respuestas.Validacion("numero", "Ya hay un artículo con ese número.");
        p.Titulo = e.Titulo.Trim(); p.Descripcion = Limpio(e.Descripcion); p.Tipo = e.Tipo; p.Capitulo = e.Capitulo; p.Expositor = Limpio(e.Expositor);
        p.Deliberacion = Limpio(e.Deliberacion); p.Estado = e.Estado; p.Numero = numero;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> QuitarPunto(Guid sid, Guid pid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        if (ctx.Sesion.Estado is not (EstadoSesionOrgano.Programada or EstadoSesionOrgano.Convocada))
            return Conflicto("La sesión ya se inició: el punto no se elimina; márquelo como retirado o pospuesto.");
        var p = await db.PuntosSesion.FirstOrDefaultAsync(x => x.Id == pid && x.SesionId == sid, ct);
        if (p is null) return Respuestas.NoEncontrado("El punto");
        db.PuntosSesion.Remove(p);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    // ── Intervenciones ──

    private static async Task<IResult> AgregarIntervencion(Guid sid, Guid pid, SolicitudIntervencion i, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        if (!ctx.Redactable || ctx.Sesion.Estado is EstadoSesionOrgano.Programada or EstadoSesionOrgano.Convocada)
            return Conflicto("Las intervenciones se registran durante la sesión o al redactar el acta, antes de su aprobación.");
        if (!await db.PuntosSesion.AnyAsync(x => x.Id == pid && x.SesionId == sid, ct)) return Respuestas.NoEncontrado("El punto");
        var orden = (await db.IntervencionesPunto.Where(x => x.PuntoId == pid).MaxAsync(x => (int?)x.Orden, ct) ?? 0) + 1;
        var n = new IntervencionPunto { PuntoId = pid, Orden = orden, UsuarioId = i.UsuarioId, Orador = i.Orador.Trim(), Texto = i.Texto.Trim(), MarcaTiempo = Limpio(i.MarcaTiempo) };
        db.IntervencionesPunto.Add(n);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/acuerdos/sesiones/{sid}", new { n.Id });
    }

    private static async Task<(IntervencionPunto? I, IResult? Error)> IntervencionAsync(Guid sid, Guid iid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return (null, error);
        if (!ctx.Redactable) return (null, Conflicto("El acta ya fue aprobada: su contenido no se modifica."));
        var i = await (from x in db.IntervencionesPunto
                       join p in db.PuntosSesion on x.PuntoId equals p.Id
                       where x.Id == iid && p.SesionId == sid
                       select x).FirstOrDefaultAsync(ct);
        return i is null ? (null, Respuestas.NoEncontrado("La intervención")) : (i, null);
    }

    private static async Task<IResult> EditarIntervencion(Guid sid, Guid iid, SolicitudIntervencion e, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var (i, error) = await IntervencionAsync(sid, iid, http, db, acceso, ct);
        if (i is null) return error!;
        i.UsuarioId = e.UsuarioId; i.Orador = e.Orador.Trim(); i.Texto = e.Texto.Trim(); i.MarcaTiempo = Limpio(e.MarcaTiempo);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> QuitarIntervencion(Guid sid, Guid iid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var (i, error) = await IntervencionAsync(sid, iid, http, db, acceso, ct);
        if (i is null) return error!;
        db.IntervencionesPunto.Remove(i);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    // ── Expediente de la sesión ──

    private static async Task<IResult> VincularDocumento(Guid sid, SolicitudDocumentoSesion d, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        if (d.PuntoId is { } p && !await db.PuntosSesion.AnyAsync(x => x.Id == p && x.SesionId == sid, ct)) return Respuestas.Validacion("puntoId", "El punto no es de esta sesión.");
        if (await OrganosApi.VerificarDocumentoAsync(db, acceso, ctx.Ambito.UsuarioId, d.DocumentoId, ct) is { } err) return err;
        if (await db.DocumentosSesion.AnyAsync(x => x.SesionId == sid && x.DocumentoId == d.DocumentoId && x.Tipo == d.Tipo, ct))
            return Respuestas.Validacion("documentoId", "El documento ya está en el expediente de la sesión.");
        db.DocumentosSesion.Add(new DocumentoSesion { SesionId = sid, PuntoId = d.PuntoId, DocumentoId = d.DocumentoId, Tipo = d.Tipo, VinculadoPorId = ctx.Ambito.UsuarioId });
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DesvincularDocumento(Guid sid, Guid did, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        var x = await db.DocumentosSesion.FirstOrDefaultAsync(v => v.Id == did && v.SesionId == sid, ct);
        if (x is null) return Respuestas.NoEncontrado("El vínculo");
        if (x.Tipo is TipoDocumentoSesion.Acta or TipoDocumentoSesion.Convocatoria) return Conflicto("El acta y la convocatoria emitidas no se quitan del expediente.");
        db.DocumentosSesion.Remove(x);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    // ── Convocatoria ──

    private static async Task<IResult> Convocar(Guid sid, SolicitudConvocar c, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas,
        ServicioNotificaciones avisos, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        var (s, o) = (ctx.Sesion, ctx.Organo);
        if (s.Estado is not (EstadoSesionOrgano.Programada or EstadoSesionOrgano.Convocada)) return Conflicto("Solo se convoca una sesión que no ha iniciado.");
        var puntos = await actas.PuntosAsync(s.Id, ct);
        if (s.Tipo == TipoSesionOrgano.Extraordinaria && !puntos.Any(p => p.Capitulo >= 3 && p.Estado != EstadoPunto.Retirado))
            return Respuestas.Validacion("puntos", "La convocatoria a sesión extraordinaria debe llevar el orden del día con los asuntos por tratar (art. 52.2 LGAP).");
        var convocados = await (from m in db.MiembrosOrgano.AsNoTracking()
                                join u in db.Usuarios.AsNoTracking() on m.UsuarioId equals u.Id
                                where m.OrganoId == o.Id && m.Activo && u.Activo
                                orderby m.Orden, m.Rol, u.NombreCompleto
                                select new { u.Id, u.NombreCompleto, m.Cargo }).ToListAsync(ct);
        var invitados = await db.AsistentesSesion.AsNoTracking().Where(a => a.SesionId == s.Id && a.Tipo != TipoAsistente.Miembro).Select(a => new { a.UsuarioId, a.Nombre }).ToListAsync(ct);
        var usuario = await db.Usuarios.AsNoTracking().FirstAsync(u => u.Id == ctx.Ambito.UsuarioId, ct);
        var ahora = actas.Ahora();
        var codigo = await actas.CodigoVerificacionAsync(ct);
        var pdf = DocumentosActas.Convocatoria(await actas.MarcaAsync(ct), o.Nombre, o.Codigo, s, puntos,
            convocados.Select(x => x.NombreCompleto + (string.IsNullOrWhiteSpace(x.Cargo) ? "" : $", {x.Cargo}")).Concat(invitados.Select(i => i.Nombre + " (invitado)")).ToList(),
            usuario.NombreCompleto, ahora, Limpio(c.Mensaje), codigo, await actas.UrlVerificacionAsync(ct));
        var expediente = await actas.ExpedienteAsync(s, o, usuario.Id, ct);
        var tipo = s.Tipo == TipoSesionOrgano.Ordinaria ? "ordinaria" : "extraordinaria";
        var doc = await actas.GuardarPdfAsync(pdf, $"Convocatoria a la sesión {tipo} {o.Codigo}-{s.Numero}", "CNV",
            $"Convocatoria y orden del día de la sesión {tipo} {s.Numero} del {o.Nombre}.", $"convocatoria-{o.Codigo}-{s.Numero}.pdf", expediente, o.UnidadSecretariaId,
            usuario.Id, true, codigo, NivelesAcceso.Interno, ct);
        db.DocumentosSesion.Add(new DocumentoSesion { SesionId = s.Id, DocumentoId = doc.Id, Tipo = TipoDocumentoSesion.Convocatoria, VinculadoPorId = usuario.Id });
        var reconvocada = s.Estado == EstadoSesionOrgano.Convocada;
        s.Estado = EstadoSesionOrgano.Convocada; s.ConvocadaEn = ahora; s.ConvocadaPorId = usuario.Id;
        await db.SaveChangesAsync(ct);
        var destinatarios = convocados.Select(x => x.Id).Concat(invitados.Where(i => i.UsuarioId != null).Select(i => i.UsuarioId!.Value)).Distinct().ToList();
        var cuando = $"{s.Fecha:dd/MM/yyyy}{(s.HoraConvocada is { } h ? $" a las {h:HH\\:mm}" : "")}";
        var donde = s.Modalidad == ModalidadSesion.Virtual ? "de forma virtual" : $"en {s.Lugar}";
        await avisos.AUsuariosAsync(destinatarios, new Aviso("sesion.convocatoria", $"{(reconvocada ? "Convocatoria actualizada" : "Convocatoria")}: sesión {tipo} {o.Codigo}-{s.Numero}",
            $"{o.Nombre}: sesión {tipo} el {cuando}, {donde}.{(s.Modalidad != ModalidadSesion.Presencial && s.EnlaceVirtual is not null ? $" Enlace: {s.EnlaceVirtual}" : "")} " +
            "El orden del día y sus documentos están en la ficha de la sesión.", $"/acuerdos/sesiones/{s.Id}", ForzarCorreo: true), usuario.Id, ct);
        await BitacoraAsync(bitacora, "sesion.convocada", $"Se {(reconvocada ? "actualizó la convocatoria de" : "convocó")} la sesión {o.Codigo}-{s.Numero} ({destinatarios.Count} personas).", s, ct);
        var inicio = new DateTimeOffset(s.Fecha.ToDateTime(s.HoraConvocada ?? new TimeOnly(0, 0)), TimeSpan.FromHours(-6));
        return Results.Ok(new { documentoId = doc.Id, convocados = destinatarios.Count, advertencia = ReglasActas.AdvertenciaConvocatoria(s.Tipo, ahora, inicio, false) });
    }

    // ── Asistencia y quórum ──

    private static async Task<IResult> Asistencia(Guid sid, List<SolicitudAsistente> lista, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        if (!ctx.Redactable) return Conflicto("El acta ya fue aprobada: la asistencia no se modifica.");
        if (lista.Count > 200) return Respuestas.Validacion("asistentes", "Demasiados asistentes.");
        var miembros = await db.MiembrosOrgano.AsNoTracking().Where(m => m.OrganoId == ctx.Organo.Id).Select(m => new { m.UsuarioId, m.SinVoto, m.Rol }).ToListAsync(ct);
        for (var i = 0; i < lista.Count; i++)
        {
            var a = lista[i];
            if (string.IsNullOrWhiteSpace(a.Nombre)) return Respuestas.Validacion($"asistentes[{i}]", "Indique el nombre.");
            if (a.Tipo == TipoAsistente.Miembro && (a.UsuarioId is not { } u || miembros.All(m => m.UsuarioId != u)))
                return Respuestas.Validacion($"asistentes[{i}]", $"{a.Nombre} no es miembro del órgano: regístrelo como invitado o funcionario.");
            if (a.Tipo != TipoAsistente.Miembro && a.ConVoto) return Respuestas.Validacion($"asistentes[{i}]", "Solo los miembros votan.");
            if (a.Estado == EstadoAsistencia.AusenteJustificado && string.IsNullOrWhiteSpace(a.Justificacion))
                return Respuestas.Validacion($"asistentes[{i}]", $"Indique la justificación de la ausencia de {a.Nombre}.");
            if (a.HoraIngreso is { } hi && a.HoraSalida is { } hs && hs < hi) return Respuestas.Validacion($"asistentes[{i}]", $"La hora de salida de {a.Nombre} es anterior a la de ingreso.");
        }
        if (lista.Where(a => a.UsuarioId != null).GroupBy(a => a.UsuarioId).Any(g => g.Count() > 1)) return Respuestas.Validacion("asistentes", "Cada persona se registra una sola vez.");
        // Una vez tomados acuerdos, quien votó no puede desaparecer de la asistencia.
        var votaron = await (from v in db.VotosSesion join x in db.VotacionesSesion on v.VotacionId equals x.Id where x.SesionId == sid select v.UsuarioId).Distinct().ToListAsync(ct);
        var faltan = votaron.Where(u => !lista.Any(a => a.UsuarioId == u && a.Estado == EstadoAsistencia.Presente)).ToList();
        if (faltan.Count > 0) return Respuestas.Validacion("asistentes", "Quien ya votó en esta sesión debe seguir registrado como presente (registre su hora de salida si se retiró).");
        db.AsistentesSesion.RemoveRange(await db.AsistentesSesion.Where(a => a.SesionId == sid).ToListAsync(ct));
        var orden = 0;
        foreach (var a in lista)
            db.AsistentesSesion.Add(new AsistenteSesion
            {
                SesionId = sid, Orden = ++orden, UsuarioId = a.UsuarioId, Nombre = a.Nombre.Trim(), Cargo = Limpio(a.Cargo), Tipo = a.Tipo, Estado = a.Estado,
                Justificacion = a.Estado == EstadoAsistencia.Presente ? null : Limpio(a.Justificacion), Modalidad = a.Modalidad, Ubicacion = Limpio(a.Ubicacion),
                HoraIngreso = a.HoraIngreso, HoraSalida = a.HoraSalida, ConVoto = a.Tipo == TipoAsistente.Miembro && a.ConVoto,
            });
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Iniciar(Guid sid, SolicitudIniciar i, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        var (s, o) = (ctx.Sesion, ctx.Organo);
        if (s.Estado is not (EstadoSesionOrgano.Programada or EstadoSesionOrgano.Convocada)) return Conflicto("La sesión ya se inició o no está programada.");
        var integrantes = await actas.IntegrantesAsync(o, ct);
        if (integrantes == 0) return Conflicto("El órgano no tiene miembros con voto: regístrelos o indique sus integrantes.");
        var presentes = await actas.PresentesConVotoAsync(sid, ct);
        var requerido = ReglasActas.Quorum(integrantes, i.SegundaConvocatoria);
        if (i.SinQuorum)
        {
            s.Estado = EstadoSesionOrgano.SinQuorum; s.HoraInicio = i.Hora; s.QuorumRequerido = requerido; s.PresentesAlIniciar = presentes.Count; s.SegundaConvocatoria = i.SegundaConvocatoria;
            s.EstadoActa = EstadoActaSesion.EnRedaccion;
            await db.SaveChangesAsync(ct);
            await BitacoraAsync(bitacora, "sesion.sin_quorum", $"La sesión {o.Codigo}-{s.Numero} no se celebró por falta de quórum ({presentes.Count} de {requerido}).", s, ct, SeveridadEvento.Media);
            return Results.Ok(new { estado = s.Estado });
        }
        if (presentes.Count < requerido)
            return Conflicto($"No hay quórum: hay {presentes.Count} miembros con voto presentes y se requieren {requerido} de {integrantes} (art. 53 LGAP). " +
                (i.SegundaConvocatoria ? "Puede dejar constancia de que la sesión no se celebró." : $"En segunda convocatoria bastan {ReglasActas.Quorum(integrantes, true)}."));
        var inicio = new DateTimeOffset(s.Fecha.ToDateTime(s.HoraConvocada ?? i.Hora), TimeSpan.FromHours(-6));
        if (ReglasActas.ErrorInicio(ReglasActas.AdvertenciaConvocatoria(s.Tipo, s.ConvocadaEn, inicio, false), presentes.Count, integrantes, i.DispensaUnanime) is { } ei)
            return Conflicto(ei);
        var remotos = await db.AsistentesSesion.AsNoTracking()
            .Where(a => a.SesionId == sid && a.Estado == EstadoAsistencia.Presente && a.Modalidad == ModalidadSesion.Virtual && string.IsNullOrEmpty(a.Ubicacion))
            .Select(a => a.Nombre).ToListAsync(ct);
        if (remotos.Count > 0)
            return Respuestas.Validacion("asistencia", $"Indique desde dónde (cantón y provincia) se conecta: {string.Join(", ", remotos)}. Lo exige la NTN-006 para quien asiste por medios telemáticos.");
        s.Estado = EstadoSesionOrgano.EnCurso; s.HoraInicio = i.Hora; s.SegundaConvocatoria = i.SegundaConvocatoria; s.QuorumRequerido = requerido; s.PresentesAlIniciar = presentes.Count;
        s.PresidePorId ??= await db.MiembrosOrgano.AsNoTracking().Where(m => m.OrganoId == o.Id && m.Activo && m.Rol == RolOrgano.Presidencia).Select(m => (Guid?)m.UsuarioId).FirstOrDefaultAsync(ct);
        await db.SaveChangesAsync(ct);
        await BitacoraAsync(bitacora, "sesion.iniciada", $"Se inició la sesión {o.Codigo}-{s.Numero} a las {i.Hora:HH\\:mm} con {presentes.Count} de {integrantes} miembros con voto" +
            (i.DispensaUnanime ? ", con dispensa unánime de la convocatoria (art. 52.4 LGAP)." : "."), s, ct);
        return Results.Ok(new { estado = s.Estado, presentes = presentes.Count, requerido });
    }

    private static async Task<Dictionary<Guid, string>> NombresAsistentesAsync(SgdiDbContext db, Guid sid, CancellationToken ct)
        => (await db.AsistentesSesion.AsNoTracking().Where(a => a.SesionId == sid && a.UsuarioId != null).Select(a => new { a.UsuarioId, a.Nombre }).ToListAsync(ct))
            .GroupBy(a => a.UsuarioId!.Value).ToDictionary(g => g.Key, g => g.First().Nombre);

    // ── Votaciones ──

    private static async Task<IResult> Votar(Guid sid, SolicitudVotacion v, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas,
        ServicioAcuerdos acuerdos, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        var (s, o) = (ctx.Sesion, ctx.Organo);
        if (s.Estado != EstadoSesionOrgano.EnCurso) return Conflicto("Las votaciones se registran con la sesión en curso.");
        var punto = await db.PuntosSesion.FirstOrDefaultAsync(p => p.Id == v.PuntoId && p.SesionId == sid, ct);
        if (punto is null) return Respuestas.Validacion("puntoId", "Elija un punto del orden del día de esta sesión.");
        if (punto.Estado == EstadoPunto.Retirado) return Respuestas.Validacion("puntoId", "El punto fue retirado del orden del día.");
        if (v.Tipo == TipoVotacion.Urgencia) return Respuestas.Validacion("tipo", "La urgencia se vota al incluir el asunto en el orden del día.");
        var presentes = await actas.PresentesConVotoAsync(sid, ct);
        if (presentes.Count < s.QuorumRequerido)
            return Conflicto($"No hay quórum para votar: {presentes.Count} miembros con voto presentes de {s.QuorumRequerido} requeridos (art. 53 LGAP).");
        var votos = v.Votos ?? [];
        if (ReglasActas.ErrorVotos(presentes, votos.Select(x => (x.UsuarioId, x.Sentido, x.Razonamiento)).ToList()) is { } ev) return Respuestas.Validacion("votos", ev);
        var integrantes = await actas.IntegrantesAsync(o, ct);
        var mayoria = v.Tipo == TipoVotacion.Acuerdo || v.Tipo == TipoVotacion.Otro ? v.Mayoria : MayoriaRequerida.Absoluta;
        var comp = ReglasActas.Computar(votos.Select(x => new VotoComputo(x.UsuarioId, x.Sentido, x.UsuarioId == s.PresidePorId)).ToList(), mayoria, integrantes);
        var aprobada = comp.Resultado == ResultadoVotacion.Aprobada;
        var nombres = await NombresAsistentesAsync(db, sid, ct);
        var votacion = new VotacionSesion
        {
            SesionId = sid, PuntoId = punto.Id, Tipo = v.Tipo, Objeto = "", TextoPropuesto = Limpio(v.Texto), Mayoria = mayoria, Presentes = presentes.Count,
            AFavor = comp.AFavor, EnContra = comp.EnContra, Inhibidos = comp.Inhibidos, Resultado = comp.Resultado, VotoCalidad = comp.VotoCalidad, RegistradoPorId = ctx.Ambito.UsuarioId,
        };
        int firmes = 0, comunicados = 0;
        string? numeroAcuerdo = null;
        switch (v.Tipo)
        {
            case TipoVotacion.Acuerdo:
            {
                if (v.Acuerdo is not { } a) return Respuestas.Validacion("acuerdo", "Indique el acuerdo que se vota.");
                votacion.Objeto = a.Titulo.Trim();
                votacion.TextoPropuesto = a.Texto.Trim();
                var votosFirmeza = v.VotosFirmeza ?? comp.AFavor;
                if (v.Firmeza && aprobada && !ReglasActas.FirmezaValida(votosFirmeza, integrantes))
                    return Respuestas.Validacion("firmeza", $"La firmeza requiere el voto de dos tercios de la totalidad de los miembros: {ReglasActas.DosTercios(integrantes)} de {integrantes} (art. 56.2 LGAP).");
                if (!aprobada) break;
                var previos = await db.VotacionesSesion.CountAsync(x => x.PuntoId == punto.Id && x.AcuerdoId != null, ct);
                var numeroEnActa = await db.VotacionesSesion.CountAsync(x => x.SesionId == sid && x.AcuerdoId != null, ct) + 1;
                var contra = votos.Where(x => x.Sentido == SentidoVotoSesion.EnContra).Select(x => nombres.GetValueOrDefault(x.UsuarioId) ?? "—").ToList();
                var (acuerdo, campo, err) = await acuerdos.RegistrarAsync(new DatosAcuerdo(o.Id, s.Id, ReglasActas.ArticuloAcuerdo(punto.Numero, previos), a.Titulo, a.Texto, a.Considerandos,
                    a.Tipo, a.TemaId, comp.AFavor, comp.EnContra, contra.Count == 0 ? null : string.Join(", ", contra),
                    v.Firmeza ? AprobacionAcuerdo.Definitiva : AprobacionAcuerdo.Ordinaria, a.PlazoTipo, a.PlazoDias, a.FechaFija, a.NivelAcceso, a.ResponsableId, a.Corresponsables),
                    ctx.Ambito.UsuarioId, ct);
                if (acuerdo is null) return Respuestas.Validacion($"acuerdo.{campo}", err!);
                votacion.AcuerdoId = acuerdo.Id; votacion.NumeroEnActa = numeroEnActa; votacion.Firme = v.Firmeza; votacion.VotosFirmeza = v.Firmeza ? votosFirmeza : 0;
                numeroAcuerdo = acuerdo.Numero;
                punto.Estado = EstadoPunto.Conocido;
                // Los documentos del punto quedan como soporte del acuerdo.
                foreach (var d in await db.DocumentosSesion.AsNoTracking().Where(x => x.PuntoId == punto.Id && x.Tipo == TipoDocumentoSesion.Soporte).Select(x => x.DocumentoId).Distinct().ToListAsync(ct))
                    db.VinculosAcuerdo.Add(new VinculoAcuerdo { AcuerdoId = acuerdo.Id, DocumentoId = d, Relacion = RelacionVinculo.Soporte, VinculadoPorId = ctx.Ambito.UsuarioId });
                break;
            }
            case TipoVotacion.AprobacionActa:
            {
                var ids = v.Actas ?? [];
                if (ids.Count == 0) return Respuestas.Validacion("actas", "Elija las actas que se someten a aprobación.");
                var sesiones = await db.SesionesOrgano.Where(x => ids.Contains(x.Id)).OrderBy(x => x.Fecha).ThenBy(x => x.Consecutivo).ToListAsync(ct);
                if (sesiones.Count != ids.Count) return Respuestas.Validacion("actas", "Alguna de las sesiones no existe.");
                foreach (var x in sesiones)
                {
                    if (ReglasActas.ErrorAprobarActa(x, s) is { } ea) return Respuestas.Validacion("actas", ea);
                    // Art. 55 LGAP: el recurso de revisión se resuelve al conocerse el acta, antes de aprobarla.
                    var revision = await (from r in db.RecursosAcuerdo
                                          join ac in db.Acuerdos on r.AcuerdoId equals ac.Id
                                          where ac.SesionId == x.Id && r.Tipo == TipoRecurso.Revision && r.Resultado == null
                                          select ac.Numero).FirstOrDefaultAsync(ct);
                    if (revision is not null)
                        return Respuestas.Validacion("actas", $"Resuelva primero el recurso de revisión contra el acuerdo {revision}: se conoce al discutirse el acta (art. 55 LGAP).");
                    if (await db.ObservacionesActa.AnyAsync(ob => ob.SesionId == x.Id && ob.Estado == EstadoObservacion.Pendiente, ct))
                        return Respuestas.Validacion("actas", $"El acta de la sesión {x.Numero} tiene observaciones de miembros sin resolver.");
                }
                votacion.Objeto = $"Aprobación del acta de la{(sesiones.Count == 1 ? "" : "s")} sesi{(sesiones.Count == 1 ? "ón" : "ones")} {string.Join(", ", sesiones.Select(x => $"{(x.Tipo == TipoSesionOrgano.Ordinaria ? "ordinaria" : "extraordinaria")} {x.Numero}"))}";
                votacion.ActasAprobadas = string.Join(",", sesiones.Select(x => x.Numero));
                if (!aprobada) break;
                db.VotacionesSesion.Add(votacion);
                foreach (var x in votos)
                    db.VotosSesion.Add(new VotoSesion { VotacionId = votacion.Id, UsuarioId = x.UsuarioId, Nombre = nombres.GetValueOrDefault(x.UsuarioId) ?? "—", Sentido = x.Sentido, Razonamiento = Limpio(x.Razonamiento) });
                punto.Estado = EstadoPunto.Conocido;
                await db.SaveChangesAsync(ct);
                foreach (var x in sesiones)
                {
                    var (f, c) = await acuerdos.AprobarActaAsync(x, s.Id, ctx.Ambito.UsuarioId, $"en la sesión {s.Numero}", ct);
                    firmes += f; comunicados += c;
                    if (x.EstadoActa < EstadoActaSesion.Aprobada) x.EstadoActa = EstadoActaSesion.Aprobada;
                }
                await db.SaveChangesAsync(ct);
                // Aprobada el acta, se publica en el portal (si el órgano publica); un fallo no deshace la aprobación.
                var noPublicadas = new List<string>();
                foreach (var x in sesiones)
                    if (await actas.PublicarAlAprobarAsync(x, ctx.Ambito.UsuarioId, ct) is not null) noPublicadas.Add(x.Numero);
                await BitacoraAsync(bitacora, "sesion.votacion", $"{votacion.Objeto}: aprobada.", s, ct, SeveridadEvento.Media);
                return Results.Ok(new { votacion.Id, resultado = votacion.Resultado, firmes, comunicados, noPublicadas });
            }
            case TipoVotacion.OrdenDelDia:
                votacion.Objeto = Limpio(v.Objeto) ?? "Aprobación del orden del día";
                if (aprobada) punto.Estado = EstadoPunto.Conocido;
                break;
            default:
                if (string.IsNullOrWhiteSpace(v.Objeto)) return Respuestas.Validacion("objeto", "Indique qué se somete a votación.");
                votacion.Objeto = v.Objeto.Trim();
                break;
        }
        db.VotacionesSesion.Add(votacion);
        foreach (var x in votos)
            db.VotosSesion.Add(new VotoSesion { VotacionId = votacion.Id, UsuarioId = x.UsuarioId, Nombre = nombres.GetValueOrDefault(x.UsuarioId) ?? "—", Sentido = x.Sentido, Razonamiento = Limpio(x.Razonamiento) });
        await db.SaveChangesAsync(ct);
        await BitacoraAsync(bitacora, "sesion.votacion", $"Sesión {s.Numero}: «{votacion.Objeto}» {(aprobada ? "aprobada" : "rechazada")} ({comp.AFavor} a favor, {comp.EnContra} en contra" +
            $"{(comp.VotoCalidad ? ", voto de calidad" : "")}){(numeroAcuerdo is null ? "" : $"; acuerdo {numeroAcuerdo}{(votacion.Firme ? " firme" : "")}")}.", s, ct);
        return Results.Ok(new { votacion.Id, resultado = votacion.Resultado, votoCalidad = votacion.VotoCalidad, acuerdoId = votacion.AcuerdoId, acuerdoNumero = numeroAcuerdo,
            numeroEnActa = votacion.NumeroEnActa, firme = votacion.Firme });
    }

    /// <summary>
    /// Anula una votación mal registrada durante la sesión. Si generó un acuerdo, el acuerdo se elimina solo si todavía no se
    /// comunicó ni tiene recursos, relaciones o versiones: después, las correcciones siguen el trámite del acuerdo.
    /// </summary>
    private static async Task<IResult> AnularVotacion(Guid sid, Guid vid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        if (ctx.Sesion.Estado != EstadoSesionOrgano.EnCurso) return Conflicto("Solo se anula una votación con la sesión en curso.");
        var v = await db.VotacionesSesion.FirstOrDefaultAsync(x => x.Id == vid && x.SesionId == sid, ct);
        if (v is null) return Respuestas.NoEncontrado("La votación");
        if (v.Tipo is TipoVotacion.AprobacionActa or TipoVotacion.Urgencia) return Conflicto("Esta votación ya produjo efectos (firmeza o inclusión de un asunto): no se anula.");
        string? numero = null;
        if (v.AcuerdoId is { } aid)
        {
            var a = await db.Acuerdos.FirstOrDefaultAsync(x => x.Id == aid, ct);
            if (a is not null)
            {
                if (a.ComunicadoEn is not null || a.Version > 1 || await db.RecursosAcuerdo.AnyAsync(r => r.AcuerdoId == aid, ct)
                    || await db.RelacionesAcuerdo.AnyAsync(r => r.AcuerdoId == aid || r.AnteriorId == aid, ct))
                    return Conflicto($"El acuerdo {a.Numero} ya se comunicó o tiene trámites: corríjalo desde su ficha.");
                numero = a.Numero;
                db.Acuerdos.Remove(a);
            }
        }
        // Los acuerdos posteriores del acta conservan su número; la numeración del acta se recalcula.
        db.VotacionesSesion.Remove(v);
        await db.SaveChangesAsync(ct);
        var restantes = await db.VotacionesSesion.Where(x => x.SesionId == sid && x.AcuerdoId != null).OrderBy(x => x.CreadoEn).ToListAsync(ct);
        for (var i = 0; i < restantes.Count; i++) restantes[i].NumeroEnActa = i + 1;
        await db.SaveChangesAsync(ct);
        await BitacoraAsync(bitacora, "sesion.votacion_anulada", $"Se anuló la votación «{v.Objeto}» de la sesión {ctx.Sesion.Numero}{(numero is null ? "" : $" y el registro del acuerdo {numero}")}.",
            ctx.Sesion, ct, SeveridadEvento.Alta);
        return Results.NoContent();
    }

    private static async Task<IResult> Finalizar(Guid sid, SolicitudHora h, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        var s = ctx.Sesion;
        if (s.Estado != EstadoSesionOrgano.EnCurso) return Conflicto("La sesión no está en curso.");
        if (s.HoraInicio is { } ini && h.Hora < ini) return Respuestas.Validacion("hora", "La hora de cierre es anterior a la de inicio.");
        foreach (var p in await db.PuntosSesion.Where(x => x.SesionId == sid && x.Estado == EstadoPunto.Pendiente).ToListAsync(ct))
            if (p.Tipo is not (TipoPuntoSesion.AprobacionOrdenDelDia or TipoPuntoSesion.AprobacionActas) && !await db.VotacionesSesion.AnyAsync(x => x.PuntoId == p.Id, ct) && string.IsNullOrWhiteSpace(p.Deliberacion)) p.Estado = EstadoPunto.Pospuesto;
            else p.Estado = EstadoPunto.Conocido;
        s.Estado = EstadoSesionOrgano.Finalizada; s.HoraFin = h.Hora; s.EstadoActa = EstadoActaSesion.EnRedaccion;
        await db.SaveChangesAsync(ct);
        await BitacoraAsync(bitacora, "sesion.finalizada", $"Se levantó la sesión {s.Numero} a las {h.Hora:HH\\:mm}.", s, ct);
        return Results.NoContent();
    }

    // ── Acta ──

    private static async Task<IResult> ActaPdf(Guid sid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, false, http, db, acceso, ct);
        if (ctx is null) return error!;
        var s = ctx.Sesion;
        if (s.Estado is EstadoSesionOrgano.Programada or EstadoSesionOrgano.Convocada or EstadoSesionOrgano.Cancelada)
            return Conflicto("El acta se redacta una vez iniciada la sesión.");
        var (pdf, errorPdf) = await actas.PdfActaAsync(s, ctx.EstadoActa < EstadoActaSesion.Aprobada, ct);
        if (pdf is null) return Conflicto(errorPdf!);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "acta.descarga", Descripcion: $"Descarga del {(ctx.EstadoActa < EstadoActaSesion.Aprobada ? "borrador del " : "")}acta {ctx.Organo.Codigo}-{s.Numero}.",
            EntidadTipo: "SesionOrgano", EntidadId: s.Id.ToString()), ct);
        return Results.File(pdf, "application/pdf", $"acta-{ctx.Organo.Codigo}-{s.Numero}.pdf");
    }

    private static async Task<IResult> Circular(Guid sid, SolicitudCircular c, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioNotificaciones avisos,
        IRegistroBitacora bitacora, Infraestructura.Oficina.ServicioOficina oficina, TimeProvider reloj, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        var s = ctx.Sesion;
        if (ctx.EstadoActa is not (EstadoActaSesion.EnRedaccion or EstadoActaSesion.EnRevision)) return Conflicto("Solo se circula el borrador de un acta en redacción.");
        // Lo último que se escribió en el editor entra en el borrador que se circula.
        if (await ActaWordApi.AsegurarGuardadoAsync(s, db, oficina, reloj, ct) is { } sinGuardar) return Conflicto(sinGuardar);
        s.EstadoActa = EstadoActaSesion.EnRevision; s.ActaCirculadaEn = DateTimeOffset.UtcNow; s.ObservacionesHasta = c.Hasta;
        await db.SaveChangesAsync(ct);
        var miembros = await MiembrosAvisoAsync(db, s.OrganoId, ct);
        await avisos.AUsuariosAsync(miembros, new Aviso("acta.borrador", $"Borrador del acta {ctx.Organo.Codigo}-{s.Numero} para revisión",
            $"Revise el borrador del acta de la sesión del {s.Fecha:dd/MM/yyyy}{(c.Hasta is { } h ? $" y envíe sus observaciones a más tardar el {h:dd/MM/yyyy}" : " y envíe sus observaciones")} antes de su aprobación.",
            $"/acuerdos/sesiones/{s.Id}?pestana=acta", ForzarCorreo: true), ctx.Ambito.UsuarioId, ct);
        await BitacoraAsync(bitacora, "acta.circulada", $"Se circuló el borrador del acta {s.Numero} a {miembros.Count} miembros.", s, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Observar(Guid sid, SolicitudObservacion o, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioNotificaciones avisos,
        CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, false, http, db, acceso, ct);
        if (ctx is null) return error!;
        if (!ctx.Miembro) return Respuestas.Error("Solo los miembros del órgano hacen observaciones al acta.", 403);
        if (ctx.EstadoActa is not (EstadoActaSesion.EnRedaccion or EstadoActaSesion.EnRevision)) return Conflicto("El acta ya no recibe observaciones.");
        var x = new ObservacionActa { SesionId = sid, UsuarioId = ctx.Ambito.UsuarioId, Texto = o.Texto.Trim() };
        db.ObservacionesActa.Add(x);
        await db.SaveChangesAsync(ct);
        await avisos.AUsuariosAsync(await AmbitoAcuerdos.SecretariaDeAsync(db, ctx.Organo.Id, ct), new Aviso("acta.observacion",
            $"Observación al acta {ctx.Organo.Codigo}-{ctx.Sesion.Numero}", x.Texto.Length > 300 ? x.Texto[..300] + "…" : x.Texto, $"/acuerdos/sesiones/{sid}?pestana=acta"), ctx.Ambito.UsuarioId, ct);
        return Results.Created($"/api/acuerdos/sesiones/{sid}", new { x.Id });
    }

    private static async Task<IResult> ResolverObservacion(Guid sid, Guid oid, SolicitudResolverObservacion r, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ServicioNotificaciones avisos, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        var x = await db.ObservacionesActa.FirstOrDefaultAsync(o => o.Id == oid && o.SesionId == sid, ct);
        if (x is null) return Respuestas.NoEncontrado("La observación");
        if (x.Estado != EstadoObservacion.Pendiente) return Conflicto("La observación ya se resolvió.");
        if (!r.Incorporada && string.IsNullOrWhiteSpace(r.Respuesta)) return Respuestas.Validacion("respuesta", "Explique por qué no se incorpora.");
        x.Estado = r.Incorporada ? EstadoObservacion.Incorporada : EstadoObservacion.Rechazada; x.Respuesta = Limpio(r.Respuesta);
        x.ResueltoPorId = ctx.Ambito.UsuarioId; x.ResueltoEn = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await avisos.AUsuariosAsync([x.UsuarioId], new Aviso("acta.observacion_resuelta", $"Su observación al acta {ctx.Organo.Codigo}-{ctx.Sesion.Numero}",
            r.Incorporada ? "Se incorporó al acta." : $"No se incorporó: {x.Respuesta}", $"/acuerdos/sesiones/{sid}?pestana=acta"), ctx.Ambito.UsuarioId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Nota(Guid sid, SolicitudNota n, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        if (ctx.EstadoActa >= EstadoActaSesion.Firmada) return Conflicto("El acta ya está firmada.");
        ctx.Sesion.NotaCorreccion = Limpio(n.Nota);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { reemitir = ctx.Sesion.ActaDocumentoId is not null && ctx.EstadoActa == EstadoActaSesion.Aprobada });
    }

    /// <summary>
    /// Emite el acta aprobada como documento del expediente de la sesión, sin marca de borrador, para que la firmen digitalmente
    /// la Presidencia, los disidentes y, si corresponde, la Secretaría. Al completarse las firmas se asienta en el libro.
    /// </summary>
    private static async Task<IResult> Emitir(Guid sid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas, ServicioNotificaciones avisos,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        var (s, o) = (ctx.Sesion, ctx.Organo);
        if (ctx.EstadoActa != EstadoActaSesion.Aprobada) return Conflicto(ctx.EstadoActa < EstadoActaSesion.Aprobada
            ? "El acta se emite para firma una vez aprobada por el órgano en una sesión posterior (art. 56.2 LGAP)." : "El acta ya está firmada.");
        if (s.Estado is EstadoSesionOrgano.Programada or EstadoSesionOrgano.Convocada or EstadoSesionOrgano.Cancelada) return Conflicto("La sesión no se celebró.");
        if (s.ActaDocumentoId is { } previo)
        {
            var firmantesPrevios = await actas.FirmantesAsync(s, o, ct);
            if (firmantesPrevios.Any(f => f.Firmo) && await db.DocumentosSesion.AnyAsync(x => x.SesionId == sid && x.DocumentoId == previo && x.Tipo == TipoDocumentoSesion.Acta, ct))
                return Conflicto("El acta emitida ya tiene firmas: no se vuelve a emitir. Las correcciones se hacen constar en una nota en el acta siguiente.");
        }
        var (pdf, errorPdf) = await actas.PdfActaAsync(s, false, ct);
        if (pdf is null) return Conflicto(errorPdf!);
        var expediente = await actas.ExpedienteAsync(s, o, ctx.Ambito.UsuarioId, ct);
        var tipo = s.Tipo == TipoSesionOrgano.Ordinaria ? "ordinaria" : "extraordinaria";
        var doc = await actas.GuardarPdfAsync(pdf, $"Acta de la sesión {tipo} {o.Codigo}-{s.Numero}", "ACT", $"Acta de la sesión {tipo} {s.Numero} del {o.Nombre}, del {s.Fecha:dd/MM/yyyy}.",
            $"acta-{o.Codigo}-{s.Numero}.pdf", expediente, o.UnidadSecretariaId, ctx.Ambito.UsuarioId, false, null, NivelesAcceso.Interno, ct);
        s.ActaDocumentoId = doc.Id;
        db.DocumentosSesion.Add(new DocumentoSesion { SesionId = s.Id, DocumentoId = doc.Id, Tipo = TipoDocumentoSesion.Acta, VinculadoPorId = ctx.Ambito.UsuarioId });
        foreach (var aid in await db.Acuerdos.AsNoTracking().Where(a => a.SesionId == s.Id).Select(a => a.Id).ToListAsync(ct))
            db.VinculosAcuerdo.Add(new VinculoAcuerdo { AcuerdoId = aid, DocumentoId = doc.Id, Relacion = RelacionVinculo.Acta, VinculadoPorId = ctx.Ambito.UsuarioId });
        await db.SaveChangesAsync(ct);
        var firmantes = await actas.FirmantesAsync(s, o, ct);
        await avisos.AUsuariosAsync(firmantes.Select(f => f.UsuarioId), new Aviso("acta.firma", $"Acta {o.Codigo}-{s.Numero} para su firma digital",
            $"El acta de la sesión {tipo} del {s.Fecha:dd/MM/yyyy} fue aprobada. Fírmela digitalmente desde el documento.", $"/documentos/{doc.Id}", ForzarCorreo: true), null, ct);
        await BitacoraAsync(bitacora, "acta.emitida", $"Se emitió para firma el acta {o.Codigo}-{s.Numero} (documento {doc.Codigo}); firmantes: {string.Join(", ", firmantes.Select(f => $"{f.Nombre} ({f.Calidad})"))}.",
            s, ct, SeveridadEvento.Media);
        return Results.Ok(new { documentoId = doc.Id, doc.Codigo, firmantes });
    }

    private static async Task<IResult> RevisarFirmas(Guid sid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, false, http, db, acceso, ct);
        if (ctx is null) return error!;
        var mensaje = await actas.RevisarFirmasAsync(ctx.Sesion, ctx.Ambito.UsuarioId, ct);
        var firmantes = ctx.Sesion.ActaDocumentoId is null ? new List<FirmanteEstado>() : await actas.FirmantesAsync(ctx.Sesion, ctx.Organo, ct);
        return Results.Ok(new { mensaje, estadoActa = ReglasActas.EstadoEfectivo(ctx.Sesion.EstadoActa, ctx.Sesion.ActaAprobada), firmantes });
    }

    private static async Task<IResult> Asentar(Guid sid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas, CancellationToken ct)
    {
        var (ctx, error) = await CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        return await actas.AsentarAsync(ctx.Sesion, ctx.Ambito.UsuarioId, ct) is { } motivo ? Conflicto(motivo) : Results.Ok(new { ctx.Sesion.Asiento });
    }
}
