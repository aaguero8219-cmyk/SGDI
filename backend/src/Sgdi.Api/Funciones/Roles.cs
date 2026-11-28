using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record PermisoDto(string Codigo, string Modulo, string Nombre, string? Descripcion, bool Critico);
public sealed record RolDto(Guid Id, string Codigo, string Nombre, string? Descripcion, bool DelSistema, bool Activo, int Usuarios, IReadOnlyList<string> Permisos);
public sealed record SolicitudRol(
    [Required, MaxLength(60), RegularExpression("^[a-z0-9_]{3,60}$", ErrorMessage = "Use minúsculas, números y guion bajo.")] string Codigo,
    [Required, MaxLength(120)] string Nombre, [MaxLength(500)] string? Descripcion, bool Activo = true);

public static class Roles
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/permisos", async (SgdiDbContext db, CancellationToken ct) =>
                Results.Ok(await db.Permisos.AsNoTracking().OrderBy(p => p.Modulo).ThenBy(p => p.Codigo)
                    .Select(p => new PermisoDto(p.Codigo, p.Modulo, p.Nombre, p.Descripcion, p.Critico)).ToListAsync(ct)))
            .WithTags("Roles y permisos").RequierePermiso(Permisos.RolesVer);

        var g = app.MapGroup("/api/roles").WithTags("Roles y permisos");
        g.MapGet("/", Listar).RequierePermiso(Permisos.RolesVer);
        g.MapGet("/{id:guid}", Obtener).RequierePermiso(Permisos.RolesVer);
        g.MapPost("/", Crear).RequierePermiso(Permisos.RolesGestionar);
        g.MapPut("/{id:guid}", Editar).RequierePermiso(Permisos.RolesGestionar);
        g.MapDelete("/{id:guid}", Eliminar).RequierePermiso(Permisos.RolesGestionar);
        g.MapPut("/{id:guid}/permisos", AsignarPermisos).RequierePermiso(Permisos.RolesGestionar);
    }

    private static IQueryable<RolDto> Proyectar(IQueryable<Rol> q, SgdiDbContext db) => q.Select(r => new RolDto(
        r.Id, r.Codigo, r.Nombre, r.Descripcion, r.DelSistema, r.Activo,
        db.UsuariosRoles.Count(ur => ur.RolId == r.Id),
        r.Permisos.OrderBy(p => p.PermisoCodigo).Select(p => p.PermisoCodigo).ToList()));

    private static async Task<IResult> Listar(SgdiDbContext db, CancellationToken ct)
        => Results.Ok(await Proyectar(db.Roles.AsNoTracking().OrderByDescending(r => r.DelSistema).ThenBy(r => r.Nombre), db).ToListAsync(ct));

    private static async Task<IResult> Obtener(Guid id, SgdiDbContext db, CancellationToken ct)
        => await Proyectar(db.Roles.AsNoTracking().Where(r => r.Id == id), db).FirstOrDefaultAsync(ct) is { } r ? Results.Ok(r) : Respuestas.NoEncontrado("El rol");

    private static async Task<IResult> Crear(SolicitudRol s, SgdiDbContext db, CancellationToken ct)
    {
        if (await db.Roles.AnyAsync(r => r.Codigo == s.Codigo, ct)) return Respuestas.Validacion("codigo", "Ya existe un rol con ese código.");
        var rol = new Rol { Codigo = s.Codigo, Nombre = s.Nombre.Trim(), Descripcion = s.Descripcion?.Trim(), Activo = s.Activo };
        db.Roles.Add(rol);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/roles/{rol.Id}", new { rol.Id });
    }

    private static async Task<IResult> Editar(Guid id, SolicitudRol s, SgdiDbContext db, ServicioPermisos permisos, CancellationToken ct)
    {
        var rol = await db.Roles.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (rol is null) return Respuestas.NoEncontrado("El rol");
        if (rol.DelSistema && rol.Codigo != s.Codigo) return Respuestas.Validacion("codigo", "El código de un rol del sistema no se puede cambiar.");
        if (rol.Codigo == "administrador" && !s.Activo) return Respuestas.Error("El rol administrador no se puede desactivar.", 409);
        if (await db.Roles.AnyAsync(r => r.Codigo == s.Codigo && r.Id != id, ct)) return Respuestas.Validacion("codigo", "Ya existe un rol con ese código.");
        var cambioEstado = rol.Activo != s.Activo;
        rol.Codigo = s.Codigo; rol.Nombre = s.Nombre.Trim(); rol.Descripcion = s.Descripcion?.Trim(); rol.Activo = s.Activo;
        await db.SaveChangesAsync(ct);
        if (cambioEstado) await permisos.InvalidarRolAsync(db, id, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Eliminar(Guid id, SgdiDbContext db, CancellationToken ct)
    {
        var rol = await db.Roles.Include(r => r.Permisos).FirstOrDefaultAsync(r => r.Id == id, ct);
        if (rol is null) return Respuestas.NoEncontrado("El rol");
        if (rol.DelSistema) return Respuestas.Error("Los roles del sistema no se pueden eliminar; puede desactivarlos.", 409);
        if (await db.UsuariosRoles.AnyAsync(ur => ur.RolId == id, ct)) return Respuestas.Error("El rol tiene usuarios asignados. Quíteselo primero.", 409);
        db.Roles.Remove(rol);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> AsignarPermisos(Guid id, IReadOnlyList<string> codigos, HttpContext http, SgdiDbContext db, ServicioPermisos permisos, CancellationToken ct)
    {
        var rol = await db.Roles.Include(r => r.Permisos).FirstOrDefaultAsync(r => r.Id == id, ct);
        if (rol is null) return Respuestas.NoEncontrado("El rol");
        if (rol.Codigo == "administrador") return Respuestas.Error("El rol administrador siempre tiene todos los permisos.", 409);
        // Segregación de funciones: no se editan los permisos de un rol que uno mismo tiene.
        var actor = http.User.IdObligatorio();
        if (await db.UsuariosRoles.AnyAsync(ur => ur.RolId == id && ur.UsuarioId == actor, ct))
            return Respuestas.Error("No puede modificar los permisos de un rol que usted tiene asignado.", 403);
        var validos = await db.Permisos.Select(p => p.Codigo).ToListAsync(ct);
        var invalidos = codigos.Except(validos).ToList();
        if (invalidos.Count > 0) return Respuestas.Validacion("permisos", $"Permisos inexistentes: {string.Join(", ", invalidos)}");

        var deseados = codigos.Distinct().ToHashSet();
        foreach (var quitar in rol.Permisos.Where(p => !deseados.Contains(p.PermisoCodigo)).ToList()) rol.Permisos.Remove(quitar);
        foreach (var c in deseados.Where(c => rol.Permisos.All(p => p.PermisoCodigo != c))) rol.Permisos.Add(new RolPermiso { RolId = id, PermisoCodigo = c });
        await db.SaveChangesAsync(ct);
        await permisos.InvalidarRolAsync(db, id, ct);
        return Results.NoContent();
    }
}
