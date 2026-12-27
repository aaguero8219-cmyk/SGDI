using System.Globalization;
using System.Linq.Expressions;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Ia;

namespace Sgdi.Api.Funciones;

/// <summary>Condición del filtro dinámico: campo, operador y valor (o valores, o rango).</summary>
public sealed record CondicionFiltro(string Campo, string Operador, string? Valor = null, string? Valor2 = null, IReadOnlyList<string>? Valores = null);

/// <summary>
/// Consulta del explorador. <paramref name="Ambito"/>: unidad (lo producido por la unidad de la persona), recibidos (dirigido a
/// su unidad por otras) o todo (todo lo que puede ver). <paramref name="Vista"/>: archivo (área › serie › expediente) o
/// unidades (unidad › tipo documental). <paramref name="Combinar"/>: todas (Y) o cualquiera (O).
/// </summary>
public sealed record ConsultaExplorador(string? Ambito = null, string? Vista = null, string? Carpeta = null, string? Combinar = null,
    IReadOnlyList<CondicionFiltro>? Condiciones = null, string? Texto = null, string? Orden = null, int Pagina = 1, int Tamano = 25);

/// <summary>Carpeta del árbol: área, serie, expediente, unidad o tipo documental, con lo propio y lo acumulado.</summary>
public sealed record NodoCarpeta(string Clave, string? Padre, string Tipo, string Nombre, string? Codigo, int Propios, int Total);
public sealed record ArbolExplorador(string Vista, string Ambito, IReadOnlyList<NodoCarpeta> Nodos, int Total);

public sealed record Faceta(string Valor, string Nombre, int N);
public sealed record ResultadoExplorador(IReadOnlyList<DocumentoListaDto> Elementos, int Total, int PaginaActual, int Tamano,
    IReadOnlyList<Faceta> Tipos, IReadOnlyList<Faceta> Niveles);

public sealed record CampoFiltro(string Codigo, string Nombre, string Tipo, IReadOnlyList<string> Operadores, string? Ayuda = null);
public sealed record OpcionFiltro(string Valor, string Nombre);

public sealed record SolicitudVista(string Nombre, string? Descripcion, JsonElement Definicion, bool Compartida = false);
public sealed record VistaGuardadaDto(Guid Id, string Nombre, string? Descripcion, JsonElement Definicion, bool Compartida, bool Propia, string? Autor,
    DateTimeOffset CreadoEn);

public sealed record PedidoFiltroIa(string Pedido, string? Ambito = null);
public sealed record FiltroIa(IReadOnlyList<CondicionFiltro> Condiciones, string Combinar, string? Ambito, string? Texto, string? Orden, string Explicacion,
    int Descartadas);

/// <summary>
/// Explorador de la unidad: la información de la unidad acomodada como carpetas (por la estructura archivística o por
/// unidades), con filtros dinámicos que la persona arma a mano o describe en lenguaje natural para que la IA los proponga,
/// facetas con conteos y vistas guardadas propias o compartidas con su unidad. Todo pasa por el control de acceso: con
/// documentos.unidad (jefatura, administrativo de unidad) se ve lo de la propia unidad en cualquier nivel.
/// </summary>
public static class ExploradorUnidadApi
{
    public const int MaxCondiciones = 20;
    public const int MaxVistas = 60;
    public const int MaxExportar = 5000;

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/explorador").WithTags("Explorador de la unidad").RequierePermiso(Permisos.DocumentosUnidad);
        g.MapGet("/campos", Campos);
        g.MapPost("/arbol", Arbol);
        g.MapPost("/consulta", Consultar);
        g.MapPost("/exportar", Exportar);
        g.MapPost("/ia", ProponerConIa);
        g.MapGet("/vistas", Vistas);
        g.MapPost("/vistas", CrearVista);
        g.MapPut("/vistas/{id:guid}", EditarVista);
        g.MapDelete("/vistas/{id:guid}", EliminarVista);
    }

    // ───────────── Catálogo de campos ─────────────

    private static readonly string[] OpTexto = ["contiene", "no_contiene", "es", "empieza", "vacio", "con_valor"];
    private static readonly string[] OpLista = ["es", "no_es", "uno_de", "ninguno_de", "vacio", "con_valor"];
    private static readonly string[] OpFecha = ["es", "antes", "despues", "entre", "ultimos_dias", "este_mes", "mes_pasado", "este_anio", "vacio", "con_valor"];
    private static readonly string[] OpSiNo = ["es", "vacio"];

    public static readonly IReadOnlyList<CampoFiltro> CatalogoCampos =
    [
        new("titulo", "Título", "texto", OpTexto),
        new("asunto", "Asunto", "texto", OpTexto),
        new("codigo", "Código o número oficial", "texto", OpTexto),
        new("remitente", "De (remitente)", "texto", OpTexto),
        new("destinatario", "Para (destinatario)", "texto", OpTexto),
        new("palabras", "Palabras clave", "texto", OpTexto),
        new("tipo", "Tipo documental", "lista", OpLista),
        new("nivel", "Nivel de acceso", "lista", OpLista),
        new("serie", "Serie documental", "lista", OpLista),
        new("unidad", "Unidad productora", "lista", OpLista),
        new("unidad_destino", "Unidad destino", "lista", OpLista),
        new("canal", "Canal de recepción", "lista", OpLista),
        new("soporte", "Soporte", "lista", OpLista),
        new("estado", "Estado", "lista", OpLista, "Sin esta condición solo se muestran los registrados (no los anulados)."),
        new("fase", "Fase de archivo", "lista", OpLista),
        new("fecha", "Fecha del documento", "fecha", OpFecha),
        new("registrado", "Fecha de registro", "fecha", OpFecha.Where(o => o is not ("vacio" or "con_valor")).ToArray()),
        new("correspondencia", "Es correspondencia", "si_no", OpSiNo, "«Sin indicar»: documentos anteriores a la regla que no se pudo deducir."),
        new("completos", "Datos obligatorios completos", "si_no", ["es"]),
        new("en_expediente", "Está en un expediente", "si_no", ["es"]),
    ];

    private static readonly Dictionary<string, string> NombresOperador = new()
    {
        ["contiene"] = "contiene", ["no_contiene"] = "no contiene", ["es"] = "es", ["empieza"] = "empieza con", ["vacio"] = "está vacío",
        ["con_valor"] = "tiene valor", ["no_es"] = "no es", ["uno_de"] = "es uno de", ["ninguno_de"] = "no es ninguno de", ["antes"] = "antes del",
        ["despues"] = "después del", ["entre"] = "entre", ["ultimos_dias"] = "en los últimos N días", ["este_mes"] = "este mes", ["mes_pasado"] = "el mes pasado",
        ["este_anio"] = "este año",
    };

    private static async Task<Dictionary<string, List<OpcionFiltro>>> OpcionesAsync(SgdiDbContext db, CancellationToken ct)
    {
        async Task<List<OpcionFiltro>> Catalogo(string c) => await db.Catalogos.AsNoTracking().Where(x => x.Catalogo == c && x.Activo).OrderBy(x => x.Orden).ThenBy(x => x.Nombre)
            .Select(x => new OpcionFiltro(x.Codigo, x.Nombre)).ToListAsync(ct);
        var unidades = await db.Unidades.AsNoTracking().OrderBy(u => u.Nombre).Select(u => new OpcionFiltro(u.Id.ToString(), u.Nombre)).ToListAsync(ct);
        return new()
        {
            ["tipo"] = await Catalogo("tipo_documental"),
            ["nivel"] = await Catalogo("nivel_acceso"),
            ["canal"] = await Catalogo("canal_recepcion"),
            ["soporte"] = await Catalogo("soporte"),
            ["serie"] = await db.Clasificacion.AsNoTracking().Where(n => n.Activo && n.Tipo != TipoNodoClasificacion.Seccion).OrderBy(n => n.Codigo)
                .Select(n => new OpcionFiltro(n.Codigo, n.Codigo + " · " + n.Nombre)).ToListAsync(ct),
            ["unidad"] = unidades,
            ["unidad_destino"] = unidades,
            ["estado"] = [new("Registrado", "Registrado"), new("Anulado", "Anulado"), new("Eliminado", "Eliminado")],
            ["fase"] = [new("Gestion", "Gestión"), new("Central", "Central"), new("Historico", "Histórico"), new("Eliminado", "Eliminado")],
            ["correspondencia"] = [new("si", "Sí"), new("no", "No")],
            ["completos"] = [new("si", "Sí"), new("no", "No")],
            ["en_expediente"] = [new("si", "Sí"), new("no", "No")],
        };
    }

    private static async Task<IResult> Campos(HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var unidad = await db.Usuarios.AsNoTracking().Where(u => u.Id == http.User.IdObligatorio())
            .Select(u => u.Unidad == null ? null : new { u.Unidad.Id, u.Unidad.Nombre, u.Unidad.Codigo }).FirstOrDefaultAsync(ct);
        return Results.Ok(new { campos = CatalogoCampos, operadores = NombresOperador, opciones = await OpcionesAsync(db, ct), unidad });
    }

    // ───────────── Consulta ─────────────

    private static string Ambito(string? a, Guid? unidad) => unidad is null ? "todo" : a is "recibidos" or "todo" ? a : "unidad";

    /// <summary>Documentos visibles del ámbito con las condiciones y el texto aplicados (sin la carpeta).</summary>
    internal static async Task<(IQueryable<Documento>? Q, IResult? Error, string Ambito)> BaseAsync(ConsultaExplorador c, Solicitante s, SgdiDbContext db,
        ServicioProductor productor, TimeProvider reloj, CancellationToken ct)
    {
        var ambito = Ambito(c.Ambito, s.UnidadId);
        var q = ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), s);
        var unidades = s.Unidades;
        q = ambito switch
        {
            "unidad" => q.Where(d => d.UnidadId != null && unidades.Contains(d.UnidadId.Value)),
            // Dirigido a la unidad (unidad destino) o distribuido a ella (y no devuelto).
            "recibidos" => q.Where(AlgunaUnidad.Expandir<Documento>(d => (d.UnidadId == null || !unidades.Contains(d.UnidadId.Value)) && (AlgunaUnidad.De(d.UnidadesDestino, unidades)
                || d.Distribuciones.Any(x => unidades.Contains(x.UnidadDestinoId) && x.Estado != EstadoDistribucion.Devuelta)))),
            _ => q,
        };
        var condiciones = c.Condiciones ?? [];
        if (condiciones.Count > MaxCondiciones) return (null, Respuestas.Validacion("condiciones", $"Use como máximo {MaxCondiciones} condiciones."), ambito);
        var hoy = DateOnly.FromDateTime(reloj.GetUtcNow().UtcDateTime);
        var npg = db.Database.IsNpgsql();
        var predicados = new List<Expression<Func<Documento, bool>>>();
        for (var i = 0; i < condiciones.Count; i++)
        {
            var (p, error) = Predicado(condiciones[i], hoy, npg);
            if (error is not null) return (null, Respuestas.Validacion($"condiciones[{i}]", error), ambito);
            predicados.Add(p!);
        }
        if (predicados.Count > 0)
            q = q.Where(c.Combinar == "cualquiera" ? predicados.Aggregate(O) : predicados.Aggregate(Y));
        // Sin una condición sobre el estado, solo los registrados (los anulados se piden expresamente).
        if (!condiciones.Any(x => x.Campo == "estado")) q = q.Where(d => d.Estado == EstadoDocumento.Registrado);
        if (!string.IsNullOrWhiteSpace(c.Texto))
            q = await ExploracionArchivo.FiltrarAsync(q, new FiltroDocumentos { Texto = c.Texto.Trim()[..Math.Min(c.Texto.Trim().Length, 200)] }, db, productor, ct);
        return (q, null, ambito);
    }

    /// <summary>Restringe a la carpeta elegida (clave del árbol).</summary>
    internal static async Task<IQueryable<Documento>> EnCarpetaAsync(IQueryable<Documento> q, string? carpeta, SgdiDbContext db, ServicioProductor productor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(carpeta) || carpeta.Length < 2 || carpeta[1] != ':') return q;
        var resto = carpeta[2..];
        static Guid? Id(string x) => Guid.TryParse(x, out var g) ? g : null;
        switch (carpeta[0])
        {
            case 'a':
                if (resto == "-") return await SinAreaAsync(q, db, ct);
                if (Id(resto) is { } area) { var ids = await productor.ConDescendientesAsync(area, ct); return q.Where(d => d.AreaProductoraId != null && ids.Contains(d.AreaProductoraId.Value)); }
                return q.Where(d => false);
            case 's':
            {
                var partes = resto.Split('|', 2);
                return partes.Length == 2 ? await AreaYSerieAsync(q, partes[0], partes[1], db, ct) : q.Where(d => false);
            }
            case 'e':
            {
                // Expediente dentro de su área y su serie: un mismo expediente puede tener documentos en varias ramas.
                var partes = resto.Split('|', 3);
                if (Id(partes[0]) is not { } exp) return q.Where(d => false);
                q = q.Where(d => d.ExpedienteId == exp);
                return partes.Length == 3 ? await AreaYSerieAsync(q, partes[1], partes[2], db, ct) : q;
            }
            case 'u':
                if (resto == "-") return q.Where(d => d.UnidadId == null);
                if (Id(resto) is { } u) { var ids = await UnidadesConDescendientesAsync(db, u, ct); return q.Where(d => d.UnidadId != null && ids.Contains(d.UnidadId.Value)); }
                return q.Where(d => false);
            case 't':
            {
                var partes = resto.Split('|', 2);
                if (partes.Length != 2) return q.Where(d => false);
                var tipo = partes[1];
                if (partes[0] == "-") return q.Where(d => d.UnidadId == null && d.TipoDocumental == tipo);
                return Id(partes[0]) is { } ut ? q.Where(d => d.UnidadId == ut && d.TipoDocumental == tipo) : q.Where(d => false);
            }
            default:
                return q;
        }
    }

    /// <summary>Sin área de la estructura orgánica: sin área o con un nodo que no es de esa estructura.</summary>
    private static async Task<IQueryable<Documento>> SinAreaAsync(IQueryable<Documento> q, SgdiDbContext db, CancellationToken ct)
    {
        var organicas = await db.NodosProductores.AsNoTracking().Where(n => n.Dimension == DimensionProductor.Organica).Select(n => n.Id).ToListAsync(ct);
        return q.Where(d => d.AreaProductoraId == null || !organicas.Contains(d.AreaProductoraId.Value));
    }

    /// <summary>Exactamente esa área (o «-»: sin área orgánica) y esa serie (o «-»: sin serie).</summary>
    private static async Task<IQueryable<Documento>> AreaYSerieAsync(IQueryable<Documento> q, string area, string serie, SgdiDbContext db, CancellationToken ct)
    {
        if (area == "-") q = await SinAreaAsync(q, db, ct);
        else if (Guid.TryParse(area, out var a)) q = q.Where(d => d.AreaProductoraId == a);
        else return q.Where(d => false);
        return serie == "-" ? q.Where(d => (d.Serie ?? d.Expediente!.Serie) == null) : q.Where(d => (d.Serie ?? d.Expediente!.Serie) == serie);
    }

    private static async Task<List<Guid>> UnidadesConDescendientesAsync(SgdiDbContext db, Guid raiz, CancellationToken ct)
    {
        var todas = await db.Unidades.AsNoTracking().Select(u => new { u.Id, u.UnidadPadreId }).ToListAsync(ct);
        var hijos = todas.Where(u => u.UnidadPadreId != null).ToLookup(u => u.UnidadPadreId!.Value, u => u.Id);
        var r = new List<Guid>();
        var pila = new Stack<Guid>([raiz]);
        while (pila.Count > 0 && r.Count < 5000)
        {
            var id = pila.Pop();
            if (r.Contains(id)) continue;
            r.Add(id);
            foreach (var h in hijos[id]) pila.Push(h);
        }
        return r;
    }

    private static async Task<IResult> Consultar(ConsultaExplorador c, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioProductor productor,
        TimeProvider reloj, CancellationToken ct)
    {
        var s = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var (q, error, _) = await BaseAsync(c, s, db, productor, reloj, ct);
        if (error is not null) return error;
        q = await EnCarpetaAsync(q!, c.Carpeta, db, productor, ct);
        var tamano = Math.Clamp(c.Tamano, 5, 200);
        var pagina = Math.Max(1, c.Pagina);
        var total = await q.CountAsync(ct);
        var lista = await Documentos.ProyectarLista(ExploracionArchivo.Ordenar(q, c.Orden).Skip((pagina - 1) * tamano).Take(tamano)).ToListAsync(ct);
        var porTipo = await q.GroupBy(d => d.TipoDocumental).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var porNivel = await q.GroupBy(d => d.NivelAcceso).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var nombres = await db.Catalogos.AsNoTracking().Where(x => x.Catalogo == "tipo_documental" || x.Catalogo == "nivel_acceso")
            .Select(x => new { x.Catalogo, x.Codigo, x.Nombre }).ToListAsync(ct);
        string Nombre(string cat, string cod) => nombres.FirstOrDefault(x => x.Catalogo == cat && x.Codigo == cod)?.Nombre ?? cod;
        return Results.Ok(new ResultadoExplorador(lista, total, pagina, tamano,
            porTipo.OrderByDescending(x => x.N).Take(12).Select(x => new Faceta(x.Key, Nombre("tipo_documental", x.Key), x.N)).ToList(),
            porNivel.OrderByDescending(x => x.N).Select(x => new Faceta(x.Key, Nombre("nivel_acceso", x.Key), x.N)).ToList()));
    }

    private static async Task<IResult> Exportar(ConsultaExplorador c, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioProductor productor,
        TimeProvider reloj, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var s = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var (q, error, ambito) = await BaseAsync(c, s, db, productor, reloj, ct);
        if (error is not null) return error;
        q = await EnCarpetaAsync(q!, c.Carpeta, db, productor, ct);
        var filas = await Documentos.ProyectarLista(ExploracionArchivo.Ordenar(q, c.Orden).Take(MaxExportar)).ToListAsync(ct);
        static string Celda(object? v)
        {
            var t = v switch { null => "", DateOnly d => d.ToString("yyyy-MM-dd"), DateTimeOffset f => f.ToString("yyyy-MM-dd HH:mm"), bool b => b ? "Sí" : "No", _ => v.ToString() ?? "" };
            // Evita fórmulas al abrir en una hoja de cálculo.
            if (t.Length > 0 && "=+-@".Contains(t[0])) t = "'" + t;
            return t.Contains(';') || t.Contains('"') || t.Contains('\n') ? "\"" + t.Replace("\"", "\"\"") + "\"" : t;
        }
        var sb = new StringBuilder("Código;Número oficial;Título;Tipo;Nivel;Estado;De;Para;Fecha;Expediente;Unidad;Área productora;Correspondencia;Datos completos;Registrado\n");
        foreach (var d in filas)
            sb.AppendJoin(';', new object?[] { d.Codigo, d.NumeroOficial, d.Titulo, d.TipoDocumental, d.NivelAcceso, d.Estado, d.Remitente, d.Destinatario,
                d.FechaDocumento, d.Expediente, d.Unidad, d.AreaProductora, d.EsCorrespondencia, d.DatosCompletos, d.CreadoEn }.Select(Celda)).Append('\n');
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "explorador.exportar",
            Descripcion: $"Exportación del explorador de la unidad: {filas.Count} documento(s).",
            Detalle: new { ambito, c.Carpeta, c.Combinar, condiciones = c.Condiciones?.Count ?? 0, c.Texto }), ct);
        return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv; charset=utf-8",
            $"explorador-{DateOnly.FromDateTime(reloj.GetUtcNow().UtcDateTime):yyyy-MM-dd}.csv");
    }

    // ───────────── Árbol ─────────────

    private static async Task<IResult> Arbol(ConsultaExplorador c, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioProductor productor,
        TimeProvider reloj, CancellationToken ct)
    {
        var s = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var (q, error, ambito) = await BaseAsync(c, s, db, productor, reloj, ct);
        if (error is not null) return error;
        var vista = c.Vista == "unidades" ? "unidades" : "archivo";
        var nodos = vista == "unidades" ? await PorUnidadesAsync(q!, db, ct) : await PorArchivoAsync(q!, db, ct);
        return Results.Ok(new ArbolExplorador(vista, ambito, nodos, nodos.Where(n => n.Padre is null).Sum(n => n.Total)));
    }

    /// <summary>Acumula los conteos de abajo hacia arriba y ordena (por código y nombre) para un árbol estable.</summary>
    private static List<NodoCarpeta> Acumular(Dictionary<string, NodoCarpeta> nodos)
    {
        var hijos = nodos.Values.Where(n => n.Padre is not null && nodos.ContainsKey(n.Padre)).ToLookup(n => n.Padre!);
        var totales = new Dictionary<string, int>();
        int Total(string clave)
        {
            if (totales.TryGetValue(clave, out var t)) return t;
            totales[clave] = 0; // corta ciclos
            t = nodos[clave].Propios + hijos[clave].Sum(h => Total(h.Clave));
            return totales[clave] = t;
        }
        return nodos.Values.Select(n => n with { Total = Total(n.Clave), Padre = n.Padre is not null && nodos.ContainsKey(n.Padre) ? n.Padre : null })
            .Where(n => n.Total > 0)
            .OrderBy(n => n.Tipo == "sin" ? 1 : 0).ThenBy(n => n.Codigo ?? "￿", StringComparer.OrdinalIgnoreCase).ThenBy(n => n.Nombre, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Área productora (con sus ancestros) › serie › expediente; lo suelto queda en la serie.</summary>
    private static async Task<List<NodoCarpeta>> PorArchivoAsync(IQueryable<Documento> q, SgdiDbContext db, CancellationToken ct)
    {
        var filas = await q.GroupBy(d => new { d.AreaProductoraId, Serie = d.Serie ?? d.Expediente!.Serie, d.ExpedienteId })
            .Select(g => new { g.Key.AreaProductoraId, g.Key.Serie, g.Key.ExpedienteId, N = g.Count() }).ToListAsync(ct);
        var areas = await db.NodosProductores.AsNoTracking().Where(n => n.Dimension == DimensionProductor.Organica)
            .Select(n => new { n.Id, n.Codigo, n.Nombre, n.PadreId }).ToDictionaryAsync(n => n.Id, ct);
        var codigosSerie = filas.Where(f => f.Serie != null).Select(f => f.Serie!).Distinct().ToList();
        var series = await db.Clasificacion.AsNoTracking().Where(n => codigosSerie.Contains(n.Codigo)).Select(n => new { n.Codigo, n.Nombre }).ToDictionaryAsync(n => n.Codigo, n => n.Nombre, ct);
        var idsExp = filas.Where(f => f.ExpedienteId != null).Select(f => f.ExpedienteId!.Value).Distinct().ToList();
        var exps = await db.Expedientes.AsNoTracking().Where(e => idsExp.Contains(e.Id)).Select(e => new { e.Id, e.Codigo, e.Titulo }).ToDictionaryAsync(e => e.Id, ct);

        var nodos = new Dictionary<string, NodoCarpeta>();
        void Sumar(string clave, int n) => nodos[clave] = nodos[clave] with { Propios = nodos[clave].Propios + n };
        string Area(Guid? id)
        {
            if (id is not { } a || !areas.TryGetValue(a, out var nodo))
            {
                nodos.TryAdd("a:-", new NodoCarpeta("a:-", null, "sin", "Sin área productora", null, 0, 0));
                return "a:-";
            }
            var clave = "a:" + a;
            // La rama completa hasta la raíz, para ver la estructura orgánica.
            for (var x = nodo; x is not null; x = x.PadreId is { } p && areas.TryGetValue(p, out var padre) ? padre : null)
                if (!nodos.TryAdd("a:" + x.Id, new NodoCarpeta("a:" + x.Id, x.PadreId is null ? null : "a:" + x.PadreId, "area", x.Nombre, x.Codigo, 0, 0))) break;
            return clave;
        }
        foreach (var f in filas)
        {
            var area = Area(f.AreaProductoraId);
            var rama = $"{(f.AreaProductoraId is { } aid && areas.ContainsKey(aid) ? aid.ToString() : "-")}|{f.Serie ?? "-"}";
            var serieClave = "s:" + rama;
            nodos.TryAdd(serieClave, new NodoCarpeta(serieClave, area, f.Serie is null ? "sin" : "serie",
                f.Serie is null ? "Sin serie" : series.GetValueOrDefault(f.Serie, f.Serie), f.Serie, 0, 0));
            if (f.ExpedienteId is { } e)
            {
                var clave = $"e:{e}|{rama}";
                var exp = exps.GetValueOrDefault(e);
                nodos.TryAdd(clave, new NodoCarpeta(clave, serieClave, "expediente", exp?.Titulo ?? "Expediente", exp?.Codigo, 0, 0));
                Sumar(clave, f.N);
            }
            else Sumar(serieClave, f.N);
        }
        return Acumular(nodos);
    }

    /// <summary>Unidad (con sus ancestros) › tipo documental.</summary>
    private static async Task<List<NodoCarpeta>> PorUnidadesAsync(IQueryable<Documento> q, SgdiDbContext db, CancellationToken ct)
    {
        var filas = await q.GroupBy(d => new { d.UnidadId, d.TipoDocumental }).Select(g => new { g.Key.UnidadId, g.Key.TipoDocumental, N = g.Count() }).ToListAsync(ct);
        var unidades = await db.Unidades.AsNoTracking().Select(u => new { u.Id, u.Codigo, u.Nombre, u.UnidadPadreId }).ToDictionaryAsync(u => u.Id, ct);
        var tipos = await db.Catalogos.AsNoTracking().Where(x => x.Catalogo == "tipo_documental").Select(x => new { x.Codigo, x.Nombre })
            .ToDictionaryAsync(x => x.Codigo, x => x.Nombre, ct);
        var nodos = new Dictionary<string, NodoCarpeta>();
        foreach (var f in filas)
        {
            string unidad;
            if (f.UnidadId is { } u && unidades.TryGetValue(u, out var un))
            {
                unidad = "u:" + u;
                for (var x = un; x is not null; x = x.UnidadPadreId is { } p && unidades.TryGetValue(p, out var padre) ? padre : null)
                    if (!nodos.TryAdd("u:" + x.Id, new NodoCarpeta("u:" + x.Id, x.UnidadPadreId is null ? null : "u:" + x.UnidadPadreId, "unidad", x.Nombre, x.Codigo, 0, 0))) break;
            }
            else
            {
                unidad = "u:-";
                nodos.TryAdd(unidad, new NodoCarpeta(unidad, null, "sin", "Sin unidad", null, 0, 0));
            }
            var clave = $"t:{(unidad == "u:-" ? "-" : unidad[2..])}|{f.TipoDocumental}";
            nodos[clave] = nodos.TryGetValue(clave, out var t) ? t with { Propios = t.Propios + f.N }
                : new NodoCarpeta(clave, unidad, "tipo", tipos.GetValueOrDefault(f.TipoDocumental, f.TipoDocumental), f.TipoDocumental, f.N, 0);
        }
        return Acumular(nodos);
    }

    // ───────────── Condiciones → expresiones ─────────────

    private static readonly Dictionary<string, Expression<Func<Documento, string?>>[]> CamposTexto = new()
    {
        ["titulo"] = [d => d.Titulo],
        ["asunto"] = [d => d.Asunto],
        ["codigo"] = [d => d.Codigo, d => d.NumeroOficial],
        ["remitente"] = [d => d.Remitente],
        ["destinatario"] = [d => d.Destinatario],
        ["palabras"] = [d => d.PalabrasClave],
    };

    private static readonly Dictionary<string, Expression<Func<Documento, string?>>> CamposLista = new()
    {
        ["tipo"] = d => d.TipoDocumental,
        ["nivel"] = d => d.NivelAcceso,
        ["canal"] = d => d.CanalRecepcion,
        ["soporte"] = d => d.Soporte,
        ["serie"] = d => d.Serie ?? (d.Expediente != null ? d.Expediente.Serie : null),
    };

    /// <summary>Traduce una condición a un predicado (o explica por qué no es válida).</summary>
    internal static (Expression<Func<Documento, bool>>? Predicado, string? Error) Predicado(CondicionFiltro c, DateOnly hoy, bool npg)
    {
        var campo = CatalogoCampos.FirstOrDefault(x => x.Codigo == c.Campo);
        if (campo is null) return (null, $"El campo «{c.Campo}» no existe.");
        if (!campo.Operadores.Contains(c.Operador)) return (null, $"«{campo.Nombre}» no admite el operador «{c.Operador}».");
        var valor = c.Valor?.Trim();
        var valores = (c.Valores ?? []).Select(v => v.Trim()).Where(v => v.Length > 0).Distinct().Take(200).ToArray();
        if (valor is { Length: > 300 }) return (null, "El valor es demasiado largo.");
        bool Necesita(string op) => op is not ("vacio" or "con_valor" or "este_mes" or "mes_pasado" or "este_anio" or "uno_de" or "ninguno_de");
        if (Necesita(c.Operador) && string.IsNullOrEmpty(valor)) return (null, $"Indique el valor para «{campo.Nombre}».");
        if (c.Operador is "uno_de" or "ninguno_de" && valores.Length == 0) return (null, $"Elija al menos un valor para «{campo.Nombre}».");

        switch (campo.Tipo)
        {
            case "texto":
            {
                var sels = CamposTexto[campo.Codigo];
                var patron = "%" + EscaparLike(valor ?? "") + "%";
                var inicio = EscaparLike(valor ?? "") + "%";
                var exacto = EscaparLike(valor ?? "");
                var bajo = (valor ?? "").ToLowerInvariant();
                Expression<Func<string?, bool>> p = c.Operador switch
                {
                    "contiene" or "no_contiene" => npg ? x => EF.Functions.ILike(x!, patron) : x => x != null && x.ToLower().Contains(bajo),
                    "empieza" => npg ? x => EF.Functions.ILike(x!, inicio) : x => x != null && x.ToLower().StartsWith(bajo),
                    "es" => npg ? x => EF.Functions.ILike(x!, exacto) : x => x != null && x.ToLower() == bajo,
                    "vacio" => x => x == null || x == "",
                    _ => x => x != null && x != "",
                };
                var partes = sels.Select(s => Componer(s, p)).ToList();
                return c.Operador switch
                {
                    // Ninguno de los campos lo contiene (los nulos cuentan como «no lo contiene»).
                    "no_contiene" => (partes.Select(No).Aggregate(Y), null),
                    "vacio" => (partes.Aggregate(Y), null),
                    _ => (partes.Aggregate(O), null),
                };
            }
            case "lista":
            {
                var lista = c.Operador is "uno_de" or "ninguno_de" ? valores : valor is null ? [] : [valor];
                var negar = c.Operador is "no_es" or "ninguno_de";
                Expression<Func<Documento, bool>> p;
                switch (campo.Codigo)
                {
                    case "estado":
                    {
                        var e = lista.Select(v => Enum.TryParse<EstadoDocumento>(v, true, out var x) ? x : (EstadoDocumento?)null).ToArray();
                        if (e.Any(x => x is null)) return (null, "Estado desconocido.");
                        var arr = e.Select(x => x!.Value).ToArray();
                        if (c.Operador is "vacio") return (d => false, null);
                        if (c.Operador is "con_valor") return (d => true, null);
                        p = d => arr.Contains(d.Estado);
                        break;
                    }
                    case "fase":
                    {
                        var e = lista.Select(v => Enum.TryParse<FaseArchivo>(v, true, out var x) ? x : (FaseArchivo?)null).ToArray();
                        if (e.Any(x => x is null)) return (null, "Fase desconocida.");
                        var arr = e.Select(x => x!.Value).ToArray();
                        if (c.Operador is "vacio") return (d => false, null);
                        if (c.Operador is "con_valor") return (d => true, null);
                        p = d => arr.Contains(d.Fase);
                        break;
                    }
                    case "unidad":
                    {
                        var ids = lista.Select(v => Guid.TryParse(v, out var g) ? g : Guid.Empty).ToArray();
                        if (ids.Contains(Guid.Empty)) return (null, "Unidad desconocida.");
                        if (c.Operador is "vacio") return (d => d.UnidadId == null, null);
                        if (c.Operador is "con_valor") return (d => d.UnidadId != null, null);
                        p = d => d.UnidadId != null && ids.Contains(d.UnidadId.Value);
                        break;
                    }
                    case "unidad_destino":
                    {
                        var ids = lista.Select(v => Guid.TryParse(v, out var g) ? g : Guid.Empty).ToArray();
                        if (ids.Contains(Guid.Empty)) return (null, "Unidad desconocida.");
                        if (c.Operador is "vacio") return (d => d.UnidadesDestino.Count == 0, null);
                        if (c.Operador is "con_valor") return (d => d.UnidadesDestino.Count > 0, null);
                        p = d => d.UnidadesDestino.Any(u => ids.Contains(u));
                        break;
                    }
                    default:
                    {
                        var sel = CamposLista[campo.Codigo];
                        if (c.Operador is "vacio") return (Componer(sel, x => x == null || x == ""), null);
                        if (c.Operador is "con_valor") return (Componer(sel, x => x != null && x != ""), null);
                        p = Componer(sel, x => x != null && lista.Contains(x));
                        break;
                    }
                }
                return (negar ? No(p) : p, null);
            }
            case "fecha":
            {
                DateOnly? desde = null, hasta = null;
                DateOnly F(string? v) => DateOnly.ParseExact(v!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                bool Valida(string? v) => DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
                switch (c.Operador)
                {
                    case "es" or "antes" or "despues" or "entre":
                        if (!Valida(valor)) return (null, "Fecha no válida (AAAA-MM-DD).");
                        if (c.Operador == "entre" && !Valida(c.Valor2)) return (null, "Indique la fecha final del rango.");
                        var v = F(valor);
                        if (c.Operador == "es") (desde, hasta) = (v, v);
                        else if (c.Operador == "antes") hasta = v.AddDays(-1);
                        else if (c.Operador == "despues") desde = v.AddDays(1);
                        else { var w = F(c.Valor2); (desde, hasta) = v <= w ? (v, w) : (w, v); }
                        break;
                    case "ultimos_dias":
                        if (!int.TryParse(valor, out var n) || n < 1 || n > 3650) return (null, "Indique un número de días entre 1 y 3650.");
                        (desde, hasta) = (hoy.AddDays(1 - n), hoy);
                        break;
                    case "este_mes": (desde, hasta) = (new DateOnly(hoy.Year, hoy.Month, 1), hoy); break;
                    case "mes_pasado":
                        var inicio = new DateOnly(hoy.Year, hoy.Month, 1).AddMonths(-1);
                        (desde, hasta) = (inicio, inicio.AddMonths(1).AddDays(-1));
                        break;
                    case "este_anio": (desde, hasta) = (new DateOnly(hoy.Year, 1, 1), hoy); break;
                }
                if (campo.Codigo == "fecha")
                {
                    if (c.Operador == "vacio") return (d => d.FechaDocumento == null, null);
                    if (c.Operador == "con_valor") return (d => d.FechaDocumento != null, null);
                    var a = desde; var b = hasta;
                    return (d => d.FechaDocumento != null && (a == null || d.FechaDocumento >= a) && (b == null || d.FechaDocumento <= b), null);
                }
                var ini = desde is { } x1 ? new DateTimeOffset(x1.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : DateTimeOffset.MinValue;
                var fin = hasta is { } x2 ? new DateTimeOffset(x2.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : DateTimeOffset.MaxValue;
                return (d => d.CreadoEn >= ini && d.CreadoEn < fin, null);
            }
            default: // si_no
            {
                if (c.Operador == "vacio")
                    return campo.Codigo == "correspondencia" ? (d => d.EsCorrespondencia == null, null) : (null, "Operador no válido.");
                if (valor is not ("si" or "no")) return (null, "Elija «sí» o «no».");
                var si = valor == "si";
                return campo.Codigo switch
                {
                    "correspondencia" => (d => d.EsCorrespondencia == si, null),
                    "completos" => (d => d.DatosCompletos == si, null),
                    _ => (d => (d.ExpedienteId != null) == si, null),
                };
            }
        }
    }

    private static string EscaparLike(string v) => v.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static Expression<Func<Documento, bool>> Componer<T>(Expression<Func<Documento, T>> selector, Expression<Func<T, bool>> predicado)
        => Expression.Lambda<Func<Documento, bool>>(new Reemplazo(predicado.Parameters[0], selector.Body).Visit(predicado.Body), selector.Parameters[0]);

    private static Expression<Func<Documento, bool>> Y(Expression<Func<Documento, bool>> a, Expression<Func<Documento, bool>> b)
        => Expression.Lambda<Func<Documento, bool>>(Expression.AndAlso(a.Body, new Reemplazo(b.Parameters[0], a.Parameters[0]).Visit(b.Body)), a.Parameters[0]);

    private static Expression<Func<Documento, bool>> O(Expression<Func<Documento, bool>> a, Expression<Func<Documento, bool>> b)
        => Expression.Lambda<Func<Documento, bool>>(Expression.OrElse(a.Body, new Reemplazo(b.Parameters[0], a.Parameters[0]).Visit(b.Body)), a.Parameters[0]);

    private static Expression<Func<Documento, bool>> No(Expression<Func<Documento, bool>> a)
        => Expression.Lambda<Func<Documento, bool>>(Expression.Not(a.Body), a.Parameters[0]);

    private sealed class Reemplazo(ParameterExpression de, Expression a) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == de ? a : base.VisitParameter(node);
    }

    // ───────────── Vistas guardadas ─────────────

    private static async Task<IResult> Vistas(HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var unidad = await db.Usuarios.AsNoTracking().Where(u => u.Id == yo).Select(u => u.UnidadId).FirstOrDefaultAsync(ct);
        var vistas = await db.VistasGuardadas.AsNoTracking()
            .Where(v => v.UsuarioId == yo || (v.Compartida && unidad != null && v.UnidadId == unidad))
            .OrderBy(v => v.Nombre).ToListAsync(ct);
        var autores = vistas.Select(v => v.UsuarioId).Distinct().ToList();
        var nombres = await db.Usuarios.AsNoTracking().Where(u => autores.Contains(u.Id)).Select(u => new { u.Id, u.NombreCompleto }).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
        return Results.Ok(vistas.Select(v => new VistaGuardadaDto(v.Id, v.Nombre, v.Descripcion, JsonSerializer.Deserialize<JsonElement>(v.Definicion), v.Compartida,
            v.UsuarioId == yo, nombres.GetValueOrDefault(v.UsuarioId), v.CreadoEn)));
    }

    private static IResult? ValidarVista(SolicitudVista s)
    {
        var errores = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(s.Nombre)) errores["nombre"] = ["Escriba un nombre para la vista."];
        else if (s.Nombre.Trim().Length > 120) errores["nombre"] = ["Máximo 120 caracteres."];
        if (s.Descripcion is { Length: > 500 }) errores["descripcion"] = ["Máximo 500 caracteres."];
        if (s.Definicion.ValueKind != JsonValueKind.Object) errores["definicion"] = ["La definición de la vista no es válida."];
        else if (s.Definicion.GetRawText().Length > 20000) errores["definicion"] = ["La vista tiene demasiadas condiciones."];
        return errores.Count > 0 ? Results.ValidationProblem(errores) : null;
    }

    private static async Task<IResult> CrearVista(SolicitudVista s, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        if (ValidarVista(s) is { } error) return error;
        var yo = http.User.IdObligatorio();
        if (await db.VistasGuardadas.CountAsync(v => v.UsuarioId == yo, ct) >= MaxVistas)
            return Respuestas.Error($"Puede guardar como máximo {MaxVistas} vistas: elimine alguna que ya no use.", 409);
        var unidad = await db.Usuarios.Where(u => u.Id == yo).Select(u => u.UnidadId).FirstOrDefaultAsync(ct);
        var v = new VistaGuardada { UsuarioId = yo, UnidadId = unidad, Nombre = s.Nombre.Trim(), Descripcion = s.Descripcion?.Trim(),
            Definicion = s.Definicion.GetRawText(), Compartida = s.Compartida && unidad != null };
        db.VistasGuardadas.Add(v);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { v.Id });
    }

    private static async Task<IResult> EditarVista(Guid id, SolicitudVista s, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        if (ValidarVista(s) is { } error) return error;
        var yo = http.User.IdObligatorio();
        var v = await db.VistasGuardadas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (v is null) return Respuestas.NoEncontrado("La vista");
        if (v.UsuarioId != yo) return Respuestas.Error("Solo quien creó la vista puede cambiarla. Puede guardar una copia con otro nombre.", 403);
        v.Nombre = s.Nombre.Trim(); v.Descripcion = s.Descripcion?.Trim(); v.Definicion = s.Definicion.GetRawText();
        v.Compartida = s.Compartida && v.UnidadId != null;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> EliminarVista(Guid id, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var v = await db.VistasGuardadas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (v is null) return Respuestas.NoEncontrado("La vista");
        if (v.UsuarioId != http.User.IdObligatorio()) return Respuestas.Error("Solo quien creó la vista puede eliminarla.", 403);
        db.VistasGuardadas.Remove(v);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    // ───────────── Filtro con IA ─────────────

    /// <summary>
    /// Convierte lo que la persona describe («oficios que recibimos del Ministerio este año sin expediente») en condiciones del
    /// explorador. A la IA solo se le envían el pedido y los catálogos (nunca documentos); lo que propone se valida contra el
    /// catálogo de campos y los valores reales, y se descarta lo que no calce.
    /// </summary>
    private static async Task<IResult> ProponerConIa(PedidoFiltroIa p, HttpContext http, ClienteIa ia, SgdiDbContext db, TimeProvider reloj,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (!ia.Configurado) return Respuestas.Error("La IA no está configurada.", 409);
        var pedido = p.Pedido?.Trim() ?? "";
        if (pedido.Length < 3) return Respuestas.Validacion("pedido", "Describa qué documentos quiere ver.");
        if (pedido.Length > 500) pedido = pedido[..500];
        var opciones = await OpcionesAsync(db, ct);
        var hoy = DateOnly.FromDateTime(reloj.GetUtcNow().UtcDateTime);
        var instrucciones = new StringBuilder($$"""
            Eres el asistente de búsqueda de un sistema de gestión documental. Convierte el pedido de la persona en un filtro.
            Hoy es {{hoy:yyyy-MM-dd}}. Devuelve un JSON con:
            condiciones: lista de {campo, operador, valor, valor2, valores} usando SOLO los campos, operadores y códigos de abajo;
            combinar: "todas" (Y) o "cualquiera" (O); ambito: "unidad" (producido por la unidad de la persona), "recibidos" (dirigido a su
            unidad por otras) o "todo", o null si no lo dice; texto: palabras sueltas para buscar en título, asunto, remitente o palabras
            clave cuando no calzan en un campo (o null); orden: "recientes", "antiguos", "fecha", "titulo" o "codigo" (o null);
            explicacion: una oración en español que diga qué se va a mostrar.
            Las fechas van en AAAA-MM-DD. En las listas usa el código (lo que está antes del «=»). Para nombres de personas o entes usa
            los campos remitente o destinatario con «contiene». No inventes códigos: si algo no existe en las listas, omítelo.
            Campos (código: tipo; operadores):
            """);
        foreach (var c in CatalogoCampos) instrucciones.Append($"\n- {c.Codigo} ({c.Nombre}): {c.Tipo}; {string.Join(", ", c.Operadores)}");
        instrucciones.Append("\nOperadores: ultimos_dias lleva el número de días en valor; entre usa valor y valor2; uno_de y ninguno_de usan valores; si_no usa valor \"si\" o \"no\".");
        foreach (var (campo, lista) in opciones.Where(o => o.Key is not ("unidad_destino" or "correspondencia" or "completos" or "en_expediente")))
            instrucciones.Append($"\nValores de {campo}: ").AppendJoin("; ", lista.Take(300).Select(o => $"{o.Valor}={o.Nombre}"));

        JsonObject j;
        try { j = await ia.JsonAsync(instrucciones.ToString(), pedido, ct, 900); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Respuestas.Error("La IA no pudo interpretar el pedido en este momento. Arme el filtro con las condiciones o intente de nuevo.", 502);
        }

        var r = InterpretarIa(j, opciones, hoy);
        if (r.Condiciones.Count == 0 && r.Texto is null)
            return Respuestas.Error("La IA no encontró condiciones que se puedan aplicar con los datos del sistema. Pruebe con otras palabras.", 422);

        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "ia.filtro_explorador",
            Descripcion: $"Filtro del explorador con IA: «{(pedido.Length > 80 ? pedido[..80] + "…" : pedido)}» → {r.Condiciones.Count} condición(es).",
            Detalle: new { condiciones = r.Condiciones.Count, r.Descartadas, modelo = ia.ModeloChat }), ct);
        return Results.Ok(r);
    }

    /// <summary>Valida lo que propuso la IA contra el catálogo de campos y los valores reales; descarta (y cuenta) lo que no calce.</summary>
    internal static FiltroIa InterpretarIa(JsonObject j, IReadOnlyDictionary<string, List<OpcionFiltro>> opciones, DateOnly hoy)
    {
        static string? T(JsonNode? n) => n is not JsonValue v ? null
            : v.TryGetValue<string>(out var s) ? (string.IsNullOrWhiteSpace(s) ? null : s.Trim())
            : v.ToJsonString() is var x && x != "null" ? x : null;
        var condiciones = new List<CondicionFiltro>();
        var descartadas = 0;
        foreach (var n in (j["condiciones"] as JsonArray ?? []).Take(MaxCondiciones))
        {
            if (n is not JsonObject o) { descartadas++; continue; }
            var c = new CondicionFiltro(T(o["campo"]) ?? "", T(o["operador"]) ?? "", T(o["valor"]), T(o["valor2"]),
                (o["valores"] as JsonArray)?.Select(T).Where(x => x is not null).Select(x => x!).ToList());
            // El campo unidad_destino acepta el código o el nombre de la unidad: se traduce al identificador.
            if (c.Campo is "unidad" or "unidad_destino")
            {
                string? Id(string? x) => x is null ? null : opciones["unidad"].FirstOrDefault(u => u.Valor == x || string.Equals(u.Nombre, x, StringComparison.CurrentCultureIgnoreCase))?.Valor;
                c = c with { Valor = Id(c.Valor) ?? c.Valor, Valores = c.Valores?.Select(v => Id(v) ?? v).ToList() };
            }
            var valido = Predicado(c, hoy, npg: false).Error is null
                && (!opciones.TryGetValue(c.Campo, out var lista) || CatalogoCampos.First(x => x.Codigo == c.Campo).Tipo != "lista"
                    || c.Operador is "vacio" or "con_valor"
                    || (c.Valor is null || lista.Any(x => x.Valor == c.Valor)) && (c.Valores ?? []).All(v => lista.Any(x => x.Valor == v)));
            if (valido) condiciones.Add(c); else descartadas++;
        }
        var combinar = T(j["combinar"]) == "cualquiera" ? "cualquiera" : "todas";
        var ambito = T(j["ambito"]) is { } a && a is "unidad" or "recibidos" or "todo" ? a : null;
        var texto = T(j["texto"]) is { } tx ? tx[..Math.Min(tx.Length, 200)] : null;
        var orden = T(j["orden"]) is { } ord && ord is "recientes" or "antiguos" or "fecha" or "titulo" or "codigo" ? ord : null;
        var explicacion = T(j["explicacion"]) is { } ex2 ? ex2[..Math.Min(ex2.Length, 400)] : "Filtro propuesto por la IA.";
        return new FiltroIa(condiciones, combinar, ambito, texto, orden, explicacion, descartadas);
    }
}
