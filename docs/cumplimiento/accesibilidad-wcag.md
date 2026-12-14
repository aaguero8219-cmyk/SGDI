# Informe de accesibilidad — WCAG 2.2 nivel AA

| Dato | Valor |
| --- | --- |
| Versión | 1.0 |
| Fecha | 2026-12-12 |
| Norma | Pautas de Accesibilidad para el Contenido Web (WCAG) 2.2, nivel AA |
| Marco nacional | Ley 7600 (Igualdad de oportunidades para las personas con discapacidad) y Ley 8661 (Convención sobre los derechos de las personas con discapacidad) |
| Alcance | Interfaz web de SGDI (`frontend/`): pantallas públicas y con sesión, en escritorio y celular |
| Leyenda de estados | Ver [LEAME.md](LEAME.md#3-leyenda-de-estados) |
| Documento relacionado | [ACCESIBILIDAD.md](../ACCESIBILIDAD.md): garantías de la interfaz y revisión de 24 hallazgos corregidos |

## 1. Resumen

- La revisión automática con **axe-core** sobre **13 pantallas** terminó el 2026-12-12 con **0 infracciones serias o
  críticas**, después de las correcciones de la sección 4.
- Los criterios nuevos de WCAG 2.2 se revisaron en el código (sección 5): la mayoría se cumplen; *Foco no oculto* (2.4.11)
  y *Movimientos de arrastre* (2.5.7) quedan **parciales**.
- **Falta la prueba manual con lectores de pantalla** (NVDA, JAWS, VoiceOver) y con personas usuarias de tecnologías de
  apoyo. Sin ella no se puede declarar la conformidad completa con WCAG 2.2 AA: las herramientas automáticas detectan
  solo una parte de los problemas.

## 2. Metodología

### 2.1 Revisión automática

| Elemento | Detalle |
| --- | --- |
| Herramienta | `@axe-core/playwright` 4.10 sobre `@playwright/test` 1.55, con Microsoft Edge instalado (`e2e/package.json`, `e2e/playwright.config.ts`) |
| Reglas | Etiquetas `wcag2a`, `wcag2aa`, `wcag21a`, `wcag21aa`, `wcag22aa` (`e2e/pruebas/apoyo.ts`, función `revisarAccesibilidad`) |
| Criterio de falla | La prueba falla con cualquier infracción de impacto **serio** o **crítico**. Las de impacto moderado o menor se imprimen y quedan en el informe para revisión manual |
| Exclusiones | Contenido dentro de `iframe` (visor de PDF del navegador y editor ONLYOFFICE, que son de terceros) |
| Configuración regional | `es-CR`, zona `America/Costa_Rica` |
| Archivo de pruebas | `e2e/pruebas/accesibilidad.spec.ts` (todas las pruebas llevan la etiqueta `@a11y`) |

Pantallas auditadas:

| # | Ruta | Tipo | Contenido |
| --- | --- | --- | --- |
| 1 | `/acceso` | Pública | Ingreso (contraseña, MFA, OIDC, firma digital) |
| 2 | `/verificar` | Pública | Verificación de documentos firmados |
| 3 | `/portal` | Pública | Portal ciudadano y de consulta |
| 4 | `/inicio` | Con sesión | Inicio y resumen |
| 5 | `/buscar` | Con sesión | Búsqueda |
| 6 | `/expedientes` | Con sesión | Lista de expedientes |
| 7 | `/bandeja` | Con sesión | Bandeja de distribución |
| 8 | `/tareas` | Con sesión | Tareas |
| 9 | `/tablero` | Con sesión | Tablero de gestión |
| 10 | `/alta` | Con sesión | Alta de la institución |
| 11 | `/movil` | Con sesión | Vista para celular |
| 12 | `/reportes` | Con sesión | Reportes |
| 13 | `/perfil` | Con sesión | Perfil, MFA y preferencias |

Además, `e2e/pruebas/movil.spec.ts` corre los flujos etiquetados `@movil` con el perfil de un Pixel 7.

### 2.2 Revisión del código

Se revisaron plantillas y estilos para los criterios que axe no comprueba o comprueba solo en parte (sección 5). Las
garantías generales (formularios, foco, teclado, contraste, regiones vivas, preferencias) están descritas en
[ACCESIBILIDAD.md](../ACCESIBILIDAD.md) y no se repiten aquí.

### 2.3 Cómo ejecutar la revisión

En PowerShell, contra el entorno local de desarrollo (API en `:5450`, web en `:4410`, con el «Proveedor de pruebas»
OIDC):

```powershell
cd e2e; npm install; npx playwright test --grep @a11y
```

Contra otro ambiente, defina la URL y una **cuenta de pruebas sin MFA** por variables de entorno (nunca escriba
credenciales en archivos):

```powershell
$env:SGDI_URL = "https://sgdi-pruebas.institucion.go.cr"
$env:SGDI_USUARIO = "<cuenta de pruebas>"
$env:SGDI_CLAVE = "<desde la bóveda>"
cd e2e; npx playwright test --grep @a11y
```

- Equivalente: `npm run accesibilidad`. El informe HTML queda en `e2e/informe` (`npm run informe` lo abre).
- Para auditar una pantalla nueva, agréguela a la lista `PANTALLAS` (o a las públicas) de
  `e2e/pruebas/accesibilidad.spec.ts`.
- Estas pruebas **no corren en la integración continua** (`.github/workflows/ci.yml`); se ejecutan a mano antes de cada
  versión. Incorporarlas a la CI es una mejora pendiente.

### 2.4 Cómo interpretar los hallazgos moderados

No todo lo que reporta axe es un incumplimiento. Para cada hallazgo moderado o menor del informe:

1. Reprodúzcalo en la pantalla y revise el criterio WCAG que cita la regla.
2. Si es un falso positivo (por ejemplo, contraste sobre un fondo con degradado que axe no puede calcular, o
   «necesita revisión»), anótelo con su justificación en la sección 6 de este informe.
3. Si es real, corríjalo y vuelva a ejecutar la revisión.

## 3. Resultado de la revisión automática (2026-12-12)

| Pantallas | Infracciones serias o críticas | Resultado |
| --- | --- | --- |
| 13 de 13 | 0 | Aprobado (después de las correcciones de la sección 4) |

## 4. Correcciones hechas para llegar al resultado

| # | Hallazgo | Criterio WCAG | Corrección | Evidencia |
| --- | --- | --- | --- | --- |
| 1 | Texto secundario del menú lateral con contraste insuficiente | 1.4.3 Contraste (mínimo) | Se oscureció la variable `--lat-tenue` (5,2:1 sobre el fondo del menú en tema claro; valor propio en tema oscuro) y se calcula también para colores de menú personalizados | `frontend/src/estilos/pulido.css`, `frontend/src/app/core/configuracion.service.ts` |
| 2 | El nombre accesible del logotipo y del saludo no contenía el texto visible | 2.5.3 Etiqueta en el nombre | Los nombres accesibles ahora incluyen el texto que se ve | `frontend/src/app/layout/shell.html` |
| 3 | Texto de la pastilla de nivel de acceso con contraste insuficiente | 1.4.3 | Colores de texto de las pastillas ajustados | Hojas de estilo en `frontend/src/estilos/` |
| 4 | Colores de los indicadores de tendencia con contraste insuficiente | 1.4.3 | Colores de los indicadores ajustados | Tablero e inicio (`frontend/src/app/features/`) |
| 5 | Texto del aviso en el perfil con contraste insuficiente | 1.4.3 | Color del texto del aviso ajustado | `frontend/src/app/features/perfil/` |

## 5. Criterios nuevos de WCAG 2.2

| Criterio | Nivel | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- | --- |
| 2.4.11 Foco no oculto (mínimo) | AA | El componente con foco no queda totalmente tapado por contenido del autor | Contorno visible en todos los controles (`:focus-visible`); las notificaciones no se cierran con el foco encima; el menú móvil cerrado sale del orden de tabulación. **Riesgo:** hay elementos fijos o pegajosos (encabezado de la columna `.columna > .encabezado`, barra `.barra-guardar` al pie, barra del portal `.pt-barra`, notificaciones `.tostadas`) y no se definió `scroll-padding` en el documento, por lo que un control enfocado con Tab podría quedar detrás de ellos | `frontend/src/estilos/base.css`, `frontend/src/estilos/pulido.css`, `frontend/src/estilos/portal.css`, `frontend/src/styles.css` | Parcial (requiere prueba manual; sugerido `scroll-padding-top`/`bottom` igual a la altura de esas barras) |
| 2.4.12 Foco no oculto (mejorado) | AAA | — | Fuera del nivel exigido | — | No aplica (AAA) |
| 2.4.13 Apariencia del foco | AAA | — | Contorno de 2 px con separación de 2 px; fuera del nivel exigido | `frontend/src/estilos/base.css` | No aplica (AAA) |
| 2.5.7 Movimientos de arrastre | AA | Lo que se hace arrastrando se puede hacer con un solo puntero sin arrastrar | Zonas de carga de archivos: son una etiqueta de un campo de archivo, se puede hacer clic o usar el teclado. Versión pública: marcar una zona libre exige arrastrar; las alternativas sin arrastre son «Tachar página completa», las sugerencias automáticas y los términos a buscar, pero **en páginas escaneadas sin texto no hay forma de marcar una zona parcial sin arrastrar** | `frontend/src/app/features/documentos/captura.html`, `frontend/src/app/features/documentos/version-publica.ts` | Parcial |
| 2.5.8 Tamaño del objetivo (mínimo) | AA | Objetivos de al menos 24 × 24 px o con espacio suficiente | Botones de 40 px (32 px los chicos), botones de ícono de 40 px (34 px en el visor), campos de 42 px, acciones móviles de 44 px. axe (regla `target-size`, etiqueta `wcag22aa`) no reportó infracciones en las 13 pantallas | `frontend/src/estilos/base.css`, `frontend/src/estilos/extra.css` | Cumple (pantallas auditadas) |
| 3.2.6 Ayuda consistente | A | Los mecanismos de ayuda aparecen en el mismo orden relativo en todas las páginas | En el área con sesión, el enlace «Ayuda» del pie del menú y el panel «¿Necesita ayuda?» con «Abrir el manual» están en el armazón común, por lo que aparecen igual en todas las pantallas | `frontend/src/app/layout/shell.html` | Cumple |
| 3.3.7 Entrada redundante | A | No pedir de nuevo en el mismo proceso datos ya ingresados | Borradores con guardado automático; la IA solo completa campos vacíos; el navegador puede autocompletar el ingreso (`autocomplete`). No se revisaron todos los asistentes de varios pasos (alta de la institución, solicitudes del portal) | `frontend/src/app/features/acceso/acceso.html`; [ARQUITECTURA.md](../ARQUITECTURA.md#producción-documental-fase-4) | Parcial (requiere prueba manual de los asistentes) |
| 3.3.8 Autenticación accesible (mínimo) | AA | No exigir una prueba de función cognitiva (memorizar, transcribir) sin alternativa | Campos con `autocomplete="username"`, `current-password` y `one-time-code` (gestores de contraseñas y pegado permitidos; no se bloquea el pegado); botón para mostrar la contraseña; sin CAPTCHA; alternativas sin contraseña: OIDC institucional y firma digital | `frontend/src/app/features/acceso/acceso.html`, `backend/src/Sgdi.Api/Funciones/Oidc.cs` | Cumple |
| 3.3.9 Autenticación accesible (mejorada) | AAA | — | Fuera del nivel exigido | — | No aplica (AAA) |

Otras verificaciones en el código relacionadas con criterios de WCAG 2.0 y 2.1:

| Criterio | Cómo lo cumple SGDI | Evidencia | Estado |
| --- | --- | --- | --- |
| 2.4.1 Evitar bloques | Enlace «Saltar al contenido» como primer elemento del armazón, hacia `#contenido-principal` | `frontend/src/app/layout/shell.html` | Cumple |
| 1.4.3 / 1.4.11 Contraste | Texto ≥ 4,5:1 y bordes ≥ 3:1 en tema claro y oscuro; **modo de alto contraste** (clase `alto-contraste` en la raíz) | `frontend/src/estilos/base.css`, `frontend/src/estilos/pulido.css` | Cumple |
| 2.3.3 / preferencia de movimiento | Respeta `prefers-reduced-motion` y tiene preferencia propia de movimiento reducido | `frontend/src/estilos/base.css`, `frontend/src/estilos/pulido.css`, `frontend/src/estilos/portal.css` | Cumple |
| 1.4.4 Cambio de tamaño del texto | Preferencia de tamaño 100 %, 112 % y 125 % | [ACCESIBILIDAD.md](../ACCESIBILIDAD.md#lo-que-garantiza-la-interfaz) | Cumple |
| 3.3.1 / 3.3.3 Errores | Errores vinculados al campo (`aria-describedby`) y foco al primer error | `frontend/src/app/core/accesibilidad.ts` | Cumple |
| 4.1.3 Mensajes de estado | Regiones vivas de estado y alerta | [ACCESIBILIDAD.md](../ACCESIBILIDAD.md#lo-que-garantiza-la-interfaz) | Cumple |

## 6. Pendiente: pruebas manuales

| # | Prueba | Herramientas | Flujos | Estado |
| --- | --- | --- | --- | --- |
| 1 | Lector de pantalla en Windows | NVDA (última versión) con Firefox y Edge; JAWS con Chrome y Edge | Ingreso (contraseña, MFA, OIDC, firma digital), registro de documento, búsqueda, ficha y visor, redacción y firma, bandeja | Pendiente |
| 2 | Lector de pantalla en Apple | VoiceOver en macOS (Safari) y en iOS | Ingreso, búsqueda, portal ciudadano, verificación pública | Pendiente |
| 3 | Lector de pantalla en Android | TalkBack con Chrome | Vista `/movil`, portal ciudadano | Pendiente |
| 4 | Solo teclado | Navegador sin ratón | Todos los flujos anteriores; árboles, pestañas, diálogos; comprobación del criterio 2.4.11 con barras fijas | Pendiente |
| 5 | Ampliación y reflujo | Zoom del navegador al 200 % y 400 % (criterio 1.4.10) | Pantallas con tablas anchas (expedientes, reportes, bitácora) | Pendiente |
| 6 | Control por voz | Voice Access (Windows) o Control por voz (macOS) | Ingreso y registro (criterio 2.5.3) | Pendiente |
| 7 | Personas usuarias | Sesiones con personas usuarias de lector de pantalla y de baja visión | Ingreso, registro, búsqueda y firma | Pendiente |
| 8 | Documentos generados | Revisión de los PDF/A que emite el sistema (etiquetado, orden de lectura, texto alternativo) con PAC o el comprobador de Acrobat | Oficios emitidos, índices, inventarios, versiones públicas | Pendiente |
| 9 | Componentes de terceros | Visor de PDF del navegador, editor ONLYOFFICE, complementos de Office | Edición en línea y complementos | Pendiente (excluidos de axe) |
| 10 | Hallazgos moderados de axe | Informe `e2e/informe` | Las 13 pantallas | Pendiente de clasificar (real o falso positivo) |

Nota sobre el punto 8: las versiones públicas se generan como imagen rasterizada (para que el tachado sea irreversible,
ver [TRANSPARENCIA.md](../TRANSPARENCIA.md#versiones-públicas-tachado-irreversible)); por diseño no tienen capa de texto,
lo que limita su accesibilidad. Conviene ofrecer, a quien lo solicite, una alternativa accesible del contenido no tachado.

## 7. Registro de pruebas manuales

| Fecha | Prueba (#) | Herramienta y versión | Navegador y SO | Persona evaluadora | Hallazgos (criterio, pantalla, descripción) | Severidad | Acción y responsable | Estado |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| | | | | | | | | |

## 8. Declaración de conformidad

A la fecha, **no se declara conformidad total con WCAG 2.2 AA**. La declaración puede emitirse cuando:

1. La revisión automática se mantenga sin infracciones serias o críticas en todas las pantallas (incluidas las nuevas).
2. Los criterios 2.4.11 y 2.5.7 queden en «Cumple».
3. Se completen las pruebas manuales de la sección 6 y se corrijan sus hallazgos.
