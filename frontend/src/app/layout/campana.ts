import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, inject, signal, viewChild } from '@angular/core';
import { NavigationEnd, Router } from '@angular/router';
import { filter, firstValueFrom } from 'rxjs';
import { Pagina } from '@core/modelos';
import { HacePipe } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { ResumenIngresoService } from './resumen-ingreso';

interface Aviso { id: string; tipo: string; titulo: string; mensaje: string | null; enlace: string | null; leida: boolean; correo: string; creadoEn: string; }

/** Avisos que llegan mientras la persona trabaja: se muestran como ventana emergente sobre la pantalla. */
const EMERGENTES = 'sgdi-avisos-emergentes';
const SEGUNDOS_EMERGENTE = 15;

/**
 * Campana de avisos del encabezado: contador (se actualiza cada 30 segundos y al navegar), lista de los últimos avisos
 * y ventanas emergentes para los avisos que llegan durante la sesión (los que ya estaban al entrar no saltan).
 */
@Component({
  selector: 'app-campana',
  imports: [Icono, HacePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { style: 'position:relative;display:inline-flex', '(document:pointerdown)': 'fuera($event)', '(document:keydown.escape)': 'escape()' },
  template: `
    <button #boton class="btn-icono" type="button" (click)="alternar()" [attr.aria-expanded]="abierta()" aria-controls="pop-avisos"
      [attr.aria-label]="conteo() ? conteo() + ' avisos sin leer' : 'Avisos'" [title]="conteo() ? conteo() + ' avisos sin leer' : 'Avisos'">
      <app-icono nombre="bell" />
      @if (conteo()) { <span class="globo" aria-hidden="true">{{ conteo() > 99 ? '99+' : conteo() }}</span> }
    </button>
    @if (abierta()) {
      <div class="tarjeta pop avisos" id="pop-avisos" role="dialog" aria-labelledby="tit-avisos">
        <div class="fila-btn" style="justify-content:space-between;margin-bottom:.4rem">
          <h3 id="tit-avisos" tabindex="-1" style="font-size:.95rem">Avisos</h3>
          @if (conteo()) { <button class="btn fantasma chico" type="button" (click)="leerTodas()">Marcar todo como leído</button> }
        </div>
        <label class="interruptor pequeno" style="margin-bottom:.5rem">
          <input type="checkbox" [checked]="emergentes()" (change)="cambiarEmergentes($any($event.target).checked)" />
          <span>Mostrar los avisos nuevos en una ventana emergente</span>
        </label>
        <button class="btn sec chico" type="button" style="width:100%;margin-bottom:.5rem" (click)="verResumen()"><app-icono nombre="list-checks" [tam]="14" />Ver mis pendientes y avisos</button>
        <ul class="lista-avisos">
          @for (a of lista(); track a.id) {
            <li [class.nuevo]="!a.leida">
              <button type="button" (click)="abrir(a)">
                <b>{{ a.titulo }}</b>
                @if (a.mensaje) { <small>{{ a.mensaje }}</small> }
                <small class="tenue">{{ a.creadoEn | hace }}@if (a.correo === 'Enviado') { · también por correo }</small>
              </button>
            </li>
          } @empty { <li class="tenue pequeno" style="padding:1rem 0;text-align:center">No tiene avisos.</li> }
        </ul>
      </div>
    }
    <div class="avisos-emergentes" role="status" aria-live="polite" (mouseenter)="pausar()" (mouseleave)="reanudar()" (focusin)="pausar()" (focusout)="reanudar()">
      @for (a of emergentes_(); track a.id) {
        <div class="aviso-emergente" [attr.aria-label]="'Nuevo aviso: ' + a.titulo">
          <span class="ae-icono" aria-hidden="true"><app-icono nombre="bell-ring" [tam]="18" /></span>
          <div class="ae-texto">
            <small class="ae-tipo">Nuevo aviso</small>
            <b>{{ a.titulo }}</b>
            @if (a.mensaje) { <p>{{ a.mensaje }}</p> }
            <div class="fila-btn">
              <button class="btn primario chico" type="button" (click)="verEmergente(a)">{{ a.enlace ? 'Ver' : 'Marcar como leído' }}</button>
              <button class="btn fantasma chico" type="button" (click)="cerrarEmergente(a.id)">Después</button>
            </div>
          </div>
          <button class="cerrar" type="button" (click)="cerrarEmergente(a.id)" aria-label="Cerrar aviso"><app-icono nombre="x" [tam]="14" /></button>
        </div>
      }
      @if (masNuevos()) {
        <button class="aviso-emergente ae-mas" type="button" (click)="verTodos()">
          <app-icono nombre="bell" [tam]="16" />Y {{ masNuevos() }} {{ masNuevos() === 1 ? 'aviso nuevo más' : 'avisos nuevos más' }}: ver todos
        </button>
      }
    </div>
  `,
})
export class Campana {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  protected readonly conteo = signal(0);
  protected readonly abierta = signal(false);
  protected readonly lista = signal<Aviso[]>([]);
  private readonly boton = viewChild<ElementRef<HTMLButtonElement>>('boton');
  private readonly resumen = inject(ResumenIngresoService);

  protected readonly emergentes = signal(localStorage.getItem(EMERGENTES) !== 'no');
  /** Ventanas emergentes visibles (como mucho tres) y cuántos avisos nuevos más llegaron. */
  protected readonly emergentes_ = signal<Aviso[]>([]);
  protected readonly masNuevos = signal(0);
  /** Avisos ya conocidos en esta sesión: no vuelven a saltar. */
  private readonly conocidos = new Set<string>();
  private iniciado = false;
  private readonly temporizadores = new Map<string, ReturnType<typeof setTimeout>>();
  private pausado = false;

  protected verResumen(): void { this.abierta.set(false); this.resumen.abrir(); }

  constructor() {
    void this.contar();
    const intervalo = setInterval(() => void this.contar(), 30_000);
    const sub = this.router.events.pipe(filter((e) => e instanceof NavigationEnd)).subscribe(() => void this.contar());
    inject(DestroyRef).onDestroy(() => {
      clearInterval(intervalo); sub.unsubscribe();
      for (const t of this.temporizadores.values()) clearTimeout(t);
    });
  }

  private async contar(): Promise<void> {
    try {
      const n = (await firstValueFrom(this.http.get<{ noLeidas: number }>('/api/notificaciones/conteo'))).noLeidas;
      const antes = this.conteo();
      this.conteo.set(n);
      if (!this.iniciado || n > antes) await this.buscarNuevos();
    } catch { /* sin sesión o sin conexión */ }
  }

  /** La primera vez solo registra los avisos pendientes (ya los resume el panel de ingreso); después, los nuevos saltan. */
  private async buscarNuevos(): Promise<void> {
    const sinLeer = (await firstValueFrom(this.http.get<Pagina<Aviso>>('/api/notificaciones', { params: { soloNoLeidas: true, tamano: 10 } }))).elementos;
    const nuevos = sinLeer.filter((a) => !this.conocidos.has(a.id));
    for (const a of nuevos) this.conocidos.add(a.id);
    if (!this.iniciado) { this.iniciado = true; return; }
    if (!nuevos.length || !this.emergentes()) return;
    // Del más viejo al más reciente, para que el último quede abajo; si llegan muchos, se resumen.
    const visibles = [...this.emergentes_(), ...nuevos.reverse()];
    const quedan = visibles.slice(-3);
    for (const a of visibles) if (!quedan.includes(a)) this.quitarTemporizador(a.id);
    this.masNuevos.update((m) => m + visibles.length - quedan.length);
    this.emergentes_.set(quedan);
    for (const a of quedan) if (!this.temporizadores.has(a.id) && !this.pausado) this.programar(a.id);
  }

  protected cambiarEmergentes(si: boolean): void {
    this.emergentes.set(si);
    if (si) localStorage.removeItem(EMERGENTES); else { localStorage.setItem(EMERGENTES, 'no'); this.cerrarTodos(); }
  }

  /** «Ver» marca el aviso como leído y lleva a su pantalla. */
  protected async verEmergente(a: Aviso): Promise<void> {
    this.cerrarEmergente(a.id);
    await this.abrir(a);
  }

  protected verTodos(): void {
    this.cerrarTodos();
    void this.alternar();
  }

  /** Cerrar o «Después» solo quita la ventana: el aviso sigue sin leer en la campana. */
  protected cerrarEmergente(id: string): void {
    this.quitarTemporizador(id);
    this.emergentes_.update((l) => l.filter((a) => a.id !== id));
    if (!this.emergentes_().length) this.masNuevos.set(0);
  }

  private cerrarTodos(): void {
    for (const t of this.temporizadores.values()) clearTimeout(t);
    this.temporizadores.clear();
    this.emergentes_.set([]);
    this.masNuevos.set(0);
  }

  /** El cierre automático se detiene mientras el puntero o el foco están sobre las ventanas (WCAG 2.2.1). */
  protected pausar(): void {
    this.pausado = true;
    for (const t of this.temporizadores.values()) clearTimeout(t);
    this.temporizadores.clear();
  }

  protected reanudar(): void {
    this.pausado = false;
    for (const a of this.emergentes_()) this.programar(a.id);
  }

  private programar(id: string): void {
    this.quitarTemporizador(id);
    this.temporizadores.set(id, setTimeout(() => this.cerrarEmergente(id), SEGUNDOS_EMERGENTE * 1000));
  }

  private quitarTemporizador(id: string): void {
    const t = this.temporizadores.get(id);
    if (t) clearTimeout(t);
    this.temporizadores.delete(id);
  }

  protected async alternar(): Promise<void> {
    this.abierta.set(!this.abierta());
    if (this.abierta()) {
      // El foco entra al panel para que el teclado y el lector de pantalla lleguen a los avisos.
      setTimeout(() => this.host.nativeElement.querySelector<HTMLElement>('#pop-avisos button, #pop-avisos h3')?.focus());
      this.lista.set((await firstValueFrom(this.http.get<Pagina<Aviso>>('/api/notificaciones', { params: { tamano: 12 } }))).elementos);
    }
  }

  /** Escape cierra el panel y devuelve el foco a la campana. */
  protected escape(): void {
    if (!this.abierta()) return;
    this.abierta.set(false);
    this.boton()?.nativeElement.focus();
  }

  protected fuera(ev: Event): void {
    if (this.abierta() && !this.host.nativeElement.contains(ev.target as Node)) this.abierta.set(false);
  }

  protected async abrir(a: Aviso): Promise<void> {
    this.abierta.set(false);
    if (!a.leida) {
      await firstValueFrom(this.http.post(`/api/notificaciones/${a.id}/leer`, {})).catch(() => undefined);
      this.conteo.update((n) => Math.max(0, n - 1));
    }
    if (a.enlace) void this.router.navigateByUrl(a.enlace);
  }

  protected async leerTodas(): Promise<void> {
    await firstValueFrom(this.http.post('/api/notificaciones/leer-todas', {}));
    this.conteo.set(0);
    this.cerrarTodos();
    this.lista.update((l) => l.map((a) => ({ ...a, leida: true })));
  }
}
