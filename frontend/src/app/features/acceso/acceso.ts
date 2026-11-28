import { ChangeDetectionStrategy, Component, ElementRef, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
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
