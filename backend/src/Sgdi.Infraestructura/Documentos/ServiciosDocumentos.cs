using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Infraestructura.Documentos;

/// <summary>Consecutivos sin huecos ni duplicados aunque varias personas registren a la vez.</summary>
public sealed class ServicioConsecutivos(SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj)
{
    public async Task<string> SiguienteAsync(string clave, CancellationToken ct)
    {
        var anio = reloj.GetUtcNow().Year;
        long n;
        if (db.Database.IsNpgsql())
        {
            // Incremento atómico en una sola sentencia (seguro con concurrencia y con varias instancias).
            // ToListAsync no compone sobre el SQL (INSERT … RETURNING no admite subconsultas).
            n = (await db.Database.SqlQuery<long>($"""
                INSERT INTO consecutivos (clave, anio, ultimo) VALUES ({clave}, {anio}, 1)
                ON CONFLICT (clave, anio) DO UPDATE SET ultimo = consecutivos.ultimo + 1
                RETURNING ultimo
                """).ToListAsync(ct)).Single();
        }
        else
        {
            var c = await db.Set<Consecutivo>().FirstOrDefaultAsync(x => x.Clave == clave && x.Anio == anio, ct);
            if (c is null) db.Set<Consecutivo>().Add(c = new Consecutivo { Clave = clave, Anio = anio });
            n = ++c.Ultimo;
            await db.SaveChangesAsync(ct);
        }
        var (prefijo, digitos) = clave == "expediente"
            ? (await parametros.TextoAsync(ClavesParametro.PrefijoExpediente, ct) ?? "EXP", await parametros.EnteroAsync(ClavesParametro.DigitosExpediente, 4, ct))
            : (await parametros.TextoAsync(ClavesParametro.PrefijoDocumento, ct) ?? "DOC", await parametros.EnteroAsync(ClavesParametro.DigitosDocumento, 6, ct));
        return $"{prefijo}-{anio}-{n.ToString().PadLeft(digitos, '0')}";
    }
}

public sealed record Solicitante(Guid UsuarioId, Guid? UnidadId, IReadOnlySet<string> Permisos);

/// <summary>
/// Control de acceso por atributos (ABAC) sobre el nivel de acceso y la unidad:
/// público e interno → cualquiera con documentos.ver; confidencial → su unidad, quien lo registró o documentos.confidenciales;
/// restringido → documentos.restringidos y (su unidad o quien lo registró). Se aplica en consultas, detalle y descarga.
/// </summary>
public sealed class ControlAccesoDocumentos(SgdiDbContext db, ServicioPermisos permisos)
{
    public async Task<Solicitante> SolicitanteAsync(Guid usuarioId, CancellationToken ct)
    {
        var estado = await permisos.EstadoAsync(usuarioId, ct);
        var unidad = await db.Usuarios.Where(u => u.Id == usuarioId).Select(u => u.UnidadId).FirstOrDefaultAsync(ct);
        return new Solicitante(usuarioId, unidad, estado.Permisos);
    }

    public static IQueryable<Documento> Filtrar(IQueryable<Documento> q, Solicitante s)
    {
        var conf = s.Permisos.Contains(Permisos.DocumentosConfidenciales);
        var rest = s.Permisos.Contains(Permisos.DocumentosRestringidos);
        return q.Where(d =>
            d.NivelAcceso == NivelesAcceso.Publico || d.NivelAcceso == NivelesAcceso.Interno
            || (d.NivelAcceso == NivelesAcceso.Confidencial && (conf || d.CreadoPor == s.UsuarioId || (s.UnidadId != null && d.UnidadId == s.UnidadId)))
            || (d.NivelAcceso == NivelesAcceso.Restringido && rest && (d.CreadoPor == s.UsuarioId || (s.UnidadId != null && d.UnidadId == s.UnidadId))));
    }

    public static IQueryable<Expediente> Filtrar(IQueryable<Expediente> q, Solicitante s)
    {
        var conf = s.Permisos.Contains(Permisos.DocumentosConfidenciales);
        var rest = s.Permisos.Contains(Permisos.DocumentosRestringidos);
        return q.Where(e =>
            e.NivelAcceso == NivelesAcceso.Publico || e.NivelAcceso == NivelesAcceso.Interno
            || (e.NivelAcceso == NivelesAcceso.Confidencial && (conf || e.CreadoPor == s.UsuarioId || e.ResponsableId == s.UsuarioId || (s.UnidadId != null && e.UnidadId == s.UnidadId)))
            || (e.NivelAcceso == NivelesAcceso.Restringido && rest && (e.CreadoPor == s.UsuarioId || e.ResponsableId == s.UsuarioId || (s.UnidadId != null && e.UnidadId == s.UnidadId))));
    }

    /// <summary>¿Puede registrar con este nivel? Nadie clasifica por encima de lo que puede ver.</summary>
    public static bool PuedeClasificar(string nivel, Solicitante s) => nivel switch
    {
        NivelesAcceso.Restringido => s.Permisos.Contains(Permisos.DocumentosRestringidos),
        _ => true,
    };
}
