using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Pruebas;

/// <summary>
/// Permisos de lectura para entes externos: la persona del ente ve solo los expedientes de su organización que custodia el área que
/// otorgó el permiso, todos o los elegidos, nunca restringidos ni confidenciales, y solo dentro de la vigencia.
/// </summary>
public class PruebasPermisosEntes
{
    private static readonly Guid Ente = Guid.NewGuid(), OtroEnte = Guid.NewGuid(), Area = Guid.NewGuid(), OtraArea = Guid.NewGuid();

    private static SgdiDbContext Db() => new(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static Expediente Exp(string codigo, Guid? ente, Guid area, string nivel = NivelesAcceso.Interno)
        => new() { Codigo = codigo, Titulo = codigo, EnteExternoId = ente, UnidadId = area, NivelAcceso = nivel };

    private static async Task<SgdiDbContext> ConExpedientesAsync()
    {
        var db = Db();
        db.Expedientes.AddRange(
            Exp("EXP-1", Ente, Area), Exp("EXP-2", Ente, Area, NivelesAcceso.Publico),
            Exp("EXP-3", Ente, Area, NivelesAcceso.Confidencial), Exp("EXP-4", Ente, Area, NivelesAcceso.Restringido),
            Exp("EXP-5", Ente, OtraArea), Exp("EXP-6", OtroEnte, Area), Exp("EXP-7", null, Area));
        await db.SaveChangesAsync();
        return db;
    }

    private static PermisoEnteExterno Permiso(bool todos, params Guid[] elegidos) => new()
    {
        Codigo = "PEE-1", Cargo = "Alcaldesa", Motivo = "Convenio de cooperación", EnteExternoId = Ente, UnidadId = Area, TodosLosExpedientes = todos,
        Desde = new DateOnly(2027, 1, 1), Hasta = new DateOnly(2027, 6, 30),
        Expedientes = elegidos.Select(e => new PermisoEnteExpediente { ExpedienteId = e }).ToList(),
    };

    [Fact]
    public async Task Con_todos_ve_los_del_ente_en_el_area_sin_confidenciales_ni_restringidos()
    {
        await using var db = await ConExpedientesAsync();
        var codigos = await PermisosEntesApi.ExpedientesDe(db, Permiso(todos: true)).Select(e => e.Codigo).OrderBy(c => c).ToListAsync();
        Assert.Equal(["EXP-1", "EXP-2"], codigos);
    }

    [Fact]
    public async Task Con_eleccion_ve_solo_los_elegidos_y_nunca_los_de_otro_ente()
    {
        await using var db = await ConExpedientesAsync();
        var ids = await db.Expedientes.Where(e => e.Codigo == "EXP-2" || e.Codigo == "EXP-6" || e.Codigo == "EXP-3").Select(e => e.Id).ToArrayAsync();
        var codigos = await PermisosEntesApi.ExpedientesDe(db, Permiso(false, ids)).Select(e => e.Codigo).ToListAsync();
        Assert.Equal(["EXP-2"], codigos);
    }

    [Theory]
    [InlineData(2026, 12, 31, "Programado", false)]
    [InlineData(2027, 1, 1, "Vigente", true)]
    [InlineData(2027, 6, 30, "Vigente", true)]
    [InlineData(2027, 7, 1, "Vencido", false)]
    public void La_vigencia_incluye_ambos_dias(int a, int m, int d, string estado, bool vigente)
    {
        var p = Permiso(true);
        var hoy = new DateOnly(a, m, d);
        Assert.Equal(estado, p.EstadoEn(hoy));
        Assert.Equal(vigente, p.Vigente(hoy));
    }

    [Fact]
    public void Revocado_deja_de_valer_aunque_este_en_fecha()
    {
        var p = Permiso(true);
        p.RevocadoEn = DateTimeOffset.UtcNow;
        Assert.False(p.Vigente(new DateOnly(2027, 3, 1)));
        Assert.Equal("Revocado", p.EstadoEn(new DateOnly(2027, 3, 1)));
    }
}
