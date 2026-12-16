using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Exportación del informe de una unidad (Excel o PDF) desde el tablero. Lo puede sacar quien ve reportes, o la jefatura de
/// esa unidad (titular o en suplencia).
/// </summary>
public static class InformeUnidad
{
    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapGet("/api/tablero/gestion/unidades/{id:guid}/informe", Exportar).WithTags("Reportes")
            .RequiereAlgunPermiso(Permisos.ReportesVer, Permisos.DocumentosUnidad);

    public static (DateOnly Desde, DateOnly Hasta, DateOnly DesdeAnt, DateOnly HastaAnt) Periodos(string periodo, DateOnly hoy) => InformesUnidad.Periodos(periodo, hoy);
    public static byte[] Csv(string titulo, string rango, IReadOnlyList<FilaInforme> filas, IReadOnlyList<CargaPersona> carga) => InformesUnidad.Csv(titulo, rango, filas, carga);
    public static byte[] Pdf(string empresa, string titulo, string rango, IReadOnlyList<FilaInforme> filas, IReadOnlyList<CargaPersona> carga, DateTimeOffset generado)
        => InformesUnidad.Pdf(empresa, titulo, rango, filas, carga, generado);

    private static async Task<IResult> Exportar(Guid id, string? periodo, string? formato, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        if (!sol.Permisos.Contains(Permisos.ReportesVer) && !((sol.UnidadId == id && sol.Permisos.Contains(Permisos.DocumentosUnidad)) || sol.UnidadesSuplidas.Contains(id)))
            return Respuestas.Error("Solo la jefatura de la unidad o quien ve reportes puede sacar este informe.", StatusCodes.Status403Forbidden);
        periodo = periodo is "semana" or "trimestre" ? periodo : "mes";
        var hoy = DateOnly.FromDateTime(reloj.GetUtcNow().UtcDateTime);
        var (d, h, _, _) = Periodos(periodo, hoy);
        var inf = await InformesUnidad.ArmarAsync(db, parametros, id, d, h, hoy, ct);
        if (inf is null) return Respuestas.NoEncontrado("La unidad");
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "tablero.informe_unidad",
            Descripcion: $"Exportación del informe de {inf.Unidad} ({periodo}, {(formato == "pdf" ? "PDF" : "Excel")}).", EntidadTipo: "Unidad", EntidadId: id.ToString()), ct);
        var archivo = InformesUnidad.NombreArchivo(inf, d, h);
        if (formato == "pdf")
        {
            var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
            return Results.File(Pdf(empresa, inf.Titulo, inf.Rango, inf.Filas, inf.Carga, reloj.GetUtcNow()), "application/pdf", archivo + ".pdf");
        }
        return Results.File(Csv(inf.Titulo, inf.Rango, inf.Filas, inf.Carga), "text/csv; charset=utf-8", archivo + ".csv");
    }
}

public static class CargaPersonas
{
    /// <summary>Completa la carga de cada persona de la lista.</summary>
    public static async Task<List<FuncionarioUnidad>> ConCargaAsync(SgdiDbContext db, Guid? unidadId, List<FuncionarioUnidad> lista, DateOnly hoy, CancellationToken ct)
    {
        if (unidadId is not { } u || lista.Count == 0) return lista;
        var carga = (await DeUnidadAsync(db, u, hoy, ct)).ToDictionary(c => c.UsuarioId);
        return lista.Select(f => carga.TryGetValue(f.Id, out var c) ? f with { Abiertos = c.Abiertos, Vencidos = c.Vencidos } : f).ToList();
    }

    public static Task<List<CargaPersona>> DeUnidadAsync(SgdiDbContext db, Guid unidadId, DateOnly hoy, CancellationToken ct) => InformesUnidad.DeUnidadAsync(db, unidadId, hoy, ct);
}
