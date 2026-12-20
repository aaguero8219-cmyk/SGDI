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

    private static async Task<IResult> Listar(Guid? organoId, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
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
        return Results.Ok(new
        {
            organos = organos.Select(o => new
            {
                o.Id, o.Codigo, o.Nombre, legaliza = legaliza[o.Id], abierto = libros.Any(l => l.OrganoId == o.Id && l.Estado == EstadoLibro.Abierto),
                porAsentar = porAsentar.GetValueOrDefault(o.Id),
            }),
            libros = libros.Select(l => new
            {
                l.Id, l.OrganoId, organo = organos.First(o => o.Id == l.OrganoId).Nombre, l.Tomo, l.Anio, l.Estado, l.AperturaEn, l.AperturaDocumentoId, l.CierreEn,
                l.CierreDocumentoId, l.IndiceDocumentoId, l.HuellaIndice, l.Observaciones, asientos = cuentas.GetValueOrDefault(l.Id),
            }),
        });
    }

    private static async Task<IResult> Abrir(Guid id, SolicitudLibro s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var o = await db.OrganosColegiados.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (o is null) return Respuestas.NoEncontrado("El órgano");
        if (!await LegalizaAsync(db, acceso, yo, id, ct)) return Respuestas.Error("La apertura de libros de actas corresponde a la Auditoría Interna (art. 22 e Ley General de Control Interno).", 403);
        if (await db.LibrosActas.AnyAsync(l => l.OrganoId == id && l.Estado == EstadoLibro.Abierto, ct))
            return Respuestas.Error("El órgano ya tiene un tomo abierto: ciérrelo antes de abrir el siguiente.", 409);
        var tomo = (await db.LibrosActas.Where(l => l.OrganoId == id).MaxAsync(l => (int?)l.Tomo, ct) ?? 0) + 1;
        var ahora = actas.Ahora();
        var auditor = await db.Usuarios.AsNoTracking().FirstAsync(u => u.Id == yo, ct);
        var libro = new LibroActas
        {
            OrganoId = id, Tomo = tomo, Anio = ahora.ToOffset(TimeSpan.FromHours(-6)).Year, Estado = EstadoLibro.Abierto, AperturaEn = ahora, AperturaPorId = yo,
            Observaciones = string.IsNullOrWhiteSpace(s.Observaciones) ? null : s.Observaciones.Trim(),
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
        // Las actas ya firmadas que esperaban un tomo abierto se asientan ahora, en orden.
        var asentadas = 0;
        foreach (var x in await db.SesionesOrgano.Where(y => y.OrganoId == id && y.EstadoActa == EstadoActaSesion.Firmada).OrderBy(y => y.Fecha).ThenBy(y => y.Consecutivo).ToListAsync(ct))
            if (await actas.AsentarAsync(x, yo, ct) is null) asentadas++;
        return Results.Created($"/api/acuerdos/libros/{libro.Id}", new { libro.Id, libro.Tomo, documentoId = doc.Id, asentadas });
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
                              select new { a.Numero, a.SesionId, sesion = s.Numero, s.Tipo, s.Fecha, a.DocumentoId, d.Codigo, a.Titulo, a.VersionNumero, a.Huella, asentado = a.CreadoEn })
            .ToListAsync(ct);
        return Results.Ok(new
        {
            libro = new { l.Id, l.Tomo, l.Anio, l.Estado, l.AperturaEn, l.AperturaDocumentoId, l.CierreEn, l.CierreDocumentoId, l.IndiceDocumentoId, l.HuellaIndice, l.Observaciones },
            organo = new { o.Id, o.Codigo, o.Nombre },
            asientos,
            legaliza = await LegalizaAsync(db, acceso, http.User.IdObligatorio(), l.OrganoId, ct),
        });
    }

    private static async Task<IResult> Verificar(Guid lid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas, IRegistroBitacora bitacora,
        CancellationToken ct)
    {
        var (l, o, error) = await CargarAsync(lid, http, db, acceso, ct);
        if (l is null) return error!;
        var indice = await actas.IndiceAsync(l, true, ct);
        var alteradas = indice.Count(a => a.Integro == false);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "libro_actas.verificacion", Severidad: alteradas > 0 ? SeveridadEvento.Alta : SeveridadEvento.Info,
            Resultado: alteradas > 0 ? ResultadoEvento.Fallo : ResultadoEvento.Exito,
            Descripcion: $"Verificación de integridad del tomo {l.Tomo} del libro de actas del {o.Nombre}: {indice.Count} actas, {alteradas} alteradas.",
            EntidadTipo: "LibroActas", EntidadId: l.Id.ToString()), ct);
        return Results.Ok(new { total = indice.Count, alteradas, sinVerificar = indice.Count(a => a.Integro is null), asientos = indice.Select(a => new { a.Numero, a.Titulo, a.Integro }) });
    }

    private static async Task<IResult> IndicePdf(Guid lid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas, CancellationToken ct)
    {
        var (l, o, error) = await CargarAsync(lid, http, db, acceso, ct);
        if (l is null) return error!;
        var pdf = DocumentosActas.Indice(await actas.MarcaAsync(ct), o.Nombre, l, await actas.IndiceAsync(l, true, ct), actas.Ahora());
        return Results.File(pdf, "application/pdf", $"indice-{o.Codigo}-tomo-{l.Tomo}.pdf");
    }

    /// <summary>
    /// Cierra el tomo: verifica la integridad de cada acta, emite el índice electrónico (con su huella) y la razón de cierre.
    /// Un acta alterada impide el cierre hasta que la Auditoría lo investigue.
    /// </summary>
    private static async Task<IResult> Cerrar(Guid lid, SolicitudLibro s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (l, o, error) = await CargarAsync(lid, http, db, acceso, ct);
        if (l is null) return error!;
        var yo = http.User.IdObligatorio();
        if (!await LegalizaAsync(db, acceso, yo, l.OrganoId, ct)) return Respuestas.Error("El cierre de libros de actas corresponde a la Auditoría Interna.", 403);
        if (l.Estado == EstadoLibro.Cerrado) return Respuestas.Error("El tomo ya está cerrado.", 409);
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
        var pdfIndice = DocumentosActas.Indice(marca, o.Nombre, l, indice, ahora);
        var huella = Convert.ToHexStringLower(SHA256.HashData(pdfIndice));
        var docIndice = await actas.GuardarPdfAsync(pdfIndice, $"Índice electrónico del libro de actas del {o.Nombre}, tomo {l.Tomo}", "IDX",
            $"Índice electrónico del tomo {l.Tomo} ({indice.Count} actas).", $"indice-{o.Codigo}-tomo-{l.Tomo}.pdf", null, auditor.UnidadId, yo, true,
            await actas.CodigoVerificacionAsync(ct), NivelesAcceso.Interno, ct);
        var pdfCierre = DocumentosActas.RazonCierre(marca, o.Nombre, l, indice.Count, huella, auditor.NombreCompleto, string.IsNullOrWhiteSpace(s.Observaciones) ? null : s.Observaciones.Trim());
        var docCierre = await actas.GuardarPdfAsync(pdfCierre, $"Razón de cierre del libro de actas del {o.Nombre}, tomo {l.Tomo}", "LIB",
            $"Razón de cierre del tomo {l.Tomo} del libro de actas electrónico del {o.Nombre}.", $"razon-cierre-{o.Codigo}-tomo-{l.Tomo}.pdf", null, auditor.UnidadId, yo,
            false, null, NivelesAcceso.Interno, ct);
        l.IndiceDocumentoId = docIndice.Id; l.CierreDocumentoId = docCierre.Id; l.HuellaIndice = huella;
        if (!string.IsNullOrWhiteSpace(s.Observaciones)) l.Observaciones = s.Observaciones.Trim();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "libro_actas.cierre", Severidad: SeveridadEvento.Alta,
            Descripcion: $"La Auditoría Interna cerró el tomo {l.Tomo} del libro de actas del {o.Nombre} con {indice.Count} actas; índice SHA-256 {huella}.",
            EntidadTipo: "LibroActas", EntidadId: l.Id.ToString()), ct);
        return Results.Ok(new { indiceDocumentoId = docIndice.Id, cierreDocumentoId = docCierre.Id, huella, asientos = indice.Count });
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
