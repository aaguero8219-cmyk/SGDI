using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Acta de migración documental: constancia de lo que entró al sistema desde un sistema anterior (paquete, SharePoint o
/// carpeta de red). Lista cada expediente y cada documento con su referencia de origen y la huella SHA-256 del archivo, los
/// errores y quién lo ejecutó; termina con espacios de firma para la jefatura y el Archivo Central. Se puede firmar
/// digitalmente como cualquier PDF.
/// </summary>
public static class ActaMigracion
{
    private static readonly TimeSpan Cr = TimeSpan.FromHours(-6);
    private static readonly string[] CabExp = ["Código", "Título", "Serie", "Referencia de origen"];
    private static readonly string[] CabDoc = ["Código", "Título y archivo", "Expediente", "Folio", "SHA-256"];

    public sealed record FilaExpediente(string Codigo, string Titulo, string? Serie, string Referencia);
    public sealed record FilaDocumento(string Codigo, string Titulo, string? Expediente, int? Folio, string Archivo, long Tamano, string Sha256, string Referencia);
    public sealed record Lote(Guid Id, string Origen, string Estado, DateTimeOffset Inicio, DateTimeOffset? Fin, string Ejecuto, int ExpedientesNuevos,
        int DocumentosNuevos, int Omitidos, IReadOnlyList<string> Errores);
    public sealed record Contenido(string Empresa, string Color, IReadOnlyList<Lote> Lotes, IReadOnlyList<FilaExpediente> Expedientes, IReadOnlyList<FilaDocumento> Documentos,
        DateTimeOffset Emitida);

    /// <summary>GET /api/migracion/acta?ids=…: una o varias importaciones (los lotes de una misma migración).</summary>
    public static async Task<IResult> DescargarAsync(string ids, HttpContext http, SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var lista = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => Guid.TryParse(x, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Distinct().Take(200).ToList();
        if (lista.Count == 0) return Respuestas.Validacion("ids", "Indique la importación.");
        var filas = await db.Importaciones.AsNoTracking().Where(i => lista.Contains(i.Id) && !i.Simulacion).OrderBy(i => i.CreadoEn).ToListAsync(ct);
        if (filas.Count == 0) return Respuestas.NoEncontrado("La importación");
        var creadores = filas.Select(f => f.CreadoPor).Distinct().ToList();
        var nombres = await db.Usuarios.AsNoTracking().Where(u => creadores.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);

        var lotes = new List<Lote>();
        var expedientes = new List<FilaExpediente>();
        var documentos = new List<FilaDocumento>();
        foreach (var f in filas)
        {
            var fin = f.FinalizadoEn ?? f.CreadoEn.AddHours(12);
            var errores = new List<string>();
            if (f.Informe is { Length: > 0 } inf)
            {
                try
                {
                    using var j = JsonDocument.Parse(inf);
                    // El informe es la lista de errores (ErrorMigracion: archivo, fila, referencia, mensaje).
                    var e = j.RootElement.ValueKind == JsonValueKind.Array ? j.RootElement
                        : j.RootElement.TryGetProperty("errores", out var en) ? en : default;
                    if (e.ValueKind == JsonValueKind.Array)
                        foreach (var x in e.EnumerateArray().Take(300))
                            errores.Add(string.Join(" · ", new[] { Txt(x, "archivo"), Txt(x, "referencia"), Txt(x, "mensaje") }.Where(s => !string.IsNullOrEmpty(s))));
                }
                catch (JsonException) { /* informe antiguo sin formato */ }
            }
            lotes.Add(new Lote(f.Id, f.NombreArchivo, f.Estado, f.CreadoEn, f.FinalizadoEn, nombres.GetValueOrDefault(f.CreadoPor, "—"), f.ExpedientesNuevos, f.DocumentosNuevos, f.Omitidos, errores));

            // Lo creado por esa importación: misma persona, con referencia de migración, dentro de su ventana de tiempo.
            expedientes.AddRange(await db.Expedientes.AsNoTracking()
                .Where(e => e.ReferenciaMigracion != null && e.CreadoPor == f.CreadoPor && e.CreadoEn >= f.CreadoEn && e.CreadoEn <= fin)
                .OrderBy(e => e.Codigo).Select(e => new FilaExpediente(e.Codigo, e.Titulo, e.Serie, e.ReferenciaMigracion!)).ToListAsync(ct));
            documentos.AddRange(await db.Documentos.AsNoTracking()
                .Where(d => d.ReferenciaMigracion != null && d.CreadoPor == f.CreadoPor && d.CreadoEn >= f.CreadoEn && d.CreadoEn <= fin)
                .OrderBy(d => d.Expediente!.Codigo).ThenBy(d => d.Folio).ThenBy(d => d.Codigo)
                .Select(d => new
                {
                    d.Codigo, d.Titulo, Expediente = d.Expediente != null ? d.Expediente.Codigo : null, d.Folio, Ref = d.ReferenciaMigracion!,
                    V = db.Versiones.Where(v => v.DocumentoId == d.Id).OrderBy(v => v.Numero).Select(v => new { v.NombreArchivo, v.Tamano, v.HuellaSha256 }).FirstOrDefault(),
                })
                .Select(d => new FilaDocumento(d.Codigo, d.Titulo, d.Expediente, d.Folio, d.V != null ? d.V.NombreArchivo : "", d.V != null ? d.V.Tamano : 0,
                    d.V != null ? d.V.HuellaSha256 : "", d.Ref))
                .ToListAsync(ct));
        }
        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
        var color = await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) is { Length: 7 } c && c[0] == '#' ? c : "#1d2958";
        var pdf = Pdf(new Contenido(empresa, color, lotes, expedientes, documentos, DateTimeOffset.UtcNow));
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Auditoria, "migracion.acta",
            Descripcion: $"Generó el acta de migración de {filas.Count} lote(s): {documentos.Count} documento(s) y {expedientes.Count} expediente(s).",
            EntidadTipo: "ImportacionMigracion", EntidadId: filas[0].Id.ToString()), ct);
        return Results.File(pdf, "application/pdf", $"acta-migracion-{filas[0].CreadoEn.ToOffset(Cr):yyyyMMdd-HHmm}.pdf");
    }

    private static string? Txt(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind == JsonValueKind.Number ? v.ToString() : null;

    public static byte[] Pdf(Contenido c)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var ini = c.Lotes.Min(l => l.Inicio).ToOffset(Cr);
        var fin = c.Lotes.Max(l => l.Fin ?? l.Inicio).ToOffset(Cr);
        var origenes = string.Join("; ", c.Lotes.Select(l => l.Origen).Distinct());
        var ejecuto = string.Join(", ", c.Lotes.Select(l => l.Ejecuto).Distinct());
        var errores = c.Lotes.SelectMany(l => l.Errores).ToList();
        // Huella del conjunto: cualquier cambio en la lista de archivos o sus huellas la cambia.
        var huellaConjunto = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            string.Join('\n', c.Documentos.Select(d => $"{d.Referencia}|{d.Codigo}|{d.Sha256}")))));
        const string gris = "#6b7280";

        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(1.8f, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(9.5f).FontColor("#1f2937"));
            p.Header().PaddingBottom(8).Column(col =>
            {
                if (c.Empresa.Length > 0) col.Item().Text(c.Empresa).FontSize(13).Bold().FontColor(c.Color);
                col.Item().Text("Acta de migración documental").FontSize(12).SemiBold();
                col.Item().PaddingTop(5).LineHorizontal(1.2f).LineColor(c.Color);
            });
            p.Content().Column(col =>
            {
                col.Spacing(8);
                col.Item().Text(t =>
                {
                    t.Span("Se deja constancia de que entre el ");
                    t.Span($"{ini:dd/MM/yyyy HH:mm}").SemiBold();
                    t.Span(" y el ");
                    t.Span($"{fin:dd/MM/yyyy HH:mm}").SemiBold();
                    t.Span($" se incorporaron al sistema de gestión documental los expedientes y documentos que se detallan, procedentes de: {origenes}. ");
                    t.Span("Cada archivo conserva su contenido original; la huella SHA-256 permite comprobar en cualquier momento que no ha cambiado.");
                });
                col.Item().Table(tb =>
                {
                    tb.ColumnsDefinition(cd => { cd.ConstantColumn(150); cd.RelativeColumn(); });
                    void Fila(string k, string v) { tb.Cell().PaddingVertical(2).Text(k).FontColor(gris); tb.Cell().PaddingVertical(2).Text(v); }
                    Fila("Ejecutó", ejecuto);
                    Fila("Lotes", c.Lotes.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    Fila("Expedientes nuevos", c.Lotes.Sum(l => l.ExpedientesNuevos).ToString(System.Globalization.CultureInfo.InvariantCulture));
                    Fila("Documentos nuevos", c.Lotes.Sum(l => l.DocumentosNuevos).ToString(System.Globalization.CultureInfo.InvariantCulture));
                    Fila("Omitidos (ya migrados)", c.Lotes.Sum(l => l.Omitidos).ToString(System.Globalization.CultureInfo.InvariantCulture));
                    Fila("Errores", errores.Count == 0 ? "Ninguno" : errores.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    Fila("Huella del conjunto", huellaConjunto);
                });

                if (c.Expedientes.Count > 0)
                {
                    col.Item().PaddingTop(6).Text($"Expedientes ({c.Expedientes.Count})").FontSize(11).SemiBold().FontColor(c.Color);
                    col.Item().Table(tb =>
                    {
                        tb.ColumnsDefinition(cd => { cd.ConstantColumn(95); cd.RelativeColumn(3); cd.RelativeColumn(1); cd.RelativeColumn(2); });
                        tb.Header(h => { foreach (var x in CabExp) h.Cell().BorderBottom(1).BorderColor(gris).PaddingBottom(2).Text(x).SemiBold(); });
                        foreach (var e in c.Expedientes)
                        {
                            tb.Cell().PaddingVertical(1.5f).Text(e.Codigo);
                            tb.Cell().PaddingVertical(1.5f).Text(e.Titulo);
                            tb.Cell().PaddingVertical(1.5f).Text(e.Serie ?? "—");
                            tb.Cell().PaddingVertical(1.5f).Text(e.Referencia).FontSize(7.5f).FontColor(gris);
                        }
                    });
                }

                if (c.Documentos.Count > 0)
                {
                    col.Item().PaddingTop(6).Text($"Documentos ({c.Documentos.Count})").FontSize(11).SemiBold().FontColor(c.Color);
                    col.Item().Table(tb =>
                    {
                        tb.ColumnsDefinition(cd => { cd.ConstantColumn(95); cd.RelativeColumn(3); cd.ConstantColumn(95); cd.ConstantColumn(32); cd.RelativeColumn(3); });
                        tb.Header(h => { foreach (var x in CabDoc) h.Cell().BorderBottom(1).BorderColor(gris).PaddingBottom(2).Text(x).SemiBold(); });
                        foreach (var d in c.Documentos)
                        {
                            tb.Cell().PaddingVertical(1.5f).Text(d.Codigo);
                            tb.Cell().PaddingVertical(1.5f).Column(x => { x.Item().Text(d.Titulo); x.Item().Text($"{d.Archivo} · {d.Tamano:N0} bytes").FontSize(7.5f).FontColor(gris); });
                            tb.Cell().PaddingVertical(1.5f).Text(d.Expediente ?? "—");
                            tb.Cell().PaddingVertical(1.5f).Text(d.Folio?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "—");
                            tb.Cell().PaddingVertical(1.5f).Text(d.Sha256).FontSize(6.5f);
                        }
                    });
                }

                if (errores.Count > 0)
                {
                    col.Item().PaddingTop(6).Text($"Errores ({errores.Count})").FontSize(11).SemiBold().FontColor("#b91c1c");
                    col.Item().Column(x => { foreach (var e in errores.Take(300)) x.Item().Text("• " + e).FontSize(8.5f); });
                    if (errores.Count > 300) col.Item().Text($"… y {errores.Count - 300} más (ver el informe de la importación).").FontSize(8.5f).FontColor(gris);
                }

                col.Item().PaddingTop(28).Row(r =>
                {
                    r.RelativeItem().Column(x => { x.Item().LineHorizontal(0.8f); x.Item().AlignCenter().Text("Jefatura de la unidad productora").FontColor(gris); });
                    r.ConstantItem(40);
                    r.RelativeItem().Column(x => { x.Item().LineHorizontal(0.8f); x.Item().AlignCenter().Text("Archivo Central").FontColor(gris); });
                });
            });
            p.Footer().Row(r =>
            {
                r.RelativeItem().Text($"Emitida el {c.Emitida.ToOffset(Cr):dd/MM/yyyy HH:mm} · Lotes: {string.Join(", ", c.Lotes.Select(l => l.Id.ToString("N")[..8]))}").FontSize(7).FontColor(gris);
                r.ConstantItem(80).AlignRight().Text(t => { t.Span("Página ").FontSize(7).FontColor(gris); t.CurrentPageNumber().FontSize(7).FontColor(gris); t.Span(" de ").FontSize(7).FontColor(gris); t.TotalPages().FontSize(7).FontColor(gris); });
            });
        })).WithMetadata(new DocumentMetadata { Title = "Acta de migración documental", Creator = "SGDI", Producer = "SGDI" }).GeneratePdf();
    }
}
