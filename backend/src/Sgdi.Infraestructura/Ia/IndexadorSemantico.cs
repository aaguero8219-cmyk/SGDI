using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sgdi.Dominio.Documentos;
using Sgdi.Infraestructura.Busqueda;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Infraestructura.Ia;

/// <summary>Incrustación (vector) del texto de la versión vigente de un documento, para la búsqueda por significado.</summary>
public sealed class IncrustacionDocumento
{
    public Guid DocumentoId { get; set; }
    public int VersionNumero { get; set; }
    public required string Modelo { get; set; }
    public int Dimensiones { get; set; }
    /// <summary>Vector normalizado en float32 (little-endian).</summary>
    public required byte[] Vector { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>
/// Calcula las incrustaciones de los documentos públicos y de uso interno con texto extraído (lotes pequeños cada dos
/// minutos) y borra las de los que dejaron de serlo. Si la IA no está configurada, no hace nada.
/// </summary>
public sealed class IndexadorSemantico(IServiceScopeFactory fabrica, ILogger<IndexadorSemantico> log) : BackgroundService
{
    public const int Caracteres = 6000;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromMinutes(2), ct);
        while (!ct.IsCancellationRequested)
        {
            var hechos = 0;
            try { hechos = await LoteAsync(32, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al calcular incrustaciones."); }
            await Task.Delay(hechos > 0 ? TimeSpan.FromSeconds(10) : TimeSpan.FromMinutes(2), ct);
        }
    }

    public static string TextoDe(string titulo, string? asunto, string? contenido)
        => $"Título: {titulo}\n" + (string.IsNullOrWhiteSpace(asunto) ? "" : $"Asunto: {asunto}\n") + "\n" + (contenido is { Length: > Caracteres } c ? c[..Caracteres] : contenido);

    public async Task<int> LoteAsync(int tamano, CancellationToken ct)
    {
        await using var alcance = fabrica.CreateAsyncScope();
        var ia = alcance.ServiceProvider.GetRequiredService<ClienteIa>();
        if (!ia.BusquedaSemantica) return 0;
        var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
        var niveles = PoliticaIa.Niveles.ToList();
        // Lo que dejó de poder ir a la IA (cambio de nivel, anulación) o se calculó con otro modelo se borra.
        var modelo = $"{ia.ModeloIncrustaciones}/{ia.Dimensiones}";
        await db.Incrustaciones.Where(i => i.Modelo != modelo || !db.Documentos.Any(d => d.Id == i.DocumentoId && niveles.Contains(d.NivelAcceso) && d.Estado == EstadoDocumento.Registrado))
            .ExecuteDeleteAsync(ct);
        var pendientes = await db.Contenidos.AsNoTracking()
            .Where(c => c.Estado == EstadoExtraccion.Extraido && c.Texto != null)
            .Join(db.Documentos.Where(d => niveles.Contains(d.NivelAcceso) && d.Estado == EstadoDocumento.Registrado), c => c.DocumentoId, d => d.Id, (c, d) => new { c, d })
            .Where(x => x.c.VersionNumero == x.d.Versiones.Where(v => v.DestruidaEn == null).Max(v => v.Numero))
            .Where(x => !db.Incrustaciones.Any(i => i.DocumentoId == x.d.Id && i.VersionNumero == x.c.VersionNumero))
            .OrderByDescending(x => x.d.CreadoEn).Take(tamano)
            .Select(x => new { x.d.Id, x.d.Titulo, x.d.Asunto, x.c.VersionNumero, x.c.Texto }).ToListAsync(ct);
        if (pendientes.Count == 0) return 0;
        var vectores = await ia.IncrustarAsync(pendientes.Select(p => TextoDe(p.Titulo, p.Asunto, p.Texto)).ToList(), ct);
        var ahora = DateTimeOffset.UtcNow;
        await db.Incrustaciones.Where(i => pendientes.Select(p => p.Id).Contains(i.DocumentoId)).ExecuteDeleteAsync(ct);
        for (var i = 0; i < pendientes.Count; i++)
            db.Incrustaciones.Add(new IncrustacionDocumento
            {
                DocumentoId = pendientes[i].Id, VersionNumero = pendientes[i].VersionNumero, Modelo = modelo, Dimensiones = vectores[i].Length,
                Vector = ClienteIa.ABytes(vectores[i]), CreadoEn = ahora,
            });
        await db.SaveChangesAsync(ct);
        return pendientes.Count;
    }
}
