import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';

export type EstadoActa = 'Preparacion' | 'Grabando' | 'Transcribiendo' | 'Redactando' | 'Lista' | 'Error' | 'EnDocumento' | 'Archivada';

export const NOMBRE_ESTADO_ACTA: Record<EstadoActa, string> = {
  Preparacion: 'En preparación', Grabando: 'Grabando', Transcribiendo: 'Transcribiendo', Redactando: 'La IA está redactando', Lista: 'Lista para revisar',
  Error: 'Con error', EnDocumento: 'En el documento', Archivada: 'Archivada',
};
export const CLASE_ESTADO_ACTA: Record<EstadoActa, string> = {
  Preparacion: '', Grabando: 'aviso', Transcribiendo: 'info', Redactando: 'info', Lista: 'ok', Error: 'error', EnDocumento: 'info', Archivada: 'ok',
};

interface ActaLista { id: string; titulo: string; fecha: string; horaInicio: string | null; lugar: string | null; estado: EstadoActa; borradorId: string; documentoId: string | null; codigo: string | null; duracionSegundos: number | null; }

interface MinutaParaRevisar {
  id: string; titulo: string; fecha: string; circuladaEn: string | null; observacionesHasta: string | null; vencido: boolean; jefatura: boolean; pendientes: number; mias: number;
  conforme: boolean; preparo: string;
}

function hoy(): string {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

/** Mis minutas de reunión y el inicio de una nueva (datos mínimos; lo demás se completa en la minuta). */
@Component({
  selector: 'app-actas-reunion',
  imports: [FormsModule, RouterLink, Icono, Vacio, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .pasos-intro { display: grid; grid-template-columns: repeat(auto-fit, minmax(170px, 1fr)); gap: .8rem; margin: 0; padding: 0; list-style: none; }
    .pasos-intro li { display: grid; grid-template-columns: auto minmax(0, 1fr); gap: .6rem; align-items: start; padding: .8rem; border: 1px solid var(--borde-suave); border-radius: var(--r-md); background: var(--sup-1); }
    .pasos-intro b { display: block; font-size: .92rem; }
    .pasos-intro small { color: var(--texto-suave); font-size: .82rem; }
    .fila-datos { display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: .7rem; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Producción documental</div><h1>Minutas de reunión</h1>
        <p>Grabe la reunión desde el sistema: la transcripción reconoce quién habla, la IA propone los acuerdos con responsable y plazo,
          usted revisa, elige quiénes firman y la minuta se archiva sola en el expediente de minutas de su unidad.</p></div>
      <button class="btn" type="button" (click)="abrir()"><app-icono nombre="mic" [tam]="16" />Nueva minuta</button>
    </div>

    @if (!cargando() && !lista().length) {
      <section class="tarjeta">
        <ol class="pasos-intro" aria-label="Cómo funciona">
          <li><span class="ico-c"><app-icono nombre="users" /></span><span><b>1. Preparar</b><small>Participantes y agenda.</small></span></li>
          <li><span class="ico-c"><app-icono nombre="mic" /></span><span><b>2. Grabar</b><small>Desde la computadora o el celular, o suba el audio.</small></span></li>
          <li><span class="ico-c"><app-icono nombre="sparkles" /></span><span><b>3. Revisar</b><small>La IA propone puntos, acuerdos y pendientes.</small></span></li>
          <li><span class="ico-c"><app-icono nombre="signature" /></span><span><b>4. Firmar y archivar</b><small>Firman quienes usted elija; se archiva solo.</small></span></li>
        </ol>
      </section>
    }

    @if (revisiones().length) {
      <section class="tarjeta">
        <div class="tarjeta-cab"><h2>Para su revisión</h2><small class="tenue">Minutas de otras personas en las que participó o que dirige como jefatura</small></div>
        <ul class="lista">
          @for (v of revisiones(); track v.id) {
            <li class="con-boton"><a class="fila-boton" [routerLink]="['/actas-reunion', v.id, 'revision']">
              <span class="ico-c"><app-icono nombre="message-square-text" /></span>
              <span class="txt"><b>{{ v.titulo }}</b>
                <small>{{ v.fecha | fecha: false }} · preparó {{ v.preparo }}@if (v.vencido) { · plazo vencido } @else if (v.observacionesHasta) { · revisar hasta el {{ v.observacionesHasta | fecha: false }} }</small></span>
              <span class="fila-btn" style="align-self:center">
                @if (v.jefatura) { <span class="pastilla" [class.aviso]="v.pendientes > 0">{{ v.pendientes ? v.pendientes + ' por resolver' : 'Sin pendientes' }}</span> }
                @else if (v.conforme) { <span class="pastilla ok">Revisada</span> }
                @else if (v.mias) { <span class="pastilla info">{{ v.mias }} observación(es)</span> }
                @else { <span class="pastilla aviso">Por revisar</span> }
              </span>
            </a></li>
          }
        </ul>
      </section>
    }

    <section class="tarjeta">
      <div class="tarjeta-cab"><h2>Mis minutas</h2></div>
      <ul class="lista" [class.cargando]="cargando()" [attr.aria-busy]="cargando()">
        @for (a of lista(); track a.id) {
          <li class="con-boton"><a class="fila-boton" [routerLink]="a.estado === 'Archivada' && a.documentoId ? ['/documentos', a.documentoId] : ['/actas-reunion', a.id]">
            <span class="ico-c" [class.ok]="a.estado === 'Archivada'"><app-icono [nombre]="a.estado === 'Archivada' ? 'circle-check' : 'mic'" /></span>
            <span class="txt"><b>{{ a.titulo }}</b>
              <small>{{ a.fecha | fecha: false }}@if (a.horaInicio) { · {{ a.horaInicio }} }@if (a.lugar) { · {{ a.lugar }} }@if (a.duracionSegundos) { · {{ duracion(a.duracionSegundos) }} de grabación }
                @if (a.codigo) { · <span class="mono">{{ a.codigo }}</span> }</small></span>
            <span class="fila-btn" style="align-self:center"><span [class]="'pastilla ' + clase(a.estado)">{{ nombre(a.estado) }}</span></span>
          </a></li>
        } @empty {
          <li>@if (!cargando()) { <app-vacio icono="mic" titulo="Todavía no tiene minutas de reunión." /> }</li>
        }
      </ul>
    </section>

    <dialog #dlg aria-labelledby="tit-nueva-acta" style="max-width:620px">
      <form (submit)="$event.preventDefault(); crear()">
        <div class="dlg-cab"><div><h2 id="tit-nueva-acta">Nueva minuta de reunión</h2><p>Lo demás (participantes, agenda y firmas) se completa en la minuta.</p></div>
          <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          <label class="campo"><span>Nombre de la reunión</span>
            <input name="titulo" required minlength="3" maxlength="300" placeholder="Reunión de coordinación semanal" [ngModel]="titulo()" (ngModelChange)="titulo.set($event)" /></label>
          <div class="fila-datos">
            <label class="campo"><span>Fecha</span><input name="fecha" type="date" required [ngModel]="fecha()" (ngModelChange)="fecha.set($event)" /></label>
            <label class="campo"><span>Hora de inicio</span><input name="hora" type="time" [ngModel]="hora()" (ngModelChange)="hora.set($event)" /></label>
            <label class="campo"><span>Modalidad</span>
              <select name="modalidad" [ngModel]="modalidad()" (ngModelChange)="modalidad.set($event)">
                <option value="Presencial">Presencial</option><option value="Virtual">Virtual</option><option value="Mixta">Mixta</option>
              </select></label>
          </div>
          <label class="campo"><span>Lugar o enlace</span><input name="lugar" maxlength="300" placeholder="Sala de reuniones 2 · Teams" [ngModel]="lugar()" (ngModelChange)="lugar.set($event)" /></label>
        </div>
        <div class="dlg-pie">
          <button class="btn fantasma" type="button" (click)="dlg.close()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="creando() || titulo().trim().length < 3">{{ creando() ? 'Preparando…' : 'Crear minuta' }}</button>
        </div>
      </form>
    </dialog>
  `,
})
export class ActasReunion {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly avisos = inject(NotificacionesService);
  private readonly dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');

  protected readonly lista = signal<ActaLista[]>([]);
  protected readonly revisiones = signal<MinutaParaRevisar[]>([]);
  protected readonly cargando = signal(true);
  protected readonly creando = signal(false);
  protected readonly titulo = signal('');
  protected readonly fecha = signal(hoy());
  protected readonly hora = signal('');
  protected readonly lugar = signal('');
  protected readonly modalidad = signal('Presencial');

  constructor() {
    void this.cargar();
    if (inject(ActivatedRoute).snapshot.queryParamMap.get('nueva')) setTimeout(() => this.abrir());
  }

  private async cargar(): Promise<void> {
    this.http.get<MinutaParaRevisar[]>('/api/actas-reunion/revisiones').subscribe({ next: (r) => this.revisiones.set(r), error: () => this.revisiones.set([]) });
    try { this.lista.set(await firstValueFrom(this.http.get<ActaLista[]>('/api/actas-reunion'))); }
    catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.cargando.set(false); }
  }

  protected abrir(): void {
    this.titulo.set(''); this.fecha.set(hoy()); this.hora.set(''); this.lugar.set(''); this.modalidad.set('Presencial');
    this.dlg().nativeElement.showModal();
  }

  protected async crear(): Promise<void> {
    if (this.creando()) return;
    this.creando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ id: string; aviso: string | null }>('/api/actas-reunion', {
        titulo: this.titulo().trim(), fecha: this.fecha() || null, horaInicio: this.hora() || null, lugar: this.lugar().trim() || null, modalidad: this.modalidad(),
      }));
      if (r.aviso) this.avisos.aviso(r.aviso);
      this.dlg().nativeElement.close();
      await this.router.navigate(['/actas-reunion', r.id]);
    } catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.creando.set(false); }
  }

  protected nombre(e: EstadoActa): string { return NOMBRE_ESTADO_ACTA[e] ?? e; }
  protected clase(e: EstadoActa): string { return CLASE_ESTADO_ACTA[e] ?? ''; }
  protected duracion(s: number): string { return duracion(s); }
}

export function duracion(s: number): string {
  const h = Math.floor(s / 3600), m = Math.floor((s % 3600) / 60), x = s % 60;
  return h ? `${h} h ${String(m).padStart(2, '0')} min` : `${m}:${String(x).padStart(2, '0')}`;
}
