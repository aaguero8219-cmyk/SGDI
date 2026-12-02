import { DOCUMENT } from '@angular/common';
import { Injectable, inject } from '@angular/core';

const CONTROLES = 'input:not([type="hidden"]), select, textarea';

/**
 * Accesibilidad de formularios para toda la aplicación (WCAG 2.2: 1.3.1, 3.3.1, 3.3.2 y 4.1.3).
 * - Enlaza cada mensaje `.error-campo` con su control mediante `aria-describedby` (id único).
 * - Al enviar un formulario con errores, lleva el foco al primer control con `aria-invalid="true"`,
 *   de modo que el lector de pantalla anuncia el campo y su error.
 * - Marca como obligatorios (`aria-required`) los controles cuya etiqueta lleva el asterisco `<em>*</em>`
 *   y oculta el asterisco a los lectores de pantalla (ya anuncian «obligatorio»).
 * - Si el mensaje de error está dentro de la etiqueta, el nombre accesible del control se toma solo del texto de la
 *   etiqueta (`aria-labelledby`), para que el lector no lea el error dos veces (como nombre y como descripción).
 * - Agrega una sola vez por formulario la leyenda visible «Los campos con asterisco (*) son obligatorios.»
 *   (WCAG 3.3.2), al inicio del cuerpo del diálogo o del formulario.
 * Se hace con un MutationObserver para no repetir el mismo código en cada formulario.
 */
@Injectable({ providedIn: 'root' })
export class AccesibilidadFormularios {
  private readonly doc = inject(DOCUMENT);
  private readonly vinculos = new WeakMap<HTMLElement, HTMLElement>();
  private siguiente = 1;
  private pendiente: { form: HTMLFormElement; hasta: number } | null = null;
  private iniciado = false;

  iniciar(): void {
    const cuerpo = this.doc.body;
    if (this.iniciado || !cuerpo || typeof MutationObserver === 'undefined') return;
    this.iniciado = true;
    this.revisar(cuerpo);
    new MutationObserver((cambios) => {
      let invalidos = false;
      for (const c of cambios) {
        if (c.type === 'attributes') { invalidos = true; continue; }
        c.addedNodes.forEach((n) => { if (n instanceof HTMLElement) { this.revisar(n); if (this.contieneError(n)) invalidos = true; } });
        c.removedNodes.forEach((n) => { if (n instanceof HTMLElement) this.soltar(n); });
      }
      if (invalidos) this.enfocarPendiente();
    }).observe(cuerpo, { childList: true, subtree: true, attributes: true, attributeFilter: ['aria-invalid'] });

    // En fase de captura: se registra antes de que Angular valide el formulario.
    this.doc.addEventListener('submit', (ev) => {
      const form = ev.target;
      if (!(form instanceof HTMLFormElement)) return;
      this.pendiente = { form, hasta: Date.now() + 8000 };
      // Si el formulario ya mostraba errores y siguen ahí tras validar, no habrá mutaciones: se revisa igual.
      setTimeout(() => this.enfocarPendiente(), 150);
    }, true);
  }

  private contieneError(n: HTMLElement): boolean {
    return n.matches('.error-campo') || !!n.querySelector('.error-campo');
  }

  /** Vincula errores y marca obligatorios dentro de un nodo recién agregado. */
  private revisar(raiz: HTMLElement): void {
    const errores = raiz.matches('.error-campo') ? [raiz] : Array.from(raiz.querySelectorAll<HTMLElement>('.error-campo'));
    for (const e of errores) this.vincular(e);
    const marcas = Array.from(raiz.querySelectorAll<HTMLElement>('.campo > span > em, .campo > legend > em'));
    if (raiz.matches('.campo > span > em')) marcas.push(raiz);
    for (const em of marcas) {
      if (em.textContent?.trim() !== '*') continue;
      em.setAttribute('aria-hidden', 'true');
      const control = this.controlDe(em);
      if (control && !control.hasAttribute('aria-required')) control.setAttribute('aria-required', 'true');
      this.leyenda(em);
    }
  }

  /** Leyenda visible de los campos obligatorios: una por formulario (o por tarjeta, si no hay formulario). */
  private leyenda(em: HTMLElement): void {
    const form = em.closest('form');
    const contenedor = (form?.querySelector<HTMLElement>(':scope > .dlg-cuerpo') ?? form ?? em.closest<HTMLElement>('.tarjeta, .dlg-cuerpo'));
    const raiz = form ?? contenedor;
    if (!contenedor || !raiz || raiz.querySelector('[data-nota-obligatorios]')) return;
    const nota = this.doc.createElement('p');
    nota.className = 'nota-obligatorios pequeno tenue';
    nota.setAttribute('data-nota-obligatorios', '');
    nota.textContent = 'Los campos con asterisco (*) son obligatorios.';
    const cabecera = contenedor.querySelector<HTMLElement>(':scope > .tarjeta-cab');
    if (cabecera) cabecera.after(nota);
    else contenedor.prepend(nota);
  }

  private vincular(error: HTMLElement): void {
    const control = this.controlDe(error);
    if (!control) return;
    const ids = (control.getAttribute('aria-describedby') ?? '').split(/\s+/).filter(Boolean);
    if (error.id && ids.includes(error.id)) return; // Ya enlazado en la plantilla.
    if (!error.id) error.id = `error-campo-${this.siguiente++}`;
    control.setAttribute('aria-describedby', [...ids, error.id].join(' '));
    this.vinculos.set(error, control);
    this.nombreSinError(error, control);
  }

  /** Nombre accesible sin el error: apunta al texto de la etiqueta (`<label class="campo"><span>Nombre</span>…`). */
  private nombreSinError(error: HTMLElement, control: HTMLElement): void {
    const etiqueta = error.closest('label');
    if (!etiqueta || !etiqueta.contains(control) || control.hasAttribute('aria-labelledby') || control.hasAttribute('aria-label')) return;
    const texto = etiqueta.querySelector<HTMLElement>(':scope > span, :scope > legend');
    if (!texto || texto.contains(control) || !texto.textContent?.trim()) return;
    if (!texto.id) texto.id = `etiqueta-campo-${this.siguiente++}`;
    control.setAttribute('aria-labelledby', texto.id);
  }

  private soltar(raiz: HTMLElement): void {
    const errores = raiz.matches('.error-campo') ? [raiz] : Array.from(raiz.querySelectorAll<HTMLElement>('.error-campo'));
    for (const e of errores) {
      const control = this.vinculos.get(e);
      if (!control) continue;
      this.vinculos.delete(e);
      const ids = (control.getAttribute('aria-describedby') ?? '').split(/\s+/).filter((id) => id && id !== e.id);
      if (ids.length) control.setAttribute('aria-describedby', ids.join(' '));
      else control.removeAttribute('aria-describedby');
    }
  }

  /** Control al que pertenece un mensaje: el de su etiqueta, el de su `.campo` o el anterior a él. */
  private controlDe(el: HTMLElement): HTMLElement | null {
    const etiqueta = el.closest('label');
    if (etiqueta) {
      const propio = etiqueta.control ?? etiqueta.querySelector<HTMLElement>(CONTROLES);
      if (propio) return propio as HTMLElement;
    }
    const campo = el.closest('.campo');
    const enCampo = campo?.querySelector<HTMLElement>(CONTROLES);
    if (enCampo) return enCampo;
    for (let previo = el.previousElementSibling; previo; previo = previo.previousElementSibling) {
      const c = previo.matches(CONTROLES) ? (previo as HTMLElement) : previo.querySelector<HTMLElement>(CONTROLES);
      if (c) return c;
    }
    return null;
  }

  private enfocarPendiente(): void {
    const p = this.pendiente;
    if (!p) return;
    if (Date.now() > p.hasta || !p.form.isConnected) { this.pendiente = null; return; }
    const invalido = p.form.querySelector<HTMLElement>('[aria-invalid="true"]');
    if (!invalido) return;
    this.pendiente = null;
    invalido.focus();
  }
}
