# SGDI — Arquitectura

## Visión general

```
Navegador (Angular 22)  ──HTTPS──▶  nginx  ──/api──▶  API .NET 11 (Minimal API)  ──▶  PostgreSQL 17
   token en memoria                 mismo origen        JWT corto + cookie de          bitácora de solo inserción
   cookie HttpOnly de renovación                        renovación rotativa            (disparadores)
```

| Capa | Proyecto / carpeta | Responsabilidad |
| --- | --- | --- |
| Dominio | `backend/src/Sgdi.Dominio` | Entidades y reglas puras: usuarios, roles, permisos, sesiones, parámetros, catálogos, menú, bitácora. Sin dependencias. |
| Infraestructura | `backend/src/Sgdi.Infraestructura` | EF Core + Npgsql (snake_case, migraciones), interceptor de auditoría, sellado y verificación de la bitácora, contraseñas, MFA, permisos, parámetros, semilla. |
| API | `backend/src/Sgdi.Api` | Endpoints por funcionalidad (`Funciones/`), autenticación JWT, autorización por permiso, límites de solicitudes, ProblemDetails, cabeceras de seguridad, salud. |
| Pruebas | `backend/tests/Sgdi.Pruebas` | xUnit: cadena de la bitácora, interceptor, validación de parámetros, política de contraseñas. |
| Web | `frontend/` | Angular 22 standalone, signals, zoneless, carga diferida por pantalla, estilos del prototipo aprobado. |

## Seguridad

- **Contraseñas**: PBKDF2-HMAC-SHA512 (ASP.NET Core Identity), política parametrizable (longitud, complejidad, vigencia),
  bloqueo tras N intentos, respuesta uniforme que no revela si el usuario existe.
- **Verificación en dos pasos**: TOTP (RFC 6238), secreto cifrado con Data Protection (claves guardadas en la base),
  puede hacerse obligatoria desde Parametrización.
- **Sesiones**: token de acceso de 10 minutos (parametrizable) que solo vive en memoria del navegador; token de renovación
  en cookie `HttpOnly; Secure; SameSite=Strict`, rotativo, con detección de reutilización (revoca la sesión), límite de
  sesiones simultáneas y cierre por inactividad.
- **Revocación inmediata**: los permisos no viajan en el token. Cada solicitud valida que la cuenta siga activa, que el
  «sello de seguridad» coincida y que la sesión siga abierta (caché de 30–60 s invalidada en cada cambio).
- **Autorización**: 17 permisos atómicos en un catálogo definido por código; los roles son combinaciones parametrizables con
  vigencia opcional (elevación temporal). Segregación de funciones: nadie modifica sus propios roles ni los permisos de un rol
  que tiene. Todo acceso denegado queda en la bitácora con el permiso que faltó.
- **Cabeceras**: `nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy`, `Permissions-Policy`, CSP en nginx, HSTS fuera de
  desarrollo, `Cache-Control: no-store` en la API. Límite de solicitudes en los endpoints de autenticación.
- **Secretos**: fuera del repositorio (user-secrets en desarrollo, variables de entorno en contenedores). La API no arranca
  en producción sin `Jwt:Clave` de al menos 32 bytes.

## Bitácora

1. **Captura automática**: un interceptor de EF Core registra, en la misma transacción, cada alta, cambio o baja de entidades
   `IAuditable` con los valores anteriores y nuevos (solo los campos que cambiaron; los marcados `[Sensible]` se enmascaran).
2. **Eventos explícitos**: ingresos, fallos, bloqueos, accesos denegados, cambios de contraseña y MFA, revocaciones,
   consultas y exportaciones de la propia bitácora («auditar a quien audita»), cada uno con IP, navegador, sesión y correlación.
3. **Sellado encadenado**: un servicio en segundo plano asigna a cada evento una secuencia y una huella SHA-256 que incluye la
   del evento anterior (candado consultivo para varias instancias). Alterar, insertar o borrar un evento rompe la cadena.
4. **Inmutabilidad en el motor**: disparadores de PostgreSQL rechazan `UPDATE` (salvo el sellado único), `DELETE` y `TRUNCATE`.
5. **Verificación**: `POST /api/bitacora/verificar` recalcula la cadena completa e informa la primera secuencia rota.

## Parametrización

- `parametros`: valores tipados (texto, entero con mínimo y máximo, booleano, color, lista, URL, correo, JSON) con valor por defecto,
  validación en el servidor, caché e invalidación inmediata. Los públicos (marca, colores, formato de fecha, inactividad) llegan a la
  interfaz sin sesión.
- `catalogos`: listas de valores (niveles de acceso, tipos documentales, soportes, canales…) creables desde la interfaz.
- `menu`: título, grupo, ícono, orden, permiso exigido y visibilidad de cada opción. Cada persona ve solo lo que puede usar.
- `unidades`: estructura organizacional jerárquica.

## Documentos y almacenamiento cifrado (fase 2)

- **Expedientes y documentos**: consecutivos atómicos parametrizables (`EXP-2026-0001`, `DOC-2026-000001`) con
  `INSERT … ON CONFLICT … RETURNING`; metadatos validados contra los catálogos; versiones ilimitadas; anulación con motivo
  (nunca se borra); un expediente cerrado no admite documentos ni versiones.
- **Control de acceso por atributos (ABAC)** sobre nivel y unidad, aplicado en listas, fichas, descargas e historial:
  público e interno → quien tenga `documentos.ver`; confidencial → su unidad, quien lo registró o `documentos.confidenciales`;
  restringido → `documentos.restringidos` y su unidad o autoría. Lo que no se puede ver responde 404 y queda en la bitácora.
- **Cifrado envolvente**: cada versión tiene su propia clave AES-256 (DEK); el archivo se cifra con AES-256-GCM en segmentos
  de 1 MiB (formato `SGDI1`, nonce por segmento, índice y marca de último segmento autenticados: detecta alteración, reordenamiento
  y truncado) y se procesa en flujo. La DEK se guarda envuelta con la clave maestra (KEK) activa; rotar la KEK no obliga a recifrar.
  `IProveedorKek` permite pasar a Azure Key Vault o un HSM sin tocar el resto. La huella SHA-256 del original se registra y se
  comprueba al descifrar.
- **Proveedores**: sistema de archivos o NAS (UNC/SMB/NFS, escritura atómica y solo lectura), Amazon S3 o compatible
  (probado con SeaweedFS; con Object Lock en el bucket queda en modo WORM) y SharePoint Online por Microsoft Graph
  (aplicación de Entra ID con `Sites.Selected`, sesión de carga para archivos grandes). El proveedor solo recibe contenido cifrado.
- **Reglas parametrizables**: proveedor predeterminado y proveedores para confidenciales y restringidos, tamaño máximo y
  extensiones permitidas, exigir expediente.
- **Bitácora**: registro, consulta de ficha, visualización, descarga, nueva versión, verificación, anulación, accesos no
  visibles y pruebas de almacenamiento; el historial de cada documento se arma desde la bitácora.

> SharePoint está implementado pero **no se ha probado contra un inquilino real**: requiere registrar la aplicación en Entra ID.

## Archivo: clasificación, retención, préstamos y distribución (fase 3)

- **Cuadro de clasificación** (`clasificacion`): secciones, series y subseries con jerarquía validada (sección › serie › subserie,
  sin ciclos). Cada serie o subserie lleva su **tabla de retención**: años en el archivo de gestión, años en el central, disposición
  final (conservación, eliminación o selección), nivel de acceso sugerido y justificación. Se exporta en CSV. Los expedientes se
  clasifican con el código de una serie activa (sustituye al antiguo catálogo `serie_documental`, cuyas entradas se importaron).
- **Ciclo de vida** (`Expediente.Fase`): gestión → central → histórico o eliminado. El plazo de gestión corre desde el cierre; el
  central, desde la transferencia (o desde el vencimiento de gestión si se transfirió antes). Las reglas viven en `Retencion`
  (probadas con pruebas unitarias). Fuera del archivo de gestión un expediente no se reabre ni se modifica.
- **Actas de disposición** (`actas_disposicion`): transferencia, conservación o eliminación de uno o varios expedientes a los que
  hoy corresponda esa acción. Flujo: propuesta (`disposicion.gestionar`) → aprobación o rechazo por **otra persona**
  (`disposicion.aprobar`; la autoaprobación se rechaza y queda en la bitácora) → ejecución. Se revalida en cada paso (bloqueos,
  otras actas, préstamos físicos pendientes). El acta guarda un resumen de cada expediente (código, título, documentos, versiones,
  bytes) como evidencia permanente.
- **Eliminación criptográfica**: ejecutar una eliminación descarta la DEK de cada versión y borra el objeto cifrado del proveedor.
  Aunque quedaran copias (versionado de S3, respaldos, WORM) el contenido es irrecuperable. Se conservan los metadatos, el acta y
  la bitácora; las descargas responden 410.
- **Bloqueo legal** (`expedientes.bloqueo_legal`): suspende la transferencia y la eliminación mientras dure; activarlo y levantarlo
  exige motivo y queda en la bitácora con severidad alta.
- **Préstamos**: digital o físico, con días parametrizables (por defecto y máximo). Lo aprueba quien gestiona préstamos, nunca quien
  lo pidió, y solo si él mismo puede ver el expediente. El préstamo **digital** vigente concede lectura del expediente y sus
  documentos (incluidos confidenciales y restringidos) sin permitir modificarlos; al vencer o devolverse, el acceso desaparece.
  El **físico** controla entrega y devolución; una carpeta no se presta dos veces a la vez. Buscar un expediente reservado por su
  código no revela el título.
- **Recepción y distribución**: la correspondencia entrante se registra con canal y remitente obligatorios y se distribuye en el
  mismo paso a unidades o personas, para trámite (con fecha límite sugerida parametrizable) o como copia. La distribución concede
  lectura del documento confidencial a quien lo recibe (los restringidos siguen exigiendo su permiso). **Mi bandeja** muestra lo
  recibido por la persona o su unidad: acuse de recibo, atención con respuesta o devolución; todo queda en la trazabilidad del
  documento y en la bitácora.
- **Permisos nuevos**: `clasificacion.gestionar`, `disposicion.gestionar`, `disposicion.aprobar`, `expedientes.bloqueo_legal`,
  `prestamos.solicitar`, `prestamos.gestionar`, `recepcion.gestionar`. Roles nuevos: **Archivista** y **Comité de disposición**.
- **Parámetros nuevos** (grupo Archivo): prefijos de actas (`ACD`) y préstamos (`PRE`), dígitos, días de préstamo por defecto y
  máximo, días para atender un trámite distribuido.

## Producción documental (fase 4)

- **Plantillas** (`plantillas`): oficio, memorando y acta de base; el cuerpo usa un marcado mínimo (párrafos, viñetas «- »,
  **negrita**) y variables `{{empresa}}`, `{{lugar}}`, `{{fecha}}`, `{{autor}}`, `{{cargo_autor}}`, `{{unidad}}`,
  `{{destinatario}}`, `{{asunto}}` (al crear o guardar) y `{{consecutivo}}`, `{{fecha_emision}}` (al emitir). Una variable
  desconocida se rechaza al guardar la plantilla; no se emite con variables sin completar.
- **Borradores** (`borradores`): los ven solo su autor, su revisor y su firmante. Circuito: redacción → revisión por otra
  persona (`documentos.revisar`; aprobar o devolver con observación) → emisión por el firmante (`documentos.firmar`). La revisión
  es obligatoria por parámetro (`redaccion.exigir_revision`). Guardado automático con control de concurrencia optimista
  (`revision`), vista previa en PDF con marca de agua.
- **Emisión**: en una sola transacción se asigna el consecutivo (sin huecos aunque falle), se genera el PDF con QuestPDF (bloque
  de firma con nombre, cargo, fecha y código de verificación, y pie con la URL de verificación), se calcula su SHA-256, se cifra
  y guarda como versión 1 del documento y se registra la firma.
- **Firma electrónica** (`firmas`): sella con ECDSA P-256 (`IProveedorSello`) un texto canónico con documento, versión, huella,
  firmante, calidad (firma o visto bueno), método de autenticación y fecha. Antes de firmar se vuelve a autenticar a la persona
  (código TOTP si tiene MFA; si no, contraseña, salvo que `firma.exigir_mfa` lo prohíba). También se firman o visan versiones
  ya registradas sin modificar el archivo (firma separada). Las claves rotan sin invalidar firmas antiguas y sus claves públicas se
  publican en `/api/publico/firma/claves`.
  > Es una firma electrónica avanzada del sistema, no la firma digital certificada con certificado personal de una autoridad
  > certificadora. Para esa, se implementa `IProveedorSello` con el proveedor correspondiente (tarjeta o token PKCS#11, HSM o
  > servicio de firma remota) y PAdES en el PDF.
- **Verificación pública** (`/verificar/{código}`, sin sesión y con límite de solicitudes): confirma la autenticidad del sello,
  que la versión registrada sigue íntegra y el estado del documento (anulado o eliminado); permite comparar un archivo con la
  huella firmada (solo se calcula el SHA-256, no se guarda). Muestra el título únicamente de los documentos públicos.
- **Búsqueda en el contenido** (`contenidos_texto`): un servicio en segundo plano descifra en memoria cada versión nueva y extrae
  su texto (PDF con PdfPig, Word/Excel/PowerPoint/OpenDocument, texto; imágenes con Tesseract `spa+eng`). Índice GIN sobre un
  `tsvector` generado con la configuración `sgdi_es` (español con raíces y sin distinguir tildes). Las consultas aceptan sintaxis
  de buscador web, aplican el control de acceso de los documentos y devuelven fragmentos resaltados.
  **El texto extraído no está cifrado**: por eso solo se indexan los niveles de `busqueda.niveles_indexados` (por defecto PUB e
  INT) y el texto se borra con la eliminación criptográfica.
- **Reportes** (`reportes.ver`): producción por mes (registrados y emitidos), documentos por tipo, nivel y unidad, expedientes
  por fase, préstamos, atención de distribuciones por unidad (vencidas y tiempo medio), almacenamiento, indexación y bitácora.
  Solo agregados; cada sección se exporta en CSV y la exportación queda en la bitácora.
- **Licencias de terceros**: QuestPDF se usa con licencia Community (gratuita para organizaciones con ingresos anuales menores
  a 1 millón de dólares; por encima se requiere licencia comercial). PdfPig: Apache 2.0. Tesseract: Apache 2.0.

## Permisos por documento y por expediente

- **Niveles** (cada uno incluye a los anteriores): *Ver* (ficha e historial), *Descargar* (el archivo), *Editar* (versiones,
  datos, distribuir, agregar documentos al expediente, cerrar o reabrir) y *Administrar* (anular y gestionar los accesos).
- **Reglas base**, sin configurar nada: quien registró el documento (o abrió el expediente) y el responsable → Administrar;
  su unidad → Editar; quien lo puede ver por su nivel de acceso, por distribución o por préstamo → Descargar (solo lectura).
- **Permisos explícitos** (`permisos_recurso`) para una persona, una unidad o un rol, con vencimiento y motivo: elevan el nivel y
  también dan visibilidad (por ejemplo, un confidencial compartido con alguien de otra unidad). Los restringidos siguen
  exigiendo el permiso global «ver restringidos».
- **Negación explícita**: quita todo acceso a ese sujeto aunque su rol, su unidad o un préstamo se lo dieran. No se puede negar a
  quien registró o es responsable, a la unidad dueña, a uno mismo ni a un rol propio (evita quedar fuera).
- **Herencia**: los documentos aplican también los permisos de su expediente; quien administra el documento puede desactivarla.
- **Rol y nivel se combinan**: el rol dice qué funciones puede usar la persona (descargar, crear, anular) y el nivel, sobre qué
  documentos. `accesos.gestionar_todos` da Administrar sobre todo lo que la persona puede ver.
- **Aplicación**: listas, fichas, búsquedas de contenido, historial y reportes usan el mismo filtro en SQL; las acciones
  verifican el nivel y responden 403 con la explicación (y queda en la bitácora `acceso.nivel_insuficiente`). Otorgar, negar,
  revocar y cambiar la herencia quedan en la bitácora; quien recibe un acceso recibe un aviso.

## Funciones de archivo (fase 7)

- **Foliado**: cada documento que entra a un expediente recibe el siguiente folio (consecutivo `folio:{expediente}`, sin huecos
  por concurrencia). Los folios no se reutilizan: si un documento se mueve a otro expediente, recibe un folio nuevo al final del
  destino y el traslado queda en la bitácora con ambos folios. La migración folió los documentos existentes por fecha de registro.
- **Índice electrónico**: al cerrar el expediente se genera un PDF (folio, código, fecha, tipo, título, páginas, versiones y
  SHA-256 de cada documento) sellado con la firma del sistema, y se guarda como documento del propio expediente (tipo `IDX`, sin
  folio). Cada regeneración es una versión nueva; si la generación falla, el cierre se mantiene y el fallo queda en la bitácora.
- **Archivo físico**: árbol de ubicaciones (edificio › depósito › estante › caja, u otro) con capacidad opcional. Las cajas
  guardan carpetas, no otras ubicaciones; no se admiten ciclos ni se desactiva una ubicación con contenido. Cada ingreso,
  reubicación o salida de la carpeta de un expediente es un movimiento con motivo, folios y, si corresponde, el acta de
  transferencia. Una carpeta prestada no se reubica hasta su devolución.
- **Edición y reclasificación**: la ficha se edita con nivel *Editar* mientras el documento está vigente y en gestión. Cambiar el
  nivel de acceso o la unidad es una **reclasificación**: exige *Administrar* y un motivo, queda en la bitácora de seguridad y,
  si cambia el nivel, se borra el texto indexado para recalcularlo con el nuevo nivel.
- **Retención de documentos sueltos**: un documento sin expediente puede llevar serie documental; su plazo corre desde la fecha
  del documento (o la de registro). Aparece en la retención junto a los expedientes, entra en actas de transferencia o
  eliminación (`actas_documentos`) y admite bloqueo legal propio.
- **OCR de PDF escaneados**: si un PDF no trae capa de texto, se rasteriza con Poppler (`pdftoppm`, 200 ppp, escala de grises)
  y cada página pasa por Tesseract (español e inglés), hasta el máximo de páginas parametrizado. El estado de la indexación y la
  reindexación (todo o por resultado) están en *Almacenamiento*, con el permiso `busqueda.administrar`.
- **Visor integrado**: PDF, imágenes y texto se descargan con el token, se descifran en memoria y se muestran dentro de la ficha
  desde una URL `blob:` que se libera al cerrar; la CSP de nginx admite `blob:` solo en `frame-src` e `img-src`. Cada apertura
  queda como `documento.visualizacion`.
- **Comparar versiones**: datos de ambas versiones lado a lado (formato, tamaño, páginas, huella, autor) y diferencias por línea
  del texto extraído. Exige nivel *Descargar* y queda en la bitácora.
- **Digitalización por lotes**: quien digitaliza crea el lote (destino, tipo y nivel comunes) y carga muchos PDF o imágenes; cada
  archivo se cifra al recibirlo. El sistema marca alertas (imagen muy liviana, duplicado dentro del lote, PDF sin texto, archivo
  dañado). Otra persona (`digitalizacion.controlar`, segregación parametrizable) aprueba o rechaza cada ítem con el visor; puede
  devolver el lote para corregir. Al cerrarlo, lo aprobado se registra como documentos (foliados si van a un expediente) sin
  volver a cifrar, y lo rechazado se destruye.

## Firma digital certificada (fase 8)

Detalle en [FIRMA-DIGITAL.md](FIRMA-DIGITAL.md). En resumen: la API orquesta sesiones de un solo uso entre el navegador y el
agente de escritorio (token en el enlace, código corto anti-relevo, vida corta); el servicio interno DSS prepara, arma y valida
PAdES B-LTA con anclas de confianza propias y revocación tomada de cada certificado; el PDF firmado es una versión nueva; un
inventario de sellos dispara el re-sellado. El ingreso con firma digital usa un reto atado a una cookie `HttpOnly` y exige
exactamente una cuenta activa con la identificación del certificado. Nunca se recibe el PIN ni llaves privadas de personas.

## Integraciones y sistemas conectados (fase 9)

Detalle en [INTEGRACIONES.md](INTEGRACIONES.md). Los ajustes de integración guardados en pantalla viven en `ajustes_integracion`
(secretos cifrados con Data Protection) y se cargan como una fuente de configuración con prioridad sobre archivos y variables;
al guardar se recarga en caliente. Los sistemas conectados se autentican con un esquema propio (`ClaveApi`) que se elige por
la cabecera, frente al token de sesión de las personas; actúan con una cuenta de servicio, así que reutilizan permisos y
accesos por documento. Los webhooks se encolan desde la bitácora (solo eventos publicables y exitosos) y un servicio de fondo
los entrega con reintentos. SCIM y la migración son módulos de administración con su propio permiso.

## Integraciones (fase 5)

- **Avisos** (`notificaciones`): cada evento relevante crea un aviso para quien debe actuar, nunca para quien lo provocó:
  distribución recibida (persona o toda la unidad), atendida o devuelta (a quien distribuyó), borrador enviado a revisión,
  aprobado o devuelto, pendiente de firma y emitido, préstamo solicitado (a quienes gestionan), aprobado o rechazado, acta
  propuesta (al comité), aprobada o rechazada. Los avisos de documentos confidenciales o restringidos muestran solo el código,
  nunca el título. La campana del encabezado muestra los no leídos (se actualiza cada minuto y al navegar).
- **Correo**: si `correo.habilitado` está activo y la persona no lo desactivó en su perfil, el aviso entra a una cola. Un servicio
  en segundo plano la despacha por SMTP (MailKit; `IProveedorCorreo` permite Graph, ACS u otro) con reintentos a 1, 5, 15 y
  60 minutos; el lote se reserva antes de enviar para que varias instancias no dupliquen. El correo es HTML sobrio con los colores
  y el nombre parametrizados y un botón a `sistema.url_publica` + la ruta del aviso. Hay correo de prueba y estado de la cola.
- **Resumen diario**: a la hora parametrizada (zona horaria de la empresa), un aviso por persona con trámites vencidos o por
  vencer en su bandeja, préstamos vencidos y borradores esperando su revisión o firma. La última ejecución queda en
  `tareas_programadas` para no repetir entre reinicios o instancias.
- **OpenID Connect** (`Autenticacion:Oidc:Proveedores:{id}`): flujo de código con PKCE (S256), `state` y `nonce` en una cookie
  protegida con Data Protection de 10 minutos (SameSite=Lax), canje con secreto de cliente y validación del `id_token` contra las
  claves publicadas por el proveedor (firma, emisor, audiencia, vigencia y nonce; si el proveedor rotó claves, se refrescan).
  La cuenta se encuentra por el vínculo proveedor + sujeto (`vinculos_externos`) o, la primera vez, por el correo verificado;
  opcionalmente se crea con el rol y la unidad por defecto. Cuenta inactiva o bloqueada se rechaza. El resultado viaja en el
  fragmento de la URL (`#oidc-ok`, `#oidc-error`, `#oidc-mfa`), que no llega a los servidores. La ruta de regreso solo admite
  rutas internas. `seguridad.oidc.omitir_mfa_local` decide si se pide además el TOTP local. Probado con Entra ID, Google,
  Keycloak y similares por diseño; en este repositorio, con un servidor OIDC de pruebas.
- **SAML 2.0** no se incluyó: los proveedores corporativos habituales (Entra ID, ADFS, Google Workspace, Keycloak, Okta) ofrecen
  OpenID Connect, que es más simple y seguro de operar.
- **Firma PAdES** (`FirmaPades`): si se configura el certificado de la organización (PKCS#12), cada documento emitido lleva
  además una firma digital CMS/PKCS#7 con SHA-256 incrustada en el PDF (PDFsharp), visible en cualquier lector y que invalida
  cualquier cambio posterior; opcionalmente con sello de tiempo de una TSA (RFC 3161). La verificación pública comprueba esa firma
  y detecta contenido agregado después de firmar. La firma con **certificado personal de firma digital** (tarjeta o token del
  firmante) requiere un componente en el equipo del usuario o un servicio de firma remota: el punto de integración es
  `IProveedorSello` y el paso de firma PAdES.

## Desarrollo local

```powershell
docker compose up -d postgres
```

La API (`sgdi-api` en `.claude/launch.json`) corre en http://localhost:5450 y aplica migraciones y semilla al iniciar en desarrollo.
La web (`sgdi-web`) corre en http://localhost:4410 con proxy a la API. Los secretos de desarrollo van en user-secrets
(`ConnectionStrings:Sgdi`, `Jwt:Clave`, `Semilla:ContrasenaAdministrador`).

Para probar el proveedor S3 en local: `docker compose --profile s3 up -d s3` (SeaweedFS en el puerto 9010) y crear el bucket
con `weed shell` → `s3.bucket.create -name sgdi`.

## Próximas fases

XAdES y CAdES (hoy solo PDF), agente para macOS y Linux, firma remota o en el teléfono cuando el BCCR la ofrezca (API CSC),
confirmación reforzada con tarjeta para cambios sensibles y, si se requiriera, SAML 2.0.
