# SGDI · Manual de administración

Guía para quienes configuran y operan el Sistema de Gestión Documental. Describe la puesta en marcha, cómo funciona
SGDI y qué parametrizar, cómo gestionar la seguridad y cómo operar el servidor. Para el despliegue técnico, vea
[deploy/LEAME.md](../../deploy/LEAME.md). Para el uso diario, el [manual de usuario](MANUAL-USUARIO.md).

## Contenido

1. [Primeros pasos](#1-primeros-pasos)
2. [Usuarios, roles y permisos](#2-usuarios-roles-y-permisos)
3. [Parametrización](#3-parametrizacion)
4. [Organización del archivo](#4-organizacion-del-archivo)
5. [Producción documental](#5-produccion-documental)
6. [Firma digital certificada](#6-firma-digital-certificada)
7. [Integraciones y sistemas conectados](#7-integraciones-y-sistemas-conectados)
8. [Almacenamiento y cifrado](#8-almacenamiento-y-cifrado)
9. [Bitácora y auditoría](#9-bitacora-y-auditoria)
10. [Migración de datos](#10-migracion-de-datos)
11. [Operación del servidor](#11-operacion-del-servidor)
12. [Cumplimiento normativo y automatización](#12-cumplimiento-normativo-y-automatizacion)
13. [Lista de verificación antes de salir a producción](#13-lista-de-verificacion-antes-de-salir-a-produccion)

---

## 1. Primeros pasos

1. Instale SGDI según [deploy/LEAME.md](../../deploy/LEAME.md).
2. Ingrese con la cuenta `admin` y la contraseña inicial definida en el despliegue; el sistema exige cambiarla.
   Active la verificación en dos pasos.
3. En **Administración › Parametrización** (grupos *General* y *Apariencia*) defina el nombre de la empresa, sus colores y la zona horaria.
4. Cargue las **unidades** administrativas y cree las **cuentas nominales** de quienes administrarán el sistema. Luego
   desactive `admin` o resérvela como cuenta de emergencia.
5. Revise **Administración › Preparación para producción** hasta que no quede nada pendiente.

## 2. Usuarios, roles y permisos

**Seguridad y auditoría › Usuarios y › Roles y permisos.**

- **Permisos.** Cada permiso habilita una acción concreta (ver documentos, gestionar expedientes, aprobar
  disposición, etc.). Los roles agrupan permisos y una persona puede tener varios roles, con **vencimiento** opcional.
- **Roles base:**

  | Rol | Para quién |
  | --- | --- |
  | Administrador | Todo el sistema |
  | Oficial de seguridad | Usuarios, roles, sesiones y bitácora |
  | Auditor | Consulta y verificación, sin modificar nada |
  | Gestor documental | Series, catálogos, expedientes y documentos |
  | Jefatura | Revisa y firma los documentos de su unidad |
  | Colaborador | Registra documentos y consulta aquellos en que participa |
  | Archivista | Clasificación, retención, préstamos, recepción y secretaría del comité |
  | Comité de disposición | Aprueba actas y tablas de plazos; ordena bloqueos legales |

  Los roles base no se borran, pero se pueden ajustar. También se pueden crear roles propios.
- **Segregación de funciones:**
  - Nadie modifica sus propios roles.
  - Quien propone un acta o una tabla de plazos no la aprueba.
  - Quien digitaliza no controla su propio lote (parametrizable).
- **Restablecer contraseña o quitar el MFA.** Solo se puede hacer sobre cuentas que no tengan permisos que usted no
  tenga. Con la *confirmación reforzada* activa, exige su tarjeta de firma digital.
- **Identificación (cédula).** Es la que se usa para el ingreso y la firma con tarjeta.
- **Sesiones.** Desde la ficha de cada persona se pueden ver y cerrar sus sesiones.

**Acceso a la información.**

- Quién ve cada documento y expediente:

  | Quién | Qué ve |
  | --- | --- |
  | Rol **Administrador** (permiso *Ver todos los documentos y expedientes*) | Todo, de cualquier unidad y nivel |
  | **Jefatura** y **administrativo de unidad** (permiso *Ver toda la información de su unidad*) | Todo lo de su unidad y lo que llega a ella, más lo que vería cualquier persona |
  | **Cualquier otra persona** | Solo aquello en que participó: lo registró, le llegó por distribución, tuvo una tarea de flujo, lo redactó, revisó o firmó, o está en un expediente que creó o tiene a cargo. También lo que se le compartió, lo prestado y lo de quien suple |

  El nivel *Público* o *Uso interno* ya no abre un documento a toda la organización. *Restringido* sigue exigiendo,
  además, el permiso de restringidos. El permiso *Ver confidenciales de otras unidades* ya no amplía la consulta.

- **Varias unidades.** En **Usuarios › Editar**, el campo *Otras unidades* asocia a la persona con más unidades además de
  la principal, sin límite práctico (hasta 20). Cada una cuenta igual que la principal, según el rol: una jefatura o
  asistencia ve todo lo de cada unidad y atiende su bandeja, su correspondencia, el explorador y la reasignación; un
  colaborador sigue viendo solo aquello en que participa. El cambio queda en la bitácora (`usuario.unidades`).

- Sobre eso se aplican los **accesos explícitos** (*Ver*, *Descargar*, *Editar*, *Administrar* o *Negar*), por
  persona, unidad o rol, con vencimiento.

## 3. Parametrización

**Administración › Parametrización** agrupa lo que decide la organización. Lo principal:

| Grupo | Parámetros destacados |
| --- | --- |
| General, Apariencia e Interfaz | Nombre, colores, zona horaria, filas por página |
| Seguridad y Sesiones | Exigir verificación en dos pasos, intentos de ingreso, minutos de inactividad, políticas de contraseña, rol por defecto de SCIM, cédula desde SCIM |
| Documentos | Tamaño máximo, extensiones permitidas, exigir expediente, prefijos y dígitos de los consecutivos |
| Producción documental | Exigir revisión antes de emitir, lugar de emisión, URL de verificación |
| Archivo | Modelo productor (área, proceso, ambos o cualquiera), validar serie por productor, **comité colegiado** y quórum, **tablas de plazos con aprobación** y con **aval externo**, **aval externo** obligatorio antes de eliminar, control de digitalización por otra persona |
| Firma digital | Habilitar firma, ingreso y firma remota, aviso por correo de cada ingreso con firma, confirmación reforzada, minutos de la sesión de firma, días para el re-sellado, versión mínima del agente |
| Transparencia | Plazos en días hábiles de información pública, petición y datos personales, prórroga máxima, días de aviso y prefijo de las solicitudes |
| Notificaciones | Avisos por correo, resumen diario y su hora |
| Almacenamiento, Búsqueda y Bitácora | Reglas de almacenamiento, indexación y OCR, retención de la bitácora |

Cada cambio de parámetro queda en la bitácora con el valor anterior y el nuevo.

**Días no hábiles.** En **Trabajo › Solicitudes de información › Días no hábiles** registre los feriados (anuales) y los
asuetos o feriados móviles de cada año: sin ellos, los plazos de las solicitudes solo descuentan fines de semana.

**Transparencia.** El rol **Oficial de acceso a la información** recibe y tramita las solicitudes y prepara versiones
públicas; asigne **Atender solicitudes** a quienes las responden en cada unidad. Marque en el cuadro de clasificación las
series con datos personales o sensibles. Las versiones públicas necesitan Poppler en el servidor (incluido en la imagen
de Docker). Detalle en [TRANSPARENCIA.md](../TRANSPARENCIA.md).

## 4. Organización del archivo

Configúrela en este orden:

1. **Estructura archivística** (Archivo › Estructura archivística).
   - Defina los niveles de la estructura orgánica y de la de procesos, y cree las áreas y los procesos con su vigencia
     y su responsable.
   - Se puede cargar todo de una vez con la **carga masiva** por CSV (descargue la plantilla).
   - Elija el **modelo de trabajo** en la misma pantalla: área, proceso, ambos o cualquiera.
   - La pestaña *Pendientes* muestra lo que no cumple el modelo y permite asignar el productor en bloque.

   Detalle en [docs/ESTRUCTURA-ARCHIVISTICA.md](../ESTRUCTURA-ARCHIVISTICA.md).
2. **Cuadro de clasificación.** Secciones, series y subseries con sus plazos en gestión y en central, la disposición
   final, el nivel sugerido y la justificación. Asocie en la estructura qué series produce cada área o proceso.
3. **Comité y tablas de plazos.**
   - Con el **comité colegiado**, la secretaría agrega a los integrantes (personas con *Aprobar disposición*) y convoca
     sesiones.
   - Con las **tablas de plazos con aprobación**, los plazos solo cambian por propuesta aprobada, con historial.

   Detalle en [docs/NORMATIVA-ARCHIVISTICA.md](../NORMATIVA-ARCHIVISTICA.md).
4. **Archivo físico.** Edificios, depósitos, estantes y cajas con su capacidad.
5. **Transferencias.** Programe el cronograma anual por área.

## 5. Producción documental

**Administración › Plantillas:** plantillas con variables (destinatario, asunto, fecha de emisión, consecutivo…), tipo
documental y nivel sugerido. Defina en Parametrización si los borradores exigen **revisión** antes de emitirse.

Los documentos emitidos llevan:

- un **sello** del sistema verificable con su código: configure la clave de sello en el servidor;
- opcionalmente, la **firma PAdES** con el certificado de la organización.

## 6. Firma digital certificada

Requiere el **servicio de firma** (contenedor `firma`). Configure en el servidor:

- las **raíces oficiales** de la jerarquía nacional;
- la **autoridad de sellado de tiempo**;
- la clave entre la API y el servicio.

Ver [docs/FIRMA-DIGITAL.md](../FIRMA-DIGITAL.md).

- **Agente de firma.** Genere los instaladores firmados con `agente/empaquetar.ps1` y publíquelos en
  **Integraciones › Agente** (versión, ruta y SHA-256). Los agentes instalados se actualizan solos y verifican la firma
  de código. Indique en la parametrización la **versión mínima** aceptada.
- **Firma remota.** Configure el proveedor en **Integraciones › Firma remota** y habilítela en Parametrización.
- **Confirmación reforzada.** Al activarla, los cambios sensibles exigen confirmar con la tarjeta de quien los hace:
  - roles que administran el sistema;
  - identificaciones;
  - integraciones;
  - restablecer credenciales.

  Se confirma con el agente de firma o, si RÚBRICA está configurada, con **Confirmar con RÚBRICA**: abre una ventana
  aparte donde la persona pasa su tarjeta. Sirve en equipos sin el agente instalado. En ambos casos la cédula del
  certificado debe ser la de la cuenta que hace el cambio, y la confirmación vale para ese cambio exacto y una sola vez.
- **Re-sellado.** El sistema renueva los sellos de tiempo de las firmas de archivo antes de que venzan. Desde
  Almacenamiento se puede forzar.
- **Vigilancia de RÚBRICA.** Si la firma con RÚBRICA está configurada, el sistema revisa cada 30 minutos su salud y la
  versión que está publicada (script de integración, agente de firma e interfaz). En el **Tablero › Estado de los
  servicios** aparece la tarjeta **Firma con RÚBRICA**, con la versión y el botón **Revisar ahora**. Quien administra los
  parámetros recibe un aviso en la campana en tres casos:
  - RÚBRICA deja de responder;
  - RÚBRICA vuelve a responder;
  - RÚBRICA se volvió a publicar (cambió la versión).

  En el último caso, firme un oficio de prueba con RÚBRICA: una publicación anterior perdió un arreglo y salía
  «No es su turno». Para desactivar la vigilancia, ponga `Rubrica:Vigilar` en `false`.
- **El arreglo del turno, protegido.** «No es su turno» volvió tres veces porque se armó la imagen de RÚBRICA desde una
  copia que no traía el arreglo. Ahora hay dos defensas:
  - `docker/rubrica.Dockerfile` (repositorio de RÚBRICA) corre la prueba del turno antes de armar la imagen. Si la copia
    no trae el arreglo, la compilación falla y no sale imagen. La imagen lleva la etiqueta `rubrica.commit` con su commit.
  - `publicar-todo.ps1` copia la DLL de RÚBRICA que está corriendo y revisa su regla del turno con
    `herramientas\VerificarRubrica`. El resumen dice «con arreglo del turno» o «SIN arreglo», y en ese caso la
    verificación falla.

  Antes de armar RÚBRICA, actualice la copia con `git pull origin main`.
- **Ingreso del personal con Firma Digital (RÚBRICA).** La persona entra con su tarjeta y su PIN, sin contraseña, a la
  cuenta cuya **identificación** coincide con la cédula del certificado. La página **Seguridad › Ingreso con firma
  digital** guía la puesta en marcha y muestra qué paso falta:
  1. **Registrar el SGDI en RÚBRICA.** En RÚBRICA (**Ingreso con Firma Digital**) registre la aplicación con las dos
     direcciones de retorno que muestra la página (botón **Copiar**): la del personal
     (`…/api/auth/oidc/rubrica/retorno`) y la del portal (`…/api/ciudadano/firma/retorno`). Pegue el identificador y el
     secreto en **Integraciones › RÚBRICA**. La página comprueba que RÚBRICA responda.
  2. **Ofrecer el ingreso.** En **Parametrización › Firma digital**, active **Ingresar con firma digital (RÚBRICA)**.
  3. **Cédula en cada cuenta.** Hay dos caminos, y se pueden combinar:
     - **Carga masiva** en **Usuarios › Cargar cédulas**. Pegue dos columnas copiadas de Excel (o un CSV): usuario o
       correo, e identificación. Pulse **Revisar** para ver el resultado de cada fila sin aplicar nada, y luego
       **Registrar**. No reemplaza una identificación existente, no acepta la propia cuenta ni una cédula que ya es de
       otra cuenta, y descarta las cuentas repetidas. El filtro **Solo sin identificación** y la marca **Sin cédula**
       muestran quién falta.
     - **Cada persona vincula su firma** desde **Mi perfil › Firma digital** (pasa por RÚBRICA). Si cada palabra del
       nombre de la cuenta aparece en el nombre del certificado, queda vinculada de una vez. Si no, queda en **Vínculos
       por aprobar**: compare los nombres y apruebe o rechace con un motivo. Nadie aprueba su propio vínculo. Así, quien
       tenga una contraseña robada no puede ligar su propia tarjeta a otra cuenta.
     - **Invitar por correo.** En la tarjeta **Invitar a vincular la firma**, envíe a todas las cuentas sin
       identificación (o solo a las que se exige la firma) un correo con el paso a paso para vincularla desde Mi perfil.
       Además, **7 días y 1 día antes** de la fecha de exigencia, el sistema lo recuerda solo a quienes aún no tienen la
       cédula (cada recordatorio sale una sola vez).
     - **Desde el directorio (SCIM).** Si su directorio guarda la cédula en el atributo `employeeNumber` (extensión
       *enterprise*), active **Tomar la cédula del directorio (SCIM)** en Parametrización › Seguridad. Solo llena cuentas
       sin identificación y nunca toma una cédula que ya es de otra cuenta.
     - **Tarjetas sin cuenta.** Si alguien entra con una firma válida pero ninguna cuenta tiene su cédula, aparece en
       **Tarjetas sin cuenta** (nombre del certificado, cédula enmascarada, cuántas veces y cuándo). Pulse **Asignar**,
       busque la cuenta y confirme, o **Descartar**. Si vuelve a intentarlo, aparece de nuevo.
  4. **Probar con una tarjeta real** con el botón **Probar ingreso**. La página muestra el último ingreso con firma.

  **Exigir la firma de forma gradual.** En **Parametrización › Firma digital**:
  - **Exigir firma digital a estos roles** y **a estas unidades**: códigos separados por coma. En las unidades cuenta
    la principal y las adicionales.
  - **Fecha desde la que se exige la firma** (AAAA-MM-DD). Antes de esa fecha, a quien le tocará se le avisa al entrar
    con contraseña. Si la fecha está vacía o mal escrita, la exigencia rige desde ya.
  - **Ingreso solo con firma digital** sigue exigiéndola a todas las cuentas desde que se activa.

  A quien se le exige no puede entrar con contraseña, con llave de acceso ni con otro proveedor. Las cuentas con el rol
  Administrador conservan la contraseña como acceso de emergencia; queda en la bitácora con severidad alta.

  **Adopción.** La página muestra los ingresos de los últimos 3, 6 o 12 meses por método (firma, contraseña, otro), mes a
  mes y por unidad. Una unidad donde nadie usa ya la contraseña aparece como **Lista** para exigirle la firma.

  **Tarjetas de cada persona.** La ficha del usuario muestra con qué certificados ingresó (serie, emisor, por RÚBRICA o
  con el agente, cuántas veces y cuándo). Cuando alguien entra con una tarjeta distinta de las anteriores (por ejemplo,
  porque la renovó), recibe un aviso de seguridad y queda `usuario.certificado_nuevo` en la bitácora.

  En la bitácora quedan `usuario.identificacion` (cada cédula registrada; la persona recibe un aviso de seguridad),
  `usuario.firma_vinculada`, `usuario.firma_vinculo_solicitado`, `usuario.firma_vinculo_no_aprobado`,
  `usuario.certificado_nuevo`, `ingreso_firma.invitacion`, `ingreso_firma.recordatorio`,
  `ingreso_firma.intento_descartado` e `ingreso.solo_firma` (ingreso con contraseña rechazado).
- **Ingreso al portal ciudadano con Firma Digital.** Usa la misma aplicación de RÚBRICA que el ingreso del personal
  (sección `Rubrica`: `ClienteId` y `ClienteSecreto`, en los secretos del servidor, nunca en el repositorio). Para activarlo:
  1. En RÚBRICA (**Ingreso con Firma Digital**, menú de administración), edite la aplicación de SGDI y agregue la
     dirección de retorno `https://<dominio público>/api/ciudadano/firma/retorno`, exacta y en minúsculas.
  2. En **Parametrización › Firma digital**, active **Ingresar al portal ciudadano con firma digital (RÚBRICA)**.

  RÚBRICA no entrega el correo: la primera vez la persona vincula la firma a su cuenta (o crea una y confirma el correo).
  La cédula comprobada queda en la cuenta; la bitácora registra `ciudadano.firma_vinculada` y cada
  `ciudadano.ingreso_firma`, con el número de serie del certificado.

## 6 bis. Trámites del portal

**Transparencia › Trámites del portal** (permiso `solicitudes.gestionar`) mantiene el catálogo que la ciudadanía elige
al presentar una solicitud. Cada trámite tiene:

- **nombre** y **código** (minúsculas, números y guiones; se sugiere solo a partir del nombre);
- **descripción** de una línea y **requisitos**, uno por línea;
- **documentos obligatorios**, uno por línea, hasta 5: el portal pide adjuntar cada uno por separado;
- la **unidad** que lo atiende: la solicitud le llega directo;
- el **plazo** en días hábiles (de 1 a 120), que reemplaza al del tipo de solicitud;
- hasta 20 **campos propios**: texto corto, párrafo, número, fecha o lista de opciones, con ayuda y obligatorio o no;
- **orden** y **Publicado en el portal**.

Cada presentación queda como una solicitud de derecho de petición, con los datos del trámite en el detalle, y la lista
del catálogo cuenta cuántas se han presentado. Un trámite con solicitudes no se borra: **Borrar** lo despublica, para no
perder de qué trámite viene cada una.

## 7. Integraciones y sistemas conectados

- **Administración › Integraciones.** Configure desde la pantalla, sin tocar el servidor:
  - correo SMTP;
  - almacenamiento NAS, S3 o SharePoint;
  - el servicio de firma;
  - la firma remota;
  - el agente;
  - los proveedores de ingreso OIDC.
- **Transcripción de audio e IA (minutas de reunión).** El servicio de **Integraciones › Transcripción de audio** (Azure AI
  Speech, Azure OpenAI o un servidor propio con Whisper) transcribe las grabaciones de las sesiones de los órganos
  colegiados y también las de las **minutas de reunión**. La propuesta de la minuta usa la IA de la organización. Sin
  transcripción configurada, las personas pueden pegar la transcripción de Teams o Zoom. Sin IA, reciben la agenda para
  redactar la minuta a mano. Los avisos «Minuta de reunión lista para revisar» y «Minuta de reunión archivada» se ajustan en
  **Plantillas de notificación**. Para que una persona firme minutas de reunión necesita el permiso de firma de
  documentos.
- **Plantilla de minuta.** El tipo documental **Minuta de reunión** (MIN) trae la plantilla «Minuta de reunión». Sus bloques
  `{{minuta_datos}}`, `{{minuta_participantes}}`, `{{minuta_agenda}}`, `{{minuta_resumen}}`, `{{minuta_desarrollo}}`,
  `{{minuta_acuerdos}}`, `{{minuta_pendientes}}` y `{{minuta_cierre}}` se pueden mover o quitar. También hay datos sueltos
  para usar dentro de un texto: `{{minuta_titulo}}`, `{{minuta_fecha_reunion}}`, `{{minuta_hora_inicio}}`, `{{minuta_hora_fin}}`,
  `{{minuta_lugar}}` y `{{minuta_modalidad}}`. La minuta no lleva destinatario.

  Los secretos se guardan cifrados, nunca se muestran y, si cambia el destino, se piden de nuevo. Cada integración
  tiene un botón de **prueba**.
- **Administración › Sistemas conectados.**
  - **Claves de API** para que otros sistemas registren o consulten documentos con una cuenta de servicio y un rol
    propio. Puede limitarlas por IP. La clave se muestra una sola vez.
  - **Webhooks** firmados (HMAC) que avisan de eventos: solo por HTTPS y nunca hacia la red interna.
  - **Aprovisionamiento SCIM 2.0** desde el directorio de la organización.

  Con el modelo orgánico, un sistema que registra documentos debe indicar el área productora.

Detalle en [docs/INTEGRACIONES.md](../INTEGRACIONES.md).

## 8. Almacenamiento y cifrado

Cada versión de cada archivo se cifra con una clave propia (AES-256-GCM), y esa clave se envuelve con la **clave
maestra (KEK)** del servidor.

- **Guarde la KEK en la bóveda de la organización.** Sin ella no se pueden leer los archivos, aunque existan
  respaldos.
- **Rotación.** Para rotar, agregue la KEK nueva y conserve la anterior.
- **Reglas de almacenamiento.** En **Almacenamiento y cifrado** se define en qué proveedor se guarda cada nivel de
  acceso.
- **Indexación.** Desde la misma pantalla se ve el estado de la indexación del contenido y se puede **reindexar**.

## 9. Bitácora y auditoría

**Seguridad y auditoría › Bitácora.**

- **Qué se registra.** Todo lo relevante:
  - ingresos;
  - consultas y descargas;
  - cambios;
  - firmas;
  - actas;
  - accesos denegados;
  - cambios de parámetros.
- **Integridad.** Los eventos forman una **cadena** (cada uno incluye la huella del anterior). *Verificar la cadena*
  detecta cualquier alteración o borrado.
- **Exportación.** Se puede exportar en CSV, y la exportación también queda registrada.
- **Auditor.** El rol Auditor consulta sin poder modificar nada.

## 10. Migración de datos

**Administración › Migración de datos** importa expedientes y documentos de un sistema anterior desde un paquete ZIP
(plantilla descargable).

1. Primero **simule**: el sistema valida todo y devuelve los errores por fila, sin guardar nada.
2. La importación es idempotente: lo ya migrado se omite.
3. Las fechas y el foliado se conservan.
   Cada expediente se importa en una sola transacción, junto con todos sus documentos. Si uno falla, se deshace completo
   y los demás siguen. El resultado queda como **Importada parcialmente**. Al volver a importar el mismo paquete, solo se
   reintenta lo que faltó.
4. Las columnas `area` y `proceso` ligan cada registro a su productor.

### 10.1 Desde SharePoint

La pestaña **Desde SharePoint** trae expedientes que hoy viven como carpetas con documentos en una biblioteca de
SharePoint Online, sin armar el ZIP a mano. En SharePoint solo se lee: nada se borra, se mueve ni se cambia.

**Preparación (una sola vez, con TI).**

1. Registrar en Entra ID una aplicación con un secreto y el permiso de aplicación **Sites.Selected** de Microsoft Graph.
2. Darle a esa aplicación el rol **read** sobre el sitio de origen. También sirve **Sites.Read.All**, pero da lectura sobre
   todos los sitios.
3. En **Administración › Integraciones › Migración desde SharePoint**, anotar el inquilino, el id de la aplicación, el secreto
   y la dirección del sitio (por ejemplo `https://empresa.sharepoint.com/sites/Expedientes`). **Probar** confirma el
   acceso y cuántas bibliotecas se ven.

**Migración.**

1. Elija la biblioteca y navegue hasta la carpeta raíz.
2. Indique en qué **nivel** están las carpetas de expediente:
   - nivel 1: cada carpeta de la raíz es un expediente;
   - nivel 2: hay un nivel intermedio, por ejemplo una carpeta por año.
3. **Leer el sitio** hace el inventario: carpetas, archivos, tamaño y rango de fechas. Las subcarpetas dentro de un
   expediente se aplanan y su nombre queda en el asunto del documento. Los archivos sueltos por encima del nivel se
   avisan y no se migran.
4. Indique los valores por defecto: serie, unidad, responsable, nivel de acceso, tipo documental y estado. Si la
   biblioteca tiene columnas propias, puede tomar de ellas el tipo documental, la fecha del documento o el asunto.
5. En la tabla, excluya carpetas o ajuste por carpeta el título, la **serie**, el estado y el nivel de acceso. La
   serie de la tabla manda sobre la de por defecto, así que una misma lectura puede repartir los expedientes en
   varias series.
6. **Simule.** No descarga nada: valida todo contra los catálogos y muestra los errores. Por ejemplo, sin unidad no hay
   área productora y el sistema lo advierte.
7. **Importe.** Corre en el servidor por lotes de hasta 1 GB y la pantalla muestra el avance.

**Qué queda registrado.**

- Cada carpeta es un expediente con código propio. Si se marca como cerrado, la fecha de cierre es la última modificación.
- Cada archivo es un documento con su nombre como título y la fecha del archivo original, o la de la columna elegida.
- Dentro de cada expediente los documentos se **folian en orden de fecha** y el índice electrónico calcula los folios
  por páginas.
- Las versiones anteriores de SharePoint quedan como versiones del documento, si se marcó esa opción.
- El autor se reconoce cuando su correo coincide con una cuenta del sistema.
- Cada archivo pasa por el antivirus antes de entrar. Uno infectado se rechaza y se informa, y el resto del lote sigue.
- Todo se cifra como cualquier documento y queda en la bitácora (`migracion.sharepoint`).
- La referencia de cada registro es el id del elemento en SharePoint. Volver a importar **omite lo ya migrado**, así que
  se puede migrar por partes o repetir tras un error.

Si la migración automática de formatos está activa, los Word y Excel que lleguen se convierten después a PDF/A.

**Inventarios leídos antes.** Cada lectura se guarda en la base con el último ajuste que se simuló o importó. Así
sobrevive a un reinicio del servidor. Arriba de la pestaña aparecen las últimas lecturas de la persona.
**Retomar** las vuelve a cargar con su ajuste, sin leer otra vez el origen. Si en el origen se agregaron carpetas o
archivos, lea de nuevo.

### 10.2 Desde una carpeta de red

La pestaña **Desde carpeta de red** hace lo mismo con expedientes guardados como carpetas en un servidor de archivos o
NAS. Solo se lee: nada se borra ni se mueve.

**Preparación (una sola vez, con TI).**

1. Montar la carpeta de red en el servidor del SGDI. En Docker, se agrega como volumen de **solo lectura** al
   contenedor `api`, por ejemplo `- /mnt/expedientes:/origen:ro`.
2. En **Administración › Integraciones › Migración desde carpeta de red**, anotar la ruta tal como la ve el servidor
   (en el ejemplo, `/origen`). **Probar** confirma que el servidor la lee.

**Migración.** Los pasos son los mismos que desde SharePoint: elegir la carpeta raíz y el nivel, leer, ajustar,
simular e importar. No se puede salir de la carpeta configurada; las rutas con `..` y los accesos directos se
rechazan.

**Diferencias con SharePoint.**

- No hay versiones anteriores ni autor: entra el archivo tal como está y queda a nombre de quien importa.
- La fecha del documento es la más antigua entre la de creación y la de última modificación del archivo.
- Se ignoran los archivos ocultos y de sistema, y los temporales (`Thumbs.db`, `desktop.ini`, `~$…`, `.tmp`,
  accesos directos `.lnk`).
- La referencia de cada registro sale de su ruta dentro de la carpeta. Si se mueve o renombra una carpeta en el origen
  después de migrarla, se toma como nueva.
- La bitácora lo registra como `migracion.carpeta`.

### 10.3 Sugerencia de series con IA

En el paso **2. Cómo registrarlos**, el botón **Sugerir series con IA** propone la serie de cada carpeta y el tipo
documental por defecto. Lo que hace:

- Analiza el nombre de cada carpeta y los nombres de algunos de sus archivos. **El contenido de los documentos no se
  envía.**
- Analiza hasta 150 carpetas por vez.
- Solo llena las series que estaban vacías: lo que usted ya eligió no se toca.
- Debajo de cada serie propuesta muestra el motivo y la confianza.
- Revise la tabla antes de simular.

Requiere la IA configurada en **Integraciones › Inteligencia artificial**. La bitácora lo registra como
`migracion.sugerencia_ia`.

### 10.4 Migración continua (cada noche, solo lo nuevo)

Sirve cuando el sistema anterior se sigue usando durante la transición. Después de importar, elija la **Hora** y pulse
**Repetir cada noche (solo lo nuevo)**. Cada noche, a esa hora (hora de Costa Rica), el sistema hace lo siguiente:

1. Vuelve a leer el origen con el mismo ajuste de la última simulación.
2. Descarta lo que ya se migró: los documentos ya importados, y las carpetas cuyo expediente ya existe y no traen
   archivos nuevos.
3. Importa lo que queda y avisa en la campana a quien la programó, con el enlace al acta. Si no hubo novedades, no
   avisa.

Las programaciones aparecen arriba, en **Migración continua**. Ahí puede cambiar la hora, **Correr ahora**, **Pausar** o
**Reanudar**, descargar el **Acta** de la última corrida o quitarla. Hay una programación por origen. Si a esa hora hay
otra importación en curso, la corrida se pospone y se reintenta minutos después. Para desactivar el servicio en todo el
servidor, ponga `Migracion:Continua` en `false`.

### 10.5 Acta de migración

Cada importación tiene su acta en PDF, para firmar y archivar como constancia:

- **Dónde se descarga:**
  - con el botón **Descargar el acta de migración**, al terminar una importación desde SharePoint o una carpeta;
  - con el ícono de documento en el **Historial**, para cualquier importación;
  - desde la tabla de migración continua, para la última corrida.
- **Qué incluye:**
  - el período, el origen, quién ejecutó la migración y los totales;
  - cada expediente, con su serie y su referencia de origen;
  - cada documento, con su expediente, su folio y la **huella SHA-256** del archivo;
  - los errores;
  - una **huella del conjunto** que cambia si cambia cualquier archivo de la lista.
- **Firmas:** al final hay espacio para la firma de la jefatura de la unidad productora y la del Archivo Central.

La bitácora registra cada acta generada (`migracion.acta`).

## 11. Operación del servidor

Resumen. El detalle está en [deploy/LEAME.md](../../deploy/LEAME.md).

- **Respaldos.**
  - Se hace uno diario, cifrado, con retención.
  - Revise que *Preparación para producción* muestre el último respaldo correcto.
  - Copie los respaldos fuera del servidor.
- **Prueba de restauración (mensual, automática).** El día 1 de cada mes, después del respaldo, el contenedor de
  respaldos corre `probar-restauracion.sh`:
  1. Comprueba las huellas del último respaldo.
  2. Lo restaura en una base **aparte** (`sgdi_restauracion`) y extrae sus archivos en el volumen `sgdi-restauracion`.
     La base en uso no se toca.
  3. La API descifra una muestra al azar de 40 versiones de esa copia y compara la huella SHA-256 de cada una con la
     registrada. También compara las cantidades con la base real.
  4. Deja el resultado en la bitácora (`respaldo.prueba_restauracion`) y avisa en la campana si salió bien o mal.
  5. Borra la base y los archivos de prueba.

  El **acta** en PDF, con espacios de firma para TI y el Archivo Central, se descarga desde **Tablero › Estado de los
  servicios › Este sistema › Acta de la prueba**. *Preparación para producción* la marca en aviso si pasaron más de 40
  días. Para correrla a mano: `docker exec sgdi-pub-respaldo-1 sh /usr/local/bin/probar-restauracion.sh`. Para cambiar el
  día use `SGDI_RESTAURACION_DIA` (0 la apaga). Lo que vive en Azure Blob no viaja en el respaldo: esa parte de la
  muestra se lee del Blob con la clave que trae la copia, lo que prueba que la base restaurada sirve para abrirlo.
- **Vigilancia del propio SGDI.** Cada 10 minutos la API revisa cuatro cosas:
  - los errores del servidor (5 % o más de las peticiones, con al menos 5);
  - la lentitud (1 de cada 20 peticiones tarda más de 3 s);
  - la base de datos (más de 2 s para una consulta mínima);
  - el disco (menos de 2 GB o menos del 10 % libre).

  Si encuentra algo, avisa en la campana y por correo a quien administra los parámetros, una vez por problema, y avisa
  otra vez cuando se normaliza. También avisa si SGDI arranca dos veces en menos de 15 minutos. Lo último que midió
  aparece en **Tablero › Estado de los servicios › Este sistema (SGDI)**. Para apagarla: `Salud:Vigilar` en `false`.
- **Vigía externo.** La vigilancia interna no puede avisar si la API entera está caída. Para eso está
  `SGDI-PUBLICACION\vigilar-sgdi.ps1`, que revisa por Internet, igual que una persona, las tres direcciones de salud:
  SGDI, el demo y RÚBRICA. Si una se cae o vuelve, manda un correo por Correo InnovaSoft a `SGDI_VIGILANCIA_PARA` (en
  `.env`).
  - `-Probar` manda un correo de prueba.
  - `-Registrar` crea la tarea programada «SGDI - vigía», que corre cada 10 minutos.
  - Su registro queda en `vigilancia.log`.
- **Monitoreo.** `deploy/monitoreo/vigilar.sh` en el cron avisa por Teams, Slack o correo si cae la salud, se acerca
  el vencimiento del certificado, falta espacio o falla el respaldo.
- **Limpieza de Docker.** Cada publicación deja imágenes nuevas en el servidor. `SGDI-PUBLICACION\limpiar-docker.ps1`
  muestra cuáles sobran: conserva las 5 más nuevas de cada repositorio y las que usa algún contenedor. Con `-Aplicar`
  las borra. `-RespaldosRubrica` agrega, desde el 30/12/2026, los respaldos del parche de RÚBRICA, solo si la DLL en
  servicio sigue con el arreglo. No toca imágenes de otros proyectos.
- **Actualizaciones.** Haga un respaldo antes de actualizar. Las migraciones de la base se aplican al iniciar.
- **Publicar en un solo paso.** `SGDI-PUBLICACION\publicar-todo.ps1` publica en este orden, deteniéndose al primer error:
  1. Revisa que todo esté en un commit. Rechaza los cambios sin commit, salvo la configuración local.
  2. Publica producción.
  3. Publica el demo.
  4. Verifica las dos publicaciones: imagen de la versión, reinicios en 0 y salud de la API. También revisa la salud
     de RÚBRICA y que su DLL traiga el arreglo del turno.
  5. Corre las pruebas de punta a punta (`e2e\`, Playwright con el Edge instalado) contra el demo: ingreso, búsqueda,
     expedientes, tablero, paleta, vigilancia y portal. Si fallan, el informe con capturas queda en `e2e\informe`.

  `-SinDemo` publica solo producción, `-SoloVerificar` solo revisa lo que está corriendo y `-SinPruebas` omite las
  pruebas de punta a punta.
- **Seguridad.** Revise [docs/SEGURIDAD.md](../SEGURIDAD.md). Antes de exponer el sistema a Internet, contrate una
  prueba de penetración externa.
- **Carga.** `deploy/carga/carga.js` (k6) mide los tiempos de respuesta con volumen real en un ambiente de pruebas.

## 12. Cumplimiento normativo y automatización

| Tema | Dónde | Fundamento |
|---|---|---|
| Prevención (3 días hábiles), subsanación (5), prórroga de hasta un mes y estadística anual | Solicitudes | Ley 10554 |
| Publicación de oficio en formatos abiertos (CSV y JSON, licencia CC BY 4.0) | Portal › Datos abiertos | Ley 10554; Ley 8968 en lo que se excluye |
| Aviso de privacidad, consentimientos, vulneraciones y entrega de los datos de una persona | Datos personales | Ley 8968 y su reglamento |
| Sello electrónico obligatorio del índice y metadatos que no cambian tras el cierre | Parametrización › Firma digital | Ley 8454; NTN del Archivo Nacional |
| Copia certificada del expediente, completa o por tomo | Expedientes | CPCA, art. 51 |
| Conversión automática a PDF/A de los formatos de oficina (cada noche, hasta 50 archivos) | Preservación | Política de formatos del Archivo Nacional |
| Copia auténtica de lo digitalizado: mínimo 300 ppi y una hoja de certificación con su huella | Digitalización | NTN de digitalización |
| Notificación formal con constancia y acuse | Ficha del documento | LGAP, arts. 239-247; Ley 8687, art. 38 |
| Solicitud de autorización a la CNSED y aval obligatorio antes de eliminar | Retención › acta de eliminación | Ley 7202, art. 33, y su reglamento |
| PDF/UA en los documentos que emite el sistema y revisión automática de accesibilidad en cada compilación | Todo el sistema; CI | Ley 7600; Ley 8661; WCAG 2.2 AA |

**Tareas automáticas.** Cada 10 minutos el servidor revisa:

- las prevenciones vencidas;
- las vulneraciones de datos sin aviso, una vez al día;
- los reportes programados (los semanales el lunes y los mensuales el día 1);
- los buzones de captura;
- la migración a PDF/A, una vez al día después de las 3:00;
- la **disposición del mes**: el primer día del mes avisa a Archivo y al Comité qué ya cumplió su plazo, y recuerda las
  transferencias del cronograma 15, 7 y 1 día antes.

**Buzones de captura** (Administración › Buzones de captura). Configure el servidor IMAP, la cuenta y una **contraseña de
aplicación**, que se guarda cifrada. Indique también la persona responsable, la serie donde quedan los correos sin número
de expediente y, si quiere, los remitentes aceptados (dominios o direcciones). **Revisar ahora** prueba la conexión.

**Parámetros nuevos** (Parametrización):

- **Folios por tomo** (200);
- **Consultar cédulas en Hacienda** (activo);
- **La eliminación requiere aval externo** (ahora activo por defecto);
- **Migrar a PDF/A automáticamente** (activo).

**Por confirmar en el SCIJ antes de citarlas en documentos formales:**

- si ya existe el reglamento de la Ley 10554;
- si la NTN-006 de 2025 está vigente;
- si hay una Política de Formatos posterior a la 1.0;
- el plazo para avisar una vulneración según el Decreto 37554-JP (el sistema usa 5 días hábiles).

## 13. Lista de verificación antes de salir a producción

- [ ] *Preparación para producción* sin pendientes.
- [ ] `admin` con la contraseña cambiada y MFA, o desactivada.
- [ ] Todos los administradores con verificación en dos pasos.
- [ ] Ningún proveedor de pruebas activo:
  - [ ] ingreso OIDC;
  - [ ] PKI y sellado de tiempo;
  - [ ] firma remota;
  - [ ] correo.
- [ ] KEK, clave de sello y clave de respaldos guardadas en la bóveda.
- [ ] Respaldo diario funcionando y una restauración probada.
- [ ] Monitoreo con avisos configurado.
- [ ] Estructura archivística, cuadro de clasificación y tablas de plazos cargados y aprobados.
- [ ] Agente de firma firmado, publicado y distribuido.
- [ ] Prueba de carga con volumen real y prueba de penetración realizadas.
