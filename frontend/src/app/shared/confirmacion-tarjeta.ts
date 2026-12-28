import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { ConfirmacionService } from '@core/confirmacion.service';
import { firstValueFrom } from 'rxjs';
import { EstadoSesionFirma } from '@core/firma-digital';
import { mensajeError } from '@core/interceptor';
import { AgenteFirma } from './agente-firma';
import { Icono } from './icono';

@Component({
  selector: 'app-confirmacion-tarjeta',
  imports: [AgenteFirma, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-agente-firma titulo="Confirme con su tarjeta" subtitulo="Este cambio es sensible: confírmelo con el certificado de AUTENTICACIÓN de su tarjeta.">
      @if (rubrica()) {
        <div class="alternativa-rubrica">
          <p class="pequeno" style="margin:0">¿No tiene el agente en este equipo? Confirme con su tarjeta por RÚBRICA en una ventana aparte; este diálogo se cierra solo cuando la tarjeta confirma.</p>
          <button class="btn sec chico" type="button" (click)="porRubrica()"><app-icono nombre="fingerprint" [tam]="14" />Confirmar con RÚBRICA</button>
          @if (errorRubrica()) { <small class="error-campo" role="alert">{{ errorRubrica() }}</small> }
        </div>
      }
    </app-agente-firma>`,
  styles: `.alternativa-rubrica { display: grid; gap: .45rem; justify-items: center; text-align: center; margin-top: 1rem; padding-top: .9rem; border-top: 1px solid var(--borde-suave); }`,
})
export class ConfirmacionTarjeta {
  private readonly http = inject(HttpClient);
  private readonly servicio = inject(ConfirmacionService);
  private readonly agente = viewChild.required(AgenteFirma);
  protected readonly rubrica = signal(false);
  protected readonly errorRubrica = signal('');
  private sesionId: string | null = null;

  constructor() {
    effect(() => {
      const p = this.servicio.pendiente();
      if (!p) return;
      untracked(() => {
        this.sesionId = p.pedido.id;
        this.rubrica.set(!!p.pedido.rubrica);
        this.errorRubrica.set('');
      });
      let resuelto = false;
      const terminar = (ok: boolean) => {
        if (resuelto) return;
        resuelto = true;
        this.servicio.pendiente.set(null);
        p.resolver(ok);
      };
      const agente = this.agente();
      untracked(() => agente.abrir<boolean>({
        sesion: p.pedido,
        consultar: async () => {
          const estado = await firstValueFrom(this.http.get<EstadoSesionFirma>(`/api/firma-digital/sesiones/${p.pedido.id}`));
          return { estado, resultado: estado.estado === 'Completada' ? true : undefined };
        },
        cancelar: async () => {
          await firstValueFrom(this.http.post(`/api/firma-digital/sesiones/${p.pedido.id}/cancelar`, {})).catch(() => undefined);
        },
        alCerrar: () => terminar(false),
        alTerminar: () => terminar(true),
      }, 'Confirmado. Se aplica el cambio…'));
    });
  }
  /** Abre la ventana de RÚBRICA; el diálogo sigue consultando la sesión y se cierra cuando la tarjeta confirma. */
  protected async porRubrica(): Promise<void> {
    if (!this.sesionId) return;
    this.errorRubrica.set('');
    // La ventana se abre ya (dentro del clic) para que el navegador no la bloquee; la dirección llega después.
    const ventana = window.open('', 'sgdi-confirmar-rubrica', 'popup,width=560,height=760');
    try {
      const r = await firstValueFrom(this.http.post<{ url: string }>(`/api/firma-digital/sesiones/${this.sesionId}/rubrica`, {}));
      if (ventana) ventana.location.href = r.url;
      else window.open(r.url, 'sgdi-confirmar-rubrica', 'popup,width=560,height=760');
    } catch (e) {
      ventana?.close();
      this.errorRubrica.set(mensajeError(e, 'No se pudo abrir RÚBRICA.'));
    }
  }
}
