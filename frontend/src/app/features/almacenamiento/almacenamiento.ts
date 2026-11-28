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
