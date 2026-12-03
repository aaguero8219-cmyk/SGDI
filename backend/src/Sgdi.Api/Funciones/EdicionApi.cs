using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Edicion;

namespace Sgdi.Api.Funciones;

/// <summary>Edición en línea con Office para la web: abrir, guardar como versión nueva o descartar.</summary>
public static class EdicionApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/documentos/{id:guid}/edicion").WithTags("Documentos").RequierePermiso(Permisos.DocumentosCrear);
        g.MapGet("/", Estado);
        g.MapPost("/", Abrir);
        g.MapPost("/guardar", Guardar);
        g.MapPost("/descartar", Descartar);
    }

    private static async Task<IResult?> SinNivelAsync(Guid id, HttpContext http, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var nivel = await acceso.NivelDocumentoAsync(sol, id, ct);
        if (nivel == NivelPermiso.Ninguno) return await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct);
        return nivel < NivelPermiso.Editar ? await Documentos.NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Editar, ct) : null;
    }

    private static object Dto(SesionEdicion s, SgdiDbContext db) => new
    {
        s.Id, s.VersionBase, s.UrlEdicion, s.NombreArchivo, s.Estado, s.IniciadaEn, s.VersionResultado,
        iniciadaPor = db.Usuarios.Where(u => u.Id == s.IniciadaPor).Select(u => u.NombreCompleto).FirstOrDefault(),
    };

    private static async Task<IResult> Estado(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IProveedorEdicion proveedor, IRegistroBitacora bitacora,
        CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        if (!await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).AnyAsync(d => d.Id == id, ct)) return await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct);
        var s = await db.SesionesEdicion.AsNoTracking().FirstOrDefaultAsync(x => x.DocumentoId == id && x.Estado == EstadoEdicion.Abierta, ct);
        return Results.Ok(new { disponible = proveedor.Configurado, extensiones = ServicioEdicion.Extensiones, sesion = s is null ? null : Dto(s, db) });
    }

    private static async Task<IResult> Abrir(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioEdicion edicion, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (await SinNivelAsync(id, http, acceso, bitacora, ct) is { } error) return error;
        var r = await edicion.AbrirAsync(id, http.User.IdObligatorio(), ct);
        if (!r.Ok) return Respuestas.Error(r.Error!, r.Estado);
        if (r.Estado == 201)
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.edicion_abierta",
                Descripcion: $"Edición en Office para la web de la versión {r.Sesion!.VersionBase} (copia de trabajo en SharePoint).", EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
        return Results.Ok(Dto(r.Sesion!, db));
    }

    private static async Task<IResult> Guardar(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioEdicion edicion, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (await SinNivelAsync(id, http, acceso, bitacora, ct) is { } error) return error;
        var r = await edicion.GuardarAsync(id, http.User.IdObligatorio(), ct);
        if (!r.Ok) return Respuestas.Error(r.Error!, r.Estado);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, r.VersionNueva is null ? "documento.edicion_sin_cambios" : "documento.nueva_version",
            Descripcion: r.VersionNueva is { } n ? $"Versión {n} desde Office para la web." : "Edición en línea cerrada sin cambios.", EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
        return Results.Ok(new { versionNueva = r.VersionNueva });
    }

    private static async Task<IResult> Descartar(Guid id, HttpContext http, ControlAccesoDocumentos acceso, ServicioEdicion edicion, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (await SinNivelAsync(id, http, acceso, bitacora, ct) is { } error) return error;
        var r = await edicion.DescartarAsync(id, http.User.IdObligatorio(), ct);
        if (!r.Ok) return Respuestas.Error(r.Error!, r.Estado);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.edicion_descartada", Descripcion: "Edición en línea descartada.",
            EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }
}
