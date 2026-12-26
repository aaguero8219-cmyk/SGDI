using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Busqueda;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.FirmaDigital;
using Sgdi.Infraestructura.Oficina;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record EjecutarMigracion(IReadOnlyList<Guid>? Documentos, int Maximo = 20);

/// <summary>
/// Motor de migración de formatos (Política de Formatos de la Dirección General del Archivo Nacional; NTN-001): convierte a
/// PDF/A con el servidor de documentos los archivos de oficina en formato en riesgo o desconocido. La conversión queda como
/// versión nueva del documento, con la huella del original en el comentario; la versión original se conserva intacta.
/// </summary>
public static class MigracionFormatos
{
    /// <summary>Extensiones que el servidor de documentos convierte, con su tipo de origen.</summary>
    internal static readonly Dictionary<string, string> Convertibles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["doc"] = "doc", ["docx"] = "docx", ["odt"] = "odt", ["rtf"] = "rtf", ["txt"] = "txt", ["xls"] = "xls", ["xlsx"] = "xlsx", ["ods"] = "ods",
        ["ppt"] = "ppt", ["pptx"] = "pptx", ["odp"] = "odp", ["htm"] = "html", ["html"] = "html",
    };

    private static DateOnly? ultimoDia;

    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapPost("/api/preservacion/migracion/ejecutar", Ejecutar).WithTags("Preservación digital").RequierePermiso(Permisos.PreservacionGestionar);

    private static IQueryable<VersionDocumento> Candidatas(SgdiDbContext db)
        => db.Versiones.Where(v => v.DestruidaEn == null && v.Documento!.Estado == EstadoDocumento.Registrado
            && v.Numero == v.Documento.Versiones.Where(x => x.DestruidaEn == null).Max(x => x.Numero)
            && (v.FormatoRiesgo == "EnRiesgo" || v.FormatoRiesgo == "Desconocido" || v.FormatoRiesgo == "Aceptable"));

    private static async Task<IResult> Ejecutar(EjecutarMigracion s, HttpContext http, IServiceProvider sp, ServicioOficina oficina, CancellationToken ct)
    {
        if (!oficina.Configurado) return Respuestas.Error("La migración a PDF/A necesita el servidor de documentos configurado (sección Oficina).", 503);
        var r = await MigrarAsync(sp, s.Documentos, Math.Clamp(s.Maximo, 1, 100), http.User.IdObligatorio(), ct);
        return Results.Ok(r);
    }

    public sealed record ResultadoMigracion(int Migrados, int Fallidos, IReadOnlyList<string> Detalle);

    internal static async Task<ResultadoMigracion> MigrarAsync(IServiceProvider sp, IReadOnlyList<Guid>? documentos, int maximo, Guid? usuario, CancellationToken ct)
    {
        var db = sp.GetRequiredService<SgdiDbContext>();
        var oficina = sp.GetRequiredService<ServicioOficina>();
        var versiones = sp.GetRequiredService<VersionesFirmadas>();
        var bitacora = sp.GetRequiredService<IRegistroBitacora>();
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("MigracionFormatos");
        var q = Candidatas(db).Include(v => v.Documento).AsQueryable();
        if (documentos is { Count: > 0 }) q = q.Where(v => documentos.Contains(v.DocumentoId));
        // Sin lista explícita: lo que ya salió de la gestión, o lo de expedientes cerrados; los aceptables solo fuera de gestión.
        else q = q.Where(v => (v.Documento!.Fase != FaseArchivo.Gestion || (v.Documento.Expediente != null && v.Documento.Expediente.Estado == EstadoExpediente.Cerrado))
            && (v.FormatoRiesgo != "Aceptable" || v.Documento.Fase != FaseArchivo.Gestion));
        var lista = (await q.OrderBy(v => v.Documento!.Codigo).Take(maximo * 3).ToListAsync(ct))
            .Where(v => Convertibles.ContainsKey(Path.GetExtension(v.NombreArchivo).TrimStart('.'))).Take(maximo).ToList();
        var detalle = new List<string>();
        int ok = 0, mal = 0;
        foreach (var v in lista)
        {
            var doc = v.Documento!;
            var ext = Path.GetExtension(v.NombreArchivo).TrimStart('.');
            try
            {
                var original = await versiones.LeerAsync(v, ct);
                var url = oficina.PublicarTemporal(original);
                byte[] pdf;
                try { pdf = await oficina.ConvertirAPdfAsync(url, Convertibles[ext], Path.GetFileNameWithoutExtension(v.NombreArchivo) + ".pdf", ct, "pdfa"); }
                finally { oficina.QuitarTemporal(url); }
                if (Extraccion.PaginasPdf(pdf) is not > 0) throw new InvalidOperationException("La conversión no produjo un PDF válido.");
                var nueva = await versiones.GuardarAsync(doc, pdf, Path.GetFileNameWithoutExtension(v.NombreArchivo) + ".pdf", usuario ?? v.CreadoPor,
                    $"Migración de preservación a PDF/A desde la versión {v.Numero} ({ext.ToUpperInvariant()}, SHA-256 {v.HuellaSha256[..16]}…); el original se conserva.", ct);
                nueva.Paginas = Extraccion.PaginasPdf(pdf);
                await db.SaveChangesAsync(ct);
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "preservacion.migracion", Severidad: SeveridadEvento.Media,
                    Descripcion: $"{doc.Codigo}: versión {v.Numero} ({ext.ToUpperInvariant()}) migrada a PDF/A como versión {nueva.Numero}.", EntidadTipo: "Documento", EntidadId: doc.Id.ToString(),
                    Detalle: new { origen = v.HuellaSha256, destino = nueva.HuellaSha256 }), ct);
                ok++;
                detalle.Add($"{doc.Codigo}: versión {nueva.Numero} en PDF/A");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                mal++;
                log.LogWarning(ex, "No se pudo migrar {Codigo} v{N} a PDF/A.", doc.Codigo, v.Numero);
                detalle.Add($"{doc.Codigo}: {ex.Message}");
                db.ChangeTracker.Clear();
            }
        }
        return new ResultadoMigracion(ok, mal, detalle);
    }

    /// <summary>Una vez al día, desde las 3:00, migra hasta 50 archivos si el parámetro está activo. Lo llama la tarea periódica.</summary>
    public static async Task RevisarAsync(IServiceProvider sp, CancellationToken ct)
    {
        var reloj = sp.GetRequiredService<TimeProvider>();
        var local = reloj.GetUtcNow().ToOffset(TimeSpan.FromHours(-6));
        var hoy = DateOnly.FromDateTime(local.DateTime);
        if (local.Hour < 3 || ultimoDia == hoy) return;
        ultimoDia = hoy;
        if (!sp.GetRequiredService<ServicioOficina>().Configurado) return;
        if (!await sp.GetRequiredService<IServicioParametros>().BooleanoAsync(ClavesParametro.PreservacionMigrarAuto, true, ct)) return;
        var r = await MigrarAsync(sp, null, 50, null, ct);
        if (r.Migrados + r.Fallidos > 0)
            await sp.GetRequiredService<IRegistroBitacora>().RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "preservacion.migracion_diaria",
                Descripcion: $"Migración automática a PDF/A: {r.Migrados} archivo(s) migrados, {r.Fallidos} con error."), ct);
    }
}
