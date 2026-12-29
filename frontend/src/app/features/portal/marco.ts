import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, ViewEncapsulation, computed, inject, input, signal, viewChild } from '@angular/core';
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
    <a class="saltar" href="#contenido-portal">Saltar al contenido</a>
    <div class="pt-util">
      <div class="pt-ancho pt-util-in">
        <span class="pt-oficial"><app-icono nombre="shield-check" [tam]="15" />Sitio oficial de {{ config.empresa() }}</span>
        <div class="pt-util-acc" role="group" aria-label="Opciones de accesibilidad">
          <div class="pt-texto" role="group" aria-label="Tamaño del texto">
            <app-icono nombre="a-large-small" [tam]="17" class="pt-texto-ico" />
            <button type="button" (click)="escalar(nivel() - 1)" [disabled]="nivel() === 0" aria-label="Reducir el tamaño del texto">A−</button>
            <button type="button" (click)="escalar(0)" [attr.aria-pressed]="nivel() === 0" aria-label="Tamaño de texto normal">A</button>
            <button type="button" (click)="escalar(nivel() + 1)" [disabled]="nivel() === escalas.length - 1" aria-label="Aumentar el tamaño del texto">A+</button>
          </div>
          <button class="pt-util-btn" type="button" [attr.aria-pressed]="contraste()" (click)="alternarContraste()">
            <app-icono nombre="contrast" [tam]="16" /><span>Alto contraste</span></button>
          <button class="pt-util-btn" type="button" [attr.aria-pressed]="oscuro()" (click)="alternarTema()">
            <app-icono [nombre]="oscuro() ? 'sun' : 'moon'" [tam]="16" /><span>{{ oscuro() ? 'Modo claro' : 'Modo oscuro' }}</span></button>
          <a class="pt-util-btn" routerLink="/portal/accesibilidad"><app-icono nombre="accessibility" [tam]="16" /><span>Accesibilidad</span></a>
        </div>
      </div>
    </div>
    <header class="pt-barra" [class.abierta]="menu()" [class.con-sesion]="!!ciudadano.sesion()" (keydown.escape)="cerrarMenu(true)">
      <div class="pt-ancho pt-barra-in">
        <a class="pt-marca" routerLink="/portal" (click)="menu.set(false)" [attr.aria-label]="config.empresa() + ', portal de consulta: inicio'">
          @if (config.logo(); as logo) { <img [src]="logo" alt="" /> }
          @else { <span class="pt-monograma" aria-hidden="true"><app-icono nombre="landmark" [tam]="22" /></span> }
          <span><b>{{ config.empresa() }}</b><small>Portal de consulta</small></span>
        </a>
        <button #btnMenu class="pt-hamburguesa" type="button" [attr.aria-expanded]="menu()" aria-controls="pt-nav" (click)="menu.update((v) => !v)">
          <app-icono [nombre]="menu() ? 'x' : 'menu'" [tam]="22" /><span>{{ menu() ? 'Cerrar' : 'Menú' }}</span>
        </button>
        <nav id="pt-nav" class="pt-nav" aria-label="Principal">
          <a routerLink="/portal" routerLinkActive="activo" ariaCurrentWhenActive="page" [routerLinkActiveOptions]="{ exact: true }" (click)="menu.set(false)">
            <app-icono nombre="house" [tam]="18" />Inicio</a>
          @if (hayAcuerdos()) { <a routerLink="/portal/acuerdos" routerLinkActive="activo" ariaCurrentWhenActive="page" (click)="menu.set(false)"><app-icono nombre="gavel" [tam]="18" />Acuerdos</a> }
          <a routerLink="/consulta" routerLinkActive="activo" ariaCurrentWhenActive="page" (click)="menu.set(false)"><app-icono nombre="archive" [tam]="18" />Archivo histórico</a>
          <a routerLink="/verificar" routerLinkActive="activo" ariaCurrentWhenActive="page" (click)="menu.set(false)"><app-icono nombre="badge-check" [tam]="18" />Verificar documento</a>
          @if (ciudadano.sesion(); as s) {
            <a routerLink="/portal/solicitudes" routerLinkActive="activo" ariaCurrentWhenActive="page" [routerLinkActiveOptions]="{ exact: true }" (click)="menu.set(false)"><app-icono nombre="inbox" [tam]="18" />Mis solicitudes</a>
            <a routerLink="/portal/expedientes" routerLinkActive="activo" ariaCurrentWhenActive="page" (click)="menu.set(false)"><app-icono nombre="folder-open" [tam]="18" />Expedientes</a>
            <a routerLink="/portal/notificaciones" routerLinkActive="activo" ariaCurrentWhenActive="page" (click)="menu.set(false)"><app-icono nombre="bell" [tam]="18" />Notificaciones</a>
          }
          <span class="pt-nav-sep" aria-hidden="true"></span>
          @if (ciudadano.sesion(); as s) {
            <span class="pt-cuenta">
              <span class="pt-avatar" aria-hidden="true">{{ iniciales(s.nombre) }}</span>
              <span class="pt-cuenta-nombre">{{ s.nombre }}</span>
              <button class="pt-salir" type="button" (click)="salir()" title="Cerrar sesión" aria-label="Cerrar sesión"><app-icono nombre="log-out" [tam]="18" /></button>
            </span>
          } @else {
            <a class="pt-ingresar" routerLink="/portal/ingresar" routerLinkActive="activo" ariaCurrentWhenActive="page" (click)="menu.set(false)"><app-icono nombre="circle-user" [tam]="18" />Ingresar</a>
          }
          <a class="pt-cta" routerLink="/portal/solicitudes/nueva" (click)="menu.set(false)"><app-icono nombre="send" [tam]="18" />Solicitar información</a>
        </nav>
      </div>
    </header>
    @if (menu()) { <div class="pt-velo" [class.con-sesion]="!!ciudadano.sesion()" aria-hidden="true" (click)="cerrarMenu()"></div> }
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
    // El sitio público usa una tipografía base más grande y sus propias preferencias de accesibilidad; al salir se devuelven las de la aplicación.
    const raiz = document.documentElement;
    const escalaAntes = raiz.style.getPropertyValue('--escala');
    const contrasteAntes = raiz.classList.contains('alto-contraste');
    raiz.classList.add('pt-sitio');
    const nivel = Number(leer('sgdi.portal.texto') ?? 0);
    if (nivel > 0) this.escalar(nivel); else raiz.style.setProperty('--escala', '1');
    if (leer('sgdi.portal.contraste') === '1') this.alternarContraste();
    inject(DestroyRef).onDestroy(() => {
      raiz.classList.remove('pt-sitio', 'pt-contraste');
      raiz.classList.toggle('alto-contraste', contrasteAntes);
      if (escalaAntes) raiz.style.setProperty('--escala', escalaAntes); else raiz.style.removeProperty('--escala');
    });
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

  // ── Accesibilidad: tamaño del texto, alto contraste y tema, guardados en este navegador ──
  protected readonly escalas = [1, 1.125, 1.25, 1.4];
  protected readonly nivel = signal(0);
  protected readonly contraste = signal(false);
  protected readonly oscuro = computed(() => {
    const t = this.config.tema();
    return t === 'oscuro' || (t === 'sistema' && matchMedia('(prefers-color-scheme: dark)').matches);
  });
  private readonly btnMenu = viewChild<ElementRef<HTMLButtonElement>>('btnMenu');

  protected escalar(n: number): void {
    const nivel = Math.max(0, Math.min(this.escalas.length - 1, n));
    this.nivel.set(nivel);
    document.documentElement.style.setProperty('--escala', String(this.escalas[nivel]));
    guardar('sgdi.portal.texto', String(nivel));
  }

  protected alternarContraste(): void {
    this.contraste.update((v) => !v);
    document.documentElement.classList.toggle('alto-contraste', this.contraste());
    document.documentElement.classList.toggle('pt-contraste', this.contraste());
    guardar('sgdi.portal.contraste', this.contraste() ? '1' : '0');
  }

  protected alternarTema(): void {
    this.config.aplicarTema(this.oscuro() ? 'claro' : 'oscuro');
  }

  protected cerrarMenu(foco = false): void {
    if (!this.menu()) return;
    this.menu.set(false);
    if (foco) this.btnMenu()?.nativeElement.focus();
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

function leer(clave: string): string | null {
  try { return localStorage.getItem(clave); } catch { return null; }
}

function guardar(clave: string, valor: string): void {
  try { localStorage.setItem(clave, valor); } catch { /* sin almacenamiento */ }
}
