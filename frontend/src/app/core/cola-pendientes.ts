import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { NotificacionesService } from './notificaciones.service';

const CLAVE = 'sgdi.cola-pendientes';

/**
 * Modo «siguiente pendiente»: recorre la bandeja documento por documento, sin volver a la lista. Pensado para el celular y para
 * atender en bloque: al terminar uno, «Siguiente» abre el próximo pendiente que no se haya visto en esta ronda.
 */
@Injectable({ providedIn: 'root' })
export class ColaPendientes {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly avisos = inject(NotificacionesService);
  readonly activa = signal(this.leer() !== null);
  readonly buscando = signal(false);

  private leer(): string[] | null {
    try { const v = sessionStorage.getItem(CLAVE); return v ? (JSON.parse(v) as string[]) : null; } catch { return null; }
  }
  private guardar(vistos: string[] | null): void {
    try { if (vistos) sessionStorage.setItem(CLAVE, JSON.stringify(vistos.slice(-500))); else sessionStorage.removeItem(CLAVE); } catch { /* sin almacenamiento */ }
    this.activa.set(vistos !== null);
  }

  async iniciar(): Promise<void> {
    this.guardar([]);
    await this.siguiente();
  }

  salir(): void { this.guardar(null); }

  async siguiente(actual?: string): Promise<void> {
    const vistos = this.leer() ?? [];
    if (actual && !vistos.includes(actual)) vistos.push(actual);
    this.buscando.set(true);
    try {
      const p = new HttpParams().set('estado', 'pendientes').set('pagina', 1).set('tamano', 100);
      const r = await firstValueFrom(this.http.get<{ elementos: { documentoId: string }[] }>('/api/bandeja', { params: p }));
      const prox = r.elementos.map((e) => e.documentoId).find((id) => !vistos.includes(id));
      if (!prox) {
        this.guardar(null);
        this.avisos.ok(vistos.length ? `Listo: revisó ${vistos.length} pendiente(s) y no queda ninguno más.` : 'No tiene pendientes.');
        await this.router.navigateByUrl('/bandeja');
        return;
      }
      this.guardar(vistos);
      await this.router.navigate(['/documentos', prox]);
    } finally { this.buscando.set(false); }
  }
}
