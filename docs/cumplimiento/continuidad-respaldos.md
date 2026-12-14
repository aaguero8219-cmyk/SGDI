# Continuidad del servicio, respaldo y restauración de SGDI

| Dato | Valor |
| --- | --- |
| Versión | 1.0 |
| Fecha | 2026-12-12 |
| Ámbito | Instalación de producción con `deploy/compose.prod.yaml` (un servidor Linux con Docker) |
| Fuentes | `deploy/respaldo/respaldar.sh`, `deploy/respaldo/restaurar.sh`, `deploy/respaldo/programar.sh`, `deploy/respaldo/Dockerfile`, `deploy/compose.prod.yaml`, `deploy/monitoreo/vigilar.sh`, [deploy/LEAME.md](../../deploy/LEAME.md) |
| Leyenda de estados | Ver [LEAME.md](LEAME.md#3-leyenda-de-estados) |

Este documento es el procedimiento operativo (*runbook*) de respaldo, restauración y respuesta ante desastres. Los
comandos usan los nombres reales de los scripts y servicios del kit de despliegue. Ningún valor de clave aparece aquí:
las variables se citan por su nombre y sus valores viven en `deploy/.env.prod` (fuera del repositorio) y en la bóveda
de secretos de la institución.

## 1. Qué se respalda y qué no

### 1.1 Respaldo automático (contenedor `respaldo`)

El servicio `respaldo` de `deploy/compose.prod.yaml` se construye desde `deploy/respaldo/Dockerfile` (imagen
`postgres:17-alpine` con `openssl`, `tar` y `gzip`). Su punto de entrada, `programar.sh`, ejecuta `respaldar.sh` una vez
al día.

| Elemento | Cómo se respalda | Detalle |
| --- | --- | --- |
| Base de datos PostgreSQL (`sgdi`) | `pg_dump --format=custom --compress=6 --no-owner` → `base.dump` | Se comprueba que el volcado se pueda leer con `pg_restore --list` antes de darlo por bueno. Incluye metadatos, bitácora, parámetros, usuarios, claves de cada versión (DEK) envueltas con la KEK y claves de Data Protection cifradas con la KEK |
| Archivos de los documentos (volumen `sgdi-archivos` o carpeta `SGDI_ARCHIVOS_DIR`) | `tar -czf archivos.tar.gz archivos` | Los archivos **ya están cifrados** con AES-256-GCM; el contenedor monta el volumen en solo lectura |
| Cifrado del paquete | `openssl enc -aes-256-cbc -pbkdf2 -iter 600000 -salt` con `SGDI_RESPALDO_CLAVE` | Solo si la variable tiene valor; deja `base.dump.enc` y `archivos.tar.gz.enc` y borra los originales |
| Huellas | `sha256sum * > SHA256SUMS` | Se comprueban al restaurar |
| Marca del resultado | `/marca/ultimo.json` (volumen `sgdi-marca`) | Fecha, resultado, rutas y tamaño. La lee *Preparación para producción* (`Respaldos:Marca`) y `vigilar.sh` |

Cada respaldo queda en una carpeta con fecha y hora UTC, por ejemplo `20261201T083000Z/`, dentro del volumen
`sgdi-respaldos` (o la carpeta `SGDI_RESPALDOS_DIR`). Mientras se escribe se llama `….parcial`; si el proceso falla, se
borra y la marca queda en `"ok": false`.

| Parámetro | Variable | Valor por defecto |
| --- | --- | --- |
| Hora diaria | `SGDI_RESPALDO_HORA` (HH:MM, zona `SGDI_ZONA`) | `02:30`, `America/Costa_Rica` |
| Retención | `SGDI_RESPALDO_DIAS` | 14 días (se borran las carpetas con más días) |
| Cifrado del paquete | `SGDI_RESPALDO_CLAVE` | Vacío = sin cifrado adicional (**defínala en producción**) |
| Destino | `SGDI_RESPALDOS_DIR` | Volumen Docker `sgdi-respaldos` en el mismo servidor |

### 1.2 Lo que el respaldo automático no cubre

| Elemento | Situación | Responsable / medida |
| --- | --- | --- |
| **Claves** (`SGDI_KEK`, `SGDI_FIRMA`, `SGDI_JWT_CLAVE`, `SGDI_DB_CLAVE`, `SGDI_FIRMA_SERVICIO_CLAVE`, `SGDI_RESPALDO_CLAVE`, `SGDI_OFICINA_SECRETO`) y `deploy/.env.prod` | No se respaldan, a propósito. **Sin `SGDI_KEK` ni `SGDI_FIRMA` el respaldo no sirve** | Institución: guardarlas en la bóveda de secretos, separadas de los respaldos, con las versiones anteriores |
| Archivos en Amazon S3, Azure Blob o SharePoint | El `tar` solo cubre la carpeta local | Institución: activar versionado o eliminación temporal en el bucket, contenedor o biblioteca; SGDI puede además replicar a repositorios secundario y terciario (`backend/src/Sgdi.Infraestructura/Almacenamiento/SincronizadorReplicas.cs`) |
| Volumen `sgdi-firma` (caché del servicio de firma) | No se respalda | Se regenera; las anclas de confianza vienen de `SGDI_ANCLAS_DIR` (respáldelas con la configuración) |
| Volumen `sgdi-caddy` (certificados TLS) | No se respalda | Caddy los vuelve a obtener; con certificado institucional, conserve `sgdi.crt` y `sgdi.key` en la bóveda |
| Volúmenes `sgdi-oficina` y `sgdi-oficina-registro` | No se respaldan | Solo caché y registros del editor ([deploy/LEAME.md](../../deploy/LEAME.md#4b-editor-de-documentos-tipo-word-opcional)) |
| Instaladores del agente (`deploy/descargas/`) | No se respaldan | Se regeneran con `agente/empaquetar.ps1`; conserve el `.msi` publicado |
| Copia fuera del servidor | No la hace el kit | Institución: `rclone`, réplica del NAS u otro sitio, idealmente inmutable |
| Registros de contenedores | Rotan (5 × 20 MB) y no se respaldan | Institución: centralizarlos si se requieren como evidencia |

### 1.3 Estado frente a buenas prácticas

| Práctica | Estado | Comentario |
| --- | --- | --- |
| Respaldo diario automático verificado | Cumple | `respaldar.sh` + `pg_restore --list` |
| Cifrado del respaldo | Cumple (requiere `SGDI_RESPALDO_CLAVE`) | AES-256-CBC con PBKDF2; la integridad se comprueba con `SHA256SUMS`, no con cifrado autenticado |
| Vigilancia del respaldo | Cumple | `vigilar.sh` avisa si el último respaldo falló o tiene más de 26 horas |
| Regla 3-2-1 (tres copias, dos medios, una fuera del sitio) | Responsabilidad de la institución | El kit deja el respaldo en el mismo servidor |
| Copia inmutable contra ransomware | Pendiente / institución | Usar almacenamiento con bloqueo de objetos (WORM) o instantáneas inmutables del NAS |
| Recuperación a un punto en el tiempo (archivado de WAL) | Pendiente | Hoy el punto de recuperación es el último volcado diario |
| Alta disponibilidad de la base | Pendiente | Una sola instancia de PostgreSQL |
| Simulacro de restauración | Parcial | Se probó al construir el kit ([deploy/LEAME.md](../../deploy/LEAME.md#5-respaldos)); la institución debe repetirlo cada trimestre (sección 6) |

## 2. Objetivos de recuperación (metas por validar)

> Las siguientes cifras son **metas propuestas**. No están medidas: deben validarse en el primer simulacro y aprobarse
> por la institución según el análisis de impacto al negocio.

| Indicador | Meta propuesta | Fundamento | Cómo mejorarla |
| --- | --- | --- | --- |
| RPO (pérdida máxima de datos) | **≤ 24 horas** | Un volcado diario a `SGDI_RESPALDO_HORA` | Respaldos más frecuentes (ejecutar `respaldar.sh` por cron adicional) o archivado continuo de WAL |
| RTO (tiempo máximo de restablecimiento) | **≤ 4 horas** con servidor disponible; **≤ 8 horas** si hay que preparar un servidor nuevo | Restauración con `restaurar.sh` + arranque de la API; depende del volumen de archivos | Servidor de contingencia preparado; imágenes ya construidas (`SGDI_IMAGENES`, `SGDI_VERSION`) |
| Retención de respaldos | 14 días en el servidor (por defecto) + copia externa según la política institucional | `SGDI_RESPALDO_DIAS` | Copia mensual de largo plazo fuera del sitio |
| Frecuencia de simulacro | Trimestral | [deploy/LEAME.md](../../deploy/LEAME.md#5-respaldos) | — |

Para un acervo de archivo, la pérdida de documentos registrados en las últimas horas puede tener efectos legales: la
institución debe definir si el RPO de 24 horas es aceptable o si se requieren respaldos más frecuentes.

## 3. Operación diaria

Todos los comandos se ejecutan en el servidor, en la carpeta del sistema (por ejemplo `/opt/sgdi`). Para abreviar:

```sh
C="docker compose -f deploy/compose.prod.yaml --env-file deploy/.env.prod"
```

| Tarea | Comando o pantalla |
| --- | --- |
| Ver el resultado del último respaldo | *Administración › Preparación para producción* (chequeo «Último respaldo») o `$C exec api cat /respaldos/ultimo.json` |
| Respaldo inmediato (por ejemplo, antes de actualizar) | `$C exec respaldo respaldar.sh` |
| Listar respaldos disponibles | `$C run --rm --entrypoint restaurar.sh respaldo` (sin argumentos muestra el uso y la lista) |
| Comprobar un respaldo sin tocar nada | `$C run --rm --entrypoint restaurar.sh respaldo 20261201T083000Z` |
| Ver el registro del contenedor | `$C logs --tail 100 respaldo` |
| Vigilancia | cron cada 5 minutos: `*/5 * * * * /opt/sgdi/deploy/monitoreo/vigilar.sh >> /var/log/sgdi-vigilar.log 2>&1` |

La comprobación sin `--si` verifica las huellas (`sha256sum -c SHA256SUMS`), descifra si corresponde, lee el volcado
(`pg_restore --list`) y lista el `tar` (`tar -tzf`). No modifica la base ni los archivos.

## 4. Procedimiento de restauración

> **DESTRUCTIVO.** `restaurar.sh … --si` reemplaza la base de datos (`pg_restore --clean --if-exists
> --single-transaction`) y **borra** el contenido del volumen de archivos antes de copiar el respaldo. Todo lo
> registrado después del respaldo se pierde.

### 4.1 En el mismo servidor (corrupción de datos, error humano)

1. **Declarar la contingencia** y avisar a las personas usuarias. Anotar la hora de inicio (para medir el RTO).
2. **Elegir el respaldo**: el más reciente anterior al daño. Listarlos (sección 3).
3. **Comprobarlo** sin restaurar:
   ```sh
   $C run --rm --entrypoint restaurar.sh respaldo 20261201T083000Z
   ```
   Debe terminar con «El respaldo … es íntegro y legible».
4. **Respaldo del estado actual** (aunque esté dañado, sirve para análisis): `$C exec respaldo respaldar.sh`.
   Tome nota de la carpeta generada.
5. **Detener la API** (evita escrituras durante la restauración):
   ```sh
   $C stop api
   ```
6. **Restaurar** montando el volumen de archivos con escritura en `/restaurar`:
   ```sh
   $C run --rm -v sgdi_sgdi-archivos:/restaurar --entrypoint restaurar.sh respaldo 20261201T083000Z --si
   ```
   - Si los archivos están en una carpeta del servidor (`SGDI_ARCHIVOS_DIR`), monte esa ruta: `-v /ruta/archivos:/restaurar`.
   - Si el respaldo está cifrado, `SGDI_RESPALDO_CLAVE` debe estar en `deploy/.env.prod` (el servicio la recibe por el
     compose); si se cambió desde entonces, use la clave vigente **cuando se hizo ese respaldo**.
7. **Iniciar la API**:
   ```sh
   $C start api
   ```
8. **Verificar** (sección 4.3) y registrar el resultado.

### 4.2 En un servidor nuevo (pérdida total del servidor)

1. Prepare el servidor según [deploy/LEAME.md](../../deploy/LEAME.md#1-requisitos) (Docker, DNS, puertos 80 y 443).
2. Clone el repositorio en la **misma versión** que corría (o la etiqueta de imágenes `SGDI_VERSION` usada).
3. Recupere `deploy/.env.prod` desde la bóveda con **las mismas** `SGDI_KEK`, `SGDI_FIRMA`, `SGDI_DB_CLAVE` y
   `SGDI_RESPALDO_CLAVE`. Con otra KEK los archivos no se pueden descifrar.
4. Recupere las anclas de confianza del BCCR (`SGDI_ANCLAS_DIR`) y, si aplica, el certificado TLS institucional.
5. Levante solo la base y construya el contenedor de respaldos (procedimiento propuesto; validar en el simulacro):
   ```sh
   $C up -d postgres
   $C build respaldo
   ```
6. Copie la carpeta del respaldo desde la copia externa al volumen de respaldos, por ejemplo:
   ```sh
   docker run --rm -v sgdi_sgdi-respaldos:/respaldos -v /ruta/copia-externa:/origen:ro alpine \
     cp -a /origen/20261201T083000Z /respaldos/
   ```
7. Compruebe y restaure como en 4.1, pasos 3 y 6.
8. Levante todo: `$C up -d`. Con `SGDI_MIGRAR=true` la API aplica las migraciones pendientes si la versión es más nueva
   que la del respaldo.
9. Actualice el DNS si cambió la dirección del servidor, instale el cron de `vigilar.sh` y verifique (4.3).

### 4.3 Verificación posterior

| # | Comprobación | Dónde |
| --- | --- | --- |
| 1 | La salud responde 200 | `curl -s -o /dev/null -w '%{http_code}' https://<dominio>/salud` |
| 2 | *Preparación para producción* sin errores nuevos | *Administración › Preparación para producción* |
| 3 | La cadena de la bitácora es íntegra | *Seguridad › Bitácora › Verificar integridad* (`POST /api/bitacora/verificar`) |
| 4 | Los archivos se descifran y sus huellas coinciden | *Archivo › Preservación digital › Verificar ahora*; abrir y verificar algunos documentos desde su ficha |
| 5 | Los conteos coinciden con el último dato conocido | *Administración › Reportes* (documentos, versiones, expedientes, eventos de bitácora) |
| 6 | El ingreso funciona (contraseña, MFA, OIDC, firma digital si aplica) | Pantalla `/acceso` |
| 7 | Se reanudan los respaldos | Ejecutar `$C exec respaldo respaldar.sh` y revisar la marca |
| 8 | Se documenta la pérdida | Registrar el intervalo de datos perdido (desde el respaldo hasta el incidente) y comunicarlo a las unidades para que vuelvan a registrar lo necesario |

**Caso límite conocido.** El volcado de la base y el `tar` de archivos no son una instantánea atómica: si durante la
ventana del respaldo se ejecutó una eliminación criptográfica o se registró un documento, la verificación de
preservación puede reportar una versión sin objeto o un objeto huérfano. Atienda el fallo desde *Preservación digital*
y anótelo en el acta de la restauración.

## 5. Escenarios de desastre

| Escenario | Detección | Respuesta | Meta |
| --- | --- | --- | --- |
| **Pérdida del servidor** (hardware, sitio) | `vigilar.sh` (salud y contenedores), monitoreo externo | 1) Declarar contingencia. 2) Procedimiento 4.2 en otro servidor con la copia externa. 3) Cambiar DNS. 4) Verificar (4.3). | RTO ≤ 8 h, RPO ≤ 24 h |
| **Corrupción de la base de datos** | Errores de la API, salud en rojo, verificación de la bitácora rota | 1) Detener la API. 2) Respaldo del estado actual para análisis. 3) Restaurar el último respaldo íntegro (4.1). 4) Verificar la cadena de la bitácora. | RTO ≤ 4 h |
| **Ransomware o intrusión con privilegios en el servidor** | Archivos cifrados por terceros, fallos masivos de integridad, avisos de seguridad | 1) Aislar el servidor de la red. 2) No restaurar sobre el mismo servidor: preparar uno limpio. 3) Usar una copia **externa** anterior al compromiso (los respaldos locales pueden estar comprometidos). 4) **Rotar todas las claves** (fila siguiente) excepto la KEK y la de sello hasta haber restaurado. 5) Revisar la bitácora exportada para determinar el alcance. 6) Notificar según la Ley 8968 si hubo datos personales afectados. | RTO ≤ 8 h |
| **Pérdida del almacenamiento de archivos** (disco, NAS, bucket) | Fallos de integridad de preservación («objeto falta»), descargas fallidas | 1) Si hay repositorio secundario o terciario sincronizado, configurarlo como principal. 2) Si no, restaurar solo los archivos: montar el volumen en `/restaurar` y ejecutar `restaurar.sh … --si` (también restaura la base: hágalo solo si se acepta volver a ese punto), o extraer `archivos.tar.gz` manualmente sobre el volumen. 3) En S3/Azure/SharePoint, recuperar desde el versionado del proveedor. 4) Ejecutar *Verificar ahora* hasta cerrar los fallos. | RTO ≤ 4 h |
| **Compromiso de credenciales** | Avisos de seguridad, accesos anómalos en la bitácora, alerta externa | Ver tabla 5.1 | Inmediato |
| **Pérdida de la KEK o de la clave de sello** | La API no descifra; *Preparación* en rojo | No hay recuperación posible sin la clave: recuperar de la bóveda. Por eso debe estar en al menos dos ubicaciones seguras | — |
| **Falla del servicio de firma digital** | *Preparación* («Servicio de firma digital: no responde») | Revisar el contenedor `firma` y las anclas; el resto del sistema sigue operando; la firma con sello del sistema sigue disponible | RTO ≤ 4 h |

### 5.1 Rotación ante compromiso de credenciales

| Credencial | Acción | Efecto y precauciones |
| --- | --- | --- |
| Cuenta de una persona | Desactivar o restablecer contraseña y MFA; `POST /api/usuarios/{id}/sesiones/revocar` (*Seguridad › Usuarios*) | No existe una revocación masiva de todas las sesiones en un paso: para un compromiso general, rote `SGDI_JWT_CLAVE` y revoque las sesiones de las cuentas privilegiadas |
| `SGDI_JWT_CLAVE` | Generar una nueva (`openssl rand -base64 48`), actualizar `.env.prod`, `$C up -d api` | Invalida los tokens de acceso vigentes |
| `SGDI_DB_CLAVE` | `ALTER USER sgdi PASSWORD …` en PostgreSQL y actualizar `.env.prod`; reiniciar `api` y `respaldo` | Coordinar ambos cambios en la misma ventana |
| `SGDI_KEK` | Agregar la nueva clave en `Almacenamiento__Claves__Lista__<id>`, cambiarla a activa y **conservar la anterior** | El compose fija `Almacenamiento__Claves__Activa: principal`: requiere ajustar el compose o un archivo de sobrescritura. Lo cifrado antes sigue usando la clave anterior (no se recifra); una KEK comprometida exige además valorar el riesgo sobre las DEK envueltas con ella |
| `SGDI_FIRMA` (sello) | Rotar con una nueva clave activa conservando la anterior | Las firmas antiguas siguen verificándose; las claves públicas se publican en `/api/publico/firma/claves` |
| `SGDI_FIRMA_SERVICIO_CLAVE` | Cambiarla y reiniciar `api` y `firma` | — |
| `SGDI_RESPALDO_CLAVE` | Cambiarla para los respaldos nuevos | **Conserve la anterior en la bóveda**: los respaldos ya hechos solo se descifran con ella |
| `SGDI_OFICINA_SECRETO` | Cambiarla y reiniciar `api` y `oficina` | Invalida las sesiones de edición abiertas |
| Claves de API de sistemas conectados y SCIM | Revocar y emitir nuevas en *Integraciones › Sistemas conectados* | Actualizar los sistemas cliente |
| Secretos de OIDC, SMTP, S3, Azure, SharePoint, Teams | Rotar en el proveedor y en *Integraciones* | Probar con *Probar conexión* |

## 6. Simulacro trimestral de restauración

Responsable: encargado de infraestructura, con presencia de la persona responsable del Archivo Central (valida el
acervo) y de seguridad de la información (valida la bitácora). Se hace en un **servidor aparte**, nunca sobre
producción.

### 6.1 Lista de verificación

- [ ] Se eligió un respaldo de la **copia externa** (no del servidor de producción).
- [ ] Se recuperaron las claves desde la bóveda, sin consultar el servidor de producción.
- [ ] `restaurar.sh <carpeta>` (sin `--si`) terminó con «íntegro y legible».
- [ ] La restauración completa (`--si`) terminó sin errores.
- [ ] La API inició y `/salud` responde 200.
- [ ] La verificación de la bitácora no reporta secuencias rotas.
- [ ] *Verificar ahora* de preservación no reporta archivos alterados ni faltantes (o se explican).
- [ ] Los conteos de documentos, versiones, expedientes y eventos coinciden con los de producción a la fecha del respaldo.
- [ ] Se abrieron al menos cinco documentos de distintos niveles y se verificó su firma desde la ficha.
- [ ] Se midieron el tiempo total (RTO real) y la antigüedad del respaldo (RPO real).
- [ ] Se destruyó el ambiente de simulacro y sus copias de claves al terminar.
- [ ] Se registraron hallazgos y acciones de mejora.

### 6.2 Registro del simulacro

| Campo | Valor |
| --- | --- |
| Fecha del simulacro | |
| Participantes (nombre y cargo) | |
| Servidor de prueba | |
| Versión de SGDI (`SGDI_VERSION` / commit) | |
| Respaldo usado (carpeta) y origen de la copia | |
| Tamaño del respaldo | |
| Hora de inicio / hora de servicio restablecido | |
| RTO medido | |
| RPO del respaldo usado (antigüedad) | |
| Resultado de la verificación de la bitácora | |
| Resultado de la verificación de preservación | |
| Conteos (documentos / versiones / expedientes / eventos) producción vs. restaurado | |
| Incidencias encontradas | |
| Acciones de mejora (responsable y fecha) | |
| Conclusión (exitoso / con observaciones / fallido) | |
| Firma de quien ejecutó y de quien validó | |

## 7. Brechas y recomendaciones

| Brecha | Estado | Recomendación |
| --- | --- | --- |
| Respaldo local en el mismo servidor | Responsabilidad de la institución | Copia diaria automática fuera del sitio, con credenciales distintas y bloqueo de objetos (WORM) |
| Sin recuperación a un punto en el tiempo | Pendiente | Archivado continuo de WAL de PostgreSQL si se requiere RPO menor a 24 h |
| Una sola instancia de la base de datos | Pendiente | Réplica en espera o servicio administrado de PostgreSQL |
| Respaldo y archivos no atómicos | Parcial | Instantánea del volumen o pausa de escrituras durante la ventana del respaldo |
| Cifrado del respaldo sin autenticación | Parcial | Considerar un formato con cifrado autenticado (por ejemplo, `age`) o firmar `SHA256SUMS` |
| Rotación de la KEK requiere editar el compose | Parcial | Parametrizar `Almacenamiento__Claves__Activa` en `.env.prod` |
| Metas RTO/RPO sin validar | Pendiente | Medirlas en el primer simulacro y aprobarlas |
