import { HttpClient } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { SesionService } from './sesion.service';

/** Suplencia que la persona atiende hoy. unidadJefatura: unidad del titular si incluye la jefatura. */
export interface SuplenciaActiva { delegacionId: string; titularId: string; titular: string; unidadJefatura: string | null; unidad: string | null; hasta: string; }
/** 15/12/2026 a partir de 2026-12-15. */
export const diaCorto = (iso: string) => iso.split('-').reverse().join('/');

interface Contexto { administra: boolean; tieneJefatura: boolean; unidad: string | null; atiende: SuplenciaActiva[]; }

/** Suplencias de la sesión: a quién atiende hoy la persona y si puede registrar suplencias de otros. Se recarga al cambiar de sesión. */
@Injectable({ providedIn: 'root' })
export class SuplenciasService {
  private readonly http = inject(HttpClient);
  private readonly sesion = inject(SesionService);
  private readonly contexto = signal<Contexto | null>(null);

  readonly atiende = computed(() => this.contexto()?.atiende ?? []);
  readonly administra = computed(() => this.contexto()?.administra ?? false);
  readonly tieneJefatura = computed(() => this.contexto()?.tieneJefatura ?? false);
  readonly unidad = computed(() => this.contexto()?.unidad ?? null);
  /** Ejerce hoy la jefatura de alguna unidad por suplencia. */
  readonly jefaturaSuplida = computed(() => this.atiende().some((a) => !!a.unidadJefatura));

  constructor() {
    effect(() => {
      if (this.sesion.autenticado() && (this.sesion.tiene('documentos.ver') || this.sesion.tiene('usuarios.gestionar'))) void this.recargar();
      else this.contexto.set(null);
    });
  }

  async recargar(): Promise<void> {
    this.contexto.set(await firstValueFrom(this.http.get<Contexto>('/api/suplencias/contexto')).catch(() => null));
  }
}
