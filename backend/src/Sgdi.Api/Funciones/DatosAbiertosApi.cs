using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Funciones.Acuerdos;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Archivo;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Publicación de oficio en formatos abiertos (Ley 10554 de Acceso a la Información Pública, art. 16; Directriz de datos abiertos):
/// un catálogo y cada conjunto en CSV (UTF-8, RFC 4180) y JSON, sin datos personales. Solo se publica lo que ya es público en el
/// portal: acuerdos en firme y actas publicadas de órganos que publican, cifras agregadas de solicitudes y el cuadro de clasificación.
/// </summary>
public static class DatosAbiertosApi
{
    public sealed record Conjunto(string Id, string Titulo, string Descripcion, string Fundamento, IReadOnlyList<string> Campos);

    private static readonly Conjunto[] Conjuntos =
    [
        new("acuerdos", "Acuerdos de órganos colegiados", "Acuerdos en firme publicados, con su estado de cumplimiento.", "Ley 10554, art. 16; LGAP arts. 49-58",
            ["numero", "organo", "sesion", "fecha_sesion", "articulo", "titulo", "tipo", "estado", "avance", "vence", "cumplido"]),
        new("actas", "Actas de sesiones", "Actas aprobadas y publicadas, con el enlace al PDF.", "Ley 10554, art. 16; LGAP art. 56",
            ["organo", "sesion", "tipo", "fecha", "publicada", "firmada", "pdf"]),
        new("solicitudes", "Estadística de solicitudes de información", "Solicitudes por año y tipo: recibidas, resueltas, en plazo, prórrogas, prevenciones y tiempo promedio.",
            "Ley 10554, art. 17", ["anio", "tipo", "recibidas", "atendidas", "rechazadas", "desistidas", "abiertas", "en_plazo", "fuera_de_plazo", "prorrogas", "prevenciones", "promedio_dias_habiles"]),
        new("clasificacion", "Cuadro de clasificación y tabla de plazos", "Secciones y series documentales con su plazo de conservación y disposición final.",
            "Ley 7202 del Sistema Nacional de Archivos y su reglamento", ["codigo", "nombre", "nivel", "padre", "plazo_gestion_anios", "plazo_central_anios", "disposicion", "declaratoria_valor"]),
    ];

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/publico/datos-abiertos").WithTags("Portal de consulta").AllowAnonymous();
        g.MapGet("", Catalogo);
        g.MapGet("/{archivo}", Descargar);
    }

    private static async Task<IResult> Catalogo(HttpContext http, IServicioParametros parametros, CancellationToken ct)
    {
        var editor = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
        var raiz = $"{http.Request.Scheme}://{http.Request.Host}/api/publico/datos-abiertos";
        http.Response.Headers.CacheControl = "public, max-age=600";
        return Results.Ok(new
        {
            titulo = $"Datos abiertos{(editor.Length > 0 ? " · " + editor : "")}", editor, licencia = "CC BY 4.0",
            descripcion = "Información de publicación de oficio en formatos abiertos y legibles por máquina. Se actualiza en línea.",
            conjuntos = Conjuntos.Select(c => new
            {
                c.Id, c.Titulo, c.Descripcion, c.Fundamento, c.Campos,
                distribuciones = new[] { new { formato = "CSV", url = $"{raiz}/{c.Id}.csv" }, new { formato = "JSON", url = $"{raiz}/{c.Id}.json" } },
            }),
        });
    }

    private static async Task<IResult> Descargar(string archivo, HttpContext http, SgdiDbContext db, ServicioAcuerdos acuerdos, IServicioParametros parametros, TimeProvider reloj,
        CancellationToken ct)
    {
        var punto = archivo.LastIndexOf('.');
        if (punto < 1) return Results.NotFound();
        var (id, formato) = (archivo[..punto].ToLowerInvariant(), archivo[(punto + 1)..].ToLowerInvariant());
        if (formato is not ("csv" or "json") || Conjuntos.FirstOrDefault(c => c.Id == id) is not { } conjunto) return Results.NotFound();
        var filas = id switch
        {
            "acuerdos" => await AcuerdosAsync(db, acuerdos, ct),
            "actas" => await ActasAsync(db, $"{http.Request.Scheme}://{http.Request.Host}", ct),
            "solicitudes" => await SolicitudesAsync(db, parametros, reloj, ct),
            _ => await ClasificacionAsync(db, ct),
        };
        http.Response.Headers.CacheControl = "public, max-age=600";
        if (formato == "json")
        {
            var objetos = filas.Select(f => conjunto.Campos.Zip(f).ToDictionary(x => x.First, x => x.Second));
            return Results.Text(JsonSerializer.Serialize(objetos), "application/json; charset=utf-8");
        }
        return Results.File(Csv(conjunto.Campos, filas), "text/csv; charset=utf-8", $"{id}.csv");
    }

    internal static byte[] Csv(IReadOnlyList<string> campos, IEnumerable<object?[]> filas)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(',', campos)).Append("\r\n");
        foreach (var f in filas) sb.Append(string.Join(',', f.Select(Celda))).Append("\r\n");
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    private static string Celda(object? v)
    {
        var s = v switch
        {
            null => "",
            bool b => b ? "true" : "false",
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateTimeOffset t => t.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
            IFormattable n => n.ToString(null, CultureInfo.InvariantCulture),
            _ => v.ToString() ?? "",
        };
        // Neutraliza fórmulas al abrir el CSV en una hoja de cálculo (inyección CSV).
        if (s.Length > 0 && "=+-@\t\r".Contains(s[0]) && v is string) s = "'" + s;
        return s.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
    }

    private static async Task<List<object?[]>> AcuerdosAsync(SgdiDbContext db, ServicioAcuerdos servicio, CancellationToken ct)
    {
        var hoy = await servicio.HoyAsync(ct);
        var datos = await (from a in PortalAcuerdosApi.Base(db)
                           join s in db.SesionesOrgano on a.SesionId equals s.Id
                           join o in db.OrganosColegiados on a.OrganoId equals o.Id
                           orderby s.Fecha descending, a.Numero
                           select new { a.Numero, organo = o.Nombre, sesion = s.Numero, s.Fecha, a.Articulo, a.Titulo, a.Tipo, a.Estado, a.Avance, a.VenceEn, a.CumplidoEn })
            .Take(20000).ToListAsync(ct);
        return datos.Select(a => new object?[] { a.Numero, a.organo, a.sesion, a.Fecha, a.Articulo, a.Titulo, a.Tipo.ToString(),
            PortalAcuerdosApi.EstadoPublico(a.Estado, a.Tipo, ReglasAcuerdo.Atrasado(a.Estado, a.VenceEn, hoy)), a.Avance, a.VenceEn, a.CumplidoEn }).ToList();
    }

    private static async Task<List<object?[]>> ActasAsync(SgdiDbContext db, string raiz, CancellationToken ct)
    {
        var datos = await (from s in PortalAcuerdosApi.ActasPublicadas(db)
                           join o in db.OrganosColegiados on s.OrganoId equals o.Id
                           orderby s.Fecha descending
                           select new { s.Id, organo = o.Nombre, s.Numero, s.Tipo, s.Fecha, s.ActaPublicadaEn, s.EstadoActa }).Take(5000).ToListAsync(ct);
        return datos.Select(s => new object?[] { s.organo, s.Numero, s.Tipo.ToString(), s.Fecha, s.ActaPublicadaEn,
            s.EstadoActa is EstadoActaSesion.Firmada or EstadoActaSesion.Asentada, $"{raiz}/api/publico/acuerdos/actas/{s.Id}/pdf" }).ToList();
    }

    private static async Task<List<object?[]>> SolicitudesAsync(SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var anio = (await SolicitudesApi.HoyAsync(parametros, reloj, ct)).Year;
        var filas = new List<object?[]>();
        for (var y = anio; y > anio - 5; y--)
        {
            var e = await SolicitudesApi.EstadisticaAsync(db, y, ct);
            foreach (var t in e.PorTipo)
                filas.Add([y, t.Tipo, t.Recibidas, t.Atendidas, t.Rechazadas, t.Desistidas, t.Abiertas, t.EnPlazo, t.FueraDePlazo, t.Prorrogas, t.Prevenciones, t.PromedioDiasHabiles]);
        }
        return filas;
    }

    private static async Task<List<object?[]>> ClasificacionAsync(SgdiDbContext db, CancellationToken ct)
    {
        var nodos = await db.Clasificacion.AsNoTracking().Where(n => n.Activo).OrderBy(n => n.Codigo)
            .Select(n => new { n.Id, n.Codigo, n.Nombre, n.Tipo, n.PadreId, n.PlazoGestionAnios, n.PlazoCentralAnios, n.Disposicion, n.DeclaratoriaValor }).ToListAsync(ct);
        var codigos = nodos.ToDictionary(n => n.Id, n => n.Codigo);
        return nodos.Select(n => new object?[] { n.Codigo, n.Nombre, n.Tipo.ToString(), n.PadreId is { } p ? codigos.GetValueOrDefault(p) : null,
            n.Tipo == TipoNodoClasificacion.Seccion ? null : n.PlazoGestionAnios, n.Tipo == TipoNodoClasificacion.Seccion ? null : n.PlazoCentralAnios,
            n.Tipo == TipoNodoClasificacion.Seccion ? null : n.Disposicion.ToString(), n.DeclaratoriaValor }).ToList();
    }
}
