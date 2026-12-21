using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Busqueda;
using Sgdi.Infraestructura.Firmas;
using Sgdi.Infraestructura.Notificaciones;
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
        // Las claves de protección (que cifran los secretos de integraciones) se guardan cifradas con la KEK.
        if (CifradorXmlKek.KekActiva(config) is { } kek)
            s.Configure<Microsoft.AspNetCore.DataProtection.KeyManagement.KeyManagementOptions>(o => o.XmlEncryptor = new CifradorXmlKek(kek.Id, kek.Clave));

        s.AddSingleton<IServicioParametros, ServicioParametros>();
        s.AddSingleton<ServicioPermisos>();
        s.AddScoped<ServicioContrasenas>();
        s.AddScoped<ServicioMfa>();
        s.AddScoped<IRegistroBitacora, RegistroBitacora>();
        s.AddScoped<Semilla>();
        s.AddScoped<SemillaDemo>();

        // Almacenamiento cifrado: proveedores, claves maestras y servicios de documentos.
        s.AddHttpClient("graph");
        s.AddHttpClient("mensajeria", c => c.Timeout = TimeSpan.FromSeconds(20));
        s.AddSingleton<Notificaciones.IProveedorMensajeria, Notificaciones.ProveedorMensajeria>();
        s.AddSingleton<KekConfigurada>();
        s.AddSingleton<IProveedorKek>(sp => sp.GetRequiredService<KekConfigurada>());
        s.AddSingleton<CifradoEnvolvente>();
        s.AddSingleton<IProveedorAlmacenamiento, ProveedorSistemaArchivos>();
        s.AddSingleton<IProveedorAlmacenamiento, ProveedorS3>();
        s.AddSingleton<IProveedorAlmacenamiento, ProveedorAzureBlob>();
        s.AddSingleton<IProveedorAlmacenamiento, ProveedorSharePoint>();
        s.AddSingleton<Antivirus.IAnalizadorAntivirus, Antivirus.AnalizadorClamAv>();
        s.AddSingleton<ServicioAlmacenamiento>();
        s.AddHttpClient<FirmaDigital.ClienteRubrica>(FirmaDigital.ClienteRubrica.NombreCliente, c => c.Timeout = TimeSpan.FromMinutes(2));
        // Copias nocturnas a los repositorios fuera de línea (secundario y terciario).
        s.AddSingleton<SincronizadorReplicas>();
        // Capturas de digitalización (escáner o PDF de varios documentos): OCR, separación con IA y alta en el lote.
        s.AddSingleton<Digitalizacion.ProcesadorCapturas>();
        if (config.GetValue("Digitalizacion:Procesar", true)) s.AddHostedService(sp => sp.GetRequiredService<Digitalizacion.ProcesadorCapturas>());
        if (config.GetValue("Almacenamiento:Sincronizar", true)) s.AddHostedService(sp => sp.GetRequiredService<SincronizadorReplicas>());
        s.AddSingleton<Produccion.RenderizadorPdf>();
        s.AddScoped<ServicioConsecutivos>();
        s.AddScoped<ServicioNumeracion>();
        s.AddScoped<ControlAccesoDocumentos>();
        s.AddHostedService<SelladorBitacora>();

        // Producción documental: sello de firma, firma y búsqueda de contenido.
        s.AddSingleton<IProveedorSello, SelloEcdsaConfigurado>();
        s.AddScoped<ServicioFirma>();
        s.AddSingleton<FirmaPades>();
        s.AddSingleton<IndexadorContenido>();

        // Notificaciones: avisos en la aplicación, cola de correo y resumen diario.
        // Correo: Correo InnovaSoft (servicio central) o SMTP, según Correo:Proveedor. Reintentos y cola propios en EnviadorCorreos.
        s.AddHttpClient(CorreoInnovaSoft.ClienteHttp, c => c.Timeout = TimeSpan.FromSeconds(config.GetValue("Correo:InnovaSoft:SegundosEspera", 30)));
        s.AddSingleton<IProveedorCorreo>(SelectorProveedorCorreo.Crear);
        s.AddScoped<ServicioNotificaciones>();
        s.AddSingleton<EnviadorCorreos>();
        s.AddSingleton<ResumenDiario>();
        s.AddSingleton<AvisosTeams>();
        s.AddHttpClient(AvisosTeams.ClienteHttp, c => c.Timeout = TimeSpan.FromSeconds(20));
        // Notificaciones push (Web Push con VAPID) a los dispositivos que la persona suscribió.
        s.AddHttpClient(ServicioPush.ClienteHttp, c => c.Timeout = TimeSpan.FromSeconds(15));
        s.AddSingleton<ServicioPush>();
        s.AddSingleton<EnviadorPush>();
        if (config.GetValue("Notificaciones:Procesar", true))
        {
            s.AddHostedService(sp => sp.GetRequiredService<EnviadorCorreos>());
            s.AddHostedService(sp => sp.GetRequiredService<ResumenDiario>());
            s.AddHostedService(sp => sp.GetRequiredService<AvisosTeams>());
            s.AddHostedService(sp => sp.GetRequiredService<EnviadorPush>());
        }
        if (config.GetValue("Busqueda:Indexar", true)) s.AddHostedService(sp => sp.GetRequiredService<IndexadorContenido>());

        // Firma digital certificada: el cliente HTTP se registra en la API; aquí, el acceso a versiones y el re-sellado.
        s.AddScoped<FirmaDigital.VersionesFirmadas>();
        s.AddSingleton<FirmaDigital.ReselladoArchivo>();
        if (config.GetValue("FirmaDigital:Resellar", true)) s.AddHostedService(sp => sp.GetRequiredService<FirmaDigital.ReselladoArchivo>());

        // Edición en línea con Office para la web (copia de trabajo en SharePoint por Microsoft Graph).
        s.AddScoped<Edicion.IProveedorEdicion, Edicion.EdicionMicrosoft365>();
        s.AddScoped<Edicion.ServicioEdicion>();

        // Editor de oficina autoalojado (ONLYOFFICE Docs) para redactar borradores y plantillas en Word.
        s.AddHttpClient(Oficina.ServicioOficina.ClienteHttp, c => c.Timeout = TimeSpan.FromSeconds(config.GetValue("Oficina:SegundosEspera", 120)));
        s.AddSingleton<Oficina.ServicioOficina>();

        // Inteligencia artificial (Azure OpenAI): cliente e indexador de incrustaciones (solo público y uso interno).
        s.AddHttpClient<Ia.ClienteIa>(c => c.Timeout = TimeSpan.FromSeconds(90));
        // Una sesión de cuatro horas tarda varios minutos en transcribirse: se espera hasta dos horas.
        s.AddHttpClient<Ia.ClienteTranscripcion>(c => c.Timeout = TimeSpan.FromHours(2));
        s.AddSingleton<Ia.IndiceVectorial>();
        s.AddSingleton<Ia.IndexadorSemantico>();
        if (config.GetValue("Ia:Indexar", true)) s.AddHostedService(sp => sp.GetRequiredService<Ia.IndexadorSemantico>());

        // Preservación digital: verificación periódica de integridad y paquetes BagIt/METS/PREMIS.
        s.AddSingleton<Preservacion.VerificadorIntegridad>();
        s.AddScoped<Preservacion.GeneradorPaquetes>();
        if (config.GetValue("Preservacion:Verificar", true)) s.AddHostedService(sp => sp.GetRequiredService<Preservacion.VerificadorIntegridad>());

        // Sistemas conectados: entregas de webhooks con reintentos.
        s.AddSingleton<Integraciones.EnviadorWebhooks>();
        if (config.GetValue("Webhooks:Enviar", true)) s.AddHostedService(sp => sp.GetRequiredService<Integraciones.EnviadorWebhooks>());
        return s;
    }
}
