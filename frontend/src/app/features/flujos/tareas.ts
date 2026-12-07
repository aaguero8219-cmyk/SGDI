import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe, HacePipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';

export interface TareaFlujo {
  id: string; pasoNombre: string; tipo: 'Revisar' | 'Aprobar' | 'VistoBueno'; creadaEn: string; vence: string | null; flujo: string;
  documento: { id: string; codigo: string; titulo: string } | null; iniciadoPor: string | null; asignada: string;
}
export const NOMBRE_TIPO_PASO: Record<string, string> = { Revisar: 'Revisar', Aprobar: 'Aprobar', VistoBueno: 'Visto bueno' };

/** Tareas de flujo pendientes de la persona (suyas, de su rol o de su unidad): aprobar o rechazar con comentario. */
@Component({
  selector: 'app-tareas',
  imports: [FormsModule, RouterLink, Icono, Vacio, FechaPipe, HacePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Mi trabajo</div><h1>Tareas de flujo</h1><p>Revisiones, aprobaciones y vistos buenos que le tocan a usted, a su rol o a su unidad.</p></div>
    </div>
    <section class="tarjeta">
      <div class="tabla-envoltura"><table class="tabla apilable">
        <thead><tr><th>Documento</th><th>Paso</th><th>Vence</th><th><span class="sr">Acciones</span></th></tr></thead>
        <tbody>
          @for (t of tareas(); track t.id) {
            <tr><td data-etiqueta="Documento">@if (t.documento; as d) { <a [routerLink]="['/documentos', d.id]"><b>{{ d.titulo }}</b></a><br /><small class="mono tenue">{{ d.codigo }}</small> }</td>
              <td data-etiqueta="Paso"><span class="pastilla info">{{ nombre(t.tipo) }}</span> {{ t.pasoNombre }}<br /><small class="tenue">{{ t.flujo }} · lo inició {{ t.iniciadoPor }} · {{ t.asignada }}</small></td>
              <td data-etiqueta="Vence">@if (t.vence) { <span [class]="'pastilla ' + (vencida(t) ? 'error' : '')">{{ t.vence | fecha: false }}</span> } @else { <span class="tenue">Sin plazo</span> }
                <br /><small class="tenue">Desde {{ t.creadaEn | hace }}</small></td>
              <td><div class="fila-btn" style="justify-content:flex-end">
                <button class="btn chico" type="button" (click)="abrir(t, true)"><app-icono nombre="check" [tam]="14" />Aprobar</button>
                <button class="btn sec chico" type="button" (click)="abrir(t, false)"><app-icono nombre="x" [tam]="14" />Rechazar</button></div></td></tr>
          } @empty { <tr><td colspan="4"><app-vacio icono="list-checks" titulo="No tiene tareas pendientes" /></td></tr> }
        </tbody>
      </table></div>
    </section>

    <dialog #dlg aria-labelledby="tit-tarea">
      @if (actual(); as t) {
        <div class="dlg-cab"><div><h2 id="tit-tarea">{{ aprobar() ? 'Aprobar' : 'Rechazar' }}: {{ t.pasoNombre }}</h2><p>{{ t.documento?.codigo }} · {{ t.documento?.titulo }}</p></div>
          <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo pila">
          <label class="campo"><span>Comentario{{ aprobar() ? ' (opcional)' : ' (obligatorio)' }}</span>
            <textarea rows="3" maxlength="2000" [ngModel]="comentario()" (ngModelChange)="comentario.set($event)"></textarea></label>
          @if (error()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
          <button class="btn" type="button" (click)="atender()" [disabled]="!aprobar() && !comentario().trim()">{{ aprobar() ? 'Aprobar' : 'Rechazar' }}</button></div>
      }
    </dialog>
  `,
})
export class Tareas {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');
  protected readonly tareas = signal<TareaFlujo[]>([]);
  protected readonly actual = signal<TareaFlujo | null>(null);
  protected readonly aprobar = signal(true);
  protected readonly comentario = signal('');
  protected readonly error = signal('');
  protected nombre = (t: string) => NOMBRE_TIPO_PASO[t] ?? t;
  protected vencida = (t: TareaFlujo) => !!t.vence && new Date(t.vence) < new Date();

  constructor() { void this.cargar(); }

  private async cargar(): Promise<void> {
    try { this.tareas.set(await firstValueFrom(this.http.get<TareaFlujo[]>('/api/flujos/tareas'))); } catch (e) { this.avisos.error(mensajeError(e)); }
  }
  protected abrir(t: TareaFlujo, aprobar: boolean): void {
    this.actual.set(t); this.aprobar.set(aprobar); this.comentario.set(''); this.error.set('');
    this.dlg()?.nativeElement.showModal();
  }
  protected async atender(): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.post<{ resultado: string }>(`/api/flujos/tareas/${this.actual()!.id}/atender`,
        { aprobar: this.aprobar(), comentario: this.comentario().trim() || null }));
      this.dlg()?.nativeElement.close();
      this.avisos.ok(`Listo: ${r.resultado}.`);
      await this.cargar();
    } catch (e) {
      this.error.set(Object.values(erroresCampo(e))[0] ?? mensajeError(e));
    }
  }
}
