# Revisión de seguridad de SGDI — diciembre 2026

Revisión completa pedida como «blindaje» de la aplicación: login, secretos, aislamiento de datos, transporte, entradas,
archivos, dependencias e historial de Git. Se hizo con lectura adversarial del código (dos revisiones independientes por
áreas), escaneo de dependencias, búsqueda de claves en todo el historial y pruebas en vivo contra la API local y la demo.

**Resultado general:** la base era sólida (no hubo fallas críticas en la aplicación ni claves filtradas). Se corrigieron
16 puntos (13 del código, 2 dependencias y 1 de configuración); quedan 3 pendientes que dependen de infraestructura o
de una decisión.

## 1. Lo que se corrigió

| # | Severidad | Hallazgo | Corrección | Prueba |
|---|---|---|---|---|
| 1 | Alta | Con la cuenta bloqueada, el ingreso respondía 423 solo si la contraseña era correcta: se podía seguir adivinando durante el bloqueo | Bloqueada, no se evalúa la contraseña y la respuesta es la genérica (mismo mensaje para usuario inexistente, contraseña errada y cuenta bloqueada) | En vivo en la demo: tras 5 fallos, la contraseña correcta da 401 con el mismo mensaje que un usuario inexistente |
| 2 | Media | Contraseña temporal o vencida y «MFA obligatorio» solo se exigían en la interfaz; con el token se usaba la API directamente | Filtro en el servidor: con una obligación pendiente solo responden `/api/auth/*`, `/api/perfil/*` y `/api/publico/*`; lo demás da 403 | En vivo: `/api/documentos` → 403 «Debe activar la verificación en dos pasos»; `/api/perfil/sesiones` → 200. Unitaria |
| 3 | Media | Portal ciudadano: pedir un código nuevo reiniciaba los intentos (se podía adivinar el código de 6 dígitos) y cada pedido mandaba un correo (bombardeo del buzón) | Topes por cuenta y por hora: 3 códigos emitidos y 10 códigos errados en total | Unitaria |
| 4 | Media | Lotes de digitalización confidenciales visibles desde otras unidades | Misma regla que los documentos: su unidad, quien lo abrió o «ver confidenciales de otras unidades» | Unitaria |
| 5 | Media | El tipo de archivo lo declaraba el cliente y se servía «en línea» (HTML disfrazado de PDF en el origen de la app); XML no estaba bloqueado | El tipo se deduce siempre del nombre, también al servir; XML bloqueado; solo PDF e imágenes se abren en el navegador, lo demás se descarga | Unitaria |
| 6 | Media | «Bomba ZIP»: un .docx de pocos KB que se infla a cientos de MB agotaba la memoria al indexarlo | Tope por parte (64 MB) y total (160 MB) contando lo que realmente se descomprime; DTD prohibidos | Unitaria con un .docx de 80 MB descomprimidos |
| 7 | Media | Sin redirección a HTTPS: `http://demo-sgdi…` respondía la página | nginx redirige a HTTPS cuando el proxy avisa que la petición llegó por HTTP | En vivo en la demo: `http://` → 301 a `https://` |
| 8 | Baja | HSTS solo en las respuestas de `/api` y por 30 días | nginx envía HSTS de un año en todas las respuestas HTTPS; la API también sube a un año | En vivo en la demo: `max-age=31536000` en páginas y API |
| 9 | Baja | Un código TOTP se podía usar dos veces dentro de su ventana | Se recuerda el paso usado por persona (anti-repetición) en el ingreso, la desactivación del MFA y la firma | Unitaria |
| 10 | Baja | Un formulario de otro subdominio (crinnovasoft.com) podía forzar la renovación o el cierre de la sesión (CSRF por cookie) | `/api/auth/renovar` y `/api/auth/salir` exigen JSON | En vivo (local y demo): formulario → 415; JSON → 200 |
| 11 | Baja | La verificación pública y el archivo histórico gastaban el cupo del login (20/min) | Cupo propio «publico» de 60/min | En vivo: tras agotar el login (429), la verificación sigue respondiendo |
| 12 | Baja | Webhook de correo: leía todo el cuerpo antes de validar la firma, sin límite de peticiones | Cuerpo máximo de 64 KB y límite de peticiones | Compilación y pruebas |
| 13 | Baja | `GET /api/oficina/estado` respondía sin sesión | Exige sesión | En vivo (local y demo): 401 sin token |
| 14 | Alta (dependencia) | `Microsoft.Bcl.Cryptography` 10.0.2 (GHSA-jhxf-6qff-p2jg), transitiva de JwtBearer | Fijada a 11.0.1 con fijación central de transitivas | `dotnet list package --vulnerable`: sin vulnerables |
| 15 | Moderada (solo compilación) | `css-what` 8.0.0 en la herramienta de compilación | `npm audit fix` → 8.1.0 | `npm audit`: 0 vulnerabilidades |
| 16 | Higiene | La demo usaba el mismo secreto de enlaces del editor que producción | Secreto propio para la demo | Publicado |

Pruebas automáticas: **312 del backend** (24 nuevas en `PruebasBlindaje.cs`) y **13 del frontend**, todas en verde;
compilación Release con `-warnaserror` limpia.

## 2. Lo que se revisó y ya estaba bien

- **Contraseñas:** PBKDF2-SHA512 (ASP.NET Identity v3) con rehash automático; política de longitud y bloqueo configurable.
- **Login:** mensaje genérico y tiempo igualado con hash ficticio para usuarios inexistentes; MFA con bloqueo propio; OIDC con PKCE, `state`, `nonce` y sin redirecciones abiertas.
- **Sesión:** JWT de 10 minutos validado completo (firma, emisor, audiencia, vigencia), clave de al menos 32 bytes; en cada pedido se comprueba que la cuenta siga activa y la sesión abierta. Token de acceso solo en memoria; renovación con cookie `HttpOnly`, `Secure`, `SameSite=Strict`, rotación y detección de reutilización. El cierre de sesión revoca en el servidor.
- **Recuperación:** los códigos se guardan con hash, se comparan en tiempo constante, son de un solo uso y vencen en 15 minutos.
- **Aislamiento de datos:** modelo de acceso por atributos (nivel, unidad, préstamos, negaciones) aplicado en documentos, expedientes, versiones, descargas, IA, flujos y portal ciudadano. Todo endpoint anónimo es intencional y va protegido por firma, HMAC, token o código.
- **Rutas de administración:** cada endpoint exige su permiso en el servidor; las guardas de Angular solo esconden opciones.
- **Validación en el servidor:** DTO con anotaciones y `AddValidation`; nunca se reciben entidades de la base (sin asignación masiva).
- **SQL:** solo consultas parametrizadas de EF Core; los dos `ExecuteSqlRaw` usan constantes.
- **XSS:** sin `unsafe-inline` en scripts; HTML del editor depurado en cliente y servidor; correos con `HtmlEncode`.
- **CORS:** cerrado por defecto (un origen ajeno no recibe permiso, comprobado en la demo).
- **Cabeceras:** CSP, `X-Frame-Options: DENY`, `nosniff`, `Referrer-Policy`, `Permissions-Policy`.
- **Producción:** `ASPNETCORE_ENVIRONMENT=Production`, OpenAPI y detalle de excepciones solo en desarrollo, sin mapas de código fuente.
- **Archivos expuestos:** `/.env`, `/.git/config`, `appsettings*.json`, `*.map`, Swagger: ninguno existe en el sitio (las 200 son la página de la app).
- **Historial de Git:** 70 commits revisados; solo hay marcadores de ejemplo, ninguna clave real. **No hubo claves que rotar.**
- **Paquetes:** todos los paquetes del backend y del frontend se usan.
- **Precios y pagos:** la aplicación no tiene; los únicos cálculos (ahorro de papel) se hacen en el servidor.
- **Bitácora:** ingresos fallidos, bloqueos, accesos denegados y cambios de seguridad quedan registrados con cadena de integridad; los eventos críticos avisan a Teams.

## 3. Pendiente

| Severidad | Pendiente | Qué hace falta |
|---|---|---|
| **Crítica (infraestructura)** | El Docker de 192.168.40.7 escucha en el puerto 2375 **sin autenticación ni cifrado**. Cualquier equipo de la red local puede leer el entorno de los contenedores (clave JWT, KEK, cadena de Azure Blob, claves de IA y correo) y tomar el equipo | Cerrar el 2375 en el firewall y usar TLS mutuo (2376) o un contexto `ssh://`. Después, **rotar** los secretos que viven en ese equipo |
| Media | Los puertos 8098 y 8100 del remoto aceptan conexiones de toda la red local; ahí se puede falsificar `X-Forwarded-For` y evadir el límite por IP | Restringir esos puertos en el firewall al equipo del túnel |
| Baja | La demo usa la misma cuenta de Azure Blob (clave de cuenta completa), Azure OpenAI y Correo que producción | Para Blob, una SAS limitada al contenedor `sgdi-demo` |

Ya documentados antes y sin cambio: antivirus de archivos subidos, prueba de penetración externa, comparación contra
contraseñas filtradas, bóveda de claves (KEK en variable de entorno). Ver [seguridad-asvs.md](seguridad-asvs.md).
