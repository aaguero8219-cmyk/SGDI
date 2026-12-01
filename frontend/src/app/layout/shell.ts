import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter } from 'rxjs';
import { ConfiguracionService, Tema } from '@core/configuracion.service';
import { SesionService } from '@core/sesion.service';
import { Icono } from '@shared/icono';
import { Tostadas } from './tostadas';
import { ConfirmacionTarjeta } from '@shared/confirmacion-tarjeta';
import { Campana } from './campana';

@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, Icono, Tostadas, Campana, ConfirmacionTarjeta],
  templateUrl: './shell.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    class: 'app',
    '(document:pointerdown)': 'actividad()',
    '(document:keydown)': 'actividad()',
    '(document:keydown.escape)': 'menuAbierto.set(false); accesibilidad.set(false)',
  },
})
export class Shell {
  protected readonly sesion = inject(SesionService);
  protected readonly config = inject(ConfiguracionService);
  private readonly router = inject(Router);

  protected readonly menuAbierto = signal(false);
  protected readonly accesibilidad = signal(false);
  protected readonly escala = signal(1);
  protected readonly titulo = signal('');
  private readonly ultimaActividad = signal(Date.now());
  private readonly ahora = signal(Date.now());

  protected readonly grupos = computed(() => {
    const mapa = new Map<string, ReturnType<SesionService['menu']>>();
    for (const o of this.sesion.menu()) mapa.set(o.grupo, [...(mapa.get(o.grupo) ?? []), o]);
    return [...mapa.entries()].map(([grupo, opciones]) => ({ grupo, opciones }));
  });

  protected readonly iniciales = computed(() =>
    (this.sesion.usuario()?.nombreCompleto ?? '?').split(/\s+/).filter(Boolean).slice(0, 2).map((p) => p[0]).join('').toUpperCase(),
  );

  /** Segundos que faltan para el cierre por inactividad (parametrizable). */
  protected readonly restante = computed(() => {
    const limite = this.config.minutosInactividad() * 60_000;
    return Math.max(0, Math.round((this.ultimaActividad() + limite - this.ahora()) / 1000));
  });
  protected readonly reloj = computed(() => {
    const s = this.restante();
    return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;
  });

  constructor() {
    const destruir = inject(DestroyRef);
    this.router.events.pipe(filter((e) => e instanceof NavigationEnd), takeUntilDestroyed()).subscribe(() => {
      this.menuAbierto.set(false);
      this.titulo.set(this.tituloActual());
    });
    this.titulo.set(this.tituloActual());
    const intervalo = setInterval(() => {
      this.ahora.set(Date.now());
      if (this.restante() === 0 && this.sesion.autenticado()) void this.sesion.salir('inactividad');
    }, 1000);
    destruir.onDestroy(() => clearInterval(intervalo));
    try { this.cambiarEscala(Number(localStorage.getItem('sgdi.escala') ?? 1)); } catch { /* sin almacenamiento */ }
  }

  protected actividad(): void {
    this.ultimaActividad.set(Date.now());
  }

  protected cambiarTema(t: Tema): void {
    this.config.aplicarTema(t);
  }

  protected cambiarEscala(e: number): void {
    this.escala.set(e);
    document.documentElement.style.fontSize = `${e * 100}%`;
    try { localStorage.setItem('sgdi.escala', String(e)); } catch { /* sin almacenamiento */ }
  }

  private tituloActual(): string {
    const url = this.router.url.split('?')[0];
    return this.sesion.menu().find((o) => url.startsWith(o.ruta))?.titulo ?? (url.startsWith('/perfil') ? 'Mi perfil' : '');
  }
}
