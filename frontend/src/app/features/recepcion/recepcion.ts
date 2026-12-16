import { HttpClient, HttpParams } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Recepcion as FilaRecepcion } from '@core/archivo';
import { ConfiguracionService } from '@core/configuracion.service';
import { CatalogosService } from '@core/documentos';
import { mensajeError } from '@core/interceptor';
import { ElementoCatalogo, Pagina } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe, Paginador, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';
import { Distribuir } from './distribuir';

@Component({
  selector: 'app-recepcion',
  imports: [FormsModule, RouterLink, Icono, Paginador, Vacio, FechaPipe, Nivel, Distribuir],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Producción documental</div><h1>Recepción y distribución</h1>
        <p>Correspondencia entrante registrada y a quién se distribuyó. Cada destino la atiende desde su bandeja.</p></div>
      <a class="btn" routerLink="/captura" [queryParams]="{ recepcion: 1 }"><app-icono nombre="mail-plus" [tam]="16" />Registrar correspondencia</a>
    </div>
    <section class="tarjeta">
      <div class="filtros">
        <label class="campo buscar"><span class="sr">Buscar</span><app-icono nombre="search" [tam]="16" />
          <input type="search" placeholder="Código, asunto o remitente" [ngModel]="texto()" (ngModelChange)="texto.set($event); pagina.set(1)" /></label>
      </div>
      <div class="tabla-envoltura" [class.cargando]="cargando()" [attr.aria-busy]="cargando()">
        <table class="tabla">
          <thead><tr><th>Documento</th><th class="ocultar-movil">Remitente</th><th class="ocultar-movil">Canal</th><th>Nivel</th><th>Distribución</th><th><span class="sr">Acciones</span></th></tr></thead>
          <tbody>
            @for (r of datos()?.elementos; track r.id) {
              <tr>
                <td><div class="doc"><a [routerLink]="['/documentos', r.id]"><b>{{ r.titulo }}</b></a><small><span class="mono">{{ r.codigo }}</span> · {{ r.creadoEn | fecha }}</small></div></td>
                <td class="ocultar-movil">{{ r.remitente ?? '—' }}</td>
                <td class="ocultar-movil pequeno">{{ canal(r.canalRecepcion) }}</td>
                <td><app-nivel [codigo]="r.nivelAcceso" /></td>
                <td>@if (!r.distribuciones) { <span class="pastilla aviso">Sin distribuir</span> }
                  @else if (r.pendientes) { <span class="pastilla info">{{ r.pendientes }} de {{ r.distribuciones }} en trámite</span> }
                  @else { <span class="pastilla ok"><app-icono nombre="check" [tam]="12" />{{ r.distribuciones }} atendidas</span> }</td>
                <td><button class="btn sec chico" type="button" (click)="dist.abrir(r.id, r.codigo, r.tipoDocumental)"><app-icono nombre="send" [tam]="14" />Distribuir</button></td>
              </tr>
            } @empty {
              <tr><td colspan="6">@if (!cargando()) { <app-vacio icono="inbox" titulo="No hay correspondencia registrada" texto="Registre lo recibido por ventanilla, correo, portal o mensajería." /> }</td></tr>
            }
          </tbody>
        </table>
      </div>
      <app-paginador [pagina]="pagina()" (paginaChange)="pagina.set($event)" [total]="datos()?.total ?? 0" [tamano]="tamano()" />
    </section>
    <app-distribuir #dist (distribuido)="distribuido($event)" />
  `,
})
export class Recepcion {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly config = inject(ConfiguracionService);
  protected readonly dist = viewChild.required(Distribuir);
  protected readonly texto = signal('');
  protected readonly pagina = signal(1);
  protected readonly tamano = computed(() => this.config.filasPorPagina());
  protected readonly datos = signal<Pagina<FilaRecepcion> | null>(null);
  protected readonly cargando = signal(false);
  private readonly canales = signal<ElementoCatalogo[]>([]);
  private espera: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    void inject(CatalogosService).lista('canal_recepcion').then((l) => this.canales.set(l));
    effect(() => {
      const t = this.texto();
      [this.pagina(), this.tamano()].forEach(() => undefined);
      clearTimeout(this.espera);
      this.espera = setTimeout(() => void this.cargar(), t ? 300 : 0);
    });
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    let p = new HttpParams().set('pagina', this.pagina()).set('tamano', this.tamano());
    if (this.texto().trim()) p = p.set('texto', this.texto().trim());
    try {
      this.datos.set(await firstValueFrom(this.http.get<Pagina<FilaRecepcion>>('/api/recepcion', { params: p })));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.cargando.set(false);
    }
  }

  protected canal(c: string | null): string {
    return c ? (this.canales().find((x) => x.codigo === c)?.nombre ?? c) : '—';
  }

  protected distribuido(n: number): void {
    this.avisos.ok(`Distribuido a ${n} destino(s).`);
    void this.cargar();
  }
}
