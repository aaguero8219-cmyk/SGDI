using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Produccion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Oficina;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudCircularMinuta(DateOnly? Hasta, [MaxLength(1000)] string? Mensaje);

public sealed record SolicitudObservacionMinuta(TipoObservacionMinuta Tipo, int? Bloque, [MaxLength(BloquesCuerpo.MaximoTexto)] string? TextoOriginal,
    [MaxLength(BloquesCuerpo.MaximoTexto)] string? TextoPropuesto, [MaxLength(2000)] string? Motivo);

public sealed record SolicitudResolverObservacion([MaxLength(BloquesCuerpo.MaximoTexto)] string? Texto, bool Manual, [MaxLength(2000)] string? Respuesta);

public sealed record SolicitudCuerpoMinuta([MaxLength(RedaccionFormulario.MaximoHtml)] string? CuerpoHtml, int Revision);

/// <summary>Participante que revisó el texto y no tiene (más) observaciones.</summary>
public sealed record ConformidadMinuta(Guid UsuarioId, string Nombre, DateTimeOffset En);

/// <summary>
/// Revisión del cuerpo de la minuta por los participantes. El cuerpo solo lo cambia directamente la jefatura de la unidad
/// (si la unidad no tiene jefatura vigente, quien preparó la minuta). Las demás personas proponen cambios por párrafo o
/// comentarios generales; la jefatura los aprueba (pasan al documento) o los descarta. No se envía a firma ni se emite con
/// observaciones pendientes.
/// </summary>
public static partial class ActasReunionApi
{
    private const int MaximoPendientesPorPersona = 60;
    internal const string SoloJefatura = "El cuerpo de la minuta solo lo modifica la jefatura: proponga el cambio como observación desde la revisión de la minuta.";

    /// <summary>Qué puede hacer una persona en la revisión de una minuta.</summary>
    internal sealed record RolMinuta(bool Creador, bool Jefatura, bool Participante)
    {
        public bool Alguno => Creador || Jefatura || Participante;
    }

    private static void MapearObservaciones(RouteGroupBuilder g)
    {
        g.MapGet("/revisiones", Revisiones).RequierePermiso(Permisos.DocumentosVer);
        g.MapGet("/de-borrador/{borradorId:guid}", DeBorrador).RequierePermiso(Permisos.DocumentosVer);
        g.MapGet("/{id:guid}/revision", VerRevision).RequierePermiso(Permisos.DocumentosVer);
        g.MapPost("/{id:guid}/circular", Circular).RequierePermiso(Permisos.DocumentosVer);
        g.MapPost("/{id:guid}/observaciones", Observar).RequierePermiso(Permisos.DocumentosVer);
        g.MapPost("/{id:guid}/observaciones/{oid:guid}/retirar", Retirar).RequierePermiso(Permisos.DocumentosVer);
        g.MapPost("/{id:guid}/observaciones/{oid:guid}/aprobar", Aprobar).RequierePermiso(Permisos.DocumentosVer);
        g.MapPost("/{id:guid}/observaciones/{oid:guid}/descartar", Descartar).RequierePermiso(Permisos.DocumentosVer);
        g.MapPost("/{id:guid}/conforme", Conforme).RequierePermiso(Permisos.DocumentosVer);
        g.MapPut("/{id:guid}/cuerpo", GuardarCuerpo).RequierePermiso(Permisos.DocumentosVer);
    }

    // ── Quién es quién ──

    /// <summary>
    /// Jefaturas vigentes de la unidad de la minuta (también quienes tienen la unidad como adicional). Sin jefatura vigente, quien
    /// preparó la minuta hace sus veces para que la revisión no se trabe.
    /// </summary>
    internal static async Task<List<Guid>> JefaturasMinutaAsync(SgdiDbContext db, ActaReunion a, DateTimeOffset ahora, CancellationToken ct)
    {
        var unidad = a.UnidadId ?? await db.Usuarios.AsNoTracking().Where(u => u.Id == a.CreadoPor).Select(u => u.UnidadId).FirstOrDefaultAsync(ct);
        if (unidad is null) return [a.CreadoPor];
        var filas = await db.UsuariosRoles.AsNoTracking()
            .Where(r => r.Rol!.Codigo == RolesSistema.Jefatura && r.Rol.Activo && r.Usuario!.Activo
                && (r.Usuario.UnidadId == unidad || r.Usuario.UnidadesAdicionales.Any(x => x.UnidadId == unidad)))
            .Select(r => new { r.UsuarioId, r.VigenteHasta }).ToListAsync(ct);
        var lista = filas.Where(f => f.VigenteHasta is null || f.VigenteHasta > ahora).Select(f => f.UsuarioId).Distinct().ToList();
        return lista.Count > 0 ? lista : [a.CreadoPor];
    }

    internal static async Task<RolMinuta> RolAsync(SgdiDbContext db, ActaReunion a, Guid yo, DateTimeOffset ahora, CancellationToken ct)
        => new(a.CreadoPor == yo, (await JefaturasMinutaAsync(db, a, ahora, ct)).Contains(yo), Participantes(a).Any(p => p.UsuarioId == yo));

    /// <summary>El cuerpo de un borrador lo puede cambiar directamente esta persona (no es de una minuta, o es su jefatura).</summary>
    internal static async Task<bool> CuerpoLibreAsync(SgdiDbContext db, Guid borradorId, Guid yo, DateTimeOffset ahora, CancellationToken ct)
    {
        var a = await db.ActasReunion.AsNoTracking().FirstOrDefaultAsync(x => x.BorradorId == borradorId, ct);
        return a is null || (await JefaturasMinutaAsync(db, a, ahora, ct)).Contains(yo);
    }

    /// <summary>Observaciones pendientes de la minuta del borrador (0 si no es de una minuta).</summary>
    internal static Task<int> PendientesAsync(SgdiDbContext db, Guid borradorId, CancellationToken ct)
        => db.ObservacionesMinuta.CountAsync(o => o.Estado == EstadoObservacionMinuta.Pendiente
            && db.ActasReunion.Any(a => a.Id == o.ActaId && a.BorradorId == borradorId), ct);

    internal static string MensajePendientes(int n)
        => $"La minuta tiene {n} observación(es) de participantes sin resolver: la jefatura debe aprobarlas o descartarlas antes de enviarla a firma.";

    private static async Task<(ActaReunion? A, Borrador? B, RolMinuta? Rol, IResult? Error)> CargarRevisionAsync(Guid id, HttpContext http, SgdiDbContext db,
        TimeProvider reloj, CancellationToken ct, bool seguimiento = true)
    {
        var yo = http.User.IdObligatorio();
        var a = seguimiento ? await db.ActasReunion.FirstOrDefaultAsync(x => x.Id == id, ct) : await db.ActasReunion.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return (null, null, null, Respuestas.NoEncontrado("La minuta"));
        var rol = await RolAsync(db, a, yo, reloj.GetUtcNow(), ct);
        // Los participantes la ven cuando se les envía; la jefatura, desde que hay documento.
        var ve = rol.Creador || (rol.Jefatura && a.Estado is EstadoActaReunion.EnDocumento or EstadoActaReunion.Archivada)
            || (rol.Participante && a.CirculadaEn is not null);
        if (!ve) return (null, null, null, Respuestas.NoEncontrado("La minuta"));
        var b = seguimiento ? await db.Borradores.FirstAsync(x => x.Id == a.BorradorId, ct) : await db.Borradores.AsNoTracking().FirstAsync(x => x.Id == a.BorradorId, ct);
        return (a, b, rol, null);
    }

    /// <summary>El documento admite cambios: la minuta está en el documento y el borrador sigue en redacción.</summary>
    private static bool EnRedaccion(ActaReunion a, Borrador b)
        => a.Estado == EstadoActaReunion.EnDocumento && b.Estado is EstadoBorrador.Borrador or EstadoBorrador.Devuelto && b.CuerpoHtml is not null;

    private static List<ConformidadMinuta> Conformidades(ActaReunion a)
        => string.IsNullOrWhiteSpace(a.Conformidades) ? [] : JsonSerializer.Deserialize<List<ConformidadMinuta>>(a.Conformidades, Json) ?? [];

    private static async Task<string> NombreAsync(SgdiDbContext db, Guid id, CancellationToken ct)
        => await db.Usuarios.AsNoTracking().Where(u => u.Id == id).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct) ?? "Una persona";

    private static string Enlace(Guid id) => $"/actas-reunion/{id}/revision";

    // ── Consultas ──

    /// <summary>Minutas que esperan la revisión de la persona: como participante (enviadas a observaciones) o como jefatura (en el documento).</summary>
    private static async Task<IResult> Revisiones(HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var ahora = reloj.GetUtcNow();
        var texto = yo.ToString();
        var esJefatura = await db.UsuariosRoles.AsNoTracking()
            .AnyAsync(r => r.UsuarioId == yo && r.Rol!.Codigo == RolesSistema.Jefatura && r.Rol.Activo && (r.VigenteHasta == null || r.VigenteHasta > ahora), ct);
        var unidades = new List<Guid?>();
        if (esJefatura)
        {
            unidades.Add(await db.Usuarios.AsNoTracking().Where(u => u.Id == yo).Select(u => u.UnidadId).FirstOrDefaultAsync(ct));
            unidades.AddRange(await db.Set<UsuarioUnidad>().AsNoTracking().Where(x => x.UsuarioId == yo).Select(x => (Guid?)x.UnidadId).ToListAsync(ct));
            unidades.RemoveAll(u => u is null);
        }
        var candidatas = await db.ActasReunion.AsNoTracking()
            .Where(a => a.Estado == EstadoActaReunion.EnDocumento && a.CreadoPor != yo
                && ((a.CirculadaEn != null && a.Participantes.Contains(texto)) || (a.UnidadId != null && unidades.Contains(a.UnidadId))))
            .OrderByDescending(a => a.CirculadaEn ?? a.CreadoEn).Take(100).ToListAsync(ct);
        var lista = new List<object>();
        foreach (var a in candidatas)
        {
            var rol = await RolAsync(db, a, yo, ahora, ct);
            if (!rol.Jefatura && !(rol.Participante && a.CirculadaEn is not null)) continue;
            var pendientes = await db.ObservacionesMinuta.CountAsync(o => o.ActaId == a.Id && o.Estado == EstadoObservacionMinuta.Pendiente, ct);
            var mias = await db.ObservacionesMinuta.CountAsync(o => o.ActaId == a.Id && o.UsuarioId == yo && o.Estado != EstadoObservacionMinuta.Retirada, ct);
            lista.Add(new
            {
                a.Id, a.Titulo, a.Fecha, a.CirculadaEn, a.ObservacionesHasta, jefatura = rol.Jefatura, pendientes, mias,
                conforme = Conformidades(a).Any(c => c.UsuarioId == yo),
                preparo = await NombreAsync(db, a.CreadoPor, ct),
            });
        }
        return Results.Ok(lista);
    }

    /// <summary>Si el borrador es de una minuta: a qué minuta pertenece y si la persona puede cambiar el cuerpo directamente.</summary>
    private static async Task<IResult> DeBorrador(Guid borradorId, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var a = await db.ActasReunion.AsNoTracking().FirstOrDefaultAsync(x => x.BorradorId == borradorId, ct);
        if (a is null) return Results.Ok(new { minuta = false });
        var rol = await RolAsync(db, a, yo, reloj.GetUtcNow(), ct);
        if (!rol.Alguno && !await db.Borradores.AnyAsync(b => b.Id == borradorId && (b.AutorId == yo || b.Remitentes != null && b.Remitentes.Contains(yo.ToString())), ct))
            return Results.Ok(new { minuta = false });
        var pendientes = await db.ObservacionesMinuta.CountAsync(o => o.ActaId == a.Id && o.Estado == EstadoObservacionMinuta.Pendiente, ct);
        return Results.Ok(new { minuta = true, actaId = a.Id, cuerpoLibre = rol.Jefatura, circulada = a.CirculadaEn is not null, pendientes });
    }

    private static async Task<IResult> VerRevision(Guid id, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var (a, b, rol, error) = await CargarRevisionAsync(id, http, db, reloj, ct, seguimiento: false);
        if (a is null) return error!;
        var jefaturas = await JefaturasMinutaAsync(db, a, reloj.GetUtcNow(), ct);
        var nombresJefatura = await db.Usuarios.AsNoTracking().Where(u => jefaturas.Contains(u.Id)).OrderBy(u => u.NombreCompleto).Select(u => u.NombreCompleto).ToListAsync(ct);
        var observaciones = await db.ObservacionesMinuta.AsNoTracking().Where(o => o.ActaId == a.Id && o.Estado != EstadoObservacionMinuta.Retirada)
            .OrderBy(o => o.CreadoEn).ToListAsync(ct);
        var editable = EnRedaccion(a, b!);
        var conformes = Conformidades(a);
        // La jefatura resuelve: no figura entre quienes revisan.
        var internos = Participantes(a).Where(p => p.UsuarioId is { } u && !jefaturas.Contains(u)).ToList();
        return Results.Ok(new
        {
            a.Id, a.Titulo, a.Fecha, a.HoraInicio, a.Lugar, a.Modalidad, a.Estado, a.BorradorId, a.CirculadaEn, a.ObservacionesHasta, yo,
            documento = new { estado = b!.Estado, b.Revision, b.CuerpoHtml, enWord = b.CuerpoWord is not null },
            editable,
            rol = new { rol!.Creador, rol.Jefatura, rol.Participante },
            puedeCircular = editable && (rol.Creador || rol.Jefatura),
            puedeObservar = editable && !rol.Jefatura && (rol.Creador || a.CirculadaEn is not null),
            puedeResolver = rol.Jefatura,
            jefaturas = nombresJefatura,
            participantes = internos.Select(p => new
            {
                id = p.UsuarioId, p.Nombre, p.Asistencia,
                observaciones = observaciones.Count(o => o.UsuarioId == p.UsuarioId),
                conforme = conformes.FirstOrDefault(c => c.UsuarioId == p.UsuarioId)?.En,
            }),
            observaciones = observaciones.Select(o => new
            {
                o.Id, o.UsuarioId, o.Nombre, o.Tipo, o.Bloque, o.TextoOriginal, o.TextoPropuesto, o.Motivo, o.Estado, o.Respuesta, o.TextoAplicado,
                o.AplicadaAMano, o.ResueltoPorNombre, o.ResueltoEn, o.CreadoEn, mia = o.UsuarioId == yo,
            }),
        });
    }

    // ── Envío a los participantes ──

    private static async Task<IResult> Circular(Guid id, SolicitudCircularMinuta s, HttpContext http, SgdiDbContext db, ServicioNotificaciones avisos,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var (a, b, rol, error) = await CargarRevisionAsync(id, http, db, reloj, ct);
        if (a is null) return error!;
        if (!rol!.Creador && !rol.Jefatura) return Respuestas.Error("La envían a revisión quien preparó la minuta o la jefatura.", 403);
        if (!EnRedaccion(a, b!)) return Respuestas.Error("El documento de la minuta ya no está en redacción.", 409);
        var hoy = DateOnly.FromDateTime(reloj.GetLocalNow().DateTime);
        if (s.Hasta is { } h && (h < hoy || h > hoy.AddDays(60))) return Respuestas.Validacion("hasta", "El plazo debe ser entre hoy y los próximos 60 días.");
        var reenvio = a.CirculadaEn is not null;
        a.CirculadaEn = reloj.GetUtcNow();
        a.ObservacionesHasta = s.Hasta;
        await db.SaveChangesAsync(ct);
        var destino = Participantes(a).Where(p => p.UsuarioId is not null).Select(p => p.UsuarioId!.Value).Distinct().ToList();
        var plazo = s.Hasta is { } d ? $" Plazo: {d:dd/MM/yyyy}." : "";
        var mensaje = (s.Mensaje?.Trim() is { Length: > 0 } m ? m + " " : "") + "Revise el texto y proponga ajustes si hace falta: la jefatura los aprueba antes de que pasen al documento." + plazo;
        await avisos.AUsuariosAsync(destino, new Aviso("acta_reunion.observaciones",
            reenvio ? $"Minuta actualizada para sus observaciones: {a.Titulo}" : $"Minuta para sus observaciones: {a.Titulo}", mensaje, Enlace(a.Id)), yo, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acta_reunion.circulada",
            Descripcion: $"La minuta «{a.Titulo}» se envió a {destino.Count(x => x != yo)} participante(s) para observaciones.", EntidadTipo: "ActaReunion", EntidadId: a.Id.ToString()), ct);
        return Results.Ok(new { a.CirculadaEn, a.ObservacionesHasta });
    }

    // ── Observaciones ──

    private static async Task<IResult> Observar(Guid id, SolicitudObservacionMinuta s, HttpContext http, SgdiDbContext db, ServicioNotificaciones avisos,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var (a, b, rol, error) = await CargarRevisionAsync(id, http, db, reloj, ct);
        if (a is null) return error!;
        if (rol!.Jefatura) return Respuestas.Error("La jefatura cambia el cuerpo directamente: no necesita hacer observaciones.", 409);
        if (!rol.Creador && a.CirculadaEn is null) return Respuestas.Error("La minuta todavía no se ha enviado a observaciones.", 409);
        if (!EnRedaccion(a, b!)) return Respuestas.Error("El documento de la minuta ya no recibe observaciones.", 409);
        if (await db.ObservacionesMinuta.CountAsync(o => o.ActaId == a.Id && o.UsuarioId == yo && o.Estado == EstadoObservacionMinuta.Pendiente, ct) >= MaximoPendientesPorPersona)
            return Respuestas.Error($"Tiene {MaximoPendientesPorPersona} observaciones pendientes: espere a que la jefatura las resuelva.", 409);
        var propuesto = s.TextoPropuesto?.Replace("\r", "").Trim();
        var motivo = s.Motivo?.Trim() is { Length: > 0 } mo ? mo : null;
        string? original = null;
        if (s.Tipo == TipoObservacionMinuta.General)
        {
            if (string.IsNullOrWhiteSpace(propuesto)) return Respuestas.Validacion("textoPropuesto", "Escriba la observación.");
        }
        else
        {
            if (b!.CuerpoWord is not null) return Respuestas.Error("El cuerpo se trabaja en Word: haga una observación general.", 409);
            var bloques = BloquesCuerpo.Listar(b.CuerpoHtml);
            if (s.Bloque is not { } i || i < 0 || i >= bloques.Count) return Respuestas.Validacion("bloque", "Elija el párrafo al que se refiere.");
            original = bloques[i].Texto;
            if (s.TextoOriginal is not null && BloquesCuerpo.Normalizar(s.TextoOriginal) != BloquesCuerpo.Normalizar(original))
                return Respuestas.Error("El documento cambió mientras escribía: recargue la minuta y vuelva a proponer el cambio.", 409);
            switch (s.Tipo)
            {
                case TipoObservacionMinuta.Cambio when string.IsNullOrWhiteSpace(propuesto):
                    return Respuestas.Validacion("textoPropuesto", "Escriba cómo debe quedar el párrafo (o proponga quitarlo).");
                case TipoObservacionMinuta.Cambio when BloquesCuerpo.Normalizar(propuesto) == BloquesCuerpo.Normalizar(original):
                    return Respuestas.Validacion("textoPropuesto", "El texto propuesto es igual al actual.");
                case TipoObservacionMinuta.Agregar when string.IsNullOrWhiteSpace(propuesto):
                    return Respuestas.Validacion("textoPropuesto", "Escriba el texto que se agrega.");
                case TipoObservacionMinuta.Agregar when bloques[i].Etiqueta is "td" or "th":
                    return Respuestas.Validacion("tipo", "En una tabla no se agregan párrafos: proponga el cambio de la celda.");
                case TipoObservacionMinuta.Eliminar:
                    propuesto = null;
                    break;
            }
        }
        var nombre = await NombreAsync(db, yo, ct);
        var o = new ObservacionMinuta
        {
            ActaId = a.Id, UsuarioId = yo, Nombre = nombre, Tipo = s.Tipo, Bloque = s.Tipo == TipoObservacionMinuta.General ? null : s.Bloque,
            TextoOriginal = original, TextoPropuesto = propuesto, Motivo = motivo, Estado = EstadoObservacionMinuta.Pendiente, CreadoEn = reloj.GetUtcNow(),
        };
        db.ObservacionesMinuta.Add(o);
        // Quien observa deja de estar «conforme» hasta que se resuelva.
        var conformes = Conformidades(a);
        if (conformes.RemoveAll(c => c.UsuarioId == yo) > 0) a.Conformidades = JsonSerializer.Serialize(conformes, Json);
        await db.SaveChangesAsync(ct);
        var que = s.Tipo switch
        {
            TipoObservacionMinuta.Cambio => "un cambio en un párrafo",
            TipoObservacionMinuta.Agregar => "agregar un párrafo",
            TipoObservacionMinuta.Eliminar => "quitar un párrafo",
            _ => "una observación general",
        };
        await avisos.AUsuariosAsync(await JefaturasMinutaAsync(db, a, reloj.GetUtcNow(), ct), new Aviso("acta_reunion.observacion",
            $"Observación a la minuta: {a.Titulo}", $"{nombre} propone {que}. Apruébela para que pase al documento o descártela.", Enlace(a.Id)), yo, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acta_reunion.observacion",
            Descripcion: $"{nombre} propuso {que} en la minuta «{a.Titulo}».", EntidadTipo: "ActaReunion", EntidadId: a.Id.ToString(), Detalle: new { observacion = o.Id, tipo = s.Tipo.ToString() }), ct);
        return Results.Ok(new { o.Id });
    }

    private static async Task<IResult> Retirar(Guid id, Guid oid, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var (a, _, _, error) = await CargarRevisionAsync(id, http, db, reloj, ct);
        if (a is null) return error!;
        var o = await db.ObservacionesMinuta.FirstOrDefaultAsync(x => x.Id == oid && x.ActaId == a.Id && x.UsuarioId == yo, ct);
        if (o is null) return Respuestas.NoEncontrado("La observación");
        if (o.Estado != EstadoObservacionMinuta.Pendiente) return Respuestas.Error("La observación ya se resolvió.", 409);
        o.Estado = EstadoObservacionMinuta.Retirada;
        o.ModificadoEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Aprobar(Guid id, Guid oid, SolicitudResolverObservacion s, HttpContext http, SgdiDbContext db, ServicioNotificaciones avisos,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
        => await ResolverAsync(id, oid, s, aprobar: true, http, db, avisos, bitacora, reloj, ct);

    private static async Task<IResult> Descartar(Guid id, Guid oid, SolicitudResolverObservacion s, HttpContext http, SgdiDbContext db, ServicioNotificaciones avisos,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
        => await ResolverAsync(id, oid, s, aprobar: false, http, db, avisos, bitacora, reloj, ct);

    private static async Task<IResult> ResolverAsync(Guid id, Guid oid, SolicitudResolverObservacion s, bool aprobar, HttpContext http, SgdiDbContext db,
        ServicioNotificaciones avisos, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var (a, b, rol, error) = await CargarRevisionAsync(id, http, db, reloj, ct);
        if (a is null) return error!;
        if (!rol!.Jefatura) return Respuestas.Error("Solo la jefatura aprueba o descarta las observaciones de la minuta.", 403);
        var o = await db.ObservacionesMinuta.FirstOrDefaultAsync(x => x.Id == oid && x.ActaId == a.Id, ct);
        if (o is null) return Respuestas.NoEncontrado("La observación");
        if (o.Estado != EstadoObservacionMinuta.Pendiente) return Respuestas.Error("La observación ya se resolvió.", 409);
        var respuesta = s.Respuesta?.Trim() is { Length: > 0 } r ? r : null;
        if (aprobar)
        {
            if (!EnRedaccion(a, b!)) return Respuestas.Error("El documento de la minuta ya no está en redacción: no se le pueden aplicar cambios.", 409);
            var aMano = s.Manual || o.Tipo == TipoObservacionMinuta.General;
            if (!aMano)
            {
                if (b!.CuerpoWord is not null) return Respuestas.Error("El cuerpo se trabaja en Word: incorpore el cambio allí y márquela como aprobada.", 409, extra: new Dictionary<string, object?> { ["conflicto"] = true });
                var texto = o.Tipo == TipoObservacionMinuta.Eliminar ? null : (s.Texto?.Replace("\r", "").Trim() is { Length: > 0 } t ? t : o.TextoPropuesto);
                var res = BloquesCuerpo.Aplicar(b.CuerpoHtml, o.Tipo.ToString(), o.Bloque ?? -1, o.TextoOriginal ?? "", texto);
                if (res.Html is null)
                    return Respuestas.Error(res.Error!, 409, extra: new Dictionary<string, object?> { ["conflicto"] = res.Conflicto });
                var html = CuerpoHtml.Depurar(res.Html);
                if (html.Length > RedaccionFormulario.MaximoHtml) return Respuestas.Error("El cuerpo quedaría demasiado grande.", 409);
                var plano = CuerpoHtml.Texto(html);
                b.CuerpoHtml = html;
                b.Cuerpo = plano.Length > 100000 ? plano[..100000] : plano;
                b.Revision++;
                o.TextoAplicado = texto;
            }
            o.AplicadaAMano = aMano;
            o.Estado = EstadoObservacionMinuta.Aprobada;
        }
        else o.Estado = EstadoObservacionMinuta.Descartada;
        var ahora = reloj.GetUtcNow();
        o.Respuesta = respuesta;
        o.ResueltoPorId = yo;
        o.ResueltoPorNombre = await NombreAsync(db, yo, ct);
        o.ResueltoEn = ahora;
        o.ModificadoEn = ahora;
        await db.SaveChangesAsync(ct);
        if (o.UsuarioId != yo)
            await avisos.AUsuariosAsync([o.UsuarioId], new Aviso("acta_reunion.observacion_resuelta",
                aprobar ? $"Su observación a la minuta «{a.Titulo}» fue aprobada" : $"Su observación a la minuta «{a.Titulo}» fue descartada",
                respuesta ?? (aprobar ? "El cambio pasó al documento de la minuta." : "El cambio no se incorporó al documento."), Enlace(a.Id)), yo, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, aprobar ? "acta_reunion.observacion_aprobada" : "acta_reunion.observacion_descartada",
            Descripcion: $"{o.ResueltoPorNombre} {(aprobar ? "aprobó" : "descartó")} la observación de {o.Nombre} a la minuta «{a.Titulo}».",
            EntidadTipo: "ActaReunion", EntidadId: a.Id.ToString(), Detalle: new { observacion = o.Id, aMano = o.AplicadaAMano }), ct);
        return Results.Ok(new { o.Estado, revision = b!.Revision, cuerpoHtml = b.CuerpoHtml });
    }

    private static async Task<IResult> Conforme(Guid id, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var (a, b, rol, error) = await CargarRevisionAsync(id, http, db, reloj, ct);
        if (a is null) return error!;
        if (rol!.Jefatura || !rol.Participante) return Respuestas.Error("La conformidad la dan los participantes.", 409);
        if (!EnRedaccion(a, b!)) return Respuestas.Error("El documento de la minuta ya no está en redacción.", 409);
        var lista = Conformidades(a);
        lista.RemoveAll(c => c.UsuarioId == yo);
        lista.Add(new ConformidadMinuta(yo, await NombreAsync(db, yo, ct), reloj.GetUtcNow()));
        a.Conformidades = JsonSerializer.Serialize(lista, Json);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    /// <summary>La jefatura cambia el cuerpo directamente.</summary>
    private static async Task<IResult> GuardarCuerpo(Guid id, SolicitudCuerpoMinuta s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        var (a, b, rol, error) = await CargarRevisionAsync(id, http, db, reloj, ct);
        if (a is null) return error!;
        if (!rol!.Jefatura) return Respuestas.Error("El cuerpo de la minuta solo lo modifica la jefatura: proponga el cambio como observación.", 403);
        if (!EnRedaccion(a, b!)) return Respuestas.Error("El documento de la minuta ya no está en redacción.", 409);
        if (b!.CuerpoWord is not null) return Respuestas.Error("El cuerpo se trabaja en Word: modifíquelo desde el documento.", 409);
        if (s.Revision != b.Revision) return Respuestas.Error("El documento cambió mientras lo editaba (otra persona o una observación aprobada). Recárguelo.", 409);
        var html = CuerpoHtml.Depurar(s.CuerpoHtml);
        if (html.Length > RedaccionFormulario.MaximoHtml) return Respuestas.Validacion("cuerpoHtml", "El cuerpo es demasiado grande (imágenes muy pesadas).");
        var plano = CuerpoHtml.Texto(html);
        b.CuerpoHtml = html;
        b.Cuerpo = plano.Length > 100000 ? plano[..100000] : plano;
        b.Revision++;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acta_reunion.cuerpo",
            Descripcion: $"La jefatura modificó el cuerpo de la minuta «{a.Titulo}».", EntidadTipo: "ActaReunion", EntidadId: a.Id.ToString()), ct);
        return Results.Ok(new { revision = b.Revision, cuerpoHtml = b.CuerpoHtml });
    }
}
