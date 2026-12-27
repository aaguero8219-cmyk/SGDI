import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { CampoTramite } from '@core/ciudadano';
import { opcionDe } from '@core/fuentes';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { Unidad } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { preguntar } from '@shared/pregunta';
import { Selector } from '@shared/selector';

interface Tramite {
  id: string; codigo: string; nombre: string; descripcion: string | null; requisitos: string | null; campos: CampoTramite[]; documentosObligatorios: string[];
  unidadId: string | null; unidad: string | null; plazoDias: number; activo: boolean; orden: number; presentadas: number;
}
interface CampoForm { clave: string; etiqueta: string; tipo: CampoTramite['tipo']; obligatorio: boolean; opciones: string; ayuda: string; }
interface Form {
  codigo: string; nombre: string; descripcion: string; requisitos: string; campos: CampoForm[]; documentos: string;
  unidadId: string; plazoDias: number; activo: boolean; orden: number;
}
const VACIO: Form = { codigo: '', nombre: '', descripcion: '', requisitos: '', campos: [], documentos: '', unidadId: '', plazoDias: 10, activo: true, orden: 10 };
const TIPOS: { valor: CampoTramite['tipo']; nombre: string }[] = [
  { valor: 'texto', nombre: 'Texto corto' }, { valor: 'parrafo', nombre: 'Párrafo' }, { valor: 'numero', nombre: 'Número' },
  { valor: 'fecha', nombre: 'Fecha' }, { valor: 'seleccion', nombre: 'Lista de opciones' },
];

/**
 * Catálogo de trámites del portal: cada trámite tiene requisitos, campos propios, documentos obligatorios, la unidad que
 * lo atiende y su plazo. La ciudadanía lo elige al presentar una solicitud.
 */
@Component({
  selector: 'app-tramites-portal',
  imports: [FormsModule, Icono, Vacio, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .disposicion { display: grid; grid-template-columns: minmax(0, 1fr) minmax(320px, 460px); gap: 1.2rem; align-items: start; }
    @media (max-width: 1050px) { .disposicion { grid-template-columns: minmax(0, 1fr); } }
    .form { display: grid; gap: .8rem; }
    .dos { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: .7rem; }
    @media (max-width: 480px) { .dos { grid-template-columns: minmax(0, 1fr); } }
    .tram { display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: .7rem; align-items: start; padding: .8rem 0; border-bottom: 1px solid var(--borde, #e2e7f0); }
    .tram:last-child { border-bottom: 0; }
    .tram.inactivo { opacity: .6; }
    .tram p { margin: .15rem 0 0; font-size: .86rem; }
    .acciones { display: flex; gap: .3rem; }
    .campo-t { display: grid; gap: .5rem; padding: .7rem; border: 1px solid var(--borde, #e2e7f0); border-radius: 10px; }
    .campo-t .cab { display: flex; justify-content: space-between; align-items: center; gap: .5rem; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Transparencia</div><h1>Trámites del portal</h1>
        <p>Publique los trámites que la ciudadanía puede presentar en el portal: requisitos, datos que debe llenar, documentos que debe adjuntar, la unidad que lo atiende y el plazo de respuesta. Cada presentación llega como una solicitud con todo eso.</p></div>
    </div>

    <div class="disposicion">
      <section class="tarjeta">
        <div class="tarjeta-cab"><h2>Catálogo</h2><small class="tenue">El portal muestra los activos, por orden</small></div>
        @if (tramites().length) {
          @for (t of tramites(); track t.id) {
            <div class="tram" [class.inactivo]="!t.activo">
              <div><b>{{ t.nombre }}</b> <span class="chip">{{ t.codigo }}</span>@if (!t.activo) { <span class="chip">Inactivo</span> }
                @if (t.descripcion) { <p>{{ t.descripcion }}</p> }
                <p class="tenue">{{ t.unidad ?? 'Sin unidad fija' }} · {{ t.plazoDias }} días hábiles · {{ t.campos.length }} campo(s) · {{ t.documentosObligatorios.length }} documento(s) · {{ t.presentadas }} presentada(s)</p></div>
              <div class="acciones">
                <button class="btn fantasma chico" type="button" (click)="editar(t)" [attr.aria-label]="'Editar ' + t.nombre"><app-icono nombre="pen-line" [tam]="15" /></button>
                <button class="btn fantasma chico" type="button" (click)="borrar(t)" [attr.aria-label]="'Borrar ' + t.nombre"><app-icono nombre="trash-2" [tam]="15" /></button>
              </div>
            </div>
          }
        } @else if (cargado()) {
          <app-vacio icono="list-checks" titulo="Sin trámites todavía" texto="Cree el primero: por ejemplo, «Constancia de no adeudo» con la cédula como requisito y 3 días hábiles." />
        } @else { <p class="tenue">Cargando…</p> }
      </section>

      <section class="tarjeta">
        <div class="tarjeta-cab"><h2>{{ editando() ? 'Editar trámite' : 'Nuevo trámite' }}</h2></div>
        <form class="form" (ngSubmit)="guardar()">
          <div class="dos">
            <label class="campo"><span>Nombre <em>*</em></span><input name="nombre" maxlength="200" [ngModel]="f().nombre" (ngModelChange)="ponerNombre($event)" placeholder="Constancia de no adeudo" />
              @if (errores()['nombre']) { <small class="error">{{ errores()['nombre'] }}</small> }</label>
            <label class="campo"><span>Código <em>*</em></span><input name="codigo" maxlength="60" [ngModel]="f().codigo" (ngModelChange)="poner('codigo', $event)" placeholder="constancia-no-adeudo" />
              @if (errores()['codigo']) { <small class="error">{{ errores()['codigo'] }}</small> }</label>
          </div>
          <label class="campo"><span>Descripción</span><input name="desc" maxlength="2000" [ngModel]="f().descripcion" (ngModelChange)="poner('descripcion', $event)" placeholder="Qué es y para qué sirve, en una línea" /></label>
          <label class="campo"><span>Requisitos</span><textarea name="req" rows="3" maxlength="4000" [ngModel]="f().requisitos" (ngModelChange)="poner('requisitos', $event)" placeholder="Uno por línea"></textarea></label>
          <label class="campo"><span>Documentos obligatorios</span><textarea name="docs" rows="2" [ngModel]="f().documentos" (ngModelChange)="poner('documentos', $event)" placeholder="Uno por línea, hasta 5 (Ej.: Copia de la cédula)"></textarea>
            @if (errores()['documentosObligatorios']) { <small class="error">{{ errores()['documentosObligatorios'] }}</small> }</label>
          <div class="dos">
            <label class="campo"><span>Lo atiende</span>
              <app-selector name="unidad" [opciones]="optUnidades()" placeholder="La unidad que recibe" [ngModel]="f().unidadId" (ngModelChange)="poner('unidadId', $event ?? '')" />
              @if (errores()['unidadId']) { <small class="error">{{ errores()['unidadId'] }}</small> }</label>
            <label class="campo"><span>Plazo (días hábiles) <em>*</em></span><input name="plazo" type="number" min="1" max="120" [ngModel]="f().plazoDias" (ngModelChange)="poner('plazoDias', +$event || 1)" /></label>
          </div>

          <fieldset class="pila" style="border:0;padding:0;margin:0;gap:.6rem"><legend class="pequeno"><b>Campos propios</b> <span class="tenue">(lo que la persona llena)</span></legend>
            @for (c of f().campos; track $index; let i = $index) {
              <div class="campo-t">
                <div class="cab"><b class="pequeno">Campo {{ i + 1 }}</b>
                  <button class="btn fantasma chico" type="button" (click)="quitarCampo(i)" [attr.aria-label]="'Quitar campo ' + (i + 1)"><app-icono nombre="trash-2" [tam]="14" /></button></div>
                <div class="dos">
                  <label class="campo"><span>Etiqueta</span><input [name]="'et' + i" maxlength="120" [ngModel]="c.etiqueta" (ngModelChange)="ponerCampo(i, 'etiqueta', $event)" /></label>
                  <label class="campo"><span>Tipo</span><select [name]="'ti' + i" [ngModel]="c.tipo" (ngModelChange)="ponerCampo(i, 'tipo', $event)">
                    @for (t of tipos; track t.valor) { <option [value]="t.valor">{{ t.nombre }}</option> }</select></label>
                </div>
                @if (c.tipo === 'seleccion') {
                  <label class="campo"><span>Opciones</span><input [name]="'op' + i" [ngModel]="c.opciones" (ngModelChange)="ponerCampo(i, 'opciones', $event)" placeholder="Separadas por coma" /></label>
                }
                <label class="campo"><span>Ayuda</span><input [name]="'ay' + i" maxlength="300" [ngModel]="c.ayuda" (ngModelChange)="ponerCampo(i, 'ayuda', $event)" placeholder="Opcional" /></label>
                <label class="interruptor"><input type="checkbox" [name]="'ob' + i" [ngModel]="c.obligatorio" (ngModelChange)="ponerCampo(i, 'obligatorio', $event)" /><span>Obligatorio</span></label>
                @if (errores()['campos[' + i + ']']) { <small class="error">{{ errores()['campos[' + i + ']'] }}</small> }
              </div>
            }
            @if (errores()['campos']) { <small class="error">{{ errores()['campos'] }}</small> }
            @if (f().campos.length < 20) { <button class="btn sec chico" type="button" style="justify-self:start" (click)="agregarCampo()"><app-icono nombre="plus" [tam]="14" />Agregar campo</button> }
          </fieldset>

          <div class="dos">
            <label class="campo"><span>Orden</span><input name="orden" type="number" min="0" max="999" [ngModel]="f().orden" (ngModelChange)="poner('orden', +$event || 0)" /></label>
            <label class="interruptor" style="align-self:end"><input type="checkbox" name="activo" [ngModel]="f().activo" (ngModelChange)="poner('activo', $event)" /><span>Publicado en el portal</span></label>
          </div>
          <div class="fila" style="gap:.5rem">
            <button class="btn" type="submit" [disabled]="guardando()"><app-icono nombre="save" [tam]="16" />{{ editando() ? 'Guardar cambios' : 'Crear trámite' }}</button>
            @if (editando()) { <button class="btn sec" type="button" (click)="cancelar()">Cancelar</button> }
          </div>
        </form>
      </section>
    </div>
  `,
})
export class TramitesPortal {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly tipos = TIPOS;
  protected readonly tramites = signal<Tramite[]>([]);
  protected readonly cargado = signal(false);
  private readonly unidades = signal<Unidad[]>([]);
  protected readonly optUnidades = computed(() => this.unidades().filter((u) => u.activa).map(opcionDe.unidad));
  protected readonly f = signal<Form>({ ...VACIO });
  protected readonly editando = signal<string | null>(null);
  protected readonly guardando = signal(false);
  protected readonly errores = signal<Record<string, string>>({});
  private codigoTocado = false;

  constructor() {
    void this.cargar();
    void firstValueFrom(this.http.get<Unidad[]>('/api/unidades')).then((u) => this.unidades.set(u)).catch(() => undefined);
  }

  private async cargar(): Promise<void> {
    try { this.tramites.set(await firstValueFrom(this.http.get<Tramite[]>('/api/tramites-portal'))); }
    catch (e) { this.avisos.error(mensajeError(e)); } finally { this.cargado.set(true); }
  }

  protected poner<K extends keyof Form>(k: K, v: Form[K]): void {
    if (k === 'codigo') this.codigoTocado = true;
    this.f.update((x) => ({ ...x, [k]: v }));
  }
  /** Mientras no se toque el código, se sugiere a partir del nombre. */
  protected ponerNombre(v: string): void {
    this.f.update((x) => ({ ...x, nombre: v, codigo: this.codigoTocado || this.editando() ? x.codigo : sugerirCodigo(v) }));
  }
  protected agregarCampo(): void { this.f.update((x) => ({ ...x, campos: [...x.campos, { clave: '', etiqueta: '', tipo: 'texto', obligatorio: true, opciones: '', ayuda: '' }] })); }
  protected quitarCampo(i: number): void { this.f.update((x) => ({ ...x, campos: x.campos.filter((_, j) => j !== i) })); }
  protected ponerCampo<K extends keyof CampoForm>(i: number, k: K, v: CampoForm[K]): void {
    this.f.update((x) => ({ ...x, campos: x.campos.map((c, j) => (j === i ? { ...c, [k]: v } : c)) }));
  }

  protected editar(t: Tramite): void {
    this.editando.set(t.id); this.errores.set({}); this.codigoTocado = true;
    this.f.set({ codigo: t.codigo, nombre: t.nombre, descripcion: t.descripcion ?? '', requisitos: t.requisitos ?? '', documentos: t.documentosObligatorios.join('\n'),
      campos: t.campos.map((c) => ({ clave: c.clave, etiqueta: c.etiqueta, tipo: c.tipo, obligatorio: c.obligatorio, opciones: (c.opciones ?? []).join(', '), ayuda: c.ayuda ?? '' })),
      unidadId: t.unidadId ?? '', plazoDias: t.plazoDias, activo: t.activo, orden: t.orden });
  }

  protected cancelar(): void { this.editando.set(null); this.errores.set({}); this.codigoTocado = false; this.f.set({ ...VACIO }); }

  protected async guardar(): Promise<void> {
    const x = this.f();
    const cuerpo = {
      codigo: x.codigo.trim(), nombre: x.nombre.trim(), descripcion: x.descripcion.trim() || null, requisitos: x.requisitos.trim() || null,
      documentosObligatorios: x.documentos.split(/\r?\n/).map((d) => d.trim()).filter((d) => d),
      campos: x.campos.map((c) => ({ clave: c.clave, etiqueta: c.etiqueta.trim(), tipo: c.tipo, obligatorio: c.obligatorio,
        opciones: c.tipo === 'seleccion' ? c.opciones.split(',').map((o) => o.trim()).filter((o) => o) : null, ayuda: c.ayuda.trim() || null })),
      unidadId: x.unidadId || null, plazoDias: x.plazoDias, activo: x.activo, orden: x.orden,
    };
    this.guardando.set(true); this.errores.set({});
    try {
      const id = this.editando();
      await firstValueFrom(id ? this.http.put(`/api/tramites-portal/${id}`, cuerpo) : this.http.post('/api/tramites-portal', cuerpo));
      this.avisos.ok(id ? 'Trámite actualizado.' : 'Trámite creado.');
      this.cancelar();
      await this.cargar();
    } catch (e) {
      const c = erroresCampo(e);
      if (Object.keys(c).length) this.errores.set(c); else this.avisos.error(mensajeError(e));
    } finally { this.guardando.set(false); }
  }

  protected async borrar(t: Tramite): Promise<void> {
    const msj = t.presentadas ? `«${t.nombre}» tiene solicitudes: se despublicará del portal, sin borrarse. ¿Continuar?` : `¿Borrar el trámite «${t.nombre}»?`;
    if (!await preguntar(msj)) return;
    try {
      await firstValueFrom(this.http.delete(`/api/tramites-portal/${t.id}`));
      if (this.editando() === t.id) this.cancelar();
      await this.cargar();
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }
}

function sugerirCodigo(nombre: string): string {
  return nombre.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '').slice(0, 60);
}
