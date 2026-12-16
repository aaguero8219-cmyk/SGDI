using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;

namespace Sgdi.Api.Funciones;

/// <summary>Lo que se va a registrar: huella SHA-256 del archivo (calculada en el navegador) y número que le dio el remitente.</summary>
public sealed record ConsultaDuplicados([MaxLength(64)] string? Huella, [MaxLength(80)] string? NumeroRemitente, [MaxLength(250)] string? Remitente);
public sealed record PosibleDuplicado(Guid Id, string Codigo, string Titulo, string? Remitente, DateTimeOffset CreadoEn, string Motivo);
public sealed record ResultadoDuplicados(IReadOnlyList<PosibleDuplicado> Visibles, int SinAcceso);

/// <summary>
/// Aviso de posible duplicado al registrar: el mismo archivo (misma huella) o el mismo número del remitente ya registrado.
/// No impide registrar; de lo que la persona no puede ver solo se dice cuántos hay.
/// </summary>
public static class Duplicados
{
    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapPost("/api/documentos/duplicados", Buscar).WithTags("Documentos").RequierePermiso(Permisos.DocumentosCrear);

    public static async Task<ResultadoDuplicados> BuscarAsync(SgdiDbContext db, Solicitante sol, string? huella, string? numeroRemitente, CancellationToken ct)
    {
        huella = string.IsNullOrWhiteSpace(huella) ? null : huella.Trim().ToLowerInvariant();
        var numero = string.IsNullOrWhiteSpace(numeroRemitente) ? null : numeroRemitente.Trim().ToUpperInvariant();
        if (huella is null && numero is null) return new([], 0);
        var porArchivo = huella is null ? [] : await db.Versiones.AsNoTracking().Where(v => v.HuellaSha256 == huella && v.DestruidaEn == null)
            .Select(v => v.DocumentoId).Distinct().Take(20).ToListAsync(ct);
        var porNumero = numero is null ? [] : await db.Documentos.AsNoTracking().Where(d => d.NumeroRemitente != null && d.NumeroRemitente.ToUpper() == numero)
            .Select(d => d.Id).Take(20).ToListAsync(ct);
        var ids = porArchivo.Union(porNumero).ToList();
        if (ids.Count == 0) return new([], 0);
        var vivos = db.Documentos.AsNoTracking().Where(d => ids.Contains(d.Id) && d.Estado != EstadoDocumento.Anulado && d.Estado != EstadoDocumento.Eliminado);
        var visibles = await ControlAccesoDocumentos.Filtrar(vivos, sol).OrderByDescending(d => d.CreadoEn)
            .Select(d => new { d.Id, d.Codigo, d.NumeroOficial, d.Titulo, d.Remitente, d.CreadoEn }).ToListAsync(ct);
        var total = await vivos.CountAsync(ct);
        return new(visibles.Select(d => new PosibleDuplicado(d.Id, d.NumeroOficial ?? d.Codigo, d.Titulo, d.Remitente, d.CreadoEn,
                porArchivo.Contains(d.Id) && porNumero.Contains(d.Id) ? "archivo y número" : porArchivo.Contains(d.Id) ? "mismo archivo" : "mismo número del remitente")).ToList(),
            total - visibles.Count);
    }

    private static async Task<IResult> Buscar(ConsultaDuplicados s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        if (s.Huella is { Length: > 0 } h && (h.Length != 64 || !h.All(Uri.IsHexDigit))) return Respuestas.Validacion("huella", "La huella no es válida.");
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        return Results.Ok(await BuscarAsync(db, sol, s.Huella, s.NumeroRemitente, ct));
    }
}
