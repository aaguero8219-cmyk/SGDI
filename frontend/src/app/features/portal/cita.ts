import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { CiudadanoService } from '@core/ciudadano';
import { ConfiguracionService } from '@core/configuracion.service';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { fechaEs } from '@shared/fechas';
import { Icono } from '@shared/icono';
import { PortalMarco } from './marco';


import { preguntar } from '@shared/pregunta';
interface Espacio { hora: string; libres: number; }
interface Dia { fecha: string; espacios: Espacio[]; }
interface Agenda { habilitadas: boolean; minutos: number; motivos: string[]; dias: Dia[]; }
interface Reservada { codigo: string; clave: string; fecha: string; hora: string; minutos: number; motivo: string; }
interface CitaPublica { codigo: string; fecha: string; hora: string; minutos: number; motivo: string; estado: string; }

/** Portal: reservar una cita para la ventanilla y, con el número y la clave, consultarla o cancelarla. */
@Component({
  selector: 'app-cita-portal',
  imports: [FormsModule, RouterLink, Icono, PortalMarco],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .ct-dias { display: flex; gap: .5rem; overflow-x: auto; padding-bottom: .4rem; }
    .ct-dia { flex: 0 0 auto; min-width: 84px; border: 1px solid var(--pt-borde, #e2e7f0); border-radius: 10px; padding: .45rem .6rem; background: #fff; text-align: center; cursor: pointer; font: inherit; }
    .ct-dia small { display: block; color: #64748b; font-size: .75rem; }
    .ct-dia[aria-pressed='true'] { border-color: var(--pt-primario, #1d2958); box-shadow: inset 0 0 0 1px var(--pt-primario, #1d2958); }
    .ct-dia:disabled { opacity: .45; cursor: not-allowed; }
    .ct-horas { display: grid; grid-template-columns: repeat(auto-fill, minmax(84px, 1fr)); gap: .45rem; margin-top: .8rem; }
    .ct-hora { border: 1px solid var(--pt-borde, #e2e7f0); border-radius: 8px; padding: .45rem; background: #fff; font: inherit; cursor: pointer; }
    .ct-hora[aria-pressed='true'] { background: var(--pt-primario, #1d2958); color: #fff; border-color: transparent; }
    .ct-hora:disabled { text-decoration: line-through; opacity: .45; cursor: not-allowed; }
    .ct-rejilla { display: grid; grid-template-columns: minmax(0, 1.3fr) minmax(280px, 1fr); gap: 1.2rem; align-items: start; }
    @media (max-width: 860px) { .ct-rejilla { grid-template-columns: minmax(0, 1fr); } }
    .pila { display: grid; gap: .8rem; }
    .ct-canal { border: 1px solid var(--pt-borde, #e2e7f0); border-radius: 10px; padding: .6rem .8rem; display: grid; gap: .35rem; margin: 0; }
    .ct-canal label { display: flex; gap: .45rem; align-items: center; }
  `,
  template: `
    <app-portal-marco>
      <nav class="pt-migas" aria-label="Ruta"><a routerLink="/portal">Portal</a> › Cita para la ventanilla</nav>
      @if (hecha(); as r) {
        <div class="pt-vacio"><span class="pt-ico"><app-icono nombre="circle-check" [tam]="26" /></span><h2>Cita {{ r.codigo }} reservada</h2>
          <p>Le esperamos el <b>{{ f(r.fecha, largo) }}</b> a las <b>{{ r.hora }}</b> ({{ r.minutos }} minutos) para: {{ r.motivo }}.
            Para consultarla o cancelarla use el número y esta clave (también la enviamos a su correo).</p>
          <p class="pt-clave mono" aria-label="Clave de la cita">{{ r.clave }}</p>
          <div class="fila-btn" style="justify-content:center;gap:.6rem;display:flex;flex-wrap:wrap">
            <button class="btn sec" type="button" (click)="calendario(r)"><app-icono nombre="calendar" [tam]="16" />Agregar a mi calendario</button>
            <a class="btn fantasma" routerLink="/portal">Volver al portal</a></div>
        </div>
      } @else {
        <div class="pt-cab"><div><h1>Cita para la ventanilla</h1>
          <p>Elija el día y la hora; le enviaremos la confirmación y un recordatorio el día anterior. Solo días hábiles.</p></div></div>
        @if (!agenda()) { <p class="tenue">Cargando…</p> }
        @else if (!agenda()!.habilitadas) {
          <div class="pt-vacio"><span class="pt-ico"><app-icono nombre="calendar-clock" [tam]="26" /></span><h2>Por ahora no damos citas por el portal</h2>
            <p>Puede presentar su trámite en línea o acercarse a la oficina en el horario de atención.</p></div>
        } @else {
          <form class="ct-rejilla" (ngSubmit)="reservar()" novalidate>
            <section class="pt-tarjeta pila">
              <b>1. Día</b>
              <div class="ct-dias" role="group" aria-label="Días disponibles">
                @for (d of agenda()!.dias; track d.fecha) {
                  <button type="button" class="ct-dia" [attr.aria-label]="f(d.fecha, largo) + ': ' + (libresDia(d) ? libresDia(d) + ' espacios libres' : 'sin espacios')" [attr.aria-pressed]="fecha() === d.fecha" [disabled]="!libresDia(d)" (click)="fecha.set(d.fecha); hora.set('')">
                    <small>{{ f(d.fecha, { weekday: 'short' }) }}</small><b>{{ f(d.fecha, { day: 'numeric', month: 'short' }) }}</b><small>{{ libresDia(d) ? libresDia(d) + ' libres' : 'Lleno' }}</small></button>
                }
              </div>
              @if (dia(); as d) {
                <b>2. Hora</b>
                <div class="ct-horas" role="group" aria-label="Horas disponibles">
                  @for (e of d.espacios; track e.hora) {
                    <button type="button" class="ct-hora" [attr.aria-pressed]="hora() === e.hora" [disabled]="!e.libres" (click)="hora.set(e.hora)">{{ e.hora }}</button>
                  }
                </div>
              }
              @if (errores()['hora']) { <small class="error-campo">{{ errores()['hora'] }}</small> }
            </section>
            <section class="pt-tarjeta pila">
              <b>3. Sus datos</b>
              <label class="campo"><span>Motivo <em>*</em></span>
                <select name="motivo" [ngModel]="motivo()" (ngModelChange)="motivo.set($event)">
                  <option value="">Elija…</option>
                  @for (m of agenda()!.motivos; track m) { <option [value]="m">{{ m }}</option> }
                </select>
                @if (errores()['motivo']) { <small class="error-campo">{{ errores()['motivo'] }}</small> }</label>
              <label class="campo"><span>Detalle (opcional)</span><input name="detalle" maxlength="500" placeholder="Ej.: número de su solicitud" [ngModel]="detalle()" (ngModelChange)="detalle.set($event)" /></label>
              <label class="campo"><span>Nombre completo <em>*</em></span><input name="nombre" autocomplete="name" maxlength="200" [ngModel]="nombre()" (ngModelChange)="nombre.set($event)" />
                @if (errores()['nombre']) { <small class="error-campo">{{ errores()['nombre'] }}</small> }</label>
              <label class="campo"><span>Correo electrónico <em>*</em></span><input name="correo" type="email" autocomplete="email" maxlength="254" [ngModel]="correo()" (ngModelChange)="correo.set($event)" />
                @if (errores()['correo']) { <small class="error-campo">{{ errores()['correo'] }}</small> }</label>
              <label class="campo"><span>Teléfono</span><input name="telefono" type="tel" autocomplete="tel" maxlength="40" [ngModel]="telefono()" (ngModelChange)="telefono.set($event)" />
                @if (errores()['telefono']) { <small class="error-campo">{{ errores()['telefono'] }}</small> }</label>
              @if (canales().length) {
                <fieldset class="ct-canal"><legend>Recordatorio</legend>
                  <label><input type="radio" name="canal" value="" [ngModel]="canal()" (ngModelChange)="canal.set($event)" /> Solo por correo</label>
                  @for (c of canales(); track c) { <label><input type="radio" name="canal" [value]="c" [ngModel]="canal()" (ngModelChange)="canal.set($event)" /> Correo y {{ c === 'whatsapp' ? 'WhatsApp' : 'SMS' }}</label> }
                  @if (errores()['canalAvisoMovil']) { <small class="error-campo">{{ errores()['canalAvisoMovil'] }}</small> }
                </fieldset>
              }
              <label class="pt-check"><input type="checkbox" name="acepta" [ngModel]="acepta()" (ngModelChange)="acepta.set($event)" />
                <span>Acepto que {{ config.empresa() }} use mis datos para gestionar la cita.</span></label>
              @if (errores()['aceptaCondiciones']) { <small class="error-campo">{{ errores()['aceptaCondiciones'] }}</small> }
              @if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
              <button class="btn" type="submit" [disabled]="ocupado() || !hora()"><app-icono nombre="calendar-clock" [tam]="16" />{{ ocupado() ? 'Reservando…' : 'Reservar cita' }}</button>
            </section>
          </form>
        }
        <section class="pt-tarjeta pila" style="margin-top:1.2rem">
          <b>¿Ya tiene una cita?</b>
          <form class="pt-dos" (ngSubmit)="consultar()" novalidate style="align-items:end">
            <label class="campo"><span>Número</span><input name="cc" maxlength="20" placeholder="CIT-…" [ngModel]="numero()" (ngModelChange)="numero.set($event)" /></label>
            <label class="campo"><span>Clave</span><input name="cl" maxlength="20" autocomplete="off" [ngModel]="clave()" (ngModelChange)="clave.set($event)" /></label>
            <button class="btn sec" type="submit" [disabled]="ocupado()">Consultar</button>
          </form>
          @if (consulta(); as c) {
            <p>Cita <b>{{ c.codigo }}</b>: {{ f(c.fecha, largo) }} a las {{ c.hora }} · {{ c.motivo }} · <b>{{ nombreEstado(c.estado) }}</b></p>
            @if (c.estado === 'Reservada') { <button class="btn fantasma" type="button" (click)="cancelar()" [disabled]="ocupado()"><app-icono nombre="circle-x" [tam]="16" />Cancelar la cita</button> }
          }
          @if (errorConsulta()) { <small class="error-campo" role="alert">{{ errorConsulta() }}</small> }
        </section>
      }
    </app-portal-marco>
  `,
})
export class CitaPortal {
  private readonly http = inject(HttpClient);
  protected readonly config = inject(ConfiguracionService);
  private readonly ciudadano = inject(CiudadanoService);
  protected readonly agenda = signal<Agenda | null>(null);
  protected readonly canales = signal<string[]>([]);
  protected readonly fecha = signal('');
  protected readonly hora = signal('');
  protected readonly motivo = signal('');
  protected readonly detalle = signal('');
  protected readonly nombre = signal('');
  protected readonly correo = signal('');
  protected readonly telefono = signal('');
  protected readonly canal = signal('');
  protected readonly acepta = signal(false);
  protected readonly ocupado = signal(false);
  protected readonly error = signal('');
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly hecha = signal<Reservada | null>(null);
  protected readonly numero = signal('');
  protected readonly clave = signal('');
  protected readonly consulta = signal<CitaPublica | null>(null);
  protected readonly errorConsulta = signal('');
  protected readonly f = fechaEs;
  protected readonly largo: Intl.DateTimeFormatOptions = { weekday: 'long', day: 'numeric', month: 'long' };
  protected readonly dia = computed(() => this.agenda()?.dias.find((d) => d.fecha === this.fecha()) ?? null);

  constructor() {
    void this.cargar();
    void this.ciudadano.canales().then((c) => this.canales.set(c));
  }

  private async cargar(): Promise<void> {
    try {
      const a = await firstValueFrom(this.http.get<Agenda>('/api/ciudadano/citas/agenda'));
      this.agenda.set(a);
      if (!this.fecha() || !a.dias.some((d) => d.fecha === this.fecha() && this.libresDia(d))) this.fecha.set(a.dias.find((d) => this.libresDia(d))?.fecha ?? '');
    } catch (e) { this.error.set(mensajeError(e)); this.agenda.set({ habilitadas: false, minutos: 0, motivos: [], dias: [] }); }
  }

  protected libresDia(d: Dia): number { return d.espacios.reduce((s, e) => s + e.libres, 0); }
  protected nombreEstado(e: string): string { return ({ Reservada: 'Reservada', Atendida: 'Atendida', Cancelada: 'Cancelada', NoAsistio: 'No se presentó' } as Record<string, string>)[e] ?? e; }

  protected async reservar(): Promise<void> {
    this.ocupado.set(true); this.error.set(''); this.errores.set({});
    try {
      this.hecha.set(await firstValueFrom(this.http.post<Reservada>('/api/ciudadano/citas', {
        fecha: this.fecha(), hora: this.hora(), motivo: this.motivo(), detalle: this.detalle().trim() || null, nombre: this.nombre().trim(), correo: this.correo().trim(),
        telefono: this.telefono().trim() || null, canalAvisoMovil: this.canal() || null, aceptaCondiciones: this.acepta(),
      })));
    } catch (e) {
      const c = erroresCampo(e);
      if (Object.keys(c).length) this.errores.set(c); else this.error.set(mensajeError(e));
      void this.cargar();
    } finally { this.ocupado.set(false); }
  }

  protected async consultar(): Promise<void> {
    this.errorConsulta.set(''); this.consulta.set(null); this.ocupado.set(true);
    try { this.consulta.set(await firstValueFrom(this.http.post<CitaPublica>('/api/ciudadano/citas/consultar', { codigo: this.numero().trim(), clave: this.clave().trim() }))); }
    catch (e) { this.errorConsulta.set(mensajeError(e)); }
    finally { this.ocupado.set(false); }
  }

  protected async cancelar(): Promise<void> {
    if (!await preguntar('¿Cancelar la cita? El espacio queda libre para otra persona.')) return;
    this.ocupado.set(true);
    try {
      await firstValueFrom(this.http.post('/api/ciudadano/citas/cancelar', { codigo: this.numero().trim(), clave: this.clave().trim() }));
      this.consulta.update((c) => (c ? { ...c, estado: 'Cancelada' } : c));
      void this.cargar();
    } catch (e) { this.errorConsulta.set(mensajeError(e)); }
    finally { this.ocupado.set(false); }
  }

  /** Descarga un .ics con la cita (hora local de la institución) y una alarma una hora antes. */
  protected calendario(r: Reservada): void {
    const f = r.fecha.replace(/-/g, '');
    const [h, m] = r.hora.split(':').map(Number);
    const fin = new Date(2000, 0, 1, h!, m! + r.minutos);
    const hhmm = (x: number, y: number) => `${String(x).padStart(2, '0')}${String(y).padStart(2, '0')}00`;
    const tz = this.config.zonaHoraria();
    const esc = (t: string) => t.replace(/[\\,;]/g, (c) => '\\' + c).replace(/\n/g, '\\n');
    const ics = ['BEGIN:VCALENDAR', 'VERSION:2.0', 'PRODID:-//SGDI//Citas//ES', 'BEGIN:VEVENT', `UID:${r.codigo}@sgdi`,
      `DTSTAMP:${new Date().toISOString().replace(/[-:]/g, '').slice(0, 15)}Z`, `DTSTART;TZID=${tz}:${f}T${hhmm(h!, m!)}`, `DTEND;TZID=${tz}:${f}T${hhmm(fin.getHours(), fin.getMinutes())}`,
      `SUMMARY:${esc('Cita ' + r.codigo + ' · ' + this.config.empresa())}`, `DESCRIPTION:${esc(r.motivo + '. Clave para cancelar: ' + r.clave)}`,
      'BEGIN:VALARM', 'TRIGGER:-PT1H', 'ACTION:DISPLAY', 'DESCRIPTION:Cita en la ventanilla', 'END:VALARM', 'END:VEVENT', 'END:VCALENDAR'].join('\r\n');
    const url = URL.createObjectURL(new Blob([ics], { type: 'text/calendar' }));
    Object.assign(document.createElement('a'), { href: url, download: `cita-${r.codigo}.ics` }).click();
    setTimeout(() => URL.revokeObjectURL(url), 10_000);
  }
}
