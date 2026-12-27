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
    public const string DocumentosBorrar = "documentos.borrar";
    public const string PapeleraAdministrar = "papelera.administrar";
    public const string DocumentosConfidenciales = "documentos.confidenciales";
    public const string DocumentosRestringidos = "documentos.restringidos";
    public const string DocumentosUnidad = "documentos.unidad";
    public const string DocumentosTodos = "documentos.todos";
    public const string AlmacenamientoVer = "almacenamiento.ver";
    public const string ClasificacionGestionar = "clasificacion.gestionar";
    public const string DisposicionGestionar = "disposicion.gestionar";
    public const string DisposicionAprobar = "disposicion.aprobar";
    public const string BloqueoLegal = "expedientes.bloqueo_legal";
    public const string PrestamosSolicitar = "prestamos.solicitar";
    public const string PrestamosGestionar = "prestamos.gestionar";
    public const string RecepcionGestionar = "recepcion.gestionar";
    public const string PlantillasGestionar = "plantillas.gestionar";
    public const string DocumentosRevisar = "documentos.revisar";
    public const string DocumentosFirmar = "documentos.firmar";
    public const string ReportesVer = "reportes.ver";
    public const string AccesosGestionarTodos = "accesos.gestionar_todos";
    public const string ArchivoFisicoGestionar = "archivo_fisico.gestionar";
    public const string DigitalizacionGestionar = "digitalizacion.gestionar";
    public const string DigitalizacionControlar = "digitalizacion.controlar";
    public const string BusquedaAdministrar = "busqueda.administrar";
    public const string FirmaDigitalAdministrar = "firma_digital.administrar";
    public const string IntegracionesGestionar = "integraciones.gestionar";
    public const string MigracionEjecutar = "migracion.ejecutar";
    public const string EstructuraGestionar = "estructura.gestionar";
    public const string ComiteSecretaria = "comite.secretaria";
    public const string SolicitudesGestionar = "solicitudes.gestionar";
    public const string SolicitudesAtender = "solicitudes.atender";
    public const string AcuerdosVer = "acuerdos.ver";
    public const string AcuerdosRegistrar = "acuerdos.registrar";
    public const string AcuerdosAdministrar = "acuerdos.administrar";
    public const string AcuerdosAuditar = "acuerdos.auditar";
    public const string VersionPublica = "documentos.version_publica";
    public const string PreservacionGestionar = "preservacion.gestionar";
    public const string DescripcionGestionar = "descripcion.gestionar";
    public const string FlujosGestionar = "flujos.gestionar";
    public const string PrivacidadGestionar = "privacidad.gestionar";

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
        new(DocumentosBorrar, "Documentos", "Borrar documentos", "Enviar a la papelera los documentos sin valor de registro (sin firmas, sin número oficial, sin bloqueo legal, en gestión) y restaurarlos desde ella.", true),
        new(PapeleraAdministrar, "Documentos", "Administrar la segunda papelera", "Ver lo que se borró de la papelera, recuperarlo o eliminarlo definitivamente (se destruye el archivo).", true),
        new(DocumentosConfidenciales, "Documentos", "Ver confidenciales de otras unidades", "Ya no amplía la consulta: lo de otras unidades solo lo abre «Ver todos los documentos y expedientes» o un acceso explícito.", true),
        new(DocumentosRestringidos, "Documentos", "Ver restringidos", "Los restringidos exigen este permiso y pertenecer a la unidad.", true),
        new(DocumentosUnidad, "Documentos", "Ver toda la información de su unidad", "Todos los documentos y expedientes de su propia unidad, en cualquier nivel de acceso (también confidenciales y restringidos), y el explorador de la unidad.", true),
        new(DocumentosTodos, "Documentos", "Ver todos los documentos y expedientes", "Todo lo de la organización, de cualquier unidad y nivel de acceso. Sin este permiso, cada persona ve solo aquello en que participó (lo creó, le llegó, lo revisó, lo firmó o tuvo una tarea) o que se le compartió; con «Ver toda la información de su unidad», también lo de su unidad.", true),
        new(AlmacenamientoVer, "Almacenamiento", "Ver almacenamiento", "Consultar el estado de los proveedores y del cifrado."),
        new(ClasificacionGestionar, "Archivo", "Gestionar cuadro de clasificación", "Crear y modificar secciones, series, subseries y sus tablas de retención.", true),
        new(DisposicionGestionar, "Archivo", "Gestionar disposición", "Proponer y ejecutar actas de transferencia, conservación y eliminación."),
        new(DisposicionAprobar, "Archivo", "Aprobar disposición", "Aprobar o rechazar actas propuestas por otra persona (la eliminación es irreversible).", true),
        new(BloqueoLegal, "Archivo", "Bloqueo legal", "Activar o levantar la retención legal de un expediente.", true),
        new(PrestamosSolicitar, "Archivo", "Solicitar préstamos", "Pedir en préstamo expedientes digitales o físicos."),
        new(PrestamosGestionar, "Archivo", "Gestionar préstamos", "Aprobar, rechazar, entregar y recibir préstamos.", true),
        new(RecepcionGestionar, "Documentos", "Recepción y distribución", "Registrar correspondencia entrante y distribuirla a unidades o personas."),
        new(PlantillasGestionar, "Producción documental", "Gestionar plantillas", "Crear y modificar las plantillas de redacción."),
        new(DocumentosRevisar, "Producción documental", "Revisar borradores", "Aprobar o devolver borradores enviados a revisión."),
        new(DocumentosFirmar, "Producción documental", "Firmar documentos", "Emitir y firmar documentos, y dar visto bueno a versiones existentes.", true),
        new(AccesosGestionarTodos, "Documentos", "Administrar accesos de cualquier documento", "Nivel Administrar sobre todo documento o expediente que pueda ver: compartir, negar y quitar accesos.", true),
        new(ArchivoFisicoGestionar, "Archivo", "Gestionar archivo físico", "Mantener edificios, depósitos, estantes y cajas, y registrar la ubicación y los movimientos de las carpetas."),
        new(DigitalizacionGestionar, "Archivo", "Digitalizar por lotes", "Crear lotes de digitalización y cargar imágenes o PDF escaneados."),
        new(DigitalizacionControlar, "Archivo", "Control de calidad de digitalización", "Aprobar o rechazar lo digitalizado por otra persona y registrar el lote."),
        new(BusquedaAdministrar, "Documentos", "Administrar la búsqueda de contenido", "Ver el estado de la indexación y volver a indexar."),
        new(IntegracionesGestionar, "Administración", "Configurar integraciones", "Correo, almacenamiento, proveedores de identidad y servicio de firma desde la pantalla, con secretos cifrados.", true),
        new(ComiteSecretaria, "Archivo", "Secretaría del comité", "Integrar el comité de selección y eliminación, convocar sus sesiones, registrar la asistencia y cerrarlas.", true),
        new(EstructuraGestionar, "Archivo", "Gestionar la estructura archivística", "Definir los niveles y los nodos de la estructura orgánica y de procesos, su vigencia y sus series, y asignar productores pendientes."),
        new(MigracionEjecutar, "Administración", "Migrar datos", "Importar expedientes y documentos desde un sistema anterior (paquete ZIP con manifiesto).", true),
        new(FirmaDigitalAdministrar, "Producción documental", "Administrar la firma digital certificada", "Ver el servicio de firma, sus anclas de confianza y el inventario de sellos, y volver a sellar."),
        new(SolicitudesGestionar, "Transparencia", "Gestionar solicitudes de información", "Registrar, asignar, prorrogar y responder solicitudes de información pública, de petición y de datos personales; administrar los días no hábiles.", true),
        new(SolicitudesAtender, "Transparencia", "Atender solicitudes asignadas", "Ver y responder las solicitudes asignadas a la persona o a su unidad."),
        new(PrivacidadGestionar, "Transparencia", "Proteger los datos personales", "Publicar el aviso de privacidad, consultar los consentimientos, registrar vulneraciones de datos y avisar a las personas afectadas, y exportar los datos de una persona (Ley 8968).", true),
        new(VersionPublica, "Transparencia", "Generar versiones públicas", "Crear copias de un documento con los datos confidenciales o personales tachados de forma irreversible.", true),
        new(FlujosGestionar, "Producción documental", "Diseñar flujos de trabajo", "Crear y modificar los flujos de revisión, aprobación y visto bueno, y cancelar flujos en curso."),
        new(DescripcionGestionar, "Archivo", "Describir el archivo", "Redactar las descripciones ISAD(G) del fondo, las series y los expedientes y los registros de autoridad ISAAR(CPF), exportarlos en EAD y EAC-CPF y publicarlos en el portal de consulta."),
        new(PreservacionGestionar, "Archivo", "Gestionar la preservación digital", "Verificar la integridad, revisar los formatos y su plan de migración, armar paquetes de preservación y registrar las entregas al Archivo Nacional."),
        new(AcuerdosVer, "Acuerdos", "Ver acuerdos", "Consultar los acuerdos de los órganos de los que forma parte, los que tiene asignados y los de las unidades que dirige; registrar avances en los suyos."),
        new(AcuerdosRegistrar, "Acuerdos", "Secretaría de órganos colegiados", "Registrar e importar acuerdos, controlar su firmeza, asignarlos, comunicarlos, validar cierres, aprobar prórrogas y enviar recordatorios, en los órganos donde es Secretaría.", true),
        new(AcuerdosAdministrar, "Acuerdos", "Administrar el control de acuerdos", "Órganos colegiados, sus miembros y roles, temas y reglas del módulo; ve todos los acuerdos.", true),
        new(AcuerdosAuditar, "Acuerdos", "Auditar acuerdos", "Consulta total en solo lectura de los acuerdos, su bitácora y sus indicadores, también los confidenciales."),
        new(ReportesVer, "Reportes", "Ver reportes", "Consultar indicadores agregados y exportarlos (la exportación queda registrada)."),
    ];
}
