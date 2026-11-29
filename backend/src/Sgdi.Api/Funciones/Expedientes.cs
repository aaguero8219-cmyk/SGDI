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

public sealed record ExpedienteListaDto(Guid Id, string Codigo, string Titulo, string? Serie, string NivelAcceso, string? Unidad, string? Responsable,
    EstadoExpediente Estado, int Documentos, DateTimeOffset CreadoEn, DateTimeOffset? CerradoEn, FaseArchivo Fase, bool BloqueoLegal);
public sealed record ExpedienteDetalleDto(Guid Id, string Codigo, string Titulo, string? Descripcion, string? Serie, string NivelAcceso, Guid? UnidadId, string? Unidad,
    Guid? ResponsableId, string? Responsable, EstadoExpediente Estado, DateTimeOffset CreadoEn, DateTimeOffset? CerradoEn, FaseArchivo Fase, DateTimeOffset? TransferidoEn,
    bool BloqueoLegal, string? MotivoBloqueo, string? NombreSerie, RetencionExpedienteDto? Retencion, bool PorPrestamo, IReadOnlyList<DocumentoListaDto> Documentos,
    NivelPermiso MiNivel, bool TieneFisico = false, string? Ubicacion = null, string? PrestadoA = null, Guid? IndiceDocumentoId = null);
public sealed record RetencionExpedienteDto(int PlazoGestionAnios, int PlazoCentralAnios, DisposicionFinal Disposicion, DateTimeOffset? VenceGestion, DateTimeOffset? VenceCentral);
public sealed record SolicitudExpediente([Required, MaxLength(250)] string Titulo, [MaxLength(2000)] string? Descripcion, [MaxLength(60)] string? Serie,
    [Required, MaxLength(10)] string NivelAcceso, Guid? UnidadId, Guid? ResponsableId);
public sealed record OpcionExpediente(Guid Id, string Codigo, string Titulo, string NivelAcceso);

public static class Expedientes
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/expedientes").WithTags("Expedientes");
        g.MapGet("/", Listar).RequierePermiso(Permisos.ExpedientesVer);
        g.MapGet("/abiertos", Abiertos).RequierePermiso(Permisos.DocumentosCrear);
        g.MapGet("/{id:guid}", Obtener).RequierePermiso(Permisos.ExpedientesVer);
        g.MapPost("/", Crear).RequierePermiso(Permisos.ExpedientesGestionar);
        g.MapPut("/{id:guid}", Editar).RequierePermiso(Permisos.ExpedientesGestionar);
        g.MapPost("/{id:guid}/cerrar", (Guid id, HttpContext h, SgdiDbContext db, ControlAccesoDocumentos c, IRegistroBitacora b, TimeProvider r, ServicioIndice i, IServicioParametros p, CancellationToken ct) => CambiarEstado(id, true, h, db, c, b, r, i, p, ct)).RequierePermiso(Permisos.ExpedientesGestionar);
        g.MapPost("/{id:guid}/reabrir", (Guid id, HttpContext h, SgdiDbContext db, ControlAccesoDocumentos c, IRegistroBitacora b, TimeProvider r, ServicioIndice i, IServicioParametros p, CancellationToken ct) => CambiarEstado(id, false, h, db, c, b, r, i, p, ct)).RequierePermiso(Permisos.ExpedientesGestionar);
    }

    private static async Task<IResult> Listar(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct,
        string? texto = null, EstadoExpediente? estado = null, string? serie = null, FaseArchivo? fase = null, int pagina = 1, int tamano = 25)
    {
        tamano = Math.Clamp(tamano, 5, 200);
        pagina = Math.Max(1, pagina);
        var s = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var q = ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), s);
        if (!string.IsNullOrWhiteSpace(texto))
        {
            var t = $"%{texto.Trim()}%";
            q = db.Database.IsNpgsql()
                ? q.Where(e => EF.Functions.ILike(e.Titulo, t) || EF.Functions.ILike(e.Codigo, t) || EF.Functions.ILike(e.Descripcion!, t))
                : q.Where(e => e.Titulo.Contains(texto) || e.Codigo.Contains(texto));
        }
        if (estado is not null) q = q.Where(e => e.Estado == estado);
        if (!string.IsNullOrWhiteSpace(serie)) q = q.Where(e => e.Serie == serie);
        if (fase is not null) q = q.Where(e => e.Fase == fase);
        var total = await q.CountAsync(ct);
        var lista = await q.OrderByDescending(e => e.CreadoEn).Skip((pagina - 1) * tamano).Take(tamano)
            .Select(e => new ExpedienteListaDto(e.Id, e.Codigo, e.Titulo, e.Serie, e.NivelAcceso, e.Unidad != null ? e.Unidad.Nombre : null,
                e.Responsable != null ? e.Responsable.NombreCompleto : null, e.Estado, e.Documentos.Count, e.CreadoEn, e.CerradoEn, e.Fase, e.BloqueoLegal))
            .ToListAsync(ct);
        return Results.Ok(new Pagina<ExpedienteListaDto>(lista, total, pagina, tamano));
    }

    private static async Task<IResult> Abiertos(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var s = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        return Results.Ok(await ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), s)
            .Where(e => e.Estado == EstadoExpediente.Abierto).OrderByDescending(e => e.CreadoEn).Take(500)
            .Select(e => new OpcionExpediente(e.Id, e.Codigo, e.Titulo, e.NivelAcceso)).ToListAsync(ct));
    }

    private static async Task<IResult> Obtener(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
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
            ? new RetencionExpedienteDto(serie.PlazoGestionAnios, serie.PlazoCentralAnios, serie.Disposicion, Retencion.VenceGestion(e.x, serie), Retencion.VenceCentral(e.x, serie))
            : null;
        return Results.Ok(new ExpedienteDetalleDto(e.x.Id, e.x.Codigo, e.x.Titulo, e.x.Descripcion, e.x.Serie, e.x.NivelAcceso, e.x.UnidadId, e.Unidad,
            e.x.ResponsableId, e.Responsable, e.x.Estado, e.x.CreadoEn, e.x.CerradoEn, e.x.Fase, e.x.TransferidoEn, e.x.BloqueoLegal, e.x.MotivoBloqueo, serie?.Nombre,
            retencion, porPrestamo, docs, await acceso.NivelExpedienteAsync(s, id, ct), e.x.TieneFisico,
            ubicaciones is null ? null : ArchivoFisico.Ruta(e.x.UbicacionId, ubicaciones), prestadoA, e.x.IndiceDocumentoId));
    }

    private static async Task<IResult?> ValidarAsync(SolicitudExpediente s, SgdiDbContext db, Solicitante sol, CancellationToken ct)
    {
        if (!await db.Catalogos.AnyAsync(c => c.Catalogo == "nivel_acceso" && c.Codigo == s.NivelAcceso && c.Activo, ct))
            return Respuestas.Validacion("nivelAcceso", "Nivel de acceso no válido.");
        if (!ControlAccesoDocumentos.PuedeClasificar(s.NivelAcceso, sol))
            return Respuestas.Validacion("nivelAcceso", "No puede clasificar como restringido sin el permiso correspondiente.");
        if (s.Serie is not null && !await db.Clasificacion.AnyAsync(n => n.Codigo == s.Serie && n.Activo && n.Tipo != TipoNodoClasificacion.Seccion, ct))
            return Respuestas.Validacion("serie", "Elija una serie o subserie activa del cuadro de clasificación.");
        return null;
    }

    private static async Task<IResult> Crear(SolicitudExpediente s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioConsecutivos consecutivos,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        if (await ValidarAsync(s, db, sol, ct) is { } error) return error;
        var e = new Expediente
        {
            Codigo = await consecutivos.SiguienteAsync("expediente", ct),
            Titulo = s.Titulo.Trim(), Descripcion = s.Descripcion?.Trim(), Serie = s.Serie, NivelAcceso = s.NivelAcceso,
            UnidadId = s.UnidadId ?? sol.UnidadId, ResponsableId = s.ResponsableId ?? sol.UsuarioId, CreadoPor = sol.UsuarioId,
        };
        db.Expedientes.Add(e);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "expediente.apertura", Descripcion: $"Apertura del expediente {e.Codigo}.",
            EntidadTipo: "Expediente", EntidadId: e.Id.ToString()), ct);
        return Results.Created($"/api/expedientes/{e.Id}", new { e.Id, e.Codigo });
    }

    private static async Task<IResult> Editar(Guid id, SolicitudExpediente s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var e = await ControlAccesoDocumentos.Filtrar(db.Expedientes, sol).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return await Documentos.NoVisibleAsync(bitacora, "Expediente", id, ct);
        var nivel = await acceso.NivelExpedienteAsync(sol.SinPrestamos(), id, ct);
        if (nivel < NivelPermiso.Editar) return await Documentos.NivelInsuficienteAsync(bitacora, "Expediente", id, nivel, NivelPermiso.Editar, ct);
        if (e.Estado == EstadoExpediente.Cerrado) return Respuestas.Error("El expediente está cerrado. Reábralo para modificarlo.", 409);
        if (await ValidarAsync(s, db, sol, ct) is { } error) return error;
        e.Titulo = s.Titulo.Trim(); e.Descripcion = s.Descripcion?.Trim(); e.Serie = s.Serie; e.NivelAcceso = s.NivelAcceso;
        e.UnidadId = s.UnidadId; e.ResponsableId = s.ResponsableId;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> CambiarEstado(Guid id, bool cerrar, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        TimeProvider reloj, ServicioIndice indices, IServicioParametros parametros, CancellationToken ct)
    {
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
            Severidad: cerrar ? SeveridadEvento.Info : SeveridadEvento.Media, Descripcion: $"{(cerrar ? "Cierre" : "Reapertura")} del expediente {e.Codigo}.",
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
