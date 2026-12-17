import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { ConfiguracionService } from '@core/configuracion.service';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { tamanoLegible } from '@core/documentos';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';

interface Invitacion {
  empresa: string; documento: string; titulo: string; version: number; archivo: string; tamano: number; huella: string; nombre: string; correo: string;
  metodo: 'codigo' | 'rubrica'; estado: 'Pendiente' | 'Firmada' | 'Rechazada' | 'Cancelada' | 'Vencida'; venceEn: string; mensaje: string | null;
  solicitante: string | null; resueltaEn: string | null; codigoEnviado: boolean;
}

/** Página pública (sin sesión) a la que llega una persona externa invitada a firmar: revisa el documento y lo firma o lo rechaza. */
@Component({
  selector: 'app-firma-externa',
  imports: [FormsModule, Icono, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `.hash { word-break: break-all; font-size: .78rem; } .codigo { letter-spacing: .4em; font-size: 1.3rem; text-align: center; max-width: 12rem; }`,
  template: `
    <main class="verificar">
      <header class="verificar-cab">
        <span class="ico-c"><app-icono nombre="pen-line" [tam]="22" /></span>
        <div><b>{{ inv()?.empresa || config.empresa() }}</b><small>Firma de documentos</small></div>
      </header>
      @if (cargando()) { <section class="tarjeta"><p class="tenue">Cargando…</p></section> }
      @else if (error()) { <section class="tarjeta"><div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div></section> }
      @else if (inv(); as i) {
        <section class="tarjeta pila">
          <h1 style="font-size:1.35rem">{{ i.titulo }}</h1>
          <p class="tenue">{{ i.solicitante ?? 'La institución' }} le pide a <b>{{ i.nombre }}</b> que firme este documento.</p>
          @if (i.mensaje) { <div class="aviso-banda info"><app-icono nombre="message-square-text" /><div>{{ i.mensaje }}</div></div> }
          <dl class="dl">
            <dt>Documento</dt><dd><span class="mono">{{ i.documento }}</span> · versión {{ i.version }}</dd>
            <dt>Archivo</dt><dd>{{ i.archivo }} · {{ tamano(i.tamano) }}</dd>
            <dt>Huella SHA-256</dt><dd class="mono hash">{{ i.huella }}</dd>
            @if (i.estado === 'Pendiente') { <dt>Vence</dt><dd>{{ i.venceEn | fecha }}</dd> }
          </dl>
          <button class="btn sec" type="button" style="justify-self:start" (click)="descargar()" [disabled]="descargando()"><app-icono nombre="download" [tam]="16" />Leer el documento</button>
        </section>

        @switch (i.estado) {
          @case ('Firmada') { <section class="tarjeta"><div class="aviso-banda ok" role="status"><app-icono nombre="circle-check" /><div><b>Documento firmado.</b> Gracias{{ i.resueltaEn ? ', quedó registrado el ' : '' }}{{ i.resueltaEn ? (i.resueltaEn | fecha) : '' }}. Ya puede cerrar esta página.</div></div></section> }
          @case ('Rechazada') { <section class="tarjeta"><div class="aviso-banda aviso" role="status"><app-icono nombre="circle-x" /><div><b>No firmó este documento.</b> Se avisó a quien le invitó.</div></div></section> }
          @case ('Vencida') { <section class="tarjeta"><div class="aviso-banda aviso" role="status"><app-icono nombre="clock" /><div>La invitación venció. Pida a {{ i.solicitante ?? 'quien le invitó' }} que se la reenvíe.</div></div></section> }
          @case ('Cancelada') { <section class="tarjeta"><div class="aviso-banda aviso" role="status"><app-icono nombre="circle-x" /><div>La invitación se canceló.</div></div></section> }
          @default {
            @if (rechazando()) {
              <section class="tarjeta pila">
                <h2 style="font-size:1.1rem">No firmar</h2>
                <label class="campo"><span>Motivo <em>*</em></span>
                  <textarea name="motivo" rows="3" maxlength="500" [ngModel]="motivo()" (ngModelChange)="motivo.set($event)"></textarea>
                  <small class="ayuda">Se le enviará a quien le invitó.</small></label>
                <div class="fila-btn"><button class="btn peligro" type="button" [disabled]="motivo().trim().length < 5 || enviando()" (click)="rechazar()">Enviar</button>
                  <button class="btn fantasma" type="button" (click)="rechazando.set(false)">Volver</button></div>
              </section>
            } @else if (i.metodo === 'rubrica') {
              <section class="tarjeta pila">
                <h2 style="font-size:1.1rem">Firmar con su Firma Digital</h2>
                <p class="tenue pequeno">Necesita su tarjeta de Firma Digital y el agente de firma instalado. La firma tiene que ser de la cédula indicada en la invitación.</p>
                @if (errores()['general']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] }}</div></div> }
                <div class="fila-btn"><button class="btn" type="button" (click)="rubrica()" [disabled]="enviando()"><app-icono nombre="fingerprint" [tam]="16" />Firmar con tarjeta</button>
                  <button class="btn fantasma" type="button" (click)="rechazando.set(true)">No voy a firmar</button></div>
                @if (esperando()) { <p class="tenue pequeno">Cuando termine en la otra pestaña, <a href="" (click)="$event.preventDefault(); cargar()">actualice esta página</a>.</p> }
              </section>
            } @else {
              <section class="tarjeta pila">
                <h2 style="font-size:1.1rem">Firmar electrónicamente</h2>
                <p class="tenue pequeno">Le enviaremos un código de un solo uso a {{ i.correo }}. Con él confirma que es usted y que firma el documento.</p>
                @if (!codigoEnviado()) {
                  <div class="fila-btn"><button class="btn" type="button" (click)="pedirCodigo()" [disabled]="enviando()"><app-icono nombre="mail" [tam]="16" />Enviarme el código</button>
                    <button class="btn fantasma" type="button" (click)="rechazando.set(true)">No voy a firmar</button></div>
                } @else {
                  <form class="pila" (ngSubmit)="firmar()" novalidate>
                    <label class="campo"><span>Código que llegó a su correo <em>*</em></span>
                      <input class="mono codigo" name="codigo" inputmode="numeric" autocomplete="one-time-code" maxlength="6" [ngModel]="codigo()" (ngModelChange)="codigo.set($event)" [attr.aria-invalid]="!!errores()['codigo']" />
                      @if (errores()['codigo']) { <small class="error-campo">{{ errores()['codigo'] }}</small> } @else { <small class="ayuda">Vence en 15 minutos. <a href="" (click)="$event.preventDefault(); pedirCodigo()">Enviar otro</a></small> }</label>
                    <label class="campo"><span>Su nombre completo <em>*</em></span>
                      <input name="nombre" maxlength="200" autocomplete="name" [ngModel]="nombre()" (ngModelChange)="nombre.set($event)" [attr.aria-invalid]="!!errores()['nombre']" />
                      @if (errores()['nombre']) { <small class="error-campo">{{ errores()['nombre'] }}</small> }</label>
                    <label class="interruptor" style="justify-content:flex-start;gap:.5rem"><input type="checkbox" name="acepto" [ngModel]="acepto()" (ngModelChange)="acepto.set($event)" />
                      <span>Leí el documento y lo firmo electrónicamente.</span></label>
                    @if (errores()['acepto']) { <small class="error-campo">{{ errores()['acepto'] }}</small> }
                    @if (errores()['general']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] }}</div></div> }
                    <div class="fila-btn"><button class="btn" type="submit" [disabled]="enviando() || codigo().trim().length < 6 || !acepto()"><app-icono nombre="pen-line" [tam]="16" />Firmar</button>
                      <button class="btn fantasma" type="button" (click)="rechazando.set(true)">No voy a firmar</button></div>
                  </form>
                }
                <small class="tenue">Firma electrónica simple: queda la evidencia (correo verificado, fecha y hora, dirección IP y huella del archivo).</small>
              </section>
            }
          }
        }
      }
    </main>
  `,
})
export class FirmaExterna {
  readonly token = input.required<string>();
  private readonly http = inject(HttpClient);
  protected readonly config = inject(ConfiguracionService);
  protected readonly inv = signal<Invitacion | null>(null);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly enviando = signal(false);
  protected readonly descargando = signal(false);
  protected readonly codigoEnviado = signal(false);
  protected readonly esperando = signal(false);
  protected readonly rechazando = signal(false);
  protected readonly codigo = signal('');
  protected readonly nombre = signal('');
  protected readonly acepto = signal(false);
  protected readonly motivo = signal('');
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly tamano = tamanoLegible;

  private get base(): string { return `/api/firma-externa/${encodeURIComponent(this.token())}`; }

  ngOnInit(): void { void this.cargar(); }

  protected async cargar(): Promise<void> {
    try {
      const i = await firstValueFrom(this.http.get<Invitacion>(this.base));
      this.inv.set(i);
      if (!this.nombre()) this.nombre.set(i.nombre);
      if (i.codigoEnviado) this.codigoEnviado.set(true);
      this.error.set('');
    } catch (e) { this.error.set(mensajeError(e)); }
    finally { this.cargando.set(false); }
  }

  protected async descargar(): Promise<void> {
    this.descargando.set(true);
    try {
      const b = await firstValueFrom(this.http.get(`${this.base}/archivo`, { responseType: 'blob' }));
      const url = URL.createObjectURL(b);
      window.open(url, '_blank', 'noopener');
      setTimeout(() => URL.revokeObjectURL(url), 60_000);
    } catch (e) { this.errores.set({ general: mensajeError(e) }); }
    finally { this.descargando.set(false); }
  }

  protected async pedirCodigo(): Promise<void> {
    this.enviando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ correo: string }>(`${this.base}/codigo`, {}));
      this.codigoEnviado.set(true);
      this.errores.set({ general: '' });
      this.inv.update((i) => (i ? { ...i, correo: r.correo } : i));
    } catch (e) { this.errores.set({ general: mensajeError(e) }); }
    finally { this.enviando.set(false); }
  }

  protected async firmar(): Promise<void> {
    this.enviando.set(true);
    try {
      await firstValueFrom(this.http.post(`${this.base}/firmar`, { codigo: this.codigo().trim(), nombre: this.nombre().trim(), acepto: this.acepto() }));
      await this.cargar();
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
    } finally { this.enviando.set(false); }
  }

  protected async rechazar(): Promise<void> {
    this.enviando.set(true);
    try {
      await firstValueFrom(this.http.post(`${this.base}/rechazar`, { motivo: this.motivo().trim() }));
      this.rechazando.set(false);
      await this.cargar();
    } catch (e) { this.errores.set({ general: mensajeError(e) }); }
    finally { this.enviando.set(false); }
  }

  protected async rubrica(): Promise<void> {
    const ventana = window.open('', '_blank');
    this.enviando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ url: string }>(`${this.base}/rubrica`, {}));
      if (ventana) { ventana.opener = null; ventana.location.href = r.url; } else window.location.href = r.url;
      this.esperando.set(true);
    } catch (e) { ventana?.close(); this.errores.set({ general: mensajeError(e) }); }
    finally { this.enviando.set(false); }
  }
}
