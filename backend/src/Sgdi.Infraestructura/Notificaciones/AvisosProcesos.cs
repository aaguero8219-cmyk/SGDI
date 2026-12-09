using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Infraestructura.Notificaciones;

/// <summary>
/// Avisos de los procesos que no avisaban por sí mismos: anulación de documentos, cierre y reapertura de expedientes, bloqueos
/// legales, prórrogas y respuestas de solicitudes de información y transferencias al archivo central. Se disparan desde la
/// bitácora (cada evento ya trae la entidad afectada), de modo que el aviso no depende de cada pantalla. Nunca avisa a quien
/// provocó el evento.
/// </summary>
public static class AvisosProcesos
{
    private delegate Task<(IReadOnlyCollection<Guid> Para, Aviso Aviso)?> Resolver(SgdiDbContext db, Guid id, EventoBitacora e, CancellationToken ct);

    private static readonly Dictionary<(string Accion, string Entidad), Resolver> Resolutores = new()
    {
        [("documento.anulacion", "Documento")] = DocumentoAnuladoAsync,
        [("documento.bloqueo_legal", "Documento")] = (db, id, e, ct) => DocumentoBloqueoAsync(db, id, true, ct),
        [("documento.levanta_bloqueo", "Documento")] = (db, id, e, ct) => DocumentoBloqueoAsync(db, id, false, ct),
        [("expediente.cierre", "Expediente")] = (db, id, e, ct) => ExpedienteAsync(db, id, "expediente.cerrado", "Se cerró el expediente {0}",
            "Ya no admite documentos nuevos. Si necesita agregar algo, pida su reapertura.", ct),
        [("expediente.reapertura", "Expediente")] = (db, id, e, ct) => ExpedienteAsync(db, id, "expediente.reabierto", "Se reabrió el expediente {0}",
            "Vuelve a admitir documentos.", ct),
        [("expediente.bloqueo_legal", "Expediente")] = (db, id, e, ct) => ExpedienteAsync(db, id, "expediente.bloqueo_legal", "Bloqueo legal en el expediente {0}",
            "Mientras dure el bloqueo no se puede eliminar ni transferir, aunque venza su plazo de conservación.", ct),
        [("expediente.levanta_bloqueo", "Expediente")] = (db, id, e, ct) => ExpedienteAsync(db, id, "expediente.bloqueo_levantado", "Se levantó el bloqueo legal del expediente {0}",
            "Vuelve a seguir su plazo de conservación y disposición normal.", ct),
        [("solicitud.prorroga", "SolicitudInformacion")] = (db, id, e, ct) => SolicitudAsync(db, id, "solicitud.prorrogada", "Se prorrogó la solicitud {0}", e.Descripcion, ct),
        [("solicitud.respuesta", "SolicitudInformacion")] = (db, id, e, ct) => SolicitudAsync(db, id, "solicitud.respondida", "Se respondió la solicitud {0}", e.Descripcion, ct),
        [("solicitud.desistimiento", "SolicitudInformacion")] = (db, id, e, ct) => SolicitudAsync(db, id, "solicitud.desistida", "Se registró el desistimiento de la solicitud {0}", e.Descripcion, ct),
        [("transferencia.programada", "CronogramaTransferencia")] = TransferenciaProgramadaAsync,
        [("transferencia.recepcion", "ActaDisposicion")] = TransferenciaRecibidaAsync,
    };

    /// <summary>Acciones de bitácora que generan avisos de proceso.</summary>
    public static readonly IReadOnlySet<string> Acciones = Resolutores.Keys.Select(k => k.Accion).ToHashSet(StringComparer.Ordinal);

    public static async Task AvisarAsync(IServiceProvider sp, EventoBitacora e, CancellationToken ct)
    {
        if (e.Resultado != ResultadoEvento.Exito || e.EntidadTipo is null || !Guid.TryParse(e.EntidadId, out var id)) return;
        if (!Resolutores.TryGetValue((e.Accion, e.EntidadTipo), out var resolver)) return;
        var db = sp.GetRequiredService<SgdiDbContext>();
        if (await resolver(db, id, e, ct) is not { } r || r.Para.Count == 0) return;
        await sp.GetRequiredService<ServicioNotificaciones>().AUsuariosAsync(r.Para, r.Aviso, e.UsuarioId, ct);
    }

    private static async Task<(IReadOnlyCollection<Guid>, Aviso)?> DocumentoAnuladoAsync(SgdiDbContext db, Guid id, EventoBitacora e, CancellationToken ct)
    {
        var d = await db.Documentos.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Codigo, x.NumeroOficial, x.Titulo, x.MotivoAnulacion, x.CreadoPor }).FirstOrDefaultAsync(ct);
        if (d is null) return null;
        // Quien lo registró y quienes lo tienen abierto en su bandeja (la persona destinataria o, si no hay, su unidad).
        var abiertas = await db.Distribuciones.AsNoTracking()
            .Where(x => x.DocumentoId == id && (x.Estado == EstadoDistribucion.Pendiente || x.Estado == EstadoDistribucion.Recibida))
            .Select(x => new { x.UnidadDestinoId, x.UsuarioDestinoId }).ToListAsync(ct);
        var unidades = abiertas.Where(x => x.UsuarioDestinoId is null).Select(x => x.UnidadDestinoId).Distinct().ToList();
        var deUnidades = unidades.Count == 0 ? [] : await db.Usuarios.AsNoTracking().Where(u => u.Activo && u.UnidadId != null && unidades.Contains(u.UnidadId.Value)).Select(u => u.Id).ToListAsync(ct);
        var para = abiertas.Where(x => x.UsuarioDestinoId is not null).Select(x => x.UsuarioDestinoId!.Value).Concat(deUnidades).Append(d.CreadoPor).ToHashSet();
        return (para, new Aviso("documento.anulado", $"Se anuló el documento {d.NumeroOficial ?? d.Codigo}",
            $"«{d.Titulo}» ya no está vigente.{(string.IsNullOrWhiteSpace(d.MotivoAnulacion) ? "" : $" Motivo: {d.MotivoAnulacion}")}", $"/documentos/{id}"));
    }

    private static async Task<(IReadOnlyCollection<Guid>, Aviso)?> DocumentoBloqueoAsync(SgdiDbContext db, Guid id, bool aplica, CancellationToken ct)
    {
        var d = await db.Documentos.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Codigo, x.NumeroOficial, x.Titulo, x.CreadoPor }).FirstOrDefaultAsync(ct);
        if (d is null) return null;
        return ([d.CreadoPor], aplica
            ? new Aviso("documento.bloqueo_legal", $"Bloqueo legal en el documento {d.NumeroOficial ?? d.Codigo}",
                $"«{d.Titulo}» no se puede eliminar mientras dure el bloqueo, aunque venza su plazo de conservación.", $"/documentos/{id}")
            : new Aviso("documento.bloqueo_levantado", $"Se levantó el bloqueo legal del documento {d.NumeroOficial ?? d.Codigo}",
                $"«{d.Titulo}» vuelve a seguir su plazo de conservación normal.", $"/documentos/{id}"));
    }

    private static async Task<(IReadOnlyCollection<Guid>, Aviso)?> ExpedienteAsync(SgdiDbContext db, Guid id, string tipo, string titulo, string mensaje, CancellationToken ct)
    {
        var x = await db.Expedientes.AsNoTracking().Where(e => e.Id == id).Select(e => new { e.Codigo, e.Titulo, e.ResponsableId, e.CreadoPor }).FirstOrDefaultAsync(ct);
        if (x is null) return null;
        var para = new HashSet<Guid> { x.CreadoPor };
        if (x.ResponsableId is { } r) para.Add(r);
        return (para, new Aviso(tipo, string.Format(titulo, x.Codigo), $"«{x.Titulo}». {mensaje}", $"/expedientes/{id}"));
    }

    private static async Task<(IReadOnlyCollection<Guid>, Aviso)?> SolicitudAsync(SgdiDbContext db, Guid id, string tipo, string titulo, string? detalle, CancellationToken ct)
    {
        var s = await db.Solicitudes.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Codigo, x.Asunto, x.AsignadaA, x.CreadoPor }).FirstOrDefaultAsync(ct);
        if (s is null) return null;
        var para = new HashSet<Guid> { s.CreadoPor };
        if (s.AsignadaA is { } a) para.Add(a);
        return (para, new Aviso(tipo, string.Format(titulo, s.Codigo), $"«{s.Asunto}».{(string.IsNullOrWhiteSpace(detalle) ? "" : " " + detalle)}", $"/solicitudes/{id}"));
    }

    private static async Task<(IReadOnlyCollection<Guid>, Aviso)?> TransferenciaProgramadaAsync(SgdiDbContext db, Guid id, EventoBitacora e, CancellationToken ct)
    {
        var c = await db.CronogramasTransferencia.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.FechaProgramada, Area = x.Area!.Nombre, x.Area.UnidadId, x.Area.ResponsableId }).FirstOrDefaultAsync(ct);
        if (c is null) return null;
        return (await PersonasDeAreaAsync(db, c.UnidadId, c.ResponsableId, ct), new Aviso("transferencia.programada",
            $"Transferencia al archivo central programada: {c.Area}", $"Se programó para el {c.FechaProgramada:dd/MM/yyyy}. Prepare los expedientes que cumplieron su plazo en la oficina.",
            "/transferencias"));
    }

    private static async Task<(IReadOnlyCollection<Guid>, Aviso)?> TransferenciaRecibidaAsync(SgdiDbContext db, Guid actaId, EventoBitacora e, CancellationToken ct)
    {
        var areas = await db.CronogramasTransferencia.AsNoTracking().Where(x => x.ActaId == actaId)
            .Select(x => new { Area = x.Area!.Nombre, x.Area.UnidadId, x.Area.ResponsableId }).ToListAsync(ct);
        if (areas.Count == 0) return null;
        var para = new HashSet<Guid>();
        foreach (var a in areas) para.UnionWith(await PersonasDeAreaAsync(db, a.UnidadId, a.ResponsableId, ct));
        return (para, new Aviso("transferencia.recibida", $"El archivo central recibió la transferencia de {string.Join(", ", areas.Select(a => a.Area).Distinct())}",
            "La documentación transferida queda bajo custodia del archivo central.", "/transferencias"));
    }

    private static async Task<IReadOnlyCollection<Guid>> PersonasDeAreaAsync(SgdiDbContext db, Guid? unidadId, Guid? responsableId, CancellationToken ct)
    {
        var para = unidadId is { } u ? await db.Usuarios.AsNoTracking().Where(x => x.Activo && x.UnidadId == u).Select(x => x.Id).ToListAsync(ct) : [];
        if (responsableId is { } r && !para.Contains(r)) para.Add(r);
        return para;
    }
}
