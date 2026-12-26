import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, input, signal, untracked, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ConfiguracionService } from '@core/configuracion.service';
import { CatalogosService, OpcionExpediente, descargarProtegido } from '@core/documentos';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { ElementoCatalogo } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { Borrador as ModeloBorrador, CLASE_ESTADO_BORRADOR, NOMBRE_ESTADO_BORRADOR, PersonaOpcion, VariablePlantilla, atendidasTexto } from '@core/produccion';
import { SesionService } from '@core/sesion.service';
import { FechaPipe } from '@shared/comunes';
import { Productor } from '@shared/productor';
import { Icono } from '@shared/icono';
import { CredencialFirma, Reautenticar } from '@shared/reautenticar';
import { Selector } from '@shared/selector';
import { FuentesService, opcionDe } from '@core/fuentes';
import { OficinaService } from '@core/oficina';
import { EditorOficinaComponente } from '@shared/editor-oficina';
import { Corresponsales } from '@shared/corresponsales';
import { BorradorFormulario } from './borrador-formulario';
import { HistorialRevision } from './historial-revision';

import { preguntar } from '@shared/pregunta';
import { UsarComoBase } from './usar-como-base';
interface Form {
  titulo: string; tipoDocumental: string; nivelAcceso: string; destinatario: string; asunto: string; cuerpo: string; expedienteId: string; firmanteId: string;
  areaProductoraId: string; procesoProductorId: string;
}

@Component({
  selector: 'app-borrador',
  imports: [FormsModule, RouterLink, Icono, FechaPipe, Reautenticar, Productor, Selector, EditorOficinaComponente, Corresponsales, BorradorFormulario, HistorialRevision],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(document:keydown.control.s)': 'atajoGuardar($event)' },
  template: `
    @if (error()) {
      <section class="tarjeta vacio grande"><span class="ico-c error"><app-icono nombre="pen-line" [tam]="26" /></span><h1>{{ error() }}</h1>
        <a class="btn" routerLink="/redactar">Ir a redacción</a></section>
    } @else if (formulario()) {
      <!-- Plantilla de formulario: datos, cuerpo con formato, armado, firma digital y envío. -->
      <app-borrador-formulario [id]="id()" />
    } @else if (b(); as b) {
      <div class="pagina-cab">
        <div>
          <a class="btn fantasma chico" routerLink="/redactar" style="margin-left:-.6rem"><app-icono nombre="arrow-left" [tam]="14" />Redacción</a>
          <div class="ceja">{{ b.plantilla ?? 'Sin plantilla' }} · {{ b.autor }} @if (b.respondeAId) { · respuesta a <a class="mono" [routerLink]="['/documentos', b.respondeAId]">{{ b.respondeA }}</a> }</div>
          <h1>{{ f().titulo || 'Sin título' }}</h1>
          <div class="fila-btn" style="margin-top:6px"><span [class]="'pastilla ' + clase()">{{ nombreEstado() }}</span>
            @if (editable()) { <small class="tenue">{{ guardando() ? 'Guardando…' : sucio() ? 'Cambios sin guardar' : 'Guardado' }}</small> }</div>
        </div>
        <div class="fila-btn">
          @if (sesion.tiene('documentos.crear')) {
            <button class="btn sec" type="button" (click)="usarComoBase()" title="Borrador nuevo con el mismo tipo, destinatarios y cuerpo"><app-icono nombre="copy" [tam]="16" />Usar como base</button>
            <button class="btn fantasma" type="button" (click)="guardarModelo()" title="Guardarlo con un nombre para empezar desde él en «Nuevo documento»"><app-icono nombre="star" [tam]="16" />Guardar como modelo</button> }
          <button class="btn sec" type="button" (click)="vistaPrevia()"><app-icono nombre="eye" [tam]="16" />Vista previa</button>
          @if (editable()) { <button class="btn sec" type="button" (click)="guardar()" [disabled]="!sucio() || guardando()"><app-icono nombre="save" [tam]="16" />Guardar</button> }
        </div>
      </div>

      @if (b.estado === 'Devuelto' && b.observacionRevision) {
        <div class="aviso-banda aviso" style="margin-bottom:1rem"><app-icono nombre="undo-2" /><div><b>Devuelto para ajustes:</b> {{ b.observacionRevision }}
          <small class="tenue">Ajústelo y vuelva a enviarlo; el historial muestra quién lo devolvió.</small></div></div> }
      @if (corrigiendo()) {
        <div class="aviso-banda info" style="margin-bottom:1rem"><app-icono nombre="pencil" /><div><b>Está corrigiendo el documento.</b>
          Puede cambiar todo. Al aprobarlo y firmarlo, {{ b.autor }} recibe el aviso con lo que cambió.</div></div> }
      @if (b.estado === 'Emitido') {
        <div class="aviso-banda ok" style="margin-bottom:1rem"><app-icono nombre="circle-check" />
          <div><b>Emitido como <span class="mono">{{ b.codigoDocumento }}</span>.</b> <a [routerLink]="['/documentos', b.documentoId]">Ver el documento firmado</a></div></div> }

      <div class="rejilla r-principal" [class.r-word]="b.word">
        <section class="tarjeta pila">
          <div class="rejilla-campos">
            <label class="campo" style="grid-column:1/-1"><span>Título <em>*</em></span>
              <input name="titulo" maxlength="300" [ngModel]="f().titulo" (ngModelChange)="campo('titulo', $event)" [disabled]="!editable()" /></label>
            <label class="campo"><span>Tipo documental</span>
              <select name="tipo" [ngModel]="f().tipoDocumental" (ngModelChange)="campo('tipoDocumental', $event)" [disabled]="!editable()">
                @for (t of tipos(); track t.codigo) { <option [value]="t.codigo">{{ t.nombre }}</option> }</select></label>
            <label class="campo"><span>Nivel de acceso</span>
              <select name="nivel" [ngModel]="f().nivelAcceso" (ngModelChange)="campo('nivelAcceso', $event)" [disabled]="!editable()">
                @for (n of niveles(); track n.codigo) { <option [value]="n.codigo">{{ n.nombre }}</option> }</select>
              @if (errores()['nivelAcceso']) { <small class="error-campo">{{ errores()['nivelAcceso'] }}</small> }</label>
            <div class="campo"><span id="et-dest">Destinatarios</span>
              <app-corresponsales name="dest" multiple aria-labelledby="et-dest" [ngModel]="f().destinatario" (ngModelChange)="campo('destinatario', $event)" [disabled]="!editable()" /></div>
            <label class="campo"><span>Asunto</span>
              <input name="asunto" maxlength="500" [ngModel]="f().asunto" (ngModelChange)="campo('asunto', $event)" [disabled]="!editable()" /></label>
          </div>
          @if (b.word) {
            <app-editor-oficina [url]="'/api/borradores/' + b.id + '/editor' + (corrigiendo() ? '?corregir=true' : '')" [recarga]="recargaEditor()" (cambio)="editando.set($event)" aria-label="Contenido del documento">
              @if (editando()) { <small class="tenue">Guardando cambios…</small> }
              <button class="btn fantasma chico" type="button" (click)="descargarWord()"><app-icono nombre="download" [tam]="14" />Descargar .docx</button>
              @if (editable()) {
                <label class="btn fantasma chico" title="Reemplaza el contenido con un .docx trabajado en Word de escritorio">
                  <app-icono nombre="upload" [tam]="14" />Subir desde Word
                  <input type="file" accept=".docx,application/vnd.openxmlformats-officedocument.wordprocessingml.document" hidden (change)="subirWord($any($event.target))" /></label>
              }
            </app-editor-oficina>
            <small class="ayuda">Las variables como <span class="mono">{{ llave('destinatario') }}</span> se completan con los datos de arriba al emitir; el consecutivo, la fecha y la firma se agregan solos.</small>
            @if (b.variablesPendientes.length) {
              <small class="error-campo">Variables por completar: @for (v of b.variablesPendientes; track v) { <span class="mono">{{ llave(v) }}</span> }</small> }
            @if (errores()['cuerpo']) { <small class="error-campo">{{ errores()['cuerpo'] }}</small> }
          } @else {
          @if (oficina.disponible() && editable()) {
            <div class="aviso-banda info pequeno"><app-icono nombre="file-text" /><div>
              <b>¿Necesita formato?</b> Pase este borrador al editor de Word: tablas, imágenes, estilos, encabezados, control de cambios y comentarios.
              <button class="btn sec chico" type="button" (click)="pasarAWord()" [disabled]="ocupado()">Pasar al editor de Word</button></div></div>
          }
          <div class="campo">
            <div class="fila-btn" style="justify-content:space-between;align-items:end">
              <label for="cuerpo-borrador" style="font-size:.8rem;font-weight:600">Contenido</label>
              @if (editable()) {
                <span class="fila-btn">
                  <button class="btn fantasma chico" type="button" (click)="insertar('**', '**')" title="Negrita" aria-label="Negrita"><b aria-hidden="true">N</b></button>
                  <button class="btn fantasma chico" type="button" (click)="insertar('\n- ', '')" title="Viñeta" aria-label="Viñeta"><app-icono nombre="list-checks" [tam]="14" /></button>
                  <select class="chico" aria-label="Insertar variable" (change)="variable($any($event.target)); $any($event.target).value = ''">
                    <option value="">Insertar variable…</option>
                    @for (v of variables(); track v.nombre) { <option [value]="v.nombre">{{ v.descripcion }}</option> }</select>
                </span>
              }
            </div>
            <textarea #area id="cuerpo-borrador" aria-describedby="ayuda-cuerpo" name="cuerpo" rows="18" maxlength="100000" class="editor" [ngModel]="f().cuerpo" (ngModelChange)="campo('cuerpo', $event)" [disabled]="!editable()"
              placeholder="Escriba el documento."></textarea>
            <small class="ayuda" id="ayuda-cuerpo">Línea en blanco = párrafo nuevo; «- » = viñeta; **texto** = negrita.</small>
            @if (b.variablesPendientes.length) {
              <small class="error-campo">Variables por completar: @for (v of b.variablesPendientes; track v) { <span class="mono">{{ llave(v) }}</span> }</small> }
            @if (errores()['cuerpo']) { <small class="error-campo">{{ errores()['cuerpo'] }}</small> }
          </div>
          }
        </section>

        <div class="pila">
          <section class="tarjeta pila">
            <div class="tarjeta-cab"><h2>Circuito</h2></div>
            <ol class="pasos">
              <li [class.hecho]="b.estado !== 'Borrador'"><b>Redacción</b><small>{{ b.autor }} · {{ b.creadoEn | fecha }}</small></li>
              @if (exigeRevision() || b.revisor) {
                <li [class.hecho]="b.estado === 'Aprobado' || b.estado === 'Emitido'" [class.actual]="b.estado === 'EnRevision'">
                  <b>Revisión</b><small>{{ b.revisor ?? 'Sin asignar' }}@if (b.revisadoEn) { · {{ b.revisadoEn | fecha }} }</small></li> }
              <li [class.hecho]="b.estado === 'Emitido'" [class.actual]="b.estado === 'Aprobado'"><b>Firma y emisión</b><small>{{ b.firmante ?? b.autor }}</small></li>
            </ol>
            <label class="campo"><span>Firma</span>
              <app-selector name="firmante" [opciones]="optFirmantes()" [placeholder]="esAutor() ? 'Yo (' + b.autor + ')' : (b.autor ?? '')"
                [disabled]="!editable()" [ngModel]="f().firmanteId" (ngModelChange)="campo('firmanteId', $event)" vacio="Nadie más tiene permiso de firma." />
              @if (errores()['firmanteId']) { <small class="error-campo">{{ errores()['firmanteId'] }}</small> }</label>
            <label class="campo"><span>Expediente</span>
              <app-selector name="exp" [fuente]="expAbiertos" placeholder="Sin expediente" [disabled]="!editable()"
                [ngModel]="f().expedienteId" (ngModelChange)="campo('expedienteId', $event)" />
              @if (errores()['expedienteId']) { <small class="error-campo">{{ errores()['expedienteId'] }}</small> }</label>
            @if (editable()) {
              <app-productor [heredado]="!!f().expedienteId" [sugerir]="false" [errores]="errores()"
                [area]="f().areaProductoraId" (areaChange)="campo('areaProductoraId', $event)"
                [proceso]="f().procesoProductorId" (procesoChange)="campo('procesoProductorId', $event)" />
            }

            @if (esAutor() && editable()) {
              <label class="campo"><span>Revisor</span>
                <app-selector name="rev" [opciones]="optRevisores()" placeholder="Busque quién revisa por nombre, cargo o unidad"
                  [ngModel]="revisorId()" (ngModelChange)="revisorId.set($event)" vacio="Nadie más tiene permiso de revisión." /></label>
              <div class="fila-btn">
                <button class="btn" type="button" (click)="enviar()" [disabled]="!revisorId() || ocupado()"><app-icono nombre="send" [tam]="16" />Enviar a revisión</button>
                @if (!exigeRevision() && soyFirmante()) { <button class="btn sec" type="button" (click)="emitir()"><app-icono nombre="pen-line" [tam]="16" />Emitir y firmar</button> }
                <button class="btn fantasma" type="button" (click)="descartar()">Descartar</button>
              </div>
            }
            @if (b.estado === 'EnRevision' && soyRevisor()) {
              <label class="campo"><span>Observación</span>
                <textarea name="obs" rows="3" maxlength="1000" [ngModel]="observacion()" (ngModelChange)="observacion.set($event)" aria-describedby="ayuda-obs"></textarea>
                <small class="ayuda" id="ayuda-obs">Obligatoria si lo devuelve.</small></label>
              <div class="fila-btn">
                <button class="btn" type="button" (click)="revisar(true)" [disabled]="ocupado()"><app-icono nombre="circle-check" [tam]="16" />Aprobar</button>
                <button class="btn sec" type="button" (click)="revisar(false)" [disabled]="ocupado() || !observacion().trim()"><app-icono nombre="undo-2" [tam]="16" />Devolver</button>
              </div>
            }
            @if (firmanteRecibe()) {
              <!-- Le llegó para firmar: lo aprueba y firma, lo corrige ahí mismo o lo devuelve al autor con un comentario. -->
              @if (devuelve()) {
                <label class="campo"><span>Qué debe ajustar {{ b.autor }} <em>*</em></span>
                  <textarea name="obs-firma" rows="3" maxlength="1000" [ngModel]="observacion()" (ngModelChange)="observacion.set($event)" aria-describedby="ayuda-obs-firma"></textarea>
                  <small class="ayuda" id="ayuda-obs-firma">Se lo devuelve con este comentario para que lo ajuste y se lo vuelva a enviar.</small></label>
                <div class="fila-btn">
                  <button class="btn sec" type="button" (click)="devolverFirma()" [disabled]="ocupado() || !observacion().trim()"><app-icono nombre="undo-2" [tam]="16" />Devolver a {{ b.autor }}</button>
                  <button class="btn fantasma" type="button" (click)="devuelve.set(false)">Cancelar</button>
                </div>
              } @else {
                <div class="fila-btn">
                  <button class="btn" type="button" (click)="emitir()" [disabled]="ocupado()"><app-icono nombre="signature" [tam]="16" />Aprobar y firmar{{ b.enSuplenciaDe ? ' en suplencia' : '' }}</button>
                  @if (b.enSuplenciaDe) {
                  } @else if (corrigiendo()) {
                    <button class="btn sec" type="button" (click)="terminarCorreccion()" [disabled]="guardando()"><app-icono nombre="save" [tam]="16" />Terminar corrección</button>
                  } @else {
                    <button class="btn sec" type="button" (click)="corrigiendo.set(true)"><app-icono nombre="pencil" [tam]="16" />Corregir</button>
                  }
                  <button class="btn sec" type="button" (click)="devuelve.set(true)"><app-icono nombre="undo-2" [tam]="16" />Devolver</button>
                </div>
                @if (!corrigiendo()) { <small class="tenue">Si algo no está bien, corríjalo usted mismo o devuélvaselo a {{ b.autor }} con un comentario.</small> }
              }
            } @else if (b.estado === 'Aprobado' && soyFirmante()) {
              <button class="btn" type="button" (click)="emitir()"><app-icono nombre="pen-line" [tam]="16" />Emitir y firmar</button>
            } @else if (b.estado === 'Aprobado') { <small class="tenue">Aprobado: queda pendiente la firma de {{ b.firmante ?? b.autor }}.</small> }
            @if (b.estado === 'EnRevision' && !soyRevisor()) { <small class="tenue">En revisión por {{ b.revisor }} desde {{ b.enviadoEn | fecha }}.</small> }
          </section>
          <app-historial-revision [id]="b.id" [recarga]="b.revision" />
        </div>
      </div>
      <app-reautenticar titulo="Emitir y firmar" accion="Emitir y firmar" />
    }
  `,
})
export class Borrador {
  protected readonly expAbiertos = inject(FuentesService).expedientes({ estado: 'Abierto' });
  readonly id = input.required<string>();
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly avisos = inject(NotificacionesService);
  private readonly comoBase = inject(UsarComoBase);
  private readonly config = inject(ConfiguracionService);
  private readonly catalogos = inject(CatalogosService);
  protected readonly sesion = inject(SesionService);
  private readonly area = viewChild<ElementRef<HTMLTextAreaElement>>('area');
  protected readonly oficina = inject(OficinaService);
  /** El editor se vuelve a abrir al cambiar de estado o de archivo (otra sesión de edición). */
  private readonly sesionEditor = signal(0);
  protected readonly recargaEditor = computed(() => `${this.b()?.estado}|${this.sesionEditor()}|${this.corrigiendo()}`);
  protected readonly editando = signal(false);
  private readonly reaut = viewChild(Reautenticar);

  protected readonly b = signal<ModeloBorrador | null>(null);
  protected readonly f = signal<Form>({
    titulo: '', tipoDocumental: '', nivelAcceso: 'INT', destinatario: '', asunto: '', cuerpo: '', expedienteId: '', firmanteId: '', areaProductoraId: '', procesoProductorId: '',
  });
  protected readonly error = signal('');
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly sucio = signal(false);
  protected readonly guardando = signal(false);
  protected readonly ocupado = signal(false);
  protected readonly revisorId = signal('');
  protected readonly observacion = signal('');
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly niveles = signal<ElementoCatalogo[]>([]);
  protected readonly expedientes = signal<OpcionExpediente[]>([]);
  protected readonly revisores = signal<PersonaOpcion[]>([]);
  protected readonly firmantes = signal<PersonaOpcion[]>([]);
  protected readonly optFirmantes = computed(() => this.firmantes().filter((p) => p.id !== this.b()?.autorId).map(opcionDe.persona));
  protected readonly optRevisores = computed(() => this.revisores().filter((p) => p.id !== this.b()?.autorId).map(opcionDe.persona));
  protected readonly variables = signal<VariablePlantilla[]>([]);
  private espera: ReturnType<typeof setTimeout> | undefined;

  private readonly yo = computed(() => this.sesion.usuario()?.id);
  protected readonly esAutor = computed(() => this.b()?.autorId === this.yo());
  protected readonly soyRevisor = computed(() => this.b()?.revisorId === this.yo());
  protected readonly soyFirmante = computed(() => { const f = this.b()?.firmanteId ?? this.b()?.autorId; return (f === this.yo() || (!!f && f === this.b()?.enSuplenciaDeId)) && this.sesion.tiene('documentos.firmar'); });
  /** Le llegó para firmar y no lo redactó: lo aprueba y firma, lo corrige o lo devuelve. */
  protected readonly firmanteRecibe = computed(() => this.b()?.estado === 'Aprobado' && !this.esAutor() && this.soyFirmante());
  /** Quien firma pidió corregirlo: puede cambiar todo antes de aprobarlo. */
  protected readonly corrigiendo = signal(false);
  protected readonly devuelve = signal(false);
  protected readonly editable = computed(() => ((this.esAutor() && (this.b()?.estado === 'Borrador' || this.b()?.estado === 'Devuelto'))
    || (this.firmanteRecibe() && this.corrigiendo())) && !this.formulario());
  protected readonly formulario = computed(() => { const h = this.b()?.cuerpoHtml; return h !== null && h !== undefined; });
  protected readonly exigeRevision = computed(() => this.config.parametro('redaccion.exigir_revision') !== 'false');
  protected readonly nombreEstado = computed(() => (this.b() ? NOMBRE_ESTADO_BORRADOR[this.b()!.estado] : ''));
  protected readonly clase = computed(() => (this.b() ? CLASE_ESTADO_BORRADOR[this.b()!.estado] : ''));

  constructor() {
    void this.catalogos.lista('tipo_documental').then((l) => this.tipos.set(l));
    void this.catalogos.lista('nivel_acceso').then((l) => this.niveles.set(l.filter((n) => n.codigo !== 'RES' || this.sesion.tiene('documentos.restringidos'))));
    void firstValueFrom(this.http.get<PersonaOpcion[]>('/api/borradores/personas', { params: { permiso: 'documentos.revisar' } })).then((l) => this.revisores.set(l)).catch(() => undefined);
    void firstValueFrom(this.http.get<PersonaOpcion[]>('/api/borradores/personas', { params: { permiso: 'documentos.firmar' } })).then((l) => this.firmantes.set(l)).catch(() => undefined);
    void firstValueFrom(this.http.get<VariablePlantilla[]>('/api/plantillas/variables')).then((l) => this.variables.set(l)).catch(() => undefined);
    // Guardado automático: 1,5 s después del último cambio.
    effect(() => {
      this.f();
      if (!untracked(() => this.sucio() && this.editable())) return;
      clearTimeout(this.espera);
      this.espera = setTimeout(() => void this.guardar(), 1500);
    });
  }

  ngOnInit(): void {
    void this.cargar();
    void this.oficina.estado();
  }

  private async cargar(): Promise<void> {
    try {
      const b = await firstValueFrom(this.http.get<ModeloBorrador>(`/api/borradores/${this.id()}`));
      this.b.set(b);
      this.f.set({ titulo: b.titulo, tipoDocumental: b.tipoDocumental, nivelAcceso: b.nivelAcceso, destinatario: b.destinatario ?? '', asunto: b.asunto ?? '',
        cuerpo: b.cuerpo, expedienteId: b.expedienteId ?? '', firmanteId: b.firmanteId ?? '',
        areaProductoraId: b.areaProductoraId ?? '', procesoProductorId: b.procesoProductorId ?? '' });
      this.revisorId.set(b.revisorId ?? '');
      this.sucio.set(false);
      if (b.estado !== 'Aprobado') { this.corrigiendo.set(false); this.devuelve.set(false); }
    } catch (e) {
      this.error.set(mensajeError(e, 'No se pudo abrir el borrador.'));
    }
  }

  protected campo<K extends keyof Form>(k: K, v: Form[K]): void {
    this.f.update((x) => ({ ...x, [k]: v }));
    this.sucio.set(true);
  }

  protected atajoGuardar(ev: Event): void {
    ev.preventDefault();
    if (this.editable()) void this.guardar();
  }

  protected async guardarModelo(): Promise<void> {
    if (this.editable() && this.sucio() && !(await this.guardar())) return;
    await this.comoBase.guardarModelo({ borradorId: this.id() }, this.f().titulo || '');
  }

  /** Copia lo guardado: si hay cambios pendientes, se guardan antes. */
  protected async usarComoBase(): Promise<void> {
    if (this.editable() && this.sucio() && !(await this.guardar())) return;
    await this.comoBase.crear({ borradorId: this.id() });
  }

  async guardar(): Promise<boolean> {
    const b = this.b();
    if (!b || !this.editable()) return true;
    if (!this.sucio()) return true;
    if (this.guardando()) return false;
    clearTimeout(this.espera);
    this.guardando.set(true);
    const f = this.f();
    try {
      const r = await firstValueFrom(this.http.put<{ revision: number }>(`/api/borradores/${b.id}`, {
        titulo: f.titulo.trim() || 'Sin título', tipoDocumental: f.tipoDocumental, nivelAcceso: f.nivelAcceso, destinatario: f.destinatario || null,
        asunto: f.asunto || null, cuerpo: f.cuerpo, expedienteId: f.expedienteId || null, firmanteId: f.firmanteId || null, revision: b.revision,
        areaProductoraId: f.expedienteId ? null : f.areaProductoraId || null, procesoProductorId: f.expedienteId ? null : f.procesoProductorId || null,
      }));
      this.errores.set({});
      // Si cambió algo mientras se guardaba, queda sucio para el siguiente guardado.
      const igual = JSON.stringify(f) === JSON.stringify(this.f());
      const fresco = await firstValueFrom(this.http.get<ModeloBorrador>(`/api/borradores/${b.id}`));
      this.b.set({ ...fresco, revision: r.revision });
      if (igual && fresco.cuerpo !== f.cuerpo) this.f.update((x) => ({ ...x, cuerpo: fresco.cuerpo }));
      this.sucio.set(!igual);
      return true;
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : {});
      if (!Object.keys(c).length) this.avisos.error(mensajeError(e));
      return false;
    } finally {
      this.guardando.set(false);
    }
  }

  protected insertar(antes: string, despues: string): void {
    const a = this.area()?.nativeElement;
    if (!a) return;
    const [i, j] = [a.selectionStart, a.selectionEnd];
    const v = this.f().cuerpo;
    this.campo('cuerpo', v.slice(0, i) + antes + v.slice(i, j) + despues + v.slice(j));
    setTimeout(() => { a.focus(); a.setSelectionRange(i + antes.length, j + antes.length); });
  }

  protected llave = (v: string) => '{' + '{' + v + '}' + '}';

  protected variable(sel: HTMLSelectElement): void {
    if (sel.value) this.insertar(`{{${sel.value}}}`, '');
  }

  protected async vistaPrevia(): Promise<void> {
    if (!(await this.guardar())) return;
    try {
      await descargarProtegido(this.http, `/api/borradores/${this.id()}/vista-previa`, 'vista-previa.pdf', true);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  private async accion(fn: () => Promise<unknown>, ok: string): Promise<void> {
    this.ocupado.set(true);
    try {
      await fn();
      this.avisos.ok(ok);
      await this.cargar();
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(c);
      this.avisos.error(Object.values(c)[0] ?? mensajeError(e));
    } finally {
      this.ocupado.set(false);
    }
  }

  protected async pasarAWord(): Promise<void> {
    if (!(await this.guardar())) return;
    await this.accion(() => firstValueFrom(this.http.post(`/api/borradores/${this.id()}/word`, {})), 'Listo: ahora puede redactarlo en el editor de Word.');
  }

  protected async descargarWord(): Promise<void> {
    try {
      await descargarProtegido(this.http, `/api/borradores/${this.id()}/word`, `${this.f().titulo || 'borrador'}.docx`);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async subirWord(entrada: HTMLInputElement): Promise<void> {
    const archivo = entrada.files?.[0];
    entrada.value = '';
    if (!archivo) return;
    if (!await preguntar(`¿Reemplazar el contenido del borrador con «${archivo.name}»? Lo que haya en el editor se sustituye por ese archivo.`)) return;
    const datos = new FormData();
    datos.append('archivo', archivo);
    await this.accion(() => firstValueFrom(this.http.put(`/api/borradores/${this.id()}/word`, datos)), 'Documento de Word cargado.');
    this.sesionEditor.update((n) => n + 1);
  }

  protected async enviar(): Promise<void> {
    if (!(await this.guardar())) return;
    await this.accion(() => firstValueFrom(this.http.post(`/api/borradores/${this.id()}/enviar`, { revisorId: this.revisorId() })), 'Enviado a revisión.');
  }

  protected async revisar(aprobar: boolean): Promise<void> {
    await this.accion(() => firstValueFrom(this.http.post(`/api/borradores/${this.id()}/${aprobar ? 'aprobar' : 'devolver'}`, { observacion: this.observacion().trim() || null })),
      aprobar ? 'Borrador aprobado.' : 'Devuelto a quien lo redactó.');
  }

  /** Guarda lo corregido y vuelve a la lectura (sigue pendiente de su firma). */
  protected async terminarCorreccion(): Promise<void> {
    if (await this.guardar()) this.corrigiendo.set(false);
  }

  /** Quien firma lo devuelve al autor con el comentario; lo que ya corrigió queda en el documento y en el historial. */
  protected async devolverFirma(): Promise<void> {
    if (!(await this.guardar())) return;
    await this.accion(() => firstValueFrom(this.http.post(`/api/borradores/${this.id()}/devolver-firma`, { observacion: this.observacion().trim() })),
      `Devuelto a ${this.b()?.autor ?? 'quien lo redactó'} para ajustes.`);
    this.observacion.set('');
  }

  protected async descartar(): Promise<void> {
    if (!await preguntar('¿Descartar este borrador?')) return;
    await this.accion(() => firstValueFrom(this.http.post(`/api/borradores/${this.id()}/descartar`, {})), 'Borrador descartado.');
    void this.router.navigate(['/redactar']);
  }

  protected async emitir(): Promise<void> {
    if (!(await this.guardar())) return;
    this.reaut()?.pedir('Se asignará el consecutivo, se generará el PDF con su firma y quedará registrado y cifrado. No se podrá modificar después.',
      async (c: CredencialFirma) => {
        const r = await firstValueFrom(this.http.post<{ documentoId: string; codigo: string; codigoVerificacion: string; atendidas?: number }>(`/api/borradores/${this.id()}/emitir`, c));
        this.avisos.ok(`Emitido ${r.codigo}. Código de verificación ${r.codigoVerificacion}.${atendidasTexto(r.atendidas)}`);
        void this.router.navigate(['/documentos', r.documentoId]);
      });
  }
}
