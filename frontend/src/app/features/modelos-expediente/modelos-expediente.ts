import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { CatalogosService } from '@core/documentos';
import { OpcionSerie, SeriesService } from '@core/archivo';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { ElementoCatalogo } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { ModeloExpediente } from '../expedientes/expedientes';

import { preguntar } from '@shared/pregunta';
interface Requisito { nombre: string; tipoDocumental: string; obligatorio: boolean; }
interface Form { id: string | null; nombre: string; descripcion: string; serie: string; nivelAcceso: string; requisitos: Requisito[]; activo: boolean; }
const VACIO: Form = { id: null, nombre: '', descripcion: '', serie: '', nivelAcceso: 'INT', requisitos: [], activo: true };

/**
 * Expedientes modelo: por tipo de trámite, los datos con que nace el expediente y los documentos que debe reunir. Al abrir un
 * expediente con un modelo, su detalle muestra qué tiene y qué le falta.
 */
@Component({
  selector: 'app-modelos-expediente',
  imports: [FormsModule, Icono, Vacio],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .disposicion { display: grid; grid-template-columns: minmax(0, 1fr) minmax(320px, 460px); gap: 1.2rem; align-items: start; }
    @media (max-width: 1050px) { .disposicion { grid-template-columns: minmax(0, 1fr); } }
    .modelo { padding: .8rem 0; border-bottom: 1px solid var(--borde, #e2e7f0); display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: .6rem; }
    .modelo:last-child { border-bottom: 0; }
    .modelo.inactivo { opacity: .6; }
    .modelo p { margin: .2rem 0 0; font-size: .85rem; }
    .form { display: grid; gap: .8rem; }
    .req { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr) auto auto; gap: .4rem; align-items: center; }
    .req input[type=text], .req select { min-width: 0; }
    .acciones { display: flex; gap: .3rem; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Archivo</div><h1>Expedientes modelo</h1>
        <p>Para cada tipo de trámite, la serie y el nivel de acceso con que nace el expediente y los documentos que debe reunir. El expediente abierto con un modelo muestra lo que le falta.</p></div>
    </div>
    <div class="disposicion">
      <section class="tarjeta">
        <div class="tarjeta-cab"><h2>Modelos</h2></div>
        @for (m of modelos(); track m.id) {
          <div class="modelo" [class.inactivo]="!m.activo">
            <div><b>{{ m.nombre }}</b> @if (!m.activo) { <span class="pastilla">Inactivo</span> }
              <p class="tenue">{{ m.requisitos.length }} documentos ({{ obligatorios(m) }} obligatorios) · {{ m.serie ? 'serie ' + m.serie : 'sin serie' }} · {{ m.expedientes }} {{ m.expedientes === 1 ? 'expediente' : 'expedientes' }}</p>
              @if (m.requisitos.length) { <p>{{ resumen(m) }}</p> }</div>
            <div class="acciones">
              <button class="btn fantasma chico" type="button" (click)="editar(m)" [attr.aria-label]="'Editar ' + m.nombre"><app-icono nombre="pen-line" [tam]="14" /></button>
              <button class="btn fantasma chico" type="button" (click)="borrar(m)" [attr.aria-label]="'Borrar ' + m.nombre"><app-icono nombre="trash-2" [tam]="14" /></button>
            </div>
          </div>
        } @empty { <app-vacio icono="folder-check" titulo="Todavía no hay modelos" texto="Cree el primero con el formulario." /> }
      </section>

      <section class="tarjeta">
        <div class="tarjeta-cab"><h2>{{ f().id ? 'Editar modelo' : 'Nuevo modelo' }}</h2></div>
        <form class="form" (ngSubmit)="guardar()" novalidate>
          <label class="campo"><span>Nombre <em>*</em></span>
            <input name="nombre" maxlength="150" placeholder="Ej.: Contratación directa" [ngModel]="f().nombre" (ngModelChange)="poner('nombre', $event)" />
            @if (errores()['nombre']) { <small class="error-campo">{{ errores()['nombre'] }}</small> }</label>
          <label class="campo"><span>Descripción</span>
            <textarea name="descripcion" rows="2" maxlength="1000" [ngModel]="f().descripcion" (ngModelChange)="poner('descripcion', $event)"></textarea></label>
          <label class="campo"><span>Serie documental</span>
            <select name="serie" [ngModel]="f().serie" (ngModelChange)="poner('serie', $event)">
              <option value="">Sin serie</option>
              @for (s of series(); track s.codigo) { <option [value]="s.codigo">{{ s.codigo }} · {{ s.nombre }}</option> }
            </select>
            @if (errores()['serie']) { <small class="error-campo">{{ errores()['serie'] }}</small> }</label>
          <label class="campo"><span>Nivel de acceso</span>
            <select name="nivel" [ngModel]="f().nivelAcceso" (ngModelChange)="poner('nivelAcceso', $event)">
              @for (n of niveles(); track n.codigo) { <option [value]="n.codigo">{{ n.nombre }}</option> }
            </select></label>
          <div class="campo"><span>Documentos que debe reunir</span>
            @for (r of f().requisitos; track $index; let i = $index) {
              <div class="req">
                <input type="text" [name]="'rn' + i" maxlength="150" placeholder="Nombre (p. ej. Oferta)" [attr.aria-label]="'Nombre del documento ' + (i + 1)"
                       [ngModel]="r.nombre" (ngModelChange)="requisito(i, 'nombre', $event)" />
                <select [name]="'rt' + i" [attr.aria-label]="'Tipo documental del documento ' + (i + 1)" [ngModel]="r.tipoDocumental" (ngModelChange)="requisito(i, 'tipoDocumental', $event)">
                  <option value="">Tipo documental…</option>
                  @for (t of tipos(); track t.codigo) { <option [value]="t.codigo">{{ t.nombre }}</option> }
                </select>
                <label class="interruptor" title="Obligatorio">Oblig.<input type="checkbox" [name]="'ro' + i" [ngModel]="r.obligatorio" (ngModelChange)="requisito(i, 'obligatorio', $event)" /></label>
                <button class="btn fantasma chico" type="button" (click)="quitar(i)" [attr.aria-label]="'Quitar el documento ' + (i + 1)"><app-icono nombre="x" [tam]="14" /></button>
              </div>
            }
            <button class="btn sec chico" type="button" (click)="agregar()" style="justify-self:start"><app-icono nombre="plus" [tam]="14" />Agregar documento</button>
            @if (errores()['requisitos']) { <small class="error-campo">{{ errores()['requisitos'] }}</small> }
          </div>
          <label class="interruptor">Activo (se ofrece al abrir expedientes)<input type="checkbox" name="activo" [ngModel]="f().activo" (ngModelChange)="poner('activo', $event)" /></label>
          @if (errores()['general']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] }}</div></div> }
          <div class="acciones">
            <button class="btn" type="submit" [disabled]="guardando()"><app-icono nombre="save" [tam]="15" />Guardar</button>
            @if (f().id) { <button class="btn fantasma" type="button" (click)="nuevo()">Cancelar</button> }
          </div>
        </form>
      </section>
    </div>
  `,
})
export class ModelosExpediente {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly catalogos = inject(CatalogosService);
  protected readonly modelos = signal<ModeloExpediente[]>([]);
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly niveles = signal<ElementoCatalogo[]>([]);
  protected readonly series = signal<OpcionSerie[]>([]);
  protected readonly f = signal<Form>({ ...VACIO });
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly guardando = signal(false);
  private readonly nombresTipo = computed(() => new Map(this.tipos().map((t) => [t.codigo, t.nombre])));

  constructor() {
    void this.cargar();
    void this.catalogos.lista('tipo_documental').then((t) => this.tipos.set(t));
    void this.catalogos.lista('nivel_acceso').then((n) => this.niveles.set(n));
    void inject(SeriesService).lista().then((s) => this.series.set(s)).catch(() => undefined);
  }

  private async cargar(): Promise<void> {
    this.modelos.set(await firstValueFrom(this.http.get<ModeloExpediente[]>('/api/modelos-expediente?todos=true')).catch(() => []));
  }

  protected obligatorios(m: ModeloExpediente): number { return m.requisitos.filter((r) => r.obligatorio).length; }

  protected resumen(m: ModeloExpediente): string {
    return m.requisitos.map((r) => r.nombre + (r.obligatorio ? '' : ' (opcional)')).join(' · ');
  }

  protected poner<K extends keyof Form>(k: K, v: Form[K]): void { this.f.update((f) => ({ ...f, [k]: v })); }

  protected requisito<K extends keyof Requisito>(i: number, k: K, v: Requisito[K]): void {
    this.f.update((f) => ({ ...f, requisitos: f.requisitos.map((r, j) => (j === i ? { ...r, [k]: v } : r)) }));
    // Si no tiene nombre, el del tipo documental elegido.
    if (k === 'tipoDocumental' && !this.f().requisitos[i]!.nombre) this.requisito(i, 'nombre', this.nombresTipo().get(v as string) ?? '');
  }

  protected agregar(): void { this.f.update((f) => ({ ...f, requisitos: [...f.requisitos, { nombre: '', tipoDocumental: '', obligatorio: true }] })); }
  protected quitar(i: number): void { this.f.update((f) => ({ ...f, requisitos: f.requisitos.filter((_, j) => j !== i) })); }
  protected nuevo(): void { this.f.set({ ...VACIO, requisitos: [] }); this.errores.set({}); }

  protected editar(m: ModeloExpediente): void {
    this.errores.set({});
    this.f.set({ id: m.id, nombre: m.nombre, descripcion: m.descripcion ?? '', serie: m.serie ?? '', nivelAcceso: m.nivelAcceso,
      requisitos: m.requisitos.map((r) => ({ ...r })), activo: m.activo });
  }

  protected async guardar(): Promise<void> {
    const f = this.f();
    const cuerpo = { nombre: f.nombre, descripcion: f.descripcion || null, serie: f.serie || null, nivelAcceso: f.nivelAcceso,
      requisitos: f.requisitos.filter((r) => r.nombre.trim() || r.tipoDocumental), activo: f.activo };
    this.guardando.set(true);
    try {
      if (f.id) await firstValueFrom(this.http.put(`/api/modelos-expediente/${f.id}`, cuerpo));
      else await firstValueFrom(this.http.post('/api/modelos-expediente', cuerpo));
      this.avisos.ok(`Modelo «${f.nombre.trim()}» guardado.`);
      this.nuevo();
      await this.cargar();
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
    } finally {
      this.guardando.set(false);
    }
  }

  protected async borrar(m: ModeloExpediente): Promise<void> {
    const texto = m.expedientes ? `«${m.nombre}» lo usan ${m.expedientes} expedientes: se desactiva (no se ofrece más) y ellos conservan su lista. ¿Continuar?` : `¿Borrar el modelo «${m.nombre}»?`;
    if (!await preguntar(texto)) return;
    try {
      await firstValueFrom(this.http.delete(`/api/modelos-expediente/${m.id}`));
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e, 'No se pudo borrar.'));
    }
  }
}
