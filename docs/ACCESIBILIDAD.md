# Accesibilidad

La interfaz de SGDI se revisó contra **WCAG 2.2 nivel AA**: plantillas, estilos y contrastes en tema claro y oscuro. Se
corrigieron los 24 hallazgos de la revisión.

## Lo que garantiza la interfaz

- **Formularios.**
  - Cada error de validación se vincula a su campo (`aria-describedby`). Al enviar un formulario con errores, el foco va
    al primer campo que hay que corregir.
  - Los campos obligatorios (marcados con *) se anuncian como obligatorios a los lectores de pantalla.
  - Este comportamiento lo da en toda la aplicación el servicio `core/accesibilidad.ts`.
- **Sesión.** A dos minutos del cierre por inactividad aparece un aviso modal con «Seguir conectado».
- **Teclado.** Todo se opera con teclado:
  - Las pestañas siguen el patrón APG (flechas, Inicio y Fin, tabindex móvil). Usan la directiva `shared/pestanas.ts`.
  - Los árboles (cuadro de clasificación, estructura archivística y archivo físico) usan botones reales para expandir y
    seleccionar.
  - Las filas de las tablas y de las listas tienen como elemento principal un enlace o un botón.
- **Foco.**
  - Hay un contorno visible en todos los controles.
  - Al cambiar de pantalla, el foco va al contenido principal.
  - El menú móvil, los paneles de apariencia y avisos, el cajón lateral y los diálogos llevan el foco al abrirse, lo
    devuelven al cerrarse y se cierran con Escape.
  - El menú móvil cerrado queda fuera del orden de tabulación.
- **Contraste.**
  - El texto llega al menos a 4,5:1, incluidas las pastillas de estado y los títulos del menú.
  - Los bordes de los controles y el interruptor llegan al menos a 3:1, en tema claro y en oscuro.
  - Hay además un modo de alto contraste.
- **Mensajes.** Las notificaciones usan regiones vivas: *estado* para avisos y *alerta* para errores. No se cierran
  mientras el puntero o el foco están sobre ellas. Las listas anuncian el número de resultados y el estado de carga.
- **Contenido.**
  - La información no depende solo del color: la severidad, los cambios entre versiones y los gráficos tienen
    equivalente en texto.
  - Las columnas de acciones tienen encabezado para lectores.
  - Los nombres accesibles contienen el texto visible.
- **Preferencias.** Tema claro u oscuro, alto contraste, tamaño del texto (100 %, 112 % y 125 %) y movimiento reducido
  (también respeta `prefers-reduced-motion`).
- **Estructura.**
  - `lang="es"` y título por pantalla.
  - Enlace para saltar al contenido.
  - Regiones `header`, `nav`, `main` y `footer`, también en la pantalla de ingreso.

## Pendiente o recomendado

- La leyenda visible «Los campos con asterisco (*) son obligatorios» está solo en el registro de documentos. En los
  demás formularios, los lectores de pantalla anuncian igual qué campos son obligatorios.
- Cuando el mensaje de error está dentro de la etiqueta del campo, algunos lectores lo leen dos veces: como parte del
  nombre y como descripción.
- Antes de salir a producción conviene una prueba con personas usuarias de lector de pantalla (NVDA o JAWS en Windows
  y VoiceOver) en los flujos principales: ingreso, registro, búsqueda y firma.
