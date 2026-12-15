using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record NotificacionDto(Guid Id, string Tipo, string Titulo, string? Mensaje, string? Enlace, bool Leida, EstadoCorreo Correo, DateTimeOffset CreadoEn);
public sealed record SolicitudPreferencias(bool NotificarPorCorreo, IReadOnlyList<string>? CategoriasDesactivadas = null);
public sealed record CategoriaAvisoDto(string Codigo, string Nombre, string Descripcion, bool Obligatoria, bool Activa);
public sealed record PreferenciasDto(bool NotificarPorCorreo, string Correo, IReadOnlyList<CategoriaAvisoDto> Categorias);
public sealed record EstadoCorreoDto(bool Habilitado, bool ServidorConfigurado, int Pendientes, int Enviados24h, int Errores24h,
    string Proveedor = "SMTP", IReadOnlyList<ErrorCorreoDto>? UltimosErrores = null);
public sealed record ErrorCorreoDto(Guid Id, string Tipo, string Titulo, string Para, string? Error, int Intentos, DateTimeOffset CreadoEn);

/// <summary>Campana de avisos, preferencias personales y prueba del correo.</summary>
public static class NotificacionesApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/notificaciones").WithTags("Notificaciones").RequireAuthorization();
        g.MapGet("/", Listar);
        g.MapGet("/conteo", async (HttpContext h, SgdiDbContext db, CancellationToken ct) =>
        {
            var yo = h.User.IdObligatorio();
            return Results.Ok(new { noLeidas = await db.Notificaciones.CountAsync(n => n.UsuarioId == yo && !n.Leida, ct) });
        });
        g.MapPost("/{id:guid}/leer", Leer);
        g.MapPost("/leer-todas", LeerTodas);
        app.MapPut("/api/perfil/preferencias", Preferencias).WithTags("Perfil").RequireAuthorization();
        app.MapGet("/api/perfil/preferencias", async (HttpContext h, SgdiDbContext db, CancellationToken ct) =>
        {
            var yo = h.User.IdObligatorio();
            var u = await db.Usuarios.AsNoTracking().Where(x => x.Id == yo).Select(x => new { x.NotificarPorCorreo, x.CorreoCategoriasDesactivadas, x.Correo }).FirstAsync(ct);
            return Results.Ok(new PreferenciasDto(u.NotificarPorCorreo, u.Correo, CatalogoAvisos.Categorias
                .Select(c => new CategoriaAvisoDto(c.Codigo, c.Nombre, c.Descripcion, c.Obligatoria, c.Obligatoria || !u.CorreoCategoriasDesactivadas.Contains(c.Codigo))).ToList()));
        }).WithTags("Perfil").RequireAuthorization();

        var a = app.MapGroup("/api/correo").WithTags("Notificaciones");
        a.MapGet("/estado", Estado).RequierePermiso(Permisos.ParametrosVer);
        a.MapPost("/prueba", Prueba).RequierePermiso(Permisos.ParametrosGestionar);
        a.MapPost("/resumen", async (ResumenDiario r, CancellationToken ct) => Results.Ok(new { avisos = await r.RevisarAsync(true, ct) }))
            .RequierePermiso(Permisos.ParametrosGestionar);
        a.MapPost("/reintentar", Reintentar).RequierePermiso(Permisos.ParametrosGestionar);
        // Estado de entrega que avisa Correo InnovaSoft. Sin sesión: lo autentica la firma HMAC (X-Correo-Firma).
        // Anónimo pero firmado: cuerpo pequeño (Kestrel corta antes de leer) y con límite de peticiones.
        a.MapPost("/webhook", Webhook).AllowAnonymous().ExcludeFromDescription()
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(64_000)).RequireRateLimiting("agente");
    }

    private static async Task<IResult> Listar(HttpContext http, SgdiDbContext db, CancellationToken ct, bool soloNoLeidas = false, int pagina = 1, int tamano = 20)
    {
        var yo = http.User.IdObligatorio();
        tamano = Math.Clamp(tamano, 5, 100);
        pagina = Math.Max(1, pagina);
        var q = db.Notificaciones.AsNoTracking().Where(n => n.UsuarioId == yo);
        if (soloNoLeidas) q = q.Where(n => !n.Leida);
        var total = await q.CountAsync(ct);
        var lista = await q.OrderByDescending(n => n.CreadoEn).Skip((pagina - 1) * tamano).Take(tamano)
            .Select(n => new NotificacionDto(n.Id, n.Tipo, n.Titulo, n.Mensaje, n.Enlace, n.Leida, n.Correo, n.CreadoEn)).ToListAsync(ct);
        return Results.Ok(new Pagina<NotificacionDto>(lista, total, pagina, tamano));
    }

    private static async Task<IResult> Leer(Guid id, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var n = await db.Notificaciones.FirstOrDefaultAsync(x => x.Id == id && x.UsuarioId == yo, ct);
        if (n is null) return Respuestas.NoEncontrado("El aviso");
        if (!n.Leida) { n.Leida = true; n.LeidaEn = reloj.GetUtcNow(); await db.SaveChangesAsync(ct); }
        return Results.NoContent();
    }

    private static async Task<IResult> LeerTodas(HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var ahora = reloj.GetUtcNow();
        var n = db.Database.IsRelational()
            ? await db.Notificaciones.Where(x => x.UsuarioId == yo && !x.Leida).ExecuteUpdateAsync(s => s.SetProperty(x => x.Leida, true).SetProperty(x => x.LeidaEn, ahora), ct)
            : 0;
        return Results.Ok(new { marcadas = n });
    }

    private static async Task<IResult> Preferencias(SolicitudPreferencias s, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var u = await db.Usuarios.FirstAsync(x => x.Id == yo, ct);
        u.NotificarPorCorreo = s.NotificarPorCorreo;
        if (s.CategoriasDesactivadas is { } d)
        {
            var validas = CatalogoAvisos.Categorias.Where(c => !c.Obligatoria).Select(c => c.Codigo).ToHashSet();
            u.CorreoCategoriasDesactivadas = d.Where(validas.Contains).Distinct().Order().ToList();
        }
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Estado(SgdiDbContext db, IProveedorCorreo correo, IServicioParametros parametros, CancellationToken ct)
    {
        var desde = DateTimeOffset.UtcNow.AddDays(-1);
        var errores = await db.Notificaciones.AsNoTracking().Where(n => n.Correo == EstadoCorreo.Error).OrderByDescending(n => n.CreadoEn).Take(10)
            .Select(n => new ErrorCorreoDto(n.Id, n.Tipo, n.Titulo, n.Usuario!.Correo, n.ErrorCorreo, n.IntentosCorreo, n.CreadoEn)).ToListAsync(ct);
        return Results.Ok(new EstadoCorreoDto(await parametros.BooleanoAsync(ClavesParametro.CorreoHabilitado, false, ct), correo.Configurado,
            await db.Notificaciones.CountAsync(n => n.Correo == EstadoCorreo.Pendiente, ct),
            await db.Notificaciones.CountAsync(n => n.Correo == EstadoCorreo.Enviado && n.CorreoEnviadoEn >= desde, ct),
            await db.Notificaciones.CountAsync(n => n.Correo == EstadoCorreo.Error && n.CreadoEn >= desde, ct),
            correo.Nombre, errores));
    }

    /// <summary>Envía en el acto un correo de prueba a quien lo pide e informa el resultado (o el error del servidor).</summary>
    private static async Task<IResult> Prueba(HttpContext http, SgdiDbContext db, IProveedorCorreo correo, IServicioParametros parametros, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (!correo.Configurado) return Respuestas.Error("El servicio de correo no está configurado (Correo:InnovaSoft:Url y Llave, o Correo:Smtp).", 503);
        var u = await db.Usuarios.FirstAsync(x => x.Id == http.User.IdObligatorio(), ct);
        var sistema = await parametros.TextoAsync(ClavesParametro.NombreSistema, ct) ?? "SGDI";
        var n = new Notificacion { UsuarioId = u.Id, Tipo = "correo.prueba", Titulo = "Correo de prueba", Mensaje = $"Si recibe este mensaje, el envío de avisos por {correo.Nombre} funciona.", Enlace = "/inicio" };
        try
        {
            await correo.EnviarAsync(PlantillaCorreo.Componer(u.Correo, u.NombreCompleto, await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa", sistema,
                await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8", await parametros.TextoAsync(ClavesParametro.UrlPublica, ct), n),
                await parametros.TextoAsync(ClavesParametro.CorreoRemitenteNombre, ct) ?? sistema, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Sistema, "correo.prueba", ResultadoEvento.Fallo, SeveridadEvento.Media, $"Fallo del correo de prueba: {ex.Message}"), ct);
            return Respuestas.Error($"El servidor de correo respondió: {ex.Message}", 502);
        }
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Sistema, "correo.prueba", Descripcion: $"Correo de prueba enviado a {u.Correo} por {correo.Nombre}."), ct);
        return Results.Ok(new { enviadoA = u.Correo, proveedor = correo.Nombre });
    }

    /// <summary>Vuelve a poner en cola los correos con error de las últimas 72 horas (por ejemplo, tras corregir la llave).</summary>
    private static async Task<IResult> Reintentar(SgdiDbContext db, IProveedorCorreo correo, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (!correo.Configurado) return Respuestas.Error("El servicio de correo no está configurado.", 503);
        var desde = DateTimeOffset.UtcNow.AddHours(-72);
        var lista = await db.Notificaciones.Where(n => n.Correo == EstadoCorreo.Error && n.CreadoEn >= desde).ToListAsync(ct);
        foreach (var n in lista) { n.Correo = EstadoCorreo.Pendiente; n.IntentosCorreo = 0; n.ProximoIntento = null; n.ErrorCorreo = null; }
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Sistema, "correo.reintentar", Descripcion: $"{lista.Count} correo(s) con error vuelven a la cola."), ct);
        return Results.Ok(new { encolados = lista.Count });
    }

    /// <summary>
    /// Webhook de Correo InnovaSoft: correo.enviado / correo.fallido. Solo acepta avisos firmados con Correo:InnovaSoft:SecretoWebhook
    /// y solo toca los avisos de este sistema (idExterno sgdi-aviso-…). Un fallo definitivo queda como error con su motivo.
    /// </summary>
    private static async Task<IResult> Webhook(HttpRequest req, SgdiDbContext db, IConfiguration config, ILoggerFactory logs, CancellationToken ct)
    {
        var secreto = config["Correo:InnovaSoft:SecretoWebhook"];
        if (string.IsNullOrWhiteSpace(secreto)) return Results.NotFound();
        if (req.ContentLength is > 64_000) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        using var lector = new StreamReader(req.Body);
        var cuerpo = await lector.ReadToEndAsync(ct);
        if (cuerpo.Length > 64_000 || !CorreoInnovaSoft.FirmaValida(cuerpo, req.Headers["X-Correo-Firma"].FirstOrDefault(), secreto)) return Results.Unauthorized();
        AvisoEntregaCorreo? aviso;
        try { aviso = System.Text.Json.JsonSerializer.Deserialize<AvisoEntregaCorreo>(cuerpo, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)); }
        catch (System.Text.Json.JsonException) { return Results.BadRequest(); }
        if (aviso?.IdExterno is not { } idExt || !idExt.StartsWith("sgdi-aviso-", StringComparison.Ordinal) || !Guid.TryParseExact(idExt["sgdi-aviso-".Length..], "N", out var id))
            return Results.NoContent();
        var n = await db.Notificaciones.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (n is null) return Results.NoContent();
        if (aviso.Id is { } remoto) n.IdCorreoExterno = remoto.ToString();
        if (string.Equals(aviso.Estado, "Fallido", StringComparison.OrdinalIgnoreCase))
        {
            n.Correo = EstadoCorreo.Error; n.ProximoIntento = null;
            n.ErrorCorreo = Recortar($"El servicio de correo no pudo entregarlo: {aviso.Error ?? "sin detalle"}", 500);
            logs.CreateLogger("Sgdi.Correo").LogWarning("Correo {Id} fallido en el servicio: {Error}", n.Id, aviso.Error);
        }
        else if (string.Equals(aviso.Estado, "Enviado", StringComparison.OrdinalIgnoreCase))
        {
            n.Correo = EstadoCorreo.Enviado; n.ErrorCorreo = null; n.CorreoEnviadoEn ??= aviso.Fecha ?? DateTimeOffset.UtcNow;
            n.CorreoConfirmadoEn = aviso.Fecha ?? DateTimeOffset.UtcNow;
        }
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static string Recortar(string t, int n) => t.Length <= n ? t : t[..n];
}
