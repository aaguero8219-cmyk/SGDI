import { HttpClient, HttpParams } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Icono } from '@shared/icono';
import { PortalMarco } from './marco';

interface OrganoPublico { id: string; codigo: string; nombre: string }
interface AcuerdoPublico {
  numero: string; organo: string; sesion: string; fechaSesion: string; articulo: string; titulo: string; texto: string; tipo: string; estado: string; avance: number;
  vence: string | null; cumplido: string | null; unidad: string | null; tema: string | null;
}
interface Pagina {
  organos: OrganoPublico[]; anios: number[]; resumen: { total: number; cumplidos: number; enEjecucion: number; vencidos: number; porcentajeCumplimiento: number | null };
  filas: AcuerdoPublico[]; pagina: number; paginas: number; coincidencias: number;
}

interface ActaPublica { id: string; organo: string; codigoOrgano: string; sesion: string; tipo: 'Ordinaria' | 'Extraordinaria'; fecha: string; publicada: string; firmada: boolean }
interface Actas { filas: ActaPublica[]; anios: number[] }

const ESTADOS = ['En ejecución', 'En verificación', 'Vencido', 'Cumplido', 'Suspendido', 'Informativo', 'Trasladado a comisión'];

/**
 * Acuerdos de los órganos colegiados en el portal de transparencia: solo los de acceso público y en firme, de los órganos que
 * los publican. Se muestra la unidad responsable y el estado de cumplimiento; nunca nombres de personas.
 */
@Component({
  selector: 'app-acuerdos-publicos',
  imports: [FormsModule, RouterLink, Icono, PortalMarco],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .ap-filtros { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)) minmax(0, 2fr); gap: .8rem; margin: 1.2rem 0; align-items: end; }
    @media (max-width: 860px) { .ap-filtros { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
    @media (max-width: 480px) { .ap-filtros { grid-template-columns: minmax(0, 1fr); } }
    .ap-acuerdo { display: grid; gap: .4rem; padding: 1rem 1.2rem; border-radius: 14px; background: var(--blanco); border: 1px solid var(--borde-suave); }
    .ap-cab { display: flex; justify-content: space-between; gap: .8rem; align-items: start; flex-wrap: wrap; }
    .ap-cab b { display: block; font-size: 1rem; margin-top: 2px; overflow-wrap: anywhere; }
    .ap-cod { font-family: var(--mono, monospace); font-size: .76rem; color: var(--texto-tenue); }
    .ap-meta { display: flex; gap: 12px; flex-wrap: wrap; font-size: .8rem; color: var(--texto-suave); }
    .ap-meta span { display: inline-flex; gap: 4px; align-items: center; }
    .ap-acuerdo details summary { cursor: pointer; font-size: .85rem; color: var(--azul); }
    .ap-acuerdo details p { white-space: pre-wrap; overflow-wrap: anywhere; margin: .4rem 0 0; }
    .ap-barra { height: 6px; border-radius: 3px; background: var(--borde-suave); overflow: hidden; }
    .ap-barra i { display: block; height: 100%; background: var(--azul); }
    .ap-barra.ok i { background: var(--ok); }
    .pt-estado.mal { background: #fee2e2; color: #991b1b; }
    .ap-vistas { display: inline-flex; gap: 4px; padding: 4px; margin-top: 1rem; border-radius: 12px; background: var(--niebla, #f1f4f9); }
    .ap-vistas button { border: 0; background: transparent; padding: .45rem .9rem; border-radius: 9px; font: inherit; font-size: .9rem; color: var(--texto-suave); cursor: pointer; display: inline-flex; gap: 6px; align-items: center; }
    .ap-vistas button[aria-selected=true] { background: var(--blanco); color: var(--texto); font-weight: 600; box-shadow: 0 1px 2px rgba(15, 23, 42, .08); }
    .ap-acta { display: flex; justify-content: space-between; gap: .8rem; align-items: center; flex-wrap: wrap; padding: .9rem 1.2rem; border-radius: 14px; background: var(--blanco); border: 1px solid var(--borde-suave); }
    .ap-acta b { display: block; overflow-wrap: anywhere; }
    .ap-paginas { display: flex; gap: .6rem; justify-content: center; align-items: center; margin-top: 1.2rem; }
  `,
  template: `
    <app-portal-marco>
      <nav class="pt-migas" aria-label="Ruta"><a routerLink="/portal">Portal</a> › Acuerdos</nav>
      <div class="pt-cab"><div><h1>Acuerdos de los órganos colegiados</h1>
        <p>Qué decidieron la Junta Directiva y los demás órganos, qué unidad lo atiende y en qué va su cumplimiento. Se publican los acuerdos de acceso público ya en firme y las actas aprobadas.</p></div></div>

      <div class="ap-vistas" role="tablist" aria-label="Qué consultar">
        <button type="button" role="tab" [attr.aria-selected]="vista() === 'acuerdos'" (click)="cambiarVista('acuerdos')"><app-icono nombre="gavel" [tam]="15" />Acuerdos</button>
        <button type="button" role="tab" [attr.aria-selected]="vista() === 'actas'" (click)="cambiarVista('actas')"><app-icono nombre="scroll-text" [tam]="15" />Actas</button>
      </div>

      @if (vista() === 'actas') {
        @if (actas(); as a) {
          <form class="ap-filtros" role="search" (submit)="$event.preventDefault()">
            <label class="campo"><span>Órgano</span><select name="aorg" [ngModel]="actOrgano()" (ngModelChange)="actOrgano.set($event); buscarActas()">
              <option value="">Todos</option>@for (o of datos()?.organos ?? []; track o.id) { <option [value]="o.id">{{ o.nombre }}</option> }</select></label>
            <label class="campo"><span>Año</span><select name="aanio" [ngModel]="actAnio()" (ngModelChange)="actAnio.set($event); buscarActas()">
              <option value="">Todos</option>@for (y of a.anios; track y) { <option [value]="y">{{ y }}</option> }</select></label>
          </form>
          <p class="pt-nota" aria-live="polite">{{ a.filas.length }} acta(s) publicada(s)</p>
          <div class="pt-lista" [attr.aria-busy]="cargando()">
            @for (x of a.filas; track x.id) {
              <article class="ap-acta">
                <div><span class="ap-cod">{{ x.codigoOrgano }}-{{ x.sesion }}</span>
                  <b>Acta de la sesión {{ x.tipo === 'Ordinaria' ? 'ordinaria' : 'extraordinaria' }} {{ x.sesion }}</b>
                  <div class="ap-meta"><span><app-icono nombre="landmark" [tam]="13" />{{ x.organo }}</span><span><app-icono nombre="calendar" [tam]="13" />Sesión del {{ f(x.fecha) }}</span>
                    <span><app-icono [nombre]="x.firmada ? 'signature' : 'circle-check'" [tam]="13" />{{ x.firmada ? 'Aprobada y firmada' : 'Aprobada' }}</span></div></div>
                <a class="btn sec chico" [href]="'/api/publico/acuerdos/actas/' + x.id + '/pdf'" target="_blank" rel="noopener"
                  [attr.aria-label]="'Abrir el acta ' + x.codigoOrgano + '-' + x.sesion + ' en PDF'"><app-icono nombre="file-down" [tam]="14" />PDF</a>
              </article>
            } @empty {
              <div class="pt-vacio"><span class="pt-ico"><app-icono nombre="scroll-text" [tam]="26" /></span><h2>No hay actas publicadas{{ actOrgano() || actAnio() ? ' con esos filtros' : '' }}</h2>
                <p>Las actas se publican cuando el órgano las aprueba.</p></div>
            }
          </div>
        } @else if (error()) {
          <div class="pt-vacio"><span class="pt-ico"><app-icono nombre="circle-alert" [tam]="26" /></span><h2>No se pudieron cargar las actas</h2><p>{{ error() }}</p></div>
        } @else { <p class="tenue">Cargando…</p> }
      } @else if (datos(); as d) {
        @if (!d.organos.length) {
          <div class="pt-vacio"><span class="pt-ico"><app-icono nombre="landmark" [tam]="26" /></span><h2>Todavía no hay acuerdos publicados</h2>
            <p>Cuando los órganos colegiados publiquen sus acuerdos, los encontrará aquí.</p></div>
        } @else {
          <div class="pt-kpis">
            <div class="pt-kpi"><span class="pt-ico"><app-icono nombre="gavel" [tam]="18" /></span><b>{{ d.resumen.total }}</b><span>Acuerdos publicados</span></div>
            <div class="pt-kpi"><span class="pt-ico"><app-icono nombre="circle-check" [tam]="18" /></span><b>{{ d.resumen.porcentajeCumplimiento === null ? '—' : d.resumen.porcentajeCumplimiento + '%' }}</b><span>De los que ordenan algo, cumplidos</span></div>
            <div class="pt-kpi"><span class="pt-ico"><app-icono nombre="trending-up" [tam]="18" /></span><b>{{ d.resumen.enEjecucion }}</b><span>En ejecución</span></div>
            <div class="pt-kpi"><span class="pt-ico"><app-icono nombre="clock" [tam]="18" /></span><b>{{ d.resumen.vencidos }}</b><span>Con el plazo vencido</span></div>
          </div>

          <form class="ap-filtros" role="search" (ngSubmit)="buscar(1)">
            <label class="campo"><span>Órgano</span><select name="org" [ngModel]="organo()" (ngModelChange)="organo.set($event); buscar(1)">
              <option value="">Todos</option>@for (o of d.organos; track o.id) { <option [value]="o.id">{{ o.nombre }}</option> }</select></label>
            <label class="campo"><span>Año</span><select name="anio" [ngModel]="anio()" (ngModelChange)="anio.set($event); buscar(1)">
              <option value="">Todos</option>@for (a of d.anios; track a) { <option [value]="a">{{ a }}</option> }</select></label>
            <label class="campo"><span>Estado</span><select name="est" [ngModel]="estado()" (ngModelChange)="estado.set($event); buscar(1)">
              <option value="">Todos</option>@for (e of estados; track e) { <option [value]="e">{{ e }}</option> }</select></label>
            <label class="campo"><span>Buscar</span><input type="search" name="q" placeholder="Número o palabras del acuerdo" [ngModel]="q()" (ngModelChange)="q.set($event)" (keyup.enter)="buscar(1)" /></label>
          </form>

          <p class="pt-nota" aria-live="polite">{{ d.coincidencias }} acuerdo(s){{ d.paginas > 1 ? ' · página ' + d.pagina + ' de ' + d.paginas : '' }}</p>
          <div class="pt-lista" [attr.aria-busy]="cargando()">
            @for (a of d.filas; track a.numero) {
              <article class="ap-acuerdo">
                <div class="ap-cab"><div><span class="ap-cod">{{ a.numero }}</span><b>{{ a.titulo }}</b></div>
                  <span [class]="'pt-estado ' + tono(a.estado)">{{ a.estado }}</span></div>
                <div class="ap-meta">
                  <span><app-icono nombre="landmark" [tam]="13" />{{ a.organo }} · sesión {{ a.sesion }} del {{ f(a.fechaSesion) }} · artículo {{ a.articulo }}</span>
                  @if (a.unidad) { <span><app-icono nombre="building-2" [tam]="13" />{{ a.unidad }}</span> }
                  @if (a.tema) { <span><app-icono nombre="tags" [tam]="13" />{{ a.tema }}</span> }
                  @if (a.cumplido) { <span><app-icono nombre="circle-check" [tam]="13" />Cumplido el {{ f(a.cumplido) }}</span> }
                  @else if (a.vence) { <span><app-icono nombre="calendar" [tam]="13" />Vence el {{ f(a.vence) }}</span> }
                </div>
                @if (a.tipo === 'Ejecucion' || a.tipo === 'SeguimientoPeriodico') {
                  <div class="ap-barra" [class.ok]="a.estado === 'Cumplido'" role="progressbar" [attr.aria-valuenow]="a.avance" aria-valuemin="0" aria-valuemax="100"
                    [attr.aria-label]="'Avance ' + a.avance + ' %'"><i [style.width.%]="a.avance"></i></div>
                }
                <details><summary>Texto del acuerdo</summary><p>{{ a.texto }}</p></details>
              </article>
            } @empty {
              <div class="pt-vacio"><span class="pt-ico"><app-icono nombre="search" [tam]="26" /></span><h2>No hay acuerdos con esos filtros</h2><p>Pruebe con otro órgano, año o palabra.</p></div>
            }
          </div>
          @if (d.paginas > 1) {
            <nav class="ap-paginas" aria-label="Páginas">
              <button class="btn sec" type="button" [disabled]="d.pagina <= 1" (click)="buscar(d.pagina - 1)"><app-icono nombre="chevron-left" [tam]="16" />Anterior</button>
              <span>{{ d.pagina }} / {{ d.paginas }}</span>
              <button class="btn sec" type="button" [disabled]="d.pagina >= d.paginas" (click)="buscar(d.pagina + 1)">Siguiente<app-icono nombre="chevron-right" [tam]="16" /></button>
            </nav>
          }
        }
      } @else if (error()) {
        <div class="pt-vacio"><span class="pt-ico"><app-icono nombre="circle-alert" [tam]="26" /></span><h2>No se pudieron cargar los acuerdos</h2><p>{{ error() }}</p></div>
      } @else { <p class="tenue">Cargando…</p> }
    </app-portal-marco>
  `,
})
export class AcuerdosPublicos {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly ruta = inject(ActivatedRoute);

  protected readonly vista = signal<'acuerdos' | 'actas'>(this.ruta.snapshot.queryParamMap.get('vista') === 'actas' ? 'actas' : 'acuerdos');
  protected readonly actas = signal<Actas | null>(null);
  protected readonly actOrgano = signal('');
  protected readonly actAnio = signal('');

  protected readonly estados = ESTADOS;
  protected readonly datos = signal<Pagina | null>(null);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  protected readonly organo = signal('');
  protected readonly anio = signal('');
  protected readonly estado = signal('');
  protected readonly q = signal('');

  constructor() {
    void this.buscar(1);
    if (this.vista() === 'actas') void this.buscarActas();
  }

  protected cambiarVista(v: 'acuerdos' | 'actas'): void {
    this.vista.set(v);
    void this.router.navigate([], { queryParams: { vista: v === 'actas' ? 'actas' : null }, replaceUrl: true });
    if (v === 'actas' && !this.actas()) void this.buscarActas();
  }

  protected async buscarActas(): Promise<void> {
    let p = new HttpParams();
    if (this.actOrgano()) p = p.set('organo', this.actOrgano());
    if (this.actAnio()) p = p.set('anio', this.actAnio());
    this.cargando.set(true);
    try { this.actas.set(await firstValueFrom(this.http.get<Actas>('/api/publico/acuerdos/actas', { params: p }))); this.error.set(''); }
    catch { this.error.set('Intente de nuevo en unos minutos.'); }
    finally { this.cargando.set(false); }
  }

  protected f = (d: string) => d.slice(0, 10).split('-').reverse().join('/');

  protected tono(e: string): string {
    return e === 'Cumplido' ? 'ok' : e === 'Vencido' ? 'mal' : e === 'Suspendido' || e === 'En verificación' ? 'aviso' : e === 'En ejecución' ? '' : 'neutro';
  }

  protected async buscar(pagina: number): Promise<void> {
    let p = new HttpParams().set('pagina', pagina);
    if (this.organo()) p = p.set('organo', this.organo());
    if (this.anio()) p = p.set('anio', this.anio());
    if (this.estado()) p = p.set('estado', this.estado());
    if (this.q().trim()) p = p.set('q', this.q().trim());
    this.cargando.set(true);
    try { this.datos.set(await firstValueFrom(this.http.get<Pagina>('/api/publico/acuerdos', { params: p }))); this.error.set(''); }
    catch { this.error.set('Intente de nuevo en unos minutos.'); }
    finally { this.cargando.set(false); }
  }
}
