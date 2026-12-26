import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';

import { preguntar } from '@shared/pregunta';
interface BorradorEnPapelera { id: string; titulo: string; tipoDocumental: string; descartadoEn: string; vence: string; }
interface DocumentoEnPapelera { id: string; codigo: string; titulo: string | null; motivo: string | null; anuladoPor: string | null; anuladoEn: string; vence: string; }
interface DocumentoBorrado { id: string; codigo: string; titulo: string | null; motivo: string | null; borradoPor: string | null; borradoEn: string; vence: string; }
interface Contenido { dias: number; borradores: BorradorEnPapelera[]; documentos: DocumentoEnPapelera[]; borrados: DocumentoBorrado[]; puedeBorrar: boolean; administraSegunda: boolean; }
interface EnSegunda {
  id: string; codigo: string; titulo: string | null; tipoDocumental: string; motivo: string | null; borradoPor: string | null; borradoEn: string;
  enviadoPor: string | null; enviadoEn: string | null; porVencimiento: boolean;
}

/**
 * Papelera: documentos borrados (los que borró la persona), borradores descartados y documentos anulados que todavía se pueden
 * recuperar. Lo que se elimina de la papelera, o vence en ella, pasa a la papelera de la administración: solo quien tiene
 * «papelera.administrar» lo ve, lo recupera o lo elimina definitivamente. Un documento anulado no se borra nunca.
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
    .fila-btn { display: flex; flex-wrap: wrap; gap: .4rem; justify-content: flex-end; }
    @media (max-width: 640px) {
      .fila-p { grid-template-columns: 1fr; }
      .fila-btn { justify-content: flex-start; }
    }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Mi trabajo</div><h1>Papelera</h1>
        <p>Recupere lo que se borró, se anuló o se descartó por error.
          @if (datos(); as d) { @if (d.dias > 0) { Hay {{ d.dias }} días para hacerlo. } }
          Lo que se elimina de aquí, o vence, pasa a la papelera de la administración. Un documento anulado nunca se borra: queda archivado como anulado.</p></div>
    </div>
    @if (cargando()) {
      <p class="tenue">Cargando…</p>
    } @else if (datos(); as d) {
      @if (d.dias <= 0) {
        <div class="aviso-banda info"><app-icono nombre="info" /><div>La organización desactivó la recuperación (parámetro «Días para recuperar lo anulado o descartado»).</div></div>
      } @else if (!d.borradores.length && !d.documentos.length && !d.borrados.length) {
        @if (!d.administraSegunda || d.puedeBorrar) {
        <app-vacio icono="trash-2" titulo="La papelera está vacía" texto="Aquí aparecen los documentos que borre, los borradores que descarte y los documentos anulados que usted administra." /> }
      } @else {
        @if (d.borrados.length) {
          <section class="tarjeta">
            <div class="tarjeta-cab"><h2>Documentos borrados</h2></div>
            @for (x of d.borrados; track x.id) {
              <div class="fila-p">
                <div>
                  <b>{{ x.codigo }}</b> {{ x.titulo ?? 'Documento de acceso reservado' }}
                  <p class="tenue">Borrado {{ x.borradoEn | fecha }}{{ x.borradoPor ? ' por ' + x.borradoPor : '' }}{{ x.motivo ? ' · ' + x.motivo : '' }}</p>
                  <span class="quedan" [class.pronto]="dias(x.vence) <= 3">{{ quedan(x.vence) }}</span>
                </div>
                <div class="fila-btn">
                  <button class="btn sec chico" type="button" (click)="restaurarBorrado(x)" [disabled]="trabajando() === x.id">
                    <app-icono nombre="rotate-ccw" [tam]="14" />Restaurar</button>
                  <button class="btn sec chico" type="button" (click)="eliminarBorrado(x)" [disabled]="trabajando() === x.id" title="Pasa a la papelera de la administración">
                    <app-icono nombre="trash-2" [tam]="14" />Eliminar</button>
                </div>
              </div>
            }
          </section>
        }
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
      @if (d.administraSegunda) {
        <section class="tarjeta" style="margin-top:1rem">
          <div class="tarjeta-cab"><div><h2>Papelera de la administración</h2>
            <p>Lo que se eliminó de la papelera o venció en ella. Puede recuperarlo o eliminarlo definitivamente: se destruye el archivo y queda constancia en la bitácora.</p></div></div>
          @for (x of segunda(); track x.id) {
            <div class="fila-p">
              <div>
                <b>{{ x.codigo }}</b> {{ x.titulo ?? 'Documento de acceso reservado' }} <span class="tenue">· {{ x.tipoDocumental }}</span>
                <p class="tenue">Borrado {{ x.borradoEn | fecha }}{{ x.borradoPor ? ' por ' + x.borradoPor : '' }}{{ x.motivo ? ' · ' + x.motivo : '' }}
                  · {{ x.porVencimiento ? 'venció en la papelera' : 'eliminado de la papelera' + (x.enviadoPor ? ' por ' + x.enviadoPor : '') }}</p>
              </div>
              <div class="fila-btn">
                <button class="btn sec chico" type="button" (click)="recuperar(x)" [disabled]="trabajando() === x.id"><app-icono nombre="rotate-ccw" [tam]="14" />Recuperar</button>
                <button class="btn peligro chico" type="button" (click)="eliminarDefinitivo(x)" [disabled]="trabajando() === x.id"><app-icono nombre="trash-2" [tam]="14" />Eliminar definitivamente</button>
              </div>
            </div>
          } @empty { <p class="tenue">No hay documentos en la papelera de la administración.</p> }
        </section>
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
  protected readonly segunda = signal<EnSegunda[]>([]);

  constructor() { void this.cargar(); }

  private async cargar(): Promise<void> {
    try {
      const d = await firstValueFrom(this.http.get<Contenido>('/api/papelera'));
      this.datos.set(d);
      if (d.administraSegunda) this.segunda.set(await firstValueFrom(this.http.get<EnSegunda[]>('/api/papelera/administracion')));
    }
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
    if (!await preguntar(`¿Restaurar ${x.codigo}? Vuelve a estar vigente y queda registrado en la bitácora.`)) return;
    await this.accion(x.id, `/api/papelera/documentos/${x.id}/restaurar`, `${x.codigo} se restauró.`);
  }

  protected async restaurarBorrado(x: DocumentoBorrado): Promise<void> {
    await this.accion(x.id, `/api/papelera/borrados/${x.id}/restaurar`, `${x.codigo} se restauró.`);
  }

  protected async eliminarBorrado(x: DocumentoBorrado): Promise<void> {
    if (!await preguntar(`¿Eliminar ${x.codigo} de la papelera? Ya no podrá restaurarlo usted: solo la administración podrá recuperarlo.`)) return;
    await this.accion(x.id, `/api/papelera/borrados/${x.id}/eliminar`, `${x.codigo} pasó a la papelera de la administración.`);
  }

  protected async recuperar(x: EnSegunda): Promise<void> {
    if (!await preguntar(`¿Recuperar ${x.codigo}? Vuelve a estar vigente donde estaba y queda registrado en la bitácora.`)) return;
    await this.accion(x.id, `/api/papelera/administracion/${x.id}/recuperar`, `${x.codigo} se recuperó.`);
  }

  protected async eliminarDefinitivo(x: EnSegunda): Promise<void> {
    const motivo = prompt(`Eliminar definitivamente ${x.codigo}: se destruye el archivo y no se puede deshacer.\n\nMotivo (mínimo 10 caracteres):`);
    if (motivo === null) return;
    if (motivo.trim().length < 10) { this.avisos.error('Indique un motivo de al menos 10 caracteres.'); return; }
    await this.accion(x.id, `/api/papelera/administracion/${x.id}/eliminar`, `${x.codigo} se eliminó definitivamente.`, { motivo: motivo.trim() });
  }

  protected async restaurarBorrador(x: BorradorEnPapelera): Promise<void> {
    await this.accion(x.id, `/api/papelera/borradores/${x.id}/restaurar`, `«${x.titulo}» volvió a sus borradores.`);
  }

  private async accion(id: string, url: string, ok: string, cuerpo: object = {}): Promise<void> {
    this.trabajando.set(id);
    try {
      await firstValueFrom(this.http.post(url, cuerpo));
      this.avisos.ok(ok);
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e, 'No se pudo completar la acción.'));
    } finally {
      this.trabajando.set(null);
    }
  }
}
