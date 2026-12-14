import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { IaService } from '@core/ia.service';
import { mensajeError } from '@core/interceptor';
import { Icono } from '@shared/icono';

interface ResumenExpediente {
  resumen: string; cronologia: { fecha: string | null; hecho: string | null; documento: string | null }[]; partes: string[]; pendientes: string[]; riesgos: string[];
  documentos: number; conTexto: number; omitidos: number; modelo: string; generadoEn: string;
}

/**
 * Resumen del expediente con IA: de qué trata, cronología, partes, pendientes y alertas. Solo aparece si la IA está
 * configurada y el nivel del expediente permite enviarlo; el resultado no se guarda (cada consulta queda en la bitácora).
 */
@Component({
  selector: 'app-resumen-expediente',
  imports: [Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (ia.permite(nivel())) {
      <section class="tarjeta rx" aria-live="polite">
        <div class="tarjeta-cab fila-entre">
          <div><h2><app-icono nombre="sparkles" [tam]="18" />Resumen del expediente</h2>
            <p>La IA lee los documentos en orden y propone de qué trata, la cronología, quién interviene y qué queda pendiente.</p></div>
          <button class="btn sec" type="button" (click)="generar()" [disabled]="cargando()">
            <app-icono [nombre]="r() ? 'refresh-cw' : 'sparkles'" [tam]="16" />{{ cargando() ? 'Leyendo los documentos…' : r() ? 'Volver a generar' : 'Resumir con IA' }}</button>
        </div>
        @if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
        @if (r(); as x) {
          <p class="rx-resumen">{{ x.resumen }}</p>
          <div class="rx-cols">
            @if (x.cronologia.length) {
              <div><h3>Cronología</h3>
                <ol class="rx-linea">@for (c of x.cronologia; track $index) { <li><time>{{ c.fecha }}</time><span>{{ c.hecho }}</span>@if (c.documento) { <code>{{ c.documento }}</code> }</li> }</ol></div>
            }
            <div class="rx-lado">
              @if (x.partes.length) { <h3>Partes</h3><ul>@for (p of x.partes; track $index) { <li>{{ p }}</li> }</ul> }
              @if (x.pendientes.length) { <h3>Pendientes</h3><ul class="rx-pend">@for (p of x.pendientes; track $index) { <li><app-icono nombre="clock" [tam]="13" />{{ p }}</li> }</ul> }
              @if (x.riesgos.length) { <h3>Alertas</h3><ul class="rx-riesgo">@for (p of x.riesgos; track $index) { <li><app-icono nombre="triangle-alert" [tam]="13" />{{ p }}</li> }</ul> }
            </div>
          </div>
          <small class="tenue">Generado con {{ x.modelo }} a partir de {{ x.documentos }} documentos ({{ x.conTexto }} con texto{{ x.omitidos ? '; ' + x.omitidos + ' reservados no se enviaron' : '' }}).
            Es una ayuda: verifique contra los documentos antes de decidir.</small>
        }
      </section>
    }
  `,
})
export class ResumenExpedienteIa {
  readonly expedienteId = input.required<string>();
  readonly nivel = input.required<string>();
  protected readonly ia = inject(IaService);
  private readonly http = inject(HttpClient);
  protected readonly r = signal<ResumenExpediente | null>(null);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');

  constructor() { void this.ia.cargar(); }

  protected async generar(): Promise<void> {
    this.cargando.set(true);
    this.error.set('');
    try { this.r.set(await firstValueFrom(this.http.post<ResumenExpediente>(`/api/ia/expedientes/${this.expedienteId()}/resumen`, {}))); }
    catch (e) { this.error.set(mensajeError(e)); }
    finally { this.cargando.set(false); }
  }
}
