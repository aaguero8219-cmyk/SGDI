using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Correo;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

/// <summary>Datos de la captura: dónde queda el correo y con qué clasificación.</summary>
public sealed record DatosCaptura(Guid? ExpedienteId, [MaxLength(60)] string? Serie, [Required, MaxLength(10)] string NivelAcceso, [MaxLength(60)] string? TipoDocumental,
    bool Adjuntos = true, Guid? AreaProductoraId = null, Guid? ProcesoProductorId = null, bool Repetir = false);

/// <summary>
/// Captura de correo electrónico: un .eml o un .msg de Outlook se registra como documento (el mensaje original, que es la
/// evidencia, con asunto, remitente, destinatarios y fecha como metadatos) y cada adjunto como documento propio enlazado
/// al mensaje, todo en el mismo expediente y foliado en orden. Detecta el mismo mensaje capturado dos veces.
/// </summary>
public static class CapturaCorreoApi
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapPost("/api/correo/captura", Capturar).WithTags("Documentos").RequierePermiso(Permisos.DocumentosCrear).DisableAntiforgery();

    private static async Task<IResult> Capturar(HttpRequest req, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioConsecutivos consecutivos,
        ServicioAlmacenamiento almacenamiento, IServicioParametros parametros, IRegistroBitacora bitacora, ServicioProductor productor, CancellationToken ct)
    {
        if (!req.HasFormContentType) return Respuestas.Error("Envíe el correo como formulario multipart (parte «archivo» y parte «datos»).");
        var form = await req.ReadFormAsync(ct);
        DatosCaptura? d;
        try { d = JsonSerializer.Deserialize<DatosCaptura>(form["datos"].ToString() is { Length: > 0 } t ? t : "{}", Json); }
        catch (JsonException) { d = null; }
        if (d is null || string.IsNullOrWhiteSpace(d.NivelAcceso)) return Respuestas.Validacion("datos", "Faltan los datos de la captura (nivel de acceso).");
        var archivo = form.Files["archivo"];
        if (archivo is null || archivo.Length == 0) return Respuestas.Validacion("archivo", "Adjunte el correo (.eml o .msg).");
        var ext = Path.GetExtension(archivo.FileName).ToLowerInvariant();
        if (ext is not (".eml" or ".msg")) return Respuestas.Validacion("archivo", "Solo se capturan correos .eml o .msg.");
        var maxMb = await parametros.EnteroAsync(ClavesParametro.TamanoMaximoMb, 50, ct);
        if (archivo.Length > maxMb * 1024L * 1024L) return Respuestas.Validacion("archivo", $"El correo supera el máximo de {maxMb} MB.");

        byte[] bytes;
        using (var ms = new MemoryStream()) { await archivo.CopyToAsync(ms, ct); bytes = ms.ToArray(); }
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        return await CapturarAsync(bytes, archivo.FileName, d, sol, db, acceso, consecutivos, almacenamiento, parametros, bitacora, productor, null, ct);
    }

    /// <summary>
    /// Registra un correo (.eml o .msg) ya leído: lo usan la captura manual y los buzones de captura automática.
    /// <paramref name="alCrear"/> recibe el documento del mensaje cuando se registra.
    /// </summary>
    internal static async Task<IResult> CapturarAsync(byte[] bytes, string nombreArchivo, DatosCaptura d, Solicitante sol, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ServicioConsecutivos consecutivos, ServicioAlmacenamiento almacenamiento, IServicioParametros parametros, IRegistroBitacora bitacora, ServicioProductor productor,
        Action<Documento>? alCrear, CancellationToken ct)
    {
        var ext = Path.GetExtension(nombreArchivo).ToLowerInvariant();
        var maxMb = await parametros.EnteroAsync(ClavesParametro.TamanoMaximoMb, 50, ct);
        MensajeCapturado m;
        try { m = LectorCorreo.Leer(bytes, nombreArchivo); }
        catch (FormatException ex) { return Respuestas.Validacion("archivo", ex.Message); }

        // Validación de la clasificación (la misma que al registrar un documento).
        if (!await db.Catalogos.AnyAsync(c => c.Catalogo == "nivel_acceso" && c.Codigo == d.NivelAcceso && c.Activo, ct)) return Respuestas.Validacion("nivelAcceso", "Nivel de acceso no válido.");
        if (!ControlAccesoDocumentos.PuedeClasificar(d.NivelAcceso, sol)) return Respuestas.Validacion("nivelAcceso", "No puede clasificar como restringido sin el permiso correspondiente.");
        var tipo = string.IsNullOrWhiteSpace(d.TipoDocumental) ? "COR" : d.TipoDocumental.Trim();
        if (!await db.Catalogos.AnyAsync(c => c.Catalogo == "tipo_documental" && c.Codigo == tipo && c.Activo, ct))
            tipo = await db.Catalogos.AnyAsync(c => c.Catalogo == "tipo_documental" && c.Codigo == "OFI" && c.Activo, ct) ? "OFI" : tipo;
        Expediente? exp = null;
        if (d.ExpedienteId is { } eid)
        {
            exp = await ControlAccesoDocumentos.Filtrar(db.Expedientes, sol).FirstOrDefaultAsync(e => e.Id == eid, ct);
            if (exp is null) return Respuestas.Validacion("expedienteId", "El expediente no existe o no lo puede ver.");
            if (exp.Estado == EstadoExpediente.Cerrado) return Respuestas.Validacion("expedienteId", "El expediente está cerrado.");
            if (await acceso.NivelExpedienteAsync(sol.SinPrestamos(), eid, ct) < NivelPermiso.Editar)
                return Respuestas.Validacion("expedienteId", "Su acceso a ese expediente no le permite agregarle documentos.");
        }
        else if (string.IsNullOrWhiteSpace(d.Serie)) return Respuestas.Validacion("serie", "Elija un expediente o, para dejarlo suelto, su serie.");
        else if (!await db.Clasificacion.AnyAsync(n => n.Codigo == d.Serie && n.Activo && n.Tipo != Sgdi.Dominio.Archivo.TipoNodoClasificacion.Seccion, ct))
            return Respuestas.Validacion("serie", "La serie no existe.");
        var prod = await productor.ResolverAsync(d.AreaProductoraId, d.ProcesoProductorId, exp?.Id, exp?.UnidadId ?? sol.UnidadId, exp is null ? d.Serie : null, ct);
        if (!prod.Ok) return Respuestas.Validacion(prod.Campo!, prod.Error!);

        // El mismo mensaje no se captura dos veces sin querer (por su Message-ID o, si no tiene, por su huella).
        var referencia = !string.IsNullOrWhiteSpace(m.MessageId) ? $"msgid:{m.MessageId.Trim('<', '>', ' ')}" : $"sha256:{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant()}";
        if (referencia.Length > 120) referencia = referencia[..120];
        if (!d.Repetir && await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol)
                .Where(x => x.SistemaOrigenId == null && x.ReferenciaExterna == referencia && x.Estado == EstadoDocumento.Registrado).Select(x => x.Codigo).FirstOrDefaultAsync(ct) is { } ya)
            return Respuestas.Error($"Este correo ya se capturó como {ya}.", 409, extra: new Dictionary<string, object?> { ["documento"] = ya });

        var permitidas = await parametros.PermitidasAsync(ct);
        var omitidos = m.Omitidos.ToList();
        var adjuntos = new List<AdjuntoCorreo>();
        if (d.Adjuntos)
            foreach (var a in m.Adjuntos)
            {
                var e = Path.GetExtension(a.Nombre).TrimStart('.').ToLowerInvariant();
                if (a.Contenido.Length == 0) omitidos.Add($"{a.Nombre} (vacío)");
                else if (a.Contenido.Length > maxMb * 1024L * 1024L) omitidos.Add($"{a.Nombre} (supera {maxMb} MB)");
                else if (!permitidas.Contains(e, StringComparer.OrdinalIgnoreCase)) omitidos.Add($"{a.Nombre} (tipo .{e} no permitido)");
                else adjuntos.Add(a);
            }

        var asunto = string.IsNullOrWhiteSpace(m.Asunto) ? "(sin asunto)" : m.Asunto.Trim();
        var fecha = m.Fecha is { } f ? DateOnly.FromDateTime(f.UtcDateTime) : (DateOnly?)null;
        static string? Corto(string? s, int n) => string.IsNullOrWhiteSpace(s) ? null : s.Length > n ? s[..(n - 1)] + "…" : s.Trim();
        Documento Nuevo(string titulo, string? asuntoDoc, string tipoDoc) => new()
        {
            Codigo = "", Titulo = Corto(titulo, 300)!, Asunto = Corto(asuntoDoc, 2000), TipoDocumental = tipoDoc, NivelAcceso = d.NivelAcceso, Soporte = "ELE",
            CanalRecepcion = "COR", Remitente = Corto(m.De, 250), Destinatario = Corto(m.Para, 250), FechaDocumento = fecha, ExpedienteId = exp?.Id,
            UnidadId = exp?.UnidadId ?? sol.UnidadId, CreadoPor = sol.UsuarioId, AreaProductoraId = prod.AreaId, ProcesoProductorId = prod.ProcesoId,
            Serie = exp is null ? d.Serie : null, PalabrasClave = "correo electrónico",
        };

        async Task<Documento> GuardarAsync(Documento doc, byte[] contenido, string nombre, string tipoContenido, string comentario)
        {
            doc.Codigo = await consecutivos.SiguienteAsync("documento", ct);
            if (exp is not null) doc.Folio = await consecutivos.SiguienteFolioAsync(exp.Id, ct);
            ArchivoGuardado g;
            using (var s = new MemoryStream(contenido)) g = await almacenamiento.GuardarAsync(s, d.NivelAcceso, ct);
            doc.Versiones.Add(new VersionDocumento
            {
                DocumentoId = doc.Id, Numero = 1, NombreArchivo = nombre, TipoContenido = tipoContenido, Tamano = g.Cifrado.Tamano, HuellaSha256 = g.Cifrado.HuellaSha256,
                Proveedor = g.Proveedor, Ubicacion = g.Ubicacion, DekEnvuelta = g.Cifrado.DekEnvuelta, KekId = g.Cifrado.KekId, Comentario = comentario, CreadoPor = sol.UsuarioId,
            });
            db.Documentos.Add(doc);
            return doc;
        }

        var cuerpo = m.Cuerpo is { Length: > 1500 } c ? c[..1500] + "…" : m.Cuerpo;
        var mensaje = Nuevo(asunto, $"De: {m.De}\nPara: {m.Para}" + (m.Cc is null ? "" : $"\nCC: {m.Cc}") + (m.Fecha is { } mf ? $"\nFecha: {mf:yyyy-MM-dd HH:mm} UTC" : "")
            + (adjuntos.Count > 0 ? $"\nAdjuntos: {string.Join(", ", adjuntos.Select(a => a.Nombre))}" : "") + (cuerpo is null ? "" : $"\n\n{cuerpo}"), tipo);
        mensaje.ReferenciaExterna = referencia;
        var nombreMensaje = Documentos.NombreSeguro(nombreArchivo);
        await GuardarAsync(mensaje, bytes, nombreMensaje, ext == ".eml" ? "message/rfc822" : "application/vnd.ms-outlook", $"Correo capturado ({m.Formato})");
        var creados = new List<Documento>();
        foreach (var a in adjuntos)
        {
            var doc = Nuevo($"{Path.GetFileNameWithoutExtension(a.Nombre)} (adjunto)", $"Adjunto del correo «{asunto}».", await TipoAdjuntoAsync(db, ct));
            doc.CorreoOrigenId = mensaje.Id;
            creados.Add(await GuardarAsync(doc, a.Contenido, Documentos.NombreSeguro(a.Nombre), Documentos.TipoSeguro(a.Nombre), $"Adjunto de {mensaje.Codigo}"));
        }
        await db.SaveChangesAsync(ct);
        alCrear?.Invoke(mensaje);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.captura_correo",
            Descripcion: $"Captura del correo «{Corto(asunto, 120)}» como {mensaje.Codigo} con {creados.Count} adjunto(s)" + (exp is null ? "." : $" en {exp.Codigo}.")
                + (omitidos.Count > 0 ? $" Omitidos: {string.Join("; ", omitidos)}." : ""),
            EntidadTipo: "Documento", EntidadId: mensaje.Id.ToString(), Detalle: new { m.Formato, m.MessageId, adjuntos = creados.Select(x => x.Codigo), omitidos }), ct);
        return Results.Created($"/api/documentos/{mensaje.Id}", new
        {
            mensaje = new { mensaje.Id, mensaje.Codigo, mensaje.Titulo, mensaje.Folio },
            adjuntos = creados.Select(x => new { x.Id, x.Codigo, x.Titulo, x.Folio }),
            omitidos,
            correo = new { m.Formato, m.Asunto, m.De, m.Para, m.Cc, m.Fecha },
        });
    }

    private static async Task<string> TipoAdjuntoAsync(SgdiDbContext db, CancellationToken ct)
        => await db.Catalogos.AnyAsync(c => c.Catalogo == "tipo_documental" && c.Codigo == "ANX" && c.Activo, ct) ? "ANX" : "INF";
}
