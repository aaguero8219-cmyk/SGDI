using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record ParametroDto(string Clave, string Grupo, string Nombre, string? Descripcion, TipoParametro Tipo, string? Valor, string? ValorPorDefecto,
    string[]? Opciones, int? Minimo, int? Maximo, bool Editable, bool Publico, DateTimeOffset? ModificadoEn);
public sealed record SolicitudValor([MaxLength(4000)] string? Valor);
public sealed record CatalogoResumen(string Catalogo, int Elementos, int Activos, string Titulo = "", bool Sistema = false);
public sealed record ElementoDto(Guid Id, string Catalogo, string Codigo, string Nombre, string? Descripcion, string? Color, int Orden, bool Activo, int? PlazoDias = null);
public sealed record SolicitudElemento(
    [Required, MaxLength(60), RegularExpression("^[A-Za-z0-9_-]{1,60}$")] string Codigo,
    [Required, MaxLength(160)] string Nombre, [MaxLength(500)] string? Descripcion,
    [RegularExpression("^#[0-9a-fA-F]{6}$")] string? Color, int Orden = 0, bool Activo = true, [Range(1, 365)] int? PlazoDias = null);
public sealed record MenuDto(Guid Id, string Codigo, string Titulo, string Grupo, string Ruta, string Icono, int Orden, string? Permiso, bool Activa, bool EnConstruccion);
public sealed record SolicitudMenu([Required, MaxLength(80)] string Titulo, [Required, MaxLength(80)] string Grupo, [Required, MaxLength(60)] string Icono,
    int Orden, [MaxLength(80)] string? Permiso, bool Activa);
public sealed record UnidadDto(Guid Id, string Codigo, string Nombre, Guid? UnidadPadreId, bool Activa, int Usuarios, int? DiasEscalamiento = null);
public sealed record SolicitudUnidad([Required, MaxLength(30)] string Codigo, [Required, MaxLength(160)] string Nombre, Guid? UnidadPadreId, bool Activa = true,
    [Range(0, 60)] int? DiasEscalamiento = null);

public static class Parametrizacion
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var p = app.MapGroup("/api/parametros").WithTags("Parametrización");
        p.MapGet("/", Parametros).RequierePermiso(Permisos.ParametrosVer);
        p.MapPut("/{clave}", ActualizarParametro).RequierePermiso(Permisos.ParametrosGestionar);
        p.MapPost("/{clave}/restablecer", RestablecerParametro).RequierePermiso(Permisos.ParametrosGestionar);
        p.MapPost("/teams/probar", async (Sgdi.Infraestructura.Notificaciones.AvisosTeams teams, CancellationToken ct) =>
            await teams.EnviarAsync(new("Prueba del canal de avisos", "Si ve este mensaje, SGDI puede publicar en este canal: vencimientos del día y eventos críticos de la bitácora.",
                [("Enviado", DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture))], "/inicio"), ct) is { } error
                ? Results.Problem(error, statusCode: StatusCodes.Status400BadRequest, title: "No se pudo publicar en Teams")
                : Results.NoContent()).RequierePermiso(Permisos.ParametrosGestionar);

        var c = app.MapGroup("/api/catalogos").WithTags("Parametrización");
        c.MapGet("/", Catalogos).RequireAuthorization();
        c.MapGet("/{catalogo}", Elementos).RequireAuthorization();
        c.MapPost("/{catalogo}", CrearElemento).RequierePermiso(Permisos.CatalogosGestionar);
        c.MapPut("/{catalogo}/{id:guid}", EditarElemento).RequierePermiso(Permisos.CatalogosGestionar);
        c.MapDelete("/{catalogo}/{id:guid}", EliminarElemento).RequierePermiso(Permisos.CatalogosGestionar);

        var m = app.MapGroup("/api/menu").WithTags("Parametrización");
        m.MapGet("/", MenuCompleto).RequierePermiso(Permisos.MenuGestionar);
        m.MapPut("/{id:guid}", EditarMenu).RequierePermiso(Permisos.MenuGestionar);

        var u = app.MapGroup("/api/unidades").WithTags("Parametrización");
        u.MapGet("/", Unidades).RequireAuthorization();
        u.MapPost("/", CrearUnidad).RequierePermiso(Permisos.UnidadesGestionar);
        u.MapPut("/{id:guid}", EditarUnidad).RequierePermiso(Permisos.UnidadesGestionar);
    }

    private static ParametroDto Dto(Parametro p) => new(p.Clave, p.Grupo, p.Nombre, p.Descripcion, p.Tipo, p.Valor, p.ValorPorDefecto,
        p.Opciones?.Split('|'), p.Minimo, p.Maximo, p.Editable, p.Publico, p.ModificadoEn);

    private static readonly string[] OrdenGrupos = ["General", "Apariencia", "Seguridad", "Sesiones", "Bitácora", "Interfaz"];

    private static async Task<IResult> Parametros(SgdiDbContext db, CancellationToken ct)
    {
        var lista = await db.Parametros.AsNoTracking().ToListAsync(ct);
        return Results.Ok(lista.OrderBy(p => Array.IndexOf(OrdenGrupos, p.Grupo) is var i && i < 0 ? 99 : i).ThenBy(p => p.Grupo).ThenBy(p => p.Orden).Select(Dto));
    }

    private static async Task<IResult> ActualizarParametro(string clave, SolicitudValor s, SgdiDbContext db, IServicioParametros servicio, CancellationToken ct)
    {
        var p = await db.Parametros.FirstOrDefaultAsync(x => x.Clave == clave, ct);
        if (p is null) return Respuestas.NoEncontrado("El parámetro");
        if (!p.Editable) return Respuestas.Error("Este parámetro no se puede modificar desde la interfaz.", 409);
        var valor = string.IsNullOrWhiteSpace(s.Valor) ? null : s.Valor.Trim();
        if (ServicioParametros.Validar(p, valor) is { } error) return Respuestas.Validacion("valor", error);
        p.Valor = valor;
        await db.SaveChangesAsync(ct);
        servicio.Invalidar();
        return Results.Ok(Dto(p));
    }

    private static async Task<IResult> RestablecerParametro(string clave, SgdiDbContext db, IServicioParametros servicio, CancellationToken ct)
    {
        var p = await db.Parametros.FirstOrDefaultAsync(x => x.Clave == clave, ct);
        if (p is null) return Respuestas.NoEncontrado("El parámetro");
        p.Valor = p.ValorPorDefecto;
        await db.SaveChangesAsync(ct);
        servicio.Invalidar();
        return Results.Ok(Dto(p));
    }

    private static async Task<IResult> Catalogos(SgdiDbContext db, CancellationToken ct)
    {
        var lista = await db.Catalogos.AsNoTracking().GroupBy(c => c.Catalogo)
            .Select(g => new CatalogoResumen(g.Key, g.Count(), g.Count(x => x.Activo), "", false)).ToListAsync(ct);
        return Results.Ok(lista.Select(c => c with { Titulo = CatalogosSistema.Titulo(c.Catalogo), Sistema = CatalogosSistema.EsSistema(c.Catalogo) })
            .OrderBy(c => c.Sistema).ThenBy(c => c.Titulo, StringComparer.CurrentCulture));
    }

    private const string MotivoSistema = "Este catálogo es del sistema: el sistema usa sus códigos para aplicar reglas. Puede cambiar el nombre, la descripción, el color, el orden y si está activo, pero no agregar ni eliminar valores.";

    private static async Task<IResult> Elementos(string catalogo, SgdiDbContext db, CancellationToken ct, bool soloActivos = false)
    {
        var q = db.Catalogos.AsNoTracking().Where(c => c.Catalogo == catalogo);
        if (soloActivos) q = q.Where(c => c.Activo);
        return Results.Ok(await q.OrderBy(c => c.Orden).ThenBy(c => c.Nombre)
            .Select(c => new ElementoDto(c.Id, c.Catalogo, c.Codigo, c.Nombre, c.Descripcion, c.Color, c.Orden, c.Activo, c.PlazoDias)).ToListAsync(ct));
    }

    private static async Task<IResult> CrearElemento(string catalogo, SolicitudElemento s, SgdiDbContext db, CancellationToken ct)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(catalogo, "^[a-z0-9_]{2,60}$")) return Respuestas.Validacion("catalogo", "Nombre de catálogo no válido.");
        if (CatalogosSistema.EsSistema(catalogo)) return Respuestas.Error(MotivoSistema, 409);
        if (await db.Catalogos.AnyAsync(c => c.Catalogo == catalogo && c.Codigo == s.Codigo, ct)) return Respuestas.Validacion("codigo", "Ya existe ese código en el catálogo.");
        var e = new ElementoCatalogo { Catalogo = catalogo, Codigo = s.Codigo, Nombre = s.Nombre.Trim(), Descripcion = s.Descripcion, Color = s.Color, Orden = s.Orden, Activo = s.Activo,
            PlazoDias = catalogo == "tipo_documental" ? s.PlazoDias : null };
        db.Catalogos.Add(e);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/catalogos/{catalogo}/{e.Id}", new { e.Id });
    }

    private static async Task<IResult> EditarElemento(string catalogo, Guid id, SolicitudElemento s, SgdiDbContext db, CancellationToken ct)
    {
        var e = await db.Catalogos.FirstOrDefaultAsync(c => c.Id == id && c.Catalogo == catalogo, ct);
        if (e is null) return Respuestas.NoEncontrado("El elemento");
        if (CatalogosSistema.EsSistema(catalogo) && s.Codigo != e.Codigo) return Respuestas.Validacion("codigo", "El código de un catálogo del sistema no se puede cambiar.");
        if (await db.Catalogos.AnyAsync(c => c.Catalogo == catalogo && c.Codigo == s.Codigo && c.Id != id, ct)) return Respuestas.Validacion("codigo", "Ya existe ese código en el catálogo.");
        e.Codigo = s.Codigo; e.Nombre = s.Nombre.Trim(); e.Descripcion = s.Descripcion; e.Color = s.Color; e.Orden = s.Orden; e.Activo = s.Activo;
        e.PlazoDias = catalogo == "tipo_documental" ? s.PlazoDias : null;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> EliminarElemento(string catalogo, Guid id, SgdiDbContext db, CancellationToken ct)
    {
        var e = await db.Catalogos.FirstOrDefaultAsync(c => c.Id == id && c.Catalogo == catalogo, ct);
        if (e is null) return Respuestas.NoEncontrado("El elemento");
        if (CatalogosSistema.EsSistema(catalogo)) return Respuestas.Error(MotivoSistema, 409);
        db.Catalogos.Remove(e);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> MenuCompleto(SgdiDbContext db, CancellationToken ct)
        => Results.Ok(await db.Menu.AsNoTracking().OrderBy(m => m.Orden)
            .Select(m => new MenuDto(m.Id, m.Codigo, m.Titulo, m.Grupo, m.Ruta, m.Icono, m.Orden, m.Permiso, m.Activa, m.EnConstruccion)).ToListAsync(ct));

    private static async Task<IResult> EditarMenu(Guid id, SolicitudMenu s, SgdiDbContext db, CancellationToken ct)
    {
        var m = await db.Menu.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (m is null) return Respuestas.NoEncontrado("La opción");
        if (s.Permiso is not null && !await db.Permisos.AnyAsync(p => p.Codigo == s.Permiso, ct)) return Respuestas.Validacion("permiso", "El permiso no existe.");
        if (m.Codigo is "inicio" or "perfil" && !s.Activa) return Respuestas.Error("Esta opción no se puede ocultar.", 409);
        m.Titulo = s.Titulo.Trim(); m.Grupo = s.Grupo.Trim(); m.Icono = s.Icono.Trim(); m.Orden = s.Orden; m.Permiso = s.Permiso; m.Activa = s.Activa;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Unidades(SgdiDbContext db, CancellationToken ct)
        => Results.Ok(await db.Unidades.AsNoTracking().OrderBy(u => u.Nombre)
            .Select(u => new UnidadDto(u.Id, u.Codigo, u.Nombre, u.UnidadPadreId, u.Activa, db.Usuarios.Count(x => x.UnidadId == u.Id), u.DiasEscalamiento)).ToListAsync(ct));

    private static async Task<IResult> CrearUnidad(SolicitudUnidad s, SgdiDbContext db, CancellationToken ct)
    {
        var codigo = s.Codigo.Trim().ToUpperInvariant();
        if (await db.Unidades.AnyAsync(u => u.Codigo == codigo, ct)) return Respuestas.Validacion("codigo", "Ya existe una unidad con ese código.");
        var u = new Dominio.Seguridad.Unidad { Codigo = codigo, Nombre = s.Nombre.Trim(), UnidadPadreId = s.UnidadPadreId, Activa = s.Activa, DiasEscalamiento = s.DiasEscalamiento };
        db.Unidades.Add(u);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/unidades/{u.Id}", new { u.Id });
    }

    private static async Task<IResult> EditarUnidad(Guid id, SolicitudUnidad s, SgdiDbContext db, CancellationToken ct)
    {
        var u = await db.Unidades.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (u is null) return Respuestas.NoEncontrado("La unidad");
        var codigo = s.Codigo.Trim().ToUpperInvariant();
        if (await db.Unidades.AnyAsync(x => x.Codigo == codigo && x.Id != id, ct)) return Respuestas.Validacion("codigo", "Ya existe una unidad con ese código.");
        if (s.UnidadPadreId == id) return Respuestas.Validacion("unidadPadreId", "Una unidad no puede depender de sí misma.");
        u.Codigo = codigo; u.Nombre = s.Nombre.Trim(); u.UnidadPadreId = s.UnidadPadreId; u.Activa = s.Activa; u.DiasEscalamiento = s.DiasEscalamiento;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
}
