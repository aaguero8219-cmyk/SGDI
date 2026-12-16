using System.Text;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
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

/// <summary>Una fila del informe: el valor del período y el del período anterior de igual duración.</summary>
public sealed record FilaInforme(string Indicador, string Actual, string? Anterior);

/// <summary>
/// Informe de una unidad para exportar (Excel o PDF): lo recibido, atendido y en plazo del período comparado con el anterior,
/// más lo abierto hoy. Lo puede sacar quien ve reportes, o la jefatura de esa unidad (titular o en suplencia).
/// </summary>
public static class InformeUnidad
{
    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapGet("/api/tablero/gestion/unidades/{id:guid}/informe", Exportar).WithTags("Reportes")
            .RequiereAlgunPermiso(Permisos.ReportesVer, Permisos.DocumentosUnidad);

    /// <summary>Período cerrado más reciente: los últimos 7 días, el mes anterior o los tres meses anteriores.</summary>
    public static (DateOnly Desde, DateOnly Hasta, DateOnly DesdeAnt, DateOnly HastaAnt) Periodos(string periodo, DateOnly hoy)
    {
        var mes = new DateOnly(hoy.Year, hoy.Month, 1);
        return periodo switch
        {
            "semana" => (hoy.AddDays(-7), hoy.AddDays(-1), hoy.AddDays(-14), hoy.AddDays(-8)),
            "trimestre" => (mes.AddMonths(-3), mes.AddDays(-1), mes.AddMonths(-6), mes.AddMonths(-3).AddDays(-1)),
            _ => (mes.AddMonths(-1), mes.AddDays(-1), mes.AddMonths(-2), mes.AddMonths(-1).AddDays(-1)),
        };
    }

    private static async Task<IResult> Exportar(Guid id, string? periodo, string? formato, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        if (!sol.Permisos.Contains(Permisos.ReportesVer) && !((sol.UnidadId == id && sol.Permisos.Contains(Permisos.DocumentosUnidad)) || sol.UnidadesSuplidas.Contains(id)))
            return Respuestas.Error("Solo la jefatura de la unidad o quien ve reportes puede sacar este informe.", StatusCodes.Status403Forbidden);
        var unidad = await db.Unidades.AsNoTracking().Where(u => u.Id == id).Select(u => new { u.Nombre, u.Codigo }).FirstOrDefaultAsync(ct);
        if (unidad is null) return Respuestas.NoEncontrado("La unidad");
        periodo = periodo is "semana" or "trimestre" ? periodo : "mes";
        var hoy = DateOnly.FromDateTime(reloj.GetUtcNow().UtcDateTime);
        var feriados = await CalendarioHabil.DeLaBandejaAsync(db, parametros, ct);
        var (d, h, da, ha) = Periodos(periodo, hoy);
        var actual = (await InformeJefaturas.CifrasAsync(db, d, h, hoy, feriados, ct)).GetValueOrDefault(id) ?? new CifrasUnidad(0, 0, null, 0, 0, 0, null, 0);
        var anterior = (await InformeJefaturas.CifrasAsync(db, da, ha, hoy, feriados, ct)).GetValueOrDefault(id) ?? new CifrasUnidad(0, 0, null, 0, 0, 0, null, 0);
        static string Pct(int? p) => p is null ? "—" : $"{p} %";
        var filas = new List<FilaInforme>
        {
            new("Recibidos", actual.Recibidos.ToString(), anterior.Recibidos.ToString()),
            new("Atendidos", actual.Atendidos.ToString(), anterior.Atendidos.ToString()),
            new("Atendidos en plazo", Pct(actual.EnPlazoPct), Pct(anterior.EnPlazoPct)),
            new("Abiertos hoy", actual.Abiertos.ToString(), null),
            new("Vencidos hoy", actual.Vencidos.ToString(), null),
            new("Por vencer (3 días)", actual.PorVencer.ToString(), null),
            new("Escalados", actual.Escalados.ToString(), null),
            new($"Mayor atraso ({(feriados is null ? "días" : "días hábiles")})", actual.MayorAtraso?.ToString() ?? "—", null),
        };
        var carga = await CargaPersonas.DeUnidadAsync(db, id, hoy, ct);
        var titulo = $"Informe de {unidad.Nombre}";
        var rango = $"Del {d:dd/MM/yyyy} al {h:dd/MM/yyyy} · comparado con {da:dd/MM/yyyy} – {ha:dd/MM/yyyy}";
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "tablero.informe_unidad",
            Descripcion: $"Exportación del informe de {unidad.Nombre} ({periodo}, {(formato == "pdf" ? "PDF" : "Excel")}).", EntidadTipo: "Unidad", EntidadId: id.ToString()), ct);
        var archivo = $"informe-{unidad.Codigo.ToLowerInvariant()}-{d:yyyyMMdd}-{h:yyyyMMdd}";
        if (formato == "pdf")
        {
            var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
            return Results.File(Pdf(empresa, titulo, rango, filas, carga, reloj.GetUtcNow()), "application/pdf", archivo + ".pdf");
        }
        return Results.File(Csv(titulo, rango, filas, carga), "text/csv; charset=utf-8", archivo + ".csv");
    }

    /// <summary>CSV con separador «;» y BOM, para que Excel en español lo abra en columnas y con tildes.</summary>
    public static byte[] Csv(string titulo, string rango, IReadOnlyList<FilaInforme> filas, IReadOnlyList<CargaPersona> carga)
    {
        // Celdas que Excel tomaría como fórmula (=, +, -, @ al inicio) se neutralizan con un apóstrofo.
        static string C(string? v)
        {
            if (string.IsNullOrEmpty(v)) return "";
            if ("=+-@".Contains(v[0]) && !(v.Length > 1 && char.IsDigit(v[1]))) v = "'" + v;
            return v.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        }
        var sb = new StringBuilder();
        sb.AppendLine(C(titulo)).AppendLine(C(rango)).AppendLine();
        sb.AppendLine("Indicador;Período;Período anterior");
        foreach (var f in filas) sb.AppendLine($"{C(f.Indicador)};{C(f.Actual)};{C(f.Anterior ?? "")}");
        sb.AppendLine().AppendLine("Persona;Abiertos;Vencidos;Por vencer");
        foreach (var p in carga) sb.AppendLine($"{C(p.Nombre)};{p.Abiertos};{p.Vencidos};{p.PorVencer}");
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    private static readonly string[] CabezaCifras = ["Indicador", "Período", "Anterior"];
    private static readonly string[] CabezaCarga = ["Persona", "Abiertos", "Vencidos", "Por vencer"];

    public static byte[] Pdf(string empresa, string titulo, string rango, IReadOnlyList<FilaInforme> filas, IReadOnlyList<CargaPersona> carga, DateTimeOffset generado)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        const string azul = "#1d2958";
        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(2, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(10).FontColor("#1f2937"));
            p.Header().PaddingBottom(10).Column(c =>
            {
                if (empresa.Length > 0) c.Item().Text(empresa).FontSize(9).SemiBold().FontColor("#6b7280");
                c.Item().Text(titulo).FontSize(15).Bold().FontColor(azul);
                c.Item().Text(rango).FontSize(9).FontColor("#6b7280");
                c.Item().PaddingTop(6).LineHorizontal(1.2f).LineColor(azul);
            });
            p.Content().Column(c =>
            {
                c.Spacing(14);
                c.Item().Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.RelativeColumn(3); cd.RelativeColumn(1.4f); cd.RelativeColumn(1.4f); });
                    t.Header(hd =>
                    {
                        foreach (var x in CabezaCifras)
                            hd.Cell().BorderBottom(1).BorderColor("#cbd5e1").PaddingVertical(4).Text(x).SemiBold();
                    });
                    foreach (var f in filas)
                    {
                        t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(4).Text(f.Indicador);
                        t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(4).Text(f.Actual).SemiBold();
                        t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(4).Text(f.Anterior ?? "").FontColor("#6b7280");
                    }
                });
                if (carga.Count > 0)
                {
                    c.Item().Text("Carga de trabajo por persona, hoy").FontSize(11).Bold().FontColor(azul);
                    c.Item().Table(t =>
                    {
                        t.ColumnsDefinition(cd => { cd.RelativeColumn(3); cd.RelativeColumn(1); cd.RelativeColumn(1); cd.RelativeColumn(1); });
                        t.Header(hd =>
                        {
                            foreach (var x in CabezaCarga)
                                hd.Cell().BorderBottom(1).BorderColor("#cbd5e1").PaddingVertical(4).Text(x).SemiBold();
                        });
                        foreach (var x in carga)
                        {
                            t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(3).Text(x.Nombre);
                            t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(3).Text(x.Abiertos.ToString());
                            t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(3).Text(x.Vencidos.ToString());
                            t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(3).Text(x.PorVencer.ToString());
                        }
                    });
                }
                c.Item().Text("«Atendidos en plazo» es el porcentaje de lo atendido con fecha límite que se atendió a tiempo. Lo abierto, vencido y escalado es a hoy.")
                    .FontSize(8.5f).FontColor("#6b7280");
            });
            p.Footer().AlignRight().Text(x =>
            {
                x.Span($"Generado el {generado.ToOffset(TimeSpan.FromHours(-6)):dd/MM/yyyy HH:mm} · página ").FontSize(8).FontColor("#9ca3af");
                x.CurrentPageNumber().FontSize(8).FontColor("#9ca3af");
            });
        })).GeneratePdf();
    }
}

/// <summary>Abiertos, vencidos y por vencer de cada persona de una unidad (base para asignar y reasignar).</summary>
public sealed record CargaPersona(Guid UsuarioId, string Nombre, int Abiertos, int Vencidos, int PorVencer);

public static class CargaPersonas
{
    /// <summary>Completa la carga de cada persona de la lista.</summary>
    public static async Task<List<FuncionarioUnidad>> ConCargaAsync(SgdiDbContext db, Guid? unidadId, List<FuncionarioUnidad> lista, DateOnly hoy, CancellationToken ct)
    {
        if (unidadId is not { } u || lista.Count == 0) return lista;
        var carga = (await DeUnidadAsync(db, u, hoy, ct)).ToDictionary(c => c.UsuarioId);
        return lista.Select(f => carga.TryGetValue(f.Id, out var c) ? f with { Abiertos = c.Abiertos, Vencidos = c.Vencidos } : f).ToList();
    }

    public static async Task<List<CargaPersona>> DeUnidadAsync(SgdiDbContext db, Guid unidadId, DateOnly hoy, CancellationToken ct)
    {
        var limite = hoy.AddDays(3);
        var asignadas = await db.Distribuciones.AsNoTracking()
            .Where(x => x.UnidadDestinoId == unidadId && x.UsuarioDestinoId != null
                && (x.Estado == Sgdi.Dominio.Archivo.EstadoDistribucion.Pendiente || x.Estado == Sgdi.Dominio.Archivo.EstadoDistribucion.Recibida))
            .Select(x => new { x.UsuarioDestinoId, x.FechaLimite }).ToListAsync(ct);
        var personas = await db.Usuarios.AsNoTracking().Where(u => u.Activo && u.UnidadId == unidadId).Select(u => new { u.Id, u.NombreCompleto }).ToListAsync(ct);
        return personas.Select(p =>
        {
            var suyas = asignadas.Where(a => a.UsuarioDestinoId == p.Id).ToList();
            return new CargaPersona(p.Id, p.NombreCompleto, suyas.Count, suyas.Count(a => a.FechaLimite < hoy), suyas.Count(a => a.FechaLimite >= hoy && a.FechaLimite <= limite));
        }).OrderByDescending(c => c.Vencidos).ThenByDescending(c => c.Abiertos).ThenBy(c => c.Nombre).ToList();
    }
}
