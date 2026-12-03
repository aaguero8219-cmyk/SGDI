using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Api.Funciones;

public sealed record NodoDto(Guid Id, string Codigo, string Nombre, string? Descripcion, TipoNodoClasificacion Tipo, Guid? PadreId, Guid? UnidadId, string? Unidad,
    int PlazoGestionAnios, int PlazoCentralAnios, DisposicionFinal Disposicion, string NivelAccesoSugerido, string? Justificacion, int Orden, bool Activo, int Expedientes,
    IReadOnlyList<string>? Productores = null, DatosPersonales DatosPersonales = DatosPersonales.Ninguno, bool DeclaratoriaValor = false, string? DeclaratoriaNumero = null,
    DateOnly? DeclaratoriaFecha = null, string? DeclaratoriaObservacion = null, string? EventoRetencion = null);
public sealed record SolicitudNodo([Required, MaxLength(60), RegularExpression(@"^[A-Za-z0-9][A-Za-z0-9._-]*$")] string Codigo, [Required, MaxLength(200)] string Nombre,
    [MaxLength(1000)] string? Descripcion, TipoNodoClasificacion Tipo, Guid? PadreId, Guid? UnidadId, [Range(0, 100)] int PlazoGestionAnios, [Range(0, 100)] int PlazoCentralAnios,
    DisposicionFinal Disposicion, [Required, MaxLength(10)] string NivelAccesoSugerido, [MaxLength(1000)] string? Justificacion, int Orden,
    DatosPersonales DatosPersonales = DatosPersonales.Ninguno, [MaxLength(120)] string? EventoRetencion = null);
public sealed record OpcionSerie(string Codigo, string Nombre, TipoNodoClasificacion Tipo, string Ruta, string NivelAccesoSugerido);

public static class Clasificacion
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/clasificacion").WithTags("Cuadro de clasificación");
        g.MapGet("/", Listar).RequierePermiso(Permisos.ExpedientesVer);
        g.MapGet("/series", Series).RequierePermiso(Permisos.ExpedientesVer);
        g.MapGet("/exportar", Exportar).RequierePermiso(Permisos.ExpedientesVer);
        g.MapPost("/", Crear).RequierePermiso(Permisos.ClasificacionGestionar);
        g.MapPut("/{id:guid}", Editar).RequierePermiso(Permisos.ClasificacionGestionar);
        g.MapPost("/{id:guid}/activar", (Guid id, SgdiDbContext db, CancellationToken ct) => Activar(id, true, db, ct)).RequierePermiso(Permisos.ClasificacionGestionar);
        g.MapPost("/{id:guid}/desactivar", (Guid id, SgdiDbContext db, CancellationToken ct) => Activar(id, false, db, ct)).RequierePermiso(Permisos.ClasificacionGestionar);
    }

    private static async Task<IResult> Listar(SgdiDbContext db, CancellationToken ct)
    {
        var usos = await db.Expedientes.AsNoTracking().Where(e => e.Serie != null).GroupBy(e => e.Serie!)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var nodos = await db.Clasificacion.AsNoTracking().OrderBy(n => n.Orden).ThenBy(n => n.Codigo)
            .Select(n => new { n, Unidad = n.Unidad != null ? n.Unidad.Nombre : null }).ToListAsync(ct);
        // Áreas y procesos que producen cada serie (estructura archivística).
        var productores = (await db.SeriesProductores.AsNoTracking().Select(s => new { s.SerieId, s.Nodo!.Codigo, s.Nodo.Nombre }).ToListAsync(ct))
            .GroupBy(s => s.SerieId).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => $"{x.Codigo} · {x.Nombre}").Order().ToList());
        return Results.Ok(nodos.Select(x => Dto(x.n, x.Unidad, usos.GetValueOrDefault(x.n.Codigo)) with { Productores = productores.GetValueOrDefault(x.n.Id) }));
    }

    private static NodoDto Dto(NodoClasificacion n, string? unidad, int usos) => new(n.Id, n.Codigo, n.Nombre, n.Descripcion, n.Tipo, n.PadreId, n.UnidadId, unidad,
        n.PlazoGestionAnios, n.PlazoCentralAnios, n.Disposicion, n.NivelAccesoSugerido, n.Justificacion, n.Orden, n.Activo, usos, null,
        n.DatosPersonales, n.DeclaratoriaValor, n.DeclaratoriaNumero, n.DeclaratoriaFecha, n.DeclaratoriaObservacion, n.EventoRetencion);

    /// <summary>Series y subseries activas para clasificar expedientes, con su ruta (Sección › Serie › Subserie).</summary>
    private static async Task<IResult> Series(SgdiDbContext db, CancellationToken ct)
    {
        var todos = await db.Clasificacion.AsNoTracking().ToDictionaryAsync(n => n.Id, ct);
        string Ruta(NodoClasificacion n)
        {
            var partes = new List<string>();
            for (NodoClasificacion? x = n; x is not null; x = x.PadreId is { } p ? todos.GetValueOrDefault(p) : null) partes.Insert(0, x.Nombre);
            return string.Join(" › ", partes);
        }
        return Results.Ok(todos.Values.Where(n => n.Activo && n.LlevaRetencion).OrderBy(n => n.Codigo, StringComparer.Ordinal)
            .Select(n => new OpcionSerie(n.Codigo, n.Nombre, n.Tipo, Ruta(n), n.NivelAccesoSugerido)));
    }

    /// <summary>Tabla de retención en CSV (UTF-8 con BOM para Excel). La exportación queda en la bitácora.</summary>
    private static async Task<IResult> Exportar(SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var nodos = await db.Clasificacion.AsNoTracking().OrderBy(n => n.Orden)
            .Select(n => new { n, Padre = n.Padre != null ? n.Padre.Codigo : null, Unidad = n.Unidad != null ? n.Unidad.Nombre : null }).ToListAsync(ct);
        var productores = (await db.SeriesProductores.AsNoTracking().Select(s => new { s.SerieId, s.Nodo!.Codigo }).ToListAsync(ct))
            .GroupBy(s => s.SerieId).ToDictionary(g => g.Key, g => string.Join(", ", g.Select(x => x.Codigo).Order()));
        static string C(string? v) => CsvSeguro.Celda(v);
        var sb = new StringBuilder("Código;Nombre;Tipo;Padre;Unidad productora;Años en gestión;Años en central;Disposición final;Nivel sugerido;Justificación;Activo;Productores\r\n");
        foreach (var x in nodos)
            sb.Append(string.Join(';', C(x.n.Codigo), C(x.n.Nombre), x.n.Tipo, C(x.Padre), C(x.Unidad),
                x.n.LlevaRetencion ? x.n.PlazoGestionAnios.ToString() : "", x.n.LlevaRetencion ? x.n.PlazoCentralAnios.ToString() : "",
                x.n.LlevaRetencion ? x.n.Disposicion.ToString() : "", x.n.NivelAccesoSugerido, C(x.n.Justificacion), x.n.Activo ? "Sí" : "No", C(productores.GetValueOrDefault(x.n.Id)))).Append("\r\n");
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "clasificacion.exportacion", Descripcion: $"Exportación de la tabla de retención ({nodos.Count} nodos)."), ct);
        return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv; charset=utf-8", "tabla-retencion.csv");
    }

    private static async Task<IResult?> ValidarAsync(SolicitudNodo s, Guid? id, SgdiDbContext db, CancellationToken ct)
    {
        var codigo = s.Codigo.Trim().ToUpperInvariant();
        if (await db.Clasificacion.AnyAsync(n => n.Codigo == codigo && n.Id != id, ct)) return Respuestas.Validacion("codigo", "Ya existe un nodo con ese código.");
        TipoNodoClasificacion? tipoPadre = null;
        if (s.PadreId is { } pid)
        {
            if (pid == id) return Respuestas.Validacion("padreId", "Un nodo no puede depender de sí mismo.");
            var padre = await db.Clasificacion.AsNoTracking().FirstOrDefaultAsync(n => n.Id == pid, ct);
            if (padre is null) return Respuestas.Validacion("padreId", "El nodo superior no existe.");
            tipoPadre = padre.Tipo;
            // Evita ciclos: el padre no puede ser descendiente del propio nodo.
            if (id is not null)
            {
                var todos = await db.Clasificacion.AsNoTracking().Select(n => new { n.Id, n.PadreId }).ToDictionaryAsync(n => n.Id, n => n.PadreId, ct);
                for (Guid? x = pid; x is not null; x = todos.GetValueOrDefault(x.Value))
                    if (x == id) return Respuestas.Validacion("padreId", "El nodo superior no puede ser un descendiente.");
            }
        }
        if (!Retencion.PadreValido(s.Tipo, tipoPadre))
            return Respuestas.Validacion("padreId", s.Tipo switch
            {
                TipoNodoClasificacion.Seccion => "Una sección solo puede depender de otra sección.",
                TipoNodoClasificacion.Serie => "Una serie debe pertenecer a una sección.",
                _ => "Una subserie debe pertenecer a una serie.",
            });
        if (!await db.Catalogos.AnyAsync(c => c.Catalogo == "nivel_acceso" && c.Codigo == s.NivelAccesoSugerido && c.Activo, ct))
            return Respuestas.Validacion("nivelAccesoSugerido", "Nivel de acceso no válido.");
        if (s.UnidadId is { } uid && !await db.Unidades.AnyAsync(u => u.Id == uid, ct)) return Respuestas.Validacion("unidadId", "La unidad no existe.");
        return null;
    }

    private static void Aplicar(NodoClasificacion n, SolicitudNodo s)
    {
        n.Nombre = s.Nombre.Trim(); n.Descripcion = s.Descripcion?.Trim(); n.Tipo = s.Tipo; n.PadreId = s.PadreId; n.UnidadId = s.UnidadId;
        n.PlazoGestionAnios = s.PlazoGestionAnios; n.PlazoCentralAnios = s.PlazoCentralAnios; n.Disposicion = s.Disposicion;
        n.NivelAccesoSugerido = s.NivelAccesoSugerido; n.Justificacion = s.Justificacion?.Trim(); n.Orden = s.Orden;
        n.DatosPersonales = n.LlevaRetencion ? s.DatosPersonales : DatosPersonales.Ninguno;
        n.EventoRetencion = n.LlevaRetencion && !string.IsNullOrWhiteSpace(s.EventoRetencion) ? s.EventoRetencion.Trim() : null;
    }

    private static async Task<IResult> Crear(SolicitudNodo s, SgdiDbContext db, CancellationToken ct)
    {
        if (await ValidarAsync(s, null, db, ct) is { } error) return error;
        var n = new NodoClasificacion { Codigo = s.Codigo.Trim().ToUpperInvariant(), Nombre = s.Nombre };
        Aplicar(n, s);
        db.Clasificacion.Add(n);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/clasificacion/{n.Id}", new { n.Id, n.Codigo });
    }

    private static async Task<IResult> Editar(Guid id, SolicitudNodo s, SgdiDbContext db, Sgdi.Infraestructura.Parametrizacion.IServicioParametros parametros, CancellationToken ct)
    {
        var n = await db.Clasificacion.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (n is null) return Respuestas.NoEncontrado("El nodo");
        // Con tablas de plazos aprobadas, los plazos y la disposición solo cambian por una propuesta aprobada.
        if (n.LlevaRetencion && (s.PlazoGestionAnios != n.PlazoGestionAnios || s.PlazoCentralAnios != n.PlazoCentralAnios || s.Disposicion != n.Disposicion)
            && await parametros.BooleanoAsync(Sgdi.Infraestructura.Parametrizacion.ClavesParametro.TablasRequierenAprobacion, false, ct))
            return Respuestas.Error("Los plazos y la disposición de una serie se cambian con una propuesta de tabla de plazos que aprueba el comité (Archivo › Tablas de plazos).", 409);
        if (await ValidarAsync(s, id, db, ct) is { } error) return error;
        if (n.DeclaratoriaValor && s.Disposicion != DisposicionFinal.Conservacion)
            return Respuestas.Validacion("disposicion", "La serie tiene declaratoria de valor científico-cultural: su disposición es conservación.");
        var codigo = s.Codigo.Trim().ToUpperInvariant();
        if (codigo != n.Codigo && await db.Expedientes.AnyAsync(e => e.Serie == n.Codigo, ct))
            return Respuestas.Validacion("codigo", "Hay expedientes clasificados con este código; no se puede cambiar.");
        if (s.Tipo != n.Tipo && await db.Clasificacion.AnyAsync(x => x.PadreId == id, ct))
            return Respuestas.Validacion("tipo", "El nodo tiene elementos dependientes; no se puede cambiar su tipo.");
        n.Codigo = codigo;
        Aplicar(n, s);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Activar(Guid id, bool activo, SgdiDbContext db, CancellationToken ct)
    {
        var n = await db.Clasificacion.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (n is null) return Respuestas.NoEncontrado("El nodo");
        if (!activo && await db.Clasificacion.AnyAsync(x => x.PadreId == id && x.Activo, ct))
            return Respuestas.Error("Desactive primero los elementos que dependen de este nodo.", 409);
        n.Activo = activo;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
}
