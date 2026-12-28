import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, computed, effect, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, NavigationError, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { ConfiguracionService, Tema } from '@core/configuracion.service';
import { SesionService } from '@core/sesion.service';
import { Icono } from '@shared/icono';
import { Tostadas } from './tostadas';
import { ConfirmacionTarjeta } from '@shared/confirmacion-tarjeta';
import { ResumenIngreso } from './resumen-ingreso';
import { Campana } from './campana';
import { Recorrido, RecorridoService } from '@shared/recorrido';
import { VersionService } from '@core/version';
import { OpcionMenu, Pagina } from '@core/modelos';
import { HttpClient, HttpParams } from '@angular/common/http';
import { filter, firstValueFrom } from 'rxjs';

/** Elemento de la paleta: una opción del menú, una acción directa o un documento/expediente encontrado por su código. */
interface ItemPaleta { codigo: string; titulo: string; grupo: string; ruta: string; icono: string; }

/** Acciones directas de la paleta (aparecen al escribir; cada una con el permiso que exige). */
const ACCIONES_PALETA: (ItemPaleta & { permiso: string; claves: string })[] = [
  { codigo: 'acc:nuevo', titulo: 'Nuevo documento', grupo: 'Acción · redactar un oficio, memorando…', ruta: '/redactar?nuevo=1', icono: 'pen-line', permiso: 'documentos.crear', claves: 'nuevo redactar oficio memorando crear escribir' },
  { codigo: 'acc:acta', titulo: 'Minuta de reunión', grupo: 'Acción · grabar la reunión y redactar la minuta con IA', ruta: '/actas-reunion?nueva=1', icono: 'mic', permiso: 'documentos.crear', claves: 'acta reunion grabar audio minuta acuerdos transcribir' },
  { codigo: 'acc:registrar', titulo: 'Registrar documento', grupo: 'Acción · subir un archivo', ruta: '/captura', icono: 'file-text', permiso: 'documentos.crear', claves: 'registrar subir cargar archivo capturar' },
  { codigo: 'acc:varios', titulo: 'Registrar varios documentos', grupo: 'Acción · subir muchos archivos a la vez', ruta: '/captura/varios', icono: 'files', permiso: 'documentos.crear', claves: 'registrar varios lote masivo subir' },
  { codigo: 'acc:bandeja', titulo: 'Mi bandeja', grupo: 'Acción · lo que le distribuyeron', ruta: '/bandeja', icono: 'inbox', permiso: 'documentos.ver', claves: 'bandeja pendientes atender recibidos' },
];

/** Segundos antes del cierre por inactividad en que se avisa y se ofrece seguir conectado (WCAG 2.2.1). */
const AVISO_SESION = 120;

@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, Icono, Tostadas, Campana, ConfirmacionTarjeta, Recorrido, ResumenIngreso],
  templateUrl: './shell.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    class: 'app',
    '[class.menu-compacto]': 'menuCompacto()',
    '[class.con-panel]': 'panelRapido()',
    '(document:pointerdown)': 'actividad()',
    '(document:keydown)': 'actividad()',
    '(document:keydown.escape)': 'escape()',
    '(document:keydown.control.k)': 'atajoPaleta($event)',
    '(document:keydown.meta.k)': 'atajoPaleta($event)',
  },
})
export class Shell {
  protected readonly sesion = inject(SesionService);
  protected readonly config = inject(ConfiguracionService);
  private readonly router = inject(Router);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  protected readonly recorrido = inject(RecorridoService);
  protected readonly version = inject(VersionService);
  protected readonly menuAbierto = signal(false);
  /** Menú lateral reducido a íconos (pantallas de escritorio); la preferencia se recuerda en este navegador. */
  protected readonly menuCompacto = signal(Shell.leerCompacto());
  protected readonly accesibilidad = signal(false);
  protected readonly escala = signal(1);
  protected readonly titulo = signal('');
  private readonly ultimaActividad = signal(Date.now());
  private readonly ahora = signal(Date.now());

  private readonly btnMenu = viewChild<ElementRef<HTMLButtonElement>>('btnMenu');
  private readonly btnApariencia = viewChild<ElementRef<HTMLButtonElement>>('btnApariencia');
  private readonly dlgSesion = viewChild<ElementRef<HTMLDialogElement>>('dlgSesion');
  private readonly dlgPaleta = viewChild<ElementRef<HTMLDialogElement>>('dlgPaleta');
  private readonly inpPaleta = viewChild<ElementRef<HTMLInputElement>>('inpPaleta');

  /** Opciones del menú lateral: «Mi perfil» vive en el encabezado (avatar), no en la navegación. */
  private readonly opciones = computed(() => this.sesion.menu().filter((o) => o.codigo !== 'perfil'));

  protected readonly grupos = computed(() => {
    const mapa = new Map<string, OpcionMenu[]>();
    for (const o of this.opciones()) mapa.set(o.grupo, [...(mapa.get(o.grupo) ?? []), o]);
    return [...mapa.entries()].map(([grupo, opciones]) => ({ grupo, opciones }));
  });

  // ── Grupos plegables y favoritos (preferencias de este navegador) ──
  private readonly plegados = signal<ReadonlySet<string>>(new Set(Shell.leerLista('sgdi.menu.plegados')));
  private readonly favoritasCod = signal<readonly string[]>(Shell.leerLista('sgdi.menu.favoritos'));
  private readonly url = signal(this.router.url.split('?')[0]);
  protected readonly favoritas = computed(() => {
    const porCodigo = new Map(this.opciones().map((o) => [o.codigo, o]));
    return this.favoritasCod().map((c) => porCodigo.get(c)).filter((o): o is OpcionMenu => !!o);
  });
  /** Grupo de la pantalla actual: se muestra desplegado aunque se haya plegado. */
  protected readonly grupoActual = computed(() => {
    const url = this.url();
    return this.opciones().filter((o) => url === o.ruta || url.startsWith(o.ruta + '/')).sort((a, b) => b.ruta.length - a.ruta.length)[0]?.grupo ?? '';
  });
  protected plegado(grupo: string): boolean {
    return this.plegados().has(grupo) && grupo !== this.grupoActual();
  }
  protected alternarGrupo(grupo: string): void {
    const s = new Set(this.plegados());
    if (this.plegado(grupo)) s.delete(grupo); else s.add(grupo);
    this.plegados.set(s);
    Shell.guardarLista('sgdi.menu.plegados', [...s]);
  }
  protected esFavorita(codigo: string): boolean {
    return this.favoritasCod().includes(codigo);
  }
  protected alternarFavorita(codigo: string): void {
    const f = this.esFavorita(codigo) ? this.favoritasCod().filter((c) => c !== codigo) : [...this.favoritasCod(), codigo].slice(-8);
    this.favoritasCod.set(f);
    Shell.guardarLista('sgdi.menu.favoritos', f);
  }

  // ── Paleta de comandos (Ctrl+K): ir a cualquier pantalla escribiendo ──
  protected readonly consulta = signal('');
  protected readonly seleccion = signal(0);
  private foco: HTMLElement | null = null;
  private readonly http = inject(HttpClient);
  /** Documentos y expedientes cuyo código o número coincide con lo escrito (consulta con pausa). */
  protected readonly encontrados = signal<ItemPaleta[]>([]);
  private esperaCodigo: ReturnType<typeof setTimeout> | undefined;
  protected readonly resultados = computed<ItemPaleta[]>(() => {
    const bruto = this.consulta().trim();
    const q = Shell.normalizar(bruto);
    const todas = this.sesion.menu();
    if (!q) return [...this.favoritas(), ...todas.filter((o) => !this.esFavorita(o.codigo))];
    const palabras = q.split(/\s+/);
    const rutasMenu = new Set(todas.map((o) => o.ruta));
    const acciones = ACCIONES_PALETA.filter((a) => this.sesion.tiene(a.permiso) && !rutasMenu.has(a.ruta)
      && palabras.every((p) => Shell.normalizar(a.titulo + ' ' + a.claves).includes(p)));
    const buscarTodo: ItemPaleta[] = this.sesion.tiene('documentos.ver') && bruto.length >= 2
      ? [{ codigo: 'acc:buscar', titulo: `Buscar «${bruto}» en documentos`, grupo: 'Búsqueda por título, código, asunto o remitente', ruta: `/buscar?q=${encodeURIComponent(bruto)}`, icono: 'search' }] : [];
    // Una frase de tres palabras o más («oficios de Grecia sobre caminos en 2026») va primero a la búsqueda inteligente,
    // que la entiende en lenguaje natural y respeta los permisos de cada persona.
    const esFrase = bruto.split(/\s+/).filter((p) => p.length > 1).length >= 3 && !Shell.pareceCodigo(bruto.replace(/\s+/g, ''));
    const preguntar: ItemPaleta[] = this.sesion.tiene('documentos.ver') && esFrase
      ? [{ codigo: 'acc:preguntar', titulo: `Preguntar: «${bruto}»`, grupo: 'Búsqueda inteligente (lenguaje natural)', ruta: `/busqueda-inteligente?q=${encodeURIComponent(bruto)}`, icono: 'sparkles' }] : [];
    const menu = todas
      .map((o) => {
        const t = Shell.normalizar(o.titulo), g = Shell.normalizar(o.grupo);
        if (!palabras.every((p) => t.includes(p) || g.includes(p))) return null;
        return { o, puntos: (t.startsWith(q) ? 0 : t.includes(q) ? 1 : 2) - (this.esFavorita(o.codigo) ? 0.5 : 0) };
      })
      .filter((x): x is { o: OpcionMenu; puntos: number } => !!x)
      .sort((a, b) => a.puntos - b.puntos)
      .map((x) => x.o);
    // Un código escrito (DOC-2026-…, OFI-0001-2026, EXP-…) pone primero lo encontrado.
    if (preguntar.length) return [...preguntar, ...menu, ...acciones, ...this.encontrados(), ...buscarTodo];
    return Shell.pareceCodigo(bruto) ? [...this.encontrados(), ...menu, ...acciones, ...buscarTodo] : [...menu, ...acciones, ...this.encontrados(), ...buscarTodo];
  });

  private static pareceCodigo(t: string): boolean { return t.length >= 3 && /\d/.test(t) && /^[\p{L}\d][\p{L}\d\-\/ .]*$/u.test(t); }

  /** Busca por código o número: documentos (5) y, si puede verlos, expedientes (3). */
  private buscarCodigo(t: string): void {
    clearTimeout(this.esperaCodigo);
    this.encontrados.set([]);
    if (!Shell.pareceCodigo(t)) return;
    this.esperaCodigo = setTimeout(async () => {
      const params = new HttpParams().set('texto', t).set('pagina', 1).set('tamano', 5);
      type Fila = { id: string; codigo: string; titulo: string; numeroOficial?: string | null };
      const [docs, exps] = await Promise.all([
        this.sesion.tiene('documentos.ver') ? firstValueFrom(this.http.get<Pagina<Fila>>('/api/documentos', { params })).catch(() => null) : null,
        this.sesion.tiene('expedientes.ver') ? firstValueFrom(this.http.get<Pagina<Fila>>('/api/expedientes', { params: params.set('tamano', 3) })).catch(() => null) : null,
      ]);
      if (this.consulta().trim() !== t) return;
      this.encontrados.set([
        ...(docs?.elementos ?? []).map((d) => ({ codigo: 'doc:' + d.id, titulo: d.titulo, grupo: `Documento · ${d.numeroOficial ?? d.codigo}`, ruta: `/documentos/${d.id}`, icono: 'file-text' })),
        ...(exps?.elementos ?? []).map((e) => ({ codigo: 'exp:' + e.id, titulo: e.titulo, grupo: `Expediente · ${e.codigo}`, ruta: `/expedientes/${e.id}`, icono: 'folder' })),
      ]);
    }, 250);
  }
  protected atajoPaleta(e: Event): void {
    e.preventDefault();
    if (this.dlgPaleta()?.nativeElement.open) this.dlgPaleta()?.nativeElement.close();
    else this.abrirPaleta();
  }
  protected abrirPaleta(): void {
    const dlg = this.dlgPaleta()?.nativeElement;
    if (!dlg || dlg.open) return;
    this.foco = document.activeElement as HTMLElement | null;
    this.consulta.set('');
    this.encontrados.set([]);
    this.seleccion.set(0);
    this.menuAbierto.set(false);
    dlg.showModal();
    setTimeout(() => this.inpPaleta()?.nativeElement.focus());
  }
  protected paletaCerrada(): void {
    this.foco?.focus?.();
    this.foco = null;
  }
  protected clicPaleta(e: MouseEvent): void {
    if (e.target === this.dlgPaleta()?.nativeElement) this.dlgPaleta()?.nativeElement.close();
  }
  protected buscar(v: string): void {
    this.consulta.set(v);
    this.seleccion.set(0);
    this.buscarCodigo(v.trim());
  }
  protected teclaPaleta(e: KeyboardEvent): void {
    const n = this.resultados().length;
    if (e.key === 'ArrowDown' && n) { e.preventDefault(); this.seleccion.set((this.seleccion() + 1) % n); this.verSeleccion(); }
    else if (e.key === 'ArrowUp' && n) { e.preventDefault(); this.seleccion.set((this.seleccion() - 1 + n) % n); this.verSeleccion(); }
    else if (e.key === 'Enter' && n) { e.preventDefault(); this.ir(this.resultados()[this.seleccion()].ruta); }
  }
  private verSeleccion(): void {
    setTimeout(() => this.host.nativeElement.querySelector('#paleta-op-' + this.seleccion())?.scrollIntoView({ block: 'nearest' }));
  }
  protected ir(ruta: string): void {
    this.foco = null;
    this.dlgPaleta()?.nativeElement.close();
    void this.router.navigateByUrl(ruta);
  }

  private static normalizar(t: string): string {
    return t.toLocaleLowerCase('es').normalize('NFD').replace(/[\u0300-\u036f]/g, '');
  }
  private static leerLista(clave: string): string[] {
    try { const v = JSON.parse(localStorage.getItem(clave) ?? '[]'); return Array.isArray(v) ? v.filter((x) => typeof x === 'string') : []; } catch { return []; }
  }
  private static guardarLista(clave: string, valor: readonly string[]): void {
    try { localStorage.setItem(clave, JSON.stringify(valor)); } catch { /* sin almacenamiento */ }
  }

  protected readonly iniciales = computed(() =>
    (this.sesion.usuario()?.nombreCompleto ?? '?').split(/\s+/).filter(Boolean).slice(0, 2).map((p) => p[0]).join('').toUpperCase(),
  );

  /** Segundos que faltan para el cierre por inactividad (parametrizable). */
  protected readonly restante = computed(() => {
    const limite = this.config.minutosInactividad() * 60_000;
    return Math.max(0, Math.round((this.ultimaActividad() + limite - this.ahora()) / 1000));
  });
  protected readonly reloj = computed(() => {
    const s = this.restante();
    return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;
  });
  /** Saludo y fecha de la barra superior («¡Hola Ana!», «miércoles, 9 de diciembre de 2026 20:35»). */
  protected readonly saludo = computed(() => {
    const nombre = (this.sesion.usuario()?.nombreCompleto ?? '').split(/\s+/)[0];
    return nombre ? `¡Hola ${nombre}!` : '¡Hola!';
  });
  protected readonly fechaLarga = computed(() => {
    const d = new Date(Math.floor(this.ahora() / 60_000) * 60_000);
    const f = d.toLocaleDateString('es-CR', { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
    return `${f.charAt(0).toUpperCase()}${f.slice(1)} · ${d.toLocaleTimeString('es-CR', { hour: '2-digit', minute: '2-digit', hour12: false })}`;
  });
  /** Accesos rápidos del panel derecho: solo los que la persona tiene en su menú. */
  protected readonly rapidas = computed(() => {
    const porCodigo = new Map(this.opciones().map((o) => [o.codigo, o]));
    const cortos: Record<string, string> = { inicio: 'Inicio', bandeja: 'Bandeja', redactar: 'Redactar', captura: 'Registrar', buscar: 'Buscar', expedientes: 'Expedientes', tareas: 'Tareas' };
    return ['inicio', 'bandeja', 'redactar', 'buscar', 'captura', 'expedientes', 'tareas']
      .map((c) => porCodigo.get(c)).filter((o) => !!o).slice(0, 4).map((o) => ({ ...o!, corto: cortos[o!.codigo] ?? o!.titulo }));
  });
  /** Panel derecho de accesos rápidos (pantallas anchas); se puede ocultar y se recuerda. */
  protected readonly panelRapido = signal(Shell.leerPanel());
  protected alternarPanel(): void {
    const v = !this.panelRapido();
    this.panelRapido.set(v);
    try { localStorage.setItem('sgdi.panel-rapido', v ? '1' : '0'); } catch { /* sin almacenamiento */ }
  }
  private static leerPanel(): boolean {
    try { return localStorage.getItem('sgdi.panel-rapido') !== '0'; } catch { return true; }
  }
  /** El aviso de cierre se muestra durante los últimos dos minutos. */
  protected readonly avisoSesion = computed(() => this.restante() <= AVISO_SESION && this.restante() > 0 && this.sesion.autenticado());

  constructor() {
    // En la demostración se ofrece el recorrido guiado la primera vez.
    setTimeout(() => void this.recorrido.ofrecer(), 900);
    const destruir = inject(DestroyRef);
    let rutaAnterior = this.router.url.split('?')[0];
    this.router.events.pipe(filter((e) => e instanceof NavigationEnd), takeUntilDestroyed()).subscribe(() => {
      this.menuAbierto.set(false);
      void this.version.revisar();
      this.titulo.set(this.tituloActual());
      this.url.set(this.router.url.split('?')[0]);
      // Al cambiar de pantalla (no solo de filtros), el foco pasa al contenido para que el lector anuncie la nueva página.
      const ruta = this.router.url.split('?')[0];
      if (ruta !== rutaAnterior) {
        rutaAnterior = ruta;
        setTimeout(() => this.host.nativeElement.querySelector<HTMLElement>('#contenido-principal')?.focus({ preventScroll: true }));
      }
    });
    this.titulo.set(this.tituloActual());
    const intervalo = setInterval(() => {
      this.ahora.set(Date.now());
      if (this.restante() === 0 && this.sesion.autenticado()) void this.sesion.salir('inactividad');
    }, 1000);
    destruir.onDestroy(() => clearInterval(intervalo));
    // Una pestaña abierta antes de publicar pide pantallas que ya no existen en el servidor: se carga la página completa.
    this.router.events.pipe(filter((e) => e instanceof NavigationError), takeUntilDestroyed()).subscribe((e) => {
      if (/dynamically imported module|Loading chunk|Importing a module script failed/i.test(String(e.error?.message ?? e.error))) location.assign(e.url);
    });
    // Si se publicó una versión nueva con la pestaña abierta, se ofrece recargar (al navegar y cada cinco minutos).
    const vigilarVersion = setInterval(() => void this.version.revisar(), 300_000);
    // Colores y marca: si se cambian en Parámetros, las demás sesiones los toman en un minuto o al volver a la pestaña.
    const vigilarMarca = setInterval(() => { if (!document.hidden) void this.config.refrescar(); }, 60_000);
    const alVolver = () => { if (!document.hidden) void this.config.refrescar(); };
    document.addEventListener('visibilitychange', alVolver);
    destruir.onDestroy(() => { clearInterval(vigilarMarca); document.removeEventListener('visibilitychange', alVolver); });
    destruir.onDestroy(() => clearInterval(vigilarVersion));
    try { this.cambiarEscala(Number(localStorage.getItem('sgdi.escala') ?? 1)); } catch { /* sin almacenamiento */ }

    // Aviso modal de cierre de sesión: se abre a los dos minutos del cierre y se cierra al haber actividad.
    effect(() => {
      const dlg = this.dlgSesion()?.nativeElement;
      if (!dlg) return;
      const aviso = this.avisoSesion();
      if (aviso && !dlg.open) dlg.showModal();
      else if (!aviso && dlg.open) dlg.close();
    });
  }

  protected actividad(): void {
    this.ultimaActividad.set(Date.now());
  }

  protected seguirConectado(): void {
    this.actividad();
    this.dlgSesion()?.nativeElement.close();
  }

  private static leerCompacto(): boolean {
    try { return localStorage.getItem('sgdi.menu') === 'compacto'; } catch { return false; }
  }

  protected alternarCompacto(): void {
    this.menuCompacto.update((v) => !v);
    try { localStorage.setItem('sgdi.menu', this.menuCompacto() ? 'compacto' : 'amplio'); } catch { /* sin almacenamiento */ }
  }

  protected alternarMenu(): void {
    this.menuAbierto.set(!this.menuAbierto());
    if (this.menuAbierto()) setTimeout(() => this.host.nativeElement.querySelector<HTMLElement>('#menu a')?.focus());
  }

  protected alternarApariencia(): void {
    this.accesibilidad.set(!this.accesibilidad());
    if (this.accesibilidad()) setTimeout(() => this.host.nativeElement.querySelector<HTMLElement>('#pop-apariencia button')?.focus());
  }

  /** Escape cierra el menú móvil o el panel de apariencia y devuelve el foco a su botón. */
  protected escape(): void {
    if (this.menuAbierto()) {
      this.menuAbierto.set(false);
      this.btnMenu()?.nativeElement.focus();
    }
    if (this.accesibilidad()) {
      this.accesibilidad.set(false);
      this.btnApariencia()?.nativeElement.focus();
    }
  }

  protected cambiarTema(t: Tema): void {
    this.config.aplicarTema(t);
  }

  protected cambiarEscala(e: number): void {
    this.escala.set(e);
    // La escala multiplica el tamaño fluido de la raíz (styles.css), en lugar de fijarlo con un porcentaje.
    document.documentElement.style.setProperty('--escala', String(e));
    try { localStorage.setItem('sgdi.escala', String(e)); } catch { /* sin almacenamiento */ }
  }

  private tituloActual(): string {
    const url = this.router.url.split('?')[0];
    return this.sesion.menu().filter((o) => url === o.ruta || url.startsWith(o.ruta + '/') || url.startsWith(o.ruta + '?')).sort((a, b) => b.ruta.length - a.ruta.length)[0]?.titulo ?? (url.startsWith('/perfil') ? 'Mi perfil' : url.startsWith('/manual') ? 'Manual interactivo' : '');
  }
}
