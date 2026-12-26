using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Produccion;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Solicitud formal de autorización de eliminación ante la Comisión Nacional de Selección y Eliminación de Documentos (Ley 7202,
/// art. 33, y su reglamento): oficio con la relación por serie (fechas extremas, cantidad de expedientes, folios y volumen
/// digital), el acuerdo del comité institucional y el fundamento. Se descarga en PDF para firmarlo y remitirlo; la resolución
/// de la CNSED se registra luego como aval del acta.
/// </summary>
public static class SolicitudCnsed
{
    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapGet("/api/disposicion/actas/{id:guid}/solicitud-cnsed", Generar).WithTags("Retención y disposición").RequierePermiso(Permisos.DisposicionGestionar);

    private sealed record FilaSerie(string Serie, string Nombre, int Expedientes, DateOnly? Desde, DateOnly? Hasta, int Folios, long Bytes, string Plazo);

    private static async Task<IResult> Generar(Guid id, SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var acta = await db.Actas.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct);
        if (acta is null) return Results.NotFound();
        if (acta.Tipo != TipoActa.Eliminacion) return Respuestas.Error("La solicitud a la CNSED es para actas de eliminación.", 409);
        if (acta.Estado is not (EstadoActa.Aprobada or EstadoActa.Ejecutada)) return Respuestas.Error("Primero el comité institucional debe aprobar el acta.", 409);
        var filas = await db.ActasExpedientes.AsNoTracking().Where(x => x.ActaId == id)
            .Select(x => new { serie = x.Expediente != null ? x.Expediente.Serie : null, x.FechaInicial, x.FechaFinal, x.Folios, x.Bytes }).ToListAsync(ct);
        var series = await db.Clasificacion.AsNoTracking().ToDictionaryAsync(n => n.Codigo, ct);
        var porSerie = filas.GroupBy(f => f.serie ?? "—").Select(g =>
        {
            var n = series.GetValueOrDefault(g.Key);
            return new FilaSerie(g.Key, n?.Nombre ?? "Sin serie", g.Count(), g.Min(x => x.FechaInicial), g.Max(x => x.FechaFinal), g.Sum(x => x.Folios ?? 0), g.Sum(x => x.Bytes),
                n is null ? "—" : $"{n.PlazoGestionAnios} + {n.PlazoCentralAnios} años");
        }).OrderBy(f => f.Serie).ToList();
        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
        var lugar = await parametros.TextoAsync(ClavesParametro.LugarEmision, ct) ?? "San José";
        var pdf = Pdf(empresa, lugar, acta, porSerie, DateTimeOffset.UtcNow);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "disposicion.solicitud_cnsed", Descripcion: $"Solicitud a la CNSED del acta {acta.Codigo}.",
            EntidadTipo: "ActaDisposicion", EntidadId: id.ToString()), ct);
        return Results.File(pdf, "application/pdf", $"solicitud-cnsed-{acta.Codigo}.pdf");
    }

    private static byte[] Pdf(string empresa, string lugar, ActaDisposicion acta, IReadOnlyList<FilaSerie> series, DateTimeOffset ahora)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var cr = ahora.ToOffset(TimeSpan.FromHours(-6));
        static string Mb(long b) => b <= 0 ? "—" : $"{b / 1048576.0:0.0} MB";
        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(2.2f, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(10.5f).FontColor("#111827").LineHeight(1.35f));
            p.Content().Column(c =>
            {
                c.Spacing(9);
                if (empresa.Length > 0) c.Item().AlignCenter().Text(empresa).Bold().FontSize(12);
                c.Item().AlignRight().Text($"{lugar}, {cr:dd/MM/yyyy}");
                c.Item().Text(t => { t.Line("Señores"); t.Line("Comisión Nacional de Selección y Eliminación de Documentos"); t.Line("Dirección General del Archivo Nacional"); });
                c.Item().Text($"Asunto: solicitud de autorización de eliminación de documentos · acta {acta.Codigo}").SemiBold();
                c.Item().Text("Estimados señores:");
                c.Item().Text("De conformidad con el artículo 33 de la Ley 7202 del Sistema Nacional de Archivos y su reglamento, el Comité Institucional de Selección y Eliminación " +
                    $"de Documentos, mediante {(string.IsNullOrWhiteSpace(acta.Acuerdo) ? "el acta indicada" : $"el acuerdo {acta.Acuerdo}")}, aprobó la eliminación de los documentos que se " +
                    "detallan, por haber cumplido su plazo de conservación según la tabla de plazos de conservación documental vigente y carecer de valor científico-cultural. " +
                    "Por lo anterior, se solicita la autorización correspondiente.");
                c.Item().Text($"Justificación: {acta.Justificacion}");
                c.Item().Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.ConstantColumn(60); cd.RelativeColumn(3); cd.ConstantColumn(50); cd.ConstantColumn(110); cd.ConstantColumn(45); cd.ConstantColumn(55); cd.ConstantColumn(60); });
                    t.Header(h => { foreach (var e in (string[])["Serie", "Nombre", "Exp.", "Fechas extremas", "Folios", "Volumen", "Plazo"]) h.Cell().BorderBottom(1).PaddingVertical(3).Text(e).SemiBold().FontSize(9); });
                    foreach (var f in series)
                    {
                        void Celda(string v) => t.Cell().BorderBottom(0.4f).BorderColor("#d1d5db").PaddingVertical(2).PaddingRight(3).Text(v).FontSize(9);
                        Celda(f.Serie); Celda(f.Nombre); Celda(f.Expedientes.ToString());
                        Celda(f.Desde is null ? "—" : $"{f.Desde:dd/MM/yyyy} – {f.Hasta:dd/MM/yyyy}"); Celda(f.Folios > 0 ? f.Folios.ToString() : "—"); Celda(Mb(f.Bytes)); Celda(f.Plazo);
                    }
                });
                c.Item().Text($"Total: {series.Sum(s => s.Expedientes)} expedientes; {series.Sum(s => s.Folios)} folios; {Mb(series.Sum(s => s.Bytes))} en soporte electrónico. " +
                    "Ninguno tiene bloqueo legal vigente ni pertenece a series con declaratoria de valor científico-cultural. Se adjunta el acta con la relación de expedientes.");
                c.Item().Text("Atentamente,");
                c.Item().PaddingTop(40).Text("Presidencia del Comité Institucional de Selección y Eliminación de Documentos");
            });
            p.Footer().AlignRight().Text(t => { t.Span("Página "); t.CurrentPageNumber(); t.Span(" de "); t.TotalPages(); });
        })).GenerarAccesible($"Solicitud a la CNSED · acta {acta.Codigo}", empresa);
    }
}
