import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { Icono } from './icono';

/** Tipo de vista según el contenido: PDF en el visor del navegador, imágenes, texto o sin vista previa. */
export function claseVista(tipo: string, nombre: string): 'pdf' | 'imagen' | 'texto' | 'ninguna' {
  const ext = nombre.split('.').pop()?.toLowerCase() ?? '';
  if (tipo === 'application/pdf' || ext === 'pdf') return 'pdf';
  if (tipo.startsWith('image/') && !['tif', 'tiff'].includes(ext)) return 'imagen';
  if (tipo.startsWith('text/') || ['txt', 'csv', 'xml', 'json', 'md'].includes(ext)) return 'texto';
  return 'ninguna';
}

/**
 * Visor integrado: descarga el archivo con el token (nunca queda una URL pública), lo muestra dentro de la página y libera la
 * memoria al cerrarse. Cada apertura queda en la bitácora (el servidor registra la visualización).
 */
@Component({
  selector: 'app-visor',
  host: { style: 'display:block;min-width:0', '(document:keydown.escape)': 'completo() && completo.set(false)' },
  imports: [Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="visor" [class.completo]="completo()">
      <div class="visor-barra">
        <span class="pequeno"><b>{{ nombre() }}</b></span>
        <span class="fila-btn">
          <button class="btn fantasma chico" type="button" (click)="completo.set(!completo())" [attr.aria-pressed]="completo()">
            <app-icono [nombre]="completo() ? 'x' : 'monitor'" [tam]="14" />{{ completo() ? 'Cerrar' : 'Ampliar' }}</button>
        </span>
      </div>
      @if (error()) { <div class="aviso-banda error pequeno" style="margin:1rem"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
      @else if (cargando()) { <p class="tenue pequeno" style="padding:1rem">{{ textoCarga() }}</p> }
      @else {
        @switch (clase()) {
          @case ('pdf') { <iframe [src]="seguro()" title="Vista del documento"></iframe> }
          @case ('imagen') { <div class="visor-imagen"><img [src]="seguro()" [alt]="nombre()" /></div> }
          @case ('texto') { <pre class="visor-texto">{{ texto() }}</pre> }
          @default { <p class="tenue pequeno" style="padding:1rem">Este formato no tiene vista previa en el navegador: descárguelo para abrirlo.</p> }
        }
      }
    </div>
  `,
})
export class Visor {
  private readonly http = inject(HttpClient);
  private readonly sanitizer = inject(DomSanitizer);
  readonly url = input.required<string>();
  readonly tipo = input.required<string>();
  readonly nombre = input.required<string>();
  /** Lo que se muestra mientras llega el archivo. */
  readonly textoCarga = input('Descifrando…');
  protected readonly completo = signal(false);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly texto = signal('');
  private readonly objeto = signal<string | null>(null);
  protected readonly clase = computed(() => claseVista(this.tipo(), this.nombre()));
  protected readonly seguro = computed<SafeResourceUrl | null>(() => {
    const o = this.objeto();
    // Solo URLs blob: creadas aquí a partir del archivo descifrado.
    return o ? this.sanitizer.bypassSecurityTrustResourceUrl(o) : null;
  });

  constructor() {
    // Solo la URL dispara la carga: lo que cargar() lee y escribe no debe volver a ejecutar el efecto.
    effect(() => {
      const url = this.url();
      untracked(() => void this.cargar(url));
    });
    inject(DestroyRef).onDestroy(() => this.liberar());
  }

  private liberar(): void {
    const o = this.objeto();
    if (o) URL.revokeObjectURL(o);
    this.objeto.set(null);
  }

  private async cargar(url: string): Promise<void> {
    this.liberar();
    this.cargando.set(true);
    this.error.set('');
    try {
      if (this.clase() === 'ninguna') return;
      const blob = await firstValueFrom(this.http.get(url, { responseType: 'blob', params: { enLinea: true } }));
      if (this.clase() === 'texto') this.texto.set((await blob.text()).slice(0, 500_000));
      else this.objeto.set(URL.createObjectURL(new Blob([blob], { type: this.clase() === 'pdf' ? 'application/pdf' : blob.type })));
    } catch (e) {
      this.error.set(mensajeError(e, 'No se pudo abrir el archivo.'));
    } finally {
      this.cargando.set(false);
    }
  }
}
