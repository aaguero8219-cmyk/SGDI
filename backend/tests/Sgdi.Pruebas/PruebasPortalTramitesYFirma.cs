using Microsoft.AspNetCore.DataProtection;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Archivo;
using Xunit;

namespace Sgdi.Pruebas;

/// <summary>Historial de la solicitud en el portal, catálogo de trámites e ingreso con Firma Digital.</summary>
public sealed class PruebasPortalTramitesYFirma
{
    private static SolicitudInformacion Sol(EstadoSolicitud estado) => new()
    {
        Codigo = "SOL-1", SolicitanteNombre = "Ana", Asunto = "Contratos", Detalle = "Copia de los contratos de 2025.", Estado = estado,
        Canal = "Portal ciudadano", RecibidaEn = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero), Vence = new DateOnly(2026, 12, 15),
    };

    [Fact]
    public void Historial_de_una_solicitud_recibida_solo_tiene_la_recepcion_y_la_respuesta_pendiente()
    {
        var (hitos, siguiente) = HistorialSolicitud.Armar(Sol(EstadoSolicitud.Recibida), [], null);
        Assert.Equal(["recibida", "respuesta"], hitos.Select(h => h.Clave));
        Assert.Equal("pendiente", hitos[^1].Estado);
        Assert.Contains("15/12/2026", hitos[^1].Detalle);
        Assert.Contains("asignará", siguiente);
    }

    [Fact]
    public void Historial_ordena_los_eventos_y_marca_la_prevencion_vigente()
    {
        var s = Sol(EstadoSolicitud.Prevenida);
        s.PrevenidaEn = s.RecibidaEn.AddDays(3);
        s.Prevencion = "Indique el período.";
        s.SubsanarAntes = new DateOnly(2026, 12, 10);
        var eventos = new[] { ("solicitud.adjunto_portal", s.RecibidaEn.AddDays(1)), ("solicitud.asignacion", s.RecibidaEn.AddHours(2)) };
        var (hitos, siguiente) = HistorialSolicitud.Armar(s, eventos, "Asesoría Legal");
        Assert.Equal(["recibida", "asignada", "adjunto", "prevencion", "respuesta"], hitos.Select(h => h.Clave));
        Assert.Equal("La atiende Asesoría Legal.", hitos[1].Detalle);
        Assert.Equal("actual", hitos.Single(h => h.Clave == "prevencion").Estado);
        Assert.Contains("10/12/2026", siguiente);
    }

    [Theory]
    [InlineData(ResultadoSolicitud.Concedida, "Atendida", "hecho")]
    [InlineData(ResultadoSolicitud.Denegada, "Denegada", "observado")]
    public void Historial_cerrado_termina_con_el_resultado_y_sin_siguiente_paso(ResultadoSolicitud resultado, string titulo, string estado)
    {
        var s = Sol(EstadoSolicitud.Atendida);
        s.Resultado = resultado;
        s.RespondidaEn = s.RecibidaEn.AddDays(5);
        var (hitos, siguiente) = HistorialSolicitud.Armar(s, [], null);
        Assert.Equal("cierre", hitos[^1].Clave);
        Assert.Equal(titulo, hitos[^1].Titulo);
        Assert.Equal(estado, hitos[^1].Estado);
        Assert.Null(siguiente);
    }

    private static SolicitudTramitePortal Tramite(IReadOnlyList<CampoTramite>? campos = null, IReadOnlyList<string>? docs = null, string codigo = "constancia")
        => new(codigo, "Constancia de no adeudo", null, "Estar al día", campos, docs, null, 3);

    [Fact]
    public void Catalogo_valida_codigo_campos_y_documentos()
    {
        Assert.Empty(TramitesPortalApi.Validar(Tramite([new("", "Número de finca", "texto", true)], ["Copia de la cédula"]), out var campos, out var docs));
        Assert.Equal("numero_de_finca", campos.Single().Clave);
        Assert.Equal(["Copia de la cédula"], docs);

        Assert.Contains("codigo", TramitesPortalApi.Validar(Tramite(codigo: "Con Espacios"), out _, out _).Keys);
        Assert.Contains("campos[0]", TramitesPortalApi.Validar(Tramite([new("", "Motivo", "seleccion", true, ["Única"])]), out _, out _).Keys);
        Assert.Contains("campos[1]", TramitesPortalApi.Validar(Tramite([new("", "Finca", "texto", true), new("", "finca", "numero", false)]), out _, out _).Keys);
        Assert.Contains("campos[0]", TramitesPortalApi.Validar(Tramite([new("", "Foto", "archivo", true)]), out _, out _).Keys);
        Assert.Contains("documentosObligatorios", TramitesPortalApi.Validar(Tramite(docs: ["a", "b", "c", "d", "e", "f"]), out _, out _).Keys);
    }

    [Fact]
    public void Catalogo_revisa_lo_que_llena_la_persona_y_arma_el_texto_para_quien_atiende()
    {
        var t = new TramitePortal
        {
            Codigo = "permiso", Nombre = "Permiso de construcción", DocumentosObligatorios = ["Plano"],
            Campos = System.Text.Json.JsonSerializer.Serialize(new CampoTramite[]
            {
                new("finca", "Número de finca", "texto", true), new("area", "Área (m²)", "numero", true),
                new("inicio", "Fecha de inicio", "fecha", false), new("uso", "Uso", "seleccion", true, ["Vivienda", "Comercio"]),
            }, System.Text.Json.JsonSerializerOptions.Web),
        };
        var (errores, _, _) = TramitesPortalApi.RevisarDatos(t, new Dictionary<string, string?> { ["area"] = "mucho", ["uso"] = "Industria", ["inicio"] = "31/12/2026" });
        Assert.Equal(["datos.finca", "datos.area", "datos.inicio", "datos.uso"], errores.Keys);

        var (ok, datos, texto) = TramitesPortalApi.RevisarDatos(t, new Dictionary<string, string?> { ["finca"] = " 1-234567 ", ["area"] = "120.5", ["uso"] = "Vivienda", ["inicio"] = "2027-01-15" });
        Assert.Empty(ok);
        Assert.Equal("1-234567", datos["finca"]);
        Assert.Contains("- Fecha de inicio: 15/01/2027", texto);
        Assert.Contains("Documentos requeridos por el trámite: Plano.", texto);
    }

    [Theory]
    [InlineData("/portal/solicitudes/SOL-1", "/portal/solicitudes/SOL-1")]
    [InlineData("/portal/notificaciones", "/portal/notificaciones")]
    [InlineData("https://malo.example/portal", "/portal/solicitudes")]
    [InlineData("//malo.example/portal", "/portal/solicitudes")]
    [InlineData("/inicio", "/portal/solicitudes")]
    [InlineData("/portal/..//malo", "/portal/solicitudes")]
    [InlineData(null, "/portal/solicitudes")]
    public void Firma_solo_vuelve_a_rutas_del_portal(string? volver, string esperado) => Assert.Equal(esperado, PortalFirmaApi.VolverSeguro(volver));

    [Fact]
    public void Firma_el_comprobante_de_vinculo_no_se_puede_falsificar()
    {
        var proteccion = new EphemeralDataProtectionProvider();
        var ticket = PortalFirmaApi.Ticket(proteccion, new IdentidadFirma("205720150", "ANA MORA", "ABC"));
        Assert.Equal("205720150", PortalFirmaApi.LeerTicket(proteccion, ticket)?.Cedula);
        Assert.Null(PortalFirmaApi.LeerTicket(proteccion, ticket[..^4] + "AAAA"));
        Assert.Null(PortalFirmaApi.LeerTicket(new EphemeralDataProtectionProvider(), ticket));   // otra llave
        Assert.Null(PortalFirmaApi.LeerTicket(proteccion, null));
        Assert.Equal("a••••@correo.cr", PortalFirmaApi.Enmascarar("ana.m@correo.cr"));
    }
}
