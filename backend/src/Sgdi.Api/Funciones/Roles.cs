using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record PermisoDto(string Codigo, string Modulo, string Nombre, string? Descripcion, bool Critico);
public sealed record RolDto(Guid Id, string Codigo, string Nombre, string? Descripcion, bool DelSistema, bool Activo, int Usuarios, IReadOnlyList<string> Permisos,
    string? Categoria = null, string Riesgo = "bajo", IReadOnlyList<string>? Conflictos = null);
public sealed record ReglaSodDto(string Codigo, string Nombre, string Riesgo, IReadOnlyList<string> FuncionA, IReadOnlyList<string> FuncionB, bool Critica, string Norma);
public sealed record ConflictoUsuarioDto(Guid UsuarioId, string Usuario, string NombreCompleto, string Regla, string Nombre, bool Critica,
    IReadOnlyList<string> Roles, string? Justificacion, DateTimeOffset? VigenteHasta, bool Justificado);
public sealed record EmergenciaDto(Guid UsuarioId, string Usuario, string NombreCompleto, DateTimeOffset? VigenteHasta, string? Justificacion, DateTimeOffset AsignadoEn);
public sealed record InformeSegregacionDto(IReadOnlyList<ReglaSodDto> Reglas, IReadOnlyList<ConflictoUsuarioDto> Conflictos,
    IReadOnlyList<RolDto> RolesConConflicto, IReadOnlyList<EmergenciaDto> Emergencias);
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
        g.MapGet("/segregacion", Informe).RequierePermiso(Permisos.RolesVer);
    }

    private static IQueryable<RolDto> Proyectar(IQueryable<Rol> q, SgdiDbContext db) => q.Select(r => new RolDto(
        r.Id, r.Codigo, r.Nombre, r.Descripcion, r.DelSistema, r.Activo,
        db.UsuariosRoles.Count(ur => ur.RolId == r.Id),
        r.Permisos.OrderBy(p => p.PermisoCodigo).Select(p => p.PermisoCodigo).ToList(), r.Categoria, "bajo", null));

    /// <summary>Completa el nivel de riesgo (por permisos críticos) y las reglas SoD que el propio rol incumple.</summary>
    private static async Task<List<RolDto>> Completar(List<RolDto> roles, SgdiDbContext db, CancellationToken ct)
    {
        var criticos = (await db.Permisos.Where(p => p.Critico).Select(p => p.Codigo).ToListAsync(ct)).ToHashSet();
        return roles.Select(r =>
        {
            var conflictos = r.Codigo == RolesSistema.AccesoEmergencia ? [] : Segregacion.Conflictos(r.Permisos).Select(c => c.Regla.Codigo).ToList();
            var n = r.Permisos.Count(criticos.Contains);
            var riesgo = r.Codigo == RolesSistema.AccesoEmergencia || conflictos.Count > 0 || n >= 6 ? "alto" : n >= 2 ? "medio" : "bajo";
            return r with { Riesgo = riesgo, Conflictos = conflictos };
        }).ToList();
    }

    private static async Task<IResult> Listar(SgdiDbContext db, CancellationToken ct)
        => Results.Ok(await Completar(await Proyectar(db.Roles.AsNoTracking().OrderByDescending(r => r.DelSistema).ThenBy(r => r.Nombre), db).ToListAsync(ct), db, ct));

    private static async Task<IResult> Obtener(Guid id, SgdiDbContext db, CancellationToken ct)
        => (await Completar(await Proyectar(db.Roles.AsNoTracking().Where(r => r.Id == id), db).ToListAsync(ct), db, ct)).FirstOrDefault() is { } r
            ? Results.Ok(r) : Respuestas.NoEncontrado("El rol");

    /// <summary>
    /// Informe de segregación de funciones: reglas vigentes, personas que reúnen funciones incompatibles (con o sin
    /// justificación), roles que por sí solos las reúnen y accesos de emergencia otorgados.
    /// </summary>
    private static async Task<IResult> Informe(SgdiDbContext db, CancellationToken ct)
    {
        var ahora = DateTimeOffset.UtcNow;
        var asignaciones = (await db.UsuariosRoles.AsNoTracking()
            .Where(ur => ur.Rol!.Activo && ur.Usuario!.Activo)
            .Select(ur => new { ur.UsuarioId, ur.Usuario!.NombreUsuario, ur.Usuario.NombreCompleto, ur.Rol!.Codigo, RolNombre = ur.Rol.Nombre,
                ur.Justificacion, ur.VigenteHasta, ur.AsignadoEn, Permisos = ur.Rol.Permisos.Select(p => p.PermisoCodigo).ToList() })
            .ToListAsync(ct)).Where(a => a.VigenteHasta is null || a.VigenteHasta > ahora).ToList();
        var conflictos = new List<ConflictoUsuarioDto>();
        foreach (var g in asignaciones.Where(a => a.Codigo != RolesSistema.AccesoEmergencia).GroupBy(a => a.UsuarioId))
        {
            var lista = g.ToList();
            foreach (var c in Segregacion.Conflictos(lista.SelectMany(a => a.Permisos).ToHashSet()))
            {
                var involucrados = lista.Where(a => a.Permisos.Any(p => c.LadoA.Contains(p) || c.LadoB.Contains(p))).ToList();
                var justificada = involucrados.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a.Justificacion));
                conflictos.Add(new ConflictoUsuarioDto(g.Key, lista[0].NombreUsuario, lista[0].NombreCompleto, c.Regla.Codigo, c.Regla.Nombre, c.Regla.Critica,
                    involucrados.Select(a => a.RolNombre).Distinct().ToList(), justificada?.Justificacion,
                    involucrados.Where(a => a.VigenteHasta != null).Min(a => a.VigenteHasta), justificada is not null));
            }
        }
        var roles = await Completar(await Proyectar(db.Roles.AsNoTracking().Where(r => r.Activo), db).ToListAsync(ct), db, ct);
        var emergencias = asignaciones.Where(a => a.Codigo == RolesSistema.AccesoEmergencia)
            .Select(a => new EmergenciaDto(a.UsuarioId, a.NombreUsuario, a.NombreCompleto, a.VigenteHasta, a.Justificacion, a.AsignadoEn)).ToList();
        return Results.Ok(new InformeSegregacionDto(
            Segregacion.Reglas.Select(r => new ReglaSodDto(r.Codigo, r.Nombre, r.Riesgo, r.FuncionA, r.FuncionB, r.Critica, r.Norma)).ToList(),
            conflictos.OrderByDescending(c => c.Critica).ThenBy(c => c.Justificado).ThenBy(c => c.NombreCompleto).ToList(),
            roles.Where(r => r.Conflictos is { Count: > 0 }).ToList(), emergencias));
    }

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
        if (rol.Codigo == RolesSistema.Seguridad && !s.Activo) return Respuestas.Error("El rol Oficial de seguridad no se puede desactivar: sin él nadie podría administrar las cuentas.", 409);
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
        if (rol.Codigo == RolesSistema.AccesoEmergencia) return Respuestas.Error("El acceso de emergencia siempre tiene todos los permisos.", 409);
        // Segregación de funciones: no se editan los permisos de un rol que uno mismo tiene.
        var actor = http.User.IdObligatorio();
        if (await db.UsuariosRoles.AnyAsync(ur => ur.RolId == id && ur.UsuarioId == actor, ct))
            return Respuestas.Error("No puede modificar los permisos de un rol que usted tiene asignado.", 403);
        var validos = await db.Permisos.Select(p => p.Codigo).ToListAsync(ct);
        var invalidos = codigos.Except(validos).ToList();
        if (invalidos.Count > 0) return Respuestas.Validacion("permisos", $"Permisos inexistentes: {string.Join(", ", invalidos)}");

        var deseados = codigos.Distinct().ToHashSet();
        // Un rol no puede reunir por sí mismo funciones críticamente incompatibles (p. ej. proponer y aprobar la disposición).
        if (Segregacion.Conflictos(deseados).FirstOrDefault(c => c.Regla.Critica) is { } critico)
            return Respuestas.Validacion("permisos", $"{critico.Regla.Codigo} · {critico.Regla.Nombre}: {critico.Regla.Riesgo} Estas funciones deben quedar en roles distintos.");
        foreach (var quitar in rol.Permisos.Where(p => !deseados.Contains(p.PermisoCodigo)).ToList()) rol.Permisos.Remove(quitar);
        foreach (var c in deseados.Where(c => rol.Permisos.All(p => p.PermisoCodigo != c))) rol.Permisos.Add(new RolPermiso { RolId = id, PermisoCodigo = c });
        await db.SaveChangesAsync(ct);
        await permisos.InvalidarRolAsync(db, id, ct);
        return Results.NoContent();
    }
}
