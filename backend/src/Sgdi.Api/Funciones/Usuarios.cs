using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record AsignacionRol(Guid RolId, DateTimeOffset? VigenteHasta, [property: System.ComponentModel.DataAnnotations.MaxLength(500)] string? Justificacion = null);
public sealed record RolAsignadoDto(Guid RolId, string Codigo, string Nombre, DateTimeOffset? VigenteHasta, string? Justificacion = null);
public sealed record UsuarioListaDto(Guid Id, string NombreUsuario, string NombreCompleto, string Correo, string? Cargo, Guid? UnidadId, string? Unidad,
    bool Activo, bool Bloqueado, bool MfaActivo, DateTimeOffset? UltimoIngreso, IReadOnlyList<RolAsignadoDto> Roles, string? Identificacion = null,
    IReadOnlyList<UnidadAdicionalDto>? UnidadesAdicionales = null);
public sealed record UnidadAdicionalDto(Guid Id, string Nombre);
public sealed record UsuarioDetalleDto(UsuarioListaDto Usuario, bool DebeCambiarContrasena, DateTimeOffset? ContrasenaCambiadaEn, DateTimeOffset CreadoEn,
    DateTimeOffset? ModificadoEn, int SesionesActivas, IReadOnlyList<string> PermisosEfectivos);

public sealed record SolicitudUsuario(
    [Required, MaxLength(80), RegularExpression("^[a-zA-Z0-9._-]{3,80}$", ErrorMessage = "Use de 3 a 80 letras, números, punto, guion o guion bajo.")] string NombreUsuario,
    [Required, MaxLength(160)] string NombreCompleto,
    [Required, EmailAddress, MaxLength(200)] string Correo,
    [MaxLength(120)] string? Cargo,
    Guid? UnidadId,
    IReadOnlyList<AsignacionRol>? Roles,
    [MaxLength(30)] string? Identificacion = null,
    IReadOnlyList<Guid>? UnidadesAdicionales = null);

public sealed record SolicitudEditarUsuario([Required, MaxLength(160)] string NombreCompleto, [Required, EmailAddress, MaxLength(200)] string Correo,
    [MaxLength(120)] string? Cargo, Guid? UnidadId, [MaxLength(30)] string? Identificacion = null, IReadOnlyList<Guid>? UnidadesAdicionales = null);

public sealed record UsuarioCreado(Guid Id, string ContrasenaTemporal);
public sealed record ContrasenaTemporal(string Contrasena);

public static class Usuarios
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/usuarios").WithTags("Usuarios");
        g.MapGet("/", Listar).RequierePermiso(Permisos.UsuariosVer);
        g.MapGet("/{id:guid}", Obtener).RequierePermiso(Permisos.UsuariosVer);
        g.MapPost("/", Crear).RequierePermiso(Permisos.UsuariosGestionar);
        g.MapPut("/{id:guid}", Editar).RequierePermiso(Permisos.UsuariosGestionar);
        g.MapPut("/{id:guid}/roles", AsignarRoles).RequierePermiso(Permisos.UsuariosGestionar);
        g.MapPost("/{id:guid}/activar", (Guid id, HttpContext h, SgdiDbContext db, ServicioPermisos p, IRegistroBitacora b, TimeProvider r, CancellationToken ct) => CambiarEstado(id, true, h, db, p, b, r, ct)).RequierePermiso(Permisos.UsuariosGestionar);
        g.MapPost("/{id:guid}/desactivar", (Guid id, HttpContext h, SgdiDbContext db, ServicioPermisos p, IRegistroBitacora b, TimeProvider r, CancellationToken ct) => CambiarEstado(id, false, h, db, p, b, r, ct)).RequierePermiso(Permisos.UsuariosGestionar);
        g.MapPost("/{id:guid}/restablecer", Restablecer).RequierePermiso(Permisos.UsuariosRestablecer);
        g.MapPost("/{id:guid}/desbloquear", Desbloquear).RequierePermiso(Permisos.UsuariosRestablecer);
        g.MapPost("/{id:guid}/quitar-mfa", QuitarMfa).RequierePermiso(Permisos.UsuariosRestablecer);
        g.MapGet("/{id:guid}/sesiones", Sesiones).RequierePermiso(Permisos.UsuariosVer);
        g.MapPost("/{id:guid}/sesiones/revocar", RevocarSesiones).RequierePermiso(Permisos.SesionesRevocar);
    }

    private static IQueryable<UsuarioListaDto> Proyectar(IQueryable<Usuario> q, DateTimeOffset ahora) => q.Select(u => new UsuarioListaDto(
        u.Id, u.NombreUsuario, u.NombreCompleto, u.Correo, u.Cargo, u.UnidadId, u.Unidad != null ? u.Unidad.Nombre : null,
        u.Activo, u.BloqueadoHasta != null && u.BloqueadoHasta > ahora, u.MfaActivo, u.UltimoIngreso,
        u.Roles.OrderBy(r => r.Rol!.Nombre).Select(r => new RolAsignadoDto(r.RolId, r.Rol!.Codigo, r.Rol.Nombre, r.VigenteHasta, r.Justificacion)).ToList(), u.Identificacion,
        u.UnidadesAdicionales.OrderBy(a => a.Unidad!.Nombre).Select(a => new UnidadAdicionalDto(a.UnidadId, a.Unidad!.Nombre)).ToList()));

    private static async Task<IResult> Listar(SgdiDbContext db, TimeProvider reloj, CancellationToken ct,
        string? texto = null, bool? activo = null, Guid? rolId = null, Guid? unidadId = null, int pagina = 1, int tamano = 25, bool sinIdentificacion = false)
    {
        tamano = Math.Clamp(tamano, 5, 200);
        pagina = Math.Max(1, pagina);
        var q = db.Usuarios.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(texto))
        {
            var t = $"%{texto.Trim()}%";
            q = db.Database.IsNpgsql()
                ? q.Where(u => EF.Functions.ILike(u.NombreCompleto, t) || EF.Functions.ILike(u.NombreUsuario, t) || EF.Functions.ILike(u.Correo, t))
                : q.Where(u => u.NombreCompleto.Contains(texto.Trim(), StringComparison.OrdinalIgnoreCase) || u.NombreUsuario.Contains(texto.Trim(), StringComparison.OrdinalIgnoreCase)
                    || u.Correo.Contains(texto.Trim(), StringComparison.OrdinalIgnoreCase));
        }
        if (activo is not null) q = q.Where(u => u.Activo == activo);
        if (rolId is not null) q = q.Where(u => u.Roles.Any(r => r.RolId == rolId));
        if (unidadId is not null) q = q.Where(u => u.UnidadId == unidadId);
        if (sinIdentificacion) q = q.Where(u => u.Identificacion == null);
        var total = await q.CountAsync(ct);
        var elementos = await Proyectar(q.OrderBy(u => u.NombreCompleto).Skip((pagina - 1) * tamano).Take(tamano), reloj.GetUtcNow()).ToListAsync(ct);
        return Results.Ok(new Pagina<UsuarioListaDto>(elementos, total, pagina, tamano));
    }

    private static async Task<IResult> Obtener(Guid id, SgdiDbContext db, ServicioPermisos permisos, TimeProvider reloj, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var dto = await Proyectar(db.Usuarios.AsNoTracking().Where(u => u.Id == id), ahora).FirstOrDefaultAsync(ct);
        if (dto is null) return Respuestas.NoEncontrado("El usuario");
        var extra = await db.Usuarios.AsNoTracking().Where(u => u.Id == id)
            .Select(u => new { u.DebeCambiarContrasena, u.ContrasenaCambiadaEn, u.CreadoEn, u.ModificadoEn }).FirstAsync(ct);
        var sesiones = await db.Sesiones.CountAsync(s => s.UsuarioId == id && s.RevocadaEn == null && s.ExpiraEn > ahora, ct);
        var estado = await permisos.EstadoAsync(id, ct);
        return Results.Ok(new UsuarioDetalleDto(dto, extra.DebeCambiarContrasena, extra.ContrasenaCambiadaEn, extra.CreadoEn, extra.ModificadoEn, sesiones, estado.Permisos.Order().ToList()));
    }

    private static async Task<IResult> Crear(SolicitudUsuario s, HttpContext http, SgdiDbContext db, ServicioContrasenas contrasenas, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        var nombre = s.NombreUsuario.Trim().ToLowerInvariant();
        var correo = s.Correo.Trim().ToLowerInvariant();
        if (await db.Usuarios.AnyAsync(u => u.NombreUsuario == nombre, ct)) return Respuestas.Validacion("nombreUsuario", "Ya existe un usuario con ese nombre.");
        if (await db.Usuarios.AnyAsync(u => u.Correo == correo, ct)) return Respuestas.Validacion("correo", "Ya existe un usuario con ese correo.");
        var ident = Dominio.FirmaDigital.Identificaciones.Normalizar(s.Identificacion);
        if (ident is not null && await db.Usuarios.AnyAsync(x => x.Identificacion == ident, ct)) return Respuestas.Validacion("identificacion", "Esa identificación ya pertenece a otra cuenta.");
        var temporal = ServicioContrasenas.Temporal();
        var u = new Usuario { NombreUsuario = nombre, NombreCompleto = s.NombreCompleto.Trim(), Correo = correo, Cargo = s.Cargo?.Trim(), UnidadId = s.UnidadId, DebeCambiarContrasena = true, Identificacion = ident };
        u.HashContrasena = contrasenas.Hash(u, temporal);
        var error = await AplicarRolesAsync(db, u, s.Roles ?? [], http.User.IdObligatorio(), reloj.GetUtcNow(), ct)
            ?? await AplicarUnidadesAsync(db, u, s.UnidadesAdicionales, ct);
        if (error is not null) return error;
        db.Usuarios.Add(u);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "usuario.alta", Descripcion: $"Alta de {u.NombreUsuario} con contraseña temporal.",
            EntidadTipo: "Usuario", EntidadId: u.Id.ToString()), ct);
        return Results.Created($"/api/usuarios/{u.Id}", new UsuarioCreado(u.Id, temporal));
    }

    private static async Task<IResult> Editar(Guid id, SolicitudEditarUsuario s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, ConfirmacionReforzada confirmacion, CancellationToken ct)
    {
        var u = await db.Usuarios.Include(x => x.UnidadesAdicionales).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (u is null) return Respuestas.NoEncontrado("El usuario");
        var ident = Dominio.FirmaDigital.Identificaciones.Normalizar(s.Identificacion);
        var cambiaIdent = ident != u.Identificacion;
        if (cambiaIdent)
        {
            // La identificación decide quién ingresa y firma con certificado: nadie cambia la suya.
            if (id == http.User.IdObligatorio()) return Respuestas.Error("No puede cambiar su propia identificación. Pídalo a otra persona administradora.", 403);
            if (ident is not null && await db.Usuarios.AnyAsync(x => x.Identificacion == ident && x.Id != id, ct)) return Respuestas.Validacion("identificacion", "Esa identificación ya pertenece a otra cuenta.");
            if (await confirmacion.RequerirAsync(http, "usuario.editar", new { id, s }, $"cambiar la identificación de {u.NombreUsuario}", ct) is { } pendiente) return pendiente;
        }
        var correo = s.Correo.Trim().ToLowerInvariant();
        if (await db.Usuarios.AnyAsync(x => x.Correo == correo && x.Id != id, ct)) return Respuestas.Validacion("correo", "Ya existe un usuario con ese correo.");
        u.NombreCompleto = s.NombreCompleto.Trim();
        u.Correo = correo;
        u.Cargo = s.Cargo?.Trim();
        var antes = string.Join(",", u.UnidadesAdicionales.Select(a => a.UnidadId).Order());
        u.UnidadId = s.UnidadId;
        if (s.UnidadesAdicionales is not null && await AplicarUnidadesAsync(db, u, s.UnidadesAdicionales, ct) is { } errorUnidades) return errorUnidades;
        var despues = string.Join(",", u.UnidadesAdicionales.Select(a => a.UnidadId).Order());
        if (antes != despues)
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "usuario.unidades", Severidad: SeveridadEvento.Media,
                Descripcion: $"Unidades adicionales de {u.NombreUsuario}: {u.UnidadesAdicionales.Count}.", EntidadTipo: "Usuario", EntidadId: u.Id.ToString()), ct);
        if (cambiaIdent)
        {
            var anterior = u.Identificacion;
            u.Identificacion = ident;
            u.SelloSeguridad++;
            await db.SaveChangesAsync(ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "usuario.identificacion", Severidad: SeveridadEvento.Alta,
                Descripcion: $"Cambio de identificación de {u.NombreUsuario}: {Dominio.FirmaDigital.Identificaciones.Enmascarar(anterior)} → {Dominio.FirmaDigital.Identificaciones.Enmascarar(ident)}.",
                EntidadTipo: "Usuario", EntidadId: u.Id.ToString()), ct);
            return Results.NoContent();
        }
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    /// <summary>Máximo de unidades adicionales por persona.</summary>
    public const int MaxUnidadesAdicionales = 20;

    /// <summary>Reemplaza las unidades adicionales (sin repetir la principal). Nulo: no se tocan.</summary>
    private static async Task<IResult?> AplicarUnidadesAsync(SgdiDbContext db, Usuario u, IReadOnlyList<Guid>? ids, CancellationToken ct)
    {
        if (ids is null) return null;
        var nuevas = ids.Where(x => x != u.UnidadId).Distinct().ToList();
        if (nuevas.Count > MaxUnidadesAdicionales) return Respuestas.Validacion("unidadesAdicionales", $"Use como máximo {MaxUnidadesAdicionales} unidades adicionales.");
        var existentes = await db.Unidades.Where(x => nuevas.Contains(x.Id) && x.Activa).Select(x => x.Id).ToListAsync(ct);
        if (existentes.Count != nuevas.Count) return Respuestas.Validacion("unidadesAdicionales", "Alguna unidad no existe o está inactiva.");
        u.UnidadesAdicionales.RemoveAll(a => !nuevas.Contains(a.UnidadId));
        foreach (var n in nuevas.Where(n => u.UnidadesAdicionales.All(a => a.UnidadId != n)))
            u.UnidadesAdicionales.Add(new UsuarioUnidad { UsuarioId = u.Id, UnidadId = n });
        return null;
    }

    private static async Task<IResult> AsignarRoles(Guid id, IReadOnlyList<AsignacionRol> roles, HttpContext http, SgdiDbContext db, ServicioPermisos permisos,
        TimeProvider reloj, ConfirmacionReforzada confirmacion, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var actor = http.User.IdObligatorio();
        // Segregación de funciones: nadie modifica sus propios privilegios.
        if (actor == id) return Respuestas.Error("No puede modificar sus propios roles. Pida a otra persona administradora que lo haga.", 403);
        var u = await db.Usuarios.Include(x => x.Roles).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (u is null) return Respuestas.NoEncontrado("El usuario");
        // Dar un rol que administra el sistema es un cambio sensible: con la confirmación reforzada activa, exige la tarjeta.
        string[] sensibles = [Permisos.UsuariosGestionar, Permisos.RolesGestionar, Permisos.IntegracionesGestionar, Permisos.ParametrosGestionar, "*"];
        var nuevos = roles.Select(r => r.RolId).Except(u.Roles.Select(r => r.RolId)).ToList();
        if (nuevos.Count > 0 && await db.Roles.AnyAsync(r => nuevos.Contains(r.Id) && (r.Codigo == RolesSistema.AccesoEmergencia || r.Permisos.Any(p => sensibles.Contains(p.PermisoCodigo))), ct)
            && await confirmacion.RequerirAsync(http, "usuario.roles", new { id, roles }, $"dar a {u.NombreUsuario} un rol que administra el sistema", ct) is { } pendiente)
            return pendiente;
        var notas = new List<(string Accion, string Descripcion)>();
        var antes = u.Roles.Select(r => r.RolId).Distinct().ToList();
        var error = await AplicarRolesAsync(db, u, roles, actor, reloj.GetUtcNow(), ct, notas);
        if (error is not null) return error;
        await db.SaveChangesAsync(ct);
        permisos.Invalidar(id);
        foreach (var (accion, descripcion) in notas)
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, accion, Severidad: SeveridadEvento.Alta,
                Descripcion: $"{u.NombreUsuario}: {descripcion}", EntidadTipo: "Usuario", EntidadId: id.ToString()), ct);
        var despues = roles.Select(r => r.RolId).Distinct().ToList();
        if (!antes.Order().SequenceEqual(despues.Order()))
        {
            var nombres = await db.Roles.AsNoTracking().Where(r => despues.Contains(r.Id)).Select(r => r.Nombre).OrderBy(n => n).ToListAsync(ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "usuario.roles_cambiados", Severidad: SeveridadEvento.Media,
                Descripcion: $"{u.NombreUsuario}: roles {(nombres.Count == 0 ? "(ninguno)" : string.Join(", ", nombres))}.", EntidadTipo: "Usuario", EntidadId: id.ToString()), ct);
        }
        return Results.NoContent();
    }

    /// <summary>
    /// Aplica los roles validando la segregación de funciones: un conflicto crítico se rechaza; uno no crítico exige una
    /// justificación en alguno de los roles involucrados. El acceso de emergencia exige justificación y una vigencia de
    /// como máximo <see cref="RolesSistema.HorasEmergencia"/> horas. En <paramref name="notas"/> quedan los eventos que
    /// el llamador debe registrar en la bitácora.
    /// </summary>
    internal static async Task<IResult?> AplicarRolesAsync(SgdiDbContext db, Usuario u, IReadOnlyList<AsignacionRol> roles, Guid actor, DateTimeOffset ahora, CancellationToken ct,
        List<(string Accion, string Descripcion)>? notas = null)
    {
        var ids = roles.Select(r => r.RolId).Distinct().ToList();
        var catalogo = await db.Roles.AsNoTracking().Where(r => ids.Contains(r.Id) && r.Activo)
            .Select(r => new { r.Id, r.Codigo, r.Nombre, Permisos = r.Permisos.Select(p => p.PermisoCodigo).ToList() }).ToDictionaryAsync(r => r.Id, ct);
        if (catalogo.Count != ids.Count) return Respuestas.Validacion("roles", "Uno o más roles no existen o están inactivos.");
        if (roles.Any(r => r.VigenteHasta is { } v && v <= ahora)) return Respuestas.Validacion("roles", "La vigencia debe ser una fecha futura.");
        var pedidos = roles.DistinctBy(r => r.RolId).ToList();
        string? Justificacion(AsignacionRol r) => !string.IsNullOrWhiteSpace(r.Justificacion) ? r.Justificacion.Trim()
            : u.Roles.FirstOrDefault(x => x.RolId == r.RolId)?.Justificacion;

        // Acceso de emergencia ("romper el vidrio"): temporal, justificado y nunca a uno mismo.
        if (pedidos.FirstOrDefault(r => catalogo[r.RolId].Codigo == RolesSistema.AccesoEmergencia) is { } emergencia)
        {
            if (u.Id == actor) return Respuestas.Validacion("roles", "Nadie puede otorgarse el acceso de emergencia a sí mismo.");
            if (emergencia.VigenteHasta is not { } fin || fin > ahora.AddHours(RolesSistema.HorasEmergencia))
                return Respuestas.Validacion("vigenteHasta", $"El acceso de emergencia se otorga por un máximo de {RolesSistema.HorasEmergencia} horas: indique hasta cuándo.");
            if (string.IsNullOrWhiteSpace(Justificacion(emergencia)))
                return Respuestas.Validacion("justificacion", "Indique el motivo del acceso de emergencia (incidente, ticket o autorización).");
            if (u.Roles.All(x => x.RolId != emergencia.RolId || x.VigenteHasta != emergencia.VigenteHasta))
                notas?.Add(("rol.emergencia_otorgada", $"acceso de emergencia hasta {emergencia.VigenteHasta:yyyy-MM-dd HH:mm} UTC. Motivo: {Justificacion(emergencia)}"));
        }

        // Segregación de funciones sobre lo que quedará vigente (el acceso de emergencia se controla aparte).
        var vigentes = pedidos.Where(r => catalogo[r.RolId].Codigo != RolesSistema.AccesoEmergencia).ToList();
        foreach (var c in Segregacion.Conflictos(vigentes.SelectMany(r => catalogo[r.RolId].Permisos).ToHashSet()))
        {
            var involucrados = vigentes.Where(r => catalogo[r.RolId].Permisos.Any(p => c.LadoA.Contains(p) || c.LadoB.Contains(p))).ToList();
            var nombres = string.Join(" y ", involucrados.Select(r => catalogo[r.RolId].Nombre));
            if (c.Regla.Critica)
                return Respuestas.Validacion("roles", $"{c.Regla.Codigo} · {c.Regla.Nombre}: {nombres} no pueden recaer en la misma persona. {c.Regla.Riesgo}");
            if (involucrados.All(r => string.IsNullOrWhiteSpace(Justificacion(r))))
                return Respuestas.Validacion("justificacion", $"{c.Regla.Codigo} · {c.Regla.Nombre}: {nombres} reúnen funciones incompatibles. Justifique la excepción y, de preferencia, póngale vigencia.");
            if (involucrados.Any(r => !string.IsNullOrWhiteSpace(r.Justificacion) && r.Justificacion.Trim() != u.Roles.FirstOrDefault(x => x.RolId == r.RolId)?.Justificacion))
                notas?.Add(("rol.conflicto_justificado", $"{c.Regla.Codigo} ({c.Regla.Nombre}) aceptado con justificación: {involucrados.Select(Justificacion).First(j => !string.IsNullOrWhiteSpace(j))}"));
        }

        foreach (var quitar in u.Roles.Where(r => !ids.Contains(r.RolId)).ToList()) u.Roles.Remove(quitar);
        foreach (var r in pedidos)
        {
            var actual = u.Roles.FirstOrDefault(x => x.RolId == r.RolId);
            var justificacion = Justificacion(r);
            if (actual is null) u.Roles.Add(new UsuarioRol { UsuarioId = u.Id, RolId = r.RolId, AsignadoEn = ahora, AsignadoPor = actor, VigenteHasta = r.VigenteHasta, Justificacion = justificacion });
            else
            {
                if (actual.VigenteHasta != r.VigenteHasta) actual.VigenteHasta = r.VigenteHasta;
                if (actual.Justificacion != justificacion) actual.Justificacion = justificacion;
            }
        }
        return null;
    }

    private static async Task<IResult> CambiarEstado(Guid id, bool activar, HttpContext http, SgdiDbContext db, ServicioPermisos permisos, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        if (!activar && http.User.IdObligatorio() == id) return Respuestas.Error("No puede desactivar su propia cuenta.", 409);
        var u = await db.Usuarios.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (u is null) return Respuestas.NoEncontrado("El usuario");
        if (u.Activo == activar) return Results.NoContent();
        u.Activo = activar;
        var cerradas = 0;
        if (!activar)
        {
            u.SelloSeguridad++;
            cerradas = await RevocarTodasAsync(db, permisos, id, "Cuenta desactivada", reloj.GetUtcNow(), ct);
        }
        await db.SaveChangesAsync(ct);
        permisos.Invalidar(id);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, activar ? "usuario.activado" : "usuario.desactivado",
            Severidad: activar ? SeveridadEvento.Info : SeveridadEvento.Media,
            Descripcion: activar ? $"Se reactivó a {u.NombreUsuario}." : $"Se desactivó a {u.NombreUsuario}; {cerradas} sesiones cerradas.",
            EntidadTipo: "Usuario", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Restablecer la contraseña o quitar el MFA de una cuenta permite entrar como ella: solo se hace sobre cuentas que no
    /// tengan permisos que quien actúa no tiene, y con la confirmación reforzada activa exige la tarjeta.
    /// </summary>
    private static async Task<IResult?> SinEscaladaAsync(HttpContext http, Guid objetivo, ServicioPermisos permisos, ConfirmacionReforzada confirmacion,
        IRegistroBitacora bitacora, string accion, string descripcion, CancellationToken ct)
    {
        var a = await permisos.EstadoAsync(http.User.IdObligatorio(), ct);
        var o = await permisos.EstadoAsync(objetivo, ct);
        static bool Total(Sgdi.Infraestructura.Seguridad.EstadoSeguridad e) => e.Permisos.Contains("*") || e.Roles.Contains(RolesSistema.AccesoEmergencia);
        if (!Total(a) && (Total(o) || o.Permisos.Except(a.Permisos).Any()))
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, accion, ResultadoEvento.Denegado, SeveridadEvento.Alta,
                "Intento de restablecer credenciales de una cuenta con más privilegios.", "Usuario", objetivo.ToString()), ct);
            return Respuestas.Error("La cuenta tiene permisos que usted no tiene: pida este cambio a una persona administradora.", 403);
        }
        return await confirmacion.RequerirAsync(http, accion, new { id = objetivo }, descripcion, ct);
    }

    private static async Task<IResult> Restablecer(Guid id, HttpContext http, SgdiDbContext db, ServicioContrasenas contrasenas, ServicioPermisos permisos,
        IRegistroBitacora bitacora, TimeProvider reloj, ConfirmacionReforzada confirmacion, CancellationToken ct)
    {
        if (http.User.IdObligatorio() == id) return Respuestas.Error("Para su propia cuenta use «Cambiar contraseña» en Mi perfil.", 409);
        var u = await db.Usuarios.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (u is null) return Respuestas.NoEncontrado("El usuario");
        if (await SinEscaladaAsync(http, id, permisos, confirmacion, bitacora, "contrasena.restablecida", $"restablecer la contraseña de {u.NombreUsuario}", ct) is { } alto) return alto;
        var temporal = ServicioContrasenas.Temporal();
        u.HashContrasena = contrasenas.Hash(u, temporal);
        u.DebeCambiarContrasena = true;
        u.IntentosFallidos = 0;
        u.BloqueadoHasta = null;
        u.SelloSeguridad++;
        var cerradas = await RevocarTodasAsync(db, permisos, id, "Restablecimiento de contraseña", reloj.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct);
        permisos.Invalidar(id);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "contrasena.restablecida", Severidad: SeveridadEvento.Media,
            Descripcion: $"Contraseña de {u.NombreUsuario} restablecida; {cerradas} sesiones cerradas.", EntidadTipo: "Usuario", EntidadId: id.ToString()), ct);
        return Results.Ok(new ContrasenaTemporal(temporal));
    }

    private static async Task<IResult> Desbloquear(Guid id, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var u = await db.Usuarios.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (u is null) return Respuestas.NoEncontrado("El usuario");
        u.BloqueadoHasta = null;
        u.IntentosFallidos = 0;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "usuario.desbloqueado", Descripcion: $"Se desbloqueó a {u.NombreUsuario}.",
            EntidadTipo: "Usuario", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> QuitarMfa(Guid id, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, ServicioPermisos permisos,
        ConfirmacionReforzada confirmacion, CancellationToken ct)
    {
        if (http.User.IdObligatorio() == id) return Respuestas.Error("Para su propia cuenta use Mi perfil.", 409);
        var u = await db.Usuarios.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (u is null) return Respuestas.NoEncontrado("El usuario");
        if (await SinEscaladaAsync(http, id, permisos, confirmacion, bitacora, "mfa.restablecido", $"quitar la verificación en dos pasos de {u.NombreUsuario}", ct) is { } alto) return alto;
        u.MfaActivo = false;
        u.SecretoMfaCifrado = null;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "mfa.restablecido", Severidad: SeveridadEvento.Alta,
            Descripcion: $"Se quitó la verificación en dos pasos de {u.NombreUsuario} (pérdida del dispositivo).", EntidadTipo: "Usuario", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Sesiones(Guid id, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
        => Results.Ok(await Perfil.ListarSesionesAsync(db, id, null, reloj.GetUtcNow(), ct));

    private static async Task<IResult> RevocarSesiones(Guid id, SgdiDbContext db, ServicioPermisos permisos, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var u = await db.Usuarios.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (u is null) return Respuestas.NoEncontrado("El usuario");
        u.SelloSeguridad++;
        var n = await RevocarTodasAsync(db, permisos, id, "Revocadas por administración", reloj.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct);
        permisos.Invalidar(id);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "sesiones.revocadas", Severidad: SeveridadEvento.Media,
            Descripcion: $"Se cerraron {n} sesiones de {u.NombreUsuario}.", EntidadTipo: "Usuario", EntidadId: id.ToString()), ct);
        return Results.Ok(new { cerradas = n });
    }

    private static async Task<int> RevocarTodasAsync(SgdiDbContext db, ServicioPermisos permisos, Guid usuarioId, string motivo, DateTimeOffset ahora, CancellationToken ct)
    {
        var activas = await db.Sesiones.Where(s => s.UsuarioId == usuarioId && s.RevocadaEn == null).ToListAsync(ct);
        foreach (var s in activas) { s.RevocadaEn = ahora; s.MotivoRevocacion = motivo; permisos.InvalidarSesion(s.Id); }
        return activas.Count;
    }
}
