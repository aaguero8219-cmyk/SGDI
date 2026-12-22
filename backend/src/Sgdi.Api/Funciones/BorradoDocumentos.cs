using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Ia;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudBorrar([MaxLength(500)] string? Motivo);
public sealed record SolicitudEliminarDefinitivo([Required, MinLength(10), MaxLength(500)] string Motivo);
public sealed record Borrabilidad(bool Borrable, string? Motivo);
public sealed record DocumentoBorrado(Guid Id, string Codigo, string? Titulo, string? Motivo, string? BorradoPor, DateTimeOffset BorradoEn, DateTimeOffset Vence);
public sealed record DocumentoSegundaPapelera(Guid Id, string Codigo, string? Titulo, string TipoDocumental, string? Motivo, string? BorradoPor, DateTimeOffset BorradoEn,
    string? EnviadoPor, DateTimeOffset? EnviadoEn, bool PorVencimiento);

/// <summary>
/// Reglas de borrado: solo se borra lo que no tiene valor de registro. Un documento firmado, numerado, retenido, transferido,
/// en un expediente cerrado o que forma parte del libro de actas es un documento público (Ley 7202): se anula o se elimina por disposición.
/// </summary>
public static class ReglasBorrado
{
    /// <summary>Tipos documentales del libro de actas y de las certificaciones: nunca se borran.</summary>
    public static readonly string[] TiposProtegidos = ["ACT", "LIB", "IDX", "CER"];

    /// <summary>Motivo por el que el documento no se puede borrar, o null si se puede.</summary>
    public static async Task<string?> MotivoNoBorrableAsync(SgdiDbContext db, Documento d, CancellationToken ct)
    {
        if (d.Estado == EstadoDocumento.Anulado) return "El documento está anulado: queda archivado como anulado.";
        if (d.Estado == EstadoDocumento.Eliminado) return "El documento ya fue eliminado.";
        if (d.NumeroOficial is not null) return $"Tiene número oficial ({d.NumeroOficial}): es un documento emitido. Si fue un error, anúlelo.";
        if (TiposProtegidos.Contains(d.TipoDocumental)) return "Forma parte del libro de actas o es una certificación: no se borra.";
        if (d.BloqueoLegal || await CongelamientosApi.DocumentoRetenidoAsync(db, d, ct)) return "Está retenido por un bloqueo o congelamiento legal.";
        if (d.Fase != FaseArchivo.Gestion) return "Ya se transfirió del archivo de gestión: solo se elimina por disposición documental.";
        if (d.DeclaratoriaValor) return "Tiene declaratoria de valor científico-cultural.";
        if (d.ExpedienteId is { } e && await db.Expedientes.AnyAsync(x => x.Id == e && x.Estado == EstadoExpediente.Cerrado, ct))
            return "Pertenece a un expediente cerrado.";
        if (await db.Firmas.AnyAsync(f => f.DocumentoId == d.Id, ct) || await db.FirmasCertificadas.AnyAsync(f => f.DocumentoId == d.Id, ct)
            || await db.FirmasRubrica.AnyAsync(f => f.DocumentoId == d.Id && f.Estado == EstadoFirmaRubrica.Completada, ct))
            return "Tiene firmas o sellos: es un documento con valor de registro. Si fue un error, anúlelo.";
        if (await db.SesionesOrgano.AnyAsync(s => s.ActaDocumentoId == d.Id, ct) || await db.AsientosLibro.AnyAsync(a => a.DocumentoId == d.Id, ct)
            || await db.LibrosActas.AnyAsync(l => l.AperturaDocumentoId == d.Id || l.CierreDocumentoId == d.Id || l.IndiceDocumentoId == d.Id, ct)
            || await db.NotasAsiento.AnyAsync(n => n.DocumentoId == d.Id, ct))
            return "Forma parte del libro de actas.";
        if (await db.Expedientes.AnyAsync(x => x.IndiceDocumentoId == d.Id, ct)) return "Es el índice de un expediente.";
        if (await db.Documentos.AnyAsync(x => x.RespondeAId == d.Id, ct)) return "Tiene respuestas registradas.";
        if (await db.Distribuciones.AnyAsync(x => x.DocumentoId == d.Id, ct)) return "Ya se distribuyó o se envió a otras personas o unidades.";
        if (await db.SolicitudesDocumentos.AnyAsync(x => x.DocumentoId == d.Id, ct)) return "Está vinculado a una solicitud de información.";
        // Procesos en curso: quien firma, aprueba o edita fallaría si el documento desaparece a medio camino.
        if (await db.FlujosInstancias.AnyAsync(x => x.DocumentoId == d.Id && x.Estado == EstadoInstancia.EnCurso, ct))
            return "Tiene un flujo de aprobación en curso: cancélelo primero.";
        if (await db.SobresFirma.AnyAsync(x => x.DocumentoId == d.Id && x.Estado == EstadoSobreFirma.EnCurso, ct)
            || await db.InvitacionesFirma.AnyAsync(x => x.DocumentoId == d.Id && x.Estado == EstadoInvitacionFirma.Pendiente, ct)
            || await db.FirmasRubrica.AnyAsync(x => x.DocumentoId == d.Id && x.Estado == EstadoFirmaRubrica.Pendiente, ct)
            || await db.SesionesFirma.AnyAsync(x => x.DocumentoId == d.Id && (x.Estado == EstadoSesionFirma.Pendiente || x.Estado == EstadoSesionFirma.Preparada), ct))
            return "Tiene una firma en curso: cancélela primero.";
        if (await db.SesionesEdicion.AnyAsync(x => x.DocumentoId == d.Id && x.Estado == Sgdi.Infraestructura.Edicion.EstadoEdicion.Abierta, ct))
            return "Alguien lo está editando en línea en este momento.";
        return null;
    }
}

/// <summary>
/// Borrado de documentos con dos papeleras. El borrado manda el documento a la papelera, donde quien lo borró lo restaura durante
/// <c>papelera.dias</c>. Si lo elimina de ahí, o si vence el plazo, pasa a la segunda papelera, que solo ve la administración:
/// lo recupera o lo elimina definitivamente (se destruye el archivo; la ficha queda como constancia en la bitácora).
/// </summary>
public static class BorradoDocumentos
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var d = app.MapGroup("/api/documentos").WithTags("Documentos").RequireAuthorization();
        d.MapGet("/{id:guid}/borrable", Borrable).RequierePermiso(Permisos.DocumentosBorrar);
        d.MapPost("/{id:guid}/borrar", Borrar).RequierePermiso(Permisos.DocumentosBorrar);

        var p = app.MapGroup("/api/papelera").WithTags("Papelera").RequireAuthorization();
        p.MapPost("/borrados/{id:guid}/restaurar", Restaurar).RequierePermiso(Permisos.DocumentosBorrar);
        p.MapPost("/borrados/{id:guid}/eliminar", ASegunda).RequierePermiso(Permisos.DocumentosBorrar);
        p.MapGet("/administracion", ListarSegunda).RequierePermiso(Permisos.PapeleraAdministrar);
        p.MapPost("/administracion/{id:guid}/recuperar", Recuperar).RequierePermiso(Permisos.PapeleraAdministrar);
        p.MapPost("/administracion/{id:guid}/eliminar", EliminarDefinitivo).RequierePermiso(Permisos.PapeleraAdministrar);
    }

    /// <summary>¿Puede esta persona borrar este documento? Quien lo registró (con Editar) o quien lo administra.</summary>
    private static async Task<(Documento? Doc, IResult? Error)> CargarParaBorrarAsync(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos, sol).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (doc is null) return (null, await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct));
        var nivel = await acceso.NivelDocumentoAsync(sol.SinPrestamos(), id, ct);
        var requerido = doc.CreadoPor == sol.UsuarioId ? NivelPermiso.Editar : NivelPermiso.Administrar;
        if (nivel < requerido) return (null, await Documentos.NivelInsuficienteAsync(bitacora, "Documento", id, nivel, requerido, ct));
        return (doc, null);
    }

    private static async Task<IResult> Borrable(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (doc is null) return Respuestas.NoEncontrado("El documento");
        var nivel = await acceso.NivelDocumentoAsync(sol.SinPrestamos(), id, ct);
        if (nivel < (doc.CreadoPor == sol.UsuarioId ? NivelPermiso.Editar : NivelPermiso.Administrar))
            return Results.Ok(new Borrabilidad(false, "Solo lo borra quien lo registró o quien administra el documento."));
        var motivo = await ReglasBorrado.MotivoNoBorrableAsync(db, doc, ct);
        return Results.Ok(new Borrabilidad(motivo is null, motivo));
    }

    private static async Task<IResult> Borrar(Guid id, SolicitudBorrar s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        var (doc, error) = await CargarParaBorrarAsync(id, http, db, acceso, bitacora, ct);
        if (doc is null) return error!;
        if (await ReglasBorrado.MotivoNoBorrableAsync(db, doc, ct) is { } motivo) return Respuestas.Error($"No se puede borrar: {motivo}", 409);
        doc.EnPapelera = UbicacionPapelera.Papelera;
        doc.BorradoEn = reloj.GetUtcNow();
        doc.BorradoPorId = http.User.IdObligatorio();
        doc.MotivoBorrado = string.IsNullOrWhiteSpace(s.Motivo) ? null : s.Motivo.Trim();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.borrado", Severidad: SeveridadEvento.Media,
            Descripcion: $"Envió a la papelera {doc.Codigo}{(doc.MotivoBorrado is null ? "" : $": {doc.MotivoBorrado}")}.", EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>Documentos de la primera papelera que la persona puede ver: los que borró ella (o todos los visibles, si administra accesos).</summary>
    internal static async Task<List<DocumentoBorrado>> PrimeraPapeleraAsync(SgdiDbContext db, Solicitante sol, DateTimeOffset desde, int dias, CancellationToken ct)
    {
        var todos = sol.Permisos.Contains(Permisos.AccesosGestionarTodos);
        var filas = await ControlAccesoDocumentos.Filtrar(db.Documentos.IgnoreQueryFilters().AsNoTracking(), sol)
            .Where(d => d.EnPapelera == UbicacionPapelera.Papelera && d.BorradoEn != null && d.BorradoEn > desde && (todos || d.BorradoPorId == sol.UsuarioId))
            .OrderByDescending(d => d.BorradoEn).Take(200)
            .Select(d => new { d.Id, d.Codigo, d.Titulo, d.NivelAcceso, d.MotivoBorrado, d.BorradoPorId, BorradoEn = d.BorradoEn!.Value }).ToListAsync(ct);
        var nombres = await NombresAsync(db, filas.Select(f => f.BorradoPorId), ct);
        return filas.Select(f => new DocumentoBorrado(f.Id, f.Codigo, Oculto(f.NivelAcceso) ? null : f.Titulo, f.MotivoBorrado,
            f.BorradoPorId is { } p ? nombres.GetValueOrDefault(p) : null, f.BorradoEn, f.BorradoEn.AddDays(dias))).ToList();
    }

    private static bool Oculto(string nivel) => nivel is NivelesAcceso.Confidencial or NivelesAcceso.Restringido;

    private static async Task<Dictionary<Guid, string>> NombresAsync(SgdiDbContext db, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var lista = ids.OfType<Guid>().Distinct().ToList();
        return await db.Usuarios.AsNoTracking().Where(u => lista.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
    }

    /// <summary>Documento de la primera papelera, vigente y visible para la persona (lo borró ella o administra accesos).</summary>
    private static async Task<(Documento? Doc, IResult? Error)> DePrimeraAsync(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos.IgnoreQueryFilters(), sol).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (doc is null || doc.EnPapelera != UbicacionPapelera.Papelera) return (null, Respuestas.NoEncontrado("El documento en la papelera"));
        if (doc.BorradoPorId != sol.UsuarioId && !sol.Permisos.Contains(Permisos.AccesosGestionarTodos))
            return (null, Respuestas.Error("Solo quien lo borró puede restaurarlo desde la papelera.", 403));
        var dias = await parametros.EnteroAsync(ClavesParametro.PapeleraDias, 30, ct);
        if (doc.BorradoEn is not { } en || en.AddDays(Math.Max(dias, 0)) <= reloj.GetUtcNow())
            return (null, Respuestas.Error("Ya pasó el plazo de la papelera: el documento está en la papelera de la administración.", 409));
        return (doc, null);
    }

    private static async Task<IResult> Restaurar(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IServicioParametros parametros,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var (doc, error) = await DePrimeraAsync(id, http, db, acceso, parametros, reloj, ct);
        if (doc is null) return error!;
        Sacar(doc);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.restaurado_papelera", Severidad: SeveridadEvento.Media,
            Descripcion: $"Restauró {doc.Codigo} desde la papelera.", EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ASegunda(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IServicioParametros parametros,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var (doc, error) = await DePrimeraAsync(id, http, db, acceso, parametros, reloj, ct);
        if (doc is null) return error!;
        doc.EnPapelera = UbicacionPapelera.Administracion;
        doc.SegundaPapeleraEn = reloj.GetUtcNow();
        doc.SegundaPapeleraPorId = http.User.IdObligatorio();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.segunda_papelera", Severidad: SeveridadEvento.Alta,
            Descripcion: $"Eliminó {doc.Codigo} de la papelera: pasa a la papelera de la administración.", EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>Segunda papelera: lo eliminado de la papelera y lo que venció en ella.</summary>
    private static async Task<IResult> ListarSegunda(SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var dias = Math.Max(await parametros.EnteroAsync(ClavesParametro.PapeleraDias, 30, ct), 0);
        var desde = reloj.GetUtcNow().AddDays(-dias);
        var filas = await db.Documentos.IgnoreQueryFilters().AsNoTracking()
            .Where(d => d.EnPapelera == UbicacionPapelera.Administracion || (d.EnPapelera == UbicacionPapelera.Papelera && d.BorradoEn <= desde))
            .OrderByDescending(d => d.SegundaPapeleraEn ?? d.BorradoEn).Take(500)
            .Select(d => new { d.Id, d.Codigo, d.Titulo, d.NivelAcceso, d.TipoDocumental, d.MotivoBorrado, d.BorradoPorId, d.BorradoEn, d.SegundaPapeleraPorId, d.SegundaPapeleraEn, d.EnPapelera })
            .ToListAsync(ct);
        var nombres = await NombresAsync(db, filas.Select(f => f.BorradoPorId).Concat(filas.Select(f => f.SegundaPapeleraPorId)), ct);
        // La administración no ve el contenido restringido: de esos documentos solo ve el código.
        return Results.Ok(filas.Select(f => new DocumentoSegundaPapelera(f.Id, f.Codigo, Oculto(f.NivelAcceso) ? null : f.Titulo, f.TipoDocumental, f.MotivoBorrado,
            f.BorradoPorId is { } b ? nombres.GetValueOrDefault(b) : null, f.BorradoEn ?? DateTimeOffset.MinValue,
            f.SegundaPapeleraPorId is { } e ? nombres.GetValueOrDefault(e) : null, f.SegundaPapeleraEn, f.EnPapelera == UbicacionPapelera.Papelera)));
    }

    private static async Task<(Documento? Doc, IResult? Error)> DeSegundaAsync(Guid id, SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var doc = await db.Documentos.IgnoreQueryFilters().FirstOrDefaultAsync(d => d.Id == id, ct);
        var dias = Math.Max(await parametros.EnteroAsync(ClavesParametro.PapeleraDias, 30, ct), 0);
        var enSegunda = doc is not null && (doc.EnPapelera == UbicacionPapelera.Administracion
            || (doc.EnPapelera == UbicacionPapelera.Papelera && doc.BorradoEn is { } en && en.AddDays(dias) <= reloj.GetUtcNow()));
        return enSegunda ? (doc, null) : (null, Respuestas.NoEncontrado("El documento en la papelera de la administración"));
    }

    private static async Task<IResult> Recuperar(Guid id, HttpContext http, SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj,
        CancellationToken ct)
    {
        var (doc, error) = await DeSegundaAsync(id, db, parametros, reloj, ct);
        if (doc is null) return error!;
        Sacar(doc);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.recuperado_administracion", Severidad: SeveridadEvento.Alta,
            Descripcion: $"Recuperó {doc.Codigo} desde la papelera de la administración.", EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>Eliminación definitiva: se destruyen las versiones (archivo y copias) y el texto indexado; la ficha queda como constancia.</summary>
    private static async Task<IResult> EliminarDefinitivo(Guid id, SolicitudEliminarDefinitivo s, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento,
        IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var (doc, error) = await DeSegundaAsync(id, db, parametros, reloj, ct);
        if (doc is null) return error!;
        // Se vuelve a comprobar: entre el borrado y hoy pudo caer un bloqueo legal sobre el expediente.
        if (await CongelamientosApi.DocumentoRetenidoAsync(db, doc, ct))
            return Respuestas.Error("El documento quedó retenido por un bloqueo o congelamiento legal: no se puede eliminar mientras esté vigente.", 409);
        var avisos = new List<string>();
        var versiones = await db.Versiones.Where(v => v.DocumentoId == id && v.DestruidaEn == null).ToListAsync(ct);
        foreach (var v in versiones)
            if (await almacenamiento.DestruirAsync(v, ct) is { } aviso) avisos.Add($"v{v.Numero}: {aviso}");
        db.Contenidos.RemoveRange(await db.Contenidos.Where(c => c.DocumentoId == id).ToListAsync(ct));
        db.FragmentosSemanticos.RemoveRange(await db.FragmentosSemanticos.Where(f => f.EntidadTipo == FragmentoSemantico.Documento && f.EntidadId == id).ToListAsync(ct));
        doc.EnPapelera = UbicacionPapelera.Eliminado;
        doc.Estado = EstadoDocumento.Eliminado;
        doc.EliminadoDefinitivoEn = reloj.GetUtcNow();
        doc.EliminadoDefinitivoPorId = http.User.IdObligatorio();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.eliminado_definitivo", Severidad: SeveridadEvento.Critica,
            Descripcion: $"Eliminó definitivamente {doc.Codigo} ({versiones.Count} versión(es) destruida(s)). Motivo: {s.Motivo.Trim()}" +
                (avisos.Count > 0 ? $" Avisos: {string.Join("; ", avisos)}" : ""),
            EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
        return Results.Ok(new { destruidas = versiones.Count, avisos });
    }

    private static void Sacar(Documento doc)
    {
        doc.EnPapelera = UbicacionPapelera.Ninguna;
        doc.BorradoEn = null; doc.BorradoPorId = null; doc.MotivoBorrado = null;
        doc.SegundaPapeleraEn = null; doc.SegundaPapeleraPorId = null;
    }
}
