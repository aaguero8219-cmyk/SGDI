using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Api.Funciones;

public sealed record AcuseUnidadDto(string? Usuario, DateTimeOffset Fecha);
/// <summary>Persona de la unidad, con su carga actual (trámites asignados abiertos y vencidos) para decidir a quién asignar.</summary>
public sealed record FuncionarioUnidad(Guid Id, string Nombre, string? Cargo, bool Restringidos, int Abiertos = 0, int Vencidos = 0);
public sealed record CorrespondenciaUnidadDto(Guid UnidadId, string? Unidad, bool Llega, bool Propia, bool PuedeAsignar, AcuseUnidadDto? Acuse,
    IReadOnlyList<DistribucionDto> Asignaciones, IReadOnlyList<FuncionarioUnidad> Funcionarios, string? Suplencia = null);
public sealed record SolicitudAsignarDocumento(Guid UsuarioId, string? Instruccion, DateOnly FechaLimite);

/// <summary>
/// Correspondencia en la unidad: la jefatura y el personal administrativo dan acuse de recibo de lo que llega a su unidad y
/// asignan cada documento a un funcionario con indicaciones y fecha límite. La asignación llega por correo, aparece en la
/// bandeja y en el inicio del funcionario, y genera recordatorios hasta que se atiende.
/// </summary>
public static class CorrespondenciaUnidad
{
    public const int MaxDiasPlazo = 365;

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/documentos/{id:guid}/unidad").WithTags("Recepción y distribución").RequierePermiso(Permisos.DocumentosVer);
        g.MapGet("/", Estado);
        g.MapPost("/acuse", Acusar);
        g.MapPost("/asignaciones", Asignar);
    }

    /// <param name="Suplencia">Titular cuya jefatura se ejerce por suplencia, si la unidad es la de otra persona.</param>
    private sealed record Contexto(Solicitante Sol, Guid Unidad, string Codigo, string Titulo, string Nivel, EstadoDocumento Estado, bool Llega, bool Propia,
        string? Suplencia = null);

    /// <summary>
    /// El documento visible y su relación con la unidad a cargo de la persona (llegó a ella o es suyo). La unidad a cargo es la propia,
    /// con el permiso de correspondencia de la unidad, o la del titular cuya jefatura suple; si hay varias, la del documento.
    /// </summary>
    private static async Task<(Contexto? C, IResult? Error)> ContextoAsync(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var unidades = new List<Guid>();
        if (sol.Permisos.Contains(Permisos.DocumentosUnidad)) unidades.AddRange(sol.Unidades);
        unidades.AddRange(sol.UnidadesSuplidas);
        if (unidades.Count == 0)
            return (null, sol.UnidadId is null ? Respuestas.Error("Su cuenta no tiene una unidad asignada.", 409) : Respuestas.Error("No tiene a cargo la correspondencia de una unidad.", 403));
        var d = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(x => x.Id == id)
            .Select(x => new
            {
                x.Codigo, x.Titulo, x.NivelAcceso, x.Estado, x.UnidadId, x.UnidadesDestino, x.CanalRecepcion,
                Distribuidas = x.Distribuciones.Where(t => t.Estado != EstadoDistribucion.Devuelta && !t.Asignacion).Select(t => t.UnidadDestinoId).ToList(),
            }).FirstOrDefaultAsync(ct);
        if (d is null) return (null, Respuestas.NoEncontrado("El documento"));
        // Llega: se la distribuyeron, otra unidad se la dirigió, o es correspondencia entrante registrada para ella.
        bool Llega(Guid u) => d.Distribuidas.Contains(u) || (d.UnidadesDestino.Contains(u) && d.UnidadId != u)
            || (d.CanalRecepcion != null && (d.UnidadId == u || d.UnidadesDestino.Contains(u)));
        var unidad = unidades.FirstOrDefault(u => Llega(u) || d.UnidadId == u, unidades[0]);
        var llega = Llega(unidad);
        var suplencia = sol.UnidadesSuplidas.Contains(unidad) ? sol.Suplencias.FirstOrDefault(x => x.UnidadJefatura == unidad)?.Titular : null;
        return (new Contexto(sol, unidad, d.Codigo, d.Titulo, d.NivelAcceso, d.Estado, llega, !llega && d.UnidadId == unidad, suplencia), null);
    }

    private static string EnSuplencia(Contexto c) => c.Suplencia is null ? "" : $" (en suplencia de {c.Suplencia})";

    private static async Task<IResult> Estado(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, TimeProvider reloj, CancellationToken ct)
    {
        var (c, error) = await ContextoAsync(id, http, db, acceso, ct);
        if (c is null) return error!;
        var acuse = await db.AcusesUnidad.AsNoTracking().Where(a => a.DocumentoId == id && a.UnidadId == c.Unidad)
            .Select(a => new AcuseUnidadDto(a.Usuario != null ? a.Usuario.NombreCompleto : null, a.Fecha)).FirstOrDefaultAsync(ct);
        var asignaciones = await RecepcionDistribucion.Proyectar(db, db.Distribuciones.AsNoTracking()
            .Where(x => x.DocumentoId == id && x.Asignacion && x.UnidadDestinoId == c.Unidad).OrderByDescending(x => x.CreadoEn), RecepcionDistribucion.Hoy(reloj)).ToListAsync(ct);
        var ahora = reloj.GetUtcNow();
        var funcionarios = await db.Usuarios.AsNoTracking().Where(u => u.Activo && (u.UnidadId == c.Unidad || u.UnidadesAdicionales.Any(a => a.UnidadId == c.Unidad))).OrderBy(u => u.NombreCompleto)
            .Select(u => new FuncionarioUnidad(u.Id, u.NombreCompleto, u.Cargo,
                u.Roles.Any(r => (r.VigenteHasta == null || r.VigenteHasta > ahora) && r.Rol!.Activo && r.Rol.Permisos.Any(p => p.PermisoCodigo == Permisos.DocumentosRestringidos))))
            .ToListAsync(ct);
        funcionarios = await CargaPersonas.ConCargaAsync(db, c.Unidad, funcionarios, RecepcionDistribucion.Hoy(reloj), ct);
        var unidad = await db.Unidades.AsNoTracking().Where(u => u.Id == c.Unidad).Select(u => u.Nombre).FirstOrDefaultAsync(ct);
        return Results.Ok(new CorrespondenciaUnidadDto(c.Unidad, unidad, c.Llega, c.Propia, (c.Llega || c.Propia) && c.Estado == EstadoDocumento.Registrado,
            acuse, asignaciones, funcionarios, c.Suplencia));
    }

    /// <summary>Acuse de recibo de la unidad. Marca como recibidas las distribuciones a la unidad que estaban sin leer.</summary>
    private static async Task<IResult> Acusar(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        var (c, error) = await ContextoAsync(id, http, db, acceso, ct);
        if (c is null) return error!;
        if (!c.Llega) return Respuestas.Error("El acuse de recibo es para documentos que llegan a su unidad desde otra.", 409);
        var r = await AcusarAsync(db, c.Sol.UsuarioId, c.Unidad, id, reloj.GetUtcNow(), ct);
        if (r is null) return Results.NoContent();
        await db.SaveChangesAsync(ct);
        var unidad = await db.Unidades.AsNoTracking().Where(u => u.Id == c.Unidad).Select(u => u.Nombre).FirstOrDefaultAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.acuse_unidad", Descripcion: $"Acuse de recibo de {c.Codigo} en {unidad}{EnSuplencia(c)}.",
            EntidadTipo: "Documento", EntidadId: id.ToString(), Detalle: new { unidad = c.Unidad, distribuciones = r.Count }), ct);
        if (r.Count > 0)
            await avisos.AUsuariosAsync(r, AvisosBandeja.Acuse(c.Codigo, unidad, $"/documentos/{id}"), c.Sol.UsuarioId, ct);
        return Results.NoContent();
    }

    /// <summary>Registra el acuse si no existe; devuelve a quiénes avisar (remitentes de las distribuciones) o null si ya estaba.</summary>
    private static async Task<List<Guid>?> AcusarAsync(SgdiDbContext db, Guid usuario, Guid unidad, Guid documento, DateTimeOffset ahora, CancellationToken ct)
    {
        if (await db.AcusesUnidad.AnyAsync(a => a.DocumentoId == documento && a.UnidadId == unidad, ct)) return null;
        db.AcusesUnidad.Add(new AcuseUnidad { DocumentoId = documento, UnidadId = unidad, UsuarioId = usuario, Fecha = ahora });
        var pendientes = await db.Distribuciones.Where(x => x.DocumentoId == documento && x.UnidadDestinoId == unidad && x.UsuarioDestinoId == null
            && x.Estado == EstadoDistribucion.Pendiente).ToListAsync(ct);
        foreach (var x in pendientes) { x.Estado = EstadoDistribucion.Recibida; x.RecibidoEn = ahora; x.RecibidoPor = usuario; }
        return pendientes.Select(x => x.EnviadoPor).Distinct().ToList();
    }

    private static async Task<IResult> Asignar(Guid id, SolicitudAsignarDocumento s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        var (c, error) = await ContextoAsync(id, http, db, acceso, ct);
        if (c is null) return error!;
        if (!c.Llega && !c.Propia) return Respuestas.Error("Solo se asignan documentos de su unidad o que llegan a ella.", 409);
        if (c.Estado != EstadoDocumento.Registrado) return Respuestas.Error("Solo se asignan documentos vigentes.", 409);
        var hoy = RecepcionDistribucion.Hoy(reloj);
        var errores = new Dictionary<string, string[]>();
        var instruccion = s.Instruccion?.Trim() ?? "";
        if (instruccion.Length < 5) errores["instruccion"] = ["Indique qué debe hacer el funcionario (mínimo 5 caracteres)."];
        else if (instruccion.Length > 1000) errores["instruccion"] = ["Las indicaciones no pueden pasar de 1000 caracteres."];
        if (s.FechaLimite < hoy) errores["fechaLimite"] = ["La fecha límite no puede ser anterior a hoy."];
        else if (s.FechaLimite > hoy.AddDays(MaxDiasPlazo)) errores["fechaLimite"] = [$"El plazo no puede pasar de {MaxDiasPlazo} días."];
        var funcionario = await db.Usuarios.AsNoTracking().Where(u => u.Id == s.UsuarioId && u.Activo).Select(u => new { u.Id, u.NombreCompleto, EnUnidad = u.UnidadId == c.Unidad || u.UnidadesAdicionales.Any(a => a.UnidadId == c.Unidad) }).FirstOrDefaultAsync(ct);
        if (funcionario is null || !funcionario.EnUnidad) errores["usuarioId"] = ["Elija un funcionario activo de su unidad."];
        if (errores.Count > 0) return Results.ValidationProblem(errores, title: "Hay datos por corregir.");
        if (await db.Distribuciones.AnyAsync(x => x.DocumentoId == id && x.Asignacion && x.UsuarioDestinoId == s.UsuarioId
                && (x.Estado == EstadoDistribucion.Pendiente || x.Estado == EstadoDistribucion.Recibida), ct))
            return Respuestas.Error($"{funcionario!.NombreCompleto} ya tiene este documento asignado y sin atender.", 409);
        var solF = await acceso.SolicitanteAsync(s.UsuarioId, ct);
        if (c.Nivel == NivelesAcceso.Restringido && !solF.Permisos.Contains(Permisos.DocumentosRestringidos))
            return Respuestas.Error($"{funcionario!.NombreCompleto} no tiene permiso para documentos restringidos.", 422);

        var ahora = reloj.GetUtcNow();
        var avisar = c.Llega ? await AcusarAsync(db, c.Sol.UsuarioId, c.Unidad, id, ahora, ct) : null;
        // Sale de la distribución abierta a la unidad, si la hay: se cerrará cuando el funcionario la atienda.
        var origen = await db.Distribuciones.Where(x => x.DocumentoId == id && x.UnidadDestinoId == c.Unidad && x.UsuarioDestinoId == null && !x.Asignacion
            && (x.Estado == EstadoDistribucion.Pendiente || x.Estado == EstadoDistribucion.Recibida)).OrderBy(x => x.CreadoEn).FirstOrDefaultAsync(ct);
        if (origen is { Estado: EstadoDistribucion.Pendiente }) { origen.Estado = EstadoDistribucion.Recibida; origen.RecibidoEn = ahora; origen.RecibidoPor = c.Sol.UsuarioId; }
        var nueva = new Distribucion
        {
            DocumentoId = id, UnidadDestinoId = c.Unidad, UsuarioDestinoId = s.UsuarioId, Tipo = TipoDistribucion.Tramite, Instruccion = instruccion,
            FechaLimite = s.FechaLimite, EnviadoPor = c.Sol.UsuarioId, Asignacion = true, OrigenId = origen?.Id,
        };
        db.Distribuciones.Add(nueva);
        await db.SaveChangesAsync(ct);
        // Una negación explícita a la persona gana sobre la asignación: no se le asigna lo que no podría abrir.
        if (!await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), solF).AnyAsync(x => x.Id == id, ct))
        {
            db.Distribuciones.Remove(nueva);
            await db.SaveChangesAsync(ct);
            return Respuestas.Error($"{funcionario!.NombreCompleto} tiene negado el acceso a este documento.", 422);
        }

        var asignador = await db.Usuarios.AsNoTracking().Where(u => u.Id == c.Sol.UsuarioId).Select(u => u.NombreCompleto).FirstAsync(ct);
        if (c.Suplencia is not null) asignador = $"{asignador}, en suplencia de {c.Suplencia}";
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "distribucion.asignacion",
            Severidad: c.Nivel is NivelesAcceso.Confidencial or NivelesAcceso.Restringido ? SeveridadEvento.Media : SeveridadEvento.Info,
            Descripcion: $"Asignación de {c.Codigo} a {funcionario!.NombreCompleto}, con fecha límite {s.FechaLimite:dd/MM/yyyy}{EnSuplencia(c)}.",
            EntidadTipo: "Documento", EntidadId: id.ToString(), Detalle: new { usuario = s.UsuarioId, s.FechaLimite, instruccion = Recortar(instruccion, 200) }), ct);
        await avisos.AUsuariosAsync([s.UsuarioId], AvisoAsignacion(c.Codigo, c.Titulo, c.Nivel, instruccion, s.FechaLimite, hoy, asignador), c.Sol.UsuarioId, ct);
        if (avisar is { Count: > 0 })
        {
            var unidad = await db.Unidades.AsNoTracking().Where(u => u.Id == c.Unidad).Select(u => u.Nombre).FirstOrDefaultAsync(ct);
            await avisos.AUsuariosAsync(avisar, AvisosBandeja.Acuse(c.Codigo, unidad, $"/documentos/{id}"), c.Sol.UsuarioId, ct);
        }
        return Results.Ok(new { id = nueva.Id });
    }

    /// <summary>Aviso (y correo obligatorio) de una asignación: indicación, plazo y quién la asigna. Lo confidencial no lleva título.</summary>
    internal static Aviso AvisoAsignacion(string codigo, string titulo, string nivel, string instruccion, DateOnly limite, DateOnly hoy, string asignador)
        => AvisosBandeja.Asignada(nivel is NivelesAcceso.Confidencial or NivelesAcceso.Restringido ? codigo : $"{codigo} «{titulo}»", instruccion, limite, hoy, asignador);

    private static string Recortar(string t, int n) => t.Length <= n ? t : t[..n] + "…";
}
