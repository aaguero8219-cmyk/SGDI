import { HttpClient, HttpEventType } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { OpcionSerie, SeriesService } from '@core/archivo';
import { ConfiguracionService } from '@core/configuracion.service';
import { CatalogosService, tamanoLegible } from '@core/documentos';
import { ProductorService, seriesPorProductor } from '@core/estructura';
import { FuentesService, opcionesSeries } from '@core/fuentes';
import { IaService, SugerenciaIa } from '@core/ia.service';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { ElementoCatalogo } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { Icono } from '@shared/icono';
import { Productor } from '@shared/productor';
import { Selector } from '@shared/selector';
import { rechazaArchivo, revisarFirmas } from '@core/revision-firmas';

import { hoyLocal } from '@core/hoy';
import { guardarUsado, leerUsados } from '@core/tipos-usados';
type EstadoFila = 'listo' | 'analizando' | 'subiendo' | 'registrado' | 'error';
interface Fila {
  id: number; archivo: File; titulo: string; tipoDocumental: string; fechaDocumento: string; asunto: string; remitente: string; palabrasClave: string;
  estado: EstadoFila; progreso: number; mensaje: string; ia: boolean; documentoId: string | null; codigo: string | null;
  /** Revisión automática de firmas: «revisando», «valida» o «sin_firma» (los de firmas no válidas no se agregan). */
  firmas: 'revisando' | 'valida' | 'sin_firma'; sinFirmaAceptada: boolean;
}
const MAX_ARCHIVOS = 200;

/** Registro de muchos documentos electrónicos a la vez: datos comunes, datos propios por archivo (a mano o con IA) y carga uno por uno. */
@Component({
  selector: 'app-captura-varios',
  imports: [FormsModule, RouterLink, Icono, Productor, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div>
        <a class="btn fantasma chico" routerLink="/captura" style="margin-left:-.6rem"><app-icono nombre="arrow-left" [tam]="14" />Registrar uno</a>
        <div class="ceja">Producción documental</div>
        <h1>Registrar varios documentos</h1>
        <p>Elija los datos que comparten, agregue los archivos y revise el título, tipo y fecha de cada uno. Cada archivo se registra como un documento aparte, cifrado y con su consecutivo.</p>
      </div>
    </div>

    <div class="rejilla r-lateral-der captura">
      <section class="pila">
        <div class="tarjeta">
          <label class="zona-carga" [class.encima]="encima()" (dragover)="$event.preventDefault(); encima.set(true)" (dragleave)="encima.set(false)" (drop)="soltar($event)">
            <input type="file" multiple class="sr" [disabled]="trabajando()" (change)="agregar($any($event.target).files); $any($event.target).value = ''" [accept]="extensiones().map(e => '.' + e).join(',')" />
            <span class="ico-c"><app-icono nombre="files" [tam]="26" /></span>
            <b>Arrastre los archivos aquí o haga clic para elegirlos</b>
            <small class="tenue">Hasta {{ maxArchivos }} archivos · máximo {{ maxMb() }} MB cada uno · {{ extensiones().join(', ') }}</small>
          </label>
          @if (rechazados().length) {
            <div class="aviso-banda aviso pequeno" role="alert" style="margin-top:.8rem"><app-icono nombre="triangle-alert" />
              <div>No se agregaron {{ rechazados().length }}: {{ rechazados().join(' · ') }}</div></div>
          }
        </div>

        <div class="tarjeta">
          <div class="tarjeta-cab">
            <div><h2>Archivos ({{ filas().length }})</h2>
              @if (filas().length) { <p>{{ cuenta().registrados }} registrados · {{ cuenta().pendientes }} por registrar@if (cuenta().errores) { · {{ cuenta().errores }} con error }</p> }</div>
            @if (filas().length) {
              <div class="fila-btn">
                @if (ia.estado()?.configurado) {
                  <button class="btn sec chico" type="button" (click)="completarConIa()" [disabled]="trabajando() || !ia.permite(comunes().nivelAcceso) || !cuenta().pendientes">
                    <app-icono [nombre]="analizando() ? 'refresh-cw' : 'compass'" [tam]="14" [class.giro]="analizando()" />{{ analizando() ? 'Analizando ' + analizados() + ' de ' + porAnalizar() + '…' : 'Completar con IA' }}</button>
                }
                <button class="btn fantasma chico" type="button" (click)="limpiar()" [disabled]="trabajando()"><app-icono nombre="trash-2" [tam]="14" />Quitar registrados</button>
              </div>
            }
          </div>
          @if (ia.estado()?.configurado && !ia.permite(comunes().nivelAcceso)) { <p class="tenue pequeno">La IA solo analiza documentos públicos o de uso interno.</p> }
          @if (firmasRechazadas().length) {
            <div class="aviso-firmas alerta" role="alert"><app-icono nombre="shield-alert" [tam]="18" />
              <div><b>Documentos rechazados por firmas no válidas</b>
                @for (m of firmasRechazadas(); track $index) { <small>{{ m }}</small> }
                <div class="acciones-aviso"><button class="btn fantasma chico" type="button" (click)="firmasRechazadas.set([])">Cerrar</button></div>
              </div></div>
          }
          @if (sinFirmaPendientes().length) {
            <div class="aviso-firmas alerta" role="status"><app-icono nombre="triangle-alert" [tam]="18" />
              <div><b>{{ sinFirmaPendientes().length }} archivo(s) no traen firma digital.</b>
                <small>Puede registrarlos igual, pero no tendrán el valor de un documento firmado digitalmente. Acéptelos o recházelos.</small>
                <div class="acciones-aviso">
                  <button class="btn chico" type="button" (click)="aceptarSinFirma()" [disabled]="trabajando()"><app-icono nombre="check" [tam]="14" />Aceptar todos sin firma</button>
                  <button class="btn sec chico" type="button" (click)="rechazarSinFirma()" [disabled]="trabajando()"><app-icono nombre="x" [tam]="14" />Rechazar los sin firma</button>
                </div>
              </div></div>
          }
          <div class="lote-items">
            @for (f of filas(); track f.id) {
              <div [class]="'item-lote fila-varios ' + f.estado">
                <div style="min-width:0">
                  @if (f.estado === 'registrado') {
                    <b>{{ f.titulo }}</b>
                    <small class="tenue" style="display:block">{{ f.archivo.name }} · {{ tamano(f.archivo.size) }}</small>
                    <div class="alertas-qc"><a class="pastilla ok" [routerLink]="['/documentos', f.documentoId]"><app-icono nombre="circle-check" [tam]="12" />{{ f.codigo }}</a></div>
                  } @else {
                    <div class="fila-form">
                      <label class="campo" style="flex:2 1 260px"><span>Título</span>
                        <input maxlength="300" [disabled]="ocupada(f)" placeholder="Si lo deja vacío, se usa el asunto" [ngModel]="f.titulo" (ngModelChange)="cambiar(f, 'titulo', $event)" [attr.aria-invalid]="!f.titulo.trim() && !f.asunto.trim()" /></label>
                      <label class="campo"><span>Tipo <em>*</em></span>
                        <select [disabled]="ocupada(f)" [ngModel]="f.tipoDocumental" (ngModelChange)="cambiar(f, 'tipoDocumental', $event)" [attr.aria-invalid]="!f.tipoDocumental && !comunes().tipoDocumental">
                          <option value="">{{ nombreTipo(comunes().tipoDocumental) ? 'Común: ' + nombreTipo(comunes().tipoDocumental) : 'Elija…' }}</option>
                          @for (t of tipos(); track t.codigo) { <option [value]="t.codigo">{{ t.nombre }}</option> }
                        </select></label>
                      <label class="campo"><span>Fecha</span>
                        <input type="date" [disabled]="ocupada(f)" [ngModel]="f.fechaDocumento" (ngModelChange)="cambiar(f, 'fechaDocumento', $event)" /></label>
                    </div>
                    @if (f.asunto || f.remitente || f.ia) {
                      <div class="fila-form">
                        <label class="campo" style="flex:2 1 260px"><span>Asunto</span>
                          <input maxlength="2000" [disabled]="ocupada(f)" [ngModel]="f.asunto" (ngModelChange)="cambiar(f, 'asunto', $event)" /></label>
                        <label class="campo"><span>Remitente</span>
                          <input maxlength="300" [disabled]="ocupada(f)" [ngModel]="f.remitente" (ngModelChange)="cambiar(f, 'remitente', $event)" /></label>
                      </div>
                    }
                    <small class="tenue" style="display:block">{{ f.archivo.name }} · {{ tamano(f.archivo.size) }}</small>
                    <div class="alertas-qc">
                      @if (f.ia) { <span class="pastilla info"><app-icono nombre="compass" [tam]="12" />Sugerido por IA: revíselo</span> }
                      @switch (f.firmas) {
                        @case ('revisando') { <span class="pastilla"><app-icono nombre="refresh-cw" [tam]="12" class="giro" />Revisando firmas…</span> }
                        @case ('valida') { <span class="pastilla ok"><app-icono nombre="shield-check" [tam]="12" />Firma digital válida</span> }
                        @case ('sin_firma') {
                          @if (f.sinFirmaAceptada) { <span class="pastilla"><app-icono nombre="shield-off" [tam]="12" />Sin firma digital (aceptado)</span> }
                          @else {
                            <span class="pastilla aviso"><app-icono nombre="triangle-alert" [tam]="12" />Sin firma digital</span>
                            <button class="btn fantasma chico" type="button" (click)="aceptarSinFirma(f)" [disabled]="ocupada(f)">Aceptar</button>
                            <button class="btn fantasma chico" type="button" (click)="quitar(f)" [disabled]="ocupada(f)">Rechazar</button>
                          }
                        }
                      }
                      @if (f.estado === 'analizando') { <span class="pastilla"><app-icono nombre="refresh-cw" [tam]="12" class="giro" />Analizando…</span> }
                      @if (f.estado === 'error') { <span class="pastilla error"><app-icono nombre="circle-x" [tam]="12" />{{ f.mensaje }}</span> }
                    </div>
                    @if (f.estado === 'subiendo') {
                      <div class="barra" role="progressbar" [attr.aria-label]="'Carga de ' + f.archivo.name" [attr.aria-valuenow]="f.progreso" aria-valuemin="0" aria-valuemax="100"><span [style.width.%]="f.progreso"></span></div>
                      <small class="tenue">{{ f.progreso < 100 ? 'Enviando ' + f.progreso + ' %…' : 'Cifrando y guardando…' }}</small>
                    }
                  }
                </div>
                <div class="fila-btn">
                  @if (f.estado !== 'registrado') {
                    @if (ia.estado()?.configurado && ia.permite(comunes().nivelAcceso)) {
                      <button class="btn sec chico" type="button" (click)="sugerir(f)" [disabled]="ocupada(f) || trabajando()" [attr.aria-label]="'Completar con IA: ' + f.archivo.name"><app-icono nombre="compass" [tam]="14" /></button>
                    }
                    <button class="btn fantasma chico" type="button" (click)="quitar(f)" [disabled]="ocupada(f)" [attr.aria-label]="'Quitar ' + f.archivo.name"><app-icono nombre="x" [tam]="14" /></button>
                  }
                </div>
              </div>
            } @empty { <p class="tenue pequeno">Aún no hay archivos. Puede elegir muchos a la vez o arrastrar una carpeta de escaneos ya convertidos a PDF.</p> }
          </div>
        </div>
      </section>

      <section class="pila">
        <div class="tarjeta pila">
          <div class="tarjeta-cab"><div><h2>Datos comunes</h2><p>Se aplican a todos los archivos; el tipo y la fecha de cada fila mandan sobre los comunes.</p></div></div>
          <label class="campo"><span>Tipo documental común</span>
            <select name="tipo" [disabled]="trabajando()" [ngModel]="comunes().tipoDocumental" (ngModelChange)="comun('tipoDocumental', $event)">
              <option value="">Ninguno: indicarlo en cada archivo</option>
              @for (t of tipos(); track t.codigo) { <option [value]="t.codigo">{{ t.nombre }}</option> }
            </select></label>
          @if (recientes().length) {
            <div class="tipos-recientes" role="group" aria-label="Tipos que usa más">
              <small class="tenue">Los que más usa:</small>
              @for (t of recientes(); track t.codigo) {
                <button type="button" class="chip" [disabled]="trabajando()" [class.activo]="comunes().tipoDocumental === t.codigo" [attr.aria-pressed]="comunes().tipoDocumental === t.codigo" (click)="comun('tipoDocumental', t.codigo)">{{ t.nombre }}</button>
              }
            </div>
          }
          @if (tipoComun()?.descripcion; as dsc) { <small class="ayuda">{{ dsc }}</small> }

          @if (exigirExpediente()) {
          <label class="campo"><span>Expediente @if (exigirExpediente()) { <em>*</em> }</span>
            <app-selector name="expediente" [fuente]="expAbiertos" [placeholder]="exigirExpediente() ? 'Busque el expediente por código o título' : 'Sin expediente'"
              [ngModel]="comunes().expedienteId" (ngModelChange)="comun('expedienteId', $event)" [invalido]="!!errores()['expedienteId']" />
            @if (errores()['expedienteId']) { <small class="error-campo">{{ errores()['expedienteId'] }}</small> }
            @else if (comunes().expedienteId) { <small class="ayuda">Se foliarán en el expediente en el orden de la lista.</small> }</label>
          }
          <details class="mas-opciones" [open]="masAbierto()" (toggle)="masAbierto.set($any($event.target).open)">
            <summary><b>Más opciones</b> <small class="tenue">{{ resumenMas() }}</small></summary>
          <div class="pila">
          <label class="campo"><span>Nivel de acceso <em>*</em></span>
            <select name="nivel" [disabled]="trabajando()" [ngModel]="comunes().nivelAcceso" (ngModelChange)="comun('nivelAcceso', $event)">
              @for (n of nivelesPermitidos(); track n.codigo) { <option [value]="n.codigo">{{ n.nombre }}</option> }
            </select></label>
          <label class="campo"><span>Soporte</span>
            <select name="soporte" [disabled]="trabajando()" [ngModel]="comunes().soporte" (ngModelChange)="comun('soporte', $event)">
              @for (s of soportes(); track s.codigo) { <option [value]="s.codigo">{{ s.nombre }}</option> }
            </select></label>
          @if (!exigirExpediente()) {
          <label class="campo"><span>Expediente @if (exigirExpediente()) { <em>*</em> }</span>
            <app-selector name="expediente" [fuente]="expAbiertos" [placeholder]="exigirExpediente() ? 'Busque el expediente por código o título' : 'Sin expediente'"
              [ngModel]="comunes().expedienteId" (ngModelChange)="comun('expedienteId', $event)" [invalido]="!!errores()['expedienteId']" />
            @if (errores()['expedienteId']) { <small class="error-campo">{{ errores()['expedienteId'] }}</small> }
            @else if (comunes().expedienteId) { <small class="ayuda">Se foliarán en el expediente en el orden de la lista.</small> }</label>
          }
          <app-productor [heredado]="!!comunes().expedienteId" [errores]="errores()"
            [area]="comunes().areaProductoraId" (areaChange)="comun('areaProductoraId', $event)"
            [proceso]="comunes().procesoProductorId" (procesoChange)="comun('procesoProductorId', $event)" />
          @if (!comunes().expedienteId) {
            <label class="campo"><span>Serie documental</span>
              <app-selector name="serie" [opciones]="optSeriesAgr()" placeholder="Sin serie" [ngModel]="comunes().serie" (ngModelChange)="comun('serie', $event)" /></label>
          }
          <label class="campo"><span>Palabras clave comunes</span>
            <input name="claves" maxlength="500" placeholder="Separadas por coma" [ngModel]="comunes().palabrasClave" (ngModelChange)="comun('palabrasClave', $event)" /></label>
          </div>
          </details>
        </div>
        <div class="tarjeta pila">
          <div class="aviso-banda info pequeno"><app-icono nombre="lock-keyhole" />
            <div>Cada archivo se cifra con <b>AES-256-GCM</b> y su propia clave. Si uno falla, los demás siguen y puede reintentarlo.</div></div>
          @if (errores()['general']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] }}</div></div> }
          @if (subiendo()) { <small class="tenue">Registrando {{ cuenta().registrados + 1 }} de {{ totalCarga() }}…</small> }
          <button class="btn" type="button" (click)="registrar()" [disabled]="trabajando() || !cuenta().pendientes">
            <app-icono [nombre]="subiendo() ? 'refresh-cw' : 'save'" [tam]="16" [class.giro]="subiendo()" />
            {{ !cuenta().pendientes ? 'Registrar documentos' : cuenta().errores && !cuenta().listos ? 'Reintentar ' + cuenta().errores : 'Registrar ' + cuenta().pendientes + ' documento(s)' }}</button>
          @if (subiendo()) { <button class="btn sec" type="button" (click)="detener.set(true)" [disabled]="detener()">Detener después del actual</button> }
        </div>
      </section>
    </div>
  `,
})
export class CapturaVarios {
  protected readonly expAbiertos = inject(FuentesService).expedientes({ estado: 'Abierto' });
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly catalogos = inject(CatalogosService);
  private readonly config = inject(ConfiguracionService);
  private readonly sesion = inject(SesionService);
  private readonly seriesSrv = inject(SeriesService);
  private readonly productor = inject(ProductorService);
  protected readonly ia = inject(IaService);
  protected readonly tamano = tamanoLegible;
  protected readonly maxArchivos = MAX_ARCHIVOS;

  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly niveles = signal<ElementoCatalogo[]>([]);
  protected readonly soportes = signal<ElementoCatalogo[]>([]);
  protected readonly series = signal<OpcionSerie[]>([]);
  protected readonly comunes = signal({
    tipoDocumental: '', nivelAcceso: 'INT', soporte: 'ELE', expedienteId: inject(ActivatedRoute).snapshot.queryParamMap.get('expediente') ?? '', serie: '',
    areaProductoraId: '', procesoProductorId: '', palabrasClave: '',
  });
  protected readonly filas = signal<Fila[]>([]);
  protected readonly tipoComun = computed(() => this.tipos().find((t) => t.codigo === this.comunes().tipoDocumental) ?? null);
  private readonly usados = signal<string[]>(leerUsados());
  protected readonly recientes = computed(() => this.tipos().length > 4
    ? this.usados().map((c) => this.tipos().find((t) => t.codigo === c)).filter((t): t is ElementoCatalogo => !!t).slice(0, 5) : []);
  protected readonly masAbierto = signal(false);
  protected readonly resumenMas = computed(() => {
    const c = this.comunes();
    const nivel = this.niveles().find((n) => n.codigo === c.nivelAcceso)?.nombre ?? c.nivelAcceso;
    const exp = this.exigirExpediente() ? null : c.expedienteId ? 'En expediente' : 'Sin expediente';
    return [nivel, exp, this.soportes().find((x) => x.codigo === c.soporte)?.nombre].filter(Boolean).join(' · ');
  });
  protected readonly rechazados = signal<string[]>([]);
  /** Archivos rechazados por la revisión automática de firmas. */
  protected readonly firmasRechazadas = signal<string[]>([]);
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly encima = signal(false);
  protected readonly subiendo = signal(false);
  protected readonly analizando = signal(false);
  protected readonly analizados = signal(0);
  protected readonly porAnalizar = signal(0);
  protected readonly totalCarga = signal(0);
  protected readonly detener = signal(false);
  protected readonly trabajando = computed(() => this.subiendo() || this.analizando());
  private siguiente = 1;

  protected readonly maxMb = computed(() => Number(this.config.parametros()['almacenamiento.tamano_maximo_mb'] ?? 50));
  protected readonly extensiones = computed(() => (this.config.parametros()['almacenamiento.extensiones_permitidas'] ?? '').split(',').map((e) => e.trim()).filter(Boolean));
  protected readonly exigirExpediente = computed(() => this.config.parametros()['documentos.exigir_expediente'] === 'true');
  protected readonly nivelesPermitidos = computed(() => this.niveles().filter((n) => n.codigo !== 'RES' || this.sesion.tiene('documentos.restringidos')));
  protected readonly optSeriesAgr = computed(() =>
    opcionesSeries(seriesPorProductor(this.series(), this.productor.opciones(), this.comunes().areaProductoraId, this.comunes().procesoProductorId)));
  protected readonly cuenta = computed(() => {
    const f = this.filas();
    const registrados = f.filter((x) => x.estado === 'registrado').length;
    const errores = f.filter((x) => x.estado === 'error').length;
    return { registrados, errores, listos: f.filter((x) => x.estado === 'listo').length, pendientes: f.length - registrados };
  });

  constructor() {
    void this.ia.cargar();
    void this.seriesSrv.lista().then((s) => this.series.set(s)).catch(() => null);
    void this.catalogos.lista('tipo_documental').then((l) => this.tipos.set(l));
    void this.catalogos.lista('nivel_acceso').then((l) => this.niveles.set(l));
    void this.catalogos.lista('soporte').then((l) => this.soportes.set(l));
  }

  protected nombreTipo(codigo: string): string {
    return this.tipos().find((t) => t.codigo === codigo)?.nombre ?? '';
  }

  protected ocupada(f: Fila): boolean {
    return f.estado === 'analizando' || f.estado === 'subiendo';
  }

  protected comun(k: string, v: string): void {
    this.comunes.update((c) => ({ ...c, [k]: v }));
    this.errores.update((e) => ({ ...e, [k]: '', general: '' }));
  }

  protected cambiar(f: Fila, k: 'titulo' | 'tipoDocumental' | 'fechaDocumento' | 'asunto' | 'remitente', v: string): void {
    this.actualizar(f.id, { [k]: v, ...(f.estado === 'error' ? { estado: 'listo' as const, mensaje: '' } : {}) });
  }

  private actualizar(id: number, cambios: Partial<Fila>): void {
    this.filas.update((l) => l.map((x) => (x.id === id ? { ...x, ...cambios } : x)));
  }

  private fila(id: number): Fila | undefined {
    return this.filas().find((x) => x.id === id);
  }

  protected soltar(ev: DragEvent): void {
    ev.preventDefault();
    this.encima.set(false);
    if (!this.trabajando()) this.agregar(ev.dataTransfer?.files ?? null);
  }

  protected agregar(archivos: FileList | null): void {
    if (!archivos?.length) return;
    const rechazados: string[] = [];
    const nuevas: Fila[] = [];
    const ya = new Set(this.filas().map((f) => `${f.archivo.name}|${f.archivo.size}`));
    const hoy = hoyLocal();
    for (const a of Array.from(archivos)) {
      const ext = a.name.split('.').pop()?.toLowerCase() ?? '';
      if (this.extensiones().length && !this.extensiones().includes(ext)) { rechazados.push(`${a.name} (tipo no permitido)`); continue; }
      if (a.size > this.maxMb() * 1024 * 1024) { rechazados.push(`${a.name} (supera ${this.maxMb()} MB)`); continue; }
      if (a.size === 0) { rechazados.push(`${a.name} (vacío)`); continue; }
      if (ya.has(`${a.name}|${a.size}`)) { rechazados.push(`${a.name} (repetido)`); continue; }
      if (this.filas().length + nuevas.length >= MAX_ARCHIVOS) { rechazados.push(`${a.name} (máximo ${MAX_ARCHIVOS})`); continue; }
      ya.add(`${a.name}|${a.size}`);
      nuevas.push({
        id: this.siguiente++, archivo: a, titulo: a.name.replace(/\.[^.]+$/, '').replace(/[_-]+/g, ' ').trim().slice(0, 300), tipoDocumental: '',
        fechaDocumento: hoy, asunto: '', remitente: '', palabrasClave: '', estado: 'listo', progreso: 0, mensaje: '', ia: false, documentoId: null, codigo: null,
        firmas: 'revisando', sinFirmaAceptada: false,
      });
    }
    this.rechazados.set(rechazados);
    this.filas.update((l) => [...l, ...nuevas]);
    void this.revisarFirmasDe(nuevas.map((f) => f.id));
  }

  /** Valida las firmas de cada archivo nuevo: los que traen firmas no válidas se rechazan y se quitan de la lista. */
  private async revisarFirmasDe(ids: number[]): Promise<void> {
    const rechazadas: string[] = [];
    for (const id of ids) {
      const f = this.fila(id);
      if (!f) continue;
      try {
        const r = await revisarFirmas(this.http, f.archivo);
        if (rechazaArchivo(r)) { rechazadas.push(`${f.archivo.name}: ${r.mensaje}`); this.filas.update((l) => l.filter((x) => x.id !== id)); }
        else this.actualizar(id, { firmas: r.estado === 'valida' ? 'valida' : 'sin_firma' });
      } catch (e) {
        rechazadas.push(`${f.archivo.name}: ${mensajeError(e)}`);
        this.filas.update((l) => l.filter((x) => x.id !== id));
      }
    }
    if (rechazadas.length) {
      this.firmasRechazadas.update((l) => [...l, ...rechazadas]);
      this.avisos.error(`Se rechazaron ${rechazadas.length} documento(s) por tener firmas digitales no válidas.`);
    }
  }

  /** Archivos sin firma digital que la persona todavía no aceptó. */
  protected readonly sinFirmaPendientes = computed(() => this.filas().filter((f) => f.estado !== 'registrado' && f.firmas === 'sin_firma' && !f.sinFirmaAceptada));

  protected aceptarSinFirma(f?: Fila): void {
    const ids = new Set((f ? [f] : this.sinFirmaPendientes()).map((x) => x.id));
    this.filas.update((l) => l.map((x) => (ids.has(x.id) ? { ...x, sinFirmaAceptada: true } : x)));
    if (this.errores()['general']?.includes('sin firma')) this.errores.update((e) => ({ ...e, general: '' }));
  }

  protected rechazarSinFirma(): void {
    const ids = new Set(this.sinFirmaPendientes().map((x) => x.id));
    this.filas.update((l) => l.filter((x) => !ids.has(x.id)));
  }

  protected quitar(f: Fila): void {
    this.filas.update((l) => l.filter((x) => x.id !== f.id));
  }

  protected limpiar(): void {
    this.filas.update((l) => l.filter((x) => x.estado !== 'registrado'));
  }

  /** Pide a la IA los datos de un archivo; solo completa lo que la persona no escribió. */
  private async analizar(id: number): Promise<void> {
    const f = this.fila(id);
    if (!f || this.ocupada(f) || f.estado === 'registrado') return;
    this.actualizar(id, { estado: 'analizando', mensaje: '' });
    const form = new FormData();
    form.append('archivo', f.archivo, f.archivo.name);
    form.append('nivelAcceso', this.comunes().nivelAcceso);
    try {
      const s = await firstValueFrom(this.http.post<SugerenciaIa>('/api/ia/sugerencias', form));
      const x = this.fila(id)!;
      const tituloDeArchivo = x.titulo === f.archivo.name.replace(/\.[^.]+$/, '').replace(/[_-]+/g, ' ').trim().slice(0, 300);
      this.actualizar(id, {
        estado: 'listo', ia: true,
        titulo: (tituloDeArchivo && s.titulo ? s.titulo : x.titulo || s.titulo || '').slice(0, 300),
        tipoDocumental: x.tipoDocumental || (s.tipoDocumental && this.tipos().some((t) => t.codigo === s.tipoDocumental) ? s.tipoDocumental : ''),
        fechaDocumento: s.fechaDocumento ?? x.fechaDocumento, asunto: x.asunto || s.asunto || '', remitente: x.remitente || s.remitente || '',
        palabrasClave: x.palabrasClave || s.palabrasClave || '',
      });
    } catch (e) {
      this.actualizar(id, { estado: 'error', mensaje: `IA: ${mensajeError(e)}` });
    }
  }

  protected async sugerir(f: Fila): Promise<void> {
    this.analizando.set(true);
    this.analizados.set(0);
    this.porAnalizar.set(1);
    await this.analizar(f.id);
    this.analizando.set(false);
  }

  /** Analiza con IA todos los archivos aún sin registrar, de dos en dos. */
  protected async completarConIa(): Promise<void> {
    const ids = this.filas().filter((f) => f.estado === 'listo' || f.estado === 'error').map((f) => f.id);
    if (!ids.length) return;
    this.analizando.set(true);
    this.analizados.set(0);
    this.porAnalizar.set(ids.length);
    const cola = [...ids];
    const trabajador = async () => {
      for (let id = cola.shift(); id !== undefined; id = cola.shift()) {
        await this.analizar(id);
        this.analizados.update((n) => n + 1);
      }
    };
    await Promise.all([trabajador(), trabajador()]);
    this.analizando.set(false);
    const fallidos = this.filas().filter((f) => ids.includes(f.id) && f.estado === 'error').length;
    if (fallidos) this.avisos.error(`La IA no pudo analizar ${fallidos} archivo(s); complete sus datos a mano.`);
    else this.avisos.ok('Datos sugeridos por IA: revíselos antes de registrar.');
  }

  /** Valida y registra los archivos pendientes uno por uno (en orden, para respetar el foliado del expediente). */
  protected async registrar(): Promise<void> {
    const c = this.comunes();
    const errores: Record<string, string> = {};
    if (this.exigirExpediente() && !c.expedienteId) errores['expedienteId'] = 'La empresa exige asociar los documentos a un expediente.';
    let invalidas = 0;
    for (const f of this.filas()) {
      if (f.estado === 'registrado') continue;
      const falta = !f.titulo.trim() && !f.asunto.trim() ? 'Falta el título.' : !(f.tipoDocumental || c.tipoDocumental) ? 'Falta el tipo documental.' : '';
      if (falta) { invalidas++; this.actualizar(f.id, { estado: 'error', mensaje: falta }); }
      else if (f.estado === 'error' && (f.mensaje === 'Falta el título.' || f.mensaje === 'Falta el tipo documental.')) this.actualizar(f.id, { estado: 'listo', mensaje: '' });
    }
    if (invalidas) errores['general'] = `Complete los datos de ${invalidas} archivo(s) marcados.`;
    else if (this.filas().some((f) => f.estado !== 'registrado' && f.firmas === 'revisando')) errores['general'] = 'Espere: se están revisando las firmas digitales de los archivos.';
    else if (this.sinFirmaPendientes().length) errores['general'] = `${this.sinFirmaPendientes().length} archivo(s) no traen firma digital: acéptelos o recházelos antes de registrar.`;
    this.errores.set(errores);
    if (['serie', 'areaProductoraId', 'procesoProductorId', 'nivelAcceso'].some((k) => errores[k]) || (!this.exigirExpediente() && errores['expedienteId'])) this.masAbierto.set(true);
    if (Object.keys(errores).length) return;

    const ids = this.filas().filter((f) => f.estado !== 'registrado').map((f) => f.id);
    this.subiendo.set(true);
    this.detener.set(false);
    this.totalCarga.set(this.cuenta().registrados + ids.length);
    for (const id of ids) {
      if (this.detener()) break;
      const ok = await this.subir(id);
      if (!ok && this.errores()['general']) break;
    }
    this.subiendo.set(false);
    const k = this.cuenta();
    if (k.errores) this.avisos.error(`${k.errores} documento(s) no se registraron; revíselos y vuelva a intentar.`);
    else if (!k.pendientes) this.avisos.ok(`${k.registrados} documento(s) registrados y cifrados.`);
  }

  private subir(id: number): Promise<boolean> {
    const f = this.fila(id)!;
    const c = this.comunes();
    const form = new FormData();
    form.append('datos', JSON.stringify({
      titulo: f.titulo.trim() || f.asunto.trim().replace(/\s+/g, ' ').slice(0, 300), asunto: f.asunto || null, tipoDocumental: f.tipoDocumental || c.tipoDocumental, nivelAcceso: c.nivelAcceso, soporte: c.soporte || null,
      canalRecepcion: null, remitente: f.remitente || null, destinatario: null, fechaDocumento: f.fechaDocumento || null,
      palabrasClave: [c.palabrasClave, f.palabrasClave].filter(Boolean).join(', ').slice(0, 500) || null, expedienteId: c.expedienteId || null,
      serie: c.expedienteId ? null : c.serie || null,
      areaProductoraId: c.expedienteId ? null : c.areaProductoraId || null, procesoProductorId: c.expedienteId ? null : c.procesoProductorId || null,
    }));
    form.append('archivo', f.archivo, f.archivo.name);
    this.actualizar(id, { estado: 'subiendo', progreso: 0, mensaje: '' });
    return new Promise((fin) => {
      this.http.post<{ id: string; codigo: string }>('/api/documentos', form, { reportProgress: true, observe: 'events' }).subscribe({
        next: (ev) => {
          if (ev.type === HttpEventType.UploadProgress && ev.total) this.actualizar(id, { progreso: Math.round((ev.loaded / ev.total) * 100) });
          if (ev.type === HttpEventType.Response && ev.body) { guardarUsado(f.tipoDocumental || c.tipoDocumental); this.actualizar(id, { estado: 'registrado', documentoId: ev.body.id, codigo: ev.body.codigo }); fin(true); }
        },
        error: (e: unknown) => {
          const campos = erroresCampo(e);
          // Un error de los datos comunes (expediente, serie, nivel…) fallaría igual en todos: se detiene y se muestra arriba.
          const comunes = Object.keys(campos).filter((k) => !['titulo', 'archivo', 'tipoDocumental', 'fechaDocumento', 'asunto', 'remitente'].includes(k));
          if (comunes.length) this.errores.set({ ...campos, general: comunes.map((k) => campos[k]).join(' ') });
          this.actualizar(id, { estado: 'error', mensaje: Object.values(campos)[0] ?? mensajeError(e) });
          fin(false);
        },
      });
    });
  }
}
