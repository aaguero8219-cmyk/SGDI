import { Injectable, signal } from '@angular/core';

export type TipoAviso = 'ok' | 'info' | 'aviso' | 'error';
export interface Aviso { id: number; tipo: TipoAviso; texto: string; }

/**
 * Avisos breves (tostadas). Se anuncian a lectores de pantalla mediante regiones vivas.
 * Se cierran solos, pero el tiempo se detiene mientras el puntero o el foco están sobre ellos (WCAG 2.2.1).
 */
@Injectable({ providedIn: 'root' })
export class NotificacionesService {
  readonly avisos = signal<Aviso[]>([]);
  private siguiente = 1;
  private readonly temporizadores = new Map<number, { ms: number; id?: ReturnType<typeof setTimeout> }>();
  private pausado = false;

  ok(texto: string): void { this.mostrar('ok', texto); }
  info(texto: string): void { this.mostrar('info', texto); }
  aviso(texto: string, ms = 7000): void { this.mostrar('aviso', texto, ms); }
  error(texto: string): void { this.mostrar('error', texto, 9000); }

  cerrar(id: number): void {
    this.quitarTemporizador(id);
    this.avisos.update((l) => l.filter((a) => a.id !== id));
  }

  /** Detiene el cierre automático (puntero o foco sobre las tostadas). */
  pausar(): void {
    this.pausado = true;
    for (const t of this.temporizadores.values()) { if (t.id) clearTimeout(t.id); t.id = undefined; }
  }

  /** Reanuda el cierre automático con el tiempo completo de cada aviso, para dar tiempo a leerlo. */
  reanudar(): void {
    this.pausado = false;
    for (const [id, t] of this.temporizadores) if (!t.id) t.id = setTimeout(() => this.cerrar(id), t.ms);
  }

  private mostrar(tipo: TipoAviso, texto: string, ms = 4500): void {
    const id = this.siguiente++;
    const quedan = this.avisos().slice(-3);
    for (const a of this.avisos()) if (!quedan.includes(a)) this.quitarTemporizador(a.id);
    this.avisos.set([...quedan, { id, tipo, texto }]);
    this.temporizadores.set(id, { ms, id: this.pausado ? undefined : setTimeout(() => this.cerrar(id), ms) });
  }

  private quitarTemporizador(id: number): void {
    const t = this.temporizadores.get(id);
    if (t?.id) clearTimeout(t.id);
    this.temporizadores.delete(id);
  }
}
