import { ChangeDetectionStrategy, Component, effect, inject, input, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { IaService } from '@core/ia.service';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { MetadatosDocumento, MetadatosService, valorLegible } from '@core/metadatos';
import { NotificacionesService } from '@core/notificaciones.service';
import { CamposTipo } from '@shared/campos-tipo';
import { Icono } from '@shared/icono';

/** Tarjeta «Datos del tipo documental» de la ficha: los campos propios del tipo, con edición si el nivel lo permite. */
@Component({
  selector: 'app-datos-tipo',
  imports: [Icono, CamposTipo],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (datos(); as m) {
      @if (m.campos.length || m.anteriores.length) {
        <section class="tarjeta">
          <div class="tarjeta-cab fila-entre"><div><h2>Datos del tipo documental</h2><p>Campos propios de este tipo de documento; sirven para buscarlo.</p></div>
            @if (m.puedeEditar && m.campos.length && !editando()) { <button class="btn fantasma chico" type="button" (click)="editar()"><app-icono nombre="pencil" [tam]="14" />Editar</button> }</div>
          @if (editando()) {
            <form (submit)="$event.preventDefault(); guardar()" novalidate>
              <app-campos-tipo [tipo]="m.tipoDocumental" [(valores)]="valores" [errores]="errores()" />
              <div class="fila-btn" style="margin-top:.6rem">
                <button class="btn primario chico" type="submit" [disabled]="guardando()">Guardar</button>
                <button class="btn sec chico" type="button" (click)="editando.set(false)">Cancelar</button>
                @if (ia.permite(nivelAcceso())) {
                  <button class="btn fantasma chico" type="button" (click)="sugerir()" [disabled]="sugiriendo()"><app-icono nombre="sparkles" [tam]="14" />{{ sugiriendo() ? 'Leyendo el documento…' : 'Sugerir con IA' }}</button>
                }
              </div>
            </form>
          } @else {
            <dl class="dl">
              @for (c of m.campos; track c.clave) { <dt>{{ c.etiqueta }}</dt><dd [class.tenue]="!c.valor">{{ legible(c.tipo, c.valor) }}</dd> }
              @for (c of m.anteriores; track c.clave) { <dt>{{ c.etiqueta }} <small class="tenue">(de otro tipo)</small></dt><dd>{{ c.valor }}</dd> }
            </dl>
          }
        </section>
      }
    }
  `,
})
export class DatosTipo {
  private readonly servicio = inject(MetadatosService);
  private readonly avisos = inject(NotificacionesService);
  readonly documentoId = input.required<string>();
  /** Cambia cuando la ficha se recarga (por ejemplo, al cambiar el tipo documental). */
  readonly version = input<unknown>(null);
  /** Nivel de acceso del documento: la IA solo lee los niveles que la política permite. */
  readonly nivelAcceso = input('');
  protected readonly ia = inject(IaService);
  private readonly http = inject(HttpClient);
  protected readonly sugiriendo = signal(false);
  protected readonly datos = signal<MetadatosDocumento | null>(null);
  protected readonly editando = signal(false);
  protected readonly guardando = signal(false);
  protected readonly valores = signal<Record<string, string>>({});
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly legible = valorLegible;

  constructor() {
    void this.ia.cargar();
    effect(() => { const id = this.documentoId(); this.version(); void this.cargar(id); });
  }

  private async cargar(id: string): Promise<void> {
    try { this.datos.set(await this.servicio.delDocumento(id)); } catch { this.datos.set(null); }
  }

  protected editar(): void {
    const m = this.datos();
    if (!m) return;
    this.valores.set(Object.fromEntries(m.campos.map((c) => [c.clave, c.valor ?? ''])));
    this.errores.set({});
    this.editando.set(true);
  }

  /** Propone con IA los campos vacíos, leyendo el documento; la persona revisa y guarda. */
  protected async sugerir(): Promise<void> {
    this.sugiriendo.set(true);
    try {
      const m = await firstValueFrom(this.http.post<Record<string, string>>(`/api/ia/documentos/${this.documentoId()}/metadatos`, {}));
      let n = 0;
      this.valores.update((x) => { const r = { ...x }; for (const k of Object.keys(m)) if (!(r[k] ?? '').trim()) { r[k] = m[k]; n++; } return r; });
      if (n) this.avisos.ok(`La IA llenó ${n} dato${n === 1 ? '' : 's'}: revíselos antes de guardar.`); else this.avisos.info('La IA no encontró datos nuevos en el documento.');
    } catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.sugiriendo.set(false); }
  }

  protected async guardar(): Promise<void> {
    this.guardando.set(true);
    try {
      await this.servicio.guardar(this.documentoId(), this.valores());
      this.editando.set(false);
      this.avisos.ok('Datos guardados.');
      await this.cargar(this.documentoId());
    } catch (e) {
      const c = erroresCampo(e);
      if (Object.keys(c).length) this.errores.set(c); else this.avisos.error(mensajeError(e));
    } finally { this.guardando.set(false); }
  }
}
