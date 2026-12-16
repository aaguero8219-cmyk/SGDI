import { HttpClient, HttpParams } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { Evento, Pagina, ResumenBitacora, Verificacion } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { Cajon, FechaPipe, HacePipe, Paginador, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';

interface Filtros { desde: string; hasta: string; categoria: string; resultado: string; severidad: string; usuario: string; texto: string; entidadTipo: string; entidadId: string; correlacion: string; sesionId: string; }
const VACIOS: Filtros = { desde: '', hasta: '', categoria: '', resultado: '', severidad: '', usuario: '', texto: '', entidadTipo: '', entidadId: '', correlacion: '', sesionId: '' };

const NOMBRES_CATEGORIA: Record<string, string> = {
  autenticacion: 'Autenticación', acceso: 'Acceso', datos: 'Datos', seguridad: 'Seguridad', configuracion: 'Configuración', auditoria: 'Auditoría', sistema: 'Sistema',
};

@Component({
  selector: 'app-bitacora',
  imports: [FormsModule, Icono, Paginador, Cajon, Vacio, FechaPipe, HacePipe],
  templateUrl: './bitacora.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Bitacora {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly sesion = inject(SesionService);

  protected readonly filtros = signal<Filtros>({ ...VACIOS });
  protected readonly pagina = signal(1);
  protected readonly datos = signal<Pagina<Evento> | null>(null);
  protected readonly resumen = signal<ResumenBitacora | null>(null);
  protected readonly categorias = signal<string[]>([]);
  protected readonly cargando = signal(false);
  protected readonly seleccion = signal<Evento | null>(null);
  protected readonly verificacion = signal<Verificacion | null>(null);
  protected readonly verificando = signal(false);
  protected readonly exportando = signal(false);
  protected readonly masFiltros = signal(false);
  protected readonly nombreCategoria = (c: string) => NOMBRES_CATEGORIA[c] ?? c;

  protected readonly activos = computed(() => Object.values(this.filtros()).filter(Boolean).length);
  /** Siempre 24 barras (una por hora), aunque haya horas sin eventos. */
  protected readonly horas = computed(() => {
    const datos = new Map((this.resumen()?.porHora ?? []).map((h) => [new Date(h.hora).getTime(), h]));
    const base = new Date();
    base.setMinutes(0, 0, 0);
    return Array.from({ length: 24 }, (_, i) => {
      const t = base.getTime() - (23 - i) * 3_600_000;
      const h = datos.get(t);
      return { hora: new Date(t).toISOString(), total: h?.total ?? 0, denegados: h?.denegados ?? 0 };
    });
  });
  protected readonly maxHora = computed(() => Math.max(1, ...this.horas().map((h) => h.total)));
  protected readonly cambios = computed(() => {
    const e = this.seleccion();
    if (!e) return [];
    const antes = this.json(e.antes) ?? {}, despues = this.json(e.despues) ?? {};
    return [...new Set([...Object.keys(antes), ...Object.keys(despues)])].map((campo) => ({ campo, antes: antes[campo], despues: despues[campo] }));
  });

  private espera: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    const q = inject(ActivatedRoute).snapshot.queryParamMap;
    const inicial = { ...VACIOS };
    for (const k of Object.keys(VACIOS) as (keyof Filtros)[]) inicial[k] = q.get(k) ?? '';
    this.filtros.set(inicial);
    void this.cargarResumen();
    firstValueFrom(this.http.get<string[]>('/api/bitacora/categorias')).then((c) => this.categorias.set(c)).catch(() => undefined);
    effect(() => {
      const f = this.filtros();
      this.pagina();
      clearTimeout(this.espera);
      this.espera = setTimeout(() => void this.cargar(), f.texto || f.usuario ? 350 : 0);
    });
  }

  protected filtro(k: keyof Filtros, v: string): void {
    this.filtros.update((f) => ({ ...f, [k]: v }));
    this.pagina.set(1);
  }

  protected limpiar(): void {
    this.filtros.set({ ...VACIOS });
    this.pagina.set(1);
  }

  /** Aplica un filtro desde el detalle (misma sesión, misma entidad…) y cierra el panel. */
  protected seguir(k: keyof Filtros, v: string | null): void {
    if (!v) return;
    this.filtros.set({ ...VACIOS, [k]: v });
    this.pagina.set(1);
    this.seleccion.set(null);
  }

  private params(): HttpParams {
    let p = new HttpParams();
    for (const [k, v] of Object.entries(this.filtros())) {
      if (!v) continue;
      p = p.set(k, k === 'desde' ? new Date(`${v}T00:00:00`).toISOString() : k === 'hasta' ? new Date(`${v}T23:59:59.999`).toISOString() : v);
    }
    return p;
  }

  async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      this.datos.set(await firstValueFrom(this.http.get<Pagina<Evento>>('/api/bitacora', { params: this.params().set('pagina', this.pagina()).set('tamano', 50) })));
    } finally {
      this.cargando.set(false);
    }
  }

  async cargarResumen(): Promise<void> {
    this.resumen.set(await firstValueFrom(this.http.get<ResumenBitacora>('/api/bitacora/resumen')));
  }

  async verificar(): Promise<void> {
    this.verificando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<Verificacion>('/api/bitacora/verificar', {}));
      this.verificacion.set(r);
      if (r.integra) this.avisos.ok(`Cadena íntegra: ${r.eventosVerificados.toLocaleString('es-CR')} eventos verificados.`);
      else this.avisos.error(`¡Cadena rota en la secuencia ${r.primeraSecuenciaRota}! ${r.motivo}`);
      await Promise.all([this.cargarResumen(), this.cargar()]);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.verificando.set(false);
    }
  }

  async exportar(excel = true): Promise<void> {
    this.exportando.set(true);
    try {
      const blob = await firstValueFrom(this.http.get('/api/bitacora/exportar', { params: excel ? this.params().set('hoja', 'xlsx') : this.params(), responseType: 'blob' }));
      const url = URL.createObjectURL(blob);
      const a = Object.assign(document.createElement('a'), { href: url, download: `bitacora-${new Date().toISOString().slice(0, 19).replace(/[:T]/g, '')}.${excel ? 'xlsx' : 'csv'}` });
      a.click();
      URL.revokeObjectURL(url);
      this.avisos.info('Exportación descargada. La descarga quedó registrada en la bitácora.');
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.exportando.set(false);
    }
  }

  protected json(v: string | null): Record<string, unknown> | null {
    if (!v) return null;
    try { return JSON.parse(v) as Record<string, unknown>; } catch { return null; }
  }

  protected texto(v: unknown): string {
    if (v === undefined) return '—';
    if (v === null) return 'vacío';
    return typeof v === 'object' ? JSON.stringify(v) : String(v);
  }

  protected bonito(v: string | null): string {
    const j = this.json(v);
    return j ? JSON.stringify(j, null, 2) : (v ?? '');
  }

  protected claseResultado(e: Evento): string {
    return e.resultado === 'Exito' ? 'ok' : e.resultado === 'Denegado' ? 'error' : 'aviso';
  }

  protected altura(n: number): number {
    return Math.round((n / this.maxHora()) * 100);
  }
}
