import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { CatalogosService } from '@core/documentos';
import { mensajeError } from '@core/interceptor';
import { CampoTipoDocumental, MetadatosService, ResultadoMetadato, valorLegible } from '@core/metadatos';
import { ElementoCatalogo } from '@core/modelos';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';

/** Búsqueda por los datos propios de un tipo documental: valor exacto o parcial, o rango para números y fechas. */
@Component({
  selector: 'app-busqueda-campos',
  imports: [FormsModule, RouterLink, Icono, Vacio, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .filtros { display: grid; grid-template-columns: repeat(auto-fit, minmax(190px, 1fr)); gap: .7rem; align-items: end; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Documentos</div><h1>Buscar por datos del tipo</h1>
        <p>Encuentre documentos por sus campos propios: el número de factura, un proveedor, un monto entre dos valores, una vigencia…</p></div>
      <a class="btn sec" routerLink="/buscar"><app-icono nombre="search" [tam]="16" />Búsqueda general</a>
    </div>
    <section class="tarjeta">
      <form class="filtros" (ngSubmit)="buscar()" novalidate>
        <label class="campo"><span>Tipo documental</span>
          <select name="tipo" [ngModel]="tipo()" (ngModelChange)="elegirTipo($event)">
            <option value="">Elija…</option>
            @for (t of tiposConCampos(); track t.codigo) { <option [value]="t.codigo">{{ t.nombre }}</option> }
          </select></label>
        <label class="campo"><span>Campo</span>
          <select name="clave" [ngModel]="clave()" (ngModelChange)="clave.set($event)" [disabled]="!campos().length">
            <option value="">Cualquiera</option>
            @for (c of campos(); track c.clave) { <option [value]="c.clave">{{ c.etiqueta }}</option> }
          </select></label>
        @if (rango()) {
          <label class="campo"><span>Desde</span><input [type]="campo()?.tipo === 'Fecha' ? 'date' : 'text'" name="desde" [ngModel]="desde()" (ngModelChange)="desde.set($event)" /></label>
          <label class="campo"><span>Hasta</span><input [type]="campo()?.tipo === 'Fecha' ? 'date' : 'text'" name="hasta" [ngModel]="hasta()" (ngModelChange)="hasta.set($event)" /></label>
        } @else if (campo()?.tipo === 'Lista' || campo()?.tipo === 'SiNo') {
          <label class="campo"><span>Valor</span>
            <select name="valor" [ngModel]="valor()" (ngModelChange)="valor.set($event)">
              <option value="">Cualquiera</option>
              @if (campo()?.tipo === 'SiNo') { <option value="si">Sí</option><option value="no">No</option> }
              @else { @for (o of campo()?.opciones ?? []; track o) { <option [value]="o">{{ o }}</option> } }
            </select></label>
        } @else {
          <label class="campo"><span>Contiene</span><input name="valor" maxlength="200" [ngModel]="valor()" (ngModelChange)="valor.set($event)" placeholder="Texto a buscar" /></label>
        }
        <button class="btn" type="submit" [disabled]="!tipo() || buscando()"><app-icono nombre="search" [tam]="16" />Buscar</button>
      </form>
    </section>
    @if (resultados(); as r) {
      <section class="tarjeta" style="margin-top:1rem">
        <div class="tarjeta-cab"><h2>{{ r.length }} {{ r.length === 1 ? 'documento' : 'documentos' }}{{ r.length === 200 ? ' (los primeros 200)' : '' }}</h2></div>
        @if (error()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
        @if (r.length) {
          <div class="tabla-cont"><table class="tabla">
            <thead><tr><th>Documento</th>@for (c of campos(); track c.clave) { <th>{{ c.etiqueta }}</th> }<th class="ocultar-movil">Fecha</th></tr></thead>
            <tbody>
              @for (d of r; track d.id) {
                <tr><td><a [routerLink]="['/documentos', d.id]" class="mono">{{ d.codigo }}</a><br /><small>{{ d.titulo }}</small>@if (d.expediente) { <br /><small class="tenue">{{ d.expediente }}</small> }</td>
                  @for (c of campos(); track c.clave) { <td>{{ legible(c.tipo, d.valores[c.clave]) }}</td> }
                  <td class="ocultar-movil pequeno">{{ d.fechaDocumento ? (d.fechaDocumento | fecha: false) : '—' }}</td></tr>
              }
            </tbody>
          </table></div>
        } @else if (!error()) { <app-vacio icono="search" titulo="Sin resultados" texto="Pruebe con otro valor o un rango más amplio." /> }
      </section>
    }
  `,
})
export class BusquedaCampos {
  private readonly http = inject(HttpClient);
  private readonly servicio = inject(MetadatosService);
  protected readonly legible = valorLegible;
  protected readonly todos = signal<CampoTipoDocumental[]>([]);
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly tiposConCampos = computed(() => { const con = new Set(this.todos().filter((c) => c.activo).map((c) => c.tipoDocumental)); return this.tipos().filter((t) => con.has(t.codigo)); });
  protected readonly tipo = signal('');
  protected readonly campos = computed(() => this.todos().filter((c) => c.activo && c.tipoDocumental === this.tipo()));
  protected readonly clave = signal('');
  protected readonly campo = computed(() => this.campos().find((c) => c.clave === this.clave()) ?? null);
  protected readonly rango = computed(() => this.campo()?.tipo === 'Numero' || this.campo()?.tipo === 'Fecha');
  protected readonly valor = signal('');
  protected readonly desde = signal('');
  protected readonly hasta = signal('');
  protected readonly resultados = signal<ResultadoMetadato[] | null>(null);
  protected readonly error = signal('');
  protected readonly buscando = signal(false);

  constructor() {
    void this.servicio.todos().then((c) => this.todos.set(c)).catch(() => undefined);
    void inject(CatalogosService).lista('tipo_documental').then((t) => this.tipos.set(t));
  }

  protected elegirTipo(t: string): void { this.tipo.set(t); this.clave.set(''); this.valor.set(''); this.desde.set(''); this.hasta.set(''); this.resultados.set(null); }

  protected async buscar(): Promise<void> {
    const p: Record<string, string> = { tipo: this.tipo() };
    if (this.clave()) p['clave'] = this.clave();
    if (this.rango()) { if (this.desde()) p['desde'] = this.desde(); if (this.hasta()) p['hasta'] = this.hasta(); }
    else if (this.valor().trim()) p['valor'] = this.valor().trim();
    this.buscando.set(true);
    this.error.set('');
    try { this.resultados.set(await firstValueFrom(this.http.get<ResultadoMetadato[]>('/api/metadatos/buscar', { params: p }))); }
    catch (e) { this.resultados.set([]); this.error.set(mensajeError(e)); }
    finally { this.buscando.set(false); }
  }
}
