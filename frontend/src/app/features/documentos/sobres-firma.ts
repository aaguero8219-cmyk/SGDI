import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, effect, inject, input, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { FuenteSel, OpcionSel, Selector } from '@shared/selector';

import { preguntar } from '@shared/pregunta';
export interface FirmanteSobre {
  id: string; orden: number; nombre: string; correo: string; interno: boolean;
  estado: 'Pendiente' | 'Firmada' | 'Rechazada' | 'Cancelada' | 'Vencida'; enviada: boolean; enviadaEn: string | null;
  abiertaEn: string | null; resueltaEn: string | null; motivoRechazo: string | null; recordatorios: number;
}
export interface SobreFirma {
  id: string; titulo: string; mensaje: string | null; versionNumero: number; enOrden: boolean; recordatorioDias: number;
  estado: 'EnCurso' | 'Completado' | 'Rechazado' | 'Cancelado' | 'Vencido'; creadoEn: string; venceEn: string; resueltoEn: string | null;
  creadoPor: string | null; firmantes: FirmanteSobre[];
}
interface Fila { usuarioId: string | null; nombre: string; correo: string; identificacion: string }

const NOMBRE_ESTADO: Record<SobreFirma['estado'], string> = { EnCurso: 'En curso', Completado: 'Completo', Rechazado: 'Rechazado', Cancelado: 'Cancelado', Vencido: 'Vencido' };

/**
 * Sobres de firma: varias personas (de la institución o externas) firman el mismo documento con código por correo, en orden
 * o todas a la vez. El sistema recuerda a quien no ha firmado y, al final, emite una constancia única.
 */
@Component({
  selector: 'app-sobres-firma',
  imports: [FormsModule, Icono, FechaPipe, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .sobre { border: 1px solid var(--borde, #e2e7f0); border-radius: 10px; padding: .75rem .9rem; margin-bottom: .7rem; }
    .sobre-cab { display: flex; gap: .6rem; align-items: flex-start; justify-content: space-between; flex-wrap: wrap; }
    .sb-pasos { list-style: none; margin: .6rem 0 0; padding: 0; display: grid; gap: .35rem; }
    .sb-pasos li { display: grid; grid-template-columns: 1.6rem minmax(0, 1fr) auto; gap: .5rem; align-items: center; }
    .num { width: 1.6rem; height: 1.6rem; border-radius: 50%; display: grid; place-items: center; font-size: .78rem; font-weight: 600;
      background: var(--fondo-suave, #eef2f8); color: var(--texto-tenue, #475569); }
    .num.ok { background: #dcfce7; color: #166534; }
    .num.mal { background: #fee2e2; color: #991b1b; }
    .filas { display: grid; gap: .5rem; margin: .4rem 0 .6rem; }
    .fila-f { display: grid; grid-template-columns: 1.6rem minmax(0, 1.2fr) minmax(0, 1.2fr) minmax(0, .7fr) auto; gap: .4rem; align-items: center; }
    .fila-f .interno { grid-column: 2 / 5; display: flex; gap: .4rem; align-items: center; }
    .acciones-fila { display: flex; gap: .1rem; }
    @media (max-width: 720px) { .fila-f { grid-template-columns: 1.6rem 1fr auto; } .fila-f .ext { grid-column: 2 / 3; } }
  `,
  template: `
    @if (puedeCrear() || lista().length) {
      <section class="tarjeta">
        <div class="tarjeta-cab fila-entre"><div><h2>Sobres de firma</h2><p>Varias personas firman el mismo documento, en orden o a la vez; al final queda una constancia única.</p></div>
          @if (puedeCrear()) { <button class="btn sec chico" type="button" (click)="abrir()"><app-icono nombre="users" [tam]="14" />Nuevo sobre</button> }</div>
        @for (s of lista(); track s.id) {
          <article class="sobre">
            <div class="sobre-cab">
              <div><b>{{ s.titulo }}</b><br />
                <small class="tenue">v{{ s.versionNumero }} · {{ s.enOrden ? 'en orden' : 'a la vez' }} · {{ firmadas(s) }} de {{ s.firmantes.length }} firmas
                  · creó {{ s.creadoPor ?? '—' }} el {{ s.creadoEn | fecha: false }}
                  @if (s.estado === 'EnCurso') { · vence {{ s.venceEn | fecha: false }}{{ s.recordatorioDias ? ' · recuerda cada ' + s.recordatorioDias + ' días' : '' }} }</small></div>
              <span class="fila-btn">
                <span class="pastilla" [class.ok]="s.estado === 'Completado'" [class.error]="s.estado === 'Rechazado' || s.estado === 'Vencido'" [class.aviso]="s.estado === 'EnCurso'">{{ nombreEstado(s.estado) }}</span>
                @if (s.estado === 'Completado') { <button class="btn fantasma chico" type="button" (click)="constancia(s)"><app-icono nombre="file-down" [tam]="14" />Constancia</button> }
                @if (puedeCrear() && s.estado === 'EnCurso') { <button class="btn fantasma chico" type="button" (click)="cancelar(s)">Cancelar</button> }
              </span>
            </div>
            <ol class="sb-pasos">
              @for (f of s.firmantes; track f.id) {
                <li>
                  <span class="num" [class.ok]="f.estado === 'Firmada'" [class.mal]="f.estado === 'Rechazada'">{{ f.estado === 'Firmada' ? '✓' : f.estado === 'Rechazada' ? '✗' : f.orden }}</span>
                  <span><b>{{ f.nombre }}</b>&nbsp;<small class="tenue">{{ f.correo }}{{ f.interno ? ' · de la institución' : '' }}</small>
                    @if (f.motivoRechazo) { <br /><small>Motivo: {{ f.motivoRechazo }}</small> }</span>
                  <small class="tenue">{{ situacion(f) }}</small>
                </li>
              }
            </ol>
          </article>
        } @empty { <p class="tenue pequeno">No hay sobres de firma para este documento.</p> }
      </section>
    }

    <dialog #dlg aria-labelledby="tit-sobre" style="width:min(46rem, 96vw)">
      <form (submit)="$event.preventDefault(); crear()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-sobre">Nuevo sobre de firma</h2><p>Cada persona recibe un enlace personal y firma con un código que llega a su correo.</p></div>
          <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          <label class="campo"><span>Título</span>
            <input name="titulo" maxlength="200" [ngModel]="titulo()" (ngModelChange)="titulo.set($event)" placeholder="Por defecto, el título del documento" /></label>
          <fieldset class="campo opciones-si-no">
            <legend>Cómo firman</legend>
            <label><input type="radio" name="orden" [checked]="enOrden()" (change)="enOrden.set(true)" />En orden: cada quien recibe su enlace cuando firmó el anterior</label>
            <label><input type="radio" name="orden" [checked]="!enOrden()" (change)="enOrden.set(false)" />A la vez: todos reciben el enlace ahora</label>
          </fieldset>
          <div class="campo"><span>Firmantes <em>*</em></span>
            <div class="filas">
              @for (f of filas(); track $index; let i = $index) {
                <div class="fila-f">
                  <span class="num">{{ enOrden() ? i + 1 : '·' }}</span>
                  @if (f.usuarioId) {
                    <span class="interno"><app-icono nombre="user" [tam]="14" /><b>{{ f.nombre }}</b><small class="tenue">{{ f.correo || 'de la institución' }} · el enlace llega a su correo</small></span>
                  } @else {
                    <input class="entrada compacta ext" [name]="'n' + i" maxlength="200" placeholder="Nombre completo" [ngModel]="f.nombre" (ngModelChange)="poner(i, 'nombre', $event)" aria-label="Nombre" />
                    <input class="entrada compacta ext" [name]="'c' + i" type="email" maxlength="254" placeholder="Correo" [ngModel]="f.correo" (ngModelChange)="poner(i, 'correo', $event)" aria-label="Correo" />
                    <input class="entrada compacta ext" [name]="'i' + i" maxlength="30" placeholder="Cédula (opcional)" [ngModel]="f.identificacion" (ngModelChange)="poner(i, 'identificacion', $event)" aria-label="Cédula" />
                  }
                  <span class="acciones-fila">
                    @if (enOrden()) {
                      <button class="btn fantasma chico" type="button" [disabled]="i === 0" (click)="mover(i, -1)" aria-label="Subir"><app-icono nombre="chevron-up" [tam]="14" /></button>
                      <button class="btn fantasma chico" type="button" [disabled]="i === filas().length - 1" (click)="mover(i, 1)" aria-label="Bajar"><app-icono nombre="chevron-down" [tam]="14" /></button>
                    }
                    <button class="btn fantasma chico" type="button" (click)="quitar(i)" aria-label="Quitar"><app-icono nombre="x" [tam]="14" /></button>
                  </span>
                </div>
              }
            </div>
            <div class="fila-entre" style="gap:.5rem;justify-content:flex-start;flex-wrap:wrap">
              <button class="btn sec chico" type="button" (click)="agregarExterna()" [disabled]="filas().length >= 10"><app-icono nombre="user-plus" [tam]="14" />Persona externa</button>
              <div style="flex:1;min-width:16rem">
                <app-selector name="interna" [fuente]="fuentePersonas" placeholder="…o busque a alguien de la institución" [ngModel]="interna()" (ngModelChange)="agregarInterna($event)" />
              </div>
            </div>
            @if (errores()['firmantes']; as e) { <small class="error-campo">{{ e }}</small> } @else { <small class="ayuda">De 2 a 10 personas.</small> }
          </div>
          <div class="rejilla-campos">
            <label class="campo"><span>Vence en</span>
              <select name="dias" [ngModel]="dias()" (ngModelChange)="dias.set(+$event)">
                <option [value]="7">7 días</option><option [value]="15">15 días</option><option [value]="30">30 días</option>
              </select></label>
            <label class="campo"><span>Recordatorio a quien no ha firmado</span>
              <select name="rec" [ngModel]="recordatorio()" (ngModelChange)="recordatorio.set(+$event)">
                <option [value]="0">No recordar</option><option [value]="1">Cada día</option><option [value]="2">Cada 2 días</option><option [value]="3">Cada 3 días</option><option [value]="7">Cada semana</option>
              </select></label>
          </div>
          <label class="campo"><span>Mensaje (opcional)</span>
            <textarea name="mensaje" rows="2" maxlength="1000" [ngModel]="mensaje()" (ngModelChange)="mensaje.set($event)"></textarea></label>
          @if (errores()['general']; as e) { <p class="error-campo">{{ e }}</p> }
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
          <button class="btn primario" type="submit" [disabled]="enviando()"><app-icono nombre="send" [tam]="16" />Enviar sobre</button></div>
      </form>
    </dialog>
  `,
})
export class SobresFirma {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  readonly documentoId = input.required<string>();
  readonly puedeCrear = input(false);
  protected readonly lista = signal<SobreFirma[]>([]);
  protected readonly filas = signal<Fila[]>([]);
  protected readonly titulo = signal('');
  protected readonly mensaje = signal('');
  protected readonly enOrden = signal(true);
  protected readonly dias = signal(15);
  protected readonly recordatorio = signal(2);
  protected readonly interna = signal<string | null>(null);
  protected readonly enviando = signal(false);
  protected readonly errores = signal<Record<string, string>>({});
  private readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');
  private readonly personas = new Map<string, { nombre: string; detalle: string }>();

  protected readonly fuentePersonas: FuenteSel = {
    minimo: 2,
    espera: 250,
    buscar: async (t) => (await firstValueFrom(this.http.get<{ tipo: string; id: string; nombre: string; detalle: string | null }[]>('/api/accesos/sujetos', { params: { texto: t } })))
      .filter((x) => x.tipo === 'Usuario')
      .map((x): OpcionSel => {
        this.personas.set(x.id, { nombre: x.nombre, detalle: x.detalle ?? '' });
        return { id: x.id, etiqueta: x.nombre, detalle: x.detalle, icono: 'user' };
      }),
  };

  constructor() {
    effect(() => { const id = this.documentoId(); void this.cargar(id); });
  }

  private async cargar(id: string): Promise<void> {
    try { this.lista.set(await firstValueFrom(this.http.get<SobreFirma[]>(`/api/documentos/${id}/sobres-firma`))); } catch { this.lista.set([]); }
  }

  protected nombreEstado = (e: SobreFirma['estado']) => NOMBRE_ESTADO[e];
  protected firmadas = (s: SobreFirma) => s.firmantes.filter((f) => f.estado === 'Firmada').length;

  protected situacion(f: FirmanteSobre): string {
    if (f.estado === 'Firmada') return 'Firmó';
    if (f.estado === 'Rechazada') return 'No firmó';
    if (f.estado === 'Cancelada') return 'Cancelada';
    if (f.estado === 'Vencida') return 'Venció';
    if (!f.enviada) return 'Espera su turno';
    return (f.abiertaEn ? 'Abrió el enlace' : 'Enlace enviado') + (f.recordatorios ? ` · ${f.recordatorios} recordatorio${f.recordatorios > 1 ? 's' : ''}` : '');
  }

  protected abrir(): void {
    this.filas.set([{ usuarioId: null, nombre: '', correo: '', identificacion: '' }]);
    this.titulo.set(''); this.mensaje.set(''); this.enOrden.set(true); this.dias.set(15); this.recordatorio.set(2); this.errores.set({});
    this.dlg()?.nativeElement.showModal();
  }

  protected agregarExterna(): void {
    this.filas.update((l) => [...l, { usuarioId: null, nombre: '', correo: '', identificacion: '' }]);
  }

  protected agregarInterna(id: string | null): void {
    this.interna.set(id);
    if (!id) return;
    const p = this.personas.get(id);
    if (p && !this.filas().some((f) => f.usuarioId === id) && this.filas().length < 10) {
      // Si quedó una fila externa vacía (la inicial), se reemplaza.
      this.filas.update((l) => [...l.filter((f) => f.usuarioId || f.nombre.trim() || f.correo.trim()), { usuarioId: id, nombre: p.nombre, correo: p.detalle, identificacion: '' }]);
    }
    // Tras un ciclo de detección (para que el selector vea el valor) se limpia para la siguiente búsqueda.
    setTimeout(() => this.interna.set(null), 0);
    this.errores.update((e) => ({ ...e, firmantes: '' }));
  }

  protected poner(i: number, k: 'nombre' | 'correo' | 'identificacion', v: string): void {
    this.filas.update((l) => l.map((f, j) => (j === i ? { ...f, [k]: v } : f)));
    this.errores.update((e) => ({ ...e, firmantes: '' }));
  }

  protected mover(i: number, d: number): void {
    this.filas.update((l) => { const c = [...l]; [c[i], c[i + d]] = [c[i + d], c[i]]; return c; });
  }

  protected quitar(i: number): void {
    this.filas.update((l) => l.filter((_, j) => j !== i));
  }

  protected async crear(): Promise<void> {
    const filas = this.filas().filter((f) => f.usuarioId || f.nombre.trim() || f.correo.trim());
    const mal = filas.find((f) => !f.usuarioId && (f.nombre.trim().length < 3 || !/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(f.correo.trim())));
    if (filas.length < 2) { this.errores.set({ firmantes: 'Agregue al menos dos firmantes.' }); return; }
    if (mal) { this.errores.set({ firmantes: `Revise el nombre y el correo de ${mal.nombre.trim() || 'la persona externa'}.` }); return; }
    this.enviando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ id: string; enviados: number }>(`/api/documentos/${this.documentoId()}/sobres-firma`, {
        titulo: this.titulo().trim() || null, mensaje: this.mensaje().trim() || null, enOrden: this.enOrden(), dias: this.dias(), recordatorioDias: this.recordatorio(),
        firmantes: filas.map((f) => (f.usuarioId ? { usuarioId: f.usuarioId } : { nombre: f.nombre.trim(), correo: f.correo.trim(), identificacion: f.identificacion.trim() || null })),
      }));
      this.dlg()?.nativeElement.close();
      this.avisos.ok(this.enOrden() ? 'Sobre enviado: la primera persona ya recibió su enlace.' : `Sobre enviado a ${r.enviados} personas.`);
      await this.cargar(this.documentoId());
    } catch (err) {
      const c = erroresCampo(err);
      this.errores.set(Object.keys(c).length ? { firmantes: Object.values(c)[0] } : { general: mensajeError(err) });
    } finally { this.enviando.set(false); }
  }

  protected async cancelar(s: SobreFirma): Promise<void> {
    if (!await preguntar(`¿Cancelar el sobre «${s.titulo}»? Los enlaces pendientes dejarán de servir.`)) return;
    try {
      await firstValueFrom(this.http.post(`/api/sobres-firma/${s.id}/cancelar`, {}));
      this.avisos.info('Se canceló el sobre.');
      await this.cargar(this.documentoId());
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async constancia(s: SobreFirma): Promise<void> {
    try {
      const b = await firstValueFrom(this.http.get(`/api/sobres-firma/${s.id}/constancia`, { responseType: 'blob' }));
      const url = URL.createObjectURL(b);
      const a = document.createElement('a');
      a.href = url; a.download = 'constancia-sobre.pdf'; a.click();
      setTimeout(() => URL.revokeObjectURL(url), 5000);
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }
}
