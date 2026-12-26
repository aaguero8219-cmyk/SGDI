import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DomSanitizer, SafeHtml } from '@angular/platform-browser';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';

import { preguntar } from '@shared/pregunta';
interface Variable { codigo: string; descripcion: string; ejemplo: string; }
export interface PlantillaNotificacion {
  tipo: string; nombre: string; descripcion: string; categoria: string; categoriaNombre: string; color: string; correoObligatorio: boolean;
  titulo: string; mensaje: string | null; tituloPredeterminado: string; mensajePredeterminado: string; personalizada: boolean;
  modificadoEn: string | null; modificadoPor: string | null; variables: Variable[];
}
interface VistaPrevia { titulo: string; mensaje: string | null; html: string; }

const sinTildes = (t: string) => t.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();

/** Variables que usa un texto y que la plantilla no admite. */
export function variablesDesconocidas(texto: string, validas: string[]): string[] {
  return [...new Set([...texto.matchAll(/\{([a-z_]+)\}/g)].map((m) => m[1]).filter((v) => !validas.includes(v)))];
}

/**
 * Plantillas de notificación: una por cada aviso del sistema (campana y correo). Se edita el título y el mensaje con variables,
 * se ve el resultado con datos de ejemplo y se puede volver a la predeterminada.
 */
@Component({
  selector: 'app-plantillas-notificacion',
  imports: [FormsModule, Icono, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .disposicion { display: grid; grid-template-columns: minmax(260px, 340px) minmax(0, 1fr); gap: 1.2rem; align-items: start; }
    @media (max-width: 1000px) { .disposicion { grid-template-columns: minmax(0, 1fr); } }
    .lista-tipos { max-height: calc(100vh - 260px); overflow: auto; padding: .3rem; }
    .grupo { font-size: .72rem; font-weight: 700; letter-spacing: .05em; text-transform: uppercase; color: var(--tenue, #5b6478); margin: .9rem .5rem .3rem; display: flex; align-items: center; gap: .4rem; }
    .grupo i { width: 8px; height: 8px; border-radius: 3px; display: inline-block; }
    .tipo { display: grid; gap: .1rem; width: 100%; text-align: left; border: 0; background: transparent; padding: .5rem .6rem; border-radius: 9px; cursor: pointer; font: inherit; color: inherit; }
    .tipo:hover { background: var(--fondo-suave, #f3f5fa); }
    .tipo[aria-current='true'] { background: color-mix(in srgb, var(--primario, #1e4fd8) 10%, transparent); }
    .tipo b { font-size: .88rem; display: flex; gap: .35rem; align-items: center; }
    .tipo small { color: var(--tenue, #5b6478); font-size: .76rem; }
    .editor { display: grid; gap: 1rem; }
    .chips { display: flex; flex-wrap: wrap; gap: .35rem; }
    .chips button { font: inherit; font-size: .76rem; padding: .2rem .55rem; border-radius: 999px; border: 1px dashed var(--borde, #cfd6e4); background: transparent; cursor: pointer; font-family: var(--mono, ui-monospace, monospace); }
    .chips button:hover { border-style: solid; background: var(--fondo-suave, #f3f5fa); }
    .campana { display: flex; gap: .7rem; padding: .9rem 1rem; border: 1px solid var(--borde, #e2e6ef); border-radius: 12px; background: #fff; }
    .campana .punto { width: 10px; height: 10px; border-radius: 50%; margin-top: .35rem; flex: none; }
    .campana b { display: block; }
    .campana p { margin: .2rem 0 0; font-size: .88rem; color: var(--tenue, #5b6478); }
    iframe { width: 100%; height: 520px; border: 1px solid var(--borde, #e2e6ef); border-radius: 12px; background: #eef2f9; }
    .acciones-plantilla { display: flex; flex-wrap: wrap; gap: .5rem; justify-content: flex-end; }
    .predet { font-size: .8rem; color: var(--tenue, #5b6478); background: var(--fondo-suave, #f5f7fb); padding: .5rem .7rem; border-radius: 8px; font-family: var(--mono, ui-monospace, monospace); white-space: pre-wrap; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Administración</div><h1>Plantillas de notificación</h1>
        <p>El texto de cada aviso que envía el sistema, en la campana y por correo. Personalícelo con variables; si no, rige la plantilla predeterminada.</p></div>
    </div>

    <div class="disposicion">
      <section class="tarjeta" aria-label="Tipos de aviso">
        <label class="campo"><span>Buscar</span>
          <input type="search" placeholder="Nombre o código del aviso" [ngModel]="buscar()" (ngModelChange)="buscar.set($event)" /></label>
        <label class="casilla pequeno" style="margin-top:.5rem"><input type="checkbox" [ngModel]="soloPropias()" (ngModelChange)="soloPropias.set($event)" /> Solo las personalizadas ({{ propias() }})</label>
        <nav class="lista-tipos" aria-label="Avisos">
          @for (g of grupos(); track g.categoria) {
            <div class="grupo"><i [style.background]="g.color"></i>{{ g.nombre }}</div>
            @for (p of g.plantillas; track p.tipo) {
              <button type="button" class="tipo" [attr.aria-current]="sel()?.tipo === p.tipo" (click)="elegir(p)">
                <b>{{ p.nombre }} @if (p.personalizada) { <span class="pastilla oro">Personalizada</span> }</b>
                <small class="mono">{{ p.tipo }}</small>
              </button>
            }
          } @empty { <p class="tenue pequeno" style="padding:.6rem">Ningún aviso coincide.</p> }
        </nav>
      </section>

      @if (sel(); as p) {
        <div class="editor">
          <section class="tarjeta">
            <div class="tarjeta-cab">
              <h2>{{ p.nombre }} @if (p.correoObligatorio) { <span class="pastilla info">Siempre por correo</span> }</h2>
              <p>{{ p.descripcion }}</p>
            </div>
            <label class="campo"><span>Título <em>*</em></span>
              <input #ti type="text" maxlength="300" [readonly]="!puedeEditar" [ngModel]="titulo()" (ngModelChange)="titulo.set($event)" (focus)="campo = 'titulo'; foco = ti"
                [attr.aria-invalid]="!!errores()['titulo'] || !!desconocidasTitulo().length" />
              @if (errores()['titulo']) { <small class="error-campo">{{ errores()['titulo'] }}</small> }
              @else if (desconocidasTitulo().length) { <small class="error-campo">Este aviso no tiene: {{ lista(desconocidasTitulo()) }}</small> }
            </label>
            <label class="campo" style="margin-top:.7rem"><span>Mensaje</span>
              <textarea #me rows="4" maxlength="1000" [readonly]="!puedeEditar" [ngModel]="mensaje()" (ngModelChange)="mensaje.set($event)" (focus)="campo = 'mensaje'; foco = me"
                [attr.aria-invalid]="!!errores()['mensaje'] || !!desconocidasMensaje().length"></textarea>
              @if (errores()['mensaje']) { <small class="error-campo">{{ errores()['mensaje'] }}</small> }
              @else if (desconocidasMensaje().length) { <small class="error-campo">Este aviso no tiene: {{ lista(desconocidasMensaje()) }}</small> }
            </label>
            <div style="margin-top:.8rem">
              <span class="pequeno"><b>Variables</b> · {{ puedeEditar ? 'clic para insertarla donde está el cursor' : 'disponibles en este aviso' }}</span>
              <div class="chips" style="margin-top:.35rem">
                @for (v of p.variables; track v.codigo) {
                  <button type="button" [title]="v.descripcion + ' · Ej.: ' + v.ejemplo" [disabled]="!puedeEditar" (click)="insertar(v.codigo)">{{ '{' + v.codigo + '}' }}</button>
                }
              </div>
            </div>
            @if (p.personalizada) {
              <p class="pequeno tenue" style="margin:.8rem 0 0">Personalizada@if (p.modificadoPor) { por {{ p.modificadoPor }} }@if (p.modificadoEn) { · {{ p.modificadoEn | fecha }} }. Predeterminada:</p>
              <div class="predet">{{ p.tituloPredeterminado }}@if (p.mensajePredeterminado) { <br />{{ p.mensajePredeterminado }} }</div>
            }
            @if (puedeEditar) {
              <div class="acciones-plantilla" style="margin-top:1rem">
                @if (p.personalizada) { <button class="btn fantasma" type="button" [disabled]="guardando()" (click)="restaurar()"><app-icono nombre="rotate-ccw" [tam]="16" />Restaurar predeterminada</button> }
                @if (cambiada()) { <button class="btn sec" type="button" (click)="elegir(p)">Descartar cambios</button> }
                <button class="btn" type="button" [disabled]="guardando() || !cambiada() || !valida()" (click)="guardar()"><app-icono nombre="check" [tam]="16" />Guardar plantilla</button>
              </div>
            }
          </section>

          <section class="tarjeta">
            <div class="tarjeta-cab"><h2>Vista previa</h2><p>Con datos de ejemplo. Así llega a la campana y al correo.</p></div>
            @if (previa(); as v) {
              <div class="campana" aria-label="Aviso en la campana">
                <span class="punto" [style.background]="p.color"></span>
                <div><b>{{ v.titulo }}</b>@if (v.mensaje) { <p>{{ v.mensaje }}</p> }</div>
              </div>
              <iframe style="margin-top:1rem" title="Vista previa del correo" sandbox="" [srcdoc]="seguro(v.html)"></iframe>
            } @else if (errorPrevia()) { <p class="tenue pequeno">{{ errorPrevia() }}</p> }
          </section>
        </div>
      }
    </div>
  `,
})
export class PlantillasNotificacion {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly sanitizer = inject(DomSanitizer);
  protected readonly puedeEditar = inject(SesionService).tiene('parametros.gestionar');
  /** El HTML lo arma el servidor con el texto ya codificado y se muestra en un iframe aislado (sin scripts). */
  protected readonly seguro = (html: string): SafeHtml => this.sanitizer.bypassSecurityTrustHtml(html);

  protected readonly todas = signal<PlantillaNotificacion[]>([]);
  protected readonly sel = signal<PlantillaNotificacion | null>(null);
  protected readonly buscar = signal('');
  protected readonly soloPropias = signal(false);
  protected readonly titulo = signal('');
  protected readonly mensaje = signal('');
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly guardando = signal(false);
  protected readonly previa = signal<VistaPrevia | null>(null);
  protected readonly errorPrevia = signal('');
  protected campo: 'titulo' | 'mensaje' = 'titulo';
  protected foco: HTMLInputElement | HTMLTextAreaElement | null = null;

  protected readonly propias = computed(() => this.todas().filter((p) => p.personalizada).length);
  protected readonly grupos = computed(() => {
    const q = sinTildes(this.buscar().trim());
    const lista = this.todas().filter((p) => (!this.soloPropias() || p.personalizada)
      && (!q || sinTildes(`${p.nombre} ${p.tipo} ${p.descripcion} ${p.categoriaNombre}`).includes(q)));
    const mapa = new Map<string, { categoria: string; nombre: string; color: string; plantillas: PlantillaNotificacion[] }>();
    for (const p of lista) {
      if (!mapa.has(p.categoria)) mapa.set(p.categoria, { categoria: p.categoria, nombre: p.categoriaNombre, color: p.color, plantillas: [] });
      mapa.get(p.categoria)!.plantillas.push(p);
    }
    return [...mapa.values()];
  });
  private readonly validas = computed(() => this.sel()?.variables.map((v) => v.codigo) ?? []);
  protected readonly desconocidasTitulo = computed(() => variablesDesconocidas(this.titulo(), this.validas()));
  protected readonly desconocidasMensaje = computed(() => variablesDesconocidas(this.mensaje(), this.validas()));
  protected readonly cambiada = computed(() => !!this.sel() && (this.titulo() !== this.sel()!.titulo || this.mensaje() !== (this.sel()!.mensaje ?? '')));
  protected readonly valida = computed(() => !!this.titulo().trim() && !this.desconocidasTitulo().length && !this.desconocidasMensaje().length);
  protected readonly lista = (v: string[]) => v.map((x) => `{${x}}`).join(', ');

  constructor() {
    void this.cargar();
    let espera: ReturnType<typeof setTimeout> | undefined;
    effect(() => {
      const p = this.sel(); const t = this.titulo(); const m = this.mensaje(); const ok = this.valida();
      clearTimeout(espera);
      if (!p || !ok) return;
      espera = setTimeout(() => void this.verPrevia(p.tipo, t, m), 350);
    });
    inject(DestroyRef).onDestroy(() => clearTimeout(espera));
  }

  private async cargar(tipo?: string): Promise<void> {
    try {
      const lista = await firstValueFrom(this.http.get<PlantillaNotificacion[]>('/api/plantillas-notificacion'));
      this.todas.set(lista);
      const elegida = lista.find((p) => p.tipo === (tipo ?? this.sel()?.tipo)) ?? lista[0];
      if (elegida) this.elegir(elegida);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected elegir(p: PlantillaNotificacion): void {
    this.sel.set(p);
    this.titulo.set(p.titulo);
    this.mensaje.set(p.mensaje ?? '');
    this.errores.set({});
  }

  protected insertar(codigo: string): void {
    const marca = `{${codigo}}`;
    const el = this.foco;
    const destino = this.campo === 'titulo' ? this.titulo : this.mensaje;
    const actual = destino();
    const ini = el?.selectionStart ?? actual.length;
    const fin = el?.selectionEnd ?? actual.length;
    destino.set(actual.slice(0, ini) + marca + actual.slice(fin));
    queueMicrotask(() => { el?.focus(); el?.setSelectionRange(ini + marca.length, ini + marca.length); });
  }

  private async verPrevia(tipo: string, titulo: string, mensaje: string): Promise<void> {
    try {
      this.previa.set(await firstValueFrom(this.http.post<VistaPrevia>(`/api/plantillas-notificacion/${tipo}/vista-previa`, { titulo, mensaje })));
      this.errorPrevia.set('');
    } catch (e) {
      this.previa.set(null);
      this.errorPrevia.set(mensajeError(e));
    }
  }

  protected async guardar(): Promise<void> {
    const p = this.sel();
    if (!p) return;
    this.guardando.set(true);
    this.errores.set({});
    try {
      await firstValueFrom(this.http.put(`/api/plantillas-notificacion/${p.tipo}`, { titulo: this.titulo(), mensaje: this.mensaje() }));
      this.avisos.ok('Plantilla guardada. Los próximos avisos de este tipo la usarán.');
      await this.cargar(p.tipo);
    } catch (e) {
      this.errores.set(erroresCampo(e));
      if (!Object.keys(this.errores()).length) this.avisos.error(mensajeError(e));
    } finally {
      this.guardando.set(false);
    }
  }

  protected async restaurar(): Promise<void> {
    const p = this.sel();
    if (!p || !await preguntar(`¿Volver a la plantilla predeterminada de «${p.nombre}»? Se pierden los cambios hechos a este aviso.`, { aceptar: 'Restablecer' })) return;
    this.guardando.set(true);
    try {
      await firstValueFrom(this.http.delete(`/api/plantillas-notificacion/${p.tipo}`));
      this.avisos.ok('Se restauró la plantilla predeterminada.');
      await this.cargar(p.tipo);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.guardando.set(false);
    }
  }
}
