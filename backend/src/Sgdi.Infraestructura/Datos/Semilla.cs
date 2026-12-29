using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Produccion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Infraestructura.Datos;

/// <summary>
/// Datos base idempotentes: permisos del catálogo, roles, parámetros, catálogos, menú y el primer administrador.
/// Solo agrega lo que falta; nunca sobrescribe lo que la empresa ya parametrizó.
/// </summary>
public sealed class Semilla(SgdiDbContext db, ServicioContrasenas contrasenas, IConfiguration config, ILogger<Semilla> log)
{
    public async Task EjecutarAsync(CancellationToken ct = default)
    {
        var nuevos = await PermisosAsync(ct);
        await RolesAsync(nuevos, ct);
        await UnidadesAsync(ct);
        await ParametrosAsync(ct);
        await CatalogosAsync(ct);
        await CuadroAsync(ct);
        await PlantillasAsync(ct);
        await PlantillaMinutaAsync(ct);
        await MenuAsync(ct);
        await EstructuraAsync(ct);
        await RespuestasTipoAsync(ct);
        await AdministradorAsync(ct);
    }

    /// <summary>Sincroniza el catálogo y devuelve los permisos que se crearon en esta ejecución.</summary>
    private async Task<HashSet<string>> PermisosAsync(CancellationToken ct)
    {
        var existentes = await db.Permisos.ToDictionaryAsync(p => p.Codigo, ct);
        var nuevos = Permisos.Todos.Select(p => p.Codigo).Where(c => !existentes.ContainsKey(c)).ToHashSet();
        foreach (var d in Permisos.Todos)
        {
            if (existentes.TryGetValue(d.Codigo, out var p))
            {
                // El catálogo lo define el código: se mantiene sincronizado.
                p.Modulo = d.Modulo; p.Nombre = d.Nombre; p.Descripcion = d.Descripcion; p.Critico = d.Critico;
            }
            else db.Permisos.Add(new Permiso { Codigo = d.Codigo, Modulo = d.Modulo, Nombre = d.Nombre, Descripcion = d.Descripcion, Critico = d.Critico });
        }
        await db.SaveChangesAsync(ct);
        return nuevos;
    }

    /// <summary>Justificación que reciben los roles agregados al pasar al modelo de roles segregado.</summary>
    public const string JustificacionMigracion = "Migración al modelo de roles segregado: se conservó el acceso que tenía la persona. Revise si necesita esta combinación.";

    /// <summary>
    /// Sincroniza el catálogo de roles del sistema (<see cref="RolesSistema.Catalogo"/>). La primera vez que una base del
    /// modelo anterior (administrador con acceso total) arranca con este catálogo, los roles del sistema toman sus nuevos
    /// permisos y a cada persona se le agregan los roles necesarios para conservar lo que podía hacer, salvo las funciones
    /// sensibles que solo tenía por ser administradora. Esas combinaciones quedan justificadas «por migración» y aparecen
    /// en el informe de segregación de funciones para revisarlas. Los roles creados por la empresa no se tocan.
    /// </summary>
    private async Task RolesAsync(HashSet<string> nuevos, CancellationToken ct)
    {
        var existentes = await db.Roles.Include(r => r.Permisos).ToDictionaryAsync(r => r.Codigo, ct);
        var migrar = existentes.Count > 0 && !existentes.ContainsKey(RolesSistema.AccesoEmergencia);
        Dictionary<Guid, (HashSet<string> Todo, HashSet<string> SinAdministrador)> antes = [];
        if (migrar)
        {
            var asignaciones = await db.UsuariosRoles.Include(ur => ur.Rol!).ThenInclude(r => r.Permisos).Where(ur => ur.Rol!.Activo).ToListAsync(ct);
            var ahora = DateTimeOffset.UtcNow;
            foreach (var g in asignaciones.Where(a => a.Vigente(ahora)).GroupBy(a => a.UsuarioId))
                antes[g.Key] = (g.SelectMany(a => a.Rol!.Permisos.Select(p => p.PermisoCodigo)).ToHashSet(),
                    g.Where(a => a.Rol!.Codigo != RolesSistema.Administrador).SelectMany(a => a.Rol!.Permisos.Select(p => p.PermisoCodigo)).ToHashSet());
        }

        foreach (var d in RolesSistema.Catalogo)
        {
            var permisos = RolesSistema.PermisosDe(d).ToHashSet();
            if (existentes.TryGetValue(d.Codigo, out var rol))
            {
                rol.Categoria ??= d.Categoria;
                rol.DelSistema = true;
                if (migrar)
                {
                    rol.Nombre = d.Nombre; rol.Descripcion = d.Descripcion; rol.Categoria = d.Categoria;
                    foreach (var quitar in rol.Permisos.Where(p => !permisos.Contains(p.PermisoCodigo)).ToList()) rol.Permisos.Remove(quitar);
                }
                // El acceso de emergencia siempre tiene todo; los demás reciben los permisos nuevos que les correspondan
                // (en la migración, todos los de su definición). Lo que la empresa ya parametrizó no se toca.
                var agregar = d.Codigo == RolesSistema.AccesoEmergencia || migrar ? permisos : permisos.Where(nuevos.Contains);
                foreach (var p in agregar.Where(p => rol.Permisos.All(x => x.PermisoCodigo != p)))
                    rol.Permisos.Add(new RolPermiso { RolId = rol.Id, PermisoCodigo = p });
                continue;
            }
            var nuevo = new Rol { Codigo = d.Codigo, Nombre = d.Nombre, Descripcion = d.Descripcion, Categoria = d.Categoria, DelSistema = true };
            nuevo.Permisos = permisos.Select(p => new RolPermiso { RolId = nuevo.Id, PermisoCodigo = p }).ToList();
            db.Roles.Add(nuevo);
            existentes[d.Codigo] = nuevo;
        }
        await db.SaveChangesAsync(ct);
        if (migrar) await ConservarAccesosAsync(antes, existentes, ct);
    }

    /// <summary>Funciones que dejan de tener quienes solo las tenían por ser administradores (se separan a propósito).</summary>
    private static readonly HashSet<string> SoloPorSeparacion =
        [Permisos.DocumentosRestringidos, Permisos.DisposicionAprobar, Permisos.BloqueoLegal, Permisos.BitacoraExportar, Permisos.BitacoraVerificar];

    private async Task ConservarAccesosAsync(Dictionary<Guid, (HashSet<string> Todo, HashSet<string> SinAdministrador)> antes, Dictionary<string, Rol> roles,
        CancellationToken ct)
    {
        var candidatos = RolesSistema.Catalogo.Where(d => d.Codigo != RolesSistema.AccesoEmergencia).Select(d => roles[d.Codigo]).ToList();
        var todos = await db.Roles.Include(r => r.Permisos).Where(r => r.Activo).ToDictionaryAsync(r => r.Id, ct);
        var ahora = DateTimeOffset.UtcNow;
        var agregados = 0;
        foreach (var (usuarioId, (todo, sinAdmin)) in antes)
        {
            var asignados = await db.UsuariosRoles.Where(ur => ur.UsuarioId == usuarioId).ToListAsync(ct);
            var actuales = asignados.Select(a => a.RolId).ToHashSet();
            var tiene = asignados.Where(a => a.Vigente(ahora) && todos.ContainsKey(a.RolId))
                .SelectMany(a => todos[a.RolId].Permisos.Select(p => p.PermisoCodigo)).ToHashSet();
            var faltan = todo.Where(p => !tiene.Contains(p) && !(SoloPorSeparacion.Contains(p) && !sinAdmin.Contains(p))).ToHashSet();
            while (faltan.Count > 0)
            {
                // Nunca se agrega un rol que produzca una incompatibilidad crítica con lo que la persona ya tiene.
                var mejor = candidatos.Where(r => !actuales.Contains(r.Id)
                        && !Segregacion.Conflictos(tiene.Concat(r.Permisos.Select(p => p.PermisoCodigo)).ToHashSet()).Any(c => c.Regla.Critica))
                    .Select(r => (Rol: r, Cubre: r.Permisos.Count(p => faltan.Contains(p.PermisoCodigo))))
                    .Where(x => x.Cubre > 0).OrderByDescending(x => x.Cubre).ThenBy(x => x.Rol.Permisos.Count).FirstOrDefault();
                if (mejor.Rol is null) break;
                db.UsuariosRoles.Add(new UsuarioRol { UsuarioId = usuarioId, RolId = mejor.Rol.Id, AsignadoEn = ahora, Justificacion = JustificacionMigracion });
                actuales.Add(mejor.Rol.Id);
                foreach (var p in mejor.Rol.Permisos) { faltan.Remove(p.PermisoCodigo); tiene.Add(p.PermisoCodigo); }
                agregados++;
            }
        }
        await db.SaveChangesAsync(ct);
        log.LogWarning("Modelo de roles segregado aplicado: se agregaron {Cantidad} asignaciones para conservar los accesos. Revíselas en Roles y permisos › Segregación de funciones.", agregados);
    }

    private async Task UnidadesAsync(CancellationToken ct)
    {
        if (await db.Unidades.AnyAsync(ct)) return;
        db.Unidades.AddRange(
            new Unidad { Codigo = "GG", Nombre = "Gerencia General" },
            new Unidad { Codigo = "TI", Nombre = "Tecnologías de Información" },
            new Unidad { Codigo = "LEG", Nombre = "Asesoría Legal" },
            new Unidad { Codigo = "FIN", Nombre = "Finanzas" },
            new Unidad { Codigo = "ARC", Nombre = "Archivo Central" });
        await db.SaveChangesAsync(ct);
    }

    private static Parametro P(string clave, string grupo, int orden, string nombre, TipoParametro tipo, string? valor, string? desc = null,
        string? opciones = null, int? min = null, int? max = null, bool publico = false, bool editable = true) => new()
        {
            Clave = clave, Grupo = grupo, Orden = orden, Nombre = nombre, Tipo = tipo, Valor = valor, ValorPorDefecto = valor,
            Descripcion = desc, Opciones = opciones, Minimo = min, Maximo = max, Publico = publico, Editable = editable,
        };

    public static IReadOnlyList<Parametro> ParametrosBase() =>
    [
        P(ClavesParametro.NombreSistema, "General", 1, "Nombre del sistema", TipoParametro.Texto, "SGDI", "Se muestra en el encabezado y en el inicio de sesión.", max: 40, publico: true),
        P(ClavesParametro.NombreEmpresa, "General", 2, "Nombre de la empresa", TipoParametro.Texto, "Empresa", max: 120, publico: true),
        P(ClavesParametro.Lema, "General", 3, "Lema o descripción", TipoParametro.Texto, "Sistema de Gestión Documental", max: 160, publico: true),
        P(ClavesParametro.ZonaHoraria, "General", 4, "Zona horaria", TipoParametro.Lista, "America/Costa_Rica", opciones: "America/Costa_Rica|America/Mexico_City|America/Bogota|America/Panama|America/Guatemala|America/El_Salvador|America/Tegucigalpa|America/Managua|America/Santo_Domingo|America/Lima|America/Santiago|America/Argentina/Buenos_Aires|Europe/Madrid|UTC", publico: true),

        P(ClavesParametro.UrlPublica, "General", 5, "Dirección pública del sistema", TipoParametro.Url, null, "Se usa en los enlaces de los correos (ej.: https://sgdi.empresa.com).", publico: true),

        P(ClavesParametro.CorreoHabilitado, "Notificaciones", 1, "Enviar avisos por correo", TipoParametro.Booleano, "false", "Envía los avisos por el servicio Correo InnovaSoft (o SMTP), con cola y reintentos. Cada persona elige en su perfil qué categorías recibe; los avisos de seguridad se envían siempre."),
        P(ClavesParametro.CorreoRemitenteNombre, "Notificaciones", 2, "Nombre del remitente", TipoParametro.Texto, "SGDI", max: 80),
        P(ClavesParametro.CorreoResumenDiario, "Notificaciones", 3, "Resumen diario de pendientes", TipoParametro.Booleano, "true", "Un aviso por persona con lo vencido o por vencer en su bandeja, préstamos y revisiones."),
        P(ClavesParametro.CorreoHoraResumen, "Notificaciones", 4, "Hora del resumen diario", TipoParametro.Entero, "7", "Hora local (0 a 23).", min: 0, max: 23),
        P(ClavesParametro.CorreoPruebaDestino, "Notificaciones", 20, "Buzón para la prueba diaria del correo", TipoParametro.Texto, "",
            "Cada día, a la hora del resumen, se envía un correo de prueba a este buzón y el tablero muestra si el correo funciona; si falla, se avisa a la administración. Vacío = sin prueba diaria.", max: 254),
        P(ClavesParametro.EscalamientoDias, "Notificaciones", 5, "Escalar lo vencido después de (días)", TipoParametro.Entero, "3",
            "Días de atraso tras los que un trámite vencido se avisa a la jefatura de su unidad; al doble, a la jefatura superior. Cada unidad puede tener su propio plazo. 0: no se escala.", min: 0, max: 60),
        P(ClavesParametro.PlazosHabiles, "Notificaciones", 6, "Contar los plazos en días hábiles", TipoParametro.Booleano, "true",
            "Recordatorios, escalamiento y tablero cuentan solo días hábiles: sin sábados, domingos ni los días no hábiles registrados en Solicitudes de información."),
        P(ClavesParametro.InformeJefaturas, "Notificaciones", 7, "Informe de la unidad a las jefaturas", TipoParametro.Lista, "semanal",
            "Correo a cada jefatura con lo recibido, atendido, vencido y por vencer en su unidad.", opciones: "no|semanal|mensual"),
        P(ClavesParametro.InformeDiaSemana, "Notificaciones", 8, "Día del informe semanal", TipoParametro.Lista, "lunes",
            "El mensual sale el primer día hábil del mes.", opciones: "lunes|martes|miércoles|jueves|viernes"),

        P(ClavesParametro.ColorPrimario, "Apariencia", 1, "Color primario", TipoParametro.Color, "#1e4fd8",
            "Botones, enlaces, opción activa del menú y selección. De él se calculan los fondos suaves de realce.", publico: true),
        P(ClavesParametro.ColorSecundario, "Apariencia", 2, "Color de acento", TipoParametro.Color, "#6d4bd8", "Detalles y final de los degradados de marca.", publico: true),
        P(ClavesParametro.ColorMarino, "Apariencia", 3, "Color institucional", TipoParametro.Color, "#0b1f4b",
            "Títulos y textos; también el fondo del inicio de sesión. De él se calculan los textos secundarios y los bordes.", publico: true),
        P(ClavesParametro.ColorMenuFondo, "Apariencia", 4, "Fondo del menú lateral", TipoParametro.Color, "#f7f8fb", publico: true),
        P(ClavesParametro.ColorMenuTexto, "Apariencia", 5, "Texto del menú lateral", TipoParametro.Color, "#3e4f70",
            "De él se calculan los títulos de grupo, el resaltado al pasar el mouse y las líneas divisorias del menú.", publico: true),
        P(ClavesParametro.ColorFondo, "Apariencia", 6, "Fondo de las pantallas", TipoParametro.Color, "#f3f6fb", publico: true),
        P(ClavesParametro.ColorSuperficie, "Apariencia", 7, "Fondo de tarjetas y barra superior", TipoParametro.Color, "#ffffff", publico: true),
        P(ClavesParametro.ColorExito, "Apariencia", 8, "Color de éxito", TipoParametro.Color, "#126f50", "Estados correctos, firmado, entregado.", publico: true),
        P(ClavesParametro.ColorAdvertencia, "Apariencia", 9, "Color de advertencia", TipoParametro.Color, "#945204", "Pendientes, por vencer, en cola.", publico: true),
        P(ClavesParametro.ColorError, "Apariencia", 10, "Color de error", TipoParametro.Color, "#b03030", "Errores, rechazos, vencidos.", publico: true),
        P(ClavesParametro.LogoUrl, "Apariencia", 11, "Logotipo (URL)", TipoParametro.Url, null, "Imagen PNG o SVG; vacío usa el monograma.", publico: true),
        P(ClavesParametro.TemaPorDefecto, "Apariencia", 12, "Tema por defecto", TipoParametro.Lista, "sistema", "Cada persona puede cambiarlo en su perfil.", opciones: "sistema|claro|oscuro", publico: true),

        P(ClavesParametro.LongitudMinima, "Seguridad", 1, "Longitud mínima de contraseña", TipoParametro.Entero, "12", min: 8, max: 128),
        P(ClavesParametro.RequiereMayuscula, "Seguridad", 2, "Exigir mayúsculas y minúsculas", TipoParametro.Booleano, "true"),
        P(ClavesParametro.RequiereNumero, "Seguridad", 3, "Exigir números", TipoParametro.Booleano, "true"),
        P(ClavesParametro.RequiereSimbolo, "Seguridad", 4, "Exigir símbolos", TipoParametro.Booleano, "true"),
        P(ClavesParametro.VigenciaContrasenaDias, "Seguridad", 5, "Vigencia de la contraseña (días)", TipoParametro.Entero, "0", "0 = sin vencimiento (recomendación NIST 800-63B si hay MFA).", min: 0, max: 365),
        P(ClavesParametro.IntentosBloqueo, "Seguridad", 6, "Intentos fallidos antes de bloquear", TipoParametro.Entero, "5", min: 3, max: 20),
        P(ClavesParametro.MinutosBloqueo, "Seguridad", 7, "Minutos de bloqueo", TipoParametro.Entero, "15", min: 1, max: 1440),
        P(ClavesParametro.MfaObligatorio, "Seguridad", 8, "Verificación en dos pasos obligatoria", TipoParametro.Booleano, "false", "Si está activo, quien no la tenga deberá configurarla al ingresar."),
        P(ClavesParametro.OidcOmitirMfaLocal, "Seguridad", 10, "Ingreso externo (OIDC) sin segundo factor local", TipoParametro.Booleano, "true", "Si está activo, quien ingresa con el proveedor de identidad no repite el MFA local (el proveedor ya lo exige)."),
        P(ClavesParametro.MfaEmisor, "Seguridad", 9, "Nombre en la app autenticadora", TipoParametro.Texto, "SGDI Empresa", max: 60),

        P(ClavesParametro.MinutosToken, "Sesiones", 1, "Duración del token de acceso (min)", TipoParametro.Entero, "10", "Corto por seguridad; se renueva solo.", min: 5, max: 60),
        P(ClavesParametro.HorasRenovacion, "Sesiones", 2, "Duración máxima de la sesión (horas)", TipoParametro.Entero, "12", min: 1, max: 720),
        P(ClavesParametro.MinutosInactividad, "Sesiones", 3, "Cierre por inactividad (min)", TipoParametro.Entero, "30", min: 5, max: 480, publico: true),
        P(ClavesParametro.SesionesSimultaneas, "Sesiones", 4, "Sesiones simultáneas por usuario", TipoParametro.Entero, "5", "Al superarlo se cierra la más antigua.", min: 1, max: 50),

        P(ClavesParametro.BitacoraRetencionDias, "Bitácora", 1, "Retención mínima (días)", TipoParametro.Entero, "3650", "Los eventos no se pueden borrar antes de este plazo.", min: 365, max: 36500),
        P(ClavesParametro.BitacoraMaxExportacion, "Bitácora", 2, "Máximo de eventos por exportación", TipoParametro.Entero, "50000", min: 100, max: 1000000),

        P(ClavesParametro.PrefijoDocumento, "Documentos", 1, "Prefijo del consecutivo de documentos", TipoParametro.Texto, "DOC", "Ejemplo: DOC-2026-000123.", max: 10),
        P(ClavesParametro.DigitosDocumento, "Documentos", 2, "Dígitos del consecutivo de documentos", TipoParametro.Entero, "6", min: 3, max: 10),
        P(ClavesParametro.PrefijoExpediente, "Documentos", 3, "Prefijo del consecutivo de expedientes", TipoParametro.Texto, "EXP", max: 10),
        P(ClavesParametro.RegistrosHacienda, "Documentos", 6, "Consultar cédulas en Hacienda", TipoParametro.Booleano, "true",
            "Activo: al registrar un ente externo se puede traer su nombre y situación tributaria del servicio público del Ministerio de Hacienda. Solo se consulta cuando la persona lo pide."),
        P(ClavesParametro.FoliosPorTomo, "Documentos", 5, "Folios por tomo de expediente", TipoParametro.Entero, "200",
            "Los expedientes se dividen solos en tomos de hasta estos folios (páginas), sin partir un documento entre dos tomos. Cada tomo tiene su copia certificada.", min: 50, max: 2000),
        P(ClavesParametro.DigitosExpediente, "Documentos", 4, "Dígitos del consecutivo de expedientes", TipoParametro.Entero, "4", min: 3, max: 10),
        P(ClavesParametro.ExigirExpediente, "Documentos", 5, "Exigir expediente al registrar", TipoParametro.Booleano, "false", "Si está activo, todo documento debe pertenecer a un expediente abierto.", publico: true),

        P(ClavesParametro.ProveedorPredeterminado, "Almacenamiento", 1, "Repositorio principal", TipoParametro.Lista, "sistema_archivos", "Donde se guardan en línea los archivos cifrados (públicos e internos, y los demás si no tienen regla propia).", opciones: "sistema_archivos|s3|azure_blob|sharepoint"),
        P(ClavesParametro.ProveedorConfidencial, "Almacenamiento", 2, "Repositorio principal para confidenciales", TipoParametro.Lista, "", "Vacío = el repositorio principal.", opciones: "|sistema_archivos|s3|azure_blob|sharepoint"),
        P(ClavesParametro.ProveedorRestringido, "Almacenamiento", 3, "Repositorio principal para restringidos", TipoParametro.Lista, "sistema_archivos", "Recomendado: NAS propio, fuera de la nube.", opciones: "|sistema_archivos|s3|azure_blob|sharepoint"),
        P(ClavesParametro.TamanoMaximoMb, "Almacenamiento", 4, "Tamaño máximo por archivo (MB)", TipoParametro.Entero, "50", min: 1, max: 2048, publico: true),
        P(ClavesParametro.ExtensionesPermitidas, "Almacenamiento", 5, "Extensiones permitidas", TipoParametro.Texto, "pdf,docx,doc,xlsx,xls,pptx,odt,ods,txt,csv,png,jpg,jpeg,tif,tiff,xml,zip,msg,eml", "Separadas por coma, sin punto.", max: 1000, publico: true),
        P(ClavesParametro.RepositorioSecundario, "Almacenamiento", 6, "Repositorio secundario (fuera de línea)", TipoParametro.Lista, "", "Copia de respaldo que se sincroniza de noche. Vacío = sin copia secundaria.", opciones: "|sistema_archivos|s3|azure_blob|sharepoint"),
        P(ClavesParametro.RepositorioTerciario, "Almacenamiento", 7, "Repositorio terciario (fuera de línea)", TipoParametro.Lista, "", "Segunda copia de respaldo, sincronizada de noche. Vacío = sin copia terciaria.", opciones: "|sistema_archivos|s3|azure_blob|sharepoint"),
        P(ClavesParametro.SincronizacionActiva, "Almacenamiento", 8, "Sincronizar las copias de noche", TipoParametro.Booleano, "true", "Sube a los repositorios secundario y terciario lo que aún no tienen."),
        P(ClavesParametro.SincronizacionHoraInicio, "Almacenamiento", 9, "Hora de inicio de la sincronización", TipoParametro.Entero, "1", "Hora local (0 a 23), según la zona horaria del sistema.", min: 0, max: 23),
        P(ClavesParametro.SincronizacionHoraFin, "Almacenamiento", 10, "Hora de fin de la sincronización", TipoParametro.Entero, "5", "Lo que falte al llegar esta hora se sube la noche siguiente.", min: 0, max: 23),

        P(ClavesParametro.PrefijoActa, "Archivo", 1, "Prefijo de las actas de disposición", TipoParametro.Texto, "ACD", "Ejemplo: ACD-2026-0001.", max: 10),
        P(ClavesParametro.PrefijoPrestamo, "Archivo", 2, "Prefijo de los préstamos", TipoParametro.Texto, "PRE", max: 10),
        P(ClavesParametro.DigitosArchivo, "Archivo", 3, "Dígitos de actas y préstamos", TipoParametro.Entero, "4", min: 3, max: 10),
        P(ClavesParametro.PrestamoDiasDefecto, "Archivo", 4, "Días de préstamo por defecto", TipoParametro.Entero, "5", min: 1, max: 365, publico: true),
        P(ClavesParametro.PrestamoDiasMaximo, "Archivo", 5, "Días máximos de préstamo", TipoParametro.Entero, "30", "Quien aprueba puede acortarlos, nunca superar este máximo.", min: 1, max: 365, publico: true),
        P(ClavesParametro.DistribucionDiasAtencion, "Archivo", 6, "Días para atender un trámite distribuido", TipoParametro.Entero, "5", "Fecha límite sugerida al distribuir para trámite.", min: 1, max: 90, publico: true),

        P(ClavesParametro.ExigirRevision, "Producción documental", 1, "Exigir revisión antes de emitir", TipoParametro.Booleano, "true", "Si está activo, un borrador solo se emite después de que otra persona lo apruebe.", publico: true),
        P(ClavesParametro.LugarEmision, "Producción documental", 4, "Lugar de emisión", TipoParametro.Texto, "San José", "Variable {{lugar}} de las plantillas.", max: 120),
        P(ClavesParametro.FirmaExigirMfa, "Producción documental", 2, "Firmar solo con verificación en dos pasos", TipoParametro.Booleano, "false", "Si está activo, quien no tenga MFA no puede firmar (sin él se pide la contraseña)."),
        P(ClavesParametro.UrlVerificacion, "Producción documental", 3, "URL pública de verificación", TipoParametro.Url, null, "Se imprime en cada documento firmado; vacío = la dirección desde la que se emite."),
        P(ClavesParametro.NivelesIndexados, "Búsqueda", 1, "Niveles con búsqueda de contenido", TipoParametro.Texto, "PUB,INT", "Códigos separados por coma. El texto extraído se guarda sin cifrar para poder buscarlo: no incluya CON ni RES salvo que la base esté cifrada en reposo.", max: 40),
        P(ClavesParametro.BusquedaTamanoMaximoMb, "Búsqueda", 2, "Tamaño máximo a indexar (MB)", TipoParametro.Entero, "25", min: 1, max: 500),
        P(ClavesParametro.OcrPaginasMaximas, "Búsqueda", 4, "Páginas máximas para OCR de PDF escaneados", TipoParametro.Entero, "30", "Los PDF sin texto se convierten a imagen página por página (requiere Poppler y Tesseract).", min: 1, max: 1000),
        P(ClavesParametro.PrefijoLote, "Archivo", 7, "Prefijo de los lotes de digitalización", TipoParametro.Texto, "LOT", max: 10),
        P(ClavesParametro.DigitalizacionControlSeparado, "Archivo", 8, "El control de calidad lo hace otra persona", TipoParametro.Booleano, "true", "Quien digitaliza no aprueba su propio trabajo."),
        P(ClavesParametro.ModeloProductor, "Archivo", 1, "Cómo se organiza el archivo", TipoParametro.Lista, "Organico",
            "Organico: cada documento y expediente lleva su área productora. Procesos: su proceso productor. Ambos: los dos. Cualquiera: al menos uno.",
            opciones: "Organico|Procesos|Ambos|Cualquiera", publico: true),
        P(ClavesParametro.ValidarSerieProductor, "Archivo", 2, "La serie debe ser del área o proceso productor", TipoParametro.Booleano, "false",
            "Si el área o el proceso tienen series asignadas, solo se pueden usar esas."),
        P(ClavesParametro.ComiteColegiado, "Archivo", 3, "El comité decide en sesión", TipoParametro.Booleano, "false",
            "Activo: las actas y las tablas de plazos se aprueban por acuerdo de una sesión del comité (asistencia, quórum y votos). Inactivo: las aprueba una persona con el permiso «Aprobar disposición».", publico: true),
        P(ClavesParametro.ComiteQuorum, "Archivo", 4, "Quórum del comité", TipoParametro.Entero, "3",
            "Integrantes presentes que se necesitan para votar. Un punto se aprueba con más votos a favor que en contra.", min: 1, max: 50),
        P(ClavesParametro.TablasRequierenAprobacion, "Archivo", 5, "Los cambios de plazos requieren aprobación", TipoParametro.Booleano, "false",
            "Activo: los plazos y la disposición de las series solo cambian mediante una propuesta aprobada (queda historial de versiones)."),
        P(ClavesParametro.TablasRequierenAvalExterno, "Archivo", 7, "Las tablas de plazos requieren aval externo", TipoParametro.Booleano, "false",
            "Activo: una propuesta aprobada por el comité no rige hasta registrar la resolución del ente rector externo (comisión nacional de selección y eliminación).", publico: true),
        P(ClavesParametro.SolicitudesPlazoInformacion, "Transparencia", 1, "Plazo de las solicitudes de información pública (días hábiles)", TipoParametro.Entero, "10",
            "Fundamento: Ley 10554 (Ley Marco de Acceso a la Información Pública) y art. 30 de la Constitución: máximo 10 días hábiles. Se cuenta sin sábados, domingos ni los días no hábiles registrados.",
            min: 1, max: 10, publico: true),
        P(ClavesParametro.SolicitudesPlazoPeticion, "Transparencia", 2, "Plazo del derecho de petición (días hábiles)", TipoParametro.Entero, "10",
            "Fundamento: Ley 9097 (Regulación del Derecho de Petición) y art. 27 de la Constitución: máximo 10 días hábiles.", min: 1, max: 10, publico: true),
        P(ClavesParametro.SolicitudesPlazoDatos, "Transparencia", 3, "Plazo de las solicitudes sobre datos personales (días hábiles)", TipoParametro.Entero, "5",
            "Acceso, rectificación, cancelación u oposición sobre los datos personales de quien lo pide. Fundamento: Ley 8968 y su reglamento (Decreto 37554-JP): máximo 5 días hábiles.",
            min: 1, max: 5, publico: true),
        P(ClavesParametro.SolicitudesProrrogaMaxima, "Transparencia", 4, "Prórroga máxima (días hábiles)", TipoParametro.Entero, "10",
            "Una sola prórroga, motivada y comunicada a la persona antes del vencimiento. En información pública nunca pasa de un mes desde que empezó a correr el plazo (Ley 10554); el sistema lo controla. 0 = no se admite prórroga.",
            min: 0, max: 20, publico: true),
        P(ClavesParametro.SolicitudesAvisoDias, "Transparencia", 5, "Avisar con días hábiles de anticipación", TipoParametro.Entero, "2",
            "Las solicitudes que vencen dentro de este margen aparecen como por vencer.", min: 0, max: 20, publico: true),
        P(ClavesParametro.PrefijoSolicitud, "Transparencia", 6, "Prefijo de las solicitudes", TipoParametro.Texto, "SOL", "Ejemplo: SOL-2026-0001.", max: 10),
        P(ClavesParametro.PortalAdjuntosDias, "Transparencia", 7, "Borrar los adjuntos del portal (días después de cerrar)", TipoParametro.Entero, "0",
            "Lo que la persona adjuntó al presentar en el portal se borra cuando la solicitud lleva estos días cerrada (atendida, rechazada o desistida). " +
            "0 = no se borra. Antes de activarlo, confirme con el archivo central que esos adjuntos no deben conservarse.", min: 0, max: 3650),
        P(ClavesParametro.EliminacionRequiereAval, "Archivo", 6, "La eliminación requiere aval externo", TipoParametro.Booleano, "true",
            "Activo: antes de ejecutar un acta de eliminación se registra la resolución de la Comisión Nacional de Selección y Eliminación de Documentos (entidad, número, fecha y documento). " +
            "Fundamento: Ley 7202 del Sistema Nacional de Archivos, art. 33, y su reglamento: ninguna institución pública elimina documentos sin la autorización de la CNSED.", publico: true),
        P(ClavesParametro.CitasHabilitadas, "Citas de ventanilla", 1, "Citas para la ventanilla en el portal", TipoParametro.Booleano, "false",
            "Activo: el portal ofrece reservar una cita para la ventanilla. La persona recibe la confirmación y un recordatorio el día antes.", publico: true),
        P(ClavesParametro.CitasHorario, "Citas de ventanilla", 2, "Horario de atención", TipoParametro.Texto, "08:00-12:00,13:00-16:00",
            "Franjas de días hábiles separadas por comas (HH:mm-HH:mm). Los sábados, domingos y feriados no hay citas.", max: 200),
        P(ClavesParametro.CitasMinutos, "Citas de ventanilla", 3, "Minutos por cita", TipoParametro.Entero, "20", "Duración de cada espacio.", min: 5, max: 240),
        P(ClavesParametro.CitasCupos, "Citas de ventanilla", 4, "Citas simultáneas", TipoParametro.Entero, "1", "Cuántas personas se atienden a la vez (ventanillas).", min: 1, max: 50),
        P(ClavesParametro.CitasDias, "Citas de ventanilla", 5, "Días de anticipación", TipoParametro.Entero, "20", "Hasta cuántos días hábiles adelante se puede reservar.", min: 1, max: 90),
        P(ClavesParametro.CitasMotivos, "Citas de ventanilla", 6, "Motivos", TipoParametro.Texto, "Entregar documentos|Consultar un trámite|Retirar documentos|Otro",
            "Opciones que elige la persona, separadas por «|».", max: 500, publico: true),
        P(ClavesParametro.PapeleraDias, "Seguridad", 31, "Días para recuperar lo anulado o descartado (papelera)", TipoParametro.Entero, "30",
            "Durante este plazo se puede restaurar un documento anulado o un borrador descartado desde la papelera. 0 = no se puede recuperar. " +
            "Pasado el plazo el documento sigue archivado como anulado (nunca se borra).", min: 0, max: 365),
        P(ClavesParametro.ScimIdentificacion, "Seguridad", 32, "Tomar la cédula del directorio (SCIM)", TipoParametro.Booleano, "false",
            "Toma la identificación del atributo employeeNumber (extensión enterprise) que envía el directorio. Solo se llena en cuentas sin identificación y si la cédula no es de otra cuenta; nunca reemplaza una existente. Actívelo solo si su directorio guarda ahí la cédula."),
        P(ClavesParametro.ScimRolPorDefecto, "Seguridad", 30, "Rol de las cuentas aprovisionadas por el directorio (SCIM)", TipoParametro.Texto, "colaborador", "Código del rol que reciben las cuentas nuevas que crea el directorio; vacío = sin rol.", max: 60),
        P(ClavesParametro.FirmaDigitalHabilitada, "Firma digital", 1, "Firma digital certificada", TipoParametro.Booleano, "false", "Permite firmar PDF con el certificado de firma de la persona (PAdES B-LTA) mediante el agente de escritorio. Requiere el servicio de firma.", publico: true),
        P(ClavesParametro.FirmaDigitalIngreso, "Firma digital", 2, "Ingresar con firma digital", TipoParametro.Booleano, "false", "Muestra el ingreso con el certificado de autenticación. La identificación del certificado debe coincidir con la de exactamente una cuenta activa.", publico: true),
        P(ClavesParametro.FirmaDigitalAvisoIngreso, "Firma digital", 9, "Avisar por correo cada ingreso con firma", TipoParametro.Booleano, "true", "Cada ingreso con firma digital genera un aviso de seguridad a la persona, por correo aunque haya desactivado los avisos por correo, con la fecha, la hora y la dirección IP. Requiere el envío de correo habilitado."),
        P(ClavesParametro.FirmaDigitalRemota, "Firma digital", 8, "Firma remota (proveedor CSC)", TipoParametro.Booleano, "false", "Firma con un certificado custodiado por un proveedor autorizado (API del Cloud Signature Consortium). El proveedor pide el PIN u OTP en su propia página. Se configura en Integraciones.", publico: true),
        P(ClavesParametro.FirmaDigitalConfirmacionReforzada, "Firma digital", 7, "Confirmar con tarjeta los cambios sensibles", TipoParametro.Booleano, "false", "Cambiar la identificación de una persona, dar roles que administran el sistema o modificar integraciones exige volver a pasar la tarjeta de quien hace el cambio."),
        P(ClavesParametro.FirmaDigitalMinutosSesion, "Firma digital", 3, "Vigencia de la solicitud al agente (minutos)", TipoParametro.Entero, "5", "Tiempo para completar la firma o el ingreso en el agente.", min: 1, max: 30),
        P(ClavesParametro.MarcaAgua, "Documentos", 20, "Marca de agua en las descargas de PDF", TipoParametro.Lista, "Ninguna", "Agrega a la copia quién la descargó, cuándo y desde dónde. Los PDF con firma digital se entregan sin marca para no invalidar la firma.", opciones: "Ninguna|Confidenciales|Todas"),
        P(ClavesParametro.PortalActivo, "Portal de consulta", 1, "Portal público del archivo histórico", TipoParametro.Booleano, "false", "Publica en /consulta las descripciones marcadas como públicas (sin necesidad de cuenta)."),
        P(ClavesParametro.PortalTitulo, "Portal de consulta", 2, "Título del portal", TipoParametro.Texto, "Archivo histórico", "Nombre que ve el público."),
        P(ClavesParametro.PortalPresentacion, "Portal de consulta", 3, "Presentación", TipoParametro.Texto, "Consulte las descripciones del archivo histórico: el fondo, sus series y los expedientes de conservación permanente.", "Texto de bienvenida del portal."),
        P(ClavesParametro.CodigoPais, "Portal de consulta", 4, "Código de país (ISO 3166)", TipoParametro.Texto, "CR", "Primera parte del código de referencia ISAD(G) 3.1.1."),
        P(ClavesParametro.CodigoInstitucion, "Portal de consulta", 5, "Código de la institución", TipoParametro.Texto, "EMP", "Identificador del archivo en el código de referencia (por ejemplo, el asignado por el Archivo Nacional)."),
        P(ClavesParametro.PreservacionVerificar, "Preservación digital", 1, "Verificación periódica de integridad", TipoParametro.Booleano, "true", "Cada noche se descifra y se comprueba la huella de una parte de los archivos; avisa si alguno cambió."),
        P(ClavesParametro.PreservacionMigrarAuto, "Preservación digital", 9, "Migrar a PDF/A automáticamente", TipoParametro.Booleano, "true",
            "Cada día convierte a PDF/A, como versión nueva y conservando el original, los archivos de oficina (Word, Excel, PowerPoint, RTF, ODF) en formato en riesgo o desconocido " +
            "de lo que está en el archivo central o histórico, y los cerrados de gestión (Política de Formatos de la DGAN). Necesita el servidor de documentos."),
        P(ClavesParametro.PreservacionCicloDias, "Preservación digital", 2, "Ciclo de verificación (días)", TipoParametro.Entero, "90", "Todos los archivos se verifican al menos una vez en este plazo.", min: 1, max: 730),
        P(ClavesParametro.PreservacionHora, "Preservación digital", 3, "Hora de la verificación", TipoParametro.Entero, "2", "Hora local en que corre la verificación diaria (0 a 23).", min: 0, max: 23),
        P(ClavesParametro.PreservacionInstitucion, "Preservación digital", 4, "Institución receptora", TipoParametro.Texto, "Archivo Nacional", "A quién se entregan los expedientes de conservación permanente."),
        P(ClavesParametro.FirmaDigitalExigirSello, "Firma digital", 5, "Exigir sello de tiempo en cada firma", TipoParametro.Booleano, "true",
            "Activo: una firma sin sello de tiempo de una TSA (en Costa Rica, la del BCCR) se rechaza. Lo exige la Política de Formatos Oficiales del MICITT (PAdES LTV, XAdES-X-L, CAdES-X-L)."),
        P(ClavesParametro.FirmaDigitalDiasResellado, "Firma digital", 4, "Margen para volver a sellar (días)", TipoParametro.Entero, "180", "Se vuelve a sellar (B-LTA) cuando el último sello vence dentro de este margen.", min: 7, max: 1825),
        P(ClavesParametro.FirmaDigitalMostrarIdentificacion, "Firma digital", 5, "Mostrar la identificación completa en la verificación pública", TipoParametro.Booleano, "false", "Por omisión solo se muestran los tres últimos dígitos (datos personales)."),
        P(ClavesParametro.RubricaIngreso, "Firma digital", 10, "Ingresar con firma digital (RÚBRICA)", TipoParametro.Booleano, "false", "Muestra «Ingresar con firma digital» en el acceso: la persona se identifica con su tarjeta en RÚBRICA y entra a la cuenta cuya identificación coincide con su cédula. Se configura en Integraciones › RÚBRICA.", publico: true),
        P(ClavesParametro.RubricaFirma, "Firma digital", 11, "Firmar documentos con RÚBRICA", TipoParametro.Booleano, "false", "Permite firmar versiones PDF con la tarjeta de firma digital en RÚBRICA. El PDF firmado vuelve solo y se guarda como versión nueva.", publico: true),
        P(ClavesParametro.RubricaPortal, "Firma digital", 13, "Ingresar al portal ciudadano con firma digital (RÚBRICA)", TipoParametro.Booleano, "false", "Muestra «Ingresar con Firma Digital» en el portal: la persona se identifica con su tarjeta en RÚBRICA. La primera vez vincula la firma a su cuenta (o crea una); después entra solo con la tarjeta. En RÚBRICA, la aplicación debe tener registrada la dirección de retorno …/api/ciudadano/firma/retorno.", publico: true),
        P(ClavesParametro.IngresoSoloFirmaDigital, "Firma digital", 12, "Ingreso solo con firma digital", TipoParametro.Booleano, "false", "Desactiva el ingreso con contraseña y con otros proveedores de identidad: solo se entra con firma digital. Las cuentas con el rol Administrador conservan la contraseña como acceso de emergencia (queda en la bitácora con severidad alta).", publico: true),
        P(ClavesParametro.IngresoFirmaRoles, "Firma digital", 14, "Exigir firma digital a estos roles", TipoParametro.Texto, "",
            "Códigos de rol separados por coma (por ejemplo «jefatura,asistente»). Quien tenga alguno solo entra con firma digital, aunque «Ingreso solo con firma digital» esté apagado. Vacío = a nadie por rol.", max: 500),
        P(ClavesParametro.IngresoFirmaUnidades, "Firma digital", 15, "Exigir firma digital a estas unidades", TipoParametro.Texto, "",
            "Códigos de unidad separados por coma. Cuenta la unidad principal y las adicionales. Vacío = a nadie por unidad.", max: 500),
        P(ClavesParametro.IngresoFirmaDesde, "Firma digital", 16, "Fecha desde la que se exige la firma (AAAA-MM-DD)", TipoParametro.Texto, "",
            "Antes de esa fecha, quien entra con contraseña y le tocará la firma recibe un aviso con el día del cambio. Vacío = se exige desde ya. Aplica a los roles y unidades de arriba; «Ingreso solo con firma digital» rige desde que se activa.", max: 10),
        P(ClavesParametro.FirmaDigitalVersionAgente, "Firma digital", 6, "Versión mínima del agente", TipoParametro.Texto, "1.0.0", "El agente informa su versión; las anteriores deben actualizarse.", max: 20),
        P(ClavesParametro.BusquedaOcr, "Búsqueda", 3, "Reconocer texto en imágenes (OCR)", TipoParametro.Booleano, "true", "Requiere Tesseract en el servidor (incluido en la imagen Docker)."),

        P(ClavesParametro.FilasPorPagina, "Interfaz", 1, "Filas por página", TipoParametro.Lista, "25", opciones: "10|25|50|100", publico: true),
        P(ClavesParametro.FormatoFecha, "Interfaz", 2, "Formato de fecha", TipoParametro.Lista, "dd/MM/yyyy", opciones: "dd/MM/yyyy|yyyy-MM-dd|MM/dd/yyyy", publico: true),
        P(ClavesParametro.ResumenIngreso, "Interfaz", 3, "Resumen al ingresar", TipoParametro.Lista, "novedades",
            "Ventana con los avisos nuevos y los pendientes de cada persona. «novedades»: solo si hay algo nuevo o vencido; «siempre»: en cada ingreso; «nunca»: no se muestra (sigue disponible desde la campana).",
            opciones: "novedades|siempre|nunca", publico: true),
        P(ClavesParametro.AltaCompletada, "General", 90, "Alta de la institución", TipoParametro.Texto, null,
            "Fecha en que se aplicó el asistente de alta (estructura, cuadro, plantillas y usuarios). La escribe el asistente.", max: 40, publico: true, editable: false),
        P(ClavesParametro.TeamsWebhook, "Microsoft 365", 1, "Canal de Teams para avisos", TipoParametro.Url, null,
            "Dirección del webhook entrante (flujo de Power Automate «Publicar en un canal cuando se reciba una solicitud de webhook» o conector de Teams). Vacío: no se publica en Teams.", max: 500),
        P(ClavesParametro.TeamsAvisos, "Microsoft 365", 2, "Avisos que se publican en Teams", TipoParametro.Lista, "vencidos",
            "«vencidos»: solo tareas y solicitudes vencidas y alertas de seguridad; «todos»: también tareas nuevas; «ninguno»: desactivado.", opciones: "vencidos|todos|ninguno"),
    ];

    private async Task ParametrosAsync(CancellationToken ct)
    {
        // Los nuevos se agregan; en los existentes se actualiza la descripción (nombre, ayuda, opciones, límites), nunca el valor.
        var existentes = await db.Parametros.ToDictionaryAsync(p => p.Clave, ct);
        foreach (var b in ParametrosBase())
        {
            if (!existentes.TryGetValue(b.Clave, out var e)) { db.Parametros.Add(b); continue; }
            if (e.Nombre != b.Nombre) e.Nombre = b.Nombre;
            if (e.Grupo != b.Grupo) e.Grupo = b.Grupo;
            if (e.Orden != b.Orden) e.Orden = b.Orden;
            if (e.Descripcion != b.Descripcion) e.Descripcion = b.Descripcion;
            if (e.Opciones != b.Opciones) e.Opciones = b.Opciones;
            if (e.Minimo != b.Minimo) e.Minimo = b.Minimo;
            if (e.Maximo != b.Maximo) e.Maximo = b.Maximo;
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task CatalogosAsync(CancellationToken ct)
    {
        (string cat, string cod, string nom, string? color)[] base_ =
        [
            ("nivel_acceso", "PUB", "Público", "#16a34a"),
            ("nivel_acceso", "INT", "Uso interno", "#1e4fd8"),
            ("nivel_acceso", "CON", "Confidencial", "#d97706"),
            ("nivel_acceso", "RES", "Restringido", "#dc2626"),
            ("tipo_documental", "OFI", "Oficio", null),
            ("tipo_documental", "MEM", "Memorando", null),
            ("tipo_documental", "CON", "Contrato", null),
            ("tipo_documental", "ACT", "Acta", null),
            ("tipo_documental", "MIN", "Minuta de reunión", null),
            ("tipo_documental", "INF", "Informe", null),
            ("tipo_documental", "FAC", "Factura", null),
            ("tipo_documental", "IDX", "Índice de expediente", null),
            ("tipo_documental", "VPU", "Versión pública", null),
            ("soporte", "ELE", "Electrónico", null),
            ("soporte", "FIS", "Físico", null),
            ("soporte", "HIB", "Híbrido", null),
            ("canal_recepcion", "VEN", "Ventanilla", null),
            ("canal_recepcion", "COR", "Correo electrónico", null),
            ("canal_recepcion", "POR", "Portal externo", null),
            ("canal_recepcion", "MEN", "Mensajería", null),
            ("canal_recepcion", "API", "Sistema conectado (API)", null),
            ("tipo_documental", "COR", "Correo electrónico", null),
            ("tipo_documental", "ANX", "Anexo", null),
            ("tipo_documental", "CNV", "Convocatoria", null),
            ("tipo_documental", "CER", "Certificación", null),
            ("tipo_documental", "LIB", "Razón de libro legal", null),
            ("tipo_documental", "GRA", "Grabación de sesión", null),
        ];
        var existentes = await db.Catalogos.Select(c => c.Catalogo + "/" + c.Codigo).ToListAsync(ct);
        var orden = 0;
        foreach (var (cat, cod, nom, color) in base_)
        {
            orden++;
            if (existentes.Contains(cat + "/" + cod)) continue;
            db.Catalogos.Add(new ElementoCatalogo { Catalogo = cat, Codigo = cod, Nombre = nom, Color = color, Orden = orden });
        }
        // Listas que antes estaban fijas en la interfaz: se siembran una vez y luego se mantienen en Parametrización › Catálogos.
        // Los del sistema siempre tienen todos sus códigos; los editables solo se siembran si el catálogo aún no existe,
        // para no reponer valores que la organización eliminó.
        var conValores = existentes.Select(x => x[..x.IndexOf('/')]).ToHashSet();
        foreach (var d in CatalogosSistema.Todos.Where(d => d.Sistema || !conValores.Contains(d.Catalogo)))
            for (var i = 0; i < d.Valores.Length; i++)
            {
                var v = d.Valores[i];
                if (existentes.Contains(d.Catalogo + "/" + v.Codigo)) continue;
                db.Catalogos.Add(new ElementoCatalogo { Catalogo = d.Catalogo, Codigo = v.Codigo, Nombre = v.Nombre, Color = v.Color, Descripcion = v.Descripcion, Orden = i + 1 });
            }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Cuadro de clasificación inicial (solo si está vacío). Las series conservan los códigos del antiguo catálogo
    /// «serie_documental», así los expedientes existentes quedan clasificados; las que la empresa agregó se importan.
    /// </summary>
    private async Task CuadroAsync(CancellationToken ct)
    {
        if (await db.Clasificacion.AnyAsync(ct)) return;
        var unidades = await db.Unidades.ToDictionaryAsync(u => u.Codigo, u => u.Id, ct);
        Guid? U(string c) => unidades.TryGetValue(c, out var id) ? id : null;
        var orden = 0;
        NodoClasificacion N(string codigo, string nombre, TipoNodoClasificacion tipo, NodoClasificacion? padre = null, int gestion = 0, int central = 0,
            DisposicionFinal disp = DisposicionFinal.Conservacion, string nivel = NivelesAcceso.Interno, string? unidad = null, string? justificacion = null)
        {
            var n = new NodoClasificacion
            {
                Codigo = codigo, Nombre = nombre, Tipo = tipo, PadreId = padre?.Id, UnidadId = unidad is null ? padre?.UnidadId : U(unidad),
                PlazoGestionAnios = gestion, PlazoCentralAnios = central, Disposicion = disp, NivelAccesoSugerido = nivel, Justificacion = justificacion, Orden = ++orden,
            };
            db.Clasificacion.Add(n);
            return n;
        }
        var dir = N("DIR", "Dirección y órganos colegiados", TipoNodoClasificacion.Seccion, unidad: "GG");
        var adm = N("ADM", "Administración general", TipoNodoClasificacion.Seccion, unidad: "GG");
        var jur = N("JUR", "Gestión jurídica", TipoNodoClasificacion.Seccion, unidad: "LEG");
        var fin = N("FIN", "Gestión financiera", TipoNodoClasificacion.Seccion, unidad: "FIN");
        var thu = N("THU", "Talento humano", TipoNodoClasificacion.Seccion);
        N("ACTA", "Actas de órganos colegiados", TipoNodoClasificacion.Serie, dir, 5, 10, DisposicionFinal.Conservacion, justificacion: "Valor histórico y legal permanente.");
        N("CORR", "Correspondencia", TipoNodoClasificacion.Serie, adm, 2, 3, DisposicionFinal.Seleccion, justificacion: "Valor administrativo; se conserva una muestra representativa.");
        N("CONT", "Contratos", TipoNodoClasificacion.Serie, jur, 5, 10, DisposicionFinal.Seleccion, NivelesAcceso.Confidencial, justificacion: "Plazo de prescripción de obligaciones contractuales.");
        N("LEGA", "Asuntos legales", TipoNodoClasificacion.Serie, jur, 5, 15, DisposicionFinal.Conservacion, NivelesAcceso.Confidencial);
        var fina = N("FINA", "Documentos financieros", TipoNodoClasificacion.Serie, fin, 5, 5, DisposicionFinal.Eliminacion, justificacion: "Plazo de prescripción fiscal.");
        N("FINA.01", "Facturas y comprobantes", TipoNodoClasificacion.Subserie, fina, 5, 5, DisposicionFinal.Eliminacion);
        N("FINA.02", "Presupuestos y liquidaciones", TipoNodoClasificacion.Subserie, fina, 5, 10, DisposicionFinal.Conservacion);
        N("RRHH", "Expedientes de personal", TipoNodoClasificacion.Serie, thu, 5, 45, DisposicionFinal.Seleccion, NivelesAcceso.Confidencial, justificacion: "Derechos laborales y de pensión.");

        var existentes = new HashSet<string>(["DIR", "ADM", "JUR", "FIN", "THU", "ACTA", "CORR", "CONT", "LEGA", "FINA", "FINA.01", "FINA.02", "RRHH"]);
        var importar = await db.Catalogos.Where(c => c.Catalogo == "serie_documental" && c.Activo).OrderBy(c => c.Orden).ToListAsync(ct);
        foreach (var c in importar.Where(c => !existentes.Contains(c.Codigo)))
            N(c.Codigo, c.Nombre, TipoNodoClasificacion.Serie, adm, 2, 3, DisposicionFinal.Conservacion);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Plantilla de la minuta de reunión (se siembra una vez, también en bases existentes). Su texto ordena los bloques que el
    /// sistema llena al pasar la propuesta al documento; la organización la ajusta en Tipos documentales › Plantillas.
    /// </summary>
    private async Task PlantillaMinutaAsync(CancellationToken ct)
    {
        if (await db.Plantillas.AnyAsync(p => p.TipoDocumental == "MIN", ct)) return;
        db.Plantillas.Add(new Plantilla
        {
            Codigo = "MINUTA", Nombre = "Minuta de reunión", TipoDocumental = "MIN", Predeterminada = true,
            Descripcion = "Minuta de una reunión grabada o transcrita: participantes, agenda, desarrollo y acuerdos con responsable y plazo.",
            Cuerpo = ModeloMinuta,
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Igual que <c>ActasReunionApi.ModeloPredeterminado</c> (la API no es visible desde aquí).</summary>
    public const string ModeloMinuta = """
        **MINUTA DE REUNIÓN {{consecutivo}}**

        {{lugar}}, {{fecha}}

        **De:** {{remitente}}

        **Asunto:** {{asunto}}

        {{minuta_datos}}

        **Participantes**

        {{minuta_participantes}}

        **Agenda**

        {{minuta_agenda}}

        **Resumen**

        {{minuta_resumen}}

        **Desarrollo**

        {{minuta_desarrollo}}

        **Acuerdos**

        {{minuta_acuerdos}}

        **Temas pendientes**

        {{minuta_pendientes}}

        {{minuta_cierre}}
        """;

    /// <summary>Plantillas iniciales de redacción (solo si no hay ninguna).</summary>
    private async Task PlantillasAsync(CancellationToken ct)
    {
        if (await db.Plantillas.AnyAsync(ct)) return;
        db.Plantillas.AddRange(
            new Plantilla
            {
                Codigo = "OFICIO", Nombre = "Oficio", TipoDocumental = "OFI", Descripcion = "Comunicación formal dirigida a personas u organizaciones externas.",
                AsuntoSugerido = "", Cuerpo = """
                    {{lugar}}, {{fecha}}

                    {{destinatario}}

                    Estimado(a) señor(a):

                    Reciba un cordial saludo. Por este medio me permito comunicarle lo siguiente:

                    [Desarrolle aquí el contenido del oficio.]

                    Sin otro particular, se despide atentamente,
                    """,
            },
            new Plantilla
            {
                Codigo = "MEMORANDO", Nombre = "Memorando", TipoDocumental = "MEM", Descripcion = "Comunicación interna entre unidades.",
                Cuerpo = """
                    PARA: {{destinatario}}
                    DE: {{de}}
                    FECHA: {{fecha}}

                    [Desarrolle aquí el contenido del memorando.]

                    - Punto 1
                    - Punto 2
                    """,
            },
            new Plantilla
            {
                Codigo = "ACTA", Nombre = "Acta de reunión", TipoDocumental = "ACT", Descripcion = "Registro de acuerdos de una reunión.",
                Cuerpo = """
                    En {{lugar}}, a las [hora] del {{fecha}}, se reúnen las siguientes personas:

                    - [Nombre y cargo]

                    **Agenda**

                    - [Tema]

                    **Acuerdos**

                    - [Acuerdo, responsable y plazo]
                    """,
            });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Grupos del menú, en el orden en que se muestran (por tareas, como los sistemas de gestión documental empresariales).</summary>
    public static class GruposMenu
    {
        public const string Trabajo = "Mi trabajo";
        public const string Produccion = "Producción documental";
        public const string Consulta = "Consulta y análisis";
        public const string Archivo = "Gestión de archivo";
        public const string Transparencia = "Transparencia";
        public const string Seguridad = "Seguridad y cumplimiento";
        public const string Administracion = "Administración";
        public const string Cuenta = "Mi cuenta";
    }

    public static readonly (string Codigo, string Titulo, string Grupo, string Ruta, string Icono, string? Permiso, bool EnConstruccion)[] MenuBase =
    [
        ("inicio", "Inicio", GruposMenu.Trabajo, "/inicio", "house", null, false),
        ("bandeja", "Mi bandeja", GruposMenu.Trabajo, "/bandeja", "inbox", Permisos.DocumentosVer, false),
        ("tareas", "Tareas de flujo", GruposMenu.Trabajo, "/tareas", "list-checks", Permisos.DocumentosVer, false),
        ("reasignar", "Reasignar trámites", GruposMenu.Trabajo, "/reasignar", "arrow-right-left", Permisos.DocumentosUnidad, false),
        ("calendario", "Calendario de vencimientos", GruposMenu.Trabajo, "/calendario", "calendar-days", Permisos.DocumentosVer, false),
        ("papelera", "Papelera", GruposMenu.Trabajo, "/papelera", "trash-2", $"{Permisos.DocumentosCrear}|{Permisos.DocumentosBorrar}|{Permisos.PapeleraAdministrar}", false),
        ("suplencias", "Suplencias", GruposMenu.Trabajo, "/suplencias", "user-check", Permisos.DocumentosVer + "|" + Permisos.UsuariosGestionar, false),
        ("redactar", "Redactar documento", GruposMenu.Produccion, "/redactar", "pen-line", Permisos.DocumentosCrear, false),
        ("captura", "Registrar documento", GruposMenu.Produccion, "/captura", "file-plus-2", Permisos.DocumentosCrear, false),
        ("recepcion", "Recepción y distribución", GruposMenu.Produccion, "/recepcion", "mail-plus", Permisos.RecepcionGestionar, false),
        ("citas", "Citas de ventanilla", GruposMenu.Produccion, "/citas", "calendar-clock", Permisos.RecepcionGestionar, false),
        ("digitalizacion", "Digitalización", GruposMenu.Produccion, "/digitalizacion", "scan-line", Permisos.DigitalizacionGestionar + "|" + Permisos.DigitalizacionControlar, false),
        ("buscar", "Documentos", GruposMenu.Consulta, "/buscar", "search", Permisos.DocumentosVer, false),
        ("explorador", "Explorador de la unidad", GruposMenu.Consulta, "/explorador", "folder-tree", Permisos.DocumentosUnidad, false),
        ("expedientes", "Expedientes", GruposMenu.Consulta, "/expedientes", "folder-open", Permisos.ExpedientesVer, false),
        ("busqueda_ia", "Búsqueda inteligente", GruposMenu.Consulta, "/busqueda-inteligente", "sparkles", Permisos.DocumentosVer, false),
        ("tablero", "Tablero de gestión", GruposMenu.Consulta, "/tablero", "gauge", Permisos.ReportesVer, false),
        ("reportes", "Reportes e indicadores", GruposMenu.Consulta, "/reportes", "chart-column", Permisos.ReportesVer, false),
        ("acuerdos", "Control de acuerdos", GruposMenu.Trabajo, "/acuerdos", "gavel", Permisos.AcuerdosVer, false),
        ("sesiones_actas", "Sesiones y actas", GruposMenu.Trabajo, "/acuerdos/sesiones", "scroll-text", Permisos.AcuerdosVer, false),
        ("cumplimiento", "Tablero de cumplimiento", GruposMenu.Consulta, "/cumplimiento", "shield-alert", Permisos.ReportesVer, false),
        ("clasificacion", "Cuadro de clasificación", GruposMenu.Archivo, "/clasificacion", "network", Permisos.ExpedientesVer, false),
        ("modelos_expediente", "Expedientes modelo", GruposMenu.Archivo, "/modelos-expediente", "folder-check", Permisos.ClasificacionGestionar, false),
        ("estructura", "Estructura archivística", GruposMenu.Archivo, "/estructura", "folder-tree", Permisos.ExpedientesVer, false),
        ("plazos", "Tablas de plazos", GruposMenu.Archivo, "/plazos", "calendar-clock", Permisos.ClasificacionGestionar + "|" + Permisos.DisposicionAprobar, false),
        ("retencion", "Retención y disposición", GruposMenu.Archivo, "/retencion", "hourglass", Permisos.DisposicionGestionar, false),
        ("congelamientos", "Congelamientos legales", GruposMenu.Archivo, "/congelamientos", "gavel", Permisos.BloqueoLegal + "|" + Permisos.DisposicionGestionar, false),
        ("comite", "Comité de selección", GruposMenu.Archivo, "/comite", "gavel", Permisos.ComiteSecretaria + "|" + Permisos.DisposicionAprobar, false),
        ("transferencias", "Transferencias", GruposMenu.Archivo, "/transferencias", "truck", Permisos.DisposicionGestionar, false),
        ("prestamos", "Préstamos", GruposMenu.Archivo, "/prestamos", "book-open", Permisos.PrestamosSolicitar, false),
        ("archivo_fisico", "Archivo físico", GruposMenu.Archivo, "/archivo-fisico", "archive", Permisos.ExpedientesVer, false),
        ("descripcion", "Descripción archivística", GruposMenu.Archivo, "/descripcion", "book-text", Permisos.DescripcionGestionar, false),
        ("preservacion", "Preservación digital", GruposMenu.Archivo, "/preservacion", "shield-check", Permisos.PreservacionGestionar, false),
        ("solicitudes", "Solicitudes de información", GruposMenu.Transparencia, "/solicitudes", "message-square-text", Permisos.SolicitudesGestionar + "|" + Permisos.SolicitudesAtender, false),
        ("tramites_portal", "Trámites del portal", GruposMenu.Transparencia, "/tramites-portal", "list-checks", Permisos.SolicitudesGestionar, false),
        ("accesos_municipales", "Accesos de municipalidades", GruposMenu.Transparencia, "/accesos-municipales", "landmark", Permisos.ExpedientesVer + "|" + Permisos.SolicitudesGestionar, false),
        ("permisos_entes", "Permisos de entes externos", GruposMenu.Transparencia, "/permisos-entes", "building-2", Permisos.ExpedientesVer + "|" + Permisos.SolicitudesGestionar, false),
        ("usuarios", "Usuarios", GruposMenu.Seguridad, "/usuarios", "users", Permisos.UsuariosVer, false),
        ("ingreso_firma", "Ingreso con firma digital", GruposMenu.Seguridad, "/ingreso-firma", "fingerprint", Permisos.ParametrosGestionar + "|" + Permisos.UsuariosGestionar, false),
        ("roles", "Roles y segregación", GruposMenu.Seguridad, "/roles", "shield-half", Permisos.RolesVer, false),
        ("accesos_tipo", "Accesos por tipo documental", GruposMenu.Seguridad, "/accesos-tipo", "key-round", Permisos.AccesosGestionarTodos + "|" + Permisos.RolesGestionar, false),
        ("bitacora", "Bitácora y auditoría", GruposMenu.Seguridad, "/bitacora", "scroll-text", Permisos.BitacoraVer, false),
        ("correos", "Correos enviados", GruposMenu.Seguridad, "/correos", "mails", Permisos.ParametrosGestionar + "|" + Permisos.BitacoraVer, false),
        ("almacenamiento", "Almacenamiento y cifrado", GruposMenu.Seguridad, "/almacenamiento", "hard-drive", Permisos.AlmacenamientoVer, false),
        ("preparacion", "Preparación para producción", GruposMenu.Seguridad, "/preparacion", "badge-check", Permisos.ParametrosGestionar, false),
        ("organos", "Órganos colegiados", GruposMenu.Administracion, "/acuerdos/organos", "landmark", Permisos.AcuerdosAdministrar + "|" + Permisos.AcuerdosRegistrar, false),
        ("alta", "Alta de la institución", GruposMenu.Administracion, "/alta", "rocket", Permisos.ParametrosGestionar, false),
        ("parametros", "Parametrización", GruposMenu.Administracion, "/parametros", "sliders-horizontal", Permisos.ParametrosVer, false),
        ("plantillas", "Plantillas", GruposMenu.Administracion, "/plantillas", "file-text", Permisos.PlantillasGestionar, false),
        ("plantillas_notificacion", "Plantillas de notificación", GruposMenu.Administracion, "/plantillas-notificacion", "mail-check", Permisos.ParametrosVer, false),
        // Ficha única de cada tipo documental: datos generales, datos propios, plantillas y accesos.
        ("campos_tipo_documental", "Tipos documentales", GruposMenu.Administracion, "/tipos-documentales", "list-checks", Permisos.ParametrosVer + "|" + Permisos.PlantillasGestionar + "|" + Permisos.CatalogosGestionar, false),
        ("privacidad", "Datos personales", GruposMenu.Transparencia, "/privacidad", "shield-check", Permisos.PrivacidadGestionar, false),
        ("flujos", "Flujos de trabajo", GruposMenu.Administracion, "/flujos", "workflow", Permisos.FlujosGestionar, false),
        ("reglas_distribucion", "Reglas de distribución", GruposMenu.Administracion, "/reglas-distribucion", "signpost", Permisos.ParametrosGestionar + "|" + Permisos.RecepcionGestionar, false),
        ("buzones", "Buzones de captura", GruposMenu.Administracion, "/buzones", "inbox", Permisos.IntegracionesGestionar, false),
        ("integraciones", "Integraciones", GruposMenu.Administracion, "/integraciones", "plug", Permisos.IntegracionesGestionar, false),
        ("sistemas", "Sistemas conectados", GruposMenu.Administracion, "/sistemas", "key-round", Permisos.IntegracionesGestionar, false),
        ("migracion", "Migración de datos", GruposMenu.Administracion, "/migracion", "folder-input", Permisos.MigracionEjecutar, false),
        ("movil", "Mis pendientes", GruposMenu.Cuenta, "/movil", "smartphone", null, false),
        ("perfil", "Mi perfil", GruposMenu.Cuenta, "/perfil", "circle-user", null, false),
    ];

    /// <summary>Grupo e ícono con que se sembraba cada opción antes de reorganizar el menú: si la empresa no los cambió, se actualizan.</summary>
    private static readonly Dictionary<string, (string Grupo, string Icono)> MenuAnterior = new()
    {
        ["inicio"] = ("Trabajo", "house"), ["redactar"] = ("Trabajo", "pen-line"), ["captura"] = ("Trabajo", "file-plus-2"), ["bandeja"] = ("Trabajo", "inbox"),
        ["recepcion"] = ("Trabajo", "mail-plus"), ["expedientes"] = ("Trabajo", "folder-open"), ["buscar"] = ("Trabajo", "search"),
        ["busqueda_ia"] = ("Trabajo", "sparkles"), ["tareas"] = ("Trabajo", "list-checks"), ["solicitudes"] = ("Trabajo", "message-square-text"),
        ["estructura"] = ("Archivo", "folder-tree"), ["plazos"] = ("Archivo", "calendar-clock"), ["comite"] = ("Archivo", "users"),
        ["transferencias"] = ("Archivo", "archive"), ["clasificacion"] = ("Archivo", "network"), ["retencion"] = ("Archivo", "hourglass"),
        ["prestamos"] = ("Archivo", "book-open"), ["archivo_fisico"] = ("Archivo", "archive"), ["descripcion"] = ("Archivo", "book-open"),
        ["preservacion"] = ("Archivo", "shield-check"), ["digitalizacion"] = ("Archivo", "copy"),
        ["usuarios"] = ("Seguridad y auditoría", "users"), ["roles"] = ("Seguridad y auditoría", "shield-check"),
        ["bitacora"] = ("Seguridad y auditoría", "scroll-text"), ["almacenamiento"] = ("Seguridad y auditoría", "hard-drive"),
        ["parametros"] = ("Administración", "sliders-horizontal"), ["flujos"] = ("Administración", "workflow"), ["plantillas"] = ("Administración", "file-text"),
        ["reportes"] = ("Administración", "chart-column"), ["integraciones"] = ("Administración", "network"), ["sistemas"] = ("Administración", "key-round"),
        ["migracion"] = ("Administración", "folder-input"), ["preparacion"] = ("Administración", "shield-check"), ["perfil"] = ("Mi cuenta", "circle-user"),
    };

    /// <summary>
    /// Niveles por omisión de las dos estructuras y, la primera vez, una estructura orgánica que refleja las unidades
    /// (Fondo › Sección › Subsección). Los expedientes y documentos existentes reciben el área de su unidad; lo que no se
    /// pueda deducir queda pendiente para asignarlo a mano.
    /// </summary>
    /// <summary>Textos institucionales de partida para atender y devolver (solo si aún no hay ninguno).</summary>
    private async Task RespuestasTipoAsync(CancellationToken ct)
    {
        if (await db.RespuestasTipo.AnyAsync(r => r.UsuarioId == null, ct)) return;
        (string Uso, string Titulo, string Texto)[] base_ =
        [
            ("atender", "Leído, sin acciones", "Leído. No requiere acciones de esta unidad."),
            ("atender", "Respondido con oficio", "Se atendió mediante el oficio de respuesta adjunto en el expediente."),
            ("atender", "Trasladado", "Se trasladó a la unidad competente para su atención y se informó al remitente."),
            ("atender", "Para conocimiento", "Se tomó nota para conocimiento de la unidad."),
            ("devolver", "No es competencia", "No corresponde a la competencia de esta unidad. Se sugiere enviarlo a la unidad responsable del tema."),
            ("devolver", "Falta información", "El documento está incompleto: falta información o anexos para poder atenderlo."),
            ("devolver", "Duplicado", "El documento ya fue recibido y se atiende en otro trámite."),
        ];
        var ahora = DateTimeOffset.UtcNow;
        foreach (var (u, t, x) in base_) db.RespuestasTipo.Add(new RespuestaTipo { Uso = u, Titulo = t, Texto = x, CreadoEn = ahora });
        await db.SaveChangesAsync(ct);
    }

    private async Task EstructuraAsync(CancellationToken ct)
    {
        if (!await db.NivelesEstructura.AnyAsync(ct))
        {
            (DimensionProductor D, int O, string N, bool Docs)[] niveles =
            [
                (DimensionProductor.Organica, 1, "Fondo", false), (DimensionProductor.Organica, 2, "Subfondo", false),
                (DimensionProductor.Organica, 3, "Sección", true), (DimensionProductor.Organica, 4, "Subsección", true),
                (DimensionProductor.Procesos, 1, "Macroproceso", false), (DimensionProductor.Procesos, 2, "Proceso", true),
                (DimensionProductor.Procesos, 3, "Subproceso", true), (DimensionProductor.Procesos, 4, "Procedimiento", true),
            ];
            foreach (var (d, o, n, docs) in niveles) db.NivelesEstructura.Add(new NivelEstructura { Dimension = d, Orden = o, Nombre = n, AdmiteDocumentos = docs });
            await db.SaveChangesAsync(ct);
        }
        if (await db.NodosProductores.AnyAsync(n => n.Dimension == DimensionProductor.Organica, ct)) return;
        var nivel = await db.NivelesEstructura.Where(n => n.Dimension == DimensionProductor.Organica).OrderBy(n => n.Orden).ToListAsync(ct);
        var fondo = new NodoProductor { Dimension = DimensionProductor.Organica, NivelId = nivel[0].Id, Codigo = "FONDO", Nombre = "Fondo documental de la organización" };
        db.NodosProductores.Add(fondo);
        var unidades = await db.Unidades.AsNoTracking().OrderBy(u => u.Codigo).ToListAsync(ct);
        var seccion = nivel.First(n => n.AdmiteDocumentos);
        var subseccion = nivel.LastOrDefault(n => n.AdmiteDocumentos && n.Orden > seccion.Orden) ?? seccion;
        var porUnidad = new Dictionary<Guid, NodoProductor>();
        void Crear(Guid? padreUnidad, NodoProductor padreNodo, int profundidad)
        {
            foreach (var u in unidades.Where(x => x.UnidadPadreId == padreUnidad))
            {
                var n = new NodoProductor
                {
                    Dimension = DimensionProductor.Organica, NivelId = profundidad == 0 ? seccion.Id : subseccion.Id, Codigo = u.Codigo, Nombre = u.Nombre,
                    PadreId = padreNodo.Id, UnidadId = u.Id, Activo = u.Activa,
                };
                db.NodosProductores.Add(n);
                porUnidad[u.Id] = n;
                if (profundidad < 6) Crear(u.Id, n, profundidad + 1);
            }
        }
        Crear(null, fondo, 0);
        await db.SaveChangesAsync(ct);
        // Lo existente toma el área de su unidad.
        if (!db.Database.IsRelational())
        {
            // Proveedor en memoria (pruebas): sin actualizaciones masivas ni SQL; se hace con entidades.
            foreach (var e in await db.Expedientes.Where(e => e.AreaProductoraId == null && e.UnidadId != null).ToListAsync(ct))
                if (porUnidad.TryGetValue(e.UnidadId!.Value, out var n)) e.AreaProductoraId = n.Id;
            await db.SaveChangesAsync(ct);
            var areas = await db.Expedientes.Select(e => new { e.Id, e.AreaProductoraId, e.ProcesoProductorId }).ToDictionaryAsync(e => e.Id, ct);
            foreach (var d in await db.Documentos.Where(d => d.AreaProductoraId == null).ToListAsync(ct))
            {
                if (d.ExpedienteId is { } ex && areas.TryGetValue(ex, out var x)) { d.AreaProductoraId = x.AreaProductoraId; d.ProcesoProductorId = x.ProcesoProductorId; }
                else if (d.ExpedienteId is null && d.UnidadId is { } u && porUnidad.TryGetValue(u, out var n)) d.AreaProductoraId = n.Id;
            }
            await db.SaveChangesAsync(ct);
            return;
        }
        foreach (var (unidad, nodo) in porUnidad)
        {
            await db.Expedientes.Where(e => e.AreaProductoraId == null && e.UnidadId == unidad).ExecuteUpdateAsync(s => s.SetProperty(e => e.AreaProductoraId, nodo.Id), ct);
            await db.Documentos.Where(d => d.AreaProductoraId == null && d.ExpedienteId == null && d.UnidadId == unidad).ExecuteUpdateAsync(s => s.SetProperty(d => d.AreaProductoraId, nodo.Id), ct);
        }
        // Los documentos de un expediente heredan su productor.
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE documentos d SET area_productora_id = e.area_productora_id, proceso_productor_id = e.proceso_productor_id FROM expedientes e WHERE d.expediente_id = e.id AND d.area_productora_id IS NULL",
            ct);
    }

    private async Task MenuAsync(CancellationToken ct)
    {
        var existentes = await db.Menu.ToDictionaryAsync(m => m.Codigo, ct);
        var orden = 0;
        foreach (var (codigo, titulo, grupo, ruta, icono, permiso, enConstruccion) in MenuBase)
        {
            orden += 10;
            if (existentes.TryGetValue(codigo, out var actual))
            {
                // Reorganización del menú: lo que conserva el grupo de siempre pasa al grupo nuevo, con su orden e ícono.
                if (MenuAnterior.TryGetValue(codigo, out var previo) && actual.Grupo == previo.Grupo && previo.Grupo != grupo)
                {
                    actual.Grupo = grupo;
                    actual.Orden = orden;
                    if (actual.Icono == previo.Icono) actual.Icono = icono;
                    if (codigo == "roles" && actual.Titulo == "Roles y permisos") actual.Titulo = titulo;
                    if (codigo == "reportes" && actual.Titulo == "Reportes") actual.Titulo = titulo;
                }
                // «Campos por tipo documental» pasó a ser la ficha de cada tipo: se renombra si conserva el título de siempre.
                if (codigo == "campos_tipo_documental" && actual.Titulo == "Campos por tipo documental") actual.Titulo = titulo;
                // Lo que define el código (ruta y si el módulo ya existe) se sincroniza; lo parametrizado no se toca.
                actual.Ruta = ruta;
                if (actual.EnConstruccion && !enConstruccion) { actual.Permiso = permiso; actual.Icono = icono; }
                actual.EnConstruccion = enConstruccion;
                if (!enConstruccion && actual.Permiso == Permisos.ParametrosGestionar && permiso != actual.Permiso) actual.Permiso = permiso;
                // Opciones que pasaron a admitir varios permisos («a|b»): se amplía si conserva el permiso original.
                if (permiso is not null && permiso.Contains('|') && actual.Permiso == permiso.Split('|')[0]) actual.Permiso = permiso;
                continue;
            }
            db.Menu.Add(new OpcionMenu { Codigo = codigo, Titulo = titulo, Grupo = grupo, Ruta = ruta, Icono = icono, Permiso = permiso, Orden = orden, EnConstruccion = enConstruccion });
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task AdministradorAsync(CancellationToken ct)
    {
        if (await db.Usuarios.AnyAsync(ct)) return;
        var clave = config["Semilla:ContrasenaAdministrador"];
        var generada = string.IsNullOrWhiteSpace(clave);
        if (generada) clave = ServicioContrasenas.Temporal();

        var admin = new Usuario
        {
            NombreUsuario = "admin",
            NombreCompleto = "Administrador del sistema",
            Correo = config["Semilla:CorreoAdministrador"] ?? "admin@empresa.local",
            Cargo = "Administración del SGDI",
            DebeCambiarContrasena = true,
            UnidadId = await db.Unidades.Where(u => u.Codigo == "TI").Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct),
        };
        admin.HashContrasena = contrasenas.Hash(admin, clave!);
        // La primera cuenta configura el sistema y administra las cuentas (no ve contenido ni fiscaliza la bitácora).
        foreach (var codigo in new[] { RolesSistema.Administrador, RolesSistema.Seguridad })
        {
            var rol = await db.Roles.FirstAsync(r => r.Codigo == codigo, ct);
            admin.Roles.Add(new UsuarioRol { UsuarioId = admin.Id, RolId = rol.Id, AsignadoEn = DateTimeOffset.UtcNow });
        }
        db.Usuarios.Add(admin);
        await db.SaveChangesAsync(ct);

        if (generada)
            log.LogWarning("Se creó el usuario «admin» con la contraseña temporal {Clave}. Deberá cambiarla en el primer ingreso.", clave);
        else
            log.LogInformation("Se creó el usuario «admin» con la contraseña de Semilla:ContrasenaAdministrador.");
    }
}
