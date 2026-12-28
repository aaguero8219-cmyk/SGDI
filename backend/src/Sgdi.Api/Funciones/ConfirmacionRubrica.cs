using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Confirmación reforzada por RÚBRICA (sin el agente de escritorio): la persona confirma el cambio sensible pasando su
/// tarjeta por el ingreso con firma de RÚBRICA en una ventana aparte. Si la cédula que devuelve RÚBRICA es la de la cuenta
/// que pidió el cambio, la sesión de confirmación queda completada y el navegador repite la solicitud como con el agente.
/// </summary>
public static class ConfirmacionRubrica
{
    internal const string Cookie = "sgdi_oidc_confirmar";
    private const string Proposito = "Sgdi.Oidc.Confirmar.v1";

    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapPost("/api/firma-digital/sesiones/{id:guid}/rubrica", Preparar).RequireAuthorization().AddEndpointFilter(Autenticacion.SoloJson)
            .WithTags("Firma digital");

    private static async Task<IResult> Preparar(Guid id, HttpContext http, SgdiDbContext db, IConfiguration config, IDataProtectionProvider proteccion, TimeProvider reloj, CancellationToken ct)
    {
        if (!Oidc.Proveedores(config).Any(x => x.Id == Oidc.IdRubrica)) return Respuestas.Error("La confirmación con RÚBRICA no está configurada.", 409);
        var yo = http.User.IdObligatorio();
        var s = await db.SesionesFirma.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Tipo == TipoSesionFirma.Confirmacion && x.UsuarioId == yo, ct);
        if (s is null) return Respuestas.NoEncontrado("La confirmación");
        if (s.Estado != EstadoSesionFirma.Pendiente || s.VenceEn <= reloj.GetUtcNow()) return Respuestas.Error("La confirmación venció o ya se atendió. Repita el cambio.", 409);
        var boleto = proteccion.CreateProtector(Proposito).ToTimeLimitedDataProtector().Protect($"{s.Id}|{yo}", TimeSpan.FromMinutes(2));
        http.Response.Cookies.Append(Cookie, boleto, new CookieOptions
        {
            HttpOnly = true, Secure = http.Request.IsHttps, SameSite = SameSiteMode.Strict, Path = "/api/auth/oidc", MaxAge = TimeSpan.FromMinutes(2), IsEssential = true,
        });
        return Results.Ok(new { url = $"/api/auth/oidc/{Oidc.IdRubrica}/iniciar?confirmar=1" });
    }

    /// <summary>Lee y borra la cookie: la sesión de confirmación y la cuenta que la pidió, o nulo si venció o fue alterada.</summary>
    internal static (Guid Sesion, Guid Usuario)? LeerBoleto(HttpContext http, IDataProtectionProvider proteccion)
    {
        if (!http.Request.Cookies.TryGetValue(Cookie, out var v) || string.IsNullOrEmpty(v)) return null;
        http.Response.Cookies.Delete(Cookie, new CookieOptions { Path = "/api/auth/oidc", Secure = http.Request.IsHttps, SameSite = SameSiteMode.Strict, HttpOnly = true });
        try
        {
            var partes = proteccion.CreateProtector(Proposito).ToTimeLimitedDataProtector().Unprotect(v).Split('|');
            return partes.Length == 2 && Guid.TryParse(partes[0], out var s) && Guid.TryParse(partes[1], out var u) ? (s, u) : null;
        }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
    }

    /// <summary>Página mínima para la ventana de RÚBRICA: el navegador original sigue consultando el estado de la sesión.</summary>
    internal static IResult Pagina(bool ok, string mensaje)
    {
        var html = $"""
            <!DOCTYPE html><html lang="es"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>{(ok ? "Confirmado" : "No se confirmó")} · SGDI</title></head>
            <body><main><h1>{(ok ? "Cambio confirmado" : "No se pudo confirmar")}</h1><p>{WebUtility.HtmlEncode(mensaje)}</p>
            <p>Ya puede cerrar esta ventana y volver al SGDI.</p></main></body></html>
            """;
        return Results.Content(html, "text/html; charset=utf-8", statusCode: ok ? 200 : 403);
    }

    /// <summary>La cédula que devolvió RÚBRICA debe ser la de la cuenta que pidió el cambio; entonces la sesión queda completada.</summary>
    internal static async Task<IResult> CompletarAsync(Guid sesionId, Guid usuarioId, string? cedula, string? serie, SgdiDbContext db, IRegistroBitacora bitacora,
        DateTimeOffset ahora, CancellationToken ct)
    {
        async Task<IResult> Negar(string motivo, string publico)
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "confirmacion.invalida", ResultadoEvento.Denegado, SeveridadEvento.Alta,
                $"Confirmación con RÚBRICA rechazada: {motivo}.", "SesionFirmaDigital", sesionId.ToString(), Detalle: new { medio = "rubrica", serie }), ct);
            return Pagina(false, publico);
        }
        var id = Identificaciones.Normalizar(cedula);
        if (id is null) return await Negar("RÚBRICA no devolvió la cédula", "No se recibió el número de identificación del certificado.");
        var propia = await db.Usuarios.AsNoTracking().Where(u => u.Id == usuarioId).Select(u => u.Identificacion).FirstOrDefaultAsync(ct);
        if (propia is null || propia != id) return await Negar("la tarjeta no es de quien hace el cambio", "La tarjeta no corresponde a la persona que solicitó el cambio.");
        var filas = await db.SesionesFirma.Where(x => x.Id == sesionId && x.Tipo == TipoSesionFirma.Confirmacion && x.UsuarioId == usuarioId
                && x.Estado == EstadoSesionFirma.Pendiente && x.VenceEn > ahora)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.Estado, EstadoSesionFirma.Completada), ct);
        if (filas != 1) return await Negar("la sesión venció o ya se atendió", "La confirmación venció o ya se atendió. Repita el cambio.");
        var descripcion = await db.SesionesFirma.AsNoTracking().Where(x => x.Id == sesionId).Select(x => new { x.Descripcion, x.Accion }).FirstAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "confirmacion.tarjeta", Severidad: SeveridadEvento.Media,
            Descripcion: $"Cambio confirmado con tarjeta por RÚBRICA: {descripcion.Descripcion}", EntidadTipo: "SesionFirmaDigital", EntidadId: sesionId.ToString(),
            Detalle: new { descripcion.Accion, serie, medio = "rubrica" }), ct);
        return Pagina(true, "Su tarjeta confirmó el cambio.");
    }
}
