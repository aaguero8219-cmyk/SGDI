using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Infraestructura.Notificaciones;

/// <summary>Aviso para el canal de Teams: solo cifras, títulos y enlaces; nunca el contenido de un documento.</summary>
public sealed record AvisoTeams(string Titulo, string Texto, IReadOnlyList<(string Nombre, string Valor)> Datos, string? Enlace, bool Urgente = false);

/// <summary>
/// Publica avisos institucionales en un canal de Microsoft Teams (webhook de un flujo de Power Automate / Workflows o conector
/// entrante) como tarjeta adaptable. Se encolan y se envían en segundo plano: una caída de Teams nunca frena una operación de SGDI.
/// Solo se aceptan direcciones HTTPS de Microsoft, para que el parámetro no pueda usarse para llamar a otros servidores.
/// </summary>
public sealed class AvisosTeams(IServiceScopeFactory fabrica, IHttpClientFactory http, ILogger<AvisosTeams> log) : BackgroundService
{
    public const string ClienteHttp = "teams";
    private static readonly string[] DominiosPermitidos = [".webhook.office.com", ".logic.azure.com", ".powerplatform.com", ".powerautomate.com", ".office.com"];
    private readonly Channel<AvisoTeams> _cola = Channel.CreateBounded<AvisoTeams>(new BoundedChannelOptions(200) { FullMode = BoundedChannelFullMode.DropOldest });

    /// <summary>Encola el aviso si su categoría está habilitada (<c>todos</c> incluye lo informativo; <c>vencidos</c>, solo lo urgente).</summary>
    public async Task EncolarAsync(AvisoTeams aviso, CancellationToken ct = default)
    {
        await using var alcance = fabrica.CreateAsyncScope();
        var p = alcance.ServiceProvider.GetRequiredService<IServicioParametros>();
        var modo = await p.TextoAsync(ClavesParametro.TeamsAvisos, ct) ?? "vencidos";
        if (modo == "ninguno" || (modo == "vencidos" && !aviso.Urgente)) return;
        if (string.IsNullOrWhiteSpace(await p.TextoAsync(ClavesParametro.TeamsWebhook, ct))) return;
        _cola.Writer.TryWrite(aviso);
    }

    /// <summary>Dirección válida para Teams: HTTPS y de un dominio de Microsoft.</summary>
    public static bool DireccionValida(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort
        && DominiosPermitidos.Any(d => u.Host.EndsWith(d, StringComparison.OrdinalIgnoreCase));

    /// <summary>Envía en el momento (prueba desde la administración). Devuelve el error, o null si Teams lo aceptó.</summary>
    public async Task<string?> EnviarAsync(AvisoTeams aviso, CancellationToken ct)
    {
        await using var alcance = fabrica.CreateAsyncScope();
        var p = alcance.ServiceProvider.GetRequiredService<IServicioParametros>();
        var url = await p.TextoAsync(ClavesParametro.TeamsWebhook, ct);
        if (string.IsNullOrWhiteSpace(url)) return "No hay un canal de Teams configurado.";
        if (!DireccionValida(url)) return "La dirección debe ser HTTPS y de Microsoft (webhook.office.com, logic.azure.com o powerplatform.com).";
        var basica = (await p.TextoAsync(ClavesParametro.UrlPublica, ct))?.TrimEnd('/');
        var sistema = await p.TextoAsync(ClavesParametro.NombreSistema, ct) ?? "SGDI";
        var empresa = await p.TextoAsync(ClavesParametro.NombreEmpresa, ct);
        var cuerpo = Tarjeta(aviso, basica, $"{sistema}{(string.IsNullOrWhiteSpace(empresa) ? "" : " · " + empresa)}");
        try
        {
            using var r = await http.CreateClient(ClienteHttp).PostAsJsonAsync(url, cuerpo, ct);
            return r.IsSuccessStatusCode ? null : $"Teams respondió {(int)r.StatusCode} {r.ReasonPhrase}.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return "No se pudo conectar con Teams: " + ex.Message; }
    }

    /// <summary>Mensaje con tarjeta adaptable 1.4, el formato que aceptan los flujos de Workflows y los conectores de Teams.</summary>
    public static object Tarjeta(AvisoTeams a, string? urlBase, string origen)
    {
        var cuerpo = new List<object>
        {
            new { type = "TextBlock", text = origen, size = "Small", isSubtle = true, wrap = true },
            new { type = "TextBlock", text = a.Titulo, weight = "Bolder", size = "Medium", wrap = true, color = a.Urgente ? "Attention" : "Default" },
            new { type = "TextBlock", text = a.Texto, wrap = true },
        };
        if (a.Datos.Count > 0) cuerpo.Add(new { type = "FactSet", facts = a.Datos.Take(12).Select(d => new { title = d.Nombre, value = d.Valor }).ToArray() });
        var acciones = a.Enlace is not null && urlBase is not null && Uri.TryCreate(urlBase + a.Enlace, UriKind.Absolute, out var destino)
            ? new object[] { new { type = "Action.OpenUrl", title = "Abrir en SGDI", url = destino.ToString() } } : [];
        return new
        {
            type = "message",
            attachments = new[]
            {
                new
                {
                    contentType = "application/vnd.microsoft.card.adaptive",
                    contentUrl = (string?)null,
                    content = new Dictionary<string, object>
                    {
                        ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
                        ["type"] = "AdaptiveCard",
                        ["version"] = "1.4",
                        ["body"] = cuerpo,
                        ["actions"] = acciones,
                        ["msteams"] = new { width = "Full" },
                    },
                },
            },
        };
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await foreach (var aviso in _cola.Reader.ReadAllAsync(ct))
        {
            try
            {
                if (await EnviarAsync(aviso, ct) is { } error) log.LogWarning("Aviso de Teams no enviado ({Titulo}): {Error}", aviso.Titulo, error);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al publicar en Teams."); }
        }
    }
}

/// <summary>Resumen institucional para Teams a partir del resumen diario (cifras por unidad, sin nombres de personas).</summary>
public static class ResumenTeams
{
    public static AvisoTeams? Construir(IReadOnlyList<(string Unidad, int Vencidos, int PorVencer)> porUnidad, int prestamosVencidos)
    {
        var vencidos = porUnidad.Sum(u => u.Vencidos);
        var porVencer = porUnidad.Sum(u => u.PorVencer);
        if (vencidos == 0 && porVencer == 0 && prestamosVencidos == 0) return null;
        var datos = porUnidad.Where(u => u.Vencidos + u.PorVencer > 0).OrderByDescending(u => u.Vencidos).ThenByDescending(u => u.PorVencer)
            .Select(u => (u.Unidad, u.Vencidos > 0 ? $"{u.Vencidos} vencido(s) · {u.PorVencer} por vencer" : $"{u.PorVencer} por vencer")).ToList();
        if (prestamosVencidos > 0) datos.Add(("Préstamos sin devolver", prestamosVencidos.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var texto = vencidos > 0
            ? $"Hay {vencidos} trámite(s) vencido(s) y {porVencer} que vencen en los próximos 2 días."
            : $"No hay trámites vencidos; {porVencer} vencen en los próximos 2 días.";
        return new AvisoTeams("Resumen diario de plazos", texto, datos, "/tablero", Urgente: vencidos > 0 || prestamosVencidos > 0);
    }
}
