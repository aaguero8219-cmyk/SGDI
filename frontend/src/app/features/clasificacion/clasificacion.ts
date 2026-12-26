import { HttpClient } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { DatosPersonales, NOMBRE_DATOS_PERSONALES, NOMBRE_DISPOSICION, NOMBRE_TIPO_NODO, Nodo, SeriesService, TipoNodo } from '@core/archivo';
import { CatalogosService, DisposicionFinal, descargarProtegido } from '@core/documentos';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { ElementoCatalogo, Unidad } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { EtiquetasService } from '@core/etiquetas.service';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';
import { Selector } from '@shared/selector';
import { opcionDe } from '@core/fuentes';

import { preguntar } from '@shared/pregunta';
interface FormNodo {
  id: string | null; codigo: string; nombre: string; descripcion: string; tipo: TipoNodo; padreId: string; unidadId: string;
  plazoGestionAnios: number; plazoCentralAnios: number; disposicion: DisposicionFinal; nivelAccesoSugerido: string; justificacion: string; orden: number;
  datosPersonales: DatosPersonales; declarada: boolean; eventoRetencion: string;
}

const ICONO_TIPO: Record<TipoNodo, string> = { Seccion: 'folder-tree', Serie: 'folder-open', Subserie: 'file-text' };

@Component({
  selector: 'app-clasificacion',
  imports: [FormsModule, NgTemplateOutlet, RouterLink, Icono, Vacio, Nivel, FechaPipe, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Gestión de archivo</div><h1>Cuadro de clasificación</h1>
        <p>Secciones, series y subseries documentales con su tabla de retención: cuánto tiempo se conserva cada serie y qué pasa al final.</p></div>
      <div class="fila-btn">
        <button class="btn sec" type="button" (click)="exportar()"><app-icono nombre="file-down" [tam]="16" />Exportar tabla (Excel)</button>
        @if (puedeGestionar) { <button class="btn" type="button" (click)="nuevo(null)"><app-icono nombre="plus" [tam]="16" />Nueva sección</button> }
      </div>
    </div>
    @if (!puedeGestionar) {
      <div class="aviso-banda info pequeno" style="margin-bottom:1rem"><app-icono nombre="info" /><div>Vista de consulta. Agregar secciones, series y subseries, editarlas o desactivarlas
        requiere el permiso «Gestionar cuadro de clasificación» (rol Archivista). Si se lo acaban de asignar, cierre sesión y vuelva a ingresar.</div></div>
    }

    <div class="rejilla r-lateral-izq">
      <section class="tarjeta">
        <div class="filtros">
          <label class="campo buscar"><span class="sr">Buscar</span><app-icono nombre="search" [tam]="16" />
            <input type="search" placeholder="Código o nombre" [ngModel]="texto()" (ngModelChange)="texto.set($event)" /></label>
          <label class="interruptor pequeno"><input type="checkbox" [ngModel]="verInactivos()" (ngModelChange)="verInactivos.set($event)" /><span>Ver inactivos</span></label>
        </div>
        <div style="margin:0 -.5rem">
          @if (raices().length) {
            <ul class="arbol" aria-label="Cuadro de clasificación">
              <ng-container *ngTemplateOutlet="rama; context: { $implicit: raices() }" />
            </ul>
          } @else if (!cargando()) { <app-vacio icono="folder-tree" titulo="Sin coincidencias" /> }
        </div>
        <ng-template #rama let-nodos>
          @for (n of nodos; track n.id) {
            <li>
              <div class="arbol-fila">
                  @if (tieneHijos(n)) {
                    <button type="button" class="arbol-alternar" [attr.aria-expanded]="abiertos().has(n.id) || filtrando()"
                      [attr.aria-label]="(abiertos().has(n.id) || filtrando() ? 'Contraer ' : 'Expandir ') + n.nombre" (click)="alternar(n, $event)">
                      <app-icono [nombre]="abiertos().has(n.id) || filtrando() ? 'chevron-down' : 'chevron-right'" [tam]="14" /></button>
                  } @else { <span class="arbol-hueco"></span> }
                  <button type="button" class="arbol-elegir" [attr.aria-current]="sel()?.id === n.id" (click)="elegir(n)" [style.opacity]="n.activo ? 1 : .55">
                    <app-icono [nombre]="icono(n.tipo)" />
                    <span style="flex:1;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap">{{ n.nombre }}</span>
                    <span class="cod">{{ n.codigo }}</span>
                  </button>
                </div>
              @if (tieneHijos(n) && (abiertos().has(n.id) || filtrando())) {
                <ul><ng-container *ngTemplateOutlet="rama; context: { $implicit: hijos(n.id) }" /></ul>
              }
            </li>
          }
        </ng-template>
      </section>

      <section class="tarjeta">
        @if (sel(); as n) {
          <div class="tarjeta-cab">
            <div><span class="etiqueta">{{ tipoNombre(n.tipo) }} · <span class="mono">{{ n.codigo }}</span></span><h2 style="margin-top:2px">{{ n.nombre }}</h2></div>
            @if (puedeGestionar) {
              <div class="fila-btn">
                @if (n.tipo !== 'Subserie') {
                  <button class="btn sec chico" type="button" (click)="nuevo(n)"><app-icono nombre="plus" [tam]="14" />{{ n.tipo === 'Seccion' ? 'Serie o subsección' : 'Subserie' }}</button> }
                <button class="btn sec chico" type="button" (click)="editar(n)"><app-icono nombre="pen-line" [tam]="14" />Editar</button>
                <button class="btn fantasma chico" type="button" (click)="activar(n)">{{ n.activo ? 'Desactivar' : 'Activar' }}</button>
              </div>
            }
          </div>
          @if (!n.activo) { <div class="aviso-banda aviso pequeno" style="margin-bottom:1rem"><app-icono nombre="info" /><div>Inactivo: no se ofrece para clasificar expedientes nuevos.</div></div> }
          @if (n.descripcion) { <p class="tenue" style="margin-bottom:1rem">{{ n.descripcion }}</p> }
          @if (n.tipo !== 'Seccion') {
            <div class="rejilla r-3" style="margin-bottom:1.2rem">
              <div class="tarjeta kpi"><span class="etq"><app-icono nombre="folder-open" />Archivo de gestión</span><span class="val">{{ n.plazoGestionAnios }}</span><small>{{ n.plazoGestionAnios === 1 ? 'año' : 'años' }} desde el cierre</small></div>
              <div class="tarjeta kpi"><span class="etq"><app-icono nombre="archive" />Archivo central</span><span class="val">{{ n.plazoCentralAnios }}</span><small>{{ n.plazoCentralAnios === 1 ? 'año' : 'años' }} desde la transferencia</small></div>
              <div class="tarjeta kpi" [class.urgente]="n.disposicion === 'Eliminacion'" [class.ok]="n.disposicion === 'Conservacion'" [class.aviso]="n.disposicion === 'Seleccion'">
                <span class="etq"><app-icono [nombre]="n.disposicion === 'Eliminacion' ? 'trash-2' : n.disposicion === 'Conservacion' ? 'landmark' : 'filter'" />Disposición final</span>
                <span class="val" style="font-size:1.1rem">{{ disposicion(n.disposicion) }}</span><small>al vencer ambos plazos</small></div>
            </div>
          }
          <dl class="dl" style="margin-bottom:1.2rem">
            <dt>Unidad productora</dt><dd>{{ n.unidad ?? '—' }}</dd>
            @if (n.tipo !== 'Seccion') {
              <dt>Áreas y procesos</dt><dd>@for (p of n.productores ?? []; track p) { <span class="pastilla" style="margin:0 .25rem .25rem 0">{{ p }}</span> }
                @empty { <span class="tenue">Ninguno asociado</span> } <a routerLink="/estructura" class="pequeno">Estructura archivística</a></dd>
            }
            @if (n.tipo !== 'Seccion') {
              <dt>Nivel sugerido</dt><dd><app-nivel [codigo]="n.nivelAccesoSugerido" /></dd>
              <dt>Plazo de gestión desde</dt><dd>{{ n.eventoRetencion ? 'El evento: ' + n.eventoRetencion : 'El cierre del expediente' }}</dd>
              <dt>Justificación</dt><dd>{{ n.justificacion ?? '—' }}</dd>
              <dt>Datos personales</dt><dd>@if (n.datosPersonales && n.datosPersonales !== 'Ninguno') {
                <span class="pastilla" [class.error]="n.datosPersonales === 'Sensibles'" [class.aviso]="n.datosPersonales === 'Personales'">{{ datos(n.datosPersonales) }}</span> } @else { No contiene }</dd>
              <dt>Valor científico-cultural</dt><dd>@if (n.declaratoriaValor) {
                <span class="pastilla ok"><app-icono nombre="landmark" [tam]="12" />Declarada</span> {{ n.declaratoriaNumero }} del {{ n.declaratoriaFecha | fecha: false }}
                @if (n.declaratoriaObservacion) { <br /><small class="tenue">{{ n.declaratoriaObservacion }}</small> } } @else { Sin declaratoria }</dd>
              <dt>Expedientes</dt><dd>@if (n.expedientes) { <a [routerLink]="['/expedientes']" [queryParams]="{ serie: n.codigo }">{{ n.expedientes }} clasificados</a> } @else { Ninguno }</dd>
            }
          </dl>
          @if (n.tipo !== 'Seccion' && puedeGestionar) {
            <form class="tarjeta" style="margin-bottom:1.2rem" (ngSubmit)="declarar(n)" novalidate>
              <div class="tarjeta-cab"><div><h3 style="font-size:.95rem">Declaratoria de valor científico-cultural</h3>
                <p class="pequeno tenue">Resolución del ente rector que declara la serie de conservación permanente. Con ella la disposición pasa a conservación y sus expedientes no se pueden eliminar.</p></div></div>
              <label class="interruptor" style="margin-bottom:.6rem"><input type="checkbox" name="declarada" [ngModel]="decl().declarada" (ngModelChange)="campoDecl('declarada', $event)" /><span>La serie tiene declaratoria</span></label>
              @if (decl().declarada) {
                <div class="rejilla-campos">
                  <label class="campo"><span>Número de la resolución <em>*</em></span><input name="declNumero" maxlength="80" [ngModel]="decl().numero" (ngModelChange)="campoDecl('numero', $event)" /></label>
                  <label class="campo"><span>Fecha <em>*</em></span><input name="declFecha" type="date" [ngModel]="decl().fecha" (ngModelChange)="campoDecl('fecha', $event)" /></label>
                </div>
              }
              <label class="campo"><span>Observación</span><input name="declObs" maxlength="1000" [ngModel]="decl().observacion" (ngModelChange)="campoDecl('observacion', $event)" /></label>
              @if (errorDecl()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errorDecl() }}</div></div> }
              <button class="btn sec chico" type="submit" [disabled]="decl().declarada === !!n.declaratoriaValor && !decl().declarada"><app-icono nombre="save" [tam]="14" />Guardar declaratoria</button>
            </form>
          }
          @if (hijos(n.id).length) {
            <div class="tarjeta-cab"><h3 style="font-size:.95rem">Contiene</h3></div>
            <ul class="lista">
              @for (h of hijos(n.id); track h.id) {
                <li class="con-boton"><button type="button" class="fila-boton" (click)="elegir(h)">
                  <span class="ico-c"><app-icono [nombre]="icono(h.tipo)" /></span>
                  <span class="txt"><b>{{ h.nombre }}</b><small><span class="mono">{{ h.codigo }}</span> · {{ tipoNombre(h.tipo) }}
                    @if (h.tipo !== 'Seccion') { · {{ h.plazoGestionAnios }} + {{ h.plazoCentralAnios }} años · {{ disposicion(h.disposicion) }} }</small></span></button></li>
              }
            </ul>
          }
        } @else {
          <app-vacio icono="network" titulo="Elija un nodo del cuadro" texto="Verá sus plazos de retención, su disposición final y lo que contiene." />
        }
      </section>
    </div>

    <dialog #dlg aria-labelledby="tit-nodo">
      @if (form(); as f) {
        <form (ngSubmit)="guardar()" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-nodo">{{ f.id ? 'Editar' : 'Nuevo' }} {{ tipoNombre(f.tipo).toLowerCase() }}</h2>
            <p>@if (padreDe(f); as p) { Dentro de {{ p.nombre }}@if (p.codigo) { (<span class="mono">{{ p.codigo }}</span>) } } @else { En la raíz del cuadro }</p></div>
            <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            @if (tiposPosibles(f).length > 1) {
              <div class="pestanas" role="group" aria-label="Tipo de nodo" style="margin-bottom:.8rem">
                @for (t of tiposPosibles(f); track t) {
                  <button type="button" [attr.aria-pressed]="f.tipo === t" (click)="campo('tipo', t)">{{ tipoNombre(t) }}</button> }
              </div>
            }
            <div class="rejilla-campos">
              <label class="campo"><span>Código <em>*</em></span>
                <input name="codigo" maxlength="60" class="mono" [ngModel]="f.codigo" (ngModelChange)="campo('codigo', $event.toUpperCase())" [attr.aria-invalid]="!!errores()['codigo']" />
                @if (errores()['codigo']) { <small class="error-campo">{{ errores()['codigo'] }}</small> }</label>
              <label class="campo" style="grid-column:span 2"><span>Nombre <em>*</em></span>
                <input name="nombre" maxlength="200" [ngModel]="f.nombre" (ngModelChange)="campo('nombre', $event)" [attr.aria-invalid]="!!errores()['nombre']" />
                @if (errores()['nombre']) { <small class="error-campo">{{ errores()['nombre'] }}</small> }</label>
            </div>
            <label class="campo"><span>Descripción o función</span>
              <textarea name="descripcion" rows="2" maxlength="1000" [ngModel]="f.descripcion" (ngModelChange)="campo('descripcion', $event)"></textarea></label>
            <div class="rejilla-campos">
              <label class="campo"><span>Unidad productora</span>
                <app-selector name="unidad" [opciones]="optUnidades()" placeholder="Ninguna" [ngModel]="f.unidadId" (ngModelChange)="campo('unidadId', $event)" /></label>
              <label class="campo"><span>Orden</span>
                <input name="orden" type="number" min="0" [ngModel]="f.orden" (ngModelChange)="campo('orden', +$event)" /></label>
            </div>
            @if (f.tipo !== 'Seccion') {
              <fieldset class="grupo-campos"><legend>Tabla de retención</legend>
                <div class="rejilla-campos">
                  <label class="campo"><span>Años en gestión <em>*</em></span>
                    <input name="gestion" type="number" min="0" max="100" [ngModel]="f.plazoGestionAnios" (ngModelChange)="campo('plazoGestionAnios', +$event)" />
                    @if (errores()['plazoGestionAnios']) { <small class="error-campo">{{ errores()['plazoGestionAnios'] }}</small> }</label>
                  <label class="campo"><span>Años en central <em>*</em></span>
                    <input name="central" type="number" min="0" max="100" [ngModel]="f.plazoCentralAnios" (ngModelChange)="campo('plazoCentralAnios', +$event)" />
                    @if (errores()['plazoCentralAnios']) { <small class="error-campo">{{ errores()['plazoCentralAnios'] }}</small> }</label>
                  <label class="campo"><span>Disposición final <em>*</em></span>
                    <select name="disposicion" [ngModel]="f.disposicion" (ngModelChange)="campo('disposicion', $event)" [disabled]="f.declarada">
                      @for (d of etq.codigos('disposicion_final', disposiciones, f.disposicion); track d) { <option [value]="d">{{ disposicion(d) }}</option> }</select>
                    @if (f.declarada) { <small class="ayuda">Con declaratoria de valor científico-cultural, la disposición es conservación.</small> }
                    @if (errores()['disposicion']) { <small class="error-campo">{{ errores()['disposicion'] }}</small> }</label>
                  <label class="campo"><span>Nivel de acceso sugerido</span>
                    <select name="nivel" [ngModel]="f.nivelAccesoSugerido" (ngModelChange)="campo('nivelAccesoSugerido', $event)">
                      @for (n of niveles(); track n.codigo) { <option [value]="n.codigo">{{ n.nombre }}</option> }</select></label>
                </div>
                <label class="campo"><span>El plazo de gestión corre desde</span>
                  <input name="evento" maxlength="120" list="eventos-retencion" placeholder="El cierre del expediente" [ngModel]="f.eventoRetencion" (ngModelChange)="campo('eventoRetencion', $event)" />
                  <datalist id="eventos-retencion"><option value="Fin de la relación laboral"></option><option value="Vencimiento del contrato"></option>
                    <option value="Finalización del proyecto"></option><option value="Prescripción de la obligación"></option><option value="Baja del activo"></option></datalist>
                  <small class="ayuda">Vacío: desde el cierre. Con un evento, el plazo corre desde la fecha que se registra en cada expediente (a mano o por un sistema conectado).</small></label>
                <label class="campo"><span>Datos personales</span>
                  <select name="datosPersonales" [ngModel]="f.datosPersonales" (ngModelChange)="campo('datosPersonales', $event)">
                    @for (d of etq.codigos('datos_personales', tiposDatos, f.datosPersonales); track d) { <option [value]="d">{{ datos(d) }}</option> }</select>
                  <small class="ayuda">Alimenta el inventario de datos personales y advierte al preparar versiones públicas.</small></label>
                <label class="campo"><span>Justificación (valor administrativo, legal, fiscal o histórico)</span>
                  <textarea name="justificacion" rows="2" maxlength="1000" [ngModel]="f.justificacion" (ngModelChange)="campo('justificacion', $event)"></textarea></label>
              </fieldset>
            }
            @if (errores()['padreId'] || errores()['tipo'] || errores()['general']) {
              <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['padreId'] || errores()['tipo'] || errores()['general'] }}</div></div> }
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
            <button class="btn" type="submit" [disabled]="guardando()"><app-icono nombre="save" [tam]="16" />Guardar</button></div>
        </form>
      }
    </dialog>
  `,
})
export class Clasificacion {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly catalogos = inject(CatalogosService);
  private readonly series = inject(SeriesService);
  protected readonly sesion = inject(SesionService);
  protected readonly puedeGestionar = this.sesion.tiene('clasificacion.gestionar');
  protected readonly etq = inject(EtiquetasService).usar('disposicion_final', 'datos_personales');
  protected readonly disposiciones: DisposicionFinal[] = ['Conservacion', 'Seleccion', 'Eliminacion'];
  protected readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');

  protected readonly nodos = signal<Nodo[]>([]);
  protected readonly cargando = signal(true);
  protected readonly texto = signal('');
  protected readonly verInactivos = signal(false);
  protected readonly abiertos = signal(new Set<string>());
  protected readonly sel = signal<Nodo | null>(null);
  protected readonly form = signal<FormNodo | null>(null);
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly guardando = signal(false);
  protected readonly unidades = signal<Unidad[]>([]);
  protected readonly optUnidades = computed(() => this.unidades().map(opcionDe.unidad));
  protected readonly niveles = signal<ElementoCatalogo[]>([]);
  protected readonly tiposDatos: DatosPersonales[] = ['Ninguno', 'Personales', 'Sensibles'];
  protected readonly decl = signal({ declarada: false, numero: '', fecha: '', observacion: '' });
  protected readonly errorDecl = signal('');

  protected readonly filtrando = computed(() => this.texto().trim().length > 0);

  /** Nodos visibles: activos (o todos) y, si hay búsqueda, los que coinciden más sus ancestros. */
  private readonly visibles = computed(() => {
    const todos = this.nodos().filter((n) => n.activo || this.verInactivos());
    const t = this.texto().trim().toLowerCase();
    if (!t) return todos;
    const porId = new Map(todos.map((n) => [n.id, n]));
    const incluir = new Set<string>();
    for (const n of todos) {
      if (n.codigo.toLowerCase().includes(t) || n.nombre.toLowerCase().includes(t)) {
        for (let x: Nodo | undefined = n; x; x = x.padreId ? porId.get(x.padreId) : undefined) incluir.add(x.id);
      }
    }
    return todos.filter((n) => incluir.has(n.id));
  });
  protected readonly raices = computed(() => this.visibles().filter((n) => !n.padreId || !this.visibles().some((p) => p.id === n.padreId)));

  constructor() {
    void this.cargar();
    void firstValueFrom(this.http.get<Unidad[]>('/api/unidades')).then((u) => this.unidades.set(u.filter((x) => x.activa)));
    void this.catalogos.lista('nivel_acceso').then((l) => this.niveles.set(l));
  }

  private async cargar(seleccionar?: string): Promise<void> {
    try {
      const l = await firstValueFrom(this.http.get<Nodo[]>('/api/clasificacion'));
      this.nodos.set(l);
      if (!this.sel() && !seleccionar) this.abiertos.set(new Set(l.filter((n) => !n.padreId).map((n) => n.id)));
      const id = seleccionar ?? this.sel()?.id;
      this.sel.set(id ? (l.find((n) => n.id === id) ?? null) : null);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.cargando.set(false);
    }
  }

  protected hijos(id: string): Nodo[] {
    return this.visibles().filter((n) => n.padreId === id);
  }
  protected tieneHijos(n: Nodo): boolean {
    return this.visibles().some((x) => x.padreId === n.id);
  }
  protected icono(t: TipoNodo): string {
    return ICONO_TIPO[t];
  }
  protected tipoNombre(t: TipoNodo): string {
    return NOMBRE_TIPO_NODO[t];
  }
  protected disposicion(d: DisposicionFinal): string {
    return this.etq.nombre('disposicion_final', d, NOMBRE_DISPOSICION[d]);
  }
  protected datos(d: DatosPersonales): string {
    return this.etq.nombre('datos_personales', d, NOMBRE_DATOS_PERSONALES[d]);
  }
  protected campoDecl(k: 'declarada' | 'numero' | 'fecha' | 'observacion', v: string | boolean): void {
    this.decl.update((x) => ({ ...x, [k]: v }));
  }
  protected async declarar(n: Nodo): Promise<void> {
    const d = this.decl();
    if (!d.declarada && n.declaratoriaValor && !await preguntar('¿Levantar la declaratoria? La disposición no cambia: para eso, use una propuesta de tabla de plazos.')) return;
    this.errorDecl.set('');
    try {
      await firstValueFrom(this.http.post(`/api/clasificacion/${n.id}/declaratoria`, { declarada: d.declarada, numero: d.numero.trim() || null, fecha: d.fecha || null, observacion: d.observacion.trim() || null }));
      this.avisos.ok(d.declarada ? 'Declaratoria registrada: la serie se conserva.' : 'Declaratoria levantada.');
      this.series.invalidar();
      await this.cargar(n.id);
    } catch (e) {
      this.errorDecl.set(Object.values(erroresCampo(e))[0] ?? mensajeError(e));
    }
  }

  protected padreDe(f: FormNodo): Nodo | undefined {
    return this.nodos().find((n) => n.id === f.padreId);
  }

  protected alternar(n: Nodo, ev: Event): void {
    ev.stopPropagation();
    this.abiertos.update((s) => {
      const c = new Set(s);
      if (c.has(n.id)) c.delete(n.id);
      else c.add(n.id);
      return c;
    });
  }

  protected elegir(n: Nodo): void {
    this.sel.set(n);
    this.errorDecl.set('');
    this.decl.set({ declarada: !!n.declaratoriaValor, numero: n.declaratoriaNumero ?? '', fecha: n.declaratoriaFecha ?? '', observacion: n.declaratoriaObservacion ?? '' });
    // Abre la rama para que el nodo elegido quede a la vista en el árbol.
    this.abiertos.update((s) => {
      const c = new Set(s);
      for (let x: Nodo | undefined = n; x?.padreId; x = this.nodos().find((p) => p.id === x!.padreId)) c.add(x.padreId);
      return c;
    });
  }

  /** Tipos que admite un hijo según su padre: bajo una sección, serie o sección; bajo una serie, subserie. */
  protected tiposPosibles(f: FormNodo): TipoNodo[] {
    if (f.id) return [f.tipo];
    const p = this.padreDe(f);
    if (!p) return ['Seccion'];
    return p.tipo === 'Seccion' ? ['Serie', 'Seccion'] : ['Subserie'];
  }

  protected campo<K extends keyof FormNodo>(k: K, v: FormNodo[K]): void {
    this.form.update((f) => (f ? { ...f, [k]: v } : f));
  }

  protected nuevo(padre: Nodo | null): void {
    const tipo: TipoNodo = !padre ? 'Seccion' : padre.tipo === 'Seccion' ? 'Serie' : 'Subserie';
    this.errores.set({});
    this.form.set({
      id: null, codigo: padre ? `${padre.codigo}.` : '', nombre: '', descripcion: '', tipo, padreId: padre?.id ?? '', unidadId: padre?.unidadId ?? '',
      plazoGestionAnios: padre?.tipo === 'Serie' ? padre.plazoGestionAnios : 2, plazoCentralAnios: padre?.tipo === 'Serie' ? padre.plazoCentralAnios : 5,
      disposicion: padre?.tipo === 'Serie' ? padre.disposicion : 'Conservacion', nivelAccesoSugerido: padre?.nivelAccesoSugerido ?? 'INT', justificacion: '',
      orden: (this.nodos().reduce((m, n) => Math.max(m, n.orden), 0) + 1), datosPersonales: padre?.tipo === 'Serie' ? (padre.datosPersonales ?? 'Ninguno') : 'Ninguno', declarada: false, eventoRetencion: '',
    });
    this.dlg()?.nativeElement.showModal();
  }

  protected editar(n: Nodo): void {
    this.errores.set({});
    this.form.set({
      id: n.id, codigo: n.codigo, nombre: n.nombre, descripcion: n.descripcion ?? '', tipo: n.tipo, padreId: n.padreId ?? '', unidadId: n.unidadId ?? '',
      plazoGestionAnios: n.plazoGestionAnios, plazoCentralAnios: n.plazoCentralAnios, disposicion: n.disposicion, nivelAccesoSugerido: n.nivelAccesoSugerido,
      justificacion: n.justificacion ?? '', orden: n.orden, datosPersonales: n.datosPersonales ?? 'Ninguno', declarada: !!n.declaratoriaValor, eventoRetencion: n.eventoRetencion ?? '',
    });
    this.dlg()?.nativeElement.showModal();
  }

  protected async guardar(): Promise<void> {
    const f = this.form();
    if (!f) return;
    this.guardando.set(true);
    const cuerpo = { ...f, id: undefined, declarada: undefined, padreId: f.padreId || null, unidadId: f.unidadId || null, descripcion: f.descripcion || null, justificacion: f.justificacion || null, eventoRetencion: f.eventoRetencion.trim() || null };
    try {
      let id = f.id;
      if (id) await firstValueFrom(this.http.put(`/api/clasificacion/${id}`, cuerpo));
      else id = (await firstValueFrom(this.http.post<{ id: string }>('/api/clasificacion', cuerpo))).id;
      this.dlg()?.nativeElement.close();
      this.avisos.ok(f.id ? 'Cambios guardados.' : `${NOMBRE_TIPO_NODO[f.tipo]} creada.`);
      this.series.invalidar();
      await this.cargar(id);
      const nuevo = this.nodos().find((n) => n.id === id);
      if (nuevo) this.elegir(nuevo);
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
    } finally {
      this.guardando.set(false);
    }
  }

  protected async activar(n: Nodo): Promise<void> {
    try {
      await firstValueFrom(this.http.post(`/api/clasificacion/${n.id}/${n.activo ? 'desactivar' : 'activar'}`, {}));
      this.series.invalidar();
      this.avisos.ok(n.activo ? 'Nodo desactivado.' : 'Nodo activado.');
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async exportar(): Promise<void> {
    try {
      await descargarProtegido(this.http, '/api/clasificacion/exportar?hoja=xlsx', 'tabla-retencion.xlsx');
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }
}
