import { Injectable, signal } from '@angular/core';

export type TipoAviso = 'ok' | 'info' | 'aviso' | 'error';
export interface Aviso { id: number; tipo: TipoAviso; texto: string; }

/** Avisos breves (tostadas). Se anuncian a lectores de pantalla mediante una región aria-live. */
@Injectable({ providedIn: 'root' })
export class NotificacionesService {
  readonly avisos = signal<Aviso[]>([]);
  private siguiente = 1;

  ok(texto: string): void { this.mostrar('ok', texto); }
  info(texto: string): void { this.mostrar('info', texto); }
  aviso(texto: string): void { this.mostrar('aviso', texto, 7000); }
  error(texto: string): void { this.mostrar('error', texto, 9000); }

  cerrar(id: number): void {
    this.avisos.update((l) => l.filter((a) => a.id !== id));
  }

  private mostrar(tipo: TipoAviso, texto: string, ms = 4500): void {
    const id = this.siguiente++;
    this.avisos.update((l) => [...l.slice(-3), { id, tipo, texto }]);
    setTimeout(() => this.cerrar(id), ms);
  }
}
