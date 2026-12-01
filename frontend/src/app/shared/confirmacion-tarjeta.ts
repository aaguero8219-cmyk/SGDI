import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, effect, inject, untracked, viewChild } from '@angular/core';
import { ConfirmacionService } from '@core/confirmacion.service';
import { firstValueFrom } from 'rxjs';
import { EstadoSesionFirma } from '@core/firma-digital';
import { AgenteFirma } from './agente-firma';

@Component({
  selector: 'app-confirmacion-tarjeta',
  imports: [AgenteFirma],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<app-agente-firma titulo="Confirme con su tarjeta" subtitulo="Este cambio es sensible: confírmelo con el certificado de AUTENTICACIÓN de su tarjeta." />`,
})
export class ConfirmacionTarjeta {
  private readonly http = inject(HttpClient);
  private readonly servicio = inject(ConfirmacionService);
  private readonly agente = viewChild.required(AgenteFirma);

  constructor() {
    effect(() => {
      const p = this.servicio.pendiente();
      if (!p) return;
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
}
