using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

/// <summary>Resultado de evaluar si a una cuenta se le exige el ingreso con firma digital.</summary>
/// <param name="Exigida">Hoy solo puede entrar con firma digital.</param>
/// <param name="Administrador">Tiene el rol Administrador o el de acceso de emergencia (conserva la contraseña como emergencia).</param>
/// <param name="Desde">Fecha parametrizada a partir de la cual rige la exigencia por rol o unidad.</param>
/// <param name="Aviso">Antes de esa fecha: mensaje para quien entra con contraseña.</param>
/// <param name="Motivo">Por qué le toca: «todas las cuentas», «rol X», «unidad Y».</param>
public sealed record EstadoExigenciaFirma(bool Exigida, bool Administrador, DateOnly? Desde, string? Aviso, string? Motivo);

/// <summary>
/// Exigencia gradual del ingreso con firma digital: para todas las cuentas («Ingreso solo con firma digital»), o solo para
/// ciertos roles o unidades a partir de una fecha. Antes de la fecha, a quien le tocará se le avisa al entrar con contraseña.
/// </summary>
public static class ExigenciaFirma
{
    public static IReadOnlyList<string> Lista(string? valor)
        => (valor ?? "").Split([',', ';', '|', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.ToLowerInvariant()).Distinct().ToList();

    public static DateOnly? Fecha(string? valor)
        => DateOnly.TryParseExact(valor?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    public static async Task<DateOnly> HoyAsync(IServicioParametros parametros, DateTimeOffset ahora, CancellationToken ct)
    {
        TimeZoneInfo zona;
        try { zona = TimeZoneInfo.FindSystemTimeZoneById(await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC"); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { zona = TimeZoneInfo.Utc; }
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ahora, zona).DateTime);
    }

    public static async Task<EstadoExigenciaFirma> EvaluarAsync(SgdiDbContext db, IServicioParametros parametros, Guid usuarioId, DateTimeOffset ahora, CancellationToken ct)
    {
        var roles = await db.Set<UsuarioRol>().Where(r => r.UsuarioId == usuarioId && r.Rol!.Activo && (r.VigenteHasta == null || r.VigenteHasta > ahora))
            .Select(r => r.Rol!.Codigo).ToListAsync(ct);
        var administrador = roles.Any(c => c == RolesSistema.Administrador || c == RolesSistema.AccesoEmergencia);

        if (await parametros.BooleanoAsync(ClavesParametro.IngresoSoloFirmaDigital, false, ct))
            return new EstadoExigenciaFirma(true, administrador, null, null, "todas las cuentas");

        string? motivo = null;
        var rolesExigidos = Lista(await parametros.TextoAsync(ClavesParametro.IngresoFirmaRoles, ct));
        if (rolesExigidos.Count > 0 && roles.FirstOrDefault(c => rolesExigidos.Contains(c.ToLowerInvariant())) is { } rol) motivo = $"rol {rol}";
        if (motivo is null)
        {
            var unidadesExigidas = Lista(await parametros.TextoAsync(ClavesParametro.IngresoFirmaUnidades, ct));
            if (unidadesExigidas.Count > 0)
            {
                var codigos = await db.Usuarios.Where(u => u.Id == usuarioId)
                    .Select(u => new { Principal = u.Unidad == null ? null : u.Unidad.Codigo, Otras = u.UnidadesAdicionales.Select(a => a.Unidad!.Codigo).ToList() })
                    .FirstOrDefaultAsync(ct);
                var todas = codigos is null ? [] : codigos.Otras.Append(codigos.Principal).Where(c => c is not null).Select(c => c!).ToList();
                if (todas.FirstOrDefault(c => unidadesExigidas.Contains(c.ToLowerInvariant())) is { } unidad) motivo = $"unidad {unidad}";
            }
        }
        if (motivo is null) return new EstadoExigenciaFirma(false, administrador, null, null, null);

        var desde = Fecha(await parametros.TextoAsync(ClavesParametro.IngresoFirmaDesde, ct));
        if (desde is { } d && d > await HoyAsync(parametros, ahora, ct))
            return new EstadoExigenciaFirma(false, administrador, d, $"A partir del {d:dd/MM/yyyy} solo podrá ingresar con su firma digital. " +
                "Si su cuenta aún no tiene su firma vinculada, hágalo en «Mi perfil» antes de esa fecha.", motivo);
        return new EstadoExigenciaFirma(true, administrador, desde, null, motivo);
    }
}
