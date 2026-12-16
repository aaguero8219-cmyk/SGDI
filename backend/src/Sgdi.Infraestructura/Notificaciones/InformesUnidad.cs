using System.Text;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Infraestructura.Notificaciones;

/// <summary>Una fila del informe: el valor del período y el del período anterior de igual duración.</summary>
public sealed record FilaInforme(string Indicador, string Actual, string? Anterior);

/// <summary>Abiertos, vencidos y por vencer de cada persona de una unidad (base para asignar y reasignar).</summary>
public sealed record CargaPersona(Guid UsuarioId, string Nombre, int Abiertos, int Vencidos, int PorVencer);

/// <summary>Contenido del informe de una unidad listo para exportar.</summary>
public sealed record InformeUnidadDatos(string Unidad, string Codigo, string Titulo, string Rango, IReadOnlyList<FilaInforme> Filas, IReadOnlyList<CargaPersona> Carga);

/// <summary>
/// Informe de una unidad (Excel o PDF): lo recibido, atendido y en plazo del período comparado con el anterior de igual duración,
/// más lo abierto hoy y la carga por persona. Lo usan la exportación del tablero y el aviso periódico a las jefaturas.
/// </summary>
public static class InformesUnidad
{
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


    /// <summary>Arma el informe de una unidad para el período dado (el anterior es el de igual duración justo antes).</summary>
    public static async Task<InformeUnidadDatos?> ArmarAsync(SgdiDbContext db, IServicioParametros parametros, Guid unidadId, DateOnly d, DateOnly h, DateOnly hoy, CancellationToken ct)
    {
        var unidad = await db.Unidades.AsNoTracking().Where(u => u.Id == unidadId).Select(u => new { u.Nombre, u.Codigo }).FirstOrDefaultAsync(ct);
        if (unidad is null) return null;
        var dias = h.DayNumber - d.DayNumber + 1;
        var (da, ha) = (d.AddDays(-dias), d.AddDays(-1));
        // Mes calendario completo: el anterior es el mes calendario anterior.
        if (d.Day == 1 && h.AddDays(1).Day == 1) (da, ha) = (d.AddMonths(-(h.Month - d.Month + 12 * (h.Year - d.Year) + 1)), d.AddDays(-1));
        var feriados = await CalendarioHabil.DeLaBandejaAsync(db, parametros, ct);
        var actual = (await InformeJefaturas.CifrasAsync(db, d, h, hoy, feriados, ct)).GetValueOrDefault(unidadId) ?? new CifrasUnidad(0, 0, null, 0, 0, 0, null, 0);
        var anterior = (await InformeJefaturas.CifrasAsync(db, da, ha, hoy, feriados, ct)).GetValueOrDefault(unidadId) ?? new CifrasUnidad(0, 0, null, 0, 0, 0, null, 0);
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
        var carga = await DeUnidadAsync(db, unidadId, hoy, ct);
        return new InformeUnidadDatos(unidad.Nombre, unidad.Codigo, $"Informe de {unidad.Nombre}",
            $"Del {d:dd/MM/yyyy} al {h:dd/MM/yyyy} · comparado con {da:dd/MM/yyyy} – {ha:dd/MM/yyyy}", filas, carga);
    }

    public static string NombreArchivo(InformeUnidadDatos i, DateOnly d, DateOnly h) => $"informe-{i.Codigo.ToLowerInvariant()}-{d:yyyyMMdd}-{h:yyyyMMdd}";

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
