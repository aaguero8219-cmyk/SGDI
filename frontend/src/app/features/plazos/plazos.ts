import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { NOMBRE_DISPOSICION, Nodo } from '@core/archivo';
import { DisposicionFinal } from '@core/documentos';
import { ConfiguracionService } from '@core/configuracion.service';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { EtiquetasService } from '@core/etiquetas.service';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Selector } from '@shared/selector';
import { FuentesService } from '@core/fuentes';

import { preguntar } from '@shared/pregunta';
type EstadoPropuesta = 'Borrador' | 'EnRevision' | 'Aprobada' | 'Rechazada' | 'PorAval';
interface PropuestaLista { id: string; codigo: string; justificacion: string; estado: EstadoPropuesta; creador: string; creadoEn: string; enviadaEn: string | null; resueltaEn: string | null; acuerdo: string | null; vigenteDesde: string | null; series: number; }
interface Cambio {
  serieId: string; serie: string; nombreSerie: string; gestionAntes: number; centralAntes: number; disposicionAntes: DisposicionFinal;
  gestionNueva: number; centralNueva: number; disposicionNueva: DisposicionFinal; justificacionNueva: string | null;
}
interface Propuesta {
  id: string; codigo: string; justificacion: string; estado: EstadoPropuesta; creadoPor: string; creador: string | null; creadoEn: string; enviadaEn: string | null;
  resueltaEn: string | null; resolvio: string | null; acuerdo: string | null; motivoRechazo: string | null; vigenteDesde: string | null; cambios: Cambio[];
  avalEntidad: string | null; avalNumero: string | null; avalFecha: string | null; avalDocumentoId: string | null; avalDocumento: string | null; avalRegistradoEn: string | null;
}
interface FilaForm { serieId: string; gestion: number; central: number; disposicion: DisposicionFinal; justificacion: string; }
const NOMBRE_ESTADO: Record<EstadoPropuesta, string> = { Borrador: 'Borrador', EnRevision: 'En el comité', Aprobada: 'Aprobada', Rechazada: 'Rechazada', PorAval: 'Por aval externo' };
const CLASE_ESTADO: Record<EstadoPropuesta, string> = { Borrador: '', EnRevision: 'aviso', Aprobada: 'ok', Rechazada: 'error', PorAval: 'aviso' };

/** Propuestas de cambio de la tabla de plazos: se redactan, las aprueba el comité y al aprobarse rigen con historial. */
@Component({
  selector: 'app-plazos',
  imports: [FormsModule, RouterLink, Icono, Vacio, FechaPipe, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: [`
    .plz { grid-template-columns: minmax(280px, 340px) minmax(0, 1fr); }
    .plz-lista { position: sticky; top: 1rem; }
    .plz-lista .fila-boton { align-items: center; }
    .plz-sub { font-size: .95rem; margin: 1.2rem 0 .6rem; }
    .plz-just { margin: .2rem 0 1rem; line-height: 1.55; max-width: 75ch; }
    .plz-motivo { display: block; margin-top: 3px; }
    .plz-tabla td { vertical-align: middle; }
    .plz-tabla .num { white-space: nowrap; }
    .plz-tabla td > b + small, .plz-tabla td > b + .mono { margin-left: 5px; }
    .plz-v { display: inline-flex; align-items: center; flex-wrap: wrap; gap: 0 5px; }
    .plz-tabla td s { text-decoration-thickness: 1px; }
    .plz-tabla .num app-icono, .plz-tabla td app-icono { display: inline-flex; vertical-align: -1px; margin: 0; color: var(--icono); }
    .plz-aval { margin-top: 1rem; border: 1px solid var(--borde-suave); border-radius: var(--r-md); padding: .2rem 1rem; }
    .plz-aval[open] { padding-bottom: 1rem; }
    .plz-aval summary { display: flex; align-items: center; gap: 8px; padding: .7rem 0; font-weight: 600; font-size: .9rem; cursor: pointer; color: var(--azul); }
    @media (max-width: 1000px) { .plz { grid-template-columns: minmax(0, 1fr); } .plz-lista { position: static; } }
  `],
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Gestión de archivo</div><h1>Tablas de plazos</h1>
        <p>Los plazos de conservación y la disposición final de las series cambian mediante una propuesta que aprueba el comité. Al aprobarse rigen desde ese día y quedan en el historial de cada serie.</p></div>
      @if (redacta) { <button class="btn" type="button" (click)="nueva()"><app-icono nombre="plus" [tam]="16" />Nueva propuesta</button> }
    </div>
    @if (colegiado()) {
      <div class="aviso-banda info pequeno" style="margin-bottom:1rem"><app-icono nombre="users" /><div>El comité decide en sesión: las propuestas enviadas se agendan en <b>Archivo › Comité de selección</b>.</div></div>
    }
    <div class="rejilla r-lateral-izq plz">
      <section class="tarjeta plz-lista">
        <h2 class="plz-sub" style="margin-top:0">Propuestas <span class="tenue">({{ lista().length }})</span></h2>
        <ul class="lista">
          @for (p of lista(); track p.id) {
            <li class="con-boton"><button type="button" class="fila-boton" [attr.aria-current]="sel()?.id === p.id" (click)="abrir(p.id)">
              <span class="txt"><b class="nowrap">{{ p.codigo }}</b><small>{{ p.series }} {{ p.series === 1 ? 'serie' : 'series' }} · {{ p.creadoEn | fecha: false }}</small><small>{{ p.creador }}</small></span>
              <span [class]="'pastilla ' + clase(p.estado)">{{ nombre(p.estado) }}</span></button></li>
          } @empty { <li><app-vacio icono="calendar-clock" titulo="Sin propuestas" texto="Las propuestas de cambio de plazos aparecerán aquí." /></li> }
        </ul>
      </section>
      <section class="tarjeta">
        @if (sel(); as p) {
          <div class="tarjeta-cab">
            <div><span class="etiqueta">{{ nombre(p.estado) }}@if (p.acuerdo) { · acuerdo {{ p.acuerdo }} }</span><h2 style="margin-top:2px">{{ p.codigo }}</h2>
              <small class="tenue">Redactó {{ p.creador }} el {{ p.creadoEn | fecha }}@if (p.resolvio) { · resolvió {{ p.resolvio }} }</small></div>
            <div class="fila-btn">
              @if (p.estado === 'Borrador' && p.creadoPor === yo()) {
                <button class="btn sec chico" type="button" (click)="editar(p)"><app-icono nombre="pen-line" [tam]="14" />Editar</button>
                <button class="btn chico" type="button" (click)="enviar(p)"><app-icono nombre="send" [tam]="14" />Enviar al comité</button>
                <button class="btn fantasma chico" type="button" (click)="descartar(p)">Descartar</button>
              }
              @if (p.estado === 'EnRevision' && aprueba && !colegiado() && p.creadoPor !== yo()) {
                <button class="btn chico" type="button" (click)="resolver(p, true)"><app-icono nombre="circle-check" [tam]="14" />Aprobar</button>
                <button class="btn sec chico" type="button" (click)="resolver(p, false)">Rechazar</button>
              }
            </div>
          </div>
          <p class="plz-just">{{ p.justificacion }}</p>
          @if (p.motivoRechazo) { <div class="aviso-banda error pequeno" style="margin-bottom:1rem"><app-icono nombre="circle-x" /><div>{{ p.motivoRechazo }}</div></div> }
          @if (p.vigenteDesde) { <div class="aviso-banda ok pequeno" style="margin-bottom:1rem"><app-icono nombre="circle-check" /><div>Rige desde {{ p.vigenteDesde | fecha: false }}.</div></div> }
          @if (p.estado === 'PorAval') {
            <div class="aviso-banda aviso pequeno" style="margin-bottom:1rem"><app-icono nombre="hourglass" /><div>Aprobada por el comité. <b>No rige</b> hasta registrar la resolución del ente rector externo.</div></div>
          }

          <h3 class="plz-sub">Series y plazos <span class="tenue">({{ p.cambios.length }})</span></h3>
          <div class="tabla-envoltura"><table class="tabla apilable plz-tabla">
            <thead><tr><th>Serie</th><th class="num">Gestión</th><th class="num">Central</th><th class="num">Total</th><th>Disposición final</th></tr></thead>
            <tbody>
              @for (c of p.cambios; track c.serieId) {
                <tr>
                  <td><b>{{ c.nombreSerie }}</b> <span class="mono tenue pequeno">{{ c.serie }}</span>
                    @if (c.justificacionNueva) { <small class="tenue plz-motivo">{{ c.justificacionNueva }}</small> }</td>
                  <td class="num" data-label="Gestión"><span class="plz-v">
                    @if (c.gestionAntes !== c.gestionNueva) { <s class="tenue">{{ c.gestionAntes }}</s><app-icono nombre="arrow-right" [tam]="12" /> }<b>{{ c.gestionNueva }}</b> <small class="tenue">{{ anios(c.gestionNueva) }}</small></span></td>
                  <td class="num" data-label="Central"><span class="plz-v">
                    @if (c.centralAntes !== c.centralNueva) { <s class="tenue">{{ c.centralAntes }}</s><app-icono nombre="arrow-right" [tam]="12" /> }<b>{{ c.centralNueva }}</b> <small class="tenue">{{ anios(c.centralNueva) }}</small></span></td>
                  <td class="num" data-label="Total"><span class="plz-v">
                    @if (c.gestionAntes + c.centralAntes !== c.gestionNueva + c.centralNueva) { <s class="tenue">{{ c.gestionAntes + c.centralAntes }}</s><app-icono nombre="arrow-right" [tam]="12" /> }<b>{{ c.gestionNueva + c.centralNueva }}</b> <small class="tenue">{{ anios(c.gestionNueva + c.centralNueva) }}</small></span></td>
                  <td data-label="Disposición"><span class="plz-v">
                    @if (c.disposicionAntes !== c.disposicionNueva) { <s class="tenue">{{ disp(c.disposicionAntes) }}</s><app-icono nombre="arrow-right" [tam]="12" /> }
                    <span [class]="'pastilla ' + claseDisp(c.disposicionNueva)">{{ disp(c.disposicionNueva) }}</span></span></td>
                </tr>
              }
            </tbody>
          </table></div>

          @if (p.avalNumero) {
            <dl class="dl" style="margin-top:1.2rem"><dt>Aval externo</dt><dd>{{ p.avalEntidad }} · resolución <b>{{ p.avalNumero }}</b> del {{ p.avalFecha | fecha: false }}
              @if (p.avalDocumentoId) { · <a [routerLink]="['/documentos', p.avalDocumentoId]" class="mono">{{ p.avalDocumento }}</a> }</dd></dl>
          }
          @if ((p.estado === 'PorAval' || p.estado === 'Aprobada') && redacta) {
            <details class="plz-aval" [open]="p.estado === 'PorAval'">
              <summary><app-icono nombre="stamp" [tam]="15" />{{ p.avalNumero ? 'Corregir el aval externo' : 'Registrar el aval externo de la tabla' }}</summary>
            <form (ngSubmit)="registrarAval(p)" novalidate>
              <p class="pequeno tenue" style="margin:0 0 .8rem">Resolución de la comisión nacional de selección y eliminación (o del ente rector que corresponda).@if (p.estado === 'PorAval') { <b> Al registrarla, los plazos rigen desde hoy.</b> }</p>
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
            </details>
          }
        } @else { <app-vacio icono="calendar-clock" titulo="Elija una propuesta" texto="Verá los plazos actuales y los propuestos de cada serie." /> }
      </section>
    </div>

    <dialog #dlg aria-labelledby="tit-prop">
      <form (ngSubmit)="guardar()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-prop">{{ editando() ? 'Editar propuesta' : 'Nueva propuesta' }}</h2><p>Indique para cada serie los plazos y la disposición que propone, y por qué.</p></div>
          <button class="cerrar" type="button" (click)="dlgRef()?.nativeElement?.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          <label class="campo"><span>Justificación <em>*</em></span>
            <textarea name="just" rows="3" maxlength="4000" [ngModel]="justificacion()" (ngModelChange)="justificacion.set($event)" placeholder="Valor administrativo, legal o histórico; normativa que lo respalda…"></textarea>
            @if (errores()['justificacion']) { <small class="error-campo">{{ errores()['justificacion'] }}</small> }</label>
          @for (f of filas(); track $index; let i = $index) {
            <fieldset class="grupo-campos"><legend>Serie {{ i + 1 }}</legend>
              <label class="campo"><span>Serie</span>
                <app-selector [name]="'serie' + i" [opciones]="optSeriesPlazo()" placeholder="Busque la serie por código o nombre" [ngModel]="f.serieId" (ngModelChange)="elegirSerie(i, $event)" /></label>
              <div class="rejilla-campos">
                <label class="campo"><span>Años en gestión</span><input [name]="'g' + i" type="number" min="0" max="100" [ngModel]="f.gestion" (ngModelChange)="fila(i, 'gestion', +$event)" /></label>
                <label class="campo"><span>Años en central</span><input [name]="'c' + i" type="number" min="0" max="100" [ngModel]="f.central" (ngModelChange)="fila(i, 'central', +$event)" /></label>
                <label class="campo"><span>Disposición</span>
                  <select [name]="'d' + i" [ngModel]="f.disposicion" (ngModelChange)="fila(i, 'disposicion', $event)">
                    @for (d of etq.codigos('disposicion_final', disposiciones, f.disposicion); track d) { <option [value]="d">{{ disp(d) }}</option> }</select></label>
              </div>
              <label class="campo"><span>Justificación de la serie (opcional)</span>
                <input [name]="'j' + i" maxlength="1000" [ngModel]="f.justificacion" (ngModelChange)="fila(i, 'justificacion', $event)" /></label>
              @if (filas().length > 1) { <button class="btn fantasma chico" type="button" (click)="quitar(i)"><app-icono nombre="trash-2" [tam]="14" />Quitar</button> }
            </fieldset>
          }
          <button class="btn sec chico" type="button" (click)="agregar()"><app-icono nombre="plus" [tam]="14" />Otra serie</button>
          @if (errores()['cambios'] || errores()['general']) { <div class="aviso-banda error pequeno" role="alert" style="margin-top:.8rem"><app-icono nombre="circle-alert" /><div>{{ errores()['cambios'] || errores()['general'] }}</div></div> }
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlgRef()?.nativeElement?.close()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="ocupado()"><app-icono nombre="save" [tam]="16" />Guardar borrador</button></div>
      </form>
    </dialog>
  `,
})
export class Plazos {
  protected readonly docsPorCodigo = inject(FuentesService).documentos({ valor: 'codigo' });
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly config = inject(ConfiguracionService);
  private readonly sesion = inject(SesionService);
  protected readonly redacta = this.sesion.tiene('clasificacion.gestionar');
  protected readonly aprueba = this.sesion.tiene('disposicion.aprobar');
  protected readonly yo = computed(() => this.sesion.usuario()?.id);
  protected readonly colegiado = computed(() => this.config.parametro('archivo.comite_colegiado') === 'true');
  protected readonly etq = inject(EtiquetasService).usar('disposicion_final');
  protected readonly disposiciones: DisposicionFinal[] = ['Conservacion', 'Seleccion', 'Eliminacion'];
  protected readonly dlgRef = viewChild<ElementRef<HTMLDialogElement>>('dlg');

  protected readonly lista = signal<PropuestaLista[]>([]);
  protected readonly sel = signal<Propuesta | null>(null);
  protected readonly series = signal<Nodo[]>([]);
  protected readonly optSeriesPlazo = computed(() => this.series().map((s) => ({ id: s.id, codigo: s.codigo, etiqueta: s.nombre, icono: 'folder-tree',
    detalle: `Hoy: ${s.plazoGestionAnios} años en gestión + ${s.plazoCentralAnios} en central · ${this.disp(s.disposicion)}` })));
  protected readonly editando = signal<string | null>(null);
  protected readonly justificacion = signal('');
  protected readonly filas = signal<FilaForm[]>([]);
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly ocupado = signal(false);
  protected readonly aval = signal({ entidad: '', numero: '', fecha: '', documento: '' });
  protected readonly errorAval = signal('');

  protected nombre = (e: EstadoPropuesta) => NOMBRE_ESTADO[e];
  protected clase = (e: EstadoPropuesta) => CLASE_ESTADO[e];
  protected anios = (n: number) => (n === 1 ? 'año' : 'años');
  protected claseDisp = (d: DisposicionFinal) => (d === 'Conservacion' ? 'ok' : d === 'Eliminacion' ? 'error' : 'aviso');
  protected disp = (d: DisposicionFinal) => this.etq.nombre('disposicion_final', d, NOMBRE_DISPOSICION[d]);

  constructor() {
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      this.lista.set(await firstValueFrom(this.http.get<PropuestaLista[]>('/api/plazos')));
      // En pantallas amplias se abre la más reciente para no dejar el panel de detalle vacío.
      if (!this.sel() && this.lista().length && matchMedia('(min-width: 1001px)').matches) await this.abrir(this.lista()[0].id);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async abrir(id: string): Promise<void> {
    try {
      const p = await firstValueFrom(this.http.get<Propuesta>(`/api/plazos/${id}`));
      this.sel.set(p);
      this.errorAval.set('');
      this.aval.set({ entidad: p.avalEntidad ?? 'Comisión Nacional de Selección y Eliminación de Documentos', numero: p.avalNumero ?? '', fecha: p.avalFecha ?? '', documento: p.avalDocumento ?? '' });
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  private async cargarSeries(): Promise<void> {
    if (this.series().length) return;
    const l = await firstValueFrom(this.http.get<Nodo[]>('/api/clasificacion'));
    this.series.set(l.filter((n) => n.tipo !== 'Seccion' && n.activo));
  }

  protected async nueva(): Promise<void> {
    await this.cargarSeries();
    this.editando.set(null);
    this.justificacion.set('');
    this.filas.set([{ serieId: '', gestion: 0, central: 0, disposicion: 'Conservacion', justificacion: '' }]);
    this.errores.set({});
    this.dlgRef()?.nativeElement.showModal();
  }

  protected async editar(p: Propuesta): Promise<void> {
    await this.cargarSeries();
    this.editando.set(p.id);
    this.justificacion.set(p.justificacion);
    this.filas.set(p.cambios.map((c) => ({ serieId: c.serieId, gestion: c.gestionNueva, central: c.centralNueva, disposicion: c.disposicionNueva, justificacion: c.justificacionNueva ?? '' })));
    this.errores.set({});
    this.dlgRef()?.nativeElement.showModal();
  }

  protected elegirSerie(i: number, id: string): void {
    const s = this.series().find((x) => x.id === id);
    this.filas.update((l) => l.map((f, j) => (j === i ? { ...f, serieId: id, gestion: s?.plazoGestionAnios ?? 0, central: s?.plazoCentralAnios ?? 0, disposicion: s?.disposicion ?? 'Conservacion' } : f)));
  }
  protected fila<K extends keyof FilaForm>(i: number, k: K, v: FilaForm[K]): void {
    this.filas.update((l) => l.map((f, j) => (j === i ? { ...f, [k]: v } : f)));
  }
  protected agregar(): void {
    this.filas.update((l) => [...l, { serieId: '', gestion: 0, central: 0, disposicion: 'Conservacion', justificacion: '' }]);
  }
  protected quitar(i: number): void {
    this.filas.update((l) => l.filter((_, j) => j !== i));
  }

  protected async guardar(): Promise<void> {
    const cuerpo = {
      justificacion: this.justificacion().trim(),
      cambios: this.filas().filter((f) => f.serieId).map((f) => ({ serieId: f.serieId, gestion: f.gestion, central: f.central, disposicion: f.disposicion, justificacion: f.justificacion.trim() || null })),
    };
    this.ocupado.set(true);
    try {
      const id = this.editando();
      if (id) await firstValueFrom(this.http.put(`/api/plazos/${id}`, cuerpo));
      else this.editando.set((await firstValueFrom(this.http.post<{ id: string }>('/api/plazos', cuerpo))).id);
      this.dlgRef()?.nativeElement.close();
      this.avisos.ok('Propuesta guardada como borrador. Envíela al comité cuando esté lista.');
      await this.cargar();
      await this.abrir(this.editando()!);
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
    } finally {
      this.ocupado.set(false);
    }
  }

  protected async enviar(p: Propuesta): Promise<void> {
    await this.accion(() => this.http.post(`/api/plazos/${p.id}/enviar`, {}), 'Propuesta enviada al comité.', p.id);
  }
  protected async descartar(p: Propuesta): Promise<void> {
    if (!await preguntar(`¿Descartar el borrador ${p.codigo}?`)) return;
    await this.accion(() => this.http.delete(`/api/plazos/${p.id}`), 'Borrador descartado.', null);
  }
  protected async resolver(p: Propuesta, aprobar: boolean): Promise<void> {
    const motivo = aprobar ? null : prompt('Motivo del rechazo (mínimo 10 caracteres):');
    if (!aprobar && motivo === null) return;
    if (aprobar && !await preguntar(`¿Aprobar ${p.codigo}?${this.config.parametro('archivo.tablas_requieren_aval_externo') === 'true' ? ' Regirá cuando se registre el aval del ente rector.' : ' Los plazos nuevos rigen desde hoy.'}`)) return;
    await this.accion(() => this.http.post(`/api/plazos/${p.id}/${aprobar ? 'aprobar' : 'rechazar'}`, { motivo }), aprobar ? (this.config.parametro('archivo.tablas_requieren_aval_externo') === 'true' ? 'Propuesta aprobada: rige cuando se registre el aval del ente rector.' : 'Propuesta aprobada: los plazos nuevos ya rigen.') : 'Propuesta rechazada.', p.id);
  }

  protected campoAval(k: 'entidad' | 'numero' | 'fecha' | 'documento', v: string): void {
    this.aval.update((x) => ({ ...x, [k]: v }));
  }

  protected async registrarAval(p: Propuesta): Promise<void> {
    const v = this.aval();
    this.errorAval.set('');
    try {
      await firstValueFrom(this.http.post(`/api/plazos/${p.id}/aval`, { entidad: v.entidad.trim(), numero: v.numero.trim(), fecha: v.fecha, documento: v.documento.trim() || null }));
      this.avisos.ok(p.estado === 'PorAval' ? 'Aval registrado: los nuevos plazos ya rigen.' : 'Aval externo registrado.');
      await this.cargar();
      await this.abrir(p.id);
    } catch (e) {
      this.errorAval.set(Object.values(erroresCampo(e))[0] ?? mensajeError(e));
    }
  }

  private async accion(llamada: () => ReturnType<HttpClient['post']>, ok: string, abrir: string | null): Promise<void> {
    try {
      await firstValueFrom(llamada());
      this.avisos.ok(ok);
      await this.cargar();
      if (abrir) await this.abrir(abrir); else this.sel.set(null);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }
}
