using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Busqueda;
using Sgdi.Infraestructura.Firmas;
using Sgdi.Infraestructura.Documentos;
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

        // Almacenamiento cifrado: proveedores, claves maestras y servicios de documentos.
        s.AddHttpClient("graph");
        s.AddSingleton<KekConfigurada>();
        s.AddSingleton<IProveedorKek>(sp => sp.GetRequiredService<KekConfigurada>());
        s.AddSingleton<CifradoEnvolvente>();
        s.AddSingleton<IProveedorAlmacenamiento, ProveedorSistemaArchivos>();
        s.AddSingleton<IProveedorAlmacenamiento, ProveedorS3>();
        s.AddSingleton<IProveedorAlmacenamiento, ProveedorSharePoint>();
        s.AddSingleton<ServicioAlmacenamiento>();
        s.AddScoped<ServicioConsecutivos>();
        s.AddScoped<ControlAccesoDocumentos>();
        s.AddHostedService<SelladorBitacora>();

        // Producción documental: sello de firma, firma y búsqueda de contenido.
        s.AddSingleton<IProveedorSello, SelloEcdsaConfigurado>();
        s.AddScoped<ServicioFirma>();
        s.AddSingleton<IndexadorContenido>();
        if (config.GetValue("Busqueda:Indexar", true)) s.AddHostedService(sp => sp.GetRequiredService<IndexadorContenido>());
        return s;
    }
}
