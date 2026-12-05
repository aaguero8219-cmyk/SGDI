import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { OpcionSerie, SeriesService } from '@core/archivo';
import { CatalogosService } from '@core/documentos';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { ElementoCatalogo } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { EtiquetasService } from '@core/etiquetas.service';
import { Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Selector } from '@shared/selector';
import { opcionDe } from '@core/fuentes';

type TipoPaso = 'Revisar' | 'Aprobar' | 'VistoBueno';
type Asignacion = 'Usuario' | 'Rol' | 'Unidad' | 'ResponsableExpediente' | 'Iniciador';
interface Paso { id: string; nombre: string; tipo: TipoPaso; asignacion: Asignacion; valor: string | null; plazoDias: number; alRechazar: string; }
interface Flujo { id?: string; codigo: string; nombre: string; descripcion: string | null; activo: boolean; tipoDocumental: string | null; serie: string | null; version?: number; pasos: Paso[]; }
interface Opciones { usuarios: { id: string; nombre: string; cargo: string | null }[]; roles: { id: string; nombre: string }[]; unidades: { id: string; nombre: string }[]; }

const TIPOS: Record<TipoPaso, { nombre: string; icono: string; clase: string }> = {
  Revisar: { nombre: 'Revisar', icono: 'eye', clase: 'info' },
  Aprobar: { nombre: 'Aprobar', icono: 'badge-check', clase: 'ok' },
  VistoBueno: { nombre: 'Visto bueno', icono: 'check', clase: '' },
};
const ASIGNACIONES: Record<Asignacion, string> = {
  Usuario: 'Una persona', Rol: 'Cualquiera con un rol', Unidad: 'Cualquiera de una unidad', ResponsableExpediente: 'Responsable del expediente', Iniciador: 'Quien inicia el flujo',
};
const ANCHO = 184, SEP = 52, ALTO = 112, ARRIBA = 70;

/**
 * Diseñador visual de flujos de trabajo: los pasos son tarjetas en orden, unidas por flechas; las flechas punteadas de
 * abajo muestran adónde vuelve el documento si se rechaza. Se agregan, mueven y quitan pasos con botones (accesible por
 * teclado) y cada uno se configura en el panel de propiedades.
 */
@Component({
  selector: 'app-flujos',
  imports: [FormsModule, Icono, Vacio, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .disenador { display: grid; grid-template-columns: minmax(220px, 280px) minmax(0, 1fr); gap: 16px; align-items: start; }
    /* La lista de flujos pasa arriba antes de que el diagrama se quede sin ancho. */
    @media (max-width: 1360px) { .disenador { grid-template-columns: minmax(0, 1fr); } .lista-flujos { grid-template-columns: repeat(auto-fill, minmax(220px, 1fr)); } }
    .lista-flujos { list-style: none; margin: 0; padding: 0; display: grid; gap: 4px; }
    .lista-flujos button { width: 100%; text-align: left; border: 1px solid transparent; background: none; border-radius: 10px; padding: .55rem .7rem; font: inherit; cursor: pointer; color: var(--texto); }
    .lista-flujos button:hover { background: var(--sup-2); }
    .lista-flujos button[aria-current="true"] { background: var(--realce); border-color: color-mix(in srgb, var(--azul) 30%, transparent); }
    .lienzo-flujo { min-height: 260px; }
    .lienzo-flujo .capa { position: relative; }
    .lienzo-flujo svg { position: absolute; inset: 0; pointer-events: none; overflow: visible; }
    .nodo-f { position: absolute; width: ${ANCHO}px; height: ${ALTO}px; box-sizing: border-box; border-radius: 14px; background: var(--blanco); border: 1.5px solid var(--borde);
      box-shadow: 0 2px 8px rgba(29,41,88,.08); padding: .6rem .7rem; display: grid; gap: 3px; align-content: start; cursor: pointer; text-align: left; font: inherit; color: var(--texto); }
    .nodo-f:hover { border-color: var(--azul); }
    .nodo-f[aria-pressed="true"] { border-color: var(--azul); box-shadow: 0 0 0 3px color-mix(in srgb, var(--azul) 22%, transparent); }
    .nodo-f .num { font-size: .68rem; font-weight: 700; color: var(--texto-tenue); text-transform: uppercase; letter-spacing: .06em; }
    .nodo-f b { font-size: .9rem; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .nodo-f small { color: var(--texto-suave); font-size: .74rem; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .borne { position: absolute; width: 74px; height: 42px; border-radius: 99px; display: grid; place-items: center; font-size: .76rem; font-weight: 700; }
    .borne.inicio { background: var(--azul); color: #fff; }
    .borne.fin { background: #2e9e5b; color: #fff; }
    .borne.rechazo { background: #b42318; color: #fff; }
    .agregar { position: absolute; width: 28px; height: 28px; border-radius: 50%; border: 1.5px dashed var(--azul); background: var(--blanco); color: var(--azul);
      display: grid; place-items: center; cursor: pointer; padding: 0; }
    .agregar:hover { background: var(--realce); }
    .props { border-top: 1px solid var(--borde-suave); margin-top: 1rem; padding-top: 1rem; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Administración</div><h1>Flujos de trabajo</h1>
        <p>Diseñe los recorridos de revisión, aprobación y visto bueno. Cada paso crea una tarea con aviso; si se rechaza, el documento termina o vuelve al paso que indique.</p></div>
      <button class="btn" type="button" (click)="nuevo()"><app-icono nombre="plus" [tam]="16" />Nuevo flujo</button>
    </div>
    <div class="disenador">
      <section class="tarjeta">
        <ul class="lista-flujos" aria-label="Flujos">
          @for (f of flujos(); track f.id) {
            <li><button type="button" [attr.aria-current]="actual()?.id === f.id" (click)="abrir(f)">
              <b>{{ f.nombre }}</b>@if (!f.activo) { <span class="pastilla">Inactivo</span> }<br />
              <small class="tenue"><span class="mono">{{ f.codigo }}</span> · {{ f.pasos.length }} paso(s) · versión {{ f.version }}</small></button></li>
          } @empty { <li><app-vacio icono="workflow" titulo="Aún no hay flujos" texto="Cree el primero con «Nuevo flujo»." /></li> }
        </ul>
      </section>

      <section class="tarjeta">
        @if (actual(); as f) {
          <div class="rejilla-campos">
            <label class="campo"><span>Nombre</span><input maxlength="200" [ngModel]="f.nombre" (ngModelChange)="poner('nombre', $event)" /></label>
            <label class="campo"><span>Código</span><input class="mono" maxlength="40" [ngModel]="f.codigo" (ngModelChange)="poner('codigo', $event)" /></label>
            <label class="campo"><span>Aplica al tipo documental</span>
              <select [ngModel]="f.tipoDocumental ?? ''" (ngModelChange)="poner('tipoDocumental', $event || null)"><option value="">Todos</option>
                @for (t of tipos(); track t.codigo) { <option [value]="t.codigo">{{ t.nombre }}</option> }</select></label>
            <label class="campo"><span>Aplica a la serie</span>
              <app-selector etiqueta="Aplica a la serie" [opciones]="optSeries()" placeholder="Todas" [ngModel]="f.serie ?? ''" (ngModelChange)="poner('serie', $event || null)" /></label>
            <label class="campo" style="grid-column:1/-1"><span>Descripción</span><input maxlength="1000" [ngModel]="f.descripcion ?? ''" (ngModelChange)="poner('descripcion', $event || null)" /></label>
          </div>
          <label class="interruptor" style="margin:.4rem 0 1rem"><input type="checkbox" [ngModel]="f.activo" (ngModelChange)="poner('activo', $event)" /><span>Activo (se ofrece al iniciar flujos)</span></label>

          <div class="lienzo-flujo" role="group" aria-label="Diagrama del flujo">
            <div class="capa" [style.width.px]="anchoLienzo()" [style.height.px]="altoLienzo()">
              <svg [attr.width]="anchoLienzo()" [attr.height]="altoLienzo()" aria-hidden="true">
                <defs>
                  <marker id="punta" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse"><path d="M0,0 L10,5 L0,10 z" fill="var(--azul)" /></marker>
                  <marker id="punta-r" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse"><path d="M0,0 L10,5 L0,10 z" fill="#b42318" /></marker>
                </defs>
                @for (l of lineas(); track $index) { <path [attr.d]="l.d" fill="none" [attr.stroke]="l.rechazo ? '#b42318' : 'var(--azul)'" stroke-width="2" [attr.stroke-dasharray]="l.rechazo ? '5 5' : null" [attr.marker-end]="l.rechazo ? 'url(#punta-r)' : 'url(#punta)'" /> }
              </svg>
              <span class="borne inicio" [style.left.px]="0" [style.top.px]="ARRIBA + ALTO / 2 - 21">Inicio</span>
              @for (p of f.pasos; track p.id; let i = $index) {
                <button type="button" class="nodo-f" [style.left.px]="x(i)" [style.top.px]="ARRIBA" [attr.aria-pressed]="sel() === i" (click)="sel.set(i)"
                  [attr.aria-label]="'Paso ' + (i + 1) + ': ' + p.nombre">
                  <span class="num"><app-icono [nombre]="tipo(p.tipo).icono" [tam]="12" /> Paso {{ i + 1 }} · {{ tipo(p.tipo).nombre }}</span>
                  <b>{{ p.nombre || 'Sin nombre' }}</b>
                  <small>{{ asignado(p) }}</small>
                  <small>{{ p.plazoDias ? p.plazoDias + ' día(s)' : 'Sin plazo' }} · si rechaza: {{ destino(p) }}</small>
                </button>
                <button type="button" class="agregar" [style.left.px]="x(i) + ANCHO + SEP / 2 - 14" [style.top.px]="ARRIBA - 34" (click)="agregar(i + 1)"
                  [attr.aria-label]="'Agregar un paso después del paso ' + (i + 1)"><app-icono nombre="plus" [tam]="14" /></button>
              }
              <span class="borne fin" [style.left.px]="x(f.pasos.length)" [style.top.px]="ARRIBA + ALTO / 2 - 21">Aprobado</span>
              <span class="borne rechazo" [style.left.px]="x(f.pasos.length)" [style.top.px]="ARRIBA + ALTO + 60">Rechazado</span>
            </div>
          </div>
          @if (!f.pasos.length) { <button class="btn sec" type="button" (click)="agregar(0)" style="margin-top:.6rem"><app-icono nombre="plus" [tam]="16" />Agregar el primer paso</button> }

          @if (pasoSel(); as p) {
            <div class="props">
              <div class="fila-entre"><h2 class="h-sec">Paso {{ sel()! + 1 }}</h2>
                <div class="fila-btn">
                  <button class="btn fantasma chico" type="button" (click)="mover(-1)" [disabled]="sel() === 0" aria-label="Mover antes"><app-icono nombre="chevron-left" [tam]="14" /></button>
                  <button class="btn fantasma chico" type="button" (click)="mover(1)" [disabled]="sel() === f.pasos.length - 1" aria-label="Mover después"><app-icono nombre="chevron-right" [tam]="14" /></button>
                  <button class="btn fantasma chico" type="button" (click)="quitar()"><app-icono nombre="trash-2" [tam]="14" />Quitar paso</button>
                </div></div>
              <div class="rejilla-campos">
                <label class="campo"><span>Nombre del paso</span><input maxlength="120" [ngModel]="p.nombre" (ngModelChange)="paso('nombre', $event)" /></label>
                <label class="campo"><span>Tipo</span>
                  <select [ngModel]="p.tipo" (ngModelChange)="paso('tipo', $event)">@for (t of etq.codigos('tipo_paso_flujo', tiposPaso, p.tipo); track t) { <option [value]="t">{{ tipo(t).nombre }}</option> }</select></label>
                <label class="campo"><span>Se asigna a</span>
                  <select [ngModel]="p.asignacion" (ngModelChange)="paso('asignacion', $event); paso('valor', null)">
                    @for (a of asignaciones; track a[0]) { <option [value]="a[0]">{{ a[1] }}</option> }</select></label>
                @if (p.asignacion === 'Usuario' || p.asignacion === 'Rol' || p.asignacion === 'Unidad') {
                  <label class="campo"><span>{{ p.asignacion === 'Usuario' ? 'Persona' : p.asignacion === 'Rol' ? 'Rol' : 'Unidad' }}</span>
                    <app-selector [etiqueta]="p.asignacion === 'Usuario' ? 'Persona' : p.asignacion === 'Rol' ? 'Rol' : 'Unidad'"
                      [opciones]="p.asignacion === 'Usuario' ? optUsuarios() : p.asignacion === 'Rol' ? optRoles() : optUnidades()"
                      [placeholder]="p.asignacion === 'Usuario' ? 'Busque la persona' : p.asignacion === 'Rol' ? 'Busque el rol' : 'Busque la unidad'"
                      [ngModel]="p.valor ?? ''" (ngModelChange)="paso('valor', $event || null)" /></label>
                }
                <label class="campo"><span>Plazo (días, 0 = sin plazo)</span><input type="number" min="0" max="365" [ngModel]="p.plazoDias" (ngModelChange)="paso('plazoDias', +$event)" /></label>
                <label class="campo"><span>Si se rechaza</span>
                  <select [ngModel]="p.alRechazar" (ngModelChange)="paso('alRechazar', $event)"><option value="fin">El flujo termina rechazado</option>
                    @for (a of f.pasos.slice(0, sel()!); track a.id; let j = $index) { <option [value]="a.id">Vuelve al paso {{ j + 1 }}: {{ a.nombre }}</option> }</select></label>
              </div>
            </div>
          }
          @if (error()) { <div class="aviso-banda error pequeno" role="alert" style="margin-top:1rem"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
          <div class="fila-btn" style="justify-content:flex-end;margin-top:1rem">
            <button class="btn" type="button" (click)="guardar()" [disabled]="guardando() || !f.nombre.trim() || !f.codigo.trim() || !f.pasos.length">
              <app-icono nombre="save" [tam]="16" />Guardar flujo</button>
          </div>
        } @else {
          <app-vacio icono="workflow" titulo="Elija o cree un flujo" texto="Los pasos se dibujan como un diagrama que puede editar." />
        }
      </section>
    </div>
  `,
})
export class Flujos {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly ANCHO = ANCHO; protected readonly SEP = SEP; protected readonly ALTO = ALTO; protected readonly ARRIBA = ARRIBA;
  protected readonly asignaciones = Object.entries(ASIGNACIONES) as [Asignacion, string][];
  protected readonly flujos = signal<Flujo[]>([]);
  protected readonly actual = signal<Flujo | null>(null);
  protected readonly sel = signal<number | null>(null);
  protected readonly opciones = signal<Opciones | null>(null);
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly series = signal<OpcionSerie[]>([]);
  protected readonly optSeries = computed(() => this.series().map(opcionDe.serie));
  protected readonly optUsuarios = computed(() => (this.opciones()?.usuarios ?? []).map((u) => ({ id: u.id, etiqueta: u.nombre, detalle: u.cargo ?? null, icono: 'circle-user' })));
  protected readonly optRoles = computed(() => (this.opciones()?.roles ?? []).map((r) => ({ id: r.id, etiqueta: r.nombre, icono: 'shield-check' })));
  protected readonly optUnidades = computed(() => (this.opciones()?.unidades ?? []).map((u) => ({ id: u.id, etiqueta: u.nombre, icono: 'building-2' })));
  protected readonly error = signal('');
  protected readonly guardando = signal(false);

  protected readonly etq = inject(EtiquetasService).usar('tipo_paso_flujo');
  protected readonly tiposPaso = Object.keys(TIPOS) as TipoPaso[];
  protected tipo = (t: TipoPaso) => ({ ...TIPOS[t], nombre: this.etq.nombre('tipo_paso_flujo', t, TIPOS[t].nombre) });
  protected x = (i: number) => 74 + SEP / 2 + i * (ANCHO + SEP);
  protected readonly pasoSel = computed(() => { const i = this.sel(); return i === null ? null : this.actual()?.pasos[i] ?? null; });
  protected readonly anchoLienzo = computed(() => this.x(this.actual()?.pasos.length ?? 0) + 90);
  protected readonly altoLienzo = computed(() => ARRIBA + ALTO + 110);
  /** Flechas: hacia adelante entre pasos y punteadas (por debajo) hacia el destino del rechazo. */
  protected readonly lineas = computed(() => {
    const f = this.actual();
    if (!f) return [];
    const l: { d: string; rechazo: boolean }[] = [];
    const medio = ARRIBA + ALTO / 2;
    const n = f.pasos.length;
    for (let i = 0; i <= n; i++) {
      const desde = i === 0 ? 74 : this.x(i - 1) + ANCHO;
      l.push({ d: `M${desde},${medio} L${this.x(i) - 2},${medio}`, rechazo: false });
    }
    f.pasos.forEach((p, i) => {
      const x0 = this.x(i) + ANCHO / 2, y0 = ARRIBA + ALTO;
      if (p.alRechazar === 'fin') {
        const xf = this.x(n) + 37, yf = ARRIBA + ALTO + 60;
        l.push({ d: `M${x0},${y0} C${x0},${y0 + 40} ${xf - 60},${yf + 21} ${xf - 2},${yf + 21}`, rechazo: true });
      } else {
        const j = f.pasos.findIndex((x) => x.id === p.alRechazar);
        if (j >= 0) { const x1 = this.x(j) + ANCHO / 2; l.push({ d: `M${x0},${y0} C${x0},${y0 + 70} ${x1},${y0 + 70} ${x1},${y0 + 4}`, rechazo: true }); }
      }
    });
    return l;
  });

  constructor() {
    void this.cargar();
    void firstValueFrom(this.http.get<Opciones>('/api/flujos/opciones')).then((o) => this.opciones.set(o)).catch(() => null);
    void inject(CatalogosService).lista('tipo_documental').then((l) => this.tipos.set(l.filter((t) => t.codigo !== 'IDX' && t.codigo !== 'VPU')));
    void inject(SeriesService).lista().then((l) => this.series.set(l)).catch(() => null);
  }

  private async cargar(): Promise<void> {
    try { this.flujos.set(await firstValueFrom(this.http.get<Flujo[]>('/api/flujos/definiciones'))); } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected asignado(p: Paso): string {
    const o = this.opciones();
    const nombre = p.asignacion === 'Usuario' ? o?.usuarios.find((u) => u.id === p.valor)?.nombre
      : p.asignacion === 'Rol' ? o?.roles.find((r) => r.id === p.valor)?.nombre
      : p.asignacion === 'Unidad' ? o?.unidades.find((u) => u.id === p.valor)?.nombre : null;
    return nombre ?? (p.valor ? '…' : ASIGNACIONES[p.asignacion]);
  }
  protected destino(p: Paso): string {
    if (p.alRechazar === 'fin') return 'termina';
    const i = this.actual()?.pasos.findIndex((x) => x.id === p.alRechazar) ?? -1;
    return i >= 0 ? `vuelve al paso ${i + 1}` : 'termina';
  }

  protected nuevo(): void {
    this.error.set('');
    this.actual.set({ codigo: '', nombre: '', descripcion: null, activo: true, tipoDocumental: null, serie: null, pasos: [] });
    this.sel.set(null);
    this.agregar(0);
  }
  protected abrir(f: Flujo): void {
    this.error.set('');
    this.actual.set(structuredClone(f));
    this.sel.set(null);
  }
  protected poner<K extends keyof Flujo>(k: K, v: Flujo[K]): void {
    this.actual.update((f) => (f ? { ...f, [k]: v } : f));
  }
  protected paso<K extends keyof Paso>(k: K, v: Paso[K]): void {
    const i = this.sel();
    if (i === null) return;
    this.actual.update((f) => (f ? { ...f, pasos: f.pasos.map((p, j) => (j === i ? { ...p, [k]: v } : p)) } : f));
  }
  protected agregar(pos: number): void {
    const id = `p${Math.random().toString(36).slice(2, 8)}`;
    const nuevo: Paso = { id, nombre: pos === 0 ? 'Revisión' : 'Aprobación', tipo: pos === 0 ? 'Revisar' : 'Aprobar', asignacion: 'ResponsableExpediente', valor: null, plazoDias: 3, alRechazar: 'fin' };
    this.actual.update((f) => (f ? { ...f, pasos: [...f.pasos.slice(0, pos), nuevo, ...f.pasos.slice(pos)] } : f));
    this.sel.set(pos);
  }
  protected quitar(): void {
    const i = this.sel();
    const f = this.actual();
    if (i === null || !f) return;
    const id = f.pasos[i].id;
    // Los pasos que volvían al quitado ahora terminan.
    this.actual.set({ ...f, pasos: f.pasos.filter((_, j) => j !== i).map((p) => (p.alRechazar === id ? { ...p, alRechazar: 'fin' } : p)) });
    this.sel.set(null);
  }
  protected mover(d: number): void {
    const i = this.sel();
    const f = this.actual();
    if (i === null || !f) return;
    const j = i + d;
    const pasos = [...f.pasos];
    [pasos[i], pasos[j]] = [pasos[j], pasos[i]];
    // Un rechazo solo puede volver hacia atrás: lo que quede apuntando hacia adelante pasa a «termina».
    const ajustados = pasos.map((p, k) => (p.alRechazar !== 'fin' && pasos.slice(0, k).every((x) => x.id !== p.alRechazar) ? { ...p, alRechazar: 'fin' } : p));
    this.actual.set({ ...f, pasos: ajustados });
    this.sel.set(j);
  }

  protected async guardar(): Promise<void> {
    const f = this.actual()!;
    this.guardando.set(true); this.error.set('');
    const cuerpo = { ...f, codigo: f.codigo.trim(), nombre: f.nombre.trim() };
    try {
      const r = f.id ? await firstValueFrom(this.http.put<Flujo>(`/api/flujos/definiciones/${f.id}`, cuerpo)) : await firstValueFrom(this.http.post<Flujo>('/api/flujos/definiciones', cuerpo));
      this.avisos.ok('Flujo guardado.');
      await this.cargar();
      this.abrir(r);
    } catch (e) {
      this.error.set(Object.values(erroresCampo(e))[0] ?? mensajeError(e));
    } finally {
      this.guardando.set(false);
    }
  }
}
