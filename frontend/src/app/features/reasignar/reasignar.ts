import { HttpClient } from '@angular/common/http';
import { bajarArchivo } from '@core/archivo';
import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { CalendarioService } from '@core/calendario.service';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';

interface Funcionario { id: string; nombre: string; cargo: string | null; restringidos: boolean; abiertos: number; vencidos: number; }
interface Asignacion { id: string; documentoId: string; codigo: string; titulo: string | null; usuarioId: string; usuario: string; instruccion: string | null; fechaLimite: string | null; asignada: string; }
interface Datos { unidadId: string; unidad: string; suplencia: string | null; funcionarios: Funcionario[]; asignaciones: Asignacion[]; }
interface Resultado { reasignadas: number; omitidas: string[]; }

/**
 * Reasignar trámites (jefatura o su suplente): las asignaciones abiertas de una persona pasan a otra de la unidad, por ejemplo
 * por vacaciones o cambio de funciones. Conservan la indicación y la fecha límite, salvo que se indique una nueva.
 */
@Component({
  selector: 'app-reasignar',
  imports: [FormsModule, RouterLink, Icono, Vacio],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .barra { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: .8rem; margin-bottom: 1rem; }
    @media (max-width: 800px) { .barra { grid-template-columns: minmax(0, 1fr); } }
    .form { display: grid; grid-template-columns: minmax(0, 1fr) 190px; gap: .8rem; margin-top: 1rem; }
    .form .ancho { grid-column: 1 / -1; }
    .acciones { display: flex; gap: .6rem; align-items: center; justify-content: flex-end; grid-column: 1 / -1; }
    td.sel, th.sel { width: 2.2rem; }
    .vence { white-space: nowrap; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Mi trabajo</div><h1>Reasignar trámites</h1>
        <p>Pase a otra persona de la unidad los trámites que alguien tiene asignados, por ejemplo por vacaciones, incapacidad o cambio de funciones. Conservan la indicación y la fecha límite, salvo que indique una nueva. Ambas personas reciben aviso.</p></div>
    </div>

    @if (error()) { <p class="aviso-banda error" role="alert">{{ error() }}</p> }
    @if (datos(); as d) {
      @if (d.suplencia) { <p class="aviso-banda info" role="status">Actúa en suplencia de {{ d.suplencia }}, en la unidad {{ d.unidad }}.</p> }
      <section class="tarjeta">
        <div class="barra">
          <label class="campo"><span>Trámites de</span>
            <select name="de" [ngModel]="de()" (ngModelChange)="elegirDe($event)">
              <option value="">Toda la unidad ({{ d.asignaciones.length }})</option>
              @for (p of conTramites(); track p.id) { <option [value]="p.id">{{ p.nombre }} ({{ p.n }})</option> }
            </select></label>
          <label class="campo"><span>Pasar a <em>*</em></span>
            <select name="a" [ngModel]="a()" (ngModelChange)="a.set($event)" [attr.aria-invalid]="!!errores()['usuarioId']">
              <option value="">Elija a quién</option>
              @for (p of d.funcionarios; track p.id) { <option [value]="p.id" [disabled]="p.id === de()">{{ p.nombre }} · {{ p.abiertos ? p.abiertos + ' abiertos' + (p.vencidos ? ', ' + p.vencidos + ' vencidos' : '') : 'sin trámites' }}</option> }
            </select>
            @if (errores()['usuarioId']) { <small class="error-campo">{{ errores()['usuarioId'] }}</small> }</label>
        </div>

        @if (visibles().length) {
          <div class="tabla-envoltura"><table class="tabla">
            <caption class="sr">Asignaciones abiertas de la unidad {{ d.unidad }}</caption>
            <thead><tr>
              <th class="sel"><input type="checkbox" aria-label="Elegir todas" [checked]="todas()" (change)="elegirTodas($any($event.target).checked)" /></th>
              <th>Documento</th><th>A cargo de</th><th>Indicación</th><th>Fecha límite</th></tr></thead>
            <tbody>
              @for (x of visibles(); track x.id) {
                <tr>
                  <td class="sel"><input type="checkbox" [attr.aria-label]="'Elegir ' + x.codigo" [checked]="elegidas().has(x.id)" (change)="alternar(x.id)" /></td>
                  <td><a class="mono" [routerLink]="['/documentos', x.documentoId]">{{ x.codigo }}</a>@if (x.titulo) { <small class="tenue"> · {{ x.titulo }}</small> }</td>
                  <td>{{ x.usuario }}</td>
                  <td><small>{{ x.instruccion ?? '—' }}</small></td>
                  <td class="vence">@if (x.fechaLimite) { {{ corta(x.fechaLimite) }} @if (x.fechaLimite < hoy) { <span class="pastilla error">Vencido</span> } } @else { Sin fecha }</td>
                </tr>
              }
            </tbody>
          </table></div>

          <form class="form" (ngSubmit)="reasignar()">
            @if (suplenciaInicial() && a() === aInicial()) { <div class="aviso-banda info pequeno ancho"><app-icono nombre="user-check" /><div>Por la suplencia: lo que siga abierto volverá a la persona titular cuando termine.</div></div> }
            <label class="campo ancho"><span>Motivo <em>*</em></span>
              <input name="motivo" maxlength="500" placeholder="Por ejemplo: vacaciones del 16 al 30 de diciembre" [ngModel]="motivo()" (ngModelChange)="motivo.set($event)" [attr.aria-invalid]="!!errores()['motivo']" />
              @if (errores()['motivo']) { <small class="error-campo">{{ errores()['motivo'] }}</small> }</label>
            <label class="campo"><span>Nueva fecha límite (opcional)</span>
              <input type="date" name="limite" [min]="hoy" [ngModel]="limite()" (ngModelChange)="limite.set($event)" [attr.aria-invalid]="!!errores()['fechaLimite']" />
              @if (errores()['fechaLimite']) { <small class="error-campo">{{ errores()['fechaLimite'] }}</small> }
              @else if (calendario.inhabil(limite())) { <small class="ayuda">Ese día no es hábil.</small> }</label>
            <div class="campo"><span>&nbsp;</span><small class="tenue">Si la deja vacía, cada trámite conserva la suya.</small></div>
            <div class="acciones">
              <span class="tenue pequeno" aria-live="polite">{{ elegidas().size }} de {{ visibles().length }} elegidos</span>
              <button class="btn" type="submit" [disabled]="!listo() || enviando()"><app-icono nombre="arrow-right-left" [tam]="16" />Reasignar {{ elegidas().size || '' }}</button>
            </div>
          </form>
        } @else {
          <app-vacio icono="inbox" titulo="Sin asignaciones abiertas" [texto]="de() ? 'Esta persona no tiene trámites asignados por atender.' : 'Nadie en la unidad tiene trámites asignados por atender.'" />
        }
      </section>
      <section class="tarjeta" style="margin-top:1rem">
        <div class="tarjeta-cab"><div><h2>Carga de trabajo de la unidad</h2><small class="tenue">Trámites asignados abiertos por persona, hoy</small></div>
          <div class="barra" style="gap:.4rem">
            <select class="entrada compacta" name="periodoInf" [ngModel]="periodoInf()" (ngModelChange)="periodoInf.set($event)" aria-label="Período del informe">
              <option value="semana">Últimos 7 días</option><option value="mes">Mes anterior</option><option value="trimestre">Trimestre anterior</option>
            </select>
            <button class="btn sec chico" type="button" (click)="exportar('csv')" [disabled]="exportando()"><app-icono nombre="file-down" [tam]="14" />Excel</button>
            <button class="btn sec chico" type="button" (click)="exportar('pdf')" [disabled]="exportando()"><app-icono nombre="file-down" [tam]="14" />PDF</button>
          </div></div>
        <div class="tabla-envoltura"><table class="tabla">
          <caption class="sr">Carga de trabajo por persona en {{ d.unidad }}</caption>
          <thead><tr><th>Persona</th><th class="num">Abiertos</th><th class="num">Vencidos</th><th></th></tr></thead>
          <tbody>@for (p of porCarga(); track p.id) {
            <tr><td>{{ p.nombre }}@if (p.cargo) { <small class="tenue"> · {{ p.cargo }}</small> }</td><td class="num">{{ p.abiertos }}</td>
              <td class="num">@if (p.vencidos) { <span class="pastilla error">{{ p.vencidos }}</span> } @else { 0 }</td>
              <td>@if (p.abiertos) { <button class="btn fantasma chico" type="button" (click)="elegirDe(p.id)">Ver sus trámites</button> }</td></tr>
          }</tbody></table></div>
        <small class="tenue">El informe compara lo recibido, atendido y atendido en plazo con el período anterior de igual duración.</small>
      </section>
      @if (resultado(); as r) {
        <section class="tarjeta" role="status" style="margin-top:1rem">
          <p><b>{{ r.reasignadas }} trámite(s) reasignado(s).</b></p>
          @if (r.omitidas.length) { <p class="pequeno">No se reasignaron:</p><ul class="pequeno">@for (o of r.omitidas; track $index) { <li>{{ o }}</li> }</ul> }
        </section>
      }
    } @else if (!error()) { <p class="tenue">Cargando…</p> }
  `,
})
export class Reasignar {
  private readonly http = inject(HttpClient);
  /** Desde la sugerencia al registrar una suplencia: ?de=titular&a=suplente. */
  readonly deInicial = input<string | undefined>(undefined, { alias: 'de' });
  readonly aInicial = input<string | undefined>(undefined, { alias: 'a' });
  /** Suplencia que motiva la reasignación: al terminar, lo que siga abierto vuelve a la titular. */
  readonly suplenciaInicial = input<string | undefined>(undefined, { alias: 'suplencia' });
  private aplicado = false;
  protected readonly porCarga = computed(() => [...(this.datos()?.funcionarios ?? [])].sort((x, y) => y.vencidos - x.vencidos || y.abiertos - x.abiertos || x.nombre.localeCompare(y.nombre, 'es')));
  protected readonly periodoInf = signal<'semana' | 'mes' | 'trimestre'>('mes');
  protected readonly exportando = signal(false);

  /** Informe de la unidad (Excel o PDF) comparado con el período anterior. */
  protected async exportar(formato: 'csv' | 'pdf'): Promise<void> {
    const d = this.datos();
    if (!d) return;
    this.exportando.set(true);
    try { await bajarArchivo(this.http, `/api/tablero/gestion/unidades/${d.unidadId}/informe?periodo=${this.periodoInf()}&formato=${formato}`, `informe.${formato}`); }
    catch (e) { this.error.set(mensajeError(e)); } finally { this.exportando.set(false); }
  }

  protected readonly calendario = inject(CalendarioService);
  protected readonly datos = signal<Datos | null>(null);
  protected readonly de = signal('');
  protected readonly a = signal('');
  protected readonly motivo = signal('');
  protected readonly limite = signal('');
  protected readonly elegidas = signal<ReadonlySet<string>>(new Set());
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly error = signal('');
  protected readonly enviando = signal(false);
  protected readonly resultado = signal<Resultado | null>(null);
  protected readonly hoy = this.calendario.mas(0);

  protected readonly conTramites = computed(() => {
    const n = new Map<string, number>();
    for (const x of this.datos()?.asignaciones ?? []) n.set(x.usuarioId, (n.get(x.usuarioId) ?? 0) + 1);
    return (this.datos()?.funcionarios ?? []).filter((p) => n.has(p.id)).map((p) => ({ ...p, n: n.get(p.id)! }));
  });
  protected readonly visibles = computed(() => (this.datos()?.asignaciones ?? []).filter((x) => !this.de() || x.usuarioId === this.de()));
  protected readonly todas = computed(() => this.visibles().length > 0 && this.visibles().every((x) => this.elegidas().has(x.id)));
  protected readonly listo = computed(() => !!this.a() && this.elegidas().size > 0 && this.motivo().trim().length >= 5);

  constructor() {
    void this.calendario.cargar();
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      this.datos.set(await firstValueFrom(this.http.get<Datos>('/api/unidad/asignaciones')));
      if (!this.aplicado) {
        this.aplicado = true;
        const d = this.datos()!;
        if (this.deInicial() && d.asignaciones.some((x) => x.usuarioId === this.deInicial())) this.elegirDe(this.deInicial()!);
        if (this.aInicial() && this.aInicial() !== this.de() && d.funcionarios.some((f) => f.id === this.aInicial())) this.a.set(this.aInicial()!);
      }
    }
    catch (e) { this.error.set(mensajeError(e)); }
  }

  protected elegirDe(id: string): void {
    this.de.set(id);
    if (this.a() === id) this.a.set('');
    // Al elegir a una persona se proponen todos sus trámites.
    this.elegidas.set(new Set(id ? this.visibles().map((x) => x.id) : []));
  }
  protected alternar(id: string): void {
    const s = new Set(this.elegidas());
    if (s.has(id)) s.delete(id); else s.add(id);
    this.elegidas.set(s);
  }
  protected elegirTodas(si: boolean): void { this.elegidas.set(new Set(si ? this.visibles().map((x) => x.id) : [])); }
  protected corta(f: string): string { return new Date(`${f}T12:00:00`).toLocaleDateString('es-CR', { day: '2-digit', month: '2-digit', year: 'numeric' }); }

  protected async reasignar(): Promise<void> {
    if (!this.listo() || this.enviando()) return;
    this.enviando.set(true); this.errores.set({}); this.error.set(''); this.resultado.set(null);
    try {
      const ids = this.visibles().filter((x) => this.elegidas().has(x.id)).map((x) => x.id);
      const r = await firstValueFrom(this.http.post<Resultado>(`/api/unidad/asignaciones/reasignar?unidadId=${this.datos()!.unidadId}`,
        { ids, usuarioId: this.a(), fechaLimite: this.limite() || null, motivo: this.motivo().trim(),
          suplenciaId: this.suplenciaInicial() && this.a() === this.aInicial() ? this.suplenciaInicial() : null }));
      this.resultado.set(r);
      this.elegidas.set(new Set()); this.motivo.set(''); this.limite.set(''); this.de.set(''); this.a.set('');
      await this.cargar();
    } catch (e) {
      const campos = erroresCampo(e);
      if (Object.keys(campos).length) this.errores.set(campos); else this.error.set(mensajeError(e));
    } finally { this.enviando.set(false); }
  }
}
