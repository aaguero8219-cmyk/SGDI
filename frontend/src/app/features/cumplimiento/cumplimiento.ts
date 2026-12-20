import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';

export type NivelIndicador = 'ok' | 'alerta' | 'critico' | 'info';
export interface IndicadorCumplimiento { clave: string; titulo: string; valor: number; nivel: NivelIndicador; detalle: string; enlace: string | null }
export interface GrupoCumplimiento { titulo: string; indicadores: IndicadorCumplimiento[] }
export interface TableroCumplimiento { generado: string; alertas: number; grupos: GrupoCumplimiento[] }

/** Estado visible de cada nivel: siempre ícono y texto, nunca solo color. */
export const ESTADO_NIVEL: Record<NivelIndicador, { texto: string; icono: string }> = {
  critico: { texto: 'Crítico', icono: 'triangle-alert' },
  alerta: { texto: 'Atender', icono: 'circle-alert' },
  ok: { texto: 'En orden', icono: 'circle-check' },
  info: { texto: 'Informativo', icono: 'info' },
};

const ICONO_GRUPO: Record<string, string> = {
  'Retención documental': 'hourglass', 'Retenciones legales': 'gavel', Firmas: 'signature', 'Préstamos': 'book-open', 'Clasificación': 'folder-tree', 'Accesos externos': 'door-open', 'Acuerdos de órganos colegiados': 'landmark',
};

/**
 * Tablero de cumplimiento: lo que puede dejar expuesta a la organización en una auditoría, en una sola vista. Cada indicador
 * lleva a la pantalla donde se atiende. Solo cuenta: nunca muestra contenido de documentos.
 */
@Component({
  selector: 'app-cumplimiento',
  imports: [RouterLink, Icono, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .cu-resumen { display: flex; gap: .8rem; align-items: center; padding: .9rem 1.1rem; margin-bottom: 1rem; }
    .cu-resumen b { font-size: 1.6rem; font-variant-numeric: tabular-nums; }
    .cu-grupos { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 22rem), 1fr)); gap: 1rem; }
    .cu-grupo h2 { display: flex; gap: .45rem; align-items: center; font-size: 1rem; margin: 0 0 .5rem; }
    .cu-lista { list-style: none; margin: 0; padding: 0; }
    .cu-item { display: grid; grid-template-columns: 3.4rem minmax(0, 1fr); gap: .25rem .8rem; padding: .6rem .3rem; border-top: 1px solid var(--borde, #e2e7f0);
      color: inherit; text-decoration: none; border-radius: 6px; }
    a.cu-item:hover, a.cu-item:focus-visible { background: var(--fondo-suave, #f3f6fb); }
    .cu-valor { grid-row: span 2; font-size: 1.55rem; font-weight: 650; font-variant-numeric: tabular-nums; text-align: right; line-height: 1.1; }
    .cu-tit { display: flex; gap: .5rem; align-items: center; justify-content: space-between; font-weight: 550; }
    .cu-det { font-size: .84rem; color: var(--texto-tenue, #64748b); }
    .cu-estado { display: inline-flex; gap: .25rem; align-items: center; font-size: .75rem; font-weight: 600; white-space: nowrap; padding: .1rem .45rem; border-radius: 999px; }
    .cu-estado.critico { background: #fee2e2; color: #991b1b; }
    .cu-estado.alerta { background: #fef3c7; color: #92400e; }
    .cu-estado.ok { background: #dcfce7; color: #166534; }
    .cu-estado.info { background: var(--fondo-suave, #eef2f8); color: var(--texto-tenue, #475569); }
    :host-context(.oscuro) .cu-estado.critico { background: #4c1d1d; color: #fecaca; }
    :host-context(.oscuro) .cu-estado.alerta { background: #44330f; color: #fde68a; }
    :host-context(.oscuro) .cu-estado.ok { background: #123d24; color: #bbf7d0; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Auditoría</div><h1>Tablero de cumplimiento</h1>
        <p>Lo que conviene atender antes de una auditoría: plazos de retención, retenciones legales, firmas, préstamos, clasificación y accesos externos.</p></div>
      <div class="fila-btn">
        <button class="btn sec" type="button" (click)="cargar()" [disabled]="cargando()"><app-icono nombre="refresh-cw" [tam]="16" />Actualizar</button>
        <button class="btn" type="button" (click)="pdf()" [disabled]="descargando()"><app-icono nombre="file-down" [tam]="16" />Informe PDF</button>
      </div>
    </div>
    @if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
    @if (datos(); as t) {
      <section class="tarjeta cu-resumen" role="status">
        <app-icono [nombre]="t.alertas ? 'shield-alert' : 'shield-check'" [tam]="26" />
        <div><b>{{ t.alertas }}</b> {{ t.alertas === 1 ? 'indicador requiere' : 'indicadores requieren' }} atención
          <br /><small class="tenue">Corte: {{ t.generado | fecha }} · {{ criticos() }} crítico{{ criticos() === 1 ? '' : 's' }}</small></div>
      </section>
      <div class="cu-grupos">
        @for (g of t.grupos; track g.titulo) {
          <section class="tarjeta cu-grupo">
            <h2><app-icono [nombre]="iconoGrupo(g.titulo)" [tam]="17" />{{ g.titulo }}</h2>
            <ul class="cu-lista">
              @for (i of g.indicadores; track i.clave) {
                <li>
                  @if (i.enlace) {
                    <a class="cu-item" [routerLink]="i.enlace" [attr.aria-label]="i.titulo + ': ' + i.valor + ', ' + estado(i.nivel).texto">
                      <span class="cu-valor">{{ i.valor }}</span>
                      <span class="cu-tit">{{ i.titulo }}<span [class]="'cu-estado ' + i.nivel"><app-icono [nombre]="estado(i.nivel).icono" [tam]="12" />{{ estado(i.nivel).texto }}</span></span>
                      <span class="cu-det">{{ i.detalle }}</span>
                    </a>
                  } @else {
                    <div class="cu-item">
                      <span class="cu-valor">{{ i.valor }}</span>
                      <span class="cu-tit">{{ i.titulo }}<span [class]="'cu-estado ' + i.nivel"><app-icono [nombre]="estado(i.nivel).icono" [tam]="12" />{{ estado(i.nivel).texto }}</span></span>
                      <span class="cu-det">{{ i.detalle }}</span>
                    </div>
                  }
                </li>
              }
            </ul>
          </section>
        }
      </div>
    } @else if (cargando()) { <p class="tenue">Calculando…</p> }
  `,
})
export class Cumplimiento {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly datos = signal<TableroCumplimiento | null>(null);
  protected readonly cargando = signal(false);
  protected readonly descargando = signal(false);
  protected readonly error = signal('');
  protected readonly criticos = computed(() => (this.datos()?.grupos ?? []).flatMap((g) => g.indicadores).filter((i) => i.nivel === 'critico').length);

  constructor() { void this.cargar(); }

  protected estado = (n: NivelIndicador) => ESTADO_NIVEL[n] ?? ESTADO_NIVEL.info;
  protected iconoGrupo = (t: string) => ICONO_GRUPO[t] ?? 'shield-check';

  protected async cargar(): Promise<void> {
    this.cargando.set(true);
    try { this.datos.set(await firstValueFrom(this.http.get<TableroCumplimiento>('/api/cumplimiento'))); this.error.set(''); }
    catch (e) { this.error.set(mensajeError(e)); }
    finally { this.cargando.set(false); }
  }

  protected async pdf(): Promise<void> {
    this.descargando.set(true);
    try {
      const b = await firstValueFrom(this.http.get('/api/cumplimiento/pdf', { responseType: 'blob' }));
      const url = URL.createObjectURL(b);
      const a = document.createElement('a');
      a.href = url; a.download = 'informe-cumplimiento.pdf'; a.click();
      setTimeout(() => URL.revokeObjectURL(url), 5000);
    } catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.descargando.set(false); }
  }
}
