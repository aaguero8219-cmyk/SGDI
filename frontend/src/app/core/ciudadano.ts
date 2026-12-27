import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

/** Sesión del portal ciudadano: independiente de la sesión interna (otra clave, otro token, otra audiencia). */
const CLAVE = 'sgdi.ciudadano';

export interface SesionCiudadana { token: string; expiraEn: string; nombre: string; correo: string; }
export type TipoSolicitud = 'InformacionPublica' | 'Peticion' | 'AccesoDatos' | 'Rectificacion' | 'Cancelacion' | 'Oposicion';
export type EstadoSolicitud = 'Recibida' | 'EnTramite' | 'Atendida' | 'Rechazada' | 'Desistida' | 'Prevenida';
export type ResultadoSolicitud = 'Concedida' | 'Parcial' | 'Denegada' | 'Inadmisible';
export interface SolicitudCiudadana {
  codigo: string; tipo: TipoSolicitud; tipoNombre: string; asunto: string; estado: EstadoSolicitud; resultado: ResultadoSolicitud | null;
  recibidaEn: string; vence: string; respondidaEn: string | null; documentos: number;
}
export interface DocumentoEntregado { id: string; codigo: string; titulo: string; nombreArchivo: string | null; tamano: number; }
export interface SolicitudCiudadanaDetalle extends Omit<SolicitudCiudadana, 'documentos'> {
  detalle: string; prorrogaDias: number; motivoProrroga: string | null; respuesta: string | null; fundamento: string | null; documentos: DocumentoEntregado[];
  puedeOpinar?: boolean;
  prevencion?: string | null; subsanarAntes?: string | null; subsanacion?: string | null;
  historial?: HitoSolicitud[] | null; siguiente?: string | null;
}

/** Campo propio de un trámite del catálogo. */
export interface CampoTramite { clave: string; etiqueta: string; tipo: 'texto' | 'parrafo' | 'numero' | 'fecha' | 'seleccion'; obligatorio: boolean; opciones?: string[] | null; ayuda?: string | null; }
/** Trámite que la organización publica en el portal. */
export interface TramitePublico {
  id: string; codigo: string; nombre: string; descripcion: string | null; requisitos: string | null; campos: CampoTramite[];
  documentosObligatorios: string[]; unidad: string | null; plazoDias: number;
}

/** Paso del recorrido de una solicitud. */
export interface HitoSolicitud { clave: string; titulo: string; detalle: string | null; fecha: string | null; estado: 'hecho' | 'actual' | 'pendiente' | 'observado'; }

export const TIPOS_SOLICITUD: { valor: TipoSolicitud; nombre: string; ayuda: string; icono: string }[] = [
  { valor: 'InformacionPublica', nombre: 'Información pública', ayuda: 'Documentos, datos o actos de la institución.', icono: 'file-text' },
  { valor: 'Peticion', nombre: 'Derecho de petición', ayuda: 'Una gestión o pronunciamiento de la institución.', icono: 'send' },
  { valor: 'AccesoDatos', nombre: 'Mis datos personales', ayuda: 'Saber qué datos suyos conserva la institución.', icono: 'fingerprint' },
  { valor: 'Rectificacion', nombre: 'Corregir mis datos', ayuda: 'Pedir que se corrijan datos inexactos.', icono: 'pen-line' },
  { valor: 'Cancelacion', nombre: 'Eliminar mis datos', ayuda: 'Pedir la supresión de datos que ya no corresponde tener.', icono: 'trash-2' },
  { valor: 'Oposicion', nombre: 'Oponerme a un uso', ayuda: 'Oponerse a un tratamiento concreto de sus datos.', icono: 'shield-half' },
];

/** Lee el token vigente (lo usa el interceptor sin inyectar el servicio). */
export function tokenCiudadano(): string | null {
  try {
    const s = JSON.parse(localStorage.getItem(CLAVE) ?? 'null') as SesionCiudadana | null;
    return s && new Date(s.expiraEn).getTime() > Date.now() ? s.token : null;
  } catch { return null; }
}

export function cerrarSesionCiudadana(): void {
  try { localStorage.removeItem(CLAVE); } catch { /* sin almacenamiento */ }
}

/** Estado de un documento recibido (correspondencia de ventanilla), consultado sin cuenta. */
export interface ConsultaDocumento {
  clase: 'documento'; codigo: string; asunto: string | null; recibido: string; estado: 'Recibido' | 'EnTramite' | 'Atendido' | 'Respondido';
  unidades: string[]; fechaLimite: string | null; atendidoEn: string | null; respuesta: string | null; respondidoEn: string | null;
  puedeOpinar?: boolean;
}

function formulario(archivo: File | File[], titulo?: string): FormData {
  const f = new FormData();
  if (Array.isArray(archivo)) archivo.forEach((p, i) => f.append('paginas', p, `pagina-${i + 1}.jpg`));
  else f.append('archivo', archivo);
  if (titulo) f.append('titulo', titulo);
  return f;
}

@Injectable({ providedIn: 'root' })
export class CiudadanoService {
  private readonly http = inject(HttpClient);
  readonly sesion = signal<SesionCiudadana | null>(this.leer());
  readonly activa = computed(() => !!this.sesion());

  private leer(): SesionCiudadana | null {
    try {
      const s = JSON.parse(localStorage.getItem(CLAVE) ?? 'null') as SesionCiudadana | null;
      return s && new Date(s.expiraEn).getTime() > Date.now() ? s : null;
    } catch { return null; }
  }

  /** Revalida al volver a una pantalla (el token pudo vencer o anularse por cambio de contraseña). */
  refrescar(): void { this.sesion.set(this.leer()); }

  guardar(s: SesionCiudadana): void {
    try { localStorage.setItem(CLAVE, JSON.stringify(s)); } catch { /* sin almacenamiento */ }
    this.sesion.set(s);
  }

  salir(): void { cerrarSesionCiudadana(); this.sesion.set(null); }

  registrar(datos: { nombreCompleto: string; identificacion: string; correo: string; telefono: string; contrasena: string; aceptaCondiciones: boolean; ticketFirma?: string | null }) {
    return firstValueFrom(this.http.post<{ mensaje: string }>('/api/ciudadano/registro', datos));
  }
  async verificar(correo: string, codigo: string, contrasena: string) { this.guardar(await firstValueFrom(this.http.post<SesionCiudadana>('/api/ciudadano/verificar', { correo, codigo, contrasena }))); }
  reenviar(correo: string) { return firstValueFrom(this.http.post('/api/ciudadano/reenviar', { correo })); }
  /** Si la institución habilitó el ingreso con Firma Digital (RÚBRICA). */
  async firmaDisponible(): Promise<boolean> {
    try { return (await firstValueFrom(this.http.get<{ disponible: boolean }>('/api/ciudadano/firma/disponible'))).disponible; } catch { return false; }
  }
  async canjearFirma(ticket: string) { this.guardar(await firstValueFrom(this.http.post<SesionCiudadana>('/api/ciudadano/firma/canjear', { ticket }))); }
  async vincularFirma(ticket: string, correo: string, contrasena: string) {
    this.guardar(await firstValueFrom(this.http.post<SesionCiudadana>('/api/ciudadano/firma/vincular', { ticket, correo, contrasena })));
  }
  async ingresar(correo: string, contrasena: string) { this.guardar(await firstValueFrom(this.http.post<SesionCiudadana>('/api/ciudadano/ingresar', { correo, contrasena }))); }
  recuperar(correo: string) { return firstValueFrom(this.http.post('/api/ciudadano/recuperar', { correo })); }
  async restablecer(correo: string, codigo: string, contrasena: string) {
    this.guardar(await firstValueFrom(this.http.post<SesionCiudadana>('/api/ciudadano/restablecer', { correo, codigo, contrasena })));
  }
  /** Canales móviles de aviso habilitados por la institución («sms», «whatsapp»); vacío si no hay. */
  async canales(): Promise<string[]> {
    try { return (await firstValueFrom(this.http.get<{ canales: string[] }>('/api/ciudadano/canales'))).canales; } catch { return []; }
  }
  yo() { return firstValueFrom(this.http.get<{ nombreCompleto: string; correo: string; telefono: string | null; canalAvisoMovil: string | null }>('/api/ciudadano/yo')); }
  cambiarAvisos(telefono: string, canalAvisoMovil: string) {
    return firstValueFrom(this.http.put('/api/ciudadano/yo/avisos', { telefono: telefono.trim() || null, canalAvisoMovil: canalAvisoMovil || null }));
  }
  solicitudes() { return firstValueFrom(this.http.get<SolicitudCiudadana[]>('/api/ciudadano/solicitudes')); }
  /** Trámites que la institución publica en el portal (vacío si no hay o falla). */
  async tramites(): Promise<TramitePublico[]> {
    try { return await firstValueFrom(this.http.get<TramitePublico[]>('/api/ciudadano/tramites')); } catch { return []; }
  }
  misDatos() { return firstValueFrom(this.http.get<unknown>('/api/ciudadano/yo/datos')); }
  subsanar(codigo: string, texto: string) { return firstValueFrom(this.http.post<SolicitudCiudadanaDetalle>(`/api/ciudadano/solicitudes/${encodeURIComponent(codigo)}/subsanar`, { texto })); }
  solicitud(codigo: string) { return firstValueFrom(this.http.get<SolicitudCiudadanaDetalle>(`/api/ciudadano/solicitudes/${encodeURIComponent(codigo)}`)); }
  solicitar(datos: { tipo: TipoSolicitud; asunto: string; detalle: string; medioNotificacion: string; tramiteId?: string | null; datos?: Record<string, string> | null }) {
    return firstValueFrom(this.http.post<{ codigo: string; vence: string }>('/api/ciudadano/solicitudes', datos));
  }
  descargar(codigo: string, documentoId: string) {
    return firstValueFrom(this.http.get(`/api/ciudadano/solicitudes/${encodeURIComponent(codigo)}/documentos/${documentoId}`, { responseType: 'blob' }));
  }

  // Sin cuenta: presentar (confirmando el correo) y consultar con número y clave.
  presentarSinCuenta(datos: { tipo: TipoSolicitud; nombre: string; identificacion: string; correo: string; telefono: string; asunto: string; detalle: string;
    medioNotificacion: string; aceptaCondiciones: boolean; canalAvisoMovil?: string | null }) {
    return firstValueFrom(this.http.post<{ id: string; mensaje: string }>('/api/ciudadano/sin-cuenta/solicitudes', datos));
  }
  confirmarSinCuenta(id: string, codigo: string) {
    return firstValueFrom(this.http.post<{ codigo: string; clave: string; vence: string }>(`/api/ciudadano/sin-cuenta/solicitudes/${id}/confirmar`, { codigo }));
  }
  /** Un archivo, o varias fotos de un documento (el servidor las une en un PDF). */
  adjuntarSinCuenta(id: string, archivo: File | File[], titulo?: string) {
    return firstValueFrom(this.http.post<{ id: string; nombreArchivo: string; tamano: number }>(`/api/ciudadano/sin-cuenta/solicitudes/${id}/adjuntos`, formulario(archivo, titulo)));
  }
  adjuntarConCuenta(codigo: string, archivo: File | File[], titulo?: string) {
    return firstValueFrom(this.http.post<{ id: string; nombreArchivo: string; tamano: number }>(`/api/ciudadano/solicitudes/${encodeURIComponent(codigo)}/adjuntos`, formulario(archivo, titulo)));
  }
  quitarAdjuntoSinCuenta(id: string, adjunto: string) {
    return firstValueFrom(this.http.delete(`/api/ciudadano/sin-cuenta/solicitudes/${id}/adjuntos/${adjunto}`));
  }
  /** Encuesta de satisfacción: con clave (sin cuenta) o con la sesión del portal (clave nula). */
  opinar(codigo: string, clave: string | null, puntaje: number, resuelto: boolean | null, comentario: string) {
    return firstValueFrom(this.http.post('/api/ciudadano/encuesta', { codigo, clave, puntaje, resuelto, comentario: comentario.trim() || null }));
  }
  consultar(codigo: string, clave: string) {
    return firstValueFrom(this.http.post<SolicitudCiudadanaDetalle | ConsultaDocumento>('/api/ciudadano/consulta', { codigo, clave }));
  }
  descargarConClave(codigo: string, clave: string, documentoId: string) {
    return firstValueFrom(this.http.post(`/api/ciudadano/consulta/documentos/${documentoId}`, { codigo, clave }, { responseType: 'blob' }));
  }
}
