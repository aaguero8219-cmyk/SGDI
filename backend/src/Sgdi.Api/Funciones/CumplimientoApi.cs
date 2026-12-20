using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Acuerdos;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Api.Funciones;

public sealed record IndicadorCumplimiento(string Clave, string Titulo, int Valor, string Nivel, string Detalle, string? Enlace);
public sealed record GrupoCumplimiento(string Titulo, IReadOnlyList<IndicadorCumplimiento> Indicadores);
public sealed record TableroCumplimiento(DateTimeOffset Generado, int Alertas, IReadOnlyList<GrupoCumplimiento> Grupos);

/// <summary>
/// Tablero de cumplimiento: en una sola vista, lo que puede dejar a la organización expuesta en una auditoría (retenciones por
/// vencer o vencidas, congelamientos vigentes, firmas pendientes, préstamos vencidos, documentos sin clasificar y accesos
/// externos abiertos). Cada indicador lleva a la pantalla donde se atiende. Solo cuenta: nunca muestra contenido.
/// </summary>
public static class CumplimientoApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/cumplimiento", Tablero).WithTags("Cumplimiento").RequierePermiso(Permisos.ReportesVer);
        app.MapGet("/api/cumplimiento/pdf", Pdf).WithTags("Cumplimiento").RequierePermiso(Permisos.ReportesVer);
    }

    private static string Nivel(int valor, int alerta, int critico = int.MaxValue) => valor >= critico ? "critico" : valor >= alerta ? "alerta" : "ok";

    internal static async Task<TableroCumplimiento> CalcularAsync(SgdiDbContext db, DateTimeOffset ahora, CancellationToken ct)
    {
        var r = await Disposicion.ResumenAsync(db, ahora, ct);
        var en30 = ahora.AddDays(30);
        var en3 = ahora.AddDays(3);

        var congelamientos = await db.Congelamientos.CountAsync(c => c.Activo, ct);
        var retenidos = await db.ElementosCongelados.CountAsync(e => db.Congelamientos.Any(c => c.Id == e.CongelamientoId && c.Activo), ct);

        var invitaciones = await db.InvitacionesFirma.AsNoTracking().Where(i => i.Estado == EstadoInvitacionFirma.Pendiente && i.SobreId == null)
            .Select(i => i.VenceEn).ToListAsync(ct);
        var sobres = await db.SobresFirma.AsNoTracking().Where(s => s.Estado == EstadoSobreFirma.EnCurso).Select(s => s.VenceEn).ToListAsync(ct);
        var firmasInternas = await db.FirmasRubrica.CountAsync(s => s.Estado == EstadoFirmaRubrica.Pendiente && !s.Externa, ct);

        var prestamosVencidos = await db.Prestamos.CountAsync(p => p.Estado == EstadoPrestamo.Entregado && p.VenceEn != null && p.VenceEn < ahora, ct);
        var prestamosPorVencer = await db.Prestamos.CountAsync(p => p.Estado == EstadoPrestamo.Entregado && p.VenceEn != null && p.VenceEn >= ahora && p.VenceEn < en3, ct);
        var prestamosPorAprobar = await db.Prestamos.CountAsync(p => p.Estado == EstadoPrestamo.Solicitado, ct);

        var vigentes = db.Documentos.AsNoTracking().Where(d => d.Estado == EstadoDocumento.Registrado);
        var sinExpediente = await vigentes.CountAsync(d => d.ExpedienteId == null, ct);
        var sinSerie = await vigentes.CountAsync(d => d.ExpedienteId == null && (d.Serie == null || d.Serie == ""), ct);
        var obligatorios = await db.CamposTipoDocumental.AsNoTracking().Where(c => c.Activo && c.Obligatorio).Select(c => new { c.TipoDocumental, c.Clave }).ToListAsync(ct);
        var faltanDatos = 0;
        foreach (var g in obligatorios.GroupBy(c => c.TipoDocumental))
        {
            var claves = g.Select(x => x.Clave).ToList();
            faltanDatos += await vigentes.CountAsync(d => d.TipoDocumental == g.Key
                && db.ValoresMetadato.Count(v => v.DocumentoId == d.Id && claves.Contains(v.Clave)) < claves.Count, ct);
        }

        var salas = await db.SalasDatos.AsNoTracking().Where(s => s.Activa && s.VenceEn > ahora).Select(s => s.VenceEn).ToListAsync(ct);
        var enlacesPublicos = await db.InvitacionesFirma.CountAsync(i => i.Estado == EstadoInvitacionFirma.Pendiente && i.Enviada && i.VenceEn > ahora, ct);

        var hoyAc = DateOnly.FromDateTime(ahora.ToOffset(TimeSpan.FromHours(-6)).DateTime);
        var acVencidos = await db.Acuerdos.CountAsync(a => (a.Estado == EstadoAcuerdo.PorIniciar || a.Estado == EstadoAcuerdo.EnProceso) && a.VenceEn < hoyAc, ct);
        var acValidar = await db.Acuerdos.CountAsync(a => a.Estado == EstadoAcuerdo.EnValidacion, ct);
        var acFirmeza = await db.Acuerdos.CountAsync(a => a.Estado == EstadoAcuerdo.PendienteFirmeza, ct);
        var acProrrogas = await db.ProrrogasAcuerdo.CountAsync(x => x.Estado == EstadoProrroga.Pendiente, ct);
        var grupos = new List<GrupoCumplimiento>
        {
            new("Retención documental",
            [
                new("por_disponer", "Plazo de retención cumplido", r.PorDisponer, Nivel(r.PorDisponer, 1, 50), "Expedientes y documentos que ya deben eliminarse o conservarse por acta.", "/retencion"),
                new("por_transferir", "Por transferir", r.PorTransferir, Nivel(r.PorTransferir, 1, 50), "Cumplieron su plazo en la fase actual y deben pasar al archivo siguiente.", "/retencion"),
                new("proximos", "Vencen en 90 días", r.ProximosNoventaDias, "info", "Expedientes cerrados cuyo plazo vence pronto.", "/retencion"),
                new("actas", "Actas en curso", r.ActasPorAprobar + r.ActasPorEjecutar, Nivel(r.ActasPorAprobar + r.ActasPorEjecutar, 5), $"{r.ActasPorAprobar} por aprobar, {r.ActasPorEjecutar} por ejecutar.", "/retencion"),
            ]),
            new("Retenciones legales",
            [
                new("congelamientos", "Congelamientos vigentes", congelamientos, "info", $"{retenidos} expedientes o documentos retenidos: no se pueden eliminar ni anular.", "/congelamientos"),
                new("bloqueos", "Con bloqueo legal", r.Bloqueados, "info", "Expedientes y documentos detenidos en su disposición.", "/retencion"),
            ]),
            new("Firmas",
            [
                new("firmas_externas", "Firmas externas pendientes", invitaciones.Count, Nivel(invitaciones.Count(v => v < en3), 1), $"{invitaciones.Count(v => v < en3)} vencen en los próximos 3 días.", null),
                new("sobres", "Sobres de firma en curso", sobres.Count, Nivel(sobres.Count(v => v < en3), 1), $"{sobres.Count(v => v < en3)} vencen en los próximos 3 días.", null),
                new("firmas_internas", "Firmas digitales pendientes", firmasInternas, Nivel(firmasInternas, 10), "Solicitudes de Firma Digital (tarjeta) sin firmar.", "/tareas"),
            ]),
            new("Préstamos",
            [
                new("prestamos_vencidos", "Préstamos vencidos", prestamosVencidos, Nivel(prestamosVencidos, 1, 10), "Expedientes entregados que debieron devolverse.", "/prestamos"),
                new("prestamos_por_vencer", "Vencen en 3 días", prestamosPorVencer, "info", "Expedientes entregados con devolución cercana.", "/prestamos"),
                new("prestamos_por_aprobar", "Solicitudes por atender", prestamosPorAprobar, Nivel(prestamosPorAprobar, 10), "Préstamos solicitados que nadie ha aprobado ni rechazado.", "/prestamos"),
            ]),
            new("Clasificación",
            [
                new("sin_expediente", "Documentos fuera de expediente", sinExpediente, Nivel(sinExpediente, 50), "Documentos vigentes que no están en ningún expediente.", "/documentos"),
                new("sin_serie", "Sin serie documental", sinSerie + r.SinSerie, Nivel(sinSerie + r.SinSerie, 1, 50), "Sin serie no se puede calcular su retención.", "/retencion"),
                new("faltan_datos", "Faltan datos obligatorios del tipo", faltanDatos, Nivel(faltanDatos, 1, 50), "Documentos registrados antes de que el campo fuera obligatorio.", "/buscar/campos"),
            ]),
            new("Accesos externos",
            [
                new("salas", "Salas de datos abiertas", salas.Count, "info", $"{salas.Count(v => v < en30)} vencen en 30 días; cada consulta queda registrada.", null),
                new("enlaces_firma", "Enlaces de firma vigentes", enlacesPublicos, "info", "Enlaces enviados por correo a firmantes que aún no resuelven.", null),
            ]),
            new("Acuerdos de órganos colegiados", [
                new("acuerdos_vencidos", "Acuerdos vencidos", acVencidos, Nivel(acVencidos, 1, 20), "Acuerdos comunicados cuyo plazo venció sin cumplirse.", "/acuerdos?atrasado=true"),
                new("acuerdos_validar", "Cumplimientos por validar", acValidar, Nivel(acValidar, 10), "Acuerdos que el responsable dio por finalizados y esperan a la Secretaría.", "/acuerdos"),
                new("acuerdos_firmeza", "Pendientes de firmeza", acFirmeza, "info", "Acuerdos ordinarios que esperan la aprobación del acta.", "/acuerdos"),
                new("acuerdos_prorrogas", "Prórrogas por resolver", acProrrogas, Nivel(acProrrogas, 5), "Solicitudes de más plazo sin respuesta.", "/acuerdos"),
            ]),
        };
        return new TableroCumplimiento(ahora, grupos.SelectMany(g => g.Indicadores).Count(i => i.Nivel is "alerta" or "critico"), grupos);
    }

    private static async Task<IResult> Tablero(SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
        => Results.Ok(await CalcularAsync(db, reloj.GetUtcNow(), ct));

    private static async Task<IResult> Pdf(SgdiDbContext db, TimeProvider reloj, Sgdi.Infraestructura.Parametrizacion.IServicioParametros parametros, CancellationToken ct)
    {
        var t = await CalcularAsync(db, reloj.GetUtcNow(), ct);
        var empresa = await parametros.TextoAsync(Sgdi.Infraestructura.Parametrizacion.ClavesParametro.NombreEmpresa, ct) ?? "";
        var color = await parametros.TextoAsync(Sgdi.Infraestructura.Parametrizacion.ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8";
        var pdf = Document.Create(d => d.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(2, Unit.Centimetre);
            p.DefaultTextStyle(x => x.FontSize(9.5f).FontColor("#1f2937"));
            p.Header().PaddingBottom(8).Column(c =>
            {
                if (empresa.Length > 0) c.Item().Text(empresa).FontSize(13).Bold().FontColor(color);
                c.Item().Text("Informe de cumplimiento documental").FontSize(16).SemiBold();
                c.Item().Text($"Corte al {t.Generado.ToOffset(TimeSpan.FromHours(-6)):dd/MM/yyyy HH:mm} · {t.Alertas} indicadores requieren atención").FontColor("#6b7280");
                c.Item().PaddingTop(6).LineHorizontal(1.2f).LineColor(color);
            });
            p.Content().Column(c =>
            {
                c.Spacing(10);
                foreach (var g in t.Grupos)
                {
                    c.Item().Text(g.Titulo).FontSize(11).SemiBold().FontColor(color);
                    c.Item().Table(tb =>
                    {
                        tb.ColumnsDefinition(cd => { cd.RelativeColumn(3); cd.ConstantColumn(50); cd.ConstantColumn(60); cd.RelativeColumn(5); });
                        foreach (var i in g.Indicadores)
                        {
                            tb.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(3).Text(i.Titulo);
                            tb.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(3).AlignRight().Text(i.Valor.ToString(System.Globalization.CultureInfo.InvariantCulture)).SemiBold();
                            tb.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(3).PaddingLeft(8).Text(i.Nivel switch
                            {
                                "critico" => "Crítico", "alerta" => "Atender", "ok" => "En orden", _ => "Informativo",
                            }).FontColor(i.Nivel switch { "critico" => "#b91c1c", "alerta" => "#b45309", "ok" => "#15803d", _ => "#6b7280" });
                            tb.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(3).Text(i.Detalle).FontSize(8.5f).FontColor("#4b5563");
                        }
                    });
                }
            });
            p.Footer().AlignCenter().Text(x => { x.Span("Página ").FontSize(8).FontColor("#9ca3af"); x.CurrentPageNumber().FontSize(8).FontColor("#9ca3af"); });
        })).GeneratePdf();
        return Results.File(pdf, "application/pdf", $"cumplimiento-{t.Generado:yyyyMMdd}.pdf");
    }
}
