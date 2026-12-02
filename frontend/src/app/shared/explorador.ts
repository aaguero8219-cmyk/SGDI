import { HttpClient, HttpParams } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, model, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { Icono } from './icono';

export type Agrupacion = 'area' | 'proceso' | 'serie';
interface NodoGrupo { clave: string; codigo: string; nombre: string; padre: string | null; propios: number; total: number; activo: boolean; }
interface VistaAgrupada { por: Agrupacion; nodos: NodoGrupo[]; sinAsignar: number; total: number; }
/** Grupo elegido: un nodo (clave), «sin asignar» o null (todos). */
export interface SeleccionGrupo { clave: string | null; sin: boolean; nombre: string; }

const TITULO: Record<Agrupacion, string> = { area: 'Área productora', proceso: 'Proceso productor', serie: 'Serie documental' };
const ICONO: Record<Agrupacion, string> = { area: 'building-2', proceso: 'workflow', serie: 'network' };

/**
 * Explorador del archivo: árbol con conteos agrupado por área productora, proceso productor (las dos estructuras de
 * clasificación) o serie del cuadro. Cada grupo cuenta lo suyo y lo de abajo; al elegirlo, la lista muestra ese grupo.
 * Se maneja con teclado (botones nativos) y se adapta: en móvil el árbol se pliega.
 */
@Component({
  selector: 'app-explorador',
  imports: [FormsModule, Icono, NgTemplateOutlet],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    :host { display: block; }
    .por { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 4px; padding: 4px; border-radius: var(--r-md); background: var(--sup-2); margin-bottom: .7rem; }
    .por button { display: grid; justify-items: center; gap: 2px; padding: .45rem .3rem; border: 0; border-radius: 9px; background: transparent; color: var(--texto-suave);
      font: inherit; font-size: .72rem; font-weight: 600; cursor: pointer; }
    .por button[aria-pressed="true"] { background: var(--blanco); color: var(--azul); box-shadow: 0 1px 3px rgba(29,41,88,.12); }
    .buscar-arbol { position: relative; margin-bottom: .5rem; }
    .buscar-arbol input { width: 100%; box-sizing: border-box; padding-left: 2.1rem; min-height: 36px; font-size: .84rem; }
    .buscar-arbol app-icono { position: absolute; left: 10px; top: 50%; transform: translateY(-50%); color: var(--icono); display: flex; }
    ul { list-style: none; margin: 0; padding: 0; }
    ul ul { padding-left: 14px; margin-left: 9px; border-left: 1px dashed var(--borde); }
    .fila { display: flex; align-items: center; gap: 2px; }
    .alt { flex: none; width: 24px; height: 28px; display: grid; place-items: center; border: 0; background: none; color: var(--icono); cursor: pointer; border-radius: 6px; padding: 0; }
    .alt:hover { background: var(--sup-2); }
    .hueco { flex: none; width: 24px; }
    .nodo { flex: 1; min-width: 0; display: flex; align-items: center; gap: 8px; padding: .38rem .5rem; border: 0; border-radius: 8px; background: none; color: var(--texto);
      font: inherit; font-size: .84rem; text-align: left; cursor: pointer; }
    .nodo:hover { background: var(--sup-2); }
    .nodo[aria-current="true"] { background: var(--realce); color: var(--azul); font-weight: 600; box-shadow: inset 3px 0 0 var(--azul); }
    .nodo .nom { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .nodo .cod { font-family: var(--mono); font-size: .68rem; color: var(--texto-tenue); flex: none; }
    .n { flex: none; min-width: 1.6rem; text-align: center; font-size: .7rem; font-weight: 700; padding: .05rem .45rem; border-radius: 99px; background: var(--sup-2); color: var(--texto-suave); }
    .nodo[aria-current="true"] .n { background: var(--azul); color: #fff; }
    .inactivo .nom { color: var(--texto-tenue); text-decoration: line-through; text-decoration-color: var(--borde); }
    .todos { font-weight: 600; }
    .cargando { opacity: .55; }
    details > summary { display: none; }
    @media (max-width: 1000px) {
      details > summary { display: flex; align-items: center; justify-content: space-between; gap: 8px; list-style: none; cursor: pointer; padding: .2rem 0 .6rem; color: var(--texto); font-weight: 600; margin: 0; }
      details > summary::-webkit-details-marker { display: none; }
      .arbol-cuerpo { max-height: 50vh; overflow: auto; }
    }
  `,
  template: `
    <div class="por" role="group" aria-label="Agrupar por">
      @for (a of agrupaciones; track a) {
        <button type="button" [attr.aria-pressed]="por() === a" (click)="cambiarPor(a)"><app-icono [nombre]="icono(a)" [tam]="16" />{{ titulo(a) }}</button>
      }
    </div>
    <details [open]="abierto()" (toggle)="abierto.set($any($event.target).open)">
      <summary><span>{{ seleccion()?.nombre ?? 'Todos' }}</span><span class="pastilla">{{ abierto() ? 'Ocultar grupos' : 'Elegir grupo' }}<app-icono [nombre]="abierto() ? 'chevron-up' : 'chevron-down'" [tam]="13" /></span></summary>
      <div class="arbol-cuerpo">
        @if ((vista()?.nodos?.length ?? 0) > 8) {
          <label class="buscar-arbol"><span class="sr">Buscar grupo</span><app-icono nombre="search" [tam]="15" />
            <input type="search" [placeholder]="'Buscar ' + titulo(por()).toLowerCase()" [ngModel]="filtro()" (ngModelChange)="filtro.set($event)" /></label>
        }
        <ul [class.cargando]="cargando()" [attr.aria-busy]="cargando()" [attr.aria-label]="'Grupos por ' + titulo(por()).toLowerCase()">
          <li><div class="fila"><span class="hueco"></span>
            <button type="button" class="nodo todos" [attr.aria-current]="!seleccion()" (click)="elegir(null)">
              <app-icono nombre="layout-dashboard" [tam]="15" /><span class="nom">Todos</span><span class="n">{{ vista()?.total ?? 0 }}</span></button></div></li>
          @for (n of raices(); track n.clave) { <ng-container *ngTemplateOutlet="nodoTpl; context: { $implicit: n }" /> }
          @if (vista()?.sinAsignar) {
            <li><div class="fila"><span class="hueco"></span>
              <button type="button" class="nodo" [attr.aria-current]="seleccion()?.sin === true" (click)="elegirSin()">
                <app-icono nombre="circle-alert" [tam]="15" /><span class="nom">Sin {{ titulo(por()).toLowerCase() }}</span><span class="n">{{ vista()!.sinAsignar }}</span></button></div></li>
          }
        </ul>
        @if (!cargando() && vista() && !vista()!.nodos.length && !vista()!.sinAsignar) { <p class="pequeno tenue" style="padding:.5rem">No hay resultados con los filtros actuales.</p> }
      </div>
    </details>

    <ng-template #nodoTpl let-n>
      <li>
        <div class="fila" [class.inactivo]="!n.activo">
          @if (hijos(n.clave).length) {
            <button type="button" class="alt" (click)="alternar(n.clave)" [attr.aria-expanded]="expandido(n.clave)" [attr.aria-label]="(expandido(n.clave) ? 'Contraer ' : 'Expandir ') + n.nombre">
              <app-icono [nombre]="expandido(n.clave) ? 'chevron-down' : 'chevron-right'" [tam]="14" /></button>
          } @else { <span class="hueco"></span> }
          <button type="button" class="nodo" [attr.aria-current]="seleccion()?.clave === n.clave" (click)="elegir(n)" [title]="n.codigo + ' · ' + n.nombre">
            <span class="nom">{{ n.nombre }}</span><span class="cod">{{ n.codigo }}</span><span class="n" [attr.aria-label]="n.total + ' elementos'">{{ n.total }}</span></button>
        </div>
        @if (hijos(n.clave).length && expandido(n.clave)) {
          <ul>@for (h of hijos(n.clave); track h.clave) { <ng-container *ngTemplateOutlet="nodoTpl; context: { $implicit: h }" /> }</ul>
        }
      </li>
    </ng-template>
  `,
})
export class Explorador {
  private readonly http = inject(HttpClient);
  /** Endpoint de grupos (/api/expedientes/grupos o /api/documentos/grupos). */
  readonly url = input.required<string>();
  /** Filtros activos de la lista (el árbol cuenta con ellos). */
  readonly filtros = input<HttpParams>(new HttpParams());
  readonly por = model<Agrupacion>('area');
  readonly seleccion = model<SeleccionGrupo | null>(null);

  protected readonly agrupaciones: Agrupacion[] = ['area', 'proceso', 'serie'];
  protected readonly vista = signal<VistaAgrupada | null>(null);
  protected readonly cargando = signal(false);
  protected readonly filtro = signal('');
  protected readonly abierto = signal(typeof matchMedia === 'undefined' || !matchMedia('(max-width: 1000px)').matches);
  private readonly abiertos = signal(new Set<string>());
  private pedido = 0;

  protected titulo = (a: Agrupacion) => TITULO[a];
  protected icono = (a: Agrupacion) => ICONO[a];

  /** Nodos visibles: con búsqueda, los que coinciden y sus ancestros. */
  private readonly visibles = computed(() => {
    const nodos = this.vista()?.nodos ?? [];
    const t = this.filtro().trim().toLowerCase();
    if (!t) return nodos;
    const porClave = new Map(nodos.map((n) => [n.clave, n]));
    const incluir = new Set<string>();
    for (const n of nodos) {
      if (n.nombre.toLowerCase().includes(t) || n.codigo.toLowerCase().includes(t))
        for (let x: NodoGrupo | undefined = n; x; x = x.padre ? porClave.get(x.padre) : undefined) incluir.add(x.clave);
    }
    return nodos.filter((n) => incluir.has(n.clave));
  });
  protected readonly raices = computed(() => this.visibles().filter((n) => !n.padre));
  private readonly porPadre = computed(() => {
    const m = new Map<string, NodoGrupo[]>();
    for (const n of this.visibles()) if (n.padre) m.set(n.padre, [...(m.get(n.padre) ?? []), n]);
    return m;
  });

  constructor() {
    effect(() => {
      const url = this.url(), por = this.por(), filtros = this.filtros();
      void this.cargar(url, por, filtros);
    });
  }

  private async cargar(url: string, por: Agrupacion, filtros: HttpParams): Promise<void> {
    const n = ++this.pedido;
    this.cargando.set(true);
    try {
      const v = await firstValueFrom(this.http.get<VistaAgrupada>(url, { params: filtros.set('por', por) }));
      if (n !== this.pedido) return;
      this.vista.set(v);
      // Abre el primer nivel (y la rama de lo elegido) para que se vea la estructura.
      const abiertos = new Set(this.abiertos());
      for (const r of v.nodos.filter((x) => !x.padre)) abiertos.add(r.clave);
      const sel = this.seleccion()?.clave;
      const porClave = new Map(v.nodos.map((x) => [x.clave, x]));
      for (let x = sel ? porClave.get(sel) : undefined; x?.padre; x = porClave.get(x.padre)) abiertos.add(x.padre);
      this.abiertos.set(abiertos);
    } finally {
      if (n === this.pedido) this.cargando.set(false);
    }
  }

  protected hijos(clave: string): NodoGrupo[] {
    return this.porPadre().get(clave) ?? [];
  }
  protected expandido(clave: string): boolean {
    return this.filtro().trim().length > 0 || this.abiertos().has(clave);
  }
  protected alternar(clave: string): void {
    this.abiertos.update((s) => { const c = new Set(s); if (c.has(clave)) c.delete(clave); else c.add(clave); return c; });
  }
  protected cambiarPor(a: Agrupacion): void {
    if (a === this.por()) return;
    this.seleccion.set(null);
    this.filtro.set('');
    this.abiertos.set(new Set());
    this.por.set(a);
  }
  protected elegir(n: NodoGrupo | null): void {
    this.seleccion.set(n ? { clave: n.clave, sin: false, nombre: `${n.codigo} · ${n.nombre}` } : null);
    if (matchMedia('(max-width: 1000px)').matches) this.abierto.set(false);
  }
  protected elegirSin(): void {
    this.seleccion.set({ clave: null, sin: true, nombre: `Sin ${TITULO[this.por()].toLowerCase()}` });
    if (matchMedia('(max-width: 1000px)').matches) this.abierto.set(false);
  }
}
