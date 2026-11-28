using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.Extensions.Options;
using Sgdi.Dominio.Bitacora;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Web;

/// <summary>Exige un permiso atómico del catálogo. Uso: <c>.RequierePermiso(Permisos.UsuariosVer)</c>.</summary>
public sealed record RequisitoPermiso(string Permiso) : IAuthorizationRequirement;

public static class ExtensionesAutorizacion
{
    public const string Prefijo = "permiso:";
    public static TBuilder RequierePermiso<TBuilder>(this TBuilder b, string permiso) where TBuilder : IEndpointConventionBuilder
        => b.RequireAuthorization(Prefijo + permiso);

    /// <summary>Basta con tener uno de los permisos indicados.</summary>
    public static TBuilder RequiereAlgunPermiso<TBuilder>(this TBuilder b, params string[] permisos) where TBuilder : IEndpointConventionBuilder
        => b.RequireAuthorization(Prefijo + string.Join('|', permisos));
}

/// <summary>Crea al vuelo la política «permiso:xxx» para cualquier permiso del catálogo.</summary>
public sealed class ProveedorPoliticasPermiso(IOptions<AuthorizationOptions> opciones) : DefaultAuthorizationPolicyProvider(opciones)
{
    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string nombre)
    {
        if (!nombre.StartsWith(ExtensionesAutorizacion.Prefijo, StringComparison.Ordinal)) return await base.GetPolicyAsync(nombre);
        return new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .AddRequirements(new RequisitoPermiso(nombre[ExtensionesAutorizacion.Prefijo.Length..]))
            .Build();
    }
}

public sealed class ManejadorPermiso(ServicioPermisos permisos) : AuthorizationHandler<RequisitoPermiso>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext ctx, RequisitoPermiso req)
    {
        var id = ctx.User.UsuarioId();
        if (id is null) return;
        var estado = await permisos.EstadoAsync(id.Value);
        if (estado.Activo && req.Permiso.Split('|').Any(estado.Permisos.Contains)) ctx.Succeed(req);
    }
}

/// <summary>Todo acceso denegado queda en la bitácora con el permiso que faltó y la ruta solicitada.</summary>
public sealed class ResultadoAutorizacionAuditado(IServiceScopeFactory fabrica) : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _base = new();

    public async Task HandleAsync(RequestDelegate siguiente, HttpContext http, AuthorizationPolicy politica, PolicyAuthorizationResult resultado)
    {
        if (resultado.Forbidden)
        {
            var faltantes = resultado.AuthorizationFailure?.FailedRequirements.OfType<RequisitoPermiso>().Select(r => r.Permiso).ToArray() ?? [];
            var registro = http.RequestServices.GetRequiredService<IRegistroBitacora>();
            await registro.RegistrarAsync(new NuevoEvento(
                CategoriasBitacora.Acceso, "acceso.denegado", ResultadoEvento.Denegado, SeveridadEvento.Media,
                $"Intento de {http.Request.Method} {http.Request.Path} sin el permiso requerido.",
                Detalle: new { metodo = http.Request.Method, ruta = http.Request.Path.Value, permisos = faltantes }));
            await Results.Problem(statusCode: 403, title: "Acceso denegado",
                detail: "No tiene permiso para esta acción. Si lo necesita, solicítelo a su jefatura o al oficial de seguridad.",
                extensions: new Dictionary<string, object?> { ["permisos"] = faltantes }).ExecuteAsync(http);
            return;
        }
        _ = fabrica;
        await _base.HandleAsync(siguiente, http, politica, resultado);
    }
}
