using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Comun;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Infraestructura.Bitacora;

public sealed record NuevoEvento(
    string Categoria,
    string Accion,
    ResultadoEvento Resultado = ResultadoEvento.Exito,
    SeveridadEvento Severidad = SeveridadEvento.Info,
    string? Descripcion = null,
    string? EntidadTipo = null,
    string? EntidadId = null,
    object? Detalle = null,
    Guid? UsuarioId = null,
    string? Usuario = null);

public interface IRegistroBitacora
{
    /// <summary>
    /// Registra un evento explícito (ingresos, accesos denegados, exportaciones…) en su propia
    /// transacción, de modo que queda aunque la operación que lo originó falle.
    /// </summary>
    Task RegistrarAsync(NuevoEvento evento, CancellationToken ct = default);
}

public sealed class RegistroBitacora(IServiceScopeFactory fabrica, IContextoUsuario contexto, TimeProvider reloj, ILogger<RegistroBitacora> log) : IRegistroBitacora
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>PostgreSQL guarda microsegundos: se trunca antes para que la huella sea reproducible.</summary>
    public static DateTimeOffset Truncar(DateTimeOffset f) => new(f.Ticks - f.Ticks % 10, TimeSpan.Zero);

    public async Task RegistrarAsync(NuevoEvento ev, CancellationToken ct = default)
    {
        var entidad = new EventoBitacora
        {
            Fecha = Truncar(reloj.GetUtcNow()),
            Categoria = ev.Categoria,
            Accion = ev.Accion,
            Resultado = ev.Resultado,
            Severidad = ev.Severidad,
            Descripcion = ev.Descripcion,
            EntidadTipo = ev.EntidadTipo,
            EntidadId = ev.EntidadId,
            Detalle = ev.Detalle is null ? null : JsonSerializer.Serialize(ev.Detalle, Json),
            UsuarioId = ev.UsuarioId ?? contexto.UsuarioId,
            Usuario = ev.Usuario ?? contexto.NombreUsuario,
            Ip = contexto.Ip,
            Agente = contexto.Agente,
            Correlacion = contexto.Correlacion,
            SesionId = contexto.SesionId,
        };

        try
        {
            await using var alcance = fabrica.CreateAsyncScope();
            var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
            db.Bitacora.Add(entidad);
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            // Nunca se pierde en silencio: si la base no responde, queda al menos en el registro técnico.
            log.LogCritical(ex, "No se pudo registrar el evento de bitácora {Categoria}/{Accion} de {Usuario}", ev.Categoria, ev.Accion, entidad.Usuario);
            throw;
        }
    }
}
