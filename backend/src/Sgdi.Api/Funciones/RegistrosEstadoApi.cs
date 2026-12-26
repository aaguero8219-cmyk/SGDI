using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Sgdi.Api.Web;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Consulta de registros del Estado para no transcribir datos a mano: el nombre y la situación tributaria de una cédula física,
/// jurídica, DIMEX o NITE en el servicio público del Ministerio de Hacienda (api.hacienda.go.cr). Solo se consulta cuando la
/// persona lo pide, se guarda en memoria 24 horas y se puede apagar con un parámetro. El TSE y SICOP no ofrecen hoy un servicio
/// público equivalente para sistemas.
/// </summary>
public static partial class RegistrosEstadoApi
{
    private static readonly ConcurrentDictionary<string, (DateTimeOffset Hasta, object Datos)> Cache = new();

    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapGet("/api/registros/hacienda/{identificacion}", Hacienda).WithTags("Integraciones")
            .RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.CatalogosGestionar, Permisos.RecepcionGestionar);

    [GeneratedRegex(@"^\d{9,12}$")] private static partial Regex Numero();

    private static async Task<IResult> Hacienda(string identificacion, IHttpClientFactory fabrica, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        if (!await parametros.BooleanoAsync(ClavesParametro.RegistrosHacienda, true, ct)) return Respuestas.Error("La consulta a Hacienda está desactivada.", 409);
        var id = new string(identificacion.Where(char.IsDigit).ToArray());
        if (!Numero().IsMatch(id)) return Respuestas.Validacion("identificacion", "Escriba la cédula sin guiones: 9 a 12 dígitos.");
        var ahora = reloj.GetUtcNow();
        if (Cache.TryGetValue(id, out var c) && c.Hasta > ahora) return Results.Ok(c.Datos);
        using var http = fabrica.CreateClient("registros");
        HttpResponseMessage r;
        try { r = await http.GetAsync($"https://api.hacienda.go.cr/fe/ae?identificacion={id}", ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return Respuestas.Error("Hacienda no respondió. Intente de nuevo en unos minutos.", 502); }
        if (r.StatusCode == System.Net.HttpStatusCode.NotFound) return Respuestas.Error("Hacienda no tiene registrada esa identificación.", 404);
        if (!r.IsSuccessStatusCode) return Respuestas.Error($"Hacienda respondió {(int)r.StatusCode}.", 502);
        var j = JsonNode.Parse(await r.Content.ReadAsStringAsync(ct)) as JsonObject;
        if (j?["nombre"]?.ToString() is not { Length: > 0 } nombre) return Respuestas.Error("Hacienda no devolvió el nombre.", 502);
        var tipo = j["tipoIdentificacion"]?.ToString() switch { "01" => "Física", "02" => "Jurídica", "03" => "DIMEX", "04" => "NITE", var t => t };
        var datos = new
        {
            identificacion = id, nombre = Regex.Replace(nombre.Trim(), @"\s+", " "), tipo,
            estado = j["situacion"]?["estado"]?.ToString(), moroso = j["situacion"]?["moroso"]?.ToString() == "SI", omiso = j["situacion"]?["omiso"]?.ToString() == "SI",
            regimen = j["regimen"]?["descripcion"]?.ToString(),
            actividades = (j["actividades"] as JsonArray)?.Where(a => a?["estado"]?.ToString() == "A").Select(a => a?["descripcion"]?.ToString()).Where(a => a is not null).Take(5).ToList() ?? [],
            fuente = "Ministerio de Hacienda", consultadoEn = ahora,
        };
        Cache[id] = (ahora.AddHours(24), datos);
        return Results.Ok(datos);
    }
}
