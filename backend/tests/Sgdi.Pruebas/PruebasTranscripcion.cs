using System.Text.Json;
using System.Text.Json.Nodes;
using Sgdi.Api.Funciones.Acuerdos;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Infraestructura.Ia;
using static Sgdi.Api.Funciones.Acuerdos.TranscripcionActasApi;

namespace Sgdi.Pruebas;

/// <summary>Del audio al acta: lectura de las respuestas de cada servicio, turnos de palabra y propuesta de la IA.</summary>
public sealed class PruebasTranscripcion
{
    [Fact]
    public void Lee_la_transcripcion_rapida_de_Speech_con_voces()
    {
        var j = JsonNode.Parse("""
            {"durationMilliseconds": 7260000, "combinedPhrases":[{"text":"..."}],
             "phrases":[
               {"offsetMilliseconds": 4000, "durationMilliseconds": 2500, "speaker": 2, "text": "Gracias, señora Presidenta."},
               {"offsetMilliseconds": 0, "durationMilliseconds": 3500, "speaker": 1, "text": "Buenas tardes, iniciamos la sesión."},
               {"offsetMilliseconds": 7000, "durationMilliseconds": 100, "speaker": 2, "text": "  "}]}
            """)!;
        var r = ClienteTranscripcion.LeerSpeech(j);
        Assert.Equal(7260, r.DuracionSegundos);
        Assert.Equal(2, r.Segmentos.Count);
        Assert.Equal(new SegmentoTranscrito(0, 3500, "1", "Buenas tardes, iniciamos la sesión."), r.Segmentos[0]);
        Assert.Equal("2", r.Segmentos[1].Hablante);
    }

    [Fact]
    public void Lee_la_respuesta_de_OpenAI_con_y_sin_segmentos()
    {
        var conVoces = ClienteTranscripcion.LeerOpenAi(JsonNode.Parse("""
            {"duration": 12.5, "segments":[{"speaker":"A","start":0.5,"end":3.25,"text":"Se abre la sesión."},{"speaker":"speaker_1","start":4,"end":6,"text":"Gracias."}]}
            """)!);
        Assert.Equal(new SegmentoTranscrito(500, 2750, "A", "Se abre la sesión."), conVoces.Segmentos[0]);
        Assert.Equal("1", conVoces.Segmentos[1].Hablante);
        Assert.Equal(12, conVoces.DuracionSegundos);

        var soloTexto = ClienteTranscripcion.LeerOpenAi(JsonNode.Parse("""{"text":"Todo el texto."}""")!);
        Assert.Single(soloTexto.Segmentos);
        Assert.Null(soloTexto.Segmentos[0].Hablante);
    }

    [Fact]
    public void Une_los_segmentos_seguidos_de_una_misma_voz_en_un_turno()
    {
        List<SegmentoTranscrito> s =
        [
            new(0, 2000, "1", "Buenas tardes."), new(2500, 2000, "1", "Iniciamos."),
            new(5000, 1000, "2", "Gracias."),
            new(6500, 1000, "1", "Primer punto."), new(20000, 1000, "1", "Tras una pausa larga."),
        ];
        var t = Turnos(s);
        Assert.Equal(4, t.Count);
        Assert.Equal("Buenas tardes. Iniciamos.", t[0].Texto);
        Assert.Equal(["1", "2", "1", "1"], t.Select(x => x.Hablante));
        Assert.Equal([0, 1, 2, 3], t.Select(x => x.Indice));
        Assert.Equal("00:00:20", Marca(t[3].Inicio));
        Assert.Equal("02:05:09", Marca(7509000));
    }

    [Fact]
    public void La_propuesta_descarta_lo_que_no_cuadra_y_reparte_los_turnos_por_articulo()
    {
        var turnos = Enumerable.Range(0, 6).Select(i => new Turno(i, i * 1000, i % 2 == 0 ? "1" : "2", $"t{i}")).ToList();
        Asistente ana = new(Guid.NewGuid(), "Ana Mora", "Presidenta"), luis = new(null, "Luis Soto", null);
        PuntoBreve p1 = new(Guid.NewGuid(), "1", "Orden del día", null), p2 = new(Guid.NewGuid(), "2", "Actas", null), p3 = new(Guid.NewGuid(), "3", "Informe", "Gerencia");
        var j = JsonNode.Parse("""
            {"voces":[{"voz":"1","asistente":"A1"},{"voz":"2","asistente":"A2"},{"voz":"9","asistente":"A1"},{"voz":"2","asistente":"A7"}],
             "articulos":[{"articulo":"P1","turno":1},{"articulo":"P3","turno":4},{"articulo":"P2","turno":5},{"articulo":"P9","turno":2},{"articulo":"P2","turno":"T2"}]}
            """)!.AsObject();
        var p = LeerPropuesta(j, turnos, [ana, luis], [p1, p2, p3]);
        Assert.True(p.PorIa);
        Assert.Equal(ana, p.Hablantes["1"]);
        Assert.Equal(luis, p.Hablantes["2"]);
        Assert.False(p.Hablantes.ContainsKey("9"));
        // P1 desde T1, P2 desde T2, P3 desde T4; el P2 repetido en T5 (fuera de orden) se descarta. T0 queda antes del primer artículo.
        Assert.Equal([null, p1.Id, p2.Id, p2.Id, p3.Id, p3.Id], p.Puntos);
        // Se guarda y se vuelve a leer igual.
        var leida = JsonSerializer.Deserialize<Propuesta>(JsonSerializer.Serialize(p, Json), Json)!;
        Assert.Equal(p.Puntos, leida.Puntos);
        Assert.Equal("Ana Mora", leida.Hablantes["1"]!.Nombre);
    }

    [Fact]
    public void Los_datos_para_la_IA_numeran_asistentes_articulos_y_turnos()
    {
        var d = DatosParaIa([new Turno(0, 61000, "1", "Se abre la sesión.")], [new Asistente(null, "Ana Mora", "Presidenta")], [new PuntoBreve(Guid.NewGuid(), "3", "Informe", "Gerencia")]);
        Assert.Contains("A1: Ana Mora (Presidenta)", d);
        Assert.Contains("P1: artículo 3. Informe — expone Gerencia", d);
        Assert.Contains("T0 [00:01:01] voz 1: Se abre la sesión.", d);
    }

    [Theory]
    [InlineData(ProveedorTranscripcion.AzureSpeech, "eastus2", "https://eastus2.api.cognitive.microsoft.com")]
    [InlineData(ProveedorTranscripcion.AzureSpeech, "https://mi-voz.cognitiveservices.azure.com/", "https://mi-voz.cognitiveservices.azure.com")]
    [InlineData(ProveedorTranscripcion.ServidorPropio, "http://whisper:8000", "http://whisper:8000")]
    public void Normaliza_la_direccion_del_servicio(ProveedorTranscripcion p, string e, string esperado)
        => Assert.Equal(esperado, ClienteTranscripcion.Endpoint(p, e));

    [Fact]
    public void Exige_https_para_los_servicios_externos()
        => Assert.Throws<InvalidOperationException>(() => ClienteTranscripcion.Endpoint(ProveedorTranscripcion.AzureOpenAI, "http://recurso.openai.azure.com"));

    [Fact]
    public void El_audio_de_prueba_es_un_wav_de_un_segundo()
    {
        var w = ClienteTranscripcion.Silencio();
        Assert.Equal(44 + 32000, w.Length);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(w, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(w, 8, 4));
    }
}
