import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, ViewEncapsulation, computed, inject, input, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import { CiudadanoService } from '@core/ciudadano';
import { ConfiguracionService } from '@core/configuracion.service';
import { InstalacionService, manifiestoPara } from '@core/instalacion';
import { bajaPushCiudadano } from '@core/portal-app';
import { AyudaChat } from './ayuda-chat';
import { Icono } from '@shared/icono';

/**
 * Marco del sitio público (portal ciudadano y archivo histórico): barra superior translúcida con la marca, la
 * navegación y la cuenta de la persona; pie institucional. Toma los colores parametrizados del sistema.
 */
@Component({
  selector: 'app-portal-marco',
  imports: [RouterLink, RouterLinkActive, Icono, AyudaChat],
  changeDetection: ChangeDetectionStrategy.OnPush,
  // Estilos del sitio público: src/estilos/portal.css (prefijo pt-).
  encapsulation: ViewEncapsulation.None,
  template: `
    <a class="saltar" href="#contenido-portal">Ir al contenido</a>
    <a class="salto" href="#contenido-portal">Saltar al contenido</a>
    <header class="pt-barra" [class.abierta]="menu()">
      <div class="pt-ancho pt-barra-in">
        <a class="pt-marca" routerLink="/portal" (click)="menu.set(false)">
          @if (config.logo(); as logo) { <img [src]="logo" alt="" /> }
          @else { <span class="pt-monograma" aria-hidden="true"><app-icono nombre="landmark" [tam]="18" /></span> }
          <span><b>{{ config.empresa() }}</b><small>Portal de consulta</small></span>
        </a>
        <button class="pt-hamburguesa" type="button" [attr.aria-expanded]="menu()" aria-controls="pt-nav" aria-label="Menú" (click)="menu.update((v) => !v)">
          <app-icono [nombre]="menu() ? 'x' : 'menu'" [tam]="20" />
        </button>
        <nav id="pt-nav" class="pt-nav" aria-label="Portal">
          <a routerLink="/portal" routerLinkActive="activo" [routerLinkActiveOptions]="{ exact: true }" (click)="menu.set(false)">Inicio</a>
          @if (hayAcuerdos()) { <a routerLink="/portal/acuerdos" routerLinkActive="activo" (click)="menu.set(false)">Acuerdos</a> }
          <a routerLink="/consulta" routerLinkActive="activo" (click)="menu.set(false)">Archivo histórico</a>
          <a routerLink="/verificar" routerLinkActive="activo" (click)="menu.set(false)">Verificar documento</a>
          @if (ciudadano.sesion(); as s) {
            <a routerLink="/portal/solicitudes" routerLinkActive="activo" (click)="menu.set(false)">Mis solicitudes</a>
            <a routerLink="/portal/expedientes" routerLinkActive="activo" (click)="menu.set(false)">Expedientes</a>
            <a routerLink="/portal/notificaciones" routerLinkActive="activo" (click)="menu.set(false)">Notificaciones</a>
            <span class="pt-cuenta">
              <span class="pt-avatar" aria-hidden="true">{{ iniciales(s.nombre) }}</span>
              <span class="pt-cuenta-nombre">{{ s.nombre }}</span>
              <button class="pt-salir" type="button" (click)="salir()" title="Cerrar sesión" aria-label="Cerrar sesión"><app-icono nombre="log-out" [tam]="16" /></button>
            </span>
          } @else {
            <a routerLink="/portal/ingresar" routerLinkActive="activo" (click)="menu.set(false)">Ingresar</a>
          }
          <a class="pt-cta" routerLink="/portal/solicitudes/nueva" (click)="menu.set(false)"><app-icono nombre="send" [tam]="16" />Solicitar información</a>
        </nav>
      </div>
    </header>
    @if (ofrecerInstalar()) {
      <aside class="pt-instalar" aria-label="Instalar el portal en el celular">
        <app-icono nombre="smartphone" [tam]="20" />
        @if (instalacion.disponible()) {
          <p><b>Instale el portal como app</b> y ábralo desde la pantalla de inicio de su celular.</p>
          <button class="pt-instalar-btn" type="button" (click)="instalar()"><app-icono nombre="download" [tam]="16" />Instalar</button>
        } @else {
          <p><b>Agréguelo a su pantalla de inicio:</b> toque <app-icono nombre="share-2" [tam]="14" /> <b>Compartir</b> en Safari y luego <b>«Agregar a inicio»</b>.</p>
        }
        <button class="pt-instalar-cerrar" type="button" aria-label="No mostrar de nuevo" (click)="instalacion.ocultar()"><app-icono nombre="x" [tam]="16" /></button>
      </aside>
    }
    <main id="contenido-portal" class="pt-main" [class.ancho-completo]="completo()" tabindex="-1"><ng-content /></main>
    <footer class="pt-pie">
      <div class="pt-ancho pt-pie-in">
        <div class="pt-pie-marca">
          <span class="pt-pie-logo"><app-icono nombre="landmark" [tam]="18" /><b>{{ config.empresa() }}</b></span>
          <p>Portal de consulta y acceso a la información pública. Las solicitudes se atienden dentro de los plazos de ley, en días hábiles.</p>
        </div>
        <nav aria-label="Servicios">
          <span class="pt-pie-tit">Servicios</span>
          <a routerLink="/portal/solicitudes/nueva">Solicitar información</a>
          <a [routerLink]="ciudadano.activa() ? '/portal/solicitudes' : '/portal/ingresar'">Mis solicitudes</a>
          @if (hayAcuerdos()) { <a routerLink="/portal/acuerdos">Acuerdos de los órganos colegiados</a> }
          <a routerLink="/consulta">Archivo histórico</a>
          <a routerLink="/portal/datos-abiertos">Datos abiertos</a>
          <a routerLink="/portal/privacidad">Aviso de privacidad</a>
          <a routerLink="/portal/accesibilidad">Accesibilidad</a>
          <a routerLink="/verificar">Verificar un documento firmado</a>
          @if (config.citas()) { <a routerLink="/portal/cita">Cita para la ventanilla</a> }
          @if (!instalacion.instalada() && (instalacion.disponible() || instalacion.ios())) {
            <button class="pt-pie-enlace" type="button" (click)="instalacion.disponible() ? instalar() : verInstrucciones()">Instalar en el celular</button>
          }
        </nav>
        <nav aria-label="Su cuenta">
          <span class="pt-pie-tit">Su cuenta</span>
          @if (ciudadano.sesion()) { <a routerLink="/portal/solicitudes">Ver mis trámites</a> }
          @else { <a routerLink="/portal/ingresar">Ingresar</a><a routerLink="/portal/registro">Crear una cuenta</a> }
          <a routerLink="/portal/recuperar">Olvidé mi contraseña</a>
        </nav>
        <small>© {{ anio }} {{ config.empresa() }} · {{ config.nombreSistema() }}</small>
      </div>
    </footer>
    <nav class="pt-pestanas" aria-label="Accesos rápidos">
      <a routerLink="/portal" routerLinkActive="activo" [routerLinkActiveOptions]="{ exact: true }" (click)="menu.set(false)"><app-icono nombre="house" [tam]="20" /><span>Inicio</span></a>
      <a routerLink="/portal/solicitudes/nueva" routerLinkActive="activo" (click)="menu.set(false)"><app-icono nombre="send" [tam]="20" /><span>Solicitar</span></a>
      <a [routerLink]="ciudadano.activa() ? '/portal/solicitudes' : '/portal/ingresar'" routerLinkActive="activo" [routerLinkActiveOptions]="{ exact: true }" (click)="menu.set(false)">
        <app-icono [nombre]="ciudadano.activa() ? 'inbox' : 'circle-user'" [tam]="20" /><span>{{ ciudadano.activa() ? 'Mis trámites' : 'Ingresar' }}</span></a>
      <a routerLink="/portal/consulta" routerLinkActive="activo" (click)="menu.set(false)"><app-icono nombre="search" [tam]="20" /><span>Consultar</span></a>
      <button type="button" [attr.aria-expanded]="menu()" aria-controls="pt-nav" (click)="abrirMenu()"><app-icono nombre="menu" [tam]="20" /><span>Más</span></button>
    </nav>
    <app-ayuda-chat />
  `,
})
export class PortalMarco {
  protected readonly config = inject(ConfiguracionService);
  protected readonly ciudadano = inject(CiudadanoService);
  private readonly router = inject(Router);
  /** true: el contenido ocupa todo el ancho (la portada con su franja). */
  readonly completo = input(false);
  protected readonly menu = signal(false);
  /** Hay al menos un órgano colegiado que publica sus acuerdos en el portal. */
  protected readonly hayAcuerdos = signal(false);
  private readonly http = inject(HttpClient);
  protected readonly anio = new Date().getFullYear();

  protected readonly instalacion = inject(InstalacionService);
  /** Ofrece instalar en el celular, salvo que ya esté instalado o la persona lo haya descartado. */
  protected readonly ofrecerInstalar = computed(() => !this.instalacion.instalada() && !this.instalacion.oculto()
    && (this.instalacion.disponible() || this.instalacion.ios()));

  constructor() {
    manifiestoPara(location.pathname);
    // Al salir del portal (hacia la aplicación del personal) vuelve el manifiesto de esa aplicación.
    inject(DestroyRef).onDestroy(() => queueMicrotask(() => manifiestoPara(location.pathname)));
    this.ciudadano.refrescar();
    this.http.get<unknown[]>('/api/publico/acuerdos/organos').subscribe({ next: (l) => this.hayAcuerdos.set(l.length > 0), error: () => this.hayAcuerdos.set(false) });
  }

  protected async instalar(): Promise<void> {
    await this.instalacion.instalar();
  }

  /** En iPhone no hay aviso nativo: se vuelve a mostrar la franja con las instrucciones. */
  protected verInstrucciones(): void {
    this.instalacion.oculto.set(false);
    scrollTo({ top: 0, behavior: 'smooth' });
  }

  protected abrirMenu(): void {
    this.menu.update((v) => !v);
    if (this.menu()) scrollTo({ top: 0, behavior: 'smooth' });
  }

  protected iniciales(n: string): string {
    return n.split(/\s+/).filter(Boolean).slice(0, 2).map((p) => p[0]!.toUpperCase()).join('');
  }

  protected async salir(): Promise<void> {
    // Antes de borrar el token: este celular deja de recibir los avisos de esa cuenta.
    await bajaPushCiudadano(this.http);
    this.ciudadano.salir();
    this.menu.set(false);
    void this.router.navigateByUrl('/portal');
  }
}
