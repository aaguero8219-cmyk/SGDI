import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { SesionCiudadana } from './ciudadano';
import { crearLlave, llavesDisponibles, usarLlave } from './llaves-acceso';
import { DispositivoPush, llaveServidor } from './push.service';

export interface LlaveCiudadana { id: string; nombre: string; creadaEn: string; ultimoUso: string | null; }
/** Archivo que la persona va a adjuntar: uno elegido o compartido, o varias fotos de un documento (se unen en un PDF). */
export interface AdjuntoLocal { id: number; nombre: string; archivo?: File; paginas?: File[]; }

const CACHE_COMPARTIDO = 'sgdi-compartido';
const BORRADOR = 'sgdi.portal.borrador.';
const ENVIO_PENDIENTE = 'sgdi.portal.envio-pendiente';

async function suscripcionActual(): Promise<PushSubscription | null> {
  if (!('serviceWorker' in navigator) || !('PushManager' in window)) return null;
  const reg = await navigator.serviceWorker.getRegistration();
  return (await reg?.pushManager.getSubscription()) ?? null;
}

/** Al cerrar la sesión del portal, este celular deja de recibir los avisos de esa cuenta. */
export async function bajaPushCiudadano(http: HttpClient): Promise<void> {
  try {
    const s = await suscripcionActual();
    if (!s) return;
    await firstValueFrom(http.post('/api/ciudadano/push/baja', { endpoint: s.endpoint })).catch(() => undefined);
    await s.unsubscribe();
  } catch { /* sin push no hay nada que limpiar */ }
}

/**
 * El portal como app del celular: avisos push de los trámites, llaves de acceso (huella o rostro), archivos compartidos
 * hacia el portal desde otras apps y el borrador que se guarda solo en el celular.
 */
@Injectable({ providedIn: 'root' })
export class PortalAppService {
  private readonly http = inject(HttpClient);
  readonly pushSoportado = typeof window !== 'undefined' && 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window;
  readonly llavesSoportadas = llavesDisponibles();
  readonly pushActivo = signal(false);
  readonly dispositivos = signal<DispositivoPush[]>([]);
  readonly llaves = signal<LlaveCiudadana[]>([]);
  /** Lo que llegó con «Compartir › Portal»: archivos y texto, hasta que se use en una solicitud. */
  readonly compartido = signal<{ archivos: File[]; texto: string } | null>(null);

  // ───────────── Avisos push ─────────────

  async cargar(): Promise<void> {
    if (this.pushSoportado) this.pushActivo.set(!!(await suscripcionActual().catch(() => null)));
    this.dispositivos.set(await firstValueFrom(this.http.get<DispositivoPush[]>('/api/ciudadano/push/suscripciones')).catch(() => []));
    this.llaves.set(await firstValueFrom(this.http.get<LlaveCiudadana[]>('/api/ciudadano/llaves')).catch(() => []));
  }

  /** Pide permiso y suscribe este celular. Devuelve un mensaje para la persona si no se pudo. */
  async activarAvisos(): Promise<string | null> {
    if (!this.pushSoportado) return 'Este navegador no admite avisos. En iPhone o iPad, instale el portal en la pantalla de inicio y ábralo desde ahí.';
    const reg = await navigator.serviceWorker.getRegistration();
    if (!reg) return 'La app todavía se está preparando. Recargue la página e intente de nuevo.';
    const permiso = await Notification.requestPermission();
    if (permiso !== 'granted') return 'El celular no dio permiso para mostrar avisos. Puede habilitarlo en la configuración del sitio.';
    const { clavePublica } = await firstValueFrom(this.http.get<{ clavePublica: string }>('/api/ciudadano/push/clave'));
    let s = await reg.pushManager.getSubscription();
    s ??= await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: llaveServidor(clavePublica) });
    const j = s.toJSON();
    await firstValueFrom(this.http.post('/api/ciudadano/push/suscripciones', { endpoint: j.endpoint, keys: { p256dh: j.keys?.['p256dh'], auth: j.keys?.['auth'] } }));
    await this.cargar();
    return null;
  }

  async desactivarAvisos(): Promise<void> { await bajaPushCiudadano(this.http); await this.cargar(); }
  probarAvisos() { return firstValueFrom(this.http.post<{ enviados: number; fallidos: number }>('/api/ciudadano/push/prueba', {})); }

  // ───────────── Llaves de acceso ─────────────

  async crearLlave(nombre: string): Promise<void> {
    const o = await firstValueFrom(this.http.post<{ desafio: string; opciones: Record<string, unknown> }>('/api/ciudadano/llaves/opciones', {}));
    const respuesta = await crearLlave(o.opciones);
    await firstValueFrom(this.http.post('/api/ciudadano/llaves', { desafio: o.desafio, nombre, respuesta }));
    await this.cargar();
  }

  async quitarLlave(id: string): Promise<void> {
    await firstValueFrom(this.http.delete(`/api/ciudadano/llaves/${id}`));
    await this.cargar();
  }

  /** Ingreso con la huella, el rostro o el PIN del celular. */
  async ingresarConLlave(): Promise<SesionCiudadana> {
    const o = await firstValueFrom(this.http.post<{ desafio: string; opciones: Record<string, unknown> }>('/api/ciudadano/llave/opciones', {}));
    const respuesta = await usarLlave(o.opciones);
    return firstValueFrom(this.http.post<SesionCiudadana>('/api/ciudadano/llave', { desafio: o.desafio, respuesta }));
  }

  // ───────────── Compartir hacia el portal ─────────────

  /** Lee lo que el service worker guardó al recibir «Compartir › Portal» y lo borra del celular. */
  async tomarCompartido(): Promise<boolean> {
    if (!('caches' in window)) return false;
    try {
      const cache = await caches.open(CACHE_COMPARTIDO);
      const meta = await cache.match('/compartido/meta');
      if (!meta) return false;
      const m = (await meta.json()) as { cantidad: number; titulo?: string; texto?: string; enlace?: string };
      const archivos: File[] = [];
      for (let i = 0; i < m.cantidad; i++) {
        const r = await cache.match(`/compartido/${i}`);
        if (!r) continue;
        const nombre = decodeURIComponent(r.headers.get('X-Nombre') ?? `archivo-${i + 1}`);
        archivos.push(new File([await r.blob()], nombre, { type: r.headers.get('Content-Type') ?? '' }));
      }
      await caches.delete(CACHE_COMPARTIDO);
      const texto = [m.titulo, m.texto, m.enlace].filter((x) => !!x && x.trim()).join('\n').trim();
      this.compartido.set({ archivos: archivos.slice(0, 3), texto });
      return true;
    } catch { return false; }
  }

  // ───────────── Borrador en el celular ─────────────

  guardarBorrador(clave: string, datos: Record<string, string>): void {
    try {
      if (Object.values(datos).every((v) => !v?.trim())) localStorage.removeItem(BORRADOR + clave);
      else localStorage.setItem(BORRADOR + clave, JSON.stringify({ ...datos, guardado: new Date().toISOString() }));
    } catch { /* sin almacenamiento */ }
  }

  leerBorrador(clave: string): Record<string, string> | null {
    try { return JSON.parse(localStorage.getItem(BORRADOR + clave) ?? 'null') as Record<string, string> | null; } catch { return null; }
  }

  borrarBorrador(clave: string): void {
    try { localStorage.removeItem(BORRADOR + clave); localStorage.removeItem(ENVIO_PENDIENTE); } catch { /* sin almacenamiento */ }
  }

  /** Se marcó para enviar apenas vuelva la conexión (solo solicitudes con cuenta, sin adjuntos). */
  marcarEnvioPendiente(): void { try { localStorage.setItem(ENVIO_PENDIENTE, '1'); } catch { /* sin almacenamiento */ } }
  envioPendiente(): boolean { try { return localStorage.getItem(ENVIO_PENDIENTE) === '1'; } catch { return false; } }
}

/** Reduce una foto del celular (que suele pesar varios MB) a un JPEG de hasta 2000 px por lado. */
export async function comprimirFoto(f: File): Promise<File> {
  if (!f.type.startsWith('image/') || typeof createImageBitmap === 'undefined') return f;
  try {
    const img = await createImageBitmap(f);
    const escala = Math.min(1, 2000 / Math.max(img.width, img.height));
    const lienzo = document.createElement('canvas');
    lienzo.width = Math.round(img.width * escala);
    lienzo.height = Math.round(img.height * escala);
    lienzo.getContext('2d')!.drawImage(img, 0, 0, lienzo.width, lienzo.height);
    const blob = await new Promise<Blob | null>((ok) => lienzo.toBlob(ok, 'image/jpeg', 0.82));
    return blob && blob.size < f.size ? new File([blob], f.name.replace(/\.[^.]+$/, '') + '.jpg', { type: 'image/jpeg' }) : f;
  } catch { return f; }
}
