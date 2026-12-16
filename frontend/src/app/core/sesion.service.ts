import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { OpcionMenu, RespuestaIngreso, UsuarioSesion } from './modelos';
import { bajaPushDispositivo } from './push.service';

/**
 * Sesión de la persona usuaria.
 * El token de acceso vive solo en memoria (no en localStorage) para no exponerlo a scripts;
 * la sesión se recupera al recargar con la cookie HttpOnly de renovación.
 */
@Injectable({ providedIn: 'root' })
export class SesionService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);

  readonly token = signal<string | null>(null);
  readonly usuario = signal<UsuarioSesion | null>(null);
  readonly menu = signal<OpcionMenu[]>([]);
  readonly autenticado = computed(() => this.token() !== null && this.usuario() !== null);
  private readonly permisos = computed(() => new Set(this.usuario()?.permisos ?? []));

  private renovacionEnCurso: Promise<boolean> | null = null;
  private temporizador: ReturnType<typeof setTimeout> | undefined;

  tiene(permiso: string | null | undefined): boolean {
    return !permiso || this.permisos().has(permiso);
  }

  async ingresar(usuario: string, contrasena: string): Promise<RespuestaIngreso> {
    const r = await firstValueFrom(this.http.post<RespuestaIngreso>('/api/auth/ingresar', { usuario, contrasena }, { withCredentials: true }));
    this.marcarMetodo('contrasena');
    if (r.token && r.usuario) await this.aplicar(r);
    return r;
  }

  async verificarMfa(desafio: string, codigo: string): Promise<RespuestaIngreso> {
    const r = await firstValueFrom(this.http.post<RespuestaIngreso>('/api/auth/mfa', { desafio, codigo }, { withCredentials: true }));
    if (r.token && r.usuario) await this.aplicar(r);
    return r;
  }

  /** Cómo entró la persona en esta pestaña: con contraseña, con un proveedor externo o con firma digital. */
  readonly metodoIngreso = signal<'contrasena' | 'externo' | 'firma'>(leerMetodo());

  marcarMetodo(m: 'contrasena' | 'externo' | 'firma'): void {
    this.metodoIngreso.set(m);
    try { sessionStorage.setItem('sgdi.metodo', m); } catch { /* sin almacenamiento */ }
  }

  /** Ingreso con firma digital: la API entrega la sesión cuando el agente validó el certificado. */
  async aceptarIngreso(r: RespuestaIngreso): Promise<void> {
    if (r.token && r.usuario) { this.marcarMetodo('firma'); await this.aplicar(r); }
  }

  /** Renueva el token con la cookie. Varias llamadas simultáneas comparten la misma renovación. */
  renovar(): Promise<boolean> {
    this.renovacionEnCurso ??= firstValueFrom(this.http.post<RespuestaIngreso>('/api/auth/renovar', {}, { withCredentials: true }))
      .then(async (r) => {
        if (!r.token || !r.usuario) return false;
        await this.aplicar(r);
        return true;
      })
      .catch(() => {
        this.limpiar();
        return false;
      })
      .finally(() => (this.renovacionEnCurso = null));
    return this.renovacionEnCurso;
  }

  async refrescarUsuario(): Promise<void> {
    this.usuario.set(await firstValueFrom(this.http.get<UsuarioSesion>('/api/auth/yo')));
  }

  async salir(motivo?: 'inactividad' | 'expirada'): Promise<void> {
    // Este dispositivo deja de recibir las notificaciones push de la persona. Con la sesión ya vencida no se intenta: la llamada
    // daría 401 y volvería a cerrar la sesión.
    if (motivo !== 'expirada') await bajaPushDispositivo(this.http);
    try {
      await firstValueFrom(this.http.post('/api/auth/salir', {}, { withCredentials: true }));
    } catch {
      /* la sesión local se limpia igual */
    }
    this.limpiar();
    navigator.serviceWorker?.controller?.postMessage('limpiar');
    await this.router.navigate(['/acceso'], { queryParams: motivo ? { motivo } : {} });
  }

  private async aplicar(r: RespuestaIngreso): Promise<void> {
    this.token.set(r.token);
    this.usuario.set(r.usuario);
    this.programarRenovacion(r.expiraEn);
    try {
      this.menu.set(await firstValueFrom(this.http.get<OpcionMenu[]>('/api/auth/menu')));
    } catch {
      this.menu.set([]);
    }
  }

  /** Renueva un minuto antes de que venza el token, para que la persona nunca note el cambio. */
  private programarRenovacion(expiraEn: string | null): void {
    clearTimeout(this.temporizador);
    if (!expiraEn) return;
    const ms = new Date(expiraEn).getTime() - Date.now() - 60_000;
    this.temporizador = setTimeout(() => void this.renovar(), Math.max(ms, 5_000));
  }

  private limpiar(): void {
    clearTimeout(this.temporizador);
    this.token.set(null);
    this.usuario.set(null);
    this.menu.set([]);
  }
}

function leerMetodo(): 'contrasena' | 'externo' | 'firma' {
  try {
    const v = sessionStorage.getItem('sgdi.metodo');
    return v === 'externo' || v === 'firma' ? v : 'contrasena';
  } catch {
    return 'contrasena';
  }
}
