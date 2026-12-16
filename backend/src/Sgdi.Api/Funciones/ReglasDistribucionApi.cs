using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;

namespace Sgdi.Api.Funciones;

public sealed record ReglaDistribucionDto(Guid Id, string Nombre, string? RemitenteContiene, string? AsuntoContiene, string? TipoDocumental, Guid UnidadId,
    string Unidad, TipoDistribucion Tipo, int? PlazoDias, string? Instruccion, int Orden, bool Activa);
public sealed record SolicitudReglaDistribucion([Required, MaxLength(150)] string Nombre, [MaxLength(200)] string? RemitenteContiene, [MaxLength(200)] string? AsuntoContiene,
    [MaxLength(50)] string? TipoDocumental, Guid UnidadId, TipoDistribucion Tipo, [Range(1, 365)] int? PlazoDias, [MaxLength(1000)] string? Instruccion,
    [Range(0, 999)] int Orden, bool Activa = true);
/// <summary>Destino sugerido por una regla para un documento.</summary>
public sealed record DestinoSugerido(Guid ReglaId, string Regla, Guid UnidadId, string Unidad, TipoDistribucion Tipo, int? PlazoDias, string? Instruccion);

/// <summary>
/// Reglas de distribución automática. Las mantiene administración funcional o recepción; al distribuir un documento se
/// sugieren los destinos de las reglas que cumple (quien distribuye puede cambiarlos).
/// </summary>
public static class ReglasDistribucion
{
    public const int Maximo = 100;

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/reglas-distribucion").WithTags("Recepción y distribución")
            .RequiereAlgunPermiso(Permisos.ParametrosGestionar, Permisos.RecepcionGestionar);
        g.MapGet("/", Listar);
        g.MapPost("/", Crear);
        g.MapPut("/{id:guid}", Actualizar);
        g.MapDelete("/{id:guid}", Borrar);
        // Al registrar correspondencia (el documento aún no existe) y para probar las reglas.
        app.MapPost("/api/reglas-distribucion/probar", Probar).WithTags("Recepción y distribución")
            .RequiereAlgunPermiso(Permisos.ParametrosGestionar, Permisos.RecepcionGestionar, Permisos.DocumentosCrear);
        app.MapGet("/api/documentos/{id:guid}/distribuciones/sugeridas", Sugeridas).WithTags("Recepción y distribución")
            .RequiereAlgunPermiso(Permisos.RecepcionGestionar, Permisos.DocumentosCrear);
    }

    private static IQueryable<ReglaDistribucionDto> Dtos(SgdiDbContext db) => db.ReglasDistribucion.AsNoTracking().OrderBy(r => r.Orden).ThenBy(r => r.Nombre)
        .Select(r => new ReglaDistribucionDto(r.Id, r.Nombre, r.RemitenteContiene, r.AsuntoContiene, r.TipoDocumental, r.UnidadId, r.Unidad!.Nombre, r.Tipo,
            r.PlazoDias, r.Instruccion, r.Orden, r.Activa));

    private static async Task<IResult> Listar(SgdiDbContext db, CancellationToken ct) => Results.Ok(await Dtos(db).ToListAsync(ct));

    private static string? Limpio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static async Task<IResult?> ValidarAsync(SolicitudReglaDistribucion s, SgdiDbContext db, CancellationToken ct)
    {
        if (Limpio(s.Nombre) is null) return Respuestas.Validacion("nombre", "Póngale un nombre a la regla.");
        if (Limpio(s.RemitenteContiene) is null && Limpio(s.AsuntoContiene) is null && Limpio(s.TipoDocumental) is null)
            return Respuestas.Validacion("remitenteContiene", "Indique al menos una condición: remitente, asunto o tipo documental.");
        if (!await db.Unidades.AnyAsync(u => u.Id == s.UnidadId && u.Activa, ct)) return Respuestas.Validacion("unidadId", "Elija una unidad activa.");
        if (Limpio(s.TipoDocumental) is { } t && !await db.Catalogos.AnyAsync(e => e.Catalogo == "tipo_documental" && e.Codigo == t, ct))
            return Respuestas.Validacion("tipoDocumental", "El tipo documental no existe.");
        return null;
    }

    private static void Copiar(SolicitudReglaDistribucion s, ReglaDistribucion r)
    {
        r.Nombre = s.Nombre.Trim(); r.RemitenteContiene = Limpio(s.RemitenteContiene); r.AsuntoContiene = Limpio(s.AsuntoContiene);
        r.TipoDocumental = Limpio(s.TipoDocumental); r.UnidadId = s.UnidadId; r.Tipo = s.Tipo;
        r.PlazoDias = s.Tipo == TipoDistribucion.Tramite ? s.PlazoDias : null; r.Instruccion = Limpio(s.Instruccion); r.Orden = s.Orden; r.Activa = s.Activa;
    }

    private static async Task<IResult> Crear(SolicitudReglaDistribucion s, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (await ValidarAsync(s, db, ct) is { } error) return error;
        if (await db.ReglasDistribucion.CountAsync(ct) >= Maximo) return Respuestas.Error($"Puede haber hasta {Maximo} reglas.", 409);
        var r = new ReglaDistribucion { Nombre = s.Nombre, CreadoEn = reloj.GetUtcNow() };
        Copiar(s, r);
        db.ReglasDistribucion.Add(r);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "regla_distribucion.creada", Descripcion: $"Regla de distribución «{r.Nombre}».",
            EntidadTipo: "ReglaDistribucion", EntidadId: r.Id.ToString()), ct);
        return Results.Ok(await Dtos(db).FirstAsync(x => x.Id == r.Id, ct));
    }

    private static async Task<IResult> Actualizar(Guid id, SolicitudReglaDistribucion s, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var r = await db.ReglasDistribucion.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) return Respuestas.NoEncontrado("La regla");
        if (await ValidarAsync(s, db, ct) is { } error) return error;
        Copiar(s, r);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "regla_distribucion.actualizada", Descripcion: $"Regla de distribución «{r.Nombre}»{(r.Activa ? "" : " (inactiva)")}.",
            EntidadTipo: "ReglaDistribucion", EntidadId: r.Id.ToString()), ct);
        return Results.Ok(await Dtos(db).FirstAsync(x => x.Id == r.Id, ct));
    }

    private static async Task<IResult> Borrar(Guid id, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var r = await db.ReglasDistribucion.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) return Respuestas.NoEncontrado("La regla");
        db.ReglasDistribucion.Remove(r);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "regla_distribucion.borrada", Descripcion: $"Se borró la regla de distribución «{r.Nombre}».",
            EntidadTipo: "ReglaDistribucion", EntidadId: r.Id.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>Destinos que sugieren las reglas activas para un remitente, asunto y tipo documental (una sugerencia por unidad, la de menor orden).</summary>
    public static async Task<List<DestinoSugerido>> SugerirAsync(SgdiDbContext db, string? remitente, string? asunto, string? tipoDocumental, CancellationToken ct)
    {
        var reglas = await db.ReglasDistribucion.AsNoTracking().Include(r => r.Unidad).Where(r => r.Activa && r.Unidad!.Activa)
            .OrderBy(r => r.Orden).ThenBy(r => r.Nombre).ToListAsync(ct);
        return reglas.Where(r => r.Cumple(remitente, asunto, tipoDocumental)).DistinctBy(r => r.UnidadId)
            .Select(r => new DestinoSugerido(r.Id, r.Nombre, r.UnidadId, r.Unidad!.Nombre, r.Tipo, r.PlazoDias, r.Instruccion)).ToList();
    }

    public sealed record PruebaRegla([MaxLength(300)] string? Remitente, [MaxLength(500)] string? Asunto, [MaxLength(50)] string? TipoDocumental);

    private static async Task<IResult> Probar(PruebaRegla s, SgdiDbContext db, CancellationToken ct)
        => Results.Ok(await SugerirAsync(db, s.Remitente, s.Asunto, s.TipoDocumental, ct));

    private static async Task<IResult> Sugeridas(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var d = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(x => x.Id == id)
            .Select(x => new { x.Remitente, x.Asunto, x.Titulo, x.TipoDocumental }).FirstOrDefaultAsync(ct);
        if (d is null) return Respuestas.NoEncontrado("El documento");
        return Results.Ok(await SugerirAsync(db, d.Remitente, d.Asunto ?? d.Titulo, d.TipoDocumental, ct));
    }
}
