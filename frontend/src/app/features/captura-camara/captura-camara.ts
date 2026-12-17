import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, OnDestroy, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { CapturaPendiente } from '@core/captura-pendiente';
import { mensajeError } from '@core/interceptor';
import { Punto, enderezar, esquinasIniciales, filtroDocumento, ordenar, tamanoSalida } from '@core/perspectiva';
import { Icono } from '@shared/icono';

type Filtro = 'documento' | 'color';
interface Pagina { id: number; url: string; blob: Blob }

/** Lado más largo con que se trabaja la foto (las cámaras dan 4000 px o más; para leer un documento sobra con esto). */
const LADO_TRABAJO = 2200;

/**
 * Captura con la cámara del teléfono: se toma una foto por página, se ajustan las cuatro esquinas de la hoja y se endereza
 * (corrección de perspectiva) con un filtro que la deja como una copia escaneada. Al terminar se arma un PDF y se abre el
 * registro de documentos con ese archivo ya cargado.
 */
@Component({
  selector: 'app-captura-camara',
  imports: [FormsModule, RouterLink, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .cc { max-width: 46rem; margin: 0 auto; }
    .cc-lienzo { position: relative; touch-action: none; user-select: none; background: #0f172a; border-radius: 10px; overflow: hidden; }
    .cc-lienzo canvas { display: block; width: 100%; height: auto; }
    .cc-lienzo svg { position: absolute; inset: 0; width: 100%; height: 100%; }
    .cc-esq { fill: rgba(255, 255, 255, .9); stroke: #1e4fd8; stroke-width: 3; cursor: grab; }
    .cc-paginas { display: grid; grid-template-columns: repeat(auto-fill, minmax(6.5rem, 1fr)); gap: .6rem; margin-top: .6rem; }
    .cc-pag { position: relative; border: 1px solid var(--borde, #e2e7f0); border-radius: 8px; overflow: hidden; background: #fff; }
    .cc-pag img { display: block; width: 100%; aspect-ratio: 3 / 4; object-fit: contain; }
    .cc-pag .num { position: absolute; left: .3rem; top: .3rem; background: rgba(15, 23, 42, .75); color: #fff; font-size: .72rem; padding: 0 .35rem; border-radius: 4px; }
    .cc-pag .acc { display: flex; justify-content: space-between; padding: .15rem; background: var(--fondo-suave, #f3f6fb); }
    .cc-camara svg { width: 38px !important; height: 38px !important; }
    .cc-camara { display: grid; place-items: center; gap: .6rem; padding: 2.2rem 1rem; border: 2px dashed var(--borde, #cbd5e1); border-radius: 12px; text-align: center; }
    .cc-oculto { position: absolute; width: 1px; height: 1px; opacity: 0; pointer-events: none; }
  `,
  template: `
    <div class="cc">
      <div class="pagina-cab">
        <div><div class="ceja">Registro</div><h1>Capturar con la cámara</h1>
          <p>Fotografíe cada página; ajuste las esquinas de la hoja y la dejamos derecha y legible, como escaneada.</p></div>
      </div>
      <input #archivo class="cc-oculto" type="file" accept="image/*" capture="environment" (change)="tomada($event)" aria-label="Tomar foto" />

      @if (editando()) {
        <section class="tarjeta pila">
          <div class="fila-entre"><h2 style="font-size:1.05rem">Página {{ paginas().length + 1 }}: ajuste las esquinas</h2>
            <span class="fila-btn">
              <button class="btn fantasma chico" type="button" (click)="girar()" aria-label="Girar 90 grados"><app-icono nombre="rotate-cw" [tam]="16" />Girar</button>
              <button class="btn fantasma chico" type="button" (click)="reiniciarEsquinas()"><app-icono nombre="crop" [tam]="16" />Toda la foto</button>
            </span></div>
          <div class="cc-lienzo" #lienzo>
            <canvas #vista></canvas>
            <svg [attr.viewBox]="'0 0 ' + ancho() + ' ' + alto()" preserveAspectRatio="none"
              (pointermove)="mover($event)" (pointerup)="soltar()" (pointercancel)="soltar()" (pointerleave)="soltar()">
              <polygon [attr.points]="poligono()" fill="rgba(30,79,216,.12)" stroke="#1e4fd8" [attr.stroke-width]="trazo()" />
              @for (e of esquinas(); track $index; let i = $index) {
                <circle class="cc-esq" [attr.cx]="e.x" [attr.cy]="e.y" [attr.r]="radio()" [attr.stroke-width]="trazo()" (pointerdown)="tomar($event, i)"
                  role="slider" [attr.aria-label]="'Esquina ' + (i + 1)" tabindex="0" (keydown)="teclaEsquina($event, i)" />
              }
            </svg>
          </div>
          <fieldset class="campo opciones-si-no" style="margin:0">
            <legend>Acabado</legend>
            <label><input type="radio" name="filtro" [checked]="filtro() === 'documento'" (change)="filtro.set('documento')" />Documento (blanco y negro, fondo limpio)</label>
            <label><input type="radio" name="filtro" [checked]="filtro() === 'color'" (change)="filtro.set('color')" />A color (sellos, fotos, firmas en tinta de color)</label>
          </fieldset>
          <div class="fila-btn">
            <button class="btn" type="button" (click)="aplicar()" [disabled]="procesando()"><app-icono nombre="check" [tam]="16" />{{ procesando() ? 'Enderezando…' : 'Usar esta página' }}</button>
            <button class="btn sec" type="button" (click)="descartar()">Descartar foto</button>
          </div>
        </section>
      } @else {
        <section class="tarjeta">
          <button class="cc-camara btn fantasma" type="button" style="width:100%" (click)="abrirCamara()">
            <app-icono nombre="camera" [tam]="38" />
            <b>{{ paginas().length ? 'Fotografiar otra página' : 'Fotografiar la primera página' }}</b>
            <small class="tenue">Apoye la hoja sobre una superficie oscura y con buena luz; evite sombras.</small>
          </button>
        </section>
      }

      @if (paginas().length) {
        <section class="tarjeta">
          <div class="fila-entre"><h2 style="font-size:1.05rem">{{ paginas().length }} página{{ paginas().length === 1 ? '' : 's' }}</h2></div>
          <div class="cc-paginas">
            @for (p of paginas(); track p.id; let i = $index) {
              <div class="cc-pag">
                <img [src]="p.url" [alt]="'Página ' + (i + 1)" />
                <span class="num">{{ i + 1 }}</span>
                <div class="acc">
                  <button class="btn fantasma chico" type="button" [disabled]="i === 0" (click)="moverPagina(i, -1)" aria-label="Mover antes"><app-icono nombre="chevron-left" [tam]="14" /></button>
                  <button class="btn fantasma chico" type="button" (click)="quitar(i)" aria-label="Quitar página"><app-icono nombre="trash-2" [tam]="14" /></button>
                  <button class="btn fantasma chico" type="button" [disabled]="i === paginas().length - 1" (click)="moverPagina(i, 1)" aria-label="Mover después"><app-icono nombre="chevron-right" [tam]="14" /></button>
                </div>
              </div>
            }
          </div>
          @if (error()) { <div class="aviso-banda error pequeno" role="alert" style="margin-top:.6rem"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
          <div class="fila-btn" style="margin-top:.8rem">
            <button class="btn primario" type="button" (click)="terminar()" [disabled]="armando() || editando()"><app-icono nombre="file-plus-2" [tam]="16" />{{ armando() ? 'Armando el PDF…' : 'Continuar al registro' }}</button>
            <a class="btn sec" routerLink="/movil">Cancelar</a>
          </div>
        </section>
      } @else if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
    </div>
  `,
})
export class CapturaCamara implements OnDestroy {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly pendiente = inject(CapturaPendiente);
  private readonly entrada = viewChild<ElementRef<HTMLInputElement>>('archivo');
  private readonly vista = viewChild<ElementRef<HTMLCanvasElement>>('vista');
  protected readonly paginas = signal<Pagina[]>([]);
  protected readonly editando = signal(false);
  protected readonly procesando = signal(false);
  protected readonly armando = signal(false);
  protected readonly error = signal('');
  protected readonly filtro = signal<Filtro>('documento');
  protected readonly esquinas = signal<Punto[]>([]);
  protected readonly ancho = signal(1);
  protected readonly alto = signal(1);
  protected readonly poligono = computed(() => this.esquinas().map((p) => `${p.x},${p.y}`).join(' '));
  protected readonly radio = computed(() => Math.max(this.ancho(), this.alto()) * 0.022);
  protected readonly trazo = computed(() => Math.max(this.ancho(), this.alto()) * 0.004);
  /** Foto original (reducida a LADO_TRABAJO) sobre la que se enderezan las esquinas. */
  private foto: ImageData | null = null;
  private arrastrando: number | null = null;
  private siguiente = 1;

  ngOnDestroy(): void { for (const p of this.paginas()) URL.revokeObjectURL(p.url); }

  protected abrirCamara(): void {
    this.error.set('');
    const e = this.entrada()?.nativeElement;
    if (e) { e.value = ''; e.click(); }
  }

  protected async tomada(ev: Event): Promise<void> {
    const f = (ev.target as HTMLInputElement).files?.[0];
    if (!f) return;
    if (!f.type.startsWith('image/')) { this.error.set('Elija una foto.'); return; }
    try {
      const bmp = await createImageBitmap(f, { imageOrientation: 'from-image' });
      const k = Math.min(1, LADO_TRABAJO / Math.max(bmp.width, bmp.height));
      const w = Math.round(bmp.width * k), h = Math.round(bmp.height * k);
      const c = new OffscreenCanvas(w, h);
      const ctx = c.getContext('2d')!;
      ctx.drawImage(bmp, 0, 0, w, h);
      bmp.close();
      this.foto = ctx.getImageData(0, 0, w, h);
      this.mostrar();
      this.editando.set(true);
      queueMicrotask(() => this.pintar());
    } catch { this.error.set('No se pudo leer la foto. Intente de nuevo.'); }
  }

  private mostrar(): void {
    if (!this.foto) return;
    this.ancho.set(this.foto.width);
    this.alto.set(this.foto.height);
    this.esquinas.set(esquinasIniciales(this.foto.width, this.foto.height));
  }

  private pintar(): void {
    const c = this.vista()?.nativeElement;
    if (!c || !this.foto) { if (this.foto) setTimeout(() => this.pintar(), 30); return; }
    c.width = this.foto.width;
    c.height = this.foto.height;
    c.getContext('2d')!.putImageData(this.foto, 0, 0);
  }

  protected reiniciarEsquinas(): void {
    const w = this.ancho() - 1, h = this.alto() - 1;
    this.esquinas.set([{ x: 0, y: 0 }, { x: w, y: 0 }, { x: w, y: h }, { x: 0, y: h }]);
  }

  protected girar(): void {
    if (!this.foto) return;
    const s = this.foto, w = s.width, h = s.height;
    const r = new ImageData(h, w);
    for (let y = 0; y < h; y++)
      for (let x = 0; x < w; x++) {
        const i = (y * w + x) * 4, j = (x * h + (h - 1 - y)) * 4;
        r.data[j] = s.data[i]; r.data[j + 1] = s.data[i + 1]; r.data[j + 2] = s.data[i + 2]; r.data[j + 3] = 255;
      }
    this.foto = r;
    this.mostrar();
    this.pintar();
  }

  private punto(ev: PointerEvent): Punto {
    const svg = (ev.currentTarget as Element).closest('svg') as SVGSVGElement;
    const r = svg.getBoundingClientRect();
    return {
      x: Math.min(Math.max(((ev.clientX - r.left) / r.width) * this.ancho(), 0), this.ancho() - 1),
      y: Math.min(Math.max(((ev.clientY - r.top) / r.height) * this.alto(), 0), this.alto() - 1),
    };
  }

  protected tomar(ev: PointerEvent, i: number): void {
    this.arrastrando = i;
    (ev.target as Element).closest('svg')?.setPointerCapture(ev.pointerId);
    ev.preventDefault();
  }

  protected mover(ev: PointerEvent): void {
    if (this.arrastrando === null) return;
    const p = this.punto(ev);
    const i = this.arrastrando;
    this.esquinas.update((l) => l.map((e, j) => (j === i ? p : e)));
  }

  protected soltar(): void { this.arrastrando = null; }

  /** Con el teclado: flechas mueven la esquina enfocada (accesibilidad). */
  protected teclaEsquina(ev: KeyboardEvent, i: number): void {
    const paso = Math.max(this.ancho(), this.alto()) * (ev.shiftKey ? 0.03 : 0.006);
    const d = { ArrowLeft: [-paso, 0], ArrowRight: [paso, 0], ArrowUp: [0, -paso], ArrowDown: [0, paso] }[ev.key];
    if (!d) return;
    ev.preventDefault();
    this.esquinas.update((l) => l.map((e, j) => (j === i ? { x: Math.min(Math.max(e.x + d[0], 0), this.ancho() - 1), y: Math.min(Math.max(e.y + d[1], 0), this.alto() - 1) } : e)));
  }

  protected descartar(): void { this.foto = null; this.editando.set(false); }

  protected async aplicar(): Promise<void> {
    if (!this.foto) return;
    this.procesando.set(true);
    await new Promise((r) => setTimeout(r, 20));
    try {
      const q = ordenar(this.esquinas());
      const { ancho, alto } = tamanoSalida(q, 2000);
      const img = enderezar(this.foto, q, ancho, alto);
      if (this.filtro() === 'documento') filtroDocumento(img);
      const c = new OffscreenCanvas(ancho, alto);
      c.getContext('2d')!.putImageData(img, 0, 0);
      const blob = await c.convertToBlob({ type: 'image/jpeg', quality: this.filtro() === 'documento' ? 0.8 : 0.86 });
      this.paginas.update((l) => [...l, { id: this.siguiente++, url: URL.createObjectURL(blob), blob }]);
      this.foto = null;
      this.editando.set(false);
    } catch (e) { this.error.set(e instanceof Error ? e.message : 'No se pudo enderezar la foto.'); }
    finally { this.procesando.set(false); }
  }

  protected moverPagina(i: number, d: number): void {
    this.paginas.update((l) => { const c = [...l]; [c[i], c[i + d]] = [c[i + d], c[i]]; return c; });
  }

  protected quitar(i: number): void {
    const p = this.paginas()[i];
    URL.revokeObjectURL(p.url);
    this.paginas.update((l) => l.filter((_, j) => j !== i));
  }

  protected async terminar(): Promise<void> {
    this.armando.set(true);
    this.error.set('');
    try {
      const form = new FormData();
      this.paginas().forEach((p, i) => form.append('paginas', p.blob, `pagina-${i + 1}.jpg`));
      const pdf = await firstValueFrom(this.http.post('/api/captura/fotos-a-pdf', form, { responseType: 'blob' }));
      const hoy = new Date();
      const nombre = `captura-${hoy.getFullYear()}${String(hoy.getMonth() + 1).padStart(2, '0')}${String(hoy.getDate()).padStart(2, '0')}-${String(hoy.getHours()).padStart(2, '0')}${String(hoy.getMinutes()).padStart(2, '0')}.pdf`;
      this.pendiente.dejar(new File([pdf], nombre, { type: 'application/pdf' }));
      await this.router.navigateByUrl('/captura');
    } catch (e) { this.error.set(mensajeError(e)); }
    finally { this.armando.set(false); }
  }
}
