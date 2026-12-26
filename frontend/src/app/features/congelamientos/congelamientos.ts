import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Congelamiento, CongelamientoLista, VistaPrevia } from '@core/congelamientos';
import { FuentesService } from '@core/fuentes';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Selector } from '@shared/selector';

import { preguntar } from '@shared/pregunta';
interface Form { nombre: string; referencia: string; motivo: string; series: string[]; unidadId: string | null; desde: string; hasta: string; incluyeNuevos: boolean; expedientes: string[]; documentos: string[]; }
const VACIO: Form = { nombre: '', referencia: '', motivo: '', series: [], unidadId: null, desde: '', hasta: '', incluyeNuevos: true, expedientes: [], documentos: [] };

/**
 * Congelamientos legales (legal hold): por un litigio, una auditoría o una investigación se retiene todo lo que cumpla unos
 * criterios (series, unidad, fechas) más lo que se agregue a mano. Nada retenido se puede eliminar, transferir ni anular
 * hasta que el congelamiento se levante; lo nuevo que cumpla los criterios entra solo.
 */
@Component({
  selector: 'app-congelamientos',
  imports: [FormsModule, RouterLink, Icono, Vacio, FechaPipe, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .disposicion { display: grid; grid-template-columns: minmax(0, 1fr) minmax(340px, 500px); gap: 1.2rem; align-items: start; }
    @media (max-width: 1100px) { .disposicion { grid-template-columns: minmax(0, 1fr); } }
    .fila { padding: .75rem .4rem; border-bottom: 1px solid var(--borde, #e2e7f0); display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: .6rem; cursor: pointer; border-radius: 8px; }
    .fila:hover, .fila.sel { background: var(--fondo-suave, #f4f6fb); }
    .fila p { margin: .2rem 0 0; font-size: .85rem; }
    .form { display: grid; gap: .8rem; }
    .dos { display: grid; grid-template-columns: 1fr 1fr; gap: .6rem; }
    .elem { display: grid; grid-template-columns: auto minmax(0, 1fr) auto; gap: .5rem; align-items: center; padding: .45rem 0; border-bottom: 1px solid var(--borde, #e2e7f0); }
    .elem:last-child { border-bottom: 0; }
    .previa { background: var(--fondo-suave, #f4f6fb); border-radius: 10px; padding: .7rem .9rem; font-size: .9rem; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Archivo</div><h1>Congelamientos legales</h1>
        <p>Retienen todo lo relacionado con un litigio, una auditoría o una investigación: no se puede eliminar, transferir ni anular hasta levantar el congelamiento.</p></div>
      @if (puedeGestionar()) { <button class="btn" type="button" (click)="nuevo()"><app-icono nombre="plus" [tam]="16" />Nuevo congelamiento</button> }
    </div>
    <div class="disposicion">
      <section class="tarjeta">
        <div class="tarjeta-cab fila-entre"><h2>Congelamientos</h2>
          <label class="interruptor pequeno">Ver levantados<input type="checkbox" name="todos" [ngModel]="verTodos()" (ngModelChange)="verTodos.set($event)" /></label></div>
        @for (c of visibles(); track c.id) {
          <div class="fila" [class.sel]="detalle()?.id === c.id" (click)="abrir(c.id)" (keydown.enter)="abrir(c.id)" tabindex="0" role="button">
            <div><span class="mono">{{ c.codigo }}</span> · <b>{{ c.nombre }}</b>
              <p class="tenue">{{ c.expedientes }} expedientes · {{ c.documentos }} documentos sueltos · {{ c.creadoPor ?? '—' }}, {{ c.creadoEn | fecha: false }}{{ c.referencia ? ' · ' + c.referencia : '' }}</p></div>
            @if (c.activo) { <span class="pastilla error"><app-icono nombre="gavel" [tam]="12" />Vigente</span> } @else { <span class="pastilla">Levantado {{ c.levantadoEn | fecha: false }}</span> }
          </div>
        } @empty { <app-vacio icono="gavel" titulo="Sin congelamientos" [texto]="verTodos() ? 'Todavía no se ha creado ninguno.' : 'No hay congelamientos vigentes.'" /> }
      </section>

      @if (creando()) {
        <section class="tarjeta">
          <div class="tarjeta-cab"><h2>Nuevo congelamiento</h2><p>Indique criterios, elementos puntuales o ambos. Los criterios se combinan: deben cumplirse todos.</p></div>
          <form class="form" (ngSubmit)="crear()" novalidate>
            <label class="campo"><span>Nombre <em>*</em></span>
              <input name="nombre" maxlength="200" placeholder="Ej.: Litigio Proveedor X" [ngModel]="f().nombre" (ngModelChange)="poner('nombre', $event)" [attr.aria-invalid]="!!errores()['nombre']" />
              @if (errores()['nombre']) { <small class="error-campo">{{ errores()['nombre'] }}</small> }</label>
            <label class="campo"><span>Referencia</span>
              <input name="referencia" maxlength="200" placeholder="Expediente judicial, oficio de auditoría…" [ngModel]="f().referencia" (ngModelChange)="poner('referencia', $event)" /></label>
            <label class="campo"><span>Motivo <em>*</em></span>
              <textarea name="motivo" rows="2" maxlength="1000" [ngModel]="f().motivo" (ngModelChange)="poner('motivo', $event)" [attr.aria-invalid]="!!errores()['motivo']"></textarea>
              @if (errores()['motivo']) { <small class="error-campo">{{ errores()['motivo'] }}</small> } @else { <small class="ayuda">Al menos 10 caracteres.</small> }</label>
            <fieldset class="campo"><legend>Criterios</legend>
              <div class="form">
                <label class="campo"><span id="et-series">Series documentales</span>
                  <app-selector name="series" multiple aria-labelledby="et-series" [fuente]="fuenteSeries" placeholder="Todas las series" [ngModel]="f().series" (ngModelChange)="poner('series', $event)" />
                  @if (errores()['series']) { <small class="error-campo">{{ errores()['series'] }}</small> }</label>
                <label class="campo"><span id="et-unidad">Unidad</span>
                  <app-selector name="unidad" aria-labelledby="et-unidad" [fuente]="fuenteUnidades" placeholder="Todas las unidades" [ngModel]="f().unidadId" (ngModelChange)="poner('unidadId', $event)" />
                  @if (errores()['unidadId']) { <small class="error-campo">{{ errores()['unidadId'] }}</small> }</label>
                <div class="dos">
                  <label class="campo"><span>Creados desde</span><input type="date" name="desde" [ngModel]="f().desde" (ngModelChange)="poner('desde', $event)" /></label>
                  <label class="campo"><span>Hasta</span><input type="date" name="hasta" [ngModel]="f().hasta" (ngModelChange)="poner('hasta', $event)" [attr.aria-invalid]="!!errores()['hasta']" />
                    @if (errores()['hasta']) { <small class="error-campo">{{ errores()['hasta'] }}</small> }</label>
                </div>
                <label class="interruptor">Incluir lo nuevo que cumpla los criterios<input type="checkbox" name="nuevos" [ngModel]="f().incluyeNuevos" (ngModelChange)="poner('incluyeNuevos', $event)" /></label>
              </div>
            </fieldset>
            <label class="campo"><span id="et-exp">Expedientes puntuales</span>
              <app-selector name="expedientes" multiple aria-labelledby="et-exp" [fuente]="fuenteExpedientes" placeholder="Busque por código o título" [ngModel]="f().expedientes" (ngModelChange)="poner('expedientes', $event)" /></label>
            <label class="campo"><span id="et-doc">Documentos puntuales</span>
              <app-selector name="documentos" multiple aria-labelledby="et-doc" [fuente]="fuenteDocumentos" placeholder="Busque por código o título" [ngModel]="f().documentos" (ngModelChange)="poner('documentos', $event)" /></label>
            @if (previa(); as p) {
              <div class="previa" role="status"><b>Retendría {{ p.expedientes }} expedientes y {{ p.documentos }} documentos sueltos</b> por los criterios{{ f().expedientes.length || f().documentos.length ? ', más los elegidos a mano' : '' }}.
                @if (p.muestra.length) { <br /><small class="tenue">{{ p.muestra.join(' · ') }}{{ p.expedientes + p.documentos > p.muestra.length ? '…' : '' }}</small> }</div>
            }
            @if (errores()['general']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] }}</div></div> }
            <div class="fila-btn">
              <button class="btn sec" type="button" (click)="vistaPrevia()" [disabled]="guardando()"><app-icono nombre="eye" [tam]="15" />Ver qué retiene</button>
              <button class="btn" type="submit" [disabled]="guardando()"><app-icono nombre="gavel" [tam]="15" />Congelar</button>
              <button class="btn fantasma" type="button" (click)="creando.set(false)">Cancelar</button>
            </div>
          </form>
        </section>
      } @else if (detalle(); as c) {
        <section class="tarjeta">
          <div class="tarjeta-cab fila-entre"><div><h2><span class="mono">{{ c.codigo }}</span> · {{ c.nombre }}</h2>
            <p>{{ c.activo ? 'Vigente desde el ' : 'Creado el ' }}{{ c.creadoEn | fecha }} por {{ c.creadoPor ?? '—' }}</p></div>
            @if (puedeGestionar() && c.elementos.length) {
              <button class="btn sec chico" type="button" (click)="paquete(c)" [disabled]="empaquetando()" title="ZIP con los archivos, índice, bitácora, huellas SHA-256 selladas y constancia de cadena de custodia">
                <app-icono nombre="download" [tam]="14" />{{ empaquetando() ? 'Armando el paquete…' : 'Paquete para juicio o auditoría' }}</button>
            }</div>
          <dl class="dl">
            @if (c.referencia) { <dt>Referencia</dt><dd>{{ c.referencia }}</dd> }
            <dt>Motivo</dt><dd>{{ c.motivo }}</dd>
            <dt>Criterios</dt><dd>{{ criterios(c) }}</dd>
            @if (!c.activo) { <dt>Levantado</dt><dd>{{ c.levantadoEn | fecha }} por {{ c.levantadoPor ?? '—' }}<br /><small>{{ c.motivoLevantamiento }}</small></dd> }
          </dl>
          @if (c.activo && puedeGestionar()) {
            <div class="fila-entre" style="gap:.4rem;margin:.8rem 0;justify-content:flex-start;flex-wrap:wrap">
              <app-selector name="agregarExp" style="min-width:14rem;flex:1" [fuente]="fuenteExpedientes" placeholder="Agregar expediente…" [ngModel]="agregarExp()" (ngModelChange)="agregar('expediente', $event)" />
              <app-selector name="agregarDoc" style="min-width:14rem;flex:1" [fuente]="fuenteDocumentos" placeholder="Agregar documento…" [ngModel]="agregarDoc()" (ngModelChange)="agregar('documento', $event)" />
            </div>
          }
          <h3 class="pequeno" style="margin:.6rem 0 .2rem">Retenido ({{ c.elementos.length }})</h3>
          @for (e of c.elementos; track e.id) {
            <div class="elem">
              <app-icono [nombre]="e.entidadTipo === 'Expediente' ? 'folder' : 'file-text'" [tam]="16" />
              <div><a [routerLink]="[e.entidadTipo === 'Expediente' ? '/expedientes' : '/documentos', e.entidadId]" class="mono">{{ e.codigo }}</a> · {{ e.titulo }}
                <br /><small class="tenue">{{ e.manual ? 'Agregado a mano' : 'Por criterios' }}{{ e.serie ? ' · ' + e.serie : '' }} · {{ e.agregadoEn | fecha: false }}</small></div>
              @if (c.activo && e.manual && puedeGestionar()) { <button class="btn fantasma chico" type="button" (click)="quitar(e.id)" [attr.aria-label]="'Quitar ' + e.codigo"><app-icono nombre="x" [tam]="14" /></button> }
            </div>
          } @empty { <p class="tenue pequeno">Nada retenido todavía.</p> }
          @if (c.activo && puedeGestionar()) {
            <div class="form" style="margin-top:1rem;border-top:1px solid var(--borde, #e2e7f0);padding-top:.9rem">
              <label class="campo"><span>Motivo para levantarlo</span>
                <textarea name="motivoLevantar" rows="2" maxlength="1000" placeholder="Sentencia firme, cierre de la auditoría…" [ngModel]="motivoLevantar()" (ngModelChange)="motivoLevantar.set($event)"></textarea></label>
              <button class="btn peligro" type="button" style="justify-self:start" [disabled]="motivoLevantar().trim().length < 10" (click)="levantar(c)">Levantar congelamiento</button>
            </div>
          }
        </section>
      } @else {
        <section class="tarjeta"><app-vacio icono="gavel" titulo="Elija un congelamiento" texto="Verá qué retiene, sus criterios y quién lo creó." /></section>
      }
    </div>
  `,
})
export class Congelamientos {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly router = inject(Router);
  private readonly fuentes = inject(FuentesService);
  protected readonly puedeGestionar = computed(() => this.sesion.tiene('expedientes.bloqueo_legal'));
  private readonly sesion = inject(SesionService);
  protected readonly fuenteSeries = this.fuentes.seriesDocumentales();
  protected readonly fuenteUnidades = this.fuentes.unidades();
  protected readonly fuenteExpedientes = this.fuentes.expedientes();
  protected readonly fuenteDocumentos = this.fuentes.documentos();
  protected readonly lista = signal<CongelamientoLista[]>([]);
  protected readonly verTodos = signal(false);
  protected readonly visibles = computed(() => this.verTodos() ? this.lista() : this.lista().filter((c) => c.activo));
  protected readonly detalle = signal<Congelamiento | null>(null);
  protected readonly creando = signal(false);
  protected readonly f = signal<Form>({ ...VACIO });
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly guardando = signal(false);
  protected readonly previa = signal<VistaPrevia | null>(null);
  protected readonly motivoLevantar = signal('');
  protected readonly agregarExp = signal<string | null>(null);
  protected readonly agregarDoc = signal<string | null>(null);

  constructor() {
    void this.cargar();
    const id = inject(ActivatedRoute).snapshot.queryParamMap.get('id');
    if (id) void this.abrir(id);
  }

  private async cargar(): Promise<void> {
    this.lista.set(await firstValueFrom(this.http.get<CongelamientoLista[]>('/api/congelamientos')).catch(() => []));
  }

  protected async abrir(id: string): Promise<void> {
    try {
      this.detalle.set(await firstValueFrom(this.http.get<Congelamiento>(`/api/congelamientos/${id}`)));
      this.creando.set(false);
      this.motivoLevantar.set('');
      void this.router.navigate([], { queryParams: { id }, replaceUrl: true });
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected nuevo(): void {
    this.f.set({ ...VACIO });
    this.errores.set({});
    this.previa.set(null);
    this.creando.set(true);
  }

  protected poner<K extends keyof Form>(k: K, v: Form[K]): void {
    this.f.update((f) => ({ ...f, [k]: v }));
    this.errores.update((e) => ({ ...e, [k]: '' }));
    this.previa.set(null);
  }

  protected criterios(c: Congelamiento): string {
    const p: string[] = [];
    if (c.series.length) p.push(`series ${c.series.join(', ')}`);
    if (c.unidad) p.push(`unidad ${c.unidad}`);
    if (c.desde || c.hasta) p.push(`creados ${c.desde ? 'desde ' + c.desde.split('-').reverse().join('/') : ''}${c.desde && c.hasta ? ' ' : ''}${c.hasta ? 'hasta ' + c.hasta.split('-').reverse().join('/') : ''}`);
    if (!p.length) return 'Solo los elementos agregados a mano.';
    return p.join(' · ') + (c.incluyeNuevos ? ' (incluye lo nuevo)' : ' (solo lo que había al crearlo)');
  }

  private cuerpo() {
    const f = this.f();
    return { series: f.series, unidadId: f.unidadId || null, desde: f.desde || null, hasta: f.hasta || null };
  }

  protected async vistaPrevia(): Promise<void> {
    try { this.previa.set(await firstValueFrom(this.http.post<VistaPrevia>('/api/congelamientos/vista-previa', this.cuerpo()))); }
    catch (e) { const c = erroresCampo(e); this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) }); }
  }

  protected async crear(): Promise<void> {
    const f = this.f();
    const e: Record<string, string> = {};
    if (!f.nombre.trim()) e['nombre'] = 'Escriba un nombre.';
    if (f.motivo.trim().length < 10) e['motivo'] = 'El motivo debe tener al menos 10 caracteres.';
    this.errores.set(e);
    if (Object.keys(e).length) return;
    this.guardando.set(true);
    try {
      const c = await firstValueFrom(this.http.post<{ id: string; codigo: string; elementos: number }>('/api/congelamientos', {
        nombre: f.nombre.trim(), referencia: f.referencia.trim() || null, motivo: f.motivo.trim(), ...this.cuerpo(), incluyeNuevos: f.incluyeNuevos,
        expedientes: f.expedientes, documentos: f.documentos,
      }));
      this.avisos.ok(`${c.codigo} creado: retiene ${c.elementos} elementos.`);
      await this.cargar();
      await this.abrir(c.id);
    } catch (err) {
      const c = erroresCampo(err);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(err) });
    } finally { this.guardando.set(false); }
  }

  protected async agregar(tipo: 'expediente' | 'documento', id: string | null): Promise<void> {
    const c = this.detalle();
    if (!c || !id) return;
    try {
      await firstValueFrom(this.http.post(`/api/congelamientos/${c.id}/elementos`, tipo === 'expediente' ? { expedienteId: id } : { documentoId: id }));
      this.avisos.ok('Agregado al congelamiento.');
      await Promise.all([this.cargar(), this.abrir(c.id)]);
    } catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.agregarExp.set(null); this.agregarDoc.set(null); }
  }

  protected async quitar(elemento: string): Promise<void> {
    const c = this.detalle();
    if (!c) return;
    try {
      await firstValueFrom(this.http.delete(`/api/congelamientos/${c.id}/elementos/${elemento}`));
      await Promise.all([this.cargar(), this.abrir(c.id)]);
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected readonly empaquetando = signal(false);

  /** Descarga el paquete con cadena de custodia (puede tardar si hay muchos archivos). */
  protected async paquete(c: Congelamiento): Promise<void> {
    this.empaquetando.set(true);
    try {
      const b = await firstValueFrom(this.http.get(`/api/congelamientos/${c.id}/paquete`, { responseType: 'blob' }));
      const url = URL.createObjectURL(b);
      const a = document.createElement('a');
      a.href = url; a.download = `paquete-${c.codigo}.zip`; a.click();
      setTimeout(() => URL.revokeObjectURL(url), 10_000);
      this.avisos.ok('Paquete descargado. Incluye la constancia de cadena de custodia.');
    } catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.empaquetando.set(false); }
  }

  protected async levantar(c: Congelamiento): Promise<void> {
    if (!await preguntar(`¿Levantar ${c.codigo}? Lo que retiene vuelve a seguir su plazo de conservación (salvo que otro congelamiento lo retenga).`)) return;
    try {
      await firstValueFrom(this.http.post(`/api/congelamientos/${c.id}/levantar`, { motivo: this.motivoLevantar().trim() }));
      this.avisos.ok(`${c.codigo} levantado.`);
      await Promise.all([this.cargar(), this.abrir(c.id)]);
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }
}
