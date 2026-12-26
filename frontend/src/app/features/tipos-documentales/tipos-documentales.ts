import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, input, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { CatalogosService } from '@core/documentos';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { CampoTipoDocumental, MetadatosService } from '@core/metadatos';
import { ElementoCatalogo } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { Plantilla } from '@core/produccion';
import { SesionService } from '@core/sesion.service';
import { Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { AccesosTipo } from '../accesos-tipo/accesos-tipo';
import { CamposTipoDocumental } from '../campos-tipo-documental/campos-tipo-documental';

type Pestana = 'general' | 'datos' | 'plantillas' | 'accesos';

/** Lo que hace falta para que un tipo documental se pueda redactar y registrar sin tropiezos. */
interface Revision { clave: string; texto: string; ok: boolean; opcional?: boolean; pestana: Pestana; }

/** Datos generales editables del tipo. */
interface General { nombre: string; descripcion: string; plazoDias: number | null; orden: number; activo: boolean; }

/** Resumen de un tipo para el listado y la ficha. */
interface Resumen { tipo: ElementoCatalogo; datos: number; obligatorios: number; plantillas: Plantilla[]; activas: number; predeterminada: Plantilla | null; }

const CLAVE = (nombre: string) => nombre.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toUpperCase().replace(/[^A-Z0-9]+/g, ' ').trim()
  .split(/\s+/).map((p, i, a) => (a.length === 1 ? p.slice(0, 6) : p.slice(0, i === 0 ? 3 : 2))).join('').slice(0, 10);

/** Carga lo que se necesita para resumir los tipos: catálogo, datos propios y plantillas. */
abstract class BaseTipos {
  protected readonly http = inject(HttpClient);
  protected readonly sesion = inject(SesionService);
  protected readonly catalogos = inject(CatalogosService);
  protected readonly metadatos = inject(MetadatosService);
  protected readonly avisos = inject(NotificacionesService);
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly campos = signal<CampoTipoDocumental[]>([]);
  protected readonly plantillas = signal<Plantilla[]>([]);
  protected readonly cargando = signal(true);
  protected readonly gestionaTipos = computed(() => this.sesion.tiene('catalogos.gestionar'));
  protected readonly gestionaDatos = computed(() => this.sesion.tiene('parametros.gestionar'));
  protected readonly gestionaPlantillas = computed(() => this.sesion.tiene('plantillas.gestionar'));
  protected readonly gestionaAccesos = computed(() => this.sesion.tiene('accesos.gestionar_todos') || this.sesion.tiene('roles.gestionar'));

  protected resumen(t: ElementoCatalogo): Resumen {
    const datos = this.campos().filter((c) => c.tipoDocumental === t.codigo && c.activo);
    const plantillas = this.plantillas().filter((p) => p.tipoDocumental === t.codigo);
    const activas = plantillas.filter((p) => p.activa);
    return { tipo: t, datos: datos.length, obligatorios: datos.filter((c) => c.obligatorio).length, plantillas, activas: activas.length,
      predeterminada: activas.find((p) => p.predeterminada) ?? null };
  }

  protected async cargarTodo(): Promise<void> {
    this.cargando.set(true);
    const [tipos, campos, plantillas] = await Promise.all([
      firstValueFrom(this.http.get<ElementoCatalogo[]>('/api/catalogos/tipo_documental')).catch(() => []),
      this.metadatos.todos().catch(() => []),
      firstValueFrom(this.http.get<Plantilla[]>('/api/plantillas')).catch(() => []),
    ]);
    this.tipos.set(tipos);
    this.campos.set(campos);
    this.plantillas.set(plantillas);
    this.cargando.set(false);
  }

  protected revisar(r: Resumen): Revision[] {
    return [
      { clave: 'desc', texto: 'Tiene una descripción que ayuda a elegirlo', ok: !!r.tipo.descripcion?.trim(), pestana: 'general' },
      { clave: 'plantilla', texto: 'Tiene una plantilla activa para redactarlo', ok: r.activas > 0, pestana: 'plantillas' },
      { clave: 'pred', texto: 'Con varias plantillas, una es la predeterminada', ok: r.activas <= 1 || !!r.predeterminada, pestana: 'plantillas' },
      { clave: 'datos', texto: 'Pide los datos propios que sirven para buscarlo', ok: r.datos > 0, opcional: true, pestana: 'datos' },
    ];
  }
}

/** Listado de tipos documentales: un lugar para ver y configurar cada tipo (datos, plantillas y accesos). */
@Component({
  selector: 'app-tipos-documentales',
  imports: [FormsModule, RouterLink, Icono, Vacio],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .estado-tipo { display: inline-flex; align-items: center; gap: .3rem; font-size: .8rem; }
    .estado-tipo.ok { color: var(--ok, #127a3f); }
    .estado-tipo.falta { color: var(--aviso-texto, #8a5a00); }
    td small { display: block; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Administración</div><h1>Tipos documentales</h1>
        <p>Cada tipo de documento en un solo lugar: para qué sirve, qué datos pide, con qué plantillas se redacta y quién más puede verlo.</p></div>
      @if (gestionaTipos()) { <button class="btn" type="button" (click)="abrirNuevo()"><app-icono nombre="plus" [tam]="16" />Nuevo tipo documental</button> }
    </div>
    <section class="tarjeta">
      <div class="tarjeta-cab"><div><h2>{{ visibles().length }} tipo{{ visibles().length === 1 ? '' : 's' }}</h2></div>
        <label class="campo" style="min-width:16rem"><span class="sr">Buscar</span>
          <input type="search" placeholder="Buscar por nombre o código" [ngModel]="filtro()" (ngModelChange)="filtro.set($event)" /></label></div>
      <div class="tabla-envoltura" [class.cargando]="cargando()">
        <table class="tabla">
          <thead><tr><th>Tipo</th><th>Datos propios</th><th>Plantillas</th><th class="ocultar-movil">Plazo</th><th>Estado</th></tr></thead>
          <tbody>
            @for (r of visibles(); track r.tipo.id) {
              <tr class="fila-click" (click)="abrir(r.tipo.codigo)">
                <td><a [routerLink]="['/tipos-documentales', r.tipo.codigo]" (click)="$event.stopPropagation()"><b>{{ r.tipo.nombre }}</b></a>
                  <small class="tenue"><span class="mono">{{ r.tipo.codigo }}</span>@if (r.tipo.descripcion) { · {{ r.tipo.descripcion }} }</small></td>
                <td>@if (r.datos) { {{ r.datos }}@if (r.obligatorios) { <small class="tenue">{{ r.obligatorios }} obligatorio{{ r.obligatorios === 1 ? '' : 's' }}</small> } } @else { <span class="tenue">—</span> }</td>
                <td>@if (r.activas) { {{ r.activas }}@if (r.predeterminada) { <small class="tenue">{{ r.predeterminada.nombre }}</small> } } @else { <span class="tenue">Ninguna</span> }</td>
                <td class="ocultar-movil">@if (r.tipo.plazoDias) { {{ r.tipo.plazoDias }} días } @else { <span class="tenue">—</span> }</td>
                <td>
                  @if (!r.tipo.activo) { <span class="pastilla">Inactivo</span> }
                  @else if (pendientes(r); as n) { <span class="estado-tipo falta"><app-icono nombre="triangle-alert" [tam]="14" />{{ n }} por completar</span> }
                  @else { <span class="estado-tipo ok"><app-icono nombre="circle-check" [tam]="14" />Listo</span> }
                </td>
              </tr>
            } @empty {
              <tr><td colspan="5">@if (!cargando()) { <app-vacio icono="file-text" [titulo]="filtro() ? 'Nada coincide con la búsqueda' : 'Sin tipos documentales'" /> }</td></tr>
            }
          </tbody>
        </table>
      </div>
    </section>

    <dialog #dlg aria-labelledby="tit-nuevo-tipo" style="max-width:560px">
      <form (ngSubmit)="crear()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-nuevo-tipo">Nuevo tipo documental</h2><p>Después elige sus datos propios y su plantilla en la ficha del tipo.</p></div>
          <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo pila">
          <label class="campo"><span>Nombre <em>*</em></span>
            <input name="nombre" maxlength="120" placeholder="Por ejemplo: Constancia" [ngModel]="nuevo().nombre" (ngModelChange)="nombreNuevo($event)" />
            @if (errores()['nombre']) { <small class="error-campo">{{ errores()['nombre'] }}</small> }</label>
          <label class="campo"><span>Para qué sirve</span>
            <input name="descripcion" maxlength="300" placeholder="Se muestra al elegir el tipo para redactar" [ngModel]="nuevo().descripcion" (ngModelChange)="poner('descripcion', $event)" /></label>
          <label class="campo"><span>Código</span>
            <input name="codigo" class="mono" maxlength="20" [ngModel]="nuevo().codigo" (ngModelChange)="poner('codigo', $event.toUpperCase())" />
            @if (errores()['codigo']) { <small class="error-campo">{{ errores()['codigo'] }}</small> } @else { <small class="ayuda">Se arma solo con el nombre; no se puede cambiar después.</small> }</label>
          @if (errores()['general']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] }}</div></div> }
        </div>
        <div class="dlg-pie"><button class="btn fantasma" type="button" (click)="dlg.close()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="guardando()"><app-icono nombre="plus" [tam]="16" />Crear y configurar</button></div>
      </form>
    </dialog>
  `,
})
export class TiposDocumentales extends BaseTipos {
  private readonly router = inject(Router);
  protected readonly dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  protected readonly filtro = signal('');
  protected readonly nuevo = signal({ nombre: '', descripcion: '', codigo: '', codigoManual: false });
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly guardando = signal(false);
  protected readonly visibles = computed(() => {
    const q = this.filtro().trim().toLowerCase();
    return this.tipos()
      .filter((t) => !q || t.nombre.toLowerCase().includes(q) || t.codigo.toLowerCase().includes(q))
      .sort((a, b) => Number(b.activo) - Number(a.activo) || a.orden - b.orden || a.nombre.localeCompare(b.nombre))
      .map((t) => this.resumen(t));
  });

  constructor() {
    super();
    void this.cargarTodo();
  }

  protected pendientes(r: Resumen): number { return this.revisar(r).filter((x) => !x.ok && !x.opcional).length; }
  protected abrir(codigo: string): void { void this.router.navigate(['/tipos-documentales', codigo]); }

  protected abrirNuevo(): void {
    this.nuevo.set({ nombre: '', descripcion: '', codigo: '', codigoManual: false });
    this.errores.set({});
    this.dlg().nativeElement.showModal();
  }

  protected nombreNuevo(v: string): void {
    this.nuevo.update((n) => ({ ...n, nombre: v, codigo: n.codigoManual ? n.codigo : CLAVE(v) }));
    this.errores.update((e) => ({ ...e, nombre: '' }));
  }

  protected poner(k: 'descripcion' | 'codigo', v: string): void {
    this.nuevo.update((n) => ({ ...n, [k]: v, ...(k === 'codigo' ? { codigoManual: true } : {}) }));
  }

  protected async crear(): Promise<void> {
    const n = this.nuevo();
    const e: Record<string, string> = {};
    if (!n.nombre.trim()) e['nombre'] = 'Escriba el nombre del tipo.';
    if (!n.codigo.trim()) e['codigo'] = 'Escriba un código.';
    else if (this.tipos().some((t) => t.codigo.toUpperCase() === n.codigo.trim().toUpperCase())) e['codigo'] = 'Ya hay un tipo con ese código.';
    this.errores.set(e);
    if (Object.keys(e).length) return;
    this.guardando.set(true);
    try {
      const orden = Math.max(0, ...this.tipos().map((t) => t.orden)) + 10;
      await firstValueFrom(this.http.post('/api/catalogos/tipo_documental', { codigo: n.codigo.trim(), nombre: n.nombre.trim(), descripcion: n.descripcion.trim() || null,
        color: null, orden, activo: true, plazoDias: null }));
      this.catalogos.invalidar('tipo_documental');
      this.dlg().nativeElement.close();
      this.avisos.ok('Tipo documental creado. Ahora defina su plantilla.');
      void this.router.navigate(['/tipos-documentales', n.codigo.trim()], { queryParams: { pestana: 'plantillas' } });
    } catch (err) {
      const c = erroresCampo(err);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(err) });
    } finally {
      this.guardando.set(false);
    }
  }
}

/** Ficha de un tipo documental: datos generales, datos propios, plantillas y accesos, en pestañas. */
@Component({
  selector: 'app-tipo-documental',
  imports: [FormsModule, RouterLink, Icono, Vacio, CamposTipoDocumental, AccesosTipo],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .revision { list-style: none; margin: 0; padding: 0; display: grid; gap: .35rem; }
    .revision li { display: flex; align-items: center; gap: .5rem; font-size: .9rem; }
    .revision li.ok { color: var(--texto-tenue); }
    .revision li.falta app-icono { color: var(--aviso-texto, #8a5a00); }
    .revision li.ok app-icono { color: var(--ok, #127a3f); }
    .revision button { padding: 0; border: 0; background: none; color: var(--azul); cursor: pointer; font: inherit; text-decoration: underline; }
    .pestanas-ficha { margin: 1rem 0; }
    .plantilla-fila { display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: .6rem; align-items: center; padding: .65rem 0; border-bottom: 1px solid var(--borde, #e2e7f0); }
    .plantilla-fila:last-child { border-bottom: 0; }
    .plantilla-fila p { margin: .15rem 0 0; font-size: .83rem; }
    @media (max-width: 720px) { .plantilla-fila { grid-template-columns: 1fr; } }
  `,
  template: `
    @if (r(); as r) {
      <div class="pagina-cab">
        <div>
          <a class="btn fantasma chico" routerLink="/tipos-documentales" style="margin-left:-.6rem"><app-icono nombre="arrow-left" [tam]="14" />Tipos documentales</a>
          <div class="ceja"><span class="mono">{{ r.tipo.codigo }}</span>@if (!r.tipo.activo) { · inactivo }</div>
          <h1>{{ r.tipo.nombre }}</h1>
          @if (r.tipo.descripcion) { <p>{{ r.tipo.descripcion }}</p> }
        </div>
      </div>

      @if (faltan().length) {
        <section class="tarjeta" aria-labelledby="tit-revision">
          <div class="tarjeta-cab"><div><h2 id="tit-revision">Para dejarlo listo</h2><p>Así quien redacta o registra este tipo lo encuentra y lo llena sin dudas.</p></div></div>
          <ul class="revision">
            @for (x of revision(); track x.clave) {
              <li [class.ok]="x.ok" [class.falta]="!x.ok"><app-icono [nombre]="x.ok ? 'circle-check' : x.opcional ? 'info' : 'triangle-alert'" [tam]="16" />
                <span>{{ x.texto }}@if (x.opcional && !x.ok) { <span class="tenue"> (recomendado)</span> }</span>
                @if (!x.ok) { <button type="button" (click)="ir(x.pestana)">Completar</button> }</li>
            }
          </ul>
        </section>
      }

      <div class="pestanas pestanas-ficha" role="tablist" aria-label="Secciones del tipo documental">
        @for (p of pestanas; track p.v) {
          <button type="button" role="tab" [attr.aria-selected]="pestana() === p.v" [attr.aria-pressed]="pestana() === p.v" (click)="ir(p.v)">
            {{ p.t }}@if (p.v === 'datos' && r.datos) { <span class="tenue"> · {{ r.datos }}</span> }@if (p.v === 'plantillas' && r.activas) { <span class="tenue"> · {{ r.activas }}</span> }</button>
        }
      </div>

      @switch (pestana()) {
        @case ('general') {
          <section class="tarjeta" role="tabpanel">
            <div class="tarjeta-cab"><div><h2>Datos generales</h2><p>Lo que ve quien elige el tipo al redactar o registrar.</p></div></div>
            <form class="rejilla-campos" (ngSubmit)="guardarGeneral()" novalidate>
              <label class="campo"><span>Nombre <em>*</em></span>
                <input name="nombre" maxlength="120" [disabled]="!gestionaTipos()" [ngModel]="g().nombre" (ngModelChange)="ponerG('nombre', $event)" />
                @if (erroresG()['nombre']) { <small class="error-campo">{{ erroresG()['nombre'] }}</small> }</label>
              <label class="campo"><span>Plazo de atención (días hábiles)</span>
                <input name="plazo" type="number" min="1" max="365" placeholder="Sin plazo sugerido" [disabled]="!gestionaTipos()" [ngModel]="g().plazoDias" (ngModelChange)="ponerG('plazoDias', $event)" />
                <small class="ayuda">Se propone como plazo cuando un documento de este tipo se distribuye para trámite.</small></label>
              <label class="campo" style="grid-column:1/-1"><span>Para qué sirve</span>
                <input name="descripcion" maxlength="300" placeholder="Por ejemplo: Comunicación formal dirigida a otra institución" [disabled]="!gestionaTipos()" [ngModel]="g().descripcion" (ngModelChange)="ponerG('descripcion', $event)" />
                <small class="ayuda">Aparece bajo el nombre al elegir el tipo en «Nuevo documento».</small></label>
              <label class="campo"><span>Orden</span>
                <input name="orden" type="number" [disabled]="!gestionaTipos()" [ngModel]="g().orden" (ngModelChange)="ponerG('orden', $event)" /></label>
              <label class="interruptor" style="align-self:end">Activo (se ofrece al redactar y registrar)
                <input type="checkbox" name="activo" [disabled]="!gestionaTipos()" [ngModel]="g().activo" (ngModelChange)="ponerG('activo', $event)" /></label>
              @if (erroresG()['general']) { <div class="aviso-banda error pequeno" role="alert" style="grid-column:1/-1"><app-icono nombre="circle-alert" /><div>{{ erroresG()['general'] }}</div></div> }
              @if (gestionaTipos()) {
                <div class="fila-btn" style="grid-column:1/-1"><button class="btn" type="submit" [disabled]="guardando() || !cambioG()"><app-icono nombre="save" [tam]="16" />Guardar</button></div>
              } @else { <p class="tenue pequeno" style="grid-column:1/-1">Solo quien gestiona catálogos puede cambiar estos datos.</p> }
            </form>
          </section>
        }
        @case ('datos') {
          <div class="aviso-banda info pequeno" style="margin-bottom:1rem"><app-icono nombre="info" />
            <div>Estos datos se piden al <b>registrar</b> y al <b>redactar</b> un {{ r.tipo.nombre.toLowerCase() }}, se ven en su ficha y sirven en «Buscar por datos del tipo».
              En la plantilla se ubican con su variable entre llaves dobles.</div></div>
          <app-campos-tipo-documental [tipoFijo]="r.tipo.codigo" (cambio)="campos.set($event)" />
        }
        @case ('plantillas') {
          <section class="tarjeta" role="tabpanel">
            <div class="tarjeta-cab"><div><h2>Plantillas</h2><p>Con qué modelo se redacta. Con una sola, o con una predeterminada, al elegir el tipo se abre directo.</p></div>
              @if (gestionaPlantillas()) {
                <div class="fila-btn"><a class="btn" [routerLink]="['/plantillas']" [queryParams]="{ nueva: r.tipo.codigo }"><app-icono nombre="plus" [tam]="16" />Nueva plantilla</a></div>
              }</div>
            @for (p of r.plantillas; track p.id) {
              <div class="plantilla-fila">
                <div><b>{{ p.nombre }}</b>
                  @if (p.predeterminada && p.activa) { <span class="pastilla ok">Predeterminada</span> }
                  @if (!p.activa) { <span class="pastilla">Inactiva</span> }
                  <p class="tenue">{{ p.descripcion ?? (p.soloCuerpo ? 'Formulario: datos, remitentes y cuerpo' : p.word ? 'Documento completo en Word' : 'Texto') }}@if (p.requiereFirma) { · firma digital }@if (p.campos?.length) { · {{ p.campos!.length }} dato(s) extra }</p></div>
                @if (gestionaPlantillas()) {
                  <div class="fila-btn">
                    @if (p.activa && !p.predeterminada && r.activas > 1) {
                      <button class="btn sec chico" type="button" [disabled]="marcando()" (click)="hacerPredeterminada(p)"><app-icono nombre="check" [tam]="14" />Hacer predeterminada</button>
                    }
                    <a class="btn sec chico" [routerLink]="['/plantillas']" [queryParams]="{ editar: p.id }"><app-icono nombre="pen-line" [tam]="14" />Editar</a>
                  </div>
                }
              </div>
            } @empty {
              <app-vacio icono="file-text" titulo="Sin plantillas" [texto]="'Sin plantilla, un ' + r.tipo.nombre.toLowerCase() + ' solo se puede redactar en blanco. Cree una: puede partir del modelo sugerido o de un oficio en Word.'" />
            }
            @if (r.activas > 1 && !r.predeterminada) {
              <div class="aviso-banda aviso pequeno" style="margin-top:.6rem"><app-icono nombre="triangle-alert" />
                <div>Hay {{ r.activas }} plantillas activas y ninguna es la predeterminada: quien redacta tiene que escoger cada vez. Use «Hacer predeterminada» en la que más se usa.</div></div>
            }
          </section>
        }
        @case ('accesos') {
          @if (gestionaAccesos()) { <app-accesos-tipo [tipoFijo]="r.tipo.codigo" /> }
          @else { <section class="tarjeta"><p class="tenue">Solo quien gestiona accesos o roles puede ver y cambiar los accesos por tipo documental.</p></section> }
        }
      }
    } @else if (!cargando()) {
      <section class="tarjeta vacio grande"><span class="ico-c error"><app-icono nombre="file-text" [tam]="26" /></span><h1>No existe el tipo documental «{{ codigo() }}»</h1>
        <a class="btn" routerLink="/tipos-documentales">Ver los tipos documentales</a></section>
    }
  `,
})
export class TipoDocumental extends BaseTipos {
  readonly codigo = input.required<string>();
  private readonly ruta = inject(ActivatedRoute);
  private readonly router = inject(Router);
  protected readonly pestanas: { v: Pestana; t: string }[] = [
    { v: 'general', t: 'General' }, { v: 'datos', t: 'Datos propios' }, { v: 'plantillas', t: 'Plantillas' }, { v: 'accesos', t: 'Accesos' },
  ];
  protected readonly pestana = signal<Pestana>((this.ruta.snapshot.queryParamMap.get('pestana') as Pestana) || 'general');
  protected readonly r = computed(() => {
    const t = this.tipos().find((x) => x.codigo === this.codigo());
    return t ? this.resumen(t) : null;
  });
  protected readonly revision = computed(() => (this.r() ? this.revisar(this.r()!) : []));
  protected readonly faltan = computed(() => this.revision().filter((x) => !x.ok));
  protected readonly g = signal<General>({ nombre: '', descripcion: '', plazoDias: null, orden: 0, activo: true });
  protected readonly erroresG = signal<Record<string, string>>({});
  protected readonly guardando = signal(false);
  protected readonly marcando = signal(false);
  protected readonly cambioG = computed(() => {
    const t = this.r()?.tipo, g = this.g();
    return !!t && (g.nombre !== t.nombre || (g.descripcion || null) !== (t.descripcion || null) || (g.plazoDias || null) !== (t.plazoDias || null)
      || Number(g.orden) !== t.orden || g.activo !== t.activo);
  });

  constructor() {
    super();
    void this.cargarTodo();
    effect(() => {
      const t = this.r()?.tipo;
      if (t) this.g.set({ nombre: t.nombre, descripcion: t.descripcion ?? '', plazoDias: t.plazoDias ?? null, orden: t.orden, activo: t.activo });
    });
  }

  protected ir(p: Pestana): void {
    // Al volver de los datos propios, el resumen refleja lo que se cambió allí.
    if (this.pestana() === 'datos' && p !== 'datos') void this.metadatos.todos().then((c) => this.campos.set(c)).catch(() => undefined);
    this.pestana.set(p);
    void this.router.navigate([], { relativeTo: this.ruta, queryParams: { pestana: p === 'general' ? null : p }, replaceUrl: true });
  }

  /** Deja esta plantilla como la que se abre directo al elegir el tipo (las demás dejan de serlo). */
  protected async hacerPredeterminada(p: Plantilla): Promise<void> {
    this.marcando.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/plantillas/${p.id}/predeterminada`, {}));
      this.plantillas.update((l) => l.map((x) => (x.tipoDocumental === p.tipoDocumental ? { ...x, predeterminada: x.id === p.id } : x)));
      this.avisos.ok(`«${p.nombre}» es ahora la plantilla predeterminada.`);
    } catch (err) {
      this.avisos.error(mensajeError(err));
    } finally {
      this.marcando.set(false);
    }
  }

  protected ponerG<K extends keyof General>(k: K, v: General[K]): void {
    this.g.update((g) => ({ ...g, [k]: v }));
    this.erroresG.update((e) => ({ ...e, [k]: '' }));
  }

  protected async guardarGeneral(): Promise<void> {
    const t = this.r()?.tipo, g = this.g();
    if (!t) return;
    if (!g.nombre.trim()) { this.erroresG.set({ nombre: 'Escriba el nombre del tipo.' }); return; }
    this.guardando.set(true);
    try {
      await firstValueFrom(this.http.put(`/api/catalogos/tipo_documental/${t.id}`, { codigo: t.codigo, nombre: g.nombre.trim(), descripcion: g.descripcion.trim() || null,
        color: t.color, orden: Number(g.orden ?? 0), activo: g.activo, plazoDias: g.plazoDias ? Number(g.plazoDias) : null }));
      this.catalogos.invalidar('tipo_documental');
      this.tipos.update((l) => l.map((x) => (x.id === t.id ? { ...x, nombre: g.nombre.trim(), descripcion: g.descripcion.trim() || null, plazoDias: g.plazoDias ? Number(g.plazoDias) : null,
        orden: Number(g.orden ?? 0), activo: g.activo } : x)));
      this.avisos.ok('Tipo documental guardado.');
    } catch (err) {
      const c = erroresCampo(err);
      this.erroresG.set(Object.keys(c).length ? c : { general: mensajeError(err) });
    } finally {
      this.guardando.set(false);
    }
  }
}
