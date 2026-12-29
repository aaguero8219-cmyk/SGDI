import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ElementoCatalogo } from './modelos';
import type { Valoracion } from './archivo';

export type EstadoExpediente = 'Abierto' | 'Cerrado';
export type EstadoDocumento = 'Registrado' | 'Anulado' | 'Eliminado';
export type FaseArchivo = 'Gestion' | 'Central' | 'Historico' | 'Eliminado';
export type DisposicionFinal = 'Conservacion' | 'Eliminacion' | 'Seleccion';

export interface ExpedienteLista {
  id: string; codigo: string; titulo: string; serie: string | null; nivelAcceso: string; unidad: string | null; responsable: string | null;
  estado: EstadoExpediente; documentos: number; creadoEn: string; cerradoEn: string | null; fase: FaseArchivo; bloqueoLegal: boolean;
  areaProductora?: string | null; procesoProductor?: string | null;
}
export interface DocumentoLista {
  id: string; codigo: string; titulo: string; tipoDocumental: string; nivelAcceso: string; estado: EstadoDocumento; remitente: string | null;
  destinatario: string | null; fechaDocumento: string | null; expediente: string | null; expedienteId: string | null; unidad: string | null;
  versiones: number; creadoEn: string; folio?: number | null; areaProductora?: string | null; procesoProductor?: string | null;
  numeroOficial?: string | null;
  /** Le falta algún dato obligatorio (tipo, productor, unidad destino, correspondencia o De/Para). */
  datosCompletos?: boolean; esCorrespondencia?: boolean | null;
}
export interface ExpedienteDetalle {
  id: string; codigo: string; titulo: string; descripcion: string | null; serie: string | null; nivelAcceso: string; unidadId: string | null;
  unidad: string | null; responsableId: string | null; responsable: string | null; estado: EstadoExpediente; creadoEn: string; cerradoEn: string | null;
  fase: FaseArchivo; transferidoEn: string | null; bloqueoLegal: boolean; motivoBloqueo: string | null; nombreSerie: string | null; porPrestamo: boolean;
  retencion: { plazoGestionAnios: number; plazoCentralAnios: number; disposicion: DisposicionFinal; venceGestion: string | null; venceCentral: string | null;
    evento?: string | null; fechaEvento?: string | null; eventoNota?: string | null; esperaEvento?: boolean } | null;
  documentos: DocumentoLista[];
  tieneFisico: boolean; ubicacion: string | null; ubicacionId?: string | null; prestadoA: string | null; indiceDocumentoId: string | null;
  areaProductoraId?: string | null; areaProductora?: string | null; procesoProductorId?: string | null; procesoProductor?: string | null;
  areasProductorasAdicionales?: string[] | null;
  valoracion?: Valoracion | null;
  miNivel: 'Ninguno' | 'Ver' | 'Descargar' | 'Editar' | 'Administrar';
  enteExternoId?: string | null; enteExterno?: string | null;
}
export interface VersionDocumento {
  numero: number; nombreArchivo: string; tipoContenido: string; tamano: number; huellaSha256: string; proveedor: string; kekId: string;
  algoritmo: string; comentario: string | null; creadoPor: string | null; creadoEn: string; destruidaEn: string | null; paginas?: number | null;
}
export interface DocumentoDetalle {
  id: string; codigo: string; titulo: string; asunto: string | null; tipoDocumental: string; nivelAcceso: string; soporte: string;
  canalRecepcion: string | null; remitente: string | null; destinatario: string | null; fechaDocumento: string | null; palabrasClave: string | null;
  expedienteId: string | null; expediente: string | null; unidadId: string | null; unidad: string | null; estado: EstadoDocumento;
  folio: number | null; serie: string | null; fase: string; bloqueoLegal: boolean; motivoBloqueo: string | null;
  motivoAnulacion: string | null; creadoPor: string | null; creadoEn: string; versiones: VersionDocumento[];
  numeroOficial?: string | null; numeroRemitente?: string | null;
  /** Emitido desde la redacción: se puede usar como base de uno nuevo. */
  redactado?: boolean;
  miNivel: 'Ninguno' | 'Ver' | 'Descargar' | 'Editar' | 'Administrar'; heredaPermisos: boolean;
  areaProductoraId?: string | null; areaProductora?: string | null; procesoProductorId?: string | null; procesoProductor?: string | null;
  areasProductorasAdicionales?: string[] | null;
  valoracion?: Valoracion | null;
  /** Unidades asociadas a un documento redactado: las de sus remitentes y las de sus destinatarios internos. */
  unidades?: UnidadAsociada[] | null;
  /** Si es correspondencia (con De y Para); nulo: documento anterior a la regla que no lo indica. */
  esCorrespondencia?: boolean | null;
  unidadesDestino?: UnidadDestino[] | null;
  /** Datos obligatorios que le faltan (vacío: completo). */
  faltantes?: string[] | null;
  /** Documento al que este responde (si la persona puede verlo). */
  respondeA?: DocumentoVinculado | null;
  /** Respuestas emitidas a este documento (las que la persona puede ver). */
  respuestas?: DocumentoVinculado[] | null;
}
export interface DocumentoVinculado { id: string; codigo: string; titulo: string; fecha: string | null; estado: EstadoDocumento; }
export interface UnidadDestino { id: string; nombre: string; codigo: string; }
export interface UnidadAsociada { id: string; nombre: string; remite: boolean; recibe: boolean; }
export interface VersionPublicaResumen { id: string; codigo: string; titulo: string; versionOrigen: number | null; fundamentoTachado: string | null; marcasTachado: number | null; creadoEn: string; creador: string | null; }
export interface OpcionExpediente { id: string; codigo: string; titulo: string; nivelAcceso: string; }
export interface EventoHistorial { id: number; fecha: string; accion: string; resultado: string; usuario: string | null; descripcion: string | null; ip: string | null; }
export interface ResultadoIntegridad { integro: boolean; huellaRegistrada: string; huellaCalculada: string | null; detalle: string; }
export interface EstadoProveedor { codigo: string; nombre: string; configurado: boolean; disponible: boolean; detalle: string; milisegundosRespuesta: number | null; }
export interface EstadoAlmacenamiento {
  proveedores: EstadoProveedor[]; kekActiva: string; kekConfigurada: boolean; reglas: { nivel: string; proveedor: string }[];
  uso: { proveedor: string; versiones: number; bytes: number }[]; algoritmo: string;
  principal: string; respaldos: RepositorioRespaldo[]; sincronizacion: EstadoSincronizacion;
}
export interface RepositorioRespaldo { rol: 'secundario' | 'terciario'; proveedor: string; nombre: string; configurado: boolean; copias: number; bytes: number; pendientes: number; }
export interface PasadaRepositorio { rol: string; proveedor: string; nombre: string; copiadas: number; fallidas: number; bytes: number; pendientes: number; detalle: string | null; }
export interface EstadoSincronizacion {
  activa: boolean; horaInicio: number; horaFin: number; ultimaEjecucion: string | null; enCurso: boolean;
  ultima: { iniciadaEn: string; terminadaEn: string; completa: boolean; repositorios: PasadaRepositorio[] } | null;
}

export const NOMBRES_PROVEEDOR: Record<string, string> = {
  sistema_archivos: 'Sistema de archivos / NAS', s3: 'Amazon S3', azure_blob: 'Azure Blob Storage', sharepoint: 'SharePoint Online',
};

/** Listas de valores parametrizadas, con caché por sesión de página. */
@Injectable({ providedIn: 'root' })
export class CatalogosService {
  private readonly http = inject(HttpClient);
  private readonly cache = new Map<string, Promise<ElementoCatalogo[]>>();

  lista(catalogo: string): Promise<ElementoCatalogo[]> {
    if (!this.cache.has(catalogo))
      this.cache.set(catalogo, firstValueFrom(this.http.get<ElementoCatalogo[]>(`/api/catalogos/${catalogo}`, { params: { soloActivos: true } })));
    return this.cache.get(catalogo)!;
  }

  invalidar(catalogo: string): void {
    this.cache.delete(catalogo);
  }

  async mapa(catalogo: string): Promise<Record<string, ElementoCatalogo>> {
    return Object.fromEntries((await this.lista(catalogo)).map((e) => [e.codigo, e]));
  }
}

export function tamanoLegible(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  const u = ['KB', 'MB', 'GB', 'TB'];
  let v = bytes / 1024, i = 0;
  while (v >= 1024 && i < u.length - 1) { v /= 1024; i++; }
  return `${v.toLocaleString('es-CR', { maximumFractionDigits: 1 })} ${u[i]}`;
}

/** Descarga un archivo protegido (con token) y lo guarda o lo abre en otra pestaña. */
export async function descargarProtegido(http: HttpClient, url: string, nombre: string, abrir = false): Promise<void> {
  const blob = await firstValueFrom(http.get(url, { responseType: 'blob', params: abrir ? { enLinea: true } : {} }));
  const enlace = URL.createObjectURL(blob);
  if (abrir) window.open(enlace, '_blank', 'noopener');
  else Object.assign(document.createElement('a'), { href: enlace, download: nombre }).click();
  setTimeout(() => URL.revokeObjectURL(enlace), 60_000);
}

export interface LadoComparacion {
  numero: number; nombreArchivo: string; tipoContenido: string; tamano: number; huellaSha256: string; paginas: number | null; creadoPor: string | null;
  creadoEn: string; comentario: string | null; texto: string | null; estadoTexto: string;
}
