using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Sgdi.Api.Funciones.Acuerdos;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Pruebas;

/// <summary>
/// Tomos del libro de actas electrónico: agrupan las actas de un año (NTN-006 5.4) y no reciben actas hasta que la Auditoría
/// firma digitalmente la razón de apertura.
/// </summary>
public sealed class PruebasLibroActas
{
    private sealed class Bitacora : IRegistroBitacora
    {
        public List<NuevoEvento> Eventos { get; } = [];
        public Task RegistrarAsync(NuevoEvento evento, CancellationToken ct = default) { Eventos.Add(evento); return Task.CompletedTask; }
    }

    private static readonly Guid Organo = Guid.NewGuid();
    private static readonly Guid Auditora = Guid.NewGuid();

    private static SgdiDbContext Db() => new(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static ServicioActas Servicio(SgdiDbContext db) => new(db, null!, null!, null!, null!, null!, new Bitacora(),
        new FakeTimeProvider(new DateTimeOffset(2027, 1, 20, 15, 0, 0, TimeSpan.Zero)), null!, NullLogger<ServicioActas>.Instance);

    private static LibroActas Libro(SgdiDbContext db, int anio)
    {
        var apertura = new Documento { Codigo = $"LIB-{anio}", Titulo = "Razón de apertura", TipoDocumental = "LIB" };
        db.Documentos.Add(apertura);
        var l = new LibroActas
        {
            OrganoId = Organo, Tomo = anio - 1988, Anio = anio, Estado = EstadoLibro.Abierto, AperturaEn = DateTimeOffset.UtcNow, AperturaPorId = Auditora,
            AperturaDocumentoId = apertura.Id,
        };
        db.LibrosActas.Add(l);
        return l;
    }

    private static void Firmar(SgdiDbContext db, Guid documentoId) => db.FirmasCertificadas.Add(new FirmaCertificada
    {
        DocumentoId = documentoId, VersionFirmada = 1, VersionResultado = 2, FirmanteId = Auditora, Calidad = "Auditoría", NombreCertificado = "Auditora",
        Identificacion = "112340150", SerieCertificado = "1", EmisorCertificado = "CA", Nivel = "PAdES-BASELINE-LTA", Indicacion = "TOTAL_PASSED",
    });

    private static SesionOrgano ActaFirmada(SgdiDbContext db, DateOnly fecha, EstadoActaSesion estado = EstadoActaSesion.Firmada)
    {
        var acta = new Documento { Codigo = $"ACT-{fecha:yyyyMMdd}", Titulo = $"Acta del {fecha:dd/MM/yyyy}", TipoDocumental = "ACT" };
        db.Documentos.Add(acta);
        db.Versiones.Add(new VersionDocumento
        {
            DocumentoId = acta.Id, Numero = 1, NombreArchivo = "acta.pdf", TipoContenido = "application/pdf", HuellaSha256 = new string('a', 64), Proveedor = "Local",
            Ubicacion = "x", DekEnvuelta = "x", KekId = "x",
        });
        var s = new SesionOrgano
        {
            OrganoId = Organo, Numero = $"JD-{fecha:MMdd}", Fecha = fecha, Estado = EstadoSesionOrgano.Finalizada, EstadoActa = estado, ActaDocumentoId = acta.Id,
        };
        db.SesionesOrgano.Add(s);
        return s;
    }

    [Fact]
    public async Task Sin_firmar_la_razon_de_apertura_el_tomo_no_recibe_actas()
    {
        using var db = Db();
        Libro(db, 2027);
        var s = ActaFirmada(db, new DateOnly(2027, 1, 12));
        await db.SaveChangesAsync();
        var motivo = await Servicio(db).AsentarAsync(s, Auditora, default);
        Assert.Contains("razón de apertura", motivo);
        Assert.Equal(EstadoActaSesion.Firmada, s.EstadoActa);
        Assert.Empty(db.AsientosLibro);
    }

    [Fact]
    public async Task Al_firmar_la_razon_se_asientan_en_orden_las_actas_que_esperaban()
    {
        using var db = Db();
        var l = Libro(db, 2027);
        var segunda = ActaFirmada(db, new DateOnly(2027, 2, 9));
        var primera = ActaFirmada(db, new DateOnly(2027, 1, 12));
        await db.SaveChangesAsync();
        var servicio = Servicio(db);
        Assert.Equal(0, await servicio.AsentarPendientesAsync(Organo, Auditora, default));
        Firmar(db, l.AperturaDocumentoId!.Value);
        await db.SaveChangesAsync();
        Assert.True(await servicio.AperturaFirmadaAsync(l, default));
        Assert.Equal(2, await servicio.AsentarPendientesAsync(Organo, Auditora, default));
        Assert.Equal((1, 2), (primera.Asiento!.Value, segunda.Asiento!.Value));
        Assert.All([primera, segunda], x => Assert.Equal(EstadoActaSesion.Asentada, x.EstadoActa));
    }

    [Fact]
    public async Task Un_acta_no_entra_en_el_tomo_de_un_anio_anterior_al_de_su_sesion()
    {
        using var db = Db();
        var l = Libro(db, 2026);
        Firmar(db, l.AperturaDocumentoId!.Value);
        var diciembre = ActaFirmada(db, new DateOnly(2026, 12, 15));
        var enero = ActaFirmada(db, new DateOnly(2027, 1, 12));
        await db.SaveChangesAsync();
        var servicio = Servicio(db);
        // El acta de diciembre (aprobada en enero) sí entra en el tomo del 2026; la de enero espera el tomo del 2027.
        Assert.Null(await servicio.AsentarAsync(diciembre, Auditora, default));
        var motivo = await servicio.AsentarAsync(enero, Auditora, default);
        Assert.Contains("2027", motivo);
        Assert.Equal(EstadoActaSesion.Firmada, enero.EstadoActa);
        Assert.Single(db.AsientosLibro);
    }

    [Fact]
    public async Task Cuenta_las_actas_del_anio_del_tomo_que_aun_no_se_asientan()
    {
        using var db = Db();
        var l = Libro(db, 2026);
        ActaFirmada(db, new DateOnly(2026, 11, 3), EstadoActaSesion.EnRedaccion);
        ActaFirmada(db, new DateOnly(2026, 12, 15), EstadoActaSesion.Aprobada);
        ActaFirmada(db, new DateOnly(2026, 10, 6), EstadoActaSesion.Asentada);
        ActaFirmada(db, new DateOnly(2027, 1, 12), EstadoActaSesion.EnRedaccion);
        await db.SaveChangesAsync();
        Assert.Equal(2, await Servicio(db).PendientesDelAnioAsync(l, default));
    }

    [Fact]
    public void El_identificador_del_indice_distingue_parcial_definitivo_y_repuesto()
    {
        var emitido = new DateTimeOffset(2027, 1, 20, 15, 30, 0, TimeSpan.Zero);
        var l = new LibroActas { Tomo = 38, Anio = 2026, Estado = EstadoLibro.Abierto };
        Assert.Equal("IDX-JD-2026-T038-P202701200930", DocumentosActas.IdentificadorIndice("jd", l, emitido));
        l.Estado = EstadoLibro.Cerrado;
        Assert.Equal("IDX-JD-2026-T038", DocumentosActas.IdentificadorIndice("JD", l, emitido));
        Assert.Equal("IDX-JD-2026-T038-R202701200930", DocumentosActas.IdentificadorIndice("JD", l, emitido, repuesto: true));
    }

    [Fact]
    public async Task La_verificacion_del_tomo_guarda_su_resultado_y_cuenta_las_actas_sin_sello()
    {
        using var db = Db();
        var l = Libro(db, 2027);
        Firmar(db, l.AperturaDocumentoId!.Value);
        var a = ActaFirmada(db, new DateOnly(2027, 1, 12));
        var b = ActaFirmada(db, new DateOnly(2027, 2, 9));
        await db.SaveChangesAsync();
        var servicio = Servicio(db);
        Assert.Equal(2, await servicio.AsentarPendientesAsync(Organo, Auditora, default));
        db.SellosArchivo.Add(new SelloArchivo { DocumentoId = a.ActaDocumentoId!.Value, VersionNumero = 1, SelloVence = new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero) });
        await db.SaveChangesAsync();
        // Sin almacenamiento las actas no se pueden leer: quedan «sin leer», no «alteradas».
        var r = await servicio.VerificarLibroAsync(l, default);
        Assert.Equal((0, 2, 1), (r.Alteradas, r.SinLeer, r.SinSello));
        Assert.Equal(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero), r.Asientos.Single(x => x.Numero == a.Asiento).SelloVence);
        Assert.Null(r.IndiceIntegro);
        var guardado = await db.LibrosActas.AsNoTracking().SingleAsync();
        Assert.NotNull(guardado.VerificadoEn);
        Assert.Equal((0, 2), (guardado.VerificacionAlteradas, guardado.VerificacionSinLeer));
        // Un asiento anulado no cuenta como problema.
        (await db.AsientosLibro.SingleAsync(x => x.Numero == b.Asiento)).Anulado = true;
        await db.SaveChangesAsync();
        Assert.Equal(1, (await servicio.VerificarLibroAsync(l, default)).SinLeer);
    }
}
