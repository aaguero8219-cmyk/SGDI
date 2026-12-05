using System.Numerics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Infraestructura.Ia;

/// <summary>
/// Trozo de texto con su incrustación (vector), para la búsqueda por significado. Un documento tiene varios (su texto
/// partido en pasajes que se solapan); un expediente, uno con su título, descripción y los títulos de sus documentos.
/// Solo existen para lo que puede ir a la IA (público o de uso interno).
/// </summary>
public sealed class FragmentoSemantico
{
    public const string Documento = "Documento";
    public const string Expediente = "Expediente";

    public long Id { get; set; }
    public required string EntidadTipo { get; set; }
    public Guid EntidadId { get; set; }
    /// <summary>Versión del documento de la que sale el texto (0 en expedientes).</summary>
    public int VersionNumero { get; set; }
    public int Indice { get; set; }
    public required string Texto { get; set; }
    public required string Modelo { get; set; }
    /// <summary>Vector normalizado en float32 (little-endian).</summary>
    public required byte[] Vector { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

public sealed record CoincidenciaVectorial(long FragmentoId, string EntidadTipo, Guid EntidadId, float Puntaje);

/// <summary>
/// Índice en memoria de los vectores (una matriz contigua) para comparar una consulta contra todos los fragmentos en
/// milisegundos. Se recarga de la base cuando cambió (y como mucho una vez por minuto mientras se indexa).
/// Con 256 dimensiones, cien mil fragmentos ocupan unos 100 MB.
/// </summary>
public sealed class IndiceVectorial(IServiceScopeFactory fabrica, TimeProvider reloj)
{
    private sealed record Datos(string Modelo, int Dimensiones, long UltimoId, int Cantidad, float[] Matriz, long[] Ids, string[] Tipos, Guid[] Entidades, DateTimeOffset CargadoEn);

    private Datos? _datos;
    private readonly SemaphoreSlim _carga = new(1, 1);

    public int Cantidad => _datos?.Cantidad ?? 0;

    /// <summary>Marca el índice para recargar en la próxima consulta (tras borrar o cambiar fragmentos).</summary>
    public void Invalidar() => _datos = _datos is null ? null : _datos with { CargadoEn = DateTimeOffset.MinValue, UltimoId = -1 };

    public async Task<IReadOnlyList<CoincidenciaVectorial>> BuscarAsync(float[] consulta, string modelo, int cuantos, CancellationToken ct)
    {
        var d = await ActualAsync(modelo, ct);
        if (d.Cantidad == 0 || d.Dimensiones != consulta.Length) return [];
        var puntajes = new float[d.Cantidad];
        var dim = d.Dimensiones;
        for (var i = 0; i < d.Cantidad; i++) puntajes[i] = Punto(consulta, d.Matriz.AsSpan(i * dim, dim));
        // Los mejores sin ordenar todo: un montículo de tamaño «cuantos».
        var cola = new PriorityQueue<int, float>();
        for (var i = 0; i < puntajes.Length; i++)
        {
            if (cola.Count < cuantos) cola.Enqueue(i, puntajes[i]);
            else if (cola.TryPeek(out _, out var menor) && puntajes[i] > menor) cola.EnqueueDequeue(i, puntajes[i]);
        }
        var r = new List<CoincidenciaVectorial>(cola.Count);
        while (cola.TryDequeue(out var i, out var p)) r.Add(new(d.Ids[i], d.Tipos[i], d.Entidades[i], p));
        r.Reverse();
        return r;
    }

    private static float Punto(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var suma = Vector<float>.Zero;
        var i = 0;
        for (; i <= a.Length - Vector<float>.Count; i += Vector<float>.Count)
            suma += new Vector<float>(a[i..]) * new Vector<float>(b[i..]);
        var s = Vector.Sum(suma);
        for (; i < a.Length; i++) s += a[i] * b[i];
        return s;
    }

    private async Task<Datos> ActualAsync(string modelo, CancellationToken ct)
    {
        var d = _datos;
        var ahora = reloj.GetUtcNow();
        if (d is not null && d.Modelo == modelo && ahora - d.CargadoEn < TimeSpan.FromMinutes(1)) return d;
        await _carga.WaitAsync(ct);
        try
        {
            d = _datos;
            await using var alcance = fabrica.CreateAsyncScope();
            var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
            var q = db.FragmentosSemanticos.AsNoTracking().Where(f => f.Modelo == modelo);
            var ultimo = await q.MaxAsync(f => (long?)f.Id, ct) ?? 0;
            var cantidad = await q.CountAsync(ct);
            if (d is not null && d.Modelo == modelo && d.UltimoId == ultimo && d.Cantidad == cantidad)
                return _datos = d with { CargadoEn = ahora };
            var filas = await q.OrderBy(f => f.Id).Select(f => new { f.Id, f.EntidadTipo, f.EntidadId, f.Vector }).ToListAsync(ct);
            var dim = filas.Count == 0 ? 0 : filas[0].Vector.Length / sizeof(float);
            filas = filas.Where(f => f.Vector.Length == dim * sizeof(float)).ToList();
            var matriz = new float[filas.Count * dim];
            for (var i = 0; i < filas.Count; i++) Buffer.BlockCopy(filas[i].Vector, 0, matriz, i * dim * sizeof(float), dim * sizeof(float));
            return _datos = new Datos(modelo, dim, ultimo, filas.Count, matriz, filas.Select(f => f.Id).ToArray(), filas.Select(f => f.EntidadTipo).ToArray(),
                filas.Select(f => f.EntidadId).ToArray(), ahora);
        }
        finally { _carga.Release(); }
    }
}
