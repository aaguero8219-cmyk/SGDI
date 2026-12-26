using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Dominio.Archivo;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Comprobante de recibido que descarga la municipalidad por cada documento que sube desde el portal: número de recibo,
/// fecha y hora, quién lo presentó, el archivo con su huella SHA-256 y el resultado de la revisión de firma digital.
/// Prueba que el documento se entregó, cuándo y cuál fue exactamente.
/// </summary>
public static class ComprobanteAporte
{
    public static string Recibo(string codigoAcceso, Guid aporteId) => $"{codigoAcceso}-{aporteId.ToString("N")[^6..].ToUpperInvariant()}";

    public static async Task<byte[]> GenerarAsync(IServicioParametros parametros, AporteMunicipal a, string? documento, CancellationToken ct)
    {
        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
        var color = await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) is { Length: 7 } c && c[0] == '#' ? c : "#1d2958";
        return Pdf(empresa, color, a, documento);
    }

    public static byte[] Pdf(string empresa, string color, AporteMunicipal a, string? documento)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var s = a.Acceso!;
        var cr = TimeSpan.FromHours(-6);
        var firma = a.FirmaEstado == RevisionFirmas.Valida ? "Válida. " + (a.FirmaDetalle ?? "") : "El documento no trae firma digital.";
        var estado = a.Estado switch
        {
            EstadoAporte.Incorporado => $"Incorporado al expediente como {documento ?? "documento"}",
            EstadoAporte.Rechazado => "No incorporado" + (a.Observacion is null ? "" : $": {a.Observacion}"),
            _ => "Pendiente de revisión por el responsable del expediente",
        };
        (string, string)[] filas =
        [
            ("Expediente", s.Expediente is null ? "" : $"{s.Expediente.Codigo} · {s.Expediente.Titulo}"),
            ("Presentado por", s.Cuenta is null ? "" : s.Cuenta.NombreCompleto + (string.IsNullOrWhiteSpace(s.Cuenta.Identificacion) ? "" : $" (ID {s.Cuenta.Identificacion})")),
            ("Municipalidad", $"{s.Municipalidad} · {s.Cargo}"),
            ("Documento", a.Titulo + (a.Descripcion is null ? "" : $" — {a.Descripcion}")),
            ("Archivo", $"{a.NombreArchivo} ({a.Archivo.Tamano:N0} bytes)"),
            ("Firma digital", firma),
            ("Revisión de seguridad", "Superó el análisis antivirus y la revisión de contenido activo al recibirse."),
            ("Estado", estado),
        ];
        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(2, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(10.5f).FontColor("#1f2937"));
            p.Header().PaddingBottom(10).Column(col =>
            {
                if (empresa.Length > 0) col.Item().Text(empresa).FontSize(13).Bold().FontColor(color);
                col.Item().Text("Comprobante de recibido de documento").FontSize(11).SemiBold().FontColor("#6b7280");
                col.Item().PaddingTop(6).LineHorizontal(1.2f).LineColor(color);
            });
            p.Content().Column(col =>
            {
                col.Spacing(12);
                col.Item().Column(k =>
                {
                    k.Spacing(4);
                    k.Item().Text("Número de recibo").FontSize(9).FontColor("#6b7280");
                    k.Item().Text(Recibo(s.Codigo, a.Id)).FontSize(18).Bold().LetterSpacing(0.05f);
                    k.Item().PaddingTop(4).Text($"Recibido el {a.CreadoEn.ToOffset(cr):dd/MM/yyyy} a las {a.CreadoEn.ToOffset(cr):HH:mm:ss} (hora de Costa Rica)");
                });
                col.Item().Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.ConstantColumn(130); cd.RelativeColumn(); });
                    foreach (var (et, v) in filas)
                    {
                        t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(4).Text(et).FontColor("#6b7280");
                        t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(4).Text(v);
                    }
                });
                col.Item().Background("#f3f6fb").Padding(10).Column(k =>
                {
                    k.Spacing(3);
                    k.Item().Text("Huella SHA-256 del archivo recibido").SemiBold();
                    k.Item().Text(a.Archivo.HuellaSha256.ToLowerInvariant()).FontSize(8.5f).LetterSpacing(0.02f);
                    k.Item().Text("La huella identifica de forma única el archivo: cualquier cambio, por mínimo que sea, produce una huella distinta. " +
                        "Con ella puede comprobarse que el documento que consta en el expediente es exactamente el que usted entregó.").FontSize(9).FontColor("#6b7280");
                });
            });
            p.Footer().AlignRight().Text($"Comprobante emitido el {DateTimeOffset.UtcNow.ToOffset(cr):dd/MM/yyyy HH:mm}").FontSize(8).FontColor("#9ca3af");
        })).WithMetadata(new DocumentMetadata { Title = "Comprobante " + Recibo(s.Codigo, a.Id), Creator = "SGDI · portal", Producer = "SGDI" }).GeneratePdf();
    }
}
