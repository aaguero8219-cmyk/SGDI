using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record ReglaAccesoTipoDto(Guid Id, TipoSujeto SujetoTipo, Guid SujetoId, string Sujeto, string? Detalle, string TipoDocumental, string TipoNombre,
    Guid? UnidadDocumentoId, string? UnidadDocumento, NivelPermiso Nivel, DateTimeOffset? VenceEn, bool Vencida, string? Motivo, string? OtorgadoPor,
    DateTimeOffset CreadoEn, int Documentos);
public sealed record SolicitudReglaAccesoTipo(TipoSujeto SujetoTipo, Guid SujetoId, [Required, MaxLength(60)] string TipoDocumental, Guid? UnidadDocumentoId,
    NivelPermiso Nivel, DateTimeOffset? VenceEn, [MaxLength(500)] string? Motivo);

/// <summary>
/// Accesos por tipo documental: dar a una persona, una unidad o un rol acceso a todos los documentos de un tipo
/// (de una unidad concreta o de todas), con nivel y vencimiento. Lo administra quien puede administrar cualquier acceso.
/// </summary>
public static class ReglasAccesoTipoApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/accesos/por-tipo").WithTags("Accesos").RequiereAlgunPermiso(Permisos.AccesosGestionarTodos, Permisos.RolesGestionar);
        g.MapGet("", Listar);
        g.MapPost("", Guardar);
        g.MapDelete("/{id:guid}", Quitar);
    }

    private static string Etiqueta(NivelPermiso n) => n switch
    {
        NivelPermiso.Ver => "ver", NivelPermiso.Descargar => "ver y descargar", NivelPermiso.Editar => "editar", NivelPermiso.Administrar => "administrar", _ => "ningún acceso",
    };

    private static async Task<IResult> Listar(SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var tipos = await db.Catalogos.AsNoTracking().Where(c => c.Catalogo == "tipo_documental").ToDictionaryAsync(c => c.Codigo, c => c.Nombre, ct);
        var filas = await db.ReglasAccesoTipo.AsNoTracking().OrderBy(r => r.TipoDocumental).ThenByDescending(r => r.CreadoEn)
            .Select(r => new
            {
                r, Usuario = r.Usuario != null ? r.Usuario.NombreCompleto : null, Cargo = r.Usuario != null ? r.Usuario.Cargo : null,
                Unidad = r.Unidad != null ? r.Unidad.Nombre : null, Rol = r.Rol != null ? r.Rol.Nombre : null,
                UnidadDoc = r.UnidadDocumento != null ? r.UnidadDocumento.Nombre : null,
                Otorgo = db.Usuarios.Where(u => u.Id == r.OtorgadoPor).Select(u => u.NombreCompleto).FirstOrDefault(),
                Documentos = db.Documentos.Count(d => d.TipoDocumental == r.TipoDocumental && (r.UnidadDocumentoId == null || d.UnidadId == r.UnidadDocumentoId)),
            }).ToListAsync(ct);
        return Results.Ok(filas.Select(x => new ReglaAccesoTipoDto(x.r.Id,
            x.r.UsuarioId is not null ? TipoSujeto.Usuario : x.r.UnidadId is not null ? TipoSujeto.Unidad : TipoSujeto.Rol,
            (x.r.UsuarioId ?? x.r.UnidadId ?? x.r.RolId)!.Value, x.Usuario ?? x.Unidad ?? x.Rol ?? "?",
            x.r.UsuarioId is not null ? x.Cargo : x.r.UnidadId is not null ? "Unidad" : "Rol",
            x.r.TipoDocumental, tipos.GetValueOrDefault(x.r.TipoDocumental) ?? x.r.TipoDocumental, x.r.UnidadDocumentoId, x.UnidadDoc,
            x.r.Nivel, x.r.VenceEn, x.r.VenceEn is { } v && v <= ahora, x.r.Motivo, x.Otorgo, x.r.CreadoEn, x.Documentos)));
    }

    private static async Task<IResult> Guardar(SolicitudReglaAccesoTipo s, HttpContext http, SgdiDbContext db, TimeProvider reloj,
        ServicioNotificaciones avisos, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        if (s.Nivel is NivelPermiso.Ninguno or > NivelPermiso.Administrar) return Respuestas.Validacion("nivel", "Nivel no válido.");
        if (s.VenceEn is { } v && v <= reloj.GetUtcNow()) return Respuestas.Validacion("venceEn", "El vencimiento debe ser futuro.");
        var tipo = (s.TipoDocumental ?? "").Trim();
        var nombreTipo = await db.Catalogos.AsNoTracking().Where(c => c.Catalogo == "tipo_documental" && c.Codigo == tipo).Select(c => c.Nombre).FirstOrDefaultAsync(ct);
        if (nombreTipo is null) return Respuestas.Validacion("tipoDocumental", "El tipo documental no existe.");
        string? nombreUnidadDoc = null;
        if (s.UnidadDocumentoId is { } ud)
        {
            nombreUnidadDoc = await db.Unidades.AsNoTracking().Where(u => u.Id == ud).Select(u => u.Nombre).FirstOrDefaultAsync(ct);
            if (nombreUnidadDoc is null) return Respuestas.Validacion("unidadDocumentoId", "La unidad no existe.");
        }

        string nombreSujeto;
        List<Guid> afectados;
        switch (s.SujetoTipo)
        {
            case TipoSujeto.Usuario:
                var u = await db.Usuarios.AsNoTracking().Where(x => x.Id == s.SujetoId && x.Activo).Select(x => x.NombreCompleto).FirstOrDefaultAsync(ct);
                if (u is null) return Respuestas.Validacion("sujetoId", "La persona no existe o está inactiva.");
                nombreSujeto = u; afectados = [s.SujetoId];
                break;
            case TipoSujeto.Unidad:
                var un = await db.Unidades.AsNoTracking().Where(x => x.Id == s.SujetoId && x.Activa).Select(x => x.Nombre).FirstOrDefaultAsync(ct);
                if (un is null) return Respuestas.Validacion("sujetoId", "La unidad no existe o está inactiva.");
                nombreSujeto = un; afectados = await db.Usuarios.Where(x => x.UnidadId == s.SujetoId && x.Activo).Select(x => x.Id).ToListAsync(ct);
                break;
            default:
                var rol = await db.Roles.AsNoTracking().Where(x => x.Id == s.SujetoId && x.Activo).Select(x => x.Nombre).FirstOrDefaultAsync(ct);
                if (rol is null) return Respuestas.Validacion("sujetoId", "El rol no existe o está inactivo.");
                nombreSujeto = rol; afectados = [];
                break;
        }

        // Una regla por sujeto, tipo y unidad: si ya existe, se reemplaza.
        var existente = await db.ReglasAccesoTipo.FirstOrDefaultAsync(r => r.TipoDocumental == tipo && r.UnidadDocumentoId == s.UnidadDocumentoId
            && (s.SujetoTipo == TipoSujeto.Usuario ? r.UsuarioId == s.SujetoId : s.SujetoTipo == TipoSujeto.Unidad ? r.UnidadId == s.SujetoId : r.RolId == s.SujetoId), ct);
        var regla = existente ?? new ReglaAccesoTipo
        {
            TipoDocumental = tipo, UnidadDocumentoId = s.UnidadDocumentoId,
            UsuarioId = s.SujetoTipo == TipoSujeto.Usuario ? s.SujetoId : null, UnidadId = s.SujetoTipo == TipoSujeto.Unidad ? s.SujetoId : null,
            RolId = s.SujetoTipo == TipoSujeto.Rol ? s.SujetoId : null,
        };
        regla.Nivel = s.Nivel; regla.VenceEn = s.VenceEn; regla.Motivo = string.IsNullOrWhiteSpace(s.Motivo) ? null : s.Motivo.Trim(); regla.OtorgadoPor = yo;
        if (existente is null) db.ReglasAccesoTipo.Add(regla);
        await db.SaveChangesAsync(ct);

        var alcance = $"{nombreTipo} de {nombreUnidadDoc ?? "todas las unidades"}";
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "acceso.por_tipo.otorgado",
            Severidad: s.Nivel >= NivelPermiso.Editar ? SeveridadEvento.Alta : SeveridadEvento.Media,
            Descripcion: $"Acceso para {Etiqueta(s.Nivel)} los documentos «{alcance}» otorgado a {nombreSujeto}{(s.VenceEn is { } ve ? $" hasta {ve:yyyy-MM-dd}" : "")}.",
            EntidadTipo: "ReglaAccesoTipo", EntidadId: regla.Id.ToString(),
            Detalle: new { sujeto = s.SujetoTipo.ToString(), s.SujetoId, tipo, s.UnidadDocumentoId, nivel = s.Nivel.ToString(), s.VenceEn, s.Motivo }), ct);
        afectados.Remove(yo);
        if (afectados.Count > 0)
            await avisos.AUsuariosAsync(afectados, new Aviso("acceso.compartido", $"Nuevo acceso: {alcance}", $"Ahora puede {Etiqueta(s.Nivel)} esos documentos.", "/buscar"), yo, ct);
        return Results.Ok(new { regla.Id });
    }

    private static async Task<IResult> Quitar(Guid id, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var r = await db.ReglasAccesoTipo.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) return Respuestas.NoEncontrado("El acceso");
        db.ReglasAccesoTipo.Remove(r);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "acceso.por_tipo.quitado", Severidad: SeveridadEvento.Media,
            Descripcion: $"Se quitó el acceso para {Etiqueta(r.Nivel)} los documentos de tipo {r.TipoDocumental}.", EntidadTipo: "ReglaAccesoTipo", EntidadId: id.ToString(),
            Detalle: new { r.UsuarioId, r.UnidadId, r.RolId, r.TipoDocumental, r.UnidadDocumentoId, nivel = r.Nivel.ToString() }), ct);
        return Results.NoContent();
    }
}
