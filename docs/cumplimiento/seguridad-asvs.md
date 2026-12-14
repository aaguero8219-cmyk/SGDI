# Autoevaluación OWASP ASVS 4.0.3 (nivel 2) y preparación de la prueba de penetración

| Dato | Valor |
| --- | --- |
| Versión | 1.0 |
| Fecha | 2026-12-12 |
| Norma | OWASP Application Security Verification Standard 4.0.3, nivel 2 |
| Método | Revisión del código fuente y de la configuración del repositorio. **No se ha realizado una prueba de penetración.** |
| Leyenda de estados | Ver [LEAME.md](LEAME.md#3-leyenda-de-estados) |
| Antecedente | [SEGURIDAD.md](../SEGURIDAD.md): revisión de seguridad previa a producción, con 16 hallazgos corregidos |

## 1. Autoevaluación por capítulo

La tabla agrupa los requisitos de cada capítulo en los temas que aplican a SGDI. Un estado **Cumple** significa que la
revisión de código encontró el control; debe confirmarse con la prueba de penetración (sección 2).

### V1. Arquitectura, diseño y modelado de amenazas

| Requisito (ASVS) | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 1.1 | Ciclo de desarrollo seguro y modelado de amenazas | CI con pruebas y auditoría de dependencias; revisión de seguridad documentada. No hay un modelo de amenazas formal | `.github/workflows/ci.yml`, [SEGURIDAD.md](../SEGURIDAD.md) | Parcial |
| 1.2 – 1.4 | Arquitectura de autenticación y control de acceso centralizados | Esquema compuesto único (sesión JWT o clave de API); autorización por permiso en cada endpoint y control por atributos centralizado | `backend/src/Sgdi.Api/Program.cs` (`AddAuthentication`), `backend/src/Sgdi.Api/Web/Autorizacion.cs` | Cumple |
| 1.6 | Gestión de claves criptográficas | KEK y clave de sello con identificador activo y lista (rotación sin recifrar); claves fuera del repositorio. Sin bóveda/HSM integrada | `backend/src/Sgdi.Infraestructura/Almacenamiento/CifradoEnvolvente.cs`, [deploy/LEAME.md](../../deploy/LEAME.md#3-claves) | Parcial |
| 1.14 | Segregación de componentes | Solo el proxy publica puertos; base, API, firma y respaldos en la red interna | `deploy/compose.prod.yaml` | Cumple |

### V2. Autenticación

| Requisito (ASVS) | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 2.1.1 – 2.1.6 | Política de contraseñas (12+ caracteres, sin truncar, cambio con la actual) | Longitud mínima 12 por defecto (8 a 128), complejidad y vigencia parametrizables | `backend/src/Sgdi.Infraestructura/Datos/Semilla.cs` (`seguridad.contrasena.*`) | Cumple |
| 2.1.7 | Rechazo de contraseñas filtradas o comunes | No se compara contra listas de contraseñas filtradas | — | Pendiente |
| 2.2.1 | Defensa contra automatización (fuerza bruta, relleno de credenciales) | Bloqueo tras N intentos; límite de 20 ingresos por minuto (`Seguridad:LimiteIngresosPorMinuto`); respuesta uniforme | `backend/src/Sgdi.Api/Program.cs` (`AddRateLimiter`, política `auth`) | Cumple |
| 2.2.3 | Aviso a la persona de eventos de autenticación | Aviso de seguridad en cada ingreso con firma digital (por correo aunque haya desactivado avisos) | `backend/src/Sgdi.Infraestructura/Notificaciones/AvisosSeguridad.cs` | Parcial (no se avisa de todo ingreso desde un equipo nuevo) |
| 2.4 | Almacenamiento de credenciales | PBKDF2-HMAC-SHA512 (ASP.NET Core Identity); claves de API guardadas como huella SHA-256 y comparadas en tiempo constante | `backend/src/Sgdi.Infraestructura/Seguridad/ServiciosSeguridad.cs`, `backend/src/Sgdi.Api/Web/AutenticacionClaveApi.cs` | Cumple |
| 2.5 | Recuperación de credenciales | Personas internas: restablecimiento por administración, solo sobre cuentas sin más privilegios, con confirmación reforzada opcional. Portal ciudadano: recuperación por correo | `backend/src/Sgdi.Api/Funciones/Usuarios.cs`, `backend/src/Sgdi.Api/Funciones/PortalCiudadanoApi.cs` | Cumple |
| 2.7 – 2.8 | Segundo factor (OTP) | TOTP RFC 6238 con secreto cifrado; obligatorio si se activa `seguridad.mfa.obligatorio` (desactivado por defecto). Sin WebAuthn/FIDO2 | `backend/src/Sgdi.Api/Funciones/Autenticacion.cs` (`/mfa`), `backend/src/Sgdi.Api/Funciones/Perfil.cs` | Cumple (activar en producción) |
| 2.9 | Autenticación criptográfica | Ingreso con firma digital certificada: reto firmado, identidad tomada del certificado, defensa anti-relevo por IP | [FIRMA-DIGITAL.md](../FIRMA-DIGITAL.md#ingreso-con-firma-digital), [SEGURIDAD.md](../SEGURIDAD.md) (hallazgos 2 y 5) | Parcial (detrás de una misma NAT la defensa por IP no distingue equipos) |
| 2.10 | Secretos de servicio | Claves de sistemas conectados y SCIM separadas; secretos de integraciones cifrados con Data Protection | `backend/src/Sgdi.Infraestructura/Integraciones/AjustesIntegracion.cs` | Cumple |
| — | Federación OIDC | Código con PKCE S256, `state` y `nonce`; validación del `id_token`; vínculo solo por correo verificado; sin redirección abierta | `backend/src/Sgdi.Api/Funciones/Oidc.cs` | Cumple |

### V3. Gestión de sesiones

| Requisito (ASVS) | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 3.1 | Token fuera de la URL | Token de acceso en memoria del navegador, enviado en la cabecera `Authorization` | [ARQUITECTURA.md](../ARQUITECTURA.md#seguridad) | Cumple |
| 3.2 – 3.3 | Generación, expiración e inactividad | Token de 10 minutos (parametrizable 5–60); renovación rotativa; cierre por inactividad (30 minutos por defecto); límite de sesiones simultáneas | `backend/src/Sgdi.Api/Web/Tokens.cs`, parámetros `seguridad.sesion.*` | Cumple |
| 3.3.4 | Ver y cerrar sesiones activas | Revocación por cuenta (`POST /api/usuarios/{id}/sesiones/revocar`). No hay revocación masiva de todas las sesiones en un paso | `backend/src/Sgdi.Api/Funciones/Usuarios.cs` | Parcial |
| 3.4 | Atributos de la cookie | Cookie de renovación `HttpOnly`, `SameSite=Strict`, `Secure` bajo HTTPS y ruta `/api/auth` | `backend/src/Sgdi.Api/Web/Tokens.cs` (`EscribirCookie`) | Cumple |
| 3.5 | Revocación efectiva de tokens | Cada solicitud valida cuenta activa, sello de seguridad y sesión abierta (caché de 30–60 s invalidada en cada cambio); reutilización de renovación revoca la sesión | [ARQUITECTURA.md](../ARQUITECTURA.md#seguridad) | Cumple |
| 3.7 | Reautenticación antes de operaciones sensibles | Antes de firmar se vuelve a autenticar (TOTP o contraseña); confirmación reforzada con tarjeta para cambios sensibles | `backend/src/Sgdi.Api/Web/ConfirmacionReforzada.cs`, `backend/src/Sgdi.Api/Funciones/Firmas.cs` | Cumple |

### V4. Control de acceso

| Requisito (ASVS) | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 4.1 | Control en el servidor, mínimo privilegio, denegación por defecto | Permiso exigido en cada endpoint (`RequierePermiso`); lo no visible responde 404; denegaciones en la bitácora | `backend/src/Sgdi.Api/Web/Autorizacion.cs` | Cumple |
| 4.2.1 | Acceso directo a objetos (IDOR) | Identificadores GUID y filtro por atributos en SQL para listas, fichas, descargas, historial, búsqueda y CMIS; préstamos y distribuciones no abren restringidos sin permiso | `backend/src/Sgdi.Dominio/Documentos/Accesos.cs`, `backend/tests/Sgdi.Pruebas/PruebasAccesos.cs` | Cumple (prioridad de la prueba de penetración) |
| 4.2.2 | Protección contra CSRF | La API usa token de portador en cabecera (no cookie); la única cookie (renovación) es `SameSite=Strict` y de ruta acotada | `backend/src/Sgdi.Api/Web/Tokens.cs` | Cumple |
| 4.3 | Administración protegida | Funciones administrativas con permisos propios; nadie se asigna roles; segregación de funciones; MFA de administradores revisado en *Preparación para producción* | `backend/src/Sgdi.Dominio/Seguridad/Segregacion.cs`, `backend/src/Sgdi.Api/Funciones/PreparacionApi.cs` | Cumple |

### V5. Validación, depuración y codificación

| Requisito (ASVS) | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 5.1 | Validación de entrada | Validación de modelos (`AddValidation`, atributos `MaxLength`/`Required`); parámetros tipados con mínimo y máximo; metadatos validados contra catálogos | `backend/src/Sgdi.Api/Program.cs`, `backend/src/Sgdi.Infraestructura/Parametrizacion/ServicioParametros.cs` | Cumple |
| 5.2 | Depuración de HTML no confiable | El editor de texto depura el HTML (`depurarHtml`); Angular depura `[innerHTML]`. El código QR del MFA usa `bypassSecurityTrustHtml` sobre contenido generado por el servidor | `frontend/src/app/shared/editor-texto.ts`, `frontend/src/app/features/perfil/perfil.ts` | Parcial (revisar en la prueba de penetración) |
| 5.3 | Codificación de salida e inyección | Plantillas Angular con escape automático; EF Core parametrizado; escape de fórmulas en CSV (`CsvSeguro`); CSP sin `unsafe-inline` en scripts | `backend/src/Sgdi.Api/Web/CsvSeguro.cs`, `frontend/nginx.conf` | Cumple |
| 5.5 | Deserialización segura | `System.Text.Json` con tipos explícitos; sin deserialización polimórfica | `backend/src/Sgdi.Api/Program.cs` | Cumple |

### V6. Criptografía almacenada

| Requisito (ASVS) | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 6.1 | Clasificación y cifrado de datos sensibles | Todos los archivos cifrados con AES-256-GCM y clave por versión; secretos de integraciones y claves de Data Protection cifrados. El texto extraído para búsqueda no se cifra (solo niveles configurados) | `backend/src/Sgdi.Infraestructura/Almacenamiento/CifradoEnvolvente.cs`, `backend/src/Sgdi.Infraestructura/Seguridad/CifradoClavesProteccion.cs` | Cumple |
| 6.2 | Algoritmos aprobados | AES-256-GCM, SHA-256, ECDSA P-256, PBKDF2-HMAC-SHA512, HMAC-SHA256. Respaldos con AES-256-CBC + PBKDF2 (600 000 iteraciones), sin autenticación del cifrado | `backend/tests/Sgdi.Pruebas/PruebasCifrado.cs`, `deploy/respaldo/respaldar.sh` | Cumple |
| 6.3 | Valores aleatorios | `RandomNumberGenerator` para claves y tokens | `backend/src/Sgdi.Api/Program.cs` | Cumple |
| 6.4 | Gestión de secretos en bóveda | Variables de entorno o user-secrets; `IProveedorKek` previsto para Key Vault/HSM sin implementación | `backend/src/Sgdi.Infraestructura/Almacenamiento/CifradoEnvolvente.cs` (`KekConfigurada`) | Parcial |

### V7. Manejo de errores y registro

| Requisito (ASVS) | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 7.1 | No registrar datos sensibles | Campos `[Sensible]` enmascarados en la bitácora | `backend/src/Sgdi.Infraestructura/Datos/InterceptorAuditoria.cs` | Cumple |
| 7.2 | Registrar eventos de autenticación y control de acceso | Ingresos, fallos, bloqueos, accesos denegados con el permiso que faltó, cambios de MFA y contraseña | `backend/src/Sgdi.Infraestructura/Bitacora/RegistroBitacora.cs` | Cumple |
| 7.3 | Protección de los registros | Solo inserción por disparadores; huella SHA-256 encadenada; verificación y exportación auditadas | `backend/src/Sgdi.Infraestructura/Datos/BitacoraInmutable.cs`, `backend/src/Sgdi.Infraestructura/Bitacora/CadenaBitacora.cs` | Cumple |
| 7.4 | Errores sin información interna | ProblemDetails con identificador de correlación; manejador de errores global | `backend/src/Sgdi.Api/Program.cs` (`AddProblemDetails`, `ManejadorErrores`) | Cumple |

### V8. Protección de datos

| Requisito (ASVS) | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 8.1 | Sin caché de datos sensibles | `Cache-Control: no-store` en `/api` | `backend/src/Sgdi.Api/Program.cs` | Cumple |
| 8.2 | Datos en el cliente | Sin token en `localStorage`; el visor usa URL `blob:` que se libera al cerrar | [ARQUITECTURA.md](../ARQUITECTURA.md#funciones-de-archivo-fase-7) | Cumple |
| 8.3 | Datos personales | Detector local de datos personales, versión pública irreversible, inventario de datos personales, solicitudes de derechos | `backend/src/Sgdi.Infraestructura/Produccion/DetectorDatosPersonales.cs`, [TRANSPARENCIA.md](../TRANSPARENCIA.md) | Cumple |

### V9. Comunicaciones

| Requisito (ASVS) | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 9.1 | TLS para todo el tráfico del cliente | Caddy con certificado automático o institucional; HSTS de un año | `deploy/Caddyfile`, `backend/src/Sgdi.Api/Program.cs` (`UseHsts`) | Cumple |
| 9.2 | TLS en conexiones del servidor | Webhooks, firma remota y avisos de Teams solo por HTTPS. El canal API ↔ servicio de firma y API ↔ ONLYOFFICE va por HTTP en la red interna de Docker | `backend/src/Sgdi.Infraestructura/Integraciones/Webhooks.cs`, `deploy/compose.prod.yaml` | Parcial |

### V10. Código malicioso

| Requisito (ASVS) | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 10.3 | Integridad de actualizaciones | El agente de firma exige `.msi` firmado, huella y versión anunciadas | [SEGURIDAD.md](../SEGURIDAD.md) (hallazgo 15) | Cumple |
| 10.3.2 | Integridad de recursos de terceros | Hoja de estilos de Google Fonts cargada sin SRI (no admite SRI por ser dinámica; conviene autoalojar las fuentes); `office.js` de Microsoft en el complemento de Office | `frontend/src/index.html`, `frontend/nginx.conf` (CSP) | Parcial |

### V11. Lógica de negocio

| Requisito (ASVS) | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 11.1 | Flujos en orden y sin saltos; límites de negocio | Circuitos con estado validado en el servidor (borradores, actas, préstamos, comité, digitalización); revalidación en cada paso; autoaprobación rechazada; límites de solicitudes por clave de API | `backend/src/Sgdi.Api/Funciones/Disposicion.cs`, `backend/src/Sgdi.Api/Funciones/Redaccion.cs`, `backend/src/Sgdi.Api/Funciones/Prestamos.cs` | Cumple |

### V12. Archivos y recursos

| Requisito (ASVS) | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 12.1 | Tamaño y descompresión | Tamaño máximo parametrizable; 50 MB en nginx para `/api`; tope de 30 MB en verificación pública; 50 MB sin comprimir por CSV de migración | `frontend/nginx.conf`, [SEGURIDAD.md](../SEGURIDAD.md) (hallazgos 3 y 12) | Cumple |
| 12.2 | Tipo de archivo | Extensiones permitidas parametrizables; tipo de contenido deducido de la extensión; HTML, SVG y JavaScript servidos como binarios. Sin verificación de la firma interna al subir | `backend/src/Sgdi.Api/Funciones/Documentos.cs` | Parcial |
| 12.4 | Almacenamiento fuera del alcance web | Archivos cifrados en el proveedor; se sirven solo por la API con control de acceso | `backend/src/Sgdi.Infraestructura/Almacenamiento/Proveedores.cs` | Cumple |
| 12.4.2 | Análisis antivirus | No hay análisis antivirus | — | Pendiente |
| 12.6 | SSRF | Webhooks: solo HTTPS, sin redirecciones, bloqueo de IP privadas también ante *DNS rebinding*. Avisos de Teams: `AvisosTeams.DireccionValida` exige HTTPS, puerto por defecto y dominios de Microsoft (`webhook.office.com`, `logic.azure.com`, `powerplatform.com`, `powerautomate.com`, `office.com`). Servicio de firma limitado a dominios de la jerarquía nacional (`SGDI_FIRMA_HOSTS`) | `backend/src/Sgdi.Infraestructura/Integraciones/Webhooks.cs`, `backend/src/Sgdi.Infraestructura/Notificaciones/AvisosTeams.cs`, `backend/tests/Sgdi.Pruebas/PruebasAvisosTeams.cs` | Cumple |

### V13. API y servicios web

| Requisito (ASVS) | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 13.1 | Misma seguridad en todas las interfaces | REST, SCIM, CMIS y registro externo usan el mismo esquema de autenticación y los mismos permisos; CMIS es de solo lectura | `backend/src/Sgdi.Api/Funciones/ScimApi.cs`, `backend/src/Sgdi.Api/Funciones/CmisApi.cs`, `backend/src/Sgdi.Api/Funciones/RegistroExternoApi.cs` | Cumple |
| 13.2 | API REST: métodos, tipo de contenido, CORS | CORS vacío por defecto y *Preparación para producción* marca error con `*` u orígenes HTTP; OpenAPI publicado solo en desarrollo | `backend/src/Sgdi.Api/Program.cs`, `backend/src/Sgdi.Api/Funciones/PreparacionApi.cs` | Cumple |
| 13.4 | Límite de solicitudes de API | 600 por minuto por clave de API (parametrizable) | `backend/src/Sgdi.Api/Program.cs` (`Seguridad:LimiteApiPorMinuto`) | Cumple |

### V14. Configuración

| Requisito (ASVS) | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 14.1 | Compilación y despliegue reproducibles | CI con advertencias como errores e imágenes de contenedor; imágenes base fijadas por etiqueta de versión (no por huella) | `.github/workflows/ci.yml`, `deploy/compose.prod.yaml` | Cumple |
| 14.2 | Dependencias | Auditoría de NuGet y npm (altas y críticas) en la CI. Sin análisis de imágenes ni SBOM | `.github/workflows/ci.yml` | Parcial |
| 14.3 | Sin información de depuración en producción | `ASPNETCORE_ENVIRONMENT=Production`, `server_tokens off`, cabecera `Server` eliminada en Caddy | `deploy/compose.prod.yaml`, `frontend/nginx.conf`, `deploy/Caddyfile` | Cumple |
| 14.4 | Cabeceras de seguridad | CSP, `X-Frame-Options: DENY`, `nosniff`, `Referrer-Policy: no-referrer`, `Permissions-Policy`, `Cross-Origin-Opener-Policy`, HSTS. La CSP permite `style-src 'unsafe-inline'`; la del complemento de Office permite `'unsafe-eval'` (lo exige `office.js`) | `frontend/nginx.conf`, `backend/src/Sgdi.Api/Program.cs` | Parcial |
| 14.5 | Validación de cabeceras HTTP | `X-Forwarded-*` solo desde redes privadas | `frontend/nginx.conf`, `backend/src/Sgdi.Api/Program.cs` (`ForwardedHeadersOptions`) | Cumple |

### Resumen

| Estado | Capítulos o requisitos |
| --- | --- |
| Pendiente | 2.1.7 contraseñas filtradas; 12.4.2 antivirus; prueba de penetración externa |
| Parcial | 1.1 modelado de amenazas; 1.6 y 6.4 bóveda de claves; 2.2.3 avisos de ingreso; 2.9 anti-relevo por IP; 3.3.4 revocación masiva; 5.2 HTML confiable del QR; 9.2 TLS interno; 10.3.2 SRI; 12.2 firma interna de archivos; 14.2 análisis de imágenes y SBOM; 14.4 `unsafe-inline` y `unsafe-eval` |

## 2. Preparación para la prueba de penetración

Este apartado sirve para contratar y conducir una prueba de penetración externa. **A la fecha no se ha realizado
ninguna.** El resultado de esa prueba debe incorporarse a esta matriz.

### 2.1 Alcance

Ambiente: un servidor de **pruebas** con la misma versión y configuración que producción (`deploy/compose.prod.yaml`,
`ASPNETCORE_ENVIRONMENT=Production`), con datos ficticios. Nunca contra producción sin autorización escrita.

| Superficie | Rutas | Autenticación | Notas |
| --- | --- | --- | --- |
| Aplicación web | `https://<dominio>/` (pantallas internas), `/acceso`, `/verificar`, `/manual` | Sesión (JWT + cookie de renovación) | Angular; CSP en `frontend/nginx.conf` |
| API interna | `/api/*` | Token de portador o clave de API (`sgdi_…`) | Catálogo de endpoints en `backend/src/Sgdi.Api/Funciones/` |
| API pública | `/api/publico/*` (configuración, verificación de firmas, transparencia, archivo, agente, OIDC) | Anónima, con límite de solicitudes | Tope de 30 MB en verificación |
| Portal ciudadano | `/portal`, `/api/ciudadano/*` | Cuenta de ciudadano propia (registro con verificación de correo) | Descarga de documentos de la propia solicitud |
| SCIM 2.0 | `/scim/v2/*` | Clave de API de tipo SCIM | Alta, cambio y baja de cuentas |
| CMIS 1.1 | `/cmis/browser/*` | Basic con clave de API | Solo lectura |
| Registro externo y archivado automático | `/api/...` de sistemas conectados | Clave de API | Ver [API-REGISTRO-EXTERNO.md](../API-REGISTRO-EXTERNO.md) |
| Complementos de Office | `/office/outlook`, `/office/word` | Sesión | CSP propia con `unsafe-eval` y marcos de Microsoft |
| Editor de documentos (opcional) | `/oficina/` | JWT propio de ONLYOFFICE y enlaces firmados de un uso | Solo si el perfil `oficina` está activo |
| Descargas del agente | `/descargas/` | Anónima | Archivos estáticos en solo lectura |
| Salud | `/salud` | Anónima | Solo informa si API y base responden |
| Agente de firma (escritorio) | Protocolo entre navegador, API y agente | Sesión de un solo uso | Ver [FIRMA-DIGITAL.md](../FIRMA-DIGITAL.md) |

Fuera de alcance salvo acuerdo expreso: el servicio de firma DSS (no publicado), la base de datos y el contenedor de
respaldos (no publicados), servicios de terceros (Microsoft 365, Azure, BCCR, proveedores de correo), denegación de
servicio volumétrica e ingeniería social.

**Arquitectura de inquilinos.** SGDI es de **una sola institución por instalación**: no hay varios inquilinos en la
misma base. Las referencias a *tenant* en el código son el identificador del inquilino de Entra ID para SharePoint,
Azure y Microsoft 365. El aislamiento que debe probarse es **entre unidades y niveles de acceso** dentro de la misma
institución, no entre inquilinos.

### 2.2 Reglas de enfrentamiento

1. Autorización escrita de la jerarquía de la institución, con fechas, horario, direcciones IP de origen del equipo de
   prueba y contactos de emergencia de ambas partes.
2. Ambiente de pruebas aislado, con respaldo previo verificado (`restaurar.sh <carpeta>` sin `--si`).
3. Prohibido: exfiltrar datos fuera del ambiente, alterar o borrar la bitácora fuera de lo que se intente demostrar,
   pruebas de carga que degraden otros servicios, uso de credenciales reales de personas.
4. Si se encuentra una vulnerabilidad crítica (ejecución remota, omisión de autenticación, acceso a documentos
   restringidos de otra unidad), se detiene la prueba de esa área y se avisa de inmediato.
5. Al terminar: informe con evidencia reproducible, eliminación de las cuentas de prueba, rotación de las claves de API
   usadas y restauración del ambiente.

### 2.3 Cuentas de prueba

- **No** incluir credenciales en este documento, en el informe ni en el repositorio. Entréguelas por un canal seguro
  (bóveda de contraseñas compartida con vencimiento) y rótelas al finalizar.
- Cree una cuenta por rol, en al menos **dos unidades distintas**, para probar el aislamiento horizontal: Colaborador,
  Jefatura, Gestor documental, Archivista, Comité, Transparencia, Seguridad, Auditor y Administrador.
- Incluya una cuenta con MFA activo y otra sin él; una cuenta de ciudadano del portal; una clave de API de sistema
  conectado y otra de SCIM con permisos mínimos.
- Cargue documentos de los cuatro niveles (público, interno, confidencial, restringido) en cada unidad, expedientes
  cerrados y transferidos, un acta de eliminación en curso y un expediente con bloqueo legal.
- Las pruebas `e2e/` leen las credenciales de `SGDI_USUARIO` y `SGDI_CLAVE` (variables de entorno), nunca de archivos.

### 2.4 Áreas de riesgo prioritarias

| # | Área | Qué probar | Contexto en el código |
| --- | --- | --- | --- |
| 1 | IDOR sobre documentos y expedientes | Acceder por GUID a fichas, versiones (`/api/documentos/{id}/versiones/{n}/contenido`), historial, comparación, índice, préstamos y distribuciones de otra unidad o nivel; descargas del portal ciudadano (`/api/ciudadano/solicitudes/{codigo}/documentos/{documentoId}`) | `backend/src/Sgdi.Dominio/Documentos/Accesos.cs`, `backend/src/Sgdi.Api/Funciones/PortalCiudadanoApi.cs` |
| 2 | Escalada de privilegios | Autoasignarse roles, saltar la segregación (SOD), elevar el nivel sobre un expediente, restablecer cuentas más privilegiadas, usar SCIM para crear administradores | `backend/src/Sgdi.Api/Funciones/Roles.cs`, `backend/src/Sgdi.Api/Funciones/Usuarios.cs`, `backend/src/Sgdi.Api/Funciones/ScimApi.cs` |
| 3 | Carga de archivos | Extensiones dobles, tipo MIME falso, SVG/HTML con script, archivos enormes, ZIP anidados en migración, nombres con rutas, PDF malformados | `backend/src/Sgdi.Api/Funciones/Documentos.cs`, `backend/src/Sgdi.Api/Funciones/MigracionApi.cs` |
| 4 | Procesamiento de PDF e imágenes | PDF maliciosos contra PdfPig, Poppler (`pdftoppm`), Tesseract, PDFsharp y QuestPDF; agotamiento de memoria o CPU en OCR, versión pública y verificación pública | `backend/src/Sgdi.Infraestructura/Busqueda/ExtractorTexto.cs`, `backend/src/Sgdi.Infraestructura/Produccion/Tachado.cs`, `backend/src/Sgdi.Infraestructura/Firmas/FirmaPades.cs` |
| 5 | SSRF | URLs de webhooks hacia redes internas, *DNS rebinding*, redirecciones; URL de Teams (debe rechazar todo lo que no sea HTTPS de dominios de Microsoft según `AvisosTeams.DireccionValida`); certificados con AIA/CRL/OCSP internos en la verificación pública; URLs de integraciones en *Probar conexión* | `backend/src/Sgdi.Infraestructura/Integraciones/Webhooks.cs`, `backend/src/Sgdi.Infraestructura/Notificaciones/AvisosTeams.cs`, `backend/src/Sgdi.Infraestructura/Integraciones/ProbadorIntegraciones.cs` |
| 6 | XSS | Editor de texto enriquecido, vista previa de plantillas, manual, campos que terminan en correos o tarjetas de Teams, nombres de archivo | `frontend/src/app/shared/editor-texto.ts`, `frontend/src/app/features/redaccion/plantillas.ts` |
| 7 | Autenticación | Fuerza bruta y relleno de credenciales, enumeración de cuentas, omisión del MFA, flujo OIDC (`state`, `nonce`, redirección), relevo del ingreso con firma, reutilización del token de renovación | `backend/src/Sgdi.Api/Funciones/Autenticacion.cs`, `backend/src/Sgdi.Api/Funciones/Oidc.cs`, `backend/src/Sgdi.Api/Funciones/FirmaDigitalApi.cs` |
| 8 | Lógica de negocio archivística | Ejecutar una eliminación sin aprobación o con bloqueo legal, aprobar la propia acta, votar sin estar presente, emitir sin revisión, modificar expedientes cerrados o transferidos | `backend/src/Sgdi.Api/Funciones/Disposicion.cs`, `backend/src/Sgdi.Api/Funciones/ComiteApi.cs`, `backend/src/Sgdi.Api/Funciones/Redaccion.cs` |
| 9 | Integridad de la bitácora | Intentar alterar eventos por la API o inyectar datos que rompan la representación canónica de la huella | `backend/src/Sgdi.Infraestructura/Bitacora/CadenaBitacora.cs` |
| 10 | Exportaciones | Inyección de fórmulas en CSV, fuga de títulos confidenciales en índices, reportes, avisos y búsqueda por significado | `backend/src/Sgdi.Api/Web/CsvSeguro.cs`, `backend/src/Sgdi.Api/Funciones/IndiceExpediente.cs` |
| 11 | Editor ONLYOFFICE | Reutilización o falsificación de enlaces firmados de un uso y de los JWT de configuración y guardado | `backend/src/Sgdi.Infraestructura/Oficina/ServicioOficina.cs` |

### 2.5 Plantilla de hallazgos

| ID | Fecha | Título | Severidad (CVSS 3.1 / 4.0) | Requisito ASVS | Componente / ruta | Descripción y pasos para reproducir | Evidencia | Impacto | Recomendación | Responsable | Fecha compromiso | Estado (abierto / corregido / aceptado) | Verificación del cierre |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| PT-001 | | | | | | | | | | | | | |
| PT-002 | | | | | | | | | | | | | |

Al cerrar cada hallazgo, agregue una fila a [SEGURIDAD.md](../SEGURIDAD.md) en *Corregido* o *Pendiente o aceptado* y
actualice el estado del requisito en este documento.
