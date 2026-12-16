using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Infraestructura.Notificaciones;

/// <summary>
/// Web Push sin dependencias externas: cifrado del mensaje según RFC 8291 (aes128gcm, RFC 8188) y firma VAPID según RFC 8292
/// (JWT ES256). El servicio push del navegador solo ve bytes cifrados; únicamente el dispositivo suscrito puede leerlos.
/// </summary>
public static class CifradoWebPush
{
    private const int TamanoRegistro = 4096;

    public static string Base64Url(byte[] datos) => Convert.ToBase64String(datos).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] DesdeBase64Url(string texto)
    {
        var t = texto.Trim().Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(t.PadRight(t.Length + (4 - t.Length % 4) % 4, '='));
    }

    /// <summary>Punto público P-256 sin comprimir (0x04 || X || Y).</summary>
    public static byte[] PuntoPublico(ECParameters p) => [0x04, .. p.Q.X!, .. p.Q.Y!];

    public static ECParameters Parametros(byte[] punto, byte[]? privada = null)
    {
        if (punto.Length != 65 || punto[0] != 0x04) throw new ArgumentException("La llave pública debe ser un punto P-256 sin comprimir (65 bytes).");
        return new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = punto[1..33], Y = punto[33..65] }, D = privada };
    }

    /// <summary>Cuerpo cifrado (aes128gcm) para la suscripción. <paramref name="efimera"/> y <paramref name="sal"/> solo se fijan en pruebas.</summary>
    public static byte[] Cifrar(byte[] mensaje, byte[] p256dh, byte[] auth, ECDiffieHellman? efimera = null, byte[]? sal = null)
    {
        if (auth.Length != 16) throw new ArgumentException("El secreto de autenticación debe tener 16 bytes.");
        using var navegador = ECDiffieHellman.Create(Parametros(p256dh));
        var propia = efimera ?? ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        try
        {
            var publicaServidor = PuntoPublico(propia.ExportParameters(false));
            var secreto = propia.DeriveRawSecretAgreement(navegador.PublicKey);
            sal ??= RandomNumberGenerator.GetBytes(16);
            // RFC 8291 §3.4: IKM = HKDF(auth, ecdh, "WebPush: info" || 0 || ua_public || as_public)
            var info = Encoding.ASCII.GetBytes("WebPush: info\0").Concat(p256dh).Concat(publicaServidor).ToArray();
            var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, secreto, 32, auth, info);
            var cek = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 16, sal, Encoding.ASCII.GetBytes("Content-Encoding: aes128gcm\0"));
            var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 12, sal, Encoding.ASCII.GetBytes("Content-Encoding: nonce\0"));
            // Un solo registro: el mensaje seguido del delimitador de último registro (0x02).
            var plano = new byte[mensaje.Length + 1];
            mensaje.CopyTo(plano, 0);
            plano[^1] = 0x02;
            if (plano.Length + 16 > TamanoRegistro) throw new ArgumentException("El mensaje push es demasiado grande.");
            var cifrado = new byte[plano.Length];
            var etiqueta = new byte[16];
            using (var gcm = new AesGcm(cek, 16)) gcm.Encrypt(nonce, plano, cifrado, etiqueta);
            // Encabezado RFC 8188: sal (16) || rs (4, big endian) || idlen (1) || keyid (llave pública del servidor).
            var cuerpo = new byte[16 + 4 + 1 + publicaServidor.Length + cifrado.Length + etiqueta.Length];
            sal.CopyTo(cuerpo, 0);
            cuerpo[16] = 0; cuerpo[17] = 0; cuerpo[18] = TamanoRegistro >> 8; cuerpo[19] = TamanoRegistro & 0xFF;
            cuerpo[20] = (byte)publicaServidor.Length;
            publicaServidor.CopyTo(cuerpo, 21);
            cifrado.CopyTo(cuerpo, 21 + publicaServidor.Length);
            etiqueta.CopyTo(cuerpo, 21 + publicaServidor.Length + cifrado.Length);
            return cuerpo;
        }
        finally
        {
            if (efimera is null) propia.Dispose();
        }
    }

    /// <summary>Encabezado Authorization VAPID («vapid t=JWT, k=llave») para el origen del servicio push.</summary>
    public static string Vapid(string endpoint, ECDsa firma, byte[] clavePublica, string sujeto, DateTimeOffset ahora)
    {
        var uri = new Uri(endpoint);
        var aud = $"{uri.Scheme}://{uri.Authority}";
        var cabecera = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { typ = "JWT", alg = "ES256" }));
        var cuerpo = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { aud, exp = ahora.AddHours(12).ToUnixTimeSeconds(), sub = sujeto }));
        var firmado = $"{cabecera}.{cuerpo}";
        var s = firma.SignData(Encoding.ASCII.GetBytes(firmado), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"vapid t={firmado}.{Base64Url(s)}, k={Base64Url(clavePublica)}";
    }

    /// <summary>
    /// Solo se aceptan suscripciones de los servicios push de los navegadores: así el servidor nunca hace solicitudes a direcciones
    /// arbitrarias que alguien registre como «suscripción».
    /// </summary>
    public static bool EndpointPermitido(string endpoint)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || !u.IsDefaultPort) return false;
        var h = u.Host.ToLowerInvariant();
        return h is "fcm.googleapis.com" or "android.googleapis.com" or "updates.push.services.mozilla.com" or "web.push.apple.com"
            || h.EndsWith(".push.services.mozilla.com", StringComparison.Ordinal) || h.EndsWith(".notify.windows.com", StringComparison.Ordinal)
            || h.EndsWith(".push.apple.com", StringComparison.Ordinal);
    }
}

/// <summary>Llaves VAPID del servidor (se crean la primera vez) y envío a las suscripciones.</summary>
public sealed class ServicioPush(IServiceScopeFactory fabrica, IDataProtectionProvider proteccion, IHttpClientFactory http, ILogger<ServicioPush> log)
{
    public const string ClienteHttp = "push";
    private const string Proposito = "Sgdi.Push.Vapid.v1";
    private static readonly Guid IdClave = new("5d0a91d0-7c1e-4b55-9a77-0000000000a1");
    private readonly SemaphoreSlim _cerrojo = new(1, 1);
    private (byte[] Publica, ECParameters Privada)? _llaves;

    /// <summary>Llave pública VAPID en base64url (la que el navegador usa como applicationServerKey).</summary>
    public async Task<string> ClavePublicaAsync(CancellationToken ct) => CifradoWebPush.Base64Url((await LlavesAsync(ct)).Publica);

    private async Task<(byte[] Publica, ECParameters Privada)> LlavesAsync(CancellationToken ct)
    {
        if (_llaves is { } ya) return ya;
        await _cerrojo.WaitAsync(ct);
        try
        {
            if (_llaves is { } ya2) return ya2;
            await using var alcance = fabrica.CreateAsyncScope();
            var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
            var protector = proteccion.CreateProtector(Proposito);
            var fila = await db.ClavesVapid.AsNoTracking().FirstOrDefaultAsync(x => x.Id == IdClave, ct);
            if (fila is null)
            {
                using var nueva = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                var p = nueva.ExportParameters(true);
                fila = new ClaveVapid
                {
                    Id = IdClave, ClavePublica = CifradoWebPush.Base64Url(CifradoWebPush.PuntoPublico(p)),
                    ClavePrivadaProtegida = protector.Protect(CifradoWebPush.Base64Url(p.D!)),
                };
                db.ClavesVapid.Add(fila);
                try { await db.SaveChangesAsync(ct); }
                catch (DbUpdateException)
                {
                    // Otra instancia la creó al mismo tiempo: vale la suya.
                    db.ChangeTracker.Clear();
                    fila = await db.ClavesVapid.AsNoTracking().FirstAsync(x => x.Id == IdClave, ct);
                }
            }
            var publica = CifradoWebPush.DesdeBase64Url(fila.ClavePublica);
            var privada = CifradoWebPush.Parametros(publica, CifradoWebPush.DesdeBase64Url(protector.Unprotect(fila.ClavePrivadaProtegida)));
            _llaves = (publica, privada);
            return _llaves.Value;
        }
        finally { _cerrojo.Release(); }
    }

    public enum Resultado { Enviado, Vencida, Fallo }

    /// <summary>Envía el mensaje a una suscripción. «Vencida»: el navegador la dio de baja (404/410) y hay que borrarla.</summary>
    public async Task<Resultado> EnviarAsync(SuscripcionPush s, object mensaje, string sujeto, CancellationToken ct)
    {
        if (!CifradoWebPush.EndpointPermitido(s.Endpoint)) return Resultado.Vencida;
        var (publica, privada) = await LlavesAsync(ct);
        byte[] cuerpo;
        try { cuerpo = CifradoWebPush.Cifrar(JsonSerializer.SerializeToUtf8Bytes(mensaje), CifradoWebPush.DesdeBase64Url(s.P256dh), CifradoWebPush.DesdeBase64Url(s.Auth)); }
        catch (Exception ex) when (ex is ArgumentException or FormatException or CryptographicException) { return Resultado.Vencida; }
        using var firma = ECDsa.Create(privada);
        using var req = new HttpRequestMessage(HttpMethod.Post, s.Endpoint) { Content = new ByteArrayContent(cuerpo) };
        req.Content.Headers.ContentType = new("application/octet-stream");
        req.Content.Headers.ContentEncoding.Add("aes128gcm");
        req.Headers.TryAddWithoutValidation("TTL", "86400");
        req.Headers.TryAddWithoutValidation("Urgency", "normal");
        req.Headers.TryAddWithoutValidation("Authorization", CifradoWebPush.Vapid(s.Endpoint, firma, publica, sujeto, DateTimeOffset.UtcNow));
        try
        {
            using var r = await http.CreateClient(ClienteHttp).SendAsync(req, ct);
            if (r.IsSuccessStatusCode) return Resultado.Enviado;
            if (r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return Resultado.Vencida;
            log.LogInformation("El servicio push {Servicio} respondió {Estado}.", new Uri(s.Endpoint).Host, (int)r.StatusCode);
            return Resultado.Fallo;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogInformation("No se pudo contactar el servicio push {Servicio}: {Error}", new Uri(s.Endpoint).Host, ex.Message);
            return Resultado.Fallo;
        }
    }

    /// <summary>Sujeto VAPID: la dirección pública del sistema (si no está configurada, una genérica).</summary>
    public static async Task<string> SujetoAsync(IServicioParametros parametros, CancellationToken ct)
        => await parametros.TextoAsync(ClavesParametro.UrlPublica, ct) is { Length: > 0 } url && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? url.TrimEnd('/') : "mailto:sgdi@localhost";
}

/// <summary>
/// Despacha los avisos marcados como push a los dispositivos suscritos. Es el mejor esfuerzo: un aviso que no se pudo
/// entregar en la primera hora se descarta (sigue en la campana y, si corresponde, en el correo).
/// </summary>
public sealed class EnviadorPush(IServiceScopeFactory fabrica, ServicioPush push, ILogger<EnviadorPush> log) : BackgroundService
{
    public const int MaximoFallos = 10;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var enviados = 0;
            try { enviados = await LoteAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al despachar notificaciones push."); }
            await Task.Delay(enviados > 0 ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(5), ct);
        }
    }

    public async Task<int> LoteAsync(CancellationToken ct)
    {
        await using var alcance = fabrica.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
        var lote = await db.Notificaciones.Where(n => n.PushPendiente).OrderBy(n => n.CreadoEn).Take(50).ToListAsync(ct);
        if (lote.Count == 0) return 0;
        // Se reserva antes de enviar: otra instancia no lo repite.
        foreach (var n in lote) n.PushPendiente = false;
        await db.SaveChangesAsync(ct);
        var limite = DateTimeOffset.UtcNow.AddHours(-1);
        var vigentes = lote.Where(n => n.CreadoEn >= limite).ToList();
        if (vigentes.Count == 0) return 0;
        var usuarios = vigentes.Select(n => n.UsuarioId).Distinct().ToList();
        var suscripciones = await db.SuscripcionesPush.Where(s => usuarios.Contains(s.UsuarioId)).ToListAsync(ct);
        if (suscripciones.Count == 0) return 0;
        var sujeto = await ServicioPush.SujetoAsync(alcance.ServiceProvider.GetRequiredService<IServicioParametros>(), ct);
        var enviados = 0;
        foreach (var n in vigentes)
            foreach (var s in suscripciones.Where(x => x.UsuarioId == n.UsuarioId && db.Entry(x).State != EntityState.Deleted))
            {
                var r = await push.EnviarAsync(s, Mensaje(n), sujeto, ct);
                if (r == ServicioPush.Resultado.Enviado) { s.Fallos = 0; s.UltimoEnvio = DateTimeOffset.UtcNow; enviados++; }
                else if (r == ServicioPush.Resultado.Vencida || ++s.Fallos >= MaximoFallos) db.SuscripcionesPush.Remove(s);
            }
        await db.SaveChangesAsync(ct);
        return enviados;
    }

    /// <summary>Lo que muestra el dispositivo: título, texto, a dónde lleva y una etiqueta para no repetir el mismo aviso.</summary>
    public static object Mensaje(Notificacion n) => new { titulo = n.Titulo, mensaje = n.Mensaje, enlace = n.Enlace ?? "/", id = n.Id };
}
