import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export interface DispositivoPush { id: string; dispositivo: string | null; creadoEn: string; ultimoEnvio: string | null; }

/** Llave VAPID en base64url → bytes, como la pide pushManager.subscribe. */
export function llaveServidor(base64url: string): Uint8Array<ArrayBuffer> {
  const b64 = base64url.replace(/-/g, '+').replace(/_/g, '/').padEnd(Math.ceil(base64url.length / 4) * 4, '=');
  const crudo = atob(b64);
  const bytes = new Uint8Array(new ArrayBuffer(crudo.length));
  for (let i = 0; i < crudo.length; i++) bytes[i] = crudo.charCodeAt(i);
  return bytes;
}

/** Suscripción push de este navegador (si el service worker está activo y ya se suscribió). */
async function suscripcionActual(): Promise<PushSubscription | null> {
  if (!('serviceWorker' in navigator) || !('PushManager' in window)) return null;
  const reg = await navigator.serviceWorker.getRegistration();
  return (await reg?.pushManager.getSubscription()) ?? null;
}

/**
 * Al cerrar sesión, este dispositivo deja de recibir los avisos de la persona (en una computadora compartida no deben
 * llegarle a quien la use después). Se llama antes de borrar el token.
 */
export async function bajaPushDispositivo(http: HttpClient): Promise<void> {
  try {
    const s = await suscripcionActual();
    if (!s) return;
    await firstValueFrom(http.post('/api/push/baja', { endpoint: s.endpoint })).catch(() => undefined);
    await s.unsubscribe();
  } catch {
    /* sin push no hay nada que limpiar */
  }
}

/** Notificaciones push de este dispositivo: activarlas, desactivarlas y probarlas. */
@Injectable({ providedIn: 'root' })
export class PushService {
  private readonly http = inject(HttpClient);
  /** El navegador puede recibir push (en iPhone y iPad, solo con SGDI instalado en la pantalla de inicio). */
  readonly soportado = 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window;
  readonly permiso = signal<NotificationPermission>(this.soportado ? Notification.permission : 'denied');
  /** Este dispositivo está suscrito. */
  readonly activo = signal(false);
  readonly dispositivos = signal<DispositivoPush[]>([]);

  async cargar(): Promise<void> {
    if (this.soportado) {
      this.permiso.set(Notification.permission);
      this.activo.set(!!(await suscripcionActual().catch(() => null)));
    }
    this.dispositivos.set(await firstValueFrom(this.http.get<DispositivoPush[]>('/api/push/suscripciones')).catch(() => []));
  }

  /** Pide permiso, suscribe el navegador con la llave del servidor y lo registra. Devuelve un mensaje de error o null. */
  async activar(): Promise<string | null> {
    if (!this.soportado) return 'Este navegador no admite notificaciones. En iPhone o iPad, instale SGDI en la pantalla de inicio y ábralo desde ahí.';
    const reg = await navigator.serviceWorker.getRegistration();
    if (!reg) return 'La aplicación todavía se está preparando. Recargue la página e intente de nuevo.';
    const permiso = await Notification.requestPermission();
    this.permiso.set(permiso);
    if (permiso !== 'granted') return 'El navegador no dio permiso para mostrar notificaciones. Puede habilitarlo en la configuración del sitio.';
    const { clavePublica } = await firstValueFrom(this.http.get<{ clavePublica: string }>('/api/push/clave'));
    let s = await reg.pushManager.getSubscription();
    // Una suscripción hecha con otra llave (otro servidor) no sirve: se rehace.
    if (s && s.options.applicationServerKey && !mismaLlave(s.options.applicationServerKey, llaveServidor(clavePublica))) { await s.unsubscribe(); s = null; }
    s ??= await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: llaveServidor(clavePublica) });
    const j = s.toJSON();
    await firstValueFrom(this.http.post('/api/push/suscripciones', { endpoint: j.endpoint, keys: { p256dh: j.keys?.['p256dh'], auth: j.keys?.['auth'] } }));
    await this.cargar();
    return null;
  }

  async desactivar(): Promise<void> {
    await bajaPushDispositivo(this.http);
    await this.cargar();
  }

  async quitar(id: string): Promise<void> {
    await firstValueFrom(this.http.delete(`/api/push/suscripciones/${id}`));
    await this.cargar();
  }

  probar(): Promise<{ enviados: number; fallidos: number }> {
    return firstValueFrom(this.http.post<{ enviados: number; fallidos: number }>('/api/push/prueba', {}));
  }
}

function mismaLlave(a: ArrayBuffer, b: Uint8Array): boolean {
  const x = new Uint8Array(a);
  return x.length === b.length && x.every((v, i) => v === b[i]);
}
