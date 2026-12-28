import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

/** Estado guardado en el equipo de una grabación (sobrevive a recargar o cerrar la pestaña). */
export interface MetaGrabacion { acta: string; partes: number; tipo: string; segundos: number; terminada: boolean; }

const BASE = 'sgdi-actas-reunion';
const PARTES = 'partes';
const META = 'meta';
/** Cada parte dura 30 segundos: si se cae la red o se cierra la pestaña, se pierde como mucho eso. */
const TROZO_MS = 30_000;

function abrir(): Promise<IDBDatabase> {
  return new Promise((ok, mal) => {
    const r = indexedDB.open(BASE, 1);
    r.onupgradeneeded = () => {
      r.result.createObjectStore(PARTES, { keyPath: ['acta', 'indice'] });
      r.result.createObjectStore(META, { keyPath: 'acta' });
    };
    r.onsuccess = () => ok(r.result);
    r.onerror = () => mal(r.error);
  });
}

async function operar<T>(almacen: string, modo: IDBTransactionMode, f: (s: IDBObjectStore) => IDBRequest<T>): Promise<T> {
  const db = await abrir();
  try {
    return await new Promise<T>((ok, mal) => {
      const t = db.transaction(almacen, modo);
      const r = f(t.objectStore(almacen));
      t.oncomplete = () => ok(r.result);
      t.onerror = () => mal(t.error);
      t.onabort = () => mal(t.error);
    });
  } finally { db.close(); }
}

/**
 * Graba la reunión desde el navegador: el micrófono entrega una parte cada 30 segundos, que se guarda primero en el equipo
 * (IndexedDB) y después se sube; si la red se cae, se reintenta sola. Muestra el nivel del micrófono y mantiene la pantalla
 * encendida mientras graba.
 */
@Injectable({ providedIn: 'root' })
export class Grabadora {
  private readonly http = inject(HttpClient);

  readonly estado = signal<'inactiva' | 'grabando' | 'pausada' | 'terminando'>('inactiva');
  readonly segundos = signal(0);
  readonly nivel = signal(0);
  readonly partes = signal(0);
  readonly subidas = signal(0);
  readonly sinRed = signal(false);
  readonly error = signal<string | null>(null);

  private grabador: MediaRecorder | null = null;
  private flujo: MediaStream | null = null;
  private audio: AudioContext | null = null;
  private analizador: AnalyserNode | null = null;
  private cuadro = 0;
  private reloj: ReturnType<typeof setInterval> | null = null;
  private bloqueo: { release(): Promise<void> } | null = null;
  private acta = '';
  private tipo = '';
  private subiendo = false;
  private reintento: ReturnType<typeof setTimeout> | null = null;

  static disponible(): boolean {
    return typeof window !== 'undefined' && !!navigator.mediaDevices?.getUserMedia && typeof MediaRecorder !== 'undefined' && typeof indexedDB !== 'undefined';
  }

  /** Formato que admite el navegador (Chrome y Edge: webm; Firefox: ogg; Safari: mp4). */
  private static formato(): string {
    for (const t of ['audio/webm;codecs=opus', 'audio/ogg;codecs=opus', 'audio/mp4', 'audio/webm']) if (MediaRecorder.isTypeSupported(t)) return t;
    return '';
  }

  /** Pide el micrófono y, ya con permiso, avisa al servidor (antesDeGrabar) y empieza a grabar. */
  async iniciar(acta: string, antesDeGrabar: () => Promise<unknown>): Promise<void> {
    this.error.set(null);
    this.acta = acta;
    this.flujo = await navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: true, noiseSuppression: true, autoGainControl: true } });
    try { await antesDeGrabar(); }
    catch (e) { this.apagar(); throw e; }
    this.tipo = Grabadora.formato();
    this.grabador = new MediaRecorder(this.flujo, { ...(this.tipo ? { mimeType: this.tipo } : {}), audioBitsPerSecond: 32_000 });
    this.tipo = this.grabador.mimeType || this.tipo || 'audio/webm';
    await this.limpiarLocal(acta);
    this.partes.set(0); this.subidas.set(0); this.segundos.set(0);
    await this.guardarMeta(false);
    this.grabador.ondataavailable = (e) => { if (e.data.size > 0) void this.recibir(e.data); };
    this.grabador.start(TROZO_MS);
    this.estado.set('grabando');
    this.reloj = setInterval(() => { if (this.estado() === 'grabando') this.segundos.update((s) => s + 1); }, 1000);
    this.medir();
    try { this.bloqueo = await (navigator as Navigator & { wakeLock?: { request(t: 'screen'): Promise<{ release(): Promise<void> }> } }).wakeLock?.request('screen') ?? null; }
    catch { this.bloqueo = null; }
  }

  pausar(): void { if (this.grabador?.state === 'recording') { this.grabador.pause(); this.estado.set('pausada'); } }
  reanudar(): void { if (this.grabador?.state === 'paused') { this.grabador.resume(); this.estado.set('grabando'); } }

  /** Detiene el micrófono, espera a que todas las partes suban y devuelve lo que hace falta para cerrar la grabación. */
  async detener(): Promise<MetaGrabacion> {
    this.estado.set('terminando');
    const g = this.grabador;
    if (g && g.state !== 'inactive') await new Promise<void>((ok) => { g.onstop = () => ok(); g.stop(); });
    this.apagar();
    // El último ondataavailable llega justo antes de onstop: se espera a que quede guardado.
    await new Promise((r) => setTimeout(r, 300));
    await this.guardarMeta(true);
    await this.subirPendientes(true);
    return { acta: this.acta, partes: this.partes(), tipo: this.tipo, segundos: this.segundos(), terminada: true };
  }

  /** Cancela sin subir lo que falte (las partes ya guardadas en el equipo se borran). */
  async descartar(): Promise<void> {
    const g = this.grabador;
    if (g && g.state !== 'inactive') { g.ondataavailable = null; g.stop(); }
    this.apagar();
    await this.limpiarLocal(this.acta);
    this.estado.set('inactiva');
  }

  /** Grabación de esta acta que quedó en el equipo sin terminar de subir (se recargó o cerró la pestaña). */
  async pendiente(acta: string): Promise<MetaGrabacion | null> {
    if (!Grabadora.disponible()) return null;
    try { return (await operar<MetaGrabacion | undefined>(META, 'readonly', (s) => s.get(acta))) ?? null; }
    catch { return null; }
  }

  /** Sube lo que quedó en el equipo de una grabación anterior y la da por terminada. */
  async recuperar(meta: MetaGrabacion): Promise<MetaGrabacion> {
    this.acta = meta.acta; this.tipo = meta.tipo;
    const locales = await operar<IDBValidKey[]>(PARTES, 'readonly', (s) => s.getAllKeys());
    const mias = locales.map((k) => k as [string, number]).filter((k) => k[0] === meta.acta).map((k) => k[1]);
    const partes = Math.max(meta.partes, ...mias.map((i) => i + 1), 0);
    this.partes.set(partes); this.subidas.set(partes - mias.length); this.segundos.set(meta.segundos);
    this.estado.set('terminando');
    await this.subirPendientes(true);
    return { ...meta, partes, terminada: true };
  }

  async limpiarLocal(acta: string): Promise<void> {
    if (!acta) return;
    try {
      const claves = await operar<IDBValidKey[]>(PARTES, 'readonly', (s) => s.getAllKeys());
      for (const k of claves.filter((k) => (k as [string, number])[0] === acta)) await operar(PARTES, 'readwrite', (s) => s.delete(k));
      await operar(META, 'readwrite', (s) => s.delete(acta));
    } catch { /* sin IndexedDB no hay nada que limpiar */ }
  }

  terminar(): void { this.estado.set('inactiva'); }

  private async recibir(datos: Blob): Promise<void> {
    const indice = this.partes();
    this.partes.set(indice + 1);
    await operar(PARTES, 'readwrite', (s) => s.put({ acta: this.acta, indice, datos }));
    await this.guardarMeta(false);
    void this.subirPendientes(false);
  }

  private guardarMeta(terminada: boolean): Promise<IDBValidKey> {
    return operar(META, 'readwrite', (s) => s.put({ acta: this.acta, partes: this.partes(), tipo: this.tipo, segundos: this.segundos(), terminada } satisfies MetaGrabacion));
  }

  /** Sube en orden las partes guardadas; con «hastaVaciar» reintenta hasta que no quede ninguna. */
  private async subirPendientes(hastaVaciar: boolean): Promise<void> {
    if (this.subiendo && !hastaVaciar) return;
    while (this.subiendo) await new Promise((r) => setTimeout(r, 200));
    this.subiendo = true;
    try {
      for (;;) {
        const todas = await operar<{ acta: string; indice: number; datos: Blob }[]>(PARTES, 'readonly', (s) => s.getAll());
        const mias = todas.filter((p) => p.acta === this.acta).sort((a, b) => a.indice - b.indice);
        if (!mias.length) { this.sinRed.set(false); return; }
        try {
          for (const p of mias) {
            const f = new FormData();
            f.append('parte', p.datos, `parte-${p.indice}`);
            await firstValueFrom(this.http.post(`/api/actas-reunion/${this.acta}/grabacion/partes/${p.indice}`, f));
            await operar(PARTES, 'readwrite', (s) => s.delete([p.acta, p.indice]));
            this.subidas.update((n) => n + 1);
          }
          this.sinRed.set(false);
        } catch {
          this.sinRed.set(true);
          if (!hastaVaciar) {
            if (this.reintento) clearTimeout(this.reintento);
            this.reintento = setTimeout(() => void this.subirPendientes(false), 5000);
            return;
          }
          await new Promise((r) => setTimeout(r, 4000));
        }
      }
    } finally { this.subiendo = false; }
  }

  private medir(): void {
    if (!this.flujo) return;
    try {
      this.audio = new AudioContext();
      this.analizador = this.audio.createAnalyser();
      this.analizador.fftSize = 512;
      this.audio.createMediaStreamSource(this.flujo).connect(this.analizador);
      const datos = new Uint8Array(this.analizador.fftSize);
      const paso = () => {
        if (!this.analizador) return;
        this.analizador.getByteTimeDomainData(datos);
        let suma = 0;
        for (const v of datos) { const x = (v - 128) / 128; suma += x * x; }
        this.nivel.set(this.estado() === 'grabando' ? Math.min(1, Math.sqrt(suma / datos.length) * 3) : 0);
        this.cuadro = requestAnimationFrame(paso);
      };
      paso();
    } catch { /* sin medidor: la grabación sigue */ }
  }

  private apagar(): void {
    if (this.reloj) { clearInterval(this.reloj); this.reloj = null; }
    cancelAnimationFrame(this.cuadro);
    this.analizador = null;
    void this.audio?.close().catch(() => undefined);
    this.audio = null;
    this.flujo?.getTracks().forEach((t) => t.stop());
    this.flujo = null;
    this.grabador = null;
    this.nivel.set(0);
    void this.bloqueo?.release().catch(() => undefined);
    this.bloqueo = null;
  }
}
