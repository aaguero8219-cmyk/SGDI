import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { bajarArchivo } from '@core/archivo';
import { mensajeError } from '@core/interceptor';
import { Icono } from '@shared/icono';

export interface Vencimiento {
  clase: 'tramite' | 'solicitud'; id: string; documentoId: string | null; codigo: string; titulo: string; fecha: string;
  responsable: string | null; estado: string; enlace: string;
}
interface Respuesta { mes: string; desde: string; hasta: string; hoy: string; vencidos: number; puedeUnidad: boolean; items: Vencimiento[]; }

const MESES = ['enero', 'febrero', 'marzo', 'abril', 'mayo', 'junio', 'julio', 'agosto', 'septiembre', 'octubre', 'noviembre', 'diciembre'];
const DIAS = ['Lun', 'Mar', 'Mié', 'Jue', 'Vie', 'Sáb', 'Dom'];

/** Suma días a una fecha yyyy-MM-dd (en hora local, sin desfases de zona). */
export function sumarDias(iso: string, n: number): string {
  const [a, m, d] = iso.split('-').map(Number);
  const f = new Date(a!, m! - 1, d! + n);
  return `${f.getFullYear()}-${String(f.getMonth() + 1).padStart(2, '0')}-${String(f.getDate()).padStart(2, '0')}`;
}

/** Mes siguiente o anterior (yyyy-MM). */
export function moverMes(mes: string, n: number): string {
  const [a, m] = mes.split('-').map(Number);
  const f = new Date(a!, m! - 1 + n, 1);
  return `${f.getFullYear()}-${String(f.getMonth() + 1).padStart(2, '0')}`;
}

/**
 * Calendario de vencimientos: lo que vence cada día del mes (trámites y solicitudes de información), propio o de la unidad a
 * cargo. Se descarga como .ics para el calendario personal (solo con el número, sin el título).
 */
@Component({
  selector: 'app-calendario',
  imports: [RouterLink, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .cal-barra { display: flex; flex-wrap: wrap; gap: .6rem; align-items: center; justify-content: space-between; margin-bottom: 1rem; }
    .cal-nav { display: flex; align-items: center; gap: .4rem; }
    .cal-nav h2 { margin: 0 .4rem; font-size: 1.15rem; min-width: 11rem; text-align: center; text-transform: capitalize; }
    .rejilla { display: grid; grid-template-columns: repeat(7, minmax(0, 1fr)); border: 1px solid var(--borde, #e2e7f0); border-radius: 12px; overflow: hidden; }
    .cab { padding: .45rem .5rem; font-size: .75rem; font-weight: 600; color: var(--tenue, #5b6478); background: var(--fondo-suave, #f3f6fb); text-align: center; }
    .dia { min-height: 6.4rem; padding: .35rem; border-top: 1px solid var(--borde, #e2e7f0); border-left: 1px solid var(--borde, #e2e7f0); display: flex; flex-direction: column; gap: .2rem; min-width: 0; }
    .dia:nth-child(7n + 1) { border-left: 0; }
    .dia.fuera { background: color-mix(in srgb, var(--fondo-suave, #f3f6fb) 60%, transparent); }
    .dia.fuera .num { opacity: .45; }
    .dia.finde { background: color-mix(in srgb, var(--fondo-suave, #f3f6fb) 85%, transparent); }
    .num { font-size: .78rem; font-weight: 600; }
    .dia.hoy .num { background: var(--primario, #1d2958); color: #fff; border-radius: 999px; padding: 0 .45rem; align-self: flex-start; }
    .ev { display: block; font-size: .72rem; line-height: 1.25; padding: .15rem .35rem; border-radius: 6px; text-decoration: none; color: var(--texto, #0b1f4b);
      background: color-mix(in srgb, var(--primario, #1d2958) 9%, #fff); border-left: 3px solid var(--primario, #1d2958); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .ev.solicitud { border-left-color: #c9a84c; background: color-mix(in srgb, #c9a84c 14%, #fff); }
    .ev.vencido { border-left-color: var(--peligro, #b42318); background: color-mix(in srgb, var(--peligro, #b42318) 9%, #fff); }
    .ev:hover, .ev:focus-visible { filter: brightness(.96); outline: none; box-shadow: 0 0 0 2px color-mix(in srgb, var(--primario, #1d2958) 35%, transparent); }
    .mas { font-size: .72rem; color: var(--tenue, #5b6478); background: none; border: 0; padding: 0 .3rem; text-align: left; cursor: pointer; }
    .leyenda { display: flex; gap: 1rem; flex-wrap: wrap; font-size: .8rem; color: var(--tenue, #5b6478); margin-top: .7rem; }
    .leyenda i { display: inline-block; width: .7rem; height: .7rem; border-radius: 3px; margin-right: .3rem; vertical-align: -1px; background: var(--primario, #1d2958); }
    .leyenda i.s { background: #c9a84c; } .leyenda i.v { background: var(--peligro, #b42318); }
    .lista-dia { margin-top: 1rem; }
    .lista-dia li { padding: .5rem 0; border-bottom: 1px solid var(--borde, #e2e7f0); list-style: none; }
    .lista-dia ul { padding: 0; margin: 0; }
    @media (max-width: 760px) { .dia { min-height: 4.2rem; } .ev { font-size: 0; padding: 0; height: .4rem; border-left-width: 0; } .mas { display: none; } }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Mi trabajo</div><h1>Calendario de vencimientos</h1>
        <p>Lo que vence cada día: trámites de correspondencia y solicitudes de información abiertas. Descárguelo para su calendario (Outlook, Google, etc.).</p></div>
    </div>

    @if (datos(); as d) {
      @if (d.vencidos) {
        <div class="aviso-banda error pequeno" style="margin-bottom:1rem"><app-icono nombre="circle-alert" /><div>Hay <b>{{ d.vencidos }}</b> {{ d.vencidos === 1 ? 'trámite vencido' : 'trámites vencidos' }} sin atender {{ ambito() === 'unidad' ? 'en la unidad' : 'a su cargo' }}. <a routerLink="/bandeja">Ir a la bandeja</a></div></div>
      }
      <div class="cal-barra">
        <div class="cal-nav">
          <button class="btn fantasma chico" type="button" (click)="ir(-1)" aria-label="Mes anterior"><app-icono nombre="chevron-left" [tam]="16" /></button>
          <h2 aria-live="polite">{{ titulo() }}</h2>
          <button class="btn fantasma chico" type="button" (click)="ir(1)" aria-label="Mes siguiente"><app-icono nombre="chevron-right" [tam]="16" /></button>
          <button class="btn sec chico" type="button" (click)="hoy()">Hoy</button>
        </div>
        <div class="cal-nav">
          @if (d.puedeUnidad) {
            <div class="seg" role="group" aria-label="Qué mostrar">
              <button type="button" [attr.aria-pressed]="ambito() === 'mios'" (click)="cambiarAmbito('mios')">Míos</button>
              <button type="button" [attr.aria-pressed]="ambito() === 'unidad'" (click)="cambiarAmbito('unidad')">Mi unidad</button>
            </div>
          }
          <button class="btn sec chico" type="button" (click)="ics()" [disabled]="bajando()" title="Vencimientos de los próximos 6 meses, solo con el número (sin el título)"><app-icono nombre="calendar-days" [tam]="15" />Descargar .ics</button>
        </div>
      </div>

      <div class="rejilla" role="grid" [attr.aria-label]="'Vencimientos de ' + titulo()">
        @for (c of dias; track c) { <div class="cab" role="columnheader">{{ c }}</div> }
        @for (c of celdas(); track c.fecha) {
          <div class="dia" role="gridcell" [class.fuera]="!c.delMes" [class.hoy]="c.fecha === d.hoy" [class.finde]="c.finde" [attr.aria-label]="c.etiqueta">
            <span class="num">{{ c.dia }}</span>
            @for (v of c.items.slice(0, 3); track v.clase + v.id) {
              <a class="ev" [class.solicitud]="v.clase === 'solicitud'" [class.vencido]="v.fecha < d.hoy" [routerLink]="v.enlace" [title]="v.codigo + ' · ' + v.titulo + (v.responsable ? ' · ' + v.responsable : '')">{{ v.codigo }}</a>
            }
            @if (c.items.length > 3) { <button class="mas" type="button" (click)="elegido.set(c.fecha)">+{{ c.items.length - 3 }} más</button> }
            @else if (c.items.length) { <button class="mas sr" type="button" (click)="elegido.set(c.fecha)">Ver detalle del día</button> }
          </div>
        }
      </div>
      <div class="leyenda"><span><i></i>Trámite</span><span><i class="s"></i>Solicitud de información</span><span><i class="v"></i>Vencido</span></div>

      <section class="tarjeta lista-dia">
        <div class="tarjeta-cab"><h2>{{ elegido() ? 'Vence el ' + fechaLarga(elegido()!) : 'Próximos vencimientos del mes' }}</h2>
          @if (elegido()) { <button class="btn fantasma chico" type="button" (click)="elegido.set(null)">Ver todo el mes</button> }</div>
        @if (detalle().length) {
          <ul>
            @for (v of detalle(); track v.clase + v.id) {
              <li><a [routerLink]="v.enlace"><b>{{ v.codigo }}</b></a> · {{ v.titulo }}
                <small class="tenue"> — {{ fechaCorta(v.fecha) }}{{ v.responsable ? ' · ' + v.responsable : '' }} · {{ v.estado }}</small></li>
            }
          </ul>
        } @else { <p class="tenue">Nada vence {{ elegido() ? 'ese día' : 'en lo que queda del mes' }}.</p> }
      </section>
    } @else if (error()) { <div class="aviso-banda error"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
    @else { <p class="tenue">Cargando…</p> }
  `,
})
export class Calendario {
  private readonly http = inject(HttpClient);
  protected readonly dias = DIAS;
  protected readonly mes = signal(new Date().toISOString().slice(0, 7));
  protected readonly ambito = signal<'mios' | 'unidad'>('mios');
  protected readonly datos = signal<Respuesta | null>(null);
  protected readonly error = signal('');
  protected readonly elegido = signal<string | null>(null);
  protected readonly bajando = signal(false);

  protected readonly titulo = computed(() => { const [a, m] = this.mes().split('-').map(Number); return `${MESES[m! - 1]} ${a}`; });

  protected readonly celdas = computed(() => {
    const d = this.datos();
    if (!d) return [];
    const por = new Map<string, Vencimiento[]>();
    for (const v of d.items) por.set(v.fecha, [...(por.get(v.fecha) ?? []), v]);
    return Array.from({ length: 42 }, (_, i) => {
      const fecha = sumarDias(d.desde, i);
      const items = por.get(fecha) ?? [];
      const dia = Number(fecha.slice(8));
      return { fecha, dia, delMes: fecha.startsWith(d.mes), finde: i % 7 >= 5, items,
        etiqueta: `${dia} de ${MESES[Number(fecha.slice(5, 7)) - 1]}: ${items.length ? items.length + (items.length === 1 ? ' vencimiento' : ' vencimientos') : 'sin vencimientos'}` };
    });
  });

  protected readonly detalle = computed(() => {
    const d = this.datos();
    if (!d) return [];
    const e = this.elegido();
    return e ? d.items.filter((v) => v.fecha === e) : d.items.filter((v) => v.fecha.startsWith(d.mes) && v.fecha >= d.hoy);
  });

  constructor() { void this.cargar(); }

  private async cargar(): Promise<void> {
    this.error.set('');
    try {
      const r = await firstValueFrom(this.http.get<Respuesta>(`/api/calendario/vencimientos?mes=${this.mes()}&ambito=${this.ambito()}`));
      this.datos.set(r);
    } catch (e) { this.error.set(mensajeError(e)); }
  }

  protected ir(n: number): void { this.mes.set(moverMes(this.mes(), n)); this.elegido.set(null); void this.cargar(); }
  protected hoy(): void { this.mes.set(new Date().toISOString().slice(0, 7)); this.elegido.set(null); void this.cargar(); }
  protected cambiarAmbito(a: 'mios' | 'unidad'): void { this.ambito.set(a); this.elegido.set(null); void this.cargar(); }

  protected fechaLarga(f: string): string { return `${Number(f.slice(8))} de ${MESES[Number(f.slice(5, 7)) - 1]}`; }
  protected fechaCorta(f: string): string { return `${f.slice(8)}/${f.slice(5, 7)}`; }

  protected async ics(): Promise<void> {
    this.bajando.set(true);
    try { await bajarArchivo(this.http, `/api/calendario/vencimientos.ics?ambito=${this.ambito()}`, 'vencimientos.ics'); }
    catch (e) { this.error.set(mensajeError(e)); } finally { this.bajando.set(false); }
  }
}
