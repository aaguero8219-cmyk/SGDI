import { CapturaPendiente } from '@core/captura-pendiente';
import { HttpClient, HttpEventType } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, viewChild } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ConfiguracionService } from '@core/configuracion.service';
import { CatalogosService, OpcionExpediente, tamanoLegible } from '@core/documentos';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { ElementoCatalogo } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { Icono } from '@shared/icono';
import { Productor } from '@shared/productor';
import { ProductorService, seriesPorProductor } from '@core/estructura';
import { Destinos } from '../recepcion/distribuir';
import { OpcionSerie, SeriesService } from '@core/archivo';
import { IaService, SugerenciaIa } from '@core/ia.service';
import { Selector } from '@shared/selector';
import { Corresponsales } from '@shared/corresponsales';
import { FuentesService, opcionDe, opcionesSeries } from '@core/fuentes';
import { RevisionFirmas, rechazaArchivo, revisarFirmas } from '@core/revision-firmas';
import { CamposTipo } from '@shared/campos-tipo';

import { hoyLocal } from '@core/hoy';
import { guardarUsado, leerUsados } from '@core/tipos-usados';
interface Datos {
  titulo: string; asunto: string; tipoDocumental: string; nivelAcceso: string; soporte: string; canalRecepcion: string;
  remitente: string; destinatario: string; fechaDocumento: string; palabrasClave: string; expedienteId: string; serie: string;
  areaProductoraId: string; procesoProductorId: string;
  /** '' mientras no se indique: todo documento debe decir si es correspondencia. */
  esCorrespondencia: '' | 'si' | 'no'; unidadesDestino: string[];
  /** Número que le dio el remitente (detecta registros repetidos). */
  numeroRemitente: string;
}
interface Duplicados { visibles: { id: string; codigo: string; titulo: string; remitente: string | null; creadoEn: string; motivo: string }[]; sinAcceso: number; }

@Component({
  selector: 'app-captura',
  imports: [FormsModule, RouterLink, Icono, Destinos, Productor, Selector, Corresponsales, DatePipe, CamposTipo],
  templateUrl: './captura.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Captura {
  protected readonly expAbiertos = inject(FuentesService).expedientes({ estado: 'Abierto' });
  protected readonly fuenteUnidades = inject(FuentesService).unidades();
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly avisos = inject(NotificacionesService);
  private readonly catalogos = inject(CatalogosService);
  protected readonly config = inject(ConfiguracionService);
  private readonly sesion = inject(SesionService);
  private readonly ruta = inject(ActivatedRoute).snapshot.queryParamMap;
  /** Modo recepción: correspondencia entrante con canal y remitente obligatorios, y distribución inmediata. */
  protected readonly recepcion = this.ruta.get('recepcion') === '1';
  protected readonly destinos = viewChild(Destinos);

  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly niveles = signal<ElementoCatalogo[]>([]);
  protected readonly soportes = signal<ElementoCatalogo[]>([]);
  protected readonly canales = signal<ElementoCatalogo[]>([]);
  protected readonly expedientes = signal<OpcionExpediente[]>([]);
  protected readonly series = signal<OpcionSerie[]>([]);
  private readonly seriesSrv = inject(SeriesService);

  protected readonly datos = signal<Datos>({
    titulo: '', asunto: '', tipoDocumental: '', nivelAcceso: 'INT', soporte: 'ELE', canalRecepcion: '', remitente: '', destinatario: '',
    fechaDocumento: hoyLocal(), palabrasClave: '', expedienteId: this.ruta.get('expediente') ?? '', serie: '',
    areaProductoraId: '', procesoProductorId: '',
    // Lo que entra por Recepción es correspondencia.
    esCorrespondencia: this.recepcion ? 'si' : '', unidadesDestino: [], numeroRemitente: '',
  });
  /** Datos propios del tipo documental (n.º de factura, monto…), según lo que defina la administración. */
  protected readonly metadatos = signal<Record<string, string>>({});
  private readonly camposTipo = viewChild(CamposTipo);
  protected readonly esCorr = computed(() => this.datos().esCorrespondencia === 'si');
  protected readonly tipoActual = computed(() => this.tipos().find((t) => t.codigo === this.datos().tipoDocumental) ?? null);
  /** Tipos que esta persona registró hace poco (en este navegador), para elegirlos con un clic. */
  private readonly usados = signal<string[]>(leerUsados());
  protected readonly recientes = computed(() => this.tipos().length > 4
    ? this.usados().map((c) => this.tipos().find((t) => t.codigo === c)).filter((t): t is ElementoCatalogo => !!t).slice(0, 5) : []);
  protected readonly masAbierto = signal(false);
  protected readonly resumenMas = computed(() => {
    const d = this.datos();
    const nivel = this.niveles().find((n) => n.codigo === d.nivelAcceso)?.nombre ?? d.nivelAcceso;
    const exp = this.exigirExpediente() ? null : d.expedienteId ? 'En expediente' : 'Sin expediente';
    const soporte = this.soportes().find((x) => x.codigo === d.soporte)?.nombre;
    return [nivel, exp, soporte].filter(Boolean).join(' · ');
  });
  /** Remitente, asunto y tipo: con ellos las reglas de distribución sugieren destinos (solo en recepción). */
  private readonly claveReglas = computed(() => { const d = this.datos(); return `${d.remitente.trim()}|${(d.asunto || d.titulo).trim()}|${d.tipoDocumental}`; });
  private temporizadorReglas: ReturnType<typeof setTimeout> | undefined;
  private readonly reglas = effect(() => {
    const k = this.claveReglas();
    if (!this.recepcion) return;
    clearTimeout(this.temporizadorReglas);
    this.temporizadorReglas = setTimeout(() => {
      const [remitente, asunto, tipo] = k.split('|');
      void this.destinos()?.sugerirPara(remitente!, asunto!, tipo!);
    }, 600);
  });
  protected readonly archivo = signal<File | null>(null);
  /** Revisión automática de las firmas del archivo elegido. */
  protected readonly revision = signal<RevisionFirmas | null>(null);
  protected readonly revisando = signal(false);
  /** La persona aceptó registrar un documento que no trae firma digital. */
  protected readonly sinFirmaAceptado = signal(false);
  protected readonly ia = inject(IaService);
  protected readonly sugiriendo = signal(false);
  protected readonly sugerencia = signal<SugerenciaIa | null>(null);
  /** Preferencia de cada persona (en este navegador): pedir la sugerencia apenas elige el archivo, sin apretar el botón. */
  protected readonly sugerirSolo = signal(localStorage.getItem('sgdi.ia.sugerir-solo') === '1');
  protected cambiarSugerirSolo(v: boolean): void {
    this.sugerirSolo.set(v);
    localStorage.setItem('sgdi.ia.sugerir-solo', v ? '1' : '0');
  }
  protected readonly encima = signal(false);
  protected readonly progreso = signal<number | null>(null);
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly tamano = tamanoLegible;

  protected readonly maxMb = computed(() => Number(this.config.parametros()['almacenamiento.tamano_maximo_mb'] ?? 50));
  protected readonly extensiones = computed(() => (this.config.parametros()['almacenamiento.extensiones_permitidas'] ?? '').split(',').map((e) => e.trim()).filter(Boolean));
  protected readonly exigirExpediente = computed(() => this.config.parametros()['documentos.exigir_expediente'] === 'true');
  private readonly productor = inject(ProductorService);
  /** Series del productor elegido primero (o solas, si la organización lo exige). */
  protected readonly seriesAgr = computed(() => seriesPorProductor(this.series(), this.productor.opciones(), this.datos().areaProductoraId, this.datos().procesoProductorId));
  protected readonly optSeriesAgr = computed(() => opcionesSeries(this.seriesAgr()));
  protected readonly nivelesPermitidos = computed(() => this.niveles().filter((n) => n.codigo !== 'RES' || this.sesion.tiene('documentos.restringidos')));

  constructor() {
    const pendiente = inject(CapturaPendiente).tomar();
    if (pendiente) queueMicrotask(() => this.elegir(pendiente));
    void this.ia.cargar();
    void this.seriesSrv.lista().then((s) => this.series.set(s)).catch(() => null);
    void Promise.all([
      this.catalogos.lista('tipo_documental').then((l) => this.tipos.set(l)),
      this.catalogos.lista('nivel_acceso').then((l) => this.niveles.set(l)),
      this.catalogos.lista('soporte').then((l) => this.soportes.set(l)),
      this.catalogos.lista('canal_recepcion').then((l) => this.canales.set(l)),
    ]);
  }

  /** Pide a la IA título, asunto, tipo, serie y otros datos; solo llena lo que está vacío. */
  protected async sugerir(): Promise<void> {
    const f = this.archivo();
    if (!f) return;
    this.sugiriendo.set(true);
    const form = new FormData();
    form.append('archivo', f, f.name);
    form.append('nivelAcceso', this.datos().nivelAcceso);
    if (this.datos().tipoDocumental) form.append('tipoDocumental', this.datos().tipoDocumental);
    try {
      const s = await firstValueFrom(this.http.post<SugerenciaIa>('/api/ia/sugerencias', form));
      this.sugerencia.set(s);
      this.datos.update((d) => ({
        ...d,
        titulo: d.titulo || s.titulo || '', asunto: d.asunto || s.asunto || '', tipoDocumental: d.tipoDocumental || s.tipoDocumental || '',
        serie: d.expedienteId ? d.serie : d.serie || s.serie || '', palabrasClave: d.palabrasClave || s.palabrasClave || '',
        remitente: d.remitente || s.remitente || '', destinatario: d.destinatario || s.destinatario || '', fechaDocumento: s.fechaDocumento ?? d.fechaDocumento,
        numeroRemitente: d.numeroRemitente || s.numeroRemitente || '',
        unidadesDestino: d.unidadesDestino.length ? d.unidadesDestino : (s.unidadesDestino ?? []),
      }));
      // Datos propios del tipo (n.º de factura, monto…): solo llena los que la persona no escribió.
      if (s.metadatos) { const m = s.metadatos; this.metadatos.update((x) => { const r = { ...x }; for (const k of Object.keys(m)) if (!(r[k] ?? '').trim()) r[k] = m[k]; return r; }); }
      // En recepción, si ninguna regla sugirió destinos y no se eligieron a mano, la IA propone a quién distribuirlo.
      if (this.recepcion && s.unidadesDestino?.length) this.destinos()?.proponerUnidades(s.unidadesDestino);
    } catch (e) {
      this.errores.update((x) => ({ ...x, archivo: mensajeError(e) }));
    } finally {
      this.sugiriendo.set(false);
    }
  }

  protected campo<K extends keyof Datos>(k: K, v: Datos[K]): void {
    this.datos.update((d) => ({ ...d, [k]: v }));
    this.errores.update((e) => ({ ...e, [k]: '' }));
  }

  protected soltar(ev: DragEvent): void {
    ev.preventDefault();
    this.encima.set(false);
    const f = ev.dataTransfer?.files?.[0];
    if (f) this.elegir(f);
  }

  protected elegir(f: File | undefined | null): void {
    if (!f) return;
    const ext = f.name.split('.').pop()?.toLowerCase() ?? '';
    if (this.extensiones().length && !this.extensiones().includes(ext)) {
      this.errores.update((e) => ({ ...e, archivo: `El tipo «.${ext}» no está permitido.` }));
      return;
    }
    if (f.size > this.maxMb() * 1024 * 1024) {
      this.errores.update((e) => ({ ...e, archivo: `El archivo supera el máximo de ${this.maxMb()} MB.` }));
      return;
    }
    this.errores.update((e) => ({ ...e, archivo: '' }));
    this.archivo.set(f);
    this.revision.set(null);
    this.sinFirmaAceptado.set(false);
    if (!this.datos().titulo) this.campo('titulo', f.name.replace(/\.[^.]+$/, '').replace(/[_-]+/g, ' '));
    void this.revisar(f);
    void this.huellaDe(f);
    this.sugerencia.set(null);
    if (this.sugerirSolo() && this.ia.estado()?.configurado && this.ia.permite(this.datos().nivelAcceso)) void this.sugerir();
  }

  /** Huella SHA-256 del archivo elegido (en el navegador), para avisar si ya se registró. */
  private readonly huella = signal<string | null>(null);
  protected readonly duplicados = signal<Duplicados | null>(null);
  private async huellaDe(f: File): Promise<void> {
    this.huella.set(null);
    if (!globalThis.crypto?.subtle || f.size > 200 * 1024 * 1024) return;
    try {
      const h = await crypto.subtle.digest('SHA-256', await f.arrayBuffer());
      if (this.archivo() === f) this.huella.set([...new Uint8Array(h)].map((b) => b.toString(16).padStart(2, '0')).join(''));
    } catch { /* sin huella no se revisa */ }
  }
  private temporizadorDup: ReturnType<typeof setTimeout> | undefined;
  private readonly revisarDuplicados = effect(() => {
    const huella = this.archivo() ? this.huella() : null;
    const numero = this.datos().numeroRemitente.trim();
    clearTimeout(this.temporizadorDup);
    if (!huella && !numero) { this.duplicados.set(null); return; }
    this.temporizadorDup = setTimeout(async () => {
      const r = await firstValueFrom(this.http.post<Duplicados>('/api/documentos/duplicados', { huella, numeroRemitente: numero || null })).catch(() => null);
      this.duplicados.set(r && (r.visibles.length || r.sinAcceso) ? r : null);
    }, 500);
  });

  /** Valida las firmas en cuanto se elige el archivo: una firma no válida lo rechaza; sin firma, la persona decide. */
  private async revisar(f: File): Promise<void> {
    this.revisando.set(true);
    try {
      const r = await revisarFirmas(this.http, f);
      if (this.archivo() !== f) return;
      if (rechazaArchivo(r)) {
        this.archivo.set(null);
        this.revision.set(null);
        this.errores.update((e) => ({ ...e, archivo: r.mensaje }));
        this.avisos.error(r.estado === 'invalida' ? 'Documento rechazado: tiene firmas digitales no válidas.' : r.mensaje);
      } else this.revision.set(r);
    } catch (e) {
      if (this.archivo() !== f) return;
      this.archivo.set(null);
      this.errores.update((x) => ({ ...x, archivo: mensajeError(e) }));
    } finally {
      if (this.archivo() === f || !this.archivo()) this.revisando.set(false);
    }
  }

  /** La persona rechaza ahí mismo el documento sin firma digital. */
  protected rechazarSinFirma(): void {
    this.archivo.set(null);
    this.revision.set(null);
    this.sinFirmaAceptado.set(false);
    this.avisos.ok('Documento rechazado: no se registró.');
  }

  protected registrar(): void {
    // En Recepción, sin unidades destino elegidas se toman las de la distribución.
    if (this.recepcion && !this.datos().unidadesDestino.length) {
      const desdeDistribucion = [...new Set(((this.destinos()?.destinos() ?? []) as { unidadId: string }[]).map((x) => x.unidadId).filter(Boolean))];
      if (desdeDistribucion.length) this.campo('unidadesDestino', desdeDistribucion);
    }
    const d = this.datos();
    const f = this.archivo();
    const errores: Record<string, string> = {};
    if (!f) errores['archivo'] = 'Adjunte el archivo del documento.';
    else if (this.revisando()) errores['archivo'] = 'Espere: se están revisando las firmas del documento.';
    else if (this.revision()?.estado === 'sin_firma' && !this.sinFirmaAceptado()) errores['archivo'] = 'El documento no trae firma digital: acéptelo o recházelo antes de registrarlo.';
    if (!d.titulo.trim() && !d.asunto.trim()) errores['titulo'] = 'Escriba el título o el asunto.';
    if (!d.tipoDocumental) errores['tipoDocumental'] = 'Elija el tipo documental.';
    if (this.exigirExpediente() && !d.expedienteId) errores['expedienteId'] = 'La empresa exige asociar el documento a un expediente.';
    if (this.recepcion && !d.canalRecepcion) errores['canalRecepcion'] = 'Indique por qué canal llegó.';
    if (this.recepcion && !d.remitente.trim()) errores['remitente'] = 'Indique quién lo envía.';
    if (!d.esCorrespondencia) errores['esCorrespondencia'] = 'Indique si el documento es correspondencia.';
    if (d.esCorrespondencia === 'si' && !d.remitente.trim()) errores['remitente'] = 'Es correspondencia: indique de quién es (De).';
    if (d.esCorrespondencia === 'si' && !d.destinatario.trim()) errores['destinatario'] = 'Es correspondencia: indique para quién es (Para).';
    if (!d.unidadesDestino.length) errores['unidadesDestino'] = 'Indique al menos una unidad destino.';
    for (const c of this.camposTipo()?.faltantes() ?? []) errores['metadatos.' + c.clave] = `«${c.etiqueta}» es obligatorio para este tipo documental.`;
    this.errores.set(errores);
    const enMas = ['nivelAcceso', 'serie', 'areaProductoraId', 'procesoProductorId', ...(this.recepcion ? [] : ['canalRecepcion']), ...(this.exigirExpediente() ? [] : ['expedienteId'])];
    if (Object.keys(errores).some((k) => enMas.includes(k))) this.masAbierto.set(true);
    if (Object.keys(errores).length) return;

    const form = new FormData();
    form.append('datos', JSON.stringify({
      titulo: d.titulo.trim() || d.asunto.trim().replace(/\s+/g, ' ').slice(0, 300), asunto: d.asunto || null, tipoDocumental: d.tipoDocumental, nivelAcceso: d.nivelAcceso, soporte: d.soporte || null,
      canalRecepcion: d.canalRecepcion || null, remitente: d.remitente || null, destinatario: d.destinatario || null,
      fechaDocumento: d.fechaDocumento || null, palabrasClave: d.palabrasClave || null, expedienteId: d.expedienteId || null,
      serie: d.expedienteId ? null : d.serie || null,
      areaProductoraId: d.expedienteId ? null : d.areaProductoraId || null, procesoProductorId: d.expedienteId ? null : d.procesoProductorId || null,
      esCorrespondencia: d.esCorrespondencia === 'si', unidadesDestino: d.unidadesDestino, numeroRemitente: d.numeroRemitente.trim() || null,
      metadatos: this.metadatos(),
    }));
    form.append('archivo', f!, f!.name);
    this.progreso.set(0);
    this.http.post<{ id: string; codigo: string }>('/api/documentos', form, { reportProgress: true, observe: 'events' }).subscribe({
      next: (ev) => {
        if (ev.type === HttpEventType.UploadProgress && ev.total) this.progreso.set(Math.round((ev.loaded / ev.total) * 100));
        if (ev.type === HttpEventType.Response && ev.body) void this.terminar(ev.body);
      },
      error: (e: unknown) => {
        this.progreso.set(null);
        const c = erroresCampo(e);
        this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
      },
    });
  }

  private async terminar(r: { id: string; codigo: string }): Promise<void> {
    guardarUsado(this.datos().tipoDocumental);
    const destinos = this.destinos()?.destinos() ?? [];
    if (this.recepcion && destinos.length) {
      try {
        await firstValueFrom(this.http.post(`/api/documentos/${r.id}/distribuciones`, { destinos }));
        this.avisos.ok(`Correspondencia ${r.codigo} registrada y distribuida a ${destinos.length} destino(s).`);
        void this.router.navigate(['/recepcion']);
        return;
      } catch (e) {
        this.avisos.error(`${r.codigo} quedó registrado, pero la distribución falló: ${mensajeError(e)} Distribúyalo desde su ficha.`);
      }
    } else this.avisos.ok(`Documento ${r.codigo} registrado y cifrado.`);
    void this.router.navigate(['/documentos', r.id]);
  }
}

