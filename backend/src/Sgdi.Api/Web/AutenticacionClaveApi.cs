using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Sgdi.Dominio.Integraciones;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Integraciones;

namespace Sgdi.Api.Web;

/// <summary>
/// Autenticación de sistemas conectados con clave de API: <c>Authorization: Bearer sgdi_…</c> o <c>X-Api-Key: sgdi_…</c>.
/// La identidad es la cuenta de servicio del cliente: sus roles y los accesos por documento aplican igual que a una persona.
/// Las claves SCIM solo sirven en /scim y las de API nunca en /scim.
/// </summary>
public sealed class AutenticacionClaveApi(IOptionsMonitor<AuthenticationSchemeOptions> opciones, ILoggerFactory log, UrlEncoder codificador, SgdiDbContext db, TimeProvider reloj)
    : AuthenticationHandler<AuthenticationSchemeOptions>(opciones, log, codificador)
{
    public const string Esquema = "ClaveApi";
    public const string ReclamoCliente = "cliente_api";
    public const string ReclamoTipo = "tipo_cliente";

    public static string? ClaveDe(HttpRequest r)
    {
        var x = r.Headers["X-Api-Key"].ToString();
        if (x.StartsWith("sgdi_", StringComparison.Ordinal)) return x;
        var a = r.Headers.Authorization.ToString();
        if (a.StartsWith("Bearer sgdi_", StringComparison.Ordinal)) return a["Bearer ".Length..];
        // Los clientes CMIS solo saben de usuario y contraseña: en /cmis la clave va como contraseña (Basic).
        if (r.Path.StartsWithSegments("/cmis") && a.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var par = Encoding.UTF8.GetString(Convert.FromBase64String(a[6..].Trim()));
                var i = par.IndexOf(':', StringComparison.Ordinal);
                if (i >= 0 && par[(i + 1)..].StartsWith("sgdi_", StringComparison.Ordinal)) return par[(i + 1)..];
            }
            catch (FormatException) { }
        }
        return null;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var clave = ClaveDe(Request);
        if (clave is null) return AuthenticateResult.NoResult();
        var prefijo = ClavesApi.PrefijoDe(clave);
        if (prefijo is null) return AuthenticateResult.Fail("Clave con formato inválido.");
        var c = await db.ClientesApi.FirstOrDefaultAsync(x => x.Prefijo == prefijo, Context.RequestAborted);
        if (c is null || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(c.HuellaClave), Encoding.ASCII.GetBytes(ClavesApi.Huella(clave))))
            return AuthenticateResult.Fail("Clave de API inválida.");
        var ahora = reloj.GetUtcNow();
        if (!c.Activo || c.VenceEn is { } v && v <= ahora) return AuthenticateResult.Fail("La clave está desactivada o vencida.");
        var ip = Context.Connection.RemoteIpAddress;
        if (!ClavesApi.IpPermitida(c.IpsPermitidas, ip)) return AuthenticateResult.Fail("La dirección de origen no está permitida para esta clave.");
        var esScim = Request.Path.StartsWithSegments("/scim");
        if (esScim != (c.Tipo == TipoClienteApi.Scim)) return AuthenticateResult.Fail(esScim ? "Esta clave no es de aprovisionamiento SCIM." : "Una clave SCIM solo sirve para /scim.");
        var u = await db.Usuarios.AsNoTracking().Where(x => x.Id == c.UsuarioServicioId).Select(x => new { x.Id, x.NombreUsuario, x.Activo, x.SelloSeguridad }).FirstOrDefaultAsync(Context.RequestAborted);
        if (u is null || !u.Activo) return AuthenticateResult.Fail("La cuenta de servicio está desactivada.");
        // Último uso, como máximo una vez por minuto (evita escribir en cada solicitud).
        if (c.UltimoUso is null || ahora - c.UltimoUso > TimeSpan.FromMinutes(1))
        {
            c.UltimoUso = ahora;
            c.UltimaIp = ip?.ToString();
            await db.SaveChangesAsync(Context.RequestAborted);
        }
        var id = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, u.Id.ToString()), new Claim("unique_name", u.NombreUsuario), new Claim(ClaimTypes.Name, u.NombreUsuario),
            new Claim(ReclamoCliente, c.Id.ToString()), new Claim(ReclamoTipo, c.Tipo.ToString()),
        ], Esquema, "unique_name", ClaimTypes.Role);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(id), Esquema));
    }
}
