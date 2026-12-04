import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, effect, inject, input, output, signal, untracked } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { Icono } from './icono';

/** Respuesta de los endpoints …/editor: dónde está el servidor de documentos y la configuración firmada. */
export interface EditorOficina { urlPublica: string; modo: 'edicion' | 'revision' | 'lectura'; configuracion: Record<string, unknown>; }

interface DocEditor { destroyEditor(): void; }
interface DocsApi { DocEditor: new (id: string, config: Record<string, unknown>) => DocEditor; }

/** Carga una sola vez el script del editor (api.js) del servidor de documentos. */
const scripts = new Map<string, Promise<DocsApi>>();
function cargarApi(urlPublica: string): Promise<DocsApi> {
  const src = `${urlPublica.replace(/\/$/, '')}/web-apps/apps/api/documents/api.js`;
  let p = scripts.get(src);
  if (!p) {
    p = new Promise<DocsApi>((ok, falla) => {
      const s = document.createElement('script');
      s.src = src;
      s.async = true;
      s.onload = () => ((window as unknown as { DocsAPI?: DocsApi }).DocsAPI ? ok((window as unknown as { DocsAPI: DocsApi }).DocsAPI) : falla(new Error('api')));
      s.onerror = () => { scripts.delete(src); falla(new Error('red')); };
      document.head.appendChild(s);
    });
    scripts.set(src, p);
  }
  return p;
}

let contador = 0;

/**
 * Editor de documentos tipo Word incrustado (ONLYOFFICE Docs). Pide su configuración firmada a la API (`url`) y la vuelve
 * a pedir cuando cambia `recarga` (otra sesión de edición: cambió el estado, se subió un .docx, etc.).
 * Con «Pantalla completa» ocupa toda la ventana, como un procesador de texto de escritorio.
 */
@Component({
  selector: 'app-editor-oficina',
  imports: [Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'editor-oficina', '[class.completo]': 'completo()', '(document:keydown.escape)': 'salirCompleto()' },
  template: `
    <div class="eo-barra">
      <span class="eo-modo">
        @switch (modo()) {
          @case ('edicion') { <app-icono nombre="pen-line" [tam]="14" />Edición: los cambios se guardan solos }
          @case ('revision') { <app-icono nombre="list-checks" [tam]="14" />Revisión: sus cambios quedan marcados (control de cambios) y puede comentar }
          @case ('lectura') { <app-icono nombre="eye" [tam]="14" />Solo lectura }
        }
      </span>
      <ng-content />
      <button class="btn fantasma chico" type="button" (click)="completo.set(!completo())" [attr.aria-pressed]="completo()">
        <app-icono [nombre]="completo() ? 'minimize-2' : 'maximize-2'" [tam]="14" />{{ completo() ? 'Salir de pantalla completa' : 'Pantalla completa' }}</button>
    </div>
    <div class="eo-marco">
      @if (estado() === 'cargando') { <div class="eo-aviso"><span class="girando" aria-hidden="true"></span>Abriendo el editor…</div> }
      @if (estado() === 'error') {
        <div class="eo-aviso error" role="alert"><app-icono nombre="circle-alert" /><div><b>No se pudo abrir el editor.</b> {{ error() }}
          <button class="btn sec chico" type="button" (click)="abrir()">Reintentar</button></div></div> }
      <div [id]="idMarco"></div>
    </div>
  `,
})
export class EditorOficinaComponente {
  /** Endpoint que devuelve la configuración del editor (p. ej. /api/borradores/{id}/editor). */
  readonly url = input.required<string>();
  /** Cambie el valor para volver a abrir el editor con una configuración nueva. */
  readonly recarga = input<unknown>(0);
  readonly listo = output<EditorOficina['modo']>();
  /** El documento cambió dentro del editor (para mostrar «guardando…»). */
  readonly cambio = output<boolean>();

  private readonly http = inject(HttpClient);
  protected readonly idMarco = `editor-oficina-${++contador}`;
  protected readonly estado = signal<'cargando' | 'listo' | 'error'>('cargando');
  protected readonly error = signal('');
  protected readonly modo = signal<EditorOficina['modo']>('lectura');
  protected readonly completo = signal(false);
  private editor: DocEditor | null = null;
  private turno = 0;

  constructor() {
    effect(() => {
      this.url();
      this.recarga();
      untracked(() => void this.abrir());
    });
    inject(DestroyRef).onDestroy(() => this.cerrar());
  }

  protected salirCompleto(): void { this.completo.set(false); }

  private cerrar(): void {
    try { this.editor?.destroyEditor(); } catch { /* el marco ya no existe */ }
    this.editor = null;
  }

  async abrir(): Promise<void> {
    const turno = ++this.turno;
    this.cerrar();
    this.estado.set('cargando');
    try {
      const r = await firstValueFrom(this.http.get<EditorOficina>(this.url()));
      const api = await cargarApi(r.urlPublica);
      if (turno !== this.turno) return;
      this.modo.set(r.modo);
      // ONLYOFFICE reemplaza el elemento por su iframe: se recrea el contenedor en cada apertura.
      const marco = document.getElementById(this.idMarco)?.parentElement;
      if (!marco) return;
      const viejo = document.getElementById(this.idMarco) ?? marco.querySelector('iframe');
      const nuevo = document.createElement('div');
      nuevo.id = this.idMarco;
      if (viejo) viejo.replaceWith(nuevo); else marco.appendChild(nuevo);
      this.editor = new api.DocEditor(this.idMarco, {
        ...r.configuracion,
        events: {
          onDocumentReady: () => { this.estado.set('listo'); this.listo.emit(r.modo); },
          onDocumentStateChange: (e: { data: boolean }) => this.cambio.emit(e.data),
          onError: (e: { data: { errorDescription?: string } }) => { this.error.set(e.data?.errorDescription ?? ''); this.estado.set('error'); },
        },
      });
    } catch (e) {
      if (turno !== this.turno) return;
      this.error.set(e instanceof Error && (e.message === 'red' || e.message === 'api')
        ? 'El servidor de documentos no responde. Avise a soporte si continúa.' : mensajeError(e));
      this.estado.set('error');
    }
  }
}
