import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { pedirTexto, preguntar } from '@shared/pregunta';

/** Modelo personal: un documento guardado con un nombre para empezar desde él. */
export interface ModeloPersonal { id: string; nombre: string; borradorId: string; tipoDocumental: string; asunto: string | null; }

/**
 * «Usar como base»: crea un borrador nuevo con el tipo, la plantilla, los destinatarios, los datos y el cuerpo de otro
 * borrador o de un documento emitido desde la redacción, y lo abre para ajustarlo.
 */
@Injectable({ providedIn: 'root' })
export class UsarComoBase {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly avisos = inject(NotificacionesService);
  private ocupado = false;
  /** Modelos personales de quien redacta (se cargan al pedirlos). */
  readonly modelos = signal<ModeloPersonal[]>([]);

  async cargarModelos(): Promise<void> {
    this.modelos.set(await firstValueFrom(this.http.get<ModeloPersonal[]>('/api/borradores/modelos')).catch(() => this.modelos()));
  }

  /** Pide un nombre y guarda el borrador (o la redacción del documento) como modelo personal. */
  async guardarModelo(origen: { borradorId: string } | { documentoId: string }, sugerido: string): Promise<void> {
    const nombre = await pedirTexto('Aparecerá primero al pulsar «Nuevo documento»: se abre un borrador con el mismo tipo, destinatarios, datos y cuerpo.',
      { etiqueta: 'Nombre del modelo', valor: sugerido.slice(0, 120), minimo: 3, maximo: 120, ayuda: 'Ej.: Informe mensual a Finanzas. Con un nombre que ya usa, lo reemplaza.' },
      { titulo: 'Guardar como modelo personal', aceptar: 'Guardar modelo' });
    if (!nombre) return;
    try {
      const r = await firstValueFrom(this.http.post<{ reemplazado: boolean }>('/api/borradores/modelos', { nombre, ...origen }));
      this.avisos.ok(r.reemplazado ? `Modelo «${nombre}» actualizado.` : `Modelo «${nombre}» guardado: lo verá en «Nuevo documento».`);
      void this.cargarModelos();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  async quitarModelo(m: ModeloPersonal): Promise<void> {
    if (!(await preguntar(`¿Quitar el modelo «${m.nombre}»? El documento de origen no cambia.`, { aceptar: 'Quitar' }))) return;
    try {
      await firstValueFrom(this.http.delete(`/api/borradores/modelos/${m.id}`));
      this.modelos.update((l) => l.filter((x) => x.id !== m.id));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  async crear(origen: { borradorId: string } | { documentoId: string }): Promise<void> {
    if (this.ocupado) return;
    this.ocupado = true;
    try {
      const r = await firstValueFrom(this.http.post<{ id: string }>('/api/borradores/copia', origen));
      this.avisos.ok('Borrador nuevo listo: ajuste lo que cambie (fecha, datos, destinatarios) y envíelo.');
      // Desde otro borrador la ruta es la misma (/redactar/:id): se pasa por la lista para que la pantalla se arme de nuevo.
      if (this.router.url.startsWith('/redactar/')) await this.router.navigateByUrl('/redactar', { skipLocationChange: true });
      await this.router.navigate(['/redactar', r.id]);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.ocupado = false;
    }
  }
}
