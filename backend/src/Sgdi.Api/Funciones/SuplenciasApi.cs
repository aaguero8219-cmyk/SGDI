using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record SuplenciaDto(Guid Id, Guid TitularId, string Titular, string? UnidadTitular, Guid SuplenteId, string Suplente, DateOnly Desde, DateOnly Hasta,
    bool Jefatura, string Motivo, string Estado, string? CreadaPor, DateTimeOffset CreadaEn, DateTimeOffset? RevocadaEn, string? RevocadaPor, bool PuedeTerminar, bool Firma = false);
public sealed record SolicitudSuplencia(Guid? TitularId, Guid SuplenteId, DateOnly Desde, DateOnly Hasta, bool Jefatura, [Required, MaxLength(300)] string Motivo, bool Firma = false);
public sealed record PersonaSuplencia(Guid Id, string Nombre, string? Cargo, string? Unidad);
public sealed record ContextoSuplencias(bool Administra, bool TieneJefatura, string? Unidad, IReadOnlyList<SuplenciaActiva> Atiende);

/// <summary>
/// Suplencias: quien se ausenta (vacaciones, incapacidad, capacitación…) deja a otra persona atendiendo su bandeja durante el periodo,
/// y opcionalmente la jefatura de su unidad. La registra el titular o un administrador de usuarios; la puede terminar antes el
/// titular, el suplente o un administrador. Lo que hace el suplente queda a su nombre, «en suplencia de» el titular.
/// </summary>
public static class SuplenciasApi
{
    public const int MaxDias = 180;

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/suplencias").WithTags("Suplencias")
            .RequiereAlgunPermiso(Permisos.DocumentosVer, Permisos.UsuariosGestionar);
        g.MapGet("/", Listar);
        g.MapGet("/contexto", Contexto);
        g.MapGet("/personas", Personas);
        g.MapPost("/", Crear);
        g.MapPost("/{id:guid}/terminar", Terminar);
    }

    private static string EstadoDe(Delegacion d, DateOnly hoy)
        => d.RevocadaEn is not null ? "terminada" : d.Hasta < hoy ? "finalizada" : d.Desde > hoy ? "programada" : "vigente";

    private static async Task<bool> AdministraAsync(ServicioPermisos permisos, Guid usuario, CancellationToken ct)
        => (await permisos.EstadoAsync(usuario, ct)).Permisos.Contains(Permisos.UsuariosGestionar);

    /// <summary>alcance: mias (como titular o suplente) o todas (solo administración de usuarios). historial: incluye terminadas y finalizadas.</summary>
    private static async Task<IResult> Listar(HttpContext http, SgdiDbContext db, ServicioPermisos permisos, TimeProvider reloj, CancellationToken ct,
        string alcance = "mias", bool historial = false)
    {
        var yo = http.User.IdObligatorio();
        var admin = await AdministraAsync(permisos, yo, ct);
        if (alcance == "todas" && !admin) return Results.Forbid();
        var hoy = Suplencias.Dia(reloj.GetUtcNow());
        var q = db.Delegaciones.AsNoTracking();
        if (alcance != "todas") q = q.Where(d => d.TitularId == yo || d.SuplenteId == yo);
        if (!historial) q = q.Where(d => d.RevocadaEn == null && d.Hasta >= hoy);
        var lista = await q.OrderByDescending(d => d.RevocadaEn == null && d.Hasta >= hoy).ThenBy(d => d.Desde).Take(300)
            .Select(d => new
            {
                D = d, Titular = d.Titular!.NombreCompleto, Unidad = d.Titular.Unidad != null ? d.Titular.Unidad.Nombre : null, Suplente = d.Suplente!.NombreCompleto,
                CreadaPor = db.Usuarios.Where(u => u.Id == d.CreadaPor).Select(u => u.NombreCompleto).FirstOrDefault(),
                RevocadaPor = db.Usuarios.Where(u => u.Id == d.RevocadaPor).Select(u => u.NombreCompleto).FirstOrDefault(),
            }).ToListAsync(ct);
        return Results.Ok(lista.Select(x =>
        {
            var estado = EstadoDe(x.D, hoy);
            return new SuplenciaDto(x.D.Id, x.D.TitularId, x.Titular, x.Unidad, x.D.SuplenteId, x.Suplente, x.D.Desde, x.D.Hasta, x.D.Jefatura, x.D.Motivo, estado,
                x.CreadaPor, x.D.CreadaEn, x.D.RevocadaEn, x.RevocadaPor,
                estado is "vigente" or "programada" && (admin || x.D.TitularId == yo || x.D.SuplenteId == yo), x.D.Firma);
        }).ToList());
    }

    private static async Task<IResult> Contexto(HttpContext http, SgdiDbContext db, ServicioPermisos permisos, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var estado = await permisos.EstadoAsync(yo, ct);
        var u = await db.Usuarios.AsNoTracking().Where(x => x.Id == yo).Select(x => new { x.UnidadId, Unidad = x.Unidad != null ? x.Unidad.Nombre : null }).FirstAsync(ct);
        return Results.Ok(new ContextoSuplencias(estado.Permisos.Contains(Permisos.UsuariosGestionar),
            u.UnidadId != null && estado.Permisos.Contains(Permisos.DocumentosUnidad), u.Unidad,
            await Suplencias.ComoSuplenteAsync(db, permisos, yo, reloj.GetUtcNow(), ct)));
    }

    /// <summary>Personas activas para elegir suplente (o titular, si administra). Mínimo dos letras.</summary>
    private static async Task<IResult> Personas(SgdiDbContext db, CancellationToken ct, string? q = null)
    {
        var t = q?.Trim() ?? "";
        if (t.Length < 2) return Results.Ok(Array.Empty<PersonaSuplencia>());
        var patron = $"%{t.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
        var npg = db.Database.IsNpgsql();
        var lista = await db.Usuarios.AsNoTracking().Where(u => u.Activo && (npg
                ? EF.Functions.ILike(u.NombreCompleto, patron, "\\") || EF.Functions.ILike(u.NombreUsuario, patron, "\\")
                : u.NombreCompleto.ToLower().Contains(t.ToLower()) || u.NombreUsuario.ToLower().Contains(t.ToLower())))
            .OrderBy(u => u.NombreCompleto).Take(20)
            .Select(u => new PersonaSuplencia(u.Id, u.NombreCompleto, u.Cargo, u.Unidad != null ? u.Unidad.Nombre : null)).ToListAsync(ct);
        return Results.Ok(lista);
    }

    private static async Task<IResult> Crear(SolicitudSuplencia s, HttpContext http, SgdiDbContext db, ServicioPermisos permisos, IRegistroBitacora bitacora,
        ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var titularId = s.TitularId ?? yo;
        if (titularId != yo && !await AdministraAsync(permisos, yo, ct))
            return Respuestas.Error("Solo puede registrar sus propias suplencias.", StatusCodes.Status403Forbidden);
        var ahora = reloj.GetUtcNow();
        var hoy = Suplencias.Dia(ahora);
        var errores = new Dictionary<string, string[]>();
        var motivo = s.Motivo?.Trim() ?? "";
        if (motivo.Length < 3) errores["motivo"] = ["Indique el motivo de la ausencia (mínimo 3 caracteres)."];
        if (s.Desde < hoy) errores["desde"] = ["La suplencia no puede empezar antes de hoy."];
        if (s.Hasta < s.Desde) errores["hasta"] = ["El último día no puede ser anterior al primero."];
        else if (s.Hasta.DayNumber - s.Desde.DayNumber + 1 > MaxDias) errores["hasta"] = [$"Una suplencia no puede pasar de {MaxDias} días; registre otra al terminar."];
        if (s.Desde > hoy.AddYears(1)) errores["desde"] = ["La suplencia no puede empezar a más de un año."];
        var titular = await db.Usuarios.AsNoTracking().Where(u => u.Id == titularId && u.Activo)
            .Select(u => new { u.Id, u.NombreCompleto, u.UnidadId, Unidad = u.Unidad != null ? u.Unidad.Nombre : null }).FirstOrDefaultAsync(ct);
        if (titular is null) errores["titularId"] = ["Elija una persona activa como titular."];
        var suplente = await db.Usuarios.AsNoTracking().Where(u => u.Id == s.SuplenteId && u.Activo).Select(u => new { u.Id, u.NombreCompleto, u.UnidadId }).FirstOrDefaultAsync(ct);
        if (suplente is null) errores["suplenteId"] = ["Elija una persona activa como suplente."];
        else if (s.SuplenteId == titularId) errores["suplenteId"] = ["Una persona no puede suplirse a sí misma."];
        else if (!(await permisos.EstadoAsync(s.SuplenteId, ct)).Permisos.Contains(Permisos.DocumentosVer))
            errores["suplenteId"] = [$"{suplente.NombreCompleto} no tiene acceso a documentos: no podría atender la bandeja."];
        if (errores.Count > 0) return Results.ValidationProblem(errores, title: "Hay datos por corregir.");

        if (s.Jefatura && (titular!.UnidadId is null || !(await permisos.EstadoAsync(titularId, ct)).Permisos.Contains(Permisos.DocumentosUnidad)))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["jefatura"] = [$"{titular!.NombreCompleto} no tiene la jefatura de una unidad: no se puede delegar."] },
                title: "Hay datos por corregir.");
        if (s.Firma && !(await permisos.EstadoAsync(titularId, ct)).Permisos.Contains(Permisos.DocumentosFirmar))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["firma"] = [$"{titular!.NombreCompleto} no firma documentos: no hay firma que delegar."] },
                title: "Hay datos por corregir.");
        if (s.Firma && !(await permisos.EstadoAsync(s.SuplenteId, ct)).Permisos.Contains(Permisos.DocumentosFirmar))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["firma"] = [$"{suplente!.NombreCompleto} no tiene permiso para firmar documentos."] },
                title: "Hay datos por corregir.");
        // Sin traslapes: un titular tiene un solo suplente a la vez, y nadie suple mientras está ausente con suplencia propia.
        var activas = db.Delegaciones.AsNoTracking().Where(d => d.RevocadaEn == null && d.Desde <= s.Hasta && d.Hasta >= s.Desde);
        if (await activas.AnyAsync(d => d.TitularId == titularId, ct))
            return Respuestas.Error($"{titular!.NombreCompleto} ya tiene una suplencia en esas fechas. Termínela antes de registrar otra.", 409);
        if (await activas.AnyAsync(d => d.TitularId == s.SuplenteId, ct))
            return Respuestas.Error($"{suplente!.NombreCompleto} estará ausente con su propia suplencia en esas fechas.", 409);
        if (s.Jefatura && await activas.CountAsync(d => d.SuplenteId == s.SuplenteId && d.Jefatura, ct) >= Suplencias.MaxJefaturasSuplidas)
            return Respuestas.Error($"{suplente!.NombreCompleto} ya suple {Suplencias.MaxJefaturasSuplidas} jefaturas en esas fechas.", 409);
        if (await activas.AnyAsync(d => d.SuplenteId == titularId, ct))
            return Respuestas.Error($"{titular!.NombreCompleto} está suplendo a otra persona en esas fechas; termine primero esa suplencia.", 409);

        var d = new Delegacion
        {
            TitularId = titularId, SuplenteId = s.SuplenteId, Desde = s.Desde, Hasta = s.Hasta, Jefatura = s.Jefatura, Firma = s.Firma, Motivo = motivo, CreadaPor = yo, CreadaEn = ahora,
        };
        db.Delegaciones.Add(d);
        await db.SaveChangesAsync(ct);
        var registra = yo == titularId ? titular!.NombreCompleto : await db.Usuarios.AsNoTracking().Where(u => u.Id == yo).Select(u => u.NombreCompleto).FirstAsync(ct);
        var unidadJefatura = s.Jefatura ? titular!.Unidad : null;
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "suplencia.registrada", Severidad: SeveridadEvento.Media,
            Descripcion: $"Suplencia de {titular!.NombreCompleto} a cargo de {suplente!.NombreCompleto} del {s.Desde:dd/MM/yyyy} al {s.Hasta:dd/MM/yyyy}" +
                $"{(unidadJefatura is null ? "" : $", con la jefatura de {unidadJefatura}")}{(s.Firma ? ", con firma" : "")}.",
            EntidadTipo: "Usuario", EntidadId: titularId.ToString(), Detalle: new { delegacion = d.Id, suplente = s.SuplenteId, s.Desde, s.Hasta, s.Jefatura, s.Firma }), ct);
        await avisos.AUsuariosAsync([s.SuplenteId], AvisosSuplencia.Asignada(titular.NombreCompleto, s.Desde, s.Hasta, unidadJefatura, motivo, registra, s.Firma), yo, ct);
        if (titularId != yo)
            await avisos.AUsuariosAsync([titularId], AvisosSuplencia.Registrada(suplente.NombreCompleto, s.Desde, s.Hasta, unidadJefatura, registra, s.Firma), yo, ct);
        // Trámites asignados al titular en su unidad: la suplencia ya se los muestra al suplente, pero la jefatura puede preferir
        // reasignarlos (por ejemplo, en ausencias largas). Se ofrece solo a quien puede reasignar en esa unidad.
        var reasignables = 0;
        var puedeReasignar = false;
        var jefaturaAvisada = false;
        if (titular.UnidadId is { } ut)
        {
            var solYo = await http.RequestServices.GetRequiredService<ControlAccesoDocumentos>().SolicitanteAsync(yo, ct);
            puedeReasignar = (solYo.UnidadId == ut && solYo.Permisos.Contains(Permisos.DocumentosUnidad)) || solYo.UnidadesSuplidas.Contains(ut);
            reasignables = await db.Distribuciones.CountAsync(x => x.Asignacion && x.UsuarioDestinoId == titularId && x.UnidadDestinoId == ut
                && (x.Estado == EstadoDistribucion.Pendiente || x.Estado == EstadoDistribucion.Recibida), ct);
            // Si quien registra no puede reasignar (p. ej. administración funcional), se le sugiere a la jefatura de la unidad.
            if (reasignables > 0 && !puedeReasignar)
            {
                var jefaturas = new List<Guid>();
                foreach (var p in await db.Usuarios.AsNoTracking().Where(u => u.Activo && u.UnidadId == ut && u.Id != titularId).Select(u => u.Id).ToListAsync(ct))
                    if ((await permisos.EstadoAsync(p, ct)).Permisos.Contains(Permisos.DocumentosUnidad)) jefaturas.Add(p);
                jefaturaAvisada = jefaturas.Count > 0;
                if (jefaturaAvisada)
                    await avisos.AUsuariosAsync(jefaturas, AvisosSuplencia.Reasignar(titular.NombreCompleto, suplente!.NombreCompleto, s.Desde, s.Hasta, reasignables,
                        $"/reasignar?de={titularId}" + (titular.UnidadId == suplente.UnidadId ? $"&a={s.SuplenteId}&suplencia={d.Id}" : "")), yo, ct);
            }
            if (!puedeReasignar) reasignables = 0;
        }
        return Results.Ok(new { id = d.Id, reasignables, jefaturaAvisada, titularId, suplenteId = s.SuplenteId, mismaUnidad = titular.UnidadId != null && titular.UnidadId == suplente!.UnidadId,
            titular = titular.NombreCompleto, suplente = suplente!.NombreCompleto });
    }

    private static async Task<IResult> Terminar(Guid id, HttpContext http, SgdiDbContext db, ServicioPermisos permisos, IRegistroBitacora bitacora,
        ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var d = await db.Delegaciones.Include(x => x.Titular).Include(x => x.Suplente).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (d is null || (d.TitularId != yo && d.SuplenteId != yo && !await AdministraAsync(permisos, yo, ct))) return Respuestas.NoEncontrado("La suplencia");
        var ahora = reloj.GetUtcNow();
        if (d.RevocadaEn is not null || d.Hasta < Suplencias.Dia(ahora)) return Respuestas.Error("La suplencia ya terminó.", 409);
        d.RevocadaEn = ahora; d.RevocadaPor = yo;
        await db.SaveChangesAsync(ct);
        var quien = await db.Usuarios.AsNoTracking().Where(u => u.Id == yo).Select(u => u.NombreCompleto).FirstAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "suplencia.terminada", Severidad: SeveridadEvento.Media,
            Descripcion: $"Se terminó la suplencia de {d.Titular!.NombreCompleto} a cargo de {d.Suplente!.NombreCompleto}.",
            EntidadTipo: "Usuario", EntidadId: d.TitularId.ToString(), Detalle: new { delegacion = d.Id }), ct);
        await avisos.AUsuariosAsync([d.TitularId, d.SuplenteId], AvisosSuplencia.Revocada(d.Titular.NombreCompleto, d.Suplente.NombreCompleto, quien), yo, ct);
        await DevolucionSuplencia.DevolverAsync(db, bitacora, avisos, d.Id, ahora, ct);
        return Results.NoContent();
    }
}
