using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Una persona firma digitalmente cada documento una sola vez, sea con el agente, con firma remota o con RÚBRICA. Cuenta la
/// firma certificada registrada (por cuenta o por cédula) y también el trámite de RÚBRICA ya completado, que no siempre deja
/// firma certificada (sin servicio de validación solo se comprueba la huella).
/// </summary>
public static class FirmasPrevias
{
    public const string Mensaje = "Usted ya firmó digitalmente este documento: cada persona lo firma una sola vez.";

    public static async Task<bool> YaFirmoAsync(SgdiDbContext db, Guid documentoId, Guid usuarioId, string? identificacion, CancellationToken ct)
        => await db.FirmasCertificadas.AsNoTracking().AnyAsync(f => f.DocumentoId == documentoId
               && (f.FirmanteId == usuarioId || (identificacion != null && f.Identificacion == identificacion)), ct)
           || await db.FirmasRubrica.AsNoTracking().AnyAsync(s => s.DocumentoId == documentoId
               && ((s.UsuarioId == usuarioId && !s.Externa) || (identificacion != null && s.Identificacion == identificacion)) && s.Estado == EstadoFirmaRubrica.Completada, ct);

    /// <summary>El error 409 si ya firmó; null si puede firmar.</summary>
    public static async Task<IResult?> ValidarAsync(SgdiDbContext db, Guid documentoId, Guid usuarioId, string? identificacion, CancellationToken ct)
        => await YaFirmoAsync(db, documentoId, usuarioId, identificacion, ct) ? Respuestas.Error(Mensaje, 409) : null;
}
