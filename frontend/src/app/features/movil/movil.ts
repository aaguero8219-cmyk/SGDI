import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { SesionService } from '@core/sesion.service';
import { Icono } from '@shared/icono';

interface Elemento { clave: string; tipo: string; id: string; titulo: string; detalle: string | null; enlace: string | null; fecha: string; vence: string | null; urgencia: string | null; }
interface Grupo { codigo: string; nombre: string; clase: string; total: number; vencidos: number; porVencer: number; elementos: Elemento[]; }
interface Resumen { avisos: number; pendientes: number; vencidos: number; grupos: Grupo[]; }

/**
 * Vista pensada para el celular (y acceso directo de la aplicación instalada): todo lo pendiente en tarjetas grandes,
 * con aprobación o rechazo directo de las tareas de flujo y un buscador. El resto se abre en su pantalla de siempre.
 */
@Component({
  selector: 'app-movil',
  imports: [FormsModule, RouterLink, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mv">
      <header class="mv-cab">
        <div><small>{{ saludo() }}</small><h1>{{ nombre() }}</h1></div>
        <button class="btn fantasma icono" type="button" (click)="cargar()" [disabled]="cargando()" aria-label="Actualizar"><app-icono nombre="refresh-cw" [tam]="18" [class.giro]="cargando()" /></button>
      </header>

      <form class="mv-buscar" role="search" (ngSubmit)="buscar()">
        <app-icono nombre="search" [tam]="18" /><label class="sr" for="mv-q">Buscar documentos</label>
        <input id="mv-q" name="q" type="search" placeholder="Buscar documentos y expedientes" [ngModel]="q()" (ngModelChange)="q.set($event)" enterkeyhint="search" />
      </form>

      @if (r(); as x) {
        <div class="mv-cifras">
          <div [class.alerta]="x.vencidos > 0"><b>{{ x.vencidos }}</b><span>Vencidos</span></div>
          <div><b>{{ x.pendientes }}</b><span>Pendientes</span></div>
          <div><b>{{ x.avisos }}</b><span>Avisos nuevos</span></div>
        </div>

        <nav class="mv-rapidos" aria-label="Accesos rápidos">
          <a routerLink="/captura"><app-icono nombre="file-plus-2" [tam]="20" />Registrar</a>
          <a routerLink="/captura-camara"><app-icono nombre="camera" [tam]="20" />Fotografiar</a>
          <a routerLink="/tareas"><app-icono nombre="list-checks" [tam]="20" />Tareas</a>
          <a routerLink="/recepcion"><app-icono nombre="inbox" [tam]="20" />Recibidos</a>
          <a routerLink="/verificar"><app-icono nombre="badge-check" [tam]="20" />Verificar</a>
        </nav>

        @if (!x.grupos.length) {
          <div class="mv-vacio"><app-icono nombre="circle-check" [tam]="40" /><h2>Todo al día</h2><p>No tiene pendientes ni avisos nuevos.</p></div>
        }
        @for (g of x.grupos; track g.codigo) {
          <section class="mv-grupo" [attr.aria-labelledby]="'mv-' + g.codigo">
            <h2 [id]="'mv-' + g.codigo">{{ g.nombre }} <span class="mv-num">{{ g.total }}</span>@if (g.vencidos) { <span class="pastilla error">{{ g.vencidos }} vencidos</span> }</h2>
            @for (e of g.elementos; track e.clave) {
              <article class="mv-item" [class.vencido]="e.urgencia === 'vencido'" [class.hecho]="hechos().includes(e.clave)">
                <div class="mv-item-txt">
                  <b>{{ e.titulo }}</b>
                  @if (e.detalle) { <small>{{ e.detalle }}</small> }
                  @if (e.vence) { <small class="mv-vence"><app-icono nombre="clock" [tam]="12" />{{ textoVence(e) }}</small> }
                </div>
                @if (hechos().includes(e.clave)) {
                  <span class="pastilla ok"><app-icono nombre="check" [tam]="12" />Listo</span>
                } @else if (e.tipo === 'tarea') {
                  <div class="mv-acciones">
                    <button class="btn" type="button" (click)="atender(e, true)" [disabled]="ocupado() === e.clave"><app-icono nombre="check" [tam]="16" />Aprobar</button>
                    <button class="btn sec" type="button" (click)="atender(e, false)" [disabled]="ocupado() === e.clave"><app-icono nombre="x" [tam]="16" />Rechazar</button>
                    @if (e.enlace) { <a class="btn fantasma" [routerLink]="e.enlace">Ver</a> }
                  </div>
                } @else if (e.enlace) {
                  <a class="btn sec mv-abrir" [routerLink]="e.enlace" [attr.aria-label]="'Abrir ' + e.titulo"><app-icono nombre="arrow-right" [tam]="16" /></a>
                }
              </article>
            }
          </section>
        }
      } @else if (error()) {
        <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div>
      } @else {
        <div class="mv-cifras" aria-hidden="true"><div class="tg-cargando"></div><div class="tg-cargando"></div><div class="tg-cargando"></div></div>
      }
      @if (instalable()) {
        <button class="mv-instalar" type="button" (click)="instalar()"><app-icono nombre="smartphone" [tam]="18" /><span><b>Instalar SGDI en este dispositivo</b><small>Ábralo desde la pantalla de inicio, como una aplicación.</small></span></button>
      }
    </div>
  `,
})
export class Movil {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly sesion = inject(SesionService);
  protected readonly r = signal<Resumen | null>(null);
  protected readonly cargando = signal(false);
  protected readonly error = signal('');
  protected readonly q = signal('');
  protected readonly ocupado = signal<string | null>(null);
  protected readonly hechos = signal<string[]>([]);
  protected readonly instalable = signal(false);
  private aviso: (Event & { prompt: () => Promise<void> }) | null = null;

  protected readonly nombre = computed(() => this.sesion.usuario()?.nombreCompleto?.split(' ')[0] ?? '');
  protected readonly saludo = computed(() => { const h = new Date().getHours(); return h < 12 ? 'Buenos días' : h < 19 ? 'Buenas tardes' : 'Buenas noches'; });

  constructor() {
    void this.cargar();
    addEventListener('beforeinstallprompt', (e) => { e.preventDefault(); this.aviso = e as Event & { prompt: () => Promise<void> }; this.instalable.set(true); });
  }

  protected async cargar(): Promise<void> {
    this.cargando.set(true);
    this.error.set('');
    try { this.r.set(await firstValueFrom(this.http.get<Resumen>('/api/resumen-ingreso'))); this.hechos.set([]); }
    catch (e) { this.error.set(mensajeError(e)); }
    finally { this.cargando.set(false); }
  }

  protected async atender(e: Elemento, aprobar: boolean): Promise<void> {
    let comentario: string | null = null;
    if (!aprobar) {
      comentario = prompt('Motivo del rechazo (obligatorio):')?.trim() ?? null;
      if (!comentario) return;
    }
    this.ocupado.set(e.clave);
    try {
      await firstValueFrom(this.http.post(`/api/flujos/tareas/${e.id}/atender`, { aprobar, comentario }));
      this.hechos.update((l) => [...l, e.clave]);
    } catch (err) { this.error.set(mensajeError(err)); }
    finally { this.ocupado.set(null); }
  }

  protected textoVence(e: Elemento): string {
    const dias = Math.round((new Date(e.vence + 'T00:00:00').getTime() - new Date(new Date().toDateString()).getTime()) / 86400000);
    return dias < 0 ? `Venció hace ${-dias} día${dias === -1 ? '' : 's'}` : dias === 0 ? 'Vence hoy' : `Vence en ${dias} día${dias === 1 ? '' : 's'}`;
  }

  protected buscar(): void {
    const q = this.q().trim();
    if (q.length >= 2) void this.router.navigate(['/buscar'], { queryParams: { q } });
  }

  protected async instalar(): Promise<void> {
    await this.aviso?.prompt();
    this.instalable.set(false);
  }
}
