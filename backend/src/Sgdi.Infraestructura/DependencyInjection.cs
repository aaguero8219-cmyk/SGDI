using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Infraestructura;

public static class DependencyInjection
{
    public static IServiceCollection AgregarInfraestructura(this IServiceCollection s, IConfiguration config)
    {
        s.AddSingleton(TimeProvider.System);
        s.AddMemoryCache();
        s.AddScoped<InterceptorAuditoria>();

        var proveedor = config["Datos:Proveedor"] ?? "PostgreSql";
        s.AddDbContext<SgdiDbContext>((sp, o) =>
        {
            if (proveedor.Equals("Memoria", StringComparison.OrdinalIgnoreCase))
                o.UseInMemoryDatabase(config["Datos:NombreMemoria"] ?? "sgdi");
            else
                o.UseNpgsql(config.GetConnectionString("Sgdi") ?? throw new InvalidOperationException("Falta ConnectionStrings:Sgdi."),
                        npg => npg.EnableRetryOnFailure(3).MigrationsHistoryTable("__historial_migraciones"))
                    .UseSnakeCaseNamingConvention();
            o.AddInterceptors(sp.GetRequiredService<InterceptorAuditoria>());
        });

        s.AddDataProtection().SetApplicationName("Sgdi").PersistKeysToDbContext<SgdiDbContext>();

        s.AddSingleton<IServicioParametros, ServicioParametros>();
        s.AddSingleton<ServicioPermisos>();
        s.AddScoped<ServicioContrasenas>();
        s.AddScoped<ServicioMfa>();
        s.AddScoped<IRegistroBitacora, RegistroBitacora>();
        s.AddScoped<Semilla>();
        s.AddHostedService<SelladorBitacora>();
        return s;
    }
}
