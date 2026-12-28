import { HttpClient, HttpParams } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ConfiguracionService } from '@core/configuracion.service';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { InformeSegregacion, Pagina, ReglaSod, Rol, Sesion, Unidad, UsuarioDetalle, UsuarioLista } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { Cajon, FechaPipe, HacePipe, Paginador, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Selector } from '@shared/selector';
import { opcionDe } from '@core/fuentes';

import { preguntar } from '@shared/pregunta';
import { hoyLocal } from '@core/hoy';
/** Un certificado con que la persona ingresó con firma digital. */
interface CertificadoIngreso { serie: string; emisor: string | null; nombreCertificado: string | null; medio: string; veces: number; primeroEn: string; ultimoEn: string; }
interface Formulario {
  id: string | null;
  nombreUsuario: string;
  nombreCompleto: string;
  correo: string;
  cargo: string;
  identificacion: string;
  unidadId: string;
  unidadesAdicionales: string[];
  roles: Record<string, RolForm>;
}

/** Una fila de la carga masiva de cédulas, como la devuelve la API. */
interface FilaCarga { fila: number; usuario: string; nombre: string | null; identificacion: string | null; estado: 'aplicar' | 'aplicada' | 'sin_cambios' | 'error'; mensaje: string; }
interface ResultadoCarga { aplicado: boolean; resumen: { aplicables: number; sinCambios: number; errores: number }; filas: FilaCarga[]; }

interface RolForm { activo: boolean; vigenteHasta: string; justificacion: string; }

@Component({
  selector: 'app-usuarios',
  imports: [FormsModule, Icono, Paginador, Cajon, Vacio, FechaPipe, HacePipe, Selector],
  templateUrl: './usuarios.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Usuarios {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly sesion = inject(SesionService);
  private readonly config = inject(ConfiguracionService);

  protected readonly texto = signal('');
  protected readonly estado = signal<'' | 'true' | 'false'>('');
  protected readonly rolId = signal('');
  protected readonly unidadId = signal('');
  /** Solo cuentas sin identificación (no pueden ingresar ni firmar con firma digital). Llega como ?sinIdentificacion=1. */
  protected readonly sinIdentificacion = signal(inject(ActivatedRoute).snapshot.queryParamMap.get('sinIdentificacion') === '1');
  protected readonly pagina = signal(1);
  protected readonly tamano = computed(() => this.config.filasPorPagina());
  protected readonly datos = signal<Pagina<UsuarioLista> | null>(null);
  protected readonly cargando = signal(false);
  protected readonly roles = signal<Rol[]>([]);
  protected readonly unidades = signal<Unidad[]>([]);
  protected readonly optUnidades = computed(() => this.unidades().filter((u) => u.activa).map(opcionDe.unidad));
  /** Unidades adicionales posibles: todas las activas menos la principal elegida. */
  protected readonly optAdicionales = computed(() => this.optUnidades().filter((o) => o.id !== this.form()?.unidadId));

  protected readonly detalle = signal<UsuarioDetalle | null>(null);
  protected readonly sesionesUsuario = signal<Sesion[]>([]);
  protected readonly certificados = signal<CertificadoIngreso[]>([]);
  protected readonly form = signal<Formulario | null>(null);
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly guardando = signal(false);
  protected readonly temporal = signal<{ usuario: string; clave: string } | null>(null);
  private readonly dlgForm = viewChild<ElementRef<HTMLDialogElement>>('dlgForm');
  private readonly dlgClave = viewChild<ElementRef<HTMLDialogElement>>('dlgClave');
  private readonly dlgCarga = viewChild<ElementRef<HTMLDialogElement>>('dlgCarga');

  // Carga masiva de cédulas: texto pegado desde Excel (tabulado) o un CSV con «usuario o correo» e «identificación».
  protected readonly cargaTexto = signal('');
  protected readonly cargaResultado = signal<ResultadoCarga | null>(null);
  protected readonly cargaOcupada = signal(false);
  protected readonly filasCarga = computed(() => Usuarios.leerFilas(this.cargaTexto()));

  /** Separa por tabulador, punto y coma o coma; omite la fila de títulos y las vacías. */
  static leerFilas(texto: string): { usuario: string; identificacion: string }[] {
    const filas = texto.split(/\r?\n/).map((l) => l.trim()).filter((l) => l.length > 0).map((l) => {
      const partes = l.split(l.includes('\t') ? '\t' : l.includes(';') ? ';' : ',').map((p) => p.trim().replace(/^"(.*)"$/, '$1'));
      return { usuario: partes[0] ?? '', identificacion: partes.slice(1).join('') };
    });
    if (filas.length && !/\d/.test(filas[0].identificacion)) filas.shift();
    return filas;
  }

  protected abrirCarga(): void {
    this.cargaTexto.set('');
    this.cargaResultado.set(null);
    this.dlgCarga()?.nativeElement.showModal();
  }

  protected async leerArchivoCarga(ev: Event): Promise<void> {
    const archivo = (ev.target as HTMLInputElement).files?.[0];
    if (!archivo) return;
    if (archivo.size > 1_000_000) { this.avisos.error('El archivo es demasiado grande (máximo 1 MB).'); return; }
    this.cargaTexto.set(await archivo.text());
    this.cargaResultado.set(null);
  }

  protected async enviarCarga(aplicar: boolean): Promise<void> {
    const filas = this.filasCarga();
    if (!filas.length) { this.avisos.error('Pegue o cargue al menos una fila con el usuario (o correo) y la identificación.'); return; }
    this.cargaOcupada.set(true);
    try {
      const r = await firstValueFrom(this.http.post<ResultadoCarga>('/api/ingreso-firma/identificaciones', { filas, aplicar }));
      this.cargaResultado.set(r);
      if (r.aplicado) {
        this.avisos.ok(`Se registraron ${r.resumen.aplicables} identificación(es).`);
        void this.cargar();
      }
    } catch (e) {
      this.avisos.error(mensajeError(e, 'No se pudo revisar la carga.'));
    } finally {
      this.cargaOcupada.set(false);
    }
  }

  protected readonly puedeGestionar = computed(() => this.sesion.tiene('usuarios.gestionar'));
  protected readonly reglas = signal<ReglaSod[]>([]);
  /** Incompatibilidades (segregación de funciones) que producen los roles marcados en el formulario. */
  protected readonly conflictosForm = computed(() => {
    const f = this.form();
    if (!f) return [];
    const marcados = this.roles().filter((r) => f.roles[r.id]?.activo && r.codigo !== 'acceso_emergencia');
    const permisos = new Set(marcados.flatMap((r) => r.permisos));
    return this.reglas()
      .filter((g) => g.funcionA.some((p) => permisos.has(p)) && g.funcionB.some((p) => permisos.has(p)))
      .map((g) => ({ regla: g, roles: marcados.filter((r) => r.permisos.some((p) => g.funcionA.includes(p) || g.funcionB.includes(p))) }));
  });
  protected readonly hayCriticoForm = computed(() => this.conflictosForm().some((c) => c.regla.critica));
  /** Roles que deben llevar justificación: el acceso de emergencia y los que producen una incompatibilidad no crítica. */
  protected pideJustificacion(r: Rol): boolean {
    return r.codigo === 'acceso_emergencia' || this.conflictosForm().some((c) => !c.regla.critica && c.roles.some((x) => x.id === r.id));
  }
  protected readonly maxEmergencia = () => Usuarios.local(new Date(Date.now() + 72 * 3_600_000));
  private static local(d: Date): string {
    const z = new Date(d.getTime() - d.getTimezoneOffset() * 60_000);
    return z.toISOString().slice(0, 16);
  }
  protected readonly puedeRestablecer = computed(() => this.sesion.tiene('usuarios.restablecer'));
  protected readonly puedeRevocar = computed(() => this.sesion.tiene('sesiones.revocar'));
  protected readonly hoy = hoyLocal();

  private espera: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    void this.cargarCatalogos();
    // Recarga al cambiar filtros o página (el texto espera a que se deje de escribir).
    effect(() => {
      const filtros = [this.texto(), this.estado(), this.rolId(), this.unidadId(), this.pagina(), this.tamano(), this.sinIdentificacion()];
      clearTimeout(this.espera);
      this.espera = setTimeout(() => void this.cargar(), filtros[0] ? 300 : 0);
    });
  }

  protected filtrar(accion: () => void): void {
    accion();
    this.pagina.set(1);
  }

  private async cargarCatalogos(): Promise<void> {
    const [unidades, roles] = await Promise.all([
      firstValueFrom(this.http.get<Unidad[]>('/api/unidades')),
      this.sesion.tiene('roles.ver') ? firstValueFrom(this.http.get<Rol[]>('/api/roles')) : Promise.resolve([] as Rol[]),
      this.sesion.tiene('roles.ver') ? firstValueFrom(this.http.get<InformeSegregacion>('/api/roles/segregacion')).then((i) => this.reglas.set(i.reglas)) : Promise.resolve(),
    ]);
    this.unidades.set(unidades);
    this.roles.set(roles.filter((r) => r.activo));
  }

  async cargar(): Promise<void> {
    this.cargando.set(true);
    let p = new HttpParams().set('pagina', this.pagina()).set('tamano', this.tamano());
    if (this.texto().trim()) p = p.set('texto', this.texto().trim());
    if (this.estado()) p = p.set('activo', this.estado());
    if (this.rolId()) p = p.set('rolId', this.rolId());
    if (this.unidadId()) p = p.set('unidadId', this.unidadId());
    if (this.sinIdentificacion()) p = p.set('sinIdentificacion', true);
    try {
      this.datos.set(await firstValueFrom(this.http.get<Pagina<UsuarioLista>>('/api/usuarios', { params: p })));
    } finally {
      this.cargando.set(false);
    }
  }

  async abrir(u: UsuarioLista): Promise<void> {
    this.detalle.set(await firstValueFrom(this.http.get<UsuarioDetalle>(`/api/usuarios/${u.id}`)));
    this.certificados.set([]);
    const [sesiones, certificados] = await Promise.all([
      firstValueFrom(this.http.get<Sesion[]>(`/api/usuarios/${u.id}/sesiones`)),
      firstValueFrom(this.http.get<CertificadoIngreso[]>(`/api/ingreso-firma/certificados/${u.id}`)).catch(() => [] as CertificadoIngreso[]),
    ]);
    this.sesionesUsuario.set(sesiones);
    this.certificados.set(certificados);
  }

  nuevo(): void {
    this.errores.set({});
    this.form.set({ id: null, nombreUsuario: '', nombreCompleto: '', correo: '', cargo: '', identificacion: '', unidadId: '', unidadesAdicionales: [], roles: {} });
    this.dlgForm()?.nativeElement.showModal();
  }

  editar(d: UsuarioDetalle): void {
    this.errores.set({});
    const u = d.usuario;
    this.form.set({
      id: u.id, nombreUsuario: u.nombreUsuario, nombreCompleto: u.nombreCompleto, correo: u.correo, cargo: u.cargo ?? '', identificacion: u.identificacion ?? '', unidadId: u.unidadId ?? '',
      unidadesAdicionales: (u.unidadesAdicionales ?? []).map((x) => x.id),
      roles: Object.fromEntries(u.roles.map((r) => [r.rolId, {
        activo: true, justificacion: r.justificacion ?? '',
        vigenteHasta: !r.vigenteHasta ? '' : r.codigo === 'acceso_emergencia' ? Usuarios.local(new Date(r.vigenteHasta)) : r.vigenteHasta.slice(0, 10),
      }])),
    });
    this.dlgForm()?.nativeElement.showModal();
  }

  protected campo<K extends keyof Formulario>(k: K, v: Formulario[K]): void {
    this.form.update((f) => (f ? { ...f, [k]: v } : f));
  }

  protected rolMarcado(id: string): boolean {
    return !!this.form()?.roles[id]?.activo;
  }

  protected marcarRol(id: string, activo: boolean, vigenteHasta?: string): void {
    this.form.update((f) => {
      if (!f) return f;
      const actual = f.roles[id] ?? { activo: false, vigenteHasta: '', justificacion: '' };
      return { ...f, roles: { ...f.roles, [id]: { ...actual, activo, vigenteHasta: vigenteHasta ?? actual.vigenteHasta } } };
    });
  }

  protected justificar(id: string, justificacion: string): void {
    this.form.update((f) => (f && f.roles[id] ? { ...f, roles: { ...f.roles, [id]: { ...f.roles[id], justificacion } } } : f));
  }

  protected esPropio(id: string | null | undefined): boolean {
    return id === this.sesion.usuario()?.id;
  }

  async guardar(): Promise<void> {
    const f = this.form();
    if (!f) return;
    this.guardando.set(true);
    this.errores.set({});
    const roles = Object.entries(f.roles).filter(([, r]) => r.activo)
      .map(([rolId, r]) => ({
        rolId, justificacion: r.justificacion.trim() || null,
        vigenteHasta: !r.vigenteHasta ? null : new Date(r.vigenteHasta.includes('T') ? r.vigenteHasta : `${r.vigenteHasta}T23:59:59`).toISOString(),
      }));
    const datos = { nombreCompleto: f.nombreCompleto, correo: f.correo, cargo: f.cargo || null, unidadId: f.unidadId || null, identificacion: f.identificacion.trim() || null,
      unidadesAdicionales: f.unidadesAdicionales.filter((x) => x !== f.unidadId) };
    try {
      if (f.id) {
        await firstValueFrom(this.http.put(`/api/usuarios/${f.id}`, datos));
        if (!this.esPropio(f.id)) await firstValueFrom(this.http.put(`/api/usuarios/${f.id}/roles`, roles));
        this.avisos.ok('Usuario actualizado.');
      } else {
        const r = await firstValueFrom(this.http.post<{ id: string; contrasenaTemporal: string }>('/api/usuarios', { ...datos, nombreUsuario: f.nombreUsuario, roles }));
        this.temporal.set({ usuario: f.nombreUsuario.toLowerCase(), clave: r.contrasenaTemporal });
        this.dlgClave()?.nativeElement.showModal();
      }
      this.dlgForm()?.nativeElement.close();
      await this.cargar();
      if (f.id && this.detalle()) await this.abrir(this.detalle()!.usuario);
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
    } finally {
      this.guardando.set(false);
    }
  }

  async accion(u: UsuarioLista, que: 'activar' | 'desactivar' | 'desbloquear' | 'quitar-mfa' | 'revocar' | 'restablecer'): Promise<void> {
    const mensajes: Record<string, string> = {
      desactivar: `¿Desactivar a ${u.nombreCompleto}? Se cerrarán todas sus sesiones de inmediato.`,
      'quitar-mfa': `¿Quitar la verificación en dos pasos de ${u.nombreCompleto}? Úselo solo si perdió su teléfono.`,
      revocar: `¿Cerrar todas las sesiones abiertas de ${u.nombreCompleto}?`,
      restablecer: `¿Restablecer la contraseña de ${u.nombreCompleto}? Se generará una temporal y se cerrarán sus sesiones.`,
    };
    if (mensajes[que] && !await preguntar(mensajes[que])) return;
    try {
      if (que === 'restablecer') {
        const r = await firstValueFrom(this.http.post<{ contrasena: string }>(`/api/usuarios/${u.id}/restablecer`, {}));
        this.temporal.set({ usuario: u.nombreUsuario, clave: r.contrasena });
        this.dlgClave()?.nativeElement.showModal();
      } else {
        await firstValueFrom(this.http.post(`/api/usuarios/${u.id}/${que === 'revocar' ? 'sesiones/revocar' : que}`, {}));
        this.avisos.ok('Listo. El cambio quedó registrado en la bitácora.');
      }
      await this.cargar();
      await this.abrir(u);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  async copiarClave(): Promise<void> {
    await navigator.clipboard.writeText(this.temporal()?.clave ?? '');
    this.avisos.info('Contraseña copiada. Entréguela por un canal seguro.');
  }

  cerrarClave(): void {
    this.temporal.set(null);
    this.dlgClave()?.nativeElement.close();
  }
}
