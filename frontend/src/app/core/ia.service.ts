import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export interface EstadoIa { configurado: boolean; busquedaSemantica: boolean; niveles: string[]; indexados: number; expedientesIndexados?: number; pasajes?: number; }
export interface SugerenciaIa {
  titulo: string | null; asunto: string | null; tipoDocumental: string | null; serie: string | null; palabrasClave: string | null; remitente: string | null;
  destinatario: string | null; fechaDocumento: string | null; justificacion: string | null;
  numeroRemitente?: string | null; unidadesDestino?: string[] | null;
  /** Campos propios del tipo documental extraídos del documento (ya validados), por clave. */
  metadatos?: Record<string, string> | null;
  /** Expedientes abiertos donde probablemente va el documento (hasta 3), con el porqué. */
  expedientes?: { id: string; codigo: string; titulo: string; motivo: string }[] | null;
}
export interface ResumenIa { resumen: string; puntos: string[]; fechas: string[]; modelo: string; generadoEn: string; }

/** Estado de la IA (Azure OpenAI): si está configurada y qué niveles de acceso puede procesar. */
@Injectable({ providedIn: 'root' })
export class IaService {
  private readonly http = inject(HttpClient);
  private pendiente: Promise<EstadoIa> | null = null;
  readonly estado = signal<EstadoIa | null>(null);

  cargar(): Promise<EstadoIa> {
    this.pendiente ??= firstValueFrom(this.http.get<EstadoIa>('/api/ia/estado')).then((e) => { this.estado.set(e); return e; },
      () => { const e = { configurado: false, busquedaSemantica: false, niveles: [], indexados: 0 }; this.estado.set(e); return e; });
    return this.pendiente;
  }

  permite(nivel: string): boolean {
    const e = this.estado();
    return !!e?.configurado && e.niveles.includes(nivel);
  }
}
