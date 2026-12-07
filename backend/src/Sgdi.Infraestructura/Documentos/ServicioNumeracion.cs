using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Documentos;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Infraestructura.Documentos;

/// <summary>Regla de numeración vigente para un tipo documental en una unidad.</summary>
/// <param name="Identificador">Identificador ya resuelto ({id}): el propio de la unidad o «unidad-tipo».</param>
public sealed record ReglaNumeracion(string Tipo, Guid? UnidadId, string SiglasTipo, string SiglasUnidad, string Identificador, string Formato, int Digitos,
    bool Activa, bool IdentificadorPropio)
{
    public string Clave => ServicioNumeracion.Clave(Tipo, UnidadId);
}

/// <summary>
/// Número oficial de los documentos emitidos: cada tipo documental tiene su identificador y su formato, cada unidad
/// lleva su propio contador por tipo, el contador vuelve a 1 cada año y el número siempre termina con el año en curso.
/// </summary>
public sealed partial class ServicioNumeracion(SgdiDbContext db, ServicioConsecutivos consecutivos, TimeProvider reloj)
{
    public const string FormatoPredeterminado = "{id}-{numero}-{anio}";
    public const int DigitosPredeterminados = 4;
    private const string SinUnidad = "GEN";

    public static string Clave(string tipo, Guid? unidadId) => $"num:{tipo}:{(unidadId is { } u ? u.ToString("N") : "general")}";

    /// <summary>Valida un formato: lleva {numero}, termina con {anio} y solo usa las variables conocidas.</summary>
    public static string? ValidarFormato(string? formato)
    {
        var f = (formato ?? "").Trim();
        if (f == "") return "Indique el formato.";
        if (!f.Contains("{numero}")) return "El formato debe incluir {numero}.";
        if (!f.EndsWith("{anio}")) return "El formato debe terminar con el año: {anio}.";
        if (Variable().Matches(f).Select(m => m.Groups[1].Value).FirstOrDefault(v => v is not ("id" or "unidad" or "tipo" or "numero" or "anio")) is { } otra)
            return $"Variable desconocida: {{{otra}}}. Use {{id}}, {{unidad}}, {{tipo}}, {{numero}} y {{anio}}.";
        if (Regex.IsMatch(Variable().Replace(f, ""), @"[^A-Za-z0-9\-_/. ]")) return "Use solo letras, números, guiones, barras, puntos y espacios.";
        return null;
    }

    /// <summary>Identificador limpio (mayúsculas, sin espacios a los lados) o null si viene vacío.</summary>
    public static string? Limpiar(string? identificador)
        => string.IsNullOrWhiteSpace(identificador) ? null : identificador.Trim().ToUpperInvariant();

    public static string? ValidarIdentificador(string? identificador)
        => identificador is not null && !Regex.IsMatch(identificador, @"^[A-Z0-9][A-Z0-9\-_/.]{0,29}$")
            ? "Use de 1 a 30 letras, números, guiones, barras o puntos." : null;

    public static string Componer(ReglaNumeracion r, long numero, int anio)
        => r.Formato.Replace("{id}", r.Identificador).Replace("{unidad}", r.SiglasUnidad).Replace("{tipo}", r.SiglasTipo)
            .Replace("{numero}", numero.ToString().PadLeft(r.Digitos, '0')).Replace("{anio}", anio.ToString());

    /// <summary>Regla vigente para el tipo y la unidad (con los valores predeterminados si no se ha parametrizado).</summary>
    public async Task<ReglaNumeracion> ReglaAsync(string tipo, Guid? unidadId, CancellationToken ct)
    {
        var filas = await db.Numeraciones.AsNoTracking().Where(n => n.TipoDocumental == tipo && (n.UnidadId == null || n.UnidadId == unidadId)).ToListAsync(ct);
        var delTipo = filas.FirstOrDefault(n => n.UnidadId is null);
        var deUnidad = unidadId is null ? null : filas.FirstOrDefault(n => n.UnidadId == unidadId);
        var codigoUnidad = unidadId is { } u ? await db.Unidades.AsNoTracking().Where(x => x.Id == u).Select(x => x.Codigo).FirstOrDefaultAsync(ct) : null;
        var siglasTipo = delTipo?.Identificador ?? tipo;
        var siglasUnidad = Limpiar(codigoUnidad) ?? SinUnidad;
        var propio = Limpiar(deUnidad?.Identificador);
        return new ReglaNumeracion(tipo, unidadId, siglasTipo, siglasUnidad, propio ?? $"{siglasUnidad}-{siglasTipo}",
            string.IsNullOrWhiteSpace(delTipo?.Formato) ? FormatoPredeterminado : delTipo.Formato!, delTipo?.Digitos ?? DigitosPredeterminados,
            delTipo?.Activa ?? true, propio is not null);
    }

    /// <summary>
    /// Entrega el siguiente número oficial del tipo en la unidad para el año en curso (null si el tipo no se numera).
    /// Si el número ya existe (p. ej. se bajó el contador a mano), sigue con el próximo libre.
    /// </summary>
    public async Task<string?> SiguienteAsync(string tipo, Guid? unidadId, CancellationToken ct)
    {
        var r = await ReglaAsync(tipo, unidadId, ct);
        if (!r.Activa) return null;
        var anio = reloj.GetUtcNow().Year;
        for (var intento = 0; intento < 1000; intento++)
        {
            var n = await consecutivos.IncrementarAsync(r.Clave, anio, ct);
            var numero = Componer(r, n, anio);
            if (!await db.Documentos.AnyAsync(d => d.NumeroOficial == numero, ct)) return numero;
        }
        throw new InvalidOperationException($"No hay números libres para {tipo} en el año {anio}.");
    }

    /// <summary>Número que se entregaría ahora (sin consumirlo), para la vista previa; null si el tipo no se numera.</summary>
    public async Task<string?> ProximoAsync(string tipo, Guid? unidadId, CancellationToken ct)
    {
        var r = await ReglaAsync(tipo, unidadId, ct);
        if (!r.Activa) return null;
        var anio = reloj.GetUtcNow().Year;
        return Componer(r, await consecutivos.UltimoAsync(r.Clave, anio, ct) + 1, anio);
    }

    [GeneratedRegex(@"\{([a-zA-Z_]+)\}")]
    private static partial Regex Variable();
}
