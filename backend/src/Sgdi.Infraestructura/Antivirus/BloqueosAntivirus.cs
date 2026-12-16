using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Infraestructura.Antivirus;

/// <summary>Deja constancia de un archivo bloqueado: evento de seguridad en la bitácora y aviso a quienes la revisan.</summary>
public static class BloqueosAntivirus
{
    public static async Task RegistrarAsync(SgdiDbContext db, IRegistroBitacora bitacora, ServicioNotificaciones avisos, string amenaza, string origen,
        Guid? usuarioId, string? usuario, CancellationToken ct)
    {
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "archivo.bloqueado_antivirus", ResultadoEvento.Denegado, SeveridadEvento.Alta,
            $"Se bloqueó un archivo con «{amenaza}» en {origen}.", Detalle: new { amenaza, origen }, UsuarioId: usuarioId, Usuario: usuario), ct);
        var ahora = DateTimeOffset.UtcNow;
        var revisores = await db.Usuarios.AsNoTracking()
            .Where(u => u.Activo && u.Roles.Any(r => (r.VigenteHasta == null || r.VigenteHasta > ahora) && r.Rol!.Activo
                && r.Rol.Permisos.Any(p => p.PermisoCodigo == Permisos.BitacoraVer)))
            .Select(u => u.Id).ToListAsync(ct);
        await avisos.AGrupoAsync(revisores, new Aviso("seguridad.archivo_bloqueado", "Archivo bloqueado por el antivirus",
            $"Se rechazó un archivo con «{amenaza}» en {origen}{(usuario is null ? "" : " (subido por " + usuario + ")")}. No se guardó.", "/bitacora"), null, ct);
    }
}
