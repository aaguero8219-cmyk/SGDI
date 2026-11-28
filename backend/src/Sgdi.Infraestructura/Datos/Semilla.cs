using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Sgdi.Dominio.Parametrizacion;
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
        await MenuAsync(ct);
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

    private static readonly (string Codigo, string Nombre, string Descripcion, string[] Permisos)[] RolesBase =
    [
        ("administrador", "Administrador del sistema", "Acceso total a la configuración. Asignar con moderación.", ["*"]),
        ("seguridad", "Oficial de seguridad", "Gestiona usuarios, roles y sesiones; consulta la bitácora.",
            [Permisos.UsuariosVer, Permisos.UsuariosGestionar, Permisos.UsuariosRestablecer, Permisos.SesionesRevocar, Permisos.RolesVer, Permisos.RolesGestionar, Permisos.UnidadesGestionar, Permisos.BitacoraVer]),
        ("auditor", "Auditor", "Consulta y verifica la bitácora y la configuración, sin modificar nada.",
            [Permisos.BitacoraVer, Permisos.BitacoraExportar, Permisos.BitacoraVerificar, Permisos.UsuariosVer, Permisos.RolesVer, Permisos.ParametrosVer]),
        ("gestor_documental", "Gestor documental", "Administra series, catálogos, expedientes y documentos.",
            [Permisos.DocumentosVer, Permisos.DocumentosCrear, Permisos.DocumentosDescargar, Permisos.DocumentosAnular, Permisos.DocumentosConfidenciales,
             Permisos.ExpedientesVer, Permisos.ExpedientesGestionar, Permisos.CatalogosGestionar, Permisos.ParametrosVer, Permisos.AlmacenamientoVer]),
        ("colaborador", "Colaborador", "Registra y consulta documentos de su unidad.",
            [Permisos.DocumentosVer, Permisos.DocumentosCrear, Permisos.DocumentosDescargar, Permisos.ExpedientesVer, Permisos.ExpedientesGestionar]),
    ];

    private async Task RolesAsync(HashSet<string> nuevos, CancellationToken ct)
    {
        var existentes = await db.Roles.Include(r => r.Permisos).ToDictionaryAsync(r => r.Codigo, ct);
        foreach (var (codigo, nombre, desc, permisos) in RolesBase)
        {
            if (existentes.TryGetValue(codigo, out var rol))
            {
                // El administrador siempre conserva todos los permisos. Los demás roles del sistema reciben solo los
                // permisos recién creados que les correspondan: lo que la empresa ya parametrizó no se toca.
                var agregar = codigo == "administrador"
                    ? Permisos.Todos.Select(p => p.Codigo)
                    : permisos.Where(nuevos.Contains);
                foreach (var p in agregar.Where(p => rol.Permisos.All(x => x.PermisoCodigo != p)))
                    rol.Permisos.Add(new RolPermiso { RolId = rol.Id, PermisoCodigo = p });
                continue;
            }
            var nuevo = new Rol { Codigo = codigo, Nombre = nombre, Descripcion = desc, DelSistema = true };
            var lista = permisos is ["*"] ? Permisos.Todos.Select(p => p.Codigo) : permisos;
            nuevo.Permisos = lista.Select(p => new RolPermiso { RolId = nuevo.Id, PermisoCodigo = p }).ToList();
            db.Roles.Add(nuevo);
        }
        await db.SaveChangesAsync(ct);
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

        P(ClavesParametro.ColorPrimario, "Apariencia", 1, "Color primario", TipoParametro.Color, "#1e4fd8", publico: true),
        P(ClavesParametro.ColorSecundario, "Apariencia", 2, "Color de acento", TipoParametro.Color, "#6d4bd8", publico: true),
        P(ClavesParametro.ColorMarino, "Apariencia", 3, "Color de fondo institucional", TipoParametro.Color, "#0b1f4b", "Encabezado del inicio de sesión y degradados.", publico: true),
        P(ClavesParametro.LogoUrl, "Apariencia", 4, "Logotipo (URL)", TipoParametro.Url, null, "Imagen PNG o SVG; vacío usa el monograma.", publico: true),
        P(ClavesParametro.TemaPorDefecto, "Apariencia", 5, "Tema por defecto", TipoParametro.Lista, "sistema", "Cada persona puede cambiarlo en su perfil.", opciones: "sistema|claro|oscuro", publico: true),

        P(ClavesParametro.LongitudMinima, "Seguridad", 1, "Longitud mínima de contraseña", TipoParametro.Entero, "12", min: 8, max: 128),
        P(ClavesParametro.RequiereMayuscula, "Seguridad", 2, "Exigir mayúsculas y minúsculas", TipoParametro.Booleano, "true"),
        P(ClavesParametro.RequiereNumero, "Seguridad", 3, "Exigir números", TipoParametro.Booleano, "true"),
        P(ClavesParametro.RequiereSimbolo, "Seguridad", 4, "Exigir símbolos", TipoParametro.Booleano, "true"),
        P(ClavesParametro.VigenciaContrasenaDias, "Seguridad", 5, "Vigencia de la contraseña (días)", TipoParametro.Entero, "0", "0 = sin vencimiento (recomendación NIST 800-63B si hay MFA).", min: 0, max: 365),
        P(ClavesParametro.IntentosBloqueo, "Seguridad", 6, "Intentos fallidos antes de bloquear", TipoParametro.Entero, "5", min: 3, max: 20),
        P(ClavesParametro.MinutosBloqueo, "Seguridad", 7, "Minutos de bloqueo", TipoParametro.Entero, "15", min: 1, max: 1440),
        P(ClavesParametro.MfaObligatorio, "Seguridad", 8, "Verificación en dos pasos obligatoria", TipoParametro.Booleano, "false", "Si está activo, quien no la tenga deberá configurarla al ingresar."),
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
        P(ClavesParametro.DigitosExpediente, "Documentos", 4, "Dígitos del consecutivo de expedientes", TipoParametro.Entero, "4", min: 3, max: 10),
        P(ClavesParametro.ExigirExpediente, "Documentos", 5, "Exigir expediente al registrar", TipoParametro.Booleano, "false", "Si está activo, todo documento debe pertenecer a un expediente abierto.", publico: true),

        P(ClavesParametro.ProveedorPredeterminado, "Almacenamiento", 1, "Proveedor predeterminado", TipoParametro.Lista, "sistema_archivos", "Dónde se guardan los archivos cifrados de nivel público e interno.", opciones: "sistema_archivos|s3|sharepoint"),
        P(ClavesParametro.ProveedorConfidencial, "Almacenamiento", 2, "Proveedor para confidenciales", TipoParametro.Lista, "", "Vacío = el predeterminado.", opciones: "|sistema_archivos|s3|sharepoint"),
        P(ClavesParametro.ProveedorRestringido, "Almacenamiento", 3, "Proveedor para restringidos", TipoParametro.Lista, "sistema_archivos", "Recomendado: NAS propio, fuera de la nube.", opciones: "|sistema_archivos|s3|sharepoint"),
        P(ClavesParametro.TamanoMaximoMb, "Almacenamiento", 4, "Tamaño máximo por archivo (MB)", TipoParametro.Entero, "50", min: 1, max: 2048, publico: true),
        P(ClavesParametro.ExtensionesPermitidas, "Almacenamiento", 5, "Extensiones permitidas", TipoParametro.Texto, "pdf,docx,doc,xlsx,xls,pptx,odt,ods,txt,csv,png,jpg,jpeg,tif,tiff,xml,zip,msg,eml", "Separadas por coma, sin punto.", max: 1000, publico: true),

        P(ClavesParametro.FilasPorPagina, "Interfaz", 1, "Filas por página", TipoParametro.Lista, "25", opciones: "10|25|50|100", publico: true),
        P(ClavesParametro.FormatoFecha, "Interfaz", 2, "Formato de fecha", TipoParametro.Lista, "dd/MM/yyyy", opciones: "dd/MM/yyyy|yyyy-MM-dd|MM/dd/yyyy", publico: true),
    ];

    private async Task ParametrosAsync(CancellationToken ct)
    {
        var existentes = await db.Parametros.Select(p => p.Clave).ToListAsync(ct);
        db.Parametros.AddRange(ParametrosBase().Where(p => !existentes.Contains(p.Clave)));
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
            ("tipo_documental", "INF", "Informe", null),
            ("tipo_documental", "FAC", "Factura", null),
            ("soporte", "ELE", "Electrónico", null),
            ("soporte", "FIS", "Físico", null),
            ("soporte", "HIB", "Híbrido", null),
            ("canal_recepcion", "VEN", "Ventanilla", null),
            ("canal_recepcion", "COR", "Correo electrónico", null),
            ("canal_recepcion", "POR", "Portal externo", null),
            ("canal_recepcion", "MEN", "Mensajería", null),
            ("serie_documental", "CORR", "Correspondencia", null),
            ("serie_documental", "CONT", "Contratos", null),
            ("serie_documental", "ACTA", "Actas de órganos colegiados", null),
            ("serie_documental", "RRHH", "Expedientes de personal", null),
            ("serie_documental", "FINA", "Documentos financieros", null),
            ("serie_documental", "LEGA", "Asuntos legales", null),
        ];
        var existentes = await db.Catalogos.Select(c => c.Catalogo + "/" + c.Codigo).ToListAsync(ct);
        var orden = 0;
        foreach (var (cat, cod, nom, color) in base_)
        {
            orden++;
            if (existentes.Contains(cat + "/" + cod)) continue;
            db.Catalogos.Add(new ElementoCatalogo { Catalogo = cat, Codigo = cod, Nombre = nom, Color = color, Orden = orden });
        }
        await db.SaveChangesAsync(ct);
    }

    public static readonly (string Codigo, string Titulo, string Grupo, string Ruta, string Icono, string? Permiso, bool EnConstruccion)[] MenuBase =
    [
        ("inicio", "Inicio", "Trabajo", "/inicio", "house", null, false),
        ("redactar", "Redactar documento", "Trabajo", "/redactar", "pen-line", Permisos.DocumentosCrear, true),
        ("captura", "Registrar documento", "Trabajo", "/captura", "file-plus-2", Permisos.DocumentosCrear, false),
        ("recepcion", "Recepción y distribución", "Trabajo", "/recepcion", "inbox", Permisos.DocumentosCrear, true),
        ("expedientes", "Expedientes", "Trabajo", "/expedientes", "folder-open", Permisos.ExpedientesVer, false),
        ("buscar", "Documentos", "Trabajo", "/buscar", "search", Permisos.DocumentosVer, false),
        ("clasificacion", "Cuadro de clasificación", "Archivo", "/clasificacion", "network", Permisos.CatalogosGestionar, true),
        ("retencion", "Retención y disposición", "Archivo", "/retencion", "hourglass", Permisos.CatalogosGestionar, true),
        ("prestamos", "Préstamos", "Archivo", "/prestamos", "book-open", Permisos.ExpedientesVer, true),
        ("usuarios", "Usuarios", "Seguridad y auditoría", "/usuarios", "users", Permisos.UsuariosVer, false),
        ("roles", "Roles y permisos", "Seguridad y auditoría", "/roles", "shield-check", Permisos.RolesVer, false),
        ("bitacora", "Bitácora y auditoría", "Seguridad y auditoría", "/bitacora", "scroll-text", Permisos.BitacoraVer, false),
        ("almacenamiento", "Almacenamiento y cifrado", "Seguridad y auditoría", "/almacenamiento", "hard-drive", Permisos.AlmacenamientoVer, false),
        ("parametros", "Parametrización", "Administración", "/parametros", "sliders-horizontal", Permisos.ParametrosVer, false),
        ("reportes", "Reportes", "Administración", "/reportes", "chart-column", Permisos.BitacoraVer, true),
        ("perfil", "Mi perfil", "Mi cuenta", "/perfil", "circle-user", null, false),
    ];

    private async Task MenuAsync(CancellationToken ct)
    {
        var existentes = await db.Menu.ToDictionaryAsync(m => m.Codigo, ct);
        var orden = 0;
        foreach (var (codigo, titulo, grupo, ruta, icono, permiso, enConstruccion) in MenuBase)
        {
            orden += 10;
            if (existentes.TryGetValue(codigo, out var actual))
            {
                // Lo que define el código (ruta y si el módulo ya existe) se sincroniza; lo parametrizado no se toca.
                actual.Ruta = ruta;
                actual.EnConstruccion = enConstruccion;
                if (!enConstruccion && actual.Permiso == Permisos.ParametrosGestionar && permiso != actual.Permiso) actual.Permiso = permiso;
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
        var rol = await db.Roles.FirstAsync(r => r.Codigo == "administrador", ct);
        admin.Roles.Add(new UsuarioRol { UsuarioId = admin.Id, RolId = rol.Id, AsignadoEn = DateTimeOffset.UtcNow });
        db.Usuarios.Add(admin);
        await db.SaveChangesAsync(ct);

        if (generada)
            log.LogWarning("Se creó el usuario «admin» con la contraseña temporal {Clave}. Deberá cambiarla en el primer ingreso.", clave);
        else
            log.LogInformation("Se creó el usuario «admin» con la contraseña de Semilla:ContrasenaAdministrador.");
    }
}
