using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Produccion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.FirmaDigital;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Produccion;

namespace Sgdi.Api.Funciones;

public sealed record DocumentoListaDto(Guid Id, string Codigo, string Titulo, string TipoDocumental, string NivelAcceso, EstadoDocumento Estado,
    string? Remitente, string? Destinatario, DateOnly? FechaDocumento, string? Expediente, Guid? ExpedienteId, string? Unidad, int Versiones, DateTimeOffset CreadoEn,
    int? Folio = null, string? AreaProductora = null, string? ProcesoProductor = null, string? NumeroOficial = null, bool DatosCompletos = true,
    bool? EsCorrespondencia = null);
public sealed record VersionDto(int Numero, string NombreArchivo, string TipoContenido, long Tamano, string HuellaSha256, string Proveedor, string KekId,
    string Algoritmo, string? Comentario, string? CreadoPor, DateTimeOffset CreadoEn, DateTimeOffset? DestruidaEn, int? Paginas = null);
public sealed record DocumentoDetalleDto(Guid Id, string Codigo, string Titulo, string? Asunto, string TipoDocumental, string NivelAcceso, string Soporte,
    string? CanalRecepcion, string? Remitente, string? Destinatario, DateOnly? FechaDocumento, string? PalabrasClave, Guid? ExpedienteId, string? Expediente,
    int? Folio, string? Serie, FaseArchivo Fase, bool BloqueoLegal, string? MotivoBloqueo,
    Guid? UnidadId, string? Unidad, EstadoDocumento Estado, string? MotivoAnulacion, string? CreadoPor, DateTimeOffset CreadoEn, IReadOnlyList<VersionDto> Versiones,
    NivelPermiso MiNivel, bool HeredaPermisos, Guid? AreaProductoraId = null, string? AreaProductora = null, Guid? ProcesoProductorId = null, string? ProcesoProductor = null,
    ValoracionDto? Valoracion = null, string? NumeroOficial = null, IReadOnlyList<UnidadAsociadaDto>? Unidades = null,
    IReadOnlyList<string>? AreasProductorasAdicionales = null, bool? EsCorrespondencia = null, IReadOnlyList<UnidadDestinoDto>? UnidadesDestino = null,
    IReadOnlyList<string>? Faltantes = null, DocumentoVinculadoDto? RespondeA = null, IReadOnlyList<DocumentoVinculadoDto>? Respuestas = null, string? NumeroRemitente = null,
    bool Redactado = false);
/// <summary>Documento ligado por una respuesta: el que este responde o una de sus respuestas (número oficial o código).</summary>
public sealed record DocumentoVinculadoDto(Guid Id, string Codigo, string Titulo, DateOnly? Fecha, EstadoDocumento Estado);
/// <summary>Unidad a la que va dirigido el documento.</summary>
public sealed record UnidadDestinoDto(Guid Id, string Nombre, string Codigo);
/// <summary>Unidad asociada a un documento redactado: la de un remitente (remite) o la de un destinatario (recibe).</summary>
public sealed record UnidadAsociadaDto(Guid Id, string Nombre, bool Remite, bool Recibe);
/// <summary>Valoración y transparencia: declaratoria, datos personales de la serie y, si es versión pública, su origen.</summary>
public sealed record ValoracionDto(bool DeclaratoriaValor, string? DeclaratoriaNumero, DateOnly? DeclaratoriaFecha, bool SerieDeclarada, string? SerieDeclaratoria,
    Dominio.Archivo.DatosPersonales DatosPersonales, Guid? OrigenId = null, string? Origen = null, int? VersionOrigen = null, string? Fundamento = null, int? Marcas = null,
    int VersionesPublicas = 0);
public sealed record DatosDocumento(
    [Required, MaxLength(300)] string Titulo, [MaxLength(2000)] string? Asunto, [Required, MaxLength(60)] string TipoDocumental,
    [Required, MaxLength(10)] string NivelAcceso, [MaxLength(10)] string? Soporte, [MaxLength(60)] string? CanalRecepcion,
    [MaxLength(250)] string? Remitente, [MaxLength(1000)] string? Destinatario, DateOnly? FechaDocumento, [MaxLength(500)] string? PalabrasClave,
    Guid? ExpedienteId, Guid? UnidadId, [MaxLength(60)] string? Serie = null, Guid? AreaProductoraId = null, Guid? ProcesoProductorId = null,
    bool? EsCorrespondencia = null, IReadOnlyList<Guid>? UnidadesDestino = null, [MaxLength(80)] string? NumeroRemitente = null,
    IReadOnlyDictionary<string, string?>? Metadatos = null);
public sealed record SolicitudAnular([Required, MinLength(10), MaxLength(500)] string Motivo);
public sealed record SolicitudEditarDocumento(
    [Required, MaxLength(300)] string Titulo, [MaxLength(2000)] string? Asunto, [Required, MaxLength(60)] string TipoDocumental,
    [Required, MaxLength(10)] string NivelAcceso, [MaxLength(10)] string? Soporte, [MaxLength(60)] string? CanalRecepcion,
    [MaxLength(250)] string? Remitente, [MaxLength(1000)] string? Destinatario, DateOnly? FechaDocumento, [MaxLength(500)] string? PalabrasClave,
    Guid? UnidadId, [MaxLength(60)] string? Serie, [MaxLength(500)] string? Motivo, Guid? AreaProductoraId = null, Guid? ProcesoProductorId = null,
    bool? EsCorrespondencia = null, IReadOnlyList<Guid>? UnidadesDestino = null);
public sealed record SolicitudMover(Guid? ExpedienteId, [Required, MinLength(10), MaxLength(500)] string Motivo);
public sealed record LadoComparacion(int Numero, string NombreArchivo, string TipoContenido, long Tamano, string HuellaSha256, int? Paginas, string? CreadoPor,
    DateTimeOffset CreadoEn, string? Comentario, string? Texto, string EstadoTexto);
public sealed record ResultadoIntegridad(bool Integro, string HuellaRegistrada, string? HuellaCalculada, string Detalle);

public static class Documentos
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/documentos").WithTags("Documentos");
        g.MapGet("/", Listar).RequierePermiso(Permisos.DocumentosVer);
        g.MapGet("/opciones", Opciones).RequierePermiso(Permisos.DocumentosVer);
        g.MapGet("/{id:guid}", Obtener).RequierePermiso(Permisos.DocumentosVer);
        g.MapGet("/{id:guid}/historial", Historial).RequierePermiso(Permisos.DocumentosVer);
        // Los formularios llevan token Bearer (no cookies): no aplica la protección antifalsificación de formularios.
        g.MapPost("/", Registrar).RequierePermiso(Permisos.DocumentosCrear).DisableAntiforgery();
        g.MapPost("/revisar-firmas", RevisarFirmas).RequierePermiso(Permisos.DocumentosCrear).DisableAntiforgery();
        g.MapPost("/{id:guid}/versiones", NuevaVersion).RequierePermiso(Permisos.DocumentosCrear).DisableAntiforgery();
        g.MapGet("/{id:guid}/versiones/{numero:int}/contenido", Descargar).RequierePermiso(Permisos.DocumentosDescargar);
        g.MapPost("/{id:guid}/versiones/{numero:int}/verificar", Verificar).RequierePermiso(Permisos.DocumentosVer);
        g.MapPost("/{id:guid}/anular", Anular).RequierePermiso(Permisos.DocumentosAnular);
        g.MapPut("/{id:guid}", Editar).RequierePermiso(Permisos.DocumentosCrear);
        g.MapPost("/{id:guid}/mover", Mover).RequierePermiso(Permisos.DocumentosCrear);
        g.MapGet("/{id:guid}/comparar", Comparar).RequierePermiso(Permisos.DocumentosDescargar);
        app.MapGet("/api/busqueda/estado", EstadoBusqueda).WithTags("Búsqueda").RequierePermiso(Permisos.BusquedaAdministrar);
        app.MapPost("/api/busqueda/reindexar", Reindexar).WithTags("Búsqueda").RequierePermiso(Permisos.BusquedaAdministrar);

        app.MapGet("/api/almacenamiento/estado", Estado).WithTags("Almacenamiento").RequierePermiso(Permisos.AlmacenamientoVer);
        app.MapPost("/api/almacenamiento/sincronizar", Sincronizar).WithTags("Almacenamiento").RequierePermiso(Permisos.IntegracionesGestionar);
    }

    internal static IQueryable<DocumentoListaDto> ProyectarLista(IQueryable<Documento> q) => q.Select(d => new DocumentoListaDto(
        d.Id, d.Codigo, d.Titulo, d.TipoDocumental, d.NivelAcceso, d.Estado, d.Remitente, d.Destinatario, d.FechaDocumento,
        d.Expediente != null ? d.Expediente.Codigo : null, d.ExpedienteId, d.Unidad != null ? d.Unidad.Nombre : null, d.Versiones.Count, d.CreadoEn, d.Folio,
        d.AreaProductora != null ? d.AreaProductora.Nombre : null, d.ProcesoProductor != null ? d.ProcesoProductor.Nombre : null, d.NumeroOficial, d.DatosCompletos,
        d.EsCorrespondencia));

    /// <summary>
    /// La persona ve el recurso, pero su nivel no alcanza para la acción: 403 con la explicación, y queda en la bitácora.
    /// </summary>
    internal static async Task<IResult> NivelInsuficienteAsync(IRegistroBitacora bitacora, string tipo, Guid id, NivelPermiso tiene, NivelPermiso requiere, CancellationToken ct)
    {
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "acceso.nivel_insuficiente", ResultadoEvento.Denegado, SeveridadEvento.Media,
            $"Acción que exige nivel {requiere} sobre un {tipo.ToLowerInvariant()} en el que la persona tiene {tiene}.", tipo, id.ToString(),
            new { tiene = tiene.ToString(), requiere = requiere.ToString() }), ct);
        var que = requiere switch
        {
            NivelPermiso.Descargar => "descargar el archivo",
            NivelPermiso.Editar => "modificarlo",
            _ => "administrarlo",
        };
        return Respuestas.Error($"Su acceso a este {(tipo == "Expediente" ? "expediente" : "documento")} no le permite {que}. Pídalo a quien lo administra.", 403);
    }

    /// <summary>Un recurso que la persona no puede ver responde 404 (no revela que existe) y deja rastro en la bitácora.</summary>
    internal static async Task<IResult> NoVisibleAsync(IRegistroBitacora bitacora, string tipo, Guid id, CancellationToken ct)
    {
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, $"{tipo.ToLowerInvariant()}.no_visible", ResultadoEvento.Denegado, SeveridadEvento.Media,
            "Solicitud de un recurso inexistente o fuera del nivel de acceso de la persona.", tipo, id.ToString()), ct);
        return Respuestas.NoEncontrado(tipo == "Expediente" ? "El expediente" : "El documento");
    }

    private static async Task<IResult> Listar(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioProductor productor,
        [AsParameters] FiltroDocumentos f, CancellationToken ct, int pagina = 1, int tamano = 25)
    {
        tamano = Math.Clamp(tamano, 5, 200);
        pagina = Math.Max(1, pagina);
        var s = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var q = await ExploracionArchivo.FiltrarAsync(ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), s), f, db, productor, ct);
        var total = await q.CountAsync(ct);
        var lista = await ProyectarLista(ExploracionArchivo.Ordenar(q, f.Orden).Skip((pagina - 1) * tamano).Take(tamano)).ToListAsync(ct);
        return Results.Ok(new Pagina<DocumentoListaDto>(lista, total, pagina, tamano));
    }

    /// <summary>
    /// Búsqueda para selectores: hasta 20 documentos que cumplen los filtros y sobre los que la persona tiene al menos
    /// el nivel pedido (p. ej. Administrar para moverlos), para no ofrecer lo que luego se rechazaría.
    /// </summary>
    private static async Task<IResult> Opciones(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioProductor productor,
        [AsParameters] FiltroDocumentos f, CancellationToken ct, NivelPermiso permiso = NivelPermiso.Ver, Guid? excluirExpediente = null)
    {
        var s = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var q = await ExploracionArchivo.FiltrarAsync(ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), s), f, db, productor, ct);
        if (excluirExpediente is { } ex) q = q.Where(d => d.ExpedienteId == null || d.ExpedienteId != ex);
        var candidatos = await ProyectarLista(ExploracionArchivo.Ordenar(q, f.Orden).Take(permiso > NivelPermiso.Ver ? 80 : 20)).ToListAsync(ct);
        if (permiso <= NivelPermiso.Ver) return Results.Ok(candidatos);
        var sin = s.SinPrestamos();
        var r = new List<DocumentoListaDto>();
        foreach (var d in candidatos)
        {
            if (await acceso.NivelDocumentoAsync(sin, d.Id, ct) >= permiso) r.Add(d);
            if (r.Count == 20) break;
        }
        return Results.Ok(r);
    }

    private static async Task<IResult> Obtener(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        ServicioProductor productor, CancellationToken ct)
    {
        var s = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var d = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), s).Where(x => x.Id == id).Select(x => new DocumentoDetalleDto(
            x.Id, x.Codigo, x.Titulo, x.Asunto, x.TipoDocumental, x.NivelAcceso, x.Soporte, x.CanalRecepcion, x.Remitente, x.Destinatario, x.FechaDocumento,
            x.PalabrasClave, x.ExpedienteId, x.Expediente != null ? x.Expediente.Codigo + " · " + x.Expediente.Titulo : null,
            x.Folio, x.Serie, x.Fase, x.BloqueoLegal, x.MotivoBloqueo, x.UnidadId,
            x.Unidad != null ? x.Unidad.Nombre : null, x.Estado, x.MotivoAnulacion, x.Creador != null ? x.Creador.NombreCompleto : null, x.CreadoEn,
            x.Versiones.OrderByDescending(v => v.Numero).Select(v => new VersionDto(v.Numero, v.NombreArchivo, v.TipoContenido, v.Tamano, v.HuellaSha256,
                v.Proveedor, v.KekId, v.Algoritmo, v.Comentario, db.Usuarios.Where(u => u.Id == v.CreadoPor).Select(u => u.NombreCompleto).FirstOrDefault(), v.CreadoEn, v.DestruidaEn, v.Paginas)).ToList(),
            NivelPermiso.Ninguno, x.HeredaPermisos, x.AreaProductoraId, null, x.ProcesoProductorId, null, null, x.NumeroOficial))
            .FirstOrDefaultAsync(ct);
        if (d is null) return await NoVisibleAsync(bitacora, "Documento", id, ct);
        await RecepcionDistribucion.AcusarAlAbrirAsync(db, bitacora, s, id, d.Codigo, ct);
        var adicionales = await db.Documentos.AsNoTracking().Where(x => x.Id == id).Select(x => x.AreasProductorasAdicionales).FirstAsync(ct);
        var regla = await db.Documentos.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.EsCorrespondencia, x.UnidadesDestino, x.TipoDocumental, Productor = x.AreaProductoraId ?? x.ProcesoProductorId }).FirstAsync(ct);
        var destinos = await UnidadesDestinoAsync(db, regla.UnidadesDestino, ct);
        var rutas = d.AreaProductoraId is null && d.ProcesoProductorId is null && adicionales.Count == 0 ? null : await productor.ResumenesAsync(ct);
        string? Ruta(Guid? n) => n is { } v && rutas is not null && rutas.TryGetValue(v, out var r) ? r.Ruta : null;
        var extra = await db.Documentos.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.DeclaratoriaValor, x.DeclaratoriaNumero, x.DeclaratoriaFecha,
            SerieCodigo = x.Serie ?? (x.Expediente != null ? x.Expediente.Serie : null), x.DocumentoOrigenId, x.VersionOrigen, x.FundamentoTachado, x.MarcasTachado, x.RespondeAId, x.NumeroRemitente }).FirstAsync(ct);
        // Respuesta vinculada, en los dos sentidos: solo lo que la persona puede ver.
        var visibles = ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), s);
        var respondeA = extra.RespondeAId is { } raid ? await visibles.Where(x => x.Id == raid)
            .Select(x => new DocumentoVinculadoDto(x.Id, x.NumeroOficial ?? x.Codigo, x.Titulo, x.FechaDocumento, x.Estado)).FirstOrDefaultAsync(ct) : null;
        var respuestas = await visibles.Where(x => x.RespondeAId == id && x.Estado != EstadoDocumento.Eliminado).OrderBy(x => x.CreadoEn)
            .Select(x => new DocumentoVinculadoDto(x.Id, x.NumeroOficial ?? x.Codigo, x.Titulo, x.FechaDocumento, x.Estado)).ToListAsync(ct);
        var serieDoc = extra.SerieCodigo is null ? null : await db.Clasificacion.AsNoTracking().Where(n => n.Codigo == extra.SerieCodigo)
            .Select(n => new { n.DeclaratoriaValor, n.DeclaratoriaNumero, n.DatosPersonales }).FirstOrDefaultAsync(ct);
        var origen = extra.DocumentoOrigenId is { } oid ? await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), s).Where(x => x.Id == oid).Select(x => x.Codigo).FirstOrDefaultAsync(ct) : null;
        var publicas = await db.Documentos.CountAsync(x => x.DocumentoOrigenId == id && x.Estado == EstadoDocumento.Registrado, ct);
        var valoracion = new ValoracionDto(extra.DeclaratoriaValor, extra.DeclaratoriaNumero, extra.DeclaratoriaFecha, serieDoc?.DeclaratoriaValor == true, serieDoc?.DeclaratoriaNumero,
            serieDoc?.DatosPersonales ?? Dominio.Archivo.DatosPersonales.Ninguno, extra.DocumentoOrigenId, origen, extra.VersionOrigen, extra.FundamentoTachado, extra.MarcasTachado, publicas);
        d = d with { MiNivel = await acceso.NivelDocumentoAsync(s, id, ct), AreaProductora = Ruta(d.AreaProductoraId), ProcesoProductor = Ruta(d.ProcesoProductorId), Valoracion = valoracion,
            Unidades = await UnidadesAsociadasAsync(db, id, d.UnidadId, ct), NumeroRemitente = extra.NumeroRemitente,
            AreasProductorasAdicionales = adicionales.Select(a => Ruta(a)).OfType<string>().ToList(),
            EsCorrespondencia = regla.EsCorrespondencia, UnidadesDestino = destinos,
            Faltantes = ReglasDocumento.Faltantes(regla.TipoDocumental, regla.Productor, regla.UnidadesDestino, regla.EsCorrespondencia, d.Remitente, d.Destinatario),
            RespondeA = respondeA, Respuestas = respuestas,
            // Emitido desde la redacción: en la ficha se ofrece «Usar como base».
            Redactado = await db.Borradores.AnyAsync(b => b.DocumentoId == id, ct) };
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "documento.consulta", Descripcion: $"Consulta de la ficha de {d.Codigo}.",
            EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
        return Results.Ok(d);
    }

    /// <summary>
    /// Unidades asociadas a un documento redactado en el sistema: las de sus remitentes (empezando por la que lo numera) y
    /// las de sus destinatarios internos. Se toman solas del borrador; un documento registrado sin borrador no trae ninguna.
    /// </summary>
    internal static async Task<IReadOnlyList<UnidadAsociadaDto>?> UnidadesAsociadasAsync(SgdiDbContext db, Guid documentoId, Guid? unidadDocumento, CancellationToken ct)
    {
        var b = await db.Borradores.AsNoTracking().Where(x => x.DocumentoId == documentoId).OrderByDescending(x => x.CreadoEn).FirstOrDefaultAsync(ct);
        if (b is null) return null;
        var remitentes = RedaccionFormulario.RemitentesDe(b);
        var deRemitentes = await db.Usuarios.AsNoTracking().Where(u => remitentes.Contains(u.Id) && u.UnidadId != null).Select(u => new { u.Id, Unidad = u.UnidadId!.Value }).ToListAsync(ct);
        var remite = new List<Guid>();
        if (unidadDocumento is { } ud) remite.Add(ud);
        remite.AddRange(remitentes.Select(r => deRemitentes.FirstOrDefault(x => x.Id == r)?.Unidad).OfType<Guid>());
        remite = remite.Distinct().ToList();
        var recibe = RedaccionFormulario.Lista<DestinoEnvio>(b.Destinos).Select(x => x.UnidadId).Distinct().ToList();
        var ids = remite.Concat(recibe).Distinct().ToList();
        if (ids.Count == 0) return null;
        var nombres = await db.Unidades.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
        return ids.Where(nombres.ContainsKey).Select(i => new UnidadAsociadaDto(i, nombres[i], remite.Contains(i), recibe.Contains(i))).ToList();
    }

    /// <summary>Unidades destino con su nombre, en el orden guardado.</summary>
    internal static async Task<IReadOnlyList<UnidadDestinoDto>> UnidadesDestinoAsync(SgdiDbContext db, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        var u = await db.Unidades.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => new UnidadDestinoDto(x.Id, x.Nombre, x.Codigo), ct);
        return ids.Where(u.ContainsKey).Select(i => u[i]).ToList();
    }

    /// <summary>
    /// Unidad destino y correspondencia, comunes al registro, la edición y la API de registro externo. <paramref name="estricto"/>
    /// (las pantallas) exige indicar ambas; sin él (vías automáticas) lo que falte toma su valor por omisión al guardar, pero si
    /// se dice que es correspondencia, el «De» y el «Para» siguen siendo obligatorios. <paramref name="yaAsignadas"/> son las
    /// unidades que el documento ya tenía: se conservan aunque se hayan desactivado.
    /// </summary>
    internal static async Task<IResult?> ValidarDestinoYCorrespondenciaAsync(SgdiDbContext db, bool? correspondencia, string? de, string? para,
        IReadOnlyList<Guid>? destinos, bool estricto, CancellationToken ct, IReadOnlyCollection<Guid>? yaAsignadas = null)
    {
        var errores = new Dictionary<string, string[]>();
        if (estricto && correspondencia is null) errores["esCorrespondencia"] = ["Indique si el documento es correspondencia."];
        if (correspondencia == true)
        {
            if (string.IsNullOrWhiteSpace(de)) errores["remitente"] = ["Es correspondencia: indique de quién es (De)."];
            if (string.IsNullOrWhiteSpace(para)) errores["destinatario"] = ["Es correspondencia: indique para quién es (Para)."];
        }
        var lista = (destinos ?? []).Distinct().ToList();
        if (lista.Count == 0)
        {
            if (estricto) errores["unidadesDestino"] = ["Indique al menos una unidad destino (si el documento es interno, su propia unidad)."];
        }
        else if (lista.Count > 50) errores["unidadesDestino"] = ["Como máximo 50 unidades destino."];
        else
        {
            var previas = yaAsignadas ?? [];
            var validas = await db.Unidades.AsNoTracking().CountAsync(u => lista.Contains(u.Id) && (u.Activa || previas.Contains(u.Id)), ct);
            if (validas != lista.Count) errores["unidadesDestino"] = ["Alguna unidad destino no existe o está inactiva."];
        }
        return errores.Count == 0 ? null : Results.ValidationProblem(errores, title: "Hay datos por corregir.");
    }

    private static async Task<IResult> Historial(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var s = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        if (!await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), s).AnyAsync(x => x.Id == id, ct)) return Respuestas.NoEncontrado("El documento");
        var versiones = await db.Versiones.Where(v => v.DocumentoId == id).Select(v => v.Id.ToString()).ToListAsync(ct);
        var clave = id.ToString();
        var eventos = await db.Bitacora.AsNoTracking()
            .Where(e => (e.EntidadTipo == "Documento" && e.EntidadId == clave) || (e.EntidadTipo == "VersionDocumento" && versiones.Contains(e.EntidadId!)))
            .OrderByDescending(e => e.Id).Take(200)
            .Select(e => new { e.Id, e.Fecha, e.Accion, e.Resultado, e.Usuario, e.Descripcion, e.Ip })
            .ToListAsync(ct);
        return Results.Ok(eventos);
    }

    /// <summary>Revisa las firmas de un archivo antes de subirlo, para avisarle a la persona (sin firma, válidas o no válidas).</summary>
    private static async Task<IResult> RevisarFirmas(HttpRequest req, IServicioParametros parametros, ClienteFirmaDigital firmas, CancellationToken ct)
    {
        if (!req.HasFormContentType) return Respuestas.Error("Envíe el archivo como formulario multipart.");
        var archivo = (await req.ReadFormAsync(ct)).Files["archivo"];
        if (await ValidarArchivoAsync(archivo, parametros, ct) is { } err) return err;
        return Results.Ok(await RevisionFirmas.RevisarAsync(archivo!, firmas, ct));
    }

    /// <summary>Deja en la bitácora el rechazo de un archivo por sus firmas y devuelve el error.</summary>
    private static async Task<IResult> RechazoFirmasAsync(IRegistroBitacora bitacora, RevisionFirmasDto r, IFormFile archivo, IResult error, CancellationToken ct, Guid? documentoId = null)
    {
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.firmas_rechazadas", Resultado: ResultadoEvento.Fallo,
            Descripcion: $"Se rechazó «{NombreSeguro(archivo.FileName)}»: {r.Mensaje}", EntidadTipo: documentoId is null ? null : "Documento", EntidadId: documentoId?.ToString(),
            Detalle: new { archivo = NombreSeguro(archivo.FileName), r.Estado, resultado = r.Verificacion?.ResultadoGeneral }), ct);
        return error;
    }

    /// <summary>Valida el archivo contra el tamaño y las extensiones parametrizadas.</summary>
    private static async Task<IResult?> ValidarArchivoAsync(IFormFile? archivo, IServicioParametros parametros, CancellationToken ct)
    {
        if (archivo is null || archivo.Length == 0) return Respuestas.Validacion("archivo", "Adjunte el archivo del documento.");
        var maxMb = await parametros.EnteroAsync(ClavesParametro.TamanoMaximoMb, 50, ct);
        if (archivo.Length > maxMb * 1024L * 1024L) return Respuestas.Validacion("archivo", $"El archivo supera el máximo de {maxMb} MB.");
        var permitidas = await parametros.PermitidasAsync(ct);
        var ext = Path.GetExtension(archivo.FileName).TrimStart('.').ToLowerInvariant();
        if (!permitidas.Contains(ext, StringComparer.OrdinalIgnoreCase))
            return Respuestas.Validacion("archivo", $"El tipo «.{ext}» no está permitido. Permitidos: {string.Join(", ", permitidas)}.");
        return null;
    }

    private static readonly Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider Tipos = new();

    /// <summary>
    /// Tipo de contenido según la extensión (no el que declara quien sube el archivo). Los tipos que un navegador
    /// ejecutaría (HTML, SVG, XHTML) se guardan como binarios para que nunca se interpreten como página.
    /// </summary>
    internal static string TipoSeguro(string nombre)
    {
        if (!Tipos.TryGetContentType(nombre, out var tipo)) return "application/octet-stream";
        return tipo is "text/html" or "image/svg+xml" or "application/xhtml+xml" or "text/javascript" or "application/javascript"
            or "text/xml" or "application/xml" ? "application/octet-stream" : tipo;
    }

    /// <summary>Solo PDF e imágenes rasterizadas se muestran en el navegador; todo lo demás se descarga como adjunto.</summary>
    internal static bool EnLineaSeguro(string tipo) =>
        tipo is "application/pdf" or "image/png" or "image/jpeg" or "image/gif" or "image/webp" or "image/tiff" or "image/bmp";

    internal static string NombreSeguro(string nombre)
    {
        var n = Path.GetFileName(nombre.Replace('\\', '/'));
        foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
        return n.Length > 200 ? n[^200..] : n;
    }

    private static async Task<IResult> Registrar(HttpRequest req, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioConsecutivos consecutivos,
        ServicioAlmacenamiento almacenamiento, IServicioParametros parametros, IRegistroBitacora bitacora, ServicioProductor productor, ClienteFirmaDigital firmas, ILogger<DocumentoListaDto> log, CancellationToken ct)
    {
        if (!req.HasFormContentType) return Respuestas.Error("Envíe el documento como formulario multipart.");
        var form = await req.ReadFormAsync(ct);
        DatosDocumento? datos;
        try { datos = JsonSerializer.Deserialize<DatosDocumento>(form["datos"].ToString(), Json); }
        catch (JsonException) { datos = null; }
        if (datos is null) return Respuestas.Validacion("datos", "Faltan los datos del documento.");
        var errores = new List<ValidationResult>();
        if (!Validator.TryValidateObject(datos, new ValidationContext(datos), errores, true))
            return Results.ValidationProblem(errores.GroupBy(e => e.MemberNames.FirstOrDefault() ?? "datos")
                .ToDictionary(g => char.ToLowerInvariant(g.Key[0]) + g.Key[1..], g => g.Select(e => e.ErrorMessage ?? "Dato no válido.").ToArray()), title: "Hay datos por corregir.");
        var archivo = form.Files["archivo"];
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var (doc, error) = await RegistrarNucleoAsync(datos, archivo, sol, db, acceso, consecutivos, almacenamiento, parametros, bitacora, productor, firmas, log, null, ct);
        return error ?? Results.Created($"/api/documentos/{doc!.Id}", new { doc.Id, doc.Codigo });
    }

    /// <summary>
    /// Registro de un documento con las mismas validaciones para la pantalla y para la API de registro externo: archivo
    /// (tamaño y tipo), catálogos, nivel de acceso, expediente, productor, consecutivo, folio, cifrado y bitácora.
    /// <paramref name="ajustar"/> completa el documento antes de guardarlo (por ejemplo, el sistema de origen).
    /// </summary>
    internal static async Task<(Documento? Doc, IResult? Error)> RegistrarNucleoAsync(DatosDocumento datos, IFormFile? archivo, Solicitante sol, SgdiDbContext db,
        ControlAccesoDocumentos acceso, ServicioConsecutivos consecutivos, ServicioAlmacenamiento almacenamiento, IServicioParametros parametros, IRegistroBitacora bitacora,
        ServicioProductor productor, ClienteFirmaDigital firmas, ILogger log, Action<Documento>? ajustar, CancellationToken ct, bool estricto = true)
    {
        if (await ValidarArchivoAsync(archivo, parametros, ct) is { } errArchivo) return (null, errArchivo);
        var revision = await RevisionFirmas.RevisarAsync(archivo!, firmas, ct);
        if (RevisionFirmas.Rechazo(revision) is { } errFirmas) return (null, await RechazoFirmasAsync(bitacora, revision, archivo!, errFirmas, ct));
        if (await ValidarDatosAsync(datos, db, sol, parametros, ct) is { } errDatos) return (null, errDatos);
        if (await ValidarDestinoYCorrespondenciaAsync(db, datos.EsCorrespondencia, datos.Remitente, datos.Destinatario, datos.UnidadesDestino, estricto, ct) is { } errRegla)
            return (null, errRegla);
        if (datos.ExpedienteId is { } expId && await acceso.NivelExpedienteAsync(sol.SinPrestamos(), expId, ct) is var nivelExp && nivelExp < NivelPermiso.Editar)
            return (null, Respuestas.Validacion("expedienteId", "Su acceso a ese expediente no le permite agregarle documentos."));
        // Todo documento queda ligado a su productor: el del expediente o el que se indica (o el área de la unidad).
        var prod = await productor.ResolverAsync(datos.AreaProductoraId, datos.ProcesoProductorId, datos.ExpedienteId, datos.UnidadId ?? sol.UnidadId,
            datos.ExpedienteId is null ? datos.Serie : null, ct);
        if (!prod.Ok) return (null, Respuestas.Validacion(prod.Campo!, prod.Error!));
        var (metadatos, errMetadatos) = await MetadatosApi.ValidarRegistroAsync(db, datos.TipoDocumental, datos.Metadatos, estricto, ct);
        if (errMetadatos is not null) return (null, errMetadatos);

        ArchivoGuardado guardado;
        await using (var flujo = archivo!.OpenReadStream())
            guardado = await almacenamiento.GuardarAsync(flujo, datos.NivelAcceso, ct);

        var doc = new Documento
        {
            Codigo = await consecutivos.SiguienteAsync("documento", ct),
            Titulo = datos.Titulo.Trim(), Asunto = datos.Asunto?.Trim(), TipoDocumental = datos.TipoDocumental, NivelAcceso = datos.NivelAcceso,
            Soporte = datos.Soporte ?? "ELE", CanalRecepcion = datos.CanalRecepcion, Remitente = datos.Remitente?.Trim(), Destinatario = datos.Destinatario?.Trim(),
            NumeroRemitente = string.IsNullOrWhiteSpace(datos.NumeroRemitente) ? null : datos.NumeroRemitente.Trim(),
            FechaDocumento = datos.FechaDocumento, PalabrasClave = datos.PalabrasClave?.Trim(), ExpedienteId = datos.ExpedienteId,
            UnidadId = datos.UnidadId ?? sol.UnidadId, CreadoPor = sol.UsuarioId,
            AreaProductoraId = prod.AreaId, ProcesoProductorId = prod.ProcesoId,
            Serie = datos.ExpedienteId is null ? datos.Serie : null,
            Folio = datos.ExpedienteId is { } eFolio ? await consecutivos.SiguienteFolioAsync(eFolio, ct) : null,
            EsCorrespondencia = datos.EsCorrespondencia, UnidadesDestino = (datos.UnidadesDestino ?? []).Distinct().ToList(),
        };
        ajustar?.Invoke(doc);
        doc.Versiones.Add(NuevaVersionEntidad(doc.Id, 1, archivo, guardado, sol.UsuarioId, "Versión inicial"));
        db.Documentos.Add(doc);
        foreach (var m in metadatos ?? []) { m.DocumentoId = doc.Id; db.ValoresMetadato.Add(m); }
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            log.LogError("El archivo {Ubicacion} en {Proveedor} quedó sin registro por un error al guardar el documento.", guardado.Ubicacion, guardado.Proveedor);
            throw;
        }
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.registro", Descripcion: $"Registro de {doc.Codigo} ({archivo.FileName}, {archivo.Length:N0} bytes).",
            EntidadTipo: "Documento", EntidadId: doc.Id.ToString(),
            Detalle: new { doc.Codigo, archivo = NombreSeguro(archivo.FileName), tamano = archivo.Length, firmas = revision.Estado, guardado.Proveedor, sha256 = guardado.Cifrado.HuellaSha256, kek = guardado.Cifrado.KekId, referencia = doc.ReferenciaExterna }), ct);
        return (doc, null);
    }

    private static async Task<IResult?> ValidarDatosAsync(DatosDocumento d, SgdiDbContext db, Solicitante sol, IServicioParametros parametros, CancellationToken ct)
    {
        async Task<bool> EnCatalogo(string catalogo, string? codigo) => codigo is null || await db.Catalogos.AnyAsync(c => c.Catalogo == catalogo && c.Codigo == codigo && c.Activo, ct);
        if (!await EnCatalogo("tipo_documental", d.TipoDocumental)) return Respuestas.Validacion("tipoDocumental", "Tipo documental no válido.");
        if (!await EnCatalogo("nivel_acceso", d.NivelAcceso)) return Respuestas.Validacion("nivelAcceso", "Nivel de acceso no válido.");
        if (!await EnCatalogo("soporte", d.Soporte)) return Respuestas.Validacion("soporte", "Soporte no válido.");
        if (!await EnCatalogo("canal_recepcion", d.CanalRecepcion)) return Respuestas.Validacion("canalRecepcion", "Canal de recepción no válido.");
        if (!ControlAccesoDocumentos.PuedeClasificar(d.NivelAcceso, sol)) return Respuestas.Validacion("nivelAcceso", "No puede clasificar como restringido sin el permiso correspondiente.");
        if (d.ExpedienteId is { } eid)
        {
            var exp = await ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), sol).Where(e => e.Id == eid).Select(e => new { e.Estado }).FirstOrDefaultAsync(ct);
            if (exp is null) return Respuestas.Validacion("expedienteId", "El expediente no existe o no tiene acceso a él.");
            if (exp.Estado == EstadoExpediente.Cerrado) return Respuestas.Validacion("expedienteId", "El expediente está cerrado.");
        }
        else if (await parametros.BooleanoAsync(ClavesParametro.ExigirExpediente, false, ct))
            return Respuestas.Validacion("expedienteId", "La empresa exige asociar cada documento a un expediente.");
        if (d.Serie is not null && !await db.Clasificacion.AnyAsync(n => n.Codigo == d.Serie && n.Activo && n.Tipo != Dominio.Archivo.TipoNodoClasificacion.Seccion, ct))
            return Respuestas.Validacion("serie", "Elija una serie o subserie activa del cuadro de clasificación.");
        return null;
    }

    private static VersionDocumento NuevaVersionEntidad(Guid documentoId, int numero, IFormFile archivo, ArchivoGuardado g, Guid usuario, string? comentario) => new()
    {
        DocumentoId = documentoId, Numero = numero, NombreArchivo = NombreSeguro(archivo.FileName),
        TipoContenido = TipoSeguro(archivo.FileName),
        Tamano = g.Cifrado.Tamano, HuellaSha256 = g.Cifrado.HuellaSha256, Proveedor = g.Proveedor, Ubicacion = g.Ubicacion,
        DekEnvuelta = g.Cifrado.DekEnvuelta, KekId = g.Cifrado.KekId, Comentario = comentario, CreadoPor = usuario,
    };

    private static async Task<IResult> NuevaVersion(Guid id, HttpRequest req, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ServicioAlmacenamiento almacenamiento, IServicioParametros parametros, IRegistroBitacora bitacora, ClienteFirmaDigital firmas, CancellationToken ct)
    {
        if (!req.HasFormContentType) return Respuestas.Error("Envíe la versión como formulario multipart.");
        var form = await req.ReadFormAsync(ct);
        var archivo = form.Files["archivo"];
        if (await ValidarArchivoAsync(archivo, parametros, ct) is { } err) return err;
        var revision = await RevisionFirmas.RevisarAsync(archivo!, firmas, ct);
        if (RevisionFirmas.Rechazo(revision) is { } errFirmas) return await RechazoFirmasAsync(bitacora, revision, archivo!, errFirmas, ct, id);
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos, sol).Include(d => d.Expediente).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (doc is null) return await NoVisibleAsync(bitacora, "Documento", id, ct);
        var nivel = await acceso.NivelDocumentoAsync(sol.SinPrestamos(), id, ct);
        if (nivel < NivelPermiso.Editar) return await NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Editar, ct);
        if (doc.Estado != EstadoDocumento.Registrado) return Respuestas.Error(doc.Estado == EstadoDocumento.Anulado ? "El documento está anulado." : "El documento fue eliminado por disposición.", 409);
        if (doc.Expediente?.Estado == EstadoExpediente.Cerrado) return Respuestas.Error("El expediente del documento está cerrado.", 409);

        ArchivoGuardado guardado;
        await using (var flujo = archivo!.OpenReadStream())
            guardado = await almacenamiento.GuardarAsync(flujo, doc.NivelAcceso, ct);
        var numero = (await db.Versiones.Where(v => v.DocumentoId == id).MaxAsync(v => (int?)v.Numero, ct) ?? 0) + 1;
        var comentario = form["comentario"].ToString();
        db.Versiones.Add(NuevaVersionEntidad(id, numero, archivo, guardado, sol.UsuarioId, string.IsNullOrWhiteSpace(comentario) ? null : comentario.Trim()[..Math.Min(500, comentario.Trim().Length)]));
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.nueva_version", Descripcion: $"Versión {numero} de {doc.Codigo} ({archivo.FileName}).",
            EntidadTipo: "Documento", EntidadId: id.ToString(), Detalle: new { numero, firmas = revision.Estado, sha256 = guardado.Cifrado.HuellaSha256, guardado.Proveedor }), ct);
        return Results.Ok(new { numero });
    }

    private static async Task<IResult> Descargar(Guid id, int numero, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, IServicioParametros parametros, ILogger<DocumentoListaDto> log, CancellationToken ct, bool enLinea = false)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var v = await db.Versiones.AsNoTracking().Include(x => x.Documento)
            .Where(x => x.DocumentoId == id && x.Numero == numero && ControlAccesoDocumentos.Filtrar(db.Documentos, sol).Any(d => d.Id == x.DocumentoId))
            .FirstOrDefaultAsync(ct);
        if (v is null) return await NoVisibleAsync(bitacora, "Documento", id, ct);
        if (v.DestruidaEn is not null) return Destruida(v);
        var nivel = await acceso.NivelDocumentoAsync(sol, id, ct);
        if (nivel < NivelPermiso.Descargar) return await NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Descargar, ct);

        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, enLinea ? "documento.visualizacion" : "documento.descarga",
            Descripcion: $"{(enLinea ? "Visualización" : "Descarga")} de {v.Documento!.Codigo} versión {numero} ({v.NombreArchivo}).",
            EntidadTipo: "Documento", EntidadId: id.ToString(), Detalle: new { numero, v.NombreArchivo, v.Tamano }), ct);

        // El tipo se vuelve a deducir del nombre al servir (no se confía en el guardado) y solo PDF e imágenes van «en línea».
        var tipoServido = TipoSeguro(v.NombreArchivo);
        var disposicion = new ContentDispositionHeaderValue(enLinea && EnLineaSeguro(tipoServido) ? "inline" : "attachment");
        disposicion.SetHttpFileName(v.NombreArchivo);
        http.Response.Headers.ContentDisposition = disposicion.ToString();
        http.Response.ContentType = tipoServido;
        http.Response.ContentLength = v.Tamano;
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers["X-Huella-Sha256"] = v.HuellaSha256;

        // Marca de agua: la copia de un PDF lleva quién la descargó, cuándo y desde dónde (según la política).
        var politica = await parametros.TextoAsync(ClavesParametro.MarcaAgua, ct) ?? PoliticaMarcaAgua.Ninguna;
        var marcar = v.TipoContenido == "application/pdf" && v.Tamano <= 100L * 1024 * 1024 && (politica == PoliticaMarcaAgua.Todas
            || politica == PoliticaMarcaAgua.Confidenciales && v.Documento.NivelAcceso is NivelesAcceso.Confidencial or NivelesAcceso.Restringido);
        if (marcar)
        {
            using var ms = new MemoryStream();
            var h = await almacenamiento.LeerAsync(v, ms, ct);
            if (h != v.HuellaSha256) return Respuestas.Error("El archivo no pasó la verificación de integridad. Avise a la persona administradora.", 500);
            var persona = await db.Usuarios.AsNoTracking().Where(u => u.Id == sol.UsuarioId).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct) ?? "";
            var ahora = DateTimeOffset.UtcNow;
            var marcado = MarcaAgua.Aplicar(ms.ToArray(), $"COPIA CONTROLADA · {persona}",
                $"{v.Documento.Codigo} v{numero} · descargado por {persona} el {ahora:yyyy-MM-dd HH:mm} UTC desde {http.Connection.RemoteIpAddress} · su difusión queda registrada");
            if (marcado is not null)
            {
                http.Response.Headers.Remove("X-Huella-Sha256");
                http.Response.Headers["X-Marca-Agua"] = "1";
                http.Response.ContentLength = marcado.Length;
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "documento.marca_agua",
                    Descripcion: $"Copia con marca de agua de {v.Documento.Codigo} v{numero} para {persona}.", EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
                await http.Response.Body.WriteAsync(marcado, ct);
                return Results.Empty;
            }
            // Firmado digitalmente o no se pudo marcar: se entrega el original (marcarlo invalidaría la firma).
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "documento.marca_agua", ResultadoEvento.Fallo,
                Descripcion: $"{v.Documento.Codigo} v{numero} se entregó sin marca de agua: {(MarcaAgua.Firmado(ms.ToArray()) ? "tiene firma digital" : "el PDF no se pudo marcar")}.",
                EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
            ms.Position = 0;
            await ms.CopyToAsync(http.Response.Body, ct);
            return Results.Empty;
        }
        var huella = await almacenamiento.LeerAsync(v, http.Response.Body, ct);
        if (huella != v.HuellaSha256)
        {
            log.LogCritical("Integridad: la huella de {Codigo} v{Numero} no coincide.", v.Documento.Codigo, numero);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "documento.integridad_fallida", ResultadoEvento.Fallo, SeveridadEvento.Critica,
                $"La huella de {v.Documento.Codigo} v{numero} no coincide con la registrada.", "Documento", id.ToString()), CancellationToken.None);
        }
        return Results.Empty;
    }

    private static async Task<IResult> Verificar(Guid id, int numero, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var v = await db.Versiones.AsNoTracking().Include(x => x.Documento)
            .Where(x => x.DocumentoId == id && x.Numero == numero && ControlAccesoDocumentos.Filtrar(db.Documentos, sol).Any(d => d.Id == x.DocumentoId))
            .FirstOrDefaultAsync(ct);
        if (v is null) return await NoVisibleAsync(bitacora, "Documento", id, ct);
        if (v.DestruidaEn is not null) return Destruida(v);
        ResultadoIntegridad r;
        try
        {
            var huella = await almacenamiento.LeerAsync(v, Stream.Null, ct);
            r = huella == v.HuellaSha256
                ? new(true, v.HuellaSha256, huella, "El archivo se descifró y autenticó por completo; su huella coincide con la registrada.")
                : new(false, v.HuellaSha256, huella, "La huella calculada no coincide con la registrada.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            r = new(false, v.HuellaSha256, null, $"No se pudo autenticar el archivo cifrado: {ex.Message}");
        }
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Auditoria, "documento.verificacion", r.Integro ? ResultadoEvento.Exito : ResultadoEvento.Fallo,
            r.Integro ? SeveridadEvento.Info : SeveridadEvento.Critica, $"Verificación de integridad de {v.Documento!.Codigo} v{numero}: {(r.Integro ? "íntegro" : "ALTERADO")}.",
            "Documento", id.ToString(), r), ct);
        return Results.Ok(r);
    }

    private static IResult Destruida(VersionDocumento v)
        => Respuestas.Error($"Esta versión se destruyó el {v.DestruidaEn:yyyy-MM-dd} por disposición documental; su contenido ya no existe.", StatusCodes.Status410Gone);

    private static async Task<IResult> Anular(Guid id, SolicitudAnular s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos, sol).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (doc is null) return await NoVisibleAsync(bitacora, "Documento", id, ct);
        var nivel = await acceso.NivelDocumentoAsync(sol.SinPrestamos(), id, ct);
        if (nivel < NivelPermiso.Administrar) return await NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Administrar, ct);
        if (doc.Estado == EstadoDocumento.Anulado) return Results.NoContent();
        if (doc.Estado == EstadoDocumento.Eliminado) return Respuestas.Error("El documento fue eliminado por disposición.", 409);
        if (await CongelamientosApi.DocumentoRetenidoAsync(db, doc, ct))
            return Respuestas.Error("El documento está retenido por un bloqueo o congelamiento legal: no se puede anular mientras esté vigente.", 409);
        doc.Estado = EstadoDocumento.Anulado;
        doc.MotivoAnulacion = s.Motivo.Trim();
        doc.AnuladoEn = DateTimeOffset.UtcNow;
        doc.AnuladoPorId = sol.UsuarioId;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.anulacion", Severidad: SeveridadEvento.Alta,
            Descripcion: $"Anulación de {doc.Codigo}: {doc.MotivoAnulacion}", EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Edita la ficha (Editar). Reclasificar —cambiar el nivel de acceso o la unidad dueña— exige Administrar y motivo; nadie
    /// clasifica por encima de lo que puede ver. Si cambia el nivel, el texto indexado se rehace con las reglas del nivel nuevo.
    /// El archivo cifrado no se mueve de proveedor: la regla de almacenamiento se aplica a las versiones nuevas.
    /// </summary>
    private static async Task<IResult> Editar(Guid id, SolicitudEditarDocumento s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, ServicioProductor productor, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos, sol).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (doc is null) return await NoVisibleAsync(bitacora, "Documento", id, ct);
        var nivel = await acceso.NivelDocumentoAsync(sol.SinPrestamos(), id, ct);
        if (nivel < NivelPermiso.Editar) return await NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Editar, ct);
        if (doc.Estado != EstadoDocumento.Registrado) return Respuestas.Error("Solo se editan documentos vigentes.", 409);
        if (doc.Fase != FaseArchivo.Gestion) return Respuestas.Error("El documento ya salió del archivo de gestión; no se modifica.", 409);
        var reclasifica = s.NivelAcceso != doc.NivelAcceso || s.UnidadId != doc.UnidadId;
        if (reclasifica)
        {
            if (nivel < NivelPermiso.Administrar) return await NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Administrar, ct);
            if (string.IsNullOrWhiteSpace(s.Motivo) || s.Motivo.Trim().Length < 10) return Respuestas.Validacion("motivo", "Indique el motivo de la reclasificación (mínimo 10 caracteres).");
        }
        var datos = new DatosDocumento(s.Titulo, s.Asunto, s.TipoDocumental, s.NivelAcceso, s.Soporte, s.CanalRecepcion, s.Remitente, s.Destinatario, s.FechaDocumento,
            s.PalabrasClave, null, s.UnidadId, doc.ExpedienteId is null ? s.Serie : null);
        // La validación de expediente no aplica aquí (se cambia con «mover»); la empresa puede exigirlo, pero el documento ya está registrado.
        async Task<bool> EnCatalogo(string catalogo, string? codigo) => codigo is null || await db.Catalogos.AnyAsync(c => c.Catalogo == catalogo && c.Codigo == codigo && c.Activo, ct);
        if (!await EnCatalogo("tipo_documental", datos.TipoDocumental)) return Respuestas.Validacion("tipoDocumental", "Tipo documental no válido.");
        if (!await EnCatalogo("nivel_acceso", datos.NivelAcceso)) return Respuestas.Validacion("nivelAcceso", "Nivel de acceso no válido.");
        if (!await EnCatalogo("soporte", datos.Soporte)) return Respuestas.Validacion("soporte", "Soporte no válido.");
        if (!await EnCatalogo("canal_recepcion", datos.CanalRecepcion)) return Respuestas.Validacion("canalRecepcion", "Canal de recepción no válido.");
        if (!ControlAccesoDocumentos.PuedeClasificar(datos.NivelAcceso, sol)) return Respuestas.Validacion("nivelAcceso", "No puede clasificar como restringido sin el permiso correspondiente.");
        if (datos.Serie is not null && !await db.Clasificacion.AnyAsync(n => n.Codigo == datos.Serie && n.Activo && n.Tipo != Dominio.Archivo.TipoNodoClasificacion.Seccion, ct))
            return Respuestas.Validacion("serie", "Elija una serie o subserie activa del cuadro de clasificación.");
        if (datos.UnidadId is { } uid && !await db.Unidades.AnyAsync(u => u.Id == uid, ct)) return Respuestas.Validacion("unidadId", "La unidad no existe.");
        if (await ValidarDestinoYCorrespondenciaAsync(db, s.EsCorrespondencia, s.Remitente, s.Destinatario, s.UnidadesDestino, true, ct, doc.UnidadesDestino) is { } errRegla)
            return errRegla;
        // Dentro de un expediente el productor es el del expediente; suelto, se puede corregir (lo ya asignado se conserva aunque el nodo haya cerrado).
        var antes = (doc.AreaProductoraId, doc.ProcesoProductorId);
        if (doc.ExpedienteId is null)
        {
            var prod = await productor.ResolverAsync(s.AreaProductoraId ?? doc.AreaProductoraId, s.ProcesoProductorId ?? doc.ProcesoProductorId, null, s.UnidadId,
                datos.Serie, ct, [doc.AreaProductoraId, doc.ProcesoProductorId]);
            if (!prod.Ok) return Respuestas.Validacion(prod.Campo!, prod.Error!);
            doc.AreaProductoraId = prod.AreaId; doc.ProcesoProductorId = prod.ProcesoId;
        }

        var nivelAnterior = doc.NivelAcceso;
        doc.Titulo = s.Titulo.Trim(); doc.Asunto = s.Asunto?.Trim(); doc.TipoDocumental = s.TipoDocumental; doc.NivelAcceso = s.NivelAcceso;
        doc.Soporte = s.Soporte ?? doc.Soporte; doc.CanalRecepcion = s.CanalRecepcion; doc.Remitente = s.Remitente?.Trim(); doc.Destinatario = s.Destinatario?.Trim();
        doc.FechaDocumento = s.FechaDocumento; doc.PalabrasClave = s.PalabrasClave?.Trim(); doc.UnidadId = s.UnidadId; doc.Serie = datos.Serie;
        doc.EsCorrespondencia = s.EsCorrespondencia; doc.UnidadesDestino = s.UnidadesDestino!.Distinct().ToList();
        if (nivelAnterior != s.NivelAcceso)
            db.Contenidos.RemoveRange(await db.Contenidos.Where(c => c.DocumentoId == id).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        if (reclasifica)
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "documento.reclasificacion", Severidad: SeveridadEvento.Alta,
                Descripcion: $"Reclasificación de {doc.Codigo}: nivel {nivelAnterior} → {doc.NivelAcceso}. Motivo: {s.Motivo!.Trim()}", EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
        if (antes != (doc.AreaProductoraId, doc.ProcesoProductorId))
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.productor", Severidad: SeveridadEvento.Media,
                Descripcion: $"Cambio del productor de {doc.Codigo}.", EntidadTipo: "Documento", EntidadId: id.ToString(),
                Detalle: new { antes = new { area = antes.AreaProductoraId, proceso = antes.ProcesoProductorId }, despues = new { area = doc.AreaProductoraId, proceso = doc.ProcesoProductorId } }), ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Mueve el documento a otro expediente (o lo deja suelto). Exige Administrar sobre el documento y Editar sobre el destino;
    /// ambos expedientes deben estar abiertos. Recibe un folio nuevo al final del destino; su folio anterior no se reutiliza.
    /// </summary>
    private static async Task<IResult> Mover(Guid id, SolicitudMover s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioConsecutivos consecutivos,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos, sol).Include(d => d.Expediente).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (doc is null) return await NoVisibleAsync(bitacora, "Documento", id, ct);
        var nivel = await acceso.NivelDocumentoAsync(sol.SinPrestamos(), id, ct);
        if (nivel < NivelPermiso.Administrar) return await NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Administrar, ct);
        if (doc.Estado != EstadoDocumento.Registrado) return Respuestas.Error("Solo se mueven documentos vigentes.", 409);
        if (doc.ExpedienteId == s.ExpedienteId) return Respuestas.Validacion("expedienteId", "El documento ya está ahí.");
        if (doc.Expediente is { Estado: EstadoExpediente.Cerrado }) return Respuestas.Error("El expediente de origen está cerrado.", 409);
        string? destino = null;
        if (s.ExpedienteId is { } eid)
        {
            var e = await db.Expedientes.AsNoTracking().Where(x => x.Id == eid).Select(x => new { x.Codigo, x.Estado, x.AreaProductoraId, x.ProcesoProductorId }).FirstOrDefaultAsync(ct);
            if (e is null || await acceso.NivelExpedienteAsync(sol.SinPrestamos(), eid, ct) < NivelPermiso.Editar)
                return Respuestas.Validacion("expedienteId", "El expediente no existe o su acceso no le permite agregarle documentos.");
            if (e.Estado == EstadoExpediente.Cerrado) return Respuestas.Validacion("expedienteId", "El expediente de destino está cerrado.");
            destino = e.Codigo;
            // Al entrar a un expediente, el documento hereda su productor; al quedar suelto conserva el que tenía.
            doc.AreaProductoraId = e.AreaProductoraId; doc.ProcesoProductorId = e.ProcesoProductorId;
        }
        var origen = doc.Expediente?.Codigo;
        var folioAnterior = doc.Folio;
        doc.ExpedienteId = s.ExpedienteId;
        doc.Folio = s.ExpedienteId is { } d2 ? await consecutivos.SiguienteFolioAsync(d2, ct) : null;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.traslado", Severidad: SeveridadEvento.Media,
            Descripcion: $"{doc.Codigo} pasa de {origen ?? "sin expediente"}{(folioAnterior is { } fa ? $" (folio {fa})" : "")} a {destino ?? "sin expediente"}{(doc.Folio is { } fn ? $" (folio {fn})" : "")}. Motivo: {s.Motivo.Trim()}",
            EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
        return Results.Ok(new { doc.Folio });
    }

    /// <summary>Datos y texto extraído de dos versiones para compararlas (exige poder descargarlas).</summary>
    private static async Task<IResult> Comparar(Guid id, int a, int b, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        if (!await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).AnyAsync(d => d.Id == id, ct)) return await NoVisibleAsync(bitacora, "Documento", id, ct);
        var nivel = await acceso.NivelDocumentoAsync(sol, id, ct);
        if (nivel < NivelPermiso.Descargar) return await NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Descargar, ct);
        var versiones = await db.Versiones.AsNoTracking().Where(v => v.DocumentoId == id && (v.Numero == a || v.Numero == b))
            .Select(v => new
            {
                v.Id, v.Numero, v.NombreArchivo, v.TipoContenido, v.Tamano, v.HuellaSha256, v.Paginas, v.CreadoEn, v.Comentario, v.DestruidaEn,
                CreadoPor = db.Usuarios.Where(u => u.Id == v.CreadoPor).Select(u => u.NombreCompleto).FirstOrDefault(),
                Contenido = db.Contenidos.Where(c => c.VersionId == v.Id).Select(c => new { c.Estado, c.Texto, c.Detalle }).FirstOrDefault(),
            }).ToListAsync(ct);
        if (versiones.Count != (a == b ? 1 : 2)) return Respuestas.NoEncontrado("La versión");
        LadoComparacion Lado(int n)
        {
            var v = versiones.First(x => x.Numero == n);
            var estado = v.DestruidaEn is not null ? "Destruida" : v.Contenido is null ? "Pendiente de indexar" : v.Contenido.Estado switch
            {
                Infraestructura.Busqueda.EstadoExtraccion.Extraido => "Texto extraído",
                Infraestructura.Busqueda.EstadoExtraccion.Omitido => "Sin texto: su nivel no se indexa",
                _ => v.Contenido.Detalle ?? "Sin texto reconocible",
            };
            return new LadoComparacion(v.Numero, v.NombreArchivo, v.TipoContenido, v.Tamano, v.HuellaSha256, v.Paginas, v.CreadoPor, v.CreadoEn, v.Comentario,
                v.Contenido?.Texto is { } t && t.Length > 200_000 ? t[..200_000] : v.Contenido?.Texto, estado);
        }
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "documento.comparacion", Descripcion: $"Comparación de las versiones {a} y {b}.",
            EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
        return Results.Ok(new { a = Lado(a), b = Lado(b) });
    }

    private static async Task<IResult> EstadoBusqueda(SgdiDbContext db, Infraestructura.Busqueda.IndexadorContenido indexador, CancellationToken ct)
    {
        var estados = await db.Contenidos.AsNoTracking().GroupBy(c => c.Estado).Select(g => new { estado = g.Key.ToString(), cantidad = g.Count() }).ToListAsync(ct);
        var pendientes = await db.Versiones.CountAsync(v => v.DestruidaEn == null && !db.Contenidos.Any(c => c.VersionId == v.Id), ct);
        return Results.Ok(new { estados, pendientes, ocrImagenes = indexador.OcrImagenes, ocrPdf = indexador.OcrPdf });
    }

    public sealed record SolicitudReindexar(Infraestructura.Busqueda.EstadoExtraccion? Estado);

    private static async Task<IResult> Reindexar(SolicitudReindexar s, Infraestructura.Busqueda.IndexadorContenido indexador, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var n = await indexador.ReindexarAsync(s.Estado, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Sistema, "busqueda.reindexacion", Severidad: SeveridadEvento.Media,
            Descripcion: $"Reindexación solicitada ({s.Estado?.ToString() ?? "todo"}): {n} versiones vuelven a la cola."), ct);
        return Results.Ok(new { encoladas = n });
    }
    public sealed record ReglaProveedor(string Nivel, string Proveedor);
    public sealed record EstadoAlmacenamiento(IReadOnlyList<EstadoProveedor> Proveedores, string KekActiva, bool KekConfigurada, IReadOnlyList<ReglaProveedor> Reglas,
        IReadOnlyList<UsoProveedor> Uso, string Algoritmo, string Principal, IReadOnlyList<RepositorioRespaldo> Respaldos, SincronizacionEstado Sincronizacion);
    public sealed record RepositorioRespaldo(string Rol, string Proveedor, string Nombre, bool Configurado, int Copias, long Bytes, int Pendientes);
    public sealed record SincronizacionEstado(bool Activa, int HoraInicio, int HoraFin, DateTimeOffset? UltimaEjecucion, bool EnCurso, PasadaSincronizacion? Ultima);
    public sealed record UsoProveedor(string Proveedor, int Versiones, long Bytes);

    private static async Task<IResult> Estado(SgdiDbContext db, ServicioAlmacenamiento almacenamiento, KekConfigurada kek, IServicioParametros parametros,
        IRegistroBitacora bitacora, SincronizadorReplicas sincronizador, CancellationToken ct)
    {
        var estados = await Task.WhenAll(almacenamiento.Proveedores.Select(p => p.ProbarAsync(ct)));
        var predeterminado = await parametros.TextoAsync(ClavesParametro.ProveedorPredeterminado, ct) ?? CodigosProveedor.SistemaArchivos;
        string Regla(string? v) => string.IsNullOrWhiteSpace(v) ? predeterminado : v;
        var reglas = new List<ReglaProveedor>
        {
            new(NivelesAcceso.Publico, predeterminado), new(NivelesAcceso.Interno, predeterminado),
            new(NivelesAcceso.Confidencial, Regla(await parametros.TextoAsync(ClavesParametro.ProveedorConfidencial, ct))),
            new(NivelesAcceso.Restringido, Regla(await parametros.TextoAsync(ClavesParametro.ProveedorRestringido, ct))),
        };
        var uso = await db.Versiones.AsNoTracking().GroupBy(v => v.Proveedor)
            .Select(g => new UsoProveedor(g.Key, g.Count(), g.Sum(v => v.Tamano))).ToListAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Auditoria, "almacenamiento.prueba", Descripcion: "Prueba de conexión de los proveedores de almacenamiento.",
            Detalle: estados.Select(e => new { e.Codigo, e.Configurado, e.Disponible })), ct);
        var respaldos = new List<RepositorioRespaldo>();
        foreach (var (rol, p) in await almacenamiento.RespaldosAsync(ct))
        {
            var copias = await db.Replicas.AsNoTracking().Where(r => r.Proveedor == p.Codigo).GroupBy(r => 1)
                .Select(g => new { n = g.Count(), b = g.Sum(r => r.Tamano) }).FirstOrDefaultAsync(ct);
            respaldos.Add(new(rol, p.Codigo, p.Nombre, p.Configurado, copias?.n ?? 0, copias?.b ?? 0, await SincronizadorReplicas.PendientesAsync(db, p.Codigo, ct)));
        }
        var tarea = await db.Tareas.AsNoTracking().FirstOrDefaultAsync(t => t.Codigo == SincronizadorReplicas.Codigo, ct);
        var sinc = new SincronizacionEstado(await parametros.BooleanoAsync(ClavesParametro.SincronizacionActiva, true, ct),
            await parametros.EnteroAsync(ClavesParametro.SincronizacionHoraInicio, 1, ct), await parametros.EnteroAsync(ClavesParametro.SincronizacionHoraFin, 5, ct),
            tarea?.UltimaEjecucion, sincronizador.EnCurso, sincronizador.Ultima);
        return Results.Ok(new EstadoAlmacenamiento(estados, kek.Activa, kek.Configurada, reglas, uso, "AES-256-GCM por segmentos de 1 MiB · clave por versión envuelta con KEK",
            predeterminado, respaldos, sinc));
    }

    /// <summary>
    /// Sincroniza ya los repositorios fuera de línea, sin esperar la ventana nocturna. Corre en segundo plano (puede tardar):
    /// el resultado queda en la bitácora y en la pantalla de almacenamiento.
    /// </summary>
    private static async Task<IResult> Sincronizar(HttpContext http, ServicioAlmacenamiento almacenamiento, SincronizadorReplicas sincronizador,
        Microsoft.Extensions.Hosting.IHostApplicationLifetime vida, CancellationToken ct)
    {
        if ((await almacenamiento.RespaldosAsync(ct)).Count == 0)
            return Results.Problem("No hay repositorio secundario ni terciario elegido en Parametrización › Almacenamiento.", statusCode: 409);
        if (sincronizador.EnCurso) return Results.Accepted(value: new { enCurso = true, iniciada = false });
        var usuario = http.User.IdObligatorio();
        _ = Task.Run(() => sincronizador.SincronizarAsync(true, usuario, vida.ApplicationStopping), CancellationToken.None);
        return Results.Accepted(value: new { enCurso = true, iniciada = true });
    }
}
