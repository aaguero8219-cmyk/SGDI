import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { Icono } from '@shared/icono';
import { OpcionSel, Selector } from '@shared/selector';

interface TipoNum {
  tipo: string; nombre: string; tipoActivo: boolean; identificador: string | null; siglasTipo: string; formato: string; digitos: number; activa: boolean; ejemplo: string;
}
interface ContadorNum { tipo: string; unidadId: string; identificador: string | null; efectivo: string; ultimo: number; proximo: string; }
interface UnidadNum { id: string; codigo: string; nombre: string; activa: boolean; }
interface Numeracion {
  anio: number; formatoPredeterminado: string; digitosPredeterminados: number; tipos: TipoNum[]; unidades: UnidadNum[]; contadores: ContadorNum[];
}
interface EdicionTipo { tipo: string; nombre: string; identificador: string; formato: string; digitos: number; activa: boolean; }
interface EdicionUnidad { tipo: string; unidadId: string; identificador: string; siguiente: number | null; ultimo: number; }

const VARIABLES = ['id', 'unidad', 'tipo', 'numero', 'anio'];

/**
 * Numeración oficial de los documentos emitidos: cada tipo documental tiene su identificador y formato, y cada unidad
 * su propio contador por tipo, que vuelve a 1 cada año. Todos los números terminan con el año en curso.
 */
@Component({
  selector: 'app-numeracion',
  imports: [FormsModule, Icono, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (datos(); as d) {
      <section class="tarjeta">
        <div class="tarjeta-cab">
          <div><h2>Numeración por tipo documental</h2>
            <p>Al emitir, cada documento recibe su número oficial según su tipo y la unidad que lo emite. Cada unidad lleva su propio contador por tipo,
              que vuelve a 1 cada año, y todos los números terminan con el año en curso. El código de registro interno (DOC-…) se conserva aparte.</p></div>
        </div>
        <div class="aviso-banda info pequeno" style="margin-bottom:1rem"><app-icono nombre="info" /><div>
          Variables del formato: <code>{{ '{' }}id{{ '}' }}</code> identificador (el propio de la unidad o «unidad-tipo»), <code>{{ '{' }}unidad{{ '}' }}</code> código de la unidad,
          <code>{{ '{' }}tipo{{ '}' }}</code> siglas del tipo, <code>{{ '{' }}numero{{ '}' }}</code> contador y <code>{{ '{' }}anio{{ '}' }}</code> año, que siempre va al final.
          En el texto del documento se usa <code>{{ '{{' }}consecutivo{{ '}' }}{{ '}' }}</code> o <code>{{ '{{' }}numero{{ '}' }}{{ '}' }}</code>.</div></div>
        <div class="tabla-envoltura">
          <table class="tabla densa">
            <thead><tr><th>Tipo documental</th><th>Siglas</th><th class="ocultar-movil">Formato</th><th class="ocultar-movil">Dígitos</th><th>Ejemplo {{ d.anio }}</th><th>Estado</th>
              @if (puede()) { <th><span class="sr">Acciones</span></th> }</tr></thead>
            <tbody>
              @for (t of d.tipos; track t.tipo) {
                <tr>
                  <td><b>{{ t.nombre }}</b> <small class="tenue mono">{{ t.tipo }}</small>@if (!t.tipoActivo) { <br /><small class="tenue">Tipo inactivo</small> }</td>
                  <td class="mono">{{ t.siglasTipo }}</td>
                  <td class="mono ocultar-movil">{{ t.formato }}</td>
                  <td class="ocultar-movil">{{ t.digitos }}</td>
                  <td class="mono">@if (t.activa) { {{ t.ejemplo }} } @else { <span class="tenue">Usa el código de registro</span> }</td>
                  <td>@if (t.activa) { <span class="pastilla ok">Numera</span> } @else { <span class="pastilla">Sin numeración</span> }</td>
                  @if (puede()) { <td><button class="btn fantasma chico" type="button" (click)="editarTipo(t)" [attr.aria-label]="'Editar la numeración de ' + t.nombre"><app-icono nombre="pen-line" [tam]="14" /></button></td> }
                </tr>
              }
            </tbody>
          </table>
        </div>
      </section>

      <section class="tarjeta" style="margin-top:1.2rem">
        <div class="tarjeta-cab">
          <div><h2>Identificador y contador por unidad</h2>
            <p>Cada unidad puede tener su propio identificador para un tipo (por ejemplo «DTI-OF») y se puede fijar el próximo número del año,
              por ejemplo al arrancar con la numeración que se llevaba en papel.</p></div>
          @if (puede()) { <button class="btn chico" type="button" (click)="nuevaUnidad()"><app-icono nombre="plus" [tam]="14" />Configurar una unidad</button> }
        </div>
        <div class="tabla-envoltura">
          <table class="tabla densa">
            <thead><tr><th>Unidad</th><th>Tipo</th><th>Identificador</th><th class="ocultar-movil">Emitidos {{ d.anio }}</th><th>Próximo número</th>
              @if (puede()) { <th><span class="sr">Acciones</span></th> }</tr></thead>
            <tbody>
              @for (c of d.contadores; track c.tipo + c.unidadId) {
                <tr>
                  <td>{{ nombreUnidad(c.unidadId) }}</td>
                  <td>{{ nombreTipo(c.tipo) }}</td>
                  <td class="mono">{{ c.efectivo }}@if (c.identificador) { <small class="pastilla" style="margin-left:6px">Propio</small> }</td>
                  <td class="ocultar-movil">{{ c.ultimo }}</td>
                  <td class="mono">{{ c.proximo }}</td>
                  @if (puede()) { <td><button class="btn fantasma chico" type="button" (click)="editarUnidad(c)" [attr.aria-label]="'Editar ' + nombreUnidad(c.unidadId)"><app-icono nombre="pen-line" [tam]="14" /></button></td> }
                </tr>
              } @empty {
                <tr><td [attr.colspan]="puede() ? 6 : 5" class="tenue" style="text-align:center;padding:1.5rem">
                  Ninguna unidad ha emitido documentos numerados este año ni tiene identificador propio: todas usan la regla de cada tipo.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </section>
    } @else {
      <p class="tenue">Cargando la numeración…</p>
    }

    <dialog #dlgTipo aria-labelledby="tit-num-tipo">
      @if (tipo(); as t) {
        <form (ngSubmit)="guardarTipo()" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-num-tipo">Numeración de {{ t.nombre }}</h2><p>Aplica a todas las unidades; cada una lleva su propio contador.</p></div>
            <button class="cerrar" type="button" (click)="dlgTipo.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            <div class="rejilla-campos">
              <label class="campo"><span>Siglas del tipo</span>
                <input name="identificador" class="mono" maxlength="30" [placeholder]="t.tipo" [ngModel]="t.identificador" (ngModelChange)="campoTipo('identificador', $event)"
                  [attr.aria-invalid]="!!errores()['identificador']" />
                @if (errores()['identificador']) { <small class="error-campo">{{ errores()['identificador'] }}</small> } @else { <small class="ayuda">Vacío: se usa el código del tipo ({{ t.tipo }}).</small> }</label>
              <label class="campo"><span>Formato <em>*</em></span>
                <input name="formato" class="mono" maxlength="80" [ngModel]="t.formato" (ngModelChange)="campoTipo('formato', $event)" [attr.aria-invalid]="!!errorFormato()" />
                @if (errorFormato()) { <small class="error-campo">{{ errorFormato() }}</small> } @else { <small class="ayuda">Debe incluir {{ '{' }}numero{{ '}' }} y terminar con {{ '{' }}anio{{ '}' }}.</small> }</label>
              <label class="campo"><span>Dígitos del número</span>
                <input name="digitos" type="number" min="1" max="10" [ngModel]="t.digitos" (ngModelChange)="campoTipo('digitos', +$event)" /></label>
              <label class="interruptor" style="align-self:end">Numerar este tipo<input type="checkbox" name="activa" [ngModel]="t.activa" (ngModelChange)="campoTipo('activa', $event)" /></label>
            </div>
            <div class="aviso-banda pequeno" style="margin-top:1rem"><app-icono nombre="hash" /><div>Ejemplo: <b class="mono">{{ ejemploTipo() }}</b></div></div>
            @if (errores()['general']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] }}</div></div> }
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlgTipo.close()">Cancelar</button>
            <button class="btn" type="submit" [disabled]="guardando() || !!errorFormato()"><app-icono nombre="save" [tam]="16" />Guardar</button></div>
        </form>
      }
    </dialog>

    <dialog #dlgUnidad aria-labelledby="tit-num-unidad">
      @if (unidad(); as u) {
        <form (ngSubmit)="guardarUnidad()" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-num-unidad">Numeración de una unidad</h2><p>El identificador propio reemplaza a «unidad-tipo» en {{ '{' }}id{{ '}' }}.</p></div>
            <button class="cerrar" type="button" (click)="dlgUnidad.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            <div class="rejilla-campos">
              <label class="campo"><span>Unidad <em>*</em></span>
                <app-selector name="unidadNum" [opciones]="optUnidades()" placeholder="Elija la unidad" [limpiable]="false" [ngModel]="u.unidadId"
                  (ngModelChange)="campoUnidad('unidadId', $event)" /></label>
              <label class="campo"><span>Tipo documental <em>*</em></span>
                <select name="tipoNum" [ngModel]="u.tipo" (ngModelChange)="campoUnidad('tipo', $event)">
                  @for (t of datos()?.tipos ?? []; track t.tipo) { <option [value]="t.tipo">{{ t.nombre }}</option> }
                </select></label>
              <label class="campo"><span>Identificador propio</span>
                <input name="identificadorUni" class="mono" maxlength="30" [placeholder]="idPredeterminado()" [ngModel]="u.identificador" (ngModelChange)="campoUnidad('identificador', $event)"
                  [attr.aria-invalid]="!!errores()['identificador']" />
                @if (errores()['identificador']) { <small class="error-campo">{{ errores()['identificador'] }}</small> } @else { <small class="ayuda">Vacío: {{ idPredeterminado() }}.</small> }</label>
              <label class="campo"><span>Próximo número de {{ datos()?.anio }}</span>
                <input name="siguiente" type="number" min="1" [placeholder]="'' + (u.ultimo + 1)" [ngModel]="u.siguiente" (ngModelChange)="campoUnidad('siguiente', $event === '' || $event === null ? null : +$event)"
                  [attr.aria-invalid]="!!errores()['siguiente']" />
                @if (errores()['siguiente']) { <small class="error-campo">{{ errores()['siguiente'] }}</small> } @else { <small class="ayuda">Vacío: sigue en {{ u.ultimo + 1 }} ({{ u.ultimo }} emitidos este año).</small> }</label>
            </div>
            <div class="aviso-banda pequeno" style="margin-top:1rem"><app-icono nombre="hash" /><div>Próximo documento: <b class="mono">{{ ejemploUnidad() }}</b></div></div>
            @if (errores()['general']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] }}</div></div> }
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlgUnidad.close()">Cancelar</button>
            <button class="btn" type="submit" [disabled]="guardando() || !u.unidadId"><app-icono nombre="save" [tam]="16" />Guardar</button></div>
        </form>
      }
    </dialog>
  `,
})
export class NumeracionDocumental {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly sesion = inject(SesionService);
  protected readonly puede = computed(() => this.sesion.tiene('catalogos.gestionar'));
  protected readonly datos = signal<Numeracion | null>(null);
  protected readonly tipo = signal<EdicionTipo | null>(null);
  protected readonly unidad = signal<EdicionUnidad | null>(null);
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly guardando = signal(false);
  private readonly dlgTipo = viewChild.required<ElementRef<HTMLDialogElement>>('dlgTipo');
  private readonly dlgUnidad = viewChild.required<ElementRef<HTMLDialogElement>>('dlgUnidad');

  protected readonly optUnidades = computed<OpcionSel[]>(() =>
    (this.datos()?.unidades ?? []).filter((u) => u.activa).map((u) => ({ id: u.id, codigo: u.codigo, etiqueta: u.nombre, icono: 'building-2' })));

  protected readonly errorFormato = computed(() => {
    const f = (this.tipo()?.formato ?? '').trim();
    if (!f) return 'Indique el formato.';
    if (!f.includes('{numero}')) return 'El formato debe incluir {numero}.';
    if (!f.endsWith('{anio}')) return 'El formato debe terminar con el año: {anio}.';
    const otra = [...f.matchAll(/\{([a-zA-Z_]+)\}/g)].map((m) => m[1]).find((v) => !VARIABLES.includes(v));
    return otra ? `Variable desconocida: {${otra}}.` : this.errores()['formato'] || '';
  });

  protected readonly ejemploTipo = computed(() => {
    const t = this.tipo();
    const d = this.datos();
    if (!t || !d) return '';
    if (!t.activa) return 'Sin numeración: se usa el código de registro.';
    const u = d.unidades.find((x) => x.activa);
    return this.componer(t.formato, (u?.codigo || 'GEN').toUpperCase(), (t.identificador.trim() || t.tipo).toUpperCase(), '', 1, t.digitos, d.anio);
  });

  protected readonly idPredeterminado = computed(() => {
    const u = this.unidad();
    const d = this.datos();
    const t = d?.tipos.find((x) => x.tipo === u?.tipo);
    const un = d?.unidades.find((x) => x.id === u?.unidadId);
    return `${(un?.codigo || 'GEN').toUpperCase()}-${t?.siglasTipo ?? u?.tipo ?? ''}`;
  });

  protected readonly ejemploUnidad = computed(() => {
    const u = this.unidad();
    const d = this.datos();
    const t = d?.tipos.find((x) => x.tipo === u?.tipo);
    if (!u || !d || !t) return '';
    if (!t.activa) return 'Este tipo no se numera: usa el código de registro.';
    const un = d.unidades.find((x) => x.id === u.unidadId);
    return this.componer(t.formato, (un?.codigo || 'GEN').toUpperCase(), t.siglasTipo, u.identificador.trim().toUpperCase(), u.siguiente ?? u.ultimo + 1, t.digitos, d.anio);
  });

  constructor() {
    void this.cargar();
  }

  private componer(formato: string, unidad: string, tipo: string, propio: string, numero: number, digitos: number, anio: number): string {
    return formato.replaceAll('{id}', propio || `${unidad}-${tipo}`).replaceAll('{unidad}', unidad).replaceAll('{tipo}', tipo)
      .replaceAll('{numero}', String(numero).padStart(digitos || 1, '0')).replaceAll('{anio}', String(anio));
  }

  protected nombreUnidad(id: string): string { return this.datos()?.unidades.find((u) => u.id === id)?.nombre ?? '—'; }
  protected nombreTipo(t: string): string { return this.datos()?.tipos.find((x) => x.tipo === t)?.nombre ?? t; }

  private async cargar(): Promise<void> {
    this.datos.set(await firstValueFrom(this.http.get<Numeracion>('/api/numeracion')));
  }

  protected editarTipo(t: TipoNum): void {
    this.errores.set({});
    this.tipo.set({ tipo: t.tipo, nombre: t.nombre, identificador: t.identificador ?? '', formato: t.formato, digitos: t.digitos, activa: t.activa });
    this.dlgTipo().nativeElement.showModal();
  }

  protected campoTipo<K extends keyof EdicionTipo>(k: K, v: EdicionTipo[K]): void {
    this.tipo.update((t) => (t ? { ...t, [k]: v } : t));
    this.errores.update((e) => ({ ...e, [k]: '', general: '' }));
  }

  protected async guardarTipo(): Promise<void> {
    const t = this.tipo();
    if (!t || this.errorFormato()) return;
    this.guardando.set(true);
    try {
      await firstValueFrom(this.http.put(`/api/numeracion/${encodeURIComponent(t.tipo)}`, {
        identificador: t.identificador.trim() || null, formato: t.formato.trim(), digitos: t.digitos, activa: t.activa,
      }));
      this.dlgTipo().nativeElement.close();
      this.avisos.ok(`Numeración de ${t.nombre} guardada.`);
      await this.cargar();
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
    } finally {
      this.guardando.set(false);
    }
  }

  protected nuevaUnidad(): void {
    const d = this.datos();
    this.errores.set({});
    this.unidad.set({ tipo: d?.tipos.find((t) => t.activa)?.tipo ?? d?.tipos[0]?.tipo ?? '', unidadId: '', identificador: '', siguiente: null, ultimo: 0 });
    this.dlgUnidad().nativeElement.showModal();
  }

  protected editarUnidad(c: ContadorNum): void {
    this.errores.set({});
    this.unidad.set({ tipo: c.tipo, unidadId: c.unidadId, identificador: c.identificador ?? '', siguiente: null, ultimo: c.ultimo });
    this.dlgUnidad().nativeElement.showModal();
  }

  protected campoUnidad<K extends keyof EdicionUnidad>(k: K, v: EdicionUnidad[K]): void {
    this.unidad.update((u) => {
      if (!u) return u;
      const n = { ...u, [k]: v };
      // Al cambiar de unidad o de tipo se toman su identificador y su contador actuales.
      if (k === 'unidadId' || k === 'tipo') {
        const c = this.datos()?.contadores.find((x) => x.tipo === n.tipo && x.unidadId === n.unidadId);
        n.identificador = c?.identificador ?? '';
        n.ultimo = c?.ultimo ?? 0;
        n.siguiente = null;
      }
      return n;
    });
    this.errores.update((e) => ({ ...e, [k]: '', general: '' }));
  }

  protected async guardarUnidad(): Promise<void> {
    const u = this.unidad();
    if (!u?.unidadId || !u.tipo) return;
    if (u.siguiente !== null && (!Number.isInteger(u.siguiente) || u.siguiente < 1)) { this.errores.set({ siguiente: 'Indique un número entero mayor que cero.' }); return; }
    this.guardando.set(true);
    try {
      const r = await firstValueFrom(this.http.put<ContadorNum>(`/api/numeracion/${encodeURIComponent(u.tipo)}/unidades/${u.unidadId}`, {
        identificador: u.identificador.trim() || null, siguiente: u.siguiente,
      }));
      this.dlgUnidad().nativeElement.close();
      this.avisos.ok(`Guardado. Próximo número: ${r.proximo}.`);
      await this.cargar();
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
    } finally {
      this.guardando.set(false);
    }
  }
}
