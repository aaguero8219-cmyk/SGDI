import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, Injectable, OnDestroy, computed, effect, inject, signal, viewChild } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Icono } from './icono';

/** Un paso del recorrido: a qué pantalla ir, qué resaltar y qué contar. */
interface Paso {
  titulo: string;
  texto: string;
  /** Pantalla del paso; si la persona no la tiene en su menú (por permisos), el paso se salta. */
  ruta?: string;
  /** Elemento a resaltar (el primero que exista). Sin él, la tarjeta va centrada. */
  objetivo?: string;
  icono?: string;
}

const PASOS: Paso[] = [
  { titulo: 'Bienvenido a SGDI', icono: 'compass', texto: 'En pocos pasos verá cómo se registra, se organiza, se firma, se conserva y se entrega un documento. Puede salir del recorrido cuando quiera y volver a abrirlo con el botón de ayuda de la barra superior.' },
  { titulo: 'El menú', ruta: '/inicio', objetivo: '#menu', icono: 'menu', texto: 'Las opciones están agrupadas en Trabajo, Archivo, Seguridad y Administración. Cada persona ve solo lo que sus roles le permiten.' },
  { titulo: 'Su inicio', ruta: '/inicio', objetivo: '.contenido .pagina-cab, .contenido h1', icono: 'house', texto: 'Al entrar ve sus pendientes, los avisos de seguridad y accesos rápidos a lo que más usa.' },
  { titulo: 'Registrar un documento', ruta: '/captura', objetivo: '.contenido .zona-carga, .contenido form', icono: 'file-plus-2', texto: 'Se describe el documento (tipo, nivel de acceso, área productora, serie) y se adjunta el archivo. Se guarda cifrado, recibe un consecutivo y queda en la bitácora.' },
  { titulo: 'Mi bandeja', ruta: '/bandeja', objetivo: '.contenido .tarjeta', icono: 'inbox', texto: 'Lo que le distribuyen para trámite o copia: acuse de recibo, atención con respuesta y plazos visibles.' },
  { titulo: 'Expedientes', ruta: '/expedientes', objetivo: '.contenido .tabla, .contenido .tarjeta', icono: 'folder-open', texto: 'Agrupan los documentos de un mismo trámite con foliado automático. Al cerrarlo se genera el índice electrónico sellado.' },
  { titulo: 'Búsqueda', ruta: '/buscar', objetivo: '.contenido .filtros, .contenido .tarjeta', icono: 'search', texto: 'Busca por datos y dentro del contenido de los archivos, incluso de los PDF escaneados (OCR), respetando los permisos de cada persona.' },
  { titulo: 'Redactar y firmar', ruta: '/redactar', objetivo: '.contenido .tarjeta', icono: 'pen-line', texto: 'Borradores a partir de plantillas, revisión por otra persona, emisión en PDF/A y firma electrónica o digital certificada.' },
  { titulo: 'Solicitudes de información', ruta: '/solicitudes', objetivo: '.contenido .kpis, .contenido .rejilla, .contenido .tarjeta', icono: 'message-square-text', texto: 'Información pública, petición y datos personales con su plazo en días hábiles, prórroga, respuesta fundamentada y entrega de versiones públicas con datos tachados.' },
  { titulo: 'Cuadro de clasificación', ruta: '/clasificacion', objetivo: '.contenido .arbol, .contenido .tarjeta', icono: 'network', texto: 'Secciones, series y subseries con su tabla de plazos, disposición final, datos personales y declaratorias de valor científico-cultural.' },
  { titulo: 'Retención y disposición', ruta: '/retencion', objetivo: '.contenido .kpis, .contenido .rejilla', icono: 'hourglass', texto: 'Lo que ya venció en gestión o en el archivo central. Las actas de transferencia, conservación o eliminación las propone el archivo y las aprueba el comité.' },
  { titulo: 'Comité de selección', ruta: '/comite', objetivo: '.contenido .pestanas, .contenido .tarjeta', icono: 'users', texto: 'Sesiones con agenda, asistencia, quórum, votos razonados y acuerdos. La minuta se descarga en PDF/A.' },
  { titulo: 'Préstamos y archivo físico', ruta: '/prestamos', objetivo: '.contenido .tarjeta', icono: 'book-open', texto: 'Préstamo de expedientes digitales y de carpetas en papel, con su ubicación en depósito, estante y caja.' },
  { titulo: 'Reportes e informes', ruta: '/reportes', objetivo: '.contenido .tarjeta', icono: 'chart-column', texto: 'Indicadores del sistema y los informes para el ente rector: informe anual de desarrollo archivístico e inventario de datos personales.' },
  { titulo: 'Datos personales', ruta: '/privacidad', objetivo: '.contenido .pestanas, .contenido .tarjeta', icono: 'shield-check', texto: 'Ley 8968: aviso de privacidad, consentimientos, vulneraciones con su plazo de aviso a las personas afectadas y la entrega de los datos de una persona.' },
  { titulo: 'Buzones de captura', ruta: '/buzones', objetivo: '.contenido .tarjeta', icono: 'inbox', texto: 'Los correos de la institución entran solos: se registran con sus adjuntos, se archivan en el expediente cuyo número traen y se avisa lo urgente.' },
  { titulo: 'Bitácora', ruta: '/bitacora', objetivo: '.contenido .tarjeta', icono: 'scroll-text', texto: 'Cada acción queda registrada en una cadena de huellas que se puede verificar: nadie puede alterar el historial sin que se note.' },
  { titulo: '¡Listo!', icono: 'circle-check', texto: 'Ya conoce lo esencial de su rol. Vuelva a abrir el recorrido cuando quiera con el botón de ayuda de la barra superior; el manual tiene el detalle de cada pantalla.' },
];

const CLAVE_VISTO = 'sgdi.recorrido.visto';

/** Estado del recorrido guiado y detección de la instancia de demostración. */
@Injectable({ providedIn: 'root' })
export class RecorridoService {
  private readonly http = inject(HttpClient);
  readonly activo = signal(false);
  readonly indice = signal(0);
  readonly esDemo = signal(false);
  private consultado = false;

  async detectarDemo(): Promise<boolean> {
    if (!this.consultado) {
      this.consultado = true;
      try { this.esDemo.set(!!(await firstValueFrom(this.http.get<{ activo: boolean }>('/api/demo'))).activo); } catch { this.esDemo.set(false); }
    }
    return this.esDemo();
  }

  /** El recorrido se ofrece la primera vez que se entra desde este equipo; muestra solo las pantallas del rol de la persona. */
  async ofrecer(): Promise<void> {
    await this.detectarDemo();
    let visto = false;
    try { visto = localStorage.getItem(CLAVE_VISTO) === '1'; } catch { /* sin almacenamiento */ }
    if (!visto) this.iniciar();
  }

  iniciar(): void {
    this.indice.set(0);
    this.activo.set(true);
  }

  terminar(): void {
    this.activo.set(false);
    try { localStorage.setItem(CLAVE_VISTO, '1'); } catch { /* sin almacenamiento */ }
  }
}

/**
 * Recorrido guiado: navega a cada pantalla, resalta la zona de la que habla y explica para qué sirve. Se maneja con
 * teclado (flechas, Escape), atrapa el foco en su tarjeta y respeta la preferencia de movimiento reducido.
 */
@Component({
  selector: 'app-recorrido',
  imports: [Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(window:resize)': 'medir()', '(document:keydown)': 'tecla($event)' },
  styles: `
    .rec-velo { position: fixed; inset: 0; z-index: 2000; }
    .rec-velo.sin-objetivo { background: rgba(10, 18, 40, .55); backdrop-filter: blur(2px); }
    .rec-foco { position: fixed; z-index: 2001; border-radius: 14px; box-shadow: 0 0 0 9999px rgba(10, 18, 40, .55), 0 0 0 3px #a48bff; pointer-events: none;
      transition: top .3s ease, left .3s ease, width .3s ease, height .3s ease; }
    .rec-tarjeta { position: fixed; z-index: 2002; width: min(380px, calc(100vw - 24px)); box-sizing: border-box; padding: 1.15rem 1.2rem 1rem; border-radius: 18px;
      background: var(--blanco); color: var(--texto); border: 1px solid var(--borde-suave); box-shadow: 0 30px 80px -30px rgba(10, 18, 40, .6); display: grid; gap: .7rem;
      transition: top .3s ease, left .3s ease; }
    .rec-cab { display: flex; align-items: center; gap: 10px; }
    .rec-ico { display: grid; place-items: center; width: 36px; height: 36px; border-radius: 11px; background: var(--realce); color: var(--azul); flex: none; }
    h2 { font-size: 1.02rem; margin: 0; letter-spacing: -.01em; }
    .rec-cuenta { font-size: .7rem; font-weight: 700; letter-spacing: .08em; text-transform: uppercase; color: var(--texto-tenue); }
    p { margin: 0; font-size: .88rem; line-height: 1.55; color: var(--texto-suave); }
    .rec-progreso { height: 4px; border-radius: 99px; background: var(--sup-2); overflow: hidden; }
    .rec-progreso i { display: block; height: 100%; background: var(--boton); transition: width .3s ease; }
    .rec-pie { display: flex; gap: 8px; align-items: center; }
    .rec-pie .salir { margin-right: auto; }
    @media (max-width: 640px) { .rec-tarjeta { left: 12px !important; right: 12px; top: auto !important; bottom: calc(12px + env(safe-area-inset-bottom, 0px)); width: auto; } }
    @media (prefers-reduced-motion: reduce) { .rec-foco, .rec-tarjeta, .rec-progreso i { transition: none; } }
  `,
  template: `
    @if (servicio.activo() && paso(); as p) {
      <div class="rec-velo" [class.sin-objetivo]="!rect()" (click)="$event.stopPropagation()"></div>
      @if (rect(); as r) {
        <div class="rec-foco" [style.top.px]="r.top - 6" [style.left.px]="r.left - 6" [style.width.px]="r.width + 12" [style.height.px]="r.height + 12"></div>
      }
      <section #tarjeta class="rec-tarjeta" role="dialog" aria-modal="true" aria-labelledby="rec-titulo" aria-describedby="rec-texto"
               [style.top.px]="pos().top" [style.left.px]="pos().left">
        <div class="rec-cab"><span class="rec-ico"><app-icono [nombre]="p.icono ?? 'compass'" [tam]="18" /></span>
          <div><div class="rec-cuenta">Paso {{ numero() }} de {{ total() }}</div><h2 id="rec-titulo">{{ p.titulo }}</h2></div></div>
        <p id="rec-texto">{{ p.texto }}</p>
        <div class="rec-progreso" aria-hidden="true"><i [style.width.%]="(numero() / total()) * 100"></i></div>
        <div class="rec-pie">
          <button type="button" class="btn fantasma chico salir" (click)="salir()">{{ ultimo() ? 'Cerrar' : 'Salir' }}</button>
          @if (numero() > 1) { <button type="button" class="btn sec chico" (click)="mover(-1)"><app-icono nombre="chevron-left" [tam]="14" />Anterior</button> }
          @if (!ultimo()) { <button #siguiente type="button" class="btn chico" (click)="mover(1)">Siguiente<app-icono nombre="chevron-right" [tam]="14" /></button> }
          @else { <button #siguiente type="button" class="btn chico" (click)="salir()"><app-icono nombre="check" [tam]="14" />Terminar</button> }
        </div>
      </section>
    }
  `,
})
export class Recorrido implements OnDestroy {
  protected readonly servicio = inject(RecorridoService);
  private readonly router = inject(Router);
  private readonly tarjeta = viewChild<ElementRef<HTMLElement>>('tarjeta');
  private readonly siguiente = viewChild<ElementRef<HTMLButtonElement>>('siguiente');
  protected readonly rect = signal<DOMRect | null>(null);
  protected readonly pos = signal({ top: 0, left: 0 });
  private objetivo: Element | null = null;
  private previo: Element | null = null;
  private turno = 0;

  /** Pasos disponibles para esta persona (las pantallas que no tiene en su menú se omiten). */
  private readonly pasos = computed(() => {
    void this.servicio.activo();
    return PASOS.filter((p) => !p.ruta || p.ruta === '/inicio' || !!document.querySelector(`#menu a[href="${p.ruta}"]`));
  });
  protected readonly total = computed(() => this.pasos().length);
  protected readonly paso = computed(() => this.pasos()[this.servicio.indice()] ?? null);
  protected readonly numero = computed(() => this.servicio.indice() + 1);
  protected readonly ultimo = computed(() => this.servicio.indice() >= this.total() - 1);

  constructor() {
    effect(() => {
      const p = this.paso();
      if (!this.servicio.activo() || !p) return;
      if (!this.previo) this.previo = document.activeElement;
      void this.mostrar(p);
    });
  }

  ngOnDestroy(): void {
    this.turno++;
  }

  private async mostrar(p: Paso): Promise<void> {
    const turno = ++this.turno;
    if (p.ruta && this.router.url.split('?')[0] !== p.ruta) await this.router.navigateByUrl(p.ruta);
    this.objetivo = null;
    if (p.objetivo) {
      // La pantalla carga sus datos después de navegar: se espera a que aparezca el elemento (hasta 3 s).
      for (let i = 0; i < 30 && turno === this.turno; i++) {
        this.objetivo = p.objetivo.split(',').map((s) => document.querySelector(s.trim())).find((e) => !!e && (e as HTMLElement).offsetParent !== null) ?? null;
        if (this.objetivo) break;
        await new Promise((r) => setTimeout(r, 100));
      }
    }
    if (turno !== this.turno) return;
    if (this.objetivo) this.objetivo.scrollIntoView({ block: 'center', behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' });
    setTimeout(() => { this.medir(); this.siguiente()?.nativeElement.focus(); }, 320);
  }

  protected medir(): void {
    if (!this.servicio.activo()) return;
    const vw = innerWidth, vh = innerHeight;
    const r = this.objetivo?.getBoundingClientRect() ?? null;
    // Un objetivo enorme (más que la pantalla) se recorta a la parte visible.
    const visible = r ? new DOMRect(Math.max(8, r.left), Math.max(8, r.top), Math.min(r.width, vw - 16), Math.min(r.height, vh * .6)) : null;
    this.rect.set(visible);
    const alto = this.tarjeta()?.nativeElement.offsetHeight ?? 220;
    const ancho = Math.min(380, vw - 24);
    if (!visible) { this.pos.set({ top: Math.max(12, (vh - alto) / 2), left: (vw - ancho) / 2 }); return; }
    // Zona muy alta: la tarjeta va abajo a la derecha, sin taparla en su parte superior.
    if (visible.height > vh * .5) { this.pos.set({ top: vh - alto - 20, left: vw - ancho - 20 }); return; }
    let top = visible.bottom + 16;
    if (top + alto > vh - 12) top = visible.top - alto - 16;
    if (top < 12) top = Math.min(vh - alto - 12, Math.max(12, visible.top + 16));
    const left = Math.min(vw - ancho - 12, Math.max(12, visible.left));
    this.pos.set({ top, left });
  }

  protected mover(d: number): void {
    const i = Math.min(this.total() - 1, Math.max(0, this.servicio.indice() + d));
    this.servicio.indice.set(i);
  }

  protected salir(): void {
    this.turno++;
    this.servicio.terminar();
    this.rect.set(null);
    (this.previo as HTMLElement | null)?.focus?.();
    this.previo = null;
  }

  protected tecla(ev: KeyboardEvent): void {
    if (!this.servicio.activo()) return;
    if (ev.key === 'Escape') { ev.preventDefault(); ev.stopPropagation(); this.salir(); return; }
    if (ev.key === 'ArrowRight') { ev.preventDefault(); if (this.ultimo()) this.salir(); else this.mover(1); return; }
    if (ev.key === 'ArrowLeft') { ev.preventDefault(); this.mover(-1); return; }
    if (ev.key === 'Tab') {
      // Foco atrapado en la tarjeta del recorrido.
      const botones = Array.from(this.tarjeta()?.nativeElement.querySelectorAll<HTMLElement>('button') ?? []);
      if (!botones.length) return;
      const i = botones.indexOf(document.activeElement as HTMLElement);
      ev.preventDefault();
      botones[(i + (ev.shiftKey ? -1 : 1) + botones.length) % botones.length].focus();
    }
  }
}
