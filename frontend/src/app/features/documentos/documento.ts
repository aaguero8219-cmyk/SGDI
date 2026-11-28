import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, input, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { CatalogosService, DocumentoDetalle, EventoHistorial, NOMBRES_PROVEEDOR, ResultadoIntegridad, VersionDocumento, descargarProtegido, tamanoLegible } from '@core/documentos';
import { mensajeError } from '@core/interceptor';
import { ElementoCatalogo } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { FechaPipe, HacePipe } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';
import { Distribucion } from '@core/archivo';
import { Distribuir } from '../recepcion/distribuir';
import { Firma } from '@core/produccion';
import { CredencialFirma, Reautenticar } from '@shared/reautenticar';

@Component({
  selector: 'app-documento',
  imports: [FormsModule, RouterLink, Icono, FechaPipe, HacePipe, Nivel, Distribuir, Reautenticar],
  templateUrl: './documento.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Documento {
  /** Id desde la ruta (/documentos/:id). */
  readonly id = input.required<string>();
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly avisos = inject(NotificacionesService);
  private readonly catalogos = inject(CatalogosService);
  protected readonly sesion = inject(SesionService);
  protected readonly tamano = tamanoLegible;
  protected readonly proveedor = (c: string) => NOMBRES_PROVEEDOR[c] ?? c;

  protected readonly doc = signal<DocumentoDetalle | null>(null);
  protected readonly error = signal('');
  protected readonly historial = signal<EventoHistorial[]>([]);
  protected readonly distribuciones = signal<Distribucion[]>([]);
  protected readonly firmas = signal<Firma[]>([]);
  private readonly reaut = viewChild(Reautenticar);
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

  protected readonly tipo = computed(() => this.tipos()[this.doc()?.tipoDocumental ?? '']?.nombre ?? this.doc()?.tipoDocumental);
  protected readonly canal = computed(() => this.canales()[this.doc()?.canalRecepcion ?? '']?.nombre ?? this.doc()?.canalRecepcion ?? '—');
  protected readonly soporte = computed(() => this.soportes()[this.doc()?.soporte ?? '']?.nombre ?? this.doc()?.soporte);
  protected readonly editable = computed(() => this.doc()?.estado === 'Registrado');

  ngOnInit(): void {
    void this.catalogos.mapa('tipo_documental').then((m) => this.tipos.set(m));
    void this.catalogos.mapa('canal_recepcion').then((m) => this.canales.set(m));
    void this.catalogos.mapa('soporte').then((m) => this.soportes.set(m));
    void this.cargar();
  }

  async cargar(): Promise<void> {
    try {
      this.doc.set(await firstValueFrom(this.http.get<DocumentoDetalle>(`/api/documentos/${this.id()}`)));
      this.historial.set(await firstValueFrom(this.http.get<EventoHistorial[]>(`/api/documentos/${this.id()}/historial`)));
      this.distribuciones.set(await firstValueFrom(this.http.get<Distribucion[]>(`/api/documentos/${this.id()}/distribuciones`)).catch(() => []));
      this.firmas.set(await firstValueFrom(this.http.get<Firma[]>(`/api/documentos/${this.id()}/firmas`)).catch(() => []));
    } catch (e) {
      this.error.set(mensajeError(e, 'No se pudo cargar el documento.'));
    }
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

  async nuevaVersion(archivo: File | undefined): Promise<void> {
    if (!archivo) return;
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

  protected distribuido(n: number): void {
    this.avisos.ok(`Distribuido a ${n} destino(s).`);
    void this.cargar();
  }

  protected icono(accion: string): string {
    if (accion.includes('firma') || accion.includes('emision')) return 'pen-line';
    if (accion.includes('distribucion') || accion.includes('recibo') || accion.includes('atencion')) return 'send';
    if (accion.includes('descarga') || accion.includes('visualizacion')) return 'download';
    if (accion.includes('verificacion')) return 'shield-check';
    if (accion.includes('anulacion')) return 'circle-alert';
    if (accion.includes('version')) return 'file-plus-2';
    if (accion.includes('consulta')) return 'eye';
    return 'pen-line';
  }
}
