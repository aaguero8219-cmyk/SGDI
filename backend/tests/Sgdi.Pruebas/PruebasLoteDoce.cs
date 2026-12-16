using System.Security.Cryptography;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Sgdi.Api.Funciones;
using Sgdi.Api.Manual;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Produccion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Antivirus;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Pruebas;

/// <summary>
/// Lote «del 1 al 12»: antivirus, tiempos por etapa y mapa de vencimientos, firma en orden, expedientes modelo, Excel,
/// mensajería SMS/WhatsApp, citas de ventanilla y chat de ayuda del portal.
/// </summary>
public sealed class PruebasLoteDoce
{
    // ── 1. Antivirus ──

    [Theory]
    [InlineData("stream: OK", true, true, null)]
    [InlineData("stream: Eicar-Test-Signature FOUND", true, false, "Eicar-Test-Signature")]
    [InlineData("INSTREAM size limit exceeded. ERROR", false, true, null)]
    public void Interpreta_las_respuestas_de_clamd(string respuesta, bool analizado, bool limpio, string? amenaza)
    {
        var r = AnalizadorClamAv.Interpretar(respuesta);
        Assert.Equal(analizado, r.Analizado);
        Assert.Equal(limpio, r.Limpio);
        Assert.Equal(amenaza, r.Amenaza);
    }

    private sealed class Memoria : IProveedorAlmacenamiento
    {
        public readonly Dictionary<string, byte[]> Objetos = [];
        public string Codigo => "local";
        public string Nombre => "local";
        public bool Configurado => true;
        public async Task GuardarAsync(string ubicacion, Stream contenido, long largo, CancellationToken ct)
        {
            using var ms = new MemoryStream();
            await contenido.CopyToAsync(ms, ct);
            Objetos[ubicacion] = ms.ToArray();
        }
        public Task<Stream> AbrirAsync(string ubicacion, CancellationToken ct) => Task.FromResult<Stream>(new MemoryStream(Objetos[ubicacion]));
        public Task EliminarAsync(string ubicacion, CancellationToken ct) { Objetos.Remove(ubicacion); return Task.CompletedTask; }
        public Task<EstadoProveedor> ProbarAsync(CancellationToken ct) => Task.FromResult(new EstadoProveedor("local", "local", true, true, "", 0));
    }

    /// <summary>Antivirus de prueba: «infectado» si el contenido trae la marca EICAR; sin respuesta si así se pide.</summary>
    private sealed class AntivirusFalso(bool obligatorio, bool responde = true) : IAnalizadorAntivirus
    {
        public readonly List<int> Recibidos = [];
        public bool Configurado => true;
        public bool Obligatorio => obligatorio;
        public Task<ISesionAntivirus?> AbrirAsync(CancellationToken ct) => Task.FromResult<ISesionAntivirus?>(new Sesion(this, responde));
        public Task<string?> VersionAsync(CancellationToken ct) => Task.FromResult<string?>("prueba");
        private sealed class Sesion(AntivirusFalso a, bool responde) : ISesionAntivirus
        {
            private readonly MemoryStream _todo = new();
            public ValueTask EnviarAsync(ReadOnlyMemory<byte> segmento, CancellationToken ct) { _todo.Write(segmento.Span); a.Recibidos.Add(segmento.Length); return ValueTask.CompletedTask; }
            public Task<ResultadoAntivirus> TerminarAsync(CancellationToken ct)
                => Task.FromResult(!responde ? new ResultadoAntivirus(false, true, null, "sin respuesta")
                    : Encoding.ASCII.GetString(_todo.ToArray()).Contains("EICAR", StringComparison.Ordinal) ? new ResultadoAntivirus(true, false, "Eicar-Test-Signature")
                    : new ResultadoAntivirus(true, true, null));
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class Parametros(Dictionary<string, string>? valores = null, Dictionary<string, int>? enteros = null) : IServicioParametros
    {
        public Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, Parametro>>(new Dictionary<string, Parametro>());
        public Task<string?> TextoAsync(string clave, CancellationToken ct = default) => Task.FromResult(valores?.GetValueOrDefault(clave));
        public Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default) => Task.FromResult(enteros?.GetValueOrDefault(clave, porDefecto) ?? porDefecto);
        public Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default)
            => Task.FromResult(valores?.GetValueOrDefault(clave) is { } v ? v == "true" : porDefecto);
        public void Invalidar() { }
    }

    private static CifradoEnvolvente Cifrado() => new(new KekConfigurada(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Almacenamiento:Claves:Activa"] = "k1", ["Almacenamiento:Claves:Lista:k1"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
    }).Build()));

    private static ServicioAlmacenamiento Almacen(Memoria m, IAnalizadorAntivirus? av)
        => new([m], Cifrado(), new Parametros(new() { [ClavesParametro.ProveedorPredeterminado] = "local" }), TimeProvider.System, av);

    [Fact]
    public async Task Un_archivo_infectado_no_llega_al_repositorio()
    {
        var m = new Memoria();
        var av = new AntivirusFalso(obligatorio: false);
        var alm = Almacen(m, av);
        var eicar = Encoding.ASCII.GetBytes("X5O!P%@AP[4\\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*");
        var ex = await Assert.ThrowsAsync<ArchivoInfectadoException>(() => alm.GuardarAsync(new MemoryStream(eicar), NivelesAcceso.Interno, default));
        Assert.Equal("Eicar-Test-Signature", ex.Amenaza);
        Assert.Empty(m.Objetos);
        Assert.Equal(eicar.Length, av.Recibidos.Sum());     // el antivirus vio el contenido original completo

        var limpio = await alm.GuardarAsync(new MemoryStream(Encoding.UTF8.GetBytes("oficio de prueba")), NivelesAcceso.Interno, default);
        Assert.Single(m.Objetos);
        Assert.Equal("local", limpio.Proveedor);
    }

    [Fact]
    public async Task Si_el_antivirus_es_obligatorio_y_no_responde_no_se_guarda()
    {
        var m = new Memoria();
        await Assert.ThrowsAsync<AntivirusNoDisponibleException>(() =>
            Almacen(m, new AntivirusFalso(obligatorio: true, responde: false)).GuardarAsync(new MemoryStream([1, 2, 3]), NivelesAcceso.Interno, default));
        Assert.Empty(m.Objetos);
        // No obligatorio: se guarda aunque no haya veredicto.
        await Almacen(m, new AntivirusFalso(obligatorio: false, responde: false)).GuardarAsync(new MemoryStream([1, 2, 3]), NivelesAcceso.Interno, default);
        Assert.Single(m.Objetos);
    }

    // ── 5 y 6. Tiempos por etapa y mapa de vencimientos ──

    [Fact]
    public void Mide_promedio_y_mediana_e_identifica_la_etapa_mas_lenta()
    {
        var m = TableroEtapasApi.Medir("Atención", [1, 3, null, 8]);
        Assert.Equal(3, m.Casos);
        Assert.Equal(4.0, m.Promedio);
        Assert.Equal(3.0, m.Mediana);
        Assert.Equal(0, TableroEtapasApi.Medir("x", []).Casos);

        var casos = new List<TableroEtapasApi.Caso>
        {
            new(null, [0.5, 1, 0.2, 6, 7.7]),
            new(null, [0.5, 3, 0.2, 2, 5.7]),
        };
        var r = TableroEtapasApi.Resumir(null, "General", casos, TableroEtapasApi.Etapas);
        Assert.Equal("Atención", r.Cuello);
        Assert.Equal(6.7, r.TotalPromedio);
        Assert.Equal(2, r.Tramites);
    }

    [Fact]
    public void El_mapa_ubica_cada_plazo_en_su_semana()
    {
        var hoy = new DateOnly(2026, 12, 16);   // miércoles
        Assert.Equal(new DateOnly(2026, 12, 14), TableroEtapasApi.Lunes(hoy));
        Assert.Equal(new DateOnly(2026, 12, 14), TableroEtapasApi.Lunes(new DateOnly(2026, 12, 20)));   // domingo
        var u = Guid.NewGuid();
        var mapa = TableroEtapasApi.Armar([(u, hoy), (u, hoy.AddDays(1)), (u, hoy.AddDays(14)), (u, hoy.AddDays(-200))], new Dictionary<Guid, string> { [u] = "Finanzas" }, hoy);
        Assert.Equal(13, mapa.Semanas.Count);
        var fila = Assert.Single(mapa.Filas);
        Assert.Equal(1, fila.Anteriores);
        Assert.Equal(2, fila.Celdas[8]);      // semana actual
        Assert.Equal(1, fila.Celdas[10]);     // dos semanas adelante
        Assert.Equal(4, fila.Total);
    }

    // ── 7. Firma en orden ──

    [Fact]
    public async Task En_la_firma_en_orden_solo_firma_a_quien_le_toca()
    {
        var db = new SgdiDbContext(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        Guid ana = Guid.NewGuid(), beto = Guid.NewGuid(), carla = Guid.NewGuid(), doc = Guid.NewGuid();
        db.Usuarios.AddRange(new Usuario { Id = ana, NombreUsuario = "ana", NombreCompleto = "Ana Rojas", Correo = "a@e" },
            new Usuario { Id = beto, NombreUsuario = "beto", NombreCompleto = "Beto Mora", Correo = "b@e" },
            new Usuario { Id = carla, NombreUsuario = "carla", NombreCompleto = "Carla Solís", Correo = "c@e" });
        db.Borradores.Add(new Borrador { Titulo = "Oficio", TipoDocumental = "OFI", AutorId = ana, DocumentoId = doc, FirmaEnOrden = true,
            Remitentes = System.Text.Json.JsonSerializer.Serialize(new[] { ana, beto }) });
        await db.SaveChangesAsync();

        Assert.Equal(ana, (await RedaccionFormulario.TurnoAsync(db, doc, default)).Siguiente);
        Assert.NotNull(await RedaccionFormulario.ValidarTurnoAsync(db, doc, beto, default));   // a Beto todavía no le toca
        Assert.Null(await RedaccionFormulario.ValidarTurnoAsync(db, doc, ana, default));
        Assert.Null(await RedaccionFormulario.ValidarTurnoAsync(db, doc, carla, default));     // quien no es remitente no queda sujeto al orden

        db.FirmasCertificadas.Add(new FirmaCertificada { DocumentoId = doc, FirmanteId = ana, Calidad = "Física", NombreCertificado = "ANA", Identificacion = "1",
            SerieCertificado = "s", EmisorCertificado = "e", Nivel = "B-LTA", Indicacion = "TOTAL_PASSED" });
        await db.SaveChangesAsync();
        Assert.Equal(beto, (await RedaccionFormulario.TurnoAsync(db, doc, default)).Siguiente);
        Assert.Null(await RedaccionFormulario.ValidarTurnoAsync(db, doc, beto, default));
    }

    // ── 8. Expedientes modelo ──

    [Fact]
    public void La_lista_de_requisitos_marca_lo_que_falta_y_no_cuenta_dos_veces_un_documento()
    {
        RequisitoModelo[] req = [new("Oferta 1", "OFE"), new("Oferta 2", "OFE"), new("Contrato", "CON"), new("Anexo", "ANX", Obligatorio: false)];
        var r = ModelosExpedienteApi.Evaluar(Guid.NewGuid(), "Contratación", req, [("OFE", "DOC-1", true)], new Dictionary<string, string> { ["OFE"] = "Oferta" });
        Assert.True(r.Requisitos[0].Cumple);
        Assert.False(r.Requisitos[1].Cumple);                 // la segunda oferta no reutiliza el mismo documento
        Assert.False(r.Requisitos[2].Cumple);
        Assert.Equal(2, r.FaltanObligatorios);                // el anexo opcional no cuenta
        Assert.Equal("Oferta", r.Requisitos[0].TipoNombre);

        var conOculto = ModelosExpedienteApi.Evaluar(null, null, [new("Contrato", "CON")], [("CON", "DOC-9", false)], new Dictionary<string, string>());
        Assert.True(conOculto.Requisitos[0].Cumple);
        Assert.Empty(conOculto.Requisitos[0].Documentos);     // cumple, pero no se muestra el código de lo que la persona no puede ver
        Assert.Empty(ModelosExpedienteApi.Requisitos("no es json"));
    }

    // ── 9. Excel ──

    [Fact]
    public void Convierte_el_csv_en_una_hoja_con_tipos_y_sin_formulas()
    {
        var csv = "﻿Código;Título;Documentos;Apertura;Nota\r\n" +
                  "EXP-0001;\"Compra; equipo\";12;2026-03-05;'=HYPERLINK(\"x\")\r\n" +
                  "007;\"Dice \"\"hola\"\"\nen dos líneas\";3,5;2026-03-05 14:30;\r\n";
        var filas = HojaExcel.LeerCsv(csv);
        Assert.Equal(3, filas.Count);
        Assert.Equal("Compra; equipo", filas[1][1]);
        Assert.Equal("Dice \"hola\"\nen dos líneas", filas[2][1]);
        Assert.Equal("=HYPERLINK(\"x\")", HojaExcel.Limpiar(filas[1][4]));

        Assert.Equal(CellValues.Number, HojaExcel.Celda("12").Tipo);
        Assert.Equal(CellValues.InlineString, HojaExcel.Celda("007").Tipo);       // los ceros a la izquierda se conservan
        Assert.Equal(2u, HojaExcel.Celda("2026-03-05").Estilo);
        Assert.Equal(3u, HojaExcel.Celda("2026-03-05 14:30").Estilo);
        Assert.Equal("AA", HojaExcel.Columna(26));

        var bytes = HojaExcel.Crear(filas.Select(f => (IReadOnlyList<string>)f).ToList(), "inventario");
        using var doc = SpreadsheetDocument.Open(new MemoryStream(bytes), false);
        var hoja = doc.WorkbookPart!.WorksheetParts.Single().Worksheet;
        Assert.Empty(hoja.Descendants<CellFormula>());
        var textos = hoja.Descendants<InlineString>().Select(i => i.InnerText).ToList();
        Assert.Contains("=HYPERLINK(\"x\")", textos);                              // queda como texto, nunca como fórmula
        Assert.NotNull(hoja.GetFirstChild<AutoFilter>());
        Assert.Equal("inventario", doc.WorkbookPart.Workbook.Descendants<Sheet>().Single().Name!.Value);
    }

    // ── 10. Mensajería ──

    [Theory]
    [InlineData("8888-7777", "+50688887777")]
    [InlineData("+1 (555) 123-4567", "+15551234567")]
    [InlineData("0050688887777", "+50688887777")]
    [InlineData("12", null)]
    [InlineData("", null)]
    public void Normaliza_telefonos(string entrada, string? esperado) => Assert.Equal(esperado, ProveedorMensajeria.Normalizar(entrada));

    [Fact]
    public void Sin_configuracion_completa_no_hay_canales()
    {
        static IProveedorMensajeria P(Dictionary<string, string?> c)
            => new ProveedorMensajeria(new ConfigurationBuilder().AddInMemoryCollection(c).Build(), null!, NullLogger<ProveedorMensajeria>.Instance);
        Assert.Empty(P([]).Canales);
        Assert.Empty(P(new() { ["Mensajeria:Proveedor"] = "twilio", ["Mensajeria:Twilio:CuentaSid"] = "AC1", ["Mensajeria:Twilio:RemitenteSms"] = "+1" }).Canales);   // sin token
        Assert.Equal(["sms", "whatsapp"], P(new() { ["Mensajeria:Proveedor"] = "twilio", ["Mensajeria:Twilio:CuentaSid"] = "AC1", ["Mensajeria:Twilio:TokenAutenticacion"] = "t",
            ["Mensajeria:Twilio:RemitenteSms"] = "+1", ["Mensajeria:Twilio:RemitenteWhatsApp"] = "+2" }).Canales);
        Assert.Empty(P(new() { ["Mensajeria:Proveedor"] = "webhook", ["Mensajeria:Webhook:Url"] = "http://pasarela.ejemplo/sms" }).Canales);   // sin HTTPS
        var w = P(new() { ["Mensajeria:Proveedor"] = "webhook", ["Mensajeria:Webhook:Url"] = "https://pasarela.ejemplo/sms", ["Mensajeria:Webhook:Canales"] = "whatsapp, fax" });
        Assert.Equal(["whatsapp"], w.Canales);
        Assert.False(w.Disponible("sms"));
        Assert.Equal("********7777", ProveedorMensajeria.Enmascarar("+50688887777"));
    }

    // ── 11. Citas ──

    [Fact]
    public void Los_espacios_salen_del_horario_y_la_duracion()
    {
        var e = CitasVentanillaApi.Espacios("08:00-09:00, 13:00-13:50, malo, 10:00-09:00", 20);
        Assert.Equal(["08:00", "08:20", "08:40", "13:00", "13:20"], e.Select(h => h.ToString("HH:mm")).ToArray());
        Assert.Empty(CitasVentanillaApi.Espacios("08:00-12:00", 0));
    }

    [Fact]
    public void La_agenda_salta_fines_de_semana_y_feriados_y_descuenta_lo_ocupado()
    {
        var ahora = new DateTimeOffset(2026, 12, 18, 8, 45, 0, TimeSpan.FromHours(-6));   // viernes 8:45
        var espacios = CitasVentanillaApi.Espacios("08:00-10:00", 30);                      // 8:00, 8:30, 9:00, 9:30
        var feriados = new List<Feriado> { new() { Fecha = new DateOnly(2026, 12, 21), Nombre = "Feriado de prueba" } };
        var dias = CitasVentanillaApi.Calcular(ahora, espacios, 2, 3, feriados, [(new DateOnly(2026, 12, 22), new TimeOnly(9, 0)), (new DateOnly(2026, 12, 22), new TimeOnly(9, 0))]);
        Assert.Equal([new DateOnly(2026, 12, 18), new DateOnly(2026, 12, 22), new DateOnly(2026, 12, 23)], dias.Select(d => d.Fecha).ToArray());
        Assert.Equal(["09:30"], dias[0].Espacios.Select(x => x.Hora).ToArray());           // hoy: solo lo que empieza en más de 30 minutos
        Assert.Equal(0, dias[1].Espacios.Single(x => x.Hora == "09:00").Libres);            // dos cupos, dos ocupados
        Assert.Equal(2, dias[1].Espacios.Single(x => x.Hora == "08:00").Libres);
    }

    // ── 12. Chat de ayuda del portal ──

    [Fact]
    public void La_guia_del_portal_responde_y_el_chat_tapa_datos_sensibles()
    {
        var capitulos = AyudaPortalApi.Contenido.Capitulos;
        Assert.True(capitulos.Length >= 4);
        Assert.Contains(ManualApi.Buscar("¿cómo reservo una cita?", capitulos), x => x.Seccion.Clave == "citas");
        Assert.Contains(ManualApi.Buscar("olvidé la contraseña", capitulos), x => x.Seccion.Clave == "recuperar");
        var limpio = AyudaPortalApi.Depurar("Mi clave es ABCDE-FGHJK, mi cédula 1-1234-5678 y mi correo ana@correo.cr");
        Assert.DoesNotContain("ABCDE", limpio);
        Assert.DoesNotContain("1234", limpio);
        Assert.DoesNotContain("ana@correo.cr", limpio);
        Assert.Contains("[clave]", limpio);
    }
}
