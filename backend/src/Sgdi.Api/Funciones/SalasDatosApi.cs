using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.FirmaDigital;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Produccion;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudSalaDatos([Required, MaxLength(200)] string Nombre, [Required, EmailAddress, MaxLength(254)] string Correo,
    [MaxLength(200)] string? Organizacion, [MaxLength(500)] string? Motivo, [Range(1, 90)] int Dias = 15);
public sealed record SalaDatosDto(Guid Id, string EntidadTipo, Guid EntidadId, string Nombre, string Correo, string? Organizacion, string? Motivo,
    DateTimeOffset CreadoEn, DateTimeOffset VenceEn, bool Vigente, DateTimeOffset? RevocadaEn, string? CreadoPor, int Accesos, DateTimeOffset? UltimoAcceso, string? Enlace = null);
public sealed record AccesoSalaDto(string Accion, string? Documento, string? Ip, string? Agente, DateTimeOffset En);
public sealed record SalaPublicaDto(string Empresa, string Titulo, string Codigo, string Tipo, string Nombre, string Correo, DateTimeOffset VenceEn, string? Compartio, bool CodigoEnviado);
public sealed record DocumentoSalaDto(Guid Id, string Codigo, string Titulo, string? TipoDocumental, DateOnly? Fecha, string Archivo, long Tamano, bool Disponible);
public sealed record SolicitudIngresoSala([Required, MaxLength(10)] string Codigo);

/// <summary>
/// Sala de datos: acceso de solo lectura a un expediente o documento para una persona externa, por un enlace que vence. Entra
/// con un código que llega a su correo; cada copia lleva una marca de agua con su nombre y la fecha, y cada consulta queda en un
/// registro que ve quien compartió. Se puede revocar en cualquier momento. Solo se entregan PDF (los que se pueden marcar).
/// </summary>
public static class SalasDatosApi
{
    private const string EncabezadoSesion = "X-Sesion-Sala";
    private static readonly TimeSpan DuracionSesion = TimeSpan.FromHours(4);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/{tipo:regex(^(expedientes|documentos)$)}/{id:guid}/salas", Crear).WithTags("Sala de datos").RequierePermiso(Permisos.DocumentosDescargar);
        app.MapGet("/api/{tipo:regex(^(expedientes|documentos)$)}/{id:guid}/salas", Listar).WithTags("Sala de datos").RequierePermiso(Permisos.DocumentosVer);
        app.MapGet("/api/salas/{sid:guid}/accesos", Accesos).WithTags("Sala de datos").RequierePermiso(Permisos.DocumentosVer);
        app.MapPost("/api/salas/{sid:guid}/revocar", Revocar).WithTags("Sala de datos").RequierePermiso(Permisos.DocumentosVer);
        var p = app.MapGroup("/api/sala").WithTags("Sala de datos (pública)").AllowAnonymous().RequireRateLimiting("auth");
        p.MapGet("/{token}", Ver);
        p.MapPost("/{token}/codigo", EnviarCodigo);
        p.MapPost("/{token}/ingresar", Ingresar);
        p.MapGet("/{token}/documentos", Contenido);
        p.MapGet("/{token}/documentos/{doc:guid}", Archivo);
    }

    private static string Entidad(string tipo) => tipo == "expedientes" ? "Expediente" : "Documento";

    /// <summary>Solo quien administra el expediente o documento lo comparte afuera.</summary>
    private static async Task<(string? Codigo, string? Titulo, IResult? Error)> AdministrableAsync(string entidad, Guid id, HttpContext http, SgdiDbContext db,
        ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct, NivelPermiso minimo = NivelPermiso.Administrar)
    {
        var sol = (await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct)).SinPrestamos();
        if (entidad == "Expediente")
        {
            var e = await ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), sol).Where(x => x.Id == id).Select(x => new { x.Codigo, x.Titulo }).FirstOrDefaultAsync(ct);
            if (e is null) return (null, null, await Documentos.NoVisibleAsync(bitacora, entidad, id, ct));
            var n = await acceso.NivelExpedienteAsync(sol, id, ct);
            if (n < minimo) return (null, null, await Documentos.NivelInsuficienteAsync(bitacora, entidad, id, n, minimo, ct));
            return (e.Codigo, e.Titulo, null);
        }
        var d = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(x => x.Id == id).Select(x => new { x.Codigo, x.Titulo }).FirstOrDefaultAsync(ct);
        if (d is null) return (null, null, await Documentos.NoVisibleAsync(bitacora, entidad, id, ct));
        var nd = await acceso.NivelDocumentoAsync(sol, id, ct);
        if (nd < minimo) return (null, null, await Documentos.NivelInsuficienteAsync(bitacora, entidad, id, nd, minimo, ct));
        return (d.Codigo, d.Titulo, null);
    }

    private static async Task<string> UrlAsync(IServicioParametros parametros, HttpContext http, string token, CancellationToken ct)
    {
        var url = (await parametros.TextoAsync(ClavesParametro.UrlPublica, ct))?.TrimEnd('/');
        if (string.IsNullOrEmpty(url)) url = http.Request.Headers.Origin.ToString().TrimEnd('/');
        return $"{url}/sala/{token}";
    }

    private static async Task<IResult> Crear(string tipo, Guid id, SolicitudSalaDatos s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var entidad = Entidad(tipo);
        var (codigo, titulo, error) = await AdministrableAsync(entidad, id, http, db, acceso, bitacora, ct);
        if (error is not null) return error;
        var token = FirmaExternaApi.NuevoToken();
        var yo = http.User.IdObligatorio();
        var ahora = reloj.GetUtcNow();
        var sala = new SalaDatos
        {
            EntidadTipo = entidad, EntidadId = id, Nombre = s.Nombre.Trim(), Correo = s.Correo.Trim().ToLowerInvariant(), Organizacion = Vacio(s.Organizacion),
            Motivo = Vacio(s.Motivo), TokenHuella = FirmaExternaApi.Huella(token), VenceEn = ahora.AddDays(s.Dias), CreadoPorId = yo, CreadoEn = ahora,
        };
        db.SalasDatos.Add(sala);
        await db.SaveChangesAsync(ct);
        var enlace = await UrlAsync(parametros, http, token, ct);
        var quien = await db.Usuarios.AsNoTracking().Where(u => u.Id == yo).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct);
        await PortalCiudadanoApi.EnviarAsync(http.RequestServices, sala.Correo, sala.Nombre, $"Acceso a {codigo}", "Le compartieron documentos para consultar",
            $"{quien ?? "La institución"} le dio acceso de consulta a «{titulo}» ({codigo}) hasta el {sala.VenceEn.ToOffset(TimeSpan.FromHours(-6)):dd/MM/yyyy}. "
            + (sala.Motivo is null ? "" : $"Motivo: {sala.Motivo}. ") + "Para entrar le pediremos un código que llegará a este correo. El enlace es personal: no lo reenvíe.",
            null, $"/sala/{token}", ct, "sala_datos.acceso", textoBoton: "Consultar los documentos");
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "sala_datos.creada", Severidad: SeveridadEvento.Alta,
            Descripcion: $"Sala de datos de {codigo} para {sala.Nombre} ({FirmaExternaApi.Enmascarar(sala.Correo)}{(sala.Organizacion is null ? "" : ", " + sala.Organizacion)}) hasta el {sala.VenceEn:yyyy-MM-dd}.",
            EntidadTipo: entidad, EntidadId: id.ToString(), Detalle: new { sala = sala.Id, sala.Motivo }), ct);
        return Results.Ok(Dto(sala, quien, 0, null, enlace, ahora));
    }

    private static SalaDatosDto Dto(SalaDatos s, string? creador, int accesos, DateTimeOffset? ultimo, string? enlace, DateTimeOffset ahora)
        => new(s.Id, s.EntidadTipo, s.EntidadId, s.Nombre, s.Correo, s.Organizacion, s.Motivo, s.CreadoEn, s.VenceEn, s.Activa && s.VenceEn > ahora, s.RevocadaEn,
            creador, accesos, ultimo, enlace);

    private static async Task<IResult> Listar(string tipo, Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        var entidad = Entidad(tipo);
        var (_, _, error) = await AdministrableAsync(entidad, id, http, db, acceso, bitacora, ct, NivelPermiso.Editar);
        if (error is not null) return error;
        var salas = await db.SalasDatos.AsNoTracking().Where(s => s.EntidadTipo == entidad && s.EntidadId == id).OrderByDescending(s => s.CreadoEn).Take(50).ToListAsync(ct);
        var ids = salas.Select(s => s.Id).ToList();
        var accesos = await db.AccesosSalaDatos.AsNoTracking().Where(a => ids.Contains(a.SalaId)).GroupBy(a => a.SalaId)
            .Select(g => new { g.Key, N = g.Count(), Ultimo = g.Max(a => a.En) }).ToDictionaryAsync(x => x.Key, ct);
        var personas = salas.Select(s => s.CreadoPorId).Distinct().ToList();
        var nombres = await db.Usuarios.AsNoTracking().Where(u => personas.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
        var ahora = reloj.GetUtcNow();
        return Results.Ok(salas.Select(s => Dto(s, nombres.GetValueOrDefault(s.CreadoPorId), accesos.TryGetValue(s.Id, out var a) ? a.N : 0,
            accesos.TryGetValue(s.Id, out var b) ? b.Ultimo : null, null, ahora)));
    }

    private static async Task<(SalaDatos? Sala, IResult? Error)> PropiaAsync(Guid sid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, NivelPermiso minimo, CancellationToken ct)
    {
        var s = await db.SalasDatos.FirstOrDefaultAsync(x => x.Id == sid, ct);
        if (s is null) return (null, Respuestas.NoEncontrado("La sala de datos"));
        var (_, _, error) = await AdministrableAsync(s.EntidadTipo, s.EntidadId, http, db, acceso, bitacora, ct, minimo);
        return error is null ? (s, null) : (null, error);
    }

    private static async Task<IResult> Accesos(Guid sid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (s, error) = await PropiaAsync(sid, http, db, acceso, bitacora, NivelPermiso.Editar, ct);
        if (error is not null) return error;
        var l = await db.AccesosSalaDatos.AsNoTracking().Where(a => a.SalaId == s!.Id).OrderByDescending(a => a.En).Take(300).ToListAsync(ct);
        var docs = l.Where(a => a.DocumentoId is not null).Select(a => a.DocumentoId!.Value).Distinct().ToList();
        var codigos = await db.Documentos.AsNoTracking().Where(d => docs.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Codigo, ct);
        return Results.Ok(l.Select(a => new AccesoSalaDto(a.Accion, a.DocumentoId is { } d ? codigos.GetValueOrDefault(d) : null, a.Ip, a.Agente, a.En)));
    }

    private static async Task<IResult> Revocar(Guid sid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        var (s, error) = await PropiaAsync(sid, http, db, acceso, bitacora, NivelPermiso.Administrar, ct);
        if (error is not null) return error;
        if (!s!.Activa) return Respuestas.Error("La sala ya estaba revocada.", 409);
        s.Activa = false; s.RevocadaEn = reloj.GetUtcNow(); s.RevocadaPorId = http.User.IdObligatorio(); s.SesionHuella = null; s.CodigoHuella = null;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "sala_datos.revocada", Descripcion: $"Se revocó la sala de datos de {s.Nombre}.",
            EntidadTipo: s.EntidadTipo, EntidadId: s.EntidadId.ToString()), ct);
        return Results.NoContent();
    }

    // ── Pública ──

    private static async Task<(SalaDatos? Sala, IResult? Error)> PorTokenAsync(string token, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 100) return (null, Results.NotFound());
        var h = FirmaExternaApi.Huella(token);
        var s = await db.SalasDatos.FirstOrDefaultAsync(x => x.TokenHuella == h, ct);
        if (s is null) return (null, Respuestas.Error("El enlace no es válido.", 404));
        if (!s.Activa) return (null, Respuestas.Error("El acceso fue revocado.", 410));
        if (s.VenceEn < reloj.GetUtcNow()) return (null, Respuestas.Error("El acceso venció. Pida a quien se lo compartió que lo renueve.", 410));
        return (s, null);
    }

    private static async Task<(string Codigo, string Titulo)> TituloAsync(SgdiDbContext db, SalaDatos s, CancellationToken ct)
        => s.EntidadTipo == "Expediente"
            ? await db.Expedientes.AsNoTracking().Where(e => e.Id == s.EntidadId).Select(e => new ValueTuple<string, string>(e.Codigo, e.Titulo)).FirstAsync(ct)
            : await db.Documentos.AsNoTracking().Where(d => d.Id == s.EntidadId).Select(d => new ValueTuple<string, string>(d.Codigo, d.Titulo)).FirstAsync(ct);

    private static async Task RegistrarAsync(SgdiDbContext db, SalaDatos s, string accion, Guid? doc, HttpContext http, DateTimeOffset en, CancellationToken ct)
    {
        var agente = http.Request.Headers.UserAgent.ToString();
        db.AccesosSalaDatos.Add(new AccesoSalaDatos { SalaId = s.Id, Accion = accion, DocumentoId = doc, Ip = http.Connection.RemoteIpAddress?.ToString(),
            Agente = agente.Length > 300 ? agente[..300] : agente, En = en });
        await db.SaveChangesAsync(ct);
    }

    private static async Task<IResult> Ver(string token, SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var (s, error) = await PorTokenAsync(token, db, reloj, ct);
        if (error is not null) return error;
        var (codigo, titulo) = await TituloAsync(db, s!, ct);
        var quien = await db.Usuarios.AsNoTracking().Where(u => u.Id == s!.CreadoPorId).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct);
        return Results.Ok(new SalaPublicaDto(await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "", titulo, codigo, s!.EntidadTipo, s.Nombre,
            FirmaExternaApi.Enmascarar(s.Correo), s.VenceEn, quien, s.CodigoVenceEn > reloj.GetUtcNow()));
    }

    private static async Task<IResult> EnviarCodigo(string token, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var (s, error) = await PorTokenAsync(token, db, reloj, ct);
        if (error is not null) return error;
        var ahora = reloj.GetUtcNow();
        // El contador se reinicia cada día para que la persona pueda volver otro día.
        if (s!.CodigoVenceEn is { } v && v.AddMinutes(-15).Date < ahora.Date) s.CodigosEnviados = 0;
        if (s.CodigosEnviados >= 6) return Respuestas.Error("Se enviaron demasiados códigos hoy. Intente mañana.", 429);
        if (s.CodigoVenceEn is { } vence && vence - ahora > TimeSpan.FromMinutes(14)) return Respuestas.Error("Espere un minuto antes de pedir otro código.", 429);
        var codigo = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        s.CodigoHuella = FirmaExternaApi.HuellaCodigo(s.Id, codigo); s.CodigoVenceEn = ahora.AddMinutes(15); s.CodigosEnviados++; s.Intentos = 0;
        await db.SaveChangesAsync(ct);
        var (cod, _) = await TituloAsync(db, s, ct);
        await PortalCiudadanoApi.EnviarAsync(http.RequestServices, s.Correo, s.Nombre, $"Código para consultar {cod}", "Su código de acceso",
            $"Use este código para entrar a consultar {cod}.", codigo, null, ct, "sala_datos.codigo");
        return Results.Ok(new { enviado = true, correo = FirmaExternaApi.Enmascarar(s.Correo) });
    }

    private static async Task<IResult> Ingresar(string token, SolicitudIngresoSala p, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        var (s, error) = await PorTokenAsync(token, db, reloj, ct);
        if (error is not null) return error;
        var ahora = reloj.GetUtcNow();
        if (s!.CodigoHuella is null || s.CodigoVenceEn < ahora) return Respuestas.Validacion("codigo", "Pida un código nuevo: el anterior venció.");
        if (s.Intentos >= 5) return Respuestas.Error("Demasiados intentos con un código incorrecto. Pida un código nuevo.", 429);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(FirmaExternaApi.HuellaCodigo(s.Id, p.Codigo)), Encoding.ASCII.GetBytes(s.CodigoHuella)))
        {
            s.Intentos++;
            await db.SaveChangesAsync(ct);
            return Respuestas.Validacion("codigo", "El código no es correcto.");
        }
        var sesion = FirmaExternaApi.NuevoToken();
        s.SesionHuella = FirmaExternaApi.Huella(sesion); s.SesionVenceEn = ahora.Add(DuracionSesion); s.CodigoHuella = null;
        await db.SaveChangesAsync(ct);
        await RegistrarAsync(db, s, "ingreso", null, http, ahora, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "sala_datos.ingreso", Descripcion: $"{s.Nombre} entró a la sala de datos.",
            EntidadTipo: s.EntidadTipo, EntidadId: s.EntidadId.ToString(), Detalle: new { sala = s.Id, ip = http.Connection.RemoteIpAddress?.ToString() }), ct);
        return Results.Ok(new { sesion, venceEn = s.SesionVenceEn });
    }

    private static async Task<(SalaDatos? Sala, IResult? Error)> SesionAsync(string token, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var (s, error) = await PorTokenAsync(token, db, reloj, ct);
        if (error is not null) return (null, error);
        var sesion = http.Request.Headers[EncabezadoSesion].ToString();
        if (sesion.Length == 0) sesion = http.Request.Query["sesion"].ToString();
        if (s!.SesionHuella is null || s.SesionVenceEn < reloj.GetUtcNow() || sesion.Length == 0
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(FirmaExternaApi.Huella(sesion)), Encoding.ASCII.GetBytes(s.SesionHuella)))
            return (null, Respuestas.Error("Su sesión venció: ingrese de nuevo con un código.", 401));
        return (s, null);
    }

    /// <summary>Documentos que se ven en la sala: los vigentes que quien la creó puede ver (y sigue pudiendo ver).</summary>
    internal static async Task<List<Documento>> DocumentosAsync(SgdiDbContext db, ControlAccesoDocumentos acceso, SalaDatos s, CancellationToken ct)
    {
        var sol = (await acceso.SolicitanteAsync(s.CreadoPorId, ct)).SinPrestamos();
        var q = ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(d => d.Estado == EstadoDocumento.Registrado);
        q = s.EntidadTipo == "Expediente" ? q.Where(d => d.ExpedienteId == s.EntidadId) : q.Where(d => d.Id == s.EntidadId);
        return await q.OrderBy(d => d.Folio ?? int.MaxValue).ThenBy(d => d.CreadoEn).Take(500).ToListAsync(ct);
    }

    private static bool EsPdf(VersionDocumento v) => v.TipoContenido == "application/pdf" || v.NombreArchivo.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

    private static async Task<IResult> Contenido(string token, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, TimeProvider reloj, CancellationToken ct)
    {
        var (s, error) = await SesionAsync(token, http, db, reloj, ct);
        if (error is not null) return error;
        var docs = await DocumentosAsync(db, acceso, s!, ct);
        var ids = docs.Select(d => d.Id).ToList();
        var versiones = (await db.Versiones.AsNoTracking().Where(v => ids.Contains(v.DocumentoId) && v.DestruidaEn == null).ToListAsync(ct))
            .GroupBy(v => v.DocumentoId).ToDictionary(g => g.Key, g => g.MaxBy(v => v.Numero)!);
        await RegistrarAsync(db, s!, "lista", null, http, reloj.GetUtcNow(), ct);
        return Results.Ok(docs.Where(d => versiones.ContainsKey(d.Id)).Select(d =>
        {
            var v = versiones[d.Id];
            return new DocumentoSalaDto(d.Id, d.Codigo, d.Titulo, d.TipoDocumental, d.FechaDocumento, v.NombreArchivo, v.Tamano, EsPdf(v));
        }));
    }

    private static async Task<IResult> Archivo(string token, Guid doc, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, VersionesFirmadas versiones,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var (s, error) = await SesionAsync(token, http, db, reloj, ct);
        if (error is not null) return error;
        var d = (await DocumentosAsync(db, acceso, s!, ct)).FirstOrDefault(x => x.Id == doc);
        if (d is null) return Results.NotFound();
        var v = await db.Versiones.AsNoTracking().Where(x => x.DocumentoId == doc && x.DestruidaEn == null).OrderByDescending(x => x.Numero).FirstOrDefaultAsync(ct);
        if (v is null || !EsPdf(v)) return Respuestas.Error("Este documento no se puede consultar en la sala (solo PDF).", 409);
        var ahora = reloj.GetUtcNow();
        var bytes = await versiones.LeerAsync(v, ct);
        var quien = s!.Nombre + (s.Organizacion is null ? "" : $" ({s.Organizacion})");
        var marcado = MarcaAgua.Aplicar(bytes, $"SOLO CONSULTA · {quien}",
            $"{d.Codigo} v{v.Numero} · sala de datos de {quien} · {ahora.ToOffset(TimeSpan.FromHours(-6)):yyyy-MM-dd HH:mm} · prohibida su difusión");
        await RegistrarAsync(db, s, marcado is null ? "documento_sin_marca" : "documento", doc, http, ahora, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "sala_datos.documento",
            Descripcion: $"{s.Nombre} consultó {d.Codigo} v{v.Numero} en la sala de datos{(marcado is null ? " (PDF firmado: sin marca de agua)" : "")}.",
            EntidadTipo: "Documento", EntidadId: doc.ToString(), Detalle: new { sala = s.Id }), ct);
        http.Response.Headers.CacheControl = "no-store";
        return Results.File(marcado ?? bytes, "application/pdf", enableRangeProcessing: false);
    }

    private static string? Vacio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
