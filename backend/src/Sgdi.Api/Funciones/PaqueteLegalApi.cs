using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.FirmaDigital;
using Sgdi.Infraestructura.Firmas;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Paquete de un congelamiento legal para un juicio o una auditoría: un ZIP con los archivos de todo lo retenido (todas sus
/// versiones), un índice, la bitácora de esos elementos (con su encadenamiento), un manifiesto con la huella SHA-256 de cada
/// archivo sellado por el sistema y una constancia de cadena de custodia en PDF. Quien lo recibe puede comprobar que nada cambió.
/// </summary>
public static class PaqueteLegalApi
{
    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapGet("/api/congelamientos/{id:guid}/paquete", Generar).WithTags("Retención y disposición").RequierePermiso(Permisos.BloqueoLegal);

    internal sealed record ArchivoPaquete(string Ruta, string Sha256, long Bytes, string Documento, int Version, string? Expediente);
    internal sealed record Excluido(string Tipo, string Codigo, string Motivo);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    internal static string Seguro(string nombre)
    {
        var invalidos = Path.GetInvalidFileNameChars();
        var s = new string(nombre.Select(c => invalidos.Contains(c) || c is '/' or '\\' or ':' ? '_' : c).ToArray()).Trim();
        return s.Length > 90 ? s[..90] : s.Length == 0 ? "archivo" : s;
    }

    internal static string Csv(IEnumerable<string?> celdas)
        => string.Join(',', celdas.Select(c => c is null ? "" : c.IndexOfAny([',', '"', '\n', '\r']) >= 0 || c.StartsWith('=') || c.StartsWith('+') || c.StartsWith('-') || c.StartsWith('@')
            ? "\"" + (c.StartsWith('=') || c.StartsWith('+') || c.StartsWith('-') || c.StartsWith('@') ? "'" : "") + c.Replace("\"", "\"\"") + "\"" : c));

    private static async Task<IResult> Generar(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, VersionesFirmadas versiones,
        IProveedorSello sello, IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var c = await db.Congelamientos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Respuestas.NoEncontrado("El congelamiento");
        var elementos = await db.ElementosCongelados.AsNoTracking().Where(x => x.CongelamientoId == id).ToListAsync(ct);
        if (elementos.Count == 0) return Respuestas.Error("El congelamiento no retiene nada todavía.", 409);
        var yo = http.User.IdObligatorio();
        var sol = (await acceso.SolicitanteAsync(yo, ct)).SinPrestamos();
        var idsExp = elementos.Where(e => e.EntidadTipo == CongelamientosApi.Expediente).Select(e => e.EntidadId).ToList();
        var idsDoc = elementos.Where(e => e.EntidadTipo == CongelamientosApi.Documento).Select(e => e.EntidadId).ToList();
        var expedientes = await db.Expedientes.AsNoTracking().Where(e => idsExp.Contains(e.Id)).ToListAsync(ct);
        var visiblesExp = (await ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), sol).Where(e => idsExp.Contains(e.Id)).Select(e => e.Id).ToListAsync(ct)).ToHashSet();
        var todosDocs = await db.Documentos.AsNoTracking().Where(d => (d.ExpedienteId != null && idsExp.Contains(d.ExpedienteId.Value)) || idsDoc.Contains(d.Id)).ToListAsync(ct);
        var ids = todosDocs.Select(d => d.Id).ToList();
        var visiblesDoc = (await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(d => ids.Contains(d.Id)).Select(d => d.Id).ToListAsync(ct)).ToHashSet();
        var excluidos = new List<Excluido>();
        excluidos.AddRange(expedientes.Where(e => !visiblesExp.Contains(e.Id)).Select(e => new Excluido("Expediente", e.Codigo, "Sin acceso de quien generó el paquete")));
        excluidos.AddRange(todosDocs.Where(d => !visiblesDoc.Contains(d.Id)).Select(d => new Excluido("Documento", d.Codigo, "Sin acceso de quien generó el paquete")));
        var docs = todosDocs.Where(d => visiblesDoc.Contains(d.Id)).OrderBy(d => d.ExpedienteId).ThenBy(d => d.Folio ?? int.MaxValue).ThenBy(d => d.CreadoEn).ToList();
        var expPorId = expedientes.ToDictionary(e => e.Id);
        var vers = await db.Versiones.AsNoTracking().Where(v => ids.Contains(v.DocumentoId)).OrderBy(v => v.Numero).ToListAsync(ct);
        var ahora = reloj.GetUtcNow();
        var quien = await db.Usuarios.AsNoTracking().Where(u => u.Id == yo).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct) ?? "";

        var temporal = new FileStream(Path.Combine(Path.GetTempPath(), $"sgdi-paquete-{Guid.NewGuid():N}.zip"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        try
        {
            return await LlenarAsync();
        }
        catch
        {
            await temporal.DisposeAsync();
            throw;
        }

        async Task<IResult> LlenarAsync()
        {
        var archivos = new List<ArchivoPaquete>();
        var indice = new StringBuilder();
        indice.AppendLine(Csv(["expediente", "documento", "titulo", "tipo_documental", "serie", "nivel_acceso", "estado", "version", "archivo", "sha256", "bytes", "registrado_en"]));
        await using (var zip = new ZipArchive(temporal, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var d in docs)
            {
                var exp = d.ExpedienteId is { } ei && expPorId.TryGetValue(ei, out var e) ? e : null;
                var carpeta = exp is null ? "documentos-sueltos" : Seguro(exp.Codigo);
                foreach (var v in vers.Where(v => v.DocumentoId == d.Id))
                {
                    if (v.DestruidaEn is not null) { excluidos.Add(new Excluido("Versión", $"{d.Codigo} v{v.Numero}", "Versión destruida")); continue; }
                    var bytes = await versiones.LeerAsync(v, ct);
                    var huella = Convert.ToHexString(SHA256.HashData(bytes));
                    var ruta = $"documentos/{carpeta}/{Seguro(d.Codigo)}_v{v.Numero}_{Seguro(v.NombreArchivo)}";
                    var entrada = zip.CreateEntry(ruta, CompressionLevel.Optimal);
                    await using (var s = await entrada.OpenAsync(ct)) await s.WriteAsync(bytes, ct);
                    archivos.Add(new ArchivoPaquete(ruta, huella, bytes.Length, d.Codigo, v.Numero, exp?.Codigo));
                    indice.AppendLine(Csv([exp?.Codigo, d.Codigo, d.Titulo, d.TipoDocumental, d.Serie ?? exp?.Serie, d.NivelAcceso, d.Estado.ToString(), v.Numero.ToString(CultureInfo.InvariantCulture),
                        ruta, huella, bytes.Length.ToString(CultureInfo.InvariantCulture), d.CreadoEn.ToString("o", CultureInfo.InvariantCulture)]));
                }
            }
            await Escribir(zip, "indice.csv", indice.ToString(), ct);

            var claves = docs.Select(d => d.Id.ToString()).Concat(expedientes.Where(e => visiblesExp.Contains(e.Id)).Select(e => e.Id.ToString())).ToList();
            var eventos = await db.Bitacora.AsNoTracking().Where(b => b.EntidadId != null && claves.Contains(b.EntidadId)).OrderBy(b => b.Id).Take(50_000).ToListAsync(ct);
            var bit = new StringBuilder();
            bit.AppendLine(Csv(["id", "fecha", "categoria", "accion", "resultado", "usuario", "ip", "entidad_tipo", "entidad_id", "descripcion", "secuencia", "huella_previa", "huella"]));
            foreach (var b in eventos)
                bit.AppendLine(Csv([b.Id.ToString(CultureInfo.InvariantCulture), b.Fecha.ToString("o", CultureInfo.InvariantCulture), b.Categoria, b.Accion, b.Resultado.ToString(), b.Usuario,
                    b.Ip, b.EntidadTipo, b.EntidadId, b.Descripcion, b.Secuencia?.ToString(CultureInfo.InvariantCulture), b.HuellaPrevia, b.Huella]));
            await Escribir(zip, "bitacora.csv", bit.ToString(), ct);

            var manifiesto = new
            {
                congelamiento = new { c.Codigo, c.Nombre, c.Referencia, c.Motivo, c.Activo, creadoEn = c.CreadoEn, levantadoEn = c.LevantadoEn },
                generadoEn = ahora, generadoPor = quien, algoritmoHuella = "SHA-256",
                totales = new { expedientes = visiblesExp.Count, documentos = docs.Count, archivos = archivos.Count, bytes = archivos.Sum(a => a.Bytes), eventosBitacora = eventos.Count },
                archivos, excluidos,
            };
            var bytesManifiesto = JsonSerializer.SerializeToUtf8Bytes(manifiesto, Json);
            var huellaManifiesto = Convert.ToHexString(SHA256.HashData(bytesManifiesto));
            var firma = sello.Sellar(bytesManifiesto);
            await Escribir(zip, "manifiesto.json", bytesManifiesto, ct);
            await Escribir(zip, "manifiesto.sello", Encoding.UTF8.GetBytes($"algoritmo: {sello.Algoritmo}\nclave: {sello.ClaveActiva}\nsha256-manifiesto: {huellaManifiesto}\nsello: {firma}\n"), ct);
            var pdf = await CustodiaAsync(parametros, c, quien, ahora, visiblesExp.Count, docs.Count, archivos, excluidos.Count, eventos.Count, huellaManifiesto, sello.Algoritmo, sello.ClaveActiva, ct);
            await Escribir(zip, "cadena-custodia.pdf", pdf, ct);
            await Escribir(zip, "LEAME.txt", $"""
                Paquete del congelamiento legal {c.Codigo} · {c.Nombre}
                Generado el {ahora.ToOffset(TimeSpan.FromHours(-6)):dd/MM/yyyy HH:mm} (hora de Costa Rica) por {quien}.

                - documentos/: los archivos de cada documento retenido, con todas sus versiones.
                - indice.csv: un renglón por archivo, con su huella SHA-256.
                - bitacora.csv: lo que se hizo con cada expediente y documento (eventos encadenados por huella).
                - manifiesto.json: el detalle de todo el paquete; manifiesto.sello lo sella el sistema ({sello.Algoritmo}).
                - cadena-custodia.pdf: la constancia de quién generó el paquete, cuándo y con qué contenido.

                Para comprobar que nada cambió: calcule el SHA-256 de cada archivo y compárelo con el índice, y el SHA-256 de
                manifiesto.json con el de manifiesto.sello. La firma del sello se verifica con la clave pública del sistema.
                """, ct);
        }
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "congelamiento.paquete", Severidad: SeveridadEvento.Alta,
            Descripcion: $"Se generó el paquete de {c.Codigo} ({docs.Count} documentos, {archivos.Count} archivos, {excluidos.Count} excluidos).",
            EntidadTipo: "Congelamiento", EntidadId: id.ToString(), Detalle: new { archivos = archivos.Count, bytes = archivos.Sum(a => a.Bytes) }), ct);
        temporal.Position = 0;
        return Results.File(temporal, "application/zip", $"paquete-{c.Codigo}-{ahora:yyyyMMdd-HHmm}.zip");
        }
    }

    private static Task Escribir(ZipArchive zip, string nombre, string texto, CancellationToken ct) => Escribir(zip, nombre, Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(texto)).ToArray(), ct);

    private static async Task Escribir(ZipArchive zip, string nombre, byte[] bytes, CancellationToken ct)
    {
        var e = zip.CreateEntry(nombre, CompressionLevel.Optimal);
        await using var s = await e.OpenAsync(ct);
        await s.WriteAsync(bytes, ct);
    }

    internal static async Task<byte[]> CustodiaAsync(IServicioParametros parametros, Dominio.Archivo.CongelamientoLegal c, string quien, DateTimeOffset ahora, int expedientes,
        int documentos, IReadOnlyList<ArchivoPaquete> archivos, int excluidos, int eventos, string huellaManifiesto, string algoritmo, string clave, CancellationToken ct)
    {
        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
        var color = await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8";
        var cr = TimeSpan.FromHours(-6);
        var filas = new List<(string, string)>
        {
            ("Congelamiento", $"{c.Codigo} · {c.Nombre}"), ("Referencia", c.Referencia ?? "—"), ("Motivo", c.Motivo),
            ("Estado", c.Activo ? "Vigente" : $"Levantado el {c.LevantadoEn?.ToOffset(cr):dd/MM/yyyy}"),
            ("Generado por", quien), ("Fecha y hora", $"{ahora.ToOffset(cr):dd/MM/yyyy HH:mm:ss} (hora de Costa Rica)"),
            ("Contenido", $"{expedientes} expedientes, {documentos} documentos, {archivos.Count} archivos ({archivos.Sum(a => a.Bytes) / 1024.0 / 1024.0:0.0} MB)"),
            ("Excluidos", excluidos == 0 ? "Ninguno" : $"{excluidos} (detalle en manifiesto.json)"), ("Eventos de bitácora", eventos.ToString(CultureInfo.InvariantCulture)),
            ("SHA-256 del manifiesto", huellaManifiesto), ("Sello del sistema", $"{algoritmo} · clave {clave}"),
        };
        return Document.Create(d => d.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(2, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(9.5f).FontColor("#1f2937"));
            p.Header().PaddingBottom(10).Column(col =>
            {
                if (empresa.Length > 0) col.Item().Text(empresa).FontSize(13).Bold().FontColor(color);
                col.Item().Text("Constancia de cadena de custodia").FontSize(16).SemiBold();
                col.Item().PaddingTop(6).LineHorizontal(1.2f).LineColor(color);
            });
            p.Content().Column(col =>
            {
                col.Spacing(9);
                col.Item().Text("Este paquete contiene copia fiel de los documentos retenidos por el congelamiento legal indicado, tal como constan en el sistema de "
                    + "gestión documental. Cada archivo se identifica por su huella SHA-256; el manifiesto que las reúne está sellado por el sistema.");
                col.Item().Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.ConstantColumn(140); cd.RelativeColumn(); });
                    foreach (var (et, v) in filas)
                    {
                        t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(4).Text(et).FontColor("#6b7280");
                        t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(4).Text(v);
                    }
                });
                col.Item().PaddingTop(4).Text("Archivos").SemiBold();
                col.Item().Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.RelativeColumn(2); cd.ConstantColumn(30); cd.RelativeColumn(5); });
                    foreach (var a in archivos.Take(400))
                    {
                        t.Cell().BorderBottom(0.3f).BorderColor("#eef0f4").PaddingVertical(2).Text(a.Documento).FontSize(8);
                        t.Cell().BorderBottom(0.3f).BorderColor("#eef0f4").PaddingVertical(2).Text($"v{a.Version}").FontSize(8);
                        t.Cell().BorderBottom(0.3f).BorderColor("#eef0f4").PaddingVertical(2).Text(a.Sha256).FontSize(7);
                    }
                });
                if (archivos.Count > 400) col.Item().Text($"… y {archivos.Count - 400} archivos más (ver indice.csv).").FontSize(8).FontColor("#6b7280");
                col.Item().PaddingTop(30).Row(r =>
                {
                    r.RelativeItem().Column(x => { x.Item().LineHorizontal(0.6f); x.Item().Text("Entrega").FontSize(8.5f).FontColor("#6b7280"); });
                    r.ConstantItem(40);
                    r.RelativeItem().Column(x => { x.Item().LineHorizontal(0.6f); x.Item().Text("Recibe").FontSize(8.5f).FontColor("#6b7280"); });
                });
            });
            p.Footer().AlignCenter().Text(t => { t.Span($"{c.Codigo} · página ").FontSize(8).FontColor("#9ca3af"); t.CurrentPageNumber().FontSize(8).FontColor("#9ca3af"); });
        })).GeneratePdf();
    }
}
