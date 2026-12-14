# Integraciones, sistemas conectados y migración

## Integraciones desde la pantalla

*Administración → Integraciones* (permiso `integraciones.gestionar`) configura sin tocar archivos del servidor:

| Grupo | Qué se configura |
| --- | --- |
| Correo saliente (SMTP) | Servidor, puerto, seguridad, usuario, contraseña y remitente |
| Sistema de archivos / NAS | Carpeta local o UNC donde se guardan los archivos cifrados |
| Amazon S3 o compatible | Bucket, región o URL, prefijo y credenciales |
| SharePoint Online | Inquilino, aplicación, secreto, sitio, biblioteca y carpeta |
| Proveedores de identidad (OIDC) | Uno o varios: autoridad, cliente, secreto, alcances y alta de cuentas |
| Servicio de firma digital | URL interna y clave compartida |
| Firma remota (CSC) | URL de la API, autorización y token OAuth2, cliente y secreto |
| Agente de firma | Versión vigente, ruta del instalador y su SHA-256 |

Reglas de seguridad:

- **Lista cerrada.** Solo se pueden escribir las claves del catálogo. Las llaves maestras (cifrado de archivos y sello de
  firmas) no están aquí: van en una bóveda o en la configuración protegida del servidor.
- **Secretos cifrados** con Data Protection. Nunca se devuelven: la pantalla solo indica si están configurados. Un campo
  secreto vacío conserva el valor guardado.
- **Un secreto no viaja a otro destino.** Si cambia el destino de un grupo (servidor SMTP, URL, autoridad OIDC), hay que
  volver a escribir el secreto; la prueba de conexión contra un destino nuevo se hace sin el secreto guardado.
- **Pruebas de conexión acotadas:** sin redirecciones, con tiempo y tamaño limitados, sin autenticación integrada de Windows
  (NTLM/Kerberos) y sin rutas de dispositivo ni canalizaciones con nombre.
- **Prioridad:** lo guardado en pantalla gana a los archivos y variables; *Volver a la configuración del servidor* lo quita.
- La bitácora registra qué claves cambiaron, nunca sus valores.

## Sistemas conectados (API)

*Administración → Sistemas conectados*. Cada sistema recibe una **clave** (`sgdi_{prefijo}_{secreto}`) que se muestra una
sola vez (se guarda su huella SHA-256) y una **cuenta de servicio** con los roles elegidos: aplican los mismos permisos y
accesos por documento que a una persona. Un sistema no puede tener roles que administren cuentas, roles, parámetros o
integraciones. Opciones: vencimiento, redes permitidas (CIDR) y cupo de 600 solicitudes por minuto.

```http
GET /api/documentos?tamano=20
X-Api-Key: sgdi_ab12cd34ef_…
```

También se acepta `Authorization: Bearer sgdi_…`. La documentación OpenAPI está en `/openapi/v1.json`.

### Archivado automático de documentos

Cualquier sistema conectado puede enviar sus documentos para que SGDI los archive **sin intervención humana**. En
*Sistemas conectados › Archivado automático* se define el **perfil de archivado** del sistema:

| Qué | Para qué |
| --- | --- |
| Tipo documental, nivel de acceso y serie por defecto | Lo que se usa si el sistema no lo envía. Se pueden limitar los tipos y las series permitidos. |
| Nivel fijo, área y proceso fijos | El sistema no puede cambiarlos (por ejemplo, todo lo de un sistema es de uso interno del área X). |
| Expedientes | **Sueltos** (con su serie), **un expediente por trámite** (el sistema envía la clave de su trámite y SGDI la busca o abre el expediente) o **un expediente fijo**. |
| Cierre y versiones | Si el sistema puede pedir que se cierre el expediente (se genera el índice sellado) y si un archivo distinto con la misma referencia es una versión nueva. |
| Metadatos propios | Datos que el sistema debe enviar (número de trámite, identificación…): texto con formato opcional (expresión regular), número, fecha o lista. Se guardan con el documento. |

**1. Qué hay que enviar.** El sistema lo consulta con su clave:

```http
GET /api/archivo-automatico/esquema
X-Api-Key: sgdi_ab12cd34ef_…
```

Devuelve cada campo con si es obligatorio, su valor por defecto, si está fijo y los valores admitidos (tipos, niveles,
series), los metadatos del perfil, cómo se agrupa en expedientes y los límites del archivo.

**2. Enviar el documento.** En `multipart/form-data` (parte `archivo` y parte `datos` con JSON) o en JSON con
`archivoBase64` y `nombreArchivo`:

```http
POST /api/archivo-automatico/documentos
X-Api-Key: sgdi_ab12cd34ef_…

datos = {
  "referencia": "SOL-2026-118",
  "titulo": "Solicitud de patente",
  "fechaDocumento": "2026-11-30",
  "expediente": { "clave": "T-118", "titulo": "Trámite T-118", "cerrar": false },
  "metadatos": { "numero_tramite": "T-118" },
  "sha256": "…opcional, se comprueba…"
}
```

- **201 Archivado**: código del documento, versión, folio y expediente (y si se abrió o se cerró).
- **200 Duplicado**: la misma referencia con el mismo archivo ya estaba archivada; no se duplica (reintentar es seguro).
- **200 NuevaVersion**: misma referencia con otro archivo, si el perfil lo permite.
- **400**: **todos** los errores juntos por campo (`referencia`, `titulo`, `archivo`, `metadatos.numero_tramite`,
  `expediente.titulo`…), para corregir de una vez.
- **409**: perfil inactivo o inexistente, versión no admitida, o el trámite ya está cerrado.

Al archivar, SGDI cifra el archivo, le da su consecutivo, lo folia en el expediente del trámite, le aplica la retención de
la serie, lo indexa para la búsqueda (con OCR si corresponde), lo deja en la bitácora y lo avisa por los **webhooks**
(`documento.registro`, `expediente.apertura`, `expediente.cierre`, `documento.nueva_version`).

**3. Consultar después.** `GET /api/archivo-automatico/documentos/{referencia}` devuelve el código, el estado, la fase de
archivo, las versiones, la última huella, el expediente y los metadatos.

**Monitoreo.** La pestaña *Recepciones* lista cada envío (archivado, versión nueva, duplicado o rechazado con el motivo),
con la huella, el tamaño, la IP y el tiempo de proceso. La cuenta de servicio del sistema necesita el permiso
*Crear documentos* (por ejemplo, el rol Colaborador).

### Registro de documentos desde otras aplicaciones

> Documentación técnica completa: [API-REGISTRO-EXTERNO.md](API-REGISTRO-EXTERNO.md) · especificación OpenAPI:
> [openapi-registro-externo.yaml](openapi-registro-externo.yaml).

Para que otra aplicación (ventanilla en línea, portal de trámites, sistema de correspondencia…) registre documentos **con
los mismos pasos y validaciones que una persona** en *Registrar documento* o en *Recepción y distribución*. No necesita un
perfil: aplican los roles de la cuenta de servicio, como a una persona.

| | Registro externo | Archivado automático |
| --- | --- | --- |
| Para qué | Registrar correspondencia y documentos como en la pantalla | Archivar sin intervención lo que produce otro sistema |
| Reglas | Las de la pantalla y los roles de la cuenta de servicio | El perfil de archivado del sistema |
| Remitente y destinatarios | Personas internas o entes externos (catálogo) | Texto libre |
| Expediente | Uno existente, por su código | Por clave de trámite (lo abre si no existe) o fijo |
| Distribución a unidades y personas | Sí, como en Recepción | No |

**1. Qué hay que enviar.** Todo va por códigos, no por identificadores internos.

| Consulta | Devuelve |
| --- | --- |
| `GET /api/registro-externo/esquema` | Cada campo con si es obligatorio y su valor por defecto. Los valores admitidos: tipos documentales, niveles que la cuenta puede usar, soportes, canales de recepción, series, unidades, áreas y procesos. También los límites del archivo. |
| `GET /api/registro-externo/personas?texto=` | Personas internas activas: correo, cargo, código de unidad y el texto que queda en el documento. |
| `GET /api/registro-externo/entes-externos?texto=` | Entes externos activos del catálogo (*Parametrización › Entes externos*). |
| `GET /api/registro-externo/expedientes?texto=` | Expedientes abiertos a los que la cuenta tiene acceso. |

**2. Registrar.** En `multipart/form-data` (parte `archivo` y parte `datos` con el JSON) o en JSON con `archivoBase64` y
`nombreArchivo`:

```http
POST /api/registro-externo/documentos
X-Api-Key: sgdi_ab12cd34ef_…
Content-Type: application/json

{
  "referencia": "VEN-2026-000381",
  "titulo": "Solicitud de patente comercial",
  "tipoDocumental": "OFI",
  "nivelAcceso": "INT",
  "canalRecepcion": "VEN",
  "asunto": "Solicitud recibida por la ventanilla en línea",
  "fechaDocumento": "2026-12-04",
  "remitente": { "nombre": "Comercial La Esquina S.A.", "contacto": "María Vargas", "cargo": "Representante legal" },
  "destinatarios": [ { "usuario": "jefatura.patentes@empresa.com" } ],
  "unidad": "FIN",
  "distribuir": [
    { "unidad": "FIN", "tipo": "tramite", "instruccion": "Revisar requisitos", "fechaLimite": "2026-12-15" },
    { "unidad": "LEG", "tipo": "copia" }
  ],
  "nombreArchivo": "solicitud.pdf",
  "archivoBase64": "JVBERi0xLjcK…",
  "sha256": "…opcional, se comprueba…"
}
```

**Campos**

- **Obligatorios:** `referencia` (su identificador), `titulo`, `tipoDocumental` y el archivo.
- **Por defecto:** `nivelAcceso` es `INT` y `soporte` es `ELE`.
- **Remitente y destinatarios.** Cada uno se indica de **una sola** de estas formas:
  - `usuario`: correo o nombre de usuario de una persona interna. Queda como «Nombre, Cargo, Unidad».
  - `enteExternoId`: un ente del catálogo. Queda como «Contacto, Cargo, Institución».
  - `nombre`, con `siglas`, `identificacion`, `contacto`, `cargo`, `correo` y `telefono` opcionales. Si no hay un ente
    con ese nombre y contacto, SGDI lo agrega al catálogo.

  Si hay varios destinatarios, quedan separados por «; ».
- **Recepción.** Con `canalRecepcion`, el remitente es obligatorio. Para usar `distribuir` hace falta el canal.
  - Cada destino lleva el código de `unidad` y, si se quiere, el `usuario` de esa unidad.
  - `tipo` es `tramite`, que puede llevar `fechaLimite`, o `copia`.
  - Las unidades y las personas reciben el documento en su bandeja y un aviso.
- **Expediente o serie.**
  - `expediente`: código de un expediente abierto. El documento recibe folio y toma el productor del expediente.
  - Sin expediente se usan `serie`, `unidad`, `areaProductora` y `procesoProductor`, según el modelo de productor. Si no
    se indica la unidad, se usa la de la cuenta de servicio.
  - Si la empresa exige expediente, el campo es obligatorio.

**Respuestas**

| Código | Significado |
| --- | --- |
| **201 Registrado** | Devuelve el código (`DOC-…`), el folio, el expediente, el texto del remitente y de los destinatarios, cuántas distribuciones se hicieron y los entes externos agregados al catálogo. |
| **200 Duplicado** | Esa referencia ya estaba registrada con el mismo archivo. No se duplica, así que reintentar es seguro. |
| **400** | Los errores por campo (`titulo`, `remitente.usuario`, `distribuir[0].unidad`, `nombreArchivo`…), para corregirlos de una vez, con el enlace al esquema. |
| **401 o 403** | Falta la clave, o se usó una sesión de persona en lugar de la clave de un sistema. |
| **409** | Esa referencia ya está registrada con **otro** archivo. Para una versión nueva, use `POST /api/documentos/{id}/versiones`. |

Al registrar, SGDI:

1. valida contra los catálogos y los permisos;
2. cifra el archivo;
3. asigna el consecutivo y el folio;
4. aplica la retención de la serie;
5. indexa el documento;
6. lo deja en la bitácora;
7. avisa por los **webhooks** (`documento.registro` y `documento.distribucion`).

**3. Seguimiento.** `GET /api/registro-externo/documentos/{referencia}` devuelve el código, el estado, las versiones, el
expediente y cada distribución. De cada distribución da la unidad, la persona, el tipo y el estado (`Pendiente`,
`Recibida`, `Atendida` o `Devuelta`), con la fecha límite y la respuesta de quien la atendió.

**Ejemplo en PowerShell**

```powershell
$cuerpo = @{
  referencia = 'VEN-2026-000381'; titulo = 'Solicitud de patente comercial'; tipoDocumental = 'OFI'; canalRecepcion = 'VEN'
  remitente = @{ nombre = 'Comercial La Esquina S.A.'; contacto = 'María Vargas' }
  unidad = 'FIN'; distribuir = @(@{ unidad = 'FIN'; tipo = 'tramite' })
  nombreArchivo = 'solicitud.pdf'; archivoBase64 = [Convert]::ToBase64String([IO.File]::ReadAllBytes('solicitud.pdf'))
} | ConvertTo-Json -Depth 5
Invoke-RestMethod https://sgdi.empresa.com/api/registro-externo/documentos -Method Post -ContentType 'application/json; charset=utf-8' `
  -Headers @{ 'X-Api-Key' = $env:SGDI_CLAVE } -Body ([Text.Encoding]::UTF8.GetBytes($cuerpo))
```

### Webhooks

Suscripciones por sistema a eventos del catálogo (documento registrado, nueva versión, firma certificada, expediente cerrado…).
Cada entrega es un `POST` JSON con **solo identificadores** (el receptor consulta el detalle con su clave, que respeta los
permisos) y las cabeceras:

- `X-Sgdi-Evento`: el evento.
- `X-Sgdi-Entrega`: id único (para descartar duplicados).
- `X-Sgdi-Firma: t={unix},v1={hex}` = HMAC-SHA256 del secreto de la suscripción sobre `"{t}.{cuerpo}"`.

Reintentos a 1 y 5 minutos, 30 minutos, 2 y 12 horas; tras 20 fallos seguidos la suscripción se pausa. Solo HTTPS y nunca
hacia direcciones privadas, de bucle o de enlace local (la comprobación se hace al conectar, también ante cambios de DNS).
`Webhooks:PermitirRedInterna=true` existe solo para desarrollo.

## Microsoft 365: Outlook, Word y Teams

### Complementos de Outlook y Word

- **SGDI para Outlook**: botón *Archivar en SGDI* al leer un correo. Guarda el mensaje completo (.eml) y, si se elige, sus
  adjuntos como documentos, en un expediente abierto o en una serie, con el nivel de acceso.
- **SGDI para Word**: botón *Guardar en SGDI* en la pestaña Inicio. Guarda el documento abierto (.docx) como documento
  nuevo, con título, tipo documental, nivel de acceso y destino.

Usan la sesión, los permisos y la bitácora de SGDI. Los manifiestos y la guía de instalación están en `office/`
(`office/LEAME.md`; `office/preparar.ps1 -Dominio <dominio>` genera los manifiestos de la institución). El `nginx.conf`
permite enmarcar solo la ruta `/office/` desde los clientes de Microsoft.

### Avisos en un canal de Teams

En *Parámetros › Microsoft 365*:

- **Canal de Teams para avisos**: dirección del webhook (flujo de Workflows/Power Automate «Publicar en un canal cuando se
  reciba una solicitud de webhook», o conector entrante). Solo se aceptan direcciones HTTPS de Microsoft.
- **Avisos que se publican**: `vencidos` (por defecto), `todos` o `ninguno`.

Se publican como tarjeta adaptable:

- **Resumen diario de plazos**: trámites vencidos y por vencer por unidad, y préstamos sin devolver. Solo cifras: sin
  nombres de personas ni contenido de documentos.
- **Eventos críticos de la bitácora**: integridad alterada, eliminaciones y otros eventos de severidad crítica.

El botón *Enviar un aviso de prueba a Teams* comprueba la configuración. Un fallo de Teams nunca frena una operación
de SGDI: los avisos se envían en segundo plano.

## Aprovisionamiento desde el directorio (SCIM 2.0)

Cree un sistema de tipo **SCIM** y configure en Entra ID (o Okta, JumpCloud…) la aplicación empresarial con:

- URL del inquilino: `https://{su-sgdi}/scim/v2`
- Token secreto: la clave del sistema SCIM

Admite `Users` (crear, consultar con `filter=userName eq "…"` o `externalId eq "…"`, `PUT`, `PATCH` al estilo Entra ID y
`DELETE`, que desactiva). Las cuentas nuevas reciben el rol de *Parametrización → Rol de las cuentas aprovisionadas* y no
tienen contraseña: ingresan con OpenID Connect o con firma digital. SCIM solo administra cuentas que él creó: no puede tocar
cuentas hechas a mano ni la del administrador. La clave SCIM no sirve para la API y viceversa.

## Migración de datos

*Administración → Migración de datos* (permiso `migracion.ejecutar`). Descargue la plantilla: un ZIP con
`expedientes.csv`, `documentos.csv` (UTF-8, `;` o `,`) y los archivos.

1. **Simular**: valida cada fila (catálogos, unidades, series, usuarios, fechas, archivos presentes, tamaño, SHA-256 opcional)
   y devuelve los errores por archivo y fila sin escribir nada.
2. **Importar**: solo un paquete sin errores. Crea expedientes y documentos con códigos nuevos, conserva las fechas originales,
   cifra cada archivo como una versión, folia por fecha y cierra los expedientes cerrados con su fecha.

Es **idempotente**: lo que ya se migró (misma `referencia`) se omite, así que se puede importar por partes. Cada importación
queda en el historial y en la bitácora con la huella SHA-256 del paquete. Detrás de nginx se admiten paquetes de hasta 4 GB.
