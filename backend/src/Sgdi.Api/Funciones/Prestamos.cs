using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record PrestamoDto(Guid Id, string Codigo, Guid ExpedienteId, string Expediente, string? TituloExpediente, string NivelAcceso, Guid SolicitanteId, string? Solicitante,
    string? UnidadSolicitante, TipoPrestamo Tipo, string Motivo, int Dias, EstadoPrestamo Estado, bool Vencido, string? Gestor, DateTimeOffset? AprobadoEn,
    DateTimeOffset? VenceEn, DateTimeOffset? EntregadoEn, DateTimeOffset? DevueltoEn, string? Observaciones, DateTimeOffset CreadoEn);
public sealed record SolicitudPrestamo(Guid ExpedienteId, TipoPrestamo Tipo, [Required, MinLength(10), MaxLength(1000)] string Motivo, [Range(1, 365)] int Dias);
public sealed record SolicitudAprobarPrestamo([Range(1, 365)] int? Dias, [MaxLength(1000)] string? Observaciones);
public sealed record SolicitudObservacion([MaxLength(1000)] string? Observaciones);
public sealed record ExpedienteParaPrestamo(Guid Id, string Codigo, string? Titulo, string NivelAcceso, FaseArchivo Fase, bool Visible);

public static class Prestamos
{
    private static readonly EstadoPrestamo[] Activos = [EstadoPrestamo.Solicitado, EstadoPrestamo.Aprobado, EstadoPrestamo.Entregado];

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/prestamos").WithTags("Préstamos");
        g.MapGet("/", Listar).RequiereAlgunPermiso(Permisos.PrestamosSolicitar, Permisos.PrestamosGestionar);
        g.MapGet("/expediente", BuscarExpediente).RequierePermiso(Permisos.PrestamosSolicitar);
        g.MapGet("/expedientes", BuscarExpedientes).RequierePermiso(Permisos.PrestamosSolicitar);
        g.MapPost("/", Solicitar).RequierePermiso(Permisos.PrestamosSolicitar);
        g.MapPost("/{id:guid}/aprobar", Aprobar).RequierePermiso(Permisos.PrestamosGestionar);
        g.MapPost("/{id:guid}/rechazar", Rechazar).RequierePermiso(Permisos.PrestamosGestionar);
        g.MapPost("/{id:guid}/entregar", Entregar).RequierePermiso(Permisos.PrestamosGestionar);
        g.MapPost("/{id:guid}/devolver", Devolver).RequiereAlgunPermiso(Permisos.PrestamosSolicitar, Permisos.PrestamosGestionar);
        g.MapPost("/{id:guid}/cancelar", Cancelar).RequierePermiso(Permisos.PrestamosSolicitar);
    }

    private static IQueryable<PrestamoDto> Proyectar(IQueryable<Prestamo> q, DateTimeOffset ahora) => q.Select(p => new PrestamoDto(p.Id, p.Codigo, p.ExpedienteId,
        p.Expediente!.Codigo, p.Expediente.Titulo, p.Expediente.NivelAcceso, p.SolicitanteId, p.Solicitante != null ? p.Solicitante.NombreCompleto : null,
        p.Solicitante != null && p.Solicitante.Unidad != null ? p.Solicitante.Unidad.Nombre : null, p.Tipo, p.Motivo, p.Dias, p.Estado,
        (p.Estado == EstadoPrestamo.Entregado || (p.Estado == EstadoPrestamo.Aprobado && p.Tipo == TipoPrestamo.Digital)) && p.VenceEn < ahora,
        p.Gestor != null ? p.Gestor.NombreCompleto : null, p.AprobadoEn, p.VenceEn, p.EntregadoEn, p.DevueltoEn, p.Observaciones, p.CreadoEn));

    /// <summary>ambito: «mios» (los propios) o «gestion» (todos; exige prestamos.gestionar). estado: activos, vencidos, historial o un estado concreto.</summary>
    private static async Task<IResult> Listar(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, TimeProvider reloj, CancellationToken ct,
        string ambito = "mios", string? estado = null, string? texto = null, int pagina = 1, int tamano = 25)
    {
        tamano = Math.Clamp(tamano, 5, 200);
        pagina = Math.Max(1, pagina);
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var ahora = reloj.GetUtcNow();
        var q = db.Prestamos.AsNoTracking();
        if (ambito == "gestion")
        {
            if (!sol.Permisos.Contains(Permisos.PrestamosGestionar)) return Respuestas.Error("No tiene permiso para gestionar préstamos.", 403);
        }
        else q = q.Where(p => p.SolicitanteId == sol.UsuarioId);
        q = estado switch
        {
            null or "" => q,
            "activos" => q.Where(p => Activos.Contains(p.Estado)),
            "vencidos" => q.Where(p => (p.Estado == EstadoPrestamo.Entregado || (p.Estado == EstadoPrestamo.Aprobado && p.Tipo == TipoPrestamo.Digital)) && p.VenceEn < ahora),
            "historial" => q.Where(p => !Activos.Contains(p.Estado)),
            _ when Enum.TryParse<EstadoPrestamo>(estado, true, out var e) => q.Where(p => p.Estado == e),
            _ => q,
        };
        if (!string.IsNullOrWhiteSpace(texto))
        {
            var t = $"%{texto.Trim()}%";
            q = db.Database.IsNpgsql()
                ? q.Where(p => EF.Functions.ILike(p.Codigo, t) || EF.Functions.ILike(p.Expediente!.Codigo, t) || EF.Functions.ILike(p.Solicitante!.NombreCompleto, t))
                : q.Where(p => p.Codigo.Contains(texto) || p.Expediente!.Codigo.Contains(texto));
        }
        var total = await q.CountAsync(ct);
        var lista = await Proyectar(q.OrderByDescending(p => p.CreadoEn).Skip((pagina - 1) * tamano).Take(tamano), ahora).ToListAsync(ct);
        // El título de un expediente que la persona no puede ver no se revela (salvo a quien gestiona préstamos).
        if (ambito != "gestion")
        {
            var visibles = await ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), sol).Where(e => lista.Select(l => l.ExpedienteId).Contains(e.Id)).Select(e => e.Id).ToListAsync(ct);
            lista = lista.Select(l => visibles.Contains(l.ExpedienteId) ? l : l with { TituloExpediente = null }).ToList();
        }
        return Results.Ok(new Pagina<PrestamoDto>(lista, total, pagina, tamano));
    }

    /// <summary>Busca un expediente por su código exacto para pedirlo en préstamo; si no es visible, no revela el título.</summary>
    private static async Task<IResult> BuscarExpediente(string codigo, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var c = codigo.Trim().ToUpperInvariant();
        var e = await db.Expedientes.AsNoTracking().Where(x => x.Codigo == c).Select(x => new { x.Id, x.Codigo, x.Titulo, x.NivelAcceso, x.Fase }).FirstOrDefaultAsync(ct);
        if (e is null) return Respuestas.NoEncontrado("El expediente");
        var visible = await ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), sol.SinPrestamos()).AnyAsync(x => x.Id == e.Id, ct);
        if (!visible)
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "prestamo.busqueda_reservado", Descripcion: $"Búsqueda del expediente reservado {e.Codigo} para préstamo.",
                EntidadTipo: "Expediente", EntidadId: e.Id.ToString()), ct);
        return Results.Ok(new ExpedienteParaPrestamo(e.Id, e.Codigo, visible ? e.Titulo : null, e.NivelAcceso, e.Fase, visible));
    }

    /// <summary>
    /// Búsqueda para elegir el expediente a pedir: los visibles por código o título; los reservados solo por código (sin revelar el título).
    /// </summary>
    private static async Task<IResult> BuscarExpedientes(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct, string? texto = null)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var t = (texto ?? "").Trim();
        var visibles = ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), sol.SinPrestamos()).Select(x => x.Id);
        var q = db.Expedientes.AsNoTracking().Where(x => x.Fase != FaseArchivo.Eliminado);
        var npg = db.Database.IsNpgsql();
        if (t.Length > 0)
        {
            var patron = $"%{t}%";
            var codigo = t.ToUpperInvariant();
            q = npg
                ? q.Where(x => EF.Functions.ILike(x.Codigo, patron) || (visibles.Contains(x.Id) && EF.Functions.ILike(x.Titulo, patron)))
                : q.Where(x => x.Codigo.Contains(codigo) || (visibles.Contains(x.Id) && x.Titulo.Contains(t)));
        }
        else q = q.Where(x => visibles.Contains(x.Id));
        var lista = await q.OrderByDescending(x => x.CreadoEn).Take(20)
            .Select(x => new { x.Id, x.Codigo, x.Titulo, x.NivelAcceso, x.Fase, Visible = visibles.Contains(x.Id) }).ToListAsync(ct);
        return Results.Ok(lista.Select(e => new ExpedienteParaPrestamo(e.Id, e.Codigo, e.Visible ? e.Titulo : null, e.NivelAcceso, e.Fase, e.Visible)));
    }

    private static async Task<IResult> Solicitar(SolicitudPrestamo s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioConsecutivos consecutivos,
        IServicioParametros parametros, IRegistroBitacora bitacora, ServicioNotificaciones avisos, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var max = await parametros.EnteroAsync(ClavesParametro.PrestamoDiasMaximo, 30, ct);
        if (s.Dias > max) return Respuestas.Validacion("dias", $"El máximo es de {max} días.");
        var e = await db.Expedientes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == s.ExpedienteId, ct);
        if (e is null || e.Fase == FaseArchivo.Eliminado) return Respuestas.Validacion("expedienteId", "El expediente no existe o fue eliminado.");
        if (s.Tipo == TipoPrestamo.Digital && await ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), sol.SinPrestamos()).AnyAsync(x => x.Id == e.Id, ct))
            return Respuestas.Validacion("tipo", "Ya tiene acceso digital a este expediente; no necesita préstamo.");
        if (await db.Prestamos.AnyAsync(p => p.ExpedienteId == e.Id && p.SolicitanteId == sol.UsuarioId && p.Tipo == s.Tipo && Activos.Contains(p.Estado), ct))
            return Respuestas.Error("Ya tiene un préstamo activo o pendiente de este expediente.", 409);
        var p = new Prestamo
        {
            Codigo = await consecutivos.SiguienteAsync("prestamo", ct), ExpedienteId = e.Id, SolicitanteId = sol.UsuarioId, Tipo = s.Tipo, Motivo = s.Motivo.Trim(), Dias = s.Dias,
        };
        db.Prestamos.Add(p);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "prestamo.solicitud", Descripcion: $"Solicitud de préstamo {p.Codigo} ({s.Tipo}) del expediente {e.Codigo} por {s.Dias} días.",
            EntidadTipo: "Prestamo", EntidadId: p.Id.ToString()), ct);
        await avisos.APermisoAsync(Permisos.PrestamosGestionar, new Aviso("prestamo.solicitado", $"Préstamo por aprobar: {p.Codigo} ({e.Codigo})",
            $"Préstamo {(s.Tipo == TipoPrestamo.Digital ? "digital" : "físico")} por {s.Dias} días.", "/prestamos?ambito=gestion"), sol.UsuarioId, ct);
        return Results.Created($"/api/prestamos/{p.Id}", new { p.Id, p.Codigo });
    }

    private static async Task<IResult> Aprobar(Guid id, SolicitudAprobarPrestamo s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IServicioParametros parametros,
        IRegistroBitacora bitacora, TimeProvider reloj, ServicioNotificaciones avisos, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var p = await db.Prestamos.Include(x => x.Expediente).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("El préstamo");
        if (p.Estado != EstadoPrestamo.Solicitado) return Respuestas.Error("El préstamo ya no está pendiente.", 409);
        if (p.SolicitanteId == sol.UsuarioId)
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "prestamo.autoaprobacion", ResultadoEvento.Denegado, SeveridadEvento.Alta,
                $"Intento de aprobar el préstamo propio {p.Codigo}.", "Prestamo", id.ToString()), ct);
            return Respuestas.Error("Segregación de funciones: no puede aprobar su propio préstamo.", 403);
        }
        // Solo concede acceso quien a su vez puede ver el expediente.
        if (!await ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), sol.SinPrestamos()).AnyAsync(x => x.Id == p.ExpedienteId, ct))
            return Respuestas.Error("No puede aprobar el préstamo de un expediente que usted no puede consultar.", 403);
        var max = await parametros.EnteroAsync(ClavesParametro.PrestamoDiasMaximo, 30, ct);
        if (s.Dias is { } d && d > max) return Respuestas.Validacion("dias", $"El máximo es de {max} días.");
        if (p.Tipo == TipoPrestamo.Fisico && await db.Prestamos.AnyAsync(x => x.ExpedienteId == p.ExpedienteId && x.Id != id && x.Tipo == TipoPrestamo.Fisico
                && (x.Estado == EstadoPrestamo.Aprobado || x.Estado == EstadoPrestamo.Entregado), ct))
            return Respuestas.Error("La carpeta física ya está prestada o comprometida en otro préstamo.", 409);
        var ahora = reloj.GetUtcNow();
        p.Dias = Math.Min(s.Dias ?? p.Dias, max);
        p.Estado = EstadoPrestamo.Aprobado; p.GestionadoPor = sol.UsuarioId; p.AprobadoEn = ahora; p.Observaciones = s.Observaciones?.Trim();
        // El digital corre desde la aprobación; el físico, desde la entrega.
        p.VenceEn = p.Tipo == TipoPrestamo.Digital ? ahora.AddDays(p.Dias) : null;
        await db.SaveChangesAsync(ct);
        await avisos.AUsuariosAsync([p.SolicitanteId], new Aviso("prestamo.aprobado", $"Préstamo aprobado: {p.Codigo} ({p.Expediente!.Codigo})",
            p.Tipo == TipoPrestamo.Digital ? $"Puede consultarlo hasta el {p.VenceEn:dd/MM/yyyy}." : "Retire la carpeta en el archivo.", "/prestamos"), sol.UsuarioId, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "prestamo.aprobacion", Severidad: p.Expediente!.NivelAcceso is "CON" or "RES" ? SeveridadEvento.Media : SeveridadEvento.Info,
            Descripcion: $"Aprobación del préstamo {p.Codigo} ({p.Tipo}) de {p.Expediente.Codigo} por {p.Dias} días.", EntidadTipo: "Prestamo", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Rechazar(Guid id, SolicitudMotivo s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, ServicioNotificaciones avisos, CancellationToken ct)
    {
        var p = await db.Prestamos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("El préstamo");
        if (p.Estado != EstadoPrestamo.Solicitado) return Respuestas.Error("El préstamo ya no está pendiente.", 409);
        p.Estado = EstadoPrestamo.Rechazado; p.GestionadoPor = http.User.IdObligatorio(); p.Observaciones = s.Motivo.Trim();
        await db.SaveChangesAsync(ct);
        await avisos.AUsuariosAsync([p.SolicitanteId], new Aviso("prestamo.rechazado", $"Préstamo rechazado: {p.Codigo}", p.Observaciones, "/prestamos"), http.User.IdObligatorio(), ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "prestamo.rechazo", Descripcion: $"Rechazo del préstamo {p.Codigo}: {p.Observaciones}",
            EntidadTipo: "Prestamo", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Entregar(Guid id, SolicitudObservacion s, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var p = await db.Prestamos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("El préstamo");
        if (p.Tipo != TipoPrestamo.Fisico || p.Estado != EstadoPrestamo.Aprobado) return Respuestas.Error("Solo se entregan préstamos físicos aprobados.", 409);
        var ahora = reloj.GetUtcNow();
        p.Estado = EstadoPrestamo.Entregado; p.EntregadoEn = ahora; p.VenceEn = ahora.AddDays(p.Dias);
        if (!string.IsNullOrWhiteSpace(s.Observaciones)) p.Observaciones = s.Observaciones.Trim();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "prestamo.entrega", Descripcion: $"Entrega física del préstamo {p.Codigo}; vence el {p.VenceEn:yyyy-MM-dd}.",
            EntidadTipo: "Prestamo", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>Digital: lo puede dar por terminado quien lo pidió o quien gestiona. Físico: lo recibe quien gestiona.</summary>
    private static async Task<IResult> Devolver(Guid id, SolicitudObservacion s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var p = await db.Prestamos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("El préstamo");
        var gestiona = sol.Permisos.Contains(Permisos.PrestamosGestionar);
        var valido = p.Tipo == TipoPrestamo.Digital
            ? p.Estado == EstadoPrestamo.Aprobado && (gestiona || p.SolicitanteId == sol.UsuarioId)
            : p.Estado == EstadoPrestamo.Entregado && gestiona;
        if (!valido) return Respuestas.Error(p.Tipo == TipoPrestamo.Fisico ? "La devolución física la registra quien gestiona los préstamos." : "El préstamo no está vigente.", 409);
        var ahora = reloj.GetUtcNow();
        var tarde = p.VenceEn < ahora;
        p.Estado = EstadoPrestamo.Devuelto; p.DevueltoEn = ahora;
        if (!string.IsNullOrWhiteSpace(s.Observaciones)) p.Observaciones = s.Observaciones.Trim();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "prestamo.devolucion", Severidad: tarde ? SeveridadEvento.Media : SeveridadEvento.Info,
            Descripcion: $"Devolución del préstamo {p.Codigo}{(tarde ? " (fuera de plazo)" : "")}.", EntidadTipo: "Prestamo", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Cancelar(Guid id, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var p = await db.Prestamos.FirstOrDefaultAsync(x => x.Id == id && x.SolicitanteId == http.User.IdObligatorio(), ct);
        if (p is null) return Respuestas.NoEncontrado("El préstamo");
        if (p.Estado != EstadoPrestamo.Solicitado) return Respuestas.Error("Solo se cancelan solicitudes pendientes.", 409);
        p.Estado = EstadoPrestamo.Cancelado;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "prestamo.cancelacion", Descripcion: $"Cancelación de la solicitud {p.Codigo}.",
            EntidadTipo: "Prestamo", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }
}
