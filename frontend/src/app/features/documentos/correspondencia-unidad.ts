import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { CatalogosService } from '@core/documentos';
import { CalendarioService } from '@core/calendario.service';
import { CorrespondenciaUnidad as Estado } from '@core/archivo';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';

/** Fecha local en AAAA-MM-DD, sumando días. */
export function diaMas(dias: number, desde = new Date()): string {
  const d = new Date(desde.getFullYear(), desde.getMonth(), desde.getDate() + dias);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

/**
 * Correspondencia en la unidad (jefatura y personal administrativo): acuse de recibo de lo que llega a la unidad y asignación
 * a un funcionario con indicación y fecha límite. El funcionario recibe un correo, lo ve en su bandeja y en el inicio, y
 * recibe recordatorios hasta atenderlo.
 */
@Component({
  selector: 'app-correspondencia-unidad',
  imports: [FormsModule, Icono, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .acuse { display: flex; align-items: center; gap: .6rem; padding: .7rem .8rem; border-radius: 10px; background: var(--fondo-suave, #f5f7fb); margin-bottom: .8rem; }
    .acuse.ok { background: color-mix(in srgb, var(--ok, #127a4a) 9%, transparent); }
    .acuse .txt { flex: 1; display: grid; gap: .1rem; }
    .acuse small { color: var(--tenue, #5b6478); }
    .form-asig { display: grid; grid-template-columns: minmax(0, 1fr); gap: .7rem; padding: .9rem; border: 1px solid var(--borde, #e2e6ef); border-radius: 12px; margin-top: .6rem; }
    .plazos { display: flex; flex-wrap: wrap; gap: .35rem; margin-top: .35rem; }
    .plazos button { font: inherit; font-size: .78rem; padding: .2rem .55rem; border-radius: 999px; border: 1px solid var(--borde, #d8dde8); background: transparent; cursor: pointer; }
    .plazos button[aria-pressed='true'] { background: var(--primario, #1e4fd8); border-color: var(--primario, #1e4fd8); color: #fff; }
    .acciones-asig { display: flex; gap: .5rem; justify-content: flex-end; }
    .asignaciones { margin-top: .4rem; }
    .vacio-asig { font-size: .85rem; color: var(--tenue, #5b6478); margin: .2rem 0 .4rem; }
  `,
  template: `
    @if (estado(); as e) {
      @if (e.llega || e.propia) {
        <section class="tarjeta" aria-labelledby="tit-corr-unidad">
          <div class="tarjeta-cab">
            <h2 id="tit-corr-unidad">Correspondencia en {{ e.unidad }} @if (e.suplencia) { <span class="pastilla oro">En suplencia de {{ e.suplencia }}</span> }</h2>
            <p>{{ e.llega ? 'Llegó a su unidad. Dé el acuse de recibo y asígnelo a quien deba atenderlo.' : 'Documento de su unidad. Puede asignarlo a un funcionario para su atención.' }}</p>
          </div>

          @if (e.llega) {
            @if (e.acuse; as a) {
              <div class="acuse ok"><app-icono nombre="circle-check" />
                <span class="txt"><b>Acuse de recibido</b><small>{{ a.usuario }} · {{ a.fecha | fecha }}</small></span></div>
            } @else {
              <div class="acuse"><app-icono nombre="inbox" />
                <span class="txt"><b>Sin acuse de recibido</b><small>Confirme que la unidad recibió el documento.</small></span>
                <button class="btn chico" type="button" [disabled]="enviando()" (click)="acusar()"><app-icono nombre="check" [tam]="14" />Dar acuse de recibido</button></div>
            }
          }

          <h3 class="pequeno" style="margin:.2rem 0">Asignaciones</h3>
          <ul class="lista asignaciones">
            @for (x of e.asignaciones; track x.id) {
              <li>
                <span class="ico-c" [class.ok]="x.estado === 'Atendida'" [class.error]="x.vencida"><app-icono [nombre]="x.estado === 'Atendida' ? 'circle-check' : x.estado === 'Devuelta' ? 'undo-2' : 'user-check'" /></span>
                <span class="txt"><b>{{ x.usuarioDestino }}
                  @if (x.estado === 'Pendiente') { <span class="pastilla info">Sin leer</span> }
                  @if (x.estado === 'Recibida') { <span class="pastilla">En atención</span> }
                  @if (x.estado === 'Atendida') { <span class="pastilla ok">Atendida</span> }
                  @if (x.estado === 'Devuelta') { <span class="pastilla oro">Devuelta</span> }
                  @if (x.vencida) { <span class="pastilla error">Vencida</span> }</b>
                  <small>Asignó {{ x.enviadoPor }} {{ x.creadoEn | fecha }}@if (x.fechaLimite) { · fecha límite {{ x.fechaLimite | fecha: false }} }</small>
                  @if (x.instruccion) { <small>«{{ x.instruccion }}»</small> }
                  @if (x.respuesta) { <small><b>{{ x.estado === 'Devuelta' ? 'Motivo' : 'Respuesta' }}:</b> {{ x.respuesta }}</small> }</span>
              </li>
            } @empty { <li class="vacio-asig">Aún no se ha asignado a nadie.</li> }
          </ul>

          @if (e.puedeAsignar) {
            @if (!abierto()) {
              <button class="btn sec" type="button" (click)="abrir()"><app-icono nombre="user-plus" [tam]="16" />Asignar a un funcionario</button>
            } @else {
              <form class="form-asig" (ngSubmit)="asignar()" novalidate>
                <label class="campo"><span>Funcionario <em>*</em></span>
                  <select name="usuario" [ngModel]="usuarioId()" (ngModelChange)="usuarioId.set($event)" [attr.aria-invalid]="!!errores()['usuarioId']">
                    <option value="">Elija a quién asignarlo…</option>
                    @for (f of e.funcionarios; track f.id) { <option [value]="f.id">{{ f.nombre }}@if (f.cargo) { — {{ f.cargo }} } · {{ carga(f) }}</option> }
                  </select>
                  @if (errores()['usuarioId']) { <small class="error-campo">{{ errores()['usuarioId'] }}</small> }
                  @if (sinRestringidos()) { <small class="error-campo">Esta persona no tiene permiso para documentos restringidos.</small> }
                </label>
                <label class="campo"><span>Indicaciones <em>*</em></span>
                  <textarea name="instruccion" rows="3" maxlength="1000" placeholder="Qué debe hacer: responder, emitir criterio, archivar…" [ngModel]="instruccion()" (ngModelChange)="instruccion.set($event)" [attr.aria-invalid]="!!errores()['instruccion']"></textarea>
                  @if (errores()['instruccion']) { <small class="error-campo">{{ errores()['instruccion'] }}</small> }
                </label>
                <div class="campo"><span id="et-asig-limite">Fecha límite <em>*</em></span>
                  <input aria-labelledby="et-asig-limite" type="date" name="limite" [min]="hoy" [ngModel]="limite()" (ngModelChange)="limite.set($event)" [attr.aria-invalid]="!!errores()['fechaLimite']" />
                  <div class="plazos" role="group" aria-label="Plazos frecuentes">
                    @if (plazoTipo(); as pt) { <button type="button" [attr.aria-pressed]="limite() === dia(pt.dias)" (click)="limite.set(dia(pt.dias))" title="Plazo del tipo documental">{{ pt.texto }}</button> }
                    @for (p of plazos; track p.dias) { <button type="button" [attr.aria-pressed]="limite() === dia(p.dias)" (click)="limite.set(dia(p.dias))">{{ p.texto }}</button> }
                  </div>
                  @if (calendario.habiles()) { <small class="ayuda">Plazos en días hábiles: sin fines de semana ni feriados.</small> }
                  @if (calendario.inhabil(limite())) { <small class="ayuda">Ese día no es hábil.</small> }
                  @if (errores()['fechaLimite']) { <small class="error-campo">{{ errores()['fechaLimite'] }}</small> }
                </div>
                <p class="pequeno tenue" style="margin:0">Le llegará un correo con la indicación y el plazo, lo verá en su bandeja y en el inicio, y recibirá recordatorios hasta atenderlo.</p>
                @if (error()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
                <div class="acciones-asig">
                  <button class="btn sec" type="button" (click)="abierto.set(false)">Cancelar</button>
                  <button class="btn" type="submit" [disabled]="enviando() || !listo()"><app-icono nombre="send" [tam]="16" />Asignar</button>
                </div>
              </form>
            }
          }
        </section>
      }
    }
  `,
})
export class CorrespondenciaUnidad {
  readonly documentoId = input.required<string>();
  readonly nivelAcceso = input<string>('');
  /** Para proponer la fecha límite según el plazo del tipo documental. */
  readonly tipoDocumental = input<string | null | undefined>(null);
  private readonly catalogos = inject(CatalogosService);
  protected readonly plazoTipo = signal<{ dias: number; texto: string } | null>(null);
  /** Avisa a la ficha para recargar la distribución y el historial. */
  readonly cambio = output<void>();

  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);

  /** Carga actual de la persona, para repartir con criterio. */
  protected carga(f: { abiertos?: number; vencidos?: number }): string {
    const a = f.abiertos ?? 0;
    return a === 0 ? 'sin trámites' : `${a} abierto${a === 1 ? '' : 's'}${f.vencidos ? `, ${f.vencidos} vencido${f.vencidos === 1 ? '' : 's'}` : ''}`;
  }

  protected readonly estado = signal<Estado | null>(null);
  protected readonly abierto = signal(false);
  protected readonly usuarioId = signal('');
  protected readonly instruccion = signal('');
  protected readonly limite = signal('');
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly error = signal('');
  protected readonly enviando = signal(false);
  protected readonly hoy = diaMas(0);
  protected readonly calendario = inject(CalendarioService);
  /** Fecha límite a n días, hábiles si la organización cuenta así. */
  protected readonly dia = (n: number) => this.calendario.mas(n);
  protected readonly plazos = [{ dias: 1, texto: '1 día' }, { dias: 3, texto: '3 días' }, { dias: 5, texto: '5 días' }, { dias: 10, texto: '10 días' }, { dias: 15, texto: '15 días' }];

  protected readonly sinRestringidos = computed(() =>
    this.nivelAcceso() === 'RES' && !!this.usuarioId() && this.estado()?.funcionarios.find((f) => f.id === this.usuarioId())?.restringidos === false);
  protected readonly listo = computed(() => !!this.usuarioId() && this.instruccion().trim().length >= 5 && !!this.limite() && !this.sinRestringidos());

  constructor() {
    void this.calendario.cargar();
    effect(() => void this.cargar(this.documentoId()));
  }

  async cargar(id = this.documentoId()): Promise<void> {
    this.estado.set(await firstValueFrom(this.http.get<Estado>(`/api/documentos/${id}/unidad`)).catch(() => null));
  }

  protected abrir(): void {
    this.usuarioId.set('');
    this.instruccion.set('');
    this.limite.set(diaMas(3));
    void this.catalogos.lista('tipo_documental').then((l) => {
      const t = l.find((x) => x.codigo === this.tipoDocumental());
      this.plazoTipo.set(t?.plazoDias ? { dias: t.plazoDias, texto: `${t.nombre}: ${t.plazoDias} día${t.plazoDias === 1 ? '' : 's'}` } : null);
      if (t?.plazoDias) this.limite.set(this.dia(t.plazoDias));
    }).catch(() => undefined);
    this.errores.set({});
    this.error.set('');
    this.abierto.set(true);
  }

  protected async acusar(): Promise<void> {
    this.enviando.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/documentos/${this.documentoId()}/unidad/acuse`, {}));
      this.avisos.ok('Acuse de recibido registrado.');
      await this.cargar();
      this.cambio.emit();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async asignar(): Promise<void> {
    if (!this.listo()) return;
    this.enviando.set(true);
    this.errores.set({});
    this.error.set('');
    try {
      await firstValueFrom(this.http.post(`/api/documentos/${this.documentoId()}/unidad/asignaciones`,
        { usuarioId: this.usuarioId(), instruccion: this.instruccion().trim(), fechaLimite: this.limite() }));
      const nombre = this.estado()?.funcionarios.find((f) => f.id === this.usuarioId())?.nombre ?? 'el funcionario';
      this.avisos.ok(`Asignado a ${nombre}. Le llegará el aviso con la indicación y el plazo.`);
      this.abierto.set(false);
      await this.cargar();
      this.cambio.emit();
    } catch (e) {
      this.errores.set(erroresCampo(e));
      if (!Object.keys(this.errores()).length) this.error.set(mensajeError(e));
    } finally {
      this.enviando.set(false);
    }
  }
}
