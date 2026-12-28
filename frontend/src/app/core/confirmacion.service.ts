import { Injectable, signal } from '@angular/core';
import { SesionFirmaCreada } from './firma-digital';

/** Pedido de confirmación con tarjeta que llega en un 428 de la API. */
export interface PedidoConfirmacion extends SesionFirmaCreada { detalle?: string; /** Se puede confirmar también por RÚBRICA, sin el agente. */ rubrica?: boolean; }

/**
 * Confirmación reforzada: el interceptor recibe un 428, abre el diálogo del agente y, cuando la tarjeta de la misma persona
 * confirma, repite la solicitud con «X-Confirmacion». El cambio no se guarda en el navegador: queda en la solicitud en memoria.
 */
@Injectable({ providedIn: 'root' })
export class ConfirmacionService {
  readonly pendiente = signal<{ pedido: PedidoConfirmacion; resolver: (ok: boolean) => void } | null>(null);

  confirmar(pedido: PedidoConfirmacion): Promise<boolean> {
    return new Promise<boolean>((resolver) => this.pendiente.set({ pedido, resolver }));
  }
}
