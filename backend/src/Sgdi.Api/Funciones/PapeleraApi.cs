using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Produccion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record BorradorEnPapelera(Guid Id, string Titulo, string TipoDocumental, DateTimeOffset DescartadoEn, DateTimeOffset Vence);
public sealed record DocumentoEnPapelera(Guid Id, string Codigo, string? Titulo, string? Motivo, string? AnuladoPor, DateTimeOffset AnuladoEn, DateTimeOffset Vence);
public sealed record ContenidoPapelera(int Dias, IReadOnlyList<BorradorEnPapelera> Borradores, IReadOnlyList<DocumentoEnPapelera> Documentos,
    IReadOnlyList<DocumentoBorrado> Borrados, bool PuedeBorrar = false, bool AdministraSegunda = false);

/// <summary>
/// Papelera: lo anulado o descartado por error se restaura durante el plazo de <c>papelera.dias</c>. Un documento anulado
/// nunca se borra (queda archivado como anulado); pasado el plazo solo deja de poder restaurarse. Lo eliminado por
/// disposición documental no pasa por la papelera.
/// </summary>
public static class Papelera
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/papelera").WithTags("Papelera").RequireAuthorization();
        g.MapGet("", Listar);
        g.MapPost("/borradores/{id:guid}/restaurar", RestaurarBorrador).RequierePermiso(Permisos.DocumentosCrear);
        g.MapPost("/documentos/{id:guid}/restaurar", RestaurarDocumento).RequierePermiso(Permisos.DocumentosAnular);
    }

    private static async Task<IResult> Listar(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var dias = await parametros.EnteroAsync(ClavesParametro.PapeleraDias, 30, ct);
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var puedeBorrar = sol.Permisos.Contains(Permisos.DocumentosBorrar);
        var administra = sol.Permisos.Contains(Permisos.PapeleraAdministrar);
        if (dias <= 0) return Results.Ok(new ContenidoPapelera(0, [], [], [], puedeBorrar, administra));
        var desde = reloj.GetUtcNow().AddDays(-dias);
        var borradores = await db.Borradores.AsNoTracking()
            .Where(b => b.AutorId == sol.UsuarioId && b.Estado == EstadoBorrador.Descartado && b.DescartadoEn != null && b.DescartadoEn > desde)
            .OrderByDescending(b => b.DescartadoEn).Take(100)
            .Select(b => new BorradorEnPapelera(b.Id, b.Titulo, b.TipoDocumental, b.DescartadoEn!.Value, b.DescartadoEn.Value.AddDays(dias))).ToListAsync(ct);
        var documentos = new List<DocumentoEnPapelera>();
        if (sol.Permisos.Contains(Permisos.DocumentosAnular))
        {
            var filas = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol)
                .Where(d => d.Estado == EstadoDocumento.Anulado && d.AnuladoEn != null && d.AnuladoEn > desde)
                .OrderByDescending(d => d.AnuladoEn).Take(100)
                .Select(d => new { d.Id, d.Codigo, d.NumeroOficial, d.Titulo, d.NivelAcceso, d.MotivoAnulacion, d.AnuladoPorId, AnuladoEn = d.AnuladoEn!.Value }).ToListAsync(ct);
            var ids = filas.Where(f => f.AnuladoPorId != null).Select(f => f.AnuladoPorId!.Value).Distinct().ToList();
            var nombres = await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
            foreach (var f in filas)
            {
                // Solo lo que la persona podría volver a anular: nivel Administrar sobre el documento.
                if (await acceso.NivelDocumentoAsync(sol.SinPrestamos(), f.Id, ct) < NivelPermiso.Administrar) continue;
                documentos.Add(new DocumentoEnPapelera(f.Id, f.NumeroOficial ?? f.Codigo,
                    f.NivelAcceso is NivelesAcceso.Confidencial or NivelesAcceso.Restringido ? null : f.Titulo, f.MotivoAnulacion,
                    f.AnuladoPorId is { } p ? nombres.GetValueOrDefault(p) : null, f.AnuladoEn, f.AnuladoEn.AddDays(dias)));
            }
        }
        var borrados = puedeBorrar ? await BorradoDocumentos.PrimeraPapeleraAsync(db, sol, desde, dias, ct) : [];
        return Results.Ok(new ContenidoPapelera(dias, borradores, documentos, borrados, puedeBorrar, administra));
    }

    private static async Task<IResult> RestaurarBorrador(Guid id, HttpContext http, SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var b = await db.Borradores.FirstOrDefaultAsync(x => x.Id == id && x.AutorId == yo, ct);
        if (b is null) return Respuestas.NoEncontrado("El borrador");
        if (b.Estado != EstadoBorrador.Descartado) return Respuestas.Error("El borrador no está descartado.", 409);
        var dias = await parametros.EnteroAsync(ClavesParametro.PapeleraDias, 30, ct);
        if (dias <= 0 || b.DescartadoEn is not { } en || en.AddDays(dias) < reloj.GetUtcNow())
            return Respuestas.Error("Ya pasó el plazo para recuperar este borrador.", 409);
        // Vuelve como borrador en redacción: si estaba en revisión, la persona lo envía de nuevo.
        b.Estado = EstadoBorrador.Borrador;
        b.DescartadoEn = null;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "borrador.restaurado", Descripcion: $"Recuperó de la papelera el borrador «{b.Titulo}».",
            EntidadTipo: "Borrador", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> RestaurarDocumento(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IServicioParametros parametros,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos, sol).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (doc is null) return await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct);
        var nivel = await acceso.NivelDocumentoAsync(sol.SinPrestamos(), id, ct);
        if (nivel < NivelPermiso.Administrar) return await Documentos.NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Administrar, ct);
        if (doc.Estado != EstadoDocumento.Anulado) return Respuestas.Error("El documento no está anulado.", 409);
        var dias = await parametros.EnteroAsync(ClavesParametro.PapeleraDias, 30, ct);
        if (dias <= 0 || doc.AnuladoEn is not { } en || en.AddDays(dias) < reloj.GetUtcNow())
            return Respuestas.Error("Ya pasó el plazo para restaurar este documento: queda archivado como anulado.", 409);
        var motivo = doc.MotivoAnulacion;
        doc.Estado = EstadoDocumento.Registrado;
        doc.MotivoAnulacion = null;
        doc.AnuladoEn = null;
        doc.AnuladoPorId = null;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.restaurado", Severidad: SeveridadEvento.Alta,
            Descripcion: $"Restauró {doc.Codigo}, que estaba anulado ({motivo}).", EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }
}
