# SGDI — Sistema de Gestión Documental

Sistema de gestión documental genérico para «Empresa»: Angular 22, .NET 11 y PostgreSQL 17, adaptativo, 100 % parametrizable
y con bitácora encadenada e inalterable.

## Estado

| Fase | Contenido | Estado |
| --- | --- | --- |
| Prototipo | 26 pantallas navegables (`prototipo/`) | Listo |
| 1 · Cimientos | Ingreso con MFA, sesiones, usuarios, roles y permisos, bitácora encadenada, parametrización, shell responsivo | Listo |
| 2 · Documentos | Registro, versiones, expedientes, acceso por nivel y unidad, almacenamiento cifrado (NAS, S3, SharePoint) | Listo |
| 3 · Archivo | Cuadro de clasificación y tablas de retención, actas de disposición con eliminación criptográfica, bloqueo legal, préstamos, recepción, distribución y bandeja | Listo |
| 4 · Producción documental | Plantillas y redacción con revisión, emisión en PDF con firma electrónica verificable, búsqueda en el contenido con OCR, reportes | Listo |
| 5 · Integraciones | Avisos en la aplicación y por correo (cola con reintentos, resumen diario), ingreso con OpenID Connect, firma PAdES incrustada con certificado | Listo |
| 6 · Permisos por documento | Niveles Ver/Descargar/Editar/Administrar por persona, unidad o rol, negación explícita, vencimiento y herencia del expediente | Listo |
| 7 · Funciones de archivo | Foliado e índice electrónico sellado del expediente, archivo físico (ubicación topográfica, capacidad y movimientos), edición y reclasificación de la ficha, retención de documentos sueltos, OCR de PDF escaneados y reindexación, visor integrado y comparación de versiones, digitalización por lotes con control de calidad | Listo |
| 8 · Firma digital certificada | Firma de PDF en PAdES B-LTA con la tarjeta (agente de escritorio y servicio DSS), verificación válida/no válida/indeterminada, re-sellado de archivo e ingreso con firma digital ([docs/FIRMA-DIGITAL.md](docs/FIRMA-DIGITAL.md)) | Listo (con PKI de pruebas) |
| 9 · Integraciones y sistemas conectados | Integraciones configurables desde la pantalla con secretos cifrados, claves de API con cuenta de servicio, webhooks firmados, aprovisionamiento SCIM 2.0 y migración de datos por paquete ZIP ([docs/INTEGRACIONES.md](docs/INTEGRACIONES.md)) | Listo |
| 10 · Firma digital ampliada | XAdES y CAdES, firma por lote, PDF/A-2b, firma remota CSC v2, confirmación reforzada con tarjeta, agente para Linux y macOS y actualización verificada del agente | Listo (con PKI y CSC de pruebas) |
| 11 · Estructura archivística | Estructura orgánica y por procesos con niveles parametrizables, vigencia de cada nodo y series que produce; modelo de trabajo elegible (área, proceso, ambos o cualquiera); todo documento y expediente ligado a su productor, con herencia del expediente, asignación en bloque de pendientes, carga masiva por CSV, series por productor, reportes, filtros y exportaciones por área o proceso ([docs/ESTRUCTURA-ARCHIVISTICA.md](docs/ESTRUCTURA-ARCHIVISTICA.md)) | Listo |
| 12 · Preparación para producción | CI en GitHub Actions, despliegue con Docker y HTTPS, respaldos cifrados con restauración probada, monitoreo, chequeo de producción en pantalla, instalador firmado del agente, revisión de seguridad corregida y prueba de carga ([deploy/LEAME.md](deploy/LEAME.md), [docs/SEGURIDAD.md](docs/SEGURIDAD.md)) | Listo (faltan certificados, servidor y proveedor reales) |
| 13 · Comité, tablas de plazos y transferencias | Comité de selección colegiado (integrantes, sesiones, quórum, votos razonados, acuerdos y minuta), tablas de plazos que solo cambian por propuesta aprobada con historial de versiones, cronograma anual de transferencias, lista de remisión con recepción cotejada, inventario documental por productor y guía del fondo ([docs/NORMATIVA-ARCHIVISTICA.md](docs/NORMATIVA-ARCHIVISTICA.md)) | Listo |
| 14 · Manuales y calidad | Manual de usuario y de administración ([docs/manual/](docs/manual/MANUAL-USUARIO.md)), revisión de accesibilidad WCAG 2.2 AA corregida ([docs/ACCESIBILIDAD.md](docs/ACCESIBILIDAD.md)) y batería inicial de la API en instancia aislada | Listo |
| 15 · Transparencia y rendición de cuentas | Aval externo de las tablas de plazos, declaratorias de valor científico-cultural, solicitudes de información, petición y datos personales con plazos en días hábiles y calendario de días no hábiles, versiones públicas con tachado irreversible, inventario de datos personales e informe anual de desarrollo archivístico ([docs/TRANSPARENCIA.md](docs/TRANSPARENCIA.md)) | Listo |
| 16 · Archivado automático y demostración | API para que cualquier sistema archive sus documentos sin intervención humana (perfil por sistema, esquema de datos, expediente por trámite, idempotencia, metadatos propios, registro de recepciones), diseño adaptable a móvil y pantallas grandes, nueva pantalla de ingreso, recorrido guiado e instancia de demostración ([docs/INTEGRACIONES.md](docs/INTEGRACIONES.md), [docs/DEMO.md](docs/DEMO.md)) | Listo |
| 17 · Preservación digital | Verificación periódica de integridad con fallos y avisos, identificación de formatos (PRONOM) con riesgo de obsolescencia y plan de migración, paquetes BagIt/METS/PREMIS por expediente y entregas al Archivo Nacional con huella verificable ([docs/PRESERVACION.md](docs/PRESERVACION.md)) | Listo |
| 18 · Descripción archivística | ISAD(G) del fondo, el cuadro y los expedientes con los elementos calculados, ISAAR(CPF) de los productores, exportación EAD 2002 y EAC-CPF y portal público de consulta del archivo histórico ([docs/DESCRIPCION.md](docs/DESCRIPCION.md)) | Listo |
| 19 · Funciones avanzadas | Marca de agua en las descargas, retención desde un evento, captura de correo (.eml y .msg), IA con Azure OpenAI (sugerir, resumir, buscar por significado; solo público y uso interno), edición en línea con Microsoft 365, diseñador visual de flujos de trabajo e interfaz CMIS 1.1 ([docs/FUNCIONES-AVANZADAS.md](docs/FUNCIONES-AVANZADAS.md)) | Listo |

## Estructura

| Ruta | Contenido |
| --- | --- |
| `backend/` | Solución .NET 11 (`Sgdi.slnx`): Dominio, Infraestructura, Api y Pruebas |
| `frontend/` | Aplicación Angular 22 (`sgdi-web`) |
| `firma-servicio/` | Servicio interno de firma digital (Java, DSS 6.5.1) |
| `agente/SgdiFirmador/` | Agente de firma para Windows (protocolo `sgdi-firma://`) |
| `agente/SgdiFirmadorCli/` | Agente de firma de consola para Linux y macOS (PKCS#11) |
| `prototipo/` | Prototipo HTML aprobado (`node construir.js` genera `index.html`) |
| `docs/ARQUITECTURA.md` | Decisiones de arquitectura, seguridad y bitácora |
| `compose.yaml` | PostgreSQL para desarrollo; con `--profile app` también API y web |
| `deploy/` | Producción: compose, proxy HTTPS, respaldos, monitoreo y prueba de carga ([deploy/LEAME.md](deploy/LEAME.md)) |
| `agente/empaquetar.ps1` | Empaqueta y firma los agentes (instalador `.msi` y paquetes para Linux y macOS) |
| `.github/workflows/ci.yml` | Integración continua: compila y prueba todo en cada cambio |

## Puesta en marcha (desarrollo)

Requisitos: SDK de .NET 11, Node 24 y Docker.

1. Copie `.env.ejemplo` a `.env` y defina las claves.
2. Levante la base:

   ```powershell
   docker compose up -d postgres
   ```

3. Configure los secretos de la API (nunca en el repositorio):

   ```powershell
   dotnet user-secrets set "ConnectionStrings:Sgdi" "Host=localhost;Port=5440;Database=sgdi;Username=sgdi;Password=<clave>" --project backend/src/Sgdi.Api
   ```

   ```powershell
   dotnet user-secrets set "Jwt:Clave" "<al menos 32 caracteres aleatorios>" --project backend/src/Sgdi.Api
   ```

   ```powershell
   dotnet user-secrets set "Semilla:ContrasenaAdministrador" "<contraseña inicial de admin>" --project backend/src/Sgdi.Api
   ```

   Para guardar documentos defina también la clave maestra y al menos un proveedor:

   ```powershell
   dotnet user-secrets set "Almacenamiento:Claves:Activa" "kek-1" --project backend/src/Sgdi.Api
   ```

   ```powershell
   dotnet user-secrets set "Almacenamiento:Claves:Lista:kek-1" "<32 bytes en Base64>" --project backend/src/Sgdi.Api
   ```

   ```powershell
   dotnet user-secrets set "Almacenamiento:SistemaArchivos:Ruta" "C:/datos/sgdi" --project backend/src/Sgdi.Api
   ```

   Para emitir y firmar documentos, una clave de sello ECDSA P-256 (PKCS#8 en Base64, sin encabezados PEM):

   ```powershell
   dotnet user-secrets set "Firma:Claves:Activa" "firma-1" --project backend/src/Sgdi.Api
   ```

   ```powershell
   dotnet user-secrets set "Firma:Claves:Lista:firma-1" "<clave PKCS#8 en Base64>" --project backend/src/Sgdi.Api
   ```

   El OCR de imágenes usa Tesseract si está instalado (incluido en la imagen Docker de la API).

4. API (aplica migraciones y datos base al iniciar en desarrollo), en http://localhost:5450:

   ```powershell
   dotnet run --project backend/src/Sgdi.Api --no-launch-profile --urls http://localhost:5450
   ```

5. Web, en http://localhost:4410 con proxy a la API:

   ```powershell
   cd frontend; npm ci; npx ng serve --port 4410
   ```

Ingrese con el usuario `admin` y la contraseña inicial; el sistema pedirá cambiarla.

### Entorno de pruebas de integraciones

```powershell
docker compose --profile pruebas up -d
```

Levanta Mailpit (SMTP en 1025, buzón web en http://localhost:8025) y un proveedor OpenID Connect de pruebas
(http://localhost:9020/default). Configuración de ejemplo para user-secrets:

| Clave | Valor de desarrollo |
| --- | --- |
| `Correo:Smtp:Servidor` / `Puerto` / `Seguridad` / `Remitente` | `localhost` / `1025` / `Ninguna` / `sgdi@empresa.local` |
| `Autenticacion:Oidc:Proveedores:pruebas:Autoridad` | `http://localhost:9020/default` (con `PermitirHttp` = `true`, solo en desarrollo) |
| `Autenticacion:Oidc:Proveedores:pruebas:ClienteId` / `ClienteSecreto` | `sgdi` / cualquier valor |
| `Firma:Certificado:Archivo` / `Contrasena` | ruta a un `.pfx` fuera del repositorio y su contraseña |

## Pruebas

```powershell
dotnet test backend/Sgdi.slnx
```

```powershell
cd frontend; npx ng test --watch=false
```

## Contenedores

```powershell
docker compose --profile app up -d --build
```

Publica la web en http://localhost:8096; nginx envía `/api` a la API en el mismo origen.
