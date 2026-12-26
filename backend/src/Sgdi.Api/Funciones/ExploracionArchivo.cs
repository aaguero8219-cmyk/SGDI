using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;

namespace Sgdi.Api.Funciones;

/// <summary>Filtros de la lista de expedientes (los mismos para listar, exportar y agrupar).</summary>
public sealed class FiltroExpedientes
{
    public string? Texto { get; set; }
    /// <summary>Solo estos (ids separados por coma): para mostrar lo ya elegido en un selector.</summary>
    public string? Ids { get; set; }
    /// <summary>Solo estos códigos (separados por coma).</summary>
    public string? Codigos { get; set; }
    public EstadoExpediente? Estado { get; set; }
    public string? Serie { get; set; }
    /// <summary>Con la serie, incluye sus subseries.</summary>
    public bool? Subseries { get; set; }
    public FaseArchivo? Fase { get; set; }
    public Guid? Area { get; set; }
    public Guid? Proceso { get; set; }
    public string? Nivel { get; set; }
    /// <summary>Apertura desde / hasta (fecha local del día).</summary>
    public DateOnly? Desde { get; set; }
    public DateOnly? Hasta { get; set; }
    public bool? Bloqueo { get; set; }
    public bool? Fisico { get; set; }
    /// <summary>Solo los que tienen a la persona como responsable.</summary>
    public bool? Mios { get; set; }
    /// <summary>Cerrados de una serie con evento de retención cuya fecha aún no se registra.</summary>
    public bool? EsperaEvento { get; set; }
    /// <summary>Sin asignar: «area», «proceso» o «serie».</summary>
    public string? Sin { get; set; }
    /// <summary>recientes (por defecto), antiguos, codigo, titulo, documentos.</summary>
    public string? Orden { get; set; }
}

/// <summary>Filtros de la lista de documentos.</summary>
public sealed class FiltroDocumentos
{
    public string? Texto { get; set; }
    /// <summary>Solo estos (ids separados por coma): para mostrar lo ya elegido en un selector.</summary>
    public string? Ids { get; set; }
    /// <summary>Solo estos códigos (separados por coma).</summary>
    public string? Codigos { get; set; }
    public string? Tipo { get; set; }
    /// <summary>Con <see cref="Tipo"/>: clave de uno de sus datos propios y el valor (o el rango) que debe tener.</summary>
    public string? Dato { get; set; }
    public string? DatoValor { get; set; }
    public string? DatoDesde { get; set; }
    public string? DatoHasta { get; set; }
    public string? Nivel { get; set; }
    public Guid? ExpedienteId { get; set; }
    public EstadoDocumento? Estado { get; set; }
    public DateOnly? Desde { get; set; }
    public DateOnly? Hasta { get; set; }
    public Guid? Area { get; set; }
    public Guid? Proceso { get; set; }
    public string? Serie { get; set; }
    public bool? Subseries { get; set; }
    public FaseArchivo? Fase { get; set; }
    /// <summary>true: solo sueltos (sin expediente); false: solo dentro de expedientes.</summary>
    public bool? Sueltos { get; set; }
    public string? Sin { get; set; }
    /// <summary>true: solo los que les falta algún dato obligatorio (tipo, productor, destino, correspondencia, De/Para).</summary>
    public bool? Incompletos { get; set; }
    public bool? Correspondencia { get; set; }
    public Guid? UnidadDestino { get; set; }
    /// <summary>recientes (por defecto), antiguos, codigo, titulo, fecha.</summary>
    public string? Orden { get; set; }
}

/// <summary>Nodo de la vista agrupada: un área, un proceso o una sección, serie o subserie, con cuántos elementos tiene.</summary>
public sealed record NodoGrupo(string Clave, string Codigo, string Nombre, string? Padre, int Propios, int Total, bool Activo);
public sealed record VistaAgrupada(string Por, IReadOnlyList<NodoGrupo> Nodos, int SinAsignar, int Total);

/// <summary>
/// Exploración del archivo: filtros comunes de expedientes y documentos y la vista agrupada por las dos estructuras de
/// clasificación (área productora o proceso productor) o por el cuadro de clasificación (serie). Cada grupo cuenta lo
/// propio y lo que está debajo, y solo lo que la persona puede ver.
/// </summary>
public static class ExploracionArchivo
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/expedientes/grupos", GruposExpedientes).WithTags("Expedientes").RequierePermiso(Permisos.ExpedientesVer);
        app.MapGet("/api/documentos/grupos", GruposDocumentos).WithTags("Documentos").RequierePermiso(Permisos.DocumentosVer);
    }

    /// <summary>Códigos de una serie y de todo lo que cuelga de ella en el cuadro.</summary>
    internal static async Task<List<string>> SeriesConSubseriesAsync(SgdiDbContext db, string codigo, CancellationToken ct)
    {
        var nodos = await db.Clasificacion.AsNoTracking().Select(n => new { n.Id, n.Codigo, n.PadreId }).ToListAsync(ct);
        var raiz = nodos.FirstOrDefault(n => n.Codigo == codigo);
        if (raiz is null) return [codigo];
        var hijos = nodos.Where(n => n.PadreId is not null).ToLookup(n => n.PadreId!.Value);
        var r = new List<string>();
        var pila = new Stack<Guid>([raiz.Id]);
        while (pila.Count > 0)
        {
            var id = pila.Pop();
            r.Add(nodos.First(n => n.Id == id).Codigo);
            foreach (var h in hijos[id]) pila.Push(h.Id);
        }
        return r;
    }

    /// <summary>Lista separada por comas (máximo 200 elementos).</summary>
    internal static string[] Lista(string? texto) =>
        string.IsNullOrWhiteSpace(texto) ? [] : texto.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().Take(200).ToArray();

    internal static Guid[] ListaIds(string? texto) => Lista(texto).Select(x => Guid.TryParse(x, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToArray();

    private static DateTimeOffset Inicio(DateOnly d) => new(d.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    internal static async Task<IQueryable<Expediente>> FiltrarAsync(IQueryable<Expediente> q, FiltroExpedientes f, Guid yo, SgdiDbContext db, ServicioProductor productor,
        CancellationToken ct, string? omitir = null)
    {
        if (!string.IsNullOrWhiteSpace(f.Texto))
        {
            var texto = f.Texto.Trim();
            var t = $"%{texto}%";
            q = db.Database.IsNpgsql()
                ? q.Where(e => EF.Functions.ILike(e.Titulo, t) || EF.Functions.ILike(e.Codigo, t) || EF.Functions.ILike(e.Descripcion!, t))
                : q.Where(e => e.Titulo.Contains(texto) || e.Codigo.Contains(texto));
        }
        if (f.Ids is not null) { var ids = ListaIds(f.Ids); q = q.Where(e => ids.Contains(e.Id)); }
        if (f.Codigos is not null) { var cods = Lista(f.Codigos); q = q.Where(e => cods.Contains(e.Codigo)); }
        if (f.Estado is { } est) q = q.Where(e => e.Estado == est);
        if (f.Fase is { } fase) q = q.Where(e => e.Fase == fase);
        if (!string.IsNullOrWhiteSpace(f.Nivel)) q = q.Where(e => e.NivelAcceso == f.Nivel);
        if (f.Desde is { } d) { var i = Inicio(d); q = q.Where(e => e.CreadoEn >= i); }
        if (f.Hasta is { } h) { var i = Inicio(h.AddDays(1)); q = q.Where(e => e.CreadoEn < i); }
        if (f.Bloqueo is { } b) q = q.Where(e => e.BloqueoLegal == b);
        if (f.Fisico is { } fi) q = q.Where(e => e.TieneFisico == fi);
        if (f.Mios == true) q = q.Where(e => e.ResponsableId == yo);
        if (f.EsperaEvento == true)
            q = q.Where(e => e.Estado == EstadoExpediente.Cerrado && e.FechaEvento == null && e.Fase == FaseArchivo.Gestion
                && db.Clasificacion.Any(n => n.Codigo == e.Serie && n.EventoRetencion != null));
        if (omitir != "serie" && !string.IsNullOrWhiteSpace(f.Serie))
        {
            var codigos = f.Subseries == true ? await SeriesConSubseriesAsync(db, f.Serie.Trim(), ct) : [f.Serie.Trim()];
            q = q.Where(e => e.Serie != null && codigos.Contains(e.Serie));
        }
        // Por área o proceso se incluye todo lo que está debajo en la estructura.
        if (omitir != "area" && f.Area is { } a) { var ids = await productor.ConDescendientesAsync(a, ct); q = q.Where(e => e.AreaProductoraId != null && ids.Contains(e.AreaProductoraId.Value)); }
        if (omitir != "proceso" && f.Proceso is { } p) { var ids = await productor.ConDescendientesAsync(p, ct); q = q.Where(e => e.ProcesoProductorId != null && ids.Contains(e.ProcesoProductorId.Value)); }
        q = (f.Sin == omitir ? null : f.Sin) switch
        {
            "area" => q.Where(e => e.AreaProductoraId == null),
            "proceso" => q.Where(e => e.ProcesoProductorId == null),
            "serie" => q.Where(e => e.Serie == null),
            _ => q,
        };
        return q;
    }

    internal static IQueryable<Expediente> Ordenar(IQueryable<Expediente> q, string? orden) => orden switch
    {
        "antiguos" => q.OrderBy(e => e.CreadoEn),
        "codigo" => q.OrderBy(e => e.Codigo),
        "titulo" => q.OrderBy(e => e.Titulo),
        "documentos" => q.OrderByDescending(e => e.Documentos.Count).ThenByDescending(e => e.CreadoEn),
        _ => q.OrderByDescending(e => e.CreadoEn),
    };

    internal static async Task<IQueryable<Documento>> FiltrarAsync(IQueryable<Documento> q, FiltroDocumentos f, SgdiDbContext db, ServicioProductor productor,
        CancellationToken ct, string? omitir = null)
    {
        if (!string.IsNullOrWhiteSpace(f.Texto))
        {
            var texto = f.Texto.Trim();
            var t = $"%{texto}%";
            q = db.Database.IsNpgsql()
                ? q.Where(d => EF.Functions.ILike(d.Titulo, t) || EF.Functions.ILike(d.Codigo, t) || EF.Functions.ILike(d.Asunto!, t)
                    || EF.Functions.ILike(d.Remitente!, t) || EF.Functions.ILike(d.Destinatario!, t) || EF.Functions.ILike(d.PalabrasClave!, t)
                    || EF.Functions.ILike(d.NumeroOficial!, t))
                : q.Where(d => d.Titulo.Contains(texto) || d.Codigo.Contains(texto) || (d.Asunto != null && d.Asunto.Contains(texto))
                    || (d.Remitente != null && d.Remitente.Contains(texto, StringComparison.OrdinalIgnoreCase))
                    || (d.NumeroOficial != null && d.NumeroOficial.Contains(texto, StringComparison.OrdinalIgnoreCase)));
        }
        if (f.Ids is not null) { var ids = ListaIds(f.Ids); q = q.Where(d => ids.Contains(d.Id)); }
        if (f.Codigos is not null) { var cods = Lista(f.Codigos); q = q.Where(d => cods.Contains(d.Codigo)); }
        if (!string.IsNullOrWhiteSpace(f.Tipo)) q = q.Where(d => d.TipoDocumental == f.Tipo);
        if (!string.IsNullOrWhiteSpace(f.Tipo) && !string.IsNullOrWhiteSpace(f.Dato)
            && (!string.IsNullOrWhiteSpace(f.DatoValor) || !string.IsNullOrWhiteSpace(f.DatoDesde) || !string.IsNullOrWhiteSpace(f.DatoHasta)))
        {
            var campo = await db.CamposTipoDocumental.AsNoTracking().FirstOrDefaultAsync(c => c.TipoDocumental == f.Tipo && c.Clave == f.Dato, ct);
            // Un dato que no existe no deja pasar nada (mejor vacío que un resultado engañoso).
            if (campo is null) q = q.Where(_ => false);
            else
            {
                var vals = MetadatosApi.FiltrarValores(db.ValoresMetadato.AsNoTracking().Where(v => v.Clave == campo.Clave), campo, f.DatoValor, f.DatoDesde, f.DatoHasta);
                q = q.Where(d => vals.Any(v => v.DocumentoId == d.Id));
            }
        }
        if (!string.IsNullOrWhiteSpace(f.Nivel)) q = q.Where(d => d.NivelAcceso == f.Nivel);
        if (f.ExpedienteId is { } eid) q = q.Where(d => d.ExpedienteId == eid);
        if (f.Estado is { } est) q = q.Where(d => d.Estado == est);
        if (f.Desde is { } desde) q = q.Where(d => d.FechaDocumento >= desde);
        if (f.Hasta is { } hasta) q = q.Where(d => d.FechaDocumento <= hasta);
        if (f.Fase is { } fase) q = q.Where(d => d.Fase == fase);
        if (f.Sueltos is { } s) q = s ? q.Where(d => d.ExpedienteId == null) : q.Where(d => d.ExpedienteId != null);
        if (f.Incompletos is { } inc) q = q.Where(d => d.DatosCompletos != inc);
        if (f.Correspondencia is { } corr) q = q.Where(d => d.EsCorrespondencia == corr);
        if (f.UnidadDestino is { } ud) q = q.Where(d => d.UnidadesDestino.Contains(ud));
        if (omitir != "serie" && !string.IsNullOrWhiteSpace(f.Serie))
        {
            var codigos = f.Subseries == true ? await SeriesConSubseriesAsync(db, f.Serie.Trim(), ct) : [f.Serie.Trim()];
            // La serie de un documento es la suya (suelto) o la de su expediente.
            q = q.Where(d => (d.Serie ?? d.Expediente!.Serie) != null && codigos.Contains((d.Serie ?? d.Expediente!.Serie)!));
        }
        if (omitir != "area" && f.Area is { } a) { var ids = await productor.ConDescendientesAsync(a, ct); q = q.Where(d => d.AreaProductoraId != null && ids.Contains(d.AreaProductoraId.Value)); }
        if (omitir != "proceso" && f.Proceso is { } p) { var ids = await productor.ConDescendientesAsync(p, ct); q = q.Where(d => d.ProcesoProductorId != null && ids.Contains(d.ProcesoProductorId.Value)); }
        q = (f.Sin == omitir ? null : f.Sin) switch
        {
            "area" => q.Where(d => d.AreaProductoraId == null),
            "proceso" => q.Where(d => d.ProcesoProductorId == null),
            "serie" => q.Where(d => d.Serie == null && (d.Expediente == null || d.Expediente.Serie == null)),
            _ => q,
        };
        return q;
    }

    internal static IQueryable<Documento> Ordenar(IQueryable<Documento> q, string? orden) => orden switch
    {
        "antiguos" => q.OrderBy(d => d.CreadoEn),
        "codigo" => q.OrderBy(d => d.Codigo),
        "titulo" => q.OrderBy(d => d.Titulo),
        "fecha" => q.OrderByDescending(d => d.FechaDocumento).ThenByDescending(d => d.CreadoEn),
        _ => q.OrderByDescending(d => d.CreadoEn),
    };

    // ───────────── Vista agrupada ─────────────

    internal static string Omitir(string por) => por is "proceso" or "serie" ? por : "area";

    private static async Task<IResult> GruposExpedientes(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioProductor productor,
        [AsParameters] FiltroExpedientes f, CancellationToken ct, string por = "area")
    {
        var s = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        // Se agrupa con todos los filtros salvo el de la propia dimensión (el árbol muestra todos sus grupos).
        var q = await FiltrarAsync(ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), s), f, s.UsuarioId, db, productor, ct, omitir: Omitir(por));
        return por switch
        {
            "proceso" => Results.Ok(await PorNodoAsync(db, DimensionProductor.Procesos, "proceso",
                (await q.GroupBy(e => e.ProcesoProductorId).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct)).Select(x => (x.Key, x.N)), ct)),
            "serie" => Results.Ok(await PorSerieAsync(db,
                (await q.GroupBy(e => e.Serie).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct)).Select(x => (x.Key, x.N)), ct)),
            _ => Results.Ok(await PorNodoAsync(db, DimensionProductor.Organica, "area",
                (await q.GroupBy(e => e.AreaProductoraId).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct)).Select(x => (x.Key, x.N)), ct)),
        };
    }

    private static async Task<IResult> GruposDocumentos(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioProductor productor,
        [AsParameters] FiltroDocumentos f, CancellationToken ct, string por = "area")
    {
        var s = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var q = await FiltrarAsync(ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), s), f, db, productor, ct, omitir: Omitir(por));
        return Results.Ok(await AgruparAsync(q, db, por, ct));
    }

    /// <summary>Agrupa documentos por área, proceso o serie (la suya o la de su expediente).</summary>
    internal static async Task<VistaAgrupada> AgruparAsync(IQueryable<Documento> q, SgdiDbContext db, string por, CancellationToken ct) => por switch
    {
        "proceso" => await PorNodoAsync(db, DimensionProductor.Procesos, "proceso",
            (await q.GroupBy(d => d.ProcesoProductorId).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct)).Select(x => (x.Key, x.N)), ct),
        "serie" => await PorSerieAsync(db,
            (await q.GroupBy(d => d.Serie ?? d.Expediente!.Serie).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct)).Select(x => (x.Key, x.N)), ct),
        _ => await PorNodoAsync(db, DimensionProductor.Organica, "area",
            (await q.GroupBy(d => d.AreaProductoraId).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct)).Select(x => (x.Key, x.N)), ct),
    };

    /// <summary>Árbol de la estructura con los conteos propios y acumulados (solo las ramas con algo).</summary>
    private static async Task<VistaAgrupada> PorNodoAsync(SgdiDbContext db, DimensionProductor dimension, string por, IEnumerable<(Guid? Clave, int N)> conteos, CancellationToken ct)
    {
        var nodos = await db.NodosProductores.AsNoTracking().Where(n => n.Dimension == dimension)
            .Select(n => new { n.Id, n.Codigo, n.Nombre, n.PadreId, n.Activo }).ToListAsync(ct);
        var lista = conteos.ToList();
        var propios = lista.Where(x => x.Clave is not null).ToDictionary(x => x.Clave!.Value, x => x.N);
        var sin = lista.Where(x => x.Clave is null).Sum(x => x.N);
        var porId = nodos.ToDictionary(n => n.Id);
        var total = new Dictionary<Guid, int>();
        foreach (var (id, n) in propios)
            for (Guid? x = id; x is { } v && porId.ContainsKey(v); x = porId[v].PadreId) total[v] = total.GetValueOrDefault(v) + n;
        var r = nodos.Where(n => total.ContainsKey(n.Id)).OrderBy(n => n.Codigo, StringComparer.Ordinal)
            .Select(n => new NodoGrupo(n.Id.ToString(), n.Codigo, n.Nombre, n.PadreId is { } p && total.ContainsKey(p) ? p.ToString() : null,
                propios.GetValueOrDefault(n.Id), total[n.Id], n.Activo)).ToList();
        return new VistaAgrupada(por, r, sin, lista.Sum(x => x.N));
    }

    /// <summary>Cuadro de clasificación (sección › serie › subserie) con los conteos por serie.</summary>
    private static async Task<VistaAgrupada> PorSerieAsync(SgdiDbContext db, IEnumerable<(string? Clave, int N)> conteos, CancellationToken ct)
    {
        var nodos = await db.Clasificacion.AsNoTracking().Select(n => new { n.Id, n.Codigo, n.Nombre, n.PadreId, n.Activo }).ToListAsync(ct);
        var lista = conteos.ToList();
        var porCodigo = nodos.ToDictionary(n => n.Codigo);
        var porId = nodos.ToDictionary(n => n.Id);
        var propios = new Dictionary<Guid, int>();
        var sin = 0;
        foreach (var (codigo, n) in lista)
        {
            if (codigo is not null && porCodigo.TryGetValue(codigo, out var nodo)) propios[nodo.Id] = propios.GetValueOrDefault(nodo.Id) + n;
            else sin += n;
        }
        var total = new Dictionary<Guid, int>();
        foreach (var (id, n) in propios)
            for (Guid? x = id; x is { } v && porId.ContainsKey(v); x = porId[v].PadreId) total[v] = total.GetValueOrDefault(v) + n;
        var r = nodos.Where(n => total.ContainsKey(n.Id)).OrderBy(n => n.Codigo, StringComparer.Ordinal)
            .Select(n => new NodoGrupo(n.Codigo, n.Codigo, n.Nombre, n.PadreId is { } p && total.ContainsKey(p) ? porId[p].Codigo : null,
                propios.GetValueOrDefault(n.Id), total[n.Id], n.Activo)).ToList();
        return new VistaAgrupada("serie", r, sin, lista.Sum(x => x.N));
    }
}
