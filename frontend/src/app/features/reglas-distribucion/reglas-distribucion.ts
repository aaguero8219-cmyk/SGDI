import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { TipoDistribucion } from '@core/archivo';
import { CatalogosService } from '@core/documentos';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { ElementoCatalogo, Unidad } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { opcionDe } from '@core/fuentes';
import { Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Selector } from '@shared/selector';
import { DestinoSugerido } from '../recepcion/distribuir';

import { preguntar } from '@shared/pregunta';
export interface Regla {
  id: string; nombre: string; remitenteContiene: string | null; asuntoContiene: string | null; tipoDocumental: string | null; unidadId: string; unidad: string;
  tipo: TipoDistribucion; plazoDias: number | null; instruccion: string | null; orden: number; activa: boolean;
}
interface Form {
  nombre: string; remitenteContiene: string; asuntoContiene: string; tipoDocumental: string; unidadId: string; tipo: TipoDistribucion;
  plazoDias: number | null; instruccion: string; orden: number; activa: boolean;
}
const VACIO: Form = { nombre: '', remitenteContiene: '', asuntoContiene: '', tipoDocumental: '', unidadId: '', tipo: 'Tramite', plazoDias: null, instruccion: '', orden: 10, activa: true };

/** Condiciones de una regla en una frase («Remitente contiene "Contraloría" y tipo Recurso»). */
export function condicion(r: Pick<Regla, 'remitenteContiene' | 'asuntoContiene' | 'tipoDocumental'>, nombreTipo: (c: string) => string = (c) => c): string {
  const p: string[] = [];
  if (r.remitenteContiene) p.push(`remitente contiene «${r.remitenteContiene}»`);
  if (r.asuntoContiene) p.push(`asunto contiene «${r.asuntoContiene}»`);
  if (r.tipoDocumental) p.push(`tipo documental ${nombreTipo(r.tipoDocumental)}`);
  const t = p.join(' y ');
  return t ? t[0]!.toUpperCase() + t.slice(1) : '';
}

/**
 * Reglas de distribución automática: según quién envía, el asunto o el tipo documental, se sugiere a qué unidad va la
 * correspondencia y con qué plazo. Recepción ve la sugerencia al registrar o distribuir y la puede cambiar.
 */
@Component({
  selector: 'app-reglas-distribucion',
  imports: [FormsModule, Icono, Vacio, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .disposicion { display: grid; grid-template-columns: minmax(0, 1fr) minmax(300px, 400px); gap: 1.2rem; align-items: start; }
    @media (max-width: 1050px) { .disposicion { grid-template-columns: minmax(0, 1fr); } }
    .form { display: grid; gap: .8rem; }
    .dos { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: .7rem; }
    .regla { display: grid; grid-template-columns: 2.2rem minmax(0, 1fr) auto; gap: .7rem; align-items: start; padding: .8rem 0; border-bottom: 1px solid var(--borde, #e2e7f0); }
    .regla:last-child { border-bottom: 0; }
    .regla.inactiva { opacity: .6; }
    .orden { font: 600 .8rem/2rem var(--mono, monospace); text-align: center; background: var(--fondo-suave, #f3f6fb); border-radius: 8px; }
    .regla p { margin: .15rem 0 0; font-size: .86rem; }
    .acciones { display: flex; gap: .3rem; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Administración</div><h1>Reglas de distribución</h1>
        <p>Indique a qué unidad va la correspondencia según quién la envía, el asunto o el tipo documental. Al registrarla o distribuirla, el sistema sugiere esos destinos con su plazo; quien distribuye los puede cambiar.</p></div>
    </div>

    <div class="disposicion">
      <section class="tarjeta">
        <div class="tarjeta-cab"><h2>Reglas</h2><small class="tenue">Se evalúan por orden; si varias envían a la misma unidad, vale la primera</small></div>
        @if (reglas().length) {
          @for (r of reglas(); track r.id) {
            <div class="regla" [class.inactiva]="!r.activa">
              <span class="orden" [title]="'Orden ' + r.orden">{{ r.orden }}</span>
              <div><b>{{ r.nombre }}</b>@if (!r.activa) { <span class="chip">Inactiva</span> }
                <p>{{ cond(r) }}</p>
                <p class="tenue">→ {{ r.tipo === 'Copia' ? 'Copia a' : 'Trámite en' }} <b>{{ r.unidad }}</b>@if (r.plazoDias) { · {{ r.plazoDias }} días hábiles }@if (r.instruccion) { · «{{ r.instruccion }}» }</p></div>
              <div class="acciones">
                <button class="btn fantasma chico" type="button" (click)="editar(r)" [attr.aria-label]="'Editar ' + r.nombre"><app-icono nombre="pen-line" [tam]="15" /></button>
                <button class="btn fantasma chico" type="button" (click)="borrar(r)" [attr.aria-label]="'Borrar ' + r.nombre"><app-icono nombre="trash-2" [tam]="15" /></button>
              </div>
            </div>
          }
        } @else if (cargado()) {
          <app-vacio icono="signpost" titulo="Sin reglas todavía" texto="Cree la primera con el formulario: por ejemplo, lo que envía la Contraloría va a Asesoría Legal con 5 días hábiles." />
        } @else { <p class="tenue">Cargando…</p> }
      </section>

      <div class="pila">
        <section class="tarjeta">
          <div class="tarjeta-cab"><h2>{{ editando() ? 'Editar regla' : 'Nueva regla' }}</h2></div>
          <form class="form" (ngSubmit)="guardar()">
            <label class="campo"><span>Nombre <em>*</em></span><input name="nombre" maxlength="150" [ngModel]="f().nombre" (ngModelChange)="poner('nombre', $event)" placeholder="Ej.: Contraloría a Asesoría Legal" />
              @if (errores()['nombre']) { <small class="error">{{ errores()['nombre'] }}</small> }</label>
            <fieldset class="pila" style="border:0;padding:0;margin:0;gap:.6rem"><legend class="pequeno"><b>Condiciones</b> <span class="tenue">(todas las que indique deben cumplirse)</span></legend>
              <label class="campo"><span>El remitente contiene</span><input name="rem" maxlength="200" [ngModel]="f().remitenteContiene" (ngModelChange)="poner('remitenteContiene', $event)" placeholder="Ej.: Contraloría" /></label>
              <label class="campo"><span>El asunto contiene</span><input name="asu" maxlength="200" [ngModel]="f().asuntoContiene" (ngModelChange)="poner('asuntoContiene', $event)" placeholder="Ej.: recurso de revocatoria" /></label>
              <label class="campo"><span>Tipo documental</span>
                <select name="tipoDoc" [ngModel]="f().tipoDocumental" (ngModelChange)="poner('tipoDocumental', $event)"><option value="">Cualquiera</option>
                  @for (t of tipos(); track t.codigo) { <option [value]="t.codigo">{{ t.nombre }}</option> }</select></label>
              @if (errores()['remitenteContiene']) { <small class="error">{{ errores()['remitenteContiene'] }}</small> }
            </fieldset>
            <label class="campo"><span>Enviar a <em>*</em></span>
              <app-selector name="unidad" [opciones]="optUnidades()" placeholder="Busque la unidad" [ngModel]="f().unidadId" (ngModelChange)="poner('unidadId', $event)" />
              @if (errores()['unidadId']) { <small class="error">{{ errores()['unidadId'] }}</small> }</label>
            <div class="dos">
              <label class="campo"><span>Para</span><select name="tipo" [ngModel]="f().tipo" (ngModelChange)="poner('tipo', $event)"><option value="Tramite">Trámite</option><option value="Copia">Copia informativa</option></select></label>
              <label class="campo"><span>Plazo (días hábiles)</span><input name="plazo" type="number" min="1" max="365" [disabled]="f().tipo === 'Copia'" [ngModel]="f().plazoDias" (ngModelChange)="poner('plazoDias', $event || null)" placeholder="El del tipo" /></label>
            </div>
            <label class="campo"><span>Instrucción</span><input name="instr" maxlength="1000" [ngModel]="f().instruccion" (ngModelChange)="poner('instruccion', $event)" placeholder="Opcional: qué se espera de la unidad" /></label>
            <div class="dos">
              <label class="campo"><span>Orden</span><input name="orden" type="number" min="0" max="999" [ngModel]="f().orden" (ngModelChange)="poner('orden', +$event || 0)" /></label>
              <label class="interruptor" style="align-self:end"><input type="checkbox" name="activa" [ngModel]="f().activa" (ngModelChange)="poner('activa', $event)" /><span>Activa</span></label>
            </div>
            <div class="fila" style="gap:.5rem">
              <button class="btn" type="submit" [disabled]="guardando()"><app-icono nombre="save" [tam]="16" />{{ editando() ? 'Guardar cambios' : 'Crear regla' }}</button>
              @if (editando()) { <button class="btn sec" type="button" (click)="cancelar()">Cancelar</button> }
            </div>
          </form>
        </section>

        <section class="tarjeta">
          <div class="tarjeta-cab"><h2>Probar</h2><small class="tenue">Qué destinos sugeriría el sistema para una correspondencia</small></div>
          <div class="form">
            <label class="campo"><span>Remitente</span><input name="pRem" [ngModel]="prueba().remitente" (ngModelChange)="prueba.set({ ...prueba(), remitente: $event })" /></label>
            <label class="campo"><span>Asunto</span><input name="pAsu" [ngModel]="prueba().asunto" (ngModelChange)="prueba.set({ ...prueba(), asunto: $event })" /></label>
            <label class="campo"><span>Tipo documental</span><select name="pTipo" [ngModel]="prueba().tipoDocumental" (ngModelChange)="prueba.set({ ...prueba(), tipoDocumental: $event })"><option value="">—</option>
              @for (t of tipos(); track t.codigo) { <option [value]="t.codigo">{{ t.nombre }}</option> }</select></label>
            <button class="btn sec chico" type="button" style="justify-self:start" (click)="probar()"><app-icono nombre="search" [tam]="14" />Probar</button>
            @if (resultado(); as res) {
              @if (res.length) {
                <ul class="pequeno" style="margin:0;padding-left:1.1rem">@for (s of res; track s.reglaId) { <li><b>{{ s.unidad }}</b> ({{ s.tipo === 'Copia' ? 'copia' : 'trámite' }}@if (s.plazoDias) {, {{ s.plazoDias }} días hábiles }) — regla «{{ s.regla }}»</li> }</ul>
              } @else { <p class="pequeno tenue" style="margin:0">Ninguna regla aplica: recepción elige los destinos a mano.</p> }
            }
          </div>
        </section>
      </div>
    </div>
  `,
})
export class ReglasDistribucion {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly catalogos = inject(CatalogosService);
  protected readonly reglas = signal<Regla[]>([]);
  protected readonly cargado = signal(false);
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  private readonly unidades = signal<Unidad[]>([]);
  protected readonly optUnidades = computed(() => this.unidades().filter((u) => u.activa).map(opcionDe.unidad));
  protected readonly f = signal<Form>({ ...VACIO });
  protected readonly editando = signal<string | null>(null);
  protected readonly guardando = signal(false);
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly prueba = signal({ remitente: '', asunto: '', tipoDocumental: '' });
  protected readonly resultado = signal<DestinoSugerido[] | null>(null);

  constructor() {
    void this.cargar();
    void this.catalogos.lista('tipo_documental').then((t) => this.tipos.set(t)).catch(() => undefined);
    void firstValueFrom(this.http.get<Unidad[]>('/api/unidades')).then((u) => this.unidades.set(u)).catch(() => undefined);
  }

  protected cond(r: Regla): string {
    return condicion(r, (c) => this.tipos().find((t) => t.codigo === c)?.nombre ?? c);
  }

  private async cargar(): Promise<void> {
    try { this.reglas.set(await firstValueFrom(this.http.get<Regla[]>('/api/reglas-distribucion'))); }
    catch (e) { this.avisos.error(mensajeError(e)); } finally { this.cargado.set(true); }
  }

  protected poner<K extends keyof Form>(k: K, v: Form[K]): void { this.f.update((x) => ({ ...x, [k]: v })); }

  protected editar(r: Regla): void {
    this.editando.set(r.id);
    this.errores.set({});
    this.f.set({ nombre: r.nombre, remitenteContiene: r.remitenteContiene ?? '', asuntoContiene: r.asuntoContiene ?? '', tipoDocumental: r.tipoDocumental ?? '',
      unidadId: r.unidadId, tipo: r.tipo, plazoDias: r.plazoDias, instruccion: r.instruccion ?? '', orden: r.orden, activa: r.activa });
  }

  protected cancelar(): void { this.editando.set(null); this.errores.set({}); this.f.set({ ...VACIO }); }

  protected async guardar(): Promise<void> {
    const x = this.f();
    const cuerpo = { ...x, remitenteContiene: x.remitenteContiene.trim() || null, asuntoContiene: x.asuntoContiene.trim() || null,
      tipoDocumental: x.tipoDocumental || null, instruccion: x.instruccion.trim() || null, plazoDias: x.tipo === 'Copia' ? null : x.plazoDias };
    this.guardando.set(true); this.errores.set({});
    try {
      const id = this.editando();
      await firstValueFrom(id ? this.http.put(`/api/reglas-distribucion/${id}`, cuerpo) : this.http.post('/api/reglas-distribucion', cuerpo));
      this.avisos.ok(id ? 'Regla actualizada.' : 'Regla creada.');
      this.cancelar();
      await this.cargar();
    } catch (e) {
      const c = erroresCampo(e);
      if (Object.keys(c).length) this.errores.set(c); else this.avisos.error(mensajeError(e));
    } finally { this.guardando.set(false); }
  }

  protected async borrar(r: Regla): Promise<void> {
    if (!await preguntar(`¿Borrar la regla «${r.nombre}»?`)) return;
    try {
      await firstValueFrom(this.http.delete(`/api/reglas-distribucion/${r.id}`));
      if (this.editando() === r.id) this.cancelar();
      await this.cargar();
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async probar(): Promise<void> {
    const p = this.prueba();
    try { this.resultado.set(await firstValueFrom(this.http.post<DestinoSugerido[]>('/api/reglas-distribucion/probar', { ...p, tipoDocumental: p.tipoDocumental || null }))); }
    catch (e) { this.avisos.error(mensajeError(e)); }
  }
}
