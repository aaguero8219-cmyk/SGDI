import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { Icono } from '@shared/icono';
import { Asistente, Punto } from './actas-modelo';

import { preguntar } from '@shared/pregunta';
type Estado = 'Pendiente' | 'Procesando' | 'Lista' | 'Error' | 'Incorporada';
type Proveedor = 'AzureSpeech' | 'AzureOpenAI' | 'ServidorPropio';

interface Grabacion { documentoId: string; codigo: string; titulo: string; archivo: string | null; tipoContenido: string | null; tamano: number | null; permitido: boolean }
interface Transcripcion {
  id: string; documentoId: string; proveedor: Proveedor; estado: Estado; error: string | null; intentos: number; duracionSegundos: number | null;
  creadoEn: string; iniciadoEn: string | null; terminadoEn: string | null; conPropuesta: boolean;
}
interface Resumen {
  configurado: boolean; proveedor: Proveedor; maximoMb: number; ia: boolean; redactable: boolean; formatos: string[];
  grabaciones: Grabacion[]; transcripciones: Transcripcion[];
}
interface AsistenteIa { usuarioId: string | null; nombre: string; cargo: string | null }
interface Voz { hablante: string; turnos: number; asignado: AsistenteIa | null; muestra: string }
interface TurnoApi { indice: number; inicio: number; marca: string; hablante: string; texto: string; puntoId: string | null }
interface Detalle { id: string; estado: Estado; porIa: boolean; duracionSegundos: number | null; voces: Voz[]; turnos: TurnoApi[] }

/** Lo que la Secretaría decide para cada voz: un asistente de la sesión, otra persona (nombre libre) o sin identificar. */
interface Asignacion { valor: string; nombre: string }

const PROVEEDOR: Record<Proveedor, string> = { AzureSpeech: 'Azure AI Speech', AzureOpenAI: 'Azure OpenAI', ServidorPropio: 'servidor propio (Whisper)' };
const ESTADO: Record<Estado, [string, string]> = {
  Pendiente: ['En cola', 'aviso'], Procesando: ['Transcribiendo…', 'aviso'], Lista: ['Lista para revisar', 'ok'], Error: ['Falló', 'error'], Incorporada: ['Agregada al acta', ''],
};

/**
 * Del audio al acta: se sube la grabación de la sesión, el servicio configurado la transcribe separando las voces, la IA
 * propone quién es cada voz y en qué artículo va cada turno, y la Secretaría lo revisa antes de agregarlo como intervenciones.
 */
@Component({
  selector: 'app-transcripcion-sesion',
  imports: [FormsModule, RouterLink, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="tarjeta" style="margin-bottom:1rem">
      <div class="tarjeta-cab">
        <div><h2><app-icono nombre="captions" [tam]="18" /> Transcripción de la grabación</h2>
          <p>Para redactar el acta después de la sesión: suba el audio, se transcribe separando las voces y se propone quién habló y en qué artículo.
            Usted revisa y corrige antes de agregarlo como intervenciones; luego depura la redacción, circula el borrador y el órgano lo aprueba en la siguiente sesión.</p></div>
        @if (r()?.redactable) {
          <label class="btn sec chico" [class.deshabilitado]="subiendo()"><app-icono nombre="upload" [tam]="14" />{{ subiendo() ? 'Subiendo… ' + progreso() + ' %' : 'Subir grabación' }}
            <input type="file" hidden [attr.accept]="aceptar()" [disabled]="subiendo()" (change)="subir($event)" /></label>
        }
      </div>

      @if (actaEnWord()) {
        <div class="aviso-banda aviso" style="margin-bottom:.6rem"><app-icono nombre="triangle-alert" /><div>El acta ya está en Word: las intervenciones que agregue desde la
          transcripción quedan en los artículos pero no pasan solas al Word. Conviene transcribir antes de pasar a Word, o usar «Volver a generar» (se pierde lo editado en Word).</div></div>
      } @else if (circulada()) {
        <div class="aviso-banda aviso" style="margin-bottom:.6rem"><app-icono nombre="triangle-alert" /><div>El borrador ya se circuló a los miembros: lo que agregue cambia el
          texto que están revisando. Avíseles o vuelva a circularlo.</div></div>
      }
      @if (r(); as x) {
        @if (!x.configurado) {
          <div class="aviso-banda info"><app-icono nombre="info" /><div>La transcripción automática no está configurada. Quien administra el sistema la activa en
            <a routerLink="/integraciones">Integraciones › Transcripción de audio</a> (Azure AI Speech, Azure OpenAI o un servidor propio). La grabación se puede subir igual y queda en el expediente.</div></div>
        } @else {
          <p class="tenue" style="font-size:.8rem;margin:0 0 .6rem">Servicio: {{ proveedor[x.proveedor] }} · hasta {{ x.maximoMb }} MB por archivo
            {{ x.ia ? '· la IA propone voces y artículos' : '· sin IA: las voces y los artículos se asignan a mano' }}.</p>
        }

        @if (x.grabaciones.length === 0) {
          <p class="tenue" style="margin:.4rem 0">Aún no hay grabación en el expediente de la sesión. Formatos: {{ x.formatos.join(', ') }}.</p>
        } @else {
          <ul class="tr-lista">
            @for (g of x.grabaciones; track g.documentoId) {
              <li>
                <div class="tr-info"><b>{{ g.codigo }}</b> {{ g.archivo || g.titulo }} @if (g.tamano) { <small class="tenue">· {{ mb(g.tamano) }}</small> }</div>
                <div class="fila-btn">
                  @for (t of transcripcionesDe(g.documentoId); track t.id) {
                    <span class="pastilla {{ estado[t.estado][1] }}">{{ estado[t.estado][0] }}</span>
                    @switch (t.estado) {
                      @case ('Lista') { <button type="button" class="btn chico" (click)="abrir(t.id)"><app-icono nombre="list-checks" [tam]="14" />{{ abierta() === t.id ? 'Revisando' : 'Revisar' }}</button> }
                      @case ('Error') {
                        <button type="button" class="btn sec chico" [disabled]="ocupado()" (click)="reintentar(t.id)"><app-icono nombre="refresh-cw" [tam]="14" />Reintentar</button>
                      }
                    }
                    @if (t.estado !== 'Procesando') {
                      <button type="button" class="btn fantasma chico" [disabled]="ocupado()" title="Descartar esta transcripción (la grabación sigue en el expediente)"
                        (click)="descartar(t.id)"><app-icono nombre="x" [tam]="14" /></button>
                    }
                  } @empty {
                    @if (x.configurado && x.redactable) {
                      @if (g.permitido) {
                        <button type="button" class="btn sec chico" [disabled]="ocupado()" (click)="transcribir(g.documentoId)"><app-icono nombre="captions" [tam]="14" />Transcribir</button>
                      } @else {
                        <span class="pastilla aviso" title="Lo confidencial o restringido no se envía a servicios externos">Confidencial: solo con servidor propio</span>
                      }
                    }
                  }
                </div>
                @for (t of transcripcionesDe(g.documentoId); track t.id) {
                  @if (t.estado === 'Error' && t.error) { <div class="tr-error"><app-icono nombre="circle-alert" [tam]="14" /> {{ t.error }}</div> }
                  @if (t.estado === 'Pendiente' || t.estado === 'Procesando') {
                    <div class="tenue tr-nota">Una sesión de dos horas tarda unos minutos. Puede seguir trabajando: se le avisará al terminar.</div>
                  }
                }
              </li>
            }
          </ul>
        }
      }

      @if (det(); as dd) {
        <div class="tr-revision">
          <div class="tarjeta-cab" style="margin:0 0 .6rem">
            <div><h3>Revisión{{ dd.duracionSegundos ? ' · ' + duracion(dd.duracionSegundos) + ' de audio' : '' }}</h3>
              <p>{{ dd.turnos.length }} turnos de palabra · {{ asignados() }} irán al acta · {{ dd.turnos.length - asignados() }} sin artículo (no se agregan)</p></div>
            <div class="fila-btn">
              @if (r()?.ia) {
                <button type="button" class="btn sec chico" [disabled]="ocupado()" (click)="ordenar()"><app-icono nombre="sparkles" [tam]="14" />{{ dd.porIa ? 'Volver a proponer con IA' : 'Proponer con IA' }}</button>
              }
              <button type="button" class="btn fantasma chico" (click)="cerrar()">Cerrar</button>
            </div>
          </div>
          @if (dd.porIa) {
            <div class="aviso-banda info" style="margin-bottom:.8rem"><app-icono nombre="sparkles" /><div>Las voces y los artículos los propuso la IA. Revíselos: la transcripción automática puede
              equivocarse en nombres y palabras, y el acta debe ser fiel a lo dicho (art. 56.2 LGAP). La grabación queda en el expediente para cotejar.</div></div>
          }

          <h4 class="tr-sub">¿Quién es cada voz?</h4>
          <div class="tr-voces">
            @for (v of dd.voces; track v.hablante) {
              <div class="tr-voz">
                <div><b>Voz {{ v.hablante }}</b> <small class="tenue">· {{ v.turnos }} turno(s)</small><p class="tr-muestra">«{{ v.muestra }}»</p></div>
                <select [attr.aria-label]="'Persona de la voz ' + v.hablante" [ngModel]="voces()[v.hablante]?.valor ?? ''" (ngModelChange)="asignarVoz(v.hablante, $event)">
                  <option value="">Sin identificar</option>
                  @for (a of presentes(); track $index) { <option [value]="'a' + $index">{{ a.nombre }}{{ a.cargo ? ' (' + a.cargo + ')' : '' }}</option> }
                  <option value="otro">Otra persona…</option>
                </select>
                @if (voces()[v.hablante]?.valor === 'otro') {
                  <input maxlength="200" placeholder="Nombre y cargo" [attr.aria-label]="'Nombre de la voz ' + v.hablante" [ngModel]="voces()[v.hablante]?.nombre ?? ''"
                    (ngModelChange)="nombrarVoz(v.hablante, $event)" />
                }
              </div>
            }
          </div>

          <h4 class="tr-sub">Turnos de palabra</h4>
          <p class="tenue" style="font-size:.8rem;margin:0 0 .5rem">Al cambiar el artículo de un turno, cambian también los siguientes que estaban en el mismo artículo. Haga clic en un texto para corregirlo.</p>
          <ol class="tr-turnos">
            @for (t of turnos(); track t.indice) {
              <li [class.fuera]="!t.puntoId">
                <div class="tr-cab">
                  <span class="tr-marca">{{ t.marca }}</span>
                  <b>{{ orador(t.hablante) }}</b>
                  <select [attr.aria-label]="'Artículo del turno ' + (t.indice + 1)" [ngModel]="t.puntoId ?? ''" (ngModelChange)="asignarPunto(t.indice, $event)">
                    <option value="">— No agregar —</option>
                    @for (p of puntosActivos(); track p.id) { <option [value]="p.id">Art. {{ p.numero }}. {{ p.titulo }}</option> }
                  </select>
                </div>
                @if (editando() === t.indice) {
                  <textarea rows="4" maxlength="50000" [attr.aria-label]="'Texto del turno ' + (t.indice + 1)" [ngModel]="t.texto" (ngModelChange)="corregir(t.indice, $event)"
                    (blur)="editando.set(null)"></textarea>
                } @else {
                  <p class="tr-texto" tabindex="0" role="button" (click)="editando.set(t.indice)" (keydown.enter)="editando.set(t.indice)">{{ t.texto }}</p>
                }
              </li>
            }
          </ol>
          <div class="fila-btn" style="justify-content:flex-end;margin-top:.8rem">
            <button type="button" class="btn" [disabled]="ocupado() || asignados() === 0 || !r()?.redactable" (click)="incorporar()">
              <app-icono nombre="check" [tam]="16" />Agregar {{ asignados() }} intervenciones al acta</button>
          </div>
        </div>
      }
    </section>
  `,
  styles: `
    h2 { display: flex; align-items: center; gap: .4rem; }
    .deshabilitado { opacity: .6; pointer-events: none; }
    .tr-lista { list-style: none; margin: 0; padding: 0; display: grid; gap: .5rem; }
    .tr-lista > li { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: .4rem .8rem; padding: .6rem .8rem; border: 1px solid var(--borde-suave); border-radius: var(--r-md, 10px); }
    .tr-info { min-width: 0; overflow-wrap: anywhere; }
    .tr-error, .tr-nota { flex-basis: 100%; font-size: .8rem; }
    .tr-error { color: var(--error); display: flex; gap: .35rem; align-items: flex-start; }
    .tr-revision { margin-top: 1.1rem; padding-top: 1rem; border-top: 1px solid var(--borde-suave); }
    .tr-sub { margin: .9rem 0 .5rem; font-size: .85rem; }
    .tr-voces { display: grid; gap: .5rem; grid-template-columns: repeat(auto-fill, minmax(min(100%, 340px), 1fr)); }
    .tr-voz { display: grid; gap: .4rem; padding: .6rem .7rem; border: 1px solid var(--borde-suave); border-radius: var(--r-md, 10px); background: var(--sup-1, transparent); }
    .tr-muestra { margin: .2rem 0 0; font-size: .8rem; color: var(--texto-suave); font-style: italic; }
    .tr-turnos { list-style: none; margin: 0; padding: 0; display: grid; gap: .35rem; max-height: 70vh; overflow: auto; }
    .tr-turnos > li { padding: .5rem .6rem; border-left: 3px solid var(--azul); background: var(--sup-2); border-radius: 6px; }
    .tr-turnos > li.fuera { border-left-color: var(--borde-campo); opacity: .7; }
    .tr-cab { display: flex; flex-wrap: wrap; align-items: center; gap: .3rem .6rem; font-size: .82rem; }
    .tr-cab select { margin-left: auto; max-width: min(100%, 320px); font-size: .8rem; min-height: 30px; }
    .tr-marca { font-variant-numeric: tabular-nums; color: var(--texto-tenue); font-size: .75rem; }
    .tr-texto { margin: .3rem 0 0; font-size: .875rem; white-space: pre-wrap; cursor: text; }
    .tr-texto:hover, .tr-texto:focus-visible { outline: 1px dashed var(--borde-campo); outline-offset: 2px; }
    textarea { width: 100%; margin-top: .3rem; }
    @media (max-width: 640px) { .tr-cab select { margin-left: 0; max-width: 100%; width: 100%; } }
  `,
})
export class TranscripcionSesion {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);

  readonly sesionId = input.required<string>();
  readonly puntos = input.required<Punto[]>();
  readonly asistentes = input.required<Asistente[]>();
  /** El acta ya se depura en Word: lo agregado no pasa solo al documento. */
  readonly actaEnWord = input(false);
  /** El borrador ya se circuló a los miembros para observaciones. */
  readonly circulada = input(false);
  /** Se agregaron intervenciones: la ficha se recarga. */
  readonly incorporado = output<void>();

  protected readonly proveedor = PROVEEDOR;
  protected readonly estado = ESTADO;
  protected readonly r = signal<Resumen | null>(null);
  protected readonly det = signal<Detalle | null>(null);
  protected readonly abierta = signal<string | null>(null);
  protected readonly turnos = signal<TurnoApi[]>([]);
  protected readonly voces = signal<Record<string, Asignacion>>({});
  protected readonly editando = signal<number | null>(null);
  protected readonly ocupado = signal(false);
  protected readonly subiendo = signal(false);
  protected readonly progreso = signal(0);

  protected readonly presentes = computed(() => this.asistentes().filter((a) => a.estado === 'Presente'));
  protected readonly puntosActivos = computed(() => this.puntos().filter((p) => p.estado !== 'Retirado'));
  protected readonly asignados = computed(() => this.turnos().filter((t) => t.puntoId).length);
  protected readonly aceptar = computed(() => (this.r()?.formatos ?? []).join(',') || 'audio/*,video/mp4');

  private temporizador: ReturnType<typeof setTimeout> | null = null;
  private get base(): string { return `/api/acuerdos/sesiones/${this.sesionId()}`; }

  constructor() {
    effect(() => { this.sesionId(); untracked(() => { this.cerrar(); void this.cargar(); }); });
    inject(DestroyRef).onDestroy(() => { if (this.temporizador) clearTimeout(this.temporizador); });
  }

  protected transcripcionesDe(doc: string): Transcripcion[] { return (this.r()?.transcripciones ?? []).filter((t) => t.documentoId === doc); }
  protected mb(b: number): string { return b >= 1048576 ? `${(b / 1048576).toFixed(1)} MB` : `${Math.max(1, Math.round(b / 1024))} KB`; }
  protected duracion(s: number): string { const h = Math.floor(s / 3600), m = Math.round((s % 3600) / 60); return h ? `${h} h ${m} min` : `${m} min`; }

  private async cargar(): Promise<void> {
    if (this.temporizador) { clearTimeout(this.temporizador); this.temporizador = null; }
    try {
      const r = await firstValueFrom(this.http.get<Resumen>(`${this.base}/transcripciones`));
      this.r.set(r);
      // Mientras haya algo en proceso se consulta cada 15 segundos.
      if (r.transcripciones.some((t) => t.estado === 'Pendiente' || t.estado === 'Procesando')) this.temporizador = setTimeout(() => void this.cargar(), 15000);
      const abierta = this.abierta();
      if (abierta && r.transcripciones.find((t) => t.id === abierta)?.estado !== 'Lista') this.cerrar();
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  private async hacer(f: () => Promise<unknown>, ok?: string): Promise<boolean> {
    this.ocupado.set(true);
    try { await f(); if (ok) this.avisos.ok(ok); return true; } catch (e) { this.avisos.error(mensajeError(e)); return false; } finally { this.ocupado.set(false); }
  }

  protected subir(ev: Event): void {
    const el = ev.target as HTMLInputElement;
    const f = el.files?.[0];
    el.value = '';
    if (!f) return;
    if (f.size > 500 * 1048576) { this.avisos.error('La grabación supera los 500 MB: divídala o comprímala (MP3 mono de 64 kbps alcanza para la voz).'); return; }
    const fd = new FormData();
    fd.append('archivo', f);
    this.subiendo.set(true); this.progreso.set(0);
    this.http.post<{ codigo: string; transcripcionId: string | null }>(`${this.base}/grabacion`, fd, { reportProgress: true, observe: 'events' }).subscribe({
      next: (e) => {
        if (e.type === 1 && e.total) this.progreso.set(Math.round((100 * e.loaded) / e.total));
        if (e.type === 4) {
          const b = e.body!;
          this.avisos.ok(b.transcripcionId ? `Grabación ${b.codigo} agregada al expediente; se está transcribiendo.` : `Grabación ${b.codigo} agregada al expediente.`);
          void this.cargar();
        }
      },
      error: (err) => { this.avisos.error(mensajeError(err)); this.subiendo.set(false); },
      complete: () => this.subiendo.set(false),
    });
  }

  protected transcribir(doc: string): void {
    void this.hacer(async () => { await firstValueFrom(this.http.post(`${this.base}/transcripciones`, { documentoId: doc })); await this.cargar(); },
      'Se está transcribiendo la grabación; se le avisará al terminar.');
  }

  protected reintentar(id: string): void {
    void this.hacer(async () => { await firstValueFrom(this.http.post(`${this.base}/transcripciones/${id}/reintentar`, {})); await this.cargar(); });
  }

  protected async descartar(id: string): Promise<void> {
    if (!await preguntar('¿Descartar esta transcripción? Las intervenciones ya agregadas al acta no se tocan y la grabación sigue en el expediente.')) return;
    void this.hacer(async () => {
      await firstValueFrom(this.http.delete(`${this.base}/transcripciones/${id}`));
      if (this.abierta() === id) this.cerrar();
      await this.cargar();
    });
  }

  protected abrir(id: string): void {
    if (this.abierta() === id) return;
    void this.hacer(async () => {
      const d = await firstValueFrom(this.http.get<Detalle>(`${this.base}/transcripciones/${id}`));
      this.abierta.set(id);
      this.aplicar(d);
    });
  }

  protected cerrar(): void { this.abierta.set(null); this.det.set(null); this.turnos.set([]); this.voces.set({}); this.editando.set(null); }

  /** Toma la propuesta del servidor: cada voz con el asistente presente que coincide (por usuario o por nombre). */
  private aplicar(d: Detalle): void {
    this.det.set(d);
    this.turnos.set(d.turnos.map((t) => ({ ...t })));
    const presentes = this.presentes();
    const voces: Record<string, Asignacion> = {};
    for (const v of d.voces) {
      const a = v.asignado;
      if (!a) continue;
      const i = presentes.findIndex((p) => (a.usuarioId && p.usuarioId === a.usuarioId) || p.nombre.trim().toLowerCase() === a.nombre.trim().toLowerCase());
      voces[v.hablante] = i >= 0 ? { valor: 'a' + i, nombre: presentes[i].nombre } : { valor: 'otro', nombre: a.nombre };
    }
    this.voces.set(voces);
  }

  protected async ordenar(): Promise<void> {
    const id = this.abierta();
    if (!id) return;
    if (this.asignados() > 0 && !await preguntar('¿Proponer de nuevo las voces y los artículos? La IA rehace la propuesta y se pierde lo que asignó a mano (no las correcciones de texto).', { aceptar: 'Proponer de nuevo' })) return;
    const textos = new Map(this.turnos().map((t) => [t.indice, t.texto]));
    void this.hacer(async () => {
      await firstValueFrom(this.http.post(`${this.base}/transcripciones/${id}/ordenar`, {}));
      const d = await firstValueFrom(this.http.get<Detalle>(`${this.base}/transcripciones/${id}`));
      this.aplicar({ ...d, turnos: d.turnos.map((t) => ({ ...t, texto: textos.get(t.indice) ?? t.texto })) });
    }, 'La IA propuso las voces y los artículos: revíselos.');
  }

  protected asignarVoz(h: string, valor: string): void {
    const actual = this.voces()[h];
    const nombre = valor.startsWith('a') ? this.presentes()[+valor.slice(1)]?.nombre ?? '' : valor === 'otro' ? (actual?.valor === 'otro' ? actual.nombre : '') : '';
    this.voces.update((v) => ({ ...v, [h]: { valor, nombre } }));
  }

  protected nombrarVoz(h: string, nombre: string): void { this.voces.update((v) => ({ ...v, [h]: { valor: 'otro', nombre } })); }

  protected orador(h: string): string {
    const a = this.voces()[h];
    return a && a.valor && a.nombre.trim() ? a.nombre : `Voz ${h}`;
  }

  /** Cambia el artículo del turno y de los siguientes que estaban en el mismo (hasta el siguiente cambio). */
  protected asignarPunto(indice: number, valor: string): void {
    const nuevo = valor || null;
    this.turnos.update((ts) => {
      const r = ts.map((t) => ({ ...t }));
      const i = r.findIndex((t) => t.indice === indice);
      if (i < 0) return ts;
      const anterior = r[i].puntoId;
      r[i].puntoId = nuevo;
      for (let k = i + 1; k < r.length && r[k].puntoId === anterior; k++) r[k].puntoId = nuevo;
      return r;
    });
  }

  protected corregir(indice: number, texto: string): void {
    this.turnos.update((ts) => ts.map((t) => (t.indice === indice ? { ...t, texto } : t)));
  }

  protected async incorporar(): Promise<void> {
    const id = this.abierta();
    if (!id) return;
    const voces = this.voces();
    const presentes = this.presentes();
    const sinNombre = [...new Set(this.turnos().filter((t) => t.puntoId && !(voces[t.hablante]?.nombre ?? '').trim()).map((t) => t.hablante))];
    if (sinNombre.length && !await preguntar(`Hay voces sin identificar (${sinNombre.map((h) => 'voz ' + h).join(', ')}): quedarán como «Persona sin identificar». ¿Continuar?`)) return;
    const hablantes = Object.entries(voces).filter(([, a]) => a.valor && a.nombre.trim()).map(([hablante, a]) => ({
      hablante, nombre: a.nombre.trim(), usuarioId: a.valor.startsWith('a') ? presentes[+a.valor.slice(1)]?.usuarioId ?? null : null,
    }));
    const turnos = this.turnos().filter((t) => t.puntoId).map((t) => ({ indice: t.indice, puntoId: t.puntoId, texto: t.texto, hablante: t.hablante }));
    void this.hacer(async () => {
      const r = await firstValueFrom(this.http.post<{ agregadas: number }>(`${this.base}/transcripciones/${id}/incorporar`, { hablantes, turnos }));
      this.avisos.ok(`Se agregaron ${r.agregadas} intervenciones al acta. Revíselas en la pestaña Desarrollo, en cada artículo.`);
      this.cerrar();
      await this.cargar();
      this.incorporado.emit();
    });
  }
}
