using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Sgdi.Pruebas;

/// <summary>
/// Cada ruta de la API declara su autorización (un permiso, sesión, o pública a propósito con AllowAnonymous). Las públicas se
/// revisan contra una lista conocida: una ruta anónima nueva hace fallar la prueba hasta que alguien la revise y la agregue.
/// </summary>
public class PruebasRutasProtegidas
{
    private static readonly string[] PrefijosPublicos =
    [
        "/api/auth/", "/api/publico/", "/api/firma-externa/", "/api/sala/", "/api/ciudadano/", "/api/oidc/", "/api/firma-digital/", "/api/agente/", "/api/oficina/", "/api/dav/",
        "/api/demo", "/api/webhooks/", "/api/integraciones/rubrica/", "/api/manual/", "/salud", "/scim/", "/api/registro-externo/", "/api/captura-correo/",
        // Retornos y webhooks firmados (state + cookie, o HMAC); OpenAPI solo existe en desarrollo.
        "/api/firma-remota/retorno", "/api/integracion/rubrica/", "/api/correo/webhook", "/openapi/",
    ];

    [Fact]
    public void Ninguna_ruta_queda_sin_autorizacion_declarada_y_las_publicas_son_las_conocidas()
    {
        using var fabrica = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("Datos:Proveedor", "Memoria");
            b.UseSetting("Demo:Activo", "false");
        });
        var fuentes = fabrica.Services.GetServices<EndpointDataSource>();
        var rutas = fuentes.SelectMany(f => f.Endpoints).OfType<RouteEndpoint>().ToList();
        Assert.True(rutas.Count > 100, $"Solo se encontraron {rutas.Count} rutas.");
        var sinDeclarar = new List<string>();
        var publicasDesconocidas = new List<string>();
        foreach (var r in rutas)
        {
            var patron = "/" + (r.RoutePattern.RawText ?? "").TrimStart('/');
            var anonima = r.Metadata.GetMetadata<IAllowAnonymous>() is not null;
            var autoriza = r.Metadata.GetOrderedMetadata<IAuthorizeData>().Count > 0 || r.Metadata.GetOrderedMetadata<AuthorizationPolicy>().Count > 0
                || r.Metadata.Any(m => m.GetType().Name.Contains("Permiso", StringComparison.Ordinal));
            if (!anonima && !autoriza) sinDeclarar.Add(patron);
            if (anonima && !PrefijosPublicos.Any(p => patron.StartsWith(p, StringComparison.OrdinalIgnoreCase))) publicasDesconocidas.Add(patron);
        }
        Assert.True(sinDeclarar.Count == 0, "Rutas sin autorización declarada (quedan cubiertas por la política por defecto, pero conviene declararla): " + string.Join(", ", sinDeclarar.Distinct()));
        Assert.True(publicasDesconocidas.Count == 0, "Rutas públicas no revisadas: " + string.Join(", ", publicasDesconocidas.Distinct()));
    }
}

public class PruebasExtensionesArchivo
{
    [Fact]
    public void Lista_vacia_usa_la_predeterminada_y_las_peligrosas_nunca_pasan()
    {
        Assert.Equal(Sgdi.Infraestructura.Parametrizacion.ExtensionesArchivo.Predeterminadas.Split(','), Sgdi.Infraestructura.Parametrizacion.ExtensionesArchivo.Filtrar(""));
        Assert.Equal(["pdf", "png"], Sgdi.Infraestructura.Parametrizacion.ExtensionesArchivo.Filtrar(" .PDF, exe, png, html, svg "));
        Assert.DoesNotContain("exe", Sgdi.Infraestructura.Parametrizacion.ExtensionesArchivo.Filtrar("exe,bat"));
        Assert.Contains("pdf", Sgdi.Infraestructura.Parametrizacion.ExtensionesArchivo.Filtrar("exe,bat"));
    }
}
