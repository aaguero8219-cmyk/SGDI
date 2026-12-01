import { DOCUMENT } from '@angular/common';
import { Directive, ElementRef, afterEveryRender, inject, input } from '@angular/core';

let contador = 0;

/**
 * Pestañas accesibles según el patrón APG de WAI-ARIA:
 * - el contenedor es `role="tablist"`; cada botón hijo lleva `role="tab"` y `[attr.aria-selected]`;
 * - solo la pestaña activa está en el orden de tabulación (tabindex móvil);
 * - flechas izquierda/derecha, Inicio y Fin mueven el foco y activan la pestaña;
 * - todas las pestañas apuntan con `aria-controls` al panel (`appPestanas="id-del-panel"`), que recibe
 *   `role="tabpanel"` y `aria-labelledby` con la pestaña activa.
 * Uso: `<div class="pestanas" appPestanas="panel-x" aria-label="…">…</div>` … `<div id="panel-x">…</div>`.
 */
@Directive({
  selector: '[appPestanas]',
  host: { role: 'tablist', '(keydown)': 'tecla($event)' },
})
export class Pestanas {
  readonly panel = input.required<string>({ alias: 'appPestanas' });
  private readonly el = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly doc = inject(DOCUMENT);
  private readonly prefijo = `pestana-${++contador}`;

  constructor() {
    afterEveryRender({ write: () => this.sincronizar() });
  }

  private pestanas(): HTMLElement[] {
    return Array.from(this.el.nativeElement.querySelectorAll<HTMLElement>(':scope > [role="tab"]'));
  }

  private sincronizar(): void {
    const pestanas = this.pestanas();
    if (!pestanas.length) return;
    const activa = pestanas.find((p) => p.getAttribute('aria-selected') === 'true') ?? pestanas[0];
    pestanas.forEach((p, i) => {
      if (!p.id) p.id = `${this.prefijo}-${i}`;
      p.tabIndex = p === activa ? 0 : -1;
      p.setAttribute('aria-controls', this.panel());
    });
    const panel = this.doc.getElementById(this.panel());
    if (panel) {
      panel.setAttribute('role', 'tabpanel');
      panel.setAttribute('aria-labelledby', activa.id);
    }
  }

  protected tecla(ev: KeyboardEvent): void {
    const pestanas = this.pestanas().filter((p) => !(p as HTMLButtonElement).disabled);
    const i = pestanas.indexOf(this.doc.activeElement as HTMLElement);
    if (i < 0) return;
    let j: number;
    switch (ev.key) {
      case 'ArrowRight': j = (i + 1) % pestanas.length; break;
      case 'ArrowLeft': j = (i - 1 + pestanas.length) % pestanas.length; break;
      case 'Home': j = 0; break;
      case 'End': j = pestanas.length - 1; break;
      default: return;
    }
    ev.preventDefault();
    pestanas[j].focus();
    pestanas[j].click();
  }
}
