import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, computed, effect, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, NavigationError, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter } from 'rxjs';
import { ConfiguracionService, Tema } from '@core/configuracion.service';
import { SesionService } from '@core/sesion.service';
import { Icono } from '@shared/icono';
import { Tostadas } from './tostadas';
import { ConfirmacionTarjeta } from '@shared/confirmacion-tarjeta';
import { Campana } from './campana';
import { Recorrido, RecorridoService } from '@shared/recorrido';
import { VersionService } from '@core/version';

/** Segundos antes del cierre por inactividad en que se avisa y se ofrece seguir conectado (WCAG 2.2.1). */
const AVISO_SESION = 120;

@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, Icono, Tostadas, Campana, ConfirmacionTarjeta, Recorrido],
  templateUrl: './shell.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    class: 'app',
    '[class.menu-compacto]': 'menuCompacto()',
    '(document:pointerdown)': 'actividad()',
    '(document:keydown)': 'actividad()',
    '(document:keydown.escape)': 'escape()',
  },
})
export class Shell {
  protected readonly sesion = inject(SesionService);
  protected readonly config = inject(ConfiguracionService);
  private readonly router = inject(Router);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  protected readonly recorrido = inject(RecorridoService);
  protected readonly version = inject(VersionService);
  protected readonly menuAbierto = signal(false);
  /** Menú lateral reducido a íconos (pantallas de escritorio); la preferencia se recuerda en este navegador. */
  protected readonly menuCompacto = signal(Shell.leerCompacto());
  protected readonly accesibilidad = signal(false);
  protected readonly escala = signal(1);
  protected readonly titulo = signal('');
  private readonly ultimaActividad = signal(Date.now());
  private readonly ahora = signal(Date.now());

  private readonly btnMenu = viewChild<ElementRef<HTMLButtonElement>>('btnMenu');
  private readonly btnApariencia = viewChild<ElementRef<HTMLButtonElement>>('btnApariencia');
  private readonly dlgSesion = viewChild<ElementRef<HTMLDialogElement>>('dlgSesion');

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
  /** El aviso de cierre se muestra durante los últimos dos minutos. */
  protected readonly avisoSesion = computed(() => this.restante() <= AVISO_SESION && this.restante() > 0 && this.sesion.autenticado());

  constructor() {
    // En la demostración se ofrece el recorrido guiado la primera vez.
    setTimeout(() => void this.recorrido.ofrecer(), 900);
    const destruir = inject(DestroyRef);
    let rutaAnterior = this.router.url.split('?')[0];
    this.router.events.pipe(filter((e) => e instanceof NavigationEnd), takeUntilDestroyed()).subscribe(() => {
      this.menuAbierto.set(false);
      void this.version.revisar();
      this.titulo.set(this.tituloActual());
      // Al cambiar de pantalla (no solo de filtros), el foco pasa al contenido para que el lector anuncie la nueva página.
      const ruta = this.router.url.split('?')[0];
      if (ruta !== rutaAnterior) {
        rutaAnterior = ruta;
        setTimeout(() => this.host.nativeElement.querySelector<HTMLElement>('#contenido-principal')?.focus({ preventScroll: true }));
      }
    });
    this.titulo.set(this.tituloActual());
    const intervalo = setInterval(() => {
      this.ahora.set(Date.now());
      if (this.restante() === 0 && this.sesion.autenticado()) void this.sesion.salir('inactividad');
    }, 1000);
    destruir.onDestroy(() => clearInterval(intervalo));
    // Una pestaña abierta antes de publicar pide pantallas que ya no existen en el servidor: se carga la página completa.
    this.router.events.pipe(filter((e) => e instanceof NavigationError), takeUntilDestroyed()).subscribe((e) => {
      if (/dynamically imported module|Loading chunk|Importing a module script failed/i.test(String(e.error?.message ?? e.error))) location.assign(e.url);
    });
    // Si se publicó una versión nueva con la pestaña abierta, se ofrece recargar (al navegar y cada cinco minutos).
    const vigilarVersion = setInterval(() => void this.version.revisar(), 300_000);
    destruir.onDestroy(() => clearInterval(vigilarVersion));
    try { this.cambiarEscala(Number(localStorage.getItem('sgdi.escala') ?? 1)); } catch { /* sin almacenamiento */ }

    // Aviso modal de cierre de sesión: se abre a los dos minutos del cierre y se cierra al haber actividad.
    effect(() => {
      const dlg = this.dlgSesion()?.nativeElement;
      if (!dlg) return;
      const aviso = this.avisoSesion();
      if (aviso && !dlg.open) dlg.showModal();
      else if (!aviso && dlg.open) dlg.close();
    });
  }

  protected actividad(): void {
    this.ultimaActividad.set(Date.now());
  }

  protected seguirConectado(): void {
    this.actividad();
    this.dlgSesion()?.nativeElement.close();
  }

  private static leerCompacto(): boolean {
    try { return localStorage.getItem('sgdi.menu') === 'compacto'; } catch { return false; }
  }

  protected alternarCompacto(): void {
    this.menuCompacto.update((v) => !v);
    try { localStorage.setItem('sgdi.menu', this.menuCompacto() ? 'compacto' : 'amplio'); } catch { /* sin almacenamiento */ }
  }

  protected alternarMenu(): void {
    this.menuAbierto.set(!this.menuAbierto());
    if (this.menuAbierto()) setTimeout(() => this.host.nativeElement.querySelector<HTMLElement>('#menu a')?.focus());
  }

  protected alternarApariencia(): void {
    this.accesibilidad.set(!this.accesibilidad());
    if (this.accesibilidad()) setTimeout(() => this.host.nativeElement.querySelector<HTMLElement>('#pop-apariencia button')?.focus());
  }

  /** Escape cierra el menú móvil o el panel de apariencia y devuelve el foco a su botón. */
  protected escape(): void {
    if (this.menuAbierto()) {
      this.menuAbierto.set(false);
      this.btnMenu()?.nativeElement.focus();
    }
    if (this.accesibilidad()) {
      this.accesibilidad.set(false);
      this.btnApariencia()?.nativeElement.focus();
    }
  }

  protected cambiarTema(t: Tema): void {
    this.config.aplicarTema(t);
  }

  protected cambiarEscala(e: number): void {
    this.escala.set(e);
    // La escala multiplica el tamaño fluido de la raíz (styles.css), en lugar de fijarlo con un porcentaje.
    document.documentElement.style.setProperty('--escala', String(e));
    try { localStorage.setItem('sgdi.escala', String(e)); } catch { /* sin almacenamiento */ }
  }

  private tituloActual(): string {
    const url = this.router.url.split('?')[0];
    return this.sesion.menu().find((o) => url.startsWith(o.ruta))?.titulo ?? (url.startsWith('/perfil') ? 'Mi perfil' : url.startsWith('/manual') ? 'Manual interactivo' : '');
  }
}
