using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Documentos;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>
/// Acuerdos en el portal de transparencia. Solo se publican los de órganos que lo tienen activado, con nivel de acceso público
/// y ya en firme, salvo los que la Secretaría retiró con justificación. Se muestra la unidad responsable, nunca el nombre de la persona.
/// </summary>
public static class PortalAcuerdosApi
{
    private const int TamanoPagina = 20;

    public sealed record OrganoPublico(Guid Id, string Codigo, string Nombre);

    public sealed record AcuerdoPublico(string Numero, string Organo, string Sesion, DateOnly FechaSesion, string Articulo, string Titulo, string Texto, TipoAcuerdo Tipo,
        string Estado, int Avance, DateOnly? Vence, DateOnly? Cumplido, string? Unidad, string? Tema);

    public sealed record ResumenPublico(int Total, int Cumplidos, int EnEjecucion, int Vencidos, double? PorcentajeCumplimiento);

    public sealed record PaginaPublica(IReadOnlyList<OrganoPublico> Organos, IReadOnlyList<int> Anios, ResumenPublico Resumen, IReadOnlyList<AcuerdoPublico> Filas,
        int Pagina, int Paginas, int Coincidencias);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/publico/acuerdos").WithTags("Portal de consulta").AllowAnonymous();
        g.MapGet("/organos", Organos);
        g.MapGet("", Listar);
        g.MapGet("/actas", Actas);
        g.MapGet("/actas/{id:guid}/pdf", ActaPdf);
    }

    public sealed record ActaPublica(Guid Id, string Organo, string CodigoOrgano, string Sesion, TipoSesionOrgano Tipo, DateOnly Fecha, DateTimeOffset Publicada, bool Firmada);

    /// <summary>Actas aprobadas que la Secretaría publicó (o se publicaron solas al aprobarse) en órganos que publican en el portal.</summary>
    internal static IQueryable<SesionOrgano> ActasPublicadas(SgdiDbContext db)
        => from s in db.SesionesOrgano.AsNoTracking()
           join o in db.OrganosColegiados.AsNoTracking() on s.OrganoId equals o.Id
           where o.PublicarEnPortal && o.Activo && s.ActaAprobada && s.ActaPublicadaEn != null && s.ActaPublica != null
           select s;

    private static async Task<IResult> Actas(Guid? organo, int? anio, SgdiDbContext db, CancellationToken ct)
    {
        var q = ActasPublicadas(db);
        if (organo is { } oid) q = q.Where(s => s.OrganoId == oid);
        if (anio is { } y) q = q.Where(s => s.Fecha.Year == y);
        var filas = await (from s in q
                           join o in db.OrganosColegiados on s.OrganoId equals o.Id
                           orderby s.Fecha descending, s.Consecutivo descending
                           select new ActaPublica(s.Id, o.Nombre, o.Codigo, s.Numero, s.Tipo, s.Fecha, s.ActaPublicadaEn!.Value,
                               s.EstadoActa == EstadoActaSesion.Firmada || s.EstadoActa == EstadoActaSesion.Asentada))
            .Take(500).ToListAsync(ct);
        var anios = await ActasPublicadas(db).Select(s => s.Fecha.Year).Distinct().OrderByDescending(x => x).ToListAsync(ct);
        return Results.Ok(new { filas, anios });
    }

    private static async Task<IResult> ActaPdf(Guid id, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        var x = await (from s in ActasPublicadas(db)
                       join o in db.OrganosColegiados on s.OrganoId equals o.Id
                       where s.Id == id
                       select new { s.ActaPublica, o.Codigo, s.Numero }).FirstOrDefaultAsync(ct);
        if (x?.ActaPublica is null) return Results.NotFound();
        http.Response.Headers.CacheControl = "public, max-age=300";
        return Results.File(await almacenamiento.LeerArchivoAsync(x.ActaPublica, ct), "application/pdf", $"acta-{x.Codigo}-{x.Numero}.pdf");
    }

    /// <summary>Estados que se publican: en firme en adelante (nunca borradores ni pendientes de firmeza).</summary>
    internal static readonly EstadoAcuerdo[] Publicables =
        [EstadoAcuerdo.EnFirme, EstadoAcuerdo.PorIniciar, EstadoAcuerdo.EnProceso, EstadoAcuerdo.EnValidacion, EstadoAcuerdo.Cumplido, EstadoAcuerdo.Archivado, EstadoAcuerdo.Suspendido];

    /// <summary>Estado en palabras para la ciudadanía.</summary>
    internal static string EstadoPublico(EstadoAcuerdo e, TipoAcuerdo t, bool atrasado) => e switch
    {
        EstadoAcuerdo.Cumplido => "Cumplido",
        EstadoAcuerdo.Suspendido => "Suspendido",
        EstadoAcuerdo.Archivado => t == TipoAcuerdo.TrasladoComision ? "Trasladado a comisión" : "Informativo",
        EstadoAcuerdo.EnValidacion => "En verificación",
        _ when atrasado => "Vencido",
        _ => "En ejecución",
    };

    internal static IQueryable<Acuerdo> Base(SgdiDbContext db)
        => from a in db.Acuerdos.AsNoTracking()
           join o in db.OrganosColegiados.AsNoTracking() on a.OrganoId equals o.Id
           where o.PublicarEnPortal && o.Activo && a.NivelAcceso == NivelesAcceso.Publico && a.Firme && !a.RetiradoDelPortal && Publicables.Contains(a.Estado)
           select a;

    private static async Task<IResult> Organos(SgdiDbContext db, CancellationToken ct)
        => Results.Ok(await db.OrganosColegiados.AsNoTracking().Where(o => o.PublicarEnPortal && o.Activo).OrderBy(o => o.Nombre)
            .Select(o => new OrganoPublico(o.Id, o.Codigo, o.Nombre)).ToListAsync(ct));

    private static async Task<IResult> Listar(Guid? organo, int? anio, string? estado, string? q, int? pagina, SgdiDbContext db, ServicioAcuerdos servicio, CancellationToken ct)
    {
        var hoy = await servicio.HoyAsync(ct);
        var organos = await db.OrganosColegiados.AsNoTracking().Where(o => o.PublicarEnPortal && o.Activo).OrderBy(o => o.Nombre)
            .Select(o => new OrganoPublico(o.Id, o.Codigo, o.Nombre)).ToListAsync(ct);
        var baseQ = Base(db);
        var anios = await (from a in baseQ join s in db.SesionesOrgano on a.SesionId equals s.Id select s.Fecha.Year).Distinct().OrderByDescending(x => x).ToListAsync(ct);

        var filtro = baseQ;
        if (organo is { } o) filtro = filtro.Where(a => a.OrganoId == o);
        if (anio is { } y) filtro = from a in filtro join s in db.SesionesOrgano on a.SesionId equals s.Id where s.Fecha.Year == y select a;
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim().ToLower();
            filtro = filtro.Where(a => a.Numero.ToLower().Contains(t) || a.Titulo.ToLower().Contains(t) || a.Texto.ToLower().Contains(t));
        }
        // Todos los de la selección (sin el filtro de estado) para el resumen; son pocos miles a lo sumo.
        var todos = await (from a in filtro
                           join s in db.SesionesOrgano on a.SesionId equals s.Id
                           join og in db.OrganosColegiados on a.OrganoId equals og.Id
                           orderby s.Fecha descending, a.Numero
                           select new { a.Id, a.Numero, organo = og.Nombre, sesion = s.Numero, s.Fecha, a.Articulo, a.Titulo, a.Texto, a.Tipo, a.Estado, a.Avance, a.VenceEn, a.CumplidoEn, a.TemaId })
            .ToListAsync(ct);
        var filas = todos.Select(a => (a, publico: EstadoPublico(a.Estado, a.Tipo, ReglasAcuerdo.Atrasado(a.Estado, a.VenceEn, hoy)))).ToList();
        var conTareas = filas.Where(f => ReglasAcuerdo.GeneraTareas(f.a.Tipo)).ToList();
        var cumplidos = conTareas.Count(f => f.a.Estado == EstadoAcuerdo.Cumplido);
        var resumen = new ResumenPublico(filas.Count, cumplidos, conTareas.Count(f => f.publico is "En ejecución" or "En verificación"), conTareas.Count(f => f.publico == "Vencido"),
            conTareas.Count == 0 ? null : Math.Round(100.0 * cumplidos / conTareas.Count, 1));
        if (!string.IsNullOrWhiteSpace(estado)) filas = filas.Where(f => string.Equals(f.publico, estado, StringComparison.OrdinalIgnoreCase)).ToList();

        var paginas = Math.Max(1, (filas.Count + TamanoPagina - 1) / TamanoPagina);
        var p = Math.Clamp(pagina ?? 1, 1, paginas);
        var pagina1 = filas.Skip((p - 1) * TamanoPagina).Take(TamanoPagina).ToList();
        var ids = pagina1.Select(f => f.a.Id).ToList();
        var unidades = await (from x in db.AsignacionesAcuerdo.AsNoTracking()
                              join u in db.Unidades.AsNoTracking() on x.UnidadId equals u.Id
                              where ids.Contains(x.AcuerdoId) && x.Activa && x.Principal
                              select new { x.AcuerdoId, u.Nombre }).ToListAsync(ct);
        var temaIds = pagina1.Where(f => f.a.TemaId != null).Select(f => f.a.TemaId!.Value).Distinct().ToList();
        var temas = await db.TemasAcuerdo.AsNoTracking().Where(t => temaIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Nombre, ct);
        var salida = pagina1.Select(f => new AcuerdoPublico(f.a.Numero, f.a.organo, f.a.sesion, f.a.Fecha, f.a.Articulo, f.a.Titulo, f.a.Texto, f.a.Tipo, f.publico,
            f.a.Avance, f.a.VenceEn, f.a.CumplidoEn is { } c ? DateOnly.FromDateTime(c.UtcDateTime) : null,
            unidades.FirstOrDefault(u => u.AcuerdoId == f.a.Id)?.Nombre, f.a.TemaId is { } ti ? temas.GetValueOrDefault(ti) : null)).ToList();
        return Results.Ok(new PaginaPublica(organos, anios, resumen, salida, p, paginas, filas.Count));
    }
}
