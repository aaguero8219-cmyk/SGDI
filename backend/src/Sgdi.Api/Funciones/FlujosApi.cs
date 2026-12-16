using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudFlujo([Required, MaxLength(40), RegularExpression("^[A-Za-z0-9][A-Za-z0-9_-]*$")] string Codigo, [Required, MaxLength(200)] string Nombre,
    [MaxLength(1000)] string? Descripcion, bool Activo, [MaxLength(60)] string? TipoDocumental, [MaxLength(60)] string? Serie, [Required] IReadOnlyList<PasoFlujo> Pasos);
public sealed record SolicitudIniciarFlujo(Guid DefinicionId);
public sealed record SolicitudAtenderTarea(bool Aprobar, [MaxLength(2000)] string? Comentario);

/// <summary>
/// Flujos de trabajo configurables: se diseñan en la pantalla visual (pasos de revisión, aprobación o visto bueno, a quién
/// le toca cada uno, su plazo y adónde vuelve si se rechaza) y se aplican a documentos. Cada paso crea una tarea con aviso;
/// aprobarla avanza al siguiente y rechazarla (con comentario) termina el flujo o lo devuelve a un paso anterior.
/// </summary>
public static class FlujosApi
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var d = app.MapGroup("/api/flujos").WithTags("Flujos de trabajo");
        d.MapGet("/definiciones", Definiciones).RequierePermiso(Permisos.DocumentosVer);
        d.MapGet("/opciones", Opciones).RequierePermiso(Permisos.FlujosGestionar);
        d.MapPost("/definiciones", Crear).RequierePermiso(Permisos.FlujosGestionar);
        d.MapPut("/definiciones/{id:guid}", Editar).RequierePermiso(Permisos.FlujosGestionar);
        d.MapGet("/tareas", MisTareas).RequierePermiso(Permisos.DocumentosVer);
        d.MapPost("/tareas/{id:guid}/atender", Atender).RequierePermiso(Permisos.DocumentosVer);
        d.MapPost("/instancias/{id:guid}/cancelar", Cancelar).RequierePermiso(Permisos.DocumentosVer);
        app.MapGet("/api/documentos/{id:guid}/flujos", DeDocumento).WithTags("Flujos de trabajo").RequierePermiso(Permisos.DocumentosVer);
        app.MapPost("/api/documentos/{id:guid}/flujos", Iniciar).WithTags("Flujos de trabajo").RequierePermiso(Permisos.DocumentosCrear);
    }

    internal static List<PasoFlujo> Leer(string json) => JsonSerializer.Deserialize<List<PasoFlujo>>(json, Json) ?? [];

    // ───────────── Diseño ─────────────

    private static object Dto(FlujoDefinicion f) => new { f.Id, f.Codigo, f.Nombre, f.Descripcion, f.Activo, f.TipoDocumental, f.Serie, f.Version, pasos = Leer(f.Pasos), f.ModificadoEn };

    private static async Task<IResult> Definiciones(SgdiDbContext db, CancellationToken ct, Guid? documentoId = null)
    {
        var l = await db.FlujosDefiniciones.AsNoTracking().OrderBy(f => f.Nombre).ToListAsync(ct);
        if (documentoId is { } did)
        {
            var doc = await db.Documentos.AsNoTracking().Include(x => x.Expediente).FirstOrDefaultAsync(x => x.Id == did, ct);
            var serie = doc?.Serie ?? doc?.Expediente?.Serie;
            l = l.Where(f => f.Activo && (f.TipoDocumental is null || f.TipoDocumental == doc?.TipoDocumental) && (f.Serie is null || f.Serie == serie)).ToList();
        }
        return Results.Ok(l.Select(Dto));
    }

    /// <summary>Personas, roles y unidades para asignar los pasos en el diseñador.</summary>
    private static async Task<IResult> Opciones(SgdiDbContext db, CancellationToken ct) => Results.Ok(new
    {
        usuarios = await db.Usuarios.AsNoTracking().Where(u => u.Activo && u.HashContrasena != null || u.Activo && u.Roles.Any()).OrderBy(u => u.NombreCompleto)
            .Select(u => new { u.Id, nombre = u.NombreCompleto, u.Cargo }).Take(1000).ToListAsync(ct),
        roles = await db.Roles.AsNoTracking().Where(r => r.Activo).OrderBy(r => r.Nombre).Select(r => new { r.Id, r.Nombre }).ToListAsync(ct),
        unidades = await db.Unidades.AsNoTracking().Where(u => u.Activa).OrderBy(u => u.Nombre).Select(u => new { u.Id, u.Nombre }).ToListAsync(ct),
    });

    private static async Task<IResult?> ValidarAsync(SolicitudFlujo s, Guid? id, SgdiDbContext db, CancellationToken ct)
    {
        if (await db.FlujosDefiniciones.AnyAsync(f => f.Codigo == s.Codigo.Trim() && f.Id != id, ct)) return Respuestas.Validacion("codigo", "Ya hay un flujo con ese código.");
        if (s.Pasos.Count is 0 or > 20) return Respuestas.Validacion("pasos", "Un flujo tiene entre 1 y 20 pasos.");
        var ids = new HashSet<string>();
        for (var i = 0; i < s.Pasos.Count; i++)
        {
            var p = s.Pasos[i];
            var donde = $"Paso {i + 1}";
            if (string.IsNullOrWhiteSpace(p.Id) || p.Id.Length > 40 || !ids.Add(p.Id)) return Respuestas.Validacion("pasos", $"{donde}: identificador vacío o repetido.");
            if (string.IsNullOrWhiteSpace(p.Nombre) || p.Nombre.Length > 120) return Respuestas.Validacion("pasos", $"{donde}: póngale un nombre (máximo 120).");
            if (p.PlazoDias is < 0 or > 365) return Respuestas.Validacion("pasos", $"{donde}: el plazo va de 0 a 365 días.");
            var valido = p.Asignacion switch
            {
                AsignacionPaso.Usuario => Guid.TryParse(p.Valor, out var u) && await db.Usuarios.AnyAsync(x => x.Id == u && x.Activo, ct),
                AsignacionPaso.Rol => Guid.TryParse(p.Valor, out var r) && await db.Roles.AnyAsync(x => x.Id == r && x.Activo, ct),
                AsignacionPaso.Unidad => Guid.TryParse(p.Valor, out var un) && await db.Unidades.AnyAsync(x => x.Id == un && x.Activa, ct),
                _ => true,
            };
            if (!valido) return Respuestas.Validacion("pasos", $"{donde} («{p.Nombre}»): elija a quién se asigna.");
        }
        for (var i = 0; i < s.Pasos.Count; i++)
        {
            var destino = s.Pasos[i].AlRechazar;
            if (destino != "fin" && s.Pasos.Take(i).All(x => x.Id != destino))
                return Respuestas.Validacion("pasos", $"Paso {i + 1} («{s.Pasos[i].Nombre}»): al rechazar solo puede terminar o volver a un paso anterior.");
        }
        if (s.TipoDocumental is { } t && !await db.Catalogos.AnyAsync(c => c.Catalogo == "tipo_documental" && c.Codigo == t, ct)) return Respuestas.Validacion("tipoDocumental", "Tipo no válido.");
        if (s.Serie is { } se && !await db.Clasificacion.AnyAsync(n => n.Codigo == se, ct)) return Respuestas.Validacion("serie", "Serie no válida.");
        return null;
    }

    private static void Aplicar(FlujoDefinicion f, SolicitudFlujo s)
    {
        f.Codigo = s.Codigo.Trim(); f.Nombre = s.Nombre.Trim(); f.Descripcion = string.IsNullOrWhiteSpace(s.Descripcion) ? null : s.Descripcion.Trim(); f.Activo = s.Activo;
        f.TipoDocumental = string.IsNullOrWhiteSpace(s.TipoDocumental) ? null : s.TipoDocumental; f.Serie = string.IsNullOrWhiteSpace(s.Serie) ? null : s.Serie;
        f.Pasos = JsonSerializer.Serialize(s.Pasos.Select(p => p with { Nombre = p.Nombre.Trim(), Valor = p.Asignacion is AsignacionPaso.ResponsableExpediente or AsignacionPaso.Iniciador ? null : p.Valor }), Json);
    }

    private static async Task<IResult> Crear(SolicitudFlujo s, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (await ValidarAsync(s, null, db, ct) is { } e) return e;
        var f = new FlujoDefinicion { Codigo = "", Nombre = "", Pasos = "[]" };
        Aplicar(f, s);
        db.FlujosDefiniciones.Add(f);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "flujo.alta", Descripcion: $"Flujo {f.Codigo} «{f.Nombre}» con {s.Pasos.Count} paso(s).",
            EntidadTipo: "FlujoDefinicion", EntidadId: f.Id.ToString()), ct);
        return Results.Created($"/api/flujos/definiciones/{f.Id}", Dto(f));
    }

    private static async Task<IResult> Editar(Guid id, SolicitudFlujo s, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var f = await db.FlujosDefiniciones.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (f is null) return Respuestas.NoEncontrado("El flujo");
        if (await ValidarAsync(s, id, db, ct) is { } e) return e;
        var antes = f.Pasos;
        Aplicar(f, s);
        if (f.Pasos != antes) f.Version++;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "flujo.edicion", Descripcion: $"Flujo {f.Codigo} (versión {f.Version}).",
            EntidadTipo: "FlujoDefinicion", EntidadId: f.Id.ToString()), ct);
        return Results.Ok(Dto(f));
    }

    // ───────────── Ejecución ─────────────

    /// <summary>Crea la tarea de un paso con su asignación y avisa a quienes la pueden atender.</summary>
    private static async Task TareaAsync(FlujoInstancia inst, PasoFlujo p, Documento doc, SgdiDbContext db, ServicioNotificaciones avisos, DateTimeOffset ahora, CancellationToken ct)
    {
        var t = new FlujoTarea { InstanciaId = inst.Id, PasoId = p.Id, PasoNombre = p.Nombre, Tipo = p.Tipo, CreadaEn = ahora, Vence = p.PlazoDias > 0 ? ahora.AddDays(p.PlazoDias) : null };
        switch (p.Asignacion)
        {
            case AsignacionPaso.Usuario: t.UsuarioId = Guid.Parse(p.Valor!); break;
            case AsignacionPaso.Rol: t.RolId = Guid.Parse(p.Valor!); break;
            case AsignacionPaso.Unidad: t.UnidadId = Guid.Parse(p.Valor!); break;
            case AsignacionPaso.ResponsableExpediente:
                t.UsuarioId = doc.ExpedienteId is { } eid ? await db.Expedientes.Where(e => e.Id == eid).Select(e => e.ResponsableId).FirstOrDefaultAsync(ct) ?? inst.IniciadoPor : inst.IniciadoPor;
                break;
            default: t.UsuarioId = inst.IniciadoPor; break;
        }
        db.FlujosTareas.Add(t);
        inst.PasoActual = p.Id;
        var aviso = new Aviso("flujo.tarea", $"{Nombre(p.Tipo)}: {doc.Codigo}", $"{inst.Nombre} · {p.Nombre}" + (t.Vence is { } v ? $" · vence {v:dd/MM/yyyy}" : ""), "/tareas");
        // A una persona: también a su suplente. A una unidad: a sus integrantes y a quien suple su jefatura. A un rol: solo al rol.
        if (t.UsuarioId is { } u) await avisos.AUsuariosAsync([u], aviso, null, ct);
        else if (t.RolId is { } r) await avisos.AGrupoAsync(await db.Usuarios.Where(x => x.Activo && x.Roles.Any(y => y.RolId == r)).Select(x => x.Id).ToListAsync(ct), aviso, null, ct);
        else await avisos.ADestinoAsync(t.UnidadId!.Value, null, aviso, null, ct);
    }

    private static string Nombre(TipoPaso t) => t switch { TipoPaso.Revisar => "Revisar", TipoPaso.Aprobar => "Aprobar", _ => "Visto bueno" };

    private static async Task<IResult> Iniciar(Guid id, SolicitudIniciarFlujo s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioNotificaciones avisos,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var nivel = await acceso.NivelDocumentoAsync(sol, id, ct);
        if (nivel == NivelPermiso.Ninguno) return await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct);
        if (nivel < NivelPermiso.Editar) return await Documentos.NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Editar, ct);
        var doc = await db.Documentos.Include(x => x.Expediente).FirstAsync(x => x.Id == id, ct);
        if (doc.Estado != EstadoDocumento.Registrado) return Respuestas.Error("El documento no está vigente.", 409);
        var def = await db.FlujosDefiniciones.AsNoTracking().FirstOrDefaultAsync(f => f.Id == s.DefinicionId && f.Activo, ct);
        if (def is null) return Respuestas.Validacion("definicionId", "El flujo no existe o está inactivo.");
        var serie = doc.Serie ?? doc.Expediente?.Serie;
        if ((def.TipoDocumental is not null && def.TipoDocumental != doc.TipoDocumental) || (def.Serie is not null && def.Serie != serie))
            return Respuestas.Validacion("definicionId", "Ese flujo no aplica a este tipo de documento o serie.");
        if (await db.FlujosInstancias.AnyAsync(i => i.DocumentoId == id && i.Estado == EstadoInstancia.EnCurso, ct)) return Respuestas.Error("El documento ya tiene un flujo en curso.", 409);
        var ahora = reloj.GetUtcNow();
        var pasos = Leer(def.Pasos);
        var inst = new FlujoInstancia { DefinicionId = def.Id, DefinicionVersion = def.Version, Nombre = def.Nombre, Pasos = def.Pasos, DocumentoId = id, IniciadoPor = sol.UsuarioId, IniciadoEn = ahora };
        db.FlujosInstancias.Add(inst);
        await TareaAsync(inst, pasos[0], doc, db, avisos, ahora, ct);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "flujo.inicio", Descripcion: $"Inicio del flujo «{def.Nombre}» sobre {doc.Codigo}.",
            EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
        return Results.Created($"/api/documentos/{id}/flujos", new { inst.Id });
    }

    /// <summary>
    /// Tareas pendientes de la persona: las suyas, las de su rol y las de su unidad. Con suplencia, también las personales del
    /// titular y, si suple la jefatura, las de la unidad del titular (las de un rol no se delegan: son del rol, no de la persona).
    /// </summary>
    internal static IQueryable<FlujoTarea> MiasQuery(SgdiDbContext db, Solicitante s)
    {
        var sup = s.Suplidos;
        var haySup = sup.Length > 0;
        var unidSup = s.UnidadesSuplidas;
        var hayUnidSup = unidSup.Length > 0;
        return db.FlujosTareas.Where(t => t.Estado == EstadoTarea.Pendiente
            && (t.UsuarioId == s.UsuarioId || (t.RolId != null && s.Roles.Contains(t.RolId.Value)) || (t.UnidadId != null && t.UnidadId == s.UnidadId)
                || (haySup && t.UsuarioId != null && sup.Contains(t.UsuarioId.Value))
                || (hayUnidSup && t.UnidadId != null && unidSup.Contains(t.UnidadId.Value))));
    }

    /// <summary>Titular al que la persona suple en esta tarea (nulo si la tarea es suya).</summary>
    private static string? SuplidoEn(FlujoTarea t, Solicitante s)
        => t.UsuarioId == s.UsuarioId || (t.RolId != null && s.Roles.Contains(t.RolId.Value)) || (t.UnidadId != null && t.UnidadId == s.UnidadId) ? null
            : s.TitularSuplido(t.UsuarioId, t.UnidadId ?? Guid.Empty);

    private static async Task<IResult> MisTareas(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var l = await MiasQuery(db, sol).AsNoTracking().OrderBy(t => t.Vence == null).ThenBy(t => t.Vence).ThenBy(t => t.CreadaEn)
            .Select(t => new
            {
                Tarea = t, flujo = t.Instancia!.Nombre,
                documento = db.Documentos.Where(d => d.Id == t.Instancia.DocumentoId).Select(d => new { d.Id, d.Codigo, d.Titulo }).FirstOrDefault(),
                iniciadoPor = db.Usuarios.Where(u => u.Id == t.Instancia.IniciadoPor).Select(u => u.NombreCompleto).FirstOrDefault(),
            }).Take(300).ToListAsync(ct);
        return Results.Ok(l.Select(x =>
        {
            var t = x.Tarea;
            var suplencia = SuplidoEn(t, sol);
            return new
            {
                t.Id, t.PasoNombre, t.Tipo, t.CreadaEn, t.Vence, x.flujo, t.InstanciaId, x.documento, x.iniciadoPor, suplencia,
                asignada = suplencia is not null ? $"En suplencia de {suplencia}" : t.UsuarioId != null ? "A usted" : t.RolId != null ? "A su rol" : "A su unidad",
            };
        }));
    }

    private static async Task<IResult> Atender(Guid id, SolicitudAtenderTarea s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioNotificaciones avisos,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var t = await MiasQuery(db, sol).Include(x => x.Instancia).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return Respuestas.NoEncontrado("La tarea (o no le corresponde)");
        if (!s.Aprobar && string.IsNullOrWhiteSpace(s.Comentario)) return Respuestas.Validacion("comentario", "Explique por qué se rechaza.");
        var ahora = reloj.GetUtcNow();
        var inst = t.Instancia!;
        var doc = await db.Documentos.FirstAsync(d => d.Id == inst.DocumentoId, ct);
        var enSuplencia = SuplidoEn(t, sol) is { } titular ? $" (en suplencia de {titular})" : "";
        t.Estado = s.Aprobar ? EstadoTarea.Aprobada : EstadoTarea.Rechazada; t.AtendidaPor = sol.UsuarioId; t.AtendidaEn = ahora; t.Comentario = s.Comentario?.Trim();
        var pasos = Leer(inst.Pasos);
        var i = pasos.FindIndex(p => p.Id == t.PasoId);
        string resultado;
        if (s.Aprobar && i + 1 < pasos.Count) { await TareaAsync(inst, pasos[i + 1], doc, db, avisos, ahora, ct); resultado = $"pasa a «{pasos[i + 1].Nombre}»"; }
        else if (s.Aprobar) { inst.Estado = EstadoInstancia.Aprobado; inst.TerminadoEn = ahora; inst.PasoActual = null; resultado = "flujo aprobado"; }
        else if (pasos[i].AlRechazar == "fin") { inst.Estado = EstadoInstancia.Rechazado; inst.TerminadoEn = ahora; inst.PasoActual = null; resultado = "flujo rechazado"; }
        else { var destino = pasos.First(p => p.Id == pasos[i].AlRechazar); await TareaAsync(inst, destino, doc, db, avisos, ahora, ct); resultado = $"vuelve a «{destino.Nombre}»"; }
        await db.SaveChangesAsync(ct);
        if (inst.Estado != EstadoInstancia.EnCurso)
            await avisos.AUsuariosAsync([inst.IniciadoPor], new Aviso("flujo.fin", $"{inst.Nombre}: {(inst.Estado == EstadoInstancia.Aprobado ? "aprobado" : "rechazado")}",
                $"{doc.Codigo}" + (t.Comentario is null ? "" : $" · {t.Comentario}"), $"/documentos/{doc.Id}"), sol.UsuarioId, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, s.Aprobar ? "flujo.aprobacion" : "flujo.rechazo",
            Descripcion: $"{Nombre(t.Tipo)} «{t.PasoNombre}» de {doc.Codigo}{enSuplencia}: {(s.Aprobar ? "aprobado" : "rechazado")}; {resultado}." + (t.Comentario is null ? "" : $" {t.Comentario}"),
            EntidadTipo: "Documento", EntidadId: doc.Id.ToString()), ct);
        return Results.Ok(new { estado = inst.Estado, resultado });
    }

    private static async Task<IResult> Cancelar(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var inst = await db.FlujosInstancias.Include(i => i.Tareas).FirstOrDefaultAsync(i => i.Id == id, ct);
        if (inst is null) return Respuestas.NoEncontrado("El flujo");
        if (inst.IniciadoPor != sol.UsuarioId && !sol.Permisos.Contains(Permisos.FlujosGestionar)) return Respuestas.Error("Solo quien lo inició (o quien gestiona los flujos) lo cancela.", 403);
        if (inst.Estado != EstadoInstancia.EnCurso) return Respuestas.Error("El flujo ya terminó.", 409);
        inst.Estado = EstadoInstancia.Cancelado; inst.TerminadoEn = reloj.GetUtcNow(); inst.PasoActual = null;
        foreach (var t in inst.Tareas.Where(t => t.Estado == EstadoTarea.Pendiente)) t.Estado = EstadoTarea.Cancelada;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "flujo.cancelacion", Descripcion: $"Cancelación del flujo «{inst.Nombre}».",
            EntidadTipo: "Documento", EntidadId: inst.DocumentoId.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeDocumento(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        if (!await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).AnyAsync(d => d.Id == id, ct)) return await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct);
        var l = await db.FlujosInstancias.AsNoTracking().Include(i => i.Tareas).Where(i => i.DocumentoId == id).OrderByDescending(i => i.IniciadoEn).ToListAsync(ct);
        var personas = l.SelectMany(i => i.Tareas.Select(t => t.AtendidaPor).Append(i.IniciadoPor).Concat(i.Tareas.Select(t => t.UsuarioId))).OfType<Guid>().Distinct().ToList();
        var nombres = await db.Usuarios.AsNoTracking().Where(u => personas.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
        var roles = await db.Roles.AsNoTracking().ToDictionaryAsync(r => r.Id, r => r.Nombre, ct);
        var unidades = await db.Unidades.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
        var mias = await MiasQuery(db, sol).Select(t => t.Id).ToListAsync(ct);
        return Results.Ok(l.Select(i => new
        {
            i.Id, i.Nombre, i.Estado, i.PasoActual, i.IniciadoEn, i.TerminadoEn, iniciadoPor = nombres.GetValueOrDefault(i.IniciadoPor), puedoCancelar = i.IniciadoPor == sol.UsuarioId,
            pasos = Leer(i.Pasos).Select(p => new { p.Id, p.Nombre, p.Tipo }),
            tareas = i.Tareas.OrderBy(t => t.CreadaEn).Select(t => new
            {
                t.Id, t.PasoId, t.PasoNombre, t.Tipo, t.Estado, t.CreadaEn, t.Vence, t.AtendidaEn, t.Comentario, mia = mias.Contains(t.Id),
                asignada = t.UsuarioId is { } u ? nombres.GetValueOrDefault(u) : t.RolId is { } r ? $"Rol {roles.GetValueOrDefault(r)}" : $"Unidad {unidades.GetValueOrDefault(t.UnidadId ?? Guid.Empty)}",
                atendidaPor = t.AtendidaPor is { } a ? nombres.GetValueOrDefault(a) : null,
            }),
        }));
    }
}
