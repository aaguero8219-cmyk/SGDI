using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;

namespace Sgdi.Api.Funciones;

public sealed record NumeracionTipoDto(string Tipo, string Nombre, bool TipoActivo, string? Identificador, string SiglasTipo, string Formato, int Digitos, bool Activa,
    string Ejemplo);
public sealed record NumeracionUnidadDto(string Tipo, Guid UnidadId, string? Identificador, string Efectivo, long Ultimo, string Proximo);
public sealed record UnidadNumeracionDto(Guid Id, string Codigo, string Nombre, bool Activa);
public sealed record NumeracionDto(int Anio, string FormatoPredeterminado, int DigitosPredeterminados, IReadOnlyList<NumeracionTipoDto> Tipos,
    IReadOnlyList<UnidadNumeracionDto> Unidades, IReadOnlyList<NumeracionUnidadDto> Contadores);
public sealed record SolicitudNumeracionTipo([MaxLength(30)] string? Identificador, [Required, MaxLength(80)] string Formato, [Range(1, 10)] int Digitos, bool Activa = true);
/// <param name="Siguiente">Próximo número a entregar este año (deja el contador en Siguiente − 1); null no lo cambia.</param>
public sealed record SolicitudNumeracionUnidad([MaxLength(30)] string? Identificador, [Range(1, 999_999_999)] long? Siguiente);

/// <summary>
/// Numeración oficial por tipo documental: identificador y formato del tipo, identificador propio por unidad y el
/// contador de cada unidad en el año en curso.
/// </summary>
public static class NumeracionApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/numeracion").WithTags("Parametrización");
        g.MapGet("/", Consultar).RequiereAlgunPermiso(Permisos.CatalogosGestionar, Permisos.ParametrosVer);
        g.MapPut("/{tipo}", EditarTipo).RequierePermiso(Permisos.CatalogosGestionar);
        g.MapPut("/{tipo}/unidades/{unidadId:guid}", EditarUnidad).RequierePermiso(Permisos.CatalogosGestionar);
    }

    private static async Task<IResult> Consultar(SgdiDbContext db, ServicioNumeracion numeracion, TimeProvider reloj, CancellationToken ct)
    {
        var anio = reloj.GetUtcNow().Year;
        var tipos = await db.Catalogos.AsNoTracking().Where(c => c.Catalogo == "tipo_documental").OrderBy(c => c.Orden).ThenBy(c => c.Nombre).ToListAsync(ct);
        var filas = await db.Numeraciones.AsNoTracking().ToListAsync(ct);
        var unidades = await db.Unidades.AsNoTracking().OrderBy(u => u.Nombre).Select(u => new UnidadNumeracionDto(u.Id, u.Codigo, u.Nombre, u.Activa)).ToListAsync(ct);
        var claves = await db.Set<Consecutivo>().AsNoTracking().Where(c => c.Anio == anio && c.Clave.StartsWith("num:")).ToDictionaryAsync(c => c.Clave, c => c.Ultimo, ct);
        var ejemploUnidad = unidades.FirstOrDefault(u => u.Activa);

        var listaTipos = new List<NumeracionTipoDto>();
        var contadores = new List<NumeracionUnidadDto>();
        foreach (var t in tipos)
        {
            var delTipo = filas.FirstOrDefault(f => f.TipoDocumental == t.Codigo && f.UnidadId is null);
            var general = await numeracion.ReglaAsync(t.Codigo, null, ct);
            var ejemplo = ejemploUnidad is null ? general : await numeracion.ReglaAsync(t.Codigo, ejemploUnidad.Id, ct);
            listaTipos.Add(new NumeracionTipoDto(t.Codigo, t.Nombre, t.Activo, delTipo?.Identificador, general.SiglasTipo, general.Formato, general.Digitos, general.Activa,
                ServicioNumeracion.Componer(ejemplo, 1, anio)));
            foreach (var u in unidades)
            {
                var propio = filas.FirstOrDefault(f => f.TipoDocumental == t.Codigo && f.UnidadId == u.Id)?.Identificador;
                var ultimo = claves.GetValueOrDefault(ServicioNumeracion.Clave(t.Codigo, u.Id));
                // Solo se listan las unidades con identificador propio o con documentos numerados este año; el resto usa la regla del tipo.
                if (propio is null && ultimo == 0) continue;
                var r = await numeracion.ReglaAsync(t.Codigo, u.Id, ct);
                contadores.Add(new NumeracionUnidadDto(t.Codigo, u.Id, propio, r.Identificador, ultimo, ServicioNumeracion.Componer(r, ultimo + 1, anio)));
            }
        }
        return Results.Ok(new NumeracionDto(anio, ServicioNumeracion.FormatoPredeterminado, ServicioNumeracion.DigitosPredeterminados, listaTipos, unidades, contadores));
    }

    private static async Task<IResult> EditarTipo(string tipo, SolicitudNumeracionTipo s, SgdiDbContext db, ServicioNumeracion numeracion, TimeProvider reloj,
        CancellationToken ct)
    {
        if (!await db.Catalogos.AnyAsync(c => c.Catalogo == "tipo_documental" && c.Codigo == tipo, ct)) return Respuestas.NoEncontrado("El tipo documental");
        var id = ServicioNumeracion.Limpiar(s.Identificador);
        if (ServicioNumeracion.ValidarIdentificador(id) is { } e1) return Respuestas.Validacion("identificador", e1);
        var formato = s.Formato.Trim();
        if (ServicioNumeracion.ValidarFormato(formato) is { } e2) return Respuestas.Validacion("formato", e2);
        var fila = await db.Numeraciones.FirstOrDefaultAsync(n => n.TipoDocumental == tipo && n.UnidadId == null, ct);
        if (fila is null) db.Numeraciones.Add(fila = new NumeracionDocumental { TipoDocumental = tipo });
        fila.Identificador = id;
        fila.Formato = formato;
        fila.Digitos = s.Digitos;
        fila.Activa = s.Activa;
        await db.SaveChangesAsync(ct);
        var r = await numeracion.ReglaAsync(tipo, null, ct);
        return Results.Ok(new { ejemplo = ServicioNumeracion.Componer(r, 1, reloj.GetUtcNow().Year) });
    }

    private static async Task<IResult> EditarUnidad(string tipo, Guid unidadId, SolicitudNumeracionUnidad s, SgdiDbContext db, ServicioNumeracion numeracion,
        ServicioConsecutivos consecutivos, TimeProvider reloj, CancellationToken ct)
    {
        if (!await db.Catalogos.AnyAsync(c => c.Catalogo == "tipo_documental" && c.Codigo == tipo, ct)) return Respuestas.NoEncontrado("El tipo documental");
        if (!await db.Unidades.AnyAsync(u => u.Id == unidadId, ct)) return Respuestas.NoEncontrado("La unidad");
        var id = ServicioNumeracion.Limpiar(s.Identificador);
        if (ServicioNumeracion.ValidarIdentificador(id) is { } e1) return Respuestas.Validacion("identificador", e1);
        var fila = await db.Numeraciones.FirstOrDefaultAsync(n => n.TipoDocumental == tipo && n.UnidadId == unidadId, ct);
        if (id is null && fila is not null) db.Numeraciones.Remove(fila);
        else if (id is not null)
        {
            if (fila is null) db.Numeraciones.Add(fila = new NumeracionDocumental { TipoDocumental = tipo, UnidadId = unidadId });
            fila.Identificador = id;
        }
        await db.SaveChangesAsync(ct);
        var anio = reloj.GetUtcNow().Year;
        var clave = ServicioNumeracion.Clave(tipo, unidadId);
        if (s.Siguiente is { } sig) await consecutivos.FijarAsync(clave, anio, sig - 1, ct);
        var r = await numeracion.ReglaAsync(tipo, unidadId, ct);
        var ultimo = await consecutivos.UltimoAsync(clave, anio, ct);
        return Results.Ok(new NumeracionUnidadDto(tipo, unidadId, id, r.Identificador, ultimo, ServicioNumeracion.Componer(r, ultimo + 1, anio)));
    }
}
