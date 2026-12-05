import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, input, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { Icono } from '@shared/icono';
import { Pestanas } from '@shared/pestanas';

export interface SeccionManual { clave: string; titulo: string; pregunta: string; resumen: string; pasos: string[]; notas: string[] | null; ruta: string | null; etiquetas: string; }
export interface CapituloManual { clave: string; titulo: string; icono: string; resumen: string; secciones: SeccionManual[]; }
export interface LeccionManual { clave: string; titulo: string; resumen: string; guion: string; secciones: string[]; ruta: string | null; video: string | null; audio: string; }
export interface RecorridoManual { clave: string; titulo: string; para: string; icono: string; lecciones: LeccionManual[]; }
interface Manual { asistente: { conIa: boolean }; capitulos: CapituloManual[]; recorridos: RecorridoManual[]; }
interface Fuente { capitulo: string; clave: string; titulo: string; ruta: string | null; }
interface Mensaje { rol: 'usuario' | 'asistente'; texto: string; fuentes?: Fuente[]; conIa?: boolean; }
type Modo = 'video' | 'audio' | 'texto';

const VISTAS = 'sgdi.manual.vistas';

export function sinTildes(t: string): string {
  return t.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
}

/** Frases del guion, para los subtítulos y la transcripción. */
export function frases(guion: string): string[] {
  return guion.match(/[^.!?]+[.!?]+(\s|$)|[^.!?]+$/g)?.map((f) => f.trim()).filter(Boolean) ?? [guion];
}

/** Frase que se está narrando, según el avance (0–1), repartiendo el tiempo por la longitud de cada frase. */
export function fraseActual(lista: string[], avance: number): number {
  const total = lista.reduce((s, f) => s + f.length, 0);
  let acumulado = 0;
  for (let i = 0; i < lista.length; i++) {
    acumulado += lista[i].length;
    if (avance * total < acumulado) return i;
  }
  return lista.length - 1;
}

/** Markdown mínimo y seguro para las respuestas: negritas, listas y párrafos (el texto se escapa antes). */
export function markdown(t: string): string {
  const esc = t.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
  const enLinea = (s: string) => s.replace(/\*\*(.+?)\*\*/g, '<b>$1</b>').replace(/`([^`]+)`/g, '<code>$1</code>');
  const salida: string[] = [];
  let lista: 'ol' | 'ul' | null = null;
  const cerrar = () => { if (lista) { salida.push(`</${lista}>`); lista = null; } };
  for (const linea of esc.split(/\r?\n/)) {
    const num = /^\s*\d+[.)]\s+(.*)$/.exec(linea);
    const vin = /^\s*[-*•]\s+(.*)$/.exec(linea);
    if (num || vin) {
      const tipo = num ? 'ol' : 'ul';
      if (lista !== tipo) { cerrar(); salida.push(`<${tipo}>`); lista = tipo; }
      salida.push(`<li>${enLinea((num ?? vin)![1])}</li>`);
    } else if (linea.trim()) { cerrar(); salida.push(`<p>${enLinea(linea.trim())}</p>`); }
    else cerrar();
  }
  cerrar();
  return salida.join('');
}

/**
 * Manual interactivo: lecciones narradas por la asistente virtual (video con avatar o, si no está, solo voz), el manual por
 * capítulos con búsqueda y una asistente que responde preguntas con el contenido del manual (con la IA configurada en
 * Integraciones, o con búsqueda si no la hay). Cada persona ve lo que corresponde a sus permisos.
 */
@Component({
  selector: 'app-manual',
  imports: [FormsModule, RouterLink, Icono, Pestanas],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Ayuda</div><h1>Manual interactivo</h1>
        <p>Aprenda a usar el sistema con lecciones narradas, consulte el manual por temas o pregúntele a la asistente.</p></div>
    </div>

    @if (cargando()) { <div class="tarjeta tenue">Cargando el manual…</div> }
    @else if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" [tam]="18" /><span>{{ error() }}</span></div> }
    @else {
      <div class="manual">
        <div class="principal">
          <div class="pestanas" appPestanas="panel-manual" aria-label="Secciones del manual">
            <button type="button" role="tab" [attr.aria-selected]="vista() === 'lecciones'" (click)="vista.set('lecciones')"><app-icono nombre="square-play" [tam]="15" />Lecciones narradas</button>
            <button type="button" role="tab" [attr.aria-selected]="vista() === 'capitulos'" (click)="vista.set('capitulos')"><app-icono nombre="book-open" [tam]="15" />Manual por temas</button>
          </div>

          <div id="panel-manual">
            @if (vista() === 'lecciones') {
              @if (leccion(); as l) {
                <section class="tarjeta reproductor" aria-labelledby="titulo-leccion">
                  <div class="tarjeta-cab">
                    <div>
                      <div class="ceja">{{ actual()!.r.titulo }} · lección {{ actual()!.i + 1 }} de {{ actual()!.r.lecciones.length }}</div>
                      <h2 id="titulo-leccion">{{ l.titulo }}</h2>
                    </div>
                    <button class="btn sec chico" type="button" (click)="cerrarLeccion()"><app-icono nombre="x" [tam]="14" />Cerrar</button>
                  </div>
                  <div class="escena">
                    <div class="pantalla-avatar">
                      @if (modo() === 'video') {
                        <video #medio [src]="l.video" controls playsinline preload="metadata" [attr.aria-label]="'Video de la lección ' + l.titulo"
                               (error)="sinVideo()" (timeupdate)="avance($event)" (ended)="terminada()" (play)="sonando.set(true)" (pause)="sonando.set(false)"></video>
                      } @else {
                        <div class="avatar-voz" [class.habla]="sonando()" aria-hidden="true"><app-icono nombre="bot" [tam]="56" /></div>
                        @if (modo() === 'audio') {
                          <audio #medio [src]="l.audio" controls preload="metadata" [attr.aria-label]="'Narración de la lección ' + l.titulo"
                                 (error)="sinAudio()" (timeupdate)="avance($event)" (ended)="terminada()" (play)="sonando.set(true)" (pause)="sonando.set(false)"></audio>
                        } @else {
                          <p class="pequeno tenue centro">La narración de esta lección aún no está disponible. Puede leerla a la derecha.</p>
                        }
                      }
                      @if (subtitulos() && modo() !== 'texto') {
                        <div class="subtitulo" aria-hidden="true">{{ frasesLeccion()[frase()] }}</div>
                      }
                    </div>
                    <div class="guion">
                      <div class="fila-btn">
                        <button class="btn sec chico" type="button" [attr.aria-pressed]="subtitulos()" (click)="subtitulos.set(!subtitulos())">
                          <app-icono nombre="captions" [tam]="14" />Subtítulos</button>
                        @if (l.ruta) { <a class="btn sec chico" [routerLink]="l.ruta"><app-icono nombre="chevron-right" [tam]="14" />Ir a la pantalla</a> }
                      </div>
                      <h3 class="pequeno">Transcripción</h3>
                      <ol class="transcripcion">
                        @for (f of frasesLeccion(); track $index) {
                          <li [class.activa]="$index === frase() && modo() !== 'texto'">
                            <button type="button" (click)="irAFrase($index)" [disabled]="modo() === 'texto'">{{ f }}</button>
                          </li>
                        }
                      </ol>
                      @if (seccionesDe(l).length) {
                        <p class="pequeno tenue">En el manual:
                          @for (s of seccionesDe(l); track s.clave; let ultimo = $last) {
                            <button class="enlace" type="button" (click)="abrirSeccion(s.clave)">{{ s.titulo }}</button>@if (!ultimo) {, }
                          }
                        </p>
                      }
                    </div>
                  </div>
                  <div class="fila-btn navegacion">
                    <button class="btn sec" type="button" [disabled]="!anterior()" (click)="mover(-1)"><app-icono nombre="chevron-left" [tam]="16" />Anterior</button>
                    <button class="btn" type="button" [disabled]="!siguiente()" (click)="mover(1)">Siguiente<app-icono nombre="chevron-right" [tam]="16" /></button>
                  </div>
                </section>
              }
              <div class="recorridos">
                @for (r of manual()!.recorridos; track r.clave) {
                  <section class="tarjeta recorrido" [attr.aria-labelledby]="'rec-' + r.clave">
                    <div class="rec-cab">
                      <span class="rec-icono"><app-icono [nombre]="r.icono" [tam]="20" /></span>
                      <div><h2 [id]="'rec-' + r.clave">{{ r.titulo }}</h2><p class="pequeno tenue">{{ r.para }}</p></div>
                      <span class="pastilla" [class.ok]="vistasDe(r) === r.lecciones.length">{{ vistasDe(r) }}/{{ r.lecciones.length }}</span>
                    </div>
                    <ol class="lecciones">
                      @for (l of r.lecciones; track l.clave; let i = $index) {
                        <li>
                          <button type="button" (click)="abrir(r, i)" [class.actual]="actual()?.r === r && actual()?.i === i">
                            <app-icono [nombre]="vistas().has(r.clave + '/' + l.clave) ? 'circle-check' : 'play'" [tam]="16" />
                            <span><b>{{ l.titulo }}</b><small class="tenue">{{ l.resumen }}</small></span>
                          </button>
                        </li>
                      }
                    </ol>
                  </section>
                }
              </div>
            } @else {
              <div class="tarjeta">
                <label class="campo"><span>Buscar en el manual</span>
                  <input type="search" [ngModel]="filtro()" (ngModelChange)="filtro.set($event)" placeholder="Por ejemplo: firmar, expediente, préstamo" /></label>
              </div>
              @for (c of capitulosFiltrados(); track c.clave) {
                <section class="tarjeta capitulo" [attr.aria-labelledby]="'cap-' + c.clave">
                  <div class="rec-cab">
                    <span class="rec-icono"><app-icono [nombre]="c.icono" [tam]="20" /></span>
                    <div><h2 [id]="'cap-' + c.clave">{{ c.titulo }}</h2><p class="pequeno tenue">{{ c.resumen }}</p></div>
                  </div>
                  @for (s of c.secciones; track s.clave) {
                    <details class="seccion" [id]="'sec-' + s.clave" [open]="abierta() === s.clave || !!filtro()">
                      <summary><b>{{ s.titulo }}</b> <span class="tenue">— {{ s.pregunta }}</span></summary>
                      <p>{{ s.resumen }}</p>
                      <ol>@for (p of s.pasos; track $index) { <li>{{ p }}</li> }</ol>
                      @for (n of s.notas ?? []; track $index) { <p class="nota pequeno"><app-icono nombre="info" [tam]="14" />{{ n }}</p> }
                      <div class="fila-btn">
                        @if (s.ruta) { <a class="btn sec chico" [routerLink]="s.ruta"><app-icono nombre="chevron-right" [tam]="14" />Ir a la pantalla</a> }
                        <button class="btn sec chico" type="button" (click)="preguntar(s.pregunta)"><app-icono nombre="sparkles" [tam]="14" />Preguntar a la asistente</button>
                      </div>
                    </details>
                  }
                </section>
              } @empty {
                <div class="tarjeta tenue">No hay temas que coincidan con «{{ filtro() }}». Pruebe a preguntarle a la asistente.</div>
              }
            }
          </div>
        </div>

        <aside class="tarjeta chat" aria-labelledby="titulo-chat">
          <div class="chat-cab">
            <span class="rec-icono"><app-icono nombre="bot" [tam]="20" /></span>
            <div><h2 id="titulo-chat">Asistente del manual</h2>
              @if (manual()!.asistente.conIa) { <span class="pastilla ia"><app-icono nombre="sparkles" [tam]="12" />Con inteligencia artificial</span> }
              @else { <span class="pastilla" title="La IA no está configurada: responde con las secciones del manual que mejor coinciden">Búsqueda en el manual</span> }
            </div>
          </div>
          <div class="mensajes" #mensajesEl aria-live="polite">
            @if (!mensajes().length) {
              <p class="pequeno tenue">Hola. Pregúnteme cómo hacer algo en el sistema y le respondo con lo que dice el manual.</p>
              <div class="sugerencias">
                @for (s of sugerencias(); track s) { <button class="pastilla" type="button" (click)="preguntar(s)">{{ s }}</button> }
              </div>
            }
            @for (m of mensajes(); track $index) {
              <div class="mensaje" [class.usuario]="m.rol === 'usuario'">
                @if (m.rol === 'usuario') { <p>{{ m.texto }}</p> }
                @else {
                  <div class="md" [innerHTML]="html(m.texto)"></div>
                  @if (m.fuentes?.length) {
                    <div class="fuentes">
                      @for (f of m.fuentes; track f.clave) {
                        <button class="pastilla info" type="button" (click)="abrirSeccion(f.clave)" [title]="f.capitulo"><app-icono nombre="book-open" [tam]="12" />{{ f.titulo }}</button>
                      }
                    </div>
                  }
                }
              </div>
            }
            @if (pensando()) { <div class="mensaje"><p class="tenue escribiendo">Buscando en el manual…</p></div> }
          </div>
          <form class="caja" (submit)="$event.preventDefault(); enviar()">
            <label class="sr" for="pregunta-manual">Su pregunta</label>
            <textarea id="pregunta-manual" rows="2" maxlength="500" [ngModel]="pregunta()" (ngModelChange)="pregunta.set($event)" name="pregunta"
                      placeholder="¿Cómo registro un documento?" (keydown.enter)="teclaEnter($event)"></textarea>
            <button class="btn" type="submit" [disabled]="pensando() || pregunta().trim().length < 2" aria-label="Enviar pregunta"><app-icono nombre="send" [tam]="16" /></button>
          </form>
          <p class="pequeno tenue aviso-ia">Las respuestas salen del manual; verifique siempre en la pantalla correspondiente.</p>
        </aside>
      </div>
    }
  `,
  styles: `
    .manual { display: grid; grid-template-columns: minmax(0, 1fr) 360px; gap: 1rem; align-items: start; }
    .principal { display: grid; gap: 1rem; min-width: 0; }
    #panel-manual { display: grid; gap: 1rem; }
    .recorridos { display: grid; grid-template-columns: repeat(auto-fill, minmax(280px, 1fr)); gap: 1rem; }
    .rec-cab { display: flex; gap: .75rem; align-items: flex-start; margin-bottom: .75rem; }
    .rec-cab > div { flex: 1; min-width: 0; }
    .rec-cab h2, .chat-cab h2 { font-size: 1rem; margin: 0; }
    .rec-icono { display: grid; place-items: center; width: 38px; height: 38px; flex: none; border-radius: 12px; background: var(--realce); color: var(--azul); }
    .lecciones { list-style: none; margin: 0; padding: 0; display: grid; gap: 4px; }
    .lecciones button { display: flex; gap: .6rem; align-items: flex-start; width: 100%; text-align: left; font: inherit; color: inherit; background: transparent; border: 1px solid transparent; border-radius: var(--r-md); padding: .5rem .6rem; cursor: pointer; }
    .lecciones button:hover, .lecciones button.actual { background: var(--sup-2); border-color: var(--borde-suave); }
    .lecciones button app-icono { margin-top: 2px; color: var(--azul); }
    .lecciones span { display: grid; gap: 2px; font-size: .86rem; }
    .lecciones small { font-size: .76rem; line-height: 1.35; }
    .reproductor h2 { font-size: 1.15rem; margin: 0; }
    .escena { display: grid; grid-template-columns: 260px minmax(0, 1fr); gap: 1.25rem; }
    .pantalla-avatar { position: relative; display: grid; gap: .6rem; align-content: start; justify-items: center; background: linear-gradient(180deg, #E9EEF6, color-mix(in srgb, var(--azul) 10%, #E9EEF6)); border-radius: var(--r-lg); padding: .6rem; min-height: 260px; }
    /* El servicio entrega 1920x1080 con la presentadora al centro: se muestra solo la franja central, en vertical. */
    .pantalla-avatar video { width: 100%; max-height: 400px; aspect-ratio: 17 / 25; object-fit: cover; object-position: 50% 30%; border-radius: var(--r-md); background: #E9EEF6; }
    .pantalla-avatar audio { width: 100%; }
    .avatar-voz { display: grid; place-items: center; width: 140px; height: 140px; margin-top: 1.5rem; border-radius: 50%; background: var(--blanco); color: var(--marino); box-shadow: 0 0 0 6px color-mix(in srgb, var(--oro) 35%, transparent); }
    .avatar-voz.habla { animation: latido 1.2s ease-in-out infinite; }
    @keyframes latido { 50% { box-shadow: 0 0 0 14px color-mix(in srgb, var(--oro) 20%, transparent); } }
    @media (prefers-reduced-motion: reduce) { .avatar-voz.habla { animation: none; } }
    .subtitulo { width: 100%; background: rgba(10, 18, 40, .82); color: #fff; font-size: .84rem; line-height: 1.4; padding: .45rem .6rem; border-radius: var(--r-md); text-align: center; }
    .centro { text-align: center; }
    .guion { display: grid; gap: .6rem; align-content: start; min-width: 0; }
    .guion h3 { margin: .25rem 0 0; }
    .transcripcion { list-style: none; margin: 0; padding: 0; display: grid; gap: 2px; max-height: 320px; overflow: auto; }
    .transcripcion button { font: inherit; font-size: .88rem; line-height: 1.5; text-align: left; color: var(--texto-suave); background: transparent; border: 0; border-left: 3px solid transparent; padding: .2rem .55rem; cursor: pointer; width: 100%; }
    .transcripcion button:disabled { cursor: default; color: var(--texto); }
    .transcripcion li.activa button { color: var(--texto); background: var(--realce); border-left-color: var(--oro); font-weight: 600; }
    .navegacion { justify-content: space-between; margin-top: 1rem; }
    .enlace { font: inherit; color: var(--azul); background: none; border: 0; padding: 0; text-decoration: underline; cursor: pointer; }
    .capitulo .seccion { border-top: 1px solid var(--borde-suave); padding: .65rem 0; }
    .seccion summary { cursor: pointer; font-size: .9rem; }
    .seccion p, .seccion ol { font-size: .87rem; margin: .5rem 0; }
    .seccion ol { padding-left: 1.3rem; display: grid; gap: 3px; }
    .nota { display: flex; gap: .4rem; align-items: flex-start; color: var(--texto-suave); }
    .chat { position: sticky; top: calc(var(--alto-barra, 64px) + 1rem); display: grid; grid-template-rows: auto minmax(0, 1fr) auto auto; gap: .75rem; max-height: calc(100vh - var(--alto-barra, 64px) - 2rem); padding: 1rem; }
    .chat-cab { display: flex; gap: .6rem; align-items: center; }
    .chat-cab > div { display: grid; gap: 4px; justify-items: start; }
    .mensajes { overflow: auto; display: grid; gap: .6rem; align-content: start; min-height: 220px; padding-right: 2px; }
    .sugerencias { display: flex; flex-wrap: wrap; gap: 6px; }
    .sugerencias button { cursor: pointer; border: 1px solid var(--borde-suave); font: inherit; font-size: .76rem; white-space: normal; text-align: left; }
    .mensaje { background: var(--sup-2); border-radius: 14px 14px 14px 4px; padding: .55rem .75rem; font-size: .86rem; max-width: 95%; }
    .mensaje.usuario { justify-self: end; background: var(--marino); color: #fff; border-radius: 14px 14px 4px 14px; }
    .mensaje p { margin: 0; }
    .md :is(p, ol, ul) { margin: 0 0 .45rem; }
    .md :is(ol, ul) { padding-left: 1.2rem; display: grid; gap: 2px; }
    .md > :last-child { margin-bottom: 0; }
    .fuentes { display: flex; flex-wrap: wrap; gap: 4px; margin-top: .45rem; }
    .fuentes button { cursor: pointer; border: 0; font: inherit; font-size: .72rem; }
    .escribiendo { animation: parpadeo 1.2s ease-in-out infinite; }
    @keyframes parpadeo { 50% { opacity: .45; } }
    .caja { display: flex; gap: .5rem; align-items: flex-end; }
    .caja textarea { flex: 1; resize: none; font: inherit; font-size: .88rem; padding: .5rem .6rem; border: 1px solid var(--borde-campo, var(--borde)); border-radius: var(--r-md); background: var(--blanco); color: var(--texto); }
    .caja .btn { min-width: 44px; padding-inline: .7rem; }
    .aviso-ia { margin: 0; font-size: .72rem; }
    @media (max-width: 1100px) { .manual { grid-template-columns: 1fr; } .chat { position: static; max-height: none; } .mensajes { max-height: 420px; } }
    @media (max-width: 700px) { .escena { grid-template-columns: 1fr; } }
  `,
})
export class ManualPagina {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly medio = viewChild<ElementRef<HTMLMediaElement>>('medio');
  private readonly mensajesEl = viewChild<ElementRef<HTMLElement>>('mensajesEl');

  /** Enlaces directos: /manual?leccion=documentos/registrar o /manual?seccion=firma-digital o /manual?pregunta=… */
  readonly leccionInicial = input<string | undefined>(undefined, { alias: 'leccion' });
  readonly seccionInicial = input<string | undefined>(undefined, { alias: 'seccion' });

  protected readonly manual = signal<Manual | null>(null);
  protected readonly cargando = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly vista = signal<'lecciones' | 'capitulos'>('lecciones');

  protected readonly actual = signal<{ r: RecorridoManual; i: number } | null>(null);
  protected readonly leccion = computed(() => { const a = this.actual(); return a ? a.r.lecciones[a.i] : null; });
  protected readonly anterior = computed(() => { const a = this.actual(); return !!a && a.i > 0; });
  protected readonly siguiente = computed(() => { const a = this.actual(); return !!a && a.i < a.r.lecciones.length - 1; });
  protected readonly modo = signal<Modo>('video');
  protected readonly sonando = signal(false);
  protected readonly subtitulos = signal(true);
  protected readonly progreso = signal(0);
  protected readonly frasesLeccion = computed(() => frases(this.leccion()?.guion ?? ''));
  protected readonly frase = computed(() => fraseActual(this.frasesLeccion(), this.progreso()));
  protected readonly vistas = signal<Set<string>>(this.leerVistas());

  protected readonly filtro = signal('');
  protected readonly abierta = signal<string | null>(null);
  protected readonly capitulosFiltrados = computed(() => {
    const caps = this.manual()?.capitulos ?? [];
    const palabras = sinTildes(this.filtro()).split(/\s+/).filter((p) => p.length >= 2);
    if (!palabras.length) return caps;
    return caps.map((c) => ({
      ...c,
      secciones: c.secciones.filter((s) => {
        const texto = sinTildes([s.titulo, s.pregunta, s.resumen, s.etiquetas, ...s.pasos, ...(s.notas ?? [])].join(' '));
        return palabras.every((p) => texto.includes(p));
      }),
    })).filter((c) => c.secciones.length);
  });

  protected readonly mensajes = signal<Mensaje[]>([]);
  protected readonly pregunta = signal('');
  protected readonly pensando = signal(false);
  protected readonly sugerencias = computed(() => (this.manual()?.capitulos ?? []).flatMap((c) => c.secciones.slice(0, 1).map((s) => s.pregunta)).slice(0, 4));

  constructor() {
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      const m = await firstValueFrom(this.http.get<Manual>('/api/manual'));
      this.manual.set(m);
      const [rec, lec] = (this.leccionInicial() ?? '').split('/');
      const r = m.recorridos.find((x) => x.clave === rec);
      if (r) this.abrir(r, Math.max(0, r.lecciones.findIndex((l) => l.clave === lec)));
      if (this.seccionInicial()) this.abrirSeccion(this.seccionInicial()!);
    } catch (e) {
      this.error.set(mensajeError(e, 'No se pudo cargar el manual.'));
    } finally {
      this.cargando.set(false);
    }
  }

  // ───────── Lecciones ─────────

  protected abrir(r: RecorridoManual, i: number): void {
    this.actual.set({ r, i });
    this.modo.set(r.lecciones[i].video ? 'video' : 'audio');
    this.progreso.set(0);
    this.sonando.set(false);
    void this.router.navigate([], { queryParams: { leccion: `${r.clave}/${r.lecciones[i].clave}`, seccion: null }, replaceUrl: true });
    setTimeout(() => this.host.nativeElement.querySelector('.reproductor')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  protected mover(d: number): void {
    const a = this.actual();
    if (a) this.abrir(a.r, a.i + d);
  }

  protected cerrarLeccion(): void {
    this.actual.set(null);
    void this.router.navigate([], { queryParams: { leccion: null }, replaceUrl: true });
  }

  protected sinVideo(): void { this.modo.set('audio'); }
  protected sinAudio(): void { this.modo.set('texto'); }

  protected avance(e: Event): void {
    const m = e.target as HTMLMediaElement;
    if (m.duration > 0) this.progreso.set(m.currentTime / m.duration);
  }

  protected irAFrase(i: number): void {
    const m = this.medio()?.nativeElement;
    const lista = this.frasesLeccion();
    if (!m || !(m.duration > 0)) return;
    const total = lista.reduce((s, f) => s + f.length, 0);
    const antes = lista.slice(0, i).reduce((s, f) => s + f.length, 0);
    m.currentTime = (antes / total) * m.duration + 0.05;
    void m.play().catch(() => undefined);
  }

  protected terminada(): void {
    const a = this.actual();
    this.sonando.set(false);
    if (!a) return;
    const v = new Set(this.vistas());
    v.add(`${a.r.clave}/${a.r.lecciones[a.i].clave}`);
    this.vistas.set(v);
    try { localStorage.setItem(VISTAS, JSON.stringify([...v])); } catch { /* sin almacenamiento */ }
  }

  protected vistasDe(r: RecorridoManual): number {
    return r.lecciones.filter((l) => this.vistas().has(`${r.clave}/${l.clave}`)).length;
  }

  protected seccionesDe(l: LeccionManual): SeccionManual[] {
    const todas = (this.manual()?.capitulos ?? []).flatMap((c) => c.secciones);
    return l.secciones.map((k) => todas.find((s) => s.clave === k)).filter((s): s is SeccionManual => !!s);
  }

  private leerVistas(): Set<string> {
    try { return new Set(JSON.parse(localStorage.getItem(VISTAS) ?? '[]') as string[]); } catch { return new Set(); }
  }

  // ───────── Capítulos ─────────

  protected abrirSeccion(clave: string): void {
    this.medio()?.nativeElement.pause();
    this.filtro.set('');
    this.abierta.set(clave);
    this.vista.set('capitulos');
    setTimeout(() => {
      const el = this.host.nativeElement.querySelector<HTMLElement>(`#sec-${CSS.escape(clave)}`);
      el?.scrollIntoView({ behavior: 'smooth', block: 'center' });
      el?.querySelector('summary')?.focus();
    });
  }

  // ───────── Asistente ─────────

  protected html(t: string): string { return markdown(t); }

  protected teclaEnter(e: Event): void {
    const k = e as KeyboardEvent;
    if (k.shiftKey) return;
    k.preventDefault();
    void this.enviar();
  }

  protected preguntar(texto: string): void {
    this.pregunta.set(texto);
    void this.enviar();
  }

  protected async enviar(): Promise<void> {
    const texto = this.pregunta().trim();
    if (texto.length < 2 || this.pensando()) return;
    const historial = this.mensajes().slice(-6).map((m) => ({ rol: m.rol, texto: m.texto.slice(0, 2000) }));
    this.mensajes.update((l) => [...l, { rol: 'usuario', texto }]);
    this.pregunta.set('');
    this.pensando.set(true);
    this.bajar();
    try {
      const r = await firstValueFrom(this.http.post<{ respuesta: string; fuentes: Fuente[]; conIa: boolean }>('/api/manual/preguntar', { pregunta: texto, historial }));
      this.mensajes.update((l) => [...l, { rol: 'asistente', texto: r.respuesta, fuentes: r.fuentes, conIa: r.conIa }]);
    } catch (e) {
      this.mensajes.update((l) => [...l, { rol: 'asistente', texto: mensajeError(e, 'No pude responder en este momento. Intente de nuevo en un momento.') }]);
    } finally {
      this.pensando.set(false);
      this.bajar();
    }
  }

  private bajar(): void {
    setTimeout(() => { const el = this.mensajesEl()?.nativeElement; if (el) el.scrollTop = el.scrollHeight; });
  }
}
