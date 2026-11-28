import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { NotificacionesService } from '@core/notificaciones.service';
import { Icono } from '@shared/icono';

@Component({
  selector: 'app-tostadas',
  imports: [Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="tostadas" aria-live="polite" aria-atomic="false">
      @for (a of avisos.avisos(); track a.id) {
        <div class="tostada" [class]="'tostada ' + a.tipo" role="status">
          <app-icono [nombre]="a.tipo === 'ok' ? 'circle-check' : a.tipo === 'error' ? 'circle-alert' : a.tipo === 'aviso' ? 'triangle-alert' : 'info'" />
          <span style="flex:1">{{ a.texto }}</span>
          <button class="cerrar" type="button" (click)="avisos.cerrar(a.id)" aria-label="Cerrar aviso"><app-icono nombre="x" [tam]="14" /></button>
        </div>
      }
    </div>
  `,
})
export class Tostadas {
  protected readonly avisos = inject(NotificacionesService);
}
