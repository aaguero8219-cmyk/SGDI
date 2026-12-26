import { HttpClient, HttpParams } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ConfiguracionService } from '@core/configuracion.service';
import { CatalogosService, DocumentoLista } from '@core/documentos';
import { ElementoCatalogo, Pagina } from '@core/modelos';
import { SesionService } from '@core/sesion.service';
import { ResultadoBusqueda, partesResaltadas } from '@core/produccion';
import { FechaPipe, Paginador, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';
import { AgenteFirma } from '@shared/agente-firma';
import { EstadoSesionFirma, SesionFirmaCreada } from '@core/firma-digital';
import { NotificacionesService } from '@core/notificaciones.service';
import { mensajeError } from '@core/interceptor';
import { ProductorService } from '@core/estructura';
import { IaService } from '@core/ia.service';
import { OpcionSerie, SeriesService } from '@core/archivo';
import { Agrupacion, Explorador, SeleccionGrupo } from '@shared/explorador';
import { Selector } from '@shared/selector';
import { opcionDe } from '@core/fuentes';

import { preguntar } from '@shared/pregunta';
import { CampoTipoDocumental, MetadatosService, valorLegible } from '@core/metadatos';
interface BusquedaGuardada { id: string; nombre: string; filtros: string; alerta: boolean; }

@Component({
  selector: 'app-documentos',
  imports: [FormsModule, RouterLink, Icono, Paginador, Vacio, FechaPipe, Nivel, AgenteFirma, Explorador, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Consulta y análisis</div><h1>Documentos</h1>
        <p>Solo aparecen los documentos que su nivel de acceso y su unidad le permiten ver. Cada consulta de una ficha queda en la bitácora.</p></div>
      <div class="fila-btn"><a class="btn sec" routerLink="/buscar/campos"><app-icono nombre="list-checks" [tam]="16" />Buscar por datos del tipo</a>
        @if (sesion.tiene('documentos.crear')) { <a class="btn" routerLink="/captura"><app-icono nombre="file-plus-2" [tam]="16" />Registrar documento</a> }</div>
    </div>
    @if (seleccion().length) {
      <div class="barra-accion" role="region" aria-label="Firma por lote">
        <span><b>{{ seleccion().length }}</b> {{ seleccion().length === 1 ? 'documento seleccionado' : 'documentos seleccionados' }} (máximo 50)</span>
        <div class="fila-btn">
          <button class="btn chico" type="button" (click)="firmarLote()" [disabled]="seleccion().length > 50"><app-icono nombre="shield-check" [tam]="14" />Firmar con firma digital</button>
          <button class="btn fantasma chico" type="button" (click)="seleccion.set([])">Quitar selección</button>
        </div>
      </div>
    }
    <div class="barra-vista">
      <div class="pestanas" role="group" aria-label="Dónde buscar">
        <button type="button" [attr.aria-pressed]="modo() === 'datos'" (click)="filtrar(() => modo.set('datos'))"><app-icono nombre="tags" [tam]="14" />Datos del documento</button>
        <button type="button" [attr.aria-pressed]="modo() === 'contenido'" (click)="buscarEnContenido()"><app-icono nombre="file-text" [tam]="14" />Dentro del archivo</button>
      </div>
      <a class="btn fantasma chico" routerLink="/busqueda-inteligente" title="Pregunte en lenguaje natural; busca en documentos y expedientes con IA"><app-icono nombre="sparkles" [tam]="14" />Búsqueda inteligente</a>
      @if (modo() === 'contenido' && ia.estado()?.busquedaSemantica) {
        <label class="interruptor" title="Busca documentos parecidos aunque no usen las mismas palabras (Azure OpenAI; solo públicos y de uso interno)">
          <input type="checkbox" [ngModel]="semantica()" (ngModelChange)="usarSemantica($event)" /><span>Por significado (IA)</span></label>
      }
      <div class="pestanas" role="group" aria-label="Cómo ver los documentos">
        <button type="button" [attr.aria-pressed]="vista() === 'lista'" (click)="cambiarVista('lista')"><app-icono nombre="list-ordered" [tam]="15" />Lista</button>
        <button type="button" [attr.aria-pressed]="vista() === 'grupos'" (click)="cambiarVista('grupos')"><app-icono nombre="folder-tree" [tam]="15" />Agrupada</button>
      </div>
    </div>
    <div class="explorar" [class.con-grupos]="vista() === 'grupos'">
    @if (vista() === 'grupos') {
      <section class="tarjeta explorador-tarjeta" aria-label="Grupos">
        <app-explorador [url]="modo() === 'contenido' ? '/api/busqueda/grupos' : '/api/documentos/grupos'" [filtros]="parametrosBase()" [por]="por()" (porChange)="cambiarPor($event)" [seleccion]="grupo()" (seleccionChange)="elegirGrupo($event)" />
      </section>
    }
    <section class="tarjeta">
      <div class="barra-filtros">
        <label class="campo buscar"><span class="sr">Buscar</span><app-icono nombre="search" [tam]="16" />
          <input type="search" [placeholder]="modo() === 'contenido' ? 'Palabras o «frase exacta» dentro de PDF, Word, Excel, texto o imágenes' : 'Título, código, asunto, remitente o palabra clave'"
            [ngModel]="texto()" (ngModelChange)="filtrar(() => texto.set($event))" /></label>
        <button class="btn sec" type="button" (click)="panel.set(!panel())" [attr.aria-expanded]="panel()" aria-controls="panel-filtros-doc">
          <app-icono nombre="sliders-horizontal" [tam]="16" />Filtros@if (cuentaFiltros()) { <span class="contador">{{ cuentaFiltros() }}</span> }</button>
        @if (modo() === 'datos') {
          <label class="campo orden"><span class="sr">Ordenar</span>
            <select [ngModel]="orden()" (ngModelChange)="filtrar(() => orden.set($event))" aria-label="Ordenar">
              <option value="">Registrados recientemente</option><option value="antiguos">Registrados primero</option><option value="fecha">Por fecha del documento</option>
              <option value="codigo">Por código</option><option value="titulo">Por título</option></select></label>
        }
        @if (vista() === 'grupos') { <span class="tenue pequeno" style="align-self:center">{{ (modo() === 'contenido' ? resultados()?.total : datos()?.total) ?? 0 }} documento(s)@if (grupo(); as g) { en <b>{{ g.nombre }}</b> }</span> }
      </div>
      @if (panel()) {
        <div class="panel-filtros" id="panel-filtros-doc" role="region" aria-label="Filtros">
            <label class="campo"><span>Tipo</span>
              <select [ngModel]="tipo()" (ngModelChange)="filtrar(() => tipo.set($event))"><option value="">Todos</option>
                @for (t of tipos(); track t.codigo) { <option [value]="t.codigo">{{ t.nombre }}</option> }</select></label>
            @if (tipo() && camposTipo().length) {
              <label class="campo"><span>Dato de {{ nombreTipo(tipo()) }}</span>
                <select [ngModel]="dato()" (ngModelChange)="elegirDato($event)"><option value="">Ninguno</option>
                  @for (c of camposTipo(); track c.clave) { <option [value]="c.clave">{{ c.etiqueta }}</option> }</select></label>
              @if (campoDato(); as cd) {
                @switch (cd.tipo) {
                  @case ('Numero') {
                    <label class="campo"><span>{{ cd.etiqueta }} desde</span><input type="number" [ngModel]="datoDesde()" (ngModelChange)="filtrar(() => datoDesde.set(($event ?? '') + ''))" /></label>
                    <label class="campo"><span>{{ cd.etiqueta }} hasta</span><input type="number" [ngModel]="datoHasta()" (ngModelChange)="filtrar(() => datoHasta.set(($event ?? '') + ''))" /></label>
                  }
                  @case ('Fecha') {
                    <label class="campo"><span>{{ cd.etiqueta }} desde</span><input type="date" [ngModel]="datoDesde()" (ngModelChange)="filtrar(() => datoDesde.set($event))" /></label>
                    <label class="campo"><span>{{ cd.etiqueta }} hasta</span><input type="date" [ngModel]="datoHasta()" (ngModelChange)="filtrar(() => datoHasta.set($event))" /></label>
                  }
                  @case ('Texto') {
                    <label class="campo"><span>{{ cd.etiqueta }} contiene</span><input [ngModel]="datoValor()" (ngModelChange)="filtrar(() => datoValor.set($event))" /></label>
                  }
                  @default {
                    <label class="campo"><span>{{ cd.etiqueta }}</span>
                      <select [ngModel]="datoValor()" (ngModelChange)="filtrar(() => datoValor.set($event))"><option value="">Cualquiera</option>
                        @for (o of opcionesDato(cd); track o.valor) { <option [value]="o.valor">{{ o.texto }}</option> }</select></label>
                  }
                }
              }
            }
            <label class="campo"><span>Nivel</span>
              <select [ngModel]="nivel()" (ngModelChange)="filtrar(() => nivel.set($event))"><option value="">Todos</option>
                @for (n of niveles(); track n.codigo) { <option [value]="n.codigo">{{ n.nombre }}</option> }</select></label>
            <label class="campo"><span>Estado</span>
              <select [ngModel]="estado()" (ngModelChange)="filtrar(() => estado.set($event))"><option value="">Todos</option><option value="Registrado">Registrados</option><option value="Anulado">Anulados</option><option value="Eliminado">Eliminados</option></select></label>
            <label class="campo"><span>Archivo</span>
              <select [ngModel]="fase()" (ngModelChange)="filtrar(() => fase.set($event))"><option value="">Todos</option>
                <option value="Gestion">De gestión</option><option value="Central">Central</option><option value="Historico">Histórico</option></select></label>
            <label class="campo"><span>Ubicación</span>
              <select [ngModel]="sueltos()" (ngModelChange)="filtrar(() => sueltos.set($event))"><option value="">Todos</option><option value="true">Sueltos</option><option value="false">En expedientes</option></select></label>
            <label class="campo"><span>Datos obligatorios</span>
              <select [ngModel]="incompletos()" (ngModelChange)="filtrar(() => incompletos.set($event))"><option value="">Todos</option><option value="true">Incompletos</option><option value="false">Completos</option></select></label>
            <label class="campo"><span>Correspondencia</span>
              <select [ngModel]="correspondencia()" (ngModelChange)="filtrar(() => correspondencia.set($event))"><option value="">Todos</option><option value="true">Es correspondencia</option><option value="false">No es correspondencia</option></select></label>
            @if (vista() !== 'grupos' || por() !== 'serie') {
              <label class="campo"><span>Serie</span>
                <app-selector [etiqueta]="'Serie'" [opciones]="optSeries()" placeholder="Todas" [ngModel]="serie()" (ngModelChange)="filtrar(() => serie.set($event))" /></label>
            }
            <label class="campo"><span>Fecha desde</span><input type="date" [ngModel]="desde()" (ngModelChange)="filtrar(() => desde.set($event))" /></label>
            <label class="campo"><span>Fecha hasta</span><input type="date" [ngModel]="hasta()" (ngModelChange)="filtrar(() => hasta.set($event))" /></label>
          @if (productor.opciones(); as op) {
            @if (op.areas.length && (vista() !== 'grupos' || por() !== 'area')) {
              <label class="campo"><span>Área productora</span>
                <app-selector [etiqueta]="'Área productora'" [opciones]="optAreasF()" placeholder="Todas" [ngModel]="area()" (ngModelChange)="filtrar(() => area.set($event))" /></label> }
            @if (op.procesos.length && (vista() !== 'grupos' || por() !== 'proceso')) {
              <label class="campo"><span>Proceso</span>
                <app-selector [etiqueta]="'Proceso'" [opciones]="optProcesosF()" placeholder="Todos" [ngModel]="proceso()" (ngModelChange)="filtrar(() => proceso.set($event))" /></label> }
          }
        </div>
      }
      @if (guardadas().length || puedeGuardar()) {
        <div class="guardadas" aria-label="Búsquedas guardadas">
          @for (b of guardadas(); track b.id) {
            <span class="chip guardada">
              <button type="button" class="enlace" (click)="aplicar(b)" [title]="'Aplicar «' + b.nombre + '»'"><app-icono [nombre]="b.filtros.startsWith('modo=contenido') ? 'file-text' : 'star'" [tam]="12" />{{ b.nombre }}</button>
              <button type="button" (click)="alternarAlerta(b)" [attr.aria-pressed]="b.alerta" [attr.aria-label]="(b.alerta ? 'Quitar la alerta de ' : 'Avisarme cuando llegue algo de ') + b.nombre"
                [title]="b.alerta ? 'Le avisamos cuando llega un documento nuevo que la cumple' : 'Sin alerta'"><app-icono [nombre]="b.alerta ? 'bell-ring' : 'bell'" [tam]="12" /></button>
              <button type="button" (click)="borrarGuardada(b)" [attr.aria-label]="'Borrar la búsqueda ' + b.nombre"><app-icono nombre="x" [tam]="12" /></button>
            </span>
          }
          @if (puedeGuardar()) {
            @if (guardando()) {
              <form class="guardar-busqueda" (ngSubmit)="guardarBusqueda()">
                <input class="entrada compacta" name="nombreBusqueda" maxlength="120" placeholder="Nombre, p. ej. «Contraloría»" [ngModel]="nombreBusqueda()" (ngModelChange)="nombreBusqueda.set($event)" aria-label="Nombre de la búsqueda" />
                <label class="interruptor"><input type="checkbox" name="alertaBusqueda" [ngModel]="alertaBusqueda()" (ngModelChange)="alertaBusqueda.set($event)" /><span>Avisarme cuando llegue algo nuevo</span></label>
                <button class="btn chico" type="submit" [disabled]="!nombreBusqueda().trim()">Guardar</button>
                <button class="btn fantasma chico" type="button" (click)="guardando.set(false)">Cancelar</button>
              </form>
            } @else {
              <button type="button" class="btn fantasma chico" (click)="guardando.set(true)"><app-icono nombre="star" [tam]="14" />Guardar esta búsqueda</button>
            }
          }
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
      @if (modo() === 'contenido') {
        <ul class="lista" [class.cargando]="cargando()" [attr.aria-busy]="cargando()">
          @for (r of resultados()?.elementos; track r.documentoId) {
            <li class="con-boton"><a class="fila-boton" [routerLink]="['/documentos', r.documentoId]">
              <span class="ico-c"><app-icono nombre="file-text" /></span>
              <span class="txt"><b>{{ r.titulo }} @if (r.estado !== 'Registrado') { <span class="pastilla error">{{ r.estado }}</span> }</b>
                <small><span class="mono">{{ r.codigo }}</span> · {{ nombreTipo(r.tipoDocumental) }} · versión {{ r.versionNumero }} · {{ r.creadoEn | fecha: false }}</small>
                <small class="fragmento">@if (semantica()) { <span class="pastilla info">{{ r.fragmento }}</span> } @else { @for (p of partes(r.fragmento); track $index) { @if (p.marca) { <mark>{{ p.texto }}</mark> } @else { {{ p.texto }} } } }</small></span>
              <app-nivel [codigo]="r.nivelAcceso" />
            </a></li>
          } @empty {
            <li>@if (!cargando()) { <app-vacio icono="search" [titulo]="texto().trim().length < 2 ? 'Escriba lo que busca dentro de los archivos' : 'Sin coincidencias en el contenido'"
              texto="Se buscan las variantes de cada palabra en español. Solo se indexan los niveles de acceso que la empresa habilitó." /> }</li>
          }
        </ul>
        <app-paginador [pagina]="pagina()" (paginaChange)="pagina.set($event)" [total]="resultados()?.total ?? 0" [tamano]="20" />
      } @else {
      <div class="tabla-envoltura" [class.cargando]="cargando()" [attr.aria-busy]="cargando()">
        <table class="tabla">
          <thead><tr>@if (puedeLote) { <th class="sel"><span class="sr">Elegir para firmar</span></th> }<th>Documento</th><th class="ocultar-movil">Tipo</th><th>Nivel</th><th class="ocultar-movil">Expediente</th><th class="ocultar-movil">Registrado</th></tr></thead>
          <tbody>
            @for (d of datos()?.elementos; track d.id) {
              <tr class="fila-click" (click)="abrir(d)" [class.anulado]="d.estado === 'Anulado'">
                @if (puedeLote) {
                  <td class="sel" (click)="$event.stopPropagation()"><label><input type="checkbox" [attr.aria-label]="'Elegir ' + d.codigo + ' para firmar'" [disabled]="d.estado !== 'Registrado'"
                    [checked]="seleccion().includes(d.id)" (change)="alternar(d.id)" /></label></td>
                }
                <td><div class="doc"><b><button type="button" class="enlace-fila" (click)="abrir(d); $event.stopPropagation()">{{ d.titulo }}</button> @if (d.estado === 'Anulado') { <span class="pastilla error">Anulado</span> }
                  @else if (d.datosCompletos === false) { <span class="pastilla aviso" title="Le falta tipo documental, unidad productora, unidad destino, indicar si es correspondencia o su De y Para">Datos incompletos</span> }</b>
                  <small>@if (d.numeroOficial) { <span class="mono">{{ d.numeroOficial }}</span> · }<span class="mono">{{ d.codigo }}</span>@if (d.remitente) { · {{ d.remitente }} } · {{ d.versiones }} {{ d.versiones === 1 ? 'versión' : 'versiones' }}</small></div></td>
                <td class="ocultar-movil">{{ nombreTipo(d.tipoDocumental) }}</td>
                <td><app-nivel [codigo]="d.nivelAcceso" /></td>
                <td class="ocultar-movil mono pequeno">{{ d.expediente ?? '—' }}</td>
                <td class="ocultar-movil pequeno">{{ d.creadoEn | fecha }}</td>
              </tr>
            } @empty {
              <tr><td [attr.colspan]="puedeLote ? 6 : 5">@if (!cargando()) { <app-vacio icono="file-text" titulo="No hay documentos con esos filtros" /> }</td></tr>
            }
          </tbody>
        </table>
      </div>
      <app-paginador [pagina]="pagina()" (paginaChange)="pagina.set($event)" [total]="datos()?.total ?? 0" [tamano]="tamano()" />
      }
    </section>
    </div>
    <app-agente-firma titulo="Firma digital por lote" subtitulo="Una sola autorización de su tarjeta; cada documento recibe su propia firma, sello y validación." />
  `,
})
export class Documentos {
  protected readonly optSeries = computed(() => this.series().map(opcionDe.serie));
  protected readonly optAreasF = computed(() => (this.productor.opciones()?.areas ?? []).map(opcionDe.nodo));
  protected readonly optProcesosF = computed(() => (this.productor.opciones()?.procesos ?? []).map(opcionDe.nodo));
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly agente = viewChild(AgenteFirma);
  protected readonly seleccion = signal<string[]>([]);

  protected alternar(id: string): void {
    this.seleccion.update((l) => (l.includes(id) ? l.filter((x) => x !== id) : [...l, id]));
  }

  protected async firmarLote(): Promise<void> {
    let sesion: SesionFirmaCreada;
    try {
      sesion = await firstValueFrom(this.http.post<SesionFirmaCreada>('/api/firma-digital/lote', { documentos: this.seleccion(), calidad: 'Firma' }));
    } catch (e) {
      this.avisos.error(mensajeError(e));
      return;
    }
    this.agente()?.abrir<EstadoSesionFirma>({
      sesion,
      consultar: async () => {
        const estado = await firstValueFrom(this.http.get<EstadoSesionFirma>(`/api/firma-digital/sesiones/${sesion.id}`));
        return { estado, resultado: estado.estado === 'Completada' ? estado : undefined };
      },
      cancelar: async () => { await firstValueFrom(this.http.post(`/api/firma-digital/sesiones/${sesion.id}/cancelar`, {})); },
      alTerminar: () => {
        this.avisos.ok(`${this.seleccion().length} documento(s) firmados con firma digital certificada.`);
        this.seleccion.set([]);
      },
    }, 'Cada documento quedó firmado (B-LTA) y validado como versión nueva.');
  }
  private readonly router = inject(Router);
  private readonly catalogos = inject(CatalogosService);
  private readonly config = inject(ConfiguracionService);
  protected readonly sesion = inject(SesionService);
  protected readonly puedeLote = this.sesion.tiene('documentos.firmar') && this.config.firmaDigital();

  protected readonly ia = inject(IaService);
  protected readonly semantica = signal(false);
  protected readonly modo = signal<'datos' | 'contenido'>(inject(ActivatedRoute).snapshot.queryParamMap.get('modo') === 'contenido' ? 'contenido' : 'datos');
  protected readonly resultados = signal<Pagina<ResultadoBusqueda> | null>(null);
  protected readonly partes = partesResaltadas;
  private readonly ruta = inject(ActivatedRoute);
  private readonly consulta = this.ruta.snapshot.queryParamMap;
  protected readonly texto = signal(this.consulta.get('q') ?? '');
  protected readonly tipo = signal(this.consulta.get('tipo') ?? '');
  /** Dato propio del tipo elegido (clave) y el valor o rango que debe tener. */
  protected readonly dato = signal(this.consulta.get('dato') ?? '');
  protected readonly datoValor = signal(this.consulta.get('datoValor') ?? '');
  protected readonly datoDesde = signal(this.consulta.get('datoDesde') ?? '');
  protected readonly datoHasta = signal(this.consulta.get('datoHasta') ?? '');
  protected readonly camposTipo = signal<CampoTipoDocumental[]>([]);
  protected readonly campoDato = computed(() => this.camposTipo().find((c) => c.clave === this.dato()) ?? null);
  private readonly metadatos = inject(MetadatosService);
  protected readonly nivel = signal(this.consulta.get('nivel') ?? '');
  protected readonly estado = signal(this.consulta.get('estado') ?? '');
  protected readonly desde = signal(this.consulta.get('desde') ?? '');
  protected readonly hasta = signal(this.consulta.get('hasta') ?? '');
  protected readonly fase = signal(this.consulta.get('fase') ?? '');
  protected readonly sueltos = signal(this.consulta.get('sueltos') ?? '');
  protected readonly incompletos = signal(this.consulta.get('incompletos') ?? '');
  protected readonly correspondencia = signal(this.consulta.get('correspondencia') ?? '');
  protected readonly serie = signal(this.consulta.get('serie') ?? '');
  protected readonly orden = signal(this.consulta.get('orden') ?? '');
  protected readonly productor = inject(ProductorService);
  protected readonly area = signal(this.consulta.get('area') ?? '');
  protected readonly proceso = signal(this.consulta.get('proceso') ?? '');
  protected readonly vista = signal<'lista' | 'grupos'>(this.consulta.get('vista') === 'grupos' ? 'grupos' : 'lista');
  protected readonly por = signal<Agrupacion>((['area', 'proceso', 'serie'].includes(this.consulta.get('por') ?? '') ? this.consulta.get('por') : 'area') as Agrupacion);
  protected readonly grupo = signal<SeleccionGrupo | null>(this.consulta.get('grupo') || this.consulta.get('sin')
    ? { clave: this.consulta.get('grupo'), sin: this.consulta.get('sin') === '1', nombre: this.consulta.get('gnombre') ?? 'Grupo' } : null);
  protected readonly panel = signal(false);
  protected readonly series = signal<OpcionSerie[]>([]);
  protected readonly pagina = signal(1);
  protected readonly tamano = computed(() => this.config.filasPorPagina());
  protected readonly datos = signal<Pagina<DocumentoLista> | null>(null);
  protected readonly cargando = signal(false);
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly niveles = signal<ElementoCatalogo[]>([]);
  private espera: ReturnType<typeof setTimeout> | undefined;

  /** Filtros de búsqueda (sin el grupo ni la página); con ellos cuenta también el árbol de grupos. */
  protected readonly parametrosBase = computed(() => {
    let p = new HttpParams();
    const g = this.vista() === 'grupos' ? this.por() : null;
    const busca = this.modo() === 'contenido' ? 'q' : 'texto';
    for (const [k, v] of [[busca, this.texto().trim()], ['tipo', this.tipo()], ['nivel', this.nivel()], ['estado', this.estado()], ['desde', this.desde()], ['hasta', this.hasta()],
      ['fase', this.fase()], ['sueltos', this.sueltos()], ['incompletos', this.incompletos()], ['correspondencia', this.correspondencia()], ['area', g === 'area' ? '' : this.area()], ['proceso', g === 'proceso' ? '' : this.proceso()]])
      if (v) p = p.set(k, v);
    if (g !== 'serie' && this.serie()) p = p.set('serie', this.serie()).set('subseries', 'true');
    if (this.tipo() && this.dato()) for (const [k, v] of [['dato', this.dato()], ['datoValor', this.datoValor()], ['datoDesde', this.datoDesde()], ['datoHasta', this.datoHasta()]]) if (v) p = p.set(k, v);
    return p;
  });

  protected readonly cuentaFiltros = computed(() => ([this.tipo(), this.tipo() && this.dato() && (this.datoValor() || this.datoDesde() || this.datoHasta()), this.nivel(), this.estado(), this.desde(), this.hasta(), this.fase(), this.sueltos(), this.incompletos(), this.correspondencia(), this.serie(), this.area(), this.proceso()]).filter(Boolean).length);

  protected readonly chips = computed(() => {
    const l: { clave: string; texto: string; quitar: () => void }[] = [];
    const chip = (clave: string, texto: string, s: { set(v: string): void }) => l.push({ clave, texto, quitar: () => this.filtrar(() => s.set('')) });
    const op = this.productor.opciones();
    const g = this.vista() === 'grupos' ? this.por() : null;
    {
      if (this.tipo()) chip('tipo', this.nombreTipo(this.tipo()), this.tipo);
      const cd = this.campoDato();
      if (this.tipo() && cd && (this.datoValor() || this.datoDesde() || this.datoHasta()))
        l.push({ clave: 'dato', texto: this.textoDato(cd), quitar: () => this.filtrar(() => { this.datoValor.set(''); this.datoDesde.set(''); this.datoHasta.set(''); }) });
      if (this.nivel()) chip('nivel', this.niveles().find((n) => n.codigo === this.nivel())?.nombre ?? this.nivel(), this.nivel);
      if (this.estado()) chip('estado', this.estado(), this.estado);
      if (this.fase()) chip('fase', `Archivo ${({ Gestion: 'de gestión', Central: 'central', Historico: 'histórico' } as Record<string, string>)[this.fase()] ?? this.fase()}`, this.fase);
      if (this.sueltos()) chip('sueltos', this.sueltos() === 'true' ? 'Sueltos' : 'En expedientes', this.sueltos);
      if (this.incompletos()) chip('incompletos', this.incompletos() === 'true' ? 'Datos incompletos' : 'Datos completos', this.incompletos);
      if (this.correspondencia()) chip('correspondencia', this.correspondencia() === 'true' ? 'Correspondencia' : 'No es correspondencia', this.correspondencia);
      if (this.serie() && g !== 'serie') chip('serie', `Serie ${this.serie()}`, this.serie);
      if (this.desde()) chip('desde', `Desde ${this.desde()}`, this.desde);
      if (this.hasta()) chip('hasta', `Hasta ${this.hasta()}`, this.hasta);
    }
    if (this.area() && g !== 'area') chip('area', op?.areas.find((a) => a.id === this.area())?.codigo ?? 'Área', this.area);
    if (this.proceso() && g !== 'proceso') chip('proceso', op?.procesos.find((a) => a.id === this.proceso())?.codigo ?? 'Proceso', this.proceso);
    return l;
  });

  protected usarSemantica(si: boolean): void {
    this.semantica.set(si);
    if (si) { this.vista.set('lista'); this.grupo.set(null); }
    this.pagina.set(1);
  }

  constructor() {
    // Al elegir un tipo se ofrecen sus datos propios como filtro; si el dato elegido no es del tipo nuevo, se olvida.
    effect(() => {
      const t = this.tipo();
      if (!t) { this.camposTipo.set([]); return; }
      void this.metadatos.campos(t).then((c) => {
        if (this.tipo() !== t) return;
        const activos = c.filter((x) => x.activo);
        this.camposTipo.set(activos);
        if (this.dato() && !activos.some((x) => x.clave === this.dato())) { this.dato.set(''); this.datoValor.set(''); this.datoDesde.set(''); this.datoHasta.set(''); }
      });
    });
    void this.ia.cargar();
    void this.cargarGuardadas();
    void this.catalogos.lista('tipo_documental').then((l) => this.tipos.set(l));
    void this.catalogos.lista('nivel_acceso').then((l) => this.niveles.set(l));
    void inject(SeriesService).lista().then((l) => this.series.set(l)).catch(() => undefined);
    void this.productor.cargar().catch(() => null);
    if (this.cuentaFiltros()) this.panel.set(!matchMedia('(max-width: 640px)').matches);
    effect(() => {
      const t = this.texto();
      [this.modo(), this.semantica(), this.parametrosBase(), this.grupo(), this.orden(), this.pagina(), this.tamano()].forEach(() => undefined);
      clearTimeout(this.espera);
      this.espera = setTimeout(() => void this.cargar(), t ? 300 : 0);
      this.recordar();
    });
  }

  protected buscarEnContenido(): void {
    this.modo.set('contenido');
    this.pagina.set(1);
  }

  // ── Búsquedas guardadas ──
  protected readonly guardadas = signal<BusquedaGuardada[]>([]);
  protected readonly guardando = signal(false);
  protected readonly nombreBusqueda = signal('');
  protected readonly alertaBusqueda = signal(true);
  /** Se puede guardar cuando hay texto o algún filtro; la búsqueda dentro de los archivos, cuando hay texto. */
  protected readonly puedeGuardar = computed(() => (this.modo() === 'contenido' ? this.texto().trim().length >= 2 : !!this.filtrosGuardables()));
  private readonly filtrosGuardables = computed(() => {
    let p = new HttpParams();
    const contenido = this.modo() === 'contenido';
    if (contenido) p = p.set('modo', 'contenido').set('q', this.texto().trim());
    for (const [k, v] of [['texto', contenido ? '' : this.texto().trim()], ['tipo', this.tipo()], ['nivel', this.nivel()], ['estado', this.estado()], ['desde', this.desde()], ['hasta', this.hasta()],
      ['fase', this.fase()], ['sueltos', this.sueltos()], ['incompletos', this.incompletos()], ['correspondencia', this.correspondencia()], ['area', this.area()], ['proceso', this.proceso()]])
      if (v) p = p.set(k, v);
    if (this.serie()) p = p.set('serie', this.serie()).set('subseries', 'true');
    if (this.tipo() && this.dato()) for (const [k, v] of [['dato', this.dato()], ['datoValor', this.datoValor()], ['datoDesde', this.datoDesde()], ['datoHasta', this.datoHasta()]]) if (v) p = p.set(k, v);
    return p.toString();
  });

  private async cargarGuardadas(): Promise<void> {
    try { this.guardadas.set(await firstValueFrom(this.http.get<BusquedaGuardada[]>('/api/busquedas-guardadas'))); } catch { /* opcional */ }
  }

  protected async guardarBusqueda(): Promise<void> {
    try {
      await firstValueFrom(this.http.post('/api/busquedas-guardadas', { nombre: this.nombreBusqueda().trim(), filtros: this.filtrosGuardables(), alerta: this.alertaBusqueda() }));
      this.avisos.ok(this.alertaBusqueda() ? 'Búsqueda guardada. Le avisaremos cuando llegue un documento nuevo que la cumpla.' : 'Búsqueda guardada.');
      this.guardando.set(false); this.nombreBusqueda.set('');
      await this.cargarGuardadas();
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected aplicar(b: BusquedaGuardada): void {
    const p = new HttpParams({ fromString: b.filtros });
    this.filtrar(() => {
      this.limpiar();
      const contenido = p.get('modo') === 'contenido';
      this.modo.set(contenido ? 'contenido' : 'datos');
      this.texto.set((contenido ? p.get('q') : p.get('texto')) ?? '');
      const mapa: [string, { set(v: string): void }][] = [['tipo', this.tipo], ['nivel', this.nivel], ['estado', this.estado], ['desde', this.desde], ['hasta', this.hasta],
        ['fase', this.fase], ['sueltos', this.sueltos], ['incompletos', this.incompletos], ['correspondencia', this.correspondencia], ['area', this.area], ['proceso', this.proceso], ['serie', this.serie]];
      for (const [k, s] of mapa) s.set(p.get(k) ?? '');
      for (const [k, s] of [['dato', this.dato], ['datoValor', this.datoValor], ['datoDesde', this.datoDesde], ['datoHasta', this.datoHasta]] as const) s.set(p.get(k) ?? '');
    });
  }

  protected async alternarAlerta(b: BusquedaGuardada): Promise<void> {
    try {
      await firstValueFrom(this.http.put(`/api/busquedas-guardadas/${b.id}/alerta`, { alerta: !b.alerta }));
      this.guardadas.update((l) => l.map((x) => (x.id === b.id ? { ...x, alerta: !b.alerta } : x)));
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async borrarGuardada(b: BusquedaGuardada): Promise<void> {
    if (!await preguntar(`¿Borrar la búsqueda «${b.nombre}»?`)) return;
    try { await firstValueFrom(this.http.delete(`/api/busquedas-guardadas/${b.id}`)); this.guardadas.update((l) => l.filter((x) => x.id !== b.id)); }
    catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected textoDato(c: CampoTipoDocumental): string {
    const v = (x: string) => valorLegible(c.tipo, x);
    if (this.datoValor()) return `${c.etiqueta}: ${v(this.datoValor())}`;
    if (this.datoDesde() && this.datoHasta()) return `${c.etiqueta}: ${v(this.datoDesde())} a ${v(this.datoHasta())}`;
    return this.datoDesde() ? `${c.etiqueta} desde ${v(this.datoDesde())}` : `${c.etiqueta} hasta ${v(this.datoHasta())}`;
  }

  protected elegirDato(clave: string): void {
    this.filtrar(() => { this.dato.set(clave); this.datoValor.set(''); this.datoDesde.set(''); this.datoHasta.set(''); });
  }

  protected opcionesDato(c: CampoTipoDocumental): { valor: string; texto: string }[] {
    return c.tipo === 'SiNo' ? [{ valor: 'si', texto: 'Sí' }, { valor: 'no', texto: 'No' }] : (c.opciones ?? []).map((o) => ({ valor: o, texto: o }));
  }

  protected limpiar(): void {
    for (const s of [this.tipo, this.nivel, this.estado, this.desde, this.hasta, this.fase, this.sueltos, this.incompletos, this.correspondencia, this.serie, this.area, this.proceso,
      this.dato, this.datoValor, this.datoDesde, this.datoHasta]) s.set('');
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

  private recordar(): void {
    const g = this.grupo();
    const qp: Record<string, string | null> = {
      q: this.texto().trim() || null, tipo: this.tipo() || null, nivel: this.nivel() || null, estado: this.estado() || null, desde: this.desde() || null,
      hasta: this.hasta() || null, fase: this.fase() || null, sueltos: this.sueltos() || null, serie: this.serie() || null, orden: this.orden() || null,
      incompletos: this.incompletos() || null, correspondencia: this.correspondencia() || null,
      area: this.area() || null, proceso: this.proceso() || null,
      dato: (this.tipo() && this.dato()) || null, datoValor: (this.tipo() && this.dato() && this.datoValor()) || null,
      datoDesde: (this.tipo() && this.dato() && this.datoDesde()) || null, datoHasta: (this.tipo() && this.dato() && this.datoHasta()) || null, modo: this.modo() === 'contenido' ? 'contenido' : null,
      vista: this.vista() === 'grupos' ? 'grupos' : null, por: this.vista() === 'grupos' ? this.por() : null,
      grupo: g?.clave ?? null, sin: g?.sin ? '1' : null, gnombre: g?.nombre ?? null,
    };
    void this.router.navigate([], { relativeTo: this.ruta, queryParams: qp, replaceUrl: true });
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
    if (this.modo() === 'contenido') return this.buscarContenido();
    this.cargando.set(true);
    let p = this.conGrupo(this.parametrosBase().set('pagina', this.pagina()).set('tamano', this.tamano()));
    if (this.orden()) p = p.set('orden', this.orden());
    try {
      this.datos.set(await firstValueFrom(this.http.get<Pagina<DocumentoLista>>('/api/documentos', { params: p })));
    } finally {
      this.cargando.set(false);
    }
  }

  /** Agrega a la consulta el grupo elegido en la vista agrupada. */
  private conGrupo(p: HttpParams): HttpParams {
    const g = this.grupo();
    if (this.vista() !== 'grupos' || !g) return p;
    if (g.sin) return p.set('sin', this.por());
    if (!g.clave) return p;
    return this.por() === 'serie' ? p.set('serie', g.clave).set('subseries', 'true') : p.set(this.por(), g.clave);
  }

  private async buscarContenido(): Promise<void> {
    const q = this.texto().trim();
    if (q.length < 2) { this.resultados.set(null); return; }
    this.cargando.set(true);
    try {
      if (this.semantica()) {
        // Por significado (IA): documentos parecidos aunque no compartan palabras; sin filtros ni grupos.
        const r = await firstValueFrom(this.http.get<{ elementos: (Omit<ResultadoBusqueda, 'fragmento' | 'relevancia'> & { puntaje: number })[]; total: number }>('/api/ia/buscar', { params: { q } }));
        this.resultados.set({ elementos: r.elementos.map((e) => ({ ...e, fragmento: `Parecido: ${Math.round(e.puntaje * 100)} %`, relevancia: e.puntaje })), total: r.total, paginaActual: 1, tamano: Math.max(r.total, 1) });
        return;
      }
      const params = this.conGrupo(this.parametrosBase().set('pagina', this.pagina()).set('tamano', 20));
      this.resultados.set(await firstValueFrom(this.http.get<Pagina<ResultadoBusqueda>>('/api/busqueda', { params })));
    } finally {
      this.cargando.set(false);
    }
  }
}
