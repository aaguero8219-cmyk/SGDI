import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, Injectable, computed, effect, inject, signal, viewChild } from '@angular/core';
import { DatePipe } from '@angular/common';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ConfiguracionService } from '@core/configuracion.service';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { Icono } from '@shared/icono';

interface Elemento {
  clave: string; tipo: 'distribucion' | 'borrador' | 'tarea' | 'solicitud' | 'prestamo' | 'aviso'; id: string; titulo: string; detalle: string | null;
  enlace: string | null; fecha: string; vence: string | null; urgencia: 'vencido' | 'hoy' | 'pronto' | null; puedeRecibir: boolean; obligatorio: boolean;
}
interface Grupo { codigo: string; nombre: string; clase: 'accion' | 'conocimiento' | 'aviso' | 'seguridad'; color: string | null; total: number; vencidos: number; porVencer: number; elementos: Elemento[]; }
interface Resumen { avisos: number; pendientes: number; vencidos: number; ultimoIngreso: string | null; masReciente: string | null; grupos: Grupo[]; }

const ICONOS: Record<string, string> = {
  bandeja: 'inbox', copias: 'files', tareas: 'workflow', revisar: 'eye', firmar: 'signature', solicitudes: 'scroll-text', prestamos: 'archive',
};

/** Pide abrir el resumen desde otros lugares (la campana) sin acoplarlos al componente. */
@Injectable({ providedIn: 'root' })
export class ResumenIngresoService {
  readonly pedido = signal(0);
  abrir(): void { this.pedido.update((n) => n + 1); }
}

/**
 * Resumen al ingresar: al entrar, una ventana reúne los pendientes de la persona (lo que requiere su acción) y sus avisos
 * nuevos (para su conocimiento), por grupos y ordenados por urgencia. Desde ahí abre cada elemento, acusa recibo, pospone
 * hasta mañana o marca avisos como vistos (con constancia en la bitácora). Los pendientes solo salen al atenderse.
 */
@Component({
  selector: 'app-resumen-ingreso',
  imports: [Icono, DatePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <dialog #dlg class="ri" aria-labelledby="ri-tit" (close)="alCerrar()" (cancel)="alCancelar($event)">
      @if (datos(); as r) {
        <header class="ri-cab">
          <div>
            <h2 id="ri-tit">{{ saludo() }}</h2>
            <p>
              @if (r.grupos.length) {
                {{ r.pendientes }} {{ r.pendientes === 1 ? 'pendiente' : 'pendientes' }} y {{ r.avisos }} {{ r.avisos === 1 ? 'aviso nuevo' : 'avisos nuevos' }}
                @if (r.vencidos) { · <b class="ri-rojo">{{ r.vencidos }} {{ r.vencidos === 1 ? 'vencido' : 'vencidos' }}</b> }
                @if (r.ultimoIngreso) { <span class="tenue"> · último ingreso {{ r.ultimoIngreso | date: 'dd/MM/yyyy HH:mm' }}</span> }
              } @else { No tiene pendientes ni avisos nuevos. }
            </p>
          </div>
          <button class="cerrar" type="button" (click)="cerrar()" aria-label="Cerrar"><app-icono nombre="x" /></button>
        </header>

        @if (r.grupos.length === 0) {
          <div class="ri-vacio"><span class="ri-ico ok"><app-icono nombre="circle-check" [tam]="26" /></span><b>Está al día</b>
            <p class="tenue">Cuando le llegue un documento, una tarea o un aviso, lo verá aquí al ingresar.</p></div>
        } @else {
          <div class="ri-cuerpo" [class.con-detalle]="grupoSel()">
            <nav class="ri-grupos" aria-label="Grupos">
              @for (s of secciones(); track s.titulo) {
                <div class="ri-sec">{{ s.titulo }}</div>
                @for (g of s.grupos; track g.codigo) {
                  <button type="button" class="ri-g" [class.sel]="g.codigo === sel()" [attr.aria-current]="g.codigo === sel() ? 'true' : null" (click)="sel.set(g.codigo)">
                    <span class="ri-gico" [style.color]="g.color"><app-icono [nombre]="icono(g)" [tam]="16" /></span>
                    <span class="ri-gnom">{{ g.nombre }}</span>
                    <span class="ri-n" [class.rojo]="g.vencidos" [class.ambar]="!g.vencidos && g.porVencer">{{ g.total }}@if (g.vencidos) { · {{ g.vencidos }} venc. }</span>
                  </button>
                }
              }
            </nav>
            @if (grupoSel(); as g) {
              <section class="ri-items" [attr.aria-label]="g.nombre">
                <div class="ri-items-cab">
                  <button class="btn fantasma chico ri-volver" type="button" (click)="sel.set('')"><app-icono nombre="arrow-left" [tam]="14" />Grupos</button>
                  <h3>{{ g.nombre }}</h3>
                  @if (g.clase === 'aviso' || g.clase === 'seguridad') {
                    <button class="btn sec chico" type="button" [disabled]="ocupado()" (click)="vistosGrupo(g)"><app-icono nombre="check" [tam]="14" />{{ g.clase === 'seguridad' ? 'Confirmar todos' : 'Marcar todos como vistos' }}</button>
                  } @else if (recibibles(g) > 1) {
                    <button class="btn sec chico" type="button" [disabled]="ocupado()" (click)="recibirGrupo(g)"><app-icono nombre="check" [tam]="14" />Acusar recibo de {{ recibibles(g) }}</button>
                  }
                </div>
                @if (g.clase === 'seguridad') { <p class="ri-nota"><app-icono nombre="shield-alert" [tam]="14" />Revise estos avisos: si no reconoce la actividad, cambie su contraseña.</p> }
                @if (g.clase === 'accion') { <p class="ri-nota"><app-icono nombre="circle-help" [tam]="14" />Salen de aquí cuando los atiende. Si hoy no puede, posponga hasta mañana.</p> }
                <ul class="ri-lista">
                  @for (e of g.elementos; track e.clave) {
                    <li [class]="'ri-it ' + (e.urgencia ?? '')">
                      <div class="ri-it-txt">
                        <b>{{ e.titulo }}</b>
                        @if (e.detalle) { <small>{{ e.detalle }}</small> }
                        <small class="tenue">{{ e.fecha | date: 'dd/MM/yyyy HH:mm' }}@if (e.vence) { · vence {{ e.vence | date: 'dd/MM/yyyy' }} }</small>
                      </div>
                      @if (e.urgencia) { <span class="ri-chip" [class]="'ri-chip ' + e.urgencia">{{ textoUrgencia(e.urgencia) }}</span> }
                      <div class="ri-acc">
                        @if (e.enlace) { <button class="btn chico" type="button" (click)="abrir(e)"><app-icono nombre="arrow-right" [tam]="14" />Abrir</button> }
                        @if (e.puedeRecibir) { <button class="btn sec chico" type="button" [disabled]="ocupado()" (click)="recibir(g, e)"><app-icono nombre="check" [tam]="14" />Acusar recibo</button> }
                        @if (e.tipo === 'aviso') {
                          <button class="btn sec chico" type="button" [disabled]="ocupado()" (click)="visto(e)"><app-icono nombre="check" [tam]="14" />{{ e.obligatorio ? 'Confirmar' : 'Marcar visto' }}</button>
                        }
                        @if (!e.obligatorio) { <button class="btn fantasma chico" type="button" [disabled]="ocupado()" (click)="posponer(e)"><app-icono nombre="clock" [tam]="14" />Mañana</button> }
                      </div>
                    </li>
                  }
                </ul>
                @if (g.total > g.elementos.length) { <p class="tenue pequeno">Se muestran {{ g.elementos.length }} de {{ g.total }}.</p> }
              </section>
            }
          </div>
        }
        <footer class="ri-pie">
          <label class="ri-check"><input type="checkbox" [checked]="omitirHoy()" (change)="omitirHoy.set($any($event.target).checked)" /> No mostrar de nuevo hoy</label>
          <span class="fila-btn">
            <button class="btn fantasma" type="button" (click)="ir('/bandeja')">Ir a mi bandeja</button>
            <button class="btn" type="button" (click)="cerrar()">Continuar</button>
          </span>
        </footer>
      }
    </dialog>
  `,
})
export class ResumenIngreso {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly sesion = inject(SesionService);
  private readonly config = inject(ConfiguracionService);
  private readonly avisos = inject(NotificacionesService);
  private readonly servicio = inject(ResumenIngresoService);
  private readonly dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');

  protected readonly datos = signal<Resumen | null>(null);
  protected readonly sel = signal('');
  protected readonly ocupado = signal(false);
  protected readonly omitirHoy = signal(false);

  protected readonly grupoSel = computed(() => this.datos()?.grupos.find((g) => g.codigo === this.sel()) ?? null);
  protected readonly secciones = computed(() => {
    const g = this.datos()?.grupos ?? [];
    return [
      { titulo: 'Seguridad de su cuenta', grupos: g.filter((x) => x.clase === 'seguridad') },
      { titulo: 'Requieren su acción', grupos: g.filter((x) => x.clase === 'accion') },
      { titulo: 'Para su conocimiento', grupos: g.filter((x) => x.clase === 'conocimiento' || x.clase === 'aviso') },
    ].filter((s) => s.grupos.length);
  });
  protected readonly saludo = computed(() => {
    const h = new Date().getHours();
    const nombre = (this.sesion.usuario()?.nombreCompleto ?? '').split(' ')[0];
    return `${h < 12 ? 'Buenos días' : h < 19 ? 'Buenas tardes' : 'Buenas noches'}${nombre ? ', ' + nombre : ''}`;
  });

  private get uid(): string { return this.sesion.usuario()?.id ?? 'anonimo'; }
  private hoy(): string { return new Date().toLocaleDateString('en-CA'); }
  private leer(k: string): string | null { try { return localStorage.getItem(k); } catch { return null; } }
  private escribir(k: string, v: string | null): void { try { if (v === null) localStorage.removeItem(k); else localStorage.setItem(k, v); } catch { /* sin almacenamiento */ } }

  constructor() {
    // Automático: una vez por sesión del navegador, según el parámetro «Resumen al ingresar».
    effect(() => {
      const u = this.sesion.usuario();
      if (!u) return;
      const marca = 'sgdi.resumen.sesion.' + u.id;
      try { if (sessionStorage.getItem(marca)) return; sessionStorage.setItem(marca, '1'); } catch { /* sin almacenamiento */ }
      void this.revisarAutomatico();
    });
    // Manual: desde la campana.
    let primero = true;
    effect(() => { this.servicio.pedido(); if (primero) { primero = false; return; } void this.cargar(true); });
  }

  private async revisarAutomatico(): Promise<void> {
    const modo = this.config.parametro('interfaz.resumen_ingreso') ?? 'novedades';
    if (modo === 'nunca' || this.leer('sgdi.resumen.omitir.' + this.uid) === this.hoy()) return;
    const r = await this.obtener();
    if (!r || r.grupos.length === 0) return;
    const visto = this.leer('sgdi.resumen.visto.' + this.uid);
    const hayNuevo = !visto || (r.masReciente !== null && r.masReciente > visto);
    const seguridad = r.grupos.some((g) => g.clase === 'seguridad');
    if (modo === 'siempre' || hayNuevo || r.vencidos > 0 || seguridad) this.mostrar(r);
  }

  private async obtener(): Promise<Resumen | null> {
    try { return await firstValueFrom(this.http.get<Resumen>('/api/resumen-ingreso')); } catch { return null; }
  }

  protected async cargar(forzar = false): Promise<void> {
    const r = await this.obtener();
    if (r) this.mostrar(r, forzar);
  }

  private mostrar(r: Resumen, _forzar = false): void {
    this.datos.set(r);
    this.omitirHoy.set(this.leer('sgdi.resumen.omitir.' + this.uid) === this.hoy());
    // En pantallas anchas se abre el primer grupo; en el teléfono se empieza por la lista de grupos.
    this.sel.set(window.matchMedia('(min-width: 760px)').matches ? (r.grupos.find((g) => g.clase === 'seguridad') ?? this.primero(r))?.codigo ?? '' : '');
    const d = this.dlg().nativeElement;
    if (!d.open) d.showModal();
  }

  private primero(r: Resumen): Grupo | undefined {
    const orden = ['seguridad', 'accion', 'conocimiento', 'aviso'];
    return [...r.grupos].sort((a, b) => orden.indexOf(a.clase) - orden.indexOf(b.clase))[0];
  }

  protected cerrar(): void { this.alCerrar(); this.dlg().nativeElement.close(); }

  /** Esc: si quedan avisos de seguridad sin confirmar, no se cierra a la primera (se pide confirmarlos). */
  protected alCancelar(ev: Event): void {
    if (this.datos()?.grupos.some((g) => g.clase === 'seguridad') && this.sel() !== 'aviso-seguridad') {
      ev.preventDefault();
      this.sel.set('aviso-seguridad');
      return;
    }
    this.alCerrar();
  }

  protected alCerrar(): void {
    const r = this.datos();
    if (r?.masReciente) this.escribir('sgdi.resumen.visto.' + this.uid, r.masReciente);
    this.escribir('sgdi.resumen.omitir.' + this.uid, this.omitirHoy() ? this.hoy() : null);
  }

  protected ir(url: string): void { this.cerrar(); void this.router.navigateByUrl(url); }

  protected icono(g: Grupo): string {
    if (g.clase === 'seguridad') return 'shield-alert';
    if (g.clase === 'aviso') return 'bell';
    return ICONOS[g.codigo] ?? 'file-text';
  }

  protected textoUrgencia(u: string): string { return u === 'vencido' ? 'Vencido' : u === 'hoy' ? 'Vence hoy' : 'Pronto'; }

  protected recibibles(g: Grupo): number { return g.elementos.filter((e) => e.puedeRecibir).length; }

  /** Quita un elemento (y el grupo si queda vacío) sin volver a pedir todo. */
  private quitar(clave: string): void {
    this.datos.update((r) => {
      if (!r) return r;
      const grupos = r.grupos.map((g) => {
        const e = g.elementos.find((x) => x.clave === clave);
        if (!e) return g;
        return { ...g, elementos: g.elementos.filter((x) => x.clave !== clave), total: g.total - 1,
          vencidos: g.vencidos - (e.urgencia === 'vencido' ? 1 : 0), porVencer: g.porVencer - (e.urgencia === 'hoy' || e.urgencia === 'pronto' ? 1 : 0) };
      }).filter((g) => g.total > 0);
      const quitado = r.grupos.flatMap((g) => g.elementos).find((x) => x.clave === clave);
      const esAviso = quitado?.tipo === 'aviso';
      return { ...r, grupos, avisos: r.avisos - (esAviso ? 1 : 0), pendientes: r.pendientes - (esAviso ? 0 : 1), vencidos: r.vencidos - (quitado?.urgencia === 'vencido' ? 1 : 0) };
    });
    if (!this.grupoSel()) this.sel.set(window.matchMedia('(min-width: 760px)').matches ? this.primero(this.datos()!)?.codigo ?? '' : '');
  }

  private marcarRecibido(clave: string): void {
    this.datos.update((r) => r && ({ ...r, grupos: r.grupos.map((g) => ({ ...g, elementos: g.elementos.map((e) =>
      e.clave === clave ? { ...e, puedeRecibir: false, detalle: (e.detalle ?? '').replace('sin acuse de recibo', 'recibido, por atender') } : e) })) }));
  }

  protected async abrir(e: Elemento): Promise<void> {
    if (e.tipo === 'aviso') await this.visto(e, true);
    this.ir(e.enlace!);
  }

  protected async recibir(g: Grupo, e: Elemento): Promise<void> {
    this.ocupado.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/bandeja/${e.id}/recibir`, {}));
      // Una copia es solo para conocimiento: con el acuse queda atendida. Un trámite sigue pendiente hasta atenderse.
      if (g.clase === 'conocimiento') this.quitar(e.clave); else this.marcarRecibido(e.clave);
      this.avisos.ok('Acuse de recibo registrado.');
    } catch (err) { this.avisos.error(mensajeError(err)); } finally { this.ocupado.set(false); }
  }

  protected async recibirGrupo(g: Grupo): Promise<void> {
    for (const e of g.elementos.filter((x) => x.puedeRecibir)) await this.recibir(g, e);
  }

  protected async visto(e: Elemento, silencioso = false): Promise<void> {
    this.ocupado.set(true);
    try {
      await firstValueFrom(this.http.post('/api/resumen-ingreso/vistos', { ids: [e.id] }));
      this.quitar(e.clave);
    } catch (err) { if (!silencioso) this.avisos.error(mensajeError(err)); } finally { this.ocupado.set(false); }
  }

  protected async vistosGrupo(g: Grupo): Promise<void> {
    this.ocupado.set(true);
    try {
      const ids = g.elementos.map((e) => e.id);
      await firstValueFrom(this.http.post('/api/resumen-ingreso/vistos', { ids }));
      for (const e of g.elementos) this.quitar(e.clave);
      this.avisos.ok(g.clase === 'seguridad' ? 'Avisos de seguridad confirmados.' : 'Avisos marcados como vistos.');
    } catch (err) { this.avisos.error(mensajeError(err)); } finally { this.ocupado.set(false); }
  }

  protected async posponer(e: Elemento): Promise<void> {
    this.ocupado.set(true);
    try {
      await firstValueFrom(this.http.post('/api/resumen-ingreso/posponer', { clave: e.clave }));
      this.quitar(e.clave);
      this.avisos.info('Se lo recordamos mañana.');
    } catch (err) { this.avisos.error(mensajeError(err)); } finally { this.ocupado.set(false); }
  }
}
