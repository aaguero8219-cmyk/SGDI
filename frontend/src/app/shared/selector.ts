import {
  ChangeDetectionStrategy, Component, DestroyRef, ElementRef, booleanAttribute, computed, effect, forwardRef, inject, input, output, signal, untracked, viewChild,
} from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { Icono } from './icono';

/** Una opción del selector. `id` es el valor que se guarda (un id, un código o cualquier texto). */
export interface OpcionSel {
  id: string;
  etiqueta: string;
  /** Código visible (DOC-2026-000123, EXP-…): se muestra en monoespaciado y también se busca por él. */
  codigo?: string | null;
  /** Segunda línea: tipo, unidad, estado… */
  detalle?: string | null;
  icono?: string | null;
  /** Se ve pero no se puede elegir (por ejemplo, un expediente cerrado); `motivo` explica por qué. */
  deshabilitada?: boolean;
  motivo?: string | null;
}

/** Origen de las opciones: búsqueda en la API o filtrado local de una lista ya cargada. */
export interface FuenteSel {
  /** Devuelve las opciones que coinciden con el texto (texto vacío = sugerencias o la lista completa). */
  buscar(texto: string): Promise<OpcionSel[]>;
  /** Etiquetas de los valores ya elegidos al abrir un formulario existente. */
  resolver?(ids: string[]): Promise<OpcionSel[]>;
  /** Letras mínimas antes de buscar (0 = muestra sugerencias al enfocar). Por defecto 0. */
  minimo?: number;
  /** Espera antes de buscar, en ms. Por defecto 250 en las remotas y 0 en las locales. */
  espera?: number;
}

/** Quita tildes y mayúsculas para comparar. */
export function normalizar(t: string | null | undefined): string {
  return (t ?? '').normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase().trim();
}

/** Filtra una lista local por todas las palabras escritas (en etiqueta, código y detalle). */
export function filtrarOpciones(lista: readonly OpcionSel[], texto: string, maximo = 200): OpcionSel[] {
  const palabras = normalizar(texto).split(/\s+/).filter(Boolean);
  if (!palabras.length) return lista.slice(0, maximo);
  const r: OpcionSel[] = [];
  for (const o of lista) {
    const h = normalizar(`${o.etiqueta} ${o.codigo ?? ''} ${o.detalle ?? ''}`);
    if (palabras.every((p) => h.includes(p))) { r.push(o); if (r.length >= maximo) break; }
  }
  return r;
}

/** Fuente sobre una lista que ya está en memoria. */
export function fuenteLocal(lista: () => readonly OpcionSel[]): FuenteSel {
  return {
    buscar: async (t) => filtrarOpciones(lista(), t),
    resolver: async (ids) => lista().filter((o) => ids.includes(o.id)),
    espera: 0,
  };
}

let siguienteId = 0;

/**
 * Selector con búsqueda (combobox accesible) para elegir una o varias opciones sin digitar códigos.
 * Funciona con `[ngModel]`/`(ngModelChange)`: el valor es el `id` elegido ('' si no hay) o, con `multiple`, un arreglo de ids.
 *
 * ```html
 * <app-selector name="exp" [fuente]="fuentes.expedientes({ abiertos: true })" [ngModel]="f.expedienteId" (ngModelChange)="campo('expedienteId', $event)" />
 * <app-selector multiple [opciones]="personas()" [ngModel]="ids()" (ngModelChange)="ids.set($event)" />
 * ```
 */
@Component({
  selector: 'app-selector',
  imports: [Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => Selector), multi: true }],
  host: {
    class: 'selector', '[class.multiple]': 'multiple()', '[class.abierto]': 'abierto()', '[class.deshabilitado]': 'deshabilitado()', '(focusout)': 'alSalir($event)',
    '(window:resize)': 'ubicar()',
    // Dentro de un <label>, el navegador reenvía el clic al primer control: se anula para que no active otro botón.
    '(click)': '$event.preventDefault()'
  },
  template: `
    <div #caja class="sel-caja" data-raton [class.invalida]="invalido()" (click)="enfocar()">
      @if (multiple()) {
        @for (o of elegidas(); track o.id) {
          <span class="sel-ficha" [title]="o.detalle ?? ''">
            @if (o.codigo) { <span class="mono">{{ o.codigo }}</span> }
            <span class="sel-ficha-txt">{{ o.etiqueta }}</span>
            @if (!deshabilitado()) {
              <span role="button" class="sel-quitar" (mousedown)="$event.preventDefault()" (click)="quitar(o.id); $event.stopPropagation(); $event.preventDefault()" [attr.aria-label]="'Quitar ' + o.etiqueta"><app-icono nombre="x" [tam]="12" /></span>
            }
          </span>
        }
      } @else if (elegidas()[0]; as o) {
        @if (!abierto()) {
          <span class="sel-valor" data-raton (click)="abrir()">
            @if (o.icono) { <app-icono [nombre]="o.icono" [tam]="15" /> }
            @if (o.codigo) { <span class="mono">{{ o.codigo }}</span> }
            <span class="sel-valor-txt">{{ o.etiqueta }}</span>
          </span>
        }
      }
      <input #entrada class="sel-entrada" type="text" role="combobox" autocomplete="off" spellcheck="false"
        [id]="idEntrada()" [attr.aria-label]="etiqueta() || null" [attr.aria-expanded]="abierto()" [attr.aria-controls]="idLista"
        [attr.aria-activedescendant]="activa() >= 0 ? idLista + '-' + activa() : null" aria-autocomplete="list"
        [attr.aria-invalid]="invalido() || null" [attr.aria-required]="requerido() || null"
        [class.oculta]="!multiple() && !!elegidas()[0] && !abierto()"
        [placeholder]="textoGuia()" [value]="texto()" [disabled]="deshabilitado()"
        (input)="escribir($any($event.target).value)" (focus)="abrir()" (keydown)="tecla($event)" />
      @if (!deshabilitado()) {
        @if (hayValor() && limpiable()) {
          <button type="button" class="sel-icono" (click)="limpiar(); $event.stopPropagation()" aria-label="Quitar la selección"><app-icono nombre="x" [tam]="15" /></button>
        }
        <button type="button" class="sel-icono" tabindex="-1" (click)="alternar(); $event.stopPropagation()" aria-hidden="true">
          <app-icono [nombre]="abierto() ? 'chevron-up' : 'chevron-down'" [tam]="16" /></button>
      }
    </div>
    @if (abierto()) {
      <div class="sel-panel" [class.arriba]="posicion().arriba" [style.left.px]="posicion().izquierda" [style.width.px]="posicion().ancho"
        [style.top.px]="posicion().arriba ? null : posicion().y" [style.bottom.px]="posicion().arriba ? posicion().y : null" [style.--sel-alto.px]="posicion().alto">
        @if (multiple() && hayValor()) {
          <div class="sel-barra"><span>{{ valores().length }} elegido{{ valores().length === 1 ? '' : 's' }}</span>
            <span class="fila-btn">
              @if (!sinTodos() && resultados().length > 1) { <button type="button" class="btn fantasma chico" (mousedown)="$event.preventDefault()" (click)="todos()">Agregar los {{ resultados().length }} resultados</button> }
              <button type="button" class="btn fantasma chico" (mousedown)="$event.preventDefault()" (click)="limpiar()">Quitar todos</button></span></div>
        } @else if (multiple() && !sinTodos() && resultados().length > 1) {
          <div class="sel-barra"><span>Puede elegir varios</span>
            <button type="button" class="btn fantasma chico" (mousedown)="$event.preventDefault()" (click)="todos()">Elegir los {{ resultados().length }} resultados</button></div>
        }
        <ul class="sel-lista" role="listbox" [id]="idLista" [attr.aria-multiselectable]="multiple() || null" [attr.aria-label]="etiqueta() || 'Opciones'">
          @for (o of resultados(); track o.id; let i = $index) {
            <li role="option" [id]="idLista + '-' + i" [attr.aria-selected]="elegido(o.id)" [attr.aria-disabled]="o.deshabilitada || null"
              [class.activa]="i === activa()" [class.elegida]="elegido(o.id)" [class.inactiva]="o.deshabilitada"
              (mousedown)="$event.preventDefault()" (click)="elegir(o)" (mousemove)="activa.set(i)">
              <span class="sel-marca">@if (multiple()) { <span class="sel-casilla">@if (elegido(o.id)) { <app-icono nombre="check" [tam]="12" /> }</span> }
                @else if (o.icono) { <app-icono [nombre]="o.icono" [tam]="16" /> }</span>
              <span class="sel-txt">
                <span class="sel-linea">@if (o.codigo) { <span class="mono">{{ o.codigo }}</span> }<b>{{ o.etiqueta }}</b></span>
                @if (o.detalle || (o.deshabilitada && o.motivo)) { <small>{{ o.deshabilitada && o.motivo ? o.motivo : o.detalle }}</small> }
              </span>
              @if (!multiple() && elegido(o.id)) { <app-icono nombre="check" [tam]="16" /> }
            </li>
          }
        </ul>
        @if (cargando()) { <p class="sel-estado">Buscando…</p> }
        @else if (faltanLetras()) { <p class="sel-estado">Escriba al menos {{ minimo() }} letras para buscar.</p> }
        @else if (!resultados().length) { <p class="sel-estado">{{ texto() ? 'Nada coincide con «' + texto() + '».' : vacio() }}</p> }
        @else if (resultados().length >= tope()) { <p class="sel-estado">Se muestran los primeros {{ resultados().length }}; escriba más para afinar.</p> }
      </div>
    }
    <span class="sr" aria-live="polite">{{ anuncio() }}</span>
  `,
})
export class Selector implements ControlValueAccessor {
  /** Búsqueda remota o local. Si no se da, se usan `opciones`. */
  readonly fuente = input<FuenteSel | null>(null);
  /** Lista fija (catálogos, unidades, personas ya cargadas): se filtra en el navegador. */
  readonly opciones = input<readonly OpcionSel[] | null>(null);
  readonly multiple = input(false, { transform: booleanAttribute });
  /** Con `multiple`, oculta los botones para agregar todos los resultados de una vez (listas con tope, como remitentes). */
  readonly sinTodos = input(false, { transform: booleanAttribute });
  readonly placeholder = input('');
  /** Nombre accesible cuando no hay un <label> alrededor. */
  readonly etiqueta = input('');
  readonly invalido = input(false, { transform: booleanAttribute });
  readonly requerido = input(false, { transform: booleanAttribute });
  /** Permite dejarlo vacío con la «x» (por defecto sí). */
  readonly limpiable = input(true, { transform: booleanAttribute });
  readonly vacio = input('No hay opciones.');
  /** id del <input> interno, para enlazar un <label for>. */
  readonly idEntrada = input<string | null>(null);
  readonly deshabilitar = input(false, { alias: 'disabled', transform: booleanAttribute });
  /** Emite las opciones elegidas completas (para quien necesita la etiqueta y no solo el id). */
  readonly elegidasCambio = output<OpcionSel[]>();

  protected readonly idLista = `sel-${++siguienteId}`;
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly entrada = viewChild.required<ElementRef<HTMLInputElement>>('entrada');
  private readonly caja = viewChild.required<ElementRef<HTMLDivElement>>('caja');
  /** El panel va en posición fija para que no lo recorte un diálogo ni un contenedor con desplazamiento. */
  protected readonly posicion = signal({ izquierda: 0, ancho: 0, y: 0, alto: 300, arriba: false });

  protected readonly abierto = signal(false);
  protected readonly texto = signal('');
  protected readonly resultados = signal<OpcionSel[]>([]);
  protected readonly cargando = signal(false);
  protected readonly activa = signal(-1);
  protected readonly anuncio = signal('');
  protected readonly valores = signal<string[]>([]);
  /** Opciones conocidas por id: para mostrar etiquetas de lo elegido. */
  private readonly conocidas = signal<ReadonlyMap<string, OpcionSel>>(new Map());
  private readonly bloqueadoForm = signal(false);
  protected readonly deshabilitado = computed(() => this.deshabilitar() || this.bloqueadoForm());

  private readonly origen = computed<FuenteSel>(() => this.fuente() ?? fuenteLocal(() => this.opciones() ?? []));
  protected readonly minimo = computed(() => this.origen().minimo ?? 0);
  protected readonly faltanLetras = computed(() => this.texto().trim().length < this.minimo());
  protected readonly tope = computed(() => (this.fuente() ? 20 : 200));
  protected readonly hayValor = computed(() => this.valores().length > 0);
  protected readonly elegidas = computed(() => this.valores().map((id) => this.conocidas().get(id) ?? { id, etiqueta: id }));
  protected readonly textoGuia = computed(() => {
    if (this.multiple() && this.hayValor()) return 'Agregar otro…';
    return this.placeholder() || (this.minimo() > 0 ? 'Escriba para buscar…' : 'Buscar o elegir…');
  });

  private cambio: (v: unknown) => void = () => {};
  private tocado: () => void = () => {};
  private temporizador: ReturnType<typeof setTimeout> | undefined;
  private consulta = 0;

  constructor() {
    // Si se desplaza cualquier contenedor (la página, un diálogo), el panel sigue al campo.
    const alDesplazar = () => this.ubicar();
    document.addEventListener('scroll', alDesplazar, { capture: true, passive: true });
    inject(DestroyRef).onDestroy(() => document.removeEventListener('scroll', alDesplazar, { capture: true }));
    // Con lista fija, las etiquetas salen de la lista; se actualizan si la lista llega después del valor.
    effect(() => {
      const ops = this.opciones();
      if (ops?.length) untracked(() => this.recordar(ops));
    });
    // Si cambia la fuente (p. ej. otro filtro en el mismo diálogo), no se muestran resultados de la anterior.
    let primera = true;
    effect(() => {
      this.origen();
      if (primera) { primera = false; return; }
      untracked(() => { this.resultados.set([]); if (this.abierto()) this.buscarYa(); });
    });
  }

  // ── ControlValueAccessor ──
  writeValue(v: unknown): void {
    const ids = Array.isArray(v) ? v.filter((x) => x !== null && x !== undefined && x !== '').map(String) : v === null || v === undefined || v === '' ? [] : [String(v)];
    this.valores.set(ids);
    void this.resolverFaltantes(ids);
  }
  registerOnChange(fn: (v: unknown) => void): void { this.cambio = fn; }
  registerOnTouched(fn: () => void): void { this.tocado = fn; }
  setDisabledState(d: boolean): void { this.bloqueadoForm.set(d); }

  // ── Interacción ──
  protected enfocar(): void { if (!this.deshabilitado()) this.entrada().nativeElement.focus(); }

  protected abrir(): void {
    if (this.deshabilitado() || this.abierto()) return;
    this.ubicar(true);
    this.abierto.set(true);
    this.buscarYa();
  }

  /** Calcula dónde mostrar el panel: debajo del campo o, si abajo no cabe, encima. */
  protected ubicar(forzar = false): void {
    if (!forzar && !this.abierto()) return;
    const r = this.caja().nativeElement.getBoundingClientRect();
    const vw = window.innerWidth, vh = window.innerHeight, margen = 8;
    const ancho = Math.min(Math.max(r.width, 320), vw - 2 * margen);
    const izquierda = Math.min(Math.max(margen, r.left), vw - ancho - margen);
    const abajo = vh - r.bottom - margen, encima = r.top - margen;
    const arriba = abajo < 240 && encima > abajo;
    const alto = Math.max(140, Math.min(380, (arriba ? encima : abajo) - 6));
    this.posicion.set({ izquierda, ancho, y: arriba ? vh - r.top + 4 : r.bottom + 4, alto, arriba });
  }

  protected alternar(): void {
    if (this.abierto()) this.cerrar(); else this.enfocar();
  }

  protected cerrar(): void {
    this.abierto.set(false);
    this.texto.set('');
    this.activa.set(-1);
    clearTimeout(this.temporizador);
  }

  protected alSalir(e: FocusEvent): void {
    const destino = e.relatedTarget as Node | null;
    if (destino && this.host.nativeElement.contains(destino)) return;
    this.cerrar();
    this.tocado();
  }

  protected escribir(t: string): void {
    this.texto.set(t);
    this.abierto.set(true);
    clearTimeout(this.temporizador);
    const espera = this.origen().espera ?? (this.fuente() ? 250 : 0);
    if (espera) this.temporizador = setTimeout(() => this.buscarYa(), espera); else this.buscarYa();
  }

  protected tecla(e: KeyboardEvent): void {
    const n = this.resultados().length;
    switch (e.key) {
      case 'ArrowDown':
        e.preventDefault();
        if (!this.abierto()) { this.abrir(); return; }
        this.activa.set(n ? (this.activa() + 1) % n : -1); this.verActiva(); break;
      case 'ArrowUp':
        e.preventDefault();
        if (!this.abierto()) { this.abrir(); return; }
        this.activa.set(n ? (this.activa() - 1 + n) % n : -1); this.verActiva(); break;
      case 'Home': if (this.abierto() && n) { e.preventDefault(); this.activa.set(0); this.verActiva(); } break;
      case 'End': if (this.abierto() && n) { e.preventDefault(); this.activa.set(n - 1); this.verActiva(); } break;
      case 'Enter':
        if (this.abierto()) {
          e.preventDefault();
          const o = this.resultados()[this.activa() >= 0 ? this.activa() : 0];
          if (o && (this.activa() >= 0 || n === 1 || this.texto())) this.elegir(o);
        }
        break;
      case 'Escape':
        if (this.abierto()) { e.preventDefault(); e.stopPropagation(); this.cerrar(); }
        break;
      case 'Backspace':
        if (this.multiple() && !this.texto() && this.hayValor()) this.quitar(this.valores()[this.valores().length - 1]);
        break;
      case 'Tab': this.cerrar(); break;
    }
  }

  protected elegido(id: string): boolean { return this.valores().includes(id); }

  protected elegir(o: OpcionSel): void {
    if (o.deshabilitada) { this.anuncio.set(o.motivo ?? 'Esta opción no se puede elegir.'); return; }
    this.recordar([o]);
    if (this.multiple()) {
      const ya = this.elegido(o.id);
      this.emitir(ya ? this.valores().filter((x) => x !== o.id) : [...this.valores(), o.id]);
      this.anuncio.set(`${o.etiqueta} ${ya ? 'quitado' : 'agregado'}. ${this.valores().length} elegidos.`);
      if (this.texto()) { this.texto.set(''); this.buscarYa(); }
      this.entrada().nativeElement.focus();
    } else {
      this.emitir([o.id]);
      this.anuncio.set(`${o.etiqueta} elegido.`);
      this.cerrar();
    }
  }

  protected todos(): void {
    const nuevos = this.resultados().filter((o) => !o.deshabilitada && !this.elegido(o.id));
    this.recordar(nuevos);
    this.emitir([...this.valores(), ...nuevos.map((o) => o.id)]);
    this.anuncio.set(`${nuevos.length} agregados.`);
  }

  protected quitar(id: string): void {
    this.emitir(this.valores().filter((x) => x !== id));
    this.anuncio.set('Quitado.');
  }

  protected limpiar(): void {
    this.emitir([]);
    this.texto.set('');
    this.anuncio.set('Selección vacía.');
    if (this.abierto()) this.buscarYa();
  }

  // ── Interno ──
  private emitir(ids: string[]): void {
    this.valores.set(ids);
    this.cambio(this.multiple() ? ids : (ids[0] ?? ''));
    this.elegidasCambio.emit(this.elegidas());
  }

  private recordar(ops: readonly OpcionSel[]): void {
    if (!ops.length) return;
    const m = new Map(this.conocidas());
    for (const o of ops) m.set(o.id, o);
    this.conocidas.set(m);
  }

  private async resolverFaltantes(ids: string[]): Promise<void> {
    const faltan = ids.filter((id) => !this.conocidas().has(id));
    const r = this.origen().resolver;
    if (!faltan.length || !r) return;
    try { this.recordar(await r(faltan)); } catch { /* se muestra el valor tal cual */ }
  }

  private async buscarYa(): Promise<void> {
    const t = this.texto();
    const n = ++this.consulta;
    if (t.trim().length < this.minimo()) { this.resultados.set([]); this.cargando.set(false); return; }
    this.cargando.set(true);
    try {
      const r = await this.origen().buscar(t.trim());
      if (n !== this.consulta) return;
      this.recordar(r);
      this.resultados.set(r);
      this.activa.set(t && r.length ? 0 : -1);
      this.anuncio.set(r.length ? `${r.length} resultado${r.length === 1 ? '' : 's'}.` : 'Sin resultados.');
    } catch {
      if (n === this.consulta) { this.resultados.set([]); this.anuncio.set('No se pudo buscar.'); }
    } finally {
      if (n === this.consulta) this.cargando.set(false);
    }
  }

  private verActiva(): void {
    queueMicrotask(() => this.host.nativeElement.querySelector(`#${this.idLista}-${this.activa()}`)?.scrollIntoView({ block: 'nearest' }));
  }
}
