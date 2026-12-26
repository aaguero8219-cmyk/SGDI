import { Injectable, signal } from '@angular/core';

interface EventoInstalacion extends Event { prompt: () => Promise<void>; userChoice: Promise<{ outcome: 'accepted' | 'dismissed' }>; }

const OCULTO = 'sgdi.portal.instalar.oculto';
const MANIFIESTO_PERSONAL = '/manifest.webmanifest';
const MANIFIESTO_PORTAL = '/api/publico/portal.webmanifest';

/** Captura el aviso de instalación lo antes posible (llega una sola vez, a veces antes de que exista el portal). */
let pendiente: EventoInstalacion | null = null;
const avisos = new Set<(e: EventoInstalacion | null) => void>();
if (typeof window !== 'undefined') {
  addEventListener('beforeinstallprompt', (e) => { e.preventDefault(); pendiente = e as EventoInstalacion; avisos.forEach((f) => f(pendiente)); });
  addEventListener('appinstalled', () => { pendiente = null; avisos.forEach((f) => f(null)); });
}

/** Pone el manifiesto que corresponde a la página: el del portal ciudadano o el de la aplicación del personal. */
export function manifiestoPara(ruta: string): void {
  const portal = /^\/(portal|consulta|verificar)(\/|$|\?)/.test(ruta);
  const enlace = document.querySelector<HTMLLinkElement>('link[rel="manifest"]');
  const href = portal ? MANIFIESTO_PORTAL : MANIFIESTO_PERSONAL;
  if (enlace && enlace.getAttribute('href') !== href) enlace.setAttribute('href', href);
  document.querySelector('meta[name="apple-mobile-web-app-title"]')?.setAttribute('content', portal ? 'Portal' : 'SGDI');
}

/**
 * Instalación del portal como aplicación del celular: en Android y en Chrome o Edge de escritorio usa el aviso nativo;
 * en iPhone y iPad (Safari no tiene aviso) explica cómo agregarlo a la pantalla de inicio.
 */
@Injectable({ providedIn: 'root' })
export class InstalacionService {
  /** Ya corre como aplicación instalada (pantalla completa, sin barra del navegador). */
  readonly instalada = signal(typeof matchMedia !== 'undefined' && (matchMedia('(display-mode: standalone)').matches || (navigator as Navigator & { standalone?: boolean }).standalone === true));
  /** El navegador ofrece instalarla con un toque. */
  readonly disponible = signal(pendiente !== null);
  /** iPhone o iPad en Safari: se instala a mano desde «Compartir». */
  readonly ios = signal(typeof navigator !== 'undefined' && /iphone|ipad|ipod/i.test(navigator.userAgent) && !/crios|fxios|edgios/i.test(navigator.userAgent));
  readonly oculto = signal(typeof localStorage !== 'undefined' && localStorage.getItem(OCULTO) === '1');

  constructor() {
    avisos.add((e) => { this.disponible.set(e !== null); if (e === null) this.instalada.set(true); });
  }

  /** Muestra el aviso nativo. Devuelve true si la persona aceptó. */
  async instalar(): Promise<boolean> {
    const e = pendiente;
    if (!e) return false;
    await e.prompt();
    const r = await e.userChoice.catch(() => ({ outcome: 'dismissed' as const }));
    pendiente = null;
    this.disponible.set(false);
    return r.outcome === 'accepted';
  }

  ocultar(): void {
    this.oculto.set(true);
    try { localStorage.setItem(OCULTO, '1'); } catch { /* modo privado */ }
  }
}
