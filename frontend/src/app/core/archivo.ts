import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { DisposicionFinal, EstadoExpediente, FaseArchivo } from './documentos';

export type TipoNodo = 'Seccion' | 'Serie' | 'Subserie';
export type TipoActa = 'Transferencia' | 'Conservacion' | 'Eliminacion';
export type EstadoActa = 'PorAprobar' | 'Aprobada' | 'Rechazada' | 'Ejecutada';
export type TipoPrestamo = 'Digital' | 'Fisico';
export type EstadoPrestamo = 'Solicitado' | 'Aprobado' | 'Rechazado' | 'Entregado' | 'Devuelto' | 'Cancelado';
export type TipoDistribucion = 'Tramite' | 'Copia';
export type EstadoDistribucion = 'Pendiente' | 'Recibida' | 'Atendida' | 'Devuelta';

export interface Nodo {
  id: string; codigo: string; nombre: string; descripcion: string | null; tipo: TipoNodo; padreId: string | null; unidadId: string | null; unidad: string | null;
  plazoGestionAnios: number; plazoCentralAnios: number; disposicion: DisposicionFinal; nivelAccesoSugerido: string; justificacion: string | null;
  orden: number; activo: boolean; expedientes: number;
  productores?: string[] | null;
  datosPersonales?: DatosPersonales; declaratoriaValor?: boolean; declaratoriaNumero?: string | null; declaratoriaFecha?: string | null; declaratoriaObservacion?: string | null;
  eventoRetencion?: string | null;
}
export type DatosPersonales = 'Ninguno' | 'Personales' | 'Sensibles';
export const NOMBRE_DATOS_PERSONALES: Record<DatosPersonales, string> = { Ninguno: 'No contiene', Personales: 'Datos personales', Sensibles: 'Datos sensibles' };
/** Valoración y transparencia de un documento o expediente (declaratoria, datos personales, origen de una versión pública). */
export interface Valoracion {
  declaratoriaValor: boolean; declaratoriaNumero: string | null; declaratoriaFecha: string | null; serieDeclarada: boolean; serieDeclaratoria: string | null;
  datosPersonales: DatosPersonales; origenId: string | null; origen: string | null; versionOrigen: number | null; fundamento: string | null; marcas: number | null;
  versionesPublicas: number;
}
export interface OpcionSerie { codigo: string; nombre: string; tipo: TipoNodo; ruta: string; nivelAccesoSugerido: string; }

export interface ExpedienteRetencion {
  id: string; codigo: string; titulo: string; serie: string | null; nombreSerie: string | null; nivelAcceso: string; unidad: string | null; fase: FaseArchivo;
  estado: EstadoExpediente; cerradoEn: string | null; transferidoEn: string | null; vence: string | null; disposicion: DisposicionFinal | null;
  acciones: TipoActa[]; bloqueoLegal: boolean; motivoBloqueo: string | null; actaEnCurso: string | null; clase?: 'Expediente' | 'Documento';
}
export interface ResumenRetencion {
  gestion: number; central: number; historico: number; eliminados: number; porTransferir: number; porDisponer: number; proximosNoventaDias: number;
  bloqueados: number; sinSerie: number; actasPorAprobar: number; actasPorEjecutar: number;
}
export interface ActaLista {
  id: string; codigo: string; tipo: TipoActa; estado: EstadoActa; justificacion: string; creador: string | null; creadoEn: string; aprobador: string | null;
  aprobadoEn: string | null; ejecutadoEn: string | null; expedientes: number;
}
export interface ActaDetalle {
  id: string; codigo: string; tipo: TipoActa; estado: EstadoActa; justificacion: string; creador: string | null; creadoPor: string; creadoEn: string;
  aprobador: string | null; aprobadoEn: string | null; motivoRechazo: string | null; ejecutor: string | null; ejecutadoEn: string | null;
  expedientes: { expedienteId: string; codigo: string; titulo: string; documentos: number; versiones: number; bytes: number; productor?: string | null }[];
  documentos: { documentoId: string; codigo: string; titulo: string; versiones: number; bytes: number; productor?: string | null }[];
  acuerdo?: string | null; receptor?: string | null; recibidoEn?: string | null; observacionesRecepcion?: string | null;
  avalEntidad?: string | null; avalNumero?: string | null; avalFecha?: string | null; avalDocumentoId?: string | null; avalDocumento?: string | null; avalRegistradoEn?: string | null;
}
export interface Prestamo {
  id: string; codigo: string; expedienteId: string; expediente: string; tituloExpediente: string | null; nivelAcceso: string; solicitanteId: string;
  solicitante: string | null; unidadSolicitante: string | null; tipo: TipoPrestamo; motivo: string; dias: number; estado: EstadoPrestamo; vencido: boolean;
  gestor: string | null; aprobadoEn: string | null; venceEn: string | null; entregadoEn: string | null; devueltoEn: string | null; observaciones: string | null; creadoEn: string;
}
export interface ExpedienteParaPrestamo { id: string; codigo: string; titulo: string | null; nivelAcceso: string; fase: FaseArchivo; visible: boolean; }
export interface Distribucion {
  id: string; documentoId: string; documento: string; tituloDocumento: string | null; remitente: string | null; nivelAcceso: string; unidadDestinoId: string;
  unidadDestino: string | null; usuarioDestinoId: string | null; usuarioDestino: string | null; tipo: TipoDistribucion; instruccion: string | null;
  fechaLimite: string | null; estado: EstadoDistribucion; vencida: boolean; enviadoPor: string | null; atendidoPor: string | null; recibidoEn: string | null;
  atendidoEn: string | null; respuesta: string | null; creadoEn: string; asignacion?: boolean;
  /** Titular a quien la persona suple, si la ve por una suplencia. */
  suplencia?: string | null;
}
export interface Destinatario { id: string; nombre: string; cargo: string | null; unidadId: string | null; }
export interface ResumenBandeja { pendientes: number; recibidas: number; vencidas: number; porVencer: number; asignadas?: number; }
export interface FuncionarioUnidad { id: string; nombre: string; cargo: string | null; restringidos: boolean; abiertos?: number; vencidos?: number; }
export interface CorrespondenciaUnidad {
  unidadId: string; unidad: string | null; llega: boolean; propia: boolean; puedeAsignar: boolean;
  acuse: { usuario: string | null; fecha: string } | null; asignaciones: Distribucion[]; funcionarios: FuncionarioUnidad[];
  /** Titular cuya jefatura se ejerce por suplencia. */
  suplencia?: string | null;
}
export interface Recepcion {
  id: string; codigo: string; titulo: string; remitente: string | null; canalRecepcion: string | null; nivelAcceso: string; fechaDocumento: string | null;
  creadoEn: string; distribuciones: number; pendientes: number; tipoDocumental?: string | null;
}

export const NOMBRE_FASE: Record<FaseArchivo, string> = { Gestion: 'Archivo de gestión', Central: 'Archivo central', Historico: 'Archivo histórico', Eliminado: 'Eliminado' };
export const NOMBRE_DISPOSICION: Record<DisposicionFinal, string> = { Conservacion: 'Conservación total', Eliminacion: 'Eliminación', Seleccion: 'Selección (muestreo)' };
export const NOMBRE_ACTA: Record<TipoActa, string> = { Transferencia: 'Transferencia al central', Conservacion: 'Conservación permanente', Eliminacion: 'Eliminación' };
export const NOMBRE_ESTADO_ACTA: Record<EstadoActa, string> = { PorAprobar: 'Por aprobar', Aprobada: 'Aprobada', Rechazada: 'Rechazada', Ejecutada: 'Ejecutada' };
export const NOMBRE_TIPO_NODO: Record<TipoNodo, string> = { Seccion: 'Sección', Serie: 'Serie', Subserie: 'Subserie' };
export const NOMBRE_ESTADO_PRESTAMO: Record<EstadoPrestamo, string> = {
  Solicitado: 'Solicitado', Aprobado: 'Aprobado', Rechazado: 'Rechazado', Entregado: 'Entregado', Devuelto: 'Devuelto', Cancelado: 'Cancelado',
};

/** Clase de pastilla según la fase del expediente. */
export function clasePastillaFase(f: FaseArchivo): string {
  return f === 'Gestion' ? 'info' : f === 'Central' ? 'oro' : f === 'Historico' ? 'ok' : 'error';
}

/** Series y subseries activas del cuadro de clasificación (caché por sesión de página). */
@Injectable({ providedIn: 'root' })
export class SeriesService {
  private readonly http = inject(HttpClient);
  private cache: Promise<OpcionSerie[]> | null = null;

  lista(): Promise<OpcionSerie[]> {
    this.cache ??= firstValueFrom(this.http.get<OpcionSerie[]>('/api/clasificacion/series')).catch((e) => { this.cache = null; throw e; });
    return this.cache;
  }

  invalidar(): void {
    this.cache = null;
  }
}

export type TipoUbicacion = 'Edificio' | 'Deposito' | 'Estante' | 'Caja' | 'Otro';
export const NOMBRE_TIPO_UBICACION: Record<TipoUbicacion, string> = { Edificio: 'Edificio', Deposito: 'Depósito', Estante: 'Estante', Caja: 'Caja', Otro: 'Otro' };
export interface UbicacionFisica {
  id: string; codigo: string; nombre: string; tipo: TipoUbicacion; padreId: string | null; capacidad: number | null; observaciones: string | null;
  activa: boolean; expedientes: number; ruta: string;
}
export interface ExpedienteFisico { id: string; codigo: string; titulo: string | null; nivelAcceso: string; fase: string; prestadoA: string | null; }
export interface MovimientoFisico { id: string; desde: string | null; hacia: string | null; motivo: string; acta: string | null; folios: number | null; usuario: string | null; creadoEn: string; }

/** Descarga un archivo del API con la sesión (informes, adjuntos). */
export async function bajarArchivo(http: import('@angular/common/http').HttpClient, url: string, nombre: string): Promise<void> {
  const { firstValueFrom } = await import('rxjs');
  const r = await firstValueFrom(http.get(url, { responseType: 'blob', observe: 'response' }));
  const cd = r.headers.get('content-disposition') ?? '';
  const m = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(cd);
  const a = document.createElement('a');
  a.href = URL.createObjectURL(r.body!);
  a.download = m ? decodeURIComponent(m[1]!) : nombre;
  a.click();
  setTimeout(() => URL.revokeObjectURL(a.href), 1000);
}

/** Abre un PDF en otra pestaña para imprimirlo (o lo descarga si el navegador bloquea la ventana). */
export function abrirPdf(blob: Blob, nombre: string): void {
  const url = URL.createObjectURL(blob);
  // Sin «noopener»: con él window.open devuelve null y no se sabría si se bloqueó la ventana.
  const v = window.open(url, '_blank');
  if (v) v.opener = null;
  else Object.assign(document.createElement('a'), { href: url, download: nombre }).click();
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}
