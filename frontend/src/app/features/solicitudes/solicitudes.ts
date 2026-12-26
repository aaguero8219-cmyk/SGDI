import { HttpClient, HttpParams } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, OnInit, computed, inject, input, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { abrirPdf } from '@core/archivo';
import { descargarProtegido } from '@core/documentos';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { Unidad } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Pestanas } from '@shared/pestanas';
import { Selector } from '@shared/selector';
import { FuentesService } from '@core/fuentes';
import { EtiquetasService } from '@core/etiquetas.service';

import { preguntar } from '@shared/pregunta';
type TipoSolicitud = 'InformacionPublica' | 'Peticion' | 'AccesoDatos' | 'Rectificacion' | 'Cancelacion' | 'Oposicion';
type EstadoSolicitud = 'Recibida' | 'EnTramite' | 'Atendida' | 'Rechazada' | 'Desistida' | 'Prevenida';
type Resultado = 'Concedida' | 'Parcial' | 'Denegada' | 'Inadmisible';
type Semaforo = 'en-plazo' | 'por-vencer' | 'vencida' | 'cerrada' | 'prevenida';

interface SolicitudLista {
  id: string; codigo: string; tipo: TipoSolicitud; solicitante: string; asunto: string; estado: EstadoSolicitud; recibidaEn: string; vence: string;
  restantes: number; semaforo: Semaforo; unidad: string | null; asignado: string | null; resultado: Resultado | null; prorrogaDias: number; delPortal: boolean;
}
interface DocumentoEntregado { documentoId: string; codigo: string; titulo: string; nivelAcceso: string; versionPublica: boolean; origen: string | null; agregadoEn: string; complemento: boolean; }
interface SolicitudDetalle {
  id: string; codigo: string; tipo: TipoSolicitud; nombreTipo: string; solicitanteNombre: string; solicitanteIdentificacion: string | null; solicitanteCorreo: string | null;
  solicitanteTelefono: string | null; medioNotificacion: string | null; canal: string | null; asunto: string; detalle: string; recibidaEn: string; estado: EstadoSolicitud;
  plazoDias: number; vence: string; restantes: number; semaforo: Semaforo; prorrogaDias: number; motivoProrroga: string | null; unidadId: string | null; unidad: string | null;
  asignadaA: string | null; asignado: string | null; resultado: Resultado | null; respuesta: string | null; fundamento: string | null; respondidaEn: string | null; respondio: string | null;
  documentoEntrada: { id: string; codigo: string; titulo: string } | null; documentoRespuesta: { id: string; codigo: string; titulo: string } | null;
  documentos: DocumentoEntregado[]; puedeProrrogar: boolean; prorrogaMaxima: number; puedeComplementar: boolean;
  delPortal?: boolean; conClave?: boolean; adjuntos?: { id: string; nombreArchivo: string; tipoContenido: string; tamano: number }[];
  prevencion: string | null; prevenidaEn: string | null; subsanarAntes: string | null; subsanacion: string | null; subsanadaEn: string | null;
  puedePrevenir: boolean; puedeSubsanar: boolean;
}
interface FilaEstadistica { tipo: string; recibidas: number; atendidas: number; rechazadas: number; desistidas: number; abiertas: number; enPlazo: number; fueraDePlazo: number;
  prorrogas: number; prevenciones: number; promedioDiasHabiles: number | null; }
interface Estadistica { anio: number; porTipo: FilaEstadistica[]; total: FilaEstadistica; fundamento: string; }
interface Resumen { abiertas: number; vencidas: number; porVencer: number; atendidasMes: number; }
interface Feriado { id: string; fecha: string; nombre: string; anual: boolean; }
interface Sujeto { tipo: 'Usuario' | 'Unidad' | 'Rol'; id: string; nombre: string; detalle: string | null; }

export const NOMBRE_TIPO_SOLICITUD: Record<TipoSolicitud, string> = {
  InformacionPublica: 'Información pública', Peticion: 'Derecho de petición', AccesoDatos: 'Acceso a datos personales',
  Rectificacion: 'Rectificación de datos', Cancelacion: 'Cancelación de datos', Oposicion: 'Oposición al tratamiento',
};
const NOMBRE_ESTADO: Record<EstadoSolicitud, string> = { Recibida: 'Recibida', EnTramite: 'En trámite', Atendida: 'Atendida', Rechazada: 'Denegada', Desistida: 'Desistida', Prevenida: 'Prevenida' };
const NOMBRE_RESULTADO: Record<Resultado, string> = { Concedida: 'Concedida', Parcial: 'Concedida en parte', Denegada: 'Denegada', Inadmisible: 'Inadmisible' };
const CLASE_SEMAFORO: Record<Semaforo, string> = { 'en-plazo': 'ok', 'por-vencer': 'aviso', vencida: 'error', cerrada: '', prevenida: 'aviso' };

function textoPlazo(s: { semaforo: Semaforo; restantes: number }): string {
  if (s.semaforo === 'cerrada') return 'Cerrada';
  if (s.semaforo === 'prevenida') return 'Prevenida: espera que la persona subsane';
  if (s.restantes < 0) return `Vencida hace ${-s.restantes} día(s) hábil(es)`;
  if (s.restantes === 0) return 'Vence hoy';
  return `${s.restantes} día(s) hábil(es)`;
}

/** Bandeja de solicitudes: indicadores, filtros, registro de nuevas y los días no hábiles del calendario. */
@Component({
  selector: 'app-solicitudes',
  imports: [FormsModule, RouterLink, Icono, Vacio, FechaPipe, Pestanas, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Transparencia</div><h1>Solicitudes de información</h1>
        <p>Acceso a la información pública, derecho de petición y derechos sobre los datos personales, con su plazo legal en días hábiles.</p></div>
      <div class="fila-btn">
        @if (gestiona) {
          <button class="btn sec" type="button" (click)="exportar()"><app-icono nombre="download" [tam]="16" />Exportar a Excel</button>
          <button class="btn" type="button" (click)="nueva()"><app-icono nombre="plus" [tam]="16" />Registrar solicitud</button>
        }
      </div>
    </div>

    @if (resumen(); as r) {
      <section class="rejilla r-4 kpis" style="margin-bottom:1.2rem" aria-label="Situación de las solicitudes">
        <button class="tarjeta kpi enlace-tarjeta" type="button" (click)="filtrar('abiertas')"><span class="etq"><app-icono nombre="inbox" />Abiertas</span><span class="val">{{ r.abiertas }}</span><small>recibidas o en trámite</small></button>
        <button class="tarjeta kpi enlace-tarjeta" type="button" [class.aviso]="r.porVencer > 0" (click)="filtrar('por-vencer')"><span class="etq"><app-icono nombre="hourglass" />Por vencer</span><span class="val">{{ r.porVencer }}</span><small>dentro del margen de aviso</small></button>
        <button class="tarjeta kpi enlace-tarjeta" type="button" [class.urgente]="r.vencidas > 0" (click)="filtrar('vencidas')"><span class="etq"><app-icono nombre="triangle-alert" />Vencidas</span><span class="val">{{ r.vencidas }}</span><small>sin respuesta en plazo</small></button>
        <div class="tarjeta kpi"><span class="etq"><app-icono nombre="circle-check" />Atendidas este mes</span><span class="val">{{ r.atendidasMes }}</span><small>con respuesta registrada</small></div>
      </section>
    }

    <div class="pestanas" appPestanas="panel-solicitudes" aria-label="Secciones" style="margin-bottom:1rem">
      <button type="button" role="tab" [attr.aria-selected]="pestana() === 'lista'" (click)="pestana.set('lista')"><app-icono nombre="message-square-text" [tam]="16" />Solicitudes</button>
      <button type="button" role="tab" [attr.aria-selected]="pestana() === 'estadistica'" (click)="abrirEstadistica()"><app-icono nombre="chart-column" [tam]="16" />Estadística anual</button>
      @if (gestiona) { <button type="button" role="tab" [attr.aria-selected]="pestana() === 'calendario'" (click)="abrirCalendario()"><app-icono nombre="calendar" [tam]="16" />Días no hábiles</button> }
    </div>

    <div id="panel-solicitudes">
    @if (pestana() === 'lista') {
      <section class="tarjeta">
        <div class="filtros" style="display:flex;gap:.6rem;flex-wrap:wrap;margin-bottom:.8rem">
          <label class="campo" style="min-width:14rem;flex:1"><span>Buscar</span>
            <input type="search" name="q" [ngModel]="q()" (ngModelChange)="q.set($event)" (keyup.enter)="cargar()" placeholder="Código, solicitante o asunto" /></label>
          <label class="campo"><span>Vista</span>
            <select name="vista" [ngModel]="vista()" (ngModelChange)="vista.set($event); cargar()">
              <option value="abiertas">Abiertas</option><option value="por-vencer">Por vencer</option><option value="vencidas">Vencidas</option>
              <option value="mias">Asignadas a mí</option><option value="">Todas</option></select></label>
          <label class="campo"><span>Tipo</span>
            <select name="tipo" [ngModel]="tipo()" (ngModelChange)="tipo.set($event); cargar()"><option value="">Todos</option>
              @for (t of tipos(); track t) { <option [value]="t">{{ nombreTipo(t) }}</option> }</select></label>
        </div>
        <div class="tabla-envoltura"><table class="tabla">
          <thead><tr><th>Solicitud</th><th>Tipo</th><th>Solicitante</th><th>Recibida</th><th>Plazo</th><th>Atiende</th><th>Estado</th></tr></thead>
          <tbody>
            @for (s of lista(); track s.id) {
              <tr><td><a [routerLink]="['/solicitudes', s.id]" class="mono"><b>{{ s.codigo }}</b></a>@if (s.delPortal) { <span class="pastilla info" title="Presentada por la persona en el portal ciudadano; la respuesta le llega por correo y al portal">Portal</span> }<br /><small>{{ s.asunto }}</small></td>
                <td>{{ nombreTipo(s.tipo) }}</td><td>{{ s.solicitante }}</td><td>{{ s.recibidaEn | fecha: false }}</td>
                <td><span [class]="'pastilla ' + claseSemaforo(s.semaforo)">{{ plazo(s) }}</span><br /><small class="tenue">vence {{ s.vence | fecha: false }}@if (s.prorrogaDias) { · prorrogada }</small></td>
                <td>{{ s.asignado ?? s.unidad ?? '—' }}</td>
                <td>{{ estado(s.estado) }}@if (s.resultado) { <br /><small class="tenue">{{ resultado(s.resultado) }}</small> }</td></tr>
            } @empty { <tr><td colspan="7"><app-vacio icono="message-square-text" titulo="Sin solicitudes" texto="No hay solicitudes con estos filtros." /></td></tr> }
          </tbody>
        </table></div>
      </section>
    } @else if (pestana() === 'estadistica') {
      <section class="tarjeta">
        <div class="tarjeta-cab"><div><h2>Estadística anual de solicitudes</h2><p class="pequeno tenue">{{ est()?.fundamento }}</p></div>
          <select class="entrada compacta" name="anioEst" [ngModel]="anioEst()" (ngModelChange)="anioEst.set(+$event); abrirEstadistica()" aria-label="Año">
            @for (a of aniosEst; track a) { <option [ngValue]="a">{{ a }}</option> }
          </select></div>
        @if (est(); as e) {
          <div class="tabla-envoltura"><table class="tabla">
            <caption class="solo-lectores">Solicitudes del {{ e.anio }} por tipo</caption>
            <thead><tr><th>Tipo</th><th>Recibidas</th><th>Atendidas</th><th>Denegadas</th><th>Desistidas</th><th>Abiertas</th><th>En plazo</th><th>Fuera de plazo</th><th>Prórrogas</th><th>Prevenciones</th><th>Promedio (días hábiles)</th></tr></thead>
            <tbody>
              @for (f of e.porTipo.concat([e.total]); track f.tipo) {
                <tr [style.font-weight]="f.tipo === 'Total' ? 600 : null"><td>{{ f.tipo }}</td><td>{{ f.recibidas }}</td><td>{{ f.atendidas }}</td><td>{{ f.rechazadas }}</td><td>{{ f.desistidas }}</td>
                  <td>{{ f.abiertas }}</td><td>{{ f.enPlazo }}</td><td>{{ f.fueraDePlazo }}</td><td>{{ f.prorrogas }}</td><td>{{ f.prevenciones }}</td><td>{{ f.promedioDiasHabiles ?? '—' }}</td></tr>
              }
            </tbody>
          </table></div>
        }
      </section>
    } @else {
      <section class="tarjeta">
        <div class="tarjeta-cab"><div><h2>Días no hábiles</h2><p class="pequeno tenue">Los plazos no cuentan sábados, domingos ni estos días. Los anuales se repiten cada año (feriados de fecha fija); los demás, solo esa fecha (asuetos, feriados móviles).</p></div>
          <div class="fila-entre" style="gap:.4rem">
            <select class="entrada compacta" name="anioPrecarga" [ngModel]="anioPrecarga()" (ngModelChange)="anioPrecarga.set(+$event)" aria-label="Año a precargar">
              @for (a of aniosPrecarga; track a) { <option [ngValue]="a">{{ a }}</option> }
            </select>
            <button class="btn sec chico" type="button" (click)="precargarFeriados()" [disabled]="precargando()" title="Feriados de fecha fija y Jueves y Viernes Santo del año"><app-icono nombre="calendar" [tam]="14" />Precargar feriados de Costa Rica</button>
          </div></div>
        <form class="rejilla-campos" (ngSubmit)="agregarFeriado()" novalidate style="align-items:end;margin-bottom:1rem">
          <label class="campo"><span>Fecha <em>*</em></span><input type="date" name="fFecha" [ngModel]="fFecha()" (ngModelChange)="fFecha.set($event)" /></label>
          <label class="campo"><span>Nombre <em>*</em></span><input name="fNombre" maxlength="120" [ngModel]="fNombre()" (ngModelChange)="fNombre.set($event)" /></label>
          <label class="interruptor"><input type="checkbox" name="fAnual" [ngModel]="fAnual()" (ngModelChange)="fAnual.set($event)" /><span>Se repite cada año</span></label>
          <button class="btn sec" type="submit" [disabled]="!fFecha() || !fNombre().trim()"><app-icono nombre="plus" [tam]="16" />Agregar</button>
        </form>
        <ul class="lista">
          @for (f of feriados(); track f.id) {
            <li class="fila-entre"><span><b>{{ f.nombre }}</b> <small class="tenue">{{ f.anual ? 'Cada ' + (f.fecha | fecha: false).slice(0, 5) : (f.fecha | fecha: false) }}</small></span>
              <button class="btn fantasma chico" type="button" (click)="quitarFeriado(f)" [attr.aria-label]="'Quitar ' + f.nombre"><app-icono nombre="trash-2" [tam]="14" /></button></li>
          } @empty { <li><app-vacio icono="calendar" titulo="Sin días no hábiles" texto="Agregue los feriados y asuetos para que los plazos se calculen bien." /></li> }
        </ul>
      </section>
    }
    </div>

    <dialog #dlg aria-labelledby="tit-sol">
      <form (ngSubmit)="guardar()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-sol">Registrar solicitud</h2><p>El plazo se calcula en días hábiles desde el día siguiente a la recepción.</p></div>
          <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          <div class="rejilla-campos">
            <label class="campo"><span>Tipo <em>*</em></span>
              <select name="tipoN" [ngModel]="f().tipo" (ngModelChange)="campo('tipo', $event)">@for (t of tipos(); track t) { <option [value]="t">{{ nombreTipo(t) }}</option> }</select></label>
            <label class="campo"><span>Recibida el</span><input type="date" name="recibida" [ngModel]="f().recibidaEl" (ngModelChange)="campo('recibidaEl', $event)" />
              <small class="ayuda">Vacío: hoy.</small></label>
            <label class="campo"><span>Canal</span>
              <select name="canal" [ngModel]="f().canal" (ngModelChange)="campo('canal', $event)"><option value="">—</option>
                @for (c of canales(); track c.codigo) { <option [value]="c.nombre">{{ c.nombre }}</option> }</select></label>
          </div>
          <fieldset class="grupo-campos"><legend>Solicitante</legend>
            <div class="rejilla-campos">
              <label class="campo" style="grid-column:span 2"><span>Nombre <em>*</em></span><input name="nombre" maxlength="200" [ngModel]="f().solicitanteNombre" (ngModelChange)="campo('solicitanteNombre', $event)" [attr.aria-invalid]="!!errores()['solicitanteNombre']" />
                @if (errores()['solicitanteNombre']) { <small class="error-campo">{{ errores()['solicitanteNombre'] }}</small> }</label>
              <label class="campo"><span>Identificación</span><input name="ident" maxlength="40" [ngModel]="f().solicitanteIdentificacion" (ngModelChange)="campo('solicitanteIdentificacion', $event)" /></label>
              <label class="campo"><span>Correo</span><input type="email" name="correo" maxlength="200" [ngModel]="f().solicitanteCorreo" (ngModelChange)="campo('solicitanteCorreo', $event)" [attr.aria-invalid]="!!errores()['solicitanteCorreo']" />
                @if (errores()['solicitanteCorreo']) { <small class="error-campo">{{ errores()['solicitanteCorreo'] }}</small> }</label>
              <label class="campo"><span>Teléfono</span><input name="tel" maxlength="40" [ngModel]="f().solicitanteTelefono" (ngModelChange)="campo('solicitanteTelefono', $event)" /></label>
              <label class="campo"><span>Medio para notificar</span><input name="medio" maxlength="300" [ngModel]="f().medioNotificacion" (ngModelChange)="campo('medioNotificacion', $event)" placeholder="Correo, dirección…" /></label>
            </div>
          </fieldset>
          <label class="campo"><span>Asunto <em>*</em></span><input name="asunto" maxlength="300" [ngModel]="f().asunto" (ngModelChange)="campo('asunto', $event)" [attr.aria-invalid]="!!errores()['asunto']" />
            @if (errores()['asunto']) { <small class="error-campo">{{ errores()['asunto'] }}</small> }</label>
          <label class="campo"><span>Qué solicita <em>*</em></span><textarea name="detalle" rows="4" maxlength="4000" [ngModel]="f().detalle" (ngModelChange)="campo('detalle', $event)" [attr.aria-invalid]="!!errores()['detalle']"></textarea>
            @if (errores()['detalle']) { <small class="error-campo">{{ errores()['detalle'] }}</small> }</label>
          <label class="campo"><span>Documento de la solicitud en SGDI</span><app-selector name="entrada" [fuente]="docsPorCodigo" placeholder="Busque por código, título o remitente" [ngModel]="f().documentoEntrada" (ngModelChange)="campo('documentoEntrada', $event)" [invalido]="!!errores()['documentoEntrada']" />
            <small class="ayuda">Opcional: el escrito o correo recibido, si ya está registrado.</small>
            @if (errores()['documentoEntrada']) { <small class="error-campo">{{ errores()['documentoEntrada'] }}</small> }</label>
          @if (errores()['general'] || errores()['recibidaEl']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] || errores()['recibidaEl'] }}</div></div> }
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="ocupado()"><app-icono nombre="save" [tam]="16" />Registrar</button></div>
      </form>
    </dialog>
  `,
})
export class Solicitudes implements OnInit {
  protected readonly docsPorCodigo = inject(FuentesService).documentos({ valor: 'codigo' });
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly router = inject(Router);
  private readonly sesion = inject(SesionService);
  protected readonly gestiona = this.sesion.tiene('solicitudes.gestionar');
  private readonly etq = inject(EtiquetasService).usar('tipo_solicitud', 'resultado_solicitud', 'canal_solicitud');
  protected readonly tipos = computed(() => this.etq.codigos('tipo_solicitud', Object.keys(NOMBRE_TIPO_SOLICITUD) as TipoSolicitud[], this.f().tipo));
  protected readonly canales = computed(() => this.etq.activos('canal_solicitud', ['Ventanilla', 'Correo electrónico', 'Portal web', 'Correo postal', 'Teléfono']));
  private readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');

  protected readonly pestana = signal<'lista' | 'calendario' | 'estadistica'>('lista');
  protected readonly est = signal<Estadistica | null>(null);
  protected readonly anioEst = signal(new Date().getFullYear());
  protected readonly aniosEst = [0, 1, 2, 3, 4].map((i) => new Date().getFullYear() - i);
  protected readonly lista = signal<SolicitudLista[]>([]);
  protected readonly resumen = signal<Resumen | null>(null);
  protected readonly q = signal('');
  protected readonly vista = signal('abiertas');
  protected readonly tipo = signal('');
  protected readonly feriados = signal<Feriado[]>([]);
  protected readonly fFecha = signal('');
  protected readonly fNombre = signal('');
  protected readonly fAnual = signal(true);
  protected readonly f = signal(this.vacia());
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly ocupado = signal(false);

  protected nombreTipo = (t: TipoSolicitud) => this.etq.nombre('tipo_solicitud', t, NOMBRE_TIPO_SOLICITUD[t]);
  protected estado = (e: EstadoSolicitud) => NOMBRE_ESTADO[e];
  protected resultado = (r: Resultado) => this.etq.nombre('resultado_solicitud', r, NOMBRE_RESULTADO[r]);
  protected claseSemaforo = (s: Semaforo) => CLASE_SEMAFORO[s];
  protected plazo = textoPlazo;

  private vacia() {
    return { tipo: 'InformacionPublica' as TipoSolicitud, solicitanteNombre: '', solicitanteIdentificacion: '', solicitanteCorreo: '', solicitanteTelefono: '',
      medioNotificacion: '', canal: '', asunto: '', detalle: '', recibidaEl: '', documentoEntrada: '' };
  }

  /** ?pestana=calendario (desde el aviso de diciembre). */
  readonly pestanaInicial = input<string | undefined>(undefined, { alias: 'pestana' });

  ngOnInit(): void {
    void this.cargar();
    if (this.pestanaInicial() === 'calendario' && this.gestiona) void this.abrirCalendario();
  }

  protected readonly anioPrecarga = signal(new Date().getMonth() === 11 ? new Date().getFullYear() + 1 : new Date().getFullYear());
  protected readonly aniosPrecarga = [new Date().getFullYear(), new Date().getFullYear() + 1];
  protected readonly precargando = signal(false);

  /** Agrega los feriados de Costa Rica que falten: los de fecha fija (anuales) y Jueves y Viernes Santo del año elegido. */
  protected async precargarFeriados(): Promise<void> {
    this.precargando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ agregados: number; nombres: string[] }>(`/api/feriados/costa-rica/${this.anioPrecarga()}`, {}));
      if (r.agregados) this.avisos.ok(`Se agregaron ${r.agregados} feriado(s): ${r.nombres.join(', ')}. Revise los traslados a lunes que disponga la ley para ese año.`);
      else this.avisos.ok(`Los feriados de Costa Rica de ${this.anioPrecarga()} ya estaban registrados.`);
      await this.abrirCalendario();
    } catch (e) { this.avisos.error(mensajeError(e)); } finally { this.precargando.set(false); }
  }

  async cargar(): Promise<void> {
    try {
      let p = new HttpParams();
      if (this.vista()) p = p.set('vista', this.vista());
      if (this.tipo()) p = p.set('tipo', this.tipo());
      if (this.q().trim()) p = p.set('q', this.q().trim());
      const [l, r] = await Promise.all([
        firstValueFrom(this.http.get<SolicitudLista[]>('/api/solicitudes', { params: p })),
        firstValueFrom(this.http.get<Resumen>('/api/solicitudes/resumen')),
      ]);
      this.lista.set(l);
      this.resumen.set(r);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected filtrar(v: string): void {
    this.pestana.set('lista');
    this.vista.set(v);
    void this.cargar();
  }

  protected campo<K extends keyof ReturnType<Solicitudes['vacia']>>(k: K, v: ReturnType<Solicitudes['vacia']>[K]): void {
    this.f.update((x) => ({ ...x, [k]: v }));
  }

  protected nueva(): void {
    this.f.set(this.vacia());
    this.errores.set({});
    this.dlg()?.nativeElement.showModal();
  }

  protected async guardar(): Promise<void> {
    const v = this.f();
    this.ocupado.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ id: string; codigo: string; vence: string }>('/api/solicitudes', {
        ...v, recibidaEl: v.recibidaEl || null, canal: v.canal || null, documentoEntrada: v.documentoEntrada.trim() || null,
        solicitanteIdentificacion: v.solicitanteIdentificacion.trim() || null, solicitanteCorreo: v.solicitanteCorreo.trim() || null,
        solicitanteTelefono: v.solicitanteTelefono.trim() || null, medioNotificacion: v.medioNotificacion.trim() || null,
      }));
      this.dlg()?.nativeElement.close();
      this.avisos.ok(`Solicitud ${r.codigo} registrada.`);
      await this.router.navigate(['/solicitudes', r.id]);
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
    } finally {
      this.ocupado.set(false);
    }
  }

  protected async exportar(): Promise<void> {
    try {
      await descargarProtegido(this.http, '/api/solicitudes/exportar?hoja=xlsx', 'solicitudes.xlsx');
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async abrirEstadistica(): Promise<void> {
    this.pestana.set('estadistica');
    try {
      this.est.set(await firstValueFrom(this.http.get<Estadistica>(`/api/solicitudes/estadistica?anio=${this.anioEst()}`)));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async abrirCalendario(): Promise<void> {
    this.pestana.set('calendario');
    try {
      this.feriados.set(await firstValueFrom(this.http.get<Feriado[]>('/api/feriados')));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async agregarFeriado(): Promise<void> {
    try {
      await firstValueFrom(this.http.post('/api/feriados', { fecha: this.fFecha(), nombre: this.fNombre().trim(), anual: this.fAnual() }));
      this.fFecha.set(''); this.fNombre.set('');
      await this.abrirCalendario();
    } catch (e) {
      this.avisos.error(Object.values(erroresCampo(e))[0] ?? mensajeError(e));
    }
  }

  protected async quitarFeriado(f: Feriado): Promise<void> {
    if (!await preguntar(`¿Quitar «${f.nombre}»? Los plazos ya calculados no cambian.`)) return;
    try {
      await firstValueFrom(this.http.delete(`/api/feriados/${f.id}`));
      await this.abrirCalendario();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }
}

/** Ficha de una solicitud: plazo, asignación, prórroga, documentos que se entregan y respuesta. */
@Component({
  selector: 'app-solicitud',
  imports: [FormsModule, RouterLink, Icono, FechaPipe, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (s(); as s) {
      <div class="pagina-cab">
        <div><div class="ceja">{{ s.nombreTipo }}</div><h1>{{ s.codigo }}</h1><p>{{ s.asunto }}</p></div>
        <div class="fila-btn"><a class="btn sec" routerLink="/solicitudes"><app-icono nombre="arrow-left" [tam]="16" />Solicitudes</a>
          @if (abierta() && gestiona) { <button class="btn fantasma" type="button" (click)="desistir(s)">Registrar desistimiento</button> }</div>
      </div>

      <div [class]="'aviso-banda ' + (s.semaforo === 'vencida' ? 'error' : s.semaforo === 'por-vencer' ? 'aviso' : s.semaforo === 'cerrada' ? 'ok' : 'info')" style="margin-bottom:1rem">
        <app-icono [nombre]="s.semaforo === 'cerrada' ? 'circle-check' : 'hourglass'" />
        <div>@if (s.semaforo === 'cerrada') { <b>{{ estadoNombre(s.estado) }}</b>@if (s.respondidaEn) { el {{ s.respondidaEn | fecha }} } }
          @else if (s.semaforo === 'prevenida') { <b>Prevenida.</b> La persona tiene hasta el {{ s.subsanarAntes | fecha: false }} para subsanar; si no lo hace, la solicitud se archiva sola (Ley 10554). Cuando subsane, el plazo de {{ s.plazoDias }} días hábiles corre completo desde ese día. }
          @else { <b>{{ plazo(s) }}.</b> Vence el {{ s.vence | fecha: false }} ({{ s.plazoDias }} días hábiles desde el {{ (s.subsanadaEn ?? s.recibidaEn) | fecha: false }}@if (s.subsanadaEn) { , cuando se subsanó }@if (s.prorrogaDias) { , más {{ s.prorrogaDias }} de prórroga }). }</div>
      </div>

      @if (s.puedeSubsanar) {
        <form class="tarjeta" (ngSubmit)="subsanar(s)" novalidate style="margin-bottom:1rem">
          <div class="tarjeta-cab"><div><h2>Registrar la subsanación</h2><p class="pequeno tenue">Si la persona trajo lo que se le previno por otro medio (ventanilla, correo), regístrelo aquí. Desde el portal lo hace ella misma.</p></div></div>
          <label class="campo"><span>Qué aportó <em>*</em></span><textarea name="subTexto" rows="3" maxlength="4000" [ngModel]="subTexto()" (ngModelChange)="subTexto.set($event)"></textarea></label>
          <button class="btn" type="submit" [disabled]="subTexto().trim().length < 3"><app-icono nombre="check" [tam]="16" />Registrar subsanación</button>
        </form>
      }

      <div class="rejilla r-principal">
        <div class="pila">
          <section class="tarjeta">
            <div class="tarjeta-cab"><h2>Solicitud</h2></div>
            <p style="white-space:pre-line;margin-bottom:1rem">{{ s.detalle }}</p>
            @if (s.prevencion) {
              <div class="aviso-banda aviso pequeno" style="margin-bottom:.8rem"><app-icono nombre="circle-alert" />
                <div><b>Prevención del {{ s.prevenidaEn | fecha }}:</b> {{ s.prevencion }}
                  @if (s.subsanacion) { <br /><b>Subsanó el {{ s.subsanadaEn | fecha }}:</b> {{ s.subsanacion }} }</div></div>
            }
            @if (s.adjuntos?.length) {
              <ul class="lista" aria-label="Archivos que adjuntó la persona" style="margin-bottom:1rem">
                @for (a of s.adjuntos; track a.id) {
                  <li class="fila-entre"><span><app-icono nombre="paperclip" [tam]="14" /> {{ a.nombreArchivo }} <small class="tenue">{{ kb(a.tamano) }} KB</small></span>
                    <button class="btn fantasma chico" type="button" (click)="bajarAdjunto(s, a.id, a.nombreArchivo)"><app-icono nombre="download" [tam]="14" />Descargar</button></li>
                }
              </ul>
            }
            <dl class="dl">
              <dt>Solicitante</dt><dd>{{ s.solicitanteNombre }}@if (s.solicitanteIdentificacion) { · {{ s.solicitanteIdentificacion }} }</dd>
              @if (s.solicitanteCorreo) { <dt>Correo</dt><dd>{{ s.solicitanteCorreo }}</dd> }
              @if (s.solicitanteTelefono) { <dt>Teléfono</dt><dd>{{ s.solicitanteTelefono }}</dd> }
              @if (s.medioNotificacion) { <dt>Notificar en</dt><dd>{{ s.medioNotificacion }}</dd> }
              <dt>Recibida</dt><dd>{{ s.recibidaEn | fecha }}@if (s.canal) { · {{ s.canal }} }</dd>
              @if (s.documentoEntrada; as d) { <dt>Escrito</dt><dd><a [routerLink]="['/documentos', d.id]" class="mono">{{ d.codigo }}</a> {{ d.titulo }}</dd> }
              <dt>Atiende</dt><dd>{{ s.asignado ?? s.unidad ?? 'Sin asignar' }}@if (s.asignado && s.unidad) { · {{ s.unidad }} }</dd>
              @if (s.motivoProrroga) { <dt>Prórroga</dt><dd>{{ s.prorrogaDias }} días hábiles: {{ s.motivoProrroga }}</dd> }
              @if (!s.delPortal) {
                <dt>Consulta sin cuenta</dt>
                <dd>@if (claveNueva(); as k) {
                      <span class="mono"><b>{{ k.clave }}</b></span> <small class="tenue">Entréguela a la persona: no se volverá a mostrar.{{ k.enviada ? ' También se envió a su correo.' : '' }}</small>
                    } @else {
                      {{ s.conClave ? 'Tiene clave de consulta.' : 'Sin clave.' }}
                      @if (gestiona) { <button class="btn fantasma chico" type="button" (click)="generarClave(s)" [disabled]="generandoClave()"><app-icono nombre="key-round" [tam]="14" />{{ s.conClave ? 'Renovar clave' : 'Generar clave' }}</button>
                        <button class="btn fantasma chico" type="button" (click)="generarClave(s, true)" [disabled]="generandoClave()" title="Genera la clave y descarga un comprobante imprimible con código QR"><app-icono nombre="printer" [tam]="14" />Comprobante</button> }
                    }</dd>
              }
            </dl>
          </section>

          <section class="tarjeta">
            <div class="tarjeta-cab"><div><h2>Documentos que se entregan</h2><p class="pequeno tenue">Solo documentos de nivel público o versiones públicas (con los datos protegidos tachados).</p></div></div>
            <ul class="lista">
              @for (d of s.documentos; track d.documentoId) {
                <li class="fila-entre"><span><a [routerLink]="['/documentos', d.documentoId]" class="mono">{{ d.codigo }}</a> {{ d.titulo }}
                  @if (d.versionPublica) { <span class="pastilla info"><app-icono nombre="eraser" [tam]="12" />Versión pública de {{ d.origen ?? 'otro documento' }}</span> }
                  @if (d.complemento) { <span class="pastilla" title="Agregado después de registrar la respuesta"><app-icono nombre="plus" [tam]="12" />Agregado después de la respuesta</span> }</span>
                  @if (abierta()) { <button class="btn fantasma chico" type="button" (click)="quitarDoc(s, d)" [attr.aria-label]="'Quitar ' + d.codigo"><app-icono nombre="x" [tam]="12" /></button> }</li>
              } @empty { <li class="pequeno tenue">Ninguno todavía.</li> }
            </ul>
            @if (abierta()) {
              <form class="fila-btn" style="margin-top:.6rem;align-items:end" (ngSubmit)="adjuntar(s)" novalidate>
                <label class="campo" style="flex:1"><span>Documentos a entregar</span><app-selector name="adj" multiple [fuente]="docsEntregables" placeholder="Busque y elija uno o varios documentos" [ngModel]="adjunto()" (ngModelChange)="adjunto.set($event)" /></label>
                <button class="btn sec" type="submit" [disabled]="!adjunto().length || enviandoAdj()"><app-icono nombre="plus" [tam]="16" />Agregar{{ adjunto().length > 1 ? ' ' + adjunto().length : '' }}</button>
              </form>
              @if (errorAdjunto()) { <div class="aviso-banda error pequeno" role="alert" style="margin-top:.5rem"><app-icono nombre="circle-alert" /><div>{{ errorAdjunto() }}</div></div> }
            } @else if (s.puedeComplementar) {
              <form style="margin-top:.8rem;border-top:1px solid var(--borde-suave);padding-top:.8rem" (ngSubmit)="complementar(s)" novalidate>
                <h3 style="font-size:.95rem;margin:0 0 .2rem">Completar la entrega</h3>
                <p class="pequeno tenue" style="margin:0 0 .5rem">La solicitud ya se respondió. Si faltó entregar algo, agréguelo aquí: queda en la bitácora y se avisa por correo al solicitante@if (s.canal === 'Portal ciudadano') {, que lo verá en el portal}.</p>
                <label class="campo"><span>Documentos a agregar</span><app-selector name="comp" multiple [fuente]="docsEntregables" placeholder="Busque y elija uno o varios documentos" [ngModel]="complemento()" (ngModelChange)="complemento.set($event)" /></label>
                <label class="campo"><span>Nota para el solicitante (opcional)</span><input name="notaComp" maxlength="1000" [ngModel]="notaComplemento()" (ngModelChange)="notaComplemento.set($event)" placeholder="Por ejemplo: adjuntamos el reglamento solicitado." /></label>
                <button class="btn sec" type="submit" [disabled]="!complemento().length || enviandoComp()"><app-icono nombre="send" [tam]="16" />Agregar y avisar al solicitante</button>
                @if (errorComplemento()) { <div class="aviso-banda error pequeno" role="alert" style="margin-top:.5rem"><app-icono nombre="circle-alert" /><div>{{ errorComplemento() }}</div></div> }
              </form>
            }
          </section>

          @if (!abierta() && s.respuesta) {
            <section class="tarjeta">
              <div class="tarjeta-cab"><h2>Respuesta</h2></div>
              <dl class="dl">
                @if (s.resultado) { <dt>Resultado</dt><dd><b>{{ resultadoNombre(s.resultado) }}</b></dd> }
                <dt>Respuesta</dt><dd style="white-space:pre-line">{{ s.respuesta }}</dd>
                @if (s.fundamento) { <dt>Fundamento</dt><dd>{{ s.fundamento }}</dd> }
                @if (s.documentoRespuesta; as d) { <dt>Oficio</dt><dd><a [routerLink]="['/documentos', d.id]" class="mono">{{ d.codigo }}</a> {{ d.titulo }}</dd> }
                <dt>Respondió</dt><dd>{{ s.respondio }} · {{ s.respondidaEn | fecha }}</dd>
              </dl>
            </section>
          }
        </div>

        @if (abierta()) {
          <div class="pila">
            @if (gestiona) {
              <form class="tarjeta" (ngSubmit)="asignar(s)" novalidate>
                <div class="tarjeta-cab"><div><h2>Asignar</h2><p class="pequeno tenue">Unidad o persona que prepara la respuesta. Recibe un aviso.</p></div></div>
                <label class="campo"><span>Buscar persona o unidad</span>
                  <input name="buscar" [ngModel]="buscar()" (ngModelChange)="buscarSujetos($event)" placeholder="Nombre…" /></label>
                @if (sujetos().length) {
                  <ul class="lista" style="max-height:12rem;overflow:auto">
                    @for (x of sujetos(); track x.id) {
                      <li class="con-boton"><button type="button" class="fila-boton" [attr.aria-pressed]="destino()?.id === x.id" (click)="destino.set(x)">
                        <span class="txt"><b>{{ x.nombre }}</b><small>{{ x.tipo === 'Unidad' ? 'Unidad' : x.detalle }}</small></span></button></li>
                    }
                  </ul>
                }
                <button class="btn sec" type="submit" [disabled]="!destino()"><app-icono nombre="send" [tam]="16" />Asignar@if (destino(); as d) { a {{ d.nombre }} }</button>
              </form>
            }
            @if (s.puedePrevenir) {
              <form class="tarjeta" (ngSubmit)="prevenir(s)" novalidate>
                <div class="tarjeta-cab"><div><h2>Prevenir</h2><p class="pequeno tenue">Si la solicitud no es clara o le falta algo, pídale a la persona que la aclare o complete. Solo dentro de los 3 días hábiles desde que se recibió y una sola vez (Ley 10554); tendrá 5 días hábiles para subsanar.</p></div></div>
                <label class="campo"><span>Qué debe aclarar o completar <em>*</em></span><textarea name="prevTexto" rows="3" maxlength="2000" [ngModel]="prevTexto()" (ngModelChange)="prevTexto.set($event)"></textarea></label>
                <button class="btn sec" type="submit" [disabled]="prevTexto().trim().length < 10"><app-icono nombre="circle-alert" [tam]="16" />Enviar prevención</button>
              </form>
            }
            @if (s.puedeProrrogar && s.prorrogaMaxima > 0) {
              <form class="tarjeta" (ngSubmit)="prorrogar(s)" novalidate>
                <div class="tarjeta-cab"><div><h2>Prórroga</h2><p class="pequeno tenue">Una sola vez, antes del vencimiento y con motivo; comuníquela a la persona.</p></div></div>
                <label class="campo"><span>Días hábiles (máximo {{ s.prorrogaMaxima }}) <em>*</em></span>
                  <input type="number" name="dias" min="1" [max]="s.prorrogaMaxima" [ngModel]="pDias()" (ngModelChange)="pDias.set(+$event)" /></label>
                <label class="campo"><span>Motivo <em>*</em></span><textarea name="pMotivo" rows="2" maxlength="1000" [ngModel]="pMotivo()" (ngModelChange)="pMotivo.set($event)"></textarea></label>
                <button class="btn sec" type="submit" [disabled]="pMotivo().trim().length < 10 || pDias() < 1 || pDias() > s.prorrogaMaxima"><app-icono nombre="calendar-clock" [tam]="16" />Prorrogar</button>
              </form>
            }
            <form class="tarjeta" (ngSubmit)="responder(s)" novalidate>
              <div class="tarjeta-cab"><div><h2>Responder</h2><p class="pequeno tenue">Cierra la solicitud. Notifique la respuesta por el medio indicado.</p></div></div>
              <label class="campo"><span>Resultado <em>*</em></span>
                <select name="res" [ngModel]="rResultado()" (ngModelChange)="rResultado.set($event)">
                  @for (r of resultados(); track r) { <option [value]="r">{{ resultadoNombre(r) }}</option> }</select></label>
              <label class="campo"><span>Respuesta <em>*</em></span>
                <textarea name="resp" rows="4" maxlength="4000" [ngModel]="rTexto()" (ngModelChange)="rTexto.set($event)" [attr.aria-invalid]="!!erroresResp()['respuesta']"></textarea>
                @if (erroresResp()['respuesta']) { <small class="error-campo">{{ erroresResp()['respuesta'] }}</small> }</label>
              @if (rResultado() !== 'Concedida') {
                <label class="campo"><span>Fundamento legal <em>*</em></span>
                  <textarea name="fund" rows="2" maxlength="2000" [ngModel]="rFundamento()" (ngModelChange)="rFundamento.set($event)" [attr.aria-invalid]="!!erroresResp()['fundamento']"></textarea>
                  @if (erroresResp()['fundamento']) { <small class="error-campo">{{ erroresResp()['fundamento'] }}</small> }</label>
              }
              <label class="campo"><span>Oficio de respuesta en SGDI</span><app-selector name="oficio" [fuente]="docsPorCodigo" placeholder="Busque el oficio por código o título" [ngModel]="rOficio()" (ngModelChange)="rOficio.set($event)" />
                @if (erroresResp()['documentoRespuesta']) { <small class="error-campo">{{ erroresResp()['documentoRespuesta'] }}</small> }</label>
              @if (sinDocumentos(s)) {
                <div class="aviso-banda aviso pequeno" role="status"><app-icono nombre="triangle-alert" /><div><b>No hay documentos para entregar.</b> El solicitante solo verá el texto de la respuesta. Si debe recibir archivos, agréguelos arriba en «Documentos que se entregan» antes de responder.</div></div>
              }
              @if (erroresResp()['general']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ erroresResp()['general'] }}</div></div> }
              <button class="btn" type="submit" [disabled]="rTexto().trim().length < 10"><app-icono nombre="circle-check" [tam]="16" />Registrar respuesta</button>
            </form>
          </div>
        }
      </div>
    } @else if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
  `,
})
export class Solicitud implements OnInit {
  protected readonly docsPorCodigo = inject(FuentesService).documentos({ valor: 'codigo' });
  /** Documentos que aún no se entregan en esta solicitud. */
  protected readonly docsEntregables = inject(FuentesService).documentos({ valor: 'codigo', excluir: () => this.s()?.documentos.map((d) => d.codigo) ?? [] });
  protected readonly enviandoAdj = signal(false);
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly sesion = inject(SesionService);
  readonly id = input.required<string>();
  protected readonly gestiona = this.sesion.tiene('solicitudes.gestionar');
  private readonly etq = inject(EtiquetasService).usar('resultado_solicitud');
  protected readonly resultados = computed(() => this.etq.codigos<Resultado>('resultado_solicitud', ['Concedida', 'Parcial', 'Denegada', 'Inadmisible']));

  protected readonly s = signal<SolicitudDetalle | null>(null);
  protected readonly error = signal('');
  protected readonly abierta = computed(() => this.s()?.estado === 'Recibida' || this.s()?.estado === 'EnTramite');
  protected readonly adjunto = signal<string[]>([]);
  protected readonly errorAdjunto = signal('');
  protected readonly complemento = signal<string[]>([]);
  protected readonly notaComplemento = signal('');
  protected readonly enviandoComp = signal(false);
  protected readonly errorComplemento = signal('');
  protected readonly buscar = signal('');
  protected readonly sujetos = signal<Sujeto[]>([]);
  protected readonly destino = signal<Sujeto | null>(null);
  protected readonly unidades = signal<Unidad[]>([]);
  protected readonly pDias = signal(5);
  protected readonly prevTexto = signal('');
  protected readonly subTexto = signal('');
  protected readonly pMotivo = signal('');
  protected readonly rResultado = signal<Resultado>('Concedida');
  protected readonly rTexto = signal('');
  protected readonly rFundamento = signal('');
  protected readonly rOficio = signal('');
  protected readonly erroresResp = signal<Record<string, string>>({});
  private temporizador: ReturnType<typeof setTimeout> | undefined;

  protected estadoNombre = (e: EstadoSolicitud) => NOMBRE_ESTADO[e];
  protected resultadoNombre = (r: Resultado) => this.etq.nombre('resultado_solicitud', r, NOMBRE_RESULTADO[r]);
  protected plazo = textoPlazo;

  ngOnInit(): void {
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      this.s.set(await firstValueFrom(this.http.get<SolicitudDetalle>(`/api/solicitudes/${this.id()}`)));
    } catch (e) {
      this.error.set(mensajeError(e, 'No se pudo abrir la solicitud.'));
    }
  }

  private async accion(llamada: Promise<unknown>, ok: string): Promise<boolean> {
    try {
      await llamada;
      this.avisos.ok(ok);
      await this.cargar();
      return true;
    } catch (e) {
      this.avisos.error(Object.values(erroresCampo(e))[0] ?? mensajeError(e));
      return false;
    }
  }

  protected buscarSujetos(t: string): void {
    this.buscar.set(t);
    clearTimeout(this.temporizador);
    this.temporizador = setTimeout(async () => {
      try {
        const l = await firstValueFrom(this.http.get<Sujeto[]>('/api/accesos/sujetos', { params: { texto: t } }));
        this.sujetos.set(l.filter((x) => x.tipo !== 'Rol'));
      } catch { this.sujetos.set([]); }
    }, 250);
  }

  protected async asignar(s: SolicitudDetalle): Promise<void> {
    const d = this.destino();
    if (!d) return;
    const cuerpo = d.tipo === 'Unidad' ? { unidadId: d.id, usuarioId: null } : { unidadId: null, usuarioId: d.id };
    if (await this.accion(firstValueFrom(this.http.post(`/api/solicitudes/${s.id}/asignar`, cuerpo)), `Solicitud asignada a ${d.nombre}.`)) {
      this.destino.set(null); this.sujetos.set([]); this.buscar.set('');
    }
  }

  protected async prevenir(s: SolicitudDetalle): Promise<void> {
    if (!await preguntar('¿Enviar la prevención? El plazo se detiene hasta que la persona subsane, y solo se puede prevenir una vez.')) return;
    if (await this.accion(firstValueFrom(this.http.post(`/api/solicitudes/${s.id}/prevenir`, { texto: this.prevTexto().trim() })), 'Prevención enviada a la persona.')) this.prevTexto.set('');
  }

  protected async subsanar(s: SolicitudDetalle): Promise<void> {
    if (await this.accion(firstValueFrom(this.http.post(`/api/solicitudes/${s.id}/subsanar`, { texto: this.subTexto().trim() })), 'Subsanación registrada: el plazo corre de nuevo.')) this.subTexto.set('');
  }

  protected async prorrogar(s: SolicitudDetalle): Promise<void> {
    if (!await preguntar(`¿Prorrogar ${this.pDias()} día(s) hábil(es)? Solo se admite una prórroga.`)) return;
    await this.accion(firstValueFrom(this.http.post(`/api/solicitudes/${s.id}/prorroga`, { dias: this.pDias(), motivo: this.pMotivo().trim() })), 'Prórroga registrada.');
  }

  protected async adjuntar(s: SolicitudDetalle): Promise<void> {
    this.errorAdjunto.set('');
    this.enviandoAdj.set(true);
    const pendientes = [...this.adjunto()];
    const fallos: string[] = [];
    for (const codigo of pendientes) {
      try {
        await firstValueFrom(this.http.post(`/api/solicitudes/${s.id}/documentos`, { codigo }));
      } catch (e) {
        fallos.push(`${codigo}: ${Object.values(erroresCampo(e))[0] ?? mensajeError(e)}`);
      }
    }
    this.adjunto.set(pendientes.filter((c) => fallos.some((f) => f.startsWith(c + ':'))));
    if (fallos.length) this.errorAdjunto.set(fallos.join(' · '));
    this.enviandoAdj.set(false);
    await this.cargar();
  }

  /** Concedida o parcial sin documentos: casi siempre es un olvido. */
  protected sinDocumentos(s: SolicitudDetalle): boolean {
    return (this.rResultado() === 'Concedida' || this.rResultado() === 'Parcial') && s.documentos.length === 0;
  }

  protected async complementar(s: SolicitudDetalle): Promise<void> {
    this.errorComplemento.set('');
    this.enviandoComp.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ agregados: string[]; errores: Record<string, string[]> }>(`/api/solicitudes/${s.id}/complementar`,
        { codigos: this.complemento(), nota: this.notaComplemento().trim() || null }));
      const fallos = Object.entries(r.errores ?? {}).map(([c, e]) => `${c}: ${e[0]}`);
      this.complemento.set(Object.keys(r.errores ?? {}));
      if (!fallos.length) this.notaComplemento.set('');
      if (fallos.length) this.errorComplemento.set(fallos.join(' · '));
      this.avisos.ok(`${r.agregados.length === 1 ? 'Se agregó 1 documento' : 'Se agregaron ' + r.agregados.length + ' documentos'} y se avisó al solicitante.`);
      await this.cargar();
    } catch (e) {
      const c = erroresCampo(e);
      this.errorComplemento.set(Object.keys(c).length ? Object.entries(c).map(([k, v]) => k === 'codigos' ? v : `${k}: ${v}`).join(' · ') : mensajeError(e));
    } finally {
      this.enviandoComp.set(false);
    }
  }

  protected async quitarDoc(s: SolicitudDetalle, d: DocumentoEntregado): Promise<void> {
    await this.accion(firstValueFrom(this.http.delete(`/api/solicitudes/${s.id}/documentos/${d.documentoId}`)), `${d.codigo} ya no se entrega.`);
  }

  protected async responder(s: SolicitudDetalle): Promise<void> {
    if (!await preguntar(this.sinDocumentos(s)
      ? '¿Registrar la respuesta sin documentos? El solicitante solo verá el texto de la respuesta y la solicitud queda cerrada.'
      : '¿Registrar la respuesta? La solicitud queda cerrada.', { aceptar: 'Registrar' })) return;
    this.erroresResp.set({});
    try {
      await firstValueFrom(this.http.post(`/api/solicitudes/${s.id}/responder`, {
        resultado: this.rResultado(), respuesta: this.rTexto().trim(), fundamento: this.rResultado() === 'Concedida' ? null : this.rFundamento().trim() || null,
        documentoRespuesta: this.rOficio().trim() || null,
      }));
      this.avisos.ok('Respuesta registrada.');
      await this.cargar();
    } catch (e) {
      const c = erroresCampo(e);
      this.erroresResp.set(Object.keys(c).length ? c : { general: mensajeError(e) });
    }
  }

  protected kb(b: number): number { return Math.max(1, Math.round(b / 1024)); }

  protected async bajarAdjunto(s: SolicitudDetalle, id: string, nombre: string): Promise<void> {
    try {
      const blob = await firstValueFrom(this.http.get(`/api/solicitudes/${s.id}/adjuntos/${id}`, { responseType: 'blob' }));
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a'); a.href = url; a.download = nombre; a.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected readonly claveNueva = signal<{ clave: string; enviada: boolean } | null>(null);
  protected readonly generandoClave = signal(false);

  /** Clave para que la persona consulte la solicitud en el portal sin cuenta. Renovarla invalida la anterior. */
  protected async generarClave(s: SolicitudDetalle, comprobante = false): Promise<void> {
    if (s.conClave && !await preguntar('¿Generar una clave nueva? La actual dejará de servir.')) return;
    this.generandoClave.set(true);
    try {
      if (comprobante) {
        const pdf = await firstValueFrom(this.http.post(`/api/solicitudes/${s.id}/clave-consulta?formato=pdf`, {}, { responseType: 'blob' }));
        abrirPdf(pdf, `comprobante-${s.codigo}.pdf`);
        this.s.update((x) => (x ? { ...x, conClave: true } : x));
        return;
      }
      const r = await firstValueFrom(this.http.post<{ clave: string; enviada: boolean }>(`/api/solicitudes/${s.id}/clave-consulta`, {}));
      this.claveNueva.set(r);
      this.s.update((x) => (x ? { ...x, conClave: true } : x));
    } catch (e) { this.avisos.error(mensajeError(e)); } finally { this.generandoClave.set(false); }
  }

  protected async desistir(s: SolicitudDetalle): Promise<void> {
    const motivo = prompt('Motivo o forma del desistimiento (mínimo 5 caracteres):');
    if (motivo === null) return;
    await this.accion(firstValueFrom(this.http.post(`/api/solicitudes/${s.id}/desistir`, { motivo })), 'Desistimiento registrado.');
  }
}
