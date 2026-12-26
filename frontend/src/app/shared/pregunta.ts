import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, signal, untracked, viewChild } from '@angular/core';
import { Icono } from './icono';

/** Opciones de una pregunta de confirmación. */
export interface OpcionesPregunta { titulo?: string; aceptar?: string; peligro?: boolean; }

interface Pedido extends OpcionesPregunta { texto: string; resolver: (ok: boolean) => void; }
const pendiente = signal<Pedido | null>(null);
const cola: Pedido[] = [];
let montado = 0;

/**
 * Pide confirmación con el diálogo del sistema (en lugar del «Aceptar/Cancelar» del navegador).
 * Si en la pantalla no hay diálogo montado, se recurre al del navegador para no perder la confirmación.
 */
export function preguntar(texto: string, opciones: OpcionesPregunta = {}): Promise<boolean> {
  if (!montado) return Promise.resolve(window.confirm(texto));
  return new Promise<boolean>((resolver) => {
    const p: Pedido = { ...opciones, texto, resolver };
    if (pendiente()) cola.push(p); else pendiente.set(p);
  });
}

const PELIGROSOS = /^(eliminar|borrar|quitar|descartar|destruir|anular|cancelar|levantar|terminar|reemplazar|desactivar)\b/i;

/** Separa «¿Quitar X? Detalle…» en la pregunta y el detalle, y saca el verbo para el botón. */
export function partesPregunta(texto: string, op: OpcionesPregunta = {}): { titulo: string; detalle: string; aceptar: string; descartar: string; peligro: boolean } {
  const t = texto.trim();
  let titulo = op.titulo ?? '';
  let detalle = t;
  if (!titulo) {
    const m = /^(¿[^?]+\?)\s*([\s\S]*)$/.exec(t);
    if (m) { titulo = m[1]; detalle = m[2]; }
    else {
      // «Se hará X. ¿Continuar?»: la pregunta va al final.
      const f = /^([\s\S]*?)\s*(¿[^?]+\?)$/.exec(t);
      if (f && f[1]) { titulo = f[2]; detalle = f[1]; } else { titulo = 'Confirme'; detalle = t; }
    }
  }
  const verbo = /^¿\s*([A-Za-zÁÉÍÓÚáéíóúÑñ]+)/.exec(titulo)?.[1] ?? '';
  const generico = !verbo || /^(continuar|seguir)$/i.test(verbo);
  const peligro = op.peligro ?? PELIGROSOS.test(verbo);
  let aceptar = op.aceptar ?? (generico ? 'Continuar' : verbo[0].toUpperCase() + verbo.slice(1).toLowerCase());
  // «¿Cancelar el flujo?» con botones «Cancelar / Cancelar» confunde.
  const descartar = /^cancelar$/i.test(aceptar) ? 'Volver' : 'Cancelar';
  if (/^cancelar$/i.test(aceptar)) aceptar = 'Sí, cancelar';
  return { titulo, detalle, aceptar, descartar, peligro };
}

@Component({
  selector: 'app-pregunta',
  imports: [Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <dialog #dlg class="dlg-pregunta" aria-labelledby="tit-pregunta" [attr.aria-describedby]="partes()?.detalle ? 'det-pregunta' : null" (cancel)="$event.preventDefault(); responder(false)">
      @if (partes(); as p) {
        <div class="dlg-cab"><div><h2 id="tit-pregunta">{{ p.titulo }}</h2></div>
          <button class="cerrar" type="button" (click)="responder(false)" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        @if (p.detalle) {
          <div class="dlg-cuerpo">
            <p id="det-pregunta" class="pregunta-detalle">
              @if (p.peligro) { <app-icono nombre="triangle-alert" [tam]="18" /> }
              <span>{{ p.detalle }}</span></p>
          </div>
        }
        <div class="dlg-pie">
          <button class="btn sec" type="button" (click)="responder(false)">{{ p.descartar }}</button>
          <button class="btn" type="button" [class.peligro]="p.peligro" (click)="responder(true)" #aceptar>{{ p.aceptar }}</button>
        </div>
      }
    </dialog>
  `,
})
export class Pregunta {
  private readonly dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  private readonly btnAceptar = viewChild<ElementRef<HTMLButtonElement>>('aceptar');
  protected readonly partes = computed(() => { const p = pendiente(); return p ? partesPregunta(p.texto, p) : null; });

  constructor() {
    montado++;
    effect(() => {
      const p = pendiente();
      const d = this.dlg().nativeElement;
      untracked(() => {
        if (p && !d.open) {
          d.showModal();
          // En lo peligroso el foco queda en «Cancelar»; en lo demás, en la acción.
          setTimeout(() => (this.partes()?.peligro ? d.querySelector<HTMLButtonElement>('.dlg-pie .sec') : this.btnAceptar()?.nativeElement)?.focus());
        } else if (!p && d.open) d.close();
      });
    });
  }

  ngOnDestroy(): void { montado--; }

  protected responder(ok: boolean): void {
    const p = pendiente();
    if (!p) return;
    pendiente.set(cola.shift() ?? null);
    p.resolver(ok);
  }
}
