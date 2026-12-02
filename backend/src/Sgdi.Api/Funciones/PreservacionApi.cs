using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Preservacion;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudAtenderFallo([Required, MaxLength(2000)] string Resolucion);
public sealed record SolicitudEntregaAn([MaxLength(200)] string? Institucion, [MaxLength(2000)] string? Descripcion, [Required] IReadOnlyList<Guid> Expedientes);
public sealed record SolicitudRegistrarEntrega([Required, MaxLength(120)] string Medio, [Required, MaxLength(120)] string Oficio, DateTimeOffset? Fecha);
public sealed record SolicitudRespuestaEntrega(bool Aceptada, [Required, MaxLength(200)] string RecibidoPor, [MaxLength(120)] string? NumeroRecibo,
    [MaxLength(4000)] string? Observaciones, DateTimeOffset? Fecha);

/// <summary>
/// Preservación digital: verificación de integridad (periódica y a pedido) con el registro de fallos, identificación de
/// formatos (PRONOM) con su riesgo y plan de migración, paquetes de preservación BagIt/METS/PREMIS por expediente y
/// entregas al Archivo Nacional con su registro (oficio, medio, quién recibe y la respuesta).
/// </summary>
public static class PreservacionApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/preservacion").WithTags("Preservación digital").RequierePermiso(Permisos.PreservacionGestionar);
        g.MapGet("/resumen", Resumen);
        g.MapGet("/verificaciones", Verificaciones);
        g.MapPost("/verificaciones", VerificarAhora);
        g.MapGet("/fallos", Fallos);
        g.MapPost("/fallos/{id:guid}/atender", Atender);
        g.MapGet("/formatos", Formatos);
        g.MapGet("/migracion", Migracion);
        g.MapGet("/expedientes/{id:guid}/paquete", PaqueteExpediente);
        g.MapGet("/candidatos", Candidatos);
        g.MapGet("/entregas", Entregas);
        g.MapPost("/entregas", CrearEntrega);
        g.MapGet("/entregas/{id:guid}/paquete", PaqueteEntrega);
        g.MapPost("/entregas/{id:guid}/entrega", RegistrarEntrega);
        g.MapPost("/entregas/{id:guid}/respuesta", RegistrarRespuesta);
    }

    // ───────────── Integridad ─────────────

    private static async Task<IResult> Resumen(SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var ciclo = await parametros.EnteroAsync(ClavesParametro.PreservacionCicloDias, 90, ct);
        var limite = reloj.GetUtcNow().AddDays(-ciclo);
        var v = db.Versiones.AsNoTracking().Where(x => x.DestruidaEn == null);
        var riesgos = await v.GroupBy(x => x.FormatoRiesgo).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        return Results.Ok(new
        {
            total = await v.CountAsync(ct),
            bytes = await v.SumAsync(x => (long?)x.Tamano, ct) ?? 0,
            alDia = await v.CountAsync(x => x.VerificadaEn >= limite, ct),
            nuncaVerificadas = await v.CountAsync(x => x.VerificadaEn == null, ct),
            alteradas = await v.CountAsync(x => x.Integra == false, ct),
            fallosAbiertos = await db.FallosIntegridad.CountAsync(f => f.AtendidoEn == null, ct),
            ultima = await db.Verificaciones.AsNoTracking().OrderByDescending(x => x.IniciadaEn).FirstOrDefaultAsync(ct),
            cicloDias = ciclo,
            activa = await parametros.BooleanoAsync(ClavesParametro.PreservacionVerificar, true, ct),
            hora = await parametros.EnteroAsync(ClavesParametro.PreservacionHora, 2, ct),
            riesgos = riesgos.ToDictionary(r => r.Key ?? "SinIdentificar", r => r.N),
            institucion = await parametros.TextoAsync(ClavesParametro.PreservacionInstitucion, ct) ?? "Archivo Nacional",
        });
    }

    private static async Task<IResult> Verificaciones(SgdiDbContext db, CancellationToken ct)
        => Results.Ok(await db.Verificaciones.AsNoTracking().OrderByDescending(x => x.IniciadaEn).Take(30).ToListAsync(ct));

    /// <summary>Verificación a pedido de un lote (por defecto 200 archivos, los que llevan más tiempo sin verificarse).</summary>
    private static async Task<IResult> VerificarAhora(HttpContext http, VerificadorIntegridad verificador, CancellationToken ct, int lote = 200)
    {
        var r = await verificador.RevisarAsync(true, http.User.IdObligatorio(), Math.Clamp(lote, 1, 2000), ct);
        return Results.Ok(r);
    }

    private static async Task<IResult> Fallos(SgdiDbContext db, CancellationToken ct, bool todos = false)
        => Results.Ok(await db.FallosIntegridad.AsNoTracking().Where(f => todos || f.AtendidoEn == null).OrderByDescending(f => f.DetectadoEn).Take(200)
            .Select(f => new
            {
                f.Id, f.DocumentoId, f.CodigoDocumento, f.Numero, f.HuellaRegistrada, f.HuellaCalculada, f.Detalle, f.DetectadoEn, f.AtendidoEn, f.Resolucion,
                atendidoPor = f.AtendidoPor == null ? null : db.Usuarios.Where(u => u.Id == f.AtendidoPor).Select(u => u.NombreCompleto).FirstOrDefault(),
                titulo = db.Documentos.Where(d => d.Id == f.DocumentoId).Select(d => d.Titulo).FirstOrDefault(),
            }).ToListAsync(ct));

    /// <summary>
    /// Cierra un fallo con lo que se hizo (por ejemplo, «restaurado desde el respaldo del 2026-11-30»). Antes vuelve a verificar
    /// la versión: si sigue alterada, no se cierra.
    /// </summary>
    private static async Task<IResult> Atender(Guid id, SolicitudAtenderFallo s, HttpContext http, SgdiDbContext db, Sgdi.Infraestructura.Almacenamiento.ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var f = await db.FallosIntegridad.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (f is null) return Respuestas.NoEncontrado("El fallo");
        if (f.AtendidoEn is not null) return Respuestas.Error("Este fallo ya se atendió.", 409);
        var v = await db.Versiones.FirstAsync(x => x.Id == f.VersionId, ct);
        var integra = false;
        if (v.DestruidaEn is null)
        {
            try { integra = string.Equals(await almacenamiento.LeerAsync(v, Stream.Null, ct), v.HuellaSha256, StringComparison.OrdinalIgnoreCase); }
            catch (Exception ex) when (ex is not OperationCanceledException) { integra = false; }
            v.VerificadaEn = reloj.GetUtcNow();
            v.Integra = integra;
        }
        if (!integra && v.DestruidaEn is null)
        {
            await db.SaveChangesAsync(ct);
            return Respuestas.Error("La versión sigue alterada: restáurela desde el respaldo (mismo objeto cifrado) antes de cerrar el fallo.", 409);
        }
        f.AtendidoEn = reloj.GetUtcNow();
        f.AtendidoPor = http.User.IdObligatorio();
        f.Resolucion = s.Resolucion.Trim();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Auditoria, "preservacion.fallo_atendido", Severidad: SeveridadEvento.Media,
            Descripcion: $"Fallo de integridad de {f.CodigoDocumento} v{f.Numero} atendido: {f.Resolucion}", EntidadTipo: "Documento", EntidadId: f.DocumentoId.ToString()), ct);
        return Results.NoContent();
    }

    // ───────────── Formatos y migración ─────────────

    private static async Task<IResult> Formatos(SgdiDbContext db, CancellationToken ct)
    {
        var filas = await db.Versiones.AsNoTracking().Where(v => v.DestruidaEn == null)
            .GroupBy(v => new { v.FormatoPuid, v.FormatoNombre, v.FormatoVersion, v.FormatoRiesgo })
            .Select(g => new { g.Key.FormatoPuid, g.Key.FormatoNombre, g.Key.FormatoVersion, g.Key.FormatoRiesgo, Archivos = g.Count(), Bytes = g.Sum(x => x.Tamano) })
            .ToListAsync(ct);
        return Results.Ok(filas.OrderBy(f => Orden(f.FormatoRiesgo)).ThenByDescending(f => f.Archivos).Select(f =>
        {
            var (destino, accion) = IdentificadorFormatos.Recomendacion(f.FormatoPuid);
            return new
            {
                puid = f.FormatoPuid, nombre = f.FormatoNombre ?? "Aún sin identificar", version = f.FormatoVersion, riesgo = f.FormatoRiesgo ?? "SinIdentificar",
                f.Archivos, f.Bytes, destino, accion,
            };
        }));
    }

    private static int Orden(string? riesgo) => riesgo switch { "EnRiesgo" => 0, "Desconocido" => 1, null => 2, "Aceptable" => 3, _ => 4 };

    /// <summary>
    /// Plan de migración: la versión vigente de cada documento en un formato en riesgo o desconocido (y, con <c>aceptables</c>,
    /// también los aceptables de lo que está en el archivo central o histórico), con el formato destino y la acción.
    /// </summary>
    private static async Task<IResult> Migracion(SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct, bool aceptables = false, string formato = "json")
    {
        var vigentes = db.Versiones.AsNoTracking().Where(v => v.DestruidaEn == null && v.Documento!.Estado == EstadoDocumento.Registrado
            && v.Numero == v.Documento.Versiones.Where(x => x.DestruidaEn == null).Max(x => x.Numero));
        var filas = await vigentes.Where(v => v.FormatoRiesgo == "EnRiesgo" || v.FormatoRiesgo == "Desconocido"
                || (aceptables && v.FormatoRiesgo == "Aceptable" && v.Documento!.Fase != FaseArchivo.Gestion))
            .OrderBy(v => v.Documento!.Codigo).Take(5000)
            .Select(v => new
            {
                v.DocumentoId, codigo = v.Documento!.Codigo, titulo = v.Documento.Titulo, v.Numero, v.NombreArchivo, v.FormatoPuid, v.FormatoNombre, v.FormatoRiesgo, v.Tamano,
                fase = v.Documento.Fase, expediente = v.Documento.Expediente != null ? v.Documento.Expediente.Codigo : null,
            }).ToListAsync(ct);
        var plan = filas.Select(f =>
        {
            var (destino, accion) = IdentificadorFormatos.Recomendacion(f.FormatoPuid);
            var prioridad = f.FormatoRiesgo == "EnRiesgo" && f.fase != FaseArchivo.Gestion ? "Alta" : f.FormatoRiesgo == "EnRiesgo" ? "Media" : "Baja";
            return new { f.DocumentoId, f.codigo, f.titulo, version = f.Numero, archivo = f.NombreArchivo, puid = f.FormatoPuid, formato = f.FormatoNombre, riesgo = f.FormatoRiesgo,
                f.Tamano, fase = f.fase.ToString(), f.expediente, destino, accion, prioridad };
        }).OrderBy(x => x.prioridad switch { "Alta" => 0, "Media" => 1, _ => 2 }).ThenBy(x => x.codigo).ToList();
        if (formato != "csv") return Results.Ok(plan);
        static string C(string? v) => CsvSeguro.Celda(v);
        var sb = new System.Text.StringBuilder("Prioridad;Documento;Título;Versión;Archivo;PUID;Formato;Riesgo;Fase;Expediente;Formato destino;Acción;Bytes\r\n");
        foreach (var x in plan)
            sb.Append(string.Join(';', x.prioridad, C(x.codigo), C(x.titulo), x.version, C(x.archivo), C(x.puid), C(x.formato), x.riesgo, x.fase, C(x.expediente),
                C(x.destino), C(x.accion), x.Tamano)).Append("\r\n");
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "preservacion.plan_migracion", Descripcion: $"Exportación del plan de migración ({plan.Count} archivo(s))."), ct);
        return Results.File(System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv; charset=utf-8", "plan-migracion.csv");
    }

    // ───────────── Paquetes ─────────────

    /// <summary>Todos los documentos de los expedientes deben ser visibles para quien arma el paquete.</summary>
    private static async Task<string?> SinAccesoAsync(IReadOnlyList<Guid> expedientes, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var visibles = await ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), sol).CountAsync(e => expedientes.Contains(e.Id), ct);
        if (visibles < expedientes.Count) return "Hay expedientes que su acceso no le permite ver.";
        var docs = await db.Documentos.AsNoTracking().CountAsync(d => d.ExpedienteId != null && expedientes.Contains(d.ExpedienteId.Value), ct);
        var docsVisibles = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).CountAsync(d => d.ExpedienteId != null && expedientes.Contains(d.ExpedienteId.Value), ct);
        return docsVisibles < docs ? "El expediente tiene documentos que su acceso no le permite ver: el paquete debe armarlo alguien con acceso a todos." : null;
    }

    private static FileStream Temporal() => new(Path.Combine(Path.GetTempPath(), $"sgdi-paquete-{Guid.NewGuid():N}.zip"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
        1 << 16, FileOptions.DeleteOnClose | FileOptions.Asynchronous);

    /// <summary>Paquete de preservación de un expediente (BagIt con METS y PREMIS), para revisarlo o entregarlo.</summary>
    private static async Task<IResult> PaqueteExpediente(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, GeneradorPaquetes generador,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var e = await db.Expedientes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return Respuestas.NoEncontrado("El expediente");
        if (await SinAccesoAsync([id], http, db, acceso, ct) is { } error) return Respuestas.Error(error, 403);
        var archivo = Temporal();
        PaqueteArmado r;
        try { r = await generador.EscribirAsync([id], archivo, reloj.GetUtcNow(), $"AIP-{e.Codigo}", $"Expediente {e.Codigo}: {e.Titulo}", ct); }
        catch { await archivo.DisposeAsync(); throw; }
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "preservacion.paquete",
            r.Problemas.Count > 0 ? ResultadoEvento.Fallo : ResultadoEvento.Exito, r.Problemas.Count > 0 ? SeveridadEvento.Alta : SeveridadEvento.Info,
            $"Paquete de preservación de {e.Codigo}: {r.Archivos} archivo(s), SHA-256 {r.Huella}." + (r.Problemas.Count > 0 ? $" Problemas: {string.Join("; ", r.Problemas.Take(5))}" : ""),
            "Expediente", id.ToString(), new { r.Documentos, r.Archivos, r.Bytes, r.Huella, r.Problemas }), ct);
        http.Response.Headers["X-Huella-Sha256"] = r.Huella;
        if (r.Problemas.Count > 0) http.Response.Headers["X-Problemas"] = r.Problemas.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Results.File(archivo, "application/zip", $"AIP-{e.Codigo}.zip");
    }

    // ───────────── Entregas al Archivo Nacional ─────────────

    /// <summary>Expedientes del archivo histórico que todavía no están en una entrega activa.</summary>
    private static async Task<IResult> Candidatos(SgdiDbContext db, CancellationToken ct)
    {
        var enEntrega = (await db.EntregasArchivoNacional.AsNoTracking().Where(x => x.Estado != EstadoEntrega.Rechazada).Select(x => x.Expedientes).ToListAsync(ct))
            .SelectMany(x => x.Split(',', StringSplitOptions.RemoveEmptyEntries)).Select(Guid.Parse).ToHashSet();
        var l = await db.Expedientes.AsNoTracking().Where(e => e.Fase == FaseArchivo.Historico).OrderBy(e => e.Codigo)
            .Select(e => new { e.Id, e.Codigo, e.Titulo, e.Serie, documentos = e.Documentos.Count, e.CerradoEn, e.TransferidoEn, e.BloqueoLegal }).ToListAsync(ct);
        return Results.Ok(l.Where(e => !enEntrega.Contains(e.Id)));
    }

    private static async Task<IResult> Entregas(SgdiDbContext db, CancellationToken ct)
    {
        var l = await db.EntregasArchivoNacional.AsNoTracking().OrderByDescending(x => x.CreadoEn).Take(100).ToListAsync(ct);
        var ids = l.SelectMany(x => x.Expedientes.Split(',', StringSplitOptions.RemoveEmptyEntries)).Select(Guid.Parse).ToHashSet();
        var codigos = await db.Expedientes.AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Codigo, ct);
        var personas = await db.Usuarios.AsNoTracking().Where(u => l.Select(x => x.CreadoPor).Contains(u.Id) || l.Select(x => x.EntregadoPor).Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
        return Results.Ok(l.Select(x => new
        {
            x.Id, x.Codigo, x.Institucion, x.Descripcion, x.Estado, x.Documentos, x.Archivos, x.Bytes, x.HuellaPaquete, x.TamanoPaquete, x.GeneradoEn,
            creadoPor = personas.GetValueOrDefault(x.CreadoPor), x.EntregadoEn, x.MedioEntrega, x.OficioRemision,
            entregadoPor = x.EntregadoPor is { } ep ? personas.GetValueOrDefault(ep) : null, x.RespuestaEn, x.RecibidoPor, x.NumeroRecibo, x.Observaciones,
            expedientes = x.Expedientes.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Guid.Parse).Select(i => codigos.GetValueOrDefault(i, "?")).Order().ToList(),
        }));
    }

    /// <summary>
    /// Prepara una entrega: arma el paquete (para validarlo y registrar su huella) y la deja «Preparada». El paquete se
    /// vuelve a generar idéntico al descargarlo; si la huella cambia, no se entrega.
    /// </summary>
    private static async Task<IResult> CrearEntrega(SolicitudEntregaAn s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, GeneradorPaquetes generador,
        ServicioConsecutivos consecutivos, IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var ids = s.Expedientes.Distinct().ToList();
        if (ids.Count == 0) return Respuestas.Validacion("expedientes", "Elija al menos un expediente.");
        if (ids.Count > 500) return Respuestas.Validacion("expedientes", "Una entrega admite hasta 500 expedientes.");
        var exps = await db.Expedientes.AsNoTracking().Where(e => ids.Contains(e.Id)).ToListAsync(ct);
        if (exps.Count != ids.Count) return Respuestas.Validacion("expedientes", "Hay expedientes que no existen.");
        if (exps.FirstOrDefault(e => e.Fase != FaseArchivo.Historico) is { } noHist)
            return Respuestas.Validacion("expedientes", $"{noHist.Codigo} no está en el archivo histórico: solo se entregan expedientes de conservación permanente.");
        if (exps.FirstOrDefault(e => e.BloqueoLegal) is { } bloqueado) return Respuestas.Validacion("expedientes", $"{bloqueado.Codigo} tiene un bloqueo legal.");
        var activos = (await db.EntregasArchivoNacional.AsNoTracking().Where(x => x.Estado != EstadoEntrega.Rechazada).Select(x => new { x.Codigo, x.Expedientes }).ToListAsync(ct));
        if (activos.FirstOrDefault(a => ids.Any(i => a.Expedientes.Contains(i.ToString(), StringComparison.Ordinal))) is { } otra)
            return Respuestas.Validacion("expedientes", $"Algún expediente ya está en la entrega {otra.Codigo}.");
        if (await SinAccesoAsync(ids, http, db, acceso, ct) is { } error) return Respuestas.Error(error, 403);

        var codigo = await consecutivos.SiguienteAsync("entrega", ct);
        var fecha = reloj.GetUtcNow();
        fecha = new DateTimeOffset(fecha.Ticks - fecha.Ticks % TimeSpan.TicksPerSecond, TimeSpan.Zero);
        var institucion = string.IsNullOrWhiteSpace(s.Institucion) ? await parametros.TextoAsync(ClavesParametro.PreservacionInstitucion, ct) ?? "Archivo Nacional" : s.Institucion.Trim();
        PaqueteArmado r;
        await using (var archivo = Temporal())
            r = await generador.EscribirAsync(ids, archivo, fecha, codigo, s.Descripcion?.Trim() ?? $"Transferencia a {institucion}", ct);
        if (r.Problemas.Count > 0)
            return Respuestas.Error($"No se puede preparar la entrega: {string.Join("; ", r.Problemas.Take(5))}. Atienda primero la integridad de esos archivos.", 409);
        var entrega = new EntregaArchivoNacional
        {
            Codigo = codigo, Institucion = institucion, Descripcion = s.Descripcion?.Trim(), Expedientes = string.Join(',', ids.Order()),
            Documentos = r.Documentos, Archivos = r.Archivos, Bytes = r.Bytes, HuellaPaquete = r.Huella, TamanoPaquete = r.Tamano, GeneradoEn = fecha, CreadoPor = http.User.IdObligatorio(),
        };
        db.EntregasArchivoNacional.Add(entrega);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "preservacion.entrega_preparada", Severidad: SeveridadEvento.Media,
            Descripcion: $"Entrega {codigo} a {institucion} preparada: {exps.Count} expediente(s), {r.Archivos} archivo(s), paquete SHA-256 {r.Huella}.",
            EntidadTipo: "EntregaArchivoNacional", EntidadId: entrega.Id.ToString(), Detalle: new { expedientes = exps.Select(e => e.Codigo), r.Huella, r.Tamano }), ct);
        return Results.Created($"/api/preservacion/entregas/{entrega.Id}", new { entrega.Id, entrega.Codigo, r.Huella, r.Tamano, r.Archivos });
    }

    private static async Task<IResult> PaqueteEntrega(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, GeneradorPaquetes generador,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var x = await db.EntregasArchivoNacional.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, ct);
        if (x is null) return Respuestas.NoEncontrado("La entrega");
        var ids = x.Expedientes.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Guid.Parse).ToList();
        if (await SinAccesoAsync(ids, http, db, acceso, ct) is { } error) return Respuestas.Error(error, 403);
        var archivo = Temporal();
        PaqueteArmado r;
        try { r = await generador.EscribirAsync(ids, archivo, x.GeneradoEn, x.Codigo, x.Descripcion ?? $"Transferencia a {x.Institucion}", ct); }
        catch { await archivo.DisposeAsync(); throw; }
        var igual = r.Huella == x.HuellaPaquete;
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "preservacion.entrega_descarga", igual ? ResultadoEvento.Exito : ResultadoEvento.Fallo,
            igual ? SeveridadEvento.Info : SeveridadEvento.Critica,
            igual ? $"Descarga del paquete de {x.Codigo} (huella verificada)." : $"El paquete de {x.Codigo} ya no coincide con el preparado: {r.Huella} frente a {x.HuellaPaquete}.",
            "EntregaArchivoNacional", id.ToString()), ct);
        if (!igual)
        {
            await archivo.DisposeAsync();
            return Respuestas.Error("El contenido cambió desde que se preparó la entrega (la huella del paquete no coincide). Revise la integridad y prepare una entrega nueva.", 409);
        }
        http.Response.Headers["X-Huella-Sha256"] = r.Huella;
        return Results.File(archivo, "application/zip", $"{x.Codigo}.zip");
    }

    private static async Task<IResult> RegistrarEntrega(Guid id, SolicitudRegistrarEntrega s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var x = await db.EntregasArchivoNacional.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (x is null) return Respuestas.NoEncontrado("La entrega");
        if (x.Estado != EstadoEntrega.Preparada) return Respuestas.Error("La entrega ya se registró.", 409);
        var fecha = s.Fecha ?? reloj.GetUtcNow();
        if (fecha > reloj.GetUtcNow().AddMinutes(5)) return Respuestas.Validacion("fecha", "La fecha de entrega no puede ser futura.");
        x.Estado = EstadoEntrega.Entregada; x.EntregadoEn = fecha; x.MedioEntrega = s.Medio.Trim(); x.OficioRemision = s.Oficio.Trim(); x.EntregadoPor = http.User.IdObligatorio();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "preservacion.entrega", Severidad: SeveridadEvento.Media,
            Descripcion: $"Entrega {x.Codigo} remitida a {x.Institucion} por {x.MedioEntrega} con el oficio {x.OficioRemision} (paquete SHA-256 {x.HuellaPaquete}).",
            EntidadTipo: "EntregaArchivoNacional", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> RegistrarRespuesta(Guid id, SolicitudRespuestaEntrega s, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var x = await db.EntregasArchivoNacional.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (x is null) return Respuestas.NoEncontrado("La entrega");
        if (x.Estado != EstadoEntrega.Entregada) return Respuestas.Error("Primero registre la entrega; la respuesta se anota una sola vez.", 409);
        if (!s.Aceptada && string.IsNullOrWhiteSpace(s.Observaciones)) return Respuestas.Validacion("observaciones", "Anote por qué se rechazó.");
        x.Estado = s.Aceptada ? EstadoEntrega.Aceptada : EstadoEntrega.Rechazada; x.RespuestaEn = s.Fecha ?? reloj.GetUtcNow();
        x.RecibidoPor = s.RecibidoPor.Trim(); x.NumeroRecibo = s.NumeroRecibo?.Trim(); x.Observaciones = s.Observaciones?.Trim();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "preservacion.entrega_respuesta", s.Aceptada ? ResultadoEvento.Exito : ResultadoEvento.Fallo,
            s.Aceptada ? SeveridadEvento.Media : SeveridadEvento.Alta,
            $"{x.Institucion} {(s.Aceptada ? "aceptó" : "rechazó")} la entrega {x.Codigo}" + (x.NumeroRecibo is null ? "" : $" (recibo {x.NumeroRecibo})") + (x.Observaciones is null ? "." : $": {x.Observaciones}"),
            "EntregaArchivoNacional", id.ToString()), ct);
        return Results.NoContent();
    }
}
