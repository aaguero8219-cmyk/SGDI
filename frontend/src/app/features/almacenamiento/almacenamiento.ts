import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { EstadoAlmacenamiento, NOMBRES_PROVEEDOR, tamanoLegible } from '@core/documentos';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { Icono } from '@shared/icono';
import { FechaPipe } from '@shared/comunes';
import { Nivel } from '@shared/nivel';

import { preguntar } from '@shared/pregunta';
interface EstadoFirmaDigital {
  servicio: { anclas: string[]; tsa: string | null; puedeFirmar: boolean } | null; error: string | null; inventario: number; firmas: number; sinIdentificacion: number;
  porVencer: { documentoId: string; codigo: string | null; versionNumero: number; selloVence: string; ultimoError: string | null; intentos: number }[];
}
interface EstadoBusqueda { estados: { estado: string; cantidad: number }[]; pendientes: number; ocrImagenes: boolean; ocrPdf: boolean; }

@Component({
  selector: 'app-almacenamiento',
  imports: [RouterLink, Icono, Nivel, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Seguridad y cumplimiento</div><h1>Almacenamiento y cifrado</h1>
        <p>Los archivos se cifran en el servidor antes de enviarse al proveedor. Las credenciales de cada proveedor se configuran en Integraciones y las claves maestras fuera del sistema (variables de entorno o bóveda de secretos); aquí se ve su estado.</p></div>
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
        <div class="tarjeta-cab fila-entre"><div><h2>Repositorios</h2>
          <p>El principal guarda los archivos en línea. El secundario y el terciario son copias fuera de línea: cada noche, de {{ hora(e.sincronizacion.horaInicio) }} a {{ hora(e.sincronizacion.horaFin) }}, reciben lo que aún no tienen. Si el principal falla, los archivos se leen de una copia.</p></div>
          <span class="fila-btn">
            @if (sesion.tiene('parametros.ver')) { <a class="btn sec chico" routerLink="/parametros"><app-icono nombre="sliders-horizontal" [tam]="14" />Elegir repositorios</a> }
            @if (sesion.tiene('integraciones.gestionar') && e.respaldos.length) {
              <button class="btn chico" type="button" (click)="sincronizar()" [disabled]="sincronizando() || e.sincronizacion.enCurso">
                <app-icono nombre="cloud-upload" [tam]="14" [class.giro]="e.sincronizacion.enCurso" />{{ e.sincronizacion.enCurso ? 'Sincronizando…' : 'Sincronizar ahora' }}</button>
            }
          </span></div>
        <table class="tabla densa">
          <thead><tr><th>Rol</th><th>Repositorio</th><th>Contenido</th><th>Estado</th></tr></thead>
          <tbody>
            <tr><td><b>Principal</b> <span class="tenue pequeno">en línea</span></td><td>{{ nombre(e.principal) }}</td>
              <td>{{ uso(e.principal).versiones }} versiones · {{ tamano(uso(e.principal).bytes) }}</td>
              <td>@if (disponible(e.principal)) { <span class="pastilla ok">Disponible</span> } @else { <span class="pastilla error">No disponible</span> }</td></tr>
            @for (r of e.respaldos; track r.rol) {
              <tr><td><b>{{ r.rol === 'secundario' ? 'Secundario' : 'Terciario' }}</b> <span class="tenue pequeno">fuera de línea</span></td><td>{{ r.nombre }}</td>
                <td>{{ r.copias }} copias · {{ tamano(r.bytes) }}</td>
                <td>@if (!r.configurado) { <span class="pastilla error">No configurado</span> }
                  @else if (r.pendientes) { <span class="pastilla aviso">{{ r.pendientes }} por sincronizar</span> }
                  @else { <span class="pastilla ok">Al día</span> }</td></tr>
            } @empty {
              <tr><td colspan="4" class="tenue pequeno">Sin copias fuera de línea. Elija el repositorio secundario y el terciario en Parametrización → Almacenamiento.</td></tr>
            }
          </tbody>
        </table>
        @if (e.respaldos.length) {
          <p class="pequeno tenue" style="margin-top:.6rem">
            @if (!e.sincronizacion.activa) { <b>La sincronización nocturna está apagada.</b> }
            Última sincronización: {{ e.sincronizacion.ultimaEjecucion ? (e.sincronizacion.ultimaEjecucion | fecha) : 'nunca' }}.
            @if (e.sincronizacion.ultima; as u) {
              @for (x of u.repositorios; track x.rol) { {{ x.nombre }}: {{ x.copiadas }} copiada(s){{ x.fallidas ? ', ' + x.fallidas + ' con error' : '' }}. }
            }
          </p>
        }
      </section>

      <section class="tarjeta">
        <div class="tarjeta-cab"><div><h2>Reglas por nivel de acceso</h2><p>Repositorio principal de cada nivel. Se cambian en Parametrización → Almacenamiento.</p></div>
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
    @if (sesion.tiene('firma_digital.administrar')) {
      <section class="tarjeta">
        <div class="tarjeta-cab fila-entre"><div><h2>Firma digital certificada</h2><p>Servicio interno de firma (PAdES B-LTA), anclas de confianza e inventario de sellos para la conservación a largo plazo.</p></div>
          <span class="fila-btn">
            <button class="btn sec chico" type="button" (click)="cargarFirma()"><app-icono nombre="refresh-cw" [tam]="14" />Actualizar</button>
            <button class="btn sec chico" type="button" (click)="resellar()" [disabled]="resellando()"><app-icono nombre="stamp" [tam]="14" [class.giro]="resellando()" />Volver a sellar ahora</button>
          </span></div>
        @if (firma(); as f) {
          @if (f.error) { <div class="aviso-banda error pequeno"><app-icono nombre="circle-alert" /><div>{{ f.error }}</div></div> }
          @if (f.servicio; as s) {
            <div class="fila-btn" style="margin-bottom:.8rem">
              <span class="pastilla" [class.ok]="s.puedeFirmar" [class.error]="!s.puedeFirmar"><app-icono [nombre]="s.puedeFirmar ? 'circle-check' : 'circle-alert'" [tam]="12" />{{ s.puedeFirmar ? 'Puede firmar' : 'No puede firmar' }}</span>
              <span class="pastilla">TSA: {{ s.tsa ?? 'sin configurar' }}</span>
              <span class="pastilla">{{ f.firmas }} firmas certificadas</span>
              <span class="pastilla">{{ f.inventario }} documentos en el inventario de sellos</span>
              @if (f.sinIdentificacion) { <span class="pastilla aviso" title="Sin identificación no pueden firmar ni ingresar con firma digital">{{ f.sinIdentificacion }} cuentas activas sin identificación</span> }
            </div>
            @if (s.tsa?.includes('PRUEBAS')) {
              <div class="aviso-banda aviso pequeno" style="margin-bottom:.8rem"><app-icono nombre="triangle-alert" /><div><b>Modo de pruebas.</b> La raíz y la TSA son de pruebas: estas firmas NO son firma digital certificada. En producción cargue las raíces oficiales y la TSA nacional.</div></div>
            }
            <b class="pequeno">Anclas de confianza (compare cada huella con la publicación oficial)</b>
            <ul class="pequeno mono" style="margin:.3rem 0 .8rem 1rem;overflow-wrap:anywhere">@for (a of s.anclas; track a) { <li>{{ a }}</li> } @empty { <li>Ninguna: no se puede validar ni firmar.</li> }</ul>
          }
          <b class="pequeno">Sellos por vencer dentro del margen</b>
          <table class="tabla densa">
            <thead><tr><th>Documento</th><th>Versión</th><th>Sello vence</th><th>Estado</th></tr></thead>
            <tbody>
              @for (x of f.porVencer; track x.documentoId) {
                <tr><td><a [routerLink]="['/documentos', x.documentoId]" class="mono">{{ x.codigo }}</a></td><td>{{ x.versionNumero }}</td><td>{{ x.selloVence | fecha: false }}</td>
                  <td>@if (x.ultimoError) { <span class="pastilla error" [title]="x.ultimoError">Error ({{ x.intentos }})</span> } @else { <span class="pastilla aviso">Pendiente</span> }</td></tr>
              } @empty { <tr><td colspan="4" class="tenue pequeno">Ningún sello vence dentro del margen.</td></tr> }
            </tbody>
          </table>
        }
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
            <thead><tr><th>Resultado</th><th>Versiones</th><th><span class="sr">Acciones</span></th></tr></thead>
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
    if (this.sesion.tiene('firma_digital.administrar')) void this.cargarFirma();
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

  protected readonly sincronizando = signal(false);
  protected readonly hora = (h: number) => `${String(h).padStart(2, '0')}:00`;

  async sincronizar(): Promise<void> {
    this.sincronizando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ iniciada: boolean }>('/api/almacenamiento/sincronizar', {}));
      this.avisos.ok(r.iniciada ? 'Sincronización iniciada. El resultado queda en la bitácora; actualice para ver el avance.' : 'Ya hay una sincronización en curso.');
      await this.probar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.sincronizando.set(false);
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
    if (!estado && !await preguntar('¿Reindexar todas las versiones? Puede tardar si hay muchos escaneos.')) return;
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

  protected readonly firma = signal<EstadoFirmaDigital | null>(null);
  protected readonly resellando = signal(false);

  async cargarFirma(): Promise<void> {
    try {
      this.firma.set(await firstValueFrom(this.http.get<EstadoFirmaDigital>('/api/firma-digital/estado')));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  async resellar(): Promise<void> {
    this.resellando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ resellados: number; fallidos: number }>('/api/firma-digital/resellar', {}));
      if (r.fallidos) this.avisos.error(`${r.resellados} re-sellados, ${r.fallidos} con error.`);
      else this.avisos.ok(r.resellados ? `${r.resellados} documento(s) re-sellados.` : 'No había sellos por vencer dentro del margen.');
      await this.cargarFirma();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.resellando.set(false);
    }
  }

  protected uso(c: string) {
    return this.estado()?.uso.find((u) => u.proveedor === c) ?? { versiones: 0, bytes: 0 };
  }

  protected disponible(c: string): boolean {
    return !!this.estado()?.proveedores.find((p) => p.codigo === c)?.disponible;
  }

  protected icono(c: string): string {
    return ({ s3: 'hard-drive', azure_blob: 'cloud', sharepoint: 'building-2' } as Record<string, string>)[c] ?? 'network';
  }

  protected color(c: string): string {
    return ({ s3: '#c7511f', azure_blob: '#0078d4', sharepoint: '#036c70' } as Record<string, string>)[c] ?? '#334155';
  }
}
