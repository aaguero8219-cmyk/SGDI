using System.Security.Claims;
using Microsoft.IdentityModel.JsonWebTokens;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Web;

public sealed class OpcionesJwt
{
    public string Emisor { get; set; } = "sgdi";
    public string Audiencia { get; set; } = "sgdi-web";
    /// <summary>Clave HMAC de al menos 32 bytes. Va en user-secrets o variables de entorno, nunca en el repositorio.</summary>
    public string Clave { get; set; } = "";

    public SymmetricSecurityKey Llave() => new(Encoding.UTF8.GetBytes(Clave));
}

public sealed record TokenEmitido(string Token, DateTimeOffset ExpiraEn, string Renovacion, Guid SesionId);

/// <summary>Emite tokens de acceso cortos y administra sesiones con token de renovación rotativo.</summary>
public sealed class ServicioTokens(OpcionesJwt jwt, SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj, IDataProtectionProvider proteccion)
{
    public const string Cookie = "sgdi_renovacion";
    private static readonly TimeSpan Gracia = TimeSpan.FromSeconds(30);
    private readonly ITimeLimitedDataProtector _desafios = proteccion.CreateProtector("Sgdi.Desafio.v1").ToTimeLimitedDataProtector();

    public async Task<TokenEmitido> AbrirSesionAsync(Usuario u, string? ip, string? agente, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var horas = await parametros.EnteroAsync(ClavesParametro.HorasRenovacion, 12, ct);
        var maximo = await parametros.EnteroAsync(ClavesParametro.SesionesSimultaneas, 5, ct);

        // Límite de sesiones simultáneas: se cierran las más antiguas.
        var activas = await db.Sesiones.Where(s => s.UsuarioId == u.Id && s.RevocadaEn == null && s.ExpiraEn > ahora)
            .OrderBy(s => s.UltimoUso).ToListAsync(ct);
        foreach (var vieja in activas.Take(Math.Max(0, activas.Count - maximo + 1)))
        {
            vieja.RevocadaEn = ahora;
            vieja.MotivoRevocacion = "Límite de sesiones simultáneas";
        }

        var renovacion = Huellas.TokenAleatorio();
        var sesion = new Sesion
        {
            UsuarioId = u.Id,
            HuellaRenovacion = Huellas.Sha256(renovacion),
            CreadaEn = ahora,
            UltimoUso = ahora,
            ExpiraEn = ahora.AddHours(horas),
            Ip = ip,
            Agente = agente,
        };
        db.Sesiones.Add(sesion);
        await db.SaveChangesAsync(ct);
        var (token, expira) = await AccesoAsync(u, sesion.Id, ct);
        return new TokenEmitido(token, expira, renovacion, sesion.Id);
    }

    public enum EstadoRenovacion { Ok, NoValida, Reutilizada }

    /// <summary>Rota el token de renovación. Si se presenta uno ya rotado fuera de la gracia, se revoca la sesión (robo probable).</summary>
    public async Task<(EstadoRenovacion estado, TokenEmitido? token, Sesion? sesion)> RenovarAsync(string renovacion, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var huella = Huellas.Sha256(renovacion);
        var sesion = await db.Sesiones.Include(s => s.Usuario).FirstOrDefaultAsync(s => s.HuellaRenovacion == huella, ct);
        if (sesion is null)
        {
            var reusada = await db.Sesiones.Include(s => s.Usuario).FirstOrDefaultAsync(s => s.HuellaAnterior == huella, ct);
            if (reusada is null || !reusada.Activa(ahora)) return (EstadoRenovacion.NoValida, null, reusada);
            if (reusada.RotadaEn is { } r && ahora - r <= Gracia) sesion = reusada; // pestañas simultáneas
            else
            {
                reusada.RevocadaEn = ahora;
                reusada.MotivoRevocacion = "Reutilización de token de renovación";
                await db.SaveChangesAsync(ct);
                return (EstadoRenovacion.Reutilizada, null, reusada);
            }
        }
        if (!sesion.Activa(ahora) || sesion.Usuario is not { Activo: true }) return (EstadoRenovacion.NoValida, null, sesion);

        var nuevo = Huellas.TokenAleatorio();
        sesion.HuellaAnterior = sesion.HuellaRenovacion;
        sesion.HuellaRenovacion = Huellas.Sha256(nuevo);
        sesion.RotadaEn = ahora;
        sesion.UltimoUso = ahora;
        await db.SaveChangesAsync(ct);
        var (token, expira) = await AccesoAsync(sesion.Usuario, sesion.Id, ct);
        return (EstadoRenovacion.Ok, new TokenEmitido(token, expira, nuevo, sesion.Id), sesion);
    }

    private async Task<(string, DateTimeOffset)> AccesoAsync(Usuario u, Guid sesionId, CancellationToken ct)
    {
        var minutos = await parametros.EnteroAsync(ClavesParametro.MinutosToken, 10, ct);
        var ahora = reloj.GetUtcNow();
        var expira = ahora.AddMinutes(minutos);
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = jwt.Emisor,
            Audience = jwt.Audiencia,
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, u.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.UniqueName, u.NombreUsuario),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.CreateVersion7().ToString()),
                new Claim(Reclamos.Nombre, u.NombreCompleto),
                new Claim(Reclamos.Sesion, sesionId.ToString()),
                new Claim(Reclamos.Sello, u.SelloSeguridad.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ]),
            IssuedAt = ahora.UtcDateTime,
            NotBefore = ahora.UtcDateTime,
            Expires = expira.UtcDateTime,
            SigningCredentials = new SigningCredentials(jwt.Llave(), SecurityAlgorithms.HmacSha256),
        };
        return (new JsonWebTokenHandler().CreateToken(descriptor), expira);
    }

    /// <summary>Desafío de MFA de 5 minutos: prueba que la contraseña ya se validó, sin abrir sesión.</summary>
    public string Desafio(Guid usuarioId) => _desafios.Protect(usuarioId.ToString(), TimeSpan.FromMinutes(5));

    public Guid? LeerDesafio(string desafio)
    {
        try { return Guid.Parse(_desafios.Unprotect(desafio)); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
        catch (FormatException) { return null; }
    }

    /// <summary>Secreto MFA en proceso de enrolamiento (aún no confirmado), viaja protegido y vence en 10 minutos.</summary>
    public string ProtegerTemporal(string valor, string proposito) => proteccion.CreateProtector(proposito).ToTimeLimitedDataProtector().Protect(valor, TimeSpan.FromMinutes(10));

    public string? LeerTemporal(string valor, string proposito)
    {
        try { return proteccion.CreateProtector(proposito).ToTimeLimitedDataProtector().Unprotect(valor); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
    }

    /// <summary>Siempre Secure, salvo HTTP directo a localhost (desarrollo sin certificado).</summary>
    private static bool Segura(HttpContext http) => http.Request.IsHttps || !string.Equals(http.Request.Host.Host, "localhost", StringComparison.OrdinalIgnoreCase);

    public static void EscribirCookie(HttpContext http, string renovacion, DateTimeOffset expira) =>
        http.Response.Cookies.Append(Cookie, renovacion, new CookieOptions
        {
            HttpOnly = true,
            Secure = Segura(http),
            SameSite = SameSiteMode.Strict,
            Path = "/api/auth",
            Expires = expira,
            IsEssential = true,
        });

    public static void BorrarCookie(HttpContext http) =>
        http.Response.Cookies.Delete(Cookie, new CookieOptions { Path = "/api/auth", Secure = Segura(http), SameSite = SameSiteMode.Strict, HttpOnly = true });
}
