using System.ComponentModel.DataAnnotations;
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

public sealed record AsignacionAbierta(Guid Id, Guid DocumentoId, string Codigo, string? Titulo, Guid UsuarioId, string Usuario, string? Instruccion,
    DateOnly? FechaLimite, DateTimeOffset Asignada);
public sealed record ReasignacionUnidad(Guid UnidadId, string Unidad, string? Suplencia, IReadOnlyList<FuncionarioUnidad> Funcionarios,
    IReadOnlyList<AsignacionAbierta> Asignaciones);
public sealed record SolicitudReasignar([property: Required, MinLength(1), MaxLength(200)] Guid[] Ids, Guid UsuarioId, DateOnly? FechaLimite,
    [property: Required, StringLength(500, MinimumLength = 5)] string Motivo, Guid? SuplenciaId = null);
public sealed record ResultadoReasignacion(int Reasignadas, IReadOnlyList<string> Omitidas);

/// <summary>
/// Reasignación en lote (jefatura o su suplente): las asignaciones abiertas de una persona de la unidad pasan a otra, por
/// ejemplo por vacaciones, incapacidad o cambio de funciones. Cada una se cierra como devuelta («Reasignada a…») y se crea
/// otra igual para la persona nueva, con la misma indicación y fecha límite (o la nueva que se indique).
/// </summary>
public static class Reasignacion
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/unidad/asignaciones").WithTags("Recepción y distribución").RequierePermiso(Permisos.DocumentosVer);
        g.MapGet("/", Listar);
        g.MapPost("/reasignar", Reasignar);
    }

    /// <summary>Unidad que la persona tiene a cargo: la propia con el permiso de jefatura, o la que suple. Si hay varias, la pedida.</summary>
    private static (Guid? Unidad, string? Suplencia) UnidadACargo(Solicitante sol, Guid? pedida)
    {
        var unidades = new List<Guid>();
        if (sol.Permisos.Contains(Permisos.DocumentosUnidad)) unidades.AddRange(sol.Unidades);
        unidades.AddRange(sol.UnidadesSuplidas);
        Guid? u = pedida is { } p ? (unidades.Contains(p) ? p : null) : unidades.Count > 0 ? unidades[0] : null;
        var suplencia = u is { } x && sol.UnidadesSuplidas.Contains(x) && !(sol.Unidades.Contains(x) && sol.Permisos.Contains(Permisos.DocumentosUnidad))
            ? sol.Suplencias.FirstOrDefault(s => s.UnidadJefatura == x)?.Titular : null;
        return (u, suplencia);
    }

    private static IQueryable<Distribucion> Abiertas(SgdiDbContext db, Guid unidad)
        => db.Distribuciones.Where(d => d.Asignacion && d.UnidadDestinoId == unidad && d.UsuarioDestinoId != null
            && (d.Estado == EstadoDistribucion.Pendiente || d.Estado == EstadoDistribucion.Recibida));

    private static async Task<IResult> Listar(Guid? unidadId, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, TimeProvider reloj, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var (unidad, suplencia) = UnidadACargo(sol, unidadId);
        if (unidad is not { } u) return Respuestas.Error("No tiene a cargo la correspondencia de una unidad.", 403);
        var nombre = await db.Unidades.AsNoTracking().Where(x => x.Id == u).Select(x => x.Nombre).FirstAsync(ct);
        var ahora = reloj.GetUtcNow();
        var funcionarios = await db.Usuarios.AsNoTracking().Where(x => x.Activo && (x.UnidadId == u || x.UnidadesAdicionales.Any(a => a.UnidadId == u))).OrderBy(x => x.NombreCompleto)
            .Select(x => new FuncionarioUnidad(x.Id, x.NombreCompleto, x.Cargo,
                x.Roles.Any(r => (r.VigenteHasta == null || r.VigenteHasta > ahora) && r.Rol!.Activo && r.Rol.Permisos.Any(p => p.PermisoCodigo == Permisos.DocumentosRestringidos))))
            .ToListAsync(ct);
        funcionarios = await CargaPersonas.ConCargaAsync(db, u, funcionarios, DateOnly.FromDateTime(ahora.UtcDateTime), ct);
        var filas = await Abiertas(db, u).AsNoTracking().OrderBy(d => d.FechaLimite == null).ThenBy(d => d.FechaLimite).ThenBy(d => d.CreadoEn)
            .Select(d => new { d.Id, d.DocumentoId, Codigo = d.Documento!.NumeroOficial ?? d.Documento.Codigo, d.Documento.Titulo, d.Documento.NivelAcceso,
                UsuarioId = d.UsuarioDestinoId!.Value, Usuario = d.UsuarioDestino!.NombreCompleto, d.Instruccion, d.FechaLimite, d.CreadoEn })
            .Take(1000).ToListAsync(ct);
        var ids = filas.Select(f => f.DocumentoId).Distinct().ToList();
        var visibles = (await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking().Where(d => ids.Contains(d.Id)), sol).Select(d => d.Id).ToListAsync(ct)).ToHashSet();
        var lista = filas.Select(f => new AsignacionAbierta(f.Id, f.DocumentoId, f.Codigo,
            visibles.Contains(f.DocumentoId) && f.NivelAcceso is not (NivelesAcceso.Confidencial or NivelesAcceso.Restringido) ? f.Titulo : null,
            f.UsuarioId, f.Usuario, visibles.Contains(f.DocumentoId) ? f.Instruccion : null, f.FechaLimite, f.CreadoEn)).ToList();
        return Results.Ok(new ReasignacionUnidad(u, nombre, suplencia, funcionarios, lista));
    }

    private static async Task<IResult> Reasignar(SolicitudReasignar s, Guid? unidadId, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var (unidad, suplencia) = UnidadACargo(sol, unidadId);
        if (unidad is not { } u) return Respuestas.Error("No tiene a cargo la correspondencia de una unidad.", 403);
        var hoy = RecepcionDistribucion.Hoy(reloj);
        var errores = new Dictionary<string, string[]>();
        var motivo = s.Motivo.Trim();
        if (s.FechaLimite is { } fl && (fl < hoy || fl > hoy.AddDays(CorrespondenciaUnidad.MaxDiasPlazo)))
            errores["fechaLimite"] = [$"La fecha límite debe estar entre hoy y {CorrespondenciaUnidad.MaxDiasPlazo} días."];
        var nueva = await db.Usuarios.AsNoTracking().Where(x => x.Id == s.UsuarioId && x.Activo && (x.UnidadId == u || x.UnidadesAdicionales.Any(a => a.UnidadId == u))).Select(x => new { x.Id, x.NombreCompleto }).FirstOrDefaultAsync(ct);
        if (nueva is null) errores["usuarioId"] = ["Elija un funcionario activo de la unidad."];
        if (errores.Count > 0) return Results.ValidationProblem(errores, title: "Hay datos por corregir.");

        var ids = s.Ids.Distinct().ToList();
        var lista = await Abiertas(db, u).Include(d => d.Documento).Include(d => d.UsuarioDestino).Where(d => ids.Contains(d.Id)).ToListAsync(ct);
        var solN = await acceso.SolicitanteAsync(nueva!.Id, ct);
        var puede = (await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking().Where(d => lista.Select(x => x.DocumentoId).Contains(d.Id)), solN)
            .Select(d => d.Id).ToListAsync(ct)).ToHashSet();
        var yaTiene = (await Abiertas(db, u).AsNoTracking().Where(d => d.UsuarioDestinoId == nueva.Id).Select(d => d.DocumentoId).ToListAsync(ct)).ToHashSet();
        var asignador = await db.Usuarios.AsNoTracking().Where(x => x.Id == sol.UsuarioId).Select(x => x.NombreCompleto).FirstAsync(ct);
        var firma = suplencia is null ? asignador : $"{asignador}, en suplencia de {suplencia}";
        var ahora = reloj.GetUtcNow();
        var omitidas = new List<string>();
        omitidas.AddRange(ids.Where(id => lista.All(d => d.Id != id)).Select(_ => "Una asignación ya no está abierta o no es de la unidad."));
        var hechas = new List<(Distribucion Antes, Distribucion Nueva)>();
        // Reasignación por una suplencia vigente o programada (del titular a su suplente): al terminar, lo abierto vuelve a la titular.
        var porSuplencia = s.SuplenciaId is { } sid ? await db.Delegaciones.AsNoTracking()
            .Where(x => x.Id == sid && x.SuplenteId == nueva.Id && x.RevocadaEn == null && x.Hasta >= hoy).Select(x => new { x.Id, x.TitularId }).FirstOrDefaultAsync(ct) : null;
        foreach (var d in lista)
        {
            var codigo = d.Documento!.NumeroOficial ?? d.Documento.Codigo;
            if (d.UsuarioDestinoId == nueva.Id) { omitidas.Add($"{codigo}: ya está a cargo de {nueva.NombreCompleto}."); continue; }
            if (yaTiene.Contains(d.DocumentoId)) { omitidas.Add($"{codigo}: {nueva.NombreCompleto} ya lo tiene asignado."); continue; }
            if (!puede.Contains(d.DocumentoId)) { omitidas.Add($"{codigo}: {nueva.NombreCompleto} no tiene acceso a este documento."); continue; }
            if (d.Documento.NivelAcceso == NivelesAcceso.Restringido && !solN.Permisos.Contains(Permisos.DocumentosRestringidos))
            { omitidas.Add($"{codigo}: {nueva.NombreCompleto} no tiene permiso para documentos restringidos."); continue; }
            d.Estado = EstadoDistribucion.Devuelta; d.AtendidoEn = ahora; d.AtendidoPor = sol.UsuarioId;
            d.Respuesta = $"Reasignado a {nueva.NombreCompleto} por {firma}. Motivo: {motivo}";
            var n = new Distribucion
            {
                DocumentoId = d.DocumentoId, UnidadDestinoId = u, UsuarioDestinoId = nueva.Id, Tipo = TipoDistribucion.Tramite, Instruccion = d.Instruccion,
                FechaLimite = s.FechaLimite ?? d.FechaLimite, EnviadoPor = sol.UsuarioId, Asignacion = true, OrigenId = d.OrigenId, Escalamiento = 0,
                SuplenciaId = porSuplencia is not null && d.UsuarioDestinoId == porSuplencia.TitularId ? porSuplencia.Id : null,
            };
            db.Distribuciones.Add(n);
            yaTiene.Add(d.DocumentoId);
            hechas.Add((d, n));
        }
        if (hechas.Count == 0) return Results.Ok(new ResultadoReasignacion(0, omitidas));
        await db.SaveChangesAsync(ct);

        foreach (var (antes, n) in hechas)
        {
            var doc = antes.Documento!;
            var codigo = doc.NumeroOficial ?? doc.Codigo;
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "distribucion.reasignacion",
                Severidad: doc.NivelAcceso is NivelesAcceso.Confidencial or NivelesAcceso.Restringido ? SeveridadEvento.Media : SeveridadEvento.Info,
                Descripcion: $"Reasignación de {codigo} de {antes.UsuarioDestino?.NombreCompleto} a {nueva.NombreCompleto}" + (suplencia is null ? "" : $" (en suplencia de {suplencia})") + $". Motivo: {motivo}",
                EntidadTipo: "Documento", EntidadId: antes.DocumentoId.ToString(),
                Detalle: new { de = antes.UsuarioDestinoId, a = nueva.Id, anterior = antes.Id, nueva = n.Id, n.FechaLimite }), ct);
            var indicacion = string.IsNullOrWhiteSpace(n.Instruccion) ? $"Reasignado: {motivo}" : n.Instruccion!;
            if (n.FechaLimite is { } limite)
                await avisos.AUsuariosAsync([nueva.Id], CorrespondenciaUnidad.AvisoAsignacion(codigo, doc.Titulo, doc.NivelAcceso, indicacion, limite, hoy, firma), sol.UsuarioId, ct);
        }
        // A cada persona que deja los trámites, un solo aviso con cuántos y a quién pasaron.
        foreach (var g in hechas.GroupBy(h => h.Antes.UsuarioDestinoId!.Value))
        {
            var codigos = g.Select(h => h.Antes.Documento!.NumeroOficial ?? h.Antes.Documento.Codigo).ToList();
            await avisos.AUsuariosAsync([g.Key], AvisosBandeja.Reasignadas(codigos, nueva.NombreCompleto, firma, motivo), sol.UsuarioId, ct);
        }
        return Results.Ok(new ResultadoReasignacion(hechas.Count, omitidas));
    }
}
