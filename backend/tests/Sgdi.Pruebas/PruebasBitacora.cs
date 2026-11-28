using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Comun;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Pruebas;

public sealed class PruebasBitacora
{
    private static (ServiceProvider sp, FakeTimeProvider reloj) Crear()
    {
        var reloj = new FakeTimeProvider(new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero));
        var s = new ServiceCollection();
        var nombre = Guid.NewGuid().ToString();
        s.AddSingleton<TimeProvider>(reloj);
        s.AddSingleton<IContextoUsuario>(ContextoSistema.Instancia);
        s.AddScoped<InterceptorAuditoria>();
        s.AddDbContext<SgdiDbContext>((sp, o) => o.UseInMemoryDatabase(nombre).AddInterceptors(sp.GetRequiredService<InterceptorAuditoria>()));
        return (s.BuildServiceProvider(), reloj);
    }

    private static async Task AgregarAsync(ServiceProvider sp, FakeTimeProvider reloj, int cantidad)
    {
        using var alcance = sp.CreateScope();
        var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
        for (var i = 0; i < cantidad; i++)
            db.Bitacora.Add(new EventoBitacora { Fecha = reloj.GetUtcNow(), Categoria = "prueba", Accion = $"evento.{i}", Detalle = $"{{\"n\":{i},\"b\":\"x\"}}" });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task La_cadena_sellada_es_integra()
    {
        var (sp, reloj) = Crear();
        await AgregarAsync(sp, reloj, 25);
        reloj.Advance(TimeSpan.FromSeconds(5));
        var sellados = await SelladorBitacora.SellarAsync(sp.GetRequiredService<IServiceScopeFactory>(), reloj, default);
        Assert.Equal(25, sellados);

        using var alcance = sp.CreateScope();
        var r = await VerificadorBitacora.VerificarAsync(alcance.ServiceProvider.GetRequiredService<SgdiDbContext>(), reloj, default);
        Assert.True(r.Integra);
        Assert.Equal(25, r.EventosVerificados);
    }

    [Fact]
    public async Task Los_eventos_recientes_esperan_antes_de_sellarse()
    {
        var (sp, reloj) = Crear();
        await AgregarAsync(sp, reloj, 3);
        Assert.Equal(0, await SelladorBitacora.SellarAsync(sp.GetRequiredService<IServiceScopeFactory>(), reloj, default));
    }

    [Fact]
    public async Task Alterar_un_evento_sellado_rompe_la_cadena()
    {
        var (sp, reloj) = Crear();
        await AgregarAsync(sp, reloj, 10);
        reloj.Advance(TimeSpan.FromSeconds(5));
        await SelladorBitacora.SellarAsync(sp.GetRequiredService<IServiceScopeFactory>(), reloj, default);

        using var alcance = sp.CreateScope();
        var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
        var e = await db.Bitacora.FirstAsync(x => x.Secuencia == 4);
        e.Descripcion = "manipulado";
        await db.SaveChangesAsync();

        var r = await VerificadorBitacora.VerificarAsync(db, reloj, default);
        Assert.False(r.Integra);
        Assert.Equal(4, r.PrimeraSecuenciaRota);
    }

    [Fact]
    public async Task Borrar_un_evento_sellado_rompe_la_cadena()
    {
        var (sp, reloj) = Crear();
        await AgregarAsync(sp, reloj, 10);
        reloj.Advance(TimeSpan.FromSeconds(5));
        await SelladorBitacora.SellarAsync(sp.GetRequiredService<IServiceScopeFactory>(), reloj, default);

        using var alcance = sp.CreateScope();
        var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
        db.Bitacora.Remove(await db.Bitacora.FirstAsync(x => x.Secuencia == 7));
        await db.SaveChangesAsync();

        var r = await VerificadorBitacora.VerificarAsync(db, reloj, default);
        Assert.False(r.Integra);
        Assert.Equal(7, r.PrimeraSecuenciaRota);
    }

    [Fact]
    public void La_huella_no_depende_del_orden_de_las_claves_json()
    {
        var a = new EventoBitacora { Id = 1, Fecha = DateTimeOffset.UnixEpoch, Categoria = "c", Accion = "a", Detalle = "{\"x\":1,\"y\":\"z\"}" };
        var b = new EventoBitacora { Id = 1, Fecha = DateTimeOffset.UnixEpoch, Categoria = "c", Accion = "a", Detalle = "{ \"y\": \"z\", \"x\": 1 }" };
        Assert.Equal(CadenaBitacora.Huella(a, 1, CadenaBitacora.Genesis), CadenaBitacora.Huella(b, 1, CadenaBitacora.Genesis));
    }

    [Fact]
    public async Task El_interceptor_registra_cambios_y_enmascara_lo_sensible()
    {
        var (sp, _) = Crear();
        using var alcance = sp.CreateScope();
        var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
        var u = new Dominio.Seguridad.Usuario { NombreUsuario = "ana", NombreCompleto = "Ana", Correo = "ana@x.local", HashContrasena = "SECRETO" };
        db.Usuarios.Add(u);
        await db.SaveChangesAsync();
        u.NombreCompleto = "Ana Mora";
        await db.SaveChangesAsync();

        var eventos = await db.Bitacora.Where(e => e.EntidadTipo == "Usuario").OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(["usuario.crear", "usuario.modificar"], eventos.Select(e => e.Accion));
        Assert.DoesNotContain("SECRETO", eventos[0].Despues);
        Assert.Contains("Ana Mora", eventos[1].Despues);
        Assert.Contains("\"NombreCompleto\":\"Ana\"", eventos[1].Antes);
    }
}
