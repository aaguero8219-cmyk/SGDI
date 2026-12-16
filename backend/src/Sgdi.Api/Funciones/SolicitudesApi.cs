using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudNueva(TipoSolicitud Tipo, [Required, MaxLength(200)] string SolicitanteNombre, [MaxLength(40)] string? SolicitanteIdentificacion,
    [MaxLength(200), EmailAddress] string? SolicitanteCorreo, [MaxLength(40)] string? SolicitanteTelefono, [MaxLength(300)] string? MedioNotificacion, [MaxLength(60)] string? Canal,
    [Required, MaxLength(300)] string Asunto, [Required, MaxLength(4000)] string Detalle, DateOnly? RecibidaEl, [MaxLength(30)] string? DocumentoEntrada);
public sealed record SolicitudAsignarAtencion(Guid? UnidadId, Guid? UsuarioId);
public sealed record SolicitudProrroga([Range(1, 60)] int Dias, [Required, MinLength(10), MaxLength(1000)] string Motivo);
public sealed record SolicitudRespuesta(ResultadoSolicitud Resultado, [Required, MinLength(10), MaxLength(4000)] string Respuesta, [MaxLength(2000)] string? Fundamento,
    [MaxLength(30)] string? DocumentoRespuesta);
public sealed record SolicitudAdjunto([Required, MaxLength(30)] string Codigo);
public sealed record SolicitudComplemento([Required, MinLength(1), MaxLength(20)] string[] Codigos, [MaxLength(1000)] string? Nota);
public sealed record SolicitudDesistir([Required, MinLength(5), MaxLength(1000)] string Motivo);
public sealed record FeriadoNuevo(DateOnly Fecha, [Required, MaxLength(120)] string Nombre, bool Anual);

public sealed record SolicitudListaDto(Guid Id, string Codigo, TipoSolicitud Tipo, string Solicitante, string Asunto, EstadoSolicitud Estado, DateTimeOffset RecibidaEn,
    DateOnly Vence, int Restantes, string Semaforo, string? Unidad, string? Asignado, ResultadoSolicitud? Resultado, int ProrrogaDias, bool DelPortal = false);

/// <summary>
/// Solicitudes de personas externas: acceso a la información pública, derecho de petición y derechos sobre los datos
/// personales (acceso, rectificación, cancelación y oposición). Cada una con su plazo legal en días hábiles, asignación,
/// prórroga única con motivo, documentos que se entregan (solo públicos o versiones públicas) y respuesta fundamentada.
/// </summary>
public static class SolicitudesApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/solicitudes").WithTags("Solicitudes de información");
        g.MapGet("/", Listar).RequiereAlgunPermiso(Permisos.SolicitudesGestionar, Permisos.SolicitudesAtender);
        g.MapGet("/resumen", Resumen).RequiereAlgunPermiso(Permisos.SolicitudesGestionar, Permisos.SolicitudesAtender);
        g.MapGet("/exportar", Exportar).RequierePermiso(Permisos.SolicitudesGestionar);
        g.MapGet("/{id:guid}", Obtener).RequiereAlgunPermiso(Permisos.SolicitudesGestionar, Permisos.SolicitudesAtender);
        g.MapPost("/", Crear).RequierePermiso(Permisos.SolicitudesGestionar);
        g.MapPost("/{id:guid}/asignar", Asignar).RequierePermiso(Permisos.SolicitudesGestionar);
        g.MapPost("/{id:guid}/prorroga", Prorrogar).RequiereAlgunPermiso(Permisos.SolicitudesGestionar, Permisos.SolicitudesAtender);
        g.MapPost("/{id:guid}/documentos", Adjuntar).RequiereAlgunPermiso(Permisos.SolicitudesGestionar, Permisos.SolicitudesAtender);
        g.MapPost("/{id:guid}/complementar", Complementar).RequiereAlgunPermiso(Permisos.SolicitudesGestionar, Permisos.SolicitudesAtender);
        g.MapDelete("/{id:guid}/documentos/{documentoId:guid}", Quitar).RequiereAlgunPermiso(Permisos.SolicitudesGestionar, Permisos.SolicitudesAtender);
        g.MapPost("/{id:guid}/responder", Responder).RequiereAlgunPermiso(Permisos.SolicitudesGestionar, Permisos.SolicitudesAtender);
        g.MapPost("/{id:guid}/desistir", Desistir).RequierePermiso(Permisos.SolicitudesGestionar);
        g.MapPost("/{id:guid}/clave-consulta", ClaveConsulta).RequierePermiso(Permisos.SolicitudesGestionar);
        g.MapGet("/{id:guid}/adjuntos/{adjunto:guid}", DescargarAdjunto).RequiereAlgunPermiso(Permisos.SolicitudesGestionar, Permisos.SolicitudesAtender);

        var f = app.MapGroup("/api/feriados").WithTags("Solicitudes de información");
        f.MapGet("/", Feriados).RequireAuthorization();
        // Calendario de los plazos de la bandeja: si se cuentan en días hábiles y los días no hábiles (para calcular fechas límite).
        f.MapGet("/bandeja", async (SgdiDbContext db, IServicioParametros parametros, CancellationToken ct) =>
        {
            var feriados = await CalendarioHabil.DeLaBandejaAsync(db, parametros, ct);
            return Results.Ok(new { habiles = feriados is not null, feriados = (feriados ?? []).Select(x => new { x.Fecha, x.Anual }) });
        }).RequireAuthorization();
        f.MapPost("/", CrearFeriado).RequiereAlgunPermiso(Permisos.SolicitudesGestionar, Permisos.ParametrosGestionar);
        f.MapPost("/costa-rica/{anio:int}", PrecargarFeriados).RequiereAlgunPermiso(Permisos.SolicitudesGestionar, Permisos.ParametrosGestionar);
        f.MapDelete("/{id:guid}", BorrarFeriado).RequiereAlgunPermiso(Permisos.SolicitudesGestionar, Permisos.ParametrosGestionar);
        app.MapGet("/api/calendario/vencimiento", Vencimiento).WithTags("Solicitudes de información").RequireAuthorization();
    }

    public static string NombreTipo(TipoSolicitud t) => t switch
    {
        TipoSolicitud.InformacionPublica => "Información pública",
        TipoSolicitud.Peticion => "Derecho de petición",
        TipoSolicitud.AccesoDatos => "Acceso a datos personales",
        TipoSolicitud.Rectificacion => "Rectificación de datos personales",
        TipoSolicitud.Cancelacion => "Cancelación de datos personales",
        _ => "Oposición al tratamiento de datos",
    };

    private static bool Abierta(EstadoSolicitud e) => e is EstadoSolicitud.Recibida or EstadoSolicitud.EnTramite;

    internal static async Task<int> PlazoAsync(TipoSolicitud t, IServicioParametros p, CancellationToken ct) => t switch
    {
        TipoSolicitud.InformacionPublica => await p.EnteroAsync(ClavesParametro.SolicitudesPlazoInformacion, 10, ct),
        TipoSolicitud.Peticion => await p.EnteroAsync(ClavesParametro.SolicitudesPlazoPeticion, 10, ct),
        _ => await p.EnteroAsync(ClavesParametro.SolicitudesPlazoDatos, 5, ct),
    };

    internal static async Task<TimeZoneInfo> ZonaAsync(IServicioParametros p, CancellationToken ct)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(await p.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC"); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { return TimeZoneInfo.Utc; }
    }

    internal static async Task<DateOnly> HoyAsync(IServicioParametros p, TimeProvider reloj, CancellationToken ct)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(reloj.GetUtcNow(), await ZonaAsync(p, ct)).DateTime);

    /// <summary>Lo que la persona puede ver: todo con «gestionar»; si no, lo asignado a ella o a su unidad.</summary>
    private static async Task<IQueryable<SolicitudInformacion>> VisiblesAsync(HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var q = db.Solicitudes.AsNoTracking();
        var yo = http.User.IdObligatorio();
        var estado = await http.RequestServices.GetRequiredService<ServicioPermisos>().EstadoAsync(yo, ct);
        if (estado.Permisos.Contains(Permisos.SolicitudesGestionar)) return q;
        var unidad = await db.Usuarios.Where(u => u.Id == yo).Select(u => u.UnidadId).FirstOrDefaultAsync(ct);
        return q.Where(s => s.AsignadaA == yo || unidad != null && s.UnidadId == unidad);
    }

    private static async Task<SolicitudInformacion?> PropiaAsync(Guid id, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var visibles = await VisiblesAsync(http, db, ct);
        return await visibles.AnyAsync(s => s.Id == id, ct) ? await db.Solicitudes.Include(s => s.Documentos).FirstAsync(s => s.Id == id, ct) : null;
    }

    private static string Semaforo(EstadoSolicitud e, int restantes, int aviso)
        => !Abierta(e) ? "cerrada" : restantes < 0 ? "vencida" : restantes <= aviso ? "por-vencer" : "en-plazo";

    private static async Task<IResult> Listar(HttpContext http, SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct,
        EstadoSolicitud? estado = null, TipoSolicitud? tipo = null, string? vista = null, string? q = null)
    {
        var consulta = await VisiblesAsync(http, db, ct);
        if (estado is { } e) consulta = consulta.Where(s => s.Estado == e);
        if (tipo is { } t) consulta = consulta.Where(s => s.Tipo == t);
        if (vista == "abiertas" || vista == "vencidas" || vista == "por-vencer") consulta = consulta.Where(s => s.Estado == EstadoSolicitud.Recibida || s.Estado == EstadoSolicitud.EnTramite);
        if (vista == "mias") { var yo = http.User.IdObligatorio(); consulta = consulta.Where(s => s.AsignadaA == yo); }
        if (!string.IsNullOrWhiteSpace(q))
        {
            var buscado = q.Trim();
            var texto = $"%{buscado}%";
            consulta = db.Database.IsNpgsql()
                ? consulta.Where(s => EF.Functions.ILike(s.Codigo, texto) || EF.Functions.ILike(s.SolicitanteNombre, texto) || EF.Functions.ILike(s.Asunto, texto))
                : consulta.Where(s => s.Codigo.Contains(buscado) || s.SolicitanteNombre.Contains(buscado) || s.Asunto.Contains(buscado));
        }
        var filas = await consulta.OrderBy(s => s.Estado == EstadoSolicitud.Recibida || s.Estado == EstadoSolicitud.EnTramite ? 0 : 1).ThenBy(s => s.Vence).ThenByDescending(s => s.RecibidaEn).Take(500)
            .Select(s => new { s.Id, s.Codigo, s.Tipo, s.SolicitanteNombre, s.Asunto, s.Estado, s.RecibidaEn, s.Vence, Unidad = s.Unidad != null ? s.Unidad.Nombre : null,
                Asignado = s.Asignado != null ? s.Asignado.NombreCompleto : null, s.Resultado, s.ProrrogaDias, DelPortal = s.CuentaCiudadanaId != null })
            .ToListAsync(ct);
        var feriados = await db.Feriados.AsNoTracking().ToListAsync(ct);
        var hoy = await HoyAsync(parametros, reloj, ct);
        var aviso = await parametros.EnteroAsync(ClavesParametro.SolicitudesAvisoDias, 2, ct);
        var dtos = filas.Select(s =>
        {
            var r = CalendarioHabil.Restantes(hoy, s.Vence, feriados);
            return new SolicitudListaDto(s.Id, s.Codigo, s.Tipo, s.SolicitanteNombre, s.Asunto, s.Estado, s.RecibidaEn, s.Vence, r, Semaforo(s.Estado, r, aviso), s.Unidad, s.Asignado, s.Resultado, s.ProrrogaDias, s.DelPortal);
        });
        if (vista == "vencidas") dtos = dtos.Where(d => d.Semaforo == "vencida");
        if (vista == "por-vencer") dtos = dtos.Where(d => d.Semaforo == "por-vencer");
        return Results.Ok(dtos.ToList());
    }

    private static async Task<IResult> Resumen(HttpContext http, SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var abiertas = await (await VisiblesAsync(http, db, ct)).Where(s => s.Estado == EstadoSolicitud.Recibida || s.Estado == EstadoSolicitud.EnTramite)
            .Select(s => s.Vence).ToListAsync(ct);
        var feriados = await db.Feriados.AsNoTracking().ToListAsync(ct);
        var hoy = await HoyAsync(parametros, reloj, ct);
        var aviso = await parametros.EnteroAsync(ClavesParametro.SolicitudesAvisoDias, 2, ct);
        var restantes = abiertas.Select(v => CalendarioHabil.Restantes(hoy, v, feriados)).ToList();
        var mes = new DateTimeOffset(hoy.Year, hoy.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var atendidasMes = await (await VisiblesAsync(http, db, ct)).CountAsync(s => s.RespondidaEn >= mes, ct);
        return Results.Ok(new { Abiertas = restantes.Count, Vencidas = restantes.Count(r => r < 0), PorVencer = restantes.Count(r => r >= 0 && r <= aviso), AtendidasMes = atendidasMes });
    }

    private static async Task<IResult> Obtener(Guid id, HttpContext http, SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var visibles = await VisiblesAsync(http, db, ct);
        var s = await visibles.Include(x => x.Unidad).Include(x => x.Asignado).Include(x => x.DocumentoEntrada).Include(x => x.DocumentoRespuesta)
            .Include(x => x.Documentos).ThenInclude(d => d.Documento).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return Respuestas.NoEncontrado("La solicitud");
        var feriados = await db.Feriados.AsNoTracking().ToListAsync(ct);
        var hoy = await HoyAsync(parametros, reloj, ct);
        var r = CalendarioHabil.Restantes(hoy, s.Vence, feriados);
        var respondio = s.RespondidaPor is { } rp ? await db.Usuarios.AsNoTracking().Where(u => u.Id == rp).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct) : null;
        var origenes = s.Documentos.Where(d => d.Documento?.DocumentoOrigenId != null).Select(d => d.Documento!.DocumentoOrigenId!.Value).ToList();
        var codigosOrigen = await db.Documentos.AsNoTracking().Where(d => origenes.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Codigo, ct);
        return Results.Ok(new
        {
            s.Id, s.Codigo, s.Tipo, NombreTipo = NombreTipo(s.Tipo), s.SolicitanteNombre, s.SolicitanteIdentificacion, s.SolicitanteCorreo, s.SolicitanteTelefono,
            s.MedioNotificacion, s.Canal, s.Asunto, s.Detalle, s.RecibidaEn, s.Estado, s.PlazoDias, s.Vence, Restantes = r,
            Semaforo = Semaforo(s.Estado, r, await parametros.EnteroAsync(ClavesParametro.SolicitudesAvisoDias, 2, ct)),
            s.ProrrogaDias, s.MotivoProrroga, s.UnidadId, Unidad = s.Unidad?.Nombre, s.AsignadaA, Asignado = s.Asignado?.NombreCompleto,
            s.Resultado, s.Respuesta, s.Fundamento, s.RespondidaEn, Respondio = respondio,
            DocumentoEntrada = s.DocumentoEntrada is null ? null : new { s.DocumentoEntrada.Id, s.DocumentoEntrada.Codigo, s.DocumentoEntrada.Titulo },
            DocumentoRespuesta = s.DocumentoRespuesta is null ? null : new { s.DocumentoRespuesta.Id, s.DocumentoRespuesta.Codigo, s.DocumentoRespuesta.Titulo },
            Documentos = s.Documentos.OrderBy(d => d.AgregadoEn).Select(d => new
            {
                d.DocumentoId, d.Documento!.Codigo, d.Documento.Titulo, d.Documento.NivelAcceso, VersionPublica = d.Documento.DocumentoOrigenId != null,
                d.AgregadoEn, Complemento = s.RespondidaEn != null && d.AgregadoEn > s.RespondidaEn,
                Origen = d.Documento.DocumentoOrigenId is { } o ? codigosOrigen.GetValueOrDefault(o) : null,
            }),
            PuedeProrrogar = Abierta(s.Estado) && s.ProrrogaDias == 0 && r >= 0,
            PuedeComplementar = s.Estado == EstadoSolicitud.Atendida,
            DelPortal = s.CuentaCiudadanaId != null, ConClave = s.ClaveConsultaHuella != null,
            Adjuntos = await db.AdjuntosSolicitud.AsNoTracking().Where(a => a.SolicitudId == s.Id).OrderBy(a => a.CreadoEn)
                .Select(a => new { a.Id, a.NombreArchivo, a.TipoContenido, a.Archivo.Tamano }).ToListAsync(ct),
            ProrrogaMaxima = await parametros.EnteroAsync(ClavesParametro.SolicitudesProrrogaMaxima, 10, ct),
        });
    }

    private static async Task<IResult> Crear(SolicitudNueva s, HttpContext http, SgdiDbContext db, ServicioConsecutivos consecutivos, ControlAccesoDocumentos acceso,
        IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var hoy = await HoyAsync(parametros, reloj, ct);
        var recibida = s.RecibidaEl ?? hoy;
        if (recibida > hoy) return Respuestas.Validacion("recibidaEl", "La fecha de recepción no puede ser futura.");
        if (recibida < hoy.AddYears(-1)) return Respuestas.Validacion("recibidaEl", "La fecha de recepción es de hace más de un año.");
        var (valido, entrada) = await Disposicion.DocumentoVisibleAsync(s.DocumentoEntrada, http, db, acceso, ct);
        if (!valido) return Respuestas.Validacion("documentoEntrada", "No hay un documento visible con ese código.");
        var plazo = await PlazoAsync(s.Tipo, parametros, ct);
        var feriados = await db.Feriados.AsNoTracking().ToListAsync(ct);
        var ahora = reloj.GetUtcNow();
        var sol = new SolicitudInformacion
        {
            Codigo = await consecutivos.SiguienteAsync("solicitud", ct), Tipo = s.Tipo, SolicitanteNombre = s.SolicitanteNombre.Trim(),
            SolicitanteIdentificacion = s.SolicitanteIdentificacion?.Trim(), SolicitanteCorreo = s.SolicitanteCorreo?.Trim(), SolicitanteTelefono = s.SolicitanteTelefono?.Trim(),
            MedioNotificacion = s.MedioNotificacion?.Trim(), Canal = s.Canal?.Trim(), Asunto = s.Asunto.Trim(), Detalle = s.Detalle.Trim(),
            RecibidaEn = recibida == hoy ? ahora : new DateTimeOffset(recibida.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero),
            DocumentoEntradaId = entrada, PlazoDias = plazo, Vence = CalendarioHabil.Sumar(recibida, plazo, feriados), CreadoPor = http.User.IdObligatorio(),
        };
        db.Solicitudes.Add(sol);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "solicitud.registro",
            Descripcion: $"Solicitud {sol.Codigo} ({NombreTipo(sol.Tipo)}) recibida el {recibida:yyyy-MM-dd}; vence el {sol.Vence:yyyy-MM-dd} ({plazo} días hábiles).",
            EntidadTipo: "SolicitudInformacion", EntidadId: sol.Id.ToString()), ct);
        return Results.Created($"/api/solicitudes/{sol.Id}", new { sol.Id, sol.Codigo, sol.Vence });
    }

    private static async Task<IResult> Asignar(Guid id, SolicitudAsignarAtencion s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, ServicioNotificaciones avisos, CancellationToken ct)
    {
        var sol = await db.Solicitudes.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (sol is null) return Respuestas.NoEncontrado("La solicitud");
        if (!Abierta(sol.Estado)) return Respuestas.Error("La solicitud ya está cerrada.", 409);
        if (s.UnidadId is null && s.UsuarioId is null) return Respuestas.Validacion("unidadId", "Indique la unidad o la persona que la atiende.");
        if (s.UnidadId is { } u && !await db.Unidades.AnyAsync(x => x.Id == u, ct)) return Respuestas.Validacion("unidadId", "La unidad no existe.");
        if (s.UsuarioId is { } p && !await db.Usuarios.AnyAsync(x => x.Id == p && x.Activo, ct)) return Respuestas.Validacion("usuarioId", "La persona no existe o está inactiva.");
        sol.UnidadId = s.UnidadId ?? (s.UsuarioId is { } pu ? await db.Usuarios.Where(x => x.Id == pu).Select(x => x.UnidadId).FirstOrDefaultAsync(ct) : null);
        sol.AsignadaA = s.UsuarioId;
        sol.Estado = EstadoSolicitud.EnTramite;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "solicitud.asignacion", Descripcion: $"Solicitud {sol.Codigo} asignada.",
            EntidadTipo: "SolicitudInformacion", EntidadId: id.ToString(), Detalle: new { s.UnidadId, s.UsuarioId }), ct);
        var aviso = new Aviso("solicitud.asignada", $"Solicitud por atender: {sol.Codigo}", $"{NombreTipo(sol.Tipo)}: {sol.Asunto}. Vence el {sol.Vence:dd/MM/yyyy}.", $"/solicitudes/{sol.Id}");
        if (sol.UnidadId is { } unidad) await avisos.ADestinoAsync(unidad, s.UsuarioId, aviso, http.User.IdObligatorio(), ct);
        else if (s.UsuarioId is { } persona) await avisos.AUsuariosAsync([persona], aviso, http.User.IdObligatorio(), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Prorrogar(Guid id, SolicitudProrroga s, HttpContext http, SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        var sol = await PropiaAsync(id, http, db, ct);
        if (sol is null) return Respuestas.NoEncontrado("La solicitud");
        if (!Abierta(sol.Estado)) return Respuestas.Error("La solicitud ya está cerrada.", 409);
        if (sol.ProrrogaDias > 0) return Respuestas.Error("La solicitud ya tuvo su prórroga.", 409);
        var maxima = await parametros.EnteroAsync(ClavesParametro.SolicitudesProrrogaMaxima, 10, ct);
        if (maxima == 0) return Respuestas.Error("La organización no admite prórrogas.", 409);
        if (s.Dias > maxima) return Respuestas.Validacion("dias", $"La prórroga máxima es de {maxima} días hábiles.");
        if (await HoyAsync(parametros, reloj, ct) > sol.Vence) return Respuestas.Error("La prórroga se pide antes del vencimiento.", 409);
        var feriados = await db.Feriados.AsNoTracking().ToListAsync(ct);
        var antes = sol.Vence;
        sol.ProrrogaDias = s.Dias; sol.MotivoProrroga = s.Motivo.Trim(); sol.Vence = CalendarioHabil.Sumar(sol.Vence, s.Dias, feriados);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "solicitud.prorroga", Severidad: SeveridadEvento.Media,
            Descripcion: $"Prórroga de {s.Dias} días hábiles de {sol.Codigo}: vencía el {antes:yyyy-MM-dd}, ahora el {sol.Vence:yyyy-MM-dd}. Motivo: {sol.MotivoProrroga}",
            EntidadTipo: "SolicitudInformacion", EntidadId: id.ToString()), ct);
        await PortalCiudadanoApi.AvisarProrrogaAsync(http, sol, ct);
        return Results.Ok(new { sol.Vence });
    }

    /// <summary>Solo se entregan documentos públicos (o versiones públicas, que siempre lo son).</summary>
    private static async Task<IResult> Adjuntar(Guid id, SolicitudAdjunto s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        var sol = await PropiaAsync(id, http, db, ct);
        if (sol is null) return Respuestas.NoEncontrado("La solicitud");
        if (!Abierta(sol.Estado)) return Respuestas.Error("La solicitud ya está cerrada.", 409);
        var (doc, error) = await EntregableAsync(s.Codigo, sol, http, db, acceso, ct);
        if (doc is null) return Respuestas.Validacion("codigo", error!);
        sol.Documentos.Add(new SolicitudDocumento { SolicitudId = sol.Id, DocumentoId = doc.Id, AgregadoEn = reloj.GetUtcNow() });
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "solicitud.documento", Descripcion: $"{doc.Codigo} se entregará con {sol.Codigo}.",
            EntidadTipo: "SolicitudInformacion", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>Valida que un documento pueda entregarse: visible para quien lo agrega, registrado, público y no repetido.</summary>
    private static async Task<(Documento? Doc, string? Error)> EntregableAsync(string codigo, SolicitudInformacion sol, HttpContext http, SgdiDbContext db,
        ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var (valido, docId) = await Disposicion.DocumentoVisibleAsync(codigo, http, db, acceso, ct);
        if (!valido || docId is null) return (null, "No hay un documento visible con ese código.");
        var doc = await db.Documentos.AsNoTracking().FirstAsync(d => d.Id == docId, ct);
        if (doc.Estado != EstadoDocumento.Registrado) return (null, "El documento está anulado.");
        if (doc.NivelAcceso != NivelesAcceso.Publico)
            return (null, "Solo se entregan documentos de nivel público. Para este, genere una versión pública con los datos tachados.");
        if (sol.Documentos.Any(d => d.DocumentoId == docId)) return (null, "El documento ya está en la respuesta.");
        return (doc, null);
    }

    /// <summary>
    /// Completa la entrega de una solicitud ya atendida (se respondió sin adjuntar o faltó algo): agrega los documentos,
    /// deja constancia en la bitácora y avisa al solicitante con un solo correo. No cambia la respuesta ni su fecha.
    /// </summary>
    private static async Task<IResult> Complementar(Guid id, SolicitudComplemento s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var sol = await PropiaAsync(id, http, db, ct);
        if (sol is null) return Respuestas.NoEncontrado("La solicitud");
        if (sol.Estado != EstadoSolicitud.Atendida) return Respuestas.Error("Solo se completa la entrega de solicitudes atendidas.", 409);
        var agregados = new List<Documento>();
        var errores = new Dictionary<string, string[]>();
        foreach (var codigo in s.Codigos.Select(c => c.Trim()).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var (doc, error) = await EntregableAsync(codigo, sol, http, db, acceso, ct);
            if (doc is null) { errores[codigo] = [error!]; continue; }
            sol.Documentos.Add(new SolicitudDocumento { SolicitudId = sol.Id, DocumentoId = doc.Id, AgregadoEn = reloj.GetUtcNow() });
            agregados.Add(doc);
        }
        if (agregados.Count == 0)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["codigos"] = errores.Count > 0 ? errores.Select(e => $"{e.Key}: {e.Value[0]}").ToArray() : ["Elija al menos un documento."] });
        await db.SaveChangesAsync(ct);
        var nota = string.IsNullOrWhiteSpace(s.Nota) ? null : s.Nota.Trim();
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "solicitud.complemento",
            Descripcion: $"Entrega completada de {sol.Codigo} después de la respuesta: {string.Join(", ", agregados.Select(d => d.Codigo))}.{(nota is null ? "" : " Nota: " + nota)}",
            EntidadTipo: "SolicitudInformacion", EntidadId: id.ToString(), Detalle: new { documentos = agregados.Select(d => d.Codigo), nota }), ct);
        await PortalCiudadanoApi.AvisarComplementoAsync(http, sol, agregados.Count, nota, ct);
        return Results.Ok(new { agregados = agregados.Select(d => d.Codigo), errores });
    }

    private static async Task<IResult> Quitar(Guid id, Guid documentoId, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var sol = await PropiaAsync(id, http, db, ct);
        if (sol is null) return Respuestas.NoEncontrado("La solicitud");
        if (!Abierta(sol.Estado)) return Respuestas.Error("La solicitud ya está cerrada.", 409);
        var x = sol.Documentos.FirstOrDefault(d => d.DocumentoId == documentoId);
        if (x is null) return Respuestas.NoEncontrado("El documento");
        sol.Documentos.Remove(x);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Responder(Guid id, SolicitudRespuesta s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var sol = await PropiaAsync(id, http, db, ct);
        if (sol is null) return Respuestas.NoEncontrado("La solicitud");
        if (!Abierta(sol.Estado)) return Respuestas.Error("La solicitud ya está cerrada.", 409);
        if (s.Resultado != ResultadoSolicitud.Concedida && (s.Fundamento is null || s.Fundamento.Trim().Length < 10))
            return Respuestas.Validacion("fundamento", "Indique el fundamento legal de la denegatoria o de la entrega parcial.");
        var (valido, respuestaDoc) = await Disposicion.DocumentoVisibleAsync(s.DocumentoRespuesta, http, db, acceso, ct);
        if (!valido) return Respuestas.Validacion("documentoRespuesta", "No hay un documento visible con ese código.");
        var ahora = reloj.GetUtcNow();
        sol.Resultado = s.Resultado; sol.Respuesta = s.Respuesta.Trim(); sol.Fundamento = s.Fundamento?.Trim(); sol.DocumentoRespuestaId = respuestaDoc;
        sol.RespondidaEn = ahora; sol.RespondidaPor = http.User.IdObligatorio();
        sol.Estado = s.Resultado is ResultadoSolicitud.Denegada or ResultadoSolicitud.Inadmisible ? EstadoSolicitud.Rechazada : EstadoSolicitud.Atendida;
        await db.SaveChangesAsync(ct);
        var hoy = await HoyAsync(parametros, reloj, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "solicitud.respuesta", Severidad: hoy > sol.Vence ? SeveridadEvento.Media : SeveridadEvento.Info,
            Descripcion: $"Respuesta de {sol.Codigo}: {s.Resultado}{(hoy > sol.Vence ? $" (fuera de plazo: vencía el {sol.Vence:yyyy-MM-dd})" : "")}; {sol.Documentos.Count} documento(s) entregado(s).",
            EntidadTipo: "SolicitudInformacion", EntidadId: id.ToString()), ct);
        await PortalCiudadanoApi.AvisarRespuestaAsync(http, sol, ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Genera (o renueva) la clave para que la persona consulte su solicitud en el portal sin cuenta. Se muestra una sola vez y,
    /// si hay correo, se le envía. Renovarla invalida la anterior.
    /// </summary>
    private static async Task<IResult> ClaveConsulta(Guid id, string? formato, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, IServicioParametros parametros, CancellationToken ct)
    {
        var sol = await db.Solicitudes.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (sol is null) return Respuestas.NoEncontrado("La solicitud");
        var renovada = sol.ClaveConsultaHuella is not null;
        var (clave, huella) = PortalCiudadanoApi.NuevaClave(sol.Codigo);
        sol.ClaveConsultaHuella = huella;
        await db.SaveChangesAsync(ct);
        var enviada = await PortalCiudadanoApi.EnviarClaveAsync(http, sol, clave, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, renovada ? "solicitud.clave_renovada" : "solicitud.clave_generada",
            Descripcion: $"{(renovada ? "Renovación" : "Generación")} de la clave de consulta sin cuenta de {sol.Codigo}{(enviada ? ", enviada al correo del solicitante" : "")}.",
            EntidadTipo: "SolicitudInformacion", EntidadId: sol.Id.ToString()), ct);
        if (formato == "pdf")
        {
            var pdf = await ComprobanteConsulta.GenerarAsync(parametros, new ComprobanteConsulta.Datos("Comprobante de solicitud de información", sol.Codigo,
                PortalCiudadanoApi.Formato(clave), sol.CreadoEn, [("Solicitante", sol.SolicitanteNombre), ("Asunto", sol.Asunto), ("Vence", sol.Vence.ToString("dd/MM/yyyy"))]), ct);
            return Results.File(pdf, "application/pdf", $"comprobante-{sol.Codigo}.pdf");
        }
        return Results.Ok(new { sol.Codigo, clave = PortalCiudadanoApi.Formato(clave), enviada, renovada });
    }

    /// <summary>Descarga de un archivo que la persona adjuntó en el portal (solo quien puede ver la solicitud). Queda en la bitácora.</summary>
    private static async Task<IResult> DescargarAdjunto(Guid id, Guid adjunto, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var visibles = await VisiblesAsync(http, db, ct);
        if (!await visibles.AnyAsync(s => s.Id == id, ct)) return Respuestas.NoEncontrado("La solicitud");
        var a = await db.AdjuntosSolicitud.AsNoTracking().FirstOrDefaultAsync(x => x.Id == adjunto && x.SolicitudId == id, ct);
        if (a is null) return Respuestas.NoEncontrado("El adjunto");
        var bytes = await almacenamiento.LeerArchivoAsync(a.Archivo, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "solicitud.adjunto_descarga",
            Descripcion: $"Descarga del adjunto «{a.NombreArchivo}» de la solicitud.", EntidadTipo: "SolicitudInformacion", EntidadId: id.ToString()), ct);
        http.Response.Headers.CacheControl = "no-store";
        return Results.File(bytes, a.TipoContenido, a.NombreArchivo);
    }

    private static async Task<IResult> Desistir(Guid id, SolicitudDesistir s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var sol = await db.Solicitudes.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (sol is null) return Respuestas.NoEncontrado("La solicitud");
        if (!Abierta(sol.Estado)) return Respuestas.Error("La solicitud ya está cerrada.", 409);
        sol.Estado = EstadoSolicitud.Desistida; sol.Respuesta = s.Motivo.Trim(); sol.RespondidaEn = reloj.GetUtcNow(); sol.RespondidaPor = http.User.IdObligatorio();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "solicitud.desistimiento", Descripcion: $"Desistimiento de {sol.Codigo}: {sol.Respuesta}",
            EntidadTipo: "SolicitudInformacion", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Exportar(SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct, int? anio = null)
    {
        var q = db.Solicitudes.AsNoTracking();
        if (anio is { } a) { var d = new DateTimeOffset(a, 1, 1, 0, 0, 0, TimeSpan.Zero); q = q.Where(s => s.RecibidaEn >= d && s.RecibidaEn < d.AddYears(1)); }
        var filas = await q.OrderBy(s => s.Codigo).Select(s => new { s.Codigo, s.Tipo, s.SolicitanteNombre, s.Asunto, s.RecibidaEn, s.Vence, s.ProrrogaDias, s.Estado, s.Resultado, s.RespondidaEn,
            Unidad = s.Unidad != null ? s.Unidad.Nombre : null, Documentos = s.Documentos.Count }).ToListAsync(ct);
        static string C(string? v) => CsvSeguro.Celda(v);
        var sb = new StringBuilder("Código;Tipo;Solicitante;Asunto;Recibida;Vence;Prórroga (días);Estado;Resultado;Respondida;En plazo;Unidad;Documentos entregados\r\n");
        foreach (var s in filas)
        {
            var enPlazo = s.RespondidaEn is { } r ? (DateOnly.FromDateTime(r.UtcDateTime) <= s.Vence ? "Sí" : "No") : "";
            sb.Append(string.Join(';', C(s.Codigo), C(NombreTipo(s.Tipo)), C(s.SolicitanteNombre), C(s.Asunto), s.RecibidaEn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                s.Vence.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), s.ProrrogaDias, s.Estado, s.Resultado?.ToString() ?? "",
                s.RespondidaEn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "", enPlazo, C(s.Unidad), s.Documentos)).Append("\r\n");
        }
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "solicitud.exportacion", Descripcion: $"Exportación de {filas.Count} solicitudes."), ct);
        return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv; charset=utf-8", "solicitudes.csv");
    }

    // ───────────── Días no hábiles ─────────────

    private static async Task<IResult> Feriados(SgdiDbContext db, CancellationToken ct)
        => Results.Ok(await db.Feriados.AsNoTracking().OrderBy(f => f.Anual ? 0 : 1).ThenBy(f => f.Fecha).Select(f => new { f.Id, f.Fecha, f.Nombre, f.Anual }).ToListAsync(ct));

    /// <summary>Agrega los feriados de Costa Rica que falten: los fijos (anuales) y Jueves y Viernes Santo del año indicado.</summary>
    private static async Task<IResult> PrecargarFeriados(int anio, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var actual = reloj.GetUtcNow().Year;
        if (anio < actual - 1 || anio > actual + 2) return Respuestas.Validacion("anio", $"Indique un año entre {actual - 1} y {actual + 2}.");
        var nuevos = FeriadosCostaRica.Faltantes(anio, await db.Feriados.AsNoTracking().ToListAsync(ct));
        if (nuevos.Count == 0) return Results.Ok(new { agregados = 0, nombres = Array.Empty<string>() });
        db.Feriados.AddRange(nuevos);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "feriado.precarga",
            Descripcion: $"Se agregaron {nuevos.Count} feriado(s) de Costa Rica para {anio}: {string.Join(", ", nuevos.Select(n => n.Nombre))}.", EntidadTipo: "Feriado"), ct);
        return Results.Ok(new { agregados = nuevos.Count, nombres = nuevos.Select(n => $"{n.Nombre} ({n.Fecha:dd/MM})") });
    }

    private static async Task<IResult> CrearFeriado(FeriadoNuevo s, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var existentes = await db.Feriados.AsNoTracking().ToListAsync(ct);
        if (existentes.Any(f => f.Fecha == s.Fecha || f.Anual && s.Anual && f.Fecha.Month == s.Fecha.Month && f.Fecha.Day == s.Fecha.Day))
            return Respuestas.Validacion("fecha", "Ese día ya está registrado.");
        var f = new Feriado { Fecha = s.Fecha, Nombre = s.Nombre.Trim(), Anual = s.Anual };
        db.Feriados.Add(f);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "calendario.feriado",
            Descripcion: $"Día no hábil: {f.Nombre} ({(f.Anual ? $"cada {f.Fecha:dd/MM}" : f.Fecha.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))})."), ct);
        return Results.Created($"/api/feriados/{f.Id}", new { f.Id });
    }

    private static async Task<IResult> BorrarFeriado(Guid id, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var f = await db.Feriados.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (f is null) return Respuestas.NoEncontrado("El día");
        db.Feriados.Remove(f);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "calendario.feriado_baja", Descripcion: $"Se quita el día no hábil {f.Nombre}."), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Vencimiento(SgdiDbContext db, IServicioParametros parametros, CancellationToken ct, DateOnly? desde = null, int dias = 10, TipoSolicitud? tipo = null)
    {
        if (dias is < 0 or > 365) return Respuestas.Validacion("dias", "Entre 0 y 365.");
        var plazo = tipo is { } t ? await PlazoAsync(t, parametros, ct) : dias;
        var inicio = desde ?? DateOnly.FromDateTime(DateTime.UtcNow);
        return Results.Ok(new { Desde = inicio, Dias = plazo, Vence = CalendarioHabil.Sumar(inicio, plazo, await db.Feriados.AsNoTracking().ToListAsync(ct)) });
    }
}
