using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Busqueda;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Firmas;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>Datos para registrar un acuerdo (a mano o al aceptar un borrador extraído por la IA).</summary>
public sealed record DatosAcuerdo(Guid OrganoId, Guid SesionId, string Articulo, string Titulo, string Texto, string? Considerandos, TipoAcuerdo Tipo, Guid? TemaId,
    int? VotosFavor, int? VotosContra, string? VotantesContra, AprobacionAcuerdo Aprobacion, PlazoAcuerdo PlazoTipo, int? PlazoDias, DateOnly? FechaFija,
    string NivelAcceso, Guid? ResponsableId, IReadOnlyList<Guid>? Corresponsables, OrigenAcuerdo Origen = OrigenAcuerdo.Manual, Guid? ImportacionId = null);

/// <summary>Operaciones del ciclo de vida que comparten la API, la importación de actas y la revisión periódica.</summary>
public sealed class ServicioAcuerdos(SgdiDbContext db, ServicioNotificaciones avisos, ServicioAlmacenamiento almacenamiento, ServicioFirma firmas, FirmaPades pades,
    ServicioConsecutivos consecutivos, IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, ILogger<ServicioAcuerdos> log)
{
    private static readonly string[] NivelesValidos = [NivelesAcceso.Publico, NivelesAcceso.Interno, NivelesAcceso.Confidencial, NivelesAcceso.Restringido];

    public Task<DateOnly> HoyAsync(CancellationToken ct) => SolicitudesApi.HoyAsync(parametros, reloj, ct);

    public async Task<IReadOnlyCollection<Feriado>> FeriadosAsync(CancellationToken ct) => await db.Feriados.AsNoTracking().ToListAsync(ct);

    /// <summary>Valida y registra. Devuelve el acuerdo o el campo y el error.</summary>
    public async Task<(Acuerdo? Acuerdo, string? Campo, string? Error)> RegistrarAsync(DatosAcuerdo d, Guid usuarioId, CancellationToken ct)
    {
        var organo = await db.OrganosColegiados.AsNoTracking().FirstOrDefaultAsync(o => o.Id == d.OrganoId && o.Activo, ct);
        if (organo is null) return (null, "organoId", "El órgano no existe o está inactivo.");
        var sesion = await db.SesionesOrgano.AsNoTracking().FirstOrDefaultAsync(s => s.Id == d.SesionId && s.OrganoId == d.OrganoId, ct);
        if (sesion is null) return (null, "sesionId", "Elija una sesión de este órgano.");
        if (string.IsNullOrWhiteSpace(d.Articulo)) return (null, "articulo", "Indique el artículo.");
        if (string.IsNullOrWhiteSpace(d.Titulo)) return (null, "titulo", "Indique el título.");
        if (string.IsNullOrWhiteSpace(d.Texto)) return (null, "texto", "Indique el texto del acuerdo.");
        if (!NivelesValidos.Contains(d.NivelAcceso)) return (null, "nivelAcceso", "Nivel de acceso no válido.");
        if (d.VotosFavor < 0 || d.VotosContra < 0) return (null, "votosFavor", "Los votos no pueden ser negativos.");
        if (d.TemaId is { } tema && !await db.TemasAcuerdo.AnyAsync(t => t.Id == tema && t.Activo, ct)) return (null, "temaId", "El tema no existe.");
        var hoy = await HoyAsync(ct);
        if (ReglasAcuerdo.GeneraTareas(d.Tipo))
        {
            if (d.PlazoTipo == PlazoAcuerdo.FechaFija && (d.FechaFija is not { } f || f < hoy)) return (null, "fechaFija", "Indique una fecha de vencimiento futura.");
            if (d.PlazoTipo == PlazoAcuerdo.DiasHabiles && d.PlazoDias is < 1 or > 365) return (null, "plazoDias", "El plazo va de 1 a 365 días hábiles.");
        }
        var responsables = new List<Guid>();
        if (d.ResponsableId is { } r) responsables.Add(r);
        foreach (var c in d.Corresponsables ?? []) if (!responsables.Contains(c)) responsables.Add(c);
        var usuarios = await db.Usuarios.AsNoTracking().Where(u => responsables.Contains(u.Id) && u.Activo).Select(u => new { u.Id, u.UnidadId, u.NombreCompleto }).ToListAsync(ct);
        if (usuarios.Count != responsables.Count) return (null, "responsableId", "Alguna de las personas responsables no existe o está inactiva.");
        var conAcceso = await AmbitoAcuerdos.ConAcceso(db, reloj.GetUtcNow()).Where(x => responsables.Contains(x)).Distinct().ToListAsync(ct);
        if (usuarios.FirstOrDefault(u => !conAcceso.Contains(u.Id)) is { } sin) return (null, "responsableId", AmbitoAcuerdos.SinAcceso(sin.NombreCompleto));
        if (responsables.Count > 0 && !ReglasAcuerdo.GeneraTareas(d.Tipo)) return (null, "responsableId", "Este tipo de acuerdo no genera tareas: no lleva responsable.");

        var numero = ReglasAcuerdo.Numero(organo.Codigo, d.Articulo, sesion.Numero, sesion.Fecha);
        if (await db.Acuerdos.AnyAsync(a => a.Numero == numero, ct)) return (null, "articulo", $"Ya existe el acuerdo {numero}.");
        var ahora = reloj.GetUtcNow();
        // Si el acta de la sesión ya se aprobó, el acuerdo ordinario también está en firme.
        var aprobacion = d.Aprobacion;
        var firme = ReglasAcuerdo.FirmeAlAprobarse(aprobacion) || sesion.ActaAprobada;
        var a = new Acuerdo
        {
            Numero = numero, OrganoId = organo.Id, SesionId = sesion.Id, Articulo = d.Articulo.Trim(), Titulo = d.Titulo.Trim(), Texto = d.Texto.Trim(),
            Considerandos = string.IsNullOrWhiteSpace(d.Considerandos) ? null : d.Considerandos.Trim(), Tipo = d.Tipo, TemaId = d.TemaId,
            VotosFavor = d.VotosFavor, VotosContra = d.VotosContra, VotantesContra = string.IsNullOrWhiteSpace(d.VotantesContra) ? null : d.VotantesContra.Trim(),
            Aprobacion = aprobacion, Firme = firme, FirmeEn = firme ? ahora : null,
            Estado = firme ? ReglasAcuerdo.EstadoAlQuedarFirme(d.Tipo) : EstadoAcuerdo.PendienteFirmeza,
            PlazoTipo = ReglasAcuerdo.GeneraTareas(d.Tipo) ? d.PlazoTipo : PlazoAcuerdo.SinPlazo,
            PlazoDias = d.PlazoTipo == PlazoAcuerdo.DiasHabiles ? d.PlazoDias ?? organo.PlazoDiasDefecto : null,
            FechaFija = d.PlazoTipo == PlazoAcuerdo.FechaFija ? d.FechaFija : null,
            NivelAcceso = d.NivelAcceso, Origen = d.Origen, ImportacionId = d.ImportacionId, CreadoPorId = usuarioId,
        };
        db.Acuerdos.Add(a);
        foreach (var u in usuarios.OrderBy(u => u.Id != d.ResponsableId))
            db.AsignacionesAcuerdo.Add(new AsignacionAcuerdo { AcuerdoId = a.Id, UsuarioId = u.Id, UnidadId = u.UnidadId, Principal = u.Id == d.ResponsableId });
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.registro", Severidad: SeveridadEvento.Media,
            Descripcion: $"Registro del acuerdo {a.Numero} ({(d.Origen == OrigenAcuerdo.Ia ? "desde un acta con IA, revisado por una persona" : "manual")}).",
            EntidadTipo: "Acuerdo", EntidadId: a.Id.ToString()), ct);
        if (a.Estado == EstadoAcuerdo.EnFirme && usuarios.Count > 0) await ComunicarAsync(a.Id, usuarioId, null, ct);
        return (a, null, null);
    }

    /// <summary>
    /// Comunica el acuerdo: el plazo empieza a correr, cada responsable recibe un aviso en su bandeja y por correo, y se emite el
    /// oficio de comunicación en el expediente del acuerdo. El oficio no detiene la comunicación: si falla, queda en el registro.
    /// </summary>
    public async Task<string?> ComunicarAsync(Guid acuerdoId, Guid usuarioId, string? excepcion, CancellationToken ct)
    {
        var a = await db.Acuerdos.FirstOrDefaultAsync(x => x.Id == acuerdoId, ct);
        if (a is null) return "El acuerdo no existe.";
        var asignaciones = await db.AsignacionesAcuerdo.Where(x => x.AcuerdoId == a.Id && x.Activa).ToListAsync(ct);
        if (ReglasAcuerdo.ErrorComunicar(a.Estado, a.Tipo, asignaciones.Count > 0, excepcion) is { } error) return error;
        var ahora = reloj.GetUtcNow();
        var hoy = await HoyAsync(ct);
        if (a.Estado == EstadoAcuerdo.PendienteFirmeza) a.ExcepcionFirmeza = excepcion!.Trim();
        a.Estado = EstadoAcuerdo.PorIniciar;
        a.ComunicadoEn = ahora;
        a.VenceEn = ReglasAcuerdo.Vencimiento(a.PlazoTipo, a.PlazoDias, a.FechaFija, hoy, await FeriadosAsync(ct));
        a.VenceOriginal = a.VenceEn;
        foreach (var x in asignaciones) x.NotificadoEn = ahora;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.comunicado", Severidad: a.ExcepcionFirmeza is null ? SeveridadEvento.Info : SeveridadEvento.Alta,
            Descripcion: a.ExcepcionFirmeza is null ? $"Se comunicó el acuerdo {a.Numero}; vence el {a.VenceEn:dd/MM/yyyy}."
                : $"Se comunicó el acuerdo {a.Numero} antes de quedar en firme. Justificación: {a.ExcepcionFirmeza}",
            EntidadTipo: "Acuerdo", EntidadId: a.Id.ToString()), ct);
        await avisos.AUsuariosAsync(asignaciones.Select(x => x.UsuarioId), new Aviso("acuerdo.asignado", $"Acuerdo {a.Numero} asignado",
            $"{TituloSeguro(a)}{(a.VenceEn is { } v ? $" Vence el {v:dd/MM/yyyy}." : "")} Indique el avance desde Mis acuerdos.", $"/acuerdos/{a.Id}", ForzarCorreo: true), usuarioId, ct);
        try { await EmitirOficioAsync(a, usuarioId, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "No se pudo emitir el oficio de comunicación del acuerdo {Numero}.", a.Numero);
        }
        return null;
    }

    /// <summary>
    /// Aprueba el acta de la sesión: sus acuerdos pendientes quedan en firme y los que tienen responsable se comunican.
    /// La usan la Secretaría (a mano) y la firma digital del acta, cuando el órgano lo tiene activado.
    /// </summary>
    public async Task<(int Firmes, int Comunicados)> AprobarActaAsync(SesionOrgano sesion, Guid? aprobadaEnSesionId, Guid actor, string como, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        sesion.ActaAprobada = true; sesion.ActaAprobadaEn = ahora; sesion.AprobadaEnSesionId = aprobadaEnSesionId;
        var pendientes = await db.Acuerdos.Where(a => a.SesionId == sesion.Id && a.Estado == EstadoAcuerdo.PendienteFirmeza).ToListAsync(ct);
        foreach (var a in pendientes)
        {
            a.Firme = true; a.FirmeEn = ahora;
            a.Estado = ReglasAcuerdo.EstadoAlQuedarFirme(a.Tipo);
        }
        // Los comunicados con excepción de firmeza (y los suspendidos) también quedan en firme, sin cambiar su estado.
        foreach (var a in await db.Acuerdos.Where(a => a.SesionId == sesion.Id && !a.Firme && a.Estado != EstadoAcuerdo.PendienteFirmeza).ToListAsync(ct))
        {
            a.Firme = true; a.FirmeEn = ahora;
        }
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.acta_aprobada", Severidad: SeveridadEvento.Media,
            Descripcion: $"Se aprobó el acta de la sesión {sesion.Numero} {como}: {pendientes.Count} acuerdos quedaron en firme.", EntidadTipo: "SesionOrgano", EntidadId: sesion.Id.ToString()), ct);
        var comunicados = 0;
        foreach (var a in pendientes.Where(a => a.Estado == EstadoAcuerdo.EnFirme))
            if (await ComunicarAsync(a.Id, actor, null, ct) is null) comunicados++;
        return (pendientes.Count, comunicados);
    }

    /// <summary>
    /// Tras una firma digital: si el documento es el acta de una sesión sin aprobar de un órgano con «firmeza al firmar el acta»,
    /// y ya la firmaron la Presidencia y la Secretaría, el acta queda aprobada. Devuelve cuántas actas se aprobaron.
    /// </summary>
    public async Task<int> ActaFirmadaAsync(Guid documentoId, CancellationToken ct)
    {
        var sesiones = await (from x in db.SesionesOrgano
                              join o in db.OrganosColegiados on x.OrganoId equals o.Id
                              where x.ActaDocumentoId == documentoId && !x.ActaAprobada && o.FirmezaAlFirmarActa
                              select x).ToListAsync(ct);
        var aprobadas = 0;
        foreach (var sesion in sesiones)
        {
            var firmantes = await db.MiembrosOrgano.AsNoTracking()
                .Where(m => m.OrganoId == sesion.OrganoId && m.Activo && (m.Rol == RolOrgano.Presidencia || m.Rol == RolOrgano.Secretaria))
                .Select(m => new { m.UsuarioId, m.Rol }).ToListAsync(ct);
            var deben = firmantes.Select(f => f.UsuarioId).Distinct().ToList();
            var firmaron = await RedaccionFormulario.FirmaronDigitalAsync(db, documentoId, deben, ct);
            if (!ReglasAcuerdo.ActaFirmadaPorTodos(deben, firmaron)) continue;
            var actor = firmantes.FirstOrDefault(f => f.Rol == RolOrgano.Secretaria)?.UsuarioId ?? deben[0];
            await AprobarActaAsync(sesion, null, actor, "al quedar firmada digitalmente por la Presidencia y la Secretaría", ct);
            aprobadas++;
        }
        return aprobadas;
    }

    /// <summary>Suspende el acuerdo por orden del órgano: congela el plazo con los días hábiles que quedaban.</summary>
    public async Task<string?> SuspenderAsync(Acuerdo a, string motivo, Guid usuarioId, CancellationToken ct)
    {
        if (ReglasAcuerdo.ErrorSuspender(a.Estado) is { } error) return error;
        var hoy = await HoyAsync(ct);
        a.EstadoAntesDeSuspender = a.Estado;
        a.DiasRestantesAlSuspender = ReglasAcuerdo.DiasAlSuspender(a.VenceEn, hoy, await FeriadosAsync(ct));
        a.SuspendidoEn = reloj.GetUtcNow();
        a.MotivoSuspension = motivo.Trim();
        a.Estado = EstadoAcuerdo.Suspendido;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.suspendido", Severidad: SeveridadEvento.Media,
            Descripcion: $"Se suspendió el acuerdo {a.Numero}. Motivo: {a.MotivoSuspension}", EntidadTipo: "Acuerdo", EntidadId: a.Id.ToString()), ct);
        await AvisarResponsablesAsync(a, new Aviso("acuerdo.suspendido", $"Acuerdo {a.Numero} suspendido",
            $"El plazo queda congelado hasta que se reactive. Motivo: {a.MotivoSuspension}", $"/acuerdos/{a.Id}"), usuarioId, ct);
        return null;
    }

    /// <summary>Reactiva un acuerdo suspendido: vuelve a su estado y el plazo corre con los días que le quedaban.</summary>
    public async Task<string?> ReactivarAsync(Acuerdo a, string? nota, Guid usuarioId, CancellationToken ct)
    {
        if (a.Estado != EstadoAcuerdo.Suspendido) return "El acuerdo no está suspendido.";
        var hoy = await HoyAsync(ct);
        a.Estado = a.EstadoAntesDeSuspender ?? (a.ComunicadoEn is null ? EstadoAcuerdo.EnFirme : EstadoAcuerdo.PorIniciar);
        var antes = a.VenceEn;
        var feriados = await FeriadosAsync(ct);
        if (a.VenceEn is not null) a.VenceEn = ReglasAcuerdo.VenceAlReactivar(a.DiasRestantesAlSuspender, hoy, feriados);
        if (a.Periodicidad is not null && antes is not null && a.SuspendidoEn is { } suspendido)
        {
            // Seguimiento periódico: el calendario de informes pendientes se corre los días que estuvo detenido
            // (un informe que ya estaba atrasado sigue atrasado; no se le regala el atraso).
            var dias = (int)(reloj.GetUtcNow() - suspendido).TotalDays;
            var informes = await db.InformesPeriodicos.Where(x => x.AcuerdoId == a.Id).ToListAsync(ct);
            foreach (var inf in informes.Where(x => x.Estado is EstadoInforme.Pendiente or EstadoInforme.Devuelto))
                inf.Vence = ReglasAcuerdo.CorrerInforme(inf.Vence, dias, feriados);
            if (a.FinPeriodicidad is { } fin) a.FinPeriodicidad = a.FechaFija = ReglasAcuerdo.CorrerInforme(fin, dias, feriados);
            a.VenceEn = ReglasAcuerdo.ProximoInforme(informes.Select(x => (x.Vence, x.Estado))) ?? a.VenceEn;
        }
        // Los avisos automáticos se recalculan con el vencimiento nuevo.
        a.UltimoAvisoAutomatico = null;
        a.EstadoAntesDeSuspender = null; a.DiasRestantesAlSuspender = null; a.SuspendidoEn = null; a.MotivoSuspension = null;
        await db.SaveChangesAsync(ct);
        var detalle = a.VenceEn is { } v ? $" Nuevo vencimiento: {v:dd/MM/yyyy}." : "";
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.reactivado", Severidad: SeveridadEvento.Media,
            Descripcion: $"Se reactivó el acuerdo {a.Numero}.{detalle}{(string.IsNullOrWhiteSpace(nota) ? "" : $" {nota.Trim()}")}", EntidadTipo: "Acuerdo", EntidadId: a.Id.ToString()), ct);
        await AvisarResponsablesAsync(a, new Aviso("acuerdo.reactivado", $"Acuerdo {a.Numero} reactivado", $"El acuerdo vuelve a estar en curso.{detalle}", $"/acuerdos/{a.Id}",
            ForzarCorreo: true), usuarioId, ct);
        return null;
    }

    /// <summary>Deja el acuerdo sin efecto (revocado, derogado o anulado por un recurso): se archiva y se avisa a los responsables.</summary>
    public async Task ArchivarSinEfectoAsync(Acuerdo a, string motivo, Guid usuarioId, CancellationToken ct)
    {
        a.Estado = EstadoAcuerdo.Archivado;
        a.EstadoAntesDeSuspender = null; a.DiasRestantesAlSuspender = null; a.SuspendidoEn = null; a.MotivoSuspension = null;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.sin_efecto", Severidad: SeveridadEvento.Media,
            Descripcion: $"El acuerdo {a.Numero} quedó sin efecto y se archivó. {motivo}", EntidadTipo: "Acuerdo", EntidadId: a.Id.ToString()), ct);
        await AvisarResponsablesAsync(a, new Aviso("acuerdo.sin_efecto", $"Acuerdo {a.Numero} sin efecto",
            $"El acuerdo ya no se ejecuta: se archivó. {motivo}", $"/acuerdos/{a.Id}", ForzarCorreo: true), usuarioId, ct);
    }

    internal async Task AvisarResponsablesAsync(Acuerdo a, Aviso aviso, Guid usuarioId, CancellationToken ct)
    {
        var responsables = await db.AsignacionesAcuerdo.AsNoTracking().Where(x => x.AcuerdoId == a.Id && x.Activa && x.NotificadoEn != null).Select(x => x.UsuarioId).ToListAsync(ct);
        if (responsables.Count > 0) await avisos.AUsuariosAsync(responsables, aviso, usuarioId, ct);
    }

    /// <summary>Título para avisos: los confidenciales y restringidos no lo muestran fuera del sistema.</summary>
    internal static string TituloSeguro(Acuerdo a)
        => a.NivelAcceso is NivelesAcceso.Confidencial or NivelesAcceso.Restringido ? "Acuerdo de acceso restringido: ábralo en el sistema." : $"{a.Titulo}.";

    /// <summary>Crea (si falta) el expediente de seguimiento del acuerdo y guarda en él el oficio de comunicación sellado.</summary>
    private async Task EmitirOficioAsync(Acuerdo a, Guid usuarioId, CancellationToken ct)
    {
        var organo = await db.OrganosColegiados.AsNoTracking().FirstAsync(o => o.Id == a.OrganoId, ct);
        var sesion = await db.SesionesOrgano.AsNoTracking().FirstAsync(s => s.Id == a.SesionId, ct);
        var usuario = await db.Usuarios.FirstAsync(u => u.Id == usuarioId, ct);
        var responsables = await (from x in db.AsignacionesAcuerdo.AsNoTracking()
                                  join u in db.Usuarios.AsNoTracking() on x.UsuarioId equals u.Id
                                  where x.AcuerdoId == a.Id && x.Activa
                                  orderby x.Principal descending
                                  select new { u.NombreCompleto, x.Principal, unidad = db.Unidades.Where(n => n.Id == x.UnidadId).Select(n => n.Nombre).FirstOrDefault() }).ToListAsync(ct);
        if (a.ExpedienteId is null)
        {
            var e = new Expediente
            {
                Codigo = await consecutivos.SiguienteAsync("expediente", ct), Titulo = $"Seguimiento del acuerdo {a.Numero}",
                Descripcion = $"{organo.Nombre}, sesión {sesion.Numero}, artículo {a.Articulo}: {a.Titulo}", Serie = organo.Serie, NivelAcceso = a.NivelAcceso,
                UnidadId = organo.UnidadSecretariaId, ResponsableId = usuarioId, CreadoPor = usuarioId,
            };
            db.Expedientes.Add(e);
            a.ExpedienteId = e.Id;
            await db.SaveChangesAsync(ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "expediente.apertura", Descripcion: $"Apertura del expediente {e.Codigo} para el acuerdo {a.Numero}.",
                EntidadTipo: "Expediente", EntidadId: e.Id.ToString()), ct);
        }

        var ahora = firmas.Ahora();
        var codigoVerif = firmas.Configurado ? await firmas.NuevoCodigoAsync(ct) : null;
        var url = await parametros.TextoAsync(ClavesParametro.UrlVerificacion, ct);
        var pdf = Oficio(await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "", await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8",
            organo.Nombre, sesion, a, responsables.Select(r => (r.NombreCompleto, (string?)r.unidad, r.Principal)).ToList(), usuario.NombreCompleto, ahora, codigoVerif, url);
        ResultadoPades? conPades = null;
        if (pades.Configurado)
        {
            conPades = pades.Firmar(pdf, $"Comunicación del acuerdo {a.Numero}", await parametros.TextoAsync(ClavesParametro.LugarEmision, ct), url);
            pdf = conPades.Pdf;
        }
        var huella = Convert.ToHexStringLower(SHA256.HashData(pdf));
        ArchivoGuardado g;
        await using (var flujo = new MemoryStream(pdf, writable: false)) g = await almacenamiento.GuardarAsync(flujo, a.NivelAcceso, ct);
        var doc = new Documento
        {
            Codigo = await consecutivos.SiguienteAsync("documento", ct), Titulo = $"Comunicación del acuerdo {a.Numero}", TipoDocumental = "OFI", NivelAcceso = a.NivelAcceso,
            Soporte = "ELE", ExpedienteId = a.ExpedienteId, UnidadId = organo.UnidadSecretariaId, CreadoPor = usuarioId, FechaDocumento = DateOnly.FromDateTime(ahora.UtcDateTime),
            Asunto = $"Comunicación del acuerdo {a.Numero} a sus responsables.",
        };
        db.Documentos.Add(doc);
        db.Versiones.Add(new VersionDocumento
        {
            DocumentoId = doc.Id, Numero = 1, NombreArchivo = $"comunicacion-{a.Numero}.pdf", TipoContenido = "application/pdf", Tamano = g.Cifrado.Tamano,
            HuellaSha256 = g.Cifrado.HuellaSha256, Proveedor = g.Proveedor, Ubicacion = g.Ubicacion, DekEnvuelta = g.Cifrado.DekEnvuelta, KekId = g.Cifrado.KekId,
            CreadoPor = usuarioId, Paginas = Extraccion.PaginasPdf(pdf),
        });
        if (codigoVerif is not null)
        {
            var f = firmas.Firmar(new SolicitudFirma(doc, 1, huella, usuario, "Comunicación de acuerdo", "Sistema", null), codigoVerif, ahora);
            f.CertificadoPades = conPades?.Sujeto; f.HuellaCertificadoPades = conPades?.HuellaCertificado;
            db.Firmas.Add(f);
        }
        a.OficioDocumentoId = doc.Id;
        db.VinculosAcuerdo.Add(new VinculoAcuerdo { AcuerdoId = a.Id, DocumentoId = doc.Id, Relacion = RelacionVinculo.Oficio, VinculadoPorId = usuarioId });
        await db.SaveChangesAsync(ct);
    }

    internal static byte[] Oficio(string empresa, string color, string organo, SesionOrgano sesion, Acuerdo a, IReadOnlyList<(string Nombre, string? Unidad, bool Principal)> responsables,
        string emisor, DateTimeOffset fecha, string? codigoVerif, string? url)
    {
        var cr = TimeSpan.FromHours(-6);
        return Document.Create(d => d.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(2.2f, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(10.5f).FontColor("#1f2937"));
            p.Header().PaddingBottom(12).Column(c =>
            {
                if (empresa.Length > 0) c.Item().Text(empresa).FontSize(13).Bold().FontColor(color);
                c.Item().Text(organo).FontSize(11).SemiBold();
                c.Item().PaddingTop(6).LineHorizontal(1.2f).LineColor(color);
            });
            p.Content().Column(c =>
            {
                c.Spacing(10);
                c.Item().Text(t =>
                {
                    t.Line($"Comunicación del acuerdo {a.Numero}").FontSize(14).SemiBold();
                    t.Line($"Fecha: {fecha.ToOffset(cr):dd/MM/yyyy}");
                });
                c.Item().Text(t =>
                {
                    t.Span("Para: ").SemiBold();
                    t.Span(string.Join("; ", responsables.Select(r => r.Nombre + (r.Unidad is null ? "" : $", {r.Unidad}") + (r.Principal ? " (responsable)" : " (corresponsable)"))));
                });
                c.Item().Text($"Le comunico que el {organo}, en la sesión {sesion.Tipo.ToString().ToLowerInvariant()} n.° {sesion.Numero} del {sesion.Fecha:dd/MM/yyyy}, " +
                    $"artículo {a.Articulo}, tomó el siguiente acuerdo{(a.Firme ? ", que se encuentra en firme" : "")}:");
                c.Item().Background("#f6f8fb").Padding(10).Text(t =>
                {
                    t.Line(a.Titulo).SemiBold();
                    t.Span(a.Texto);
                });
                if (a.VotosFavor is not null || a.VotosContra is not null)
                    c.Item().Text($"Votación: {a.VotosFavor ?? 0} a favor, {a.VotosContra ?? 0} en contra" + (a.VotantesContra is null ? "." : $" ({a.VotantesContra})."));
                c.Item().Text(a.VenceEn is { } v ? $"Plazo para su cumplimiento: hasta el {v:dd/MM/yyyy}." : "Este acuerdo no tiene plazo fijo de cumplimiento.").SemiBold();
                c.Item().Text("Registre el avance y la respuesta desde «Mis acuerdos» en el sistema; la Secretaría validará el cumplimiento.");
                c.Item().PaddingTop(24).Text(t =>
                {
                    t.Line(emisor).SemiBold();
                    t.Line($"Secretaría · {organo}");
                });
                if (codigoVerif is not null)
                    c.Item().PaddingTop(10).Text($"Sello electrónico del sistema. Código de verificación: {codigoVerif}{(url is null ? "" : $" · {url}")}").FontSize(8).FontColor("#6b7280");
            });
            p.Footer().AlignCenter().Text(t => { t.Span($"Acuerdo {a.Numero} · página ").FontSize(8).FontColor("#9ca3af"); t.CurrentPageNumber().FontSize(8).FontColor("#9ca3af"); });
        })).WithMetadata(new DocumentMetadata { Title = $"Comunicación del acuerdo {a.Numero}", Author = empresa }).GeneratePdf();
    }

    /// <summary>
    /// Revisión periódica: avisa a 5 y a 1 día hábil del vencimiento, el día en que vence, escala a la jefatura cuando el atraso
    /// alcanza los días del órgano y, los lunes, envía a cada responsable el resumen de sus acuerdos. Devuelve los avisos enviados.
    /// </summary>
    public async Task<int> RevisarAsync(CancellationToken ct)
    {
        var hoy = await HoyAsync(ct);
        var feriados = await FeriadosAsync(ct);
        var ahora = reloj.GetUtcNow();
        // Actas firmadas por una vía que no avisa al terminar (firma externa, sobres): se revisan aquí.
        var actas = await (from x in db.SesionesOrgano
                           join o in db.OrganosColegiados on x.OrganoId equals o.Id
                           where !x.ActaAprobada && x.ActaDocumentoId != null && o.FirmezaAlFirmarActa
                           select x.ActaDocumentoId!.Value).Distinct().ToListAsync(ct);
        foreach (var doc in actas) await ActaFirmadaAsync(doc, ct);
        var ordenes = await AvisarOrdenDelDiaAsync(hoy, feriados, ct);
        var activos = await db.Acuerdos.Where(a => ReglasAcuerdo.Activos.Contains(a.Estado) && a.VenceEn != null).ToListAsync(ct);
        if (activos.Count == 0 && hoy.DayOfWeek != DayOfWeek.Monday) return ordenes;
        var ids = activos.Select(a => a.Id).ToList();
        var asign = (await db.AsignacionesAcuerdo.AsNoTracking().Where(x => ids.Contains(x.AcuerdoId) && x.Activa).ToListAsync(ct)).ToLookup(x => x.AcuerdoId);
        var organos = await db.OrganosColegiados.AsNoTracking().ToDictionaryAsync(o => o.Id, ct);
        var enviados = ordenes;
        foreach (var a in activos)
        {
            var restantes = CalendarioHabil.Restantes(hoy, a.VenceEn!.Value, feriados);
            var personas = asign[a.Id].Select(x => x.UsuarioId).ToList();
            if (personas.Count == 0) continue;
            string? marca = restantes switch { < 0 => "vencido", 1 => "1", 5 => "5", _ => null };
            if (marca is not null && a.UltimoAvisoAutomatico != marca && !(marca != "vencido" && a.UltimoAvisoAutomatico == "vencido"))
            {
                if (marca == "vencido")
                {
                    var secretaria = await AmbitoAcuerdos.SecretariaDeAsync(db, a.OrganoId, ct);
                    await avisos.AUsuariosAsync(personas.Concat(secretaria).Distinct(), new Aviso("acuerdo.vencido", $"Venció el acuerdo {a.Numero}",
                        $"{TituloSeguro(a)} Venció el {a.VenceEn:dd/MM/yyyy} sin cumplirse.", $"/acuerdos/{a.Id}", ForzarCorreo: true), null, ct);
                }
                else
                    await avisos.AUsuariosAsync(personas, new Aviso("acuerdo.por_vencer", $"El acuerdo {a.Numero} vence en {marca} {(marca == "1" ? "día hábil" : "días hábiles")}",
                        $"{TituloSeguro(a)} Vence el {a.VenceEn:dd/MM/yyyy}.", $"/acuerdos/{a.Id}", ForzarCorreo: marca == "1"), null, ct);
                foreach (var p in personas)
                    db.RecordatoriosAcuerdo.Add(new RecordatorioAcuerdo { AcuerdoId = a.Id, DestinatarioId = p, Tipo = TipoRecordatorio.Automatico, Mensaje = marca == "vencido" ? "Vencido" : $"Vence en {marca}" });
                a.UltimoAvisoAutomatico = marca;
                enviados++;
            }
            var dias = organos.GetValueOrDefault(a.OrganoId)?.DiasEscalamiento ?? 0;
            if (restantes < 0 && dias > 0 && a.EscaladoEn is null && -restantes >= dias)
            {
                var jefaturas = new HashSet<Guid>();
                foreach (var x in asign[a.Id].Where(x => x.UnidadId is not null))
                    foreach (var j in await AmbitoAcuerdos.JefaturasAsync(db, x.UnidadId!.Value, ahora, ct)) jefaturas.Add(j);
                jefaturas.ExceptWith(personas);
                if (jefaturas.Count > 0)
                {
                    await avisos.AUsuariosAsync(jefaturas, new Aviso("acuerdo.escalado", $"Acuerdo vencido en su unidad: {a.Numero}",
                        $"{TituloSeguro(a)} Lleva {-restantes} días hábiles de atraso.", $"/acuerdos/{a.Id}", ForzarCorreo: true), null, ct);
                    foreach (var j in jefaturas)
                        db.RecordatoriosAcuerdo.Add(new RecordatorioAcuerdo { AcuerdoId = a.Id, DestinatarioId = j, Tipo = TipoRecordatorio.Escalamiento, Mensaje = $"{-restantes} días hábiles de atraso" });
                    enviados++;
                }
                a.EscaladoEn = ahora;
            }
        }
        await db.SaveChangesAsync(ct);
        if (hoy.DayOfWeek == DayOfWeek.Monday) enviados += await ResumenSemanalAsync(hoy, feriados, ct);
        return enviados;
    }

    /// <summary>
    /// En los días previos a cada sesión registrada, avisa una sola vez a la Secretaría de los puntos de seguimiento de acuerdos
    /// que conviene incluir en el orden del día (capacidad 16).
    /// </summary>
    private async Task<int> AvisarOrdenDelDiaAsync(DateOnly hoy, IReadOnlyCollection<Feriado> feriados, CancellationToken ct)
    {
        var limite = hoy.AddDays(3);
        var sesiones = await db.SesionesOrgano.Where(s => s.OrdenDelDiaAvisadoEn == null && s.Fecha >= hoy && s.Fecha <= limite).ToListAsync(ct);
        if (sesiones.Count == 0) return 0;
        var enviados = 0;
        foreach (var s in sesiones.Where(s => ReglasAcuerdo.AvisarOrdenDelDia(s.Fecha, hoy, yaAvisado: false)))
        {
            var puntos = await OrdenDelDiaAcuerdosApi.PuntosAsync(db, s.OrganoId, hoy, feriados, ct);
            s.OrdenDelDiaAvisadoEn = reloj.GetUtcNow();
            if (puntos.Count == 0) continue;
            var resumen = string.Join(", ", OrdenDelDiaAcuerdosApi.Secciones.Select(x => (x, n: puntos.Count(p => p.Seccion == x))).Where(x => x.n > 0)
                .Select(x => $"{x.x.ToLowerInvariant()}: {x.n}"));
            await avisos.AUsuariosAsync(await AmbitoAcuerdos.SecretariaDeAsync(db, s.OrganoId, ct), new Aviso("acuerdo.orden_del_dia",
                $"Seguimiento de acuerdos para la sesión {s.Numero}",
                $"Para la sesión del {s.Fecha:dd/MM/yyyy} hay {puntos.Count} {(puntos.Count == 1 ? "punto" : "puntos")} de seguimiento ({resumen}). Descargue el detalle para el orden del día.",
                $"/acuerdos?vista=agenda&organo={s.OrganoId}"), null, ct);
            enviados++;
        }
        await db.SaveChangesAsync(ct);
        return enviados;
    }

    /// <summary>Una vez por lunes: a cada responsable, cuántos acuerdos tiene pendientes, por vencer y vencidos.</summary>
    private async Task<int> ResumenSemanalAsync(DateOnly hoy, IReadOnlyCollection<Feriado> feriados, CancellationToken ct)
    {
        var inicio = new DateTimeOffset(hoy.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddDays(-1);
        if (await db.Bitacora.AnyAsync(e => e.Accion == "acuerdo.resumen" && e.Fecha >= inicio, ct)) return 0;
        var filas = await (from x in db.AsignacionesAcuerdo.AsNoTracking()
                           join a in db.Acuerdos.AsNoTracking() on x.AcuerdoId equals a.Id
                           where x.Activa && ReglasAcuerdo.Activos.Contains(a.Estado)
                           select new { x.UsuarioId, a.Estado, a.VenceEn }).ToListAsync(ct);
        var n = 0;
        foreach (var g in filas.GroupBy(f => f.UsuarioId))
        {
            var vencidos = g.Count(f => ReglasAcuerdo.Atrasado(f.Estado, f.VenceEn, hoy));
            var porVencer = g.Count(f => ReglasAcuerdo.Semaforo(f.Estado, f.VenceEn, hoy, feriados) == "ambar");
            await avisos.AUsuariosAsync([g.Key], new Aviso("acuerdo.resumen", "Sus acuerdos esta semana",
                $"{g.Count()} pendientes, {porVencer} por vencer y {vencidos} vencidos.", "/acuerdos?vista=mis"), null, ct);
            n++;
        }
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Sistema, "acuerdo.resumen", Descripcion: $"Resumen semanal de acuerdos enviado a {n} personas."), ct);
        return n;
    }
}
