using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Busqueda;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Produccion;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudSugerencias(bool Identificaciones, bool Correos, bool Telefonos, IReadOnlyList<string>? Terminos);
public sealed record SolicitudVersionPublica([Range(1, int.MaxValue)] int Version, [Required, MinLength(10), MaxLength(2000)] string Fundamento,
    [Required] IReadOnlyList<MarcaTachado> Marcas, [MaxLength(300)] string? Titulo);

/// <summary>
/// Versiones públicas: copia de un PDF con los datos confidenciales o personales tachados de forma irreversible (la página
/// se convierte en imagen y el tachado se pinta en los píxeles). La copia es un documento nuevo, de nivel público, ligado
/// a su origen y con el fundamento legal del tachado; es lo que se entrega en una solicitud de información.
/// </summary>
public static class VersionesPublicasApi
{
    private const int PaginasMaximas = 300;

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/documentos/{id:guid}").WithTags("Versiones públicas");
        g.MapGet("/versiones/{numero:int}/paginas", Paginas).RequierePermiso(Permisos.VersionPublica);
        g.MapGet("/versiones/{numero:int}/paginas/{pagina:int}", Pagina).RequierePermiso(Permisos.VersionPublica);
        g.MapPost("/versiones/{numero:int}/sugerencias", Sugerencias).RequierePermiso(Permisos.VersionPublica);
        g.MapGet("/versiones/{numero:int}/datos-personales", DatosPersonales).RequierePermiso(Permisos.VersionPublica);
        g.MapPost("/versiones-publicas", Generar).RequierePermiso(Permisos.VersionPublica);
        g.MapGet("/versiones-publicas", Listar).RequierePermiso(Permisos.DocumentosVer);
    }

    /// <summary>La versión, si la persona la ve con nivel «Descargar» (tachar exige ver el contenido completo).</summary>
    private static async Task<(VersionDocumento? Version, IResult? Error)> VersionAsync(Guid id, int numero, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var v = await db.Versiones.AsNoTracking().Include(x => x.Documento)
            .Where(x => x.DocumentoId == id && x.Numero == numero && ControlAccesoDocumentos.Filtrar(db.Documentos, sol).Any(d => d.Id == x.DocumentoId))
            .FirstOrDefaultAsync(ct);
        if (v is null) return (null, await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct));
        if (v.DestruidaEn is not null) return (null, Respuestas.Error("La versión fue destruida por disposición documental.", 410));
        var nivel = await acceso.NivelDocumentoAsync(sol.SinPrestamos(), id, ct);
        if (nivel < NivelPermiso.Descargar) return (null, await Documentos.NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Descargar, ct));
        if (!string.Equals(v.TipoContenido, "application/pdf", StringComparison.OrdinalIgnoreCase) && !v.NombreArchivo.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            return (null, Respuestas.Error("Las versiones públicas se preparan sobre PDF. Registre primero una versión en PDF del documento.", 409));
        return (v, null);
    }

    private static async Task<byte[]> ContenidoAsync(VersionDocumento v, ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var huella = await almacenamiento.LeerAsync(v, ms, ct);
        if (huella != v.HuellaSha256) throw new InvalidDataException($"La huella de la versión {v.Numero} no coincide con la registrada.");
        return ms.ToArray();
    }

    private static async Task<IResult> Paginas(Guid id, int numero, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioAlmacenamiento almacenamiento,
        RenderizadorPdf renderizador, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (v, error) = await VersionAsync(id, numero, http, db, acceso, bitacora, ct);
        if (error is not null) return error;
        var paginas = Tachado.Paginas(await ContenidoAsync(v!, almacenamiento, ct));
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "documento.visualizacion",
            Descripcion: $"Visualización de {v!.Documento!.Codigo} versión {numero} para preparar una versión pública.", EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
        return Results.Ok(new
        {
            v.Documento.Codigo, v.Documento.Titulo, Version = numero, Render = renderizador.Disponible, PaginasMaximas,
            Paginas = paginas.Select((p, i) => new { Numero = i + 1, p.Ancho, p.Alto, p.ConTexto }),
        });
    }

    private static async Task<IResult> Pagina(Guid id, int numero, int pagina, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioAlmacenamiento almacenamiento,
        RenderizadorPdf renderizador, IRegistroBitacora bitacora, CancellationToken ct, int res = 100)
    {
        if (!renderizador.Disponible) return Respuestas.Error("Falta Poppler (pdftoppm) en el servidor para mostrar las páginas.", 503);
        var (v, error) = await VersionAsync(id, numero, http, db, acceso, bitacora, ct);
        if (error is not null) return error;
        var pdf = await ContenidoAsync(v!, almacenamiento, ct);
        var total = Tachado.Paginas(pdf).Count;
        if (pagina < 1 || pagina > total) return Respuestas.NoEncontrado("La página");
        var png = await renderizador.PaginaAsync(pdf, pagina, Math.Clamp(res, 50, 150), png: true, ct);
        http.Response.Headers.CacheControl = "no-store";
        return Results.File(png, "image/png");
    }

    private static async Task<IResult> Sugerencias(Guid id, int numero, SolicitudSugerencias s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ServicioAlmacenamiento almacenamiento, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var terminos = (s.Terminos ?? []).Select(t => t.Trim()).Where(t => t.Length >= 2).Distinct().Take(50).ToList();
        var (v, error) = await VersionAsync(id, numero, http, db, acceso, bitacora, ct);
        if (error is not null) return error;
        var marcas = Tachado.Sugerir(await ContenidoAsync(v!, almacenamiento, ct), s.Identificaciones, s.Correos, s.Telefonos, terminos);
        return Results.Ok(marcas.Take(2000));
    }

    /// <summary>Datos personales detectados en el texto de la versión (en el servidor, sin IA externa) para proponerlos como términos a tachar.</summary>
    private static async Task<IResult> DatosPersonales(Guid id, int numero, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ServicioAlmacenamiento almacenamiento, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (v, error) = await VersionAsync(id, numero, http, db, acceso, bitacora, ct);
        if (error is not null) return error;
        var texto = await db.Contenidos.AsNoTracking().Where(c => c.DocumentoId == id && c.VersionNumero == numero && c.Estado == EstadoExtraccion.Extraido)
            .Select(c => c.Texto).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(texto))
        {
            try { texto = DetectorDatosPersonales.TextoPdf(await ContenidoAsync(v!, almacenamiento, ct)); }
            catch (Exception) { return Respuestas.Error("No se pudo leer el texto del PDF.", 422); }
        }
        var datos = DetectorDatosPersonales.Detectar(texto);
        return Results.Ok(new { datos, sinTexto = string.IsNullOrWhiteSpace(texto) });
    }

    private static async Task<IResult> Generar(Guid id, SolicitudVersionPublica s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ServicioAlmacenamiento almacenamiento, RenderizadorPdf renderizador, ServicioConsecutivos consecutivos, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (s.Marcas.Count is 0 or > 5000) return Respuestas.Validacion("marcas", "Marque entre 1 y 5000 zonas a tachar.");
        if (s.Marcas.Any(m => m.Ancho <= 0 || m.Alto <= 0 || m.X < 0 || m.Y < 0 || m.X + m.Ancho > 1.001 || m.Y + m.Alto > 1.001 || double.IsNaN(m.X + m.Y + m.Ancho + m.Alto)))
            return Respuestas.Validacion("marcas", "Hay una marca fuera de la página.");
        if (!renderizador.Disponible) return Respuestas.Error("Falta Poppler (pdftoppm) en el servidor para generar versiones públicas.", 503);
        var (v, error) = await VersionAsync(id, s.Version, http, db, acceso, bitacora, ct);
        if (error is not null) return error;
        var origen = v!.Documento!;
        if (origen.Estado != EstadoDocumento.Registrado) return Respuestas.Error("El documento está anulado o eliminado.", 409);
        if (origen.DocumentoOrigenId is not null) return Respuestas.Error("Este documento ya es una versión pública: genere la nueva sobre el original.", 409);
        var pdf = await ContenidoAsync(v, almacenamiento, ct);
        var total = Tachado.Paginas(pdf).Count;
        if (total > PaginasMaximas) return Respuestas.Error($"El documento tiene {total} páginas; el máximo para una versión pública es {PaginasMaximas}.", 413);
        if (s.Marcas.Any(m => m.Pagina < 1 || m.Pagina > total)) return Respuestas.Validacion("marcas", $"El documento tiene {total} páginas.");

        var imagenes = new List<ImagenRgb>(total);
        for (var p = 1; p <= total; p++)
        {
            var img = Tachado.LeerPpm(await renderizador.PaginaAsync(pdf, p, Tachado.Resolucion, png: false, ct));
            Tachado.Tachar(img, s.Marcas.Where(m => m.Pagina == p));
            imagenes.Add(img);
        }
        var titulo = string.IsNullOrWhiteSpace(s.Titulo) ? $"Versión pública · {origen.Titulo}" : s.Titulo.Trim();
        if (titulo.Length > 300) titulo = titulo[..300];
        var salida = await Task.Run(() => Tachado.ArmarPdf(imagenes, Tachado.Resolucion, titulo, $"Versión pública de {origen.Codigo} v{v.Numero}"), ct);

        ArchivoGuardado g;
        using (var ms = new MemoryStream(salida)) g = await almacenamiento.GuardarAsync(ms, NivelesAcceso.Publico, ct);
        var yo = http.User.IdObligatorio();
        var ahora = reloj.GetUtcNow();
        var doc = new Documento
        {
            Codigo = await consecutivos.SiguienteAsync("documento", ct), Titulo = titulo, TipoDocumental = "VPU", NivelAcceso = NivelesAcceso.Publico, Soporte = "ELE",
            Asunto = $"Versión pública de {origen.Codigo} (versión {v.Numero}) con {s.Marcas.Count} zona(s) tachada(s).",
            FechaDocumento = DateOnly.FromDateTime(ahora.UtcDateTime), Serie = origen.Serie ?? origen.Expediente?.Serie, UnidadId = origen.UnidadId,
            AreaProductoraId = origen.AreaProductoraId, ProcesoProductorId = origen.ProcesoProductorId, CreadoPor = yo,
            DocumentoOrigenId = origen.Id, VersionOrigen = v.Numero, FundamentoTachado = s.Fundamento.Trim(), MarcasTachado = s.Marcas.Count,
            // La versión pública va a las mismas unidades que su original y no es correspondencia por sí misma.
            UnidadesDestino = [.. origen.UnidadesDestino], EsCorrespondencia = false,
        };
        if (doc.Serie is null && origen.ExpedienteId is { } eid) doc.Serie = await db.Expedientes.Where(e => e.Id == eid).Select(e => e.Serie).FirstOrDefaultAsync(ct);
        db.Documentos.Add(doc);
        db.Versiones.Add(new VersionDocumento
        {
            DocumentoId = doc.Id, Numero = 1, NombreArchivo = $"{doc.Codigo}-version-publica.pdf", TipoContenido = "application/pdf", Tamano = g.Cifrado.Tamano,
            HuellaSha256 = g.Cifrado.HuellaSha256, Proveedor = g.Proveedor, Ubicacion = g.Ubicacion, DekEnvuelta = g.Cifrado.DekEnvuelta, KekId = g.Cifrado.KekId,
            Comentario = $"Tachado de {s.Marcas.Count} zona(s) sobre {origen.Codigo} v{v.Numero}", CreadoPor = yo, Paginas = total,
        });
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.version_publica", Severidad: SeveridadEvento.Media,
            Descripcion: $"Versión pública {doc.Codigo} de {origen.Codigo} v{v.Numero}: {s.Marcas.Count} zona(s) tachada(s) en {s.Marcas.Select(m => m.Pagina).Distinct().Count()} página(s). Fundamento: {doc.FundamentoTachado}",
            EntidadTipo: "Documento", EntidadId: origen.Id.ToString(), Detalle: new { publica = doc.Id, doc.Codigo, marcas = s.Marcas.Count, paginas = total }), ct);
        return Results.Created($"/api/documentos/{doc.Id}", new { doc.Id, doc.Codigo });
    }

    private static async Task<IResult> Listar(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        return Results.Ok(await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(d => d.DocumentoOrigenId == id && d.Estado == EstadoDocumento.Registrado)
            .OrderByDescending(d => d.CreadoEn)
            .Select(d => new { d.Id, d.Codigo, d.Titulo, d.VersionOrigen, d.FundamentoTachado, d.MarcasTachado, d.CreadoEn, Creador = d.Creador!.NombreCompleto })
            .ToListAsync(ct));
    }
}
