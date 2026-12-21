using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>
/// Libro de actas electrónico legalizado (art. 22 e Ley General de Control Interno; NTN-006 5.2.2 y 5.4): la Auditoría Interna
/// abre cada tomo con su razón de apertura y lo cierra con la razón de cierre y el índice electrónico, que guarda la huella
/// SHA-256 de cada acta asentada. También emite las certificaciones de acuerdos que expide la Secretaría.
/// </summary>
public static class LibrosActasApi
{
    public sealed record SolicitudLibro([MaxLength(1000)] string? Observaciones);

    /// <param name="Anio">Año que agrupa el tomo (por omisión, el actual; puede ser el anterior para asentar actas atrasadas).</param>
    /// <param name="TomoInicial">Solo en el primer tomo electrónico del órgano: continúa la numeración de los tomos en papel.</param>
    public sealed record SolicitudApertura([MaxLength(1000)] string? Observaciones, int? Anio, [Range(1, 9999)] int? TomoInicial);

    /// <param name="Confirmar">Cierra aunque queden actas del año sin asentar (se asentarán en el tomo siguiente).</param>
    public sealed record SolicitudCierre([MaxLength(1000)] string? Observaciones, bool Confirmar);

    public sealed record SolicitudNota(TipoNotaAsiento Tipo, [Required, MaxLength(2000)] string Texto);

    public sealed record SolicitudReposicion([Required, MaxLength(2000)] string Texto);

    public sealed record SolicitudCertificacion([MaxLength(300)] string? Destino);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/acuerdos").WithTags("Acuerdos · Actas");
        g.MapGet("/libros", Listar).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/organos/{id:guid}/libros", Abrir).RequierePermiso(Permisos.AcuerdosVer);
        g.MapGet("/libros/{lid:guid}", Ver).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/libros/{lid:guid}/cerrar", Cerrar).RequierePermiso(Permisos.AcuerdosVer);
        g.MapGet("/libros/{lid:guid}/verificar", Verificar).RequierePermiso(Permisos.AcuerdosVer);
        g.MapGet("/libros/{lid:guid}/indice.pdf", IndicePdf).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/libros/{lid:guid}/asentar", AsentarPendientes).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/libros/{lid:guid}/asientos/{numero:int}/notas", Anotar).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/libros/{lid:guid}/reposicion", Reponer).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/{id:guid}/certificacion", Certificar).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
    }

    /// <summary>
    /// Legaliza (abre y cierra tomos) la Auditoría Interna: quien tiene el permiso de auditar acuerdos o el rol de Auditoría
    /// en el órgano. La administración del módulo no legaliza: la competencia es de la auditoría.
    /// </summary>
    private static async Task<bool> LegalizaAsync(SgdiDbContext db, ControlAccesoDocumentos acceso, Guid usuarioId, Guid organoId, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(usuarioId, ct);
        return sol.Permisos.Contains(Permisos.AcuerdosAuditar)
            || await db.MiembrosOrgano.AnyAsync(m => m.OrganoId == organoId && m.UsuarioId == usuarioId && m.Activo && m.Rol == RolOrgano.Auditoria, ct);
    }

    private static bool Ve(AmbitoAcuerdos amb, Guid organoId) => amb.Total || amb.Admin || amb.OrganosMiembro.Contains(organoId);

    private static async Task<IResult> Listar(Guid? organoId, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, yo, ct);
        var organos = (await db.OrganosColegiados.AsNoTracking().OrderBy(o => o.Nombre).ToListAsync(ct)).Where(o => Ve(amb, o.Id)).ToList();
        var ids = organos.Select(o => o.Id).ToList();
        var q = db.LibrosActas.AsNoTracking().Where(l => ids.Contains(l.OrganoId));
        if (organoId is { } filtro) q = q.Where(l => l.OrganoId == filtro);
        var libros = await q.OrderByDescending(l => l.AperturaEn).ToListAsync(ct);
        var lids = libros.Select(l => l.Id).ToList();
        var cuentas = await db.AsientosLibro.AsNoTracking().Where(a => lids.Contains(a.LibroId)).GroupBy(a => a.LibroId).Select(x => new { x.Key, n = x.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.n, ct);
        var porAsentar = await db.SesionesOrgano.AsNoTracking().Where(s => ids.Contains(s.OrganoId) && s.EstadoActa == EstadoActaSesion.Firmada)
            .GroupBy(s => s.OrganoId).Select(x => new { x.Key, n = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        var legaliza = new Dictionary<Guid, bool>();
        foreach (var o in organos) legaliza[o.Id] = await LegalizaAsync(db, acceso, yo, o.Id, ct);
        var firmas = new Dictionary<Guid, (bool Apertura, bool Cierre)>();
        foreach (var l in libros) firmas[l.Id] = (await actas.AperturaFirmadaAsync(l, ct), await actas.CierreFirmadoAsync(l, ct));
        var anio = actas.Ahora().ToOffset(TimeSpan.FromHours(-6)).Year;
        return Results.Ok(new
        {
            organos = organos.Select(o => new
            {
                o.Id, o.Codigo, o.Nombre, legaliza = legaliza[o.Id], abierto = libros.Any(l => l.OrganoId == o.Id && l.Estado == EstadoLibro.Abierto),
                porAsentar = porAsentar.GetValueOrDefault(o.Id), tieneTomos = libros.Any(l => l.OrganoId == o.Id),
            }),
            libros = libros.Select(l => new
            {
                l.Id, l.OrganoId, organo = organos.First(o => o.Id == l.OrganoId).Nombre, l.Tomo, l.Anio, l.Estado, l.AperturaEn, l.AperturaDocumentoId, l.CierreEn,
                l.CierreDocumentoId, l.IndiceDocumentoId, l.HuellaIndice, l.Observaciones, asientos = cuentas.GetValueOrDefault(l.Id),
                aperturaFirmada = firmas[l.Id].Apertura, cierreFirmado = firmas[l.Id].Cierre, deAnioAnterior = l.Estado == EstadoLibro.Abierto && l.Anio < anio,
                l.VerificadoEn, l.VerificacionAlteradas, l.VerificacionSinLeer,
            }),
            anio,
        });
    }

    private static async Task<IResult> Abrir(Guid id, SolicitudApertura s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var o = await db.OrganosColegiados.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (o is null) return Respuestas.NoEncontrado("El órgano");
        if (!await LegalizaAsync(db, acceso, yo, id, ct)) return Respuestas.Error("La apertura de libros de actas corresponde a la Auditoría Interna (art. 22 e Ley General de Control Interno).", 403);
        if (await db.LibrosActas.AnyAsync(l => l.OrganoId == id && l.Estado == EstadoLibro.Abierto, ct))
            return Respuestas.Error("El órgano ya tiene un tomo abierto: ciérrelo antes de abrir el siguiente.", 409);
        var ultimo = await db.LibrosActas.AsNoTracking().Where(l => l.OrganoId == id).OrderByDescending(l => l.Tomo).FirstOrDefaultAsync(ct);
        if (s.TomoInicial is not null && ultimo is not null)
            return Respuestas.Validacion("tomoInicial", "El número de tomo inicial solo se indica en el primer tomo electrónico del órgano; los siguientes continúan solos.");
        var tomo = ultimo is null ? s.TomoInicial ?? 1 : ultimo.Tomo + 1;
        var ahora = actas.Ahora();
        var anioActual = ahora.ToOffset(TimeSpan.FromHours(-6)).Year;
        var anio = s.Anio ?? anioActual;
        if (anio > anioActual || anio < anioActual - 1) return Respuestas.Validacion("anio", $"El tomo se abre para el año {anioActual} o, si quedaron actas atrasadas, para el {anioActual - 1}.");
        if (ultimo is not null && anio < ultimo.Anio) return Respuestas.Validacion("anio", $"Ya hay un tomo del {ultimo.Anio}: no se abre uno de un año anterior.");
        var auditor = await db.Usuarios.AsNoTracking().FirstAsync(u => u.Id == yo, ct);
        var observaciones = string.IsNullOrWhiteSpace(s.Observaciones) ? null : s.Observaciones.Trim();
        if (ultimo is null && tomo > 1)
            observaciones = $"Continúa la numeración de los {tomo - 1} tomos anteriores del libro de actas en soporte papel.{(observaciones is null ? "" : " " + observaciones)}";
        var libro = new LibroActas
        {
            OrganoId = id, Tomo = tomo, Anio = anio, Estado = EstadoLibro.Abierto, AperturaEn = ahora, AperturaPorId = yo, Observaciones = observaciones,
        };
        var pdf = DocumentosActas.RazonApertura(await actas.MarcaAsync(ct), o.Nombre, libro, auditor.NombreCompleto, libro.Observaciones);
        var doc = await actas.GuardarPdfAsync(pdf, $"Razón de apertura del libro de actas del {o.Nombre}, tomo {tomo}", "LIB",
            $"Razón de apertura del tomo {tomo} del libro de actas electrónico del {o.Nombre}.", $"razon-apertura-{o.Codigo}-tomo-{tomo}.pdf", null, auditor.UnidadId, yo,
            false, null, NivelesAcceso.Interno, ct);
        libro.AperturaDocumentoId = doc.Id;
        db.LibrosActas.Add(libro);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "libro_actas.apertura", Severidad: SeveridadEvento.Alta,
            Descripcion: $"La Auditoría Interna abrió el tomo {tomo} del libro de actas del {o.Nombre} (razón de apertura {doc.Codigo}).", EntidadTipo: "LibroActas", EntidadId: libro.Id.ToString()), ct);
        // El tomo recibe actas cuando la Auditoría firme digitalmente la razón de apertura; entonces se asientan las que esperaban.
        return Results.Created($"/api/acuerdos/libros/{libro.Id}", new { libro.Id, libro.Tomo, documentoId = doc.Id });
    }

    private static async Task<(LibroActas? L, OrganoColegiado O, IResult? Error)> CargarAsync(Guid lid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var l = await db.LibrosActas.FirstOrDefaultAsync(x => x.Id == lid, ct);
        if (l is null) return (null, null!, Respuestas.NoEncontrado("El libro"));
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        if (!Ve(amb, l.OrganoId) && !await LegalizaAsync(db, acceso, amb.UsuarioId, l.OrganoId, ct)) return (null, null!, Respuestas.NoEncontrado("El libro"));
        return (l, await db.OrganosColegiados.AsNoTracking().FirstAsync(o => o.Id == l.OrganoId, ct), null);
    }

    private static async Task<IResult> Ver(Guid lid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas, CancellationToken ct)
    {
        var (l, o, error) = await CargarAsync(lid, http, db, acceso, ct);
        if (l is null) return error!;
        var asientos = await (from a in db.AsientosLibro.AsNoTracking()
                              join s in db.SesionesOrgano.AsNoTracking() on a.SesionId equals s.Id
                              join d in db.Documentos.AsNoTracking() on a.DocumentoId equals d.Id
                              where a.LibroId == lid
                              orderby a.Numero
                              select new { a.Numero, a.SesionId, sesion = s.Numero, s.Tipo, s.Fecha, a.DocumentoId, d.Codigo, a.Titulo, a.VersionNumero, a.Huella, asentado = a.CreadoEn, a.Anulado, a.AnuladoEn })
            .ToListAsync(ct);
        var dids = asientos.Select(a => a.DocumentoId).ToList();
        var sellos = await db.SellosArchivo.AsNoTracking().Where(x => dids.Contains(x.DocumentoId)).ToDictionaryAsync(x => x.DocumentoId, x => x.SelloVence, ct);
        return Results.Ok(new
        {
            libro = new
            {
                l.Id, l.Tomo, l.Anio, l.Estado, l.AperturaEn, l.AperturaDocumentoId, l.CierreEn, l.CierreDocumentoId, l.IndiceDocumentoId, l.HuellaIndice, l.Observaciones,
                aperturaFirmada = await actas.AperturaFirmadaAsync(l, ct), cierreFirmado = await actas.CierreFirmadoAsync(l, ct),
                deAnioAnterior = l.Estado == EstadoLibro.Abierto && l.Anio < actas.Ahora().ToOffset(TimeSpan.FromHours(-6)).Year,
                l.VerificadoEn, l.VerificacionAlteradas, l.VerificacionSinLeer,
            },
            organo = new { o.Id, o.Codigo, o.Nombre },
            asientos = asientos.Select(a => new
            {
                a.Numero, a.SesionId, a.sesion, a.Tipo, a.Fecha, a.DocumentoId, a.Codigo, a.Titulo, a.VersionNumero, a.Huella, a.asentado, a.Anulado, a.AnuladoEn,
                selloVence = sellos.TryGetValue(a.DocumentoId, out var sv) ? sv : (DateTimeOffset?)null,
            }),
            notas = await (from n in db.NotasAsiento.AsNoTracking()
                           join d in db.Documentos.AsNoTracking() on n.DocumentoId equals d.Id into dd
                           from d in dd.DefaultIfEmpty()
                           where n.LibroId == lid
                           orderby n.CreadoEn
                           select new { n.Id, asiento = n.AsientoNumero, n.Tipo, n.Texto, n.CreadoEn, n.DocumentoId, codigo = d == null ? null : d.Codigo }).ToListAsync(ct),
            porAsentar = l.Estado == EstadoLibro.Abierto ? await db.SesionesOrgano.CountAsync(x => x.OrganoId == l.OrganoId && x.EstadoActa == EstadoActaSesion.Firmada, ct) : 0,
            pendientesAnio = l.Estado == EstadoLibro.Abierto ? await actas.PendientesDelAnioAsync(l, ct) : 0,
            legaliza = await LegalizaAsync(db, acceso, http.User.IdObligatorio(), l.OrganoId, ct),
        });
    }

    private static async Task<IResult> Verificar(Guid lid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas, IRegistroBitacora bitacora,
        CancellationToken ct)
    {
        var (l, o, error) = await CargarAsync(lid, http, db, acceso, ct);
        if (l is null) return error!;
        var r = await actas.VerificarLibroAsync(l, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "libro_actas.verificacion", Severidad: r.Alteradas > 0 ? SeveridadEvento.Alta : SeveridadEvento.Info,
            Resultado: r.Alteradas > 0 ? ResultadoEvento.Fallo : ResultadoEvento.Exito,
            Descripcion: $"Verificación de integridad del tomo {l.Tomo} del libro de actas del {o.Nombre}: {r.Asientos.Count} actas, {r.Alteradas} alteradas, {r.SinLeer} sin leer" +
                (r.IndiceIntegro == false ? "; el índice de cierre no conserva su huella." : "."),
            EntidadTipo: "LibroActas", EntidadId: l.Id.ToString()), ct);
        return Results.Ok(new
        {
            total = r.Asientos.Count, alteradas = r.Alteradas, sinVerificar = r.SinLeer, indiceIntegro = r.IndiceIntegro, sinSello = r.SinSello, verificadoEn = l.VerificadoEn,
            asientos = r.Asientos.Select(a => new { a.Numero, a.Titulo, a.Integro, a.Anulado }),
        });
    }

    private static async Task<IResult> IndicePdf(Guid lid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas, CancellationToken ct)
    {
        var (l, o, error) = await CargarAsync(lid, http, db, acceso, ct);
        if (l is null) return error!;
        var pdf = DocumentosActas.Indice(await actas.MarcaAsync(ct), o.Nombre, l, await actas.IndiceAsync(l, true, ct), actas.Ahora(), await NotasIndiceAsync(db, l.Id, ct), o.Codigo);
        return Results.File(pdf, "application/pdf", $"indice-{o.Codigo}-tomo-{l.Tomo}.pdf");
    }

    /// <summary>
    /// Cierra el tomo: verifica la integridad de cada acta, emite el índice electrónico (con su huella) y la razón de cierre.
    /// Un acta alterada impide el cierre hasta que la Auditoría lo investigue.
    /// </summary>
    private static async Task<IResult> Cerrar(Guid lid, SolicitudCierre s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (l, o, error) = await CargarAsync(lid, http, db, acceso, ct);
        if (l is null) return error!;
        var yo = http.User.IdObligatorio();
        if (!await LegalizaAsync(db, acceso, yo, l.OrganoId, ct)) return Respuestas.Error("El cierre de libros de actas corresponde a la Auditoría Interna.", 403);
        if (l.Estado == EstadoLibro.Cerrado) return Respuestas.Error("El tomo ya está cerrado.", 409);
        if (!await actas.AperturaFirmadaAsync(l, ct)) return Respuestas.Error("Firme digitalmente la razón de apertura del tomo antes de cerrarlo.", 409);
        var pendientes = await actas.PendientesDelAnioAsync(l, ct);
        if (pendientes > 0 && !s.Confirmar)
            return Respuestas.Error($"Quedan {pendientes} acta(s) de sesiones del {l.Anio} sin asentar (en redacción, aprobación o firma). Si cierra ahora, se asentarán en el tomo siguiente: confirme el cierre.", 409);
        var ahora = actas.Ahora();
        l.Estado = EstadoLibro.Cerrado; l.CierreEn = ahora; l.CierrePorId = yo;
        var indice = await actas.IndiceAsync(l, true, ct);
        if (indice.Any(a => a.Integro == false))
        {
            l.Estado = EstadoLibro.Abierto; l.CierreEn = null; l.CierrePorId = null;
            return Respuestas.Error($"Hay actas cuya huella no coincide con la registrada (asientos {string.Join(", ", indice.Where(a => a.Integro == false).Select(a => a.Numero))}). " +
                "El tomo no se cierra hasta aclarar la alteración.", 409);
        }
        var marca = await actas.MarcaAsync(ct);
        var auditor = await db.Usuarios.AsNoTracking().FirstAsync(u => u.Id == yo, ct);
        var pdfIndice = DocumentosActas.Indice(marca, o.Nombre, l, indice, ahora, await NotasIndiceAsync(db, l.Id, ct), o.Codigo);
        var docIndice = await actas.GuardarPdfAsync(pdfIndice, $"Índice electrónico del libro de actas del {o.Nombre}, tomo {l.Tomo}", "IDX",
            $"Índice electrónico del tomo {l.Tomo} ({indice.Count} actas).", $"indice-{o.Codigo}-tomo-{l.Tomo}.pdf", null, auditor.UnidadId, yo, true,
            await actas.CodigoVerificacionAsync(ct), NivelesAcceso.Interno, ct);
        // Huella del archivo guardado (ya con el sello institucional, si lo hay): la que cita la razón de cierre y la que se verifica.
        var huella = await db.Versiones.AsNoTracking().Where(v => v.DocumentoId == docIndice.Id && v.Numero == 1).Select(v => v.HuellaSha256).FirstAsync(ct);
        var pdfCierre = DocumentosActas.RazonCierre(marca, o.Nombre, l, indice.Count, huella, auditor.NombreCompleto, string.IsNullOrWhiteSpace(s.Observaciones) ? null : s.Observaciones.Trim());
        var docCierre = await actas.GuardarPdfAsync(pdfCierre, $"Razón de cierre del libro de actas del {o.Nombre}, tomo {l.Tomo}", "LIB",
            $"Razón de cierre del tomo {l.Tomo} del libro de actas electrónico del {o.Nombre}.", $"razon-cierre-{o.Codigo}-tomo-{l.Tomo}.pdf", null, auditor.UnidadId, yo,
            false, null, NivelesAcceso.Interno, ct);
        l.IndiceDocumentoId = docIndice.Id; l.CierreDocumentoId = docCierre.Id; l.HuellaIndice = huella;
        if (!string.IsNullOrWhiteSpace(s.Observaciones)) l.Observaciones = s.Observaciones.Trim();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "libro_actas.cierre", Severidad: SeveridadEvento.Alta,
            Descripcion: $"La Auditoría Interna cerró el tomo {l.Tomo} del libro de actas del {o.Nombre} con {indice.Count} actas; índice SHA-256 {huella}" +
                (pendientes > 0 ? $"; quedaron {pendientes} acta(s) del {l.Anio} por asentar en el tomo siguiente." : "."),
            EntidadTipo: "LibroActas", EntidadId: l.Id.ToString()), ct);
        return Results.Ok(new { indiceDocumentoId = docIndice.Id, cierreDocumentoId = docCierre.Id, huella, asientos = indice.Count });
    }

    private static async Task<List<NotaIndice>> NotasIndiceAsync(SgdiDbContext db, Guid libroId, CancellationToken ct)
        => (await (from n in db.NotasAsiento.AsNoTracking()
                   join d in db.Documentos.AsNoTracking() on n.DocumentoId equals d.Id into dd
                   from d in dd.DefaultIfEmpty()
                   where n.LibroId == libroId
                   orderby n.CreadoEn
                   select new { n.AsientoNumero, n.Tipo, n.Texto, n.CreadoEn, codigo = d == null ? null : d.Codigo }).ToListAsync(ct))
            .Select(n => new NotaIndice(n.AsientoNumero, n.Tipo, n.Texto, n.CreadoEn, n.codigo)).ToList();

    /// <summary>Asienta las actas firmadas que esperaban: se usa cuando la Auditoría acaba de firmar la razón de apertura.</summary>
    private static async Task<IResult> AsentarPendientes(Guid lid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas, CancellationToken ct)
    {
        var (l, _, error) = await CargarAsync(lid, http, db, acceso, ct);
        if (l is null) return error!;
        if (l.Estado != EstadoLibro.Abierto) return Respuestas.Error("El tomo está cerrado.", 409);
        if (!await actas.AperturaFirmadaAsync(l, ct)) return Respuestas.Error("La razón de apertura aún no está firmada digitalmente por la Auditoría Interna.", 409);
        var asentadas = await actas.AsentarPendientesAsync(l.OrganoId, http.User.IdObligatorio(), ct);
        var quedan = await db.SesionesOrgano.CountAsync(x => x.OrganoId == l.OrganoId && x.EstadoActa == EstadoActaSesion.Firmada, ct);
        return Results.Ok(new { asentadas, quedan });
    }

    /// <summary>
    /// Razón de corrección o de anulación de un asiento (NTN-006 5.3.7). La corrección no toca el acta; la anulación marca el asiento, que sigue en el índice,
    /// y devuelve el acta a «firmada» para que se asiente de nuevo.
    /// </summary>
    private static async Task<IResult> Anotar(Guid lid, int numero, SolicitudNota s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (l, o, error) = await CargarAsync(lid, http, db, acceso, ct);
        if (l is null) return error!;
        var yo = http.User.IdObligatorio();
        if (!await LegalizaAsync(db, acceso, yo, l.OrganoId, ct)) return Respuestas.Error("Las razones de corrección y de anulación las consigna la Auditoría Interna.", 403);
        if (s.Tipo == TipoNotaAsiento.Reposicion) return Respuestas.Validacion("tipo", "La reposición se consigna sobre todo el tomo, no sobre un asiento.");
        var a = await db.AsientosLibro.FirstOrDefaultAsync(x => x.LibroId == lid && x.Numero == numero, ct);
        if (a is null) return Respuestas.NoEncontrado("El asiento");
        if (a.Anulado) return Respuestas.Error("El asiento ya está anulado.", 409);
        var texto = s.Texto.Trim();
        if (texto.Length < 10) return Respuestas.Validacion("texto", "Explique el motivo o la corrección (al menos 10 caracteres).");
        var ahora = actas.Ahora();
        var auditor = await db.Usuarios.AsNoTracking().FirstAsync(u => u.Id == yo, ct);
        var anulacion = s.Tipo == TipoNotaAsiento.Anulacion;
        var pdf = DocumentosActas.RazonNota(await actas.MarcaAsync(ct), o.Nombre, l, numero, a.Titulo, a.Huella, s.Tipo, texto, ahora, auditor.NombreCompleto);
        var nombre = anulacion ? "anulación" : "corrección";
        var doc = await actas.GuardarPdfAsync(pdf, $"Razón de {nombre} del asiento {numero}, tomo {l.Tomo} del libro de actas del {o.Nombre}", "LIB",
            $"Razón de {nombre} del asiento {numero} del tomo {l.Tomo}.", $"razon-{(anulacion ? "anulacion" : "correccion")}-{o.Codigo}-tomo-{l.Tomo}-asiento-{numero}.pdf", null,
            auditor.UnidadId, yo, false, null, NivelesAcceso.Interno, ct);
        db.NotasAsiento.Add(new NotaAsiento { LibroId = lid, AsientoNumero = numero, Tipo = s.Tipo, Texto = texto, DocumentoId = doc.Id, PorId = yo });
        if (anulacion)
        {
            a.Anulado = true; a.AnuladoEn = ahora;
            var sesion = await db.SesionesOrgano.FirstOrDefaultAsync(x => x.Id == a.SesionId, ct);
            if (sesion is not null && sesion.LibroId == lid && sesion.Asiento == numero)
            {
                sesion.EstadoActa = EstadoActaSesion.Firmada; sesion.LibroId = null; sesion.Asiento = null;
            }
        }
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, anulacion ? "libro_actas.anulacion" : "libro_actas.correccion", Severidad: SeveridadEvento.Alta,
            Descripcion: $"La Auditoría Interna consignó la razón de {nombre} del asiento {numero} del tomo {l.Tomo} del libro de actas del {o.Nombre} (documento {doc.Codigo}).",
            EntidadTipo: "LibroActas", EntidadId: l.Id.ToString()), ct);
        return Results.Ok(new { documentoId = doc.Id, doc.Codigo });
    }

    /// <summary>
    /// Razón de reposición del tomo, si se pierde o se daña (modelo del libro en papel). Verifica cada acta, consigna cuáles conservan su huella
    /// y cuáles quedan sin reponer, y emite un índice repuesto. No altera los asientos: las actas dañadas se restituyen desde el respaldo y se verifican de nuevo.
    /// </summary>
    private static async Task<IResult> Reponer(Guid lid, SolicitudReposicion s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (l, o, error) = await CargarAsync(lid, http, db, acceso, ct);
        if (l is null) return error!;
        var yo = http.User.IdObligatorio();
        if (!await LegalizaAsync(db, acceso, yo, l.OrganoId, ct)) return Respuestas.Error("La reposición de un tomo la consigna la Auditoría Interna.", 403);
        var texto = s.Texto.Trim();
        if (texto.Length < 10) return Respuestas.Validacion("texto", "Explique el motivo de la reposición (al menos 10 caracteres).");
        var r = await actas.VerificarLibroAsync(l, ct);
        var ahora = actas.Ahora();
        var marca = await actas.MarcaAsync(ct);
        var auditor = await db.Usuarios.AsNoTracking().FirstAsync(u => u.Id == yo, ct);
        var notas = await NotasIndiceAsync(db, l.Id, ct);
        notas.Add(new NotaIndice(0, TipoNotaAsiento.Reposicion, texto, ahora, null));
        var identificador = DocumentosActas.IdentificadorIndice(o.Codigo, l, ahora, repuesto: true);
        var pdf = DocumentosActas.RazonReposicion(marca, o.Nombre, l, r.Asientos, texto, ahora, auditor.NombreCompleto, identificador);
        var doc = await actas.GuardarPdfAsync(pdf, $"Razón de reposición del tomo {l.Tomo} del libro de actas del {o.Nombre}", "LIB",
            $"Razón de reposición del tomo {l.Tomo} del libro de actas electrónico del {o.Nombre}.", $"razon-reposicion-{o.Codigo}-tomo-{l.Tomo}.pdf", null,
            auditor.UnidadId, yo, false, null, NivelesAcceso.Interno, ct);
        var pdfIndice = DocumentosActas.Indice(marca, o.Nombre, l, r.Asientos, ahora, notas, o.Codigo, repuesto: true);
        var docIndice = await actas.GuardarPdfAsync(pdfIndice, $"Índice repuesto del libro de actas del {o.Nombre}, tomo {l.Tomo}", "IDX",
            $"Índice repuesto del tomo {l.Tomo} ({identificador}).", $"indice-repuesto-{o.Codigo}-tomo-{l.Tomo}.pdf", null, auditor.UnidadId, yo, true,
            await actas.CodigoVerificacionAsync(ct), NivelesAcceso.Interno, ct);
        db.NotasAsiento.Add(new NotaAsiento { LibroId = lid, AsientoNumero = 0, Tipo = TipoNotaAsiento.Reposicion, Texto = texto, DocumentoId = doc.Id, PorId = yo });
        await db.SaveChangesAsync(ct);
        var danadas = r.Asientos.Count(a => !a.Anulado && a.Integro != true);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "libro_actas.reposicion", Severidad: SeveridadEvento.Alta,
            Resultado: danadas > 0 ? ResultadoEvento.Fallo : ResultadoEvento.Exito,
            Descripcion: $"La Auditoría Interna consignó la reposición del tomo {l.Tomo} del libro de actas del {o.Nombre} (razón {doc.Codigo}, índice {docIndice.Codigo}); " +
                $"{danadas} acta(s) quedan sin reponer.",
            EntidadTipo: "LibroActas", EntidadId: l.Id.ToString()), ct);
        return Results.Ok(new { documentoId = doc.Id, doc.Codigo, indiceDocumentoId = docIndice.Id, sinReponer = danadas });
    }

    /// <summary>Certificación de un acuerdo, firmada con el sello del sistema, con su estado de firmeza y el del acta.</summary>
    private static async Task<IResult> Certificar(Guid id, SolicitudCertificacion c, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        var a = await db.Acuerdos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return Respuestas.NoEncontrado("El acuerdo");
        if (!amb.EsSecretaria(a.OrganoId)) return Respuestas.Error("Las certificaciones las expide la Secretaría del órgano.", 403);
        if (a.Estado == EstadoAcuerdo.Borrador) return Respuestas.Error("Un borrador no se certifica.", 409);
        var o = await db.OrganosColegiados.AsNoTracking().FirstAsync(x => x.Id == a.OrganoId, ct);
        var s = await db.SesionesOrgano.AsNoTracking().FirstAsync(x => x.Id == a.SesionId, ct);
        var votacion = (await actas.VotacionesAsync(s.Id, ct)).Where(v => v.Acta.NumeroAcuerdo == a.Numero).Select(v => v.Acta).FirstOrDefault();
        var usuario = await db.Usuarios.AsNoTracking().FirstAsync(u => u.Id == amb.UsuarioId, ct);
        var codigo = await actas.CodigoVerificacionAsync(ct);
        var pdf = DocumentosActas.Certificacion(await actas.MarcaAsync(ct), o.Nombre, s, a, votacion, s.ActaAprobada, string.IsNullOrWhiteSpace(c.Destino) ? null : c.Destino.Trim(),
            usuario.NombreCompleto, actas.Ahora(), codigo, await actas.UrlVerificacionAsync(ct));
        var doc = await actas.GuardarPdfAsync(pdf, $"Certificación del acuerdo {a.Numero}", "CER", $"Certificación del acuerdo {a.Numero}: {a.Titulo}",
            $"certificacion-{a.Numero}.pdf", a.ExpedienteId ?? s.ExpedienteId, o.UnidadSecretariaId, amb.UsuarioId, true, codigo, a.NivelAcceso, ct);
        db.VinculosAcuerdo.Add(new VinculoAcuerdo { AcuerdoId = a.Id, DocumentoId = doc.Id, Relacion = RelacionVinculo.Certificacion, VinculadoPorId = amb.UsuarioId });
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.certificacion", Severidad: SeveridadEvento.Media,
            Descripcion: $"Se certificó el acuerdo {a.Numero}{(string.IsNullOrWhiteSpace(c.Destino) ? "" : $" a solicitud de {c.Destino.Trim()}")} (documento {doc.Codigo}).",
            EntidadTipo: "Acuerdo", EntidadId: a.Id.ToString()), ct);
        return Results.Ok(new { documentoId = doc.Id, doc.Codigo });
    }
}
