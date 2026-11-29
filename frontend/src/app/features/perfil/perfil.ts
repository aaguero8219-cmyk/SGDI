import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DomSanitizer, SafeHtml } from '@angular/platform-browser';
import { ActivatedRoute, Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ConfiguracionService, Tema } from '@core/configuracion.service';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { Sesion } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { FechaPipe, HacePipe } from '@shared/comunes';
import { Icono } from '@shared/icono';

interface InicioMfa { token: string; secreto: string; uri: string; qrSvg: string; }

@Component({
  selector: 'app-perfil',
  imports: [FormsModule, Icono, FechaPipe, HacePipe],
  templateUrl: './perfil.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Perfil {
  protected readonly sesion = inject(SesionService);
  protected readonly config = inject(ConfiguracionService);
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly sanitizer = inject(DomSanitizer);
  private readonly router = inject(Router);
  protected readonly obligatorio = inject(ActivatedRoute).snapshot.queryParamMap.get('obligatorio');

  protected readonly u = computed(() => this.sesion.usuario());

  // Contraseña
  protected readonly actual = signal('');
  protected readonly nueva = signal('');
  protected readonly confirmar = signal('');
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly guardando = signal(false);
  protected readonly fuerza = computed(() => {
    const c = this.nueva();
    let p = 0;
    if (c.length >= 12) p++;
    if (c.length >= 16) p++;
    if (/[A-Z]/.test(c) && /[a-z]/.test(c)) p++;
    if (/\d/.test(c)) p++;
    if (/[^A-Za-z0-9]/.test(c)) p++;
    return p;
  });

  // MFA
  protected readonly mfa = signal<InicioMfa | null>(null);
  protected readonly qr = computed<SafeHtml | null>(() => (this.mfa() ? this.sanitizer.bypassSecurityTrustHtml(this.mfa()!.qrSvg) : null));
  protected readonly codigo = signal('');
  protected readonly codigoDesactivar = signal('');
  protected readonly errorMfa = signal('');

  protected readonly sesiones = signal<Sesion[]>([]);

  protected readonly correo = signal(true);

  constructor() {
    void this.cargarSesiones();
    void firstValueFrom(this.http.get<{ notificarPorCorreo: boolean }>('/api/perfil/preferencias')).then((p) => this.correo.set(p.notificarPorCorreo)).catch(() => undefined);
  }

  async cambiarCorreo(valor: boolean): Promise<void> {
    try {
      await firstValueFrom(this.http.put('/api/perfil/preferencias', { notificarPorCorreo: valor }));
      this.correo.set(valor);
      this.avisos.ok(valor ? 'Recibirá sus avisos también por correo.' : 'Sus avisos quedarán solo en la aplicación.');
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  async cambiarContrasena(): Promise<void> {
    this.errores.set({});
    if (this.nueva() !== this.confirmar()) {
      this.errores.set({ confirmar: 'La confirmación no coincide.' });
      return;
    }
    this.guardando.set(true);
    try {
      await firstValueFrom(this.http.post('/api/perfil/contrasena', { actual: this.actual(), nueva: this.nueva() }));
      this.actual.set(''); this.nueva.set(''); this.confirmar.set('');
      await this.sesion.refrescarUsuario();
      this.avisos.ok('Contraseña actualizada. Se cerraron sus otras sesiones.');
      await this.cargarSesiones();
      if (this.obligatorio) await this.router.navigate(['/inicio']);
    } catch (e) {
      const campos = erroresCampo(e);
      this.errores.set(Object.keys(campos).length ? campos : { general: mensajeError(e) });
    } finally {
      this.guardando.set(false);
    }
  }

  async iniciarMfa(): Promise<void> {
    this.errorMfa.set('');
    this.mfa.set(await firstValueFrom(this.http.post<InicioMfa>('/api/perfil/mfa/iniciar', {})));
  }

  async confirmarMfa(): Promise<void> {
    this.errorMfa.set('');
    try {
      await firstValueFrom(this.http.post('/api/perfil/mfa/confirmar', { token: this.mfa()!.token, codigo: this.codigo() }));
      this.mfa.set(null);
      this.codigo.set('');
      await this.sesion.refrescarUsuario();
      this.avisos.ok('Verificación en dos pasos activada.');
      if (this.obligatorio === 'mfa') await this.router.navigate(['/inicio']);
    } catch (e) {
      this.errorMfa.set(mensajeError(e));
    }
  }

  async desactivarMfa(): Promise<void> {
    this.errorMfa.set('');
    try {
      await firstValueFrom(this.http.post('/api/perfil/mfa/desactivar', { codigo: this.codigoDesactivar() }));
      this.codigoDesactivar.set('');
      await this.sesion.refrescarUsuario();
      this.avisos.aviso('Verificación en dos pasos desactivada. Su cuenta queda menos protegida.');
    } catch (e) {
      this.errorMfa.set(mensajeError(e));
    }
  }

  async copiarSecreto(): Promise<void> {
    await navigator.clipboard.writeText(this.mfa()?.secreto ?? '');
    this.avisos.info('Clave copiada.');
  }

  async cargarSesiones(): Promise<void> {
    this.sesiones.set(await firstValueFrom(this.http.get<Sesion[]>('/api/perfil/sesiones')));
  }

  async cerrarSesion(s: Sesion): Promise<void> {
    if (s.actual) return void this.sesion.salir();
    await firstValueFrom(this.http.delete(`/api/perfil/sesiones/${s.id}`));
    this.avisos.ok('Sesión cerrada.');
    await this.cargarSesiones();
  }

  cambiarTema(t: Tema): void {
    this.config.aplicarTema(t);
  }

  protected navegador(agente: string | null): string {
    if (!agente) return 'Dispositivo desconocido';
    const nav = /Edg\//.test(agente) ? 'Edge' : /Chrome\//.test(agente) ? 'Chrome' : /Firefox\//.test(agente) ? 'Firefox' : /Safari\//.test(agente) ? 'Safari' : 'Navegador';
    const so = /Windows/.test(agente) ? 'Windows' : /Android/.test(agente) ? 'Android' : /iPhone|iPad/.test(agente) ? 'iOS' : /Mac OS/.test(agente) ? 'macOS' : /Linux/.test(agente) ? 'Linux' : '';
    return so ? `${nav} en ${so}` : nav;
  }
}
