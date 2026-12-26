using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Busqueda;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Digitalizacion;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record LoteListaDto(Guid Id, string Codigo, string Descripcion, EstadoLote Estado, string? Expediente, string TipoDocumental, string NivelAcceso,
    string? Creador, DateTimeOffset CreadoEn, int Items, int Pendientes, int Aprobados, int Rechazados);
public sealed record ItemLoteDto(Guid Id, int Orden, string Titulo, DateOnly? FechaDocumento, string NombreArchivo, string TipoContenido, long Tamano, int? Paginas,
    string? Alertas, EstadoItemLote Estado, string? Observacion, Guid? DocumentoId, string HuellaSha256,
    string? TipoDocumental = null, string? Asunto = null, string? Remitente = null, string? PalabrasClave = null, bool SugeridoIa = false, double? ConfianzaIa = null,
    string? NotaIa = null, Guid? CapturaId = null, int? PaginaDesde = null, int? PaginaHasta = null);
public sealed record LoteDto(Guid Id, string Codigo, string Descripcion, EstadoLote Estado, Guid? ExpedienteId, string? Expediente, string TipoDocumental, string NivelAcceso,
    string? Serie, Guid CreadoPor, string? Creador, string? Controlador, DateTimeOffset CreadoEn, DateTimeOffset? CerradoEn, IReadOnlyList<ItemLoteDto> Items,
    string? AreaProductora = null, string? ProcesoProductor = null, bool CopiaAutentica = false, int? ResolucionPpi = null, string? ModoColor = null, string? Escaner = null);
public sealed record SolicitudLote([Required, MaxLength(500)] string Descripcion, Guid? ExpedienteId, [Required, MaxLength(60)] string TipoDocumental,
    [Required, MaxLength(10)] string NivelAcceso, [MaxLength(60)] string? Serie, Guid? UnidadId, Guid? AreaProductoraId = null, Guid? ProcesoProductorId = null,
    bool CopiaAutentica = false, [Range(75, 2400)] int? ResolucionPpi = null, [MaxLength(20)] string? ModoColor = null, [MaxLength(120)] string? Escaner = null);
public sealed record SolicitudItem([Required, MaxLength(300)] string Titulo, DateOnly? FechaDocumento, [MaxLength(60)] string? TipoDocumental = null,
    [MaxLength(2000)] string? Asunto = null, [MaxLength(300)] string? Remitente = null, [MaxLength(500)] string? PalabrasClave = null, bool DatosCompletos = false);
public sealed record SolicitudControl(bool Aprobado, [MaxLength(500)] string? Observacion);

/// <summary>
/// Digitalización por lotes: se cargan muchos archivos escaneados (cada uno se cifra al recibirlo), se revisan con alertas
/// automáticas (duplicados, archivos muy livianos, PDF sin texto) y otra persona hace el control de calidad. Al cerrar el
/// lote, lo aprobado queda registrado como documentos (foliados en el expediente destino) sin volver a cifrar; lo rechazado
/// se destruye.
/// </summary>
public static class Digitalizacion
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/lotes").WithTags("Digitalización");
        g.MapGet("/", Listar).RequiereAlgunPermiso(Permisos.DigitalizacionGestionar, Permisos.DigitalizacionControlar);
        g.MapGet("/{id:guid}", Obtener).RequiereAlgunPermiso(Permisos.DigitalizacionGestionar, Permisos.DigitalizacionControlar);
        g.MapPost("/", Crear).RequierePermiso(Permisos.DigitalizacionGestionar);
        g.MapPost("/{id:guid}/items", Cargar).RequierePermiso(Permisos.DigitalizacionGestionar).DisableAntiforgery();
        g.MapPut("/{id:guid}/items/{itemId:guid}", EditarItem).RequierePermiso(Permisos.DigitalizacionGestionar);
        g.MapPost("/{id:guid}/items/{itemId:guid}/reemplazar", Reemplazar).RequierePermiso(Permisos.DigitalizacionGestionar).DisableAntiforgery();
        g.MapDelete("/{id:guid}/items/{itemId:guid}", QuitarItem).RequierePermiso(Permisos.DigitalizacionGestionar);
        g.MapGet("/{id:guid}/items/{itemId:guid}/contenido", Contenido).RequiereAlgunPermiso(Permisos.DigitalizacionGestionar, Permisos.DigitalizacionControlar);
        g.MapPost("/{id:guid}/enviar", EnviarControl).RequierePermiso(Permisos.DigitalizacionGestionar);
        g.MapPost("/{id:guid}/items/{itemId:guid}/control", Controlar).RequierePermiso(Permisos.DigitalizacionControlar);
        g.MapPost("/{id:guid}/devolver", Devolver).RequierePermiso(Permisos.DigitalizacionControlar);
        g.MapPost("/{id:guid}/cerrar", Cerrar).RequierePermiso(Permisos.DigitalizacionControlar);
    }

    /// <summary>
    /// Un lote se ve si la persona puede ver documentos de su nivel de acceso y, si es confidencial o restringido, además es de
    /// su unidad, lo abrió ella o tiene «ver confidenciales de otras unidades» (la misma regla que los documentos).
    /// </summary>
    internal static async Task<bool> VeAsync(HttpContext http, ControlAccesoDocumentos acceso, LoteDigitalizacion lote, CancellationToken ct)
        => Ve(await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct), lote.NivelAcceso, lote.UnidadId, lote.CreadoPor);

    internal static bool Ve(Solicitante sol, string nivel, Guid? unidad, Guid creador)
        => ControlAccesoDocumentos.PuedeClasificar(nivel, sol)
           && (nivel is not (NivelesAcceso.Confidencial or NivelesAcceso.Restringido)
               || creador == sol.UsuarioId || (unidad is not null && unidad == sol.UnidadId) || sol.Permisos.Contains(Permisos.DocumentosConfidenciales));

    /// <summary>Cargar, corregir o quitar escaneos: quien abrió el lote o quien puede agregar documentos al expediente destino.</summary>
    internal static async Task<IResult?> EscribeAsync(HttpContext http, ControlAccesoDocumentos acceso, LoteDigitalizacion lote, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        if (!ControlAccesoDocumentos.PuedeClasificar(lote.NivelAcceso, sol)) return Respuestas.NoEncontrado("El lote");
        if (lote.CreadoPor == sol.UsuarioId) return null;
        if (lote.ExpedienteId is { } eid && await acceso.NivelExpedienteAsync(sol.SinPrestamos(), eid, ct) >= NivelPermiso.Editar) return null;
        return Respuestas.Error("Solo quien abrió el lote (o quien puede agregar documentos a su expediente) lo modifica.", 403);
    }

    private static async Task<IResult> Listar(HttpContext http, ControlAccesoDocumentos acceso, SgdiDbContext db, CancellationToken ct, EstadoLote? estado = null)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var niveles = new[] { NivelesAcceso.Publico, NivelesAcceso.Interno, NivelesAcceso.Confidencial, NivelesAcceso.Restringido }
            .Where(n => ControlAccesoDocumentos.PuedeClasificar(n, sol)).ToList();
        var otrasUnidades = sol.Permisos.Contains(Permisos.DocumentosConfidenciales);
        var q = db.Lotes.AsNoTracking().Where(l => niveles.Contains(l.NivelAcceso)
            && (otrasUnidades || (l.NivelAcceso != NivelesAcceso.Confidencial && l.NivelAcceso != NivelesAcceso.Restringido)
                || l.CreadoPor == sol.UsuarioId || (l.UnidadId != null && l.UnidadId == sol.UnidadId)));
        if (estado is not null) q = q.Where(l => l.Estado == estado);
        return Results.Ok(await q.OrderByDescending(l => l.CreadoEn).Take(300).Select(l => new LoteListaDto(l.Id, l.Codigo, l.Descripcion, l.Estado,
            l.Expediente != null ? l.Expediente.Codigo : null, l.TipoDocumental, l.NivelAcceso, l.Creador != null ? l.Creador.NombreCompleto : null, l.CreadoEn,
            l.Items.Count, l.Items.Count(i => i.Estado == EstadoItemLote.Pendiente), l.Items.Count(i => i.Estado == EstadoItemLote.Aprobado || i.Estado == EstadoItemLote.Registrado),
            l.Items.Count(i => i.Estado == EstadoItemLote.Rechazado))).ToListAsync(ct));
    }

    private static async Task<LoteDto?> DtoAsync(SgdiDbContext db, Guid id, CancellationToken ct)
        => await db.Lotes.AsNoTracking().Where(l => l.Id == id).Select(l => new LoteDto(l.Id, l.Codigo, l.Descripcion, l.Estado, l.ExpedienteId,
            l.Expediente != null ? l.Expediente.Codigo + " · " + l.Expediente.Titulo : null, l.TipoDocumental, l.NivelAcceso, l.Serie, l.CreadoPor,
            l.Creador != null ? l.Creador.NombreCompleto : null, db.Usuarios.Where(u => u.Id == l.ControladoPor).Select(u => u.NombreCompleto).FirstOrDefault(),
            l.CreadoEn, l.CerradoEn,
            l.Items.OrderBy(i => i.Orden).Select(i => new ItemLoteDto(i.Id, i.Orden, i.Titulo, i.FechaDocumento, i.NombreArchivo, i.TipoContenido, i.Tamano, i.Paginas,
                i.Alertas, i.Estado, i.Observacion, i.DocumentoId, i.HuellaSha256, i.TipoDocumental, i.Asunto, i.Remitente, i.PalabrasClave, i.SugeridoIa,
                i.ConfianzaIa, i.NotaIa, i.CapturaId, i.PaginaDesde, i.PaginaHasta)).ToList(),
            db.NodosProductores.Where(n => n.Id == (l.Expediente != null ? l.Expediente.AreaProductoraId : l.AreaProductoraId)).Select(n => n.Nombre).FirstOrDefault(),
            db.NodosProductores.Where(n => n.Id == (l.Expediente != null ? l.Expediente.ProcesoProductorId : l.ProcesoProductorId)).Select(n => n.Nombre).FirstOrDefault(),
            l.CopiaAutentica, l.ResolucionPpi, l.ModoColor, l.Escaner)).FirstOrDefaultAsync(ct);

    private static async Task<IResult> Obtener(Guid id, HttpContext http, ControlAccesoDocumentos acceso, SgdiDbContext db, CancellationToken ct)
        => await db.Lotes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) is { } lote && await VeAsync(http, acceso, lote, ct)
            && await DtoAsync(db, id, ct) is { } l ? Results.Ok(l) : Respuestas.NoEncontrado("El lote");

    private static async Task<IResult> Crear(SolicitudLote s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioConsecutivos consecutivos,
        IRegistroBitacora bitacora, ServicioProductor productor, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        if (!await db.Catalogos.AnyAsync(c => c.Catalogo == "tipo_documental" && c.Codigo == s.TipoDocumental && c.Activo, ct)) return Respuestas.Validacion("tipoDocumental", "Tipo documental no válido.");
        if (!await db.Catalogos.AnyAsync(c => c.Catalogo == "nivel_acceso" && c.Codigo == s.NivelAcceso && c.Activo, ct)) return Respuestas.Validacion("nivelAcceso", "Nivel no válido.");
        if (!ControlAccesoDocumentos.PuedeClasificar(s.NivelAcceso, sol)) return Respuestas.Validacion("nivelAcceso", "No puede clasificar como restringido.");
        if (s.ExpedienteId is { } eid)
        {
            if (await acceso.NivelExpedienteAsync(sol.SinPrestamos(), eid, ct) < NivelPermiso.Editar || !await db.Expedientes.AnyAsync(e => e.Id == eid && e.Estado == EstadoExpediente.Abierto, ct))
                return Respuestas.Validacion("expedienteId", "El expediente no existe, está cerrado o su acceso no le permite agregarle documentos.");
        }
        else if (s.Serie is not null && !await db.Clasificacion.AnyAsync(n => n.Codigo == s.Serie && n.Activo && n.Tipo != TipoNodoClasificacion.Seccion, ct))
            return Respuestas.Validacion("serie", "Serie no válida.");
        if (s.CopiaAutentica && (s.ResolucionPpi ?? 0) < CopiaAutenticaDigital.PpiMinimo)
            return Respuestas.Validacion("resolucionPpi", $"Para que la copia tenga valor legal, digitalice a {CopiaAutenticaDigital.PpiMinimo} ppi o más (NTN de digitalización).");
        // Lo digitalizado queda ligado a su productor: el del expediente destino o el que se indica para los sueltos.
        var prod = await productor.ResolverAsync(s.AreaProductoraId, s.ProcesoProductorId, s.ExpedienteId, s.UnidadId ?? sol.UnidadId, s.ExpedienteId is null ? s.Serie : null, ct);
        if (!prod.Ok) return Respuestas.Validacion(prod.Campo!, prod.Error!);
        var lote = new LoteDigitalizacion
        {
            AreaProductoraId = s.ExpedienteId is null ? prod.AreaId : null, ProcesoProductorId = s.ExpedienteId is null ? prod.ProcesoId : null,
            Codigo = await consecutivos.SiguienteAsync("lote", ct), Descripcion = s.Descripcion.Trim(), ExpedienteId = s.ExpedienteId, TipoDocumental = s.TipoDocumental,
            NivelAcceso = s.NivelAcceso, Serie = s.ExpedienteId is null ? s.Serie : null, UnidadId = s.UnidadId ?? sol.UnidadId, CreadoPor = sol.UsuarioId,
            CopiaAutentica = s.CopiaAutentica, ResolucionPpi = s.ResolucionPpi, ModoColor = s.ModoColor?.Trim(), Escaner = s.Escaner?.Trim(),
        };
        db.Lotes.Add(lote);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "lote.apertura", Descripcion: $"Apertura del lote de digitalización {lote.Codigo}.",
            EntidadTipo: "LoteDigitalizacion", EntidadId: lote.Id.ToString()), ct);
        return Results.Created($"/api/lotes/{lote.Id}", new { lote.Id, lote.Codigo });
    }

    /// <summary>Lee, analiza y cifra un archivo del lote; devuelve el ítem (sin guardar) y su huella.</summary>
    private static async Task<(ItemLote? Item, string? Error)> PrepararAsync(IFormFile archivo, LoteDigitalizacion lote, ServicioAlmacenamiento almacenamiento,
        IServicioParametros parametros, IReadOnlyCollection<(string Huella, int Orden)> existentes, CancellationToken ct)
    {
        var maxMb = await parametros.EnteroAsync(ClavesParametro.TamanoMaximoMb, 50, ct);
        if (archivo.Length > maxMb * 1024L * 1024L) return (null, $"{archivo.FileName}: supera el máximo de {maxMb} MB.");
        using var ms = new MemoryStream();
        await archivo.CopyToAsync(ms, ct);
        return await ItemsLote.PrepararAsync(ms.ToArray(), archivo.FileName, Documentos.TipoSeguro(archivo.FileName), lote, almacenamiento, maxMb, existentes, ct);
    }

    private static async Task<IResult> Cargar(Guid id, HttpRequest req, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, IServicioParametros parametros,
        IRegistroBitacora bitacora, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var lote = await db.Lotes.Include(l => l.Items).FirstOrDefaultAsync(l => l.Id == id, ct);
        if (lote is null) return Respuestas.NoEncontrado("El lote");
        if (await EscribeAsync(req.HttpContext, acceso, lote, ct) is { } negado) return negado;
        if (lote.Estado != EstadoLote.Abierto) return Respuestas.Error("Solo se cargan archivos en lotes abiertos.", 409);
        if (!req.HasFormContentType) return Respuestas.Error("Envíe los archivos como formulario multipart.");
        var form = await req.ReadFormAsync(ct);
        if (form.Files.Count == 0) return Respuestas.Validacion("archivos", "Adjunte al menos un archivo.");
        var existentes = lote.Items.Select(i => (i.HuellaSha256, i.Orden)).ToList();
        var orden = lote.Items.Count == 0 ? 0 : lote.Items.Max(i => i.Orden);
        var errores = new List<string>();
        var nuevos = 0;
        foreach (var archivo in form.Files)
        {
            var (item, error) = await PrepararAsync(archivo, lote, almacenamiento, parametros, existentes, ct);
            if (item is null) { errores.Add(error!); continue; }
            item.Orden = ++orden;
            existentes.Add((item.HuellaSha256, item.Orden));
            db.ItemsLote.Add(item);
            nuevos++;
        }
        await db.SaveChangesAsync(ct);
        if (nuevos > 0)
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "lote.carga", Descripcion: $"Carga de {nuevos} archivo(s) en el lote {lote.Codigo}.",
                EntidadTipo: "LoteDigitalizacion", EntidadId: id.ToString()), ct);
        return Results.Ok(new { cargados = nuevos, errores });
    }

    private static async Task<IResult> EditarItem(Guid id, Guid itemId, SolicitudItem s, HttpContext http, ControlAccesoDocumentos acceso, SgdiDbContext db, CancellationToken ct)
    {
        var item = await db.ItemsLote.Include(i => i.Lote).FirstOrDefaultAsync(i => i.Id == itemId && i.LoteId == id, ct);
        if (item is null) return Respuestas.NoEncontrado("El ítem");
        if (await EscribeAsync(http, acceso, item.Lote!, ct) is { } negado) return negado;
        if (item.Lote!.Estado != EstadoLote.Abierto) return Respuestas.Error("El lote no está abierto.", 409);
        item.Titulo = s.Titulo.Trim(); item.FechaDocumento = s.FechaDocumento;
        if (s.DatosCompletos)
        {
            var tipo = string.IsNullOrWhiteSpace(s.TipoDocumental) ? null : s.TipoDocumental.Trim();
            if (tipo is not null && !await db.Catalogos.AnyAsync(c => c.Catalogo == "tipo_documental" && c.Codigo == tipo && c.Activo, ct))
                return Respuestas.Validacion("tipoDocumental", "Tipo documental no válido.");
            item.TipoDocumental = tipo;
            item.Asunto = string.IsNullOrWhiteSpace(s.Asunto) ? null : s.Asunto.Trim();
            item.Remitente = string.IsNullOrWhiteSpace(s.Remitente) ? null : s.Remitente.Trim();
            item.PalabrasClave = string.IsNullOrWhiteSpace(s.PalabrasClave) ? null : s.PalabrasClave.Trim();
        }
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    /// <summary>Reemplaza el archivo de un ítem (típicamente uno rechazado): el anterior se destruye y vuelve a control.</summary>
    private static async Task<IResult> Reemplazar(Guid id, Guid itemId, HttpRequest req, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, IServicioParametros parametros,
        IRegistroBitacora bitacora, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var item = await db.ItemsLote.Include(i => i.Lote).ThenInclude(l => l!.Items).FirstOrDefaultAsync(i => i.Id == itemId && i.LoteId == id, ct);
        if (item is null) return Respuestas.NoEncontrado("El ítem");
        if (await EscribeAsync(req.HttpContext, acceso, item.Lote!, ct) is { } negado) return negado;
        if (item.Lote!.Estado != EstadoLote.Abierto) return Respuestas.Error("El lote no está abierto.", 409);
        var form = await req.ReadFormAsync(ct);
        if (form.Files["archivo"] is not { } archivo) return Respuestas.Validacion("archivo", "Adjunte el archivo.");
        var (nuevo, error) = await PrepararAsync(archivo, item.Lote, almacenamiento, parametros, item.Lote.Items.Where(i => i.Id != itemId).Select(i => (i.HuellaSha256, i.Orden)).ToList(), ct);
        if (nuevo is null) return Respuestas.Validacion("archivo", error!);
        await almacenamiento.DestruirAsync(Version(item), ct);
        item.NombreArchivo = nuevo.NombreArchivo; item.TipoContenido = nuevo.TipoContenido; item.Tamano = nuevo.Tamano; item.HuellaSha256 = nuevo.HuellaSha256;
        item.Proveedor = nuevo.Proveedor; item.Ubicacion = nuevo.Ubicacion; item.DekEnvuelta = nuevo.DekEnvuelta; item.KekId = nuevo.KekId; item.Paginas = nuevo.Paginas;
        item.Alertas = nuevo.Alertas; item.Estado = EstadoItemLote.Pendiente; item.Observacion = null;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "lote.reemplazo", Descripcion: $"Reemplazo del ítem {item.Orden} del lote {item.Lote.Codigo}.",
            EntidadTipo: "LoteDigitalizacion", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> QuitarItem(Guid id, Guid itemId, HttpContext http, ControlAccesoDocumentos acceso, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        var item = await db.ItemsLote.Include(i => i.Lote).FirstOrDefaultAsync(i => i.Id == itemId && i.LoteId == id, ct);
        if (item is null) return Respuestas.NoEncontrado("El ítem");
        if (await EscribeAsync(http, acceso, item.Lote!, ct) is { } negado) return negado;
        if (item.Lote!.Estado != EstadoLote.Abierto) return Respuestas.Error("El lote no está abierto.", 409);
        await almacenamiento.DestruirAsync(Version(item), ct);
        db.ItemsLote.Remove(item);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    /// <summary>Vista transitoria del ítem como versión, para descifrarlo o destruirlo con el mismo servicio de almacenamiento.</summary>
    private static VersionDocumento Version(ItemLote i) => new()
    {
        NombreArchivo = i.NombreArchivo, TipoContenido = i.TipoContenido, Tamano = i.Tamano, HuellaSha256 = i.HuellaSha256, Proveedor = i.Proveedor,
        Ubicacion = i.Ubicacion, DekEnvuelta = i.DekEnvuelta, KekId = i.KekId,
    };

    /// <summary>Muestra el archivo descifrado para el control de calidad (queda en la bitácora).</summary>
    private static async Task<IResult> Contenido(Guid id, Guid itemId, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, IRegistroBitacora bitacora,
        ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var item = await db.ItemsLote.AsNoTracking().Include(i => i.Lote).FirstOrDefaultAsync(i => i.Id == itemId && i.LoteId == id, ct);
        if (item is null || item.DekEnvuelta == "destruida" || !await VeAsync(http, acceso, item.Lote!, ct)) return Respuestas.NoEncontrado("El ítem");
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "lote.visualizacion", Descripcion: $"Visualización del ítem {item.Orden} del lote {item.Lote!.Codigo}.",
            EntidadTipo: "LoteDigitalizacion", EntidadId: id.ToString()), ct);
        var tipo = Documentos.TipoSeguro(item.NombreArchivo);
        var disp = new ContentDispositionHeaderValue(Documentos.EnLineaSeguro(tipo) ? "inline" : "attachment");
        disp.SetHttpFileName(item.NombreArchivo);
        http.Response.Headers.ContentDisposition = disp.ToString();
        http.Response.ContentType = tipo;
        http.Response.Headers.CacheControl = "no-store";
        await almacenamiento.LeerAsync(Version(item), http.Response.Body, ct);
        return Results.Empty;
    }

    private static async Task<IResult> EnviarControl(Guid id, HttpContext http, ControlAccesoDocumentos acceso, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var lote = await db.Lotes.Include(l => l.Items).FirstOrDefaultAsync(l => l.Id == id, ct);
        if (lote is null) return Respuestas.NoEncontrado("El lote");
        if (await EscribeAsync(http, acceso, lote, ct) is { } negado) return negado;
        if (lote.Estado != EstadoLote.Abierto) return Respuestas.Error("El lote no está abierto.", 409);
        if (lote.Items.Count == 0) return Respuestas.Error("El lote no tiene archivos.", 409);
        if (lote.Items.Any(i => string.IsNullOrWhiteSpace(i.Titulo))) return Respuestas.Error("Hay ítems sin título.", 409);
        lote.Estado = EstadoLote.EnControl;
        foreach (var i in lote.Items.Where(i => i.Estado == EstadoItemLote.Rechazado)) i.Estado = EstadoItemLote.Pendiente;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "lote.envio_control", Descripcion: $"Lote {lote.Codigo} enviado a control de calidad ({lote.Items.Count} ítems).",
            EntidadTipo: "LoteDigitalizacion", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult?> SegregacionAsync(LoteDigitalizacion lote, Guid yo, IServicioParametros parametros, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (lote.CreadoPor != yo || !await parametros.BooleanoAsync(ClavesParametro.DigitalizacionControlSeparado, true, ct)) return null;
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "lote.autocontrol", ResultadoEvento.Denegado, SeveridadEvento.Media,
            $"Intento de controlar el lote propio {lote.Codigo}.", "LoteDigitalizacion", lote.Id.ToString()), ct);
        return Respuestas.Error("El control de calidad lo hace otra persona, no quien digitalizó.", 403);
    }

    private static async Task<IResult> Controlar(Guid id, Guid itemId, SolicitudControl s, HttpContext http, SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora,
        ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var item = await db.ItemsLote.Include(i => i.Lote).FirstOrDefaultAsync(i => i.Id == itemId && i.LoteId == id, ct);
        if (item is null || !await VeAsync(http, acceso, item.Lote!, ct)) return Respuestas.NoEncontrado("El ítem");
        if (item.Lote!.Estado != EstadoLote.EnControl) return Respuestas.Error("El lote no está en control de calidad.", 409);
        if (await SegregacionAsync(item.Lote, http.User.IdObligatorio(), parametros, bitacora, ct) is { } e) return e;
        if (!s.Aprobado && string.IsNullOrWhiteSpace(s.Observacion)) return Respuestas.Validacion("observacion", "Indique por qué se rechaza (ilegible, incompleto, torcido…).");
        item.Estado = s.Aprobado ? EstadoItemLote.Aprobado : EstadoItemLote.Rechazado;
        item.Observacion = s.Observacion?.Trim();
        item.Lote.ControladoPor = http.User.IdObligatorio();
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    /// <summary>Devuelve el lote a quien digitaliza para reemplazar lo rechazado.</summary>
    private static async Task<IResult> Devolver(Guid id, HttpContext http, SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora,
        ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var lote = await db.Lotes.Include(l => l.Items).FirstOrDefaultAsync(l => l.Id == id, ct);
        if (lote is null || !await VeAsync(http, acceso, lote, ct)) return Respuestas.NoEncontrado("El lote");
        if (lote.Estado != EstadoLote.EnControl) return Respuestas.Error("El lote no está en control de calidad.", 409);
        if (await SegregacionAsync(lote, http.User.IdObligatorio(), parametros, bitacora, ct) is { } e) return e;
        lote.Estado = EstadoLote.Abierto;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "lote.devolucion",
            Descripcion: $"Lote {lote.Codigo} devuelto para corregir {lote.Items.Count(i => i.Estado == EstadoItemLote.Rechazado)} ítem(s) rechazado(s).",
            EntidadTipo: "LoteDigitalizacion", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Cierra el lote: cada ítem aprobado se registra como documento con el archivo ya cifrado (sin volver a cifrar) y se folia
    /// en el expediente destino; los rechazados se destruyen. No se cierra con ítems sin controlar.
    /// </summary>
    private static async Task<IResult> Cerrar(Guid id, HttpContext http, SgdiDbContext db, ServicioConsecutivos consecutivos, ServicioAlmacenamiento almacenamiento,
        IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, ControlAccesoDocumentos acceso, CopiaAutenticaDigital certificacion, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var lote = await db.Lotes.Include(l => l.Items).FirstOrDefaultAsync(l => l.Id == id, ct);
        if (lote is null || !await VeAsync(http, acceso, lote, ct)) return Respuestas.NoEncontrado("El lote");
        if (lote.Estado != EstadoLote.EnControl) return Respuestas.Error("Solo se cierran lotes en control de calidad.", 409);
        if (await SegregacionAsync(lote, yo, parametros, bitacora, ct) is { } e) return e;
        if (lote.Items.Any(i => i.Estado == EstadoItemLote.Pendiente)) return Respuestas.Error("Hay ítems sin controlar.", 409);
        if (lote.ExpedienteId is { } eid && !await db.Expedientes.AnyAsync(x => x.Id == eid && x.Estado == EstadoExpediente.Abierto, ct))
            return Respuestas.Error("El expediente destino ya no está abierto.", 409);
        var productorExp = lote.ExpedienteId is { } ex2
            ? await db.Expedientes.AsNoTracking().Where(x => x.Id == ex2).Select(x => new { x.AreaProductoraId, x.ProcesoProductorId }).FirstAsync(ct)
            : new { lote.AreaProductoraId, lote.ProcesoProductorId };

        var registrados = new List<string>();
        foreach (var item in lote.Items.Where(i => i.Estado == EstadoItemLote.Aprobado).OrderBy(i => i.Orden))
        {
            var doc = new Documento
            {
                Codigo = await consecutivos.SiguienteAsync("documento", ct), Titulo = item.Titulo, TipoDocumental = item.TipoDocumental ?? lote.TipoDocumental,
                NivelAcceso = lote.NivelAcceso, Soporte = "HIB", FechaDocumento = item.FechaDocumento, ExpedienteId = lote.ExpedienteId, UnidadId = lote.UnidadId,
                CreadoPor = lote.CreadoPor, Serie = lote.ExpedienteId is null ? lote.Serie : null,
                Asunto = item.Asunto is { Length: > 0 } a ? a : $"Digitalizado en el lote {lote.Codigo}.", Remitente = item.Remitente, PalabrasClave = item.PalabrasClave,
                AreaProductoraId = productorExp.AreaProductoraId, ProcesoProductorId = productorExp.ProcesoProductorId,
                Folio = lote.ExpedienteId is { } ef ? await consecutivos.SiguienteFolioAsync(ef, ct) : null,
            };
            doc.Versiones.Add(new VersionDocumento
            {
                DocumentoId = doc.Id, Numero = 1, NombreArchivo = item.NombreArchivo, TipoContenido = item.TipoContenido, Tamano = item.Tamano, HuellaSha256 = item.HuellaSha256,
                Proveedor = item.Proveedor, Ubicacion = item.Ubicacion, DekEnvuelta = item.DekEnvuelta, KekId = item.KekId, Paginas = item.Paginas,
                Comentario = $"Digitalización · lote {lote.Codigo}, ítem {item.Orden}", CreadoPor = lote.CreadoPor,
            });
            db.Documentos.Add(doc);
            item.Estado = EstadoItemLote.Registrado; item.DocumentoId = doc.Id;
            registrados.Add(doc.Codigo);
        }
        var destruidos = 0;
        foreach (var item in lote.Items.Where(i => i.Estado == EstadoItemLote.Rechazado))
        {
            await almacenamiento.DestruirAsync(Version(item), ct);
            item.DekEnvuelta = "destruida";
            destruidos++;
        }
        lote.Estado = EstadoLote.Cerrado; lote.CerradoEn = reloj.GetUtcNow(); lote.ControladoPor = yo;
        await db.SaveChangesAsync(ct);
        var certificados = lote.CopiaAutentica ? await certificacion.CertificarAsync(lote, yo, ct) : 0;
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "lote.cierre", Severidad: SeveridadEvento.Media,
            Descripcion: $"Cierre del lote {lote.Codigo}: {registrados.Count} documento(s) registrados, {destruidos} rechazado(s) descartados.",
            EntidadTipo: "LoteDigitalizacion", EntidadId: id.ToString(), Detalle: new { registrados, destruidos, certificados }), ct);
        return Results.Ok(new { registrados, descartados = destruidos, certificados });
    }
}
