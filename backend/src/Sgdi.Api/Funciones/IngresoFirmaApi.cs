using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Comun;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.FirmaDigital;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record FilaIdentificacion([MaxLength(200)] string? Usuario, [MaxLength(40)] string? Identificacion);
public sealed record SolicitudIdentificaciones(IReadOnlyList<FilaIdentificacion> Filas, bool Aplicar);
public sealed record ResultadoFilaIdentificacion(int Fila, string Usuario, string? Nombre, string? Identificacion, string Estado, string Mensaje);

/// <summary>
/// Puesta en marcha del ingreso con firma digital: el estado de cada paso (asistente), la adopción por método y unidad, y la
/// carga masiva de cédulas de las cuentas que aún no la tienen.
/// </summary>
public static class IngresoFirmaApi
{
    public const int MaxFilas = 2000;

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/ingreso-firma").WithTags("Ingreso con firma digital");
        g.MapGet("/estado", Estado).RequiereAlgunPermiso(Permisos.ParametrosGestionar, Permisos.UsuariosGestionar);
        g.MapGet("/adopcion", Adopcion).RequiereAlgunPermiso(Permisos.ParametrosGestionar, Permisos.UsuariosGestionar);
        g.MapPost("/identificaciones", CargarIdentificaciones).RequierePermiso(Permisos.UsuariosGestionar);
    }

    private static async Task<string> BaseAsync(HttpContext http, IServicioParametros parametros, CancellationToken ct)
    {
        var url = (await parametros.TextoAsync(ClavesParametro.UrlPublica, ct))?.Trim().TrimEnd('/');
        return string.IsNullOrEmpty(url) ? $"{http.Request.Scheme}://{http.Request.Host}" : url;
    }

    /// <summary>Cuentas activas a las que se exige (o se exigirá) la firma por rol o unidad parametrizados.</summary>
    internal static IQueryable<Usuario> Exigidas(SgdiDbContext db, IReadOnlyList<string> roles, IReadOnlyList<string> unidades, bool todas, DateTimeOffset ahora)
    {
        var q = db.Usuarios.Where(u => u.Activo);
        if (todas) return q;
        return q.Where(u => u.Roles.Any(r => roles.Contains(r.Rol!.Codigo.ToLower()) && r.Rol.Activo && (r.VigenteHasta == null || r.VigenteHasta > ahora))
            || (u.Unidad != null && unidades.Contains(u.Unidad.Codigo.ToLower()))
            || u.UnidadesAdicionales.Any(a => unidades.Contains(a.Unidad!.Codigo.ToLower())));
    }

    private static async Task<IResult> Estado(HttpContext http, SgdiDbContext db, IConfiguration config, IServicioParametros parametros, ClienteRubrica rubrica,
        IHttpClientFactory fabrica, TimeProvider reloj, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var base_ = await BaseAsync(http, parametros, ct);
        var proveedor = Oidc.Proveedores(config).FirstOrDefault(p => p.Id == Oidc.IdRubrica);

        // ¿RÚBRICA publica su configuración de OpenID Connect? (sin credenciales: solo el documento público)
        string? errorMetadatos = null;
        if (proveedor is not null)
        {
            try { await Oidc.Metadatos(proveedor, fabrica).GetConfigurationAsync(ct); }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or IOException or TaskCanceledException)
            { errorMetadatos = $"No se pudo leer la configuración de {rubrica.Url}: {(ex.InnerException ?? ex).Message}"; }
        }

        var ingreso = await parametros.BooleanoAsync(ClavesParametro.RubricaIngreso, false, ct);
        var portal = await parametros.BooleanoAsync(ClavesParametro.RubricaPortal, false, ct);
        var soloFirma = await parametros.BooleanoAsync(ClavesParametro.IngresoSoloFirmaDigital, false, ct);
        var agente = await parametros.BooleanoAsync(ClavesParametro.FirmaDigitalIngreso, false, ct);
        var roles = ExigenciaFirma.Lista(await parametros.TextoAsync(ClavesParametro.IngresoFirmaRoles, ct));
        var unidades = ExigenciaFirma.Lista(await parametros.TextoAsync(ClavesParametro.IngresoFirmaUnidades, ct));
        var desdeTexto = await parametros.TextoAsync(ClavesParametro.IngresoFirmaDesde, ct);
        var desde = ExigenciaFirma.Fecha(desdeTexto);
        var hoy = await ExigenciaFirma.HoyAsync(parametros, ahora, ct);

        var activas = await db.Usuarios.CountAsync(u => u.Activo, ct);
        var sinIdentificacion = await db.Usuarios.CountAsync(u => u.Activo && u.Identificacion == null, ct);
        var vinculadas = await db.VinculosExternos.Where(v => v.Proveedor == Oidc.IdRubrica && v.Usuario!.Activo).Select(v => v.UsuarioId).Distinct().CountAsync(ct);
        var pendientes = await db.SolicitudesVinculoFirma.CountAsync(s => s.Estado == EstadoVinculoFirma.Pendiente, ct);
        var hayExigencia = soloFirma || roles.Count > 0 || unidades.Count > 0;
        var exigidas = hayExigencia ? await Exigidas(db, roles, unidades, soloFirma, ahora).CountAsync(ct) : 0;
        var exigidasSinCedula = hayExigencia ? await Exigidas(db, roles, unidades, soloFirma, ahora).CountAsync(u => u.Identificacion == null, ct) : 0;
        var rolesDesconocidos = roles.Count == 0 ? [] : roles.Except(await db.Roles.Select(r => r.Codigo.ToLower()).ToListAsync(ct)).ToList();
        var unidadesDesconocidas = unidades.Count == 0 ? [] : unidades.Except(await db.Unidades.Select(r => r.Codigo.ToLower()).ToListAsync(ct)).ToList();

        var ultimo = await db.Bitacora.AsNoTracking().Where(e => e.Accion == "ingreso.exitoso" && e.Detalle != null && e.Detalle.Contains("firma"))
            .OrderByDescending(e => e.Fecha).Select(e => new { e.Fecha, e.Usuario }).FirstOrDefaultAsync(ct);

        static object Paso(string clave, string titulo, string estado, string detalle, string? enlace = null) => new { clave, titulo, estado, detalle, enlace };
        var pasos = new List<object>
        {
            proveedor is null
                ? Paso("aplicacion", "Registrar el SGDI en RÚBRICA", "pendiente",
                    "En RÚBRICA (Ingreso con Firma Digital) registre la aplicación con las dos direcciones de retorno de abajo, y pegue el identificador y el secreto en Integraciones › RÚBRICA.", "/integraciones")
                : errorMetadatos is not null
                    ? Paso("aplicacion", "Registrar el SGDI en RÚBRICA", "aviso", errorMetadatos, "/integraciones")
                    : Paso("aplicacion", "Registrar el SGDI en RÚBRICA", "ok", $"Aplicación configurada; {rubrica.Url} responde.", "/integraciones"),
            ingreso
                ? Paso("parametro", "Ofrecer el ingreso con firma digital", "ok", "El botón «Ingresar con firma digital» se muestra en el acceso.", "/parametros")
                : Paso("parametro", "Ofrecer el ingreso con firma digital", "pendiente", "Active «Ingresar con firma digital (RÚBRICA)» en Parametrización › Firma digital.", "/parametros"),
            sinIdentificacion == 0
                ? Paso("cedulas", "Cédula en cada cuenta", "ok", "Todas las cuentas activas tienen su identificación.", "/usuarios?sinIdentificacion=1")
                : Paso("cedulas", "Cédula en cada cuenta", "pendiente",
                    $"{sinIdentificacion} de {activas} cuentas activas no tienen identificación. Cárguelas en Usuarios o pida a cada persona que vincule su firma en Mi perfil.", "/usuarios?sinIdentificacion=1"),
            pendientes == 0
                ? Paso("vinculos", "Vínculos por aprobar", "ok", "No hay vínculos de firma esperando aprobación.")
                : Paso("vinculos", "Vínculos por aprobar", "pendiente", $"{pendientes} persona(s) vincularon una firma cuyo nombre no coincide con el de su cuenta: revise y apruebe."),
            ultimo is not null
                ? Paso("prueba", "Probar con una tarjeta real", "ok", $"Último ingreso con firma digital: {ultimo.Usuario}.")
                : Paso("prueba", "Probar con una tarjeta real", proveedor is null ? "pendiente" : "aviso", "Aún nadie ha ingresado con firma digital. Use «Probar ingreso» con su tarjeta."),
        };
        if (hayExigencia)
            pasos.Add(exigidasSinCedula == 0
                ? Paso("exigencia", "Exigir la firma digital", "ok", $"Se exige a {exigidas} cuenta(s) y todas tienen su identificación.", "/parametros")
                : Paso("exigencia", "Exigir la firma digital", "aviso",
                    $"Se exige{(desde is { } d && d > hoy ? $" desde el {d:dd/MM/yyyy}" : "")} a {exigidas} cuenta(s); {exigidasSinCedula} aún no tienen identificación y no podrán entrar.", "/usuarios?sinIdentificacion=1"));

        return Results.Ok(new
        {
            rubrica = new { url = rubrica.Url, configurada = proveedor is not null, conSecreto = !string.IsNullOrWhiteSpace(rubrica.ClienteSecreto), errorMetadatos },
            retornos = new { personal = $"{base_}/api/auth/oidc/{Oidc.IdRubrica}/retorno", portal = $"{base_}/api/ciudadano/firma/retorno" },
            parametros = new { ingreso, portal, soloFirma, agente, roles, unidades, desde = desdeTexto, desdeValida = string.IsNullOrWhiteSpace(desdeTexto) || desde is not null, rolesDesconocidos, unidadesDesconocidas },
            cuentas = new { activas, sinIdentificacion, vinculadas, pendientes, exigidas, exigidasSinCedula },
            ultimoIngreso = ultimo?.Fecha,
            probar = proveedor is not null && ingreso ? $"/api/auth/oidc/{Oidc.IdRubrica}/iniciar?volver=%2Fingreso-firma" : null,
            pasos,
        });
    }

    /// <summary>«contraseña», «firma digital» u «otro» a partir del detalle del evento de ingreso.</summary>
    internal static string Metodo(string? detalle)
    {
        string? m = null;
        if (detalle is not null)
            try { m = JsonElement.Parse(detalle).TryGetProperty("metodo", out var v) ? v.GetString() : null; }
            catch (JsonException) { m = null; }
        m = (m ?? "").ToLowerInvariant();
        if (m.Contains("firma")) return "firma";
        if (m.Contains("contrase")) return "contrasena";
        return "otro";
    }

    private static async Task<IResult> Adopcion(SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct, int meses = 6)
    {
        meses = Math.Clamp(meses, 1, 24);
        var ahora = reloj.GetUtcNow();
        var hoy = await ExigenciaFirma.HoyAsync(parametros, ahora, ct);
        var inicioMes = new DateOnly(hoy.Year, hoy.Month, 1).AddMonths(-(meses - 1));
        var desde = new DateTimeOffset(inicioMes.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddDays(-1);
        TimeZoneInfo zona;
        try { zona = TimeZoneInfo.FindSystemTimeZoneById(await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC"); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { zona = TimeZoneInfo.Utc; }

        var eventos = await db.Bitacora.AsNoTracking().Where(e => e.Accion == "ingreso.exitoso" && e.Fecha >= desde && e.UsuarioId != null)
            .Select(e => new { e.Fecha, e.UsuarioId, e.Detalle }).ToListAsync(ct);
        var ids = eventos.Select(e => e.UsuarioId!.Value).Distinct().ToList();
        var unidadDe = await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, Unidad = u.Unidad == null ? "Sin unidad" : u.Unidad.Nombre }).ToDictionaryAsync(u => u.Id, u => u.Unidad, ct);
        var filas = eventos.Select(e => new
        {
            Mes = TimeZoneInfo.ConvertTime(e.Fecha, zona).ToString("yyyy-MM"), Usuario = e.UsuarioId!.Value,
            Unidad = unidadDe.GetValueOrDefault(e.UsuarioId!.Value, "Sin unidad"), Metodo = Metodo(e.Detalle),
        }).Where(f => string.CompareOrdinal(f.Mes, inicioMes.ToString("yyyy-MM")) >= 0).ToList();

        var porMes = Enumerable.Range(0, meses).Select(i => inicioMes.AddMonths(i).ToString("yyyy-MM")).Select(m =>
        {
            var x = filas.Where(f => f.Mes == m).ToList();
            return new { mes = m, firma = x.Count(f => f.Metodo == "firma"), contrasena = x.Count(f => f.Metodo == "contrasena"), otro = x.Count(f => f.Metodo == "otro"),
                personasFirma = x.Where(f => f.Metodo == "firma").Select(f => f.Usuario).Distinct().Count(), personas = x.Select(f => f.Usuario).Distinct().Count() };
        }).ToList();

        // Por unidad: cuántas personas entraron y cuántas lo hicieron solo con firma (lo que dice si ya se puede apagar la contraseña).
        var porUnidad = filas.GroupBy(f => f.Unidad).Select(g =>
        {
            var personas = g.GroupBy(f => f.Usuario).ToList();
            return new
            {
                unidad = g.Key, ingresos = g.Count(), firma = g.Count(f => f.Metodo == "firma"), contrasena = g.Count(f => f.Metodo == "contrasena"), otro = g.Count(f => f.Metodo == "otro"),
                personas = personas.Count, soloFirma = personas.Count(p => p.All(f => f.Metodo == "firma")),
                usaContrasena = personas.Count(p => p.Any(f => f.Metodo == "contrasena")),
            };
        }).OrderByDescending(u => u.ingresos).ToList();

        var total = filas.Count;
        return Results.Ok(new
        {
            desde = inicioMes, meses, total, firma = filas.Count(f => f.Metodo == "firma"), contrasena = filas.Count(f => f.Metodo == "contrasena"), otro = filas.Count(f => f.Metodo == "otro"),
            porcentajeFirma = total == 0 ? 0 : (int)Math.Round(100.0 * filas.Count(f => f.Metodo == "firma") / total),
            porMes, porUnidad,
        });
    }

    internal static async Task<IResult> CargarIdentificaciones(SolicitudIdentificaciones s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora,
        ConfirmacionReforzada confirmacion, CancellationToken ct)
    {
        if (s.Filas is null || s.Filas.Count == 0) return Respuestas.Validacion("filas", "No hay filas para cargar.");
        if (s.Filas.Count > MaxFilas) return Respuestas.Validacion("filas", $"Cargue como máximo {MaxFilas} filas por vez.");
        var yo = http.User.IdObligatorio();

        var claves = s.Filas.Select(f => (f.Usuario ?? "").Trim().ToLowerInvariant()).Where(c => c.Length > 0).Distinct().ToList();
        var cuentas = await db.Usuarios.Where(u => claves.Contains(u.NombreUsuario) || claves.Contains(u.Correo)).ToListAsync(ct);
        var normalizadas = s.Filas.Select(f => Identificaciones.Normalizar(f.Identificacion)).Where(x => x is not null).Select(x => x!).Distinct().ToList();
        var ocupadas = await db.Usuarios.Where(u => u.Identificacion != null && normalizadas.Contains(u.Identificacion))
            .Select(u => new { u.Id, u.Identificacion }).ToDictionaryAsync(u => u.Identificacion!, u => u.Id, ct);
        var repetidas = s.Filas.Select(f => Identificaciones.Normalizar(f.Identificacion)).Where(x => x is not null).GroupBy(x => x!).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var cuentasRepetidas = new HashSet<Guid>();
        var vistas = new HashSet<Guid>();

        var resultados = new List<ResultadoFilaIdentificacion>();
        var aplicar = new List<(Usuario U, string Ident)>();
        for (var i = 0; i < s.Filas.Count; i++)
        {
            var f = s.Filas[i];
            var clave = (f.Usuario ?? "").Trim();
            var ident = Identificaciones.Normalizar(f.Identificacion);
            var u = cuentas.FirstOrDefault(c => c.NombreUsuario == clave.ToLowerInvariant() || c.Correo == clave.ToLowerInvariant());
            ResultadoFilaIdentificacion R(string estado, string mensaje) => new(i + 1, clave, u?.NombreCompleto, ident is null ? null : Identificaciones.Enmascarar(ident), estado, mensaje);

            if (clave.Length == 0) { resultados.Add(R("error", "Falta el usuario o el correo.")); continue; }
            if (u is null) { resultados.Add(R("error", "No hay ninguna cuenta con ese usuario o correo.")); continue; }
            if (ident is null || ident.Length is < 9 or > 12) { resultados.Add(R("error", "La identificación no es válida (de 9 a 12 dígitos).")); continue; }
            if (!vistas.Add(u.Id)) cuentasRepetidas.Add(u.Id);
            if (u.Id == yo) { resultados.Add(R("error", "No puede registrar su propia identificación: pídalo a otra persona administradora.")); continue; }
            if (u.Identificacion == ident) { resultados.Add(R("sin_cambios", "Ya tiene esa identificación.")); continue; }
            if (u.Identificacion is not null) { resultados.Add(R("error", "Ya tiene otra identificación: corríjala en su ficha (la carga masiva no reemplaza).")); continue; }
            if (repetidas.Contains(ident)) { resultados.Add(R("error", "Esa identificación se repite en la carga.")); continue; }
            if (ocupadas.TryGetValue(ident, out var duena) && duena != u.Id) { resultados.Add(R("error", "Esa identificación ya pertenece a otra cuenta.")); continue; }
            resultados.Add(R("aplicar", "Se registrará."));
            aplicar.Add((u, ident));
        }
        // Una cuenta con dos filas: ninguna se aplica, para no adivinar cuál vale.
        if (cuentasRepetidas.Count > 0)
        {
            aplicar.RemoveAll(a => cuentasRepetidas.Contains(a.U.Id));
            for (var i = 0; i < resultados.Count; i++)
            {
                var r = resultados[i];
                var u = cuentas.FirstOrDefault(c => c.NombreUsuario == r.Usuario.ToLowerInvariant() || c.Correo == r.Usuario.ToLowerInvariant());
                if (u is not null && cuentasRepetidas.Contains(u.Id) && r.Estado == "aplicar") resultados[i] = r with { Estado = "error", Mensaje = "La cuenta aparece en más de una fila." };
            }
        }

        var resumen = new { aplicables = aplicar.Count, sinCambios = resultados.Count(r => r.Estado == "sin_cambios"), errores = resultados.Count(r => r.Estado == "error") };
        if (!s.Aplicar || aplicar.Count == 0) return Results.Ok(new { aplicado = false, resumen, filas = resultados });

        if (await confirmacion.RequerirAsync(http, "usuarios.identificaciones", new { filas = aplicar.Select(a => new { a.U.Id, a.Ident }) },
                $"registrar la identificación de {aplicar.Count} cuenta(s)", ct) is { } pendiente) return pendiente;
        foreach (var (u, ident) in aplicar) u.Identificacion = ident;
        await db.SaveChangesAsync(ct);
        foreach (var (u, ident) in aplicar)
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "usuario.identificacion", Severidad: SeveridadEvento.Alta,
                Descripcion: $"Identificación de {u.NombreUsuario} registrada por carga masiva: {Identificaciones.Enmascarar(ident)}.", EntidadTipo: "Usuario", EntidadId: u.Id.ToString(),
                Detalle: new { carga = true }), ct);
        return Results.Ok(new { aplicado = true, resumen, filas = resultados.Select(r => r.Estado == "aplicar" ? r with { Estado = "aplicada", Mensaje = "Registrada." } : r) });
    }
}
