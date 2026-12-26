// Revisión automática de accesibilidad de las plantillas (WCAG 2.2 AA) que corre en CI antes de publicar.
// Revisa en cada plantilla Angular: imágenes sin texto alternativo (1.1.1), botones sin nombre accesible (4.1.2),
// controles de formulario sin etiqueta (1.3.1 / 3.3.2), enlaces vacíos (2.4.4), tabindex positivo (2.4.3),
// clic en elementos no interactivos sin teclado (2.1.1; data-raton marca un atajo de ratón cuyo equivalente de teclado está al lado) y autoplay de audio o video (1.4.2).
// Uso: node scripts/revisar-accesibilidad.mjs [--estricto]  (sale con 1 si hay hallazgos y se pide --estricto)
import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join, relative } from 'node:path';

const raiz = new URL('../src/app/', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1');
const archivos = [];
(function recorrer(d) {
  for (const n of readdirSync(d)) {
    const p = join(d, n);
    if (statSync(p).isDirectory()) recorrer(p);
    else if ((n.endsWith('.ts') && !n.endsWith('.spec.ts')) || n.endsWith('.html')) archivos.push(p);
  }
})(raiz);

const plantilla = (texto, archivo) => {
  if (archivo.endsWith('.html')) return [{ texto, desde: 0 }];
  const r = [];
  for (const m of texto.matchAll(/template:\s*`([\s\S]*?)`\s*,?\s*\n\s*(?:styles|host|\})/g)) r.push({ texto: m[1], desde: m.index });
  return r;
};
const linea = (texto, i) => texto.slice(0, i).split('\n').length;
const tieneNombre = (atrs) => /\baria-label(ledby)?\s*=|\[attr\.aria-label\]|\[aria-label\]|\btitle\s*=|\[title\]|\[attr\.title\]/.test(atrs);
const hallazgos = [];
const reglas = [
  { id: '1.1.1 imagen sin alt', re: /<img\b([^>]*)>/g, mal: (a) => !/\balt\s*=|\[alt\]|\[attr\.alt\]/.test(a) },
  { id: '2.4.3 tabindex positivo', re: /<[a-z][\w-]*\b([^>]*\btabindex\s*=\s*"[1-9][^>]*)>/g, mal: () => true },
  { id: '1.4.2 reproducción automática', re: /<(?:audio|video)\b([^>]*)>/g, mal: (a) => /\bautoplay\b/.test(a) && !/\bmuted\b/.test(a) },
  // Filas y celdas con clic: válidas si dentro hay un botón o enlace (el teclado llega por ahí); los fondos de cajones y
  // diálogos se cierran con Escape. El resto necesita role y tabindex, o manejar el teclado.
  { id: '2.1.1 clic sin teclado', re: /<(?:div|span|li|td|tr)\b([^>]*\(click\)[^>]*)>/g, mal: (a, resto) => !/\(keydown|\(keyup|\(keypress|\brole\s*=|tabindex|stopPropagation\(\)"/.test(a)
      && !/class="[^"]*(fondo|velo)|\bdata-raton\b/.test(a) && !(/^<t[rd]\b/.test(resto) && /<(button|a|input)\b/.test(resto.slice(0, (resto.search(/^<tr/) === 0 ? resto.search(/<\/tr>/) : resto.search(/<\/td>/)) + 1 || 4000))) },
];
for (const archivo of archivos) {
  const fuente = readFileSync(archivo, 'utf8');
  for (const { texto, desde } of plantilla(fuente, archivo)) {
    for (const r of reglas)
      for (const m of texto.matchAll(r.re))
        if (r.mal(m[1] ?? '', texto.slice(m.index, m.index + 4000))) hallazgos.push({ archivo, l: linea(fuente, desde + m.index), regla: r.id, txt: m[0].slice(0, 110) });
    // Botones e enlaces solo con ícono: deben tener aria-label o title.
    for (const m of texto.matchAll(/<(button|a)\b([^>]*)>([\s\S]*?)<\/\1>/g)) {
      const [, tag, atrs, cuerpo] = m;
      const visible = cuerpo.replace(/<app-icono[^>]*\/?>(<\/app-icono>)?/g, '').replace(/<[^>]+>/g, '').replace(/\s+/g, '');
      if (!visible && !tieneNombre(atrs) && !/aria-hidden="true"/.test(atrs))
        hallazgos.push({ archivo, l: linea(fuente, desde + m.index), regla: tag === 'a' ? '2.4.4 enlace sin nombre' : '4.1.2 botón sin nombre', txt: m[0].slice(0, 110) });
    }
    // Controles sin etiqueta: dentro de <label> o con aria-label / id enlazado.
    for (const m of texto.matchAll(/<(input|select|textarea)\b([^>]*)>/g)) {
      const [, , atrs] = m;
      if (/type="(hidden|submit|button)"/.test(atrs) || tieneNombre(atrs) || (/\[id\]=/.test(atrs) && texto.includes('[for]='))) continue;
      const antes = texto.slice(0, m.index);
      const dentro = antes.lastIndexOf('<label') > antes.lastIndexOf('</label>');
      const id = /\bid="([^"]+)"/.exec(atrs)?.[1];
      if (dentro || (id && (texto.includes(`for="${id}"`) || texto.includes(`[for]="'${id}'"`)))) continue;
      hallazgos.push({ archivo, l: linea(fuente, desde + m.index), regla: '1.3.1 control sin etiqueta', txt: m[0].slice(0, 110) });
    }
  }
}
const porRegla = Object.groupBy(hallazgos, (h) => h.regla);
for (const [regla, lista] of Object.entries(porRegla)) {
  console.log(`\n${regla}: ${lista.length}`);
  for (const h of lista.slice(0, 40)) console.log(`  ${relative(raiz, h.archivo)}:${h.l}  ${h.txt.replace(/\s+/g, ' ')}`);
}
console.log(`\nRevisión de accesibilidad: ${archivos.length} archivos, ${hallazgos.length} hallazgo(s).`);
if (hallazgos.length && process.argv.includes('--estricto')) process.exit(1);
