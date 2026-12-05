# API de registro externo de documentos — Documentación técnica

**Versión de la API:** 1 · **Base:** `https://<dominio-sgdi>/api/registro-externo` · **Formato:** JSON (UTF-8)
**Especificación OpenAPI 3.1:** [`openapi-registro-externo.yaml`](openapi-registro-externo.yaml) (importable en Postman,
Insomnia, Swagger UI o generadores de clientes).

## Contenido

1. [Propósito y alcance](#1-propósito-y-alcance)
2. [Conceptos](#2-conceptos)
3. [Alta del sistema y credenciales](#3-alta-del-sistema-y-credenciales)
4. [Autenticación y seguridad](#4-autenticación-y-seguridad)
5. [Convenciones](#5-convenciones)
6. [Endpoints](#6-endpoints)
   - [6.1 Esquema](#61-get-esquema)
   - [6.2 Personas internas](#62-get-personas)
   - [6.3 Entes externos](#63-get-entes-externos)
   - [6.4 Expedientes abiertos](#64-get-expedientes)
   - [6.5 Registrar documento](#65-post-documentos)
   - [6.6 Consultar por referencia](#66-get-documentosreferencia)
7. [Modelos de datos](#7-modelos-de-datos)
8. [Reglas de negocio y validaciones](#8-reglas-de-negocio-y-validaciones)
9. [Idempotencia y reintentos](#9-idempotencia-y-reintentos)
10. [Errores](#10-errores)
11. [Operaciones complementarias](#11-operaciones-complementarias)
12. [Webhooks](#12-webhooks)
13. [Límites](#13-límites)
14. [Ejemplos completos](#14-ejemplos-completos)
15. [Lista de verificación para la puesta en marcha](#15-lista-de-verificación-para-la-puesta-en-marcha)
16. [Preguntas frecuentes](#16-preguntas-frecuentes)

---

## 1. Propósito y alcance

La API permite que otra aplicación registre documentos en SGDI **con los mismos pasos, datos y validaciones** que una
persona en las pantallas *Registrar documento* y *Recepción y distribución*. Algunos ejemplos de aplicaciones:

- una ventanilla o un portal de trámites en línea;
- un sistema de correspondencia;
- un sistema de negocio.

**Qué hace SGDI al recibir un documento**

| Paso | Detalle |
| --- | --- |
| Valida | Catálogos (tipo documental, nivel de acceso, soporte, canal), permisos de la cuenta, expediente, serie y productor. |
| Resuelve corresponsales | Remitente y destinatarios a partir de personas internas o del catálogo de entes externos. Si el ente no existe, lo agrega. |
| Guarda | Cifra el archivo (AES-256-GCM con clave propia por archivo, envuelta con la clave maestra), calcula la huella SHA-256 y asigna el consecutivo (`DOC-AAAA-NNNNNN`) y, si va en un expediente, el folio. |
| Clasifica | Liga el documento a su productor (área o proceso) y a su serie, y aplica la retención. |
| Indexa | Lo deja disponible en la búsqueda de texto completo, con OCR si corresponde. |
| Distribuye | Si se pide, lo envía a unidades o personas, que lo reciben en su bandeja y con un aviso. |
| Registra | Deja la operación en la bitácora encadenada y avisa por webhooks. |

**Cuándo usar otra API.** La API de **archivado automático** (`/api/archivo-automatico`) sirve para que un sistema
archive sin intervención lo que produce, con un perfil propio: metadatos propios, expedientes por trámite que se abren y
cierran solos, y versiones automáticas. La API de **registro externo** sirve para registrar documentos como lo haría una
persona de la organización, con remitente y destinatarios reales y con distribución.

| | Registro externo | Archivado automático |
| --- | --- | --- |
| Reglas | Las de la pantalla y los roles de la cuenta de servicio | El perfil de archivado del sistema |
| Remitente y destinatarios | Personas internas o entes externos | Texto libre |
| Expediente | Uno existente, por su código | Por clave de trámite (lo abre si no existe) o fijo |
| Distribución | Sí | No |
| Metadatos propios | No | Sí |
| Referencia repetida con otro archivo | 409; la versión nueva va por la API de documentos | Versión nueva, si el perfil lo permite |

---

## 2. Conceptos

| Término | Significado |
| --- | --- |
| **Sistema conectado** | La aplicación externa, registrada en SGDI. Tiene una clave de API y una cuenta de servicio. |
| **Cuenta de servicio** | La identidad con la que actúa el sistema. Sus **roles** definen lo que puede hacer, igual que a una persona. Aparece como autor del registro en la bitácora. |
| **Referencia** | El identificador del documento en la aplicación externa, por ejemplo el número de solicitud. Es única por sistema y es la base de la idempotencia. |
| **Corresponsal** | El remitente o un destinatario: una **persona interna** (usuario de SGDI) o un **ente externo** (institución, empresa o persona del catálogo *Parametrización › Entes externos*). |
| **Código** | El identificador legible de un catálogo o una entidad: `OFI` (tipo documental), `FIN` (unidad), `EXP-2026-0145` (expediente). La API no usa identificadores internos, salvo `enteExternoId`. |
| **Distribución** | El envío del documento a una unidad, o a una persona de esa unidad, **para trámite** (con fecha límite opcional) o **como copia**. |
| **Productor** | El área (estructura orgánica) o el proceso que produce el documento. Lo exige la normativa archivística; si hay expediente, se toma del expediente. |

---

## 3. Alta del sistema y credenciales

La persona administradora de SGDI hace el alta en *Administración › Sistemas conectados › Conectar sistema*:

1. **Nombre y tipo.** Use el nombre de la aplicación y el tipo **API**.
2. **Roles de la cuenta de servicio.** Necesita al menos uno con *Crear documentos*, como **Colaborador** o **Gestor
   documental**. Para clasificar como *Restringido* hace falta además el permiso *Documentos restringidos*. Un sistema
   **no puede** tener roles que administren cuentas, roles, parámetros o integraciones.
3. **Unidad de la cuenta (opcional).** Es la unidad que se usa por defecto si la solicitud no indica `unidad`. De ella
   también sale el área productora.
4. **Vigencia (opcional).** La fecha en que la clave deja de funcionar.
5. **Redes permitidas (opcional).** Direcciones IP o redes CIDR separadas por coma, por ejemplo
   `200.10.20.30, 10.0.0.0/24`. Una solicitud que llegue desde otra dirección se rechaza.
6. **Clave.** SGDI la muestra **una sola vez**, con el formato `sgdi_<prefijo de 10>_<secreto>`. Guárdela en la bóveda
   de secretos de la aplicación; SGDI solo conserva su huella.

**Desde la misma pantalla también se puede:**

- generar una **clave nueva**, que deja de inmediato sin validez a la anterior;
- **desactivar** el sistema;
- suscribir **webhooks** (sección 12);
- consultar el **último uso** y la IP de origen.

---

## 4. Autenticación y seguridad

Todas las solicitudes llevan la clave del sistema en **uno** de estos encabezados:

```http
X-Api-Key: sgdi_ab12cd34ef_Xyz…
```
```http
Authorization: Bearer sgdi_ab12cd34ef_Xyz…
```

**Reglas**

- **Solo para sistemas.** La API rechaza con `403` una sesión de persona (token de inicio de sesión), aunque esa persona
  tenga permisos.
- **Cuándo responde 401.** Si la clave falta, no es válida, está vencida o desactivada, la cuenta de servicio está
  inactiva o la IP de origen no está permitida.
- **Solo HTTPS.** No envíe la clave por canales sin cifrar ni la deje en registros.
- **Permisos.**

  | Endpoint | Permiso |
  | --- | --- |
  | `GET /esquema`, `/personas`, `/entes-externos`, `/expedientes` | `documentos.crear` |
  | `POST /documentos` | `documentos.crear` |
  | `GET /documentos/{referencia}` | `documentos.ver` |

  Distribuir requiere `documentos.crear` o `recepcion.gestionar`.
- **Accesos por documento.** Valen igual que para una persona. Por ejemplo, para agregar a un expediente, la cuenta
  necesita nivel *Editar* sobre él.
- **Rotación.** Genere una clave nueva al menos una vez al año, y de inmediato si sospecha que se filtró.

---

## 5. Convenciones

| Aspecto | Convención |
| --- | --- |
| Codificación | UTF-8. En JSON se aceptan tildes y eñes, directas o escapadas (`\u00f3`). |
| Nombres de campo | `camelCase`. No importan mayúsculas o minúsculas al deserializar. |
| Fechas | `AAAA-MM-DD`, por ejemplo `2026-12-04`. |
| Fechas con hora | ISO 8601 con zona, por ejemplo `2026-12-04T21:33:19.71+00:00`. |
| Códigos de catálogo | Sin distinguir mayúsculas; SGDI los normaliza a mayúsculas. |
| Campos opcionales | Se omiten o se envían como `null`. |
| Errores | `application/problem+json` (RFC 9457), con `errors` por campo y el identificador `correlacion` para soporte. |
| Identificadores | UUID para documentos y entes; `DOC-AAAA-NNNNNN` y `EXP-AAAA-NNNN` para documentos y expedientes. |

---

## 6. Endpoints

| Método | Ruta | Uso |
| --- | --- | --- |
| `GET` | `/api/registro-externo/esquema` | Campos y valores admitidos |
| `GET` | `/api/registro-externo/personas?texto=` | Buscar personas internas |
| `GET` | `/api/registro-externo/entes-externos?texto=` | Buscar entes externos |
| `GET` | `/api/registro-externo/expedientes?texto=` | Buscar expedientes abiertos |
| `POST` | `/api/registro-externo/documentos` | Registrar un documento |
| `GET` | `/api/registro-externo/documentos/{referencia}` | Estado y seguimiento |

### 6.1 `GET /esquema`

Describe lo que hay que enviar **en esta instalación**: los catálogos son configurables y pueden cambiar. Consúltelo al
integrar y, por ejemplo, una vez al día para refrescar las listas de su aplicación.

**Respuesta 200**

```json
{
  "envio": {
    "url": "/api/registro-externo/documentos",
    "formatos": ["multipart/form-data: …", "application/json: …"],
    "autenticacion": "Encabezado X-Api-Key …",
    "idempotencia": "La misma referencia no se registra dos veces …"
  },
  "campos": [
    { "nombre": "referencia", "tipo": "texto(120)", "obligatorio": true, "porDefecto": null, "descripcion": "…", "valores": null },
    { "nombre": "tipoDocumental", "tipo": "código", "obligatorio": true, "porDefecto": null, "descripcion": "Tipo documental.",
      "valores": [ { "codigo": "OFI", "nombre": "Oficio" }, { "codigo": "MEM", "nombre": "Memorando" } ] },
    { "nombre": "nivelAcceso", "tipo": "código", "obligatorio": false, "porDefecto": "INT", "valores": [ … ] }
  ],
  "corresponsal": { "descripcion": "…", "campos": [ … ] },
  "modeloProductor": "Organico",
  "archivo": { "tamanoMaximoMb": 50, "extensiones": ["pdf", "docx", "xlsx", "txt", "png", "jpg", "xml", "zip", "msg", "eml"] }
}
```

**Contenido de la respuesta**

- **`campos`:** cada campo de la solicitud con su tipo, si es obligatorio, su valor por defecto y los valores admitidos.
  - `tipoDocumental`: tipos activos, sin los que genera el propio sistema (`IDX`, `VPU`).
  - `nivelAcceso`: solo los niveles que **esta cuenta** puede usar.
  - `soporte` y `canalRecepcion`: catálogos activos.
  - `serie`: series y subseries activas del cuadro de clasificación.
  - `unidad`: unidades activas.
  - `areaProductora` y `procesoProductor`: nodos activos de la estructura.
  - `expediente`: aparece como obligatorio si la organización exige expediente.
- **`modeloProductor`:** `Organico`, `Procesos` o `Ambos`. Indica qué productor se exige a los documentos sin expediente.
- **`archivo`:** tamaño máximo y extensiones permitidas, según la parametrización.

### 6.2 `GET /personas`

Busca personas internas activas por nombre, correo, usuario, cargo o unidad. Excluye las cuentas de servicio y devuelve
hasta 50 resultados.

| Parámetro | Tipo | Descripción |
| --- | --- | --- |
| `texto` | string, opcional | Texto a buscar, sin distinguir mayúsculas. |

```json
[
  {
    "usuario": "ana.mora@empresa.com",
    "nombreUsuario": "amora",
    "nombre": "Ana Mora Solís",
    "cargo": "Jefa de Patentes",
    "unidad": "FIN",
    "nombreUnidad": "Finanzas",
    "texto": "Ana Mora Solís, Jefa de Patentes, Finanzas"
  }
]
```

`usuario`, o `nombreUsuario`, es lo que se envía en `remitente.usuario`, `destinatarios[].usuario` o
`distribuir[].usuario`. `texto` es como quedará escrito en el documento.

### 6.3 `GET /entes-externos`

Busca entes externos activos del catálogo por nombre, siglas, contacto, identificación o correo. Devuelve hasta 50.

```json
[
  {
    "id": "01a242f9-d5c0-7757-8055-cd0269c1970e",
    "nombre": "Comercial La Esquina S.A.",
    "siglas": null,
    "identificacion": "3-101-123456",
    "contacto": "María Vargas",
    "cargo": "Representante legal",
    "correo": "mvargas@ejemplo.com",
    "telefono": "2222-0000",
    "texto": "María Vargas, Representante legal, Comercial La Esquina S.A."
  }
]
```

### 6.4 `GET /expedientes`

Busca, por código o título, expedientes **abiertos** a los que la cuenta de servicio tiene acceso. Devuelve los 50 más
recientes.

```json
[ { "codigo": "EXP-2026-0145", "titulo": "Patente comercial — Comercial La Esquina", "serie": "PAT", "nivelAcceso": "INT", "estado": "Abierto" } ]
```

### 6.5 `POST /documentos`

Registra un documento. Hay dos formatos:

**A. JSON con el archivo en Base64.** Recomendado para archivos de hasta unos 20 MB.

```http
POST /api/registro-externo/documentos
X-Api-Key: sgdi_…
Content-Type: application/json; charset=utf-8

{ "referencia": "VEN-2026-000381", "titulo": "…", "tipoDocumental": "OFI", …, "nombreArchivo": "solicitud.pdf", "archivoBase64": "JVBERi0x…" }
```

**B. `multipart/form-data`.** Recomendado para archivos grandes, porque no infla el tamaño en un 33 % como Base64.

| Parte | Contenido |
| --- | --- |
| `datos` | El mismo JSON, sin `archivoBase64` ni `nombreArchivo`. Use `Content-Type: application/json`. |
| `archivo` | El archivo. El nombre se toma del `filename` de la parte. |

```bash
curl -H "X-Api-Key: $SGDI_CLAVE" \
  -F 'datos=<datos.json;type=application/json' \
  -F 'archivo=@solicitud.pdf' \
  https://sgdi.empresa.com/api/registro-externo/documentos
```

**Cuerpo** (detalle en [7.1](#71-solicitudregistroexterno))

```json
{
  "referencia": "VEN-2026-000381",
  "titulo": "Solicitud de patente comercial",
  "tipoDocumental": "OFI",
  "nivelAcceso": "INT",
  "soporte": "ELE",
  "canalRecepcion": "VEN",
  "asunto": "Solicitud recibida por la ventanilla en línea",
  "fechaDocumento": "2026-12-04",
  "palabrasClave": "patente, comercio",
  "remitente": { "nombre": "Comercial La Esquina S.A.", "contacto": "María Vargas", "cargo": "Representante legal",
                 "identificacion": "3-101-123456", "correo": "mvargas@ejemplo.com" },
  "destinatarios": [ { "usuario": "ana.mora@empresa.com" } ],
  "unidad": "FIN",
  "distribuir": [
    { "unidad": "FIN", "usuario": "ana.mora@empresa.com", "tipo": "tramite", "instruccion": "Revisar requisitos", "fechaLimite": "2026-12-15" },
    { "unidad": "LEG", "tipo": "copia" }
  ],
  "sha256": "9f2c…",
  "nombreArchivo": "solicitud.pdf",
  "archivoBase64": "JVBERi0xLjcK…"
}
```

**Respuesta 201 Created.** El encabezado `Location` apunta a `/api/registro-externo/documentos/{referencia}`.

```json
{
  "estado": "Registrado",
  "mensaje": "Registrado y distribuido a 2 destino(s).",
  "documento": {
    "id": "01a242f9-d6ce-7a6e-8746-0a3d4447ffe3",
    "codigo": "DOC-2026-000547",
    "folio": null,
    "nivelAcceso": "INT",
    "referencia": "VEN-2026-000381",
    "expediente": null,
    "remitente": "María Vargas, Representante legal, Comercial La Esquina S.A.",
    "destinatario": "Ana Mora Solís, Jefa de Patentes, Finanzas",
    "url": "/api/documentos/01a242f9-d6ce-7a6e-8746-0a3d4447ffe3"
  },
  "distribuidas": 2,
  "entesExternosNuevos": [ { "id": "01a242f9-d5c0-…", "nombre": "Comercial La Esquina S.A.", "contacto": "María Vargas" } ]
}
```

- **`codigo`:** el número oficial de registro, el que se comunica al ciudadano o a la empresa.
- **`folio`:** número de orden dentro del expediente. Es `null` si el documento no va en un expediente.
- **`distribuidas`:** cuántos destinos se crearon. Si la distribución falla después del registro, el documento queda
  registrado igual: `distribuidas` vale 0 y `mensaje` lo explica.
- **`entesExternosNuevos`:** los entes que se agregaron al catálogo en esta solicitud.

**Otras respuestas**

| Código | Cuándo |
| --- | --- |
| `200` **Duplicado** | La referencia ya existe con el **mismo** archivo. Devuelve el `documento` ya registrado y no crea nada. |
| `400` | Datos por corregir (sección 10). |
| `401` / `403` | Credencial o permiso (sección 4). |
| `409` | La referencia ya existe con **otro** archivo, o se está registrando en paralelo (reintente). |
| `413` | El cuerpo supera el límite (sección 13). |
| `429` | Se superó el cupo por minuto (sección 13). |

### 6.6 `GET /documentos/{referencia}`

Devuelve el estado de un documento que registró **este sistema**. Un sistema no ve las referencias de otro. Sirve para
seguir el trámite: la distribución muestra quién lo recibió, quién lo atendió y qué respondió.

```json
{
  "id": "01a242f9-d6ce-7a6e-8746-0a3d4447ffe3",
  "codigo": "DOC-2026-000547",
  "titulo": "Solicitud de patente comercial",
  "estado": "Registrado",
  "nivelAcceso": "INT",
  "remitente": "María Vargas, Representante legal, Comercial La Esquina S.A.",
  "destinatario": "Ana Mora Solís, Jefa de Patentes, Finanzas",
  "folio": null,
  "expediente": null,
  "versiones": 1,
  "creadoEn": "2026-12-04T21:33:19.719991+00:00",
  "distribuciones": [
    { "unidad": "FIN", "persona": "ana.mora@empresa.com", "tipo": "Tramite", "estado": "Atendida", "fechaLimite": "2026-12-15",
      "recibidoEn": "2026-12-05T14:02:11+00:00", "atendidoEn": "2026-12-08T16:40:00+00:00", "respuesta": "Requisitos completos; se emite resolución." },
    { "unidad": "LEG", "persona": null, "tipo": "Copia", "estado": "Pendiente", "fechaLimite": null, "recibidoEn": null, "atendidoEn": null, "respuesta": null }
  ]
}
```

| Campo | Valores |
| --- | --- |
| `estado` (documento) | `Registrado` (vigente), `Anulado` o `Eliminado` (por disposición documental). |
| `distribuciones[].estado` | `Pendiente` (enviado), `Recibida` (la unidad o persona lo abrió), `Atendida` (respondida) o `Devuelta` (rechazada por quien la recibió). |

Si la referencia no existe para este sistema, responde `404`.

---

## 7. Modelos de datos

### 7.1 `SolicitudRegistroExterno`

| Campo | Tipo | Oblig. | Descripción y reglas |
| --- | --- | --- | --- |
| `referencia` | string ≤ 120 | **Sí** | Identificador único en su aplicación. Ver sección 9. |
| `titulo` | string ≤ 300 | **Sí** | Título del documento. |
| `tipoDocumental` | código ≤ 60 | **Sí** | Del catálogo `tipo_documental`. No admite `IDX` ni `VPU`. |
| `nivelAcceso` | código ≤ 10 | No | `PUB`, `INT` (por defecto), `CON` o `RES`. `RES` exige el permiso *Documentos restringidos*. |
| `soporte` | código ≤ 10 | No | Del catálogo `soporte`. Por defecto `ELE` (electrónico). |
| `canalRecepcion` | código ≤ 60 | Condic. | Del catálogo `canal_recepcion`: `VEN` (ventanilla), `COR` (correo), `MEN` (mensajería), `POR` (portal), `API`… **Obligatorio si hay `distribuir`.** |
| `remitente` | `Corresponsal` | Condic. | **Obligatorio si hay `canalRecepcion` o `distribuir`.** El texto resultante no puede pasar de 250 caracteres. |
| `destinatarios` | `Corresponsal[]` | No | Se guardan sin repetidos, separados por «; ». El total no puede pasar de 1000 caracteres. |
| `asunto` | string ≤ 2000 | No | Resumen. |
| `fechaDocumento` | fecha | No | Fecha del documento. |
| `palabrasClave` | string ≤ 500 | No | Separadas por coma. |
| `expediente` | código ≤ 30 | Condic. | Código de un expediente **abierto** con acceso *Editar*. Obligatorio si la organización exige expediente. |
| `serie` | código ≤ 60 | No | Serie o subserie para documentos **sin** expediente. Si hay expediente, se ignora. |
| `unidad` | código ≤ 30 | No | Unidad del documento. Por defecto, la de la cuenta de servicio. |
| `areaProductora` | código ≤ 60 | Condic. | Nodo de la estructura orgánica, para documentos sin expediente. Si no se envía, se deduce de la unidad. Lo exige el modelo `Organico` o `Ambos` cuando no se puede deducir. |
| `procesoProductor` | código ≤ 60 | Condic. | Nodo de la estructura por procesos, para documentos sin expediente. Lo exige el modelo `Procesos` o `Ambos`. |
| `distribuir` | `Distribucion[]` ≤ 50 | No | Destinos de la distribución. |
| `sha256` | hex(64) | No | Huella del archivo. Si no coincide, responde 400 y no registra nada. |
| `nombreArchivo` | string ≤ 260 | JSON: sí | Nombre con extensión. La extensión determina el tipo. |
| `archivoBase64` | string | JSON: sí | Contenido en Base64 estándar (RFC 4648), sin el prefijo `data:`. |

### 7.2 `Corresponsal`

Indique **exactamente una** de las tres formas:

| Forma | Campos | Resultado en el documento |
| --- | --- | --- |
| Persona interna | `usuario`: correo o nombre de usuario | «Nombre, Cargo, Unidad» |
| Ente del catálogo | `enteExternoId`: UUID | «Contacto, Cargo, Institución» |
| Ente por nombre | `nombre` (≤ 200), y opcionalmente `siglas` (≤ 30), `identificacion` (≤ 30), `contacto` (≤ 160), `cargo` (≤ 120), `correo` (≤ 254, correo válido) y `telefono` (≤ 40) | «Contacto, Cargo, Institución» |

**Ente por nombre.** SGDI busca un ente con el mismo `nombre` y el mismo `contacto`, sin distinguir mayúsculas:

- **Si lo encuentra activo,** lo usa con los datos del catálogo e ignora los datos enviados.
- **Si lo encuentra inactivo,** responde 400.
- **Si no lo encuentra,** lo agrega al catálogo y lo informa en `entesExternosNuevos`.

### 7.3 `Distribucion`

| Campo | Tipo | Oblig. | Descripción |
| --- | --- | --- | --- |
| `unidad` | código ≤ 30 | **Sí** | Unidad destino activa. |
| `usuario` | string ≤ 254 | No | Persona de **esa** unidad (correo o usuario). Si se omite, lo atiende cualquiera de la unidad. |
| `tipo` | `tramite` \| `copia` | No | Por defecto `tramite`. También se aceptan `trámite`, `informacion` e `información`. |
| `instruccion` | string ≤ 1000 | No | Indicación para quien lo recibe. |
| `fechaLimite` | fecha | No | Solo para `tramite`. Marca el documento como vencido en la bandeja. |

Además, no puede haber destinos repetidos (misma unidad y misma persona).

---

## 8. Reglas de negocio y validaciones

Las reglas son **las mismas de la pantalla**: el registro usa el mismo código de validación y guardado.

1. **Archivo.** No puede estar vacío. El tamaño y la extensión deben estar dentro de lo parametrizado. El tipo de
   contenido se decide por la extensión, no por lo que declare quien envía. Los tipos que un navegador ejecutaría (HTML,
   SVG, JS) se guardan como binarios.
2. **Catálogos.** El tipo documental, el nivel, el soporte y el canal deben existir y estar activos.
3. **Nivel de acceso.** `RES` requiere el permiso *Documentos restringidos* en el rol de la cuenta de servicio.
4. **Expediente.**
   - Debe existir, estar abierto y la cuenta debe tener acceso *Editar*.
   - El documento hereda del expediente el productor y la retención, y recibe el folio siguiente.
   - Si el parámetro *Exigir expediente* está activo, el expediente es obligatorio.
5. **Productor.** Sin expediente, se resuelve con el área o el proceso indicados, o con el área de la unidad. Si el modelo
   de productor lo exige y no se puede resolver, responde 400 en `areaProductora` o `procesoProductor`.
6. **Serie.** Si se indica, debe ser una serie o subserie activa, no una sección.
7. **Recepción.**
   - Con `canalRecepcion`, el `remitente` es obligatorio.
   - Con `distribuir`, son obligatorios `canalRecepcion` y `remitente`.
8. **Distribución.** Las unidades y personas deben estar activas. Cada persona debe pertenecer a la unidad indicada. No
   puede haber destinos repetidos.
9. **Avisos de distribución.** Si el documento es *Confidencial* o *Restringido*, el aviso a quien lo recibe muestra solo
   el código, no el título.

**Orden de validación.** SGDI valida en dos pasadas:

1. **Datos propios de la API:** formato, referencia, archivo, huella, corresponsales, distribución, expediente, unidad y
   productor por código. Devuelve **todos** los errores de esta pasada juntos.
2. **Núcleo de registro:** catálogos, nivel, acceso al expediente y productor. Corre solo si la primera pasada no tuvo
   errores, y se detiene en el **primer** error.

En la práctica, una solicitud bien armada se corrige en uno o dos intentos.

---

## 9. Idempotencia y reintentos

La `referencia` hace que **reintentar sea seguro**. Si hubo un corte de red, un tiempo de espera o un error 5xx, reenvíe
la misma solicitud con la misma referencia:

| Situación | Respuesta |
| --- | --- |
| La referencia no existe | `201 Registrado` |
| La referencia existe con el mismo archivo (misma SHA-256 que la versión 1) | `200 Duplicado`, con los datos del registro original |
| La referencia existe con otro archivo | `409` (ver 11.1 para una versión nueva) |
| Dos solicitudes simultáneas con la misma referencia | Una registra y la otra recibe `409`. Al reintentar, recibe `200 Duplicado`. |

**Recomendaciones**

- Use como referencia un identificador **estable** de su aplicación, por ejemplo `VEN-2026-000381`, no un número
  aleatorio por intento.
- Reintente con espera exponencial (1 s, 2 s, 4 s… hasta 5 intentos) solo ante `409` por concurrencia, `429`, `5xx` o
  errores de red. **No reintente** ante `400`, `401` o `403` sin corregir antes.
- Guarde en su aplicación el `codigo` y el `id` de SGDI junto a su referencia.

---

## 10. Errores

Todas las respuestas de error usan `application/problem+json`:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "Hay datos por corregir para registrar el documento.",
  "status": 400,
  "errors": {
    "titulo": ["Indique el título del documento."],
    "remitente": ["Indique una sola forma: «usuario» (persona interna), «enteExternoId» o «nombre» de un ente externo."],
    "destinatarios[0].usuario": ["No hay una persona interna activa «nadie@x.com»."],
    "distribuir[0].unidad": ["No hay una unidad activa «ZZZ»."],
    "nombreArchivo": ["El tipo «.exe» no está permitido. Permitidos: pdf, docx, …"]
  },
  "esquema": "/api/registro-externo/esquema",
  "traceId": "00-0062163408cfaa1941ac5e7782b935ae-e8ffc41eb87f6233-02",
  "correlacion": "0062163408cfaa1941ac5e7782b935ae"
}
```

- Las claves de `errors` usan los nombres de la API, con ruta para lo anidado, por ejemplo `remitente.usuario`,
  `destinatarios[1].nombre` o `distribuir[0].fechaLimite`.
- Los errores que no son de validación (`401`, `403`, `404`, `409`, `429`) traen `detail` en lugar de `errors`.
- Al pedir soporte, indique la **`correlacion`**: con ella se ubica la solicitud en los registros y en la bitácora.

| HTTP | Significado | Qué hacer |
| --- | --- | --- |
| 400 | Datos por corregir | Corregir según `errors`. No reintentar igual. |
| 401 | Sin clave, clave inválida, vencida o desactivada, o IP no permitida | Revisar la clave y las redes permitidas. |
| 403 | Sesión de persona, o la cuenta no tiene el permiso | Usar la clave del sistema o pedir el rol. |
| 404 | Referencia inexistente (consulta) | Verificar la referencia. |
| 409 | Referencia con otro archivo, o registro simultáneo | Ver la sección 9. |
| 413 | Cuerpo demasiado grande | Usar multipart o reducir el archivo. |
| 429 | Cupo por minuto agotado | Esperar y reintentar con espera exponencial. |
| 5xx | Error del servidor | Reintentar (es idempotente). Si persiste, reportar la `correlacion`. |

### Mensajes de validación frecuentes

| Campo | Mensaje | Causa |
| --- | --- | --- |
| `referencia` | Indique la referencia del documento en su aplicación… | Falta la referencia. |
| `tipoDocumental` | Tipo documental no válido. / Ese tipo documental lo genera el sistema. | El código no existe o está inactivo, o es `IDX` o `VPU`. |
| `nivelAcceso` | No puede clasificar como restringido sin el permiso correspondiente. | `RES` sin el permiso. |
| `archivo` / `nombreArchivo` | El tipo «.x» no está permitido… / supera el máximo de N MB / está vacío | Extensión, tamaño o contenido. |
| `archivoBase64` | No es Base64 válido. | Contenido mal codificado o con el prefijo `data:`. |
| `sha256` | La huella SHA-256 no coincide… | El archivo se alteró o se cortó en el camino. |
| `remitente` | Indique quién lo envía. | Hay canal o distribución sin remitente. |
| `canalRecepcion` | Para distribuir, indique por qué canal llegó… | Hay distribución sin canal. |
| `expediente` | No hay un expediente «…». / El expediente está cerrado. / Su acceso a ese expediente no le permite agregarle documentos. | Código, estado o acceso. |
| `areaProductora` | Indique el área productora… | Sin expediente, sin área y sin unidad que la determine. |
| `distribuir[i].usuario` | La persona no pertenece a la unidad indicada. | La persona es de otra unidad. |
| `distribuir[i].fechaLimite` | La fecha límite es solo para trámite. | Una copia con fecha límite. |

---

## 11. Operaciones complementarias

Con la misma clave, el sistema puede usar estas rutas de la API general de documentos, sujetas a sus permisos y accesos.

### 11.1 Agregar una versión

```http
POST /api/documentos/{id}/versiones
X-Api-Key: sgdi_…
Content-Type: multipart/form-data

archivo=<archivo>   comentario=<texto opcional, ≤ 500>
```

Responde `200 { "numero": 2 }`. Solo para documentos vigentes cuyo expediente no esté cerrado. Requiere acceso *Editar*.

### 11.2 Ficha, distribución y contenido

| Método | Ruta | Uso | Permiso |
| --- | --- | --- | --- |
| `GET` | `/api/documentos/{id}` | Ficha completa con las versiones (huella, tamaño, autor). | `documentos.ver` |
| `GET` | `/api/documentos/{id}/distribuciones` | Detalle de la distribución. | `documentos.ver` |
| `POST` | `/api/documentos/{id}/distribuciones` | Distribuir más tarde, con identificadores internos de unidad y persona. | `documentos.crear` o `recepcion.gestionar` |
| `GET` | `/api/documentos/{id}/versiones/{n}/contenido` | Descargar una versión. | `documentos.descargar` |
| `POST` | `/api/documentos/{id}/versiones/{n}/verificar` | Verificar la integridad: SGDI recalcula la huella. | `documentos.ver` |

El cuerpo de `POST /api/documentos/{id}/distribuciones` es:

```json
{ "destinos": [ { "unidadId": "…", "usuarioId": null, "tipo": "Tramite", "instruccion": "…", "fechaLimite": "2026-12-15" } ] }
```

---

## 12. Webhooks

En lugar de consultar periódicamente, la aplicación puede **recibir avisos**. La persona administradora los configura en
*Sistemas conectados › Webhooks*: indica la URL HTTPS de la aplicación y los eventos. Al crear la suscripción, SGDI
muestra **una vez** un secreto `whsec_…`.

**Eventos útiles para el registro externo**

| Evento | Cuándo |
| --- | --- |
| `documento.registro` | Se registró un documento. |
| `documento.distribucion` | Se distribuyó. |
| `distribucion.atencion` | Una unidad o persona atendió la distribución. |
| `documento.nueva_version` | Se agregó una versión. |
| `documento.anulacion` | Se anuló. |
| `documento.firma` / `documento.firma_certificada` | Se firmó. |
| `documento.traslado` / `documento.reclasificacion` | Se movió de expediente o se reclasificó. |

**Entrega**

```http
POST https://su-aplicacion.ejemplo/sgdi/eventos
Content-Type: application/json
User-Agent: SGDI-Webhooks/1.0
X-Sgdi-Evento: distribucion.atencion
X-Sgdi-Entrega: 5e0c1d1a-…          (identificador único de la entrega; sirve para descartar repetidas)
X-Sgdi-Firma: t=1764884400,v1=3b9f…  (HMAC-SHA256)

{ "id": "8c1e…", "evento": "distribucion.atencion", "fecha": "2026-12-08T16:40:00+00:00",
  "entidad": { "tipo": "Documento", "id": "01a242f9-d6ce-7a6e-8746-0a3d4447ffe3" } }
```

El cuerpo lleva **solo identificadores**, nunca datos del documento. La aplicación consulta el detalle con su clave, por
ejemplo con `GET /api/registro-externo/documentos/{referencia}` o `GET /api/documentos/{id}`.

**Verificación de la firma** (obligatoria)

1. Separe `t` y `v1` del encabezado `X-Sgdi-Firma`.
2. Calcule `HMAC-SHA256(secreto, "{t}.{cuerpo}")` sobre el **cuerpo crudo**, tal como llegó, y páselo a hexadecimal en
   minúsculas.
3. Compárelo con `v1` en tiempo constante.
4. Rechace la entrega si `t` tiene más de 5 minutos de diferencia, para evitar reenvíos.

```csharp
static bool FirmaValida(string encabezado, string cuerpoCrudo, string secreto)
{
    var partes = encabezado.Split(',').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => p[1]);
    var t = long.Parse(partes["t"]);
    if (Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - t) > 300) return false;
    var esperado = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secreto), Encoding.UTF8.GetBytes($"{t}.{cuerpoCrudo}"))).ToLowerInvariant();
    return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(esperado), Encoding.ASCII.GetBytes(partes["v1"]));
}
```

```python
import hmac, hashlib, time
def firma_valida(encabezado: str, cuerpo_crudo: bytes, secreto: str) -> bool:
    p = dict(x.split("=", 1) for x in encabezado.split(","))
    if abs(time.time() - int(p["t"])) > 300: return False
    esperado = hmac.new(secreto.encode(), f'{p["t"]}.'.encode() + cuerpo_crudo, hashlib.sha256).hexdigest()
    return hmac.compare_digest(esperado, p["v1"])
```

**Reintentos y garantías**

- **Respuesta esperada.** La aplicación debe responder `2xx` en menos de 10 segundos. Conviene encolar el aviso y
  procesarlo aparte.
- **Reintentos.** Si no hay `2xx`, SGDI reintenta a los 1 y 5 minutos, a los 30 minutos y a las 2 y 12 horas. Después
  marca la entrega como fallida.
- **Pausa automática.** Tras 20 fallos seguidos, SGDI **pausa** la suscripción; se reactiva desde la pantalla.
- **Entregas repetidas.** Una misma entrega puede llegar más de una vez. Descarte las repetidas por `X-Sgdi-Entrega`.
- **Orden.** El orden de llegada no está garantizado. Use `fecha`.
- **Destinos.** Solo HTTPS, sin usuario ni contraseña en la URL y sin direcciones de red privada, salvo configuración
  expresa del servidor.
- **Prueba.** Desde la pantalla se puede enviar un evento `ping` y consultar el historial de entregas.

---

## 13. Límites

| Límite | Valor | Configurable |
| --- | --- | --- |
| Solicitudes por minuto, por clave | 600 (ventana fija de 1 minuto). Al superarlo, responde `429`. | `Seguridad:LimiteApiPorMinuto` |
| Tamaño del archivo | El de la parametrización (por defecto 50 MB). | *Parametrización › Documentos* |
| Extensiones | Las de la parametrización. | *Parametrización › Documentos* |
| Base64 en JSON | Hasta 70 MB de texto, unos 52 MB de archivo. | No |
| Cuerpo de la solicitud | Unos 71 MB en esta ruta. | No |
| Destinos de distribución | 50 por solicitud. | No |
| Resultados de búsqueda | 50 en personas, entes y expedientes. | No |
| Remitente / destinatarios | 250 / 1000 caracteres de texto final. | No |

---

## 14. Ejemplos completos

### 14.1 PowerShell

```powershell
$clave = $env:SGDI_CLAVE
$base  = 'https://sgdi.empresa.com/api/registro-externo'
$cuerpo = @{
  referencia     = 'VEN-2026-000381'
  titulo         = 'Solicitud de patente comercial'
  tipoDocumental = 'OFI'
  canalRecepcion = 'VEN'
  remitente      = @{ nombre = 'Comercial La Esquina S.A.'; contacto = 'María Vargas'; cargo = 'Representante legal' }
  destinatarios  = @(@{ usuario = 'ana.mora@empresa.com' })
  unidad         = 'FIN'
  distribuir     = @(@{ unidad = 'FIN'; tipo = 'tramite'; fechaLimite = '2026-12-15' })
  nombreArchivo  = 'solicitud.pdf'
  archivoBase64  = [Convert]::ToBase64String([IO.File]::ReadAllBytes('C:\tramites\solicitud.pdf'))
} | ConvertTo-Json -Depth 5

$r = Invoke-RestMethod "$base/documentos" -Method Post -Headers @{ 'X-Api-Key' = $clave } `
       -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($cuerpo))
"$($r.estado): $($r.documento.codigo)"
```

### 14.2 curl (multipart)

```bash
cat > datos.json <<'EOF'
{ "referencia": "VEN-2026-000381", "titulo": "Solicitud de patente comercial", "tipoDocumental": "OFI",
  "canalRecepcion": "VEN", "remitente": { "nombre": "Comercial La Esquina S.A.", "contacto": "María Vargas" },
  "unidad": "FIN", "distribuir": [ { "unidad": "FIN", "tipo": "tramite" } ] }
EOF
curl -sS -H "X-Api-Key: $SGDI_CLAVE" \
     -F 'datos=<datos.json;type=application/json' -F 'archivo=@solicitud.pdf' \
     https://sgdi.empresa.com/api/registro-externo/documentos
```

### 14.3 C# (.NET)

```csharp
using System.Net.Http.Json;
using System.Security.Cryptography;

var http = new HttpClient { BaseAddress = new Uri("https://sgdi.empresa.com/") };
http.DefaultRequestHeaders.Add("X-Api-Key", Environment.GetEnvironmentVariable("SGDI_CLAVE"));

var bytes = await File.ReadAllBytesAsync("solicitud.pdf");
var solicitud = new
{
    referencia = "VEN-2026-000381",
    titulo = "Solicitud de patente comercial",
    tipoDocumental = "OFI",
    canalRecepcion = "VEN",
    remitente = new { nombre = "Comercial La Esquina S.A.", contacto = "María Vargas" },
    destinatarios = new[] { new { usuario = "ana.mora@empresa.com" } },
    unidad = "FIN",
    distribuir = new[] { new { unidad = "FIN", tipo = "tramite", fechaLimite = "2026-12-15" } },
    sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
    nombreArchivo = "solicitud.pdf",
    archivoBase64 = Convert.ToBase64String(bytes),
};

using var r = await http.PostAsJsonAsync("api/registro-externo/documentos", solicitud);
if (r.IsSuccessStatusCode)
{
    var res = await r.Content.ReadFromJsonAsync<JsonElement>();
    Console.WriteLine($"{res.GetProperty("estado")}: {res.GetProperty("documento").GetProperty("codigo")}");
}
else Console.WriteLine($"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
```

### 14.4 Python

```python
import base64, hashlib, os, requests

base = "https://sgdi.empresa.com/api/registro-externo"
cab = {"X-Api-Key": os.environ["SGDI_CLAVE"]}
contenido = open("solicitud.pdf", "rb").read()

r = requests.post(f"{base}/documentos", headers=cab, timeout=60, json={
    "referencia": "VEN-2026-000381",
    "titulo": "Solicitud de patente comercial",
    "tipoDocumental": "OFI",
    "canalRecepcion": "VEN",
    "remitente": {"nombre": "Comercial La Esquina S.A.", "contacto": "María Vargas"},
    "destinatarios": [{"usuario": "ana.mora@empresa.com"}],
    "unidad": "FIN",
    "distribuir": [{"unidad": "FIN", "tipo": "tramite", "fechaLimite": "2026-12-15"}],
    "sha256": hashlib.sha256(contenido).hexdigest(),
    "nombreArchivo": "solicitud.pdf",
    "archivoBase64": base64.b64encode(contenido).decode(),
})
if r.status_code in (200, 201):
    print(r.json()["estado"], r.json()["documento"]["codigo"])
else:
    print(r.status_code, r.json().get("errors") or r.json().get("detail"))

# Seguimiento
print(requests.get(f"{base}/documentos/VEN-2026-000381", headers=cab, timeout=30).json()["distribuciones"])
```

### 14.5 JavaScript (Node 18+)

```js
import { readFile } from 'node:fs/promises';
import { createHash } from 'node:crypto';

const contenido = await readFile('solicitud.pdf');
const r = await fetch('https://sgdi.empresa.com/api/registro-externo/documentos', {
  method: 'POST',
  headers: { 'X-Api-Key': process.env.SGDI_CLAVE, 'Content-Type': 'application/json' },
  body: JSON.stringify({
    referencia: 'VEN-2026-000381', titulo: 'Solicitud de patente comercial', tipoDocumental: 'OFI', canalRecepcion: 'VEN',
    remitente: { nombre: 'Comercial La Esquina S.A.', contacto: 'María Vargas' },
    unidad: 'FIN', distribuir: [{ unidad: 'FIN', tipo: 'tramite' }],
    sha256: createHash('sha256').update(contenido).digest('hex'),
    nombreArchivo: 'solicitud.pdf', archivoBase64: contenido.toString('base64'),
  }),
});
console.log(r.status, await r.json());
```

---

## 15. Lista de verificación para la puesta en marcha

**Configuración en SGDI**

- [ ] El sistema está conectado con tipo **API** y un rol con *Crear documentos*. Si usa `RES`, también *Documentos
      restringidos*.
- [ ] La cuenta de servicio tiene unidad, o la aplicación envía `unidad` o `areaProductora` según el modelo de productor.
- [ ] Están definidas las redes permitidas de los servidores de la aplicación.
- [ ] Están el canal de recepción (`VEN`, `POR` o `API`) y los tipos documentales que usará la aplicación.

**En la aplicación**

- [ ] La clave está en la bóveda de secretos, no en el código ni en los registros.
- [ ] La referencia es estable y los reintentos son idempotentes (sección 9).
- [ ] Muestra al usuario el **código** devuelto (`DOC-…`).
- [ ] Trata `400` (mostrar o corregir), `409`, `429` y `5xx` (reintentar).
- [ ] Si usa webhooks, verifica la firma y descarta las entregas repetidas por `X-Sgdi-Entrega`.

**Prueba de aceptación**

- [ ] Registro, reenvío (`Duplicado`), consulta por referencia, y distribución atendida desde la bandeja con el evento
      `distribucion.atencion`.

---

## 16. Preguntas frecuentes

**¿Puedo enviar el remitente como texto libre?** No. Como en la pantalla, se elige una persona interna o un ente externo.
Si el ente no existe, envíe `nombre` y SGDI lo agrega al catálogo.

**¿Cómo envío varios destinatarios?** En la lista `destinatarios`. Puede mezclar personas internas y entes externos.

**¿Qué pasa si la distribución falla después de registrar?** El documento queda registrado (`201`) con
`distribuidas: 0` y un `mensaje` que lo explica. Se distribuye luego desde SGDI o con
`POST /api/documentos/{id}/distribuciones`.

**¿Puedo cambiar los datos después?** No desde esta API. La edición de metadatos queda registrada en la bitácora con su
motivo y se hace en SGDI, por personas con permiso.

**¿Puedo anular un documento?** No desde esta API. La anulación es un acto administrativo con motivo y se hace en SGDI.

**¿El documento queda firmado?** No. Se registra el archivo tal como llegó, sin modificarlo; si ya venía firmado, la firma
se conserva intacta. La firma de documentos en SGDI se hace desde la ficha del documento, por personas autorizadas.

**¿Hay un ambiente de pruebas?** Use una instalación de pruebas de SGDI con su propia clave. Nunca use la clave de
producción para pruebas.

**¿Dónde está la especificación para generar un cliente?** En [`openapi-registro-externo.yaml`](openapi-registro-externo.yaml).
