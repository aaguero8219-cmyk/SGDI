using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Produccion;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Pruebas;

/// <summary>
/// Plazo de revisión de la minuta: tres días hábiles desde el envío a los participantes. Vencido (o si respondieron todos) y sin
/// observaciones pendientes, la jefatura puede enviarla a firma.
/// </summary>
public class PruebasPlazoMinuta
{
    private static readonly Guid Prepara = Guid.NewGuid(), Ana = Guid.NewGuid(), Luis = Guid.NewGuid();

    // Viernes 8 de enero de 2027, mediodía UTC.
    private static FakeTimeProvider Reloj() => new(new DateTimeOffset(2027, 1, 8, 12, 0, 0, TimeSpan.Zero));

    private static SgdiDbContext Db() => new(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    /// <summary>Minuta sin unidad: la jefatura es quien la preparó; revisan Ana y Luis (la persona externa no cuenta).</summary>
    private static async Task<ActaReunion> MinutaAsync(SgdiDbContext db, DateTimeOffset? circulada, DateOnly? hasta = null)
    {
        var a = new ActaReunion
        {
            Titulo = "Reunión de coordinación", BorradorId = Guid.NewGuid(), CreadoPor = Prepara, Estado = EstadoActaReunion.EnDocumento,
            CirculadaEn = circulada, ObservacionesHasta = hasta,
            Participantes = JsonSerializer.Serialize(new List<ParticipanteActa>
            {
                new(Prepara, "Quien prepara", null, null, "Participante", "Presente"),
                new(Ana, "Ana", null, null, "Participante", "Presente"),
                new(Luis, "Luis", null, null, "Participante", "Presente"),
                new(null, "Persona externa", null, "Otra institución", "Invitado", "Presente"),
            }, ActasReunionApi.Json),
        };
        db.ActasReunion.Add(a);
        await db.SaveChangesAsync();
        return a;
    }

    [Fact]
    public void El_plazo_son_tres_dias_habiles_sin_fines_de_semana_ni_feriados()
    {
        var reloj = Reloj();
        var a = new ActaReunion { Titulo = "x", CirculadaEn = reloj.GetUtcNow() };
        Assert.Equal(new DateOnly(2027, 1, 13), ActasReunionApi.Vence(a, [], reloj));
        Feriado[] feriados = [new() { Nombre = "Asueto", Fecha = new DateOnly(2027, 1, 11) }];
        Assert.Equal(new DateOnly(2027, 1, 14), ActasReunionApi.Vence(a, feriados, reloj));
    }

    [Fact]
    public async Task Sin_enviar_a_los_participantes_no_se_puede_firmar()
    {
        await using var db = Db();
        var a = await MinutaAsync(db, circulada: null);
        var bloqueo = await ActasReunionApi.BloqueoFirmaAsync(db, a.BorradorId, Reloj(), default);
        Assert.Contains("envíe la minuta a los participantes", bloqueo);
    }

    [Fact]
    public async Task Durante_el_plazo_espera_a_quien_no_ha_respondido_y_al_vencer_se_libera()
    {
        await using var db = Db();
        var reloj = Reloj();
        var a = await MinutaAsync(db, reloj.GetUtcNow(), new DateOnly(2027, 1, 13));
        a.Conformidades = JsonSerializer.Serialize(new List<ConformidadMinuta> { new(Ana, "Ana", reloj.GetUtcNow()) }, ActasReunionApi.Json);
        await db.SaveChangesAsync();

        var plazo = await ActasReunionApi.PlazoAsync(db, a, [Prepara], [], reloj, default);
        Assert.Equal(2, plazo.Revisores);
        Assert.Equal([Luis], plazo.SinResponder);
        Assert.False(plazo.Terminada);
        Assert.Contains("13/01/2027", await ActasReunionApi.BloqueoFirmaAsync(db, a.BorradorId, reloj, default));

        // El último día todavía corre; al día siguiente venció.
        reloj.SetUtcNow(new DateTimeOffset(2027, 1, 13, 20, 0, 0, TimeSpan.Zero));
        Assert.NotNull(await ActasReunionApi.BloqueoFirmaAsync(db, a.BorradorId, reloj, default));
        reloj.SetUtcNow(new DateTimeOffset(2027, 1, 14, 9, 0, 0, TimeSpan.Zero));
        plazo = await ActasReunionApi.PlazoAsync(db, a, [Prepara], [], reloj, default);
        Assert.True(plazo.Vencido);
        Assert.True(plazo.Terminada);
        Assert.Null(await ActasReunionApi.BloqueoFirmaAsync(db, a.BorradorId, reloj, default));
    }

    [Fact]
    public async Task Si_todos_respondieron_se_libera_antes_pero_nunca_con_pendientes()
    {
        await using var db = Db();
        var reloj = Reloj();
        var a = await MinutaAsync(db, reloj.GetUtcNow(), new DateOnly(2027, 1, 13));
        a.Conformidades = JsonSerializer.Serialize(new List<ConformidadMinuta> { new(Ana, "Ana", reloj.GetUtcNow()) }, ActasReunionApi.Json);
        var o = new ObservacionMinuta
        {
            ActaId = a.Id, UsuarioId = Luis, Nombre = "Luis", Tipo = TipoObservacionMinuta.General, TextoPropuesto = "Falta un acuerdo.",
            Estado = EstadoObservacionMinuta.Pendiente, CreadoEn = reloj.GetUtcNow(),
        };
        db.ObservacionesMinuta.Add(o);
        await db.SaveChangesAsync();

        Assert.True((await ActasReunionApi.PlazoAsync(db, a, [Prepara], [], reloj, default)).Terminada);
        Assert.Contains("sin resolver", await ActasReunionApi.BloqueoFirmaAsync(db, a.BorradorId, reloj, default));

        o.Estado = EstadoObservacionMinuta.Descartada;
        await db.SaveChangesAsync();
        Assert.Null(await ActasReunionApi.BloqueoFirmaAsync(db, a.BorradorId, reloj, default));
    }
}
