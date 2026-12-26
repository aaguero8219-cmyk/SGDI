import { HttpClient, HttpEventType } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, computed, inject, input, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { OpcionSerie, SeriesService } from '@core/archivo';
import { CatalogosService, OpcionExpediente, tamanoLegible } from '@core/documentos';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { ElementoCatalogo } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Productor } from '@shared/productor';
import { ProductorService, seriesPorProductor } from '@core/estructura';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';
import { Visor } from '@shared/visor';
import { Selector } from '@shared/selector';
import { FuentesService, opcionDe, opcionesSeries } from '@core/fuentes';

import { preguntar } from '@shared/pregunta';
type EstadoLote = 'Abierto' | 'EnControl' | 'Cerrado' | 'Anulado';
type EstadoItem = 'Pendiente' | 'Aprobado' | 'Rechazado' | 'Registrado';
export interface LoteLista {
  id: string; codigo: string; descripcion: string; estado: EstadoLote; expediente: string | null; tipoDocumental: string; nivelAcceso: string;
  creador: string | null; creadoEn: string; items: number; pendientes: number; aprobados: number; rechazados: number;
}
export interface ItemLote {
  id: string; orden: number; titulo: string; fechaDocumento: string | null; nombreArchivo: string; tipoContenido: string; tamano: number; paginas: number | null;
  alertas: string | null; estado: EstadoItem; observacion: string | null; documentoId: string | null; huellaSha256: string;
  tipoDocumental?: string | null; asunto?: string | null; remitente?: string | null; palabrasClave?: string | null; sugeridoIa?: boolean;
  confianzaIa?: number | null; notaIa?: string | null; capturaId?: string | null; paginaDesde?: number | null; paginaHasta?: number | null;
}
type ModoSeparacion = 'Ia' | 'Unico' | 'HojaSeparadora' | 'CadaN';
type EstadoCaptura = 'Recibida' | 'Procesando' | 'Lista' | 'Error';
export interface Captura {
  id: string; origen: 'escaner' | 'pdf'; modo: ModoSeparacion; cadaN: number | null; estado: EstadoCaptura; paginas: number; paginasEnBlanco: number; documentos: number;
  usoIa: boolean; ocr: boolean; dispositivo: string | null; detalle: string | null; persona: string | null; creadoEn: string; terminadaEn: string | null;
}
export interface CapturasLote { capturas: Captura[]; esperandoEscaneo: boolean; ia: boolean; ocr: boolean; }
const NOMBRE_MODO: Record<ModoSeparacion, string> = { Ia: 'separación con IA', Unico: 'un solo documento', HojaSeparadora: 'hojas separadoras', CadaN: 'cada N páginas' };
export interface Lote {
  id: string; codigo: string; descripcion: string; estado: EstadoLote; expedienteId: string | null; expediente: string | null; tipoDocumental: string;
  nivelAcceso: string; serie: string | null; creadoPor: string; creador: string | null; controlador: string | null; creadoEn: string; cerradoEn: string | null;
  items: ItemLote[]; areaProductora?: string | null; procesoProductor?: string | null;
  copiaAutentica?: boolean; resolucionPpi?: number | null; modoColor?: string | null; escaner?: string | null;
}
const NOMBRE_ESTADO: Record<EstadoLote, string> = { Abierto: 'En carga', EnControl: 'En control de calidad', Cerrado: 'Cerrado', Anulado: 'Anulado' };
const CLASE_ESTADO: Record<EstadoLote, string> = { Abierto: '', EnControl: 'aviso', Cerrado: 'ok', Anulado: 'error' };

/** Lista de lotes de digitalización y alta de un lote nuevo. */
@Component({
  selector: 'app-digitalizacion',
  imports: [FormsModule, RouterLink, Icono, Vacio, Nivel, FechaPipe, Productor, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Producción documental</div><h1>Digitalización por lotes</h1>
        <p>Cargue muchos escaneos de una vez: se cifran al recibirlos, el sistema marca los sospechosos y otra persona hace el control de calidad antes de registrarlos.</p></div>
      @if (gestiona) { <button class="btn" type="button" (click)="abrir()"><app-icono nombre="plus" [tam]="16" />Nuevo lote</button> }
    </div>
    <div class="fila-btn" style="margin-bottom:1rem">
      @for (f of filtros; track f.valor) {
        <button class="btn chico" type="button" [class.sec]="filtro() !== f.valor" (click)="filtro.set(f.valor)">{{ f.nombre }}</button> }
    </div>
    <section class="tarjeta">
      <div class="tabla-envoltura">
        <table class="tabla">
          <thead><tr><th>Lote</th><th>Destino</th><th>Estado</th><th>Ítems</th><th>Creó</th></tr></thead>
          <tbody>
            @for (l of visibles(); track l.id) {
              <tr class="fila-click" [routerLink]="['/digitalizacion', l.id]">
                <td><b><a class="enlace-fila" [routerLink]="['/digitalizacion', l.id]">{{ l.descripcion }}</a></b><br /><small class="mono tenue">{{ l.codigo }}</small></td>
                <td>{{ l.expediente ?? 'Documentos sueltos' }}<br /><app-nivel [codigo]="l.nivelAcceso" /></td>
                <td><span [class]="'pastilla ' + clase(l.estado)">{{ nombre(l.estado) }}</span></td>
                <td>{{ l.items }}@if (l.estado === 'EnControl') { <br /><small class="tenue">{{ l.aprobados }} ✓ · {{ l.rechazados }} ✗ · {{ l.pendientes }} pend.</small> }</td>
                <td>{{ l.creador }}<br /><small class="tenue">{{ l.creadoEn | fecha }}</small></td>
              </tr>
            } @empty { <tr><td colspan="5"><app-vacio icono="scan-line" titulo="Sin lotes" texto="Los lotes de escaneo aparecerán aquí." /></td></tr> }
          </tbody>
        </table>
      </div>
    </section>

    <dialog #dlg aria-labelledby="tit-lote">
      <form (ngSubmit)="crear()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-lote">Nuevo lote</h2><p>Todos los archivos del lote comparten tipo, nivel de acceso y destino.</p></div>
          <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          <label class="campo"><span>Descripción <em>*</em></span>
            <input name="desc" maxlength="500" placeholder="Ej.: Correspondencia recibida marzo, caja 12" [ngModel]="descripcion()" (ngModelChange)="descripcion.set($event)" [attr.aria-invalid]="!!errores()['descripcion']" /></label>
          <label class="campo"><span>Expediente destino</span>
            <app-selector name="exp" [fuente]="expAbiertos" placeholder="Documentos sueltos"
              [ngModel]="expedienteId()" (ngModelChange)="expedienteId.set($event)" [invalido]="!!errores()['expedienteId']" />
            @if (errores()['expedienteId']) { <small class="error-campo">{{ errores()['expedienteId'] }}</small> }</label>
          @if (!expedienteId()) {
            <label class="campo"><span>Serie documental</span>
              <app-selector name="serie" [opciones]="optSeriesAgr()" placeholder="Sin serie" [ngModel]="serie()" (ngModelChange)="serie.set($event)" /></label>
          }
          <app-productor [heredado]="!!expedienteId()" [errores]="errores()" [area]="area()" (areaChange)="area.set($event)" [proceso]="proceso()" (procesoChange)="proceso.set($event)" />
          <div class="fila-form">
            <label class="campo"><span>Tipo documental <em>*</em></span>
              <select name="tipo" [ngModel]="tipo()" (ngModelChange)="tipo.set($event)" [attr.aria-invalid]="!!errores()['tipoDocumental']"><option value="">Elija…</option>
                @for (x of tipos(); track x.codigo) { <option [value]="x.codigo">{{ x.nombre }}</option> }</select></label>
            <label class="campo"><span>Nivel de acceso <em>*</em></span>
              <select name="nivel" [ngModel]="nivel()" (ngModelChange)="nivel.set($event)" [attr.aria-invalid]="!!errores()['nivelAcceso']"><option value="">Elija…</option>
                @for (x of niveles(); track x.codigo) { <option [value]="x.codigo">{{ x.nombre }}</option> }</select>
              @if (errores()['nivelAcceso']) { <small class="error-campo">{{ errores()['nivelAcceso'] }}</small> }</label>
          </div>
          <label class="interruptor"><input type="checkbox" name="autentica" [ngModel]="autentica()" (ngModelChange)="autentica.set($event)" />
            <span>Copia auténtica con valor legal: al cerrar el lote, cada documento recibe la certificación sellada de digitalización (NTN).</span></label>
          <div class="fila-form">
            <label class="campo"><span>Resolución (ppi)@if (autentica()) { <em>*</em> }</span><input type="number" name="ppi" min="75" max="2400" step="50" [ngModel]="ppi()" (ngModelChange)="ppi.set($event)" [attr.aria-invalid]="!!errores()['resolucionPpi']" />
              @if (errores()['resolucionPpi']) { <small class="error-campo">{{ errores()['resolucionPpi'] }}</small> } @else { <small class="ayuda">300 ppi o más; 600 para planos, fotos y documentos deteriorados.</small> }</label>
            <label class="campo"><span>Modo de color</span><select name="color" [ngModel]="color()" (ngModelChange)="color.set($event)">
              <option value="Color">Color</option><option value="Escala de grises">Escala de grises</option><option value="Blanco y negro">Blanco y negro</option></select></label>
            <label class="campo"><span>Escáner</span><input name="escaner" maxlength="120" placeholder="Marca y modelo" [ngModel]="escaner()" (ngModelChange)="escaner.set($event)" /></label>
          </div>
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="!descripcion().trim() || !tipo() || !nivel() || (autentica() && (ppi() ?? 0) < 300)"><app-icono nombre="plus" [tam]="16" />Crear lote</button></div>
      </form>
    </dialog>
  `,
})
export class Digitalizacion {
  protected readonly expAbiertos = inject(FuentesService).expedientes({ estado: 'Abierto' });
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly avisos = inject(NotificacionesService);
  private readonly catalogos = inject(CatalogosService);
  private readonly seriesSrv = inject(SeriesService);
  protected readonly gestiona = inject(SesionService).tiene('digitalizacion.gestionar');
  protected readonly nombre = (e: EstadoLote) => NOMBRE_ESTADO[e];
  protected readonly clase = (e: EstadoLote) => CLASE_ESTADO[e];
  protected readonly filtros = [{ valor: 'activos', nombre: 'Activos' }, { valor: 'EnControl', nombre: 'En control' }, { valor: 'Cerrado', nombre: 'Cerrados' }, { valor: 'todos', nombre: 'Todos' }];
  protected readonly filtro = signal('activos');
  protected readonly lotes = signal<LoteLista[]>([]);
  protected readonly visibles = computed(() => {
    const f = this.filtro();
    return this.lotes().filter((l) => f === 'todos' || (f === 'activos' ? l.estado === 'Abierto' || l.estado === 'EnControl' : l.estado === f));
  });
  protected readonly descripcion = signal('');
  protected readonly expedienteId = signal('');
  protected readonly serie = signal('');
  protected readonly area = signal('');
  protected readonly proceso = signal('');
  protected readonly tipo = signal('');
  protected readonly nivel = signal('');
  protected readonly autentica = signal(false);
  protected readonly ppi = signal<number | null>(300);
  protected readonly color = signal('Color');
  protected readonly escaner = signal('');
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly expedientes = signal<OpcionExpediente[]>([]);
  protected readonly series = signal<OpcionSerie[]>([]);
  private readonly productorSrv = inject(ProductorService);
  protected readonly seriesAgr = computed(() => seriesPorProductor(this.series(), this.productorSrv.opciones(), this.area(), this.proceso()));
  protected readonly optSeriesAgr = computed(() => opcionesSeries(this.seriesAgr()));
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly niveles = signal<ElementoCatalogo[]>([]);
  private readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');

  ngOnInit(): void {
    void firstValueFrom(this.http.get<LoteLista[]>('/api/lotes')).then((l) => this.lotes.set(l)).catch((e) => this.avisos.error(mensajeError(e)));
  }

  protected abrir(): void {
    this.descripcion.set(''); this.expedienteId.set(''); this.serie.set(''); this.area.set(''); this.proceso.set(''); this.tipo.set(''); this.nivel.set(''); this.errores.set({});
    this.dlg()?.nativeElement.showModal();
    void this.seriesSrv.lista().then((s) => this.series.set(s)).catch(() => null);
    void this.catalogos.lista('tipo_documental').then((l) => this.tipos.set(l));
    void this.catalogos.lista('nivel_acceso').then((l) => this.niveles.set(l));
  }

  protected async crear(): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.post<{ id: string }>('/api/lotes', {
        descripcion: this.descripcion().trim(), expedienteId: this.expedienteId() || null, tipoDocumental: this.tipo(), nivelAcceso: this.nivel(),
        serie: this.expedienteId() ? null : this.serie() || null,
        areaProductoraId: this.expedienteId() ? null : this.area() || null, procesoProductorId: this.expedienteId() ? null : this.proceso() || null,
        copiaAutentica: this.autentica(), resolucionPpi: this.ppi() || null, modoColor: this.color(), escaner: this.escaner().trim() || null,
      }));
      this.dlg()?.nativeElement.close();
      void this.router.navigate(['/digitalizacion', r.id]);
    } catch (e) {
      this.errores.set(erroresCampo(e));
      this.avisos.error(mensajeError(e));
    }
  }
}

/** Detalle del lote: carga múltiple, revisión de cada escaneo con el visor, control de calidad y cierre. */
@Component({
  selector: 'app-lote',
  imports: [FormsModule, RouterLink, Icono, Nivel, FechaPipe, Visor],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (error()) {
      <section class="tarjeta vacio grande"><span class="ico-c error"><app-icono nombre="scan-line" [tam]="26" /></span>
        <h1>{{ error() }}</h1><a class="btn" routerLink="/digitalizacion">Ir a digitalización</a></section>
    } @else if (lote(); as l) {
      <div class="pagina-cab">
        <div>
          <a class="btn fantasma chico" routerLink="/digitalizacion" style="margin-left:-.6rem"><app-icono nombre="arrow-left" [tam]="14" />Lotes</a>
          <div class="ceja">Lote <span class="mono">{{ l.codigo }}</span> · {{ l.expediente ?? 'Documentos sueltos' }}</div>
          <h1>{{ l.descripcion }}</h1>
          @if (l.copiaAutentica) { <p class="pequeno"><span class="pastilla ok">Copia auténtica</span> {{ l.resolucionPpi }} ppi · {{ l.modoColor }}@if (l.escaner) { · {{ l.escaner }} }</p> }
          <div class="fila-btn" style="margin-top:6px"><app-nivel [codigo]="l.nivelAcceso" />
            <span [class]="'pastilla ' + clase(l.estado)">{{ nombre(l.estado) }}</span>
            <span class="pastilla">{{ l.items.length }} ítems · {{ cuenta().aprobados }} aprobados · {{ cuenta().rechazados }} rechazados · {{ cuenta().pendientes }} pendientes</span></div>
        </div>
        <div class="fila-btn">
          @if (l.estado === 'Abierto' && gestiona) {
            <button class="btn" type="button" (click)="escanear()" [disabled]="pidiendoEscaneo()"><app-icono nombre="printer" [tam]="16" />Escanear</button>
            <button class="btn sec" type="button" (click)="abrirPdf()"><app-icono nombre="split" [tam]="16" />Separar PDF</button>
            <label class="btn sec" [class.deshabilitado]="subiendo()">
              <input type="file" multiple class="sr" [disabled]="subiendo()" accept=".pdf,.png,.jpg,.jpeg,.tif,.tiff,.bmp,.gif"
                (change)="cargar($any($event.target).files); $any($event.target).value = ''" />
              <app-icono [nombre]="subiendo() ? 'refresh-cw' : 'file-plus-2'" [tam]="16" [class.giro]="subiendo()" />{{ subiendo() ? 'Cifrando…' : 'Cargar escaneos' }}</label>
            <button class="btn sec" type="button" (click)="enviar()" [disabled]="!l.items.length || enCurso().length > 0"><app-icono nombre="send" [tam]="16" />Enviar a control</button>
          }
          @if (l.estado === 'EnControl' && controla) {
            @if (cuenta().rechazados) { <button class="btn sec" type="button" (click)="devolver()"><app-icono nombre="undo-2" [tam]="16" />Devolver para corregir</button> }
            <button class="btn" type="button" (click)="cerrar()" [disabled]="cuenta().pendientes > 0"><app-icono nombre="package-check" [tam]="16" />Cerrar y registrar</button>
          }
        </div>
      </div>
      @if (l.estado === 'Abierto') {
        <div class="aviso-banda info pequeno" style="margin-bottom:1rem"><app-icono nombre="info" />
          <div>Escanee directamente desde el escáner, separe un PDF con varios documentos o cargue archivos sueltos. Revise el título, tipo y fecha de cada documento
            (los sugiere la IA o se toman del nombre del archivo) y corrija o reemplace los marcados con alerta antes de enviarlo a control.
            @if (rechazadosPrevios()) { <b>Hay {{ rechazadosPrevios() }} ítem(s) rechazados en el control: reemplácelos o quítelos.</b> }</div></div>
      }
      @if (escaneo(); as e) {
        <section class="tarjeta banda-escaneo" style="margin-bottom:1rem" aria-live="polite">
          <div class="tarjeta-cab"><div><h2><app-icono nombre="printer" [tam]="18" /> Escaneo en el agente de SGDI</h2>
            <p>Se abrió el agente en su equipo. Digite este código en el agente, coloque las hojas en el escáner y pulse «Escanear»; al terminar, «Enviar al lote».</p></div>
            <button class="cerrar" type="button" (click)="escaneo.set(null)" aria-label="Ocultar"><app-icono nombre="x" /></button></div>
          <div class="codigo-agente" [attr.aria-label]="'Código ' + e.codigo.split('').join(' ')">{{ e.codigo }}</div>
          <p class="pequeno tenue" style="text-align:center"><app-icono nombre="refresh-cw" [tam]="12" class="giro" /> Esperando las páginas… El enlace vence {{ e.venceEn | fecha }}.
            ¿No se abrió? <button class="enlace-btn" type="button" (click)="abrirAgente()">Abrirlo de nuevo</button> o instale el agente de firma y escaneo (versión 1.1 o superior).</p>
        </section>
      }
      @if (enCurso().length || ultimas().length) {
        <section class="tarjeta" style="margin-bottom:1rem">
          <div class="tarjeta-cab"><div><h2>Capturas</h2><p>Escaneos y PDF que el sistema separa en documentos@if (capturas()?.ocr) { y convierte en PDF con texto buscable (OCR) }.</p></div></div>
          <div class="lote-items">
            @for (c of [...enCurso(), ...ultimas()]; track c.id) {
              <div [class]="'item-lote captura ' + c.estado">
                <div style="min-width:0">
                  <b><app-icono [nombre]="c.origen === 'escaner' ? 'printer' : 'file-text'" [tam]="14" />
                    {{ c.origen === 'escaner' ? 'Escaneo' : 'PDF' }}@if (c.dispositivo) { · {{ c.dispositivo }} }</b>
                  <small class="tenue" style="display:block">{{ c.persona }} · {{ c.creadoEn | fecha }} · {{ modo(c) }}</small>
                  <div class="alertas-qc">
                    @switch (c.estado) {
                      @case ('Recibida') { <span class="pastilla"><app-icono nombre="hourglass" [tam]="12" />En cola</span> }
                      @case ('Procesando') { <span class="pastilla info"><app-icono nombre="refresh-cw" [tam]="12" class="giro" />Procesando {{ c.paginas }} página(s)@if (c.ocr) { con OCR }…</span> }
                      @case ('Lista') {
                        <span class="pastilla ok"><app-icono nombre="circle-check" [tam]="12" />{{ c.documentos }} documento(s) de {{ c.paginas }} página(s)</span>
                        @if (c.paginasEnBlanco) { <span class="pastilla">{{ c.paginasEnBlanco }} en blanco descartadas</span> }
                        @if (c.usoIa) { <span class="pastilla ia"><app-icono nombre="sparkles" [tam]="12" />Separado y descrito por IA</span> }
                        @if (c.ocr) { <span class="pastilla"><app-icono nombre="scan-text" [tam]="12" />Texto buscable</span> }
                      }
                      @case ('Error') { <span class="pastilla error"><app-icono nombre="circle-x" [tam]="12" />{{ c.detalle ?? 'No se pudo procesar.' }}</span> }
                    }
                    @if (c.estado !== 'Error' && c.detalle) { <span class="pastilla aviso"><app-icono nombre="info" [tam]="12" />{{ c.detalle }}</span> }
                  </div>
                </div>
              </div>
            }
          </div>
        </section>
      }
      @if (l.estado === 'EnControl' && controla) {
        <div class="aviso-banda aviso pequeno" style="margin-bottom:1rem"><app-icono nombre="eye" />
          <div>Abra cada escaneo y compruebe que sea legible, completo y derecho. Lo aprobado se registra como documento al cerrar; lo rechazado se destruye o vuelve a quien digitalizó.</div></div>
      }
      @if (l.estado === 'Cerrado') {
        <div class="aviso-banda ok pequeno" style="margin-bottom:1rem"><app-icono nombre="circle-check" />
          <div>Lote cerrado {{ l.cerradoEn | fecha }}@if (l.controlador) {<span> · control de {{ l.controlador }}</span>}. Los aprobados ya son documentos@if (l.expediente) {<span> foliados en {{ l.expediente }}</span>}.</div></div>
      }

      <div class="rejilla r-principal">
        <section class="tarjeta">
          <div class="tarjeta-cab"><h2>Escaneos</h2></div>
          <div class="lote-items">
            @for (i of l.items; track i.id) {
              <div [class]="'item-lote ' + i.estado">
                <div style="min-width:0">
                  @if (l.estado === 'Abierto' && gestiona && i.estado !== 'Registrado') {
                    <div class="fila-form">
                      <label class="campo" style="flex:2 1 260px"><span>#{{ i.orden }} · Título</span>
                        <input maxlength="300" [ngModel]="i.titulo" (change)="editar(i, { titulo: $any($event.target).value })" /></label>
                      <label class="campo"><span>Tipo</span>
                        <select [ngModel]="i.tipoDocumental ?? ''" (change)="editar(i, { tipoDocumental: $any($event.target).value || null })">
                          <option value="">Del lote ({{ nombreTipo(l.tipoDocumental) }})</option>
                          @for (t of tipos(); track t.codigo) { <option [value]="t.codigo">{{ t.nombre }}</option> }
                        </select></label>
                      <label class="campo"><span>Fecha</span>
                        <input type="date" [ngModel]="i.fechaDocumento ?? ''" (change)="editar(i, { fechaDocumento: $any($event.target).value || null })" /></label>
                    </div>
                    <div class="fila-form">
                      <label class="campo" style="flex:2 1 260px"><span>Asunto</span>
                        <input maxlength="2000" [ngModel]="i.asunto ?? ''" (change)="editar(i, { asunto: $any($event.target).value.trim() || null })" /></label>
                      <label class="campo"><span>Remitente</span>
                        <input maxlength="300" [ngModel]="i.remitente ?? ''" (change)="editar(i, { remitente: $any($event.target).value.trim() || null })" /></label>
                    </div>
                  } @else {
                    <b>#{{ i.orden }} · {{ i.titulo }}</b>@if (i.fechaDocumento) { <small class="tenue"> · {{ i.fechaDocumento | fecha: false }}</small> }
                    <small class="tenue" style="display:block">{{ nombreTipo(i.tipoDocumental ?? l.tipoDocumental) }}@if (i.remitente) { · {{ i.remitente }} }@if (i.asunto) { · {{ i.asunto }} }</small>
                  }
                  <small class="tenue" style="display:block">{{ i.nombreArchivo }} · {{ tamano(i.tamano) }}@if (i.paginas) { · {{ i.paginas }} pág. }@if (i.paginaDesde) { · <span title="Numeración de la captura sin las hojas en blanco descartadas">págs. {{ i.paginaDesde }}–{{ i.paginaHasta }} de la captura</span> }</small>
                  <div class="alertas-qc">
                    @if (i.sugeridoIa) {
                      <span [class]="'pastilla ' + ((i.confianzaIa ?? 1) < 0.6 ? 'aviso' : 'ia')" [attr.title]="i.notaIa">
                        <app-icono nombre="sparkles" [tam]="12" />IA @if (i.confianzaIa !== null && i.confianzaIa !== undefined) { {{ (i.confianzaIa * 100).toFixed(0) }} % }@if (i.notaIa) { · {{ i.notaIa }} }</span>
                    }
                    @if (i.alertas) { @for (a of i.alertas.split(' · '); track a) { <span class="pastilla aviso"><app-icono nombre="triangle-alert" [tam]="12" />{{ a }}</span> } }
                    @if (i.estado === 'Aprobado') { <span class="pastilla ok"><app-icono nombre="circle-check" [tam]="12" />Aprobado</span> }
                    @if (i.estado === 'Rechazado') { <span class="pastilla error"><app-icono nombre="circle-x" [tam]="12" />Rechazado@if (i.observacion) { : {{ i.observacion }} }</span> }
                    @if (i.documentoId) { <a class="pastilla ok" [routerLink]="['/documentos', i.documentoId]"><app-icono nombre="file-text" [tam]="12" />Ver documento</a> }
                  </div>
                </div>
                <div class="fila-btn">
                  @if (i.estado !== 'Registrado' && l.estado !== 'Cerrado') {
                    <button class="btn sec chico" type="button" (click)="viendo.set(viendo()?.id === i.id ? null : i)" [class.activo]="viendo()?.id === i.id" [attr.aria-pressed]="viendo()?.id === i.id"><app-icono nombre="eye" [tam]="14" />Ver</button> }
                  @if (l.estado === 'Abierto' && gestiona && i.estado !== 'Registrado') {
                    <label class="btn sec chico"><input type="file" class="sr" (change)="reemplazar(i, $any($event.target).files?.[0]); $any($event.target).value = ''" />
                      <app-icono nombre="refresh-cw" [tam]="14" />Reemplazar</label>
                    <button class="btn fantasma chico" type="button" (click)="quitar(i)" [attr.aria-label]="'Quitar ' + i.nombreArchivo"><app-icono nombre="trash-2" [tam]="14" /></button>
                  }
                  @if (l.estado === 'EnControl' && controla) {
                    <button class="btn chico" type="button" [class.sec]="i.estado !== 'Aprobado'" (click)="controlar(i, true)"><app-icono nombre="check" [tam]="14" />Aprobar</button>
                    <button class="btn chico" type="button" [class.sec]="i.estado !== 'Rechazado'" [class.peligro]="i.estado === 'Rechazado'" (click)="controlar(i, false)"><app-icono nombre="x" [tam]="14" />Rechazar</button>
                  }
                </div>
              </div>
            } @empty { <p class="tenue pequeno">Aún no hay escaneos. Use «Cargar escaneos» (puede elegir muchos archivos a la vez).</p> }
          </div>
        </section>
        <section class="tarjeta" style="align-self:start;position:sticky;top:calc(var(--alto-barra) + 12px)">
          @if (viendo(); as v) {
            <div class="tarjeta-cab"><h2>#{{ v.orden }} · {{ v.titulo }}</h2><p class="mono hash">SHA-256 {{ v.huellaSha256 }}</p></div>
            <app-visor [url]="'/api/lotes/' + l.id + '/items/' + v.id + '/contenido'" [tipo]="v.tipoContenido" [nombre]="v.nombreArchivo" />
          } @else {
            <div class="tarjeta-cab"><h2>Datos del lote</h2></div>
            <dl class="dl">
              <dt>Destino</dt><dd>@if (l.expedienteId) { <a [routerLink]="['/expedientes', l.expedienteId]">{{ l.expediente }}</a> } @else { Documentos sueltos@if (l.serie) { · serie {{ l.serie }} } }</dd>
              @if (l.areaProductora || l.procesoProductor) { <dt>Productor</dt><dd>{{ l.areaProductora }}@if (l.areaProductora && l.procesoProductor) { · }{{ l.procesoProductor }}</dd> }
              <dt>Tipo</dt><dd>{{ l.tipoDocumental }}</dd>
              <dt>Digitalizó</dt><dd>{{ l.creador }} · {{ l.creadoEn | fecha }}</dd>
              @if (l.controlador) { <dt>Control</dt><dd>{{ l.controlador }}</dd> }
            </dl>
            <p class="tenue pequeno" style="margin-top:1rem">Elija «Ver» en un escaneo para revisarlo aquí.</p>
          }
        </section>
      </div>

      <dialog #dlgPdf aria-labelledby="tit-pdf">
        <form (ngSubmit)="subirPdf()" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-pdf">Separar un PDF en documentos</h2>
            <p>Para un PDF escaneado en otro equipo o recibido con varios documentos juntos. El sistema lo divide y crea un ítem por documento.</p></div>
            <button class="cerrar" type="button" (click)="dlgPdf.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            <label class="zona-carga">
              <input type="file" class="sr" accept=".pdf,application/pdf" (change)="archivoPdf.set($any($event.target).files?.[0] ?? null)" />
              <span class="ico-c"><app-icono [nombre]="archivoPdf() ? 'file-text' : 'file-plus-2'" [tam]="26" /></span>
              @if (archivoPdf(); as f) { <b>{{ f.name }}</b><small class="tenue">{{ tamano(f.size) }} · haga clic para cambiarlo</small> }
              @else { <b>Elija el PDF</b><small class="tenue">Hasta 500 páginas</small> }
            </label>
            <fieldset class="opciones-modo">
              <legend>¿Cómo se separan los documentos?</legend>
              @if (capturas()?.ia) {
                <label class="radio"><input type="radio" name="modo" value="Ia" [ngModel]="modoPdf()" (ngModelChange)="modoPdf.set($event)" />
                  <span><b>Con IA</b> <small class="tenue">— reconoce dónde empieza cada documento y sugiere título, tipo, fecha y remitente.</small></span></label>
              }
              <label class="radio"><input type="radio" name="modo" value="CadaN" [ngModel]="modoPdf()" (ngModelChange)="modoPdf.set($event)" />
                <span><b>Cada</b> <input class="numero-corto" type="number" name="cadaN" min="1" max="500" [ngModel]="cadaN()" (ngModelChange)="cadaN.set($event)" aria-label="Páginas por documento" />
                  <b>página(s)</b> <small class="tenue">— todos los documentos tienen la misma cantidad de páginas.</small></span></label>
              <label class="radio"><input type="radio" name="modo" value="Unico" [ngModel]="modoPdf()" (ngModelChange)="modoPdf.set($event)" />
                <span><b>Un solo documento</b> <small class="tenue">— solo se quitan las hojas en blanco.</small></span></label>
            </fieldset>
            @if (!capturas()?.ia) { <small class="tenue">La separación con IA no está disponible para el nivel de acceso de este lote o la IA no está configurada.</small> }
            @if (progresoPdf() !== null) {
              <div class="barra" role="progressbar" aria-label="Progreso de la carga" [attr.aria-valuenow]="progresoPdf()" aria-valuemin="0" aria-valuemax="100"><span [style.width.%]="progresoPdf()"></span></div>
            }
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlgPdf.close()">Cancelar</button>
            <button class="btn" type="submit" [disabled]="!archivoPdf() || progresoPdf() !== null || (modoPdf() === 'CadaN' && !(cadaN() >= 1))"><app-icono nombre="split" [tam]="16" />Separar</button></div>
        </form>
      </dialog>
    }
  `,
})
export class LoteDigitalizacion {
  readonly id = input.required<string>();
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly sesion = inject(SesionService);
  protected readonly gestiona = this.sesion.tiene('digitalizacion.gestionar');
  protected readonly controla = this.sesion.tiene('digitalizacion.controlar');
  protected readonly tamano = tamanoLegible;
  protected readonly nombre = (e: EstadoLote) => NOMBRE_ESTADO[e];
  protected readonly clase = (e: EstadoLote) => CLASE_ESTADO[e];
  protected readonly lote = signal<Lote | null>(null);
  protected readonly error = signal('');
  protected readonly subiendo = signal(false);
  protected readonly viendo = signal<ItemLote | null>(null);
  protected readonly cuenta = computed(() => {
    const it = this.lote()?.items ?? [];
    return {
      aprobados: it.filter((i) => i.estado === 'Aprobado' || i.estado === 'Registrado').length,
      rechazados: it.filter((i) => i.estado === 'Rechazado').length,
      pendientes: it.filter((i) => i.estado === 'Pendiente').length,
    };
  });
  protected readonly rechazadosPrevios = computed(() => (this.lote()?.estado === 'Abierto' ? this.cuenta().rechazados : 0));
  private readonly catalogos = inject(CatalogosService);
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly capturas = signal<CapturasLote | null>(null);
  protected readonly escaneo = signal<{ enlace: string; codigo: string; venceEn: string } | null>(null);
  protected readonly pidiendoEscaneo = signal(false);
  protected readonly enCurso = computed(() => (this.capturas()?.capturas ?? []).filter((c) => c.estado === 'Recibida' || c.estado === 'Procesando'));
  /** Las capturas terminadas en la última hora (las anteriores ya se ven como ítems). */
  protected readonly ultimas = computed(() => (this.capturas()?.capturas ?? [])
    .filter((c) => (c.estado === 'Lista' || c.estado === 'Error') && Date.now() - new Date(c.terminadaEn ?? c.creadoEn).getTime() < 3600_000).slice(0, 5));
  protected readonly modoPdf = signal<ModoSeparacion>('Ia');
  protected readonly cadaN = signal(1);
  protected readonly archivoPdf = signal<File | null>(null);
  protected readonly progresoPdf = signal<number | null>(null);
  private readonly dlgPdf = viewChild<ElementRef<HTMLDialogElement>>('dlgPdf');
  private consultando = false;

  constructor() {
    const t = setInterval(() => void this.vigilar(), 4000);
    inject(DestroyRef).onDestroy(() => clearInterval(t));
  }

  ngOnInit(): void {
    void this.recargar();
    void this.cargarCapturas();
    void this.catalogos.lista('tipo_documental').then((l) => this.tipos.set(l)).catch(() => null);
  }

  protected nombreTipo(codigo: string | null | undefined): string {
    return this.tipos().find((t) => t.codigo === codigo)?.nombre ?? codigo ?? '';
  }

  protected modo(c: Captura): string {
    return c.modo === 'CadaN' ? `cada ${c.cadaN} página(s)` : NOMBRE_MODO[c.modo];
  }

  private async cargarCapturas(): Promise<CapturasLote | null> {
    try {
      const c = await firstValueFrom(this.http.get<CapturasLote>(`/api/lotes/${this.id()}/capturas`));
      this.capturas.set(c);
      return c;
    } catch {
      return null;
    }
  }

  /** Mientras haya un escaneo abierto o una captura en proceso, consulta su avance y trae los documentos al terminar. */
  private async vigilar(): Promise<void> {
    if (this.consultando || (!this.escaneo() && !this.enCurso().length && !this.capturas()?.esperandoEscaneo)) return;
    this.consultando = true;
    try {
      const antes = new Map((this.capturas()?.capturas ?? []).map((c) => [c.id, c.estado]));
      const c = await this.cargarCapturas();
      if (!c) return;
      if (this.escaneo() && !c.esperandoEscaneo) this.escaneo.set(null);
      const terminadas = c.capturas.filter((x) => (x.estado === 'Lista' || x.estado === 'Error') && antes.get(x.id) !== x.estado && antes.has(x.id) || (!antes.has(x.id) && x.estado === 'Lista'));
      for (const x of terminadas) {
        if (x.estado === 'Lista') this.avisos.ok(`Captura lista: ${x.documentos} documento(s) agregados al lote.`);
        else this.avisos.error(`La captura no se pudo procesar: ${x.detalle ?? 'error desconocido'}.`);
      }
      if (terminadas.length) await this.recargar();
    } finally {
      this.consultando = false;
    }
  }

  /** Abre el agente de escaneo de este equipo para el lote; el código se digita en el agente (así nadie puede reenviar el enlace). */
  protected async escanear(): Promise<void> {
    this.pidiendoEscaneo.set(true);
    try {
      const s = await firstValueFrom(this.http.post<{ enlace: string; codigo: string; venceEn: string }>(`/api/lotes/${this.id()}/escaneo`, {}));
      this.escaneo.set(s);
      this.capturas.update((c) => (c ? { ...c, esperandoEscaneo: true } : c));
      this.abrirAgente();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.pidiendoEscaneo.set(false);
    }
  }

  protected abrirAgente(): void {
    const e = this.escaneo();
    // Enlace de protocolo propio: lo atiende el agente instalado; la página no cambia.
    if (e) window.location.assign(e.enlace);
  }

  protected abrirPdf(): void {
    this.archivoPdf.set(null);
    this.progresoPdf.set(null);
    this.modoPdf.set(this.capturas()?.ia ? 'Ia' : 'CadaN');
    this.dlgPdf()?.nativeElement.showModal();
  }

  protected subirPdf(): void {
    const f = this.archivoPdf();
    if (!f) return;
    const form = new FormData();
    form.append('archivo', f, f.name);
    form.append('modo', this.modoPdf());
    if (this.modoPdf() === 'CadaN') form.append('cadaN', String(this.cadaN()));
    this.progresoPdf.set(0);
    this.http.post(`/api/lotes/${this.id()}/capturas`, form, { reportProgress: true, observe: 'events' }).subscribe({
      next: (ev) => {
        if (ev.type === HttpEventType.UploadProgress && ev.total) this.progresoPdf.set(Math.round((ev.loaded / ev.total) * 100));
        if (ev.type === HttpEventType.Response) {
          this.dlgPdf()?.nativeElement.close();
          this.progresoPdf.set(null);
          this.avisos.ok('PDF recibido: se está separando en documentos. Aparecerán en el lote al terminar.');
          void this.cargarCapturas();
        }
      },
      error: (e: unknown) => {
        this.progresoPdf.set(null);
        this.avisos.error(mensajeError(e));
      },
    });
  }

  private async recargar(): Promise<void> {
    try {
      const l = await firstValueFrom(this.http.get<Lote>(`/api/lotes/${this.id()}`));
      this.lote.set(l);
      const v = this.viendo();
      if (v) this.viendo.set(l.items.find((i) => i.id === v.id) ?? null);
    } catch (e) {
      this.error.set(mensajeError(e, 'No se pudo cargar el lote.'));
    }
  }

  private async accion(fn: () => Promise<unknown>, ok?: string): Promise<void> {
    try {
      await fn();
      if (ok) this.avisos.ok(ok);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
    await this.recargar();
  }

  protected async cargar(archivos: FileList | null): Promise<void> {
    if (!archivos?.length) return;
    const form = new FormData();
    for (const a of Array.from(archivos)) form.append('archivos', a, a.name);
    this.subiendo.set(true);
    await this.accion(async () => {
      const r = await firstValueFrom(this.http.post<{ cargados: number; errores: string[] }>(`/api/lotes/${this.id()}/items`, form));
      if (r.cargados) this.avisos.ok(`${r.cargados} archivo(s) cargados y cifrados.`);
      if (r.errores.length) this.avisos.error(`No se cargaron ${r.errores.length}: ${r.errores.join(' · ')}`);
    });
    this.subiendo.set(false);
  }

  protected editar(i: ItemLote, cambios: Partial<Pick<ItemLote, 'titulo' | 'fechaDocumento' | 'tipoDocumental' | 'asunto' | 'remitente'>>): void {
    const d = { titulo: i.titulo, fechaDocumento: i.fechaDocumento, tipoDocumental: i.tipoDocumental ?? null, asunto: i.asunto ?? null, remitente: i.remitente ?? null, ...cambios };
    if (!d.titulo.trim()) { this.avisos.error('El título no puede quedar vacío.'); void this.recargar(); return; }
    void this.accion(() => firstValueFrom(this.http.put(`/api/lotes/${this.id()}/items/${i.id}`, {
      ...d, titulo: d.titulo.trim(), palabrasClave: i.palabrasClave ?? null, datosCompletos: true,
    })));
  }

  protected reemplazar(i: ItemLote, archivo: File | undefined): void {
    if (!archivo) return;
    const form = new FormData();
    form.append('archivo', archivo, archivo.name);
    void this.accion(() => firstValueFrom(this.http.post(`/api/lotes/${this.id()}/items/${i.id}/reemplazar`, form)), 'Escaneo reemplazado.');
  }

  protected async quitar(i: ItemLote): Promise<void> {
    if (!await preguntar(`¿Quitar «${i.titulo}» del lote? El archivo cifrado se destruye.`)) return;
    if (this.viendo()?.id === i.id) this.viendo.set(null);
    void this.accion(() => firstValueFrom(this.http.delete(`/api/lotes/${this.id()}/items/${i.id}`)), 'Ítem quitado.');
  }

  protected enviar(): void {
    void this.accion(() => firstValueFrom(this.http.post(`/api/lotes/${this.id()}/enviar`, {})), 'Lote enviado a control de calidad.');
  }

  protected controlar(i: ItemLote, aprobado: boolean): void {
    let observacion: string | null = null;
    if (!aprobado) {
      observacion = prompt('¿Por qué se rechaza? (ilegible, incompleto, torcido…)', i.observacion ?? '');
      if (observacion === null) return;
    }
    void this.accion(() => firstValueFrom(this.http.post(`/api/lotes/${this.id()}/items/${i.id}/control`, { aprobado, observacion })));
  }

  protected devolver(): void {
    void this.accion(() => firstValueFrom(this.http.post(`/api/lotes/${this.id()}/devolver`, {})), 'Lote devuelto a quien digitalizó.');
  }

  protected async cerrar(): Promise<void> {
    const c = this.cuenta();
    if (!await preguntar(`¿Cerrar el lote? Se registrarán ${c.aprobados} documento(s)${c.rechazados ? ` y se destruirán ${c.rechazados} escaneo(s) rechazado(s)` : ''}.`)) return;
    void this.accion(() => firstValueFrom(this.http.post(`/api/lotes/${this.id()}/cerrar`, {})), this.lote()?.copiaAutentica ? 'Lote cerrado: documentos registrados con su certificación de copia auténtica.' : 'Lote cerrado: documentos registrados.');
  }
}
