using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;
using Xunit;

namespace Sgdi.Pruebas;

/// <summary>Vigilancia del propio SGDI, prueba de restauración y expediente sugerido por la IA.</summary>
public sealed class PruebasVigilanciaYRestauracion
{
    private static readonly MedicionSalud Sana = new(500, 1, 400, 12, [new EspacioDisco("/datos/archivos", 40L << 30, 100L << 30)]);

    [Fact]
    public void Sin_problemas_no_hay_nada_que_avisar()
    {
        Assert.Empty(VigilanciaSgdi.Problemas(Sana));
        Assert.Empty(VigilanciaSgdi.Problemas(Sana with { Peticiones = 3, Errores5xx = 2 }));    // pocos errores: no alarma
        Assert.Empty(VigilanciaSgdi.Problemas(Sana with { Peticiones = 5, P95Ms = 9000 }));     // muy pocas peticiones para hablar de lentitud
    }

    [Fact]
    public void Avisa_errores_lentitud_base_y_disco()
    {
        Assert.Contains("error del servidor", Assert.Single(VigilanciaSgdi.Problemas(Sana with { Errores5xx = 30 })));
        Assert.Contains("lento", Assert.Single(VigilanciaSgdi.Problemas(Sana with { P95Ms = 4500 })));
        Assert.Contains("base de datos", Assert.Single(VigilanciaSgdi.Problemas(Sana with { BdMs = 2500 })));
        Assert.Contains("poco espacio", Assert.Single(VigilanciaSgdi.Problemas(Sana with { Discos = [new EspacioDisco("/datos/archivos", 1L << 30, 500L << 30)] })));
        Assert.Contains("poco espacio", Assert.Single(VigilanciaSgdi.Problemas(Sana with { Discos = [new EspacioDisco("/tmp", 5L << 30, 60L << 30)] })));   // menos del 10 %
    }

    [Fact]
    public void El_monitor_entrega_la_ventana_y_empieza_otra()
    {
        var m = new MonitorPeticiones();
        for (var i = 1; i <= 100; i++) m.Anotar(i * 10, errorServidor: i % 25 == 0);
        var (n, e, p95) = m.Tomar();
        Assert.Equal((100, 4, 950L), (n, e, p95));
        Assert.Equal((0, 0, 0L), m.Tomar());
        Assert.True(MonitorPeticiones.Cuenta("/api/documentos"));
        Assert.False(MonitorPeticiones.Cuenta("/salud"));
        Assert.False(MonitorPeticiones.Cuenta("/api/documentos/1/versiones/1/descargar"));
    }

    private static SgdiDbContext Db() => new(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private sealed class SinParametros : IServicioParametros
    {
        public Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, Parametro>>(new Dictionary<string, Parametro>());
        public Task<string?> TextoAsync(string clave, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public void Invalidar() { }
    }

    private sealed class SinCorreo : IProveedorCorreo
    {
        public bool Configurado => false;
        public Task<string?> EnviarAsync(MensajeCorreo m, string nombreRemitente, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    [Fact]
    public async Task La_salud_se_guarda_y_el_reinicio_seguido_se_detecta()
    {
        await using var db = Db();
        var avisos = new ServicioNotificaciones(db, new SinParametros(), new SinCorreo());
        var t = new DateTimeOffset(2026, 12, 26, 20, 0, 0, TimeSpan.Zero);
        await EstadoServicios.RegistrarSaludAsync(db, avisos, ["Queda poco espacio."], "", t, default);
        var c = await db.ChequeosServicio.SingleAsync(x => x.Servicio == EstadoServicios.Sgdi);
        Assert.False(c.Ok);
        await EstadoServicios.RegistrarSaludAsync(db, avisos, [], "todo bien", t.AddMinutes(10), default);
        Assert.True((await db.ChequeosServicio.SingleAsync(x => x.Servicio == EstadoServicios.Sgdi)).Ok);

        await EstadoServicios.RegistrarArranqueAsync(db, avisos, t, default);
        var arranque = await db.ChequeosServicio.AsNoTracking().SingleAsync(x => x.Servicio == EstadoServicios.SgdiArranque);
        Assert.Equal(t, arranque.RevisadoEn);
        await EstadoServicios.RegistrarArranqueAsync(db, avisos, t.AddMinutes(5), default);   // sin administradores: no avisa a nadie, pero anota
        Assert.Equal(t.AddMinutes(5), (await db.ChequeosServicio.AsNoTracking().SingleAsync(x => x.Servicio == EstadoServicios.SgdiArranque)).RevisadoEn);
    }

    [Fact]
    public void La_prueba_de_restauracion_detecta_huellas_malas_y_copias_incompletas()
    {
        var vivos = new Dictionary<string, long> { ["documentos"] = 1000, ["versiones_documento"] = 1200 };
        var bien = new[] { new MuestraRestauracion("DOC-1", 1, "sistema_archivos", 10, true, null) };
        Assert.Empty(PruebaRestauracion.Evaluar(new Dictionary<string, long> { ["documentos"] = 995, ["versiones_documento"] = 1190 }, vivos, bien));
        var mala = new[] { bien[0], new MuestraRestauracion("DOC-2", 3, "azure_blob", 10, false, "La huella no coincide.") };
        Assert.Contains("DOC-2 v3", Assert.Single(PruebaRestauracion.Evaluar(vivos, vivos, mala)));
        var h = PruebaRestauracion.Evaluar(new Dictionary<string, long> { ["documentos"] = 500, ["versiones_documento"] = 1200 }, vivos, bien);
        Assert.Contains("falta más del 10 %", Assert.Single(h));
    }

    [Fact]
    public void La_conexion_de_prueba_cambia_solo_la_base()
    {
        var c = PruebaRestauracion.ConexionPrueba("Host=postgres;Database=sgdi;Username=sgdi;Password=x", "sgdi_restauracion");
        Assert.Contains("Database=sgdi_restauracion", c);
        Assert.Contains("Host=postgres", c);
    }

    [Fact]
    public void El_acta_de_restauracion_es_un_pdf()
    {
        var r = new ResultadoRestauracion("20270101T083000Z", DateTimeOffset.UtcNow.AddMinutes(-20), DateTimeOffset.UtcNow, true,
            new Dictionary<string, long> { ["documentos"] = 10 }, new Dictionary<string, long> { ["documentos"] = 10 },
            [new MuestraRestauracion("DOC-2026-0001", 1, "sistema_archivos", 2048, true, null)], []);
        var pdf = PruebaRestauracion.Pdf(r, "Municipalidad de Prueba", "#1d2958", 42);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public void Propone_el_expediente_que_comparte_palabras_y_serie()
    {
        var s = new SugerenciaIa("Solicitud de mantenimiento del camino a San Isidro", "Arreglo del camino vecinal de San Isidro", "OFI", "SER-07",
            "caminos, lastre", "Asociación de Desarrollo de San Isidro", null, null, null);
        var a = new IaApi.CandidatoExpediente(Guid.NewGuid(), "EXP-2026-0010", "Camino vecinal San Isidro", "Mantenimiento y lastreo", "SER-07");
        var b = new IaApi.CandidatoExpediente(Guid.NewGuid(), "EXP-2026-0011", "Camino a San Isidro (puente)", null, "SER-09");
        var c = new IaApi.CandidatoExpediente(Guid.NewGuid(), "EXP-2026-0012", "Presupuesto 2026", null, "SER-07");
        var r = IaApi.ExpedientesProbables(s, [c, b, a]);
        Assert.Equal(["EXP-2026-0010", "EXP-2026-0011"], r.Select(x => x.Codigo));
        Assert.StartsWith("Misma serie", r[0].Motivo);
        Assert.Empty(IaApi.ExpedientesProbables(s with { Titulo = null, Asunto = null, PalabrasClave = null, Remitente = null }, [a]));
    }
}
