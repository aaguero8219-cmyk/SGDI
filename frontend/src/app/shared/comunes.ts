import { ChangeDetectionStrategy, Component, ElementRef, Pipe, PipeTransform, computed, effect, inject, input, model, output, viewChild } from '@angular/core';
import { ConfiguracionService } from '@core/configuracion.service';
import { Icono } from './icono';

/** Fecha según el formato y la zona horaria parametrizados. */
@Pipe({ name: 'fecha' })
export class FechaPipe implements PipeTransform {
  private readonly config = inject(ConfiguracionService);

  transform(valor: string | null | undefined, conHora = true): string {
    if (!valor) return '—';
    // Fechas sin hora (yyyy-MM-dd) son de calendario: no se convierten de zona (si no, se correrían un día).
    const soloFecha = /^(\d{4})-(\d{2})-(\d{2})$/.exec(valor);
    if (soloFecha) return this.config.formatoFecha().replace('dd', soloFecha[3]).replace('MM', soloFecha[2]).replace('yyyy', soloFecha[1]);
    const d = new Date(valor);
    if (Number.isNaN(d.getTime())) return '—';
    const zona = this.config.zonaHoraria();
    const partes = Object.fromEntries(
      new Intl.DateTimeFormat('es-CR', { timeZone: zona, year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })
        .formatToParts(d).map((p) => [p.type, p.value]),
    ) as Record<string, string>;
    const fecha = this.config.formatoFecha().replace('dd', partes['day']).replace('MM', partes['month']).replace('yyyy', partes['year']);
    return conHora ? `${fecha} ${partes['hour']}:${partes['minute']}` : fecha;
  }
}

/** Tiempo relativo («hace 5 min»). */
@Pipe({ name: 'hace' })
export class HacePipe implements PipeTransform {
  private readonly rtf = new Intl.RelativeTimeFormat('es', { numeric: 'auto' });
  transform(valor: string | null | undefined): string {
    if (!valor) return 'nunca';
    const s = (new Date(valor).getTime() - Date.now()) / 1000;
    const a = Math.abs(s);
    if (a < 60) return this.rtf.format(Math.round(s), 'second');
    if (a < 3600) return this.rtf.format(Math.round(s / 60), 'minute');
    if (a < 86400) return this.rtf.format(Math.round(s / 3600), 'hour');
    return this.rtf.format(Math.round(s / 86400), 'day');
  }
}

@Component({
  selector: 'app-paginador',
  imports: [Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <nav class="paginador" aria-label="Paginación">
      <span class="pequeno tenue" aria-live="polite">{{ desde() }}–{{ hasta() }} de {{ total() > 10000 ? 'más de 10 000' : total() }}</span>
      <div class="fila-btn">
        <button class="btn sec chico" type="button" [disabled]="pagina() <= 1" (click)="pagina.set(pagina() - 1)" aria-label="Página anterior">
          <app-icono nombre="chevron-left" [tam]="16" />
        </button>
        <span class="pequeno">Página {{ pagina() }} de {{ paginas() }}</span>
        <button class="btn sec chico" type="button" [disabled]="pagina() >= paginas()" (click)="pagina.set(pagina() + 1)" aria-label="Página siguiente">
          <app-icono nombre="chevron-right" [tam]="16" />
        </button>
      </div>
    </nav>
  `,
})
export class Paginador {
  readonly pagina = model(1);
  readonly total = input(0);
  readonly tamano = input(25);
  readonly paginas = computed(() => Math.max(1, Math.ceil(Math.min(this.total(), 10000) / this.tamano())));
  readonly desde = computed(() => (this.total() === 0 ? 0 : (this.pagina() - 1) * this.tamano() + 1));
  readonly hasta = computed(() => Math.min(this.total(), this.pagina() * this.tamano()));
}

/** Panel lateral deslizante (detalle de usuario, evento, rol…). Cierra con Escape o clic fuera. */
@Component({
  selector: 'app-cajon',
  imports: [Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(document:keydown.escape)': 'abierto() && cerrar.emit()' },
  template: `
    @if (abierto()) {
      <div class="cajon-fondo" (click)="cerrar.emit()"></div>
      <aside class="cajon" role="dialog" aria-modal="true" aria-labelledby="tit-cajon" #panel tabindex="-1" (keydown.tab)="atrapar($event)" (keydown.shift.tab)="atrapar($event)">
        <header class="cajon-cab">
          <div>
            @if (ceja()) { <span class="etiqueta">{{ ceja() }}</span> }
            <h2 id="tit-cajon" style="font-size:1.15rem;margin-top:2px">{{ titulo() }}</h2>
          </div>
          <button class="cerrar" type="button" (click)="cerrar.emit()" aria-label="Cerrar"><app-icono nombre="x" /></button>
        </header>
        <div class="cajon-cuerpo"><ng-content /></div>
      </aside>
    }
  `,
})
export class Cajon {
  readonly abierto = input(false);
  readonly titulo = input('');
  readonly ceja = input('');
  readonly cerrar = output<void>();
  private readonly panel = viewChild<ElementRef<HTMLElement>>('panel');
  /** Elemento que tenía el foco al abrir: lo recupera al cerrar (WCAG 2.4.3). */
  private anterior: HTMLElement | null = null;

  constructor() {
    effect(() => {
      const panel = this.panel()?.nativeElement;
      if (panel) {
        const activo = document.activeElement;
        if (!this.anterior && activo instanceof HTMLElement && !panel.contains(activo)) this.anterior = activo;
        panel.focus();
      } else if (this.anterior) {
        const anterior = this.anterior;
        this.anterior = null;
        if (anterior.isConnected) anterior.focus();
      }
    });
  }

  /** Mantiene el foco dentro del cajón mientras está abierto (es modal). */
  protected atrapar(ev: Event): void {
    const panel = this.panel()?.nativeElement;
    if (!panel) return;
    const enfocables = Array.from(panel.querySelectorAll<HTMLElement>('a[href], button:not([disabled]), input:not([disabled]):not([type="hidden"]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])'))
      .filter((e) => e.offsetParent !== null);
    if (!enfocables.length) { ev.preventDefault(); return; }
    const primero = enfocables[0];
    const ultimo = enfocables[enfocables.length - 1];
    const atras = (ev as KeyboardEvent).shiftKey;
    const activo = document.activeElement;
    if (atras && (activo === primero || activo === panel)) { ev.preventDefault(); ultimo.focus(); }
    else if (!atras && activo === ultimo) { ev.preventDefault(); primero.focus(); }
  }
}

/** Estado vacío o de carga uniforme para listas. */
@Component({
  selector: 'app-vacio',
  imports: [Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="vacio" role="status">
      <app-icono [nombre]="icono()" [tam]="28" />
      <b>{{ titulo() }}</b>
      @if (texto()) { <p class="pequeno tenue">{{ texto() }}</p> }
      <ng-content />
    </div>
  `,
})
export class Vacio {
  readonly icono = input('inbox');
  readonly titulo = input('Sin resultados');
  readonly texto = input('');
}
