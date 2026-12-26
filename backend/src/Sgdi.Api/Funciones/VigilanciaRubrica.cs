using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.FirmaDigital;
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Cada 30 minutos revisa la salud y la versión publicada de RÚBRICA (si la firma con RÚBRICA está configurada) y avisa a
/// quien administra los parámetros si deja de responder o si se volvió a publicar.
/// </summary>
public sealed class VigilanciaRubrica(IServiceScopeFactory alcances, TimeProvider reloj, ILogger<VigilanciaRubrica> log) : BackgroundService
{
    public static readonly TimeSpan Intervalo = TimeSpan.FromMinutes(30);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromMinutes(1), ct);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var a = alcances.CreateAsyncScope();
                var sp = a.ServiceProvider;
                await EstadoServicios.VigilarRubricaAsync(sp.GetRequiredService<SgdiDbContext>(), sp.GetRequiredService<ClienteRubrica>(),
                    sp.GetRequiredService<ServicioNotificaciones>(), reloj.GetUtcNow(), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al vigilar RÚBRICA."); }
            await Task.Delay(Intervalo, ct);
        }
    }
}
