# Despliegue de SGDI en producción (Linux con Docker)

Todo corre en un servidor Linux con Docker. Solo el proxy HTTPS publica puertos (80 y 443); la base de datos, la API, la
web, el servicio de firma y los respaldos quedan en la red interna de Docker.

```
Internet ─► proxy (Caddy, HTTPS) ─► web (nginx: interfaz + /api) ─► api (.NET) ─► postgres
                                                                        └──────► firma (DSS, interno)
                                     respaldo (diario) ─► base + archivos ─► carpeta de respaldos
```

## 1. Requisitos

- Servidor Linux (2 vCPU y 4 GB de RAM como mínimo; 4 vCPU y 8 GB recomendados), con Docker Engine 24 o superior y el
  complemento `docker compose`.
- Un nombre DNS (por ejemplo `sgdi.empresa.com`) que apunte al servidor, y los puertos 80 y 443 abiertos. Si el servidor no
  tiene salida a Internet, use el certificado de la organización (ver `Caddyfile`).
- Un segundo disco o un NAS para los respaldos.
- Una bóveda de secretos de la organización para guardar las claves (sección 3).

## 2. Instalación

```sh
git clone <repositorio> /opt/sgdi && cd /opt/sgdi
cp deploy/.env.prod.ejemplo deploy/.env.prod
chmod 600 deploy/.env.prod
# Complete deploy/.env.prod (sección 3) y copie las raíces oficiales del BCCR en firma-servicio/anclas
docker compose -f deploy/compose.prod.yaml --env-file deploy/.env.prod up -d --build
docker compose -f deploy/compose.prod.yaml --env-file deploy/.env.prod ps
```

Al primer arranque, la API crea la base de datos y la cuenta `admin` con la contraseña de `SGDI_ADMIN_CLAVE`, que exige
cambiarla al ingresar. Después:

1. Ingrese como `admin`, cambie la contraseña y active la verificación en dos pasos.
2. Cree cuentas nominales para los administradores y desactive `admin`, o resérvela como cuenta de emergencia.
3. Borre `SGDI_ADMIN_CLAVE` de `deploy/.env.prod`.
4. Abra **Administración › Preparación para producción** y resuelva todo lo que aparezca como pendiente.

## 3. Claves

| Variable | Para qué | Cómo generarla |
| --- | --- | --- |
| `SGDI_DB_CLAVE` | Contraseña de PostgreSQL | `openssl rand -base64 24` |
| `SGDI_JWT_CLAVE` | Firma de las sesiones | `openssl rand -base64 48` |
| `SGDI_KEK` | Clave maestra que cifra los archivos y los secretos de integraciones | `openssl rand -base64 32` |
| `SGDI_FIRMA` | Clave de sello de las firmas electrónicas | ver `.env.ejemplo` en la raíz |
| `SGDI_FIRMA_SERVICIO_CLAVE` | Clave entre la API y el servicio de firma | `openssl rand -base64 32` |
| `SGDI_RESPALDO_CLAVE` | Cifrado de los paquetes de respaldo | `openssl rand -base64 32` |

> **Sin `SGDI_KEK` ni `SGDI_FIRMA` no se pueden leer los archivos ni verificar las firmas, aunque existan respaldos.**
> Guárdelas en la bóveda antes de poner el sistema en marcha. Para rotar la KEK, agregue la nueva y conserve la anterior
> en `Almacenamiento__Claves__Lista__<id>`.

## 4. Firma digital certificada

- Copie en `firma-servicio/anclas` (o en la carpeta de `SGDI_ANCLAS_DIR`) las raíces oficiales del BCCR: la cadena
  anterior y la nueva. Compare antes la huella SHA-256 con la que publica el BCCR.
- Configure `SGDI_FIRMA_TSA_URL` con la autoridad de sellado de tiempo de la jerarquía nacional.
- El servicio solo descarga certificados, CRL y OCSP de los dominios de la jerarquía nacional (`sinpe.fi.cr`,
  `firmadigital.go.cr` y `bccr.fi.cr`) y de la TSA configurada. Así la verificación pública no se puede usar para hacer
  solicitudes a la red interna. Si hace falta otro dominio, defina `SGDI_FIRMA_HOSTS` con la lista completa, separada
  por comas.
- En producción `SGDI_FIRMA_PRUEBAS` siempre es `false`; el compose de producción lo fija así.
- **Agente de firma.** Genere los paquetes firmados con `agente/empaquetar.ps1`. Necesita PowerShell 7, el Windows SDK
  (signtool) y el certificado de firma de código de la organización en el almacén de Windows o en un token. Deje el
  `.msi` en `deploy/descargas/` y cargue la versión, la ruta y el SHA-256 en **Integraciones › Agente**. Los agentes ya
  instalados se actualizan solos y verifican la firma, la huella y la versión del instalador.
- **Firma remota.** Configure el proveedor CSC real en **Integraciones › Firma remota**.

## 4b. Editor de documentos tipo Word (opcional)

«Redactar documento» puede usar un editor tipo Word dentro del navegador: estilos, tablas, imágenes, encabezado y pie
de página, control de cambios, comentarios y revisión ortográfica. Es **ONLYOFFICE Docs** (licencia AGPL-3.0)
autoalojado. Los documentos no salen del servidor.

- **Activar.** En `.env.prod`, ponga `COMPOSE_PROFILES=oficina` y un secreto propio en `SGDI_OFICINA_SECRETO`
  (`openssl rand -hex 32`). Luego ejecute `docker compose ... up -d`. El contenedor necesita unos **4 GB de RAM** y
  tarda uno o dos minutos en arrancar la primera vez.
- **Cómo se conecta.** El navegador abre el editor en `https://<dominio>/oficina/`; nginx de la web lo pasa al servicio.
  ONLYOFFICE descarga y devuelve los archivos por la red interna (`http://api:8080`). Para eso usa enlaces firmados
  que solo sirven para un borrador, una versión y un uso, y que vencen. Cada configuración y cada aviso de guardado van
  firmados con el secreto (JWT).
- **Plantillas.** En **Plantillas › Documento de Word**, diseñe la plantilla en el navegador o suba un `.docx` hecho en
  Word, con logotipo, encabezado, pie y estilos. Las variables se escriben entre llaves dobles, por ejemplo
  `{{destinatario}}`, `{{asunto}}` o `{{consecutivo}}`. La firma se marca con `{{bloque_firma}}`; si la plantilla no la
  trae, va al final.
- **Flujo.** Quien redacta edita en el navegador o descarga el `.docx`, lo trabaja en Word de escritorio y lo vuelve a
  subir. En revisión, el editor se abre con control de cambios. Al emitir, SGDI completa las variables, agrega el bloque
  de firma y el código de verificación, convierte a PDF con el mismo motor y lo sella con PAdES, como siempre.
- **Sin el servicio.** Si `SGDI_OFICINA_SECRETO` está vacío, la redacción sigue en texto con formato simple. Los
  borradores que ya estaban en Word muestran un aviso hasta que el servicio vuelva.
- **Respaldos.** Los `.docx` de borradores y plantillas se guardan cifrados con el resto de los archivos. El volumen
  `sgdi-oficina` solo guarda caché y no necesita respaldo.

## 5. Respaldos

El contenedor `respaldo` corre todos los días a `SGDI_RESPALDO_HORA`:

- `pg_dump` de la base, verificado con `pg_restore --list`;
- un `tar.gz` de los archivos, que ya están cifrados con la KEK;
- cifrado AES-256 del paquete si hay `SGDI_RESPALDO_CLAVE`;
- huellas SHA-256 del paquete;
- borrado de los paquetes de más de `SGDI_RESPALDO_DIAS` días.

El resultado del último respaldo aparece en *Preparación para producción* y lo revisa también el monitoreo.

```sh
# Respaldo inmediato
docker compose -f deploy/compose.prod.yaml --env-file deploy/.env.prod exec respaldo respaldar.sh
# Comprobar un respaldo sin tocar nada (huellas, descifrado y que el volcado se pueda leer)
docker compose -f deploy/compose.prod.yaml --env-file deploy/.env.prod run --rm --entrypoint restaurar.sh respaldo 20261201T083000Z
# Restaurar (DESTRUCTIVO: reemplaza la base y los archivos)
docker compose -f deploy/compose.prod.yaml --env-file deploy/.env.prod stop api
docker compose -f deploy/compose.prod.yaml --env-file deploy/.env.prod run --rm -v sgdi_sgdi-archivos:/restaurar --entrypoint restaurar.sh respaldo 20261201T083000Z --si
docker compose -f deploy/compose.prod.yaml --env-file deploy/.env.prod start api
```

- **Copia fuera del servidor.** Copie además la carpeta de respaldos fuera del servidor (otro sitio o la nube), por
  ejemplo con `rclone` o la réplica del NAS. Con `SGDI_RESPALDO_CLAVE` los paquetes salen cifrados.
- **Si los archivos están en S3 o SharePoint**, el respaldo de archivos solo cubre la carpeta local. Active el
  versionado del bucket o de la biblioteca.
- **Pruebe una restauración completa al menos cada tres meses**, en un servidor aparte. El procedimiento se probó al
  construir el kit:
  1. se generó un respaldo cifrado;
  2. se restauró en una base y un volumen nuevos;
  3. los conteos de documentos, versiones y eventos de bitácora coincidieron, y las huellas de los archivos fueron
     idénticas.

## 6. Monitoreo

- **Contenedores.** Docker revisa la salud de la API (`/salud`) y de la base; si fallan, los reinicia.
- **Vigilancia desde el servidor.** `deploy/monitoreo/vigilar.sh`, en el cron del servidor cada 5 minutos, revisa:
  - la salud de punta a punta por HTTPS;
  - el vencimiento del certificado;
  - el disco;
  - los contenedores caídos;
  - la antigüedad del último respaldo.
- **Avisos.** Llegan a `SGDI_ALERTA_URL` (Teams, Slack o similar) y por correo, solo cuando cambia el estado.
- **Registros.** Los de cada contenedor rotan solos (5 archivos de 20 MB). Para centralizarlos, cambie el controlador de
  registro de Docker.
- **Bitácora.** La bitácora de la aplicación es encadenada; su integridad se verifica desde **Seguridad › Bitácora**.

## 7. Actualizar de versión

```sh
cd /opt/sgdi && git pull
docker compose -f deploy/compose.prod.yaml --env-file deploy/.env.prod exec respaldo respaldar.sh   # respaldo antes
docker compose -f deploy/compose.prod.yaml --env-file deploy/.env.prod up -d --build
```

Las migraciones de la base se aplican al iniciar la API (`SGDI_MIGRAR=true`). Para usar imágenes ya construidas por la
CI en lugar de construir en el servidor, defina `SGDI_IMAGENES` y `SGDI_VERSION`.

## 8. Prueba de carga

`deploy/carga/carga.js` es un guion de [k6](https://k6.io) que simula personas consultando, buscando y registrando
documentos, con umbrales:

| Medida | Umbral |
| --- | --- |
| Listas | p95 < 0,8 s |
| Fichas | p95 < 0,6 s |
| Búsqueda | p95 < 1,5 s |
| Registro | p95 < 3 s |
| Errores | < 1 % |

Córralo contra un ambiente de **pruebas** con volumen de datos real (registra documentos):

```sh
docker run --rm -i -e SGDI_URL=https://sgdi-pruebas.empresa.com -e SGDI_USUARIO=carga -e SGDI_CLAVE=… \
  -e SGDI_USUARIOS=50 -e SGDI_DURACION=10m grafana/k6:0.57.0 run - < deploy/carga/carga.js
```
