import { Pestanas } from '@shared/pestanas';
import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, inject, signal, viewChild, computed } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { descargarProtegido } from '@core/documentos';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { EtiquetasService } from '@core/etiquetas.service';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Selector } from '@shared/selector';

import { preguntar } from '@shared/pregunta';
type Estado = 'Convocada' | 'Abierta' | 'Cerrada' | 'Anulada';
type Sentido = 'AFavor' | 'EnContra' | 'Abstencion';
interface Miembro { id: string; usuarioId: string; nombre: string; puesto: string | null; cargo: string; secretaria: boolean; activo: boolean; }
interface Candidato { id: string; nombre: string; cargo: string | null; }
interface SesionLista { id: string; codigo: string; tipo: string; fecha: string; lugar: string | null; estado: Estado; puntos: number; presentes: number; }
interface Punto {
  id: string; orden: number; tipo: 'Acta' | 'PropuestaPlazos'; descripcion: string; resultado: string; acuerdo: string | null; aFavor: number; enContra: number; abstenciones: number;
  referencia: string | null; proponente: string | null; miVoto: Sentido | null; votos: { miembro: string; sentido: Sentido; razonamiento: string | null }[];
}
interface Sesion {
  id: string; codigo: string; tipo: string; fecha: string; lugar: string | null; estado: Estado; observaciones: string | null; quorum: number;
  asistencia: { id: string; nombre: string; cargo: string; secretaria: boolean; presente: boolean }[]; miMiembroId: string | null; puedoVotar: boolean; puntos: Punto[];
}
interface Pendientes { actas: { id: string; codigo: string; tipo: string; justificacion: string; expedientes: number; documentos: number }[]; propuestas: { id: string; codigo: string; justificacion: string; series: number }[]; }

const SENTIDO: Record<Sentido, string> = { AFavor: 'A favor', EnContra: 'En contra', Abstencion: 'Abstención' };
const CLASE_ESTADO: Record<Estado, string> = { Convocada: '', Abierta: 'aviso', Cerrada: 'ok', Anulada: 'error' };

/** Comité de selección y eliminación: integrantes, sesiones, asistencia y quórum, votos y acuerdos con minuta. */
@Component({
  selector: 'app-comite',
  imports: [Pestanas, FormsModule, Icono, Vacio, FechaPipe, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Gestión de archivo</div><h1>Comité de selección y eliminación</h1>
        <p>El comité aprueba en sesión las actas de transferencia, conservación y eliminación y los cambios de la tabla de plazos: con quórum, cada punto se aprueba con más votos a favor que en contra.</p></div>
      @if (secretaria) { <button class="btn" type="button" (click)="convocar()"><app-icono nombre="calendar" [tam]="16" />Convocar sesión</button> }
    </div>
    <div class="pestanas" appPestanas="panel-comite" aria-label="Secciones del comité" style="margin-bottom:1rem">
      <button type="button" role="tab" [attr.aria-selected]="pestana() === 'sesiones'" (click)="pestana.set('sesiones')"><app-icono nombre="calendar" [tam]="16" />Sesiones</button>
      <button type="button" role="tab" [attr.aria-selected]="pestana() === 'miembros'" (click)="pestana.set('miembros')"><app-icono nombre="users" [tam]="16" />Integrantes</button>
    </div>

    <div id="panel-comite">
    @if (pestana() === 'sesiones') {
      <div class="rejilla r-lateral-izq">
        <section class="tarjeta">
          <ul class="lista">
            @for (s of sesiones(); track s.id) {
              <li class="con-boton"><button type="button" class="fila-boton" [attr.aria-current]="sel()?.id === s.id" (click)="abrir(s.id)">
                <span class="txt"><b>{{ s.codigo }}</b><small>{{ s.fecha | fecha }} · {{ s.puntos }} punto(s)@if (s.estado !== 'Convocada') { · {{ s.presentes }} presente(s) }</small></span>
                <span [class]="'pastilla ' + clase(s.estado)">{{ s.estado }}</span></button></li>
            } @empty { <li><app-vacio icono="calendar" titulo="Sin sesiones" texto="Convoque una sesión con las actas y propuestas pendientes." /></li> }
          </ul>
        </section>
        <section class="tarjeta">
          @if (sel(); as s) {
            <div class="tarjeta-cab">
              <div><span class="etiqueta">Sesión {{ etq.nombre('tipo_sesion_comite', s.tipo).toLowerCase() }} · {{ s.estado }}</span><h2 style="margin-top:2px">{{ s.codigo }}</h2>
                <small class="tenue">{{ s.fecha | fecha }}@if (s.lugar) { · {{ s.lugar }} } · quórum {{ s.quorum }}</small></div>
              <div class="fila-btn">
                <button class="btn sec chico" type="button" (click)="minuta(s)"><app-icono nombre="file-down" [tam]="14" />Minuta</button>
                @if (secretaria && s.estado === 'Abierta') { <button class="btn chico" type="button" (click)="cerrar(s)"><app-icono nombre="lock" [tam]="14" />Cerrar y adoptar acuerdos</button> }
                @if (secretaria && (s.estado === 'Convocada' || s.estado === 'Abierta')) { <button class="btn fantasma chico" type="button" (click)="anular(s)">Anular</button> }
              </div>
            </div>
            <div class="tarjeta-cab"><h3 style="font-size:.95rem">Asistencia ({{ presentes(s) }} de {{ s.asistencia.length }})</h3>
              @if (secretaria && (s.estado === 'Convocada' || s.estado === 'Abierta')) {
                <button class="btn sec chico" type="button" (click)="registrarAsistencia(s)"><app-icono nombre="check" [tam]="14" />{{ s.estado === 'Convocada' ? 'Abrir la sesión' : 'Actualizar asistencia' }}</button> }</div>
            <ul class="lista" style="margin-bottom:1rem">
              @for (a of s.asistencia; track a.id) {
                <li><label class="interruptor pequeno">
                  <input type="checkbox" [checked]="marcados().has(a.id)" (change)="marcar(a.id, $any($event.target).checked)" [disabled]="!secretaria || s.estado === 'Cerrada' || s.estado === 'Anulada'" />
                  <span>{{ a.nombre }} <small class="tenue">— {{ a.cargo }}</small></span></label></li>
              }
            </ul>
            @if (presentes(s) < s.quorum && s.estado === 'Abierta') {
              <div class="aviso-banda aviso pequeno" style="margin-bottom:1rem"><app-icono nombre="triangle-alert" /><div>No hay quórum: si se cierra así, los puntos quedan pendientes para otra sesión.</div></div> }
            <div class="tarjeta-cab"><h3 style="font-size:.95rem">Agenda</h3></div>
            @for (p of s.puntos; track p.id) {
              <article class="tarjeta" style="margin-bottom:.8rem">
                <div class="fila-entre" style="gap:.6rem;align-items:flex-start">
                  <div><b>{{ p.orden }}. {{ p.descripcion }}</b>
                    <br /><small class="tenue">{{ p.aFavor }} a favor · {{ p.enContra }} en contra · {{ p.abstenciones }} abstención(es)@if (p.acuerdo) { · acuerdo <b>{{ p.acuerdo }}</b> }</small></div>
                  @if (p.resultado !== 'Pendiente') { <span [class]="'pastilla ' + (p.resultado === 'Aprobado' ? 'ok' : p.resultado === 'Rechazado' ? 'error' : 'aviso')">{{ p.resultado === 'SinQuorum' ? 'Sin quórum' : p.resultado }}</span> }
                </div>
                @if (s.puedoVotar) {
                  <div class="fila-btn" style="margin-top:.6rem">
                    @for (v of sentidos; track v) {
                      <button type="button" class="btn chico" [class.sec]="p.miVoto !== v" (click)="votar(s, p, v)"
                        [disabled]="v !== 'Abstencion' && p.proponente === yo()" [title]="v !== 'Abstencion' && p.proponente === yo() ? 'Usted propuso este punto: solo puede abstenerse' : ''">{{ sentido(v) }}</button> }
                  </div>
                }
                @if (p.votos.length) {
                  <ul class="lista" style="margin-top:.4rem">
                    @for (v of p.votos; track v.miembro) { <li class="pequeno"><b>{{ v.miembro }}</b>: {{ sentido(v.sentido) }}@if (v.razonamiento) { — {{ v.razonamiento }} }</li> }
                  </ul>
                }
              </article>
            }
            @if (s.observaciones) { <p class="tenue"><b>Observaciones:</b> {{ s.observaciones }}</p> }
          } @else { <app-vacio icono="calendar" titulo="Elija una sesión" texto="Verá la asistencia, la agenda, los votos y los acuerdos." /> }
        </section>
      </div>
    } @else {
      <section class="tarjeta">
        @if (secretaria) {
          <div class="fila-form" style="align-items:end;margin-bottom:1rem">
            <label class="campo" style="flex:2"><span>Personas</span>
              <app-selector multiple [opciones]="optCandidatos()" placeholder="Busque y elija una o varias personas" vacio="No hay más personas con ese permiso."
                [ngModel]="nuevoUsuario()" (ngModelChange)="nuevoUsuario.set($event)" />
              <small class="ayuda">Personas con el permiso «Aprobar disposición».</small></label>
            <label class="campo"><span>Cargo en el comité</span><input maxlength="80" [ngModel]="nuevoCargo()" (ngModelChange)="nuevoCargo.set($event)" placeholder="Presidencia, Integrante…" /></label>
            <button class="btn" type="button" (click)="agregarMiembro()" [disabled]="!nuevoUsuario().length || !nuevoCargo().trim()"><app-icono nombre="user-plus" [tam]="16" />Agregar{{ nuevoUsuario().length > 1 ? ' ' + nuevoUsuario().length : '' }}</button>
          </div>
        }
        <div class="tabla-envoltura"><table class="tabla">
          <thead><tr><th>Integrante</th><th>Cargo</th><th>Estado</th>@if (secretaria) { <th><span class="sr">Acciones</span></th> }</tr></thead>
          <tbody>
            @for (m of miembros(); track m.id) {
              <tr><td><b>{{ m.nombre }}</b>@if (m.puesto) { <br /><small class="tenue">{{ m.puesto }}</small> }</td><td>{{ m.cargo }}</td>
                <td>@if (m.activo) { <span class="pastilla ok">Activo</span> } @else { <span class="pastilla">De baja</span> }</td>
                @if (secretaria) { <td><button class="btn fantasma chico" type="button" (click)="alternarMiembro(m)">{{ m.activo ? 'Dar de baja' : 'Reactivar' }}</button></td> }</tr>
            } @empty { <tr><td colspan="4"><app-vacio icono="users" titulo="El comité no tiene integrantes" /></td></tr> }
          </tbody>
        </table></div>
      </section>
    }
    </div>

    <dialog #dlgConvocar aria-labelledby="tit-conv">
      <form (ngSubmit)="guardarSesion()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-conv">Convocar sesión</h2><p>Elija los puntos de la agenda: actas por aprobar y propuestas de tabla de plazos.</p></div>
          <button class="cerrar" type="button" (click)="dlgConvocar.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          <div class="rejilla-campos">
            <label class="campo"><span>Tipo</span><select name="tipo" [ngModel]="tipo()" (ngModelChange)="tipo.set($event)">@for (t of tiposSesion(); track t) { <option [value]="t">{{ etq.nombre('tipo_sesion_comite', t) }}</option> }</select></label>
            <label class="campo"><span>Fecha y hora</span><input name="fecha" type="datetime-local" [ngModel]="fecha()" (ngModelChange)="fecha.set($event)" /></label>
            <label class="campo"><span>Lugar</span><input name="lugar" maxlength="200" [ngModel]="lugar()" (ngModelChange)="lugar.set($event)" /></label>
          </div>
          @if (pend(); as p) {
            <h3 style="font-size:.95rem;margin:.6rem 0 .3rem">Actas por aprobar</h3>
            @for (a of p.actas; track a.id) {
              <label class="interruptor pequeno" style="display:flex;margin-bottom:.3rem"><input type="checkbox" [checked]="agenda().has(a.id)" (change)="alternar(a.id, $any($event.target).checked)" />
                <span><b>{{ a.codigo }}</b> ({{ a.tipo }}, {{ a.expedientes }} exp.) — {{ a.justificacion }}</span></label>
            } @empty { <p class="tenue pequeno">No hay actas pendientes.</p> }
            <h3 style="font-size:.95rem;margin:.6rem 0 .3rem">Propuestas de tabla de plazos</h3>
            @for (x of p.propuestas; track x.id) {
              <label class="interruptor pequeno" style="display:flex;margin-bottom:.3rem"><input type="checkbox" [checked]="agenda().has(x.id)" (change)="alternar(x.id, $any($event.target).checked)" />
                <span><b>{{ x.codigo }}</b> ({{ x.series }} serie(s)) — {{ x.justificacion }}</span></label>
            } @empty { <p class="tenue pequeno">No hay propuestas en revisión.</p> }
          }
          @if (error()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlgConvocar.close()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="!agenda().size || ocupado()"><app-icono nombre="send" [tam]="16" />Convocar</button></div>
      </form>
    </dialog>
  `,
})
export class Comite {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly sesionSrv = inject(SesionService);
  protected readonly secretaria = this.sesionSrv.tiene('comite.secretaria');
  protected readonly sentidos: Sentido[] = ['AFavor', 'EnContra', 'Abstencion'];
  protected readonly dlgConvocar = viewChild<ElementRef<HTMLDialogElement>>('dlgConvocar');
  protected readonly yo = () => this.sesionSrv.usuario()?.id;

  protected readonly pestana = signal<'sesiones' | 'miembros'>('sesiones');
  protected readonly sesiones = signal<SesionLista[]>([]);
  protected readonly sel = signal<Sesion | null>(null);
  protected readonly marcados = signal(new Set<string>());
  protected readonly miembros = signal<Miembro[]>([]);
  protected readonly candidatos = signal<Candidato[]>([]);
  protected readonly nuevoUsuario = signal<string[]>([]);
  protected readonly optCandidatos = computed(() => this.candidatos().filter((c) => !this.miembros().some((m) => m.activo && m.usuarioId === c.id)).map((c) => ({ id: c.id, etiqueta: c.nombre, detalle: c.cargo, icono: 'circle-user' })));
  protected readonly nuevoCargo = signal('Integrante');
  protected readonly pend = signal<Pendientes | null>(null);
  protected readonly agenda = signal(new Set<string>());
  protected readonly etq = inject(EtiquetasService).usar('tipo_sesion_comite');
  protected readonly tiposSesion = computed(() => this.etq.codigos('tipo_sesion_comite', ['Ordinaria', 'Extraordinaria'], this.tipo()));
  protected readonly tipo = signal('Ordinaria');
  protected readonly fecha = signal('');
  protected readonly lugar = signal('');
  protected readonly error = signal('');
  protected readonly ocupado = signal(false);

  protected sentido = (s: Sentido) => SENTIDO[s];
  protected clase = (e: Estado) => CLASE_ESTADO[e];
  protected presentes = (s: Sesion) => s.asistencia.filter((a) => this.marcados().has(a.id)).length;

  constructor() {
    void this.cargar();
    void this.cargarMiembros();
  }

  private async cargar(): Promise<void> {
    try {
      this.sesiones.set(await firstValueFrom(this.http.get<SesionLista[]>('/api/comite/sesiones')));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  private async cargarMiembros(): Promise<void> {
    try {
      this.miembros.set(await firstValueFrom(this.http.get<Miembro[]>('/api/comite/miembros')));
      if (this.secretaria) this.candidatos.set(await firstValueFrom(this.http.get<Candidato[]>('/api/comite/candidatos')));
    } catch {
      /* sin permiso para listar */
    }
  }

  protected async abrir(id: string): Promise<void> {
    try {
      const s = await firstValueFrom(this.http.get<Sesion>(`/api/comite/sesiones/${id}`));
      this.sel.set(s);
      this.marcados.set(new Set(s.asistencia.filter((a) => a.presente).map((a) => a.id)));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected marcar(id: string, si: boolean): void {
    this.marcados.update((m) => { const c = new Set(m); if (si) c.add(id); else c.delete(id); return c; });
  }

  protected async registrarAsistencia(s: Sesion): Promise<void> {
    await this.accion(() => this.http.post(`/api/comite/sesiones/${s.id}/abrir`, { presentes: [...this.marcados()] }),
      s.estado === 'Convocada' ? 'Sesión abierta: los integrantes presentes ya pueden votar.' : 'Asistencia actualizada.', s.id);
  }

  protected async votar(s: Sesion, p: Punto, v: Sentido): Promise<void> {
    const razon = v === 'AFavor' ? '' : (prompt(`Razonamiento de su voto (${SENTIDO[v].toLowerCase()}, opcional):`) ?? null);
    if (razon === null) return;
    await this.accion(() => this.http.post(`/api/comite/sesiones/${s.id}/puntos/${p.id}/voto`, { sentido: v, razonamiento: razon || null }), 'Voto registrado.', s.id);
  }

  protected async cerrar(s: Sesion): Promise<void> {
    if (!await preguntar(`¿Cerrar ${s.codigo} y adoptar los acuerdos? Con quórum, cada punto queda aprobado o rechazado según los votos.`)) return;
    const obs = prompt('Observaciones de la sesión (opcional):') ?? '';
    await this.accion(() => this.http.post(`/api/comite/sesiones/${s.id}/cerrar`, { observaciones: obs || null }), 'Sesión cerrada: los acuerdos ya se aplicaron.', s.id);
  }

  protected async anular(s: Sesion): Promise<void> {
    const motivo = prompt('Motivo de la anulación (mínimo 10 caracteres):');
    if (motivo === null) return;
    await this.accion(() => this.http.post(`/api/comite/sesiones/${s.id}/anular`, { motivo }), 'Sesión anulada: sus puntos vuelven a quedar pendientes.', s.id);
  }

  protected async minuta(s: Sesion): Promise<void> {
    try {
      await descargarProtegido(this.http, `/api/comite/sesiones/${s.id}/minuta`, `minuta-${s.codigo}.pdf`);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async convocar(): Promise<void> {
    this.error.set('');
    this.agenda.set(new Set());
    const d = new Date(Date.now() + 86400000);
    d.setMinutes(d.getMinutes() - d.getTimezoneOffset());
    this.fecha.set(d.toISOString().slice(0, 16));
    try {
      this.pend.set(await firstValueFrom(this.http.get<Pendientes>('/api/comite/pendientes')));
      this.dlgConvocar()?.nativeElement.showModal();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected alternar(id: string, si: boolean): void {
    this.agenda.update((m) => { const c = new Set(m); if (si) c.add(id); else c.delete(id); return c; });
  }

  protected async guardarSesion(): Promise<void> {
    const p = this.pend();
    if (!p) return;
    this.ocupado.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ id: string; codigo: string }>('/api/comite/sesiones', {
        tipo: this.tipo(), fecha: new Date(this.fecha()).toISOString(), lugar: this.lugar().trim() || null,
        actas: p.actas.filter((a) => this.agenda().has(a.id)).map((a) => a.id), propuestas: p.propuestas.filter((x) => this.agenda().has(x.id)).map((x) => x.id),
      }));
      this.dlgConvocar()?.nativeElement.close();
      this.avisos.ok(`Sesión ${r.codigo} convocada; se avisó a los integrantes.`);
      await this.cargar();
      await this.abrir(r.id);
    } catch (e) {
      const c = erroresCampo(e);
      this.error.set(Object.values(c)[0] ?? mensajeError(e));
    } finally {
      this.ocupado.set(false);
    }
  }

  protected async agregarMiembro(): Promise<void> {
    const ids = this.nuevoUsuario();
    const fallidos: string[] = [];
    for (const usuarioId of ids) {
      try {
        await firstValueFrom(this.http.post('/api/comite/miembros', { usuarioId, cargo: this.nuevoCargo().trim(), secretaria: false }));
      } catch (e) {
        fallidos.push(usuarioId);
        this.avisos.error(Object.values(erroresCampo(e))[0] ?? mensajeError(e));
      }
    }
    this.nuevoUsuario.set(fallidos);
    if (ids.length > fallidos.length) this.avisos.ok(ids.length - fallidos.length === 1 ? 'Integrante agregado.' : `${ids.length - fallidos.length} integrantes agregados.`);
    await this.cargarMiembros();
  }

  protected async alternarMiembro(m: Miembro): Promise<void> {
    try {
      await firstValueFrom(this.http.put(`/api/comite/miembros/${m.id}`, { cargo: m.cargo, secretaria: m.secretaria, activo: !m.activo }));
      await this.cargarMiembros();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  private async accion(llamada: () => ReturnType<HttpClient['post']>, ok: string, abrir: string): Promise<void> {
    try {
      await firstValueFrom(llamada());
      this.avisos.ok(ok);
      await this.cargar();
      await this.abrir(abrir);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }
}
