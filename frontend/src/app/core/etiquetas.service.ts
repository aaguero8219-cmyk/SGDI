import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import type { ElementoCatalogo } from './modelos';

/**
 * Nombres y opciones de las listas que se mantienen en Parametrización › Catálogos. Las pantallas piden los catálogos que
 * usan con `cargar`; mientras llegan (o si fallan) se usan los valores por defecto del código, así nada queda en blanco.
 * Los valores inactivos no se ofrecen en los combos, salvo el que ya tiene el registro que se está editando.
 */
@Injectable({ providedIn: 'root' })
export class EtiquetasService {
  private readonly http = inject(HttpClient);
  private readonly datos = signal<Record<string, ElementoCatalogo[]>>({});
  private readonly pedidos = new Map<string, Promise<void>>();

  cargar(...catalogos: string[]): Promise<void> {
    return Promise.all(catalogos.map((c) => {
      if (!this.pedidos.has(c))
        this.pedidos.set(c, firstValueFrom(this.http.get<ElementoCatalogo[]>(`/api/catalogos/${c}`))
          .then((l) => this.datos.update((d) => ({ ...d, [c]: l })), () => { this.pedidos.delete(c); }));
      return this.pedidos.get(c)!;
    })).then(() => undefined);
  }

  /** Para usar al declarar el servicio en un componente: `inject(EtiquetasService).usar('tipo_prestamo')`. */
  usar(...catalogos: string[]): this {
    void this.cargar(...catalogos);
    return this;
  }

  /** Tras editar un catálogo, para que las pantallas lo vuelvan a pedir. */
  invalidar(catalogo: string): void {
    this.pedidos.delete(catalogo);
    this.datos.update((d) => { const { [catalogo]: _, ...resto } = d; return resto; });
  }

  nombre(catalogo: string, codigo: string | null | undefined, porDefecto?: string): string {
    if (!codigo) return '';
    return this.datos()[catalogo]?.find((e) => e.codigo === codigo)?.nombre ?? porDefecto ?? codigo;
  }

  /** Códigos activos en el orden del catálogo (o los de por defecto mientras carga). `actual` se agrega si está inactivo. */
  codigos<T extends string>(catalogo: string, porDefecto: readonly T[], actual?: string | null): T[] {
    const l = this.datos()[catalogo];
    if (!l) return [...porDefecto];
    const activos = l.filter((e) => e.activo).map((e) => e.codigo as T);
    return actual && !activos.includes(actual as T) && l.some((e) => e.codigo === actual) ? [...activos, actual as T] : activos;
  }

  /** Elementos activos de un catálogo libre (o los de por defecto mientras carga). */
  activos(catalogo: string, porDefecto: readonly string[] = []): { codigo: string; nombre: string; descripcion: string | null }[] {
    const l = this.datos()[catalogo];
    return l ? l.filter((e) => e.activo).map((e) => ({ codigo: e.codigo, nombre: e.nombre, descripcion: e.descripcion }))
      : porDefecto.map((n) => ({ codigo: n, nombre: n, descripcion: null }));
  }
}
