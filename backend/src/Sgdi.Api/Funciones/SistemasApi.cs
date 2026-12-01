using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Integraciones;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Integraciones;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudCliente([Required, MaxLength(160)] string Nombre, [MaxLength(500)] string? Descripcion, TipoClienteApi Tipo,
    IReadOnlyList<Guid>? Roles, Guid? UnidadId, DateTimeOffset? VenceEn, [MaxLength(500)] string? IpsPermitidas);
public sealed record ClienteDto(Guid Id, string Nombre, string? Descripcion, string Tipo, string Prefijo, bool Activo, DateTimeOffset? VenceEn, string? IpsPermitidas,
    DateTimeOffset? UltimoUso, string? UltimaIp, DateTimeOffset CreadoEn, string CuentaServicio, IReadOnlyList<string> Roles, int Webhooks);
public sealed record SolicitudWebhook([Required, MaxLength(500)] string Url, [Required] IReadOnlyList<string> Eventos);
public sealed record WebhookDto(Guid Id, Guid ClienteApiId, string Url, IReadOnlyList<string> Eventos, bool Activa, int FallosSeguidos, DateTimeOffset? UltimaEntrega, DateTimeOffset CreadoEn);
public sealed record EntregaDto(Guid Id, string Evento, string Estado, int Intentos, int? CodigoRespuesta, string? UltimoError, DateTimeOffset CreadoEn, DateTimeOffset ProximoIntento);

/// <summary>
/// Sistemas conectados: clientes con clave de API (actúan con una cuenta de servicio y sus roles), clientes SCIM para
/// aprovisionar usuarios desde el directorio, y suscripciones a eventos (webhooks firmados con HMAC).
/// </summary>
public static partial class SistemasApi
{
    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NoAlfanumerico();

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/sistemas").WithTags("Sistemas conectados").RequierePermiso(Permisos.IntegracionesGestionar);
        g.MapGet("/", Listar);
        g.MapGet("/eventos", () => Results.Ok(EventosPublicables.Catalogo.Select(e => new { codigo = e.Key, nombre = e.Value })));
        g.MapPost("/", Crear);
        g.MapPost("/{id:guid}/clave", Regenerar);
        g.MapPost("/{id:guid}/{accion:regex(^(activar|desactivar)$)}", CambiarEstado);
        g.MapGet("/{id:guid}/webhooks", ListarWebhooks);
        g.MapPost("/{id:guid}/webhooks", CrearWebhook);
        g.MapDelete("/webhooks/{wid:guid}", QuitarWebhook);
        g.MapPost("/webhooks/{wid:guid}/reactivar", ReactivarWebhook);
        g.MapPost("/webhooks/{wid:guid}/probar", ProbarWebhook);
        g.MapGet("/webhooks/{wid:guid}/entregas", Entregas);

        // Para el propio sistema conectado: quién soy (útil para probar la clave).
        app.MapGet("/api/sistemas/yo", (HttpContext http) => Results.Ok(new
        {
            cliente = http.User.FindFirst(AutenticacionClaveApi.ReclamoCliente)?.Value,
            cuenta = http.User.Identity?.Name,
        })).WithTags("Sistemas conectados").RequireAuthorization();
    }

    private static async Task<IResult> Listar(SgdiDbContext db, CancellationToken ct)
    {
        var l = await db.ClientesApi.AsNoTracking().OrderBy(c => c.Nombre).Select(c => new ClienteDto(c.Id, c.Nombre, c.Descripcion, c.Tipo.ToString(), c.Prefijo, c.Activo,
            c.VenceEn, c.IpsPermitidas, c.UltimoUso, c.UltimaIp, c.CreadoEn,
            db.Usuarios.Where(u => u.Id == c.UsuarioServicioId).Select(u => u.NombreUsuario).First(),
            db.Usuarios.Where(u => u.Id == c.UsuarioServicioId).SelectMany(u => u.Roles).Select(r => r.Rol!.Nombre).ToList(),
            db.Webhooks.Count(w => w.ClienteApiId == c.Id))).ToListAsync(ct);
        return Results.Ok(l);
    }

    private static async Task<IResult> Crear(SolicitudCliente s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        if (s.VenceEn is { } v && v <= ahora) return Respuestas.Validacion("venceEn", "La vigencia debe ser una fecha futura.");
        if (!string.IsNullOrWhiteSpace(s.IpsPermitidas) && s.IpsPermitidas.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(x => !System.Net.IPNetwork.TryParse(x.Contains('/') ? x : x + (x.Contains(':') ? "/128" : "/32"), out _)))
            return Respuestas.Validacion("ipsPermitidas", "Use direcciones o redes CIDR separadas por coma (por ejemplo 10.0.0.0/24).");
        var roles = s.Tipo == TipoClienteApi.Scim ? [] : s.Roles ?? [];
        if (s.Tipo == TipoClienteApi.Api && roles.Count == 0) return Respuestas.Validacion("roles", "Asigne al menos un rol: define qué puede hacer el sistema.");
        // Un sistema no administra cuentas, roles ni integraciones: evita que una clave filtrada cree administradores.
        string[] vedados = [Permisos.UsuariosGestionar, Permisos.RolesGestionar, Permisos.IntegracionesGestionar, Permisos.ParametrosGestionar];
        if (await db.Roles.AnyAsync(r => roles.Contains(r.Id) && r.Permisos.Any(p => vedados.Contains(p.PermisoCodigo)), ct))
            return Respuestas.Validacion("roles", "Un sistema conectado no puede tener roles que administren cuentas, roles, parámetros o integraciones.");
        var (clave, prefijo, huella) = ClavesApi.Nueva();
        var slug = NoAlfanumerico().Replace(s.Nombre.ToLowerInvariant(), "-").Trim('-');
        slug = slug.Length > 30 ? slug[..30] : slug;
        var cuenta = new Usuario
        {
            NombreUsuario = $"svc-{slug}-{prefijo[..4]}", NombreCompleto = $"Sistema: {s.Nombre.Trim()}", Correo = $"svc-{prefijo}@sistemas.invalid",
            Cargo = "Cuenta de servicio", UnidadId = s.UnidadId, DebeCambiarContrasena = false, HashContrasena = null,
        };
        if (await Usuarios.AplicarRolesAsync(db, cuenta, roles.Select(r => new AsignacionRol(r, s.VenceEn)).ToList(), http.User.IdObligatorio(), ahora, ct) is { } err) return err;
        db.Usuarios.Add(cuenta);
        var c = new ClienteApi
        {
            Nombre = s.Nombre.Trim(), Descripcion = s.Descripcion?.Trim(), Tipo = s.Tipo, UsuarioServicioId = cuenta.Id, Prefijo = prefijo, HuellaClave = huella,
            VenceEn = s.VenceEn, IpsPermitidas = string.IsNullOrWhiteSpace(s.IpsPermitidas) ? null : s.IpsPermitidas.Trim(), CreadoPor = http.User.IdObligatorio(),
        };
        db.ClientesApi.Add(c);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "sistema.alta", Severidad: SeveridadEvento.Alta,
            Descripcion: $"Alta del sistema conectado «{c.Nombre}» ({c.Tipo}) con la cuenta {cuenta.NombreUsuario}.", EntidadTipo: "ClienteApi", EntidadId: c.Id.ToString()), ct);
        return Results.Ok(new { c.Id, clave, aviso = "Copie la clave ahora: no se vuelve a mostrar." });
    }

    private static async Task<IResult> Regenerar(Guid id, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var c = await db.ClientesApi.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Respuestas.NoEncontrado("El sistema");
        var (clave, prefijo, huella) = ClavesApi.Nueva();
        c.Prefijo = prefijo;
        c.HuellaClave = huella;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "sistema.clave", Severidad: SeveridadEvento.Alta,
            Descripcion: $"Nueva clave para «{c.Nombre}»; la anterior dejó de funcionar.", EntidadTipo: "ClienteApi", EntidadId: c.Id.ToString()), ct);
        return Results.Ok(new { clave, aviso = "Copie la clave ahora: no se vuelve a mostrar. La anterior ya no funciona." });
    }

    private static async Task<IResult> CambiarEstado(Guid id, string accion, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var c = await db.ClientesApi.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Respuestas.NoEncontrado("El sistema");
        c.Activo = accion == "activar";
        var u = await db.Usuarios.FirstAsync(x => x.Id == c.UsuarioServicioId, ct);
        u.Activo = c.Activo;
        u.SelloSeguridad++;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "sistema.estado", Severidad: SeveridadEvento.Alta,
            Descripcion: $"{(c.Activo ? "Activación" : "Desactivación")} del sistema «{c.Nombre}».", EntidadTipo: "ClienteApi", EntidadId: c.Id.ToString()), ct);
        return Results.NoContent();
    }

    private static WebhookDto Dto(SuscripcionWebhook w) => new(w.Id, w.ClienteApiId, w.Url, w.Eventos.Split(','), w.Activa, w.FallosSeguidos, w.UltimaEntrega, w.CreadoEn);

    private static async Task<IResult> ListarWebhooks(Guid id, SgdiDbContext db, CancellationToken ct)
        => Results.Ok((await db.Webhooks.AsNoTracking().Where(w => w.ClienteApiId == id).OrderBy(w => w.CreadoEn).ToListAsync(ct)).Select(Dto));

    private static async Task<IResult> CrearWebhook(Guid id, SolicitudWebhook s, SgdiDbContext db, IDataProtectionProvider proteccion, IConfiguration config,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var c = await db.ClientesApi.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Respuestas.NoEncontrado("El sistema");
        if (c.Tipo != TipoClienteApi.Api) return Respuestas.Error("Los webhooks son para sistemas de tipo API.", 409);
        if (DestinosWebhook.Validar(s.Url.Trim(), config.GetValue("Webhooks:PermitirRedInterna", false)) is { } e) return Respuestas.Validacion("url", e);
        var eventos = s.Eventos.Distinct().ToList();
        if (eventos.Count == 0 || eventos.Any(x => !EventosPublicables.Catalogo.ContainsKey(x))) return Respuestas.Validacion("eventos", "Elija eventos del catálogo.");
        var secreto = "whsec_" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var w = new SuscripcionWebhook
        {
            ClienteApiId = id, Url = s.Url.Trim(), Eventos = string.Join(',', eventos), SecretoCifrado = proteccion.CreateProtector(ServicioWebhooks.Proposito).Protect(secreto),
        };
        db.Webhooks.Add(w);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "sistema.webhook", Severidad: SeveridadEvento.Media,
            Descripcion: $"Suscripción de «{c.Nombre}» a {eventos.Count} evento(s) en {new Uri(w.Url).Host}.", EntidadTipo: "ClienteApi", EntidadId: c.Id.ToString()), ct);
        return Results.Ok(new { webhook = Dto(w), secreto, aviso = "Guarde el secreto: con él se verifica la firma X-Sgdi-Firma. No se vuelve a mostrar." });
    }

    private static async Task<IResult> QuitarWebhook(Guid wid, SgdiDbContext db, CancellationToken ct)
        => await db.Webhooks.Where(w => w.Id == wid).ExecuteDeleteAsync(ct) == 0 ? Respuestas.NoEncontrado("La suscripción") : Results.NoContent();

    private static async Task<IResult> ReactivarWebhook(Guid wid, SgdiDbContext db, CancellationToken ct)
        => await db.Webhooks.Where(w => w.Id == wid).ExecuteUpdateAsync(u => u.SetProperty(w => w.Activa, true).SetProperty(w => w.FallosSeguidos, 0), ct) == 0
            ? Respuestas.NoEncontrado("La suscripción") : Results.NoContent();

    /// <summary>Envía un evento «ping» de inmediato y devuelve el resultado de la entrega.</summary>
    private static async Task<IResult> ProbarWebhook(Guid wid, SgdiDbContext db, EnviadorWebhooks enviador, TimeProvider reloj, CancellationToken ct)
    {
        var w = await db.Webhooks.AsNoTracking().FirstOrDefaultAsync(x => x.Id == wid, ct);
        if (w is null) return Respuestas.NoEncontrado("La suscripción");
        var ahora = reloj.GetUtcNow();
        var e = new EntregaWebhook
        {
            SuscripcionId = wid, Evento = "ping", ProximoIntento = ahora.AddSeconds(-1),
            Cuerpo = System.Text.Json.JsonSerializer.Serialize(new { id = Guid.NewGuid(), evento = "ping", fecha = ahora, entidad = (object?)null }, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)),
        };
        db.EntregasWebhook.Add(e);
        await db.SaveChangesAsync(ct);
        await enviador.ProcesarAsync(ct);
        var r = await db.EntregasWebhook.AsNoTracking().FirstAsync(x => x.Id == e.Id, ct);
        return Results.Ok(new EntregaDto(r.Id, r.Evento, r.Estado.ToString(), r.Intentos, r.CodigoRespuesta, r.UltimoError, r.CreadoEn, r.ProximoIntento));
    }

    private static async Task<IResult> Entregas(Guid wid, SgdiDbContext db, CancellationToken ct)
        => Results.Ok(await db.EntregasWebhook.AsNoTracking().Where(e => e.SuscripcionId == wid).OrderByDescending(e => e.CreadoEn).Take(50)
            .Select(r => new EntregaDto(r.Id, r.Evento, r.Estado.ToString(), r.Intentos, r.CodigoRespuesta, r.UltimoError, r.CreadoEn, r.ProximoIntento)).ToListAsync(ct));
}
