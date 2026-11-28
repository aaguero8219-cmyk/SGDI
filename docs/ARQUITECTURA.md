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

Redacción con plantillas, firma digital, búsqueda de texto completo (OCR) y reportes: los módulos ya figuran en el menú con la
marca «en desarrollo».
