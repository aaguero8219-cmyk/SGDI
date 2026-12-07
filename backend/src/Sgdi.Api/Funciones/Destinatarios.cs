using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Api.Funciones;

/// <param name="Tipo">«interno» (persona del sistema), «externo» (ente externo del catálogo) o «libre» (texto sin coincidencia).</param>
public sealed record DestinatarioResuelto(string Texto, string Tipo, string Nombre, string? Correo, Guid? UsuarioId, Guid? UnidadId, string? Unidad);
public sealed record SolicitudResolverDestinatarios([MaxLength(4000)] string? Texto);

/// <summary>
/// Los destinatarios de un oficio se escriben como texto («Nombre, Cargo, Unidad; …»). Aquí se identifican las personas
/// internas (y su unidad) y los entes externos, para enviarles el documento y asociarlo a sus unidades sin pedirlo aparte.
/// </summary>
public static class Destinatarios
{
    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapPost("/api/corresponsales/resolver", async (SolicitudResolverDestinatarios s, SgdiDbContext db, CancellationToken ct)
                => Results.Ok(await ResolverAsync(db, s.Texto, ct)))
            .WithTags("Parametrización").RequiereAlgunPermiso(Permisos.DocumentosVer, Permisos.DocumentosCrear, Permisos.RecepcionGestionar);

    public static IReadOnlyList<string> Partes(string? texto)
        => (texto ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static string Normal(string s) => string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    public static async Task<IReadOnlyList<DestinatarioResuelto>> ResolverAsync(SgdiDbContext db, string? texto, CancellationToken ct)
    {
        var partes = Partes(texto);
        if (partes.Count == 0) return [];
        // Candidatas: personas activas cuyo nombre es el primer tramo del texto («Nombre, Cargo, Unidad»).
        var nombres = partes.Select(p => p.Split(',')[0].Trim()).Distinct().ToArray();
        var personas = await db.Usuarios.AsNoTracking().Where(u => u.Activo && nombres.Contains(u.NombreCompleto))
            .Select(u => new { u.Id, u.NombreCompleto, u.Cargo, u.Correo, u.UnidadId, Unidad = u.Unidad != null ? u.Unidad.Nombre : null }).ToListAsync(ct);
        var entes = await db.EntesExternos.AsNoTracking().Where(e => e.Activo).ToListAsync(ct);
        var lista = new List<DestinatarioResuelto>();
        foreach (var p in partes)
        {
            var n = Normal(p);
            var exactas = personas.Where(u => Normal(EntesExternosApi.TextoInterno(u.NombreCompleto, u.Cargo, u.Unidad)) == n).ToList();
            var porNombre = personas.Where(u => Normal(u.NombreCompleto) == Normal(p.Split(',')[0])).ToList();
            var persona = exactas.Count == 1 ? exactas[0] : exactas.Count == 0 && porNombre.Count == 1 ? porNombre[0] : null;
            if (persona is not null)
            {
                lista.Add(new DestinatarioResuelto(p, "interno", persona.NombreCompleto, persona.Correo, persona.Id, persona.UnidadId, persona.Unidad));
                continue;
            }
            var ente = entes.FirstOrDefault(e => Normal(e.Texto()) == n);
            lista.Add(ente is not null
                ? new DestinatarioResuelto(p, "externo", ente.Contacto ?? ente.Nombre, string.IsNullOrWhiteSpace(ente.Correo) ? null : ente.Correo.Trim(), null, null, ente.Nombre)
                : new DestinatarioResuelto(p, "libre", p, null, null, null, null));
        }
        return lista;
    }
}
