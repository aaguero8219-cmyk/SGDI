/** Firma digital certificada (PAdES B-LTA con el agente de escritorio) e ingreso con firma digital. */
/** Firma con RÚBRICA: el trámite en el portal de firma y el resultado en el SGDI. */
export interface FirmaRubrica {
  id: string; documentoId: string; versionNumero: number; codigo: string | null;
  estado: 'Pendiente' | 'Completada' | 'Rechazada' | 'Cancelada' | 'Vencida' | 'Error'; calidad: string; versionResultado: number | null;
  detalle: string | null; creadoEn: string; resueltaEn: string | null; urlFirma: string | null;
}

export interface SesionFirmaCreada { id: string; codigo: string; enlace: string; venceEn: string; }
export interface EstadoSesionFirma { estado: 'Pendiente' | 'Preparada' | 'Completada' | 'Fallida' | 'Cancelada' | 'Consumida' | 'Vencida'; error: string | null; versionResultado?: number | null; venceEn?: string; }
export interface FirmaCertificada {
  id: string; versionFirmada: number; versionResultado: number; calidad: string; nombreCertificado: string; identificacion: string; emisorCertificado: string;
  certificadoVence: string; nivel: string; firmadoEn: string; indicacion: string; firmante: string | null;
}
export interface SelloTiempo { tipo: string | null; fecha: string | null; tsa: string | null; vence: string | null; }
export interface FirmaVerificada {
  resultado: 'Válida' | 'No válida' | 'Indeterminada'; explicacion: string; firmante: string | null; identificacion: string | null; fechaFirma: string | null;
  nivel: string | null; nivelExplicado: string | null; certificadoVence: string | null; detalles: string[]; sellos: SelloTiempo[]; usoFirmaCorrecto: boolean;
}
export interface VerificacionPdf { firmas: number; resultadoGeneral: string; detalle: FirmaVerificada[]; ultimoSello: SelloTiempo | null; aviso: string; }

export const CLASE_RESULTADO: Record<string, string> = { 'Válida': 'ok', 'No válida': 'error', 'Indeterminada': 'aviso', 'Sin firmas': '' };
export const ICONO_RESULTADO: Record<string, string> = { 'Válida': 'shield-check', 'No válida': 'shield-alert', 'Indeterminada': 'circle-alert', 'Sin firmas': 'file-text' };
