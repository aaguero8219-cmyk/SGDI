import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Icono } from '@shared/icono';
import { PortalMarco } from './marco';

interface Distribucion { formato: string; url: string }
interface Conjunto { id: string; titulo: string; descripcion: string; fundamento: string; campos: string[]; distribuciones: Distribucion[] }
interface Catalogo { titulo: string; licencia: string; descripcion: string; conjuntos: Conjunto[] }

/** Catálogo de datos abiertos (publicación de oficio, Ley 10554 art. 16): cada conjunto en CSV y JSON, sin datos personales. */
@Component({
  selector: 'app-datos-abiertos',
  imports: [RouterLink, Icono, PortalMarco],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .da-lista { display: grid; gap: 1rem; margin-top: 1.2rem; }
    .da-conjunto { display: grid; gap: .5rem; padding: 1.1rem 1.2rem; border-radius: 14px; background: var(--blanco); border: 1px solid var(--borde-suave); }
    .da-conjunto h2 { margin: 0; font-size: 1.05rem; }
    .da-conjunto p { margin: 0; }
    .da-campos { display: flex; flex-wrap: wrap; gap: 4px; }
    .da-campos code { font-size: .74rem; padding: 2px 6px; border-radius: 6px; background: var(--niebla, #f1f4f9); }
    .da-acciones { display: flex; gap: .5rem; flex-wrap: wrap; }
  `,
  template: `
    <app-portal-marco>
      <nav class="pt-migas" aria-label="Ruta"><a routerLink="/portal">Portal</a> › Datos abiertos</nav>
      <div class="pt-cab"><div><h1>Datos abiertos</h1>
        <p>{{ catalogo()?.descripcion ?? 'Información de publicación de oficio en formatos abiertos.' }} Licencia {{ catalogo()?.licencia ?? 'CC BY 4.0' }}: puede reutilizarla citando la fuente.</p></div></div>
      @if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
      <div class="da-lista">
        @for (c of catalogo()?.conjuntos ?? []; track c.id) {
          <section class="da-conjunto" [attr.aria-labelledby]="'da-' + c.id">
            <h2 [id]="'da-' + c.id">{{ c.titulo }}</h2>
            <p>{{ c.descripcion }}</p>
            <p class="pequeno tenue">Fundamento: {{ c.fundamento }}</p>
            <div class="da-campos" aria-label="Campos">@for (f of c.campos; track f) { <code>{{ f }}</code> }</div>
            <div class="da-acciones">
              @for (d of c.distribuciones; track d.formato) {
                <a class="btn sec chico" [href]="d.url" [attr.download]="d.formato === 'CSV' ? c.id + '.csv' : null" target="_blank" rel="noopener">
                  <app-icono [nombre]="d.formato === 'CSV' ? 'table' : 'download'" [tam]="14" />{{ d.formato }}</a>
              }
            </div>
          </section>
        }
      </div>
      <p class="pequeno tenue" style="margin-top:1.2rem">Catálogo legible por máquina: <a href="/api/publico/datos-abiertos" target="_blank" rel="noopener">/api/publico/datos-abiertos</a></p>
    </app-portal-marco>
  `,
})
export class DatosAbiertos {
  private readonly http = inject(HttpClient);
  protected readonly catalogo = signal<Catalogo | null>(null);
  protected readonly error = signal('');

  constructor() {
    firstValueFrom(this.http.get<Catalogo>('/api/publico/datos-abiertos'))
      .then((c) => this.catalogo.set(c))
      .catch(() => this.error.set('No se pudo cargar el catálogo de datos abiertos.'));
  }
}
