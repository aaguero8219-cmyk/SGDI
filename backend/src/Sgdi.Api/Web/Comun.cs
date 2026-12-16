using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Sgdi.Dominio.Comun;

namespace Sgdi.Api.Web;

public sealed record Pagina<T>(IReadOnlyList<T> Elementos, int Total, int PaginaActual, int Tamano);

public static class Reclamos
{
    public const string Sesion = "sid";
    public const string Sello = "sello";
    public const string Nombre = "nombre";

    public static Guid? UsuarioId(this ClaimsPrincipal u)
        => Guid.TryParse(u.FindFirstValue(ClaimTypes.NameIdentifier) ?? u.FindFirstValue("sub"), out var id) ? id : null;

    public static Guid? SesionId(this ClaimsPrincipal u)
        => Guid.TryParse(u.FindFirstValue(Sesion), out var id) ? id : null;

    public static Guid IdObligatorio(this ClaimsPrincipal u) => u.UsuarioId() ?? throw new UnauthorizedAccessException();
}

public static class Respuestas
{
    public static IResult Error(string detalle, int estado = StatusCodes.Status400BadRequest, string? titulo = null, IDictionary<string, object?>? extra = null)
        => Results.Problem(detail: detalle, statusCode: estado, title: titulo ?? Titulo(estado), extensions: extra);

    public static IResult Validacion(string campo, params string[] errores)
        => Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = errores }, title: "Hay datos por corregir.");

    public static IResult NoEncontrado(string que = "El recurso") => Error($"{que} no existe.", StatusCodes.Status404NotFound);

    private static string Titulo(int estado) => estado switch
    {
        400 => "Solicitud no válida",
        401 => "No autenticado",
        403 => "Acceso denegado",
        404 => "No encontrado",
        409 => "Conflicto",
        410 => "Ya no existe",
        423 => "Bloqueado",
        429 => "Demasiadas solicitudes",
        _ => "Error",
    };
}

/// <summary>Contexto del usuario actual a partir de la solicitud HTTP.</summary>
public sealed class ContextoUsuarioHttp(IHttpContextAccessor acceso) : IContextoUsuario
{
    private HttpContext? Http => acceso.HttpContext;
    private Guid? _usuarioOverride;
    private string? _nombreOverride;

    public Guid? UsuarioId => _usuarioOverride ?? Http?.User.UsuarioId();
    public string? NombreUsuario => _nombreOverride ?? Http?.User.FindFirstValue(ClaimTypes.Name) ?? Http?.User.FindFirstValue("unique_name");
    public Guid? SesionId => Http?.User.SesionId();
    public string? Ip => Http?.Connection.RemoteIpAddress?.ToString();
    public string? Agente => Http?.Request.Headers.UserAgent.ToString() is { Length: > 0 } a ? (a.Length > 400 ? a[..400] : a) : null;
    public string? Correlacion => Activity.Current?.TraceId.ToString() ?? Http?.TraceIdentifier;

    /// <summary>Durante el ingreso aún no hay token: se fija la identidad para que los eventos queden atribuidos.</summary>
    public void Fijar(Guid usuarioId, string nombre) { _usuarioOverride = usuarioId; _nombreOverride = nombre; }
}

/// <summary>Errores no controlados → ProblemDetails sin filtrar detalles internos (salvo en desarrollo).</summary>
public sealed class ManejadorErrores(IProblemDetailsService problemas, IHostEnvironment entorno, ILogger<ManejadorErrores> log) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception ex, CancellationToken ct)
    {
        var (estado, detalle) = ex switch
        {
            UnauthorizedAccessException => (StatusCodes.Status401Unauthorized, "Sesión no válida."),
            Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "Otra persona modificó este registro. Recargue e intente de nuevo."),
            BadHttpRequestException b => (b.StatusCode, b.StatusCode == 413 ? "El archivo es demasiado grande." : "Solicitud no válida."),
            Sgdi.Infraestructura.Almacenamiento.AlmacenamientoNoDisponibleException a => (StatusCodes.Status503ServiceUnavailable, a.Message),
            Sgdi.Infraestructura.Antivirus.ArchivoInfectadoException i => (StatusCodes.Status422UnprocessableEntity, i.Message),
            Sgdi.Infraestructura.Antivirus.AntivirusNoDisponibleException v => (StatusCodes.Status503ServiceUnavailable, v.Message),
            _ => (StatusCodes.Status500InternalServerError, "Ocurrió un error inesperado. Ya quedó registrado; si persiste, comuníquese con soporte."),
        };
        if (estado >= 500) log.LogError(ex, "Error no controlado en {Ruta}", http.Request.Path);
        if (ex is Sgdi.Infraestructura.Antivirus.ArchivoInfectadoException infectado)
        {
            log.LogWarning("Archivo bloqueado por el antivirus en {Ruta}: {Amenaza}", http.Request.Path, infectado.Amenaza);
            try
            {
                var sp = http.RequestServices;
                var id = http.User.UsuarioId();
                await Sgdi.Infraestructura.Antivirus.BloqueosAntivirus.RegistrarAsync(sp.GetRequiredService<Sgdi.Infraestructura.Datos.SgdiDbContext>(),
                    sp.GetRequiredService<Sgdi.Infraestructura.Bitacora.IRegistroBitacora>(), sp.GetRequiredService<Sgdi.Infraestructura.Notificaciones.ServicioNotificaciones>(),
                    infectado.Amenaza, http.Request.Path.Value ?? "", id, http.User.FindFirstValue("unique_name"), ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError(e, "No se pudo registrar el bloqueo del antivirus");
            }
        }
        http.Response.StatusCode = estado;
        return await problemas.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            Exception = ex,
            ProblemDetails = new ProblemDetails
            {
                Status = estado,
                Title = estado >= 500 ? "Error del servidor" : "Solicitud no válida",
                Detail = entorno.IsDevelopment() && estado >= 500 ? ex.Message : detalle,
            },
        });
    }
}
