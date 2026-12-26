import { HttpClient, HttpEventType } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { descargarProtegido } from '@core/documentos';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { MigracionSharePoint } from './migracion-sharepoint';

import { preguntar } from '@shared/pregunta';
interface Informe {
  id: string; simulacion: boolean; estado: string; expedientesNuevos: number; documentosNuevos: number; versiones: number; omitidos: number;
  errores: { archivo: string; fila: number; referencia: string | null; mensaje: string }[]; totalErrores: number;
}
interface Historial { id: string; nombreArchivo: string; simulacion: boolean; estado: string; expedientesNuevos: number; documentosNuevos: number; versiones: number; omitidos: number; errores: number; creadoEn: string; }

/** Migración desde un sistema anterior: plantilla, simulación con informe por fila e importación del paquete limpio. */
@Component({
  selector: 'app-migracion',
  imports: [Icono, FechaPipe, MigracionSharePoint],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Administración</div><h1>Migración de datos</h1>
        <p>Importe expedientes y documentos de un sistema anterior con un paquete ZIP, desde una carpeta de red o directamente desde SharePoint. Primero se simula: no se escribe nada
          hasta que no haya errores. Lo ya migrado (misma referencia) se omite, así que puede importar por partes.</p></div>
      @if (origen() === 'zip') { <button class="btn sec" type="button" (click)="plantilla()"><app-icono nombre="file-down" [tam]="16" />Descargar plantilla</button> }
    </div>
    <div class="pestanas" role="tablist" aria-label="Origen de la migración" style="margin-bottom:1rem">
      <button type="button" role="tab" [attr.aria-selected]="origen() === 'zip'" (click)="origen.set('zip')"><app-icono nombre="folder-input" [tam]="14" />Paquete ZIP</button>
      <button type="button" role="tab" [attr.aria-selected]="origen() === 'sharepoint'" (click)="origen.set('sharepoint')"><app-icono nombre="building-2" [tam]="14" />Desde SharePoint</button>
      <button type="button" role="tab" [attr.aria-selected]="origen() === 'carpeta'" (click)="origen.set('carpeta')"><app-icono nombre="folder-open" [tam]="14" />Desde carpeta de red</button>
    </div>
    @if (origen() === 'sharepoint') { <app-migracion-sharepoint origen="sharepoint" (procesado)="cargarHistorial()" /> }
    @else if (origen() === 'carpeta') { <app-migracion-sharepoint origen="carpeta" (procesado)="cargarHistorial()" /> } @else {
    <section class="tarjeta pila">
      <div class="fila-btn">
        <label class="btn sec" [class.deshabilitado]="ocupado()">
          <input type="file" accept=".zip,application/zip" class="sr" [disabled]="ocupado()" (change)="elegir($any($event.target).files?.[0]); $any($event.target).value = ''" />
          <app-icono nombre="folder-input" [tam]="16" />Elegir paquete ZIP</label>
        @if (archivo(); as a) { <span class="pequeno"><b>{{ a.name }}</b> · {{ (a.size / 1048576).toFixed(1) }} MB</span> }
      </div>
      <div class="fila-btn">
        <button class="btn sec" type="button" (click)="ejecutar('simular')" [disabled]="!archivo() || ocupado()"><app-icono nombre="list-checks" [tam]="16" />Simular</button>
        <button class="btn" type="button" (click)="ejecutar('importar')" [disabled]="!archivo() || ocupado() || !simulacionLimpia()"
          [title]="simulacionLimpia() ? '' : 'Simule primero el mismo paquete sin errores'"><app-icono nombre="folder-input" [tam]="16" />Importar</button>
        @if (progreso() !== null) { <span class="pequeno tenue">Enviando {{ progreso() }} %…</span> }
        @else if (ocupado()) { <span class="pequeno tenue"><app-icono nombre="refresh-cw" [tam]="12" class="giro" /> Procesando (cifra cada archivo)…</span> }
      </div>
      @if (informe(); as i) {
        <div class="aviso-banda" [class.ok]="i.totalErrores === 0" [class.error]="i.totalErrores > 0">
          <app-icono [nombre]="i.totalErrores === 0 ? 'circle-check' : 'circle-alert'" />
          <div><b>{{ i.estado }}.</b> {{ i.expedientesNuevos }} expedientes, {{ i.documentosNuevos }} documentos y {{ i.versiones }} versiones
            {{ i.simulacion ? 'por importar' : 'importados' }}; {{ i.omitidos }} ya migrados (omitidos).
            @if (i.totalErrores) { <br />{{ i.totalErrores }} error(es): corríjalos en el paquete y vuelva a simular. }</div>
        </div>
        @if (i.errores.length) {
          <div class="tabla-envoltura"><table class="tabla densa">
            <thead><tr><th>Archivo</th><th>Fila</th><th>Referencia</th><th>Problema</th></tr></thead>
            <tbody>@for (e of i.errores; track $index) { <tr><td class="mono">{{ e.archivo }}</td><td>{{ e.fila }}</td><td class="mono">{{ e.referencia ?? '—' }}</td><td>{{ e.mensaje }}</td></tr> }</tbody>
          </table></div>
        }
      }
    </section>
    }
    <section class="tarjeta">
      <div class="tarjeta-cab"><h2>Historial</h2></div>
      <table class="tabla densa">
        <thead><tr><th>Fecha</th><th>Paquete</th><th>Resultado</th><th>Exp.</th><th>Docs</th><th>Versiones</th><th>Omitidos</th><th>Errores</th><th><span class="sr-solo">Acta</span></th></tr></thead>
        <tbody>
          @for (h of historial(); track h.id) {
            <tr><td class="pequeno">{{ h.creadoEn | fecha }}</td><td>{{ h.nombreArchivo }}</td>
              <td><span class="pastilla" [class.ok]="h.estado === 'Importada'" [class.error]="h.errores > 0">{{ h.estado }}</span></td>
              <td>{{ h.expedientesNuevos }}</td><td>{{ h.documentosNuevos }}</td><td>{{ h.versiones }}</td><td>{{ h.omitidos }}</td><td>{{ h.errores }}</td>
              <td>@if (!h.simulacion && h.documentosNuevos + h.expedientesNuevos > 0) { <button class="btn fantasma chico" type="button" (click)="acta(h)" [attr.aria-label]="'Acta de migración de ' + h.nombreArchivo" title="Acta de migración (PDF)"><app-icono nombre="file-text" [tam]="14" /></button> }</td></tr>
          } @empty { <tr><td colspan="9" class="tenue pequeno">Sin importaciones.</td></tr> }
        </tbody>
      </table>
    </section>
  `,
})
export class Migracion {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly origen = signal<'zip' | 'sharepoint' | 'carpeta'>('zip');
  protected readonly archivo = signal<File | null>(null);
  protected readonly informe = signal<Informe | null>(null);
  protected readonly historial = signal<Historial[]>([]);
  protected readonly ocupado = signal(false);
  protected readonly progreso = signal<number | null>(null);
  protected readonly simulacionLimpia = signal(false);

  constructor() {
    void this.cargarHistorial();
  }

  protected async cargarHistorial(): Promise<void> {
    this.historial.set(await firstValueFrom(this.http.get<Historial[]>('/api/migracion')).catch(() => []));
  }

  protected elegir(f: File | undefined): void {
    this.archivo.set(f ?? null);
    this.informe.set(null);
    this.simulacionLimpia.set(false);
  }

  protected async plantilla(): Promise<void> {
    try { await descargarProtegido(this.http, '/api/migracion/plantilla', 'plantilla-migracion-sgdi.zip'); } catch (e) { this.avisos.error(mensajeError(e)); }
  }
  /** Acta de migración en PDF: lo que entró, con la huella SHA-256 de cada archivo, para firmar. */
  protected async acta(h: Historial): Promise<void> {
    try { await descargarProtegido(this.http, `/api/migracion/acta?ids=${h.id}`, `acta-migracion-${h.creadoEn.slice(0, 10)}.pdf`); }
    catch (e) { this.avisos.error(mensajeError(e, 'No se pudo generar el acta.')); }
  }


  protected async ejecutar(accion: 'simular' | 'importar'): Promise<void> {
    const f = this.archivo();
    if (!f) return;
    if (accion === 'importar' && !await preguntar('¿Importar el paquete? Se crearán los expedientes y documentos, y cada archivo se cifrará.')) return;
    this.ocupado.set(true);
    this.progreso.set(0);
    this.http.post<Informe>(`/api/migracion/${accion}`, f, {
      headers: { 'Content-Type': 'application/zip', 'X-Nombre-Archivo': encodeURIComponent(f.name) }, reportProgress: true, observe: 'events',
    }).subscribe({
      next: (ev) => {
        if (ev.type === HttpEventType.UploadProgress && ev.total) this.progreso.set(Math.round((ev.loaded / ev.total) * 100));
        if (ev.type === HttpEventType.UploadProgress && ev.total && ev.loaded >= ev.total) this.progreso.set(null);
        if (ev.type === HttpEventType.Response && ev.body) {
          this.informe.set(ev.body);
          this.simulacionLimpia.set(accion === 'simular' && ev.body.totalErrores === 0);
          if (accion === 'importar' && ev.body.estado === 'Importada') { this.avisos.ok('Importación terminada.'); this.simulacionLimpia.set(false); }
        }
      },
      error: (e) => { this.avisos.error(mensajeError(e)); this.ocupado.set(false); this.progreso.set(null); },
      complete: () => { this.ocupado.set(false); this.progreso.set(null); void this.cargarHistorial(); },
    });
  }
}
