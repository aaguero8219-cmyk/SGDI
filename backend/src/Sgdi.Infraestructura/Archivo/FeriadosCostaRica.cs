using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Infraestructura.Archivo;

/// <summary>
/// Feriados de Costa Rica (Código de Trabajo, art. 148 y sus reformas): los de fecha fija se registran como anuales; Jueves y
/// Viernes Santo, que dependen de la Pascua, como fechas de un año. Los traslados a lunes que alguna ley disponga para un año
/// se ajustan a mano en el calendario.
/// </summary>
public static class FeriadosCostaRica
{
    public static readonly (int Mes, int Dia, string Nombre)[] Fijos =
    [
        (1, 1, "Año Nuevo"),
        (4, 11, "Día de Juan Santamaría"),
        (5, 1, "Día Internacional del Trabajo"),
        (7, 25, "Anexión del Partido de Nicoya"),
        (8, 2, "Día de la Virgen de los Ángeles"),
        (8, 15, "Día de la Madre"),
        (8, 31, "Día de la Persona Negra y la Cultura Afrocostarricense"),
        (9, 15, "Día de la Independencia"),
        (12, 1, "Día de la Abolición del Ejército"),
        (12, 25, "Navidad"),
    ];

    /// <summary>Domingo de Pascua (algoritmo gregoriano anónimo, de Meeus/Jones/Butcher).</summary>
    public static DateOnly Pascua(int anio)
    {
        int a = anio % 19, b = anio / 100, c = anio % 100, d = b / 4, e = b % 4, f = (b + 8) / 25, g = (b - f + 1) / 3;
        int h = (19 * a + b - d - g + 15) % 30, i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7, m = (a + 11 * h + 22 * l) / 451;
        int mes = (h + l - 7 * m + 114) / 31, dia = (h + l - 7 * m + 114) % 31 + 1;
        return new DateOnly(anio, mes, dia);
    }

    /// <summary>Los que faltan en <paramref name="existentes"/> para <paramref name="anio"/>: los fijos (anuales) y la Semana Santa de ese año.</summary>
    public static List<Feriado> Faltantes(int anio, IReadOnlyCollection<Feriado> existentes)
    {
        var nuevos = new List<Feriado>();
        foreach (var (mes, dia, nombre) in Fijos)
        {
            var fecha = new DateOnly(anio, mes, dia);
            if (existentes.Any(f => f.Anual ? f.Fecha.Month == mes && f.Fecha.Day == dia : f.Fecha == fecha)) continue;
            nuevos.Add(new Feriado { Fecha = fecha, Nombre = nombre, Anual = true });
        }
        var pascua = Pascua(anio);
        foreach (var (fecha, nombre) in new[] { (pascua.AddDays(-3), "Jueves Santo"), (pascua.AddDays(-2), "Viernes Santo") })
            if (!existentes.Any(f => !f.Anual && f.Fecha == fecha)) nuevos.Add(new Feriado { Fecha = fecha, Nombre = nombre, Anual = false });
        return nuevos;
    }

    /// <summary>
    /// En diciembre, una vez por año: si el próximo año aún no tiene la Semana Santa (ni otro feriado de fecha propia), avisa a quienes
    /// gestionan el calendario. Devuelve 1 si avisó.
    /// </summary>
    public static async Task<int> RecordarProximoAnioAsync(SgdiDbContext db, ServicioNotificaciones avisos, DateOnly hoy, CancellationToken ct)
    {
        if (hoy.Month != 12) return 0;
        var proximo = hoy.Year + 1;
        var codigo = $"feriados-{proximo}";
        if (await db.Tareas.AnyAsync(t => t.Codigo == codigo, ct)) return 0;
        if (!FaltanMoviles(proximo, await db.Feriados.AsNoTracking().ToListAsync(ct))) return 0;
        db.Tareas.Add(new Sgdi.Dominio.Notificaciones.TareaProgramada { Codigo = codigo, UltimaEjecucion = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(ct);
        var pascua = Pascua(proximo);
        await avisos.APermisoAsync(Permisos.SolicitudesGestionar, new Aviso("feriados.proximo_anio", $"Calendario de {proximo}: falta la Semana Santa",
            $"Para que los plazos en días hábiles cuenten bien, registre los feriados de {proximo}. Jueves y Viernes Santo caen el {pascua.AddDays(-3):dd/MM} y el {pascua.AddDays(-2):dd/MM}; " +
            "puede cargarlos con «Precargar feriados de Costa Rica» y revisar los traslados que disponga la ley.", "/solicitudes?pestana=calendario",
            Datos: new Dictionary<string, string?> { ["anio"] = proximo.ToString(), ["jueves"] = pascua.AddDays(-3).ToString("dd/MM"), ["viernes"] = pascua.AddDays(-2).ToString("dd/MM") }), null, ct);
        return 1;
    }

    /// <summary>¿Falta registrar los feriados móviles del año? (ninguna fecha no anual registrada en ese año).</summary>
    public static bool FaltanMoviles(int anio, IReadOnlyCollection<Feriado> existentes) => !existentes.Any(f => !f.Anual && f.Fecha.Year == anio);
}
