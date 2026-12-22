using System.Globalization;
using System.Linq.Expressions;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record CorreoHistorialDto(Guid Id, DateTimeOffset CreadoEn, string Tipo, string Categoria, string CategoriaNombre, string Color, string Titulo,
    Guid UsuarioId, string Persona, string NombreUsuario, string? Unidad, string? Destino, string Estado, int Intentos, string? Error,
    DateTimeOffset? EnviadoEn, DateTimeOffset? ConfirmadoEn, bool Leida, DateTimeOffset? LeidaEn);
public sealed record CorreoDetalleDto(CorreoHistorialDto Correo, string? Mensaje, string? Enlace, string? IdCorreoExterno, DateTimeOffset? ProximoIntento,
    string CorreoActual, bool PersonaActiva, bool PersonaRecibeCorreos);
/// <param name="Habilitado">Parámetro «Enviar avisos por correo»: apagado, ningún aviso sale por correo y esta lista queda vacía.</param>
/// <param name="Configurado">El servicio de correo tiene lo necesario para enviar.</param>
public sealed record ResumenCorreosDto(int Total, int Pendientes, int Enviados, int Confirmados, int Errores, int SinCorreo, int Leidos,
    bool Habilitado = true, bool Configurado = true, string? Servicio = null);
public sealed record CorreoPortalDto(Guid Id, DateTimeOffset CreadoEn, string Para, string Nombre, string Asunto, string Tipo, string TipoNombre,
    string Estado, string? Error, string? Solicitud);
public sealed record CorreosPortalDto(Pagina<CorreoPortalDto> Pagina, int Total, int Enviados, int Errores);
public sealed record OpcionDto(string Valor, string Nombre, string? Color = null);
public sealed record OpcionesCorreosDto(IReadOnlyList<OpcionDto> Categorias, IReadOnlyList<OpcionDto> Unidades, IReadOnlyList<OpcionDto> Tipos);

/// <summary>
/// Historial de los avisos y correos enviados por el sistema, para que la administración compruebe si a una persona le llegó una
/// notificación: a qué dirección se envió, si el servicio de correo la aceptó, si el servidor de destino la confirmó, el error si
/// lo hubo y si la persona la leyó en la aplicación. Nunca muestra el contenido de documentos: solo el aviso.
/// </summary>
public static class HistorialCorreosApi
{
    /// <summary>Estados que ve la administración. «Enviado» es aceptado por el servicio de correo; «Confirmado», aceptado por el servidor de destino.</summary>
    public static class Estados
    {
        public const string Pendiente = "pendiente", Enviado = "enviado", Confirmado = "confirmado", Error = "error", SinCorreo = "sin_correo", Todos = "todos";
    }

    private sealed record Filtro(DateTimeOffset? Desde, DateTimeOffset? Hasta, Guid? UsuarioId, string? Persona, Guid? UnidadId, string? Categoria,
        string? Tipo, string? Estado, bool? Leida, string? Texto);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/correo/historial").WithTags("Notificaciones")
            .RequiereAlgunPermiso(Permisos.ParametrosGestionar, Permisos.BitacoraVer);
        g.MapGet("/", Buscar);
        g.MapGet("/resumen", Resumen);
        g.MapGet("/opciones", Opciones);
        g.MapGet("/exportar", Exportar);
        g.MapGet("/portal", Portal);
        g.MapGet("/{id:guid}", Detalle);
        app.MapPost("/api/correo/historial/{id:guid}/reintentar", ReintentarUno).WithTags("Notificaciones")
            .RequierePermiso(Permisos.ParametrosGestionar);
    }

    private static Filtro Leer(HttpRequest r)
    {
        string? Q(string k) => r.Query.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v.ToString().Trim() : null;
        DateTimeOffset? F(string k) => DateTimeOffset.TryParse(Q(k), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
        Guid? G(string k) => Guid.TryParse(Q(k), out var id) ? id : null;
        bool? leida = Q("leida") switch { "si" => true, "no" => false, _ => null };
        return new Filtro(F("desde"), F("hasta"), G("usuarioId"), Q("persona"), G("unidadId"), Q("categoria"), Q("tipo"), Q("estado")?.ToLowerInvariant(), leida, Q("texto"));
    }

    private static async Task<IQueryable<Notificacion>> AplicarAsync(SgdiDbContext db, Filtro f, bool conEstado, CancellationToken ct)
    {
        var npgsql = db.Database.IsNpgsql();
        var q = db.Notificaciones.AsNoTracking();
        if (f.Desde is { } d) q = q.Where(n => n.CreadoEn >= d.ToUniversalTime());
        if (f.Hasta is { } h) q = q.Where(n => n.CreadoEn <= h.ToUniversalTime());
        if (f.UsuarioId is { } u) q = q.Where(n => n.UsuarioId == u);
        if (f.UnidadId is { } un)
        {
            var unidades = await UnidadYDescendientesAsync(db, un, ct);
            q = q.Where(n => n.Usuario!.UnidadId != null && unidades.Contains(n.Usuario.UnidadId.Value));
        }
        if (f.Tipo is { } t) q = q.Where(n => n.Tipo == t);
        if (f.Categoria is { } c) q = q.Where(PorCategoria(c));
        if (f.Leida is { } l) q = q.Where(n => n.Leida == l);
        if (f.Persona is { } p)
        {
            var patron = $"%{p}%";
            q = npgsql
                ? q.Where(n => EF.Functions.ILike(n.Usuario!.NombreCompleto, patron) || EF.Functions.ILike(n.Usuario.NombreUsuario, patron)
                    || EF.Functions.ILike(n.Usuario.Correo, patron) || EF.Functions.ILike(n.CorreoDestino!, patron))
                : q.Where(n => n.Usuario!.NombreCompleto.Contains(p) || n.Usuario.NombreUsuario.Contains(p) || n.Usuario.Correo.Contains(p)
                    || (n.CorreoDestino != null && n.CorreoDestino.Contains(p)));
        }
        if (f.Texto is { } x)
        {
            var patron = $"%{x}%";
            q = npgsql
                ? q.Where(n => EF.Functions.ILike(n.Titulo, patron) || EF.Functions.ILike(n.Tipo, patron) || EF.Functions.ILike(n.Mensaje!, patron)
                    || EF.Functions.ILike(n.ErrorCorreo!, patron))
                : q.Where(n => n.Titulo.Contains(x) || n.Tipo.Contains(x) || (n.Mensaje != null && n.Mensaje.Contains(x)));
        }
        if (conEstado)
        {
            q = f.Estado switch
            {
                Estados.Pendiente => q.Where(n => n.Correo == EstadoCorreo.Pendiente),
                Estados.Enviado => q.Where(n => n.Correo == EstadoCorreo.Enviado && n.CorreoConfirmadoEn == null),
                Estados.Confirmado => q.Where(n => n.Correo == EstadoCorreo.Enviado && n.CorreoConfirmadoEn != null),
                Estados.Error => q.Where(n => n.Correo == EstadoCorreo.Error),
                Estados.SinCorreo => q.Where(n => n.Correo == EstadoCorreo.NoAplica),
                Estados.Todos => q,
                // Por omisión: solo lo que se intentó enviar por correo.
                _ => q.Where(n => n.Correo != EstadoCorreo.NoAplica),
            };
        }
        return q;
    }

    /// <summary>Filtro por categoría: el tipo empieza por alguno de sus prefijos («general» = ninguno de los conocidos).</summary>
    private static Expression<Func<Notificacion, bool>> PorCategoria(string codigo)
    {
        var categoria = CatalogoAvisos.Categorias.FirstOrDefault(c => c.Codigo == codigo);
        var prefijos = categoria?.Prefijos ?? CatalogoAvisos.Categorias.SelectMany(c => c.Prefijos).ToList();
        var n = Expression.Parameter(typeof(Notificacion), "n");
        var tipo = Expression.Property(n, nameof(Notificacion.Tipo));
        var empieza = typeof(string).GetMethod(nameof(string.StartsWith), [typeof(string)])!;
        Expression? cuerpo = null;
        foreach (var p in prefijos)
        {
            Expression e = Expression.Call(tipo, empieza, Expression.Constant(p));
            cuerpo = cuerpo is null ? e : Expression.OrElse(cuerpo, e);
        }
        cuerpo ??= Expression.Constant(false);
        if (categoria is null) cuerpo = Expression.Not(cuerpo);
        return Expression.Lambda<Func<Notificacion, bool>>(cuerpo, n);
    }

    private static async Task<List<Guid>> UnidadYDescendientesAsync(SgdiDbContext db, Guid raiz, CancellationToken ct)
    {
        var todas = await db.Unidades.AsNoTracking().Select(u => new { u.Id, u.UnidadPadreId }).ToListAsync(ct);
        var hijos = todas.Where(u => u.UnidadPadreId != null).ToLookup(u => u.UnidadPadreId!.Value, u => u.Id);
        var resultado = new List<Guid> { raiz };
        for (var i = 0; i < resultado.Count && resultado.Count < 5000; i++)
            foreach (var h in hijos[resultado[i]]) if (!resultado.Contains(h)) resultado.Add(h);
        return resultado;
    }

    public static string EstadoDe(EstadoCorreo correo, DateTimeOffset? confirmado) => correo switch
    {
        EstadoCorreo.Pendiente => Estados.Pendiente,
        EstadoCorreo.Enviado => confirmado is null ? Estados.Enviado : Estados.Confirmado,
        EstadoCorreo.Error => Estados.Error,
        _ => Estados.SinCorreo,
    };

    private static IQueryable<CorreoHistorialDto> Proyectar(IQueryable<Notificacion> q) => q.Select(n => new CorreoHistorialDto(
        n.Id, n.CreadoEn, n.Tipo, "", "", "", n.Titulo, n.UsuarioId, n.Usuario!.NombreCompleto, n.Usuario.NombreUsuario,
        n.Usuario.Unidad != null ? n.Usuario.Unidad.Nombre : null,
        n.Correo == EstadoCorreo.NoAplica ? null : (n.CorreoDestino ?? n.Usuario.Correo),
        n.Correo == EstadoCorreo.Pendiente ? Estados.Pendiente
            : n.Correo == EstadoCorreo.Enviado ? (n.CorreoConfirmadoEn == null ? Estados.Enviado : Estados.Confirmado)
            : n.Correo == EstadoCorreo.Error ? Estados.Error : Estados.SinCorreo,
        n.IntentosCorreo, n.ErrorCorreo, n.CorreoEnviadoEn, n.CorreoConfirmadoEn, n.Leida, n.LeidaEn));

    private static CorreoHistorialDto ConCategoria(CorreoHistorialDto d)
    {
        var c = CatalogoAvisos.De(d.Tipo);
        return d with { Categoria = c.Codigo, CategoriaNombre = c.Nombre, Color = c.Color };
    }

    private static async Task<IResult> Buscar(HttpRequest req, SgdiDbContext db, CancellationToken ct, int pagina = 1, int tamano = 50)
    {
        tamano = Math.Clamp(tamano, 10, 200);
        pagina = Math.Max(1, pagina);
        var q = await AplicarAsync(db, Leer(req), true, ct);
        var total = await q.CountAsync(ct);
        var lista = await Proyectar(q.OrderByDescending(n => n.CreadoEn).ThenBy(n => n.Id).Skip((pagina - 1) * tamano).Take(tamano)).ToListAsync(ct);
        return Results.Ok(new Pagina<CorreoHistorialDto>(lista.Select(ConCategoria).ToList(), total, pagina, tamano));
    }

    private static readonly Dictionary<string, string> TiposPortal = new()
    {
        ["cuenta.activacion"] = "Activación de cuenta", ["cuenta.recuperacion"] = "Cambio de contraseña", ["cuenta.existente"] = "Registro repetido",
        ["solicitud.recibo"] = "Acuse de solicitud", ["solicitud.respuesta"] = "Respuesta de solicitud",
        ["solicitud.complemento"] = "Documentos adicionales",
    };

    /// <summary>Correos enviados a personas del portal ciudadano: no son usuarios del sistema, por eso van en su propia lista.</summary>
    private static async Task<IResult> Portal(HttpRequest req, SgdiDbContext db, CancellationToken ct, int pagina = 1, int tamano = 50)
    {
        tamano = Math.Clamp(tamano, 10, 200);
        pagina = Math.Max(1, pagina);
        var f = Leer(req);
        var q = db.CorreosPortal.AsNoTracking();
        if (f.Desde is { } d) q = q.Where(n => n.CreadoEn >= d.ToUniversalTime());
        if (f.Hasta is { } h) q = q.Where(n => n.CreadoEn <= h.ToUniversalTime());
        if (f.Tipo is { } t) q = q.Where(n => n.Tipo == t);
        var texto = f.Persona ?? f.Texto;
        if (texto is { } x)
        {
            var patron = $"%{x}%";
            q = db.Database.IsNpgsql()
                ? q.Where(n => EF.Functions.ILike(n.Para, patron) || EF.Functions.ILike(n.Nombre, patron) || EF.Functions.ILike(n.Asunto, patron) || EF.Functions.ILike(n.Error!, patron))
                : q.Where(n => n.Para.Contains(x) || n.Nombre.Contains(x) || n.Asunto.Contains(x));
        }
        var total = await q.CountAsync(ct);
        var errores = await q.CountAsync(n => !n.Enviado, ct);
        q = f.Estado switch { Estados.Error => q.Where(n => !n.Enviado), Estados.Enviado => q.Where(n => n.Enviado), _ => q };
        var filtrados = await q.CountAsync(ct);
        var lista = await q.OrderByDescending(n => n.CreadoEn).ThenBy(n => n.Id).Skip((pagina - 1) * tamano).Take(tamano)
            .Select(n => new { n.Id, n.CreadoEn, n.Para, n.Nombre, n.Asunto, n.Tipo, n.Enviado, n.Error,
                Solicitud = db.Solicitudes.Where(s => s.Id == n.SolicitudId).Select(s => s.Codigo).FirstOrDefault() }).ToListAsync(ct);
        var elementos = lista.Select(n => new CorreoPortalDto(n.Id, n.CreadoEn, n.Para, n.Nombre, n.Asunto, n.Tipo, TiposPortal.GetValueOrDefault(n.Tipo, n.Tipo),
            n.Enviado ? Estados.Enviado : Estados.Error, n.Error, n.Solicitud)).ToList();
        return Results.Ok(new CorreosPortalDto(new Pagina<CorreoPortalDto>(elementos, filtrados, pagina, tamano), total, total - errores, errores));
    }

    private static async Task<IResult> Resumen(HttpRequest req, SgdiDbContext db, IProveedorCorreo correo, IServicioParametros parametros, CancellationToken ct)
    {
        var habilitado = await parametros.BooleanoAsync(ClavesParametro.CorreoHabilitado, false, ct);
        var q = await AplicarAsync(db, Leer(req), false, ct);
        var grupos = await q.GroupBy(n => new { n.Correo, Confirmado = n.CorreoConfirmadoEn != null, n.Leida })
            .Select(g => new { g.Key.Correo, g.Key.Confirmado, g.Key.Leida, Total = g.Count() }).ToListAsync(ct);
        int Suma(Func<EstadoCorreo, bool, bool> f) => grupos.Where(x => f(x.Correo, x.Confirmado)).Sum(x => x.Total);
        return Results.Ok(new ResumenCorreosDto(
            Suma((c, _) => c != EstadoCorreo.NoAplica),
            Suma((c, _) => c == EstadoCorreo.Pendiente),
            Suma((c, k) => c == EstadoCorreo.Enviado && !k),
            Suma((c, k) => c == EstadoCorreo.Enviado && k),
            Suma((c, _) => c == EstadoCorreo.Error),
            Suma((c, _) => c == EstadoCorreo.NoAplica),
            grupos.Where(x => x.Correo != EstadoCorreo.NoAplica && x.Leida).Sum(x => x.Total),
            habilitado, correo.Configurado, correo.Nombre));
    }

    private static async Task<IResult> Opciones(SgdiDbContext db, CancellationToken ct)
    {
        var categorias = CatalogoAvisos.Categorias.Select(c => new OpcionDto(c.Codigo, c.Nombre, c.Color))
            .Append(new OpcionDto("general", "Avisos generales", "#1e4fd8")).ToList();
        var unidades = await db.Unidades.AsNoTracking().OrderBy(u => u.Nombre)
            .Select(u => new OpcionDto(u.Id.ToString(), u.Activa ? u.Nombre : u.Nombre + " (inactiva)")).ToListAsync(ct);
        var tipos = await db.Notificaciones.AsNoTracking().Select(n => n.Tipo).Distinct().OrderBy(t => t).Take(300).ToListAsync(ct);
        return Results.Ok(new OpcionesCorreosDto(categorias, unidades,
            tipos.Select(t => new OpcionDto(t, t, CatalogoAvisos.De(t).Color)).ToList()));
    }

    private static async Task<IResult> Detalle(Guid id, SgdiDbContext db, CancellationToken ct)
    {
        var n = await db.Notificaciones.AsNoTracking().Include(x => x.Usuario).ThenInclude(u => u!.Unidad).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (n is null) return Respuestas.NoEncontrado("El aviso");
        var u = n.Usuario!;
        var dto = ConCategoria(new CorreoHistorialDto(n.Id, n.CreadoEn, n.Tipo, "", "", "", n.Titulo, n.UsuarioId, u.NombreCompleto, u.NombreUsuario,
            u.Unidad?.Nombre, n.Correo == EstadoCorreo.NoAplica ? null : (n.CorreoDestino ?? u.Correo), EstadoDe(n.Correo, n.CorreoConfirmadoEn),
            n.IntentosCorreo, n.ErrorCorreo, n.CorreoEnviadoEn, n.CorreoConfirmadoEn, n.Leida, n.LeidaEn));
        return Results.Ok(new CorreoDetalleDto(dto, n.Mensaje, n.Enlace, n.IdCorreoExterno, n.ProximoIntento, u.Correo, u.Activo,
            CatalogoAvisos.VaPorCorreo(n.Tipo, u.NotificarPorCorreo, u.CorreoCategoriasDesactivadas)));
    }

    private static async Task<IResult> ReintentarUno(Guid id, SgdiDbContext db, IProveedorCorreo correo, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (!correo.Configurado) return Respuestas.Error("El servicio de correo no está configurado.", 503);
        var n = await db.Notificaciones.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (n is null) return Respuestas.NoEncontrado("El aviso");
        if (n.Correo != EstadoCorreo.Error) return Respuestas.Error("Solo se reintentan los correos con error.", 409);
        n.Correo = EstadoCorreo.Pendiente; n.IntentosCorreo = 0; n.ProximoIntento = null; n.ErrorCorreo = null;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Sistema, "correo.reintentar", EntidadTipo: "Notificacion", EntidadId: n.Id.ToString(),
            Descripcion: "Un correo con error vuelve a la cola."), ct);
        return Results.NoContent();
    }

    private static async Task Exportar(HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var f = Leer(http.Request);
        var q = await AplicarAsync(db, f, true, ct);
        const int maximo = 50_000;
        var total = Math.Min(maximo, await q.CountAsync(ct));
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Auditoria, "correo.historial_exportado", Severidad: SeveridadEvento.Media,
            Descripcion: $"Exportación de {total} avisos del historial de correos a CSV.", Detalle: new { filtros = f, avisos = total }), ct);

        http.Response.ContentType = "text/csv; charset=utf-8";
        http.Response.Headers.ContentDisposition = $"attachment; filename=\"correos-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv\"";
        await using var w = new StreamWriter(http.Response.Body, new UTF8Encoding(true));
        await w.WriteLineAsync("fecha_utc;persona;usuario;unidad;correo_destino;categoria;tipo;asunto;estado;intentos;enviado_utc;confirmado_utc;leido;leido_utc;error");
        await foreach (var d in Proyectar(q.OrderByDescending(n => n.CreadoEn).Take(maximo)).AsAsyncEnumerable().WithCancellation(ct))
        {
            var c = ConCategoria(d);
            await w.WriteLineAsync(string.Join(';', U(c.CreadoEn), C(c.Persona), C(c.NombreUsuario), C(c.Unidad), C(c.Destino), C(c.CategoriaNombre), C(c.Tipo),
                C(c.Titulo), c.Estado, c.Intentos.ToString(CultureInfo.InvariantCulture), U(c.EnviadoEn), U(c.ConfirmadoEn), c.Leida ? "si" : "no", U(c.LeidaEn), C(c.Error)));
        }
    }

    private static string U(DateTimeOffset? d) => d?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture) ?? "";

    /// <summary>Escapa para CSV y neutraliza la inyección de fórmulas en hojas de cálculo.</summary>
    private static string C(string? v)
    {
        if (string.IsNullOrEmpty(v)) return "";
        if (v[0] is '=' or '+' or '-' or '@' or '\t' or '\r') v = "'" + v;
        return v.Contains(';') || v.Contains('"') || v.Contains('\n') ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
    }
}
