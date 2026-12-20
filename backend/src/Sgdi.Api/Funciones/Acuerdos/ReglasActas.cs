using System.Globalization;
using Sgdi.Dominio.Acuerdos;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>Un voto para calcular el resultado: quién, en qué sentido y si es quien preside (voto de calidad).</summary>
public sealed record VotoComputo(Guid UsuarioId, SentidoVotoSesion Sentido, bool Preside);

/// <summary>Resultado de una votación según la mayoría que exige.</summary>
public sealed record ComputoVotacion(int Base, int AFavor, int EnContra, int Inhibidos, ResultadoVotacion Resultado, bool VotoCalidad);

/// <summary>
/// Reglas de las sesiones y las actas de órganos colegiados del sector público costarricense. Viven en el servidor y tienen
/// pruebas; la interfaz solo muestra lo que permiten.
/// <list type="bullet">
/// <item>Art. 52 LGAP: la extraordinaria se convoca con 24 horas de antelación y con el orden del día; sin ese requisito es
/// válida si asisten todos los miembros y lo acuerdan por unanimidad.</item>
/// <item>Art. 53: quórum de mayoría absoluta; en segunda convocatoria basta la tercera parte.</item>
/// <item>Art. 54: acuerdos por mayoría absoluta de los presentes; fuera del orden del día, solo con dos tercios presentes y
/// urgencia declarada por todos.</item>
/// <item>Art. 49: la Presidencia resuelve el empate con su voto de calidad.</item>
/// <item>Art. 55: el recurso de revisión se resuelve al conocerse el acta.</item>
/// <item>Art. 56: firmeza al aprobarse el acta en la siguiente sesión o por dos tercios de la totalidad; firman la Presidencia
/// y quienes hicieron constar su voto disidente.</item>
/// <item>Art. 57: el voto contrario razonado exime de responsabilidad.</item>
/// </list>
/// </summary>
internal static class ReglasActas
{
    public static readonly CultureInfo Cr = CultureInfo.GetCultureInfo("es-CR");

    // ── Quórum y mayorías ──

    /// <summary>Integrantes con voto para el quórum: los que fija su ley o, si no se indicó, los miembros activos con voto.</summary>
    public static int Integrantes(int fijados, int miembrosConVoto) => fijados > 0 ? fijados : miembrosConVoto;

    public static int MayoriaAbsoluta(int n) => n <= 0 ? 0 : n / 2 + 1;

    /// <summary>Dos tercios de la totalidad (firmeza, art. 56.2; y presentes para tratar un asunto urgente, art. 54.4).</summary>
    public static int DosTercios(int n) => n <= 0 ? 0 : (2 * n + 2) / 3;

    /// <summary>Quórum: mayoría absoluta de los integrantes; en segunda convocatoria, la tercera parte (art. 53.2).</summary>
    public static int Quorum(int integrantes, bool segundaConvocatoria)
        => integrantes <= 0 ? 0 : segundaConvocatoria ? (integrantes + 2) / 3 : MayoriaAbsoluta(integrantes);

    public static bool HayQuorum(int presentesConVoto, int integrantes, bool segunda) => integrantes > 0 && presentesConVoto >= Quorum(integrantes, segunda);

    /// <summary>
    /// Resultado de la votación. La base son los presentes con voto que no se inhibieron. Absoluta: más de la mitad de la base;
    /// en empate decide la Presidencia. Dos tercios: de la totalidad de los integrantes. Unanimidad: toda la base a favor.
    /// </summary>
    public static ComputoVotacion Computar(IReadOnlyList<VotoComputo> votos, MayoriaRequerida mayoria, int integrantes)
    {
        var aFavor = votos.Count(v => v.Sentido == SentidoVotoSesion.AFavor);
        var enContra = votos.Count(v => v.Sentido == SentidoVotoSesion.EnContra);
        var inhibidos = votos.Count(v => v.Sentido == SentidoVotoSesion.Inhibido);
        var b = aFavor + enContra;
        var calidad = false;
        bool aprobada;
        switch (mayoria)
        {
            case MayoriaRequerida.DosTerciosTotalidad:
                aprobada = aFavor >= DosTercios(integrantes);
                break;
            case MayoriaRequerida.Unanimidad:
                aprobada = b > 0 && enContra == 0;
                break;
            default:
                if (b > 0 && aFavor == enContra && votos.FirstOrDefault(v => v.Preside) is { Sentido: not SentidoVotoSesion.Inhibido } p)
                {
                    calidad = true;
                    aprobada = p.Sentido == SentidoVotoSesion.AFavor;
                }
                else aprobada = b > 0 && aFavor >= MayoriaAbsoluta(b);
                break;
        }
        return new ComputoVotacion(b, aFavor, enContra, inhibidos, aprobada ? ResultadoVotacion.Aprobada : ResultadoVotacion.Rechazada, calidad);
    }

    /// <summary>Por qué la lista de votos no es válida (null si lo es): cada miembro presente con voto vota una sola vez.</summary>
    public static string? ErrorVotos(IReadOnlyCollection<Guid> presentesConVoto, IReadOnlyList<(Guid UsuarioId, SentidoVotoSesion Sentido, string? Razonamiento)> votos)
    {
        if (presentesConVoto.Count == 0) return "No hay miembros presentes con voto: registre la asistencia.";
        if (votos.Select(v => v.UsuarioId).Distinct().Count() != votos.Count) return "Cada miembro vota una sola vez.";
        if (votos.Any(v => !presentesConVoto.Contains(v.UsuarioId))) return "Solo votan los miembros con voto presentes en la sesión.";
        if (presentesConVoto.Any(p => votos.All(v => v.UsuarioId != p)))
            return "Todos los miembros presentes con voto deben votar (a favor o en contra). Si alguno tiene impedimento, márquelo como inhibido con su motivo.";
        if (votos.Any(v => v.Sentido == SentidoVotoSesion.Inhibido && string.IsNullOrWhiteSpace(v.Razonamiento)))
            return "Indique el motivo de cada inhibición (art. 230 LGAP).";
        return null;
    }

    /// <summary>La firmeza inmediata exige dos tercios de la totalidad de los integrantes (art. 56.2).</summary>
    public static bool FirmezaValida(int votosFirmeza, int integrantes) => integrantes > 0 && votosFirmeza >= DosTercios(integrantes);

    /// <summary>Un asunto fuera del orden del día: presentes al menos dos tercios y urgencia declarada por todos (art. 54.4).</summary>
    public static string? ErrorUrgencia(int presentesConVoto, int integrantes, bool unanime)
    {
        if (presentesConVoto < DosTercios(integrantes))
            return $"Para tratar un asunto fuera del orden del día deben estar presentes al menos {DosTercios(integrantes)} de los {integrantes} integrantes (art. 54.4 LGAP).";
        return unanime ? null : "La urgencia debe declararla por unanimidad la totalidad de los miembros presentes (art. 54.4 LGAP).";
    }

    // ── Convocatoria ──

    /// <summary>
    /// Advertencia de convocatoria (null si está en regla). La extraordinaria requiere 24 horas de antelación y el orden del día
    /// (art. 52.2); la ordinaria no requiere convocatoria (art. 52.1).
    /// </summary>
    public static string? AdvertenciaConvocatoria(TipoSesionOrgano tipo, DateTimeOffset? convocadaEn, DateTimeOffset inicio, bool urgente)
    {
        if (tipo == TipoSesionOrgano.Ordinaria) return null;
        if (convocadaEn is null) return "La sesión extraordinaria no ha sido convocada.";
        if (!urgente && inicio - convocadaEn.Value < TimeSpan.FromHours(24))
            return "La sesión extraordinaria se convocó con menos de 24 horas de antelación (art. 52.2 LGAP).";
        return null;
    }

    /// <summary>
    /// Si la convocatoria no está en regla, la sesión solo es válida si asisten todos los integrantes y así lo acuerdan por
    /// unanimidad (art. 52.4). Devuelve el error para iniciar, o null.
    /// </summary>
    public static string? ErrorInicio(string? advertenciaConvocatoria, int presentesConVoto, int integrantes, bool dispensaUnanime)
    {
        if (advertenciaConvocatoria is null) return null;
        if (presentesConVoto >= integrantes && integrantes > 0 && dispensaUnanime) return null;
        return $"{advertenciaConvocatoria} Solo puede sesionar si asisten todos los integrantes ({integrantes}) y dispensan por unanimidad el requisito (art. 52.4 LGAP).";
    }

    // ── Aprobación y firmas del acta ──

    /// <summary>Estado del acta teniendo en cuenta las aprobadas antes del módulo (solo con la marca de aprobación).</summary>
    public static EstadoActaSesion EstadoEfectivo(EstadoActaSesion e, bool actaAprobada) => actaAprobada && e < EstadoActaSesion.Aprobada ? EstadoActaSesion.Aprobada : e;

    /// <summary>El acta se aprueba en una sesión posterior del mismo órgano (art. 56.2: «en la siguiente sesión ordinaria»).</summary>
    public static string? ErrorAprobarActa(SesionOrgano acta, SesionOrgano en)
    {
        if (acta.Id == en.Id) return $"El acta de la sesión {acta.Numero} no se aprueba en la misma sesión.";
        if (acta.OrganoId != en.OrganoId) return "El acta se aprueba en una sesión del mismo órgano.";
        if (acta.ActaAprobada) return $"El acta de la sesión {acta.Numero} ya está aprobada.";
        if (acta.Fecha > en.Fecha || (acta.Fecha == en.Fecha && acta.Consecutivo > 0 && en.Consecutivo > 0 && acta.Consecutivo >= en.Consecutivo))
            return $"El acta de la sesión {acta.Numero} solo se aprueba en una sesión posterior.";
        if (acta.Estado is EstadoSesionOrgano.Cancelada or EstadoSesionOrgano.SinQuorum) return $"La sesión {acta.Numero} no se celebró.";
        return null;
    }

    /// <summary>Firmantes del acta: quien presidió, quienes votaron en contra (art. 56.3) y, si el órgano lo pide, la Secretaría.</summary>
    public static IReadOnlyList<Guid> Firmantes(Guid? preside, IEnumerable<Guid> disidentes, IEnumerable<Guid> secretaria, bool firmaSecretaria)
    {
        var r = new List<Guid>();
        if (preside is { } p) r.Add(p);
        foreach (var d in disidentes) if (!r.Contains(d)) r.Add(d);
        if (firmaSecretaria) foreach (var s in secretaria) if (!r.Contains(s)) r.Add(s);
        return r;
    }

    // ── Numeración (NTN-006) ──

    /// <summary>Consecutivo anual de tres dígitos, compartido por ordinarias y extraordinarias: «001-2026».</summary>
    public static string NumeroSesion(int consecutivo, int anio) => $"{consecutivo:000}-{anio}";

    /// <summary>Título del acta: «SESIÓN ORDINARIA JD-001-2026».</summary>
    public static string TituloActa(string codigoOrgano, SesionOrgano s)
        => $"SESIÓN {(s.Tipo == TipoSesionOrgano.Ordinaria ? "ORDINARIA" : "EXTRAORDINARIA")} {codigoOrgano}-{s.Numero}".ToUpper(Cr);

    /// <summary>Artículo del acuerdo: el del punto; si en el mismo punto se toma más de uno, «5.2», «5.3»…</summary>
    public static string ArticuloAcuerdo(string numeroPunto, int acuerdosPrevios) => acuerdosPrevios == 0 ? numeroPunto : $"{numeroPunto}.{acuerdosPrevios + 1}";

    public static string Romano(int n)
    {
        if (n <= 0 || n >= 4000) return n.ToString(Cr);
        (int v, string s)[] t = [(1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I")];
        var r = new System.Text.StringBuilder();
        foreach (var (v, s) in t) while (n >= v) { r.Append(s); n -= v; }
        return r.ToString();
    }

    // ── Números, fechas y horas en letras (NTN-006: número de sesión, fecha y hora se escriben en letras) ──

    private static readonly string[] Unidades =
        ["cero", "uno", "dos", "tres", "cuatro", "cinco", "seis", "siete", "ocho", "nueve", "diez", "once", "doce", "trece", "catorce", "quince",
         "dieciséis", "diecisiete", "dieciocho", "diecinueve", "veinte", "veintiuno", "veintidós", "veintitrés", "veinticuatro", "veinticinco",
         "veintiséis", "veintisiete", "veintiocho", "veintinueve"];
    private static readonly string[] Decenas = ["", "", "", "treinta", "cuarenta", "cincuenta", "sesenta", "setenta", "ochenta", "noventa"];
    private static readonly string[] Centenas = ["", "ciento", "doscientos", "trescientos", "cuatrocientos", "quinientos", "seiscientos", "setecientos", "ochocientos", "novecientos"];

    /// <summary>Número en letras (0 a 999 999). «uno» se apocopa a «un» delante de «mil».</summary>
    public static string EnLetras(int n)
    {
        if (n < 0) return "menos " + EnLetras(-n);
        if (n < 30) return Unidades[n];
        if (n < 100) return Decenas[n / 10] + (n % 10 == 0 ? "" : " y " + Unidades[n % 10]);
        if (n == 100) return "cien";
        if (n < 1000) return Centenas[n / 100] + (n % 100 == 0 ? "" : " " + EnLetras(n % 100));
        if (n < 1_000_000)
        {
            var miles = n / 1000;
            var cabeza = miles == 1 ? "mil" : Apocope(EnLetras(miles)) + " mil";
            return cabeza + (n % 1000 == 0 ? "" : " " + EnLetras(n % 1000));
        }
        return n.ToString(Cr);
    }

    /// <summary>«veintiuno mil» → «veintiún mil»; «treinta y uno mil» → «treinta y un mil».</summary>
    private static string Apocope(string t) => t.EndsWith("veintiuno", StringComparison.Ordinal) ? t[..^9] + "veintiún" : t.EndsWith("uno", StringComparison.Ordinal) ? t[..^1] : t;

    private static string Femenino(string t) => t.EndsWith("uno", StringComparison.Ordinal) ? t[..^1] + "a" : t;

    private static readonly string[] Meses = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "setiembre", "octubre", "noviembre", "diciembre"];

    /// <summary>«veinte de diciembre de dos mil veintiséis» (el día 1 se escribe «primero»).</summary>
    public static string FechaEnLetras(DateOnly f) => $"{(f.Day == 1 ? "primero" : EnLetras(f.Day))} de {Meses[f.Month - 1]} de {EnLetras(f.Year)}";

    /// <summary>Hora de 24 horas en letras: «catorce horas con treinta minutos», «nueve horas», «una hora con cinco minutos».</summary>
    public static string HoraEnLetras(TimeOnly h)
    {
        // «hora» es femenino (veintiuna horas); «minuto», masculino con apócope (veintiún minutos).
        var horas = h.Hour == 1 ? "una hora" : $"{Femenino(EnLetras(h.Hour))} horas";
        return h.Minute == 0 ? horas : $"{horas} con {(h.Minute == 1 ? "un minuto" : Apocope(EnLetras(h.Minute)) + " minutos")}";
    }

    /// <summary>«uno-dos mil veintiséis» para el número de sesión 001-2026; si no sigue ese formato, se deja tal cual.</summary>
    public static string NumeroSesionEnLetras(SesionOrgano s)
        => s.Consecutivo > 0 ? $"{EnLetras(s.Consecutivo)}-{EnLetras(s.Fecha.Year)}" : s.Numero;

    public static string Nombre(ModalidadSesion m) => m switch { ModalidadSesion.Virtual => "virtual", ModalidadSesion.Hibrida => "híbrida", _ => "presencial" };

    public static string Nombre(TipoPuntoSesion t) => t switch
    {
        TipoPuntoSesion.AprobacionOrdenDelDia => "Aprobación del orden del día",
        TipoPuntoSesion.AprobacionActas => "Aprobación de actas",
        TipoPuntoSesion.Correspondencia => "Correspondencia",
        TipoPuntoSesion.Informe => "Informe",
        TipoPuntoSesion.Resolucion => "Asunto para resolver",
        TipoPuntoSesion.Mocion => "Moción",
        TipoPuntoSesion.AsuntosVarios => "Asuntos varios",
        _ => "Otro",
    };
}
