using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Ia;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Sugerencia con IA para la migración: a partir del nombre de cada carpeta y de los nombres de sus archivos, propone la serie
/// del cuadro de clasificación y el tipo documental más frecuente. Solo propone: la persona revisa la tabla y decide. A la IA
/// van nombres de carpetas y archivos, nunca el contenido de los documentos.
/// </summary>
public static partial class MigracionSharePoint
{
    public sealed record SugerenciaCarpeta(string Id, string Serie, double Confianza, string? Motivo);
    public sealed record SugerenciaMigracion(IReadOnlyList<SugerenciaCarpeta> Carpetas, string? Tipo, string? MotivoTipo, int Analizadas);

    public const int MaximoCarpetasIa = 150;

    private static void MapearSugerencias(RouteGroupBuilder x) => x.MapPost("/inventarios/{id:guid}/sugerir", Sugerir);

    private static async Task<IResult> Sugerir(Guid id, HttpContext http, SgdiDbContext db, ClienteIa ia, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (!ia.Configurado) return Respuestas.Error("La inteligencia artificial no está configurada (Administración › Integraciones).", 409);
        if (await BuscarAsync(id, http.User.IdObligatorio(), db, ct) is not { } inv) return Respuestas.Error("No se encontró el inventario. Vuelva a leer el origen.", 410);
        var series = await db.Clasificacion.AsNoTracking().Where(n => n.Activo && n.Tipo != TipoNodoClasificacion.Seccion).OrderBy(n => n.Codigo)
            .Select(n => new { n.Codigo, n.Nombre, n.Descripcion }).Take(300).ToListAsync(ct);
        if (series.Count == 0) return Respuestas.Error("El cuadro de clasificación está vacío: no hay series que sugerir.", 409);
        var tipos = await db.Catalogos.AsNoTracking().Where(c => c.Catalogo == "tipo_documental" && c.Activo).Select(c => new { c.Codigo, c.Nombre }).ToListAsync(ct);

        var carpetas = inv.Expedientes.Take(MaximoCarpetasIa).ToList();
        var instrucciones = new StringBuilder("""
            Eres archivista. Recibes carpetas de un sistema anterior (cada carpeta será un expediente) con algunos nombres de sus archivos.
            Para cada carpeta elige la serie documental del cuadro de clasificación que mejor le corresponde, solo si hay base razonable.
            Devuelve un JSON con: carpetas (lista de objetos {id, serie, confianza, motivo}; serie es un código de la lista; confianza de 0 a 1;
            motivo en una frase corta en español; omite las carpetas sin una serie razonable), tipo (el código del tipo documental que mejor
            describe a la mayoría de los archivos) y motivoTipo (una frase).
            """);
        instrucciones.Append("\nCuadro de clasificación: ").AppendJoin("; ", series.Select(s => $"{s.Codigo}={s.Nombre}" + (s.Descripcion is { Length: > 0 } d ? $" ({(d.Length > 80 ? d[..80] : d)})" : "")));
        instrucciones.Append("\nTipos documentales: ").AppendJoin("; ", tipos.Select(t => $"{t.Codigo}={t.Nombre}"));
        var datos = new StringBuilder();
        foreach (var c in carpetas)
        {
            var muestra = c.Archivos.Select(a => (a.Subcarpeta.Length > 0 ? a.Subcarpeta + "/" : "") + a.Nombre).Take(8);
            datos.Append("id=").Append(c.Id).Append(" | carpeta=").Append(c.Ruta).Append(" | archivos=").AppendJoin(", ", muestra).Append('\n');
        }

        JsonObject j;
        try { j = await ia.JsonAsync(instrucciones.ToString(), datos.ToString(), ct, 4000); }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
        {
            return Respuestas.Error("La IA no pudo responder: " + ex.Message, 502);
        }
        var r = Interpretar(j, carpetas.Select(c => c.Id).ToHashSet(), series.Select(s => s.Codigo).ToHashSet(StringComparer.OrdinalIgnoreCase),
            tipos.Select(t => t.Codigo).ToHashSet(StringComparer.OrdinalIgnoreCase)) with { Analizadas = carpetas.Count };
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "migracion.sugerencia_ia",
            Descripcion: $"Sugerencia de series con IA para {carpetas.Count} carpeta(s) de un inventario de {inv.Etiqueta}: {r.Carpetas.Count} con serie propuesta.",
            EntidadTipo: "InventarioMigracion", EntidadId: inv.Id.ToString(), Detalle: new { modelo = ia.ModeloChat }), ct);
        return Results.Ok(r);
    }

    /// <summary>Lee la respuesta y descarta lo que no exista: carpetas que no son del inventario, series o tipos fuera del catálogo.</summary>
    public static SugerenciaMigracion Interpretar(JsonObject j, IReadOnlySet<string> carpetas, IReadOnlySet<string> series, IReadOnlySet<string> tipos)
    {
        var lista = new List<SugerenciaCarpeta>();
        if (j["carpetas"] is JsonArray arr)
            foreach (var n in arr.OfType<JsonObject>())
            {
                var id = n["id"]?.ToString();
                var serie = n["serie"]?.ToString()?.Trim();
                if (id is null || serie is null || !carpetas.Contains(id) || !series.Contains(serie) || lista.Any(x => x.Id == id)) continue;
                var codigo = series.First(s => string.Equals(s, serie, StringComparison.OrdinalIgnoreCase));
                var confianza = n["confianza"] is JsonValue v && v.TryGetValue<double>(out var d) ? Math.Clamp(d, 0, 1) : 0.5;
                var motivo = n["motivo"]?.ToString();
                lista.Add(new SugerenciaCarpeta(id, codigo, confianza, motivo is { Length: > 200 } ? motivo[..200] : motivo));
            }
        var tipo = j["tipo"]?.ToString()?.Trim();
        tipo = tipo is null ? null : tipos.FirstOrDefault(t => string.Equals(t, tipo, StringComparison.OrdinalIgnoreCase));
        var motivoTipo = j["motivoTipo"]?.ToString();
        return new SugerenciaMigracion(lista, tipo, tipo is null ? null : motivoTipo is { Length: > 200 } ? motivoTipo[..200] : motivoTipo, carpetas.Count);
    }
}
