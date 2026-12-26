import { HttpClient } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { DocumentoLista } from '@core/documentos';
import { IaService } from '@core/ia.service';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { Cajon, FechaPipe, Paginador, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';
import { OpcionSel, Selector } from '@shared/selector';

import { preguntar } from '@shared/pregunta';
import { hoyLocal } from '@core/hoy';
type TipoCampo = 'texto' | 'lista' | 'fecha' | 'si_no';
export interface Campo { codigo: string; nombre: string; tipo: TipoCampo; operadores: string[]; ayuda?: string | null; }
export interface Condicion { campo: string; operador: string; valor?: string | null; valor2?: string | null; valores?: string[] | null; }
interface Opcion { valor: string; nombre: string; }
interface Catalogo {
  campos: Campo[]; operadores: Record<string, string>; opciones: Record<string, Opcion[]>;
  unidad: { id: string; nombre: string; codigo: string } | null;
}
type Ambito = 'unidad' | 'recibidos' | 'todo';
type VistaArbol = 'archivo' | 'unidades';
export interface Definicion {
  ambito: Ambito; vista: VistaArbol; carpeta: string | null; combinar: 'todas' | 'cualquiera'; condiciones: Condicion[]; texto: string; orden: string;
}
interface NodoCarpeta { clave: string; padre: string | null; tipo: string; nombre: string; codigo: string | null; propios: number; total: number; }
interface Arbol { vista: VistaArbol; ambito: Ambito; nodos: NodoCarpeta[]; total: number; }
interface Faceta { valor: string; nombre: string; n: number; }
interface Resultado { elementos: DocumentoLista[]; total: number; paginaActual: number; tamano: number; tipos: Faceta[]; niveles: Faceta[]; }
interface VistaGuardada { id: string; nombre: string; descripcion: string | null; definicion: Definicion; compartida: boolean; propia: boolean; autor: string | null; }
interface FiltroIa { condiciones: Condicion[]; combinar: 'todas' | 'cualquiera'; ambito: Ambito | null; texto: string | null; orden: string | null; explicacion: string; descartadas: number; }

const SIN_VALOR = new Set(['vacio', 'con_valor', 'este_mes', 'mes_pasado', 'este_anio']);
const ICONO_NODO: Record<string, string> = { area: 'building-2', serie: 'network', expediente: 'folder', unidad: 'building-2', tipo: 'file-text', sin: 'circle-alert' };
const TAMANO = 25;

/** ¿La condición tiene lo necesario para aplicarse? (Las incompletas se muestran, pero no filtran.) */
export function condicionCompleta(c: Condicion, campos: Campo[]): boolean {
  const campo = campos.find((x) => x.codigo === c.campo);
  if (!campo || !campo.operadores.includes(c.operador)) return false;
  if (SIN_VALOR.has(c.operador)) return true;
  if (c.operador === 'uno_de' || c.operador === 'ninguno_de') return (c.valores ?? []).length > 0;
  if (!c.valor?.toString().trim()) return false;
  if (c.operador === 'entre') return !!c.valor2;
  return true;
}

const ATAJOS: { nombre: string; icono: string; ambito?: Ambito; condiciones: Condicion[]; orden?: string }[] = [
  { nombre: 'Recibido este mes', icono: 'inbox', ambito: 'recibidos', condiciones: [{ campo: 'registrado', operador: 'este_mes' }] },
  { nombre: 'Correspondencia del año', icono: 'mail', condiciones: [{ campo: 'correspondencia', operador: 'es', valor: 'si' }, { campo: 'fecha', operador: 'este_anio' }] },
  { nombre: 'Confidenciales y restringidos', icono: 'lock', condiciones: [{ campo: 'nivel', operador: 'uno_de', valores: ['CON', 'RES'] }] },
  { nombre: 'Pendientes de completar', icono: 'circle-alert', condiciones: [{ campo: 'completos', operador: 'es', valor: 'no' }], orden: 'antiguos' },
  { nombre: 'Sin expediente', icono: 'folder-input', condiciones: [{ campo: 'en_expediente', operador: 'es', valor: 'no' }] },
  { nombre: 'Registrado esta semana', icono: 'clock', condiciones: [{ campo: 'registrado', operador: 'ultimos_dias', valor: '7' }] },
];

function definicionInicial(): Definicion {
  return { ambito: 'unidad', vista: 'archivo', carpeta: null, combinar: 'todas', condiciones: [], texto: '', orden: 'recientes' };
}

/**
 * Explorador de la unidad (jefatura y administrativo de unidad): la información de la unidad como carpetas, por la
 * estructura archivística (área › serie › expediente) o por unidades (unidad › tipo documental), con filtros dinámicos
 * que se arman a mano o se describen para que la IA los proponga, atajos, facetas con conteos y vistas guardadas propias o
 * compartidas con la unidad. Los conteos del árbol siguen los filtros; el estado vive en la URL para volver o compartir.
 */
@Component({
  selector: 'app-explorador-unidad',
  imports: [FormsModule, NgTemplateOutlet, Icono, Paginador, Vacio, FechaPipe, Nivel, Selector, Cajon],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './explorador-unidad.html',
  styleUrl: './explorador-unidad.css',
})
export class ExploradorUnidad {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly ruta = inject(ActivatedRoute);
  private readonly avisos = inject(NotificacionesService);
  protected readonly ia = inject(IaService);

  protected readonly catalogo = signal<Catalogo | null>(null);
  protected readonly campos = computed(() => this.catalogo()?.campos ?? []);
  protected readonly atajos = ATAJOS;

  // Estado de la consulta (lo que se guarda en una vista y en la URL).
  protected readonly ambito = signal<Ambito>('unidad');
  protected readonly vistaArbol = signal<VistaArbol>('archivo');
  protected readonly carpeta = signal<string | null>(null);
  protected readonly combinar = signal<'todas' | 'cualquiera'>('todas');
  protected readonly condiciones = signal<Condicion[]>([]);
  protected readonly texto = signal('');
  protected readonly orden = signal('recientes');
  protected readonly pagina = signal(1);

  protected readonly arbol = signal<Arbol | null>(null);
  protected readonly resultado = signal<Resultado | null>(null);
  protected readonly cargandoArbol = signal(false);
  protected readonly cargando = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly filtroArbol = signal('');
  private readonly abiertos = signal(new Set<string>());

  protected readonly vistas = signal<VistaGuardada[]>([]);
  protected readonly vistaActual = signal<VistaGuardada | null>(null);
  protected readonly guardando = signal<{ nombre: string; descripcion: string; compartida: boolean; nueva: boolean } | null>(null);

  protected readonly pedidoIa = signal('');
  protected readonly pensando = signal(false);
  protected readonly explicacionIa = signal<string | null>(null);
  private anteriorIa: Definicion | null = null;
  protected readonly hayDeshacer = signal(false);
  protected readonly exportando = signal(false);
  protected readonly panelFiltros = signal(true);

  protected readonly definicion = computed<Definicion>(() => ({
    ambito: this.ambito(), vista: this.vistaArbol(), carpeta: this.carpeta(), combinar: this.combinar(),
    condiciones: this.condiciones(), texto: this.texto(), orden: this.orden(),
  }));
  /** Solo las condiciones completas viajan al servidor. */
  protected readonly aplicadas = computed(() => this.condiciones().filter((c) => condicionCompleta(c, this.campos())));
  protected readonly incompletas = computed(() => this.condiciones().length - this.aplicadas().length);
  private readonly consultaBase = computed(() => ({
    ambito: this.ambito(), vista: this.vistaArbol(), combinar: this.combinar(), condiciones: this.aplicadas(), texto: this.texto().trim() || null,
  }));
  protected readonly hayFiltros = computed(() => this.aplicadas().length > 0 || this.texto().trim().length > 0);
  protected readonly modificada = computed(() => {
    const v = this.vistaActual();
    return !!v && JSON.stringify(normalizar(v.definicion)) !== JSON.stringify(normalizar(this.definicion()));
  });
  protected readonly vistasPropias = computed(() => this.vistas().filter((v) => v.propia));
  protected readonly vistasUnidad = computed(() => this.vistas().filter((v) => !v.propia));

  // ───── Árbol ─────
  private readonly nodosVisibles = computed(() => {
    const nodos = this.arbol()?.nodos ?? [];
    const t = this.filtroArbol().trim().toLowerCase();
    if (!t) return nodos;
    const porClave = new Map(nodos.map((n) => [n.clave, n]));
    const incluir = new Set<string>();
    for (const n of nodos)
      if (n.nombre.toLowerCase().includes(t) || (n.codigo ?? '').toLowerCase().includes(t))
        for (let x: NodoCarpeta | undefined = n; x; x = x.padre ? porClave.get(x.padre) : undefined) incluir.add(x.clave);
    return nodos.filter((n) => incluir.has(n.clave));
  });
  protected readonly raices = computed(() => this.nodosVisibles().filter((n) => !n.padre));
  private readonly porPadre = computed(() => {
    const m = new Map<string, NodoCarpeta[]>();
    for (const n of this.nodosVisibles()) if (n.padre) m.set(n.padre, [...(m.get(n.padre) ?? []), n]);
    return m;
  });
  /** Ruta de la carpeta elegida (migas). */
  protected readonly migas = computed(() => {
    const porClave = new Map((this.arbol()?.nodos ?? []).map((n) => [n.clave, n]));
    const r: NodoCarpeta[] = [];
    for (let x = this.carpeta() ? porClave.get(this.carpeta()!) : undefined; x; x = x.padre ? porClave.get(x.padre) : undefined) r.unshift(x);
    return r;
  });

  protected readonly opcionesSel = computed(() => {
    const r: Record<string, OpcionSel[]> = {};
    for (const [k, v] of Object.entries(this.catalogo()?.opciones ?? {})) r[k] = v.map((o) => ({ id: o.valor, etiqueta: o.nombre }));
    return r;
  });

  private temporizador: ReturnType<typeof setTimeout> | undefined;
  private pedidoArbol = 0;
  private pedidoLista = 0;

  constructor() {
    void this.ia.cargar();
    void this.iniciar();
    inject(DestroyRef).onDestroy(() => clearTimeout(this.temporizador));

    // Árbol: cambia con el ámbito, la vista y los filtros (los conteos siguen a los filtros).
    effect(() => {
      const base = this.consultaBase();
      if (!this.catalogo()) return;
      untracked(() => this.programar(() => this.cargarArbol(base)));
    });
    // Lista: además, la carpeta, el orden y la página.
    effect(() => {
      const cuerpo = { ...this.consultaBase(), carpeta: this.carpeta(), orden: this.orden(), pagina: this.pagina(), tamano: TAMANO };
      if (!this.catalogo()) return;
      untracked(() => this.programar(() => this.cargarLista(cuerpo)));
    });
    // La URL guarda el estado (volver, recargar o compartir el enlace).
    effect(() => {
      const d = this.definicion();
      const vista = this.vistaActual()?.id ?? null;
      if (!this.catalogo()) return;
      untracked(() => void this.router.navigate([], {
        relativeTo: this.ruta, replaceUrl: true,
        queryParams: { f: JSON.stringify(compactar(d)), vista },
      }));
    });
  }

  private pendientes: (() => void)[] = [];
  /** Agrupa los cambios seguidos (escribir, elegir varias cosas) en una sola consulta. */
  private programar(fn: () => void): void {
    this.pendientes.push(fn);
    clearTimeout(this.temporizador);
    this.temporizador = setTimeout(() => { const l = this.pendientes; this.pendientes = []; for (const f of l) f(); }, 300);
  }

  private async iniciar(): Promise<void> {
    try {
      const [cat] = await Promise.all([firstValueFrom(this.http.get<Catalogo>('/api/explorador/campos')), this.cargarVistas()]);
      const q = this.ruta.snapshot.queryParamMap;
      const f = q.get('f');
      if (f) { try { this.aplicar({ ...definicionInicial(), ...JSON.parse(f) }); } catch { /* enlace dañado: se ignora */ } }
      const id = q.get('vista');
      if (id) this.vistaActual.set(this.vistas().find((v) => v.id === id) ?? null);
      if (!cat.unidad && this.ambito() !== 'todo') this.ambito.set('todo');
      this.catalogo.set(cat);
    } catch (e) {
      this.error.set(mensajeError(e));
    }
  }

  private async cargarArbol(cuerpo: object): Promise<void> {
    const n = ++this.pedidoArbol;
    this.cargandoArbol.set(true);
    try {
      const a = await firstValueFrom(this.http.post<Arbol>('/api/explorador/arbol', cuerpo));
      if (n !== this.pedidoArbol) return;
      this.arbol.set(a);
      // Abre el primer nivel y la rama de la carpeta elegida.
      const abiertos = new Set(this.abiertos());
      for (const r of a.nodos.filter((x) => !x.padre)) abiertos.add(r.clave);
      const porClave = new Map(a.nodos.map((x) => [x.clave, x]));
      for (let x = this.carpeta() ? porClave.get(this.carpeta()!) : undefined; x?.padre; x = porClave.get(x.padre)) abiertos.add(x.padre);
      this.abiertos.set(abiertos);
    } catch {
      // El error se informa en la lista (misma consulta).
    } finally {
      if (n === this.pedidoArbol) this.cargandoArbol.set(false);
    }
  }

  private async cargarLista(cuerpo: object): Promise<void> {
    const n = ++this.pedidoLista;
    this.cargando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<Resultado>('/api/explorador/consulta', cuerpo));
      if (n !== this.pedidoLista) return;
      this.resultado.set(r);
      this.error.set(null);
    } catch (e) {
      if (n === this.pedidoLista) this.error.set(mensajeError(e));
    } finally {
      if (n === this.pedidoLista) this.cargando.set(false);
    }
  }

  // ───── Interacción con el árbol ─────
  protected hijos(clave: string): NodoCarpeta[] { return this.porPadre().get(clave) ?? []; }
  protected expandido(clave: string): boolean { return this.filtroArbol().trim().length > 0 || this.abiertos().has(clave); }
  protected alternar(clave: string): void {
    this.abiertos.update((s) => { const c = new Set(s); if (c.has(clave)) c.delete(clave); else c.add(clave); return c; });
  }
  protected icono(n: NodoCarpeta): string {
    return n.tipo === 'expediente' || !this.hijos(n.clave).length ? (ICONO_NODO[n.tipo] ?? 'folder') : this.expandido(n.clave) ? 'folder-open' : (ICONO_NODO[n.tipo] ?? 'folder');
  }
  protected elegirCarpeta(clave: string | null): void {
    this.carpeta.set(clave);
    this.pagina.set(1);
  }
  protected cambiarAmbito(a: Ambito): void {
    if (a === this.ambito()) return;
    this.ambito.set(a);
    this.carpeta.set(null);
    this.pagina.set(1);
  }
  protected cambiarVista(v: VistaArbol): void {
    if (v === this.vistaArbol()) return;
    this.vistaArbol.set(v);
    this.carpeta.set(null);
    this.filtroArbol.set('');
    this.abiertos.set(new Set());
    this.pagina.set(1);
  }

  // ───── Condiciones ─────
  protected campo(codigo: string): Campo | undefined { return this.campos().find((c) => c.codigo === codigo); }
  protected nombreOperador(op: string): string { return this.catalogo()?.operadores[op] ?? op; }
  protected sinValor(op: string): boolean { return SIN_VALOR.has(op); }
  protected completa(c: Condicion): boolean { return condicionCompleta(c, this.campos()); }

  protected agregarCondicion(campo = 'titulo'): void {
    const c = this.campo(campo);
    this.condiciones.update((l) => [...l, { campo, operador: c?.operadores[0] ?? 'contiene', valor: null, valor2: null, valores: [] }]);
    this.panelFiltros.set(true);
    this.pagina.set(1);
  }
  protected cambiarCampo(i: number, codigo: string): void {
    const c = this.campo(codigo);
    this.actualizar(i, { campo: codigo, operador: c?.operadores[0] ?? 'es', valor: null, valor2: null, valores: [] });
  }
  protected cambiarOperador(i: number, op: string): void {
    const actual = this.condiciones()[i];
    const multiple = op === 'uno_de' || op === 'ninguno_de';
    const eraMultiple = actual.operador === 'uno_de' || actual.operador === 'ninguno_de';
    const cambio: Partial<Condicion> = { operador: op };
    // Pasar de un valor a varios (o al revés) conserva lo elegido.
    if (multiple && !eraMultiple) cambio.valores = actual.valor ? [actual.valor] : [];
    if (!multiple && eraMultiple) cambio.valor = actual.valores?.[0] ?? null;
    if (op === 'ultimos_dias' && !/^\d+$/.test(actual.valor ?? '')) cambio.valor = '30';
    this.actualizar(i, cambio);
  }
  protected actualizar(i: number, cambio: Partial<Condicion>): void {
    this.condiciones.update((l) => l.map((c, j) => (j === i ? { ...c, ...cambio } : c)));
    this.pagina.set(1);
  }
  protected quitarCondicion(i: number): void {
    this.condiciones.update((l) => l.filter((_, j) => j !== i));
    this.pagina.set(1);
  }
  protected limpiar(): void {
    this.condiciones.set([]);
    this.texto.set('');
    this.combinar.set('todas');
    this.carpeta.set(null);
    this.vistaActual.set(null);
    this.explicacionIa.set(null);
    this.pagina.set(1);
  }
  protected filtrarPorFaceta(campo: string, valor: string): void {
    const existe = this.condiciones().findIndex((c) => c.campo === campo && c.operador === 'es');
    if (existe >= 0) this.actualizar(existe, { valor });
    else this.condiciones.update((l) => [...l, { campo, operador: 'es', valor }]);
    this.pagina.set(1);
  }
  protected usarAtajo(a: (typeof ATAJOS)[number]): void {
    this.aplicar({ ...definicionInicial(), ambito: a.ambito ?? this.ambito(), vista: this.vistaArbol(), condiciones: a.condiciones.map((c) => ({ ...c })), orden: a.orden ?? 'recientes' });
    this.vistaActual.set(null);
    this.explicacionIa.set(`Atajo: ${a.nombre.toLowerCase()}.`);
  }

  private aplicar(d: Definicion): void {
    this.ambito.set(['unidad', 'recibidos', 'todo'].includes(d.ambito) ? d.ambito : 'unidad');
    this.vistaArbol.set(d.vista === 'unidades' ? 'unidades' : 'archivo');
    this.carpeta.set(d.carpeta ?? null);
    this.combinar.set(d.combinar === 'cualquiera' ? 'cualquiera' : 'todas');
    this.condiciones.set(Array.isArray(d.condiciones) ? d.condiciones.slice(0, 20) : []);
    this.texto.set(d.texto ?? '');
    this.orden.set(d.orden || 'recientes');
    this.pagina.set(1);
  }

  /** Texto legible de una condición (para el resumen y los chips). */
  protected resumen(c: Condicion): string {
    const campo = this.campo(c.campo);
    if (!campo) return c.campo;
    const nombre = (v?: string | null) => this.catalogo()?.opciones[c.campo]?.find((o) => o.valor === v)?.nombre ?? v ?? '';
    const op = this.nombreOperador(c.operador);
    if (SIN_VALOR.has(c.operador)) return `${campo.nombre} ${op}`;
    if (c.operador === 'uno_de' || c.operador === 'ninguno_de') return `${campo.nombre} ${op}: ${(c.valores ?? []).map(nombre).join(', ')}`;
    if (c.operador === 'entre') return `${campo.nombre} entre ${c.valor} y ${c.valor2}`;
    if (c.operador === 'ultimos_dias') return `${campo.nombre} en los últimos ${c.valor} días`;
    return `${campo.nombre} ${op} «${campo.tipo === 'lista' || campo.tipo === 'si_no' ? nombre(c.valor) : c.valor}»`;
  }

  // ───── IA ─────
  protected async proponerConIa(): Promise<void> {
    const pedido = this.pedidoIa().trim();
    if (pedido.length < 3 || this.pensando()) return;
    this.pensando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<FiltroIa>('/api/explorador/ia', { pedido }));
      this.anteriorIa = this.definicion();
      this.hayDeshacer.set(true);
      this.aplicar({
        ...this.definicion(), ambito: r.ambito ?? this.ambito(), carpeta: null, combinar: r.combinar, condiciones: r.condiciones,
        texto: r.texto ?? '', orden: r.orden ?? this.orden(),
      });
      this.vistaActual.set(null);
      this.explicacionIa.set(r.explicacion + (r.descartadas ? ` (Se omitieron ${r.descartadas} condición(es) que no calzan con los datos del sistema.)` : ''));
      this.panelFiltros.set(true);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.pensando.set(false);
    }
  }
  protected deshacerIa(): void {
    if (this.anteriorIa) this.aplicar(this.anteriorIa);
    this.anteriorIa = null;
    this.hayDeshacer.set(false);
    this.explicacionIa.set(null);
  }

  // ───── Vistas guardadas ─────
  private async cargarVistas(): Promise<void> {
    try { this.vistas.set(await firstValueFrom(this.http.get<VistaGuardada[]>('/api/explorador/vistas'))); } catch { /* sin vistas */ }
  }
  protected abrirVista(v: VistaGuardada): void {
    this.aplicar({ ...definicionInicial(), ...v.definicion });
    this.vistaActual.set(v);
    this.explicacionIa.set(null);
    this.hayDeshacer.set(false);
  }
  protected pedirGuardar(): void {
    const v = this.vistaActual();
    this.guardando.set(v?.propia
      ? { nombre: v.nombre, descripcion: v.descripcion ?? '', compartida: v.compartida, nueva: false }
      : { nombre: v ? `${v.nombre} (copia)` : '', descripcion: '', compartida: false, nueva: true });
  }
  protected editarGuardado(cambio: Partial<{ nombre: string; descripcion: string; compartida: boolean; nueva: boolean }>): void {
    this.guardando.update((g) => (g ? { ...g, ...cambio } : g));
  }
  protected async guardar(): Promise<void> {
    const g = this.guardando();
    if (!g || !g.nombre.trim()) return;
    const cuerpo = { nombre: g.nombre.trim(), descripcion: g.descripcion.trim() || null, compartida: g.compartida, definicion: this.definicion() };
    try {
      const actual = this.vistaActual();
      let id: string;
      if (!g.nueva && actual?.propia) {
        await firstValueFrom(this.http.put(`/api/explorador/vistas/${actual.id}`, cuerpo));
        id = actual.id;
      } else {
        id = (await firstValueFrom(this.http.post<{ id: string }>('/api/explorador/vistas', cuerpo))).id;
      }
      await this.cargarVistas();
      this.vistaActual.set(this.vistas().find((v) => v.id === id) ?? null);
      this.guardando.set(null);
      this.avisos.ok(g.compartida ? 'Vista guardada y compartida con su unidad.' : 'Vista guardada.');
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }
  protected async eliminarVista(v: VistaGuardada, ev: Event): Promise<void> {
    ev.stopPropagation();
    if (!await preguntar(`¿Eliminar la vista «${v.nombre}»?${v.compartida ? ' Su unidad dejará de verla.' : ''}`)) return;
    try {
      await firstValueFrom(this.http.delete(`/api/explorador/vistas/${v.id}`));
      if (this.vistaActual()?.id === v.id) this.vistaActual.set(null);
      await this.cargarVistas();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  // ───── Lista ─────
  protected abrir(d: DocumentoLista): void { void this.router.navigate(['/documentos', d.id]); }
  protected nombreTipo(c: string): string { return this.catalogo()?.opciones['tipo']?.find((o) => o.valor === c)?.nombre ?? c; }
  protected async exportar(): Promise<void> {
    this.exportando.set(true);
    try {
      const blob = await firstValueFrom(this.http.post('/api/explorador/exportar?hoja=xlsx', { ...this.consultaBase(), carpeta: this.carpeta(), orden: this.orden() }, { responseType: 'blob' }));
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = `explorador-${hoyLocal()}.xlsx`;
      a.click();
      setTimeout(() => URL.revokeObjectURL(url), 2000);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.exportando.set(false);
    }
  }
}

/** Quita lo vacío para que la URL sea corta y dos definiciones iguales comparen igual. */
function compactar(d: Definicion): Partial<Definicion> {
  const r: Partial<Definicion> = {};
  if (d.ambito !== 'unidad') r.ambito = d.ambito;
  if (d.vista !== 'archivo') r.vista = d.vista;
  if (d.carpeta) r.carpeta = d.carpeta;
  if (d.combinar !== 'todas') r.combinar = d.combinar;
  if (d.condiciones.length) r.condiciones = d.condiciones;
  if (d.texto) r.texto = d.texto;
  if (d.orden !== 'recientes') r.orden = d.orden;
  return r;
}

function normalizar(d: Partial<Definicion>): Partial<Definicion> {
  const base = { ...definicionInicial(), ...d } as Definicion;
  return compactar({ ...base, condiciones: (base.condiciones ?? []).map((c) => ({ campo: c.campo, operador: c.operador, valor: c.valor ?? null, valor2: c.valor2 ?? null, valores: c.valores ?? [] })) });
}
