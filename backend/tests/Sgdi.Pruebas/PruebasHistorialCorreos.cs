using Sgdi.Api.Funciones;
using Sgdi.Dominio.Notificaciones;

namespace Sgdi.Pruebas;

public sealed class PruebasHistorialCorreos
{
    [Fact]
    public void El_estado_distingue_enviado_de_entregado()
    {
        var ahora = DateTimeOffset.UtcNow;
        Assert.Equal("pendiente", HistorialCorreosApi.EstadoDe(EstadoCorreo.Pendiente, null));
        Assert.Equal("enviado", HistorialCorreosApi.EstadoDe(EstadoCorreo.Enviado, null));
        Assert.Equal("confirmado", HistorialCorreosApi.EstadoDe(EstadoCorreo.Enviado, ahora));
        Assert.Equal("error", HistorialCorreosApi.EstadoDe(EstadoCorreo.Error, null));
        Assert.Equal("sin_correo", HistorialCorreosApi.EstadoDe(EstadoCorreo.NoAplica, null));
    }
}
