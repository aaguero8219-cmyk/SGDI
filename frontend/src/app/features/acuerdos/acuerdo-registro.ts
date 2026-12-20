import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { Icono } from '@shared/icono';
import { Selector } from '@shared/selector';
import { NIVELES, NOMBRE_TIPO, Organo, Sesion, TIPOS, Tema, TipoAcuerdo, fuentePersonas } from './modelo';

/** Registro manual de un acuerdo. El número (ÓRGANO-ARTÍCULO-SESIÓN-AÑO) lo calcula el servidor. */
@Component({
  selector: 'app-acuerdo-registro',
  imports: [FormsModule, RouterLink, Icono, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .ar-form { display: grid; gap: 1rem; max-width: 62rem; }
        .opciones-si-no label { white-space: normal; }
    .vista-num { font-family: var(--mono, monospace); font-weight: 600; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja"><a routerLink="/acuerdos">Control de acuerdos</a></div><h1>Registrar acuerdo</h1>
        <p>Los acuerdos ordinarios quedan pendientes de firmeza hasta que se apruebe el acta; los definitivamente aprobados se comunican de inmediato al responsable.</p></div>
    </div>
    @if (!organos().length && cargado()) {
      <div class="aviso-banda" role="status"><app-icono nombre="info" /><div>No es Secretaría de ningún órgano. Pida a administración que la incluya en «Órganos colegiados».</div></div>
    }
    <form class="ar-form" (submit)="$event.preventDefault(); guardar()" novalidate>
      <section class="tarjeta">
        <div class="tarjeta-cab"><h2>Sesión</h2></div>
        <div class="rejilla r-3">
          <label class="campo"><span>Órgano</span>
            <select name="organo" [ngModel]="organo()" (ngModelChange)="elegirOrgano($event)" required>
              <option value="" disabled>Elija…</option>
              @for (o of organos(); track o.id) { <option [value]="o.id">{{ o.codigo }} · {{ o.nombre }}</option> }
            </select>@if (err()['organoId']; as e) { <small class="error-campo">{{ e }}</small> }</label>
          <label class="campo"><span>Sesión</span>
            <select name="sesion" [ngModel]="sesion()" (ngModelChange)="sesion.set($event)" required [disabled]="!organo()">
              <option value="" disabled>Elija…</option>
              @for (s of sesiones(); track s.id) { <option [value]="s.id">{{ s.numero }} · {{ s.tipo === 'Ordinaria' ? 'ordinaria' : 'extraordinaria' }}{{ s.actaAprobada ? ' · acta aprobada' : '' }}</option> }
            </select>@if (err()['sesionId']; as e) { <small class="error-campo">{{ e }}</small> }
            @else { <small class="ayuda">¿No está? Regístrela en <a routerLink="/acuerdos/organos">Órganos colegiados</a>.</small> }</label>
          <label class="campo"><span>Artículo</span>
            <input name="articulo" maxlength="20" [ngModel]="articulo()" (ngModelChange)="articulo.set($event)" placeholder="Ej.: 4" required />
            @if (err()['articulo']; as e) { <small class="error-campo">{{ e }}</small> } @else if (numero()) { <small class="ayuda">Número: <span class="vista-num">{{ numero() }}</span></small> }</label>
        </div>
      </section>

      <section class="tarjeta">
        <div class="tarjeta-cab"><h2>Acuerdo</h2></div>
        <div class="rejilla r-2">
          <label class="campo"><span>Tipo</span>
            <select name="tipo" [ngModel]="tipo()" (ngModelChange)="tipo.set($event)">
              @for (t of tipos; track t) { <option [value]="t">{{ nombreTipo(t) }}</option> }
            </select>@if (!conTareas()) { <small class="ayuda">No genera tareas: se archiva al quedar en firme.</small> }</label>
          <label class="campo"><span>Tema</span>
            <select name="tema" [ngModel]="tema()" (ngModelChange)="tema.set($event)">
              <option value="">Sin tema</option>
              @for (t of temas(); track t.id) { @if (t.activo) { <option [value]="t.id">{{ t.nombre }}</option> } }
            </select></label>
        </div>
        <label class="campo"><span>Título</span>
          <input name="titulo" maxlength="200" [ngModel]="titulo()" (ngModelChange)="titulo.set($event)" placeholder="La acción en pocas palabras" required />
          @if (err()['titulo']; as e) { <small class="error-campo">{{ e }}</small> }</label>
        <label class="campo"><span>Texto del acuerdo</span>
          <textarea name="texto" rows="5" maxlength="20000" [ngModel]="texto()" (ngModelChange)="texto.set($event)" placeholder="Se acuerda…" required></textarea>
          @if (err()['texto']; as e) { <small class="error-campo">{{ e }}</small> }</label>
        <label class="campo"><span>Considerandos (opcional)</span>
          <textarea name="considerandos" rows="3" maxlength="20000" [ngModel]="considerandos()" (ngModelChange)="considerandos.set($event)"></textarea></label>
      </section>

      <section class="tarjeta">
        <div class="tarjeta-cab"><h2>Votación y firmeza</h2></div>
        <div class="rejilla r-3">
          <label class="campo"><span>Votos a favor</span><input type="number" min="0" max="999" name="vf" [ngModel]="votosFavor()" (ngModelChange)="votosFavor.set($event)" /></label>
          <label class="campo"><span>Votos en contra</span><input type="number" min="0" max="999" name="vc" [ngModel]="votosContra()" (ngModelChange)="votosContra.set($event)" /></label>
          <label class="campo"><span>Quiénes votaron en contra</span><input name="vq" maxlength="500" [ngModel]="votantesContra()" (ngModelChange)="votantesContra.set($event)" /></label>
        </div>
        <fieldset class="campo opciones-si-no">
          <legend>Aprobación</legend>
          <label><input type="radio" name="ap" [checked]="aprobacion() === 'Ordinaria'" (change)="aprobacion.set('Ordinaria')" />Ordinaria: queda en firme al aprobarse el acta</label>
          <label><input type="radio" name="ap" [checked]="aprobacion() === 'Definitiva'" (change)="aprobacion.set('Definitiva')" />Definitivamente aprobado: en firme de inmediato</label>
          <label><input type="radio" name="ap" [checked]="aprobacion() === 'DispensaTramite'" (change)="aprobacion.set('DispensaTramite')" />Con dispensa de trámite de comisión</label>
        </fieldset>
      </section>

      @if (conTareas()) {
        <section class="tarjeta">
          <div class="tarjeta-cab"><h2>Responsable y plazo</h2></div>
          <div class="rejilla r-2">
            <div class="campo"><span>Responsable</span>
              <app-selector name="responsable" [fuente]="personas" placeholder="Busque a la persona" [ngModel]="responsable()" (ngModelChange)="responsable.set($event)" />
              @if (err()['responsableId']; as e) { <small class="error-campo">{{ e }}</small> } @else { <small class="ayuda">Puede asignarlo después, desde la ficha.</small> }</div>
            <div class="campo"><span>Corresponsables (opcional)</span>
              <app-selector name="corresp" multiple [fuente]="personas" placeholder="Otras personas" [ngModel]="corresponsables()" (ngModelChange)="corresponsables.set($event)" /></div>
          </div>
          <div class="rejilla r-3">
            <label class="campo"><span>Plazo</span>
              <select name="plazo" [ngModel]="plazoTipo()" (ngModelChange)="plazoTipo.set($event)">
                <option value="DiasHabiles">Días hábiles desde la comunicación</option>
                <option value="FechaFija">Fecha fija</option>
                <option value="SinPlazo">Sin plazo</option>
              </select></label>
            @if (plazoTipo() === 'DiasHabiles') {
              <label class="campo"><span>Días hábiles</span><input type="number" min="1" max="365" name="dias" [ngModel]="plazoDias()" (ngModelChange)="plazoDias.set($event)" />
                @if (err()['plazoDias']; as e) { <small class="error-campo">{{ e }}</small> }</label>
            }
            @if (plazoTipo() === 'FechaFija') {
              <label class="campo"><span>Vence el</span><input type="date" name="fecha" [ngModel]="fechaFija()" (ngModelChange)="fechaFija.set($event)" />
                @if (err()['fechaFija']; as e) { <small class="error-campo">{{ e }}</small> }</label>
            }
            <label class="campo"><span>Nivel de acceso</span>
              <select name="nivel" [ngModel]="nivel()" (ngModelChange)="nivel.set($event)">
                @for (n of niveles; track n.v) { <option [value]="n.v">{{ n.t }}</option> }
              </select><small class="ayuda">Confidencial: solo miembros, responsables y auditoría.</small></label>
          </div>
        </section>
      }

      <div class="fila-btn">
        <a class="btn sec" routerLink="/acuerdos">Cancelar</a>
        <button class="btn" type="submit" [disabled]="guardando()"><app-icono nombre="save" [tam]="16" />Registrar</button>
      </div>
    </form>
  `,
})
export class AcuerdoRegistro {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly router = inject(Router);

  protected readonly tipos = TIPOS;
  protected readonly niveles = NIVELES;
  protected readonly personas = fuentePersonas(this.http);
  protected readonly organos = signal<Organo[]>([]);
  protected readonly sesiones = signal<Sesion[]>([]);
  protected readonly temas = signal<Tema[]>([]);
  protected readonly cargado = signal(false);

  protected readonly organo = signal('');
  protected readonly sesion = signal('');
  protected readonly articulo = signal('');
  protected readonly tipo = signal<TipoAcuerdo>('Ejecucion');
  protected readonly tema = signal('');
  protected readonly titulo = signal('');
  protected readonly texto = signal('');
  protected readonly considerandos = signal('');
  protected readonly votosFavor = signal<number | null>(null);
  protected readonly votosContra = signal<number | null>(null);
  protected readonly votantesContra = signal('');
  protected readonly aprobacion = signal<'Ordinaria' | 'Definitiva' | 'DispensaTramite'>('Ordinaria');
  protected readonly responsable = signal<string | null>(null);
  protected readonly corresponsables = signal<string[]>([]);
  protected readonly plazoTipo = signal<'DiasHabiles' | 'FechaFija' | 'SinPlazo'>('DiasHabiles');
  protected readonly plazoDias = signal<number | null>(10);
  protected readonly fechaFija = signal('');
  protected readonly nivel = signal('INT');
  protected readonly err = signal<Record<string, string>>({});
  protected readonly guardando = signal(false);

  protected readonly conTareas = computed(() => this.tipo() === 'Ejecucion' || this.tipo() === 'SeguimientoPeriodico');
  protected readonly numero = computed(() => {
    const o = this.organos().find((x) => x.id === this.organo());
    const s = this.sesiones().find((x) => x.id === this.sesion());
    const a = this.articulo().trim().toUpperCase().replace(/[^A-Z0-9ÁÉÍÓÚÑ.]/g, '');
    return o && s && a ? `${o.codigo}-${a}-${s.numero.replace(/[-/ ]\d{4}$/, '')}-${s.fecha.slice(0, 4)}` : '';
  });

  constructor() { void this.iniciar(); }

  protected nombreTipo = (t: TipoAcuerdo) => NOMBRE_TIPO[t];

  private async iniciar(): Promise<void> {
    try {
      const [organos, temas] = await Promise.all([firstValueFrom(this.http.get<Organo[]>('/api/acuerdos/organos')), firstValueFrom(this.http.get<Tema[]>('/api/acuerdos/temas'))]);
      this.organos.set(organos.filter((o) => o.soySecretaria && o.activo));
      this.temas.set(temas);
      if (this.organos().length === 1) await this.elegirOrgano(this.organos()[0].id);
    } catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.cargado.set(true); }
  }

  protected async elegirOrgano(id: string): Promise<void> {
    this.organo.set(id);
    this.sesion.set('');
    const o = this.organos().find((x) => x.id === id);
    if (o) this.plazoDias.set(o.plazoDiasDefecto);
    this.sesiones.set(id ? await firstValueFrom(this.http.get<Sesion[]>(`/api/acuerdos/organos/${id}/sesiones`)) : []);
    if (this.sesiones().length) this.sesion.set(this.sesiones()[0].id);
  }

  protected async guardar(): Promise<void> {
    this.guardando.set(true);
    this.err.set({});
    try {
      const r = await firstValueFrom(this.http.post<{ id: string; numero: string; estado: string }>('/api/acuerdos', {
        organoId: this.organo() || null, sesionId: this.sesion() || null, articulo: this.articulo().trim(), titulo: this.titulo().trim(), texto: this.texto().trim(),
        considerandos: this.considerandos().trim() || null, tipo: this.tipo(), temaId: this.tema() || null, votosFavor: this.votosFavor(), votosContra: this.votosContra(),
        votantesContra: this.votantesContra().trim() || null, aprobacion: this.aprobacion(),
        plazoTipo: this.conTareas() ? this.plazoTipo() : 'SinPlazo', plazoDias: this.plazoTipo() === 'DiasHabiles' ? this.plazoDias() : null,
        fechaFija: this.plazoTipo() === 'FechaFija' && this.fechaFija() ? this.fechaFija() : null, nivelAcceso: this.nivel(),
        responsableId: this.conTareas() ? this.responsable() : null, corresponsables: this.conTareas() ? this.corresponsables() : [],
      }));
      this.avisos.ok(r.estado === 'PorIniciar' ? `Acuerdo ${r.numero} registrado y comunicado al responsable.` : `Acuerdo ${r.numero} registrado.`);
      await this.router.navigate(['/acuerdos', r.id]);
    } catch (e) {
      const c = erroresCampo(e);
      if (Object.keys(c).length) this.err.set(c); else this.avisos.error(mensajeError(e));
    } finally { this.guardando.set(false); }
  }
}
