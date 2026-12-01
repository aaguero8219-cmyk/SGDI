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
