using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

/// <summary>Un elemento de la ISAD(G) con lo que escribió el archivista y lo que calcula el sistema.</summary>
public sealed record ElementoIsad(string Clave, string Area, string Numero, string Etiqueta, string? Valor, string? Automatico);

public sealed record VistaDescripcion(NivelDescripcion Nivel, Guid EntidadId, string Codigo, string Titulo, EstadoDescripcion Estado, bool Publicada, Guid? AutoridadId,
    bool Existe, bool Publicable, string? MotivoNoPublicable, IReadOnlyList<ElementoIsad> Elementos, DateTimeOffset? ModificadoEn);

public sealed record SolicitudDescripcion(EstadoDescripcion Estado, bool Publicada, Guid? AutoridadId, Dictionary<string, string?> Valores);

public sealed record SolicitudAutoridad(
    [Required, MaxLength(60)] string Codigo, TipoEntidadAutoridad Tipo, [Required, MaxLength(300)] string FormaAutorizada,
    string? FormasParalelas, string? FormasNormalizadas, string? OtrasFormas, string? Identificadores, [MaxLength(200)] string? FechasExistencia, string? Historia,
    string? Lugares, string? EstatusJuridico, string? Funciones, string? Mandatos, string? EstructuraInterna, string? ContextoGeneral, string? Relaciones,
    string? Reglas, EstadoDescripcion Estado, [MaxLength(60)] string? NivelDetalle, string? Fuentes, string? NotasMantenimiento, Guid? NodoProductorId, bool Publicada);

/// <summary>
/// Descripción archivística normalizada: ISAD(G) para el fondo, las secciones, series y subseries del cuadro y los
/// expedientes; ISAAR(CPF) para los productores. Exporta en EAD 2002 y EAC-CPF y alimenta el portal público de consulta
/// del archivo histórico.
/// </summary>
public static class DescripcionApi
{
    /// <summary>Elementos editables de la ISAD(G), en orden, con su área y número.</summary>
    private static readonly (string Clave, string Area, string Numero, string Etiqueta)[] Isad =
    [
        ("Titulo", "Identificación", "3.1.2", "Título"),
        ("Fechas", "Identificación", "3.1.3", "Fechas"),
        ("VolumenSoporte", "Identificación", "3.1.5", "Volumen y soporte"),
        ("Productor", "Contexto", "3.2.1", "Nombre del productor"),
        ("HistoriaInstitucional", "Contexto", "3.2.2", "Historia institucional o biográfica"),
        ("HistoriaArchivistica", "Contexto", "3.2.3", "Historia archivística"),
        ("FormaIngreso", "Contexto", "3.2.4", "Forma de ingreso"),
        ("AlcanceContenido", "Contenido y estructura", "3.3.1", "Alcance y contenido"),
        ("Valoracion", "Contenido y estructura", "3.3.2", "Valoración, selección y eliminación"),
        ("NuevosIngresos", "Contenido y estructura", "3.3.3", "Nuevos ingresos"),
        ("Organizacion", "Contenido y estructura", "3.3.4", "Organización"),
        ("CondicionesAcceso", "Acceso y uso", "3.4.1", "Condiciones de acceso"),
        ("CondicionesReproduccion", "Acceso y uso", "3.4.2", "Condiciones de reproducción"),
        ("Lengua", "Acceso y uso", "3.4.3", "Lengua y escritura"),
        ("CaracteristicasFisicas", "Acceso y uso", "3.4.4", "Características físicas y requisitos técnicos"),
        ("InstrumentosDescripcion", "Acceso y uso", "3.4.5", "Instrumentos de descripción"),
        ("ExistenciaOriginales", "Documentación asociada", "3.5.1", "Existencia y localización de los originales"),
        ("ExistenciaCopias", "Documentación asociada", "3.5.2", "Existencia y localización de copias"),
        ("UnidadesRelacionadas", "Documentación asociada", "3.5.3", "Unidades de descripción relacionadas"),
        ("NotaPublicaciones", "Documentación asociada", "3.5.4", "Nota de publicaciones"),
        ("Notas", "Notas", "3.6.1", "Notas"),
        ("NotaArchivero", "Control", "3.7.1", "Nota del archivero"),
        ("ReglasNormas", "Control", "3.7.2", "Reglas o normas"),
        ("FechasDescripcion", "Control", "3.7.3", "Fechas de la descripción"),
    ];
    private static readonly HashSet<string> Calculados = ["Productor", "HistoriaInstitucional"];

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/descripcion").WithTags("Descripción archivística").RequierePermiso(Permisos.DescripcionGestionar);
        g.MapGet("/arbol", Arbol);
        g.MapGet("/expedientes", Expedientes);
        g.MapGet("/{nivel}/{id:guid}", Obtener);
        g.MapPut("/{nivel}/{id:guid}", Guardar);
        g.MapGet("/ead", Ead);
        g.MapGet("/autoridades", Autoridades);
        g.MapGet("/autoridades/{id:guid}", Autoridad);
        g.MapPost("/autoridades", CrearAutoridad);
        g.MapPut("/autoridades/{id:guid}", EditarAutoridad);
        g.MapDelete("/autoridades/{id:guid}", QuitarAutoridad);
        g.MapGet("/autoridades/{id:guid}/eac", ExportarEac);

        var p = app.MapGroup("/api/publico/archivo").WithTags("Portal de consulta").AllowAnonymous().RequireRateLimiting("publico");
        p.MapGet("/", PortalInicio);
        p.MapGet("/buscar", PortalBuscar);
        p.MapGet("/series/{codigo}", PortalSerie);
        p.MapGet("/expedientes/{codigo}", PortalExpediente);
        p.MapGet("/autoridades/{codigo}", PortalAutoridad);
    }

    // ───────────── Cálculo de la descripción ─────────────

    private static NivelDescripcion? NivelDe(string s) => s.ToLowerInvariant() switch
    {
        "fondo" => NivelDescripcion.Fondo, "seccion" => NivelDescripcion.Seccion, "serie" => NivelDescripcion.Serie,
        "subserie" => NivelDescripcion.Subserie, "expediente" => NivelDescripcion.Expediente, _ => null,
    };

    private static string Rango(IEnumerable<DateOnly> fechas)
    {
        var l = fechas.ToList();
        if (l.Count == 0) return "Sin fecha";
        var (a, b) = (l.Min(), l.Max());
        return a.Year == b.Year ? a.Year.ToString(CultureInfo.InvariantCulture) : $"{a.Year}-{b.Year}";
    }

    private static string? Normal(IEnumerable<DateOnly> fechas)
    {
        var l = fechas.ToList();
        return l.Count == 0 ? null : $"{l.Min():yyyy-MM-dd}/{l.Max():yyyy-MM-dd}";
    }

    private static string Acceso(string nivel, DatosPersonales datos = DatosPersonales.Ninguno) => nivel switch
    {
        NivelesAcceso.Publico => "Acceso libre.",
        NivelesAcceso.Interno => "Uso interno: la consulta pública se tramita como solicitud de acceso a la información.",
        NivelesAcceso.Confidencial => "Confidencial: acceso restringido conforme a la ley; se puede ofrecer una versión pública.",
        _ => "Restringido: solo personas autorizadas.",
    } + datos switch
    {
        DatosPersonales.Sensibles => " Contiene datos personales sensibles.",
        DatosPersonales.Personales => " Contiene datos personales.",
        _ => "",
    };

    private static string Disposicion(DisposicionFinal d) => d switch
    {
        DisposicionFinal.Conservacion => "conservación permanente",
        DisposicionFinal.Eliminacion => "eliminación",
        _ => "selección (muestreo)",
    };

    /// <summary>Datos que el sistema conoce de la unidad descrita (sin lo que escribió el archivista).</summary>
    private sealed record Base(string Codigo, string Titulo, Dictionary<string, string?> Auto, IReadOnlyList<DateOnly> Fechas, string? NivelAcceso, FaseArchivo? Fase,
        string? Serie, Guid? NodoProductorId, string NivelEad);

    private static async Task<Base?> BaseAsync(NivelDescripcion nivel, Guid id, SgdiDbContext db, IServicioParametros parametros, CancellationToken ct)
    {
        var pais = await parametros.TextoAsync(ClavesParametro.CodigoPais, ct) ?? "CR";
        var inst = await parametros.TextoAsync(ClavesParametro.CodigoInstitucion, ct) ?? "EMP";
        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa";
        var auto = new Dictionary<string, string?> { ["ReglasNormas"] = "ISAD(G), 2.ª ed. (Consejo Internacional de Archivos, 2000).", ["Lengua"] = "Español." };
        switch (nivel)
        {
            case NivelDescripcion.Fondo:
            {
                var fechas = await db.Documentos.AsNoTracking().Where(d => d.FechaDocumento != null).Select(d => d.FechaDocumento!.Value).ToListAsync(ct);
                var exps = await db.Expedientes.CountAsync(e => e.Fase != FaseArchivo.Eliminado, ct);
                var docs = await db.Documentos.CountAsync(d => d.Fase != FaseArchivo.Eliminado, ct);
                var series = await db.Clasificacion.CountAsync(n => n.Tipo != TipoNodoClasificacion.Seccion && n.Activo, ct);
                var rango = fechas.Count == 0 ? [] : new List<DateOnly> { fechas.Min(), fechas.Max() };
                auto["Titulo"] = $"Fondo {empresa}";
                auto["Fechas"] = Rango(rango);
                auto["VolumenSoporte"] = $"{exps} expediente(s) y {docs} documento(s) electrónicos e híbridos en {series} serie(s).";
                auto["Productor"] = empresa;
                auto["Organizacion"] = "Organizado según el cuadro de clasificación (secciones, series y subseries) y, dentro de cada serie, por expedientes en orden de apertura.";
                auto["CondicionesReproduccion"] = "Sujetas a la normativa de propiedad intelectual y de protección de datos.";
                return new Base($"{pais}-{inst}", $"Fondo {empresa}", auto, rango, null, null, null, null, "fonds");
            }
            case NivelDescripcion.Expediente:
            {
                var e = await db.Expedientes.AsNoTracking().Include(x => x.AreaProductora).Include(x => x.Unidad).FirstOrDefaultAsync(x => x.Id == id, ct);
                if (e is null) return null;
                var docs = await db.Documentos.AsNoTracking().Where(d => d.ExpedienteId == id)
                    .Select(d => new { d.FechaDocumento, d.Folio, d.CreadoEn, d.TipoDocumental }).ToListAsync(ct);
                var fechas = docs.Select(d => d.FechaDocumento ?? DateOnly.FromDateTime(d.CreadoEn.UtcDateTime)).ToList();
                var nodo = e.Serie is null ? null : await db.Clasificacion.AsNoTracking().FirstOrDefaultAsync(n => n.Codigo == e.Serie, ct);
                auto["Titulo"] = e.Titulo;
                auto["Fechas"] = Rango(fechas);
                auto["VolumenSoporte"] = $"{docs.Count} documento(s), {docs.Max(d => d.Folio) ?? docs.Count} folio(s). Soporte {(e.TieneFisico ? "híbrido (electrónico y papel)" : "electrónico")}.";
                auto["Productor"] = e.AreaProductora?.Nombre ?? e.Unidad?.Nombre ?? empresa;
                auto["AlcanceContenido"] = e.Descripcion;
                auto["Valoracion"] = nodo is null ? null : $"Serie {nodo.Codigo}: {Disposicion(nodo.Disposicion)}." + (e.DeclaratoriaValor ? $" Declarado de valor científico-cultural{(e.DeclaratoriaNumero is null ? "" : $" ({e.DeclaratoriaNumero})")}." : "");
                auto["Organizacion"] = "Documentos en orden de folio (orden de incorporación al expediente).";
                auto["CondicionesAcceso"] = Acceso(e.NivelAcceso, nodo?.DatosPersonales ?? DatosPersonales.Ninguno) + (e.BloqueoLegal ? " Con bloqueo legal." : "");
                auto["ExistenciaOriginales"] = e.TieneFisico ? "Los originales en papel se conservan en el archivo físico." : "Original electrónico en el sistema de gestión documental.";
                auto["CaracteristicasFisicas"] = "Documentos electrónicos cifrados; se consultan con un lector de PDF u ofimática común.";
                auto["FormaIngreso"] = e.Fase switch
                {
                    FaseArchivo.Historico => "Transferencia al archivo histórico por acta de conservación.",
                    FaseArchivo.Central => "Transferencia al archivo central.",
                    _ => "Producido en el archivo de gestión.",
                };
                return new Base($"{pais}-{inst}-{e.Serie ?? "SN"}-{e.Codigo}", e.Titulo, auto, fechas, e.NivelAcceso, e.Fase, e.Serie, e.AreaProductoraId, "file");
            }
            default:
            {
                var n = await db.Clasificacion.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
                if (n is null) return null;
                var codigos = await ExploracionArchivo.SeriesConSubseriesAsync(db, n.Codigo, ct);
                var exps = await db.Expedientes.AsNoTracking().Where(e => e.Serie != null && codigos.Contains(e.Serie) && e.Fase != FaseArchivo.Eliminado)
                    .Select(e => new { e.Id, e.AreaProductoraId }).ToListAsync(ct);
                var ids = exps.Select(x => x.Id).ToList();
                var fechas = await db.Documentos.AsNoTracking()
                    .Where(d => (d.ExpedienteId != null && ids.Contains(d.ExpedienteId.Value)) || (d.Serie != null && codigos.Contains(d.Serie)))
                    .Select(d => d.FechaDocumento ?? DateOnly.FromDateTime(d.CreadoEn.UtcDateTime)).ToListAsync(ct);
                var area = exps.GroupBy(x => x.AreaProductoraId).OrderByDescending(x => x.Count()).Select(x => x.Key).FirstOrDefault()
                    ?? await db.SeriesProductores.AsNoTracking().Where(s => s.SerieId == n.Id).Select(s => (Guid?)s.NodoId).FirstOrDefaultAsync(ct);
                var nombreArea = area is { } a ? await db.NodosProductores.AsNoTracking().Where(x => x.Id == a).Select(x => x.Nombre).FirstOrDefaultAsync(ct) : null;
                auto["Titulo"] = n.Nombre;
                auto["Fechas"] = Rango(fechas);
                auto["VolumenSoporte"] = $"{exps.Count} expediente(s) y {fechas.Count} documento(s).";
                auto["Productor"] = nombreArea ?? empresa;
                auto["AlcanceContenido"] = n.Descripcion;
                if (n.Tipo != TipoNodoClasificacion.Seccion)
                {
                    auto["Valoracion"] = $"Plazos: {n.PlazoGestionAnios} año(s) en gestión y {n.PlazoCentralAnios} en el archivo central; disposición final: {Disposicion(n.Disposicion)}."
                        + (n.Justificacion is null ? "" : $" {n.Justificacion}") + (n.DeclaratoriaValor ? " Serie declarada de valor científico-cultural." : "");
                    auto["CondicionesAcceso"] = Acceso(n.NivelAccesoSugerido, n.DatosPersonales);
                    auto["NuevosIngresos"] = n.Activo ? "Serie abierta: se esperan nuevos expedientes." : "Serie cerrada.";
                }
                auto["Organizacion"] = n.Tipo == TipoNodoClasificacion.Seccion ? "Series y subseries de la sección." : "Expedientes en orden de apertura.";
                var nivelEad = n.Tipo switch { TipoNodoClasificacion.Seccion => "subfonds", TipoNodoClasificacion.Serie => "series", _ => "subseries" };
                return new Base($"{pais}-{inst}-{n.Codigo}", n.Nombre, auto, fechas, n.NivelAccesoSugerido, null, n.Codigo, area, nivelEad);
            }
        }
    }

    private static string? ValorGuardado(DescripcionArchivistica? d, string clave)
        => d is null ? null : typeof(DescripcionArchivistica).GetProperty(clave, BindingFlags.Public | BindingFlags.Instance)?.GetValue(d) as string;

    private static async Task<(string? Productor, string? Historia, RegistroAutoridad? Autoridad)> ProductorAsync(DescripcionArchivistica? d, Base b, SgdiDbContext db, CancellationToken ct)
    {
        var aut = d?.AutoridadId is { } aid ? await db.Autoridades.AsNoTracking().FirstOrDefaultAsync(a => a.Id == aid, ct)
            : b.NodoProductorId is { } n ? await db.Autoridades.AsNoTracking().FirstOrDefaultAsync(a => a.NodoProductorId == n, ct) : null;
        return (aut?.FormaAutorizada, aut?.Historia, aut);
    }

    private static async Task<VistaDescripcion> VistaAsync(NivelDescripcion nivel, Guid id, Base b, SgdiDbContext db, CancellationToken ct)
    {
        var d = await db.Descripciones.AsNoTracking().FirstOrDefaultAsync(x => x.Nivel == nivel && x.EntidadId == id, ct);
        var (productor, historia, _) = await ProductorAsync(d, b, db, ct);
        b.Auto["Productor"] = productor ?? b.Auto.GetValueOrDefault("Productor");
        b.Auto["HistoriaInstitucional"] = historia;
        var elementos = Isad.Select(e => new ElementoIsad(e.Clave, e.Area, e.Numero, e.Etiqueta,
            Calculados.Contains(e.Clave) ? null : ValorGuardado(d, e.Clave), b.Auto.GetValueOrDefault(e.Clave))).ToList();
        var (publicable, motivo) = Publicable(nivel, b);
        return new VistaDescripcion(nivel, id, b.Codigo, ValorGuardado(d, "Titulo") ?? b.Titulo, d?.Estado ?? EstadoDescripcion.Borrador, d?.Publicada ?? false,
            d?.AutoridadId, d is not null, publicable, motivo, elementos, d?.ModificadoEn ?? d?.CreadoEn);
    }

    /// <summary>Solo se publica un expediente del archivo histórico y de acceso público; el fondo y el cuadro, siempre.</summary>
    private static (bool, string?) Publicable(NivelDescripcion nivel, Base b) => nivel != NivelDescripcion.Expediente ? (true, null)
        : b.Fase != FaseArchivo.Historico ? (false, "Solo se publican expedientes del archivo histórico.")
        : b.NivelAcceso != NivelesAcceso.Publico ? (false, "Solo se publican expedientes de acceso público.")
        : (true, null);

    // ───────────── Edición ─────────────

    private static async Task<IResult> Arbol(SgdiDbContext db, IServicioParametros parametros, CancellationToken ct)
    {
        var desc = await db.Descripciones.AsNoTracking().Where(d => d.Nivel != NivelDescripcion.Expediente)
            .Select(d => new { d.EntidadId, d.Estado, d.Publicada }).ToListAsync(ct);
        var porId = desc.ToDictionary(d => d.EntidadId);
        var exp = await db.Expedientes.AsNoTracking().Where(e => e.Serie != null && e.Fase != FaseArchivo.Eliminado).GroupBy(e => e.Serie!)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var expDesc = await db.Descripciones.AsNoTracking().Where(d => d.Nivel == NivelDescripcion.Expediente)
            .Join(db.Expedientes, d => d.EntidadId, e => e.Id, (d, e) => e.Serie).Where(s => s != null).GroupBy(s => s!).Select(g => new { g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var nodos = await db.Clasificacion.AsNoTracking().OrderBy(n => n.Codigo).Select(n => new { n.Id, n.Codigo, n.Nombre, n.Tipo, n.PadreId, n.Activo }).ToListAsync(ct);
        var fondo = porId.GetValueOrDefault(Guid.Empty);
        return Results.Ok(new
        {
            fondo = new { titulo = $"Fondo {await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa"}", estado = fondo?.Estado, publicada = fondo?.Publicada ?? false },
            nodos = nodos.Select(n => new
            {
                n.Id, n.Codigo, n.Nombre, n.Tipo, n.PadreId, n.Activo, estado = porId.GetValueOrDefault(n.Id)?.Estado, publicada = porId.GetValueOrDefault(n.Id)?.Publicada ?? false,
                expedientes = exp.GetValueOrDefault(n.Codigo), descritos = expDesc.GetValueOrDefault(n.Codigo),
            }),
        });
    }

    /// <summary>Expedientes de una serie (o todos) con el estado de su descripción.</summary>
    private static async Task<IResult> Expedientes(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct, string? serie = null, string? q = null,
        FaseArchivo? fase = null)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var l = ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), sol).Where(e => e.Fase != FaseArchivo.Eliminado);
        if (!string.IsNullOrWhiteSpace(serie)) { var c = await ExploracionArchivo.SeriesConSubseriesAsync(db, serie, ct); l = l.Where(e => e.Serie != null && c.Contains(e.Serie)); }
        if (fase is { } f) l = l.Where(e => e.Fase == f);
        if (!string.IsNullOrWhiteSpace(q)) l = l.Where(e => e.Titulo.Contains(q) || e.Codigo.Contains(q));
        var lista = await l.OrderBy(e => e.Codigo).Take(300).Select(e => new
        {
            e.Id, e.Codigo, e.Titulo, e.Serie, e.Fase, e.NivelAcceso,
            descripcion = db.Descripciones.Where(d => d.Nivel == NivelDescripcion.Expediente && d.EntidadId == e.Id).Select(d => new { d.Estado, d.Publicada }).FirstOrDefault(),
        }).ToListAsync(ct);
        return Results.Ok(lista);
    }

    private static async Task<IResult> Obtener(string nivel, Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IServicioParametros parametros, CancellationToken ct)
    {
        if (NivelDe(nivel) is not { } n) return Respuestas.NoEncontrado("El nivel de descripción");
        if (await SinAccesoAsync(n, id, http, db, acceso, ct) is { } error) return error;
        var b = await BaseAsync(n, n == NivelDescripcion.Fondo ? Guid.Empty : id, db, parametros, ct);
        if (b is null) return Respuestas.NoEncontrado("La unidad de descripción");
        n = await NivelRealAsync(n, id, db, ct);
        return Results.Ok(await VistaAsync(n, n == NivelDescripcion.Fondo ? Guid.Empty : id, b, db, ct));
    }

    /// <summary>Sección, serie o subserie según el cuadro (la ruta puede decir «serie» para cualquier nodo).</summary>
    private static async Task<NivelDescripcion> NivelRealAsync(NivelDescripcion n, Guid id, SgdiDbContext db, CancellationToken ct)
    {
        if (n is NivelDescripcion.Fondo or NivelDescripcion.Expediente) return n;
        var tipo = await db.Clasificacion.AsNoTracking().Where(x => x.Id == id).Select(x => (TipoNodoClasificacion?)x.Tipo).FirstOrDefaultAsync(ct);
        return tipo switch { TipoNodoClasificacion.Seccion => NivelDescripcion.Seccion, TipoNodoClasificacion.Subserie => NivelDescripcion.Subserie, _ => NivelDescripcion.Serie };
    }

    private static async Task<IResult?> SinAccesoAsync(NivelDescripcion n, Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        if (n != NivelDescripcion.Expediente) return null;
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        return await ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), sol).AnyAsync(e => e.Id == id, ct) ? null : Respuestas.NoEncontrado("El expediente");
    }

    private static async Task<IResult> Guardar(string nivel, Guid id, SolicitudDescripcion s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IServicioParametros parametros, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (NivelDe(nivel) is not { } n) return Respuestas.NoEncontrado("El nivel de descripción");
        if (await SinAccesoAsync(n, id, http, db, acceso, ct) is { } error) return error;
        var entidad = n == NivelDescripcion.Fondo ? Guid.Empty : id;
        var b = await BaseAsync(n, entidad, db, parametros, ct);
        if (b is null) return Respuestas.NoEncontrado("La unidad de descripción");
        n = await NivelRealAsync(n, id, db, ct);
        var (publicable, motivo) = Publicable(n, b);
        if (s.Publicada && !publicable) return Respuestas.Validacion("publicada", motivo!);
        if (s.AutoridadId is { } aid && !await db.Autoridades.AnyAsync(a => a.Id == aid, ct)) return Respuestas.Validacion("autoridadId", "El registro de autoridad no existe.");
        var editables = Isad.Select(e => e.Clave).Where(c => !Calculados.Contains(c)).ToHashSet();
        if (s.Valores.Keys.FirstOrDefault(k => !editables.Contains(k)) is { } malo) return Respuestas.Validacion(malo, "Elemento no editable.");
        if (s.Valores.FirstOrDefault(v => (v.Value?.Length ?? 0) > 8000) is { Key: { } largo }) return Respuestas.Validacion(largo, "El texto es demasiado largo (máximo 8000).");
        var d = await db.Descripciones.FirstOrDefaultAsync(x => x.Nivel == n && x.EntidadId == entidad, ct);
        if (d is null) db.Descripciones.Add(d = new DescripcionArchivistica { Nivel = n, EntidadId = entidad });
        foreach (var (clave, valor) in s.Valores)
            typeof(DescripcionArchivistica).GetProperty(clave)!.SetValue(d, string.IsNullOrWhiteSpace(valor) ? null : valor.Trim());
        d.Estado = s.Estado; d.Publicada = s.Publicada; d.AutoridadId = s.AutoridadId;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "descripcion.edicion",
            Descripcion: $"Descripción ISAD(G) de {b.Codigo} ({n}) {(d.Publicada ? "publicada" : "sin publicar")}, estado {d.Estado}.", EntidadTipo: "Descripcion", EntidadId: d.Id.ToString()), ct);
        return Results.Ok(await VistaAsync(n, entidad, b, db, ct));
    }

    // ───────────── EAD ─────────────

    private static readonly XNamespace E = "urn:isbn:1-931666-22-9";
    private static readonly XNamespace Xlink = "http://www.w3.org/1999/xlink";
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    /// <summary>Elementos EAD de la ISAD(G) (después de &lt;did&gt;), en el orden del esquema.</summary>
    private static readonly (string Clave, string Ead)[] MapaEad =
    [
        ("HistoriaInstitucional", "bioghist"), ("HistoriaArchivistica", "custodhist"), ("FormaIngreso", "acqinfo"), ("AlcanceContenido", "scopecontent"),
        ("Valoracion", "appraisal"), ("NuevosIngresos", "accruals"), ("Organizacion", "arrangement"), ("CondicionesAcceso", "accessrestrict"),
        ("CondicionesReproduccion", "userestrict"), ("CaracteristicasFisicas", "phystech"), ("InstrumentosDescripcion", "otherfindaid"),
        ("ExistenciaOriginales", "originalsloc"), ("ExistenciaCopias", "altformavail"), ("UnidadesRelacionadas", "relatedmaterial"),
        ("NotaPublicaciones", "bibliography"), ("Notas", "odd"),
    ];

    private static IEnumerable<XElement> Parrafos(string? texto)
        => (texto ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(p => new XElement(E + "p", p));

    private static async Task<List<object>> ComponenteAsync(NivelDescripcion nivel, Guid id, SgdiDbContext db, IServicioParametros parametros, bool soloPublicado, string pais, string inst, CancellationToken ct)
    {
        var b = (await BaseAsync(nivel, id, db, parametros, ct))!;
        var v = await VistaAsync(nivel, id, b, db, ct);
        string? Val(string c) { var e = v.Elementos.First(x => x.Clave == c); return e.Valor ?? e.Automatico; }
        var did = new XElement(E + "did",
            new XElement(E + "unitid", new XAttribute("countrycode", pais), new XAttribute("repositorycode", $"{pais}-{inst}"), b.Codigo),
            new XElement(E + "unittitle", v.Titulo),
            new XElement(E + "unitdate", Normal(b.Fechas) is { } nd ? new XAttribute("normal", nd) : null, Val("Fechas")),
            Val("VolumenSoporte") is { } vol ? new XElement(E + "physdesc", new XElement(E + "extent", vol)) : null,
            Val("Productor") is { } prod ? new XElement(E + "origination", new XAttribute("label", "Productor"), new XElement(E + "corpname", prod)) : null,
            Val("Lengua") is { } len ? new XElement(E + "langmaterial", new XElement(E + "language", new XAttribute("langcode", "spa"), len)) : null);
        var partes = new List<object> { did };
        foreach (var (clave, ead) in MapaEad)
            if (Val(clave) is { Length: > 0 } t) partes.Add(new XElement(E + ead, Parrafos(t)));
        var control = string.Join(" ", new[] { Val("NotaArchivero"), Val("ReglasNormas"), Val("FechasDescripcion") }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (control.Length > 0) partes.Add(new XElement(E + "processinfo", Parrafos(control)));
        return [new XAttribute("level", b.NivelEad), new XAttribute("id", b.Codigo), .. partes];
    }

    /// <summary>
    /// Guía del fondo en EAD 2002: el fondo y su cuadro (secciones, series y subseries) y, si se pide, los expedientes del
    /// archivo histórico (o todos). Con <c>publico=true</c> solo lo publicado (lo mismo que ve el portal).
    /// </summary>
    private static async Task<IResult> Ead(SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora, CancellationToken ct, string expedientes = "historico", bool publico = false)
    {
        if (expedientes is not ("historico" or "todos" or "ninguno")) return Respuestas.Validacion("expedientes", "Use historico, todos o ninguno.");
        var xml = await EadAsync(db, parametros, expedientes, publico, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "descripcion.ead",
            Descripcion: $"Exportación EAD del fondo (expedientes: {expedientes}{(publico ? ", solo publicado" : "")})."), ct);
        return Results.File(xml, "application/xml; charset=utf-8", "guia-del-fondo-ead.xml");
    }

    internal static async Task<byte[]> EadAsync(SgdiDbContext db, IServicioParametros parametros, string expedientes, bool soloPublicado, CancellationToken ct)
    {
        var pais = await parametros.TextoAsync(ClavesParametro.CodigoPais, ct) ?? "CR";
        var inst = await parametros.TextoAsync(ClavesParametro.CodigoInstitucion, ct) ?? "EMP";
        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa";
        var publicadas = (await db.Descripciones.AsNoTracking().Where(d => d.Publicada).Select(d => new { d.Nivel, d.EntidadId }).ToListAsync(ct))
            .Select(x => (x.Nivel, x.EntidadId)).ToHashSet();
        var nodos = await db.Clasificacion.AsNoTracking().OrderBy(n => n.Codigo).ToListAsync(ct);
        var hijos = nodos.ToLookup(n => n.PadreId);
        var exps = expedientes == "ninguno" ? [] : await db.Expedientes.AsNoTracking()
            .Where(e => e.Serie != null && e.Fase != FaseArchivo.Eliminado && (expedientes == "todos" || e.Fase == FaseArchivo.Historico)).OrderBy(e => e.Codigo)
            .Select(e => new { e.Id, e.Serie, e.NivelAcceso, e.Fase }).ToListAsync(ct);
        var expsPorSerie = exps.ToLookup(e => e.Serie!);
        bool Visible(NivelDescripcion n, Guid id) => !soloPublicado || publicadas.Contains((n, id));

        async Task<XElement?> NodoAsync(NodoClasificacion n)
        {
            var nivel = n.Tipo switch { TipoNodoClasificacion.Seccion => NivelDescripcion.Seccion, TipoNodoClasificacion.Subserie => NivelDescripcion.Subserie, _ => NivelDescripcion.Serie };
            if (!Visible(nivel, n.Id)) return null;
            var c = new XElement(E + "c", await ComponenteAsync(nivel, n.Id, db, parametros, soloPublicado, pais, inst, ct));
            foreach (var h in hijos[n.Id]) if (await NodoAsync(h) is { } x) c.Add(x);
            foreach (var e in expsPorSerie[n.Codigo])
            {
                if (soloPublicado && (!publicadas.Contains((NivelDescripcion.Expediente, e.Id)) || e.NivelAcceso != NivelesAcceso.Publico || e.Fase != FaseArchivo.Historico)) continue;
                c.Add(new XElement(E + "c", await ComponenteAsync(NivelDescripcion.Expediente, e.Id, db, parametros, soloPublicado, pais, inst, ct)));
            }
            return c;
        }
        var dsc = new XElement(E + "dsc");
        foreach (var raiz in hijos[null]) if (await NodoAsync(raiz) is { } x) dsc.Add(x);
        var ahora = DateTimeOffset.UtcNow;
        var doc = new XDocument(new XElement(E + "ead",
            new XAttribute(XNamespace.Xmlns + "xlink", Xlink), new XAttribute(XNamespace.Xmlns + "xsi", Xsi),
            new XAttribute(Xsi + "schemaLocation", "urn:isbn:1-931666-22-9 http://www.loc.gov/ead/ead.xsd"), new XAttribute("audience", soloPublicado ? "external" : "internal"),
            new XElement(E + "eadheader", new XAttribute("langencoding", "iso639-2b"), new XAttribute("countryencoding", "iso3166-1"), new XAttribute("dateencoding", "iso8601"),
                new XAttribute("repositoryencoding", "iso15511"), new XAttribute("scriptencoding", "iso15924"),
                new XElement(E + "eadid", new XAttribute("countrycode", pais), new XAttribute("mainagencycode", $"{pais}-{inst}"), $"{pais}-{inst}-guia"),
                new XElement(E + "filedesc",
                    new XElement(E + "titlestmt", new XElement(E + "titleproper", $"Guía del fondo {empresa}")),
                    new XElement(E + "publicationstmt", new XElement(E + "publisher", empresa),
                        new XElement(E + "date", new XAttribute("normal", ahora.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ahora.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)))),
                new XElement(E + "profiledesc",
                    new XElement(E + "creation", "Generada por SGDI ", new XElement(E + "date", new XAttribute("normal", ahora.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ahora.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture))),
                    new XElement(E + "langusage", new XElement(E + "language", new XAttribute("langcode", "spa"), new XAttribute("scriptcode", "Latn"), "Español")),
                    new XElement(E + "descrules", "ISAD(G), 2.ª ed.; ISAAR(CPF), 2.ª ed."))),
            new XElement(E + "archdesc", await ComponenteAsync(NivelDescripcion.Fondo, Guid.Empty, db, parametros, soloPublicado, pais, inst, ct),
                new XElement(E + "controlaccess", new XElement(E + "corpname", new XAttribute("role", "productor"), empresa)), dsc)));
        // El esquema de EAD exige un orden: controlaccess va antes de dsc y después de las notas; se reordena.
        var archdesc = doc.Root!.Element(E + "archdesc")!;
        var ordenados = archdesc.Elements().OrderBy(x => x.Name.LocalName switch { "did" => 0, "controlaccess" => 2, "dsc" => 3, _ => 1 }).ToList();
        archdesc.ReplaceNodes(ordenados);
        archdesc.SetAttributeValue("level", "fonds");
        return System.Text.Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + doc.ToString().Replace("\r\n", "\n"));
    }

    // ───────────── ISAAR(CPF) y EAC-CPF ─────────────

    private static async Task<IResult> Autoridades(SgdiDbContext db, CancellationToken ct)
        => Results.Ok(await db.Autoridades.AsNoTracking().OrderBy(a => a.FormaAutorizada).Select(a => new
        {
            a.Id, a.Codigo, a.Tipo, a.FormaAutorizada, a.FechasExistencia, a.Estado, a.Publicada, a.NodoProductorId,
            nodo = a.NodoProductorId == null ? null : db.NodosProductores.Where(n => n.Id == a.NodoProductorId).Select(n => n.Codigo + " · " + n.Nombre).FirstOrDefault(),
        }).ToListAsync(ct));

    private static async Task<IResult> Autoridad(Guid id, SgdiDbContext db, CancellationToken ct)
        => await db.Autoridades.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct) is { } a ? Results.Ok(a) : Respuestas.NoEncontrado("El registro de autoridad");

    private static async Task<IResult?> ValidarAutoridadAsync(SolicitudAutoridad s, Guid? id, SgdiDbContext db, CancellationToken ct)
    {
        var errores = new List<ValidationResult>();
        if (!Validator.TryValidateObject(s, new ValidationContext(s), errores, true))
            return Respuestas.Validacion(char.ToLowerInvariant(errores[0].MemberNames.First()[0]) + errores[0].MemberNames.First()[1..], errores[0].ErrorMessage ?? "Dato no válido.");
        if (await db.Autoridades.AnyAsync(a => a.Codigo == s.Codigo.Trim() && a.Id != id, ct)) return Respuestas.Validacion("codigo", "Ya hay un registro con ese identificador.");
        if (s.NodoProductorId is { } n && !await db.NodosProductores.AnyAsync(x => x.Id == n, ct)) return Respuestas.Validacion("nodoProductorId", "El nodo no existe.");
        if (s.NodoProductorId is { } n2 && await db.Autoridades.AnyAsync(a => a.NodoProductorId == n2 && a.Id != id, ct))
            return Respuestas.Validacion("nodoProductorId", "Ese productor ya tiene un registro de autoridad.");
        return null;
    }

    private static void Aplicar(RegistroAutoridad a, SolicitudAutoridad s)
    {
        static string? T(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        a.Codigo = s.Codigo.Trim(); a.Tipo = s.Tipo; a.FormaAutorizada = s.FormaAutorizada.Trim(); a.FormasParalelas = T(s.FormasParalelas); a.FormasNormalizadas = T(s.FormasNormalizadas);
        a.OtrasFormas = T(s.OtrasFormas); a.Identificadores = T(s.Identificadores); a.FechasExistencia = T(s.FechasExistencia); a.Historia = T(s.Historia); a.Lugares = T(s.Lugares);
        a.EstatusJuridico = T(s.EstatusJuridico); a.Funciones = T(s.Funciones); a.Mandatos = T(s.Mandatos); a.EstructuraInterna = T(s.EstructuraInterna);
        a.ContextoGeneral = T(s.ContextoGeneral); a.Relaciones = T(s.Relaciones); a.Reglas = T(s.Reglas) ?? "ISAAR(CPF), 2.ª ed."; a.Estado = s.Estado;
        a.NivelDetalle = T(s.NivelDetalle); a.Fuentes = T(s.Fuentes); a.NotasMantenimiento = T(s.NotasMantenimiento); a.NodoProductorId = s.NodoProductorId; a.Publicada = s.Publicada;
    }

    private static async Task<IResult> CrearAutoridad(SolicitudAutoridad s, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (await ValidarAutoridadAsync(s, null, db, ct) is { } error) return error;
        var a = new RegistroAutoridad { Codigo = "", FormaAutorizada = "" };
        Aplicar(a, s);
        db.Autoridades.Add(a);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "autoridad.alta", Descripcion: $"Registro de autoridad {a.Codigo}: {a.FormaAutorizada}.",
            EntidadTipo: "RegistroAutoridad", EntidadId: a.Id.ToString()), ct);
        return Results.Created($"/api/descripcion/autoridades/{a.Id}", a);
    }

    private static async Task<IResult> EditarAutoridad(Guid id, SolicitudAutoridad s, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var a = await db.Autoridades.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return Respuestas.NoEncontrado("El registro de autoridad");
        if (await ValidarAutoridadAsync(s, id, db, ct) is { } error) return error;
        Aplicar(a, s);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "autoridad.edicion", Descripcion: $"Edición del registro de autoridad {a.Codigo}.",
            EntidadTipo: "RegistroAutoridad", EntidadId: a.Id.ToString()), ct);
        return Results.Ok(a);
    }

    private static async Task<IResult> QuitarAutoridad(Guid id, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var a = await db.Autoridades.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return Respuestas.NoEncontrado("El registro de autoridad");
        if (await db.Descripciones.AnyAsync(d => d.AutoridadId == id, ct)) return Respuestas.Error("Hay descripciones que usan este registro de autoridad.", 409);
        db.Autoridades.Remove(a);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "autoridad.baja", Severidad: SeveridadEvento.Media,
            Descripcion: $"Baja del registro de autoridad {a.Codigo}.", EntidadTipo: "RegistroAutoridad", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static readonly XNamespace Ns = "urn:isbn:1-931666-33-4";

    /// <summary>Registro de autoridad en EAC-CPF 2010.</summary>
    internal static byte[] EacCpf(RegistroAutoridad a, string empresa, string pais, string inst)
    {
        XElement? Nota(string nombre, string? texto) => string.IsNullOrWhiteSpace(texto) ? null
            : new XElement(Ns + nombre, new XElement(Ns + "descriptiveNote", (texto ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(p => new XElement(Ns + "p", p))));
        IEnumerable<XElement> Ps(string? t) => (t ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(p => new XElement(Ns + "p", p));
        var tipo = a.Tipo switch { TipoEntidadAutoridad.Persona => "person", TipoEntidadAutoridad.Familia => "family", _ => "corporateBody" };
        var ahora = DateTimeOffset.UtcNow;
        var otras = (a.OtrasFormas ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Concat((a.FormasParalelas ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var relaciones = (a.Relaciones ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(r =>
        {
            var p = r.Split('|', StringSplitOptions.TrimEntries);
            return new XElement(Ns + "cpfRelation", new XAttribute("cpfRelationType", p.Length > 1 && p[1].StartsWith("jer", StringComparison.OrdinalIgnoreCase) ? "hierarchical" : p.Length > 1 && p[1].StartsWith("tem", StringComparison.OrdinalIgnoreCase) ? "temporal" : "associative"),
                new XElement(Ns + "relationEntry", p[0]), p.Length > 2 && p[2].Length > 0 ? new XElement(Ns + "date", p[2]) : null,
                p.Length > 3 ? new XElement(Ns + "descriptiveNote", new XElement(Ns + "p", p[3])) : null);
        }).ToList();
        var doc = new XDocument(new XElement(Ns + "eac-cpf", new XAttribute(XNamespace.Xmlns + "xlink", Xlink), new XAttribute(XNamespace.Xmlns + "xsi", Xsi),
            new XAttribute(Xsi + "schemaLocation", "urn:isbn:1-931666-33-4 http://eac.staatsbibliothek-berlin.de/schema/cpf.xsd"),
            new XElement(Ns + "control",
                new XElement(Ns + "recordId", a.Codigo),
                new XElement(Ns + "maintenanceStatus", a.ModificadoEn is null ? "new" : "revised"),
                new XElement(Ns + "maintenanceAgency", new XElement(Ns + "agencyCode", $"{pais}-{inst}"), new XElement(Ns + "agencyName", empresa)),
                new XElement(Ns + "languageDeclaration", new XElement(Ns + "language", new XAttribute("languageCode", "spa"), "Español"), new XElement(Ns + "script", new XAttribute("scriptCode", "Latn"), "Latino")),
                new XElement(Ns + "conventionDeclaration", new XElement(Ns + "citation", a.Reglas ?? "ISAAR(CPF), 2.ª ed.")),
                new XElement(Ns + "maintenanceHistory",
                    new XElement(Ns + "maintenanceEvent", new XElement(Ns + "eventType", "created"),
                        new XElement(Ns + "eventDateTime", new XAttribute("standardDateTime", a.CreadoEn.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)), a.CreadoEn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                        new XElement(Ns + "agentType", "machine"), new XElement(Ns + "agent", "SGDI")),
                    new XElement(Ns + "maintenanceEvent", new XElement(Ns + "eventType", "derived"),
                        new XElement(Ns + "eventDateTime", new XAttribute("standardDateTime", ahora.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)), ahora.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                        new XElement(Ns + "agentType", "machine"), new XElement(Ns + "agent", "SGDI (exportación EAC-CPF)"))),
                string.IsNullOrWhiteSpace(a.Fuentes) ? null : new XElement(Ns + "sources", new XElement(Ns + "source", new XElement(Ns + "sourceEntry", a.Fuentes)))),
            new XElement(Ns + "cpfDescription",
                new XElement(Ns + "identity",
                    string.IsNullOrWhiteSpace(a.Identificadores) ? null : new XElement(Ns + "entityId", a.Identificadores),
                    new XElement(Ns + "entityType", tipo),
                    new XElement(Ns + "nameEntry", new XElement(Ns + "part", a.FormaAutorizada), new XElement(Ns + "authorizedForm", "ISAAR(CPF)")),
                    otras.Select(o => new XElement(Ns + "nameEntry", new XElement(Ns + "part", o), new XElement(Ns + "alternativeForm", "ISAAR(CPF)")))),
                new XElement(Ns + "description",
                    string.IsNullOrWhiteSpace(a.FechasExistencia) ? null : new XElement(Ns + "existDates", new XElement(Ns + "date", a.FechasExistencia)),
                    string.IsNullOrWhiteSpace(a.Lugares) ? null : new XElement(Ns + "places", (a.Lugares ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(l => new XElement(Ns + "place", new XElement(Ns + "placeEntry", l)))),
                    string.IsNullOrWhiteSpace(a.EstatusJuridico) ? null : new XElement(Ns + "legalStatus", new XElement(Ns + "term", a.EstatusJuridico)),
                    Nota("function", a.Funciones), Nota("mandate", a.Mandatos),
                    string.IsNullOrWhiteSpace(a.EstructuraInterna) ? null : new XElement(Ns + "structureOrGenealogy", Ps(a.EstructuraInterna)),
                    string.IsNullOrWhiteSpace(a.ContextoGeneral) ? null : new XElement(Ns + "generalContext", Ps(a.ContextoGeneral)),
                    string.IsNullOrWhiteSpace(a.Historia) ? null : new XElement(Ns + "biogHist", Ps(a.Historia))),
                relaciones.Count == 0 ? null : new XElement(Ns + "relations", relaciones))));
        return System.Text.Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + doc.ToString().Replace("\r\n", "\n"));
    }

    private static async Task<IResult> ExportarEac(Guid id, SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var a = await db.Autoridades.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return Respuestas.NoEncontrado("El registro de autoridad");
        var xml = EacCpf(a, await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa", await parametros.TextoAsync(ClavesParametro.CodigoPais, ct) ?? "CR",
            await parametros.TextoAsync(ClavesParametro.CodigoInstitucion, ct) ?? "EMP");
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "autoridad.eac", Descripcion: $"Exportación EAC-CPF de {a.Codigo}.", EntidadTipo: "RegistroAutoridad", EntidadId: id.ToString()), ct);
        return Results.File(xml, "application/xml; charset=utf-8", $"eac-{a.Codigo}.xml");
    }

    // ───────────── Portal público de consulta ─────────────

    private static async Task<bool> PortalActivoAsync(IServicioParametros parametros, CancellationToken ct) => await parametros.BooleanoAsync(ClavesParametro.PortalActivo, false, ct);
    private static IResult Cerrado() => Respuestas.Error("El portal de consulta no está disponible.", StatusCodes.Status404NotFound);

    /// <summary>Elementos con contenido de una vista (sin control interno): lo que ve el público.</summary>
    private static object Publica(VistaDescripcion v) => new
    {
        v.Codigo, v.Titulo, nivel = v.Nivel.ToString(),
        elementos = v.Elementos.Where(e => e.Clave != "NotaArchivero").Select(e => new { e.Area, e.Numero, e.Etiqueta, valor = e.Valor ?? e.Automatico })
            .Where(e => !string.IsNullOrWhiteSpace(e.valor)),
    };

    private static async Task<IResult> PortalInicio(SgdiDbContext db, IServicioParametros parametros, CancellationToken ct)
    {
        if (!await PortalActivoAsync(parametros, ct)) return Cerrado();
        var publicadas = await db.Descripciones.AsNoTracking().Where(d => d.Publicada).Select(d => new { d.Nivel, d.EntidadId }).ToListAsync(ct);
        var ids = publicadas.Where(p => p.Nivel is NivelDescripcion.Seccion or NivelDescripcion.Serie or NivelDescripcion.Subserie).Select(p => p.EntidadId).ToHashSet();
        var expPub = publicadas.Where(p => p.Nivel == NivelDescripcion.Expediente).Select(p => p.EntidadId).ToList();
        var porSerie = await db.Expedientes.AsNoTracking().Where(e => expPub.Contains(e.Id) && e.Fase == FaseArchivo.Historico && e.NivelAcceso == NivelesAcceso.Publico && e.Serie != null)
            .GroupBy(e => e.Serie!).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var nodos = await db.Clasificacion.AsNoTracking().Where(n => ids.Contains(n.Id)).OrderBy(n => n.Codigo).Select(n => new { n.Codigo, n.Nombre, n.Tipo, n.PadreId, n.Id }).ToListAsync(ct);
        object? fondo = null;
        if (publicadas.Any(p => p.Nivel == NivelDescripcion.Fondo))
            fondo = Publica(await VistaAsync(NivelDescripcion.Fondo, Guid.Empty, (await BaseAsync(NivelDescripcion.Fondo, Guid.Empty, db, parametros, ct))!, db, ct));
        var autoridades = await db.Autoridades.AsNoTracking().Where(a => a.Publicada).OrderBy(a => a.FormaAutorizada).Select(a => new { a.Codigo, a.FormaAutorizada, a.FechasExistencia }).ToListAsync(ct);
        return Results.Ok(new
        {
            titulo = await parametros.TextoAsync(ClavesParametro.PortalTitulo, ct) ?? "Archivo histórico",
            presentacion = await parametros.TextoAsync(ClavesParametro.PortalPresentacion, ct),
            institucion = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa",
            fondo,
            series = nodos.Select(n => new { n.Codigo, n.Nombre, tipo = n.Tipo.ToString(), padre = nodos.FirstOrDefault(p => p.Id == n.PadreId)?.Codigo, expedientes = porSerie.GetValueOrDefault(n.Codigo) }),
            autoridades,
        });
    }

    private static async Task<IResult> PortalSerie(string codigo, SgdiDbContext db, IServicioParametros parametros, CancellationToken ct, int pagina = 1)
    {
        if (!await PortalActivoAsync(parametros, ct)) return Cerrado();
        var n = await db.Clasificacion.AsNoTracking().FirstOrDefaultAsync(x => x.Codigo == codigo, ct);
        if (n is null || !await db.Descripciones.AnyAsync(d => d.EntidadId == n.Id && d.Nivel != NivelDescripcion.Expediente && d.Publicada, ct)) return Respuestas.NoEncontrado("La serie");
        var nivel = n.Tipo switch { TipoNodoClasificacion.Seccion => NivelDescripcion.Seccion, TipoNodoClasificacion.Subserie => NivelDescripcion.Subserie, _ => NivelDescripcion.Serie };
        var vista = await VistaAsync(nivel, n.Id, (await BaseAsync(nivel, n.Id, db, parametros, ct))!, db, ct);
        var codigos = await ExploracionArchivo.SeriesConSubseriesAsync(db, codigo, ct);
        var q = db.Expedientes.AsNoTracking().Where(e => e.Serie != null && codigos.Contains(e.Serie) && e.Fase == FaseArchivo.Historico && e.NivelAcceso == NivelesAcceso.Publico
            && db.Descripciones.Any(d => d.Nivel == NivelDescripcion.Expediente && d.EntidadId == e.Id && d.Publicada));
        pagina = Math.Max(1, pagina);
        var total = await q.CountAsync(ct);
        var exps = await q.OrderBy(e => e.Codigo).Skip((pagina - 1) * 50).Take(50).Select(e => new
        {
            e.Codigo, titulo = db.Descripciones.Where(d => d.Nivel == NivelDescripcion.Expediente && d.EntidadId == e.Id).Select(d => d.Titulo).FirstOrDefault() ?? e.Titulo,
            documentos = e.Documentos.Count(d => d.NivelAcceso == NivelesAcceso.Publico),
        }).ToListAsync(ct);
        return Results.Ok(new { descripcion = Publica(vista), expedientes = exps, total, pagina });
    }

    private static async Task<IResult> PortalExpediente(string codigo, SgdiDbContext db, IServicioParametros parametros, CancellationToken ct)
    {
        if (!await PortalActivoAsync(parametros, ct)) return Cerrado();
        var e = await db.Expedientes.AsNoTracking().FirstOrDefaultAsync(x => x.Codigo == codigo && x.Fase == FaseArchivo.Historico && x.NivelAcceso == NivelesAcceso.Publico, ct);
        if (e is null || !await db.Descripciones.AnyAsync(d => d.Nivel == NivelDescripcion.Expediente && d.EntidadId == e.Id && d.Publicada, ct)) return Respuestas.NoEncontrado("El expediente");
        var vista = await VistaAsync(NivelDescripcion.Expediente, e.Id, (await BaseAsync(NivelDescripcion.Expediente, e.Id, db, parametros, ct))!, db, ct);
        // Los documentos de acceso público: se pueden ver y descargar (ArchivoPublicoApi).
        var docs = await ArchivoPublicoApi.Dto(ArchivoPublicoApi.Publicos(db).Where(d => d.ExpedienteId == e.Id).OrderBy(d => d.Folio)).ToListAsync(ct);
        var serie = e.Serie is null ? null : await db.Clasificacion.AsNoTracking().Where(n => n.Codigo == e.Serie).Select(n => new { n.Codigo, n.Nombre }).FirstOrDefaultAsync(ct);
        return Results.Ok(new { descripcion = Publica(vista), serie, documentos = docs });
    }

    private static async Task<IResult> PortalAutoridad(string codigo, SgdiDbContext db, IServicioParametros parametros, CancellationToken ct)
    {
        if (!await PortalActivoAsync(parametros, ct)) return Cerrado();
        var a = await db.Autoridades.AsNoTracking().FirstOrDefaultAsync(x => x.Codigo == codigo && x.Publicada, ct);
        if (a is null) return Respuestas.NoEncontrado("El registro de autoridad");
        return Results.Ok(new
        {
            a.Codigo, a.FormaAutorizada, tipo = a.Tipo.ToString(), a.FormasParalelas, a.OtrasFormas, a.FechasExistencia, a.Historia, a.Lugares, a.EstatusJuridico, a.Funciones,
            a.Mandatos, a.EstructuraInterna, a.ContextoGeneral, a.Relaciones,
        });
    }

    /// <summary>Búsqueda en lo publicado: títulos y alcance y contenido de series y expedientes.</summary>
    private static async Task<IResult> PortalBuscar(string? q, SgdiDbContext db, IServicioParametros parametros, CancellationToken ct)
    {
        if (!await PortalActivoAsync(parametros, ct)) return Cerrado();
        if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 3) return Respuestas.Validacion("q", "Escriba al menos tres caracteres.");
        var t = q.Trim();
        var patron = $"%{t}%";
        var npg = db.Database.IsNpgsql();
        var series = await db.Clasificacion.AsNoTracking()
            .Where(n => db.Descripciones.Any(d => d.EntidadId == n.Id && d.Nivel != NivelDescripcion.Expediente && d.Publicada
                && (npg ? EF.Functions.ILike(n.Nombre, patron) || EF.Functions.ILike(d.AlcanceContenido ?? "", patron) || EF.Functions.ILike(d.Titulo ?? "", patron)
                        : n.Nombre.Contains(t) || (d.AlcanceContenido ?? "").Contains(t))))
            .OrderBy(n => n.Codigo).Take(30).Select(n => new { n.Codigo, n.Nombre }).ToListAsync(ct);
        var exps = await db.Expedientes.AsNoTracking()
            .Where(e => e.Fase == FaseArchivo.Historico && e.NivelAcceso == NivelesAcceso.Publico
                && db.Descripciones.Any(d => d.Nivel == NivelDescripcion.Expediente && d.EntidadId == e.Id && d.Publicada
                    && (npg ? EF.Functions.ILike(e.Titulo, patron) || EF.Functions.ILike(e.Codigo, patron) || EF.Functions.ILike(d.AlcanceContenido ?? "", patron) || EF.Functions.ILike(d.Titulo ?? "", patron)
                            : e.Titulo.Contains(t) || e.Codigo.Contains(t) || (d.AlcanceContenido ?? "").Contains(t))))
            .OrderBy(e => e.Codigo).Take(50).Select(e => new { e.Codigo, e.Titulo, e.Serie }).ToListAsync(ct);
        var documentos = await ArchivoPublicoApi.Dto(ArchivoPublicoApi.Publicos(db)
            .Where(d => npg ? EF.Functions.ILike(d.Titulo, patron) || EF.Functions.ILike(d.Codigo, patron) || EF.Functions.ILike(d.TipoDocumental ?? "", patron)
                : d.Titulo.Contains(t) || d.Codigo.Contains(t))
            .OrderByDescending(d => d.FechaDocumento).Take(50)).ToListAsync(ct);
        return Results.Ok(new { series, expedientes = exps, documentos });
    }
}
