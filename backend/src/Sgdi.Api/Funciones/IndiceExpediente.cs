using System.Security.Cryptography;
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
using Sgdi.Infraestructura.Firmas;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Produccion;

namespace Sgdi.Api.Funciones;

public sealed record ResultadoIndice(Guid DocumentoId, string Codigo, int Version, string? CodigoVerificacion, int Documentos, int Paginas);

/// <summary>
/// Genera el índice electrónico de un expediente: foliado por páginas, huella de la versión vigente de cada documento, sello
/// del sistema y firma PAdES si está configurada. Se guarda como documento «Índice de expediente» y cada regeneración es una
/// versión nueva (queda el historial). Se genera solo al cerrar el expediente y a pedido.
/// </summary>
public sealed class ServicioIndice(SgdiDbContext db, ServicioAlmacenamiento almacenamiento, ServicioFirma firmas, FirmaPades pades, ServicioConsecutivos consecutivos,
    IServicioParametros parametros, IRegistroBitacora bitacora, ILogger<ServicioIndice> log)
{
    private static readonly string[] Imagenes = ["png", "jpg", "jpeg", "tif", "tiff", "bmp", "gif"];

    public async Task<ResultadoIndice> GenerarAsync(Guid expedienteId, Guid usuarioId, string? urlVerificacion, string? ip, CancellationToken ct)
    {
        var e = await db.Expedientes.Include(x => x.Unidad).Include(x => x.AreaProductora).Include(x => x.ProcesoProductor).FirstAsync(x => x.Id == expedienteId, ct);
        var usuario = await db.Usuarios.FirstAsync(u => u.Id == usuarioId, ct);
        var docs = await db.Documentos.Include(d => d.Versiones)
            .Where(d => d.ExpedienteId == expedienteId && d.Id != e.IndiceDocumentoId && d.TipoDocumental != "IDX")
            .OrderBy(d => d.Folio == null).ThenBy(d => d.Folio).ThenBy(d => d.CreadoEn).ToListAsync(ct);
        var tipos = await db.Catalogos.AsNoTracking().Where(c => c.Catalogo == "tipo_documental").ToDictionaryAsync(c => c.Codigo, c => c.Nombre, ct);

        // Páginas de cada versión vigente (se calculan una vez y se guardan).
        foreach (var d in docs)
        {
            if (d.Folio is null) d.Folio = await consecutivos.SiguienteFolioAsync(expedienteId, ct);
            var v = d.Versiones.OrderByDescending(x => x.Numero).First();
            if (v.Paginas is not null || v.DestruidaEn is not null) continue;
            var ext = Path.GetExtension(v.NombreArchivo).TrimStart('.').ToLowerInvariant();
            if (Imagenes.Contains(ext)) { v.Paginas = 1; continue; }
            if (ext != "pdf") continue;
            try
            {
                using var ms = new MemoryStream();
                await almacenamiento.LeerAsync(v, ms, ct);
                v.Paginas = Extraccion.PaginasPdf(ms.ToArray());
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "No se pudieron contar las páginas de {Codigo} v{N}.", d.Codigo, v.Numero); }
        }

        var entradas = new List<EntradaIndice>();
        var folio = 1;
        foreach (var d in docs)
        {
            var v = d.Versiones.OrderByDescending(x => x.Numero).First();
            var paginas = v.Paginas ?? 1;
            entradas.Add(new EntradaIndice(d.Folio!.Value, d.Codigo, d.FechaDocumento ?? DateOnly.FromDateTime(d.CreadoEn.UtcDateTime), tipos.GetValueOrDefault(d.TipoDocumental, d.TipoDocumental),
                d.Titulo, v.Paginas, folio, folio + paginas - 1, v.HuellaSha256, v.Numero, d.Estado.ToString()));
            folio += paginas;
        }

        var ahora = firmas.Ahora();
        var codigoVerif = firmas.Configurado ? await firmas.NuevoCodigoAsync(ct) : null;
        var pdf = GeneradorIndice.Generar(new DatosIndice(
            await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa", await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8",
            e.Codigo, e.Titulo, e.Serie, e.Unidad?.Nombre, e.NivelAcceso, e.CreadoEn, e.CerradoEn, e.Estado.ToString(), ahora,
            await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC", usuario.NombreCompleto, codigoVerif, urlVerificacion, entradas,
            e.AreaProductora is { } ap ? $"{ap.Codigo} · {ap.Nombre}" : null, e.ProcesoProductor is { } pp ? $"{pp.Codigo} · {pp.Nombre}" : null));
        ResultadoPades? conPades = null;
        if (pades.Configurado)
        {
            conPades = pades.Firmar(pdf, $"Índice electrónico del expediente {e.Codigo}", await parametros.TextoAsync(ClavesParametro.LugarEmision, ct), urlVerificacion);
            pdf = conPades.Pdf;
        }
        var huella = Convert.ToHexStringLower(SHA256.HashData(pdf));
        // El índice lista los títulos de todos los documentos: se clasifica con el nivel más alto entre el expediente y
        // sus documentos, para no revelar títulos de confidenciales o restringidos a quien solo ve el expediente.
        string[] orden = [NivelesAcceso.Publico, NivelesAcceso.Interno, NivelesAcceso.Confidencial, NivelesAcceso.Restringido];
        var nivelIndice = docs.Select(d => d.NivelAcceso).Append(e.NivelAcceso).MaxBy(n => Array.IndexOf(orden, n)) ?? e.NivelAcceso;
        ArchivoGuardado g;
        await using (var flujo = new MemoryStream(pdf, writable: false)) g = await almacenamiento.GuardarAsync(flujo, nivelIndice, ct);

        Documento indice;
        if (e.IndiceDocumentoId is { } idx && await db.Documentos.Include(d => d.Versiones).FirstOrDefaultAsync(d => d.Id == idx, ct) is { } existente)
            indice = existente;
        else
        {
            indice = new Documento
            {
                Codigo = await consecutivos.SiguienteAsync("documento", ct), Titulo = $"Índice electrónico · {e.Codigo}", TipoDocumental = "IDX", NivelAcceso = nivelIndice,
                Soporte = "ELE", ExpedienteId = e.Id, UnidadId = e.UnidadId, CreadoPor = usuarioId, FechaDocumento = DateOnly.FromDateTime(ahora.UtcDateTime),
                Asunto = "Relación foliada de los documentos del expediente con la huella de cada versión vigente.",
            };
            db.Documentos.Add(indice);
            e.IndiceDocumentoId = indice.Id;
        }
        indice.NivelAcceso = nivelIndice;
        var numero = indice.Versiones.Count == 0 ? 1 : indice.Versiones.Max(v => v.Numero) + 1;
        var version = new VersionDocumento
        {
            DocumentoId = indice.Id, Numero = numero, NombreArchivo = $"indice-{e.Codigo}-v{numero}.pdf", TipoContenido = "application/pdf", Tamano = g.Cifrado.Tamano,
            HuellaSha256 = g.Cifrado.HuellaSha256, Proveedor = g.Proveedor, Ubicacion = g.Ubicacion, DekEnvuelta = g.Cifrado.DekEnvuelta, KekId = g.Cifrado.KekId,
            Comentario = $"{entradas.Count} documentos, {folio - 1} folios", CreadoPor = usuarioId, Paginas = Extraccion.PaginasPdf(pdf),
        };
        // Se agrega de forma explícita: por la navegación de un documento ya existente, EF la tomaría como modificación.
        db.Versiones.Add(version);
        if (codigoVerif is not null)
        {
            var f = firmas.Firmar(new SolicitudFirma(indice, numero, huella, usuario, "Índice", "Sistema", ip), codigoVerif, ahora);
            f.CertificadoPades = conPades?.Sujeto; f.HuellaCertificadoPades = conPades?.HuellaCertificado;
            db.Firmas.Add(f);
        }
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "expediente.indice", Severidad: SeveridadEvento.Media,
            Descripcion: $"Índice electrónico de {e.Codigo} (versión {numero}): {entradas.Count} documentos, {folio - 1} folios.", EntidadTipo: "Expediente", EntidadId: e.Id.ToString(),
            Detalle: new { indice = indice.Codigo, numero, sha256 = huella, verificacion = codigoVerif }), ct);
        return new ResultadoIndice(indice.Id, indice.Codigo, numero, codigoVerif, entradas.Count, folio - 1);
    }
}

public static class IndiceExpediente
{
    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapPost("/api/expedientes/{id:guid}/indice", Generar).WithTags("Expedientes").RequierePermiso(Permisos.ExpedientesGestionar);

    private static async Task<IResult> Generar(Guid id, HttpContext http, ControlAccesoDocumentos acceso, ServicioIndice indices, IServicioParametros parametros,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var nivel = await acceso.NivelExpedienteAsync(sol.SinPrestamos(), id, ct);
        if (nivel == NivelPermiso.Ninguno) return await Documentos.NoVisibleAsync(bitacora, "Expediente", id, ct);
        if (nivel < NivelPermiso.Editar) return await Documentos.NivelInsuficienteAsync(bitacora, "Expediente", id, nivel, NivelPermiso.Editar, ct);
        return Results.Ok(await indices.GenerarAsync(id, sol.UsuarioId, await Redaccion.UrlVerificacionAsync(http, parametros, ct), http.Connection.RemoteIpAddress?.ToString(), ct));
    }
}
