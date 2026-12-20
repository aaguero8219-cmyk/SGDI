using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Api.Web;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>Tablero de cumplimiento de acuerdos (por órgano, unidad y tema) y su informe en PDF o Excel.</summary>
public static class IndicadoresAcuerdosApi
{
    private static readonly string[] Encabezados = ["Número", "Órgano", "Sesión", "Título", "Estado", "Responsable", "Unidad", "Avance", "Vence", "Días de atraso", "Recordatorios"];

    public sealed record Grupo(string Nombre, int Total, int Cumplidos, int ATiempo, int EnCurso, int Vencidos, int PorVencer);

    public sealed record Indicadores(int Total, int ConTareas, int Cumplidos, int ATiempo, int FueraDePlazo, int EnCurso, int Vencidos, int PorVencer, int EnValidacion,
        int PendientesFirmeza, double PorcentajeCumplimiento, double PorcentajeATiempo, double? DiasPromedioCumplimiento,
        IReadOnlyList<Grupo> PorOrgano, IReadOnlyList<Grupo> PorUnidad, IReadOnlyList<Grupo> PorTema, bool PuedeAuditar = false);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/acuerdos/indicadores", Tablero).WithTags("Acuerdos").RequierePermiso(Permisos.AcuerdosVer);
        app.MapGet("/api/acuerdos/informe", Informe).WithTags("Acuerdos").RequierePermiso(Permisos.AcuerdosVer);
    }

    /// <summary>Cálculo puro sobre las filas visibles (se prueba sin base de datos).</summary>
    internal static Indicadores Calcular(IReadOnlyList<AcuerdosApi.Fila> filas)
    {
        var conTareas = filas.Where(f => ReglasAcuerdo.GeneraTareas(f.Tipo) && f.Estado != EstadoAcuerdo.Archivado).ToList();
        var cumplidas = conTareas.Where(f => f.Estado == EstadoAcuerdo.Cumplido).ToList();
        // La puntualidad se mide sobre los cumplidos con fecha (los migrados de la matriz pueden no tenerla).
        var conFecha = cumplidas.Where(f => f.CumplidoEn is not null).ToList();
        var aTiempo = conFecha.Count(f => ReglasAcuerdo.CumplidoATiempo(f.CumplidoEn, f.VenceOriginal));
        var dias = cumplidas.Where(f => f.ComunicadoEn is not null && f.CumplidoEn is not null)
            .Select(f => (f.CumplidoEn!.Value - f.ComunicadoEn!.Value).TotalDays).ToList();
        Grupo G(string nombre, IEnumerable<AcuerdosApi.Fila> x)
        {
            var l = x.ToList();
            return new Grupo(nombre, l.Count, l.Count(f => f.Estado == EstadoAcuerdo.Cumplido),
                l.Count(f => f.Estado == EstadoAcuerdo.Cumplido && ReglasAcuerdo.CumplidoATiempo(f.CumplidoEn, f.VenceOriginal)),
                l.Count(f => ReglasAcuerdo.Activos.Contains(f.Estado) || f.Estado == EstadoAcuerdo.EnValidacion), l.Count(f => f.Atrasado), l.Count(f => f.Semaforo == "ambar"));
        }
        return new Indicadores(filas.Count, conTareas.Count, cumplidas.Count, aTiempo, conFecha.Count - aTiempo,
            conTareas.Count(f => ReglasAcuerdo.Activos.Contains(f.Estado) || f.Estado == EstadoAcuerdo.EnValidacion), conTareas.Count(f => f.Atrasado), conTareas.Count(f => f.Semaforo == "ambar"),
            conTareas.Count(f => f.Estado == EstadoAcuerdo.EnValidacion), filas.Count(f => f.Estado == EstadoAcuerdo.PendienteFirmeza),
            Porcentaje(cumplidas.Count, conTareas.Count(f => f.ComunicadoEn is not null)), Porcentaje(aTiempo, conFecha.Count),
            dias.Count == 0 ? null : Math.Round(dias.Average(), 1),
            conTareas.GroupBy(f => f.Organo).Select(g => G(g.Key, g)).OrderByDescending(g => g.Vencidos).ThenBy(g => g.Nombre).ToList(),
            conTareas.Where(f => f.ComunicadoEn is not null).GroupBy(f => f.Unidad ?? "Sin unidad").Select(g => G(g.Key, g)).OrderByDescending(g => g.Vencidos).ThenBy(g => g.Nombre).ToList(),
            conTareas.GroupBy(f => f.Tema ?? "Sin tema").Select(g => G(g.Key, g)).OrderByDescending(g => g.Total).ThenBy(g => g.Nombre).ToList());
    }

    private static double Porcentaje(int parte, int total) => total == 0 ? 0 : Math.Round(100.0 * parte / total, 1);

    private static async Task<(List<AcuerdosApi.Fila> Filas, Indicadores Indicadores, bool Auditor)> DatosAsync(Guid? organo, DateOnly? desde, DateOnly? hasta, HttpContext http, SgdiDbContext db,
        ControlAccesoDocumentos acceso, ServicioAcuerdos servicio, CancellationToken ct)
    {
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        var q = amb.Filtrar(db.Acuerdos, db);
        if (organo is { } o) q = q.Where(a => a.OrganoId == o);
        if (desde is { } d) q = q.Where(a => db.SesionesOrgano.Any(s => s.Id == a.SesionId && s.Fecha >= d));
        if (hasta is { } h) q = q.Where(a => db.SesionesOrgano.Any(s => s.Id == a.SesionId && s.Fecha <= h));
        var filas = await AcuerdosApi.FilasAsync(q, db, await servicio.HoyAsync(ct), await servicio.FeriadosAsync(ct), ct);
        return (filas, Calcular(filas), amb.Total);
    }

    private static async Task<IResult> Tablero(Guid? organo, DateOnly? desde, DateOnly? hasta, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ServicioAcuerdos servicio, CancellationToken ct)
    {
        var (_, ind, auditor) = await DatosAsync(organo, desde, hasta, http, db, acceso, servicio, ct);
        // Auditoría interna y la administración del módulo descargan además el libro con la bitácora completa.
        return Results.Ok(ind with { PuedeAuditar = auditor });
    }

    private static async Task<IResult> Informe(Guid? organo, DateOnly? desde, DateOnly? hasta, string? formato, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ServicioAcuerdos servicio, IServicioParametros parametros, CancellationToken ct)
    {
        var (filas, ind, _) = await DatosAsync(organo, desde, hasta, http, db, acceso, servicio, ct);
        if (string.Equals(formato, "xlsx", StringComparison.OrdinalIgnoreCase))
        {
            var datos = new List<IReadOnlyList<string>> { Encabezados };
            datos.AddRange(filas.Select(f => (IReadOnlyList<string>)[f.Numero, f.Organo, f.Sesion, f.Titulo, NombreEstado(f.Estado), f.Responsable ?? "", f.Unidad ?? "",
                $"{f.Avance} %", f.VenceEn?.ToString("dd/MM/yyyy") ?? "", f.DiasAtraso.ToString(), f.Recordatorios.ToString()]));
            return Results.File(HojaExcel.Crear(datos, "Acuerdos"), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "acuerdos.xlsx");
        }
        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
        var color = await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8";
        var hoy = await servicio.HoyAsync(ct);
        var pdf = Pdf(empresa, color, hoy, desde, hasta, filas, ind);
        return Results.File(pdf, "application/pdf", "informe-acuerdos.pdf");
    }

    internal static string NombreEstado(EstadoAcuerdo e) => e switch
    {
        EstadoAcuerdo.PendienteFirmeza => "Pendiente de firmeza",
        EstadoAcuerdo.EnFirme => "En firme",
        EstadoAcuerdo.PorIniciar => "Por iniciar",
        EstadoAcuerdo.EnProceso => "En proceso",
        EstadoAcuerdo.EnValidacion => "En validación",
        EstadoAcuerdo.Cumplido => "Cumplido",
        EstadoAcuerdo.Archivado => "Archivado",
        EstadoAcuerdo.Suspendido => "Suspendido",
        _ => "Borrador",
    };

    internal static byte[] Pdf(string empresa, string color, DateOnly hoy, DateOnly? desde, DateOnly? hasta, IReadOnlyList<AcuerdosApi.Fila> filas, Indicadores ind)
        => Document.Create(d => d.Page(p =>
        {
            p.Size(PageSizes.Letter.Landscape());
            p.Margin(1.6f, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(8.5f).FontColor("#1f2937"));
            p.Header().PaddingBottom(8).Column(c =>
            {
                if (empresa.Length > 0) c.Item().Text(empresa).FontSize(13).Bold().FontColor(color);
                c.Item().Text("Informe de control de acuerdos").FontSize(16).SemiBold();
                c.Item().Text($"Corte al {hoy:dd/MM/yyyy}{(desde is null && hasta is null ? "" : $" · sesiones del {desde?.ToString("dd/MM/yyyy") ?? "inicio"} al {hasta?.ToString("dd/MM/yyyy") ?? "hoy"}")}")
                    .FontColor("#6b7280");
                c.Item().PaddingTop(6).LineHorizontal(1.2f).LineColor(color);
            });
            p.Content().Column(c =>
            {
                c.Spacing(10);
                c.Item().Text(t =>
                {
                    t.Line($"{ind.ConTareas} acuerdos con tareas · {ind.Cumplidos} cumplidos ({ind.PorcentajeCumplimiento} %) · {ind.PorcentajeATiempo} % a tiempo").SemiBold();
                    t.Line($"{ind.EnCurso} en curso · {ind.Vencidos} vencidos · {ind.PorVencer} por vencer · {ind.EnValidacion} en validación · {ind.PendientesFirmeza} pendientes de firmeza"
                        + (ind.DiasPromedioCumplimiento is { } dp ? $" · {dp} días promedio de cumplimiento" : ""));
                });
                c.Item().Text("Por unidad responsable").FontSize(11).SemiBold().FontColor(color);
                c.Item().Table(tb =>
                {
                    tb.ColumnsDefinition(cd => { cd.RelativeColumn(4); for (var i = 0; i < 5; i++) cd.RelativeColumn(1); });
                    tb.Header(h => { foreach (var e in (string[])["Unidad", "Total", "Cumplidos", "A tiempo", "En curso", "Vencidos"]) h.Cell().BorderBottom(1).BorderColor(color).PaddingVertical(3).Text(e).SemiBold(); });
                    foreach (var g in ind.PorUnidad)
                        foreach (var v in (string[])[g.Nombre, g.Total.ToString(), g.Cumplidos.ToString(), g.ATiempo.ToString(), g.EnCurso.ToString(), g.Vencidos.ToString()])
                            tb.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(3).Text(v);
                });
                c.Item().Text("Detalle").FontSize(11).SemiBold().FontColor(color);
                c.Item().Table(tb =>
                {
                    tb.ColumnsDefinition(cd => { cd.RelativeColumn(2.2f); cd.RelativeColumn(1); cd.RelativeColumn(4); cd.RelativeColumn(1.6f); cd.RelativeColumn(2.4f); cd.RelativeColumn(1); cd.RelativeColumn(1.3f); cd.RelativeColumn(1); });
                    tb.Header(h => { foreach (var e in (string[])["Número", "Órgano", "Título", "Estado", "Responsable", "Avance", "Vence", "Atraso"]) h.Cell().BorderBottom(1).BorderColor(color).PaddingVertical(3).Text(e).SemiBold(); });
                    foreach (var f in filas)
                    {
                        var titulo = f.NivelAcceso is "CON" or "RES" ? "(acceso restringido)" : f.Titulo;
                        foreach (var v in (string[])[f.Numero, f.Organo, titulo, NombreEstado(f.Estado), f.Responsable ?? "—", $"{f.Avance} %", f.VenceEn?.ToString("dd/MM/yyyy") ?? "—",
                                     f.DiasAtraso > 0 ? $"{f.DiasAtraso} d" : "—"])
                            tb.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(3).Text(v).FontColor(f.Atrasado ? "#991b1b" : "#1f2937");
                    }
                });
            });
            p.Footer().AlignCenter().Text(t => { t.Span("Control de acuerdos · página ").FontSize(8).FontColor("#9ca3af"); t.CurrentPageNumber().FontSize(8).FontColor("#9ca3af"); });
        })).WithMetadata(new DocumentMetadata { Title = "Informe de control de acuerdos", Author = empresa }).GeneratePdf();
}
