import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FuentesService } from '@core/fuentes';
import type { ElementoCatalogo } from '@core/modelos';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { NOMBRE_NIVEL, NivelPermiso } from '@shared/compartir';
import { FuenteSel, OpcionSel, Selector } from '@shared/selector';

import { preguntar } from '@shared/pregunta';
type TipoSujeto = 'Usuario' | 'Unidad' | 'Rol';
interface Regla {
  id: string; sujetoTipo: TipoSujeto; sujetoId: string; sujeto: string; detalle: string | null; tipoDocumental: string; tipoNombre: string;
  unidadDocumentoId: string | null; unidadDocumento: string | null; nivel: NivelPermiso; venceEn: string | null; vencida: boolean; motivo: string | null;
  otorgadoPor: string | null; creadoEn: string; documentos: number;
}
interface Sujeto { tipo: TipoSujeto; id: string; nombre: string; detalle: string | null; }

const ICONO_SUJETO: Record<TipoSujeto, string> = { Usuario: 'circle-user', Unidad: 'building-2', Rol: 'shield-check' };
const NIVELES: NivelPermiso[] = ['Ver', 'Descargar', 'Editar', 'Administrar'];

/**
 * Accesos por tipo documental: dar a personas, unidades o roles acceso a todos los documentos de un tipo
 * (por ejemplo, los oficios de una unidad), sin tener que compartirlos uno por uno.
 */
@Component({
  selector: 'app-accesos-tipo',
  imports: [FormsModule, Icono, Selector, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (!tipoFijo()) {
    <div class="pagina-cab">
      <div>
        <div class="ceja">Seguridad y cumplimiento</div>
        <h1>Accesos por tipo documental</h1>
        <p>Dé acceso a todos los documentos de un tipo (por ejemplo, los oficios de una unidad) a una persona, una unidad o un rol, sin compartirlos uno por uno.
          Aplica a los documentos que ya existen y a los que se registren o emitan después.</p>
      </div>
    </div>

    }
    <section class="tarjeta">
      <div class="tarjeta-cab"><div><h2>Nuevo acceso</h2>
        <p>Cada funcionario ve siempre lo de su unidad, lo que registró y lo que le distribuyeron; esto le suma lo que indique aquí.</p></div></div>
      <div class="rejilla-campos">
        <label class="campo"><span>A quién <em>*</em></span>
          <app-selector multiple [fuente]="fuenteSujetos" placeholder="Persona, unidad o rol; puede elegir varios"
            [ngModel]="elegidos()" (ngModelChange)="elegidos.set($event)" [invalido]="!!errores()['sujetoId']" /></label>
        @if (!tipoFijo()) {
        <label class="campo"><span>Tipo documental <em>*</em></span>
          <app-selector [opciones]="opcionesTipos()" placeholder="Elija el tipo" [ngModel]="tipo()" (ngModelChange)="tipo.set($event ?? '')"
            [invalido]="!!errores()['tipoDocumental']" /></label>
        }
        <label class="campo"><span>De la unidad</span>
          <app-selector [fuente]="fuenteUnidades" placeholder="Todas las unidades" [ngModel]="unidad()" (ngModelChange)="unidad.set($event ?? '')" /></label>
        <label class="campo"><span>Nivel</span>
          <select [ngModel]="nivel()" (ngModelChange)="nivel.set($event)">
            @for (n of niveles; track n) { <option [value]="n">{{ nombre(n) }}</option> }</select></label>
        <label class="campo"><span>Vence (opcional)</span><input type="date" [ngModel]="vence()" (ngModelChange)="vence.set($event)" /></label>
        <label class="campo"><span>Motivo</span><input maxlength="500" [ngModel]="motivo()" (ngModelChange)="motivo.set($event)" placeholder="Por qué necesita este acceso" /></label>
      </div>
      <div class="aviso-banda info pequeno" style="margin:.75rem 0"><app-icono nombre="info" /><div>
        Los documentos <b>restringidos</b> siguen exigiendo el permiso «Ver restringidos», y si en un documento se negó el acceso a alguien, la negación gana.</div></div>
      @if (error()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
      <button class="btn" type="button" (click)="agregar()" [disabled]="!elegidos().length || !tipo() || enviando()">
        <app-icono nombre="key-round" [tam]="16" />Dar acceso</button>
    </section>

    <section class="tarjeta" style="margin-top:1rem">
      <div class="tarjeta-cab"><div><h2>Accesos vigentes</h2></div>
        <label class="campo" style="min-width:16rem"><span class="sr">Filtrar</span>
          <input type="search" placeholder="Filtrar por persona, tipo o unidad" [ngModel]="filtro()" (ngModelChange)="filtro.set($event)" /></label></div>
      @if (cargando()) { <p class="tenue">Cargando…</p> }
      @else if (!visibles().length) { <p class="tenue">{{ filtro().trim() ? 'Nada coincide con el filtro.' : tipoFijo() ? 'Este tipo todavía no tiene accesos especiales: cada quien ve lo de su unidad, lo que registró y lo que le distribuyeron.' : 'Todavía no hay accesos por tipo documental.' }}</p> }
      @else {
        <div class="tabla-envoltura">
          <table class="tabla densa">
            <thead><tr><th>Quién</th><th>Documentos</th><th>Nivel</th><th class="ocultar-movil">Vence</th><th class="ocultar-movil">Otorgado</th><th><span class="sr">Acciones</span></th></tr></thead>
            <tbody>
              @for (r of visibles(); track r.id) {
                <tr [class.tenue]="r.vencida">
                  <td><app-icono [nombre]="icono(r.sujetoTipo)" [tam]="14" /> <b>{{ r.sujeto }}</b>@if (r.detalle) { <br /><small class="tenue">{{ r.detalle }}</small> }</td>
                  <td>{{ r.tipoNombre }} · {{ r.unidadDocumento ?? 'todas las unidades' }}<br /><small class="tenue">{{ r.documentos }} documento{{ r.documentos === 1 ? '' : 's' }} hoy</small></td>
                  <td><span [class]="clase(r.nivel)">{{ nombre(r.nivel) }}</span></td>
                  <td class="ocultar-movil">@if (r.venceEn) { {{ r.venceEn | fecha }} @if (r.vencida) { <small class="tenue">(vencido)</small> } } @else { <span class="tenue">Sin vencimiento</span> }</td>
                  <td class="ocultar-movil"><small>{{ r.otorgadoPor ?? '—' }}<br /><span class="tenue">{{ r.creadoEn | fecha }}</span>@if (r.motivo) { <br /><span class="tenue">{{ r.motivo }}</span> }</small></td>
                  <td><button class="btn fantasma chico" type="button" (click)="quitar(r)" [attr.aria-label]="'Quitar el acceso de ' + r.sujeto"><app-icono nombre="trash-2" [tam]="14" /></button></td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
    </section>
  `,
})
export class AccesosTipo {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly fuentes = inject(FuentesService);

  /** Dentro de la ficha de un tipo documental: solo los accesos de ese tipo, sin elegirlo. */
  readonly tipoFijo = input<string | null>(null);
  protected readonly niveles = NIVELES;
  protected readonly reglas = signal<Regla[]>([]);
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly cargando = signal(true);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly errores = signal<Record<string, string>>({});

  protected readonly elegidos = signal<string[]>([]);
  protected readonly tipo = signal('');
  protected readonly unidad = signal('');
  protected readonly nivel = signal<NivelPermiso>('Descargar');
  protected readonly vence = signal('');
  protected readonly motivo = signal('');
  protected readonly filtro = signal('');

  protected readonly opcionesTipos = computed<OpcionSel[]>(() =>
    this.tipos().filter((t) => t.activo).map((t) => ({ id: t.codigo, codigo: t.codigo, etiqueta: t.nombre, icono: 'file-text' })));
  protected readonly fuenteUnidades = this.fuentes.unidades();
  private readonly nombres = new Map<string, string>();
  protected readonly fuenteSujetos: FuenteSel = {
    buscar: async (t) => (await firstValueFrom(this.http.get<Sujeto[]>('/api/accesos/sujetos', { params: { texto: t } }))).map((x): OpcionSel => {
      this.nombres.set(`${x.tipo}:${x.id}`, x.nombre);
      return { id: `${x.tipo}:${x.id}`, etiqueta: x.nombre, detalle: x.detalle, icono: ICONO_SUJETO[x.tipo] };
    }),
    espera: 250,
  };

  protected readonly visibles = computed(() => {
    const f = this.filtro().trim().toLowerCase();
    const fijo = this.tipoFijo();
    const base = fijo ? this.reglas().filter((r) => r.tipoDocumental === fijo) : this.reglas();
    if (!f) return base;
    return base.filter((r) => [r.sujeto, r.detalle, r.tipoNombre, r.tipoDocumental, r.unidadDocumento ?? 'todas'].some((x) => x?.toLowerCase().includes(f)));
  });

  constructor() {
    effect(() => { const t = this.tipoFijo(); if (t) this.tipo.set(t); });
    void this.cargar();
    void firstValueFrom(this.http.get<ElementoCatalogo[]>('/api/catalogos/tipo_documental')).then((l) => this.tipos.set(l)).catch(() => null);
  }

  protected nombre = (n: NivelPermiso) => NOMBRE_NIVEL[n];
  protected icono = (t: TipoSujeto) => ICONO_SUJETO[t];
  protected clase = (n: NivelPermiso) => 'pastilla ' + (n === 'Administrar' ? 'oro' : n === 'Editar' ? 'info' : 'ok');

  private async cargar(): Promise<void> {
    try {
      this.reglas.set(await firstValueFrom(this.http.get<Regla[]>('/api/accesos/por-tipo')));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.cargando.set(false);
    }
  }

  protected async agregar(): Promise<void> {
    const ids = this.elegidos();
    if (!ids.length || !this.tipo()) return;
    this.enviando.set(true);
    this.error.set('');
    this.errores.set({});
    const venceEn = this.vence() ? new Date(`${this.vence()}T23:59:59`).toISOString() : null;
    const fallidos: string[] = [];
    const mensajes: string[] = [];
    for (const v of ids) {
      const [sujetoTipo, sujetoId] = v.split(':') as [TipoSujeto, string];
      try {
        await firstValueFrom(this.http.post('/api/accesos/por-tipo', {
          sujetoTipo, sujetoId, tipoDocumental: this.tipo(), unidadDocumentoId: this.unidad() || null, nivel: this.nivel(), venceEn,
          motivo: this.motivo().trim() || null,
        }));
      } catch (e) {
        fallidos.push(v);
        const campos = erroresCampo(e);
        this.errores.update((x) => ({ ...x, ...campos }));
        mensajes.push(`${this.nombres.get(v) ?? v}: ${Object.values(campos)[0] ?? mensajeError(e)}`);
      }
    }
    this.enviando.set(false);
    const bien = ids.length - fallidos.length;
    if (bien) {
      this.avisos.ok(bien === 1 ? 'Acceso otorgado.' : `${bien} accesos otorgados.`);
      this.motivo.set(''); this.vence.set('');
    }
    this.elegidos.set(fallidos);
    if (mensajes.length) this.error.set(mensajes.join(' · '));
    await this.cargar();
  }

  protected async quitar(r: Regla): Promise<void> {
    if (!await preguntar(`¿Quitar el acceso de ${r.sujeto} a ${r.tipoNombre} (${r.unidadDocumento ?? 'todas las unidades'})?`)) return;
    try {
      await firstValueFrom(this.http.delete(`/api/accesos/por-tipo/${r.id}`));
      this.avisos.ok('Acceso quitado.');
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }
}
