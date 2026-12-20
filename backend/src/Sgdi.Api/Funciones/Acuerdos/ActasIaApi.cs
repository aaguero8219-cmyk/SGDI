using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Busqueda;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Ia;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>
/// Importación de actas: la IA lee el acta y propone los acuerdos como borradores. Nada se registra ni se comunica solo:
/// la Secretaría revisa, corrige y acepta. Se guardan el texto enviado y la respuesta, para auditoría.
/// </summary>
public static class ActasIaApi
{
    /// <summary>Máximo de caracteres del acta que se envían.</summary>
    public const int MaxTexto = 60_000;
    private const int MaxBorradores = 100;

    internal const string Instrucciones =
        "Eres un asistente de la Secretaría de un órgano colegiado del sector público costarricense (Concejo Municipal, Junta Directiva o comisión). " +
        "Lee el acta y extrae cada ACUERDO tomado. No inventes nada: si un dato no aparece, usa null. No resumas el texto del acuerdo: cópialo tal cual (la parte resolutiva, «Se acuerda…»). " +
        "Devuelve SOLO un JSON con esta forma: {\"sesion\": {\"numero\": string|null, \"tipo\": \"ordinaria\"|\"extraordinaria\"|null, \"fecha\": \"AAAA-MM-DD\"|null}, " +
        "\"acuerdos\": [{\"articulo\": string|null, \"titulo\": string (máximo 120 caracteres, describe la acción), \"texto\": string, " +
        "\"tipo\": \"ejecucion\"|\"seguimiento_periodico\"|\"informativo\"|\"traslado_comision\", \"unidad_sugerida\": string|null (unidad o dependencia a la que se encarga), " +
        "\"responsable_sugerido\": string|null (persona o cargo, si el acta lo dice), \"plazo_dias\": number|null (solo si el acta fija un plazo en días), " +
        "\"firme\": boolean (true si se declara definitivamente aprobado, firme o con dispensa de trámite), \"votacion\": string|null (por ejemplo «5 votos a favor, 2 en contra»), " +
        "\"confianza\": number entre 0 y 1, \"cita\": string (frase literal breve del acta que respalda el acuerdo)}]}. " +
        "Tipo: «ejecucion» si ordena hacer algo; «seguimiento_periodico» si pide informes periódicos; «informativo» si solo toma nota o da por recibido; «traslado_comision» si traslada a una comisión. " +
        "Los mismos artículos con varios acuerdos se separan. Mociones rechazadas no son acuerdos.";

    public sealed record SolicitudBorrador([MaxLength(20)] string? Articulo, [Required, MaxLength(200)] string Titulo, [Required, MaxLength(20000)] string Texto, TipoAcuerdo Tipo,
        Guid? ResponsableId, [Range(1, 365)] int? PlazoDias, bool Firme, bool Incluir);

    public sealed record SolicitudAceptar([Required] Guid SesionId, [Required, MaxLength(10)] string NivelAcceso);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/actas/importaciones").WithTags("Acuerdos").RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapPost("", Importar).DisableAntiforgery();
        g.MapGet("", Listar);
        g.MapGet("/{id:guid}", Ver);
        g.MapPatch("/{id:guid}/borradores/{bid:guid}", EditarBorrador);
        g.MapPost("/{id:guid}/aceptar", Aceptar);
        g.MapPost("/{id:guid}/descartar", Descartar);
    }

    /// <summary>Borradores validados de la respuesta de la IA; lo que no cumple el esquema se descarta o se corrige.</summary>
    internal sealed record Interpretacion(string? SesionNumero, string? SesionTipo, DateOnly? SesionFecha, List<BorradorAcuerdo> Borradores, int Descartados);

    internal sealed record Persona(Guid Id, string Nombre, Guid? UnidadId);
    internal sealed record UnidadRef(Guid Id, string Codigo, string Nombre);

    /// <summary>Valida el JSON contra el esquema esperado. Nunca confía en la IA: recorta, normaliza y descarta lo incompleto.</summary>
    internal static Interpretacion Interpretar(JsonObject j, Guid importacionId, IReadOnlyList<UnidadRef> unidades, IReadOnlyList<Persona> personas)
    {
        string? Texto(JsonNode? n, int max)
        {
            if (n is not JsonValue v || v.GetValueKind() != JsonValueKind.String) return null;
            var t = v.GetValue<string>().Trim();
            return t.Length == 0 ? null : t.Length > max ? t[..max] : t;
        }
        var sesion = j["sesion"] as JsonObject;
        DateOnly? fecha = DateOnly.TryParseExact(Texto(sesion?["fecha"], 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f) ? f : null;
        var ts = Texto(sesion?["tipo"], 20)?.ToLowerInvariant();
        var tipoSesion = ts is "ordinaria" or "extraordinaria" ? ts : null;
        var lista = new List<BorradorAcuerdo>();
        var descartados = 0;
        if (j["acuerdos"] is JsonArray arr)
            foreach (var n in arr)
            {
                if (n is not JsonObject o || lista.Count >= MaxBorradores) { descartados++; continue; }
                var texto = Texto(o["texto"], 20000);
                var titulo = Texto(o["titulo"], 200) ?? (texto is null ? null : texto.Length > 120 ? texto[..117] + "…" : texto);
                if (texto is null || titulo is null) { descartados++; continue; }
                var tipo = Texto(o["tipo"], 30)?.ToLowerInvariant() switch
                {
                    "seguimiento_periodico" => TipoAcuerdo.SeguimientoPeriodico,
                    "informativo" => TipoAcuerdo.Informativo,
                    "traslado_comision" => TipoAcuerdo.TrasladoComision,
                    _ => TipoAcuerdo.Ejecucion,
                };
                int? plazo = o["plazo_dias"] is JsonValue pv && pv.GetValueKind() == JsonValueKind.Number && pv.TryGetValue<double>(out var pd) && pd is >= 1 and <= 365 ? (int)pd : null;
                var confianza = o["confianza"] is JsonValue cv && cv.GetValueKind() == JsonValueKind.Number && cv.TryGetValue<double>(out var c) ? Math.Clamp(c, 0, 1) : 0.5;
                var unidadTexto = Texto(o["unidad_sugerida"], 200);
                var unidad = unidadTexto is null ? null : unidades.FirstOrDefault(u => Igual(u.Codigo, unidadTexto) || Igual(u.Nombre, unidadTexto))
                    ?? unidades.FirstOrDefault(u => Normal(unidadTexto).Contains(Normal(u.Nombre)) && u.Nombre.Length >= 4);
                var respTexto = Texto(o["responsable_sugerido"], 200);
                var persona = respTexto is null ? null : personas.FirstOrDefault(p => Igual(p.Nombre, respTexto));
                lista.Add(new BorradorAcuerdo
                {
                    ImportacionId = importacionId, Orden = lista.Count + 1, Articulo = Texto(o["articulo"], 20), Titulo = titulo, Texto = texto, Tipo = tipo,
                    UnidadSugeridaId = unidad?.Id ?? persona?.UnidadId, ResponsableId = ReglasAcuerdo.GeneraTareas(tipo) ? persona?.Id : null, PlazoDias = plazo,
                    Firme = o["firme"] is JsonValue fv && fv.GetValueKind() == JsonValueKind.True, Votacion = Texto(o["votacion"], 200), Confianza = Math.Round(confianza, 2),
                    Cita = Texto(o["cita"], 1000), Incluir = true,
                });
            }
        return new Interpretacion(Texto(sesion?["numero"], 20), tipoSesion, fecha, lista, descartados);
    }

    private static bool Igual(string a, string b) => Normal(a) == Normal(b);

    internal static string Normal(string t)
    {
        var d = t.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d) if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private static async Task<IResult> Importar(HttpRequest req, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ClienteIa ia, IServicioParametros parametros,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (!ia.Configurado) return Respuestas.Error("La IA no está configurada: registre los acuerdos a mano o pida a administración que la configure.", 409);
        if (!req.HasFormContentType) return Respuestas.Error("Envíe el acta como formulario multipart.");
        var form = await req.ReadFormAsync(ct);
        if (!Guid.TryParse(form["organoId"], out var organoId)) return Respuestas.Validacion("organoId", "Elija el órgano.");
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        if (!amb.EsSecretaria(organoId)) return Respuestas.Error("Solo la Secretaría del órgano importa sus actas.", 403);
        Guid? sesionId = Guid.TryParse(form["sesionId"], out var sid) && await db.SesionesOrgano.AnyAsync(s => s.Id == sid && s.OrganoId == organoId, ct) ? sid : null;
        string texto, nombre;
        Guid? documentoId = null;
        if (Guid.TryParse(form["documentoId"], out var did))
        {
            var sol = await acceso.SolicitanteAsync(amb.UsuarioId, ct);
            var d = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).FirstOrDefaultAsync(x => x.Id == did, ct);
            if (d is null) return await Documentos.NoVisibleAsync(bitacora, "Documento", did, ct);
            if (!PoliticaIa.Permitido(d.NivelAcceso)) return Respuestas.Error(PoliticaIa.Motivo, 409);
            var ultima = await db.Versiones.AsNoTracking().Where(v => v.DocumentoId == did && v.DestruidaEn == null).MaxAsync(v => (int?)v.Numero, ct);
            texto = await db.Contenidos.AsNoTracking().Where(c => c.DocumentoId == did && c.VersionNumero == ultima && c.Estado == EstadoExtraccion.Extraido)
                .Select(c => c.Texto).FirstOrDefaultAsync(ct) ?? "";
            if (string.IsNullOrWhiteSpace(texto)) return Respuestas.Error("Todavía no se extrajo el texto del acta (o no tiene texto). Intente en unos minutos.", 409);
            nombre = $"{d.Codigo} · {d.Titulo}";
            documentoId = did;
        }
        else
        {
            if (!PoliticaIa.Permitido(form["nivelAcceso"].ToString())) return Respuestas.Error(PoliticaIa.Motivo, 409);
            var archivo = form.Files["archivo"];
            if (archivo is null || archivo.Length == 0) return Respuestas.Validacion("archivo", "Adjunte el acta (PDF o Word) o elija un documento ya registrado.");
            var maxMb = await parametros.EnteroAsync(ClavesParametro.TamanoMaximoMb, 50, ct);
            if (archivo.Length > maxMb * 1024L * 1024L) return Respuestas.Validacion("archivo", $"El archivo supera el máximo de {maxMb} MB.");
            using var ms = new MemoryStream();
            await archivo.CopyToAsync(ms, ct);
            texto = (await Extraccion.ExtraerAsync(ms.ToArray(), archivo.FileName, new HerramientasOcr(null, null, 0), false, ct)).Texto ?? "";
            if (string.IsNullOrWhiteSpace(texto)) return Respuestas.Error("El acta no tiene texto que analizar (por ejemplo, un escaneo sin reconocimiento de texto). Regístrela primero como documento para que se aplique el OCR.", 422);
            nombre = Documentos.NombreSeguro(archivo.FileName);
        }
        var enviado = texto.Length > MaxTexto ? texto[..MaxTexto] : texto;
        var imp = new ImportacionActa { OrganoId = organoId, SesionId = sesionId, DocumentoId = documentoId, NombreArchivo = nombre, ModeloIa = ia.ModeloChat, TextoEnviado = enviado, CreadoPorId = amb.UsuarioId };
        db.ImportacionesActa.Add(imp);
        try
        {
            var j = await ia.JsonAsync(Instrucciones, enviado, ct, 8000);
            imp.RespuestaIa = j.ToJsonString();
            var unidades = await db.Unidades.AsNoTracking().Select(u => new UnidadRef(u.Id, u.Codigo, u.Nombre)).ToListAsync(ct);
            var personas = await db.Usuarios.AsNoTracking().Where(u => u.Activo).Select(u => new Persona(u.Id, u.NombreCompleto, u.UnidadId)).ToListAsync(ct);
            var r = Interpretar(j, imp.Id, unidades, personas);
            imp.SesionDetectada = JsonSerializer.Serialize(new { numero = r.SesionNumero, tipo = r.SesionTipo, fecha = r.SesionFecha, descartados = r.Descartados });
            if (imp.SesionId is null && r.SesionNumero is { } num)
                imp.SesionId = await db.SesionesOrgano.Where(s => s.OrganoId == organoId && s.Numero == num).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
            db.BorradoresAcuerdo.AddRange(r.Borradores);
            imp.Estado = r.Borradores.Count == 0 ? EstadoImportacion.Error : EstadoImportacion.EnRevision;
            if (r.Borradores.Count == 0) imp.Error = "La IA no encontró acuerdos en el acta.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            imp.Estado = EstadoImportacion.Error;
            imp.Error = "La IA no respondió con un resultado válido. Intente de nuevo o registre los acuerdos a mano.";
        }
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "ia.acta", Severidad: SeveridadEvento.Media,
            Descripcion: $"Extracción de acuerdos con IA del acta «{nombre}» (se enviaron {enviado.Length} caracteres).", EntidadTipo: "ImportacionActa", EntidadId: imp.Id.ToString(),
            Detalle: new { modelo = ia.ModeloChat, estado = imp.Estado.ToString() }), ct);
        return Results.Ok(new { imp.Id, imp.Estado, imp.Error });
    }

    private static async Task<IResult> Listar(Guid? organo, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        var organos = amb.OrganosSecretaria.ToArray();
        var q = db.ImportacionesActa.AsNoTracking().Where(i => amb.Admin || organos.Contains(i.OrganoId));
        if (organo is { } o) q = q.Where(i => i.OrganoId == o);
        return Results.Ok(await q.OrderByDescending(i => i.CreadoEn).Take(50)
            .Select(i => new { i.Id, i.OrganoId, i.NombreArchivo, i.Estado, i.Error, i.CreadoEn, borradores = db.BorradoresAcuerdo.Count(b => b.ImportacionId == i.Id) }).ToListAsync(ct));
    }

    private static async Task<(ImportacionActa? Imp, AmbitoAcuerdos Amb, IResult? Error)> CargarAsync(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        var imp = await db.ImportacionesActa.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (imp is null || !amb.EsSecretaria(imp.OrganoId)) return (null, amb, Respuestas.NoEncontrado("La importación"));
        return (imp, amb, null);
    }

    private static async Task<IResult> Ver(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var (imp, _, error) = await CargarAsync(id, http, db, acceso, ct);
        if (imp is null) return error!;
        var borradores = await (from b in db.BorradoresAcuerdo.AsNoTracking()
                                where b.ImportacionId == id
                                orderby b.Orden
                                select new
                                {
                                    b.Id, b.Orden, b.Articulo, b.Titulo, b.Texto, b.Tipo, b.UnidadSugeridaId, unidad = db.Unidades.Where(u => u.Id == b.UnidadSugeridaId).Select(u => u.Nombre).FirstOrDefault(),
                                    b.ResponsableId, responsable = db.Usuarios.Where(u => u.Id == b.ResponsableId).Select(u => u.NombreCompleto).FirstOrDefault(),
                                    b.PlazoDias, b.Firme, b.Votacion, b.Confianza, b.Cita, b.Incluir, b.AcuerdoId,
                                    numero = db.Acuerdos.Where(a => a.Id == b.AcuerdoId).Select(a => a.Numero).FirstOrDefault(),
                                }).ToListAsync(ct);
        return Results.Ok(new { imp.Id, imp.OrganoId, imp.SesionId, imp.NombreArchivo, imp.Estado, imp.Error, imp.ModeloIa, imp.SesionDetectada, imp.CreadoEn, imp.AceptadoEn, borradores });
    }

    private static async Task<IResult> EditarBorrador(Guid id, Guid bid, SolicitudBorrador s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var (imp, _, error) = await CargarAsync(id, http, db, acceso, ct);
        if (imp is null) return error!;
        if (imp.Estado != EstadoImportacion.EnRevision) return Respuestas.Error("La importación ya no está en revisión.", 409);
        var b = await db.BorradoresAcuerdo.FirstOrDefaultAsync(x => x.Id == bid && x.ImportacionId == id, ct);
        if (b is null) return Respuestas.NoEncontrado("El borrador");
        if (b.AcuerdoId is not null) return Respuestas.Error("Este borrador ya se registró como acuerdo.", 409);
        if (s.ResponsableId is { } r && !await db.Usuarios.AnyAsync(u => u.Id == r && u.Activo, ct)) return Respuestas.Validacion("responsableId", "La persona no existe o está inactiva.");
        b.Articulo = string.IsNullOrWhiteSpace(s.Articulo) ? null : s.Articulo.Trim(); b.Titulo = s.Titulo.Trim(); b.Texto = s.Texto.Trim(); b.Tipo = s.Tipo;
        b.ResponsableId = ReglasAcuerdo.GeneraTareas(s.Tipo) ? s.ResponsableId : null; b.PlazoDias = s.PlazoDias; b.Firme = s.Firme; b.Incluir = s.Incluir;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    /// <summary>Registra como acuerdos los borradores marcados. Cada uno pasa por las mismas validaciones que el registro manual.</summary>
    private static async Task<IResult> Aceptar(Guid id, SolicitudAceptar s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioAcuerdos servicio,
        TimeProvider reloj, CancellationToken ct)
    {
        var (imp, amb, error) = await CargarAsync(id, http, db, acceso, ct);
        if (imp is null) return error!;
        if (imp.Estado != EstadoImportacion.EnRevision) return Respuestas.Error("La importación ya no está en revisión.", 409);
        if (!await db.SesionesOrgano.AnyAsync(x => x.Id == s.SesionId && x.OrganoId == imp.OrganoId, ct)) return Respuestas.Validacion("sesionId", "Elija una sesión de este órgano.");
        var borradores = await db.BorradoresAcuerdo.Where(b => b.ImportacionId == id && b.Incluir && b.AcuerdoId == null).OrderBy(b => b.Orden).ToListAsync(ct);
        if (borradores.Count == 0) return Respuestas.Error("No hay borradores marcados para registrar.", 409);
        var errores = new List<object>();
        var creados = 0;
        foreach (var b in borradores)
        {
            if (string.IsNullOrWhiteSpace(b.Articulo)) { errores.Add(new { b.Id, b.Orden, error = "Indique el artículo." }); continue; }
            var (a, _, e) = await servicio.RegistrarAsync(new DatosAcuerdo(imp.OrganoId, s.SesionId, b.Articulo, b.Titulo, b.Texto, null, b.Tipo, null, null, null, b.Votacion,
                b.Firme ? AprobacionAcuerdo.Definitiva : AprobacionAcuerdo.Ordinaria, ReglasAcuerdo.GeneraTareas(b.Tipo) ? PlazoAcuerdo.DiasHabiles : PlazoAcuerdo.SinPlazo,
                b.PlazoDias, null, s.NivelAcceso, b.ResponsableId, null, OrigenAcuerdo.Ia, imp.Id), amb.UsuarioId, ct);
            if (a is null) { errores.Add(new { b.Id, b.Orden, error = e }); continue; }
            b.AcuerdoId = a.Id;
            creados++;
        }
        imp.SesionId = s.SesionId;
        imp.RevisadoPorId = amb.UsuarioId;
        if (errores.Count == 0) { imp.Estado = EstadoImportacion.Aceptada; imp.AceptadoEn = reloj.GetUtcNow(); }
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { creados, errores });
    }

    private static async Task<IResult> Descartar(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var (imp, amb, error) = await CargarAsync(id, http, db, acceso, ct);
        if (imp is null) return error!;
        if (imp.Estado is EstadoImportacion.Aceptada) return Respuestas.Error("La importación ya se aceptó.", 409);
        imp.Estado = EstadoImportacion.Descartada;
        imp.RevisadoPorId = amb.UsuarioId;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
}
