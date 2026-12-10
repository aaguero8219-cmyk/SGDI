import { RouterLink } from '@angular/router';
import { Pestanas } from '@shared/pestanas';
import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { ConfiguracionService } from '@core/configuracion.service';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { EtiquetasService } from '@core/etiquetas.service';
import { CatalogosService } from '@core/documentos';
import { CatalogoResumen, ElementoCatalogo, OpcionMenuAdmin, Parametro, Permiso, Unidad } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { FechaPipe } from '@shared/comunes';
import { Icono, NOMBRES_ICONOS } from '@shared/icono';
import { Selector } from '@shared/selector';
import { opcionDe } from '@core/fuentes';
import { NumeracionDocumental } from './numeracion';

type Pestana = 'parametros' | 'catalogos' | 'numeracion' | 'menu' | 'unidades' | 'entes';

/** Institución, empresa o persona externa que envía o recibe correspondencia. */
interface EnteExterno {
  id: string; nombre: string; siglas: string | null; identificacion: string | null; contacto: string | null; cargo: string | null;
  correo: string | null; telefono: string | null; direccion: string | null; activo: boolean; texto: string; modificadoEn: string | null;
}

const sinTildes = (t: string | null | undefined) => (t ?? '').normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().trim();

const NOMBRES_CATALOGO: Record<string, string> = {
  nivel_acceso: 'Niveles de acceso', tipo_documental: 'Tipos documentales', soporte: 'Soportes', canal_recepcion: 'Canales de recepción',
};

interface ErrorCorreo { id: string; tipo: string; titulo: string; para: string; error: string | null; intentos: number; creadoEn: string; }
interface EstadoCorreo { habilitado: boolean; servidorConfigurado: boolean; pendientes: number; enviados24h: number; errores24h: number; proveedor: string; ultimosErrores: ErrorCorreo[] | null; }

@Component({
  selector: 'app-parametros',
  imports: [RouterLink, Pestanas, FormsModule, Icono, FechaPipe, Selector, NumeracionDocumental],
  templateUrl: './parametros.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Parametros {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly config = inject(ConfiguracionService);
  private readonly etiquetas = inject(EtiquetasService);
  private readonly listas = inject(CatalogosService);
  protected readonly sesion = inject(SesionService);
  protected readonly iconos = NOMBRES_ICONOS;
  protected readonly nombreCatalogo = (c: string) => this.catalogos().find((x) => x.catalogo === c)?.titulo || NOMBRES_CATALOGO[c] || c.replace(/_/g, ' ');
  /** Catálogo del sistema: sus códigos gobiernan reglas; se cambian nombres, orden y estado, no se agregan ni se eliminan valores. */
  protected readonly esSistema = (c: string) => !!this.catalogos().find((x) => x.catalogo === c)?.sistema;

  protected readonly pestanas = computed(() => [
    { id: 'parametros' as Pestana, titulo: 'Parámetros', visible: this.sesion.tiene('parametros.ver') },
    { id: 'catalogos' as Pestana, titulo: 'Catálogos', visible: true },
    { id: 'numeracion' as Pestana, titulo: 'Numeración', visible: this.sesion.tiene('catalogos.gestionar') || this.sesion.tiene('parametros.ver') },
    { id: 'menu' as Pestana, titulo: 'Menú', visible: this.sesion.tiene('menu.gestionar') },
    { id: 'unidades' as Pestana, titulo: 'Unidades', visible: true },
    { id: 'entes' as Pestana, titulo: 'Entes externos', visible: true },
  ].filter((p) => p.visible));
  protected readonly pestana = signal<Pestana>('parametros');

  // ── Parámetros
  protected readonly parametros = signal<Parametro[]>([]);
  protected readonly borradores = signal<Record<string, string>>({});
  protected readonly erroresParam = signal<Record<string, string>>({});
  protected readonly grupos = computed(() => {
    const m = new Map<string, Parametro[]>();
    for (const p of this.parametros()) m.set(p.grupo, [...(m.get(p.grupo) ?? []), p]);
    return [...m.entries()].map(([grupo, lista]) => ({ grupo, lista }));
  });
  protected readonly puedeParam = computed(() => this.sesion.tiene('parametros.gestionar'));

  // ── Catálogos
  protected readonly catalogos = signal<CatalogoResumen[]>([]);
  protected readonly catalogo = signal('');
  protected readonly elementos = signal<ElementoCatalogo[]>([]);
  protected readonly puedeCatalogos = computed(() => this.sesion.tiene('catalogos.gestionar'));
  protected readonly elemento = signal<(Partial<ElementoCatalogo> & { nuevoCatalogo?: string }) | null>(null);
  protected readonly erroresEl = signal<Record<string, string>>({});
  private readonly dlgElemento = viewChild<ElementRef<HTMLDialogElement>>('dlgElemento');

  // ── Menú
  protected readonly menu = signal<OpcionMenuAdmin[]>([]);
  protected readonly permisos = signal<Permiso[]>([]);
  protected readonly tienePermiso = (c: string) => this.permisos().some((p) => p.codigo === c);

  // ── Unidades
  protected readonly unidades = signal<Unidad[]>([]);
  protected readonly optPadres = computed(() => this.unidades().filter((x) => x.id !== this.unidad()?.id).map(opcionDe.unidad));
  protected readonly unidad = signal<Partial<Unidad> | null>(null);
  protected readonly erroresUni = signal<Record<string, string>>({});
  protected readonly puedeUnidades = computed(() => this.sesion.tiene('unidades.gestionar'));
  private readonly dlgUnidad = viewChild<ElementRef<HTMLDialogElement>>('dlgUnidad');

  // ── Entes externos
  protected readonly entes = signal<EnteExterno[]>([]);
  protected readonly textoEntes = signal('');
  protected readonly verInactivos = signal(false);
  protected readonly entesVisibles = computed(() => {
    const t = sinTildes(this.textoEntes());
    return this.entes().filter((e) => (this.verInactivos() || e.activo)
      && (!t || sinTildes([e.nombre, e.siglas, e.contacto, e.cargo, e.correo, e.identificacion].join(' ')).includes(t)));
  });
  protected readonly ente = signal<Partial<EnteExterno> | null>(null);
  protected readonly erroresEnte = signal<Record<string, string>>({});
  protected readonly puedeEntes = computed(() => this.sesion.tiene('catalogos.gestionar'));
  private readonly dlgEnte = viewChild<ElementRef<HTMLDialogElement>>('dlgEnte');

  constructor() {
    const primera = this.pestanas()[0]?.id ?? 'catalogos';
    void this.ir(primera);
    if (this.puedeParam()) void this.cargarEstadoCorreo();
  }

  async ir(p: Pestana): Promise<void> {
    this.pestana.set(p);
    if (p === 'parametros') await this.cargarParametros();
    if (p === 'catalogos') await this.cargarCatalogos();
    if (p === 'menu') await this.cargarMenu();
    if (p === 'unidades') this.unidades.set(await firstValueFrom(this.http.get<Unidad[]>('/api/unidades')));
    if (p === 'entes') this.entes.set(await firstValueFrom(this.http.get<EnteExterno[]>('/api/entes-externos')));
  }

  // Parámetros ────────────────────────────────────────────
  async cargarParametros(): Promise<void> {
    const lista = await firstValueFrom(this.http.get<Parametro[]>('/api/parametros'));
    this.parametros.set(lista);
    this.borradores.set(Object.fromEntries(lista.map((p) => [p.clave, p.valor ?? ''])));
  }

  borrador(p: Parametro, v: string | boolean): void {
    this.borradores.update((b) => ({ ...b, [p.clave]: String(v) }));
    this.erroresParam.update((e) => ({ ...e, [p.clave]: '' }));
  }

  modificado(p: Parametro): boolean {
    return (this.borradores()[p.clave] ?? '') !== (p.valor ?? '');
  }

  async guardarParametro(p: Parametro): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.put<Parametro>(`/api/parametros/${encodeURIComponent(p.clave)}`, { valor: this.borradores()[p.clave] || null }));
      this.parametros.update((l) => l.map((x) => (x.clave === r.clave ? r : x)));
      this.avisos.ok(`«${p.nombre}» actualizado.`);
      if (p.publico) await this.config.cargar();
    } catch (e) {
      this.erroresParam.update((x) => ({ ...x, [p.clave]: mensajeError(e) }));
    }
  }

  async restablecer(p: Parametro): Promise<void> {
    const r = await firstValueFrom(this.http.post<Parametro>(`/api/parametros/${encodeURIComponent(p.clave)}/restablecer`, {}));
    this.parametros.update((l) => l.map((x) => (x.clave === r.clave ? r : x)));
    this.borradores.update((b) => ({ ...b, [p.clave]: r.valor ?? '' }));
    this.avisos.info(`«${p.nombre}» volvió a su valor por defecto.`);
    if (p.publico) await this.config.cargar();
  }

  // Catálogos ─────────────────────────────────────────────
  async cargarCatalogos(elegir?: string): Promise<void> {
    const lista = await firstValueFrom(this.http.get<CatalogoResumen[]>('/api/catalogos'));
    this.catalogos.set(lista);
    const c = elegir ?? (this.catalogo() || lista[0]?.catalogo || '');
    if (c) await this.elegirCatalogo(c);
  }

  async elegirCatalogo(c: string): Promise<void> {
    this.catalogo.set(c);
    this.elementos.set(await firstValueFrom(this.http.get<ElementoCatalogo[]>(`/api/catalogos/${c}`)));
  }

  nuevoElemento(catalogoNuevo = false): void {
    this.erroresEl.set({});
    const orden = (this.elementos().at(-1)?.orden ?? 0) + 1;
    this.elemento.set({ codigo: '', nombre: '', descripcion: '', color: '', orden, activo: true, nuevoCatalogo: catalogoNuevo ? '' : undefined });
    this.dlgElemento()?.nativeElement.showModal();
  }

  editarElemento(e: ElementoCatalogo): void {
    this.erroresEl.set({});
    this.elemento.set({ ...e });
    this.dlgElemento()?.nativeElement.showModal();
  }

  campoEl(k: string, v: unknown): void {
    this.elemento.update((e) => (e ? { ...e, [k]: v } : e));
  }

  async guardarElemento(): Promise<void> {
    const e = this.elemento();
    if (!e) return;
    const cat = e.nuevoCatalogo !== undefined ? e.nuevoCatalogo.trim().toLowerCase().replace(/\s+/g, '_') : this.catalogo();
    const cuerpo = { codigo: e.codigo, nombre: e.nombre, descripcion: e.descripcion || null, color: e.color || null, orden: Number(e.orden ?? 0), activo: e.activo ?? true };
    try {
      if (e.id) await firstValueFrom(this.http.put(`/api/catalogos/${cat}/${e.id}`, cuerpo));
      else await firstValueFrom(this.http.post(`/api/catalogos/${cat}`, cuerpo));
      this.dlgElemento()?.nativeElement.close();
      this.avisos.ok('Catálogo actualizado.');
      this.olvidar(cat);
      await this.cargarCatalogos(cat);
    } catch (err) {
      const c = erroresCampo(err);
      this.erroresEl.set(Object.keys(c).length ? c : { general: mensajeError(err) });
    }
  }

  async eliminarElemento(e: ElementoCatalogo): Promise<void> {
    if (!confirm(`¿Eliminar «${e.nombre}»? Si ya se usa, mejor desactívelo.`)) return;
    try {
      await firstValueFrom(this.http.delete(`/api/catalogos/${e.catalogo}/${e.id}`));
    } catch (err) {
      this.avisos.error(mensajeError(err));
      return;
    }
    this.olvidar(e.catalogo);
    await this.cargarCatalogos(e.catalogo);
  }

  /** Las demás pantallas vuelven a pedir el catálogo con los cambios. */
  private olvidar(cat: string): void {
    this.etiquetas.invalidar(cat);
    this.listas.invalidar(cat);
  }

  // Menú ──────────────────────────────────────────────────
  async cargarMenu(): Promise<void> {
    const [menu, permisos] = await Promise.all([
      firstValueFrom(this.http.get<OpcionMenuAdmin[]>('/api/menu')),
      this.sesion.tiene('roles.ver') ? firstValueFrom(this.http.get<Permiso[]>('/api/permisos')) : Promise.resolve([] as Permiso[]),
    ]);
    this.menu.set(menu);
    this.permisos.set(permisos);
  }

  campoMenu(o: OpcionMenuAdmin, k: keyof OpcionMenuAdmin, v: unknown): void {
    this.menu.update((l) => l.map((x) => (x.id === o.id ? { ...x, [k]: v } : x)));
  }

  async guardarMenu(o: OpcionMenuAdmin): Promise<void> {
    try {
      await firstValueFrom(this.http.put(`/api/menu/${o.id}`, { titulo: o.titulo, grupo: o.grupo, icono: o.icono, orden: Number(o.orden), permiso: o.permiso || null, activa: o.activa }));
      this.avisos.ok(`Opción «${o.titulo}» guardada. Se verá al volver a ingresar o al recargar.`);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  // Unidades ──────────────────────────────────────────────
  nuevaUnidad(): void {
    this.erroresUni.set({});
    this.unidad.set({ codigo: '', nombre: '', unidadPadreId: null, activa: true });
    this.dlgUnidad()?.nativeElement.showModal();
  }

  editarUnidad(u: Unidad): void {
    this.erroresUni.set({});
    this.unidad.set({ ...u });
    this.dlgUnidad()?.nativeElement.showModal();
  }

  campoUni(k: string, v: unknown): void {
    this.unidad.update((u) => (u ? { ...u, [k]: v } : u));
  }

  nombreUnidad(id: string | null): string {
    return this.unidades().find((u) => u.id === id)?.nombre ?? '—';
  }

  async guardarUnidad(): Promise<void> {
    const u = this.unidad();
    if (!u) return;
    const cuerpo = { codigo: u.codigo, nombre: u.nombre, unidadPadreId: u.unidadPadreId || null, activa: u.activa ?? true };
    try {
      if (u.id) await firstValueFrom(this.http.put(`/api/unidades/${u.id}`, cuerpo));
      else await firstValueFrom(this.http.post('/api/unidades', cuerpo));
      this.dlgUnidad()?.nativeElement.close();
      this.avisos.ok('Unidad guardada.');
      await this.ir('unidades');
    } catch (e) {
      const c = erroresCampo(e);
      this.erroresUni.set(Object.keys(c).length ? c : { general: mensajeError(e) });
    }
  }

  // Entes externos ────────────────────────────────────────
  nuevoEnte(): void {
    this.erroresEnte.set({});
    this.ente.set({ nombre: '', siglas: '', identificacion: '', contacto: '', cargo: '', correo: '', telefono: '', direccion: '', activo: true });
    this.dlgEnte()?.nativeElement.showModal();
  }

  editarEnte(e: EnteExterno): void {
    this.erroresEnte.set({});
    this.ente.set({ ...e });
    this.dlgEnte()?.nativeElement.showModal();
  }

  campoEnte(k: string, v: unknown): void {
    this.ente.update((e) => (e ? { ...e, [k]: v } : e));
    this.erroresEnte.update((x) => ({ ...x, [k]: '' }));
  }

  async guardarEnte(): Promise<void> {
    const e = this.ente();
    if (!e) return;
    const v = (x: string | null | undefined) => (x ?? '').trim() || null;
    const cuerpo = { nombre: (e.nombre ?? '').trim(), siglas: v(e.siglas), identificacion: v(e.identificacion), contacto: v(e.contacto), cargo: v(e.cargo),
      correo: v(e.correo), telefono: v(e.telefono), direccion: v(e.direccion), activo: e.activo ?? true };
    if (!cuerpo.nombre) { this.erroresEnte.set({ nombre: 'Indique el nombre de la institución, empresa o persona.' }); return; }
    try {
      if (e.id) await firstValueFrom(this.http.put(`/api/entes-externos/${e.id}`, cuerpo));
      else await firstValueFrom(this.http.post('/api/entes-externos', cuerpo));
      this.dlgEnte()?.nativeElement.close();
      this.avisos.ok('Ente externo guardado.');
      await this.ir('entes');
    } catch (err) {
      const c = erroresCampo(err);
      this.erroresEnte.set(Object.keys(c).length ? c : { general: mensajeError(err) });
    }
  }

  protected readonly estadoCorreo = signal<EstadoCorreo | null>(null);

  protected async cargarEstadoCorreo(): Promise<void> {
    try { this.estadoCorreo.set(await firstValueFrom(this.http.get<EstadoCorreo>('/api/correo/estado'))); } catch { this.estadoCorreo.set(null); }
  }

  protected async probarCorreo(): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.post<{ enviadoA: string; proveedor?: string }>('/api/correo/prueba', {}));
      this.avisos.ok(`Correo de prueba enviado a ${r.enviadoA}${r.proveedor ? ` por ${r.proveedor}` : ''}.`);
      void this.cargarEstadoCorreo();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async reintentarCorreos(): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.post<{ encolados: number }>('/api/correo/reintentar', {}));
      this.avisos.ok(r.encolados ? `${r.encolados} correo(s) vuelven a la cola.` : 'No hay correos con error para reintentar.');
      void this.cargarEstadoCorreo();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async resumenAhora(): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.post<{ avisos: number }>('/api/correo/resumen', {}));
      this.avisos.ok(r.avisos ? `Resumen generado: ${r.avisos} aviso(s).` : 'Nadie tiene pendientes que resumir.');
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  /** Lleva a una sección de parámetros (índice lateral) y le pasa el foco. */
  protected irA(id: string): void {
    const el = document.getElementById(id);
    el?.scrollIntoView({ behavior: 'smooth', block: 'start' });
    el?.focus({ preventScroll: true });
  }
}