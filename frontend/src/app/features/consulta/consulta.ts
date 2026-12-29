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
interface DocPublico { id: string; codigo: string; titulo: string; tipoDocumental: string | null; fecha: string | null; folio: number | null; expediente: string;
  tituloExpediente: string; nombreArchivo: string | null; tamano: number; tipoContenido: string | null; }
interface Expediente { descripcion: Descripcion; serie: { codigo: string; nombre: string } | null; documentos: DocPublico[]; }
interface PaginaDocs { documentos: DocPublico[]; total: number; pagina: number; paginas: number; }
interface Autoridad { codigo: string; formaAutorizada: string; tipo: string; [k: string]: string | null; }
interface Resultados { series: { codigo: string; nombre: string }[]; expedientes: { codigo: string; titulo: string; serie: string | null }[]; documentos?: DocPublico[]; }

const AUT: [string, string][] = [
  ['fechasExistencia', 'Fechas de existencia'], ['historia', 'Historia'], ['lugares', 'Lugares'], ['estatusJuridico', 'Estatus jurídico'], ['funciones', 'Funciones y actividades'],
  ['mandatos', 'Mandatos'], ['estructuraInterna', 'Estructura interna'], ['contextoGeneral', 'Contexto general'], ['formasParalelas', 'Formas paralelas del nombre'],
  ['otrasFormas', 'Otras formas del nombre'], ['relaciones', 'Relaciones'],
];

/**
 * Portal público (sin cuenta) del archivo histórico: el fondo, sus series, los expedientes de conservación permanente de
 * acceso público y los registros de autoridad, con su descripción normalizada. Solo muestra lo marcado como publicado. Los documentos
 * de acceso público de esos expedientes se pueden ver y descargar sin cuenta.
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
    .serie-tarjeta .cod { font-family: var(--mono); font-size: .8125rem; color: var(--texto-tenue); }
    .docs-pub { list-style: none; margin: 0; padding: 0; display: grid; gap: .5rem; }
    .doc-pub { display: grid; grid-template-columns: 44px minmax(0, 1fr) auto; gap: .8rem; align-items: center; padding: .8rem 1rem; border: 1px solid var(--borde-suave);
      border-radius: var(--r-md); background: var(--blanco); }
    .doc-pub .ico { display: grid; place-items: center; width: 44px; height: 44px; border-radius: 12px; background: var(--realce); color: var(--azul); }
    .doc-pub b { display: block; overflow-wrap: anywhere; }
    .doc-pub small { display: block; color: var(--texto-suave); }
    .doc-pub .acc { display: flex; gap: .4rem; flex-wrap: wrap; justify-content: flex-end; }
    .doc-pub .acc .btn { min-height: 44px; }
    @media (max-width: 640px) { .doc-pub { grid-template-columns: 40px minmax(0, 1fr); } .doc-pub .acc { grid-column: 1 / -1; justify-content: stretch; } .doc-pub .acc .btn { flex: 1; } }
    .filtro-docs { display: flex; gap: .5rem; flex-wrap: wrap; align-items: end; }
    .filtro-docs .campo { flex: 1; min-width: 220px; margin: 0; }
    .paginas { display: flex; gap: .5rem; align-items: center; justify-content: center; flex-wrap: wrap; }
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
            <input id="q-portal" name="q" type="search" placeholder="Buscar series, expedientes y documentos" [ngModel]="q()" (ngModelChange)="q.set($event)" />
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
                @if (!r.series.length && !r.expedientes.length && !r.documentos?.length) { <p class="tenue">No hay coincidencias en lo publicado.</p> }
                @if (r.documentos?.length) { <h2 class="h-sec">Documentos públicos</h2>
                  <ul class="docs-pub">@for (d of r.documentos; track d.id) { <ng-container *ngTemplateOutlet="doc; context: { $implicit: d, conExpediente: true }" /> }</ul> }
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
                  <ul class="docs-pub">@for (d of x.documentos; track d.id) { <ng-container *ngTemplateOutlet="doc; context: { $implicit: d, conExpediente: false }" /> }</ul>
                  <p class="pequeno tenue">Documentos de acceso público: puede verlos en el navegador o descargarlos. Cada consulta queda registrada.</p>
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
              <section class="tarjeta pila" aria-labelledby="tit-docs-pub">
                <h2 class="h-sec" id="tit-docs-pub">Documentos públicos</h2>
                <p class="tenue" style="margin:0">Documentos de acceso público de los expedientes de conservación permanente. Puede verlos o descargarlos sin crear una cuenta.</p>
                <form class="filtro-docs" role="search" (ngSubmit)="filtrarDocs()">
                  <label class="campo"><span>Buscar documentos</span>
                    <input name="qdocs" type="search" placeholder="Título, código o tipo de documento" [ngModel]="qDocs()" (ngModelChange)="qDocs.set($event)" /></label>
                  <button class="btn sec" type="submit"><app-icono nombre="search" [tam]="16" />Buscar</button>
                  @if (filtroDocs()) { <button class="btn fantasma" type="button" (click)="qDocs.set(''); filtrarDocs()">Ver todos</button> }
                </form>
                @if (docs(); as pd) {
                  <p class="pequeno tenue" aria-live="polite" style="margin:0">{{ pd.total }} documento(s){{ filtroDocs() ? ' para «' + filtroDocs() + '»' : '' }}</p>
                  @if (pd.documentos.length) {
                    <ul class="docs-pub">@for (d of pd.documentos; track d.id) { <ng-container *ngTemplateOutlet="doc; context: { $implicit: d, conExpediente: true }" /> }</ul>
                    @if (pd.paginas > 1) {
                      <nav class="paginas" aria-label="Páginas de documentos">
                        <button class="btn sec chico" type="button" [disabled]="pd.pagina <= 1" (click)="paginaDocs(pd.pagina - 1)"><app-icono nombre="chevron-left" [tam]="16" />Anterior</button>
                        <span>Página {{ pd.pagina }} de {{ pd.paginas }}</span>
                        <button class="btn sec chico" type="button" [disabled]="pd.pagina >= pd.paginas" (click)="paginaDocs(pd.pagina + 1)">Siguiente<app-icono nombre="chevron-right" [tam]="16" /></button>
                      </nav>
                    }
                  } @else { <p class="tenue">{{ filtroDocs() ? 'Ningún documento coincide con la búsqueda.' : 'Aún no hay documentos públicos publicados.' }}</p> }
                }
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

    <ng-template #doc let-d let-conExpediente="conExpediente">
      <li class="doc-pub">
        <span class="ico" aria-hidden="true"><app-icono nombre="file-text" [tam]="20" /></span>
        <div><b>{{ d.titulo }}</b>
          <small><span class="mono">{{ d.codigo }}</span>@if (d.tipoDocumental) { · {{ d.tipoDocumental }} }@if (d.fecha) { · {{ fecha(d.fecha) }} }@if (d.folio) { · folio {{ d.folio }} }@if (d.tamano) { · {{ tamano(d.tamano) }} }</small>
          @if (conExpediente) { <small>Expediente <a [routerLink]="['/consulta/expediente', d.expediente]">{{ d.tituloExpediente }}</a></small> }</div>
        <div class="acc">
          <a class="btn sec chico" [href]="'/api/publico/archivo/documentos/' + d.id + '/archivo'" target="_blank" rel="noopener" [attr.aria-label]="'Ver ' + d.titulo + ' (se abre en otra pestaña)'"><app-icono nombre="eye" [tam]="16" />Ver</a>
          <a class="btn chico" [href]="'/api/publico/archivo/documentos/' + d.id + '/archivo?descargar=true'" [attr.download]="d.nombreArchivo || d.codigo" [attr.aria-label]="'Descargar ' + d.titulo"><app-icono nombre="download" [tam]="16" />Descargar</a>
        </div>
      </li>
    </ng-template>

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
  protected readonly docs = signal<PaginaDocs | null>(null);
  protected readonly qDocs = signal('');
  protected readonly filtroDocs = signal('');

  protected fecha(f: string): string { const [a, m, d] = f.split('-'); return `${d}/${m}/${a}`; }
  protected tamano(b: number): string { return b < 1024 * 1024 ? `${Math.max(1, Math.round(b / 1024))} KB` : `${(b / 1024 / 1024).toFixed(1)} MB`; }

  protected filtrarDocs(): void {
    this.filtroDocs.set(this.qDocs().trim());
    void this.cargarDocs(1);
  }

  protected paginaDocs(n: number): void { void this.cargarDocs(n); }

  private async cargarDocs(pagina: number): Promise<void> {
    const q = this.filtroDocs();
    try {
      this.docs.set(await firstValueFrom(this.http.get<PaginaDocs>('/api/publico/archivo/documentos', { params: { pagina, ...(q ? { q } : {}) } })));
    } catch { this.docs.set({ documentos: [], total: 0, pagina: 1, paginas: 0 }); }
  }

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
    if (this.inicio()) { document.title = this.inicio()!.titulo; void this.cargarDocs(1); }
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
