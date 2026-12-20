import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { FuenteSel, OpcionSel } from '@shared/selector';

export type EstadoAcuerdo = 'Borrador' | 'PendienteFirmeza' | 'EnFirme' | 'PorIniciar' | 'EnProceso' | 'EnValidacion' | 'Cumplido' | 'Archivado' | 'Suspendido';
export type TipoAcuerdo = 'Ejecucion' | 'SeguimientoPeriodico' | 'Informativo' | 'TrasladoComision';
export type Semaforo = 'rojo' | 'ambar' | 'verde' | null;

export interface FilaAcuerdo {
  id: string; numero: string; organoId: string; organo: string; sesion: string; fechaSesion: string; articulo: string; titulo: string; tipo: TipoAcuerdo;
  tema: string | null; estado: EstadoAcuerdo; firme: boolean; avance: number; venceEn: string | null; venceOriginal: string | null; nivelAcceso: string;
  recordatorios: number; comunicadoEn: string | null; cumplidoEn: string | null; responsable: string | null; responsableId: string | null;
  unidad: string | null; unidadId: string | null; atrasado: boolean; diasAtraso: number; semaforo: Semaforo; acusado: boolean;
}

export interface Organo {
  id: string; codigo: string; nombre: string; descripcion: string | null; unidadSecretariaId: string | null; unidadSecretaria: string | null;
  plazoDiasDefecto: number; diasEscalamiento: number; serie: string | null; activo: boolean; miembros: number; soyMiembro: boolean; soySecretaria: boolean;
  firmezaAlFirmarActa: boolean; publicarEnPortal: boolean; integrantes: number; modalidadActa: 'TranscripcionLiteral' | 'ResumenFiel'; firmaSecretariaEnActa: boolean;
}

export interface Sesion {
  id: string; numero: string; tipo: 'Ordinaria' | 'Extraordinaria'; fecha: string; actaDocumentoId: string | null; actaAprobada: boolean; actaAprobadaEn: string | null;
  aprobadaEnSesionId: string | null; aprobadaEn: string | null; acuerdos: number; pendientesFirmeza: number;
}

export interface Tema { id: string; nombre: string; activo: boolean }

export const NOMBRE_ESTADO: Record<EstadoAcuerdo, string> = {
  Borrador: 'Borrador', PendienteFirmeza: 'Pendiente de firmeza', EnFirme: 'En firme', PorIniciar: 'Por iniciar', EnProceso: 'En proceso',
  EnValidacion: 'En validación', Cumplido: 'Cumplido', Archivado: 'Archivado', Suspendido: 'Suspendido',
};

export const NOMBRE_TIPO: Record<TipoAcuerdo, string> = {
  Ejecucion: 'De ejecución', SeguimientoPeriodico: 'Seguimiento periódico', Informativo: 'Informativo', TrasladoComision: 'Traslado a comisión',
};

export const TIPOS: TipoAcuerdo[] = ['Ejecucion', 'SeguimientoPeriodico', 'Informativo', 'TrasladoComision'];

/** El semáforo siempre lleva ícono y texto, nunca solo color. */
export const SEMAFORO: Record<'rojo' | 'ambar' | 'verde', { texto: string; icono: string }> = {
  rojo: { texto: 'Vencido', icono: 'triangle-alert' },
  ambar: { texto: 'Por vencer', icono: 'clock' },
  verde: { texto: 'En plazo', icono: 'circle-check' },
};

export const NIVELES = [
  { v: 'PUB', t: 'Público' }, { v: 'INT', t: 'Interno' }, { v: 'CON', t: 'Confidencial' }, { v: 'RES', t: 'Restringido' },
];

/** Personas de la institución, para elegir responsables y miembros. */
export function fuentePersonas(http: HttpClient): FuenteSel {
  return {
    minimo: 2,
    espera: 250,
    buscar: async (t) => (await firstValueFrom(http.get<{ tipo: string; id: string; nombre: string; detalle: string | null }[]>('/api/accesos/sujetos', { params: { texto: t } })))
      .filter((x) => x.tipo === 'Usuario')
      .map((x): OpcionSel => ({ id: x.id, etiqueta: x.nombre, detalle: x.detalle, icono: 'user' })),
  };
}

/** Documentos visibles para la persona (para vincular actas, evidencias y soportes). */
export function fuenteDocumentos(http: HttpClient): FuenteSel {
  return {
    minimo: 2,
    espera: 300,
    buscar: async (t) => (await firstValueFrom(http.get<{ elementos: { id: string; codigo: string; titulo: string; tipoDocumental: string }[] }>('/api/documentos',
      { params: { texto: t, pagina: 1, tamano: 15 } }))).elementos.map((d): OpcionSel => ({ id: d.id, etiqueta: d.titulo, codigo: d.codigo, detalle: d.tipoDocumental, icono: 'file-text' })),
  };
}

export function descargar(b: Blob, nombre: string): void {
  const url = URL.createObjectURL(b);
  const a = document.createElement('a');
  a.href = url; a.download = nombre; a.click();
  setTimeout(() => URL.revokeObjectURL(url), 5000);
}
