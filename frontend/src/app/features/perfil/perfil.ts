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
import { PushService } from '@core/push.service';
import { SesionService } from '@core/sesion.service';
import { cancelado, crearLlave, llavesDisponibles } from '@core/llaves-acceso';
import { FechaPipe, HacePipe } from '@shared/comunes';
import { Icono } from '@shared/icono';

import { preguntar } from '@shared/pregunta';
interface InicioMfa { token: string; secreto: string; uri: string; qrSvg: string; }

interface CategoriaAviso { codigo: string; nombre: string; descripcion: string; obligatoria: boolean; activa: boolean; }
interface EstadoFirma {
  disponible: boolean;
  identificacion: string | null;
  vinculada: boolean;
  ultima: { estado: string; nombreCertificado: string; motivo: string | null; creadoEn: string; resueltaEn: string | null; automatica: boolean } | null;
}
interface Preferencias { notificarPorCorreo: boolean; correo: string; categorias: CategoriaAviso[]; }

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

  // Notificaciones push de este dispositivo
  protected readonly push = inject(PushService);
  protected readonly ocupadoPush = signal(false);

  protected async cambiarPush(activar: boolean): Promise<void> {
    this.ocupadoPush.set(true);
    try {
      if (!activar) { await this.push.desactivar(); this.avisos.ok('Notificaciones desactivadas en este dispositivo.'); return; }
      const error = await this.push.activar();
      if (error) this.avisos.error(error);
      else this.avisos.ok('Notificaciones activadas en este dispositivo.');
    } catch (e) {
      this.avisos.error(mensajeError(e));
      await this.push.cargar();
    } finally {
      this.ocupadoPush.set(false);
    }
  }

  protected async quitarDispositivo(id: string): Promise<void> {
    try { await this.push.quitar(id); } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async probarPush(): Promise<void> {
    this.ocupadoPush.set(true);
    try {
      const r = await this.push.probar();
      if (r.enviados) this.avisos.ok(`Notificación de prueba enviada a ${r.enviados} dispositivo(s).${r.fallidos ? ` ${r.fallidos} no la aceptaron.` : ''}`);
      else this.avisos.error('Ningún dispositivo aceptó la notificación. Desactive y vuelva a activar las notificaciones.');
      await this.push.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.ocupadoPush.set(false);
    }
  }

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
  protected readonly correoDestino = signal('');
  protected readonly categorias = signal<CategoriaAviso[]>([]);

  protected readonly llaves = signal<{ id: string; nombre: string; creadaEn: string; ultimoUso: string | null }[]>([]);
  protected readonly llavesPosibles = llavesDisponibles();
  protected readonly nombreLlave = signal('');
  protected readonly creandoLlave = signal(false);
  protected readonly errorLlave = signal('');

  // Firma digital: vincular la cuenta a la cédula del certificado (pasa por RÚBRICA)
  protected readonly firma = signal<EstadoFirma | null>(null);
  protected readonly vinculando = signal(false);

  private async cargarFirma(): Promise<void> {
    try { this.firma.set(await firstValueFrom(this.http.get<EstadoFirma>('/api/perfil/firma-digital'))); } catch { this.firma.set(null); }
  }

  protected async vincularFirma(): Promise<void> {
    this.vinculando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ url: string }>('/api/perfil/firma-digital/vincular', {}));
      location.assign(r.url);
    } catch (e) {
      this.avisos.error(mensajeError(e, 'No se pudo iniciar el vínculo.'));
      this.vinculando.set(false);
    }
  }

  /** Lo que devuelve el retorno de RÚBRICA en el fragmento (#firma-vinculada, #firma-pendiente o #firma-error). */
  private leerRetornoFirma(): void {
    const h = new URLSearchParams(location.hash.slice(1));
    if (h.has('firma-vinculada')) this.avisos.ok(h.get('firma-vinculada') === 'ya' ? 'Su firma digital ya estaba vinculada a su cuenta.' : 'Su firma digital quedó vinculada: ya puede ingresar con su tarjeta.');
    else if (h.has('firma-pendiente')) this.avisos.aviso('Recibimos su firma. El nombre del certificado no coincide del todo con el de su cuenta, así que la administración debe aprobar el vínculo.', 15000);
    else if (h.has('firma-error')) this.avisos.error(h.get('firma-error') ?? 'No se pudo vincular la firma.');
    else return;
    history.replaceState(history.state, '', location.pathname + location.search);
  }

  constructor() {
    this.leerRetornoFirma();
    void this.cargarFirma();
    void this.cargarSesiones();
    void this.cargarLlaves();
    void this.push.cargar();
    void firstValueFrom(this.http.get<Preferencias>('/api/perfil/preferencias')).then((p) => {
      this.correo.set(p.notificarPorCorreo);
      this.correoDestino.set(p.correo ?? '');
      this.categorias.set(p.categorias ?? []);
    }).catch(() => undefined);
  }

  private async guardarPreferencias(correo: boolean, categorias: CategoriaAviso[], mensaje: string): Promise<void> {
    try {
      await firstValueFrom(this.http.put('/api/perfil/preferencias', {
        notificarPorCorreo: correo,
        categoriasDesactivadas: categorias.filter((c) => !c.obligatoria && !c.activa).map((c) => c.codigo),
      }));
      this.correo.set(correo);
      this.categorias.set(categorias);
      this.avisos.ok(mensaje);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  async cambiarCorreo(valor: boolean): Promise<void> {
    await this.guardarPreferencias(valor, this.categorias(),
      valor ? 'Recibirá sus avisos también por correo.' : 'Sus avisos quedarán solo en la aplicación (salvo los de seguridad).');
  }

  async cambiarCategoria(c: CategoriaAviso, activa: boolean): Promise<void> {
    if (c.obligatoria) return;
    await this.guardarPreferencias(this.correo(), this.categorias().map((x) => (x.codigo === c.codigo ? { ...x, activa } : x)),
      activa ? `Recibirá por correo los avisos de «${c.nombre}».` : `Los avisos de «${c.nombre}» quedarán solo en la aplicación.`);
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

  protected async cargarLlaves(): Promise<void> {
    this.llaves.set(await firstValueFrom(this.http.get<{ id: string; nombre: string; creadaEn: string; ultimoUso: string | null }[]>('/api/perfil/llaves')).catch(() => []));
  }

  protected async agregarLlave(): Promise<void> {
    this.errorLlave.set('');
    const nombre = this.nombreLlave().trim() || (navigator.userAgent.includes('Windows') ? 'Windows Hello' : 'Este dispositivo');
    this.creandoLlave.set(true);
    try {
      const o = await firstValueFrom(this.http.post<{ desafio: string; opciones: Record<string, unknown> }>('/api/perfil/llaves/opciones', {}));
      const respuesta = await crearLlave(o.opciones);
      await firstValueFrom(this.http.post('/api/perfil/llaves', { desafio: o.desafio, nombre, respuesta }));
      this.nombreLlave.set('');
      await this.cargarLlaves();
    } catch (e) {
      if (!cancelado(e)) this.errorLlave.set(mensajeError(e, 'No se pudo crear la llave de acceso.'));
    } finally {
      this.creandoLlave.set(false);
    }
  }

  protected async quitarLlave(l: { id: string; nombre: string }): Promise<void> {
    if (!await preguntar(`¿Quitar la llave «${l.nombre}»? Ya no podrá ingresar con ella (la borra también en el dispositivo si ya no la necesita).`)) return;
    try {
      await firstValueFrom(this.http.delete(`/api/perfil/llaves/${l.id}`));
      await this.cargarLlaves();
    } catch (e) {
      this.errorLlave.set(mensajeError(e, 'No se pudo quitar la llave.'));
    }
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
