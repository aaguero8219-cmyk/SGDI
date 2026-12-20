using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>
/// Qué acuerdos ve y qué puede hacer una persona. Administración y auditoría ven todo; los miembros, los de sus órganos;
/// el responsable, lo que tiene asignado (ya comunicado); la jefatura (o quien ve los documentos de su unidad), lo asignado a su unidad.
/// Los confidenciales y restringidos solo los ven los miembros del órgano, los asignados, administración y auditoría.
/// </summary>
public sealed record AmbitoAcuerdos(Guid UsuarioId, Guid? UnidadId, bool Admin, bool Auditor, bool Registra, bool Superior,
    IReadOnlySet<Guid> OrganosMiembro, IReadOnlySet<Guid> OrganosSecretaria)
{
    public bool Total => Admin || Auditor;

    /// <summary>Puede registrar, comunicar, validar y resolver prórrogas en el órgano.</summary>
    public bool EsSecretaria(Guid organoId) => Admin || (Registra && OrganosSecretaria.Contains(organoId));

    public static async Task<AmbitoAcuerdos> DeAsync(SgdiDbContext db, ControlAccesoDocumentos acceso, Guid usuarioId, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(usuarioId, ct);
        var miembros = await db.MiembrosOrgano.AsNoTracking().Where(m => m.UsuarioId == usuarioId && m.Activo).Select(m => new { m.OrganoId, m.Rol }).ToListAsync(ct);
        var auditaOrgano = miembros.Any(m => m.Rol == RolOrgano.Auditoria);
        return new AmbitoAcuerdos(usuarioId, sol.UnidadId, sol.Permisos.Contains(Permisos.AcuerdosAdministrar),
            sol.Permisos.Contains(Permisos.AcuerdosAuditar) || auditaOrgano, sol.Permisos.Contains(Permisos.AcuerdosRegistrar),
            sol.Permisos.Contains(Permisos.DocumentosUnidad) || await EsJefaturaAsync(db, usuarioId, ct),
            miembros.Select(m => m.OrganoId).ToHashSet(), miembros.Where(m => m.Rol == RolOrgano.Secretaria).Select(m => m.OrganoId).ToHashSet());
    }

    /// <summary>Acuerdos visibles para la persona.</summary>
    public IQueryable<Acuerdo> Filtrar(IQueryable<Acuerdo> q, SgdiDbContext db)
    {
        if (Total) return q;
        var yo = UsuarioId;
        var unidad = Superior ? UnidadId : null;
        var organos = OrganosMiembro.ToArray();
        return q.Where(a => organos.Contains(a.OrganoId)
            || (a.ComunicadoEn != null && db.AsignacionesAcuerdo.Any(x => x.AcuerdoId == a.Id && x.Activa && x.UsuarioId == yo))
            || (unidad != null && a.ComunicadoEn != null && a.NivelAcceso != NivelesAcceso.Confidencial && a.NivelAcceso != NivelesAcceso.Restringido
                && db.AsignacionesAcuerdo.Any(x => x.AcuerdoId == a.Id && x.Activa && x.UnidadId == unidad)));
    }

    public static async Task<bool> EsJefaturaAsync(SgdiDbContext db, Guid usuarioId, CancellationToken ct)
        => await db.UsuariosRoles.AnyAsync(r => r.UsuarioId == usuarioId && r.Rol!.Codigo == RolesSistema.Jefatura, ct);

    /// <summary>Jefaturas vigentes de una unidad (para copias de recordatorios y escalamientos).</summary>
    public static async Task<List<Guid>> JefaturasAsync(SgdiDbContext db, Guid unidadId, DateTimeOffset ahora, CancellationToken ct)
    {
        var filas = await db.UsuariosRoles.AsNoTracking()
            .Where(r => r.Rol!.Codigo == RolesSistema.Jefatura && r.Usuario!.UnidadId == unidadId && r.Usuario.Activo)
            .Select(r => new { r.UsuarioId, r.VigenteHasta }).ToListAsync(ct);
        return filas.Where(f => f.VigenteHasta is null || f.VigenteHasta > ahora).Select(f => f.UsuarioId).Distinct().ToList();
    }

    /// <summary>Secretaría (y presidencia) del órgano, para avisos de validación y prórroga.</summary>
    public static Task<List<Guid>> SecretariaDeAsync(SgdiDbContext db, Guid organoId, CancellationToken ct)
        => db.MiembrosOrgano.AsNoTracking().Where(m => m.OrganoId == organoId && m.Activo && m.Rol == RolOrgano.Secretaria).Select(m => m.UsuarioId).ToListAsync(ct);

    /// <summary>
    /// Personas que pueden atender acuerdos: algún rol vigente y activo les da el permiso de verlos. A las demás no se les asigna un acuerdo,
    /// porque no podrían abrirlo ni responderlo.
    /// </summary>
    public static IQueryable<Guid> ConAcceso(SgdiDbContext db, DateTimeOffset ahora) => db.UsuariosRoles.AsNoTracking()
        .Where(r => r.Rol!.Activo && (r.VigenteHasta == null || r.VigenteHasta > ahora)
            && r.Rol.Permisos.Any(p => p.PermisoCodigo == Permisos.AcuerdosVer || p.PermisoCodigo == Permisos.AcuerdosRegistrar || p.PermisoCodigo == Permisos.AcuerdosAdministrar))
        .Select(r => r.UsuarioId);

    public static string SinAcceso(string nombre) =>
        $"{nombre} no tiene acceso al control de acuerdos: pida que le asignen un rol que lo incluya (por ejemplo, Colaborador o Consulta).";
}
