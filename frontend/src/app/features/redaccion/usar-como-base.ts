import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';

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
