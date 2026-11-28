import { HttpClient, HttpParams } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ConfiguracionService } from '@core/configuracion.service';
import { CatalogosService, DocumentoLista } from '@core/documentos';
import { ElementoCatalogo, Pagina } from '@core/modelos';
import { SesionService } from '@core/sesion.service';
import { FechaPipe, Paginador, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';

@Component({
  selector: 'app-documentos',
  imports: [FormsModule, RouterLink, Icono, Paginador, Vacio, FechaPipe, Nivel],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Trabajo</div><h1>Documentos</h1>
        <p>Solo aparecen los documentos que su nivel de acceso y su unidad le permiten ver. Cada consulta de una ficha queda en la bitácora.</p></div>
      @if (sesion.tiene('documentos.crear')) { <a class="btn" routerLink="/captura"><app-icono nombre="file-plus-2" [tam]="16" />Registrar documento</a> }
    </div>
    <section class="tarjeta">
      <div class="filtros">
        <label class="campo buscar"><span class="sr">Buscar</span><app-icono nombre="search" [tam]="16" />
          <input type="search" placeholder="Título, código, asunto, remitente o palabra clave" [ngModel]="texto()" (ngModelChange)="filtrar(() => texto.set($event))" /></label>
        <label class="campo"><span>Tipo</span>
          <select [ngModel]="tipo()" (ngModelChange)="filtrar(() => tipo.set($event))"><option value="">Todos</option>
            @for (t of tipos(); track t.codigo) { <option [value]="t.codigo">{{ t.nombre }}</option> }</select></label>
        <label class="campo"><span>Nivel</span>
          <select [ngModel]="nivel()" (ngModelChange)="filtrar(() => nivel.set($event))"><option value="">Todos</option>
            @for (n of niveles(); track n.codigo) { <option [value]="n.codigo">{{ n.nombre }}</option> }</select></label>
        <label class="campo"><span>Estado</span>
          <select [ngModel]="estado()" (ngModelChange)="filtrar(() => estado.set($event))"><option value="">Todos</option><option value="Registrado">Registrados</option><option value="Anulado">Anulados</option></select></label>
        <label class="campo"><span>Desde</span><input type="date" [ngModel]="desde()" (ngModelChange)="filtrar(() => desde.set($event))" /></label>
        <label class="campo"><span>Hasta</span><input type="date" [ngModel]="hasta()" (ngModelChange)="filtrar(() => hasta.set($event))" /></label>
      </div>
      <div class="tabla-envoltura" [class.cargando]="cargando()">
        <table class="tabla">
          <thead><tr><th>Documento</th><th class="ocultar-movil">Tipo</th><th>Nivel</th><th class="ocultar-movil">Expediente</th><th class="ocultar-movil">Registrado</th></tr></thead>
          <tbody>
            @for (d of datos()?.elementos; track d.id) {
              <tr class="fila-click" tabindex="0" (click)="abrir(d)" (keydown.enter)="abrir(d)" [class.anulado]="d.estado === 'Anulado'">
                <td><div class="doc"><b>{{ d.titulo }} @if (d.estado === 'Anulado') { <span class="pastilla error">Anulado</span> }</b>
                  <small><span class="mono">{{ d.codigo }}</span>@if (d.remitente) { · {{ d.remitente }} } · {{ d.versiones }} {{ d.versiones === 1 ? 'versión' : 'versiones' }}</small></div></td>
                <td class="ocultar-movil">{{ nombreTipo(d.tipoDocumental) }}</td>
                <td><app-nivel [codigo]="d.nivelAcceso" /></td>
                <td class="ocultar-movil mono pequeno">{{ d.expediente ?? '—' }}</td>
                <td class="ocultar-movil pequeno">{{ d.creadoEn | fecha }}</td>
              </tr>
            } @empty {
              <tr><td colspan="5">@if (!cargando()) { <app-vacio icono="file-text" titulo="No hay documentos con esos filtros" /> }</td></tr>
            }
          </tbody>
        </table>
      </div>
      <app-paginador [pagina]="pagina()" (paginaChange)="pagina.set($event)" [total]="datos()?.total ?? 0" [tamano]="tamano()" />
    </section>
  `,
})
export class Documentos {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly catalogos = inject(CatalogosService);
  private readonly config = inject(ConfiguracionService);
  protected readonly sesion = inject(SesionService);

  protected readonly texto = signal('');
  protected readonly tipo = signal('');
  protected readonly nivel = signal('');
  protected readonly estado = signal('');
  protected readonly desde = signal('');
  protected readonly hasta = signal('');
  protected readonly pagina = signal(1);
  protected readonly tamano = computed(() => this.config.filasPorPagina());
  protected readonly datos = signal<Pagina<DocumentoLista> | null>(null);
  protected readonly cargando = signal(false);
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly niveles = signal<ElementoCatalogo[]>([]);
  private espera: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    void this.catalogos.lista('tipo_documental').then((l) => this.tipos.set(l));
    void this.catalogos.lista('nivel_acceso').then((l) => this.niveles.set(l));
    effect(() => {
      const t = this.texto();
      [this.tipo(), this.nivel(), this.estado(), this.desde(), this.hasta(), this.pagina(), this.tamano()].forEach(() => undefined);
      clearTimeout(this.espera);
      this.espera = setTimeout(() => void this.cargar(), t ? 300 : 0);
    });
  }

  protected nombreTipo(c: string): string {
    return this.tipos().find((t) => t.codigo === c)?.nombre ?? c;
  }

  protected filtrar(accion: () => void): void {
    accion();
    this.pagina.set(1);
  }

  protected abrir(d: DocumentoLista): void {
    void this.router.navigate(['/documentos', d.id]);
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    let p = new HttpParams().set('pagina', this.pagina()).set('tamano', this.tamano());
    for (const [k, v] of [['texto', this.texto().trim()], ['tipo', this.tipo()], ['nivel', this.nivel()], ['estado', this.estado()], ['desde', this.desde()], ['hasta', this.hasta()]])
      if (v) p = p.set(k, v);
    try {
      this.datos.set(await firstValueFrom(this.http.get<Pagina<DocumentoLista>>('/api/documentos', { params: p })));
    } finally {
      this.cargando.set(false);
    }
  }
}
