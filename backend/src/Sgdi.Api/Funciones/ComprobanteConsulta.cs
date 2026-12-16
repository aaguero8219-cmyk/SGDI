using QRCoder;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Comprobante imprimible que se entrega a quien presenta un documento o una solicitud: número, fecha, clave de consulta y un
/// código QR que abre la consulta del portal. La clave va en el fragmento (#) del enlace, que el navegador no envía al servidor.
/// </summary>
public static class ComprobanteConsulta
{
    public sealed record Datos(string Titulo, string Codigo, string Clave, DateTimeOffset Recibido, IReadOnlyList<(string Etiqueta, string Valor)> Detalles);

    /// <summary>Enlace de consulta con número y clave (la clave en el fragmento).</summary>
    public static string? Enlace(string? urlPublica, string codigo, string clave)
        => string.IsNullOrWhiteSpace(urlPublica) ? null
            : $"{urlPublica.TrimEnd('/')}/portal/consulta?codigo={Uri.EscapeDataString(codigo)}#clave={Uri.EscapeDataString(clave)}";

    public static async Task<byte[]> GenerarAsync(IServicioParametros parametros, Datos d, CancellationToken ct)
    {
        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
        var url = await parametros.TextoAsync(ClavesParametro.UrlPublica, ct);
        var color = await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) is { Length: 7 } c && c[0] == '#' ? c : "#1d2958";
        return Pdf(empresa, color, Enlace(url, d.Codigo, d.Clave), d);
    }

    public static byte[] Pdf(string empresa, string color, string? enlace, Datos d)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        byte[]? qr = null;
        if (enlace is not null)
        {
            using var gen = new QRCodeGenerator();
            using var datos = gen.CreateQrCode(enlace, QRCodeGenerator.ECCLevel.M);
            qr = new PngByteQRCode(datos).GetGraphic(8);
        }
        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(2, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(10.5f).FontColor("#1f2937"));
            p.Header().PaddingBottom(10).Column(c =>
            {
                if (empresa.Length > 0) c.Item().Text(empresa).FontSize(13).Bold().FontColor(color);
                c.Item().Text(d.Titulo).FontSize(11).SemiBold().FontColor("#6b7280");
                c.Item().PaddingTop(6).LineHorizontal(1.2f).LineColor(color);
            });
            p.Content().Column(c =>
            {
                c.Spacing(12);
                c.Item().Row(r =>
                {
                    r.RelativeItem().Column(k =>
                    {
                        k.Spacing(4);
                        k.Item().Text("Número").FontSize(9).FontColor("#6b7280");
                        k.Item().Text(d.Codigo).FontSize(18).Bold().LetterSpacing(0.05f);
                        k.Item().PaddingTop(6).Text("Clave de consulta").FontSize(9).FontColor("#6b7280");
                        k.Item().Text(d.Clave).FontSize(18).Bold().LetterSpacing(0.05f).FontColor(color);
                        k.Item().PaddingTop(6).Text($"Recibido el {d.Recibido.ToOffset(TimeSpan.FromHours(-6)):dd/MM/yyyy} a las {d.Recibido.ToOffset(TimeSpan.FromHours(-6)):HH:mm}").FontSize(10);
                    });
                    if (qr is not null) r.ConstantItem(130).Column(k =>
                    {
                        k.Item().Width(130).Image(qr);
                        k.Item().AlignCenter().Text("Escanee para consultar").FontSize(8).FontColor("#6b7280");
                    });
                });
                if (d.Detalles.Count > 0)
                    c.Item().Table(t =>
                    {
                        t.ColumnsDefinition(cd => { cd.ConstantColumn(120); cd.RelativeColumn(); });
                        foreach (var (et, v) in d.Detalles)
                        {
                            t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(4).Text(et).FontColor("#6b7280");
                            t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(4).Text(v);
                        }
                    });
                c.Item().Background("#f3f6fb").Padding(10).Column(k =>
                {
                    k.Spacing(3);
                    k.Item().Text("¿Cómo consultar el estado?").SemiBold();
                    k.Item().Text(enlace is null
                        ? "Ingrese al portal de la institución, opción «Consultar sin cuenta», y escriba el número y la clave."
                        : "Escanee el código QR o ingrese al portal, opción «Consultar sin cuenta», y escriba el número y la clave.");
                    k.Item().Text("Guarde este comprobante: la clave no se vuelve a mostrar. Si la pierde, pida una nueva en la ventanilla; la anterior dejará de servir.")
                        .FontSize(9).FontColor("#6b7280");
                });
            });
            p.Footer().AlignRight().Text($"Comprobante emitido el {DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6)):dd/MM/yyyy HH:mm}").FontSize(8).FontColor("#9ca3af");
        })).GeneratePdf();
    }
}
