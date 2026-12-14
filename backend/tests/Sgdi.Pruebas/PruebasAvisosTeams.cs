using System.Text.Json;
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Pruebas;

public sealed class PruebasAvisosTeams
{
    [Theory]
    [InlineData("https://ifam.webhook.office.com/webhookb2/abc", true)]
    [InlineData("https://prod-12.westus.logic.azure.com:443/workflows/x", true)]
    [InlineData("https://default123.environment.api.powerplatform.com/powerautomate/x", true)]
    [InlineData("http://ifam.webhook.office.com/x", false)]
    [InlineData("https://evil.example.com/office.com", false)]
    [InlineData("https://webhook.office.com.evil.net/x", false)]
    [InlineData("https://10.0.0.5/x", false)]
    [InlineData("https://ifam.webhook.office.com:8443/x", false)]
    [InlineData("", false)]
    public void Solo_acepta_direcciones_https_de_microsoft(string url, bool valida) => Assert.Equal(valida, AvisosTeams.DireccionValida(url));

    [Fact]
    public void La_tarjeta_es_adaptable_y_lleva_el_enlace_al_sistema()
    {
        var aviso = new AvisoTeams("Título", "Texto", [("Unidad", "3 vencidos")], "/tablero", Urgente: true);
        var json = JsonSerializer.Serialize(AvisosTeams.Tarjeta(aviso, "https://sgdi.ejemplo.go.cr", "SGDI · Empresa"));
        using var d = JsonDocument.Parse(json);
        var adjunto = d.RootElement.GetProperty("attachments")[0];
        Assert.Equal("message", d.RootElement.GetProperty("type").GetString());
        Assert.Equal("application/vnd.microsoft.card.adaptive", adjunto.GetProperty("contentType").GetString());
        var tarjeta = adjunto.GetProperty("content");
        Assert.Equal("AdaptiveCard", tarjeta.GetProperty("type").GetString());
        Assert.Equal("https://sgdi.ejemplo.go.cr/tablero", tarjeta.GetProperty("actions")[0].GetProperty("url").GetString());
        Assert.Contains("Attention", json);
        Assert.Contains("3 vencidos", json);
    }

    [Fact]
    public void Resumen_institucional_solo_cuando_hay_algo_que_decir()
    {
        Assert.Null(ResumenTeams.Construir([("Archivo", 0, 0)], 0));
        var sinVencidos = ResumenTeams.Construir([("Archivo", 0, 2)], 0)!;
        Assert.False(sinVencidos.Urgente);
        var r = ResumenTeams.Construir([("Archivo", 1, 2), ("Legal", 4, 0), ("TI", 0, 0)], 2)!;
        Assert.True(r.Urgente);
        Assert.Equal("Legal", r.Datos[0].Nombre);                 // primero la unidad con más vencidos
        Assert.DoesNotContain(r.Datos, d => d.Nombre == "TI");     // sin pendientes, no aparece
        Assert.Contains(r.Datos, d => d.Nombre == "Préstamos sin devolver" && d.Valor == "2");
        Assert.Contains("5 trámite(s) vencido(s)", r.Texto);
    }
}
