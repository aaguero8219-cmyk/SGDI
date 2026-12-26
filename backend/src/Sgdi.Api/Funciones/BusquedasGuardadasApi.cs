using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Busqueda;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Api.Funciones;

public sealed record BusquedaGuardadaDto(Guid Id, string Nombre, string Filtros, bool Alerta, DateTimeOffset CreadoEn);
public sealed record SolicitudBusquedaGuardada([Required, MaxLength(120)] string Nombre, [Required, MaxLength(2000)] string Filtros, bool Alerta);
public sealed record CambioAlerta(bool Alerta);

/// <summary>
/// Búsquedas de documentos guardadas por cada persona. Con alerta, avisan cuando se registra un documento que cumple los
/// filtros y que la persona puede ver (se revisa cada 10 minutos, con las mismas reglas de acceso que la lista).
/// </summary>
public static class BusquedasGuardadas
{
    public const int Maximo = 20;
    public const int MaximoConAlerta = 10;

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/busquedas-guardadas").WithTags("Búsqueda").RequierePermiso(Permisos.DocumentosVer);
        g.MapGet("/", Listar);
        g.MapPost("/", Crear);
        g.MapPut("/{id:guid}/alerta", CambiarAlerta);
        g.MapDelete("/{id:guid}", Borrar);
    }

    private static async Task<IResult> Listar(HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        return Results.Ok(await db.BusquedasGuardadas.AsNoTracking().Where(b => b.UsuarioId == yo).OrderBy(b => b.Nombre)
            .Select(b => new BusquedaGuardadaDto(b.Id, b.Nombre, b.Filtros, b.Alerta, b.CreadoEn)).ToListAsync(ct));
    }

    private static async Task<IResult> Crear(SolicitudBusquedaGuardada s, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var nombre = s.Nombre.Trim();
        var filtros = Normalizar(s.Filtros);
        if (nombre.Length == 0) return Respuestas.Validacion("nombre", "Póngale un nombre a la búsqueda.");
        if (filtros.Length == 0) return Respuestas.Validacion("filtros", "Aplique al menos un filtro antes de guardar la búsqueda.");
        var mias = await db.BusquedasGuardadas.Where(b => b.UsuarioId == yo).ToListAsync(ct);
        var existente = mias.FirstOrDefault(b => string.Equals(b.Nombre, nombre, StringComparison.OrdinalIgnoreCase));
        if (existente is null && mias.Count >= Maximo) return Respuestas.Error($"Puede guardar hasta {Maximo} búsquedas; borre alguna primero.", 409);
        if (s.Alerta && !(existente?.Alerta ?? false) && mias.Count(b => b.Alerta) >= MaximoConAlerta)
            return Respuestas.Error($"Puede tener hasta {MaximoConAlerta} búsquedas con alerta.", 409);
        var ahora = reloj.GetUtcNow();
        if (existente is null) db.BusquedasGuardadas.Add(existente = new BusquedaGuardada { UsuarioId = yo, Nombre = nombre, Filtros = filtros, CreadoEn = ahora });
        existente.Filtros = filtros;
        if (s.Alerta && !existente.Alerta) existente.UltimaRevision = ahora;
        existente.Alerta = s.Alerta;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new BusquedaGuardadaDto(existente.Id, existente.Nombre, existente.Filtros, existente.Alerta, existente.CreadoEn));
    }

    private static async Task<IResult> CambiarAlerta(Guid id, CambioAlerta s, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var b = await db.BusquedasGuardadas.FirstOrDefaultAsync(x => x.Id == id && x.UsuarioId == yo, ct);
        if (b is null) return Respuestas.NoEncontrado("La búsqueda");
        if (s.Alerta && !b.Alerta)
        {
            if (await db.BusquedasGuardadas.CountAsync(x => x.UsuarioId == yo && x.Alerta, ct) >= MaximoConAlerta)
                return Respuestas.Error($"Puede tener hasta {MaximoConAlerta} búsquedas con alerta.", 409);
            b.UltimaRevision = reloj.GetUtcNow();
        }
        b.Alerta = s.Alerta;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Borrar(Guid id, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var b = await db.BusquedasGuardadas.FirstOrDefaultAsync(x => x.Id == id && x.UsuarioId == yo, ct);
        if (b is null) return Respuestas.NoEncontrado("La búsqueda");
        db.BusquedasGuardadas.Remove(b);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static readonly Dictionary<string, PropertyInfo> Propiedades = typeof(FiltroDocumentos).GetProperties()
        .Where(p => p.Name is not ("Ids" or "Codigos" or "Orden")).ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Solo los filtros conocidos y con valor, en un orden estable (lo demás de la URL, como página u orden, no se guarda).
    /// La búsqueda dentro de los archivos se guarda con «modo=contenido» y el texto en «q».
    /// </summary>
    public static string Normalizar(string filtros)
    {
        var q = QueryHelpers.ParseQuery(filtros.StartsWith('?') ? filtros : "?" + filtros);
        var contenido = q.TryGetValue("modo", out var m) && m.ToString() == "contenido";
        var texto = contenido && q.TryGetValue("q", out var t) ? t.ToString().Trim() : "";
        if (contenido && texto.Length < 2) return "";
        var partes = q.Where(kv => Propiedades.ContainsKey(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value.ToString()) && !(contenido && kv.Key.Equals("texto", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => $"{Uri.EscapeDataString(Propiedades[kv.Key].Name[..1].ToLowerInvariant() + Propiedades[kv.Key].Name[1..])}={Uri.EscapeDataString(kv.Value.ToString().Trim())}");
        if (contenido) partes = partes.Prepend($"q={Uri.EscapeDataString(texto.Length > 300 ? texto[..300] : texto)}").Prepend("modo=contenido");
        return string.Join("&", partes);
    }

    /// <summary>Texto buscado dentro de los archivos, si la búsqueda guardada es de contenido.</summary>
    public static string? TextoContenido(string filtros)
    {
        var q = QueryHelpers.ParseQuery("?" + filtros);
        return q.TryGetValue("modo", out var m) && m.ToString() == "contenido" && q.TryGetValue("q", out var t) && t.ToString().Trim().Length >= 2 ? t.ToString().Trim() : null;
    }

    /// <summary>Los filtros guardados, de vuelta al objeto que usa la lista de documentos. Lo que no se pueda leer se ignora.</summary>
    public static FiltroDocumentos Leer(string filtros)
    {
        var f = new FiltroDocumentos();
        foreach (var (clave, valor) in QueryHelpers.ParseQuery("?" + filtros))
        {
            if (!Propiedades.TryGetValue(clave, out var p)) continue;
            var v = valor.ToString();
            var tipo = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
            object? dato = tipo == typeof(string) ? v
                : tipo == typeof(Guid) ? (Guid.TryParse(v, out var g) ? g : null)
                : tipo == typeof(DateOnly) ? (DateOnly.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null)
                : tipo == typeof(bool) ? (bool.TryParse(v, out var b) ? b : null)
                : tipo.IsEnum ? (Enum.TryParse(tipo, v, true, out var e) ? e : null)
                : null;
            if (dato is not null) p.SetValue(f, dato);
        }
        return f;
    }
}

/// <summary>Revisa cada 10 minutos las búsquedas con alerta y avisa a su dueño de los documentos nuevos que las cumplen.</summary>
public sealed class AlertasBusqueda(IServiceScopeFactory fabrica, ILogger<AlertasBusqueda> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await RevisarAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al revisar las alertas de búsqueda."); }
            try
            {
                await using var alcance = fabrica.CreateAsyncScope();
                var sp = alcance.ServiceProvider;
                await ClaveConsultaDocumento.AvisarCambiosAsync(sp.GetRequiredService<SgdiDbContext>(),
                    (correo, nombre, e, c) => PortalCiudadanoApi.AvisarEstadoDocumentoAsync(sp, correo, nombre, e, c), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al avisar cambios de estado de la correspondencia."); }
            try
            {
                await using var alcance = fabrica.CreateAsyncScope();
                await CitasVentanillaApi.RecordarAsync(alcance.ServiceProvider, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al recordar las citas de ventanilla."); }
            try
            {
                await using var alcance = fabrica.CreateAsyncScope();
                await CongelamientosApi.RevisarAsync(alcance.ServiceProvider, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al revisar los congelamientos legales."); }
            try
            {
                await using var alcance = fabrica.CreateAsyncScope();
                await SobresFirmaApi.RevisarAsync(alcance.ServiceProvider, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al revisar los sobres de firma."); }
            try
            {
                await using var alcance = fabrica.CreateAsyncScope();
                await Acuerdos.AcuerdosApi.RevisarAsync(alcance.ServiceProvider, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al revisar los vencimientos de acuerdos."); }
            try
            {
                await using var alcance = fabrica.CreateAsyncScope();
                await SolicitudesApi.RevisarPrevencionesAsync(alcance.ServiceProvider, ct);
                await PrivacidadApi.RevisarAsync(alcance.ServiceProvider, ct);
                await ReportesProgramadosApi.RevisarAsync(alcance.ServiceProvider, ct);
                await BuzonesCapturaApi.RevisarAsync(alcance.ServiceProvider, ct);
                await MigracionFormatos.RevisarAsync(alcance.ServiceProvider, ct);
                await DisposicionAutomatica.RevisarAsync(alcance.ServiceProvider, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al archivar las prevenciones no subsanadas."); }
            await Task.Delay(TimeSpan.FromMinutes(10), ct);
        }
    }

    /// <summary>Devuelve cuántos avisos creó.</summary>
    public async Task<int> RevisarAsync(CancellationToken ct)
    {
        await using var alcance = fabrica.CreateAsyncScope();
        var sp = alcance.ServiceProvider;
        return await RevisarAsync(sp.GetRequiredService<SgdiDbContext>(), sp.GetRequiredService<ControlAccesoDocumentos>(), sp.GetRequiredService<ServicioProductor>(),
            sp.GetRequiredService<ServicioNotificaciones>(), DateTimeOffset.UtcNow, ct);
    }

    public static async Task<int> RevisarAsync(SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioProductor productor, ServicioNotificaciones avisos,
        DateTimeOffset ahora, CancellationToken ct)
    {
        var alertas = await db.BusquedasGuardadas.Where(b => b.Alerta).ToListAsync(ct);
        if (alertas.Count == 0) return 0;
        var activos = (await db.Usuarios.AsNoTracking().Where(u => u.Activo).Select(u => u.Id).ToListAsync(ct)).ToHashSet();
        var creados = 0;
        foreach (var b in alertas)
        {
            var desde = b.UltimaRevision;
            b.UltimaRevision = ahora;
            if (!activos.Contains(b.UsuarioId)) continue;
            var contenido = BusquedasGuardadas.TextoContenido(b.Filtros);
            IQueryable<Documento> q;
            if (contenido is null)
            {
                // Solo lo registrado desde la última revisión: nada nuevo, ni se consulta el acceso.
                if (!await db.Documentos.AnyAsync(d => d.CreadoEn > desde && d.CreadoEn <= ahora, ct)) continue;
                var sol = await acceso.SolicitanteAsync(b.UsuarioId, ct);
                q = ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(d => d.CreadoEn > desde && d.CreadoEn <= ahora
                    && d.Estado != EstadoDocumento.Anulado);
            }
            else
            {
                // Dentro de los archivos: lo que terminó de extraerse desde la última revisión (el texto se extrae después de registrar),
                // de documentos recientes para no avisar por reprocesos de lo antiguo.
                if (!await db.Contenidos.AnyAsync(c => c.ProcesadoEn > desde && c.ProcesadoEn <= ahora && c.Estado == EstadoExtraccion.Extraido, ct)) continue;
                var sol = await acceso.SolicitanteAsync(b.UsuarioId, ct);
                var recientes = ahora.AddDays(-30);
                var procesados = db.Contenidos.AsNoTracking().Where(c => c.ProcesadoEn > desde && c.ProcesadoEn <= ahora && c.Estado == EstadoExtraccion.Extraido);
                procesados = db.Database.IsNpgsql()
                    ? procesados.Where(c => c.Vector!.Matches(EF.Functions.WebSearchToTsQuery(SgdiDbContext.ConfiguracionTexto, contenido)))
                    : procesados.Where(c => c.Texto != null && c.Texto.Contains(contenido));
                q = ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(d => d.CreadoEn > recientes && d.Estado != EstadoDocumento.Anulado
                    && procesados.Any(c => c.DocumentoId == d.Id));
            }
            q = await ExploracionArchivo.FiltrarAsync(q, BusquedasGuardadas.Leer(b.Filtros), db, productor, ct);
            var nuevos = await q.OrderBy(d => d.CreadoEn).Select(d => new { d.Id, Codigo = d.NumeroOficial ?? d.Codigo, d.Titulo }).Take(51).ToListAsync(ct);
            if (nuevos.Count == 0) continue;
            await avisos.AUsuariosAsync([b.UsuarioId], Aviso(b, nuevos.Select(n => (n.Id, n.Codigo, n.Titulo)).ToList()), null, ct);
            creados++;
        }
        await db.SaveChangesAsync(ct);
        return creados;
    }

    public static Aviso Aviso(BusquedaGuardada b, IReadOnlyList<(Guid Id, string Codigo, string Titulo)> nuevos)
    {
        var cantidad = nuevos.Count > 50 ? "más de 50" : nuevos.Count.ToString();
        var lista = string.Join("; ", nuevos.Take(5).Select(n => $"{n.Codigo} · {(n.Titulo.Length > 70 ? n.Titulo[..70] + "…" : n.Titulo)}")) + (nuevos.Count > 5 ? "; …" : "");
        var titulo = nuevos.Count == 1 ? $"«{b.Nombre}»: llegó {nuevos[0].Codigo}" : $"«{b.Nombre}»: {cantidad} documentos nuevos";
        // La lista de documentos lee el texto de «q» en su dirección (la de contenido ya lo guarda así).
        var filtros = b.Filtros.StartsWith("modo=contenido", StringComparison.Ordinal) ? b.Filtros
            : b.Filtros.StartsWith("texto=", StringComparison.Ordinal) ? "q=" + b.Filtros[6..] : b.Filtros.Replace("&texto=", "&q=", StringComparison.Ordinal);
        var enlace = nuevos.Count == 1 ? $"/documentos/{nuevos[0].Id}" : $"/buscar?{filtros}";
        return new Aviso("busqueda.alerta", titulo, $"Documentos nuevos que cumplen su búsqueda guardada: {lista}.", enlace,
            Datos: new Dictionary<string, string?> { ["busqueda"] = b.Nombre, ["cantidad"] = cantidad, ["documentos"] = lista });
    }
}
