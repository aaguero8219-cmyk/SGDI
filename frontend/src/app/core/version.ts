import { Injectable, signal } from '@angular/core';

/** Nombre del paquete principal (main-<hash>.js) que cargó esta pestaña; null en desarrollo, donde no lleva hash. */
function paqueteActual(): string | null {
  const src = [...document.scripts].map((s) => s.src).find((s) => /\/main-[A-Za-z0-9]+\.js$/.test(s));
  return src ? src.slice(src.lastIndexOf('/') + 1) : null;
}

/**
 * Detecta que se publicó una versión nueva mientras la pestaña seguía abierta. Una pestaña vieja sigue con el código y
 * los datos en memoria de antes (por ejemplo, áreas que ya no existen) hasta que se recarga, así que se le avisa a la persona.
 */
@Injectable({ providedIn: 'root' })
export class VersionService {
  private readonly actual = paqueteActual();
  private ultima = 0;
  readonly nueva = signal(false);

  /** Compara el paquete de esta pestaña con el que sirve hoy el sitio. Como mucho una consulta por minuto. */
  async revisar(): Promise<void> {
    if (!this.actual || this.nueva() || Date.now() - this.ultima < 60_000) return;
    this.ultima = Date.now();
    try {
      const html = await (await fetch('/index.html', { cache: 'no-store' })).text();
      const publicado = /main-[A-Za-z0-9]+\.js/.exec(html)?.[0];
      if (publicado && publicado !== this.actual) this.nueva.set(true);
    } catch { /* sin red: se reintenta después */ }
  }

  recargar(): void {
    location.reload();
  }
}
