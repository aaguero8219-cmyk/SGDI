import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export interface CongelamientoResumen { id: string; codigo: string; nombre: string; referencia: string | null; }
export interface CongelamientoLista extends CongelamientoResumen {
  activo: boolean; expedientes: number; documentos: number; creadoEn: string; creadoPor: string | null; levantadoEn: string | null;
}
export interface ElementoCongelado { id: string; entidadTipo: 'Expediente' | 'Documento'; entidadId: string; codigo: string; titulo: string; serie: string | null; manual: boolean; agregadoEn: string; }
export interface Congelamiento extends CongelamientoResumen {
  motivo: string; series: string[]; unidadId: string | null; unidad: string | null; desde: string | null; hasta: string | null; incluyeNuevos: boolean;
  activo: boolean; creadoEn: string; creadoPor: string | null; levantadoEn: string | null; levantadoPor: string | null; motivoLevantamiento: string | null;
  elementos: ElementoCongelado[];
}
export interface VistaPrevia { expedientes: number; documentos: number; muestra: string[]; }

@Injectable({ providedIn: 'root' })
export class CongelamientosService {
  private readonly http = inject(HttpClient);

  /** Congelamientos vigentes que retienen un expediente o documento (para la banda de la ficha). */
  de(tipo: 'Expediente' | 'Documento', id: string): Promise<CongelamientoResumen[]> {
    return firstValueFrom(this.http.get<CongelamientoResumen[]>(`/api/congelamientos/de/${tipo}/${id}`)).catch(() => []);
  }
}
