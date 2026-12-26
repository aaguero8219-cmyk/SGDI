using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace Sgdi.Infraestructura.Produccion;

/// <summary>
/// PDF accesibles (PDF/UA-1, ISO 14289): estructura etiquetada, título visible en el lector y el idioma del documento, para que
/// los lectores de pantalla lean en orden los documentos que emite el sistema (Ley 7600; WCAG 2.2, 1.3.1 y 3.1.1).
/// </summary>
public static class PdfAccesible
{
    /// <param name="archivo">true: además PDF/A-2A (archivo a largo plazo, nivel «accesible»), para los documentos que se conservan.</param>
    public static byte[] GenerarAccesible(this Document documento, string titulo, string? autor = null, bool archivo = false)
        => documento.WithMetadata(new DocumentMetadata { Title = titulo, Author = autor ?? "", Language = "es-CR", Creator = "SGDI", Producer = "SGDI" })
            .WithSettings(new DocumentSettings { PDFUA_Conformance = PDFUA_Conformance.PDFUA_1, PDFA_Conformance = archivo ? PDFA_Conformance.PDFA_2A : PDFA_Conformance.None })
            .GeneratePdf();
}
