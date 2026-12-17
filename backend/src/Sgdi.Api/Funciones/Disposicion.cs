using System.ComponentModel.DataAnnotations;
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

namespace Sgdi.Api.Funciones;

public sealed record ExpedienteRetencionDto(Guid Id, string Codigo, string Titulo, string? Serie, string? NombreSerie, string NivelAcceso, string? Unidad,
    FaseArchivo Fase, EstadoExpediente Estado, DateTimeOffset? CerradoEn, DateTimeOffset? TransferidoEn, DateTimeOffset? Vence, DisposicionFinal? Disposicion,
    IReadOnlyList<TipoActa> Acciones, bool BloqueoLegal, string? MotivoBloqueo, string? ActaEnCurso, string Clase = "Expediente");
public sealed record ResumenRetencion(int Gestion, int Central, int Historico, int Eliminados, int PorTransferir, int PorDisponer, int ProximosNoventaDias,
    int Bloqueados, int SinSerie, int ActasPorAprobar, int ActasPorEjecutar);
public sealed record ActaListaDto(Guid Id, string Codigo, TipoActa Tipo, EstadoActa Estado, string Justificacion, string? Creador, DateTimeOffset CreadoEn,
    string? Aprobador, DateTimeOffset? AprobadoEn, DateTimeOffset? EjecutadoEn, int Expedientes, int Documentos);
public sealed record ActaExpedienteDto(Guid ExpedienteId, string Codigo, string Titulo, int Documentos, int Versiones, long Bytes, string? Productor = null,
    DateOnly? FechaInicial = null, DateOnly? FechaFinal = null, int? Folios = null, string? Soporte = null, bool? Recibido = null, string? ObservacionRecepcion = null);
public sealed record ActaDocumentoDto(Guid DocumentoId, string Codigo, string Titulo, int Versiones, long Bytes, string? Productor = null);
public sealed record ActaDetalleDto(Guid Id, string Codigo, TipoActa Tipo, EstadoActa Estado, string Justificacion, string? Creador, Guid CreadoPor, DateTimeOffset CreadoEn,
    string? Aprobador, DateTimeOffset? AprobadoEn, string? MotivoRechazo, string? Ejecutor, DateTimeOffset? EjecutadoEn, IReadOnlyList<ActaExpedienteDto> Expedientes,
    IReadOnlyList<ActaDocumentoDto> Documentos, string? Acuerdo = null, string? Receptor = null, DateTimeOffset? RecibidoEn = null, string? ObservacionesRecepcion = null,
    string? AvalEntidad = null, string? AvalNumero = null, DateOnly? AvalFecha = null, Guid? AvalDocumentoId = null, string? AvalDocumento = null, DateTimeOffset? AvalRegistradoEn = null);
public sealed record SolicitudActa(TipoActa Tipo, [Required, MinLength(20), MaxLength(2000)] string Justificacion, [MaxLength(500)] Guid[]? ExpedienteIds,
    [MaxLength(500)] Guid[]? DocumentoIds = null);
public sealed record SolicitudAval([Required, MaxLength(200)] string Entidad, [Required, MaxLength(80)] string Numero, DateOnly Fecha, [MaxLength(30)] string? Documento);
public sealed record SolicitudMotivo([Required, MinLength(10), MaxLength(500)] string Motivo);
public sealed record SolicitudBloqueo(bool Activo, [Required, MinLength(10), MaxLength(500)] string Motivo);

/// <summary>
/// Retención y disposición documental. Es una función de archivo sobre todos los expedientes: quien la gestiona ve
/// código, título y plazos de cualquier expediente (nunca su contenido); cada consulta y decisión queda en la bitácora.
/// </summary>
public static class Disposicion
{
    private static readonly EstadoActa[] EnCurso = [EstadoActa.PorAprobar, EstadoActa.Aprobada];

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var r = app.MapGroup("/api/retencion").WithTags("Retención y disposición");
        r.MapGet("/resumen", Resumen).RequierePermiso(Permisos.DisposicionGestionar);
        r.MapGet("/expedientes", Expedientes).RequierePermiso(Permisos.DisposicionGestionar);

        var a = app.MapGroup("/api/disposicion/actas").WithTags("Retención y disposición");
        a.MapGet("/", ListarActas).RequiereAlgunPermiso(Permisos.DisposicionGestionar, Permisos.DisposicionAprobar);
        a.MapGet("/{id:guid}", ObtenerActa).RequiereAlgunPermiso(Permisos.DisposicionGestionar, Permisos.DisposicionAprobar);
        a.MapPost("/", CrearActa).RequierePermiso(Permisos.DisposicionGestionar);
        a.MapPost("/{id:guid}/aprobar", Aprobar).RequierePermiso(Permisos.DisposicionAprobar);
        a.MapPost("/{id:guid}/rechazar", Rechazar).RequierePermiso(Permisos.DisposicionAprobar);
        a.MapPost("/{id:guid}/ejecutar", Ejecutar).RequierePermiso(Permisos.DisposicionGestionar);
        a.MapPost("/{id:guid}/aval", RegistrarAval).RequierePermiso(Permisos.DisposicionGestionar);

        app.MapPost("/api/expedientes/{id:guid}/bloqueo", Bloqueo).WithTags("Retención y disposición").RequierePermiso(Permisos.BloqueoLegal);
        app.MapPost("/api/documentos/{id:guid}/bloqueo", BloqueoDocumento).WithTags("Retención y disposición").RequierePermiso(Permisos.BloqueoLegal);
    }

    private sealed record Fila(Expediente E, string? Unidad, string? Acta);

    private static async Task<(List<Fila> Filas, Dictionary<string, NodoClasificacion> Series)> CargarAsync(SgdiDbContext db, CancellationToken ct, IQueryable<Expediente>? q = null)
    {
        var series = await db.Clasificacion.AsNoTracking().ToDictionaryAsync(n => n.Codigo, ct);
        var filas = await (q ?? db.Expedientes.AsNoTracking())
            .Select(e => new Fila(e, e.Unidad != null ? e.Unidad.Nombre : null,
                db.ActasExpedientes.Where(x => x.ExpedienteId == e.Id && EnCurso.Contains(x.Acta!.Estado)).Select(x => x.Acta!.Codigo).FirstOrDefault()))
            .ToListAsync(ct);
        return (filas, series);
    }

    private static ExpedienteRetencionDto Dto(Fila f, Dictionary<string, NodoClasificacion> series, DateTimeOffset ahora)
    {
        var s = f.E.Serie is null ? null : series.GetValueOrDefault(f.E.Serie);
        var acciones = f.Acta is null ? Retencion.AccionesAdmitidas(f.E, s, ahora) : [];
        return new(f.E.Id, f.E.Codigo, f.E.Titulo, f.E.Serie, s?.Nombre, f.E.NivelAcceso, f.Unidad, f.E.Fase, f.E.Estado, f.E.CerradoEn, f.E.TransferidoEn,
            Retencion.ProximoVencimiento(f.E, s), s?.LlevaRetencion == true ? s.Disposicion : null, acciones, f.E.BloqueoLegal, f.E.MotivoBloqueo, f.Acta);
    }

    private sealed record FilaDoc(Documento D, string? Unidad, string? Acta);

    /// <summary>Documentos sueltos (sin expediente) clasificados en una serie: la retención se les aplica a ellos directamente.</summary>
    private static async Task<List<FilaDoc>> CargarDocumentosAsync(SgdiDbContext db, IQueryable<Documento> q, CancellationToken ct)
        => await q.Where(d => d.ExpedienteId == null && d.Serie != null)
            .Select(d => new FilaDoc(d, d.Unidad != null ? d.Unidad.Nombre : null,
                db.ActasDocumentos.Where(x => x.DocumentoId == d.Id && EnCurso.Contains(x.Acta!.Estado)).Select(x => x.Acta!.Codigo).FirstOrDefault()))
            .ToListAsync(ct);

    private static ExpedienteRetencionDto DtoDoc(FilaDoc f, Dictionary<string, NodoClasificacion> series, DateTimeOffset ahora)
    {
        var s = series.GetValueOrDefault(f.D.Serie!);
        var acciones = f.Acta is null ? Retencion.AccionesAdmitidas(f.D, s, ahora) : [];
        var fecha = f.D.FechaDocumento is { } fd ? new DateTimeOffset(fd.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : f.D.CreadoEn;
        return new(f.D.Id, f.D.Codigo, f.D.Titulo, f.D.Serie, s?.Nombre, f.D.NivelAcceso, f.Unidad, f.D.Fase, EstadoExpediente.Cerrado, fecha, f.D.TransferidoEn,
            Retencion.ProximoVencimiento(f.D, s), s?.LlevaRetencion == true ? s.Disposicion : null, acciones, f.D.BloqueoLegal, f.D.MotivoBloqueo, f.Acta, "Documento");
    }

    private static async Task<IResult> Resumen(SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
        => Results.Ok(await ResumenAsync(db, reloj.GetUtcNow(), ct));

    internal static async Task<ResumenRetencion> ResumenAsync(SgdiDbContext db, DateTimeOffset ahora, CancellationToken ct)
    {
        var (filas, series) = await CargarAsync(db, ct, db.Expedientes.AsNoTracking().Where(e => e.Fase != FaseArchivo.Eliminado));
        var dtos = filas.Select(f => Dto(f, series, ahora)).ToList();
        dtos.AddRange((await CargarDocumentosAsync(db, db.Documentos.AsNoTracking().Where(d => d.Fase != FaseArchivo.Eliminado && d.Estado == EstadoDocumento.Registrado), ct))
            .Select(f => DtoDoc(f, series, ahora)));
        var eliminados = await db.Expedientes.CountAsync(e => e.Fase == FaseArchivo.Eliminado, ct)
            + await db.Documentos.CountAsync(d => d.ExpedienteId == null && d.Fase == FaseArchivo.Eliminado, ct);
        var actas = await db.Actas.GroupBy(a => a.Estado).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return new ResumenRetencion(
            dtos.Count(d => d.Fase == FaseArchivo.Gestion), dtos.Count(d => d.Fase == FaseArchivo.Central), dtos.Count(d => d.Fase == FaseArchivo.Historico), eliminados,
            dtos.Count(d => d.Acciones.Contains(TipoActa.Transferencia)),
            dtos.Count(d => d.Acciones.Contains(TipoActa.Eliminacion) || d.Acciones.Contains(TipoActa.Conservacion)),
            dtos.Count(d => d.Vence is { } v && v > ahora && v <= ahora.AddDays(90) && d.Estado == EstadoExpediente.Cerrado && !d.BloqueoLegal),
            dtos.Count(d => d.BloqueoLegal), dtos.Count(d => d.Serie is null || !series.ContainsKey(d.Serie)),
            actas.GetValueOrDefault(EstadoActa.PorAprobar), actas.GetValueOrDefault(EstadoActa.Aprobada));
    }

    /// <summary>Expedientes con su situación de retención. vista: pendientes (les corresponde un acta), proximos, bloqueados, todos.</summary>
    private static async Task<IResult> Expedientes(SgdiDbContext db, TimeProvider reloj, IRegistroBitacora bitacora, CancellationToken ct,
        string vista = "pendientes", FaseArchivo? fase = null, string? texto = null)
    {
        var ahora = reloj.GetUtcNow();
        var q = db.Expedientes.AsNoTracking();
        if (fase is not null) q = q.Where(e => e.Fase == fase);
        if (!string.IsNullOrWhiteSpace(texto))
        {
            var t = $"%{texto.Trim()}%";
            q = db.Database.IsNpgsql() ? q.Where(e => EF.Functions.ILike(e.Titulo, t) || EF.Functions.ILike(e.Codigo, t)) : q.Where(e => e.Titulo.Contains(texto) || e.Codigo.Contains(texto));
        }
        q = vista switch
        {
            "bloqueados" => q.Where(e => e.BloqueoLegal),
            "todos" => q,
            _ => q.Where(e => e.Estado == EstadoExpediente.Cerrado && !e.BloqueoLegal && (e.Fase == FaseArchivo.Gestion || e.Fase == FaseArchivo.Central)),
        };
        var (filas, series) = await CargarAsync(db, ct, q.OrderBy(e => e.CerradoEn).Take(2000));
        var qd = db.Documentos.AsNoTracking();
        if (fase is not null) qd = qd.Where(d => d.Fase == fase);
        if (!string.IsNullOrWhiteSpace(texto))
        {
            var t = $"%{texto.Trim()}%";
            qd = db.Database.IsNpgsql() ? qd.Where(d => EF.Functions.ILike(d.Titulo, t) || EF.Functions.ILike(d.Codigo, t)) : qd.Where(d => d.Titulo.Contains(texto) || d.Codigo.Contains(texto));
        }
        qd = vista switch
        {
            "bloqueados" => qd.Where(d => d.BloqueoLegal),
            "todos" => qd,
            _ => qd.Where(d => d.Estado == EstadoDocumento.Registrado && !d.BloqueoLegal && (d.Fase == FaseArchivo.Gestion || d.Fase == FaseArchivo.Central)),
        };
        var docs = (await CargarDocumentosAsync(db, qd.Take(2000), ct)).Select(f => DtoDoc(f, series, ahora));
        var dtos = filas.Select(f => Dto(f, series, ahora)).Concat(docs);
        dtos = vista switch
        {
            "pendientes" => dtos.Where(d => d.Acciones.Count > 0 || d.ActaEnCurso is not null),
            "proximos" => dtos.Where(d => d.Acciones.Count == 0 && d.ActaEnCurso is null && d.Vence is { } v && v <= ahora.AddDays(90)),
            _ => dtos,
        };
        var lista = dtos.OrderBy(d => d.Vence ?? DateTimeOffset.MaxValue).ToList();
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "retencion.consulta", Descripcion: $"Consulta de retención ({vista}): {lista.Count} expedientes."), ct);
        return Results.Ok(lista);
    }

    private static IQueryable<ActaListaDto> ProyectarActas(IQueryable<ActaDisposicion> q) => q.Select(a => new ActaListaDto(a.Id, a.Codigo, a.Tipo, a.Estado, a.Justificacion,
        a.Creador != null ? a.Creador.NombreCompleto : null, a.CreadoEn, a.Aprobador != null ? a.Aprobador.NombreCompleto : null, a.AprobadoEn, a.EjecutadoEn, a.Expedientes.Count, a.Documentos.Count));

    private static async Task<IResult> ListarActas(SgdiDbContext db, CancellationToken ct, EstadoActa? estado = null)
    {
        var q = db.Actas.AsNoTracking();
        if (estado is not null) q = q.Where(a => a.Estado == estado);
        return Results.Ok(await ProyectarActas(q.OrderByDescending(a => a.CreadoEn).Take(500)).ToListAsync(ct));
    }

    private static async Task<IResult> ObtenerActa(Guid id, SgdiDbContext db, CancellationToken ct)
    {
        var a = await db.Actas.AsNoTracking().Where(x => x.Id == id).Select(x => new ActaDetalleDto(x.Id, x.Codigo, x.Tipo, x.Estado, x.Justificacion,
            x.Creador != null ? x.Creador.NombreCompleto : null, x.CreadoPor, x.CreadoEn, x.Aprobador != null ? x.Aprobador.NombreCompleto : null, x.AprobadoEn, x.MotivoRechazo,
            db.Usuarios.Where(u => u.Id == x.EjecutadoPor).Select(u => u.NombreCompleto).FirstOrDefault(), x.EjecutadoEn,
            x.Expedientes.OrderBy(e => e.Codigo).Select(e => new ActaExpedienteDto(e.ExpedienteId, e.Codigo, e.Titulo, e.Documentos, e.Versiones, e.Bytes, e.Productor,
                e.FechaInicial, e.FechaFinal, e.Folios, e.Soporte, e.Recibido, e.ObservacionRecepcion)).ToList(),
            x.Documentos.OrderBy(e => e.Codigo).Select(e => new ActaDocumentoDto(e.DocumentoId, e.Codigo, e.Titulo, e.Versiones, e.Bytes, e.Productor)).ToList(),
            x.Acuerdo, db.Usuarios.Where(u => u.Id == x.RecibidoPor).Select(u => u.NombreCompleto).FirstOrDefault(), x.RecibidoEn, x.ObservacionesRecepcion,
            x.AvalEntidad, x.AvalNumero, x.AvalFecha, x.AvalDocumentoId, db.Documentos.Where(d => d.Id == x.AvalDocumentoId).Select(d => d.Codigo).FirstOrDefault(), x.AvalRegistradoEn))
            .FirstOrDefaultAsync(ct);
        return a is null ? Respuestas.NoEncontrado("El acta") : Results.Ok(a);
    }

    /// <summary>Verifica que cada expediente admita hoy el tipo de acta y no esté en otra acta en curso.</summary>
    private static async Task<(List<Expediente> Validos, List<string> Errores)> ValidarExpedientesAsync(TipoActa tipo, Guid[] ids, Guid? actaActual, SgdiDbContext db,
        DateTimeOffset ahora, CancellationToken ct, bool seguir = false)
    {
        var series = await db.Clasificacion.AsNoTracking().ToDictionaryAsync(n => n.Codigo, ct);
        var expedientes = seguir
            ? await db.Expedientes.Where(e => ids.Contains(e.Id)).ToListAsync(ct)
            : await db.Expedientes.AsNoTracking().Where(e => ids.Contains(e.Id)).ToListAsync(ct);
        var enOtra = await db.ActasExpedientes.AsNoTracking().Where(x => ids.Contains(x.ExpedienteId) && x.ActaId != actaActual && EnCurso.Contains(x.Acta!.Estado))
            .Select(x => new { x.ExpedienteId, x.Acta!.Codigo }).ToListAsync(ct);
        var errores = new List<string>();
        foreach (var id in ids.Where(i => expedientes.All(e => e.Id != i))) errores.Add($"El expediente {id} no existe.");
        foreach (var e in expedientes)
        {
            if (enOtra.FirstOrDefault(x => x.ExpedienteId == e.Id) is { } o) { errores.Add($"{e.Codigo} ya está en el acta {o.Codigo}."); continue; }
            if (e.BloqueoLegal) { errores.Add($"{e.Codigo} tiene un bloqueo legal activo."); continue; }
            var s = e.Serie is null ? null : series.GetValueOrDefault(e.Serie);
            if (tipo == TipoActa.Eliminacion && (e.DeclaratoriaValor || s?.DeclaratoriaValor == true))
            { errores.Add($"{e.Codigo} tiene declaratoria de valor científico-cultural: se conserva, no se elimina."); continue; }
            if (!Retencion.AccionesAdmitidas(e, s, ahora).Contains(tipo))
                errores.Add(s is null ? $"{e.Codigo} no tiene serie documental con tabla de retención." : $"A {e.Codigo} no le corresponde hoy una {Nombre(tipo).ToLowerInvariant()}.");
        }
        return (expedientes, errores);
    }

    /// <summary>Igual que para expedientes, sobre documentos sueltos.</summary>
    private static async Task<(List<Documento> Validos, List<string> Errores)> ValidarDocumentosAsync(TipoActa tipo, Guid[] ids, Guid? actaActual, SgdiDbContext db,
        DateTimeOffset ahora, CancellationToken ct, bool seguir = false)
    {
        if (ids.Length == 0) return ([], []);
        var series = await db.Clasificacion.AsNoTracking().ToDictionaryAsync(n => n.Codigo, ct);
        var docs = seguir
            ? await db.Documentos.Include(d => d.Versiones).Where(d => ids.Contains(d.Id)).ToListAsync(ct)
            : await db.Documentos.AsNoTracking().Include(d => d.Versiones).Where(d => ids.Contains(d.Id)).ToListAsync(ct);
        var enOtra = await db.ActasDocumentos.AsNoTracking().Where(x => ids.Contains(x.DocumentoId) && x.ActaId != actaActual && EnCurso.Contains(x.Acta!.Estado))
            .Select(x => new { x.DocumentoId, x.Acta!.Codigo }).ToListAsync(ct);
        var errores = new List<string>();
        foreach (var id in ids.Where(i => docs.All(d => d.Id != i))) errores.Add($"El documento {id} no existe.");
        foreach (var d in docs)
        {
            if (d.ExpedienteId is not null) { errores.Add($"{d.Codigo} pertenece a un expediente: se dispone con él."); continue; }
            if (enOtra.FirstOrDefault(x => x.DocumentoId == d.Id) is { } o) { errores.Add($"{d.Codigo} ya está en el acta {o.Codigo}."); continue; }
            if (d.BloqueoLegal) { errores.Add($"{d.Codigo} tiene un bloqueo legal activo."); continue; }
            var s = d.Serie is null ? null : series.GetValueOrDefault(d.Serie);
            if (tipo == TipoActa.Eliminacion && (d.DeclaratoriaValor || s?.DeclaratoriaValor == true))
            { errores.Add($"{d.Codigo} tiene declaratoria de valor científico-cultural: se conserva, no se elimina."); continue; }
            if (!Retencion.AccionesAdmitidas(d, s, ahora).Contains(tipo))
                errores.Add(s is null ? $"{d.Codigo} no tiene serie documental con tabla de retención." : $"A {d.Codigo} no le corresponde hoy una {Nombre(tipo).ToLowerInvariant()}.");
        }
        return (docs, errores);
    }

    internal static string Nombre(TipoActa t) => t switch
    {
        TipoActa.Transferencia => "Transferencia al archivo central",
        TipoActa.Conservacion => "Conservación permanente",
        _ => "Eliminación",
    };

    private static async Task<IResult> CrearActa(SolicitudActa s, HttpContext http, SgdiDbContext db, ServicioConsecutivos consecutivos, IRegistroBitacora bitacora,
        TimeProvider reloj, ServicioNotificaciones avisos, CancellationToken ct)
    {
        var ids = (s.ExpedienteIds ?? []).Distinct().ToArray();
        var docIds = (s.DocumentoIds ?? []).Distinct().ToArray();
        if (ids.Length + docIds.Length == 0) return Respuestas.Validacion("expedienteIds", "Elija al menos un expediente o documento.");
        var (expedientes, errores) = await ValidarExpedientesAsync(s.Tipo, ids, null, db, reloj.GetUtcNow(), ct);
        var (sueltos, erroresDocs) = await ValidarDocumentosAsync(s.Tipo, docIds, null, db, reloj.GetUtcNow(), ct);
        errores.AddRange(erroresDocs);
        if (errores.Count > 0) return Results.ValidationProblem(new Dictionary<string, string[]> { ["expedienteIds"] = [.. errores] }, title: "Hay expedientes o documentos que no pueden ir en esta acta.");

        var resumen = await db.Documentos.AsNoTracking().Where(d => d.ExpedienteId != null && ids.Contains(d.ExpedienteId.Value))
            .GroupBy(d => d.ExpedienteId!.Value)
            .Select(g => new { Id = g.Key, Docs = g.Count(), Versiones = g.Sum(d => d.Versiones.Count), Bytes = g.Sum(d => d.Versiones.Sum(v => v.Tamano)) })
            .ToDictionaryAsync(x => x.Id, ct);
        var nodos = await db.NodosProductores.AsNoTracking().ToDictionaryAsync(n => n.Id, n => $"{n.Codigo} · {n.Nombre}", ct);
        string? Productor(Guid? area, Guid? proceso)
        {
            var partes = new[] { area, proceso }.Where(x => x is not null && nodos.ContainsKey(x.Value)).Select(x => nodos[x!.Value]).ToList();
            return partes.Count == 0 ? null : string.Join(" / ", partes);
        }
        var remision = await Transferencias.DatosRemisionAsync(db, ids, ct);
        var acta = new ActaDisposicion { Codigo = await consecutivos.SiguienteAsync("acta", ct), Tipo = s.Tipo, Justificacion = s.Justificacion.Trim(), CreadoPor = http.User.IdObligatorio() };
        acta.Expedientes = expedientes.Select(e => new ActaExpediente
        {
            ActaId = acta.Id, ExpedienteId = e.Id, Codigo = e.Codigo, Titulo = e.Titulo, Productor = Productor(e.AreaProductoraId, e.ProcesoProductorId), Serie = e.Serie,
            FechaInicial = remision.GetValueOrDefault(e.Id)?.Desde, FechaFinal = remision.GetValueOrDefault(e.Id)?.Hasta, Folios = remision.GetValueOrDefault(e.Id)?.Folios,
            Soporte = remision.GetValueOrDefault(e.Id)?.Soporte, Ubicacion = remision.GetValueOrDefault(e.Id)?.Ubicacion,
            Documentos = resumen.GetValueOrDefault(e.Id)?.Docs ?? 0, Versiones = resumen.GetValueOrDefault(e.Id)?.Versiones ?? 0, Bytes = resumen.GetValueOrDefault(e.Id)?.Bytes ?? 0,
        }).ToList();
        acta.Documentos = sueltos.Select(d => new ActaDocumento
        {
            ActaId = acta.Id, DocumentoId = d.Id, Codigo = d.Codigo, Titulo = d.Titulo, Productor = Productor(d.AreaProductoraId, d.ProcesoProductorId), Versiones = d.Versiones.Count, Bytes = d.Versiones.Sum(v => v.Tamano),
        }).ToList();
        db.Actas.Add(acta);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "disposicion.propuesta", Severidad: s.Tipo == TipoActa.Eliminacion ? SeveridadEvento.Media : SeveridadEvento.Info,
            Descripcion: $"Propuesta del acta {acta.Codigo} ({Nombre(s.Tipo)}) con {ids.Length} expedientes y {docIds.Length} documentos sueltos.", EntidadTipo: "ActaDisposicion", EntidadId: acta.Id.ToString(),
            Detalle: new { acta.Codigo, tipo = s.Tipo.ToString(), expedientes = expedientes.Select(e => e.Codigo), documentos = sueltos.Select(d => d.Codigo) }), ct);
        await avisos.APermisoAsync(Permisos.DisposicionAprobar, new Aviso("acta.propuesta", $"Acta por aprobar: {acta.Codigo} ({Nombre(s.Tipo)})",
            $"{ids.Length} expediente(s) y {docIds.Length} documento(s). Justificación: {acta.Justificacion}", "/retencion"), acta.CreadoPor, ct);
        return Results.Created($"/api/disposicion/actas/{acta.Id}", new { acta.Id, acta.Codigo });
    }

    /// <summary>Revalida un acta antes de aprobarla (bloqueos legales u otras actas pudieron aparecer desde la propuesta).</summary>
    internal static async Task<List<string>> RevalidarAsync(ActaDisposicion acta, SgdiDbContext db, DateTimeOffset ahora, CancellationToken ct)
    {
        var (_, errores) = await ValidarExpedientesAsync(acta.Tipo, acta.Expedientes.Select(e => e.ExpedienteId).ToArray(), acta.Id, db, ahora, ct);
        errores.AddRange((await ValidarDocumentosAsync(acta.Tipo, acta.Documentos.Select(d => d.DocumentoId).ToArray(), acta.Id, db, ahora, ct)).Errores);
        return errores;
    }

    private static async Task<IResult?> SoloEnSesionAsync(IServicioParametros parametros, CancellationToken ct)
        => await parametros.BooleanoAsync(ClavesParametro.ComiteColegiado, false, ct)
            ? Respuestas.Error("Con el comité colegiado, las actas se aprueban o rechazan por acuerdo en una sesión del comité.", 409) : null;

    private static async Task<IResult> Aprobar(Guid id, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, ServicioNotificaciones avisos,
        IServicioParametros parametros, CancellationToken ct)
    {
        if (await SoloEnSesionAsync(parametros, ct) is { } sesion) return sesion;
        var yo = http.User.IdObligatorio();
        var acta = await db.Actas.Include(a => a.Expedientes).Include(a => a.Documentos).FirstOrDefaultAsync(a => a.Id == id, ct);
        if (acta is null) return Respuestas.NoEncontrado("El acta");
        if (acta.Estado != EstadoActa.PorAprobar) return Respuestas.Error("El acta ya no está pendiente de aprobación.", 409);
        if (acta.CreadoPor == yo)
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "disposicion.autoaprobacion", ResultadoEvento.Denegado, SeveridadEvento.Alta,
                $"Intento de aprobar el acta propia {acta.Codigo}.", "ActaDisposicion", id.ToString()), ct);
            return Respuestas.Error("Segregación de funciones: quien propone un acta no puede aprobarla.", 403);
        }
        // Se revalida: algo pudo cambiar (bloqueo legal, otra acta) desde la propuesta.
        var (_, errores) = await ValidarExpedientesAsync(acta.Tipo, acta.Expedientes.Select(e => e.ExpedienteId).ToArray(), acta.Id, db, reloj.GetUtcNow(), ct);
        errores.AddRange((await ValidarDocumentosAsync(acta.Tipo, acta.Documentos.Select(d => d.DocumentoId).ToArray(), acta.Id, db, reloj.GetUtcNow(), ct)).Errores);
        if (errores.Count > 0) return Results.ValidationProblem(new Dictionary<string, string[]> { ["expedienteIds"] = [.. errores] }, title: "El acta ya no es válida.");
        acta.Estado = EstadoActa.Aprobada; acta.AprobadoPor = yo; acta.AprobadoEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await avisos.AUsuariosAsync([acta.CreadoPor], new Aviso("acta.aprobada", $"Acta aprobada: {acta.Codigo}", "Ya puede ejecutarla.", "/retencion"), yo, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "disposicion.aprobacion", Severidad: acta.Tipo == TipoActa.Eliminacion ? SeveridadEvento.Alta : SeveridadEvento.Media,
            Descripcion: $"Aprobación del acta {acta.Codigo} ({Nombre(acta.Tipo)}).", EntidadTipo: "ActaDisposicion", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Rechazar(Guid id, SolicitudMotivo s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, ServicioNotificaciones avisos,
        IServicioParametros parametros, CancellationToken ct)
    {
        if (await SoloEnSesionAsync(parametros, ct) is { } sesion) return sesion;
        var acta = await db.Actas.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (acta is null) return Respuestas.NoEncontrado("El acta");
        if (acta.Estado != EstadoActa.PorAprobar) return Respuestas.Error("El acta ya no está pendiente de aprobación.", 409);
        acta.Estado = EstadoActa.Rechazada; acta.AprobadoPor = http.User.IdObligatorio(); acta.AprobadoEn = reloj.GetUtcNow(); acta.MotivoRechazo = s.Motivo.Trim();
        await db.SaveChangesAsync(ct);
        await avisos.AUsuariosAsync([acta.CreadoPor], new Aviso("acta.rechazada", $"Acta rechazada: {acta.Codigo}", acta.MotivoRechazo, "/retencion"), acta.AprobadoPor, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "disposicion.rechazo", Descripcion: $"Rechazo del acta {acta.Codigo}: {acta.MotivoRechazo}",
            EntidadTipo: "ActaDisposicion", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Registra el aval externo de una eliminación aprobada: la resolución o el acuerdo del ente rector que la autoriza. Si la
    /// resolución está registrada en SGDI, se liga por su código. Queda en el acta, en su inventario y en la bitácora.
    /// </summary>
    private static async Task<IResult> RegistrarAval(Guid id, SolicitudAval s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        var acta = await db.Actas.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (acta is null) return Respuestas.NoEncontrado("El acta");
        if (acta.Tipo != TipoActa.Eliminacion) return Respuestas.Error("El aval externo es para actas de eliminación.", 409);
        if (acta.Estado != EstadoActa.Aprobada) return Respuestas.Error("El aval se registra con el acta aprobada y antes de ejecutarla.", 409);
        if (s.Fecha > DateOnly.FromDateTime(reloj.GetUtcNow().UtcDateTime)) return Respuestas.Validacion("fecha", "La fecha de la resolución no puede ser futura.");
        var (valido, documento) = await DocumentoVisibleAsync(s.Documento, http, db, acceso, ct);
        if (!valido) return Respuestas.Validacion("documento", "No hay un documento visible con ese código.");
        acta.AvalEntidad = s.Entidad.Trim(); acta.AvalNumero = s.Numero.Trim(); acta.AvalFecha = s.Fecha; acta.AvalDocumentoId = documento;
        acta.AvalRegistradoPor = http.User.IdObligatorio(); acta.AvalRegistradoEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "disposicion.aval", Severidad: SeveridadEvento.Media,
            Descripcion: $"Aval externo de {acta.Codigo}: {acta.AvalEntidad}, resolución {acta.AvalNumero} del {s.Fecha:yyyy-MM-dd}.",
            EntidadTipo: "ActaDisposicion", EntidadId: id.ToString(), Detalle: new { acta.AvalEntidad, acta.AvalNumero, s.Fecha, documento }), ct);
        return Results.NoContent();
    }

    /// <summary>Busca un documento por su código entre los que la persona puede ver. Sin código: válido y vacío.</summary>
    internal static async Task<(bool Valido, Guid? Id)> DocumentoVisibleAsync(string? codigo, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(codigo)) return (true, null);
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var id = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(d => d.Codigo == codigo.Trim().ToUpperInvariant())
            .Select(d => (Guid?)d.Id).FirstOrDefaultAsync(ct);
        return (id is not null, id);
    }

    /// <summary>
    /// Ejecuta un acta aprobada. Transferencia → archivo central; conservación → histórico; eliminación → destrucción
    /// criptográfica de todas las versiones (se descarta cada DEK y se borra el objeto cifrado). Los metadatos, el acta y
    /// la bitácora se conservan como evidencia de la eliminación.
    /// </summary>
    private static async Task<IResult> Ejecutar(Guid id, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, IRegistroBitacora bitacora,
        TimeProvider reloj, ILogger<ActaDisposicion> log, IServicioParametros parametros, CancellationToken ct)
    {
        var acta = await db.Actas.Include(a => a.Expedientes).Include(a => a.Documentos).FirstOrDefaultAsync(a => a.Id == id, ct);
        if (acta is null) return Respuestas.NoEncontrado("El acta");
        if (acta.Estado != EstadoActa.Aprobada) return Respuestas.Error(acta.Estado == EstadoActa.Ejecutada ? "El acta ya se ejecutó." : "Solo se ejecutan actas aprobadas.", 409);
        if (acta.Tipo == TipoActa.Eliminacion && acta.AvalNumero is null && await parametros.BooleanoAsync(ClavesParametro.EliminacionRequiereAval, false, ct))
            return Respuestas.Error("La organización exige el aval externo antes de eliminar: registre la resolución o el acuerdo del ente rector.", 409);
        var ahora = reloj.GetUtcNow();
        var ids = acta.Expedientes.Select(e => e.ExpedienteId).ToArray();
        var (expedientes, errores) = await ValidarExpedientesAsync(acta.Tipo, ids, acta.Id, db, ahora, ct, seguir: true);
        var (sueltos, erroresDocs) = await ValidarDocumentosAsync(acta.Tipo, acta.Documentos.Select(d => d.DocumentoId).ToArray(), acta.Id, db, ahora, ct, seguir: true);
        errores.AddRange(erroresDocs);
        if (errores.Count > 0) return Results.ValidationProblem(new Dictionary<string, string[]> { ["expedienteIds"] = [.. errores] }, title: "El acta ya no se puede ejecutar.");
        if (await db.Prestamos.AnyAsync(p => ids.Contains(p.ExpedienteId) && p.Tipo == TipoPrestamo.Fisico && p.Estado == EstadoPrestamo.Entregado, ct))
            return Respuestas.Error("Hay expedientes del acta prestados en físico. Registre su devolución antes de ejecutarla.", 409);

        var fase = Retencion.FaseResultante(acta.Tipo);
        var avisos = new List<string>();
        var destruidas = 0;
        if (acta.Tipo == TipoActa.Eliminacion)
        {
            var docs = await db.Documentos.Include(d => d.Versiones).Where(d => d.ExpedienteId != null && ids.Contains(d.ExpedienteId.Value)).ToListAsync(ct);
            docs.AddRange(sueltos);
            foreach (var d in docs)
            {
                foreach (var v in d.Versiones.Where(v => v.DestruidaEn is null))
                {
                    if (await almacenamiento.DestruirAsync(v, ct) is { } aviso) avisos.Add($"{d.Codigo} v{v.Numero}: {aviso}");
                    destruidas++;
                }
                d.Estado = EstadoDocumento.Eliminado;
            }
            // El texto indexado también es contenido: se borra con la versión.
            var docIds = docs.Select(d => d.Id).ToArray();
            db.Contenidos.RemoveRange(await db.Contenidos.Where(c => docIds.Contains(c.DocumentoId)).ToListAsync(ct));
            // Los préstamos digitales vigentes dejan de tener objeto.
            foreach (var p in await db.Prestamos.Where(p => ids.Contains(p.ExpedienteId) && (p.Estado == EstadoPrestamo.Solicitado || p.Estado == EstadoPrestamo.Aprobado)).ToListAsync(ct))
            {
                p.Estado = p.Estado == EstadoPrestamo.Solicitado ? EstadoPrestamo.Cancelado : EstadoPrestamo.Devuelto;
                p.DevueltoEn = ahora;
                p.Observaciones = $"Cerrado por la eliminación del expediente (acta {acta.Codigo}).";
            }
        }
        foreach (var e in expedientes)
        {
            e.Fase = fase;
            if (acta.Tipo == TipoActa.Transferencia) e.TransferidoEn = ahora;
        }
        foreach (var d in sueltos)
        {
            d.Fase = fase;
            if (acta.Tipo == TipoActa.Transferencia) d.TransferidoEn = ahora;
        }
        acta.Estado = EstadoActa.Ejecutada; acta.EjecutadoPor = http.User.IdObligatorio(); acta.EjecutadoEn = ahora;
        await db.SaveChangesAsync(ct);
        foreach (var a in avisos) log.LogWarning("Disposición {Acta}: {Aviso}", acta.Codigo, a);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "disposicion.ejecucion",
            Severidad: acta.Tipo == TipoActa.Eliminacion ? SeveridadEvento.Critica : SeveridadEvento.Media,
            Descripcion: $"Ejecución del acta {acta.Codigo} ({Nombre(acta.Tipo)}): {expedientes.Count} expedientes y {sueltos.Count} documentos{(destruidas > 0 ? $", {destruidas} versiones destruidas" : "")}.",
            EntidadTipo: "ActaDisposicion", EntidadId: id.ToString(),
            Detalle: new { acta.Codigo, tipo = acta.Tipo.ToString(), fase = fase.ToString(), expedientes = expedientes.Select(e => e.Codigo), destruidas, avisos }), ct);
        return Results.Ok(new { expedientes = expedientes.Count, documentos = sueltos.Count, destruidas, avisos });
    }

    private static async Task<IResult> Bloqueo(Guid id, SolicitudBloqueo s, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var e = await db.Expedientes.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return Respuestas.NoEncontrado("El expediente");
        if (e.Fase == FaseArchivo.Eliminado) return Respuestas.Error("El expediente ya fue eliminado.", 409);
        if (!s.Activo && await CongelamientosApi.RetenidoPorAsync(db, CongelamientosApi.Expediente, id, ct) is { } cl)
            return Respuestas.Error($"Lo retiene el congelamiento legal {cl}: se libera al levantarlo (Congelamientos legales).", 409);
        e.BloqueoLegal = s.Activo;
        e.MotivoBloqueo = s.Motivo.Trim();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, s.Activo ? "expediente.bloqueo_legal" : "expediente.levanta_bloqueo", Severidad: SeveridadEvento.Alta,
            Descripcion: $"{(s.Activo ? "Bloqueo legal" : "Levantamiento del bloqueo legal")} de {e.Codigo}: {e.MotivoBloqueo}", EntidadTipo: "Expediente", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> BloqueoDocumento(Guid id, SolicitudBloqueo s, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var d = await db.Documentos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (d is null) return Respuestas.NoEncontrado("El documento");
        if (d.Estado == EstadoDocumento.Eliminado) return Respuestas.Error("El documento ya fue eliminado.", 409);
        if (!s.Activo && await CongelamientosApi.RetenidoPorAsync(db, CongelamientosApi.Documento, id, ct) is { } cl)
            return Respuestas.Error($"Lo retiene el congelamiento legal {cl}: se libera al levantarlo (Congelamientos legales).", 409);
        d.BloqueoLegal = s.Activo;
        d.MotivoBloqueo = s.Motivo.Trim();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, s.Activo ? "documento.bloqueo_legal" : "documento.levanta_bloqueo", Severidad: SeveridadEvento.Alta,
            Descripcion: $"{(s.Activo ? "Bloqueo legal" : "Levantamiento del bloqueo legal")} de {d.Codigo}: {d.MotivoBloqueo}", EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }
}