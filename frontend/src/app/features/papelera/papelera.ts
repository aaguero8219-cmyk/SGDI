import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';

interface BorradorEnPapelera { id: string; titulo: string; tipoDocumental: string; descartadoEn: string; vence: string; }
interface DocumentoEnPapelera { id: string; codigo: string; titulo: string | null; motivo: string | null; anuladoPor: string | null; anuladoEn: string; vence: string; }
interface Contenido { dias: number; borradores: BorradorEnPapelera[]; documentos: DocumentoEnPapelera[]; }

/**
 * Papelera: borradores descartados (los de la persona) y documentos anulados (los que puede administrar) que todavía se
 * pueden recuperar. Un documento anulado no se borra nunca; pasado el plazo solo deja de poder restaurarse.
 */
@Component({
  selector: 'app-papelera',
  imports: [Icono, Vacio, FechaPipe, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .fila-p { display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: .8rem; align-items: center; padding: .75rem 0; border-bottom: 1px solid var(--borde, #e2e7f0); }
    .fila-p:last-child { border-bottom: 0; }
    .fila-p p { margin: .15rem 0 0; font-size: .85rem; }
    .quedan { font-size: .78rem; }
    .quedan.pronto { color: var(--peligro, #b03030); font-weight: 600; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Mi trabajo</div><h1>Papelera</h1>
        <p>Recupere lo que se anuló o se descartó por error.
          @if (datos(); as d) { @if (d.dias > 0) { Hay {{ d.dias }} días para hacerlo. } }
          Un documento anulado nunca se borra: pasado el plazo queda archivado como anulado.</p></div>
    </div>
    @if (cargando()) {
      <p class="tenue">Cargando…</p>
    } @else if (datos(); as d) {
      @if (d.dias <= 0) {
        <div class="aviso-banda info"><app-icono nombre="info" /><div>La organización desactivó la recuperación (parámetro «Días para recuperar lo anulado o descartado»).</div></div>
      } @else if (!d.borradores.length && !d.documentos.length) {
        <app-vacio icono="trash-2" titulo="La papelera está vacía" texto="Aquí aparecen los borradores que descarte y los documentos anulados que usted administra." />
      } @else {
        @if (d.documentos.length) {
          <section class="tarjeta">
            <div class="tarjeta-cab"><h2>Documentos anulados</h2></div>
            @for (x of d.documentos; track x.id) {
              <div class="fila-p">
                <div>
                  <a [routerLink]="['/documentos', x.id]"><b>{{ x.codigo }}</b></a> {{ x.titulo ?? 'Documento de acceso reservado' }}
                  <p class="tenue">Anulado {{ x.anuladoEn | fecha }}{{ x.anuladoPor ? ' por ' + x.anuladoPor : '' }}{{ x.motivo ? ' · ' + x.motivo : '' }}</p>
                  <span class="quedan" [class.pronto]="dias(x.vence) <= 3">{{ quedan(x.vence) }}</span>
                </div>
                <button class="btn sec chico" type="button" (click)="restaurarDocumento(x)" [disabled]="trabajando() === x.id">
                  <app-icono nombre="rotate-ccw" [tam]="14" />Restaurar</button>
              </div>
            }
          </section>
        }
        @if (d.borradores.length) {
          <section class="tarjeta">
            <div class="tarjeta-cab"><h2>Mis borradores descartados</h2></div>
            @for (x of d.borradores; track x.id) {
              <div class="fila-p">
                <div>
                  <b>{{ x.titulo }}</b>
                  <p class="tenue">Descartado {{ x.descartadoEn | fecha }}</p>
                  <span class="quedan" [class.pronto]="dias(x.vence) <= 3">{{ quedan(x.vence) }}</span>
                </div>
                <button class="btn sec chico" type="button" (click)="restaurarBorrador(x)" [disabled]="trabajando() === x.id">
                  <app-icono nombre="rotate-ccw" [tam]="14" />Recuperar</button>
              </div>
            }
          </section>
        }
      }
    }
  `,
})
export class Papelera {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly datos = signal<Contenido | null>(null);
  protected readonly cargando = signal(true);
  protected readonly trabajando = signal<string | null>(null);

  constructor() { void this.cargar(); }

  private async cargar(): Promise<void> {
    try { this.datos.set(await firstValueFrom(this.http.get<Contenido>('/api/papelera'))); }
    catch (e) { this.avisos.error(mensajeError(e, 'No se pudo cargar la papelera.')); }
    finally { this.cargando.set(false); }
  }

  protected dias(vence: string): number {
    return Math.max(0, Math.ceil((new Date(vence).getTime() - Date.now()) / 86_400_000));
  }

  protected quedan(vence: string): string {
    const n = this.dias(vence);
    return n <= 0 ? 'Último día para recuperarlo' : n === 1 ? 'Queda 1 día' : `Quedan ${n} días`;
  }

  protected async restaurarDocumento(x: DocumentoEnPapelera): Promise<void> {
    if (!confirm(`¿Restaurar ${x.codigo}? Vuelve a estar vigente y queda registrado en la bitácora.`)) return;
    await this.accion(x.id, `/api/papelera/documentos/${x.id}/restaurar`, `${x.codigo} se restauró.`);
  }

  protected async restaurarBorrador(x: BorradorEnPapelera): Promise<void> {
    await this.accion(x.id, `/api/papelera/borradores/${x.id}/restaurar`, `«${x.titulo}» volvió a sus borradores.`);
  }

  private async accion(id: string, url: string, ok: string): Promise<void> {
    this.trabajando.set(id);
    try {
      await firstValueFrom(this.http.post(url, {}));
      this.avisos.ok(ok);
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e, 'No se pudo restaurar.'));
    } finally {
      this.trabajando.set(null);
    }
  }
}
