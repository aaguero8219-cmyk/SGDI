using Sgdi.Infraestructura.Datos;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Información pública del modo demo: si la instancia es de demostración, las cuentas por rol y su contraseña común, para
/// que la pantalla de ingreso las ofrezca. Fuera del modo demo responde 404 (no revela nada).
/// </summary>
public static class DemoApi
{
    public sealed record CuentaDemoDto(string Usuario, string Nombre, string Rol, string CodigoRol, string Unidad, string Descripcion);
    public sealed record CiudadanoDemoDto(string Correo, string Nombre, string Perfil, string Descripcion, bool Firma);
    public sealed record InfoDemo(bool Activo, string Contrasena, IReadOnlyList<CuentaDemoDto> Cuentas, IReadOnlyList<CiudadanoDemoDto> Ciudadanos);

    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapGet("/api/demo", (IConfiguration config) =>
            {
                if (!config.GetValue("Demo:Activo", false)) return Results.NotFound();
                var cuentas = SemillaDemo.Cuentas
                    .Select(c => new CuentaDemoDto(c.Usuario, c.Nombre, c.NombreRol, c.CodigoRol, SemillaDemo.NombresUnidad.GetValueOrDefault(c.Unidad, c.Unidad), c.Descripcion))
                    .ToList();
                var ciudadanos = SemillaDemo.Ciudadanos.Select(c => new CiudadanoDemoDto(c.Correo, c.Nombre, c.Perfil, c.Descripcion, c.Firma)).ToList();
                return Results.Ok(new InfoDemo(true, SemillaDemo.Contrasena(config), cuentas, ciudadanos));
            })
            .WithTags("Demostración").AllowAnonymous().DisableRateLimiting();
}
