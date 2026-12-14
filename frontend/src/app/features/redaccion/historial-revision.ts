import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { CambioBorrador, EventoBorrador, TipoEventoBorrador } from '@core/produccion';
import { FechaPipe } from '@shared/comunes';
import { diferencias } from '@shared/diferencias';
import { Icono } from '@shared/icono';

const ACCION: Record<TipoEventoBorrador, { texto: string; icono: string; clase: string }> = {
  envio_revision: { texto: 'lo envió a revisión', icono: 'send', clase: '' },
  envio_firma: { texto: 'lo envió a firma', icono: 'send', clase: '' },
  aprobacion: { texto: 'lo aprobó', icono: 'circle-check', clase: 'ok' },
  devolucion: { texto: 'lo devolvió para ajustes', icono: 'undo-2', clase: 'aviso' },
  correccion: { texto: 'lo corrigió', icono: 'pencil', clase: 'info' },
  emision: { texto: 'lo emitió y firmó', icono: 'signature', clase: 'ok' },
};

/**
 * Historial de revisión de un borrador: quién lo envió, aprobó, devolvió (con su comentario), corrigió (con lo que cambió,
 * y el cuerpo comparado línea por línea) y emitió, agrupado por vuelta. No se muestra si todavía no hay pasos.
 */
@Component({
  selector: 'app-historial-revision',
  imports: [FechaPipe, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (vueltas().length) {
      <section class="tarjeta pila historial-revision" aria-labelledby="titulo-historial">
        <div class="tarjeta-cab"><h2 id="titulo-historial">Historial de revisión</h2></div>
        @for (v of vueltas(); track v.ronda) {
          @if (vueltas().length > 1) { <div class="ceja">Vuelta {{ v.ronda }}</div> }
          <ol class="eventos">
            @for (e of v.eventos; track e.id) {
              <li [class]="accion(e).clase">
                <app-icono [nombre]="accion(e).icono" [tam]="15" />
                <div class="pila-chica">
                  <div><b>{{ e.usuario }}</b> {{ accion(e).texto }} <small class="tenue">· {{ (e.actualizadoEn ?? e.creadoEn) | fecha }}</small></div>
                  @if (e.texto) { <blockquote>{{ e.texto }}</blockquote> }
                  @if (e.cambios.length) {
                    <ul class="cambios">
                      @for (c of e.cambios; track c.campo) {
                        <li>
                          @if (esCuerpo(c)) {
                            <details>
                              <summary><b>{{ c.campo }}</b><small class="tenue separado">(ver la comparación)</small></summary>
                              <pre class="diff-texto">@for (l of comparar(c); track $index) {<span [class]="'diff-' + l.tipo">{{ l.tipo === 'agregada' ? '+ ' : l.tipo === 'quitada' ? '− ' : '  ' }}{{ l.texto }}</span>}</pre>
                            </details>
                          } @else {
                            @if (c.antes !== null || c.despues !== null) {
                              <b>{{ c.campo }}:</b><span class="diff-antes separado">{{ c.antes ?? '(vacío)' }}</span><span class="separado" aria-hidden="true">→</span><span class="sr">cambió a</span><span class="diff-despues separado">{{ c.despues ?? '(vacío)' }}</span>
                            } @else { <b>{{ c.campo }}</b> }
                          }
                        </li>
                      }
                    </ul>
                  }
                </div>
              </li>
            }
          </ol>
        }
      </section>
    }
  `,
  styles: `
    .eventos { list-style: none; margin: 0; padding: 0; display: grid; gap: .7rem; }
    .eventos > li { display: grid; grid-template-columns: auto 1fr; gap: .55rem; align-items: start; font-size: .84rem; }
    .eventos > li > app-icono { margin-top: 2px; color: var(--texto-tenue); }
    .eventos > li.ok > app-icono { color: var(--ok); }
    .eventos > li.aviso > app-icono { color: var(--aviso); }
    .eventos > li.info > app-icono { color: var(--azul); }
    .pila-chica { display: grid; gap: .3rem; min-width: 0; }
    blockquote { margin: 0; padding: .35rem .6rem; border-left: 3px solid var(--aviso); background: var(--aviso-fondo); border-radius: 0 var(--r-md) var(--r-md) 0; white-space: pre-wrap; }
    .cambios { margin: 0; padding-left: 1rem; display: grid; gap: .25rem; overflow-wrap: anywhere; }
    summary { cursor: pointer; }
    .separado { margin-left: .35rem; }
    .sr { position: absolute; width: 1px; height: 1px; overflow: hidden; clip: rect(0 0 0 0); white-space: nowrap; }
    details pre { margin-top: .4rem; }
  `,
})
export class HistorialRevision {
  readonly id = input.required<string>();
  /** Cambia cuando el borrador cambia de estado o se guarda: vuelve a leer el historial. */
  readonly recarga = input<unknown>(0);
  private readonly http = inject(HttpClient);
  private readonly eventos = signal<EventoBorrador[]>([]);

  protected readonly vueltas = computed(() => {
    const r: { ronda: number; eventos: EventoBorrador[] }[] = [];
    for (const e of this.eventos()) {
      const v = r.find((x) => x.ronda === e.ronda);
      if (v) v.eventos.push(e); else r.push({ ronda: e.ronda, eventos: [e] });
    }
    // Lo más reciente arriba.
    return r.reverse();
  });

  constructor() {
    effect(() => {
      const id = this.id();
      this.recarga();
      void firstValueFrom(this.http.get<EventoBorrador[]>(`/api/borradores/${id}/historial`)).then((l) => this.eventos.set(l)).catch(() => this.eventos.set([]));
    });
  }

  protected accion(e: EventoBorrador) { return ACCION[e.tipo] ?? { texto: e.tipo, icono: 'circle', clase: '' }; }
  protected esCuerpo(c: CambioBorrador): boolean { return c.campo === 'Cuerpo del documento'; }
  protected comparar(c: CambioBorrador) { return diferencias(c.antes ?? '', c.despues ?? '').lineas; }
}
