using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Funciones.Acuerdos;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Produccion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Ia;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Oficina;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Produccion;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Minuta de reunión asistida: se preparan los datos (participantes y agenda), se graba la reunión desde el navegador o se sube
/// el audio, el servicio de transcripción reconoce las voces y la IA propone la minuta (puntos, acuerdos con responsable y plazo,
/// pendientes). La persona corrige la propuesta y la pasa al borrador, que sigue la revisión y las firmas de siempre. Al
/// emitirse, la minuta queda en el expediente anual de actas de la unidad con la grabación y la transcripción como anexos.
/// </summary>
public static partial class ActasReunionApi
{
    public sealed record SolicitudNuevaActa([Required, MinLength(3), MaxLength(300)] string Titulo, DateOnly? Fecha, [MaxLength(5)] string? HoraInicio,
        [MaxLength(300)] string? Lugar, [MaxLength(20)] string? Modalidad);
    public sealed record SolicitudActa([Required, MinLength(3), MaxLength(300)] string Titulo, DateOnly Fecha, [MaxLength(5)] string? HoraInicio, [MaxLength(5)] string? HoraFin,
        [MaxLength(300)] string? Lugar, [Required, MaxLength(20)] string Modalidad, IReadOnlyList<ParticipanteActa>? Participantes, IReadOnlyList<string>? Agenda,
        bool Literal, IReadOnlyList<Guid>? Firmantes, bool FirmaEnOrden);
    public sealed record SolicitudTerminarGrabacion(int Partes, int? DuracionSegundos, [MaxLength(100)] string? Tipo);
    public sealed record SolicitudPropuesta([Required] PropuestaActaReunion Propuesta, Dictionary<string, string>? Hablantes);
    public sealed record SolicitudTexto([Required, MinLength(20), MaxLength(200_000)] string Texto);

    /// <summary>Tipo documental de la minuta.</summary>
    public const string TipoMinuta = "MIN";
    /// <summary>Máximo de una parte de la grabación del navegador (30 s de audio pesan unos 150 KB).</summary>
    public const long MaximoParte = 8L * 1024 * 1024;
    /// <summary>Máximo de un archivo subido (el servicio configurado puede aceptar menos).</summary>
    public const long MaximoArchivo = 500L * 1024 * 1024;
    /// <summary>Máximo de partes (30 s cada una: hasta 8 horas).</summary>
    public const int MaximoPartes = 960;
    private const int MaxParticipantes = 80;
    private const int MaxAgenda = 40;
    internal const int MaxTextoIa = 90_000;

    private static readonly Dictionary<string, string> Formatos = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp3"] = "audio/mpeg", [".wav"] = "audio/wav", [".m4a"] = "audio/mp4", [".mp4"] = "video/mp4", [".aac"] = "audio/aac", [".ogg"] = "audio/ogg",
        [".opus"] = "audio/ogg", [".webm"] = "audio/webm", [".flac"] = "audio/flac", [".amr"] = "audio/amr", [".wma"] = "audio/x-ms-wma",
    };

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/actas-reunion").WithTags("Producción · Minutas de reunión");
        g.MapGet("/", Listar).RequierePermiso(Permisos.DocumentosCrear);
        g.MapGet("/servicios", Servicios).RequierePermiso(Permisos.DocumentosCrear);
        g.MapGet("/personas", Personas).RequierePermiso(Permisos.DocumentosCrear);
        g.MapPost("/", Crear).RequierePermiso(Permisos.DocumentosCrear);
        g.MapGet("/{id:guid}", Ver).RequierePermiso(Permisos.DocumentosCrear);
        g.MapPut("/{id:guid}", Guardar).RequierePermiso(Permisos.DocumentosCrear);
        g.MapPost("/{id:guid}/grabacion/iniciar", Iniciar).RequierePermiso(Permisos.DocumentosCrear);
        g.MapPost("/{id:guid}/grabacion/partes/{indice:int}", Parte).RequierePermiso(Permisos.DocumentosCrear).DisableAntiforgery()
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(MaximoParte + 64 * 1024));
        g.MapPost("/{id:guid}/grabacion/terminar", Terminar).RequierePermiso(Permisos.DocumentosCrear);
        g.MapPost("/{id:guid}/grabacion", Subir).RequierePermiso(Permisos.DocumentosCrear).DisableAntiforgery()
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(MaximoArchivo + 1024 * 1024),
                new Microsoft.AspNetCore.Mvc.RequestFormLimitsAttribute { MultipartBodyLengthLimit = MaximoArchivo + 1024 * 1024 });
        g.MapGet("/{id:guid}/grabacion", Escuchar).RequierePermiso(Permisos.DocumentosCrear);
        g.MapPost("/{id:guid}/procesar", Procesar).RequierePermiso(Permisos.DocumentosCrear);
        g.MapPost("/{id:guid}/texto", Texto).RequierePermiso(Permisos.DocumentosCrear);
        g.MapPut("/{id:guid}/propuesta", GuardarPropuesta).RequierePermiso(Permisos.DocumentosCrear);
        g.MapPost("/{id:guid}/documento", PasarAlDocumento).RequierePermiso(Permisos.DocumentosCrear);
        MapearObservaciones(g);
    }

    // ── Consultas ──

    private static async Task<IResult> Listar(HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var lista = await db.ActasReunion.AsNoTracking().Where(a => a.CreadoPor == yo).OrderByDescending(a => a.Fecha).ThenByDescending(a => a.CreadoEn).Take(100)
            .Select(a => new { a.Id, a.Titulo, a.Fecha, a.HoraInicio, a.Lugar, a.Estado, a.BorradorId, a.DocumentoId, a.DuracionSegundos, a.CreadoEn,
                codigo = a.DocumentoId == null ? null : db.Documentos.Where(d => d.Id == a.DocumentoId).Select(d => d.NumeroOficial ?? d.Codigo).FirstOrDefault() })
            .ToListAsync(ct);
        return Results.Ok(lista);
    }

    /// <summary>
    /// Usuarios activos del sistema como posibles asistentes (primero los de la unidad de quien prepara la minuta), con su cargo,
    /// unidad y si pueden firmar. Con «q» se filtran por nombre, usuario, cargo o unidad.
    /// </summary>
    private static async Task<IResult> Personas(string? q, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var miUnidad = await db.Usuarios.AsNoTracking().Where(u => u.Id == yo).Select(u => u.UnidadId).FirstOrDefaultAsync(ct);
        var minus = (q ?? "").Trim().ToLowerInvariant();
        var consulta = db.Usuarios.AsNoTracking().Where(u => u.Activo && !u.Correo.EndsWith("@sistemas.invalid"));
        if (minus.Length > 0)
            consulta = consulta.Where(u => u.NombreCompleto.ToLower().Contains(minus) || u.NombreUsuario.ToLower().Contains(minus)
                || (u.Cargo != null && u.Cargo.ToLower().Contains(minus)) || (u.Unidad != null && u.Unidad.Nombre.ToLower().Contains(minus)));
        var lista = await consulta.OrderBy(u => u.UnidadId == miUnidad ? 0 : 1).ThenBy(u => u.NombreCompleto).Take(500)
            .Select(u => new { u.Id, nombre = u.NombreCompleto, u.Cargo, u.UnidadId, unidad = u.Unidad != null ? u.Unidad.Nombre : null }).ToListAsync(ct);
        var conFirma = (await Redaccion.ConPermisoAsync(db, Permisos.DocumentosFirmar, ct)).Select(p => p.Id).ToHashSet();
        return Results.Ok(lista.Select(u => new { u.Id, u.nombre, u.Cargo, u.unidad, miUnidad = miUnidad != null && u.UnidadId == miUnidad, firma = conFirma.Contains(u.Id) }));
    }

    private static IResult Servicios(ClienteTranscripcion transcripcion, ClienteIa ia, IConfiguration config) => Results.Ok(EstadoServicios(transcripcion, ia, config));

    private static object EstadoServicios(ClienteTranscripcion transcripcion, ClienteIa ia, IConfiguration config) => new
    {
        transcripcion = transcripcion.Configurado, proveedor = transcripcion.Configurado ? transcripcion.Proveedor.ToString() : null,
        maximoMb = transcripcion.Configurado ? Math.Min(transcripcion.Maximo, MaximoArchivo) / (1024 * 1024) : MaximoArchivo / (1024 * 1024),
        ia = ia.Configurado, demostracion = Demostracion(transcripcion, ia, config),
        limiteDemoMb = LimiteDemo(transcripcion, ia, config) is { } l ? l / (1024 * 1024) : (long?)null,
    };

    /// <summary>
    /// En el sitio de demostración con servicios reales, el audio que se transcribe tiene tope (cualquiera puede probarlo y cada
    /// minuto se cobra): Demo:MaximoMbAudio, 8 MB por omisión (unos 15 minutos grabando desde el sistema, a 32 kbps).
    /// </summary>
    internal static long? LimiteDemo(ClienteTranscripcion transcripcion, ClienteIa ia, IConfiguration config)
        => config.GetValue("Demo:Activo", false) && !Demostracion(transcripcion, ia, config) ? Math.Max(1, config.GetValue("Demo:MaximoMbAudio", 8)) * 1024L * 1024 : null;

    /// <summary>En el sitio de demostración sin servicios configurados, la transcripción y la propuesta son de ejemplo.</summary>
    internal static bool Demostracion(ClienteTranscripcion transcripcion, ClienteIa ia, IConfiguration config)
        => config.GetValue("Demo:Activo", false) && (!transcripcion.Configurado || !ia.Configurado);

    private static async Task<(ActaReunion? A, IResult? Error)> CargarAsync(Guid id, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var a = await db.ActasReunion.FirstOrDefaultAsync(x => x.Id == id && x.CreadoPor == yo, ct);
        return a is null ? (null, Respuestas.NoEncontrado("La minuta")) : (a, null);
    }

    private static async Task<IResult> Ver(Guid id, HttpContext http, SgdiDbContext db, ClienteTranscripcion transcripcion, ClienteIa ia, IConfiguration config, CancellationToken ct)
    {
        var (a, error) = await CargarAsync(id, http, db, ct);
        if (a is null) return error!;
        var b = await db.Borradores.AsNoTracking().FirstAsync(x => x.Id == a.BorradorId, ct);
        var firmantes = RedaccionFormulario.RemitentesDe(b);
        var nombres = await db.Usuarios.AsNoTracking().Where(u => firmantes.Contains(u.Id)).Select(u => new { u.Id, u.NombreCompleto, u.Cargo }).ToListAsync(ct);
        var expediente = b.ExpedienteId is { } eid ? await db.Expedientes.AsNoTracking().Where(e => e.Id == eid).Select(e => new { e.Id, e.Codigo, e.Titulo }).FirstOrDefaultAsync(ct) : null;
        var documento = a.DocumentoId is { } did ? await db.Documentos.AsNoTracking().Where(d => d.Id == did).Select(d => new { d.Id, codigo = d.NumeroOficial ?? d.Codigo }).FirstOrDefaultAsync(ct) : null;
        var hablantes = Hablantes(a);
        var turnos = TranscripcionActasApi.Turnos(Segmentos(a));
        var internos = Participantes(a).Where(p => p.UsuarioId is not null).Select(p => p.UsuarioId!.Value).ToHashSet();
        var conFirma = (await Redaccion.ConPermisoAsync(db, Permisos.DocumentosFirmar, ct)).Select(p => p.Id).Where(internos.Contains).ToList();
        var observacionesPendientes = await db.ObservacionesMinuta.CountAsync(o => o.ActaId == a.Id && o.Estado == EstadoObservacionMinuta.Pendiente, ct);
        return Results.Ok(new
        {
            conFirma, a.CirculadaEn, a.ObservacionesHasta, observacionesPendientes, a.CreadoPor,
            a.Id, a.Titulo, a.Fecha, a.HoraInicio, a.HoraFin, a.Lugar, a.Modalidad, a.Literal, a.Estado, a.Error, a.DuracionSegundos, a.BorradorId,
            participantes = Participantes(a), agenda = Agenda(a),
            firmantes = firmantes.Select(f => nombres.FirstOrDefault(n => n.Id == f) is { } n ? new { id = f, nombre = n.NombreCompleto, cargo = n.Cargo } : new { id = f, nombre = "(persona sin acceso)", cargo = (string?)null }),
            firmaEnOrden = b.FirmaEnOrden, estadoBorrador = b.Estado, expediente, documento,
            grabacion = a.Grabacion is null ? null : new { nombre = a.GrabacionNombre, tipo = a.GrabacionTipo, tamano = a.Grabacion.Tamano },
            partes = await db.PartesGrabacionActa.CountAsync(p => p.ActaId == a.Id, ct), a.ConsentimientoEn,
            hablantes,
            turnos = turnos.Select(t => new { t.Indice, segundo = (int)(t.Inicio / 1000), marca = TranscripcionActasApi.Marca(t.Inicio), hablante = t.Hablante ?? "?",
                nombre = hablantes.GetValueOrDefault(t.Hablante ?? "?"), t.Texto }),
            propuesta = Propuesta(a), porIa = a.PropuestaPorIa, servicios = EstadoServicios(transcripcion, ia, config),
        });
    }

    // ── Preparación ──

    private static async Task<IResult> Crear(SolicitudNuevaActa s, HttpContext http, SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj,
        ControlAccesoDocumentos acceso, ServicioOficina oficina, ServicioAlmacenamiento almacenamiento, ServicioConsecutivos consecutivos, ServicioProductor productor,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        if (s.Modalidad is { } m && !PapelesActa.Modalidades.Contains(m)) return Respuestas.Validacion("modalidad", "Modalidad no válida.");
        if (s.HoraInicio is { Length: > 0 } h && !HoraValida(h)) return Respuestas.Validacion("horaInicio", "Use el formato HH:MM.");
        var yoUsuario = await db.Usuarios.AsNoTracking().Where(u => u.Id == yo).Select(u => new { u.NombreCompleto, u.Cargo, u.UnidadId }).FirstAsync(ct);
        var ahora = reloj.GetUtcNow();
        var zona = await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC";
        var fecha = s.Fecha ?? FechaLocal(ahora, zona);

        // La minuta va al expediente anual de minutas de reunión de la unidad (se abre si no existe).
        var (expedienteId, avisoExpediente) = yoUsuario.UnidadId is { } unidad
            ? await ExpedienteAnualAsync(db, acceso, consecutivos, productor, bitacora, yo, unidad, fecha.Year, reloj, ct) : (null, "Su cuenta no tiene unidad: elija el expediente en el documento.");
        var plantilla = await db.Plantillas.AsNoTracking().Where(p => p.Activa && p.TipoDocumental == TipoMinuta).OrderByDescending(p => p.Predeterminada).ThenBy(p => p.Nombre)
            .Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct);
        var (b, errorBorrador) = await Redaccion.NuevoAsync(new SolicitudNuevoBorrador(plantilla, s.Titulo.Trim(), expedienteId), yo, db, parametros, reloj, acceso, oficina,
            almacenamiento, ct, TipoMinuta);
        if (b is null) return errorBorrador!;
        b.TipoDocumental = TipoMinuta;
        b.Asunto = s.Titulo.Trim();
        b.CuerpoHtml ??= "";
        var acta = new ActaReunion
        {
            BorradorId = b.Id, Titulo = s.Titulo.Trim(), Fecha = fecha, HoraInicio = s.HoraInicio, Lugar = s.Lugar?.Trim(), Modalidad = s.Modalidad ?? "Presencial",
            UnidadId = yoUsuario.UnidadId, CreadoPor = yo,
            // Quien la crea queda como participante; los demás se agregan en la preparación.
            Participantes = JsonSerializer.Serialize(new List<ParticipanteActa> { new(yo, yoUsuario.NombreCompleto, yoUsuario.Cargo, null, PapelesActa.Asistente, "Presente") }, Json),
        };
        // El documento arranca con el esqueleto de la plantilla ya armado (sin variables a la vista); la propuesta lo completa después.
        var modelo = plantilla is { } pid ? await db.Plantillas.AsNoTracking().Where(x => x.Id == pid).Select(x => x.Cuerpo).FirstOrDefaultAsync(ct) : null;
        b.CuerpoHtml = CuerpoHtml.Depurar(Componer(modelo ?? ModeloPredeterminado, acta, new PropuestaActaReunion(null, [], [], [], [])));
        b.Cuerpo = CuerpoHtml.Texto(b.CuerpoHtml);
        db.Borradores.Add(b);
        db.ActasReunion.Add(acta);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acta_reunion.creacion", Descripcion: $"Se preparó la minuta de reunión «{acta.Titulo}».",
            EntidadTipo: "ActaReunion", EntidadId: acta.Id.ToString(), Detalle: new { borrador = b.Id, expediente = expedienteId }), ct);
        return Results.Created($"/api/actas-reunion/{acta.Id}", new { acta.Id, borradorId = b.Id, aviso = avisoExpediente });
    }

    private static async Task<IResult> Guardar(Guid id, SolicitudActa s, HttpContext http, SgdiDbContext db, ServicioNotificaciones avisos,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var (a, error) = await CargarAsync(id, http, db, ct);
        if (a is null) return error!;
        if (a.Estado == EstadoActaReunion.Archivada) return Respuestas.Error("La minuta ya está archivada.", 409);
        var b = await db.Borradores.FirstAsync(x => x.Id == a.BorradorId, ct);
        if (b.Estado is not (EstadoBorrador.Borrador or EstadoBorrador.Devuelto)) return Respuestas.Error("El documento de la minuta ya se envió a firma: cambie los datos desde el documento.", 409);
        if (!PapelesActa.Modalidades.Contains(s.Modalidad)) return Respuestas.Validacion("modalidad", "Modalidad no válida.");
        if (s.HoraInicio is { Length: > 0 } hi && !HoraValida(hi)) return Respuestas.Validacion("horaInicio", "Use el formato HH:MM.");
        if (s.HoraFin is { Length: > 0 } hf && !HoraValida(hf)) return Respuestas.Validacion("horaFin", "Use el formato HH:MM.");
        var participantes = (s.Participantes ?? []).Where(p => !string.IsNullOrWhiteSpace(p.Nombre)).ToList();
        if (participantes.Count > MaxParticipantes) return Respuestas.Validacion("participantes", $"Hasta {MaxParticipantes} participantes.");
        if (participantes.FirstOrDefault(p => !PapelesActa.Todos.Contains(p.Papel) || !PapelesActa.Asistencias.Contains(p.Asistencia)) is not null)
            return Respuestas.Validacion("participantes", "Asistencia no válida.");
        if (participantes.Any(p => p.Nombre.Length > 200 || p.Cargo?.Length > 200 || p.Entidad?.Length > 200))
            return Respuestas.Validacion("participantes", "Nombre, cargo y entidad: hasta 200 caracteres.");
        var internos = participantes.Where(p => p.UsuarioId is not null).Select(p => p.UsuarioId!.Value).Distinct().ToList();
        if (internos.Count > 0 && await db.Usuarios.CountAsync(u => internos.Contains(u.Id), ct) != internos.Count)
            return Respuestas.Validacion("participantes", "Una de las personas del personal no existe.");
        var agenda = (s.Agenda ?? []).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        if (agenda.Count > MaxAgenda || agenda.Any(x => x.Length > 300)) return Respuestas.Validacion("agenda", $"Hasta {MaxAgenda} puntos de agenda de 300 caracteres.");

        // Firmantes: del personal y con permiso de firma (firman como remitentes de la minuta). El primero la emite.
        var firmantes = (s.Firmantes ?? []).Distinct().ToList();
        if (firmantes.Count > 10) return Respuestas.Validacion("firmantes", "Hasta 10 personas firmantes.");
        if (firmantes.Count > 0)
        {
            var conFirma = (await Redaccion.ConPermisoAsync(db, Permisos.DocumentosFirmar, ct)).Select(p => p.Id).ToHashSet();
            if (firmantes.FirstOrDefault(f => !conFirma.Contains(f)) is var sin && sin != Guid.Empty)
            {
                var nombre = await db.Usuarios.Where(u => u.Id == sin).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct);
                return Respuestas.Validacion("firmantes", $"{nombre ?? "Una de las personas"} no tiene permiso para firmar documentos.");
            }
        }

        var antes = Participantes(a).Where(p => p.UsuarioId is not null).Select(p => p.UsuarioId!.Value).ToHashSet();
        a.Titulo = s.Titulo.Trim(); a.Fecha = s.Fecha; a.HoraInicio = Vacio(s.HoraInicio); a.HoraFin = Vacio(s.HoraFin); a.Lugar = Vacio(s.Lugar?.Trim());
        a.Modalidad = s.Modalidad; a.Literal = s.Literal;
        a.Participantes = JsonSerializer.Serialize(participantes.Select(p => p with { Nombre = p.Nombre.Trim(), Cargo = Vacio(p.Cargo?.Trim()), Entidad = Vacio(p.Entidad?.Trim()) }).ToList(), Json);
        a.Agenda = JsonSerializer.Serialize(agenda, Json);
        b.Titulo = a.Titulo;
        b.Asunto = a.Titulo;
        b.Remitentes = firmantes.Count > 0 ? RedaccionFormulario.AJson(firmantes) : b.Remitentes;
        b.FirmanteId = firmantes.Count > 0 ? firmantes[0] : b.FirmanteId;
        b.FirmaEnOrden = s.FirmaEnOrden;
        b.Revision++;
        // Quien firma debe poder agregar la minuta al expediente de minutas de la unidad.
        if (b.ExpedienteId is { } eid) await DarAccesoExpedienteAsync(db, eid, firmantes, a.CreadoPor, "Firma minutas de reunión de la unidad", reloj, ct);

        // Con la minuta ya en el documento, la lista de participantes y los datos de la reunión se actualizan solos en el cuerpo
        // (sin tocar lo demás ni lo que ya aprobó la jefatura).
        var enDocumento = a.Estado == EstadoActaReunion.EnDocumento && b.CuerpoHtml is not null;
        bool? documentoActualizado = null;
        if (enDocumento && b.CuerpoWord is null)
        {
            var bloques = ContenidoBloques(a, Propuesta(a) ?? new PropuestaActaReunion(null, [], [], [], []));
            var html = BloquesCuerpo.ActualizarDatosMinuta(b.CuerpoHtml, ["Nombre", "Cargo o entidad", "Asistencia"], bloques["minuta_participantes"],
                "Fecha:", bloques["minuta_datos"]);
            documentoActualizado = html is not null;
            if (html is not null && CuerpoHtml.Depurar(html) is var limpio && limpio != b.CuerpoHtml && limpio.Length <= RedaccionFormulario.MaximoHtml)
            {
                var plano = CuerpoHtml.Texto(limpio);
                b.CuerpoHtml = limpio;
                b.Cuerpo = plano.Length > 100000 ? plano[..100000] : plano;
            }
        }
        // Si ya se envió a revisión, las personas del personal que se agregan reciben la minuta y el plazo se amplía para que
        // también tengan sus tres días hábiles.
        var nuevos = internos.Where(u => !antes.Contains(u) && u != a.CreadoPor).ToList();
        var avisar = enDocumento && a.CirculadaEn is not null && nuevos.Count > 0;
        if (avisar)
        {
            var hasta = CalendarioHabil.Sumar(Hoy(reloj), DiasRevision, await db.Feriados.AsNoTracking().ToListAsync(ct));
            if (a.ObservacionesHasta is null || hasta > a.ObservacionesHasta)
            {
                a.ObservacionesHasta = hasta;
                a.PlazoAvisadoEn = null;
                a.RecordatorioEn = null;
            }
        }
        await db.SaveChangesAsync(ct);
        if (avisar)
        {
            var yo = http.User.IdObligatorio();
            await avisos.AUsuariosAsync(nuevos, new Aviso("acta_reunion.observaciones", $"Minuta para sus observaciones: {a.Titulo}",
                $"Lo agregaron a los participantes. Revise el texto y proponga ajustes si hace falta: la jefatura los aprueba antes de que pasen al documento. Tiene hasta el {a.ObservacionesHasta:dd/MM/yyyy}.",
                Enlace(a.Id)), yo, ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acta_reunion.participantes",
                Descripcion: $"Se agregaron {nuevos.Count} participante(s) a la minuta «{a.Titulo}» durante la revisión; el plazo va hasta el {a.ObservacionesHasta:dd/MM/yyyy}.",
                EntidadTipo: "ActaReunion", EntidadId: a.Id.ToString()), ct);
        }
        return Results.Ok(new { documentoActualizado, avisados = avisar ? nuevos.Count : 0, a.ObservacionesHasta });
    }

    // ── Grabación ──

    private static async Task<IResult> Iniciar(Guid id, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var (a, error) = await CargarAsync(id, http, db, ct);
        if (a is null) return error!;
        if (a.Estado is EstadoActaReunion.Transcribiendo or EstadoActaReunion.Redactando or EstadoActaReunion.EnDocumento or EstadoActaReunion.Archivada)
            return Respuestas.Error("La minuta ya no admite una grabación nueva.", 409);
        // Una grabación nueva reemplaza a la anterior (y a las partes que hubieran quedado).
        await QuitarPartesAsync(db, almacenamiento, a.Id, ct);
        a.Estado = EstadoActaReunion.Grabando; a.ConsentimientoEn = reloj.GetUtcNow(); a.GrabacionIniciadaEn = a.ConsentimientoEn; a.Error = null;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acta_reunion.grabacion", Descripcion: $"Inicio de la grabación de la reunión «{a.Titulo}»; se confirmó el aviso de grabación a los participantes.",
            EntidadTipo: "ActaReunion", EntidadId: a.Id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Parte(Guid id, int indice, IFormFile parte, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, TimeProvider reloj, CancellationToken ct)
    {
        var (a, error) = await CargarAsync(id, http, db, ct);
        if (a is null) return error!;
        if (a.Estado != EstadoActaReunion.Grabando) return Respuestas.Error("La grabación no está en curso.", 409);
        if (indice < 0 || indice >= MaximoPartes) return Respuestas.Validacion("indice", "Parte fuera de rango.");
        if (parte.Length == 0 || parte.Length > MaximoParte) return Respuestas.Validacion("parte", "La parte está vacía o es demasiado grande.");
        // Reintento de una parte ya recibida (se cayó la red antes de la respuesta): no se guarda dos veces.
        if (await db.PartesGrabacionActa.AnyAsync(p => p.ActaId == a.Id && p.Indice == indice, ct)) return Results.NoContent();
        using var ms = new MemoryStream();
        await parte.CopyToAsync(ms, ct);
        var archivo = await almacenamiento.GuardarArchivoAsync(ms.ToArray(), NivelesAcceso.Confidencial, ct);
        db.PartesGrabacionActa.Add(new ParteGrabacionActa { ActaId = a.Id, Indice = indice, Archivo = archivo, RecibidaEn = reloj.GetUtcNow() });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            // Dos envíos simultáneos de la misma parte: se queda la primera.
            await almacenamiento.EliminarArchivoAsync(archivo, CancellationToken.None);
        }
        return Results.NoContent();
    }

    private static async Task<IResult> Terminar(Guid id, SolicitudTerminarGrabacion s, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento,
        ClienteTranscripcion transcripcion, ClienteIa ia, IConfiguration config, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (a, error) = await CargarAsync(id, http, db, ct);
        if (a is null) return error!;
        if (a.Estado != EstadoActaReunion.Grabando) return Respuestas.Error("La grabación no está en curso.", 409);
        if (s.Partes < 1 || s.Partes > MaximoPartes) return Respuestas.Validacion("partes", "Cantidad de partes no válida.");
        var partes = await db.PartesGrabacionActa.Where(p => p.ActaId == a.Id).OrderBy(p => p.Indice).ToListAsync(ct);
        var faltan = Enumerable.Range(0, s.Partes).Except(partes.Select(p => p.Indice)).ToList();
        if (faltan.Count > 0) return Results.Json(new { title = $"Faltan {faltan.Count} parte(s) de la grabación por subir.", faltan }, statusCode: 409);
        // Se unen en orden: las partes de una misma grabación forman un solo archivo válido.
        using var ms = new MemoryStream();
        foreach (var p in partes.Where(p => p.Indice < s.Partes))
        {
            var bytes = await almacenamiento.LeerArchivoAsync(p.Archivo, ct);
            await ms.WriteAsync(bytes, ct);
        }
        if (LimiteDemo(transcripcion, ia, config) is { } tope && ms.Length > tope)
            return Respuestas.Validacion("grabacion", $"En el sitio de demostración se transcriben grabaciones de hasta {tope / (1024 * 1024)} MB (unos 15 minutos). Cancele y grabe una reunión más corta.");
        var tipo = s.Tipo is { Length: > 0 } t && t.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) ? t.Split(';')[0].Trim() : "audio/webm";
        var extension = tipo switch { "audio/ogg" => ".ogg", "audio/mp4" => ".m4a", "audio/mpeg" => ".mp3", "audio/wav" => ".wav", _ => ".webm" };
        await ReemplazarGrabacionAsync(db, almacenamiento, a, ms.ToArray(), $"grabacion-{a.Fecha:yyyyMMdd}{extension}", tipo, ct);
        a.DuracionSegundos = s.DuracionSegundos is > 0 and < 86_400 ? s.DuracionSegundos : null;
        await QuitarPartesAsync(db, almacenamiento, a.Id, ct);
        var r = await EncolarAsync(db, a, transcripcion, ia, config, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acta_reunion.grabacion_fin", Descripcion: $"Fin de la grabación de «{a.Titulo}» ({partes.Count} partes, {a.DuracionSegundos ?? 0} s).",
            EntidadTipo: "ActaReunion", EntidadId: a.Id.ToString()), ct);
        return r;
    }

    private static async Task<IResult> Subir(Guid id, IFormFile archivo, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, ClienteTranscripcion transcripcion,
        ClienteIa ia, IConfiguration config, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (a, error) = await CargarAsync(id, http, db, ct);
        if (a is null) return error!;
        if (a.Estado is EstadoActaReunion.Transcribiendo or EstadoActaReunion.Redactando or EstadoActaReunion.EnDocumento or EstadoActaReunion.Archivada)
            return Respuestas.Error("La minuta ya no admite otra grabación.", 409);
        var ext = Path.GetExtension(archivo.FileName);
        if (!Formatos.TryGetValue(ext, out var tipo)) return Respuestas.Validacion("archivo", "Formato no admitido: use mp3, m4a, wav, webm, ogg, flac, aac o mp4.");
        var maximo = transcripcion.Configurado ? Math.Min(transcripcion.Maximo, MaximoArchivo) : MaximoArchivo;
        if (LimiteDemo(transcripcion, ia, config) is { } tope) maximo = Math.Min(maximo, tope);
        if (archivo.Length == 0 || archivo.Length > maximo) return Respuestas.Validacion("archivo", $"El archivo debe pesar hasta {maximo / (1024 * 1024)} MB.");
        using var ms = new MemoryStream();
        await archivo.CopyToAsync(ms, ct);
        var nombre = Path.GetFileName(archivo.FileName);
        await ReemplazarGrabacionAsync(db, almacenamiento, a, ms.ToArray(), nombre.Length > 200 ? nombre[^200..] : nombre, tipo, ct);
        a.DuracionSegundos = null;
        await QuitarPartesAsync(db, almacenamiento, a.Id, ct);
        var r = await EncolarAsync(db, a, transcripcion, ia, config, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acta_reunion.grabacion_subida", Descripcion: $"Se subió la grabación de «{a.Titulo}» ({archivo.Length / 1024} KB).",
            EntidadTipo: "ActaReunion", EntidadId: a.Id.ToString()), ct);
        return r;
    }

    private static async Task<IResult> Escuchar(Guid id, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        var (a, error) = await CargarAsync(id, http, db, ct);
        if (a is null) return error!;
        if (a.Grabacion is null) return Respuestas.NoEncontrado("La grabación");
        var bytes = await almacenamiento.LeerArchivoAsync(a.Grabacion, ct);
        http.Response.Headers.CacheControl = "private, no-store";
        return Results.File(bytes, a.GrabacionTipo ?? "audio/webm", enableRangeProcessing: true);
    }

    /// <summary>Vuelve a transcribir la grabación (si falló o se quiere repetir) o, con la transcripción hecha, solo vuelve a proponer la minuta.</summary>
    private static async Task<IResult> Procesar(Guid id, HttpContext http, SgdiDbContext db, ClienteTranscripcion transcripcion, ClienteIa ia, IConfiguration config, CancellationToken ct)
    {
        var (a, error) = await CargarAsync(id, http, db, ct);
        if (a is null) return error!;
        if (a.Estado is EstadoActaReunion.Transcribiendo or EstadoActaReunion.Redactando) return Respuestas.Error("La minuta ya se está procesando.", 409);
        if (a.Estado is EstadoActaReunion.EnDocumento or EstadoActaReunion.Archivada) return Respuestas.Error("La minuta ya pasó al documento.", 409);
        if (a.Segmentos is { Length: > 2 })
        {
            a.Estado = EstadoActaReunion.Redactando; a.Error = null; a.Intentos = 0;
            await db.SaveChangesAsync(ct);
            ProcesadorActasReunion.Despertar();
            return Results.Accepted();
        }
        if (a.Grabacion is null) return Respuestas.Error("Primero grabe la reunión o suba el audio.", 409);
        return await EncolarAsync(db, a, transcripcion, ia, config, ct);
    }

    /// <summary>Sin grabación: se pega la transcripción de otra herramienta (Teams, Zoom) o las notas, y la IA propone la minuta.</summary>
    private static async Task<IResult> Texto(Guid id, SolicitudTexto s, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var (a, error) = await CargarAsync(id, http, db, ct);
        if (a is null) return error!;
        if (a.Estado is EstadoActaReunion.Transcribiendo or EstadoActaReunion.Redactando or EstadoActaReunion.EnDocumento or EstadoActaReunion.Archivada)
            return Respuestas.Error("La minuta no admite el texto en esta etapa.", 409);
        var (segmentos, hablantes) = SegmentosDeTexto(s.Texto, Participantes(a));
        if (segmentos.Count == 0) return Respuestas.Validacion("texto", "El texto no tiene contenido.");
        a.Segmentos = JsonSerializer.Serialize(segmentos, Json);
        a.Hablantes = JsonSerializer.Serialize(hablantes, Json);
        a.Estado = EstadoActaReunion.Redactando; a.Error = null; a.Intentos = 0;
        await db.SaveChangesAsync(ct);
        ProcesadorActasReunion.Despertar();
        return Results.Accepted();
    }

    private static async Task<IResult> GuardarPropuesta(Guid id, SolicitudPropuesta s, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var (a, error) = await CargarAsync(id, http, db, ct);
        if (a is null) return error!;
        if (a.Estado is EstadoActaReunion.Transcribiendo or EstadoActaReunion.Redactando or EstadoActaReunion.Archivada) return Respuestas.Error("La minuta no admite cambios en esta etapa.", 409);
        var p = Limpiar(s.Propuesta);
        if (p.Puntos.Count > 60 || p.Acuerdos.Count > 100 || p.Pendientes.Count > 60) return Respuestas.Validacion("propuesta", "La propuesta tiene demasiados elementos.");
        if (JsonSerializer.Serialize(p, Json).Length > 400_000) return Respuestas.Validacion("propuesta", "La propuesta es demasiado larga.");
        a.Propuesta = JsonSerializer.Serialize(p, Json);
        if (s.Hablantes is not null)
            a.Hablantes = JsonSerializer.Serialize(s.Hablantes.Where(h => h.Key.Length <= 20 && !string.IsNullOrWhiteSpace(h.Value)).Take(50)
                .ToDictionary(h => h.Key, h => h.Value.Trim().Length > 200 ? h.Value.Trim()[..200] : h.Value.Trim()), Json);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    /// <summary>La propuesta revisada se escribe en el cuerpo del borrador de la minuta (con los datos, participantes y acuerdos).</summary>
    private static async Task<IResult> PasarAlDocumento(Guid id, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (a, error) = await CargarAsync(id, http, db, ct);
        if (a is null) return error!;
        if (a.Estado is EstadoActaReunion.Transcribiendo or EstadoActaReunion.Redactando) return Respuestas.Error("Espere a que termine la propuesta.", 409);
        if (a.Estado == EstadoActaReunion.Archivada) return Respuestas.Error("La minuta ya está archivada.", 409);
        var b = await db.Borradores.FirstAsync(x => x.Id == a.BorradorId, ct);
        if (b.Estado is not (EstadoBorrador.Borrador or EstadoBorrador.Devuelto)) return Respuestas.Error("El documento de la minuta ya se envió a firma.", 409);
        if (a.CirculadaEn is not null) return Respuestas.Error("La minuta ya se envió a los participantes: el cuerpo se ajusta desde la revisión (la jefatura lo cambia y aprueba las observaciones).", 409);
        var propuesta = Propuesta(a) ?? new PropuestaActaReunion(null, Agenda(a).Select(t => new PuntoActaReunion(t, "", null)).ToList(), [], [], []);
        // El contenido sigue el modelo de la plantilla del documento (ajustable); sin bloques de minuta, el predeterminado.
        var modelo = b.PlantillaId is { } pid ? await db.Plantillas.AsNoTracking().Where(x => x.Id == pid).Select(x => x.Cuerpo).FirstOrDefaultAsync(ct) : null;
        b.CuerpoHtml = CuerpoHtml.Depurar(Componer(modelo ?? ModeloPredeterminado, a, propuesta));
        b.Cuerpo = CuerpoHtml.Texto(b.CuerpoHtml);
        b.Titulo = a.Titulo; b.Asunto = a.Titulo; b.Revision++;
        a.Estado = EstadoActaReunion.EnDocumento;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acta_reunion.documento", Descripcion: $"La propuesta de la minuta «{a.Titulo}» se pasó al documento ({propuesta.Acuerdos.Count} acuerdos).",
            EntidadTipo: "ActaReunion", EntidadId: a.Id.ToString(), Detalle: new { borrador = b.Id, porIa = a.PropuestaPorIa }), ct);
        return Results.Ok(new { borradorId = b.Id });
    }

    // ── Archivo al emitir ──

    /// <summary>
    /// Al emitirse el borrador de una minuta de reunión: la grabación y la transcripción quedan como anexos confidenciales en el mismo
    /// expediente, los participantes del personal reciben acceso y aviso, y la minuta queda archivada. Si algo falla no se deshace la emisión.
    /// </summary>
    internal static async Task AlEmitirAsync(Guid borradorId, Guid documentoId, string codigo, Guid yo, IServiceProvider sp, CancellationToken ct)
    {
        var db = sp.GetRequiredService<SgdiDbContext>();
        var a = await db.ActasReunion.FirstOrDefaultAsync(x => x.BorradorId == borradorId, ct);
        if (a is null) return;
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("ActasReunion");
        try
        {
            var almacenamiento = sp.GetRequiredService<ServicioAlmacenamiento>();
            var consecutivos = sp.GetRequiredService<ServicioConsecutivos>();
            var reloj = sp.GetRequiredService<TimeProvider>();
            var ahora = reloj.GetUtcNow();
            var doc = await db.Documentos.FirstAsync(d => d.Id == documentoId, ct);
            var internos = Participantes(a).Where(p => p.UsuarioId is not null).Select(p => p.UsuarioId!.Value).Append(a.CreadoPor).Distinct().ToList();
            // La minuta: la ven y descargan los participantes del personal.
            var yaTienen = await db.PermisosRecurso.Where(p => p.DocumentoId == doc.Id && p.UsuarioId != null).Select(p => p.UsuarioId!.Value).ToListAsync(ct);
            foreach (var u in internos.Except(yaTienen).Where(u => u != yo))
                db.PermisosRecurso.Add(new PermisoRecurso { DocumentoId = doc.Id, UsuarioId = u, Nivel = NivelPermiso.Descargar, Motivo = "Participante de la reunión", OtorgadoPor = yo, CreadoEn = ahora });

            async Task<Guid> AnexoAsync(string titulo, byte[] contenido, string nombre, string tipo, string comentario)
            {
                ArchivoGuardado g;
                using (var ms = new MemoryStream(contenido, writable: false)) g = await almacenamiento.GuardarAsync(ms, NivelesAcceso.Confidencial, ct);
                var anexo = new Documento
                {
                    Codigo = await consecutivos.SiguienteAsync("documento", ct), Titulo = titulo, Asunto = $"Anexo de la minuta {codigo}", TipoDocumental = doc.TipoDocumental,
                    NivelAcceso = NivelesAcceso.Confidencial, Soporte = "ELE", FechaDocumento = a.Fecha, ExpedienteId = doc.ExpedienteId, UnidadId = doc.UnidadId, CreadoPor = a.CreadoPor,
                    AreaProductoraId = doc.AreaProductoraId, ProcesoProductorId = doc.ProcesoProductorId, Serie = doc.Serie, Remitente = doc.Remitente,
                    Folio = doc.ExpedienteId is { } e ? await consecutivos.SiguienteFolioAsync(e, ct) : null,
                };
                anexo.Versiones.Add(new VersionDocumento
                {
                    DocumentoId = anexo.Id, Numero = 1, NombreArchivo = nombre, TipoContenido = tipo, Tamano = g.Cifrado.Tamano, HuellaSha256 = g.Cifrado.HuellaSha256,
                    Proveedor = g.Proveedor, Ubicacion = g.Ubicacion, DekEnvuelta = g.Cifrado.DekEnvuelta, KekId = g.Cifrado.KekId, Comentario = comentario, CreadoPor = yo,
                });
                foreach (var u in internos)
                    anexo.Permisos.Add(new PermisoRecurso { DocumentoId = anexo.Id, UsuarioId = u, Nivel = NivelPermiso.Descargar, Motivo = "Participante de la reunión", OtorgadoPor = yo, CreadoEn = ahora });
                foreach (var f in RedaccionFormulario.RemitentesDe(await db.Borradores.AsNoTracking().FirstAsync(x => x.Id == borradorId, ct)).Except(internos))
                    anexo.Permisos.Add(new PermisoRecurso { DocumentoId = anexo.Id, UsuarioId = f, Nivel = NivelPermiso.Descargar, Motivo = "Firmante de la minuta", OtorgadoPor = yo, CreadoEn = ahora });
                db.Documentos.Add(anexo);
                await db.SaveChangesAsync(ct);
                return anexo.Id;
            }

            if (a.Grabacion is { } grab && a.GrabacionDocumentoId is null)
            {
                var bytes = await almacenamiento.LeerArchivoAsync(grab, ct);
                a.GrabacionDocumentoId = await AnexoAsync($"Grabación de la reunión: {a.Titulo}", bytes, a.GrabacionNombre ?? "grabacion.webm", a.GrabacionTipo ?? "audio/webm", "Grabación de la reunión");
                a.Grabacion = null;
                await almacenamiento.EliminarArchivoAsync(grab, CancellationToken.None);
            }
            if (a.Segmentos is { Length: > 2 } && a.TranscripcionDocumentoId is null)
                a.TranscripcionDocumentoId = await AnexoAsync($"Transcripción de la reunión: {a.Titulo}", Encoding.UTF8.GetBytes(TextoTranscripcion(a)),
                    $"transcripcion-{a.Fecha:yyyyMMdd}.txt", "text/plain; charset=utf-8", "Transcripción de la grabación");
            a.Estado = EstadoActaReunion.Archivada; a.DocumentoId = documentoId; a.ArchivadaEn = ahora;
            await db.SaveChangesAsync(ct);
            await sp.GetRequiredService<IRegistroBitacora>().RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acta_reunion.archivada",
                Descripcion: $"La minuta {codigo} «{a.Titulo}» quedó archivada con sus anexos.", EntidadTipo: "Documento", EntidadId: documentoId.ToString(),
                Detalle: new { acta = a.Id, grabacion = a.GrabacionDocumentoId, transcripcion = a.TranscripcionDocumentoId, expediente = doc.ExpedienteId }), ct);
            await sp.GetRequiredService<ServicioNotificaciones>().AUsuariosAsync(internos, new Aviso("acta_reunion.archivada", $"Minuta archivada: {codigo}",
                $"La minuta de «{a.Titulo}» ({a.Fecha:dd/MM/yyyy}) quedó emitida y archivada.", $"/documentos/{documentoId}"), yo, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "No se pudieron archivar los anexos de la minuta de reunión {Acta}.", a.Id);
        }
    }

    // ── Apoyo ──

    private static async Task<IResult> EncolarAsync(SgdiDbContext db, ActaReunion a, ClienteTranscripcion transcripcion, ClienteIa ia, IConfiguration config, CancellationToken ct)
    {
        var demo = Demostracion(transcripcion, ia, config);
        if (!transcripcion.Configurado && !demo)
        {
            a.Estado = EstadoActaReunion.Preparacion;
            await db.SaveChangesAsync(ct);
            return Respuestas.Error("La grabación quedó guardada, pero la transcripción no está configurada (Administración › Integraciones › Transcripción de audio). Puede pegar la transcripción o las notas.", 409);
        }
        if (!demo && a.Grabacion is { } g && g.Tamano > transcripcion.Maximo)
        {
            a.Estado = EstadoActaReunion.Preparacion;
            await db.SaveChangesAsync(ct);
            return Respuestas.Error($"La grabación pesa {g.Tamano / (1024 * 1024)} MB y el servicio configurado acepta hasta {transcripcion.Maximo / (1024 * 1024)} MB.", 409);
        }
        a.Estado = EstadoActaReunion.Transcribiendo; a.Segmentos = null; a.Propuesta = null; a.Error = null; a.Intentos = 0;
        await db.SaveChangesAsync(ct);
        ProcesadorActasReunion.Despertar();
        return Results.Accepted();
    }

    private static async Task ReemplazarGrabacionAsync(SgdiDbContext db, ServicioAlmacenamiento almacenamiento, ActaReunion a, byte[] contenido, string nombre, string tipo, CancellationToken ct)
    {
        var anterior = a.Grabacion;
        a.Grabacion = await almacenamiento.GuardarArchivoAsync(contenido, NivelesAcceso.Confidencial, ct);
        a.GrabacionNombre = nombre; a.GrabacionTipo = tipo;
        await db.SaveChangesAsync(ct);
        if (anterior is not null) await almacenamiento.EliminarArchivoAsync(anterior, CancellationToken.None);
    }

    private static async Task QuitarPartesAsync(SgdiDbContext db, ServicioAlmacenamiento almacenamiento, Guid actaId, CancellationToken ct)
    {
        var partes = await db.PartesGrabacionActa.Where(p => p.ActaId == actaId).ToListAsync(ct);
        if (partes.Count == 0) return;
        db.PartesGrabacionActa.RemoveRange(partes);
        await db.SaveChangesAsync(ct);
        foreach (var p in partes) await almacenamiento.EliminarArchivoAsync(p.Archivo, CancellationToken.None);
    }

    /// <summary>Expediente «Minutas de reunión {año} · {unidad}»: se busca por su clave y, si no existe, se abre (con la serie de actas si está en el cuadro).</summary>
    internal static async Task<(Guid? Id, string? Aviso)> ExpedienteAnualAsync(SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioConsecutivos consecutivos,
        ServicioProductor productor, IRegistroBitacora bitacora, Guid yo, Guid unidad, int anio, TimeProvider reloj, CancellationToken ct)
    {
        var clave = $"actas-reunion:{unidad:N}:{anio}";
        var id = await db.Expedientes.Where(e => e.ClaveExterna == clave && e.SistemaOrigenId == null && e.Estado == EstadoExpediente.Abierto).Select(e => (Guid?)e.Id).FirstOrDefaultAsync(ct);
        if (id is null)
        {
            var nombreUnidad = await db.Unidades.Where(u => u.Id == unidad).Select(u => u.Nombre).FirstAsync(ct);
            var serie = await db.Clasificacion.AnyAsync(n => n.Codigo == "ACTA" && n.Activo && n.Tipo != Dominio.Archivo.TipoNodoClasificacion.Seccion, ct) ? "ACTA" : null;
            var r = await productor.ResolverAsync(null, null, null, unidad, serie, ct);
            if (!r.Ok && serie is not null) { serie = null; r = await productor.ResolverAsync(null, null, null, unidad, null, ct); }
            if (!r.Ok) return (null, $"No se pudo abrir el expediente de minutas de la unidad ({r.Error}). Elija el expediente en el documento.");
            var e = new Expediente
            {
                Codigo = await consecutivos.SiguienteAsync("expediente", ct), Titulo = $"Minutas de reunión {anio} · {nombreUnidad}",
                Descripcion = "Minutas de las reuniones de la unidad, con sus grabaciones y transcripciones (se abre solo con la primera minuta del año).",
                Serie = serie, NivelAcceso = NivelesAcceso.Interno, UnidadId = unidad, ResponsableId = yo, CreadoPor = yo, AreaProductoraId = r.AreaId, ProcesoProductorId = r.ProcesoId,
                ClaveExterna = clave,
            };
            db.Expedientes.Add(e);
            await db.SaveChangesAsync(ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "expediente.apertura", Descripcion: $"Apertura automática del expediente {e.Codigo} «{e.Titulo}».",
                EntidadTipo: "Expediente", EntidadId: e.Id.ToString()), ct);
            id = e.Id;
        }
        // Quien prepara la minuta debe poder agregarle documentos.
        if (await acceso.NivelExpedienteAsync((await acceso.SolicitanteAsync(yo, ct)).SinPrestamos(), id.Value, ct) < NivelPermiso.Editar)
        {
            await DarAccesoExpedienteAsync(db, id.Value, [yo], yo, "Prepara minutas de reunión de la unidad", reloj, ct);
            await db.SaveChangesAsync(ct);
        }
        return (id, null);
    }

    private static async Task DarAccesoExpedienteAsync(SgdiDbContext db, Guid expedienteId, IReadOnlyList<Guid> usuarios, Guid otorga, string motivo, TimeProvider reloj, CancellationToken ct)
    {
        if (usuarios.Count == 0) return;
        var con = await db.PermisosRecurso.Where(p => p.ExpedienteId == expedienteId && p.UsuarioId != null && usuarios.Contains(p.UsuarioId!.Value) && !p.Negado && p.Nivel >= NivelPermiso.Editar)
            .Select(p => p.UsuarioId!.Value).ToListAsync(ct);
        foreach (var u in usuarios.Except(con))
            db.PermisosRecurso.Add(new PermisoRecurso { ExpedienteId = expedienteId, UsuarioId = u, Nivel = NivelPermiso.Editar, Motivo = motivo, OtorgadoPor = otorga, CreadoEn = reloj.GetUtcNow() });
    }

    internal static List<ParticipanteActa> Participantes(ActaReunion a) => Leer<List<ParticipanteActa>>(a.Participantes) ?? [];
    internal static List<string> Agenda(ActaReunion a) => Leer<List<string>>(a.Agenda) ?? [];
    internal static List<SegmentoTranscrito> Segmentos(ActaReunion a) => Leer<List<SegmentoTranscrito>>(a.Segmentos) ?? [];
    internal static Dictionary<string, string> Hablantes(ActaReunion a) => Leer<Dictionary<string, string>>(a.Hablantes) ?? [];
    internal static PropuestaActaReunion? Propuesta(ActaReunion a) => Leer<PropuestaActaReunion>(a.Propuesta);

    private static T? Leer<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<T>(json, Json); }
        catch (JsonException) { return null; }
    }

    private static string? Vacio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
    private static bool HoraValida(string h) => TimeOnly.TryParseExact(h, "HH:mm", out _);

    private static DateOnly FechaLocal(DateTimeOffset t, string zona)
    {
        try { return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t, TimeZoneInfo.FindSystemTimeZoneById(zona)).DateTime); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { return DateOnly.FromDateTime(t.UtcDateTime); }
    }

    /// <summary>Recorta y limpia la propuesta que llega de la pantalla o de la IA.</summary>
    internal static PropuestaActaReunion Limpiar(PropuestaActaReunion p)
    {
        static string T(string? s, int n) { var x = (s ?? "").Trim(); return x.Length > n ? x[..n] : x; }
        static string? N(string? s, int n) { var x = T(s, n); return x.Length == 0 ? null : x; }
        static int? S(int? s) => s is >= 0 and < 86_400 ? s : null;
        return new PropuestaActaReunion(N(p.Resumen, 4000),
            (p.Puntos ?? []).Where(x => !string.IsNullOrWhiteSpace(x.Titulo) || !string.IsNullOrWhiteSpace(x.Desarrollo)).Select(x => new PuntoActaReunion(T(x.Titulo, 300), T(x.Desarrollo, 20_000), S(x.Segundo))).ToList(),
            (p.Acuerdos ?? []).Where(x => !string.IsNullOrWhiteSpace(x.Texto)).Select(x => new AcuerdoActaReunion(T(x.Texto, 4000), N(x.Responsable, 200), N(x.Plazo, 100), S(x.Segundo))).ToList(),
            (p.Pendientes ?? []).Select(x => T(x, 1000)).Where(x => x.Length > 0).ToList(),
            (p.Faltantes ?? []).Select(x => T(x, 500)).Where(x => x.Length > 0).ToList());
    }

    /// <summary>
    /// Texto pegado → segmentos. Reconoce «Nombre: texto» y «[00:12] Nombre: texto» (como exportan Teams y Zoom); cada nombre
    /// distinto es una voz. Sin marcas, cada párrafo es un turno sin hablante.
    /// </summary>
    internal static (List<SegmentoTranscrito> Segmentos, Dictionary<string, string> Hablantes) SegmentosDeTexto(string texto, IReadOnlyList<ParticipanteActa> participantes)
    {
        var segmentos = new List<SegmentoTranscrito>();
        var voces = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var hablantes = new Dictionary<string, string>();
        foreach (var linea0 in texto.Replace("\r\n", "\n").Split('\n'))
        {
            var linea = linea0.Trim();
            if (linea.Length == 0) continue;
            long inicio = segmentos.Count == 0 ? 0 : segmentos[^1].Inicio + 1000;
            var mm = MarcaTiempo().Match(linea);
            if (mm.Success)
            {
                var partes = mm.Groups[1].Value.Split(':').Select(int.Parse).ToArray();
                inicio = (partes.Length == 3 ? partes[0] * 3600 + partes[1] * 60 + partes[2] : partes[0] * 60 + partes[1]) * 1000L;
                linea = linea[mm.Length..].Trim();
            }
            string? voz = null;
            var mh = Hablante().Match(linea);
            if (mh.Success)
            {
                var nombre = mh.Groups[1].Value.Trim();
                if (!voces.TryGetValue(nombre, out voz))
                {
                    voz = (voces.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    voces[nombre] = voz;
                    hablantes[voz] = participantes.FirstOrDefault(p => p.Nombre.Contains(nombre, StringComparison.OrdinalIgnoreCase))?.Nombre ?? nombre;
                }
                linea = linea[mh.Length..].Trim();
            }
            if (linea.Length == 0) continue;
            segmentos.Add(new SegmentoTranscrito(inicio, 1000, voz, linea.Length > 20_000 ? linea[..20_000] : linea));
        }
        return (segmentos, hablantes);
    }

    [GeneratedRegex(@"^\[?(\d{1,2}:\d{2}(?::\d{2})?)\]?\s*[-–]?\s*")]
    private static partial Regex MarcaTiempo();

    [GeneratedRegex(@"^([A-ZÁÉÍÓÚÑÜ][\p{L}.'\- ]{1,60}?)\s*:\s+")]
    private static partial Regex Hablante();

    /// <summary>Transcripción en texto plano para el anexo: «[mm:ss] Nombre: texto».</summary>
    internal static string TextoTranscripcion(ActaReunion a)
    {
        var hablantes = Hablantes(a);
        var sb = new StringBuilder();
        sb.AppendLine($"Transcripción de la reunión «{a.Titulo}» del {a.Fecha:dd/MM/yyyy}");
        sb.AppendLine("Generada automáticamente a partir de la grabación; la minuta firmada es el documento oficial.");
        sb.AppendLine();
        foreach (var t in TranscripcionActasApi.Turnos(Segmentos(a)))
            sb.AppendLine($"[{TranscripcionActasApi.Marca(t.Inicio)}] {(t.Hablante is null ? "" : (hablantes.GetValueOrDefault(t.Hablante) ?? $"Voz {t.Hablante}") + ": ")}{t.Texto}");
        return sb.ToString();
    }

    /// <summary>Cuerpo de la minuta (HTML depurable): datos, participantes, agenda, desarrollo, acuerdos y pendientes.</summary>
    /// <summary>
    /// Modelo predeterminado del contenido de la minuta (el de la plantilla «Minuta de reunión» que se siembra). La organización lo
    /// ajusta en Administración › Tipos documentales › Plantillas: puede mover, quitar o rodear de texto los bloques {{minuta_…}}.
    /// Las líneas con datos del encabezado ({{consecutivo}}, {{fecha}}, {{asunto}}…) las pone el sistema arriba del documento.
    /// </summary>
    public const string ModeloPredeterminado = Semilla.ModeloMinuta;

    /// <summary>Variables propias de la plantilla de minuta: bloques (párrafo propio) y datos sueltos (dentro de un texto).</summary>
    public static readonly IReadOnlyList<(string Nombre, string Descripcion)> VariablesMinuta =
    [
        ("minuta_datos", "Minuta: fecha, hora, lugar y modalidad en una línea"), ("minuta_participantes", "Minuta: tabla de participantes y asistencia"),
        ("minuta_agenda", "Minuta: puntos de agenda numerados"), ("minuta_resumen", "Minuta: resumen de la reunión"),
        ("minuta_desarrollo", "Minuta: desarrollo por punto"), ("minuta_acuerdos", "Minuta: tabla de acuerdos con responsable y plazo"),
        ("minuta_pendientes", "Minuta: temas pendientes"), ("minuta_cierre", "Minuta: frase de cierre con la hora de fin"),
        ("minuta_titulo", "Minuta: nombre de la reunión"), ("minuta_fecha_reunion", "Minuta: fecha de la reunión"),
        ("minuta_hora_inicio", "Minuta: hora de inicio"), ("minuta_hora_fin", "Minuta: hora de fin"),
        ("minuta_lugar", "Minuta: lugar o enlace"), ("minuta_modalidad", "Minuta: modalidad (presencial, virtual o mixta)"),
    ];

    private static readonly string[] Bloques = ["minuta_datos", "minuta_participantes", "minuta_agenda", "minuta_resumen", "minuta_desarrollo", "minuta_acuerdos", "minuta_pendientes", "minuta_cierre"];

    /// <summary>¿El texto de una plantilla trae bloques de minuta?</summary>
    public static bool EsModeloMinuta(string? modelo) => modelo is not null && modelo.Contains("{{minuta_", StringComparison.OrdinalIgnoreCase);

    /// <summary>La minuta con el modelo predeterminado.</summary>
    internal static string Html(ActaReunion a, PropuestaActaReunion p) => Componer(ModeloPredeterminado, a, p);

    /// <summary>
    /// Arma el cuerpo de la minuta con el modelo de la plantilla: los bloques se reemplazan por su contenido; un título en negrita
    /// justo antes de un bloque se vuelve encabezado y, si el bloque queda vacío (sin resumen o sin pendientes), se quitan los dos.
    /// </summary>
    internal static string Componer(string modelo, ActaReunion a, PropuestaActaReunion p)
    {
        if (!EsModeloMinuta(modelo)) modelo = ModeloPredeterminado;
        var contenido = ContenidoBloques(a, p);
        var vars = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["minuta_titulo"] = a.Titulo, ["minuta_fecha_reunion"] = a.Fecha.ToString("dd/MM/yyyy"), ["minuta_hora_inicio"] = a.HoraInicio ?? "",
            ["minuta_hora_fin"] = a.HoraFin ?? "", ["minuta_lugar"] = a.Lugar ?? "", ["minuta_modalidad"] = a.Modalidad,
        };
        foreach (var b in Bloques) vars[b] = "MINUTABLOQUE" + b.ToUpperInvariant();
        var html = RedaccionFormulario.CuerpoDesdeModelo(modelo, vars);
        // Cada bloque va fuera de párrafo (son tablas, listas o varios párrafos).
        html = Regex.Replace(html, @"(?:<br\s*/?>\s*)?MINUTABLOQUE(MINUTA_[A-Z_]+)(?:\s*<br\s*/?>)?", m => $"</p>§{m.Groups[1].Value.ToLowerInvariant()}§<p>");
        html = Regex.Replace(html, @"<p>\s*</p>", "");
        html = Regex.Replace(html, @"<p>\s*<strong>([^<]{1,150})</strong>\s*</p>\s*§(minuta_[a-z_]+)§", m =>
            contenido.GetValueOrDefault(m.Groups[2].Value) is { Length: > 0 } ? $"<h3>{m.Groups[1].Value}</h3>§{m.Groups[2].Value}§" : "");
        html = Regex.Replace(html, @"§(minuta_[a-z_]+)§", m => contenido.GetValueOrDefault(m.Groups[1].Value) ?? "");
        return html;
    }

    private static Dictionary<string, string> ContenidoBloques(ActaReunion a, PropuestaActaReunion p)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        static string Parrafos(string s) => string.Join("", s.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(x => $"<p>{E(x.Trim()).Replace("\n", "<br>")}</p>"));
        var r = new Dictionary<string, string>();
        var hora = a.HoraInicio is null ? "" : a.HoraFin is null ? $" · <strong>Hora:</strong> {E(a.HoraInicio)}" : $" · <strong>Hora:</strong> de {E(a.HoraInicio)} a {E(a.HoraFin)}";
        r["minuta_datos"] = $"<p><strong>Fecha:</strong> {a.Fecha:dd/MM/yyyy}{hora}{(a.Lugar is null ? "" : $" · <strong>Lugar:</strong> {E(a.Lugar)}")} · <strong>Modalidad:</strong> {E(a.Modalidad)}</p>";
        var participantes = Participantes(a);
        r["minuta_participantes"] = participantes.Count == 0 ? "" :
            "<table><thead><tr><th>Nombre</th><th>Cargo o entidad</th><th>Asistencia</th></tr></thead><tbody>"
            + string.Concat(participantes.Select(x => $"<tr><td>{E(x.Nombre)}</td><td>{E(string.Join(", ", new[] { x.Cargo, x.Entidad }.Where(c => !string.IsNullOrWhiteSpace(c))))}</td><td>{E(x.Asistencia)}</td></tr>"))
            + "</tbody></table>";
        var agenda = Agenda(a);
        r["minuta_agenda"] = agenda.Count == 0 ? "" : "<ol>" + string.Concat(agenda.Select(x => $"<li>{E(x)}</li>")) + "</ol>";
        r["minuta_resumen"] = p.Resumen is { Length: > 0 } res ? Parrafos(res) : "";
        var n = 0;
        r["minuta_desarrollo"] = string.Concat(p.Puntos.Select(x => $"<h4>{++n}. {E(x.Titulo)}</h4>" + Parrafos(x.Desarrollo.Length > 0 ? x.Desarrollo : "[Completar el desarrollo de este punto.]")));
        n = 0;
        r["minuta_acuerdos"] = p.Acuerdos.Count == 0 ? "<p>No se tomaron acuerdos.</p>" :
            "<table><thead><tr><th>N.º</th><th>Acuerdo</th><th>Responsable</th><th>Plazo</th></tr></thead><tbody>"
            + string.Concat(p.Acuerdos.Select(x => $"<tr><td>{++n}</td><td>{E(x.Texto)}</td><td>{E(x.Responsable ?? "[Por definir]")}</td><td>{E(x.Plazo ?? "[Por definir]")}</td></tr>"))
            + "</tbody></table>";
        r["minuta_pendientes"] = p.Pendientes.Count == 0 ? "" : "<ul>" + string.Concat(p.Pendientes.Select(x => $"<li>{E(x)}</li>")) + "</ul>";
        r["minuta_cierre"] = $"<p>Sin más asuntos que tratar, se levanta la reunión{(a.HoraFin is null ? "" : $" a las {E(a.HoraFin)}")}.</p>";
        return r;
    }

    // ── Propuesta de la IA ──

    internal const string InstruccionesIa =
        "Eres la secretaría que redacta las minutas de reunión de una institución pública costarricense. Recibes los datos de una reunión (participantes y agenda) y su transcripción por voces, " +
        "con la marca de tiempo en segundos de cada intervención. Redacta la propuesta de la minuta en español formal e impersonal (\"se acuerda\", \"se informa\"). " +
        "No inventes nada: si un dato (responsable, plazo, cifra) no se dijo, déjalo en null y agrégalo a \"faltantes\". " +
        "Devuelve SOLO un JSON con esta forma: {\"hablantes\": {\"<voz>\": \"<nombre del participante>\"} (solo si se deduce con claridad, por ejemplo porque se presentan o los llaman por su nombre), " +
        "\"resumen\": string (3 a 6 líneas), \"puntos\": [{\"titulo\": string, \"desarrollo\": string, \"segundo\": number|null}], " +
        "\"acuerdos\": [{\"texto\": string (redactado como acuerdo: «Se acuerda…»), \"responsable\": string|null (persona o unidad), \"plazo\": string|null (fecha o plazo dicho), \"segundo\": number|null}], " +
        "\"pendientes\": [string] (temas que quedaron abiertos), \"faltantes\": [string] (datos que hay que completar)}. " +
        "Los puntos siguen la agenda si la hay; los temas fuera de agenda van en un punto «Asuntos varios». ";

    internal static string DatosParaIa(ActaReunion a)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Reunión: {a.Titulo}. Fecha: {a.Fecha:dd/MM/yyyy}. Modalidad: {a.Modalidad}.");
        sb.AppendLine(a.Literal ? "Estilo: desarrollo detallado, cercano a lo literal en las intervenciones importantes." : "Estilo: desarrollo resumido de cada punto.");
        sb.AppendLine("Participantes:");
        foreach (var p in Participantes(a)) sb.AppendLine($"- {p.Nombre}{(p.Cargo is null ? "" : $", {p.Cargo}")}{(p.Entidad is null ? "" : $" ({p.Entidad})")} · {p.Asistencia}");
        var agenda = Agenda(a);
        if (agenda.Count > 0) { sb.AppendLine("Agenda:"); for (var i = 0; i < agenda.Count; i++) sb.AppendLine($"{i + 1}. {agenda[i]}"); }
        var hablantes = Hablantes(a);
        sb.AppendLine("Transcripción (segundo · voz: texto):");
        foreach (var t in TranscripcionActasApi.Turnos(Segmentos(a)))
        {
            var voz = t.Hablante is null ? "?" : hablantes.TryGetValue(t.Hablante, out var n) ? $"{t.Hablante} ({n})" : t.Hablante;
            sb.AppendLine($"{t.Inicio / 1000} · {voz}: {t.Texto}");
            if (sb.Length > MaxTextoIa) { sb.AppendLine("[La transcripción continúa; se recortó por longitud.]"); break; }
        }
        return sb.ToString();
    }

    /// <summary>Lee la respuesta de la IA; lo que no tenga la forma esperada se descarta.</summary>
    internal static (PropuestaActaReunion Propuesta, Dictionary<string, string> Hablantes) LeerIa(JsonObject j)
    {
        static string? S(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;
        static int? I(JsonNode? n) => n is JsonValue v && (v.TryGetValue<int>(out var i) ? i : v.TryGetValue<double>(out var d) ? (int)d : -1) is var x and >= 0 ? x : null;
        var hablantes = new Dictionary<string, string>();
        if (j["hablantes"] is JsonObject h)
            foreach (var (k, v) in h) if (S(v) is { } nombre && k.Length <= 20) hablantes[k] = nombre;
        var puntos = (j["puntos"] as JsonArray ?? []).OfType<JsonObject>().Select(x => new PuntoActaReunion(S(x["titulo"]) ?? "Punto", S(x["desarrollo"]) ?? "", I(x["segundo"]))).ToList();
        var acuerdos = (j["acuerdos"] as JsonArray ?? []).OfType<JsonObject>().Where(x => S(x["texto"]) is not null)
            .Select(x => new AcuerdoActaReunion(S(x["texto"])!, S(x["responsable"]), S(x["plazo"]), I(x["segundo"]))).ToList();
        var pendientes = (j["pendientes"] as JsonArray ?? []).Select(S).OfType<string>().ToList();
        var faltantes = (j["faltantes"] as JsonArray ?? []).Select(S).OfType<string>().ToList();
        return (Limpiar(new PropuestaActaReunion(S(j["resumen"]), puntos, acuerdos, pendientes, faltantes)), hablantes);
    }

    /// <summary>Sin IA: la agenda como puntos vacíos, para redactarlos a mano desde la transcripción.</summary>
    internal static PropuestaActaReunion PropuestaBase(ActaReunion a, string motivo)
        => new(null, Agenda(a).Select(t => new PuntoActaReunion(t, "", null)).ToList(), [], [], [motivo]);
}
