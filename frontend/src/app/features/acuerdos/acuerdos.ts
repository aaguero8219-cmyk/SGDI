import { NgTemplateOutlet } from '@angular/common';
import { HttpClient, HttpParams } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { EstadoAcuerdo, FilaAcuerdo, NOMBRE_ESTADO, Organo, SEMAFORO, Semaforo, descargar } from './modelo';

type Vista = 'tablero' | 'lista' | 'mis' | 'indicadores' | 'agenda';

interface PuntoAgenda { seccion: string; acuerdoId: string; numero: string; titulo: string; responsable: string | null; detalle: string }
interface Puede { registrar: boolean; administrar: boolean; recordar: boolean; ordenDelDia: boolean; }
interface OrdenDelDia { organo: string; sesion: { id: string; numero: string; fecha: string } | null; corte: string; puntos: PuntoAgenda[] }
const SECCIONES = ['Acuerdos vencidos', 'Informes periódicos', 'Cumplimientos por validar', 'Prórrogas por resolver', 'Recursos en trámite', 'Acuerdos suspendidos'];

interface Grupo { nombre: string; total: number; cumplidos: number; aTiempo: number; enCurso: number; vencidos: number; porVencer: number }
interface Indicadores {
  total: number; conTareas: number; cumplidos: number; aTiempo: number; fueraDePlazo: number; enCurso: number; vencidos: number; porVencer: number; enValidacion: number;
  pendientesFirmeza: number; porcentajeCumplimiento: number; porcentajeATiempo: number; diasPromedioCumplimiento: number | null;
  porOrgano: Grupo[]; porUnidad: Grupo[]; porTema: Grupo[]; puedeAuditar: boolean;
}

/** Columnas del tablero: «Vencido» no es columna, es una marca roja sobre la tarjeta. Las tarjetas no se arrastran. */
const COLUMNAS: { estado: EstadoAcuerdo; titulo: string }[] = [
  { estado: 'PorIniciar', titulo: 'Por iniciar' }, { estado: 'EnProceso', titulo: 'En proceso' },
  { estado: 'EnValidacion', titulo: 'En validación' }, { estado: 'Cumplido', titulo: 'Cumplido' },
];

/**
 * Control de acuerdos: tablero por estado, lista con filtros y recordatorio en lote, lo asignado a la persona e indicadores.
 */
@Component({
  selector: 'app-acuerdos',
  imports: [FormsModule, RouterLink, NgTemplateOutlet, Icono, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .ac-filtros { display: flex; flex-wrap: wrap; gap: .6rem; align-items: flex-end; margin: .2rem 0 1rem; }
    .ac-filtros .campo { margin: 0; min-width: 0; flex: 1 1 11rem; }
    .ac-filtros .buscar { flex: 2 1 16rem; }
    .kanban { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: .9rem; align-items: start; }
    @media (max-width: 1100px) { .kanban { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
    @media (max-width: 640px) { .kanban { grid-template-columns: minmax(0, 1fr); } }
    .columna { background: var(--sup-2, #f3f6fb); border-radius: 12px; padding: .7rem; min-width: 0; }
    .columna h2 { display: flex; justify-content: space-between; align-items: center; font-size: .9rem; margin: 0 0 .6rem; }
    .tarjeta-ac { display: block; background: var(--blanco, #fff); border: 1px solid var(--borde, #e2e7f0); border-radius: 10px; padding: .65rem .75rem; margin-bottom: .55rem;
      color: inherit; text-decoration: none; overflow-wrap: anywhere; }
    .tarjeta-ac:hover, .tarjeta-ac:focus-visible { border-color: var(--primario, #1d2958); }
    .tarjeta-ac.vencido { border-left: 4px solid #dc2626; }
    .tarjeta-ac .num { font-family: var(--mono, monospace); font-size: .76rem; color: var(--texto-tenue, #64748b); }
    .tarjeta-ac b { display: block; font-size: .9rem; margin: .15rem 0 .35rem; }
    .meta { display: flex; flex-wrap: wrap; gap: .35rem .6rem; align-items: center; font-size: .78rem; color: var(--texto-tenue, #64748b); }
    .ac-barra { display: block; height: 6px; border-radius: 99px; background: var(--sup-2, #e8edf5); overflow: hidden; margin-top: .45rem; }
    .ac-barra span { display: block; height: 100%; background: var(--primario, #1d2958); border-radius: 99px; }
    .sem { display: inline-flex; gap: .25rem; align-items: center; font-size: .74rem; font-weight: 600; padding: .08rem .45rem; border-radius: 99px; white-space: nowrap; }
    .sem.rojo { background: #fee2e2; color: #991b1b; }
    .sem.ambar { background: #fef3c7; color: #92400e; }
    .sem.verde { background: #dcfce7; color: #166534; }
    :host-context(.oscuro) .sem.rojo { background: #4c1d1d; color: #fecaca; }
    :host-context(.oscuro) .sem.ambar { background: #44330f; color: #fde68a; }
    :host-context(.oscuro) .sem.verde { background: #123d24; color: #bbf7d0; }
    .vacia { font-size: .82rem; color: var(--texto-tenue, #64748b); padding: .4rem .2rem; }
    .lote { display: flex; flex-wrap: wrap; gap: .6rem; align-items: center; justify-content: space-between; padding: .6rem .8rem; margin-bottom: .8rem; }
    .ind-kpi { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 11rem), 1fr)); gap: .8rem; margin-bottom: 1rem; }
    .ind-kpi .tarjeta { padding: .8rem 1rem; }
    .ind-kpi .val { display: block; font-size: 1.6rem; font-weight: 650; font-variant-numeric: tabular-nums; }
    .ind-grupos { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 26rem), 1fr)); gap: 1rem; }
    td.n, th.n { text-align: right; font-variant-numeric: tabular-nums; }
    .agenda h3 { display: flex; gap: .5rem; align-items: center; font-size: 1rem; margin: 1.1rem 0 .3rem; }
    .agenda ul { list-style: none; margin: 0; padding: 0; }
    .agenda li { padding: .5rem 0; border-top: 1px solid var(--borde, #e2e7f0); overflow-wrap: anywhere; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Órganos colegiados</div><h1>Control de acuerdos</h1>
        <p>Seguimiento de los acuerdos de la Junta Directiva, el Concejo y las comisiones: quién los atiende, cuándo vencen y si se cumplieron.</p></div>
      <div class="fila-btn">
        <a class="btn sec" routerLink="/acuerdos/sesiones"><app-icono nombre="gavel" [tam]="16" />Sesiones y actas</a>
        @if (puede().registrar) {
          <a class="btn sec" routerLink="/acuerdos/matriz"><app-icono nombre="table" [tam]="16" />Importar matriz</a>
          <a class="btn sec" routerLink="/acuerdos/importar"><app-icono nombre="sparkles" [tam]="16" />Importar acta</a>
          <a class="btn" routerLink="/acuerdos/nuevo"><app-icono nombre="plus" [tam]="16" />Registrar acuerdo</a>
        }
      </div>
    </div>
    @if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }

    <div class="pestanas" role="tablist" aria-label="Vista" style="margin-bottom:1rem">
      @for (v of vistasVisibles(); track v.v) {
        <button type="button" role="tab" [attr.aria-selected]="vista() === v.v" (click)="cambiarVista(v.v)"><app-icono [nombre]="v.i" [tam]="14" />{{ v.t }}</button>
      }
    </div>

    @if (vista() !== 'mis') {
      <div class="ac-filtros">
        <label class="campo"><span>Órgano</span>
          <select [ngModel]="organo()" (ngModelChange)="organo.set($event); cargar()">
            <option value="">Todos</option>
            @for (o of organos(); track o.id) { <option [value]="o.id">{{ o.codigo }} · {{ o.nombre }}</option> }
          </select></label>
        @if (vista() === 'agenda') {
          <div class="fila-btn">
            <button class="btn sec" type="button" [disabled]="!organo()" (click)="ordenPdf()"><app-icono nombre="file-down" [tam]="16" />Descargar PDF</button>
          </div>
        } @else if (vista() !== 'indicadores') {
          <label class="campo"><span>Estado</span>
            <select [ngModel]="estado()" (ngModelChange)="estado.set($event); cargar()">
              <option value="">Todos</option>
              @for (e of estados; track e) { <option [value]="e">{{ nombreEstado(e) }}</option> }
            </select></label>
          <label class="campo buscar"><span>Buscar</span>
            <input type="search" placeholder="Número, título o texto" [ngModel]="q()" (ngModelChange)="q.set($event)" (keydown.enter)="cargar()" (search)="cargar()" /></label>
          <label class="casilla" style="align-self:center"><input type="checkbox" [ngModel]="soloVencidos()" (ngModelChange)="soloVencidos.set($event); cargar()" />Solo vencidos</label>
        } @else {
          <label class="campo"><span>Sesiones desde</span><input type="date" [ngModel]="desde()" (ngModelChange)="desde.set($event); cargar()" /></label>
          <label class="campo"><span>Hasta</span><input type="date" [ngModel]="hasta()" (ngModelChange)="hasta.set($event); cargar()" /></label>
          <div class="fila-btn">
            <button class="btn sec" type="button" (click)="informe('pdf')"><app-icono nombre="file-down" [tam]="16" />PDF</button>
            <button class="btn sec" type="button" (click)="informe('xlsx')"><app-icono nombre="table" [tam]="16" />Excel</button>
            @if (ind()?.puedeAuditar) {
              <button class="btn sec" type="button" (click)="auditoria()" title="Acuerdos del periodo con cada paso de su seguimiento y su bitácora completa">
                <app-icono nombre="shield-check" [tam]="16" />Para auditoría</button>
            }
          </div>
        }
      </div>
    }

    @switch (vista()) {
      @case ('agenda') {
        @if (!organo()) { <p class="tenue">Elija el órgano para preparar los puntos de seguimiento de su orden del día.</p> }
        @else if (agenda(); as d) {
          <section class="tarjeta agenda" [attr.aria-busy]="cargando()">
            <div class="tarjeta-cab"><h2>{{ d.organo }}@if (d.sesion) { · sesión {{ d.sesion.numero }} del {{ d.sesion.fecha | fecha: false }} }</h2></div>
            <p class="tenue">Puntos de seguimiento de acuerdos para incluir en el orden del día, con corte al {{ d.corte | fecha: false }}.
              @if (d.sesion) { La Secretaría recibe este resumen por aviso en los días previos a la sesión. }</p>
            @for (g of agendaGrupos(); track g.seccion; let i = $index) {
              <h3>{{ i + 1 }}. {{ g.seccion }} <span class="pastilla">{{ g.puntos.length }}</span></h3>
              <ul>
                @for (p of g.puntos; track $index) {
                  <li><a [routerLink]="['/acuerdos', p.acuerdoId]">{{ p.numero }}</a> · {{ p.titulo }}<br />
                    <small class="tenue">{{ p.responsable ?? 'Sin responsable' }}</small><br />{{ p.detalle }}</li>
                }
              </ul>
            } @empty { <p>No hay acuerdos vencidos ni asuntos de seguimiento pendientes para la sesión.</p> }
          </section>
        }
      }
      @case ('tablero') {
        <div class="kanban" [attr.aria-busy]="cargando()">
          @for (c of columnas; track c.estado) {
            <section class="columna" [attr.aria-label]="c.titulo">
              <h2>{{ c.titulo }} <span class="pastilla">{{ porEstado(c.estado).length }}</span></h2>
              @for (a of porEstado(c.estado); track a.id) { <ng-container *ngTemplateOutlet="tarjeta; context: { $implicit: a }" /> }
              @empty { <p class="vacia">Sin acuerdos.</p> }
            </section>
          }
        </div>
        @if (otros().length) {
          <section class="tarjeta" style="margin-top:1rem">
            <div class="tarjeta-cab"><div><h2>Fuera del tablero</h2><p>Pendientes de firmeza, en firme sin comunicar todavía y suspendidos. Los informativos y traslados se archivan.</p></div></div>
            <div class="tabla-envoltura"><table class="tabla">
              <thead><tr><th>Número</th><th>Título</th><th>Estado</th><th>Responsable</th></tr></thead>
              <tbody>@for (a of otros(); track a.id) {
                <tr><td><a [routerLink]="['/acuerdos', a.id]">{{ a.numero }}</a></td><td>{{ a.titulo }}</td><td>{{ nombreEstado(a.estado) }}</td><td>{{ a.responsable ?? '—' }}</td></tr>
              }</tbody></table></div>
          </section>
        }
      }
      @case ('lista') {
        @if (puede().recordar && seleccion().size) {
          <div class="tarjeta lote" role="status">
            <span><b>{{ seleccion().size }}</b> acuerdo(s) seleccionado(s)</span>
            <button class="btn" type="button" (click)="abrirRecordatorio()"><app-icono nombre="bell-ring" [tam]="16" />Enviar recordatorio</button>
          </div>
        }
        <section class="tarjeta">
          @if (puede().recordar && vencidosVisibles().length) {
            <div class="tarjeta-cab"><p>{{ vencidosVisibles().length }} vencido(s) en esta lista.</p>
              <button class="btn sec chico" type="button" (click)="seleccionarVencidos()"><app-icono nombre="list-checks" [tam]="14" />Seleccionar los vencidos</button></div>
          }
          <div class="tabla-envoltura"><table class="tabla">
            <thead><tr>
              @if (puede().recordar) { <th><span class="sr">Elegir</span></th> }
              <th>Número</th><th>Título</th><th>Responsable</th><th>Estado</th><th class="n">Avance</th><th>Vence</th><th>Plazo</th><th class="n">Recordatorios</th></tr></thead>
            <tbody>
              @for (a of filas(); track a.id) {
                <tr>
                  @if (puede().recordar) {
                    <td><input type="checkbox" [attr.aria-label]="'Elegir ' + a.numero" [disabled]="!enCurso(a)" [checked]="seleccion().has(a.id)" (change)="alternar(a.id)" /></td>
                  }
                  <td><a [routerLink]="['/acuerdos', a.id]">{{ a.numero }}</a></td>
                  <td>{{ a.titulo }}<br /><small class="tenue">{{ a.organo }} · sesión {{ a.sesion }}{{ a.tema ? ' · ' + a.tema : '' }}</small></td>
                  <td>{{ a.responsable ?? '—' }}@if (a.unidad) { <br /><small class="tenue">{{ a.unidad }}</small> }</td>
                  <td>{{ nombreEstado(a.estado) }}</td>
                  <td class="n">{{ a.avance }} %</td>
                  <td>{{ a.venceEn ? (a.venceEn | fecha: false) : '—' }}</td>
                  <td>@if (a.semaforo; as s) { <span [class]="'sem ' + s"><app-icono [nombre]="sem(s).icono" [tam]="12" />{{ a.atrasado ? a.diasAtraso + ' d de atraso' : sem(s).texto }}</span> }</td>
                  <td class="n">{{ a.recordatorios }}</td>
                </tr>
              } @empty { <tr><td colspan="9" class="vacia">No hay acuerdos con estos filtros.</td></tr> }
            </tbody>
          </table></div>
        </section>
      }
      @case ('mis') {
        <section class="tarjeta">
          <div class="tarjeta-cab"><div><h2>Acuerdos asignados a mí</h2><p>Indique el avance o la respuesta desde la ficha de cada acuerdo. Los vencidos aparecen primero.</p></div></div>
          @for (a of filas(); track a.id) { <ng-container *ngTemplateOutlet="tarjeta; context: { $implicit: a }" /> }
          @empty { <p class="vacia">No tiene acuerdos pendientes.</p> }
        </section>
      }
      @case ('indicadores') {
        @if (ind(); as i) {
          <div class="ind-kpi">
            <div class="tarjeta"><span class="etq">Cumplimiento</span><span class="val">{{ i.porcentajeCumplimiento }} %</span><small class="tenue">{{ i.cumplidos }} de {{ i.conTareas }} con tareas</small></div>
            <div class="tarjeta"><span class="etq">A tiempo</span><span class="val">{{ i.porcentajeATiempo }} %</span><small class="tenue">{{ i.fueraDePlazo }} fuera de plazo</small></div>
            <div class="tarjeta"><span class="etq">En curso</span><span class="val">{{ i.enCurso }}</span><small class="tenue">{{ i.enValidacion }} en validación</small></div>
            <div class="tarjeta"><span class="etq"><app-icono nombre="triangle-alert" [tam]="13" /> Vencidos</span><span class="val">{{ i.vencidos }}</span><small class="tenue">{{ i.porVencer }} por vencer</small></div>
            <div class="tarjeta"><span class="etq">Días promedio</span><span class="val">{{ i.diasPromedioCumplimiento ?? '—' }}</span><small class="tenue">de comunicado a cumplido</small></div>
          </div>
          <div class="ind-grupos">
            @for (g of [{ t: 'Por unidad responsable', l: i.porUnidad }, { t: 'Por órgano', l: i.porOrgano }, { t: 'Por tema', l: i.porTema }]; track g.t) {
              <section class="tarjeta">
                <h2 style="font-size:1rem;margin:0 0 .5rem">{{ g.t }}</h2>
                <div class="tabla-envoltura"><table class="tabla">
                  <thead><tr><th></th><th class="n">Total</th><th class="n">Cumplidos</th><th class="n">A tiempo</th><th class="n">En curso</th><th class="n">Vencidos</th></tr></thead>
                  <tbody>@for (f of g.l; track f.nombre) {
                    <tr><td>{{ f.nombre }}</td><td class="n">{{ f.total }}</td><td class="n">{{ f.cumplidos }}</td><td class="n">{{ f.aTiempo }}</td><td class="n">{{ f.enCurso }}</td>
                      <td class="n">{{ f.vencidos }}</td></tr>
                  } @empty { <tr><td colspan="6" class="vacia">Sin datos.</td></tr> }</tbody>
                </table></div>
              </section>
            }
          </div>
        }
      }
    }

    <ng-template #tarjeta let-a>
      <a class="tarjeta-ac" [class.vencido]="a.atrasado" [routerLink]="['/acuerdos', a.id]">
        <span class="num">{{ a.numero }}</span>
        <b>{{ a.titulo }}</b>
        <span class="meta">
          <span><app-icono nombre="user" [tam]="12" /> {{ a.responsable ?? 'Sin responsable' }}</span>
          @if (a.venceEn) { <span><app-icono nombre="calendar" [tam]="12" /> {{ a.venceEn | fecha: false }}</span> }
          @if (a.semaforo; as s) { <span [class]="'sem ' + s"><app-icono [nombre]="sem(s).icono" [tam]="12" />{{ a.atrasado ? a.diasAtraso + ' d de atraso' : sem(s).texto }}</span> }
          @if (a.recordatorios) { <span><app-icono nombre="bell" [tam]="12" /> {{ a.recordatorios }}</span> }
          @if (a.nivelAcceso === 'CON' || a.nivelAcceso === 'RES') { <span><app-icono nombre="lock" [tam]="12" /> Confidencial</span> }
        </span>
        @if (a.estado !== 'Cumplido') { <span class="ac-barra" role="progressbar" [attr.aria-valuenow]="a.avance" aria-valuemin="0" aria-valuemax="100" [attr.aria-label]="'Avance ' + a.avance + ' %'"><span [style.width.%]="a.avance"></span></span> }
      </a>
    </ng-template>

    <dialog #dlg aria-labelledby="tit-rec" style="width:min(36rem, 96vw)">
      <form (submit)="$event.preventDefault(); recordar()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-rec">Recordatorio</h2><p>Llega a la bandeja y al correo de cada responsable; suma uno al contador y queda en el historial.</p></div>
          <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          <label class="campo"><span>Mensaje (opcional)</span>
            <textarea rows="4" maxlength="2000" [ngModel]="mensaje()" (ngModelChange)="mensaje.set($event)" name="mensaje"
              placeholder="Si lo deja en blanco, se envía un texto con el número y el vencimiento de cada acuerdo."></textarea></label>
          <label class="casilla"><input type="checkbox" name="copia" [ngModel]="copia()" (ngModelChange)="copia.set($event)" />Con copia a la jefatura de la unidad responsable</label>
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="enviando()"><app-icono nombre="send" [tam]="16" />Enviar a {{ seleccion().size }}</button></div>
      </form>
    </dialog>
  `,
})
export class Acuerdos {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly ruta = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');

  protected readonly vistas: { v: Vista; t: string; i: string }[] = [
    { v: 'tablero', t: 'Tablero', i: 'layout-dashboard' }, { v: 'lista', t: 'Lista', i: 'list' }, { v: 'mis', t: 'Mis acuerdos', i: 'user-check' },
    { v: 'indicadores', t: 'Indicadores', i: 'chart-column' },
  ];
  /** «Orden del día» solo le sirve a la Secretaría; también se muestra si se llegó por el enlace del aviso. */
  protected readonly vistasVisibles = computed(() => this.puede().ordenDelDia || this.vista() === 'agenda'
    ? [...this.vistas, { v: 'agenda' as Vista, t: 'Orden del día', i: 'list-ordered' }] : this.vistas);
  protected readonly columnas = COLUMNAS;
  protected readonly estados: EstadoAcuerdo[] = ['PendienteFirmeza', 'EnFirme', 'PorIniciar', 'EnProceso', 'EnValidacion', 'Cumplido', 'Archivado'];

  protected readonly vista = signal<Vista>((this.ruta.snapshot.queryParamMap.get('vista') as Vista) ?? 'tablero');
  protected readonly organos = signal<Organo[]>([]);
  protected readonly organo = signal(this.ruta.snapshot.queryParamMap.get('organo') ?? '');
  protected readonly estado = signal('');
  protected readonly q = signal('');
  protected readonly soloVencidos = signal(this.ruta.snapshot.queryParamMap.get('atrasado') === 'true');
  protected readonly desde = signal('');
  protected readonly hasta = signal('');
  protected readonly filas = signal<FilaAcuerdo[]>([]);
  protected readonly ind = signal<Indicadores | null>(null);
  protected readonly agenda = signal<OrdenDelDia | null>(null);
  protected readonly agendaGrupos = computed(() => SECCIONES.map((seccion) => ({ seccion, puntos: (this.agenda()?.puntos ?? []).filter((p) => p.seccion === seccion) }))
    .filter((g) => g.puntos.length));
  protected readonly puede = signal<Puede>({ registrar: false, administrar: false, recordar: false, ordenDelDia: false });
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  protected readonly seleccion = signal(new Set<string>());
  protected readonly mensaje = signal('');
  protected readonly copia = signal(false);
  protected readonly enviando = signal(false);

  protected readonly otros = computed(() => this.filas().filter((a) => a.estado === 'PendienteFirmeza' || a.estado === 'EnFirme' || a.estado === 'Suspendido'));
  protected readonly vencidosVisibles = computed(() => this.filas().filter((a) => a.atrasado));

  constructor() {
    if (this.soloVencidos() && this.vista() === 'tablero') this.vista.set('lista');
    void this.iniciar();
  }

  protected nombreEstado = (e: EstadoAcuerdo) => NOMBRE_ESTADO[e] ?? e;
  protected sem = (s: Exclude<Semaforo, null>) => SEMAFORO[s];
  protected porEstado = (e: EstadoAcuerdo) => this.filas().filter((a) => a.estado === e);
  protected enCurso = (a: FilaAcuerdo) => a.estado === 'PorIniciar' || a.estado === 'EnProceso';

  private async iniciar(): Promise<void> {
    try { this.organos.set(await firstValueFrom(this.http.get<Organo[]>('/api/acuerdos/organos'))); } catch { /* el filtro queda vacío */ }
    // Las pestañas dependen de los permisos, sea cual sea la vista que se abra primero.
    try { this.puede.set(await firstValueFrom(this.http.get<Puede>('/api/acuerdos/permisos'))); } catch { /* sin pestañas extra */ }
    await this.cargar();
  }

  protected cambiarVista(v: Vista): void {
    this.vista.set(v);
    this.seleccion.set(new Set());
    void this.router.navigate([], { queryParams: { vista: v === 'tablero' ? null : v }, replaceUrl: true });
    void this.cargar();
  }

  protected async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      if (this.vista() === 'mis') this.filas.set(await firstValueFrom(this.http.get<FilaAcuerdo[]>('/api/mis-acuerdos')));
      else if (this.vista() === 'agenda') {
        this.agenda.set(this.organo() ? await firstValueFrom(this.http.get<OrdenDelDia>('/api/acuerdos/orden-del-dia', { params: { organo: this.organo() } })) : null);
      }
      else if (this.vista() === 'indicadores') this.ind.set(await firstValueFrom(this.http.get<Indicadores>('/api/acuerdos/indicadores', { params: this.paramsIndicadores() })));
      else {
        let p = new HttpParams();
        if (this.organo()) p = p.set('organo', this.organo());
        if (this.estado()) p = p.set('estado', this.estado());
        if (this.q().trim()) p = p.set('q', this.q().trim());
        if (this.soloVencidos()) p = p.set('atrasado', true);
        const r = await firstValueFrom(this.http.get<{ filas: FilaAcuerdo[]; puede: Puede }>('/api/acuerdos', { params: p }));
        this.filas.set(r.filas);
        this.puede.set(r.puede);
        this.seleccion.update((s) => new Set([...s].filter((id) => r.filas.some((f) => f.id === id))));
      }
      this.error.set('');
    } catch (e) { this.error.set(mensajeError(e)); }
    finally { this.cargando.set(false); }
  }

  private paramsIndicadores(): HttpParams {
    let p = new HttpParams();
    if (this.organo()) p = p.set('organo', this.organo());
    if (this.desde()) p = p.set('desde', this.desde());
    if (this.hasta()) p = p.set('hasta', this.hasta());
    return p;
  }

  protected async informe(formato: 'pdf' | 'xlsx'): Promise<void> {
    try {
      const b = await firstValueFrom(this.http.get('/api/acuerdos/informe', { params: this.paramsIndicadores().set('formato', formato), responseType: 'blob' }));
      descargar(b, formato === 'pdf' ? 'informe-acuerdos.pdf' : 'acuerdos.xlsx');
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async ordenPdf(): Promise<void> {
    try {
      const b = await firstValueFrom(this.http.get('/api/acuerdos/orden-del-dia', { params: { organo: this.organo(), formato: 'pdf' }, responseType: 'blob' }));
      descargar(b, 'orden-del-dia-acuerdos.pdf');
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async auditoria(): Promise<void> {
    try {
      const b = await firstValueFrom(this.http.get('/api/acuerdos/auditoria', { params: this.paramsIndicadores(), responseType: 'blob' }));
      descargar(b, 'auditoria-acuerdos.xlsx');
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected alternar(id: string): void {
    this.seleccion.update((s) => { const n = new Set(s); if (n.has(id)) n.delete(id); else n.add(id); return n; });
  }

  protected seleccionarVencidos(): void { this.seleccion.set(new Set(this.vencidosVisibles().map((a) => a.id))); }

  protected abrirRecordatorio(): void { this.mensaje.set(''); this.copia.set(false); this.dlg()?.nativeElement.showModal(); }

  protected async recordar(): Promise<void> {
    this.enviando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ enviados: number; omitidos: number }>('/api/acuerdos/recordatorios',
        { acuerdos: [...this.seleccion()], mensaje: this.mensaje().trim() || null, copiaJefatura: this.copia() }));
      this.avisos.ok(`Recordatorio enviado para ${r.enviados} acuerdo(s)${r.omitidos ? `; ${r.omitidos} omitido(s) por no estar en curso o fuera de su alcance` : ''}.`);
      this.dlg()?.nativeElement.close();
      this.seleccion.set(new Set());
      await this.cargar();
    } catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.enviando.set(false); }
  }
}
