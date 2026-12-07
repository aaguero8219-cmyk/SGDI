import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';

type EstadoChequeo = 'Ok' | 'Aviso' | 'Error';
interface Chequeo { id: string; grupo: string; titulo: string; estado: EstadoChequeo; detalle: string; accion: string | null; }
interface Resultado { revisado: string; entorno: string; errores: number; avisos: number; chequeos: Chequeo[]; }

const ICONO: Record<EstadoChequeo, string> = { Ok: 'circle-check', Aviso: 'triangle-alert', Error: 'circle-x' };
const CLASE: Record<EstadoChequeo, string> = { Ok: 'ok', Aviso: 'aviso', Error: 'error' };

/** Lista de lo que falta para operar en producción: lo que sigue en modo de pruebas o sin configurar. */
@Component({
  selector: 'app-preparacion',
  imports: [Icono, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Seguridad y cumplimiento</div><h1>Preparación para producción</h1>
        <p>Revisa la configuración del servidor: lo que sigue en modo de pruebas, las claves, la firma digital, el correo y los respaldos. No muestra valores secretos.</p></div>
      <button class="btn sec" type="button" (click)="revisar()" [disabled]="cargando()"><app-icono nombre="refresh-cw" [tam]="16" />Revisar de nuevo</button>
    </div>
    @if (r(); as x) {
      <div class="rejilla r-3" style="margin-bottom:1.2rem">
        <div class="tarjeta kpi" [class.urgente]="x.errores > 0" [class.ok]="x.errores === 0"><span class="etq"><app-icono nombre="circle-x" />Por resolver</span><span class="val">{{ x.errores }}</span>
          <small>{{ x.errores ? 'impiden operar con seguridad' : 'nada bloquea la salida' }}</small></div>
        <div class="tarjeta kpi" [class.aviso]="x.avisos > 0"><span class="etq"><app-icono nombre="triangle-alert" />Avisos</span><span class="val">{{ x.avisos }}</span><small>funciones opcionales o recomendaciones</small></div>
        <div class="tarjeta kpi"><span class="etq"><app-icono nombre="monitor" />Entorno</span><span class="val" style="font-size:1.1rem">{{ x.entorno }}</span><small>revisado {{ x.revisado | fecha }}</small></div>
      </div>
      @for (g of grupos(); track g.nombre) {
        <section class="tarjeta" style="margin-bottom:1rem">
          <div class="tarjeta-cab"><h2>{{ g.nombre }}</h2></div>
          <ul class="lista">
            @for (c of g.chequeos; track c.id) {
              <li>
                <span class="ico-c" [class]="'ico-c ' + clase(c.estado)"><app-icono [nombre]="icono(c.estado)" /></span>
                <span class="txt"><b>{{ c.titulo }}</b><small>{{ c.detalle }}</small>
                  @if (c.accion && c.estado !== 'Ok') { <small class="tenue"><app-icono nombre="info" [tam]="12" /> {{ c.accion }}</small> }</span>
                <span [class]="'pastilla ' + clase(c.estado)">{{ c.estado === 'Ok' ? 'Listo' : c.estado === 'Aviso' ? 'Aviso' : 'Pendiente' }}</span>
              </li>
            }
          </ul>
        </section>
      }
    } @else if (error()) {
      <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div>
    }
  `,
})
export class Preparacion {
  private readonly http = inject(HttpClient);
  protected readonly r = signal<Resultado | null>(null);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  /** Grupos en el orden en que llegan; dentro de cada uno, primero lo pendiente. */
  protected readonly grupos = computed(() => {
    const orden: Record<EstadoChequeo, number> = { Error: 0, Aviso: 1, Ok: 2 };
    const mapa = new Map<string, Chequeo[]>();
    for (const c of this.r()?.chequeos ?? []) mapa.set(c.grupo, [...(mapa.get(c.grupo) ?? []), c]);
    return [...mapa].map(([nombre, chequeos]) => ({ nombre, chequeos: [...chequeos].sort((a, b) => orden[a.estado] - orden[b.estado]) }));
  });
  protected icono = (e: EstadoChequeo) => ICONO[e];
  protected clase = (e: EstadoChequeo) => CLASE[e];

  constructor() {
    void this.revisar();
  }

  protected async revisar(): Promise<void> {
    this.cargando.set(true);
    try {
      this.r.set(await firstValueFrom(this.http.get<Resultado>('/api/sistema/preparacion')));
      this.error.set('');
    } catch (e) {
      this.error.set(mensajeError(e));
    } finally {
      this.cargando.set(false);
    }
  }
}
