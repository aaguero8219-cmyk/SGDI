using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>
/// Acuerdos de seguimiento periódico (HU-17): la Secretaría programa los informes (periodicidad y fin) y cada uno tiene su propio
/// vencimiento, estado y evidencia. El acuerdo vence con el próximo informe que falta, así que los avisos, el semáforo y el escalamiento
/// de siempre aplican a cada entrega. Aquí también está retirar un acuerdo del portal de transparencia con justificación (HU-31).
/// </summary>
public static class SeguimientoPeriodicoApi
{
    public sealed record SolicitudPeriodicidad(Periodicidad Periodicidad, DateOnly? Fin);
    public sealed record SolicitudInforme([MaxLength(2000)] string? Comentario, Guid? DocumentoId);
    public sealed record SolicitudRevisionInforme(bool Aceptado, [MaxLength(1000)] string? Observacion);
    public sealed record SolicitudPortal(bool Retirar, [MaxLength(1000)] string? Motivo);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/acuerdos/{id:guid}").WithTags("Acuerdos");
        g.MapPost("/periodicidad", Programar).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapPost("/informes/{iid:guid}", Presentar).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/informes/{iid:guid}/revision", Revisar).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapPost("/portal", Portal).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
    }

    private static string? Limpio(string? t) => string.IsNullOrWhiteSpace(t) ? null : t.Trim();

    /// <summary>Vencimiento y avance del acuerdo según sus informes. Si el vencimiento cambia, los avisos automáticos vuelven a empezar.</summary>
    internal static bool Sincronizar(Acuerdo a, IReadOnlyCollection<InformePeriodico> informes)
    {
        if (ReglasAcuerdo.ProximoInforme(informes.Select(x => (x.Vence, x.Estado))) is { } proximo && proximo != a.VenceEn)
        {
            a.VenceEn = proximo;
            a.UltimoAvisoAutomatico = null;
            a.EscaladoEn = null;
        }
        a.Avance = ReglasAcuerdo.AvanceInformes(informes.Count(x => x.Estado == EstadoInforme.Aceptado), informes.Count);
        return ReglasAcuerdo.InformesCompletos(informes.Select(x => x.Estado).ToList());
    }

    private static async Task<IResult> Programar(Guid id, SolicitudPeriodicidad s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, ServicioAcuerdos servicio, ServicioNotificaciones avisos, CancellationToken ct)
    {
        var (a, amb, error) = await AcuerdosApi.CargarAsync(id, http, db, acceso, bitacora, ct, seguimiento: true);
        if (a is null) return error!;
        if (!amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano programa los informes.", 403);
        if (s.Fin is not { } fin) return Respuestas.Validacion("fin", "Indique hasta cuándo se presentan informes.");
        var hoy = await servicio.HoyAsync(ct);
        var informes = await db.InformesPeriodicos.Where(x => x.AcuerdoId == id).OrderBy(x => x.Numero).ToListAsync(ct);
        // Se conserva lo que ya tiene historia (presentado, aceptado, devuelto) y lo pendiente ya vencido: se debe igual.
        var conservados = informes.Where(x => x.Estado != EstadoInforme.Pendiente || x.Vence < hoy).ToList();
        var inicio = conservados.Count > 0 ? conservados.Max(x => x.Vence) : hoy;
        if (ReglasAcuerdo.ErrorPeriodicidad(a.Tipo, a.Estado, s.Periodicidad, inicio, fin) is { } e)
            return e.StartsWith("Con esa", StringComparison.Ordinal) || e.StartsWith("El seguimiento", StringComparison.Ordinal) ? Respuestas.Validacion("fin", e) : Respuestas.Error(e, 409);
        var fechas = ReglasAcuerdo.FechasInformes(inicio, s.Periodicidad, fin, await servicio.FeriadosAsync(ct)).Where(d => d >= hoy).ToList();
        if (fechas.Count == 0) return Respuestas.Validacion("fin", "Con esa fecha de fin no queda ningún informe por programar.");
        db.InformesPeriodicos.RemoveRange(informes.Except(conservados));
        await db.SaveChangesAsync(ct);
        var numero = conservados.Count > 0 ? conservados.Max(x => x.Numero) : 0;
        var nuevos = fechas.Select(f => new InformePeriodico { AcuerdoId = id, Numero = ++numero, Vence = f }).ToList();
        db.InformesPeriodicos.AddRange(nuevos);
        a.Periodicidad = s.Periodicidad;
        a.FinPeriodicidad = fin;
        a.PlazoTipo = PlazoAcuerdo.FechaFija;
        a.FechaFija = fin;
        a.VenceOriginal = fin;
        Sincronizar(a, [.. conservados, .. nuevos]);
        await db.SaveChangesAsync(ct);
        var periodo = ReglasAcuerdo.NombrePeriodicidad(s.Periodicidad);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.periodicidad", Severidad: SeveridadEvento.Info,
            Descripcion: $"Se programaron {nuevos.Count} informes de seguimiento {periodo} del acuerdo {a.Numero}, hasta el {fin:dd/MM/yyyy}.",
            EntidadTipo: "Acuerdo", EntidadId: a.Id.ToString()), ct);
        var responsables = await db.AsignacionesAcuerdo.Where(x => x.AcuerdoId == id && x.Activa).Select(x => x.UsuarioId).ToListAsync(ct);
        await avisos.AUsuariosAsync(responsables, new Aviso("acuerdo.informes_programados", $"Informes {periodo}es del acuerdo {a.Numero}",
            $"{ServicioAcuerdos.TituloSeguro(a)} Presente un informe {periodo} hasta el {fin:dd/MM/yyyy}. El primero vence el {nuevos[0].Vence:dd/MM/yyyy}.",
            $"/acuerdos/{a.Id}"), amb.UsuarioId, ct);
        return Results.Ok(new { informes = nuevos.Count, proximo = a.VenceEn });
    }

    private static async Task<IResult> Presentar(Guid id, Guid iid, SolicitudInforme s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        var (a, amb, error) = await AcuerdosApi.CargarAsync(id, http, db, acceso, bitacora, ct, seguimiento: true);
        if (a is null) return error!;
        var asignacion = await db.AsignacionesAcuerdo.FirstOrDefaultAsync(x => x.AcuerdoId == id && x.Activa && x.UsuarioId == amb.UsuarioId, ct);
        if (asignacion is null && !amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo los responsables presentan los informes.", 403);
        if (!ReglasAcuerdo.Activos.Contains(a.Estado)) return Respuestas.Error("El acuerdo no está en curso.", 409);
        var informes = await db.InformesPeriodicos.Where(x => x.AcuerdoId == id).ToListAsync(ct);
        var inf = informes.FirstOrDefault(x => x.Id == iid);
        if (inf is null) return Respuestas.NoEncontrado("El informe");
        if (ReglasAcuerdo.ErrorPresentarInforme(inf.Estado) is { } e) return Respuestas.Error(e, 409);
        if (ReglasAcuerdo.ErrorOrdenInforme(inf.Numero, informes.Select(x => (x.Numero, x.Estado))) is { } orden) return Respuestas.Error(orden, 409);
        if (string.IsNullOrWhiteSpace(s.Comentario) && s.DocumentoId is null) return Respuestas.Validacion("comentario", "Escriba el informe o adjunte el documento.");
        if (s.DocumentoId is { } d)
        {
            if (await OrganosApi.VerificarDocumentoAsync(db, acceso, amb.UsuarioId, d, ct) is { } err) return err;
            if (!await db.VinculosAcuerdo.AnyAsync(v => v.AcuerdoId == id && v.DocumentoId == d && v.Relacion == RelacionVinculo.Evidencia, ct))
                db.VinculosAcuerdo.Add(new VinculoAcuerdo { AcuerdoId = id, DocumentoId = d, Relacion = RelacionVinculo.Evidencia, VinculadoPorId = amb.UsuarioId });
        }
        var ahora = reloj.GetUtcNow();
        inf.Estado = EstadoInforme.Presentado;
        inf.Comentario = Limpio(s.Comentario);
        inf.DocumentoId = s.DocumentoId;
        inf.PresentadoEn = ahora;
        inf.PresentadoPorId = amb.UsuarioId;
        if (a.Estado == EstadoAcuerdo.PorIniciar) a.Estado = EstadoAcuerdo.EnProceso;
        if (asignacion is not null) asignacion.AcuseEn ??= ahora;
        Sincronizar(a, informes);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.informe_presentado", Severidad: SeveridadEvento.Info,
            Descripcion: $"Se presentó el informe {inf.Numero} (vence el {inf.Vence:dd/MM/yyyy}) del acuerdo {a.Numero}.{(inf.Comentario is { } c ? $" Informe: {(c.Length > 500 ? c[..500] + "…" : c)}" : "")}",
            EntidadTipo: "Acuerdo", EntidadId: a.Id.ToString()), ct);
        await avisos.AUsuariosAsync(await AmbitoAcuerdos.SecretariaDeAsync(db, a.OrganoId, ct), new Aviso("acuerdo.informe_presentado",
            $"Informe {inf.Numero} del acuerdo {a.Numero}", "El responsable presentó el informe periódico. Revíselo y acéptelo o devuélvalo.", $"/acuerdos/{a.Id}"),
            amb.UsuarioId, ct);
        return Results.Ok(new { a.Estado, a.Avance, a.VenceEn });
    }

    private static async Task<IResult> Revisar(Guid id, Guid iid, SolicitudRevisionInforme s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        var (a, amb, error) = await AcuerdosApi.CargarAsync(id, http, db, acceso, bitacora, ct, seguimiento: true);
        if (a is null) return error!;
        if (!amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano revisa los informes.", 403);
        var informes = await db.InformesPeriodicos.Where(x => x.AcuerdoId == id).ToListAsync(ct);
        var inf = informes.FirstOrDefault(x => x.Id == iid);
        if (inf is null) return Respuestas.NoEncontrado("El informe");
        if (inf.Estado != EstadoInforme.Presentado) return Respuestas.Error("Ese informe no está esperando revisión.", 409);
        if (!s.Aceptado && string.IsNullOrWhiteSpace(s.Observacion)) return Respuestas.Validacion("observacion", "Indique qué falta en el informe.");
        var ahora = reloj.GetUtcNow();
        inf.Estado = s.Aceptado ? EstadoInforme.Aceptado : EstadoInforme.Devuelto;
        inf.Observacion = Limpio(s.Observacion);
        inf.RevisadoEn = ahora;
        inf.RevisadoPorId = amb.UsuarioId;
        var completo = Sincronizar(a, informes);
        if (completo && ReglasAcuerdo.Activos.Contains(a.Estado))
        {
            a.Estado = EstadoAcuerdo.Cumplido;
            a.CumplidoEn = ahora;
            a.Avance = 100;
        }
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.informe_revisado", Severidad: SeveridadEvento.Info,
            Descripcion: s.Aceptado ? $"Se aceptó el informe {inf.Numero} del acuerdo {a.Numero}." : $"Se devolvió el informe {inf.Numero} del acuerdo {a.Numero}: {inf.Observacion}",
            EntidadTipo: "Acuerdo", EntidadId: a.Id.ToString()), ct);
        if (a.Estado == EstadoAcuerdo.Cumplido && completo)
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.cumplido", Severidad: SeveridadEvento.Media,
                Descripcion: $"El acuerdo {a.Numero} quedó cumplido: se aceptaron sus {informes.Count} informes periódicos.", EntidadTipo: "Acuerdo", EntidadId: a.Id.ToString()), ct);
        var responsables = await db.AsignacionesAcuerdo.Where(x => x.AcuerdoId == id && x.Activa).Select(x => x.UsuarioId).ToListAsync(ct);
        await avisos.AUsuariosAsync(responsables, s.Aceptado
            ? new Aviso("acuerdo.informe_revisado", $"Informe {inf.Numero} aceptado: {a.Numero}",
                completo ? "Se aceptó el último informe: el acuerdo quedó cumplido." : $"La Secretaría aceptó el informe.{(a.VenceEn is { } v ? $" El próximo vence el {v:dd/MM/yyyy}." : "")}",
                $"/acuerdos/{a.Id}")
            : new Aviso("acuerdo.informe_revisado", $"Informe {inf.Numero} devuelto: {a.Numero}", $"Corrija y vuelva a presentarlo. Observación: {inf.Observacion}",
                $"/acuerdos/{a.Id}", ForzarCorreo: true), amb.UsuarioId, ct);
        return Results.Ok(new { a.Estado, a.Avance, cumplido = completo });
    }

    private static async Task<IResult> Portal(Guid id, SolicitudPortal s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var (a, amb, error) = await AcuerdosApi.CargarAsync(id, http, db, acceso, bitacora, ct, seguimiento: true);
        if (a is null) return error!;
        if (!amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano decide qué se publica.", 403);
        if (ReglasAcuerdo.ErrorPortal(s.Retirar, a.RetiradoDelPortal) is { } e) return Respuestas.Error(e, 409);
        if (s.Retirar && string.IsNullOrWhiteSpace(s.Motivo)) return Respuestas.Validacion("motivo", "Indique por qué se retira del portal (por ejemplo, la resolución que lo ordena).");
        a.RetiradoDelPortal = s.Retirar;
        a.MotivoRetiroPortal = s.Retirar ? s.Motivo!.Trim() : null;
        a.RetiradoDelPortalEn = s.Retirar ? reloj.GetUtcNow() : null;
        a.RetiradoDelPortalPorId = s.Retirar ? amb.UsuarioId : null;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, s.Retirar ? "acuerdo.portal_retirado" : "acuerdo.portal_republicado",
            Severidad: SeveridadEvento.Media,
            Descripcion: s.Retirar ? $"Se retiró del portal de transparencia el acuerdo {a.Numero}. Justificación: {a.MotivoRetiroPortal}"
                : $"Se volvió a publicar en el portal de transparencia el acuerdo {a.Numero}{(Limpio(s.Motivo) is { } m ? $". Nota: {m}" : "")}.",
            EntidadTipo: "Acuerdo", EntidadId: a.Id.ToString()), ct);
        return Results.NoContent();
    }
}
