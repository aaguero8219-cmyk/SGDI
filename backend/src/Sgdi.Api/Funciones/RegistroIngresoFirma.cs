using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Api.Funciones;

/// <summary>Lo que queda de cada ingreso con firma: los intentos sin cuenta (por cédula) y los certificados de cada persona.</summary>
public static class RegistroIngresoFirma
{
    private static string? Corto(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length > max ? s.Trim()[..max] : s.Trim();

    /// <summary>Firma válida sin cuenta: suma el intento a la cédula pendiente o abre uno nuevo. Nunca lanza.</summary>
    public static async Task IntentoSinCuentaAsync(SgdiDbContext db, string? cedula, string? nombre, string? serie, string medio, DateTimeOffset ahora, CancellationToken ct)
    {
        var id = Identificaciones.Normalizar(cedula);
        if (id is null) return;
        try
        {
            var i = await db.IntentosFirmaSinCuenta.FirstOrDefaultAsync(x => x.Identificacion == id && x.Estado == EstadoIntentoFirma.Pendiente, ct);
            if (i is null)
                db.IntentosFirmaSinCuenta.Add(new IntentoFirmaSinCuenta
                {
                    Identificacion = id, NombreCertificado = Corto(nombre, 200) ?? "(sin nombre)", SerieCertificado = Corto(serie, 120), Medio = medio, UltimoEn = ahora, CreadoEn = ahora,
                });
            else
            {
                i.Veces++;
                i.UltimoEn = ahora;
                i.SerieCertificado = Corto(serie, 120) ?? i.SerieCertificado;
                if (!string.IsNullOrWhiteSpace(nombre)) i.NombreCertificado = Corto(nombre, 200)!;
            }
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) { /* un intento que no se pudo anotar no debe romper la respuesta */ }
    }

    /// <summary>
    /// Anota el certificado del ingreso. Si la persona ya había entrado con otro certificado, deja <c>usuario.certificado_nuevo</c>
    /// en la bitácora (y con eso, un aviso de seguridad a la persona). Nunca lanza.
    /// </summary>
    public static async Task CertificadoAsync(SgdiDbContext db, IRegistroBitacora bitacora, Guid usuarioId, string? serie, string? emisor, string? nombre, string medio,
        DateTimeOffset ahora, CancellationToken ct)
    {
        var s = Corto(serie, 120);
        if (s is null) return;
        try
        {
            var c = await db.CertificadosIngreso.FirstOrDefaultAsync(x => x.UsuarioId == usuarioId && x.Serie == s, ct);
            if (c is not null)
            {
                c.Veces++;
                c.UltimoEn = ahora;
                await db.SaveChangesAsync(ct);
                return;
            }
            var habiaOtro = await db.CertificadosIngreso.AnyAsync(x => x.UsuarioId == usuarioId, ct);
            db.CertificadosIngreso.Add(new CertificadoIngreso
            {
                UsuarioId = usuarioId, Serie = s, Emisor = Corto(emisor, 400), NombreCertificado = Corto(nombre, 200), Medio = medio, UltimoEn = ahora, CreadoEn = ahora,
            });
            await db.SaveChangesAsync(ct);
            if (habiaOtro)
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "usuario.certificado_nuevo", Severidad: SeveridadEvento.Media,
                    Descripcion: $"Ingreso con un certificado de firma distinto de los usados antes (serie {s}).", EntidadTipo: "Usuario", EntidadId: usuarioId.ToString(),
                    Detalle: new { serie = s, emisor = Corto(emisor, 400), medio }), ct);
        }
        catch (DbUpdateException) { }
    }
}
