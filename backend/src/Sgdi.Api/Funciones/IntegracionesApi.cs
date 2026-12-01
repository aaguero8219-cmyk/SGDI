using System.ComponentModel.DataAnnotations;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Integraciones;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudAjustes([Required] Dictionary<string, string?> Valores);
public sealed record SolicitudPrueba([Required, MaxLength(200)] string Grupo, Dictionary<string, string?>? Valores);

/// <summary>
/// Integraciones configurables desde la pantalla (correo, almacenamiento, proveedores OIDC, servicio de firma). Lista cerrada
/// de claves, secretos cifrados que nunca se devuelven, y pruebas de conexión que no envían un secreto guardado a otro destino.
/// </summary>
public static class IntegracionesApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/integraciones").WithTags("Integraciones").RequierePermiso(Permisos.IntegracionesGestionar);
        g.MapGet("/", async (ServicioAjustes s, CancellationToken ct) => Results.Ok(await s.ListarAsync(ct)));
        g.MapPut("/", Guardar);
        g.MapPost("/probar", Probar);
        g.MapDelete("/{grupo}", Quitar);
    }

    private static async Task<IResult> Guardar(SolicitudAjustes s, HttpContext http, ServicioAjustes ajustes, IRegistroBitacora bitacora, ConfirmacionReforzada confirmacion, CancellationToken ct)
    {
        if (s.Valores.Count == 0) return Respuestas.Error("No hay cambios.");
        if (await confirmacion.RequerirAsync(http, "integraciones.guardar", s.Valores.OrderBy(x => x.Key, StringComparer.Ordinal).ToList(),
                $"modificar la integración {string.Join(", ", s.Valores.Keys.Select(CatalogoAjustes.GrupoDe).Distinct())}", ct) is { } pendiente) return pendiente;
        var (ok, campo, error) = await ajustes.GuardarAsync(s.Valores, http.User.IdObligatorio(), ct);
        if (!ok) return Respuestas.Validacion(campo ?? "valores", error!);
        await ajustes.RecargarAsync(http.RequestServices, ct);
        // En la bitácora van las claves cambiadas, nunca los valores (pueden ser secretos).
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "integracion.cambio", Severidad: SeveridadEvento.Alta,
            Descripcion: $"Cambio de integraciones: {string.Join(", ", s.Valores.Keys.Select(CatalogoAjustes.GrupoDe).Distinct())}.",
            Detalle: new { claves = s.Valores.Keys }), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Probar(SolicitudPrueba s, ServicioAjustes ajustes, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var grupo = s.Grupo.Trim();
        var valido = CatalogoAjustes.Fijos.Any(f => f.Grupo == grupo)
            || grupo.StartsWith(CatalogoAjustes.PrefijoOidc + ":", StringComparison.Ordinal) && CatalogoAjustes.IdProveedor().IsMatch(grupo[(CatalogoAjustes.PrefijoOidc.Length + 1)..]);
        if (!valido) return Respuestas.Validacion("grupo", "Grupo de integración desconocido.");
        if (s.Valores is not null)
            foreach (var (clave, valor) in s.Valores)
            {
                var d = CatalogoAjustes.Buscar(clave);
                if (d is null || CatalogoAjustes.GrupoDe(clave) != grupo) return Respuestas.Validacion(clave, "Este ajuste no pertenece al grupo.");
                if (ServicioAjustes.Validar(d, valor?.Trim()) is { } e) return Respuestas.Validacion(clave, e);
            }
        var r = await ProbadorIntegraciones.ProbarAsync(grupo, ajustes.Efectivos(grupo, s.Valores), ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "integracion.prueba", r.Ok ? ResultadoEvento.Exito : ResultadoEvento.Fallo,
            Descripcion: $"Prueba de conexión de {grupo}: {(r.Ok ? "correcta" : "falló")}."), ct);
        return Results.Ok(r);
    }

    private static async Task<IResult> Quitar(string grupo, HttpContext http, ServicioAjustes ajustes, IRegistroBitacora bitacora, ConfirmacionReforzada confirmacion, CancellationToken ct)
    {
        grupo = Uri.UnescapeDataString(grupo);
        if (await confirmacion.RequerirAsync(http, "integraciones.quitar", grupo, $"quitar la integración {grupo}", ct) is { } pendiente) return pendiente;
        if (!CatalogoAjustes.Fijos.Any(f => f.Grupo == grupo) && !grupo.StartsWith(CatalogoAjustes.PrefijoOidc + ":", StringComparison.Ordinal))
            return Respuestas.Validacion("grupo", "Grupo de integración desconocido.");
        var n = await ajustes.QuitarGrupoAsync(grupo, ct);
        await ajustes.RecargarAsync(http.RequestServices, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "integracion.cambio", Severidad: SeveridadEvento.Alta,
            Descripcion: $"Se quitaron {n} ajuste(s) de {grupo}: vuelve a regir la configuración del servidor."), ct);
        return Results.Ok(new { quitados = n });
    }
}
