using System.Text.Json;
using System.Text.Json.Nodes;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Produccion;
using Sgdi.Infraestructura.Oficina;

namespace Sgdi.Pruebas;

/// <summary>Acta de reunión asistida: texto pegado, respuesta de la IA, cuerpo del acta y modo de demostración.</summary>
public class PruebasActasReunion
{
    private static ActaReunion Acta(IReadOnlyList<ParticipanteActa>? participantes = null, IReadOnlyList<string>? agenda = null) => new()
    {
        Titulo = "Reunión de coordinación", Fecha = new DateOnly(2026, 12, 27), HoraInicio = "09:00", HoraFin = "10:15", Lugar = "Sala 2", Modalidad = "Mixta",
        Participantes = JsonSerializer.Serialize(participantes ?? [
            new ParticipanteActa(Guid.NewGuid(), "Ana Rojas Mora", "Jefatura", null, PapelesActa.Preside, "Presente"),
            new ParticipanteActa(Guid.NewGuid(), "José Chaves", "Analista", null, PapelesActa.Secretaria, "Presente"),
            new ParticipanteActa(null, "Laura Méndez", "Consultora", "Proveedor S. A.", PapelesActa.Invitado, "Presente"),
        ], ActasReunionApi.Json),
        Agenda = JsonSerializer.Serialize(agenda ?? ["Avance del proyecto", "Presupuesto 2027"], ActasReunionApi.Json),
    };

    [Fact]
    public void El_texto_pegado_reconoce_marcas_de_tiempo_y_hablantes_como_los_exporta_Teams()
    {
        var a = Acta();
        var (seg, hablantes) = ActasReunionApi.SegmentosDeTexto(
            "[00:01:05] Ana Rojas: Buenos días, iniciamos.\r\n\r\n[00:02:10] José Chaves: Leo la agenda.\n[00:03:00] Ana Rojas: Gracias.\nTexto sin hablante.", ActasReunionApi.Participantes(a));
        Assert.Equal(4, seg.Count);
        Assert.Equal(65_000, seg[0].Inicio);
        Assert.Equal(130_000, seg[1].Inicio);
        Assert.Equal(seg[0].Hablante, seg[2].Hablante);
        Assert.NotEqual(seg[0].Hablante, seg[1].Hablante);
        Assert.Null(seg[3].Hablante);
        // La voz toma el nombre completo del participante cuando coincide.
        Assert.Equal("Ana Rojas Mora", hablantes[seg[0].Hablante!]);
        Assert.Equal("Buenos días, iniciamos.", seg[0].Texto);
    }

    [Fact]
    public void La_respuesta_de_la_IA_se_lee_y_descarta_lo_que_no_tiene_forma()
    {
        var j = JsonNode.Parse("""
            {"hablantes": {"1": "Ana Rojas Mora", "2": 5},
             "resumen": "Se revisó el avance.",
             "puntos": [{"titulo": "Avance", "desarrollo": "Se informa un 70 %.", "segundo": 65.4}, "basura"],
             "acuerdos": [{"texto": "Se acuerda coordinar con Finanzas.", "responsable": "José Chaves", "plazo": null, "segundo": 120},
                          {"texto": "", "responsable": "Nadie"}],
             "pendientes": ["Fecha del informe", 3],
             "faltantes": ["Plazo del acuerdo 1"]}
            """)!.AsObject();
        var (p, voces) = ActasReunionApi.LeerIa(j);
        Assert.Equal("Ana Rojas Mora", Assert.Single(voces).Value);
        Assert.Equal(65, Assert.Single(p.Puntos).Segundo);
        var acuerdo = Assert.Single(p.Acuerdos);
        Assert.Equal("José Chaves", acuerdo.Responsable);
        Assert.Null(acuerdo.Plazo);
        Assert.Equal(["Fecha del informe"], p.Pendientes);
        Assert.Equal(["Plazo del acuerdo 1"], p.Faltantes);
    }

    [Fact]
    public void El_cuerpo_lleva_datos_participantes_y_acuerdos_y_sobrevive_la_depuracion()
    {
        var a = Acta();
        var p = new PropuestaActaReunion("Resumen <script>alert(1)</script>", [new PuntoActaReunion("Avance", "Primer párrafo.\n\nSegundo párrafo.", 10)],
            [new AcuerdoActaReunion("Se acuerda presentar el informe.", "José Chaves", null, 20)], ["Fecha del informe"], []);
        var crudo = CuerpoHtml.Depurar(ActasReunionApi.Html(a, p));
        Assert.DoesNotContain("<script", crudo);
        var html = System.Net.WebUtility.HtmlDecode(crudo);
        Assert.Contains("<table", html);
        Assert.Contains("<td>José Chaves</td>", html);
        Assert.Contains("Ana Rojas Mora", html);
        Assert.Contains("Consultora, Proveedor S. A.", html);
        Assert.Contains("Se acuerda presentar el informe.", html);
        Assert.Contains("[Por definir]", html);
        Assert.Contains("Segundo párrafo.", html);
        Assert.Contains("a las 10:15", html);
        // Quien preside va primero en la tabla de participantes.
        Assert.True(html.IndexOf("Ana Rojas Mora", StringComparison.Ordinal) < html.IndexOf("José Chaves", StringComparison.Ordinal));
    }

    [Fact]
    public void La_plantilla_ajustable_ordena_los_bloques_y_respeta_el_texto_propio()
    {
        var p = new PropuestaActaReunion(null, [new PuntoActaReunion("Avance", "Se informa el avance.", null)],
            [new AcuerdoActaReunion("Enviar el informe.", "José Chaves", "15 días", null)], [], []);
        // Modelo de una organización: acuerdos primero, texto propio y sin agenda ni desarrollo.
        var modelo = "**{{consecutivo}}**\n\nMinuta de «{{minuta_titulo}}» ({{minuta_modalidad}}).\n\n**Compromisos**\n\n{{minuta_acuerdos}}\n\n**Asistentes**\n\n{{minuta_participantes}}\n\n**Resumen**\n\n{{minuta_resumen}}\n\nRedactado por la secretaría.";
        var html = System.Net.WebUtility.HtmlDecode(ActasReunionApi.Componer(modelo, Acta(), p));
        Assert.Contains("Minuta de «Reunión de coordinación» (Mixta).", html);
        Assert.True(html.IndexOf("<h3>Compromisos</h3>") < html.IndexOf("<h3>Asistentes</h3>"));
        Assert.Contains("Enviar el informe.", html);
        Assert.Contains("Laura Méndez", html);
        // Sin resumen, su título se quita junto con el bloque; lo que no está en el modelo no aparece.
        Assert.DoesNotContain("Resumen", html);
        Assert.DoesNotContain("Avance", html);
        Assert.DoesNotContain("{{", html);
        Assert.DoesNotContain("MINUTABLOQUE", html);
        Assert.Contains("Redactado por la secretaría.", html);
        Assert.DoesNotContain("<p></p>", html);
    }

    [Fact]
    public void Una_plantilla_sin_bloques_de_minuta_usa_el_modelo_predeterminado()
    {
        var p = new PropuestaActaReunion("Resumen breve.", [], [], ["Definir fecha"], []);
        var html = System.Net.WebUtility.HtmlDecode(ActasReunionApi.Componer("Texto viejo de acta sin variables.", Acta(), p));
        Assert.DoesNotContain("Texto viejo", html);
        Assert.Contains("<h3>Participantes</h3>", html);
        Assert.Contains("<h3>Temas pendientes</h3>", html);
        Assert.Contains("Definir fecha", html);
        Assert.Equal(ActasReunionApi.ModeloPredeterminado, Sgdi.Infraestructura.Datos.Semilla.ModeloMinuta);
    }

    [Fact]
    public void Sin_acuerdos_el_acta_lo_dice()
    {
        var html = ActasReunionApi.Html(Acta(), new PropuestaActaReunion(null, [], [], [], []));
        Assert.Contains("No se tomaron acuerdos.", html);
    }

    [Fact]
    public void Limpiar_recorta_y_quita_lo_vacio()
    {
        var p = ActasReunionApi.Limpiar(new PropuestaActaReunion("  ", [new PuntoActaReunion("", "", null), new PuntoActaReunion(new string('x', 400), "d", -5)],
            [new AcuerdoActaReunion("  ", null, null, null), new AcuerdoActaReunion("Acuerdo", "  ", "  1 mes ", 99_999)], ["", " uno "], [""]));
        Assert.Null(p.Resumen);
        var punto = Assert.Single(p.Puntos);
        Assert.Equal(300, punto.Titulo.Length);
        Assert.Null(punto.Segundo);
        var acuerdo = Assert.Single(p.Acuerdos);
        Assert.Null(acuerdo.Responsable);
        Assert.Equal("1 mes", acuerdo.Plazo);
        Assert.Null(acuerdo.Segundo);
        Assert.Equal(["uno"], p.Pendientes);
        Assert.Empty(p.Faltantes);
    }

    [Fact]
    public void La_demostracion_arma_transcripcion_y_un_acuerdo_por_punto_con_los_participantes()
    {
        var a = Acta();
        ProcesadorActasReunion.Ejemplo(a);
        ProcesadorActasReunion.PropuestaEjemplo(a);
        var turnos = ActasReunionApi.Segmentos(a);
        Assert.True(turnos.Count >= 8);
        Assert.Contains(ActasReunionApi.Hablantes(a).Values, v => v == "Ana Rojas Mora");
        var p = ActasReunionApi.Propuesta(a)!;
        Assert.Equal(2, p.Acuerdos.Count);
        Assert.All(p.Acuerdos, x => Assert.Equal("José Chaves", x.Responsable));
        Assert.All(p.Puntos, x => Assert.NotNull(x.Segundo));
        Assert.NotEmpty(p.Faltantes);
    }

    [Fact]
    public void La_transcripcion_del_anexo_lleva_marca_y_nombre()
    {
        var a = Acta();
        var (seg, hablantes) = ActasReunionApi.SegmentosDeTexto("[00:00:05] Ana Rojas: Iniciamos.\n[00:01:00] José Chaves: Leo la agenda.", ActasReunionApi.Participantes(a));
        a.Segmentos = JsonSerializer.Serialize(seg, ActasReunionApi.Json);
        a.Hablantes = JsonSerializer.Serialize(hablantes, ActasReunionApi.Json);
        var texto = ActasReunionApi.TextoTranscripcion(a);
        Assert.Contains("Ana Rojas Mora: Iniciamos.", texto);
        Assert.Contains("José Chaves: Leo la agenda.", texto);
        Assert.Contains("«Reunión de coordinación» del 27/12/2026", texto);
    }

    [Fact]
    public void Los_datos_para_la_IA_incluyen_participantes_agenda_y_segundos()
    {
        var a = Acta();
        var (seg, _) = ActasReunionApi.SegmentosDeTexto("[00:00:30] Ana Rojas: Iniciamos.", ActasReunionApi.Participantes(a));
        a.Segmentos = JsonSerializer.Serialize(seg, ActasReunionApi.Json);
        var datos = ActasReunionApi.DatosParaIa(a);
        Assert.Contains("Laura Méndez, Consultora (Proveedor S. A.) · Presente", datos);
        Assert.Contains("2. Presupuesto 2027", datos);
        Assert.Contains("30 · 1: Iniciamos.", datos);
    }
}
