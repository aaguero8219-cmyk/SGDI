using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Produccion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones.AltaInstitucion;

public sealed record DatosInstitucion([Required, MaxLength(120)] string Nombre, [MaxLength(20)] string? Siglas, [MaxLength(9)] string? ColorPrimario,
    [MaxLength(9)] string? ColorSecundario);
public sealed record UsuarioAlta([Required, MaxLength(150)] string NombreCompleto, [Required, MaxLength(150)] string Correo, [MaxLength(60)] string? NombreUsuario,
    [MaxLength(120)] string? Cargo, string? Unidad, IReadOnlyList<string>? Roles);
public sealed record SolicitudAlta(DatosInstitucion Institucion, string Sector, IReadOnlyList<UnidadSector> Unidades, IReadOnlyList<SerieSector> Cuadro,
    IReadOnlyList<TipoSector>? Tipos, IReadOnlyList<string>? Plantillas, IReadOnlyList<UsuarioAlta>? Usuarios, bool ReemplazarEjemplo);
public sealed record UsuarioCreadoAlta(string NombreCompleto, string NombreUsuario, string Correo, string ContrasenaTemporal);
public sealed record ResultadoAlta(int Unidades, int Series, int Tipos, int Plantillas, IReadOnlyList<UsuarioCreadoAlta> Usuarios, IReadOnlyList<string> Avisos);
public sealed record SectorResumen(string Codigo, string Nombre, string Descripcion, string Icono, int Unidades, int Series, int Plantillas);
public sealed record RolAlta(string Codigo, string Nombre, string? Descripcion, string? Categoria);
public sealed record EstadoAlta(string? Completada, bool InstalacionNueva, string Empresa, int Documentos, int Expedientes, int Usuarios,
    IReadOnlyList<SectorResumen> Sectores, IReadOnlyList<RolAlta> Roles);

/// <summary>
/// Asistente de alta de una institución nueva: en un solo paso deja lista la identidad (nombre y colores), la estructura
/// orgánica con sus nodos productores, el cuadro de clasificación con plazos de retención, los tipos documentales, las
/// plantillas de redacción y las cuentas iniciales con sus roles. Parte de una plantilla por sector que se puede editar.
/// En una instalación nueva (sin documentos ni expedientes) puede reemplazar la configuración de ejemplo.
/// </summary>
public static partial class AltaInstitucionApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/alta").WithTags("Alta de la institución").RequierePermiso(Permisos.ParametrosGestionar);
        g.MapGet("/", Estado);
        g.MapGet("/sectores/{codigo}", (string codigo) => PlantillasSector.Buscar(codigo) is { } s ? Results.Ok(s) : Respuestas.NoEncontrado("El sector"));
        g.MapPost("/", Aplicar).RequierePermiso(Permisos.EstructuraGestionar).RequierePermiso(Permisos.UsuariosGestionar);
    }

    internal static async Task<IResult> Estado(SgdiDbContext db, IServicioParametros parametros, CancellationToken ct)
    {
        var docs = await db.Documentos.CountAsync(ct);
        var exps = await db.Expedientes.CountAsync(ct);
        var roles = await db.Roles.AsNoTracking().Where(r => r.Activo && r.Codigo != RolesSistema.AccesoEmergencia)
            .OrderBy(r => r.Categoria).ThenBy(r => r.Nombre).Select(r => new RolAlta(r.Codigo, r.Nombre, r.Descripcion, r.Categoria)).ToListAsync(ct);
        return Results.Ok(new EstadoAlta(
            await parametros.TextoAsync(ClavesParametro.AltaCompletada, ct) is { Length: > 0 } c ? c : null,
            docs == 0 && exps == 0, await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa", docs, exps, await db.Usuarios.CountAsync(ct),
            PlantillasSector.Todos.Select(s => new SectorResumen(s.Codigo, s.Nombre, s.Descripcion, s.Icono, s.Unidades.Count, s.Cuadro.Count(x => x.Tipo != "Seccion"), s.Plantillas.Count)).ToList(),
            roles));
    }

    [GeneratedRegex(@"^[A-Z0-9][A-Z0-9._-]{0,29}$")] private static partial Regex CodigoValido();
    [GeneratedRegex(@"^#[0-9a-fA-F]{6}$")] private static partial Regex ColorValido();
    [GeneratedRegex(@"^[a-z0-9._-]{3,60}$")] private static partial Regex UsuarioValido();

    internal static async Task<IResult> Aplicar(SolicitudAlta s, HttpContext http, SgdiDbContext db, IServicioParametros parametros, ServicioContrasenas contrasenas,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        // ── Validación de todo antes de tocar nada ──
        if (string.IsNullOrWhiteSpace(s.Institucion?.Nombre)) return Respuestas.Validacion("institucion", "Indique el nombre de la institución.");
        foreach (var c in new[] { s.Institucion.ColorPrimario, s.Institucion.ColorSecundario })
            if (!string.IsNullOrWhiteSpace(c) && !ColorValido().IsMatch(c)) return Respuestas.Validacion("institucion", $"El color «{c}» no es válido (use #RRGGBB).");
        if (s.Unidades is not { Count: > 0 }) return Respuestas.Validacion("unidades", "La estructura necesita al menos una unidad.");
        var unidades = s.Unidades.Select(u => u with { Codigo = u.Codigo.Trim().ToUpperInvariant(), Nombre = u.Nombre.Trim(), Padre = string.IsNullOrWhiteSpace(u.Padre) ? null : u.Padre.Trim().ToUpperInvariant() }).ToList();
        foreach (var u in unidades)
        {
            if (!CodigoValido().IsMatch(u.Codigo)) return Respuestas.Validacion("unidades", $"El código de unidad «{u.Codigo}» no es válido (letras, números, punto o guion; máximo 30).");
            if (u.Nombre.Length is 0 or > 150) return Respuestas.Validacion("unidades", $"La unidad {u.Codigo} necesita un nombre (máximo 150 caracteres).");
        }
        if (unidades.GroupBy(u => u.Codigo).FirstOrDefault(x => x.Count() > 1) is { } dupU) return Respuestas.Validacion("unidades", $"La unidad {dupU.Key} está repetida.");
        var codigosU = unidades.Select(u => u.Codigo).ToHashSet();
        if (unidades.FirstOrDefault(u => u.Padre is not null && !codigosU.Contains(u.Padre)) is { } huerfana)
            return Respuestas.Validacion("unidades", $"La unidad {huerfana.Codigo} depende de {huerfana.Padre}, que no está en la estructura.");
        if (TieneCiclo(unidades.ToDictionary(u => u.Codigo, u => u.Padre))) return Respuestas.Validacion("unidades", "La estructura tiene un ciclo: una unidad no puede depender de sí misma.");

        var cuadro = (s.Cuadro ?? []).Select(n => n with { Codigo = n.Codigo.Trim().ToUpperInvariant(), Nombre = n.Nombre.Trim(), Padre = string.IsNullOrWhiteSpace(n.Padre) ? null : n.Padre.Trim().ToUpperInvariant(),
            Unidad = string.IsNullOrWhiteSpace(n.Unidad) ? null : n.Unidad.Trim().ToUpperInvariant() }).ToList();
        if (cuadro.Count == 0) return Respuestas.Validacion("cuadro", "El cuadro de clasificación necesita al menos una sección con una serie.");
        var codigosC = cuadro.Select(n => n.Codigo).ToHashSet();
        if (cuadro.GroupBy(n => n.Codigo).FirstOrDefault(x => x.Count() > 1) is { } dupC) return Respuestas.Validacion("cuadro", $"El código {dupC.Key} está repetido en el cuadro.");
        var niveles = new HashSet<string> { NivelesAcceso.Publico, NivelesAcceso.Interno, NivelesAcceso.Confidencial, NivelesAcceso.Restringido };
        foreach (var n in cuadro)
        {
            if (!CodigoValido().IsMatch(n.Codigo)) return Respuestas.Validacion("cuadro", $"El código «{n.Codigo}» no es válido.");
            if (n.Nombre.Length is 0 or > 200) return Respuestas.Validacion("cuadro", $"{n.Codigo} necesita un nombre (máximo 200 caracteres).");
            if (!Enum.TryParse<TipoNodoClasificacion>(n.Tipo, out var tipo)) return Respuestas.Validacion("cuadro", $"{n.Codigo}: tipo «{n.Tipo}» no válido.");
            if (!Enum.TryParse<DisposicionFinal>(n.Disposicion, out _)) return Respuestas.Validacion("cuadro", $"{n.Codigo}: disposición «{n.Disposicion}» no válida.");
            if (!niveles.Contains(n.Nivel)) return Respuestas.Validacion("cuadro", $"{n.Codigo}: nivel de acceso «{n.Nivel}» no válido.");
            if (n.Gestion is < 0 or > 100 || n.Central is < 0 or > 100) return Respuestas.Validacion("cuadro", $"{n.Codigo}: los plazos van de 0 a 100 años.");
            if (tipo == TipoNodoClasificacion.Seccion && n.Padre is not null && cuadro.First(x => x.Codigo == n.Padre).Tipo != "Seccion")
                return Respuestas.Validacion("cuadro", $"La sección {n.Codigo} solo puede depender de otra sección.");
            if (tipo != TipoNodoClasificacion.Seccion && n.Padre is null) return Respuestas.Validacion("cuadro", $"La serie {n.Codigo} debe estar dentro de una sección.");
            if (n.Padre is not null && !codigosC.Contains(n.Padre)) return Respuestas.Validacion("cuadro", $"{n.Codigo} depende de {n.Padre}, que no está en el cuadro.");
            if (tipo == TipoNodoClasificacion.Subserie && cuadro.First(x => x.Codigo == n.Padre).Tipo != "Serie") return Respuestas.Validacion("cuadro", $"La subserie {n.Codigo} debe estar dentro de una serie.");
            if (n.Unidad is not null && !codigosU.Contains(n.Unidad)) return Respuestas.Validacion("cuadro", $"{n.Codigo} se asigna a la unidad {n.Unidad}, que no está en la estructura.");
        }
        if (TieneCiclo(cuadro.ToDictionary(n => n.Codigo, n => n.Padre))) return Respuestas.Validacion("cuadro", "El cuadro tiene un ciclo.");
        if (!cuadro.Any(n => n.Tipo != "Seccion")) return Respuestas.Validacion("cuadro", "El cuadro necesita al menos una serie.");

        var sector = PlantillasSector.Buscar(s.Sector);
        var tipos = (s.Tipos ?? []).Where(t => !string.IsNullOrWhiteSpace(t.Codigo) && !string.IsNullOrWhiteSpace(t.Nombre))
            .Select(t => new TipoSector(t.Codigo.Trim().ToUpperInvariant(), t.Nombre.Trim())).DistinctBy(t => t.Codigo).ToList();
        if (tipos.FirstOrDefault(t => !CodigoValido().IsMatch(t.Codigo) || t.Codigo.Length > 10) is { } tipoMalo)
            return Respuestas.Validacion("tipos", $"El código de tipo documental «{tipoMalo.Codigo}» no es válido (máximo 10 caracteres).");
        var plantillas = (s.Plantillas ?? []).Select(c => sector?.Plantillas.FirstOrDefault(p => p.Codigo == c)).OfType<PlantillaSector>().ToList();

        var rolesCat = await db.Roles.AsNoTracking().Where(r => r.Activo).ToDictionaryAsync(r => r.Codigo, r => r.Id, ct);
        var usuarios = new List<(UsuarioAlta U, string Nombre, string Correo)>();
        foreach (var u in s.Usuarios ?? [])
        {
            var correo = u.Correo.Trim().ToLowerInvariant();
            if (!new EmailAddressAttribute().IsValid(correo)) return Respuestas.Validacion("usuarios", $"El correo «{u.Correo}» no es válido.");
            var nombre = (string.IsNullOrWhiteSpace(u.NombreUsuario) ? correo[..correo.IndexOf('@')] : u.NombreUsuario).Trim().ToLowerInvariant();
            if (!UsuarioValido().IsMatch(nombre)) return Respuestas.Validacion("usuarios", $"El usuario «{nombre}» no es válido (minúsculas, números, punto o guion; 3 a 60).");
            if (string.IsNullOrWhiteSpace(u.NombreCompleto)) return Respuestas.Validacion("usuarios", $"Falta el nombre de {correo}.");
            if (u.Unidad is { Length: > 0 } un && !codigosU.Contains(un.Trim().ToUpperInvariant())) return Respuestas.Validacion("usuarios", $"{correo}: la unidad {un} no está en la estructura.");
            if ((u.Roles ?? []).FirstOrDefault(r => !rolesCat.ContainsKey(r) || r == RolesSistema.AccesoEmergencia) is { } rolMalo)
                return Respuestas.Validacion("usuarios", $"{correo}: el rol «{rolMalo}» no existe o no se asigna en el alta.");
            usuarios.Add((u, nombre, correo));
        }
        if (usuarios.GroupBy(x => x.Correo).FirstOrDefault(x => x.Count() > 1) is { } dupCo) return Respuestas.Validacion("usuarios", $"El correo {dupCo.Key} está repetido.");
        if (usuarios.GroupBy(x => x.Nombre).FirstOrDefault(x => x.Count() > 1) is { } dupNo) return Respuestas.Validacion("usuarios", $"El usuario {dupNo.Key} está repetido.");
        var correos = usuarios.Select(x => x.Correo).ToList();
        var nombres = usuarios.Select(x => x.Nombre).ToList();
        if (await db.Usuarios.Where(x => correos.Contains(x.Correo) || nombres.Contains(x.NombreUsuario)).Select(x => x.Correo + " / " + x.NombreUsuario).FirstOrDefaultAsync(ct) is { } yaExiste)
            return Respuestas.Validacion("usuarios", $"Ya existe una cuenta con ese correo o usuario ({yaExiste}).");

        var nueva = !await db.Documentos.AnyAsync(ct) && !await db.Expedientes.AnyAsync(ct);
        var reemplazar = s.ReemplazarEjemplo && nueva;
        if (s.ReemplazarEjemplo && !nueva) return Respuestas.Validacion("reemplazarEjemplo", "Ya hay documentos o expedientes: solo se puede agregar a la configuración actual, no reemplazarla.");

        var actor = http.User.IdObligatorio();
        var ahora = reloj.GetUtcNow();
        var avisos = new List<string>();
        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

        // ── Identidad ──
        async Task Parametro(string clave, string? valor)
        {
            if (string.IsNullOrWhiteSpace(valor)) return;
            if (await db.Parametros.FirstOrDefaultAsync(p => p.Clave == clave, ct) is { } p) p.Valor = valor.Trim();
        }
        await Parametro(ClavesParametro.NombreEmpresa, s.Institucion.Nombre);
        await Parametro(ClavesParametro.ColorPrimario, s.Institucion.ColorPrimario);
        await Parametro(ClavesParametro.ColorSecundario, s.Institucion.ColorSecundario);

        // ── Estructura orgánica ──
        var existentesU = await db.Unidades.ToDictionaryAsync(u => u.Codigo, ct);
        foreach (var u in unidades)
        {
            if (existentesU.TryGetValue(u.Codigo, out var e)) { e.Nombre = u.Nombre; e.Activa = true; }
            else db.Unidades.Add(existentesU[u.Codigo] = new Unidad { Codigo = u.Codigo, Nombre = u.Nombre });
        }
        foreach (var u in unidades) existentesU[u.Codigo].UnidadPadreId = u.Padre is null ? null : existentesU[u.Padre].Id;
        if (reemplazar)
        {
            var conPersonas = await db.Usuarios.Where(x => x.UnidadId != null).Select(x => x.UnidadId!.Value).Distinct().ToListAsync(ct);
            foreach (var e in existentesU.Values.Where(e => !codigosU.Contains(e.Codigo)))
            {
                if (conPersonas.Contains(e.Id)) { avisos.Add($"La unidad de ejemplo {e.Codigo} se conserva porque tiene personas asignadas."); continue; }
                e.Activa = false;
                e.UnidadPadreId = null;
            }
        }
        await db.SaveChangesAsync(ct);

        // Nodos productores de la estructura orgánica (uno por unidad, bajo el fondo).
        var porUnidad = new Dictionary<string, NodoProductor>();
        var nivelesOrg = await db.NivelesEstructura.Where(n => n.Dimension == DimensionProductor.Organica).OrderBy(n => n.Orden).ToListAsync(ct);
        if (nivelesOrg.Count > 0)
        {
            var nodos = await db.NodosProductores.Where(n => n.Dimension == DimensionProductor.Organica).ToListAsync(ct);
            var fondo = nodos.FirstOrDefault(n => n.PadreId == null && n.UnidadId == null);
            if (fondo is null) db.NodosProductores.Add(fondo = new NodoProductor { Dimension = DimensionProductor.Organica, NivelId = nivelesOrg[0].Id, Codigo = "FONDO", Nombre = "" });
            fondo.Nombre = $"Fondo documental de {s.Institucion.Nombre.Trim()}";
            var seccion = nivelesOrg.FirstOrDefault(n => n.AdmiteDocumentos) ?? nivelesOrg[^1];
            var subseccion = nivelesOrg.LastOrDefault(n => n.AdmiteDocumentos && n.Orden > seccion.Orden) ?? seccion;
            int Profundidad(string c) { var p = 0; for (var x = unidades.First(u => u.Codigo == c).Padre; x is not null; x = unidades.First(u => u.Codigo == x).Padre) p++; return p; }
            foreach (var u in unidades.OrderBy(u => Profundidad(u.Codigo)))
            {
                var unidadId = existentesU[u.Codigo].Id;
                var nodo = nodos.FirstOrDefault(n => n.UnidadId == unidadId) ?? nodos.FirstOrDefault(n => n.Codigo == u.Codigo && n.UnidadId == null && n != fondo);
                if (nodo is null)
                {
                    nodo = new NodoProductor { Dimension = DimensionProductor.Organica, NivelId = seccion.Id, Codigo = u.Codigo, Nombre = u.Nombre };
                    db.NodosProductores.Add(nodo);
                    nodos.Add(nodo);
                }
                nodo.Nombre = u.Nombre;
                nodo.UnidadId = unidadId;
                nodo.Activo = true;
                nodo.PadreId = u.Padre is not null && porUnidad.TryGetValue(u.Padre, out var padre) ? padre.Id : fondo.Id;
                nodo.NivelId = Profundidad(u.Codigo) == 0 ? seccion.Id : subseccion.Id;
                porUnidad[u.Codigo] = nodo;
            }
            if (reemplazar)
                foreach (var n in nodos.Where(n => n != fondo && !porUnidad.ContainsValue(n))) n.Activo = false;
            await db.SaveChangesAsync(ct);
        }

        // ── Cuadro de clasificación ──
        var existentesC = await db.Clasificacion.ToDictionaryAsync(n => n.Codigo, ct);
        var orden = 0;
        foreach (var n in cuadro)
        {
            if (!existentesC.TryGetValue(n.Codigo, out var e)) db.Clasificacion.Add(existentesC[n.Codigo] = e = new NodoClasificacion { Codigo = n.Codigo, Nombre = n.Nombre });
            e.Nombre = n.Nombre;
            e.Tipo = Enum.Parse<TipoNodoClasificacion>(n.Tipo);
            e.PlazoGestionAnios = e.Tipo == TipoNodoClasificacion.Seccion ? 0 : n.Gestion;
            e.PlazoCentralAnios = e.Tipo == TipoNodoClasificacion.Seccion ? 0 : n.Central;
            e.Disposicion = Enum.Parse<DisposicionFinal>(n.Disposicion);
            e.NivelAccesoSugerido = n.Nivel;
            e.Justificacion = string.IsNullOrWhiteSpace(n.Justificacion) ? e.Justificacion : n.Justificacion.Trim();
            e.Orden = ++orden;
            e.Activo = true;
        }
        string? UnidadDe(SerieSector n) { for (var x = n; x is not null; x = x.Padre is null ? null : cuadro.First(c => c.Codigo == x.Padre)) if (x.Unidad is not null) return x.Unidad; return null; }
        foreach (var n in cuadro)
        {
            var e = existentesC[n.Codigo];
            e.PadreId = n.Padre is null ? null : existentesC[n.Padre].Id;
            e.UnidadId = UnidadDe(n) is { } uc ? existentesU[uc].Id : null;
        }
        if (reemplazar)
            foreach (var e in existentesC.Values.Where(e => !codigosC.Contains(e.Codigo))) e.Activo = false;
        await db.SaveChangesAsync(ct);

        // Series que produce cada nodo (según la unidad responsable).
        if (porUnidad.Count > 0)
        {
            var actuales = await db.SeriesProductores.Select(x => new { x.NodoId, x.SerieId }).ToListAsync(ct);
            foreach (var n in cuadro.Where(n => n.Tipo != "Seccion"))
                if (UnidadDe(n) is { } uc && porUnidad.TryGetValue(uc, out var nodo) && !actuales.Any(a => a.NodoId == nodo.Id && a.SerieId == existentesC[n.Codigo].Id))
                    db.SeriesProductores.Add(new SerieProductor { NodoId = nodo.Id, SerieId = existentesC[n.Codigo].Id });
            await db.SaveChangesAsync(ct);
        }

        // ── Tipos documentales y plantillas ──
        var tiposExistentes = await db.Catalogos.Where(c => c.Catalogo == "tipo_documental").ToDictionaryAsync(c => c.Codigo, ct);
        var ordenTipo = tiposExistentes.Count == 0 ? 0 : tiposExistentes.Values.Max(c => c.Orden);
        var tiposNuevos = 0;
        foreach (var t in tipos.Concat(plantillas.Where(p => !tipos.Any(t => t.Codigo == p.TipoDocumental)).Select(p => new TipoSector(p.TipoDocumental, p.Nombre))).DistinctBy(t => t.Codigo))
        {
            if (tiposExistentes.TryGetValue(t.Codigo, out var e)) { e.Activo = true; continue; }
            db.Catalogos.Add(tiposExistentes[t.Codigo] = new ElementoCatalogo { Catalogo = "tipo_documental", Codigo = t.Codigo, Nombre = t.Nombre, Orden = ++ordenTipo });
            tiposNuevos++;
        }
        var plantillasExistentes = await db.Plantillas.Select(p => p.Codigo).ToListAsync(ct);
        var plantillasNuevas = 0;
        foreach (var p in plantillas.Where(p => !plantillasExistentes.Contains(p.Codigo)))
        {
            db.Plantillas.Add(new Plantilla { Codigo = p.Codigo, Nombre = p.Nombre, TipoDocumental = p.TipoDocumental, Descripcion = p.Descripcion, Cuerpo = p.Cuerpo, RequiereFirma = p.RequiereFirma });
            plantillasNuevas++;
        }
        await db.SaveChangesAsync(ct);

        // ── Cuentas iniciales ──
        var creados = new List<UsuarioCreadoAlta>();
        foreach (var (u, nombre, correo) in usuarios)
        {
            var temporal = ServicioContrasenas.Temporal();
            var cuenta = new Usuario
            {
                NombreUsuario = nombre, NombreCompleto = u.NombreCompleto.Trim(), Correo = correo, Cargo = string.IsNullOrWhiteSpace(u.Cargo) ? null : u.Cargo.Trim(),
                UnidadId = u.Unidad is { Length: > 0 } un ? existentesU[un.Trim().ToUpperInvariant()].Id : null, DebeCambiarContrasena = true,
            };
            cuenta.HashContrasena = contrasenas.Hash(cuenta, temporal);
            var roles = (u.Roles ?? []).Distinct().Select(r => new AsignacionRol(rolesCat[r], null)).ToList();
            if (await Usuarios.AplicarRolesAsync(db, cuenta, roles, actor, ahora, ct) is { } error)
            {
                if (tx is not null) await tx.RollbackAsync(ct);
                return error is IValueHttpResult { Value: Microsoft.AspNetCore.Mvc.ProblemDetails pd }
                    ? Respuestas.Validacion("usuarios", $"{correo}: {pd.Detail ?? "combinación de roles no permitida."}") : error;
            }
            db.Usuarios.Add(cuenta);
            creados.Add(new UsuarioCreadoAlta(cuenta.NombreCompleto, nombre, correo, temporal));
        }
        await Parametro(ClavesParametro.AltaCompletada, ahora.ToString("yyyy-MM-dd HH:mm 'UTC'"));
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        parametros.Invalidar();

        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "institucion.alta",
            Descripcion: $"Alta de «{s.Institucion.Nombre.Trim()}» (sector {sector?.Nombre ?? s.Sector}): {unidades.Count} unidades, {cuadro.Count} nodos del cuadro, " +
                         $"{tiposNuevos} tipos documentales y {plantillasNuevas} plantillas nuevos, {creados.Count} cuentas." + (reemplazar ? " Reemplazó la configuración de ejemplo." : "")), ct);
        foreach (var c in creados)
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "usuario.alta", Descripcion: $"Alta de {c.NombreUsuario} desde el asistente de alta, con contraseña temporal.",
                EntidadTipo: "Usuario"), ct);

        return Results.Ok(new ResultadoAlta(unidades.Count, cuadro.Count(n => n.Tipo != "Seccion"), tiposNuevos, plantillasNuevas, creados, avisos));
    }

    private static bool TieneCiclo(Dictionary<string, string?> padres)
    {
        foreach (var inicio in padres.Keys)
        {
            var vistos = new HashSet<string>();
            for (var x = inicio; x is not null; x = padres.GetValueOrDefault(x))
                if (!vistos.Add(x)) return true;
        }
        return false;
    }
}
