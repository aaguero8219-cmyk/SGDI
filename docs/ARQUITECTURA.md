# SGDI — Arquitectura de la base (fase 1: cimientos)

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

## Desarrollo local

```powershell
docker compose up -d postgres
```

La API (`sgdi-api` en `.claude/launch.json`) corre en http://localhost:5450 y aplica migraciones y semilla al iniciar en desarrollo.
La web (`sgdi-web`) corre en http://localhost:4410 con proxy a la API. Los secretos de desarrollo van en user-secrets
(`ConnectionStrings:Sgdi`, `Jwt:Clave`, `Semilla:ContrasenaAdministrador`).

## Próximas fases

Registro y captura de documentos, expedientes, almacenamiento cifrado (SharePoint Online, S3, NAS con cifrado envolvente),
cuadro de clasificación, retención y disposición, préstamos, búsqueda, firma digital y reportes: los módulos ya figuran en el menú
con la etiqueta «en desarrollo» y sus permisos están en el catálogo.
