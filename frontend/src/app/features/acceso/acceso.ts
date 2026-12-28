import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ConfiguracionService } from '@core/configuracion.service';
import { mensajeError } from '@core/interceptor';
import { SesionService } from '@core/sesion.service';
import { NotificacionesService } from '@core/notificaciones.service';
import { Icono } from '@shared/icono';
import { Tostadas } from '../../layout/tostadas';
import { AgenteFirma } from '@shared/agente-firma';
import { EstadoSesionFirma, SesionFirmaCreada } from '@core/firma-digital';
import { RespuestaIngreso } from '@core/modelos';
import { cancelado, llavesDisponibles, usarLlave } from '@core/llaves-acceso';

interface InfoDemo { activo: boolean; contrasena: string; cuentas: { usuario: string; nombre: string; rol: string; descripcion: string | null }[]; }

@Component({
  selector: 'app-acceso',
  imports: [FormsModule, RouterLink, Icono, Tostadas, AgenteFirma],
  templateUrl: './acceso.html',
  styleUrl: './acceso.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'ingreso' },
})
export class Acceso {
  protected readonly config = inject(ConfiguracionService);
  private readonly sesion = inject(SesionService);
  private readonly router = inject(Router);
  private readonly ruta = inject(ActivatedRoute);
  private readonly http = inject(HttpClient);
  private readonly notificaciones = inject(NotificacionesService);
  private readonly agente = viewChild(AgenteFirma);

  protected readonly paso = signal<'credenciales' | 'mfa'>('credenciales');
  protected readonly usuario = signal('');
  protected readonly contrasena = signal('');
  protected readonly codigo = signal('');
  protected readonly ver = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal('');
  protected readonly motivo = this.ruta.snapshot.queryParamMap.get('motivo');
  private desafio = '';
  private readonly campoCodigo = viewChild<ElementRef<HTMLInputElement>>('campoCodigo');
  /** Proveedores de identidad externos (OpenID Connect) configurados en el servidor. */
  protected readonly proveedores = signal<{ id: string; nombre: string; firmaDigital?: boolean }[]>([]);
  /** Proveedores de firma digital (RÚBRICA). */
  protected readonly firma = computed(() => this.proveedores().filter((p) => p.firmaDigital));
  /** Con «ingreso solo con firma digital», el formulario de contraseña queda para el acceso de emergencia de administración. */
  protected readonly emergencia = signal(false);
  /** Instancia de demostración: cuentas por rol con una contraseña común (solo existe con Demo:Activo en el servidor). */
  protected readonly demo = signal<InfoDemo | null>(null);
  protected readonly anio = new Date().getFullYear();
  /** Huella, rostro o Windows Hello: solo si el navegador lo permite (HTTPS o localhost). */
  protected readonly llaves = llavesDisponibles();

  constructor() {
    void firstValueFrom(inject(HttpClient).get<{ id: string; nombre: string; firmaDigital?: boolean }[]>('/api/publico/oidc')).then((p) => this.proveedores.set(p)).catch(() => undefined);
    void firstValueFrom(this.http.get<InfoDemo>('/api/demo')).then((d) => this.demo.set(d?.activo ? d : null)).catch(() => undefined);
    // Resultado del ingreso externo: llega en el fragmento (#) para que no quede en registros de servidores ni en el Referer.
    const fragmento = new URLSearchParams(location.hash.slice(1));
    if (fragmento.has('oidc-error')) this.error.set(fragmento.get('oidc-error')!);
    // El segundo factor lo da el proveedor externo: no se insiste en activarlo aquí.
    if (fragmento.has('oidc-ok') || fragmento.has('oidc-mfa')) this.sesion.marcarMetodo('externo');
    if (fragmento.has('oidc-mfa')) {
      this.desafio = fragmento.get('oidc-mfa')!;
      this.paso.set('mfa');
      setTimeout(() => this.campoCodigo()?.nativeElement.focus());
    }
    if (location.hash) history.replaceState(null, '', location.pathname + location.search);
  }

  protected urlExterna(id: string): string {
    const volver = this.ruta.snapshot.queryParamMap.get('volver') ?? '/inicio';
    return `/api/auth/oidc/${encodeURIComponent(id)}/iniciar?volver=${encodeURIComponent(volver)}`;
  }

  protected async ingresar(): Promise<void> {
    if (!this.usuario().trim() || !this.contrasena()) {
      this.error.set('Escriba su usuario y su contraseña.');
      return;
    }
    this.enviando.set(true);
    this.error.set('');
    try {
      const r = await this.sesion.ingresar(this.usuario().trim(), this.contrasena());
      this.avisoIngreso = r.aviso ?? null;
      if (r.requiereMfa && r.desafio) {
        this.desafio = r.desafio;
        this.paso.set('mfa');
        this.contrasena.set('');
        setTimeout(() => this.campoCodigo()?.nativeElement.focus());
      } else await this.continuar();
    } catch (e) {
      this.error.set(mensajeError(e, 'No se pudo ingresar.'));
    } finally {
      this.enviando.set(false);
    }
  }

  protected async verificar(): Promise<void> {
    if (this.codigo().replace(/\D/g, '').length !== 6) {
      this.error.set('El código tiene 6 dígitos.');
      return;
    }
    this.enviando.set(true);
    this.error.set('');
    try {
      const r = await this.sesion.verificarMfa(this.desafio, this.codigo());
      this.avisoIngreso = r.aviso ?? this.avisoIngreso;
      await this.continuar();
    } catch (e) {
      this.error.set(mensajeError(e, 'El código no es válido.'));
      this.codigo.set('');
    } finally {
      this.enviando.set(false);
    }
  }

  /** Ingreso con llave de acceso: el navegador ofrece las llaves de la persona para este sitio y verifica su huella, rostro o PIN. */
  protected async ingresarConLlave(): Promise<void> {
    this.error.set('');
    this.enviando.set(true);
    try {
      const o = await firstValueFrom(this.http.post<{ desafio: string; opciones: Record<string, unknown> }>('/api/auth/llave/opciones', {}));
      const respuesta = await usarLlave(o.opciones);
      const r = await firstValueFrom(this.http.post<RespuestaIngreso>('/api/auth/llave', { desafio: o.desafio, respuesta }, { withCredentials: true }));
      await this.sesion.aceptarIngreso(r);
      this.avisoIngreso = r.aviso ?? null;
      await this.continuar();
    } catch (e) {
      if (!cancelado(e)) this.error.set(mensajeError(e, 'No se pudo ingresar con la llave de acceso.'));
    } finally {
      this.enviando.set(false);
    }
  }

  /** Ingreso con el certificado de AUTENTICACIÓN de la tarjeta, mediante el agente de firma. */
  protected async ingresarConFirma(): Promise<void> {
    this.error.set('');
    let s: SesionFirmaCreada;
    try {
      s = await firstValueFrom(this.http.post<SesionFirmaCreada>('/api/auth/firma-digital/iniciar', {}, { withCredentials: true }));
    } catch (e) {
      this.error.set(mensajeError(e, 'No se pudo iniciar el ingreso con firma digital.'));
      return;
    }
    this.agente()?.abrir<RespuestaIngreso>({
      sesion: s,
      consultar: async () => {
        const r = await firstValueFrom(this.http.post<RespuestaIngreso & EstadoSesionFirma>('/api/auth/firma-digital/estado', {}, { withCredentials: true }));
        return r.token ? { estado: { estado: 'Completada', error: null }, resultado: r } : { estado: r };
      },
      alTerminar: async (r) => {
        if (!r) return;
        await this.sesion.aceptarIngreso(r);
        await this.continuar();
      },
    }, 'Identidad verificada con su certificado. Entrando…');
  }

  protected iniciales(nombre: string): string {
    return nombre.split(/\s+/).filter(Boolean).slice(0, 2).map((p) => p[0]).join('').toUpperCase();
  }

  /** Llena el formulario con la cuenta de demostración elegida e ingresa. */
  protected async usarDemo(usuario: string, contrasena: string): Promise<void> {
    this.usuario.set(usuario);
    this.contrasena.set(contrasena);
    await this.ingresar();
  }

  protected volver(): void {
    this.paso.set('credenciales');
    this.codigo.set('');
    this.error.set('');
  }

  /** Aviso que trae el ingreso (por ejemplo, la fecha desde la que se exigirá la firma digital); se muestra al entrar. */
  private avisoIngreso: string | null = null;

  private async continuar(): Promise<void> {
    const volver = this.ruta.snapshot.queryParamMap.get('volver');
    await this.router.navigateByUrl(volver?.startsWith('/') && !volver.startsWith('//') ? volver : '/inicio');
    if (this.avisoIngreso) this.notificaciones.aviso(this.avisoIngreso, 20000);
  }
}
