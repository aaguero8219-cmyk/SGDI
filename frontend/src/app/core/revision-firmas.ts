import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { VerificacionPdf } from './firma-digital';

/** Resultado de revisar las firmas de un archivo antes de subirlo. */
export interface RevisionFirmas {
  estado: 'sin_firma' | 'valida' | 'invalida' | 'no_verificable';
  mensaje: string;
  verificacion: VerificacionPdf | null;
}

/**
 * Revisa las firmas digitales del archivo con el servicio de validación (Ley 8454). Si trae una firma no válida
 * (o no se pudo comprobar) el sistema no deja subirlo; si no trae firma, la persona decide si lo acepta.
 */
export function revisarFirmas(http: HttpClient, archivo: File): Promise<RevisionFirmas> {
  const form = new FormData();
  form.append('archivo', archivo, archivo.name);
  return firstValueFrom(http.post<RevisionFirmas>('/api/documentos/revisar-firmas', form));
}

/** Indica si el resultado impide subir el archivo. */
export const rechazaArchivo = (r: RevisionFirmas): boolean => r.estado === 'invalida' || r.estado === 'no_verificable';
