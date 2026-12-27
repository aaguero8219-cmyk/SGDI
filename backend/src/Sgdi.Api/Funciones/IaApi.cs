using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Busqueda;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Ia;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record SugerenciaIa(string? Titulo, string? Asunto, string? TipoDocumental, string? Serie, string? PalabrasClave, string? Remitente, string? Destinatario,
    DateOnly? FechaDocumento, string? Justificacion, string? NumeroRemitente = null, IReadOnlyList<Guid>? UnidadesDestino = null,
    IReadOnlyDictionary<string, string>? Metadatos = null, IReadOnlyList<ExpedienteSugerido>? Expedientes = null);
/// <summary>Un expediente abierto (que la persona ve) donde probablemente va el documento, con el porqué.</summary>
public sealed record ExpedienteSugerido(Guid Id, string Codigo, string Titulo, string Motivo);

/// <summary>
/// Inteligencia artificial con Azure OpenAI: sugerir la clasificación y los metadatos de un documento, resumirlo y buscar
/// por significado. Solo procesa documentos públicos o de uso interno; cada uso queda en la bitácora con lo que se envió.
/// </summary>
public static class IaApi
{
    private const int MaxTexto = 12000;

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/ia").WithTags("Inteligencia artificial");
        g.MapGet("/estado", Estado).RequierePermiso(Permisos.DocumentosVer);
        g.MapPost("/sugerencias", SugerirArchivo).RequierePermiso(Permisos.DocumentosCrear).DisableAntiforgery();
        g.MapPost("/documentos/{id:guid}/sugerencias", SugerirDocumento).RequierePermiso(Permisos.DocumentosVer);
        g.MapPost("/documentos/{id:guid}/metadatos", SugerirMetadatos).RequierePermiso(Permisos.DocumentosVer);
        g.MapPost("/documentos/{id:guid}/resumen", Resumir).RequierePermiso(Permisos.DocumentosVer);
        g.MapPost("/expedientes/{id:guid}/resumen", ResumirExpediente).RequierePermiso(Permisos.ExpedientesVer);
        g.MapGet("/buscar", Buscar).RequierePermiso(Permisos.DocumentosVer);
    }

    private static async Task<IResult> Estado(ClienteIa ia, SgdiDbContext db, CancellationToken ct)
        => Results.Ok(new
        {
            configurado = ia.Configurado, busquedaSemantica = ia.BusquedaSemantica, niveles = PoliticaIa.Niveles,
            indexados = ia.BusquedaSemantica ? await db.FragmentosSemanticos.Where(f => f.EntidadTipo == FragmentoSemantico.Documento).Select(f => f.EntidadId).Distinct().CountAsync(ct) : 0,
            expedientesIndexados = ia.BusquedaSemantica ? await db.FragmentosSemanticos.CountAsync(f => f.EntidadTipo == FragmentoSemantico.Expediente, ct) : 0,
            pasajes = ia.BusquedaSemantica ? await db.FragmentosSemanticos.CountAsync(ct) : 0,
        });

    // ───────────── Sugerir clasificación ─────────────

    private static async Task<IResult> SugerirArchivo(HttpRequest req, HttpContext http, ClienteIa ia, SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora,
        ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        if (!ia.Configurado) return Respuestas.Error("La IA no está configurada.", 409);
        if (!req.HasFormContentType) return Respuestas.Error("Envíe el archivo como formulario multipart.");
        var form = await req.ReadFormAsync(ct);
        var nivel = form["nivelAcceso"].ToString();
        if (!PoliticaIa.Permitido(nivel)) return Respuestas.Error(PoliticaIa.Motivo, 409);
        var archivo = form.Files["archivo"];
        if (archivo is null || archivo.Length == 0) return Respuestas.Validacion("archivo", "Adjunte el archivo.");
        var maxMb = await parametros.EnteroAsync(ClavesParametro.TamanoMaximoMb, 50, ct);
        if (archivo.Length > maxMb * 1024L * 1024L) return Respuestas.Validacion("archivo", $"El archivo supera el máximo de {maxMb} MB.");
        using var ms = new MemoryStream();
        await archivo.CopyToAsync(ms, ct);
        var texto = (await Extraccion.ExtraerAsync(ms.ToArray(), archivo.FileName, new HerramientasOcr(null, null, 0), false, ct)).Texto;
        if (string.IsNullOrWhiteSpace(texto)) return Respuestas.Error("El archivo no tiene texto que analizar (por ejemplo, una imagen escaneada sin reconocimiento de texto).", 422);
        var tipoDado = form["tipoDocumental"].ToString();
        var s = await SugerirAsync(ia, db, $"Nombre del archivo: {Documentos.NombreSeguro(archivo.FileName)}\n\n{Recortar(texto)}", ct, string.IsNullOrWhiteSpace(tipoDado) ? null : tipoDado);
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var candidatos = await ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), sol)
            .Where(e => e.Estado == EstadoExpediente.Abierto && e.Fase == FaseArchivo.Gestion)
            .OrderByDescending(e => s.Serie != null && e.Serie == s.Serie).ThenByDescending(e => e.CreadoEn)
            .Select(e => new CandidatoExpediente(e.Id, e.Codigo, e.Titulo, e.Descripcion, e.Serie)).Take(400).ToListAsync(ct);
        s = s with { Expedientes = ExpedientesProbables(s, candidatos) };
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "ia.sugerencia",
            Descripcion: $"Sugerencia de clasificación con IA para el archivo {Documentos.NombreSeguro(archivo.FileName)} (nivel {nivel}; se enviaron {Math.Min(texto.Length, MaxTexto)} caracteres).",
            Detalle: new { modelo = ia.ModeloChat }), ct);
        return Results.Ok(s);
    }

    private static async Task<(Documento? Doc, string? Texto, IResult? Error)> TextoDocumentoAsync(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var d = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (d is null) return (null, null, await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct));
        if (!PoliticaIa.Permitido(d.NivelAcceso)) return (d, null, Respuestas.Error(PoliticaIa.Motivo, 409));
        var ultima = await db.Versiones.AsNoTracking().Where(v => v.DocumentoId == id && v.DestruidaEn == null).MaxAsync(v => (int?)v.Numero, ct);
        var texto = await db.Contenidos.AsNoTracking().Where(c => c.DocumentoId == id && c.VersionNumero == ultima && c.Estado == EstadoExtraccion.Extraido)
            .Select(c => c.Texto).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(texto)) return (d, null, Respuestas.Error("Todavía no se extrajo el texto de este documento (o no tiene texto). Intente en unos minutos.", 409));
        return (d, texto, null);
    }

    private static async Task<IResult> SugerirDocumento(Guid id, HttpContext http, ClienteIa ia, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (!ia.Configurado) return Respuestas.Error("La IA no está configurada.", 409);
        var (d, texto, error) = await TextoDocumentoAsync(id, http, db, acceso, bitacora, ct);
        if (error is not null) return error;
        var s = await SugerirAsync(ia, db, $"Título actual: {d!.Titulo}\n\n{Recortar(texto!)}", ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "ia.sugerencia", Descripcion: $"Sugerencia de clasificación con IA para {d.Codigo}.",
            EntidadTipo: "Documento", EntidadId: id.ToString(), Detalle: new { modelo = ia.ModeloChat }), ct);
        return Results.Ok(s);
    }

    public sealed record CandidatoExpediente(Guid Id, string Codigo, string Titulo, string? Descripcion, string? Serie);

    /// <summary>
    /// Los (hasta 3) expedientes abiertos donde más probablemente va un documento: cuenta las palabras con contenido que
    /// comparten el título, asunto, palabras clave y remitente sugeridos con el título y la descripción del expediente, y suma
    /// si es de la misma serie. Exige al menos dos palabras en común, para no proponer por casualidad.
    /// </summary>
    public static IReadOnlyList<ExpedienteSugerido> ExpedientesProbables(SugerenciaIa s, IEnumerable<CandidatoExpediente> candidatos)
    {
        var del = Palabras($"{s.Titulo} {s.Asunto} {s.PalabrasClave} {s.Remitente}");
        if (del.Count == 0) return [];
        return candidatos
            .Select(c =>
            {
                var comunes = del.Intersect(Palabras($"{c.Titulo} {c.Descripcion}")).ToList();
                var mismaSerie = s.Serie is not null && c.Serie == s.Serie;
                return (c, comunes, mismaSerie, puntos: comunes.Count * 2 + (mismaSerie ? 3 : 0));
            })
            .Where(x => x.comunes.Count >= 2)
            .OrderByDescending(x => x.puntos).ThenBy(x => x.c.Codigo, StringComparer.Ordinal)
            .Take(3)
            .Select(x => new ExpedienteSugerido(x.c.Id, x.c.Codigo, x.c.Titulo,
                (x.mismaSerie ? "Misma serie; " : "") + "en común: " + string.Join(", ", x.comunes.Take(5))))
            .ToList();
    }

    private static readonly HashSet<string> Vacias = new(StringComparer.Ordinal)
    {
        "para", "como", "sobre", "entre", "desde", "hasta", "segun", "este", "esta", "estos", "estas", "dicho", "dicha", "donde",
        "cuando", "porque", "pero", "mismo", "misma", "todo", "toda", "todos", "todas", "otro", "otra", "otros", "otras", "solicitud",
        "documento", "oficio", "nota", "respuesta", "atencion", "referencia", "senor", "senora", "municipalidad", "departamento",
    };

    /// <summary>Palabras de 4 letras o más, en minúscula y sin tildes, sin las vacías.</summary>
    public static HashSet<string> Palabras(string texto)
    {
        var limpio = new StringBuilder();
        foreach (var ch in texto.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) limpio.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : ' ');
        return limpio.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length >= 4 && !Vacias.Contains(w)).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Pide la clasificación con los catálogos reales y descarta lo que no exista en ellos.</summary>
    internal static async Task<SugerenciaIa> SugerirAsync(ClienteIa ia, SgdiDbContext db, string documento, CancellationToken ct, string? tipoDado = null)
    {
        var tipos = await db.Catalogos.AsNoTracking().Where(c => c.Catalogo == "tipo_documental" && c.Activo && c.Codigo != "IDX" && c.Codigo != "VPU")
            .Select(c => new { c.Codigo, c.Nombre }).ToListAsync(ct);
        var series = await db.Clasificacion.AsNoTracking().Where(n => n.Activo && n.Tipo != TipoNodoClasificacion.Seccion).OrderBy(n => n.Codigo)
            .Select(n => new { n.Codigo, n.Nombre, n.Descripcion }).Take(300).ToListAsync(ct);
        var instrucciones = new StringBuilder("""
            Eres archivista. Clasifica el documento y propone sus metadatos en español, sin inventar datos que no estén en él.
            Devuelve un JSON con: titulo (breve y descriptivo), asunto (una o dos oraciones), tipoDocumental (un código de la lista),
            serie (un código del cuadro de clasificación), palabrasClave (hasta 6, separadas por coma), remitente, destinatario,
            fechaDocumento (AAAA-MM-DD, la fecha del documento si aparece), justificacion (por qué esa serie, en una oración),
            numeroRemitente (el número o consecutivo que el emisor le dio al documento, p. ej. «DFOE-0123-2026», tal como aparece),
            unidadesDestino (lista de códigos de la lista de unidades a las que va dirigido o que deben atenderlo; vacía si no está claro).
            Usa null en lo que no se pueda determinar.
            """);
        instrucciones.Append("\nTipos documentales: ").AppendJoin("; ", tipos.Select(t => $"{t.Codigo}={t.Nombre}"));
        var unidades = await db.Unidades.AsNoTracking().Where(u => u.Activa).OrderBy(u => u.Codigo).Select(u => new { u.Id, u.Codigo, u.Nombre }).Take(200).ToListAsync(ct);
        instrucciones.Append("\nUnidades: ").AppendJoin("; ", unidades.Select(u => $"{u.Codigo}={u.Nombre}"));
        instrucciones.Append("\nCuadro de clasificación: ").AppendJoin("; ", series.Select(s => $"{s.Codigo}={s.Nombre}" + (s.Descripcion is { Length: > 0 } dsc ? $" ({(dsc.Length > 80 ? dsc[..80] : dsc)})" : "")));
        var j = await ia.JsonAsync(instrucciones.ToString(), documento, ct);
        string? T(string k, int max) => j[k] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? (s.Length > max ? s[..max] : s.Trim()) : null;
        var tipo = T("tipoDocumental", 60);
        var serie = T("serie", 60);
        DateOnly? fecha = DateOnly.TryParseExact(T("fechaDocumento", 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f) ? f : null;
        tipo = tipos.Any(x => x.Codigo == tipo) ? tipo : null;
        // Los datos propios del tipo (n.º de factura, monto…): del tipo que ya eligió la persona o, si no, del sugerido.
        var metadatos = await ExtraerMetadatosAsync(ia, db, tipoDado ?? tipo, documento, ct);
        return new SugerenciaIa(T("titulo", 300), T("asunto", 2000), tipo, series.Any(x => x.Codigo == serie) ? serie : null,
            T("palabrasClave", 500), T("remitente", 250), T("destinatario", 250), fecha, T("justificacion", 500), T("numeroRemitente", 80),
            j["unidadesDestino"] is JsonArray ua ? ua.Select(x => x?.ToString()).Select(c => unidades.FirstOrDefault(u => string.Equals(u.Codigo, c, StringComparison.OrdinalIgnoreCase))?.Id)
                .OfType<Guid>().Distinct().Take(5).ToList() : null, metadatos);
    }

    /// <summary>
    /// Extrae los campos propios del tipo documental. Lo que devuelve la IA pasa por la misma validación que lo escrito a mano
    /// (números, fechas, opciones de lista): lo que no cumple se descarta y la persona lo completa.
    /// </summary>
    internal static async Task<IReadOnlyDictionary<string, string>?> ExtraerMetadatosAsync(ClienteIa ia, SgdiDbContext db, string? tipo, string documento, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(tipo)) return null;
        var campos = await MetadatosApi.CamposAsync(db, tipo, ct);
        if (campos.Count == 0) return null;
        var lista = new StringBuilder();
        foreach (var c in campos)
        {
            var forma = c.Tipo switch
            {
                TipoCampoDocumental.Numero => "número, sin separador de miles y con punto decimal",
                TipoCampoDocumental.Fecha => "fecha AAAA-MM-DD",
                TipoCampoDocumental.SiNo => "«si» o «no»",
                TipoCampoDocumental.Lista => "exactamente una de: " + string.Join(" | ", MetadatosApi.Opciones(c.Opciones)),
                _ => "texto tal como aparece",
            };
            lista.Append(CultureInfo.InvariantCulture, $"\n- {c.Clave}: {c.Etiqueta} ({forma})");
            if (c.Ayuda is { Length: > 0 } a) lista.Append(CultureInfo.InvariantCulture, $" — {a}");
        }
        var j = await ia.JsonAsync("Extrae del documento los siguientes datos. Devuelve un JSON con exactamente estas claves; usa null en lo que no "
            + "aparezca con claridad en el documento (no lo deduzcas ni lo inventes)." + lista, documento, ct, 600);
        var valores = new Dictionary<string, string?>();
        foreach (var c in campos) if (j[c.Clave] is JsonValue v && v.ToString() is { Length: > 0 } t) valores[c.Clave] = t;
        var (validos, _) = MetadatosApi.Normalizar(campos, valores, estricto: false);
        // Para el formulario: fechas en AAAA-MM-DD y números con punto, como los espera la captura.
        return validos.Count == 0 ? null : validos.ToDictionary(v => v.Clave, v => v.Valor);
    }

    // ───────────── Resumen ─────────────

    /// <summary>Propone los campos propios de un documento ya registrado (para completarlos desde su ficha).</summary>
    private static async Task<IResult> SugerirMetadatos(Guid id, HttpContext http, ClienteIa ia, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (!ia.Configurado) return Respuestas.Error("La IA no está configurada.", 409);
        var (d, texto, error) = await TextoDocumentoAsync(id, http, db, acceso, bitacora, ct);
        if (error is not null) return error;
        var m = await ExtraerMetadatosAsync(ia, db, d!.TipoDocumental, $"Título: {d.Titulo}\n\n{Recortar(texto!)}", ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "ia.metadatos", Descripcion: $"Extracción de datos del tipo con IA para {d.Codigo}.",
            EntidadTipo: "Documento", EntidadId: id.ToString(), Detalle: new { modelo = ia.ModeloChat, encontrados = m?.Count ?? 0 }), ct);
        return Results.Ok(m ?? new Dictionary<string, string>());
    }

    private static async Task<IResult> Resumir(Guid id, HttpContext http, ClienteIa ia, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (!ia.Configurado) return Respuestas.Error("La IA no está configurada.", 409);
        var (d, texto, error) = await TextoDocumentoAsync(id, http, db, acceso, bitacora, ct);
        if (error is not null) return error;
        var j = await ia.JsonAsync("""
            Resume el documento en español para una persona que decide si debe leerlo completo. Devuelve un JSON con: resumen (un párrafo
            de hasta 120 palabras), puntos (lista de hasta 5 frases con lo esencial: decisiones, plazos, montos, partes) y fechas (lista de
            fechas importantes con su significado). No agregues nada que no esté en el documento.
            """, $"Título: {d!.Titulo}\n\n{Recortar(texto!)}", ct, 900);
        static IEnumerable<string> Lista(JsonNode? n) => n is JsonArray a ? a.Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).Take(8) : [];
        var resumen = j["resumen"]?.ToString();
        if (string.IsNullOrWhiteSpace(resumen)) return Respuestas.Error("La IA no devolvió un resumen.", 502);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "ia.resumen", Descripcion: $"Resumen con IA de {d.Codigo}.",
            EntidadTipo: "Documento", EntidadId: id.ToString(), Detalle: new { modelo = ia.ModeloChat, caracteres = Math.Min(texto!.Length, MaxTexto) }), ct);
        return Results.Ok(new { resumen, puntos = Lista(j["puntos"]), fechas = Lista(j["fechas"]), modelo = ia.ModeloChat, generadoEn = DateTimeOffset.UtcNow });
    }

    /// <summary>
    /// Resumen del expediente completo: de qué trata, la cronología de lo actuado, las partes y lo que queda pendiente. Usa el
    /// texto de los documentos que la persona puede ver y que la política permite enviar a la IA (públicos o de uso interno);
    /// los demás solo aportan su título, tipo y fecha, y se informa cuántos quedaron fuera.
    /// </summary>
    private static async Task<IResult> ResumirExpediente(Guid id, HttpContext http, ClienteIa ia, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (!ia.Configurado) return Respuestas.Error("La IA no está configurada.", 409);
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var exp = await ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), sol).FirstOrDefaultAsync(e => e.Id == id, ct);
        if (exp is null) return await Documentos.NoVisibleAsync(bitacora, "Expediente", id, ct);
        if (!PoliticaIa.Permitido(exp.NivelAcceso)) return Respuestas.Error(PoliticaIa.Motivo, 409);
        var docs = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(d => d.ExpedienteId == id && d.Estado == EstadoDocumento.Registrado)
            .OrderBy(d => d.Folio ?? int.MaxValue).ThenBy(d => d.CreadoEn)
            .Select(d => new { d.Id, d.Codigo, d.Titulo, d.TipoDocumental, d.NivelAcceso, d.FechaDocumento, d.CreadoEn }).Take(60).ToListAsync(ct);
        if (docs.Count == 0) return Respuestas.Error("El expediente no tiene documentos que pueda ver.", 409);
        var permitidos = docs.Where(d => PoliticaIa.Permitido(d.NivelAcceso)).Select(d => d.Id).ToList();
        var textos = await db.Contenidos.AsNoTracking().Where(c => permitidos.Contains(c.DocumentoId) && c.Estado == EstadoExtraccion.Extraido)
            .Select(c => new { c.DocumentoId, c.VersionNumero, c.Texto }).ToListAsync(ct);
        var porDoc = textos.GroupBy(x => x.DocumentoId).ToDictionary(g => g.Key, g => g.MaxBy(x => x.VersionNumero)!.Texto);
        var presupuesto = Math.Max(600, MaxTexto * 2 / Math.Max(1, porDoc.Count));
        var sb = new StringBuilder($"Expediente {exp.Codigo}: {exp.Titulo}\n\n");
        var omitidos = 0;
        foreach (var d in docs)
        {
            var fecha = (d.FechaDocumento ?? DateOnly.FromDateTime(d.CreadoEn.UtcDateTime)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            sb.Append($"--- {d.Codigo} · {d.TipoDocumental} · {fecha} · {d.Titulo}\n");
            if (!PoliticaIa.Permitido(d.NivelAcceso)) { omitidos++; sb.Append("(contenido reservado: no se envía)\n"); continue; }
            if (porDoc.TryGetValue(d.Id, out var tx) && !string.IsNullOrWhiteSpace(tx)) sb.Append(tx.Length > presupuesto ? tx[..presupuesto] + "…" : tx).Append('\n');
        }
        var entrada = sb.ToString();
        if (entrada.Length > MaxTexto * 2) entrada = entrada[..(MaxTexto * 2)];
        var j = await ia.JsonAsync("""
            Eres archivista y analista. Resume en español el expediente a partir de sus documentos en orden. Devuelve un JSON con:
            resumen (un párrafo de hasta 150 palabras: de qué trata y en qué estado está), cronologia (lista de objetos {fecha, hecho, documento}
            con hasta 12 hitos en orden, usando el código del documento), partes (lista de personas u organizaciones que intervienen, con su papel),
            pendientes (lista de hasta 6 acciones o plazos que aún no se ven cumplidos) y riesgos (lista de hasta 4 alertas: plazos vencidos,
            documentos faltantes o contradicciones). No inventes nada que no esté en los documentos.
            """, entrada, ct, 1400);
        var resumen = j["resumen"]?.ToString();
        if (string.IsNullOrWhiteSpace(resumen)) return Respuestas.Error("La IA no devolvió un resumen.", 502);
        static IEnumerable<string> Lista(JsonNode? n) => n is JsonArray a ? a.Select(x => x is JsonObject o ? string.Join(" — ", o.Select(p => p.Value?.ToString())) : x?.ToString() ?? "").Where(x => x.Length > 0).Take(12) : [];
        var cronologia = j["cronologia"] is JsonArray c ? c.OfType<JsonObject>().Take(12).Select(o => new { fecha = o["fecha"]?.ToString(), hecho = o["hecho"]?.ToString(), documento = o["documento"]?.ToString() }).ToList() : [];
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "ia.resumen_expediente", Descripcion: $"Resumen con IA del expediente {exp.Codigo}.",
            EntidadTipo: "Expediente", EntidadId: id.ToString(), Detalle: new { modelo = ia.ModeloChat, documentos = docs.Count, conTexto = porDoc.Count, omitidos, caracteres = entrada.Length }), ct);
        return Results.Ok(new { resumen, cronologia, partes = Lista(j["partes"]), pendientes = Lista(j["pendientes"]), riesgos = Lista(j["riesgos"]),
            documentos = docs.Count, conTexto = porDoc.Count, omitidos, modelo = ia.ModeloChat, generadoEn = DateTimeOffset.UtcNow });
    }

    // ───────────── Búsqueda por significado ─────────────

    /// <summary>
    /// Compara el vector de la consulta con los de los documentos que la persona puede ver (públicos o de uso interno, con
    /// texto extraído). Devuelve los más parecidos aunque no compartan palabras.
    /// </summary>
    private static async Task<IResult> Buscar(string q, HttpContext http, ClienteIa ia, IndiceVectorial indice, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, CancellationToken ct, int tamano = 20)
    {
        if (!ia.BusquedaSemantica) return Respuestas.Error("La búsqueda por significado no está configurada.", 409);
        if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 3) return Respuestas.Validacion("q", "Escriba al menos tres caracteres.");
        var consulta = (await ia.IncrustarAsync([q.Trim()], ct))[0];
        var cercanos = (await indice.BuscarAsync(consulta, IndexadorSemantico.Modelo(ia), 400, ct)).Where(x => x.EntidadTipo == FragmentoSemantico.Documento)
            .GroupBy(x => x.EntidadId).Select(g => g.First()).ToList();
        var ids = cercanos.Select(x => x.EntidadId).ToList();
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var visibles = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(d => ids.Contains(d.Id))
            .Select(d => new { d.Id, d.Codigo, d.Titulo, d.TipoDocumental, d.NivelAcceso, d.Estado, d.CreadoEn }).ToDictionaryAsync(d => d.Id, ct);
        var versiones = await db.FragmentosSemanticos.AsNoTracking().Where(f => f.EntidadTipo == FragmentoSemantico.Documento && ids.Contains(f.EntidadId))
            .GroupBy(f => f.EntidadId).Select(g => new { g.Key, Version = g.Max(f => f.VersionNumero) }).ToDictionaryAsync(x => x.Key, x => x.Version, ct);
        var mejores = cercanos.Where(x => visibles.ContainsKey(x.EntidadId)).Take(Math.Clamp(tamano, 5, 50))
            .Select(x => visibles[x.EntidadId] is var d ? new { documentoId = d.Id, d.Codigo, d.Titulo, d.TipoDocumental, d.NivelAcceso, d.Estado,
                versionNumero = versiones.GetValueOrDefault(d.Id), d.CreadoEn, puntaje = Math.Round(x.Puntaje, 3) } : null).ToList();
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "ia.busqueda", Descripcion: $"Búsqueda por significado «{(q.Length > 80 ? q[..80] : q)}»: {mejores.Count} resultado(s)."), ct);
        return Results.Ok(new { elementos = mejores, total = mejores.Count, indexados = indice.Cantidad });
    }

    private static string Recortar(string t) => t.Length > MaxTexto ? t[..MaxTexto] : t;
}
