using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Dominio.Archivo;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.FirmaDigital;
using Sgdi.Infraestructura.Firmas;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Copia auténtica de lo digitalizado (Normas Técnicas Nacionales de digitalización; Ley 8454, art. 3 sobre la equivalencia
/// funcional): al cerrar un lote marcado como copia auténtica, cada documento recibe una versión con una página de
/// certificación —quién digitalizó, quién controló la calidad, cuándo, con qué resolución y la huella SHA-256 de la captura—
/// sellada con el certificado institucional. La captura original (versión 1) se conserva como copia maestra.
/// </summary>
public sealed class CopiaAutenticaDigital(SgdiDbContext db, VersionesFirmadas versiones, FirmaPades pades, IServicioParametros parametros, TimeProvider reloj,
    ILogger<CopiaAutenticaDigital> log)
{
    public const int PpiMinimo = 300;
    private static readonly string[] Imagenes = ["png", "jpg", "jpeg"];

    public async Task<int> CertificarAsync(LoteDigitalizacion lote, Guid controlador, CancellationToken ct)
    {
        var nombres = await db.Usuarios.AsNoTracking().Where(u => u.Id == lote.CreadoPor || u.Id == controlador).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
        var lugar = await parametros.TextoAsync(ClavesParametro.LugarEmision, ct);
        var ids = lote.Items.Where(i => i.DocumentoId is not null && i.Estado == EstadoItemLote.Registrado).Select(i => i.DocumentoId!.Value).ToList();
        var docs = await db.Documentos.Include(d => d.Versiones).Where(d => ids.Contains(d.Id)).ToListAsync(ct);
        var n = 0;
        foreach (var d in docs)
        {
            var v = d.Versiones.OrderBy(x => x.Numero).First();
            var ext = Path.GetExtension(v.NombreArchivo).TrimStart('.').ToLowerInvariant();
            try
            {
                var original = await versiones.LeerAsync(v, ct);
                byte[]? contenido = ext == "pdf" ? original : Imagenes.Contains(ext) ? ImagenAPdf(original) : null;
                if (contenido is null) continue; // TIFF u otros: la maestra queda; la certificación va en la bitácora del cierre
                var hoja = Certificacion(empresa, d.Codigo, d.Titulo, lote, nombres.GetValueOrDefault(lote.CreadoPor, "—"), nombres.GetValueOrDefault(controlador, "—"),
                    v.HuellaSha256.ToLowerInvariant(), v.Paginas ?? 0, reloj.GetUtcNow(), pades.Configurado);
                var pdf = CopiaCertificadaExpediente.Unir([contenido, hoja]);
                if (pades.Configurado) pdf = pades.Firmar(pdf, $"Copia auténtica de {d.Codigo} digitalizada en el lote {lote.Codigo}", lugar, null).Pdf;
                var nueva = await versiones.GuardarAsync(d, pdf, Path.GetFileNameWithoutExtension(v.NombreArchivo) + "-copia-autentica.pdf", controlador,
                    $"Copia auténtica certificada (lote {lote.Codigo}); la captura original es la versión {v.Numero}.", ct);
                nueva.Paginas = Sgdi.Infraestructura.Busqueda.Extraccion.PaginasPdf(pdf);
                n++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "No se pudo certificar la copia auténtica de {Codigo}.", d.Codigo); }
        }
        await db.SaveChangesAsync(ct);
        return n;
    }

    private static byte[] ImagenAPdf(byte[] imagen)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        return Document.Create(doc => doc.Page(p => { p.Size(PageSizes.Letter); p.Margin(0); p.Content().Image(imagen).FitArea(); })).GeneratePdf();
    }

    internal static byte[] Certificacion(string empresa, string codigo, string titulo, LoteDigitalizacion lote, string operador, string controlador, string huella, int paginas,
        DateTimeOffset fecha, bool sellada)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var cr = fecha.ToOffset(TimeSpan.FromHours(-6));
        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(2, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(10).FontColor("#1f2937"));
            p.Content().Column(c =>
            {
                c.Spacing(10);
                if (empresa.Length > 0) c.Item().Text(empresa).FontSize(13).Bold();
                c.Item().Text("CERTIFICACIÓN DE COPIA AUTÉNTICA DIGITALIZADA").FontSize(12).SemiBold();
                c.Item().LineHorizontal(1).LineColor("#9ca3af");
                c.Item().Text($"Se certifica que el documento {codigo} «{titulo}», que antecede a esta página, es reproducción fiel e íntegra del original en soporte papel, " +
                    "obtenida por digitalización conforme a las Normas Técnicas Nacionales de digitalización, y que se verificó su calidad, legibilidad y completitud antes de registrarlo.");
                c.Item().Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.ConstantColumn(160); cd.RelativeColumn(); });
                    void Fila(string a, string b) { t.Cell().PaddingVertical(2).Text(a).SemiBold(); t.Cell().PaddingVertical(2).Text(b); }
                    Fila("Lote de digitalización", lote.Codigo);
                    Fila("Digitalizó", operador);
                    Fila("Controló la calidad", controlador);
                    Fila("Fecha de certificación", $"{cr:dd/MM/yyyy HH:mm}");
                    Fila("Resolución", lote.ResolucionPpi is { } ppi ? $"{ppi} ppi" : "No indicada");
                    Fila("Modo de color", lote.ModoColor ?? "No indicado");
                    Fila("Equipo", lote.Escaner ?? "No indicado");
                    Fila("Páginas digitalizadas", paginas > 0 ? paginas.ToString() : "—");
                    Fila("Huella SHA-256 de la captura", huella);
                });
                c.Item().Text(sellada
                    ? "Este documento lleva el sello electrónico de la institución: cualquier modificación posterior invalida la firma."
                    : "La institución no tiene configurado el sello electrónico: la integridad se comprueba con la huella de la captura, que se conserva como versión maestra.")
                    .FontSize(9).FontColor("#6b7280");
            });
        })).GeneratePdf();
    }
}
