using Sgdi.Dominio.Archivo;

namespace Sgdi.Api.Funciones;

/// <summary>Paso del recorrido de una solicitud tal como lo ve la persona. Estado: hecho, actual, pendiente u observado.</summary>
public sealed record HitoSolicitudDto(string Clave, string Titulo, string? Detalle, DateTimeOffset? Fecha, string Estado);

/// <summary>
/// Línea de tiempo de una solicitud para el portal: se arma con las fechas de la solicitud y con los eventos de la bitácora
/// que la persona puede conocer (asignación, prórroga, documentos). Nunca muestra quién la atiende ni notas internas.
/// </summary>
public static class HistorialSolicitud
{
    public static readonly string[] Acciones = ["solicitud.asignacion", "solicitud.prorroga", "solicitud.complemento", "solicitud.adjunto_portal"];

    public static (IReadOnlyList<HitoSolicitudDto> Hitos, string? Siguiente) Armar(SolicitudInformacion s, IEnumerable<(string Accion, DateTimeOffset Fecha)> eventos, string? unidad)
    {
        var ev = eventos.OrderBy(e => e.Fecha).ToList();
        var abierta = s.Estado is EstadoSolicitud.Recibida or EstadoSolicitud.EnTramite or EstadoSolicitud.Prevenida;
        var hitos = new List<HitoSolicitudDto>
        {
            new("recibida", "Recibida", s.Canal is { Length: > 0 } c ? $"Por {c.ToLowerInvariant()}." : null, s.RecibidaEn, "hecho"),
        };
        var asignada = ev.FirstOrDefault(e => e.Accion == "solicitud.asignacion");
        if (asignada != default || s.Estado != EstadoSolicitud.Recibida)
            hitos.Add(new("asignada", "En estudio", unidad is { Length: > 0 } ? $"La atiende {unidad}." : "La atiende la unidad responsable.",
                asignada == default ? null : asignada.Fecha, "hecho"));
        if (s.ProrrogaDias > 0)
        {
            var p = ev.LastOrDefault(e => e.Accion == "solicitud.prorroga");
            hitos.Add(new("prorroga", "Plazo ampliado", $"Se amplió {s.ProrrogaDias} días hábiles.{(s.MotivoProrroga is { Length: > 0 } m ? " " + m : "")}",
                p == default ? null : p.Fecha, "hecho"));
        }
        if (s.PrevenidaEn is { } pe)
            hitos.Add(new("prevencion", "Se le pidió aclarar o completar", s.Prevencion, pe, s.Estado == EstadoSolicitud.Prevenida ? "actual" : "hecho"));
        if (s.SubsanadaEn is { } se)
            hitos.Add(new("subsanada", "Usted aclaró la solicitud", "Desde ese día el plazo corrió de nuevo.", se, "hecho"));
        foreach (var a in ev.Where(e => e.Accion == "solicitud.adjunto_portal"))
            hitos.Add(new("adjunto", "Usted agregó un documento", null, a.Fecha, "hecho"));
        foreach (var a in ev.Where(e => e.Accion == "solicitud.complemento"))
            hitos.Add(new("complemento", "Recibió documentos adicionales", null, a.Fecha, "hecho"));

        var ordenados = hitos.OrderBy(h => h.Fecha ?? DateTimeOffset.MaxValue).ToList();
        if (abierta)
            ordenados.Add(new("respuesta", "Respuesta", $"A más tardar el {s.Vence:dd/MM/yyyy}.", null, s.Estado == EstadoSolicitud.EnTramite ? "actual" : "pendiente"));
        else
            ordenados.Add(new("cierre", NombreCierre(s), null, s.RespondidaEn, s.Estado == EstadoSolicitud.Atendida && s.Resultado is not (ResultadoSolicitud.Denegada or ResultadoSolicitud.Inadmisible) ? "hecho" : "observado"));

        var siguiente = s.Estado switch
        {
            EstadoSolicitud.Recibida => unidad is { Length: > 0 } && s.UnidadId is not null ? $"{unidad} la recibió y pronto empezará a atenderla." : "La institución la asignará a la unidad que corresponde.",
            EstadoSolicitud.EnTramite => $"La unidad responsable estudia su solicitud. La respuesta llega a más tardar el {s.Vence:dd/MM/yyyy}.",
            EstadoSolicitud.Prevenida => s.SubsanarAntes is { } sa
                ? $"Responda a lo que se le pidió antes del {sa:dd/MM/yyyy}. Si no responde a tiempo, la solicitud se archiva."
                : "Responda a lo que se le pidió para que la solicitud siga su curso.",
            _ => null,
        };
        return (ordenados, siguiente);
    }

    private static string NombreCierre(SolicitudInformacion s) => s.Estado switch
    {
        EstadoSolicitud.Atendida => s.Resultado switch
        {
            ResultadoSolicitud.Parcial => "Atendida parcialmente",
            ResultadoSolicitud.Denegada => "Denegada",
            ResultadoSolicitud.Inadmisible => "Inadmisible",
            _ => "Atendida",
        },
        EstadoSolicitud.Rechazada => "Rechazada",
        EstadoSolicitud.Desistida => "Desistida",
        _ => "Cerrada",
    };
}
