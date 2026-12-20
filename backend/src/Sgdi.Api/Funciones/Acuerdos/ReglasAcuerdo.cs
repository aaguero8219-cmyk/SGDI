using System.Text.RegularExpressions;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Infraestructura.Archivo;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>
/// Reglas del ciclo de vida de un acuerdo: firmeza, estados, vencimiento en días hábiles, semáforo y numeración.
/// Viven en el servidor; la interfaz solo muestra lo que estas reglas permiten.
/// </summary>
/// <summary>Qué le pasa al acuerdo al resolverse un recurso.</summary>
public enum EfectoResolucion { Ninguno, Reactivar, Archivar }

internal static partial class ReglasAcuerdo
{
    /// <summary>Días hábiles por defecto en los que el semáforo pasa a ámbar.</summary>
    public const int UmbralAmbar = 5;

    public static readonly EstadoAcuerdo[] Activos = [EstadoAcuerdo.PorIniciar, EstadoAcuerdo.EnProceso];

    /// <summary>Solo los de ejecución y los de seguimiento periódico generan tareas y plazos.</summary>
    public static bool GeneraTareas(TipoAcuerdo t) => t is TipoAcuerdo.Ejecucion or TipoAcuerdo.SeguimientoPeriodico;

    /// <summary>Definitivamente aprobado o con dispensa de trámite: queda en firme de inmediato.</summary>
    public static bool FirmeAlAprobarse(AprobacionAcuerdo a) => a != AprobacionAcuerdo.Ordinaria;

    /// <summary>Estado al quedar en firme: con tareas queda En firme (listo para comunicarse); sin tareas se archiva.</summary>
    public static EstadoAcuerdo EstadoAlQuedarFirme(TipoAcuerdo t) => GeneraTareas(t) ? EstadoAcuerdo.EnFirme : EstadoAcuerdo.Archivado;

    /// <summary>Por qué no se puede comunicar (null si se puede). Pendiente de firmeza solo con una justificación expresa.</summary>
    public static string? ErrorComunicar(EstadoAcuerdo e, TipoAcuerdo t, bool tieneResponsable, string? excepcion)
    {
        if (!GeneraTareas(t)) return "Este tipo de acuerdo no genera tareas: no se comunica a un responsable.";
        if (e == EstadoAcuerdo.PendienteFirmeza && string.IsNullOrWhiteSpace(excepcion))
            return "El acuerdo todavía no está en firme. Para comunicarlo antes, indique la justificación (queda en la bitácora).";
        if (e is not (EstadoAcuerdo.PendienteFirmeza or EstadoAcuerdo.EnFirme)) return "El acuerdo ya se comunicó.";
        return tieneResponsable ? null : "Asigne primero un responsable.";
    }

    /// <summary>Estado al registrarse (salir de borrador).</summary>
    public static EstadoAcuerdo EstadoAlRegistrar(TipoAcuerdo t, AprobacionAcuerdo a) => FirmeAlAprobarse(a) ? EstadoAlQuedarFirme(t) : EstadoAcuerdo.PendienteFirmeza;

    /// <summary>Fecha de vencimiento: días hábiles desde la comunicación, fecha fija o sin plazo.</summary>
    public static DateOnly? Vencimiento(PlazoAcuerdo tipo, int? dias, DateOnly? fija, DateOnly desde, IReadOnlyCollection<Feriado> feriados) => tipo switch
    {
        PlazoAcuerdo.DiasHabiles => CalendarioHabil.Sumar(desde, Math.Max(1, dias ?? 1), feriados),
        PlazoAcuerdo.FechaFija => fija,
        _ => null,
    };

    public static bool Atrasado(EstadoAcuerdo e, DateOnly? vence, DateOnly hoy) => Activos.Contains(e) && vence is { } v && v < hoy;

    /// <summary>Días hábiles de atraso (0 si no está atrasado).</summary>
    public static int DiasAtraso(EstadoAcuerdo e, DateOnly? vence, DateOnly hoy, IReadOnlyCollection<Feriado> feriados)
        => Atrasado(e, vence, hoy) ? Math.Max(1, -CalendarioHabil.Restantes(hoy, vence!.Value, feriados)) : 0;

    /// <summary>Rojo si está atrasado, ámbar si faltan <paramref name="umbral"/> días hábiles o menos, verde en otro caso; null si no está en curso.</summary>
    public static string? Semaforo(EstadoAcuerdo e, DateOnly? vence, DateOnly hoy, IReadOnlyCollection<Feriado> feriados, int umbral = UmbralAmbar)
    {
        if (!Activos.Contains(e) && e != EstadoAcuerdo.EnValidacion) return null;
        if (vence is not { } v) return "verde";
        if (Atrasado(e, v, hoy)) return "rojo";
        if (e == EstadoAcuerdo.EnValidacion) return "verde";
        return CalendarioHabil.Restantes(hoy, v, feriados) <= umbral ? "ambar" : "verde";
    }

    /// <summary>Por qué no se puede registrar avance (null si se puede).</summary>
    public static string? ErrorAvance(EstadoAcuerdo e, int porcentaje)
    {
        if (!Activos.Contains(e)) return e switch
        {
            EstadoAcuerdo.EnValidacion => "El acuerdo está en validación: espere la respuesta de la Secretaría.",
            EstadoAcuerdo.PendienteFirmeza => "El acuerdo todavía no está en firme.",
            EstadoAcuerdo.Cumplido => "El acuerdo ya se cumplió.",
            _ => "El acuerdo no admite avances en su estado actual.",
        };
        return porcentaje is < 0 or > 100 ? "El avance va de 0 a 100 %." : null;
    }

    /// <summary>Estado tras un avance: finalizar lo pasa a En validación; el primer avance mayor que 0 lo pasa a En proceso.</summary>
    public static EstadoAcuerdo TrasAvance(EstadoAcuerdo e, int porcentaje, bool finalizar)
        => finalizar ? EstadoAcuerdo.EnValidacion : e == EstadoAcuerdo.PorIniciar && porcentaje > 0 ? EstadoAcuerdo.EnProceso : e;

    /// <summary>Estado tras la validación de la Secretaría.</summary>
    public static EstadoAcuerdo TrasValidacion(bool aprobado) => aprobado ? EstadoAcuerdo.Cumplido : EstadoAcuerdo.EnProceso;

    public static bool CumplidoATiempo(DateTimeOffset? cumplido, DateOnly? vence)
        => cumplido is { } c && (vence is not { } v || DateOnly.FromDateTime(c.UtcDateTime) <= v);

    /// <summary>Se suspende lo que todavía no termina: ni cumplido, ni archivado, ni borrador, ni ya suspendido.</summary>
    public static string? ErrorSuspender(EstadoAcuerdo e) => e switch
    {
        EstadoAcuerdo.Suspendido => "El acuerdo ya está suspendido.",
        EstadoAcuerdo.Cumplido or EstadoAcuerdo.Archivado => "Un acuerdo cumplido o archivado no se suspende.",
        EstadoAcuerdo.Borrador => "Un borrador no se suspende: descártelo o regístrelo.",
        _ => null,
    };

    /// <summary>Días hábiles que quedaban al suspender (0 si ya estaba vencido; null si no tiene plazo).</summary>
    public static int? DiasAlSuspender(DateOnly? vence, DateOnly hoy, IReadOnlyCollection<Feriado> feriados)
        => vence is { } v ? Math.Max(0, CalendarioHabil.Restantes(hoy, v, feriados)) : null;

    /// <summary>
    /// Nuevo vencimiento al reactivar: los días hábiles que quedaban, contados desde hoy. Si ya estaba vencido
    /// al suspenderse, vence hoy mismo (el órgano puede conceder después una prórroga).
    /// </summary>
    public static DateOnly? VenceAlReactivar(int? diasRestantes, DateOnly hoy, IReadOnlyCollection<Feriado> feriados)
        => diasRestantes is { } d ? d <= 0 ? hoy : CalendarioHabil.Sumar(hoy, d, feriados) : null;

    /// <summary>El acta se da por aprobada al firmarla todos los que deben: la Presidencia y la Secretaría del órgano.</summary>
    public static bool ActaFirmadaPorTodos(IReadOnlyCollection<Guid> deben, IReadOnlyCollection<Guid> firmaron)
        => deben.Count > 0 && deben.All(firmaron.Contains);

    /// <summary>Un borrador todavía no es un acuerdo: no admite recursos, vínculos con otros acuerdos ni correcciones.</summary>
    public static string? ErrorRecurso(EstadoAcuerdo e)
        => e == EstadoAcuerdo.Borrador ? "Un borrador no admite recursos: regístrelo primero." : null;

    /// <summary>Un recurso rechazado no deja sin efecto el acuerdo.</summary>
    public static string? ErrorArchivarPorRecurso(ResultadoRecurso r, bool archivar)
        => archivar && r == ResultadoRecurso.Rechazado ? "Un recurso rechazado no deja sin efecto el acuerdo." : null;

    /// <summary>
    /// Qué pasa con el acuerdo al resolver un recurso: se archiva si el órgano lo acoge y lo deja sin efecto; se reactiva si estaba suspendido
    /// por un recurso con efecto suspensivo y ya no queda otro igual pendiente; en otro caso sigue como está.
    /// </summary>
    public static EfectoResolucion EfectoDeResolucion(ResultadoRecurso r, bool archivar, bool recursoSuspensivo, bool suspendidoPorRecurso,
        bool otrosSuspensivosPendientes, EstadoAcuerdo estado)
    {
        if (archivar && r != ResultadoRecurso.Rechazado && estado is not (EstadoAcuerdo.Cumplido or EstadoAcuerdo.Archivado)) return EfectoResolucion.Archivar;
        if (recursoSuspensivo && suspendidoPorRecurso && !otrosSuspensivosPendientes && estado == EstadoAcuerdo.Suspendido) return EfectoResolucion.Reactivar;
        return EfectoResolucion.Ninguno;
    }

    public static bool DejaSinEfecto(TipoRelacionAcuerdo t) => t is TipoRelacionAcuerdo.Revoca or TipoRelacionAcuerdo.Deroga;

    /// <summary>Por qué no se pueden relacionar dos acuerdos (null si se puede).</summary>
    public static string? ErrorRelacion(TipoRelacionAcuerdo t, Guid acuerdoId, Guid anteriorId, EstadoAcuerdo estado, bool firme)
    {
        if (acuerdoId == anteriorId) return "Un acuerdo no se relaciona consigo mismo.";
        if (estado == EstadoAcuerdo.Borrador) return "Un borrador no modifica otros acuerdos: regístrelo primero.";
        if (DejaSinEfecto(t) && !firme) return "Para revocar o derogar otro acuerdo, este debe estar en firme.";
        return null;
    }

    /// <summary>Revocar o derogar archiva el acuerdo anterior si todavía no había terminado; modificar o aclarar no cambia su estado.</summary>
    public static EstadoAcuerdo? EstadoTrasRelacion(TipoRelacionAcuerdo t, EstadoAcuerdo anterior)
        => DejaSinEfecto(t) && anterior is not (EstadoAcuerdo.Cumplido or EstadoAcuerdo.Archivado or EstadoAcuerdo.Borrador) ? EstadoAcuerdo.Archivado : null;

    /// <summary>La corrección de errores materiales es para acuerdos ya comunicados; antes se edita el texto directamente.</summary>
    public static string? ErrorCorreccion(EstadoAcuerdo e) => e switch
    {
        EstadoAcuerdo.Borrador => "Un borrador se edita directamente.",
        EstadoAcuerdo.PendienteFirmeza or EstadoAcuerdo.EnFirme => "Mientras no se comunique, el texto se edita directamente con «Editar».",
        _ => null,
    };

    /// <summary>Dentro de la misma unidad el responsable traslada solo; fuera de ella decide la Secretaría.</summary>
    public static bool TrasladoDirecto(Guid? unidadOrigen, Guid? unidadDestino) => unidadOrigen is not null && unidadOrigen == unidadDestino;

    public static string NombreRecurso(TipoRecurso t) => t switch
    {
        TipoRecurso.Revocatoria => "revocatoria",
        TipoRecurso.Apelacion => "apelación",
        TipoRecurso.Revision => "revisión",
        TipoRecurso.ExtraordinarioRevision => "extraordinario de revisión",
        _ => "veto",
    };

    /// <summary>Número único ÓRGANO-ARTÍCULO-SESIÓN-AÑO. La sesión «12-2026» se toma como 12; el año sale de la fecha de la sesión.</summary>
    public static string Numero(string organo, string articulo, string sesion, DateOnly fecha)
    {
        var s = AnioFinal().Replace(sesion.Trim(), "");
        return $"{Limpio(organo)}-{Limpio(articulo)}-{Limpio(s)}-{fecha.Year}";
    }

    private static string Limpio(string t) => NoValido().Replace(t.Trim().ToUpperInvariant(), "");

    // ── Seguimiento periódico (HU-17) ──

    /// <summary>Vencimientos de los informes: cada N meses desde el inicio hasta el fin (inclusive). Si cae en día inhábil, pasa al siguiente hábil.</summary>
    public static IReadOnlyList<DateOnly> FechasInformes(DateOnly inicio, Periodicidad p, DateOnly fin, IReadOnlyCollection<Feriado> feriados, int maximo = 120)
    {
        var r = new List<DateOnly>();
        for (var k = 1; r.Count < maximo; k++)
        {
            var d = inicio.AddMonths(k * (int)p);
            if (d > fin) break;
            while (!CalendarioHabil.EsHabil(d, feriados)) d = d.AddDays(1);
            r.Add(d);
        }
        return r;
    }

    public static string? ErrorPeriodicidad(TipoAcuerdo t, EstadoAcuerdo e, Periodicidad p, DateOnly inicio, DateOnly fin)
    {
        if (t != TipoAcuerdo.SeguimientoPeriodico) return "Solo los acuerdos de seguimiento periódico llevan informes.";
        if (!Activos.Contains(e)) return "Programe los informes cuando el acuerdo esté comunicado y en curso.";
        if (!Enum.IsDefined(p)) return "Periodicidad no válida.";
        var primero = inicio.AddMonths((int)p);
        if (fin < primero) return $"Con esa periodicidad, la fecha de fin debe ser el {primero:dd/MM/yyyy} o posterior.";
        if (fin > inicio.AddYears(10)) return "El seguimiento no puede pasar de 10 años.";
        return null;
    }

    /// <summary>El acuerdo vence con el próximo informe que falta (pendiente o devuelto); los presentados esperan a la Secretaría.</summary>
    public static DateOnly? ProximoInforme(IEnumerable<(DateOnly Vence, EstadoInforme Estado)> informes)
        => informes.Where(x => x.Estado is EstadoInforme.Pendiente or EstadoInforme.Devuelto).Select(x => (DateOnly?)x.Vence).Min();

    public static int AvanceInformes(int aceptados, int total) => total == 0 ? 0 : aceptados * 100 / total;

    /// <summary>Todos los informes aceptados: el acuerdo queda cumplido.</summary>
    public static bool InformesCompletos(IReadOnlyCollection<EstadoInforme> estados) => estados.Count > 0 && estados.All(x => x == EstadoInforme.Aceptado);

    /// <summary>
    /// Corre una fecha de informe los días naturales que estuvo suspendido el acuerdo; si cae en día inhábil, pasa al siguiente hábil.
    /// </summary>
    public static DateOnly CorrerInforme(DateOnly vence, int dias, IReadOnlyCollection<Feriado> feriados)
    {
        var d = vence.AddDays(Math.Max(0, dias));
        while (!CalendarioHabil.EsHabil(d, feriados)) d = d.AddDays(1);
        return d;
    }

    /// <summary>Los informes se presentan en orden: no se presenta uno si queda pendiente o devuelto alguno anterior.</summary>
    public static string? ErrorOrdenInforme(int numero, IEnumerable<(int Numero, EstadoInforme Estado)> informes)
        => informes.Where(x => x.Numero < numero && x.Estado is EstadoInforme.Pendiente or EstadoInforme.Devuelto).Select(x => (int?)x.Numero).Min() is { } antes
            ? $"Primero presente el informe {antes}."
            : null;

    /// <summary>
    /// Prórroga de un acuerdo periódico: corre solo el informe que vence, y no puede pasar al siguiente (los informes conservan su orden).
    /// </summary>
    public static string? ErrorProrrogaInforme(DateOnly propuesta, DateOnly? siguiente)
        => siguiente is { } s && propuesta >= s ? $"La nueva fecha debe ser anterior al informe siguiente, que vence el {s:dd/MM/yyyy}." : null;

    public static string? ErrorPresentarInforme(EstadoInforme e) => e switch
    {
        EstadoInforme.Presentado => "Ese informe ya se presentó y espera la revisión de la Secretaría.",
        EstadoInforme.Aceptado => "Ese informe ya fue aceptado.",
        _ => null,
    };

    public static string NombrePeriodicidad(Periodicidad p) => p switch
    {
        Periodicidad.Mensual => "mensual", Periodicidad.Bimestral => "bimestral", Periodicidad.Trimestral => "trimestral",
        Periodicidad.Semestral => "semestral", _ => "anual",
    };

    // ── Portal de transparencia (HU-31) ──

    /// <summary>Se publica solo si el órgano lo tiene activo, es público, está en firme en adelante y nadie lo retiró.</summary>
    public static bool PublicableEnPortal(bool organoPublica, string nivelAcceso, bool firme, EstadoAcuerdo e, bool retirado)
        => organoPublica && nivelAcceso == NivelesAcceso.Publico && firme && !retirado && PortalAcuerdosApi.Publicables.Contains(e);

    public static string? ErrorPortal(bool retirar, bool yaRetirado) => (retirar, yaRetirado) switch
    {
        (true, true) => "El acuerdo ya está retirado del portal.",
        (false, false) => "El acuerdo no está retirado del portal.",
        _ => null,
    };

    // ── Orden del día (capacidad 16) ──

    /// <summary>Se avisa una sola vez, en los días previos a la sesión (por omisión, 3 días naturales antes).</summary>
    public static bool AvisarOrdenDelDia(DateOnly fechaSesion, DateOnly hoy, bool yaAvisado, int diasAntes = 3)
        => !yaAvisado && fechaSesion >= hoy && fechaSesion.DayNumber - hoy.DayNumber <= diasAntes;

    [GeneratedRegex(@"[-/ ]\d{4}$")]
    private static partial Regex AnioFinal();

    [GeneratedRegex(@"[^A-Z0-9ÁÉÍÓÚÑ.]")]
    private static partial Regex NoValido();
}
