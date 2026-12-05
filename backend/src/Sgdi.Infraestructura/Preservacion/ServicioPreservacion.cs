using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Infraestructura.Preservacion;

/// <summary>
/// Verificación periódica de integridad: cada día, a la hora configurada, descifra y autentica una parte de las versiones
/// (primero las nunca verificadas y luego las que llevan más tiempo sin verificarse), de modo que todo el acervo se revisa
/// dentro del ciclo configurado. Compara la huella SHA-256, identifica el formato (PRONOM) de lo que aún no lo tiene, deja
/// la pasada en la bitácora y avisa a quienes gestionan la preservación si algo cambió.
/// </summary>
public sealed class VerificadorIntegridad(IServiceScopeFactory fabrica, TimeProvider reloj, ILogger<VerificadorIntegridad> log) : BackgroundService
{
    public const string Codigo = "verificacion_integridad";
    /// <summary>Lote mínimo por pasada diaria (aunque el ciclo sea largo).</summary>
    public const int LoteMinimo = 100;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromMinutes(3), ct);
        while (!ct.IsCancellationRequested)
        {
            try { await RevisarAsync(false, null, null, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo en la verificación periódica de integridad."); }
            await Task.Delay(TimeSpan.FromMinutes(15), ct);
        }
    }

    /// <summary>
    /// Corre una pasada. Programada: solo si está activa, ya es la hora y no corrió hoy. Manual: siempre, con el lote indicado.
    /// Devuelve la pasada o null si no correspondía.
    /// </summary>
    public async Task<VerificacionIntegridad?> RevisarAsync(bool manual, Guid? usuario, int? lote, CancellationToken ct)
    {
        await using var alcance = fabrica.CreateAsyncScope();
        var sp = alcance.ServiceProvider;
        var db = sp.GetRequiredService<SgdiDbContext>();
        var parametros = sp.GetRequiredService<IServicioParametros>();
        var ahora = reloj.GetUtcNow();
        if (!manual)
        {
            if (!await parametros.BooleanoAsync(ClavesParametro.PreservacionVerificar, true, ct)) return null;
            TimeZoneInfo zona;
            try { zona = TimeZoneInfo.FindSystemTimeZoneById(await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC"); }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { zona = TimeZoneInfo.Utc; }
            var local = TimeZoneInfo.ConvertTime(ahora, zona);
            if (local.Hour < await parametros.EnteroAsync(ClavesParametro.PreservacionHora, 2, ct)) return null;
            var tarea = await db.Tareas.FirstOrDefaultAsync(t => t.Codigo == Codigo, ct);
            if (tarea is not null && TimeZoneInfo.ConvertTime(tarea.UltimaEjecucion, zona).Date == local.Date) return null;
            if (tarea is null) db.Tareas.Add(tarea = new TareaProgramada { Codigo = Codigo });
            tarea.UltimaEjecucion = ahora;
            await db.SaveChangesAsync(ct);
        }

        var vigentes = db.Versiones.Where(v => v.DestruidaEn == null);
        var total = await vigentes.CountAsync(ct);
        var ciclo = Math.Max(1, await parametros.EnteroAsync(ClavesParametro.PreservacionCicloDias, 90, ct));
        var cuantas = lote ?? Math.Max(LoteMinimo, (int)Math.Ceiling(total / (double)ciclo));
        // Primero lo nunca verificado; luego lo más antiguo (en PostgreSQL los nulos van al final en orden ascendente).
        var ids = await vigentes.OrderBy(v => v.VerificadaEn != null).ThenBy(v => v.VerificadaEn).ThenBy(v => v.CreadoEn)
            .Take(cuantas).Select(v => v.Id).ToListAsync(ct);

        var pasada = new VerificacionIntegridad { Origen = manual ? OrigenVerificacion.Manual : OrigenVerificacion.Programada, SolicitadaPor = usuario, IniciadaEn = ahora };
        db.Verificaciones.Add(pasada);
        await db.SaveChangesAsync(ct);

        var almacenamiento = sp.GetRequiredService<ServicioAlmacenamiento>();
        var abiertos = (await db.FallosIntegridad.Where(f => f.AtendidoEn == null).Select(f => f.VersionId).ToListAsync(ct)).ToHashSet();
        var enRiesgo = 0;
        var alteradas = new List<string>();
        foreach (var id in ids)
        {
            var v = await db.Versiones.Include(x => x.Documento).FirstAsync(x => x.Id == id, ct);
            using var muestra = new MuestraStream();
            string? huella = null, error = null;
            try { huella = await almacenamiento.LeerAsync(v, muestra, ct, usarReplicas: false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { error = Causa(ex); }
            var integra = error is null && string.Equals(huella, v.HuellaSha256, StringComparison.OrdinalIgnoreCase);
            pasada.Revisadas++;
            pasada.Bytes += v.Tamano;
            v.VerificadaEn = reloj.GetUtcNow();
            v.Integra = integra;
            if (integra)
            {
                pasada.Integras++;
                if (v.FormatoPuid is null)
                {
                    var f = IdentificadorFormatos.Identificar(muestra.Inicio, muestra.Final, v.NombreArchivo);
                    v.FormatoPuid = f.Puid; v.FormatoNombre = f.Nombre; v.FormatoVersion = f.Version; v.FormatoRiesgo = f.Riesgo.ToString();
                    pasada.FormatosIdentificados++;
                    if (f.Riesgo == RiesgoFormato.EnRiesgo) enRiesgo++;
                }
            }
            else
            {
                pasada.Alteradas++;
                alteradas.Add($"{v.Documento!.Codigo} v{v.Numero}");
                if (abiertos.Add(v.Id))
                    db.FallosIntegridad.Add(new FalloIntegridad
                    {
                        VerificacionId = pasada.Id, DocumentoId = v.DocumentoId, VersionId = v.Id, CodigoDocumento = v.Documento!.Codigo, Numero = v.Numero,
                        HuellaRegistrada = v.HuellaSha256, HuellaCalculada = huella,
                        Detalle = error is null ? "La huella calculada no coincide con la registrada: el contenido cambió." : $"No se pudo leer el archivo: {Recortar(error, 900)}.",
                        DetectadoEn = reloj.GetUtcNow(),
                    });
            }
            await db.SaveChangesAsync(ct);
            // Sin acumular entidades en memoria: cada versión se guarda y se suelta.
            db.ChangeTracker.Clear();
            db.Attach(pasada);
        }
        pasada.TerminadaEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);

        var bitacora = sp.GetRequiredService<IRegistroBitacora>();
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Auditoria, "preservacion.verificacion",
            pasada.Alteradas > 0 ? ResultadoEvento.Fallo : ResultadoEvento.Exito, pasada.Alteradas > 0 ? SeveridadEvento.Critica : SeveridadEvento.Info,
            $"Verificación de integridad {(manual ? "manual" : "programada")}: {pasada.Revisadas} archivo(s), {pasada.Alteradas} alterado(s)" +
            (pasada.Alteradas > 0 ? $" ({string.Join(", ", alteradas.Take(10))})." : ".") + (pasada.FormatosIdentificados > 0 ? $" {pasada.FormatosIdentificados} formato(s) identificado(s)." : ""),
            "VerificacionIntegridad", pasada.Id.ToString(), new { pasada.Revisadas, pasada.Integras, pasada.Alteradas, pasada.FormatosIdentificados, pasada.Bytes }, usuario), ct);
        var avisos = sp.GetRequiredService<ServicioNotificaciones>();
        if (pasada.Alteradas > 0)
            await avisos.APermisoAsync(Permisos.PreservacionGestionar, new Aviso("preservacion.integridad", $"Integridad: {pasada.Alteradas} archivo(s) alterado(s)",
                $"La verificación encontró cambios en {string.Join(", ", alteradas.Take(5))}{(alteradas.Count > 5 ? "…" : "")}. Restáurelos desde el respaldo.", "/preservacion"), null, ct);
        if (enRiesgo > 0)
            await avisos.APermisoAsync(Permisos.PreservacionGestionar, new Aviso("preservacion.formatos", $"{enRiesgo} archivo(s) en formatos en riesgo",
                "Se identificaron formatos propietarios u obsoletos. Revise el plan de migración.", "/preservacion?pestana=formatos"), null, ct);
        log.LogInformation("Verificación de integridad: {Revisadas} revisadas, {Alteradas} alteradas.", pasada.Revisadas, pasada.Alteradas);
        return pasada;
    }

    private static string Recortar(string t, int n) => t.Length <= n ? t : t[..n];

    /// <summary>Causa legible del fallo, sin rutas ni detalles internos del almacenamiento.</summary>
    internal static string Causa(Exception ex) => ex switch
    {
        FileNotFoundException or DirectoryNotFoundException => "el objeto cifrado ya no existe en el almacenamiento",
        CryptographicException => "el cifrado no se pudo autenticar: el objeto cambió o la clave no corresponde",
        _ when ex.GetType().Name.Contains("NotFound", StringComparison.Ordinal) || ex.Message.Contains("NoSuchKey", StringComparison.Ordinal) => "el objeto cifrado ya no existe en el almacenamiento",
        _ => ex.GetType().Name,
    };
}

/// <summary>Resultado de armar un paquete: cuántos documentos y archivos, cuántos bytes de contenido y la huella del ZIP.</summary>
public sealed record PaqueteArmado(int Expedientes, int Documentos, int Archivos, long Bytes, string Huella, long Tamano, IReadOnlyList<string> Problemas);

/// <summary>
/// Paquete de preservación (AIP/SIP) en BagIt 1.0 (RFC 8493) dentro de un ZIP sin compresión: por cada expediente, sus
/// archivos originales descifrados, un METS (estructura, Dublin Core y la referencia a cada archivo con su SHA-256) y un
/// PREMIS 3 (objetos con huella y formato PRONOM, eventos de ingreso y de verificación, y agentes). El paquete es
/// determinista: con la misma fecha y el mismo contenido produce los mismos bytes, así que su huella se puede volver a
/// comprobar al descargarlo de nuevo.
/// </summary>
public sealed class GeneradorPaquetes(SgdiDbContext db, ServicioAlmacenamiento almacenamiento, IServicioParametros parametros)
{
    private static readonly XNamespace Mets = "http://www.loc.gov/METS/";
    private static readonly XNamespace Xlink = "http://www.w3.org/1999/xlink";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Premis = "http://www.loc.gov/premis/v3";
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    private sealed record Archivo(string Ruta, VersionDocumento V, Documento D, string HuellaCalculada, FormatoIdentificado? Formato);

    /// <summary>Arma el paquete en <paramref name="destino"/> (un flujo con posicionamiento, por ejemplo un archivo temporal).</summary>
    public async Task<PaqueteArmado> EscribirAsync(IReadOnlyList<Guid> expedientes, Stream destino, DateTimeOffset fecha, string identificador, string? descripcion, CancellationToken ct)
    {
        fecha = new DateTimeOffset(fecha.Ticks - fecha.Ticks % TimeSpan.TicksPerSecond, TimeSpan.Zero);
        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa";
        var exps = await db.Expedientes.AsNoTracking().Include(e => e.AreaProductora).Include(e => e.ProcesoProductor).Include(e => e.Unidad)
            .Where(e => expedientes.Contains(e.Id)).OrderBy(e => e.Codigo).ToListAsync(ct);
        var series = await db.Clasificacion.AsNoTracking().ToDictionaryAsync(n => n.Codigo, n => n.Nombre, ct);
        var manifiesto = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var problemas = new List<string>();
        int documentos = 0, archivos = 0;
        long bytes = 0;
        // ZIP con la fecha fija en cada entrada y sin compresión (los PDF e imágenes ya vienen comprimidos): bytes estables.
        using (var zip = new ZipArchive(destino, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8))
        {
            async Task<string> Agregar(string ruta, Func<Stream, Task> escribir, Stream? copia = null)
            {
                var e = zip.CreateEntry($"{identificador}/{ruta}", CompressionLevel.NoCompression);
                e.LastWriteTime = fecha;
                await using var s = e.Open();
                using var h = new FlujoHuella(s, copia);
                await escribir(h);
                return h.Huella();
            }
            Task<string> Texto(string ruta, string contenido) => Agregar(ruta, s => s.WriteAsync(Encoding.UTF8.GetBytes(contenido), ct).AsTask());
            Task<string> Xml(string ruta, XDocument x) => Texto(ruta, "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + x.ToString(SaveOptions.None).Replace("\r\n", "\n") + "\n");

            foreach (var e in exps)
            {
                var docs = await db.Documentos.AsNoTracking().Include(d => d.Versiones).Where(d => d.ExpedienteId == e.Id)
                    .OrderBy(d => d.Folio).ThenBy(d => d.Codigo).ToListAsync(ct);
                var lista = new List<Archivo>();
                foreach (var d in docs)
                {
                    documentos++;
                    foreach (var v in d.Versiones.Where(x => x.DestruidaEn == null).OrderBy(x => x.Numero))
                    {
                        var ruta = $"{e.Codigo}/documentos/{d.Codigo}/v{v.Numero}/{NombreSeguro(v.NombreArchivo)}";
                        string huella;
                        using var muestra = v.FormatoPuid is null ? new MuestraStream() : null;
                        try { huella = await Agregar($"data/{ruta}", async s => await almacenamiento.LeerAsync(v, s, ct), muestra); }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            problemas.Add($"{d.Codigo} v{v.Numero}: {VerificadorIntegridad.Causa(ex)}");
                            continue;
                        }
                        if (!huella.Equals(v.HuellaSha256, StringComparison.OrdinalIgnoreCase)) problemas.Add($"{d.Codigo} v{v.Numero}: la huella no coincide con la registrada.");
                        manifiesto[$"data/{ruta}"] = huella;
                        lista.Add(new Archivo(ruta[(e.Codigo.Length + 1)..], v, d, huella,
                            muestra is null ? null : IdentificadorFormatos.Identificar(muestra.Inicio, muestra.Final, v.NombreArchivo)));
                        archivos++;
                        bytes += v.Tamano;
                    }
                }
                manifiesto[$"data/{e.Codigo}/mets.xml"] = await Xml($"data/{e.Codigo}/mets.xml", MetsDe(e, docs, lista, series, empresa, fecha));
                manifiesto[$"data/{e.Codigo}/premis.xml"] = await Xml($"data/{e.Codigo}/premis.xml", PremisDe(e, lista, empresa, fecha));
            }

            var tags = new SortedDictionary<string, string>(StringComparer.Ordinal)
            {
                ["bagit.txt"] = await Texto("bagit.txt", "BagIt-Version: 1.0\nTag-File-Character-Encoding: UTF-8\n"),
                ["manifest-sha256.txt"] = await Texto("manifest-sha256.txt", string.Concat(manifiesto.Select(m => $"{m.Value.ToLowerInvariant()}  {m.Key}\n"))),
            };
            var info = new StringBuilder()
                .Append("Source-Organization: ").Append(Linea(empresa)).Append('\n')
                .Append("Bagging-Date: ").Append(fecha.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('\n')
                .Append("External-Identifier: ").Append(identificador).Append('\n')
                .Append("External-Description: ").Append(Linea(descripcion ?? $"Paquete de preservación de {exps.Count} expediente(s)")).Append('\n')
                .Append("Bag-Group-Identifier: ").Append(string.Join(", ", exps.Select(x => x.Codigo))).Append('\n')
                .Append("Bag-Count: 1 of 1\n")
                .Append("Bag-Software-Agent: SGDI (BagIt 1.0, METS 1.12, PREMIS 3.0)\n")
                .Append("Internal-Sender-Description: ").Append(Linea($"{exps.Count} expediente(s), {documentos} documento(s), {archivos} archivo(s), {bytes} bytes de contenido")).Append('\n');
            tags["bag-info.txt"] = await Texto("bag-info.txt", info.ToString());
            await Texto("tagmanifest-sha256.txt", string.Concat(tags.Select(m => $"{m.Value.ToLowerInvariant()}  {m.Key}\n")));
        }
        await destino.FlushAsync(ct);
        destino.Position = 0;
        var huellaZip = Convert.ToHexString(await SHA256.HashDataAsync(destino, ct)).ToLowerInvariant();
        var tamano = destino.Length;
        destino.Position = 0;
        return new PaqueteArmado(exps.Count, documentos, archivos, bytes, huellaZip, tamano, problemas);
    }

    private static string Linea(string s) => s.Replace('\r', ' ').Replace('\n', ' ');

    private static string NombreSeguro(string nombre)
    {
        var n = Path.GetFileName(nombre.Replace('\\', '/'));
        foreach (var c in Path.GetInvalidFileNameChars().Concat(['%', ' '])) n = n.Replace(c, '_');
        return string.IsNullOrWhiteSpace(n) ? "archivo.bin" : n.Length > 120 ? n[^120..] : n;
    }

    private static string Iso(DateTimeOffset f) => f.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static XDocument MetsDe(Expediente e, List<Documento> docs, List<Archivo> archivos, Dictionary<string, string> series, string empresa, DateTimeOffset fecha)
    {
        XElement DcDe(params (string Nombre, string? Valor)[] campos)
            => new(Mets + "mdWrap", new XAttribute("MDTYPE", "DC"), new XElement(Mets + "xmlData",
                campos.Where(c => !string.IsNullOrWhiteSpace(c.Valor)).Select(c => new XElement(Dc + c.Nombre, c.Valor))));
        var fechas = docs.Where(d => d.FechaDocumento is not null).Select(d => d.FechaDocumento!.Value).ToList();
        var rango = fechas.Count == 0 ? null : $"{fechas.Min():yyyy-MM-dd}/{fechas.Max():yyyy-MM-dd}";
        var productor = e.AreaProductora?.Nombre ?? e.Unidad?.Nombre ?? empresa;
        var dmd = new List<XElement>
        {
            new(Mets + "dmdSec", new XAttribute("ID", "DMD-EXP"), DcDe(("identifier", e.Codigo), ("title", e.Titulo), ("description", e.Descripcion),
                ("creator", productor), ("subject", e.Serie is null ? null : $"{e.Serie} · {series.GetValueOrDefault(e.Serie, e.Serie)}"), ("date", rango),
                ("type", "Expediente"), ("rights", $"Nivel de acceso: {e.NivelAcceso}"), ("publisher", empresa))),
        };
        dmd.AddRange(docs.Select(d => new XElement(Mets + "dmdSec", new XAttribute("ID", $"DMD-{d.Codigo}"), DcDe(("identifier", d.Codigo), ("title", d.Titulo),
            ("description", d.Asunto), ("creator", d.Remitente), ("contributor", d.Destinatario), ("date", d.FechaDocumento?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("type", d.TipoDocumental), ("subject", d.PalabrasClave), ("rights", $"Nivel de acceso: {d.NivelAcceso}"), ("relation", $"Folio {d.Folio}"),
            ("coverage", d.Estado == EstadoDocumento.Registrado ? null : $"Estado: {d.Estado}")))));
        var archivosPorDoc = archivos.ToLookup(a => a.D.Id);
        return new XDocument(new XElement(Mets + "mets",
            new XAttribute(XNamespace.Xmlns + "mets", Mets), new XAttribute(XNamespace.Xmlns + "xlink", Xlink), new XAttribute(XNamespace.Xmlns + "dc", Dc),
            new XAttribute(XNamespace.Xmlns + "xsi", Xsi),
            new XAttribute(Xsi + "schemaLocation", "http://www.loc.gov/METS/ http://www.loc.gov/standards/mets/mets.xsd"),
            new XAttribute("OBJID", e.Codigo), new XAttribute("LABEL", e.Titulo), new XAttribute("TYPE", "Expediente"), new XAttribute("PROFILE", "SGDI-AIP-1.0"),
            new XElement(Mets + "metsHdr", new XAttribute("CREATEDATE", Iso(fecha)), new XAttribute("RECORDSTATUS", "Complete"),
                new XElement(Mets + "agent", new XAttribute("ROLE", "CREATOR"), new XAttribute("TYPE", "ORGANIZATION"), new XElement(Mets + "name", empresa)),
                new XElement(Mets + "agent", new XAttribute("ROLE", "CREATOR"), new XAttribute("TYPE", "OTHER"), new XAttribute("OTHERTYPE", "SOFTWARE"), new XElement(Mets + "name", "SGDI"))),
            dmd,
            new XElement(Mets + "amdSec", new XAttribute("ID", "AMD-1"),
                new XElement(Mets + "digiprovMD", new XAttribute("ID", "PREMIS-1"),
                    new XElement(Mets + "mdRef", new XAttribute("LOCTYPE", "URL"), new XAttribute("MDTYPE", "PREMIS"), new XAttribute(Xlink + "href", "premis.xml")))),
            new XElement(Mets + "fileSec", new XElement(Mets + "fileGrp", new XAttribute("USE", "original"),
                archivos.Select(a => new XElement(Mets + "file", new XAttribute("ID", Fid(a)), new XAttribute("MIMETYPE", a.V.TipoContenido),
                    new XAttribute("SIZE", a.V.Tamano), new XAttribute("CREATED", Iso(a.V.CreadoEn)), new XAttribute("CHECKSUM", a.V.HuellaSha256.ToLowerInvariant()),
                    new XAttribute("CHECKSUMTYPE", "SHA-256"), new XAttribute("ADMID", "AMD-1"),
                    new XElement(Mets + "FLocat", new XAttribute("LOCTYPE", "URL"), new XAttribute(Xlink + "href", a.Ruta)))))),
            new XElement(Mets + "structMap", new XAttribute("TYPE", "logical"), new XAttribute("LABEL", "Expediente y sus documentos en orden de folio"),
                new XElement(Mets + "div", new XAttribute("TYPE", "Expediente"), new XAttribute("LABEL", e.Titulo), new XAttribute("DMDID", "DMD-EXP"),
                    docs.Select((d, i) => new XElement(Mets + "div", new XAttribute("TYPE", "Documento"), new XAttribute("ORDER", d.Folio ?? i + 1),
                        new XAttribute("LABEL", d.Titulo), new XAttribute("DMDID", $"DMD-{d.Codigo}"),
                        archivosPorDoc[d.Id].Select(a => new XElement(Mets + "fptr", new XAttribute("FILEID", Fid(a))))))))));
    }

    private static string Fid(Archivo a) => $"F-{a.D.Codigo}-v{a.V.Numero}";

    private static XDocument PremisDe(Expediente e, List<Archivo> archivos, string empresa, DateTimeOffset fecha)
    {
        XElement Id(string nombre, string tipo, string valor) => new(Premis + nombre, new XElement(Premis + $"{nombre}Type", tipo), new XElement(Premis + $"{nombre}Value", valor));
        XElement Enlace(string nombre, string tipo, string valor) => new(Premis + nombre, new XElement(Premis + $"{nombre}Type", tipo), new XElement(Premis + $"{nombre}Value", valor));
        var objetos = archivos.Select(a => new XElement(Premis + "object", new XAttribute(Xsi + "type", "premis:file"),
            Id("objectIdentifier", "local", Fid(a)),
            new XElement(Premis + "objectCharacteristics",
                new XElement(Premis + "compositionLevel", 0),
                new XElement(Premis + "fixity", new XElement(Premis + "messageDigestAlgorithm", "SHA-256"),
                    new XElement(Premis + "messageDigest", a.V.HuellaSha256.ToLowerInvariant()), new XElement(Premis + "messageDigestOriginator", "SGDI")),
                new XElement(Premis + "size", a.V.Tamano),
                new XElement(Premis + "format",
                    new XElement(Premis + "formatDesignation", new XElement(Premis + "formatName", a.Formato?.Nombre ?? a.V.FormatoNombre ?? a.V.TipoContenido),
                        (a.Formato?.Version ?? a.V.FormatoVersion) is { } fv ? new XElement(Premis + "formatVersion", fv) : null),
                    (a.Formato?.Puid ?? a.V.FormatoPuid) is { } puid and not "UNKNOWN" ? new XElement(Premis + "formatRegistry", new XElement(Premis + "formatRegistryName", "PRONOM"),
                        new XElement(Premis + "formatRegistryKey", puid), new XElement(Premis + "formatRegistryRole", "specification")) : null)),
            new XElement(Premis + "originalName", a.V.NombreArchivo),
            new XElement(Premis + "storage", new XElement(Premis + "contentLocation", new XElement(Premis + "contentLocationType", "URI"),
                new XElement(Premis + "contentLocationValue", a.Ruta))),
            new XElement(Premis + "significantProperties", new XElement(Premis + "significantPropertiesType", "documento"),
                new XElement(Premis + "significantPropertiesValue", $"{a.D.Codigo} versión {a.V.Numero}")))).ToList();
        var eventos = new List<XElement>();
        XElement Evento(string id, string tipo, DateTimeOffset cuando, string detalle, string resultado, string agente, string? objeto)
            => new(Premis + "event", Id("eventIdentifier", "local", id), new XElement(Premis + "eventType", tipo), new XElement(Premis + "eventDateTime", Iso(cuando)),
                new XElement(Premis + "eventDetailInformation", new XElement(Premis + "eventDetail", detalle)),
                new XElement(Premis + "eventOutcomeInformation", new XElement(Premis + "eventOutcome", resultado)),
                Enlace("linkingAgentIdentifier", "local", agente), objeto is null ? null : Enlace("linkingObjectIdentifier", "local", objeto));
        foreach (var a in archivos)
        {
            eventos.Add(Evento($"E-{Fid(a)}-ingreso", "ingestion", a.V.CreadoEn, $"Registro de la versión {a.V.Numero}, cifrada con {a.V.Algoritmo}; huella SHA-256 calculada al ingresar.", "success", "A-SGDI", Fid(a)));
            if (a.V.VerificadaEn is { } vf)
                eventos.Add(Evento($"E-{Fid(a)}-fijeza", "fixity check", vf, "Descifrado, autenticación y comparación de la huella SHA-256.", a.V.Integra == true ? "success" : "failure", "A-SGDI", Fid(a)));
            if ((a.Formato?.Puid ?? a.V.FormatoPuid) is { } puid)
                eventos.Add(Evento($"E-{Fid(a)}-formato", "format identification", a.Formato is null ? a.V.VerificadaEn ?? a.V.CreadoEn : fecha, $"Identificación por firma interna: {puid}.", "success", "A-SGDI", Fid(a)));
            var coincide = a.HuellaCalculada.Equals(a.V.HuellaSha256, StringComparison.OrdinalIgnoreCase);
            eventos.Add(Evento($"E-{Fid(a)}-fijeza-paquete", "fixity check", fecha, "Descifrado y comparación de la huella SHA-256 al armar el paquete.", coincide ? "success" : "failure", "A-SGDI", Fid(a)));
        }
        eventos.Add(Evento($"E-{e.Codigo}-paquete", "information package creation", fecha, $"Paquete BagIt del expediente {e.Codigo} con METS y PREMIS.", "success", "A-SGDI", null));
        var agentes = new[]
        {
            new XElement(Premis + "agent", Id("agentIdentifier", "local", "A-SGDI"), new XElement(Premis + "agentName", "SGDI"), new XElement(Premis + "agentType", "software")),
            new XElement(Premis + "agent", Id("agentIdentifier", "local", "A-ORG"), new XElement(Premis + "agentName", empresa), new XElement(Premis + "agentType", "organization")),
        };
        return new XDocument(new XElement(Premis + "premis", new XAttribute(XNamespace.Xmlns + "premis", Premis), new XAttribute(XNamespace.Xmlns + "xsi", Xsi),
            new XAttribute(Xsi + "schemaLocation", "http://www.loc.gov/premis/v3 https://www.loc.gov/standards/premis/premis.xsd"), new XAttribute("version", "3.0"),
            objetos, eventos, agentes));
    }
}

/// <summary>Flujo de escritura que calcula el SHA-256 de lo que pasa por él.</summary>
internal sealed class FlujoHuella(Stream destino, Stream? copia = null) : Stream
{
    private readonly IncrementalHash _h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    public string Huella() => Convert.ToHexString(_h.GetHashAndReset()).ToLowerInvariant();
    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    public override void Write(ReadOnlySpan<byte> b) { _h.AppendData(b); copia?.Write(b); destino.Write(b); }
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> b, CancellationToken ct = default) { _h.AppendData(b.Span); copia?.Write(b.Span); await destino.WriteAsync(b, ct); }
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) => WriteAsync(buffer.AsMemory(offset, count), ct).AsTask();
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => destino.Flush();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { if (disposing) _h.Dispose(); base.Dispose(disposing); }
}
