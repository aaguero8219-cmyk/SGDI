using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Tomos del expediente: se calculan solos a partir del orden de incorporación y las páginas de cada documento, en bloques de
/// hasta N folios (parámetro), sin partir un documento entre dos tomos. Sirven para consultar, imprimir y certificar por partes.
/// </summary>
public static class TomosExpediente
{
    public sealed record Tomo(int Numero, int FolioDesde, int FolioHasta, int Documentos, string PrimerDocumento, string UltimoDocumento, IReadOnlyList<Guid> Ids);

    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapGet("/api/expedientes/{id:guid}/tomos", Listar).WithTags("Expedientes").RequierePermiso(Permisos.ExpedientesVer);

    internal static async Task<IReadOnlyList<Tomo>> CalcularAsync(SgdiDbContext db, IServicioParametros parametros, Guid expedienteId, CancellationToken ct)
    {
        var limite = await parametros.EnteroAsync(ClavesParametro.FoliosPorTomo, 200, ct);
        var docs = await db.Documentos.AsNoTracking().Where(d => d.ExpedienteId == expedienteId && d.TipoDocumental != "IDX")
            .OrderBy(d => d.Folio == null).ThenBy(d => d.Folio).ThenBy(d => d.CreadoEn)
            .Select(d => new { d.Id, d.Codigo, paginas = d.Versiones.Where(v => v.DestruidaEn == null).OrderByDescending(v => v.Numero).Select(v => v.Paginas).FirstOrDefault() })
            .ToListAsync(ct);
        var tomos = new List<Tomo>();
        var actual = new List<(Guid Id, string Codigo)>();
        int desde = 1, folio = 0, enTomo = 0;
        foreach (var d in docs)
        {
            var p = Math.Max(1, d.paginas ?? 1);
            if (actual.Count > 0 && enTomo + p > limite)
            {
                tomos.Add(new Tomo(tomos.Count + 1, desde, folio, actual.Count, actual[0].Codigo, actual[^1].Codigo, actual.Select(x => x.Id).ToList()));
                actual = []; desde = folio + 1; enTomo = 0;
            }
            actual.Add((d.Id, d.Codigo)); folio += p; enTomo += p;
        }
        if (actual.Count > 0) tomos.Add(new Tomo(tomos.Count + 1, desde, folio, actual.Count, actual[0].Codigo, actual[^1].Codigo, actual.Select(x => x.Id).ToList()));
        return tomos;
    }

    private static async Task<IResult> Listar(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IServicioParametros parametros, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        if (await acceso.NivelExpedienteAsync(sol, id, ct) == NivelPermiso.Ninguno) return await Documentos.NoVisibleAsync(bitacora, "Expediente", id, ct);
        var tomos = await CalcularAsync(db, parametros, id, ct);
        return Results.Ok(new { foliosPorTomo = await parametros.EnteroAsync(ClavesParametro.FoliosPorTomo, 200, ct),
            tomos = tomos.Select(t => new { t.Numero, t.FolioDesde, t.FolioHasta, t.Documentos, t.PrimerDocumento, t.UltimoDocumento }) });
    }
}
