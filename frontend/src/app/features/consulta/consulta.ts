import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Icono } from '@shared/icono';
import { PortalMarco } from '@features/portal/marco';

interface Elemento { area: string; numero: string; etiqueta: string; valor: string; }
interface Descripcion { codigo: string; titulo: string; nivel: string; elementos: Elemento[]; }
interface Inicio {
  titulo: string; presentacion: string | null; institucion: string; fondo: Descripcion | null;
  series: { codigo: string; nombre: string; tipo: string; padre: string | null; expedientes: number }[];
  autoridades: { codigo: string; formaAutorizada: string; fechasExistencia: string | null }[];
}
interface Serie { descripcion: Descripcion; expedientes: { codigo: string; titulo: string; documentos: number }[]; total: number; pagina: number; }
interface Expediente { descripcion: Descripcion; serie: { codigo: string; nombre: string } | null; documentos: { folio: number | null; titulo: string; tipoDocumental: string; fechaDocumento: string | null }[]; }
interface Autoridad { codigo: string; formaAutorizada: string; tipo: string; [k: string]: string | null; }
interface Resultados { series: { codigo: string; nombre: string }[]; expedientes: { codigo: string; titulo: string; serie: string | null }[]; }

const AUT: [string, string][] = [
  ['fechasExistencia', 'Fechas de existencia'], ['historia', 'Historia'], ['lugares', 'Lugares'], ['estatusJuridico', 'Estatus jurídico'], ['funciones', 'Funciones y actividades'],
  ['mandatos', 'Mandatos'], ['estructuraInterna', 'Estructura interna'], ['contextoGeneral', 'Contexto general'], ['formasParalelas', 'Formas paralelas del nombre'],
  ['otrasFormas', 'Otras formas del nombre'], ['relaciones', 'Relaciones'],
];

/**
 * Portal público (sin cuenta) del archivo histórico: el fondo, sus series, los expedientes de conservación permanente de
 * acceso público y los registros de autoridad, con su descripción normalizada. Solo muestra lo marcado como publicado.
 */
@Component({
  selector: 'app-consulta',
  imports: [FormsModule, RouterLink, Icono, NgTemplateOutlet, PortalMarco],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    :host { display: block; }
    .portal { display: grid; gap: 1.2rem; }
    .migas { font-size: .82rem; color: var(--texto-suave); display: flex; gap: 6px; flex-wrap: wrap; align-items: center; }
    .migas a { color: var(--azul); }
    dl.isad { display: grid; grid-template-columns: minmax(150px, 230px) minmax(0, 1fr); gap: .55rem 1rem; margin: 0; }
    dl.isad dt { font-weight: 600; color: var(--texto-suave); font-size: .84rem; }
    dl.isad dd { margin: 0; white-space: pre-line; }
    dl.isad .area { grid-column: 1 / -1; font-size: .72rem; text-transform: uppercase; letter-spacing: .08em; color: var(--azul); font-weight: 700; margin-top: .6rem; border-bottom: 1px solid var(--borde-suave); padding-bottom: .2rem; }
    @media (max-width: 640px) { dl.isad { grid-template-columns: minmax(0, 1fr); gap: .15rem; } dl.isad dd { margin-bottom: .5rem; } }
    .rejilla-series { display: grid; grid-template-columns: repeat(auto-fill, minmax(260px, 1fr)); gap: 10px; }
    .serie-tarjeta { display: grid; gap: 4px; padding: .9rem 1rem; border: 1px solid var(--borde-suave); border-radius: var(--r-md); background: var(--blanco); text-decoration: none; color: inherit; }
    .serie-tarjeta:hover { border-color: var(--azul); }
    .serie-tarjeta .cod { font-family: var(--mono); font-size: .72rem; color: var(--texto-tenue); }
  `,
  template: `
    <app-portal-marco [completo]="true">
      <section class="pt-subheroe">
        <div class="pt-ancho pt-subheroe-in">
          <div>
            <span class="pt-etiqueta"><i></i>Memoria institucional</span>
            <h1><a routerLink="/consulta">{{ inicio()?.titulo ?? 'Archivo histórico' }}</a></h1>
            <p>{{ inicio()?.presentacion || 'Fondos, series y expedientes de conservación permanente de ' + (inicio()?.institucion ?? 'la institución') + ', descritos según normas archivísticas.' }}</p>
          </div>
          <form class="pt-buscar" (ngSubmit)="buscar()" role="search">
            <app-icono nombre="search" [tam]="18" />
            <label class="sr" for="q-portal">Buscar en el archivo</label>
            <input id="q-portal" name="q" type="search" placeholder="Buscar series y expedientes" [ngModel]="q()" (ngModelChange)="q.set($event)" />
            <button class="btn" type="submit" [disabled]="q().trim().length < 3">Buscar</button>
          </form>
        </div>
      </section>
      <div class="pt-ancho portal pt-cuerpo">

      @if (cerrado()) {
        <section class="pt-vacio">
          <span class="pt-vacio-ico"><app-icono nombre="landmark" [tam]="26" /></span>
          <h2>El archivo histórico todavía no está publicado</h2>
          <p>La institución aún no ha habilitado la consulta pública de su archivo. Mientras tanto, puede solicitar la información que necesite.</p>
          <div class="pt-vacio-acc">
            <a class="btn" routerLink="/portal/solicitudes/nueva"><app-icono nombre="send" [tam]="16" />Solicitar información</a>
            <a class="btn sec" routerLink="/portal">Volver al inicio</a>
          </div>
        </section>
      } @else if (error()) {
        <section class="tarjeta"><div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div>
          <a routerLink="/consulta">Volver al inicio</a></section>
      } @else {
        @switch (vistaActual()) {
          @case ('buscar') {
            <nav class="migas" aria-label="Ruta"><a routerLink="/consulta">Inicio</a> › Resultados para «{{ termino() }}»</nav>
            @if (resultados(); as r) {
              <section class="tarjeta pila">
                <h1 style="font-size:1.3rem">Resultados</h1>
                @if (!r.series.length && !r.expedientes.length) { <p class="tenue">No hay coincidencias en lo publicado.</p> }
                @if (r.series.length) { <h2 class="h-sec">Series</h2>
                  <ul>@for (s of r.series; track s.codigo) { <li><a [routerLink]="['/consulta/serie', s.codigo]">{{ s.nombre }}</a> <small class="mono tenue">{{ s.codigo }}</small></li> }</ul> }
                @if (r.expedientes.length) { <h2 class="h-sec">Expedientes</h2>
                  <ul>@for (e of r.expedientes; track e.codigo) { <li><a [routerLink]="['/consulta/expediente', e.codigo]">{{ e.titulo }}</a> <small class="mono tenue">{{ e.codigo }}</small></li> }</ul> }
              </section>
            }
          }
          @case ('serie') {
            @if (serie(); as s) {
              <nav class="migas" aria-label="Ruta"><a routerLink="/consulta">Inicio</a> › {{ s.descripcion.titulo }}</nav>
              <section class="tarjeta pila">
                <div><div class="ceja">{{ nivel(s.descripcion.nivel) }} · <span class="mono">{{ s.descripcion.codigo }}</span></div><h1 style="font-size:1.4rem;margin:.2rem 0">{{ s.descripcion.titulo }}</h1></div>
                <ng-container *ngTemplateOutlet="isad; context: { $implicit: s.descripcion }" />
              </section>
              <section class="tarjeta pila">
                <h2 class="h-sec">Expedientes publicados ({{ s.total }})</h2>
                @if (s.expedientes.length) {
                  <ul class="lista">@for (e of s.expedientes; track e.codigo) {
                    <li><a [routerLink]="['/consulta/expediente', e.codigo]"><b>{{ e.titulo }}</b></a><br /><small class="mono tenue">{{ e.codigo }} · {{ e.documentos }} documento(s) públicos</small></li> }</ul>
                } @else { <p class="tenue">Esta serie aún no tiene expedientes publicados.</p> }
              </section>
            }
          }
          @case ('expediente') {
            @if (expediente(); as x) {
              <nav class="migas" aria-label="Ruta"><a routerLink="/consulta">Inicio</a> ›
                @if (x.serie) { <a [routerLink]="['/consulta/serie', x.serie.codigo]">{{ x.serie.nombre }}</a> › } {{ x.descripcion.titulo }}</nav>
              <section class="tarjeta pila">
                <div><div class="ceja">Expediente · <span class="mono">{{ x.descripcion.codigo }}</span></div><h1 style="font-size:1.4rem;margin:.2rem 0">{{ x.descripcion.titulo }}</h1></div>
                <ng-container *ngTemplateOutlet="isad; context: { $implicit: x.descripcion }" />
              </section>
              <section class="tarjeta pila">
                <h2 class="h-sec">Documentos de acceso público</h2>
                @if (x.documentos.length) {
                  <div class="tabla-envoltura"><table class="tabla apilable"><thead><tr><th>Folio</th><th>Título</th><th>Tipo</th><th>Fecha</th></tr></thead><tbody>
                    @for (d of x.documentos; track $index) { <tr><td data-etiqueta="Folio">{{ d.folio ?? '—' }}</td><td data-etiqueta="Título">{{ d.titulo }}</td>
                      <td data-etiqueta="Tipo">{{ d.tipoDocumental }}</td><td data-etiqueta="Fecha">{{ d.fechaDocumento ?? '—' }}</td></tr> }
                  </tbody></table></div>
                  <p class="pequeno tenue">Para consultar el contenido, solicítelo al archivo citando el código del expediente.</p>
                } @else { <p class="tenue">No hay documentos de acceso público en este expediente.</p> }
              </section>
            }
          }
          @case ('autoridad') {
            @if (autoridad(); as a) {
              <nav class="migas" aria-label="Ruta"><a routerLink="/consulta">Inicio</a> › {{ a.formaAutorizada }}</nav>
              <section class="tarjeta pila">
                <div><div class="ceja">Productor · <span class="mono">{{ a.codigo }}</span></div><h1 style="font-size:1.4rem;margin:.2rem 0">{{ a.formaAutorizada }}</h1></div>
                <dl class="isad">@for (c of camposAut; track c[0]) { @if (a[c[0]]) { <dt>{{ c[1] }}</dt><dd>{{ a[c[0]] }}</dd> } }</dl>
              </section>
            }
          }
          @default {
            @if (inicio(); as i) {
              <section class="tarjeta pila">
                <h1 style="font-size:1.45rem;margin:0">{{ i.titulo }}</h1>
                @if (i.presentacion) { <p>{{ i.presentacion }}</p> }
                @if (i.fondo; as f) { <details><summary><b>{{ f.titulo }}</b> <small class="mono tenue">{{ f.codigo }}</small> · ver la descripción del fondo</summary>
                  <div style="margin-top:.8rem"><ng-container *ngTemplateOutlet="isad; context: { $implicit: f }" /></div></details> }
              </section>
              <section class="pila">
                <h2 class="h-sec">Secciones y series</h2>
                @if (i.series.length) {
                  <div class="rejilla-series">@for (s of i.series; track s.codigo) {
                    <a class="serie-tarjeta" [routerLink]="['/consulta/serie', s.codigo]"><span class="cod">{{ s.codigo }} · {{ nivel(s.tipo) }}</span><b>{{ s.nombre }}</b>
                      <small class="tenue">{{ s.expedientes }} expediente(s) publicados</small></a> }</div>
                } @else { <p class="tenue">Aún no hay series publicadas.</p> }
              </section>
              @if (i.autoridades.length) {
                <section class="tarjeta pila"><h2 class="h-sec">Productores</h2>
                  <ul>@for (a of i.autoridades; track a.codigo) { <li><a [routerLink]="['/consulta/autoridad', a.codigo]">{{ a.formaAutorizada }}</a>@if (a.fechasExistencia) { <small class="tenue"> ({{ a.fechasExistencia }})</small> }</li> }</ul></section>
              }
            }
          }
        }
      }
      <footer class="pequeno tenue" style="text-align:center">Descripciones normalizadas con la ISAD(G) y la ISAAR(CPF).</footer>
    </div>
    </app-portal-marco>

    <ng-template #isad let-d>
      <dl class="isad">
        @for (e of d.elementos; track e.numero; let i = $index) {
          @if (i === 0 || d.elementos[i - 1].area !== e.area) { <div class="area">{{ e.area }}</div> }
          <dt>{{ e.etiqueta }}</dt><dd>{{ e.valor }}</dd>
        }
      </dl>
    </ng-template>
  `,
})
export class Consulta {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  /** Parámetros de ruta (withComponentInputBinding). */
  readonly codigo = input<string>();
  readonly tipo = input<'serie' | 'expediente' | 'autoridad' | 'buscar'>();
  readonly termino = input<string>('', { alias: 'q' });

  protected readonly camposAut = AUT;
  protected readonly inicio = signal<Inicio | null>(null);
  protected readonly serie = signal<Serie | null>(null);
  protected readonly expediente = signal<Expediente | null>(null);
  protected readonly autoridad = signal<Autoridad | null>(null);
  protected readonly resultados = signal<Resultados | null>(null);
  protected readonly cerrado = signal(false);
  protected readonly error = signal('');
  protected readonly q = signal('');
  protected readonly vistaActual = computed(() => this.tipo() ?? 'inicio');

  protected nivel = (n: string) => ({ Seccion: 'Sección', Serie: 'Serie', Subserie: 'Subserie', Fondo: 'Fondo', Expediente: 'Expediente' } as Record<string, string>)[n] ?? n;

  constructor() {
    void this.cargarInicio();
    effect(() => {
      const tipo = this.tipo(), codigo = this.codigo(), termino = this.termino();
      void this.cargar(tipo, codigo, termino);
    });
  }

  private async obtener<T>(url: string): Promise<T | null> {
    try {
      this.error.set('');
      return await firstValueFrom(this.http.get<T>(url));
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 404 && url === '/api/publico/archivo') { this.cerrado.set(true); return null; }
      this.error.set(e instanceof HttpErrorResponse && e.status === 404 ? 'No se encontró lo que busca (o no está publicado).' : 'No se pudo consultar el archivo. Intente de nuevo.');
      return null;
    }
  }
  private async cargarInicio(): Promise<void> {
    this.inicio.set(await this.obtener<Inicio>('/api/publico/archivo'));
    if (this.inicio()) document.title = this.inicio()!.titulo;
  }
  private async cargar(tipo: string | undefined, codigo: string | undefined, termino: string): Promise<void> {
    const c = encodeURIComponent(codigo ?? '');
    if (tipo === 'serie') this.serie.set(await this.obtener<Serie>(`/api/publico/archivo/series/${c}`));
    else if (tipo === 'expediente') this.expediente.set(await this.obtener<Expediente>(`/api/publico/archivo/expedientes/${c}`));
    else if (tipo === 'autoridad') this.autoridad.set(await this.obtener<Autoridad>(`/api/publico/archivo/autoridades/${c}`));
    else if (tipo === 'buscar' && termino.trim().length >= 3) { this.q.set(termino); this.resultados.set(await this.obtener<Resultados>(`/api/publico/archivo/buscar?q=${encodeURIComponent(termino)}`)); }
    else this.error.set('');
  }
  protected buscar(): void {
    void this.router.navigate(['/consulta/buscar'], { queryParams: { q: this.q().trim() } });
  }
}
