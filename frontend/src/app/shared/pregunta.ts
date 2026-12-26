import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, signal, untracked, viewChild } from '@angular/core';
import { Icono } from './icono';

/** Opciones de una pregunta de confirmación. */
export interface OpcionesPregunta { titulo?: string; aceptar?: string; peligro?: boolean; }

/** Campo de texto opcional del diálogo (para pedir un nombre, por ejemplo). */
export interface EntradaPregunta { etiqueta: string; valor?: string; minimo?: number; maximo?: number; ayuda?: string; }

interface Pedido extends OpcionesPregunta { texto: string; entrada?: EntradaPregunta; resolver: (ok: boolean, valor?: string) => void; }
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

/** Pide un texto corto con el diálogo del sistema; devuelve null si la persona cancela. */
export function pedirTexto(texto: string, entrada: EntradaPregunta, opciones: OpcionesPregunta = {}): Promise<string | null> {
  if (!montado) return Promise.resolve(window.prompt(texto, entrada.valor ?? ''));
  return new Promise<string | null>((resolver) => {
    const p: Pedido = { ...opciones, texto, entrada, resolver: (ok, valor) => resolver(ok ? (valor ?? '').trim() : null) };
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
    // La pregunta (esté al inicio, en medio o al final) es el título; lo demás, el detalle.
    const m = /¿[^?]+\?/.exec(t);
    if (m) { titulo = m[0]; detalle = [t.slice(0, m.index), t.slice(m.index + m[0].length)].map((x) => x.trim()).filter(Boolean).join(' '); }
    else { titulo = 'Confirme'; detalle = t; }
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
        @if (p.detalle || entrada()) {
          <div class="dlg-cuerpo">
            @if (p.detalle) {
              <p id="det-pregunta" class="pregunta-detalle">
                @if (p.peligro) { <app-icono nombre="triangle-alert" [tam]="18" /> }
                <span>{{ p.detalle }}</span></p>
            }
            @if (entrada(); as e) {
              <label class="campo"><span>{{ e.etiqueta }}</span>
                <input #campo [value]="valor()" (input)="valor.set($any($event.target).value)" (keydown.enter)="valida() && responder(true)" [attr.maxlength]="e.maximo ?? 200" />
                @if (e.ayuda) { <small class="ayuda">{{ e.ayuda }}</small> }</label>
            }
          </div>
        }
        <div class="dlg-pie">
          <button class="btn sec" type="button" (click)="responder(false)">{{ p.descartar }}</button>
          <button class="btn" type="button" [class.peligro]="p.peligro" [disabled]="!valida()" (click)="responder(true)" #aceptar>{{ p.aceptar }}</button>
        </div>
      }
    </dialog>
  `,
})
export class Pregunta {
  private readonly dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  private readonly btnAceptar = viewChild<ElementRef<HTMLButtonElement>>('aceptar');
  private readonly campo = viewChild<ElementRef<HTMLInputElement>>('campo');
  protected readonly partes = computed(() => { const p = pendiente(); return p ? partesPregunta(p.texto, p) : null; });
  protected readonly entrada = computed(() => pendiente()?.entrada ?? null);
  protected readonly valor = signal('');
  protected readonly valida = computed(() => { const e = this.entrada(); return !e || this.valor().trim().length >= (e.minimo ?? 1); });

  constructor() {
    montado++;
    effect(() => {
      const p = pendiente();
      const d = this.dlg().nativeElement;
      untracked(() => {
        if (p) this.valor.set(p.entrada?.valor ?? '');
        if (p && !d.open) {
          d.showModal();
          if (p.entrada) { setTimeout(() => { this.campo()?.nativeElement.focus(); this.campo()?.nativeElement.select(); }); return; }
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
    const valor = this.valor();
    pendiente.set(cola.shift() ?? null);
    p.resolver(ok, valor);
  }
}
