using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Produccion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Oficina;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Produccion;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Fondo de la plantilla: la hoja membretada (logotipo, encabezado, pie, marca institucional) que va detrás del texto en
/// cada página del documento. Se toma de un archivo que ya la tenga: un Word (por ejemplo, un oficio anterior; se queda solo
/// con el membrete y quita el texto), un PDF de la hoja en blanco o una imagen PNG/JPEG de la hoja. Los márgenes del Word
/// marcan el área del texto. La muestra arma la plantilla con datos de ejemplo sobre el fondo.
/// </summary>
public static class FondoPlantillaApi
{
    private const long MaximoFondo = 20L * 1024 * 1024;

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/plantillas/{id:guid}").WithTags("Producción documental").RequierePermiso(Permisos.PlantillasGestionar);
        g.MapGet("/fondo", Descargar);
        g.MapPut("/fondo", Subir).DisableAntiforgery();
        g.MapDelete("/fondo", Quitar);
        g.MapGet("/muestra", Muestra);
    }

    private static async Task<IResult> Descargar(Guid id, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        var p = await db.Plantillas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p?.Fondo is null) return Respuestas.NoEncontrado("El fondo de la plantilla");
        http.Response.Headers.CacheControl = "no-store";
        return Results.File(await almacenamiento.LeerArchivoAsync(p.Fondo, ct), "application/pdf", $"fondo-{p.Codigo.ToLowerInvariant()}.pdf");
    }

    private static async Task<IResult> Subir(Guid id, IFormFile? archivo, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, ServicioOficina oficina,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var p = await db.Plantillas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("La plantilla");
        if (archivo is null || archivo.Length == 0 || archivo.Length > MaximoFondo)
            return Respuestas.Validacion("fondo", "Elija un Word (.docx), un PDF o una imagen (PNG o JPG) de hasta 20 MB.");
        using var ms = new MemoryStream();
        await archivo.CopyToAsync(ms, ct);
        var datos = ms.ToArray();
        byte[] pdf;
        MargenesPagina? margenes;
        if (DocumentoWord.EsDocx(datos))
        {
            if (!oficina.Configurado) return Respuestas.Validacion("fondo", "Para convertir el Word hace falta el editor de oficina. Guárdelo como PDF en Word y súbalo así.");
            // Del Word se toma solo el membrete (encabezado, pie, logotipos y formas fijas): el texto que traiga se quita.
            try { pdf = await OficinaApi.PdfDesdeWordAsync(FondoDocumento.SoloMembrete(datos), $"Fondo {p.Nombre}", oficina, ct); }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException)
            {
                return Respuestas.Validacion("fondo", "No se pudo convertir el Word. Revise que abra bien en Word o súbalo como PDF.");
            }
            // El área del texto es la que deja el Word: sus márgenes.
            margenes = FondoDocumento.MargenesDeWord(datos);
        }
        else if (FondoDocumento.EsImagen(datos))
        {
            try { pdf = FondoDocumento.DesdeImagen(datos); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return Respuestas.Validacion("fondo", "No se pudo leer la imagen. Súbala en PNG o JPG."); }
            margenes = MargenesPagina.Leer(p.FondoMargenes);
        }
        else
        {
            pdf = datos;
            margenes = MargenesPagina.Leer(p.FondoMargenes);
        }
        if (FondoDocumento.Paginas(pdf) == 0) return Respuestas.Validacion("fondo", "El archivo no es un Word, un PDF ni una imagen válidos (o está protegido con contraseña).");
        pdf = FondoDocumento.Recortar(pdf);

        var anterior = p.Fondo;
        p.Fondo = await almacenamiento.GuardarArchivoAsync(pdf, OficinaApi.NivelesAccesoPlantilla, ct);
        p.FondoNombre = Path.GetFileName(archivo.FileName) is { Length: > 0 } n ? (n.Length > 200 ? n[..200] : n) : "fondo";
        p.FondoMargenes = (margenes ?? MargenesPagina.Predeterminados).ToString();
        await db.SaveChangesAsync(ct);
        if (anterior is not null) await almacenamiento.EliminarArchivoAsync(anterior, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "plantilla.fondo_cargado", Descripcion: $"Fondo de la plantilla «{p.Nombre}» ({p.FondoNombre}).",
            EntidadTipo: "Plantilla", EntidadId: id.ToString()), ct);
        return Results.Ok(new { nombre = p.FondoNombre, margenes = MargenesPagina.Leer(p.FondoMargenes), paginas = FondoDocumento.Paginas(pdf) });
    }

    private static async Task<IResult> Quitar(Guid id, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var p = await db.Plantillas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("La plantilla");
        if (p.Fondo is { } a)
        {
            p.Fondo = null;
            p.FondoNombre = null;
            await db.SaveChangesAsync(ct);
            await almacenamiento.EliminarArchivoAsync(a, ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "plantilla.fondo_quitado", Descripcion: $"Se quitó el fondo de la plantilla «{p.Nombre}».",
                EntidadTipo: "Plantilla", EntidadId: id.ToString()), ct);
        }
        return Results.NoContent();
    }

    /// <summary>La plantilla armada con datos de ejemplo, sobre su fondo, para revisar cómo queda antes de usarla.</summary>
    private static async Task<IResult> Muestra(Guid id, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, ServicioOficina oficina,
        IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var p = await db.Plantillas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("La plantilla");
        var fondo = p.Fondo is { } f ? await almacenamiento.LeerArchivoAsync(f, ct) : null;
        var margenes = OficinaApi.MargenesFondo(p);
        var campos = RedaccionFormulario.Lista<CampoPlantilla>(p.Campos);
        var zona = await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC";
        var tipo = await db.Catalogos.Where(c => c.Catalogo == "tipo_documental" && c.Codigo == p.TipoDocumental).Select(c => c.Nombre).FirstOrDefaultAsync(ct) ?? p.TipoDocumental;
        var valores = new Dictionary<string, string?>
        {
            ["empresa"] = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa",
            ["lugar"] = await parametros.TextoAsync(ClavesParametro.LugarEmision, ct) ?? "Lugar",
            ["fecha"] = FechaLarga(reloj.GetUtcNow(), zona), ["fecha_emision"] = FechaLarga(reloj.GetUtcNow(), zona),
            ["autor"] = "Nombre de quien redacta", ["cargo_autor"] = "Cargo de quien redacta", ["unidad"] = "Unidad de los remitentes",
            ["remitente"] = "Nombre y apellidos del remitente\nÁrea del remitente", ["destinatario"] = "Nombre y apellidos del destinatario\nÁrea o entidad del destinatario",
            ["asunto"] = string.IsNullOrWhiteSpace(p.AsuntoSugerido) ? "Asunto del documento" : p.AsuntoSugerido,
            ["consecutivo"] = $"{tipo.ToUpperInvariant()}-0001-{reloj.GetUtcNow().Year}", ["codigo_registro"] = "[código de registro]",
            [DocumentoWord.VariableFirma] = p.RequiereFirma || !p.SoloCuerpo ? "[Aquí va la firma]" : "[Emitido electrónicamente]",
        };
        valores["numero"] = valores["consecutivo"];
        foreach (var c in campos) valores[c.Clave] = $"[{c.Etiqueta}]";
        const string Ejemplo = "Aquí va el texto que escribe quien redacta. Este párrafo de ejemplo muestra dónde y con qué formato queda el contenido del documento sobre el fondo.";

        byte[] pdf;
        if (oficina.Configurado)
        {
            var texto = p.SoloCuerpo && !p.Cuerpo.Contains("{{" + CuerpoHtml.Variable) ? RedaccionFormulario.CuerpoBase(campos) : p.Cuerpo;
            var docx = p.Docx is { } a ? await almacenamiento.LeerArchivoAsync(a, ct)
                : DocumentoWord.DesdeTexto(await OficinaApi.EncabezadoAsync(db, parametros, p.TipoDocumental, ct), texto, margenes);
            docx = DocumentoWord.Aplicar(docx, valores);
            if (p.SoloCuerpo) docx = CuerpoHtml.Insertar(docx, $"<p>{Ejemplo}</p><p>Segundo párrafo de ejemplo.</p>");
            pdf = await OficinaApi.PdfDesdeWordAsync(docx, $"Muestra {p.Nombre}", oficina, ct);
        }
        else
        {
            var cuerpo = VariablesPlantilla.Aplicar(p.Cuerpo.Replace("{{" + CuerpoHtml.Variable + "}}", Ejemplo), valores);
            pdf = GeneradorPdf.Generar(new DatosPdf(valores["empresa"]!, await parametros.TextoAsync(ClavesParametro.Lema, ct),
                await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8", p.Nombre, valores["consecutivo"], tipo, valores["destinatario"], valores["asunto"],
                cuerpo, reloj.GetUtcNow(), zona, true, [], null, valores["remitente"], margenes));
        }
        pdf = Redaccion.ConFondo(pdf, fondo);
        http.Response.Headers.CacheControl = "no-store";
        return Results.File(MarcaAgua.Aplicar(pdf, "MUESTRA", "Muestra de la plantilla con datos de ejemplo") ?? pdf, "application/pdf", "muestra.pdf");
    }

    private static string FechaLarga(DateTimeOffset f, string zona)
    {
        TimeZoneInfo z;
        try { z = TimeZoneInfo.FindSystemTimeZoneById(zona); } catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { z = TimeZoneInfo.Utc; }
        return TimeZoneInfo.ConvertTime(f, z).ToString("d 'de' MMMM 'de' yyyy", new CultureInfo("es-CR"));
    }
}
