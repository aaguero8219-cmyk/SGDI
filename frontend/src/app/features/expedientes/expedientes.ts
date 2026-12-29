import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { CongelamientoResumen, CongelamientosService } from '@core/congelamientos';
import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, input, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ConfiguracionService } from '@core/configuracion.service';
import { MovimientoFisico, NOMBRE_DISPOSICION, NOMBRE_FASE, OpcionSerie, SeriesService, UbicacionFisica, clasePastillaFase } from '@core/archivo';
import { CatalogosService, ExpedienteDetalle, ExpedienteLista, FaseArchivo, descargarProtegido } from '@core/documentos';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { ElementoCatalogo, Pagina, Unidad } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { FechaPipe, Paginador, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';
import { SalasDatos } from '@shared/salas-datos';
import { Compartir, NOMBRE_NIVEL, alcanza } from '@shared/compartir';
import { Productor } from '@shared/productor';
import { Declaratoria } from '@shared/declaratoria';
import { Agrupacion, Explorador, SeleccionGrupo } from '@shared/explorador';
import { OpcionProductor, ProductorService, seriesPorProductor } from '@core/estructura';
import { OpcionSel, Selector } from '@shared/selector';
import { ResumenExpedienteIa } from './resumen-expediente';
import { opcionDe, opcionesSeries, FuentesService } from '@core/fuentes';

import { pedirTexto, preguntar } from '@shared/pregunta';
import { hoyLocal } from '@core/hoy';
export interface ModeloExpediente { id: string; nombre: string; descripcion: string | null; serie: string | null; nivelAcceso: string;
  requisitos: { nombre: string; tipoDocumental: string; obligatorio: boolean }[]; activo: boolean; expedientes: number; }
interface EstadoRequisito { nombre: string; tipoDocumental: string; tipoNombre: string | null; obligatorio: boolean; cantidad: number; documentos: string[]; cumple: boolean; }
interface Requisitos { modeloId: string | null; modelo: string | null; requisitos: EstadoRequisito[]; faltanObligatorios: number; total: number; }

interface FormExpediente {
  modeloId?: string;
  id: string | null; titulo: string; descripcion: string; serie: string; nivelAcceso: string; unidadId: string;
  /** Organización externa a la que pertenece el asunto (sus personas autorizadas lo ven en el portal). */
  enteExternoId?: string;
  areaProductoraId: string; procesoProductorId: string; actuales: OpcionProductor[];
  /** Valores al abrir la edición: cambiar nivel o unidad es una reclasificación (Administrar y motivo). */
  nivelOriginal?: string; unidadOriginal?: string; motivo?: string;
}

/** Formulario compartido por la lista y el detalle. */
abstract class ConFormulario {
  protected readonly http = inject(HttpClient);
  protected readonly avisos = inject(NotificacionesService);
  protected readonly catalogos = inject(CatalogosService);
  protected readonly sesion = inject(SesionService);
  protected readonly series = signal<OpcionSerie[]>([]);
  protected readonly niveles = signal<ElementoCatalogo[]>([]);
  protected readonly unidades = signal<Unidad[]>([]);
  protected readonly form = signal<FormExpediente | null>(null);
  private readonly productorSrv = inject(ProductorService);
  protected readonly seriesAgr = computed(() => seriesPorProductor(this.series(), this.productorSrv.opciones(), this.form()?.areaProductoraId ?? '', this.form()?.procesoProductorId ?? ''));
  protected readonly optSeriesAgr = computed(() => opcionesSeries(this.seriesAgr()));
  protected readonly optUnidades = computed(() => this.unidades().map(opcionDe.unidad));
  protected readonly entes = signal<{ id: string; nombre: string; tipo: string | null; provincia: string | null; canton: string | null }[]>([]);
  protected readonly optEntes = computed<OpcionSel[]>(() => this.entes().map((e) => ({ id: e.id, etiqueta: e.nombre, icono: 'building-2',
    detalle: [e.canton, e.provincia].filter(Boolean).join(', ') || null })));
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly modelos = signal<ModeloExpediente[]>([]);
  protected abstract readonly dlg: () => ElementRef<HTMLDialogElement> | undefined;

  constructor() {
    void inject(SeriesService).lista().then((l) => this.series.set(l)).catch(() => undefined);
    void this.catalogos.lista('nivel_acceso').then((l) => this.niveles.set(l.filter((n) => n.codigo !== 'RES' || this.sesion.tiene('documentos.restringidos'))));
    void firstValueFrom(this.http.get<Unidad[]>('/api/unidades')).then((u) => this.unidades.set(u.filter((x) => x.activa)));
    void firstValueFrom(this.http.get<ModeloExpediente[]>('/api/modelos-expediente')).then((m) => this.modelos.set(m)).catch(() => undefined);
    void firstValueFrom(this.http.get<{ id: string; nombre: string; tipo: string | null; provincia: string | null; canton: string | null }[]>('/api/entes-externos?activos=true'))
      .then((l) => this.entes.set(l)).catch(() => undefined);
  }

  /** Al elegir un modelo para un expediente nuevo se proponen su serie y su nivel de acceso. */
  protected elegirModelo(id: string): void {
    const m = this.modelos().find((x) => x.id === id);
    this.form.update((f) => (f ? { ...f, modeloId: id, ...(m ? { serie: m.serie ?? f.serie, nivelAcceso: this.niveles().some((n) => n.codigo === m.nivelAcceso) ? m.nivelAcceso : f.nivelAcceso,
      titulo: f.titulo || m.nombre + ' — ', descripcion: f.descripcion || (m.descripcion ?? '') } : {}) } : f));
  }

  protected obligatorios(m: ModeloExpediente): number {
    return m.requisitos.filter((r) => r.obligatorio).length;
  }

  protected modeloDe(id: string | undefined): ModeloExpediente | undefined {
    return id ? this.modelos().find((m) => m.id === id) : undefined;
  }

  protected nombreSerie(c: string | null): string {
    return c ? (this.series().find((s) => s.codigo === c)?.nombre ?? c) : '—';
  }

  protected campo<K extends keyof FormExpediente>(k: K, v: FormExpediente[K]): void {
    this.form.update((f) => (f ? { ...f, [k]: v } : f));
    // Al elegir la serie de un expediente nuevo, se propone el nivel de acceso que sugiere su tabla.
    if (k === 'serie' && !this.form()?.id) {
      const s = this.series().find((x) => x.codigo === v);
      if (s && this.niveles().some((n) => n.codigo === s.nivelAccesoSugerido)) this.form.update((f) => (f ? { ...f, nivelAcceso: s.nivelAccesoSugerido } : f));
    }
  }

  protected nombreFase = (f: FaseArchivo) => NOMBRE_FASE[f];
  protected claseFase = clasePastillaFase;

  protected abrirFormulario(f: FormExpediente): void {
    this.errores.set({});
    this.form.set(f);
    this.dlg()?.nativeElement.showModal();
  }

  protected async guardar(): Promise<string | null> {
    const f = this.form();
    if (!f) return null;
    const cuerpo = {
      titulo: f.titulo, descripcion: f.descripcion || null, serie: f.serie || null, nivelAcceso: f.nivelAcceso, unidadId: f.unidadId || null, responsableId: null,
      areaProductoraId: f.areaProductoraId || null, procesoProductorId: f.procesoProductorId || null, motivo: f.motivo?.trim() || null,
      modeloId: f.modeloId || null,
      // Vacío al editar quita el ente (el servidor lo entiende como Guid vacío); al abrir, simplemente no lleva.
      enteExternoId: f.enteExternoId || (f.id ? '00000000-0000-0000-0000-000000000000' : null),
    };
    try {
      let id = f.id;
      if (id) await firstValueFrom(this.http.put(`/api/expedientes/${id}`, cuerpo));
      else {
        const r = await firstValueFrom(this.http.post<{ id: string; codigo: string }>('/api/expedientes', cuerpo));
        id = r.id;
        this.avisos.ok(`Expediente ${r.codigo} abierto.`);
      }
      this.dlg()?.nativeElement.close();
      return id;
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
      return null;
    }
  }
}

const PLANTILLA_FORM = `
<dialog #dlg aria-labelledby="tit-exp">
  @if (form(); as f) {
    <form (ngSubmit)="enviar()" novalidate>
      <div class="dlg-cab"><div><h2 id="tit-exp">{{ f.id ? 'Editar expediente' : 'Abrir expediente' }}</h2>
        <p>El código se asigna automáticamente con el consecutivo parametrizado.</p></div>
        <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
      <div class="dlg-cuerpo">
        @if (!f.id && modelos().length) {
          <label class="campo"><span>Expediente modelo</span>
            <select name="modelo" [ngModel]="f.modeloId ?? ''" (ngModelChange)="elegirModelo($event)">
              <option value="">Sin modelo</option>
              @for (m of modelos(); track m.id) { <option [value]="m.id">{{ m.nombre }}</option> }
            </select>
            @if (modeloDe(f.modeloId); as m) { <small class="ayuda">Debe reunir {{ m.requisitos.length }} documentos ({{ obligatorios(m) }} obligatorios). Propone serie y nivel de acceso.</small> }
            @else { <small class="ayuda">Con un modelo, el expediente muestra la lista de documentos que le faltan.</small> }</label>
        }
        <label class="campo"><span>Título <em>*</em></span>
          <input name="titulo" maxlength="250" [ngModel]="f.titulo" (ngModelChange)="campo('titulo', $event)" [attr.aria-invalid]="!!errores()['titulo']" />
          @if (errores()['titulo']) { <small class="error-campo">{{ errores()['titulo'] }}</small> }</label>
        <div class="rejilla-campos">
          <label class="campo"><span>Serie documental</span>
            <app-selector name="serie" [opciones]="optSeriesAgr()" placeholder="Sin serie (no se le aplica retención)" [ngModel]="f.serie" (ngModelChange)="campo('serie', $event)" />
            @if (errores()['serie']) { <small class="error-campo">{{ errores()['serie'] }}</small> }</label>
          <label class="campo"><span>Nivel de acceso <em>*</em></span>
            <select name="nivel" [ngModel]="f.nivelAcceso" (ngModelChange)="campo('nivelAcceso', $event)">
              @for (n of niveles(); track n.codigo) { <option [value]="n.codigo">{{ n.nombre }}</option> }</select>
            @if (errores()['nivelAcceso']) { <small class="error-campo">{{ errores()['nivelAcceso'] }}</small> }</label>
          <label class="campo"><span>Unidad</span>
            <app-selector name="unidad" [opciones]="optUnidades()" placeholder="La mía" [ngModel]="f.unidadId" (ngModelChange)="campo('unidadId', $event)" /></label>
        </div>
        <label class="campo"><span>Organización externa (ente)</span>
          <app-selector name="ente" [opciones]="optEntes()" placeholder="Ninguna" [ngModel]="f.enteExternoId ?? ''" (ngModelChange)="campo('enteExternoId', $event)" />
          @if (errores()['enteExternoId']) { <small class="error-campo">{{ errores()['enteExternoId'] }}</small> }
          @else { <small class="ayuda">Municipalidad u otra organización dueña del asunto. La jefatura del área puede dar a sus personas permiso para verlo en el portal.</small> }</label>
        @if (f.id && (f.nivelAcceso !== f.nivelOriginal || f.unidadId !== f.unidadOriginal)) {
          <label class="campo"><span>Motivo de la reclasificación <em>*</em></span>
            <textarea name="motivo" rows="2" maxlength="500" [ngModel]="f.motivo" (ngModelChange)="campo('motivo', $event)" [attr.aria-invalid]="!!errores()['motivo']"></textarea>
            @if (errores()['motivo']) { <small class="error-campo">{{ errores()['motivo'] }}</small> }
            @else { <small class="ayuda">Cambiar el nivel de acceso o la unidad exige nivel Administrar y queda en la bitácora de seguridad.</small> }</label>
        }
        <app-productor [sugerir]="!f.id" [actuales]="f.actuales" [errores]="errores()"
          [area]="f.areaProductoraId" (areaChange)="campo('areaProductoraId', $event)"
          [proceso]="f.procesoProductorId" (procesoChange)="campo('procesoProductorId', $event)" />
        <label class="campo"><span>Descripción</span>
          <textarea name="descripcion" rows="3" maxlength="2000" [ngModel]="f.descripcion" (ngModelChange)="campo('descripcion', $event)"></textarea></label>
        @if (errores()['general']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] }}</div></div> }
      </div>
      <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
        <button class="btn" type="submit"><app-icono nombre="save" [tam]="16" />Guardar</button></div>
    </form>
  }
</dialog>`;

@Component({
  selector: 'app-expedientes',
  imports: [FormsModule, Icono, Paginador, Vacio, FechaPipe, Nivel, Productor, Explorador, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Consulta y análisis</div><h1>Expedientes</h1><p>Agrupan los documentos de un mismo trámite. Un expediente cerrado no admite documentos nuevos.</p></div>
      <div class="fila-btn">
        <button class="btn sec" type="button" (click)="exportar()"><app-icono nombre="file-down" [tam]="16" />Exportar inventario (Excel)</button>
        @if (sesion.tiene('expedientes.gestionar')) { <button class="btn" type="button" (click)="nuevo()"><app-icono nombre="plus" [tam]="16" />Abrir expediente</button> }
      </div>
    </div>
    <div class="barra-vista">
      <div class="pestanas" role="group" aria-label="Cómo ver los expedientes">
        <button type="button" [attr.aria-pressed]="vista() === 'lista'" (click)="cambiarVista('lista')"><app-icono nombre="list-ordered" [tam]="15" />Lista</button>
        <button type="button" [attr.aria-pressed]="vista() === 'grupos'" (click)="cambiarVista('grupos')"><app-icono nombre="folder-tree" [tam]="15" />Agrupada</button>
      </div>
      <span class="tenue pequeno">{{ datos()?.total ?? 0 }} expediente(s)@if (grupo(); as g) { en <b>{{ g.nombre }}</b> }</span>
    </div>
    <div class="explorar" [class.con-grupos]="vista() === 'grupos'">
      @if (vista() === 'grupos') {
        <section class="tarjeta explorador-tarjeta" aria-label="Grupos">
          <app-explorador url="/api/expedientes/grupos" [filtros]="parametrosBase()" [por]="por()" (porChange)="cambiarPor($event)" [seleccion]="grupo()" (seleccionChange)="elegirGrupo($event)" />
        </section>
      }
      <section class="tarjeta">
        <div class="barra-filtros">
          <label class="campo buscar"><span class="sr">Buscar</span><app-icono nombre="search" [tam]="16" />
            <input type="search" placeholder="Código, título o descripción" [ngModel]="texto()" (ngModelChange)="poner(texto, $event)" /></label>
          <button class="btn sec" type="button" (click)="panel.set(!panel())" [attr.aria-expanded]="panel()" aria-controls="panel-filtros-exp">
            <app-icono nombre="sliders-horizontal" [tam]="16" />Filtros@if (cuentaFiltros()) { <span class="contador">{{ cuentaFiltros() }}</span> }</button>
          <label class="campo orden"><span class="sr">Ordenar</span>
            <select [ngModel]="orden()" (ngModelChange)="poner(orden, $event)" aria-label="Ordenar">
              <option value="">Más recientes</option><option value="antiguos">Más antiguos</option><option value="codigo">Por código</option>
              <option value="titulo">Por título</option><option value="documentos">Con más documentos</option></select></label>
        </div>
        @if (panel()) {
          <div class="panel-filtros" id="panel-filtros-exp" role="region" aria-label="Filtros">
            <label class="campo"><span>Estado</span>
              <select [ngModel]="estado()" (ngModelChange)="poner(estado, $event)"><option value="">Todos</option><option value="Abierto">Abiertos</option><option value="Cerrado">Cerrados</option></select></label>
            <label class="campo"><span>Archivo</span>
              <select [ngModel]="fase()" (ngModelChange)="poner(fase, $event)"><option value="">Todos</option>
                <option value="Gestion">De gestión</option><option value="Central">Central</option><option value="Historico">Histórico</option><option value="Eliminado">Eliminados</option></select></label>
            <label class="campo"><span>Nivel de acceso</span>
              <select [ngModel]="nivel()" (ngModelChange)="poner(nivel, $event)"><option value="">Todos</option>
                @for (n of niveles(); track n.codigo) { <option [value]="n.codigo">{{ n.nombre }}</option> }</select></label>
            @if (vista() !== 'grupos' || por() !== 'serie') {
              <label class="campo"><span>Serie</span>
                <app-selector [etiqueta]="'Serie'" [opciones]="optSeries()" placeholder="Todas" [ngModel]="serie()" (ngModelChange)="poner(serie, $event)" /></label>
            }
            @if (productor.opciones(); as op) {
              @if (op.areas.length && (vista() !== 'grupos' || por() !== 'area')) {
                <label class="campo"><span>Área productora</span>
                  <app-selector [etiqueta]="'Área productora'" [opciones]="optAreasF()" placeholder="Todas" [ngModel]="area()" (ngModelChange)="poner(area, $event)" /></label> }
              @if (op.procesos.length && (vista() !== 'grupos' || por() !== 'proceso')) {
                <label class="campo"><span>Proceso productor</span>
                  <app-selector [etiqueta]="'Proceso'" [opciones]="optProcesosF()" placeholder="Todos" [ngModel]="proceso()" (ngModelChange)="poner(proceso, $event)" /></label> }
            }
            <label class="campo"><span>Abierto desde</span><input type="date" [ngModel]="desde()" (ngModelChange)="poner(desde, $event)" /></label>
            <label class="campo"><span>Abierto hasta</span><input type="date" [ngModel]="hasta()" (ngModelChange)="poner(hasta, $event)" /></label>
            <div class="casillas">
              <label class="interruptor"><input type="checkbox" [ngModel]="mios()" (ngModelChange)="poner(mios, $event)" /><span>Solo donde soy responsable</span></label>
              <label class="interruptor"><input type="checkbox" [ngModel]="bloqueo()" (ngModelChange)="poner(bloqueo, $event)" /><span>Con bloqueo legal</span></label>
              <label class="interruptor"><input type="checkbox" [ngModel]="fisico()" (ngModelChange)="poner(fisico, $event)" /><span>Con carpeta física</span></label>
              <label class="interruptor"><input type="checkbox" [ngModel]="esperaEvento()" (ngModelChange)="poner(esperaEvento, $event)" /><span>Esperan la fecha del evento de retención</span></label>
            </div>
          </div>
        }
        @if (chips().length) {
          <div class="chips" aria-label="Filtros activos">
            @for (c of chips(); track c.clave) {
              <span class="chip">{{ c.texto }}<button type="button" (click)="c.quitar()" [attr.aria-label]="'Quitar filtro ' + c.texto"><app-icono nombre="x" [tam]="12" /></button></span>
            }
            <button type="button" class="btn fantasma chico" (click)="limpiar()">Limpiar todo</button>
          </div>
        }
        <div class="tabla-envoltura" [class.cargando]="cargando()" [attr.aria-busy]="cargando()">
          <table class="tabla">
            <thead><tr><th>Expediente</th><th class="ocultar-movil">Serie</th><th>Nivel</th><th>Documentos</th><th>Estado</th><th class="ocultar-movil">Apertura</th></tr></thead>
            <tbody>
              @for (e of datos()?.elementos; track e.id) {
                <tr class="fila-click" (click)="abrir(e)">
                  <td><div class="doc"><b><button type="button" class="enlace-fila" (click)="abrir(e); $event.stopPropagation()">{{ e.titulo }}</button></b><small><span class="mono">{{ e.codigo }}</span>@if (e.areaProductora ?? e.unidad; as a) { · {{ a }} }@if (e.procesoProductor) { · {{ e.procesoProductor }} }@if (e.responsable) { · {{ e.responsable }} }</small></div></td>
                  <td class="ocultar-movil">{{ nombreSerie(e.serie) }}</td>
                  <td><app-nivel [codigo]="e.nivelAcceso" /></td>
                  <td>{{ e.documentos }}</td>
                  <td>@if (e.fase !== 'Gestion') { <span [class]="'pastilla ' + claseFase(e.fase)">{{ nombreFase(e.fase) }}</span> }
                    @else if (e.estado === 'Abierto') { <span class="pastilla ok">Abierto</span> } @else { <span class="pastilla"><app-icono nombre="lock" [tam]="12" />Cerrado</span> }
                    @if (e.bloqueoLegal) { <span class="pastilla error" title="Bloqueo legal"><app-icono nombre="gavel" [tam]="12" /></span> }</td>
                  <td class="ocultar-movil pequeno">{{ e.creadoEn | fecha: false }}</td>
                </tr>
              } @empty {
                <tr><td colspan="6">@if (!cargando()) { <app-vacio icono="folder-open" titulo="No hay expedientes con esos filtros" [texto]="chips().length || grupo() ? 'Pruebe quitando algún filtro.' : ''" /> }</td></tr>
              }
            </tbody>
          </table>
        </div>
        <app-paginador [pagina]="pagina()" (paginaChange)="pagina.set($event)" [total]="datos()?.total ?? 0" [tamano]="tamano()" />
      </section>
    </div>
    ${PLANTILLA_FORM}
  `,
})
export class Expedientes extends ConFormulario {
  protected readonly optSeries = computed(() => this.series().map(opcionDe.serie));
  protected readonly optAreasF = computed(() => (this.productor.opciones()?.areas ?? []).map(opcionDe.nodo));
  protected readonly optProcesosF = computed(() => (this.productor.opciones()?.procesos ?? []).map(opcionDe.nodo));
  private readonly router = inject(Router);
  private readonly ruta = inject(ActivatedRoute);
  private readonly config = inject(ConfiguracionService);
  protected readonly productor = inject(ProductorService);
  protected readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');
  private readonly q = this.ruta.snapshot.queryParamMap;
  // Filtros: se leen de la dirección y se escriben en ella (la vista se puede compartir y volver con «atrás»).
  protected readonly texto = signal(this.q.get('q') ?? '');
  protected readonly estado = signal(this.q.get('estado') ?? '');
  protected readonly serie = signal(this.q.get('serie') ?? '');
  protected readonly fase = signal(this.q.get('fase') ?? '');
  protected readonly nivel = signal(this.q.get('nivel') ?? '');
  protected readonly area = signal(this.q.get('area') ?? '');
  protected readonly proceso = signal(this.q.get('proceso') ?? '');
  protected readonly desde = signal(this.q.get('desde') ?? '');
  protected readonly hasta = signal(this.q.get('hasta') ?? '');
  protected readonly mios = signal(this.q.get('mios') === '1');
  protected readonly bloqueo = signal(this.q.get('bloqueo') === '1');
  protected readonly fisico = signal(this.q.get('fisico') === '1');
  protected readonly esperaEvento = signal(this.q.get('evento') === '1');
  protected readonly orden = signal(this.q.get('orden') ?? '');
  protected readonly vista = signal<'lista' | 'grupos'>(this.q.get('vista') === 'grupos' ? 'grupos' : 'lista');
  protected readonly por = signal<Agrupacion>((['area', 'proceso', 'serie'].includes(this.q.get('por') ?? '') ? this.q.get('por') : 'area') as Agrupacion);
  protected readonly grupo = signal<SeleccionGrupo | null>(this.q.get('grupo') || this.q.get('sin')
    ? { clave: this.q.get('grupo'), sin: this.q.get('sin') === '1', nombre: this.q.get('gnombre') ?? (this.q.get('sin') ? 'Sin asignar' : 'Grupo') } : null);
  protected readonly panel = signal(false);
  protected readonly pagina = signal(1);
  protected readonly tamano = computed(() => this.config.filasPorPagina());
  protected readonly datos = signal<Pagina<ExpedienteLista> | null>(null);
  protected readonly cargando = signal(false);
  private espera: ReturnType<typeof setTimeout> | undefined;

  /** Filtros de búsqueda (sin el grupo elegido ni la página): con ellos cuenta también el árbol de grupos. */
  protected readonly parametrosBase = computed(() => {
    let p = new HttpParams();
    const poner = (k: string, v: string | boolean) => { if (v) p = p.set(k, v === true ? 'true' : String(v)); };
    poner('texto', this.texto().trim()); poner('estado', this.estado()); poner('fase', this.fase()); poner('nivel', this.nivel());
    poner('desde', this.desde()); poner('hasta', this.hasta()); poner('mios', this.mios()); poner('bloqueo', this.bloqueo()); poner('fisico', this.fisico()); poner('esperaEvento', this.esperaEvento());
    const g = this.vista() === 'grupos' ? this.por() : null;
    if (g !== 'serie' && this.serie()) p = p.set('serie', this.serie()).set('subseries', 'true');
    if (g !== 'area') poner('area', this.area());
    if (g !== 'proceso') poner('proceso', this.proceso());
    return p;
  });

  protected readonly cuentaFiltros = computed(() => [this.estado(), this.fase(), this.nivel(), this.serie(), this.area(), this.proceso(), this.desde(), this.hasta(),
    this.mios(), this.bloqueo(), this.fisico(), this.esperaEvento()].filter(Boolean).length);

  protected readonly chips = computed(() => {
    const l: { clave: string; texto: string; quitar: () => void }[] = [];
    const chip = (clave: string, texto: string, s: { set(v: never): void }, vacio: unknown = '') => l.push({ clave, texto, quitar: () => this.poner(s as never, vacio as never) });
    const op = this.productor.opciones();
    if (this.estado()) chip('estado', this.estado() === 'Abierto' ? 'Abiertos' : 'Cerrados', this.estado);
    if (this.fase()) chip('fase', `Archivo ${this.nombreFase(this.fase() as FaseArchivo).toLowerCase()}`, this.fase);
    if (this.nivel()) chip('nivel', this.niveles().find((n) => n.codigo === this.nivel())?.nombre ?? this.nivel(), this.nivel);
    if (this.serie() && !(this.vista() === 'grupos' && this.por() === 'serie')) chip('serie', `Serie ${this.serie()}`, this.serie);
    if (this.area() && !(this.vista() === 'grupos' && this.por() === 'area')) chip('area', op?.areas.find((a) => a.id === this.area())?.codigo ?? this.q.get('nombre') ?? 'Área', this.area);
    if (this.proceso() && !(this.vista() === 'grupos' && this.por() === 'proceso')) chip('proceso', op?.procesos.find((a) => a.id === this.proceso())?.codigo ?? this.q.get('nombre') ?? 'Proceso', this.proceso);
    if (this.desde()) chip('desde', `Desde ${this.desde()}`, this.desde);
    if (this.hasta()) chip('hasta', `Hasta ${this.hasta()}`, this.hasta);
    if (this.mios()) chip('mios', 'Soy responsable', this.mios, false);
    if (this.bloqueo()) chip('bloqueo', 'Con bloqueo legal', this.bloqueo, false);
    if (this.fisico()) chip('fisico', 'Con carpeta física', this.fisico, false);
    if (this.esperaEvento()) chip('evento', 'Esperan el evento', this.esperaEvento, false);
    return l;
  });

  constructor() {
    super();
    void this.productor.cargar().catch(() => undefined);
    if (this.cuentaFiltros()) this.panel.set(!matchMedia('(max-width: 640px)').matches);
    effect(() => {
      const t = this.texto();
      [this.parametrosBase(), this.grupo(), this.orden(), this.pagina(), this.tamano()].forEach(() => undefined);
      clearTimeout(this.espera);
      this.espera = setTimeout(() => void this.cargar(), t ? 300 : 0);
      this.recordar();
    });
  }

  /** Cambia un filtro y vuelve a la primera página. */
  protected poner<T>(s: { set(v: T): void }, v: T): void {
    s.set(v);
    this.pagina.set(1);
  }

  protected limpiar(): void {
    for (const s of [this.estado, this.fase, this.nivel, this.serie, this.area, this.proceso, this.desde, this.hasta]) s.set('');
    for (const s of [this.mios, this.bloqueo, this.fisico, this.esperaEvento]) s.set(false);
    this.pagina.set(1);
  }

  protected cambiarVista(v: 'lista' | 'grupos'): void {
    this.vista.set(v);
    if (v === 'lista') this.grupo.set(null);
    this.pagina.set(1);
  }
  protected cambiarPor(a: Agrupacion): void {
    this.por.set(a);
    this.grupo.set(null);
    this.pagina.set(1);
  }
  protected elegirGrupo(g: SeleccionGrupo | null): void {
    this.grupo.set(g);
    this.pagina.set(1);
  }

  /** Lleva los filtros a la dirección (sin crear una entrada nueva en el historial por cada tecla). */
  private recordar(): void {
    const g = this.grupo();
    const qp: Record<string, string | null> = {
      q: this.texto().trim() || null, estado: this.estado() || null, serie: this.serie() || null, fase: this.fase() || null, nivel: this.nivel() || null,
      area: this.area() || null, proceso: this.proceso() || null, desde: this.desde() || null, hasta: this.hasta() || null,
      mios: this.mios() ? '1' : null, bloqueo: this.bloqueo() ? '1' : null, fisico: this.fisico() ? '1' : null, evento: this.esperaEvento() ? '1' : null, orden: this.orden() || null,
      vista: this.vista() === 'grupos' ? 'grupos' : null, por: this.vista() === 'grupos' ? this.por() : null,
      grupo: g?.clave ?? null, sin: g?.sin ? '1' : null, gnombre: g?.nombre ?? null, nombre: null,
    };
    void this.router.navigate([], { relativeTo: this.ruta, queryParams: qp, replaceUrl: true });
  }

  private parametrosLista(): HttpParams {
    let p = this.parametrosBase().set('pagina', this.pagina()).set('tamano', this.tamano());
    if (this.orden()) p = p.set('orden', this.orden());
    const g = this.grupo();
    if (this.vista() === 'grupos' && g) {
      if (g.sin) p = p.set('sin', this.por());
      else if (g.clave) p = this.por() === 'serie' ? p.set('serie', g.clave).set('subseries', 'true') : p.set(this.por(), g.clave);
    }
    return p;
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      this.datos.set(await firstValueFrom(this.http.get<Pagina<ExpedienteLista>>('/api/expedientes', { params: this.parametrosLista() })));
    } finally {
      this.cargando.set(false);
    }
  }

  protected nuevo(): void {
    this.abrirFormulario({ id: null, titulo: '', descripcion: '', serie: '', nivelAcceso: 'INT', unidadId: '', areaProductoraId: '', procesoProductorId: '', actuales: [] });
  }

  protected async exportar(): Promise<void> {
    const p = this.parametrosLista().delete('pagina').delete('tamano');
    try {
      await descargarProtegido(this.http, `/api/expedientes/exportar?${p.set('hoja', 'xlsx').toString()}`, 'inventario-expedientes.xlsx');
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected abrir(e: ExpedienteLista): void {
    void this.router.navigate(['/expedientes', e.id]);
  }

  protected async enviar(): Promise<void> {
    const id = await this.guardar();
    if (id) void this.router.navigate(['/expedientes', id]);
  }
}

@Component({
  selector: 'app-expediente',
  imports: [FormsModule, RouterLink, Icono, Vacio, FechaPipe, Nivel, Compartir, Productor, Declaratoria, Selector, ResumenExpedienteIa, SalasDatos],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (error()) {
      <section class="tarjeta vacio grande"><span class="ico-c error"><app-icono nombre="folder-open" [tam]="26" /></span>
        <h1>{{ error() }}</h1><a class="btn" routerLink="/expedientes">Ir a expedientes</a></section>
    } @else if (exp(); as e) {
      <div class="pagina-cab">
        <div>
          <a class="btn fantasma chico" routerLink="/expedientes" style="margin-left:-.6rem"><app-icono nombre="arrow-left" [tam]="14" />Expedientes</a>
          <div class="ceja">{{ e.nombreSerie ?? 'Sin serie' }} · <span class="mono">{{ e.codigo }}</span></div>
          <h1>{{ e.titulo }}</h1>
          <div class="fila-btn" style="margin-top:6px"><app-nivel [codigo]="e.nivelAcceso" />
            @if (e.estado === 'Abierto') { <span class="pastilla ok">Abierto</span> } @else { <span class="pastilla"><app-icono nombre="lock" [tam]="12" />Cerrado {{ e.cerradoEn | fecha: false }}</span> }
            @if (e.fase !== 'Gestion') { <span [class]="'pastilla ' + claseFase(e.fase)">{{ nombreFase(e.fase) }}</span> }
            @if (e.bloqueoLegal) { <span class="pastilla error"><app-icono nombre="gavel" [tam]="12" />Bloqueo legal</span> }
            <span class="pastilla" title="Su nivel de acceso a este expediente"><app-icono nombre="key-round" [tam]="12" />{{ nombreNivel(e.miNivel) }}</span></div>
        </div>
        <div class="fila-btn">
          @if (alcanza(e.miNivel, 'Editar')) {
            <button class="btn sec" type="button" (click)="compartir()?.abrir()"><app-icono nombre="users" [tam]="16" />Compartir</button> }
          @if (!e.porPrestamo && e.fase === 'Gestion' && e.nivelAcceso !== 'RES' && alcanza(e.miNivel, 'Editar')) {
            <a class="btn sec" routerLink="/accesos-municipales" [queryParams]="alcanza(e.miNivel, 'Administrar') ? { expediente: e.id, habilitar: 1 } : { expediente: e.id }"
              title="Personas de municipalidades que lo consultan desde el portal y los documentos que le suben"><app-icono nombre="landmark" [tam]="16" />Municipalidades</a> }
          @if (!e.porPrestamo && e.fase === 'Gestion' && alcanza(e.miNivel, 'Editar')) {
            @if (e.estado === 'Abierto' && sesion.tiene('documentos.crear')) {
              <a class="btn" routerLink="/captura" [queryParams]="{ expediente: e.id }"><app-icono nombre="file-plus-2" [tam]="16" />Agregar documento</a>
              <button class="btn sec" type="button" (click)="abrirIncorporar()" title="Traer documentos ya registrados: sueltos o de otros expedientes"><app-icono nombre="folder-input" [tam]="16" />Agregar existentes</button>
              <label class="btn sec" [class.deshabilitado]="capturando()" title="Archivo .eml o .msg de Outlook: el mensaje y cada adjunto quedan como documentos">
                <input type="file" class="sr" aria-label="Capturar correo (.eml o .msg)" accept=".eml,.msg,message/rfc822,application/vnd.ms-outlook" [disabled]="capturando()"
                  (change)="capturarCorreo(e.nivelAcceso, $any($event.target).files?.[0]); $any($event.target).value = ''" />
                <app-icono [nombre]="capturando() ? 'refresh-cw' : 'mail'" [tam]="16" [class.giro]="capturando()" />{{ capturando() ? 'Capturando…' : 'Capturar correo' }}</label> }
            @if (sesion.tiene('expedientes.gestionar')) {
              @if (e.estado === 'Abierto') {
                <button class="btn sec" type="button" (click)="editar(e)"><app-icono nombre="pen-line" [tam]="16" />Editar</button>
                <button class="btn sec" type="button" (click)="estado(true)"><app-icono nombre="lock" [tam]="16" />Cerrar</button>
              } @else { <button class="btn sec" type="button" (click)="estado(false)"><app-icono nombre="unlock" [tam]="16" />Reabrir</button> }
            }
          }
          @if (e.indiceDocumentoId) {
            <a class="btn sec" [routerLink]="['/documentos', e.indiceDocumentoId]"><app-icono nombre="list-ordered" [tam]="16" />Índice electrónico</a> }
          @if (sesion.tiene('expedientes.gestionar') && alcanza(e.miNivel, 'Editar') && e.fase !== 'Eliminado' && !e.porPrestamo) {
            <button class="btn sec" type="button" (click)="generarIndice()" [disabled]="generando()">
              <app-icono [nombre]="generando() ? 'refresh-cw' : 'stamp'" [tam]="16" [class.giro]="generando()" />{{ e.indiceDocumentoId ? 'Regenerar índice' : 'Generar índice' }}</button> }
          @if (sesion.tiene('expedientes.gestionar') && alcanza(e.miNivel, 'Descargar') && e.fase !== 'Eliminado' && e.documentos.length) {
            <button class="btn sec" type="button" (click)="copiaCertificada(e.codigo)" [disabled]="certificando()" title="Un solo PDF con la certificación, el índice cronológico con huellas y cada documento (CPCA art. 51)">
              <app-icono [nombre]="certificando() ? 'refresh-cw' : 'stamp'" [tam]="16" [class.giro]="certificando()" />Copia certificada</button>
            @if (tomos().length > 1) {
              <select class="entrada compacta" aria-label="Copia certificada de un tomo" [ngModel]="0" (ngModelChange)="$event && copiaCertificada(e.codigo, +$event)">
                <option [ngValue]="0">Por tomo…</option>
                @for (t of tomos(); track t.numero) { <option [ngValue]="t.numero">Tomo {{ t.numero }} · folios {{ t.folioDesde }}–{{ t.folioHasta }} ({{ t.documentos }} doc.)</option> }
              </select>
            }
          }
          @if (sesion.tiene('descripcion.gestionar') && e.fase !== 'Eliminado') {
            <a class="btn sec" [routerLink]="['/descripcion/expediente', e.id]"><app-icono nombre="book-open" [tam]="16" />Descripción ISAD(G)</a> }
          @if (sesion.tiene('preservacion.gestionar') && e.fase !== 'Eliminado' && e.documentos.length) {
            <button class="btn sec" type="button" (click)="paquete(e.codigo)" [disabled]="armando()" title="BagIt con METS y PREMIS">
              <app-icono [nombre]="armando() ? 'refresh-cw' : 'package-check'" [tam]="16" [class.giro]="armando()" />Paquete de preservación</button> }
          @if (sesion.tiene('prestamos.solicitar') && e.fase !== 'Eliminado') {
            <a class="btn sec" routerLink="/prestamos" [queryParams]="{ expediente: e.codigo }"><app-icono nombre="book-open" [tam]="16" />Pedir carpeta física</a> }
          @if (sesion.tiene('disposicion.gestionar') && e.fase !== 'Eliminado') {
            <button class="btn sec" type="button" (click)="declaratoria()?.abrir('expedientes', e.id, e.codigo, !!e.valoracion?.declaratoriaValor)">
              <app-icono nombre="landmark" [tam]="16" />{{ e.valoracion?.declaratoriaValor ? 'Levantar declaratoria' : 'Declaratoria' }}</button> }
          @if (sesion.tiene('expedientes.bloqueo_legal') && e.fase !== 'Eliminado') {
            <button class="btn sec" type="button" (click)="bloqueo(e)"><app-icono nombre="gavel" [tam]="16" />{{ e.bloqueoLegal ? 'Levantar bloqueo' : 'Bloqueo legal' }}</button> }
        </div>
      </div>
      @if (e.porPrestamo) {
        <div class="aviso-banda info" style="margin-bottom:1rem"><app-icono nombre="book-open" />
          <div><b>Consulta por préstamo.</b> Tiene acceso de solo lectura mientras su préstamo esté vigente; cada consulta queda en la bitácora.</div></div> }
      @if (e.bloqueoLegal) {
        <div class="aviso-banda error" style="margin-bottom:1rem"><app-icono nombre="gavel" />
          <div><b>Bloqueo legal activo.</b> {{ e.motivoBloqueo }} No se transferirá ni eliminará mientras dure.
            @for (c of congelamientos(); track c.id) { <br /><a [routerLink]="['/congelamientos']" [queryParams]="{ id: c.id }">Retenido por {{ c.codigo }} · {{ c.nombre }}</a> }</div></div> }
      @if (e.valoracion; as v) {
        @if (v.declaratoriaValor || v.serieDeclarada) {
          <div class="aviso-banda ok" style="margin-bottom:1rem"><app-icono nombre="landmark" /><div><b>Valor científico-cultural.</b>
            @if (v.declaratoriaValor) { Declaratoria {{ v.declaratoriaNumero }} del {{ v.declaratoriaFecha | fecha: false }}. } @else { Su serie está declarada ({{ v.serieDeclaratoria }}). }
            Se conserva de forma permanente y no se puede eliminar.</div></div> }
        @if (v.datosPersonales !== 'Ninguno') {
          <div class="aviso-banda aviso pequeno" style="margin-bottom:1rem"><app-icono nombre="shield-alert" /><div><b>{{ v.datosPersonales === 'Sensibles' ? 'Serie con datos sensibles.' : 'Serie con datos personales.' }}</b>
            Para entregar sus documentos a terceros, prepare versiones públicas con esos datos tachados.</div></div> }
      }
      @if (e.fase === 'Eliminado') {
        <div class="aviso-banda aviso" style="margin-bottom:1rem"><app-icono nombre="trash-2" />
          <div><b>Expediente eliminado por disposición documental.</b> Se conservan sus metadatos y la evidencia en la bitácora; el contenido de sus documentos ya no existe.</div></div> }
      <app-resumen-expediente [expedienteId]="e.id" [nivel]="e.nivelAcceso" />
      <div class="rejilla r-principal">
        @if (requisitos(); as rq) { @if (rq.total) {
          <section class="tarjeta">
            <div class="tarjeta-cab"><div><h2>Lista de requisitos</h2><small class="tenue">Modelo «{{ rq.modelo }}» · se cumple con un documento vigente del tipo indicado</small></div>
              @if (rq.faltanObligatorios) { <span class="pastilla aviso"><app-icono nombre="triangle-alert" [tam]="12" />Faltan {{ rq.faltanObligatorios }}</span> }
              @else { <span class="pastilla ok"><app-icono nombre="circle-check" [tam]="12" />Completo</span> }</div>
            <ul class="lista req-lista">
              @for (r of rq.requisitos; track $index) {
                <li [class.req-falta]="!r.cumple && r.obligatorio">
                  <app-icono [nombre]="r.cumple ? 'circle-check' : 'circle'" [tam]="16" />
                  <span><b>{{ r.nombre }}</b> @if (!r.obligatorio) { <small class="tenue">(opcional)</small> }<br />
                    <small class="tenue">{{ r.tipoNombre ?? r.tipoDocumental }}@if (r.documentos.length) { · {{ r.documentos.join(', ') }} }@else if (r.cantidad) { · {{ r.cantidad }} sin acceso para usted }</small></span>
                </li>
              }
            </ul>
          </section>
        } }
        <section class="tarjeta">
          <div class="tarjeta-cab"><h2>Documentos ({{ e.documentos.length }})</h2><p>En orden de folio. El índice electrónico se genera y sella al cerrar el expediente.</p></div>
          <ul class="lista">
            @for (d of e.documentos; track d.id) {
              <li class="con-boton"><a class="fila-boton" [routerLink]="['/documentos', d.id]">
                <span class="ico-c" [title]="d.folio ? 'Folio ' + d.folio : 'Sin folio'">@if (d.folio) { <b class="mono">{{ d.folio }}</b> } @else { <app-icono nombre="file-text" /> }</span>
                <span class="txt"><b>{{ d.titulo }} @if (d.estado !== 'Registrado') { <span class="pastilla error">{{ d.estado }}</span> }</b>
                  <small><span class="mono">{{ d.codigo }}</span> · {{ d.creadoEn | fecha }} · {{ d.versiones }} {{ d.versiones === 1 ? 'versión' : 'versiones' }}</small></span>
                <app-nivel [codigo]="d.nivelAcceso" />
              </a></li>
            } @empty { <li><app-vacio icono="file-text" titulo="Sin documentos visibles para usted" /></li> }
          </ul>
        </section>
        <section class="tarjeta">
          <div class="tarjeta-cab"><h2>Datos</h2></div>
          <dl class="dl">
            @if (e.descripcion) { <dt>Descripción</dt><dd>{{ e.descripcion }}</dd> }
            <dt>Área productora</dt><dd>{{ e.areaProductora ?? '—' }}</dd>
            @if (e.procesoProductor) { <dt>Proceso productor</dt><dd>{{ e.procesoProductor }}</dd> }
            <dt>Unidad</dt><dd>{{ e.unidad ?? '—' }}</dd>
            <dt>Responsable</dt><dd>{{ e.responsable ?? '—' }}</dd>
            <dt>Apertura</dt><dd>{{ e.creadoEn | fecha }}</dd>
            @if (e.transferidoEn) { <dt>Transferido</dt><dd>{{ e.transferidoEn | fecha }}</dd> }
          </dl>
          @if (e.retencion; as r) {
            <div class="tarjeta-cab" style="margin:1.2rem 0 .6rem"><h2>Retención</h2></div>
            <dl class="dl">
              <dt>Serie</dt><dd><a routerLink="/clasificacion">{{ e.nombreSerie }}</a> <span class="mono tenue">{{ e.serie }}</span></dd>
              <dt>Plazos</dt><dd>{{ r.plazoGestionAnios }} años en gestión + {{ r.plazoCentralAnios }} en central</dd>
              <dt>Disposición</dt><dd>{{ disposicion(r.disposicion) }}</dd>
              @if (r.evento) {
                <dt>Plazo desde</dt><dd>{{ r.evento }}:
                  @if (r.fechaEvento) { <b>{{ r.fechaEvento }}</b>@if (r.eventoNota) { <small class="tenue"> · {{ r.eventoNota }}</small> } }
                  @else { <span class="pastilla aviso">Sin registrar</span> }
                  @if (sesion.tiene('expedientes.gestionar') && alcanza(e.miNivel, 'Editar') && e.fase === 'Gestion') {
                    <button class="btn fantasma chico" type="button" (click)="abrirEvento(r.evento, r.fechaEvento ?? null)">{{ r.fechaEvento ? 'Corregir' : 'Registrar fecha' }}</button> }
                  @if (r.esperaEvento) { <br /><small class="tenue">El plazo no corre hasta que se registre la fecha del evento.</small> }</dd>
              }
              <dt>Vence gestión</dt><dd>{{ r.venceGestion ? (r.venceGestion | fecha: false) : r.evento ? 'Al registrar el evento' : 'Al cerrarse' }}</dd>
              <dt>Vence central</dt><dd>{{ r.venceCentral ? (r.venceCentral | fecha: false) : '—' }}</dd>
            </dl>
          } @else if (e.fase !== 'Eliminado') {
            <div class="aviso-banda aviso pequeno" style="margin-top:1rem"><app-icono nombre="hourglass" /><div>Sin serie documental: no se le puede aplicar la tabla de retención.</div></div>
          }
          <div class="tarjeta-cab fila-entre" style="margin:1.2rem 0 .6rem"><h2>Archivo físico</h2>
            @if (sesion.tiene('archivo_fisico.gestionar') && e.fase !== 'Eliminado') {
              <button class="btn sec chico" type="button" (click)="abrirUbicar()" [disabled]="!!e.prestadoA" [title]="e.prestadoA ? 'La carpeta está prestada' : ''">
                <app-icono nombre="map-pin" [tam]="14" />{{ e.ubicacion ? 'Reubicar' : 'Ubicar carpeta' }}</button> }</div>
          @if (e.tieneFisico || e.ubicacion) {
            <dl class="dl">
              <dt>Ubicación</dt><dd>{{ e.ubicacion ?? 'Sin ubicación asignada' }}</dd>
              @if (e.prestadoA) { <dt>Prestada a</dt><dd><span class="pastilla aviso"><app-icono nombre="book-open" [tam]="12" />{{ e.prestadoA }}</span></dd> }
            </dl>
            <button class="btn fantasma chico" type="button" (click)="verMovimientos()" style="margin-top:.4rem">
              <app-icono [nombre]="movimientos() ? 'chevron-down' : 'chevron-right'" [tam]="14" />Movimientos</button>
            @if (movimientos(); as ms) {
              <ol class="linea-tiempo">
                @for (m of ms; track m.id) {
                  <li><b>{{ m.desde ?? 'Ingreso' }} → {{ m.hacia ?? 'Fuera del archivo' }}</b>
                    <small>{{ m.motivo }}@if (m.acta) { · acta {{ m.acta }} }@if (m.folios) { · {{ m.folios }} folios }</small>
                    <small>{{ m.usuario ?? 'sistema' }} · {{ m.creadoEn | fecha }}</small></li>
                } @empty { <li class="tenue pequeno">Sin movimientos.</li> }
              </ol>
            }
          } @else { <p class="tenue pequeno">Sin carpeta en papel registrada.</p> }
        </section>
      </div>
      @if (!e.porPrestamo && alcanza(e.miNivel, 'Editar')) { <app-salas-datos tipo="expedientes" [entidadId]="e.id" [puedeCrear]="alcanza(e.miNivel, 'Administrar')" /> }
      ${PLANTILLA_FORM}
      <app-compartir tipo="expedientes" [id]="e.id" [codigo]="e.codigo" (cambiado)="cargar()" />
      <app-declaratoria (cambiada)="cargar()" />
      <dialog #dlgEvento aria-labelledby="tit-evento">
        <div class="dlg-cab"><div><h2 id="tit-evento">{{ evento()?.nombre }}</h2><p>Desde esta fecha corre el plazo de gestión de la tabla de retención.</p></div>
          <button class="cerrar" type="button" (click)="dlgEvento.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo pila">
          <label class="campo"><span>Fecha del evento</span><input type="date" [max]="hoy" [ngModel]="evento()?.fecha" (ngModelChange)="evento.set({ nombre: evento()!.nombre, fecha: $event, nota: evento()!.nota, corrige: evento()!.corrige })" /></label>
          <label class="campo"><span>Nota{{ evento()?.corrige ? ' (motivo de la corrección, obligatoria)' : '' }}</span>
            <input maxlength="500" [ngModel]="evento()?.nota" (ngModelChange)="evento.set({ nombre: evento()!.nombre, fecha: evento()!.fecha, nota: $event, corrige: evento()!.corrige })" placeholder="Por ejemplo, oficio o resolución que lo acredita" /></label>
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlgEvento.close()">Cancelar</button>
          <button class="btn" type="button" (click)="guardarEvento()" [disabled]="!evento()?.fecha || (evento()?.corrige && !evento()?.nota?.trim())">Guardar</button></div>
      </dialog>
      <dialog #dlgIncorporar aria-labelledby="tit-incorporar" class="ancho">
        <form (ngSubmit)="incorporar(e)" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-incorporar">Agregar documentos existentes a {{ e.codigo }}</h2>
            <p>Cada documento recibe un folio nuevo al final de este expediente; si estaba en otro, sale de él y queda en la bitácora.</p></div>
            <button class="cerrar" type="button" (click)="dlgIncorporar.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            <div class="seg" role="group" aria-label="Qué documentos buscar">
              <button type="button" [attr.aria-pressed]="soloSueltos()" (click)="soloSueltos.set(true)">Solo sueltos</button>
              <button type="button" [attr.aria-pressed]="!soloSueltos()" (click)="soloSueltos.set(false)">También de otros expedientes</button>
            </div>
            <label class="campo"><span>Documentos <em>*</em></span>
              <app-selector name="docs" multiple [fuente]="soloSueltos() ? docsSueltos : docsOtros" placeholder="Busque por código, título, asunto o remitente; elija uno o varios"
                [ngModel]="incorporarIds()" (ngModelChange)="incorporarIds.set($event)" vacio="No hay documentos que pueda agregar." /></label>
            <label class="campo"><span>Motivo <em>*</em></span>
              <textarea name="motivoInc" rows="2" maxlength="500" [ngModel]="motivoInc()" (ngModelChange)="motivoInc.set($event)" placeholder="Por qué estos documentos pertenecen a este expediente"></textarea>
              <small class="ayuda">Al menos 10 caracteres. Se registra en cada documento.</small></label>
            @if (erroresInc().length) {
              <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>@for (x of erroresInc(); track $index) { <div>{{ x }}</div> }</div></div> }
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlgIncorporar.close()">Cancelar</button>
            <button class="btn" type="submit" [disabled]="!incorporarIds().length || motivoInc().trim().length < 10 || incorporando()">
              <app-icono nombre="folder-input" [tam]="16" />{{ incorporando() ? 'Agregando…' : 'Agregar ' + (incorporarIds().length || '') }}</button></div>
        </form>
      </dialog>
      <dialog #dlgUbicar aria-labelledby="tit-ubicar">
        <form (ngSubmit)="ubicar()" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-ubicar">{{ e.ubicacion ? 'Reubicar' : 'Ubicar' }} la carpeta de {{ e.codigo }}</h2><p>Cada cambio queda como movimiento, con su motivo.</p></div>
            <button class="cerrar" type="button" (click)="dlgUbicar.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            @if (e.ubicacion) { <p class="pequeno">Ubicación actual: <b>{{ e.ubicacion }}</b></p> }
            <label class="campo"><span>Nueva ubicación</span>
              <app-selector name="ub" [opciones]="optUbicaciones()" placeholder="Sin ubicación (sacarla del archivo)"
                [ngModel]="ubDestino()" (ngModelChange)="ubDestino.set($event)" /><small class="ayuda">Las ubicaciones llenas se ven pero no se pueden elegir.</small></label>
            <div class="fila-form">
              <label class="campo"><span>Folios en papel</span><input type="number" name="folios" min="0" [ngModel]="ubFolios()" (ngModelChange)="ubFolios.set($event)" /></label>
            </div>
            <label class="campo"><span>Motivo <em>*</em></span>
              <textarea name="ubMotivo" rows="2" maxlength="500" [ngModel]="ubMotivo()" (ngModelChange)="ubMotivo.set($event)"></textarea>
              <small class="ayuda">Ingreso, reubicación, transferencia… (mínimo 5 caracteres).</small></label>
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlgUbicar.close()">Cancelar</button>
            <button class="btn" type="submit" [disabled]="ubMotivo().trim().length < 5"><app-icono nombre="map-pin" [tam]="16" />Guardar</button></div>
        </form>
      </dialog>
    }
  `,
})
export class Expediente extends ConFormulario {
  readonly id = input.required<string>();
  protected readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');
  protected readonly exp = signal<ExpedienteDetalle | null>(null);
  /** Congelamientos legales vigentes que retienen este expediente. */
  protected readonly congelamientos = signal<CongelamientoResumen[]>([]);
  private readonly retenciones = inject(CongelamientosService);
  private readonly cargarCongelamientos = effect(() => {
    const e = this.exp();
    if (!e?.bloqueoLegal) { this.congelamientos.set([]); return; }
    void this.retenciones.de('Expediente', e.id).then((l) => this.congelamientos.set(l));
  });
  protected readonly compartir = viewChild(Compartir);
  protected readonly declaratoria = viewChild(Declaratoria);
  protected readonly alcanza = alcanza;
  protected readonly nombreNivel = (n: string) => NOMBRE_NIVEL[n as keyof typeof NOMBRE_NIVEL];
  protected readonly error = signal('');
  protected readonly generando = signal(false);
  protected readonly movimientos = signal<MovimientoFisico[] | null>(null);
  protected readonly ubicaciones = signal<UbicacionFisica[]>([]);
  protected readonly optUbicaciones = computed(() => this.ubicaciones().map((u) => ({ id: u.id, codigo: u.codigo, etiqueta: u.ruta, icono: 'map-pin',
    detalle: u.capacidad !== null ? `${u.expedientes} de ${u.capacidad} carpetas` : `${u.expedientes} carpetas`,
    deshabilitada: u.capacidad !== null && u.expedientes >= u.capacidad, motivo: 'Llena: no tiene espacio.' })));
  protected readonly ubDestino = signal('');
  protected readonly ubMotivo = signal('');
  protected readonly ubFolios = signal<number | null>(null);
  private readonly dlgUbicar = viewChild<ElementRef<HTMLDialogElement>>('dlgUbicar');
  private readonly dlgIncorporar = viewChild<ElementRef<HTMLDialogElement>>('dlgIncorporar');
  protected readonly soloSueltos = signal(true);
  protected readonly incorporarIds = signal<string[]>([]);
  protected readonly motivoInc = signal('');
  protected readonly incorporando = signal(false);
  protected readonly erroresInc = signal<string[]>([]);
  protected readonly docsSueltos = inject(FuentesService).documentos({ sueltos: true, acceso: 'Administrar' });
  /** Cualquier documento visible que no esté ya en este expediente. */
  protected readonly docsOtros = inject(FuentesService).documentos({ excluirExpediente: () => this.exp()?.id ?? '', acceso: 'Administrar' });

  protected abrirIncorporar(): void {
    this.incorporarIds.set([]);
    this.motivoInc.set('');
    this.erroresInc.set([]);
    this.dlgIncorporar()?.nativeElement.showModal();
  }

  /** Mueve los documentos elegidos a este expediente, uno por uno (cada uno con su folio y su registro en la bitácora). */
  protected async incorporar(e: ExpedienteDetalle): Promise<void> {
    this.incorporando.set(true);
    this.erroresInc.set([]);
    const ids = this.incorporarIds();
    const fallidos: string[] = [];
    const errores: string[] = [];
    for (const id of ids) {
      try {
        await firstValueFrom(this.http.post(`/api/documentos/${id}/mover`, { expedienteId: e.id, motivo: this.motivoInc().trim() }));
      } catch (x) {
        fallidos.push(id);
        errores.push(mensajeError(x));
      }
    }
    this.incorporando.set(false);
    const hechos = ids.length - fallidos.length;
    if (hechos) this.avisos.ok(hechos === 1 ? 'Documento agregado al expediente.' : `${hechos} documentos agregados al expediente.`);
    this.incorporarIds.set(fallidos);
    this.erroresInc.set(errores);
    if (!fallidos.length) this.dlgIncorporar()?.nativeElement.close();
    await this.cargar();
  }

  ngOnInit(): void {
    void this.cargar();
  }

  protected async generarIndice(): Promise<void> {
    this.generando.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/expedientes/${this.id()}/indice`, {}));
      this.avisos.ok('Índice electrónico generado y sellado.');
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e, 'No se pudo generar el índice.'));
    } finally {
      this.generando.set(false);
    }
  }

  protected readonly armando = signal(false);

  protected readonly capturando = signal(false);

  /** Captura un correo (.eml o .msg) en el expediente: el mensaje y cada adjunto como documentos foliados. */
  protected async capturarCorreo(nivel: string, archivo: File | undefined, repetir = false): Promise<void> {
    if (!archivo) return;
    this.capturando.set(true);
    const f = new FormData();
    f.append('archivo', archivo, archivo.name);
    f.append('datos', JSON.stringify({ expedienteId: this.id(), nivelAcceso: nivel, adjuntos: true, repetir }));
    try {
      const r = await firstValueFrom(this.http.post<{ mensaje: { codigo: string }; adjuntos: unknown[]; omitidos: string[] }>('/api/correo/captura', f));
      this.avisos.ok(`Correo capturado como ${r.mensaje.codigo} con ${r.adjuntos.length} adjunto(s).` + (r.omitidos.length ? ` Omitidos: ${r.omitidos.join('; ')}.` : ''));
      await this.cargar();
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 409 && !repetir && await preguntar(`${mensajeError(e)} ¿Capturarlo de nuevo de todas formas?`)) {
        this.capturando.set(false);
        return this.capturarCorreo(nivel, archivo, true);
      }
      this.avisos.error(mensajeError(e));
    } finally {
      this.capturando.set(false);
    }
  }

  protected readonly certificando = signal(false);

  /** Copia certificada para la vía judicial: certificación, índice cronológico con huellas y los documentos en un solo PDF. */
  protected readonly tomos = signal<{ numero: number; folioDesde: number; folioHasta: number; documentos: number }[]>([]);

  protected async copiaCertificada(codigo: string, tomo?: number): Promise<void> {
    this.certificando.set(true);
    try {
      await descargarProtegido(this.http, `/api/expedientes/${this.id()}/copia-certificada${tomo ? `?tomo=${tomo}` : ''}`,
        tomo ? `copia-certificada-${codigo}-tomo-${tomo}.pdf` : `copia-certificada-${codigo}.pdf`);
    } catch (e) {
      this.avisos.error(mensajeError(e, 'No se pudo generar la copia certificada.'));
    } finally {
      this.certificando.set(false);
    }
  }

  /** Paquete de preservación (BagIt con METS y PREMIS) del expediente. */
  protected async paquete(codigo: string): Promise<void> {
    this.armando.set(true);
    try {
      await descargarProtegido(this.http, `/api/preservacion/expedientes/${this.id()}/paquete`, `AIP-${codigo}.zip`);
    } catch (e) {
      this.avisos.error(mensajeError(e, 'No se pudo armar el paquete.'));
    } finally {
      this.armando.set(false);
    }
  }

  /** Fecha del evento que inicia el plazo de retención (fin de la relación laboral, vencimiento del contrato…). */
  protected readonly dlgEvento = viewChild<ElementRef<HTMLDialogElement>>('dlgEvento');
  protected readonly evento = signal<{ nombre: string; fecha: string; nota: string; corrige: boolean } | null>(null);
  protected readonly hoy = hoyLocal();
  protected abrirEvento(nombre: string, actual: string | null): void {
    this.evento.set({ nombre, fecha: actual ?? '', nota: '', corrige: !!actual });
    this.dlgEvento()?.nativeElement.showModal();
  }
  protected async guardarEvento(): Promise<void> {
    const ev = this.evento();
    if (!ev) return;
    try {
      await firstValueFrom(this.http.post(`/api/expedientes/${this.id()}/evento`, { fecha: ev.fecha || null, nota: ev.nota.trim() || null }));
      this.dlgEvento()?.nativeElement.close();
      this.avisos.ok('Fecha del evento registrada: el plazo de retención ya corre.');
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async verMovimientos(): Promise<void> {
    if (this.movimientos()) { this.movimientos.set(null); return; }
    try {
      this.movimientos.set(await firstValueFrom(this.http.get<MovimientoFisico[]>(`/api/expedientes/${this.id()}/movimientos`)));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected abrirUbicar(): void {
    this.ubDestino.set('');
    this.ubMotivo.set('');
    this.ubFolios.set(null);
    this.dlgUbicar()?.nativeElement.showModal();
    void firstValueFrom(this.http.get<UbicacionFisica[]>('/api/ubicaciones')).then((l) => this.ubicaciones.set(l.filter((u) => u.activa)));
  }

  protected async ubicar(): Promise<void> {
    try {
      await firstValueFrom(this.http.post(`/api/expedientes/${this.id()}/ubicacion`,
        { ubicacionId: this.ubDestino() || null, motivo: this.ubMotivo().trim(), folios: this.ubFolios() ?? null }));
      this.dlgUbicar()?.nativeElement.close();
      this.avisos.ok('Ubicación registrada.');
      this.movimientos.set(null);
      await this.cargar();
    } catch (err) {
      const c = erroresCampo(err);
      this.avisos.error(c['ubicacionId'] ?? c['motivo'] ?? mensajeError(err));
    }
  }

  protected readonly requisitos = signal<Requisitos | null>(null);

  async cargar(): Promise<void> {
    try {
      this.exp.set(await firstValueFrom(this.http.get<ExpedienteDetalle>(`/api/expedientes/${this.id()}`)));
      this.requisitos.set(await firstValueFrom(this.http.get<Requisitos>(`/api/expedientes/${this.id()}/requisitos`)).catch(() => null));
      this.tomos.set((await firstValueFrom(this.http.get<{ tomos: { numero: number; folioDesde: number; folioHasta: number; documentos: number }[] }>(`/api/expedientes/${this.id()}/tomos`))
        .catch(() => ({ tomos: [] }))).tomos);
    } catch (e) {
      this.error.set(mensajeError(e, 'No se pudo cargar el expediente.'));
    }
  }

  protected editar(e: ExpedienteDetalle): void {
    const actuales: OpcionProductor[] = [];
    if (e.areaProductoraId) actuales.push({ id: e.areaProductoraId, codigo: '', ruta: e.areaProductora ?? '' });
    if (e.procesoProductorId) actuales.push({ id: e.procesoProductorId, codigo: '', ruta: e.procesoProductor ?? '' });
    this.abrirFormulario({
      id: e.id, titulo: e.titulo, descripcion: e.descripcion ?? '', serie: e.serie ?? '', nivelAcceso: e.nivelAcceso, unidadId: e.unidadId ?? '',
      areaProductoraId: e.areaProductoraId ?? '', procesoProductorId: e.procesoProductorId ?? '', actuales,
      nivelOriginal: e.nivelAcceso, unidadOriginal: e.unidadId ?? '', motivo: '', enteExternoId: e.enteExternoId ?? '',
    });
  }

  protected async enviar(): Promise<void> {
    if (await this.guardar()) {
      this.avisos.ok('Expediente actualizado.');
      await this.cargar();
    }
  }

  protected disposicion = (d: keyof typeof NOMBRE_DISPOSICION) => NOMBRE_DISPOSICION[d];

  protected async bloqueo(e: ExpedienteDetalle): Promise<void> {
    const motivo = prompt(e.bloqueoLegal ? 'Motivo para levantar el bloqueo legal (mínimo 10 caracteres):' : 'Motivo del bloqueo legal (orden judicial, auditoría…; mínimo 10 caracteres):');
    if (motivo === null) return;
    try {
      await firstValueFrom(this.http.post(`/api/expedientes/${e.id}/bloqueo`, { activo: !e.bloqueoLegal, motivo }));
      this.avisos.ok(e.bloqueoLegal ? 'Bloqueo legal levantado.' : 'Bloqueo legal activado.');
      await this.cargar();
    } catch (err) {
      const c = erroresCampo(err);
      this.avisos.error(c['motivo'] ?? mensajeError(err));
    }
  }

  protected async estado(cerrar: boolean): Promise<void> {
    if (cerrar && !await preguntar('¿Cerrar el expediente? Se genera y sella su índice electrónico, y sus datos quedan fijos hasta reabrirlo.')) return;
    let motivo: string | null = null;
    if (!cerrar) {
      motivo = await pedirTexto('¿Por qué se reabre el expediente? El motivo queda en la bitácora y al volver a cerrarlo se genera un índice nuevo (el anterior se conserva).',
        { etiqueta: 'Motivo de la reapertura', minimo: 10, maximo: 1000 });
      if (motivo === null) return;
    }
    try {
      await firstValueFrom(this.http.post(`/api/expedientes/${this.id()}/${cerrar ? 'cerrar' : 'reabrir'}`, cerrar ? {} : { motivo }));
      this.avisos.ok(cerrar ? 'Expediente cerrado.' : 'Expediente reabierto.');
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }
}
