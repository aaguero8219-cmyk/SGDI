using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Infraestructura.Archivo;

namespace Sgdi.Pruebas;

public sealed class PruebasRetencion
{
    private static readonly DateTimeOffset Cierre = new(2020, 3, 15, 0, 0, 0, TimeSpan.Zero);

    private static NodoClasificacion Serie(int gestion, int central, DisposicionFinal disp = DisposicionFinal.Eliminacion)
        => new() { Codigo = "S1", Nombre = "Serie", Tipo = TipoNodoClasificacion.Serie, PlazoGestionAnios = gestion, PlazoCentralAnios = central, Disposicion = disp };

    private static Expediente Exp(FaseArchivo fase = FaseArchivo.Gestion, EstadoExpediente estado = EstadoExpediente.Cerrado, DateTimeOffset? transferido = null, bool bloqueo = false)
        => new() { Codigo = "EXP-1", Titulo = "Prueba", Estado = estado, CerradoEn = estado == EstadoExpediente.Cerrado ? Cierre : null, Fase = fase, TransferidoEn = transferido, BloqueoLegal = bloqueo };

    [Fact]
    public void Los_plazos_corren_desde_el_cierre()
    {
        var s = Serie(2, 3);
        Assert.Equal(Cierre.AddYears(2), Retencion.VenceGestion(Exp(), s));
        Assert.Equal(Cierre.AddYears(5), Retencion.VenceCentral(Exp(), s));
    }

    [Fact]
    public void Una_transferencia_tardia_corre_el_plazo_central()
    {
        var s = Serie(2, 3);
        var tarde = Cierre.AddYears(4);
        Assert.Equal(tarde.AddYears(3), Retencion.VenceCentral(Exp(FaseArchivo.Central, transferido: tarde), s));
    }

    [Fact]
    public void Abierto_sin_serie_o_con_bloqueo_no_admite_acciones()
    {
        var ahora = Cierre.AddYears(50);
        Assert.Empty(Retencion.AccionesAdmitidas(Exp(estado: EstadoExpediente.Abierto), Serie(0, 0), ahora));
        Assert.Empty(Retencion.AccionesAdmitidas(Exp(), null, ahora));
        Assert.Empty(Retencion.AccionesAdmitidas(Exp(bloqueo: true), Serie(0, 0), ahora));
        var seccion = Serie(0, 0);
        seccion.Tipo = TipoNodoClasificacion.Seccion;
        Assert.Empty(Retencion.AccionesAdmitidas(Exp(), seccion, ahora));
    }

    [Fact]
    public void En_gestion_solo_se_transfiere_al_vencer()
    {
        var s = Serie(2, 3);
        Assert.Empty(Retencion.AccionesAdmitidas(Exp(), s, Cierre.AddYears(2).AddDays(-1)));
        Assert.Equal([TipoActa.Transferencia], Retencion.AccionesAdmitidas(Exp(), s, Cierre.AddYears(2)));
    }

    [Theory]
    [InlineData(DisposicionFinal.Eliminacion, new[] { TipoActa.Eliminacion })]
    [InlineData(DisposicionFinal.Conservacion, new[] { TipoActa.Conservacion })]
    [InlineData(DisposicionFinal.Seleccion, new[] { TipoActa.Conservacion, TipoActa.Eliminacion })]
    public void En_central_la_disposicion_final_decide(DisposicionFinal disp, TipoActa[] esperadas)
    {
        var s = Serie(1, 1, disp);
        var e = Exp(FaseArchivo.Central, transferido: Cierre.AddYears(1));
        Assert.Empty(Retencion.AccionesAdmitidas(e, s, Cierre.AddYears(2).AddDays(-1)));
        Assert.Equal(esperadas, Retencion.AccionesAdmitidas(e, s, Cierre.AddYears(2)));
    }

    [Fact]
    public void Historico_y_eliminado_no_admiten_mas_acciones()
    {
        var ahora = Cierre.AddYears(100);
        Assert.Empty(Retencion.AccionesAdmitidas(Exp(FaseArchivo.Historico), Serie(0, 0), ahora));
        Assert.Empty(Retencion.AccionesAdmitidas(Exp(FaseArchivo.Eliminado), Serie(0, 0), ahora));
    }

    [Theory]
    [InlineData(TipoNodoClasificacion.Seccion, null, true)]
    [InlineData(TipoNodoClasificacion.Seccion, TipoNodoClasificacion.Seccion, true)]
    [InlineData(TipoNodoClasificacion.Seccion, TipoNodoClasificacion.Serie, false)]
    [InlineData(TipoNodoClasificacion.Serie, TipoNodoClasificacion.Seccion, true)]
    [InlineData(TipoNodoClasificacion.Serie, null, false)]
    [InlineData(TipoNodoClasificacion.Serie, TipoNodoClasificacion.Serie, false)]
    [InlineData(TipoNodoClasificacion.Subserie, TipoNodoClasificacion.Serie, true)]
    [InlineData(TipoNodoClasificacion.Subserie, TipoNodoClasificacion.Seccion, false)]
    public void Jerarquia_del_cuadro(TipoNodoClasificacion tipo, TipoNodoClasificacion? padre, bool valido)
        => Assert.Equal(valido, Retencion.PadreValido(tipo, padre));

    [Fact]
    public void Fase_resultante_de_cada_acta()
    {
        Assert.Equal(FaseArchivo.Central, Retencion.FaseResultante(TipoActa.Transferencia));
        Assert.Equal(FaseArchivo.Historico, Retencion.FaseResultante(TipoActa.Conservacion));
        Assert.Equal(FaseArchivo.Eliminado, Retencion.FaseResultante(TipoActa.Eliminacion));
    }
}
