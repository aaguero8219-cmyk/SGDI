import { HttpClient } from '@angular/common/http';
import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { CiudadanoService } from '@core/ciudadano';
import { mensajeError } from '@core/interceptor';
import { Icono } from '@shared/icono';
import { PortalMarco } from './marco';

interface NotificacionBuzon {
  id: string; codigo: string; documento: string; titulo: string | null; mensaje: string | null;
  enviadaEn: string; abiertaEn: string | null; tenidaPorNotificadaEl: string | null;
}

/**
 * Buzón de notificaciones formales de la cuenta: lo que la institución notificó al correo verificado de la persona.
 * Abrir el documento aquí deja el mismo acuse que el enlace del correo.
 */
@Component({
  selector: 'app-portal-buzon',
  imports: [Icono, PortalMarco, DatePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .pila { display: grid; gap: .7rem; max-width: 760px; }
    .bz-item { display: grid; grid-template-columns: 40px minmax(0, 1fr) auto; gap: .8rem; align-items: center; padding: .9rem 1rem; border: 1px solid var(--borde-suave); border-radius: 12px; background: var(--sup, #fff); }
    .bz-item.nueva { border-color: var(--azul); box-shadow: 0 0 0 1px var(--azul) inset; }
    .bz-item b { display: block; }
    .bz-item small { display: block; color: var(--texto-tenue); }
    .bz-item p { margin: .3rem 0 0; white-space: pre-line; font-size: .9rem; }
    .bz-ico { display: grid; place-items: center; width: 40px; height: 40px; border-radius: 10px; background: var(--realce); color: var(--azul); }
    .bz-marca { display: inline-block; margin-left: .4rem; padding: .05rem .45rem; border-radius: 999px; background: var(--azul); color: #fff; font-size: .72rem; vertical-align: middle; }
    @media (max-width: 560px) { .bz-item { grid-template-columns: minmax(0, 1fr); } .bz-ico { display: none; } }
  `,
  template: `
    <app-portal-marco>
      <div class="pt-cab"><div><h1>Notificaciones</h1>
        <p class="tenue">Documentos que la institución le notificó formalmente a su correo. Al abrir uno queda registrado como recibido (acuse).</p></div></div>
      @if (error()) { <div class="pt-aviso-mal" role="alert"><app-icono nombre="circle-alert" [tam]="18" /><span>{{ error() }}</span></div> }
      @if (lista(); as l) {
        @if (l.length) {
          <div class="pila">
            @for (n of l; track n.id) {
              <article class="bz-item" [class.nueva]="!n.abiertaEn">
                <span class="bz-ico" aria-hidden="true"><app-icono nombre="mail" [tam]="20" /></span>
                <div>
                  <b>{{ n.titulo ?? n.documento }} @if (!n.abiertaEn) { <span class="bz-marca">Sin abrir</span> }</b>
                  <small>{{ n.codigo }} · {{ n.documento }} · enviada el {{ n.enviadaEn | date: 'dd/MM/yyyy HH:mm' }}</small>
                  @if (n.abiertaEn) { <small>Abierta el {{ n.abiertaEn | date: 'dd/MM/yyyy HH:mm' }}</small> }
                  @else if (n.tenidaPorNotificadaEl) { <small>Se tiene por notificada el {{ n.tenidaPorNotificadaEl | date: 'dd/MM/yyyy' }}, aunque no la abra.</small> }
                  @if (n.mensaje) { <p>{{ n.mensaje }}</p> }
                </div>
                <button class="btn prim chico" type="button" [disabled]="ocupado() === n.id" (click)="abrir(n)"><app-icono nombre="download" [tam]="14" />Abrir documento</button>
              </article>
            }
          </div>
        } @else {
          <div class="pt-vacio"><span class="pt-ico"><app-icono nombre="mail" [tam]="26" /></span><h2>No tiene notificaciones</h2>
            <p>Cuando la institución le notifique un documento a {{ ciudadano.sesion()?.correo ?? 'su correo' }}, aparecerá aquí.</p></div>
        }
      } @else if (!error()) { <p class="tenue">Cargando…</p> }
    </app-portal-marco>
  `,
})
export class PortalBuzon {
  protected readonly ciudadano = inject(CiudadanoService);
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  protected readonly lista = signal<NotificacionBuzon[] | null>(null);
  protected readonly error = signal('');
  protected readonly ocupado = signal('');

  constructor() {
    if (!this.ciudadano.activa()) {
      void this.router.navigate(['/portal/ingresar'], { queryParams: { volver: '/portal/notificaciones' } });
      return;
    }
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try { this.lista.set(await firstValueFrom(this.http.get<NotificacionBuzon[]>('/api/ciudadano/notificaciones'))); }
    catch (e) { this.error.set(mensajeError(e, 'No se pudieron cargar las notificaciones.')); }
  }

  protected async abrir(n: NotificacionBuzon): Promise<void> {
    this.ocupado.set(n.id);
    try {
      const blob = await firstValueFrom(this.http.get(`/api/ciudadano/notificaciones/${n.id}/documento`, { responseType: 'blob' }));
      const url = URL.createObjectURL(blob);
      window.open(url, '_blank', 'noopener');
      setTimeout(() => URL.revokeObjectURL(url), 60_000);
      if (!n.abiertaEn) this.lista.update((l) => l?.map((x) => x.id === n.id ? { ...x, abiertaEn: new Date().toISOString() } : x) ?? null);
    } catch (e) { this.error.set(mensajeError(e, 'No se pudo abrir el documento.')); }
    finally { this.ocupado.set(''); }
  }
}
