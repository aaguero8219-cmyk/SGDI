using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Api.Funciones;

public sealed record CriteriosCongelamiento(IReadOnlyList<string>? Series, Guid? UnidadId, DateOnly? Desde, DateOnly? Hasta);
public sealed record SolicitudCongelamiento([Required, MaxLength(200)] string Nombre, [MaxLength(200)] string? Referencia,
    [Required, MinLength(10), MaxLength(1000)] string Motivo, IReadOnlyList<string>? Series, Guid? UnidadId, DateOnly? Desde, DateOnly? Hasta,
    bool IncluyeNuevos = true, IReadOnlyList<Guid>? Expedientes = null, IReadOnlyList<Guid>? Documentos = null);
public sealed record SolicitudElementoCongelado(Guid? ExpedienteId, Guid? DocumentoId);
public sealed record SolicitudLevantar([Required, MinLength(10), MaxLength(1000)] string Motivo);
public sealed record CongelamientoListaDto(Guid Id, string Codigo, string Nombre, string? Referencia, bool Activo, int Expedientes, int Documentos,
    DateTimeOffset CreadoEn, string? CreadoPor, DateTimeOffset? LevantadoEn);
public sealed record ElementoCongeladoDto(Guid Id, string EntidadTipo, Guid EntidadId, string Codigo, string Titulo, string? Serie, bool Manual, DateTimeOffset AgregadoEn);
public sealed record CongelamientoDto(Guid Id, string Codigo, string Nombre, string? Referencia, string Motivo, IReadOnlyList<string> Series, Guid? UnidadId,
    string? Unidad, DateOnly? Desde, DateOnly? Hasta, bool IncluyeNuevos, bool Activo, DateTimeOffset CreadoEn, string? CreadoPor, DateTimeOffset? LevantadoEn,
    string? LevantadoPor, string? MotivoLevantamiento, IReadOnlyList<ElementoCongeladoDto> Elementos);
public sealed record CongelamientoDeElementoDto(Guid Id, string Codigo, string Nombre, string? Referencia);
public sealed record VistaPreviaCongelamiento(int Expedientes, int Documentos, IReadOnlyList<string> Muestra);

/// <summary>
/// Congelamientos legales (legal hold): retienen expedientes y documentos por un litigio, una auditoría o una investigación.
/// Mientras estén activos, lo retenido no se elimina, no se transfiere y no se anula. Se arman con criterios (series, unidad,
/// fechas) y con elementos sueltos; con «incluye nuevos», lo que se cree después con esos criterios también queda retenido.
/// </summary>
public static class CongelamientosApi
{
    public const string Expediente = "Expediente";
    public const string Documento = "Documento";

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/congelamientos").WithTags("Retención y disposición").RequireAuthorization();
        g.MapGet("", Listar).RequiereAlgunPermiso(Permisos.BloqueoLegal, Permisos.DisposicionGestionar);
        g.MapGet("/{id:guid}", Obtener).RequiereAlgunPermiso(Permisos.BloqueoLegal, Permisos.DisposicionGestionar);
        g.MapPost("/vista-previa", VistaPrevia).RequierePermiso(Permisos.BloqueoLegal);
        g.MapPost("", Crear).RequierePermiso(Permisos.BloqueoLegal);
        g.MapPost("/{id:guid}/elementos", Agregar).RequierePermiso(Permisos.BloqueoLegal);
        g.MapDelete("/{id:guid}/elementos/{elemento:guid}", Quitar).RequierePermiso(Permisos.BloqueoLegal);
        g.MapPost("/{id:guid}/levantar", Levantar).RequierePermiso(Permisos.BloqueoLegal);
        g.MapPost("/{id:guid}/aplicar", (Guid id, SgdiDbContext db, TimeProvider reloj, CancellationToken ct) => Reaplicar(id, db, reloj, ct)).RequierePermiso(Permisos.BloqueoLegal);
        app.MapGet("/api/congelamientos/de/{tipo}/{entidad:guid}", De).WithTags("Retención y disposición").RequireAuthorization();
    }

    private static List<string> Series(string? s) => (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    private static bool TieneCriterios(CongelamientoLegal c) => Series(c.Series).Count > 0 || c.UnidadId is not null || c.Desde is not null || c.Hasta is not null;

    /// <summary>Expedientes y documentos sueltos que cumplen los criterios (todos a la vez). Sin criterios no alcanza nada.</summary>
    internal static async Task<(List<Guid> Expedientes, List<Guid> Documentos)> CoincidenAsync(SgdiDbContext db, CriteriosCongelamiento c, CancellationToken ct)
    {
        var series = (c.Series ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).ToList();
        if (series.Count == 0 && c.UnidadId is null && c.Desde is null && c.Hasta is null) return ([], []);
        DateTimeOffset? desde = c.Desde is { } d ? new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : null;
        DateTimeOffset? hasta = c.Hasta is { } h ? new DateTimeOffset(h.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : null;
        var qe = db.Expedientes.AsNoTracking().Where(e => e.Fase != FaseArchivo.Eliminado);
        if (series.Count > 0) qe = qe.Where(e => e.Serie != null && series.Contains(e.Serie));
        if (c.UnidadId is { } u) qe = qe.Where(e => e.UnidadId == u);
        if (desde is { } de) qe = qe.Where(e => e.CreadoEn >= de);
        if (hasta is { } ha) qe = qe.Where(e => e.CreadoEn < ha);
        var qd = db.Documentos.AsNoTracking().Where(x => x.ExpedienteId == null && x.Estado != EstadoDocumento.Eliminado);
        if (series.Count > 0) qd = qd.Where(x => x.Serie != null && series.Contains(x.Serie));
        if (c.UnidadId is { } u2) qd = qd.Where(x => x.UnidadId == u2);
        if (desde is { } de2) qd = qd.Where(x => x.CreadoEn >= de2);
        if (hasta is { } ha2) qd = qd.Where(x => x.CreadoEn < ha2);
        return (await qe.Select(e => e.Id).ToListAsync(ct), await qd.Select(x => x.Id).ToListAsync(ct));
    }

    private static CriteriosCongelamiento Criterios(CongelamientoLegal c) => new(Series(c.Series), c.UnidadId, c.Desde, c.Hasta);

    /// <summary>
    /// Agrega lo que cumple los criterios y marca como retenido todo lo del congelamiento. Lo que ya estaba bloqueado conserva su
    /// motivo. Devuelve cuántos elementos nuevos se agregaron y a quiénes avisar (responsables y quienes registraron).
    /// </summary>
    internal static async Task<(int Nuevos, HashSet<Guid> Avisar)> AplicarAsync(SgdiDbContext db, CongelamientoLegal c, DateTimeOffset ahora, CancellationToken ct)
    {
        var avisar = new HashSet<Guid>();
        if (!c.Activo) return (0, avisar);
        var existentes = await db.ElementosCongelados.Where(x => x.CongelamientoId == c.Id).ToListAsync(ct);
        var nuevos = new List<ElementoCongelado>();
        if (TieneCriterios(c))
        {
            var (exps, docs) = await CoincidenAsync(db, Criterios(c), ct);
            var ya = existentes.Select(x => (x.EntidadTipo, x.EntidadId)).ToHashSet();
            nuevos.AddRange(exps.Where(i => !ya.Contains((Expediente, i))).Select(i => new ElementoCongelado { CongelamientoId = c.Id, EntidadTipo = Expediente, EntidadId = i, AgregadoEn = ahora }));
            nuevos.AddRange(docs.Where(i => !ya.Contains((Documento, i))).Select(i => new ElementoCongelado { CongelamientoId = c.Id, EntidadTipo = Documento, EntidadId = i, AgregadoEn = ahora }));
            db.ElementosCongelados.AddRange(nuevos);
        }
        var motivo = Recortar($"{c.Codigo} · {c.Nombre}");
        var idsExp = existentes.Concat(nuevos).Where(x => x.EntidadTipo == Expediente).Select(x => x.EntidadId).ToList();
        var idsDoc = existentes.Concat(nuevos).Where(x => x.EntidadTipo == Documento).Select(x => x.EntidadId).ToList();
        var nuevosIds = nuevos.Select(x => x.EntidadId).ToHashSet();
        foreach (var e in await db.Expedientes.Where(e => idsExp.Contains(e.Id) && !e.BloqueoLegal).ToListAsync(ct))
        {
            e.BloqueoLegal = true; e.MotivoBloqueo = motivo;
            if (nuevosIds.Contains(e.Id) && e.ResponsableId is { } r) avisar.Add(r);
        }
        foreach (var d in await db.Documentos.Where(d => idsDoc.Contains(d.Id) && !d.BloqueoLegal).ToListAsync(ct))
        {
            d.BloqueoLegal = true; d.MotivoBloqueo = motivo;
            if (nuevosIds.Contains(d.Id)) avisar.Add(d.CreadoPor);
        }
        await db.SaveChangesAsync(ct);
        return (nuevos.Count, avisar);
    }

    /// <summary>
    /// Tras quitar elementos o levantar un congelamiento: cada elemento sigue retenido si otro congelamiento activo lo tiene
    /// (pasa a su motivo); si no, se libera solo cuando el bloqueo venía de este congelamiento (un bloqueo propio se respeta).
    /// </summary>
    internal static async Task LiberarAsync(SgdiDbContext db, CongelamientoLegal c, IReadOnlyCollection<ElementoCongelado> elementos, CancellationToken ct)
    {
        if (elementos.Count == 0) return;
        var ids = elementos.Select(x => x.EntidadId).ToList();
        var otros = await db.ElementosCongelados.AsNoTracking().Where(x => x.CongelamientoId != c.Id && ids.Contains(x.EntidadId))
            .Join(db.Congelamientos.AsNoTracking().Where(k => k.Activo), x => x.CongelamientoId, k => k.Id, (x, k) => new { x.EntidadId, k.Codigo, k.Nombre })
            .ToListAsync(ct);
        var porElemento = otros.GroupBy(o => o.EntidadId).ToDictionary(g => g.Key, g => Recortar($"{g.First().Codigo} · {g.First().Nombre}"));
        var prefijo = c.Codigo + " ·";
        var idsExp = elementos.Where(x => x.EntidadTipo == Expediente).Select(x => x.EntidadId).ToList();
        var idsDoc = elementos.Where(x => x.EntidadTipo == Documento).Select(x => x.EntidadId).ToList();
        foreach (var e in await db.Expedientes.Where(e => idsExp.Contains(e.Id)).ToListAsync(ct))
        {
            var esDeEste = e.MotivoBloqueo?.StartsWith(prefijo, StringComparison.Ordinal) == true;
            if (porElemento.TryGetValue(e.Id, out var m)) { if (esDeEste || !e.BloqueoLegal) { e.BloqueoLegal = true; e.MotivoBloqueo = m; } }
            else if (esDeEste) { e.BloqueoLegal = false; e.MotivoBloqueo = null; }
        }
        foreach (var d in await db.Documentos.Where(d => idsDoc.Contains(d.Id)).ToListAsync(ct))
        {
            var esDeEste = d.MotivoBloqueo?.StartsWith(prefijo, StringComparison.Ordinal) == true;
            if (porElemento.TryGetValue(d.Id, out var m)) { if (esDeEste || !d.BloqueoLegal) { d.BloqueoLegal = true; d.MotivoBloqueo = m; } }
            else if (esDeEste) { d.BloqueoLegal = false; d.MotivoBloqueo = null; }
        }
    }

    /// <summary>Congelamiento activo que retiene un expediente o documento (para no levantar su bloqueo a mano).</summary>
    internal static async Task<string?> RetenidoPorAsync(SgdiDbContext db, string tipo, Guid id, CancellationToken ct)
        => await db.ElementosCongelados.AsNoTracking().Where(x => x.EntidadTipo == tipo && x.EntidadId == id)
            .Join(db.Congelamientos.AsNoTracking().Where(k => k.Activo), x => x.CongelamientoId, k => k.Id, (x, k) => k.Codigo).FirstOrDefaultAsync(ct);

    /// <summary>Un documento está retenido si lo está él o su expediente.</summary>
    internal static async Task<bool> DocumentoRetenidoAsync(SgdiDbContext db, Documento d, CancellationToken ct)
        => d.BloqueoLegal || (d.ExpedienteId is { } e && await db.Expedientes.AnyAsync(x => x.Id == e && x.BloqueoLegal, ct));

    /// <summary>Revisión periódica: lo creado después con los criterios de un congelamiento activo queda retenido.</summary>
    public static async Task RevisarAsync(IServiceProvider sp, CancellationToken ct)
    {
        var db = sp.GetRequiredService<SgdiDbContext>();
        var reloj = sp.GetRequiredService<TimeProvider>();
        var avisos = sp.GetRequiredService<ServicioNotificaciones>();
        foreach (var c in await db.Congelamientos.Where(c => c.Activo && c.IncluyeNuevos).ToListAsync(ct))
        {
            var (nuevos, avisar) = await AplicarAsync(db, c, reloj.GetUtcNow(), ct);
            if (nuevos > 0) await AvisarAsync(avisos, c, avisar, null, ct);
        }
    }

    private static Task AvisarAsync(ServicioNotificaciones avisos, CongelamientoLegal c, IEnumerable<Guid> usuarios, Guid? excepto, CancellationToken ct)
        => avisos.AUsuariosAsync(usuarios, new Aviso("congelamiento.aviso", $"Congelamiento legal {c.Codigo}: no elimine ni altere",
            $"«{c.Nombre}»{(c.Referencia is { Length: > 0 } r ? $" ({r})" : "")}. Expedientes o documentos a su cargo quedaron retenidos: consérvelos tal como están hasta que se levante.",
            "/congelamientos", ForzarCorreo: true), excepto, ct);

    private static async Task<IResult> Listar(SgdiDbContext db, CancellationToken ct, bool? activos = null)
    {
        var q = db.Congelamientos.AsNoTracking();
        if (activos is { } a) q = q.Where(c => c.Activo == a);
        var lista = await q.OrderByDescending(c => c.Activo).ThenByDescending(c => c.CreadoEn).Take(500).ToListAsync(ct);
        var ids = lista.Select(c => c.Id).ToList();
        var conteos = await db.ElementosCongelados.AsNoTracking().Where(x => ids.Contains(x.CongelamientoId))
            .GroupBy(x => new { x.CongelamientoId, x.EntidadTipo }).Select(g => new { g.Key.CongelamientoId, g.Key.EntidadTipo, N = g.Count() }).ToListAsync(ct);
        var personas = lista.Select(c => c.CreadoPorId).Distinct().ToList();
        var nombres = await db.Usuarios.AsNoTracking().Where(u => personas.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
        int N(Guid id, string t) => conteos.FirstOrDefault(x => x.CongelamientoId == id && x.EntidadTipo == t)?.N ?? 0;
        return Results.Ok(lista.Select(c => new CongelamientoListaDto(c.Id, c.Codigo, c.Nombre, c.Referencia, c.Activo, N(c.Id, Expediente), N(c.Id, Documento),
            c.CreadoEn, nombres.GetValueOrDefault(c.CreadoPorId), c.LevantadoEn)));
    }

    private static async Task<IResult> Obtener(Guid id, SgdiDbContext db, CancellationToken ct)
    {
        var c = await db.Congelamientos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Respuestas.NoEncontrado("El congelamiento");
        var elementos = await db.ElementosCongelados.AsNoTracking().Where(x => x.CongelamientoId == id).ToListAsync(ct);
        var idsExp = elementos.Where(x => x.EntidadTipo == Expediente).Select(x => x.EntidadId).ToList();
        var idsDoc = elementos.Where(x => x.EntidadTipo == Documento).Select(x => x.EntidadId).ToList();
        var exps = await db.Expedientes.AsNoTracking().Where(e => idsExp.Contains(e.Id)).Select(e => new { e.Id, e.Codigo, e.Titulo, e.Serie }).ToDictionaryAsync(e => e.Id, ct);
        var docs = await db.Documentos.AsNoTracking().Where(d => idsDoc.Contains(d.Id)).Select(d => new { d.Id, d.Codigo, d.Titulo, d.Serie }).ToDictionaryAsync(d => d.Id, ct);
        var personas = new[] { c.CreadoPorId, c.LevantadoPorId ?? Guid.Empty }.Distinct().ToList();
        var nombres = await db.Usuarios.AsNoTracking().Where(u => personas.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
        var unidad = c.UnidadId is { } u ? await db.Unidades.AsNoTracking().Where(x => x.Id == u).Select(x => x.Nombre).FirstOrDefaultAsync(ct) : null;
        var dtos = elementos.Select(x => x.EntidadTipo == Expediente
                ? exps.TryGetValue(x.EntidadId, out var e) ? new ElementoCongeladoDto(x.Id, x.EntidadTipo, x.EntidadId, e.Codigo, e.Titulo, e.Serie, x.Manual, x.AgregadoEn) : null
                : docs.TryGetValue(x.EntidadId, out var d) ? new ElementoCongeladoDto(x.Id, x.EntidadTipo, x.EntidadId, d.Codigo, d.Titulo, d.Serie, x.Manual, x.AgregadoEn) : null)
            .OfType<ElementoCongeladoDto>().OrderBy(x => x.EntidadTipo).ThenBy(x => x.Codigo).ToList();
        return Results.Ok(new CongelamientoDto(c.Id, c.Codigo, c.Nombre, c.Referencia, c.Motivo, Series(c.Series), c.UnidadId, unidad, c.Desde, c.Hasta, c.IncluyeNuevos,
            c.Activo, c.CreadoEn, nombres.GetValueOrDefault(c.CreadoPorId), c.LevantadoEn, c.LevantadoPorId is { } lp ? nombres.GetValueOrDefault(lp) : null,
            c.MotivoLevantamiento, dtos));
    }

    private static async Task<IResult> VistaPrevia(CriteriosCongelamiento c, SgdiDbContext db, CancellationToken ct)
    {
        var (exps, docs) = await CoincidenAsync(db, c, ct);
        var muestra = await db.Expedientes.AsNoTracking().Where(e => exps.Contains(e.Id)).OrderBy(e => e.Codigo).Take(8).Select(e => e.Codigo + " · " + e.Titulo).ToListAsync(ct);
        return Results.Ok(new VistaPreviaCongelamiento(exps.Count, docs.Count, muestra));
    }

    private static async Task<IResult?> ValidarAsync(SolicitudCongelamiento s, SgdiDbContext db, CancellationToken ct)
    {
        if (s.Desde is { } d && s.Hasta is { } h && h < d) return Respuestas.Validacion("hasta", "La fecha final es anterior a la inicial.");
        var series = (s.Series ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        if (series.Count > 0)
        {
            var existen = await db.Clasificacion.AsNoTracking().Where(n => series.Contains(n.Codigo)).Select(n => n.Codigo).ToListAsync(ct);
            if (series.FirstOrDefault(x => !existen.Contains(x)) is { } mala) return Respuestas.Validacion("series", $"La serie {mala} no existe en el cuadro de clasificación.");
        }
        if (s.UnidadId is { } u && !await db.Unidades.AnyAsync(x => x.Id == u, ct)) return Respuestas.Validacion("unidadId", "La unidad no existe.");
        var sinCriterios = series.Count == 0 && s.UnidadId is null && s.Desde is null && s.Hasta is null;
        if (sinCriterios && (s.Expedientes?.Count ?? 0) == 0 && (s.Documentos?.Count ?? 0) == 0)
            return Respuestas.Validacion("series", "Indique criterios (serie, unidad o fechas) o elija expedientes o documentos.");
        return null;
    }

    private static async Task<IResult> Crear(SolicitudCongelamiento s, HttpContext http, SgdiDbContext db, ServicioConsecutivos consecutivos, ServicioNotificaciones avisos,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (await ValidarAsync(s, db, ct) is { } error) return error;
        var yo = http.User.IdObligatorio();
        var ahora = reloj.GetUtcNow();
        var c = new CongelamientoLegal
        {
            Codigo = await consecutivos.SiguienteAsync("congelamiento", ct), Nombre = s.Nombre.Trim(), Referencia = Vacio(s.Referencia), Motivo = s.Motivo.Trim(),
            Series = (s.Series ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct() is var se && se.Any() ? string.Join(',', se) : null,
            UnidadId = s.UnidadId, Desde = s.Desde, Hasta = s.Hasta, IncluyeNuevos = s.IncluyeNuevos, CreadoPorId = yo, CreadoEn = ahora,
        };
        db.Congelamientos.Add(c);
        var exps = (s.Expedientes ?? []).Distinct().ToList();
        var docs = (s.Documentos ?? []).Distinct().ToList();
        var expsValidos = await db.Expedientes.Where(e => exps.Contains(e.Id) && e.Fase != FaseArchivo.Eliminado).Select(e => e.Id).ToListAsync(ct);
        var docsValidos = await db.Documentos.Where(d => docs.Contains(d.Id) && d.Estado != EstadoDocumento.Eliminado).Select(d => d.Id).ToListAsync(ct);
        db.ElementosCongelados.AddRange(expsValidos.Select(i => new ElementoCongelado { CongelamientoId = c.Id, EntidadTipo = Expediente, EntidadId = i, Manual = true, AgregadoEn = ahora }));
        db.ElementosCongelados.AddRange(docsValidos.Select(i => new ElementoCongelado { CongelamientoId = c.Id, EntidadTipo = Documento, EntidadId = i, Manual = true, AgregadoEn = ahora }));
        await db.SaveChangesAsync(ct);
        var (_, avisar) = await AplicarAsync(db, c, ahora, ct);
        // Los agregados a mano también se avisan.
        avisar.UnionWith(await db.Expedientes.AsNoTracking().Where(e => expsValidos.Contains(e.Id) && e.ResponsableId != null).Select(e => e.ResponsableId!.Value).ToListAsync(ct));
        avisar.UnionWith(await db.Documentos.AsNoTracking().Where(d => docsValidos.Contains(d.Id)).Select(d => d.CreadoPor).ToListAsync(ct));
        var total = await db.ElementosCongelados.CountAsync(x => x.CongelamientoId == c.Id, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "congelamiento.creado", Severidad: SeveridadEvento.Alta,
            Descripcion: $"Congelamiento legal {c.Codigo} «{c.Nombre}»: {total} elementos retenidos.", EntidadTipo: "CongelamientoLegal", EntidadId: c.Id.ToString(),
            Detalle: new { c.Codigo, c.Referencia, c.Series, c.UnidadId, c.Desde, c.Hasta, c.IncluyeNuevos, total }), ct);
        await AvisarAsync(avisos, c, avisar, yo, ct);
        return Results.Created($"/api/congelamientos/{c.Id}", new { c.Id, c.Codigo, elementos = total });
    }

    private static async Task<IResult> Agregar(Guid id, SolicitudElementoCongelado s, HttpContext http, SgdiDbContext db, ServicioNotificaciones avisos,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var c = await db.Congelamientos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Respuestas.NoEncontrado("El congelamiento");
        if (!c.Activo) return Respuestas.Error("El congelamiento ya se levantó.", 409);
        if ((s.ExpedienteId is null) == (s.DocumentoId is null)) return Respuestas.Validacion("expedienteId", "Indique un expediente o un documento.");
        var (tipo, eid) = s.ExpedienteId is { } e ? (Expediente, e) : (Documento, s.DocumentoId!.Value);
        string codigo; Guid? avisar;
        if (tipo == Expediente)
        {
            var x = await db.Expedientes.AsNoTracking().Where(v => v.Id == eid && v.Fase != FaseArchivo.Eliminado).Select(v => new { v.Codigo, v.ResponsableId }).FirstOrDefaultAsync(ct);
            if (x is null) return Respuestas.NoEncontrado("El expediente");
            codigo = x.Codigo; avisar = x.ResponsableId;
        }
        else
        {
            var x = await db.Documentos.AsNoTracking().Where(v => v.Id == eid && v.Estado != EstadoDocumento.Eliminado).Select(v => new { v.Codigo, v.CreadoPor }).FirstOrDefaultAsync(ct);
            if (x is null) return Respuestas.NoEncontrado("El documento");
            codigo = x.Codigo; avisar = x.CreadoPor;
        }
        if (await db.ElementosCongelados.AnyAsync(x => x.CongelamientoId == id && x.EntidadTipo == tipo && x.EntidadId == eid, ct))
            return Respuestas.Error($"{codigo} ya está en este congelamiento.", 409);
        db.ElementosCongelados.Add(new ElementoCongelado { CongelamientoId = id, EntidadTipo = tipo, EntidadId = eid, Manual = true, AgregadoEn = reloj.GetUtcNow() });
        await db.SaveChangesAsync(ct);
        await AplicarAsync(db, c, reloj.GetUtcNow(), ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "congelamiento.agregado", Severidad: SeveridadEvento.Alta,
            Descripcion: $"Se agregó {codigo} al congelamiento legal {c.Codigo}.", EntidadTipo: tipo, EntidadId: eid.ToString()), ct);
        if (avisar is { } p) await AvisarAsync(avisos, c, [p], http.User.IdObligatorio(), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Quitar(Guid id, Guid elemento, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var c = await db.Congelamientos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Respuestas.NoEncontrado("El congelamiento");
        if (!c.Activo) return Respuestas.Error("El congelamiento ya se levantó.", 409);
        var el = await db.ElementosCongelados.FirstOrDefaultAsync(x => x.Id == elemento && x.CongelamientoId == id, ct);
        if (el is null) return Respuestas.NoEncontrado("El elemento");
        if (!el.Manual && TieneCriterios(c))
            return Respuestas.Error("Este elemento entró por los criterios del congelamiento: para liberarlo hay que levantar el congelamiento o crear uno con otros criterios.", 409);
        db.ElementosCongelados.Remove(el);
        await LiberarAsync(db, c, [el], ct);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "congelamiento.quitado", Severidad: SeveridadEvento.Alta,
            Descripcion: $"Se quitó un {el.EntidadTipo.ToLowerInvariant()} del congelamiento legal {c.Codigo}.", EntidadTipo: el.EntidadTipo, EntidadId: el.EntidadId.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Levantar(Guid id, SolicitudLevantar s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var c = await db.Congelamientos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Respuestas.NoEncontrado("El congelamiento");
        if (!c.Activo) return Respuestas.Error("El congelamiento ya se levantó.", 409);
        c.Activo = false; c.LevantadoEn = reloj.GetUtcNow(); c.LevantadoPorId = http.User.IdObligatorio(); c.MotivoLevantamiento = s.Motivo.Trim();
        await db.SaveChangesAsync(ct);
        var elementos = await db.ElementosCongelados.AsNoTracking().Where(x => x.CongelamientoId == id).ToListAsync(ct);
        await LiberarAsync(db, c, elementos, ct);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "congelamiento.levantado", Severidad: SeveridadEvento.Alta,
            Descripcion: $"Se levantó el congelamiento legal {c.Codigo} «{c.Nombre}» ({elementos.Count} elementos): {c.MotivoLevantamiento}",
            EntidadTipo: "CongelamientoLegal", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Reaplicar(Guid id, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var c = await db.Congelamientos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Respuestas.NoEncontrado("El congelamiento");
        var (nuevos, _) = await AplicarAsync(db, c, reloj.GetUtcNow(), ct);
        return Results.Ok(new { nuevos });
    }

    private static async Task<IResult> De(string tipo, Guid entidad, SgdiDbContext db, CancellationToken ct)
    {
        var t = tipo.Equals("expediente", StringComparison.OrdinalIgnoreCase) ? Expediente : Documento;
        var l = await db.ElementosCongelados.AsNoTracking().Where(x => x.EntidadTipo == t && x.EntidadId == entidad)
            .Join(db.Congelamientos.AsNoTracking().Where(k => k.Activo), x => x.CongelamientoId, k => k.Id, (x, k) => new CongelamientoDeElementoDto(k.Id, k.Codigo, k.Nombre, k.Referencia))
            .ToListAsync(ct);
        return Results.Ok(l);
    }

    private static string? Vacio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string Recortar(string s) => s.Length <= 500 ? s : s[..500];
}
