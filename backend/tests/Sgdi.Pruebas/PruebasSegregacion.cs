using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Firmas;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Pruebas;

public sealed class PruebasSegregacion
{
    [Fact]
    public void Ningun_rol_del_catalogo_reune_funciones_incompatibles()
    {
        foreach (var d in RolesSistema.Catalogo.Where(d => d.Codigo != RolesSistema.AccesoEmergencia))
            Assert.True(Segregacion.Conflictos(RolesSistema.PermisosDe(d)).Count == 0,
                $"{d.Codigo}: {string.Join(", ", Segregacion.Conflictos(RolesSistema.PermisosDe(d)).Select(c => c.Regla.Codigo))}");
    }

    [Fact]
    public void Los_permisos_del_catalogo_existen_y_solo_el_acceso_de_emergencia_tiene_todo()
    {
        var todos = Permisos.Todos.Select(p => p.Codigo).ToHashSet();
        foreach (var d in RolesSistema.Catalogo)
        {
            Assert.All(RolesSistema.PermisosDe(d), p => Assert.Contains(p, todos));
            Assert.Equal(d.Codigo == RolesSistema.AccesoEmergencia, RolesSistema.PermisosDe(d).ToHashSet().SetEquals(todos));
        }
        // El administrador funcional configura, pero no gestiona cuentas, no fiscaliza la bitácora ni ve contenido sensible.
        var admin = RolesSistema.PermisosDe(RolesSistema.Buscar(RolesSistema.Administrador)!).ToHashSet();
        Assert.DoesNotContain(Permisos.UsuariosGestionar, admin);
        Assert.DoesNotContain(Permisos.BitacoraExportar, admin);
        Assert.DoesNotContain(Permisos.DocumentosRestringidos, admin);
    }

    [Fact]
    public void Detecta_proponer_y_aprobar_la_disposicion_como_critico()
    {
        var c = Assert.Single(Segregacion.Conflictos([Permisos.DisposicionGestionar, Permisos.DisposicionAprobar, Permisos.DocumentosVer]));
        Assert.Equal("SOD-01", c.Regla.Codigo);
        Assert.True(c.Regla.Critica);
        Assert.Empty(Segregacion.Conflictos([Permisos.DisposicionGestionar, Permisos.DocumentosVer]));
    }

    [Fact]
    public async Task La_migracion_conserva_los_accesos_sin_las_funciones_que_se_separan()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Datos:Proveedor"] = "Memoria",
            ["Datos:NombreMemoria"] = Guid.NewGuid().ToString(),
            ["Almacenamiento:Claves:Activa"] = "k",
            ["Almacenamiento:Claves:Lista:k"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            ["Firma:Claves:Activa"] = "f1",
            ["Firma:Claves:Lista:f1"] = SelloEcdsaConfigurado.NuevaClave(),
        }).Build();
        var s = new ServiceCollection();
        s.AddLogging();
        s.AddSingleton<IConfiguration>(config);
        s.AgregarInfraestructura(config);
        s.AddSingleton<IContextoUsuario>(ContextoSistema.Instancia);
        await using var sp = s.BuildServiceProvider();

        Guid persona;
        await using (var a = sp.CreateAsyncScope())
        {
            var db = a.ServiceProvider.GetRequiredService<SgdiDbContext>();
            await db.Database.EnsureCreatedAsync();
            await a.ServiceProvider.GetRequiredService<Semilla>().EjecutarAsync();
            // Simula una base del modelo anterior: sin acceso de emergencia y con el administrador con todos los permisos.
            db.Roles.Remove(await db.Roles.SingleAsync(r => r.Codigo == RolesSistema.AccesoEmergencia));
            var admin = await db.Roles.Include(r => r.Permisos).SingleAsync(r => r.Codigo == RolesSistema.Administrador);
            foreach (var p in Permisos.Todos.Where(p => admin.Permisos.All(x => x.PermisoCodigo != p.Codigo)))
                admin.Permisos.Add(new RolPermiso { RolId = admin.Id, PermisoCodigo = p.Codigo });
            var u = new Usuario { NombreUsuario = "antigua.admin", NombreCompleto = "Antigua Admin", Correo = "antigua@empresa.local" };
            u.Roles.Add(new UsuarioRol { UsuarioId = u.Id, RolId = admin.Id, AsignadoEn = DateTimeOffset.UtcNow });
            db.Usuarios.Add(u);
            await db.SaveChangesAsync();
            persona = u.Id;
        }

        await using (var a = sp.CreateAsyncScope())
        {
            var db = a.ServiceProvider.GetRequiredService<SgdiDbContext>();
            await a.ServiceProvider.GetRequiredService<Semilla>().EjecutarAsync();
            Assert.True(await db.Roles.AnyAsync(r => r.Codigo == RolesSistema.AccesoEmergencia));
            var asignaciones = await db.UsuariosRoles.Include(ur => ur.Rol!).ThenInclude(r => r.Permisos).Where(ur => ur.UsuarioId == persona).ToListAsync();
            var permisos = asignaciones.SelectMany(ur => ur.Rol!.Permisos.Select(p => p.PermisoCodigo)).ToHashSet();
            // Conserva lo que hacía (salvo las funciones separadas a propósito) y los roles agregados quedan justificados.
            Assert.Contains(Permisos.UsuariosGestionar, permisos);
            Assert.Contains(Permisos.ParametrosGestionar, permisos);
            Assert.Contains(Permisos.DocumentosVer, permisos);
            Assert.DoesNotContain(Permisos.DisposicionAprobar, permisos);
            Assert.DoesNotContain(Permisos.BitacoraExportar, permisos);
            Assert.DoesNotContain(asignaciones, ur => ur.Rol!.Codigo == RolesSistema.AccesoEmergencia);
            Assert.All(asignaciones.Where(ur => ur.Rol!.Codigo != RolesSistema.Administrador), ur => Assert.Equal(Semilla.JustificacionMigracion, ur.Justificacion));
            Assert.DoesNotContain(Segregacion.Conflictos(permisos), c => c.Regla.Critica);

            // Idempotente: una segunda ejecución no agrega nada.
            var cantidad = asignaciones.Count;
            await a.ServiceProvider.GetRequiredService<Semilla>().EjecutarAsync();
            Assert.Equal(cantidad, await db.UsuariosRoles.CountAsync(ur => ur.UsuarioId == persona));
        }
    }
}
