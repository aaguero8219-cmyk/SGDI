using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Api.Web;
using Sgdi.Dominio.Seguridad;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Captura con la cámara del teléfono: el navegador ya recortó y enderezó cada página (corrección de perspectiva) y la manda
/// como JPEG; aquí se arma un PDF de una página por foto, que luego se registra como cualquier documento.
/// </summary>
public static class CapturaCamaraApi
{
    private const int MaximoPaginas = 30;
    private const long MaximoPorPagina = 8 * 1024 * 1024;

    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapPost("/api/captura/fotos-a-pdf", Armar).WithTags("Documentos").RequierePermiso(Permisos.DocumentosCrear).DisableAntiforgery();

    internal static bool EsJpeg(ReadOnlySpan<byte> b) => b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;
    internal static bool EsPng(ReadOnlySpan<byte> b) => b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47;

    internal static byte[] ArmarPdf(IReadOnlyList<byte[]> paginas, string titulo)
        => Document.Create(d =>
        {
            foreach (var img in paginas)
                d.Page(p =>
                {
                    p.Size(PageSizes.Letter);
                    p.Margin(0.6f, Unit.Centimetre);
                    p.Content().AlignCenter().AlignMiddle().Image(img).FitArea();
                });
        }).WithMetadata(new DocumentMetadata { Title = titulo, Creator = "SGDI · captura con cámara", Producer = "SGDI" }).GeneratePdf();

    private static async Task<IResult> Armar(HttpRequest request, CancellationToken ct)
    {
        if (!request.HasFormContentType) return Respuestas.Validacion("paginas", "Envíe las fotos de las páginas.");
        var form = await request.ReadFormAsync(ct);
        var archivos = form.Files.GetFiles("paginas");
        if (archivos.Count == 0) return Respuestas.Validacion("paginas", "Envíe al menos una página.");
        if (archivos.Count > MaximoPaginas) return Respuestas.Validacion("paginas", $"Se admiten hasta {MaximoPaginas} páginas por documento.");
        var paginas = new List<byte[]>();
        foreach (var f in archivos)
        {
            if (f.Length == 0 || f.Length > MaximoPorPagina) return Respuestas.Validacion("paginas", "Cada página debe pesar menos de 8 MB.");
            using var ms = new MemoryStream();
            await f.CopyToAsync(ms, ct);
            var b = ms.ToArray();
            if (!EsJpeg(b) && !EsPng(b)) return Respuestas.Validacion("paginas", "Las páginas deben ser imágenes JPEG o PNG.");
            paginas.Add(b);
        }
        var titulo = form["titulo"].ToString();
        var pdf = ArmarPdf(paginas, string.IsNullOrWhiteSpace(titulo) ? "Documento capturado" : titulo.Trim());
        return Results.File(pdf, "application/pdf", "captura.pdf");
    }
}
