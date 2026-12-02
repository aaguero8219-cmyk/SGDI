using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Sgdi.Infraestructura.Produccion;

/// <summary>Fila de un inventario o de una lista de remisión: un expediente (o documento suelto) con sus datos de archivo.</summary>
public sealed record FilaInventario(string Codigo, string Titulo, string? Serie, string? Productor, DateOnly? Desde, DateOnly? Hasta, int Documentos, int? Folios,
    string? Soporte, string? Ubicacion, string? Observacion = null);
public sealed record DatoEncabezado(string Etiqueta, string Valor);
public sealed record DatosInventario(string Empresa, string ColorPrimario, string Titulo, string Codigo, IReadOnlyList<DatoEncabezado> Encabezado,
    IReadOnlyList<FilaInventario> Filas, DateTimeOffset Generado, string ZonaHoraria, string GeneradoPor, IReadOnlyList<string> Firmas);

public sealed record VotoMinuta(string Miembro, string Sentido, string? Razonamiento);
public sealed record PuntoMinuta(int Orden, string Descripcion, string Resultado, string? Acuerdo, int AFavor, int EnContra, int Abstenciones, IReadOnlyList<VotoMinuta> Votos);
public sealed record AsistenteMinuta(string Nombre, string Cargo, bool Presente);
public sealed record DatosMinuta(string Empresa, string ColorPrimario, string Codigo, string Tipo, DateTimeOffset Fecha, string? Lugar, string Estado, int Quorum,
    IReadOnlyList<AsistenteMinuta> Asistencia, IReadOnlyList<PuntoMinuta> Puntos, string? Observaciones, DateTimeOffset Generado, string ZonaHoraria);

public sealed record NodoGuia(int Nivel, string Codigo, string Nombre, string Estructura, string? Funciones, IReadOnlyList<string> Series, int Expedientes, int Documentos,
    DateOnly? Desde, DateOnly? Hasta, string Fases, bool Vigente);
public sealed record DatosGuia(string Empresa, string ColorPrimario, DateTimeOffset Generado, string ZonaHoraria, IReadOnlyList<NodoGuia> Nodos, int TotalExpedientes, int TotalDocumentos,
    DateOnly? Desde, DateOnly? Hasta);

/// <summary>
/// Documentos archivísticos en PDF/A-2b: lista de remisión e inventario documental, minuta de la sesión del comité y guía del
/// fondo. Todos con encabezado de la empresa, paginación y fecha de generación.
/// </summary>
/// <summary>Sección de un reporte: un título, una nota y una tabla (o solo la nota).</summary>
public sealed record SeccionReporte(string Titulo, string? Nota, IReadOnlyList<string> Columnas, IReadOnlyList<IReadOnlyList<string>> Filas);
public sealed record DatosReporte(string Empresa, string ColorPrimario, string Titulo, string Codigo, DateTimeOffset Generado, string ZonaHoraria,
    IReadOnlyList<DatoEncabezado> Encabezado, IReadOnlyList<SeccionReporte> Secciones);

public static class GeneradoresArchivo
{
    static GeneradoresArchivo() => QuestPDF.Settings.License = LicenseType.Community;

    private static readonly string[] ColumnasInventario = ["N.º", "Código", "Título", "Serie", "Productor", "Fechas extremas", "Docs.", "Folios", "Soporte", "Ubicación"];
    private static readonly string[] FirmasMinuta = ["Presidencia del comité", "Secretaría del comité"];

    private static TimeZoneInfo Zona(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { return TimeZoneInfo.Utc; }
    }
    private static string F(DateTimeOffset f, TimeZoneInfo z) => TimeZoneInfo.ConvertTime(f, z).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
    private static string D(DateOnly? d) => d?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";
    private static Color ColorDe(string c) => Color.FromHex(c is { Length: 7 } && c[0] == '#' ? c : "#1e4fd8");

    private static void Cabecera(PageDescriptor p, string empresa, Color color, string titulo, string codigo, string generado)
        => p.Header().PaddingBottom(8).Column(col =>
        {
            col.Item().Row(r =>
            {
                r.RelativeItem().Column(x =>
                {
                    x.Item().Text(empresa).FontSize(12).Bold().FontColor(color);
                    x.Item().Text(titulo.ToUpperInvariant()).FontSize(10).SemiBold();
                });
                r.ConstantItem(220).AlignRight().Column(x =>
                {
                    x.Item().AlignRight().Text(codigo).FontSize(11).Bold();
                    x.Item().AlignRight().Text($"Generado {generado}").FontSize(7.5f);
                });
            });
            col.Item().PaddingTop(5).LineHorizontal(1.2f).LineColor(color);
        });

    private static void Pie(PageDescriptor p) => p.Footer().AlignRight().Text(t =>
    {
        t.DefaultTextStyle(s => s.FontSize(7).FontColor("#6b7280"));
        t.CurrentPageNumber(); t.Span(" / "); t.TotalPages();
    });

    private static IContainer Celda(IContainer c) => c.BorderBottom(0.4f).BorderColor("#e5e7eb").PaddingVertical(2.5f).PaddingHorizontal(3);
    private static IContainer Titulo(IContainer c) => c.Background("#eef2f7").BorderBottom(0.8f).BorderColor("#cbd5e1").Padding(3);

    /// <summary>Lista de remisión (transferencia) o inventario documental.</summary>
    public static byte[] Inventario(DatosInventario d)
    {
        var z = Zona(d.ZonaHoraria);
        var color = ColorDe(d.ColorPrimario);

        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter.Landscape());
            p.Margin(1.4f, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(8).FontColor("#1f2937"));
            Cabecera(p, d.Empresa, color, d.Titulo, d.Codigo, F(d.Generado, z));
            p.Content().Column(col =>
            {
                if (d.Encabezado.Count > 0)
                    col.Item().PaddingBottom(6).Text(t =>
                    {
                        foreach (var e in d.Encabezado) { t.Span($"{e.Etiqueta}: ").SemiBold(); t.Span(e.Valor + "    "); }
                    });
                col.Item().Table(tabla =>
                {
                    tabla.ColumnsDefinition(c =>
                    {
                        c.ConstantColumn(24); c.ConstantColumn(80); c.RelativeColumn(3); c.ConstantColumn(50); c.RelativeColumn(1.6f);
                        c.ConstantColumn(92); c.ConstantColumn(30); c.ConstantColumn(34); c.ConstantColumn(50); c.RelativeColumn(1.4f);
                    });
                    tabla.Header(h => { foreach (var c in ColumnasInventario) h.Cell().Element(Titulo).Text(c).SemiBold(); });
                    var i = 0;
                    foreach (var f in d.Filas)
                    {
                        i++;
                        tabla.Cell().Element(Celda).Text(i.ToString(CultureInfo.InvariantCulture));
                        tabla.Cell().Element(Celda).Text(f.Codigo).SemiBold();
                        tabla.Cell().Element(Celda).Text(f.Observacion is null ? f.Titulo : $"{f.Titulo} — {f.Observacion}");
                        tabla.Cell().Element(Celda).Text(f.Serie ?? "—");
                        tabla.Cell().Element(Celda).Text(f.Productor ?? "—");
                        tabla.Cell().Element(Celda).Text(f.Desde is null && f.Hasta is null ? "—" : $"{D(f.Desde)} – {D(f.Hasta)}");
                        tabla.Cell().Element(Celda).AlignRight().Text(f.Documentos.ToString(CultureInfo.InvariantCulture));
                        tabla.Cell().Element(Celda).AlignRight().Text(f.Folios?.ToString(CultureInfo.InvariantCulture) ?? "—");
                        tabla.Cell().Element(Celda).Text(f.Soporte ?? "—");
                        tabla.Cell().Element(Celda).Text(f.Ubicacion ?? "—");
                    }
                });
                col.Item().PaddingTop(8).Text($"{d.Filas.Count} unidad(es) documental(es) · {d.Filas.Sum(f => f.Documentos)} documento(s) · {d.Filas.Sum(f => f.Folios ?? 0)} folio(s).").SemiBold();
                if (d.Firmas.Count > 0)
                    col.Item().PaddingTop(36).Row(r =>
                    {
                        foreach (var firma in d.Firmas)
                            r.RelativeItem().PaddingHorizontal(12).Column(x =>
                            {
                                x.Item().LineHorizontal(0.6f).LineColor("#6b7280");
                                x.Item().AlignCenter().Text(firma).FontSize(7.5f);
                            });
                    });
                col.Item().PaddingTop(10).Text($"Generado por {d.GeneradoPor}.").FontSize(7).FontColor("#6b7280");
            });
            Pie(p);
        })).WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_2B }).GeneratePdf();
    }

    /// <summary>Minuta de la sesión del comité: asistencia, quórum, votos y acuerdos.</summary>
    public static byte[] Minuta(DatosMinuta d)
    {
        var z = Zona(d.ZonaHoraria);
        var color = ColorDe(d.ColorPrimario);
        var presentes = d.Asistencia.Count(a => a.Presente);
        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(2, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(9.5f).FontColor("#1f2937"));
            Cabecera(p, d.Empresa, color, "Acta de sesión del comité de selección y eliminación", d.Codigo, F(d.Generado, z));
            p.Content().Column(col =>
            {
                col.Item().Text(t =>
                {
                    t.Span("Sesión: ").SemiBold(); t.Span($"{d.Tipo}    ");
                    t.Span("Fecha: ").SemiBold(); t.Span($"{F(d.Fecha, z)}    ");
                    if (d.Lugar is not null) { t.Span("Lugar: ").SemiBold(); t.Span($"{d.Lugar}    "); }
                    t.Span("Estado: ").SemiBold(); t.Span(d.Estado);
                });
                col.Item().PaddingTop(10).Text("Asistencia").FontSize(10.5f).Bold().FontColor(color);
                foreach (var a in d.Asistencia)
                    col.Item().Text($"{(a.Presente ? "Presente" : "Ausente")} · {a.Nombre} — {a.Cargo}");
                col.Item().PaddingTop(4).Text($"{presentes} integrante(s) presente(s); quórum requerido: {d.Quorum}. {(presentes >= d.Quorum ? "Hay quórum." : "No hay quórum.")}").SemiBold();

                col.Item().PaddingTop(12).Text("Puntos y acuerdos").FontSize(10.5f).Bold().FontColor(color);
                foreach (var pt in d.Puntos)
                {
                    col.Item().PaddingTop(8).Text($"{pt.Orden}. {pt.Descripcion}").SemiBold();
                    col.Item().Text($"Votos: {pt.AFavor} a favor, {pt.EnContra} en contra, {pt.Abstenciones} abstención(es). Resultado: {pt.Resultado}{(pt.Acuerdo is null ? "" : $" — acuerdo {pt.Acuerdo}")}.");
                    foreach (var v in pt.Votos)
                        col.Item().PaddingLeft(12).Text($"{v.Miembro}: {v.Sentido}{(string.IsNullOrWhiteSpace(v.Razonamiento) ? "" : $" — {v.Razonamiento}")}").FontSize(8.5f).FontColor("#4b5563");
                }
                if (!string.IsNullOrWhiteSpace(d.Observaciones))
                {
                    col.Item().PaddingTop(12).Text("Observaciones").FontSize(10.5f).Bold().FontColor(color);
                    col.Item().Text(d.Observaciones);
                }
                col.Item().PaddingTop(40).Row(r =>
                {
                    foreach (var firma in FirmasMinuta)
                        r.RelativeItem().PaddingHorizontal(20).Column(x =>
                        {
                            x.Item().LineHorizontal(0.6f).LineColor("#6b7280");
                            x.Item().AlignCenter().Text(firma).FontSize(8);
                        });
                });
            });
            Pie(p);
        })).WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_2B }).GeneratePdf();
    }

    /// <summary>Guía del fondo: la estructura productora con sus series, volumen, fechas extremas y fases.</summary>
    public static byte[] Guia(DatosGuia d)
    {
        var z = Zona(d.ZonaHoraria);
        var color = ColorDe(d.ColorPrimario);
        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(1.8f, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(9).FontColor("#1f2937"));
            Cabecera(p, d.Empresa, color, "Guía del fondo documental", "Guía", F(d.Generado, z));
            p.Content().Column(col =>
            {
                col.Item().Text($"{d.TotalExpedientes} expediente(s) y {d.TotalDocumentos} documento(s); fechas extremas {D(d.Desde)} – {D(d.Hasta)}.").SemiBold();
                foreach (var grupo in d.Nodos.GroupBy(n => n.Estructura))
                {
                    col.Item().PaddingTop(12).Text(grupo.Key).FontSize(11).Bold().FontColor(color);
                    foreach (var n in grupo)
                    {
                        col.Item().PaddingTop(6).PaddingLeft(n.Nivel * 12).Column(x =>
                        {
                            x.Item().Text(t =>
                            {
                                t.Span($"{n.Codigo} · {n.Nombre}").SemiBold();
                                if (!n.Vigente) t.Span(" (cerrado)").FontColor("#6b7280");
                            });
                            if (!string.IsNullOrWhiteSpace(n.Funciones)) x.Item().Text(n.Funciones).FontSize(8.5f).FontColor("#4b5563");
                            x.Item().Text($"{n.Expedientes} expediente(s), {n.Documentos} documento(s) · fechas extremas {D(n.Desde)} – {D(n.Hasta)} · {n.Fases}").FontSize(8.5f);
                            if (n.Series.Count > 0) x.Item().Text($"Series: {string.Join("; ", n.Series)}").FontSize(8.5f);
                        });
                    }
                }
            });
            Pie(p);
        })).WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_2B }).GeneratePdf();
    }

    /// <summary>Reporte tabular en PDF/A: encabezado con datos clave y secciones con su tabla.</summary>
    public static byte[] Reporte(DatosReporte d)
    {
        var z = Zona(d.ZonaHoraria);
        var color = ColorDe(d.ColorPrimario);
        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(1.6f, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(8.5f).FontColor("#1f2937"));
            Cabecera(p, d.Empresa, color, d.Titulo, d.Codigo, F(d.Generado, z));
            p.Content().Column(col =>
            {
                if (d.Encabezado.Count > 0)
                    col.Item().PaddingBottom(6).Table(t =>
                    {
                        t.ColumnsDefinition(c => { c.ConstantColumn(150); c.RelativeColumn(); });
                        foreach (var e in d.Encabezado)
                        {
                            t.Cell().Element(Celda).Text(e.Etiqueta).SemiBold();
                            t.Cell().Element(Celda).Text(e.Valor);
                        }
                    });
                foreach (var s in d.Secciones)
                {
                    col.Item().PaddingTop(10).Text(s.Titulo).FontSize(10.5f).Bold().FontColor(color);
                    if (!string.IsNullOrWhiteSpace(s.Nota)) col.Item().PaddingTop(2).Text(s.Nota).FontColor("#4b5563");
                    if (s.Columnas.Count == 0) continue;
                    if (s.Filas.Count == 0) { col.Item().PaddingTop(3).Text("Sin registros en el período.").Italic().FontColor("#6b7280"); continue; }
                    col.Item().PaddingTop(4).Table(t =>
                    {
                        t.ColumnsDefinition(c => { foreach (var _ in s.Columnas) c.RelativeColumn(); });
                        t.Header(h => { foreach (var c in s.Columnas) h.Cell().Element(Titulo).Text(c).SemiBold().FontSize(8); });
                        foreach (var f in s.Filas)
                            foreach (var v in f) t.Cell().Element(Celda).Text(v);
                    });
                }
            });
            Pie(p);
        })).WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_2B }).GeneratePdf();
    }
}
