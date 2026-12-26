import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { descargarProtegido } from '@core/documentos';
import { OpcionesProductor, ProductorService } from '@core/estructura';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { EtiquetasService } from '@core/etiquetas.service';
import { Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Pestanas } from '@shared/pestanas';
import { opcionDe } from '@core/fuentes';
import { Selector } from '@shared/selector';

import { preguntar } from '@shared/pregunta';
type Nivel = 'Fondo' | 'Seccion' | 'Serie' | 'Subserie' | 'Expediente';
type Estado = 'Borrador' | 'Revisada';
interface Elemento { clave: string; area: string; numero: string; etiqueta: string; valor: string | null; automatico: string | null; }
interface Vista {
  nivel: Nivel; entidadId: string; codigo: string; titulo: string; estado: Estado; publicada: boolean; autoridadId: string | null; existe: boolean;
  publicable: boolean; motivoNoPublicable: string | null; elementos: Elemento[]; modificadoEn: string | null;
}
interface NodoArbol { id: string; codigo: string; nombre: string; tipo: 'Seccion' | 'Serie' | 'Subserie'; padreId: string | null; activo: boolean; estado: Estado | null; publicada: boolean; expedientes: number; descritos: number; }
interface Arbol { fondo: { titulo: string; estado: Estado | null; publicada: boolean }; nodos: NodoArbol[]; }
interface ExpDesc { id: string; codigo: string; titulo: string; serie: string | null; fase: string; nivelAcceso: string; descripcion: { estado: Estado; publicada: boolean } | null; }
interface AutoridadFila { id: string; codigo: string; tipo: string; formaAutorizada: string; fechasExistencia: string | null; estado: Estado; publicada: boolean; nodo: string | null; }
interface Autoridad {
  id?: string; codigo: string; tipo: 'Institucion' | 'Persona' | 'Familia'; formaAutorizada: string; formasParalelas: string | null; formasNormalizadas: string | null;
  otrasFormas: string | null; identificadores: string | null; fechasExistencia: string | null; historia: string | null; lugares: string | null; estatusJuridico: string | null;
  funciones: string | null; mandatos: string | null; estructuraInterna: string | null; contextoGeneral: string | null; relaciones: string | null; reglas: string | null;
  estado: Estado; nivelDetalle: string | null; fuentes: string | null; notasMantenimiento: string | null; nodoProductorId: string | null; publicada: boolean;
}
const CAMPOS_AUT: { clave: keyof Autoridad; etiqueta: string; area: string; filas?: number; ayuda?: string }[] = [
  { clave: 'formasParalelas', etiqueta: '5.1.3 Formas paralelas del nombre', area: 'Identificación', filas: 2 },
  { clave: 'formasNormalizadas', etiqueta: '5.1.4 Formas normalizadas según otras reglas', area: 'Identificación', filas: 2 },
  { clave: 'otrasFormas', etiqueta: '5.1.5 Otras formas del nombre (una por línea)', area: 'Identificación', filas: 2 },
  { clave: 'identificadores', etiqueta: '5.1.6 Identificadores (cédula jurídica, registro…)', area: 'Identificación', filas: 1 },
  { clave: 'historia', etiqueta: '5.2.2 Historia', area: 'Descripción', filas: 5 },
  { clave: 'lugares', etiqueta: '5.2.3 Lugares (uno por línea)', area: 'Descripción', filas: 2 },
  { clave: 'estatusJuridico', etiqueta: '5.2.4 Estatus jurídico', area: 'Descripción', filas: 1 },
  { clave: 'funciones', etiqueta: '5.2.5 Funciones y actividades', area: 'Descripción', filas: 3 },
  { clave: 'mandatos', etiqueta: '5.2.6 Mandatos y fuentes de autoridad', area: 'Descripción', filas: 2 },
  { clave: 'estructuraInterna', etiqueta: '5.2.7 Estructura interna o genealogía', area: 'Descripción', filas: 3 },
  { clave: 'contextoGeneral', etiqueta: '5.2.8 Contexto general', area: 'Descripción', filas: 2 },
  { clave: 'relaciones', etiqueta: '5.3 Relaciones', area: 'Relaciones', filas: 3, ayuda: 'Una por línea: nombre | asociativa, jerárquica o temporal | fechas | descripción' },
  { clave: 'nivelDetalle', etiqueta: '5.4.6 Nivel de detalle', area: 'Control', filas: 1 },
  { clave: 'fuentes', etiqueta: '5.4.8 Fuentes', area: 'Control', filas: 2 },
  { clave: 'notasMantenimiento', etiqueta: '5.4.9 Notas de mantenimiento', area: 'Control', filas: 2 },
];
const AUTORIDAD_NUEVA: Autoridad = {
  codigo: '', tipo: 'Institucion', formaAutorizada: '', formasParalelas: null, formasNormalizadas: null, otrasFormas: null, identificadores: null, fechasExistencia: null,
  historia: null, lugares: null, estatusJuridico: null, funciones: null, mandatos: null, estructuraInterna: null, contextoGeneral: null, relaciones: null, reglas: null,
  estado: 'Borrador', nivelDetalle: 'Parcial', fuentes: null, notasMantenimiento: null, nodoProductorId: null, publicada: false,
};
const NOMBRE_NIVEL: Record<Nivel, string> = { Fondo: 'Fondo', Seccion: 'Sección', Serie: 'Serie', Subserie: 'Subserie', Expediente: 'Expediente' };

/**
 * Descripción archivística: ISAD(G) del fondo, las secciones, series y subseries y los expedientes; registros de autoridad
 * ISAAR(CPF); exportación EAD y EAC-CPF; y qué se publica en el portal de consulta.
 */
@Component({
  selector: 'app-descripcion',
  imports: [FormsModule, RouterLink, Icono, Vacio, Pestanas, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .descr { display: grid; grid-template-columns: minmax(260px, 340px) minmax(0, 1fr); gap: 16px; align-items: start; }
    @media (max-width: 1000px) { .descr { grid-template-columns: minmax(0, 1fr); } }
    .arbol-d { list-style: none; margin: 0; padding: 0; max-height: 70vh; overflow: auto; }
    .arbol-d button { width: 100%; display: flex; gap: 8px; align-items: center; text-align: left; border: 0; background: none; padding: .42rem .5rem; border-radius: 8px; font: inherit; font-size: .84rem; color: var(--texto); cursor: pointer; }
    .arbol-d button:hover { background: var(--sup-2); }
    .arbol-d button[aria-current="true"] { background: var(--realce); color: var(--azul); font-weight: 600; }
    .arbol-d .nom { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .arbol-d .cod { font-family: var(--mono); font-size: .68rem; color: var(--texto-tenue); }
    .punto { width: 8px; height: 8px; border-radius: 50%; flex: none; background: var(--borde); }
    .punto.borrador { background: #d4a72c; } .punto.revisada { background: #2e9e5b; }
    .area-isad { border: 1px solid var(--borde-suave); border-radius: var(--r-md); padding: .9rem; display: grid; gap: .8rem; }
    .area-isad legend { font-weight: 700; padding: 0 .3rem; }
    .auto { font-size: .76rem; color: var(--texto-suave); background: var(--sup-2); border-radius: 8px; padding: .4rem .6rem; white-space: pre-line; }
    .auto b { color: var(--texto); }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Gestión de archivo</div><h1>Descripción archivística</h1>
        <p>Describa el fondo, su cuadro y sus expedientes con la ISAD(G) y a sus productores con la ISAAR(CPF). Lo que el sistema ya sabe (código, fechas, volumen, productor, valoración y acceso) se completa solo; escriba solo para precisarlo.</p></div>
      <div class="fila-btn">
        <button class="btn sec" type="button" (click)="exportar('historico', false)"><app-icono nombre="file-down" [tam]="16" />EAD del fondo</button>
        <button class="btn sec" type="button" (click)="exportar('historico', true)" title="Solo lo publicado en el portal"><app-icono nombre="file-down" [tam]="16" />EAD público</button>
        <a class="btn fantasma" routerLink="/consulta" target="_blank"><app-icono nombre="eye" [tam]="16" />Ver el portal</a>
      </div>
    </div>

    <div class="pestanas" appPestanas="panel-descr" aria-label="Secciones" style="margin-bottom:1rem">
      <button type="button" role="tab" [attr.aria-selected]="pestana() === 'cuadro'" (click)="pestana.set('cuadro')"><app-icono nombre="network" [tam]="16" />Fondo y cuadro</button>
      <button type="button" role="tab" [attr.aria-selected]="pestana() === 'expedientes'" (click)="irExpedientes()"><app-icono nombre="folder-open" [tam]="16" />Expedientes</button>
      <button type="button" role="tab" [attr.aria-selected]="pestana() === 'autoridades'" (click)="irAutoridades()"><app-icono nombre="users" [tam]="16" />Autoridades (ISAAR)</button>
    </div>

    <div id="panel-descr">
    @if (pestana() !== 'autoridades') {
      <div class="descr">
        <section class="tarjeta">
          @if (pestana() === 'cuadro') {
            <ul class="arbol-d" aria-label="Fondo y cuadro de clasificación">
              <li><button type="button" [attr.aria-current]="vista()?.nivel === 'Fondo'" (click)="abrir('fondo', cero)">
                <span [class]="'punto ' + (arbol()?.fondo?.estado ?? '').toLowerCase()"></span><app-icono nombre="landmark" [tam]="15" />
                <span class="nom"><b>{{ arbol()?.fondo?.titulo }}</b></span>@if (arbol()?.fondo?.publicada) { <app-icono nombre="eye" [tam]="13" /> }</button></li>
              @for (n of nodosOrdenados(); track n.id) {
                <li><button type="button" [style.padding-left.px]="10 + n.prof * 16" [attr.aria-current]="vista()?.entidadId === n.id" (click)="abrir('serie', n.id)">
                  <span [class]="'punto ' + (n.estado ?? '').toLowerCase()"></span>
                  <span class="nom" [class.tenue]="!n.activo">{{ n.nombre }}</span><span class="cod">{{ n.codigo }}</span>
                  @if (n.expedientes) { <span class="pastilla" [title]="n.descritos + ' de ' + n.expedientes + ' expedientes descritos'">{{ n.descritos }}/{{ n.expedientes }}</span> }
                  @if (n.publicada) { <app-icono nombre="eye" [tam]="13" /> }</button></li>
              }
            </ul>
            <p class="pequeno tenue" style="margin-top:.6rem"><span class="punto borrador" style="display:inline-block"></span> Borrador · <span class="punto revisada" style="display:inline-block"></span> Revisada · <app-icono nombre="eye" [tam]="12" /> Publicada</p>
          } @else {
            <div class="pila" style="gap:.5rem">
              <label class="campo"><span class="sr">Buscar</span><input type="search" placeholder="Código o título" [ngModel]="q()" (ngModelChange)="q.set($event); cargarExpedientes()" /></label>
              <label class="interruptor"><input type="checkbox" [ngModel]="soloHistorico()" (ngModelChange)="soloHistorico.set($event); cargarExpedientes()" /><span>Solo archivo histórico</span></label>
            </div>
            <ul class="arbol-d" style="margin-top:.6rem" aria-label="Expedientes">
              @for (e of expedientes(); track e.id) {
                <li><button type="button" [attr.aria-current]="vista()?.entidadId === e.id" (click)="abrir('expediente', e.id)">
                  <span [class]="'punto ' + (e.descripcion?.estado ?? '').toLowerCase()"></span>
                  <span class="nom">{{ e.titulo }}<br /><small class="cod">{{ e.codigo }} · {{ e.fase }}</small></span>
                  @if (e.descripcion?.publicada) { <app-icono nombre="eye" [tam]="13" /> }</button></li>
              } @empty { <li class="pequeno tenue" style="padding:.5rem">Sin expedientes.</li> }
            </ul>
          }
        </section>

        <section class="tarjeta">
          @if (vista(); as v) {
            <form (ngSubmit)="guardar()" class="pila" style="gap:1rem" novalidate>
              <div class="fila-entre">
                <div><div class="ceja">{{ nombreNivel(v.nivel) }} · <span class="mono">{{ v.codigo }}</span></div><h2 style="margin:.2rem 0 0">{{ v.titulo }}</h2></div>
                <div class="fila-btn">
                  <label class="campo" style="margin:0"><span class="sr">Estado</span>
                    <select name="estado" [ngModel]="estado()" (ngModelChange)="estado.set($event)"><option value="Borrador">Borrador</option><option value="Revisada">Revisada</option></select></label>
                  <label class="interruptor" [title]="v.motivoNoPublicable ?? ''"><input type="checkbox" name="pub" [ngModel]="publicada()" (ngModelChange)="publicada.set($event)" [disabled]="!v.publicable" /><span>Publicar en el portal</span></label>
                </div>
              </div>
              @if (!v.publicable) { <div class="aviso-banda pequeno"><app-icono nombre="info" /><div>{{ v.motivoNoPublicable }}</div></div> }
              <label class="campo"><span>Registro de autoridad del productor (ISAAR)</span>
                <app-selector name="aut" [opciones]="optAutoridades()" placeholder="El del área productora (si tiene)" [ngModel]="autoridadId()" (ngModelChange)="autoridadId.set($event)" /></label>
              @for (area of areas(); track area) {
                <fieldset class="area-isad"><legend>{{ area }}</legend>
                  @for (e of porArea(area); track e.clave) {
                    @if (e.clave === 'Productor' || e.clave === 'HistoriaInstitucional') {
                      <div><b class="pequeno">{{ e.numero }} {{ e.etiqueta }}</b>
                        <div class="auto">{{ e.automatico || 'Se toma del registro de autoridad del productor.' }}</div></div>
                    } @else {
                      <label class="campo"><span>{{ e.numero }} {{ e.etiqueta }}</span>
                        <textarea [name]="e.clave" [rows]="largo(e.clave) ? 4 : 2" maxlength="8000" [ngModel]="valores()[e.clave] ?? ''" (ngModelChange)="poner(e.clave, $event)"
                          [placeholder]="e.automatico ? 'Se usa lo calculado (abajo). Escriba para precisarlo.' : ''"></textarea>
                        @if (e.automatico) { <div class="auto"><b>Calculado:</b> {{ e.automatico }}</div> }
                        @if (errores()[e.clave]) { <small class="error-campo">{{ errores()[e.clave] }}</small> }</label>
                    }
                  }
                </fieldset>
              }
              <div class="fila-btn" style="justify-content:flex-end">
                <button class="btn" type="submit" [disabled]="guardando()"><app-icono nombre="save" [tam]="16" />Guardar descripción</button>
              </div>
            </form>
          } @else {
            <app-vacio icono="book-open" titulo="Elija qué describir" texto="El fondo, una sección, una serie o un expediente." />
          }
        </section>
      </div>
    } @else {
      <section class="tarjeta">
        <div class="fila-entre"><div><h2 class="h-sec">Registros de autoridad</h2>
          <p class="pequeno tenue">Describen a los productores (la empresa, sus áreas o personas). Una descripción los toma por su área productora o eligiéndolos.</p></div>
          <button class="btn" type="button" (click)="editarAutoridad(null)"><app-icono nombre="plus" [tam]="16" />Nuevo registro</button></div>
        <div class="tabla-envoltura"><table class="tabla apilable">
          <thead><tr><th>Forma autorizada</th><th>Tipo</th><th>Productor</th><th>Estado</th><th><span class="sr">Acciones</span></th></tr></thead>
          <tbody>
            @for (a of autoridades(); track a.id) {
              <tr><td data-etiqueta="Forma autorizada"><b>{{ a.formaAutorizada }}</b><br /><small class="mono tenue">{{ a.codigo }}@if (a.fechasExistencia) { · {{ a.fechasExistencia }} }</small></td>
                <td data-etiqueta="Tipo">{{ etq.nombre('tipo_autoridad', a.tipo, a.tipo === 'Institucion' ? 'Institución' : a.tipo) }}</td><td data-etiqueta="Productor" class="pequeno">{{ a.nodo ?? '—' }}</td>
                <td data-etiqueta="Estado"><span class="pastilla" [class.ok]="a.estado === 'Revisada'">{{ a.estado }}</span>@if (a.publicada) { <span class="pastilla info">Publicado</span> }</td>
                <td><div class="fila-btn" style="justify-content:flex-end">
                  <button class="btn sec chico" type="button" (click)="editarAutoridad(a.id)">Editar</button>
                  <button class="btn fantasma chico" type="button" (click)="eac(a)"><app-icono nombre="file-down" [tam]="14" />EAC-CPF</button></div></td></tr>
            } @empty { <tr><td colspan="5"><app-vacio icono="users" titulo="Sin registros de autoridad" /></td></tr> }
          </tbody>
        </table></div>
      </section>
    }
    </div>

    <dialog #dlgAut aria-labelledby="tit-aut" class="ancho">
      @if (aut(); as a) {
        <div class="dlg-cab"><div><h2 id="tit-aut">{{ a.id ? 'Editar' : 'Nuevo' }} registro de autoridad</h2><p>ISAAR(CPF), 2.ª ed.</p></div>
          <button class="cerrar" type="button" (click)="dlgAut.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo pila" style="gap:.8rem">
          <div class="rejilla-campos">
            <label class="campo"><span>5.4.1 Identificador del registro</span><input class="mono" maxlength="60" [ngModel]="a.codigo" (ngModelChange)="ponerAut('codigo', $event)" /></label>
            <label class="campo"><span>5.1.1 Tipo de entidad</span>
              <select [ngModel]="a.tipo" (ngModelChange)="ponerAut('tipo', $event)">@for (t of etq.codigos('tipo_autoridad', tiposAutoridad, a.tipo); track t) { <option [value]="t">{{ etq.nombre('tipo_autoridad', t) }}</option> }</select></label>
            <label class="campo" style="grid-column:1/-1"><span>5.1.2 Forma autorizada del nombre</span><input maxlength="300" [ngModel]="a.formaAutorizada" (ngModelChange)="ponerAut('formaAutorizada', $event)" /></label>
            <label class="campo"><span>5.2.1 Fechas de existencia</span><input maxlength="200" placeholder="1990-" [ngModel]="a.fechasExistencia ?? ''" (ngModelChange)="ponerAut('fechasExistencia', $event)" /></label>
            <label class="campo"><span>Productor en la estructura</span>
              <app-selector etiqueta="Productor en la estructura" [opciones]="optNodos()" placeholder="Ninguno (busque un área o proceso)"
                [ngModel]="a.nodoProductorId ?? ''" (ngModelChange)="ponerAut('nodoProductorId', $event || null)" /></label>
          </div>
          @for (c of camposAut; track c.clave) {
            <label class="campo"><span>{{ c.etiqueta }}</span>
              <textarea [rows]="c.filas ?? 2" [ngModel]="$any(a)[c.clave] ?? ''" (ngModelChange)="ponerAut(c.clave, $event)"></textarea>
              @if (c.ayuda) { <small class="tenue">{{ c.ayuda }}</small> }</label>
          }
          <div class="fila-btn">
            <label class="campo" style="margin:0"><span>5.4.4 Estado</span>
              <select [ngModel]="a.estado" (ngModelChange)="ponerAut('estado', $event)"><option value="Borrador">Borrador</option><option value="Revisada">Revisada</option></select></label>
            <label class="interruptor"><input type="checkbox" [ngModel]="a.publicada" (ngModelChange)="ponerAut('publicada', $event)" /><span>Publicar en el portal</span></label>
          </div>
          @if (error()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
        </div>
        <div class="dlg-pie">
          @if (a.id) { <button class="btn fantasma" type="button" (click)="quitarAutoridad(a)" style="margin-right:auto"><app-icono nombre="trash-2" [tam]="16" />Quitar</button> }
          <button class="btn sec" type="button" (click)="dlgAut.close()">Cancelar</button>
          <button class="btn" type="button" (click)="guardarAutoridad()" [disabled]="!a.codigo.trim() || !a.formaAutorizada.trim()"><app-icono nombre="save" [tam]="16" />Guardar</button>
        </div>
      }
    </dialog>
  `,
})
export class Descripcion {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly productorSrv = inject(ProductorService);
  protected readonly dlgAut = viewChild<ElementRef<HTMLDialogElement>>('dlgAut');
  protected readonly cero = '00000000-0000-0000-0000-000000000000';
  protected readonly camposAut = CAMPOS_AUT;

  protected readonly pestana = signal<'cuadro' | 'expedientes' | 'autoridades'>('cuadro');
  protected readonly arbol = signal<Arbol | null>(null);
  protected readonly expedientes = signal<ExpDesc[]>([]);
  protected readonly q = signal('');
  protected readonly soloHistorico = signal(true);
  protected readonly etq = inject(EtiquetasService).usar('tipo_autoridad');
  protected readonly tiposAutoridad = ['Institucion', 'Persona', 'Familia'] as const;
  protected readonly autoridades = signal<AutoridadFila[]>([]);
  protected readonly productores = signal<OpcionesProductor | null>(null);
  protected readonly optAutoridades = computed(() => this.autoridades().map((a) => ({ id: a.id, codigo: a.codigo, etiqueta: a.formaAutorizada, icono: 'landmark' })));
  protected readonly optNodos = computed(() => [...(this.productores()?.areas ?? []).map((n) => ({ ...opcionDe.nodo(n), detalle: 'Área' + (opcionDe.nodo(n).detalle ? ' · ' + opcionDe.nodo(n).detalle : '') })),
    ...(this.productores()?.procesos ?? []).map((n) => ({ ...opcionDe.nodo(n), detalle: 'Proceso' + (opcionDe.nodo(n).detalle ? ' · ' + opcionDe.nodo(n).detalle : ''), icono: 'workflow' }))]);
  protected readonly vista = signal<Vista | null>(null);
  protected readonly valores = signal<Record<string, string | null>>({});
  protected readonly estado = signal<Estado>('Borrador');
  protected readonly publicada = signal(false);
  protected readonly autoridadId = signal('');
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly guardando = signal(false);
  protected readonly aut = signal<Autoridad | null>(null);
  protected readonly error = signal('');
  private ruta: { nivel: string; id: string } | null = null;

  protected readonly nodosOrdenados = computed(() => {
    const nodos = this.arbol()?.nodos ?? [];
    const hijos = new Map<string | null, NodoArbol[]>();
    for (const n of nodos) hijos.set(n.padreId, [...(hijos.get(n.padreId) ?? []), n]);
    const r: (NodoArbol & { prof: number })[] = [];
    const visitar = (padre: string | null, prof: number) => { for (const n of hijos.get(padre) ?? []) { r.push({ ...n, prof }); visitar(n.id, prof + 1); } };
    visitar(null, 0);
    return r;
  });
  protected readonly areas = computed(() => [...new Set(this.vista()?.elementos.map((e) => e.area) ?? [])]);
  protected porArea = (a: string) => this.vista()?.elementos.filter((e) => e.area === a) ?? [];
  protected nombreNivel = (n: Nivel) => NOMBRE_NIVEL[n];
  protected largo = (c: string) => ['AlcanceContenido', 'HistoriaArchivistica', 'Organizacion', 'Notas', 'Valoracion'].includes(c);

  constructor() {
    void this.cargarArbol();
    void this.cargarAutoridades();
    void this.productorSrv.cargar().then((o) => this.productores.set(o)).catch(() => null);
    const p = inject(ActivatedRoute).snapshot.paramMap;
    if (p.get('nivel') && p.get('id')) {
      if (p.get('nivel') === 'expediente') this.irExpedientes();
      void this.abrir(p.get('nivel')!, p.get('id')!);
    }
  }

  private async cargarArbol(): Promise<void> {
    try { this.arbol.set(await firstValueFrom(this.http.get<Arbol>('/api/descripcion/arbol'))); } catch (e) { this.avisos.error(mensajeError(e)); }
  }
  private async cargarAutoridades(): Promise<void> {
    try { this.autoridades.set(await firstValueFrom(this.http.get<AutoridadFila[]>('/api/descripcion/autoridades'))); } catch { /* sin permiso o sin datos */ }
  }
  protected irExpedientes(): void {
    this.pestana.set('expedientes');
    void this.cargarExpedientes();
  }
  protected irAutoridades(): void {
    this.pestana.set('autoridades');
    void this.cargarAutoridades();
  }
  protected async cargarExpedientes(): Promise<void> {
    const params: Record<string, string> = {};
    if (this.q().trim()) params['q'] = this.q().trim();
    if (this.soloHistorico()) params['fase'] = 'Historico';
    try { this.expedientes.set(await firstValueFrom(this.http.get<ExpDesc[]>('/api/descripcion/expedientes', { params }))); } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async abrir(nivel: string, id: string): Promise<void> {
    this.errores.set({});
    try {
      const v = await firstValueFrom(this.http.get<Vista>(`/api/descripcion/${nivel}/${id}`));
      this.ruta = { nivel, id };
      this.mostrar(v);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }
  private mostrar(v: Vista): void {
    this.vista.set(v);
    this.valores.set(Object.fromEntries(v.elementos.map((e) => [e.clave, e.valor])));
    this.estado.set(v.estado); this.publicada.set(v.publicada); this.autoridadId.set(v.autoridadId ?? '');
  }
  protected poner(clave: string, valor: string): void {
    this.valores.update((x) => ({ ...x, [clave]: valor }));
  }

  protected async guardar(): Promise<void> {
    if (!this.ruta) return;
    this.guardando.set(true); this.errores.set({});
    const calculados = ['Productor', 'HistoriaInstitucional'];
    const valores = Object.fromEntries(Object.entries(this.valores()).filter(([k]) => !calculados.includes(k)));
    try {
      const v = await firstValueFrom(this.http.put<Vista>(`/api/descripcion/${this.ruta.nivel}/${this.ruta.id}`,
        { estado: this.estado(), publicada: this.publicada(), autoridadId: this.autoridadId() || null, valores }));
      this.mostrar(v);
      this.avisos.ok('Descripción guardada.');
      void this.cargarArbol();
      if (this.pestana() === 'expedientes') void this.cargarExpedientes();
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(c);
      this.avisos.error(Object.values(c)[0] ?? mensajeError(e));
    } finally {
      this.guardando.set(false);
    }
  }

  protected async exportar(expedientes: string, publico: boolean): Promise<void> {
    try { await descargarProtegido(this.http, `/api/descripcion/ead?expedientes=${expedientes}&publico=${publico}`, publico ? 'guia-del-fondo-publica-ead.xml' : 'guia-del-fondo-ead.xml'); }
    catch (e) { this.avisos.error(mensajeError(e)); }
  }

  // ───── Autoridades ─────
  protected async editarAutoridad(id: string | null): Promise<void> {
    this.error.set('');
    try {
      this.aut.set(id ? await firstValueFrom(this.http.get<Autoridad>(`/api/descripcion/autoridades/${id}`)) : { ...AUTORIDAD_NUEVA });
      this.dlgAut()?.nativeElement.showModal();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }
  protected ponerAut(k: keyof Autoridad, v: unknown): void {
    this.aut.update((a) => (a ? { ...a, [k]: v } : a));
  }
  protected async guardarAutoridad(): Promise<void> {
    const a = this.aut()!;
    try {
      if (a.id) await firstValueFrom(this.http.put(`/api/descripcion/autoridades/${a.id}`, a));
      else await firstValueFrom(this.http.post('/api/descripcion/autoridades', a));
      this.dlgAut()?.nativeElement.close();
      this.avisos.ok('Registro de autoridad guardado.');
      await this.cargarAutoridades();
    } catch (e) {
      this.error.set(Object.values(erroresCampo(e))[0] ?? mensajeError(e));
    }
  }
  protected async quitarAutoridad(a: Autoridad): Promise<void> {
    if (!await preguntar(`¿Quitar el registro de autoridad ${a.codigo}?`)) return;
    try {
      await firstValueFrom(this.http.delete(`/api/descripcion/autoridades/${a.id}`));
      this.dlgAut()?.nativeElement.close();
      await this.cargarAutoridades();
    } catch (e) {
      this.error.set(mensajeError(e));
    }
  }
  protected async eac(a: AutoridadFila): Promise<void> {
    try { await descargarProtegido(this.http, `/api/descripcion/autoridades/${a.id}/eac`, `eac-${a.codigo}.xml`); }
    catch (e) { this.avisos.error(mensajeError(e)); }
  }
}
