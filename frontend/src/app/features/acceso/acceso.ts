import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ConfiguracionService } from '@core/configuracion.service';
import { mensajeError } from '@core/interceptor';
import { SesionService } from '@core/sesion.service';
import { Icono } from '@shared/icono';
import { Tostadas } from '../../layout/tostadas';

@Component({
  selector: 'app-acceso',
  imports: [FormsModule, Icono, Tostadas],
  templateUrl: './acceso.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'login', style: 'display:grid' },
})
export class Acceso {
  protected readonly config = inject(ConfiguracionService);
  private readonly sesion = inject(SesionService);
  private readonly router = inject(Router);
  private readonly ruta = inject(ActivatedRoute);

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
  protected readonly proveedores = signal<{ id: string; nombre: string }[]>([]);

  constructor() {
    void firstValueFrom(inject(HttpClient).get<{ id: string; nombre: string }[]>('/api/publico/oidc')).then((p) => this.proveedores.set(p)).catch(() => undefined);
    // Resultado del ingreso externo: llega en el fragmento (#) para que no quede en registros de servidores ni en el Referer.
    const fragmento = new URLSearchParams(location.hash.slice(1));
    if (fragmento.has('oidc-error')) this.error.set(fragmento.get('oidc-error')!);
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
      await this.sesion.verificarMfa(this.desafio, this.codigo());
      await this.continuar();
    } catch (e) {
      this.error.set(mensajeError(e, 'El código no es válido.'));
      this.codigo.set('');
    } finally {
      this.enviando.set(false);
    }
  }

  protected volver(): void {
    this.paso.set('credenciales');
    this.codigo.set('');
    this.error.set('');
  }

  private async continuar(): Promise<void> {
    const volver = this.ruta.snapshot.queryParamMap.get('volver');
    await this.router.navigateByUrl(volver?.startsWith('/') && !volver.startsWith('//') ? volver : '/inicio');
  }
}
