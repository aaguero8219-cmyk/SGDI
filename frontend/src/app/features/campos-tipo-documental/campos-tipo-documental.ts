import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { CatalogosService } from '@core/documentos';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { CampoTipoDocumental, MetadatosService, NOMBRE_TIPO_CAMPO, TipoCampo } from '@core/metadatos';
import { ElementoCatalogo } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';

import { preguntar } from '@shared/pregunta';
interface Form { id: string | null; tipoDocumental: string; etiqueta: string; tipo: TipoCampo; obligatorio: boolean; opciones: string; ayuda: string; orden: number; activo: boolean; usos: number; }
const VACIO: Form = { id: null, tipoDocumental: '', etiqueta: '', tipo: 'Texto', obligatorio: false, opciones: '', ayuda: '', orden: 0, activo: true, usos: 0 };

/** Campos propios por tipo documental: qué datos se piden al registrar cada tipo (n.º de factura, monto, proveedor…) y por cuáles se busca. */
@Component({
  selector: 'app-campos-tipo-documental',
  imports: [FormsModule, Icono, Vacio],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .disposicion { display: grid; grid-template-columns: minmax(0, 1fr) minmax(320px, 440px); gap: 1.2rem; align-items: start; }
    @media (max-width: 1050px) { .disposicion { grid-template-columns: minmax(0, 1fr); } }
    .grupo h3 { margin: 1rem 0 .3rem; font-size: .95rem; }
    .grupo:first-child h3 { margin-top: 0; }
    .campo-fila { padding: .55rem 0; border-bottom: 1px solid var(--borde, #e2e7f0); display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: .6rem; align-items: center; }
    .campo-fila.inactivo { opacity: .55; }
    .campo-fila p { margin: .15rem 0 0; font-size: .83rem; }
    .form { display: grid; gap: .8rem; }
    .acciones { display: flex; gap: .3rem; }
  `,
  template: `
    @if (!tipoFijo()) {
    <div class="pagina-cab">
      <div><div class="ceja">Administración</div><h1>Campos por tipo documental</h1>
        <p>Los datos propios de cada tipo de documento (n.º de factura, monto, proveedor, vigencia…). Se piden al registrarlo, se ven en la ficha y sirven para buscar.</p></div>
    </div>
    }
    <div class="disposicion">
      <section class="tarjeta">
        <div class="tarjeta-cab"><h2>Campos definidos</h2></div>
        @for (g of grupos(); track g.tipo) {
          <div class="grupo">@if (!tipoFijo()) { <h3>{{ nombreTipo(g.tipo) }}</h3> }
            @for (c of g.campos; track c.id) {
              <div class="campo-fila" [class.inactivo]="!c.activo">
                <div><b>{{ c.etiqueta }}</b>&nbsp;<span class="mono tenue pequeno">{{ c.clave }}</span>
                  @if (c.obligatorio) { <span class="pastilla aviso">Obligatorio</span> } @if (!c.activo) { <span class="pastilla">Inactivo</span> }
                  <p class="tenue">{{ nombreTipoCampo[c.tipo] }}{{ c.opciones.length ? ': ' + c.opciones.join(', ') : '' }} · {{ c.usos }} {{ c.usos === 1 ? 'documento' : 'documentos' }}</p></div>
                @if (puedeGestionar()) {
                  <div class="acciones">
                    <button class="btn fantasma chico" type="button" (click)="editar(c)" [attr.aria-label]="'Editar ' + c.etiqueta"><app-icono nombre="pen-line" [tam]="14" /></button>
                    <button class="btn fantasma chico" type="button" (click)="borrar(c)" [attr.aria-label]="'Quitar ' + c.etiqueta"><app-icono nombre="trash-2" [tam]="14" /></button>
                  </div>
                }
              </div>
            }
          </div>
        } @empty { <app-vacio icono="list-checks" titulo="Sin datos propios" [texto]="tipoFijo() ? 'Defina el primero: se pedirá al registrar y al redactar este tipo, y servirá para buscar.' : 'Defina el primero: por ejemplo, «Número de factura» para el tipo Factura.'" /> }
      </section>

      @if (puedeGestionar()) {
        <section class="tarjeta">
          <div class="tarjeta-cab"><h2>{{ f().id ? 'Editar campo' : 'Nuevo campo' }}</h2>
            @if (f().usos) { <p>Ya tiene valores en {{ f().usos }} documentos: no se puede cambiar su tipo documental ni su tipo de dato.</p> }</div>
          <form class="form" (ngSubmit)="guardar()" novalidate>
            @if (!tipoFijo()) {
            <label class="campo"><span>Tipo documental <em>*</em></span>
              <select name="tipoDoc" [disabled]="f().usos > 0" [ngModel]="f().tipoDocumental" (ngModelChange)="poner('tipoDocumental', $event)" [attr.aria-invalid]="!!errores()['tipoDocumental']">
                <option value="">Elija…</option>
                @for (t of tipos(); track t.codigo) { <option [value]="t.codigo">{{ t.nombre }}</option> }
              </select>
              @if (errores()['tipoDocumental']) { <small class="error-campo">{{ errores()['tipoDocumental'] }}</small> }</label>
            }
            <label class="campo"><span>Etiqueta <em>*</em></span>
              <input name="etiqueta" maxlength="100" placeholder="Ej.: Número de factura" [ngModel]="f().etiqueta" (ngModelChange)="poner('etiqueta', $event)" [attr.aria-invalid]="!!errores()['etiqueta']" />
              @if (errores()['etiqueta'] || errores()['clave']) { <small class="error-campo">{{ errores()['etiqueta'] || errores()['clave'] }}</small> }</label>
            <label class="campo"><span>Tipo de dato</span>
              <select name="tipo" [disabled]="f().usos > 0" [ngModel]="f().tipo" (ngModelChange)="poner('tipo', $event)">
                @for (t of tiposCampo; track t) { <option [value]="t">{{ nombreTipoCampo[t] }}</option> }
              </select></label>
            @if (f().tipo === 'Lista') {
              <label class="campo"><span>Opciones <em>*</em></span>
                <textarea name="opciones" rows="4" placeholder="Una por línea" [ngModel]="f().opciones" (ngModelChange)="poner('opciones', $event)" [attr.aria-invalid]="!!errores()['opciones']"></textarea>
                @if (errores()['opciones']) { <small class="error-campo">{{ errores()['opciones'] }}</small> } @else { <small class="ayuda">Una opción por línea.</small> }</label>
            }
            <label class="campo"><span>Ayuda</span>
              <input name="ayuda" maxlength="300" placeholder="Texto corto bajo el campo" [ngModel]="f().ayuda" (ngModelChange)="poner('ayuda', $event)" /></label>
            <label class="campo"><span>Orden</span>
              <input type="number" name="orden" min="0" max="999" [ngModel]="f().orden" (ngModelChange)="poner('orden', +$event)" /></label>
            <label class="interruptor">Obligatorio (al registrar y al redactar)<input type="checkbox" name="oblig" [ngModel]="f().obligatorio" (ngModelChange)="poner('obligatorio', $event)" /></label>
            <label class="interruptor">Activo<input type="checkbox" name="activo" [ngModel]="f().activo" (ngModelChange)="poner('activo', $event)" /></label>
            @if (errores()['general']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] }}</div></div> }
            <div class="acciones">
              <button class="btn" type="submit" [disabled]="guardando()"><app-icono nombre="save" [tam]="15" />Guardar</button>
              @if (f().id) { <button class="btn fantasma" type="button" (click)="nuevo()">Cancelar</button> }
            </div>
          </form>
        </section>
      }
    </div>
  `,
})
export class CamposTipoDocumental {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly servicio = inject(MetadatosService);
  private readonly sesion = inject(SesionService);
  /** Dentro de la ficha de un tipo documental: solo sus campos, sin elegir el tipo. */
  readonly tipoFijo = input<string | null>(null);
  /** Avisa los campos vigentes cada vez que cambian (para que la ficha del tipo se actualice). */
  readonly cambio = output<CampoTipoDocumental[]>();
  protected readonly puedeGestionar = computed(() => this.sesion.tiene('parametros.gestionar'));
  protected readonly nombreTipoCampo = NOMBRE_TIPO_CAMPO;
  protected readonly tiposCampo: TipoCampo[] = ['Texto', 'Numero', 'Fecha', 'Lista', 'SiNo'];
  protected readonly campos = signal<CampoTipoDocumental[]>([]);
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly f = signal<Form>({ ...VACIO });
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly guardando = signal(false);
  private readonly nombres = computed(() => new Map(this.tipos().map((t) => [t.codigo, t.nombre])));
  protected readonly grupos = computed(() => {
    const m = new Map<string, CampoTipoDocumental[]>();
    const fijo = this.tipoFijo();
    for (const c of this.campos()) if (!fijo || c.tipoDocumental === fijo) m.set(c.tipoDocumental, [...(m.get(c.tipoDocumental) ?? []), c]);
    return [...m.entries()].map(([tipo, campos]) => ({ tipo, campos })).sort((a, b) => this.nombreTipo(a.tipo).localeCompare(this.nombreTipo(b.tipo)));
  });

  constructor() {
    effect(() => { const t = this.tipoFijo(); if (t) this.f.update((f) => ({ ...f, tipoDocumental: t })); });
    void this.cargar();
    void inject(CatalogosService).lista('tipo_documental').then((t) => this.tipos.set(t));
  }

  protected nombreTipo(c: string): string { return this.nombres().get(c) ?? c; }

  private async cargar(): Promise<void> {
    this.campos.set(await this.servicio.todos().catch(() => []));
    this.cambio.emit(this.campos());
    this.servicio.limpiar();
  }

  protected poner<K extends keyof Form>(k: K, v: Form[K]): void { this.f.update((f) => ({ ...f, [k]: v })); this.errores.update((e) => ({ ...e, [k]: '' })); }
  protected nuevo(): void { this.f.set({ ...VACIO, tipoDocumental: this.tipoFijo() ?? '' }); this.errores.set({}); }

  protected editar(c: CampoTipoDocumental): void {
    this.f.set({ id: c.id, tipoDocumental: c.tipoDocumental, etiqueta: c.etiqueta, tipo: c.tipo, obligatorio: c.obligatorio, opciones: c.opciones.join('\n'),
      ayuda: c.ayuda ?? '', orden: c.orden, activo: c.activo, usos: c.usos });
    this.errores.set({});
  }

  protected async guardar(): Promise<void> {
    const f = this.f();
    const e: Record<string, string> = {};
    if (!f.tipoDocumental) e['tipoDocumental'] = 'Elija el tipo documental.';
    if (!f.etiqueta.trim()) e['etiqueta'] = 'Escriba la etiqueta.';
    const opciones = f.opciones.split('\n').map((o) => o.trim()).filter(Boolean);
    if (f.tipo === 'Lista' && opciones.length < 2) e['opciones'] = 'Escriba al menos dos opciones.';
    this.errores.set(e);
    if (Object.keys(e).length) return;
    this.guardando.set(true);
    const cuerpo = { tipoDocumental: f.tipoDocumental, etiqueta: f.etiqueta.trim(), tipo: f.tipo, obligatorio: f.obligatorio, opciones: f.tipo === 'Lista' ? opciones : [],
      ayuda: f.ayuda.trim() || null, orden: f.orden, activo: f.activo };
    try {
      if (f.id) await firstValueFrom(this.http.put(`/api/campos-tipo-documental/${f.id}`, cuerpo));
      else await firstValueFrom(this.http.post('/api/campos-tipo-documental', cuerpo));
      this.avisos.ok('Campo guardado.');
      this.nuevo();
      await this.cargar();
    } catch (err) {
      const c = erroresCampo(err);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(err) });
    } finally { this.guardando.set(false); }
  }

  protected async borrar(c: CampoTipoDocumental): Promise<void> {
    if (!await preguntar(c.usos ? `«${c.etiqueta}» tiene valores en ${c.usos} documentos: se desactivará (los valores se conservan). ¿Seguir?` : `¿Quitar «${c.etiqueta}»?`)) return;
    try {
      await firstValueFrom(this.http.delete(`/api/campos-tipo-documental/${c.id}`));
      await this.cargar();
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }
}
