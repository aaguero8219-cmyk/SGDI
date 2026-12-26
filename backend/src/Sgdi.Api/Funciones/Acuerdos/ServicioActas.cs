using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Busqueda;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Firmas;
using Sgdi.Infraestructura.Oficina;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>Estado de la firma del acta por cada persona que debe firmarla.</summary>
public sealed record FirmanteEstado(Guid UsuarioId, string Nombre, string Calidad, bool Firmo);

/// <summary>
/// Operaciones de las sesiones y actas que comparten las API: armado del acta, documentos del expediente de la sesión,
/// firmantes, asiento en el libro legalizado y verificación de integridad.
/// </summary>
public sealed class ServicioActas(SgdiDbContext db, ServicioAlmacenamiento almacenamiento, ServicioFirma firmas, FirmaPades pades, ServicioConsecutivos consecutivos,
    IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, ServicioOficina oficina, ILogger<ServicioActas> log)
{
    public async Task<MarcaActa> MarcaAsync(CancellationToken ct)
        => new(await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "", await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8",
            await parametros.TextoAsync(ClavesParametro.LugarEmision, ct));

    /// <summary>Miembros que votan: activos, no marcados «sin voto» y que no son la Auditoría (que solo observa).</summary>
    public static IQueryable<MiembroOrgano> ConVoto(IQueryable<MiembroOrgano> q, Guid organoId)
        => q.Where(m => m.OrganoId == organoId && m.Activo && !m.SinVoto && m.Rol != RolOrgano.Auditoria);

    public async Task<int> IntegrantesAsync(OrganoColegiado o, CancellationToken ct)
        => ReglasActas.Integrantes(o.Integrantes, await ConVoto(db.MiembrosOrgano.AsNoTracking(), o.Id).CountAsync(ct));

    /// <summary>Miembros presentes con voto (según la asistencia registrada).</summary>
    public async Task<List<Guid>> PresentesConVotoAsync(Guid sesionId, CancellationToken ct)
        => await db.AsistentesSesion.AsNoTracking()
            .Where(a => a.SesionId == sesionId && a.Tipo == TipoAsistente.Miembro && a.Estado == EstadoAsistencia.Presente && a.ConVoto && a.UsuarioId != null)
            .Select(a => a.UsuarioId!.Value).ToListAsync(ct);

    /// <summary>Crea, si falta, el expediente de la sesión (NTN-006 5.5): convocatoria, soportes de cada punto y acta.</summary>
    public async Task<Guid> ExpedienteAsync(SesionOrgano s, OrganoColegiado o, Guid usuarioId, CancellationToken ct)
    {
        if (s.ExpedienteId is { } id) return id;
        var tipo = s.Tipo == TipoSesionOrgano.Ordinaria ? "ordinaria" : "extraordinaria";
        var e = new Expediente
        {
            Codigo = await consecutivos.SiguienteAsync("expediente", ct), Titulo = $"Sesión {tipo} {o.Codigo}-{s.Numero}",
            Descripcion = $"Expediente de la sesión {tipo} {s.Numero} del {o.Nombre}, del {s.Fecha:dd/MM/yyyy}: convocatoria, documentos de los puntos del orden del día y acta.",
            Serie = o.Serie, NivelAcceso = NivelesAcceso.Interno, UnidadId = o.UnidadSecretariaId, ResponsableId = usuarioId, CreadoPor = usuarioId,
        };
        db.Expedientes.Add(e);
        s.ExpedienteId = e.Id;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "expediente.apertura",
            Descripcion: $"Apertura del expediente {e.Codigo} de la sesión {o.Codigo}-{s.Numero}.", EntidadTipo: "Expediente", EntidadId: e.Id.ToString()), ct);
        return e.Id;
    }

    /// <summary>
    /// Guarda un PDF generado como documento del sistema (cifrado, con su versión). Con <paramref name="sellar"/> lleva el sello
    /// electrónico del sistema y, si está configurado, la firma PAdES institucional; el acta no se sella: la firman personas.
    /// </summary>
    public async Task<Documento> GuardarPdfAsync(byte[] pdf, string titulo, string tipoDocumental, string asunto, string archivo, Guid? expedienteId, Guid? unidadId,
        Guid usuarioId, bool sellar, string? codigoVerif, string nivelAcceso, CancellationToken ct)
    {
        ResultadoPades? conPades = null;
        if (sellar && pades.Configurado)
        {
            conPades = pades.Firmar(pdf, titulo, await parametros.TextoAsync(ClavesParametro.LugarEmision, ct), await parametros.TextoAsync(ClavesParametro.UrlVerificacion, ct));
            pdf = conPades.Pdf;
        }
        var huella = Convert.ToHexStringLower(SHA256.HashData(pdf));
        ArchivoGuardado g;
        await using (var flujo = new MemoryStream(pdf, writable: false)) g = await almacenamiento.GuardarAsync(flujo, nivelAcceso, ct);
        var ahora = firmas.Ahora();
        var doc = new Documento
        {
            Codigo = await consecutivos.SiguienteAsync("documento", ct), Titulo = titulo, TipoDocumental = tipoDocumental, NivelAcceso = nivelAcceso, Soporte = "ELE",
            ExpedienteId = expedienteId, UnidadId = unidadId, CreadoPor = usuarioId, FechaDocumento = DateOnly.FromDateTime(ahora.ToOffset(TimeSpan.FromHours(-6)).DateTime),
            Asunto = asunto,
        };
        db.Documentos.Add(doc);
        db.Versiones.Add(new VersionDocumento
        {
            DocumentoId = doc.Id, Numero = 1, NombreArchivo = archivo, TipoContenido = "application/pdf", Tamano = g.Cifrado.Tamano,
            HuellaSha256 = g.Cifrado.HuellaSha256, Proveedor = g.Proveedor, Ubicacion = g.Ubicacion, DekEnvuelta = g.Cifrado.DekEnvuelta, KekId = g.Cifrado.KekId,
            CreadoPor = usuarioId, Paginas = Extraccion.PaginasPdf(pdf),
        });
        if (sellar && codigoVerif is not null)
        {
            var usuario = await db.Usuarios.FirstAsync(u => u.Id == usuarioId, ct);
            var f = firmas.Firmar(new SolicitudFirma(doc, 1, huella, usuario, "Sello", "Sistema", null), codigoVerif, ahora);
            f.CertificadoPades = conPades?.Sujeto; f.HuellaCertificadoPades = conPades?.HuellaCertificado;
            db.Firmas.Add(f);
        }
        await db.SaveChangesAsync(ct);
        return doc;
    }

    /// <summary>Guarda la grabación de una sesión (audio o video) como documento del sistema: cifrada y con el antivirus de siempre.</summary>
    public async Task<Documento> GuardarGrabacionAsync(Stream audio, string archivo, string tipoContenido, string titulo, string asunto, DateOnly fecha,
        Guid? expedienteId, Guid? unidadId, Guid usuarioId, CancellationToken ct)
    {
        var g = await almacenamiento.GuardarAsync(audio, NivelesAcceso.Interno, ct);
        var doc = new Documento
        {
            Codigo = await consecutivos.SiguienteAsync("documento", ct), Titulo = titulo, TipoDocumental = "GRA", NivelAcceso = NivelesAcceso.Interno, Soporte = "ELE",
            ExpedienteId = expedienteId, UnidadId = unidadId, CreadoPor = usuarioId, FechaDocumento = fecha, Asunto = asunto,
        };
        db.Documentos.Add(doc);
        db.Versiones.Add(new VersionDocumento
        {
            DocumentoId = doc.Id, Numero = 1, NombreArchivo = archivo, TipoContenido = tipoContenido, Tamano = g.Cifrado.Tamano,
            HuellaSha256 = g.Cifrado.HuellaSha256, Proveedor = g.Proveedor, Ubicacion = g.Ubicacion, DekEnvuelta = g.Cifrado.DekEnvuelta, KekId = g.Cifrado.KekId,
            CreadoPor = usuarioId,
        });
        await db.SaveChangesAsync(ct);
        return doc;
    }

    /// <summary>Código de verificación para un documento sellado (null si el sello no está configurado).</summary>
    public async Task<string?> CodigoVerificacionAsync(CancellationToken ct) => firmas.Configurado ? await firmas.NuevoCodigoAsync(ct) : null;

    public Task<string?> UrlVerificacionAsync(CancellationToken ct) => parametros.TextoAsync(ClavesParametro.UrlVerificacion, ct);

    public DateTimeOffset Ahora() => reloj.GetUtcNow();

    /// <summary>Puntos del orden del día con sus intervenciones y votaciones, como se escriben en el acta y en la convocatoria.</summary>
    public async Task<List<PuntoActa>> PuntosAsync(Guid sesionId, CancellationToken ct)
    {
        var puntos = await db.PuntosSesion.AsNoTracking().Where(p => p.SesionId == sesionId).OrderBy(p => p.Orden).ToListAsync(ct);
        var ids = puntos.Select(p => p.Id).ToList();
        var interv = (await db.IntervencionesPunto.AsNoTracking().Where(i => ids.Contains(i.PuntoId)).OrderBy(i => i.Orden).ThenBy(i => i.CreadoEn).ToListAsync(ct))
            .ToLookup(i => i.PuntoId);
        var votaciones = await VotacionesAsync(sesionId, ct);
        return puntos.Select(p => new PuntoActa(p.Capitulo, p.Numero, p.Titulo, p.Descripcion, p.Tipo, p.Expositor, p.Estado, p.Urgente, p.Deliberacion,
            interv[p.Id].Select(i => new IntervencionActa(i.Orador, i.Texto, i.MarcaTiempo)).ToList(),
            votaciones.Where(v => v.PuntoId == p.Id).Select(v => v.Acta).ToList())).ToList();
    }

    /// <summary>Votaciones de la sesión con sus votos y, si generaron acuerdo, su número y considerandos.</summary>
    public async Task<List<(Guid Id, Guid? PuntoId, VotacionActa Acta)>> VotacionesAsync(Guid sesionId, CancellationToken ct)
    {
        var votaciones = await db.VotacionesSesion.AsNoTracking().Where(v => v.SesionId == sesionId).OrderBy(v => v.CreadoEn).ToListAsync(ct);
        var vids = votaciones.Select(v => v.Id).ToList();
        var votos = (await db.VotosSesion.AsNoTracking().Where(v => vids.Contains(v.VotacionId)).ToListAsync(ct)).ToLookup(v => v.VotacionId);
        var acIds = votaciones.Where(v => v.AcuerdoId != null).Select(v => v.AcuerdoId!.Value).ToList();
        var acuerdos = await db.Acuerdos.AsNoTracking().Where(a => acIds.Contains(a.Id)).Select(a => new { a.Id, a.Numero, a.Considerandos }).ToDictionaryAsync(a => a.Id, ct);
        var orden = await OrdenMiembrosAsync(sesionId, ct);
        return votaciones.Select(v =>
        {
            var ac = v.AcuerdoId is { } x ? acuerdos.GetValueOrDefault(x) : null;
            var lista = votos[v.Id].OrderBy(o => orden.GetValueOrDefault(o.UsuarioId, int.MaxValue)).ThenBy(o => o.Nombre)
                .Select(o => new VotoActa(o.Nombre, o.Sentido, o.Razonamiento)).ToList();
            return (v.Id, v.PuntoId, new VotacionActa(v.Tipo, v.Objeto, v.TextoPropuesto, ac?.Considerandos, v.NumeroEnActa, ac?.Numero, v.Resultado, v.AFavor, v.EnContra,
                v.Inhibidos, v.VotoCalidad, v.Firme, lista));
        }).ToList();
    }

    /// <summary>Orden jerárquico de los asistentes (para listar votos y firmas en el mismo orden que la asistencia).</summary>
    private async Task<Dictionary<Guid, int>> OrdenMiembrosAsync(Guid sesionId, CancellationToken ct)
        => (await db.AsistentesSesion.AsNoTracking().Where(a => a.SesionId == sesionId && a.UsuarioId != null).Select(a => new { a.UsuarioId, a.Orden }).ToListAsync(ct))
            .GroupBy(a => a.UsuarioId!.Value).ToDictionary(g => g.Key, g => g.Min(x => x.Orden));

    /// <summary>Todo lo que lleva el acta: encabezado, asistencia, capítulos, artículos, acuerdos, votaciones y firmas.</summary>
    public async Task<DatosActa> DatosAsync(SesionOrgano s, bool borrador, CancellationToken ct)
    {
        var o = await db.OrganosColegiados.AsNoTracking().FirstAsync(x => x.Id == s.OrganoId, ct);
        var asistentes = await db.AsistentesSesion.AsNoTracking().Where(a => a.SesionId == s.Id).OrderBy(a => a.Orden).ThenBy(a => a.Nombre).ToListAsync(ct);
        var firmantes = await FirmantesAsync(s, o, ct);
        return new DatosActa(await MarcaAsync(ct), o.Nombre, o.Codigo, s, o.ModalidadActa, await IntegrantesAsync(o, ct),
            asistentes.Select(a => new AsistenteActa(a.Nombre, a.Cargo, a.Tipo, a.Estado, a.Justificacion, a.Modalidad, a.Ubicacion, a.HoraIngreso, a.HoraSalida, a.ConVoto)).ToList(),
            await PuntosAsync(s.Id, ct), firmantes.Select(f => new FirmanteActa(f.Nombre, f.Calidad)).ToList(), borrador, await GrabacionesAsync(s.Id, ct));
    }

    private async Task<List<GrabacionActa>> GrabacionesAsync(Guid sesionId, CancellationToken ct)
    {
        var docs = await db.DocumentosSesion.AsNoTracking().Where(x => x.SesionId == sesionId && x.Tipo == TipoDocumentoSesion.Grabacion)
            .Select(x => x.DocumentoId).ToListAsync(ct);
        if (docs.Count == 0) return [];
        return await db.Versiones.AsNoTracking().Where(v => docs.Contains(v.DocumentoId) && v.DestruidaEn == null && v.Numero == 1)
            .OrderBy(v => v.CreadoEn).Select(v => new GrabacionActa(v.Documento!.Codigo, v.NombreArchivo, v.HuellaSha256)).ToListAsync(ct);
    }

    /// <summary>
    /// Quiénes firman el acta: quien presidió (o la Presidencia del órgano), quienes votaron en contra (art. 56.3 LGAP) y, si el
    /// órgano lo exige, la Secretaría. Con el estado de cada firma digital sobre el documento del acta.
    /// </summary>
    public async Task<List<FirmanteEstado>> FirmantesAsync(SesionOrgano s, OrganoColegiado o, CancellationToken ct)
    {
        var preside = s.PresidePorId ?? await db.MiembrosOrgano.AsNoTracking()
            .Where(m => m.OrganoId == o.Id && m.Activo && m.Rol == RolOrgano.Presidencia).Select(m => (Guid?)m.UsuarioId).FirstOrDefaultAsync(ct);
        var vids = db.VotacionesSesion.Where(v => v.SesionId == s.Id).Select(v => v.Id);
        var disidentes = await db.VotosSesion.AsNoTracking().Where(v => vids.Contains(v.VotacionId) && v.Sentido == SentidoVotoSesion.EnContra)
            .Select(v => v.UsuarioId).Distinct().ToListAsync(ct);
        var secretaria = await AmbitoAcuerdos.SecretariaDeAsync(db, o.Id, ct);
        var ids = ReglasActas.Firmantes(preside, disidentes, secretaria, o.FirmaSecretariaEnActa);
        var nombres = await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
        var firmaron = s.ActaDocumentoId is { } d && ids.Count > 0 ? await RedaccionFormulario.FirmaronDigitalAsync(db, d, ids, ct) : new List<Guid>();
        return ids.Select(id =>
        {
            var calidades = new List<string>();
            if (id == preside) calidades.Add("Presidencia");
            if (o.FirmaSecretariaEnActa && secretaria.Contains(id)) calidades.Add("Secretaría");
            if (disidentes.Contains(id)) calidades.Add("Voto disidente");
            return new FirmanteEstado(id, nombres.GetValueOrDefault(id) ?? "—", string.Join(" · ", calidades), firmaron.Contains(id));
        }).ToList();
    }

    /// <summary>
    /// Revisa las firmas del acta emitida: cuando firmaron todos, queda firmada y se asienta en el tomo abierto del libro.
    /// Devuelve el aviso para la persona (null si no cambió nada).
    /// </summary>
    public async Task<string?> RevisarFirmasAsync(SesionOrgano s, Guid usuarioId, CancellationToken ct)
    {
        if (s.ActaDocumentoId is null || ReglasActas.EstadoEfectivo(s.EstadoActa, s.ActaAprobada) != EstadoActaSesion.Aprobada) return null;
        var o = await db.OrganosColegiados.AsNoTracking().FirstAsync(x => x.Id == s.OrganoId, ct);
        var firmantes = await FirmantesAsync(s, o, ct);
        if (firmantes.Count == 0 || firmantes.Any(f => !f.Firmo)) return null;
        s.EstadoActa = EstadoActaSesion.Firmada;
        s.ActaFirmadaEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acta.firmada", Severidad: SeveridadEvento.Media,
            Descripcion: $"El acta {o.Codigo}-{s.Numero} quedó firmada por {string.Join(", ", firmantes.Select(f => f.Nombre))}.", EntidadTipo: "SesionOrgano", EntidadId: s.Id.ToString()), ct);
        var asiento = await AsentarAsync(s, usuarioId, ct);
        // En el portal, la versión aprobada se sustituye por la firmada.
        if (s.ActaPublica is not null && await PublicarAsync(s, o, usuarioId, ct) is { } motivo)
            log.LogWarning("No se pudo publicar la versión firmada del acta {Sesion}: {Motivo}", s.Id, motivo);
        return asiento ?? "El acta quedó firmada y asentada en el libro de actas.";
    }

    // ── Acta en Word y publicación en el portal ──

    /// <summary>
    /// PDF del acta: el Word que depuró la Secretaría (lo convierte el editor de oficina, con la marca de borrador y la nota de
    /// corrección si las lleva) o, si no se trabajó en Word, el que se arma con los datos de la sesión.
    /// </summary>
    public async Task<(byte[]? Pdf, string? Error)> PdfActaAsync(SesionOrgano s, bool borrador, CancellationToken ct)
    {
        if (s.ActaDocx is null) return (DocumentosActas.Acta(await DatosAsync(s, borrador, ct)), null);
        if (!oficina.Configurado) return (null, "El acta se trabaja en Word y el editor de oficina no está disponible para convertirla a PDF.");
        var docx = await almacenamiento.LeerArchivoAsync(s.ActaDocx, ct);
        if (borrador) docx = WordActa.ConMarcaBorrador(docx);
        if (!string.IsNullOrWhiteSpace(s.NotaCorreccion)) docx = WordActa.ConNota(docx, s.NotaCorreccion!);
        try { return (await OficinaApi.PdfDesdeWordAsync(docx, $"Acta {s.Numero}", oficina, ct), null); }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogWarning(ex, "No se pudo convertir a PDF el Word del acta {Sesion}.", s.Id);
            return (null, "El editor de oficina no pudo convertir el acta a PDF. Inténtelo de nuevo en unos minutos.");
        }
    }

    /// <summary>
    /// Publica el acta aprobada en el portal de transparencia (órganos que publican en el portal): la versión firmada si ya
    /// la hay, o la aprobada. Sustituye la publicada antes. Devuelve null si se publicó, o el motivo por el que no.
    /// </summary>
    public async Task<string?> PublicarAsync(SesionOrgano s, OrganoColegiado o, Guid usuarioId, CancellationToken ct)
    {
        if (!o.PublicarEnPortal || !o.Activo) return "El órgano no publica en el portal de transparencia: actívelo en Órganos colegiados.";
        if (!s.ActaAprobada) return "El acta se publica una vez aprobada por el órgano.";
        byte[]? pdf = null;
        if (s.ActaDocumentoId is { } docId && (ReglasActas.EstadoEfectivo(s.EstadoActa, s.ActaAprobada) >= EstadoActaSesion.Firmada || s.EstadoActa == EstadoActaSesion.SinIniciar))
        {
            var v = await db.Versiones.AsNoTracking().Where(x => x.DocumentoId == docId && x.DestruidaEn == null).OrderByDescending(x => x.Numero).FirstOrDefaultAsync(ct);
            if (v is not null && v.TipoContenido == "application/pdf")
            {
                using var ms = new MemoryStream();
                await almacenamiento.LeerAsync(v, ms, ct);
                pdf = ms.ToArray();
            }
        }
        if (pdf is null)
        {
            // Registrada sin pasar por el módulo de actas (solo número, fecha y aprobación): no hay con qué armar el acta.
            if (s.EstadoActa == EstadoActaSesion.SinIniciar) return "Esta sesión no se redactó en el sistema y no tiene el acta en PDF: asocie el documento del acta.";
            var (generado, error) = await PdfActaAsync(s, false, ct);
            if (error is not null) return error;
            pdf = generado!;
        }
        var anterior = s.ActaPublica;
        s.ActaPublica = await almacenamiento.GuardarArchivoAsync(pdf, NivelesAcceso.Publico, ct);
        s.ActaPublicadaEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        if (anterior is not null) await almacenamiento.EliminarArchivoAsync(anterior, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acta.publicada", UsuarioId: usuarioId,
            Descripcion: $"Se publicó en el portal el acta {o.Codigo}-{s.Numero}{(anterior is null ? "" : " (sustituye la publicada antes)")}.", EntidadTipo: "SesionOrgano", EntidadId: s.Id.ToString()), ct);
        return null;
    }

    /// <summary>Al aprobarse el acta: se publica si el órgano publica en el portal. No detiene la aprobación si falla.</summary>
    public async Task<string?> PublicarAlAprobarAsync(SesionOrgano s, Guid usuarioId, CancellationToken ct)
    {
        var o = await db.OrganosColegiados.AsNoTracking().FirstAsync(x => x.Id == s.OrganoId, ct);
        if (!o.PublicarEnPortal || !o.Activo || (s.EstadoActa == EstadoActaSesion.SinIniciar && s.ActaDocumentoId is null)) return null;
        var motivo = await PublicarAsync(s, o, usuarioId, ct);
        if (motivo is not null) log.LogWarning("No se publicó en el portal el acta aprobada {Sesion}: {Motivo}", s.Id, motivo);
        return motivo;
    }

    public async Task RetirarDelPortalAsync(SesionOrgano s, OrganoColegiado o, Guid usuarioId, string motivo, CancellationToken ct)
    {
        if (s.ActaPublica is not { } anterior) return;
        s.ActaPublica = null; s.ActaPublicadaEn = null;
        await db.SaveChangesAsync(ct);
        await almacenamiento.EliminarArchivoAsync(anterior, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acta.retirada_portal", UsuarioId: usuarioId, Severidad: SeveridadEvento.Media,
            Descripcion: $"Se retiró del portal el acta {o.Codigo}-{s.Numero}. Motivo: {motivo}", EntidadTipo: "SesionOrgano", EntidadId: s.Id.ToString()), ct);
    }

    /// <summary>
    /// Asienta el acta firmada en el tomo abierto del libro del órgano, con la huella SHA-256 de la versión firmada.
    /// Devuelve null si se asentó, o el motivo por el que no.
    /// </summary>
    public async Task<string?> AsentarAsync(SesionOrgano s, Guid usuarioId, CancellationToken ct)
    {
        if (s.EstadoActa == EstadoActaSesion.Asentada) return "El acta ya está asentada.";
        if (s.EstadoActa != EstadoActaSesion.Firmada || s.ActaDocumentoId is not { } docId) return "Solo se asienta un acta aprobada y firmada.";
        var libro = await db.LibrosActas.FirstOrDefaultAsync(l => l.OrganoId == s.OrganoId && l.Estado == EstadoLibro.Abierto, ct);
        if (libro is null) return "El acta quedó firmada. No hay un tomo abierto del libro de actas: la Auditoría Interna debe abrirlo para asentarla.";
        // El tomo electrónico agrupa las actas de un año (NTN-006 5.4): un acta no entra en el tomo de un año anterior al de su sesión.
        if (libro.Anio < s.Fecha.Year)
            return $"El acta quedó firmada. El tomo abierto es del {libro.Anio}: la Auditoría Interna debe cerrarlo y abrir el del {s.Fecha.Year} para asentarla.";
        if (!await AperturaFirmadaAsync(libro, ct))
            return $"El acta quedó firmada. Se asentará cuando la Auditoría Interna firme digitalmente la razón de apertura del tomo {libro.Tomo}.";
        var version = await db.Versiones.AsNoTracking().Where(v => v.DocumentoId == docId && v.DestruidaEn == null).OrderByDescending(v => v.Numero).FirstAsync(ct);
        var doc = await db.Documentos.AsNoTracking().FirstAsync(d => d.Id == docId, ct);
        var numero = (await db.AsientosLibro.Where(a => a.LibroId == libro.Id).MaxAsync(a => (int?)a.Numero, ct) ?? 0) + 1;
        db.AsientosLibro.Add(new AsientoLibro
        {
            LibroId = libro.Id, Numero = numero, SesionId = s.Id, DocumentoId = docId, VersionNumero = version.Numero, Titulo = doc.Titulo,
            Huella = version.HuellaSha256, AsentadoPorId = usuarioId,
        });
        s.EstadoActa = EstadoActaSesion.Asentada; s.LibroId = libro.Id; s.Asiento = numero;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acta.asentada", Severidad: SeveridadEvento.Media,
            Descripcion: $"Se asentó el acta de la sesión {s.Numero} en el tomo {libro.Tomo}, asiento {numero} (SHA-256 {version.HuellaSha256}).",
            EntidadTipo: "LibroActas", EntidadId: libro.Id.ToString()), ct);
        return null;
    }

    /// <summary>¿Firmó digitalmente la razón de apertura quien abrió el tomo (o su suplente con firma)? Sin esa firma el tomo no recibe actas.</summary>
    public async Task<bool> AperturaFirmadaAsync(LibroActas l, CancellationToken ct)
        => l.AperturaDocumentoId is { } d && (await RedaccionFormulario.FirmaronDigitalAsync(db, d, [l.AperturaPorId], ct)).Count == 1;

    /// <summary>¿Firmó digitalmente la razón de cierre quien cerró el tomo?</summary>
    public async Task<bool> CierreFirmadoAsync(LibroActas l, CancellationToken ct)
        => l.CierreDocumentoId is { } d && l.CierrePorId is { } p && (await RedaccionFormulario.FirmaronDigitalAsync(db, d, [p], ct)).Count == 1;

    /// <summary>Asienta, en orden, las actas firmadas del órgano que esperaban tomo. Devuelve cuántas se asentaron.</summary>
    public async Task<int> AsentarPendientesAsync(Guid organoId, Guid usuarioId, CancellationToken ct)
    {
        var n = 0;
        foreach (var x in await db.SesionesOrgano.Where(y => y.OrganoId == organoId && y.EstadoActa == EstadoActaSesion.Firmada).OrderBy(y => y.Fecha).ThenBy(y => y.Consecutivo).ToListAsync(ct))
            if (await AsentarAsync(x, usuarioId, ct) is null) n++;
        return n;
    }

    /// <summary>Sesiones celebradas en el año del tomo cuya acta todavía no está asentada (en redacción, aprobación o firma).</summary>
    public Task<int> PendientesDelAnioAsync(LibroActas l, CancellationToken ct)
    {
        var desde = new DateOnly(l.Anio, 1, 1);
        var hasta = new DateOnly(l.Anio, 12, 31);
        return db.SesionesOrgano.CountAsync(s => s.OrganoId == l.OrganoId && s.Estado == EstadoSesionOrgano.Finalizada && s.Fecha >= desde && s.Fecha <= hasta
            && s.EstadoActa != EstadoActaSesion.Asentada, ct);
    }

    /// <summary>¿La versión asentada sigue teniendo la huella registrada? (null si no se pudo leer el archivo).</summary>
    public async Task<bool?> VerificarAsync(AsientoLibro a, CancellationToken ct)
    {
        var v = await db.Versiones.AsNoTracking().FirstOrDefaultAsync(x => x.DocumentoId == a.DocumentoId && x.Numero == a.VersionNumero, ct);
        if (v is null || v.DestruidaEn is not null) return false;
        try
        {
            var huella = await almacenamiento.LeerAsync(v, Stream.Null, ct);
            return string.Equals(huella, a.Huella, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return null; }
    }

    /// <summary>Asientos del tomo para el índice electrónico, con su verificación de integridad.</summary>
    public async Task<List<AsientoIndice>> IndiceAsync(LibroActas l, bool verificar, CancellationToken ct)
    {
        var asientos = await db.AsientosLibro.AsNoTracking().Where(a => a.LibroId == l.Id).OrderBy(a => a.Numero).ToListAsync(ct);
        var sids = asientos.Select(a => a.SesionId).ToList();
        var fechas = await db.SesionesOrgano.AsNoTracking().Where(s => sids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Fecha, ct);
        var dids = asientos.Select(a => a.DocumentoId).ToList();
        var codigos = await db.Documentos.AsNoTracking().Where(d => dids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Codigo, ct);
        // Inventario de preservación: el resellado agrega versiones nuevas (B-LTA) sin tocar la versión asentada, que es la que se verifica.
        var sellos = await db.SellosArchivo.AsNoTracking().Where(x => dids.Contains(x.DocumentoId)).ToDictionaryAsync(x => x.DocumentoId, x => x.SelloVence, ct);
        var r = new List<AsientoIndice>();
        foreach (var a in asientos)
            r.Add(new AsientoIndice(a.Numero, a.Titulo, fechas.GetValueOrDefault(a.SesionId), codigos.GetValueOrDefault(a.DocumentoId) ?? "—", a.VersionNumero, a.Huella, a.CreadoEn,
                verificar ? await VerificarAsync(a, ct) : null, a.Anulado, sellos.TryGetValue(a.DocumentoId, out var v) ? v : null));
        return r;
    }

    /// <summary>¿El índice emitido al cierre conserva su huella? (null si el tomo no tiene índice o no se pudo leer).</summary>
    public async Task<bool?> VerificarIndiceAsync(LibroActas l, CancellationToken ct)
    {
        if (l.IndiceDocumentoId is not { } d || l.HuellaIndice is null) return null;
        // Se verifica el PDF emitido (versión 1); las firmas posteriores agregan versiones sin tocarlo.
        var v = await db.Versiones.AsNoTracking().Where(x => x.DocumentoId == d).OrderBy(x => x.Numero).FirstOrDefaultAsync(ct);
        if (v is null || v.DestruidaEn is not null) return false;
        try
        {
            var huella = await almacenamiento.LeerAsync(v, Stream.Null, ct);
            return string.Equals(huella, v.HuellaSha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return null; }
    }

    /// <summary>Verifica todas las actas del tomo (y su índice de cierre) y guarda el resultado en el tomo.</summary>
    public async Task<ResultadoVerificacionLibro> VerificarLibroAsync(LibroActas l, CancellationToken ct)
    {
        var indice = await IndiceAsync(l, true, ct);
        var vigentes = indice.Where(a => !a.Anulado).ToList();
        var indiceIntegro = await VerificarIndiceAsync(l, ct);
        var r = new ResultadoVerificacionLibro(indice,
            vigentes.Count(a => a.Integro == false) + (indiceIntegro == false ? 1 : 0),
            vigentes.Count(a => a.Integro is null),
            indiceIntegro,
            vigentes.Count(a => a.SelloVence is null));
        l.VerificadoEn = Ahora(); l.VerificacionAlteradas = r.Alteradas; l.VerificacionSinLeer = r.SinLeer;
        await db.SaveChangesAsync(ct);
        return r;
    }
}

/// <summary>Resultado de verificar un tomo: actas alteradas (incluido el índice de cierre), ilegibles y sin sello de preservación.</summary>
public sealed record ResultadoVerificacionLibro(List<AsientoIndice> Asientos, int Alteradas, int SinLeer, bool? IndiceIntegro, int SinSello);
