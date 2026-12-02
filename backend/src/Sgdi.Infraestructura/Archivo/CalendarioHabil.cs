using Sgdi.Dominio.Archivo;

namespace Sgdi.Infraestructura.Archivo;

/// <summary>
/// Cómputo de plazos en días hábiles: no cuentan sábados, domingos ni los días no hábiles registrados (los anuales se
/// repiten cada año en el mismo día y mes). El plazo empieza a correr el día hábil siguiente al de la recepción.
/// </summary>
public static class CalendarioHabil
{
    public static bool EsHabil(DateOnly d, IReadOnlyCollection<Feriado> feriados)
        => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)
           && !feriados.Any(f => f.Anual ? f.Fecha.Month == d.Month && f.Fecha.Day == d.Day : f.Fecha == d);

    /// <summary>Fecha en que vence un plazo de <paramref name="dias"/> días hábiles contados desde el día siguiente.</summary>
    public static DateOnly Sumar(DateOnly desde, int dias, IReadOnlyCollection<Feriado> feriados)
    {
        var d = desde;
        for (var n = 0; n < dias;)
        {
            d = d.AddDays(1);
            if (EsHabil(d, feriados)) n++;
        }
        return d;
    }

    /// <summary>Días hábiles que faltan desde <paramref name="hoy"/> hasta el vencimiento (negativo si ya venció).</summary>
    public static int Restantes(DateOnly hoy, DateOnly vence, IReadOnlyCollection<Feriado> feriados)
    {
        if (hoy == vence) return 0;
        var (inicio, fin, signo) = hoy < vence ? (hoy, vence, 1) : (vence, hoy, -1);
        var n = 0;
        for (var d = inicio.AddDays(1); d <= fin; d = d.AddDays(1)) if (EsHabil(d, feriados)) n++;
        return n * signo;
    }
}
