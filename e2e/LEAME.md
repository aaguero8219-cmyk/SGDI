# Pruebas de punta a punta y de accesibilidad

Pruebas con [Playwright](https://playwright.dev) contra una instalación de SGDI en marcha, y revisión automática de
accesibilidad WCAG 2.2 AA con [axe-core](https://github.com/dequelabs/axe-core). Usan el Microsoft Edge instalado en el
equipo (`channel: 'msedge'`), así que no descargan navegadores.

## Ejecutar

```powershell
cd e2e
npm install
npx playwright test                  # todo (escritorio y celular)
npx playwright test --grep "@a11y"   # solo accesibilidad
npx playwright show-report informe   # informe HTML con capturas y trazas de los fallos
```

Por defecto apuntan al entorno local de desarrollo (web en `http://localhost:4410`, API en `:5450`) e ingresan con el
*Proveedor de pruebas*. Para otro entorno:

```powershell
$env:SGDI_URL = 'https://demo-sgdi.crinnovasoft.com'
$env:SGDI_USUARIO = '<cuenta de pruebas sin MFA>'
$env:SGDI_CLAVE = '<su contraseña>'
npx playwright test
```

No use cuentas reales ni ponga contraseñas en archivos: solo variables de entorno de la sesión.

**En el demo no hace falta ninguna variable más que `SGDI_URL`.** Las cuentas y su contraseña son públicas
(`/api/demo`), así que las pruebas ingresan solas como `ana.rojas`, la administradora funcional. `publicar-todo.ps1` corre
`criticos` y `flujos` contra el demo después de cada publicación.

## Qué cubren

| Archivo | Contenido |
|---|---|
| `pruebas/criticos.spec.ts` | Lo que no puede romperse sin que alguien se entere: una frase en la paleta (Ctrl+K) va a la búsqueda inteligente; el tablero muestra la vigilancia del sistema, la prueba de restauración y RÚBRICA; registrar documento ofrece la sugerencia con IA; el portal ofrece ingresar con huella y recibe lo que se comparte. |
| `pruebas/flujos.spec.ts` | Inicio, búsqueda y ficha de documento, expediente con su índice, tablero de gestión, asistente de alta (sin aplicar), vista para celular, panel de Office, verificación pública, manifiesto y service worker. |
| `pruebas/movil.spec.ts` | *Mis pendientes* en pantalla de celular (Pixel 7) sin desplazamiento horizontal. |
| `pruebas/accesibilidad.spec.ts` | axe-core (WCAG 2.0/2.1/2.2 A y AA) en 3 pantallas públicas y 10 con sesión, **en modo claro (proyecto `escritorio`) y oscuro (proyecto `oscuro`)**. Falla con infracciones serias o críticas; las moderadas quedan en el informe. |

Las pruebas con sesión ingresan **una sola vez por archivo**: el servidor limita los ingresos seguidos (protección contra
fuerza bruta) y respondería 429.

Resultado al 12 de diciembre de 2026: **36 pruebas correctas; 0 infracciones serias o críticas en las 13 pantallas, en modo claro y oscuro.**
Detalle y criterios manuales pendientes en `docs/cumplimiento/accesibilidad-wcag.md`.

## Agregar una pantalla a la auditoría

Añada su ruta a `PANTALLAS` en `pruebas/accesibilidad.spec.ts`.
