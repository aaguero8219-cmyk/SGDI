import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { Cajon, FechaPipe } from './comunes';
import { Icono } from './icono';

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
  imports: [FormsModule, Icono, Cajon, FechaPipe],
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
            @if (sujeto(); as s) {
              <div class="fila-btn" style="justify-content:space-between;padding:.5rem .7rem;border:1px solid var(--borde);border-radius:var(--r-md)">
                <span><app-icono [nombre]="icono(s.tipo)" [tam]="14" /> <b>{{ s.nombre }}</b> <small class="tenue">{{ s.detalle }}</small></span>
                <button class="btn fantasma chico" type="button" (click)="sujeto.set(null)">Cambiar</button></div>
            } @else {
              <label class="campo"><span>Persona, unidad o rol</span>
                <input type="search" placeholder="Escriba un nombre" [ngModel]="buscar()" (ngModelChange)="buscarSujetos($event)" /></label>
              @if (resultados().length) {
                <ul class="lista compacta resultados">
                  @for (r of resultados(); track r.tipo + r.id) {
                    <li class="con-boton"><button type="button" class="fila-boton" (click)="sujeto.set(r)">
                      <span class="ico-c"><app-icono [nombre]="icono(r.tipo)" /></span><span class="txt"><b>{{ r.nombre }}</b><small>{{ r.detalle }}</small></span></button></li>
                  }
                </ul>
              }
            }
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
            <button class="btn" [class.peligro]="negar()" type="button" (click)="agregar()" [disabled]="!sujeto() || enviando()">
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
  protected readonly buscar = signal('');
  protected readonly resultados = signal<Sujeto[]>([]);
  protected readonly sujeto = signal<Sujeto | null>(null);
  protected readonly nivel = signal<NivelPermiso>('Ver');
  protected readonly negar = signal(false);
  protected readonly vence = signal('');
  protected readonly motivo = signal('');
  protected readonly error = signal('');
  protected readonly enviando = signal(false);
  private espera: ReturnType<typeof setTimeout> | undefined;
  private readonly base = computed(() => `/api/${this.tipo()}/${this.id()}`);

  async abrir(): Promise<void> {
    this.abierto.set(true);
    this.limpiar();
    await this.cargar();
  }

  private limpiar(): void {
    this.sujeto.set(null); this.buscar.set(''); this.resultados.set([]); this.nivel.set('Ver'); this.negar.set(false); this.vence.set(''); this.motivo.set(''); this.error.set('');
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

  protected buscarSujetos(t: string): void {
    this.buscar.set(t);
    clearTimeout(this.espera);
    this.espera = setTimeout(async () => {
      this.resultados.set(t.trim().length < 2 ? [] : await firstValueFrom(this.http.get<Sujeto[]>('/api/accesos/sujetos', { params: { texto: t.trim() } })).catch(() => []));
    }, 250);
  }

  protected async agregar(): Promise<void> {
    const s = this.sujeto();
    if (!s) return;
    this.enviando.set(true);
    this.error.set('');
    try {
      const venceEn = this.vence() ? new Date(`${this.vence()}T23:59:59`).toISOString() : null;
      await firstValueFrom(this.http.post(`${this.base()}/accesos`, {
        sujetoTipo: s.tipo, sujetoId: s.id, nivel: this.negar() ? 'Ninguno' : this.nivel(), negado: this.negar(), venceEn, motivo: this.motivo().trim() || null,
      }));
      this.avisos.ok(this.negar() ? `Acceso negado a ${s.nombre}.` : `Compartido con ${s.nombre}.`);
      this.limpiar();
      await this.cargar();
      this.cambiado.emit();
    } catch (e) {
      const c = erroresCampo(e);
      this.error.set(Object.values(c)[0] ?? mensajeError(e));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async quitar(e: Entrada): Promise<void> {
    if (!confirm(`¿Quitar ${e.negado ? 'la negación' : 'el acceso'} de ${e.sujeto}?`)) return;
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
