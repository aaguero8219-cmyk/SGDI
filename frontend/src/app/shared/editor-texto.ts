import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, effect, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Icono } from './icono';

const PERMITIDAS = new Set(['p', 'div', 'br', 'b', 'strong', 'i', 'em', 'u', 's', 'strike', 'del', 'sub', 'sup', 'span', 'a', 'ul', 'ol', 'li', 'h1', 'h2', 'h3', 'h4',
  'blockquote', 'table', 'thead', 'tbody', 'tfoot', 'tr', 'td', 'th', 'img', 'hr', 'font']);
const DESCARTAR = new Set(['script', 'style', 'template', 'noscript', 'iframe', 'object', 'embed', 'svg', 'math', 'head', 'title', 'meta', 'link', 'xml', 'button',
  'input', 'select', 'textarea', 'form', 'video', 'audio', 'canvas']);
const ESTILOS = new Set(['text-align', 'margin-left', 'padding-left', 'text-indent', 'color', 'background-color', 'font-weight', 'font-style', 'text-decoration',
  'text-decoration-line', 'font-size', 'font-family', 'vertical-align', 'width']);
const MAX_IMAGEN = 2 * 1024 * 1024;

/**
 * Depura HTML pegado o guardado: solo etiquetas, atributos y estilos de formato (el servidor vuelve a depurarlo).
 * Quita scripts, eventos, estilos de Word (mso-*), enlaces que no sean http(s)/mailto e imágenes que no estén incrustadas.
 */
export function depurarHtml(html: string): string {
  const doc = new DOMParser().parseFromString(`<!DOCTYPE html><html><body>${html}</body></html>`, 'text/html');
  const limpiar = (n: Node): void => {
    for (const h of Array.from(n.childNodes)) {
      if (h.nodeType === Node.COMMENT_NODE) { h.remove(); continue; }
      if (h.nodeType !== Node.ELEMENT_NODE) continue;
      const e = h as HTMLElement;
      const tag = e.tagName.toLowerCase();
      if (DESCARTAR.has(tag) || (tag === 'img' && !/^data:image\/(png|jpe?g|gif);base64,/.test(e.getAttribute('src') ?? ''))) { e.remove(); continue; }
      limpiar(e);
      if (!PERMITIDAS.has(tag)) { e.replaceWith(...Array.from(e.childNodes)); continue; }
      for (const a of Array.from(e.attributes)) {
        const n2 = a.name.toLowerCase();
        const ok = (n2 === 'style') || (n2 === 'href' && tag === 'a' && /^(https?:|mailto:)/i.test(a.value.trim()))
          || (n2 === 'src' && tag === 'img') || ((n2 === 'width' || n2 === 'height') && tag === 'img') || (n2 === 'colspan' && (tag === 'td' || tag === 'th'))
          || (n2 === 'class' && tag === 'hr' && a.value.includes('salto-pagina')) || (n2 === 'start' && tag === 'ol') || (n2 === 'align')
          || (tag === 'font' && (n2 === 'color' || n2 === 'size' || n2 === 'face'));
        if (!ok) e.removeAttribute(a.name);
      }
      if (e.hasAttribute('style')) {
        const limpio = Array.from(e.style).filter((p) => ESTILOS.has(p) && !/url\(|expression/i.test(e.style.getPropertyValue(p)))
          .map((p) => `${p}:${e.style.getPropertyValue(p)}`).join(';');
        if (limpio) e.setAttribute('style', limpio); else e.removeAttribute('style');
      }
      if (tag === 'hr' && e.getAttribute('class') !== 'salto-pagina') e.removeAttribute('class');
    }
  };
  limpiar(doc.body);
  return doc.body.innerHTML.trim();
}

/** ¿Tiene texto o algo visible (una tabla, una imagen)? */
export function htmlConContenido(html: string | null | undefined): boolean {
  if (!html) return false;
  const doc = new DOMParser().parseFromString(html, 'text/html');
  return !!doc.body.textContent?.trim() || !!doc.body.querySelector('img,table');
}

interface Estado { negrita: boolean; cursiva: boolean; subrayado: boolean; tachado: boolean; vinetas: boolean; numeros: boolean; bloque: string; alineacion: string; }

/**
 * Editor del cuerpo de un documento, con el formato que después se traslada a Word: estilos de párrafo, negrita,
 * cursiva, subrayado, color, resaltado, tamaño, alineación, listas, sangrías, tablas, enlaces, imágenes y salto de página.
 * Lo que se pega desde Word o desde una página conserva el formato útil y pierde lo demás.
 */
@Component({
  selector: 'app-editor-texto',
  imports: [FormsModule, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="editor-rico" [class.deshabilitado]="deshabilitado()">
      @if (!deshabilitado()) {
        <div class="barra-editor" role="toolbar" [attr.aria-label]="'Formato de ' + etiqueta()" (mousedown)="guardarSeleccion()">
          <select class="chico" aria-label="Estilo de párrafo" [ngModel]="estado().bloque" (ngModelChange)="bloque($event)">
            <option value="p">Párrafo</option><option value="h1">Título 1</option><option value="h2">Título 2</option><option value="h3">Título 3</option>
          </select>
          <select class="chico" aria-label="Tamaño de letra" [ngModel]="''" (ngModelChange)="tamano($event)">
            <option value="">Tamaño</option>
            @for (t of tamanos; track t) { <option [value]="t">{{ t }} pt</option> }
          </select>
          <span class="sep" aria-hidden="true"></span>
          <button type="button" class="b-ed" title="Negrita (Ctrl+B)" aria-label="Negrita" [attr.aria-pressed]="estado().negrita" (click)="cmd('bold')"><app-icono nombre="bold" [tam]="16" /></button>
          <button type="button" class="b-ed" title="Cursiva (Ctrl+I)" aria-label="Cursiva" [attr.aria-pressed]="estado().cursiva" (click)="cmd('italic')"><app-icono nombre="italic" [tam]="16" /></button>
          <button type="button" class="b-ed" title="Subrayado (Ctrl+U)" aria-label="Subrayado" [attr.aria-pressed]="estado().subrayado" (click)="cmd('underline')"><app-icono nombre="underline" [tam]="16" /></button>
          <button type="button" class="b-ed" title="Tachado" aria-label="Tachado" [attr.aria-pressed]="estado().tachado" (click)="cmd('strikeThrough')"><app-icono nombre="strikethrough" [tam]="16" /></button>
          <button type="button" class="b-ed" title="Superíndice" aria-label="Superíndice" (click)="cmd('superscript')"><app-icono nombre="superscript" [tam]="16" /></button>
          <button type="button" class="b-ed" title="Subíndice" aria-label="Subíndice" (click)="cmd('subscript')"><app-icono nombre="subscript" [tam]="16" /></button>
          <label class="b-ed color" title="Color de letra"><app-icono nombre="baseline" [tam]="16" /><span class="sr">Color de letra</span>
            <input type="color" value="#c00000" (input)="cmd('foreColor', $any($event.target).value)" /></label>
          <label class="b-ed color" title="Resaltar"><app-icono nombre="highlighter" [tam]="16" /><span class="sr">Resaltado</span>
            <input type="color" value="#fff2a8" (input)="cmd('hiliteColor', $any($event.target).value)" /></label>
          <span class="sep" aria-hidden="true"></span>
          @for (a of alineaciones; track a.cmd) {
            <button type="button" class="b-ed" [title]="a.t" [attr.aria-label]="a.t" [attr.aria-pressed]="estado().alineacion === a.v" (click)="cmd(a.cmd)"><app-icono [nombre]="a.i" [tam]="16" /></button>
          }
          <span class="sep" aria-hidden="true"></span>
          <button type="button" class="b-ed" title="Viñetas" aria-label="Viñetas" [attr.aria-pressed]="estado().vinetas" (click)="cmd('insertUnorderedList')"><app-icono nombre="list" [tam]="16" /></button>
          <button type="button" class="b-ed" title="Numeración" aria-label="Numeración" [attr.aria-pressed]="estado().numeros" (click)="cmd('insertOrderedList')"><app-icono nombre="list-ordered" [tam]="16" /></button>
          <button type="button" class="b-ed" title="Reducir sangría" aria-label="Reducir sangría" (click)="cmd('outdent')"><app-icono nombre="indent-decrease" [tam]="16" /></button>
          <button type="button" class="b-ed" title="Aumentar sangría" aria-label="Aumentar sangría" (click)="cmd('indent')"><app-icono nombre="indent-increase" [tam]="16" /></button>
          <span class="sep" aria-hidden="true"></span>
          <button type="button" class="b-ed" title="Insertar tabla" aria-label="Insertar tabla" [attr.aria-expanded]="tablaAbierta()" (click)="tablaAbierta.set(!tablaAbierta())"><app-icono nombre="table" [tam]="16" /></button>
          <button type="button" class="b-ed" title="Enlace" aria-label="Enlace" (click)="enlace()"><app-icono nombre="link" [tam]="16" /></button>
          <label class="b-ed" title="Imagen (PNG o JPG, hasta 2 MB)"><app-icono nombre="image" [tam]="16" /><span class="sr">Insertar imagen</span>
            <input type="file" accept="image/png,image/jpeg,image/gif" hidden (change)="imagenArchivo($any($event.target))" /></label>
          <button type="button" class="b-ed" title="Salto de página" aria-label="Salto de página" (click)="saltoPagina()"><app-icono nombre="separator-horizontal" [tam]="16" /></button>
          <span class="sep" aria-hidden="true"></span>
          <button type="button" class="b-ed" title="Quitar formato" aria-label="Quitar formato" (click)="cmd('removeFormat')"><app-icono nombre="eraser" [tam]="16" /></button>
          <button type="button" class="b-ed" title="Deshacer (Ctrl+Z)" aria-label="Deshacer" (click)="cmd('undo')"><app-icono nombre="undo" [tam]="16" /></button>
          <button type="button" class="b-ed" title="Rehacer (Ctrl+Y)" aria-label="Rehacer" (click)="cmd('redo')"><app-icono nombre="redo" [tam]="16" /></button>
          @if (tablaAbierta()) {
            <div class="pop-tabla">
              <label>Filas <input type="number" min="1" max="50" class="numero-corto" [ngModel]="filas()" (ngModelChange)="filas.set(+$event)" /></label>
              <label>Columnas <input type="number" min="1" max="12" class="numero-corto" [ngModel]="columnas()" (ngModelChange)="columnas.set(+$event)" /></label>
              <label class="interruptor-linea"><input type="checkbox" [ngModel]="conEncabezado()" (ngModelChange)="conEncabezado.set($event)" /> Primera fila de títulos</label>
              <button type="button" class="btn chico" (click)="tabla()">Insertar</button>
            </div>
          }
        </div>
      }
      <div #area class="hoja-editor" [attr.contenteditable]="deshabilitado() ? 'false' : 'true'" role="textbox" aria-multiline="true" [attr.aria-label]="etiqueta()"
        [attr.aria-readonly]="deshabilitado()" [attr.data-vacio]="placeholder()" spellcheck="true" lang="es"
        (input)="alEscribir()" (paste)="pegar($event)" (drop)="soltar($event)" (keydown)="tecla($event)" (keyup)="leerEstado()" (mouseup)="leerEstado()" (blur)="guardarSeleccion()"></div>
      <div class="pie-editor"><small class="tenue">{{ palabras() }} palabras</small>
        @if (aviso()) { <small class="error-campo" role="status">{{ aviso() }}</small> }
        <small class="tenue">Puede pegar desde Word: se conserva el formato del texto, las listas y las tablas.</small></div>
    </div>
  `,
})
export class EditorTexto {
  readonly valor = input<string>('');
  readonly deshabilitado = input(false);
  readonly etiqueta = input('Cuerpo del documento');
  readonly placeholder = input('Escriba aquí el cuerpo del documento. El encabezado, los datos, la firma y el pie los pone la plantilla.');
  readonly cambio = output<string>();
  private readonly area = viewChild.required<ElementRef<HTMLDivElement>>('area');
  protected readonly estado = signal<Estado>({ negrita: false, cursiva: false, subrayado: false, tachado: false, vinetas: false, numeros: false, bloque: 'p', alineacion: 'left' });
  protected readonly palabras = signal(0);
  protected readonly aviso = signal('');
  protected readonly tablaAbierta = signal(false);
  protected readonly filas = signal(3);
  protected readonly columnas = signal(3);
  protected readonly conEncabezado = signal(true);
  protected readonly tamanos = [8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 36];
  protected readonly alineaciones = [
    { cmd: 'justifyLeft', v: 'left', t: 'Alinear a la izquierda', i: 'align-left' }, { cmd: 'justifyCenter', v: 'center', t: 'Centrar', i: 'align-center' },
    { cmd: 'justifyRight', v: 'right', t: 'Alinear a la derecha', i: 'align-right' }, { cmd: 'justifyFull', v: 'justify', t: 'Justificar', i: 'align-justify' },
  ];
  private ultimo = '';
  private seleccion: Range | null = null;

  constructor() {
    // Solo se reemplaza el contenido cuando cambia desde afuera (al cargar o recargar), no mientras se escribe.
    effect(() => {
      const v = this.valor() ?? '';
      const el = this.area().nativeElement;
      untracked(() => {
        if (v === this.ultimo) return;
        el.innerHTML = depurarHtml(v);
        this.ultimo = v;
        this.contar();
      });
    });
    const alCambiarSeleccion = () => {
      const sel = document.getSelection();
      if (sel?.rangeCount && this.area().nativeElement.contains(sel.anchorNode)) this.leerEstado();
    };
    document.addEventListener('selectionchange', alCambiarSeleccion);
    inject(DestroyRef).onDestroy(() => document.removeEventListener('selectionchange', alCambiarSeleccion));
  }

  protected alEscribir(): void {
    const html = this.area().nativeElement.innerHTML;
    this.ultimo = html;
    this.contar();
    this.cambio.emit(html);
  }

  private contar(): void {
    const t = this.area().nativeElement.innerText.trim();
    this.palabras.set(t ? t.split(/\s+/).length : 0);
  }

  protected guardarSeleccion(): void {
    const sel = document.getSelection();
    if (sel?.rangeCount && this.area().nativeElement.contains(sel.getRangeAt(0).commonAncestorContainer)) this.seleccion = sel.getRangeAt(0).cloneRange();
  }

  /** Devuelve el foco y la selección al área de texto (los botones y listas de la barra se la quitan). */
  private enfocar(): void {
    const el = this.area().nativeElement;
    el.focus();
    if (this.seleccion) {
      const sel = document.getSelection();
      sel?.removeAllRanges();
      sel?.addRange(this.seleccion);
    }
  }

  protected cmd(comando: string, valor?: string): void {
    if (this.deshabilitado()) return;
    this.enfocar();
    document.execCommand('styleWithCSS', false, comando === 'hiliteColor' || comando === 'foreColor' ? 'true' : 'false');
    document.execCommand('defaultParagraphSeparator', false, 'p');
    document.execCommand(comando, false, valor);
    this.guardarSeleccion();
    this.alEscribir();
    this.leerEstado();
  }

  protected bloque(tag: string): void {
    this.cmd('formatBlock', `<${tag}>`);
  }

  /** Tamaño en puntos: el navegador solo sabe de tamaños 1 a 7; se marca con 7 y se cambia por el tamaño real. */
  protected tamano(pt: string): void {
    if (!pt) return;
    this.enfocar();
    document.execCommand('styleWithCSS', false, 'false');
    document.execCommand('fontSize', false, '7');
    for (const f of Array.from(this.area().nativeElement.querySelectorAll('font[size="7"]'))) {
      const s = document.createElement('span');
      s.style.fontSize = `${pt}pt`;
      s.append(...Array.from(f.childNodes));
      f.replaceWith(s);
    }
    this.alEscribir();
  }

  protected enlace(): void {
    this.guardarSeleccion();
    const url = prompt('Dirección del enlace (https://… o mailto:…)', 'https://');
    if (!url) return;
    if (!/^(https?:\/\/|mailto:)/i.test(url.trim())) { this.aviso.set('El enlace debe empezar con https://, http:// o mailto:.'); return; }
    this.aviso.set('');
    this.cmd('createLink', url.trim());
  }

  protected tabla(): void {
    const f = Math.min(Math.max(this.filas(), 1), 50);
    const c = Math.min(Math.max(this.columnas(), 1), 12);
    const celda = (th: boolean) => (th ? '<th>&nbsp;</th>' : '<td>&nbsp;</td>');
    let html = '<table>';
    for (let i = 0; i < f; i++) html += '<tr>' + Array.from({ length: c }, () => celda(i === 0 && this.conEncabezado())).join('') + '</tr>';
    html += '</table><p><br></p>';
    this.tablaAbierta.set(false);
    this.cmd('insertHTML', html);
  }

  protected saltoPagina(): void {
    this.cmd('insertHTML', '<hr class="salto-pagina"><p><br></p>');
  }

  protected imagenArchivo(entrada: HTMLInputElement): void {
    const f = entrada.files?.[0];
    entrada.value = '';
    if (f) this.insertarImagen(f);
  }

  private insertarImagen(f: File): void {
    if (!/^image\/(png|jpeg|gif)$/.test(f.type)) { this.aviso.set('Use imágenes PNG, JPG o GIF.'); return; }
    if (f.size > MAX_IMAGEN) { this.aviso.set('La imagen supera 2 MB: redúzcala antes de insertarla.'); return; }
    this.aviso.set('');
    const lector = new FileReader();
    lector.onload = () => {
      const src = String(lector.result);
      const img = new Image();
      img.onload = () => {
        // Que no pase del ancho de una página (unos 600 px a 96 ppp).
        const ancho = Math.min(img.naturalWidth, 600);
        this.cmd('insertHTML', `<img src="${src}" width="${ancho}">`);
      };
      img.src = src;
    };
    lector.readAsDataURL(f);
  }

  protected pegar(ev: ClipboardEvent): void {
    const datos = ev.clipboardData;
    if (!datos) return;
    const imagen = Array.from(datos.files ?? []).find((f) => f.type.startsWith('image/'));
    const html = datos.getData('text/html');
    if (html) {
      ev.preventDefault();
      this.cmd('insertHTML', depurarHtml(html.replace(/<!--\[if[\s\S]*?<!\[endif\]-->/gi, '')));
    } else if (imagen) {
      ev.preventDefault();
      this.insertarImagen(imagen);
    }
  }

  protected soltar(ev: DragEvent): void {
    const imagen = Array.from(ev.dataTransfer?.files ?? []).find((f) => f.type.startsWith('image/'));
    if (imagen) { ev.preventDefault(); this.insertarImagen(imagen); }
  }

  protected tecla(ev: KeyboardEvent): void {
    // Tab dentro de una lista: sube o baja de nivel (fuera de listas, Tab sigue moviendo el foco).
    if (ev.key === 'Tab' && (this.estado().vinetas || this.estado().numeros)) {
      ev.preventDefault();
      this.cmd(ev.shiftKey ? 'outdent' : 'indent');
    }
  }

  protected leerEstado(): void {
    const q = (c: string) => { try { return document.queryCommandState(c); } catch { return false; } };
    let bloque = 'p';
    try { bloque = String(document.queryCommandValue('formatBlock') || 'p').toLowerCase().replace(/[<>]/g, ''); } catch { /* sin selección */ }
    const alineacion = q('justifyCenter') ? 'center' : q('justifyRight') ? 'right' : q('justifyFull') ? 'justify' : 'left';
    this.estado.set({
      negrita: q('bold'), cursiva: q('italic'), subrayado: q('underline'), tachado: q('strikeThrough'), vinetas: q('insertUnorderedList'), numeros: q('insertOrderedList'),
      bloque: ['h1', 'h2', 'h3'].includes(bloque) ? bloque : 'p', alineacion,
    });
  }
}
