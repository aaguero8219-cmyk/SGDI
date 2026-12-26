import { Pestanas } from '@shared/pestanas';
import { HttpClient, HttpParams } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import {
  ActaDetalle, ActaLista, EstadoActa, ExpedienteRetencion, NOMBRE_ACTA, NOMBRE_DISPOSICION, NOMBRE_ESTADO_ACTA, NOMBRE_FASE, ResumenRetencion, TipoActa,
  clasePastillaFase,
} from '@core/archivo';
import { descargarProtegido, tamanoLegible } from '@core/documentos';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { ConfiguracionService } from '@core/configuracion.service';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { Cajon, FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';
import { Selector } from '@shared/selector';
import { FuentesService } from '@core/fuentes';

import { preguntar } from '@shared/pregunta';
type Vista = 'pendientes' | 'proximos' | 'bloqueados' | 'actas';
type Dialogo =
  | { modo: 'acta'; tipo: TipoActa; ids: string[] }
  | { modo: 'bloqueo'; exp: ExpedienteRetencion }
  | { modo: 'rechazo'; acta: ActaDetalle }
  | { modo: 'ejecutar'; acta: ActaDetalle };

@Component({
  selector: 'app-retencion',
  imports: [Pestanas, FormsModule, RouterLink, Icono, Vacio, Cajon, FechaPipe, Nivel, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Gestión de archivo</div><h1>Retención y disposición</h1>
        <p>Los plazos de la tabla de retención corren desde el cierre de cada expediente. Las actas las propone el archivo y las aprueba otra persona.</p></div>
    </div>

    @if (resumen(); as r) {
      <section class="rejilla r-4 kpis" style="margin-bottom:1.2rem" aria-label="Situación del archivo">
        <button class="tarjeta kpi enlace-tarjeta" type="button" [class.aviso]="r.porTransferir > 0" (click)="vista.set('pendientes')">
          <span class="etq"><app-icono nombre="arrow-right-left" />Por transferir</span><span class="val">{{ r.porTransferir }}</span><small>vencieron en gestión</small></button>
        <button class="tarjeta kpi enlace-tarjeta" type="button" [class.urgente]="r.porDisponer > 0" (click)="vista.set('pendientes')">
          <span class="etq"><app-icono nombre="hourglass" />Por disponer</span><span class="val">{{ r.porDisponer }}</span><small>vencieron en el central</small></button>
        <button class="tarjeta kpi enlace-tarjeta" type="button" (click)="vista.set('proximos')">
          <span class="etq"><app-icono nombre="calendar-clock" />Próximos 90 días</span><span class="val">{{ r.proximosNoventaDias }}</span><small>por vencer</small></button>
        <button class="tarjeta kpi enlace-tarjeta" type="button" [class.aviso]="r.actasPorAprobar + r.actasPorEjecutar > 0" (click)="vista.set('actas')">
          <span class="etq"><app-icono nombre="stamp" />Actas en curso</span><span class="val">{{ r.actasPorAprobar + r.actasPorEjecutar }}</span>
          <small>{{ r.actasPorAprobar }} por aprobar · {{ r.actasPorEjecutar }} por ejecutar</small></button>
      </section>
      <p class="pequeno tenue" style="margin:-.4rem 0 1rem">
        En gestión {{ r.gestion }} · central {{ r.central }} · histórico {{ r.historico }} · eliminados {{ r.eliminados }} · con bloqueo legal {{ r.bloqueados }}
        @if (r.sinSerie) { · <b>{{ r.sinSerie }} sin serie documental</b> (no se les puede aplicar la tabla) }</p>
    }

    <section class="tarjeta">
      <div class="tarjeta-cab">
        <div class="pestanas" appPestanas="panel-retencion" aria-label="Vista de retención">
          @if (gestiona) {
            <button type="button" role="tab" [attr.aria-selected]="vista() === 'pendientes'" (click)="vista.set('pendientes')">Pendientes</button>
            <button type="button" role="tab" [attr.aria-selected]="vista() === 'proximos'" (click)="vista.set('proximos')">Próximos a vencer</button>
            <button type="button" role="tab" [attr.aria-selected]="vista() === 'bloqueados'" (click)="vista.set('bloqueados')">Bloqueo legal</button>
          }
          <button type="button" role="tab" [attr.aria-selected]="vista() === 'actas'" (click)="vista.set('actas')">Actas
            @if (resumen()?.actasPorAprobar) { <span class="n">{{ resumen()?.actasPorAprobar }}</span> }</button>
        </div>
        @if (vista() !== 'actas') {
          <label class="campo buscar" style="min-width:220px"><span class="sr">Buscar</span>
            <input type="search" placeholder="Código o título" [ngModel]="texto()" (ngModelChange)="texto.set($event)" /></label>
        } @else {
          <label class="campo"><span class="sr">Estado</span>
            <select [ngModel]="estadoActa()" (ngModelChange)="estadoActa.set($event)"><option value="">Todas</option>
              @for (e of estadosActa; track e) { <option [value]="e">{{ nombreEstadoActa(e) }}</option> }</select></label>
        }
      </div>

      <div id="panel-retencion">
      @if (vista() !== 'actas') {
        @if (seleccion().size) {
          <div class="barra-accion" role="region" aria-label="Acciones sobre la selección">
            <span><b>{{ seleccion().size }}</b> {{ seleccion().size === 1 ? 'elemento seleccionado' : 'elementos seleccionados' }}</span>
            <div class="fila-btn">
              @for (t of accionesComunes(); track t) {
                <button class="btn chico" [class.peligro]="t === 'Eliminacion'" type="button" (click)="proponer(t)"><app-icono [nombre]="iconoActa(t)" [tam]="14" />Proponer {{ nombreActa(t).toLowerCase() }}</button>
              } @empty { <span class="pequeno tenue">Los seleccionados no admiten la misma acción.</span> }
              <button class="btn fantasma chico" type="button" (click)="limpiarSeleccion()">Quitar selección</button>
            </div>
          </div>
        }
        <div class="tabla-envoltura" [class.cargando]="cargando()" [attr.aria-busy]="cargando()">
          <table class="tabla">
            <thead><tr>
              @if (vista() === 'pendientes') { <th class="sel"><span class="sr">Elegir</span></th> }
              <th>Expediente o documento</th><th class="ocultar-movil">Serie</th><th>Fase</th><th>{{ vista() === 'bloqueados' ? 'Motivo' : 'Vence' }}</th>
              <th class="ocultar-movil">Disposición</th><th><span class="sr">Acciones</span></th></tr></thead>
            <tbody>
              @for (e of expedientes(); track e.id) {
                <tr>
                  @if (vista() === 'pendientes') {
                    <td class="sel"><input type="checkbox" [attr.aria-label]="'Elegir ' + e.codigo" [disabled]="!e.acciones.length" [checked]="seleccion().has(e.id)" (change)="alternar(e)" /></td> }
                  <td><div class="doc"><a [routerLink]="[e.clase === 'Documento' ? '/documentos' : '/expedientes', e.id]">
                      <app-icono [nombre]="e.clase === 'Documento' ? 'file-text' : 'folder-open'" [tam]="13" /> <b>{{ e.titulo }}</b></a>
                    <small>@if (e.clase === 'Documento') { Documento suelto · } <span class="mono">{{ e.codigo }}</span> · <app-nivel [codigo]="e.nivelAcceso" />@if (e.unidad) { · {{ e.unidad }} }</small></div></td>
                  <td class="ocultar-movil">@if (e.nombreSerie) { {{ e.nombreSerie }} <small class="mono tenue">{{ e.serie }}</small> } @else { <span class="pastilla aviso">Sin serie</span> }</td>
                  <td><span class="pastilla" [class]="'pastilla ' + claseFase(e.fase)">{{ nombreFase(e.fase) }}</span></td>
                  <td class="pequeno">@if (vista() === 'bloqueados') { {{ e.motivoBloqueo }} } @else { {{ e.vence | fecha: false }} }</td>
                  <td class="ocultar-movil pequeno">{{ e.disposicion ? nombreDisposicion(e.disposicion) : '—' }}</td>
                  <td><div class="fila-btn" style="justify-content:flex-end">
                    @if (e.actaEnCurso) { <span class="pastilla info"><app-icono nombre="stamp" [tam]="12" />{{ e.actaEnCurso }}</span> }
                    @for (a of e.acciones; track a) { <span class="pastilla" [class.error]="a === 'Eliminacion'" [class.oro]="a === 'Transferencia'" [class.ok]="a === 'Conservacion'">{{ nombreActa(a) }}</span> }
                    @if (puedeBloquear) {
                      <button class="btn fantasma chico" type="button" (click)="bloquear(e)" [attr.aria-label]="(e.bloqueoLegal ? 'Levantar bloqueo de ' : 'Bloqueo legal de ') + e.codigo">
                        <app-icono nombre="gavel" [tam]="14" />{{ e.bloqueoLegal ? 'Levantar' : 'Bloquear' }}</button> }
                  </div></td>
                </tr>
              } @empty {
                <tr><td colspan="7">@if (!cargando()) {
                  <app-vacio icono="hourglass" [titulo]="vacio()" texto="Los expedientes aparecen cuando se cierran y vencen los plazos de su serie; los documentos sueltos, según la fecha del documento y su serie." /> }</td></tr>
              }
            </tbody>
          </table>
        </div>
      } @else {
        <div class="tabla-envoltura" [class.cargando]="cargando()" [attr.aria-busy]="cargando()">
          <table class="tabla">
            <thead><tr><th>Acta</th><th>Tipo</th><th>Estado</th><th class="ocultar-movil">Propuso</th><th class="ocultar-movil">Aprobó</th><th>Expedientes</th></tr></thead>
            <tbody>
              @for (a of actas(); track a.id) {
                <tr class="fila-click" (click)="abrirActa(a.id)">
                  <td><div class="doc"><b class="mono"><button type="button" class="enlace-fila" (click)="abrirActa(a.id); $event.stopPropagation()">{{ a.codigo }}</button></b><small>{{ a.creadoEn | fecha }}</small></div></td>
                  <td>{{ nombreActa(a.tipo) }}</td>
                  <td><span class="pastilla" [class]="'pastilla ' + claseEstado(a.estado)">{{ nombreEstadoActa(a.estado) }}</span></td>
                  <td class="ocultar-movil pequeno">{{ a.creador }}</td>
                  <td class="ocultar-movil pequeno">{{ a.aprobador ?? '—' }}</td>
                  <td>{{ a.expedientes }}</td>
                </tr>
              } @empty { <tr><td colspan="6">@if (!cargando()) { <app-vacio icono="stamp" titulo="No hay actas" /> }</td></tr> }
            </tbody>
          </table>
        </div>
      }
      </div>
    </section>

    <app-cajon [abierto]="!!acta()" [titulo]="acta()?.codigo ?? ''" [ceja]="acta() ? nombreActa(acta()!.tipo) : ''" (cerrar)="acta.set(null)">
      @if (acta(); as a) {
        <div class="fila-btn" style="margin-bottom:1rem"><span class="pastilla" [class]="'pastilla ' + claseEstado(a.estado)">{{ nombreEstadoActa(a.estado) }}</span></div>
        @if (a.tipo === 'Eliminacion' && a.estado !== 'Ejecutada' && a.estado !== 'Rechazada') {
          <div class="aviso-banda error pequeno" style="margin-bottom:1rem"><app-icono nombre="triangle-alert" />
            <div><b>Eliminación irreversible.</b> Al ejecutarla se destruyen las claves de cifrado y los archivos de todas las versiones. Se conservan los metadatos, el acta y la bitácora como evidencia.</div></div> }
        <dl class="dl" style="margin-bottom:1rem">
          <dt>Justificación</dt><dd>{{ a.justificacion }}</dd>
          <dt>Propuesta</dt><dd>{{ a.creador }} · {{ a.creadoEn | fecha }}</dd>
          @if (a.aprobadoEn) { <dt>{{ a.estado === 'Rechazada' ? 'Rechazada' : 'Aprobada' }}</dt><dd>{{ a.aprobador }} · {{ a.aprobadoEn | fecha }}</dd> }
          @if (a.motivoRechazo) { <dt>Motivo</dt><dd>{{ a.motivoRechazo }}</dd> }
          @if (a.ejecutadoEn) { <dt>Ejecutada</dt><dd>{{ a.ejecutor }} · {{ a.ejecutadoEn | fecha }}</dd> }
          @if (a.acuerdo) { <dt>Acuerdo del comité</dt><dd class="mono">{{ a.acuerdo }}</dd> }
          @if (a.recibidoEn) { <dt>Recibida</dt><dd>{{ a.receptor }} · {{ a.recibidoEn | fecha }}@if (a.observacionesRecepcion) { — {{ a.observacionesRecepcion }} }</dd> }
          @if (a.avalNumero) {
            <dt>Aval externo</dt><dd>{{ a.avalEntidad }} · resolución <b>{{ a.avalNumero }}</b> del {{ a.avalFecha | fecha: false }}
              @if (a.avalDocumentoId) { · <a [routerLink]="['/documentos', a.avalDocumentoId]" class="mono">{{ a.avalDocumento }}</a> }</dd>
          }
        </dl>
        @if (a.tipo === 'Eliminacion' && a.estado === 'Aprobada' && gestiona) {
          <form class="tarjeta" style="margin-bottom:1rem" (ngSubmit)="registrarAval(a)" novalidate>
            <div class="tarjeta-cab"><div><h3 style="font-size:.95rem">{{ a.avalNumero ? 'Corregir el aval externo' : 'Aval externo' }}</h3>
              <p class="pequeno tenue">Resolución de la Comisión Nacional de Selección y Eliminación de Documentos que autoriza la eliminación (Ley 7202, art. 33).@if (requiereAval() && !a.avalNumero) { <b> La organización lo exige antes de ejecutar.</b> }</p></div>
              <button class="btn sec chico" type="button" (click)="solicitudCnsed(a)" title="Oficio con la relación por serie, listo para firmar y remitir"><app-icono nombre="file-down" [tam]="14" />Solicitud a la CNSED</button></div>
            <div class="rejilla-campos">
              <label class="campo"><span>Entidad <em>*</em></span><input name="avalEntidad" maxlength="200" [ngModel]="aval().entidad" (ngModelChange)="campoAval('entidad', $event)" /></label>
              <label class="campo"><span>Número de resolución <em>*</em></span><input name="avalNumero" maxlength="80" [ngModel]="aval().numero" (ngModelChange)="campoAval('numero', $event)" /></label>
              <label class="campo"><span>Fecha <em>*</em></span><input name="avalFecha" type="date" [ngModel]="aval().fecha" (ngModelChange)="campoAval('fecha', $event)" /></label>
              <label class="campo"><span>Documento en SGDI</span><app-selector name="avalDocumento" [fuente]="docsPorCodigo" placeholder="Busque por código o título" [ngModel]="aval().documento" (ngModelChange)="campoAval('documento', $event)" />
                <small class="ayuda">Opcional: la resolución registrada como documento.</small></label>
            </div>
            @if (errorAval()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errorAval() }}</div></div> }
            <button class="btn sec chico" type="submit" [disabled]="!aval().entidad.trim() || !aval().numero.trim() || !aval().fecha"><app-icono nombre="save" [tam]="14" />Registrar aval</button>
          </form>
        }
        <div class="fila-btn" style="margin-bottom:.8rem">
          <button class="btn sec chico" type="button" (click)="remision(a, 'pdf')"><app-icono nombre="file-down" [tam]="14" />{{ a.tipo === 'Eliminacion' ? 'Inventario del acta' : 'Lista de remisión' }}</button>
          <button class="btn fantasma chico" type="button" (click)="remision(a, 'xlsx')">Excel</button>
        </div>
        <h3 style="font-size:.9rem;margin-bottom:.4rem">Expedientes ({{ a.expedientes.length }})</h3>
        <ul class="lista" style="margin-bottom:1.2rem">
          @for (x of a.expedientes; track x.expedienteId) {
            <li><span class="ico-c"><app-icono nombre="folder-open" /></span>
              <span class="txt"><b>{{ x.titulo }}</b><small><span class="mono">{{ x.codigo }}</span>@if (x.productor) { · {{ x.productor }} } · {{ x.documentos }} documentos · {{ x.versiones }} versiones · {{ tamano(x.bytes) }}</small></span></li>
          } @empty { <li class="tenue pequeno">Ninguno.</li> }
        </ul>
        @if (a.documentos?.length) {
          <h3 style="font-size:.9rem;margin-bottom:.4rem">Documentos sueltos ({{ a.documentos.length }})</h3>
          <ul class="lista" style="margin-bottom:1.2rem">
            @for (x of a.documentos; track x.documentoId) {
              <li><span class="ico-c"><app-icono nombre="file-text" /></span>
                <span class="txt"><b>{{ x.titulo }}</b><small><span class="mono">{{ x.codigo }}</span>@if (x.productor) { · {{ x.productor }} } · {{ x.versiones }} versiones · {{ tamano(x.bytes) }}</small></span></li>
            }
          </ul>
        }
        <div class="fila-btn">
          @if (a.estado === 'PorAprobar' && aprueba) {
            @if (a.creadoPor === miId()) { <span class="pequeno tenue">Usted la propuso: la aprueba otra persona.</span> }
            @else { <button class="btn" type="button" (click)="aprobar(a)"><app-icono nombre="circle-check" [tam]="16" />Aprobar</button> }
            <button class="btn sec" type="button" (click)="abrirDialogo({ modo: 'rechazo', acta: a })"><app-icono nombre="circle-x" [tam]="16" />Rechazar</button>
          }
          @if (a.estado === 'Aprobada' && gestiona) {
            <button class="btn" [class.peligro]="a.tipo === 'Eliminacion'" type="button" (click)="abrirDialogo({ modo: 'ejecutar', acta: a })">
              <app-icono [nombre]="iconoActa(a.tipo)" [tam]="16" />Ejecutar acta</button> }
        </div>
      }
    </app-cajon>

    <dialog #dlg aria-labelledby="tit-ret">
      @if (dialogo(); as d) {
        <form (ngSubmit)="confirmar()" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-ret">{{ tituloDialogo() }}</h2><p>{{ subtituloDialogo() }}</p></div>
            <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            @if (d.modo === 'ejecutar') {
              @if (d.acta.tipo === 'Eliminacion') {
                <div class="aviso-banda error pequeno"><app-icono nombre="triangle-alert" />
                  <div>Se destruirán <b>{{ versionesActa(d.acta) }} versiones</b> de {{ d.acta.expedientes.length }} expedientes. No hay forma de recuperarlas.</div></div>
                <label class="campo"><span>Escriba el código del acta para confirmar</span>
                  <input name="confirmacion" class="mono" autocomplete="off" [ngModel]="texto2()" (ngModelChange)="texto2.set($event)" [placeholder]="d.acta.codigo" /></label>
              } @else { <p>Los {{ d.acta.expedientes.length }} expedientes pasarán a {{ d.acta.tipo === 'Transferencia' ? 'archivo central' : 'archivo histórico' }}.</p> }
            } @else {
              <label class="campo"><span>{{ d.modo === 'acta' ? 'Justificación' : 'Motivo' }} <em>*</em></span>
                <textarea name="texto" rows="4" [attr.maxlength]="d.modo === 'acta' ? 2000 : 500" [ngModel]="texto2()" (ngModelChange)="texto2.set($event)"
                  [placeholder]="d.modo === 'acta' ? 'Fundamento: tabla de retención, acuerdo del comité, normativa…' : ''"></textarea>
                <small class="tenue">Mínimo {{ d.modo === 'acta' ? 20 : 10 }} caracteres. Queda en la bitácora.</small></label>
            }
            @if (errorDialogo()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div style="white-space:pre-line">{{ errorDialogo() }}</div></div> }
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
            <button class="btn" type="submit" [class.peligro]="peligroso()" [disabled]="!puedeConfirmar() || enviando()">Confirmar</button></div>
        </form>
      }
    </dialog>
  `,
})
export class Retencion {
  protected readonly docsPorCodigo = inject(FuentesService).documentos({ valor: 'codigo' });
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly sesion = inject(SesionService);
  protected readonly gestiona = this.sesion.tiene('disposicion.gestionar');
  protected readonly aprueba = this.sesion.tiene('disposicion.aprobar');
  protected readonly puedeBloquear = this.sesion.tiene('expedientes.bloqueo_legal');
  protected readonly estadosActa: EstadoActa[] = ['PorAprobar', 'Aprobada', 'Ejecutada', 'Rechazada'];
  protected readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');
  protected readonly miId = computed(() => this.sesion.usuario()?.id);

  protected readonly vista = signal<Vista>(this.gestiona ? 'pendientes' : 'actas');
  protected readonly texto = signal('');
  protected readonly estadoActa = signal<EstadoActa | ''>(this.gestiona ? '' : 'PorAprobar');
  protected readonly resumen = signal<ResumenRetencion | null>(null);
  protected readonly expedientes = signal<ExpedienteRetencion[]>([]);
  protected readonly actas = signal<ActaLista[]>([]);
  protected readonly acta = signal<ActaDetalle | null>(null);
  private readonly config = inject(ConfiguracionService);
  protected readonly aval = signal({ entidad: '', numero: '', fecha: '', documento: '' });
  protected readonly errorAval = signal('');
  protected readonly requiereAval = computed(() => this.config.parametro('archivo.eliminacion_requiere_aval') === 'true');
  protected readonly cargando = signal(false);
  protected readonly seleccion = signal(new Set<string>());
  protected readonly dialogo = signal<Dialogo | null>(null);
  protected readonly texto2 = signal('');
  protected readonly errorDialogo = signal('');
  protected readonly enviando = signal(false);
  private espera: ReturnType<typeof setTimeout> | undefined;

  protected readonly accionesComunes = computed(() => {
    const sel = this.expedientes().filter((e) => this.seleccion().has(e.id));
    if (!sel.length) return [];
    return (['Transferencia', 'Conservacion', 'Eliminacion'] as TipoActa[]).filter((t) => sel.every((e) => e.acciones.includes(t)));
  });
  protected readonly vacio = computed(() => ({ pendientes: 'Nada pendiente de transferir o disponer', proximos: 'Nada vence en los próximos 90 días', bloqueados: 'Ningún expediente con bloqueo legal', actas: '' })[this.vista()]);
  protected readonly peligroso = computed(() => {
    const d = this.dialogo();
    return (d?.modo === 'ejecutar' && d.acta.tipo === 'Eliminacion') || (d?.modo === 'acta' && d.tipo === 'Eliminacion');
  });
  protected readonly puedeConfirmar = computed(() => {
    const d = this.dialogo();
    if (!d) return false;
    if (d.modo === 'ejecutar') return d.acta.tipo !== 'Eliminacion' || this.texto2().trim().toUpperCase() === d.acta.codigo;
    return this.texto2().trim().length >= (d.modo === 'acta' ? 20 : 10);
  });

  constructor() {
    if (this.gestiona) void this.cargarResumen();
    effect(() => {
      const v = this.vista();
      const t = this.texto();
      this.estadoActa();
      clearTimeout(this.espera);
      this.espera = setTimeout(() => void (v === 'actas' ? this.cargarActas() : this.cargarExpedientes()), t ? 300 : 0);
    });
  }

  private async cargarResumen(): Promise<void> {
    this.resumen.set(await firstValueFrom(this.http.get<ResumenRetencion>('/api/retencion/resumen')).catch(() => null));
  }

  private async cargarExpedientes(): Promise<void> {
    if (!this.gestiona) return;
    this.cargando.set(true);
    this.seleccion.set(new Set());
    let p = new HttpParams().set('vista', this.vista());
    if (this.texto().trim()) p = p.set('texto', this.texto().trim());
    try {
      this.expedientes.set(await firstValueFrom(this.http.get<ExpedienteRetencion[]>('/api/retencion/expedientes', { params: p })));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.cargando.set(false);
    }
  }

  private async cargarActas(): Promise<void> {
    this.cargando.set(true);
    const p = this.estadoActa() ? new HttpParams().set('estado', this.estadoActa()) : new HttpParams();
    try {
      this.actas.set(await firstValueFrom(this.http.get<ActaLista[]>('/api/disposicion/actas', { params: p })));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.cargando.set(false);
    }
  }

  private async recargar(): Promise<void> {
    if (this.gestiona) void this.cargarResumen();
    await (this.vista() === 'actas' ? this.cargarActas() : this.cargarExpedientes());
  }

  protected nombreFase = (f: ExpedienteRetencion['fase']) => NOMBRE_FASE[f];
  protected claseFase = clasePastillaFase;
  protected nombreActa = (t: TipoActa) => NOMBRE_ACTA[t];
  protected nombreEstadoActa = (e: EstadoActa) => NOMBRE_ESTADO_ACTA[e];
  protected nombreDisposicion = (d: keyof typeof NOMBRE_DISPOSICION) => NOMBRE_DISPOSICION[d];
  protected tamano = tamanoLegible;
  protected iconoActa = (t: TipoActa) => (t === 'Transferencia' ? 'arrow-right-left' : t === 'Conservacion' ? 'landmark' : 'trash-2');
  protected claseEstado = (e: EstadoActa) => (e === 'PorAprobar' ? 'aviso' : e === 'Aprobada' ? 'info' : e === 'Ejecutada' ? 'ok' : 'error');
  protected campoAval(k: 'entidad' | 'numero' | 'fecha' | 'documento', v: string): void {
    this.aval.update((x) => ({ ...x, [k]: v }));
  }

  protected async solicitudCnsed(a: { id: string; codigo: string }): Promise<void> {
    try { await descargarProtegido(this.http, `/api/disposicion/actas/${a.id}/solicitud-cnsed`, `solicitud-cnsed-${a.codigo}.pdf`); }
    catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async registrarAval(a: ActaDetalle): Promise<void> {
    const v = this.aval();
    this.errorAval.set('');
    try {
      await firstValueFrom(this.http.post(`/api/disposicion/actas/${a.id}/aval`, {
        entidad: v.entidad.trim(), numero: v.numero.trim(), fecha: v.fecha, documento: v.documento.trim() || null,
      }));
      this.avisos.ok('Aval externo registrado.');
      this.acta.set(await firstValueFrom(this.http.get<ActaDetalle>(`/api/disposicion/actas/${a.id}`)));
    } catch (e) {
      this.errorAval.set(Object.values(erroresCampo(e))[0] ?? mensajeError(e));
    }
  }

  protected async remision(a: ActaDetalle, formato: 'pdf' | 'xlsx'): Promise<void> {
    try {
      await descargarProtegido(this.http, `/api/transferencias/actas/${a.id}/remision?formato=${formato === 'xlsx' ? 'csv&hoja=xlsx' : formato}`, `remision-${a.codigo}.${formato}`);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected versionesActa = (a: ActaDetalle) => a.expedientes.reduce((s, x) => s + x.versiones, 0);

  protected alternar(e: ExpedienteRetencion): void {
    this.seleccion.update((s) => {
      const c = new Set(s);
      if (c.has(e.id)) c.delete(e.id);
      else c.add(e.id);
      return c;
    });
  }

  protected limpiarSeleccion(): void {
    this.seleccion.set(new Set());
  }

  protected proponer(tipo: TipoActa): void {
    this.abrirDialogo({ modo: 'acta', tipo, ids: [...this.seleccion()] });
  }

  protected bloquear(exp: ExpedienteRetencion): void {
    this.abrirDialogo({ modo: 'bloqueo', exp });
  }

  protected abrirDialogo(d: Dialogo): void {
    this.texto2.set('');
    this.errorDialogo.set('');
    this.dialogo.set(d);
    this.dlg()?.nativeElement.showModal();
  }

  protected tituloDialogo(): string {
    const d = this.dialogo();
    if (!d) return '';
    if (d.modo === 'acta') return `Proponer ${NOMBRE_ACTA[d.tipo].toLowerCase()}`;
    if (d.modo === 'bloqueo') return d.exp.bloqueoLegal ? 'Levantar bloqueo legal' : 'Bloqueo legal';
    if (d.modo === 'rechazo') return `Rechazar ${d.acta.codigo}`;
    return `Ejecutar ${d.acta.codigo}`;
  }

  protected subtituloDialogo(): string {
    const d = this.dialogo();
    if (!d) return '';
    if (d.modo === 'acta') return `${d.ids.length} expediente(s). El acta quedará por aprobar; la aprueba otra persona.`;
    if (d.modo === 'bloqueo') return `${d.exp.codigo} · ${d.exp.bloqueoLegal ? 'volverá a seguir su tabla de retención' : 'no podrá transferirse ni eliminarse mientras dure'}.`;
    if (d.modo === 'rechazo') return 'Quien la propuso verá el motivo.';
    return NOMBRE_ACTA[d.acta.tipo];
  }

  protected async confirmar(): Promise<void> {
    const d = this.dialogo();
    if (!d || !this.puedeConfirmar()) return;
    this.enviando.set(true);
    this.errorDialogo.set('');
    try {
      const t = this.texto2().trim();
      if (d.modo === 'acta') {
        const docs = new Set(this.expedientes().filter((x) => x.clase === 'Documento').map((x) => x.id));
        const r = await firstValueFrom(this.http.post<{ id: string; codigo: string }>('/api/disposicion/actas', {
          tipo: d.tipo, justificacion: t, expedienteIds: d.ids.filter((i) => !docs.has(i)), documentoIds: d.ids.filter((i) => docs.has(i)) }));
        this.avisos.ok(`Acta ${r.codigo} propuesta; queda por aprobar.`);
      } else if (d.modo === 'bloqueo') {
        await firstValueFrom(this.http.post(`/api/${d.exp.clase === 'Documento' ? 'documentos' : 'expedientes'}/${d.exp.id}/bloqueo`, { activo: !d.exp.bloqueoLegal, motivo: t }));
        this.avisos.ok(d.exp.bloqueoLegal ? 'Bloqueo legal levantado.' : 'Bloqueo legal activado.');
      } else if (d.modo === 'rechazo') {
        await firstValueFrom(this.http.post(`/api/disposicion/actas/${d.acta.id}/rechazar`, { motivo: t }));
        this.avisos.ok('Acta rechazada.');
        await this.abrirActa(d.acta.id);
      } else {
        const r = await firstValueFrom(this.http.post<{ expedientes: number; destruidas: number; avisos: string[] }>(`/api/disposicion/actas/${d.acta.id}/ejecutar`, {}));
        this.avisos.ok(r.destruidas ? `Acta ejecutada: ${r.destruidas} versiones destruidas.` : `Acta ejecutada: ${r.expedientes} expedientes.`);
        if (r.avisos.length) this.avisos.error(r.avisos.join(' '));
        await this.abrirActa(d.acta.id);
      }
      this.dlg()?.nativeElement.close();
      await this.recargar();
    } catch (e) {
      this.errorDialogo.set(errores(e));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async abrirActa(id: string): Promise<void> {
    try {
      const detalle = await firstValueFrom(this.http.get<ActaDetalle>(`/api/disposicion/actas/${id}`));
      this.acta.set(detalle);
      this.errorAval.set('');
      this.aval.set({ entidad: detalle.avalEntidad ?? '', numero: detalle.avalNumero ?? '', fecha: detalle.avalFecha ?? '', documento: detalle.avalDocumento ?? '' });
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async aprobar(a: ActaDetalle): Promise<void> {
    if (!await preguntar(`¿Aprobar ${a.codigo} (${NOMBRE_ACTA[a.tipo].toLowerCase()} de ${a.expedientes.length} expedientes)?`)) return;
    try {
      await firstValueFrom(this.http.post(`/api/disposicion/actas/${a.id}/aprobar`, {}));
      this.avisos.ok('Acta aprobada.');
      await this.abrirActa(a.id);
      await this.recargar();
    } catch (e) {
      this.avisos.error(errores(e));
    }
  }
}

/** Mensaje de error con la lista de motivos por expediente, si la API la envía. */
function errores(e: unknown): string {
  const lista = (e as { error?: { errors?: Record<string, string[]> } })?.error?.errors;
  const items = lista ? Object.values(lista).flat() : [];
  return items.length ? items.join('\n') : mensajeError(e);
}
