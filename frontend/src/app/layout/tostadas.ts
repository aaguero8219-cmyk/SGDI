import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { NotificacionesService } from '@core/notificaciones.service';
import { Icono } from '@shared/icono';

/**
 * Tostadas. Dos regiones vivas fijas (siempre presentes en el DOM para que se anuncien):
 * una cortés (role="status") para avisos y confirmaciones y otra asertiva (role="alert") para errores.
 * El cierre automático se pausa mientras el puntero o el foco están sobre ellas.
 */
@Component({
  selector: 'app-tostadas',
  imports: [Icono, NgTemplateOutlet],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="tostadas" (mouseenter)="avisos.pausar()" (mouseleave)="avisos.reanudar()" (focusin)="avisos.pausar()" (focusout)="avisos.reanudar()">
      <div role="status" style="display:contents">
        @for (a of avisos.avisos(); track a.id) {
          @if (a.tipo !== 'error') { <ng-container *ngTemplateOutlet="tostada; context: { $implicit: a }" /> }
        }
      </div>
      <div role="alert" style="display:contents">
        @for (a of avisos.avisos(); track a.id) {
          @if (a.tipo === 'error') { <ng-container *ngTemplateOutlet="tostada; context: { $implicit: a }" /> }
        }
      </div>
    </div>
    <ng-template #tostada let-a>
      <div [class]="'tostada ' + a.tipo">
        <app-icono [nombre]="a.tipo === 'ok' ? 'circle-check' : a.tipo === 'error' ? 'circle-alert' : a.tipo === 'aviso' ? 'triangle-alert' : 'info'" />
        <span style="flex:1">{{ a.texto }}</span>
        <button class="cerrar" type="button" (click)="avisos.cerrar(a.id)" aria-label="Cerrar aviso"><app-icono nombre="x" [tam]="14" /></button>
      </div>
    </ng-template>
  `,
})
export class Tostadas {
  protected readonly avisos = inject(NotificacionesService);
}
