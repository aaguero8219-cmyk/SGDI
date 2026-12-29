import { HttpClient } from '@angular/common/http';
import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { CiudadanoService } from '@core/ciudadano';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { Icono } from '@shared/icono';
import { PortalMarco } from './marco';

interface Municipalidad { codigo: string; nombre: string; provincia: string | null; }
interface Acceso {
  codigo: string; municipalidad: string; cargo: string; expediente: string; tituloExpediente: string | null; estado: string;
  venceEl: string | null; vigente: boolean; observacion: string | null; creadoEn: string; resueltaEn: string | null; permiteSubir: boolean; exigeFirma: boolean;
}
interface AporteMio { id: string; titulo: string; nombreArchivo: string; estado: string; documento: string | null; observacion: string | null; creadoEn: string; firmaEstado: string; firmaDetalle: string | null; }
const NOMBRE_APORTE: Record<string, string> = { Pendiente: 'En revisión', Incorporado: 'Incorporado', Rechazado: 'No incorporado' };
const CLASE_APORTE: Record<string, string> = { Pendiente: 'curso', Incorporado: 'ok', Rechazado: 'mal' };
interface DocumentoAcceso { id: string; codigo: string; titulo: string; tipoDocumental: string | null; fecha: string | null; folio: number | null; nombreArchivo: string | null; tamano: number; }

interface ExpedienteOrg { id: string; codigo: string; titulo: string; descripcion: string | null; ente: string; unidad: string; estado: string; documentos: number; hasta: string; permiteDescarga: boolean; }
interface OrganizacionPermiso { ente: string; area: string; cargo: string; desde: string; hasta: string; permiteDescarga: boolean; todosLosExpedientes: boolean; }

const NOMBRE_ESTADO: Record<string, string> = { Pendiente: 'En revisión', Aprobada: 'Aprobada', Rechazada: 'Rechazada', Revocada: 'Revocada', Vencida: 'Vencida' };
const CLASE_ESTADO: Record<string, string> = { Pendiente: 'curso', Aprobada: 'ok', Rechazada: 'mal', Revocada: 'mal', Vencida: 'neutro' };

/**
 * Portal para gobiernos locales: una persona con cuenta elige su municipalidad, indica su cargo, el código del expediente y el
 * motivo. La jefatura dueña del expediente lo aprueba con fecha de vencimiento y, mientras esté vigente, la persona consulta
 * aquí los documentos del expediente (solo lectura, cada apertura queda registrada).
 */
@Component({
  selector: 'app-portal-expedientes',
  imports: [FormsModule, RouterLink, Icono, PortalMarco, DatePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .pila { display: grid; gap: .9rem; max-width: 720px; }
    .pt-docs { display: grid; gap: .4rem; }
    .pt-doc { display: flex; gap: .8rem; align-items: center; justify-content: space-between; padding: .7rem .9rem; border: 1px solid var(--pt-borde, #e2e7f0); border-radius: 10px; background: #fff; }
    .pt-doc small { display: block; color: #64748b; }
    .pt-aviso-ok { display: flex; gap: .6rem; align-items: flex-start; padding: .8rem 1rem; border-radius: 10px; background: #ecfdf5; color: #065f46; }
    .org { display: grid; gap: .6rem; margin-bottom: 1.6rem; }
    .org h2, .org-sub { margin: 0; font-size: 1.2rem; }
    .org-sub { margin-bottom: .8rem; }
    .org > p { margin: 0; }
    .org-permisos { list-style: none; margin: 0; padding: 0; display: grid; gap: .35rem; }
    .org-permisos li { display: flex; gap: .5rem; align-items: flex-start; }
    .pt-aviso-mal { display: flex; gap: .6rem; align-items: flex-start; padding: .8rem 1rem; border-radius: 10px; background: #fef2f2; color: #991b1b; }
  `,
  template: `
    <app-portal-marco>
      @switch (vista()) {
        @case ('lista') {
          <nav class="pt-migas" aria-label="Ruta"><a routerLink="/portal">Portal</a> › Acceso a expedientes</nav>
          <div class="pt-cab">
            <div><h1>Acceso a expedientes</h1><p>Para personas de municipalidades y concejos municipales de distrito: pida consultar un expediente de la institución.
              La jefatura a cargo lo revisa y, si lo aprueba, lo consulta aquí hasta la fecha que le indiquen.</p></div>
            <a class="btn" routerLink="/portal/expedientes/nueva"><app-icono nombre="plus" [tam]="16" />Solicitar acceso</a>
          </div>
          @if (organizaciones().length) {
            <section class="org" aria-labelledby="tit-org">
              <h2 id="tit-org">Expedientes de su organización</h2>
              <p class="tenue">Por permiso de la institución puede consultar estos expedientes@if (algunaDescarga()) { y descargar sus documentos }.</p>
              <ul class="org-permisos">
                @for (o of organizaciones(); track o.ente + o.area) {
                  <li><app-icono nombre="building-2" [tam]="16" /><span><b>{{ o.ente }}</b> · {{ o.cargo }} · {{ o.area }} · hasta el {{ o.hasta | date: 'dd/MM/yyyy' }} ·
                    {{ o.permiteDescarga ? 'ver y descargar' : 'solo ver' }}</span></li>
                }
              </ul>
              @if (expedientesOrg().length) {
                <div class="pt-lista">
                  @for (x of expedientesOrg(); track x.id) {
                    <a class="pt-fila" [routerLink]="['/portal/expedientes/org', x.id]">
                      <div><span class="pt-cod">{{ x.codigo }} · {{ x.ente }}</span><b>{{ x.titulo }}</b>
                        <span class="pt-meta"><span>{{ x.unidad }}</span><span>{{ x.documentos }} documento(s)</span><span>{{ x.permiteDescarga ? 'Ver y descargar' : 'Solo ver' }}</span></span></div>
                      <span [class]="'pt-estado ' + (x.estado === 'Abierto' ? 'ok' : 'neutro')">{{ x.estado }}</span>
                    </a>
                  }
                </div>
              } @else { <p class="tenue">Todavía no hay expedientes de su organización disponibles.</p> }
            </section>
            <h2 class="org-sub">Sus solicitudes de acceso</h2>
          }
          @if (cargando()) { <p class="tenue">Cargando…</p> }
          @else if (!lista().length) {
            <div class="pt-vacio"><span class="pt-ico"><app-icono nombre="folder-open" [tam]="26" /></span><h2>Aún no ha pedido acceso a un expediente</h2>
              <p>Necesita el código del expediente (por ejemplo, EXP-2026-0001) que le haya indicado la institución.</p>
              <a class="btn" routerLink="/portal/expedientes/nueva"><app-icono nombre="send" [tam]="16" />Solicitar acceso</a></div>
          } @else {
            <div class="pt-lista">
              @for (a of lista(); track a.codigo) {
                <a class="pt-fila" [routerLink]="['/portal/expedientes', a.codigo]">
                  <div><span class="pt-cod">{{ a.codigo }} · {{ a.municipalidad }}</span><b>{{ a.tituloExpediente ?? a.expediente }}</b>
                    <span class="pt-meta"><span>Expediente {{ a.expediente }}</span><span>Pedida el {{ a.creadoEn | date: 'dd/MM/yyyy' }}</span>
                      @if (a.vigente && a.venceEl) { <span>Puede consultarlo hasta el {{ a.venceEl | date: 'dd/MM/yyyy' }}</span> }</span></div>
                  <span [class]="'pt-estado ' + clase(a.estado)">{{ nombre(a.estado) }}</span>
                </a>
              }
            </div>
          }
        }
        @case ('nueva') {
          <nav class="pt-migas" aria-label="Ruta"><a routerLink="/portal/expedientes">Acceso a expedientes</a> › Nueva solicitud</nav>
          <div class="pt-cab"><div><h1>Solicitar acceso a un expediente</h1>
            <p>Lo revisa la jefatura de la unidad a cargo del expediente. Le avisaremos por correo cuando lo resuelva.</p></div></div>
          <form class="pt-tarjeta pila" (ngSubmit)="enviar()" novalidate>
            <label class="campo"><span>Municipalidad o concejo municipal <em>*</em></span>
              <select name="muni" [ngModel]="muni()" (ngModelChange)="muni.set($event)" required>
                <option value="">Elija de la lista</option>
                @for (g of porProvincia(); track g.provincia) {
                  <optgroup [label]="g.provincia">@for (m of g.lista; track m.codigo) { <option [value]="m.codigo">{{ m.nombre }}</option> }</optgroup>
                }
              </select>
              @if (errores()['municipalidad']) { <small class="error-campo">{{ errores()['municipalidad'] }}</small> }</label>
            <label class="campo"><span>Su cargo <em>*</em></span>
              <input name="cargo" maxlength="150" autocomplete="organization-title" placeholder="Ej.: Encargada de Planificación Urbana" [ngModel]="cargo()" (ngModelChange)="cargo.set($event)" />
              @if (errores()['cargo']) { <small class="error-campo">{{ errores()['cargo'] }}</small> }</label>
            <label class="campo"><span>Código del expediente <em>*</em></span>
              <input name="exp" maxlength="60" class="mono" placeholder="EXP-2026-0001" [ngModel]="expediente()" (ngModelChange)="expediente.set($event)" />
              <small class="ayuda">El que le indicó la institución. Los expedientes restringidos no se pueden pedir por aquí.</small>
              @if (errores()['expediente']) { <small class="error-campo">{{ errores()['expediente'] }}</small> }</label>
            <label class="campo"><span>Motivo <em>*</em></span>
              <textarea name="motivo" rows="4" maxlength="2000" placeholder="Para qué necesita consultarlo y en qué trámite de su municipalidad (mínimo 20 caracteres)" [ngModel]="motivo()" (ngModelChange)="motivo.set($event)"></textarea>
              @if (errores()['motivo']) { <small class="error-campo">{{ errores()['motivo'] }}</small> }</label>
            @if (error()) { <div class="pt-aviso-mal" role="alert"><app-icono nombre="circle-alert" [tam]="18" /><span>{{ error() }}</span></div> }
            <div class="fila-btn"><button class="btn" type="submit" [disabled]="ocupado() || !listo()"><app-icono nombre="send" [tam]="16" />{{ ocupado() ? 'Enviando…' : 'Enviar solicitud' }}</button>
              <a class="btn fantasma" routerLink="/portal/expedientes">Cancelar</a></div>
          </form>
        }
        @case ('organizacion') {
          <nav class="pt-migas" aria-label="Ruta"><a routerLink="/portal/expedientes">Acceso a expedientes</a> › Expediente de su organización</nav>
          @if (expOrg(); as e) {
            <div class="pt-cab"><div><span class="pt-cod">{{ e.codigo }} · {{ e.ente }} · {{ e.unidad }}</span>
              <h1>{{ e.titulo }}</h1>@if (e.descripcion) { <p>{{ e.descripcion }}</p> }</div>
              <span [class]="'pt-estado ' + (e.estado === 'Abierto' ? 'ok' : 'neutro')">{{ e.estado }}</span></div>
            <div class="pt-aviso-ok"><app-icono nombre="circle-check" [tam]="18" /><span>Puede consultarlo hasta el <b>{{ e.hasta | date: 'dd/MM/yyyy' }}</b>.
              {{ e.permiteDescarga ? 'Puede ver y descargar sus documentos.' : 'Su permiso es para ver los documentos en pantalla, sin descargarlos.' }} Cada consulta queda registrada.</span></div>
            <h2 style="margin:1rem 0 .5rem;font-size:1.05rem">Documentos del expediente ({{ documentos().length }})</h2>
            @if (!documentos().length) { <p class="tenue">El expediente todavía no tiene documentos que pueda consultar.</p> }
            <div class="pt-docs">
              @for (x of documentos(); track x.id) {
                <div class="pt-doc"><div><b>{{ x.titulo }}</b><small><span class="mono">{{ x.codigo }}</span>@if (x.tipoDocumental) { · {{ x.tipoDocumental }} }@if (x.folio) { · folio {{ x.folio }} }@if (x.fecha) { · {{ x.fecha | date: 'dd/MM/yyyy' }} }</small></div>
                  <div class="fila-btn">
                    <button class="btn sec chico" type="button" (click)="abrirOrg(x, false)" [disabled]="abriendo() === x.id" [attr.aria-label]="'Ver ' + x.titulo"><app-icono nombre="eye" [tam]="14" />Ver</button>
                    @if (e.permiteDescarga) { <button class="btn chico" type="button" (click)="abrirOrg(x, true)" [disabled]="abriendo() === x.id" [attr.aria-label]="'Descargar ' + x.titulo"><app-icono nombre="download" [tam]="14" />Descargar</button> }
                  </div></div>
              }
            </div>
            @if (error()) { <div class="pt-aviso-mal" role="alert" style="margin-top:.8rem"><app-icono nombre="circle-alert" [tam]="18" /><span>{{ error() }}</span></div> }
          } @else if (error()) { <div class="pt-aviso-mal" role="alert"><app-icono nombre="circle-alert" [tam]="18" /><span>{{ error() }}</span></div> }
          @else { <p class="tenue">Cargando…</p> }
        }
        @case ('detalle') {
          <nav class="pt-migas" aria-label="Ruta"><a routerLink="/portal/expedientes">Acceso a expedientes</a> › {{ codigo() }}</nav>
          @if (detalle(); as d) {
            <div class="pt-cab"><div><span class="pt-cod">{{ d.codigo }} · {{ d.municipalidad }} · {{ d.cargo }}</span>
              <h1>{{ d.tituloExpediente ?? 'Expediente ' + d.expediente }}</h1>
              <p>Expediente <span class="mono">{{ d.expediente }}</span> · pedida el {{ d.creadoEn | date: 'dd/MM/yyyy' }}</p></div>
              <span [class]="'pt-estado ' + clase(d.estado)">{{ nombre(d.estado) }}</span></div>
            @switch (d.estado) {
              @case ('Pendiente') { <div class="pt-tarjeta"><p>La jefatura a cargo del expediente está revisando su solicitud. Le avisaremos por correo.</p></div> }
              @case ('Aprobada') {
                <div class="pt-aviso-ok"><app-icono nombre="circle-check" [tam]="18" /><span>Puede consultarlo hasta el <b>{{ d.venceEl | date: 'dd/MM/yyyy' }}</b>.
                  Los documentos se abren para lectura; cada consulta queda registrada.@if (d.observacion) { Observación: {{ d.observacion }} }</span></div>
                <h2 style="margin:1rem 0 .5rem;font-size:1.05rem">Documentos del expediente ({{ documentos().length }})</h2>
                @if (!documentos().length) { <p class="tenue">El expediente todavía no tiene documentos que pueda consultar.</p> }
                <div class="pt-docs">
                  @for (x of documentos(); track x.id) {
                    <div class="pt-doc"><div><b>{{ x.titulo }}</b><small><span class="mono">{{ x.codigo }}</span>@if (x.folio) { · folio {{ x.folio }} }@if (x.fecha) { · {{ x.fecha | date: 'dd/MM/yyyy' }} }</small></div>
                      <button class="btn sec chico" type="button" (click)="abrir(x)" [disabled]="abriendo() === x.id"><app-icono nombre="eye" [tam]="14" />{{ abriendo() === x.id ? 'Abriendo…' : 'Consultar' }}</button></div>
                  }
                </div>
                @if (d.permiteSubir) {
                  <h2 style="margin:1.4rem 0 .5rem;font-size:1.05rem">Subir un documento al expediente</h2>
                  <form class="pt-tarjeta pila" (ngSubmit)="subir()" novalidate>
                    <p class="pequeno tenue" style="margin:0">Entra como borrador: el responsable del expediente lo revisa, completa sus datos y lo incorpora. Le avisaremos por correo. PDF, JPG o PNG de hasta 20 MB.
                      Todo archivo se revisa con antivirus y no se aceptan PDF con contenido activo (código o archivos incrustados).
                      @if (d.exigeFirma) { <b>Este expediente solo recibe documentos en PDF con firma digital válida.</b> Una firma vencida, revocada o alterada, o un documento sin firma, no se reciben. }
                      @else { Si el PDF trae firma digital se valida al subirlo: una firma no válida (vencida, revocada o alterada) impide subirlo; sin firma se recibe y se anota. }
                      Por cada documento puede descargar un comprobante de recibido.</p>
                    <label class="campo"><span>¿Qué documento es? <em>*</em></span>
                      <input name="atitulo" maxlength="300" placeholder="Ej.: Plano catastrado de la finca 1-234567" [ngModel]="aTitulo()" (ngModelChange)="aTitulo.set($event)" />
                      @if (errores()['titulo']) { <small class="error-campo">{{ errores()['titulo'] }}</small> }</label>
                    <label class="campo"><span>Descripción (opcional)</span>
                      <textarea name="adesc" rows="2" maxlength="2000" [ngModel]="aDescripcion()" (ngModelChange)="aDescripcion.set($event)"></textarea></label>
                    <label class="campo"><span>Archivo <em>*</em></span>
                      <input #archivoAporte name="aarchivo" type="file" accept=".pdf,.jpg,.jpeg,.png,application/pdf,image/jpeg,image/png" (change)="elegir(archivoAporte.files)" />
                      @if (errores()['archivo']) { <small class="error-campo">{{ errores()['archivo'] }}</small> }</label>
                    @if (errorSubida()) { <div class="pt-aviso-mal" role="alert"><app-icono nombre="circle-alert" [tam]="18" /><span>{{ errorSubida() }}</span></div> }
                    @if (subido()) { <div class="pt-aviso-ok" role="status"><app-icono nombre="circle-check" [tam]="18" /><span>{{ subido() }}
                      @if (aportes()[0]; as ultimo) { <button class="btn sec chico" type="button" (click)="comprobante(ultimo)">Descargar comprobante</button> }</span></div> }
                    <div class="fila-btn"><button class="btn" type="submit" [disabled]="subiendo() || !aArchivo() || aTitulo().trim().length < 3"><app-icono nombre="upload" [tam]="16" />{{ subiendo() ? 'Subiendo…' : 'Subir documento' }}</button></div>
                  </form>
                }
                @if (aportes().length) {
                  <h2 style="margin:1.4rem 0 .5rem;font-size:1.05rem">Documentos que usted subió</h2>
                  <div class="pt-docs">
                    @for (x of aportes(); track x.id) {
                      <div class="pt-doc"><div><b>{{ x.titulo }}</b><small>{{ x.nombreArchivo }} · {{ x.creadoEn | date: 'dd/MM/yyyy' }} · {{ x.firmaEstado === 'valida' ? 'con firma digital válida' : 'sin firma digital' }}@if (x.documento) { · incorporado como <span class="mono">{{ x.documento }}</span> }@if (x.observacion) { · {{ x.observacion }} }</small></div>
                        <div class="fila-btn"><span [class]="'pt-estado ' + claseAporte(x.estado)">{{ nombreAporte(x.estado) }}</span>
                          <button class="btn sec chico" type="button" (click)="comprobante(x)" [disabled]="abriendo() === x.id"><app-icono nombre="file-text" [tam]="14" />Comprobante</button></div></div>
                    }
                  </div>
                }
              }
              @case ('Vencida') { <div class="pt-tarjeta"><p>El plazo para consultarlo terminó el {{ d.venceEl | date: 'dd/MM/yyyy' }}. Si lo necesita de nuevo, presente otra solicitud.</p></div> }
              @default { <div class="pt-aviso-mal"><app-icono nombre="circle-alert" [tam]="18" /><span>{{ d.estado === 'Revocada' ? 'El acceso fue revocado.' : 'La solicitud fue rechazada.' }}@if (d.observacion) { Motivo: {{ d.observacion }} }</span></div> }
            }
          } @else if (error()) { <div class="pt-aviso-mal" role="alert"><app-icono nombre="circle-alert" [tam]="18" /><span>{{ error() }}</span></div> }
          @else { <p class="tenue">Cargando…</p> }
        }
      }
    </app-portal-marco>
  `,
})
export class PortalExpedientes {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly ruta = inject(ActivatedRoute);
  protected readonly ciudadano = inject(CiudadanoService);
  protected readonly vista = signal<'lista' | 'nueva' | 'detalle' | 'organizacion'>(this.ruta.snapshot.data['vista'] ?? 'lista');
  protected readonly idOrg = this.ruta.snapshot.paramMap.get('id') ?? '';
  protected readonly organizaciones = signal<OrganizacionPermiso[]>([]);
  protected readonly expedientesOrg = signal<ExpedienteOrg[]>([]);
  protected readonly algunaDescarga = computed(() => this.organizaciones().some((o) => o.permiteDescarga));
  protected readonly expOrg = signal<ExpedienteOrg | null>(null);
  protected readonly codigo = signal(this.ruta.snapshot.paramMap.get('codigo') ?? '');
  protected readonly cargando = signal(true);
  protected readonly lista = signal<Acceso[]>([]);
  protected readonly detalle = signal<Acceso | null>(null);
  protected readonly documentos = signal<DocumentoAcceso[]>([]);
  protected readonly aportes = signal<AporteMio[]>([]);
  protected readonly aTitulo = signal('');
  protected readonly aDescripcion = signal('');
  protected readonly aArchivo = signal<File | null>(null);
  protected readonly subiendo = signal(false);
  protected readonly subido = signal('');
  protected readonly errorSubida = signal('');
  private readonly campoArchivo = viewChild<ElementRef<HTMLInputElement>>('archivoAporte');
  protected nombreAporte = (e: string) => NOMBRE_APORTE[e] ?? e;
  protected claseAporte = (e: string) => CLASE_APORTE[e] ?? 'neutro';
  protected readonly municipalidades = signal<Municipalidad[]>([]);
  protected readonly muni = signal('');
  protected readonly cargo = signal('');
  protected readonly expediente = signal('');
  protected readonly motivo = signal('');
  protected readonly ocupado = signal(false);
  protected readonly abriendo = signal('');
  protected readonly error = signal('');
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly listo = computed(() => !!this.muni() && this.cargo().trim().length >= 3 && this.expediente().trim().length >= 3 && this.motivo().trim().length >= 20);
  protected readonly porProvincia = computed(() => {
    const grupos = new Map<string, Municipalidad[]>();
    for (const m of this.municipalidades()) { const p = m.provincia || 'Otras'; grupos.set(p, [...(grupos.get(p) ?? []), m]); }
    return [...grupos.entries()].sort((a, b) => a[0].localeCompare(b[0], 'es')).map(([provincia, lista]) => ({ provincia, lista }));
  });
  protected nombre = (e: string) => NOMBRE_ESTADO[e] ?? e;
  protected clase = (e: string) => CLASE_ESTADO[e] ?? 'neutro';

  constructor() {
    if (!this.ciudadano.activa()) {
      void this.router.navigate(['/portal/ingresar'], { queryParams: { volver: this.router.url } });
      return;
    }
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      if (this.vista() === 'lista') {
        const [l, org] = await Promise.all([
          firstValueFrom(this.http.get<Acceso[]>('/api/ciudadano/accesos')),
          firstValueFrom(this.http.get<{ organizaciones: OrganizacionPermiso[]; expedientes: ExpedienteOrg[] }>('/api/ciudadano/organizacion/expedientes')).catch(() => null),
        ]);
        this.lista.set(l);
        this.organizaciones.set(org?.organizaciones ?? []);
        this.expedientesOrg.set(org?.expedientes ?? []);
      } else if (this.vista() === 'organizacion') {
        const r = await firstValueFrom(this.http.get<{ expediente: ExpedienteOrg; documentos: DocumentoAcceso[] }>(`/api/ciudadano/organizacion/expedientes/${encodeURIComponent(this.idOrg)}`));
        this.expOrg.set(r.expediente);
        this.documentos.set(r.documentos);
      }
      else if (this.vista() === 'nueva') this.municipalidades.set(await firstValueFrom(this.http.get<Municipalidad[]>('/api/ciudadano/municipalidades')));
      else {
        const r = await firstValueFrom(this.http.get<{ solicitud: Acceso; documentos: DocumentoAcceso[]; aportes: AporteMio[] }>(`/api/ciudadano/accesos/${encodeURIComponent(this.codigo())}`));
        this.detalle.set(r.solicitud);
        this.documentos.set(r.documentos);
        this.aportes.set(r.aportes ?? []);
      }
    } catch (e) {
      this.error.set(mensajeError(e));
    } finally {
      this.cargando.set(false);
    }
  }

  protected async enviar(): Promise<void> {
    this.ocupado.set(true);
    this.error.set('');
    this.errores.set({});
    try {
      const r = await firstValueFrom(this.http.post<Acceso>('/api/ciudadano/accesos',
        { municipalidad: this.muni(), cargo: this.cargo().trim(), expediente: this.expediente().trim(), motivo: this.motivo().trim() }));
      void this.router.navigate(['/portal/expedientes', r.codigo]);
    } catch (e) {
      const campos = erroresCampo(e);
      this.errores.set(campos);
      if (!Object.keys(campos).length) this.error.set(mensajeError(e));
    } finally {
      this.ocupado.set(false);
    }
  }

  protected elegir(archivos: FileList | null): void {
    this.aArchivo.set(archivos?.[0] ?? null);
    this.subido.set('');
  }

  protected async subir(): Promise<void> {
    const f = this.aArchivo();
    if (!f) return;
    this.subiendo.set(true); this.errorSubida.set(''); this.errores.set({}); this.subido.set('');
    const datos = new FormData();
    datos.append('titulo', this.aTitulo().trim());
    datos.append('descripcion', this.aDescripcion().trim());
    datos.append('archivo', f, f.name);
    try {
      const a = await firstValueFrom(this.http.post<AporteMio>(`/api/ciudadano/accesos/${encodeURIComponent(this.codigo())}/aportes`, datos));
      this.aportes.update((l) => [a, ...l]);
      this.subido.set(`«${a.titulo}» quedó en revisión (${a.firmaEstado === 'valida' ? 'firma digital válida' : 'sin firma digital'}). Le avisaremos cuando se incorpore al expediente.`);
      this.aTitulo.set(''); this.aDescripcion.set(''); this.aArchivo.set(null);
      const campo = this.campoArchivo()?.nativeElement;
      if (campo) campo.value = '';
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(c);
      if (!Object.keys(c).length) this.errorSubida.set(mensajeError(e));
    } finally {
      this.subiendo.set(false);
    }
  }

  /** Descarga el comprobante de recibido (PDF) de un documento que la persona subió. */
  protected async comprobante(x: AporteMio): Promise<void> {
    this.abriendo.set(x.id);
    try {
      const blob = await firstValueFrom(this.http.get(`/api/ciudadano/accesos/${encodeURIComponent(this.codigo())}/aportes/${x.id}/comprobante`, { responseType: 'blob' }));
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url; a.download = `comprobante-${this.codigo()}.pdf`;
      a.click();
      setTimeout(() => URL.revokeObjectURL(url), 60_000);
    } catch (e) {
      this.error.set(mensajeError(e));
    } finally {
      this.abriendo.set('');
    }
  }

  /** Documento de un expediente de la organización: se abre en otra pestaña o, si el permiso lo da, se descarga. */
  protected async abrirOrg(x: DocumentoAcceso, descargar: boolean): Promise<void> {
    const ventana = descargar ? null : window.open('', '_blank');
    this.abriendo.set(x.id);
    this.error.set('');
    try {
      const blob = await firstValueFrom(this.http.get(`/api/ciudadano/organizacion/expedientes/${encodeURIComponent(this.idOrg)}/documentos/${x.id}`,
        { responseType: 'blob', params: descargar ? { descargar: 'true' } : {} }));
      const url = URL.createObjectURL(blob);
      if (descargar) {
        const a = document.createElement('a');
        a.href = url; a.download = x.nombreArchivo || `${x.codigo}.pdf`;
        a.click();
      } else if (ventana) ventana.location.href = url; else window.open(url, '_blank');
      setTimeout(() => URL.revokeObjectURL(url), 60_000);
    } catch (e) {
      ventana?.close();
      this.error.set(mensajeError(e));
    } finally {
      this.abriendo.set('');
    }
  }

  /** Abre el documento en otra pestaña para leerlo (la pestaña se abre en el clic para que el navegador no la bloquee). */
  protected async abrir(x: DocumentoAcceso): Promise<void> {
    const ventana = window.open('', '_blank');
    this.abriendo.set(x.id);
    try {
      const blob = await firstValueFrom(this.http.get(`/api/ciudadano/accesos/${encodeURIComponent(this.codigo())}/documentos/${x.id}`, { responseType: 'blob' }));
      const url = URL.createObjectURL(blob);
      if (ventana) ventana.location.href = url; else window.open(url, '_blank');
      setTimeout(() => URL.revokeObjectURL(url), 60_000);
    } catch (e) {
      ventana?.close();
      this.error.set(mensajeError(e));
    } finally {
      this.abriendo.set('');
    }
  }
}
