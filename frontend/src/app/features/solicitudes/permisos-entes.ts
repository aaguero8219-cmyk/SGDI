import { HttpClient, HttpParams } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { pedirTexto } from '@shared/pregunta';
import { OpcionSel, Selector } from '@shared/selector';

interface Permiso {
  id: string; codigo: string; persona: string; correo: string; identificacion: string | null; enteExternoId: string; ente: string; unidadId: string; unidad: string;
  cargo: string; desde: string; hasta: string; permiteDescarga: boolean; todosLosExpedientes: boolean; expedientes: string[]; motivo: string; estado: string;
  otorgadoPor: string; creadoEn: string; revocadoEn: string | null; motivoRevocacion: string | null; puedeRevocar: boolean;
}
interface EnteOpcion { id: string; nombre: string; tipo: string | null; provincia: string | null; }
interface Opciones { puedeOtorgar: boolean; todas: boolean; unidades: { id: string; nombre: string }[]; entes: EnteOpcion[]; maxDias: number; }
interface ExpedienteEnte { id: string; codigo: string; titulo: string; estado: string; documentos: number; }
interface CuentaPortal { nombreCompleto: string; identificacion: string | null; verificada: boolean; }

const CLASE: Record<string, string> = { Vigente: 'ok', Programado: 'aviso', Vencido: 'neutra', Revocado: 'error' };

function enDias(n: number, base = new Date()): string {
  const d = new Date(base); d.setDate(d.getDate() + n);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

/**
 * Permisos de lectura para entes externos: la jefatura del área autoriza a una persona registrada en el portal, que pertenece a un
 * ente externo (por ejemplo, una municipalidad), a consultar los expedientes de ese ente que custodia su área. En el permiso indica
 * la vigencia, si puede descargar o solo ver, si son todos los expedientes del ente o algunos, y el motivo.
 */
@Component({
  selector: 'app-permisos-entes',
  imports: [FormsModule, Icono, FechaPipe, Vacio, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .pe { display: grid; gap: .3rem; }
    .pe .motivo { white-space: pre-line; }
    .rejilla2 { display: grid; grid-template-columns: repeat(auto-fit, minmax(200px, 1fr)); gap: .8rem; }
    .cuenta-ok { color: var(--ok); }
    .opciones { display: grid; gap: .5rem; border: 1px solid var(--borde); border-radius: var(--r-md); padding: .7rem .9rem; margin: 0; }
    .opciones legend { font-weight: 700; font-size: .85rem; padding: 0 .3rem; }
    .exps { display: grid; gap: .35rem; max-height: 240px; overflow: auto; padding: .2rem; border: 1px solid var(--borde-suave); border-radius: var(--r-md); }
    .exps label { padding: .35rem .5rem; border-radius: 8px; }
    .exps label:hover { background: var(--sup-2); }
    .filtros { display: flex; flex-wrap: wrap; gap: .6rem; align-items: center; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Transparencia</div><h1>Permisos de entes externos</h1>
        <p>Personas de municipalidades y otras organizaciones que, con su cuenta del portal, consultan los expedientes de su organización. La jefatura del área
          otorga el permiso con vigencia, alcance y motivo; cada consulta y descarga queda en la bitácora.</p></div>
      @if (opciones()?.puedeOtorgar) { <button class="btn" type="button" (click)="abrir()"><app-icono nombre="user-plus" [tam]="16" />Otorgar permiso</button> }
    </div>
    @if (opciones() && !opciones()!.puedeOtorgar) {
      <div class="aviso-banda info pequeno"><app-icono nombre="info" /><div>Solo la jefatura del área (o quien gestiona los accesos) otorga estos permisos. Aquí ve los que usted otorgó.</div></div>
    }
    <section class="tarjeta">
      <div class="tarjeta-cab filtros">
        <div class="pestanas" role="group" aria-label="Filtrar por estado">
          <button type="button" [attr.aria-pressed]="estado() === 'vigentes'" (click)="estado.set('vigentes')">Vigentes</button>
          <button type="button" [attr.aria-pressed]="estado() === 'todos'" (click)="estado.set('todos')">Todos</button>
        </div>
        <label class="campo" style="margin:0;flex:1;min-width:220px;max-width:380px"><span class="sr">Buscar</span>
          <input type="search" name="buscar" placeholder="Buscar por persona, correo u organización" [ngModel]="texto()" (ngModelChange)="texto.set($event)" /></label>
      </div>
      <ul class="lista" [class.cargando]="cargando()" [attr.aria-busy]="cargando()">
        @for (p of lista(); track p.id) {
          <li>
            <span class="ico-c"><app-icono nombre="building-2" /></span>
            <span class="txt pe">
              <b>{{ p.ente }} · {{ p.persona }} <span [class]="'pastilla ' + clase(p.estado)">{{ p.estado }}</span>
                <span class="pastilla neutra"><app-icono [nombre]="p.permiteDescarga ? 'download' : 'eye'" [tam]="12" />{{ p.permiteDescarga ? 'Ver y descargar' : 'Solo ver' }}</span></b>
              <small><span class="mono">{{ p.codigo }}</span> · {{ p.cargo }} · {{ p.correo }}@if (p.identificacion) { · ced. {{ p.identificacion }} }</small>
              <small>{{ p.unidad }} · del {{ p.desde | fecha: false }} al {{ p.hasta | fecha: false }} ·
                @if (p.todosLosExpedientes) { todos los expedientes del ente } @else { {{ p.expedientes.join(', ') }} }</small>
              <small class="motivo"><b>Motivo:</b> {{ p.motivo }}</small>
              <small class="tenue">Otorgado por {{ p.otorgadoPor }} · {{ p.creadoEn | fecha }}@if (p.revocadoEn) { · revocado {{ p.revocadoEn | fecha }}: {{ p.motivoRevocacion }} }</small>
            </span>
            @if (p.puedeRevocar) {
              <span class="fila-btn" style="align-self:center"><button class="btn fantasma chico" type="button" (click)="revocar(p)">Revocar</button></span>
            }
          </li>
        } @empty {
          <li>@if (!cargando()) { <app-vacio icono="building-2" [titulo]="estado() === 'vigentes' ? 'Sin permisos vigentes' : 'Sin permisos'"
            texto="Ligue los expedientes a su organización (campo «Organización externa» del expediente) y otorgue el permiso a la persona con «Otorgar permiso»." /> }</li>
        }
      </ul>
    </section>

    <dialog #dlg aria-labelledby="tit-pe">
      @if (opciones(); as o) {
        <form (ngSubmit)="otorgar()" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-pe">Otorgar permiso de lectura</h2>
            <p>La persona debe tener cuenta en el portal con el correo confirmado. Verá solo documentos públicos y de uso interno; nunca confidenciales ni restringidos.</p></div>
            <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            <div class="rejilla2">
              <label class="campo"><span>Organización (ente externo) <em>*</em></span>
                <app-selector name="ente" [opciones]="optEntes()" placeholder="Busque la municipalidad u organización" [ngModel]="ente()" (ngModelChange)="ente.set($event)" />
                @if (errores()['enteExternoId']) { <small class="error-campo">{{ errores()['enteExternoId'] }}</small> }</label>
              <label class="campo"><span>Área que custodia los expedientes <em>*</em></span>
                <select name="unidad" [ngModel]="unidad()" (ngModelChange)="unidad.set($event)">
                  @if (o.unidades.length !== 1) { <option value="">Elija el área</option> }
                  @for (u of o.unidades; track u.id) { <option [value]="u.id">{{ u.nombre }}</option> }
                </select>
                @if (errores()['unidadId']) { <small class="error-campo">{{ errores()['unidadId'] }}</small> }</label>
            </div>
            <label class="campo"><span>Correo de la persona en el portal <em>*</em></span>
              <span class="fila-btn"><input name="correo" type="email" maxlength="200" autocomplete="off" style="flex:1" [ngModel]="correo()" (ngModelChange)="correo.set($event); cuenta.set(null)" (blur)="buscarCuenta()" />
                <button class="btn sec" type="button" (click)="buscarCuenta()">Buscar</button></span>
              @if (cuenta(); as c) { <small [class.cuenta-ok]="c.verificada" [class.error-campo]="!c.verificada">{{ c.nombreCompleto }}@if (c.identificacion) { · ced. {{ c.identificacion }} }{{ c.verificada ? ' · correo confirmado' : ' · aún no confirma su correo' }}</small> }
              @if (errores()['correo']) { <small class="error-campo">{{ errores()['correo'] }}</small> }</label>
            <div class="rejilla2">
              <label class="campo"><span>Cargo en la organización <em>*</em></span><input name="cargo" maxlength="150" placeholder="Ej.: Encargada de presupuesto" [ngModel]="cargo()" (ngModelChange)="cargo.set($event)" />
                @if (errores()['cargo']) { <small class="error-campo">{{ errores()['cargo'] }}</small> }</label>
              <label class="campo"><span>Desde <em>*</em></span><input name="desde" type="date" [min]="hoy" [ngModel]="desde()" (ngModelChange)="desde.set($event)" />
                @if (errores()['desde']) { <small class="error-campo">{{ errores()['desde'] }}</small> }</label>
              <label class="campo"><span>Hasta <em>*</em></span><input name="hasta" type="date" [min]="desde()" [max]="maximo()" [ngModel]="hasta()" (ngModelChange)="hasta.set($event)" />
                @if (errores()['hasta']) { <small class="error-campo">{{ errores()['hasta'] }}</small> } @else { <small class="ayuda">Máximo un año. Al vencer deja de verlos sin que usted haga nada.</small> }</label>
            </div>
            <fieldset class="opciones">
              <legend>Qué puede hacer</legend>
              <label class="casilla"><input type="radio" name="modo" [value]="false" [ngModel]="descarga()" (ngModelChange)="descarga.set($event)" />Solo ver los documentos en pantalla</label>
              <label class="casilla"><input type="radio" name="modo" [value]="true" [ngModel]="descarga()" (ngModelChange)="descarga.set($event)" />Ver y descargar los documentos</label>
            </fieldset>
            <fieldset class="opciones">
              <legend>Qué expedientes</legend>
              <label class="casilla"><input type="radio" name="alcance" [value]="true" [ngModel]="todos()" (ngModelChange)="todos.set($event)" />Todos los expedientes del ente en esta área, también los que se abran después</label>
              <label class="casilla"><input type="radio" name="alcance" [value]="false" [ngModel]="todos()" (ngModelChange)="todos.set($event)" />Solo los que elija</label>
              @if (!todos()) {
                @if (!ente() || !unidad()) { <small class="tenue">Elija la organización y el área para ver sus expedientes.</small> }
                @else if (expedientes().length) {
                  <div class="exps" role="group" aria-label="Expedientes del ente">
                    @for (x of expedientes(); track x.id) {
                      <label class="casilla"><input type="checkbox" [name]="'x' + x.id" [ngModel]="elegidos().has(x.id)" (ngModelChange)="alternar(x.id, $event)" />
                        <span><span class="mono">{{ x.codigo }}</span> {{ x.titulo }} <small class="tenue">· {{ x.estado }} · {{ x.documentos }} doc.</small></span></label>
                    }
                  </div>
                } @else { <small class="tenue">Esta área no tiene expedientes ligados a esa organización. Lígelos desde el expediente (campo «Organización externa»).</small> }
                @if (errores()['expedientes']) { <small class="error-campo">{{ errores()['expedientes'] }}</small> }
              }
            </fieldset>
            <label class="campo"><span>Motivo o fundamento <em>*</em></span>
              <textarea name="motivo" rows="3" maxlength="2000" placeholder="Ej.: Convenio de cooperación; revisión de la liquidación presupuestaria" [ngModel]="motivo()" (ngModelChange)="motivo.set($event)"></textarea>
              @if (errores()['motivo']) { <small class="error-campo">{{ errores()['motivo'] }}</small> } @else { <small class="ayuda">Queda en la bitácora y se le informa a la persona.</small> }</label>
            @if (error()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
            <button class="btn" type="submit" [disabled]="enviando() || !listo()"><app-icono nombre="check" [tam]="16" />Otorgar permiso</button></div>
        </form>
      }
    </dialog>
  `,
})
export class PermisosEntes {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');

  protected readonly lista = signal<Permiso[]>([]);
  protected readonly cargando = signal(true);
  protected readonly estado = signal<'vigentes' | 'todos'>('vigentes');
  protected readonly texto = signal('');
  protected readonly opciones = signal<Opciones | null>(null);
  protected readonly optEntes = computed<OpcionSel[]>(() => (this.opciones()?.entes ?? []).map((e) => ({ id: e.id, etiqueta: e.nombre, icono: 'building-2', detalle: e.provincia })));

  protected readonly hoy = enDias(0);
  protected readonly ente = signal('');
  protected readonly unidad = signal('');
  protected readonly correo = signal('');
  protected readonly cuenta = signal<CuentaPortal | null>(null);
  protected readonly cargo = signal('');
  protected readonly desde = signal(enDias(0));
  protected readonly hasta = signal(enDias(90));
  protected readonly maximo = computed(() => enDias(this.opciones()?.maxDias ?? 366, new Date(`${this.desde()}T12:00:00`)));
  protected readonly descarga = signal(false);
  protected readonly todos = signal(true);
  protected readonly expedientes = signal<ExpedienteEnte[]>([]);
  protected readonly elegidos = signal<Set<string>>(new Set());
  protected readonly motivo = signal('');
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly error = signal('');
  protected readonly enviando = signal(false);
  protected readonly listo = computed(() => !!this.ente() && !!this.unidad() && !!this.correo().trim() && this.cargo().trim().length >= 3
    && !!this.desde() && !!this.hasta() && this.motivo().trim().length >= 10 && (this.todos() || this.elegidos().size > 0));

  private temporizador: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    void firstValueFrom(this.http.get<Opciones>('/api/permisos-entes/opciones')).then((o) => this.opciones.set(o)).catch(() => undefined);
    effect(() => {
      const estado = this.estado();
      const texto = this.texto();
      clearTimeout(this.temporizador);
      this.temporizador = setTimeout(() => void this.cargar(estado, texto), texto ? 300 : 0);
    });
    effect(() => {
      const ente = this.ente();
      const unidad = this.unidad();
      this.elegidos.set(new Set());
      if (!ente || !unidad) { this.expedientes.set([]); return; }
      void firstValueFrom(this.http.get<ExpedienteEnte[]>('/api/permisos-entes/expedientes', { params: { ente, unidad } }))
        .then((l) => this.expedientes.set(l)).catch(() => this.expedientes.set([]));
    });
  }

  private async cargar(estado: string, texto: string): Promise<void> {
    this.cargando.set(true);
    try {
      let params = new HttpParams().set('estado', estado);
      if (texto.trim()) params = params.set('texto', texto.trim());
      this.lista.set(await firstValueFrom(this.http.get<Permiso[]>('/api/permisos-entes', { params })));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.cargando.set(false);
    }
  }

  protected clase(estado: string): string { return CLASE[estado] ?? 'neutra'; }

  protected abrir(): void {
    const o = this.opciones();
    this.ente.set(''); this.unidad.set(o?.unidades.length === 1 ? o.unidades[0].id : ''); this.correo.set(''); this.cuenta.set(null); this.cargo.set('');
    this.desde.set(enDias(0)); this.hasta.set(enDias(90)); this.descarga.set(false); this.todos.set(true); this.motivo.set('');
    this.errores.set({}); this.error.set('');
    this.dlg()?.nativeElement.showModal();
  }

  protected alternar(id: string, marcado: boolean): void {
    const s = new Set(this.elegidos());
    if (marcado) s.add(id); else s.delete(id);
    this.elegidos.set(s);
  }

  protected async buscarCuenta(): Promise<void> {
    const c = this.correo().trim();
    if (!c.includes('@')) return;
    try {
      this.cuenta.set(await firstValueFrom(this.http.get<CuentaPortal>('/api/permisos-entes/cuenta', { params: { correo: c } })));
      this.errores.update((x) => ({ ...x, correo: '' }));
    } catch (e) {
      this.cuenta.set(null);
      this.errores.update((x) => ({ ...x, correo: mensajeError(e) }));
    }
  }

  protected async otorgar(): Promise<void> {
    if (!this.listo() || this.enviando()) return;
    this.enviando.set(true); this.errores.set({}); this.error.set('');
    try {
      const r = await firstValueFrom(this.http.post<{ codigo: string }>('/api/permisos-entes', {
        enteExternoId: this.ente(), unidadId: this.unidad(), correo: this.correo().trim(), cargo: this.cargo().trim(), desde: this.desde(), hasta: this.hasta(),
        permiteDescarga: this.descarga(), todosLosExpedientes: this.todos(), expedientes: this.todos() ? [] : [...this.elegidos()], motivo: this.motivo().trim(),
      }));
      this.dlg()?.nativeElement.close();
      this.avisos.ok(`Permiso ${r.codigo} otorgado. La persona recibió el aviso por correo.`);
      await this.cargar(this.estado(), this.texto());
    } catch (e) {
      const c = erroresCampo(e);
      if (Object.keys(c).length) this.errores.set(c); else this.error.set(mensajeError(e));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async revocar(p: Permiso): Promise<void> {
    const motivo = await pedirTexto(`${p.persona} deja de ver los expedientes de ${p.ente} de inmediato y recibe el motivo por correo.`,
      { etiqueta: 'Motivo', minimo: 5, maximo: 1000 }, { titulo: `¿Revocar el permiso ${p.codigo}?`, aceptar: 'Revocar', peligro: true });
    if (!motivo) return;
    try {
      await firstValueFrom(this.http.post(`/api/permisos-entes/${p.id}/revocar`, { motivo }));
      this.avisos.ok('Permiso revocado.');
      await this.cargar(this.estado(), this.texto());
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }
}
