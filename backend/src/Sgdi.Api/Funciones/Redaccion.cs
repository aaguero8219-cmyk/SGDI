using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Produccion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Firmas;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Produccion;
using Sgdi.Infraestructura.Seguridad;
using Sgdi.Infraestructura.Oficina;

namespace Sgdi.Api.Funciones;

public sealed record PlantillaDto(Guid Id, string Codigo, string Nombre, string? Descripcion, string TipoDocumental, string NivelAccesoSugerido, string? AsuntoSugerido,
    string Cuerpo, bool Activa, DateTimeOffset? ModificadoEn, bool Word = false, bool SoloCuerpo = false, bool Predeterminada = false, bool RequiereFirma = true,
    IReadOnlyList<CampoPlantilla>? Campos = null, bool Fondo = false, string? FondoNombre = null, MargenesPagina? MargenesFondo = null);
public sealed record SolicitudPlantilla([Required, MaxLength(40), RegularExpression(@"^[A-Za-z0-9_-]+$")] string Codigo, [Required, MaxLength(160)] string Nombre,
    [MaxLength(500)] string? Descripcion, [Required, MaxLength(60)] string TipoDocumental, [Required, MaxLength(10)] string NivelAccesoSugerido,
    [MaxLength(500)] string? AsuntoSugerido, [Required, MaxLength(50000)] string Cuerpo, bool Activa, bool SoloCuerpo = false, bool Predeterminada = false,
    bool RequiereFirma = true, IReadOnlyList<CampoPlantilla>? Campos = null, MargenesPagina? MargenesFondo = null);
public sealed record BorradorListaDto(Guid Id, string Titulo, string TipoDocumental, string NivelAcceso, EstadoBorrador Estado, string? Autor, string? Revisor,
    string? Plantilla, DateTimeOffset CreadoEn, DateTimeOffset? ModificadoEn, Guid? DocumentoId, string? CodigoDocumento);
public sealed record BorradorDto(Guid Id, Guid? PlantillaId, string? Plantilla, string Titulo, string TipoDocumental, string NivelAcceso, string? Destinatario, string? Asunto,
    string Cuerpo, Guid? ExpedienteId, string? Expediente, Guid AutorId, string? Autor, Guid? RevisorId, string? Revisor, Guid? FirmanteId, string? Firmante,
    EstadoBorrador Estado, string? ObservacionRevision, DateTimeOffset? EnviadoEn, DateTimeOffset? RevisadoEn, Guid? DocumentoId, string? CodigoDocumento,
    int Revision, DateTimeOffset CreadoEn, DateTimeOffset? ModificadoEn, IReadOnlyList<string> VariablesPendientes,
    Guid? AreaProductoraId = null, Guid? ProcesoProductorId = null, bool Word = false,
    // Plantilla de formulario: datos propios, cuerpo con formato, firma digital y envío.
    string? CuerpoHtml = null, IReadOnlyDictionary<string, string?>? Campos = null, IReadOnlyList<CampoPlantilla>? CamposPlantilla = null, bool RequiereFirma = false,
    IReadOnlyList<DestinoEnvio>? Destinos = null, IReadOnlyList<CorreoEnvio>? Correos = null, IReadOnlyList<ResultadoEnvio>? Envio = null,
    DateTimeOffset? EnviadoDestinosEn = null, bool FirmadoDigitalmente = false, IReadOnlyList<string>? Faltantes = null, int? VersionDocumento = null,
    // Cuerpo trabajado en Word de escritorio (manda sobre el del navegador).
    bool CuerpoEnWord = false, DateTimeOffset? CuerpoWordGuardadoEn = null,
    // Remitentes (todos firman; el primero es el principal) y quiénes ya lo firmaron digitalmente.
    IReadOnlyList<Guid>? Remitentes = null, IReadOnlyList<Guid>? FirmaronDigital = null,
    // Áreas productoras: la principal va en AreaProductoraId; estas son las de los demás remitentes.
    IReadOnlyList<Guid>? AreasProductorasAdicionales = null, bool UnaSolaArea = false,
    // Respuesta vinculada: documento al que responde (su número o código).
    Guid? RespondeAId = null, string? RespondeA = null,
    // Firma delegada: titular remitente al que quien consulta suple con firma (si no es remitente él mismo).
    Guid? EnSuplenciaDeId = null, string? EnSuplenciaDe = null,
    // Firma en orden: cada remitente firma después del anterior.
    bool FirmaEnOrden = false);
/// <summary>Nuevo borrador; con <paramref name="RespondeA"/> nace como respuesta a ese documento (título, asunto, destinatario y expediente).</summary>
/// <summary>Borrador nuevo a partir de otro borrador o de un documento emitido desde la redacción.</summary>
public sealed record SolicitudCopiaBorrador(Guid? BorradorId, Guid? DocumentoId);
public sealed record SolicitudModeloPersonal([Required, MinLength(3), MaxLength(120)] string Nombre, Guid? BorradorId, Guid? DocumentoId);
public sealed record SolicitudNuevoBorrador(Guid? PlantillaId, [MaxLength(300)] string? Titulo, Guid? ExpedienteId, Guid? RespondeA = null);
public sealed record SolicitudBorrador([MaxLength(300)] string? Titulo, [Required, MaxLength(60)] string TipoDocumental, [Required, MaxLength(10)] string NivelAcceso,
    [MaxLength(1000)] string? Destinatario, [MaxLength(500)] string? Asunto, [MaxLength(100000)] string Cuerpo, Guid? ExpedienteId, Guid? FirmanteId, int Revision,
    Guid? AreaProductoraId = null, Guid? ProcesoProductorId = null, [MaxLength(RedaccionFormulario.MaximoHtml)] string? CuerpoHtml = null,
    Dictionary<string, string?>? Campos = null, List<DestinoEnvio>? Destinos = null, List<CorreoEnvio>? Correos = null, List<Guid>? Remitentes = null,
    bool UnaSolaArea = false, bool FirmaEnOrden = false);
public sealed record SolicitudEnviar(Guid RevisorId);
public sealed record SolicitudObservacionRevision([MaxLength(1000)] string? Observacion);
public sealed record SolicitudReautenticar([MaxLength(10)] string? Codigo, [MaxLength(200)] string? Contrasena);
public sealed record PersonaOpcion(Guid Id, string Nombre, string? Cargo, string? Unidad);

/// <summary>Plantillas, borradores con flujo de revisión y emisión firmada en PDF.</summary>
public static class Redaccion
{
    private static readonly string[] Reservadas = ["consecutivo", "numero", "codigo_registro", "fecha_emision"];

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var p = app.MapGroup("/api/plantillas").WithTags("Producción documental");
        p.MapGet("/", ListarPlantillas).RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.PlantillasGestionar);
        p.MapGet("/variables", () => Results.Ok(VariablesPlantilla.Disponibles.Concat(ActasReunionApi.VariablesMinuta).Select(v => new { nombre = v.Nombre, descripcion = v.Descripcion })))
            .RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.PlantillasGestionar);
        p.MapPost("/", CrearPlantilla).RequierePermiso(Permisos.PlantillasGestionar);
        p.MapPut("/{id:guid}", EditarPlantilla).RequierePermiso(Permisos.PlantillasGestionar);
        p.MapPost("/{id:guid}/predeterminada", HacerPredeterminada).RequierePermiso(Permisos.PlantillasGestionar);

        var b = app.MapGroup("/api/borradores").WithTags("Producción documental");
        b.MapGet("/", Listar).RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.DocumentosRevisar, Permisos.DocumentosFirmar);
        b.MapGet("/tipos-frecuentes", TiposFrecuentes).RequierePermiso(Permisos.DocumentosCrear);
        b.MapGet("/destinos-frecuentes", DestinosFrecuentes).RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.RecepcionGestionar);
        b.MapGet("/personas", Personas).RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.DocumentosRevisar, Permisos.DocumentosFirmar);
        b.MapGet("/{id:guid}", Obtener).RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.DocumentosRevisar, Permisos.DocumentosFirmar);
        b.MapGet("/{id:guid}/historial", Historial).RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.DocumentosRevisar, Permisos.DocumentosFirmar);
        b.MapGet("/{id:guid}/vista-previa", VistaPrevia).RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.DocumentosRevisar, Permisos.DocumentosFirmar);
        b.MapPost("/", Crear).RequierePermiso(Permisos.DocumentosCrear);
        b.MapPost("/copia", Copiar).RequierePermiso(Permisos.DocumentosCrear);
        b.MapGet("/modelos", ModelosPersonales).RequierePermiso(Permisos.DocumentosCrear);
        b.MapPost("/modelos", GuardarModelo).RequierePermiso(Permisos.DocumentosCrear);
        b.MapDelete("/modelos/{id:guid}", QuitarModelo).RequierePermiso(Permisos.DocumentosCrear);
        // Guarda el autor mientras redacta, o quien firma cuando corrige lo que le enviaron.
        b.MapPut("/{id:guid}", Guardar).RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.DocumentosFirmar);
        b.MapPost("/{id:guid}/enviar", Enviar).RequierePermiso(Permisos.DocumentosCrear);
        b.MapPost("/{id:guid}/aprobar", (Guid id, SolicitudObservacionRevision s, HttpContext h, SgdiDbContext db, IRegistroBitacora bit, TimeProvider r, CancellationToken ct)
            => Revisar(id, true, s, h, db, bit, r, h.RequestServices.GetRequiredService<ServicioNotificaciones>(), h.RequestServices.GetRequiredService<ServicioOficina>(), ct)).RequierePermiso(Permisos.DocumentosRevisar);
        b.MapPost("/{id:guid}/devolver", (Guid id, SolicitudObservacionRevision s, HttpContext h, SgdiDbContext db, IRegistroBitacora bit, TimeProvider r, CancellationToken ct)
            => Revisar(id, false, s, h, db, bit, r, h.RequestServices.GetRequiredService<ServicioNotificaciones>(), h.RequestServices.GetRequiredService<ServicioOficina>(), ct)).RequierePermiso(Permisos.DocumentosRevisar);
        // Plantillas de formulario: sin revisor aparte. El autor lo envía a quien firma, que lo emite y firma o se lo devuelve.
        b.MapPost("/{id:guid}/enviar-firma", EnviarAFirma).RequierePermiso(Permisos.DocumentosCrear);
        b.MapPost("/{id:guid}/devolver-firma", DevolverDeFirma).RequierePermiso(Permisos.DocumentosFirmar);
        b.MapPost("/{id:guid}/descartar", Descartar).RequierePermiso(Permisos.DocumentosCrear);
        b.MapPost("/{id:guid}/emitir", Emitir).RequierePermiso(Permisos.DocumentosFirmar);
        b.MapPost("/{id:guid}/despachar", Despachar).RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.DocumentosFirmar);
    }

    // ---------- Plantillas ----------

    private static async Task<IResult> ListarPlantillas(SgdiDbContext db, CancellationToken ct, bool soloActivas = false)
    {
        var q = db.Plantillas.AsNoTracking();
        if (soloActivas) q = q.Where(x => x.Activa);
        var lista = await q.OrderByDescending(x => x.Predeterminada).ThenBy(x => x.Nombre).Select(x => new
        {
            x.Id, x.Codigo, x.Nombre, x.Descripcion, x.TipoDocumental, x.NivelAccesoSugerido, x.AsuntoSugerido, x.Cuerpo, x.Activa, x.ModificadoEn, Word = x.Docx != null,
            x.SoloCuerpo, x.Predeterminada, x.RequiereFirma, x.Campos, Fondo = x.Fondo != null, x.FondoNombre, x.FondoMargenes,
        }).ToListAsync(ct);
        return Results.Ok(lista.Select(x => new PlantillaDto(x.Id, x.Codigo, x.Nombre, x.Descripcion, x.TipoDocumental, x.NivelAccesoSugerido, x.AsuntoSugerido, x.Cuerpo,
            x.Activa, x.ModificadoEn, x.Word, x.SoloCuerpo, x.Predeterminada, x.RequiereFirma, RedaccionFormulario.Lista<CampoPlantilla>(x.Campos),
            x.Fondo, x.Fondo ? x.FondoNombre : null, x.Fondo ? MargenesPagina.Leer(x.FondoMargenes) ?? MargenesPagina.Predeterminados : null)));
    }

    private static async Task<IResult?> ValidarPlantillaAsync(SolicitudPlantilla s, Guid? id, SgdiDbContext db, CancellationToken ct)
    {
        var codigo = s.Codigo.Trim().ToUpperInvariant();
        if (await db.Plantillas.AnyAsync(x => x.Codigo == codigo && x.Id != id, ct)) return Respuestas.Validacion("codigo", "Ya existe una plantilla con ese código.");
        if (!await db.Catalogos.AnyAsync(c => c.Catalogo == "tipo_documental" && c.Codigo == s.TipoDocumental && c.Activo, ct)) return Respuestas.Validacion("tipoDocumental", "Tipo documental no válido.");
        if (!await db.Catalogos.AnyAsync(c => c.Catalogo == "nivel_acceso" && c.Codigo == s.NivelAccesoSugerido && c.Activo, ct)) return Respuestas.Validacion("nivelAccesoSugerido", "Nivel no válido.");
        if (RedaccionFormulario.ValidarDefinicion(s.Campos) is { } ec) return ec;
        if (s.MargenesFondo is { Validos: false }) return Respuestas.Validacion("margenesFondo", $"Márgenes no válidos: entre 0 y {MargenesPagina.Maximo} cm, dejando espacio para el texto.");
        var propias = (s.Campos ?? []).Select(c => c.Clave.Trim()).Append(CuerpoHtml.Variable).Append(DocumentoWord.VariableFirma).ToHashSet();
        var desconocidas = VariablesPlantilla.Pendientes(s.Cuerpo)
            .Where(v => !propias.Contains(v.ToLowerInvariant()) && VariablesPlantilla.Disponibles.Concat(ActasReunionApi.VariablesMinuta).All(d => d.Nombre != v.ToLowerInvariant())).ToList();
        if (desconocidas.Count > 0) return Respuestas.Validacion("cuerpo", $"Variables desconocidas: {string.Join(", ", desconocidas.Select(v => "{{" + v + "}}"))}.");
        return null;
    }

    private static async Task<IResult> CrearPlantilla(SolicitudPlantilla s, SgdiDbContext db, CancellationToken ct)
    {
        if (await ValidarPlantillaAsync(s, null, db, ct) is { } e) return e;
        var p = new Plantilla
        {
            Codigo = s.Codigo.Trim().ToUpperInvariant(), Nombre = s.Nombre.Trim(), Descripcion = s.Descripcion?.Trim(), TipoDocumental = s.TipoDocumental,
            NivelAccesoSugerido = s.NivelAccesoSugerido, AsuntoSugerido = s.AsuntoSugerido?.Trim(), Cuerpo = s.Cuerpo, Activa = s.Activa,
        };
        AplicarFormulario(p, s);
        db.Plantillas.Add(p);
        await QuitarOtrasPredeterminadasAsync(p, db, ct);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/plantillas/{p.Id}", new { p.Id });
    }

    private static async Task<IResult> EditarPlantilla(Guid id, SolicitudPlantilla s, SgdiDbContext db, CancellationToken ct)
    {
        var p = await db.Plantillas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("La plantilla");
        if (await ValidarPlantillaAsync(s, id, db, ct) is { } e) return e;
        p.Codigo = s.Codigo.Trim().ToUpperInvariant(); p.Nombre = s.Nombre.Trim(); p.Descripcion = s.Descripcion?.Trim(); p.TipoDocumental = s.TipoDocumental;
        p.NivelAccesoSugerido = s.NivelAccesoSugerido; p.AsuntoSugerido = s.AsuntoSugerido?.Trim(); p.Cuerpo = s.Cuerpo; p.Activa = s.Activa;
        AplicarFormulario(p, s);
        await QuitarOtrasPredeterminadasAsync(p, db, ct);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    /// <summary>La plantilla queda como la que se abre directo al elegir su tipo documental; las demás del tipo dejan de serlo.</summary>
    private static async Task<IResult> HacerPredeterminada(Guid id, SgdiDbContext db, CancellationToken ct)
    {
        var p = await db.Plantillas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("La plantilla");
        if (!p.Activa) return Respuestas.Validacion("activa", "Active la plantilla antes de hacerla predeterminada.");
        p.Predeterminada = true;
        await QuitarOtrasPredeterminadasAsync(p, db, ct);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static void AplicarFormulario(Plantilla p, SolicitudPlantilla s)
    {
        p.SoloCuerpo = s.SoloCuerpo;
        p.Predeterminada = s.Predeterminada && s.Activa;
        p.RequiereFirma = s.RequiereFirma;
        var campos = RedaccionFormulario.Normalizar(s.Campos);
        p.Campos = campos.Count > 0 ? RedaccionFormulario.AJson(campos) : null;
        if (p.Fondo is not null && s.MargenesFondo is { Validos: true } m) p.FondoMargenes = m.ToString();
    }

    /// <summary>Solo una plantilla predeterminada por tipo documental.</summary>
    private static async Task QuitarOtrasPredeterminadasAsync(Plantilla p, SgdiDbContext db, CancellationToken ct)
    {
        if (!p.Predeterminada) return;
        foreach (var otra in await db.Plantillas.Where(x => x.TipoDocumental == p.TipoDocumental && x.Predeterminada && x.Id != p.Id).ToListAsync(ct))
            otra.Predeterminada = false;
    }

    // ---------- Borradores ----------

    /// <summary>
    /// Un borrador lo ven su autor, su revisor y sus remitentes; nadie más (no es todavía un documento). Con firma delegada,
    /// también quien suple a un remitente (<paramref name="suplidos"/>).
    /// </summary>
    private static IQueryable<Borrador> Accesibles(SgdiDbContext db, Guid yo, IReadOnlyList<TitularFirma>? suplidos = null)
    {
        var marca = yo.ToString();
        var q = db.Borradores.Where(x => x.AutorId == yo || x.RevisorId == yo || x.FirmanteId == yo || (x.Remitentes != null && x.Remitentes.Contains(marca)));
        return suplidos is { Count: > 0 } ? q.Union(DeSuplidos(db, suplidos)) : q;
    }

    /// <summary>Borradores cuyo remitente es alguno de los titulares (comparando la lista guardada con cada uno: se traduce en todos los proveedores).</summary>
    private static IQueryable<Borrador> DeSuplidos(SgdiDbContext db, IReadOnlyList<TitularFirma> suplidos)
    {
        var ids = suplidos.Select(t => t.Id).ToArray();
        var m = suplidos.Select(t => t.Id.ToString()).Concat(Enumerable.Repeat(Guid.Empty.ToString(), 3)).ToArray();
        string m1 = m[0], m2 = m[1], m3 = m[2];
        return db.Borradores.Where(x => x.Remitentes == null ? ids.Contains(x.FirmanteId ?? x.AutorId)
            : x.Remitentes.Contains(m1) || x.Remitentes.Contains(m2) || x.Remitentes.Contains(m3));
    }

    /// <summary>Titular al que quien firma suple en este borrador: null si es remitente él mismo o si no suple a ninguno.</summary>
    internal static TitularFirma? EnSuplencia(Borrador b, Guid yo, IReadOnlyList<TitularFirma> suplidos)
    {
        var r = RedaccionFormulario.RemitentesDe(b);
        return r.Contains(yo) ? null : suplidos.FirstOrDefault(t => r.Contains(t.Id));
    }

    private static async Task<IResult> Listar(HttpContext http, SgdiDbContext db, ServicioPermisos permisos, TimeProvider reloj, CancellationToken ct, string bandeja = "mios")
    {
        var yo = http.User.IdObligatorio();
        var suplidos = bandeja == "firmar" ? await Suplencias.ConFirmaAsync(db, permisos, yo, reloj.GetUtcNow(), ct) : [];
        var propios = db.Borradores.Where(x => (x.FirmanteId ?? x.AutorId) == yo || (x.Remitentes != null && x.Remitentes.Contains(yo.ToString())));
        var q = bandeja switch
        {
            "revisar" => db.Borradores.Where(x => x.RevisorId == yo && x.Estado == EstadoBorrador.EnRevision),
            // Con firma delegada, también lo que espera la firma de los titulares que suple.
            "firmar" => (suplidos.Count > 0 ? propios.Union(DeSuplidos(db, suplidos)) : propios).Where(x => x.Estado == EstadoBorrador.Aprobado),
            "emitidos" => Accesibles(db, yo).Where(x => x.Estado == EstadoBorrador.Emitido),
            _ => db.Borradores.Where(x => x.AutorId == yo && x.Estado != EstadoBorrador.Emitido && x.Estado != EstadoBorrador.Descartado),
        };
        return Results.Ok(await q.AsNoTracking().OrderByDescending(x => x.ModificadoEn ?? x.CreadoEn).Take(300)
            .Select(x => new BorradorListaDto(x.Id, x.Titulo, x.TipoDocumental, x.NivelAcceso, x.Estado, x.Autor!.NombreCompleto, x.Revisor != null ? x.Revisor.NombreCompleto : null,
                x.Plantilla != null ? x.Plantilla.Nombre : null, x.CreadoEn, x.ModificadoEn, x.DocumentoId, x.Documento != null ? x.Documento.NumeroOficial ?? x.Documento.Codigo : null))
            .ToListAsync(ct));
    }

    /// <summary>Historial de revisión: envíos, aprobaciones, devoluciones, correcciones de quien firma y emisión.</summary>
    private static async Task<IResult> Historial(Guid id, HttpContext http, SgdiDbContext db, ServicioPermisos permisos, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        if (!await Accesibles(db, yo, await Suplencias.ConFirmaAsync(db, permisos, yo, reloj.GetUtcNow(), ct)).AnyAsync(x => x.Id == id, ct)) return Respuestas.NoEncontrado("El borrador");
        return Results.Ok(await RedaccionRevision.HistorialAsync(db, id, ct));
    }

    /// <summary>Personas activas que pueden revisar o firmar (para elegir en el borrador).</summary>
    /// <summary>Tipos documentales que la persona redactó en el último año, del más usado al menos usado (para ofrecerlos primero).</summary>
    /// <summary>
    /// Unidades y personas a las que esta persona envía más (último año): lo que distribuyó y los destinos internos de lo que
    /// redactó. La redacción y la distribución las muestran primero para elegirlas con un clic.
    /// </summary>
    internal static async Task<IResult> DestinosFrecuentes(HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var desde = reloj.GetUtcNow().AddYears(-1);
        var cuenta = new Dictionary<(Guid Unidad, Guid? Usuario), int>();
        void Sumar(Guid u, Guid? p) => cuenta[(u, p)] = cuenta.GetValueOrDefault((u, p)) + 1;
        var enviadas = await db.Distribuciones.AsNoTracking().Where(d => d.EnviadoPor == yo && !d.Asignacion && d.CreadoEn >= desde)
            .GroupBy(d => new { d.UnidadDestinoId, d.UsuarioDestinoId }).Select(g => new { g.Key.UnidadDestinoId, g.Key.UsuarioDestinoId, N = g.Count() }).ToListAsync(ct);
        foreach (var e in enviadas) cuenta[(e.UnidadDestinoId, e.UsuarioDestinoId)] = cuenta.GetValueOrDefault((e.UnidadDestinoId, e.UsuarioDestinoId)) + e.N;
        var redactados = await db.Borradores.AsNoTracking().Where(b => b.AutorId == yo && b.CreadoEn >= desde && b.Destinos != null)
            .OrderByDescending(b => b.CreadoEn).Take(300).Select(b => b.Destinos).ToListAsync(ct);
        foreach (var d in redactados.SelectMany(j => RedaccionFormulario.Lista<DestinoEnvio>(j))) Sumar(d.UnidadId, d.UsuarioId);
        if (cuenta.Count == 0) return Results.Ok(Array.Empty<object>());
        // Solo unidades y personas que siguen activas.
        var unidades = cuenta.Keys.Select(k => k.Unidad).Distinct().ToList();
        var usuarios = cuenta.Keys.Where(k => k.Usuario != null).Select(k => k.Usuario!.Value).Distinct().ToList();
        var uActivas = (await db.Unidades.AsNoTracking().Where(u => unidades.Contains(u.Id) && u.Activa).Select(u => u.Id).ToListAsync(ct)).ToHashSet();
        var pActivas = (await db.Usuarios.AsNoTracking().Where(u => usuarios.Contains(u.Id) && u.Activo).Select(u => u.Id).ToListAsync(ct)).ToHashSet();
        return Results.Ok(cuenta.Where(c => uActivas.Contains(c.Key.Unidad) && (c.Key.Usuario is null || pActivas.Contains(c.Key.Usuario.Value)))
            .OrderByDescending(c => c.Value).Take(8)
            .Select(c => new { unidadId = c.Key.Unidad, usuarioId = c.Key.Usuario, usos = c.Value }));
    }

    private static async Task<IResult> TiposFrecuentes(HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var desde = reloj.GetUtcNow().AddYears(-1);
        var filas = await db.Borradores.AsNoTracking().Where(b => b.AutorId == yo && b.CreadoEn >= desde)
            .GroupBy(b => b.TipoDocumental).Select(g => new { Tipo = g.Key, Usos = g.Count() }).ToListAsync(ct);
        return Results.Ok(filas.OrderByDescending(f => f.Usos).ThenBy(f => f.Tipo).Take(6).Select(f => new { tipo = f.Tipo, usos = f.Usos }));
    }

    private static async Task<IResult> Personas(SgdiDbContext db, CancellationToken ct, string permiso = Permisos.DocumentosRevisar)
    {
        if (permiso != Permisos.DocumentosRevisar && permiso != Permisos.DocumentosFirmar) return Respuestas.Validacion("permiso", "Permiso no válido.");
        return Results.Ok(await ConPermisoAsync(db, permiso, ct));
    }

    internal static Task<List<PersonaOpcion>> ConPermisoAsync(SgdiDbContext db, string permiso, CancellationToken ct)
    {
        var ahora = DateTimeOffset.UtcNow;
        return db.Usuarios.AsNoTracking()
            .Where(u => u.Activo && u.Roles.Any(r => (r.VigenteHasta == null || r.VigenteHasta > ahora) && r.Rol!.Activo && r.Rol.Permisos.Any(p => p.PermisoCodigo == permiso)))
            .OrderBy(u => u.NombreCompleto).Select(u => new PersonaOpcion(u.Id, u.NombreCompleto, u.Cargo, u.Unidad != null ? u.Unidad.Nombre : null)).ToListAsync(ct);
    }

    private static async Task<BorradorDto?> DtoAsync(SgdiDbContext db, Guid id, Guid yo, IReadOnlyList<TitularFirma> suplidos, CancellationToken ct)
    {
        var x = await Accesibles(db, yo, suplidos).AsNoTracking().Where(b => b.Id == id).Select(b => new
        {
            b, Plantilla = b.Plantilla != null ? b.Plantilla.Nombre : null, Expediente = b.Expediente != null ? b.Expediente.Codigo + " · " + b.Expediente.Titulo : null,
            Autor = b.Autor!.NombreCompleto, Revisor = b.Revisor != null ? b.Revisor.NombreCompleto : null, Firmante = b.Firmante != null ? b.Firmante.NombreCompleto : null,
            Codigo = b.Documento != null ? b.Documento.NumeroOficial ?? b.Documento.Codigo : null, CamposPlantilla = b.Plantilla != null ? b.Plantilla.Campos : null,
            // Solo el número o código del documento respondido: quien revisa o firma puede no tener acceso a su contenido.
            RespondeA = b.RespondeAId != null ? db.Documentos.Where(d => d.Id == b.RespondeAId).Select(d => d.NumeroOficial ?? d.Codigo).FirstOrDefault() : null,
        }).FirstOrDefaultAsync(ct);
        if (x is null) return null;
        var b = x.b;
        var pendientes = PendientesDe(b);
        var sup = EnSuplencia(b, yo, suplidos);
        if (b.CuerpoHtml is null)
            return new BorradorDto(b.Id, b.PlantillaId, x.Plantilla, b.Titulo, b.TipoDocumental, b.NivelAcceso, b.Destinatario, b.Asunto, b.Cuerpo, b.ExpedienteId, x.Expediente,
                b.AutorId, x.Autor, b.RevisorId, x.Revisor, b.FirmanteId, x.Firmante, b.Estado, b.ObservacionRevision, b.EnviadoEn, b.RevisadoEn, b.DocumentoId, x.Codigo,
                b.Revision, b.CreadoEn, b.ModificadoEn, pendientes, b.AreaProductoraId, b.ProcesoProductorId, b.Docx != null,
                AreasProductorasAdicionales: b.AreasProductorasAdicionales, UnaSolaArea: b.UnaSolaArea, RespondeAId: b.RespondeAId, RespondeA: x.RespondeA,
                EnSuplenciaDeId: sup?.Id, EnSuplenciaDe: sup?.Nombre, FirmaEnOrden: b.FirmaEnOrden);
        var defs = RedaccionFormulario.Unir(await MetadatosApi.CamposAsync(db, b.TipoDocumental, ct), RedaccionFormulario.Lista<CampoPlantilla>(x.CamposPlantilla));
        var valores = RedaccionFormulario.Valores(b.Campos);
        var remitentes = RedaccionFormulario.RemitentesDe(b);
        var firmaron = b.DocumentoId is { } did ? await RedaccionFormulario.FirmaronDigitalAsync(db, did, remitentes, ct) : [];
        var firmado = remitentes.All(firmaron.Contains);
        int? version = b.DocumentoId is { } did2
            ? await db.Versiones.Where(v => v.DocumentoId == did2 && v.DestruidaEn == null).MaxAsync(v => (int?)v.Numero, ct) : null;
        return new BorradorDto(b.Id, b.PlantillaId, x.Plantilla, b.Titulo, b.TipoDocumental, b.NivelAcceso, b.Destinatario, b.Asunto, b.Cuerpo, b.ExpedienteId, x.Expediente,
            b.AutorId, x.Autor, b.RevisorId, x.Revisor, b.FirmanteId, x.Firmante, b.Estado, b.ObservacionRevision, b.EnviadoEn, b.RevisadoEn, b.DocumentoId, x.Codigo,
            b.Revision, b.CreadoEn, b.ModificadoEn, [], b.AreaProductoraId, b.ProcesoProductorId, false,
            b.CuerpoHtml, valores, defs, b.RequiereFirma, RedaccionFormulario.Lista<DestinoEnvio>(b.Destinos), RedaccionFormulario.Lista<CorreoEnvio>(b.Correos),
            RedaccionFormulario.Lista<ResultadoEnvio>(b.Envio), b.EnviadoDestinosEn, firmado, RedaccionFormulario.Faltantes(defs, valores, b.Cuerpo, b.Titulo), version,
            b.CuerpoWord != null, b.CuerpoWordGuardadoEn, remitentes, firmaron, b.AreasProductorasAdicionales, b.UnaSolaArea, b.RespondeAId, x.RespondeA, sup?.Id, sup?.Nombre, b.FirmaEnOrden);
    }

    private static async Task<IReadOnlyList<CampoPlantilla>> CamposDeAsync(Borrador b, SgdiDbContext db, CancellationToken ct)
        => await RedaccionFormulario.CamposDeAsync(b, db, ct);

    /// <summary>Documento de Word de un borrador de formulario armado con sus datos (y lo de la emisión, si se pasa).</summary>
    private static async Task<byte[]> ArmadoAsync(Borrador b, SgdiDbContext db, IServicioParametros parametros, ServicioAlmacenamiento almacenamiento, TimeProvider reloj,
        IReadOnlyDictionary<string, string?>? extra, CancellationToken ct)
        => await RedaccionFormulario.ArmarAsync(b, await CamposDeAsync(b, db, ct), await VariablesAsync(db, parametros, b.AutorId, b.Destinatario, b.Asunto, reloj, ct, b.FirmanteId, RedaccionFormulario.RemitentesDe(b), enBloques: true),
            extra, almacenamiento, ct);

    /// <summary>El .docx del borrador con sus datos actuales; las líneas «Para:» o «Asunto:» sin dato se quitan.</summary>
    private static async Task<byte[]> WordConDatosAsync(Borrador b, SgdiDbContext db, IServicioParametros parametros, ServicioAlmacenamiento almacenamiento,
        TimeProvider reloj, CancellationToken ct)
    {
        var vacias = new List<string>();
        if (string.IsNullOrWhiteSpace(b.Destinatario)) vacias.Add("destinatario");
        if (string.IsNullOrWhiteSpace(b.Asunto)) vacias.Add("asunto");
        var docx = DocumentoWord.QuitarLineasVacias(await almacenamiento.LeerArchivoAsync(b.Docx!, ct), vacias);
        return DocumentoWord.Aplicar(docx, await VariablesAsync(db, parametros, b.AutorId, b.Destinatario, b.Asunto, reloj, ct, b.FirmanteId, RedaccionFormulario.RemitentesDe(b), enBloques: true));
    }

    /// <summary>
    /// Variables sin completar. En Word, destinatario y asunto salen de los datos del borrador al emitir y el bloque de
    /// firma lo pone la emisión; solo quedan pendientes si esos datos están vacíos.
    /// </summary>
    private static List<string> PendientesDe(Borrador b) => b.CuerpoHtml is not null ? [] : VariablesPlantilla.Pendientes(b.Cuerpo).Where(v =>
    {
        var n = v.ToLowerInvariant();
        if (Reservadas.Contains(n)) return false;
        if (b.Docx is null) return true;
        return n switch
        {
            DocumentoWord.VariableFirma => false,
            "destinatario" or "asunto" => false,
            _ => true,
        };
    }).Distinct().ToList();

    private static async Task<IResult> Obtener(Guid id, HttpContext http, SgdiDbContext db, ServicioPermisos permisos, TimeProvider reloj, CancellationToken ct)
        => await DtoAsync(db, id, http.User.IdObligatorio(), await Suplencias.ConFirmaAsync(db, permisos, http.User.IdObligatorio(), reloj.GetUtcNow(), ct), ct) is { } d ? Results.Ok(d) : Respuestas.NoEncontrado("El borrador");

    private static async Task<Dictionary<string, string?>> VariablesAsync(SgdiDbContext db, IServicioParametros parametros, Guid autorId, string? destinatario, string? asunto,
        TimeProvider reloj, CancellationToken ct, Guid? firmanteId = null, IReadOnlyList<Guid>? remitentes = null, bool enBloques = false)
    {
        var autor = await db.Usuarios.AsNoTracking().Where(u => u.Id == autorId).Select(u => new { u.NombreCompleto, u.Cargo, Unidad = u.Unidad != null ? u.Unidad.Nombre : null }).FirstAsync(ct);
        var remitente = remitentes is { Count: > 0 } ? await RemitentesBloqueAsync(db, remitentes, ct)
            : firmanteId is { } fid && fid != autorId ? await RemitenteAsync(db, fid, ct) : Remitente(autor.NombreCompleto, autor.Cargo, autor.Unidad);
        var unidad = remitentes is { Count: > 0 } ? await UnidadesTextoAsync(db, remitentes, ct) ?? autor.Unidad : autor.Unidad;
        // «De:» en una línea: quienes firman con su unidad (no quien redacta, que puede no ser remitente).
        var de = await DeEnLineaAsync(db, remitentes is { Count: > 0 } ? remitentes : [firmanteId ?? autorId], ct);
        var zona = await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC";
        return new()
        {
            ["empresa"] = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct),
            ["lugar"] = await parametros.TextoAsync(ClavesParametro.LugarEmision, ct),
            ["fecha"] = FechaLarga(reloj.GetUtcNow(), zona),
            ["autor"] = autor.NombreCompleto, ["cargo_autor"] = autor.Cargo, ["unidad"] = unidad, ["remitente"] = remitente, ["de"] = de,
            ["destinatario"] = string.IsNullOrWhiteSpace(destinatario) ? null : enBloques ? await DestinatariosBloqueAsync(db, destinatario, ct) : destinatario, ["asunto"] = string.IsNullOrWhiteSpace(asunto) ? null : asunto,
        };
    }

    /// <summary>Remitentes en una línea: «Nombre, Unidad; Nombre, Unidad», en su orden.</summary>
    private static async Task<string?> DeEnLineaAsync(SgdiDbContext db, IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var datos = await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.NombreCompleto, Unidad = u.Unidad != null ? u.Unidad.Nombre : null }).ToListAsync(ct);
        var textos = ids.Select(id => datos.FirstOrDefault(d => d.Id == id)).Where(d => d is not null)
            .Select(d => d!.Unidad is null ? d.NombreCompleto : $"{d.NombreCompleto}, {d.Unidad}").ToList();
        return textos.Count == 0 ? null : string.Join("; ", textos);
    }

    /// <summary>Remitente del documento: quien lo firma, con su cargo y unidad.</summary>
    private static string Remitente(string nombre, string? cargo, string? unidad)
        => string.Join(", ", new[] { nombre, cargo, unidad }.Where(x => !string.IsNullOrWhiteSpace(x)));

    private static async Task<string?> RemitenteAsync(SgdiDbContext db, Guid usuarioId, CancellationToken ct)
        => await db.Usuarios.AsNoTracking().Where(u => u.Id == usuarioId).Select(u => new { u.NombreCompleto, u.Cargo, Unidad = u.Unidad != null ? u.Unidad.Nombre : null })
            .FirstOrDefaultAsync(ct) is { } u ? Remitente(u.NombreCompleto, u.Cargo, u.Unidad) : null;

    /// <summary>Todos los remitentes, en su orden, separados por punto y coma (cada uno con su cargo y unidad).</summary>
    internal static async Task<string?> RemitentesTextoAsync(SgdiDbContext db, IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var datos = await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.NombreCompleto, u.Cargo, Unidad = u.Unidad != null ? u.Unidad.Nombre : null }).ToListAsync(ct);
        var textos = ids.Select(id => datos.FirstOrDefault(d => d.Id == id)).Where(d => d is not null).Select(d => Remitente(d!.NombreCompleto, d.Cargo, d.Unidad)).ToList();
        return textos.Count == 0 ? null : string.Join("; ", textos);
    }

    /// <summary>
    /// Remitentes para la plantilla, en su orden: nombre y apellidos en un renglón, abajo su área (unidad) y una línea en
    /// blanco antes del siguiente.
    /// </summary>
    internal static async Task<string?> RemitentesBloqueAsync(SgdiDbContext db, IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var datos = await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.NombreCompleto, Unidad = u.Unidad != null ? u.Unidad.Nombre : null }).ToListAsync(ct);
        var bloques = ids.Select(id => datos.FirstOrDefault(d => d.Id == id)).Where(d => d is not null).Select(d => Bloque(d!.NombreCompleto, d.Unidad)).ToList();
        return bloques.Count == 0 ? null : string.Join("\n\n", bloques);
    }

    /// <summary>Destinatarios para la plantilla con la misma forma que los remitentes: nombre, abajo el área, línea en blanco.</summary>
    internal static async Task<string?> DestinatariosBloqueAsync(SgdiDbContext db, string? texto, CancellationToken ct)
    {
        var lista = await Destinatarios.ResolverAsync(db, texto, ct);
        if (lista.Count == 0) return null;
        return string.Join("\n\n", lista.Select(d => d.Tipo == "libre" ? BloqueLibre(d.Texto) : Bloque(d.Nombre, d.Unidad)));
    }

    /// <summary>«Nombre» y, en el renglón de abajo, el área (si la hay y no repite el nombre).</summary>
    internal static string Bloque(string nombre, string? area)
        => string.IsNullOrWhiteSpace(area) || string.Equals(area.Trim(), nombre.Trim(), StringComparison.OrdinalIgnoreCase) ? nombre.Trim() : $"{nombre.Trim()}\n{area.Trim()}";

    /// <summary>Texto libre «Nombre, Cargo, Área»: el primer tramo es el nombre y el último, el área.</summary>
    internal static string BloqueLibre(string texto)
    {
        var p = texto.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return p.Length <= 1 ? texto.Trim() : Bloque(p[0], p[^1]);
    }

    /// <summary>Unidades de los remitentes, sin repetir y en su orden, separadas por « / ».</summary>
    internal static async Task<string?> UnidadesTextoAsync(SgdiDbContext db, IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var datos = await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id) && u.Unidad != null).Select(u => new { u.Id, Unidad = u.Unidad!.Nombre }).ToListAsync(ct);
        var nombres = ids.Select(id => datos.FirstOrDefault(d => d.Id == id)?.Unidad).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
        return nombres.Count == 0 ? null : string.Join(" / ", nombres);
    }

    /// <summary>Fondo (hoja membretada) de la plantilla del borrador, si tiene.</summary>
    internal static async Task<(byte[]? Pdf, MargenesPagina? Margenes)> FondoAsync(Guid? plantillaId, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        if (plantillaId is not { } pid) return (null, null);
        var p = await db.Plantillas.AsNoTracking().Where(x => x.Id == pid).Select(x => new { x.Fondo, x.FondoMargenes }).FirstOrDefaultAsync(ct);
        if (p?.Fondo is null) return (null, null);
        return (await almacenamiento.LeerArchivoAsync(p.Fondo, ct), MargenesPagina.Leer(p.FondoMargenes) ?? MargenesPagina.Predeterminados);
    }

    internal static byte[] ConFondo(byte[] pdf, byte[]? fondo) => fondo is null ? pdf : FondoDocumento.Aplicar(pdf, fondo);

    private static string FechaLarga(DateTimeOffset f, string zona)
    {
        TimeZoneInfo z;
        try { z = TimeZoneInfo.FindSystemTimeZoneById(zona); } catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { z = TimeZoneInfo.Utc; }
        return TimeZoneInfo.ConvertTime(f, z).ToString("d 'de' MMMM 'de' yyyy", new System.Globalization.CultureInfo("es-CR"));
    }

    private static DateOnly FechaLocal(DateTimeOffset f, string zona)
    {
        try { return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(f, TimeZoneInfo.FindSystemTimeZoneById(zona)).DateTime); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { return DateOnly.FromDateTime(f.UtcDateTime); }
    }

    private static async Task<IResult> Crear(SolicitudNuevoBorrador s, HttpContext http, SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj,
        ControlAccesoDocumentos acceso, ServicioOficina oficina, ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        var (b, error) = await NuevoAsync(s, http.User.IdObligatorio(), db, parametros, reloj, acceso, oficina, almacenamiento, ct);
        if (b is null) return error!;
        db.Borradores.Add(b);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/borradores/{b.Id}", new { b.Id });
    }

    /// <summary>
    /// Arma un borrador nuevo (sin guardarlo): plantilla, datos, remitente sugerido y el documento base. Lo usan «Nuevo documento»
    /// y el acta de reunión asistida (que fija el tipo documental cuando no hay plantilla del tipo).
    /// </summary>
    internal static async Task<(Borrador? B, IResult? Error)> NuevoAsync(SolicitudNuevoBorrador s, Guid yo, SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj,
        ControlAccesoDocumentos acceso, ServicioOficina oficina, ServicioAlmacenamiento almacenamiento, CancellationToken ct, string? tipoSinPlantilla = null)
    {
        // Respuesta vinculada: el documento debe ser visible para quien responde y estar vigente.
        RespuestaBase? resp = null;
        if (s.RespondeA is { } rid)
        {
            var sol = await acceso.SolicitanteAsync(yo, ct);
            resp = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(d => d.Id == rid && d.Estado == EstadoDocumento.Registrado)
                .Select(d => new RespuestaBase(d.Id, d.NumeroOficial ?? d.Codigo, d.Titulo, d.Asunto, d.Remitente, d.NivelAcceso, d.ExpedienteId)).FirstOrDefaultAsync(ct);
            if (resp is null) return (null, Respuestas.Validacion("respondeA", "El documento que quiere responder no existe, no tiene acceso o está anulado."));
            // Su expediente, si sigue abierto y la persona puede agregarle documentos: la respuesta queda en el mismo trámite.
            if (s.ExpedienteId is null && resp.ExpedienteId is { } re && await acceso.NivelExpedienteAsync(sol.SinPrestamos(), re, ct) >= NivelPermiso.Editar
                && await db.Expedientes.AnyAsync(e => e.Id == re && e.Estado == EstadoExpediente.Abierto, ct))
                s = s with { ExpedienteId = re };
        }
        // Solo un expediente abierto en el que la persona puede agregar documentos (si no, el borrador revelaría su título).
        if (s.ExpedienteId is { } eid0 && (await acceso.NivelExpedienteAsync((await acceso.SolicitanteAsync(yo, ct)).SinPrestamos(), eid0, ct) < NivelPermiso.Editar
            || !await db.Expedientes.AnyAsync(e => e.Id == eid0 && e.Estado == EstadoExpediente.Abierto, ct)))
            return (null, Respuestas.Validacion("expedienteId", "El expediente no existe, no tiene acceso o está cerrado."));
        Plantilla? p = null;
        if (s.PlantillaId is { } pid && (p = await db.Plantillas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == pid && x.Activa, ct)) is null)
            return (null, Respuestas.Validacion("plantillaId", "La plantilla no existe o está inactiva."));
        var asunto = resp is null ? p?.AsuntoSugerido : Recortar($"Respuesta a {resp.Codigo}: {resp.Asunto ?? resp.Titulo}", 500);
        var destinatario = resp?.Remitente;
        var vars = await VariablesAsync(db, parametros, yo, destinatario, asunto, reloj, ct);
        var b = new Borrador
        {
            PlantillaId = p?.Id, Titulo = !string.IsNullOrWhiteSpace(s.Titulo) ? s.Titulo.Trim()
                : resp is not null ? Recortar($"Respuesta a {resp.Codigo} «{resp.Titulo}»", 300)
                // Sin título escrito, nace vacío: al guardar toma el asunto si sigue vacío.
                : p?.AsuntoSugerido?.Trim() ?? "",
            TipoDocumental = p?.TipoDocumental ?? tipoSinPlantilla ?? "OFI", Asunto = asunto, Destinatario = destinatario, RespondeAId = resp?.Id,
            // La respuesta no baja el nivel de acceso del documento que responde (si la plantilla sugiere uno más abierto).
            NivelAcceso = resp is not null && Restriccion(resp.NivelAcceso) > Restriccion(p?.NivelAccesoSugerido ?? NivelesAcceso.Interno)
                ? resp.NivelAcceso : p?.NivelAccesoSugerido ?? NivelesAcceso.Interno,
            Cuerpo = p is null ? "" : VariablesPlantilla.Aplicar(p.Cuerpo, vars), ExpedienteId = s.ExpedienteId, AutorId = yo,
            UnidadId = await db.Usuarios.Where(u => u.Id == yo).Select(u => u.UnidadId).FirstAsync(ct),
        };
        // Todo documento se redacta con el formulario (datos, remitentes, cuerpo y envío). Solo una plantilla de Word sin
        // {{cuerpo}} (diseñada para editarse completa en Word) sigue en el editor de Word.
        var docxPlantilla = p?.Docx is { } a ? await almacenamiento.LeerArchivoAsync(a, ct) : null;
        if (docxPlantilla is null || p!.SoloCuerpo || DocumentoWord.Variables(docxPlantilla).Any(v => v.Equals(CuerpoHtml.Variable, StringComparison.OrdinalIgnoreCase)))
        {
            // Se guarda la plantilla tal cual (el documento se arma con los datos al revisar y al emitir).
            var campos = RedaccionFormulario.Unir(await MetadatosApi.CamposAsync(db, b.TipoDocumental, ct), RedaccionFormulario.Lista<CampoPlantilla>(p?.Campos));
            var conCuerpo = p is not null && p.Cuerpo.Contains("{{" + CuerpoHtml.Variable, StringComparison.OrdinalIgnoreCase);
            var plantillaDocx = docxPlantilla ?? DocumentoWord.DesdeTexto(await OficinaApi.EncabezadoAsync(db, parametros, b.TipoDocumental, ct),
                conCuerpo ? p!.Cuerpo : RedaccionFormulario.CuerpoBase(campos), p is null ? null : OficinaApi.MargenesFondo(p));
            b.Cuerpo = "";
            // Una plantilla de texto completo (sin {{cuerpo}}) aporta su texto como punto de partida del cuerpo.
            b.CuerpoHtml = p is not null && !conCuerpo && docxPlantilla is null ? RedaccionFormulario.CuerpoDesdeModelo(p.Cuerpo, vars) : "";
            b.Cuerpo = CuerpoHtml.Texto(b.CuerpoHtml);
            // En una respuesta, el campo «referencia» de la plantilla lleva el número del documento que responde.
            b.Campos = RedaccionFormulario.AJson(campos.ToDictionary(c => c.Clave,
                c => resp is not null && c.Clave.Equals("referencia", StringComparison.OrdinalIgnoreCase) ? resp.Codigo : (string?)null));
            b.RequiereFirma = p?.RequiereFirma ?? true;
            b.Docx = await almacenamiento.GuardarArchivoAsync(plantillaDocx, b.NivelAcceso, ct);
            // Quien redacta y puede firmar es, de entrada, el remitente.
            var firmantes = await ConPermisoAsync(db, Permisos.DocumentosFirmar, ct);
            if (firmantes.Any(x => x.Id == yo)) b.Remitentes = RedaccionFormulario.AJson(new List<Guid> { yo });
            // Quien no firma: se sugiere la jefatura de su unidad (con permiso de firma); puede cambiarla.
            else if (b.UnidadId is { } uid
                && firmantes.Select(x => x.Id).Intersect(await Acuerdos.AmbitoAcuerdos.JefaturasAsync(db, uid, reloj.GetUtcNow(), ct)).FirstOrDefault() is { } jefe && jefe != Guid.Empty)
                b.Remitentes = RedaccionFormulario.AJson(new List<Guid> { jefe });
        }
        // Con el editor de oficina disponible, el borrador nace en Word (de la plantilla de Word o con membrete).
        else if (oficina.Configurado)
            await OficinaApi.GuardarDocxAsync(b, await OficinaApi.DocxInicialAsync(p, p?.Cuerpo ?? "", b.TipoDocumental, vars, db, parametros, almacenamiento, ct),
                almacenamiento, reloj, nuevaClave: true, ct);
        return (b, null);
    }


    /// <summary>
    /// «Usar como base»: un borrador nuevo con el tipo, la plantilla, los destinatarios, los datos y el cuerpo de otro (para los
    /// documentos que se repiten). Se puede partir de un borrador propio (como autor o remitente) o de un documento emitido desde la
    /// redacción que la persona puede ver. No se copian el historial, la revisión, las firmas ni el número.
    /// </summary>
    private static async Task<IResult> Copiar(SolicitudCopiaBorrador s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ServicioAlmacenamiento almacenamiento, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var sol = await acceso.SolicitanteAsync(yo, ct);
        var o = await OrigenVisibleAsync(db, sol, s.BorradorId, s.DocumentoId, ct);
        if (o is null) return Respuestas.NoEncontrado(s.DocumentoId is not null ? "La redacción de ese documento" : "El borrador");

        // El expediente solo si sigue abierto y la persona puede agregarle documentos; la plantilla, si sigue activa.
        var expediente = o.ExpedienteId is { } eid && await acceso.NivelExpedienteAsync(sol.SinPrestamos(), eid, ct) >= NivelPermiso.Editar
            && await db.Expedientes.AnyAsync(e => e.Id == eid && e.Estado == EstadoExpediente.Abierto, ct) ? o.ExpedienteId : null;
        var plantilla = o.PlantillaId is { } pid && await db.Plantillas.AnyAsync(x => x.Id == pid && x.Activa, ct) ? o.PlantillaId : null;
        var b = new Borrador
        {
            PlantillaId = plantilla, Titulo = o.Titulo, TipoDocumental = o.TipoDocumental, NivelAcceso = o.NivelAcceso, Destinatario = o.Destinatario,
            Asunto = o.Asunto, Cuerpo = o.Cuerpo, CuerpoHtml = o.CuerpoHtml, ExpedienteId = expediente, AutorId = yo,
            UnidadId = await db.Usuarios.Where(u => u.Id == yo).Select(u => u.UnidadId).FirstAsync(ct),
            AreaProductoraId = o.AreaProductoraId, AreasProductorasAdicionales = [.. o.AreasProductorasAdicionales], UnaSolaArea = o.UnaSolaArea,
            ProcesoProductorId = o.ProcesoProductorId, Remitentes = o.Remitentes, FirmaEnOrden = o.FirmaEnOrden, Campos = o.Campos,
            RequiereFirma = o.RequiereFirma, Destinos = o.Destinos, Correos = o.Correos,
        };
        // Archivos propios (otra clave de cifrado): el borrador nuevo no comparte nada con el anterior.
        if (o.Docx is { } dx && await almacenamiento.LeerArchivoAsync(dx, ct) is { } docx)
        {
            b.Docx = await almacenamiento.GuardarArchivoAsync(docx, b.NivelAcceso, ct);
            b.DocxGuardadoEn = o.DocxGuardadoEn;
        }
        if (o.CuerpoWord is { } cw && await almacenamiento.LeerArchivoAsync(cw, ct) is { } cuerpoWord)
        {
            b.CuerpoWord = await almacenamiento.GuardarArchivoAsync(cuerpoWord, b.NivelAcceso, ct);
            b.CuerpoWordGuardadoEn = o.CuerpoWordGuardadoEn;
        }
        db.Borradores.Add(b);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "borrador.copia",
            Descripcion: $"Borrador nuevo a partir de «{o.Titulo}».", EntidadTipo: "Borrador", EntidadId: b.Id.ToString()), ct);
        return Results.Created($"/api/borradores/{b.Id}", new { b.Id });
    }

    /// <summary>
    /// Borrador del que se puede partir: uno propio (autor o remitente) o la redacción de un documento que la persona puede ver.
    /// </summary>
    private static async Task<Borrador?> OrigenVisibleAsync(SgdiDbContext db, Solicitante sol, Guid? borradorId, Guid? documentoId, CancellationToken ct)
    {
        var yo = sol.UsuarioId;
        if (borradorId is { } bid)
        {
            var o = await db.Borradores.AsNoTracking().FirstOrDefaultAsync(x => x.Id == bid, ct);
            if (o is null) return null;
            if (o.AutorId == yo || RedaccionFormulario.RemitentesDe(o).Contains(yo)) return o;
            return o.DocumentoId is { } did0 && await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).AnyAsync(d => d.Id == did0, ct) ? o : null;
        }
        if (documentoId is { } did && await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).AnyAsync(d => d.Id == did, ct))
            return await db.Borradores.AsNoTracking().FirstOrDefaultAsync(x => x.DocumentoId == did, ct);
        return null;
    }

    /// <summary>Modelos personales de quien redacta, con el tipo y el asunto de su origen (para reconocerlos).</summary>
    private static async Task<IResult> ModelosPersonales(HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var l = await (from m in db.ModelosPersonales.AsNoTracking()
                       join b in db.Borradores.AsNoTracking() on m.BorradorId equals b.Id
                       where m.UsuarioId == yo
                       orderby m.Nombre
                       select new { id = m.Id, nombre = m.Nombre, borradorId = m.BorradorId, tipoDocumental = b.TipoDocumental, asunto = b.Asunto ?? b.Titulo }).ToListAsync(ct);
        return Results.Ok(l);
    }

    /// <summary>Guarda un borrador (o la redacción de un documento emitido) como modelo personal con un nombre.</summary>
    private static async Task<IResult> GuardarModelo(SolicitudModeloPersonal s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var o = await OrigenVisibleAsync(db, await acceso.SolicitanteAsync(yo, ct), s.BorradorId, s.DocumentoId, ct);
        if (o is null) return Respuestas.NoEncontrado(s.DocumentoId is not null ? "La redacción de ese documento" : "El borrador");
        var nombre = s.Nombre.Trim();
        var mismo = await db.ModelosPersonales.FirstOrDefaultAsync(m => m.UsuarioId == yo && m.Nombre == nombre, ct);
        // El mismo nombre reemplaza al anterior (se actualiza el modelo).
        if (mismo is not null) mismo.BorradorId = o.Id;
        else
        {
            if (await db.ModelosPersonales.CountAsync(m => m.UsuarioId == yo, ct) >= 30)
                return Respuestas.Error("Tiene 30 modelos personales: quite alguno antes de guardar otro.", 409);
            db.ModelosPersonales.Add(new ModeloPersonal { UsuarioId = yo, Nombre = nombre, BorradorId = o.Id });
        }
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { reemplazado = mismo is not null });
    }

    private static async Task<IResult> QuitarModelo(Guid id, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var m = await db.ModelosPersonales.FirstOrDefaultAsync(x => x.Id == id && x.UsuarioId == yo, ct);
        if (m is null) return Respuestas.NoEncontrado("El modelo");
        db.ModelosPersonales.Remove(m);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private sealed record RespuestaBase(Guid Id, string Codigo, string Titulo, string? Asunto, string? Remitente, string NivelAcceso, Guid? ExpedienteId);

    private static int Restriccion(string nivel) => nivel switch
    {
        NivelesAcceso.Publico => 0, NivelesAcceso.Interno => 1, NivelesAcceso.Confidencial => 2, NivelesAcceso.Restringido => 3, _ => 1,
    };

    private static string Recortar(string texto, int max) => texto.Length <= max ? texto : texto[..(max - 1)] + "…";

    private static async Task<IResult> Guardar(Guid id, SolicitudBorrador s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IServicioParametros parametros,
        TimeProvider reloj, ServicioProductor productor, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var b = await db.Borradores.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (b is null || (b.AutorId != yo && !RedaccionFormulario.RemitentesDe(b).Contains(yo))) return Respuestas.NoEncontrado("El borrador");
        // Quien firma puede corregir todo lo que le enviaron mientras está pendiente de su firma; el autor, mientras redacta.
        var corrige = RedaccionRevision.FirmanteCorrige(b, yo);
        if (!corrige && !RedaccionRevision.AutorEdita(b, yo))
            return Respuestas.Error(b.Estado switch
            {
                EstadoBorrador.EnRevision => "Está en revisión: espere a que se lo devuelvan.",
                EstadoBorrador.Aprobado when b.AutorId == yo => "Está pendiente de firma: quien firma puede corregirlo o devolvérselo.",
                _ => "Este borrador ya no se puede modificar.",
            }, 409);
        var versionAntes = corrige ? RedaccionRevision.Instantanea(b) : null;
        if (s.Revision != b.Revision) return Respuestas.Error("El borrador cambió en otra pestaña o por otra persona. Recárguelo.", 409);
        var sol = await acceso.SolicitanteAsync(yo, ct);
        if (!await db.Catalogos.AnyAsync(c => c.Catalogo == "tipo_documental" && c.Codigo == s.TipoDocumental && c.Activo, ct)) return Respuestas.Validacion("tipoDocumental", "Tipo documental no válido.");
        if (!await db.Catalogos.AnyAsync(c => c.Catalogo == "nivel_acceso" && c.Codigo == s.NivelAcceso && c.Activo, ct)) return Respuestas.Validacion("nivelAcceso", "Nivel no válido.");
        if (!ControlAccesoDocumentos.PuedeClasificar(s.NivelAcceso, sol)) return Respuestas.Validacion("nivelAcceso", "No puede clasificar como restringido.");
        if (s.ExpedienteId is { } eid && (await acceso.NivelExpedienteAsync(sol.SinPrestamos(), eid, ct) < NivelPermiso.Editar || !await db.Expedientes.AnyAsync(e => e.Id == eid && e.Estado == EstadoExpediente.Abierto, ct)))
            return Respuestas.Validacion("expedienteId", "El expediente no existe, no tiene acceso o está cerrado.");
        if (s.FirmanteId is { } fid && fid != yo && (await ConPermisoAsync(db, Permisos.DocumentosFirmar, ct)).All(p => p.Id != fid))
            return Respuestas.Validacion("firmanteId", "Esa persona no puede firmar documentos.");
        // Remitentes: todos con permiso de firma, sin repetir. El primero es el principal (su unidad numera el documento).
        List<Guid>? remitentes = null;
        if (s.Remitentes is not null)
        {
            remitentes = s.Remitentes.Distinct().ToList();
            if (remitentes.Count > 10) return Respuestas.Validacion("remitentes", "Hasta 10 remitentes.");
            var conFirma = (await ConPermisoAsync(db, Permisos.DocumentosFirmar, ct)).Select(p => p.Id).ToHashSet();
            if (remitentes.FirstOrDefault(r => !conFirma.Contains(r)) is var sinFirma && sinFirma != Guid.Empty)
                return Respuestas.Validacion("remitentes", sinFirma == yo ? "Usted no tiene permiso de firma: no puede ser remitente." : "Una de las personas remitentes no puede firmar documentos.");
        }
        // En el borrador solo se valida lo indicado; lo que exige el modelo se comprueba al emitir.
        if (s.ExpedienteId is null && await productor.ValidarNodosAsync(s.AreaProductoraId, s.ProcesoProductorId, ct) is { Ok: false } pv)
            return Respuestas.Validacion(pv.Campo!, pv.Error!);
        // Plantilla de formulario: datos propios, cuerpo con formato (depurado) y envío.
        if (b.CuerpoHtml is not null)
        {
            var (valores, ev) = RedaccionFormulario.ValidarValores(await CamposDeAsync(b, db, ct), s.Campos);
            if (ev is not null) return ev;
            if (RedaccionFormulario.ValidarEnvio(s.Destinos, s.Correos, s.NivelAcceso) is { } ee) return ee;
            // Con el cuerpo en Word, lo guarda Word; aquí solo cambian los datos. El cuerpo de una minuta solo lo cambia su jefatura:
            // las demás personas proponen los cambios como observaciones desde la revisión de la minuta.
            if (b.CuerpoWord is null && await ActasReunionApi.CuerpoLibreAsync(db, b.Id, yo, reloj.GetUtcNow(), ct))
            {
                var html = CuerpoHtml.Depurar(s.CuerpoHtml);
                if (html.Length > RedaccionFormulario.MaximoHtml) return Respuestas.Validacion("cuerpoHtml", "El cuerpo es demasiado grande (imágenes muy pesadas).");
                var texto = CuerpoHtml.Texto(html);
                b.CuerpoHtml = html;
                b.Cuerpo = texto.Length > 100000 ? texto[..100000] : texto;
            }
            b.Campos = RedaccionFormulario.AJson(valores);
            b.Destinos = RedaccionFormulario.AJson(s.Destinos ?? []);
            b.Correos = RedaccionFormulario.AJson((s.Correos ?? []).Select(c => new CorreoEnvio(c.Nombre.Trim(), c.Correo.Trim())).ToList());
        }
        // Lo que se escriba como destinatario o asunto completa esas variables si siguen en el cuerpo.
        var vars = await VariablesAsync(db, parametros, b.AutorId, s.Destinatario, s.Asunto, reloj, ct);
        // Sin título, el documento se titula con su asunto.
        b.Titulo = (s.Titulo ?? "").Trim() is { Length: > 0 } tit ? tit : Recortar(s.Asunto?.Trim() ?? "", 300); b.TipoDocumental = s.TipoDocumental; b.NivelAcceso = s.NivelAcceso; b.Destinatario = s.Destinatario?.Trim(); b.Asunto = s.Asunto?.Trim();
        // En Word el contenido lo guarda el editor; aquí solo cambian los datos generales.
        if (b.Docx is null) b.Cuerpo = VariablesPlantilla.Aplicar(s.Cuerpo ?? "", vars.Where(v => v.Key is "destinatario" or "asunto").ToDictionary());
        b.ExpedienteId = s.ExpedienteId; b.FirmanteId = s.FirmanteId; b.Revision++;
        if (remitentes is not null)
        {
            b.Remitentes = remitentes.Count > 0 ? RedaccionFormulario.AJson(remitentes) : null;
            b.FirmanteId = remitentes.Count > 0 ? remitentes[0] : null;
            b.FirmaEnOrden = s.FirmaEnOrden && remitentes.Count > 1;
            // La unidad emisora es la del remitente principal (o la de quien redacta, si todavía no hay remitentes).
            var principal = remitentes.Count > 0 ? remitentes[0] : b.AutorId;
            b.UnidadId = await db.Usuarios.Where(u => u.Id == principal).Select(u => u.UnidadId).FirstAsync(ct);
        }
        // Áreas productoras: una por remitente (la de su unidad), en el mismo orden y sin repetir; la del principal es la principal.
        // Con varias, quien redacta puede dejar una sola (la que elija de entre ellas).
        var areas = s.ExpedienteId is null ? await AreasDeRemitentesAsync(db, productor, RedaccionFormulario.Lista<Guid>(b.Remitentes), ct) : [];
        if (s.ExpedienteId is not null)
        {
            b.AreaProductoraId = null; b.AreasProductorasAdicionales = []; b.UnaSolaArea = false;
        }
        else if (areas.Count == 0)
        {
            b.AreaProductoraId = s.AreaProductoraId; b.AreasProductorasAdicionales = []; b.UnaSolaArea = false;
        }
        else if (s.UnaSolaArea && areas.Count > 1)
        {
            b.AreaProductoraId = s.AreaProductoraId is { } elegida && areas.Contains(elegida) ? elegida : areas[0];
            b.AreasProductorasAdicionales = []; b.UnaSolaArea = true;
        }
        else
        {
            b.AreaProductoraId = areas[0]; b.AreasProductorasAdicionales = areas.Skip(1).ToList(); b.UnaSolaArea = false;
        }
        b.ProcesoProductorId = s.ExpedienteId is null ? s.ProcesoProductorId : null;
        if (versionAntes is not null)
        {
            // Quien corrige sigue siendo remitente: si debe firmarlo otra persona, se devuelve al autor.
            if (!RedaccionFormulario.RemitentesDe(b).Contains(yo))
                return Respuestas.Validacion(b.Remitentes is null ? "firmanteId" : "remitentes", "Usted debe seguir como remitente para firmarlo. Si lo debe firmar otra persona, devuélvalo al autor.");
            await RedaccionRevision.RegistrarCorreccionAsync(db, b, yo, versionAntes, await CamposDeAsync(b, db, ct), reloj, ct);
        }
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { b.Revision });
    }

    /// <summary>Área de la unidad de cada remitente, en orden y sin repetir (los que no tienen área se omiten).</summary>
    internal static async Task<List<Guid>> AreasDeRemitentesAsync(SgdiDbContext db, ServicioProductor productor, IReadOnlyList<Guid> remitentes, CancellationToken ct)
    {
        var unidades = await db.Usuarios.AsNoTracking().Where(u => remitentes.Contains(u.Id)).Select(u => new { u.Id, u.UnidadId }).ToDictionaryAsync(u => u.Id, u => u.UnidadId, ct);
        var areas = new List<Guid>();
        foreach (var r in remitentes)
            if (await productor.AreaDeUnidadAsync(unidades.GetValueOrDefault(r), ct) is { } a && !areas.Contains(a)) areas.Add(a);
        return areas;
    }

    private static async Task<IResult> Enviar(Guid id, SolicitudEnviar s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj,
        ServicioNotificaciones avisos, ServicioOficina oficina, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var b = await db.Borradores.FirstOrDefaultAsync(x => x.Id == id && x.AutorId == yo, ct);
        if (b is null) return Respuestas.NoEncontrado("El borrador");
        if (b.Estado is not (EstadoBorrador.Borrador or EstadoBorrador.Devuelto)) return Respuestas.Error("Solo se envían borradores en redacción.", 409);
        if (s.RevisorId == yo) return Respuestas.Validacion("revisorId", "La revisión la hace otra persona.");
        if ((await ConPermisoAsync(db, Permisos.DocumentosRevisar, ct)).All(r => r.Id != s.RevisorId)) return Respuestas.Validacion("revisorId", "Esa persona no puede revisar documentos.");
        if (await OficinaApi.AsegurarGuardadoAsync(b, db, oficina, reloj, ct) is { } pendiente) return Respuestas.Error(pendiente, 409);
        if (b.CuerpoHtml is not null && RedaccionFormulario.Faltantes(await CamposDeAsync(b, db, ct), RedaccionFormulario.Valores(b.Campos), b.Cuerpo, b.Titulo) is { Count: > 0 } faltan)
            return Respuestas.Validacion("cuerpo", $"Complete antes de enviar: {string.Join(", ", faltan)}.");
        if (string.IsNullOrWhiteSpace(b.Cuerpo)) return Respuestas.Validacion("cuerpo", "El documento está vacío.");
        if (b.Docx is not null) b.VersionDocx++;
        b.RevisorId = s.RevisorId; b.Estado = EstadoBorrador.EnRevision; b.EnviadoEn = reloj.GetUtcNow(); b.ObservacionRevision = null; b.Revision++; b.Ronda++;
        RedaccionRevision.Anotar(db, b, yo, TiposEventoBorrador.EnvioRevision, null, reloj);
        await db.SaveChangesAsync(ct);
        var autor = await db.Usuarios.Where(u => u.Id == yo).Select(u => u.NombreCompleto).FirstAsync(ct);
        await avisos.AUsuariosAsync([s.RevisorId], new Aviso("borrador.revision", $"Revisión pendiente: «{b.Titulo}»", $"{autor} le envió un borrador para revisar.", $"/redactar/{id}"), yo, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "borrador.envio_revision", Descripcion: $"Envío a revisión del borrador «{b.Titulo}».",
            EntidadTipo: "Borrador", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Plantilla de formulario firmada por otra persona: el autor se la envía directamente (sin revisión aparte). Queda
    /// «Aprobado», que en este circuito significa «por firmar»: la persona firmante lo emite y firma, o lo devuelve.
    /// </summary>
    private static async Task<IResult> EnviarAFirma(Guid id, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj,
        ServicioNotificaciones avisos, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var b = await db.Borradores.FirstOrDefaultAsync(x => x.Id == id && x.AutorId == yo, ct);
        if (b is null) return Respuestas.NoEncontrado("El borrador");
        if (b.CuerpoHtml is null) return Respuestas.Error("Este borrador sigue el circuito con revisión.", 409);
        if (b.Estado is not (EstadoBorrador.Borrador or EstadoBorrador.Devuelto)) return Respuestas.Error("Solo se envían borradores en redacción.", 409);
        // Quien redacta sin ser remitente no lo emite: se lo envía a los remitentes, que lo emiten y firman o lo devuelven.
        var remitentes = RedaccionFormulario.RemitentesDe(b);
        if (b.Remitentes is null && b.FirmanteId is null) return Respuestas.Validacion("remitentes", "Elija a los remitentes del documento.");
        if (remitentes.Contains(yo)) return Respuestas.Validacion("remitentes", "Usted es remitente: emítalo y fírmelo directamente.");
        if (await ActasReunionApi.BloqueoFirmaAsync(db, b.Id, reloj, ct) is { } bloqueo) return Respuestas.Error(bloqueo, 409);
        return await PasarAFirmaAsync(b, yo, db, bitacora, reloj, avisos, ct);
    }

    /// <summary>
    /// Pasa a «por firmar» un documento de formulario en redacción y avisa a los remitentes. Lo usa quien redacta y, en las
    /// minutas de reunión cuyo plazo de revisión terminó, la jefatura en nombre de quien la preparó.
    /// </summary>
    internal static async Task<IResult> PasarAFirmaAsync(Borrador b, Guid yo, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj,
        ServicioNotificaciones avisos, CancellationToken ct)
    {
        var id = b.Id;
        var remitentes = RedaccionFormulario.RemitentesDe(b);
        if (b.Remitentes is null && b.FirmanteId is null) return Respuestas.Validacion("remitentes", "Elija a los remitentes del documento.");
        var conFirma = (await ConPermisoAsync(db, Permisos.DocumentosFirmar, ct)).Select(p => p.Id).ToHashSet();
        if (remitentes.Any(r => !conFirma.Contains(r))) return Respuestas.Validacion("remitentes", "Una de las personas remitentes no puede firmar documentos.");
        if (RedaccionFormulario.Faltantes(await CamposDeAsync(b, db, ct), RedaccionFormulario.Valores(b.Campos), b.Cuerpo, b.Titulo) is { Count: > 0 } faltan)
            return Respuestas.Validacion("cuerpo", $"Complete antes de enviar: {string.Join(", ", faltan)}.");
        b.RevisorId = null; b.Estado = EstadoBorrador.Aprobado; b.EnviadoEn = reloj.GetUtcNow(); b.ObservacionRevision = null; b.RevisadoEn = null; b.Revision++; b.Ronda++;
        RedaccionRevision.Anotar(db, b, yo, TiposEventoBorrador.EnvioFirma, null, reloj);
        await db.SaveChangesAsync(ct);
        var autor = await db.Usuarios.Where(u => u.Id == yo).Select(u => u.NombreCompleto).FirstAsync(ct);
        await avisos.AUsuariosAsync(remitentes.Where(r => r != yo).ToList(), new Aviso("borrador.firma", $"Pendiente de su firma: «{b.Titulo}»", $"{autor} le envió un documento para firmar.", $"/redactar/{id}"), yo, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "borrador.envio_firma", Descripcion: $"Envío a firma del borrador «{b.Titulo}».",
            EntidadTipo: "Borrador", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Quien firma devuelve al autor un documento por firmar, con lo que debe corregirse (en los dos circuitos: con revisión
    /// aparte o enviado directamente a firma). Lo que ya hubiera corregido queda en el documento y en el historial.
    /// </summary>
    private static async Task<IResult> DevolverDeFirma(Guid id, SolicitudObservacionRevision s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora,
        TimeProvider reloj, ServicioNotificaciones avisos, ServicioOficina oficina, ServicioPermisos permisos, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var b = await db.Borradores.FirstOrDefaultAsync(x => x.Id == id && x.AutorId != yo, ct);
        var sup = b is null ? null : EnSuplencia(b, yo, await Suplencias.ConFirmaAsync(db, permisos, yo, reloj.GetUtcNow(), ct));
        if (b is null || (!RedaccionFormulario.RemitentesDe(b).Contains(yo) && sup is null)) return Respuestas.NoEncontrado("El borrador");
        if (b.Estado != EstadoBorrador.Aprobado) return Respuestas.Error("El borrador no está pendiente de su firma.", 409);
        if (string.IsNullOrWhiteSpace(s.Observacion)) return Respuestas.Validacion("observacion", "Indique qué debe corregirse.");
        // Si lo corrigió en Word, el editor entrega los cambios y se cierra su sesión antes de devolverlo.
        if (await OficinaApi.AsegurarGuardadoAsync(b, db, oficina, reloj, ct) is { } pendiente) return Respuestas.Error(pendiente, 409);
        if (b.Docx is not null) b.VersionDocx++;
        b.Estado = EstadoBorrador.Devuelto; b.ObservacionRevision = s.Observacion.Trim(); b.RevisadoEn = reloj.GetUtcNow(); b.Revision++;
        RedaccionRevision.Anotar(db, b, yo, TiposEventoBorrador.Devolucion, b.ObservacionRevision, reloj);
        await db.SaveChangesAsync(ct);
        await avisos.AUsuariosAsync([b.AutorId], new Aviso("borrador.devuelto", $"Devuelto para corregir: «{b.Titulo}»", b.ObservacionRevision, $"/redactar/{id}"), yo, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "borrador.devolucion",
            Descripcion: $"Devolución del borrador «{b.Titulo}» por quien firma{(sup is null ? "" : $" (en suplencia de {sup.Nombre})")}.",
            EntidadTipo: "Borrador", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Revisar(Guid id, bool aprobar, SolicitudObservacionRevision s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora,
        TimeProvider reloj, ServicioNotificaciones avisos, ServicioOficina oficina, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var b = await db.Borradores.FirstOrDefaultAsync(x => x.Id == id && x.RevisorId == yo, ct);
        if (b is null) return Respuestas.NoEncontrado("El borrador");
        if (b.Estado != EstadoBorrador.EnRevision) return Respuestas.Error("El borrador no está pendiente de su revisión.", 409);
        if (!aprobar && string.IsNullOrWhiteSpace(s.Observacion)) return Respuestas.Validacion("observacion", "Indique qué debe corregirse.");
        // Los cambios propuestos en el editor (control de cambios) se entregan antes de devolver o aprobar.
        if (await OficinaApi.AsegurarGuardadoAsync(b, db, oficina, reloj, ct) is { } pendiente) return Respuestas.Error(pendiente, 409);
        if (b.Docx is not null) b.VersionDocx++;
        b.Estado = aprobar ? EstadoBorrador.Aprobado : EstadoBorrador.Devuelto;
        b.ObservacionRevision = s.Observacion?.Trim(); b.RevisadoEn = reloj.GetUtcNow(); b.Revision++;
        RedaccionRevision.Anotar(db, b, yo, aprobar ? TiposEventoBorrador.Aprobacion : TiposEventoBorrador.Devolucion, b.ObservacionRevision, reloj);
        await db.SaveChangesAsync(ct);
        await avisos.AUsuariosAsync([b.AutorId], new Aviso(aprobar ? "borrador.aprobado" : "borrador.devuelto",
            aprobar ? $"Aprobado: «{b.Titulo}»" : $"Devuelto para corregir: «{b.Titulo}»", b.ObservacionRevision, $"/redactar/{id}"), yo, ct);
        if (aprobar && b.FirmanteId is { } firmante && firmante != b.AutorId)
            await avisos.AUsuariosAsync([firmante], new Aviso("borrador.firma", $"Pendiente de su firma: «{b.Titulo}»", "El borrador fue aprobado y espera su firma.", $"/redactar/{id}"), yo, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, aprobar ? "borrador.aprobacion" : "borrador.devolucion",
            Descripcion: $"{(aprobar ? "Aprobación" : "Devolución")} del borrador «{b.Titulo}».", EntidadTipo: "Borrador", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Descartar(Guid id, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var b = await db.Borradores.FirstOrDefaultAsync(x => x.Id == id && x.AutorId == http.User.IdObligatorio(), ct);
        if (b is null) return Respuestas.NoEncontrado("El borrador");
        if (b.Estado == EstadoBorrador.Emitido) return Respuestas.Error("Un documento emitido no se descarta; se anula.", 409);
        b.Estado = EstadoBorrador.Descartado;
        b.DescartadoEn = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<DatosPdf> DatosPdfAsync(Borrador b, string tipo, string? codigo, string cuerpo, DateTimeOffset fecha, bool borrador, IReadOnlyList<FirmaEnPdf> firmas,
        string? url, IServicioParametros parametros, CancellationToken ct, SgdiDbContext? db = null, MargenesPagina? fondo = null)
        => new(await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa", await parametros.TextoAsync(ClavesParametro.Lema, ct),
            await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8", b.Titulo, codigo, tipo, b.Destinatario, b.Asunto, cuerpo, fecha,
            await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC", borrador, firmas, url,
            db is null ? null : await RemitentesTextoAsync(db, RedaccionFormulario.RemitentesDe(b), ct), fondo);

    private static async Task<string> NombreTipoAsync(SgdiDbContext db, string codigo, CancellationToken ct)
        => await db.Catalogos.Where(c => c.Catalogo == "tipo_documental" && c.Codigo == codigo).Select(c => c.Nombre).FirstOrDefaultAsync(ct) ?? codigo;

    private static async Task<IResult> VistaPrevia(Guid id, HttpContext http, SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj,
        ServicioOficina oficina, ServicioAlmacenamiento almacenamiento, ServicioNumeracion numeracion, ServicioPermisos permisos, CancellationToken ct)
    {
        var yoVp = http.User.IdObligatorio();
        var b = await Accesibles(db, yoVp, await Suplencias.ConFirmaAsync(db, permisos, yoVp, reloj.GetUtcNow(), ct)).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (b is null) return Respuestas.NoEncontrado("El borrador");
        var (fondo, margenes) = await FondoAsync(b.PlantillaId, db, almacenamiento, ct);
        if (b.CuerpoHtml is not null && !oficina.Configurado)
        {
            // Sin servidor de documentos: el PDF sencillo con los datos y el texto del cuerpo.
            var texto = RedaccionFormulario.TextoPlano(b, await CamposDeAsync(b, db, ct));
            http.Response.Headers.CacheControl = "no-store";
            return Results.File(ConFondo(GeneradorPdf.Generar(await DatosPdfAsync(b, await NombreTipoAsync(db, b.TipoDocumental, ct), null, texto, reloj.GetUtcNow(), true, [], null, parametros, ct, db, margenes)), fondo),
                "application/pdf", "vista-previa.pdf");
        }
        if (b.Docx is not null)
        {
            if (!oficina.Configurado) return Respuestas.Error("El editor de oficina no está disponible.", 503);
            // En la vista previa, las marcas que se completan al emitir se muestran como texto indicativo.
            var unidadEmisora = b.UnidadId ?? await db.Usuarios.Where(u => u.Id == (b.FirmanteId ?? b.AutorId)).Select(u => u.UnidadId).FirstOrDefaultAsync(ct);
            var proximo = await numeracion.ProximoAsync(b.TipoDocumental, unidadEmisora, ct);
            var marcaNumero = proximo is null ? "[número al emitir]" : $"[{proximo}]";
            var word = b.CuerpoHtml is not null ? await ArmadoAsync(b, db, parametros, almacenamiento, reloj, new Dictionary<string, string?>
                {
                    ["consecutivo"] = marcaNumero, ["numero"] = marcaNumero, ["codigo_registro"] = "[código de registro]",
                    ["fecha_emision"] = "[fecha de emisión]",
                    [DocumentoWord.VariableFirma] = b.RequiereFirma ? "[Aquí va la firma digital]" : "[Emitido electrónicamente]",
                }, ct)
                : await WordConDatosAsync(b, db, parametros, almacenamiento, reloj, ct);
            var vista = ConFondo(await OficinaApi.PdfDesdeWordAsync(word, b.Titulo, oficina, ct), fondo);
            http.Response.Headers.CacheControl = "no-store";
            return Results.File(MarcaAgua.Aplicar(vista, "BORRADOR", "Vista previa sin validez: el consecutivo y la firma se agregan al emitir") ?? vista, "application/pdf", "vista-previa.pdf");
        }
        var pdf = ConFondo(GeneradorPdf.Generar(await DatosPdfAsync(b, await NombreTipoAsync(db, b.TipoDocumental, ct), null, b.Cuerpo, reloj.GetUtcNow(), true, [], null, parametros, ct, db, margenes)), fondo);
        http.Response.Headers.CacheControl = "no-store";
        return Results.File(pdf, "application/pdf", "vista-previa.pdf");
    }

    /// <summary>
    /// Vuelve a autenticar a quien firma: con su código de verificación en dos pasos si lo tiene activo; si no, con su
    /// contraseña (salvo que la empresa exija MFA para firmar). Devuelve el método usado, que queda sellado en la firma.
    /// </summary>
    internal static async Task<(string? Metodo, IResult? Error)> ReautenticarAsync(Usuario u, SolicitudReautenticar s, ServicioMfa mfa, ServicioContrasenas contrasenas,
        IServicioParametros parametros, IRegistroBitacora bitacora, CancellationToken ct)
    {
        string? metodo = null;
        if (u.MfaActivo && u.SecretoMfaCifrado is not null)
        {
            if (!string.IsNullOrWhiteSpace(s.Codigo) && mfa.VerificarCodigo(mfa.Descifrar(u.SecretoMfaCifrado), s.Codigo.Trim(), u.Id)) metodo = "TOTP";
        }
        else if (await parametros.BooleanoAsync(ClavesParametro.FirmaExigirMfa, false, ct))
            return (null, Respuestas.Error("La empresa exige verificación en dos pasos para firmar. Actívela en Mi perfil.", 403));
        else if (!string.IsNullOrWhiteSpace(s.Contrasena) && contrasenas.Verificar(u, s.Contrasena, out _)) metodo = "Contraseña";

        if (metodo is not null) return (metodo, null);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "firma.autenticacion_fallida", ResultadoEvento.Fallo, SeveridadEvento.Alta,
            "Intento de firma con un código o contraseña incorrectos."), ct);
        return (null, Respuestas.Validacion(u.MfaActivo ? "codigo" : "contrasena", u.MfaActivo ? "Código de verificación incorrecto." : "Contraseña incorrecta."));
    }

    internal static async Task<string> UrlVerificacionAsync(HttpContext http, IServicioParametros parametros, CancellationToken ct)
    {
        var baseUrl = await parametros.TextoAsync(ClavesParametro.UrlVerificacion, ct);
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            // Detrás de nginx, el origen de la interfaz llega en Origin o Referer; si no, el propio host.
            var origen = http.Request.Headers.Origin.ToString();
            if (string.IsNullOrWhiteSpace(origen) && Uri.TryCreate(http.Request.Headers.Referer.ToString(), UriKind.Absolute, out var r)) origen = r.GetLeftPart(UriPartial.Authority);
            baseUrl = string.IsNullOrWhiteSpace(origen) ? $"{http.Request.Scheme}://{http.Request.Host}" : origen;
        }
        return baseUrl.TrimEnd('/') + "/verificar";
    }

    /// <summary>
    /// Emite el borrador: asigna el consecutivo, genera el PDF con el bloque de firma y el código de verificación,
    /// sella la firma sobre la huella del PDF, lo cifra y lo registra como documento. Todo o nada.
    /// </summary>
    private static async Task<IResult> Emitir(Guid id, SolicitudReautenticar s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ServicioConsecutivos consecutivos, ServicioAlmacenamiento almacenamiento, ServicioFirma firmas, ServicioMfa mfa, ServicioContrasenas contrasenas,
        IServicioParametros parametros, IRegistroBitacora bitacora, FirmaPades pades, ServicioNotificaciones avisos, ServicioProductor productor, ILogger<Borrador> log,
        ServicioOficina oficina, ServicioNumeracion numeracion, ServicioPermisos permisos, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var b = await db.Borradores.FirstOrDefaultAsync(x => x.Id == id, ct);
        // Solo un remitente lo emite (quien redacta sin ser remitente se lo envía a firma), o quien lo suple con firma.
        var sup = b is null ? null : EnSuplencia(b, yo, await Suplencias.ConFirmaAsync(db, permisos, yo, reloj.GetUtcNow(), ct));
        if (b is null || (!RedaccionFormulario.RemitentesDe(b).Contains(yo) && sup is null)) return Respuestas.NoEncontrado("El borrador");
        // En suplencia solo se firma lo que ya le enviaron al titular para firmar.
        if (sup is not null && b.Estado != EstadoBorrador.Aprobado) return Respuestas.Error($"Solo puede firmar en suplencia lo que le enviaron a {sup.Nombre} para firmar.", 409);
        if (!firmas.Configurado) return Respuestas.Error("No hay clave de firma configurada en el servidor (Firma:Claves).", 503);
        var exigeRevision = await parametros.BooleanoAsync(ClavesParametro.ExigirRevision, true, ct);
        var formulario = b.CuerpoHtml is not null;
        // Plantilla de formulario: sin revisión aparte; el autor que firma lo emite directamente, y si firma otra persona
        // debe habérselo enviado («Aprobado» = por firmar). Las demás siguen la regla de revisión de la empresa.
        var enRedaccion = b.Estado is EstadoBorrador.Borrador or EstadoBorrador.Devuelto;
        var listo = b.Estado == EstadoBorrador.Aprobado || (enRedaccion && (formulario ? b.AutorId == yo : !exigeRevision));
        if (!listo) return Respuestas.Error(formulario ? "Quien redacta debe enviarle el documento a firma antes de emitirlo."
            : exigeRevision ? "El borrador debe estar aprobado por un revisor antes de emitirse." : "Este borrador no se puede emitir.", 409);
        if (await ActasReunionApi.BloqueoFirmaAsync(db, b.Id, reloj, ct) is { } bloqueoMinuta) return Respuestas.Error(bloqueoMinuta, 409);
        // En Word: el editor entrega sus cambios y se completan las variables con los datos actuales del borrador.
        byte[]? word = null;
        if (formulario)
        {
            if (RedaccionFormulario.Faltantes(await CamposDeAsync(b, db, ct), RedaccionFormulario.Valores(b.Campos), b.Cuerpo, b.Titulo) is { Count: > 0 } faltan)
                return Respuestas.Validacion("cuerpo", $"Complete antes de emitir: {string.Join(", ", faltan)}.");
            // Se arma de nuevo dentro de la transacción, con el consecutivo y la fecha de emisión.
            if (oficina.Configurado) word = await ArmadoAsync(b, db, parametros, almacenamiento, reloj, null, ct);
        }
        else if (b.Docx is not null)
        {
            if (!oficina.Configurado) return Respuestas.Error("El editor de oficina no está disponible para generar el PDF.", 503);
            if (await OficinaApi.AsegurarGuardadoAsync(b, db, oficina, reloj, ct) is { } pendiente) return Respuestas.Error(pendiente, 409);
            word = await WordConDatosAsync(b, db, parametros, almacenamiento, reloj, ct);
        }
        var pendientes = (word is null ? VariablesPlantilla.Pendientes(b.Cuerpo) : DocumentoWord.Variables(word))
            .Where(v => !Reservadas.Contains(v.ToLowerInvariant()) && v.ToLowerInvariant() != DocumentoWord.VariableFirma).ToList();
        if (pendientes.Count > 0) return Respuestas.Validacion("cuerpo", $"Complete las variables: {string.Join(", ", pendientes.Select(v => "{{" + v + "}}"))}.");
        // Quien emite también debe poder agregar documentos al expediente (el autor pudo elegirlo con su propio acceso).
        if (b.ExpedienteId is { } eidA && await acceso.NivelExpedienteAsync((await acceso.SolicitanteAsync(yo, ct)).SinPrestamos(), eidA, ct) < NivelPermiso.Editar)
            return Respuestas.Validacion("expedienteId", "Su acceso al expediente del borrador no le permite agregarle documentos.");
        if (b.ExpedienteId is { } eid && !await db.Expedientes.AnyAsync(e => e.Id == eid && e.Estado == EstadoExpediente.Abierto, ct))
            return Respuestas.Validacion("expedienteId", "El expediente ya no está abierto.");

        var firmante = await db.Usuarios.FirstAsync(u => u.Id == yo, ct);
        var (fondo, margenes) = await FondoAsync(b.PlantillaId, db, almacenamiento, ct);
        var remitentesIds = RedaccionFormulario.RemitentesDe(b);
        var remitente = await RemitentesTextoAsync(db, remitentesIds, ct);
        // El documento emitido queda ligado a su productor (el del expediente, el del borrador o el área de la unidad).
        var prod = await productor.ResolverAsync(b.AreaProductoraId, b.ProcesoProductorId, b.ExpedienteId, b.UnidadId ?? firmante.UnidadId, null, ct);
        if (!prod.Ok) return Respuestas.Validacion(prod.Campo!, prod.Error!);
        // Sin contraseña ni código al emitir: basta la sesión iniciada. La firma digital certificada (tarjeta o RÚBRICA) se
        // hace después y sigue pidiendo el PIN de la tarjeta. Si la empresa exige dos pasos para firmar, la cuenta debe tenerlos.
        if (!firmante.MfaActivo && await parametros.BooleanoAsync(ClavesParametro.FirmaExigirMfa, false, ct))
            return Respuestas.Error("La empresa exige verificación en dos pasos para firmar. Actívela en Mi perfil.", 403);
        var metodo = firmante.MfaActivo ? "Sesión con verificación en dos pasos" : "Sesión iniciada";

        // Consecutivo, registro y firma en una sola transacción: si algo falla no se pierde el número (sin huecos).
        var estrategia = db.Database.CreateExecutionStrategy();
        var (docId, codigoDoc, numeroDoc, verificacion, huellaPdf) = await estrategia.ExecuteAsync(async () =>
        {
            await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
            var codigo = await consecutivos.SiguienteAsync("documento", ct);
            // Número oficial del tipo documental en la unidad emisora (contador propio por año); el código de registro queda aparte.
            var numero = await numeracion.SiguienteAsync(b.TipoDocumental, b.UnidadId ?? firmante.UnidadId, ct);
            var visible = numero ?? codigo;
            var codigoVerif = await firmas.NuevoCodigoAsync(ct);
            var fecha = firmas.Ahora();
            var zona = await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC";
            var alEmitir = new Dictionary<string, string?>
            {
                ["consecutivo"] = visible, ["numero"] = visible, ["codigo_registro"] = codigo, ["fecha_emision"] = FechaLarga(fecha, zona),
            };
            var cuerpo = VariablesPlantilla.Aplicar(b.Cuerpo, alEmitir);
            var url = await UrlVerificacionAsync(http, parametros, ct);
            byte[] pdf;
            if (word is not null)
            {
                // Word: consecutivo, fecha y bloque de firma en el documento; el servidor de documentos lo convierte a PDF.
                var lineas = (formulario && !b.RequiereFirma
                        ? new[] { $"Emitido electrónicamente el {FechaLarga(fecha, zona)} · código de verificación {codigoVerif}", $"Verifique en {url}" }
                        : new[] { firmante.NombreCompleto, firmante.Cargo, sup is null ? null : $"En suplencia de {sup.Nombre}" + (sup.Cargo is null ? "" : $", {sup.Cargo}"),
                            formulario ? "Documento con firma digital certificada" : $"Firmado electrónicamente el {FechaLarga(fecha, zona)}",
                            $"Código de verificación: {codigoVerif}", $"Verifique en {url}" })
                    .Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l!).ToList();
                var armado = formulario ? await ArmadoAsync(b, db, parametros, almacenamiento, reloj, alEmitir, ct) : DocumentoWord.Aplicar(word, alEmitir);
                var final = DocumentoWord.ConFirma(armado, lineas);
                pdf = await OficinaApi.PdfDesdeWordAsync(final, $"{visible} {b.Titulo}", oficina, ct);
                cuerpo = DocumentoWord.Texto(final);
                if (cuerpo.Length > 100000) cuerpo = cuerpo[..100000];
            }
            else
                pdf = GeneradorPdf.Generar(await DatosPdfAsync(b, await NombreTipoAsync(db, b.TipoDocumental, ct), visible,
                    formulario ? VariablesPlantilla.Aplicar(RedaccionFormulario.TextoPlano(b, await CamposDeAsync(b, db, ct)), alEmitir) : cuerpo, fecha, false,
                    [new FirmaEnPdf(firmante.NombreCompleto, sup is null ? firmante.Cargo : $"{firmante.Cargo}{(firmante.Cargo is null ? "" : " · ")}En suplencia de {sup.Nombre}", "Firma", fecha, codigoVerif)], url, parametros, ct, null, margenes) with { Remitente = remitente });
            // La hoja membretada de la plantilla va detrás del texto, antes de la firma digital.
            pdf = ConFondo(pdf, fondo);
            // Firma digital PAdES incrustada con el certificado de la organización (si está configurado).
            ResultadoPades? conPades = null;
            if (pades.Configurado)
            {
                conPades = pades.Firmar(pdf, $"Firmado por {firmante.NombreCompleto}{(sup is null ? "" : $" en suplencia de {sup.Nombre}")} · código de verificación {codigoVerif}",
                    await parametros.TextoAsync(ClavesParametro.LugarEmision, ct), url);
                pdf = conPades.Pdf;
            }
            var huella = Convert.ToHexStringLower(SHA256.HashData(pdf));

            ArchivoGuardado guardado;
            await using (var flujo = new MemoryStream(pdf, writable: false))
                guardado = await almacenamiento.GuardarAsync(flujo, b.NivelAcceso, ct);
            var unidad = await db.Unidades.Where(u => u.Id == firmante.UnidadId).Select(u => u.Nombre).FirstOrDefaultAsync(ct);
            var doc = new Documento
            {
                Codigo = codigo, NumeroOficial = numero, Titulo = b.Titulo, Asunto = b.Asunto, TipoDocumental = b.TipoDocumental, NivelAcceso = b.NivelAcceso, Soporte = "ELE",
                Remitente = await RemitentesDocumentoAsync(db, remitentesIds, ct), Destinatario = b.Destinatario,
                FechaDocumento = FechaLocal(fecha, zona), ExpedienteId = b.ExpedienteId, UnidadId = b.UnidadId ?? firmante.UnidadId, CreadoPor = b.AutorId,
                AreaProductoraId = prod.AreaId, ProcesoProductorId = prod.ProcesoId,
                // Las demás áreas de los remitentes acompañan a la principal (si el área no vino del expediente).
                AreasProductorasAdicionales = b.ExpedienteId is null && prod.AreaId == b.AreaProductoraId ? b.AreasProductorasAdicionales.Where(a => a != prod.AreaId).ToList() : [],
                Folio = b.ExpedienteId is { } expFolio ? await consecutivos.SiguienteFolioAsync(expFolio, ct) : null,
                RespondeAId = b.RespondeAId,
            };
            doc.Versiones.Add(new VersionDocumento
            {
                DocumentoId = doc.Id, Numero = 1, NombreArchivo = $"{visible}.pdf", TipoContenido = "application/pdf", Tamano = guardado.Cifrado.Tamano,
                HuellaSha256 = guardado.Cifrado.HuellaSha256, Proveedor = guardado.Proveedor, Ubicacion = guardado.Ubicacion, DekEnvuelta = guardado.Cifrado.DekEnvuelta,
                KekId = guardado.Cifrado.KekId, Comentario = "Emitido y firmado", CreadoPor = yo,
            });
            if (guardado.Cifrado.HuellaSha256 != huella) throw new InvalidOperationException("La huella del PDF cifrado no coincide con la generada.");
            var firma = firmas.Firmar(new SolicitudFirma(doc, 1, huella, firmante, "Firma", metodo!, http.Connection.RemoteIpAddress?.ToString()), codigoVerif, fecha);
            firma.CertificadoPades = conPades?.Sujeto;
            firma.HuellaCertificadoPades = conPades?.HuellaCertificado;
            db.Documentos.Add(doc);
            // Los datos del tipo documental llenados al redactar quedan como los del registro: en la ficha y para buscar.
            var (metadatos, _) = MetadatosApi.Normalizar(await MetadatosApi.CamposAsync(db, b.TipoDocumental, ct), RedaccionFormulario.Valores(b.Campos), estricto: false);
            foreach (var m in metadatos) { m.DocumentoId = doc.Id; db.ValoresMetadato.Add(m); }
            db.Firmas.Add(firma);
            // Cada remitente y su unidad quedan asociados al documento (lo ven aunque sea confidencial y lo pueden firmar).
            await AsociarRemitentesAsync(db, doc, remitentesIds, yo, reloj, ct);
            // Quien firma en suplencia no es remitente: conserva el acceso a lo que firmó.
            if (sup is not null)
                doc.Permisos.Add(new PermisoRecurso { DocumentoId = doc.Id, UsuarioId = yo, Nivel = NivelPermiso.Descargar, Motivo = $"Firmó en suplencia de {sup.Nombre}", OtorgadoPor = yo, CreadoEn = reloj.GetUtcNow() });
            b.Estado = EstadoBorrador.Emitido; b.DocumentoId = doc.Id; b.Cuerpo = cuerpo; b.Revision++;
            RedaccionRevision.Anotar(db, b, yo, TiposEventoBorrador.Emision, sup is null ? null : $"En suplencia de {sup.Nombre}.", reloj);
            // Las personas destinatarias quedan como destinos desde la emisión (se ven en el borrador aunque falte la firma).
            await RedaccionFormulario.SumarDestinatariosAsync(db, b, ct);
            // Va a las unidades de sus destinos (si no tiene, a la suya al guardar); con remitente y destinatario es correspondencia.
            doc.UnidadesDestino = RedaccionFormulario.Lista<DestinoEnvio>(b.Destinos).Select(x => x.UnidadId).Distinct().ToList();
            doc.EsCorrespondencia = !string.IsNullOrWhiteSpace(doc.Remitente) && !string.IsNullOrWhiteSpace(doc.Destinatario);
            try
            {
                await db.SaveChangesAsync(ct);
                if (tx is not null) await tx.CommitAsync(ct);
            }
            catch
            {
                log.LogError("El PDF emitido {Codigo} quedó en {Proveedor}:{Ubicacion} sin registro.", codigo, guardado.Proveedor, guardado.Ubicacion);
                throw;
            }
            return (doc.Id, codigo, numero, codigoVerif, huella);
        });
        var nombreDoc = numeroDoc ?? codigoDoc;
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.emision", Severidad: SeveridadEvento.Media,
            Descripcion: $"Emisión y firma de {nombreDoc} «{b.Titulo}»{(sup is null ? "" : $" en suplencia de {sup.Nombre}")} ({metodo}).", EntidadTipo: "Documento", EntidadId: docId.ToString(),
            Detalle: new { codigo = codigoDoc, numero = numeroDoc, verificacion, sha256 = huellaPdf, metodo, borrador = id, enSuplenciaDe = sup?.Id }), ct);
        // Acta de reunión asistida: queda archivada con la grabación y la transcripción como anexos, y se avisa a los participantes.
        await ActasReunionApi.AlEmitirAsync(id, docId, nombreDoc, yo, http.RequestServices, ct);
        // El titular se entera de lo que se firmó en su nombre.
        if (sup is not null)
            await avisos.AUsuariosAsync([sup.Id], new Aviso("documento.firma_suplencia", $"Firmado en su suplencia: {nombreDoc}",
                $"{firmante.NombreCompleto} firmó «{b.Titulo}» en su suplencia.", $"/documentos/{docId}"), yo, ct);
        // Respuesta vinculada: se atiende lo que el documento original tenía abierto para quien la redactó o la emitió.
        var atendidas = 0;
        if (b.RespondeAId is { } respondeA)
        {
            var personas = new List<Solicitante> { await acceso.SolicitanteAsync(yo, ct) };
            if (b.AutorId != yo) personas.Add(await acceso.SolicitanteAsync(b.AutorId, ct));
            atendidas = await RecepcionDistribucion.AtenderConRespuestaAsync(db, bitacora, avisos, personas, respondeA, docId, nombreDoc, reloj.GetUtcNow(), ct);
        }
        // Los demás remitentes lo firman digitalmente después de la emisión.
        var otros = remitentesIds.Where(r => r != yo && r != sup?.Id).ToList();
        // Con firma en orden, a los siguientes se les avisa cuando les toca (al completarse cada firma digital).
        if (formulario && b.RequiereFirma && otros.Count > 0 && !b.FirmaEnOrden)
            await avisos.AUsuariosAsync(otros, new Aviso("borrador.firma", $"Pendiente de su firma digital: {nombreDoc}", $"«{b.Titulo}» ya se emitió y espera su firma digital como remitente.", $"/redactar/{id}"), yo, ct);
        // Quien lo emitió también firma digitalmente: si lo deja para después, el pendiente queda en sus avisos.
        if (formulario && b.RequiereFirma)
            await avisos.AGrupoAsync([yo], new Aviso("borrador.firma", $"Falta su firma digital: {nombreDoc}", $"«{b.Titulo}» quedó emitido; fírmelo digitalmente para que salga a sus destinos.", $"/redactar/{id}"), null, ct);
        if (b.AutorId != yo)
        {
            // Si quien firma lo corrigió antes de emitirlo, el autor se entera de qué cambió.
            var corregido = RedaccionRevision.Resumen(await RedaccionRevision.CorreccionAsync(db, b, yo, ct));
            await avisos.AUsuariosAsync([b.AutorId], new Aviso("documento.emitido", $"Emitido: {nombreDoc} «{b.Titulo}»",
                corregido.Length == 0 ? "El documento que redactó fue firmado y emitido." : $"Quien firma lo corrigió antes de emitirlo ({corregido}). El detalle está en el historial de revisión.",
                corregido.Length == 0 ? $"/documentos/{docId}" : $"/redactar/{id}"), yo, ct);
        }
        // Sin firma digital: sale de una vez a sus destinos (y a las personas destinatarias). Con firma digital, sale cuando se firme.
        IReadOnlyList<ResultadoEnvio>? envio = null;
        if (!(formulario && b.RequiereFirma)) envio = (await RedaccionFormulario.DespacharAsync(id, yo, http.RequestServices, ct)).Resultados;
        return Results.Ok(new { documentoId = docId, codigo = codigoDoc, numeroOficial = numeroDoc, codigoVerificacion = verificacion, pades = pades.Configurado,
            requiereFirmaDigital = formulario && b.RequiereFirma, version = 1, envio, atendidas });
    }

    /// <summary>«Nombre (Unidad); Nombre (Unidad)» de los remitentes, para el registro del documento.</summary>
    private static async Task<string> RemitentesDocumentoAsync(SgdiDbContext db, IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var datos = await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.NombreCompleto, Unidad = u.Unidad != null ? u.Unidad.Nombre : null }).ToListAsync(ct);
        var texto = string.Join("; ", ids.Select(id => datos.FirstOrDefault(d => d.Id == id)).Where(d => d is not null)
            .Select(d => d!.Unidad is null ? d.NombreCompleto : $"{d.NombreCompleto} ({d.Unidad})"));
        return texto.Length > 500 ? texto[..500] : texto;
    }

    /// <summary>Acceso explícito al documento para cada remitente y para su unidad: quedan asociados desde la emisión.</summary>
    private static async Task AsociarRemitentesAsync(SgdiDbContext db, Documento doc, IReadOnlyList<Guid> remitentes, Guid yo, TimeProvider reloj, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var unidades = await db.Usuarios.Where(u => remitentes.Contains(u.Id) && u.UnidadId != null).Select(u => u.UnidadId!.Value).Distinct().ToListAsync(ct);
        foreach (var u in unidades.Where(u => u != doc.UnidadId))
            doc.Permisos.Add(new PermisoRecurso { DocumentoId = doc.Id, UnidadId = u, Nivel = NivelPermiso.Descargar, Motivo = "Unidad remitente", OtorgadoPor = yo, CreadoEn = ahora });
        foreach (var r in remitentes.Where(r => r != yo))
            doc.Permisos.Add(new PermisoRecurso { DocumentoId = doc.Id, UsuarioId = r, Nivel = NivelPermiso.Descargar, Motivo = "Remitente", OtorgadoPor = yo, CreadoEn = ahora });
    }

    /// <summary>Envía (o reintenta enviar) el documento emitido a los destinos del borrador.</summary>
    private static async Task<IResult> Despachar(Guid id, HttpContext http, SgdiDbContext db, ServicioPermisos permisos, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var b = await db.Borradores.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (b is null || b.CuerpoHtml is null || (b.AutorId != yo && !RedaccionFormulario.RemitentesDe(b).Contains(yo)
            && EnSuplencia(b, yo, await Suplencias.ConFirmaAsync(db, permisos, yo, reloj.GetUtcNow(), ct)) is null)) return Respuestas.NoEncontrado("El borrador");
        var (resultados, error) = await RedaccionFormulario.DespacharAsync(id, yo, http.RequestServices, ct);
        return error is not null ? Respuestas.Error(error, 409) : Results.Ok(resultados);
    }
}
