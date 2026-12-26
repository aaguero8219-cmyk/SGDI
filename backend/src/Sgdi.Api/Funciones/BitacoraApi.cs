using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record EventoDto(long Id, DateTimeOffset Fecha, string Categoria, string Accion, ResultadoEvento Resultado, SeveridadEvento Severidad,
    Guid? UsuarioId, string? Usuario, string? Ip, string? Agente, string? Correlacion, Guid? SesionId, string? EntidadTipo, string? EntidadId,
    string? Descripcion, string? Antes, string? Despues, string? Detalle, long? Secuencia, string? HuellaPrevia, string? Huella, DateTimeOffset? SelladoEn);

public sealed record FiltroBitacora(DateTimeOffset? Desde, DateTimeOffset? Hasta, string? Categoria, ResultadoEvento? Resultado, SeveridadEvento? Severidad,
    string? Usuario, string? Texto, string? EntidadTipo, string? EntidadId, string? Correlacion, Guid? SesionId);

public sealed record ResumenBitacora(long Total24h, long Denegados24h, long FallosIngreso24h, long Criticos24h, long PendientesSellar, long? UltimaSecuencia,
    DateTimeOffset? UltimoSello, IReadOnlyList<ConteoCategoria> PorCategoria, IReadOnlyList<ConteoHora> PorHora);
public sealed record ConteoCategoria(string Categoria, long Total);
public sealed record ConteoHora(DateTimeOffset Hora, long Total, long Denegados);

public static class BitacoraApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/bitacora").WithTags("Bitácora");
        g.MapGet("/", Buscar).RequierePermiso(Permisos.BitacoraVer);
        g.MapGet("/resumen", Resumen).RequierePermiso(Permisos.BitacoraVer);
        g.MapGet("/categorias", () => Results.Ok(typeof(CategoriasBitacora).GetFields().Select(f => (string)f.GetValue(null)!)))
            .RequierePermiso(Permisos.BitacoraVer);
        g.MapGet("/{id:long}", Obtener).RequierePermiso(Permisos.BitacoraVer);
        g.MapPost("/verificar", Verificar).RequierePermiso(Permisos.BitacoraVerificar);
        g.MapGet("/exportar", Exportar).RequierePermiso(Permisos.BitacoraExportar);
    }

    private static FiltroBitacora Filtro(HttpRequest r)
    {
        string? Q(string k) => r.Query.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v.ToString().Trim() : null;
        DateTimeOffset? F(string k) => DateTimeOffset.TryParse(Q(k), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
        return new FiltroBitacora(F("desde"), F("hasta"), Q("categoria"),
            Enum.TryParse<ResultadoEvento>(Q("resultado"), true, out var res) ? res : null,
            Enum.TryParse<SeveridadEvento>(Q("severidad"), true, out var sev) ? sev : null,
            Q("usuario"), Q("texto"), Q("entidadTipo"), Q("entidadId"), Q("correlacion"),
            Guid.TryParse(Q("sesionId"), out var sid) ? sid : null);
    }

    private static IQueryable<EventoBitacora> Aplicar(IQueryable<EventoBitacora> q, FiltroBitacora f, bool npgsql)
    {
        if (f.Desde is { } d) q = q.Where(e => e.Fecha >= d.ToUniversalTime());
        if (f.Hasta is { } h) q = q.Where(e => e.Fecha <= h.ToUniversalTime());
        if (f.Categoria is { } c) q = q.Where(e => e.Categoria == c);
        if (f.Resultado is { } r) q = q.Where(e => e.Resultado == r);
        if (f.Severidad is { } s) q = q.Where(e => e.Severidad == s);
        if (f.Usuario is { } u) q = q.Where(e => e.Usuario == u.ToLowerInvariant());
        if (f.EntidadTipo is { } et) q = q.Where(e => e.EntidadTipo == et);
        if (f.EntidadId is { } ei) q = q.Where(e => e.EntidadId == ei);
        if (f.Correlacion is { } co) q = q.Where(e => e.Correlacion == co);
        if (f.SesionId is { } si) q = q.Where(e => e.SesionId == si);
        if (f.Texto is { } t)
        {
            var patron = $"%{t}%";
            q = npgsql
                ? q.Where(e => EF.Functions.ILike(e.Accion, patron) || EF.Functions.ILike(e.Descripcion!, patron) || EF.Functions.ILike(e.Usuario!, patron) || EF.Functions.ILike(e.EntidadId!, patron) || EF.Functions.ILike(e.Ip!, patron))
                : q.Where(e => e.Accion.Contains(t) || (e.Descripcion != null && e.Descripcion.Contains(t)) || (e.Usuario != null && e.Usuario.Contains(t)));
        }
        return q;
    }

    private static EventoDto Dto(EventoBitacora e) => new(e.Id, e.Fecha, e.Categoria, e.Accion, e.Resultado, e.Severidad, e.UsuarioId, e.Usuario, e.Ip, e.Agente,
        e.Correlacion, e.SesionId, e.EntidadTipo, e.EntidadId, e.Descripcion, e.Antes, e.Despues, e.Detalle, e.Secuencia, e.HuellaPrevia, e.Huella, e.SelladoEn);

    private static async Task<IResult> Buscar(HttpRequest req, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct, int pagina = 1, int tamano = 50)
    {
        tamano = Math.Clamp(tamano, 10, 200);
        pagina = Math.Max(1, pagina);
        var f = Filtro(req);
        var q = Aplicar(db.Bitacora.AsNoTracking(), f, db.Database.IsNpgsql());
        // El total se acota para que contar millones de eventos no frene la consulta.
        var total = await q.Take(10_001).CountAsync(ct);
        var lista = await q.OrderByDescending(e => e.Id).Skip((pagina - 1) * tamano).Take(tamano).ToListAsync(ct);
        if (pagina == 1)
            // Auditar a quien audita: cada consulta nueva queda registrada con sus filtros.
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Auditoria, "bitacora.consulta", Descripcion: "Consulta de la bitácora.", Detalle: f), ct);
        return Results.Ok(new Pagina<EventoDto>(lista.Select(Dto).ToList(), total, pagina, tamano));
    }

    private static async Task<IResult> Obtener(long id, SgdiDbContext db, CancellationToken ct)
        => await db.Bitacora.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, ct) is { } e ? Results.Ok(Dto(e)) : Respuestas.NoEncontrado("El evento");

    private static async Task<IResult> Resumen(SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var desde = reloj.GetUtcNow().AddHours(-24);
        var q = db.Bitacora.AsNoTracking().Where(e => e.Fecha >= desde);
        var ultimo = await db.Bitacora.AsNoTracking().Where(e => e.Secuencia != null).OrderByDescending(e => e.Secuencia)
            .Select(e => new { e.Secuencia, e.SelladoEn }).FirstOrDefaultAsync(ct);
        var recientes = await q.Select(e => new { e.Fecha, e.Resultado, e.Categoria }).ToListAsync(ct);
        var porHora = recientes.GroupBy(e => new DateTimeOffset(e.Fecha.Year, e.Fecha.Month, e.Fecha.Day, e.Fecha.Hour, 0, 0, TimeSpan.Zero))
            .OrderBy(g => g.Key).Select(g => new ConteoHora(g.Key, g.Count(), g.Count(x => x.Resultado == ResultadoEvento.Denegado))).ToList();
        return Results.Ok(new ResumenBitacora(
            recientes.Count,
            recientes.Count(e => e.Resultado == ResultadoEvento.Denegado),
            await q.CountAsync(e => e.Categoria == CategoriasBitacora.Autenticacion && e.Resultado == ResultadoEvento.Fallo, ct),
            await q.CountAsync(e => e.Severidad == SeveridadEvento.Alta || e.Severidad == SeveridadEvento.Critica, ct),
            await db.Bitacora.LongCountAsync(e => e.Huella == null, ct),
            ultimo?.Secuencia, ultimo?.SelladoEn,
            recientes.GroupBy(e => e.Categoria).Select(g => new ConteoCategoria(g.Key, g.Count())).OrderByDescending(c => c.Total).ToList(),
            porHora));
    }

    private static async Task<IResult> Verificar(SgdiDbContext db, IServiceScopeFactory fabrica, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        // Sella lo pendiente para verificar la cadena completa hasta este instante.
        while (await SelladorBitacora.SellarAsync(fabrica, reloj, ct, inmediato: true) > 0) { }
        var r = await VerificadorBitacora.VerificarAsync(db, reloj, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Auditoria, "bitacora.verificacion",
            r.Integra ? ResultadoEvento.Exito : ResultadoEvento.Fallo, r.Integra ? SeveridadEvento.Info : SeveridadEvento.Critica,
            r.Integra ? $"Cadena íntegra: {r.EventosVerificados} eventos verificados." : $"Cadena rota en la secuencia {r.PrimeraSecuenciaRota}: {r.Motivo}",
            Detalle: r), ct);
        return Results.Ok(r);
    }

    private static async Task Exportar(HttpContext http, SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var f = Filtro(http.Request);
        var maximo = await parametros.EnteroAsync(ClavesParametro.BitacoraMaxExportacion, 50000, ct);
        var q = Aplicar(db.Bitacora.AsNoTracking(), f, db.Database.IsNpgsql()).OrderBy(e => e.Id).Take(maximo);
        var total = await q.CountAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Auditoria, "bitacora.exportacion", Severidad: SeveridadEvento.Media,
            Descripcion: $"Exportación de {total} eventos a CSV.", Detalle: new { filtros = f, eventos = total }), ct);

        http.Response.ContentType = "text/csv; charset=utf-8";
        http.Response.Headers.ContentDisposition = $"attachment; filename=\"bitacora-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv\"";
        await using var w = new StreamWriter(http.Response.Body, new UTF8Encoding(true));
        await w.WriteLineAsync("id;fecha_utc;categoria;accion;resultado;severidad;usuario;ip;entidad_tipo;entidad_id;descripcion;correlacion;secuencia;huella");
        await foreach (var e in q.AsAsyncEnumerable().WithCancellation(ct))
        {
            await w.WriteLineAsync(string.Join(';',
                e.Id.ToString(CultureInfo.InvariantCulture), e.Fecha.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), C(e.Categoria), C(e.Accion),
                e.Resultado, e.Severidad, C(e.Usuario), C(e.Ip), C(e.EntidadTipo), C(e.EntidadId), C(e.Descripcion), C(e.Correlacion),
                e.Secuencia?.ToString(CultureInfo.InvariantCulture), e.Huella));
        }
    }

    /// <summary>Escapa para CSV y neutraliza la inyección de fórmulas en hojas de cálculo.</summary>
    private static string C(string? v)
    {
        if (string.IsNullOrEmpty(v)) return "";
        if (v[0] is '=' or '+' or '-' or '@' or '\t' or '\r') v = "'" + v;
        return v.Contains(';') || v.Contains('"') || v.Contains('\n') ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
    }
}

public static class Publico
{
    public sealed record ConfiguracionPublica(IReadOnlyDictionary<string, string?> Parametros, string Version);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/publico/configuracion", async (IServicioParametros parametros, CancellationToken ct) =>
        {
            var todos = await parametros.TodosAsync(ct);
            var publicos = todos.Values.Where(p => p.Publico).ToDictionary(p => p.Clave, p => p.Valor ?? p.ValorPorDefecto);
            var version = typeof(Publico).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";
            return Results.Ok(new ConfiguracionPublica(publicos, version));
        }).WithTags("Público").AllowAnonymous();

        // Manifiesto del portal ciudadano como aplicación de celular: nombre y colores de la empresa (parametrizados).
        app.MapGet("/api/publico/portal.webmanifest", async (IServicioParametros parametros, CancellationToken ct) =>
            Results.Text(System.Text.Json.JsonSerializer.Serialize(ManifiestoPortal(
                await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct),
                await parametros.TextoAsync(ClavesParametro.ColorMarino, ct) ?? await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct))),
                "application/manifest+json; charset=utf-8"))
            .WithTags("Público").AllowAnonymous();
    }

    /// <summary>
    /// Manifiesto web del portal: se instala como una aplicación aparte de la del personal (otro id y otra entrada), abre en
    /// pantalla completa en el portal y ofrece accesos directos a los trámites más usados.
    /// </summary>
    public static Dictionary<string, object> ManifiestoPortal(string? empresa, string? color)
    {
        var nombre = string.IsNullOrWhiteSpace(empresa) ? "Portal de consulta" : empresa.Trim();
        var tema = color is { Length: 7 } c && c[0] == '#' && c[1..].All(Uri.IsHexDigit) ? c : "#0b1f4b";
        object Atajo(string n, string corto, string url) => new { name = n, short_name = corto, url, icons = new[] { new { src = "/iconos/sgdi-192.png", sizes = "192x192" } } };
        return new()
        {
            ["id"] = "/portal",
            ["name"] = $"{nombre} · Portal",
            ["short_name"] = nombre.Length <= 12 ? nombre : "Portal",
            ["description"] = "Solicitudes de información, seguimiento de trámites, citas y documentos públicos desde el celular.",
            ["lang"] = "es",
            ["dir"] = "ltr",
            ["start_url"] = "/portal?origen=app",
            ["scope"] = "/",
            ["display"] = "standalone",
            ["orientation"] = "portrait",
            ["background_color"] = tema,
            ["theme_color"] = tema,
            ["categories"] = new[] { "government", "utilities" },
            ["icons"] = new object[]
            {
                new { src = "/iconos/sgdi-192.png", sizes = "192x192", type = "image/png", purpose = "any" },
                new { src = "/iconos/sgdi-512.png", sizes = "512x512", type = "image/png", purpose = "any" },
                new { src = "/iconos/sgdi-maskable-512.png", sizes = "512x512", type = "image/png", purpose = "maskable" },
            },
            ["shortcuts"] = new[]
            {
                Atajo("Solicitar información", "Solicitar", "/portal/solicitudes/nueva"),
                Atajo("Mis solicitudes", "Mis trámites", "/portal/solicitudes"),
                Atajo("Consultar una solicitud", "Consultar", "/portal/consulta"),
                Atajo("Verificar un documento", "Verificar", "/verificar"),
            },
            // «Compartir › Portal» desde WhatsApp, Archivos o la galería: abre una solicitud nueva con el archivo adjunto.
            ["share_target"] = new
            {
                action = "/portal/compartir",
                method = "POST",
                enctype = "multipart/form-data",
                @params = new
                {
                    title = "titulo",
                    text = "texto",
                    url = "enlace",
                    files = new[] { new { name = "archivos", accept = new[] { "application/pdf", "image/jpeg", "image/png", ".pdf", ".jpg", ".jpeg", ".png" } } },
                },
            },
        };
    }
}
