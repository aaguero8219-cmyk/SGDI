using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Pruebas;

/// <summary>Cada persona firma digitalmente un documento una sola vez (agente, firma remota o RÚBRICA).</summary>
public sealed class PruebasFirmasPrevias
{
    private static SgdiDbContext Db() => new(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static SolicitudFirmaRubrica Rubrica(Guid doc, Guid usuario, string cedula, EstadoFirmaRubrica estado) => new()
    {
        DocumentoId = doc, VersionNumero = 1, UsuarioId = usuario, Identificacion = cedula, ReferenciaExterna = "sgdi-x", Calidad = "Firma", Estado = estado,
    };

    private static FirmaCertificada Certificada(Guid doc, Guid usuario, string cedula) => new()
    {
        DocumentoId = doc, VersionFirmada = 1, VersionResultado = 2, FirmanteId = usuario, Calidad = "Firma", NombreCertificado = "X", Identificacion = cedula,
        SerieCertificado = "1", EmisorCertificado = "CA", Nivel = "PAdES-BASELINE-LTA", Indicacion = "TOTAL_PASSED",
    };

    [Fact]
    public async Task Sin_firmas_previas_puede_firmar()
    {
        using var db = Db();
        Assert.False(await FirmasPrevias.YaFirmoAsync(db, Guid.NewGuid(), Guid.NewGuid(), "112340150", default));
    }

    [Fact]
    public async Task Un_tramite_de_RUBRICA_completado_impide_firmar_otra_vez_aunque_no_haya_firma_certificada()
    {
        using var db = Db();
        var (doc, yo) = (Guid.NewGuid(), Guid.NewGuid());
        db.FirmasRubrica.Add(Rubrica(doc, yo, "112340150", EstadoFirmaRubrica.Completada));
        await db.SaveChangesAsync();
        Assert.True(await FirmasPrevias.YaFirmoAsync(db, doc, yo, "112340150", default));
        Assert.False(await FirmasPrevias.YaFirmoAsync(db, Guid.NewGuid(), yo, "112340150", default));
    }

    [Theory]
    [InlineData(EstadoFirmaRubrica.Pendiente)]
    [InlineData(EstadoFirmaRubrica.Cancelada)]
    [InlineData(EstadoFirmaRubrica.Error)]
    public async Task Un_tramite_sin_completar_no_cuenta_como_firma(EstadoFirmaRubrica estado)
    {
        using var db = Db();
        var (doc, yo) = (Guid.NewGuid(), Guid.NewGuid());
        db.FirmasRubrica.Add(Rubrica(doc, yo, "112340150", estado));
        await db.SaveChangesAsync();
        Assert.False(await FirmasPrevias.YaFirmoAsync(db, doc, yo, "112340150", default));
    }

    [Fact]
    public async Task La_firma_certificada_cuenta_por_cuenta_o_por_cedula_y_no_bloquea_a_otra_persona()
    {
        using var db = Db();
        var (doc, yo) = (Guid.NewGuid(), Guid.NewGuid());
        db.FirmasCertificadas.Add(Certificada(doc, yo, "112340150"));
        await db.SaveChangesAsync();
        Assert.True(await FirmasPrevias.YaFirmoAsync(db, doc, yo, null, default));
        Assert.True(await FirmasPrevias.YaFirmoAsync(db, doc, Guid.NewGuid(), "112340150", default));
        Assert.False(await FirmasPrevias.YaFirmoAsync(db, doc, Guid.NewGuid(), "205550777", default));
    }
}
