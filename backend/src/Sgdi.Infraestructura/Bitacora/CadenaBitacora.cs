using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sgdi.Dominio.Bitacora;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Infraestructura.Bitacora;

/// <summary>Cálculo de la huella encadenada de cada evento.</summary>
public static class CadenaBitacora
{
    public const string Genesis = "0000000000000000000000000000000000000000000000000000000000000000";

    public static string Huella(EventoBitacora e, long secuencia, string huellaPrevia)
    {
        // Representación canónica: orden fijo, separador que no aparece sin escapar y fechas en UTC con microsegundos.
        var sb = new StringBuilder(512);
        void C(string? v) => sb.Append(v?.Replace("\\", "\\\\").Replace("\u241F", "\\u241F")).Append('\u241F');
        C(huellaPrevia);
        C(secuencia.ToString(CultureInfo.InvariantCulture));
        C(e.Id.ToString(CultureInfo.InvariantCulture));
        C(e.Fecha.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.ffffffZ", CultureInfo.InvariantCulture));
        C(e.Categoria); C(e.Accion); C(e.Resultado.ToString()); C(e.Severidad.ToString());
        C(e.UsuarioId?.ToString()); C(e.Usuario); C(e.Ip); C(e.Agente); C(e.Correlacion); C(e.SesionId?.ToString());
        C(e.EntidadTipo); C(e.EntidadId); C(e.Descripcion);
        C(Normalizar(e.Antes)); C(Normalizar(e.Despues)); C(Normalizar(e.Detalle));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    /// <summary>jsonb reordena claves y espacios: se normaliza para que la huella no dependa del motor.</summary>
    private static string? Normalizar(string? json)
    {
        if (string.IsNullOrEmpty(json)) return json;
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var sb = new StringBuilder();
        Escribir(doc.RootElement, sb);
        return sb.ToString();
    }

    private static void Escribir(System.Text.Json.JsonElement el, StringBuilder sb)
    {
        switch (el.ValueKind)
        {
            case System.Text.Json.JsonValueKind.Object:
                sb.Append('{');
                var primero = true;
                foreach (var p in el.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    if (!primero) sb.Append(',');
                    primero = false;
                    sb.Append(System.Text.Json.JsonSerializer.Serialize(p.Name)).Append(':');
                    Escribir(p.Value, sb);
                }
                sb.Append('}');
                break;
            case System.Text.Json.JsonValueKind.Array:
                sb.Append('[');
                var i = 0;
                foreach (var v in el.EnumerateArray())
                {
                    if (i++ > 0) sb.Append(',');
                    Escribir(v, sb);
                }
                sb.Append(']');
                break;
            case System.Text.Json.JsonValueKind.String:
                sb.Append(System.Text.Json.JsonSerializer.Serialize(el.GetString()));
                break;
            case System.Text.Json.JsonValueKind.Number:
                sb.Append(el.TryGetDecimal(out var d) ? d.ToString(CultureInfo.InvariantCulture) : el.GetRawText());
                break;
            default:
                sb.Append(el.GetRawText());
                break;
        }
    }
}

/// <summary>
/// Sella en segundo plano los eventos nuevos: les asigna secuencia y huella encadenada.
/// Los eventos se escriben primero (durables, dentro de la transacción de negocio) y se sellan
/// segundos después, así la bitácora no frena las operaciones y la cadena queda en orden estricto.
/// Un candado consultivo de PostgreSQL evita que dos instancias sellen a la vez.
/// </summary>
public sealed class SelladorBitacora(IServiceScopeFactory fabrica, TimeProvider reloj, ILogger<SelladorBitacora> log) : BackgroundService
{
    private const long Candado = 0x5347_4449_0001; // «SGDI» + 1
    public static readonly TimeSpan Espera = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var sellados = await SellarAsync(fabrica, reloj, ct);
                if (sellados > 0) log.LogDebug("Bitácora: {Cantidad} eventos sellados", sellados);
                if (sellados >= 500) continue;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogError(ex, "Error al sellar la bitácora"); }
            await Task.Delay(TimeSpan.FromSeconds(1), reloj, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Sella un lote. Público para pruebas y para forzar el sellado antes de verificar.</summary>
    public static async Task<int> SellarAsync(IServiceScopeFactory fabrica, TimeProvider reloj, CancellationToken ct, bool inmediato = false)
    {
        await using var alcance = fabrica.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
        // La estrategia de reintentos exige que la transacción completa sea la unidad reintentable.
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            return await SellarLoteAsync(db, reloj, inmediato, ct);
        });
    }

    private static async Task<int> SellarLoteAsync(SgdiDbContext db, TimeProvider reloj, bool inmediato, CancellationToken ct)
    {
        var relacional = db.Database.IsRelational();
        await using var tx = relacional ? await db.Database.BeginTransactionAsync(ct) : null;
        if (relacional && db.Database.IsNpgsql())
            await db.Database.ExecuteSqlRawAsync($"SELECT pg_advisory_xact_lock({Candado})", ct);

        var ultimo = await db.Bitacora.AsNoTracking()
            .Where(e => e.Secuencia != null)
            .OrderByDescending(e => e.Secuencia)
            .Select(e => new { e.Secuencia, e.Huella })
            .FirstOrDefaultAsync(ct);

        var limite = inmediato ? reloj.GetUtcNow().AddSeconds(1) : reloj.GetUtcNow() - Espera;
        var pendientes = await db.Bitacora
            .Where(e => e.Huella == null && e.Fecha < limite)
            .OrderBy(e => e.Id)
            .Take(500)
            .ToListAsync(ct);
        if (pendientes.Count == 0) return 0;

        var secuencia = ultimo?.Secuencia ?? 0;
        var previa = ultimo?.Huella ?? CadenaBitacora.Genesis;
        var selladoEn = RegistroBitacora.Truncar(reloj.GetUtcNow());
        foreach (var e in pendientes)
        {
            secuencia++;
            e.Secuencia = secuencia;
            e.HuellaPrevia = previa;
            e.Huella = CadenaBitacora.Huella(e, secuencia, previa);
            e.SelladoEn = selladoEn;
            previa = e.Huella;
        }
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return pendientes.Count;
    }
}

public sealed record ResultadoVerificacion(bool Integra, long EventosVerificados, long? PrimeraSecuenciaRota, string? Motivo, long PendientesDeSellar, DateTimeOffset VerificadoEn);

public static class VerificadorBitacora
{
    /// <summary>Recalcula toda la cadena por lotes. Cualquier alteración, inserción o borrado se detecta.</summary>
    public static async Task<ResultadoVerificacion> VerificarAsync(SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var previa = CadenaBitacora.Genesis;
        long esperado = 1, total = 0, desde = 0;
        while (true)
        {
            var lote = await db.Bitacora.AsNoTracking()
                .Where(e => e.Secuencia != null && e.Secuencia > desde)
                .OrderBy(e => e.Secuencia).Take(2000).ToListAsync(ct);
            if (lote.Count == 0) break;
            foreach (var e in lote)
            {
                if (e.Secuencia != esperado)
                    return new(false, total, esperado, $"Falta el evento con secuencia {esperado} (posible borrado).", 0, reloj.GetUtcNow());
                if (e.HuellaPrevia != previa)
                    return new(false, total, e.Secuencia, "La huella previa no coincide con el evento anterior.", 0, reloj.GetUtcNow());
                var calculada = CadenaBitacora.Huella(e, e.Secuencia!.Value, previa);
                if (calculada != e.Huella)
                    return new(false, total, e.Secuencia, "El contenido del evento fue alterado después de sellarse.", 0, reloj.GetUtcNow());
                previa = e.Huella!;
                esperado++;
                total++;
                desde = e.Secuencia.Value;
            }
        }
        var pendientes = await db.Bitacora.LongCountAsync(e => e.Huella == null, ct);
        return new(true, total, null, null, pendientes, reloj.GetUtcNow());
    }
}
