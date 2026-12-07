import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

/** Las dos estructuras archivísticas: la orgánica (áreas productoras) y la de procesos. */
export type DimensionProductor = 'Organica' | 'Procesos';
/** Cómo trabaja la organización: qué productor se exige a cada documento y expediente. */
export type ModeloProductor = 'Organico' | 'Procesos' | 'Ambos' | 'Cualquiera';

export const NOMBRE_DIMENSION: Record<DimensionProductor, string> = { Organica: 'Estructura orgánica', Procesos: 'Estructura por procesos' };
export const NOMBRE_MODELO: Record<ModeloProductor, string> = {
  Organico: 'Por área productora (estructura orgánica)',
  Procesos: 'Por proceso productor',
  Ambos: 'Área y proceso, los dos obligatorios',
  Cualquiera: 'Área o proceso, al menos uno',
};

export interface NivelEstructura { id: string; dimension: DimensionProductor; orden: number; nombre: string; admiteDocumentos: boolean; }
export interface NodoProductor {
  id: string; dimension: DimensionProductor; nivelId: string; nivel: string; codigo: string; nombre: string; descripcion: string | null; padreId: string | null;
  unidadId: string | null; unidad: string | null; responsableId: string | null; responsable: string | null; vigenteDesde: string | null; vigenteHasta: string | null;
  activo: boolean; vigente: boolean; admiteDocumentos: boolean; ruta: string; expedientes: number; documentos: number; series: string[];
}
export interface Estructura { modelo: ModeloProductor; niveles: NivelEstructura[]; nodos: NodoProductor[]; }
export interface OpcionProductor { id: string; codigo: string; ruta: string; series?: string[] | null; }
export interface OpcionesProductor {
  modelo: ModeloProductor; areas: OpcionProductor[]; procesos: OpcionProductor[]; areaSugerida: string | null; validarSerie?: boolean;
}

/** Series del cuadro repartidas entre las que produce el área o proceso elegido y las demás (que se ocultan si la organización lo exige). */
export function seriesPorProductor<T extends { codigo: string }>(todas: T[], op: OpcionesProductor | null, area: string, proceso: string): { propias: T[]; otras: T[] } {
  const codigos = new Set([...(op?.areas.find((a) => a.id === area)?.series ?? []), ...(op?.procesos.find((p) => p.id === proceso)?.series ?? [])]);
  if (!codigos.size) return { propias: [], otras: todas };
  const propias = todas.filter((s) => codigos.has(s.codigo));
  return { propias, otras: op?.validarSerie ? [] : todas.filter((s) => !codigos.has(s.codigo)) };
}

export function exigeArea(m: ModeloProductor): boolean {
  return m === 'Organico' || m === 'Ambos';
}
export function exigeProceso(m: ModeloProductor): boolean {
  return m === 'Procesos' || m === 'Ambos';
}

/** Opciones de área y proceso para los formularios (se cargan una vez y se invalidan al cambiar la estructura). */
@Injectable({ providedIn: 'root' })
export class ProductorService {
  private readonly http = inject(HttpClient);
  private pendiente: Promise<OpcionesProductor> | null = null;
  readonly opciones = signal<OpcionesProductor | null>(null);

  /** Con «fresco» vuelve a pedirlas al servidor (las áreas pudieron cambiar o la base reiniciarse) sin vaciar la lista mientras llega. */
  cargar(fresco = false): Promise<OpcionesProductor> {
    if (fresco) this.pendiente = null;
    this.pendiente ??= firstValueFrom(this.http.get<OpcionesProductor>('/api/estructura/opciones')).then(
      (o) => {
        this.opciones.set(o);
        return o;
      },
      (e) => {
        this.pendiente = null;
        throw e;
      },
    );
    return this.pendiente;
  }

  invalidar(): void {
    this.pendiente = null;
    this.opciones.set(null);
  }
}
