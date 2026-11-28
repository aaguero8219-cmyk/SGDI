import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, input, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { SesionService } from '@core/sesion.service';
import { Icono } from './icono';

export interface CredencialFirma { codigo: string | null; contrasena: string | null; }

/**
 * Pide de nuevo la identidad antes de firmar: el código de la app autenticadora si la persona tiene verificación en dos
 * pasos, o su contraseña si no. El método queda sellado en la firma. Uso: <c>await dlg.pedir(fn)</c>.
 */
@Component({
  selector: 'app-reautenticar',
  imports: [FormsModule, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <dialog #dlg aria-labelledby="tit-reaut" style="max-width:460px">
      <form (ngSubmit)="confirmar()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-reaut">{{ titulo() }}</h2><p>{{ detalle() }}</p></div>
          <button class="cerrar" type="button" (click)="cancelar()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          <div class="aviso-banda info pequeno"><app-icono nombre="fingerprint" />
            <div>Su firma sella la huella SHA-256 del archivo, su nombre, la fecha y el método de autenticación. Cualquiera podrá verificarla con el código que se genere.</div></div>
          @if (conMfa()) {
            <label class="campo"><span>Código de su app autenticadora <em>*</em></span>
              <input name="codigo" inputmode="numeric" autocomplete="one-time-code" maxlength="6" class="mono" [ngModel]="codigo()" (ngModelChange)="codigo.set($event)" #campo /></label>
          } @else {
            <label class="campo"><span>Su contraseña <em>*</em></span>
              <input name="contrasena" type="password" autocomplete="current-password" [ngModel]="contrasena()" (ngModelChange)="contrasena.set($event)" #campo /></label>
          }
          @if (error()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="cancelar()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="ocupado() || !listo()"><app-icono nombre="pen-line" [tam]="16" />{{ accion() }}</button></div>
      </form>
    </dialog>
  `,
})
export class Reautenticar {
  private readonly sesion = inject(SesionService);
  readonly titulo = input('Confirmar firma');
  readonly accion = input('Firmar');
  protected readonly dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  protected readonly detalle = signal('');
  protected readonly codigo = signal('');
  protected readonly contrasena = signal('');
  protected readonly error = signal('');
  protected readonly ocupado = signal(false);
  protected readonly conMfa = computed(() => !!this.sesion.usuario()?.mfaActivo);
  protected readonly listo = computed(() => (this.conMfa() ? /^\d{6}$/.test(this.codigo().trim()) : this.contrasena().length > 0));
  private accionFirma: ((c: CredencialFirma) => Promise<void>) | null = null;

  /** Abre el diálogo; ejecuta la acción con la credencial y lo cierra si sale bien (si falla, muestra el error). */
  pedir(detalle: string, accion: (c: CredencialFirma) => Promise<void>): void {
    this.detalle.set(detalle);
    this.codigo.set('');
    this.contrasena.set('');
    this.error.set('');
    this.accionFirma = accion;
    this.dlg().nativeElement.showModal();
  }

  protected async confirmar(): Promise<void> {
    if (!this.accionFirma || !this.listo()) return;
    this.ocupado.set(true);
    this.error.set('');
    try {
      await this.accionFirma(this.conMfa() ? { codigo: this.codigo().trim(), contrasena: null } : { codigo: null, contrasena: this.contrasena() });
      this.contrasena.set('');
      this.dlg().nativeElement.close();
    } catch (e) {
      const c = erroresCampo(e);
      this.error.set(Object.values(c)[0] ?? mensajeError(e));
    } finally {
      this.ocupado.set(false);
    }
  }

  protected cancelar(): void {
    this.contrasena.set('');
    this.dlg().nativeElement.close();
  }
}
