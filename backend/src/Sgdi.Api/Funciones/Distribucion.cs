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
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Api.Funciones;

public sealed record DistribucionDto(Guid Id, Guid DocumentoId, string Documento, string? TituloDocumento, string? Remitente, string NivelAcceso, Guid UnidadDestinoId,
    string? UnidadDestino, Guid? UsuarioDestinoId, string? UsuarioDestino, TipoDistribucion Tipo, string? Instruccion, DateOnly? FechaLimite, EstadoDistribucion Estado,
    bool Vencida, string? EnviadoPor, string? AtendidoPor, DateTimeOffset? RecibidoEn, DateTimeOffset? AtendidoEn, string? Respuesta, DateTimeOffset CreadoEn, bool Asignacion = false,
    string? Suplencia = null);
public sealed record DestinoDistribucion(Guid UnidadId, Guid? UsuarioId, TipoDistribucion Tipo, [MaxLength(1000)] string? Instruccion, DateOnly? FechaLimite);
public sealed record SolicitudDistribuir([Required, MinLength(1), MaxLength(50)] DestinoDistribucion[] Destinos);
public sealed record SolicitudAtender([Required, MinLength(3), MaxLength(2000)] string Respuesta);
public sealed record Destinatario(Guid Id, string Nombre, string? Cargo, Guid? UnidadId);
public sealed record ResumenBandeja(int Pendientes, int Recibidas, int Vencidas, int PorVencer, int Asignadas = 0);
public sealed record RecepcionDto(Guid Id, string Codigo, string Titulo, string? Remitente, string? CanalRecepcion, string NivelAcceso, DateOnly? FechaDocumento,
    DateTimeOffset CreadoEn, int Distribuciones, int Pendientes, string? TipoDocumental = null);

/// <summary>Recepción de correspondencia, distribución a unidades o personas y bandeja de trabajo de cada quien.</summary>
public static class RecepcionDistribucion
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var d = app.MapGroup("/api/documentos/{id:guid}/distribuciones").WithTags("Recepción y distribución");
        d.MapGet("/", DeDocumento).RequierePermiso(Permisos.DocumentosVer);
        d.MapPost("/", Distribuir).RequiereAlgunPermiso(Permisos.RecepcionGestionar, Permisos.DocumentosCrear);

        var r = app.MapGroup("/api/recepcion").WithTags("Recepción y distribución");
        r.MapGet("/", Recibidos).RequierePermiso(Permisos.RecepcionGestionar);
        r.MapGet("/destinatarios", Destinatarios).RequiereAlgunPermiso(Permisos.RecepcionGestionar, Permisos.DocumentosCrear);

        var b = app.MapGroup("/api/bandeja").WithTags("Recepción y distribución");
        b.MapGet("/", Bandeja).RequierePermiso(Permisos.DocumentosVer);
        b.MapGet("/resumen", Resumen).RequierePermiso(Permisos.DocumentosVer);
        b.MapPost("/{id:guid}/recibir", Recibir).RequierePermiso(Permisos.DocumentosVer);
        b.MapPost("/{id:guid}/atender", Atender).RequierePermiso(Permisos.DocumentosVer);
        b.MapPost("/{id:guid}/devolver", Devolver).RequierePermiso(Permisos.DocumentosVer);
    }

    internal static IQueryable<DistribucionDto> Proyectar(SgdiDbContext db, IQueryable<Dominio.Archivo.Distribucion> q, DateOnly hoy) => q.Select(x => new DistribucionDto(x.Id, x.DocumentoId,
        x.Documento!.Codigo, x.Documento.Titulo, x.Documento.Remitente, x.Documento.NivelAcceso, x.UnidadDestinoId, x.UnidadDestino != null ? x.UnidadDestino.Nombre : null,
        x.UsuarioDestinoId, x.UsuarioDestino != null ? x.UsuarioDestino.NombreCompleto : null, x.Tipo, x.Instruccion, x.FechaLimite, x.Estado,
        x.FechaLimite != null && x.FechaLimite < hoy && (x.Estado == EstadoDistribucion.Pendiente || x.Estado == EstadoDistribucion.Recibida),
        x.Remitente != null ? x.Remitente.NombreCompleto : null, db.Usuarios.Where(u => u.Id == x.AtendidoPor).Select(u => u.NombreCompleto).FirstOrDefault(),
        x.RecibidoEn, x.AtendidoEn, x.Respuesta, x.CreadoEn, x.Asignacion));

    /// <summary>
    /// Distribuciones dirigidas a la persona o, sin persona, a su unidad. Las de la unidad que la jefatura ya asignó a un funcionario
    /// salen de la bandeja de los demás: se siguen por la asignación (y vuelven si el funcionario la devuelve).
    /// Con suplencia vigente incluye la bandeja personal del titular y, si suple la jefatura, lo que llega a la unidad del titular.
    /// </summary>
    internal static IQueryable<Dominio.Archivo.Distribucion> Mias(SgdiDbContext db, Solicitante s)
    {
        var sup = s.Suplidos;
        var haySup = sup.Length > 0;
        var unidSup = s.UnidadesSuplidas;
        var hayUnidSup = unidSup.Length > 0;
        var unidades = s.Unidades;
        return db.Distribuciones.AsNoTracking().Where(x => x.UsuarioDestinoId == s.UsuarioId
            || (haySup && x.UsuarioDestinoId != null && sup.Contains(x.UsuarioDestinoId.Value))
            || (x.UsuarioDestinoId == null && (unidades.Contains(x.UnidadDestinoId) || (hayUnidSup && unidSup.Contains(x.UnidadDestinoId)))
                && !db.Distribuciones.Any(a => a.OrigenId == x.Id && a.Estado != EstadoDistribucion.Devuelta)));
    }

    /// <summary>Marca «en suplencia de …» lo que la persona ve por una suplencia.</summary>
    internal static List<DistribucionDto> Marcar(List<DistribucionDto> lista, Solicitante s)
        => s.Suplencias.Count == 0 ? lista : [.. lista.Select(x => x with { Suplencia = s.TitularSuplido(x.UsuarioDestinoId, x.UnidadDestinoId) })];

    /// <summary>¿La persona puede actuar sobre esta distribución? (suya, de su unidad o de alguien a quien suple).</summary>
    private static bool Alcanza(Dominio.Archivo.Distribucion x, Solicitante s)
        => x.UsuarioDestinoId == s.UsuarioId || (x.UsuarioDestinoId is { } u && s.Suplidos.Contains(u))
            || (x.UsuarioDestinoId == null && (x.UnidadDestinoId == s.UnidadId || s.UnidadesSuplidas.Contains(x.UnidadDestinoId)));

    /// <summary>Nombre para avisos y bitácora: «José Chaves» o «José Chaves, en suplencia de Mariela Jiménez».</summary>
    private static async Task<string?> ActorAsync(SgdiDbContext db, Solicitante s, Dominio.Archivo.Distribucion d, CancellationToken ct)
    {
        var nombre = await NombreAsync(db, s.UsuarioId, ct);
        return s.TitularSuplido(d.UsuarioDestinoId, d.UnidadDestinoId) is { } t ? $"{nombre}, en suplencia de {t}" : nombre;
    }

    private static string EnSuplencia(Solicitante s, Dominio.Archivo.Distribucion d)
        => s.TitularSuplido(d.UsuarioDestinoId, d.UnidadDestinoId) is { } t ? $" (en suplencia de {t})" : "";

    internal static DateOnly Hoy(TimeProvider reloj) => DateOnly.FromDateTime(reloj.GetUtcNow().UtcDateTime);

    private static async Task<IResult> DeDocumento(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, TimeProvider reloj, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        if (!await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).AnyAsync(d => d.Id == id, ct)) return Respuestas.NoEncontrado("El documento");
        return Results.Ok(await Proyectar(db, db.Distribuciones.AsNoTracking().Where(x => x.DocumentoId == id).OrderBy(x => x.CreadoEn), Hoy(reloj)).ToListAsync(ct));
    }

    internal static async Task<IResult> Distribuir(Guid id, SolicitudDistribuir s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        ServicioNotificaciones avisos, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(d => d.Id == id).Select(d => new { d.Codigo, d.Estado, d.NivelAcceso, d.Titulo }).FirstOrDefaultAsync(ct);
        if (doc is null) return await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct);
        var nivel = await acceso.NivelDocumentoAsync(sol.SinPrestamos(), id, ct);
        if (nivel < NivelPermiso.Editar) return await Documentos.NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Editar, ct);
        if (doc.Estado != EstadoDocumento.Registrado) return Respuestas.Error("Solo se distribuyen documentos vigentes.", 409);

        var unidades = s.Destinos.Select(x => x.UnidadId).Distinct().ToArray();
        var usuarios = s.Destinos.Where(x => x.UsuarioId != null).Select(x => x.UsuarioId!.Value).Distinct().ToArray();
        var unidadesValidas = await db.Unidades.Where(u => unidades.Contains(u.Id) && u.Activa).Select(u => u.Id).ToListAsync(ct);
        var usuariosValidos = await db.Usuarios.Where(u => usuarios.Contains(u.Id) && u.Activo).Select(u => new { u.Id, u.UnidadId }).ToListAsync(ct);
        var errores = new List<string>();
        foreach (var x in s.Destinos)
        {
            if (!unidadesValidas.Contains(x.UnidadId)) errores.Add("Una de las unidades destino no existe o está inactiva.");
            else if (x.UsuarioId is { } uid && usuariosValidos.FirstOrDefault(u => u.Id == uid) is not { } u) errores.Add("Una de las personas destino no existe o está inactiva.");
            else if (x.UsuarioId is { } uid2 && usuariosValidos.First(u => u.Id == uid2).UnidadId != x.UnidadId) errores.Add("La persona destino no pertenece a la unidad indicada.");
        }
        if (s.Destinos.GroupBy(x => (x.UnidadId, x.UsuarioId)).Any(g => g.Count() > 1)) errores.Add("Hay destinos repetidos.");
        var yaEnviados = await db.Distribuciones.Where(x => x.DocumentoId == id && x.Estado != EstadoDistribucion.Devuelta).Select(x => new { x.UnidadDestinoId, x.UsuarioDestinoId }).ToListAsync(ct);
        if (s.Destinos.Any(x => yaEnviados.Any(y => y.UnidadDestinoId == x.UnidadId && y.UsuarioDestinoId == x.UsuarioId))) errores.Add("El documento ya se envió a uno de esos destinos.");
        if (errores.Count > 0) return Results.ValidationProblem(new Dictionary<string, string[]> { ["destinos"] = [.. errores.Distinct()] }, title: "Hay destinos por corregir.");

        var nuevas = s.Destinos.Select(x => new Dominio.Archivo.Distribucion
        {
            DocumentoId = id, UnidadDestinoId = x.UnidadId, UsuarioDestinoId = x.UsuarioId, Tipo = x.Tipo, Instruccion = x.Instruccion?.Trim(),
            FechaLimite = x.Tipo == TipoDistribucion.Tramite ? x.FechaLimite : null, EnviadoPor = sol.UsuarioId,
        }).ToList();
        db.Distribuciones.AddRange(nuevas);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.distribucion", Severidad: doc.NivelAcceso is "CON" or "RES" ? SeveridadEvento.Media : SeveridadEvento.Info,
            Descripcion: $"Distribución de {doc.Codigo} a {nuevas.Count} destino(s).", EntidadTipo: "Documento", EntidadId: id.ToString(),
            Detalle: nuevas.Select(n => new { n.UnidadDestinoId, n.UsuarioDestinoId, tipo = n.Tipo.ToString(), n.FechaLimite })), ct);
        // El aviso no revela el título de lo confidencial o restringido: solo el código.
        var etiqueta = doc.NivelAcceso is "CON" or "RES" ? doc.Codigo : $"{doc.Codigo} «{doc.Titulo}»";
        var quien = await db.Usuarios.AsNoTracking().Where(u => u.Id == sol.UsuarioId).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct);
        foreach (var n in nuevas)
            await avisos.ADestinoAsync(n.UnidadDestinoId, n.UsuarioDestinoId, AvisosBandeja.Recibida(etiqueta, n.Tipo, n.Instruccion, n.FechaLimite, quien), sol.UsuarioId, ct);
        return Results.Ok(new { distribuidas = nuevas.Count });
    }

    private static async Task<IResult> Recibidos(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct, string? texto = null, int pagina = 1, int tamano = 25)
    {
        tamano = Math.Clamp(tamano, 5, 200);
        pagina = Math.Max(1, pagina);
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var q = ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(d => d.CanalRecepcion != null);
        if (!string.IsNullOrWhiteSpace(texto))
        {
            var t = $"%{texto.Trim()}%";
            q = db.Database.IsNpgsql()
                ? q.Where(d => EF.Functions.ILike(d.Titulo, t) || EF.Functions.ILike(d.Codigo, t) || EF.Functions.ILike(d.Remitente!, t))
                : q.Where(d => d.Titulo.Contains(texto) || d.Codigo.Contains(texto));
        }
        var total = await q.CountAsync(ct);
        var lista = await q.OrderByDescending(d => d.CreadoEn).Skip((pagina - 1) * tamano).Take(tamano)
            .Select(d => new RecepcionDto(d.Id, d.Codigo, d.Titulo, d.Remitente, d.CanalRecepcion, d.NivelAcceso, d.FechaDocumento, d.CreadoEn,
                d.Distribuciones.Count(x => x.Estado != EstadoDistribucion.Devuelta),
                d.Distribuciones.Count(x => x.Estado == EstadoDistribucion.Pendiente || x.Estado == EstadoDistribucion.Recibida), d.TipoDocumental))
            .ToListAsync(ct);
        return Results.Ok(new Pagina<RecepcionDto>(lista, total, pagina, tamano));
    }

    private static async Task<IResult> Destinatarios(SgdiDbContext db, CancellationToken ct)
        => Results.Ok(await db.Usuarios.AsNoTracking().Where(u => u.Activo).OrderBy(u => u.NombreCompleto)
            .Select(u => new Destinatario(u.Id, u.NombreCompleto, u.Cargo, u.UnidadId)).ToListAsync(ct));

    /// <summary>estado: pendientes (pendiente o recibida), atendidas, devueltas o todas.</summary>
    private static async Task<IResult> Bandeja(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, TimeProvider reloj, CancellationToken ct,
        string estado = "pendientes", int pagina = 1, int tamano = 25, bool asignadas = false)
    {
        tamano = Math.Clamp(tamano, 5, 200);
        pagina = Math.Max(1, pagina);
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var q = Mias(db, sol);
        var sup = sol.Suplidos;
        if (asignadas) q = q.Where(x => x.Asignacion && x.UsuarioDestinoId != null && (x.UsuarioDestinoId == sol.UsuarioId || sup.Contains(x.UsuarioDestinoId.Value)));
        q = estado switch
        {
            "atendidas" => q.Where(x => x.Estado == EstadoDistribucion.Atendida),
            "devueltas" => q.Where(x => x.Estado == EstadoDistribucion.Devuelta),
            "todas" => q,
            _ => q.Where(x => x.Estado == EstadoDistribucion.Pendiente || x.Estado == EstadoDistribucion.Recibida),
        };
        var total = await q.CountAsync(ct);
        var lista = await Proyectar(db, q.OrderBy(x => x.FechaLimite == null).ThenBy(x => x.FechaLimite).ThenByDescending(x => x.CreadoEn)
            .Skip((pagina - 1) * tamano).Take(tamano), Hoy(reloj)).ToListAsync(ct);
        return Results.Ok(new Pagina<DistribucionDto>(Marcar(lista, sol), total, pagina, tamano));
    }

    private static async Task<IResult> Resumen(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, TimeProvider reloj, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var hoy = Hoy(reloj);
        var abiertas = Mias(db, sol).Where(x => x.Estado == EstadoDistribucion.Pendiente || x.Estado == EstadoDistribucion.Recibida);
        var sup = sol.Suplidos;
        return Results.Ok(new ResumenBandeja(
            await abiertas.CountAsync(x => x.Estado == EstadoDistribucion.Pendiente, ct),
            await abiertas.CountAsync(x => x.Estado == EstadoDistribucion.Recibida, ct),
            await abiertas.CountAsync(x => x.FechaLimite != null && x.FechaLimite < hoy, ct),
            await abiertas.CountAsync(x => x.FechaLimite != null && x.FechaLimite >= hoy && x.FechaLimite <= hoy.AddDays(2), ct),
            await abiertas.CountAsync(x => x.Asignacion && x.UsuarioDestinoId != null && (x.UsuarioDestinoId == sol.UsuarioId || sup.Contains(x.UsuarioDestinoId.Value)), ct)));
    }

    private static async Task<(Dominio.Archivo.Distribucion? D, Solicitante S)> PropiaAsync(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var d = await db.Distribuciones.Include(x => x.Documento).FirstOrDefaultAsync(x => x.Id == id, ct);
        return (d is not null && Alcanza(d, sol) ? d : null, sol);
    }

    private static async Task<IResult> Recibir(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var (d, sol) = await PropiaAsync(id, http, db, acceso, ct);
        if (d is null) return Respuestas.NoEncontrado("La distribución");
        if (d.Estado != EstadoDistribucion.Pendiente) return Results.NoContent();
        d.Estado = EstadoDistribucion.Recibida; d.RecibidoEn = reloj.GetUtcNow(); d.RecibidoPor = sol.UsuarioId;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "distribucion.recibo", Descripcion: $"Acuse de recibo de {d.Documento!.Codigo}{EnSuplencia(sol, d)}.",
            EntidadTipo: "Documento", EntidadId: d.DocumentoId.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Acuse automático: cuando la persona abre un documento que le distribuyeron o asignaron a ella (no a su unidad en general),
    /// lo que tenía sin leer pasa a recibido. Queda en la bitácora como acuse automático.
    /// Con suplencia, abrir el documento también acusa lo que era para el titular (lo recibe su oficina, en manos del suplente).
    /// </summary>
    internal static async Task<int> AcusarAlAbrirAsync(SgdiDbContext db, IRegistroBitacora bitacora, Solicitante sol, Guid documento, string codigo, CancellationToken ct)
    {
        var usuario = sol.UsuarioId;
        var sup = sol.Suplidos;
        var pendientes = await db.Distribuciones.Where(x => x.DocumentoId == documento && x.UsuarioDestinoId != null
            && (x.UsuarioDestinoId == usuario || sup.Contains(x.UsuarioDestinoId.Value)) && x.Estado == EstadoDistribucion.Pendiente).ToListAsync(ct);
        if (pendientes.Count == 0) return 0;
        var ahora = DateTimeOffset.UtcNow;
        foreach (var x in pendientes) { x.Estado = EstadoDistribucion.Recibida; x.RecibidoEn = ahora; x.RecibidoPor = usuario; }
        await db.SaveChangesAsync(ct);
        var suplidos = pendientes.Select(x => sol.TitularSuplido(x.UsuarioDestinoId, x.UnidadDestinoId)).OfType<string>().Distinct().ToList();
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "distribucion.recibo",
            Descripcion: $"Acuse de recibo automático de {codigo} al abrirlo{(suplidos.Count > 0 ? $" (en suplencia de {string.Join(", ", suplidos)})" : "")}.",
            EntidadTipo: "Documento", EntidadId: documento.ToString(), Detalle: new { automatico = true, distribuciones = pendientes.Count, suplencia = suplidos }), ct);
        return pendientes.Count;
    }

    private static async Task<IResult> Atender(Guid id, SolicitudAtender s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        TimeProvider reloj, ServicioNotificaciones avisos, CancellationToken ct)
    {
        var (d, sol) = await PropiaAsync(id, http, db, acceso, ct);
        if (d is null) return Respuestas.NoEncontrado("La distribución");
        if (d.Estado is EstadoDistribucion.Atendida or EstadoDistribucion.Devuelta) return Respuestas.Error("La distribución ya se cerró.", 409);
        var ahora = reloj.GetUtcNow();
        d.RecibidoEn ??= ahora;
        d.Estado = EstadoDistribucion.Atendida; d.AtendidoEn = ahora; d.AtendidoPor = sol.UsuarioId; d.Respuesta = s.Respuesta.Trim();
        var origen = await CerrarOrigenAsync(db, d, ahora, ct);
        await db.SaveChangesAsync(ct);
        var actor = await ActorAsync(db, sol, d, ct);
        if (origen is not null && origen.EnviadoPor != d.EnviadoPor)
            await avisos.AUsuariosAsync([origen.EnviadoPor], AvisosBandeja.Atendida(d.Documento!.Codigo, d.Respuesta, actor, $"/documentos/{d.DocumentoId}"), sol.UsuarioId, ct);
        await avisos.AUsuariosAsync([d.EnviadoPor], AvisosBandeja.Atendida(d.Documento!.Codigo, d.Respuesta, actor, $"/documentos/{d.DocumentoId}"), sol.UsuarioId, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "distribucion.atencion", Descripcion: $"Atención de {d.Documento!.Codigo}{EnSuplencia(sol, d)}: {Recortar(d.Respuesta, 200)}",
            EntidadTipo: "Documento", EntidadId: d.DocumentoId.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Devolver(Guid id, SolicitudMotivo s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        TimeProvider reloj, ServicioNotificaciones avisos, CancellationToken ct)
    {
        var (d, sol) = await PropiaAsync(id, http, db, acceso, ct);
        if (d is null) return Respuestas.NoEncontrado("La distribución");
        if (d.Estado is EstadoDistribucion.Atendida or EstadoDistribucion.Devuelta) return Respuestas.Error("La distribución ya se cerró.", 409);
        d.Estado = EstadoDistribucion.Devuelta; d.AtendidoEn = reloj.GetUtcNow(); d.AtendidoPor = sol.UsuarioId; d.Respuesta = s.Motivo.Trim();
        await db.SaveChangesAsync(ct);
        await avisos.AUsuariosAsync([d.EnviadoPor], AvisosBandeja.Devuelta(d.Documento!.Codigo, d.Respuesta, await ActorAsync(db, sol, d, ct), $"/documentos/{d.DocumentoId}"), sol.UsuarioId, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "distribucion.devolucion", Severidad: SeveridadEvento.Media,
            Descripcion: $"Devolución de {d.Documento!.Codigo}{EnSuplencia(sol, d)} a quien lo distribuyó: {Recortar(d.Respuesta, 200)}", EntidadTipo: "Documento", EntidadId: d.DocumentoId.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Respuesta vinculada: al emitirse la respuesta, se atiende lo que el documento original tenía abierto para quien la redactó
    /// o la emitió (lo suyo, lo de su unidad sin asignar y lo de quien suple). Primero las asignaciones, para que cierren su origen.
    /// Lo de otras personas sigue abierto: cada quien responde lo suyo.
    /// </summary>
    internal static async Task<int> AtenderConRespuestaAsync(SgdiDbContext db, IRegistroBitacora bitacora, ServicioNotificaciones avisos,
        IReadOnlyList<Solicitante> personas, Guid original, Guid respuesta, string nombreRespuesta, DateTimeOffset ahora, CancellationToken ct)
    {
        var abiertas = await db.Distribuciones.Include(x => x.Documento).Where(x => x.DocumentoId == original
            && (x.Estado == EstadoDistribucion.Pendiente || x.Estado == EstadoDistribucion.Recibida)).ToListAsync(ct);
        if (abiertas.Count == 0) return 0;
        var texto = $"Respondido con {nombreRespuesta}.";
        var cerradas = 0;
        foreach (var d in abiertas.OrderByDescending(x => x.Asignacion))
        {
            // Pudo cerrarla ya una asignación de esta misma vuelta (CerrarOrigenAsync).
            if (d.Estado is EstadoDistribucion.Atendida or EstadoDistribucion.Devuelta) continue;
            var s = personas.FirstOrDefault(p => Alcanza(d, p));
            if (s is null) continue;
            // Lo enviado a la unidad que ya se asignó a alguien lo cierra esa asignación, no la respuesta.
            if (d.UsuarioDestinoId is null && await db.Distribuciones.AnyAsync(a => a.OrigenId == d.Id && a.Estado != EstadoDistribucion.Devuelta, ct)) continue;
            d.RecibidoEn ??= ahora;
            d.RecibidoPor ??= s.UsuarioId;
            d.Estado = EstadoDistribucion.Atendida; d.AtendidoEn = ahora; d.AtendidoPor = s.UsuarioId; d.Respuesta = texto;
            var origen = await CerrarOrigenAsync(db, d, ahora, ct);
            await db.SaveChangesAsync(ct);
            cerradas++;
            var actor = await ActorAsync(db, s, d, ct);
            var enlace = $"/documentos/{respuesta}";
            if (origen is not null && origen.EnviadoPor != d.EnviadoPor)
                await avisos.AUsuariosAsync([origen.EnviadoPor], AvisosBandeja.Atendida(d.Documento!.Codigo, d.Respuesta, actor, enlace), s.UsuarioId, ct);
            await avisos.AUsuariosAsync([d.EnviadoPor], AvisosBandeja.Atendida(d.Documento!.Codigo, d.Respuesta, actor, enlace), s.UsuarioId, ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "distribucion.atencion",
                Descripcion: $"Atención de {d.Documento!.Codigo}{EnSuplencia(s, d)} con la respuesta {nombreRespuesta}.",
                EntidadTipo: "Documento", EntidadId: d.DocumentoId.ToString(), Detalle: new { respuesta, distribucion = d.Id, automatico = true }), ct);
        }
        return cerradas;
    }

    /// <summary>
    /// Si la asignación salió de una distribución a la unidad y ya no quedan otras asignaciones abiertas de ella, la cierra con la
    /// misma respuesta: quien envió el documento a la unidad ve que se atendió.
    /// </summary>
    internal static async Task<Dominio.Archivo.Distribucion?> CerrarOrigenAsync(SgdiDbContext db, Dominio.Archivo.Distribucion d, DateTimeOffset ahora, CancellationToken ct)
    {
        if (d.OrigenId is not { } oid) return null;
        var origen = await db.Distribuciones.FirstOrDefaultAsync(x => x.Id == oid, ct);
        if (origen is null || origen.Estado is EstadoDistribucion.Atendida or EstadoDistribucion.Devuelta) return null;
        var otras = await db.Distribuciones.AnyAsync(x => x.OrigenId == oid && x.Id != d.Id
            && (x.Estado == EstadoDistribucion.Pendiente || x.Estado == EstadoDistribucion.Recibida), ct);
        if (otras) return null;
        origen.RecibidoEn ??= ahora;
        origen.Estado = EstadoDistribucion.Atendida; origen.AtendidoEn = ahora; origen.AtendidoPor = d.AtendidoPor; origen.Respuesta = d.Respuesta;
        return origen;
    }

    private static Task<string?> NombreAsync(SgdiDbContext db, Guid id, CancellationToken ct)
        => db.Usuarios.AsNoTracking().Where(u => u.Id == id).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct);

    private static string Recortar(string t, int n) => t.Length <= n ? t : t[..n] + "…";
}
