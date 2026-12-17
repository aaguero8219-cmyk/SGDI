import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export type TipoCampo = 'Texto' | 'Numero' | 'Fecha' | 'Lista' | 'SiNo';

/** Campo propio de un tipo documental (n.º de factura, monto, proveedor…). */
export interface CampoTipoDocumental {
  id: string; tipoDocumental: string; clave: string; etiqueta: string; tipo: TipoCampo; obligatorio: boolean;
  opciones: string[]; ayuda: string | null; orden: number; activo: boolean; usos: number;
}
export interface ValorCampo { clave: string; etiqueta: string; tipo: TipoCampo; obligatorio: boolean; opciones: string[]; ayuda: string | null; valor: string | null; }
export interface MetadatosDocumento { tipoDocumental: string; puedeEditar: boolean; campos: ValorCampo[]; anteriores: ValorCampo[]; }
export interface ResultadoMetadato { id: string; codigo: string; titulo: string; tipoDocumental: string; fechaDocumento: string | null; expediente: string | null; valores: Record<string, string>; }

export const NOMBRE_TIPO_CAMPO: Record<TipoCampo, string> = { Texto: 'Texto', Numero: 'Número', Fecha: 'Fecha', Lista: 'Lista de opciones', SiNo: 'Sí / No' };

/** Valor guardado (número con punto, fecha AAAA-MM-DD, si/no) para mostrarlo. */
export function valorLegible(tipo: TipoCampo, valor: string | null | undefined): string {
  if (valor == null || valor === '') return '—';
  if (tipo === 'Numero') { const n = Number(valor); return Number.isFinite(n) ? n.toLocaleString('es-CR', { maximumFractionDigits: 4 }) : valor; }
  if (tipo === 'Fecha') { const [a, m, d] = valor.split('-'); return d ? `${d}/${m}/${a}` : valor; }
  if (tipo === 'SiNo') return valor === 'si' ? 'Sí' : 'No';
  return valor;
}

@Injectable({ providedIn: 'root' })
export class MetadatosService {
  private readonly http = inject(HttpClient);
  private readonly cache = new Map<string, Promise<CampoTipoDocumental[]>>();

  /** Campos activos de un tipo documental (en memoria mientras dure la sesión de la página). */
  campos(tipo: string): Promise<CampoTipoDocumental[]> {
    if (!tipo) return Promise.resolve([]);
    let p = this.cache.get(tipo);
    if (!p) {
      p = firstValueFrom(this.http.get<CampoTipoDocumental[]>('/api/campos-tipo-documental', { params: { tipo } })).catch(() => { this.cache.delete(tipo); return []; });
      this.cache.set(tipo, p);
    }
    return p;
  }

  todos(): Promise<CampoTipoDocumental[]> { return firstValueFrom(this.http.get<CampoTipoDocumental[]>('/api/campos-tipo-documental', { params: { todos: true } })); }
  limpiar(): void { this.cache.clear(); }
  delDocumento(id: string): Promise<MetadatosDocumento> { return firstValueFrom(this.http.get<MetadatosDocumento>(`/api/documentos/${id}/metadatos`)); }
  guardar(id: string, valores: Record<string, string>): Promise<void> { return firstValueFrom(this.http.put<void>(`/api/documentos/${id}/metadatos`, { valores })); }
}
