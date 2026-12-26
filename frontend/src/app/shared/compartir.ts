import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { Cajon, FechaPipe } from './comunes';
import { Icono } from './icono';
import { FuenteSel, OpcionSel, Selector } from './selector';

import { preguntar } from './pregunta';
export type NivelPermiso = 'Ninguno' | 'Ver' | 'Descargar' | 'Editar' | 'Administrar';
type TipoSujeto = 'Usuario' | 'Unidad' | 'Rol';
interface Entrada {
  id: string; sujetoTipo: TipoSujeto; sujetoId: string; sujeto: string; detalle: string | null; nivel: NivelPermiso; negado: boolean; venceEn: string | null;
  vencido: boolean; motivo: string | null; otorgadoPor: string | null; creadoEn: string; heredado: boolean;
}
interface Accesos {
  miNivel: NivelPermiso; puedeAdministrar: boolean; heredaPermisos: boolean | null; expediente: string | null;
  reglas: { quien: string; nivel: NivelPermiso; explicacion: string }[]; entradas: Entrada[];
}
interface Sujeto { tipo: TipoSujeto; id: string; nombre: string; detalle: string | null; }

export const ORDEN_NIVEL: Record<NivelPermiso, number> = { Ninguno: 0, Ver: 1, Descargar: 2, Editar: 3, Administrar: 4 };
export const NOMBRE_NIVEL: Record<NivelPermiso, string> = { Ninguno: 'Sin acceso', Ver: 'Ver', Descargar: 'Ver y descargar', Editar: 'Editar', Administrar: 'Administrar' };
/** ¿El nivel alcanza para la acción? */
export function alcanza(tiene: NivelPermiso | undefined | null, requiere: NivelPermiso): boolean {
  return ORDEN_NIVEL[tiene ?? 'Ninguno'] >= ORDEN_NIVEL[requiere];
}

const ICONO_SUJETO: Record<TipoSujeto, string> = { Usuario: 'circle-user', Unidad: 'building-2', Rol: 'shield-check' };

/**
 * Panel «Compartir» de un documento o expediente: quién tiene acceso por reglas y por permisos explícitos, y (con nivel
 * Administrar) compartir, negar, quitar accesos y decidir la herencia del expediente.
 */
@Component({
  selector: 'app-compartir',
  imports: [FormsModule, Icono, Cajon, FechaPipe, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-cajon [abierto]="abierto()" titulo="Quién tiene acceso" [ceja]="codigo()" (cerrar)="abierto.set(false)">
      @if (datos(); as d) {
        <p class="pequeno tenue" style="margin-bottom:1rem">Su nivel: <b>{{ nombre(d.miNivel) }}</b>.
          @if (!d.puedeAdministrar) { Solo quien administra puede cambiar los accesos. }</p>

        @if (d.heredaPermisos !== null && d.expediente) {
          <label class="interruptor" style="justify-content:flex-start;flex-direction:row-reverse;gap:12px;margin-bottom:1rem">
            <span style="display:grid">Heredar los permisos del expediente <span class="mono">{{ d.expediente }}</span>
              <small class="tenue">Si lo desactiva, solo aplican los permisos de este documento.</small></span>
            <input type="checkbox" [checked]="d.heredaPermisos" [disabled]="!d.puedeAdministrar" (change)="herencia($any($event.target).checked)" />
          </label>
        }

        <h3 class="sub">Por reglas</h3>
        <ul class="lista compacta" style="margin-bottom:1.1rem">
          @for (r of d.reglas; track $index) {
            <li><span class="txt"><b>{{ r.quien }}</b><small>{{ r.explicacion }}</small></span><span class="pastilla" [class]="'pastilla ' + clase(r.nivel)">{{ nombre(r.nivel) }}</span></li>
          }
        </ul>

        <h3 class="sub">Permisos explícitos</h3>
        <ul class="lista compacta" style="margin-bottom:1.1rem">
          @for (e of d.entradas; track e.id) {
            <li [style.opacity]="e.vencido ? .5 : 1">
              <span class="ico-c" [class.error]="e.negado"><app-icono [nombre]="icono(e.sujetoTipo)" /></span>
              <span class="txt"><b>{{ e.sujeto }}</b>
                <small>{{ e.detalle }}@if (e.heredado) { · heredado del expediente }@if (e.venceEn) { · {{ e.vencido ? 'venció' : 'vence' }} {{ e.venceEn | fecha }} }</small>
                @if (e.motivo) { <small>«{{ e.motivo }}» — {{ e.otorgadoPor }}</small> }</span>
              @if (e.negado) { <span class="pastilla error"><app-icono nombre="circle-x" [tam]="12" />Negado</span> }
              @else { <span class="pastilla" [class]="'pastilla ' + clase(e.nivel)">{{ nombre(e.nivel) }}</span> }
              @if (d.puedeAdministrar && !e.heredado) {
                <button class="btn fantasma chico" type="button" (click)="quitar(e)" [attr.aria-label]="'Quitar el acceso de ' + e.sujeto"><app-icono nombre="trash-2" [tam]="14" /></button> }
            </li>
          } @empty { <li class="tenue pequeno">Ninguno: aplican solo las reglas.</li> }
        </ul>

        @if (d.puedeAdministrar) {
          <h3 class="sub">Agregar</h3>
          <div class="pila" style="gap:10px">
            <label class="campo"><span>Personas, unidades o roles</span>
              <app-selector multiple [fuente]="fuenteSujetos" placeholder="Busque por nombre o correo; elija uno o varios"
                [ngModel]="elegidos()" (ngModelChange)="elegidos.set($event)" /></label>
            <div class="seg" role="group" aria-label="Tipo de acceso">
              <button type="button" [attr.aria-pressed]="!negar()" (click)="negar.set(false)">Dar acceso</button>
              <button type="button" [attr.aria-pressed]="negar()" (click)="negar.set(true)">Negar acceso</button>
            </div>
            <div class="rejilla-campos">
              @if (!negar()) {
                <label class="campo"><span>Nivel</span>
                  <select [ngModel]="nivel()" (ngModelChange)="nivel.set($event)">
                    @for (n of niveles; track n) { <option [value]="n">{{ nombre(n) }}</option> }</select></label>
              }
              <label class="campo"><span>Vence (opcional)</span><input type="date" [ngModel]="vence()" (ngModelChange)="vence.set($event)" /></label>
            </div>
            <label class="campo"><span>Motivo</span><input maxlength="500" [ngModel]="motivo()" (ngModelChange)="motivo.set($event)" placeholder="Para qué se comparte o por qué se niega" /></label>
            @if (negar()) { <div class="aviso-banda aviso pequeno"><app-icono nombre="triangle-alert" /><div>La negación quita todo acceso aunque su rol, su unidad o un préstamo se lo dieran.</div></div> }
            @if (error()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
            <button class="btn" [class.peligro]="negar()" type="button" (click)="agregar()" [disabled]="!elegidos().length || enviando()">
              <app-icono [nombre]="negar() ? 'circle-x' : 'user-plus'" [tam]="16" />{{ negar() ? 'Negar acceso' : 'Compartir' }}</button>
          </div>
        }
      } @else { <p class="tenue">Cargando…</p> }
    </app-cajon>
  `,
})
export class Compartir {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  readonly tipo = input.required<'documentos' | 'expedientes'>();
  readonly id = input.required<string>();
  readonly codigo = input('');
  readonly cambiado = output<void>();
  protected readonly niveles: NivelPermiso[] = ['Ver', 'Descargar', 'Editar', 'Administrar'];
  protected readonly abierto = signal(false);
  protected readonly datos = signal<Accesos | null>(null);
  protected readonly nivel = signal<NivelPermiso>('Ver');
  protected readonly negar = signal(false);
  protected readonly vence = signal('');
  protected readonly motivo = signal('');
  protected readonly error = signal('');
  protected readonly enviando = signal(false);
  private readonly base = computed(() => `/api/${this.tipo()}/${this.id()}`);

  async abrir(): Promise<void> {
    this.abierto.set(true);
    this.limpiar();
    await this.cargar();
  }

  private limpiar(): void {
    this.elegidos.set([]); this.nivel.set('Ver'); this.negar.set(false); this.vence.set(''); this.motivo.set(''); this.error.set('');
  }

  private async cargar(): Promise<void> {
    try {
      this.datos.set(await firstValueFrom(this.http.get<Accesos>(`${this.base()}/accesos`)));
    } catch (e) {
      this.abierto.set(false);
      this.avisos.error(mensajeError(e));
    }
  }

  protected nombre = (n: NivelPermiso) => NOMBRE_NIVEL[n];
  protected icono = (t: TipoSujeto) => ICONO_SUJETO[t];
  protected clase = (n: NivelPermiso) => (n === 'Administrar' ? 'oro' : n === 'Editar' ? 'info' : n === 'Ninguno' ? 'error' : 'ok');

  /** Valor de cada opción: «Tipo:id», para distinguir personas, unidades y roles. */
  protected readonly elegidos = signal<string[]>([]);
  private readonly nombres = new Map<string, string>();
  protected readonly fuenteSujetos: FuenteSel = {
    buscar: async (t) => (await firstValueFrom(this.http.get<Sujeto[]>('/api/accesos/sujetos', { params: { texto: t } }))).map((x): OpcionSel => {
      this.nombres.set(`${x.tipo}:${x.id}`, x.nombre);
      return { id: `${x.tipo}:${x.id}`, etiqueta: x.nombre, detalle: x.detalle, icono: ICONO_SUJETO[x.tipo] };
    }),
    espera: 250,
  };

  protected async agregar(): Promise<void> {
    const ids = this.elegidos();
    if (!ids.length) return;
    this.enviando.set(true);
    this.error.set('');
    const venceEn = this.vence() ? new Date(`${this.vence()}T23:59:59`).toISOString() : null;
    const fallidos: string[] = [];
    const errores: string[] = [];
    for (const v of ids) {
      const [tipo, id] = v.split(':') as [TipoSujeto, string];
      try {
        await firstValueFrom(this.http.post(`${this.base()}/accesos`, {
          sujetoTipo: tipo, sujetoId: id, nivel: this.negar() ? 'Ninguno' : this.nivel(), negado: this.negar(), venceEn, motivo: this.motivo().trim() || null,
        }));
      } catch (e) {
        fallidos.push(v);
        errores.push(`${this.nombres.get(v) ?? v}: ${Object.values(erroresCampo(e))[0] ?? mensajeError(e)}`);
      }
    }
    const hechos = ids.filter((v) => !fallidos.includes(v)).map((v) => this.nombres.get(v) ?? v);
    if (hechos.length) this.avisos.ok(this.negar() ? `Acceso negado a ${hechos.join(', ')}.` : `Compartido con ${hechos.join(', ')}.`);
    if (fallidos.length) { this.elegidos.set(fallidos); this.error.set(errores.join(' · ')); } else this.limpiar();
    this.enviando.set(false);
    await this.cargar();
    if (hechos.length) this.cambiado.emit();
  }

  protected async quitar(e: Entrada): Promise<void> {
    if (!await preguntar(`¿Quitar ${e.negado ? 'la negación' : 'el acceso'} de ${e.sujeto}?`)) return;
    try {
      await firstValueFrom(this.http.delete(`${this.base()}/accesos/${e.id}`));
      await this.cargar();
      this.cambiado.emit();
    } catch (err) {
      this.avisos.error(mensajeError(err));
    }
  }

  protected async herencia(hereda: boolean): Promise<void> {
    try {
      await firstValueFrom(this.http.put(`${this.base()}/herencia`, { hereda }));
      this.avisos.ok(hereda ? 'Vuelve a heredar los permisos del expediente.' : 'Ya no hereda los permisos del expediente.');
      await this.cargar();
      this.cambiado.emit();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }
}
