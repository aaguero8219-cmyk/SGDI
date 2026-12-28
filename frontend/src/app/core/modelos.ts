// Contratos con la API (/api). Mantener alineados con Sgdi.Api/Funciones.

export interface UsuarioSesion {
  id: string;
  nombreUsuario: string;
  nombreCompleto: string;
  correo: string;
  cargo: string | null;
  unidad: string | null;
  mfaActivo: boolean;
  debeCambiarContrasena: boolean;
  debeConfigurarMfa: boolean;
  roles: string[];
  permisos: string[];
  nombresRoles?: string[];
}

export interface RespuestaIngreso {
  requiereMfa: boolean;
  desafio: string | null;
  token: string | null;
  expiraEn: string | null;
  usuario: UsuarioSesion | null;
  /** Mensaje para mostrar tras el ingreso (p. ej., desde cuándo se exigirá la firma digital). */
  aviso?: string | null;
}

export interface OpcionMenu {
  codigo: string;
  titulo: string;
  grupo: string;
  ruta: string;
  icono: string;
  enConstruccion: boolean;
}

export interface Pagina<T> {
  elementos: T[];
  total: number;
  paginaActual: number;
  tamano: number;
}

export interface RolAsignado { rolId: string; codigo: string; nombre: string; vigenteHasta: string | null; justificacion?: string | null; }

export interface UsuarioLista {
  id: string;
  nombreUsuario: string;
  nombreCompleto: string;
  correo: string;
  cargo: string | null;
  unidadId: string | null;
  unidad: string | null;
  activo: boolean;
  bloqueado: boolean;
  mfaActivo: boolean;
  ultimoIngreso: string | null;
  roles: RolAsignado[];
  identificacion?: string | null;
  unidadesAdicionales?: { id: string; nombre: string }[] | null;
}

export interface UsuarioDetalle {
  usuario: UsuarioLista;
  debeCambiarContrasena: boolean;
  contrasenaCambiadaEn: string | null;
  creadoEn: string;
  modificadoEn: string | null;
  sesionesActivas: number;
  permisosEfectivos: string[];
}

export interface Sesion {
  id: string;
  creadaEn: string;
  ultimoUso: string;
  expiraEn: string;
  ip: string | null;
  agente: string | null;
  actual: boolean;
  activa: boolean;
  motivoRevocacion: string | null;
}

export interface Permiso { codigo: string; modulo: string; nombre: string; descripcion: string | null; critico: boolean; }

export interface Rol {
  id: string;
  codigo: string;
  nombre: string;
  descripcion: string | null;
  delSistema: boolean;
  activo: boolean;
  usuarios: number;
  permisos: string[];
  categoria?: string | null;
  riesgo?: 'bajo' | 'medio' | 'alto';
  conflictos?: string[];
}

export interface ReglaSod { codigo: string; nombre: string; riesgo: string; funcionA: string[]; funcionB: string[]; critica: boolean; norma: string; }
export interface ConflictoUsuario {
  usuarioId: string; usuario: string; nombreCompleto: string; regla: string; nombre: string; critica: boolean;
  roles: string[]; justificacion: string | null; vigenteHasta: string | null; justificado: boolean;
}
export interface EmergenciaActiva { usuarioId: string; usuario: string; nombreCompleto: string; vigenteHasta: string | null; justificacion: string | null; asignadoEn: string; }
export interface InformeSegregacion { reglas: ReglaSod[]; conflictos: ConflictoUsuario[]; rolesConConflicto: Rol[]; emergencias: EmergenciaActiva[]; }

export interface Unidad {
  id: string; codigo: string; nombre: string; unidadPadreId: string | null; activa: boolean; usuarios: number;
  /** Días de atraso para escalar lo vencido a la jefatura (nulo: el plazo general; 0: no se escala). */
  diasEscalamiento?: number | null;
}

export type TipoParametro = 'Texto' | 'Entero' | 'Decimal' | 'Booleano' | 'Color' | 'Lista' | 'Json' | 'Url' | 'Correo';

export interface Parametro {
  clave: string;
  grupo: string;
  nombre: string;
  descripcion: string | null;
  tipo: TipoParametro;
  valor: string | null;
  valorPorDefecto: string | null;
  opciones: string[] | null;
  minimo: number | null;
  maximo: number | null;
  editable: boolean;
  publico: boolean;
  modificadoEn: string | null;
}

export interface CatalogoResumen { catalogo: string; elementos: number; activos: number; titulo?: string; sistema?: boolean; }
export interface ElementoCatalogo { id: string; catalogo: string; codigo: string; nombre: string; descripcion: string | null; color: string | null; orden: number; activo: boolean; plazoDias?: number | null; }
export interface OpcionMenuAdmin { id: string; codigo: string; titulo: string; grupo: string; ruta: string; icono: string; orden: number; permiso: string | null; activa: boolean; enConstruccion: boolean; }

export type Resultado = 'Exito' | 'Fallo' | 'Denegado';
export type Severidad = 'Info' | 'Media' | 'Alta' | 'Critica';

export interface Evento {
  id: number;
  fecha: string;
  categoria: string;
  accion: string;
  resultado: Resultado;
  severidad: Severidad;
  usuarioId: string | null;
  usuario: string | null;
  ip: string | null;
  agente: string | null;
  correlacion: string | null;
  sesionId: string | null;
  entidadTipo: string | null;
  entidadId: string | null;
  descripcion: string | null;
  antes: string | null;
  despues: string | null;
  detalle: string | null;
  secuencia: number | null;
  huellaPrevia: string | null;
  huella: string | null;
  selladoEn: string | null;
}

export interface ResumenBitacora {
  total24h: number;
  denegados24h: number;
  fallosIngreso24h: number;
  criticos24h: number;
  pendientesSellar: number;
  ultimaSecuencia: number | null;
  ultimoSello: string | null;
  porCategoria: { categoria: string; total: number }[];
  porHora: { hora: string; total: number; denegados: number }[];
}

export interface Verificacion {
  integra: boolean;
  eventosVerificados: number;
  primeraSecuenciaRota: number | null;
  motivo: string | null;
  pendientesDeSellar: number;
  verificadoEn: string;
}

/** Respuesta de error RFC 9457 (ProblemDetails) que devuelve la API. */
export interface Problema {
  title?: string;
  detail?: string;
  status?: number;
  errors?: Record<string, string[]>;
  correlacion?: string;
}
