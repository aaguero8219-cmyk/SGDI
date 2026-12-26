import { HttpClient, HttpParams } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { CatalogosService, tamanoLegible } from '@core/documentos';
import { ElementoCatalogo } from '@core/modelos';
import { FuentesService } from '@core/fuentes';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { pedirTexto } from '@shared/pregunta';
import { Selector } from '@shared/selector';

interface AccesoMunicipal {
  id: string; codigo: string; persona: string; correo: string; identificacion: string | null; municipalidad: string; cargo: string;
  expedienteId: string; expediente: string; tituloExpediente: string; unidad: string | null; motivo: string; estado: string; venceEl: string | null;
  incluyeConfidenciales: boolean; observacion: string | null; resueltaPor: string | null; resueltaEn: string | null; creadoEn: string; puedeResolver: boolean;
  permiteSubir: boolean; habilitadaPorGestor: boolean; exigeFirma: boolean;
}
interface Aporte {
  id: string; titulo: string; descripcion: string | null; nombreArchivo: string; tamano: number; estado: string; persona: string; cargo: string; municipalidad: string;
  acceso: string; expedienteId: string; expediente: string; tituloExpediente: string; documentoId: string | null; documento: string | null; observacion: string | null;
  revisadoPor: string | null; revisadoEn: string | null; creadoEn: string; puedeIncorporar: boolean; firmaEstado: string; firmaDetalle: string | null;
}
interface Municipalidad { codigo: string; nombre: string; provincia: string | null; }
interface CuentaPortal { nombreCompleto: string; identificacion: string | null; verificada: boolean; }

const CLASE: Record<string, string> = { Pendiente: 'aviso', Aprobada: 'ok', Incorporado: 'ok', Rechazada: 'error', Rechazado: 'error', Revocada: 'error', Vencida: 'neutra' };

/** Fecha local (yyyy-MM-dd) a N días de hoy. */
function enDias(n: number): string {
  const d = new Date(); d.setDate(d.getDate() + n);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

/**
 * Accesos de gobiernos locales a expedientes desde el portal. Pestaña «Accesos»: lo que piden (lo resuelve la jefatura dueña o
 * quien gestiona el expediente) y las personas que el gestor habilita directamente. Pestaña «Documentos subidos»: lo que suben
 * las personas con carga; queda en borrador hasta que el responsable lo revisa, completa los datos y lo incorpora al expediente.
 */
@Component({
  selector: 'app-accesos-municipales',
  imports: [FormsModule, RouterLink, Icono, FechaPipe, Vacio, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .acc { display: grid; gap: .35rem; }
    .acc .motivo { white-space: pre-line; margin: .2rem 0; }
    .rejilla2 { display: grid; grid-template-columns: repeat(auto-fit, minmax(200px, 1fr)); gap: .8rem; }
    .cuenta-ok { color: #047857; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Transparencia</div><h1>Accesos de municipalidades</h1>
        <p>Personas de gobiernos locales que consultan expedientes desde el portal, y los documentos que les suben. Cada consulta y cada revisión quedan en la bitácora.</p></div>
      <button class="btn" type="button" (click)="abrirHabilitar()"><app-icono nombre="user-plus" [tam]="16" />Habilitar persona</button>
    </div>
    @if (expedienteFiltro()) {
      <div class="aviso-banda pequeno"><app-icono nombre="filter" /><div>Mostrando solo el expediente seleccionado. <a href="/accesos-municipales">Ver todos</a></div></div>
    }
    <section class="tarjeta">
      <div class="tarjeta-cab" style="flex-wrap:wrap;gap:.6rem">
        <div class="pestanas" role="group" aria-label="Vista">
          <button type="button" [attr.aria-pressed]="vista() === 'accesos'" (click)="vista.set('accesos')">Accesos</button>
          <button type="button" [attr.aria-pressed]="vista() === 'aportes'" (click)="vista.set('aportes')">Documentos subidos</button>
        </div>
        <div class="pestanas" role="group" aria-label="Filtrar">
          <button type="button" [attr.aria-pressed]="estado() === 'pendientes'" (click)="estado.set('pendientes')">Por resolver</button>
          <button type="button" [attr.aria-pressed]="estado() === 'todas'" (click)="estado.set('todas')">Todos</button>
        </div>
      </div>
      @if (vista() === 'accesos') {
        <ul class="lista" [class.cargando]="cargando()" [attr.aria-busy]="cargando()">
          @for (a of lista(); track a.id) {
            <li>
              <span class="ico-c"><app-icono nombre="landmark" /></span>
              <span class="txt acc">
                <b>{{ a.municipalidad }} · {{ a.persona }} <span [class]="'pastilla ' + clase(a.estado)">{{ a.estado === 'Pendiente' ? 'Por resolver' : a.estado }}</span>
                  @if (a.permiteSubir) { <span class="pastilla neutra">Puede subir documentos</span> }
                  @if (a.exigeFirma) { <span class="pastilla neutra">Solo con firma digital</span> }</b>
                <small><span class="mono">{{ a.codigo }}</span> · {{ a.cargo }} · {{ a.correo }}@if (a.identificacion) { · ced. {{ a.identificacion }} } · {{ a.habilitadaPorGestor ? 'habilitada' : 'pedida' }} {{ a.creadoEn | fecha }}</small>
                <small>Expediente <a class="mono" [routerLink]="['/expedientes', a.expedienteId]">{{ a.expediente }}</a> «{{ a.tituloExpediente }}»@if (a.unidad) { · {{ a.unidad }} }</small>
                @if (!a.habilitadaPorGestor) { <small class="motivo"><b>Motivo:</b> {{ a.motivo }}</small> }
                @if (a.estado !== 'Pendiente') {
                  <small>@if (a.venceEl) { Hasta el {{ a.venceEl | fecha: false }}{{ a.incluyeConfidenciales ? ' · con confidenciales' : '' }} · }
                    {{ a.resueltaPor ? a.resueltaPor + ', ' : '' }}{{ a.resueltaEn | fecha }}@if (a.observacion) { · {{ a.observacion }} }</small>
                }
              </span>
              @if (a.puedeResolver) {
                <span class="fila-btn" style="align-self:center">
                  @if (a.estado === 'Pendiente') {
                    <button class="btn chico" type="button" (click)="abrirAprobar(a)"><app-icono nombre="check" [tam]="14" />Aprobar</button>
                    <button class="btn fantasma chico" type="button" (click)="rechazar(a)">Rechazar</button>
                  } @else if (a.estado === 'Aprobada') {
                    <button class="btn fantasma chico" type="button" (click)="revocar(a)">Revocar</button>
                  }
                </span>
              }
            </li>
          } @empty {
            <li>@if (!cargando()) { <app-vacio icono="landmark" [titulo]="estado() === 'pendientes' ? 'Nada por resolver' : 'Sin accesos'" texto="Las solicitudes llegan desde el portal, en «Gobiernos locales». También puede habilitar a una persona con «Habilitar persona»." /> }</li>
          }
        </ul>
      } @else {
        <ul class="lista" [class.cargando]="cargando()" [attr.aria-busy]="cargando()">
          @for (x of aportes(); track x.id) {
            <li>
              <span class="ico-c"><app-icono nombre="file-text" /></span>
              <span class="txt acc">
                <b>{{ x.titulo }} <span [class]="'pastilla ' + clase(x.estado)">{{ x.estado === 'Pendiente' ? 'Por revisar' : x.estado }}</span>
                  <span [class]="'pastilla ' + (x.firmaEstado === 'valida' ? 'ok' : 'neutra')" [attr.title]="x.firmaDetalle">{{ x.firmaEstado === 'valida' ? 'Firma digital válida' : 'Sin firma digital' }}</span></b>
                <small>{{ x.persona }} ({{ x.cargo }}, {{ x.municipalidad }}) · {{ x.nombreArchivo }} · {{ tam(x.tamano) }} · subido {{ x.creadoEn | fecha }}</small>
                <small>Expediente <a class="mono" [routerLink]="['/expedientes', x.expedienteId]">{{ x.expediente }}</a> «{{ x.tituloExpediente }}»</small>
                @if (x.descripcion) { <small class="motivo">{{ x.descripcion }}</small> }
                @if (x.estado === 'Incorporado' && x.documentoId) { <small>Incorporado como <a class="mono" [routerLink]="['/documentos', x.documentoId]">{{ x.documento }}</a> · {{ x.revisadoPor }}</small> }
                @if (x.estado === 'Rechazado') { <small>No se incorporó: {{ x.observacion }} · {{ x.revisadoPor }}</small> }
              </span>
              <span class="fila-btn" style="align-self:center">
                <button class="btn sec chico" type="button" (click)="verArchivo(x)"><app-icono nombre="eye" [tam]="14" />Ver</button>
                @if (x.puedeIncorporar) {
                  <button class="btn chico" type="button" (click)="abrirIncorporar(x)"><app-icono nombre="folder-input" [tam]="14" />Revisar e incorporar</button>
                  <button class="btn fantasma chico" type="button" (click)="rechazarAporte(x)">No incorporar</button>
                }
              </span>
            </li>
          } @empty {
            <li>@if (!cargando()) { <app-vacio icono="file-text" [titulo]="estado() === 'pendientes' ? 'Nada por revisar' : 'Sin documentos subidos'" texto="Aparecen aquí los documentos que suben desde el portal las personas habilitadas con carga." /> }</li>
          }
        </ul>
      }
    </section>

    <dialog #dlg aria-labelledby="tit-acc">
      @if (sel(); as a) {
        <form (ngSubmit)="aprobar()" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-acc">Aprobar el acceso a {{ a.expediente }}</h2>
            <p>{{ a.persona }} ({{ a.cargo }}, {{ a.municipalidad }}) podrá consultar en el portal los documentos públicos y de uso interno del expediente.</p></div>
            <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            <label class="campo"><span>Puede consultarlo hasta <em>*</em></span>
              <input name="vence" type="date" [min]="hoy" [max]="maximo" [ngModel]="vence()" (ngModelChange)="vence.set($event)" />
              <small class="ayuda">Máximo un año. Después de esa fecha deja de verlo sin que usted haga nada.</small>
              @if (errores()['venceEl']) { <small class="error-campo">{{ errores()['venceEl'] }}</small> }</label>
            <label class="casilla"><input type="checkbox" name="conf" [ngModel]="confidenciales()" (ngModelChange)="confidenciales.set($event)" />Incluir también los documentos confidenciales</label>
            <label class="casilla"><input type="checkbox" name="subir" [ngModel]="permiteSubir()" (ngModelChange)="permiteSubir.set($event)" />Permitirle subir documentos (entran como borrador hasta que se revisan)</label>
            @if (permiteSubir()) { <label class="casilla"><input type="checkbox" name="firma" [ngModel]="exigeFirma()" (ngModelChange)="exigeFirma.set($event)" />Exigir firma digital (los documentos sin firma se rechazan en vez de anotarse)</label> }
            <label class="campo"><span>Observación para la persona (opcional)</span>
              <input name="obs" maxlength="1000" placeholder="Ej.: Solo para el trámite de la licencia de construcción" [ngModel]="observacion()" (ngModelChange)="observacion.set($event)" /></label>
            @if (error()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
            <button class="btn" type="submit" [disabled]="enviando() || !vence()">Aprobar acceso</button></div>
        </form>
      }
    </dialog>

    <dialog #dlgHab aria-labelledby="tit-hab">
      <form (ngSubmit)="habilitar()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-hab">Habilitar a una persona de una municipalidad</h2>
          <p>La persona debe tener cuenta en el portal. Solo quien gestiona el expediente (nivel Administrar) puede habilitarla.</p></div>
          <button class="cerrar" type="button" (click)="dlgHab.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          <label class="campo"><span>Expediente <em>*</em></span>
            <app-selector name="hexp" [fuente]="expedientes" placeholder="Busque el expediente por código o título" [ngModel]="hExpediente()" (ngModelChange)="hExpediente.set($event)" />
            @if (errores()['expedienteId']) { <small class="error-campo">{{ errores()['expedienteId'] }}</small> }</label>
          <label class="campo"><span>Correo de la persona en el portal <em>*</em></span>
            <span class="fila-btn"><input name="hcorreo" type="email" maxlength="200" autocomplete="off" style="flex:1" [ngModel]="hCorreo()" (ngModelChange)="hCorreo.set($event); cuenta.set(null)" (blur)="buscarCuenta()" />
              <button class="btn sec" type="button" (click)="buscarCuenta()">Buscar</button></span>
            @if (cuenta(); as c) { <small [class.cuenta-ok]="c.verificada" [class.error-campo]="!c.verificada">{{ c.nombreCompleto }}@if (c.identificacion) { · ced. {{ c.identificacion }} }{{ c.verificada ? ' · correo confirmado' : ' · aún no confirma su correo' }}</small> }
            @if (errores()['correo']) { <small class="error-campo">{{ errores()['correo'] }}</small> }</label>
          <div class="rejilla2">
            <label class="campo"><span>Municipalidad <em>*</em></span>
              <select name="hmuni" [ngModel]="hMuni()" (ngModelChange)="hMuni.set($event)">
                <option value="">Elija de la lista</option>
                @for (m of municipalidades(); track m.codigo) { <option [value]="m.codigo">{{ m.nombre }}</option> }
              </select>
              @if (errores()['municipalidad']) { <small class="error-campo">{{ errores()['municipalidad'] }}</small> }</label>
            <label class="campo"><span>Cargo <em>*</em></span><input name="hcargo" maxlength="150" [ngModel]="hCargo()" (ngModelChange)="hCargo.set($event)" />
              @if (errores()['cargo']) { <small class="error-campo">{{ errores()['cargo'] }}</small> }</label>
            <label class="campo"><span>Hasta <em>*</em></span><input name="hvence" type="date" [min]="hoy" [max]="maximo" [ngModel]="vence()" (ngModelChange)="vence.set($event)" />
              @if (errores()['venceEl']) { <small class="error-campo">{{ errores()['venceEl'] }}</small> }</label>
          </div>
          <label class="casilla"><input type="checkbox" name="hsubir" [ngModel]="permiteSubir()" (ngModelChange)="permiteSubir.set($event)" />Puede subir documentos (entran como borrador hasta que el responsable los revisa e incorpora)</label>
          @if (permiteSubir()) { <label class="casilla"><input type="checkbox" name="hfirma" [ngModel]="exigeFirma()" (ngModelChange)="exigeFirma.set($event)" />Exigir firma digital (los documentos sin firma se rechazan en vez de anotarse)</label> }
          <label class="casilla"><input type="checkbox" name="hconf" [ngModel]="confidenciales()" (ngModelChange)="confidenciales.set($event)" />Incluir también los documentos confidenciales</label>
          <label class="campo"><span>Observación para la persona (opcional)</span><input name="hobs" maxlength="1000" [ngModel]="observacion()" (ngModelChange)="observacion.set($event)" /></label>
          @if (error()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlgHab.close()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="enviando() || !listoHabilitar()">Habilitar</button></div>
      </form>
    </dialog>

    <dialog #dlgInc aria-labelledby="tit-inc">
      @if (aporteSel(); as x) {
        <form (ngSubmit)="incorporar()" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-inc">Incorporar al expediente {{ x.expediente }}</h2>
            <p>Complete los datos: se registra como documento del expediente, con su folio, y la persona recibe el aviso. Remitente: {{ x.persona }} ({{ x.municipalidad }}).</p></div>
            <button class="cerrar" type="button" (click)="dlgInc.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            <button class="btn sec chico" type="button" (click)="verArchivo(x)" style="justify-self:start"><app-icono nombre="eye" [tam]="14" />Ver el archivo ({{ x.nombreArchivo }})</button>
            <div [class]="'aviso-banda pequeno ' + (x.firmaEstado === 'valida' ? 'ok' : 'aviso')"><app-icono [nombre]="x.firmaEstado === 'valida' ? 'circle-check' : 'info'" />
              <div>{{ x.firmaEstado === 'valida' ? x.firmaDetalle : 'Sin firma digital: se recibió y queda anotado. Valore si requiere el documento firmado antes de incorporarlo.' }}</div></div>
            <label class="campo"><span>Título <em>*</em></span><input name="ititulo" maxlength="300" [ngModel]="iTitulo()" (ngModelChange)="iTitulo.set($event)" />
              @if (errores()['titulo']) { <small class="error-campo">{{ errores()['titulo'] }}</small> }</label>
            <div class="rejilla2">
              <label class="campo"><span>Tipo documental <em>*</em></span>
                <select name="itipo" [ngModel]="iTipo()" (ngModelChange)="iTipo.set($event)">
                  <option value="">Elija</option>
                  @for (t of tipos(); track t.codigo) { <option [value]="t.codigo">{{ t.nombre }}</option> }
                </select>
                @if (errores()['tipoDocumental']) { <small class="error-campo">{{ errores()['tipoDocumental'] }}</small> }</label>
              <label class="campo"><span>Nivel de acceso <em>*</em></span>
                <select name="inivel" [ngModel]="iNivel()" (ngModelChange)="iNivel.set($event)">
                  @for (n of niveles(); track n.codigo) { <option [value]="n.codigo">{{ n.nombre }}</option> }
                </select>
                @if (errores()['nivelAcceso']) { <small class="error-campo">{{ errores()['nivelAcceso'] }}</small> }</label>
              <label class="campo"><span>Fecha del documento</span><input name="ifecha" type="date" [max]="hoy" [ngModel]="iFecha()" (ngModelChange)="iFecha.set($event)" /></label>
            </div>
            <label class="campo"><span>Asunto</span><textarea name="iasunto" rows="2" maxlength="2000" [ngModel]="iAsunto()" (ngModelChange)="iAsunto.set($event)"></textarea></label>
            <label class="campo"><span>Palabras clave</span><input name="ipc" maxlength="500" [ngModel]="iClaves()" (ngModelChange)="iClaves.set($event)" /></label>
            @if (error()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlgInc.close()">Cancelar</button>
            <button class="btn" type="submit" [disabled]="enviando() || !iTitulo().trim() || !iTipo()">Aprobar e incorporar</button></div>
        </form>
      }
    </dialog>
  `,
})
export class AccesosMunicipales {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly catalogos = inject(CatalogosService);
  private readonly ruta = inject(ActivatedRoute);
  protected readonly expedientes = inject(FuentesService).expedientes({ estado: 'Abierto' });
  protected readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');
  protected readonly dlgHab = viewChild<ElementRef<HTMLDialogElement>>('dlgHab');
  protected readonly dlgInc = viewChild<ElementRef<HTMLDialogElement>>('dlgInc');
  private readonly q = this.ruta.snapshot.queryParamMap;
  protected readonly vista = signal<'accesos' | 'aportes'>(this.q.get('vista') === 'aportes' ? 'aportes' : 'accesos');
  protected readonly estado = signal<'pendientes' | 'todas'>(this.q.get('expediente') ? 'todas' : 'pendientes');
  protected readonly expedienteFiltro = signal<string | null>(this.q.get('expediente'));
  protected readonly lista = signal<AccesoMunicipal[]>([]);
  protected readonly aportes = signal<Aporte[]>([]);
  protected readonly cargando = signal(false);
  protected readonly sel = signal<AccesoMunicipal | null>(null);
  protected readonly vence = signal(enDias(30));
  protected readonly confidenciales = signal(false);
  protected readonly permiteSubir = signal(false);
  protected readonly exigeFirma = signal(false);
  protected readonly observacion = signal('');
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly hoy = enDias(0);
  protected readonly maximo = enDias(366);
  protected readonly municipalidades = signal<Municipalidad[]>([]);
  protected readonly hExpediente = signal<string | null>(null);
  protected readonly hCorreo = signal('');
  protected readonly hMuni = signal('');
  protected readonly hCargo = signal('');
  protected readonly cuenta = signal<CuentaPortal | null>(null);
  protected readonly listoHabilitar = computed(() => !!this.hExpediente() && this.hCorreo().includes('@') && !!this.hMuni() && this.hCargo().trim().length >= 3 && !!this.vence());
  protected readonly aporteSel = signal<Aporte | null>(null);
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly niveles = signal<ElementoCatalogo[]>([]);
  protected readonly iTitulo = signal('');
  protected readonly iTipo = signal('');
  protected readonly iNivel = signal('INT');
  protected readonly iFecha = signal('');
  protected readonly iAsunto = signal('');
  protected readonly iClaves = signal('');
  protected clase = (e: string) => CLASE[e] ?? 'neutra';
  protected tam = tamanoLegible;

  constructor() {
    effect(() => void this.cargar(this.vista(), this.estado()));
    if (this.q.get('habilitar')) setTimeout(() => void this.abrirHabilitar(this.q.get('expediente')));
  }

  private async cargar(vista = this.vista(), estado = this.estado()): Promise<void> {
    this.cargando.set(true);
    let params = new HttpParams().set('estado', estado);
    const exp = this.expedienteFiltro();
    if (exp) params = params.set('expedienteId', exp);
    try {
      if (vista === 'accesos') this.lista.set(await firstValueFrom(this.http.get<AccesoMunicipal[]>('/api/accesos-municipales', { params })));
      else this.aportes.set(await firstValueFrom(this.http.get<Aporte[]>('/api/accesos-municipales/aportes', { params })));
    } catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.cargando.set(false); }
  }

  private limpiar(): void {
    this.vence.set(enDias(30)); this.confidenciales.set(false); this.permiteSubir.set(false); this.exigeFirma.set(false); this.observacion.set(''); this.error.set(''); this.errores.set({});
  }

  protected abrirAprobar(a: AccesoMunicipal): void {
    this.sel.set(a); this.limpiar();
    this.dlg()?.nativeElement.showModal();
  }

  protected async aprobar(): Promise<void> {
    const a = this.sel();
    if (!a) return;
    this.enviando.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/accesos-municipales/${a.id}/aprobar`,
        { venceEl: this.vence(), incluyeConfidenciales: this.confidenciales(), permiteSubir: this.permiteSubir(), exigeFirma: this.permiteSubir() && this.exigeFirma(), observacion: this.observacion().trim() || null }));
      this.dlg()?.nativeElement.close();
      this.avisos.ok(`Acceso aprobado. ${a.persona} recibe el aviso por correo.`);
      await this.cargar();
    } catch (e) {
      this.errores.set(erroresCampo(e));
      this.error.set(mensajeError(e));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async abrirHabilitar(expediente: string | null = this.expedienteFiltro()): Promise<void> {
    this.limpiar();
    this.hExpediente.set(expediente); this.hCorreo.set(''); this.hMuni.set(''); this.hCargo.set(''); this.cuenta.set(null);
    this.dlgHab()?.nativeElement.showModal();
    if (!this.municipalidades().length) {
      try { this.municipalidades.set(await firstValueFrom(this.http.get<Municipalidad[]>('/api/ciudadano/municipalidades'))); }
      catch (e) { this.error.set(mensajeError(e)); }
    }
  }

  protected async buscarCuenta(): Promise<void> {
    const correo = this.hCorreo().trim();
    if (!correo.includes('@')) return;
    this.errores.update((x) => ({ ...x, correo: '' }));
    try { this.cuenta.set(await firstValueFrom(this.http.get<CuentaPortal>('/api/accesos-municipales/cuenta', { params: { correo } }))); }
    catch (e) { this.cuenta.set(null); this.errores.update((x) => ({ ...x, correo: mensajeError(e) })); }
  }

  protected async habilitar(): Promise<void> {
    this.enviando.set(true); this.error.set(''); this.errores.set({});
    try {
      await firstValueFrom(this.http.post('/api/accesos-municipales/habilitar', {
        expedienteId: this.hExpediente(), correo: this.hCorreo().trim(), municipalidad: this.hMuni(), cargo: this.hCargo().trim(), venceEl: this.vence(),
        incluyeConfidenciales: this.confidenciales(), permiteSubir: this.permiteSubir(), exigeFirma: this.permiteSubir() && this.exigeFirma(), observacion: this.observacion().trim() || null,
      }));
      this.dlgHab()?.nativeElement.close();
      this.avisos.ok('Persona habilitada. Recibe el aviso por correo con el enlace al portal.');
      this.vista.set('accesos'); this.estado.set('todas');
      await this.cargar();
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(c);
      if (!Object.keys(c).length) this.error.set(mensajeError(e));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async rechazar(a: AccesoMunicipal): Promise<void> {
    const motivo = await pedirTexto(`${a.persona} (${a.municipalidad}) recibe el motivo por correo.`, { etiqueta: 'Motivo del rechazo', minimo: 5, maximo: 1000 },
      { titulo: `¿Rechazar el acceso a ${a.expediente}?`, aceptar: 'Rechazar', peligro: true });
    if (motivo) await this.resolver(`/api/accesos-municipales/${a.id}/rechazar`, motivo, 'Solicitud rechazada.');
  }

  protected async revocar(a: AccesoMunicipal): Promise<void> {
    const motivo = await pedirTexto(`${a.persona} deja de verlo de inmediato y recibe el motivo por correo.`, { etiqueta: 'Motivo', minimo: 5, maximo: 1000 },
      { titulo: `¿Revocar el acceso a ${a.expediente}?`, aceptar: 'Revocar', peligro: true });
    if (motivo) await this.resolver(`/api/accesos-municipales/${a.id}/revocar`, motivo, 'Acceso revocado.');
  }

  protected async rechazarAporte(x: Aporte): Promise<void> {
    const motivo = await pedirTexto(`${x.persona} recibe el motivo por correo; el documento no entra al expediente.`, { etiqueta: 'Motivo', minimo: 5, maximo: 1000 },
      { titulo: `¿No incorporar «${x.titulo}»?`, aceptar: 'No incorporar', peligro: true });
    if (motivo) await this.resolver(`/api/accesos-municipales/aportes/${x.id}/rechazar`, motivo, 'Documento no incorporado.');
  }

  private async resolver(url: string, motivo: string, ok: string): Promise<void> {
    try {
      await firstValueFrom(this.http.post(url, { motivo }));
      this.avisos.ok(ok);
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async verArchivo(x: Aporte): Promise<void> {
    const ventana = window.open('', '_blank');
    try {
      const blob = await firstValueFrom(this.http.get(`/api/accesos-municipales/aportes/${x.id}/archivo`, { responseType: 'blob' }));
      const url = URL.createObjectURL(blob);
      if (ventana) ventana.location.href = url; else window.open(url, '_blank');
      setTimeout(() => URL.revokeObjectURL(url), 60_000);
    } catch (e) {
      ventana?.close();
      this.avisos.error(mensajeError(e));
    }
  }

  protected async abrirIncorporar(x: Aporte): Promise<void> {
    this.aporteSel.set(x); this.error.set(''); this.errores.set({});
    this.iTitulo.set(x.titulo); this.iTipo.set(''); this.iNivel.set('INT'); this.iFecha.set(''); this.iAsunto.set(x.descripcion ?? ''); this.iClaves.set(x.municipalidad);
    this.dlgInc()?.nativeElement.showModal();
    if (!this.tipos().length) {
      const [t, n] = await Promise.all([this.catalogos.lista('tipo_documental'), this.catalogos.lista('nivel_acceso')]);
      this.tipos.set(t);
      // Lo que llega por el portal no se clasifica como restringido.
      this.niveles.set(n.filter((v) => v.codigo !== 'RES'));
    }
  }

  protected async incorporar(): Promise<void> {
    const x = this.aporteSel();
    if (!x) return;
    this.enviando.set(true); this.error.set(''); this.errores.set({});
    try {
      const r = await firstValueFrom(this.http.post<{ codigo: string; folio: number | null }>(`/api/accesos-municipales/aportes/${x.id}/incorporar`, {
        titulo: this.iTitulo().trim(), asunto: this.iAsunto().trim() || null, tipoDocumental: this.iTipo(), nivelAcceso: this.iNivel(),
        fechaDocumento: this.iFecha() || null, palabrasClave: this.iClaves().trim() || null,
      }));
      this.dlgInc()?.nativeElement.close();
      this.avisos.ok(`Incorporado como ${r.codigo}${r.folio ? `, folio ${r.folio}` : ''}.`);
      await this.cargar();
    } catch (e) {
      this.errores.set(erroresCampo(e));
      this.error.set(mensajeError(e));
    } finally {
      this.enviando.set(false);
    }
  }
}
