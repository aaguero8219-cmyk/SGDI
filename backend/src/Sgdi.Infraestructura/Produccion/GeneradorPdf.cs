using System.Globalization;
using System.Text.RegularExpressions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Sgdi.Infraestructura.Produccion;

public sealed record FirmaEnPdf(string Nombre, string? Cargo, string Calidad, DateTimeOffset Fecha, string Codigo);

public sealed record DatosPdf(
    string Empresa, string? Lema, string ColorPrimario, string Titulo, string? Codigo, string TipoDocumental, string? Destinatario, string? Asunto,
    string Cuerpo, DateTimeOffset Fecha, string ZonaHoraria, bool EsBorrador, IReadOnlyList<FirmaEnPdf> Firmas, string? UrlVerificacion,
    string? Remitente = null, MargenesPagina? Fondo = null);

/// <summary>
/// Genera el PDF de un documento redactado. El cuerpo admite un marcado mínimo: párrafos separados por línea en blanco,
/// viñetas con «- » y negrita con **texto**. Los borradores llevan marca de agua y no tienen código ni firma.
/// </summary>
public static partial class GeneradorPdf
{
    static GeneradorPdf() => QuestPDF.Settings.License = LicenseType.Community;

    public static byte[] Generar(DatosPdf d)
    {
        var zona = ZonaSegura(d.ZonaHoraria);
        string FechaLarga(DateTimeOffset f) => TimeZoneInfo.ConvertTime(f, zona).ToString("d 'de' MMMM 'de' yyyy", new CultureInfo("es-CR"));
        string FechaHora(DateTimeOffset f) => TimeZoneInfo.ConvertTime(f, zona).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        var color = Color.FromHex(d.ColorPrimario is { Length: 7 } c && c[0] == '#' ? c : "#1e4fd8");

        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter);
            if (d.Fondo is { } m)
            {
                // Sobre una hoja membretada: página transparente y el texto dentro del área que deja el fondo.
                p.PageColor(Colors.Transparent);
                p.MarginTop((float)m.Superior, Unit.Centimetre); p.MarginRight((float)m.Derecho, Unit.Centimetre);
                p.MarginBottom((float)m.Inferior, Unit.Centimetre); p.MarginLeft((float)m.Izquierdo, Unit.Centimetre);
            }
            else p.Margin(2.2f, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(10.5f).LineHeight(1.35f).FontColor("#1f2937"));

            if (d.EsBorrador)
                p.Foreground().AlignMiddle().AlignCenter().Rotate(-30).Text("BORRADOR").FontSize(90).Bold().FontColor("#e5e7eb");

            p.Header().PaddingBottom(14).Column(col =>
            {
                col.Item().Row(r =>
                {
                    // Con fondo, el membrete es el del fondo.
                    r.RelativeItem().Column(x =>
                    {
                        if (d.Fondo is not null) return;
                        x.Item().Text(d.Empresa).FontSize(14).Bold().FontColor(color);
                        if (!string.IsNullOrWhiteSpace(d.Lema)) x.Item().Text(d.Lema).FontSize(8.5f).FontColor("#6b7280");
                    });
                    r.ConstantItem(190).AlignRight().Column(x =>
                    {
                        x.Item().AlignRight().Text(d.TipoDocumental.ToUpperInvariant()).FontSize(9).SemiBold().FontColor("#6b7280");
                        x.Item().AlignRight().Text(d.Codigo ?? "Sin consecutivo").FontSize(11).Bold();
                        x.Item().AlignRight().Text(FechaLarga(d.Fecha)).FontSize(9);
                    });
                });
                if (d.Fondo is null) col.Item().PaddingTop(8).LineHorizontal(1.5f).LineColor(color);
            });

            p.Content().Column(col =>
            {
                col.Spacing(6);
                if (!string.IsNullOrWhiteSpace(d.Remitente))
                    col.Item().Text(t => { t.Span("De: ").SemiBold(); t.Span(d.Remitente); });
                if (!string.IsNullOrWhiteSpace(d.Destinatario))
                    col.Item().Text(t => { t.Span("Para: ").SemiBold(); t.Span(d.Destinatario); });
                if (!string.IsNullOrWhiteSpace(d.Asunto))
                    col.Item().PaddingBottom(6).Text(t => { t.Span("Asunto: ").SemiBold(); t.Span(d.Asunto); });

                foreach (var bloque in Bloques(d.Cuerpo))
                {
                    if (bloque.Vinetas is { } vinetas)
                        col.Item().Column(l =>
                        {
                            foreach (var v in vinetas)
                                l.Item().PaddingLeft(10).Row(r =>
                                {
                                    r.ConstantItem(12).Text("•");
                                    r.RelativeItem().Text(t => Enriquecido(t, v));
                                });
                        });
                    else col.Item().Text(t => Enriquecido(t, bloque.Texto!));
                }

                if (d.Firmas.Count > 0)
                {
                    col.Item().PaddingTop(28).Row(r =>
                    {
                        foreach (var f in d.Firmas)
                            r.ConstantItem(235).PaddingRight(12).Border(0.75f).BorderColor("#d1d5db").Background("#f9fafb").Padding(10).Column(x =>
                            {
                                x.Item().Text(f.Calidad == "Firma" ? "FIRMADO ELECTRÓNICAMENTE" : "VISTO BUENO").FontSize(7.5f).Bold().FontColor(color);
                                x.Item().Text(f.Nombre).Bold();
                                if (!string.IsNullOrWhiteSpace(f.Cargo)) x.Item().Text(f.Cargo).FontSize(9);
                                x.Item().Text(FechaHora(f.Fecha)).FontSize(8.5f).FontColor("#6b7280");
                                x.Item().Text($"Código {f.Codigo}").FontSize(8.5f).SemiBold().LetterSpacing(0.04f);
                            });
                    });
                }
                else if (!d.EsBorrador) col.Item().PaddingTop(40).Text("");
            });

            p.Footer().Column(col =>
            {
                col.Item().LineHorizontal(0.5f).LineColor("#d1d5db");
                col.Item().PaddingTop(4).Row(r =>
                {
                    r.RelativeItem().Text(t =>
                    {
                        t.DefaultTextStyle(s => s.FontSize(7.5f).FontColor("#6b7280"));
                        if (d.EsBorrador) t.Span("Borrador sin validez. ");
                        else if (d.Firmas.Count > 0 && d.UrlVerificacion is not null)
                        {
                            t.Span("Verifique la autenticidad de este documento en ");
                            t.Span(d.UrlVerificacion).SemiBold();
                            t.Span(" con el código impreso en la firma. ");
                        }
                    });
                    r.ConstantItem(70).AlignRight().Text(t =>
                    {
                        t.DefaultTextStyle(s => s.FontSize(7.5f).FontColor("#6b7280"));
                        t.CurrentPageNumber(); t.Span(" / "); t.TotalPages();
                    });
                });
            });
        })).GenerarAccesible(string.IsNullOrWhiteSpace(d.Codigo) ? d.Titulo : $"{d.Codigo} · {d.Titulo}", d.Empresa, archivo: true);
    }

    private sealed record Bloque(string? Texto, IReadOnlyList<string>? Vinetas);

    private static IEnumerable<Bloque> Bloques(string cuerpo)
    {
        var lineas = cuerpo.Replace("\r\n", "\n").Split('\n');
        var parrafo = new List<string>();
        var vinetas = new List<string>();
        IEnumerable<Bloque> Vaciar()
        {
            if (parrafo.Count > 0) { yield return new Bloque(string.Join("\n", parrafo), null); parrafo.Clear(); }
            if (vinetas.Count > 0) { yield return new Bloque(null, vinetas.ToList()); vinetas.Clear(); }
        }
        foreach (var l in lineas)
        {
            var t = l.TrimEnd();
            if (t.Length == 0) { foreach (var b in Vaciar()) yield return b; continue; }
            if (t.TrimStart().StartsWith("- ", StringComparison.Ordinal))
            {
                if (parrafo.Count > 0) foreach (var b in Vaciar()) yield return b;
                vinetas.Add(t.TrimStart()[2..]);
            }
            else
            {
                if (vinetas.Count > 0) foreach (var b in Vaciar()) yield return b;
                parrafo.Add(t);
            }
        }
        foreach (var b in Vaciar()) yield return b;
    }

    private static void Enriquecido(TextDescriptor t, string texto)
    {
        var partes = Negrita().Split(texto);
        for (var i = 0; i < partes.Length; i++)
        {
            if (partes[i].Length == 0) continue;
            if (i % 2 == 1) t.Span(partes[i]).Bold();
            else t.Span(partes[i]);
        }
    }

    [GeneratedRegex(@"\*\*(.+?)\*\*")]
    private static partial Regex Negrita();

    private static TimeZoneInfo ZonaSegura(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { return TimeZoneInfo.Utc; }
    }
}

/// <summary>Sustitución de variables <c>{{nombre}}</c> de las plantillas.</summary>
public static partial class VariablesPlantilla
{
    public static readonly IReadOnlyList<(string Nombre, string Descripcion)> Disponibles =
    [
        ("empresa", "Nombre de la empresa"), ("lugar", "Lugar de emisión"), ("fecha", "Fecha de hoy"), ("autor", "Quien redacta"), ("remitente", "Remitentes: nombre y apellidos y, abajo, su área; uno tras otro con un renglón en blanco"),
        ("de", "Remitentes en una línea, con su unidad (para «De:»)"), ("cargo_autor", "Cargo de quien redacta"), ("unidad", "Unidad de los remitentes"), ("destinatario", "Destinatarios: nombre y apellidos y, abajo, su área; uno tras otro con un renglón en blanco"),
        ("asunto", "Asunto del borrador"), ("consecutivo", "Número oficial asignado al emitir (según el tipo y la unidad)"),
        ("numero", "Número oficial asignado al emitir (igual que consecutivo)"), ("codigo_registro", "Código interno de registro"),
        ("fecha_emision", "Fecha de emisión"),
    ];

    /// <summary>Reemplaza las variables conocidas; las desconocidas se dejan tal cual para que se completen a mano.</summary>
    public static string Aplicar(string texto, IReadOnlyDictionary<string, string?> valores)
        => Variable().Replace(texto, m => valores.TryGetValue(m.Groups[1].Value.ToLowerInvariant(), out var v) && v is not null ? v : m.Value);

    /// <summary>Variables que siguen sin completar (para advertir antes de emitir).</summary>
    public static IReadOnlyList<string> Pendientes(string texto)
        => Variable().Matches(texto).Select(m => m.Groups[1].Value).Distinct().ToList();

    [GeneratedRegex(@"\{\{\s*([a-zA-Z_]+)\s*\}\}")]
    private static partial Regex Variable();
}
