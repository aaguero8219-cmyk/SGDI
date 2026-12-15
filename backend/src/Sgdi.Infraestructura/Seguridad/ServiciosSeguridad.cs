using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using OtpNet;
using QRCoder;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Infraestructura.Seguridad;

/// <summary>
/// Hash de contraseñas (PBKDF2-HMAC-SHA512 de ASP.NET Core Identity, 210 000 iteraciones según OWASP) y política parametrizable.
/// Los hashes con menos iteraciones se rehacen solos en el siguiente ingreso correcto.
/// </summary>
public sealed class ServicioContrasenas(IServicioParametros parametros)
{
    public const int Iteraciones = 210_000;
    private readonly PasswordHasher<Usuario> _hasher = new(Microsoft.Extensions.Options.Options.Create(new PasswordHasherOptions { IterationCount = Iteraciones }));

    public string Hash(Usuario u, string contrasena) => _hasher.HashPassword(u, contrasena);

    public bool Verificar(Usuario u, string contrasena, out bool rehash)
    {
        rehash = false;
        if (string.IsNullOrEmpty(u.HashContrasena)) return false;
        var r = _hasher.VerifyHashedPassword(u, u.HashContrasena, contrasena);
        rehash = r == PasswordVerificationResult.SuccessRehashNeeded;
        return r != PasswordVerificationResult.Failed;
    }

    /// <summary>Valida la contraseña contra la política vigente. Devuelve la lista de incumplimientos.</summary>
    public async Task<IReadOnlyList<string>> ValidarPoliticaAsync(string contrasena, Usuario? u, CancellationToken ct)
    {
        var errores = new List<string>();
        var min = await parametros.EnteroAsync(ClavesParametro.LongitudMinima, 12, ct);
        if (contrasena.Length < min) errores.Add($"Debe tener al menos {min} caracteres.");
        if (await parametros.BooleanoAsync(ClavesParametro.RequiereMayuscula, true, ct) && (!contrasena.Any(char.IsUpper) || !contrasena.Any(char.IsLower)))
            errores.Add("Debe combinar mayúsculas y minúsculas.");
        if (await parametros.BooleanoAsync(ClavesParametro.RequiereNumero, true, ct) && !contrasena.Any(char.IsDigit))
            errores.Add("Debe incluir al menos un número.");
        if (await parametros.BooleanoAsync(ClavesParametro.RequiereSimbolo, true, ct) && contrasena.All(char.IsLetterOrDigit))
            errores.Add("Debe incluir al menos un símbolo.");
        if (u is not null)
        {
            var bajo = contrasena.ToLowerInvariant();
            if (bajo.Contains(u.NombreUsuario.ToLowerInvariant()) || bajo.Contains(u.Correo.Split('@')[0].ToLowerInvariant()))
                errores.Add("No puede contener el usuario ni el correo.");
        }
        return errores;
    }

    /// <summary>Contraseña temporal aleatoria que cumple cualquier política razonable.</summary>
    public static string Temporal()
    {
        const string may = "ABCDEFGHJKLMNPQRSTUVWXYZ", min = "abcdefghijkmnpqrstuvwxyz", num = "23456789", sim = "!@#$%*-_+?";
        var todos = may + min + num + sim;
        var c = new char[16];
        c[0] = may[RandomNumberGenerator.GetInt32(may.Length)];
        c[1] = min[RandomNumberGenerator.GetInt32(min.Length)];
        c[2] = num[RandomNumberGenerator.GetInt32(num.Length)];
        c[3] = sim[RandomNumberGenerator.GetInt32(sim.Length)];
        for (var i = 4; i < c.Length; i++) c[i] = todos[RandomNumberGenerator.GetInt32(todos.Length)];
        RandomNumberGenerator.Shuffle(c.AsSpan());
        return new string(c);
    }
}

/// <summary>Verificación en dos pasos con TOTP (RFC 6238). El secreto se guarda cifrado con Data Protection.</summary>
public sealed class ServicioMfa(IDataProtectionProvider proteccion, IServicioParametros parametros, Microsoft.Extensions.Caching.Memory.IMemoryCache? usados = null)
{
    private readonly IDataProtector _protector = proteccion.CreateProtector("Sgdi.Mfa.v1");

    public string NuevoSecreto() => Base32Encoding.ToString(KeyGeneration.GenerateRandomKey(20));
    public string Cifrar(string secreto) => _protector.Protect(secreto);
    public string Descifrar(string cifrado) => _protector.Unprotect(cifrado);

    /// <param name="usuario">Si se indica, un mismo código no se acepta dos veces para esa persona (anti-repetición).</param>
    public bool VerificarCodigo(string secretoBase32, string codigo, Guid? usuario = null)
    {
        codigo = new string(codigo.Where(char.IsDigit).ToArray());
        if (codigo.Length != 6) return false;
        var totp = new Totp(Base32Encoding.ToBytes(secretoBase32));
        // Tolera un intervalo de desfase de reloj hacia atrás o adelante.
        if (!totp.VerifyTotp(codigo, out var paso, new VerificationWindow(1, 1))) return false;
        if (usuario is null || usados is null) return true;
        // El código vale ~90 s: se recuerda el paso usado por ese lapso para que no se pueda reutilizar (por ejemplo, uno visto por encima del hombro).
        var llave = $"totp:{usuario}:{paso}";
        if (usados.TryGetValue(llave, out _)) return false;
        usados.Set(llave, true, TimeSpan.FromMinutes(3));
        return true;
    }

    public async Task<(string uri, string qrSvg)> EnlaceAsync(Usuario u, string secreto, CancellationToken ct)
    {
        var emisor = await parametros.TextoAsync(ClavesParametro.MfaEmisor, ct) ?? "SGDI";
        var uri = $"otpauth://totp/{Uri.EscapeDataString(emisor)}:{Uri.EscapeDataString(u.NombreUsuario)}?secret={secreto}&issuer={Uri.EscapeDataString(emisor)}&digits=6&period=30";
        using var gen = new QRCodeGenerator();
        using var datos = gen.CreateQrCode(uri, QRCodeGenerator.ECCLevel.M);
        var svg = new SvgQRCode(datos).GetGraphic(5);
        return (uri, svg);
    }
}

public sealed record EstadoSeguridad(bool Activo, int Sello, IReadOnlySet<string> Permisos, IReadOnlyList<string> Roles,
    bool DebeCambiarContrasena = false, DateTimeOffset? ContrasenaCambiadaEn = null, bool MfaActivo = false);

/// <summary>
/// Resuelve los permisos efectivos de cada usuario (unión de sus roles vigentes) con caché corta.
/// Los permisos NO viajan en el token: un cambio de rol o una baja surten efecto de inmediato.
/// </summary>
public sealed class ServicioPermisos(IServiceScopeFactory fabrica, IMemoryCache cache, TimeProvider reloj)
{
    private static string Llave(Guid id) => $"seguridad:{id}";
    private static string LlaveSesion(Guid id) => $"sesion:{id}";

    public async Task<EstadoSeguridad> EstadoAsync(Guid usuarioId, CancellationToken ct = default)
    {
        var r = await cache.GetOrCreateAsync(Llave(usuarioId), async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60);
            await using var alcance = fabrica.CreateAsyncScope();
            var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
            var ahora = reloj.GetUtcNow();
            var u = await db.Usuarios.AsNoTracking().Where(x => x.Id == usuarioId)
                .Select(x => new { x.Activo, x.SelloSeguridad, x.DebeCambiarContrasena, x.ContrasenaCambiadaEn, x.MfaActivo }).FirstOrDefaultAsync(ct);
            if (u is null) return new EstadoSeguridad(false, 0, new HashSet<string>(), []);
            var roles = await db.UsuariosRoles.AsNoTracking()
                .Where(ur => ur.UsuarioId == usuarioId && ur.Rol!.Activo && (ur.VigenteHasta == null || ur.VigenteHasta > ahora))
                .Select(ur => new { ur.Rol!.Codigo, Permisos = ur.Rol.Permisos.Select(p => p.PermisoCodigo) })
                .ToListAsync(ct);
            return new EstadoSeguridad(u.Activo, u.SelloSeguridad,
                roles.SelectMany(r => r.Permisos).ToHashSet(StringComparer.Ordinal),
                roles.Select(r => r.Codigo).ToList(), u.DebeCambiarContrasena, u.ContrasenaCambiadaEn, u.MfaActivo);
        });
        return r!;
    }

    public async Task<bool> SesionActivaAsync(Guid sesionId, CancellationToken ct = default)
    {
        return await cache.GetOrCreateAsync(LlaveSesion(sesionId), async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30);
            await using var alcance = fabrica.CreateAsyncScope();
            var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
            var ahora = reloj.GetUtcNow();
            return await db.Sesiones.AsNoTracking().AnyAsync(s => s.Id == sesionId && s.RevocadaEn == null && s.ExpiraEn > ahora, ct);
        });
    }

    public void Invalidar(Guid usuarioId) => cache.Remove(Llave(usuarioId));
    public void InvalidarSesion(Guid sesionId) => cache.Remove(LlaveSesion(sesionId));

    /// <summary>Al cambiar los permisos de un rol se invalidan todos sus usuarios.</summary>
    public async Task InvalidarRolAsync(SgdiDbContext db, Guid rolId, CancellationToken ct)
    {
        var ids = await db.UsuariosRoles.Where(x => x.RolId == rolId).Select(x => x.UsuarioId).ToListAsync(ct);
        foreach (var id in ids) Invalidar(id);
    }
}

public static class Huellas
{
    public static string Sha256(string valor) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(valor)));
    public static string TokenAleatorio(int bytes = 48) => Base64UrlEncode(RandomNumberGenerator.GetBytes(bytes));
    private static string Base64UrlEncode(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
