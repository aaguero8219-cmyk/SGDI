using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Produccion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudMiembro(Guid UsuarioId, [Required, MaxLength(80)] string Cargo, bool Secretaria);
public sealed record SolicitudEditarMiembro([Required, MaxLength(80)] string Cargo, bool Secretaria, bool Activo);
public sealed record SolicitudSesion(TipoSesion Tipo, DateTimeOffset Fecha, [MaxLength(200)] string? Lugar, IReadOnlyList<Guid>? Actas, IReadOnlyList<Guid>? Propuestas);
public sealed record SolicitudAsistencia(IReadOnlyList<Guid> Presentes);
public sealed record SolicitudVoto(SentidoVoto Sentido, [MaxLength(1000)] string? Razonamiento);
public sealed record SolicitudCierre([MaxLength(4000)] string? Observaciones);

/// <summary>
/// Comité de selección y eliminación colegiado: integrantes, sesiones con agenda (actas de disposición y propuestas de tabla
/// de plazos), asistencia y quórum, voto de cada integrante presente y acuerdos al cerrar la sesión.
/// </summary>
public static class ComiteApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/comite").WithTags("Comité de selección");
        g.MapGet("/miembros", Miembros).RequiereAlgunPermiso(Permisos.ComiteSecretaria, Permisos.DisposicionAprobar);
        g.MapPost("/miembros", AgregarMiembro).RequierePermiso(Permisos.ComiteSecretaria);
        g.MapPut("/miembros/{id:guid}", EditarMiembro).RequierePermiso(Permisos.ComiteSecretaria);
        g.MapGet("/candidatos", Candidatos).RequierePermiso(Permisos.ComiteSecretaria);
        g.MapGet("/pendientes", Pendientes).RequiereAlgunPermiso(Permisos.ComiteSecretaria, Permisos.DisposicionAprobar);
        g.MapGet("/sesiones", Sesiones).RequiereAlgunPermiso(Permisos.ComiteSecretaria, Permisos.DisposicionAprobar);
        g.MapGet("/sesiones/{id:guid}", Sesion).RequiereAlgunPermiso(Permisos.ComiteSecretaria, Permisos.DisposicionAprobar);
        g.MapPost("/sesiones", Convocar).RequierePermiso(Permisos.ComiteSecretaria);
        g.MapPost("/sesiones/{id:guid}/abrir", Abrir).RequierePermiso(Permisos.ComiteSecretaria);
        g.MapPost("/sesiones/{id:guid}/puntos/{punto:guid}/voto", Votar).RequierePermiso(Permisos.DisposicionAprobar);
        g.MapPost("/sesiones/{id:guid}/cerrar", Cerrar).RequierePermiso(Permisos.ComiteSecretaria);
        g.MapPost("/sesiones/{id:guid}/anular", Anular).RequierePermiso(Permisos.ComiteSecretaria);
        g.MapGet("/sesiones/{id:guid}/minuta", Minuta).RequiereAlgunPermiso(Permisos.ComiteSecretaria, Permisos.DisposicionAprobar);
    }

    // ───────────── Integrantes ─────────────

    private static async Task<IResult> Miembros(SgdiDbContext db, CancellationToken ct)
        => Results.Ok(await db.MiembrosComite.AsNoTracking().OrderByDescending(m => m.Activo).ThenBy(m => m.Usuario!.NombreCompleto)
            .Select(m => new { m.Id, m.UsuarioId, Nombre = m.Usuario!.NombreCompleto, Puesto = m.Usuario.Cargo, m.Cargo, m.Secretaria, m.Activo }).ToListAsync(ct));

    /// <summary>Personas que pueden integrar el comité: activas y con el permiso de aprobar disposición.</summary>
    private static async Task<IResult> Candidatos(SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        return Results.Ok(await db.Usuarios.AsNoTracking()
            .Where(u => u.Activo && u.Roles.Any(r => (r.VigenteHasta == null || r.VigenteHasta > ahora) && r.Rol!.Activo
                && r.Rol.Codigo != RolesSistema.AccesoEmergencia && r.Rol.Permisos.Any(p => p.PermisoCodigo == Permisos.DisposicionAprobar)))
            .OrderBy(u => u.NombreCompleto).Select(u => new { u.Id, Nombre = u.NombreCompleto, u.Cargo }).ToListAsync(ct));
    }

    private static async Task<IResult> AgregarMiembro(SolicitudMiembro s, SgdiDbContext db, ServicioPermisos permisos, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var u = await db.Usuarios.AsNoTracking().FirstOrDefaultAsync(x => x.Id == s.UsuarioId && x.Activo, ct);
        if (u is null) return Respuestas.Validacion("usuarioId", "La persona no existe o está inactiva.");
        var est = await permisos.EstadoAsync(u.Id, ct);
        if (!est.Permisos.Contains(Permisos.DisposicionAprobar) || est.Roles.Contains(RolesSistema.AccesoEmergencia) && !est.Roles.Contains(RolesSistema.ComiteDisposicion))
            return Respuestas.Validacion("usuarioId", "Para integrar el comité la persona necesita el permiso «Aprobar disposición» (rol Comité de disposición).");
        if (await db.MiembrosComite.AnyAsync(m => m.UsuarioId == s.UsuarioId, ct)) return Respuestas.Validacion("usuarioId", "Ya integra el comité.");
        var m = new MiembroComite { UsuarioId = s.UsuarioId, Cargo = s.Cargo.Trim(), Secretaria = s.Secretaria };
        db.MiembrosComite.Add(m);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "comite.integrante", Descripcion: $"{u.NombreCompleto} integra el comité como {m.Cargo}.",
            EntidadTipo: "MiembroComite", EntidadId: m.Id.ToString()), ct);
        return Results.Ok(new { m.Id });
    }

    private static async Task<IResult> EditarMiembro(Guid id, SolicitudEditarMiembro s, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var m = await db.MiembrosComite.Include(x => x.Usuario).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (m is null) return Respuestas.NoEncontrado("El integrante");
        m.Cargo = s.Cargo.Trim(); m.Secretaria = s.Secretaria; m.Activo = s.Activo;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "comite.integrante",
            Descripcion: $"{m.Usuario!.NombreCompleto}: {m.Cargo}{(m.Activo ? "" : " (dado de baja)")}.", EntidadTipo: "MiembroComite", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    // ───────────── Sesiones ─────────────

    /// <summary>Actas por aprobar y propuestas en revisión que todavía no están en la agenda de una sesión abierta o convocada.</summary>
    private static async Task<IResult> Pendientes(SgdiDbContext db, CancellationToken ct)
    {
        var enAgenda = db.PuntosAgenda.Where(p => p.Sesion!.Estado == EstadoSesion.Convocada || p.Sesion.Estado == EstadoSesion.Abierta);
        var actas = await db.Actas.AsNoTracking().Where(a => a.Estado == EstadoActa.PorAprobar && !enAgenda.Any(p => p.ActaId == a.Id))
            .OrderBy(a => a.CreadoEn).Select(a => new { a.Id, a.Codigo, a.Tipo, a.Justificacion, Expedientes = a.Expedientes.Count, Documentos = a.Documentos.Count }).ToListAsync(ct);
        var propuestas = await db.PropuestasPlazos.AsNoTracking().Where(p => p.Estado == EstadoPropuesta.EnRevision && !enAgenda.Any(x => x.PropuestaId == p.Id))
            .OrderBy(p => p.EnviadaEn).Select(p => new { p.Id, p.Codigo, p.Justificacion, Series = p.Cambios.Count }).ToListAsync(ct);
        return Results.Ok(new { actas, propuestas });
    }

    private static async Task<IResult> Sesiones(SgdiDbContext db, CancellationToken ct)
        => Results.Ok(await db.SesionesComite.AsNoTracking().OrderByDescending(s => s.Fecha).Take(200)
            .Select(s => new { s.Id, s.Codigo, s.Tipo, s.Fecha, s.Lugar, s.Estado, Puntos = s.Puntos.Count, Presentes = s.Asistencias.Count(a => a.Presente) }).ToListAsync(ct));

    private static async Task<IResult> Sesion(Guid id, HttpContext http, SgdiDbContext db, IServicioParametros parametros, CancellationToken ct)
    {
        var s = await db.SesionesComite.AsNoTracking().Include(x => x.Asistencias).ThenInclude(a => a.Miembro!.Usuario)
            .Include(x => x.Puntos).ThenInclude(p => p.Votos).ThenInclude(v => v.Miembro!.Usuario)
            .Include(x => x.Puntos).ThenInclude(p => p.Acta)
            .Include(x => x.Puntos).ThenInclude(p => p.Propuesta).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return Respuestas.NoEncontrado("La sesión");
        var yo = http.User.IdObligatorio();
        var miembro = await db.MiembrosComite.AsNoTracking().FirstOrDefaultAsync(m => m.UsuarioId == yo && m.Activo, ct);
        var miembros = await db.MiembrosComite.AsNoTracking().Where(m => m.Activo || s.Asistencias.Select(a => a.MiembroId).Contains(m.Id))
            .Select(m => new { m.Id, Nombre = m.Usuario!.NombreCompleto, m.Cargo, m.Secretaria }).ToListAsync(ct);
        var presentes = s.Asistencias.Where(a => a.Presente).Select(a => a.MiembroId).ToHashSet();
        return Results.Ok(new
        {
            s.Id, s.Codigo, s.Tipo, s.Fecha, s.Lugar, s.Estado, s.AbiertaEn, s.CerradaEn, s.Observaciones,
            Quorum = await parametros.EnteroAsync(ClavesParametro.ComiteQuorum, 3, ct),
            Asistencia = miembros.Select(m => new { m.Id, m.Nombre, m.Cargo, m.Secretaria, Presente = presentes.Contains(m.Id) }),
            MiMiembroId = miembro?.Id, PuedoVotar = miembro is not null && presentes.Contains(miembro.Id) && s.Estado == EstadoSesion.Abierta,
            Puntos = s.Puntos.OrderBy(p => p.Orden).Select(p => new
            {
                p.Id, p.Orden, p.Tipo, p.Descripcion, p.Resultado, p.Acuerdo, p.AFavor, p.EnContra, p.Abstenciones, p.ActaId, p.PropuestaId,
                Referencia = p.Acta?.Codigo ?? p.Propuesta?.Codigo,
                // Quien propuso el acta o la propuesta no la aprueba: solo puede abstenerse.
                Proponente = p.Acta?.CreadoPor ?? p.Propuesta?.CreadoPor,
                MiVoto = miembro is null ? null : p.Votos.FirstOrDefault(v => v.MiembroId == miembro.Id)?.Sentido.ToString(),
                Votos = p.Votos.OrderBy(v => v.EmitidoEn).Select(v => new { Miembro = v.Miembro!.Usuario!.NombreCompleto, v.Sentido, v.Razonamiento }),
            }),
        });
    }

    private static async Task<IResult> Convocar(SolicitudSesion s, HttpContext http, SgdiDbContext db, ServicioConsecutivos consecutivos, IRegistroBitacora bitacora,
        ServicioNotificaciones avisos, CancellationToken ct)
    {
        var actas = (s.Actas ?? []).Distinct().ToList();
        var propuestas = (s.Propuestas ?? []).Distinct().ToList();
        if (actas.Count + propuestas.Count == 0) return Respuestas.Validacion("actas", "La agenda necesita al menos un acta o una propuesta.");
        var abiertas = db.PuntosAgenda.Where(p => p.Sesion!.Estado == EstadoSesion.Convocada || p.Sesion.Estado == EstadoSesion.Abierta);
        var listaActas = await db.Actas.Where(a => actas.Contains(a.Id) && a.Estado == EstadoActa.PorAprobar && !abiertas.Any(p => p.ActaId == a.Id))
            .Select(a => new { a.Id, a.Codigo, a.Tipo, a.Justificacion }).ToListAsync(ct);
        var listaProp = await db.PropuestasPlazos.Where(p => propuestas.Contains(p.Id) && p.Estado == EstadoPropuesta.EnRevision && !abiertas.Any(x => x.PropuestaId == p.Id))
            .Select(p => new { p.Id, p.Codigo, p.Justificacion }).ToListAsync(ct);
        if (listaActas.Count != actas.Count || listaProp.Count != propuestas.Count)
            return Respuestas.Validacion("actas", "Algún punto ya no está pendiente o ya está en la agenda de otra sesión.");
        var sesion = new SesionComite { Codigo = await consecutivos.SiguienteAsync("sesion", ct), Tipo = s.Tipo, Fecha = s.Fecha.ToUniversalTime(), Lugar = s.Lugar?.Trim(), ConvocadaPor = http.User.IdObligatorio() };
        var orden = 0;
        foreach (var a in listaActas)
            sesion.Puntos.Add(new PuntoAgenda { SesionId = sesion.Id, Orden = ++orden, Tipo = TipoPunto.Acta, ActaId = a.Id,
                Descripcion = Recortar($"Acta {a.Codigo} ({Disposicion.Nombre(a.Tipo)}): {a.Justificacion}") });
        foreach (var p in listaProp)
            sesion.Puntos.Add(new PuntoAgenda { SesionId = sesion.Id, Orden = ++orden, Tipo = TipoPunto.PropuestaPlazos, PropuestaId = p.Id,
                Descripcion = Recortar($"Tabla de plazos {p.Codigo}: {p.Justificacion}") });
        foreach (var m in await db.MiembrosComite.Where(m => m.Activo).Select(m => m.Id).ToListAsync(ct))
            sesion.Asistencias.Add(new AsistenciaSesion { SesionId = sesion.Id, MiembroId = m });
        db.SesionesComite.Add(sesion);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "comite.convocatoria", Descripcion: $"Convocatoria de la sesión {sesion.Codigo} con {orden} punto(s).",
            EntidadTipo: "SesionComite", EntidadId: sesion.Id.ToString()), ct);
        var usuarios = await db.MiembrosComite.Where(m => m.Activo).Select(m => m.UsuarioId).ToListAsync(ct);
        await avisos.AUsuariosAsync(usuarios, new Aviso("comite.convocatoria", $"Sesión del comité {sesion.Codigo}", $"{s.Fecha:dd/MM/yyyy HH:mm} · {orden} punto(s).", "/comite"), null, ct);
        return Results.Created($"/api/comite/sesiones/{sesion.Id}", new { sesion.Id, sesion.Codigo });
    }

    private static string Recortar(string s) => s.Length > 500 ? s[..497] + "…" : s;

    /// <summary>Abre la sesión con la asistencia; desde ahí votan los integrantes presentes.</summary>
    private static async Task<IResult> Abrir(Guid id, SolicitudAsistencia s, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var sesion = await db.SesionesComite.Include(x => x.Asistencias).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (sesion is null) return Respuestas.NoEncontrado("La sesión");
        if (sesion.Estado is not (EstadoSesion.Convocada or EstadoSesion.Abierta)) return Respuestas.Error("La sesión ya terminó.", 409);
        var activos = await db.MiembrosComite.Where(m => m.Activo || sesion.Asistencias.Select(a => a.MiembroId).Contains(m.Id)).Select(m => m.Id).ToListAsync(ct);
        if (s.Presentes.Any(p => !activos.Contains(p))) return Respuestas.Validacion("presentes", "Hay personas que no integran el comité.");
        foreach (var m in activos.Where(m => sesion.Asistencias.All(a => a.MiembroId != m)))
            sesion.Asistencias.Add(new AsistenciaSesion { SesionId = id, MiembroId = m });
        foreach (var a in sesion.Asistencias) a.Presente = s.Presentes.Contains(a.MiembroId);
        if (sesion.Estado == EstadoSesion.Convocada) { sesion.Estado = EstadoSesion.Abierta; sesion.AbiertaEn = reloj.GetUtcNow(); }
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "comite.apertura", Descripcion: $"Sesión {sesion.Codigo} abierta con {s.Presentes.Count} integrante(s) presente(s).",
            EntidadTipo: "SesionComite", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Votar(Guid id, Guid punto, SolicitudVoto s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var p = await db.PuntosAgenda.Include(x => x.Sesion).ThenInclude(x => x!.Asistencias).Include(x => x.Acta).Include(x => x.Propuesta).Include(x => x.Votos)
            .FirstOrDefaultAsync(x => x.Id == punto && x.SesionId == id, ct);
        if (p is null) return Respuestas.NoEncontrado("El punto");
        if (p.Sesion!.Estado != EstadoSesion.Abierta) return Respuestas.Error("Solo se vota con la sesión abierta.", 409);
        var miembro = await db.MiembrosComite.FirstOrDefaultAsync(m => m.UsuarioId == yo && m.Activo, ct);
        if (miembro is null || !p.Sesion.Asistencias.Any(a => a.MiembroId == miembro.Id && a.Presente))
            return Respuestas.Error("Votan solo los integrantes del comité presentes en la sesión.", 403);
        var proponente = p.Acta?.CreadoPor ?? p.Propuesta?.CreadoPor;
        if (proponente == yo && s.Sentido != SentidoVoto.Abstencion)
            return Respuestas.Error("Segregación de funciones: quien propuso este punto solo puede abstenerse.", 403);
        var voto = p.Votos.FirstOrDefault(v => v.MiembroId == miembro.Id);
        if (voto is null) p.Votos.Add(voto = new VotoComite { PuntoId = p.Id, MiembroId = miembro.Id });
        voto.Sentido = s.Sentido; voto.Razonamiento = s.Razonamiento?.Trim(); voto.EmitidoEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "comite.voto", Descripcion: $"Voto en {p.Sesion.Codigo}, punto {p.Orden}: {s.Sentido}.",
            EntidadTipo: "PuntoAgenda", EntidadId: p.Id.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Cierra la sesión: con quórum, cada punto se aprueba si tiene más votos a favor que en contra (y al menos uno a favor).
    /// Los acuerdos se aplican: el acta queda aprobada o rechazada; la propuesta de plazos rige o se rechaza. Sin quórum, los
    /// puntos quedan pendientes para otra sesión.
    /// </summary>
    private static async Task<IResult> Cerrar(Guid id, SolicitudCierre s, HttpContext http, SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora,
        TimeProvider reloj, ServicioNotificaciones avisos, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var sesion = await db.SesionesComite.Include(x => x.Asistencias).Include(x => x.Puntos).ThenInclude(p => p.Votos).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (sesion is null) return Respuestas.NoEncontrado("La sesión");
        if (sesion.Estado != EstadoSesion.Abierta) return Respuestas.Error("Solo se cierra una sesión abierta.", 409);
        var ahora = reloj.GetUtcNow();
        var quorum = await parametros.EnteroAsync(ClavesParametro.ComiteQuorum, 3, ct);
        var presentes = sesion.Asistencias.Where(a => a.Presente).Select(a => a.MiembroId).ToHashSet();
        var hayQuorum = presentes.Count >= quorum;
        var resultados = new List<string>();
        foreach (var p in sesion.Puntos.OrderBy(x => x.Orden))
        {
            var votos = p.Votos.Where(v => presentes.Contains(v.MiembroId)).ToList();
            p.AFavor = votos.Count(v => v.Sentido == SentidoVoto.AFavor);
            p.EnContra = votos.Count(v => v.Sentido == SentidoVoto.EnContra);
            p.Abstenciones = votos.Count(v => v.Sentido == SentidoVoto.Abstencion);
            if (!hayQuorum) { p.Resultado = ResultadoPunto.SinQuorum; continue; }
            p.Acuerdo = $"{sesion.Codigo}-A{p.Orden}";
            var aprobado = p.AFavor > p.EnContra && p.AFavor > 0;
            p.Resultado = aprobado ? ResultadoPunto.Aprobado : ResultadoPunto.Rechazado;
            if (p.ActaId is { } aid)
            {
                var acta = await db.Actas.Include(a => a.Expedientes).Include(a => a.Documentos).FirstAsync(a => a.Id == aid, ct);
                if (acta.Estado != EstadoActa.PorAprobar) continue;
                var errores = aprobado ? await Disposicion.RevalidarAsync(acta, db, ahora, ct) : [];
                if (aprobado && errores.Count > 0)
                {
                    p.Resultado = ResultadoPunto.Rechazado;
                    acta.Estado = EstadoActa.Rechazada; acta.MotivoRechazo = Recortar($"Aprobada en {p.Acuerdo}, pero ya no es válida: {string.Join(" ", errores)}");
                }
                else if (aprobado) acta.Estado = EstadoActa.Aprobada;
                else { acta.Estado = EstadoActa.Rechazada; acta.MotivoRechazo = $"Rechazada por el comité en el acuerdo {p.Acuerdo}."; }
                acta.AprobadoEn = ahora; acta.Acuerdo = p.Acuerdo;
                await avisos.AUsuariosAsync([acta.CreadoPor], new Aviso(acta.Estado == EstadoActa.Aprobada ? "acta.aprobada" : "acta.rechazada",
                    $"Acta {(acta.Estado == EstadoActa.Aprobada ? "aprobada" : "rechazada")}: {acta.Codigo}", $"Acuerdo {p.Acuerdo}.", "/retencion"), null, ct);
                resultados.Add($"{acta.Codigo}: {p.Resultado}");
            }
            else if (p.PropuestaId is { } pid)
            {
                var prop = await db.PropuestasPlazos.Include(x => x.Cambios).FirstAsync(x => x.Id == pid, ct);
                if (prop.Estado != EstadoPropuesta.EnRevision) continue;
                if (aprobado) await PlazosApi.AprobarAsync(db, parametros, prop, p.Acuerdo, yo, ahora, ct);
                else { prop.Estado = EstadoPropuesta.Rechazada; prop.Acuerdo = p.Acuerdo; prop.MotivoRechazo = $"Rechazada por el comité en el acuerdo {p.Acuerdo}."; prop.ResueltaEn = ahora; prop.ResueltaPor = yo; }
                await PlazosApi.RegistrarResolucionAsync(bitacora, avisos, prop, aprobado, yo, ct);
                resultados.Add($"{prop.Codigo}: {p.Resultado}");
            }
        }
        sesion.Estado = EstadoSesion.Cerrada; sesion.CerradaEn = ahora; sesion.CerradaPor = yo; sesion.Observaciones = s.Observaciones?.Trim();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "comite.cierre", Severidad: SeveridadEvento.Media,
            Descripcion: hayQuorum ? $"Cierre de la sesión {sesion.Codigo}: {string.Join("; ", resultados)}." : $"Cierre de la sesión {sesion.Codigo} sin quórum ({presentes.Count} de {quorum}): los puntos quedan pendientes.",
            EntidadTipo: "SesionComite", EntidadId: id.ToString()), ct);
        return Results.Ok(new { hayQuorum, presentes = presentes.Count, quorum });
    }

    private static async Task<IResult> Anular(Guid id, SolicitudMotivo s, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sesion = await db.SesionesComite.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (sesion is null) return Respuestas.NoEncontrado("La sesión");
        if (sesion.Estado is EstadoSesion.Cerrada or EstadoSesion.Anulada) return Respuestas.Error("La sesión ya terminó.", 409);
        sesion.Estado = EstadoSesion.Anulada; sesion.Observaciones = s.Motivo.Trim();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "comite.anulacion", Severidad: SeveridadEvento.Media,
            Descripcion: $"Anulación de la sesión {sesion.Codigo}: {s.Motivo.Trim()}", EntidadTipo: "SesionComite", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Minuta(Guid id, SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var s = await db.SesionesComite.AsNoTracking().Include(x => x.Asistencias).ThenInclude(a => a.Miembro!.Usuario)
            .Include(x => x.Puntos).ThenInclude(p => p.Votos).ThenInclude(v => v.Miembro!.Usuario).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return Respuestas.NoEncontrado("La sesión");
        string Sentido(SentidoVoto v) => v switch { SentidoVoto.AFavor => "a favor", SentidoVoto.EnContra => "en contra", _ => "abstención" };
        string Resultado(ResultadoPunto r) => r switch { ResultadoPunto.Aprobado => "aprobado", ResultadoPunto.Rechazado => "rechazado", ResultadoPunto.SinQuorum => "sin quórum", _ => "pendiente" };
        var pdf = GeneradoresArchivo.Minuta(new DatosMinuta(
            await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa", await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8",
            s.Codigo, s.Tipo == TipoSesion.Ordinaria ? "ordinaria" : "extraordinaria", s.Fecha, s.Lugar, s.Estado.ToString(),
            await parametros.EnteroAsync(ClavesParametro.ComiteQuorum, 3, ct),
            s.Asistencias.OrderBy(a => a.Miembro!.Usuario!.NombreCompleto).Select(a => new AsistenteMinuta(a.Miembro!.Usuario!.NombreCompleto, a.Miembro.Cargo, a.Presente)).ToList(),
            s.Puntos.OrderBy(p => p.Orden).Select(p => new PuntoMinuta(p.Orden, p.Descripcion, Resultado(p.Resultado), p.Acuerdo, p.AFavor, p.EnContra, p.Abstenciones,
                p.Votos.OrderBy(v => v.EmitidoEn).Select(v => new VotoMinuta(v.Miembro!.Usuario!.NombreCompleto, Sentido(v.Sentido), v.Razonamiento)).ToList())).ToList(),
            s.Observaciones, DateTimeOffset.UtcNow, await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC"));
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "comite.minuta", Descripcion: $"Descarga de la minuta de {s.Codigo}.", EntidadTipo: "SesionComite", EntidadId: id.ToString()), ct);
        return Results.File(pdf, "application/pdf", $"minuta-{s.Codigo}.pdf");
    }
}
