using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudClaveDocumento([MaxLength(254), EmailAddress] string? Correo);

/// <summary>
/// Clave de consulta de la correspondencia recibida: recepción la genera y se la entrega a quien presentó el documento
/// (impresa o por correo) para que consulte en el portal, sin cuenta, en qué unidad está y si ya se atendió.
/// </summary>
public static class ClaveConsultaDocumento
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/documentos/{id:guid}/clave-consulta").WithTags("Recepción y distribución").RequierePermiso(Permisos.RecepcionGestionar);
        g.MapGet("/", Estado);
        g.MapPost("/", Generar);
    }

    private static async Task<IResult> Estado(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var d = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(x => x.Id == id)
            .Select(x => new { x.CanalRecepcion, x.ClaveConsultaHuella, x.Estado }).FirstOrDefaultAsync(ct);
        if (d is null) return Respuestas.NoEncontrado("El documento");
        return Results.Ok(new { disponible = d.CanalRecepcion != null && d.Estado == EstadoDocumento.Registrado, conClave = d.ClaveConsultaHuella != null });
    }

    private static async Task<IResult> Generar(Guid id, SolicitudClaveDocumento s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        if (!await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).AnyAsync(x => x.Id == id, ct)) return Respuestas.NoEncontrado("El documento");
        var d = await db.Documentos.FirstAsync(x => x.Id == id, ct);
        if (d.CanalRecepcion is null) return Respuestas.Error("La clave de consulta es para correspondencia recibida.", 409);
        if (d.Estado != EstadoDocumento.Registrado) return Respuestas.Error("El documento no está vigente.", 409);
        var renovada = d.ClaveConsultaHuella is not null;
        var (clave, huella) = PortalCiudadanoApi.NuevaClaveDocumento(d.Id);
        d.ClaveConsultaHuella = huella;
        await db.SaveChangesAsync(ct);
        var codigo = d.NumeroOficial ?? d.Codigo;
        var enviada = !string.IsNullOrWhiteSpace(s.Correo) && await PortalCiudadanoApi.EnviarClaveDocumentoAsync(http, s.Correo.Trim(), d.Remitente, codigo, clave, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, renovada ? "documento.clave_renovada" : "documento.clave_generada",
            Descripcion: $"{(renovada ? "Renovación" : "Generación")} de la clave de consulta sin cuenta de {codigo}{(enviada ? ", enviada por correo" : "")}.",
            EntidadTipo: "Documento", EntidadId: d.Id.ToString()), ct);
        return Results.Ok(new { codigo, clave = PortalCiudadanoApi.Formato(clave), enviada, renovada });
    }
}
