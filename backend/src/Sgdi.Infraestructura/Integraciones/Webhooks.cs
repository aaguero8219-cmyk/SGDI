using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sgdi.Dominio.Integraciones;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Infraestructura.Integraciones;

/// <summary>Claves de API: formato, generación y huella.</summary>
public static class ClavesApi
{
    public static (string Clave, string Prefijo, string Huella) Nueva()
    {
        var prefijo = Convert.ToHexString(RandomNumberGenerator.GetBytes(5)).ToLowerInvariant();
        var secreto = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var clave = $"sgdi_{prefijo}_{secreto}";
        return (clave, prefijo, Huella(clave));
    }

    public static string Huella(string clave) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(clave)));

    public static string? PrefijoDe(string clave)
    {
        var p = clave.Split('_', 3);
        return p.Length == 3 && p[0] == "sgdi" && p[1].Length == 10 ? p[1] : null;
    }

    /// <summary>¿La IP está dentro de alguna red permitida (CIDR o dirección exacta)?</summary>
    public static bool IpPermitida(string? lista, IPAddress? ip)
    {
        if (string.IsNullOrWhiteSpace(lista)) return true;
        if (ip is null) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        foreach (var item in lista.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (IPNetwork.TryParse(item.Contains('/') ? item : item + (item.Contains(':') ? "/128" : "/32"), out var red) && red.Contains(ip)) return true;
        return false;
    }
}

/// <summary>Firma de las entregas: X-Sgdi-Firma: t={unix},v1={hex(HMAC-SHA256(secreto, "{t}.{cuerpo}"))}.</summary>
public static class FirmaWebhook
{
    public static string Calcular(string secreto, long t, string cuerpo)
        => $"t={t},v1={Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secreto), Encoding.UTF8.GetBytes($"{t}.{cuerpo}"))).ToLowerInvariant()}";
}

/// <summary>
/// Destinos de webhooks: solo https (http únicamente si se habilita la red interna para pruebas), sin usuario en la URL y,
/// salvo que se permita, sin direcciones privadas, de bucle o de enlace local (evita usar SGDI para alcanzar la red interna).
/// </summary>
public static class DestinosWebhook
{
    public static string? Validar(string url, bool permitirRedInterna)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !string.IsNullOrEmpty(u.UserInfo)) return "URL no válida.";
        if (u.Scheme != Uri.UriSchemeHttps && !(permitirRedInterna && u.Scheme == Uri.UriSchemeHttp)) return "El destino debe usar HTTPS.";
        return null;
    }

    public static bool Privada(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return true;
        if (ip.AddressFamily == AddressFamily.InterNetworkV6) return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal || ip.IsIPv6Multicast;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || b[0] == 127 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254)
            || (b[0] == 100 && b[1] >= 64 && b[1] <= 127) || b[0] == 0 || b[0] >= 224;
    }

    /// <summary>Cliente que resuelve el nombre y rechaza destinos privados en el momento de conectar (también ante rebinding de DNS).</summary>
    public static HttpClient Cliente(bool permitirRedInterna) => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, Credentials = null, ConnectTimeout = TimeSpan.FromSeconds(8),
        ConnectCallback = async (ctx, ct) =>
        {
            var direcciones = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct);
            var elegida = direcciones.FirstOrDefault(a => permitirRedInterna || !Privada(a))
                ?? throw new HttpRequestException("El destino resuelve a una dirección de red interna, no permitida.");
            var s = new Socket(elegida.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try { await s.ConnectAsync(new IPEndPoint(elegida, ctx.DnsEndPoint.Port), ct); return new NetworkStream(s, ownsSocket: true); }
            catch { s.Dispose(); throw; }
        },
    }) { Timeout = TimeSpan.FromSeconds(10) };
}

/// <summary>Encola entregas cuando la bitácora registra un evento publicable (solo identificadores en el cuerpo).</summary>
public static class PublicadorWebhooks
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task EncolarAsync(SgdiDbContext db, string accion, string? entidadTipo, string? entidadId, DateTimeOffset fecha, CancellationToken ct)
    {
        if (!EventosPublicables.Catalogo.ContainsKey(accion)) return;
        var subs = await db.Webhooks.AsNoTracking().Where(s => s.Activa && ("," + s.Eventos + ",").Contains("," + accion + ","))
            .Select(s => s.Id).ToListAsync(ct);
        if (subs.Count == 0) return;
        foreach (var id in subs)
        {
            var cuerpo = JsonSerializer.Serialize(new { id = Guid.NewGuid(), evento = accion, fecha, entidad = new { tipo = entidadTipo, id = entidadId } }, Json);
            db.EntregasWebhook.Add(new EntregaWebhook { SuscripcionId = id, Evento = accion, Cuerpo = cuerpo, ProximoIntento = fecha });
        }
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Envía las entregas pendientes con reintentos (1, 5 y 30 minutos, 2 y 12 horas). Tras 20 fallos seguidos pausa la suscripción.</summary>
public sealed class EnviadorWebhooks(IServiceScopeFactory fabrica, IConfiguration config, ILogger<EnviadorWebhooks> log) : BackgroundService
{
    private static readonly TimeSpan[] Esperas = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(12)];
    public const int MaximoFallosSeguidos = 20;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await ProcesarAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al procesar webhooks."); }
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
        }
    }

    public async Task<int> ProcesarAsync(CancellationToken ct)
    {
        await using var alcance = fabrica.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
        var protector = alcance.ServiceProvider.GetRequiredService<IDataProtectionProvider>().CreateProtector(ServicioWebhooks.Proposito);
        var ahora = DateTimeOffset.UtcNow;
        var lote = await db.EntregasWebhook.Where(e => e.Estado == EstadoEntrega.Pendiente && e.ProximoIntento <= ahora)
            .OrderBy(e => e.ProximoIntento).Take(25).ToListAsync(ct);
        if (lote.Count == 0) return 0;
        var permitirRed = config.GetValue("Webhooks:PermitirRedInterna", false);
        using var http = DestinosWebhook.Cliente(permitirRed);
        foreach (var e in lote)
        {
            var s = await db.Webhooks.FirstOrDefaultAsync(x => x.Id == e.SuscripcionId, ct);
            if (s is null || !s.Activa) { e.Estado = EstadoEntrega.Descartada; continue; }
            e.Intentos++;
            try
            {
                var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                using var m = new HttpRequestMessage(HttpMethod.Post, s.Url) { Content = new StringContent(e.Cuerpo, Encoding.UTF8, "application/json") };
                m.Headers.Add("X-Sgdi-Evento", e.Evento);
                m.Headers.Add("X-Sgdi-Entrega", e.Id.ToString());
                m.Headers.Add("X-Sgdi-Firma", FirmaWebhook.Calcular(protector.Unprotect(s.SecretoCifrado), t, e.Cuerpo));
                m.Headers.UserAgent.ParseAdd("SGDI-Webhooks/1.0");
                using var r = await http.SendAsync(m, HttpCompletionOption.ResponseHeadersRead, ct);
                e.CodigoRespuesta = (int)r.StatusCode;
                if (r.IsSuccessStatusCode)
                {
                    e.Estado = EstadoEntrega.Entregada;
                    e.UltimoError = null;
                    s.FallosSeguidos = 0;
                    s.UltimaEntrega = DateTimeOffset.UtcNow;
                    continue;
                }
                e.UltimoError = $"El destino respondió {(int)r.StatusCode}.";
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Security.Cryptography.CryptographicException)
            {
                e.UltimoError = ex.Message.Length > 400 ? ex.Message[..400] : ex.Message;
            }
            s.FallosSeguidos++;
            if (s.FallosSeguidos >= MaximoFallosSeguidos) s.Activa = false;
            if (e.Intentos > Esperas.Length) e.Estado = EstadoEntrega.Fallida;
            else e.ProximoIntento = DateTimeOffset.UtcNow + Esperas[e.Intentos - 1];
        }
        await db.SaveChangesAsync(ct);
        return lote.Count;
    }
}

public sealed class ServicioWebhooks
{
    public const string Proposito = "Sgdi.Webhooks.v1";
}
