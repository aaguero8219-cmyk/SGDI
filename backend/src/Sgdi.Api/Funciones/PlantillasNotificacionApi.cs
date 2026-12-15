using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record PlantillaNotificacionDto(string Tipo, string Nombre, string Descripcion, string Categoria, string CategoriaNombre, string Color, bool CorreoObligatorio,
    string Titulo, string? Mensaje, string TituloPredeterminado, string MensajePredeterminado, bool Personalizada, DateTimeOffset? ModificadoEn, string? ModificadoPor,
    IReadOnlyList<VariablePlantilla> Variables);
public sealed record SolicitudPlantillaNotificacion(string? Titulo, string? Mensaje);
public sealed record VistaPreviaPlantilla(string Titulo, string? Mensaje, string Html);

/// <summary>
/// Plantillas de notificación: una por cada tipo de aviso que emite el sistema (campana y correo). Se personaliza el título y el
/// mensaje con variables; se puede volver a la predeterminada en cualquier momento.
/// </summary>
public static class PlantillasNotificacionApi
{
    /// <summary>Tipos que siempre salen por correo (seguridad y asignaciones con plazo).</summary>
    private static bool CorreoObligatorio(string tipo) => CatalogoAvisos.De(tipo).Obligatoria || tipo is "distribucion.asignada" or "distribucion.recordatorio";

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/plantillas-notificacion").WithTags("Notificaciones");
        g.MapGet("/", Listar).RequierePermiso(Permisos.ParametrosVer);
        g.MapPut("/{tipo}", Guardar).RequierePermiso(Permisos.ParametrosGestionar);
        g.MapDelete("/{tipo}", Restaurar).RequierePermiso(Permisos.ParametrosGestionar);
        g.MapPost("/{tipo}/vista-previa", VistaPrevia).RequierePermiso(Permisos.ParametrosVer);
    }

    private static async Task<IResult> Listar(SgdiDbContext db, CancellationToken ct)
    {
        var propias = await db.PlantillasNotificacion.AsNoTracking().ToDictionaryAsync(p => p.Tipo, ct);
        var ids = propias.Values.Where(p => p.ModificadoPor != null).Select(p => p.ModificadoPor!.Value).Distinct().ToList();
        var nombres = await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
        return Results.Ok(CatalogoPlantillas.Todas.Select(d =>
        {
            var c = CatalogoAvisos.De(d.Tipo);
            var p = propias.GetValueOrDefault(d.Tipo);
            return new PlantillaNotificacionDto(d.Tipo, d.Nombre, d.Descripcion, c.Codigo, c.Nombre, c.Color, CorreoObligatorio(d.Tipo),
                p?.Titulo ?? d.Titulo, p is null ? d.Mensaje : p.Mensaje, d.Titulo, d.Mensaje, p is not null, p?.ModificadoEn,
                p?.ModificadoPor is { } m ? nombres.GetValueOrDefault(m) : null, CatalogoPlantillas.VariablesDe(d));
        }).ToList());
    }

    /// <summary>Valida el texto: título obligatorio, longitudes y solo variables que el tipo admite.</summary>
    internal static Dictionary<string, string[]> Validar(DefinicionPlantilla d, string? titulo, string? mensaje)
    {
        var e = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(titulo)) e["titulo"] = ["El título es obligatorio."];
        else if (titulo.Length > CatalogoPlantillas.MaxTitulo) e["titulo"] = [$"El título no puede pasar de {CatalogoPlantillas.MaxTitulo} caracteres."];
        else if (CatalogoPlantillas.Desconocidas(d, titulo) is { Count: > 0 } x) e["titulo"] = [$"Variables que este aviso no tiene: {string.Join(", ", x.Select(v => "{" + v + "}"))}."];
        if (mensaje is { Length: > CatalogoPlantillas.MaxMensaje }) e["mensaje"] = [$"El mensaje no puede pasar de {CatalogoPlantillas.MaxMensaje} caracteres."];
        else if (mensaje is not null && CatalogoPlantillas.Desconocidas(d, mensaje) is { Count: > 0 } y) e["mensaje"] = [$"Variables que este aviso no tiene: {string.Join(", ", y.Select(v => "{" + v + "}"))}."];
        return e;
    }

    private static async Task<IResult> Guardar(string tipo, SolicitudPlantillaNotificacion s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (CatalogoPlantillas.De(tipo) is not { } d) return Respuestas.NoEncontrado("El tipo de aviso");
        var titulo = s.Titulo?.Trim();
        var mensaje = string.IsNullOrWhiteSpace(s.Mensaje) ? null : s.Mensaje.Trim();
        var errores = Validar(d, titulo, mensaje);
        if (errores.Count > 0) return Results.ValidationProblem(errores, title: "Hay datos por corregir.");
        var p = await db.PlantillasNotificacion.FirstOrDefaultAsync(x => x.Tipo == tipo, ct);
        if (p is null) db.PlantillasNotificacion.Add(p = new PlantillaNotificacion { Tipo = tipo, Titulo = titulo! });
        p.Titulo = titulo!; p.Mensaje = mensaje; p.ModificadoPor = http.User.IdObligatorio(); p.ModificadoEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "plantilla_notificacion.cambio",
            Descripcion: $"Se personalizó la plantilla del aviso «{d.Nombre}».", EntidadTipo: "PlantillaNotificacion", EntidadId: tipo, Detalle: new { titulo, mensaje }), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Restaurar(string tipo, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (CatalogoPlantillas.De(tipo) is not { } d) return Respuestas.NoEncontrado("El tipo de aviso");
        var p = await db.PlantillasNotificacion.FirstOrDefaultAsync(x => x.Tipo == tipo, ct);
        if (p is null) return Results.NoContent();
        db.PlantillasNotificacion.Remove(p);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "plantilla_notificacion.restauracion",
            Descripcion: $"Se restauró la plantilla predeterminada del aviso «{d.Nombre}».", EntidadTipo: "PlantillaNotificacion", EntidadId: tipo), ct);
        return Results.NoContent();
    }

    /// <summary>El aviso con valores de ejemplo, tal como se vería en la campana y en el correo.</summary>
    private static async Task<IResult> VistaPrevia(string tipo, SolicitudPlantillaNotificacion s, IServicioParametros parametros, CancellationToken ct)
    {
        if (CatalogoPlantillas.De(tipo) is not { } d) return Respuestas.NoEncontrado("El tipo de aviso");
        var errores = Validar(d, s.Titulo?.Trim(), string.IsNullOrWhiteSpace(s.Mensaje) ? null : s.Mensaje.Trim());
        if (errores.Count > 0) return Results.ValidationProblem(errores, title: "Hay datos por corregir.");
        var ej = CatalogoPlantillas.Ejemplo(d);
        var titulo = CatalogoPlantillas.Renderizar(s.Titulo!, ej);
        var mensaje = string.IsNullOrWhiteSpace(s.Mensaje) ? null : CatalogoPlantillas.Renderizar(s.Mensaje, ej);
        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa";
        var sistema = await parametros.TextoAsync(ClavesParametro.NombreSistema, ct) ?? "SGDI";
        var color = await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8";
        var url = await parametros.TextoAsync(ClavesParametro.UrlPublica, ct);
        var n = new Notificacion { Tipo = tipo, Titulo = titulo, Mensaje = mensaje, Enlace = "/bandeja" };
        var correo = PlantillaCorreo.Componer("persona@ejemplo", ej["destinatario"] ?? "Persona", empresa, sistema, color, url ?? "https://sgdi.ejemplo", n);
        return Results.Ok(new VistaPreviaPlantilla(titulo, mensaje, correo.Html));
    }
}
