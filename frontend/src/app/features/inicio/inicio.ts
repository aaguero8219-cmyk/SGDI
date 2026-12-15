import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ConfiguracionService } from '@core/configuracion.service';
import { ResumenBitacora } from '@core/modelos';
import { Distribucion, ResumenBandeja } from '@core/archivo';
import { Pagina } from '@core/modelos';
import { SesionService } from '@core/sesion.service';
import { FechaPipe } from '@shared/comunes';
import { Nivel } from '@shared/nivel';
import { Icono } from '@shared/icono';

@Component({
  selector: 'app-inicio',
  imports: [RouterLink, Icono, FechaPipe, Nivel],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div>
        <div class="ceja">{{ config.empresa() }}</div>
        <h1>{{ saludo() }}, {{ nombre() }}</h1>
        <p>{{ config.lema() }}. Estas son las opciones habilitadas para sus roles.</p>
      </div>
    </div>

    @if (!sesion.usuario()?.mfaActivo && sesion.metodoIngreso() === 'contrasena') {
      <div class="aviso-banda aviso" style="margin-bottom:1.2rem">
        <app-icono nombre="shield-alert" />
        <div><b>Proteja su cuenta.</b> Active la verificación en dos pasos desde <a routerLink="/perfil">Mi perfil</a>; toma menos de un minuto.</div>
      </div>
    }

    @if (bandeja(); as b) {
      @if (b.pendientes + b.recibidas > 0) {
        <a class="aviso-banda" [class.error]="b.vencidas > 0" [class.info]="!b.vencidas" routerLink="/bandeja" style="margin-bottom:1.2rem;text-decoration:none">
          <app-icono nombre="inbox" />
          <div><b>Tiene {{ b.pendientes + b.recibidas }} {{ b.pendientes + b.recibidas === 1 ? 'documento' : 'documentos' }} en su bandeja</b>
            @if (b.pendientes) { · {{ b.pendientes }} sin leer }@if (b.vencidas) { · <b>{{ b.vencidas }} vencidos</b> }@if (b.porVencer) { · {{ b.porVencer }} vencen pronto }</div>
        </a>
      }
    }

    @if (asignadas(); as a) {
      @if (a.total > 0) {
        <section class="tarjeta asignadas" style="margin-bottom:1.4rem" aria-labelledby="tit-asignadas">
          <div class="tarjeta-cab"><h2 id="tit-asignadas">Documentos asignados a usted</h2>
            <p>{{ a.total }} por atender. Atiéndalos antes de su fecha límite; le llegarán recordatorios mientras sigan pendientes.</p></div>
          <ul class="lista">
            @for (d of a.elementos; track d.id) {
              <li>
                <span class="ico-c" [class.error]="d.vencida"><app-icono nombre="user-check" /></span>
                <span class="txt">
                  <b><a [routerLink]="['/documentos', d.documentoId]">{{ d.tituloDocumento }}</a>
                    @if (d.vencida) { <span class="pastilla error">Vencida</span> } @else if (d.fechaLimite && d.fechaLimite <= pronto) { <span class="pastilla oro">Vence pronto</span> }</b>
                  <small><span class="mono">{{ d.documento }}</span> · Asignó {{ d.enviadoPor }}@if (d.fechaLimite) { · <b>Fecha límite {{ d.fechaLimite | fecha: false }}</b> }</small>
                  @if (d.instruccion) { <small>«{{ d.instruccion }}»</small> }
                </span>
                <app-nivel [codigo]="d.nivelAcceso" />
              </li>
            }
          </ul>
          <a class="btn sec chico" routerLink="/bandeja" style="margin-top:.6rem"><app-icono nombre="inbox" [tam]="14" />Ir a mi bandeja</a>
        </section>
      }
    }

    @if (resumen(); as r) {
      <section class="rejilla r-4" style="margin-bottom:1.4rem" aria-label="Actividad de las últimas 24 horas">
        <a class="tarjeta kpi enlace-tarjeta" routerLink="/bitacora">
          <span class="etq"><app-icono nombre="scroll-text" />Eventos (24 h)</span><span class="val">{{ r.total24h }}</span><small>registrados en la bitácora</small>
        </a>
        <a class="tarjeta kpi enlace-tarjeta" [class.urgente]="r.denegados24h > 0" routerLink="/bitacora" [queryParams]="{ resultado: 'Denegado' }">
          <span class="etq"><app-icono nombre="shield-off" />Accesos denegados</span><span class="val">{{ r.denegados24h }}</span><small>intentos sin permiso</small>
        </a>
        <a class="tarjeta kpi enlace-tarjeta" [class.aviso]="r.fallosIngreso24h > 0" routerLink="/bitacora" [queryParams]="{ categoria: 'autenticacion', resultado: 'Fallo' }">
          <span class="etq"><app-icono nombre="lock" />Ingresos fallidos</span><span class="val">{{ r.fallosIngreso24h }}</span><small>contraseñas o códigos erróneos</small>
        </a>
        <a class="tarjeta kpi enlace-tarjeta ok" routerLink="/bitacora">
          <span class="etq"><app-icono nombre="hash" />Cadena sellada</span><span class="val">{{ r.ultimaSecuencia ?? 0 }}</span>
          <small>último sello {{ r.ultimoSello | fecha }}</small>
        </a>
      </section>
    }

    <section class="tarjeta">
      <div class="tarjeta-cab"><h2>Accesos rápidos</h2></div>
      <div class="accesos">
        @for (o of accesos(); track o.codigo) {
          <a class="acceso" [routerLink]="o.ruta" [attr.data-grupo]="o.grupo">
            <span class="ico-c"><app-icono [nombre]="o.icono" /></span>
            <span><b>{{ o.titulo }}</b><small class="tenue">{{ o.grupo }}</small></span>
            @if (o.enConstruccion) { <span class="pastilla oro" style="margin-left:auto">Pronto</span> }
          </a>
        }
      </div>
    </section>
  `,
})
export class Inicio {
  protected readonly sesion = inject(SesionService);
  protected readonly config = inject(ConfiguracionService);
  private readonly http = inject(HttpClient);

  protected readonly resumen = signal<ResumenBitacora | null>(null);
  protected readonly bandeja = signal<ResumenBandeja | null>(null);
  protected readonly asignadas = signal<Pagina<Distribucion> | null>(null);
  /** Dentro de dos días (AAAA-MM-DD): lo que vence antes se marca. */
  protected readonly pronto = (() => { const d = new Date(); d.setDate(d.getDate() + 2); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; })();
  protected readonly nombre = computed(() => this.sesion.usuario()?.nombreCompleto.split(' ')[0] ?? '');
  protected readonly accesos = computed(() => this.sesion.menu().filter((o) => o.codigo !== 'inicio'));
  protected readonly saludo = computed(() => {
    const h = new Date().getHours();
    return h < 12 ? 'Buenos días' : h < 19 ? 'Buenas tardes' : 'Buenas noches';
  });

  constructor() {
    if (this.sesion.tiene('documentos.ver'))
      firstValueFrom(this.http.get<ResumenBandeja>('/api/bandeja/resumen')).then((r) => this.bandeja.set(r)).catch(() => undefined);
    if (this.sesion.tiene('documentos.ver'))
      firstValueFrom(this.http.get<Pagina<Distribucion>>('/api/bandeja', { params: { estado: 'pendientes', asignadas: true, tamano: 5 } }))
        .then((r) => this.asignadas.set(r)).catch(() => undefined);
    if (this.sesion.tiene('bitacora.ver'))
      firstValueFrom(this.http.get<ResumenBitacora>('/api/bitacora/resumen')).then((r) => this.resumen.set(r)).catch(() => undefined);
  }
}
