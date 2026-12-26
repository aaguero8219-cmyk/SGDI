using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Ia;
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>
/// Del audio al acta: la grabación de la sesión se transcribe (Azure AI Speech, Azure OpenAI o un servidor propio con
/// Whisper), la IA propone quién es cada voz y en qué artículo va cada intervención, y la Secretaría revisa y corrige
/// antes de incorporarlas. Nada entra al acta sin esa revisión (art. 56.2 LGAP: transcripción literal).
/// </summary>
public static class TranscripcionActasApi
{
    public sealed record SolicitudTranscribir([Required] Guid DocumentoId);
    public sealed record HablanteAsignado([Required, MaxLength(20)] string Hablante, Guid? UsuarioId, [MaxLength(200)] string? Nombre);
    public sealed record TurnoAsignado(int Indice, Guid? PuntoId, [MaxLength(50000)] string? Texto, [MaxLength(20)] string? Hablante);
    public sealed record SolicitudIncorporar(IReadOnlyList<HablanteAsignado> Hablantes, IReadOnlyList<TurnoAsignado> Turnos);

    /// <summary>Formatos que aceptan los tres servicios.</summary>
    private static readonly Dictionary<string, string> Formatos = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp3"] = "audio/mpeg", [".wav"] = "audio/wav", [".m4a"] = "audio/mp4", [".mp4"] = "video/mp4", [".aac"] = "audio/aac", [".ogg"] = "audio/ogg",
        [".opus"] = "audio/ogg", [".oga"] = "audio/ogg", [".webm"] = "audio/webm", [".flac"] = "audio/flac", [".wma"] = "audio/x-ms-wma", [".amr"] = "audio/amr",
        // Video (LGAP art. 56: las sesiones se graban en audio y video). Se guardan como respaldo; la transcripción usa el audio.
        [".mov"] = "video/quicktime", [".avi"] = "video/x-msvideo", [".mkv"] = "video/x-matroska",
    };

    /// <summary>Máximo de una grabación en video (el audio se limita a lo que admite el servicio de transcripción).</summary>
    private const long MaximoVideo = 2L * 1024 * 1024 * 1024 - 64L * 1024 * 1024;

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/acuerdos/sesiones/{sid:guid}").WithTags("Acuerdos · Actas");
        string[] gestion = [Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar];
        g.MapGet("/transcripciones", Listar).RequiereAlgunPermiso(gestion);
        g.MapPost("/grabacion", SubirGrabacion).RequiereAlgunPermiso(gestion).DisableAntiforgery();
        g.MapPost("/transcripciones", Transcribir).RequiereAlgunPermiso(gestion);
        g.MapGet("/transcripciones/{tid:guid}", Ver).RequiereAlgunPermiso(gestion);
        g.MapPost("/transcripciones/{tid:guid}/reintentar", Reintentar).RequiereAlgunPermiso(gestion);
        g.MapPost("/transcripciones/{tid:guid}/ordenar", Ordenar).RequiereAlgunPermiso(gestion);
        g.MapPost("/transcripciones/{tid:guid}/incorporar", Incorporar).RequiereAlgunPermiso(gestion);
        g.MapDelete("/transcripciones/{tid:guid}", Descartar).RequiereAlgunPermiso(gestion);
    }

    // ── Turnos y propuesta (puros, probados) ──

    public sealed record Turno(int Indice, long Inicio, string? Hablante, string Texto);

    /// <summary>
    /// Une los segmentos seguidos de una misma voz (con menos de 4 segundos de silencio entre ellos) en un turno de palabra:
    /// es la unidad que se revisa y que se convierte en una intervención del acta.
    /// </summary>
    public static List<Turno> Turnos(IReadOnlyList<SegmentoTranscrito> segmentos)
    {
        var r = new List<Turno>();
        StringBuilder? texto = null;
        long inicio = 0, fin = 0;
        string? hablante = null;
        foreach (var s in segmentos)
        {
            if (texto is not null && s.Hablante == hablante && s.Inicio - fin < 4000 && texto.Length + s.Texto.Length < 6000)
            {
                texto.Append(' ').Append(s.Texto);
                fin = Math.Max(fin, s.Inicio + s.Duracion);
                continue;
            }
            if (texto is not null) r.Add(new Turno(r.Count, inicio, hablante, texto.ToString()));
            texto = new StringBuilder(s.Texto);
            inicio = s.Inicio; fin = s.Inicio + s.Duracion; hablante = s.Hablante;
        }
        if (texto is not null) r.Add(new Turno(r.Count, inicio, hablante, texto.ToString()));
        return r;
    }

    public static string Marca(long ms)
    {
        var t = TimeSpan.FromMilliseconds(ms);
        return $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
    }

    public sealed record Asistente(Guid? UsuarioId, string Nombre, string? Cargo);
    public sealed record PuntoBreve(Guid Id, string Numero, string Titulo, string? Expositor);

    /// <summary>Lo que la IA propone: la persona de cada voz y el artículo de cada turno (null = antes del primer artículo).</summary>
    public sealed record Propuesta(Dictionary<string, Asistente?> Hablantes, List<Guid?> Puntos, bool PorIa);

    public static Propuesta PropuestaVacia(int turnos) => new([], Enumerable.Repeat<Guid?>(null, turnos).ToList(), false);

    /// <summary>Datos para la IA: asistentes (A1…), artículos (P1…) y turnos (T0…) con su voz y el inicio de lo que dijeron.</summary>
    public static string DatosParaIa(IReadOnlyList<Turno> turnos, IReadOnlyList<Asistente> asistentes, IReadOnlyList<PuntoBreve> puntos)
    {
        var porTurno = turnos.Count switch { > 1500 => 90, > 700 => 140, _ => 220 };
        var sb = new StringBuilder("ASISTENTES:\n");
        for (var i = 0; i < asistentes.Count; i++) sb.Append($"A{i + 1}: {asistentes[i].Nombre}{(asistentes[i].Cargo is { Length: > 0 } c ? $" ({c})" : "")}\n");
        sb.Append("\nARTÍCULOS DEL ORDEN DEL DÍA (en orden):\n");
        for (var i = 0; i < puntos.Count; i++) sb.Append($"P{i + 1}: artículo {puntos[i].Numero}. {puntos[i].Titulo}{(puntos[i].Expositor is { Length: > 0 } e ? $" — expone {e}" : "")}\n");
        sb.Append("\nTURNOS DE PALABRA:\n");
        foreach (var t in turnos)
        {
            var x = t.Texto.Length > porTurno ? t.Texto[..porTurno] + "…" : t.Texto;
            sb.Append($"T{t.Indice} [{Marca(t.Inicio)}] voz {t.Hablante ?? "?"}: {x.Replace('\n', ' ')}\n");
        }
        return sb.ToString();
    }

    public const string InstruccionesIa = """
        Eres asistente de la Secretaría de un órgano colegiado del sector público costarricense y ordenas la transcripción
        automática de una sesión para redactar el acta. Recibes los asistentes (A1…), los artículos del orden del día (P1…, en
        el orden en que se trataron) y los turnos de palabra (T0…) con la voz que los dijo según el reconocimiento de voces.
        1) Identifica a qué asistente corresponde cada voz, por cómo se nombran entre sí («tiene la palabra don…», «gracias,
           señora Presidenta»), por el cargo (quien preside abre y cierra la sesión y somete a votación) y por quién expone cada
           punto. Si no hay indicios suficientes para una voz, no la asignes.
        2) Indica en qué turno empieza cada artículo (cuando la Presidencia lo anuncia o se empieza a tratar el tema). Los
           artículos van en orden y no se repiten; omite los que no se trataron.
        Responde con este JSON y nada más:
        {"voces":[{"voz":"1","asistente":"A3"}],"articulos":[{"articulo":"P1","turno":0}]}
        """;

    /// <summary>Convierte la respuesta de la IA en la propuesta, descartando lo que no cuadre (índices inexistentes, desorden).</summary>
    public static Propuesta LeerPropuesta(JsonObject j, IReadOnlyList<Turno> turnos, IReadOnlyList<Asistente> asistentes, IReadOnlyList<PuntoBreve> puntos)
    {
        static int? Indice(JsonNode? n, char prefijo)
        {
            var s = n is JsonValue v && v.TryGetValue<string>(out var t) ? t.Trim() : n is JsonValue w && w.TryGetValue<int>(out var i) ? i.ToString(CultureInfo.InvariantCulture) : null;
            if (string.IsNullOrEmpty(s)) return null;
            if (char.ToUpperInvariant(s[0]) == prefijo) s = s[1..];
            return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var r) ? r : null;
        }
        var voces = turnos.Select(t => t.Hablante).Where(h => h is not null).ToHashSet();
        var hablantes = new Dictionary<string, Asistente?>();
        foreach (var v in j["voces"]?.AsArray() ?? [])
        {
            var voz = v?["voz"] is JsonValue jv ? (jv.TryGetValue<string>(out var s) ? s : jv.TryGetValue<int>(out var n) ? n.ToString(CultureInfo.InvariantCulture) : null) : null;
            if (voz is null || !voces.Contains(voz) || Indice(v!["asistente"], 'A') is not { } a || a < 1 || a > asistentes.Count) continue;
            hablantes[voz] = asistentes[a - 1];
        }
        var inicios = new List<(int Turno, Guid Punto)>();
        var ultimoPunto = 0;
        var ultimoTurno = -1;
        foreach (var a in (j["articulos"]?.AsArray() ?? []).Select(x => (P: Indice(x?["articulo"], 'P'), T: Indice(x?["turno"], 'T'))).Where(x => x.P is not null && x.T is not null).OrderBy(x => x.T))
        {
            if (a.P!.Value <= ultimoPunto || a.P > puntos.Count || a.T!.Value < 0 || a.T >= turnos.Count || a.T <= ultimoTurno) continue;
            inicios.Add((a.T.Value, puntos[a.P.Value - 1].Id));
            ultimoPunto = a.P.Value; ultimoTurno = a.T.Value;
        }
        var lista = new List<Guid?>(turnos.Count);
        Guid? actual = null;
        var k = 0;
        for (var i = 0; i < turnos.Count; i++)
        {
            while (k < inicios.Count && inicios[k].Turno == i) actual = inicios[k++].Punto;
            lista.Add(actual);
        }
        return new Propuesta(hablantes, lista, true);
    }

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static List<SegmentoTranscrito> Segmentos(TranscripcionSesion t)
        => t.Segmentos is { Length: > 0 } s ? JsonSerializer.Deserialize<List<SegmentoTranscrito>>(s, Json) ?? [] : [];

    // ── Endpoints ──

    private static async Task<IResult> Listar(Guid sid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ClienteTranscripcion cliente, ClienteIa ia, CancellationToken ct)
    {
        var (ctx, error) = await ActasApi.CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        var grabaciones = await (from x in db.DocumentosSesion.AsNoTracking()
                                 join d in db.Documentos.AsNoTracking() on x.DocumentoId equals d.Id
                                 where x.SesionId == sid && x.Tipo == TipoDocumentoSesion.Grabacion
                                 orderby x.CreadoEn
                                 select new
                                 {
                                     d.Id, d.Codigo, d.Titulo, d.NivelAcceso,
                                     version = db.Versiones.Where(v => v.DocumentoId == d.Id && v.DestruidaEn == null).OrderByDescending(v => v.Numero)
                                         .Select(v => new { v.NombreArchivo, v.TipoContenido, v.Tamano }).FirstOrDefault(),
                                 }).ToListAsync(ct);
        var lista = await db.TranscripcionesSesion.AsNoTracking().Where(t => t.SesionId == sid).OrderByDescending(t => t.CreadoEn)
            .Select(t => new { t.Id, t.DocumentoId, t.Proveedor, t.Estado, t.Error, t.Intentos, t.DuracionSegundos, t.CreadoEn, t.IniciadoEn, t.TerminadoEn, conPropuesta = t.Propuesta != null })
            .ToListAsync(ct);
        return Results.Ok(new
        {
            configurado = cliente.Configurado,
            proveedor = cliente.Proveedor,
            maximoMb = cliente.Maximo / (1024 * 1024),
            ia = ia.Configurado,
            redactable = ctx.Redactable && ctx.Sesion.Estado is not (EstadoSesionOrgano.Programada or EstadoSesionOrgano.Convocada),
            formatos = Formatos.Keys,
            grabaciones = grabaciones.Select(x => new
            {
                documentoId = x.Id, x.Codigo, x.Titulo, archivo = x.version?.NombreArchivo, tipoContenido = x.version?.TipoContenido, tamano = x.version?.Tamano,
                permitido = PermitidoEnviar(cliente.Proveedor, x.NivelAcceso),
            }),
            transcripciones = lista,
        });
    }

    /// <summary>Lo confidencial y lo restringido no sale de la institución: solo un servidor propio lo puede transcribir.</summary>
    private static bool PermitidoEnviar(ProveedorTranscripcion p, string nivel) => p == ProveedorTranscripcion.ServidorPropio || PoliticaIa.Permitido(nivel);

    private static async Task<IResult> SubirGrabacion(Guid sid, IFormFile archivo, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas,
        ClienteTranscripcion cliente, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (ctx, error) = await ActasApi.CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        var ext = Path.GetExtension(archivo.FileName);
        if (!Formatos.TryGetValue(ext, out var tipo)) return Respuestas.Validacion("archivo", $"Formato no admitido. Use {string.Join(", ", Formatos.Keys)}.");
        if (archivo.Length == 0) return Respuestas.Validacion("archivo", "El archivo está vacío.");
        var esVideo = tipo.StartsWith("video/", StringComparison.Ordinal);
        if (archivo.Length > (esVideo ? MaximoVideo : ClienteTranscripcion.MaximoSpeech))
            return Respuestas.Validacion("archivo", esVideo ? "El video supera los 2 GB: divídalo en partes." : "La grabación supera los 500 MB: divídala en partes o comprímala (MP3 mono de 64 kbps alcanza para la voz).");
        var s = ctx.Sesion;
        var o = ctx.Organo;
        // La grabación es apoyo para redactar: no entra en el expediente de la sesión (NTN-006 5.6); queda ligada a la sesión y pasa a valoración documental.
        var tipoSesion = s.Tipo == TipoSesionOrgano.Ordinaria ? "ordinaria" : "extraordinaria";
        var nombre = Path.GetFileName(archivo.FileName);
        if (nombre.Length > 200) nombre = nombre[..(200 - ext.Length)] + ext;
        Dominio.Documentos.Documento doc;
        await using (var flujo = archivo.OpenReadStream())
            doc = await actas.GuardarGrabacionAsync(flujo, nombre, tipo, $"Grabación de la sesión {tipoSesion} {o.Codigo}-{s.Numero}",
                $"Grabación de la sesión {tipoSesion} {s.Numero} del {o.Nombre}, del {s.Fecha:dd/MM/yyyy}.", s.Fecha, null, o.UnidadSecretariaId, ctx.Ambito.UsuarioId, ct);
        db.DocumentosSesion.Add(new DocumentoSesion { SesionId = s.Id, DocumentoId = doc.Id, Tipo = TipoDocumentoSesion.Grabacion, VinculadoPorId = ctx.Ambito.UsuarioId });
        await db.SaveChangesAsync(ct);
        await ActasApi.BitacoraAsync(bitacora, "sesion.grabacion", $"Se agregó la grabación {doc.Codigo} a la sesión {o.Codigo}-{s.Numero}.", s, ct);
        Guid? transcripcion = null;
        if (cliente.Configurado && archivo.Length <= cliente.Maximo && tipo is not ("video/quicktime" or "video/x-msvideo" or "video/x-matroska")) transcripcion = await CrearAsync(db, s, doc.Id, cliente.Proveedor, ctx.Ambito.UsuarioId, ct);
        return Results.Ok(new { documentoId = doc.Id, doc.Codigo, transcripcionId = transcripcion });
    }

    private static async Task<Guid> CrearAsync(SgdiDbContext db, SesionOrgano s, Guid documentoId, ProveedorTranscripcion p, Guid usuarioId, CancellationToken ct)
    {
        var t = new TranscripcionSesion { SesionId = s.Id, DocumentoId = documentoId, Proveedor = p, Estado = EstadoTranscripcion.Pendiente, SolicitadoPorId = usuarioId };
        db.TranscripcionesSesion.Add(t);
        await db.SaveChangesAsync(ct);
        ProcesadorTranscripciones.Despertar();
        return t.Id;
    }

    private static async Task<IResult> Transcribir(Guid sid, SolicitudTranscribir sol, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ClienteTranscripcion cliente,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (ctx, error) = await ActasApi.CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        if (!cliente.Configurado) return Respuestas.Error("La transcripción no está configurada: Administración › Integraciones › Transcripción de audio.", 409);
        var doc = await (from x in db.DocumentosSesion.AsNoTracking()
                         join d in db.Documentos.AsNoTracking() on x.DocumentoId equals d.Id
                         where x.SesionId == sid && x.DocumentoId == sol.DocumentoId && x.Tipo == TipoDocumentoSesion.Grabacion
                         select d).FirstOrDefaultAsync(ct);
        if (doc is null) return Respuestas.NoEncontrado("La grabación");
        if (!PermitidoEnviar(cliente.Proveedor, doc.NivelAcceso))
            return Respuestas.Error("La grabación es confidencial o restringida y no se envía a servicios externos: solo un servidor propio la puede transcribir.", 409);
        var v = await db.Versiones.AsNoTracking().Where(x => x.DocumentoId == doc.Id && x.DestruidaEn == null).OrderByDescending(x => x.Numero).FirstOrDefaultAsync(ct);
        if (v is null) return Respuestas.Error("La grabación no tiene archivo.", 409);
        if (v.Tamano > cliente.Maximo)
            return Respuestas.Error($"La grabación pesa {v.Tamano / (1024 * 1024)} MB y el servicio configurado acepta hasta {cliente.Maximo / (1024 * 1024)} MB. Use Azure AI Speech o divida el audio.", 409);
        if (await db.TranscripcionesSesion.AnyAsync(t => t.SesionId == sid && t.DocumentoId == doc.Id && (t.Estado == EstadoTranscripcion.Pendiente || t.Estado == EstadoTranscripcion.Procesando), ct))
            return Respuestas.Error("Esa grabación ya se está transcribiendo.", 409);
        var id = await CrearAsync(db, ctx.Sesion, doc.Id, cliente.Proveedor, ctx.Ambito.UsuarioId, ct);
        await ActasApi.BitacoraAsync(bitacora, "sesion.transcripcion", $"Se pidió la transcripción de la grabación {doc.Codigo} ({cliente.Proveedor}).", ctx.Sesion, ct);
        return Results.Ok(new { id });
    }

    private static async Task<(TranscripcionSesion? T, ActasApi.Contexto? Ctx, IResult? Error)> CargarAsync(Guid sid, Guid tid, HttpContext http, SgdiDbContext db,
        ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var (ctx, error) = await ActasApi.CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return (null, null, error);
        var t = await db.TranscripcionesSesion.FirstOrDefaultAsync(x => x.Id == tid && x.SesionId == sid, ct);
        return t is null ? (null, null, Respuestas.NoEncontrado("La transcripción")) : (t, ctx, null);
    }

    private static async Task<IResult> Ver(Guid sid, Guid tid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var (t, _, error) = await CargarAsync(sid, tid, http, db, acceso, ct);
        if (t is null) return error!;
        var turnos = Turnos(Segmentos(t));
        var p = t.Propuesta is { Length: > 0 } x ? JsonSerializer.Deserialize<Propuesta>(x, Json) : null;
        if (p is null || p.Puntos.Count != turnos.Count) p = PropuestaVacia(turnos.Count);
        var voces = turnos.GroupBy(u => u.Hablante ?? "?").Select(gr => new
        {
            hablante = gr.Key,
            turnos = gr.Count(),
            asignado = p.Hablantes.GetValueOrDefault(gr.Key),
            muestra = Recorte(gr.OrderByDescending(u => u.Texto.Length).First().Texto, 220),
        }).OrderBy(v => int.TryParse(v.hablante, out var n) ? n : int.MaxValue).ThenBy(v => v.hablante);
        return Results.Ok(new
        {
            t.Id, t.DocumentoId, t.Proveedor, t.Estado, t.Error, t.DuracionSegundos, t.TerminadoEn, porIa = p.PorIa,
            voces,
            turnos = turnos.Select(u => new { u.Indice, u.Inicio, marca = Marca(u.Inicio), hablante = u.Hablante ?? "?", u.Texto, puntoId = p.Puntos[u.Indice] }),
        });
    }

    private static string Recorte(string t, int n) => t.Length > n ? t[..n] + "…" : t;

    private static async Task<IResult> Reintentar(Guid sid, Guid tid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var (t, _, error) = await CargarAsync(sid, tid, http, db, acceso, ct);
        if (t is null) return error!;
        if (t.Estado != EstadoTranscripcion.Error) return Respuestas.Error("Solo se reintenta una transcripción que falló.", 409);
        t.Estado = EstadoTranscripcion.Pendiente; t.Error = null; t.Intentos = 0;
        await db.SaveChangesAsync(ct);
        ProcesadorTranscripciones.Despertar();
        return Results.NoContent();
    }

    private static async Task<IResult> Ordenar(Guid sid, Guid tid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ClienteIa ia, ILoggerFactory log, CancellationToken ct)
    {
        var (t, _, error) = await CargarAsync(sid, tid, http, db, acceso, ct);
        if (t is null) return error!;
        if (t.Estado != EstadoTranscripcion.Lista) return Respuestas.Error("Solo se ordena una transcripción lista para revisar.", 409);
        if (!ia.Configurado) return Respuestas.Error("La IA no está configurada (Integraciones › Inteligencia artificial): asigne las voces y los artículos a mano.", 409);
        var motivo = await ProponerAsync(db, ia, t, log.CreateLogger("Transcripcion"), ct);
        if (motivo is not null) return Respuestas.Error(motivo, 409);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    /// <summary>Pide a la IA la propuesta (voces y artículos) y la guarda en la transcripción. Devuelve el motivo si no se pudo.</summary>
    internal static async Task<string?> ProponerAsync(SgdiDbContext db, ClienteIa ia, TranscripcionSesion t, ILogger log, CancellationToken ct)
    {
        var nivel = await db.Documentos.AsNoTracking().Where(d => d.Id == t.DocumentoId).Select(d => d.NivelAcceso).FirstOrDefaultAsync(ct);
        if (nivel is null || !PoliticaIa.Permitido(nivel)) return PoliticaIa.Motivo;
        var turnos = Turnos(Segmentos(t));
        if (turnos.Count == 0) return "La transcripción no tiene texto.";
        var asistentes = await db.AsistentesSesion.AsNoTracking().Where(a => a.SesionId == t.SesionId && a.Estado == EstadoAsistencia.Presente)
            .OrderBy(a => a.Orden).ThenBy(a => a.Nombre).Select(a => new Asistente(a.UsuarioId, a.Nombre, a.Cargo)).ToListAsync(ct);
        var puntos = await db.PuntosSesion.AsNoTracking().Where(p => p.SesionId == t.SesionId && p.Estado != EstadoPunto.Retirado).OrderBy(p => p.Orden)
            .Select(p => new PuntoBreve(p.Id, p.Numero, p.Titulo, p.Expositor)).ToListAsync(ct);
        if (puntos.Count == 0) return "La sesión no tiene puntos en el orden del día.";
        try
        {
            var j = await ia.JsonAsync(InstruccionesIa, DatosParaIa(turnos, asistentes, puntos), ct, 4000);
            t.Propuesta = JsonSerializer.Serialize(LeerPropuesta(j, turnos, asistentes, puntos), Json);
            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
        {
            log.LogWarning(ex, "No se pudo ordenar la transcripción {Id} con IA.", t.Id);
            return $"La IA no pudo ordenar la transcripción: {ex.Message}";
        }
    }

    private static async Task<IResult> Incorporar(Guid sid, Guid tid, SolicitudIncorporar sol, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (t, ctx, error) = await CargarAsync(sid, tid, http, db, acceso, ct);
        if (t is null) return error!;
        if (t.Estado != EstadoTranscripcion.Lista) return Respuestas.Error("La transcripción no está lista para incorporar.", 409);
        if (!ctx!.Redactable || ctx.Sesion.Estado is EstadoSesionOrgano.Programada or EstadoSesionOrgano.Convocada)
            return Respuestas.Error("Las intervenciones se incorporan al redactar el acta, antes de su aprobación.", 409);
        var turnos = Turnos(Segmentos(t)).ToDictionary(u => u.Indice);
        var puntos = await db.PuntosSesion.AsNoTracking().Where(p => p.SesionId == sid).Select(p => p.Id).ToListAsync(ct);
        var usuarios = await db.AsistentesSesion.AsNoTracking().Where(a => a.SesionId == sid && a.UsuarioId != null).Select(a => a.UsuarioId!.Value).ToListAsync(ct);
        var voces = sol.Hablantes.GroupBy(h => h.Hablante).ToDictionary(gr => gr.Key, gr => gr.First());
        var orden = (await db.IntervencionesPunto.Where(i => puntos.Contains(i.PuntoId)).GroupBy(i => i.PuntoId).Select(gr => new { gr.Key, Max = gr.Max(i => i.Orden) })
            .ToListAsync(ct)).ToDictionary(x => x.Key, x => x.Max);
        var agregadas = 0;
        foreach (var e in sol.Turnos.OrderBy(x => x.Indice))
        {
            if (e.PuntoId is not { } pid || !puntos.Contains(pid) || !turnos.TryGetValue(e.Indice, out var turno)) continue;
            var texto = (e.Texto ?? turno.Texto).Trim();
            if (texto.Length == 0) continue;
            var voz = e.Hablante ?? turno.Hablante ?? "?";
            var h = voces.GetValueOrDefault(voz);
            var nombre = h?.Nombre?.Trim() is { Length: > 0 } n ? n : $"Persona sin identificar (voz {voz})";
            var uid = h?.UsuarioId is { } u && usuarios.Contains(u) ? u : (Guid?)null;
            orden[pid] = orden.GetValueOrDefault(pid) + 1;
            db.IntervencionesPunto.Add(new IntervencionPunto { PuntoId = pid, Orden = orden[pid], UsuarioId = uid, Orador = nombre, Texto = texto, MarcaTiempo = Marca(turno.Inicio) });
            agregadas++;
        }
        if (agregadas == 0) return Respuestas.Validacion("turnos", "Asigne al menos un turno a un artículo.");
        t.Estado = EstadoTranscripcion.Incorporada;
        await db.SaveChangesAsync(ct);
        await ActasApi.BitacoraAsync(bitacora, "acta.transcripcion_incorporada",
            $"Se incorporaron {agregadas} intervenciones desde la transcripción de la grabación, revisadas por la Secretaría.", ctx.Sesion, ct);
        return Results.Ok(new { agregadas });
    }

    private static async Task<IResult> Descartar(Guid sid, Guid tid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (t, ctx, error) = await CargarAsync(sid, tid, http, db, acceso, ct);
        if (t is null) return error!;
        if (t.Estado == EstadoTranscripcion.Procesando) return Respuestas.Error("Espere a que termine de procesarse.", 409);
        db.TranscripcionesSesion.Remove(t);
        await db.SaveChangesAsync(ct);
        await ActasApi.BitacoraAsync(bitacora, "sesion.transcripcion_descartada", "Se descartó una transcripción de la grabación (la grabación se conserva).", ctx!.Sesion, ct);
        return Results.NoContent();
    }
}

/// <summary>
/// Procesa las transcripciones pendientes de una en una: descifra la grabación a un temporal, la envía al servicio
/// configurado, guarda los segmentos y, si hay IA, la propuesta de voces y artículos. Avisa a quien la pidió.
/// </summary>
public sealed class ProcesadorTranscripciones(IServiceScopeFactory fabrica, TimeProvider reloj, ILogger<ProcesadorTranscripciones> log) : BackgroundService
{
    private static readonly SemaphoreSlim Senal = new(0, 1);
    private const int MaximoIntentos = 3;

    public static void Despertar()
    {
        try { if (Senal.CurrentCount == 0) Senal.Release(); }
        catch (SemaphoreFullException) { }
    }

    protected override async Task ExecuteAsync(CancellationToken detener)
    {
        await Task.Delay(TimeSpan.FromSeconds(20), detener);
        while (!detener.IsCancellationRequested)
        {
            try
            {
                while (await UnaAsync(detener)) { }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !detener.IsCancellationRequested)
            {
                log.LogError(ex, "Error al procesar transcripciones.");
            }
            await Senal.WaitAsync(TimeSpan.FromSeconds(30), detener);
        }
    }

    /// <summary>Procesa la siguiente pendiente; devuelve false si no había.</summary>
    internal async Task<bool> UnaAsync(CancellationToken ct)
    {
        using var scope = fabrica.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SgdiDbContext>();
        var ahora = reloj.GetUtcNow();
        // Las que quedaron a medias (reinicio del servidor) vuelven a la cola o, tras varios intentos, quedan en error.
        foreach (var colgada in await db.TranscripcionesSesion.Where(t => t.Estado == EstadoTranscripcion.Procesando && t.IniciadoEn < ahora.AddHours(-3)).ToListAsync(ct))
        {
            colgada.Estado = colgada.Intentos >= MaximoIntentos ? EstadoTranscripcion.Error : EstadoTranscripcion.Pendiente;
            colgada.Error = colgada.Estado == EstadoTranscripcion.Error ? "Se interrumpió varias veces sin terminar." : null;
        }
        await db.SaveChangesAsync(ct);

        var t = await db.TranscripcionesSesion.Where(x => x.Estado == EstadoTranscripcion.Pendiente).OrderBy(x => x.CreadoEn).FirstOrDefaultAsync(ct);
        if (t is null) return false;
        t.Estado = EstadoTranscripcion.Procesando; t.Intentos++; t.IniciadoEn = ahora; t.Error = null;
        await db.SaveChangesAsync(ct);

        var cliente = scope.ServiceProvider.GetRequiredService<ClienteTranscripcion>();
        var almacenamiento = scope.ServiceProvider.GetRequiredService<ServicioAlmacenamiento>();
        string? temporal = null;
        try
        {
            if (!cliente.Configurado) throw new InvalidOperationException("La transcripción no está configurada (Integraciones › Transcripción de audio).");
            var v = await db.Versiones.AsNoTracking().Where(x => x.DocumentoId == t.DocumentoId && x.DestruidaEn == null).OrderByDescending(x => x.Numero).FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException("La grabación no tiene archivo.");
            if (v.Tamano > cliente.Maximo) throw new InvalidOperationException($"La grabación supera los {cliente.Maximo / (1024 * 1024)} MB que acepta el servicio configurado.");
            temporal = Path.Combine(Path.GetTempPath(), $"sgdi-audio-{Guid.NewGuid():N}{Path.GetExtension(v.NombreArchivo)}");
            await using (var salida = new FileStream(temporal, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
                await almacenamiento.LeerAsync(v, salida, ct);
            var frases = await FrasesAsync(db, t.SesionId, ct);
            ResultadoTranscripcion r;
            await using (var audio = new FileStream(temporal, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous))
                r = await cliente.TranscribirAsync(audio, v.NombreArchivo, v.TipoContenido, frases, ct);
            if (r.Segmentos.Count == 0) throw new InvalidOperationException("El servicio no reconoció voz en la grabación.");
            t.Segmentos = JsonSerializer.Serialize(r.Segmentos, TranscripcionActasApi.Json);
            t.DuracionSegundos = r.DuracionSegundos;
            t.Estado = EstadoTranscripcion.Lista;
            t.TerminadoEn = reloj.GetUtcNow();
            var ia = scope.ServiceProvider.GetRequiredService<ClienteIa>();
            if (ia.Configurado) await TranscripcionActasApi.ProponerAsync(db, ia, t, log, ct);
            await db.SaveChangesAsync(ct);
            await AvisarAsync(scope, db, t, true, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogWarning(ex, "Falló la transcripción {Id}.", t.Id);
            var m = ex is TaskCanceledException ? "El servicio tardó demasiado en responder." : ex.Message;
            t.Estado = EstadoTranscripcion.Error;
            t.Error = m.Length > 990 ? m[..990] : m;
            t.TerminadoEn = reloj.GetUtcNow();
            await db.SaveChangesAsync(CancellationToken.None);
            await AvisarAsync(scope, db, t, false, CancellationToken.None);
        }
        finally
        {
            if (temporal is not null) try { File.Delete(temporal); } catch (IOException) { }
        }
        return true;
    }

    /// <summary>Vocabulario para el reconocimiento: nombres de los asistentes, órgano, expositores y títulos cortos de los puntos.</summary>
    internal static async Task<List<string>> FrasesAsync(SgdiDbContext db, Guid sesionId, CancellationToken ct)
    {
        var s = await db.SesionesOrgano.AsNoTracking().FirstAsync(x => x.Id == sesionId, ct);
        var organo = await db.OrganosColegiados.AsNoTracking().Where(o => o.Id == s.OrganoId).Select(o => o.Nombre).FirstAsync(ct);
        var nombres = await db.AsistentesSesion.AsNoTracking().Where(a => a.SesionId == sesionId).Select(a => a.Nombre).ToListAsync(ct);
        var puntos = await db.PuntosSesion.AsNoTracking().Where(p => p.SesionId == sesionId).Select(p => new { p.Titulo, p.Expositor }).ToListAsync(ct);
        return [organo, .. nombres, .. puntos.Select(p => p.Expositor).OfType<string>(), .. puntos.Select(p => p.Titulo).Where(x => x.Length <= 60)];
    }

    private static async Task AvisarAsync(IServiceScope scope, SgdiDbContext db, TranscripcionSesion t, bool ok, CancellationToken ct)
    {
        try
        {
            var s = await db.SesionesOrgano.AsNoTracking().FirstAsync(x => x.Id == t.SesionId, ct);
            var codigo = await db.OrganosColegiados.AsNoTracking().Where(o => o.Id == s.OrganoId).Select(o => o.Codigo).FirstAsync(ct);
            var avisos = scope.ServiceProvider.GetRequiredService<ServicioNotificaciones>();
            await avisos.AUsuariosAsync([t.SolicitadoPorId], new Aviso("acta.transcripcion",
                ok ? $"Transcripción lista: sesión {codigo}-{s.Numero}" : $"No se pudo transcribir la sesión {codigo}-{s.Numero}",
                ok ? "Revise las voces y los artículos y agregue las intervenciones al acta." : t.Error,
                $"/acuerdos/sesiones/{s.Id}?pestana=acta"), null, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // El aviso es accesorio: la transcripción ya quedó guardada.
        }
    }
}
