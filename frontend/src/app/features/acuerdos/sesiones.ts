import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { EstadoActa, EstadoSesion, FilaSesion, ModalidadSesion, NOMBRE_ESTADO_ACTA, NOMBRE_ESTADO_SESION, NOMBRE_MODALIDAD, TipoSesion, aHora, hora } from './actas-modelo';

import { hoyLocal } from '@core/hoy';
interface OrganoSel { id: string; codigo: string; nombre: string; gestiona: boolean }
type Kpi = 'proximas' | 'redaccion' | 'firma' | 'observaciones';

/** Sesiones de los órganos colegiados: programación, estado de la sesión y de su acta. */
@Component({
  selector: 'app-sesiones',
  imports: [FormsModule, RouterLink, Icono, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .ss-filtros { display: flex; flex-wrap: wrap; gap: .8rem; align-items: end; margin-bottom: 1rem; }
    .ss-filtros .campo { min-width: 12rem; }
    .est { display: inline-flex; align-items: center; gap: .3rem; font-size: .74rem; font-weight: 600; padding: .1rem .5rem; border-radius: 99px; white-space: nowrap;
      background: var(--sup-2, #eef2f8); color: var(--texto-suave, #334155); }
    .est.curso { background: #dbeafe; color: #1e3a8a; }
    .est.ok { background: #dcfce7; color: #166534; }
    .est.aviso { background: #fef3c7; color: #92400e; }
    .est.mal { background: #fee2e2; color: #991b1b; }
    :host-context(.oscuro) .est.curso { background: #1e2a4a; color: #bfdbfe; }
    :host-context(.oscuro) .est.ok { background: #123d24; color: #bbf7d0; }
    :host-context(.oscuro) .est.aviso { background: #44330f; color: #fde68a; }
    :host-context(.oscuro) .est.mal { background: #4c1d1d; color: #fecaca; }
    .ss-kpi { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 10rem), 1fr)); gap: .8rem; margin-bottom: 1rem; }
    .ss-kpi .tarjeta { padding: .75rem 1rem; text-align: left; font: inherit; color: inherit; cursor: pointer; border: 1px solid var(--borde-suave, #e2e7f0); }
    .ss-kpi .tarjeta:hover { border-color: var(--azul, #1d4ed8); }
    .ss-kpi .tarjeta[aria-pressed="true"] { border-color: var(--azul, #1d4ed8); box-shadow: inset 0 0 0 1px var(--azul, #1d4ed8); }
    .ss-filtro-activo { display: flex; gap: .5rem; align-items: center; flex-wrap: wrap; margin: -.4rem 0 .8rem; font-size: .85rem; }
    tbody tr.clic { cursor: pointer; }
    tbody tr.clic:hover td { background: var(--niebla, #f6f8fb); }
    .ss-kpi b { display: block; font-size: 1.5rem; font-variant-numeric: tabular-nums; }
    .ss-kpi small { color: var(--texto-tenue, #64748b); }
    td.n { text-align: right; font-variant-numeric: tabular-nums; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja"><a routerLink="/acuerdos">Control de acuerdos</a></div><h1>Sesiones y actas</h1>
        <p>Programe las sesiones, convoque con el orden del día, registre la asistencia, el quórum y las votaciones, y lleve el acta hasta su aprobación, firma y asiento en el libro legalizado.</p></div>
      <div class="fila-btn">
        <a class="btn sec" routerLink="/acuerdos/libros"><app-icono nombre="book-text" [tam]="16" />Libro de actas</a>
        @if (gestionables().length) { <button class="btn" type="button" (click)="abrir()"><app-icono nombre="plus" [tam]="16" />Programar sesión</button> }
      </div>
    </div>

    <div class="ss-kpi" role="group" aria-label="Filtros rápidos">
      @for (k of kpis; track k.v) {
        <button type="button" class="tarjeta" [attr.aria-pressed]="vista() === k.v" (click)="vista.set(vista() === k.v ? '' : k.v)"
          [title]="vista() === k.v ? 'Quitar el filtro' : 'Ver solo estas sesiones'"><b>{{ cuenta(k.v) }}</b><small>{{ k.t }}</small></button>
      }
    </div>

    <div class="ss-filtros">
      <label class="campo"><span>Órgano</span><select [ngModel]="organo()" (ngModelChange)="organo.set($event); cargar()">
        <option value="">Todos</option>@for (o of organos(); track o.id) { <option [value]="o.id">{{ o.codigo }} · {{ o.nombre }}</option> }</select></label>
      <label class="campo"><span>Año</span><select [ngModel]="anio()" (ngModelChange)="anio.set($event); cargar()">
        @for (a of anios; track a) { <option [value]="a">{{ a }}</option> }</select></label>
      <label class="campo"><span>Estado</span><select [ngModel]="estado()" (ngModelChange)="estado.set($event)">
        <option value="">Todos</option>@for (e of estados; track e) { <option [value]="e">{{ nombreEstado[e] }}</option> }</select></label>
    </div>
    @if (vista(); as v) {
      <div class="ss-filtro-activo" role="status"><span>Mostrando: <b>{{ textoKpi(v) }}</b></span>
        <button class="btn fantasma chico" type="button" (click)="vista.set('')"><app-icono nombre="x" [tam]="14" />Quitar filtro</button></div>
    }

    <section class="tarjeta">
      <div class="tabla-envoltura"><table class="tabla">
        <thead><tr><th>Sesión</th><th>Órgano</th><th>Fecha</th><th>Modalidad</th><th>Estado</th><th>Acta</th><th class="n">Puntos</th><th class="n">Acuerdos</th></tr></thead>
        <tbody>
          @for (s of filtradas(); track s.id) {
            <tr class="clic" (click)="abrirFila($event, s.id)">
              <td><a [routerLink]="['/acuerdos/sesiones', s.id]">{{ s.codigoOrgano }}-{{ s.numero }}</a><br /><small class="tenue">{{ s.tipo === 'Ordinaria' ? 'Ordinaria' : 'Extraordinaria' }}</small></td>
              <td>{{ s.organo }}</td>
              <td>{{ s.fecha | fecha: false }}@if (s.hora) { <small class="tenue"> · {{ h(s.hora) }}</small> }</td>
              <td>{{ nombreModalidad[s.modalidad] }}</td>
              <td><span class="est" [class]="claseSesion(s.estado)">{{ nombreEstado[s.estado] }}</span></td>
              <td>@if (s.estado !== 'Programada' && s.estado !== 'Convocada' && s.estado !== 'Cancelada') {
                  <span class="est" [class]="claseActa(s.estadoActa)">{{ nombreActa[s.estadoActa] }}{{ s.asiento ? ' · asiento ' + s.asiento : '' }}</span>
                  @if (s.observacionesPendientes) { <br /><small class="tenue">{{ s.observacionesPendientes }} observación(es) pendiente(s)</small> }
                } @else { <span class="tenue">—</span> }</td>
              <td class="n">{{ s.puntos }}</td>
              <td class="n">{{ s.acuerdos }}</td>
            </tr>
          } @empty { <tr><td colspan="8" class="tenue">{{ cargando() ? 'Cargando…' : 'No hay sesiones con estos filtros.' }}</td></tr> }
        </tbody>
      </table></div>
    </section>

    <dialog #dlg aria-labelledby="tit-ss" style="width:min(38rem, 96vw)">
      <form (submit)="$event.preventDefault(); programar()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-ss">Programar sesión</h2><p>Se crea con el orden del día base (capítulos I y II) y la asistencia de los miembros.</p></div>
          <button class="cerrar" type="button" (click)="cerrar()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          <label class="campo"><span>Órgano</span><select name="org" [ngModel]="pOrgano()" (ngModelChange)="pOrgano.set($event)">
            @for (o of gestionables(); track o.id) { <option [value]="o.id">{{ o.codigo }} · {{ o.nombre }}</option> }</select></label>
          <div class="rejilla r-3">
            <label class="campo"><span>Tipo</span><select name="tipo" [ngModel]="pTipo()" (ngModelChange)="pTipo.set($event)">
              <option value="Ordinaria">Ordinaria</option><option value="Extraordinaria">Extraordinaria</option></select></label>
            <label class="campo"><span>Fecha</span><input type="date" name="fecha" [ngModel]="pFecha()" (ngModelChange)="pFecha.set($event)" /></label>
            <label class="campo"><span>Hora</span><input type="time" name="hora" [ngModel]="pHora()" (ngModelChange)="pHora.set($event)" /></label>
          </div>
          <div class="rejilla r-2">
            <label class="campo"><span>Modalidad</span><select name="mod" [ngModel]="pModalidad()" (ngModelChange)="pModalidad.set($event)">
              <option value="Presencial">Presencial</option><option value="Virtual">Virtual (art. 52.5 LGAP)</option><option value="Hibrida">Híbrida</option></select></label>
            <label class="campo"><span>Número</span><input name="num" maxlength="20" [ngModel]="pNumero()" (ngModelChange)="pNumero.set($event)" placeholder="Automático: 001-{{ anioActual }}" />
              @if (err()['numero']; as e) { <small class="error-campo">{{ e }}</small> } @else { <small class="ayuda">Consecutivo anual de ordinarias y extraordinarias (NTN-006).</small> }</label>
          </div>
          @if (pModalidad() !== 'Virtual') {
            <label class="campo"><span>Lugar</span><input name="lugar" maxlength="300" [ngModel]="pLugar()" (ngModelChange)="pLugar.set($event)" placeholder="Sala de sesiones de la Junta Directiva" />
              @if (err()['lugar']; as e) { <small class="error-campo">{{ e }}</small> }</label>
          }
          @if (pModalidad() !== 'Presencial') {
            <label class="campo"><span>Enlace de la plataforma</span><input name="enl" maxlength="500" [ngModel]="pEnlace()" (ngModelChange)="pEnlace.set($event)" placeholder="https://…" />
              <small class="ayuda">Debe permitir audio, video y datos simultáneos y grabar la sesión (art. 52.5 LGAP).</small></label>
          }
          @if (pTipo() === 'Extraordinaria') {
            <div class="aviso-banda info"><app-icono nombre="info" /><div>La extraordinaria se convoca con al menos <b>24 horas</b> de antelación y con el orden del día; solo se tratan esos asuntos (art. 52 LGAP).</div></div>
          }
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="cerrar()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="enviando()">Programar</button></div>
      </form>
    </dialog>
  `,
})
export class Sesiones {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly avisos = inject(NotificacionesService);
  private readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');

  protected readonly nombreEstado = NOMBRE_ESTADO_SESION;
  protected readonly nombreActa = NOMBRE_ESTADO_ACTA;
  protected readonly nombreModalidad = NOMBRE_MODALIDAD;
  protected readonly estados: EstadoSesion[] = ['Programada', 'Convocada', 'EnCurso', 'Finalizada', 'SinQuorum', 'Cancelada'];
  protected readonly anioActual = new Date().getFullYear();
  protected readonly anios = [this.anioActual + 1, this.anioActual, this.anioActual - 1, this.anioActual - 2, this.anioActual - 3];
  protected readonly h = hora;

  protected readonly sesiones = signal<FilaSesion[]>([]);
  protected readonly organos = signal<OrganoSel[]>([]);
  protected readonly organo = signal('');
  protected readonly anio = signal(String(this.anioActual));
  protected readonly estado = signal('');
  protected readonly cargando = signal(false);
  protected readonly gestionables = computed(() => this.organos().filter((o) => o.gestiona));
  protected readonly kpis: { v: Kpi; t: string }[] = [
    { v: 'proximas', t: 'Próximas (programadas o convocadas)' }, { v: 'redaccion', t: 'Actas en redacción o revisión' },
    { v: 'firma', t: 'Actas aprobadas pendientes de firma' }, { v: 'observaciones', t: 'Con observaciones sin resolver' },
  ];
  /** Filtro rápido de las tarjetas de resumen. */
  protected readonly vista = signal<Kpi | ''>('');
  protected readonly filtradas = computed(() => {
    const v = this.vista();
    return this.sesiones().filter((s) => (!this.estado() || s.estado === this.estado()) && (!v || Sesiones.enKpi(s, v)));
  });

  protected readonly pOrgano = signal(''); protected readonly pTipo = signal<TipoSesion>('Ordinaria'); protected readonly pFecha = signal(hoyLocal());
  protected readonly pHora = signal('14:00'); protected readonly pModalidad = signal<ModalidadSesion>('Presencial'); protected readonly pLugar = signal('');
  protected readonly pEnlace = signal(''); protected readonly pNumero = signal('');
  protected readonly err = signal<Record<string, string>>({});
  protected readonly enviando = signal(false);

  constructor() { void this.cargar(); }

  protected async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      const params: Record<string, string> = { anio: this.anio() };
      if (this.organo()) params['organoId'] = this.organo();
      const r = await firstValueFrom(this.http.get<{ sesiones: FilaSesion[]; organos: OrganoSel[] }>('/api/acuerdos/sesiones', { params }));
      this.sesiones.set(r.sesiones); this.organos.set(r.organos);
    } catch (e) { this.avisos.error(mensajeError(e)); } finally { this.cargando.set(false); }
  }

  private static enKpi(x: FilaSesion, que: Kpi): boolean {
    switch (que) {
      case 'proximas': return x.estado === 'Programada' || x.estado === 'Convocada';
      case 'redaccion': return x.estadoActa === 'EnRedaccion' || x.estadoActa === 'EnRevision';
      case 'firma': return x.estadoActa === 'Aprobada' && x.estado !== 'Cancelada';
      default: return x.observacionesPendientes > 0;
    }
  }

  protected cuenta(que: Kpi): number {
    const s = this.sesiones();
    return que === 'observaciones' ? s.reduce((n, x) => n + x.observacionesPendientes, 0) : s.filter((x) => Sesiones.enKpi(x, que)).length;
  }

  protected textoKpi(v: Kpi): string { return this.kpis.find((k) => k.v === v)?.t ?? ''; }

  /** Toda la fila abre la sesión (el enlace del código sigue para teclado y lectores de pantalla). */
  protected abrirFila(ev: MouseEvent, id: string): void {
    if ((ev.target as HTMLElement).closest('a, button')) return;
    void this.router.navigate(['/acuerdos/sesiones', id]);
  }

  protected claseSesion(e: EstadoSesion): string {
    return 'est ' + (e === 'EnCurso' ? 'curso' : e === 'Finalizada' ? 'ok' : e === 'Convocada' ? 'aviso' : e === 'Cancelada' || e === 'SinQuorum' ? 'mal' : '');
  }

  protected claseActa(e: EstadoActa): string {
    return 'est ' + (e === 'Asentada' || e === 'Firmada' ? 'ok' : e === 'Aprobada' ? 'curso' : e === 'EnRevision' || e === 'EnRedaccion' ? 'aviso' : '');
  }

  protected abrir(): void {
    this.err.set({}); this.pOrgano.set(this.organo() && this.gestionables().some((o) => o.id === this.organo()) ? this.organo() : this.gestionables()[0]?.id ?? '');
    this.pNumero.set(''); this.dlg()?.nativeElement.showModal();
  }

  protected cerrar(): void { this.dlg()?.nativeElement.close(); }

  protected async programar(): Promise<void> {
    if (!this.pOrgano()) return;
    this.enviando.set(true); this.err.set({});
    try {
      const r = await firstValueFrom(this.http.post<{ id: string; numero: string }>(`/api/acuerdos/organos/${this.pOrgano()}/sesiones/programar`, {
        tipo: this.pTipo(), fecha: this.pFecha(), hora: aHora(this.pHora()), modalidad: this.pModalidad(), lugar: this.pLugar().trim() || null,
        enlaceVirtual: this.pEnlace().trim() || null, numero: this.pNumero().trim() || null,
      }));
      this.avisos.ok(`Sesión ${r.numero} programada.`);
      this.cerrar();
      await this.router.navigate(['/acuerdos/sesiones', r.id]);
    } catch (e) {
      const c = erroresCampo(e);
      if (Object.keys(c).length) this.err.set(c); else this.avisos.error(mensajeError(e));
    } finally { this.enviando.set(false); }
  }
}
