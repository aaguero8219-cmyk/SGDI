using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Api.Web;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>
/// Puntos de seguimiento de acuerdos para el orden del día (capacidad 16): vencidos, informes periódicos atrasados o por revisar,
/// cumplimientos por validar, prórrogas y recursos por resolver, y suspendidos. La Secretaría los consulta o descarga en PDF, y la
/// revisión diaria se los recuerda en los días previos a cada sesión registrada.
/// </summary>
public static class OrdenDelDiaAcuerdosApi
{
    public sealed record PuntoAgenda(string Seccion, Guid AcuerdoId, string Numero, string Titulo, string? Responsable, string Detalle);

    public sealed record SesionProxima(Guid Id, string Numero, DateOnly Fecha);

    public sealed record OrdenDelDia(string Organo, SesionProxima? Sesion, DateOnly Corte, IReadOnlyList<PuntoAgenda> Puntos);

    /// <summary>Orden de las secciones en la consulta y en el PDF.</summary>
    internal static readonly string[] Secciones =
        ["Acuerdos vencidos", "Informes periódicos", "Cumplimientos por validar", "Prórrogas por resolver", "Recursos en trámite", "Acuerdos suspendidos"];

    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapGet("/api/acuerdos/orden-del-dia", Consultar).WithTags("Acuerdos").RequierePermiso(Permisos.AcuerdosVer);

    private static async Task<IResult> Consultar(Guid organo, string? formato, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ServicioAcuerdos servicio, IServicioParametros parametros, CancellationToken ct)
    {
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        if (!amb.EsSecretaria(organo) && !amb.Total) return Respuestas.Error("Solo la Secretaría del órgano prepara su orden del día.", 403);
        var o = await db.OrganosColegiados.AsNoTracking().FirstOrDefaultAsync(x => x.Id == organo, ct);
        if (o is null) return Respuestas.NoEncontrado("El órgano");
        var hoy = await servicio.HoyAsync(ct);
        var sesion = await db.SesionesOrgano.AsNoTracking().Where(s => s.OrganoId == organo && s.Fecha >= hoy).OrderBy(s => s.Fecha)
            .Select(s => new SesionProxima(s.Id, s.Numero, s.Fecha)).FirstOrDefaultAsync(ct);
        var datos = new OrdenDelDia(o.Nombre, sesion, hoy, await PuntosAsync(db, organo, hoy, await servicio.FeriadosAsync(ct), ct));
        if (!string.Equals(formato, "pdf", StringComparison.OrdinalIgnoreCase)) return Results.Ok(datos);
        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
        var color = await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8";
        return Results.File(Pdf(empresa, color, datos), "application/pdf", $"orden-del-dia-{o.Codigo.ToLowerInvariant()}.pdf");
    }

    private static string Titulo(Acuerdo a) => a.NivelAcceso is NivelesAcceso.Confidencial or NivelesAcceso.Restringido ? "(acceso restringido)" : a.Titulo;

    /// <summary>Todo lo que el órgano debería conocer en su próxima sesión sobre el seguimiento de sus acuerdos.</summary>
    internal static async Task<List<PuntoAgenda>> PuntosAsync(SgdiDbContext db, Guid organoId, DateOnly hoy, IReadOnlyCollection<Feriado> feriados, CancellationToken ct)
    {
        var acuerdos = await db.Acuerdos.AsNoTracking()
            .Where(a => a.OrganoId == organoId && (ReglasAcuerdo.Activos.Contains(a.Estado) || a.Estado == EstadoAcuerdo.EnValidacion || a.Estado == EstadoAcuerdo.Suspendido))
            .OrderBy(a => a.VenceEn).ThenBy(a => a.Numero).ToListAsync(ct);
        if (acuerdos.Count == 0) return [];
        var ids = acuerdos.Select(a => a.Id).ToList();
        var responsables = (await (from x in db.AsignacionesAcuerdo.AsNoTracking()
                                   join u in db.Usuarios.AsNoTracking() on x.UsuarioId equals u.Id
                                   where ids.Contains(x.AcuerdoId) && x.Activa
                                   orderby x.Principal descending
                                   select new { x.AcuerdoId, u.NombreCompleto }).ToListAsync(ct))
            .GroupBy(x => x.AcuerdoId).ToDictionary(g => g.Key, g => g.First().NombreCompleto);
        var informes = await db.InformesPeriodicos.AsNoTracking()
            .Where(x => ids.Contains(x.AcuerdoId) && (x.Estado == EstadoInforme.Presentado || (x.Estado != EstadoInforme.Aceptado && x.Vence < hoy)))
            .OrderBy(x => x.Vence).ToListAsync(ct);
        var prorrogas = await db.ProrrogasAcuerdo.AsNoTracking().Where(x => ids.Contains(x.AcuerdoId) && x.Estado == EstadoProrroga.Pendiente).ToListAsync(ct);
        var recursos = await db.RecursosAcuerdo.AsNoTracking().Where(x => ids.Contains(x.AcuerdoId) && x.Resultado == null).OrderBy(x => x.Fecha).ToListAsync(ct);
        var porId = acuerdos.ToDictionary(a => a.Id);
        var r = new List<PuntoAgenda>();
        PuntoAgenda P(string seccion, Acuerdo a, string detalle) => new(seccion, a.Id, a.Numero, Titulo(a), responsables.GetValueOrDefault(a.Id), detalle);

        // Los periódicos se informan por cada informe atrasado, no como acuerdo vencido.
        foreach (var a in acuerdos.Where(a => a.Periodicidad is null && ReglasAcuerdo.Atrasado(a.Estado, a.VenceEn, hoy)))
        {
            var atraso = ReglasAcuerdo.DiasAtraso(a.Estado, a.VenceEn, hoy, feriados);
            var dias = atraso > 0 ? $" ({atraso} {(atraso == 1 ? "día hábil" : "días hábiles")} de atraso)" : "";
            r.Add(P(Secciones[0], a, $"Venció el {a.VenceEn:dd/MM/yyyy}{dias}. Avance: {a.Avance} %."));
        }
        foreach (var i in informes)
            r.Add(P(Secciones[1], porId[i.AcuerdoId], i.Estado == EstadoInforme.Presentado
                ? $"Informe {i.Numero} presentado el {i.PresentadoEn:dd/MM/yyyy}; falta la revisión de la Secretaría."
                : $"Informe {i.Numero} venció el {i.Vence:dd/MM/yyyy} sin presentarse{(i.Estado == EstadoInforme.Devuelto ? " (fue devuelto para corregir)" : "")}."));
        foreach (var a in acuerdos.Where(a => a.Estado == EstadoAcuerdo.EnValidacion))
            r.Add(P(Secciones[2], a, "El responsable lo dio por finalizado; falta validar el cumplimiento."));
        foreach (var p in prorrogas)
            r.Add(P(Secciones[3], porId[p.AcuerdoId], $"Pide pasar el vencimiento del {p.FechaActual:dd/MM/yyyy} al {p.FechaPropuesta:dd/MM/yyyy}. Motivo: {p.Motivo}"));
        foreach (var x in recursos)
            r.Add(P(Secciones[4], porId[x.AcuerdoId], $"{(x.Tipo == TipoRecurso.Veto ? "Veto" : $"Recurso de {ReglasAcuerdo.NombreRecurso(x.Tipo)}")} interpuesto por {x.Recurrente} el {x.Fecha:dd/MM/yyyy}"
                + $"{(x.SuspendeEjecucion ? ", con efecto suspensivo" : "")}."));
        foreach (var a in acuerdos.Where(a => a.Estado == EstadoAcuerdo.Suspendido))
            r.Add(P(Secciones[5], a, $"Suspendido desde el {a.SuspendidoEn:dd/MM/yyyy}. {a.MotivoSuspension}"));
        return r;
    }

    internal static byte[] Pdf(string empresa, string color, OrdenDelDia d)
        => Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(2, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(9.5f).FontColor("#1f2937"));
            p.Header().PaddingBottom(10).Column(c =>
            {
                if (empresa.Length > 0) c.Item().Text(empresa).FontSize(13).Bold().FontColor(color);
                c.Item().Text($"{d.Organo}: seguimiento de acuerdos para el orden del día").FontSize(15).SemiBold();
                c.Item().Text(d.Sesion is { } s ? $"Sesión {s.Numero} del {s.Fecha:dd/MM/yyyy} · corte al {d.Corte:dd/MM/yyyy}" : $"Corte al {d.Corte:dd/MM/yyyy}").FontColor("#6b7280");
                c.Item().PaddingTop(6).LineHorizontal(1.2f).LineColor(color);
            });
            p.Content().Column(c =>
            {
                c.Spacing(12);
                if (d.Puntos.Count == 0)
                {
                    c.Item().Text("No hay acuerdos vencidos ni asuntos de seguimiento pendientes para esta sesión.");
                    return;
                }
                var n = 0;
                foreach (var seccion in Secciones)
                {
                    var puntos = d.Puntos.Where(x => x.Seccion == seccion).ToList();
                    if (puntos.Count == 0) continue;
                    c.Item().Text($"{++n}. {seccion} ({puntos.Count})").FontSize(11.5f).SemiBold().FontColor(color);
                    c.Item().Table(tb =>
                    {
                        tb.ColumnsDefinition(cd => { cd.RelativeColumn(2.2f); cd.RelativeColumn(3.4f); cd.RelativeColumn(2.2f); cd.RelativeColumn(4.2f); });
                        tb.Header(h => { foreach (var e in (string[])["Acuerdo", "Título", "Responsable", "Situación"]) h.Cell().BorderBottom(1).BorderColor(color).PaddingVertical(3).Text(e).SemiBold(); });
                        foreach (var x in puntos)
                            foreach (var v in (string[])[x.Numero, x.Titulo, x.Responsable ?? "—", x.Detalle])
                                tb.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(3).PaddingRight(4).Text(v);
                    });
                }
            });
            p.Footer().AlignCenter().Text(t => { t.Span("Control de acuerdos · página ").FontSize(8).FontColor("#9ca3af"); t.CurrentPageNumber().FontSize(8).FontColor("#9ca3af"); });
        })).WithMetadata(new DocumentMetadata { Title = $"Orden del día: seguimiento de acuerdos de {d.Organo}", Author = empresa }).GeneratePdf();
}
