using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record MotivoReapertura([Required, MinLength(10), MaxLength(1000)] string Motivo);
public sealed record ExpedienteListaDto(Guid Id, string Codigo, string Titulo, string? Serie, string NivelAcceso, string? Unidad, string? Responsable,
    EstadoExpediente Estado, int Documentos, DateTimeOffset CreadoEn, DateTimeOffset? CerradoEn, FaseArchivo Fase, bool BloqueoLegal,
    string? AreaProductora = null, string? ProcesoProductor = null);
public sealed record ExpedienteDetalleDto(Guid Id, string Codigo, string Titulo, string? Descripcion, string? Serie, string NivelAcceso, Guid? UnidadId, string? Unidad,
    Guid? ResponsableId, string? Responsable, EstadoExpediente Estado, DateTimeOffset CreadoEn, DateTimeOffset? CerradoEn, FaseArchivo Fase, DateTimeOffset? TransferidoEn,
    bool BloqueoLegal, string? MotivoBloqueo, string? NombreSerie, RetencionExpedienteDto? Retencion, bool PorPrestamo, IReadOnlyList<DocumentoListaDto> Documentos,
    NivelPermiso MiNivel, bool TieneFisico = false, string? Ubicacion = null, string? PrestadoA = null, Guid? IndiceDocumentoId = null,
    Guid? AreaProductoraId = null, string? AreaProductora = null, Guid? ProcesoProductorId = null, string? ProcesoProductor = null, ValoracionDto? Valoracion = null,
    Guid? EnteExternoId = null, string? EnteExterno = null);
public sealed record RetencionExpedienteDto(int PlazoGestionAnios, int PlazoCentralAnios, DisposicionFinal Disposicion, DateTimeOffset? VenceGestion, DateTimeOffset? VenceCentral,
    string? Evento = null, DateOnly? FechaEvento = null, string? EventoNota = null, bool EsperaEvento = false);
public sealed record SolicitudEvento(DateOnly? Fecha, [System.ComponentModel.DataAnnotations.MaxLength(500)] string? Nota);
public sealed record SolicitudExpediente([Required, MaxLength(250)] string Titulo, [MaxLength(2000)] string? Descripcion, [MaxLength(60)] string? Serie,
    [Required, MaxLength(10)] string NivelAcceso, Guid? UnidadId, Guid? ResponsableId, Guid? AreaProductoraId = null, Guid? ProcesoProductorId = null,
    [MaxLength(500)] string? Motivo = null, Guid? ModeloId = null, Guid? EnteExternoId = null);
public sealed record OpcionExpediente(Guid Id, string Codigo, string Titulo, string NivelAcceso);

public static class Expedientes
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/expedientes").WithTags("Expedientes");
        g.MapGet("/", Listar).RequierePermiso(Permisos.ExpedientesVer);
        g.MapGet("/abiertos", Abiertos).RequierePermiso(Permisos.DocumentosCrear);
        g.MapGet("/exportar", Exportar).RequierePermiso(Permisos.ExpedientesVer);
        g.MapGet("/{id:guid}", Obtener).RequierePermiso(Permisos.ExpedientesVer);
        g.MapPost("/", Crear).RequierePermiso(Permisos.ExpedientesGestionar);
        g.MapPut("/{id:guid}", Editar).RequierePermiso(Permisos.ExpedientesGestionar);
        g.MapPost("/{id:guid}/evento", RegistrarEvento).RequierePermiso(Permisos.ExpedientesGestionar);
        g.MapPost("/{id:guid}/cerrar", (Guid id, HttpContext h, SgdiDbContext db, ControlAccesoDocumentos c, IRegistroBitacora b, TimeProvider r, ServicioIndice i, IServicioParametros p, CancellationToken ct) => CambiarEstado(id, true, h, db, c, b, r, i, p, ct)).RequierePermiso(Permisos.ExpedientesGestionar);
        g.MapPost("/{id:guid}/reabrir", (Guid id, MotivoReapertura m, HttpContext h, SgdiDbContext db, ControlAccesoDocumentos c, IRegistroBitacora b, TimeProvider r, ServicioIndice i, IServicioParametros p, CancellationToken ct) => CambiarEstado(id, false, h, db, c, b, r, i, p, ct, m.Motivo)).RequierePermiso(Permisos.ExpedientesGestionar);
    }

    private static async Task<IResult> Listar(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioProductor productor,
        [AsParameters] FiltroExpedientes f, CancellationToken ct, int pagina = 1, int tamano = 25)
    {
        tamano = Math.Clamp(tamano, 5, 200);
        pagina = Math.Max(1, pagina);
        var s = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var q = await ExploracionArchivo.FiltrarAsync(ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), s), f, s.UsuarioId, db, productor, ct);
        var total = await q.CountAsync(ct);
        var lista = await ExploracionArchivo.Ordenar(q, f.Orden).Skip((pagina - 1) * tamano).Take(tamano)
            .Select(e => new ExpedienteListaDto(e.Id, e.Codigo, e.Titulo, e.Serie, e.NivelAcceso, e.Unidad != null ? e.Unidad.Nombre : null,
                e.Responsable != null ? e.Responsable.NombreCompleto : null, e.Estado, e.Documentos.Count, e.CreadoEn, e.CerradoEn, e.Fase, e.BloqueoLegal,
                e.AreaProductora != null ? e.AreaProductora.Nombre : null, e.ProcesoProductor != null ? e.ProcesoProductor.Nombre : null))
            .ToListAsync(ct);
        return Results.Ok(new Pagina<ExpedienteListaDto>(lista, total, pagina, tamano));
    }

    /// <summary>
    /// Inventario de expedientes en CSV (UTF-8 con BOM) con los mismos filtros de la lista y solo lo que la persona puede ver;
    /// incluye el área y el proceso productor. Queda en la bitácora.
    /// </summary>
    private static async Task<IResult> Exportar(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioProductor productor, IRegistroBitacora bitacora,
        [AsParameters] FiltroExpedientes f, CancellationToken ct)
    {
        var s = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var q = await ExploracionArchivo.FiltrarAsync(ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), s), f, s.UsuarioId, db, productor, ct);
        var filas = await q.OrderBy(e => e.Codigo).Take(50000).Select(e => new
        {
            e.Codigo, e.Titulo, e.Serie, e.NivelAcceso, Unidad = e.Unidad != null ? e.Unidad.Nombre : null,
            Area = e.AreaProductora != null ? e.AreaProductora.Codigo + " · " + e.AreaProductora.Nombre : null,
            Proceso = e.ProcesoProductor != null ? e.ProcesoProductor.Codigo + " · " + e.ProcesoProductor.Nombre : null,
            e.Estado, e.Fase, Documentos = e.Documentos.Count, e.CreadoEn, e.CerradoEn,
        }).ToListAsync(ct);
        static string C(string? v) => CsvSeguro.Celda(v);
        var sb = new System.Text.StringBuilder("Código;Título;Serie;Nivel;Unidad;Área productora;Proceso productor;Estado;Fase;Documentos;Apertura;Cierre\r\n");
        foreach (var x in filas)
            sb.Append(string.Join(';', C(x.Codigo), C(x.Titulo), C(x.Serie), x.NivelAcceso, C(x.Unidad), C(x.Area), C(x.Proceso), x.Estado, x.Fase, x.Documentos,
                x.CreadoEn.ToString("yyyy-MM-dd"), x.CerradoEn?.ToString("yyyy-MM-dd") ?? "")).Append("\r\n");
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "expediente.exportacion", Descripcion: $"Exportación del inventario de expedientes ({filas.Count})."), ct);
        return Results.File(System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv; charset=utf-8", "inventario-expedientes.csv");
    }

    private static async Task<IResult> Abiertos(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var s = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        return Results.Ok(await ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), s)
            .Where(e => e.Estado == EstadoExpediente.Abierto).OrderByDescending(e => e.CreadoEn).Take(500)
            .Select(e => new OpcionExpediente(e.Id, e.Codigo, e.Titulo, e.NivelAcceso)).ToListAsync(ct));
    }

    private static async Task<IResult> Obtener(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, ServicioProductor productor, CancellationToken ct)
    {
        var s = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var e = await ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), s).Where(x => x.Id == id)
            .Select(x => new { x, Unidad = x.Unidad != null ? x.Unidad.Nombre : null, Responsable = x.Responsable != null ? x.Responsable.NombreCompleto : null })
            .FirstOrDefaultAsync(ct);
        if (e is null) return await Documentos.NoVisibleAsync(bitacora, "Expediente", id, ct);
        var docs = await Documentos.ProyectarLista(ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), s).Where(d => d.ExpedienteId == id)
            .OrderBy(d => d.Folio == null).ThenBy(d => d.Folio).ThenBy(d => d.CreadoEn)).ToListAsync(ct);
        var ubicaciones = e.x.UbicacionId is null ? null : await db.Ubicaciones.AsNoTracking().ToDictionaryAsync(u => u.Id, ct);
        var prestadoA = await db.Prestamos.AsNoTracking().Where(p => p.ExpedienteId == id && p.Tipo == TipoPrestamo.Fisico && p.Estado == EstadoPrestamo.Entregado)
            .Select(p => p.Solicitante!.NombreCompleto).FirstOrDefaultAsync(ct);
        var porPrestamo = s.Prestados.Contains(id) && !await ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), s.SinPrestamos()).AnyAsync(x => x.Id == id, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "expediente.consulta",
            Descripcion: $"Consulta del expediente {e.x.Codigo}{(porPrestamo ? " (por préstamo)" : "")}.", EntidadTipo: "Expediente", EntidadId: id.ToString()), ct);
        var serie = e.x.Serie is null ? null : await db.Clasificacion.AsNoTracking().FirstOrDefaultAsync(n => n.Codigo == e.x.Serie, ct);
        var retencion = serie is { LlevaRetencion: true }
            ? new RetencionExpedienteDto(serie.PlazoGestionAnios, serie.PlazoCentralAnios, serie.Disposicion, Retencion.VenceGestion(e.x, serie), Retencion.VenceCentral(e.x, serie),
                serie.EventoRetencion, e.x.FechaEvento, e.x.EventoNota, Retencion.EsperaEvento(e.x, serie))
            : null;
        var rutas = e.x.AreaProductoraId is null && e.x.ProcesoProductorId is null ? null : await productor.ResumenesAsync(ct);
        string? Ruta(Guid? n) => n is { } v && rutas is not null && rutas.TryGetValue(v, out var r) ? r.Ruta : null;
        return Results.Ok(new ExpedienteDetalleDto(e.x.Id, e.x.Codigo, e.x.Titulo, e.x.Descripcion, e.x.Serie, e.x.NivelAcceso, e.x.UnidadId, e.Unidad,
            e.x.ResponsableId, e.Responsable, e.x.Estado, e.x.CreadoEn, e.x.CerradoEn, e.x.Fase, e.x.TransferidoEn, e.x.BloqueoLegal, e.x.MotivoBloqueo, serie?.Nombre,
            retencion, porPrestamo, docs, await acceso.NivelExpedienteAsync(s, id, ct), e.x.TieneFisico,
            ubicaciones is null ? null : ArchivoFisico.Ruta(e.x.UbicacionId, ubicaciones), prestadoA, e.x.IndiceDocumentoId,
            e.x.AreaProductoraId, Ruta(e.x.AreaProductoraId), e.x.ProcesoProductorId, Ruta(e.x.ProcesoProductorId),
            new ValoracionDto(e.x.DeclaratoriaValor, e.x.DeclaratoriaNumero, e.x.DeclaratoriaFecha, serie?.DeclaratoriaValor == true, serie?.DeclaratoriaNumero,
                serie?.DatosPersonales ?? DatosPersonales.Ninguno),
            e.x.EnteExternoId, e.x.EnteExternoId is { } eid ? await db.EntesExternos.Where(x => x.Id == eid).Select(x => x.Nombre).FirstOrDefaultAsync(ct) : null));
    }

    private static async Task<IResult?> ValidarAsync(SolicitudExpediente s, SgdiDbContext db, Solicitante sol, CancellationToken ct)
    {
        if (!await db.Catalogos.AnyAsync(c => c.Catalogo == "nivel_acceso" && c.Codigo == s.NivelAcceso && c.Activo, ct))
            return Respuestas.Validacion("nivelAcceso", "Nivel de acceso no válido.");
        if (!ControlAccesoDocumentos.PuedeClasificar(s.NivelAcceso, sol))
            return Respuestas.Validacion("nivelAcceso", "No puede clasificar como restringido sin el permiso correspondiente.");
        if (s.Serie is not null && !await db.Clasificacion.AnyAsync(n => n.Codigo == s.Serie && n.Activo && n.Tipo != TipoNodoClasificacion.Seccion, ct))
            return Respuestas.Validacion("serie", "Elija una serie o subserie activa del cuadro de clasificación.");
        if (s.EnteExternoId is { } en && en != Guid.Empty && !await db.EntesExternos.AnyAsync(x => x.Id == en, ct))
            return Respuestas.Validacion("enteExternoId", "El ente externo no existe.");
        return null;
    }

    private static async Task<IResult> Crear(SolicitudExpediente s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioConsecutivos consecutivos,
        IRegistroBitacora bitacora, ServicioProductor productor, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        if (await ValidarAsync(s, db, sol, ct) is { } error) return error;
        var unidad = s.UnidadId ?? sol.UnidadId;
        var r = await productor.ResolverAsync(s.AreaProductoraId, s.ProcesoProductorId, null, unidad, s.Serie, ct);
        if (!r.Ok) return Respuestas.Validacion(r.Campo!, r.Error!);
        var e = new Expediente
        {
            Codigo = await consecutivos.SiguienteAsync("expediente", ct),
            Titulo = s.Titulo.Trim(), Descripcion = s.Descripcion?.Trim(), Serie = s.Serie, NivelAcceso = s.NivelAcceso,
            UnidadId = unidad, ResponsableId = s.ResponsableId ?? sol.UsuarioId, CreadoPor = sol.UsuarioId,
            AreaProductoraId = r.AreaId, ProcesoProductorId = r.ProcesoId,
            ModeloId = s.ModeloId is { } m && await db.ModelosExpediente.AnyAsync(x => x.Id == m && x.Activo, ct) ? m : null,
            EnteExternoId = s.EnteExternoId is { } en && en != Guid.Empty ? en : null,
        };
        db.Expedientes.Add(e);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "expediente.apertura", Descripcion: $"Apertura del expediente {e.Codigo}.",
            EntidadTipo: "Expediente", EntidadId: e.Id.ToString()), ct);
        return Results.Created($"/api/expedientes/{e.Id}", new { e.Id, e.Codigo });
    }

    private static async Task<IResult> Editar(Guid id, SolicitudExpediente s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        ServicioProductor productor, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var e = await ControlAccesoDocumentos.Filtrar(db.Expedientes, sol).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return await Documentos.NoVisibleAsync(bitacora, "Expediente", id, ct);
        var nivel = await acceso.NivelExpedienteAsync(sol.SinPrestamos(), id, ct);
        if (nivel < NivelPermiso.Editar) return await Documentos.NivelInsuficienteAsync(bitacora, "Expediente", id, nivel, NivelPermiso.Editar, ct);
        if (e.Estado == EstadoExpediente.Cerrado) return Respuestas.Error("El expediente está cerrado. Reábralo para modificarlo.", 409);
        if (await ValidarAsync(s, db, sol, ct) is { } error) return error;
        // Al editar, unidad y responsable vacíos significan «sin cambio».
        var unidad = s.UnidadId ?? e.UnidadId;
        var responsable = s.ResponsableId ?? e.ResponsableId;
        // Nivel de acceso, unidad y responsable deciden quién ve y administra el expediente: cambiarlos es una
        // reclasificación y exige Administrar y un motivo (con Editar alguien podría hacerse responsable y escalar).
        var reclasifica = s.NivelAcceso != e.NivelAcceso || unidad != e.UnidadId || responsable != e.ResponsableId;
        if (reclasifica)
        {
            if (nivel < NivelPermiso.Administrar) return await Documentos.NivelInsuficienteAsync(bitacora, "Expediente", id, nivel, NivelPermiso.Administrar, ct);
            if (string.IsNullOrWhiteSpace(s.Motivo) || s.Motivo.Trim().Length < 10)
                return Respuestas.Validacion("motivo", "Indique el motivo de la reclasificación (mínimo 10 caracteres).");
            if (responsable is { } rid && rid != e.ResponsableId && !await db.Usuarios.AnyAsync(u => u.Id == rid && u.Activo, ct))
                return Respuestas.Validacion("responsableId", "La persona responsable no existe o está inactiva.");
            if (unidad is { } uid && uid != e.UnidadId && !await db.Unidades.AnyAsync(u => u.Id == uid, ct)) return Respuestas.Validacion("unidadId", "La unidad no existe.");
        }
        var previo = (e.NivelAcceso, e.UnidadId, e.ResponsableId);
        // Si no se indica productor se conserva el que tiene (un nodo ya cerrado sigue valiendo para lo producido).
        var r = await productor.ResolverAsync(s.AreaProductoraId ?? e.AreaProductoraId, s.ProcesoProductorId ?? e.ProcesoProductorId, null, s.UnidadId, s.Serie, ct,
            [e.AreaProductoraId, e.ProcesoProductorId]);
        if (!r.Ok) return Respuestas.Validacion(r.Campo!, r.Error!);
        var (area, proceso) = (r.AreaId, r.ProcesoId);
        var antes = (e.AreaProductoraId, e.ProcesoProductorId);
        e.Titulo = s.Titulo.Trim(); e.Descripcion = s.Descripcion?.Trim(); e.Serie = s.Serie; e.NivelAcceso = s.NivelAcceso;
        e.UnidadId = unidad; e.ResponsableId = responsable;
        // Ente externo: vacío es «sin cambio» y Guid.Empty lo quita.
        if (s.EnteExternoId is { } ente) e.EnteExternoId = ente == Guid.Empty ? null : ente;
        e.AreaProductoraId = area; e.ProcesoProductorId = proceso;
        await db.SaveChangesAsync(ct);
        if (reclasifica)
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "expediente.reclasificacion", Severidad: SeveridadEvento.Alta,
                Descripcion: $"Reclasificación de {e.Codigo}. Motivo: {s.Motivo!.Trim()}", EntidadTipo: "Expediente", EntidadId: id.ToString(),
                Detalle: new { antes = new { nivel = previo.NivelAcceso, unidad = previo.UnidadId, responsable = previo.ResponsableId },
                    despues = new { nivel = e.NivelAcceso, unidad = e.UnidadId, responsable = e.ResponsableId } }), ct);
        if (antes != (area, proceso))
        {
            // Los documentos del expediente heredan su productor.
            await db.Documentos.Where(d => d.ExpedienteId == id).ExecuteUpdateAsync(u => u.SetProperty(d => d.AreaProductoraId, area).SetProperty(d => d.ProcesoProductorId, proceso), ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "expediente.productor", Severidad: SeveridadEvento.Media,
                Descripcion: $"Cambio del productor del expediente {e.Codigo} (y de sus documentos).", EntidadTipo: "Expediente", EntidadId: id.ToString(),
                Detalle: new { antes = new { area = antes.AreaProductoraId, proceso = antes.ProcesoProductorId }, despues = new { area, proceso } }), ct);
        }
        return Results.NoContent();
    }

    /// <summary>
    /// Registra (o corrige) la fecha del evento que inicia el plazo de retención de la serie, por ejemplo el fin de la
    /// relación laboral. Lo puede enviar una persona o un sistema conectado (con su clave de API). Una vez transferido el
    /// expediente, el plazo ya corrió y la fecha no se cambia.
    /// </summary>
    private static async Task<IResult> RegistrarEvento(Guid id, SolicitudEvento s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var e = await ControlAccesoDocumentos.Filtrar(db.Expedientes, sol).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return await Documentos.NoVisibleAsync(bitacora, "Expediente", id, ct);
        var nivel = await acceso.NivelExpedienteAsync(sol.SinPrestamos(), id, ct);
        if (nivel < NivelPermiso.Editar) return await Documentos.NivelInsuficienteAsync(bitacora, "Expediente", id, nivel, NivelPermiso.Editar, ct);
        var serie = e.Serie is null ? null : await db.Clasificacion.AsNoTracking().FirstOrDefaultAsync(n => n.Codigo == e.Serie, ct);
        if (string.IsNullOrWhiteSpace(serie?.EventoRetencion)) return Respuestas.Error("La serie de este expediente no define un evento: su plazo corre desde el cierre.", 409);
        if (e.Fase != FaseArchivo.Gestion) return Respuestas.Error("El expediente ya se transfirió: su plazo de gestión ya corrió.", 409);
        var hoy = DateOnly.FromDateTime(reloj.GetUtcNow().UtcDateTime);
        if (s.Fecha is { } f && f > hoy) return Respuestas.Validacion("fecha", "La fecha del evento no puede ser futura.");
        if (s.Fecha is null && string.IsNullOrWhiteSpace(s.Nota)) return Respuestas.Validacion("nota", "Para quitar la fecha del evento, anote el motivo.");
        if (e.FechaEvento is not null && s.Fecha != e.FechaEvento && string.IsNullOrWhiteSpace(s.Nota))
            return Respuestas.Validacion("nota", "Para corregir una fecha ya registrada, anote el motivo.");
        var antes = e.FechaEvento;
        e.FechaEvento = s.Fecha; e.EventoNota = s.Nota?.Trim(); e.EventoRegistradoPor = sol.UsuarioId;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "expediente.evento_retencion", Severidad: antes is null ? SeveridadEvento.Info : SeveridadEvento.Media,
            Descripcion: $"{serie!.EventoRetencion} de {e.Codigo}: {(s.Fecha is { } fe ? fe.ToString("yyyy-MM-dd") : "sin fecha")}" + (antes is null ? "." : $" (antes {antes:yyyy-MM-dd}).")
                + (e.EventoNota is null ? "" : $" {e.EventoNota}"),
            EntidadTipo: "Expediente", EntidadId: id.ToString()), ct);
        return Results.Ok(new { e.FechaEvento, venceGestion = Retencion.VenceGestion(e, serie), venceCentral = Retencion.VenceCentral(e, serie) });
    }

    private static async Task<IResult> CambiarEstado(Guid id, bool cerrar, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        TimeProvider reloj, ServicioIndice indices, IServicioParametros parametros, CancellationToken ct, string? motivo = null)
    {
        // NTN-001: tras el cierre los metadatos no cambian; reabrir es excepcional y siempre lleva motivo.
        if (!cerrar && (motivo is null || motivo.Trim().Length < 10)) return Respuestas.Validacion("motivo", "Indique el motivo de la reapertura (al menos 10 caracteres).");
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var e = await ControlAccesoDocumentos.Filtrar(db.Expedientes, sol).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return await Documentos.NoVisibleAsync(bitacora, "Expediente", id, ct);
        var nivel = await acceso.NivelExpedienteAsync(sol.SinPrestamos(), id, ct);
        if (nivel < NivelPermiso.Editar) return await Documentos.NivelInsuficienteAsync(bitacora, "Expediente", id, nivel, NivelPermiso.Editar, ct);
        if (e.Fase != FaseArchivo.Gestion) return Respuestas.Error("El expediente ya salió del archivo de gestión; no se puede reabrir ni cerrar.", 409);
        if (!cerrar && await db.ActasExpedientes.AnyAsync(x => x.ExpedienteId == id && (x.Acta!.Estado == EstadoActa.PorAprobar || x.Acta.Estado == EstadoActa.Aprobada), ct))
            return Respuestas.Error("El expediente está en un acta de disposición en curso.", 409);
        e.Estado = cerrar ? EstadoExpediente.Cerrado : EstadoExpediente.Abierto;
        e.CerradoEn = cerrar ? reloj.GetUtcNow() : null;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, cerrar ? "expediente.cierre" : "expediente.reapertura",
            Severidad: cerrar ? SeveridadEvento.Info : SeveridadEvento.Media, Descripcion: $"{(cerrar ? "Cierre" : "Reapertura")} del expediente {e.Codigo}." + (cerrar ? "" : $" Motivo: {motivo!.Trim()}"),
            EntidadTipo: "Expediente", EntidadId: id.ToString()), ct);
        // Al cerrar se genera el índice electrónico (foliado y sellado). Si falla, el cierre se mantiene y se puede regenerar.
        if (cerrar)
        {
            try { await indices.GenerarAsync(id, sol.UsuarioId, await Redaccion.UrlVerificacionAsync(http, parametros, ct), http.Connection.RemoteIpAddress?.ToString(), ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Sistema, "expediente.indice", ResultadoEvento.Fallo, SeveridadEvento.Media,
                    $"No se pudo generar el índice de {e.Codigo} al cerrarlo: {ex.Message}", "Expediente", id.ToString()), ct);
            }
        }
        return Results.NoContent();
    }
}
