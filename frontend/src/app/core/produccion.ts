export type EstadoBorrador = 'Borrador' | 'EnRevision' | 'Devuelto' | 'Aprobado' | 'Emitido' | 'Descartado';

export interface Plantilla {
  id: string; codigo: string; nombre: string; descripcion: string | null; tipoDocumental: string; nivelAccesoSugerido: string;
  asuntoSugerido: string | null; cuerpo: string; activa: boolean; modificadoEn: string | null; word?: boolean;
  /** De formulario: se llenan los datos y se escribe solo el cuerpo; el sistema arma el documento. */
  soloCuerpo?: boolean; predeterminada?: boolean; requiereFirma?: boolean; campos?: CampoPlantilla[] | null;
  /** Hoja membretada que va detrás del texto (se sube en Word o PDF); márgenes del área del texto en cm. */
  fondo?: boolean; fondoNombre?: string | null; margenesFondo?: MargenesFondo | null;
}
export interface MargenesFondo { superior: number; derecho: number; inferior: number; izquierdo: number; }
export type TipoCampo = 'Texto' | 'TextoLargo' | 'Fecha' | 'Numero' | 'Lista';
export const NOMBRE_TIPO_CAMPO: Record<TipoCampo, string> = { Texto: 'Texto corto', TextoLargo: 'Texto largo', Fecha: 'Fecha', Numero: 'Número', Lista: 'Lista de opciones' };
export interface CampoPlantilla { clave: string; etiqueta: string; tipo: TipoCampo; obligatorio: boolean; ayuda?: string | null; opciones?: string[] | null; }
export interface DestinoEnvio { unidadId: string; usuarioId: string | null; tipo: 'Tramite' | 'Copia'; instruccion: string | null; }
export interface CorreoEnvio { nombre: string; correo: string; }
export interface ResultadoEnvio { clave: string; destino: string; via: 'Interno' | 'Correo'; ok: boolean; detalle: string | null; fecha: string; }
export interface VariablePlantilla { nombre: string; descripcion: string; }
export interface BorradorLista {
  id: string; titulo: string; tipoDocumental: string; nivelAcceso: string; estado: EstadoBorrador; autor: string | null; revisor: string | null;
  plantilla: string | null; creadoEn: string; modificadoEn: string | null; documentoId: string | null; codigoDocumento: string | null;
}
export interface Borrador {
  id: string; plantillaId: string | null; plantilla: string | null; titulo: string; tipoDocumental: string; nivelAcceso: string; destinatario: string | null;
  asunto: string | null; cuerpo: string; expedienteId: string | null; expediente: string | null; autorId: string; autor: string | null; revisorId: string | null;
  revisor: string | null; firmanteId: string | null; firmante: string | null; estado: EstadoBorrador; observacionRevision: string | null; enviadoEn: string | null;
  revisadoEn: string | null; documentoId: string | null; codigoDocumento: string | null; revision: number; creadoEn: string; modificadoEn: string | null;
  variablesPendientes: string[]; areaProductoraId?: string | null; procesoProductorId?: string | null;
  areasProductorasAdicionales?: string[] | null; unaSolaArea?: boolean; firmaEnOrden?: boolean;
  /** El contenido es un documento de Word que se edita con el editor de oficina. */
  word?: boolean;
  /** De plantilla de formulario (no nulo): cuerpo con formato que el sistema inserta en la plantilla. */
  cuerpoHtml?: string | null; campos?: Record<string, string | null> | null; camposPlantilla?: CampoPlantilla[] | null; requiereFirma?: boolean;
  destinos?: DestinoEnvio[] | null; correos?: CorreoEnvio[] | null; envio?: ResultadoEnvio[] | null; enviadoDestinosEn?: string | null;
  firmadoDigitalmente?: boolean; faltantes?: string[] | null; versionDocumento?: number | null;
  /** El cuerpo se trabaja en Word de escritorio (manda sobre el del navegador). */
  cuerpoEnWord?: boolean; cuerpoWordGuardadoEn?: string | null;
  /** Remitentes (todos firman; el primero es el principal) y quiénes ya lo firmaron digitalmente. */
  remitentes?: string[] | null; firmaronDigital?: string[] | null;
  /** Respuesta vinculada: documento al que responde (su número o código). */
  respondeAId?: string | null; respondeA?: string | null;
  /** Firma delegada: titular remitente al que usted suple con firma. */
  enSuplenciaDeId?: string | null; enSuplenciaDe?: string | null;
}
export interface PersonaOpcion { id: string; nombre: string; cargo: string | null; unidad: string | null; }
export interface Firma {
  id: string; versionNumero: number; nombreFirmante: string; cargoFirmante: string | null; calidad: string; huellaSha256: string; codigoVerificacion: string;
  metodoAutenticacion: string; algoritmo: string; claveId: string; firmadoEn: string; valida: boolean; coincideVersion: boolean; certificadoPades: string | null;
}
export interface VerificacionPublica {
  valida: boolean; integra: boolean; documento: string; titulo: string | null; estadoDocumento: string; version: number; firmante: string; cargo: string | null;
  calidad: string; firmadoEn: string; huellaSha256: string; metodoAutenticacion: string; algoritmo: string; claveId: string; mensaje: string; certificadoPades: string | null;
}
export interface ResultadoBusqueda {
  documentoId: string; codigo: string; titulo: string; tipoDocumental: string; nivelAcceso: string; estado: string; versionNumero: number;
  fragmento: string; relevancia: number; creadoEn: string;
}
export interface SerieDato { clave: string; etiqueta: string; valor: number; }
export interface FilaUnidad { unidad: string; pendientes: number; vencidas: number; atendidas: number; horasPromedio: number | null; }
export interface ResumenReportes {
  documentosPorMes: SerieDato[]; emitidosPorMes: SerieDato[]; porTipo: SerieDato[]; porNivel: SerieDato[]; porUnidad: SerieDato[];
  expedientesPorFase: SerieDato[]; prestamos: SerieDato[]; distribucion: FilaUnidad[]; almacenamiento: SerieDato[]; bitacora: SerieDato[];
  indexacion: SerieDato[]; documentos: number; expedientes: number; firmas: number; bytes: number;
  productores?: FilaProductor[] | null;
}
export interface FilaProductor {
  codigo: string; nombre: string; dimension: 'Organica' | 'Procesos'; ruta: string; expedientes: number; abiertos: number; documentos: number; porTransferir: number;
}

/** Un cambio que hizo quien firma al corregir (el cuerpo trae el texto completo antes y después). */
export interface CambioBorrador { campo: string; antes: string | null; despues: string | null; }
export type TipoEventoBorrador = 'envio_revision' | 'envio_firma' | 'aprobacion' | 'devolucion' | 'correccion' | 'emision';
/** Paso del historial de revisión de un borrador, agrupado por vuelta. */
export interface EventoBorrador {
  id: string; ronda: number; tipo: TipoEventoBorrador; texto: string | null; cambios: CambioBorrador[]; usuarioId: string; usuario: string | null;
  creadoEn: string; actualizadoEn: string | null;
}

export const NOMBRE_ESTADO_BORRADOR: Record<EstadoBorrador, string> = {
  Borrador: 'En redacción', EnRevision: 'En revisión', Devuelto: 'Devuelto', Aprobado: 'Por firmar', Emitido: 'Emitido', Descartado: 'Descartado',
};
export const CLASE_ESTADO_BORRADOR: Record<EstadoBorrador, string> = {
  Borrador: '', EnRevision: 'info', Devuelto: 'aviso', Aprobado: 'ok', Emitido: 'ok', Descartado: 'error',
};

/** Divide un fragmento con «coincidencias» en partes para resaltarlas sin usar innerHTML. */
export function partesResaltadas(fragmento: string): { texto: string; marca: boolean }[] {
  return fragmento.split(/(«[^»]*»)/).filter(Boolean).map((p) => (p.startsWith('«') && p.endsWith('»') ? { texto: p.slice(1, -1), marca: true } : { texto: p, marca: false }));
}
export interface VerificacionPades { presente: boolean; valida: boolean; cubreTodo: boolean; sujeto: string | null; detalle: string | null; }

/** «Se dio por atendido lo que tenía pendiente del documento respondido.» tras emitir una respuesta vinculada. */
export function atendidasTexto(n: number | null | undefined): string {
  if (!n) return '';
  return n === 1 ? ' Se dio por atendido lo que tenía pendiente del documento respondido.' : ` Se dieron por atendidos ${n} pendientes del documento respondido.`;
}
