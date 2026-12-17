import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, effect, inject, input, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';

export interface InvitacionFirma {
  id: string; versionNumero: number; nombre: string; correo: string; identificacion: string | null; metodo: 'codigo' | 'rubrica';
  estado: 'Pendiente' | 'Firmada' | 'Rechazada' | 'Cancelada' | 'Vencida'; creadoEn: string; venceEn: string; abiertaEn: string | null;
  resueltaEn: string | null; creadoPor: string | null; motivoRechazo: string | null; enlace: string | null;
}

/**
 * Firmas de personas externas (sin cuenta): se les envía un enlace por correo. Con código por correo queda una constancia
 * con la evidencia; con Firma Digital (RÚBRICA) el PDF firmado vuelve como versión nueva.
 */
@Component({
  selector: 'app-firmas-externas',
  imports: [FormsModule, Icono, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .ext-lista { list-style: none; margin: 0; padding: 0; }
    .ext-lista li { display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: .3rem .8rem; align-items: center; padding: .65rem 0; border-bottom: 1px solid var(--borde, #e2e7f0); }
    .ext-lista li:last-child { border-bottom: 0; }
    .ext-lista .fila-btn { grid-column: 1 / -1; justify-content: flex-start; }
    .ext-lista .fila-btn:empty { display: none; }
  `,
  template: `
    @if (puedeInvitar() || lista().length) {
      <section class="tarjeta">
        <div class="tarjeta-cab fila-entre"><div><h2>Firmas de personas externas</h2><p>Proveedores, ciudadanos u otras instituciones firman por un enlace seguro, sin cuenta.</p></div>
          @if (puedeInvitar()) { <button class="btn sec chico" type="button" (click)="abrir()"><app-icono nombre="send" [tam]="14" />Invitar a firmar</button> }</div>
        @if (enlace(); as e) {
          <div class="aviso-banda info" style="margin-bottom:.8rem"><app-icono nombre="link" /><div>
            <b>Invitación enviada.</b> Si el correo no llega, comparta este enlace por otro medio: solo sirve con el código que llega a su correo o con su tarjeta.
            <span class="fila-entre" style="gap:.4rem;margin-top:.4rem;justify-content:flex-start">
              <input class="entrada compacta mono" readonly [value]="e" style="flex:1;min-width:12rem" aria-label="Enlace de la invitación" />
              <button class="btn fantasma chico" type="button" (click)="copiar(e)"><app-icono nombre="copy" [tam]="14" />Copiar</button>
            </span></div></div>
        }
        @if (lista().length) {
          <ul class="ext-lista">
            @for (x of lista(); track x.id) {
              <li>
                <div class="ext-quien"><b>{{ x.nombre }}</b>&nbsp;<small class="tenue">{{ x.correo }}{{ x.identificacion ? ' · ' + x.identificacion : '' }}</small><br />
                  <small class="tenue">v{{ x.versionNumero }} · {{ x.metodo === 'rubrica' ? 'Firma Digital' : 'Código por correo' }} · invitó {{ x.creadoPor ?? '—' }} el {{ x.creadoEn | fecha: false }}
                    @if (x.estado === 'Pendiente') { · vence {{ x.venceEn | fecha: false }}{{ x.abiertaEn ? ' · ya abrió el enlace' : '' }} }
                    @if (x.resueltaEn && x.estado !== 'Pendiente') { · {{ x.resueltaEn | fecha }} }</small>
                  @if (x.motivoRechazo) { <br /><small>Motivo: {{ x.motivoRechazo }}</small> }</div>
                <span class="pastilla" [class.ok]="x.estado === 'Firmada'" [class.error]="x.estado === 'Rechazada'" [class.aviso]="x.estado === 'Pendiente'">{{ nombreEstado(x.estado) }}</span>
                <span class="fila-btn">
                  @if (x.estado === 'Firmada' && x.metodo === 'codigo') { <button class="btn fantasma chico" type="button" (click)="constancia(x)"><app-icono nombre="file-down" [tam]="14" />Constancia</button> }
                  @if (puedeInvitar() && (x.estado === 'Pendiente' || x.estado === 'Vencida')) { <button class="btn fantasma chico" type="button" (click)="reenviar(x)">Reenviar</button> }
                  @if (puedeInvitar() && x.estado === 'Pendiente') { <button class="btn fantasma chico" type="button" (click)="cancelar(x)">Cancelar</button> }
                </span>
              </li>
            }
          </ul>
        } @else { <p class="tenue pequeno">Nadie externo ha firmado este documento.</p> }
      </section>
    }

    <dialog #dlg aria-labelledby="tit-invitar">
      <form (submit)="$event.preventDefault(); invitar()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-invitar">Invitar a firmar</h2><p>Le llegará un correo con un enlace personal para revisar el documento y firmarlo.</p></div>
          <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          <div class="rejilla-campos">
            <label class="campo"><span>Nombre completo <em>*</em></span>
              <input name="nombre" maxlength="200" [ngModel]="f().nombre" (ngModelChange)="poner('nombre', $event)" [attr.aria-invalid]="!!errores()['nombre']" />
              @if (errores()['nombre']; as e) { <small class="error-campo">{{ e }}</small> }</label>
            <label class="campo"><span>Correo <em>*</em></span>
              <input name="correo" type="email" maxlength="254" [ngModel]="f().correo" (ngModelChange)="poner('correo', $event)" [attr.aria-invalid]="!!errores()['correo']" />
              @if (errores()['correo']; as e) { <small class="error-campo">{{ e }}</small> }</label>
          </div>
          <fieldset class="campo opciones-si-no">
            <legend>Cómo firma</legend>
            <label><input type="radio" name="metodo" value="codigo" [checked]="f().metodo === 'codigo'" (change)="poner('metodo', 'codigo')" />Firma electrónica con código por correo</label>
            <label [class.tenue]="!rubrica()"><input type="radio" name="metodo" value="rubrica" [disabled]="!rubrica()" [checked]="f().metodo === 'rubrica'" (change)="poner('metodo', 'rubrica')" />Firma Digital certificada (tarjeta, con RÚBRICA)</label>
            <small class="ayuda">{{ f().metodo === 'rubrica' ? 'El PDF firmado con su certificado vuelve como versión nueva del documento.' : rubrica() ? 'Queda una constancia con la evidencia: correo verificado, hora, IP y huella del archivo.' : 'Queda una constancia con la evidencia. La Firma Digital se habilita al configurar RÚBRICA.' }}</small>
          </fieldset>
          <div class="rejilla-campos">
            <label class="campo"><span>Cédula @if (f().metodo === 'rubrica') { <em>*</em> }</span>
              <input name="identificacion" maxlength="30" [ngModel]="f().identificacion" (ngModelChange)="poner('identificacion', $event)" [attr.aria-invalid]="!!errores()['identificacion']" />
              @if (errores()['identificacion']; as e) { <small class="error-campo">{{ e }}</small> } @else { <small class="ayuda">Con Firma Digital, la firma tiene que ser de esta cédula.</small> }</label>
            <label class="campo"><span>Vence en</span>
              <select name="dias" [ngModel]="f().dias" (ngModelChange)="poner('dias', +$event)">
                <option [value]="3">3 días</option><option [value]="7">7 días</option><option [value]="15">15 días</option><option [value]="30">30 días</option>
              </select></label>
          </div>
          <label class="campo"><span>Mensaje (opcional)</span>
            <textarea name="mensaje" rows="2" maxlength="1000" [ngModel]="f().mensaje" (ngModelChange)="poner('mensaje', $event)"></textarea></label>
          @if (errores()['general']; as e) { <p class="error-campo">{{ e }}</p> }
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
          <button class="btn primario" type="submit" [disabled]="enviando()"><app-icono nombre="send" [tam]="16" />Enviar invitación</button></div>
      </form>
    </dialog>
  `,
})
export class FirmasExternas {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  readonly documentoId = input.required<string>();
  /** Nivel Editar o más y documento vigente. */
  readonly puedeInvitar = input(false);
  protected readonly lista = signal<InvitacionFirma[]>([]);
  protected readonly rubrica = signal(false);
  protected readonly enlace = signal<string | null>(null);
  protected readonly enviando = signal(false);
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly f = signal({ nombre: '', correo: '', identificacion: '', metodo: 'codigo' as 'codigo' | 'rubrica', dias: 7, mensaje: '' });
  private readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');

  constructor() {
    effect(() => { const id = this.documentoId(); void this.cargar(id); });
  }

  private async cargar(id: string): Promise<void> {
    try { this.lista.set(await firstValueFrom(this.http.get<InvitacionFirma[]>(`/api/documentos/${id}/invitaciones-firma`))); } catch { this.lista.set([]); }
  }

  protected nombreEstado(e: InvitacionFirma['estado']): string {
    return { Pendiente: 'Pendiente', Firmada: 'Firmó', Rechazada: 'No firmó', Cancelada: 'Cancelada', Vencida: 'Vencida' }[e];
  }

  protected poner<K extends keyof ReturnType<typeof this.f>>(k: K, v: ReturnType<typeof this.f>[K]): void {
    this.f.update((x) => ({ ...x, [k]: v }));
    this.errores.update((e) => ({ ...e, [k]: '' }));
  }

  protected async abrir(): Promise<void> {
    this.f.set({ nombre: '', correo: '', identificacion: '', metodo: 'codigo', dias: 7, mensaje: '' });
    this.errores.set({});
    this.dlg()?.nativeElement.showModal();
    try { this.rubrica.set((await firstValueFrom(this.http.get<{ firma: boolean }>('/api/firma-rubrica/estado'))).firma); } catch { this.rubrica.set(false); }
  }

  protected async invitar(): Promise<void> {
    const f = this.f();
    const e: Record<string, string> = {};
    if (f.nombre.trim().length < 3) e['nombre'] = 'Escriba el nombre de la persona.';
    if (!/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(f.correo.trim())) e['correo'] = 'Escriba un correo válido.';
    if (f.metodo === 'rubrica' && !f.identificacion.trim()) e['identificacion'] = 'Para la Firma Digital hace falta la cédula.';
    this.errores.set(e);
    if (Object.keys(e).length) return;
    this.enviando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<InvitacionFirma>(`/api/documentos/${this.documentoId()}/invitaciones-firma`, {
        nombre: f.nombre.trim(), correo: f.correo.trim(), identificacion: f.identificacion.trim() || null, mensaje: f.mensaje.trim() || null, metodo: f.metodo, dias: f.dias,
      }));
      this.dlg()?.nativeElement.close();
      this.enlace.set(r.enlace);
      this.avisos.ok(`Invitación enviada a ${r.nombre}.`);
      await this.cargar(this.documentoId());
    } catch (err) {
      const c = erroresCampo(err);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(err) });
    } finally { this.enviando.set(false); }
  }

  protected async reenviar(x: InvitacionFirma): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.post<InvitacionFirma>(`/api/invitaciones-firma/${x.id}/reenviar`, {}));
      this.enlace.set(r.enlace);
      this.avisos.ok(`Se envió un enlace nuevo a ${x.nombre}; el anterior ya no sirve.`);
      await this.cargar(this.documentoId());
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async cancelar(x: InvitacionFirma): Promise<void> {
    try {
      await firstValueFrom(this.http.post(`/api/invitaciones-firma/${x.id}/cancelar`, {}));
      this.avisos.info(`Se canceló la invitación de ${x.nombre}.`);
      await this.cargar(this.documentoId());
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async constancia(x: InvitacionFirma): Promise<void> {
    try {
      const b = await firstValueFrom(this.http.get(`/api/invitaciones-firma/${x.id}/constancia`, { responseType: 'blob' }));
      const url = URL.createObjectURL(b);
      const a = document.createElement('a');
      a.href = url; a.download = `constancia-firma-${x.nombre.split(' ')[0]}.pdf`; a.click();
      setTimeout(() => URL.revokeObjectURL(url), 5000);
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async copiar(t: string): Promise<void> {
    try { await navigator.clipboard.writeText(t); this.avisos.ok('Enlace copiado.'); } catch { this.avisos.aviso('No se pudo copiar: selecciónelo y cópielo.'); }
  }
}
