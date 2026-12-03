using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;

namespace Sgdi.Infraestructura.Archivo;

/// <summary>
/// Reglas de la tabla de retención. Los plazos corren desde el cierre del expediente (archivo de gestión) y desde la
/// transferencia (archivo central); si se transfirió antes de vencer, el plazo central corre desde el vencimiento de gestión.
/// </summary>
public static class Retencion
{
    /// <summary>Inicio del plazo: la fecha del evento si la serie lo exige (o nada mientras no se registre); si no, el cierre.</summary>
    public static DateTimeOffset? InicioPlazo(Expediente e, NodoClasificacion? serie)
        => serie is null || e.CerradoEn is null ? null
            : string.IsNullOrWhiteSpace(serie.EventoRetencion) ? e.CerradoEn
            : e.FechaEvento is { } f ? new DateTimeOffset(f.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : null;

    public static DateTimeOffset? VenceGestion(Expediente e, NodoClasificacion? serie)
        => InicioPlazo(e, serie) is { } inicio ? inicio.AddYears(serie!.PlazoGestionAnios) : null;

    /// <summary>Cerrado, de una serie con evento y sin la fecha del evento: su plazo no corre todavía.</summary>
    public static bool EsperaEvento(Expediente e, NodoClasificacion? serie)
        => serie is { LlevaRetencion: true } && !string.IsNullOrWhiteSpace(serie.EventoRetencion) && e.FechaEvento is null;

    public static DateTimeOffset? VenceCentral(Expediente e, NodoClasificacion? serie)
    {
        var gestion = VenceGestion(e, serie);
        if (gestion is null) return null;
        var inicio = e.TransferidoEn is { } t && t > gestion ? t : gestion.Value;
        return inicio.AddYears(serie!.PlazoCentralAnios);
    }

    /// <summary>
    /// Disposición que rige: una declaratoria de valor científico-cultural (de la serie o del propio expediente o documento)
    /// obliga a conservar, diga lo que diga la tabla.
    /// </summary>
    public static DisposicionFinal DisposicionEfectiva(NodoClasificacion serie, bool declaratoriaPropia)
        => declaratoriaPropia || serie.DeclaratoriaValor ? DisposicionFinal.Conservacion : serie.Disposicion;

    /// <summary>Tipos de acta que admite hoy el expediente (vacío si no le corresponde ninguna).</summary>
    public static IReadOnlyList<TipoActa> AccionesAdmitidas(Expediente e, NodoClasificacion? serie, DateTimeOffset ahora)
    {
        if (serie is null || !serie.LlevaRetencion || e.Estado != EstadoExpediente.Cerrado || e.BloqueoLegal) return [];
        return e.Fase switch
        {
            FaseArchivo.Gestion when VenceGestion(e, serie) <= ahora => [TipoActa.Transferencia],
            FaseArchivo.Central when VenceCentral(e, serie) <= ahora => DisposicionEfectiva(serie, e.DeclaratoriaValor) switch
            {
                DisposicionFinal.Conservacion => [TipoActa.Conservacion],
                DisposicionFinal.Eliminacion => [TipoActa.Eliminacion],
                _ => [TipoActa.Conservacion, TipoActa.Eliminacion],
            },
            _ => [],
        };
    }

    /// <summary>Próximo vencimiento relevante según la fase (para mostrar «vence en…»).</summary>
    public static DateTimeOffset? ProximoVencimiento(Expediente e, NodoClasificacion? serie) => e.Fase switch
    {
        FaseArchivo.Gestion => VenceGestion(e, serie),
        FaseArchivo.Central => VenceCentral(e, serie),
        _ => null,
    };

    // ---------- Documentos sueltos (sin expediente) ----------
    // El plazo de gestión corre desde la fecha del documento (o su registro si no la tiene); lo demás es igual que en expedientes.

    private static DateTimeOffset InicioDocumento(Documento d)
        => d.FechaDocumento is { } f ? new DateTimeOffset(f.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : d.CreadoEn;

    public static DateTimeOffset? VenceGestion(Documento d, NodoClasificacion? serie)
        => serie is null || d.ExpedienteId is not null ? null : InicioDocumento(d).AddYears(serie.PlazoGestionAnios);

    public static DateTimeOffset? VenceCentral(Documento d, NodoClasificacion? serie)
    {
        var gestion = VenceGestion(d, serie);
        if (gestion is null) return null;
        var inicio = d.TransferidoEn is { } t && t > gestion ? t : gestion.Value;
        return inicio.AddYears(serie!.PlazoCentralAnios);
    }

    public static IReadOnlyList<TipoActa> AccionesAdmitidas(Documento d, NodoClasificacion? serie, DateTimeOffset ahora)
    {
        if (serie is null || !serie.LlevaRetencion || d.ExpedienteId is not null || d.Estado != EstadoDocumento.Registrado || d.BloqueoLegal) return [];
        return d.Fase switch
        {
            FaseArchivo.Gestion when VenceGestion(d, serie) <= ahora => [TipoActa.Transferencia],
            FaseArchivo.Central when VenceCentral(d, serie) <= ahora => DisposicionEfectiva(serie, d.DeclaratoriaValor) switch
            {
                DisposicionFinal.Conservacion => [TipoActa.Conservacion],
                DisposicionFinal.Eliminacion => [TipoActa.Eliminacion],
                _ => [TipoActa.Conservacion, TipoActa.Eliminacion],
            },
            _ => [],
        };
    }

    public static DateTimeOffset? ProximoVencimiento(Documento d, NodoClasificacion? serie) => d.Fase switch
    {
        FaseArchivo.Gestion => VenceGestion(d, serie),
        FaseArchivo.Central => VenceCentral(d, serie),
        _ => null,
    };

    /// <summary>Fase que resulta de ejecutar un acta.</summary>
    public static FaseArchivo FaseResultante(TipoActa tipo) => tipo switch
    {
        TipoActa.Transferencia => FaseArchivo.Central,
        TipoActa.Conservacion => FaseArchivo.Historico,
        _ => FaseArchivo.Eliminado,
    };

    /// <summary>Reglas de jerarquía del cuadro: sección bajo sección (o raíz), serie bajo sección, subserie bajo serie.</summary>
    public static bool PadreValido(TipoNodoClasificacion tipo, TipoNodoClasificacion? padre) => tipo switch
    {
        TipoNodoClasificacion.Seccion => padre is null or TipoNodoClasificacion.Seccion,
        TipoNodoClasificacion.Serie => padre is TipoNodoClasificacion.Seccion,
        _ => padre is TipoNodoClasificacion.Serie,
    };
}
