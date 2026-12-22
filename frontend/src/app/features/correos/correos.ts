import { HttpClient, HttpParams } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { Pagina } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { Cajon, FechaPipe, HacePipe, Paginador, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { CorreosPortal } from './correos-portal';

export type EstadoEnvio = 'pendiente' | 'enviado' | 'confirmado' | 'error' | 'sin_correo';

export interface CorreoHistorial {
  id: string; creadoEn: string; tipo: string; categoria: string; categoriaNombre: string; color: string; titulo: string;
  usuarioId: string; persona: string; nombreUsuario: string; unidad: string | null; destino: string | null; estado: EstadoEnvio;
  intentos: number; error: string | null; enviadoEn: string | null; confirmadoEn: string | null; leida: boolean; leidaEn: string | null;
}
interface CorreoDetalle {
  correo: CorreoHistorial; mensaje: string | null; enlace: string | null; idCorreoExterno: string | null; proximoIntento: string | null;
  correoActual: string; personaActiva: boolean; personaRecibeCorreos: boolean;
}
interface Resumen {
  total: number; pendientes: number; enviados: number; confirmados: number; errores: number; sinCorreo: number; leidos: number;
  habilitado: boolean; configurado: boolean; servicio: string | null;
}
interface Opcion { valor: string; nombre: string; color: string | null; }
interface Opciones { categorias: Opcion[]; unidades: Opcion[]; tipos: Opcion[]; }

interface Filtros { desde: string; hasta: string; persona: string; usuarioId: string; unidadId: string; categoria: string; tipo: string; estado: string; leida: string; texto: string; }
const VACIOS: Filtros = { desde: '', hasta: '', persona: '', usuarioId: '', unidadId: '', categoria: '', tipo: '', estado: '', leida: '', texto: '' };

export const ESTADOS: Record<EstadoEnvio, { nombre: string; clase: string; icono: string; ayuda: string }> = {
  pendiente: { nombre: 'En cola', clase: 'aviso', icono: 'clock', ayuda: 'Esperando su turno para salir; se reintenta solo si falla.' },
  enviado: { nombre: 'Enviado', clase: 'info', icono: 'send', ayuda: 'El servicio de correo lo aceptó; falta que el servidor del destinatario confirme.' },
  confirmado: { nombre: 'Entregado', clase: 'ok', icono: 'circle-check', ayuda: 'El servidor de correo del destinatario lo recibió.' },
  error: { nombre: 'Con error', clase: 'error', icono: 'circle-x', ayuda: 'No se pudo enviar. El motivo aparece en el detalle.' },
  sin_correo: { nombre: 'Solo en SGDI', clase: '', icono: 'inbox', ayuda: 'Aviso en la campana del sistema, sin correo (la persona no lo recibe por correo).' },
};

function fechaLocal(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

@Component({
  selector: 'app-correos',
  imports: [FormsModule, RouterLink, Icono, Paginador, Cajon, Vacio, FechaPipe, HacePipe, CorreosPortal],
  templateUrl: './correos.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Correos {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly sesion = inject(SesionService);
  protected readonly estados = ESTADOS;
  protected readonly listaEstados = Object.entries(ESTADOS).map(([valor, e]) => ({ valor, ...e }));

  protected readonly filtros = signal<Filtros>({ ...VACIOS });
  protected readonly pagina = signal(1);
  protected readonly datos = signal<Pagina<CorreoHistorial> | null>(null);
  protected readonly resumen = signal<Resumen | null>(null);
  protected readonly opciones = signal<Opciones>({ categorias: [], unidades: [], tipos: [] });
  protected readonly cargando = signal(false);
  protected readonly exportando = signal(false);
  protected readonly masFiltros = signal(false);
  protected readonly detalle = signal<CorreoDetalle | null>(null);
  protected readonly abierto = signal(false);
  protected readonly reintentando = signal(false);
  protected readonly puedeReintentar = computed(() => this.sesion.tiene('parametros.gestionar'));
  protected readonly activos = computed(() => Object.values(this.filtros()).filter(Boolean).length);
  /** Persona fijada desde el detalle («ver todos los de esta persona»). */
  protected readonly personaFijada = signal('');
  /** Avisos a usuarios del sistema o correos a personas del portal ciudadano. */
  protected readonly vista = signal<'internos' | 'portal'>(inject(ActivatedRoute).snapshot.queryParamMap.get('vista') === 'portal' ? 'portal' : 'internos');

  protected readonly rango = computed(() => {
    const f = this.filtros();
    const hoy = fechaLocal(new Date());
    if (f.desde === hoy && f.hasta === hoy) return 'hoy';
    if (!f.hasta && f.desde === this.haceDias(6)) return '7';
    if (!f.hasta && f.desde === this.haceDias(29)) return '30';
    return f.desde || f.hasta ? 'otro' : 'todo';
  });

  protected readonly porcentajeEntregado = computed(() => {
    const r = this.resumen();
    if (!r?.total) return null;
    return Math.round((r.confirmados / r.total) * 100);
  });

  private espera: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    const q = inject(ActivatedRoute).snapshot.queryParamMap;
    const inicial = { ...VACIOS, desde: this.haceDias(6) };
    let desdeUrl = false;
    for (const k of Object.keys(VACIOS) as (keyof Filtros)[]) {
      const v = q.get(k);
      if (v !== null) { inicial[k] = v; desdeUrl = true; }
    }
    if (desdeUrl && !q.get('desde')) inicial.desde = '';
    this.filtros.set(inicial);
    firstValueFrom(this.http.get<Opciones>('/api/correo/historial/opciones')).then((o) => this.opciones.set(o)).catch(() => undefined);
    effect(() => {
      const f = this.filtros();
      this.pagina();
      clearTimeout(this.espera);
      this.espera = setTimeout(() => void this.cargar(), f.texto || f.persona ? 350 : 0);
    });
  }

  private haceDias(n: number): string {
    const d = new Date();
    d.setDate(d.getDate() - n);
    return fechaLocal(d);
  }

  protected filtro(k: keyof Filtros, v: string): void {
    this.filtros.update((f) => ({ ...f, [k]: v }));
    this.pagina.set(1);
  }

  protected periodo(p: 'hoy' | '7' | '30' | 'todo'): void {
    const hoy = fechaLocal(new Date());
    const [desde, hasta] = p === 'hoy' ? [hoy, hoy] : p === '7' ? [this.haceDias(6), ''] : p === '30' ? [this.haceDias(29), ''] : ['', ''];
    this.filtros.update((f) => ({ ...f, desde, hasta }));
    this.pagina.set(1);
  }

  protected limpiar(): void {
    this.filtros.set({ ...VACIOS });
    this.personaFijada.set('');
    this.pagina.set(1);
  }

  protected quitarPersona(): void {
    this.personaFijada.set('');
    this.filtro('usuarioId', '');
  }

  /** Muestra todo lo enviado a una persona (sin límite de fechas). */
  protected dePersona(c: CorreoHistorial): void {
    this.filtros.set({ ...VACIOS, usuarioId: c.usuarioId, estado: 'todos' });
    this.personaFijada.set(c.persona);
    this.pagina.set(1);
    this.cerrar();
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
      const p = this.params();
      const [datos, resumen] = await Promise.all([
        firstValueFrom(this.http.get<Pagina<CorreoHistorial>>('/api/correo/historial', { params: p.set('pagina', this.pagina()).set('tamano', 50) })),
        firstValueFrom(this.http.get<Resumen>('/api/correo/historial/resumen', { params: p })),
      ]);
      this.datos.set(datos);
      this.resumen.set(resumen);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.cargando.set(false);
    }
  }

  async abrir(c: CorreoHistorial): Promise<void> {
    this.detalle.set({ correo: c, mensaje: null, enlace: null, idCorreoExterno: null, proximoIntento: null, correoActual: c.destino ?? '', personaActiva: true, personaRecibeCorreos: true });
    this.abierto.set(true);
    try {
      this.detalle.set(await firstValueFrom(this.http.get<CorreoDetalle>(`/api/correo/historial/${c.id}`)));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected cerrar(): void {
    this.abierto.set(false);
  }

  async reintentar(c: CorreoHistorial): Promise<void> {
    this.reintentando.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/correo/historial/${c.id}/reintentar`, {}));
      this.avisos.ok('El correo volvió a la cola; sale en menos de un minuto.');
      await this.cargar();
      await this.abrir({ ...c, estado: 'pendiente', error: null });
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.reintentando.set(false);
    }
  }

  async exportar(excel = true): Promise<void> {
    this.exportando.set(true);
    try {
      const blob = await firstValueFrom(this.http.get('/api/correo/historial/exportar', { params: excel ? this.params().set('hoja', 'xlsx') : this.params(), responseType: 'blob' }));
      const url = URL.createObjectURL(blob);
      const a = Object.assign(document.createElement('a'), { href: url, download: `correos-${new Date().toISOString().slice(0, 19).replace(/[:T]/g, '')}.${excel ? 'xlsx' : 'csv'}` });
      a.click();
      URL.revokeObjectURL(url);
      this.avisos.info('Exportación descargada. La descarga quedó registrada en la bitácora.');
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.exportando.set(false);
    }
  }
}
