using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Sgdi.Infraestructura.Produccion;

public sealed record EntradaIndice(int Folio, string Codigo, DateOnly? Fecha, string Tipo, string Titulo, int? Paginas, int? FolioDesde, int? FolioHasta,
    string HuellaSha256, int Version, string Estado);

public sealed record DatosIndice(string Empresa, string ColorPrimario, string Expediente, string Titulo, string? Serie, string? Unidad, string NivelAcceso,
    DateTimeOffset Apertura, DateTimeOffset? Cierre, string Estado, DateTimeOffset Generado, string ZonaHoraria, string GeneradoPor, string? CodigoVerificacion,
    string? UrlVerificacion, IReadOnlyList<EntradaIndice> Entradas, string? AreaProductora = null, string? ProcesoProductor = null);

/// <summary>
/// Índice electrónico del expediente: relación ordenada por folio de cada documento con su fecha, tipo, páginas, rango de
/// folios y la huella SHA-256 de la versión vigente. Con el sello y, si está configurada, la firma PAdES, cualquier cambio en un
/// documento del expediente se detecta comparando su huella con la del índice.
/// </summary>
public static class GeneradorIndice
{
    private static readonly string[] Columnas = ["Folio", "Código", "Fecha", "Tipo", "Título", "Págs.", "Folios", "Ver.", "Huella SHA-256 de la versión"];

    static GeneradorIndice() => QuestPDF.Settings.License = LicenseType.Community;

    public static byte[] Generar(DatosIndice d)
    {
        TimeZoneInfo zona;
        try { zona = TimeZoneInfo.FindSystemTimeZoneById(d.ZonaHoraria); } catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { zona = TimeZoneInfo.Utc; }
        string F(DateTimeOffset f) => TimeZoneInfo.ConvertTime(f, zona).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        var color = Color.FromHex(d.ColorPrimario is { Length: 7 } c && c[0] == '#' ? c : "#1e4fd8");
        var paginas = d.Entradas.Sum(e => e.Paginas ?? 0);

        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter.Landscape());
            p.Margin(1.5f, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(8.5f).FontColor("#1f2937"));
            p.Header().PaddingBottom(10).Column(col =>
            {
                col.Item().Row(r =>
                {
                    r.RelativeItem().Column(x =>
                    {
                        x.Item().Text(d.Empresa).FontSize(12).Bold().FontColor(color);
                        x.Item().Text("ÍNDICE ELECTRÓNICO DE EXPEDIENTE").FontSize(10).SemiBold();
                    });
                    r.ConstantItem(240).AlignRight().Column(x =>
                    {
                        x.Item().AlignRight().Text(d.Expediente).FontSize(12).Bold();
                        x.Item().AlignRight().Text($"Generado {F(d.Generado)}").FontSize(8);
                    });
                });
                col.Item().PaddingTop(6).LineHorizontal(1.2f).LineColor(color);
                col.Item().PaddingTop(6).Text(t =>
                {
                    t.Span("Título: ").SemiBold(); t.Span(d.Titulo + "   ");
                    t.Span("Serie: ").SemiBold(); t.Span((d.Serie ?? "—") + "   ");
                    t.Span("Unidad: ").SemiBold(); t.Span((d.Unidad ?? "—") + "   ");
                    t.Span("Nivel: ").SemiBold(); t.Span(d.NivelAcceso + "   ");
                    t.Span("Apertura: ").SemiBold(); t.Span(F(d.Apertura) + "   ");
                    t.Span("Cierre: ").SemiBold(); t.Span(d.Cierre is { } ci ? F(ci) : "abierto");
                });
                // Productor según la estructura archivística (principio de procedencia).
                if (d.AreaProductora is not null || d.ProcesoProductor is not null)
                    col.Item().PaddingTop(2).Text(t =>
                    {
                        if (d.AreaProductora is not null) { t.Span("Área productora: ").SemiBold(); t.Span(d.AreaProductora + "   "); }
                        if (d.ProcesoProductor is not null) { t.Span("Proceso productor: ").SemiBold(); t.Span(d.ProcesoProductor); }
                    });
            });

            p.Content().Column(col =>
            {
                col.Item().Table(tabla =>
                {
                    tabla.ColumnsDefinition(c =>
                    {
                        c.ConstantColumn(34); c.ConstantColumn(92); c.ConstantColumn(56); c.ConstantColumn(70); c.RelativeColumn(3);
                        c.ConstantColumn(34); c.ConstantColumn(54); c.ConstantColumn(26); c.RelativeColumn(2.2f);
                    });
                    tabla.Header(h =>
                    {
                        foreach (var titulo in Columnas)
                            h.Cell().Background("#eef2f7").BorderBottom(0.8f).BorderColor("#cbd5e1").Padding(3).Text(titulo).SemiBold();
                    });
                    foreach (var e in d.Entradas)
                    {
                        IContainer Celda(IContainer c) => c.BorderBottom(0.4f).BorderColor("#e5e7eb").PaddingVertical(2.5f).PaddingHorizontal(3);
                        tabla.Cell().Element(Celda).Text(e.Folio.ToString(CultureInfo.InvariantCulture)).SemiBold();
                        tabla.Cell().Element(Celda).Text(e.Codigo);
                        tabla.Cell().Element(Celda).Text(e.Fecha?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—");
                        tabla.Cell().Element(Celda).Text(e.Tipo);
                        tabla.Cell().Element(Celda).Text(e.Estado == "Registrado" ? e.Titulo : $"{e.Titulo} ({e.Estado.ToLowerInvariant()})");
                        tabla.Cell().Element(Celda).AlignRight().Text(e.Paginas?.ToString(CultureInfo.InvariantCulture) ?? "—");
                        tabla.Cell().Element(Celda).Text(e.FolioDesde is { } fd ? (e.FolioHasta == fd ? $"{fd}" : $"{fd}–{e.FolioHasta}") : "—");
                        tabla.Cell().Element(Celda).AlignRight().Text(e.Version.ToString(CultureInfo.InvariantCulture));
                        tabla.Cell().Element(Celda).Text(e.HuellaSha256).FontSize(6.5f);
                    }
                });
                col.Item().PaddingTop(8).Text($"{d.Entradas.Count} documento(s) · {paginas} página(s) foliadas. Estado del expediente: {d.Estado}.").SemiBold();
                col.Item().PaddingTop(14).Border(0.75f).BorderColor("#d1d5db").Background("#f9fafb").Padding(8).Column(x =>
                {
                    x.Item().Text("ÍNDICE SELLADO POR EL SISTEMA").FontSize(7.5f).Bold().FontColor(color);
                    x.Item().Text($"Generado por {d.GeneradoPor} el {F(d.Generado)}.");
                    if (d.CodigoVerificacion is not null) x.Item().Text($"Código de verificación {d.CodigoVerificacion}").SemiBold();
                    x.Item().Text("Cada documento se identifica por la huella SHA-256 de su versión vigente: una diferencia revela un cambio posterior.").FontSize(7.5f).FontColor("#6b7280");
                });
            });

            p.Footer().Row(r =>
            {
                r.RelativeItem().Text(t =>
                {
                    t.DefaultTextStyle(s => s.FontSize(7).FontColor("#6b7280"));
                    if (d.UrlVerificacion is not null && d.CodigoVerificacion is not null) { t.Span("Verifique este índice en "); t.Span(d.UrlVerificacion).SemiBold(); }
                });
                r.ConstantItem(60).AlignRight().Text(t => { t.DefaultTextStyle(s => s.FontSize(7).FontColor("#6b7280")); t.CurrentPageNumber(); t.Span(" / "); t.TotalPages(); });
            });
        })).WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_2B }).GeneratePdf();
    }
}
