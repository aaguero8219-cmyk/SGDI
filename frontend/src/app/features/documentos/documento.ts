import { ColaPendientes } from '@core/cola-pendientes';
import { rechazaArchivo, revisarFirmas } from '@core/revision-firmas';
import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, computed, effect, inject, input, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { UsarComoBase } from '@features/redaccion/usar-como-base';
import { firstValueFrom } from 'rxjs';
import { abrirPdf } from '@core/archivo';
import { CatalogosService, DocumentoDetalle, EventoHistorial, LadoComparacion, NOMBRES_PROVEEDOR, OpcionExpediente, ResultadoIntegridad, VersionDocumento, VersionPublicaResumen, descargarProtegido, tamanoLegible } from '@core/documentos';
import { Declaratoria } from '@shared/declaratoria';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { ElementoCatalogo, Unidad } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { FechaPipe, HacePipe } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';
import { Distribucion } from '@core/archivo';
import { Distribuir } from '../recepcion/distribuir';
import { CorrespondenciaUnidad } from './correspondencia-unidad';
import { Firma } from '@core/produccion';
import { CredencialFirma, Reautenticar } from '@shared/reautenticar';
import { Compartir, NOMBRE_NIVEL, alcanza } from '@shared/compartir';
import { Visor, claseVista } from '@shared/visor';
import { AgenteFirma } from '@shared/agente-firma';
import { ResultadoFirmas } from '@shared/resultado-firmas';
import { EstadoSesionFirma, FirmaCertificada, FirmaRubrica, SesionFirmaCreada, VerificacionPdf } from '@core/firma-digital';
import { ConfiguracionService } from '@core/configuracion.service';
import { IaService, ResumenIa } from '@core/ia.service';
import { LineaDiff, diferencias } from '@shared/diferencias';
import { OpcionSerie, SeriesService } from '@core/archivo';

interface Edicion {
  titulo: string; asunto: string; tipoDocumental: string; nivelAcceso: string; soporte: string; canalRecepcion: string; remitente: string;
  destinatario: string; fechaDocumento: string; palabrasClave: string; unidadId: string; serie: string; motivo: string;
  areaProductoraId: string; procesoProductorId: string; actuales: OpcionProductor[];
  esCorrespondencia: '' | 'si' | 'no'; unidadesDestino: string[];
}

import { Productor } from '@shared/productor';
import { DatosTipo } from './datos-tipo';
import { FirmasExternas } from './firmas-externas';
import { SobresFirma } from './sobres-firma';
import { SalasDatos } from '@shared/salas-datos';
import { CongelamientoResumen, CongelamientosService } from '@core/congelamientos';
import { OpcionProductor } from '@core/estructura';
import { Selector } from '@shared/selector';
import { SuplenciasService } from '@core/suplencias.service';
import { Corresponsales } from '@shared/corresponsales';
import { FuentesService, opcionDe } from '@core/fuentes';
import { preguntar } from '@shared/pregunta';
interface NotificacionFormal {
  id: string; codigo: string; version: number; destinatario: string; correo: string; enviadaEn: string; error: string | null;
  tenidaPorNotificadaEl: string | null; abiertaEn: string | null; aperturas: number;
}

@Component({
  selector: 'app-documento',
  imports: [FormsModule, RouterLink, Icono, FechaPipe, HacePipe, Nivel, Distribuir, Reautenticar, Compartir, Visor, AgenteFirma, ResultadoFirmas, Productor, Declaratoria, Selector, Corresponsales, CorrespondenciaUnidad, DatosTipo, FirmasExternas, SobresFirma, SalasDatos],
  templateUrl: './documento.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Documento {
  protected readonly expDestino = inject(FuentesService).expedientes({ estado: 'Abierto', excluir: () => [this.doc()?.expedienteId ?? ''] });
  /** Id desde la ruta (/documentos/:id). */
  readonly id = input.required<string>();
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  protected readonly comoBase = inject(UsarComoBase);
  private readonly avisos = inject(NotificacionesService);
  protected readonly cola = inject(ColaPendientes);
  private readonly catalogos = inject(CatalogosService);
  protected readonly sesion = inject(SesionService);
  protected readonly suplencias = inject(SuplenciasService);
  protected readonly tamano = tamanoLegible;
  protected readonly proveedor = (c: string) => NOMBRES_PROVEEDOR[c] ?? c;

  protected readonly doc = signal<DocumentoDetalle | null>(null);
  protected readonly error = signal('');
  protected readonly historial = signal<EventoHistorial[]>([]);
  protected readonly distribuciones = signal<Distribucion[]>([]);
  protected readonly firmas = signal<Firma[]>([]);
  private readonly reaut = viewChild(Reautenticar);
  protected readonly compartir = viewChild(Compartir);
  protected readonly declaratoria = viewChild(Declaratoria);
  protected readonly publicas = signal<VersionPublicaResumen[]>([]);
  protected readonly tienePdf = computed(() => this.vigentes().some((v) => this.esPdf(v)));
  protected readonly nivel = computed(() => this.doc()?.miNivel ?? 'Ninguno');
  protected readonly alcanzaEditar = computed(() => alcanza(this.nivel(), 'Editar'));
  protected readonly alcanzaAdministrar = computed(() => alcanza(this.nivel(), 'Administrar'));
  /** Congelamientos legales vigentes que retienen este documento (o su expediente). */
  protected readonly congelamientos = signal<CongelamientoResumen[]>([]);
  private readonly retenciones = inject(CongelamientosService);
  private readonly cargarCongelamientos = effect(() => {
    const d = this.doc();
    if (!d?.bloqueoLegal) { this.congelamientos.set([]); return; }
    void this.retenciones.de('Documento', d.id).then((l) => this.congelamientos.set(l));
  });
  protected readonly alcanza = alcanza;
  protected readonly nombreNivel = (n: string) => NOMBRE_NIVEL[n as keyof typeof NOMBRE_NIVEL];
  protected readonly dist = viewChild(Distribuir);
  protected readonly puedeDistribuir = this.sesion.tiene('recepcion.gestionar') || this.sesion.tiene('documentos.crear');
  protected readonly verificaciones = signal<Record<number, ResultadoIntegridad>>({});
  protected readonly verificando = signal<number | null>(null);
  protected readonly subiendo = signal(false);
  protected readonly comentario = signal('');
  protected readonly motivo = signal('');
  private readonly tipos = signal<Record<string, ElementoCatalogo>>({});
  private readonly canales = signal<Record<string, ElementoCatalogo>>({});
  private readonly soportes = signal<Record<string, ElementoCatalogo>>({});
  private readonly dlgAnular = viewChild<ElementRef<HTMLDialogElement>>('dlgAnular');
  private readonly dlgBorrar = viewChild<ElementRef<HTMLDialogElement>>('dlgBorrar');
  protected readonly borrable = signal<{ borrable: boolean; motivo: string | null } | null>(null);
  protected readonly motivoBorrar = signal('');
  protected readonly borrando = signal(false);
  private readonly dlgEditar = viewChild<ElementRef<HTMLDialogElement>>('dlgEditar');
  private readonly dlgMover = viewChild<ElementRef<HTMLDialogElement>>('dlgMover');
  private readonly dlgComparar = viewChild<ElementRef<HTMLDialogElement>>('dlgComparar');
  private readonly seriesSrv = inject(SeriesService);
  protected readonly config = inject(ConfiguracionService);

  // Firma digital certificada
  private readonly agente = viewChild(AgenteFirma);
  private readonly dlgValidacion = viewChild<ElementRef<HTMLDialogElement>>('dlgValidacion');
  protected readonly firmasCert = signal<FirmaCertificada[]>([]);
  protected readonly validacion = signal<VerificacionPdf | null>(null);
  protected readonly validando = signal<number | null>(null);
  protected readonly esPdf = (v: VersionDocumento) => v.tipoContenido === 'application/pdf' || v.nombreArchivo.toLowerCase().endsWith('.pdf');
  /** Formatos con firma digital incrustada que se pueden validar: PDF (PAdES), XML (XAdES) y .p7m (CAdES). */
  protected readonly validable = (v: VersionDocumento) => this.esPdf(v) || /\.(xml|p7m)$/i.test(v.nombreArchivo);

  // Visor integrado
  protected readonly viendo = signal<VersionDocumento | null>(null);
  protected readonly conVista = (v: VersionDocumento) => claseVista(v.tipoContenido, v.nombreArchivo) !== 'ninguna';
  protected readonly urlVersion = (n: number) => `/api/documentos/${this.id()}/versiones/${n}/contenido`;
  protected readonly vigentes = computed(() => (this.doc()?.versiones ?? []).filter((v) => !v.destruidaEn));

  // Comparar versiones
  protected readonly cmpA = signal(0);
  protected readonly cmpB = signal(0);
  protected readonly comparacion = signal<{ a: LadoComparacion; b: LadoComparacion } | null>(null);
  protected readonly comparando = signal(false);
  protected readonly diff = computed<{ lineas: LineaDiff[]; recortado: boolean } | null>(() => {
    const c = this.comparacion();
    return c && c.a.texto != null && c.b.texto != null ? diferencias(c.a.texto, c.b.texto) : null;
  });
  protected readonly resumenDiff = computed(() => {
    const l = this.diff()?.lineas ?? [];
    return { agregadas: l.filter((x) => x.tipo === 'agregada').length, quitadas: l.filter((x) => x.tipo === 'quitada').length };
  });
  protected readonly soloCambios = signal(true);
  protected readonly lineasVisibles = computed(() => {
    const l = this.diff()?.lineas ?? [];
    if (!this.soloCambios()) return l;
    // Solo los cambios, con dos líneas de contexto.
    const marca = l.map((x) => x.tipo !== 'igual');
    return l.filter((_, i) => marca.slice(Math.max(0, i - 2), i + 3).some(Boolean));
  });

  // Edición y reclasificación
  protected readonly ed = signal<Edicion | null>(null);
  protected readonly erroresEd = signal<Record<string, string>>({});
  protected readonly guardando = signal(false);
  protected readonly listaTipos = signal<ElementoCatalogo[]>([]);
  protected readonly listaNiveles = signal<ElementoCatalogo[]>([]);
  protected readonly listaSoportes = signal<ElementoCatalogo[]>([]);
  protected readonly listaCanales = signal<ElementoCatalogo[]>([]);
  protected readonly unidades = signal<Unidad[]>([]);
  protected readonly series = signal<OpcionSerie[]>([]);
  protected readonly optSeries = computed(() => this.series().map(opcionDe.serie));
  protected readonly optUnidades = computed(() => this.unidades().map(opcionDe.unidad));
  /** Las activas más las que el documento ya tenía como destino (aunque se hayan desactivado). */
  protected readonly optUnidadesDestino = computed(() => {
    const activas = this.optUnidades();
    const propias = (this.doc()?.unidadesDestino ?? []).filter((u) => !activas.some((o) => o.id === u.id))
      .map((u) => ({ id: u.id, etiqueta: u.nombre, codigo: u.codigo }));
    return [...activas, ...propias];
  });
  protected readonly reclasifica = computed(() => {
    const e = this.ed(), d = this.doc();
    return !!e && !!d && (e.nivelAcceso !== d.nivelAcceso || (e.unidadId || null) !== d.unidadId);
  });

  // Mover a otro expediente
  protected readonly expedientes = signal<OpcionExpediente[]>([]);
  protected readonly destino = signal('');
  protected readonly motivoMover = signal('');

  protected readonly tipo = computed(() => this.tipos()[this.doc()?.tipoDocumental ?? '']?.nombre ?? this.doc()?.tipoDocumental);
  protected readonly canal = computed(() => this.canales()[this.doc()?.canalRecepcion ?? '']?.nombre ?? this.doc()?.canalRecepcion ?? '—');
  protected readonly soporte = computed(() => this.soportes()[this.doc()?.soporte ?? '']?.nombre ?? this.doc()?.soporte);
  protected readonly editable = computed(() => this.doc()?.estado === 'Registrado');
  protected readonly ia = inject(IaService);
  protected readonly resumen = signal<ResumenIa | null>(null);
  protected readonly edicion = signal<{ disponible: boolean; extensiones: string[]; sesion: { id: string; versionBase: number; urlEdicion: string; iniciadaEn: string; iniciadaPor: string | null } | null } | null>(null);
  protected readonly enOffice = signal(false);
  /** Acciones automáticas de la auditoría (entidad.accion) en palabras. */
  protected accionLegible(a: string): string {
    const [entidad, accion] = a.split('.');
    const que = ({ versiondocumento: 'Versión', documento: 'Datos del documento', documentometadato: 'Metadato', firmadocumento: 'Firma', accesodocumento: 'Acceso compartido' } as Record<string, string>)[entidad] ?? entidad;
    const hecho = ({ crear: 'registrada', modificar: 'actualizada', eliminar: 'eliminada' } as Record<string, string>)[accion] ?? accion;
    return accion ? `${que} ${hecho}` : a;
  }
  // Flujos de trabajo del documento.
  protected readonly flujos = signal<{ id: string; nombre: string; estado: string; puedoCancelar: boolean;
    tareas: { id: string; pasoNombre: string; estado: string; asignada: string; vence: string | null; atendidaPor: string | null; atendidaEn: string | null; comentario: string | null; mia: boolean }[] }[] | null>(null);
  protected readonly opcionesFlujo = signal<{ id: string; nombre: string; pasos: unknown[] }[]>([]);
  protected readonly flujoElegido = signal('');
  protected readonly enCurso = computed(() => (this.flujos() ?? []).some((f) => f.estado === 'EnCurso'));
  protected readonly puedeIniciarFlujo = computed(() => this.doc()?.estado === 'Registrado' && alcanza(this.doc()?.miNivel ?? 'Ninguno', 'Editar') && this.sesion.tiene('documentos.crear'));
  protected estadoFlujo = (e: string) => ({ EnCurso: 'En curso', Aprobado: 'Aprobado', Rechazado: 'Rechazado', Cancelado: 'Cancelado' } as Record<string, string>)[e] ?? e;
  private async cargarFlujos(): Promise<void> {
    try {
      this.flujos.set(await firstValueFrom(this.http.get<NonNullable<ReturnType<typeof this.flujos>>>(`/api/documentos/${this.id()}/flujos`)));
      this.opcionesFlujo.set(await firstValueFrom(this.http.get<{ id: string; nombre: string; pasos: unknown[] }[]>('/api/flujos/definiciones', { params: { documentoId: this.id() } })));
    } catch { this.flujos.set([]); }
  }
  protected async iniciarFlujo(): Promise<void> {
    try {
      await firstValueFrom(this.http.post(`/api/documentos/${this.id()}/flujos`, { definicionId: this.flujoElegido() }));
      this.avisos.ok('Flujo iniciado: se avisó a quien le toca el primer paso.');
      this.flujoElegido.set('');
      await this.cargarFlujos();
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }
  protected async cancelarFlujo(id: string): Promise<void> {
    if (!await preguntar('¿Cancelar el flujo? Las tareas pendientes se anulan.')) return;
    try { await firstValueFrom(this.http.post(`/api/flujos/instancias/${id}/cancelar`, {})); await this.cargarFlujos(); }
    catch (e) { this.avisos.error(mensajeError(e)); }
  }
  /** Última versión en un formato de Office editable, documento vigente y con nivel suficiente. */
  protected readonly puedeEditarEnLinea = computed(() => {
    const d = this.doc(), e = this.edicion();
    const v = d?.versiones.find((x) => !x.destruidaEn);
    return !!d && !!e && d.estado === 'Registrado' && d.fase === 'Gestion' && d.nivelAcceso !== 'RES' && alcanza(d.miNivel, 'Editar')
      && !!v && e.extensiones.some((x) => v.nombreArchivo.toLowerCase().endsWith(x));
  });

  private async cargarEdicionOffice(): Promise<void> {
    try { this.edicion.set(await firstValueFrom(this.http.get<NonNullable<ReturnType<typeof this.edicion>>>(`/api/documentos/${this.id()}/edicion`))); }
    catch { this.edicion.set(null); }
  }
  protected async abrirEnOffice(): Promise<void> {
    this.enOffice.set(true);
    try {
      const s = await firstValueFrom(this.http.post<{ urlEdicion: string }>(`/api/documentos/${this.id()}/edicion`, {}));
      window.open(s.urlEdicion, '_blank', 'noopener');
      await this.cargarEdicionOffice();
    } catch (e) { this.avisos.error(mensajeError(e)); } finally { this.enOffice.set(false); }
  }
  protected async guardarEnOffice(): Promise<void> {
    this.enOffice.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ versionNueva: number | null }>(`/api/documentos/${this.id()}/edicion/guardar`, {}));
      this.avisos.ok(r.versionNueva ? `Cambios guardados como versión ${r.versionNueva}.` : 'No hubo cambios: la edición se cerró.');
      await this.cargarEdicionOffice();
      await this.cargar();
    } catch (e) { this.avisos.error(mensajeError(e)); } finally { this.enOffice.set(false); }
  }
  protected async descartarEnOffice(): Promise<void> {
    if (!await preguntar('¿Descartar la edición? Los cambios hechos en Office no se guardarán.')) return;
    this.enOffice.set(true);
    try { await firstValueFrom(this.http.post(`/api/documentos/${this.id()}/edicion/descartar`, {})); await this.cargarEdicionOffice(); }
    catch (e) { this.avisos.error(mensajeError(e)); } finally { this.enOffice.set(false); }
  }
  protected readonly resumiendo = signal(false);

  /** Resumen con IA (solo documentos públicos o de uso interno con texto extraído). */
  protected async resumir(): Promise<void> {
    this.resumiendo.set(true);
    try {
      this.resumen.set(await firstValueFrom(this.http.post<ResumenIa>(`/api/ia/documentos/${this.id()}/resumen`, {})));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.resumiendo.set(false);
    }
  }

  ngOnInit(): void {
    void this.ia.cargar();
    if (this.sesion.tiene('documentos.crear')) void this.cargarEdicionOffice();
    void this.cargarFlujos();
    // Regreso de la firma remota: el resultado llega en el fragmento (#), que no viaja al servidor.
    const f = new URLSearchParams(location.hash.slice(1));
    if (f.has('firma-remota-ok')) this.avisos.ok(`Firma remota incrustada: versión ${f.get('firma-remota-ok')}.`);
    if (f.has('firma-remota-error')) this.avisos.error(`La firma remota no se completó: ${f.get('firma-remota-error')}`);
    if (location.hash) history.replaceState(null, '', location.pathname + location.search);
    void this.catalogos.mapa('tipo_documental').then((m) => this.tipos.set(m));
    void this.catalogos.mapa('canal_recepcion').then((m) => this.canales.set(m));
    void this.catalogos.mapa('soporte').then((m) => this.soportes.set(m));
    void this.cargar().then(() => this.retomarRubrica());
  }

  protected readonly claveDoc = signal<{ disponible: boolean; conClave: boolean } | null>(null);
  protected readonly claveDocNueva = signal<{ codigo: string; clave: string; enviada: boolean } | null>(null);
  protected readonly correoClave = signal('');
  protected readonly avisarClave = signal(true);
  protected readonly generandoClave = signal(false);

  /** Clave para que quien presentó la correspondencia consulte su estado en el portal. Renovarla invalida la anterior. */
  protected async generarClaveDoc(renovar: boolean, comprobante = false): Promise<void> {
    if (renovar && !await preguntar('¿Generar una clave nueva? La actual dejará de servir.')) return;
    this.generandoClave.set(true);
    try {
      if (comprobante) {
        const pdf = await firstValueFrom(this.http.post(`/api/documentos/${this.id()}/clave-consulta?formato=pdf`, { correo: this.correoClave().trim() || null, avisar: this.avisarClave() }, { responseType: 'blob' }));
        abrirPdf(pdf, `comprobante-${this.doc()?.numeroOficial ?? this.doc()?.codigo}.pdf`);
        this.claveDoc.update((k) => (k ? { ...k, conClave: true } : k));
        return;
      }
      const r = await firstValueFrom(this.http.post<{ codigo: string; clave: string; enviada: boolean }>(`/api/documentos/${this.id()}/clave-consulta`,
        { correo: this.correoClave().trim() || null, avisar: this.avisarClave() }));
      this.claveDocNueva.set(r);
      this.claveDoc.update((k) => (k ? { ...k, conClave: true } : k));
    } catch (e) { this.avisos.error(mensajeError(e)); } finally { this.generandoClave.set(false); }
  }

  async cargar(): Promise<void> {
    try {
      this.doc.set(await firstValueFrom(this.http.get<DocumentoDetalle>(`/api/documentos/${this.id()}`)));
      this.historial.set(await firstValueFrom(this.http.get<EventoHistorial[]>(`/api/documentos/${this.id()}/historial`)));
      this.distribuciones.set(await firstValueFrom(this.http.get<Distribucion[]>(`/api/documentos/${this.id()}/distribuciones`)).catch(() => []));
      this.firmas.set(await firstValueFrom(this.http.get<Firma[]>(`/api/documentos/${this.id()}/firmas`)).catch(() => []));
      if (this.sesion.tiene('recepcion.gestionar') && this.doc()?.canalRecepcion)
        this.claveDoc.set(await firstValueFrom(this.http.get<{ disponible: boolean; conClave: boolean }>(`/api/documentos/${this.id()}/clave-consulta`)).catch(() => null));
      this.firmasCert.set(await firstValueFrom(this.http.get<FirmaCertificada[]>(`/api/documentos/${this.id()}/firmas-certificadas`)).catch(() => []));
      this.notificaciones.set(await firstValueFrom(this.http.get<NotificacionFormal[]>(`/api/documentos/${this.id()}/notificaciones`)).catch(() => []));
      this.publicas.set(this.doc()?.valoracion?.versionesPublicas
        ? await firstValueFrom(this.http.get<VersionPublicaResumen[]>(`/api/documentos/${this.id()}/versiones-publicas`)).catch(() => [])
        : []);
    } catch (e) {
      this.error.set(mensajeError(e, 'No se pudo cargar el documento.'));
    }
  }

  protected readonly notificaciones = signal<NotificacionFormal[]>([]);
  protected readonly nDestinatario = signal('');
  protected readonly nCorreo = signal('');
  protected readonly nMensaje = signal('');
  protected readonly notificando = signal(false);

  /** Notificación formal con acuse y constancia (LGAP arts. 239-247; Ley 8687, art. 38). */
  protected async notificar(): Promise<void> {
    this.notificando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ codigo: string; tenidaPorNotificadaEl: string }>(`/api/documentos/${this.id()}/notificaciones`,
        { destinatario: this.nDestinatario().trim(), correo: this.nCorreo().trim(), mensaje: this.nMensaje().trim() || null }));
      this.avisos.ok(`Notificación ${r.codigo} enviada; se tiene por notificada el ${r.tenidaPorNotificadaEl.split('-').reverse().join('/')}.`);
      this.nDestinatario.set(''); this.nCorreo.set(''); this.nMensaje.set('');
    } catch (e) { this.avisos.error(mensajeError(e)); }
    finally {
      this.notificando.set(false);
      this.notificaciones.set(await firstValueFrom(this.http.get<NotificacionFormal[]>(`/api/documentos/${this.id()}/notificaciones`)).catch(() => []));
    }
  }

  protected async constancia(n: NotificacionFormal): Promise<void> {
    try { await descargarProtegido(this.http, `/api/documentos/${this.id()}/notificaciones/${n.id}/constancia`, `constancia-${n.codigo}.pdf`); }
    catch (e) { this.avisos.error(mensajeError(e)); }
  }

  async descargar(v: VersionDocumento, abrir = false): Promise<void> {
    try {
      await descargarProtegido(this.http, `/api/documentos/${this.id()}/versiones/${v.numero}/contenido`, v.nombreArchivo, abrir);
      void this.recargarHistorial();
    } catch (e) {
      this.avisos.error(mensajeError(e, 'No se pudo descargar el archivo.'));
    }
  }

  async verificar(v: VersionDocumento): Promise<void> {
    this.verificando.set(v.numero);
    try {
      const r = await firstValueFrom(this.http.post<ResultadoIntegridad>(`/api/documentos/${this.id()}/versiones/${v.numero}/verificar`, {}));
      this.verificaciones.update((m) => ({ ...m, [v.numero]: r }));
      if (r.integro) this.avisos.ok(`Versión ${v.numero}: íntegra.`);
      else this.avisos.error(`Versión ${v.numero}: ${r.detalle}`);
      void this.recargarHistorial();
    } finally {
      this.verificando.set(null);
    }
  }

  /** Nueva versión sin firma digital que espera que la persona la acepte o la rechace. */
  protected readonly versionSinFirma = signal<File | null>(null);

  /** Revisa las firmas antes de subir la versión: firmas no válidas la rechazan; sin firma, la persona decide. */
  async nuevaVersion(archivo: File | undefined): Promise<void> {
    if (!archivo) return;
    this.versionSinFirma.set(null);
    this.subiendo.set(true);
    try {
      const r = await revisarFirmas(this.http, archivo);
      if (rechazaArchivo(r)) { this.avisos.error(r.mensaje); return; }
      if (r.estado === 'sin_firma') { this.versionSinFirma.set(archivo); return; }
    } catch (e) {
      this.avisos.error(mensajeError(e));
      return;
    } finally {
      this.subiendo.set(false);
    }
    await this.subirVersion(archivo);
  }

  protected async aceptarVersionSinFirma(): Promise<void> {
    const f = this.versionSinFirma();
    this.versionSinFirma.set(null);
    if (f) await this.subirVersion(f);
  }

  private async subirVersion(archivo: File): Promise<void> {
    const form = new FormData();
    form.append('archivo', archivo, archivo.name);
    if (this.comentario().trim()) form.append('comentario', this.comentario().trim());
    this.subiendo.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ numero: number }>(`/api/documentos/${this.id()}/versiones`, form));
      this.avisos.ok(`Versión ${r.numero} registrada y cifrada.`);
      this.comentario.set('');
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.subiendo.set(false);
    }
  }

  async abrirBorrar(): Promise<void> {
    this.borrable.set(null);
    this.motivoBorrar.set('');
    this.dlgBorrar()?.nativeElement.showModal();
    try { this.borrable.set(await firstValueFrom(this.http.get<{ borrable: boolean; motivo: string | null }>(`/api/documentos/${this.id()}/borrable`))); }
    catch (e) { this.borrable.set({ borrable: false, motivo: mensajeError(e) }); }
  }

  async borrar(): Promise<void> {
    this.borrando.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/documentos/${this.id()}/borrar`, { motivo: this.motivoBorrar().trim() || null }));
      this.dlgBorrar()?.nativeElement.close();
      this.avisos.ok('Documento enviado a la papelera. Puede restaurarlo desde Papelera.');
      await this.router.navigateByUrl('/papelera');
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.borrando.set(false);
    }
  }

  abrirAnular(): void {
    this.motivo.set('');
    this.dlgAnular()?.nativeElement.showModal();
  }

  async anular(): Promise<void> {
    try {
      await firstValueFrom(this.http.post(`/api/documentos/${this.id()}/anular`, { motivo: this.motivo() }));
      this.dlgAnular()?.nativeElement.close();
      this.avisos.aviso('Documento anulado. Se conserva con su historial completo.');
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected ver(v: VersionDocumento): void {
    this.viendo.set(this.viendo()?.numero === v.numero ? null : v);
    if (this.viendo()) setTimeout(() => document.getElementById('visor-doc')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
    setTimeout(() => void this.recargarHistorial(), 1500);
  }

  protected abrirComparar(): void {
    const vs = this.vigentes();
    if (vs.length < 2) return;
    this.cmpB.set(vs[0].numero);
    this.cmpA.set(vs[1].numero);
    this.comparacion.set(null);
    this.dlgComparar()?.nativeElement.showModal();
    void this.comparar();
  }

  protected async comparar(): Promise<void> {
    if (this.cmpA() === this.cmpB()) { this.comparacion.set(null); return; }
    this.comparando.set(true);
    try {
      this.comparacion.set(await firstValueFrom(this.http.get<{ a: LadoComparacion; b: LadoComparacion }>(`/api/documentos/${this.id()}/comparar`,
        { params: { a: this.cmpA(), b: this.cmpB() } })));
    } catch (e) {
      this.avisos.error(mensajeError(e, 'No se pudieron comparar las versiones.'));
    } finally {
      this.comparando.set(false);
    }
  }

  protected async abrirEditar(): Promise<void> {
    const d = this.doc();
    if (!d) return;
    this.erroresEd.set({});
    this.ed.set({
      titulo: d.titulo, asunto: d.asunto ?? '', tipoDocumental: d.tipoDocumental, nivelAcceso: d.nivelAcceso, soporte: d.soporte ?? '',
      canalRecepcion: d.canalRecepcion ?? '', remitente: d.remitente ?? '', destinatario: d.destinatario ?? '', fechaDocumento: d.fechaDocumento ?? '',
      palabrasClave: d.palabrasClave ?? '', unidadId: d.unidadId ?? '', serie: d.serie ?? '', motivo: '',
      areaProductoraId: d.areaProductoraId ?? '', procesoProductorId: d.procesoProductorId ?? '',
      esCorrespondencia: d.esCorrespondencia === true ? 'si' : d.esCorrespondencia === false ? 'no' : '',
      unidadesDestino: (d.unidadesDestino ?? []).map((u) => u.id),
      actuales: [
        ...(d.areaProductoraId ? [{ id: d.areaProductoraId, codigo: '', ruta: d.areaProductora ?? '' }] : []),
        ...(d.procesoProductorId ? [{ id: d.procesoProductorId, codigo: '', ruta: d.procesoProductor ?? '' }] : []),
      ],
    });
    this.dlgEditar()?.nativeElement.showModal();
    await Promise.all([
      this.listaTipos().length ? null : this.catalogos.lista('tipo_documental').then((l) => this.listaTipos.set(l)),
      this.listaNiveles().length ? null : this.catalogos.lista('nivel_acceso').then((l) => this.listaNiveles.set(l)),
      this.listaSoportes().length ? null : this.catalogos.lista('soporte').then((l) => this.listaSoportes.set(l)),
      this.listaCanales().length ? null : this.catalogos.lista('canal_recepcion').then((l) => this.listaCanales.set(l)),
      this.unidades().length ? null : firstValueFrom(this.http.get<Unidad[]>('/api/unidades')).then((u) => this.unidades.set(u.filter((x) => x.activa))).catch(() => null),
      this.series().length || d.expedienteId ? null : this.seriesSrv.lista().then((s) => this.series.set(s)).catch(() => null),
    ]);
  }

  protected campoEd<K extends keyof Edicion>(k: K, v: Edicion[K]): void {
    this.ed.update((e) => (e ? { ...e, [k]: v } : e));
  }

  protected async guardarEdicion(): Promise<void> {
    const e = this.ed();
    if (!e) return;
    const vacio = (s: string) => (s.trim() ? s.trim() : null);
    const reclasifico = this.reclasifica();
    const faltan: Record<string, string> = {};
    if (!e.esCorrespondencia) faltan['esCorrespondencia'] = 'Indique si el documento es correspondencia.';
    if (e.esCorrespondencia === 'si' && !e.remitente.trim()) faltan['remitente'] = 'Es correspondencia: indique de quién es (De).';
    if (e.esCorrespondencia === 'si' && !e.destinatario.trim()) faltan['destinatario'] = 'Es correspondencia: indique para quién es (Para).';
    if (!e.unidadesDestino.length) faltan['unidadesDestino'] = 'Indique al menos una unidad destino.';
    if (Object.keys(faltan).length) { this.erroresEd.set(faltan); return; }
    this.guardando.set(true);
    this.erroresEd.set({});
    try {
      await firstValueFrom(this.http.put(`/api/documentos/${this.id()}`, {
        titulo: e.titulo.trim(), asunto: vacio(e.asunto), tipoDocumental: e.tipoDocumental, nivelAcceso: e.nivelAcceso, soporte: vacio(e.soporte),
        canalRecepcion: vacio(e.canalRecepcion), remitente: vacio(e.remitente), destinatario: vacio(e.destinatario), fechaDocumento: vacio(e.fechaDocumento),
        palabrasClave: vacio(e.palabrasClave), unidadId: vacio(e.unidadId), serie: vacio(e.serie), motivo: vacio(e.motivo),
        areaProductoraId: vacio(e.areaProductoraId), procesoProductorId: vacio(e.procesoProductorId),
        esCorrespondencia: e.esCorrespondencia === 'si', unidadesDestino: e.unidadesDestino,
      }));
      this.dlgEditar()?.nativeElement.close();
      this.avisos.ok(reclasifico ? 'Documento reclasificado. El cambio quedó en la bitácora.' : 'Ficha actualizada.');
      await this.cargar();
    } catch (err) {
      this.erroresEd.set(erroresCampo(err));
      this.avisos.error(mensajeError(err));
    } finally {
      this.guardando.set(false);
    }
  }

  protected abrirMover(): void {
    this.destino.set('');
    this.motivoMover.set('');
    this.dlgMover()?.nativeElement.showModal();
  }

  protected async mover(): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.post<{ folio: number | null }>(`/api/documentos/${this.id()}/mover`,
        { expedienteId: this.destino() || null, motivo: this.motivoMover().trim() }));
      this.dlgMover()?.nativeElement.close();
      this.avisos.ok(r.folio ? `Documento trasladado: folio ${r.folio} en el nuevo expediente.` : 'El documento quedó sin expediente.');
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async bloqueo(): Promise<void> {
    const d = this.doc();
    if (!d) return;
    const motivo = prompt(d.bloqueoLegal ? 'Motivo para levantar el bloqueo legal (mínimo 10 caracteres):' : 'Motivo del bloqueo legal (orden judicial, auditoría…; mínimo 10 caracteres):');
    if (motivo === null) return;
    try {
      await firstValueFrom(this.http.post(`/api/documentos/${d.id}/bloqueo`, { activo: !d.bloqueoLegal, motivo }));
      this.avisos.ok(d.bloqueoLegal ? 'Bloqueo legal levantado.' : 'Bloqueo legal activado.');
      await this.cargar();
    } catch (err) {
      this.avisos.error(erroresCampo(err)['motivo'] ?? mensajeError(err));
    }
  }

  volver(): void {
    if (history.length > 1) history.back();
    else void this.router.navigate(['/buscar']);
  }

  private async recargarHistorial(): Promise<void> {
    this.historial.set(await firstValueFrom(this.http.get<EventoHistorial[]>(`/api/documentos/${this.id()}/historial`)));
  }

  protected firmasDe(numero: number): Firma[] {
    return this.firmas().filter((f) => f.versionNumero === numero);
  }

  protected yaFirme(numero: number): boolean {
    const yo = this.sesion.usuario()?.nombreCompleto;
    return this.firmas().some((f) => f.versionNumero === numero && f.nombreFirmante === yo);
  }

  protected firmar(v: VersionDocumento, calidad: 'Firma' | 'VistoBueno'): void {
    this.reaut()?.pedir(`${calidad === 'Firma' ? 'Firma' : 'Visto bueno'} de la versión ${v.numero} (${v.nombreArchivo}). El archivo no se modifica: se sella su huella.`,
      async (c: CredencialFirma) => {
        const r = await firstValueFrom(this.http.post<{ codigoVerificacion: string }>(`/api/documentos/${this.id()}/versiones/${v.numero}/firmar`, { calidad, ...c }));
        this.avisos.ok(`Firmado. Código de verificación ${r.codigoVerificacion}.`);
        await this.cargar();
      });
  }

  protected async firmarDigital(v: VersionDocumento, calidad: 'Firma' | 'VistoBueno'): Promise<void> {
    let sesion: SesionFirmaCreada;
    try {
      sesion = await firstValueFrom(this.http.post<SesionFirmaCreada>(`/api/documentos/${this.id()}/versiones/${v.numero}/firma-digital`, { calidad }));
    } catch (e) {
      this.avisos.error(mensajeError(e));
      return;
    }
    this.agente()?.abrir<number>({
      sesion,
      consultar: async () => {
        const estado = await firstValueFrom(this.http.get<EstadoSesionFirma>(`/api/firma-digital/sesiones/${sesion.id}`));
        return { estado, resultado: estado.estado === 'Completada' ? estado.versionResultado ?? undefined : undefined };
      },
      cancelar: async () => { await firstValueFrom(this.http.post(`/api/firma-digital/sesiones/${sesion.id}/cancelar`, {})); },
      alTerminar: (version) => {
        this.avisos.ok(`Firma digital certificada incrustada: versión ${version}.`);
        void this.cargar();
      },
    }, 'La firma se incrustó en el PDF (PAdES B-LTA) y se validó. El documento firmado quedó como versión nueva.');
  }

  // ───────────── Firma con RÚBRICA ─────────────

  protected readonly rubrica = signal<FirmaRubrica | null>(null);
  /** Esta persona ya firmó el documento con RÚBRICA: no se ofrece firmar otra vez (el servidor tampoco lo permite). */
  protected readonly firmadoRubrica = computed(() => this.rubricaCompletada() || this.rubrica()?.estado === 'Completada');
  private readonly rubricaCompletada = signal(false);
  protected readonly iniciandoRubrica = signal(false);
  private sondeoRubrica: ReturnType<typeof setInterval> | null = null;

  constructor() {
    // El sondeo de RÚBRICA se detiene al salir de la ficha (inject solo vale en el contexto de construcción).
    inject(DestroyRef).onDestroy(() => this.detenerSondeo());
  }

  /**
   * Crea el trámite en RÚBRICA y abre la firma en otra pestaña (la ventana se abre dentro del clic para que el navegador no
   * la bloquee). El resultado se consulta al servidor: lo que diga la pestaña de RÚBRICA no cuenta.
   */
  protected async firmarRubrica(v: VersionDocumento): Promise<void> {
    const ventana = window.open('', '_blank');
    this.iniciandoRubrica.set(true);
    try {
      const r = await firstValueFrom(this.http.post<FirmaRubrica>(`/api/documentos/${this.id()}/versiones/${v.numero}/firma-rubrica`, { calidad: 'Firma' }));
      this.rubrica.set(r);
      if (ventana && r.urlFirma) { ventana.opener = null; ventana.location.href = r.urlFirma; }
      else ventana?.close();
      this.sondear();
    } catch (e) {
      ventana?.close();
      this.avisos.error(mensajeError(e));
    } finally {
      this.iniciandoRubrica.set(false);
    }
  }

  private sondear(): void {
    this.detenerSondeo();
    const inicio = Date.now();
    this.sondeoRubrica = setInterval(() => {
      if (Date.now() - inicio > 30 * 60_000) { this.detenerSondeo(); return; }
      void this.consultarRubrica(true);
    }, 6000);
  }

  private detenerSondeo(): void {
    if (this.sondeoRubrica) clearInterval(this.sondeoRubrica);
    this.sondeoRubrica = null;
  }

  protected async consultarRubrica(silencioso = false): Promise<void> {
    const actual = this.rubrica();
    if (!actual) return;
    try {
      const r = await firstValueFrom(this.http.get<FirmaRubrica>(`/api/firma-rubrica/${actual.id}`));
      this.rubrica.set({ ...r, urlFirma: actual.urlFirma });
      if (r.estado === 'Pendiente') { if (!silencioso) this.avisos.ok('RÚBRICA todavía no registra la firma. Termine en su pestaña y vuelva a comprobar.'); return; }
      this.detenerSondeo();
      if (r.estado === 'Completada') {
        this.avisos.ok(`Documento firmado con RÚBRICA: versión ${r.versionResultado}.`);
        this.rubrica.set(null);
        await this.cargar();
      }
    } catch (e) {
      if (!silencioso) this.avisos.error(mensajeError(e));
    }
  }

  protected async cancelarRubrica(): Promise<void> {
    const actual = this.rubrica();
    if (!actual || !await preguntar('¿Cancelar el trámite de firma en RÚBRICA?')) return;
    try {
      this.rubrica.set(await firstValueFrom(this.http.post<FirmaRubrica>(`/api/firma-rubrica/${actual.id}/cancelar`, {})));
      this.detenerSondeo();
      this.rubrica.set(null);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  /** Al abrir la ficha, retoma un trámite pendiente de esta persona (por ejemplo, al volver de RÚBRICA). */
  private async retomarRubrica(): Promise<void> {
    if (!this.config.firmaRubrica()) return;
    try {
      const l = await firstValueFrom(this.http.get<FirmaRubrica[]>(`/api/documentos/${this.id()}/firma-rubrica`));
      this.rubricaCompletada.set(l.some((x) => x.estado === 'Completada'));
      const pendiente = l.find((x) => x.estado === 'Pendiente');
      if (pendiente) { this.rubrica.set(pendiente); await this.consultarRubrica(true); if (this.rubrica()?.estado === 'Pendiente') this.sondear(); }
    } catch { /* sin trámites */ }
  }

  /** Firma remota: el navegador va a la página del proveedor (que pide su PIN u OTP) y vuelve a la ficha. */
  protected async firmarRemota(v: VersionDocumento): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.post<{ url: string }>(`/api/documentos/${this.id()}/versiones/${v.numero}/firma-remota`, {}, { withCredentials: true }));
      window.location.assign(r.url);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async validarFirmas(v: VersionDocumento): Promise<void> {
    this.validando.set(v.numero);
    try {
      this.validacion.set(await firstValueFrom(this.http.post<VerificacionPdf>(`/api/documentos/${this.id()}/versiones/${v.numero}/validar-firmas`, {})));
      this.dlgValidacion()?.nativeElement.showModal();
      void this.recargarHistorial();
    } catch (e) {
      this.avisos.error(mensajeError(e, 'No se pudieron validar las firmas.'));
    } finally {
      this.validando.set(null);
    }
  }

  protected distribuido(n: number): void {
    this.avisos.ok(`Distribuido a ${n} destino(s).`);
    void this.cargar();
  }

  protected icono(accion: string): string {
    if (accion.includes('firma_certificada') || accion.includes('firma_digital')) return 'shield-check';
    if (accion.includes('firma') || accion.includes('emision')) return 'pen-line';
    if (accion.includes('distribucion') || accion.includes('recibo') || accion.includes('atencion')) return 'send';
    if (accion.includes('descarga') || accion.includes('visualizacion')) return 'download';
    if (accion.includes('verificacion')) return 'shield-check';
    if (accion.includes('anulacion')) return 'circle-alert';
    if (accion.includes('version')) return 'file-plus-2';
    if (accion.includes('reclasificacion')) return 'shield-alert';
    if (accion.includes('traslado')) return 'folder-input';
    if (accion.includes('comparacion')) return 'git-compare';
    if (accion.includes('consulta')) return 'eye';
    return 'pen-line';
  }
}
