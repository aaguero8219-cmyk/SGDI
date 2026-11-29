import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, inject, signal } from '@angular/core';
import { NavigationEnd, Router } from '@angular/router';
import { filter, firstValueFrom } from 'rxjs';
import { Pagina } from '@core/modelos';
import { HacePipe } from '@shared/comunes';
import { Icono } from '@shared/icono';

interface Aviso { id: string; tipo: string; titulo: string; mensaje: string | null; enlace: string | null; leida: boolean; correo: string; creadoEn: string; }

/** Campana de avisos del encabezado: contador (se actualiza cada minuto y al navegar) y lista de los últimos avisos. */
@Component({
  selector: 'app-campana',
  imports: [Icono, HacePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { style: 'position:relative;display:inline-flex', '(document:pointerdown)': 'fuera($event)', '(document:keydown.escape)': 'abierta.set(false)' },
  template: `
    <button class="btn-icono" type="button" (click)="alternar()" [attr.aria-expanded]="abierta()"
      [attr.aria-label]="conteo() ? conteo() + ' avisos sin leer' : 'Avisos'" [title]="conteo() ? conteo() + ' avisos sin leer' : 'Avisos'">
      <app-icono nombre="bell" />
      @if (conteo()) { <span class="globo" aria-hidden="true">{{ conteo() > 99 ? '99+' : conteo() }}</span> }
    </button>
    @if (abierta()) {
      <div class="tarjeta pop avisos" role="dialog" aria-label="Avisos">
        <div class="fila-btn" style="justify-content:space-between;margin-bottom:.4rem">
          <h3 style="font-size:.95rem">Avisos</h3>
          @if (conteo()) { <button class="btn fantasma chico" type="button" (click)="leerTodas()">Marcar todo como leído</button> }
        </div>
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
  `,
})
export class Campana {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  protected readonly conteo = signal(0);
  protected readonly abierta = signal(false);
  protected readonly lista = signal<Aviso[]>([]);

  constructor() {
    void this.contar();
    const intervalo = setInterval(() => void this.contar(), 60_000);
    const sub = this.router.events.pipe(filter((e) => e instanceof NavigationEnd)).subscribe(() => void this.contar());
    inject(DestroyRef).onDestroy(() => { clearInterval(intervalo); sub.unsubscribe(); });
  }

  private async contar(): Promise<void> {
    try { this.conteo.set((await firstValueFrom(this.http.get<{ noLeidas: number }>('/api/notificaciones/conteo'))).noLeidas); }
    catch { /* sin sesión o sin conexión */ }
  }

  protected async alternar(): Promise<void> {
    this.abierta.set(!this.abierta());
    if (this.abierta())
      this.lista.set((await firstValueFrom(this.http.get<Pagina<Aviso>>('/api/notificaciones', { params: { tamano: 12 } }))).elementos);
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
    this.lista.update((l) => l.map((a) => ({ ...a, leida: true })));
  }
}
