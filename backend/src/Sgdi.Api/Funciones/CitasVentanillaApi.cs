using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record EspacioCita(string Hora, int Libres);
public sealed record DiaCitas(DateOnly Fecha, IReadOnlyList<EspacioCita> Espacios);
public sealed record AgendaPublica(bool Habilitadas, int Minutos, IReadOnlyList<string> Motivos, IReadOnlyList<DiaCitas> Dias);
public sealed record SolicitudCita(DateOnly Fecha, [Required, MaxLength(5)] string Hora, [Required, MaxLength(120)] string Motivo, [MaxLength(500)] string? Detalle,
    [Required, MinLength(3), MaxLength(200)] string Nombre, [Required, MaxLength(254), EmailAddress] string Correo, [MaxLength(40)] string? Telefono,
    [MaxLength(10)] string? CanalAvisoMovil, bool AceptaCondiciones);
public sealed record ClaveCita([Required, MaxLength(20)] string Codigo, [Required, MaxLength(20)] string Clave);
public sealed record CitaReservada(string Codigo, string Clave, DateOnly Fecha, string Hora, int Minutos, string Motivo);
public sealed record CitaPublica(string Codigo, DateOnly Fecha, string Hora, int Minutos, string Motivo, string Estado);
public sealed record CitaAgendaDto(Guid Id, string Codigo, string Hora, string Motivo, string? Detalle, string Nombre, string Correo, string? Telefono, string Estado,
    bool Recordada, string? AtendidaPor);
public sealed record CambioEstadoCita(EstadoCita Estado);

/// <summary>
/// Citas para la ventanilla: la persona reserva desde el portal un espacio libre en días hábiles (sin cuenta) y recibe la
/// confirmación y un recordatorio el día anterior, por correo y, si lo eligió, por SMS/WhatsApp. Recepción ve la agenda.
/// </summary>
public static class CitasVentanillaApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var p = app.MapGroup("/api/ciudadano/citas").WithTags("Citas de ventanilla").AllowAnonymous();
        p.MapGet("/agenda", Agenda);
        p.MapPost("", Reservar).RequireRateLimiting("auth");
        p.MapPost("/consultar", Consultar).RequireRateLimiting("auth");
        p.MapPost("/cancelar", Cancelar).RequireRateLimiting("auth");
        var g = app.MapGroup("/api/citas").WithTags("Citas de ventanilla").RequireAuthorization().RequierePermiso(Permisos.RecepcionGestionar);
        g.MapGet("", DelDia);
        g.MapPost("/{id:guid}/estado", CambiarEstado);
    }

    /// <summary>Horas de inicio de los espacios de un día a partir del horario («08:00-12:00,13:00-16:00») y la duración.</summary>
    public static IReadOnlyList<TimeOnly> Espacios(string? horario, int minutos)
    {
        var lista = new List<TimeOnly>();
        if (minutos < 5) return lista;
        foreach (var franja in (horario ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var partes = franja.Split('-', StringSplitOptions.TrimEntries);
            if (partes.Length != 2 || !TimeOnly.TryParseExact(partes[0], "H:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var ini)
                || !TimeOnly.TryParseExact(partes[1], "H:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fin) || fin <= ini) continue;
            for (var h = ini; h.AddMinutes(minutos) <= fin && h >= ini; h = h.AddMinutes(minutos)) lista.Add(h);
        }
        return lista.Distinct().Order().ToList();
    }

    private sealed record Config(bool Habilitadas, string Horario, int Minutos, int Cupos, int Dias, IReadOnlyList<string> Motivos, TimeZoneInfo Zona);

    private static async Task<Config> ConfigAsync(IServicioParametros p, CancellationToken ct)
    {
        TimeZoneInfo zona;
        try { zona = TimeZoneInfo.FindSystemTimeZoneById(await p.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "America/Costa_Rica"); }
        catch (TimeZoneNotFoundException) { zona = TimeZoneInfo.Utc; }
        var motivos = (await p.TextoAsync(ClavesParametro.CitasMotivos, ct) ?? "Otro").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return new(await p.BooleanoAsync(ClavesParametro.CitasHabilitadas, false, ct), await p.TextoAsync(ClavesParametro.CitasHorario, ct) ?? "08:00-12:00",
            Math.Clamp(await p.EnteroAsync(ClavesParametro.CitasMinutos, 20, ct), 5, 240), Math.Clamp(await p.EnteroAsync(ClavesParametro.CitasCupos, 1, ct), 1, 50),
            Math.Clamp(await p.EnteroAsync(ClavesParametro.CitasDias, 20, ct), 1, 90), motivos.Length == 0 ? ["Otro"] : motivos, zona);
    }

    /// <summary>Días hábiles reservables y, por espacio, cuántos cupos quedan. Hoy solo cuenta lo que empieza en más de 30 minutos.</summary>
    public static List<DiaCitas> Calcular(DateTimeOffset ahoraLocal, IReadOnlyList<TimeOnly> espacios, int cupos, int dias, IReadOnlyCollection<Feriado> feriados,
        IReadOnlyCollection<(DateOnly Fecha, TimeOnly Hora)> ocupadas)
    {
        var hoy = DateOnly.FromDateTime(ahoraLocal.DateTime);
        var minimo = TimeOnly.FromDateTime(ahoraLocal.DateTime.AddMinutes(30));
        var cruzaMedianoche = ahoraLocal.DateTime.AddMinutes(30).Date > ahoraLocal.DateTime.Date;
        var conteo = ocupadas.GroupBy(o => o).ToDictionary(g => g.Key, g => g.Count());
        var lista = new List<DiaCitas>();
        for (var d = hoy; lista.Count < dias && d <= hoy.AddDays(dias * 3 + 14); d = d.AddDays(1))
        {
            if (!CalendarioHabil.EsHabil(d, feriados)) continue;
            var libres = espacios.Where(h => d > hoy || (!cruzaMedianoche && h >= minimo))
                .Select(h => new EspacioCita(h.ToString("HH:mm", CultureInfo.InvariantCulture), Math.Max(0, cupos - conteo.GetValueOrDefault((d, h)))))
                .ToList();
            if (libres.Count > 0) lista.Add(new DiaCitas(d, libres));
            else if (d > hoy) lista.Add(new DiaCitas(d, []));
        }
        return lista;
    }

    private static async Task<(Config C, List<DiaCitas> Dias)> AgendaAsync(SgdiDbContext db, IServicioParametros p, TimeProvider reloj, CancellationToken ct)
    {
        var c = await ConfigAsync(p, ct);
        if (!c.Habilitadas) return (c, []);
        var ahora = TimeZoneInfo.ConvertTime(reloj.GetUtcNow(), c.Zona);
        var hoy = DateOnly.FromDateTime(ahora.DateTime);
        var feriados = await db.Feriados.AsNoTracking().ToListAsync(ct);
        var ocupadas = await db.CitasVentanilla.AsNoTracking().Where(x => x.Fecha >= hoy && x.Estado != EstadoCita.Cancelada)
            .Select(x => new { x.Fecha, x.Hora }).ToListAsync(ct);
        return (c, Calcular(ahora, Espacios(c.Horario, c.Minutos), c.Cupos, c.Dias, feriados, ocupadas.Select(o => (o.Fecha, o.Hora)).ToList()));
    }

    private static async Task<IResult> Agenda(SgdiDbContext db, IServicioParametros p, TimeProvider reloj, CancellationToken ct)
    {
        var (c, dias) = await AgendaAsync(db, p, reloj, ct);
        return Results.Ok(new AgendaPublica(c.Habilitadas, c.Minutos, c.Habilitadas ? c.Motivos : [], dias));
    }

    private const string Alfabeto = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    private static async Task<IResult> Reservar(SolicitudCita s, HttpContext http, SgdiDbContext db, IServicioParametros p, IProveedorMensajeria mensajeria,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (!s.AceptaCondiciones) return Respuestas.Validacion("aceptaCondiciones", "Debe aceptar el tratamiento de sus datos para reservar.");
        var (c, dias) = await AgendaAsync(db, p, reloj, ct);
        if (!c.Habilitadas) return Respuestas.Error("La institución no está dando citas por el portal.", 409);
        if (!c.Motivos.Contains(s.Motivo)) return Respuestas.Validacion("motivo", "Elija un motivo de la lista.");
        if (!string.IsNullOrWhiteSpace(s.CanalAvisoMovil))
        {
            if (!CanalesMoviles.Valido(s.CanalAvisoMovil) || !mensajeria.Disponible(s.CanalAvisoMovil)) return Respuestas.Validacion("canalAvisoMovil", "Ese canal de aviso no está disponible.");
            if (ProveedorMensajeria.Normalizar(s.Telefono) is null) return Respuestas.Validacion("telefono", "Indique un teléfono válido para recibir los avisos.");
        }
        if (!TimeOnly.TryParseExact(s.Hora, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var hora)) return Respuestas.Validacion("hora", "Hora no válida.");
        var espacio = dias.FirstOrDefault(d => d.Fecha == s.Fecha)?.Espacios.FirstOrDefault(e => e.Hora == s.Hora);
        if (espacio is null) return Respuestas.Validacion("hora", "Ese espacio no está disponible. Elija otro.");
        if (espacio.Libres <= 0) return Respuestas.Error("Ese espacio se acaba de ocupar. Elija otro.", 409);
        var correo = s.Correo.Trim().ToLowerInvariant();
        var hoy = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(reloj.GetUtcNow(), c.Zona).DateTime);
        if (await db.CitasVentanilla.CountAsync(x => x.Correo == correo && x.Fecha >= hoy && x.Estado == EstadoCita.Reservada, ct) >= 2)
            return Respuestas.Error("Ya tiene dos citas reservadas con este correo. Cancele una para reservar otra.", 429);
        string codigo;
        do codigo = "CIT-" + string.Create(6, 0, (span, _) => { for (var i = 0; i < span.Length; i++) span[i] = Alfabeto[RandomNumberGenerator.GetInt32(Alfabeto.Length)]; });
        while (await db.CitasVentanilla.AnyAsync(x => x.Codigo == codigo, ct));
        var (clave, _) = PortalCiudadanoApi.NuevaClave(codigo);
        var cita = new CitaVentanilla
        {
            Codigo = codigo, Fecha = s.Fecha, Hora = hora, Motivo = s.Motivo, Detalle = string.IsNullOrWhiteSpace(s.Detalle) ? null : s.Detalle.Trim(),
            Nombre = s.Nombre.Trim(), Correo = correo, Telefono = string.IsNullOrWhiteSpace(s.Telefono) ? null : s.Telefono.Trim(),
            CanalAvisoMovil = string.IsNullOrWhiteSpace(s.CanalAvisoMovil) ? null : s.CanalAvisoMovil,
            ClaveHuella = PortalCiudadanoApi.HuellaClave(codigo, clave), CreadoEn = reloj.GetUtcNow(),
        };
        db.CitasVentanilla.Add(cita);
        await db.SaveChangesAsync(ct);
        // Dos reservas casi simultáneas pueden pasar la validación: gana la primera y la otra se deshace.
        var ocupadas = await db.CitasVentanilla.Where(x => x.Fecha == s.Fecha && x.Hora == hora && x.Estado != EstadoCita.Cancelada)
            .OrderBy(x => x.CreadoEn).ThenBy(x => x.Id).Select(x => x.Id).ToListAsync(ct);
        if (ocupadas.IndexOf(cita.Id) >= c.Cupos)
        {
            db.CitasVentanilla.Remove(cita);
            await db.SaveChangesAsync(ct);
            return Respuestas.Error("Ese espacio se acaba de ocupar. Elija otro.", 409);
        }
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "cita.reservada", Descripcion: $"Cita {codigo} para el {s.Fecha:dd/MM/yyyy} a las {s.Hora} ({s.Motivo}).",
            EntidadTipo: "CitaVentanilla", EntidadId: cita.Id.ToString()), ct);
        await AvisarAsync(http.RequestServices, cita, c.Minutos, "confirmada", PortalCiudadanoApi.Formato(clave), ct);
        return Results.Ok(new CitaReservada(codigo, PortalCiudadanoApi.Formato(clave), cita.Fecha, s.Hora, c.Minutos, cita.Motivo));
    }

    private static async Task<CitaVentanilla?> BuscarAsync(SgdiDbContext db, ClaveCita s, CancellationToken ct)
    {
        var codigo = s.Codigo.Trim().ToUpperInvariant();
        var cita = await db.CitasVentanilla.FirstOrDefaultAsync(x => x.Codigo == codigo, ct);
        // La huella se compara siempre (aunque no exista) para no revelar por el tiempo de respuesta qué números existen.
        var huella = PortalCiudadanoApi.HuellaClave(codigo, s.Clave);
        return cita is not null && CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(huella), System.Text.Encoding.ASCII.GetBytes(cita.ClaveHuella)) ? cita : null;
    }

    private static async Task<IResult> Consultar(ClaveCita s, SgdiDbContext db, IServicioParametros p, CancellationToken ct)
    {
        var cita = await BuscarAsync(db, s, ct);
        if (cita is null) return Respuestas.Error("El número o la clave no coinciden.", 404);
        var minutos = await p.EnteroAsync(ClavesParametro.CitasMinutos, 20, ct);
        return Results.Ok(new CitaPublica(cita.Codigo, cita.Fecha, cita.Hora.ToString("HH:mm", CultureInfo.InvariantCulture), minutos, cita.Motivo, cita.Estado.ToString()));
    }

    private static async Task<IResult> Cancelar(ClaveCita s, HttpContext http, SgdiDbContext db, IServicioParametros p, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var cita = await BuscarAsync(db, s, ct);
        if (cita is null) return Respuestas.Error("El número o la clave no coinciden.", 404);
        if (cita.Estado != EstadoCita.Reservada) return Respuestas.Error("La cita ya no se puede cancelar.", 409);
        cita.Estado = EstadoCita.Cancelada;
        cita.CambioEstadoEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "cita.cancelada", Descripcion: $"La persona canceló la cita {cita.Codigo}.",
            EntidadTipo: "CitaVentanilla", EntidadId: cita.Id.ToString()), ct);
        await AvisarAsync(http.RequestServices, cita, await p.EnteroAsync(ClavesParametro.CitasMinutos, 20, ct), "cancelada", null, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DelDia(SgdiDbContext db, IServicioParametros p, TimeProvider reloj, CancellationToken ct, DateOnly? fecha = null)
    {
        var c = await ConfigAsync(p, ct);
        var dia = fecha ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(reloj.GetUtcNow(), c.Zona).DateTime);
        var lista = await db.CitasVentanilla.AsNoTracking().Where(x => x.Fecha == dia).OrderBy(x => x.Hora).ThenBy(x => x.CreadoEn).ToListAsync(ct);
        var ids = lista.Where(x => x.AtendidaPorId != null).Select(x => x.AtendidaPorId!.Value).Distinct().ToList();
        var nombres = await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
        return Results.Ok(new
        {
            fecha = dia, habilitadas = c.Habilitadas, minutos = c.Minutos,
            citas = lista.Select(x => new CitaAgendaDto(x.Id, x.Codigo, x.Hora.ToString("HH:mm", CultureInfo.InvariantCulture), x.Motivo, x.Detalle, x.Nombre, x.Correo, x.Telefono,
                x.Estado.ToString(), x.RecordatorioEnviadoEn != null, x.AtendidaPorId is { } a ? nombres.GetValueOrDefault(a) : null)),
        });
    }

    private static async Task<IResult> CambiarEstado(Guid id, CambioEstadoCita s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (!Enum.IsDefined(s.Estado)) return Respuestas.Validacion("estado", "Estado no válido.");
        var cita = await db.CitasVentanilla.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (cita is null) return Respuestas.NoEncontrado("La cita");
        cita.Estado = s.Estado;
        cita.AtendidaPorId = s.Estado is EstadoCita.Atendida or EstadoCita.NoAsistio ? http.User.IdObligatorio() : null;
        cita.CambioEstadoEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "cita.estado", Descripcion: $"Cita {cita.Codigo}: {s.Estado}.",
            EntidadTipo: "CitaVentanilla", EntidadId: cita.Id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task AvisarAsync(IServiceProvider sp, CitaVentanilla cita, int minutos, string tipo, string? clave, CancellationToken ct)
    {
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("CitasVentanilla");
        var cuando = $"{cita.Fecha.ToString("dddd d 'de' MMMM", new CultureInfo("es-CR"))} a las {cita.Hora:HH\\:mm}";
        var (asunto, cuerpo) = tipo switch
        {
            "confirmada" => ($"Cita {cita.Codigo} confirmada", $"Su cita para la ventanilla quedó reservada para el {cuando} ({minutos} minutos), motivo: {cita.Motivo}. "
                + $"Para consultarla o cancelarla use el número {cita.Codigo} y la clave {clave}. Traiga su identificación y los documentos del trámite."),
            "recordatorio" => ($"Recordatorio: su cita es mañana", $"Le recordamos su cita {cita.Codigo} para la ventanilla el {cuando}, motivo: {cita.Motivo}. "
                + "Si no puede venir, cancélela en el portal para liberar el espacio."),
            _ => ($"Cita {cita.Codigo} cancelada", $"Su cita del {cuando} quedó cancelada. Si lo necesita, puede reservar otra en el portal."),
        };
        try
        {
            await PortalCiudadanoApi.EnviarAsync(sp, cita.Correo, cita.Nombre, asunto, asunto, cuerpo, null, "/portal/cita", ct, "cita." + tipo);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "No se pudo enviar el correo de la cita {Cita}", cita.Codigo); }
        if (cita.CanalAvisoMovil is { } canal && cita.Telefono is { } tel && sp.GetRequiredService<IProveedorMensajeria>().Disponible(canal))
        {
            var empresa = await sp.GetRequiredService<IServicioParametros>().TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa";
            var texto = tipo switch
            {
                "confirmada" => $"{empresa}: cita {cita.Codigo} el {cita.Fecha:dd/MM} a las {cita.Hora:HH\\:mm}. Clave para cancelar: {clave}.",
                "recordatorio" => $"{empresa}: le recordamos su cita {cita.Codigo} mañana {cita.Fecha:dd/MM} a las {cita.Hora:HH\\:mm}.",
                _ => $"{empresa}: su cita {cita.Codigo} del {cita.Fecha:dd/MM} quedó cancelada.",
            };
            await PortalCiudadanoApi.EnviarMovilAsync(sp, canal, tel, texto, "CitaVentanilla", cita.Id.ToString(), asunto, log, ct);
        }
    }

    /// <summary>Recordatorio el día hábil anterior (desde las 7:00): una vez por cita. Devuelve cuántas recordó.</summary>
    public static async Task<int> RecordarAsync(IServiceProvider sp, CancellationToken ct)
    {
        var db = sp.GetRequiredService<SgdiDbContext>();
        var p = sp.GetRequiredService<IServicioParametros>();
        var c = await ConfigAsync(p, ct);
        var ahora = TimeZoneInfo.ConvertTime(sp.GetRequiredService<TimeProvider>().GetUtcNow(), c.Zona);
        if (ahora.Hour < 7) return 0;
        var hoy = DateOnly.FromDateTime(ahora.DateTime);
        var feriados = await db.Feriados.AsNoTracking().ToListAsync(ct);
        var siguiente = hoy.AddDays(1);
        while (!CalendarioHabil.EsHabil(siguiente, feriados) && siguiente < hoy.AddDays(10)) siguiente = siguiente.AddDays(1);
        var citas = await db.CitasVentanilla.Where(x => x.Estado == EstadoCita.Reservada && x.RecordatorioEnviadoEn == null && x.Fecha > hoy && x.Fecha <= siguiente)
            .Take(200).ToListAsync(ct);
        foreach (var cita in citas)
        {
            // Se marca antes de enviar: un fallo de correo no debe repetir el recordatorio cada 10 minutos.
            cita.RecordatorioEnviadoEn = ahora;
            await db.SaveChangesAsync(ct);
            await AvisarAsync(sp, cita, c.Minutos, "recordatorio", null, ct);
        }
        return citas.Count;
    }
}
