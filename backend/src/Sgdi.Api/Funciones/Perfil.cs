using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudCambioContrasena([Required, MaxLength(256)] string Actual, [Required, MaxLength(256)] string Nueva);
public sealed record InicioMfa(string Token, string Secreto, string Uri, string QrSvg);
public sealed record SolicitudConfirmarMfa([Required] string Token, [Required, MaxLength(10)] string Codigo);
public sealed record SolicitudCodigo([Required, MaxLength(10)] string Codigo);
public sealed record SesionDto(Guid Id, DateTimeOffset CreadaEn, DateTimeOffset UltimoUso, DateTimeOffset ExpiraEn, string? Ip, string? Agente, bool Actual, bool Activa, string? MotivoRevocacion);

public static class Perfil
{
    private const string PropositoMfa = "Sgdi.MfaEnrolamiento.v1";

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/perfil").WithTags("Mi perfil").RequireAuthorization();
        g.MapPost("/contrasena", CambiarContrasena).RequireRateLimiting("auth");
        g.MapPost("/mfa/iniciar", IniciarMfa);
        g.MapPost("/mfa/confirmar", ConfirmarMfa).RequireRateLimiting("auth");
        g.MapPost("/mfa/desactivar", DesactivarMfa).RequireRateLimiting("auth");
        g.MapGet("/sesiones", Sesiones);
        g.MapDelete("/sesiones/{id:guid}", RevocarSesion);
    }

    /// <summary>
    /// Un fallo de credencial dentro de la sesión (contraseña actual, código TOTP) suma al mismo contador que el ingreso: con una sesión
    /// robada no se puede adivinar la contraseña o el código sin límite. Al llegar al tope se bloquea la cuenta y se cierran sus sesiones.
    /// </summary>
    private static async Task<bool> RegistrarFalloAsync(Usuario u, SgdiDbContext db, IServicioParametros parametros, ServicioPermisos permisos,
        IRegistroBitacora bitacora, DateTimeOffset ahora, CancellationToken ct)
    {
        var limite = await parametros.EnteroAsync(ClavesParametro.IntentosBloqueo, 5, ct);
        u.IntentosFallidos++;
        if (u.IntentosFallidos < limite) { await db.SaveChangesAsync(ct); return false; }
        u.IntentosFallidos = 0;
        u.BloqueadoHasta = ahora.AddMinutes(await parametros.EnteroAsync(ClavesParametro.MinutosBloqueo, 15, ct));
        var abiertas = await db.Sesiones.Where(x => x.UsuarioId == u.Id && x.RevocadaEn == null).ToListAsync(ct);
        foreach (var o in abiertas) { o.RevocadaEn = ahora; o.MotivoRevocacion = "Bloqueo por intentos fallidos"; permisos.InvalidarSesion(o.Id); }
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, "cuenta.bloqueada", ResultadoEvento.Fallo, SeveridadEvento.Alta,
            $"Cuenta bloqueada tras {limite} intentos fallidos dentro de la sesión; se cerraron {abiertas.Count} sesiones.", "Usuario", u.Id.ToString()), ct);
        return true;
    }

    private static async Task<IResult> CambiarContrasena(SolicitudCambioContrasena s, HttpContext http, SgdiDbContext db, ServicioContrasenas contrasenas,
        ServicioPermisos permisos, IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var u = await db.Usuarios.FirstAsync(x => x.Id == http.User.IdObligatorio(), ct);
        if (!contrasenas.Verificar(u, s.Actual, out _))
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "contrasena.cambio_fallido", ResultadoEvento.Fallo, SeveridadEvento.Media,
                "La contraseña actual no coincide.", "Usuario", u.Id.ToString()), ct);
            if (await RegistrarFalloAsync(u, db, parametros, permisos, bitacora, reloj.GetUtcNow(), ct))
                return Respuestas.Error("Demasiados intentos fallidos: la cuenta se bloqueó unos minutos y se cerró la sesión.", 401);
            return Respuestas.Validacion("actual", "La contraseña actual no es correcta.");
        }
        u.IntentosFallidos = 0;
        var errores = await contrasenas.ValidarPoliticaAsync(s.Nueva, u, ct);
        if (s.Nueva == s.Actual) errores = [.. errores, "Debe ser distinta de la actual."];
        if (errores.Count > 0) return Respuestas.Validacion("nueva", [.. errores]);

        var ahora = reloj.GetUtcNow();
        u.HashContrasena = contrasenas.Hash(u, s.Nueva);
        u.ContrasenaCambiadaEn = ahora;
        u.DebeCambiarContrasena = false;
        // Por seguridad se cierran las demás sesiones abiertas.
        var actual = http.User.SesionId();
        var otras = await db.Sesiones.Where(x => x.UsuarioId == u.Id && x.Id != actual && x.RevocadaEn == null).ToListAsync(ct);
        foreach (var o in otras) { o.RevocadaEn = ahora; o.MotivoRevocacion = "Cambio de contraseña"; permisos.InvalidarSesion(o.Id); }
        await db.SaveChangesAsync(ct);
        permisos.Invalidar(u.Id); // levanta de inmediato la restricción de «debe cambiar la contraseña»
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "contrasena.cambiada", Descripcion: $"Contraseña cambiada; {otras.Count} sesiones cerradas.",
            EntidadTipo: "Usuario", EntidadId: u.Id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> IniciarMfa(HttpContext http, SgdiDbContext db, ServicioMfa mfa, ServicioTokens tokens, CancellationToken ct)
    {
        var u = await db.Usuarios.AsNoTracking().FirstAsync(x => x.Id == http.User.IdObligatorio(), ct);
        if (u.MfaActivo) return Respuestas.Error("La verificación en dos pasos ya está activa.", 409);
        var secreto = mfa.NuevoSecreto();
        var (uri, svg) = await mfa.EnlaceAsync(u, secreto, ct);
        return Results.Ok(new InicioMfa(tokens.ProtegerTemporal($"{u.Id}|{secreto}", PropositoMfa), secreto, uri, svg));
    }

    private static async Task<IResult> ConfirmarMfa(SolicitudConfirmarMfa s, HttpContext http, SgdiDbContext db, ServicioMfa mfa, ServicioTokens tokens,
        ServicioPermisos permisos, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var id = http.User.IdObligatorio();
        var datos = tokens.LeerTemporal(s.Token, PropositoMfa)?.Split('|');
        if (datos is not [var uid, var secreto] || uid != id.ToString()) return Respuestas.Error("El enrolamiento venció. Inicie de nuevo.");
        if (!mfa.VerificarCodigo(secreto, s.Codigo)) return Respuestas.Validacion("codigo", "El código no coincide. Revise la hora del teléfono e intente de nuevo.");
        var u = await db.Usuarios.FirstAsync(x => x.Id == id, ct);
        u.SecretoMfaCifrado = mfa.Cifrar(secreto);
        u.MfaActivo = true;
        await db.SaveChangesAsync(ct);
        permisos.Invalidar(u.Id); // levanta de inmediato la restricción de «MFA obligatorio»
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "mfa.activado", Descripcion: "Verificación en dos pasos activada (TOTP).",
            EntidadTipo: "Usuario", EntidadId: u.Id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DesactivarMfa(SolicitudCodigo s, HttpContext http, SgdiDbContext db, ServicioMfa mfa, IServicioParametros parametros,
        ServicioPermisos permisos, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (await parametros.BooleanoAsync(ClavesParametro.MfaObligatorio, false, ct))
            return Respuestas.Error("La política de la empresa exige la verificación en dos pasos.", 409);
        var u = await db.Usuarios.FirstAsync(x => x.Id == http.User.IdObligatorio(), ct);
        if (!u.MfaActivo || u.SecretoMfaCifrado is null) return Results.NoContent();
        if (!mfa.VerificarCodigo(mfa.Descifrar(u.SecretoMfaCifrado), s.Codigo, u.Id))
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "mfa.desactivacion_fallida", ResultadoEvento.Fallo, SeveridadEvento.Media,
                "Código incorrecto al intentar desactivar la verificación en dos pasos.", "Usuario", u.Id.ToString()), ct);
            if (await RegistrarFalloAsync(u, db, parametros, permisos, bitacora, reloj.GetUtcNow(), ct))
                return Respuestas.Error("Demasiados intentos fallidos: la cuenta se bloqueó unos minutos y se cerró la sesión.", 401);
            return Respuestas.Validacion("codigo", "El código no es válido.");
        }
        u.IntentosFallidos = 0;
        u.MfaActivo = false;
        u.SecretoMfaCifrado = null;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "mfa.desactivado", Severidad: SeveridadEvento.Media,
            Descripcion: "Verificación en dos pasos desactivada por la persona usuaria.", EntidadTipo: "Usuario", EntidadId: u.Id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Sesiones(HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
        => Results.Ok(await ListarSesionesAsync(db, http.User.IdObligatorio(), http.User.SesionId(), reloj.GetUtcNow(), ct));

    internal static async Task<List<SesionDto>> ListarSesionesAsync(SgdiDbContext db, Guid usuarioId, Guid? actual, DateTimeOffset ahora, CancellationToken ct)
    {
        var lista = await db.Sesiones.AsNoTracking().Where(s => s.UsuarioId == usuarioId)
            .OrderByDescending(s => s.UltimoUso).Take(30).ToListAsync(ct);
        return lista.Select(s => new SesionDto(s.Id, s.CreadaEn, s.UltimoUso, s.ExpiraEn, s.Ip, s.Agente, s.Id == actual, s.Activa(ahora), s.MotivoRevocacion)).ToList();
    }

    private static async Task<IResult> RevocarSesion(Guid id, HttpContext http, SgdiDbContext db, ServicioPermisos permisos, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        var s = await db.Sesiones.FirstOrDefaultAsync(x => x.Id == id && x.UsuarioId == http.User.IdObligatorio(), ct);
        if (s is null) return Respuestas.NoEncontrado("La sesión");
        if (s.RevocadaEn is null)
        {
            s.RevocadaEn = reloj.GetUtcNow();
            s.MotivoRevocacion = "Cerrada desde Mi perfil";
            await db.SaveChangesAsync(ct);
            permisos.InvalidarSesion(s.Id);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "sesion.revocada", Descripcion: "Sesión cerrada por su titular.",
                EntidadTipo: "Sesion", EntidadId: s.Id.ToString()), ct);
        }
        return Results.NoContent();
    }
}
