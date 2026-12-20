using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>Registro, seguimiento y cierre de los acuerdos de los órganos colegiados.</summary>
public static class AcuerdosApi
{
    public sealed record SolicitudAcuerdo(
        [Required] Guid OrganoId, [Required] Guid SesionId, [Required, MaxLength(20)] string Articulo, [Required, MaxLength(200)] string Titulo,
        [Required, MaxLength(20000)] string Texto, [MaxLength(20000)] string? Considerandos, TipoAcuerdo Tipo, Guid? TemaId,
        [Range(0, 999)] int? VotosFavor, [Range(0, 999)] int? VotosContra, [MaxLength(500)] string? VotantesContra, AprobacionAcuerdo Aprobacion,
        PlazoAcuerdo PlazoTipo, int? PlazoDias, DateOnly? FechaFija, [Required, MaxLength(10)] string NivelAcceso, Guid? ResponsableId, List<Guid>? Corresponsables);

    public sealed record SolicitudEdicion(
        [Required, MaxLength(200)] string Titulo, [Required, MaxLength(20000)] string Texto, [MaxLength(20000)] string? Considerandos, Guid? TemaId,
        [Range(0, 999)] int? VotosFavor, [Range(0, 999)] int? VotosContra, [MaxLength(500)] string? VotantesContra,
        PlazoAcuerdo PlazoTipo, int? PlazoDias, DateOnly? FechaFija, [Required, MaxLength(10)] string NivelAcceso);

    public sealed record SolicitudAsignacion([Required] Guid UsuarioId, bool Principal);
    public sealed record SolicitudVinculo([Required] Guid DocumentoId, RelacionVinculo Relacion);
    public sealed record SolicitudComunicar([MaxLength(1000)] string? Excepcion);
    public sealed record SolicitudAvance([Range(0, 100)] int Porcentaje, [MaxLength(2000)] string? Comentario, Guid? DocumentoId, bool Finalizar);
    public sealed record SolicitudSuspension([MaxLength(1000)] string? Motivo);

    public sealed record SolicitudReactivacion([MaxLength(1000)] string? Nota);

    public sealed record SolicitudValidacion(bool Aprobado, [MaxLength(1000)] string? Motivo);
    public sealed record SolicitudProrroga(DateOnly Fecha, [MaxLength(1000)] string? Motivo);
    public sealed record SolicitudResolverProrroga(bool Aprobada, [MaxLength(1000)] string? Motivo);
    public sealed record SolicitudRecordatorio([Required, MinLength(1), MaxLength(200)] List<Guid> Acuerdos, [MaxLength(2000)] string? Mensaje, bool CopiaJefatura);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api").WithTags("Acuerdos");
        g.MapGet("/acuerdos", Listar).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/acuerdos", Registrar).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapGet("/acuerdos/permisos", PermisosPantalla).RequierePermiso(Permisos.AcuerdosVer);
        g.MapGet("/acuerdos/{id:guid}", Ficha).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPut("/acuerdos/{id:guid}", Editar).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapPost("/acuerdos/{id:guid}/asignaciones", Asignar).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapDelete("/acuerdos/{id:guid}/asignaciones/{aid:guid}", QuitarAsignacion).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapPost("/acuerdos/{id:guid}/vinculos", Vincular).RequierePermiso(Permisos.AcuerdosVer);
        g.MapDelete("/acuerdos/{id:guid}/vinculos/{vid:guid}", Desvincular).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapPost("/acuerdos/{id:guid}/comunicar", Comunicar).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapPost("/acuerdos/{id:guid}/acuse", Acuse).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/acuerdos/{id:guid}/avances", Avance).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/acuerdos/{id:guid}/suspension", Suspender).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapPost("/acuerdos/{id:guid}/reactivacion", Reactivar).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapPost("/acuerdos/{id:guid}/validacion", Validar).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapPost("/acuerdos/{id:guid}/prorrogas", PedirProrroga).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/acuerdos/{id:guid}/prorrogas/{pid:guid}/resolver", ResolverProrroga).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapPost("/acuerdos/recordatorios", Recordar).RequierePermiso(Permisos.AcuerdosVer);
        g.MapGet("/mis-acuerdos", MisAcuerdos).RequierePermiso(Permisos.AcuerdosVer);
    }

    /// <summary>Revisión periódica (avisos de vencimiento, escalamiento y resumen semanal), llamada desde el ciclo de alertas.</summary>
    public static Task<int> RevisarAsync(IServiceProvider sp, CancellationToken ct) => sp.GetRequiredService<ServicioAcuerdos>().RevisarAsync(ct);

    /// <summary>Lo que la persona puede hacer en la pantalla de acuerdos (pestañas y botones), sin depender de la vista que abra primero.</summary>
    internal static object Puede(AmbitoAcuerdos amb) => new
    {
        registrar = amb.Admin || amb.OrganosSecretaria.Count > 0 && amb.Registra,
        administrar = amb.Admin,
        recordar = amb.Admin || amb.Registra && amb.OrganosSecretaria.Count > 0 || amb.Superior,
        ordenDelDia = amb.Total || amb.OrganosSecretaria.Count > 0,
    };

    private static async Task<IResult> PermisosPantalla(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct) =>
        Results.Ok(Puede(await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct)));

    internal sealed record Fila(Guid Id, string Numero, Guid OrganoId, string Organo, string Sesion, DateOnly FechaSesion, string Articulo, string Titulo, TipoAcuerdo Tipo,
        string? Tema, EstadoAcuerdo Estado, bool Firme, int Avance, DateOnly? VenceEn, DateOnly? VenceOriginal, string NivelAcceso, int Recordatorios,
        DateTimeOffset? ComunicadoEn, DateTimeOffset? CumplidoEn, string? Responsable, Guid? ResponsableId, string? Unidad, Guid? UnidadId,
        bool Atrasado, int DiasAtraso, string? Semaforo, bool Acusado);

    internal static async Task<List<Fila>> FilasAsync(IQueryable<Acuerdo> q, SgdiDbContext db, DateOnly hoy, IReadOnlyCollection<Feriado> feriados, CancellationToken ct)
    {
        var lista = await (from a in q.AsNoTracking()
                           join o in db.OrganosColegiados.AsNoTracking() on a.OrganoId equals o.Id
                           join s in db.SesionesOrgano.AsNoTracking() on a.SesionId equals s.Id
                           orderby s.Fecha descending, a.Numero
                           select new
                           {
                               a, organo = o.Codigo, sesion = s.Numero, s.Fecha,
                               tema = db.TemasAcuerdo.Where(t => t.Id == a.TemaId).Select(t => t.Nombre).FirstOrDefault(),
                           }).Take(2000).ToListAsync(ct);
        var ids = lista.Select(x => x.a.Id).ToList();
        var principales = await (from x in db.AsignacionesAcuerdo.AsNoTracking()
                                 join u in db.Usuarios.AsNoTracking() on x.UsuarioId equals u.Id
                                 where ids.Contains(x.AcuerdoId) && x.Activa
                                 orderby x.Principal descending
                                 select new { x.AcuerdoId, x.UsuarioId, u.NombreCompleto, x.UnidadId, x.AcuseEn, unidad = db.Unidades.Where(n => n.Id == x.UnidadId).Select(n => n.Nombre).FirstOrDefault() })
            .ToListAsync(ct);
        var porAcuerdo = principales.GroupBy(p => p.AcuerdoId).ToDictionary(p => p.Key, p => p.First());
        return lista.Select(x =>
        {
            var p = porAcuerdo.GetValueOrDefault(x.a.Id);
            return new Fila(x.a.Id, x.a.Numero, x.a.OrganoId, x.organo, x.sesion, x.Fecha, x.a.Articulo, x.a.Titulo, x.a.Tipo, x.tema, x.a.Estado, x.a.Firme, x.a.Avance,
                x.a.VenceEn, x.a.VenceOriginal, x.a.NivelAcceso, x.a.Recordatorios, x.a.ComunicadoEn, x.a.CumplidoEn, p?.NombreCompleto, p?.UsuarioId, p?.unidad, p?.UnidadId,
                ReglasAcuerdo.Atrasado(x.a.Estado, x.a.VenceEn, hoy), ReglasAcuerdo.DiasAtraso(x.a.Estado, x.a.VenceEn, hoy, feriados),
                ReglasAcuerdo.Semaforo(x.a.Estado, x.a.VenceEn, hoy, feriados), p?.AcuseEn is not null);
        }).ToList();
    }

    private static async Task<IResult> Listar(Guid? organo, Guid? sesion, Guid? responsable, Guid? unidad, Guid? tema, EstadoAcuerdo? estado, bool? atrasado, string? q,
        HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioAcuerdos servicio, CancellationToken ct)
    {
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        var consulta = amb.Filtrar(db.Acuerdos, db);
        if (organo is { } o) consulta = consulta.Where(a => a.OrganoId == o);
        if (sesion is { } s) consulta = consulta.Where(a => a.SesionId == s);
        if (tema is { } t) consulta = consulta.Where(a => a.TemaId == t);
        if (estado is { } e) consulta = consulta.Where(a => a.Estado == e);
        if (responsable is { } r) consulta = consulta.Where(a => db.AsignacionesAcuerdo.Any(x => x.AcuerdoId == a.Id && x.Activa && x.UsuarioId == r));
        if (unidad is { } u) consulta = consulta.Where(a => db.AsignacionesAcuerdo.Any(x => x.AcuerdoId == a.Id && x.Activa && x.UnidadId == u));
        if (!string.IsNullOrWhiteSpace(q))
        {
            var texto = q.Trim().ToLower();
            consulta = consulta.Where(a => a.Numero.ToLower().Contains(texto) || a.Titulo.ToLower().Contains(texto) || a.Texto.ToLower().Contains(texto));
        }
        var hoy = await servicio.HoyAsync(ct);
        if (atrasado == true) consulta = consulta.Where(a => ReglasAcuerdo.Activos.Contains(a.Estado) && a.VenceEn < hoy);
        var filas = await FilasAsync(consulta, db, hoy, await servicio.FeriadosAsync(ct), ct);
        return Results.Ok(new
        {
            filas, hoy,
            puede = Puede(amb),
        });
    }

    private static async Task<IResult> MisAcuerdos(HttpContext http, SgdiDbContext db, ServicioAcuerdos servicio, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var q = db.Acuerdos.Where(a => a.ComunicadoEn != null && a.Estado != EstadoAcuerdo.Cumplido && a.Estado != EstadoAcuerdo.Archivado
            && db.AsignacionesAcuerdo.Any(x => x.AcuerdoId == a.Id && x.Activa && x.UsuarioId == yo));
        var hoy = await servicio.HoyAsync(ct);
        var filas = await FilasAsync(q, db, hoy, await servicio.FeriadosAsync(ct), ct);
        return Results.Ok(filas.OrderByDescending(f => f.Atrasado).ThenBy(f => f.VenceEn ?? DateOnly.MaxValue));
    }

    private static async Task<IResult> Registrar(SolicitudAcuerdo s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioAcuerdos servicio, CancellationToken ct)
    {
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        if (!amb.EsSecretaria(s.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano registra sus acuerdos.", 403);
        var (a, campo, error) = await servicio.RegistrarAsync(new DatosAcuerdo(s.OrganoId, s.SesionId, s.Articulo, s.Titulo, s.Texto, s.Considerandos, s.Tipo, s.TemaId,
            s.VotosFavor, s.VotosContra, s.VotantesContra, s.Aprobacion, s.PlazoTipo, s.PlazoDias, s.FechaFija, s.NivelAcceso, s.ResponsableId, s.Corresponsables), amb.UsuarioId, ct);
        if (a is null) return Respuestas.Validacion(campo!, error!);
        return Results.Created($"/api/acuerdos/{a.Id}", new { a.Id, a.Numero, a.Estado });
    }

    /// <summary>Carga el acuerdo si la persona lo ve; si no, responde como no encontrado (y lo registra).</summary>
    internal static async Task<(Acuerdo? Acuerdo, AmbitoAcuerdos Ambito, IResult? Error)> CargarAsync(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, CancellationToken ct, bool seguimiento = false)
    {
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        var q = seguimiento ? db.Acuerdos : db.Acuerdos.AsNoTracking();
        var a = await amb.Filtrar(q, db).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return (null, amb, await Documentos.NoVisibleAsync(bitacora, "Acuerdo", id, ct));
        // Confidenciales: solo miembros, asignados, administración y auditoría (la jefatura ya queda fuera en el filtro).
        return (a, amb, null);
    }

    private static async Task<IResult> Ficha(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, ServicioAcuerdos servicio,
        CancellationToken ct)
    {
        var (a, amb, error) = await CargarAsync(id, http, db, acceso, bitacora, ct);
        if (a is null) return error!;
        var organo = await db.OrganosColegiados.AsNoTracking().FirstAsync(o => o.Id == a.OrganoId, ct);
        var sesion = await db.SesionesOrgano.AsNoTracking().FirstAsync(s => s.Id == a.SesionId, ct);
        var nombres = db.Usuarios.AsNoTracking();
        var asignaciones = await (from x in db.AsignacionesAcuerdo.AsNoTracking()
                                  join u in nombres on x.UsuarioId equals u.Id
                                  where x.AcuerdoId == id && x.Activa
                                  orderby x.Principal descending, u.NombreCompleto
                                  select new { x.Id, x.UsuarioId, nombre = u.NombreCompleto, x.UnidadId, unidad = db.Unidades.Where(n => n.Id == x.UnidadId).Select(n => n.Nombre).FirstOrDefault(),
                                      x.Principal, x.NotificadoEn, x.AcuseEn }).ToListAsync(ct);
        var sol = await acceso.SolicitanteAsync(amb.UsuarioId, ct);
        var visibles = ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Select(d => d.Id);
        var vinculos = await (from v in db.VinculosAcuerdo.AsNoTracking()
                              join d in db.Documentos.AsNoTracking() on v.DocumentoId equals d.Id
                              where v.AcuerdoId == id
                              orderby v.CreadoEn
                              select new { v.Id, v.DocumentoId, v.Relacion, d.Codigo, titulo = visibles.Contains(d.Id) ? d.Titulo : null, puedeVer = visibles.Contains(d.Id), v.CreadoEn })
            .ToListAsync(ct);
        var avances = await (from x in db.AvancesAcuerdo.AsNoTracking() join u in nombres on x.UsuarioId equals u.Id where x.AcuerdoId == id orderby x.CreadoEn
                             select new { x.Id, x.Porcentaje, x.Comentario, x.DocumentoId, x.Tipo, x.CreadoEn, persona = u.NombreCompleto }).ToListAsync(ct);
        var prorrogas = await (from x in db.ProrrogasAcuerdo.AsNoTracking() join u in nombres on x.SolicitanteId equals u.Id where x.AcuerdoId == id orderby x.CreadoEn
                               select new { x.Id, x.FechaActual, x.FechaPropuesta, x.Motivo, x.Estado, x.ResueltoEn, x.MotivoResolucion, x.CreadoEn, persona = u.NombreCompleto }).ToListAsync(ct);
        var validaciones = await (from x in db.ValidacionesAcuerdo.AsNoTracking() join u in nombres on x.UsuarioId equals u.Id where x.AcuerdoId == id orderby x.CreadoEn
                                  select new { x.Id, x.Resultado, x.Motivo, x.CreadoEn, persona = u.NombreCompleto }).ToListAsync(ct);
        var recordatorios = await (from x in db.RecordatoriosAcuerdo.AsNoTracking() join u in nombres on x.DestinatarioId equals u.Id where x.AcuerdoId == id orderby x.CreadoEn
                                   select new { x.Id, x.Tipo, x.Mensaje, x.CopiaJefatura, x.CreadoEn, destinatario = u.NombreCompleto }).ToListAsync(ct);
        var entidad = id.ToString();
        var suspensiones = await db.Bitacora.AsNoTracking()
            .Where(b => b.EntidadTipo == "Acuerdo" && b.EntidadId == entidad
                && (b.Accion == "acuerdo.suspendido" || b.Accion == "acuerdo.reactivado" || b.Accion == "acuerdo.informe_presentado" || b.Accion == "acuerdo.informe_revisado"))
            .OrderBy(b => b.Fecha)
            .Select(b => new { b.Id, b.Accion, b.Descripcion, b.Fecha, persona = db.Usuarios.Where(u => u.Id == b.UsuarioId).Select(u => u.NombreCompleto).FirstOrDefault() ?? b.Usuario })
            .ToListAsync(ct);
        var recursos = await db.RecursosAcuerdo.AsNoTracking().Where(x => x.AcuerdoId == id).OrderBy(x => x.Fecha).ThenBy(x => x.CreadoEn)
            .Select(x => new
            {
                x.Id, x.Tipo, x.Fecha, x.Recurrente, x.Detalle, x.DocumentoId, x.SuspendeEjecucion, x.Resultado, x.Resolucion, x.ResolucionDocumentoId, x.ResueltoEn, x.CreadoEn,
                persona = db.Usuarios.Where(u => u.Id == x.RegistradoPorId).Select(u => u.NombreCompleto).FirstOrDefault(),
            }).ToListAsync(ct);
        var visiblesAcuerdos = amb.Filtrar(db.Acuerdos.AsNoTracking(), db).Select(x => x.Id);
        var afecta = await (from x in db.RelacionesAcuerdo.AsNoTracking() join o in db.Acuerdos.AsNoTracking() on x.AnteriorId equals o.Id where x.AcuerdoId == id
                            select new { x.Id, x.Tipo, x.Nota, x.CreadoEn, otroId = o.Id, numero = o.Numero, titulo = visiblesAcuerdos.Contains(o.Id) ? o.Titulo : null, o.Estado, sentido = "afecta" })
            .ToListAsync(ct);
        var afectadoPor = await (from x in db.RelacionesAcuerdo.AsNoTracking() join o in db.Acuerdos.AsNoTracking() on x.AcuerdoId equals o.Id where x.AnteriorId == id
                                 select new { x.Id, x.Tipo, x.Nota, x.CreadoEn, otroId = o.Id, numero = o.Numero, titulo = visiblesAcuerdos.Contains(o.Id) ? o.Titulo : null, o.Estado, sentido = "afectadoPor" })
            .ToListAsync(ct);
        var versiones = await (from x in db.VersionesAcuerdo.AsNoTracking() join u in nombres on x.CorregidoPorId equals u.Id where x.AcuerdoId == id orderby x.Version
                               select new { x.Id, x.Version, x.Titulo, x.Texto, x.Considerandos, x.Justificacion, x.CreadoEn, persona = u.NombreCompleto }).ToListAsync(ct);
        var traslados = await (from x in db.TrasladosAcuerdo.AsNoTracking()
                               join u in nombres on x.SolicitanteId equals u.Id
                               join d in nombres on x.DestinoId equals d.Id
                               where x.AcuerdoId == id
                               orderby x.CreadoEn
                               select new
                               {
                                   x.Id, x.Estado, x.Motivo, x.MotivoResolucion, x.CreadoEn, x.ResueltoEn, solicitante = u.NombreCompleto, destino = d.NombreCompleto,
                                   unidadDestino = db.Unidades.Where(n => n.Id == x.UnidadDestinoId).Select(n => n.Nombre).FirstOrDefault(),
                                   directo = x.UnidadOrigenId != null && x.UnidadOrigenId == x.UnidadDestinoId,
                               }).ToListAsync(ct);
        var informes = await db.InformesPeriodicos.AsNoTracking().Where(x => x.AcuerdoId == id).OrderBy(x => x.Numero)
            .Select(x => new
            {
                x.Id, x.Numero, x.Vence, x.Estado, x.Comentario, x.DocumentoId, x.PresentadoEn, x.RevisadoEn, x.Observacion,
                presentadoPor = db.Usuarios.Where(u => u.Id == x.PresentadoPorId).Select(u => u.NombreCompleto).FirstOrDefault(),
                revisadoPor = db.Usuarios.Where(u => u.Id == x.RevisadoPorId).Select(u => u.NombreCompleto).FirstOrDefault(),
                documento = db.Documentos.Where(d => d.Id == x.DocumentoId).Select(d => d.Codigo).FirstOrDefault(),
            }).ToListAsync(ct);
        var hoy = await servicio.HoyAsync(ct);
        var feriados = await servicio.FeriadosAsync(ct);
        var secretaria = amb.EsSecretaria(a.OrganoId);
        var asignado = asignaciones.Any(x => x.UsuarioId == amb.UsuarioId);
        var activo = ReglasAcuerdo.Activos.Contains(a.Estado);
        return Results.Ok(new
        {
            a.Id, a.Numero, a.OrganoId, organo = organo.Nombre, organoCodigo = organo.Codigo, a.SesionId, sesion = sesion.Numero, sesionTipo = sesion.Tipo, fechaSesion = sesion.Fecha,
            actaAprobada = sesion.ActaAprobada, actaDocumentoId = sesion.ActaDocumentoId, a.Articulo, a.Titulo, a.Texto, a.Considerandos, a.Tipo, a.TemaId,
            tema = await db.TemasAcuerdo.Where(t => t.Id == a.TemaId).Select(t => t.Nombre).FirstOrDefaultAsync(ct),
            a.VotosFavor, a.VotosContra, a.VotantesContra, a.Aprobacion, a.Firme, a.FirmeEn, a.ExcepcionFirmeza, a.Estado, a.Avance, a.PlazoTipo, a.PlazoDias, a.FechaFija,
            a.VenceEn, a.VenceOriginal, a.ComunicadoEn, a.CumplidoEn, a.NivelAcceso, a.ExpedienteId,
            expediente = await db.Expedientes.Where(e => e.Id == a.ExpedienteId).Select(e => e.Codigo).FirstOrDefaultAsync(ct),
            a.OficioDocumentoId, a.Recordatorios, a.Origen, a.CreadoEn, a.SuspendidoEn, a.MotivoSuspension,
            atrasado = ReglasAcuerdo.Atrasado(a.Estado, a.VenceEn, hoy), diasAtraso = ReglasAcuerdo.DiasAtraso(a.Estado, a.VenceEn, hoy, feriados),
            semaforo = ReglasAcuerdo.Semaforo(a.Estado, a.VenceEn, hoy, feriados),
            cumplidoATiempo = a.Estado == EstadoAcuerdo.Cumplido ? ReglasAcuerdo.CumplidoATiempo(a.CumplidoEn, a.VenceOriginal) : (bool?)null,
            asignaciones, vinculos, avances, prorrogas, validaciones, historialRecordatorios = recordatorios, suspensiones,
            a.Version, recursos, relaciones = afecta.Concat(afectadoPor).OrderBy(x => x.CreadoEn).ToList(), versiones, traslados,
            a.Periodicidad, a.FinPeriodicidad, informes,
            portal = new
            {
                organoPublica = organo.PublicarEnPortal,
                publicado = ReglasAcuerdo.PublicableEnPortal(organo.PublicarEnPortal && organo.Activo, a.NivelAcceso, a.Firme, a.Estado, a.RetiradoDelPortal),
                retirado = a.RetiradoDelPortal, motivo = a.MotivoRetiroPortal, retiradoEn = a.RetiradoDelPortalEn,
                retiradoPor = await db.Usuarios.Where(u => u.Id == a.RetiradoDelPortalPorId).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct),
            },
            puede = new
            {
                editar = secretaria && a.Estado is EstadoAcuerdo.PendienteFirmeza or EstadoAcuerdo.EnFirme,
                asignar = secretaria && a.Estado is EstadoAcuerdo.PendienteFirmeza or EstadoAcuerdo.EnFirme or EstadoAcuerdo.PorIniciar or EstadoAcuerdo.EnProceso,
                comunicar = secretaria && ReglasAcuerdo.GeneraTareas(a.Tipo) && a.Estado is EstadoAcuerdo.PendienteFirmeza or EstadoAcuerdo.EnFirme,
                avanzar = (asignado || secretaria) && activo && a.Periodicidad is null,
                acusar = asignado && asignaciones.First(x => x.UsuarioId == amb.UsuarioId).AcuseEn is null && a.ComunicadoEn is not null,
                validar = secretaria && a.Estado == EstadoAcuerdo.EnValidacion,
                prorroga = asignado && activo && a.VenceEn is not null && !prorrogas.Any(p => p.Estado == EstadoProrroga.Pendiente),
                resolverProrroga = secretaria,
                recordar = activo && (secretaria || amb.Superior && asignaciones.Any(x => x.UnidadId == amb.UnidadId)),
                vincular = (asignado || secretaria) && a.Estado != EstadoAcuerdo.Cumplido,
                suspender = secretaria && ReglasAcuerdo.ErrorSuspender(a.Estado) is null,
                reactivar = secretaria && a.Estado == EstadoAcuerdo.Suspendido,
                recurso = secretaria && ReglasAcuerdo.ErrorRecurso(a.Estado) is null,
                resolverRecurso = secretaria,
                relacionar = secretaria && a.Estado != EstadoAcuerdo.Borrador,
                corregir = secretaria && ReglasAcuerdo.ErrorCorreccion(a.Estado) is null,
                trasladar = asignado && activo && !traslados.Any(t => t.Estado == EstadoTraslado.Pendiente),
                resolverTraslado = secretaria,
                programarInformes = secretaria && a.Tipo == TipoAcuerdo.SeguimientoPeriodico && activo,
                presentarInforme = (asignado || secretaria) && activo,
                revisarInforme = secretaria,
                portal = secretaria && organo.PublicarEnPortal && a.NivelAcceso == NivelesAcceso.Publico && a.Firme,
            },
        });
    }

    private static async Task<IResult> Editar(Guid id, SolicitudEdicion s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        ServicioAcuerdos servicio, CancellationToken ct)
    {
        var (a, amb, error) = await CargarAsync(id, http, db, acceso, bitacora, ct, seguimiento: true);
        if (a is null) return error!;
        if (!amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano edita el acuerdo.", 403);
        if (a.Estado is not (EstadoAcuerdo.PendienteFirmeza or EstadoAcuerdo.EnFirme))
            return Respuestas.Error("El acuerdo ya se comunicó: su texto no se cambia. Si hace falta, registre una prórroga o un acuerdo nuevo.", 409);
        if (s.TemaId is { } t && !await db.TemasAcuerdo.AnyAsync(x => x.Id == t, ct)) return Respuestas.Validacion("temaId", "El tema no existe.");
        if (s.PlazoTipo == PlazoAcuerdo.FechaFija && (s.FechaFija is not { } f || f < await servicio.HoyAsync(ct))) return Respuestas.Validacion("fechaFija", "Indique una fecha futura.");
        if (s.PlazoTipo == PlazoAcuerdo.DiasHabiles && s.PlazoDias is < 1 or > 365) return Respuestas.Validacion("plazoDias", "El plazo va de 1 a 365 días hábiles.");
        a.Titulo = s.Titulo.Trim(); a.Texto = s.Texto.Trim(); a.Considerandos = string.IsNullOrWhiteSpace(s.Considerandos) ? null : s.Considerandos.Trim(); a.TemaId = s.TemaId;
        a.VotosFavor = s.VotosFavor; a.VotosContra = s.VotosContra; a.VotantesContra = string.IsNullOrWhiteSpace(s.VotantesContra) ? null : s.VotantesContra.Trim();
        if (ReglasAcuerdo.GeneraTareas(a.Tipo))
        {
            a.PlazoTipo = s.PlazoTipo; a.PlazoDias = s.PlazoTipo == PlazoAcuerdo.DiasHabiles ? s.PlazoDias : null; a.FechaFija = s.PlazoTipo == PlazoAcuerdo.FechaFija ? s.FechaFija : null;
        }
        a.NivelAcceso = s.NivelAcceso;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Asignar(Guid id, SolicitudAsignacion s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        var (a, amb, error) = await CargarAsync(id, http, db, acceso, bitacora, ct);
        if (a is null) return error!;
        if (!amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano asigna responsables.", 403);
        if (!ReglasAcuerdo.GeneraTareas(a.Tipo)) return Respuestas.Error("Este tipo de acuerdo no genera tareas: no lleva responsable.", 409);
        if (a.Estado is EstadoAcuerdo.EnValidacion or EstadoAcuerdo.Cumplido or EstadoAcuerdo.Archivado) return Respuestas.Error("El acuerdo ya no admite cambios de responsable.", 409);
        var u = await db.Usuarios.AsNoTracking().FirstOrDefaultAsync(x => x.Id == s.UsuarioId && x.Activo, ct);
        if (u is null) return Respuestas.Validacion("usuarioId", "La persona no existe o está inactiva.");
        if (!await AmbitoAcuerdos.ConAcceso(db, reloj.GetUtcNow()).AnyAsync(x => x == u.Id, ct)) return Respuestas.Validacion("usuarioId", AmbitoAcuerdos.SinAcceso(u.NombreCompleto));
        var actuales = await db.AsignacionesAcuerdo.Where(x => x.AcuerdoId == id && x.Activa).ToListAsync(ct);
        if (actuales.Any(x => x.UsuarioId == s.UsuarioId)) return Respuestas.Validacion("usuarioId", "La persona ya está asignada.");
        var principal = s.Principal || actuales.Count == 0;
        if (principal) foreach (var x in actuales) x.Principal = false;
        var ahora = reloj.GetUtcNow();
        db.AsignacionesAcuerdo.Add(new AsignacionAcuerdo { AcuerdoId = id, UsuarioId = u.Id, UnidadId = u.UnidadId, Principal = principal, NotificadoEn = a.ComunicadoEn is null ? null : ahora });
        await db.SaveChangesAsync(ct);
        if (a.ComunicadoEn is not null)
            await avisos.AUsuariosAsync([u.Id], new Aviso("acuerdo.asignado", $"Acuerdo {a.Numero} asignado",
                $"{ServicioAcuerdos.TituloSeguro(a)}{(a.VenceEn is { } v ? $" Vence el {v:dd/MM/yyyy}." : "")}", $"/acuerdos/{a.Id}", ForzarCorreo: true), amb.UsuarioId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> QuitarAsignacion(Guid id, Guid aid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (a, amb, error) = await CargarAsync(id, http, db, acceso, bitacora, ct);
        if (a is null) return error!;
        if (!amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano cambia responsables.", 403);
        var x = await db.AsignacionesAcuerdo.FirstOrDefaultAsync(z => z.Id == aid && z.AcuerdoId == id && z.Activa, ct);
        if (x is null) return Respuestas.NoEncontrado("La asignación");
        var otras = await db.AsignacionesAcuerdo.Where(z => z.AcuerdoId == id && z.Activa && z.Id != aid).OrderBy(z => z.CreadoEn).ToListAsync(ct);
        if (a.ComunicadoEn is not null && otras.Count == 0) return Respuestas.Error("Un acuerdo comunicado necesita al menos un responsable: asigne a otra persona antes.", 409);
        x.Activa = false;
        if (x.Principal && otras.Count > 0) otras[0].Principal = true;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Vincular(Guid id, SolicitudVinculo s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (a, amb, error) = await CargarAsync(id, http, db, acceso, bitacora, ct);
        if (a is null) return error!;
        var asignado = await db.AsignacionesAcuerdo.AnyAsync(x => x.AcuerdoId == id && x.Activa && x.UsuarioId == amb.UsuarioId, ct);
        if (!amb.EsSecretaria(a.OrganoId) && !asignado) return Respuestas.Error("Solo la Secretaría y los responsables vinculan documentos.", 403);
        if (!amb.EsSecretaria(a.OrganoId) && s.Relacion != RelacionVinculo.Evidencia) return Respuestas.Validacion("relacion", "Los responsables solo vinculan evidencias.");
        if (await OrganosApi.VerificarDocumentoAsync(db, acceso, amb.UsuarioId, s.DocumentoId, ct) is { } err) return err;
        if (await db.VinculosAcuerdo.AnyAsync(v => v.AcuerdoId == id && v.DocumentoId == s.DocumentoId && v.Relacion == s.Relacion, ct))
            return Respuestas.Validacion("documentoId", "El documento ya está vinculado así.");
        db.VinculosAcuerdo.Add(new VinculoAcuerdo { AcuerdoId = id, DocumentoId = s.DocumentoId, Relacion = s.Relacion, VinculadoPorId = amb.UsuarioId });
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Desvincular(Guid id, Guid vid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (a, amb, error) = await CargarAsync(id, http, db, acceso, bitacora, ct);
        if (a is null) return error!;
        if (!amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo la Secretaría quita vínculos.", 403);
        var v = await db.VinculosAcuerdo.FirstOrDefaultAsync(x => x.Id == vid && x.AcuerdoId == id, ct);
        if (v is null) return Respuestas.NoEncontrado("El vínculo");
        if (v.Relacion == RelacionVinculo.Oficio && v.DocumentoId == a.OficioDocumentoId) return Respuestas.Error("El oficio de comunicación no se desvincula.", 409);
        db.VinculosAcuerdo.Remove(v);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Comunicar(Guid id, SolicitudComunicar s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        ServicioAcuerdos servicio, CancellationToken ct)
    {
        var (a, amb, error) = await CargarAsync(id, http, db, acceso, bitacora, ct);
        if (a is null) return error!;
        if (!amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano comunica sus acuerdos.", 403);
        if (await servicio.ComunicarAsync(id, amb.UsuarioId, s.Excepcion, ct) is { } e) return Respuestas.Error(e, 409);
        return Results.NoContent();
    }

    private static async Task<IResult> Acuse(Guid id, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var x = await db.AsignacionesAcuerdo.FirstOrDefaultAsync(z => z.AcuerdoId == id && z.UsuarioId == yo && z.Activa, ct);
        if (x is null) return Respuestas.NoEncontrado("La asignación");
        x.AcuseEn ??= reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Avance(Guid id, SolicitudAvance s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        var (a, amb, error) = await CargarAsync(id, http, db, acceso, bitacora, ct, seguimiento: true);
        if (a is null) return error!;
        var asignacion = await db.AsignacionesAcuerdo.FirstOrDefaultAsync(x => x.AcuerdoId == id && x.Activa && x.UsuarioId == amb.UsuarioId, ct);
        if (asignacion is null && !amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo los responsables registran avances.", 403);
        var porcentaje = s.Finalizar ? 100 : s.Porcentaje;
        if (ReglasAcuerdo.ErrorAvance(a.Estado, porcentaje) is { } e) return Respuestas.Error(e, 409);
        if (porcentaje % 5 != 0) return Respuestas.Validacion("porcentaje", "El avance va en pasos de 5 %.");
        if (!s.Finalizar && porcentaje == 100) return Respuestas.Validacion("porcentaje", "Para llegar al 100 % use «Finalizado»: pasa a validación de la Secretaría.");
        if (s.Finalizar && string.IsNullOrWhiteSpace(s.Comentario) && s.DocumentoId is null)
            return Respuestas.Validacion("comentario", "Para finalizar, indique la respuesta o adjunte la evidencia.");
        if (string.IsNullOrWhiteSpace(s.Comentario) && s.DocumentoId is null && porcentaje == a.Avance)
            return Respuestas.Validacion("comentario", "Indique un comentario o cambie el porcentaje.");
        if (s.DocumentoId is { } d)
        {
            if (await OrganosApi.VerificarDocumentoAsync(db, acceso, amb.UsuarioId, d, ct) is { } err) return err;
            if (!await db.VinculosAcuerdo.AnyAsync(v => v.AcuerdoId == id && v.DocumentoId == d && v.Relacion == RelacionVinculo.Evidencia, ct))
                db.VinculosAcuerdo.Add(new VinculoAcuerdo { AcuerdoId = id, DocumentoId = d, Relacion = RelacionVinculo.Evidencia, VinculadoPorId = amb.UsuarioId });
        }
        db.AvancesAcuerdo.Add(new AvanceAcuerdo
        {
            AcuerdoId = id, UsuarioId = amb.UsuarioId, Porcentaje = porcentaje, Comentario = string.IsNullOrWhiteSpace(s.Comentario) ? null : s.Comentario.Trim(),
            DocumentoId = s.DocumentoId, Tipo = s.Finalizar ? TipoAvance.Finalizacion : TipoAvance.Avance,
        });
        a.Avance = porcentaje;
        a.Estado = ReglasAcuerdo.TrasAvance(a.Estado, porcentaje, s.Finalizar);
        if (asignacion is not null) asignacion.AcuseEn ??= reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        if (s.Finalizar)
            await avisos.AUsuariosAsync(await AmbitoAcuerdos.SecretariaDeAsync(db, a.OrganoId, ct), new Aviso("acuerdo.por_validar", $"Por validar: acuerdo {a.Numero}",
                "El responsable marcó el acuerdo como finalizado. Revise la respuesta y valide o devuelva.", $"/acuerdos/{a.Id}"), amb.UsuarioId, ct);
        return Results.Ok(new { a.Estado, a.Avance });
    }

    private static async Task<IResult> Validar(Guid id, SolicitudValidacion s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        var (a, amb, error) = await CargarAsync(id, http, db, acceso, bitacora, ct, seguimiento: true);
        if (a is null) return error!;
        if (!amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano valida el cumplimiento.", 403);
        if (a.Estado != EstadoAcuerdo.EnValidacion) return Respuestas.Error("El acuerdo no está en validación.", 409);
        if (!s.Aprobado && string.IsNullOrWhiteSpace(s.Motivo)) return Respuestas.Validacion("motivo", "Indique por qué se devuelve.");
        db.ValidacionesAcuerdo.Add(new ValidacionAcuerdo { AcuerdoId = id, Resultado = s.Aprobado ? ResultadoValidacion.Aprobado : ResultadoValidacion.Devuelto,
            Motivo = string.IsNullOrWhiteSpace(s.Motivo) ? null : s.Motivo.Trim(), UsuarioId = amb.UsuarioId });
        a.Estado = ReglasAcuerdo.TrasValidacion(s.Aprobado);
        if (s.Aprobado) a.CumplidoEn = reloj.GetUtcNow();
        else a.Avance = Math.Min(a.Avance, 95);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, s.Aprobado ? "acuerdo.cumplido" : "acuerdo.devuelto", Severidad: SeveridadEvento.Media,
            Descripcion: s.Aprobado ? $"Se validó el cumplimiento del acuerdo {a.Numero}." : $"Se devolvió el cierre del acuerdo {a.Numero}: {s.Motivo!.Trim()}",
            EntidadTipo: "Acuerdo", EntidadId: a.Id.ToString()), ct);
        var responsables = await db.AsignacionesAcuerdo.Where(x => x.AcuerdoId == id && x.Activa).Select(x => x.UsuarioId).ToListAsync(ct);
        await avisos.AUsuariosAsync(responsables, s.Aprobado
            ? new Aviso("acuerdo.validado", $"Acuerdo {a.Numero} cumplido", "La Secretaría validó el cumplimiento del acuerdo.", $"/acuerdos/{a.Id}")
            : new Aviso("acuerdo.devuelto", $"Acuerdo {a.Numero} devuelto", $"Motivo: {s.Motivo!.Trim()}", $"/acuerdos/{a.Id}", ForzarCorreo: true), amb.UsuarioId, ct);
        return Results.Ok(new { a.Estado });
    }

    private static async Task<IResult> Suspender(Guid id, SolicitudSuspension s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        ServicioAcuerdos servicio, CancellationToken ct)
    {
        var (a, amb, error) = await CargarAsync(id, http, db, acceso, bitacora, ct, seguimiento: true);
        if (a is null) return error!;
        if (!amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano suspende acuerdos.", 403);
        if (string.IsNullOrWhiteSpace(s.Motivo)) return Respuestas.Validacion("motivo", "Indique el motivo y el acuerdo del órgano que ordena la suspensión.");
        return await servicio.SuspenderAsync(a, s.Motivo!, amb.UsuarioId, ct) is { } e ? Respuestas.Error(e, 409) : Results.Ok(new { a.Estado });
    }

    private static async Task<IResult> Reactivar(Guid id, SolicitudReactivacion s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        ServicioAcuerdos servicio, CancellationToken ct)
    {
        var (a, amb, error) = await CargarAsync(id, http, db, acceso, bitacora, ct, seguimiento: true);
        if (a is null) return error!;
        if (!amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano reactiva acuerdos.", 403);
        return await servicio.ReactivarAsync(a, s.Nota, amb.UsuarioId, ct) is { } e ? Respuestas.Error(e, 409) : Results.Ok(new { a.Estado, a.VenceEn });
    }

    private static async Task<IResult> PedirProrroga(Guid id, SolicitudProrroga s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        ServicioNotificaciones avisos, ServicioAcuerdos servicio, CancellationToken ct)
    {
        var (a, amb, error) = await CargarAsync(id, http, db, acceso, bitacora, ct);
        if (a is null) return error!;
        if (!await db.AsignacionesAcuerdo.AnyAsync(x => x.AcuerdoId == id && x.Activa && x.UsuarioId == amb.UsuarioId, ct))
            return Respuestas.Error("Solo los responsables piden prórroga.", 403);
        if (!ReglasAcuerdo.Activos.Contains(a.Estado) || a.VenceEn is null) return Respuestas.Error("El acuerdo no admite prórroga en su estado actual.", 409);
        if (string.IsNullOrWhiteSpace(s.Motivo)) return Respuestas.Validacion("motivo", "Indique por qué necesita más plazo.");
        if (s.Fecha <= a.VenceEn || s.Fecha <= await servicio.HoyAsync(ct)) return Respuestas.Validacion("fecha", "La nueva fecha debe ser posterior al vencimiento actual y a hoy.");
        if (await db.ProrrogasAcuerdo.AnyAsync(p => p.AcuerdoId == id && p.Estado == EstadoProrroga.Pendiente, ct)) return Respuestas.Error("Ya hay una prórroga pendiente.", 409);
        if (a.Periodicidad is not null)
        {
            var siguiente = await db.InformesPeriodicos.Where(x => x.AcuerdoId == id && x.Vence > a.VenceEn && x.Estado != EstadoInforme.Aceptado)
                .OrderBy(x => x.Vence).Select(x => (DateOnly?)x.Vence).FirstOrDefaultAsync(ct);
            if (ReglasAcuerdo.ErrorProrrogaInforme(s.Fecha, siguiente) is { } err) return Respuestas.Validacion("fecha", err);
        }
        db.ProrrogasAcuerdo.Add(new ProrrogaAcuerdo { AcuerdoId = id, SolicitanteId = amb.UsuarioId, FechaActual = a.VenceEn, FechaPropuesta = s.Fecha, Motivo = s.Motivo!.Trim() });
        await db.SaveChangesAsync(ct);
        await avisos.AUsuariosAsync(await AmbitoAcuerdos.SecretariaDeAsync(db, a.OrganoId, ct), new Aviso("acuerdo.prorroga", $"Prórroga solicitada: {a.Numero}",
            $"Se pide pasar del {a.VenceEn:dd/MM/yyyy} al {s.Fecha:dd/MM/yyyy}. Motivo: {s.Motivo!.Trim()}", $"/acuerdos/{a.Id}"), amb.UsuarioId, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ResolverProrroga(Guid id, Guid pid, SolicitudResolverProrroga s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        var (a, amb, error) = await CargarAsync(id, http, db, acceso, bitacora, ct, seguimiento: true);
        if (a is null) return error!;
        if (!amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano resuelve prórrogas.", 403);
        var p = await db.ProrrogasAcuerdo.FirstOrDefaultAsync(x => x.Id == pid && x.AcuerdoId == id, ct);
        if (p is null) return Respuestas.NoEncontrado("La prórroga");
        if (p.Estado != EstadoProrroga.Pendiente) return Respuestas.Error("La prórroga ya se resolvió.", 409);
        if (!s.Aprobada && string.IsNullOrWhiteSpace(s.Motivo)) return Respuestas.Validacion("motivo", "Indique por qué se rechaza.");
        p.Estado = s.Aprobada ? EstadoProrroga.Aprobada : EstadoProrroga.Rechazada;
        p.ResueltoPorId = amb.UsuarioId; p.ResueltoEn = reloj.GetUtcNow(); p.MotivoResolucion = string.IsNullOrWhiteSpace(s.Motivo) ? null : s.Motivo.Trim();
        if (s.Aprobada && a.Periodicidad is not null)
        {
            // En un acuerdo periódico se corre el informe que vencía; el vencimiento del acuerdo sigue al próximo informe.
            var informes = await db.InformesPeriodicos.Where(x => x.AcuerdoId == id).ToListAsync(ct);
            if (informes.Where(x => x.Estado is EstadoInforme.Pendiente or EstadoInforme.Devuelto && x.Vence == p.FechaActual).OrderBy(x => x.Numero).FirstOrDefault() is { } inf)
                inf.Vence = p.FechaPropuesta;
            SeguimientoPeriodicoApi.Sincronizar(a, informes);
            a.UltimoAvisoAutomatico = null; a.EscaladoEn = null;
        }
        else if (s.Aprobada)
        {
            a.VenceEn = p.FechaPropuesta;
            a.UltimoAvisoAutomatico = null; a.EscaladoEn = null;
        }
        await db.SaveChangesAsync(ct);
        await avisos.AUsuariosAsync([p.SolicitanteId], new Aviso("acuerdo.prorroga_resuelta", $"Prórroga {(s.Aprobada ? "aprobada" : "rechazada")}: {a.Numero}",
            s.Aprobada ? $"El nuevo vencimiento es el {p.FechaPropuesta:dd/MM/yyyy}." : $"Motivo: {p.MotivoResolucion}", $"/acuerdos/{a.Id}"), amb.UsuarioId, ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Recordatorio manual, a uno o a varios acuerdos (por ejemplo, todos los vencidos filtrados). La Secretaría (o administración) en sus órganos;
    /// la jefatura, en los asignados a su unidad. Suma uno al contador y queda en el historial.
    /// </summary>
    private static async Task<IResult> Recordar(SolicitudRecordatorio s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioNotificaciones avisos,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        var ids = s.Acuerdos.Distinct().ToList();
        var acuerdos = await amb.Filtrar(db.Acuerdos, db).Where(a => ids.Contains(a.Id)).ToListAsync(ct);
        var asign = (await db.AsignacionesAcuerdo.AsNoTracking().Where(x => ids.Contains(x.AcuerdoId) && x.Activa).ToListAsync(ct)).ToLookup(x => x.AcuerdoId);
        var ahora = reloj.GetUtcNow();
        var enviados = 0;
        var omitidos = ids.Count - acuerdos.Count;
        foreach (var a in acuerdos)
        {
            var personas = asign[a.Id].ToList();
            var puede = amb.EsSecretaria(a.OrganoId) || amb.Superior && personas.Any(x => x.UnidadId == amb.UnidadId);
            if (!puede || !ReglasAcuerdo.Activos.Contains(a.Estado) || personas.Count == 0) { omitidos++; continue; }
            var mensaje = string.IsNullOrWhiteSpace(s.Mensaje)
                ? $"Le recordamos el acuerdo {a.Numero}{(a.VenceEn is { } v ? $", que {(v < DateOnly.FromDateTime(ahora.UtcDateTime) ? "venció" : "vence")} el {v:dd/MM/yyyy}" : "")}. Indique el avance o la respuesta."
                : s.Mensaje.Trim();
            var copia = new HashSet<Guid>();
            if (s.CopiaJefatura)
                foreach (var x in personas.Where(x => x.UnidadId is not null))
                    foreach (var j in await AmbitoAcuerdos.JefaturasAsync(db, x.UnidadId!.Value, ahora, ct)) copia.Add(j);
            copia.ExceptWith(personas.Select(p => p.UsuarioId));
            await avisos.AUsuariosAsync(personas.Select(p => p.UsuarioId).Concat(copia), new Aviso("acuerdo.recordatorio", $"Recordatorio: acuerdo {a.Numero}", mensaje,
                $"/acuerdos/{a.Id}", ForzarCorreo: true), amb.UsuarioId, ct);
            foreach (var p in personas)
                db.RecordatoriosAcuerdo.Add(new RecordatorioAcuerdo { AcuerdoId = a.Id, EnviadoPorId = amb.UsuarioId, DestinatarioId = p.UsuarioId, CopiaJefatura = copia.Count > 0, Mensaje = mensaje, Tipo = TipoRecordatorio.Manual });
            a.Recordatorios++;
            enviados++;
        }
        await db.SaveChangesAsync(ct);
        if (enviados > 0)
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.recordatorio", Descripcion: $"Recordatorio manual enviado para {enviados} acuerdos.",
                Detalle: new { acuerdos = acuerdos.Select(a => a.Numero).ToArray(), copiaJefatura = s.CopiaJefatura }), ct);
        return Results.Ok(new { enviados, omitidos });
    }
}
