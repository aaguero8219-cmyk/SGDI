using System.Text.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Busqueda;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Ia;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Infraestructura.Digitalizacion;

/// <summary>Una página recibida del agente: la imagen JPEG, su miniatura y si el agente la detectó en blanco.</summary>
public sealed record PaginaRecibida(int Numero, string Archivo, string? Miniatura, bool EnBlanco, int? Dpi);

/// <summary>
/// Procesa las capturas en segundo plano: reconoce el texto (PDF con capa de texto), descarta hojas en blanco, separa los
/// documentos (con IA o por regla) y deja cada uno cifrado como ítem del lote. Las imágenes en claro solo viven en la carpeta
/// temporal mientras dura el proceso.
/// </summary>
public sealed class ProcesadorCapturas(IServiceScopeFactory fabrica, IConfiguration config, TimeProvider reloj, ILogger<ProcesadorCapturas> log) : BackgroundService
{
    public const string Manifiesto = "paginas.json";
    public const string Original = "original.pdf";
    public const int MaxPaginas = 500;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly Channel<Guid> _cola = Channel.CreateUnbounded<Guid>();
    private readonly string? _tesseract = IndexadorContenido.BuscarHerramienta(config["Busqueda:Tesseract"], "tesseract", @"C:\Program Files\Tesseract-OCR");
    private readonly string? _pdftoppm = IndexadorContenido.BuscarHerramienta(config["Busqueda:Pdftoppm"], "pdftoppm", null);

    public string Raiz => config["Digitalizacion:CarpetaTemporal"] is { Length: > 0 } r ? r : Path.Combine(Path.GetTempPath(), "sgdi-capturas");
    public string Carpeta(Guid capturaId) => Path.Combine(Raiz, capturaId.ToString("N"));
    public string CarpetaSesion(Guid sesionId) => Path.Combine(Raiz, "s-" + sesionId.ToString("N"));
    public bool Ocr => _tesseract is not null;

    public void Encolar(Guid capturaId) => _cola.Writer.TryWrite(capturaId);

    public static async Task<List<PaginaRecibida>> LeerManifiestoAsync(string carpeta, CancellationToken ct)
    {
        var ruta = Path.Combine(carpeta, Manifiesto);
        if (!File.Exists(ruta)) return [];
        await using var f = File.OpenRead(ruta);
        return await JsonSerializer.DeserializeAsync<List<PaginaRecibida>>(f, Json, ct) ?? [];
    }

    public static async Task EscribirManifiestoAsync(string carpeta, IReadOnlyList<PaginaRecibida> paginas, CancellationToken ct)
    {
        var tmp = Path.Combine(carpeta, Manifiesto + ".tmp");
        await using (var f = File.Create(tmp)) await JsonSerializer.SerializeAsync(f, paginas, Json, ct);
        File.Move(tmp, Path.Combine(carpeta, Manifiesto), true);
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try { await RecuperarAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "No se pudieron retomar las capturas pendientes."); }
        await foreach (var id in _cola.Reader.ReadAllAsync(ct))
        {
            try { await ProcesarAsync(id, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Falló el procesamiento de la captura {Captura}.", id); }
        }
    }

    /// <summary>Al arrancar: retoma lo que quedó a medias si sus páginas siguen en disco y limpia carpetas huérfanas.</summary>
    private async Task RecuperarAsync(CancellationToken ct)
    {
        await using var alcance = fabrica.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
        var pendientes = await db.Capturas.Where(c => c.Estado == EstadoCaptura.Recibida || c.Estado == EstadoCaptura.Procesando).ToListAsync(ct);
        foreach (var c in pendientes)
        {
            if (Directory.Exists(Carpeta(c.Id))) { c.Estado = EstadoCaptura.Recibida; Encolar(c.Id); }
            else { c.Estado = EstadoCaptura.Error; c.Detalle = "El servidor se reinició antes de procesarla y sus páginas ya no están: vuelva a escanear."; c.TerminadaEn = reloj.GetUtcNow(); }
        }
        await db.SaveChangesAsync(ct);
        if (!Directory.Exists(Raiz)) return;
        var limite = reloj.GetUtcNow().UtcDateTime.AddDays(-1);
        foreach (var d in Directory.GetDirectories(Raiz).Where(d => Path.GetFileName(d).StartsWith("s-", StringComparison.Ordinal) && Directory.GetLastWriteTimeUtc(d) < limite))
            Borrar(d);
    }

    public async Task ProcesarAsync(Guid id, CancellationToken ct)
    {
        await using var alcance = fabrica.CreateAsyncScope();
        var sp = alcance.ServiceProvider;
        var db = sp.GetRequiredService<SgdiDbContext>();
        var captura = await db.Capturas.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (captura is null || captura.Estado is EstadoCaptura.Lista or EstadoCaptura.Error) return;
        var carpeta = Carpeta(id);
        captura.Estado = EstadoCaptura.Procesando;
        await db.SaveChangesAsync(ct);
        try
        {
            var lote = await db.Lotes.Include(l => l.Items).FirstAsync(l => l.Id == captura.LoteId, ct);
            if (lote.Estado != EstadoLote.Abierto) throw new CapturaException("El lote ya no está abierto: la captura no se agregó.");
            var (pdf, paginas, enBlancoDescartadas) = captura.Origen == "pdf"
                ? await DesdePdfAsync(carpeta, ct)
                : await DesdeEscaneoAsync(captura, carpeta, ct);
            captura.Ocr = paginas.Any(p => !string.IsNullOrWhiteSpace(p.Texto));
            captura.PaginasEnBlanco = enBlancoDescartadas;
            if (paginas.Count == 0) throw new CapturaException("Todas las páginas están en blanco.");

            // Separación: por regla, o con IA si el nivel del lote lo permite.
            var ia = sp.GetRequiredService<ClienteIa>();
            var iaPermitida = ia.Configurado && PoliticaIa.Permitido(lote.NivelAcceso);
            var notas = new List<string>();
            List<Tramo>? fijos = captura.Modo == ModoSeparacion.Ia ? null
                : captura.Origen == "pdf" && captura.Modo == ModoSeparacion.HojaSeparadora ? [new Tramo(1, paginas.Count)]
                : SeparadorDocumentos.PorRegla(captura.Modo, captura.Origen == "pdf" ? paginas.Select(_ => false).ToList() : await EnBlancoAsync(carpeta, ct),
                    captura.QuitarEnBlanco, captura.CadaN);
            if (fijos is not null && !SeparadorDocumentos.Validos(fijos, paginas.Count)) fijos = [new Tramo(1, paginas.Count)];
            List<DocumentoDetectado> documentos;
            if (iaPermitida)
            {
                try
                {
                    var tipos = await db.Catalogos.AsNoTracking().Where(c => c.Catalogo == "tipo_documental" && c.Activo && c.Codigo != "IDX" && c.Codigo != "VPU")
                        .OrderBy(c => c.Orden).Select(c => new OpcionTipo(c.Codigo, c.Nombre)).ToListAsync(ct);
                    var contexto = $"{lote.Descripcion}. Tipo predominante del lote: {lote.TipoDocumental}."
                        + (lote.ExpedienteId is { } e ? " Expediente: " + await db.Expedientes.Where(x => x.Id == e).Select(x => x.Codigo + " · " + x.Titulo).FirstOrDefaultAsync(ct) + "." : "");
                    documentos = await SeparadorDocumentos.AnalizarAsync(ia, paginas, tipos, fijos, contexto, DateOnly.FromDateTime(reloj.GetUtcNow().UtcDateTime), ct);
                    captura.UsoIa = true;
                }
                catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
                {
                    log.LogWarning(ex, "La IA no pudo analizar la captura {Captura}.", id);
                    notas.Add("La IA no respondió (" + ItemsLote.Recortar(ex.Message, 150) + "): se separó por regla.");
                    documentos = (fijos ?? [new Tramo(1, paginas.Count)]).Select(t => new DocumentoDetectado(t.Desde, t.Hasta)).ToList();
                }
            }
            else
            {
                if (captura.Modo == ModoSeparacion.Ia)
                    notas.Add(ia.Configurado ? $"La IA no analiza documentos de nivel {lote.NivelAcceso}: quedó como un solo documento." : "La IA no está configurada: quedó como un solo documento.");
                documentos = (fijos ?? [new Tramo(1, paginas.Count)]).Select(t => new DocumentoDetectado(t.Desde, t.Hasta)).ToList();
            }

            // Cada documento, cifrado, como ítem del lote.
            var partes = PdfEscaneo.Dividir(pdf, documentos.Select(d => (d.Desde, d.Hasta)).ToList());
            var almacenamiento = sp.GetRequiredService<ServicioAlmacenamiento>();
            var maxMb = Math.Max(200, await sp.GetRequiredService<IServicioParametros>().EnteroAsync(ClavesParametro.TamanoMaximoMb, 50, ct));
            var existentes = lote.Items.Select(i => (i.HuellaSha256, i.Orden)).ToList();
            var orden = lote.Items.Count == 0 ? 0 : lote.Items.Max(i => i.Orden);
            var marca = reloj.GetUtcNow().ToString("yyyyMMdd-HHmm");
            var creados = 0;
            for (var i = 0; i < documentos.Count; i++)
            {
                var d = documentos[i];
                var (item, error) = await ItemsLote.PrepararAsync(partes[i], $"{lote.Codigo}-{marca}-{i + 1:000}.pdf", "application/pdf", lote, almacenamiento, maxMb, existentes, ct);
                if (item is null) { notas.Add(error!); continue; }
                item.Orden = ++orden;
                item.Titulo = ItemsLote.Recortar(d.Titulo ?? (documentos.Count == 1 ? lote.Descripcion : $"{lote.Descripcion} · págs. {d.Desde}-{d.Hasta}"), 300);
                item.FechaDocumento = d.Fecha;
                item.TipoDocumental = d.TipoDocumental;
                item.Asunto = d.Asunto;
                item.Remitente = d.Remitente;
                item.PalabrasClave = d.PalabrasClave;
                item.SugeridoIa = captura.UsoIa;
                item.ConfianzaIa = captura.UsoIa ? d.Confianza : null;
                item.NotaIa = captura.UsoIa ? d.Nota : null;
                item.CapturaId = captura.Id;
                item.PaginaDesde = d.Desde;
                item.PaginaHasta = d.Hasta;
                if (captura.UsoIa && d.Confianza is < 0.6)
                    item.Alertas = ItemsLote.Recortar(string.Join(" · ", new[] { item.Alertas, "Confianza baja de la IA: revise la separación y los datos" }.Where(x => x is not null)), 500);
                existentes.Add((item.HuellaSha256, item.Orden));
                db.ItemsLote.Add(item);
                creados++;
            }
            captura.Documentos = creados;
            captura.Estado = EstadoCaptura.Lista;
            captura.TerminadaEn = reloj.GetUtcNow();
            captura.Detalle = notas.Count == 0 ? null : ItemsLote.Recortar(string.Join(" ", notas), 1000);
            await db.SaveChangesAsync(ct);

            await sp.GetRequiredService<IRegistroBitacora>().RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "lote.captura",
                Descripcion: $"Captura {(captura.Origen == "pdf" ? "de PDF" : "del escáner")} procesada en el lote {lote.Codigo}: {captura.Paginas} página(s), "
                    + $"{captura.PaginasEnBlanco} en blanco descartada(s), {creados} documento(s){(captura.UsoIa ? " separados y descritos con IA" : "")}.",
                EntidadTipo: "LoteDigitalizacion", EntidadId: lote.Id.ToString(),
                Detalle: new { captura = captura.Id, captura.Modo, captura.Ocr, captura.UsoIa, modelo = captura.UsoIa ? ia.ModeloChat : null }, UsuarioId: captura.UsuarioId), ct);
            await sp.GetRequiredService<ServicioNotificaciones>().AUsuariosAsync([captura.UsuarioId], new Aviso("lote.captura", "Escaneo listo",
                $"{creados} documento(s) agregados al lote {lote.Codigo}. Revise títulos y datos antes de enviarlo a control.", $"/digitalizacion/{lote.Id}"), null, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "La captura {Captura} no se pudo procesar.", id);
            db.ChangeTracker.Clear();
            var c = await db.Capturas.FirstAsync(x => x.Id == id, ct);
            c.Estado = EstadoCaptura.Error;
            c.TerminadaEn = reloj.GetUtcNow();
            c.Detalle = ItemsLote.Recortar(ex is CapturaException ? ex.Message : $"No se pudo procesar: {ex.Message}", 1000);
            await db.SaveChangesAsync(ct);
        }
        finally
        {
            Borrar(carpeta);
        }
    }

    private static async Task<List<bool>> EnBlancoAsync(string carpeta, CancellationToken ct)
        => (await LeerManifiestoAsync(carpeta, ct)).OrderBy(p => p.Numero).Select(p => p.EnBlanco).ToList();

    /// <summary>Páginas del agente: descarta las blancas (si corresponde), arma el PDF (con capa de texto si hay Tesseract).</summary>
    private async Task<(byte[] Pdf, List<PaginaAnalisis> Paginas, int Descartadas)> DesdeEscaneoAsync(CapturaDigitalizacion c, string carpeta, CancellationToken ct)
    {
        var todas = (await LeerManifiestoAsync(carpeta, ct)).OrderBy(p => p.Numero).ToList();
        if (todas.Count == 0) throw new CapturaException("La captura no tiene páginas.");
        var descartar = c.Modo == ModoSeparacion.HojaSeparadora || c.QuitarEnBlanco;
        var conservadas = descartar ? todas.Where(p => !p.EnBlanco).ToList() : todas;
        if (conservadas.Count == 0) return ([], [], todas.Count);
        var rutas = conservadas.Select(p => Path.Combine(carpeta, Path.GetFileName(p.Archivo))).ToList();
        foreach (var r in rutas) if (!File.Exists(r)) throw new CapturaException($"Falta la página {Path.GetFileName(r)}.");
        byte[] pdf;
        List<string> textos;
        var ocr = _tesseract is null ? null : await PdfEscaneo.OcrBuscableAsync(_tesseract, rutas, conservadas[0].Dpi, carpeta, ct);
        if (ocr is { } o) (pdf, textos) = (o.Pdf, o.Textos);
        else
        {
            pdf = PdfEscaneo.DesdeImagenes(conservadas.Select((p, i) => (rutas[i], p.Dpi)).ToList());
            textos = conservadas.Select(_ => "").ToList();
        }
        var paginas = new List<PaginaAnalisis>(conservadas.Count);
        for (var i = 0; i < conservadas.Count; i++)
        {
            var m = conservadas[i].Miniatura is { } nm && File.Exists(Path.Combine(carpeta, Path.GetFileName(nm))) ? await File.ReadAllBytesAsync(Path.Combine(carpeta, Path.GetFileName(nm)), ct) : null;
            paginas.Add(new PaginaAnalisis(i + 1, textos[i], m));
        }
        return (pdf, paginas, todas.Count - conservadas.Count);
    }

    /// <summary>Un PDF con varios documentos: el texto de cada página (o su OCR) y miniaturas para la IA.</summary>
    private async Task<(byte[] Pdf, List<PaginaAnalisis> Paginas, int Descartadas)> DesdePdfAsync(string carpeta, CancellationToken ct)
    {
        var ruta = Path.Combine(carpeta, Original);
        if (!File.Exists(ruta)) throw new CapturaException("Falta el PDF de la captura.");
        var pdf = await File.ReadAllBytesAsync(ruta, ct);
        List<string> textos;
        try { textos = PdfEscaneo.TextoPorPagina(pdf); }
        catch (Exception ex) when (ex is not OperationCanceledException) { throw new CapturaException("El PDF está dañado o protegido: " + ex.Message); }
        if (textos.Count > MaxPaginas) throw new CapturaException($"El PDF tiene {textos.Count} páginas; el máximo por captura es {MaxPaginas}.");
        var miniaturas = new List<string>();
        if (_pdftoppm is not null)
        {
            // Sin capa de texto: se reconoce cada página para que la IA (o quien revisa) sepa qué contiene.
            if (_tesseract is not null && textos.All(string.IsNullOrWhiteSpace))
            {
                var imgs = await PdfEscaneo.RenderizarAsync(_pdftoppm, ruta, Path.Combine(carpeta, "ocr"), textos.Count, ["-r", "150", "-gray"], ct);
                for (var i = 0; i < imgs.Count && i < textos.Count; i++)
                {
                    textos[i] = await PdfEscaneo.OcrImagenAsync(_tesseract, imgs[i], ct);
                    File.Delete(imgs[i]);
                }
            }
            if (textos.Count <= SeparadorDocumentos.MaxImagenesIa)
                miniaturas = await PdfEscaneo.RenderizarAsync(_pdftoppm, ruta, Path.Combine(carpeta, "min"), textos.Count, ["-scale-to", "512", "-jpegopt", "quality=60"], ct);
        }
        var paginas = new List<PaginaAnalisis>(textos.Count);
        for (var i = 0; i < textos.Count; i++)
            paginas.Add(new PaginaAnalisis(i + 1, textos[i], i < miniaturas.Count && miniaturas.Count == textos.Count ? await File.ReadAllBytesAsync(miniaturas[i], ct) : null));
        return (pdf, paginas, 0);
    }

    public static void Borrar(string carpeta)
    {
        try { if (Directory.Exists(carpeta)) Directory.Delete(carpeta, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Un problema de la captura que se muestra tal cual a quien digitaliza.</summary>
public sealed class CapturaException(string mensaje) : Exception(mensaje);
