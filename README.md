# SGDI — Sistema de Gestión Documental

Prototipos navegables del Sistema de Gestión Documental (SGDI) para «Empresa», genérico y sin datos de ninguna
institución. Sirven de base para iniciar el desarrollo: 26 pantallas con roles de mínimo privilegio, bitácora
encadenada, control de acceso RBAC + ABAC, almacenamiento en SharePoint Online, S3 o NAS y cifrado envolvente.

## Estructura

| Ruta | Contenido |
| --- | --- |
| `src/shell.html` | Esqueleto: ingreso con MFA, encabezado, menú y diálogos |
| `src/tokens.css`, `base.css`, `extra.css` | Paleta (temas claro y oscuro) y componentes |
| `src/01-nucleo.js` | Utilidades, roles, menú, rutas por `#hash`, firma |
| `src/02-trabajo.js` | Inicio, captura, expediente, visor, búsqueda |
| `src/03-archivo.js` | Clasificación, retención, transferencias, preservación, verificación |
| `src/04-seguridad.js` | Usuarios, roles y permisos, bitácora y auditoría, IA |
| `src/05-admin.js` | Almacenamiento, parametrización, integraciones, reportes |
| `src/06-complementos.js` | Redactar, recepción, digitalización, préstamos, perfil, operación, capacitación, portal |
| `construir.js` | Une `src/` en un solo `index.html` |
| `index.html` | Prototipo compilado (abrir directo en el navegador) |

## Compilar y ver

```powershell
node construir.js
```

Para navegar con rutas `#pantalla` conviene servirlo por HTTP; en `.claude/launch.json` está la configuración
`sgdi-prototipo` (http://127.0.0.1:4395).

El selector de rol del encabezado abre por omisión en «Todas las pantallas (revisión)»; los demás roles muestran
solo lo que cada perfil puede ver.
