namespace Sgdi.Dominio.Seguridad;

/// <summary>
/// Catálogo de permisos atómicos. Cada endpoint exige uno; los roles son combinaciones parametrizables.
/// Agregar un permiso aquí lo siembra en la base al iniciar.
/// </summary>
public static class Permisos
{
    public const string UsuariosVer = "usuarios.ver";
    public const string UsuariosGestionar = "usuarios.gestionar";
    public const string UsuariosRestablecer = "usuarios.restablecer";
    public const string SesionesRevocar = "sesiones.revocar";
    public const string RolesVer = "roles.ver";
    public const string RolesGestionar = "roles.gestionar";
    public const string UnidadesGestionar = "unidades.gestionar";
    public const string BitacoraVer = "bitacora.ver";
    public const string BitacoraExportar = "bitacora.exportar";
    public const string BitacoraVerificar = "bitacora.verificar";
    public const string ParametrosVer = "parametros.ver";
    public const string ParametrosGestionar = "parametros.gestionar";
    public const string CatalogosGestionar = "catalogos.gestionar";
    public const string MenuGestionar = "menu.gestionar";
    public const string DocumentosVer = "documentos.ver";
    public const string DocumentosCrear = "documentos.crear";
    public const string ExpedientesVer = "expedientes.ver";
    public const string ExpedientesGestionar = "expedientes.gestionar";
    public const string DocumentosDescargar = "documentos.descargar";
    public const string DocumentosAnular = "documentos.anular";
    public const string DocumentosConfidenciales = "documentos.confidenciales";
    public const string DocumentosRestringidos = "documentos.restringidos";
    public const string AlmacenamientoVer = "almacenamiento.ver";

    public sealed record Definicion(string Codigo, string Modulo, string Nombre, string Descripcion, bool Critico = false);

    public static readonly IReadOnlyList<Definicion> Todos =
    [
        new(UsuariosVer, "Usuarios", "Ver usuarios", "Consultar el directorio de usuarios y sus roles."),
        new(UsuariosGestionar, "Usuarios", "Gestionar usuarios", "Crear, editar, activar, desactivar y asignar roles.", true),
        new(UsuariosRestablecer, "Usuarios", "Restablecer credenciales", "Restablecer contraseñas, desbloquear y quitar MFA.", true),
        new(SesionesRevocar, "Usuarios", "Revocar sesiones", "Cerrar sesiones activas de otros usuarios.", true),
        new(RolesVer, "Roles y permisos", "Ver roles", "Consultar roles y la matriz de permisos."),
        new(RolesGestionar, "Roles y permisos", "Gestionar roles", "Crear y modificar roles y sus permisos.", true),
        new(UnidadesGestionar, "Roles y permisos", "Gestionar unidades", "Mantener la estructura organizacional."),
        new(BitacoraVer, "Bitácora", "Ver bitácora", "Consultar eventos de auditoría."),
        new(BitacoraExportar, "Bitácora", "Exportar bitácora", "Descargar eventos (la exportación queda registrada).", true),
        new(BitacoraVerificar, "Bitácora", "Verificar integridad", "Recalcular la cadena de huellas de la bitácora."),
        new(ParametrosVer, "Parametrización", "Ver parámetros", "Consultar la configuración del sistema."),
        new(ParametrosGestionar, "Parametrización", "Gestionar parámetros", "Modificar parámetros del sistema.", true),
        new(CatalogosGestionar, "Parametrización", "Gestionar catálogos", "Mantener listas de valores (tipos, niveles, etc.)."),
        new(MenuGestionar, "Parametrización", "Gestionar menú", "Ordenar, ocultar y renombrar opciones del menú."),
        new(DocumentosVer, "Documentos", "Ver documentos", "Consultar documentos según su nivel de acceso."),
        new(DocumentosCrear, "Documentos", "Crear documentos", "Registrar y capturar documentos."),
        new(ExpedientesVer, "Documentos", "Ver expedientes", "Consultar expedientes."),
        new(ExpedientesGestionar, "Documentos", "Gestionar expedientes", "Abrir, editar, cerrar y reabrir expedientes."),
        new(DocumentosDescargar, "Documentos", "Descargar documentos", "Descargar el archivo original (cada descarga queda en la bitácora)."),
        new(DocumentosAnular, "Documentos", "Anular documentos", "Anular un registro con motivo; nunca se borra.", true),
        new(DocumentosConfidenciales, "Documentos", "Ver confidenciales de otras unidades", "Sin este permiso, los confidenciales solo los ve la propia unidad.", true),
        new(DocumentosRestringidos, "Documentos", "Ver restringidos", "Los restringidos exigen este permiso y pertenecer a la unidad.", true),
        new(AlmacenamientoVer, "Almacenamiento", "Ver almacenamiento", "Consultar el estado de los proveedores y del cifrado."),
    ];
}
