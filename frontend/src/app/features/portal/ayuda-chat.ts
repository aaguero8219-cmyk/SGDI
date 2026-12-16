import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { Icono } from '@shared/icono';
import { markdown } from '@shared/markdown';

interface Fuente { capitulo: string; clave: string; titulo: string; ruta: string | null; }
interface Mensaje { rol: 'usuario' | 'asistente'; texto: string; fuentes?: Fuente[]; }

/**
 * Chat de ayuda del portal: responde dudas sobre cómo hacer los trámites con la guía del portal. No tiene acceso a ningún
 * trámite ni dato de nadie (el servidor solo recibe la pregunta). La conversación vive en la página: no se guarda.
 */
@Component({
  selector: 'app-ayuda-chat',
  imports: [FormsModule, RouterLink, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    :host { position: fixed; right: 1rem; bottom: 1rem; z-index: 60; }
    .ac-boton { display: inline-flex; align-items: center; gap: .45rem; border: 0; border-radius: 999px; padding: .7rem 1rem; background: var(--pt-primario, #1d2958);
      color: #fff; font: 600 .95rem/1 inherit; box-shadow: 0 8px 24px rgba(11, 31, 75, .25); cursor: pointer; }
    .ac-panel { width: min(380px, calc(100vw - 2rem)); height: min(540px, calc(100vh - 6rem)); background: #fff; border: 1px solid #e2e7f0; border-radius: 14px;
      box-shadow: 0 16px 40px rgba(11, 31, 75, .22); display: grid; grid-template-rows: auto 1fr auto; overflow: hidden; }
    .ac-cab { display: flex; justify-content: space-between; align-items: center; gap: .5rem; padding: .75rem .9rem; background: var(--pt-primario, #1d2958); color: #fff; }
    .ac-cab b { display: block; } .ac-cab small { opacity: .85; font-size: .78rem; }
    .ac-cab button { background: transparent; border: 0; color: #fff; cursor: pointer; padding: .2rem; }
    .ac-lista { overflow-y: auto; padding: .8rem; display: grid; gap: .6rem; align-content: start; }
    .ac-msg { max-width: 88%; padding: .55rem .75rem; border-radius: 12px; font-size: .92rem; line-height: 1.45; }
    .ac-msg :is(p, ol, ul) { margin: .2rem 0; } .ac-msg :is(ol, ul) { padding-left: 1.2rem; }
    .ac-usuario { justify-self: end; background: #eef2fb; }
    .ac-asistente { justify-self: start; background: #f8fafc; border: 1px solid #e2e7f0; }
    .ac-fuentes { display: flex; flex-wrap: wrap; gap: .3rem; margin-top: .4rem; }
    .ac-fuentes :is(a, .ac-fuente) { font-size: .78rem; border: 1px solid #d6deec; border-radius: 999px; padding: .1rem .5rem; text-decoration: none; color: inherit; }
    .ac-sugerencias { display: flex; flex-wrap: wrap; gap: .35rem; }
    .ac-sugerencias button { border: 1px solid #d6deec; background: #fff; border-radius: 999px; padding: .3rem .6rem; font: inherit; font-size: .82rem; cursor: pointer; }
    .ac-form { display: flex; gap: .4rem; padding: .6rem; border-top: 1px solid #e2e7f0; }
    .ac-form input { flex: 1; min-width: 0; border: 1px solid #d6deec; border-radius: 10px; padding: .5rem .6rem; font: inherit; }
    .ac-form button { border: 0; border-radius: 10px; background: var(--pt-primario, #1d2958); color: #fff; padding: 0 .75rem; cursor: pointer; }
    .ac-nota { font-size: .75rem; color: #64748b; padding: 0 .9rem .5rem; margin: 0; }
  `,
  template: `
    @if (abierto()) {
      <section class="ac-panel" role="dialog" aria-label="Ayuda del portal">
        <div class="ac-cab"><div><b>¿En qué le ayudo?</b><small>Respuestas sobre cómo usar el portal</small></div>
          <button type="button" (click)="abierto.set(false)" aria-label="Cerrar la ayuda"><app-icono nombre="x" [tam]="18" /></button></div>
        <div class="ac-lista" #lista aria-live="polite">
          <div class="ac-msg ac-asistente"><p>Hola. Puedo explicarle cómo presentar una solicitud, consultarla, crear su cuenta o reservar una cita.</p>
            <p>No veo los trámites de nadie: para saber cómo va el suyo use la consulta con número y clave o «Mis solicitudes». No escriba aquí claves ni datos personales.</p></div>
          @if (!mensajes().length) {
            <div class="ac-sugerencias">
              @for (s of sugerencias; track s) { <button type="button" (click)="preguntar(s)">{{ s }}</button> }
            </div>
          }
          @for (m of mensajes(); track $index) {
            <div class="ac-msg" [class.ac-usuario]="m.rol === 'usuario'" [class.ac-asistente]="m.rol === 'asistente'">
              @if (m.rol === 'asistente') { <div [innerHTML]="md(m.texto)"></div> } @else { {{ m.texto }} }
              @if (m.fuentes?.length) {
                <div class="ac-fuentes">
                  @for (f of m.fuentes; track f.clave) {
                    @if (f.ruta) { <a [routerLink]="f.ruta" (click)="abierto.set(false)">{{ f.titulo }}</a> } @else { <span class="ac-fuente">{{ f.titulo }}</span> }
                  }
                </div>
              }
            </div>
          }
          @if (pensando()) { <div class="ac-msg ac-asistente" aria-busy="true">Buscando en la guía…</div> }
        </div>
        <div>
          <form class="ac-form" (ngSubmit)="preguntar(texto())" novalidate>
            <input name="pregunta" maxlength="500" placeholder="Escriba su pregunta" aria-label="Su pregunta" autocomplete="off" [ngModel]="texto()" (ngModelChange)="texto.set($event)" />
            <button type="submit" [disabled]="pensando() || texto().trim().length < 2" aria-label="Enviar"><app-icono nombre="send" [tam]="16" /></button>
          </form>
          <p class="ac-nota">La conversación no se guarda.</p>
        </div>
      </section>
    } @else {
      <button class="ac-boton" type="button" (click)="abrir()"><app-icono nombre="message-square-quote" [tam]="18" />Ayuda</button>
    }
  `,
})
export class AyudaChat {
  private readonly http = inject(HttpClient);
  private readonly lista = viewChild<ElementRef<HTMLElement>>('lista');
  protected readonly abierto = signal(false);
  protected readonly mensajes = signal<Mensaje[]>([]);
  protected readonly texto = signal('');
  protected readonly pensando = signal(false);
  protected readonly md = markdown;
  protected readonly sugerencias = ['¿Cómo presento una solicitud sin cuenta?', '¿Cómo consulto mi solicitud?', '¿Cuánto tarda la respuesta?', '¿Cómo reservo una cita?'];

  protected abrir(): void { this.abierto.set(true); }

  protected async preguntar(t: string): Promise<void> {
    const pregunta = t.trim();
    if (pregunta.length < 2 || this.pensando()) return;
    const historial = this.mensajes().slice(-6).map((m) => ({ rol: m.rol, texto: m.texto.slice(0, 2000) }));
    this.mensajes.update((l) => [...l, { rol: 'usuario', texto: pregunta }]);
    this.texto.set(''); this.pensando.set(true); this.bajar();
    try {
      const r = await firstValueFrom(this.http.post<{ respuesta: string; fuentes: Fuente[] }>('/api/ciudadano/ayuda', { pregunta, historial }));
      this.mensajes.update((l) => [...l, { rol: 'asistente', texto: r.respuesta, fuentes: r.fuentes }]);
    } catch (e) {
      this.mensajes.update((l) => [...l, { rol: 'asistente', texto: mensajeError(e, 'No pude responder ahora. Intente de nuevo en un momento.') }]);
    } finally { this.pensando.set(false); this.bajar(); }
  }

  private bajar(): void { setTimeout(() => { const el = this.lista()?.nativeElement; if (el) el.scrollTop = el.scrollHeight; }); }
}
