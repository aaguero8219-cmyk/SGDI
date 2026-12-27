using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Infraestructura.Documentos;

/// <summary>Consecutivos sin huecos ni duplicados aunque varias personas registren a la vez.</summary>
public sealed class ServicioConsecutivos(SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj)
{
    /// <summary>Siguiente folio de un expediente (orden de incorporación). Atómico; los folios no se reutilizan.</summary>
    public async Task<int> SiguienteFolioAsync(Guid expedienteId, CancellationToken ct)
    {
        var clave = $"folio:{expedienteId:N}";
        if (db.Database.IsNpgsql())
            return (int)(await db.Database.SqlQuery<long>($"""
                INSERT INTO consecutivos (clave, anio, ultimo) VALUES ({clave}, 0, 1)
                ON CONFLICT (clave, anio) DO UPDATE SET ultimo = consecutivos.ultimo + 1
                RETURNING ultimo
                """).ToListAsync(ct)).Single();
        var c = await db.Set<Consecutivo>().FirstOrDefaultAsync(x => x.Clave == clave && x.Anio == 0, ct);
        if (c is null) db.Set<Consecutivo>().Add(c = new Consecutivo { Clave = clave, Anio = 0 });
        c.Ultimo++;
        await db.SaveChangesAsync(ct);
        return (int)c.Ultimo;
    }

    public async Task<string> SiguienteAsync(string clave, CancellationToken ct)
    {
        var anio = reloj.GetUtcNow().Year;
        var n = await IncrementarAsync(clave, anio, ct);
        var (prefijo, digitos) = await PrefijoAsync(clave, ct);
        return $"{prefijo}-{anio}-{n.ToString().PadLeft(digitos, '0')}";
    }

    /// <summary>Último número entregado de la clave en el año (0 si todavía no hay).</summary>
    public async Task<long> UltimoAsync(string clave, int anio, CancellationToken ct)
        => await db.Set<Consecutivo>().AsNoTracking().Where(x => x.Clave == clave && x.Anio == anio).Select(x => x.Ultimo).FirstOrDefaultAsync(ct);

    /// <summary>Fija el último número entregado (el siguiente será <paramref name="ultimo"/> + 1).</summary>
    public async Task FijarAsync(string clave, int anio, long ultimo, CancellationToken ct)
    {
        var c = await db.Set<Consecutivo>().FirstOrDefaultAsync(x => x.Clave == clave && x.Anio == anio, ct);
        if (c is null) db.Set<Consecutivo>().Add(new Consecutivo { Clave = clave, Anio = anio, Ultimo = ultimo });
        else c.Ultimo = ultimo;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Incremento atómico del contador de la clave en el año; devuelve el número entregado.</summary>
    public async Task<long> IncrementarAsync(string clave, int anio, CancellationToken ct)
    {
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
        return n;
    }

    private async Task<(string Prefijo, int Digitos)> PrefijoAsync(string clave, CancellationToken ct)
        => clave switch
        {
            "expediente" => (await parametros.TextoAsync(ClavesParametro.PrefijoExpediente, ct) ?? "EXP", await parametros.EnteroAsync(ClavesParametro.DigitosExpediente, 4, ct)),
            "acta" => (await parametros.TextoAsync(ClavesParametro.PrefijoActa, ct) ?? "ACD", await parametros.EnteroAsync(ClavesParametro.DigitosArchivo, 4, ct)),
            "prestamo" => (await parametros.TextoAsync(ClavesParametro.PrefijoPrestamo, ct) ?? "PRE", await parametros.EnteroAsync(ClavesParametro.DigitosArchivo, 4, ct)),
            "lote" => (await parametros.TextoAsync(ClavesParametro.PrefijoLote, ct) ?? "LOT", await parametros.EnteroAsync(ClavesParametro.DigitosArchivo, 4, ct)),
            "entrega" => ("ENT", await parametros.EnteroAsync(ClavesParametro.DigitosArchivo, 4, ct)),
            "sesion" => ("SES", await parametros.EnteroAsync(ClavesParametro.DigitosArchivo, 4, ct)),
            "congelamiento" => ("CL", 3),
            "propuesta_plazos" => ("TPC", await parametros.EnteroAsync(ClavesParametro.DigitosArchivo, 4, ct)),
            "incidente_datos" => ("VDP", 3),
            "notificacion" => ("NTF", await parametros.EnteroAsync(ClavesParametro.DigitosArchivo, 4, ct)),
            "solicitud" => (await parametros.TextoAsync(ClavesParametro.PrefijoSolicitud, ct) ?? "SOL", await parametros.EnteroAsync(ClavesParametro.DigitosArchivo, 4, ct)),
            _ => (await parametros.TextoAsync(ClavesParametro.PrefijoDocumento, ct) ?? "DOC", await parametros.EnteroAsync(ClavesParametro.DigitosDocumento, 6, ct)),
        };
}

/// <param name="Prestados">Expedientes con préstamo digital aprobado y vigente para la persona.</param>
/// <param name="Roles">Roles vigentes de la persona (para los permisos explícitos otorgados a un rol).</param>
/// <param name="PorTipo">Accesos vigentes por tipo documental que alcanzan a la persona (directos, por su unidad o por sus roles).</param>
public sealed record Solicitante(Guid UsuarioId, Guid? UnidadId, IReadOnlySet<string> Permisos, Guid[] Prestados, Guid[] Roles, DateTimeOffset Ahora,
    AccesoPorTipo[]? PorTipo = null)
{
    public Solicitante(Guid usuarioId, Guid? unidadId, IReadOnlySet<string> permisos) : this(usuarioId, unidadId, permisos, [], [], DateTimeOffset.UtcNow) { }

    /// <summary>Titulares cuya bandeja personal atiende hoy la persona como suplente.</summary>
    public Guid[] Suplidos { get; init; } = [];

    private readonly Guid[]? unidades;
    /// <summary>Todas las unidades de la persona: la principal y las adicionales. Cuentan igual para su rol.</summary>
    public Guid[] Unidades { get => unidades ?? (UnidadId is { } x ? [x] : []); init => unidades = value; }

    /// <summary>Documentos en que la persona participó fuera de crearlos o recibirlos: tareas de flujo, revisión, firma o autoría del borrador.</summary>
    public Guid[] Involucrados { get; init; } = [];

    /// <summary>Unidades cuya jefatura ejerce hoy la persona por suplencia (sin contar la propia si ya la tiene).</summary>
    public Guid[] UnidadesSuplidas { get; init; } = [];

    /// <summary>Detalle de las suplencias vigentes (para mostrar «en suplencia de»).</summary>
    public IReadOnlyList<SuplenciaActiva> Suplencias { get; init; } = [];

    /// <summary>Nombre del titular si la distribución es de la bandeja personal de alguien a quien la persona suple.</summary>
    public string? TitularSuplido(Guid? usuarioDestino, Guid unidadDestino)
    {
        if (usuarioDestino is { } u) return u == UsuarioId ? null : Suplencias.FirstOrDefault(x => x.TitularId == u)?.Titular;
        return UnidadesSuplidas.Contains(unidadDestino) ? Suplencias.FirstOrDefault(x => x.UnidadJefatura == unidadDestino)?.Titular : null;
    }

    /// <summary>El mismo solicitante sin los accesos concedidos por préstamo (para decidir si puede aprobar o gestionar).</summary>
    public Solicitante SinPrestamos() => this with { Prestados = [] };

    /// <summary>Tipos con acceso desde cualquier unidad.</summary>
    public string[] TiposTodas => (PorTipo ?? []).Where(a => a.UnidadDocumento is null).Select(a => a.Tipo).Distinct().ToArray();

    /// <summary>Pares «TIPO|unidad» con acceso a los documentos de esa unidad.</summary>
    public string[] TiposUnidad => (PorTipo ?? []).Where(a => a.UnidadDocumento is not null).Select(a => ClaveTipo(a.Tipo, a.UnidadDocumento!.Value)).Distinct().ToArray();

    public static string ClaveTipo(string tipo, Guid unidad) => tipo + "|" + unidad.ToString("D");

    /// <summary>Accesos por tipo que alcanzan a un documento concreto.</summary>
    public IEnumerable<AccesoPorTipo> PorTipoDe(string tipo, Guid? unidad)
        => (PorTipo ?? []).Where(a => a.Tipo == tipo && (a.UnidadDocumento is null || a.UnidadDocumento == unidad));
}

/// <summary>Acceso vigente por tipo documental (de una unidad o, si es null, de todas).</summary>
public sealed record AccesoPorTipo(string Tipo, Guid? UnidadDocumento, NivelPermiso Nivel);

/// <summary>
/// Control de acceso a documentos y expedientes en dos capas:
/// 1) Por atributos (ABAC) sobre el nivel de acceso y la unidad: público e interno → cualquiera con documentos.ver;
///    confidencial → su unidad, quien lo registró, quien lo recibió por distribución o documentos.confidenciales;
///    restringido → documentos.restringidos y (su unidad, autoría o distribución). Un préstamo digital vigente concede lectura.
///    Con documentos.unidad (jefatura, administrativo de unidad) se ve todo lo de la propia unidad, en cualquier nivel.
/// 2) Permisos explícitos por documento o expediente (persona, unidad o rol; con vencimiento), que amplían el acceso, y
///    negaciones explícitas, que lo quitan por completo (la negación gana siempre). Los documentos heredan los de su expediente.
/// El nivel efectivo (Ver, Descargar, Editar, Administrar) se combina con los permisos globales del rol: el rol dice qué
/// funciones puede usar la persona y el nivel, sobre qué documentos.
/// </summary>
public sealed class ControlAccesoDocumentos(SgdiDbContext db, ServicioPermisos permisos, TimeProvider reloj)
{
    public async Task<Solicitante> SolicitanteAsync(Guid usuarioId, CancellationToken ct)
    {
        var estado = await permisos.EstadoAsync(usuarioId, ct);
        var unidad = await db.Usuarios.Where(u => u.Id == usuarioId).Select(u => u.UnidadId).FirstOrDefaultAsync(ct);
        var adicionales = await db.UsuariosUnidades.AsNoTracking().Where(x => x.UsuarioId == usuarioId).Select(x => x.UnidadId).ToListAsync(ct);
        Guid[] unidades = [.. (unidad is { } principal ? adicionales.Prepend(principal) : adicionales).Distinct()];
        var ahora = reloj.GetUtcNow();
        var prestados = await db.Prestamos.AsNoTracking()
            .Where(p => p.SolicitanteId == usuarioId && p.Tipo == TipoPrestamo.Digital && p.Estado == EstadoPrestamo.Aprobado && p.VenceEn > ahora)
            .Select(p => p.ExpedienteId).Distinct().ToArrayAsync(ct);
        var roles = await db.UsuariosRoles.AsNoTracking()
            .Where(r => r.UsuarioId == usuarioId && (r.VigenteHasta == null || r.VigenteHasta > ahora) && r.Rol!.Activo)
            .Select(r => r.RolId).ToArrayAsync(ct);
        var porTipo = await db.ReglasAccesoTipo.AsNoTracking()
            .Where(r => (r.VenceEn == null || r.VenceEn > ahora)
                && (r.UsuarioId == usuarioId || (r.UnidadId != null && unidades.Contains(r.UnidadId.Value)) || (r.RolId != null && roles.Contains(r.RolId.Value))))
            .Select(r => new AccesoPorTipo(r.TipoDocumental, r.UnidadDocumentoId, r.Nivel)).ToArrayAsync(ct);
        var suplencias = await Seguridad.Suplencias.ComoSuplenteAsync(db, permisos, usuarioId, ahora, ct);
        var propiaJefatura = unidades.Length > 0 && estado.Permisos.Contains(Permisos.DocumentosUnidad);
        var involucrados = estado.Permisos.Contains(Permisos.DocumentosTodos) ? [] : await InvolucradosAsync(usuarioId, ct);
        return new Solicitante(usuarioId, unidad, estado.Permisos, prestados, roles, ahora, porTipo)
        {
            Suplidos = [.. suplencias.Select(x => x.TitularId).Distinct()],
            UnidadesSuplidas = [.. suplencias.Where(x => x.UnidadJefatura != null && !(propiaJefatura && unidades.Contains(x.UnidadJefatura!.Value))).Select(x => x.UnidadJefatura!.Value).Distinct().Take(Seguridad.Suplencias.MaxJefaturasSuplidas)],
            Suplencias = suplencias,
            Involucrados = involucrados,
            Unidades = unidades,
        };
    }

    private async Task<Guid[]> InvolucradosAsync(Guid u, CancellationToken ct)
    {
        var texto = u.ToString();
        var tareas = await db.FlujosTareas.AsNoTracking().Where(t => t.UsuarioId == u || t.AtendidaPor == u).Select(t => t.Instancia!.DocumentoId).Distinct().ToListAsync(ct);
        var flujos = await db.FlujosInstancias.AsNoTracking().Where(i => i.IniciadoPor == u).Select(i => i.DocumentoId).Distinct().ToListAsync(ct);
        var firmas = await db.Firmas.AsNoTracking().Where(f => f.FirmanteId == u).Select(f => f.DocumentoId).Distinct().ToListAsync(ct);
        var borradores = await db.Borradores.AsNoTracking()
            .Where(b => b.DocumentoId != null && (b.AutorId == u || b.RevisorId == u || b.FirmanteId == u || (b.Remitentes != null && b.Remitentes.Contains(texto))))
            .Select(b => b.DocumentoId!.Value).Distinct().ToListAsync(ct);
        return [.. tareas.Concat(flujos).Concat(firmas).Concat(borradores).Distinct()];
    }

    /// <summary>
    /// Documentos visibles. Con <c>documentos.todos</c>, todos. Si no, sin negación explícita y: aquello en que la persona
    /// participó (lo creó, le llegó, tuvo una tarea, lo revisó o firmó, o es responsable de su expediente), lo de quien suple,
    /// los préstamos, los accesos explícitos o por tipo y, con <c>documentos.unidad</c>, todo lo de su unidad. El nivel Público o
    /// Uso interno ya no abre nada por sí solo; lo restringido sigue exigiendo su permiso global.
    /// </summary>
    public static IQueryable<Documento> Filtrar(IQueryable<Documento> q, Solicitante s, bool conExplicitos = true)
    {
        if (s.Permisos.Contains(Permisos.DocumentosTodos)) return q;
        var rest = s.Permisos.Contains(Permisos.DocumentosRestringidos);
        // Suplencias: la bandeja personal del titular y, con jefatura, lo que llega a su unidad.
        var sup = s.Suplidos;
        var haySup = sup.Length > 0;
        var unidSup = s.UnidadesSuplidas;
        var hayUnidSup = unidSup.Length > 0;
        // Comparación de la lista de destinos del documento con cada unidad por separado (traducible en todos los proveedores);
        // nadie suple a la vez más de MaxJefaturasSuplidas jefaturas.
        var us1 = unidSup.Length > 0 ? unidSup[0] : Guid.Empty;
        var us2 = unidSup.Length > 1 ? unidSup[1] : Guid.Empty;
        var us3 = unidSup.Length > 2 ? unidSup[2] : Guid.Empty;
        // Jefatura y asistente de unidad: todo lo de su propia unidad y lo que llega a ella, en cualquier nivel.
        var unidades = s.Unidades;
        var todaUnidad = unidades.Length > 0 && s.Permisos.Contains(Permisos.DocumentosUnidad);
        var prest = s.Prestados;
        var hayPrestamos = prest.Length > 0;
        var inv = s.Involucrados;
        var hayInv = inv.Length > 0;
        var u = s.UsuarioId;
        var roles = s.Roles;
        var ahora = s.Ahora;
        var tiposTodas = s.TiposTodas;
        var tiposUnidad = s.TiposUnidad;
        var hayTodas = tiposTodas.Length > 0;
        var hayUnidad = tiposUnidad.Length > 0;
        if (!conExplicitos)
            return q.Where(AlgunaUnidad.Expandir<Documento>(d =>
                ((d.NivelAcceso != NivelesAcceso.Restringido || rest) && (
                    d.CreadoPor == u
                    || d.Distribuciones.Any(x => x.Estado != EstadoDistribucion.Devuelta && x.UsuarioDestinoId == u)
                    || (hayInv && inv.Contains(d.Id))
                    || (d.ExpedienteId != null && (d.Expediente!.ResponsableId == u || d.Expediente.CreadoPor == u))
                    || (haySup && d.Distribuciones.Any(x => x.Estado != EstadoDistribucion.Devuelta && x.UsuarioDestinoId != null && sup.Contains(x.UsuarioDestinoId.Value)))
                    || (hayUnidSup && ((d.UnidadId != null && unidSup.Contains(d.UnidadId.Value))
                        || d.UnidadesDestino.Contains(us1) || d.UnidadesDestino.Contains(us2) || d.UnidadesDestino.Contains(us3) || d.Distribuciones.Any(x => x.Estado != EstadoDistribucion.Devuelta && unidSup.Contains(x.UnidadDestinoId))))
                    || (hayPrestamos && d.ExpedienteId != null && prest.Contains(d.ExpedienteId.Value))))
                || (todaUnidad && ((d.UnidadId != null && unidades.Contains(d.UnidadId.Value)) || AlgunaUnidad.De(d.UnidadesDestino, unidades)
                    || d.Distribuciones.Any(x => x.Estado != EstadoDistribucion.Devuelta && unidades.Contains(x.UnidadDestinoId))))));

        return q.Where(AlgunaUnidad.Expandir<Documento>(d =>
            // Negación explícita (en el documento o heredada del expediente): quita todo acceso.
            !d.Permisos.Any(p => p.Negado && (p.VenceEn == null || p.VenceEn > ahora)
                && (p.UsuarioId == u || (p.UnidadId != null && unidades.Contains(p.UnidadId.Value)) || (p.RolId != null && roles.Contains(p.RolId.Value))))
            && !(d.HeredaPermisos && d.ExpedienteId != null && d.Expediente!.Permisos.Any(p => p.Negado && (p.VenceEn == null || p.VenceEn > ahora)
                && (p.UsuarioId == u || (p.UnidadId != null && unidades.Contains(p.UnidadId.Value)) || (p.RolId != null && roles.Contains(p.RolId.Value)))))
            && (
                ((d.NivelAcceso != NivelesAcceso.Restringido || rest) && (
                    d.CreadoPor == u
                    || d.Distribuciones.Any(x => x.Estado != EstadoDistribucion.Devuelta && x.UsuarioDestinoId == u)
                    || (hayInv && inv.Contains(d.Id))
                    || (d.ExpedienteId != null && (d.Expediente!.ResponsableId == u || d.Expediente.CreadoPor == u))
                    || (haySup && d.Distribuciones.Any(x => x.Estado != EstadoDistribucion.Devuelta && x.UsuarioDestinoId != null && sup.Contains(x.UsuarioDestinoId.Value)))
                    || (hayUnidSup && ((d.UnidadId != null && unidSup.Contains(d.UnidadId.Value))
                        || d.UnidadesDestino.Contains(us1) || d.UnidadesDestino.Contains(us2) || d.UnidadesDestino.Contains(us3) || d.Distribuciones.Any(x => x.Estado != EstadoDistribucion.Devuelta && unidSup.Contains(x.UnidadDestinoId))))
                    || (hayPrestamos && d.ExpedienteId != null && prest.Contains(d.ExpedienteId.Value))
                    // Permiso explícito vigente o acceso por tipo documental (de cualquier unidad o de la unidad del documento).
                    || (hayTodas && tiposTodas.Contains(d.TipoDocumental))
                    || (hayUnidad && d.UnidadId != null && tiposUnidad.Contains(d.TipoDocumental + "|" + d.UnidadId.Value.ToString()))
                    || d.Permisos.Any(p => !p.Negado && (p.VenceEn == null || p.VenceEn > ahora)
                        && (p.UsuarioId == u || (p.UnidadId != null && unidades.Contains(p.UnidadId.Value)) || (p.RolId != null && roles.Contains(p.RolId.Value))))
                    || (d.HeredaPermisos && d.ExpedienteId != null && d.Expediente!.Permisos.Any(p => !p.Negado && (p.VenceEn == null || p.VenceEn > ahora)
                        && (p.UsuarioId == u || (p.UnidadId != null && unidades.Contains(p.UnidadId.Value)) || (p.RolId != null && roles.Contains(p.RolId.Value)))))))
                || (todaUnidad && ((d.UnidadId != null && unidades.Contains(d.UnidadId.Value)) || AlgunaUnidad.De(d.UnidadesDestino, unidades)
                    || d.Distribuciones.Any(x => x.Estado != EstadoDistribucion.Devuelta && unidades.Contains(x.UnidadDestinoId)))))
        ));
    }

    /// <summary>
    /// Expedientes visibles. Con <c>documentos.todos</c>, todos. Si no, sin negación explícita y: los que la persona creó o
    /// tiene a cargo, los que contienen algo en que participó, los prestados, los compartidos y, con <c>documentos.unidad</c>,
    /// todos los de su unidad.
    /// </summary>
    public static IQueryable<Expediente> Filtrar(IQueryable<Expediente> q, Solicitante s, bool conExplicitos = true)
    {
        if (s.Permisos.Contains(Permisos.DocumentosTodos)) return q;
        var rest = s.Permisos.Contains(Permisos.DocumentosRestringidos);
        var unidades = s.Unidades;
        var todaUnidad = unidades.Length > 0 && s.Permisos.Contains(Permisos.DocumentosUnidad);
        var prest = s.Prestados;
        var hayPrestamos = prest.Length > 0;
        var inv = s.Involucrados;
        var hayInv = inv.Length > 0;
        var u = s.UsuarioId;
        var roles = s.Roles;
        var ahora = s.Ahora;
        if (!conExplicitos)
            return q.Where(e =>
                ((e.NivelAcceso != NivelesAcceso.Restringido || rest) && (
                    e.CreadoPor == u || e.ResponsableId == u
                    || (hayPrestamos && prest.Contains(e.Id))
                    || e.Documentos.Any(d => d.CreadoPor == u || (hayInv && inv.Contains(d.Id))
                        || d.Distribuciones.Any(x => x.Estado != EstadoDistribucion.Devuelta && x.UsuarioDestinoId == u))))
                || (todaUnidad && e.UnidadId != null && unidades.Contains(e.UnidadId.Value)));

        return q.Where(e =>
            !e.Permisos.Any(p => p.Negado && (p.VenceEn == null || p.VenceEn > ahora)
                && (p.UsuarioId == u || (p.UnidadId != null && unidades.Contains(p.UnidadId.Value)) || (p.RolId != null && roles.Contains(p.RolId.Value))))
            && (
                ((e.NivelAcceso != NivelesAcceso.Restringido || rest) && (
                    e.CreadoPor == u || e.ResponsableId == u
                    || (hayPrestamos && prest.Contains(e.Id))
                    || e.Documentos.Any(d => d.CreadoPor == u || (hayInv && inv.Contains(d.Id))
                        || d.Distribuciones.Any(x => x.Estado != EstadoDistribucion.Devuelta && x.UsuarioDestinoId == u))
                    || e.Permisos.Any(p => !p.Negado && (p.VenceEn == null || p.VenceEn > ahora)
                        && (p.UsuarioId == u || (p.UnidadId != null && unidades.Contains(p.UnidadId.Value)) || (p.RolId != null && roles.Contains(p.RolId.Value))))))
                || (todaUnidad && e.UnidadId != null && unidades.Contains(e.UnidadId.Value))));
    }

    /// <summary>Entradas explícitas vigentes que aplican a la persona sobre el documento (y su expediente, si hereda).</summary>
    private async Task<List<PermisoRecurso>> EntradasAsync(Solicitante s, Guid? documentoId, Guid? expedienteId, CancellationToken ct)
    {
        var u = s.UsuarioId; var unidades = s.Unidades; var roles = s.Roles; var ahora = s.Ahora;
        return await db.PermisosRecurso.AsNoTracking()
            .Where(p => ((documentoId != null && p.DocumentoId == documentoId) || (expedienteId != null && p.ExpedienteId == expedienteId))
                && (p.VenceEn == null || p.VenceEn > ahora)
                && (p.UsuarioId == u || (p.UnidadId != null && unidades.Contains(p.UnidadId.Value)) || (p.RolId != null && roles.Contains(p.RolId.Value))))
            .ToListAsync(ct);
    }

    /// <summary>Nivel efectivo de la persona sobre un documento (Ninguno si no existe o no lo puede ver).</summary>
    public async Task<NivelPermiso> NivelDocumentoAsync(Solicitante s, Guid documentoId, CancellationToken ct)
    {
        var d = await db.Documentos.AsNoTracking().Where(x => x.Id == documentoId)
            .Select(x => new { x.CreadoPor, x.UnidadId, x.NivelAcceso, x.ExpedienteId, x.HeredaPermisos, x.TipoDocumental }).FirstOrDefaultAsync(ct);
        if (d is null) return NivelPermiso.Ninguno;
        var abac = await Filtrar(db.Documentos.AsNoTracking().Where(x => x.Id == documentoId), s, conExplicitos: false).AnyAsync(ct);
        var entradas = await EntradasAsync(s, documentoId, d.HeredaPermisos ? d.ExpedienteId : null, ct);
        return Combinar(abac, d.CreadoPor == s.UsuarioId, d.UnidadId is { } ud && s.Unidades.Contains(ud) && s.Permisos.Contains(Permisos.DocumentosUnidad),
            d.NivelAcceso == NivelesAcceso.Restringido && !s.Permisos.Contains(Permisos.DocumentosRestringidos),
            entradas.Select(e => (e.Nivel, e.Negado)).Concat(s.PorTipoDe(d.TipoDocumental, d.UnidadId).Select(a => (a.Nivel, false))),
            s.Permisos.Contains(Permisos.AccesosGestionarTodos));
    }

    /// <summary>Nivel efectivo de la persona sobre un expediente.</summary>
    public async Task<NivelPermiso> NivelExpedienteAsync(Solicitante s, Guid expedienteId, CancellationToken ct)
    {
        var e = await db.Expedientes.AsNoTracking().Where(x => x.Id == expedienteId)
            .Select(x => new { x.CreadoPor, x.ResponsableId, x.UnidadId, x.NivelAcceso }).FirstOrDefaultAsync(ct);
        if (e is null) return NivelPermiso.Ninguno;
        var abac = await Filtrar(db.Expedientes.AsNoTracking().Where(x => x.Id == expedienteId), s, conExplicitos: false).AnyAsync(ct);
        var entradas = await EntradasAsync(s, null, expedienteId, ct);
        return Combinar(abac, e.CreadoPor == s.UsuarioId || e.ResponsableId == s.UsuarioId, e.UnidadId is { } ue && s.Unidades.Contains(ue) && s.Permisos.Contains(Permisos.DocumentosUnidad),
            e.NivelAcceso == NivelesAcceso.Restringido && !s.Permisos.Contains(Permisos.DocumentosRestringidos),
            entradas.Select(x => (x.Nivel, x.Negado)), s.Permisos.Contains(Permisos.AccesosGestionarTodos));
    }

    /// <summary>
    /// Reglas de combinación (puras, probadas por separado):
    /// la negación explícita gana; visible por atributos → Descargar; su unidad → Editar; quien lo creó o es responsable →
    /// Administrar; los permisos explícitos elevan al mayor nivel otorgado; los restringidos exigen su permiso global; quien
    /// tiene accesos.gestionar_todos administra todo lo que puede ver.
    /// </summary>
    public static NivelPermiso Combinar(bool visiblePorAtributos, bool esPropietario, bool mismaUnidad, bool restringidoSinPermiso,
        IEnumerable<(NivelPermiso Nivel, bool Negado)> explicitos, bool gestionaTodos)
    {
        var lista = explicitos.ToList();
        if (lista.Any(e => e.Negado)) return NivelPermiso.Ninguno;
        var nivel = visiblePorAtributos ? NivelPermiso.Descargar : NivelPermiso.Ninguno;
        if (!restringidoSinPermiso)
        {
            if (mismaUnidad) nivel = Max(nivel, NivelPermiso.Editar);
            if (esPropietario) nivel = NivelPermiso.Administrar;
            foreach (var e in lista) nivel = Max(nivel, e.Nivel);
        }
        if (gestionaTodos && nivel >= NivelPermiso.Ver) nivel = NivelPermiso.Administrar;
        return nivel;
    }

    private static NivelPermiso Max(NivelPermiso a, NivelPermiso b) => a >= b ? a : b;

    /// <summary>¿Puede registrar con este nivel? Nadie clasifica por encima de lo que puede ver.</summary>
    public static bool PuedeClasificar(string nivel, Solicitante s) => nivel switch
    {
        NivelesAcceso.Restringido => s.Permisos.Contains(Permisos.DocumentosRestringidos),
        _ => true,
    };
}