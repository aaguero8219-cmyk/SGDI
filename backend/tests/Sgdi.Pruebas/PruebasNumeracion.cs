using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;

namespace Sgdi.Pruebas;

public sealed class PruebasNumeracion
{
    private static (SgdiDbContext Db, ServicioNumeracion Numeracion, FakeTimeProvider Reloj) Crear()
    {
        var db = new SgdiDbContext(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var reloj = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        var consecutivos = new ServicioConsecutivos(db, null!, reloj);
        return (db, new ServicioNumeracion(db, consecutivos, reloj), reloj);
    }

    [Fact]
    public async Task Cada_unidad_lleva_su_contador_por_tipo_y_el_numero_termina_con_el_anio()
    {
        var (db, n, _) = Crear();
        var ti = new Unidad { Codigo = "DTI", Nombre = "Tecnologías" };
        var fin = new Unidad { Codigo = "FIN", Nombre = "Finanzas" };
        db.Unidades.AddRange(ti, fin);
        await db.SaveChangesAsync();

        Assert.Equal("DTI-OFI-0001-2026", await n.SiguienteAsync("OFI", ti.Id, default));
        Assert.Equal("DTI-OFI-0002-2026", await n.SiguienteAsync("OFI", ti.Id, default));
        Assert.Equal("FIN-OFI-0001-2026", await n.SiguienteAsync("OFI", fin.Id, default));
        Assert.Equal("DTI-MEM-0001-2026", await n.SiguienteAsync("MEM", ti.Id, default));
    }

    [Fact]
    public async Task El_contador_vuelve_a_uno_al_cambiar_el_anio()
    {
        var (db, n, reloj) = Crear();
        var ti = new Unidad { Codigo = "DTI", Nombre = "Tecnologías" };
        db.Unidades.Add(ti);
        await db.SaveChangesAsync();
        await n.SiguienteAsync("OFI", ti.Id, default);
        await n.SiguienteAsync("OFI", ti.Id, default);
        reloj.SetUtcNow(new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero));
        Assert.Equal("DTI-OFI-0001-2027", await n.SiguienteAsync("OFI", ti.Id, default));
    }

    [Fact]
    public async Task El_tipo_y_la_unidad_parametrizan_identificador_formato_y_digitos()
    {
        var (db, n, _) = Crear();
        var ti = new Unidad { Codigo = "DTI", Nombre = "Tecnologías" };
        var fin = new Unidad { Codigo = "FIN", Nombre = "Finanzas" };
        db.Unidades.AddRange(ti, fin);
        db.Numeraciones.Add(new NumeracionDocumental { TipoDocumental = "OFI", Identificador = "OF", Formato = "{unidad}/{tipo}-{numero}-{anio}", Digitos = 3 });
        db.Numeraciones.Add(new NumeracionDocumental { TipoDocumental = "OFI", UnidadId = fin.Id, Identificador = "DF-OFI" });
        db.Numeraciones.Add(new NumeracionDocumental { TipoDocumental = "MEM", Formato = "{id}-{numero}-{anio}", Activa = false });
        await db.SaveChangesAsync();

        Assert.Equal("DTI/OF-001-2026", await n.SiguienteAsync("OFI", ti.Id, default));
        var regla = await n.ReglaAsync("OFI", fin.Id, default);
        Assert.Equal("DF-OFI", regla.Identificador);
        Assert.True(regla.IdentificadorPropio);
        Assert.Null(await n.SiguienteAsync("MEM", ti.Id, default));
    }

    [Fact]
    public async Task Si_el_numero_ya_existe_sigue_con_el_proximo_libre()
    {
        var (db, n, _) = Crear();
        var ti = new Unidad { Codigo = "DTI", Nombre = "Tecnologías" };
        db.Unidades.Add(ti);
        db.Documentos.Add(new Documento { Codigo = "DOC-1", Titulo = "Ya numerado", TipoDocumental = "OFI", NivelAcceso = "PUB", NumeroOficial = "DTI-OFI-0001-2026" });
        await db.SaveChangesAsync();
        Assert.Equal("DTI-OFI-0002-2026", await n.SiguienteAsync("OFI", ti.Id, default));
        Assert.Equal("DTI-OFI-0003-2026", await n.ProximoAsync("OFI", ti.Id, default));
    }

    [Theory]
    [InlineData("{id}-{numero}-{anio}", null)]
    [InlineData("{unidad}-{tipo}-{numero}/{anio}", null)]
    [InlineData("{id}-{anio}-{numero}", "El formato debe terminar con el año: {anio}.")]
    [InlineData("{id}-{anio}", "El formato debe incluir {numero}.")]
    [InlineData("{id}-{numero}-{otro}-{anio}", "Variable desconocida: {otro}. Use {id}, {unidad}, {tipo}, {numero} y {anio}.")]
    public void El_formato_se_valida(string formato, string? error)
        => Assert.Equal(error, ServicioNumeracion.ValidarFormato(formato));

    [Fact]
    public async Task Los_destinatarios_se_resuelven_a_personas_con_su_unidad_y_a_entes_externos()
    {
        var (db, _, _) = Crear();
        var ti = new Unidad { Codigo = "DTI", Nombre = "Tecnologías" };
        db.Unidades.Add(ti);
        var ana = new Usuario { NombreUsuario = "ana", NombreCompleto = "Ana Rojas", Correo = "ana@x.cr", Cargo = "Jefa", UnidadId = ti.Id };
        db.Usuarios.Add(ana);
        db.EntesExternos.Add(new EnteExterno { Nombre = "Ministerio de Hacienda", Contacto = "Luis Mora", Cargo = "Director", Correo = "luis@hacienda.go.cr" });
        await db.SaveChangesAsync();

        var r = await Destinatarios.ResolverAsync(db, "Ana Rojas, Jefa, Tecnologías; Luis Mora, Director, Ministerio de Hacienda; Alguien sin registro", default);

        Assert.Equal(3, r.Count);
        Assert.Equal(("interno", ana.Id, ti.Id), (r[0].Tipo, r[0].UsuarioId, r[0].UnidadId));
        Assert.Equal(("externo", "luis@hacienda.go.cr"), (r[1].Tipo, r[1].Correo));
        Assert.Equal("libre", r[2].Tipo);
    }
}
