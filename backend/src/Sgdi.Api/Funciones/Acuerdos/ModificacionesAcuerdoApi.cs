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
/// Lo que le pasa a un acuerdo después de adoptado: recursos en su contra, acuerdos posteriores que lo modifican o lo dejan sin efecto,
/// corrección de errores materiales (sin perder el texto original) y traslado a otra persona o unidad.
/// </summary>
public static class ModificacionesAcuerdoApi
{
    public sealed record SolicitudRecurso(TipoRecurso Tipo, DateOnly Fecha, [MaxLength(200)] string? Recurrente, [MaxLength(2000)] string? Detalle, Guid? DocumentoId,
        bool SuspendeEjecucion);
    public sealed record SolicitudResolucionRecurso(ResultadoRecurso Resultado, [MaxLength(2000)] string? Resolucion, Guid? DocumentoId, bool ArchivarAcuerdo);
    public sealed record SolicitudRelacion([MaxLength(40)] string? Numero, TipoRelacionAcuerdo Tipo, [MaxLength(500)] string? Nota);
    public sealed record SolicitudCorreccion([MaxLength(200)] string? Titulo, [MaxLength(20000)] string? Texto, [MaxLength(20000)] string? Considerandos,
        [MaxLength(1000)] string? Justificacion);
    public sealed record SolicitudTraslado(Guid DestinoId, [MaxLength(1000)] string? Motivo);
    public sealed record SolicitudResolverTraslado(bool Aprobado, [MaxLength(1000)] string? Motivo);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/acuerdos/{id:guid}").WithTags("Acuerdos");
        g.MapPost("/recursos", RegistrarRecurso).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapPost("/recursos/{rid:guid}/resolucion", ResolverRecurso).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapPost("/relaciones", Relacionar).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapDelete("/relaciones/{rid:guid}", QuitarRelacion).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapPost("/correccion", Corregir).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapPost("/traslados", PedirTraslado).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/traslados/{tid:guid}/resolucion", ResolverTraslado).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
    }

    private static string? Limpio(string? t) => string.IsNullOrWhiteSpace(t) ? null : t.Trim();

    private static async Task VincularSoporteAsync(SgdiDbContext db, Guid acuerdoId, Guid? documentoId, Guid usuarioId, CancellationToken ct)
    {
        if (documentoId is not { } d) return;
        if (!await db.VinculosAcuerdo.AnyAsync(v => v.AcuerdoId == acuerdoId && v.DocumentoId == d && v.Relacion == RelacionVinculo.Soporte, ct))
            db.VinculosAcuerdo.Add(new VinculoAcuerdo { AcuerdoId = acuerdoId, DocumentoId = d, Relacion = RelacionVinculo.Soporte, VinculadoPorId = usuarioId });
    }

    // ---------- Recursos (HU-32) y veto (HU-33) ----------

    private static async Task<IResult> RegistrarRecurso(Guid id, SolicitudRecurso s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, ServicioAcuerdos servicio, CancellationToken ct)
    {
        var (a, amb, error) = await AcuerdosApi.CargarAsync(id, http, db, acceso, bitacora, ct, seguimiento: true);
        if (a is null) return error!;
        if (!amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano registra recursos.", 403);
        if (ReglasAcuerdo.ErrorRecurso(a.Estado) is { } e) return Respuestas.Error(e, 409);
        if (string.IsNullOrWhiteSpace(s.Recurrente)) return Respuestas.Validacion("recurrente", "Indique quién interpone el recurso.");
        if (s.Fecha > await servicio.HoyAsync(ct)) return Respuestas.Validacion("fecha", "La fecha del recurso no puede ser futura.");
        if (s.DocumentoId is { } d && await OrganosApi.VerificarDocumentoAsync(db, acceso, amb.UsuarioId, d, ct) is { } err) return err;
        var recurso = new RecursoAcuerdo
        {
            AcuerdoId = id, Tipo = s.Tipo, Fecha = s.Fecha, Recurrente = s.Recurrente.Trim(), Detalle = Limpio(s.Detalle), DocumentoId = s.DocumentoId,
            SuspendeEjecucion = s.SuspendeEjecucion, RegistradoPorId = amb.UsuarioId,
        };
        db.RecursosAcuerdo.Add(recurso);
        await VincularSoporteAsync(db, id, s.DocumentoId, amb.UsuarioId, ct);
        await db.SaveChangesAsync(ct);
        var nombre = ReglasAcuerdo.NombreRecurso(s.Tipo);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.recurso", Severidad: SeveridadEvento.Media,
            Descripcion: $"Se registró {(s.Tipo == TipoRecurso.Veto ? "un veto" : $"un recurso de {nombre}")} contra el acuerdo {a.Numero}, interpuesto por {recurso.Recurrente}"
                + $"{(s.SuspendeEjecucion ? ", con efecto suspensivo" : "")}.",
            EntidadTipo: "Acuerdo", EntidadId: a.Id.ToString()), ct);
        if (s.SuspendeEjecucion && ReglasAcuerdo.ErrorSuspender(a.Estado) is null)
        {
            var motivo = s.Tipo == TipoRecurso.Veto
                ? $"Veto interpuesto por {recurso.Recurrente} el {s.Fecha:dd/MM/yyyy}."
                : $"Recurso de {nombre} interpuesto por {recurso.Recurrente} el {s.Fecha:dd/MM/yyyy}, con efecto suspensivo.";
            await servicio.SuspenderAsync(a, motivo, amb.UsuarioId, ct);
            recurso.SuspendioAcuerdo = true;
            await db.SaveChangesAsync(ct);
        }
        return Results.Ok(new { recurso.Id, a.Estado });
    }

    private static async Task<IResult> ResolverRecurso(Guid id, Guid rid, SolicitudResolucionRecurso s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, ServicioAcuerdos servicio, TimeProvider reloj, CancellationToken ct)
    {
        var (a, amb, error) = await AcuerdosApi.CargarAsync(id, http, db, acceso, bitacora, ct, seguimiento: true);
        if (a is null) return error!;
        if (!amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano registra la resolución.", 403);
        var r = await db.RecursosAcuerdo.FirstOrDefaultAsync(x => x.Id == rid && x.AcuerdoId == id, ct);
        if (r is null) return Respuestas.NoEncontrado("El recurso");
        if (r.Resultado is not null) return Respuestas.Error("El recurso ya se resolvió.", 409);
        if (string.IsNullOrWhiteSpace(s.Resolucion)) return Respuestas.Validacion("resolucion", "Indique lo que resolvió el órgano.");
        if (ReglasAcuerdo.ErrorArchivarPorRecurso(s.Resultado, s.ArchivarAcuerdo) is { } e) return Respuestas.Validacion("archivarAcuerdo", e);
        if (s.DocumentoId is { } d && await OrganosApi.VerificarDocumentoAsync(db, acceso, amb.UsuarioId, d, ct) is { } err) return err;
        r.Resultado = s.Resultado;
        r.Resolucion = s.Resolucion.Trim();
        r.ResolucionDocumentoId = s.DocumentoId;
        r.ResueltoEn = reloj.GetUtcNow();
        r.ResueltoPorId = amb.UsuarioId;
        await VincularSoporteAsync(db, id, s.DocumentoId, amb.UsuarioId, ct);
        await db.SaveChangesAsync(ct);
        var otros = await db.RecursosAcuerdo.AnyAsync(x => x.AcuerdoId == id && x.Id != rid && x.Resultado == null && x.SuspendeEjecucion, ct);
        var porRecurso = await db.RecursosAcuerdo.AnyAsync(x => x.AcuerdoId == id && x.SuspendioAcuerdo, ct);
        var efecto = ReglasAcuerdo.EfectoDeResolucion(s.Resultado, s.ArchivarAcuerdo, r.SuspendeEjecucion, porRecurso, otros, a.Estado);
        var resultado = s.Resultado switch { ResultadoRecurso.Acogido => "acogido", ResultadoRecurso.AcogidoParcialmente => "acogido parcialmente", _ => "rechazado" };
        var nombre = r.Tipo == TipoRecurso.Veto ? "veto" : $"recurso de {ReglasAcuerdo.NombreRecurso(r.Tipo)}";
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.recurso_resuelto", Severidad: SeveridadEvento.Media,
            Descripcion: $"Se resolvió el {nombre} contra el acuerdo {a.Numero}: {resultado}. {r.Resolucion}", EntidadTipo: "Acuerdo", EntidadId: a.Id.ToString()), ct);
        switch (efecto)
        {
            case EfectoResolucion.Reactivar:
                await servicio.ReactivarAsync(a, $"El {nombre} se resolvió: {resultado}.", amb.UsuarioId, ct);
                break;
            case EfectoResolucion.Archivar:
                await servicio.ArchivarSinEfectoAsync(a, $"El órgano acogió el {nombre}.", amb.UsuarioId, ct);
                break;
        }
        return Results.Ok(new { a.Estado, efecto = efecto.ToString() });
    }

    // ---------- Acuerdos que modifican, aclaran, revocan o derogan otros (HU-34) ----------

    private static async Task<IResult> Relacionar(Guid id, SolicitudRelacion s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, ServicioAcuerdos servicio, CancellationToken ct)
    {
        var (a, amb, error) = await AcuerdosApi.CargarAsync(id, http, db, acceso, bitacora, ct);
        if (a is null) return error!;
        if (!amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano relaciona acuerdos.", 403);
        if (string.IsNullOrWhiteSpace(s.Numero)) return Respuestas.Validacion("numero", "Indique el número del acuerdo anterior.");
        var numero = s.Numero.Trim().ToUpperInvariant();
        var anterior = await amb.Filtrar(db.Acuerdos, db).FirstOrDefaultAsync(x => x.Numero == numero, ct);
        if (anterior is null) return Respuestas.Validacion("numero", $"No hay un acuerdo {numero} que usted pueda consultar.");
        if (ReglasAcuerdo.ErrorRelacion(s.Tipo, a.Id, anterior.Id, a.Estado, a.Firme) is { } e) return Respuestas.Error(e, 409);
        if (ReglasAcuerdo.DejaSinEfecto(s.Tipo) && !amb.EsSecretaria(anterior.OrganoId))
            return Respuestas.Error("Para dejar sin efecto el otro acuerdo hay que ser Secretaría también de su órgano.", 403);
        if (await db.RelacionesAcuerdo.AnyAsync(x => x.AcuerdoId == a.Id && x.AnteriorId == anterior.Id || x.AcuerdoId == anterior.Id && x.AnteriorId == a.Id, ct))
            return Respuestas.Validacion("numero", "Los dos acuerdos ya están relacionados.");
        db.RelacionesAcuerdo.Add(new RelacionAcuerdo { AcuerdoId = a.Id, AnteriorId = anterior.Id, Tipo = s.Tipo, Nota = Limpio(s.Nota), CreadoPorId = amb.UsuarioId });
        await db.SaveChangesAsync(ct);
        var verbo = s.Tipo switch
        {
            TipoRelacionAcuerdo.Modifica => "modifica", TipoRelacionAcuerdo.Aclara => "aclara", TipoRelacionAcuerdo.Revoca => "revoca", _ => "deroga",
        };
        foreach (var (entidad, texto) in new[] { (a.Id, $"El acuerdo {a.Numero} {verbo} el acuerdo {anterior.Numero}."), (anterior.Id, $"El acuerdo {anterior.Numero} queda afectado: el acuerdo {a.Numero} lo {verbo}.") })
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.relacionado", Descripcion: texto, EntidadTipo: "Acuerdo", EntidadId: entidad.ToString()), ct);
        var archivado = false;
        if (ReglasAcuerdo.EstadoTrasRelacion(s.Tipo, anterior.Estado) is not null)
        {
            await servicio.ArchivarSinEfectoAsync(anterior, $"Lo {(s.Tipo == TipoRelacionAcuerdo.Revoca ? "revocó" : "derogó")} el acuerdo {a.Numero}.", amb.UsuarioId, ct);
            archivado = true;
        }
        return Results.Ok(new { anterior = anterior.Numero, archivado });
    }

    private static async Task<IResult> QuitarRelacion(Guid id, Guid rid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        CancellationToken ct)
    {
        var (a, amb, error) = await AcuerdosApi.CargarAsync(id, http, db, acceso, bitacora, ct);
        if (a is null) return error!;
        if (!amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano quita relaciones.", 403);
        var r = await db.RelacionesAcuerdo.FirstOrDefaultAsync(x => x.Id == rid && (x.AcuerdoId == id || x.AnteriorId == id), ct);
        if (r is null) return Respuestas.NoEncontrado("La relación");
        if (ReglasAcuerdo.DejaSinEfecto(r.Tipo))
            return Respuestas.Error("Una revocatoria o derogatoria ya aplicada no se quita. Si fue un error, regístrelo con un acuerdo nuevo.", 409);
        db.RelacionesAcuerdo.Remove(r);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.relacion_quitada", Descripcion: $"Se quitó una relación del acuerdo {a.Numero}.",
            EntidadTipo: "Acuerdo", EntidadId: a.Id.ToString()), ct);
        return Results.NoContent();
    }

    // ---------- Corrección de errores materiales (HU-35) ----------

    private static async Task<IResult> Corregir(Guid id, SolicitudCorreccion s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, ServicioAcuerdos servicio, CancellationToken ct)
    {
        var (a, amb, error) = await AcuerdosApi.CargarAsync(id, http, db, acceso, bitacora, ct, seguimiento: true);
        if (a is null) return error!;
        if (!amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano corrige acuerdos.", 403);
        if (ReglasAcuerdo.ErrorCorreccion(a.Estado) is { } e) return Respuestas.Error(e, 409);
        if (string.IsNullOrWhiteSpace(s.Titulo)) return Respuestas.Validacion("titulo", "El título no puede quedar vacío.");
        if (string.IsNullOrWhiteSpace(s.Texto)) return Respuestas.Validacion("texto", "El texto no puede quedar vacío.");
        if (string.IsNullOrWhiteSpace(s.Justificacion)) return Respuestas.Validacion("justificacion", "Indique cuál es el error material y quién lo advirtió.");
        var titulo = s.Titulo.Trim();
        var texto = s.Texto.Trim();
        var considerandos = Limpio(s.Considerandos);
        if (titulo == a.Titulo && texto == a.Texto && considerandos == a.Considerandos) return Respuestas.Validacion("texto", "No hay cambios que guardar.");
        db.VersionesAcuerdo.Add(new VersionAcuerdo
        {
            AcuerdoId = id, Version = a.Version, Titulo = a.Titulo, Texto = a.Texto, Considerandos = a.Considerandos, Justificacion = s.Justificacion.Trim(),
            CorregidoPorId = amb.UsuarioId,
        });
        a.Titulo = titulo; a.Texto = texto; a.Considerandos = considerandos;
        a.Version++;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.corregido", Severidad: SeveridadEvento.Media,
            Descripcion: $"Se corrigió un error material del acuerdo {a.Numero}; queda en la versión {a.Version}. Justificación: {s.Justificacion.Trim()}",
            EntidadTipo: "Acuerdo", EntidadId: a.Id.ToString()), ct);
        await servicio.AvisarResponsablesAsync(a, new Aviso("acuerdo.corregido", $"Acuerdo {a.Numero} corregido",
            $"Se corrigió un error material del texto (versión {a.Version}). La versión anterior sigue disponible en la ficha.", $"/acuerdos/{a.Id}"), amb.UsuarioId, ct);
        return Results.Ok(new { a.Version });
    }

    // ---------- Traslado a otra persona o unidad (HU-16) ----------

    private static async Task<IResult> PedirTraslado(Guid id, SolicitudTraslado s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        var (a, amb, error) = await AcuerdosApi.CargarAsync(id, http, db, acceso, bitacora, ct);
        if (a is null) return error!;
        var mia = await db.AsignacionesAcuerdo.FirstOrDefaultAsync(x => x.AcuerdoId == id && x.Activa && x.UsuarioId == amb.UsuarioId, ct);
        if (mia is null) return Respuestas.Error("Solo un responsable del acuerdo lo traslada.", 403);
        if (!ReglasAcuerdo.Activos.Contains(a.Estado)) return Respuestas.Error("Solo se trasladan acuerdos en curso.", 409);
        if (string.IsNullOrWhiteSpace(s.Motivo)) return Respuestas.Validacion("motivo", "Indique por qué el acuerdo le corresponde a otra persona.");
        var destino = await db.Usuarios.AsNoTracking().FirstOrDefaultAsync(u => u.Id == s.DestinoId && u.Activo, ct);
        if (destino is null) return Respuestas.Validacion("destinoId", "La persona no existe o está inactiva.");
        if (destino.Id == amb.UsuarioId) return Respuestas.Validacion("destinoId", "Elija a otra persona.");
        if (!await AmbitoAcuerdos.ConAcceso(db, reloj.GetUtcNow()).AnyAsync(x => x == destino.Id, ct))
            return Respuestas.Validacion("destinoId", AmbitoAcuerdos.SinAcceso(destino.NombreCompleto));
        if (await db.AsignacionesAcuerdo.AnyAsync(x => x.AcuerdoId == id && x.Activa && x.UsuarioId == destino.Id, ct))
            return Respuestas.Validacion("destinoId", "Esa persona ya es responsable del acuerdo.");
        if (await db.TrasladosAcuerdo.AnyAsync(x => x.AcuerdoId == id && x.Estado == EstadoTraslado.Pendiente, ct))
            return Respuestas.Error("Ya hay un traslado esperando la decisión de la Secretaría.", 409);
        var t = new TrasladoAcuerdo
        {
            AcuerdoId = id, SolicitanteId = amb.UsuarioId, DestinoId = destino.Id, UnidadOrigenId = mia.UnidadId, UnidadDestinoId = destino.UnidadId, Motivo = s.Motivo.Trim(),
        };
        db.TrasladosAcuerdo.Add(t);
        if (ReglasAcuerdo.TrasladoDirecto(mia.UnidadId, destino.UnidadId))
        {
            t.Estado = EstadoTraslado.Aprobado; t.ResueltoPorId = amb.UsuarioId; t.ResueltoEn = reloj.GetUtcNow();
            await AplicarAsync(db, a, t, mia, destino.Id, destino.UnidadId, amb.UsuarioId, avisos, bitacora, reloj, ct);
            return Results.Ok(new { aplicado = true });
        }
        await db.SaveChangesAsync(ct);
        await avisos.AUsuariosAsync(await AmbitoAcuerdos.SecretariaDeAsync(db, a.OrganoId, ct), new Aviso("acuerdo.traslado", $"Traslado solicitado: {a.Numero}",
            $"Se pide trasladar el acuerdo a {destino.NombreCompleto}, de otra unidad. Motivo: {t.Motivo}", $"/acuerdos/{a.Id}"), amb.UsuarioId, ct);
        return Results.Ok(new { aplicado = false });
    }

    private static async Task<IResult> ResolverTraslado(Guid id, Guid tid, SolicitudResolverTraslado s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        var (a, amb, error) = await AcuerdosApi.CargarAsync(id, http, db, acceso, bitacora, ct);
        if (a is null) return error!;
        if (!amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano resuelve traslados.", 403);
        var t = await db.TrasladosAcuerdo.FirstOrDefaultAsync(x => x.Id == tid && x.AcuerdoId == id, ct);
        if (t is null) return Respuestas.NoEncontrado("El traslado");
        if (t.Estado != EstadoTraslado.Pendiente) return Respuestas.Error("El traslado ya se resolvió.", 409);
        if (!s.Aprobado && string.IsNullOrWhiteSpace(s.Motivo)) return Respuestas.Validacion("motivo", "Indique por qué se rechaza.");
        t.ResueltoPorId = amb.UsuarioId; t.ResueltoEn = reloj.GetUtcNow(); t.MotivoResolucion = Limpio(s.Motivo);
        if (s.Aprobado)
        {
            var origen = await db.AsignacionesAcuerdo.FirstOrDefaultAsync(x => x.AcuerdoId == id && x.Activa && x.UsuarioId == t.SolicitanteId, ct);
            var destino = await db.Usuarios.AsNoTracking().FirstOrDefaultAsync(u => u.Id == t.DestinoId && u.Activo, ct);
            if (origen is null) return Respuestas.Error("Quien pidió el traslado ya no es responsable del acuerdo.", 409);
            if (destino is null) return Respuestas.Error("La persona de destino ya no está activa.", 409);
            if (!ReglasAcuerdo.Activos.Contains(a.Estado)) return Respuestas.Error("El acuerdo ya no está en curso.", 409);
            t.Estado = EstadoTraslado.Aprobado;
            await AplicarAsync(db, a, t, origen, destino.Id, destino.UnidadId, amb.UsuarioId, avisos, bitacora, reloj, ct);
        }
        else
        {
            t.Estado = EstadoTraslado.Rechazado;
            await db.SaveChangesAsync(ct);
        }
        await avisos.AUsuariosAsync([t.SolicitanteId], new Aviso("acuerdo.traslado_resuelto", $"Traslado {(s.Aprobado ? "aprobado" : "rechazado")}: {a.Numero}",
            s.Aprobado ? "La Secretaría aprobó el traslado: el acuerdo ya no está a su cargo." : $"Sigue a su cargo. Motivo: {t.MotivoResolucion}", $"/acuerdos/{a.Id}"),
            amb.UsuarioId, ct);
        return Results.NoContent();
    }

    /// <summary>Pasa la responsabilidad de la asignación de origen a la persona de destino (conserva si era principal) y le avisa.</summary>
    private static async Task AplicarAsync(SgdiDbContext db, Acuerdo a, TrasladoAcuerdo t, AsignacionAcuerdo origen, Guid destinoId, Guid? unidadDestino, Guid actor,
        ServicioNotificaciones avisos, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        origen.Activa = false;
        var ya = await db.AsignacionesAcuerdo.FirstOrDefaultAsync(x => x.AcuerdoId == a.Id && x.Activa && x.UsuarioId == destinoId, ct);
        if (ya is not null) ya.Principal |= origen.Principal;
        else
            db.AsignacionesAcuerdo.Add(new AsignacionAcuerdo
            {
                AcuerdoId = a.Id, UsuarioId = destinoId, UnidadId = unidadDestino, Principal = origen.Principal, NotificadoEn = a.ComunicadoEn is null ? null : reloj.GetUtcNow(),
            });
        await db.SaveChangesAsync(ct);
        var nombres = await db.Usuarios.AsNoTracking().Where(u => u.Id == t.SolicitanteId || u.Id == destinoId).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.trasladado", Severidad: SeveridadEvento.Media,
            Descripcion: $"El acuerdo {a.Numero} pasó de {nombres.GetValueOrDefault(t.SolicitanteId)} a {nombres.GetValueOrDefault(destinoId)}. Motivo: {t.Motivo}",
            EntidadTipo: "Acuerdo", EntidadId: a.Id.ToString()), ct);
        if (a.ComunicadoEn is not null)
            await avisos.AUsuariosAsync([destinoId], new Aviso("acuerdo.asignado", $"Acuerdo {a.Numero} asignado",
                $"Se le trasladó el acuerdo. {ServicioAcuerdos.TituloSeguro(a)}{(a.VenceEn is { } v ? $" Vence el {v:dd/MM/yyyy}." : "")}", $"/acuerdos/{a.Id}", ForzarCorreo: true),
                actor, ct);
    }
}
