import { Injectable, inject } from '@angular/core';
import { PreloadingStrategy, Route } from '@angular/router';
import { EMPTY, Observable, mergeMap, timer } from 'rxjs';
import { SesionService } from './sesion.service';

/**
 * Precarga en segundo plano las pantallas que la persona puede abrir (según sus permisos), una tras otra y sin
 * competir con lo que está haciendo: al entrar a una opción del menú, ya está descargada. No precarga nada sin sesión
 * (portal, ingreso), ni con «ahorro de datos» o conexión lenta.
 */
@Injectable({ providedIn: 'root' })
export class PrecargaSegunPermisos implements PreloadingStrategy {
  private readonly sesion = inject(SesionService);
  /** Momento en que toca la siguiente descarga: así no se juntan aunque el enrutador pida precargar en cada navegación. */
  private proxima = 0;

  preload(ruta: Route, cargar: () => Observable<unknown>): Observable<unknown> {
    const permiso = ruta.data?.['permiso'] as string | undefined;
    if (!this.sesion.autenticado() || !permiso || !permiso.split('|').some((p) => this.sesion.tiene(p)) || conexionLimitada()) return EMPTY;
    // Escalonado: la primera a los 2 s y luego una cada 250 ms.
    const ahora = Date.now();
    const espera = Math.max(2000, this.proxima - ahora);
    this.proxima = ahora + espera + 250;
    return timer(espera).pipe(mergeMap(() => cargar()));
  }
}

function conexionLimitada(): boolean {
  const c = (navigator as Navigator & { connection?: { saveData?: boolean; effectiveType?: string } }).connection;
  return !!c && (c.saveData === true || /(^|-)2g$/.test(c.effectiveType ?? ''));
}
