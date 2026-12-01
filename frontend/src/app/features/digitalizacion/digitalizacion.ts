import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, input, signal, viewChild } from '@angular/core';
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

type EstadoLote = 'Abierto' | 'EnControl' | 'Cerrado' | 'Anulado';
type EstadoItem = 'Pendiente' | 'Aprobado' | 'Rechazado' | 'Registrado';
export interface LoteLista {
  id: string; codigo: string; descripcion: string; estado: EstadoLote; expediente: string | null; tipoDocumental: string; nivelAcceso: string;
  creador: string | null; creadoEn: string; items: number; pendientes: number; aprobados: number; rechazados: number;
}
export interface ItemLote {
  id: string; orden: number; titulo: string; fechaDocumento: string | null; nombreArchivo: string; tipoContenido: string; tamano: number; paginas: number | null;
  alertas: string | null; estado: EstadoItem; observacion: string | null; documentoId: string | null; huellaSha256: string;
}
export interface Lote {
  id: string; codigo: string; descripcion: string; estado: EstadoLote; expedienteId: string | null; expediente: string | null; tipoDocumental: string;
  nivelAcceso: string; serie: string | null; creadoPor: string; creador: string | null; controlador: string | null; creadoEn: string; cerradoEn: string | null;
  items: ItemLote[]; areaProductora?: string | null; procesoProductor?: string | null;
}
const NOMBRE_ESTADO: Record<EstadoLote, string> = { Abierto: 'En carga', EnControl: 'En control de calidad', Cerrado: 'Cerrado', Anulado: 'Anulado' };
const CLASE_ESTADO: Record<EstadoLote, string> = { Abierto: '', EnControl: 'aviso', Cerrado: 'ok', Anulado: 'error' };

/** Lista de lotes de digitalización y alta de un lote nuevo. */
@Component({
  selector: 'app-digitalizacion',
  imports: [FormsModule, RouterLink, Icono, Vacio, Nivel, FechaPipe, Productor],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Archivo</div><h1>Digitalización por lotes</h1>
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
            <select name="exp" [ngModel]="expedienteId()" (ngModelChange)="expedienteId.set($event)" [attr.aria-invalid]="!!errores()['expedienteId']">
              <option value="">Documentos sueltos</option>
              @for (e of expedientes(); track e.id) { <option [value]="e.id">{{ e.codigo }} · {{ e.titulo }}</option> }</select>
            @if (errores()['expedienteId']) { <small class="error-campo">{{ errores()['expedienteId'] }}</small> }</label>
          @if (!expedienteId()) {
            <label class="campo"><span>Serie documental</span>
              <select name="serie" [ngModel]="serie()" (ngModelChange)="serie.set($event)"><option value="">Sin serie</option>
                @if (seriesAgr().propias.length) {
            <optgroup label="Series de este productor">@for (s of seriesAgr().propias; track s.codigo) { <option [value]="s.codigo">{{ s.ruta }}</option> }</optgroup>
            @if (seriesAgr().otras.length) { <optgroup label="Otras series">@for (s of seriesAgr().otras; track s.codigo) { <option [value]="s.codigo">{{ s.ruta }}</option> }</optgroup> }
          } @else { @for (s of seriesAgr().otras; track s.codigo) { <option [value]="s.codigo">{{ s.ruta }}</option> } }</select></label>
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
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="!descripcion().trim() || !tipo() || !nivel()"><app-icono nombre="plus" [tam]="16" />Crear lote</button></div>
      </form>
    </dialog>
  `,
})
export class Digitalizacion {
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
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly expedientes = signal<OpcionExpediente[]>([]);
  protected readonly series = signal<OpcionSerie[]>([]);
  private readonly productorSrv = inject(ProductorService);
  protected readonly seriesAgr = computed(() => seriesPorProductor(this.series(), this.productorSrv.opciones(), this.area(), this.proceso()));
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly niveles = signal<ElementoCatalogo[]>([]);
  private readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');

  ngOnInit(): void {
    void firstValueFrom(this.http.get<LoteLista[]>('/api/lotes')).then((l) => this.lotes.set(l)).catch((e) => this.avisos.error(mensajeError(e)));
  }

  protected abrir(): void {
    this.descripcion.set(''); this.expedienteId.set(''); this.serie.set(''); this.area.set(''); this.proceso.set(''); this.tipo.set(''); this.nivel.set(''); this.errores.set({});
    this.dlg()?.nativeElement.showModal();
    void firstValueFrom(this.http.get<OpcionExpediente[]>('/api/expedientes/abiertos')).then((l) => this.expedientes.set(l));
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
          <div class="fila-btn" style="margin-top:6px"><app-nivel [codigo]="l.nivelAcceso" />
            <span [class]="'pastilla ' + clase(l.estado)">{{ nombre(l.estado) }}</span>
            <span class="pastilla">{{ l.items.length }} ítems · {{ cuenta().aprobados }} aprobados · {{ cuenta().rechazados }} rechazados · {{ cuenta().pendientes }} pendientes</span></div>
        </div>
        <div class="fila-btn">
          @if (l.estado === 'Abierto' && gestiona) {
            <label class="btn sec" [class.deshabilitado]="subiendo()">
              <input type="file" multiple class="sr" [disabled]="subiendo()" accept=".pdf,.png,.jpg,.jpeg,.tif,.tiff,.bmp,.gif"
                (change)="cargar($any($event.target).files); $any($event.target).value = ''" />
              <app-icono [nombre]="subiendo() ? 'refresh-cw' : 'file-plus-2'" [tam]="16" [class.giro]="subiendo()" />{{ subiendo() ? 'Cifrando…' : 'Cargar escaneos' }}</label>
            <button class="btn" type="button" (click)="enviar()" [disabled]="!l.items.length"><app-icono nombre="send" [tam]="16" />Enviar a control</button>
          }
          @if (l.estado === 'EnControl' && controla) {
            @if (cuenta().rechazados) { <button class="btn sec" type="button" (click)="devolver()"><app-icono nombre="undo-2" [tam]="16" />Devolver para corregir</button> }
            <button class="btn" type="button" (click)="cerrar()" [disabled]="cuenta().pendientes > 0"><app-icono nombre="package-check" [tam]="16" />Cerrar y registrar</button>
          }
        </div>
      </div>
      @if (l.estado === 'Abierto') {
        <div class="aviso-banda info pequeno" style="margin-bottom:1rem"><app-icono nombre="info" />
          <div>Revise el título y la fecha de cada escaneo (se toman del nombre del archivo). Corrija o reemplace los marcados con alerta antes de enviarlo a control.
            @if (rechazadosPrevios()) { <b>Hay {{ rechazadosPrevios() }} ítem(s) rechazados en el control: reemplácelos o quítelos.</b> }</div></div>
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
                      <label class="campo" style="flex:2"><span>#{{ i.orden }} · Título</span>
                        <input maxlength="300" [ngModel]="i.titulo" (change)="editar(i, $any($event.target).value, i.fechaDocumento)" /></label>
                      <label class="campo"><span>Fecha</span>
                        <input type="date" [ngModel]="i.fechaDocumento ?? ''" (change)="editar(i, i.titulo, $any($event.target).value || null)" /></label>
                    </div>
                  } @else {
                    <b>#{{ i.orden }} · {{ i.titulo }}</b>@if (i.fechaDocumento) { <small class="tenue"> · {{ i.fechaDocumento | fecha: false }}</small> }
                  }
                  <small class="tenue" style="display:block">{{ i.nombreArchivo }} · {{ tamano(i.tamano) }}@if (i.paginas) { · {{ i.paginas }} pág. }</small>
                  <div class="alertas-qc">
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

  ngOnInit(): void {
    void this.recargar();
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

  protected editar(i: ItemLote, titulo: string, fecha: string | null): void {
    if (!titulo.trim()) { this.avisos.error('El título no puede quedar vacío.'); return; }
    void this.accion(() => firstValueFrom(this.http.put(`/api/lotes/${this.id()}/items/${i.id}`, { titulo: titulo.trim(), fechaDocumento: fecha })));
  }

  protected reemplazar(i: ItemLote, archivo: File | undefined): void {
    if (!archivo) return;
    const form = new FormData();
    form.append('archivo', archivo, archivo.name);
    void this.accion(() => firstValueFrom(this.http.post(`/api/lotes/${this.id()}/items/${i.id}/reemplazar`, form)), 'Escaneo reemplazado.');
  }

  protected quitar(i: ItemLote): void {
    if (!confirm(`¿Quitar «${i.titulo}» del lote? El archivo cifrado se destruye.`)) return;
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

  protected cerrar(): void {
    const c = this.cuenta();
    if (!confirm(`¿Cerrar el lote? Se registrarán ${c.aprobados} documento(s)${c.rechazados ? ` y se destruirán ${c.rechazados} escaneo(s) rechazado(s)` : ''}.`)) return;
    void this.accion(() => firstValueFrom(this.http.post(`/api/lotes/${this.id()}/cerrar`, {})), 'Lote cerrado: documentos registrados.');
  }
}
