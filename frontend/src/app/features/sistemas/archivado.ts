import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, inject, signal, viewChild, computed } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { OpcionSerie, SeriesService } from '@core/archivo';
import { CatalogosService, OpcionExpediente } from '@core/documentos';
import { OpcionesProductor, ProductorService } from '@core/estructura';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { ElementoCatalogo, Unidad } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Selector } from '@shared/selector';
import { FuentesService, opcionDe, listaComas, unirComas } from '@core/fuentes';

type Modo = 'Ninguno' | 'Fijo' | 'PorClave';
type TipoMetadato = 'Texto' | 'Numero' | 'Fecha' | 'Lista';
interface Campo { clave: string; nombre: string; tipo: TipoMetadato; obligatorio: boolean; opciones: string | null; patron: string | null; ayuda?: string | null; }
interface Perfil {
  activo: boolean; tipoDocumental: string | null; tiposPermitidos: string | null; nivelAcceso: string; nivelFijo: boolean; serie: string | null; seriesPermitidas: string | null;
  areaProductoraId: string | null; procesoProductorId: string | null; unidadId: string | null; productorFijo: boolean; modoExpediente: Modo; expedienteFijoId: string | null;
  serieExpediente: string | null; permitirCierre: boolean; permitirVersiones: boolean; metadatos: Campo[];
}
interface Recepcion {
  id: string; referencia: string; estado: 'Archivado' | 'NuevaVersion' | 'Duplicado' | 'Rechazado'; documentoId: string | null; codigoDocumento: string | null;
  codigoExpediente: string | null; nombreArchivo: string | null; tamano: number; errores: string | null; ip: string | null; milisegundos: number; recibidoEn: string;
}
const NOMBRE_ESTADO: Record<Recepcion['estado'], string> = { Archivado: 'Archivado', NuevaVersion: 'Versión nueva', Duplicado: 'Duplicado', Rechazado: 'Rechazado' };
const CLASE_ESTADO: Record<Recepcion['estado'], string> = { Archivado: 'ok', NuevaVersion: 'info', Duplicado: '', Rechazado: 'error' };

const PERFIL_NUEVO: Perfil = {
  activo: true, tipoDocumental: null, tiposPermitidos: null, nivelAcceso: 'INT', nivelFijo: true, serie: null, seriesPermitidas: null, areaProductoraId: null,
  procesoProductorId: null, unidadId: null, productorFijo: true, modoExpediente: 'Ninguno', expedienteFijoId: null, serieExpediente: null, permitirCierre: true,
  permitirVersiones: true, metadatos: [],
};

/**
 * Archivado automático de un sistema conectado: perfil (valores por defecto, permitidos y fijos; cómo agrupa en expedientes;
 * metadatos propios) y el registro de cada envío. Con el perfil activo, lo que el sistema envía se archiva sin intervención.
 */
@Component({
  selector: 'app-archivado-sistema',
  imports: [FormsModule, RouterLink, Icono, FechaPipe, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .metadato { display: grid; grid-template-columns: minmax(0,1fr) minmax(0,1.3fr) 120px auto auto; gap: 8px; align-items: end; padding: .6rem; border: 1px solid var(--borde-suave); border-radius: var(--r-md); }
    .metadato .ancho { grid-column: 1 / -1; display: grid; grid-template-columns: minmax(0,1fr) minmax(0,1fr); gap: 8px; }
    .interruptor { justify-content: flex-start; gap: 10px; }
    pre.ejemplo { margin: 0; padding: .8rem; border-radius: var(--r-md); background: var(--niebla); border: 1px solid var(--borde-suave); font-family: var(--mono); font-size: .74rem; overflow: auto; white-space: pre; }
    @media (max-width: 760px) { .metadato, .metadato .ancho { grid-template-columns: minmax(0,1fr); } }
  `,
  template: `
    <dialog #dlg aria-labelledby="tit-archivado" class="ancho">
      <div class="dlg-cab"><div><h2 id="tit-archivado">Archivado automático · {{ nombre() }}</h2>
        <p>Lo que este sistema envía a la API se archiva solo: se valida contra este perfil, se ubica en su expediente, se folia, se cifra y queda en la bitácora.</p></div>
        <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
      <div class="dlg-cuerpo">
        <div class="pestanas" role="tablist" aria-label="Secciones">
          <button type="button" role="tab" [attr.aria-selected]="pestana() === 'perfil'" (click)="pestana.set('perfil')"><app-icono nombre="sliders-horizontal" [tam]="15" />Perfil</button>
          <button type="button" role="tab" [attr.aria-selected]="pestana() === 'recepciones'" (click)="verRecepciones()"><app-icono nombre="inbox" [tam]="15" />Recepciones</button>
          <button type="button" role="tab" [attr.aria-selected]="pestana() === 'integrar'" (click)="pestana.set('integrar')"><app-icono nombre="file-text" [tam]="15" />Cómo integrarlo</button>
        </div>

        @if (pestana() === 'perfil' && p(); as f) {
          <form id="form-archivado" (ngSubmit)="guardar()" novalidate class="pila" style="gap:14px">
            <label class="interruptor"><input type="checkbox" name="activo" [ngModel]="f.activo" (ngModelChange)="campo('activo', $event)" /><span>Archivado automático activo</span></label>
            <fieldset class="grupo-campos"><legend>Clasificación</legend>
              <div class="rejilla-campos">
                <label class="campo"><span>Tipo documental por defecto</span>
                  <select name="tipo" [ngModel]="f.tipoDocumental ?? ''" (ngModelChange)="campo('tipoDocumental', $event || null)"><option value="">El sistema lo envía</option>
                    @for (t of tipos(); track t.codigo) { <option [value]="t.codigo">{{ t.nombre }}</option> }</select></label>
                <label class="campo"><span>Tipos permitidos</span><app-selector name="tipos" multiple [opciones]="optTipos()" placeholder="Todos (elija para limitar)"
                  [ngModel]="tiposPermitidos()" (ngModelChange)="campo('tiposPermitidos', unirComas($event))" /></label>
                <label class="campo"><span>Nivel de acceso</span>
                  <select name="nivel" [ngModel]="f.nivelAcceso" (ngModelChange)="campo('nivelAcceso', $event)">@for (n of niveles(); track n.codigo) { <option [value]="n.codigo">{{ n.nombre }}</option> }</select></label>
                <label class="interruptor" style="align-self:end"><input type="checkbox" name="nivelFijo" [ngModel]="f.nivelFijo" (ngModelChange)="campo('nivelFijo', $event)" /><span>El sistema no puede cambiarlo</span></label>
                <label class="campo"><span>Serie por defecto</span>
                  <app-selector name="serie" [opciones]="optSeries()" placeholder="El sistema la envía"
                    [ngModel]="f.serie ?? ''" (ngModelChange)="campo('serie', $event || null)" /></label>
                <label class="campo"><span>Series permitidas</span><app-selector name="seriesP" multiple [opciones]="optSeries()" placeholder="Todas (elija para limitar)"
                  [ngModel]="seriesPermitidas()" (ngModelChange)="campo('seriesPermitidas', unirComas($event))" /></label>
              </div>
            </fieldset>
            <fieldset class="grupo-campos"><legend>Productor</legend>
              <div class="rejilla-campos">
                <label class="campo"><span>Área productora</span>
                  <app-selector name="area" [opciones]="optAreas()" placeholder="El sistema la envía"
                    [ngModel]="f.areaProductoraId ?? ''" (ngModelChange)="campo('areaProductoraId', $event || null)" /></label>
                <label class="campo"><span>Proceso productor</span>
                  <app-selector name="proceso" [opciones]="optProcesos()" placeholder="Ninguno"
                    [ngModel]="f.procesoProductorId ?? ''" (ngModelChange)="campo('procesoProductorId', $event || null)" /></label>
                <label class="campo"><span>Unidad</span>
                  <app-selector name="unidad" [opciones]="optUnidades()" placeholder="La de la cuenta de servicio"
                    [ngModel]="f.unidadId ?? ''" (ngModelChange)="campo('unidadId', $event || null)" /></label>
                <label class="interruptor" style="align-self:end"><input type="checkbox" name="prodFijo" [ngModel]="f.productorFijo" (ngModelChange)="campo('productorFijo', $event)" /><span>Área y proceso fijos</span></label>
              </div>
            </fieldset>
            <fieldset class="grupo-campos"><legend>Expedientes</legend>
              <div class="rejilla-campos">
                <label class="campo"><span>Cómo se agrupan</span>
                  <select name="modo" [ngModel]="f.modoExpediente" (ngModelChange)="campo('modoExpediente', $event)">
                    <option value="Ninguno">Documentos sueltos</option><option value="PorClave">Un expediente por trámite (clave)</option><option value="Fijo">Un expediente fijo</option></select></label>
                @if (f.modoExpediente === 'PorClave') {
                  <label class="campo"><span>Serie de los expedientes que se abren</span>
                    <app-selector name="serieExp" [opciones]="optSeries()" placeholder="La serie por defecto"
                      [ngModel]="f.serieExpediente ?? ''" (ngModelChange)="campo('serieExpediente', $event || null)" /></label>
                }
                @if (f.modoExpediente === 'Fijo') {
                  <label class="campo"><span>Expediente</span>
                    <app-selector name="expFijo" [fuente]="expAbiertos" placeholder="Busque el expediente por código o título"
                      [ngModel]="f.expedienteFijoId ?? ''" (ngModelChange)="campo('expedienteFijoId', $event || null)" [invalido]="!!errores()['expedienteFijoId']" />
                    @if (errores()['expedienteFijoId']) { <small class="error-campo">{{ errores()['expedienteFijoId'] }}</small> }</label>
                }
              </div>
              <div class="fila-btn">
                <label class="interruptor"><input type="checkbox" name="cierre" [ngModel]="f.permitirCierre" (ngModelChange)="campo('permitirCierre', $event)" /><span>El sistema puede cerrar el expediente</span></label>
                <label class="interruptor"><input type="checkbox" name="versiones" [ngModel]="f.permitirVersiones" (ngModelChange)="campo('permitirVersiones', $event)" /><span>Misma referencia con otro archivo = versión nueva</span></label>
              </div>
            </fieldset>
            <fieldset class="grupo-campos"><legend>Metadatos propios del sistema</legend>
              <p class="pequeno tenue">Datos que el sistema debe enviar con cada documento (número de trámite, identificación…). Se guardan con el documento y se pueden consultar por API.</p>
              @for (m of f.metadatos; track $index; let i = $index) {
                <div class="metadato">
                  <label class="campo"><span>Clave</span><input [name]="'mc' + i" class="mono" maxlength="60" [ngModel]="m.clave" (ngModelChange)="meta(i, 'clave', $event)" /></label>
                  <label class="campo"><span>Nombre</span><input [name]="'mn' + i" maxlength="120" [ngModel]="m.nombre" (ngModelChange)="meta(i, 'nombre', $event)" /></label>
                  <label class="campo"><span>Tipo</span>
                    <select [name]="'mt' + i" [ngModel]="m.tipo" (ngModelChange)="meta(i, 'tipo', $event)"><option value="Texto">Texto</option><option value="Numero">Número</option><option value="Fecha">Fecha</option><option value="Lista">Lista</option></select></label>
                  <label class="interruptor"><input type="checkbox" [name]="'mo' + i" [ngModel]="m.obligatorio" (ngModelChange)="meta(i, 'obligatorio', $event)" /><span>Obligatorio</span></label>
                  <button type="button" class="btn fantasma chico" (click)="quitarMeta(i)" [attr.aria-label]="'Quitar el metadato ' + (m.nombre || i + 1)"><app-icono nombre="trash-2" [tam]="14" /></button>
                  <div class="ancho">
                    @if (m.tipo === 'Lista') { <label class="campo"><span>Opciones (separadas por coma)</span><input [name]="'mop' + i" [ngModel]="m.opciones ?? ''" (ngModelChange)="meta(i, 'opciones', $event)" /></label> }
                    @if (m.tipo === 'Texto') { <label class="campo"><span>Formato (expresión regular, opcional)</span><input [name]="'mp' + i" class="mono" placeholder="^T-\\d+$" [ngModel]="m.patron ?? ''" (ngModelChange)="meta(i, 'patron', $event)" /></label> }
                  </div>
                </div>
              }
              <button type="button" class="btn sec chico" (click)="agregarMeta()"><app-icono nombre="plus" [tam]="14" />Agregar metadato</button>
            </fieldset>
            @if (errorGeneral()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errorGeneral() }}</div></div> }
          </form>
        }

        @if (pestana() === 'recepciones') {
          <div class="fila-entre"><p class="pequeno tenue">Últimos 200 envíos. Los rechazados explican qué faltó.</p>
            <button class="btn sec chico" type="button" (click)="verRecepciones()"><app-icono nombre="refresh-cw" [tam]="14" />Actualizar</button></div>
          <div class="tabla-envoltura"><table class="tabla">
            <thead><tr><th>Referencia</th><th>Resultado</th><th>Documento</th><th>Archivo</th><th>Recibido</th></tr></thead>
            <tbody>
              @for (r of recepciones(); track r.id) {
                <tr><td class="mono">{{ r.referencia }}</td>
                  <td><span [class]="'pastilla ' + claseEstado(r.estado)">{{ nombreEstado(r.estado) }}</span>@if (r.errores) { <br /><small class="tenue">{{ r.errores }}</small> }</td>
                  <td>@if (r.documentoId) { <a [routerLink]="['/documentos', r.documentoId]" (click)="dlg.close()" class="mono nowrap">{{ r.codigoDocumento }}</a> } @else { — }
                    @if (r.codigoExpediente) { <br /><small class="tenue mono nowrap">{{ r.codigoExpediente }}</small> }</td>
                  <td class="pequeno">{{ r.nombreArchivo ?? '—' }}<br /><small class="tenue">{{ kb(r.tamano) }} · {{ r.milisegundos }} ms</small></td>
                  <td class="pequeno">{{ r.recibidoEn | fecha }}<br /><small class="tenue mono">{{ r.ip }}</small></td></tr>
              } @empty { <tr><td colspan="5" class="tenue">Este sistema todavía no ha enviado documentos.</td></tr> }
            </tbody>
          </table></div>
        }

        @if (pestana() === 'integrar') {
          <p class="pequeno">El sistema usa su clave de API (cabecera <code>X-Api-Key</code>). Primero consulta qué debe enviar y luego envía cada documento:</p>
          <pre class="ejemplo">GET {{ origen }}/api/archivo-automatico/esquema
X-Api-Key: sgdi_…

POST {{ origen }}/api/archivo-automatico/documentos
X-Api-Key: sgdi_…
Content-Type: multipart/form-data
  archivo = (el PDF u otro archivo)
  datos   = {{ ejemploJson }}</pre>
          <p class="pequeno tenue">También acepta JSON con <code>archivoBase64</code> y <code>nombreArchivo</code>. La referencia hace idempotente el envío: reenviar no duplica. La respuesta trae el código del documento, su folio y el expediente; con <code>GET /api/archivo-automatico/documentos/&#123;referencia&#125;</code> se consulta después. Para enterarse de lo que pasa luego (firma, cierre, disposición) use los webhooks del sistema.</p>
        }
      </div>
      <div class="dlg-pie">
        <button class="btn sec" type="button" (click)="dlg.close()">Cerrar</button>
        @if (pestana() === 'perfil') { <button class="btn" type="submit" form="form-archivado" [disabled]="guardando()"><app-icono nombre="save" [tam]="16" />Guardar perfil</button> }
      </div>
    </dialog>
  `,
})
export class ArchivadoSistema {
  protected readonly expAbiertos = inject(FuentesService).expedientes({ estado: 'Abierto' });
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly catalogos = inject(CatalogosService);
  private readonly seriesSrv = inject(SeriesService);
  private readonly productorSrv = inject(ProductorService);
  private readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');
  protected readonly origen = location.origin;
  protected readonly ejemploJson = '{ "referencia": "SOL-2026-118", "titulo": "Solicitud de patente", "expediente": { "clave": "T-118", "titulo": "Trámite T-118", "cerrar": false }, "metadatos": { "numero_tramite": "T-118" } }';

  protected readonly id = signal('');
  protected readonly nombre = signal('');
  protected readonly pestana = signal<'perfil' | 'recepciones' | 'integrar'>('perfil');
  protected readonly p = signal<Perfil | null>(null);
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly niveles = signal<ElementoCatalogo[]>([]);
  protected readonly series = signal<OpcionSerie[]>([]);
  protected readonly productor = signal<OpcionesProductor | null>(null);
  protected readonly unidades = signal<Unidad[]>([]);
  protected readonly optSeries = computed(() => this.series().map(opcionDe.serie));
  protected readonly optTipos = computed(() => this.tipos().map(opcionDe.catalogo));
  protected readonly optAreas = computed(() => (this.productor()?.areas ?? []).map(opcionDe.nodo));
  protected readonly optProcesos = computed(() => (this.productor()?.procesos ?? []).map(opcionDe.nodo));
  protected readonly optUnidades = computed(() => this.unidades().map(opcionDe.unidad));
  protected readonly seriesPermitidas = computed(() => listaComas(this.p()?.seriesPermitidas));
  protected readonly tiposPermitidos = computed(() => listaComas(this.p()?.tiposPermitidos));
  protected readonly unirComas = unirComas;
  protected readonly expedientes = signal<OpcionExpediente[]>([]);
  protected readonly recepciones = signal<Recepcion[]>([]);
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly errorGeneral = signal('');
  protected readonly guardando = signal(false);

  protected nombreEstado = (e: Recepcion['estado']) => NOMBRE_ESTADO[e];
  protected claseEstado = (e: Recepcion['estado']) => CLASE_ESTADO[e];
  protected kb = (b: number) => (b < 1024 ? `${b} B` : `${(b / 1024).toLocaleString('es-CR', { maximumFractionDigits: 1 })} KB`);

  async abrir(id: string, nombre: string): Promise<void> {
    this.id.set(id); this.nombre.set(nombre); this.pestana.set('perfil'); this.errores.set({}); this.errorGeneral.set('');
    this.p.set(null);
    this.dlg()?.nativeElement.showModal();
    try {
      const [r, tipos, niveles, series, prod, unidades, exps] = await Promise.all([
        firstValueFrom(this.http.get<{ configurado: boolean; perfil: Perfil | null }>(`/api/sistemas/${id}/archivado`)),
        this.catalogos.lista('tipo_documental'), this.catalogos.lista('nivel_acceso'), this.seriesSrv.lista(), this.productorSrv.cargar(),
        firstValueFrom(this.http.get<Unidad[]>('/api/unidades')), firstValueFrom(this.http.get<OpcionExpediente[]>('/api/expedientes/abiertos')).catch(() => []),
      ]);
      this.tipos.set(tipos.filter((t) => t.codigo !== 'IDX' && t.codigo !== 'VPU')); this.niveles.set(niveles); this.series.set(series);
      this.productor.set(prod); this.unidades.set(unidades.filter((u) => u.activa)); this.expedientes.set(exps);
      this.p.set(r.perfil ? { ...r.perfil, metadatos: r.perfil.metadatos ?? [] } : { ...PERFIL_NUEVO, areaProductoraId: prod.areaSugerida });
    } catch (e) {
      this.errorGeneral.set(mensajeError(e));
    }
  }

  protected campo<K extends keyof Perfil>(k: K, v: Perfil[K]): void {
    this.p.update((x) => (x ? { ...x, [k]: v } : x));
  }
  protected meta<K extends keyof Campo>(i: number, k: K, v: Campo[K]): void {
    this.p.update((x) => (x ? { ...x, metadatos: x.metadatos.map((m, j) => (j === i ? { ...m, [k]: v } : m)) } : x));
  }
  protected agregarMeta(): void {
    this.p.update((x) => (x ? { ...x, metadatos: [...x.metadatos, { clave: '', nombre: '', tipo: 'Texto', obligatorio: true, opciones: null, patron: null }] } : x));
  }
  protected quitarMeta(i: number): void {
    this.p.update((x) => (x ? { ...x, metadatos: x.metadatos.filter((_, j) => j !== i) } : x));
  }

  protected async guardar(): Promise<void> {
    const f = this.p();
    if (!f) return;
    this.guardando.set(true); this.errores.set({}); this.errorGeneral.set('');
    try {
      const r = await firstValueFrom(this.http.put<Perfil>(`/api/sistemas/${this.id()}/archivado`, {
        ...f, metadatos: f.metadatos.map((m) => ({ ...m, opciones: m.opciones || null, patron: m.patron || null })),
      }));
      this.p.set({ ...r, metadatos: r.metadatos ?? [] });
      this.avisos.ok(f.activo ? 'Perfil guardado: el sistema ya puede archivar automáticamente.' : 'Perfil guardado (inactivo).');
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(c);
      this.errorGeneral.set(Object.values(c)[0] ?? mensajeError(e));
    } finally {
      this.guardando.set(false);
    }
  }

  protected async verRecepciones(): Promise<void> {
    this.pestana.set('recepciones');
    try {
      this.recepciones.set(await firstValueFrom(this.http.get<Recepcion[]>(`/api/sistemas/${this.id()}/recepciones`)));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }
}
