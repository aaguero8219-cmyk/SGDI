using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Pruebas;

/// <summary>
/// Todo documento lleva tipo documental, unidad productora, al menos una unidad destino y la indicación de si es
/// correspondencia; si lo es, también el «De» y el «Para».
/// </summary>
public class PruebasDatosObligatoriosDocumento
{
    private static readonly Guid Area = Guid.NewGuid();
    private static readonly Guid Unidad = Guid.NewGuid();

    private static Documento Doc(bool? correspondencia = false, string? de = null, string? para = null, params Guid[] destinos) => new()
    {
        Codigo = "DOC-1", Titulo = "Prueba", TipoDocumental = "OFI", AreaProductoraId = Area, UnidadId = Unidad,
        EsCorrespondencia = correspondencia, Remitente = de, Destinatario = para, UnidadesDestino = [.. destinos],
    };

    [Fact]
    public void Un_documento_interno_con_destino_esta_completo()
    {
        Assert.Empty(ReglasDocumento.Faltantes(Doc(false, null, null, Unidad)));
    }

    [Fact]
    public void La_correspondencia_exige_el_de_y_el_para()
    {
        Assert.Equal([ReglasDocumento.De, ReglasDocumento.Para], ReglasDocumento.Faltantes(Doc(true, null, " ", Unidad)));
        Assert.Empty(ReglasDocumento.Faltantes(Doc(true, "Ana Rojas, Jefa, TI", "Ente externo S.A.", Unidad)));
    }

    [Fact]
    public void Faltan_el_destino_el_productor_y_la_indicacion_de_correspondencia()
    {
        var d = Doc(null);
        d.AreaProductoraId = null;
        Assert.Equal([ReglasDocumento.UnidadProductora, ReglasDocumento.UnidadDestino, ReglasDocumento.Correspondencia], ReglasDocumento.Faltantes(d));
        // El proceso productor también cuenta como productor.
        d.ProcesoProductorId = Guid.NewGuid();
        Assert.DoesNotContain(ReglasDocumento.UnidadProductora, ReglasDocumento.Faltantes(d));
    }

    [Fact]
    public void Al_crearse_por_una_via_automatica_toma_su_unidad_y_no_es_correspondencia()
    {
        var d = Doc(null);
        ReglasDocumento.CompletarAlCrear(d);
        ReglasDocumento.Recalcular(d);
        Assert.Equal([Unidad], d.UnidadesDestino);
        Assert.False(d.EsCorrespondencia);
        Assert.True(d.DatosCompletos);
        // Lo que se indicó se respeta.
        var otra = Guid.NewGuid();
        var c = Doc(true, "De", "Para", otra);
        ReglasDocumento.CompletarAlCrear(c);
        Assert.Equal([otra], c.UnidadesDestino);
        Assert.True(c.EsCorrespondencia);
    }

    [Fact]
    public async Task La_pantalla_exige_indicar_correspondencia_y_destino()
    {
        await using var db = Contexto();
        var e = await Errores(db, null, null, null, [], estricto: true);
        Assert.Contains("esCorrespondencia", e);
        Assert.Contains("unidadesDestino", e);
        e = await Errores(db, true, null, null, [Unidad], estricto: true);
        Assert.Equal(["destinatario", "remitente"], e.OrderBy(x => x));
        Assert.Empty(await Errores(db, true, "De", "Para", [Unidad], estricto: true));
    }

    [Fact]
    public async Task La_via_automatica_acepta_sin_destino_pero_no_correspondencia_sin_de_y_para()
    {
        await using var db = Contexto();
        Assert.Empty(await Errores(db, null, null, null, [], estricto: false));
        Assert.Contains("remitente", await Errores(db, true, null, "Para", [], estricto: false));
    }

    [Fact]
    public async Task Una_unidad_destino_inactiva_solo_se_acepta_si_ya_la_tenia()
    {
        await using var db = Contexto();
        var inactiva = new Unidad { Codigo = "OLD", Nombre = "Unidad cerrada", Activa = false };
        db.Unidades.Add(inactiva);
        await db.SaveChangesAsync();
        Assert.Contains("unidadesDestino", await Errores(db, false, null, null, [inactiva.Id], estricto: true));
        Assert.Contains("unidadesDestino", await Errores(db, false, null, null, [Guid.NewGuid()], estricto: true));
        var r = await Documentos.ValidarDestinoYCorrespondenciaAsync(db, false, null, null, [inactiva.Id], true, default, [inactiva.Id]);
        Assert.Null(r);
    }

    private static async Task<IReadOnlyCollection<string>> Errores(SgdiDbContext db, bool? corr, string? de, string? para, Guid[] destinos, bool estricto)
    {
        var r = await Documentos.ValidarDestinoYCorrespondenciaAsync(db, corr, de, para, destinos, estricto, default);
        return r switch
        {
            Microsoft.AspNetCore.Http.HttpResults.ValidationProblem v => [.. v.ProblemDetails.Errors.Keys],
            Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult { ProblemDetails: HttpValidationProblemDetails h } => [.. h.Errors.Keys],
            null => [],
            _ => throw new InvalidOperationException($"Respuesta inesperada: {r.GetType().Name}"),
        };
    }

    private static SgdiDbContext Contexto()
    {
        var db = new SgdiDbContext(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Unidades.Add(new Unidad { Id = Unidad, Codigo = "FIN", Nombre = "Finanzas" });
        db.SaveChanges();
        return db;
    }
}
