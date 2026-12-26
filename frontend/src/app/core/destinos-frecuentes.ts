import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export interface DestinoFrecuente { unidadId: string; usuarioId: string | null; usos: number; }

/** Unidades y personas a las que esta persona envía más (para ofrecerlas primero, con un clic). Se consulta una vez por sesión. */
@Injectable({ providedIn: 'root' })
export class DestinosFrecuentesService {
  private readonly http = inject(HttpClient);
  private cargado = false;
  readonly lista = signal<DestinoFrecuente[]>([]);

  cargar(): void {
    if (this.cargado) return;
    this.cargado = true;
    void firstValueFrom(this.http.get<DestinoFrecuente[]>('/api/borradores/destinos-frecuentes'))
      .then((l) => this.lista.set(l)).catch(() => (this.cargado = false));
  }

  /** Tras enviar, la próxima consulta trae lo nuevo. */
  refrescar(): void { this.cargado = false; this.cargar(); }

  /** Identificador del selector rápido: «p:<persona>» o el id de la unidad. */
  static clave(d: { unidadId: string; usuarioId: string | null }): string { return d.usuarioId ? `p:${d.usuarioId}` : d.unidadId; }
}
