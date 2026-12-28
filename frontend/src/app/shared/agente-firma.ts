import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, computed, inject, input, signal, viewChild } from '@angular/core';
import { EstadoSesionFirma, SesionFirmaCreada } from '@core/firma-digital';
import { mensajeError } from '@core/interceptor';
import { Icono } from './icono';

export interface OperacionAgente<T> {
  sesion: SesionFirmaCreada;
  /** Consulta el estado; devuelve el resultado final cuando termina bien (o null para seguir esperando). */
  consultar: () => Promise<{ estado: EstadoSesionFirma; resultado?: T }>;
  cancelar?: () => Promise<void>;
  alTerminar: (r: T | undefined) => void;
  /** Se llama al cerrar el diálogo (con o sin éxito). */
  alCerrar?: () => void;
}

/**
 * Diálogo para usar el agente de firma: muestra el código corto (la persona lo digita en el agente, así nadie puede
 * reenviarle el enlace), abre el agente y espera el resultado. El PIN nunca pasa por aquí.
 */
@Component({
  selector: 'app-agente-firma',
  imports: [Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <dialog #dlg aria-labelledby="tit-agente" (close)="detener()">
      <div class="dlg-cab"><div><h2 id="tit-agente">{{ titulo() }}</h2><p>{{ subtitulo() }}</p></div>
        <button class="cerrar" type="button" (click)="cerrar()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
      <div class="dlg-cuerpo">
        @if (estado() === 'esperando') {
          <ol class="pasos-agente">
            <li>Abra el <b>agente de firma</b> con el botón (se abre en su equipo, fuera del navegador).</li>
            <li>Revise que el sitio y la acción que muestra sean los correctos.</li>
            <li>Digite en el agente este código:</li>
          </ol>
          <div class="codigo-agente" aria-live="polite" [attr.aria-label]="'Código ' + codigoLeible()">{{ codigo() }}</div>
          <p class="pequeno tenue" style="text-align:center">El PIN de su tarjeta lo pide el controlador del certificado, nunca esta página. Vence {{ restante() }}.</p>
          <div class="fila-btn" style="justify-content:center;margin-top:.6rem">
            <button class="btn" type="button" (click)="abrirAgente()"><app-icono nombre="key-round" [tam]="16" />Abrir el agente de firma</button>
          </div>
          <p class="pequeno tenue" style="text-align:center;margin-top:.8rem"><app-icono nombre="refresh-cw" [tam]="12" class="giro" /> Esperando al agente…
            ¿No se abre? Instale el agente de firma de la organización o pida ayuda a soporte.</p>
          <ng-content />
        } @else if (estado() === 'error') {
          <div class="aviso-banda error"><app-icono nombre="shield-alert" /><div>{{ error() }}</div></div>
        } @else {
          <div class="aviso-banda ok"><app-icono nombre="shield-check" /><div>{{ exito() }}</div></div>
        }
      </div>
      <div class="dlg-pie">
        <button class="btn sec" type="button" (click)="cerrar()">{{ estado() === 'esperando' ? 'Cancelar' : 'Cerrar' }}</button>
      </div>
    </dialog>
  `,
})
export class AgenteFirma {
  readonly titulo = input('Firma digital certificada');
  readonly subtitulo = input('Con el certificado de su tarjeta o de su teléfono, mediante el agente de firma.');
  private readonly dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  protected readonly estado = signal<'esperando' | 'error' | 'listo'>('esperando');
  protected readonly codigo = signal('');
  protected readonly error = signal('');
  protected readonly exito = signal('Listo.');
  private readonly vence = signal<Date | null>(null);
  private readonly ahora = signal(Date.now());
  protected readonly codigoLeible = computed(() => this.codigo().split('').join(' '));
  protected readonly restante = computed(() => {
    const v = this.vence();
    if (!v) return '';
    const s = Math.max(0, Math.round((v.getTime() - this.ahora()) / 1000));
    return s === 0 ? 'ahora' : `en ${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;
  });
  private temporizador: ReturnType<typeof setInterval> | null = null;
  private operacion: OperacionAgente<unknown> | null = null;
  private consultando = false;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.detener());
  }

  abrir<T>(op: OperacionAgente<T>, mensajeExito: string): void {
    this.operacion = op as OperacionAgente<unknown>;
    this.codigo.set(op.sesion.codigo);
    this.vence.set(new Date(op.sesion.venceEn));
    this.exito.set(mensajeExito);
    this.error.set('');
    this.estado.set('esperando');
    this.dlg().nativeElement.showModal();
    this.detener();
    this.temporizador = setInterval(() => void this.revisar(), 2000);
    this.abrirAgente();
  }

  protected abrirAgente(): void {
    // Enlace de protocolo propio: lo atiende el agente instalado; la página no se descarga.
    if (this.operacion) window.location.assign(this.operacion.sesion.enlace);
  }

  private async revisar(): Promise<void> {
    if (!this.operacion || this.consultando) return;
    this.ahora.set(Date.now());
    this.consultando = true;
    try {
      const { estado, resultado } = await this.operacion.consultar();
      if (estado.estado === 'Completada' || estado.estado === 'Consumida' || resultado !== undefined) {
        this.detener();
        this.estado.set('listo');
        this.operacion.alTerminar(resultado);
        // La confirmación se cierra sola: la solicitud original sigue su curso.
        if (resultado === true) setTimeout(() => { if (this.dlg().nativeElement.open) this.dlg().nativeElement.close(); }, 900);
      } else if (estado.estado === 'Fallida' || estado.estado === 'Vencida' || estado.estado === 'Cancelada') {
        this.detener();
        this.estado.set('error');
        this.error.set(estado.error ?? (estado.estado === 'Vencida' ? 'La solicitud venció. Vuelva a intentarlo.' : 'La operación no se completó.'));
      }
    } catch (e) {
      this.detener();
      this.estado.set('error');
      this.error.set(mensajeError(e, 'No se pudo consultar el estado.'));
    } finally {
      this.consultando = false;
    }
  }

  protected async cerrar(): Promise<void> {
    if (this.estado() === 'esperando') await this.operacion?.cancelar?.().catch(() => undefined);
    this.detener();
    this.dlg().nativeElement.close();
    this.operacion?.alCerrar?.();
  }

  protected detener(): void {
    if (this.temporizador) clearInterval(this.temporizador);
    this.temporizador = null;
  }
}
