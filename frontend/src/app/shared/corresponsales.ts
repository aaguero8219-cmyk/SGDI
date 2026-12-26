import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, booleanAttribute, computed, forwardRef, inject, input, signal, viewChild } from '@angular/core';
import { ControlValueAccessor, FormsModule, NG_VALUE_ACCESSOR } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { SesionService } from '@core/sesion.service';
import { Icono } from './icono';
import { FuenteSel, OpcionSel, Selector } from './selector';

interface Corresponsal { valor: string; etiqueta: string; detalle: string | null; tipo: 'interno' | 'externo'; }
interface EnteNuevo { nombre: string; siglas: string; contacto: string; cargo: string; correo: string; telefono: string; }

/** Separador de varios destinatarios en el texto guardado. */
export const SEPARADOR_CORRESPONSALES = '; ';

let siguiente = 0;

/**
 * Remitente o destinatarios elegidos con búsqueda: personas internas o, con la casilla «Ente externo», el catálogo de
 * entes externos (con alta rápida si falta). El valor es texto («Nombre, Cargo, Unidad»); con `multiple`, los elegidos
 * van separados por «; ». Los textos que ya traía el documento se conservan y se muestran tal cual.
 *
 * ```html
 * <app-corresponsales name="dest" multiple [ngModel]="f().destinatario" (ngModelChange)="campo('destinatario', $event)" />
 * ```
 */
@Component({
  selector: 'app-corresponsales',
  imports: [FormsModule, Icono, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => Corresponsales), multi: true }],
  host: { class: 'corresponsales' },
  template: `
    <div class="corr-fila">
      <app-selector [fuente]="fuente()" [multiple]="multiple()" [disabled]="deshabilitado()" [invalido]="invalido()" [idEntrada]="idEntrada()"
        [placeholder]="externo() ? 'Busque el ente externo' : 'Busque a la persona interna'"
        [vacio]="externo() ? 'No hay entes externos con ese texto. Agréguelo con «Nuevo».' : 'No hay personas con ese texto.'"
        [ngModelOptions]="{ standalone: true }" [ngModel]="multiple() ? lista() : (lista()[0] ?? '')" (ngModelChange)="elegir($event)" />
      @if (externo() && puedeAgregar() && !deshabilitado()) {
        <button class="btn fantasma chico" type="button" (click)="abrirNuevo()" title="Agregar un ente externo que no está en la lista">
          <app-icono nombre="plus" [tam]="14" />Nuevo</button>
      }
    </div>
    <label class="corr-check">
      <input type="checkbox" [checked]="externo()" (change)="externo.set($any($event.target).checked)" [disabled]="deshabilitado()" />
      Ente externo
    </label>

    <dialog #dlg [attr.aria-labelledby]="idTitulo" (close)="nuevo.set(null)">
      @if (nuevo(); as n) {
        <!-- Sin <form>: este componente vive dentro de los formularios de registro y redacción. -->
        <div (keydown.enter)="$event.preventDefault(); guardarNuevo()">
          <div class="dlg-cab"><div><h2 [id]="idTitulo">Nuevo ente externo</h2><p>Queda en el catálogo para usarlo de nuevo.</p></div>
            <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            <div class="rejilla-campos">
              <div class="campo" style="grid-column:1/-1"><label [for]="idTitulo + '-ced'">Cédula física o jurídica</label>
                <div class="fila-btn"><input [id]="idTitulo + '-ced'" inputmode="numeric" maxlength="14" placeholder="Ej.: 3101123456" [ngModelOptions]="{ standalone: true }" [ngModel]="cedula()" (ngModelChange)="cedula.set($event)" />
                  <button class="btn sec chico" type="button" (click)="consultarHacienda()" [disabled]="consultando() || cedula().replace(/\D/g, '').length < 9">
                    <app-icono [nombre]="consultando() ? 'refresh-cw' : 'search'" [tam]="14" [class.giro]="consultando()" />Traer de Hacienda</button></div>
                @if (hacienda(); as h) { <small class="ayuda">{{ h }}</small> }</div>
              <label class="campo"><span>Institución, empresa o persona <em>*</em></span>
                <input name="nombre" maxlength="200" [ngModelOptions]="{ standalone: true }" [ngModel]="n.nombre" (ngModelChange)="campo('nombre', $event)" [attr.aria-invalid]="!!errores()['nombre']" />
                @if (errores()['nombre']) { <small class="error-campo">{{ errores()['nombre'] }}</small> }</label>
              <label class="campo"><span>Siglas</span><input name="siglas" maxlength="30" [ngModelOptions]="{ standalone: true }" [ngModel]="n.siglas" (ngModelChange)="campo('siglas', $event)" /></label>
              <label class="campo"><span>Persona de contacto</span><input name="contacto" maxlength="160" [ngModelOptions]="{ standalone: true }" [ngModel]="n.contacto" (ngModelChange)="campo('contacto', $event)" /></label>
              <label class="campo"><span>Cargo</span><input name="cargo" maxlength="120" [ngModelOptions]="{ standalone: true }" [ngModel]="n.cargo" (ngModelChange)="campo('cargo', $event)" /></label>
              <label class="campo"><span>Correo</span>
                <input name="correo" type="email" maxlength="254" [ngModelOptions]="{ standalone: true }" [ngModel]="n.correo" (ngModelChange)="campo('correo', $event)" [attr.aria-invalid]="!!errores()['correo']" />
                @if (errores()['correo']) { <small class="error-campo">{{ errores()['correo'] }}</small> }</label>
              <label class="campo"><span>Teléfono</span><input name="telefono" maxlength="40" [ngModelOptions]="{ standalone: true }" [ngModel]="n.telefono" (ngModelChange)="campo('telefono', $event)" /></label>
            </div>
            @if (errores()['general']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] }}</div></div> }
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
            <button class="btn" type="button" (click)="guardarNuevo()" [disabled]="guardando()"><app-icono nombre="save" [tam]="16" />Agregar</button></div>
        </div>
      }
    </dialog>
  `,
})
export class Corresponsales implements ControlValueAccessor {
  private readonly http = inject(HttpClient);
  private readonly sesion = inject(SesionService);
  readonly multiple = input(false, { transform: booleanAttribute });
  readonly invalido = input(false, { transform: booleanAttribute });
  readonly idEntrada = input<string | null>(null);
  readonly deshabilitar = input(false, { alias: 'disabled', transform: booleanAttribute });

  protected readonly idTitulo = `corr-${++siguiente}`;
  protected readonly externo = signal(false);
  protected readonly lista = signal<string[]>([]);
  protected readonly nuevo = signal<EnteNuevo | null>(null);
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly guardando = signal(false);
  private readonly bloqueado = signal(false);
  protected readonly deshabilitado = computed(() => this.deshabilitar() || this.bloqueado());
  protected readonly puedeAgregar = computed(() => ['catalogos.gestionar', 'documentos.crear', 'recepcion.gestionar'].some((p) => this.sesion.tiene(p)));
  private readonly dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');

  /** Fuente según la casilla: personas internas o entes externos. Lo ya elegido se muestra con su texto. */
  protected readonly fuente = computed<FuenteSel>(() => {
    const tipo = this.externo() ? 'externo' : 'interno';
    return {
      buscar: async (texto: string) => (await firstValueFrom(this.http.get<Corresponsal[]>('/api/corresponsales', { params: { tipo, texto } })))
        .map((c): OpcionSel => ({ id: c.valor, etiqueta: c.etiqueta, detalle: c.detalle, icono: c.tipo === 'externo' ? 'building-2' : 'circle-user' })),
      resolver: async (ids: string[]) => ids.map((id) => ({ id, etiqueta: id })),
      espera: 250,
    };
  });

  private alCambiar: (v: string) => void = () => undefined;
  private alTocar: () => void = () => undefined;

  writeValue(v: string | null): void {
    const t = (v ?? '').trim();
    this.lista.set(!t ? [] : this.multiple() ? t.split(';').map((x) => x.trim()).filter(Boolean) : [t]);
  }
  registerOnChange(fn: (v: string) => void): void { this.alCambiar = fn; }
  registerOnTouched(fn: () => void): void { this.alTocar = fn; }
  setDisabledState(d: boolean): void { this.bloqueado.set(d); }

  protected elegir(v: string | string[]): void {
    const l = (Array.isArray(v) ? v : v ? [v] : []).filter(Boolean);
    this.lista.set([...new Set(l)]);
    this.alCambiar(this.lista().join(SEPARADOR_CORRESPONSALES));
    this.alTocar();
  }

  protected readonly cedula = signal('');
  protected readonly consultando = signal(false);
  protected readonly hacienda = signal('');

  /** Trae el nombre del registro de Hacienda para no transcribirlo a mano. */
  protected async consultarHacienda(): Promise<void> {
    this.consultando.set(true); this.hacienda.set('');
    try {
      const r = await firstValueFrom(this.http.get<{ nombre: string; tipo: string; estado: string | null; moroso: boolean; omiso: boolean }>(`/api/registros/hacienda/${this.cedula().replace(/\D/g, '')}`));
      this.campo('nombre', r.nombre);
      this.hacienda.set(`Hacienda: ${r.tipo}${r.estado ? ' · ' + r.estado : ''}${r.moroso ? ' · morosa' : ''}${r.omiso ? ' · omisa' : ''}.`);
    } catch (e) { this.hacienda.set(mensajeError(e)); } finally { this.consultando.set(false); }
  }

  protected abrirNuevo(): void {
    this.errores.set({}); this.cedula.set(''); this.hacienda.set('');
    this.nuevo.set({ nombre: '', siglas: '', contacto: '', cargo: '', correo: '', telefono: '' });
    this.dlg().nativeElement.showModal();
  }

  protected campo(k: keyof EnteNuevo, v: string): void {
    this.nuevo.update((n) => (n ? { ...n, [k]: v } : n));
    this.errores.update((e) => ({ ...e, [k]: '' }));
  }

  protected async guardarNuevo(): Promise<void> {
    const n = this.nuevo();
    if (!n) return;
    if (!n.nombre.trim()) { this.errores.set({ nombre: 'Indique el nombre de la institución, empresa o persona.' }); return; }
    this.guardando.set(true);
    try {
      const vacio = (x: string) => x.trim() || null;
      const r = await firstValueFrom(this.http.post<{ texto: string }>('/api/entes-externos', {
        nombre: n.nombre.trim(), siglas: vacio(n.siglas), contacto: vacio(n.contacto), cargo: vacio(n.cargo), correo: vacio(n.correo), telefono: vacio(n.telefono), activo: true,
      }));
      this.dlg().nativeElement.close();
      this.elegir(this.multiple() ? [...this.lista(), r.texto] : r.texto);
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
    } finally {
      this.guardando.set(false);
    }
  }
}
