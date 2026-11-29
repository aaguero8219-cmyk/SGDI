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
public sealed record SolicitudPreferencias(bool NotificarPorCorreo);
public sealed record EstadoCorreoDto(bool Habilitado, bool ServidorConfigurado, int Pendientes, int Enviados24h, int Errores24h);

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
            return Results.Ok(new { notificarPorCorreo = await db.Usuarios.Where(u => u.Id == yo).Select(u => u.NotificarPorCorreo).FirstAsync(ct) });
        }).WithTags("Perfil").RequireAuthorization();

        var a = app.MapGroup("/api/correo").WithTags("Notificaciones");
        a.MapGet("/estado", Estado).RequierePermiso(Permisos.ParametrosVer);
        a.MapPost("/prueba", Prueba).RequierePermiso(Permisos.ParametrosGestionar);
        a.MapPost("/resumen", async (ResumenDiario r, CancellationToken ct) => Results.Ok(new { avisos = await r.RevisarAsync(true, ct) }))
            .RequierePermiso(Permisos.ParametrosGestionar);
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
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Estado(SgdiDbContext db, IProveedorCorreo correo, IServicioParametros parametros, CancellationToken ct)
    {
        var desde = DateTimeOffset.UtcNow.AddDays(-1);
        return Results.Ok(new EstadoCorreoDto(await parametros.BooleanoAsync(ClavesParametro.CorreoHabilitado, false, ct), correo.Configurado,
            await db.Notificaciones.CountAsync(n => n.Correo == EstadoCorreo.Pendiente, ct),
            await db.Notificaciones.CountAsync(n => n.Correo == EstadoCorreo.Enviado && n.CorreoEnviadoEn >= desde, ct),
            await db.Notificaciones.CountAsync(n => n.Correo == EstadoCorreo.Error && n.CreadoEn >= desde, ct)));
    }

    /// <summary>Envía en el acto un correo de prueba a quien lo pide e informa el resultado (o el error del servidor).</summary>
    private static async Task<IResult> Prueba(HttpContext http, SgdiDbContext db, IProveedorCorreo correo, IServicioParametros parametros, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (!correo.Configurado) return Respuestas.Error("El servidor de correo no está configurado (Correo:Smtp:Servidor y Remitente).", 503);
        var u = await db.Usuarios.FirstAsync(x => x.Id == http.User.IdObligatorio(), ct);
        var sistema = await parametros.TextoAsync(ClavesParametro.NombreSistema, ct) ?? "SGDI";
        var n = new Notificacion { UsuarioId = u.Id, Tipo = "correo.prueba", Titulo = "Correo de prueba", Mensaje = "Si recibe este mensaje, el envío de avisos funciona.", Enlace = "/inicio" };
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
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Sistema, "correo.prueba", Descripcion: $"Correo de prueba enviado a {u.Correo}."), ct);
        return Results.Ok(new { enviadoA = u.Correo });
    }
}
