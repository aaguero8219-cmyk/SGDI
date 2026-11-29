import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { EstadoAlmacenamiento, NOMBRES_PROVEEDOR, tamanoLegible } from '@core/documentos';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';

interface EstadoBusqueda { estados: { estado: string; cantidad: number }[]; pendientes: number; ocrImagenes: boolean; ocrPdf: boolean; }

@Component({
  selector: 'app-almacenamiento',
  imports: [RouterLink, Icono, Nivel],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Seguridad y auditoría</div><h1>Almacenamiento y cifrado</h1>
        <p>Los archivos se cifran en el servidor antes de enviarse al proveedor. Las credenciales de cada proveedor y las claves maestras se configuran fuera del sistema (variables de entorno o bóveda de secretos); aquí se ve su estado.</p></div>
      <button class="btn sec" type="button" (click)="probar()" [disabled]="probando()">
        <app-icono [nombre]="probando() ? 'refresh-cw' : 'refresh-cw'" [tam]="16" [class.giro]="probando()" />Probar conexiones</button>
    </div>

    @if (estado(); as e) {
      <div class="aviso-banda pequeno" [class.ok]="e.kekConfigurada" [class.error]="!e.kekConfigurada" style="margin-bottom:1.2rem">
        <app-icono [nombre]="e.kekConfigurada ? 'key-round' : 'shield-alert'" />
        <div>@if (e.kekConfigurada) { <b>Clave maestra activa: <span class="mono">{{ e.kekActiva }}</span>.</b> {{ e.algoritmo }}. }
          @else { <b>No hay clave maestra configurada.</b> No se pueden registrar documentos hasta definir Almacenamiento:Claves. }</div>
      </div>

      <section class="rejilla r-3" style="margin-bottom:1.2rem">
        @for (p of e.proveedores; track p.codigo) {
          <article class="tarjeta proveedor">
            <div class="espacio">
              <span class="logo" [style.background]="color(p.codigo)"><app-icono [nombre]="icono(p.codigo)" [tam]="22" /></span>
              @if (!p.configurado) { <span class="pastilla">No configurado</span> }
              @else if (p.disponible) { <span class="pastilla ok"><app-icono nombre="circle-check" [tam]="12" />Disponible</span> }
              @else { <span class="pastilla error"><app-icono nombre="circle-alert" [tam]="12" />Sin conexión</span> }
            </div>
            <div><h3>{{ p.nombre }}</h3><p class="pequeno tenue">{{ p.detalle }}</p></div>
            <div class="medidor espacio"><span>{{ uso(p.codigo).versiones }} versiones · {{ tamano(uso(p.codigo).bytes) }}</span>
              @if (p.milisegundosRespuesta !== null) { <span>{{ p.milisegundosRespuesta }} ms</span> }</div>
          </article>
        }
      </section>

      <section class="tarjeta">
        <div class="tarjeta-cab"><div><h2>Reglas por nivel de acceso</h2><p>Dónde se guarda cada nivel. Se cambian en Parametrización → Almacenamiento.</p></div>
          @if (sesion.tiene('parametros.ver')) { <a class="btn sec chico" routerLink="/parametros"><app-icono nombre="sliders-horizontal" [tam]="14" />Parametrizar</a> }</div>
        <table class="tabla densa">
          <thead><tr><th>Nivel</th><th>Proveedor</th><th>Estado</th></tr></thead>
          <tbody>
            @for (r of e.reglas; track r.nivel) {
              <tr><td><app-nivel [codigo]="r.nivel" /></td><td>{{ nombre(r.proveedor) }}</td>
                <td>@if (disponible(r.proveedor)) { <span class="pastilla ok">Listo</span> } @else { <span class="pastilla error">Proveedor no disponible</span> }</td></tr>
            }
          </tbody>
        </table>
      </section>
    }
    @if (sesion.tiene('busqueda.administrar')) {
      <section class="tarjeta">
        <div class="tarjeta-cab fila-entre"><div><h2>Búsqueda en el contenido</h2><p>Texto extraído para buscar dentro de los archivos (solo niveles público e interno). Los escaneos se reconocen con OCR.</p></div>
          <button class="btn sec chico" type="button" (click)="cargarBusqueda()"><app-icono nombre="refresh-cw" [tam]="14" />Actualizar</button></div>
        @if (busqueda(); as b) {
          <div class="fila-btn" style="margin-bottom:.8rem">
            <span class="pastilla" [class.ok]="b.ocrImagenes" [class.aviso]="!b.ocrImagenes"><app-icono [nombre]="b.ocrImagenes ? 'circle-check' : 'triangle-alert'" [tam]="12" />OCR de imágenes {{ b.ocrImagenes ? 'activo' : 'no disponible' }}</span>
            <span class="pastilla" [class.ok]="b.ocrPdf" [class.aviso]="!b.ocrPdf"><app-icono [nombre]="b.ocrPdf ? 'circle-check' : 'triangle-alert'" [tam]="12" />OCR de PDF escaneados {{ b.ocrPdf ? 'activo' : 'no disponible' }}</span>
            <span class="pastilla">{{ b.pendientes }} versiones en cola</span>
          </div>
          <table class="tabla densa">
            <thead><tr><th>Resultado</th><th>Versiones</th><th></th></tr></thead>
            <tbody>
              @for (x of b.estados; track x.estado) {
                <tr><td>{{ nombreEstado(x.estado) }}</td><td>{{ x.cantidad }}</td>
                  <td style="text-align:right">@if (x.estado !== 'Extraido' && x.estado !== 'Omitido') {
                    <button class="btn fantasma chico" type="button" (click)="reindexar(x.estado)" [disabled]="reindexando()"><app-icono nombre="rotate-ccw" [tam]="14" />Reintentar</button> }</td></tr>
              } @empty { <tr><td colspan="3" class="tenue pequeno">Aún no se ha indexado nada.</td></tr> }
            </tbody>
          </table>
          <div class="fila-btn" style="margin-top:.8rem">
            <button class="btn sec chico" type="button" (click)="reindexar(null)" [disabled]="reindexando()"><app-icono nombre="refresh-cw" [tam]="14" [class.giro]="reindexando()" />Reindexar todo</button>
            <span class="pequeno tenue">Vuelve a extraer el texto de todas las versiones en segundo plano.</span>
          </div>
        }
      </section>
    }
  `,
})
export class Almacenamiento {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly sesion = inject(SesionService);
  protected readonly estado = signal<EstadoAlmacenamiento | null>(null);
  protected readonly probando = signal(false);
  protected readonly tamano = tamanoLegible;
  protected readonly nombre = (c: string) => NOMBRES_PROVEEDOR[c] ?? c;

  constructor() {
    void this.probar();
    if (this.sesion.tiene('busqueda.administrar')) void this.cargarBusqueda();
  }

  async probar(): Promise<void> {
    this.probando.set(true);
    try {
      this.estado.set(await firstValueFrom(this.http.get<EstadoAlmacenamiento>('/api/almacenamiento/estado')));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.probando.set(false);
    }
  }

  protected readonly busqueda = signal<EstadoBusqueda | null>(null);
  protected readonly reindexando = signal(false);
  protected readonly nombreEstado = (e: string) => ({ Extraido: 'Texto extraído', SinTexto: 'Sin texto reconocible', Omitido: 'Omitido por nivel de acceso', Error: 'Error al extraer' })[e] ?? e;

  async cargarBusqueda(): Promise<void> {
    try {
      this.busqueda.set(await firstValueFrom(this.http.get<EstadoBusqueda>('/api/busqueda/estado')));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  async reindexar(estado: string | null): Promise<void> {
    if (!estado && !confirm('¿Reindexar todas las versiones? Puede tardar si hay muchos escaneos.')) return;
    this.reindexando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ encoladas: number }>('/api/busqueda/reindexar', { estado }));
      this.avisos.ok(`${r.encoladas} versiones vuelven a la cola de indexación.`);
      await this.cargarBusqueda();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.reindexando.set(false);
    }
  }

  protected uso(c: string) {
    return this.estado()?.uso.find((u) => u.proveedor === c) ?? { versiones: 0, bytes: 0 };
  }

  protected disponible(c: string): boolean {
    return !!this.estado()?.proveedores.find((p) => p.codigo === c)?.disponible;
  }

  protected icono(c: string): string {
    return c === 's3' ? 'hard-drive' : c === 'sharepoint' ? 'building-2' : 'network';
  }

  protected color(c: string): string {
    return c === 's3' ? '#c7511f' : c === 'sharepoint' ? '#036c70' : '#334155';
  }
}
