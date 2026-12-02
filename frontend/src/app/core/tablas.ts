import { DOCUMENT } from '@angular/common';
import { Injectable, inject } from '@angular/core';

/**
 * Tablas adaptables para toda la aplicación. En pantallas angostas (ver styles.css, `.tabla.apilable`) cada fila se
 * muestra como una tarjeta y cada celda lleva delante el nombre de su columna, tomado del encabezado.
 * Este servicio copia ese nombre a `data-label` en cada celda y marca la tabla como apilable, sin tocar las plantillas.
 * Se excluyen las tablas con la clase `no-apilar` (matrices y comparaciones, que solo tienen sentido como tabla).
 */
@Injectable({ providedIn: 'root' })
export class TablasResponsivas {
  private readonly doc = inject(DOCUMENT);
  private pendiente = false;
  private iniciado = false;

  iniciar(): void {
    const cuerpo = this.doc.body;
    if (this.iniciado || !cuerpo || typeof MutationObserver === 'undefined') return;
    this.iniciado = true;
    new MutationObserver(() => this.programar()).observe(cuerpo, { childList: true, subtree: true, characterData: true });
    this.programar();
  }

  private programar(): void {
    if (this.pendiente) return;
    this.pendiente = true;
    requestAnimationFrame(() => {
      this.pendiente = false;
      for (const t of Array.from(this.doc.querySelectorAll<HTMLTableElement>('table.tabla:not(.no-apilar)'))) this.etiquetar(t);
    });
  }

  private etiquetar(tabla: HTMLTableElement): void {
    const fila = tabla.tHead?.rows[tabla.tHead.rows.length - 1];
    if (!fila) return;
    // Nombre de cada columna, expandiendo los colspan del encabezado.
    const nombres: string[] = [];
    for (const th of Array.from(fila.cells)) {
      const texto = (th.getAttribute('aria-label') ?? th.textContent ?? '').replace(/\s+/g, ' ').trim();
      for (let i = 0; i < (th.colSpan || 1); i++) nombres.push(texto);
    }
    if (!tabla.classList.contains('apilable')) tabla.classList.add('apilable');
    for (const cuerpo of Array.from(tabla.tBodies)) {
      for (const tr of Array.from(cuerpo.rows)) {
        let col = 0;
        for (const td of Array.from(tr.cells)) {
          const nombre = td.colSpan > 1 && tr.cells.length === 1 ? '' : (nombres[col] ?? '');
          if (td.getAttribute('data-label') !== nombre) td.setAttribute('data-label', nombre);
          col += td.colSpan || 1;
        }
      }
    }
  }
}
