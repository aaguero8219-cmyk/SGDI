import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, effect, inject, input, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';

import { preguntar } from './pregunta';
export interface SalaDatos {
  id: string; entidadTipo: string; entidadId: string; nombre: string; correo: string; organizacion: string | null; motivo: string | null;
  creadoEn: string; venceEn: string; vigente: boolean; revocadaEn: string | null; creadoPor: string | null; accesos: number; ultimoAcceso: string | null;
  enlace: string | null;
}
interface AccesoSala { accion: string; documento: string | null; ip: string | null; agente: string | null; en: string }

const ACCION: Record<string, string> = { ingreso: 'Entró con su código', lista: 'Vio la lista de documentos', documento: 'Abrió', documento_sin_marca: 'Abrió (PDF firmado, sin marca)' };

/**
 * Sala de datos: acceso de solo lectura para alguien de afuera (abogado, auditor, perito) a un expediente o documento, por un
 * enlace que vence. Entra con un código por correo; cada PDF lleva una marca de agua con su nombre y cada consulta queda registrada.
 */
@Component({
  selector: 'app-salas-datos',
  imports: [FormsModule, Icono, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .salas { list-style: none; margin: 0; padding: 0; }
    .salas li { display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: .3rem .8rem; align-items: center; padding: .6rem 0; border-bottom: 1px solid var(--borde, #e2e7f0); }
    .salas li:last-child { border-bottom: 0; }
    .registro { list-style: none; margin: 0; padding: 0; max-height: 22rem; overflow: auto; }
    .registro li { display: grid; grid-template-columns: 9.5rem minmax(0, 1fr); gap: .6rem; padding: .35rem 0; border-bottom: 1px solid var(--borde, #e2e7f0); font-size: .88rem; }
  `,
  template: `
    @if (puedeCrear() || lista().length) {
      <section class="tarjeta">
        <div class="tarjeta-cab fila-entre"><div><h2>Sala de datos</h2><p>Acceso de solo lectura para alguien de afuera, con vencimiento, marca de agua personal y registro de cada consulta.</p></div>
          @if (puedeCrear()) { <button class="btn sec chico" type="button" (click)="abrir()"><app-icono nombre="door-open" [tam]="14" />Dar acceso</button> }</div>
        @if (enlace(); as e) {
          <div class="aviso-banda info" style="margin-bottom:.8rem"><app-icono nombre="link" /><div>
            <b>Acceso enviado por correo.</b> Si no le llega, comparta este enlace: solo sirve con el código que llega a su correo.
            <span class="fila-entre" style="gap:.4rem;margin-top:.4rem;justify-content:flex-start">
              <input class="entrada compacta mono" readonly [value]="e" style="flex:1;min-width:12rem" aria-label="Enlace de la sala" />
              <button class="btn fantasma chico" type="button" (click)="copiar(e)"><app-icono nombre="copy" [tam]="14" />Copiar</button>
            </span></div></div>
        }
        @if (lista().length) {
          <ul class="salas">
            @for (s of lista(); track s.id) {
              <li>
                <div><b>{{ s.nombre }}</b>&nbsp;<small class="tenue">{{ s.correo }}{{ s.organizacion ? ' · ' + s.organizacion : '' }}</small><br />
                  <small class="tenue">dio acceso {{ s.creadoPor ?? '—' }} el {{ s.creadoEn | fecha: false }}
                    · {{ s.vigente ? 'vence ' : s.revocadaEn ? 'revocada ' : 'venció ' }}{{ (s.revocadaEn ?? s.venceEn) | fecha: false }}
                    · {{ s.accesos }} consulta{{ s.accesos === 1 ? '' : 's' }}{{ s.ultimoAcceso ? ', la última ' : '' }}{{ s.ultimoAcceso ? (s.ultimoAcceso | fecha) : '' }}</small>
                  @if (s.motivo) { <br /><small>Motivo: {{ s.motivo }}</small> }</div>
                <span class="fila-btn">
                  <span class="pastilla" [class.ok]="s.vigente" [class.error]="!s.vigente">{{ s.vigente ? 'Abierta' : s.revocadaEn ? 'Revocada' : 'Vencida' }}</span>
                  <button class="btn fantasma chico" type="button" (click)="verRegistro(s)"><app-icono nombre="list" [tam]="14" />Registro</button>
                  @if (puedeCrear() && s.vigente) { <button class="btn fantasma chico" type="button" (click)="revocar(s)">Revocar</button> }
                </span>
              </li>
            }
          </ul>
        } @else { <p class="tenue pequeno">Nadie de afuera tiene acceso.</p> }
      </section>
    }

    <dialog #dlg aria-labelledby="tit-sala">
      <form (submit)="$event.preventDefault(); crear()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-sala">Dar acceso de consulta</h2><p>Verá los documentos vigentes que usted puede ver, solo PDF, con una marca de agua con su nombre.</p></div>
          <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          <div class="rejilla-campos">
            <label class="campo"><span>Nombre completo <em>*</em></span>
              <input name="nombre" maxlength="200" [ngModel]="f().nombre" (ngModelChange)="poner('nombre', $event)" [attr.aria-invalid]="!!errores()['nombre']" />
              @if (errores()['nombre']; as e) { <small class="error-campo">{{ e }}</small> }</label>
            <label class="campo"><span>Correo <em>*</em></span>
              <input name="correo" type="email" maxlength="254" [ngModel]="f().correo" (ngModelChange)="poner('correo', $event)" [attr.aria-invalid]="!!errores()['correo']" />
              @if (errores()['correo']; as e) { <small class="error-campo">{{ e }}</small> }</label>
            <label class="campo"><span>Organización</span>
              <input name="organizacion" maxlength="200" placeholder="Bufete, firma auditora…" [ngModel]="f().organizacion" (ngModelChange)="poner('organizacion', $event)" /></label>
            <label class="campo"><span>Acceso por</span>
              <select name="dias" [ngModel]="f().dias" (ngModelChange)="poner('dias', +$event)">
                <option [value]="3">3 días</option><option [value]="7">7 días</option><option [value]="15">15 días</option><option [value]="30">30 días</option><option [value]="90">90 días</option>
              </select></label>
          </div>
          <label class="campo"><span>Motivo</span>
            <input name="motivo" maxlength="500" placeholder="Por ejemplo: revisión de la auditoría externa 2026" [ngModel]="f().motivo" (ngModelChange)="poner('motivo', $event)" /></label>
          @if (errores()['general']; as e) { <p class="error-campo">{{ e }}</p> }
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
          <button class="btn primario" type="submit" [disabled]="enviando()"><app-icono nombre="send" [tam]="16" />Enviar acceso</button></div>
      </form>
    </dialog>

    <dialog #dlgRegistro aria-labelledby="tit-registro">
      <div class="dlg-cab"><div><h2 id="tit-registro">Registro de consultas</h2><p>{{ registroDe() }}</p></div>
        <button class="cerrar" type="button" (click)="dlgRegistro.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
      <div class="dlg-cuerpo">
        <ul class="registro">
          @for (a of registro(); track $index) {
            <li><span class="tenue">{{ a.en | fecha }}</span><span>{{ accion(a.accion) }}{{ a.documento ? ' ' + a.documento : '' }} <small class="tenue">· {{ a.ip ?? '—' }}</small></span></li>
          } @empty { <li><span></span><span class="tenue">Todavía no ha entrado.</span></li> }
        </ul>
      </div>
    </dialog>
  `,
})
export class SalasDatos {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  /** «expedientes» o «documentos». */
  readonly tipo = input.required<'expedientes' | 'documentos'>();
  readonly entidadId = input.required<string>();
  /** Nivel Administrar sobre el expediente o documento. */
  readonly puedeCrear = input(false);
  protected readonly lista = signal<SalaDatos[]>([]);
  protected readonly enlace = signal<string | null>(null);
  protected readonly enviando = signal(false);
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly registro = signal<AccesoSala[]>([]);
  protected readonly registroDe = signal('');
  protected readonly f = signal({ nombre: '', correo: '', organizacion: '', motivo: '', dias: 15 });
  private readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');
  private readonly dlgRegistro = viewChild<ElementRef<HTMLDialogElement>>('dlgRegistro');

  constructor() {
    effect(() => { const t = this.tipo(); const id = this.entidadId(); void this.cargar(t, id); });
  }

  private async cargar(tipo: string, id: string): Promise<void> {
    try { this.lista.set(await firstValueFrom(this.http.get<SalaDatos[]>(`/api/${tipo}/${id}/salas`))); } catch { this.lista.set([]); }
  }

  protected accion = (a: string) => ACCION[a] ?? a;

  protected poner<K extends keyof ReturnType<typeof this.f>>(k: K, v: ReturnType<typeof this.f>[K]): void {
    this.f.update((x) => ({ ...x, [k]: v }));
    this.errores.update((e) => ({ ...e, [k]: '' }));
  }

  protected abrir(): void {
    this.f.set({ nombre: '', correo: '', organizacion: '', motivo: '', dias: 15 });
    this.errores.set({});
    this.dlg()?.nativeElement.showModal();
  }

  protected async crear(): Promise<void> {
    const f = this.f();
    const e: Record<string, string> = {};
    if (f.nombre.trim().length < 3) e['nombre'] = 'Escriba el nombre de la persona.';
    if (!/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(f.correo.trim())) e['correo'] = 'Escriba un correo válido.';
    this.errores.set(e);
    if (Object.keys(e).length) return;
    this.enviando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<SalaDatos>(`/api/${this.tipo()}/${this.entidadId()}/salas`, {
        nombre: f.nombre.trim(), correo: f.correo.trim(), organizacion: f.organizacion.trim() || null, motivo: f.motivo.trim() || null, dias: f.dias,
      }));
      this.dlg()?.nativeElement.close();
      this.enlace.set(r.enlace);
      this.avisos.ok(`${r.nombre} recibió el acceso por correo.`);
      await this.cargar(this.tipo(), this.entidadId());
    } catch (err) {
      const c = erroresCampo(err);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(err) });
    } finally { this.enviando.set(false); }
  }

  protected async verRegistro(s: SalaDatos): Promise<void> {
    this.registroDe.set(`${s.nombre}${s.organizacion ? ' · ' + s.organizacion : ''}`);
    try {
      this.registro.set(await firstValueFrom(this.http.get<AccesoSala[]>(`/api/salas/${s.id}/accesos`)));
      this.dlgRegistro()?.nativeElement.showModal();
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async revocar(s: SalaDatos): Promise<void> {
    if (!await preguntar(`¿Quitar el acceso de ${s.nombre}? El enlace dejará de servir de inmediato.`)) return;
    try {
      await firstValueFrom(this.http.post(`/api/salas/${s.id}/revocar`, {}));
      this.avisos.info(`Se revocó el acceso de ${s.nombre}.`);
      await this.cargar(this.tipo(), this.entidadId());
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async copiar(t: string): Promise<void> {
    try { await navigator.clipboard.writeText(t); this.avisos.ok('Enlace copiado.'); } catch { this.avisos.aviso('No se pudo copiar: selecciónelo y cópielo.'); }
  }
}
