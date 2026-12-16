import { HttpClient } from '@angular/common/http';
import { fechaEs } from '@shared/fechas';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';

interface Cita { id: string; codigo: string; hora: string; motivo: string; detalle: string | null; nombre: string; correo: string; telefono: string | null;
  estado: 'Reservada' | 'Atendida' | 'Cancelada' | 'NoAsistio'; recordada: boolean; atendidaPor: string | null; }
interface Dia { fecha: string; habilitadas: boolean; minutos: number; citas: Cita[]; }

const NOMBRE: Record<Cita['estado'], string> = { Reservada: 'Reservada', Atendida: 'Atendida', Cancelada: 'Cancelada', NoAsistio: 'No se presentó' };

/** Agenda de citas de la ventanilla: lo reservado desde el portal, por día, para marcarlo como atendido o ausente. */
@Component({
  selector: 'app-citas',
  imports: [FormsModule, RouterLink, Icono, Vacio],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .ct-nav { display: flex; gap: .5rem; align-items: center; flex-wrap: wrap; }
    .ct-fila { display: grid; grid-template-columns: 70px minmax(0, 1fr) auto; gap: .8rem; padding: .7rem 0; border-bottom: 1px solid var(--borde, #e2e7f0); align-items: center; }
    .ct-fila:last-child { border-bottom: 0; }
    .ct-fila.apagada { opacity: .6; }
    .ct-hora { font: 700 1.05rem/1 var(--mono, monospace); }
    .ct-fila p { margin: .15rem 0 0; font-size: .85rem; }
    .ct-acc { display: flex; gap: .3rem; flex-wrap: wrap; justify-content: end; }
    .ct-resumen { display: flex; gap: 1rem; flex-wrap: wrap; font-size: .9rem; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Recepción</div><h1>Citas de ventanilla</h1>
        <p>Las reservas que hace la ciudadanía en el portal. Cada persona recibe un recordatorio el día hábil anterior.</p></div>
      <div class="ct-nav">
        <button class="btn fantasma chico" type="button" (click)="mover(-1)" aria-label="Día anterior"><app-icono nombre="chevron-left" [tam]="16" /></button>
        <input type="date" aria-label="Día" [ngModel]="fecha()" (ngModelChange)="ir($event)" />
        <button class="btn fantasma chico" type="button" (click)="mover(1)" aria-label="Día siguiente"><app-icono nombre="chevron-right" [tam]="16" /></button>
        <button class="btn sec chico" type="button" (click)="ir('')">Hoy</button>
      </div>
    </div>
    @if (dia(); as d) {
      @if (!d.habilitadas) {
        <div class="aviso-banda info" style="margin-bottom:1rem"><app-icono nombre="info" />
          <div>El portal no está ofreciendo citas. Se activan en <a routerLink="/parametros">Parámetros › Citas de ventanilla</a>.</div></div>
      }
      <section class="tarjeta">
        <div class="tarjeta-cab"><h2>{{ f(d.fecha, { weekday: 'long', day: 'numeric', month: 'long' }) }}</h2>
          <div class="ct-resumen"><span>{{ cuenta('Reservada') }} por atender</span><span>{{ cuenta('Atendida') }} atendidas</span><span>{{ cuenta('NoAsistio') }} ausentes</span><span>{{ cuenta('Cancelada') }} canceladas</span></div></div>
        @for (c of d.citas; track c.id) {
          <div class="ct-fila" [class.apagada]="c.estado === 'Cancelada'">
            <span class="ct-hora">{{ c.hora }}</span>
            <div><b>{{ c.nombre }}</b> <span class="mono tenue">{{ c.codigo }}</span> <span class="pastilla" [class.ok]="c.estado === 'Atendida'" [class.error]="c.estado === 'NoAsistio'">{{ nombre(c.estado) }}</span>
              <p>{{ c.motivo }}@if (c.detalle) { · {{ c.detalle }} }</p>
              <p class="tenue">{{ c.correo }}@if (c.telefono) { · {{ c.telefono }} }@if (c.recordada) { · recordatorio enviado }@if (c.atendidaPor) { · {{ c.atendidaPor }} }</p></div>
            <div class="ct-acc">
              @if (c.estado === 'Reservada') {
                <button class="btn sec chico" type="button" (click)="marcar(c, 'Atendida')"><app-icono nombre="check" [tam]="14" />Atendida</button>
                <button class="btn fantasma chico" type="button" (click)="marcar(c, 'NoAsistio')">No se presentó</button>
              } @else if (c.estado !== 'Cancelada') {
                <button class="btn fantasma chico" type="button" (click)="marcar(c, 'Reservada')">Deshacer</button>
              }
            </div>
          </div>
        } @empty { <app-vacio icono="calendar-clock" titulo="Sin citas este día" /> }
      </section>
    } @else if (error()) { <div class="aviso-banda error"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
    @else { <p class="tenue">Cargando…</p> }
  `,
})
export class Citas {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly dia = signal<Dia | null>(null);
  protected readonly fecha = signal('');
  protected readonly error = signal('');
  protected readonly f = fechaEs;
  protected readonly nombre = (e: Cita['estado']) => NOMBRE[e];
  protected readonly cuentas = computed(() => {
    const m: Record<string, number> = {};
    for (const c of this.dia()?.citas ?? []) m[c.estado] = (m[c.estado] ?? 0) + 1;
    return m;
  });
  protected cuenta(e: string): number { return this.cuentas()[e] ?? 0; }

  constructor() { void this.ir(''); }

  protected async ir(f: string): Promise<void> {
    this.error.set('');
    try {
      const d = await firstValueFrom(this.http.get<Dia>('/api/citas', { params: f ? { fecha: f } : {} }));
      this.dia.set(d); this.fecha.set(d.fecha);
    } catch (e) { this.error.set(mensajeError(e)); }
  }

  protected mover(n: number): void {
    const d = new Date(this.fecha() + 'T12:00:00');
    d.setDate(d.getDate() + n);
    void this.ir(d.toISOString().slice(0, 10));
  }

  protected async marcar(c: Cita, estado: Cita['estado']): Promise<void> {
    try {
      await firstValueFrom(this.http.post(`/api/citas/${c.id}/estado`, { estado }));
      await this.ir(this.fecha());
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }
}
