using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Dominio.Documentos;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Busqueda;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Firmas;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Copia certificada del expediente para la vía judicial (Código Procesal Contencioso Administrativo, art. 51; NTN-001):
/// un solo PDF con la certificación, el índice en orden cronológico con la huella SHA-256 de cada documento y luego cada
/// documento. Si hay certificado institucional, el PDF completo sale firmado (PAdES) y cualquier alteración se detecta.
/// </summary>
public static class CopiaCertificadaExpediente
{
    private const int MaxDocumentos = 400;
    private const long MaxBytes = 300L * 1024 * 1024;
    private static readonly string[] Imagenes = ["png", "jpg", "jpeg"];

    public sealed record Pieza(int Folio, string Codigo, DateOnly Fecha, string Titulo, string Archivo, string Huella, string Incluido, int Paginas);

    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapGet("/api/expedientes/{id:guid}/copia-certificada", Generar).WithTags("Expedientes").RequierePermiso(Permisos.ExpedientesGestionar);

    private static async Task<IResult> Generar(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioAlmacenamiento almacenamiento,
        FirmaPades pades, IServicioParametros parametros, IRegistroBitacora bitacora, CancellationToken ct, int? tomo = null)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var nivel = await acceso.NivelExpedienteAsync(sol.SinPrestamos(), id, ct);
        if (nivel == NivelPermiso.Ninguno) return await Documentos.NoVisibleAsync(bitacora, "Expediente", id, ct);
        if (nivel < NivelPermiso.Descargar) return await Documentos.NivelInsuficienteAsync(bitacora, "Expediente", id, nivel, NivelPermiso.Descargar, ct);
        var e = await db.Expedientes.AsNoTracking().Include(x => x.Unidad).FirstAsync(x => x.Id == id, ct);
        // Orden riguroso de incorporación (LGAP art. 296): el folio se asigna al incorporar; sin folio, por fecha de registro.
        var docs = await db.Documentos.AsNoTracking().Include(d => d.Versiones)
            .Where(d => d.ExpedienteId == id && d.TipoDocumental != "IDX")
            .OrderBy(d => d.Folio == null).ThenBy(d => d.Folio).ThenBy(d => d.CreadoEn).ToListAsync(ct);
        if (tomo is { } nt)
        {
            var t = (await TomosExpediente.CalcularAsync(db, parametros, id, ct)).FirstOrDefault(x => x.Numero == nt);
            if (t is null) return Respuestas.Validacion("tomo", "El expediente no tiene ese tomo.");
            docs = docs.Where(d => t.Ids.Contains(d.Id)).ToList();
        }
        if (docs.Count == 0) return Respuestas.Error("El expediente no tiene documentos.", 409);
        if (docs.Count > MaxDocumentos) return Respuestas.Error($"El expediente tiene más de {MaxDocumentos} documentos: genere la copia por tomos o con el paquete legal.", 413);

        var partes = new List<byte[]>();
        var piezas = new List<Pieza>();
        long total = 0;
        var n = 0;
        foreach (var d in docs)
        {
            n++;
            var v = d.Versiones.Where(x => x.DestruidaEn == null).OrderByDescending(x => x.Numero).FirstOrDefault();
            var fecha = d.FechaDocumento ?? DateOnly.FromDateTime(d.CreadoEn.UtcDateTime);
            if (v is null)
            {
                piezas.Add(new Pieza(d.Folio ?? n, d.Codigo, fecha, d.Titulo, "—", "—", "Contenido eliminado conforme a la tabla de plazos (consta la constancia).", 0));
                continue;
            }
            var ext = Path.GetExtension(v.NombreArchivo).TrimStart('.').ToLowerInvariant();
            byte[]? pdf = null;
            string incluido;
            if (total + v.Tamano > MaxBytes) incluido = "No se incluyó por tamaño: entréguese en su formato original.";
            else
            {
                using var ms = new MemoryStream();
                await almacenamiento.LeerAsync(v, ms, ct);
                var bytes = ms.ToArray();
                if (ext == "pdf" && EsPdfLegible(bytes)) { pdf = bytes; incluido = "Incluido"; }
                else if (Imagenes.Contains(ext)) { pdf = ImagenAPdf(bytes, d.Codigo); incluido = "Incluido (imagen)"; }
                else incluido = $"Formato {ext.ToUpperInvariant()}: no se reproduce en PDF; entréguese en su formato original con esta huella.";
            }
            if (pdf is not null) { partes.Add(pdf); total += pdf.Length; }
            piezas.Add(new Pieza(d.Folio ?? n, d.Codigo, fecha, d.Titulo, v.NombreArchivo, v.HuellaSha256.ToLowerInvariant(), incluido, pdf is null ? 0 : Extraccion.PaginasPdf(pdf) ?? 0));
        }

        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
        var color = await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) is { Length: 7 } c && c[0] == '#' ? c : "#1d2958";
        var usuario = await db.Usuarios.AsNoTracking().Where(u => u.Id == sol.UsuarioId).Select(u => u.NombreCompleto).FirstAsync(ct);
        var portada = Portada(empresa, color, tomo is null ? e.Codigo : $"{e.Codigo} (tomo {tomo})", e.Titulo, e.Unidad?.Nombre, e.Estado.ToString(), piezas, usuario, DateTimeOffset.UtcNow, pades.Configurado);
        var final = Unir([portada, .. partes]);
        if (pades.Configurado)
            final = pades.Firmar(final, $"Copia certificada del expediente {e.Codigo}", await parametros.TextoAsync(ClavesParametro.LugarEmision, ct), null).Pdf;
        var huella = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(final));
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "expediente.copia_certificada", Severidad: SeveridadEvento.Media,
            Descripcion: $"Copia certificada de {e.Codigo}: {piezas.Count} documentos, {piezas.Count(p => p.Paginas > 0)} reproducidos en PDF.",
            EntidadTipo: "Expediente", EntidadId: id.ToString(), Detalle: new { sha256 = huella, firmada = pades.Configurado }), ct);
        return Results.File(final, "application/pdf", tomo is null ? $"copia-certificada-{e.Codigo}.pdf" : $"copia-certificada-{e.Codigo}-tomo-{tomo}.pdf");
    }

    private static bool EsPdfLegible(byte[] b)
    {
        try { using var d = UglyToad.PdfPig.PdfDocument.Open(b); return d.NumberOfPages > 0; }
        catch (Exception) { return false; }
    }

    internal static byte[] Unir(IReadOnlyList<byte[]> pdfs) => pdfs.Count == 1 ? pdfs[0] : UglyToad.PdfPig.Writer.PdfMerger.Merge(pdfs);

    private static byte[] ImagenAPdf(byte[] imagen, string codigo)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        return Document.Create(d => d.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(1, Unit.Centimetre);
            p.Content().AlignCenter().AlignMiddle().Image(imagen).FitArea();
            p.Footer().AlignRight().Text(codigo).FontSize(7).FontColor("#9ca3af");
        })).GeneratePdf();
    }

    internal static byte[] Portada(string empresa, string color, string codigo, string titulo, string? unidad, string estado, IReadOnlyList<Pieza> piezas, string emite,
        DateTimeOffset emitida, bool firmada)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var cr = TimeSpan.FromHours(-6);
        var paginaInicio = new List<int>();
        var pagina = 0; // las páginas de la portada no se conocen de antemano: se numeran «folios de la copia» a partir de los documentos
        foreach (var p in piezas) { paginaInicio.Add(p.Paginas > 0 ? pagina + 1 : 0); pagina += p.Paginas; }
        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter.Landscape());
            p.Margin(1.5f, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(9).FontColor("#1f2937"));
            p.Header().PaddingBottom(8).Column(col =>
            {
                if (empresa.Length > 0) col.Item().Text(empresa).FontSize(13).Bold().FontColor(color);
                col.Item().Text("Copia certificada de expediente").FontSize(11).SemiBold().FontColor("#6b7280");
                col.Item().PaddingTop(4).LineHorizontal(1.2f).LineColor(color);
            });
            p.Content().Column(col =>
            {
                col.Spacing(8);
                col.Item().Text(t =>
                {
                    t.Span("CERTIFICACIÓN. ").Bold();
                    t.Span($"Se certifica que el presente documento es copia fiel e íntegra del expediente {codigo} «{titulo}»" + (unidad is null ? "" : $", a cargo de {unidad},") +
                        $" en estado {estado.ToLowerInvariant()}, tal como consta en el sistema de gestión documental a la fecha de emisión. Contiene {piezas.Count} documentos en el orden riguroso " +
                        "en que se incorporaron (art. 296 de la Ley General de la Administración Pública), con la huella SHA-256 de la versión vigente de cada uno, que permite comprobar " +
                        "que cada documento es exactamente el que consta en el expediente. " +
                        (firmada ? "Este PDF está firmado con el sello electrónico de la institución: cualquier modificación invalida la firma." : "Este PDF no lleva sello electrónico institucional: su integridad se comprueba con las huellas de cada documento."));
                });
                col.Item().Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.ConstantColumn(34); cd.ConstantColumn(92); cd.ConstantColumn(58); cd.RelativeColumn(3); cd.ConstantColumn(54); cd.RelativeColumn(4); cd.RelativeColumn(3); });
                    t.Header(h =>
                    {
                        foreach (var e in (string[])["Folio", "Documento", "Fecha", "Título", "Pág. copia", "Huella SHA-256", "En la copia"])
                            h.Cell().BorderBottom(1).BorderColor(color).PaddingVertical(3).Text(e).SemiBold();
                    });
                    for (var i = 0; i < piezas.Count; i++)
                    {
                        var x = piezas[i];
                        void Celda(string v, float tam = 9) => t.Cell().BorderBottom(0.4f).BorderColor("#e5e7eb").PaddingVertical(2).PaddingRight(3).Text(v).FontSize(tam);
                        Celda(x.Folio.ToString()); Celda(x.Codigo); Celda(x.Fecha.ToString("dd/MM/yyyy")); Celda(x.Titulo);
                        Celda(paginaInicio[i] == 0 ? "—" : $"{paginaInicio[i]}–{paginaInicio[i] + x.Paginas - 1}"); Celda(x.Huella, 7); Celda(x.Incluido, 8);
                    }
                });
                col.Item().Text($"Emitida el {emitida.ToOffset(cr):dd/MM/yyyy} a las {emitida.ToOffset(cr):HH:mm} por {emite}. «Pág. copia» cuenta las páginas de los documentos a partir de esta certificación.")
                    .FontSize(8).FontColor("#6b7280");
            });
            p.Footer().AlignRight().Text(t => { t.Span("Certificación · página "); t.CurrentPageNumber(); t.Span(" de "); t.TotalPages(); });
        })).GeneratePdf();
    }
}
