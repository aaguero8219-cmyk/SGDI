/** Modelo de las sesiones y actas de los órganos colegiados (LGAP arts. 49 a 58, NTN-006). */

export type TipoSesion = 'Ordinaria' | 'Extraordinaria';
export type ModalidadSesion = 'Presencial' | 'Virtual' | 'Hibrida';
export type EstadoSesion = 'Programada' | 'Convocada' | 'EnCurso' | 'Finalizada' | 'SinQuorum' | 'Cancelada';
export type EstadoActa = 'SinIniciar' | 'EnRedaccion' | 'EnRevision' | 'Aprobada' | 'Firmada' | 'Asentada';
export type TipoPunto = 'AprobacionOrdenDelDia' | 'AprobacionActas' | 'Correspondencia' | 'Informe' | 'Resolucion' | 'Mocion' | 'AsuntosVarios' | 'Otro';
export type EstadoPunto = 'Pendiente' | 'Conocido' | 'Pospuesto' | 'Retirado';
export type TipoAsistente = 'Miembro' | 'Invitado' | 'Funcionario';
export type EstadoAsistencia = 'Presente' | 'AusenteJustificado' | 'AusenteSinJustificar';
export type TipoVotacion = 'Acuerdo' | 'OrdenDelDia' | 'AprobacionActa' | 'Urgencia' | 'Otro';
export type Mayoria = 'Absoluta' | 'DosTerciosTotalidad' | 'Unanimidad';
export type Sentido = 'AFavor' | 'EnContra' | 'Inhibido';
export type ModalidadActa = 'TranscripcionLiteral' | 'ResumenFiel';

export interface FilaSesion {
  id: string; organoId: string; organo: string; codigoOrgano: string; numero: string; tipo: TipoSesion; fecha: string; hora: string | null; modalidad: ModalidadSesion;
  lugar: string | null; estado: EstadoSesion; estadoActa: EstadoActa; actaAprobada: boolean; actaDocumentoId: string | null; asiento: number | null; puntos: number;
  acuerdos: number; observacionesPendientes: number; gestiona: boolean;
}

export interface Intervencion { id: string; orden: number; usuarioId: string | null; orador: string; texto: string; marcaTiempo: string | null }

export interface Punto {
  id: string; orden: number; capitulo: number; capituloRomano: string; numero: string; titulo: string; descripcion: string | null; tipo: TipoPunto; expositor: string | null;
  estado: EstadoPunto; urgente: boolean; deliberacion: string | null; intervenciones: Intervencion[];
}

export interface Asistente {
  id?: string; usuarioId: string | null; nombre: string; cargo: string | null; tipo: TipoAsistente; estado: EstadoAsistencia; justificacion: string | null;
  modalidad: ModalidadSesion; ubicacion: string | null; horaIngreso: string | null; horaSalida: string | null; conVoto: boolean;
}

export interface Voto { usuarioId: string; nombre: string; sentido: Sentido; razonamiento: string | null }

export interface Votacion {
  id: string; puntoId: string | null; tipo: TipoVotacion; objeto: string; textoPropuesto: string | null; mayoria: Mayoria; presentes: number; aFavor: number; enContra: number;
  inhibidos: number; resultado: 'Aprobada' | 'Rechazada'; votoCalidad: boolean; firme: boolean; votosFirmeza: number; acuerdoId: string | null; acuerdoNumero: string | null;
  acuerdoEstado: string | null; numeroEnActa: number | null; actasAprobadas: string | null; creadoEn: string; votos: Voto[];
}

export interface FichaSesion {
  aviso: string | null;
  sesion: {
    id: string; numero: string; tipo: TipoSesion; fecha: string; consecutivo: number; modalidad: ModalidadSesion; lugar: string | null; enlaceVirtual: string | null;
    horaConvocada: string | null; horaInicio: string | null; horaFin: string | null; estado: EstadoSesion; estadoActa: EstadoActa; convocadaEn: string | null;
    segundaConvocatoria: boolean; presidePorId: string | null; quorumRequerido: number; presentesAlIniciar: number; motivoCancelacion: string | null;
    actaCirculadaEn: string | null; observacionesHasta: string | null; notaCorreccion: string | null; expedienteId: string | null; actaDocumentoId: string | null;
    actaAprobada: boolean; actaAprobadaEn: string | null; aprobadaEn: string | null; actaFirmadaEn: string | null; tomo: number | null; asiento: number | null; titulo: string;
    actaEnWord: boolean; actaDocxGuardadoEn: string | null; actaPublicadaEn: string | null;
  };
  organo: { id: string; codigo: string; nombre: string; modalidadActa: ModalidadActa; firmaSecretariaEnActa: boolean; integrantes: number; publicarEnPortal: boolean };
  quorum: { integrantes: number; requerido: number; presentes: number; hay: boolean; dosTercios: number; segunda: number };
  miembros: { usuarioId: string; nombre: string; rol: string; cargo: string | null; conVoto: boolean }[];
  puntos: Punto[];
  asistentes: Asistente[];
  votaciones: Votacion[];
  observaciones: { id: string; usuarioId: string; usuario: string; texto: string; estado: 'Pendiente' | 'Incorporada' | 'Rechazada'; respuesta: string | null; creadoEn: string; resueltoEn: string | null }[];
  documentos: { id: string; documentoId: string; puntoId: string | null; tipo: 'Soporte' | 'Convocatoria' | 'Grabacion' | 'Acta' | 'Otro'; codigo: string; titulo: string }[];
  actasPendientes: { id: string; numero: string; fecha: string; tipo: TipoSesion }[];
  firmantes: { usuarioId: string; nombre: string; calidad: string; firmo: boolean }[];
  advertencias: string[];
  puede: { gestionar: boolean; observar: boolean; redactar: boolean };
}

export const NOMBRE_ESTADO_SESION: Record<EstadoSesion, string> = {
  Programada: 'Programada', Convocada: 'Convocada', EnCurso: 'En curso', Finalizada: 'Celebrada', SinQuorum: 'Sin quórum', Cancelada: 'Cancelada',
};

export const NOMBRE_ESTADO_ACTA: Record<EstadoActa, string> = {
  SinIniciar: 'Sin iniciar', EnRedaccion: 'En redacción', EnRevision: 'En revisión de los miembros', Aprobada: 'Aprobada', Firmada: 'Firmada', Asentada: 'Asentada en el libro',
};

export const NOMBRE_MODALIDAD: Record<ModalidadSesion, string> = { Presencial: 'Presencial', Virtual: 'Virtual', Hibrida: 'Híbrida' };

export const NOMBRE_TIPO_PUNTO: Record<TipoPunto, string> = {
  AprobacionOrdenDelDia: 'Aprobación del orden del día', AprobacionActas: 'Aprobación de actas', Correspondencia: 'Correspondencia', Informe: 'Informe',
  Resolucion: 'Asunto para resolver', Mocion: 'Moción', AsuntosVarios: 'Asuntos varios', Otro: 'Otro',
};

export const TIPOS_PUNTO: TipoPunto[] = ['Correspondencia', 'Informe', 'Resolucion', 'Mocion', 'AsuntosVarios', 'Otro', 'AprobacionOrdenDelDia', 'AprobacionActas'];

export const NOMBRE_ESTADO_PUNTO: Record<EstadoPunto, string> = { Pendiente: 'Pendiente', Conocido: 'Conocido', Pospuesto: 'Pospuesto', Retirado: 'Retirado' };

export const NOMBRE_ASISTENCIA: Record<EstadoAsistencia, string> = { Presente: 'Presente', AusenteJustificado: 'Ausente con justificación', AusenteSinJustificar: 'Ausente sin justificación' };

export const NOMBRE_SENTIDO: Record<Sentido, string> = { AFavor: 'A favor', EnContra: 'En contra', Inhibido: 'Se inhibe' };

export const NOMBRE_MAYORIA: Record<Mayoria, string> = {
  Absoluta: 'Mayoría absoluta de los presentes', DosTerciosTotalidad: 'Dos tercios de la totalidad', Unanimidad: 'Unanimidad de los presentes',
};

/** Pasos del ciclo de la sesión y su acta, para la barra de avance. */
export const PASOS: { clave: string; texto: string }[] = [
  { clave: 'Programada', texto: 'Programada' }, { clave: 'Convocada', texto: 'Convocada' }, { clave: 'EnCurso', texto: 'En curso' },
  { clave: 'EnRedaccion', texto: 'Acta en redacción' }, { clave: 'EnRevision', texto: 'Revisión' }, { clave: 'Aprobada', texto: 'Aprobada' },
  { clave: 'Firmada', texto: 'Firmada' }, { clave: 'Asentada', texto: 'Asentada' },
];

/** Índice del paso actual en <see cref="PASOS"/>. */
export function pasoActual(estado: EstadoSesion, acta: EstadoActa): number {
  if (acta === 'Asentada') return 7;
  if (acta === 'Firmada') return 6;
  if (acta === 'Aprobada') return 5;
  if (acta === 'EnRevision') return 4;
  if (estado === 'Finalizada' || estado === 'SinQuorum' || acta === 'EnRedaccion') return 3;
  if (estado === 'EnCurso') return 2;
  if (estado === 'Convocada') return 1;
  return 0;
}

/** «14:30:00» → «14:30». */
export const hora = (h: string | null | undefined): string => (h ? h.slice(0, 5) : '');

/** Hora local actual «HH:mm», para iniciar o levantar la sesión. */
export function ahora(): string {
  const d = new Date();
  return `${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`;
}

/** «14:30» → «14:30:00», como lo espera el servidor (TimeOnly). */
export const aHora = (h: string | null | undefined): string | null => (!h ? null : h.length === 5 ? `${h}:00` : h);
