import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, inject, output, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { Icono } from './icono';

/**
 * Declaratoria de valor científico-cultural de un expediente o de un documento suelto: con ella se conserva siempre y no
 * puede entrar en un acta de eliminación. También permite levantarla, con motivo.
 */
@Component({
  selector: 'app-declaratoria',
  imports: [FormsModule, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <dialog #dlg aria-labelledby="tit-decl">
      <form (ngSubmit)="guardar()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-decl">{{ declarada() ? 'Levantar la declaratoria' : 'Declaratoria de valor científico-cultural' }}</h2>
          <p>{{ codigo() }}</p></div>
          <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          @if (declarada()) {
            <p class="pequeno">Sin la declaratoria vuelve a regir la disposición de su serie. Quedará en la bitácora con severidad alta.</p>
            <label class="campo"><span>Motivo <em>*</em></span>
              <textarea name="motivo" rows="3" maxlength="1000" [ngModel]="observacion()" (ngModelChange)="observacion.set($event)"></textarea></label>
          } @else {
            <p class="pequeno">Resolución del ente rector que declara el {{ tipo() === 'expedientes' ? 'expediente' : 'documento' }} de conservación permanente: no se podrá eliminar.</p>
            <div class="rejilla-campos">
              <label class="campo"><span>Número de la resolución <em>*</em></span>
                <input name="numero" maxlength="80" [ngModel]="numero()" (ngModelChange)="numero.set($event)" [attr.aria-invalid]="!!errores()['numero']" />
                @if (errores()['numero']) { <small class="error-campo">{{ errores()['numero'] }}</small> }</label>
              <label class="campo"><span>Fecha <em>*</em></span>
                <input name="fecha" type="date" [ngModel]="fecha()" (ngModelChange)="fecha.set($event)" [attr.aria-invalid]="!!errores()['fecha']" />
                @if (errores()['fecha']) { <small class="error-campo">{{ errores()['fecha'] }}</small> }</label>
            </div>
          }
          @if (errores()['general']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] }}</div></div> }
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="ocupado() || (declarada() ? observacion().trim().length < 10 : !numero().trim() || !fecha())">
            <app-icono nombre="landmark" [tam]="16" />{{ declarada() ? 'Levantar' : 'Registrar declaratoria' }}</button></div>
      </form>
    </dialog>
  `,
})
export class Declaratoria {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');
  readonly cambiada = output<void>();

  protected readonly tipo = signal<'expedientes' | 'documentos'>('expedientes');
  protected readonly id = signal('');
  protected readonly codigo = signal('');
  protected readonly declarada = signal(false);
  protected readonly numero = signal('');
  protected readonly fecha = signal('');
  protected readonly observacion = signal('');
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly ocupado = signal(false);

  abrir(tipo: 'expedientes' | 'documentos', id: string, codigo: string, declarada: boolean): void {
    this.tipo.set(tipo); this.id.set(id); this.codigo.set(codigo); this.declarada.set(declarada);
    this.numero.set(''); this.fecha.set(''); this.observacion.set(''); this.errores.set({});
    this.dlg()?.nativeElement.showModal();
  }

  protected async guardar(): Promise<void> {
    this.ocupado.set(true);
    try {
      const declarar = !this.declarada();
      await firstValueFrom(this.http.post(`/api/${this.tipo()}/${this.id()}/declaratoria`, {
        declarada: declarar, numero: declarar ? this.numero().trim() : null, fecha: declarar ? this.fecha() : null, observacion: this.observacion().trim() || null,
      }));
      this.dlg()?.nativeElement.close();
      this.avisos.ok(declarar ? 'Declaratoria registrada: se conserva de forma permanente.' : 'Declaratoria levantada.');
      this.cambiada.emit();
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
    } finally {
      this.ocupado.set(false);
    }
  }
}
