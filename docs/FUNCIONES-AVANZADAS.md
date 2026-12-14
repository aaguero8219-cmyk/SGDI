# Funciones avanzadas

## Marca de agua en las descargas

*Parametrización › Documentos › Marca de agua en las descargas de PDF*:

| Opción | Efecto |
| --- | --- |
| **Ninguna** (por defecto) | Las copias se entregan tal cual. |
| **Confidenciales** | Se marcan los PDF de nivel confidencial o restringido. |
| **Todas** | Se marcan todos los PDF. |

La copia lleva el texto «COPIA CONTROLADA · nombre de la persona» en diagonal y un pie con el código, la versión, quién la
descargó, cuándo y desde qué dirección. La marca se agrega a cada página como una capa encima del contenido, sin quitar
nada. Funciona igual en las descargas de la pantalla y en las de CMIS, y queda en la bitácora.

Un PDF con **firma digital** se entrega sin marca, porque marcarlo invalidaría la firma, y la bitácora lo registra.

## Retención desde un evento

En el cuadro de clasificación, cada serie indica desde cuándo corre su plazo de gestión. Si se deja vacío, corre desde el
**cierre** del expediente, como hasta ahora. Si se indica un **evento** (por ejemplo, «Fin de la relación laboral» o
«Vencimiento del contrato»), el plazo corre desde la fecha de ese evento en cada expediente:

- La fecha se registra en la ficha del expediente (*Registrar fecha*) o la envía un sistema conectado con
  `POST /api/expedientes/{id}/evento {"fecha": "AAAA-MM-DD", "nota": "…"}`.
- Mientras falte la fecha, el expediente cerrado **no vence**. El filtro *Esperan la fecha del evento* de la lista de
  expedientes los muestra.
- Corregir una fecha ya registrada exige anotar el motivo. Una vez transferido el expediente, la fecha ya no cambia.

## Captura de correo

En la ficha de un expediente, **Capturar correo** recibe un archivo `.eml` o un `.msg` de Outlook. Lo mismo hace
`POST /api/correo/captura` (multipart: `archivo` y `datos` con `expedienteId` o `serie` y `nivelAcceso`):

- El **mensaje original** queda como documento de tipo *Correo electrónico*: es la evidencia, con su asunto, remitente,
  destinatarios, fecha y un extracto del cuerpo.
- Cada **adjunto** se registra como documento propio, enlazado al mensaje y foliado a continuación.
- Se omiten, y se informan, los adjuntos de un tipo no permitido o que superan el tamaño máximo.
- El mismo mensaje no se captura dos veces sin confirmarlo: se reconoce por su `Message-ID`.

## Inteligencia artificial (Azure OpenAI)

Se configura en *Integraciones › Inteligencia artificial*. Requiere el recurso de Azure OpenAI, la clave (o la identidad
del servidor con el rol *Cognitive Services OpenAI User*), un despliegue de chat y, para la búsqueda por significado, uno
de incrustaciones.

- **Solo se envían documentos públicos o de uso interno.** Los confidenciales y los restringidos no salen nunca.
- **Sugerir datos con IA** (al registrar un documento): propone título, asunto, tipo documental, serie, palabras clave,
  remitente, destinatario y fecha.
  - Solo llena los campos vacíos.
  - Descarta los códigos que no existen en los catálogos.
- **Resumen con IA** (en la ficha del documento): un párrafo, los puntos esenciales y las fechas importantes.
- **Búsqueda por significado** (*Documentos › Dentro del archivo › Por significado*): encuentra documentos parecidos
  aunque no usen las mismas palabras.
  - Un proceso en segundo plano calcula las incrustaciones del texto ya extraído.
  - La búsqueda solo compara entre lo que la persona puede ver.
- Cada uso queda en la bitácora con lo que se envió. El texto del documento va como dato, separado de las instrucciones,
  y la respuesta se valida antes de usarla.

- **Resumen del expediente** (en la ficha del expediente, *Resumir con IA*): de qué trata, cronología con el documento
  de origen de cada hecho, partes que intervienen, pendientes y alertas.
  - Solo aparece si el nivel del expediente permite enviarlo a la IA.
  - Los documentos confidenciales o restringidos del expediente **no se envían**: aportan solo su título, tipo y fecha, y
    el resumen indica cuántos se omitieron.
  - No se guarda: cada consulta queda en la bitácora (`ia.resumen_expediente`).

## Detección de datos personales (versión pública)

En *Versión pública*, **Detectar datos personales** analiza el texto del documento **en el propio servidor** (no usa IA
externa, así que sirve también para documentos confidenciales) y propone lo que conviene tachar:

- Nombres de personas (tras un tratamiento o una etiqueta como «solicitante», «paciente», «Yo, …»).
- Direcciones, cuentas IBAN, placas, fincas y matrículas, fechas de nacimiento, salarios y datos de salud.

La persona revisa la lista, marca lo que corresponde y lo agrega a los términos por tachar. La decisión final sigue
siendo humana: el detector puede no reconocer todo y debe revisarse el documento completo.

## Tablero de gestión

*Consulta › Tablero de gestión* (permiso *Ver reportes*) resume el periodo elegido (3, 6 o 12 meses) frente al anterior:

- Cumplimiento de plazos, días promedio de atención, trámites vencidos, solicitudes de acceso a la información,
  documentos registrados, firmas, expedientes y uso del sistema.
- Barras por mes (documentos, firmas, atendidos, vencidos), tabla por unidad con su cumplimiento y los cuellos de botella
  de los flujos de trabajo.
- **Cero papel**: hojas evitadas por los documentos electrónicos y su equivalente en árboles, agua, CO₂ y colones
  (factores de referencia indicados en la pantalla).

## Alta de la institución

*Administración › Alta de la institución* deja una instalación nueva lista en minutos con un asistente de seis pasos:
institución (sector, nombre, siglas y colores), estructura orgánica, cuadro de clasificación, plantillas y tipos
documentales, personas usuarias y revisión.

- **Plantillas por sector**: general, municipalidad, salud y educación. Cada una trae unidades, cuadro de clasificación
  con plazos y disposición, tipos documentales y plantillas de documentos; todo se puede editar antes de aplicar.
- **Personas**: se pueden pegar desde Excel o un CSV (nombre, correo, usuario, cargo, unidad). Al aplicar se generan
  contraseñas temporales que se descargan en un CSV y deben cambiarse al primer ingreso.
- **Reemplazar el ejemplo**: en una instalación sin documentos ni expedientes, desactiva las unidades y series de ejemplo.
- Se valida todo antes de tocar la base y se aplica en una sola transacción. Puede volver a ejecutarse: actualiza sin
  duplicar. Queda en la bitácora (`institucion.alta`, `usuario.alta`).

## Aplicación instalable y vista para celular

SGDI se puede **instalar** como aplicación (Edge, Chrome, Android, iPhone con «Agregar a inicio») gracias a su manifiesto
y service worker. El service worker solo guarda los archivos de la aplicación: **nunca** datos ni documentos, y borra
todo al cerrar sesión.

*Mi cuenta › Mis pendientes* (`/movil`) reúne en tarjetas grandes lo vencido, lo pendiente y los avisos nuevos, con
**aprobación o rechazo directo** de las tareas de flujo, búsqueda y accesos rápidos. Es el acceso directo de la
aplicación instalada.

## Edición en línea (Microsoft 365)

Se configura en *Integraciones › Edición en línea*. Requiere una aplicación de Entra ID con permiso de escritura
`Sites.Selected` sobre un sitio de SharePoint y la biblioteca donde vivirán las copias de trabajo. Las personas que
editan necesitan acceso a ese sitio con su cuenta de Microsoft 365.

1. En la ficha de un documento `.docx`, `.xlsx` o `.pptx`, **Editar en Office** sube una copia de la última versión y la
   abre en Word, Excel o PowerPoint para la web.
2. **Guardar cambios** la trae de vuelta: si cambió, queda como versión nueva cifrada. Después la copia se borra de
   SharePoint.
3. **Descartar** borra la copia sin guardar.

Hay una sola edición abierta por documento. Si mientras tanto se registró otra versión, la edición no se guarda encima.
Los documentos restringidos no se editan fuera del sistema.

Se usa la API de archivos de Microsoft Graph, disponible para cualquier organización con Microsoft 365. La integración
directa por WOPI exige pertenecer al programa de socios de Microsoft.

## Flujos de trabajo

*Administración › Flujos de trabajo* (permiso **Diseñar flujos de trabajo**) es un diseñador visual. Los pasos se dibujan
como tarjetas unidas por flechas; las flechas rojas punteadas muestran adónde vuelve el documento si se rechaza un paso.

Cada paso define:

- **Tipo:** revisar, aprobar o visto bueno.
- **Quién lo atiende:** una persona, cualquiera con un rol, cualquiera de una unidad, la persona responsable del
  expediente o quien inició el flujo.
- **Plazo** en días.
- **Si se rechaza:** el flujo termina o vuelve a un paso anterior.

Un flujo puede limitarse a un tipo documental o a una serie. Cambiar sus pasos crea una versión nueva; los flujos en curso
siguen con la copia con la que se iniciaron.

**Uso:**

- En la ficha del documento, *Iniciar flujo*.
- Cada paso crea una tarea con aviso en *Trabajo › Tareas de flujo*, donde se aprueba o se rechaza. Rechazar exige un
  comentario.
- Al terminar, se avisa a quien inició el flujo.
- La ficha del documento muestra el recorrido completo, con quién atendió cada paso y sus comentarios.

## Interfaz CMIS

SGDI ofrece un repositorio **CMIS 1.1** (OASIS), Browser Binding en JSON, de **solo lectura**, para clientes y conectores
de gestión documental (Apache Chemistry Workbench, Alfresco, Nuxeo…):

- **URL:** `https://{su-sgdi}/cmis/browser`. El repositorio se llama `sgdi`.
- **Acceso:** usuario cualquiera y, como contraseña, la **clave de API** de un sistema conectado (Basic). Rigen los roles
  y los niveles de acceso de esa cuenta.
- **Estructura:** las carpetas son el cuadro de clasificación (`n-{código}`) y los expedientes (`e-{id}`). Los documentos
  (`d-{id}`) muestran su última versión con código, nivel de acceso, tipo documental, expediente y folio.
- **Operaciones:** `repositoryInfo`, `typeChildren`, `typeDefinition`, `children`, `object`, `properties`, `parent`,
  `parents` y `content`. La descarga queda en la bitácora y lleva marca de agua según la política.
- **Consulta:** `SELECT * FROM cmis:document|cmis:folder` con `WHERE` y condiciones unidas con `AND`:
  - `cmis:name`, `cmis:description` o `sgdi:codigo` con `LIKE` o `=`;
  - `CONTAINS('texto')`, que busca en el texto completo;
  - `IN_FOLDER('id')`.
