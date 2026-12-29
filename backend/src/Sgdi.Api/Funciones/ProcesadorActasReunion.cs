using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Produccion;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Ia;
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Cola de las minutas de reunión: transcribe la grabación (Transcribiendo → Redactando) y pide a la IA la propuesta de la minuta
/// (Redactando → Lista). Sin IA, la propuesta es la agenda vacía para redactar a mano. En el sitio de demostración sin servicios
/// configurados, la transcripción y la propuesta son de ejemplo (no se envía audio a ningún servicio).
/// </summary>
public sealed class ProcesadorActasReunion(IServiceScopeFactory fabrica, TimeProvider reloj, ILogger<ProcesadorActasReunion> log) : BackgroundService
{
    private static readonly SemaphoreSlim Senal = new(0, 1);
    private const int MaximoIntentos = 3;
    private DateTimeOffset ultimaRevisionPlazos = DateTimeOffset.MinValue;

    public static void Despertar()
    {
        try { if (Senal.CurrentCount == 0) Senal.Release(); }
        catch (SemaphoreFullException) { }
    }

    protected override async Task ExecuteAsync(CancellationToken detener)
    {
        await Task.Delay(TimeSpan.FromSeconds(5), detener);
        while (!detener.IsCancellationRequested)
        {
            try
            {
                while (await UnaAsync(detener)) { }
                if (reloj.GetUtcNow() - ultimaRevisionPlazos >= TimeSpan.FromMinutes(5))
                {
                    ultimaRevisionPlazos = reloj.GetUtcNow();
                    await RevisarPlazosAsync(detener);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !detener.IsCancellationRequested)
            {
                log.LogError(ex, "Error al procesar minutas de reunión.");
            }
            await Senal.WaitAsync(TimeSpan.FromSeconds(30), detener);
        }
    }

    /// <summary>Procesa la siguiente acta en cola; devuelve false si no había.</summary>
    internal async Task<bool> UnaAsync(CancellationToken ct)
    {
        using var scope = fabrica.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SgdiDbContext>();
        var ahora = reloj.GetUtcNow();
        // Las que quedaron a medias (reinicio del servidor) vuelven a la cola o, tras varios intentos, quedan en error.
        foreach (var colgada in await db.ActasReunion.Where(a => (a.Estado == EstadoActaReunion.Transcribiendo || a.Estado == EstadoActaReunion.Redactando)
                     && a.IniciadoEn != null && a.IniciadoEn < ahora.AddHours(-3)).ToListAsync(ct))
        {
            if (colgada.Intentos >= MaximoIntentos) { colgada.Estado = EstadoActaReunion.Error; colgada.Error = "Se interrumpió varias veces sin terminar."; }
            else colgada.IniciadoEn = null;
        }
        await db.SaveChangesAsync(ct);

        var a = await db.ActasReunion.Where(x => (x.Estado == EstadoActaReunion.Transcribiendo || x.Estado == EstadoActaReunion.Redactando) && x.IniciadoEn == null)
            .OrderBy(x => x.ModificadoEn ?? x.CreadoEn).FirstOrDefaultAsync(ct);
        if (a is null) return false;
        a.Intentos++; a.IniciadoEn = ahora; a.Error = null;
        await db.SaveChangesAsync(ct);

        var transcripcion = scope.ServiceProvider.GetRequiredService<ClienteTranscripcion>();
        var ia = scope.ServiceProvider.GetRequiredService<ClienteIa>();
        var config = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var demo = ActasReunionApi.Demostracion(transcripcion, ia, config);
        var nivel = await db.Borradores.Where(b => b.Id == a.BorradorId).Select(b => b.NivelAcceso).FirstAsync(ct);
        try
        {
            if (a.Estado == EstadoActaReunion.Transcribiendo)
            {
                if (demo) Ejemplo(a);
                else await TranscribirAsync(scope, a, transcripcion, nivel, ct);
                a.Estado = EstadoActaReunion.Redactando;
                await db.SaveChangesAsync(ct);
            }
            if (demo)
            {
                if (ActasReunionApi.Propuesta(a) is null || a.Estado == EstadoActaReunion.Redactando) PropuestaEjemplo(a);
            }
            else if (!ia.Configurado)
            {
                a.Propuesta = JsonSerializer.Serialize(ActasReunionApi.PropuestaBase(a, "La IA no está configurada: redacte los puntos y los acuerdos a partir de la transcripción."), ActasReunionApi.Json);
                a.PropuestaPorIa = false;
            }
            else if (!PoliticaIa.Permitido(nivel))
            {
                a.Propuesta = JsonSerializer.Serialize(ActasReunionApi.PropuestaBase(a, PoliticaIa.Motivo), ActasReunionApi.Json);
                a.PropuestaPorIa = false;
            }
            else
            {
                var j = await ia.JsonAsync(ActasReunionApi.InstruccionesIa, ActasReunionApi.DatosParaIa(a), ct, 6000);
                var (p, voces) = ActasReunionApi.LeerIa(j);
                // Las voces que la persona ya asignó mandan sobre lo que deduce la IA.
                var hablantes = ActasReunionApi.Hablantes(a);
                foreach (var (k, v) in voces) hablantes.TryAdd(k, v);
                a.Hablantes = JsonSerializer.Serialize(hablantes, ActasReunionApi.Json);
                a.Propuesta = JsonSerializer.Serialize(p, ActasReunionApi.Json);
                a.PropuestaPorIa = true;
            }
            a.Estado = EstadoActaReunion.Lista; a.TerminadoEn = reloj.GetUtcNow(); a.IniciadoEn = null;
            await db.SaveChangesAsync(ct);
            await AvisarAsync(scope, a, true, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogWarning(ex, "Falló el procesamiento de la minuta de reunión {Id}.", a.Id);
            var m = ex is TaskCanceledException ? "El servicio tardó demasiado en responder." : ex.Message;
            a.Estado = EstadoActaReunion.Error; a.Error = m.Length > 990 ? m[..990] : m; a.TerminadoEn = reloj.GetUtcNow(); a.IniciadoEn = null;
            await db.SaveChangesAsync(CancellationToken.None);
            await AvisarAsync(scope, a, false, CancellationToken.None);
        }
        return true;
    }

    private static async Task TranscribirAsync(IServiceScope scope, ActaReunion a, ClienteTranscripcion cliente, string nivel, CancellationToken ct)
    {
        if (!cliente.Configurado) throw new InvalidOperationException("La transcripción no está configurada (Integraciones › Transcripción de audio).");
        if (cliente.Proveedor != ProveedorTranscripcion.ServidorPropio && !PoliticaIa.Permitido(nivel))
            throw new InvalidOperationException("La minuta es confidencial o restringida: su grabación solo la puede transcribir un servidor propio.");
        if (a.Grabacion is null) throw new InvalidOperationException("La minuta no tiene grabación.");
        var almacenamiento = scope.ServiceProvider.GetRequiredService<ServicioAlmacenamiento>();
        var bytes = await almacenamiento.LeerArchivoAsync(a.Grabacion, ct);
        var frases = ActasReunionApi.Participantes(a).Select(p => p.Nombre).Concat(ActasReunionApi.Agenda(a).Where(x => x.Length <= 60)).Append(a.Titulo).ToList();
        ResultadoTranscripcion r;
        using (var audio = new MemoryStream(bytes, writable: false))
            r = await cliente.TranscribirAsync(audio, a.GrabacionNombre ?? "grabacion.webm", a.GrabacionTipo ?? "audio/webm", frases, ct);
        if (r.Segmentos.Count == 0) throw new InvalidOperationException("El servicio no reconoció voz en la grabación.");
        a.Segmentos = JsonSerializer.Serialize(r.Segmentos, ActasReunionApi.Json);
        a.DuracionSegundos ??= r.DuracionSegundos;
    }

    /// <summary>
    /// Plazo de revisión de las minutas enviadas a los participantes: el último día recuerda a quienes no han respondido, y al
    /// vencer (o cuando respondieron todos) avisa a la jefatura que ya puede enviarla a firma. Cada aviso sale una sola vez por envío.
    /// </summary>
    internal async Task RevisarPlazosAsync(CancellationToken ct)
    {
        using var scope = fabrica.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SgdiDbContext>();
        var avisos = scope.ServiceProvider.GetRequiredService<ServicioNotificaciones>();
        var actas = await db.ActasReunion.Where(a => a.Estado == EstadoActaReunion.EnDocumento && a.CirculadaEn != null && a.PlazoAvisadoEn == null
                && db.Borradores.Any(b => b.Id == a.BorradorId && (b.Estado == EstadoBorrador.Borrador || b.Estado == EstadoBorrador.Devuelto)))
            .Take(200).ToListAsync(ct);
        if (actas.Count == 0) return;
        var feriados = await db.Feriados.AsNoTracking().ToListAsync(ct);
        var hoy = ActasReunionApi.Hoy(reloj);
        foreach (var a in actas)
        {
            try
            {
                var jefaturas = await ActasReunionApi.JefaturasMinutaAsync(db, a, reloj.GetUtcNow(), ct);
                var plazo = await ActasReunionApi.PlazoAsync(db, a, jefaturas, feriados, reloj, ct);
                var enlace = $"/actas-reunion/{a.Id}/revision";
                if (plazo.Revisores == 0)
                {
                    // Nadie más que la jefatura o quien la preparó: no hay revisión que vigilar.
                    a.PlazoAvisadoEn = reloj.GetUtcNow();
                    await db.SaveChangesAsync(ct);
                }
                else if (plazo.Terminada)
                {
                    var pendientes = await db.ObservacionesMinuta.CountAsync(o => o.ActaId == a.Id && o.Estado == EstadoObservacionMinuta.Pendiente, ct);
                    var porque = plazo.Vencido ? $"Venció el plazo de revisión ({plazo.SinResponder.Count} sin responder)" : "Respondieron todos los participantes";
                    var siguiente = pendientes > 0 ? $"resuelva las {pendientes} observación(es) pendientes y envíela a firma." : "ya puede enviarla a firma.";
                    a.PlazoAvisadoEn = reloj.GetUtcNow();
                    await db.SaveChangesAsync(ct);
                    await avisos.AUsuariosAsync(jefaturas, new Aviso("acta_reunion.revision_terminada", $"Terminó la revisión de la minuta: {a.Titulo}",
                        $"{porque}: {siguiente}", enlace), null, ct);
                }
                else if (a.RecordatorioEn is null && plazo.Hasta == hoy && plazo.SinResponder.Count > 0)
                {
                    a.RecordatorioEn = reloj.GetUtcNow();
                    await db.SaveChangesAsync(ct);
                    await avisos.AUsuariosAsync(plazo.SinResponder, new Aviso("acta_reunion.plazo", $"Hoy vence el plazo para revisar la minuta: {a.Titulo}",
                        "Si no envía observaciones hoy, la jefatura podrá enviar la minuta a firma con el texto actual.", enlace), null, ct);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "No se pudo revisar el plazo de la minuta {Id}.", a.Id);
            }
        }
    }

    private static async Task AvisarAsync(IServiceScope scope, ActaReunion a, bool ok, CancellationToken ct)
    {
        try
        {
            await scope.ServiceProvider.GetRequiredService<ServicioNotificaciones>().AUsuariosAsync([a.CreadoPor], new Aviso("acta_reunion.lista",
                ok ? $"Minuta lista para revisar: {a.Titulo}" : $"No se pudo procesar la minuta: {a.Titulo}",
                ok ? "Revise los acuerdos propuestos y páselos al documento." : a.Error, $"/actas-reunion/{a.Id}"), null, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // El aviso no es indispensable: el estado queda en la pantalla de la minuta.
            _ = ex;
        }
    }

    // ── Demostración ──

    /// <summary>Transcripción ficticia armada con los participantes y la agenda de la minuta (solo en el sitio de demostración).</summary>
    internal static void Ejemplo(ActaReunion a)
    {
        var personas = ActasReunionApi.Participantes(a).Where(p => p.Asistencia == "Presente").Select(p => p.Nombre).DefaultIfEmpty("Participante").ToList();
        string P(int i) => personas[i % personas.Count];
        var agenda = ActasReunionApi.Agenda(a);
        if (agenda.Count == 0) agenda = ["Seguimiento de pendientes", "Asuntos varios"];
        var segmentos = new List<SegmentoTranscrito>();
        var hablantes = new Dictionary<string, string>();
        var t = 0L;
        void Dice(int quien, string texto)
        {
            var voz = (quien % personas.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            hablantes[voz] = P(quien);
            segmentos.Add(new SegmentoTranscrito(t, 9000, voz, texto));
            t += 9000 + texto.Length * 40L;
        }
        Dice(0, $"Buenos días a todos. Iniciamos la reunión «{a.Titulo}». Tenemos {agenda.Count} puntos en agenda.");
        for (var i = 0; i < agenda.Count; i++)
        {
            Dice(0, $"Pasamos al punto {i + 1}: {agenda[i]}.");
            Dice(1, $"Sobre {agenda[i].ToLowerInvariant()}, el avance es de un setenta por ciento. Falta coordinar con la unidad financiera la parte presupuestaria.");
            Dice(2, "Propongo que lo revisemos con Finanzas esta semana y que traigamos una propuesta concreta para la próxima reunión.");
            Dice(0, $"De acuerdo. Queda como acuerdo que {P(1)} coordina con Finanzas y presenta la propuesta en quince días.");
        }
        Dice(3, "Un tema adicional: el informe trimestral todavía no tiene fecha de entrega definida.");
        Dice(0, "Lo dejamos pendiente para la próxima reunión. Sin más asuntos, se levanta la reunión. Muchas gracias.");
        a.Segmentos = JsonSerializer.Serialize(segmentos, ActasReunionApi.Json);
        a.Hablantes = JsonSerializer.Serialize(hablantes, ActasReunionApi.Json);
        a.DuracionSegundos ??= (int)(t / 1000);
    }

    /// <summary>Propuesta ficticia coherente con la transcripción de ejemplo.</summary>
    internal static void PropuestaEjemplo(ActaReunion a)
    {
        var personas = ActasReunionApi.Participantes(a).Where(p => p.Asistencia == "Presente").Select(p => p.Nombre).DefaultIfEmpty("Participante").ToList();
        var responsable = personas[Math.Min(1, personas.Count - 1)];
        var agenda = ActasReunionApi.Agenda(a);
        if (agenda.Count == 0) agenda = ["Seguimiento de pendientes", "Asuntos varios"];
        var turnos = Sgdi.Api.Funciones.Acuerdos.TranscripcionActasApi.Turnos(ActasReunionApi.Segmentos(a));
        int? Seg(string contiene) => turnos.FirstOrDefault(x => x.Texto.Contains(contiene, StringComparison.OrdinalIgnoreCase)) is { } x ? (int)(x.Inicio / 1000) : null;
        var p = new PropuestaActaReunion(
            $"Se revisaron {agenda.Count} puntos de agenda. Se informó un avance del 70 % y se acordó coordinar con la unidad financiera la parte presupuestaria. Quedó pendiente definir la fecha del informe trimestral.",
            agenda.Select(x => new PuntoActaReunion(x,
                $"Se informa que el avance de {x.ToLowerInvariant()} es de un 70 %. Falta coordinar con la unidad financiera la parte presupuestaria. Se propone revisarlo con Finanzas durante la semana.",
                Seg(x))).ToList(),
            agenda.Select(x => new AcuerdoActaReunion($"Se acuerda que {responsable} coordine con la unidad financiera lo relativo a {x.ToLowerInvariant()} y presente una propuesta concreta.",
                responsable, "15 días naturales", Seg(x))).ToList(),
            ["Definir la fecha de entrega del informe trimestral."],
            ["Hora de finalización de la reunión.", "Monto presupuestario estimado (no se mencionó)."]);
        a.Propuesta = JsonSerializer.Serialize(p, ActasReunionApi.Json);
        a.PropuestaPorIa = true;
    }
}
