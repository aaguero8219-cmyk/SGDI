using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record DocumentoPublicoDto(Guid Id, string Codigo, string Titulo, string? TipoDocumental, DateOnly? Fecha, int? Folio, string Expediente,
    string TituloExpediente, string? NombreArchivo, long Tamano, string? TipoContenido);

/// <summary>
/// Documentos públicos del archivo histórico: los de acceso público y registrados de los expedientes de conservación permanente
/// publicados en el portal. Cualquiera los lista, busca, ve y descarga sin cuenta; cada consulta o descarga queda en la bitácora.
/// </summary>
public static class ArchivoPublicoApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var p = app.MapGroup("/api/publico/archivo").WithTags("Portal de consulta").AllowAnonymous().RequireRateLimiting("publico");
        p.MapGet("/documentos", Listar);
        p.MapGet("/documentos/{id:guid}/archivo", Archivo);
    }

    /// <summary>Lo que el archivo histórico publica: documento público y registrado, de un expediente histórico, público y con descripción publicada.</summary>
    internal static IQueryable<Documento> Publicos(SgdiDbContext db)
        => db.Documentos.AsNoTracking().Where(d => d.NivelAcceso == NivelesAcceso.Publico && d.Estado == EstadoDocumento.Registrado && d.ExpedienteId != null
            && d.Expediente!.Fase == FaseArchivo.Historico && d.Expediente.NivelAcceso == NivelesAcceso.Publico
            && db.Descripciones.Any(x => x.Nivel == NivelDescripcion.Expediente && x.EntidadId == d.ExpedienteId && x.Publicada));

    internal static IQueryable<DocumentoPublicoDto> Dto(IQueryable<Documento> q)
        => q.Select(d => new DocumentoPublicoDto(d.Id, d.Codigo, d.Titulo, d.TipoDocumental, d.FechaDocumento, d.Folio, d.Expediente!.Codigo, d.Expediente.Titulo,
            d.Versiones.Where(v => v.DestruidaEn == null).OrderByDescending(v => v.Numero).Select(v => v.NombreArchivo).FirstOrDefault(),
            d.Versiones.Where(v => v.DestruidaEn == null).OrderByDescending(v => v.Numero).Select(v => v.Tamano).FirstOrDefault(),
            d.Versiones.Where(v => v.DestruidaEn == null).OrderByDescending(v => v.Numero).Select(v => v.TipoContenido).FirstOrDefault()));

    private static async Task<bool> ActivoAsync(IServicioParametros parametros, CancellationToken ct) => await parametros.BooleanoAsync(ClavesParametro.PortalActivo, false, ct);

    /// <summary>Lista paginada (los más recientes primero), con búsqueda por título, código o tipo y filtro por expediente.</summary>
    private static async Task<IResult> Listar(SgdiDbContext db, IServicioParametros parametros, CancellationToken ct, string? q = null, string? expediente = null, int pagina = 1)
    {
        if (!await ActivoAsync(parametros, ct)) return Respuestas.Error("El portal de consulta no está disponible.", StatusCodes.Status404NotFound);
        var consulta = Publicos(db);
        if (!string.IsNullOrWhiteSpace(expediente)) consulta = consulta.Where(d => d.Expediente!.Codigo == expediente);
        var t = (q ?? "").Trim();
        if (t.Length >= 2)
        {
            var patron = $"%{t}%";
            consulta = db.Database.IsNpgsql()
                ? consulta.Where(d => EF.Functions.ILike(d.Titulo, patron) || EF.Functions.ILike(d.Codigo, patron) || EF.Functions.ILike(d.TipoDocumental ?? "", patron)
                    || EF.Functions.ILike(d.Asunto ?? "", patron) || EF.Functions.ILike(d.Expediente!.Titulo, patron))
                : consulta.Where(d => d.Titulo.Contains(t) || d.Codigo.Contains(t) || (d.TipoDocumental ?? "").Contains(t) || d.Expediente!.Titulo.Contains(t));
        }
        pagina = Math.Max(1, pagina);
        const int tamano = 20;
        var total = await consulta.CountAsync(ct);
        var lista = await Dto(consulta.OrderByDescending(d => d.FechaDocumento).ThenBy(d => d.Codigo).Skip((pagina - 1) * tamano).Take(tamano)).ToListAsync(ct);
        return Results.Ok(new { documentos = lista, total, pagina, paginas = (int)Math.Ceiling(total / (double)tamano) });
    }

    /// <summary>Ver en el navegador o descargar (<c>descargar=true</c>) la versión vigente, con verificación de integridad.</summary>
    private static async Task<IResult> Archivo(Guid id, HttpContext http, SgdiDbContext db, IServicioParametros parametros, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, CancellationToken ct, bool descargar = false)
    {
        if (!await ActivoAsync(parametros, ct)) return Respuestas.Error("El portal de consulta no está disponible.", StatusCodes.Status404NotFound);
        if (!await Publicos(db).AnyAsync(d => d.Id == id, ct)) return Respuestas.NoEncontrado("El documento");
        var v = await db.Versiones.AsNoTracking().Include(a => a.Documento).Where(a => a.DocumentoId == id && a.DestruidaEn == null)
            .OrderByDescending(a => a.Numero).FirstOrDefaultAsync(ct);
        if (v is null) return Respuestas.NoEncontrado("El archivo del documento");
        using var ms = new MemoryStream();
        var huella = await almacenamiento.LeerAsync(v, ms, ct);
        if (huella != v.HuellaSha256) return Respuestas.Error("El archivo no pasó la verificación de integridad. Intente más tarde.", 500);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, descargar ? "archivo_publico.descarga" : "archivo_publico.consulta",
            Descripcion: $"{(descargar ? "Descarga" : "Consulta")} pública de {v.Documento!.Codigo} v{v.Numero} en el archivo histórico.",
            EntidadTipo: "Documento", EntidadId: id.ToString(), Usuario: http.User.FindFirstValue("unique_name")), ct);
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.ContentDisposition = $"{(descargar ? "attachment" : "inline")}; filename*=UTF-8''{Uri.EscapeDataString(v.NombreArchivo)}";
        return Results.Bytes(ms.ToArray(), v.TipoContenido);
    }
}
