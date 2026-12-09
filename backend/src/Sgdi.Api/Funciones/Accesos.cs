using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public enum TipoSujeto { Usuario, Unidad, Rol }

public sealed record AccesoDto(Guid Id, TipoSujeto SujetoTipo, Guid SujetoId, string Sujeto, string? Detalle, NivelPermiso Nivel, bool Negado, DateTimeOffset? VenceEn,
    bool Vencido, string? Motivo, string? OtorgadoPor, DateTimeOffset CreadoEn, bool Heredado);
public sealed record ReglaBase(string Quien, NivelPermiso Nivel, string Explicacion);
public sealed record AccesosDto(NivelPermiso MiNivel, bool PuedeAdministrar, bool? HeredaPermisos, string? Expediente, IReadOnlyList<ReglaBase> Reglas, IReadOnlyList<AccesoDto> Entradas);
public sealed record SolicitudAcceso(TipoSujeto SujetoTipo, Guid SujetoId, NivelPermiso Nivel, bool Negado, DateTimeOffset? VenceEn, [MaxLength(500)] string? Motivo);
public sealed record SolicitudHerencia(bool Hereda);
public sealed record SujetoOpcion(TipoSujeto Tipo, Guid Id, string Nombre, string? Detalle);

/// <summary>
/// Permisos por documento y por expediente: quién tiene acceso (reglas por atributos y entradas explícitas), compartir con una
/// persona, unidad o rol, negar el acceso, revocar y decidir si un documento hereda los permisos de su expediente.
/// Ver la lista exige nivel Editar; modificarla, Administrar. Nadie otorga más de lo que tiene.
/// </summary>
public static class Accesos
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var d = app.MapGroup("/api/documentos/{id:guid}").WithTags("Accesos");
        d.MapGet("/accesos", (Guid id, HttpContext h, SgdiDbContext db, ControlAccesoDocumentos a, IRegistroBitacora b, CancellationToken ct) => Listar("Documento", id, h, db, a, b, ct))
            .RequierePermiso(Permisos.DocumentosVer);
        d.MapPost("/accesos", (Guid id, SolicitudAcceso s, HttpContext h, SgdiDbContext db, ControlAccesoDocumentos a, ServicioPermisos p, ServicioNotificaciones n, IRegistroBitacora b, CancellationToken ct)
            => Otorgar("Documento", id, s, h, db, a, p, n, b, ct)).RequierePermiso(Permisos.DocumentosVer);
        d.MapDelete("/accesos/{accesoId:guid}", (Guid id, Guid accesoId, HttpContext h, SgdiDbContext db, ControlAccesoDocumentos a, IRegistroBitacora b, CancellationToken ct)
            => Revocar("Documento", id, accesoId, h, db, a, b, ct)).RequierePermiso(Permisos.DocumentosVer);
        d.MapPut("/herencia", Herencia).RequierePermiso(Permisos.DocumentosVer);

        var e = app.MapGroup("/api/expedientes/{id:guid}").WithTags("Accesos");
        e.MapGet("/accesos", (Guid id, HttpContext h, SgdiDbContext db, ControlAccesoDocumentos a, IRegistroBitacora b, CancellationToken ct) => Listar("Expediente", id, h, db, a, b, ct))
            .RequierePermiso(Permisos.ExpedientesVer);
        e.MapPost("/accesos", (Guid id, SolicitudAcceso s, HttpContext h, SgdiDbContext db, ControlAccesoDocumentos a, ServicioPermisos p, ServicioNotificaciones n, IRegistroBitacora b, CancellationToken ct)
            => Otorgar("Expediente", id, s, h, db, a, p, n, b, ct)).RequierePermiso(Permisos.ExpedientesVer);
        e.MapDelete("/accesos/{accesoId:guid}", (Guid id, Guid accesoId, HttpContext h, SgdiDbContext db, ControlAccesoDocumentos a, IRegistroBitacora b, CancellationToken ct)
            => Revocar("Expediente", id, accesoId, h, db, a, b, ct)).RequierePermiso(Permisos.ExpedientesVer);

        app.MapGet("/api/accesos/sujetos", Sujetos).WithTags("Accesos").RequiereAlgunPermiso(Permisos.DocumentosVer, Permisos.RolesGestionar);
    }

    private static Task<NivelPermiso> NivelAsync(string tipo, Guid id, Solicitante s, ControlAccesoDocumentos a, CancellationToken ct)
        => tipo == "Documento" ? a.NivelDocumentoAsync(s.SinPrestamos(), id, ct) : a.NivelExpedienteAsync(s.SinPrestamos(), id, ct);

    private static string Etiqueta(NivelPermiso n) => n switch
    {
        NivelPermiso.Ver => "ver", NivelPermiso.Descargar => "ver y descargar", NivelPermiso.Editar => "editar", NivelPermiso.Administrar => "administrar", _ => "ningún acceso",
    };

    private static async Task<IResult> Listar(string tipo, Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var nivel = await NivelAsync(tipo, id, sol, acceso, ct);
        if (nivel == NivelPermiso.Ninguno) return await Documentos.NoVisibleAsync(bitacora, tipo, id, ct);
        if (nivel < NivelPermiso.Editar) return await Documentos.NivelInsuficienteAsync(bitacora, tipo, id, nivel, NivelPermiso.Editar, ct);

        Guid? expedienteId; bool? hereda; string nivelAcceso; Guid creador; Guid? responsable; Guid? unidad; string? expediente = null;
        if (tipo == "Documento")
        {
            var d = await db.Documentos.AsNoTracking().Where(x => x.Id == id)
                .Select(x => new { x.ExpedienteId, x.HeredaPermisos, x.NivelAcceso, x.CreadoPor, x.UnidadId, Exp = x.Expediente != null ? x.Expediente.Codigo : null }).FirstAsync(ct);
            (expedienteId, hereda, nivelAcceso, creador, responsable, unidad, expediente) = (d.ExpedienteId, d.HeredaPermisos, d.NivelAcceso, d.CreadoPor, null, d.UnidadId, d.Exp);
        }
        else
        {
            var x = await db.Expedientes.AsNoTracking().Where(e => e.Id == id).Select(e => new { e.NivelAcceso, e.CreadoPor, e.ResponsableId, e.UnidadId }).FirstAsync(ct);
            (expedienteId, hereda, nivelAcceso, creador, responsable, unidad) = (null, null, x.NivelAcceso, x.CreadoPor, x.ResponsableId, x.UnidadId);
        }

        var ahora = sol.Ahora;
        var entradas = await db.PermisosRecurso.AsNoTracking()
            .Where(p => tipo == "Documento" ? (p.DocumentoId == id || (hereda == true && expedienteId != null && p.ExpedienteId == expedienteId)) : p.ExpedienteId == id)
            .OrderBy(p => p.Negado ? 0 : 1).ThenByDescending(p => p.Nivel)
            .Select(p => new
            {
                p, Usuario = p.Usuario != null ? p.Usuario.NombreCompleto : null, Cargo = p.Usuario != null ? p.Usuario.Cargo : null,
                Unidad = p.Unidad != null ? p.Unidad.Nombre : null, Rol = p.Rol != null ? p.Rol.Nombre : null,
                Otorgo = db.Usuarios.Where(u => u.Id == p.OtorgadoPor).Select(u => u.NombreCompleto).FirstOrDefault(),
            }).ToListAsync(ct);

        var nombres = await db.Usuarios.AsNoTracking().Where(u => u.Id == creador || u.Id == responsable).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
        var nombreUnidad = unidad is null ? null : await db.Unidades.Where(u => u.Id == unidad).Select(u => u.Nombre).FirstOrDefaultAsync(ct);
        var reglas = new List<ReglaBase>
        {
            new(nombres.GetValueOrDefault(creador) ?? "Quien lo registró", NivelPermiso.Administrar, tipo == "Documento" ? "Lo registró." : "Lo abrió."),
        };
        if (responsable is { } r && r != creador) reglas.Add(new(nombres.GetValueOrDefault(r) ?? "Responsable", NivelPermiso.Administrar, "Responsable del expediente."));
        if (nombreUnidad is not null) reglas.Add(new(nombreUnidad, NivelPermiso.Editar, "Unidad dueña."));
        reglas.Add(nivelAcceso switch
        {
            NivelesAcceso.Publico or NivelesAcceso.Interno => new ReglaBase("Toda persona con permiso de ver documentos", NivelPermiso.Descargar, "Por su nivel de acceso."),
            NivelesAcceso.Confidencial => new ReglaBase("Quien tenga «ver confidenciales de otras unidades»", NivelPermiso.Descargar, "Confidencial: fuera de la unidad, solo con ese permiso, distribución o préstamo."),
            _ => new ReglaBase("Nadie más", NivelPermiso.Ninguno, "Restringido: además exige el permiso «ver restringidos»."),
        });
        reglas.Add(new("Destinatarios de distribuciones y préstamos digitales vigentes", NivelPermiso.Descargar, "Solo lectura."));

        var lista = entradas.Select(x => new AccesoDto(x.p.Id,
            x.p.UsuarioId is not null ? TipoSujeto.Usuario : x.p.UnidadId is not null ? TipoSujeto.Unidad : TipoSujeto.Rol,
            (x.p.UsuarioId ?? x.p.UnidadId ?? x.p.RolId)!.Value, x.Usuario ?? x.Unidad ?? x.Rol ?? "?",
            x.p.UsuarioId is not null ? x.Cargo : x.p.UnidadId is not null ? "Unidad" : "Rol", x.p.Nivel, x.p.Negado, x.p.VenceEn, x.p.VenceEn is { } v && v <= ahora,
            x.p.Motivo, x.Otorgo, x.p.CreadoEn, tipo == "Documento" && x.p.ExpedienteId is not null)).ToList();
        return Results.Ok(new AccesosDto(nivel, nivel == NivelPermiso.Administrar, hereda, expediente, reglas, lista));
    }

    private static async Task<IResult> Otorgar(string tipo, Guid id, SolicitudAcceso s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ServicioPermisos permisos, ServicioNotificaciones avisos, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var nivel = await NivelAsync(tipo, id, sol, acceso, ct);
        if (nivel == NivelPermiso.Ninguno) return await Documentos.NoVisibleAsync(bitacora, tipo, id, ct);
        if (nivel < NivelPermiso.Administrar) return await Documentos.NivelInsuficienteAsync(bitacora, tipo, id, nivel, NivelPermiso.Administrar, ct);
        if (!s.Negado && s.Nivel is NivelPermiso.Ninguno or > NivelPermiso.Administrar) return Respuestas.Validacion("nivel", "Nivel no válido.");
        if (s.VenceEn is { } v && v <= sol.Ahora) return Respuestas.Validacion("venceEn", "El vencimiento debe ser futuro.");

        // Datos del recurso para las reglas de protección.
        string codigo, nivelAcceso; Guid creador; Guid? responsable = null; Guid? unidadRecurso;
        if (tipo == "Documento")
        {
            var d = await db.Documentos.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Codigo, x.NivelAcceso, x.CreadoPor, x.UnidadId }).FirstAsync(ct);
            (codigo, nivelAcceso, creador, unidadRecurso) = (d.Codigo, d.NivelAcceso, d.CreadoPor, d.UnidadId);
        }
        else
        {
            var e = await db.Expedientes.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Codigo, x.NivelAcceso, x.CreadoPor, x.ResponsableId, x.UnidadId }).FirstAsync(ct);
            (codigo, nivelAcceso, creador, responsable, unidadRecurso) = (e.Codigo, e.NivelAcceso, e.CreadoPor, e.ResponsableId, e.UnidadId);
        }

        // El sujeto debe existir y estar activo.
        string nombreSujeto;
        List<Guid> afectados;
        switch (s.SujetoTipo)
        {
            case TipoSujeto.Usuario:
                var u = await db.Usuarios.AsNoTracking().Where(x => x.Id == s.SujetoId && x.Activo).Select(x => new { x.NombreCompleto }).FirstOrDefaultAsync(ct);
                if (u is null) return Respuestas.Validacion("sujetoId", "La persona no existe o está inactiva.");
                nombreSujeto = u.NombreCompleto; afectados = [s.SujetoId];
                if (s.Negado && (s.SujetoId == creador || s.SujetoId == responsable)) return Respuestas.Validacion("negado", "No se puede negar el acceso a quien registró o es responsable del recurso.");
                if (s.Negado && s.SujetoId == sol.UsuarioId) return Respuestas.Validacion("negado", "No puede negarse el acceso a sí mismo.");
                if (!s.Negado && nivelAcceso == NivelesAcceso.Restringido && !(await permisos.EstadoAsync(s.SujetoId, ct)).Permisos.Contains(Permisos.DocumentosRestringidos))
                    return Respuestas.Validacion("sujetoId", "Es restringido: esa persona no tiene el permiso «ver restringidos», así que el acceso no tendría efecto.");
                break;
            case TipoSujeto.Unidad:
                var un = await db.Unidades.AsNoTracking().Where(x => x.Id == s.SujetoId && x.Activa).Select(x => x.Nombre).FirstOrDefaultAsync(ct);
                if (un is null) return Respuestas.Validacion("sujetoId", "La unidad no existe o está inactiva.");
                nombreSujeto = un; afectados = await db.Usuarios.Where(x => x.UnidadId == s.SujetoId && x.Activo).Select(x => x.Id).ToListAsync(ct);
                if (s.Negado && (s.SujetoId == sol.UnidadId || s.SujetoId == unidadRecurso)) return Respuestas.Validacion("negado", "No se puede negar el acceso a su propia unidad ni a la unidad dueña.");
                break;
            default:
                var rol = await db.Roles.AsNoTracking().Where(x => x.Id == s.SujetoId && x.Activo).Select(x => x.Nombre).FirstOrDefaultAsync(ct);
                if (rol is null) return Respuestas.Validacion("sujetoId", "El rol no existe o está inactivo.");
                nombreSujeto = rol; afectados = [];
                if (s.Negado && sol.Roles.Contains(s.SujetoId)) return Respuestas.Validacion("negado", "No puede negar el acceso a un rol que usted tiene.");
                break;
        }

        // Una entrada por sujeto y recurso: si ya existe, se reemplaza.
        var existente = await db.PermisosRecurso.FirstOrDefaultAsync(p =>
            (tipo == "Documento" ? p.DocumentoId == id : p.ExpedienteId == id)
            && (s.SujetoTipo == TipoSujeto.Usuario ? p.UsuarioId == s.SujetoId : s.SujetoTipo == TipoSujeto.Unidad ? p.UnidadId == s.SujetoId : p.RolId == s.SujetoId), ct);
        var entrada = existente ?? new PermisoRecurso
        {
            DocumentoId = tipo == "Documento" ? id : null, ExpedienteId = tipo == "Expediente" ? id : null,
            UsuarioId = s.SujetoTipo == TipoSujeto.Usuario ? s.SujetoId : null, UnidadId = s.SujetoTipo == TipoSujeto.Unidad ? s.SujetoId : null,
            RolId = s.SujetoTipo == TipoSujeto.Rol ? s.SujetoId : null,
        };
        entrada.Nivel = s.Negado ? NivelPermiso.Ninguno : s.Nivel;
        entrada.Negado = s.Negado; entrada.VenceEn = s.VenceEn; entrada.Motivo = s.Motivo?.Trim(); entrada.OtorgadoPor = sol.UsuarioId;
        if (existente is null) db.PermisosRecurso.Add(entrada);
        await db.SaveChangesAsync(ct);

        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, s.Negado ? "acceso.negado" : "acceso.otorgado",
            Severidad: s.Negado || s.Nivel == NivelPermiso.Administrar ? SeveridadEvento.Alta : SeveridadEvento.Media,
            Descripcion: s.Negado ? $"Acceso negado a {nombreSujeto} sobre {codigo}." : $"Acceso para {Etiqueta(s.Nivel)} {codigo} otorgado a {nombreSujeto}{(s.VenceEn is { } ve ? $" hasta {ve:yyyy-MM-dd}" : "")}.",
            EntidadTipo: tipo, EntidadId: id.ToString(), Detalle: new { sujeto = s.SujetoTipo.ToString(), s.SujetoId, nivel = entrada.Nivel.ToString(), s.Negado, s.VenceEn, s.Motivo }), ct);
        if (!s.Negado && afectados.Count > 0)
        {
            var etiqueta = nivelAcceso is NivelesAcceso.Confidencial or NivelesAcceso.Restringido ? codigo : await TituloAsync(db, tipo, id, codigo, ct);
            await avisos.AUsuariosAsync(afectados, new Aviso("acceso.compartido", $"Le compartieron {etiqueta}", $"Ahora puede {Etiqueta(s.Nivel)}.",
                tipo == "Documento" ? $"/documentos/{id}" : $"/expedientes/{id}"), sol.UsuarioId, ct);
        }
        return Results.Ok(new { entrada.Id });
    }

    private static async Task<string> TituloAsync(SgdiDbContext db, string tipo, Guid id, string codigo, CancellationToken ct)
    {
        var titulo = tipo == "Documento"
            ? await db.Documentos.Where(x => x.Id == id).Select(x => x.Titulo).FirstAsync(ct)
            : await db.Expedientes.Where(x => x.Id == id).Select(x => x.Titulo).FirstAsync(ct);
        return $"{codigo} «{titulo}»";
    }

    private static async Task<IResult> Revocar(string tipo, Guid id, Guid accesoId, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var nivel = await NivelAsync(tipo, id, sol, acceso, ct);
        if (nivel == NivelPermiso.Ninguno) return await Documentos.NoVisibleAsync(bitacora, tipo, id, ct);
        if (nivel < NivelPermiso.Administrar) return await Documentos.NivelInsuficienteAsync(bitacora, tipo, id, nivel, NivelPermiso.Administrar, ct);
        var p = await db.PermisosRecurso.FirstOrDefaultAsync(x => x.Id == accesoId && (tipo == "Documento" ? x.DocumentoId == id : x.ExpedienteId == id), ct);
        if (p is null) return Respuestas.NoEncontrado("El acceso");
        db.PermisosRecurso.Remove(p);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "acceso.revocado", Severidad: SeveridadEvento.Media,
            Descripcion: $"Se quitó {(p.Negado ? "una negación" : $"el acceso para {Etiqueta(p.Nivel)}")} sobre el {tipo.ToLowerInvariant()}.", EntidadTipo: tipo, EntidadId: id.ToString(),
            Detalle: new { p.UsuarioId, p.UnidadId, p.RolId, nivel = p.Nivel.ToString(), p.Negado }), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Herencia(Guid id, SolicitudHerencia s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var nivel = await acceso.NivelDocumentoAsync(sol.SinPrestamos(), id, ct);
        if (nivel == NivelPermiso.Ninguno) return await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct);
        if (nivel < NivelPermiso.Administrar) return await Documentos.NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Administrar, ct);
        var d = await db.Documentos.FirstAsync(x => x.Id == id, ct);
        if (d.ExpedienteId is null) return Respuestas.Error("El documento no pertenece a un expediente.", 409);
        d.HeredaPermisos = s.Hereda;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "acceso.herencia", Severidad: SeveridadEvento.Media,
            Descripcion: $"{d.Codigo} {(s.Hereda ? "vuelve a heredar" : "deja de heredar")} los permisos de su expediente.", EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>Personas, unidades y roles activos para elegir a quién compartir.</summary>
    private static async Task<IResult> Sujetos(SgdiDbContext db, CancellationToken ct, string? texto = null)
    {
        var t = (texto ?? "").Trim();
        var patron = $"%{t}%";
        var npg = db.Database.IsNpgsql();
        var usuarios = await db.Usuarios.AsNoTracking().Where(u => u.Activo && (t == "" || (npg ? EF.Functions.ILike(u.NombreCompleto, patron) || EF.Functions.ILike(u.Correo, patron) : u.NombreCompleto.Contains(t))))
            .OrderBy(u => u.NombreCompleto).Take(15).Select(u => new SujetoOpcion(TipoSujeto.Usuario, u.Id, u.NombreCompleto, u.Unidad != null ? u.Unidad.Nombre : u.Cargo)).ToListAsync(ct);
        var unidades = await db.Unidades.AsNoTracking().Where(u => u.Activa && (t == "" || (npg ? EF.Functions.ILike(u.Nombre, patron) : u.Nombre.Contains(t))))
            .OrderBy(u => u.Nombre).Take(10).Select(u => new SujetoOpcion(TipoSujeto.Unidad, u.Id, u.Nombre, "Unidad")).ToListAsync(ct);
        var roles = await db.Roles.AsNoTracking().Where(r => r.Activo && (t == "" || (npg ? EF.Functions.ILike(r.Nombre, patron) : r.Nombre.Contains(t))))
            .OrderBy(r => r.Nombre).Take(10).Select(r => new SujetoOpcion(TipoSujeto.Rol, r.Id, r.Nombre, "Rol")).ToListAsync(ct);
        return Results.Ok(usuarios.Concat(unidades).Concat(roles));
    }
}
