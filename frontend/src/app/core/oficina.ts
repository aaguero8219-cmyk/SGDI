import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

/** ¿Está disponible el editor de oficina (ONLYOFFICE) en este servidor? Se consulta una vez por sesión. */
@Injectable({ providedIn: 'root' })
export class OficinaService {
  private readonly http = inject(HttpClient);
  readonly disponible = signal(false);
  private consulta: Promise<boolean> | null = null;

  estado(): Promise<boolean> {
    this.consulta ??= firstValueFrom(this.http.get<{ disponible: boolean }>('/api/oficina/estado'))
      .then((r) => { this.disponible.set(r.disponible); return r.disponible; })
      .catch(() => { this.consulta = null; return false; });
    return this.consulta;
  }
}
