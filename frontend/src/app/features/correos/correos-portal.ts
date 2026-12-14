import { HttpClient, HttpParams } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { Pagina } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe, Paginador, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';

interface CorreoPortal {
  id: string; creadoEn: string; para: string; nombre: string; asunto: string; tipo: string; tipoNombre: string;
  estado: 'enviado' | 'error'; error: string | null; solicitud: string | null;
}
interface Respuesta { pagina: Pagina<CorreoPortal>; total: number; enviados: number; errores: number; }

const TIPOS = [
  { valor: 'cuenta.activacion', nombre: 'Activación de cuenta' }, { valor: 'cuenta.recuperacion', nombre: 'Cambio de contraseña' },
  { valor: 'cuenta.existente', nombre: 'Registro repetido' }, { valor: 'solicitud.recibo', nombre: 'Acuse de solicitud' },
  { valor: 'solicitud.respuesta', nombre: 'Respuesta de solicitud' },
  { valor: 'solicitud.complemento', nombre: 'Documentos adicionales' },
];

function fechaLocal(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

/**
 * Correos enviados a personas del portal ciudadano (no son usuarios del sistema): activación, recuperación, acuse y
 * respuesta de solicitudes. Solo constancia del envío; nunca el contenido ni los códigos.
 */
@Component({
  selector: 'app-correos-portal',
  imports: [FormsModule, Icono, Paginador, Vacio, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (datos(); as r) {
      <div class="rejilla r-3 correos-kpis" style="margin-bottom:1.2rem">
        <button type="button" class="tarjeta kpi enlace-tarjeta" [attr.aria-pressed]="!estado()" (click)="poner(estado, '')">
          <span class="etq"><app-icono nombre="mails" />Correos al ciudadano</span><span class="val">{{ r.total.toLocaleString('es-CR') }}</span><small>en el período y filtros</small></button>
        <button type="button" class="tarjeta kpi enlace-tarjeta ok" [attr.aria-pressed]="estado() === 'enviado'" (click)="poner(estado, 'enviado')">
          <span class="etq"><app-icono nombre="send" />Enviados</span><span class="val">{{ r.enviados.toLocaleString('es-CR') }}</span><small>aceptados por el servicio de correo</small></button>
        <button type="button" class="tarjeta kpi enlace-tarjeta" [class.urgente]="r.errores" [attr.aria-pressed]="estado() === 'error'" (click)="poner(estado, 'error')">
          <span class="etq"><app-icono nombre="circle-x" />Con error</span><span class="val">{{ r.errores.toLocaleString('es-CR') }}</span><small>no salieron</small></button>
      </div>
    }
    <section class="tarjeta">
      <div class="chips" role="group" aria-label="Período">
        <button type="button" class="chip" [attr.aria-pressed]="dias() === 1" (click)="poner(dias, 1)">Hoy</button>
        <button type="button" class="chip" [attr.aria-pressed]="dias() === 7" (click)="poner(dias, 7)">Últimos 7 días</button>
        <button type="button" class="chip" [attr.aria-pressed]="dias() === 30" (click)="poner(dias, 30)">Últimos 30 días</button>
        <button type="button" class="chip" [attr.aria-pressed]="dias() === 0" (click)="poner(dias, 0)">Todo</button>
      </div>
      <div class="filtros">
        <label class="campo buscar"><span class="sr">Buscar</span>
          <app-icono nombre="search" [tam]="16" />
          <input type="search" placeholder="Correo, nombre, asunto o error" [ngModel]="texto()" (ngModelChange)="poner(texto, $event)" />
        </label>
        <label class="campo"><span>Tipo</span>
          <select [ngModel]="tipo()" (ngModelChange)="poner(tipo, $event)">
            <option value="">Todos</option>
            @for (t of tipos; track t.valor) { <option [value]="t.valor">{{ t.nombre }}</option> }
          </select>
        </label>
      </div>
      <div class="tabla-envoltura" [class.cargando]="cargando()" [attr.aria-busy]="cargando()">
        <table class="tabla densa">
          <thead><tr><th>Fecha</th><th>Destinatario</th><th>Correo</th><th class="ocultar-movil">Solicitud</th><th>Estado</th></tr></thead>
          <tbody>
            @for (c of datos()?.pagina?.elementos; track c.id) {
              <tr>
                <td class="pequeno nowrap">{{ c.creadoEn | fecha }}</td>
                <td><div class="doc"><b>{{ c.nombre }}</b><small class="mono">{{ c.para }}</small></div></td>
                <td><div class="doc"><b>{{ c.asunto }}</b><small>{{ c.tipoNombre }}</small></div></td>
                <td class="ocultar-movil pequeno mono">{{ c.solicitud ?? '—' }}</td>
                <td>
                  @if (c.estado === 'enviado') {
                    <span class="pastilla info" title="El servicio de correo lo aceptó."><app-icono nombre="send" [tam]="12" />Enviado</span>
                  } @else {
                    <span class="pastilla error" [title]="c.error ?? ''"><app-icono nombre="circle-x" [tam]="12" />Con error</span>
                    @if (c.error) { <small class="pequeno tenue" style="display:block;max-width:22rem;white-space:normal">{{ c.error }}</small> }
                  }
                </td>
              </tr>
            } @empty {
              <tr><td colspan="5">@if (!cargando()) { <app-vacio icono="mails" titulo="No hay correos al ciudadano con esos filtros" /> }</td></tr>
            }
          </tbody>
        </table>
      </div>
      <app-paginador [pagina]="pagina()" (paginaChange)="pagina.set($event)" [total]="datos()?.pagina?.total ?? 0" [tamano]="50" />
    </section>
  `,
})
export class CorreosPortal {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly tipos = TIPOS;
  protected readonly datos = signal<Respuesta | null>(null);
  protected readonly cargando = signal(false);
  protected readonly dias = signal(7);
  protected readonly texto = signal('');
  protected readonly tipo = signal('');
  protected readonly estado = signal('');
  protected readonly pagina = signal(1);
  private espera: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    effect(() => {
      const t = this.texto();
      this.dias(); this.tipo(); this.estado(); this.pagina();
      clearTimeout(this.espera);
      this.espera = setTimeout(() => void this.cargar(), t ? 350 : 0);
    });
  }

  protected poner<T>(s: { set(v: T): void }, v: T): void { s.set(v); this.pagina.set(1); }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      let p = new HttpParams().set('pagina', this.pagina()).set('tamano', 50);
      if (this.dias()) {
        const d = new Date(); d.setDate(d.getDate() - (this.dias() - 1));
        p = p.set('desde', new Date(`${fechaLocal(d)}T00:00:00`).toISOString());
      }
      if (this.texto()) p = p.set('texto', this.texto());
      if (this.tipo()) p = p.set('tipo', this.tipo());
      if (this.estado()) p = p.set('estado', this.estado());
      this.datos.set(await firstValueFrom(this.http.get<Respuesta>('/api/correo/historial/portal', { params: p })));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.cargando.set(false);
    }
  }
}
