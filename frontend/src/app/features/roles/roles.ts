import { Pestanas } from '@shared/pestanas';
import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { Permiso, Rol } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { Icono } from '@shared/icono';

@Component({
  selector: 'app-roles',
  imports: [Pestanas, FormsModule, Icono],
  templateUrl: './roles.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Roles {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly sesion = inject(SesionService);

  protected readonly vista = signal<'roles' | 'matriz'>('roles');
  protected readonly roles = signal<Rol[]>([]);
  protected readonly permisos = signal<Permiso[]>([]);
  protected readonly seleccion = signal<Rol | null>(null);
  protected readonly marcados = signal<Set<string>>(new Set());
  protected readonly guardando = signal(false);
  protected readonly puedeGestionar = computed(() => this.sesion.tiene('roles.gestionar'));

  protected readonly modulos = computed(() => {
    const m = new Map<string, Permiso[]>();
    for (const p of this.permisos()) m.set(p.modulo, [...(m.get(p.modulo) ?? []), p]);
    return [...m.entries()].map(([modulo, lista]) => ({ modulo, lista }));
  });
  protected readonly cambios = computed(() => {
    const s = this.seleccion();
    if (!s) return false;
    const m = this.marcados();
    return m.size !== s.permisos.length || s.permisos.some((p) => !m.has(p));
  });
  protected readonly bloqueado = computed(() => {
    const s = this.seleccion();
    return !this.puedeGestionar() || !s || s.codigo === 'administrador' || this.sesion.usuario()?.roles.includes(s.codigo) === true;
  });

  protected readonly form = signal<{ id: string | null; codigo: string; nombre: string; descripcion: string; activo: boolean } | null>(null);
  protected readonly errores = signal<Record<string, string>>({});
  private readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');

  constructor() {
    void this.cargar();
  }

  async cargar(id?: string): Promise<void> {
    const [roles, permisos] = await Promise.all([
      firstValueFrom(this.http.get<Rol[]>('/api/roles')),
      firstValueFrom(this.http.get<Permiso[]>('/api/permisos')),
    ]);
    this.roles.set(roles);
    this.permisos.set(permisos);
    const elegir = roles.find((r) => r.id === (id ?? this.seleccion()?.id)) ?? roles[0] ?? null;
    if (elegir) this.elegir(elegir);
  }

  elegir(r: Rol): void {
    this.seleccion.set(r);
    this.marcados.set(new Set(r.permisos));
  }

  alternar(codigo: string, marcado: boolean): void {
    this.marcados.update((s) => {
      const n = new Set(s);
      if (marcado) n.add(codigo); else n.delete(codigo);
      return n;
    });
  }

  alternarModulo(lista: Permiso[], marcado: boolean): void {
    this.marcados.update((s) => {
      const n = new Set(s);
      for (const p of lista) if (marcado) n.add(p.codigo); else n.delete(p.codigo);
      return n;
    });
  }

  moduloCompleto(lista: Permiso[]): boolean {
    return lista.every((p) => this.marcados().has(p.codigo));
  }

  async guardarPermisos(): Promise<void> {
    const s = this.seleccion();
    if (!s) return;
    this.guardando.set(true);
    try {
      await firstValueFrom(this.http.put(`/api/roles/${s.id}/permisos`, [...this.marcados()]));
      this.avisos.ok(`Permisos de «${s.nombre}» actualizados. Aplican de inmediato a sus ${s.usuarios} usuarios.`);
      await this.cargar(s.id);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.guardando.set(false);
    }
  }

  nuevo(): void {
    this.errores.set({});
    this.form.set({ id: null, codigo: '', nombre: '', descripcion: '', activo: true });
    this.dlg()?.nativeElement.showModal();
  }

  editar(r: Rol): void {
    this.errores.set({});
    this.form.set({ id: r.id, codigo: r.codigo, nombre: r.nombre, descripcion: r.descripcion ?? '', activo: r.activo });
    this.dlg()?.nativeElement.showModal();
  }

  campo(k: 'codigo' | 'nombre' | 'descripcion' | 'activo', v: string | boolean): void {
    this.form.update((f) => (f ? { ...f, [k]: v } : f));
  }

  async guardarRol(): Promise<void> {
    const f = this.form();
    if (!f) return;
    this.errores.set({});
    const cuerpo = { codigo: f.codigo.trim(), nombre: f.nombre, descripcion: f.descripcion || null, activo: f.activo };
    try {
      let id = f.id;
      if (id) await firstValueFrom(this.http.put(`/api/roles/${id}`, cuerpo));
      else id = (await firstValueFrom(this.http.post<{ id: string }>('/api/roles', cuerpo))).id;
      this.dlg()?.nativeElement.close();
      this.avisos.ok(f.id ? 'Rol actualizado.' : 'Rol creado. Ahora asígnele permisos.');
      await this.cargar(id);
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
    }
  }

  async eliminar(r: Rol): Promise<void> {
    if (!confirm(`¿Eliminar el rol «${r.nombre}»?`)) return;
    try {
      await firstValueFrom(this.http.delete(`/api/roles/${r.id}`));
      this.avisos.ok('Rol eliminado.');
      this.seleccion.set(null);
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  tienePermiso(r: Rol, codigo: string): boolean {
    return r.permisos.includes(codigo);
  }
}
