import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { NOMBRES_PROVEEDOR, descargarProtegido, tamanoLegible } from '@core/documentos';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { ResumenReportes, SerieDato } from '@core/produccion';
import { Icono } from '@shared/icono';

/** Barras horizontales accesibles (tabla con barra proporcional), sin librerías de gráficos. */
@Component({
  selector: 'app-barras',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <table class="barras">
      <caption class="sr">{{ titulo() }}</caption>
      <tbody>
        @for (s of datos(); track s.clave) {
          <tr><th scope="row">{{ s.etiqueta }}</th>
            <td><span class="barra-h" [style.width.%]="max() ? (s.valor / max()) * 100 : 0"></span></td>
            <td class="num">{{ formato()(s.valor) }}</td></tr>
        } @empty { <tr><td class="tenue pequeno">Sin datos</td></tr> }
      </tbody>
    </table>
  `,
})
export class Barras {
  readonly datos = input<SerieDato[]>([]);
  readonly titulo = input('');
  readonly formato = input<(n: number) => string>((n) => n.toLocaleString('es-CR'));
  protected readonly max = computed(() => Math.max(0, ...this.datos().map((d) => d.valor)));
}

/** Columnas por mes con dos series (registrados y emitidos con firma). */
@Component({
  selector: 'app-columnas',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="columnas" role="img" [attr.aria-label]="resumen()">
      @for (s of a(); track s.clave; let i = $index) {
        <div class="col">
          <div class="pila-col">
            <span class="c1" [style.height.%]="max() ? (s.valor / max()) * 100 : 0" [title]="s.etiqueta + ': ' + s.valor + ' registrados'"></span>
            <span class="c2" [style.height.%]="max() ? ((b()[i]?.valor ?? 0) / max()) * 100 : 0" [title]="s.etiqueta + ': ' + (b()[i]?.valor ?? 0) + ' emitidos'"></span>
          </div>
          <small>{{ s.etiqueta }}</small>
        </div>
      }
    </div>
    <div class="leyenda"><span><i class="c1"></i>Registrados</span><span><i class="c2"></i>Emitidos y firmados</span></div>
  `,
})
export class Columnas {
  readonly a = input<SerieDato[]>([]);
  readonly b = input<SerieDato[]>([]);
  protected readonly max = computed(() => Math.max(0, ...this.a().map((d) => d.valor), ...this.b().map((d) => d.valor)));
  protected readonly resumen = computed(() => this.a().map((s, i) => `${s.etiqueta}: ${s.valor} registrados, ${this.b()[i]?.valor ?? 0} emitidos`).join('; '));
}

@Component({
  selector: 'app-reportes',
  imports: [FormsModule, Icono, Barras, Columnas],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Consulta y análisis</div><h1>Reportes</h1><p>Indicadores agregados del sistema. Solo conteos: no exponen títulos ni contenido.</p></div>
      <label class="campo"><span>Período</span>
        <select [ngModel]="meses()" (ngModelChange)="meses.set(+$event)"><option [value]="6">6 meses</option><option [value]="12">12 meses</option><option [value]="24">24 meses</option></select></label>
    </div>
    <section class="tarjeta" style="margin-bottom:1.2rem" aria-labelledby="tit-programados">
      <div class="tarjeta-cab"><div><h2 id="tit-programados">Reportes programados</h2>
        <p class="pequeno tenue">Le llegan por correo en CSV: los semanales cada lunes y los mensuales el primer día del mes, desde las 6:00.</p></div></div>
      <form class="fila-btn" style="align-items:end;flex-wrap:wrap;gap:.6rem;margin-bottom:.8rem" (ngSubmit)="programar()" novalidate>
        <label class="campo"><span>Reporte</span><select name="pSeccion" [ngModel]="pSeccion()" (ngModelChange)="pSeccion.set($event)">
          <option value="">Elija…</option>@for (x of programados()?.secciones ?? []; track x.codigo) { <option [value]="x.codigo">{{ x.nombre }}</option> }</select></label>
        <label class="campo"><span>Frecuencia</span><select name="pFrec" [ngModel]="pFrecuencia()" (ngModelChange)="pFrecuencia.set($event)">
          <option value="Semanal">Semanal</option><option value="Mensual">Mensual</option></select></label>
        <button class="btn sec" type="submit" [disabled]="!pSeccion()"><app-icono nombre="plus" [tam]="16" />Programar</button>
      </form>
      @if (programados()?.filas?.length) {
        <ul class="lista">
          @for (f of programados()!.filas; track f.id) {
            <li class="fila-entre"><span><b>{{ f.nombre }}</b> <small class="tenue">{{ f.frecuencia === 'Semanal' ? 'cada lunes' : 'cada mes' }}@if (f.ultimoEnvio) { · último {{ f.ultimoEnvio }} }@if (!f.activo) { · pausado }</small>
              @if (f.ultimoError) { <br /><small style="color:var(--error)">{{ f.ultimoError }}</small> }</span>
              <span class="fila-btn"><button class="btn fantasma chico" type="button" (click)="enviarYa(f.id)">Enviar ahora</button>
                <button class="btn fantasma chico" type="button" (click)="quitarProgramado(f.id)" [attr.aria-label]="'Quitar ' + f.nombre"><app-icono nombre="trash-2" [tam]="14" /></button></span></li>
          }
        </ul>
      }
    </section>
    <section class="tarjeta" style="margin-bottom:1.2rem" aria-labelledby="tit-informes">
      <div class="tarjeta-cab"><div><h2 id="tit-informes">Informes archivísticos</h2>
        <p class="pequeno tenue">Para el ente rector y la rendición de cuentas: se generan en PDF/A o Excel y su descarga queda en la bitácora.</p></div></div>
      <div class="fila-btn" style="align-items:end;flex-wrap:wrap;gap:.6rem">
        <label class="campo"><span>Año del informe</span>
          <select name="anio" [ngModel]="anio()" (ngModelChange)="anio.set(+$event)">@for (a of anios; track a) { <option [value]="a">{{ a }}</option> }</select></label>
        <button class="btn sec" type="button" (click)="informe('informe-anual', 'pdf')"><app-icono nombre="file-down" [tam]="16" />Informe anual de desarrollo archivístico (PDF)</button>
        <button class="btn fantasma" type="button" (click)="informe('informe-anual', 'xlsx')">Excel</button>
        <button class="btn sec" type="button" (click)="informe('datos-personales', 'pdf')"><app-icono nombre="shield-alert" [tam]="16" />Inventario de datos personales (PDF)</button>
        <button class="btn fantasma" type="button" (click)="informe('datos-personales', 'xlsx')">Excel</button>
      </div>
    </section>
    @if (r(); as r) {
      <section class="rejilla r-4 kpis" style="margin-bottom:1.2rem">
        <div class="tarjeta kpi compacto"><span class="etq"><app-icono nombre="file-text" />Documentos</span><span class="val">{{ n(r.documentos) }}</span><small>registrados</small></div>
        <div class="tarjeta kpi compacto"><span class="etq"><app-icono nombre="folder-open" />Expedientes</span><span class="val">{{ n(r.expedientes) }}</span><small>en todas las fases</small></div>
        <div class="tarjeta kpi compacto ok"><span class="etq"><app-icono nombre="pen-line" />Firmas</span><span class="val">{{ n(r.firmas) }}</span><small>firmas y vistos buenos</small></div>
        <div class="tarjeta kpi compacto"><span class="etq"><app-icono nombre="hard-drive" />Almacenado</span><span class="val">{{ tam(r.bytes) }}</span><small>cifrado</small></div>
      </section>
      <div class="rejilla r-principal" style="margin-bottom:1.2rem">
        <section class="tarjeta">
          <div class="tarjeta-cab"><h2>Producción documental por mes</h2><button class="btn fantasma chico" type="button" (click)="exportar('documentos')"><app-icono nombre="file-down" [tam]="14" />Excel</button></div>
          <app-columnas [a]="r.documentosPorMes" [b]="r.emitidosPorMes" />
        </section>
        <section class="tarjeta">
          <div class="tarjeta-cab"><h2>Expedientes por fase</h2><button class="btn fantasma chico" type="button" (click)="exportar('fases')"><app-icono nombre="file-down" [tam]="14" />Excel</button></div>
          <app-barras titulo="Expedientes por fase" [datos]="r.expedientesPorFase" />
          <div class="tarjeta-cab" style="margin-top:1.2rem"><h2>Préstamos</h2><button class="btn fantasma chico" type="button" (click)="exportar('prestamos')"><app-icono nombre="file-down" [tam]="14" />Excel</button></div>
          <app-barras titulo="Préstamos" [datos]="r.prestamos" />
        </section>
      </div>
      <div class="rejilla r-3" style="margin-bottom:1.2rem">
        <section class="tarjeta"><div class="tarjeta-cab"><h2>Por tipo</h2><button class="btn fantasma chico" type="button" (click)="exportar('tipos')"><app-icono nombre="file-down" [tam]="14" />Excel</button></div>
          <app-barras titulo="Documentos por tipo" [datos]="r.porTipo" /></section>
        <section class="tarjeta"><div class="tarjeta-cab"><h2>Por nivel de acceso</h2><button class="btn fantasma chico" type="button" (click)="exportar('niveles')"><app-icono nombre="file-down" [tam]="14" />Excel</button></div>
          <app-barras titulo="Documentos por nivel" [datos]="r.porNivel" /></section>
        <section class="tarjeta"><div class="tarjeta-cab"><h2>Por unidad</h2><button class="btn fantasma chico" type="button" (click)="exportar('unidades')"><app-icono nombre="file-down" [tam]="14" />Excel</button></div>
          <app-barras titulo="Documentos por unidad" [datos]="r.porUnidad" /></section>
      </div>
      @if (r.productores?.length) {
        <section class="tarjeta" style="margin-bottom:1.2rem">
          <div class="tarjeta-cab"><div><h2>Por área y proceso productor</h2><p>Cada nodo suma lo que está debajo en la estructura archivística. «Por transferir»: cerrados en gestión con el plazo vencido.</p></div>
            <button class="btn fantasma chico" type="button" (click)="exportar('productores')"><app-icono nombre="file-down" [tam]="14" />Excel</button></div>
          <div class="tabla-envoltura"><table class="tabla">
            <thead><tr><th>Área o proceso</th><th>Expedientes</th><th>Abiertos</th><th>Documentos</th><th>Por transferir</th></tr></thead>
            <tbody>
              @for (f of r.productores; track f.dimension + f.codigo) {
                <tr><td><b>{{ f.nombre }}</b><br /><small class="tenue"><span class="mono">{{ f.codigo }}</span> · {{ f.dimension === 'Organica' ? 'Orgánica' : 'Procesos' }} · {{ f.ruta }}</small></td>
                  <td>{{ f.expedientes }}</td><td>{{ f.abiertos }}</td><td>{{ f.documentos }}</td>
                  <td>@if (f.porTransferir) { <span class="pastilla aviso">{{ f.porTransferir }}</span> } @else { 0 }</td></tr>
              }
            </tbody>
          </table></div>
        </section>
      }
      <section class="tarjeta" style="margin-bottom:1.2rem">
        <div class="tarjeta-cab"><div><h2>Atención de distribuciones por unidad</h2><p>Trámites y copias recibidos por cada unidad, ordenados por vencidos.</p></div>
          <button class="btn fantasma chico" type="button" (click)="exportar('distribucion')"><app-icono nombre="file-down" [tam]="14" />Excel</button></div>
        <div class="tabla-envoltura"><table class="tabla">
          <thead><tr><th>Unidad</th><th>En trámite</th><th>Vencidas</th><th>Atendidas</th><th>Tiempo medio de atención</th></tr></thead>
          <tbody>
            @for (f of r.distribucion; track f.unidad) {
              <tr><td>{{ f.unidad }}</td><td>{{ f.pendientes }}</td><td>@if (f.vencidas) { <span class="pastilla error">{{ f.vencidas }}</span> } @else { 0 }</td>
                <td>{{ f.atendidas }}</td><td>{{ f.horasPromedio === null ? '—' : horas(f.horasPromedio) }}</td></tr>
            } @empty { <tr><td colspan="5" class="tenue pequeno">Sin distribuciones.</td></tr> }
          </tbody>
        </table></div>
      </section>
      <div class="rejilla r-3">
        <section class="tarjeta"><div class="tarjeta-cab"><h2>Almacenamiento</h2></div><app-barras titulo="Bytes por proveedor" [datos]="proveedores()" [formato]="tam" /></section>
        <section class="tarjeta"><div class="tarjeta-cab"><h2>Búsqueda de contenido</h2></div><app-barras titulo="Estado de indexación" [datos]="indexacion()" /></section>
        <section class="tarjeta"><div class="tarjeta-cab"><h2>Bitácora (30 días)</h2></div><app-barras titulo="Eventos por categoría" [datos]="r.bitacora" /></section>
      </div>
    } @else if (cargando()) { <section class="tarjeta"><p class="tenue">Calculando…</p></section> }
  `,
})
export class Reportes {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly meses = signal(12);
  protected readonly r = signal<ResumenReportes | null>(null);
  protected readonly cargando = signal(false);
  protected readonly anios = Array.from({ length: 6 }, (_, i) => new Date().getFullYear() - i);
  protected readonly anio = signal(new Date().getFullYear() - 1);
  protected readonly n = (v: number) => v.toLocaleString('es-CR');
  protected readonly tam = tamanoLegible;
  protected readonly proveedores = computed(() => (this.r()?.almacenamiento ?? []).map((s) => ({ ...s, etiqueta: NOMBRES_PROVEEDOR[s.clave] ?? s.clave })));
  protected readonly indexacion = computed(() => (this.r()?.indexacion ?? []).map((s) => ({ ...s, etiqueta: NOMBRES_INDEXACION[s.clave] ?? s.clave })));

  protected readonly programados = signal<{ secciones: { codigo: string; nombre: string }[];
    filas: { id: string; seccion: string; nombre: string; frecuencia: 'Semanal' | 'Mensual'; activo: boolean; ultimoEnvio: string | null; ultimoError: string | null }[] } | null>(null);
  protected readonly pSeccion = signal('');
  protected readonly pFrecuencia = signal<'Semanal' | 'Mensual'>('Mensual');

  constructor() {
    effect(() => void this.cargar(this.meses()));
    void this.cargarProgramados();
  }

  private async cargarProgramados(): Promise<void> {
    try { this.programados.set(await firstValueFrom(this.http.get<NonNullable<ReturnType<typeof this.programados>>>('/api/reportes/programados'))); }
    catch { /* sin permiso o sin conexión: la tarjeta queda vacía */ }
  }

  protected async programar(): Promise<void> {
    try {
      await firstValueFrom(this.http.post('/api/reportes/programados', { seccion: this.pSeccion(), frecuencia: this.pFrecuencia() }));
      this.pSeccion.set('');
      this.avisos.ok('Reporte programado.');
      await this.cargarProgramados();
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async enviarYa(id: string): Promise<void> {
    try {
      await firstValueFrom(this.http.post(`/api/reportes/programados/${id}/enviar`, {}));
      this.avisos.ok('Reporte enviado a su correo.');
    } catch (e) { this.avisos.error(mensajeError(e)); }
    await this.cargarProgramados();
  }

  protected async quitarProgramado(id: string): Promise<void> {
    try {
      await firstValueFrom(this.http.delete(`/api/reportes/programados/${id}`));
      await this.cargarProgramados();
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  private async cargar(meses: number): Promise<void> {
    this.cargando.set(true);
    try {
      this.r.set(await firstValueFrom(this.http.get<ResumenReportes>('/api/reportes/resumen', { params: { meses } })));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.cargando.set(false);
    }
  }

  protected horas(h: number): string {
    return h < 48 ? `${h.toLocaleString('es-CR')} h` : `${(h / 24).toLocaleString('es-CR', { maximumFractionDigits: 1 })} días`;
  }

  protected async informe(cual: 'informe-anual' | 'datos-personales', formato: 'pdf' | 'xlsx'): Promise<void> {
    const anio = cual === 'informe-anual' ? `&anio=${this.anio()}` : '';
    const nombre = cual === 'informe-anual' ? `informe-archivistico-${this.anio()}.${formato}` : `inventario-datos-personales.${formato}`;
    try {
      await descargarProtegido(this.http, `/api/inventarios/${cual}?formato=${formato === 'xlsx' ? 'csv&hoja=xlsx' : formato}${anio}`, nombre);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async exportar(seccion: string): Promise<void> {
    try {
      await descargarProtegido(this.http, `/api/reportes/exportar?seccion=${seccion}&meses=${this.meses()}&hoja=xlsx`, `reporte-${seccion}.xlsx`);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }
}

const NOMBRES_INDEXACION: Record<string, string> = { Extraido: 'Indexados', SinTexto: 'Sin texto', Omitido: 'Omitidos por nivel o tamaño', Error: 'Con error', Pendiente: 'Pendientes' };
