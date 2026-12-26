import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { SuplenciasService, diaCorto } from '@core/suplencias.service';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { FuenteSel, OpcionSel, Selector } from '@shared/selector';

import { preguntar } from '@shared/pregunta';
export interface Suplencia {
  id: string; titularId: string; titular: string; unidadTitular: string | null; suplenteId: string; suplente: string; desde: string; hasta: string;
  jefatura: boolean; motivo: string; estado: 'vigente' | 'programada' | 'finalizada' | 'terminada'; creadaPor: string | null; creadaEn: string;
  revocadaEn: string | null; revocadaPor: string | null; puedeTerminar: boolean; firma?: boolean;
}
interface Sugerencia { id: string; reasignables: number; jefaturaAvisada?: boolean; titularId: string; suplenteId: string; mismaUnidad: boolean; titular: string; suplente: string; }
interface Persona { id: string; nombre: string; cargo: string | null; unidad: string | null; }

/** Fecha local en formato yyyy-mm-dd, sumando días. */
export function diaLocal(dias = 0, base = new Date()): string {
  const d = new Date(base.getFullYear(), base.getMonth(), base.getDate() + dias);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}


const ESTADOS: Record<Suplencia['estado'], { texto: string; clase: string }> = {
  vigente: { texto: 'Vigente', clase: 'ok' }, programada: { texto: 'Programada', clase: 'info' },
  finalizada: { texto: 'Finalizada', clase: '' }, terminada: { texto: 'Terminada antes', clase: 'aviso' },
};

/**
 * Suplencias: quien se ausenta deja a otra persona atendiendo su bandeja (y, si la tiene, la jefatura de su unidad) durante el periodo.
 * La registra la propia persona o un administrador de usuarios; titular, suplente o administración la pueden terminar antes.
 */
@Component({
  selector: 'app-suplencias',
  imports: [FormsModule, RouterLink, Icono, FechaPipe, Vacio, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .disposicion { display: grid; grid-template-columns: minmax(0, 1fr) minmax(300px, 380px); gap: 1.2rem; align-items: start; }
    @media (max-width: 1050px) { .disposicion { grid-template-columns: minmax(0, 1fr); } }
    .atiende { display: flex; gap: .8rem; align-items: center; padding: .9rem 1rem; border-radius: 12px; margin-bottom: 1.2rem;
      background: color-mix(in srgb, var(--primario, #1e4fd8) 8%, var(--blanco, #fff)); border: 1px solid color-mix(in srgb, var(--primario, #1e4fd8) 25%, transparent); }
    .atiende .txt { flex: 1; min-width: 0; }
    .atiende p { margin: .15rem 0 0; font-size: .86rem; }
    .fechas { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: .7rem; }
    .form { display: grid; gap: .8rem; }
    .flecha { color: var(--tenue, #5b6478); font-weight: 400; }
    .lista li .txt small { display: block; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Mi trabajo</div><h1>Suplencias</h1>
        <p>Si va a ausentarse, deje a alguien atendiendo su bandeja durante ese periodo. Lo que haga quedará a su nombre, «en suplencia de» usted. Si incluye la firma, su suplente firma lo que espere la suya con su propio certificado, «en suplencia de» usted.</p></div>
    </div>

    @for (a of servicio.atiende(); track a.delegacionId) {
      <div class="atiende" role="status">
        <app-icono nombre="user-check" [tam]="22" />
        <div class="txt"><b>Hoy atiende la bandeja de {{ a.titular }}</b>
          <p>Hasta el {{ corto(a.hasta) }}{{ a.unidad ? ' · con la jefatura de ' + a.unidad : '' }}. Sus pendientes aparecen en su bandeja marcados «En suplencia».</p></div>
        <a class="btn sec chico" routerLink="/bandeja"><app-icono nombre="inbox" [tam]="14" />Ir a la bandeja</a>
      </div>
    }

    @if (sugerencia(); as g) {
      <div class="atiende" role="status">
        <app-icono nombre="arrow-right-left" [tam]="22" />
        <div class="txt"><b>{{ g.titular }} tiene {{ g.reasignables }} trámite(s) asignado(s) sin atender</b>
          <p>Durante la suplencia, {{ g.suplente }} los verá en su bandeja. Si la ausencia es larga o prefiere que pasen a otra persona, puede reasignarlos.@if (g.mismaUnidad) { Lo que reasigne a {{ g.suplente }} y siga abierto volverá a {{ g.titular }} al terminar la suplencia. }</p></div>
        <a class="btn sec chico" routerLink="/reasignar" [queryParams]="{ de: g.titularId, a: g.mismaUnidad ? g.suplenteId : null, suplencia: g.mismaUnidad ? g.id : null }"><app-icono nombre="arrow-right-left" [tam]="14" />Reasignar</a>
        <button class="btn fantasma chico" type="button" (click)="sugerencia.set(null)" aria-label="Cerrar sugerencia"><app-icono nombre="x" [tam]="14" /></button>
      </div>
    }

    <div class="disposicion">
      <section class="tarjeta">
        <div class="tarjeta-cab">
          <div class="pestanas" role="group" aria-label="Filtrar suplencias">
            <button type="button" [attr.aria-pressed]="!historial()" (click)="historial.set(false)">Vigentes y programadas</button>
            <button type="button" [attr.aria-pressed]="historial()" (click)="historial.set(true)">Historial</button>
          </div>
          @if (servicio.administra()) {
            <label class="casilla pequeno"><input type="checkbox" [ngModel]="todas()" (ngModelChange)="todas.set($event)" /> De todas las personas</label>
          }
        </div>
        <ul class="lista" [class.cargando]="cargando()" [attr.aria-busy]="cargando()">
          @for (s of lista(); track s.id) {
            <li>
              <span class="ico-c"><app-icono nombre="user-check" /></span>
              <span class="txt">
                <b>{{ s.titular }} <span class="flecha">· suplente:</span> {{ s.suplente }}
                  <span class="pastilla {{ estado(s).clase }}">{{ estado(s).texto }}</span>
                  @if (s.jefatura) { <span class="pastilla oro">Con jefatura{{ s.unidadTitular ? ' de ' + s.unidadTitular : '' }}</span> }
                  @if (s.firma) { <span class="pastilla info">Con firma</span> }</b>
                <small>Del {{ corto(s.desde) }} al {{ corto(s.hasta) }} · {{ s.motivo }}</small>
                <small class="tenue">Registrada@if (s.creadaPor) { por {{ s.creadaPor }} } {{ s.creadaEn | fecha }}@if (s.revocadaEn) { · terminada@if (s.revocadaPor) { por {{ s.revocadaPor }} } {{ s.revocadaEn | fecha }} }</small>
              </span>
              @if (s.puedeTerminar) {
                <span class="fila-btn" style="align-self:center">
                  <button class="btn fantasma chico" type="button" [disabled]="enviando()" (click)="terminar(s)"><app-icono nombre="x" [tam]="14" />Terminar</button>
                </span>
              }
            </li>
          } @empty {
            <app-vacio icono="user-check" [titulo]="historial() ? 'Sin suplencias anteriores' : 'Sin suplencias vigentes ni programadas'"
              texto="Cuando registre una, o alguien le asigne la suya, aparecerá aquí." />
          }
        </ul>
      </section>

      <section class="tarjeta" aria-labelledby="tit-nueva">
        <div class="tarjeta-cab"><h2 id="tit-nueva">Registrar una suplencia</h2><p>Quien le supla recibirá un aviso por correo.</p></div>
        <form class="form" (ngSubmit)="registrar()">
          @if (servicio.administra()) {
            <label class="casilla"><input type="checkbox" name="otra" [ngModel]="paraOtra()" (ngModelChange)="paraOtra.set($event); titular.set('')" /> Para otra persona (administración)</label>
            @if (paraOtra()) {
              <label class="campo"><span>Persona que se ausenta <em>*</em></span>
                <app-selector name="titular" [fuente]="fuentePersonas" placeholder="Nombre o usuario" [ngModel]="titular()" (ngModelChange)="titular.set($event ?? '')"
                  [invalido]="!!errores()['titularId']" />
                @if (errores()['titularId']) { <small class="error-campo">{{ errores()['titularId'] }}</small> }</label>
            }
          }
          <label class="campo"><span>Suplente <em>*</em></span>
            <app-selector name="suplente" [fuente]="fuentePersonas" placeholder="Nombre o usuario" [ngModel]="suplente()" (ngModelChange)="suplente.set($event ?? '')"
              [invalido]="!!errores()['suplenteId']" />
            @if (errores()['suplenteId']) { <small class="error-campo">{{ errores()['suplenteId'] }}</small> }</label>
          <div class="fechas">
            <label class="campo"><span>Desde <em>*</em></span>
              <input type="date" name="desde" [min]="hoy" [ngModel]="desde()" (ngModelChange)="desde.set($event)" [attr.aria-invalid]="!!errores()['desde']" />
              @if (errores()['desde']) { <small class="error-campo">{{ errores()['desde'] }}</small> }</label>
            <label class="campo"><span>Hasta <em>*</em></span>
              <input type="date" name="hasta" [min]="desde() || hoy" [ngModel]="hasta()" (ngModelChange)="hasta.set($event)" [attr.aria-invalid]="!!errores()['hasta']" />
              @if (errores()['hasta']) { <small class="error-campo">{{ errores()['hasta'] }}</small> }</label>
          </div>
          <label class="campo"><span>Motivo <em>*</em></span>
            <input type="text" name="motivo" maxlength="300" placeholder="Vacaciones, incapacidad, capacitación…" [ngModel]="motivo()" (ngModelChange)="motivo.set($event)"
              [attr.aria-invalid]="!!errores()['motivo']" />
            @if (errores()['motivo']) { <small class="error-campo">{{ errores()['motivo'] }}</small> }</label>
          @if (paraOtra() || servicio.tieneJefatura()) {
            <label class="casilla"><input type="checkbox" name="jefatura" [ngModel]="jefatura()" (ngModelChange)="jefatura.set($event)" />
              Incluir la jefatura de {{ paraOtra() ? 'su unidad' : (servicio.unidad() ?? 'su unidad') }}</label>
            <small class="tenue pequeno" style="margin-top:-.5rem">El suplente dará el acuse y asignará lo que llegue a la unidad.</small>
            @if (errores()['jefatura']) { <small class="error-campo">{{ errores()['jefatura'] }}</small> }
          }
          @if (paraOtra() || sesion.tiene('documentos.firmar')) {
            <label class="casilla"><input type="checkbox" name="firma" [ngModel]="firma()" (ngModelChange)="firma.set($event)" />
              Incluir la firma de documentos</label>
            <small class="tenue pequeno" style="margin-top:-.5rem">El suplente podrá aprobar, firmar o devolver lo que espere la firma del titular, con su propia firma y «en suplencia de». No podrá corregir el texto.</small>
            @if (errores()['firma']) { <small class="error-campo">{{ errores()['firma'] }}</small> }
          }
          @if (error()) { <p class="error-campo" role="alert">{{ error() }}</p> }
          <button class="btn" type="submit" [disabled]="enviando() || !listo()"><app-icono nombre="check" [tam]="16" />Registrar suplencia</button>
        </form>
      </section>
    </div>
  `,
})
export class Suplencias {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly servicio = inject(SuplenciasService);
  protected readonly sesion = inject(SesionService);
  protected readonly corto = diaCorto;
  protected readonly hoy = diaLocal(0);

  protected readonly lista = signal<Suplencia[]>([]);
  protected readonly cargando = signal(false);
  protected readonly historial = signal(false);
  protected readonly todas = signal(false);
  protected readonly paraOtra = signal(false);
  protected readonly titular = signal('');
  protected readonly suplente = signal('');
  protected readonly desde = signal(diaLocal(0));
  protected readonly hasta = signal(diaLocal(7));
  protected readonly motivo = signal('');
  protected readonly jefatura = signal(false);
  protected readonly firma = signal(false);
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly error = signal('');
  protected readonly enviando = signal(false);

  protected readonly listo = computed(() => !!this.suplente() && (!this.paraOtra() || !!this.titular()) && !!this.desde() && !!this.hasta()
    && this.hasta() >= this.desde() && this.motivo().trim().length >= 3);
  protected readonly estado = (s: Suplencia) => ESTADOS[s.estado];

  protected readonly fuentePersonas: FuenteSel = {
    minimo: 2,
    buscar: async (t) => (await firstValueFrom(this.http.get<Persona[]>('/api/suplencias/personas', { params: { q: t } })))
      .map((p): OpcionSel => ({ id: p.id, etiqueta: p.nombre, detalle: [p.cargo, p.unidad].filter(Boolean).join(' · ') || null, icono: 'user' })),
  };

  constructor() {
    effect(() => void this.cargar(this.historial(), this.todas()));
  }

  private async cargar(historial = this.historial(), todas = this.todas()): Promise<void> {
    this.cargando.set(true);
    try {
      const params: Record<string, string> = { alcance: todas ? 'todas' : 'mias', historial: String(historial) };
      this.lista.set(await firstValueFrom(this.http.get<Suplencia[]>('/api/suplencias', { params })));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.cargando.set(false);
    }
  }

  /** Tras registrar: trámites del titular que la jefatura podría reasignar. */
  protected readonly sugerencia = signal<Sugerencia | null>(null);

  protected async registrar(): Promise<void> {
    if (!this.listo()) return;
    this.enviando.set(true);
    this.errores.set({});
    this.error.set('');
    try {
      const r = await firstValueFrom(this.http.post<Sugerencia>('/api/suplencias', {
        titularId: this.paraOtra() ? this.titular() : null, suplenteId: this.suplente(), desde: this.desde(), hasta: this.hasta(),
        jefatura: this.jefatura(), firma: this.firma(), motivo: this.motivo().trim(),
      }));
      this.avisos.ok('Suplencia registrada. Se avisó por correo a quien le suplirá.');
      this.sugerencia.set(r?.reasignables ? r : null);
      if (r?.jefaturaAvisada) this.avisos.ok(`${r.titular} tiene trámites asignados sin atender: se avisó a la jefatura de su unidad por si prefiere reasignarlos.`);
      this.suplente.set(''); this.titular.set(''); this.motivo.set(''); this.jefatura.set(false); this.firma.set(false);
      await this.cargar();
      void this.servicio.recargar();
    } catch (e) {
      const campos = erroresCampo(e);
      this.errores.set(campos);
      if (!Object.keys(campos).length) this.error.set(mensajeError(e));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async terminar(s: Suplencia): Promise<void> {
    if (!await preguntar(`¿Terminar la suplencia de ${s.titular} a cargo de ${s.suplente}? ${s.suplente} dejará de ver la bandeja de ${s.titular} de inmediato.`)) return;
    this.enviando.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/suplencias/${s.id}/terminar`, {}));
      this.avisos.ok('Suplencia terminada.');
      await this.cargar();
      void this.servicio.recargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.enviando.set(false);
    }
  }
}
