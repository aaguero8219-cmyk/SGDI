import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { OpcionSerie, SeriesService } from '@core/archivo';
import { CatalogosService } from '@core/documentos';
import { mensajeError } from '@core/interceptor';
import { ElementoCatalogo } from '@core/modelos';
import { SesionService } from '@core/sesion.service';
import { Icono } from '@shared/icono';

/* eslint-disable @typescript-eslint/no-explicit-any */
declare const Office: any;

interface OpcionExpediente { id: string; codigo: string; titulo: string; nivelAcceso: string; }
interface Correo { asunto: string; de: string; fecha: string | null; adjuntos: number; }
interface Archivado { codigo: string; titulo: string; enlace: string; extra: string | null; }

const OFFICE_JS = 'https://appsforoffice.microsoft.com/lib/1/hosted/office.js';
let cargaOffice: Promise<void> | null = null;

/** Carga office.js una sola vez y espera a que el cliente de Office esté listo (fuera de Office, resuelve igual). */
function office(): Promise<void> {
  cargaOffice ??= new Promise<void>((ok) => {
    // office.js anula history.pushState/replaceState (por compatibilidad con IE); sin ellas el enrutador de Angular falla.
    const { pushState, replaceState } = history;
    const restaurar = () => { history.pushState = pushState; history.replaceState = replaceState; };
    const s = document.createElement('script');
    s.src = OFFICE_JS;
    s.onload = () => { restaurar(); if (typeof Office !== 'undefined') Office.onReady(() => { restaurar(); ok(); }); else ok(); };
    s.onerror = () => ok();
    document.head.appendChild(s);
  });
  return cargaOffice;
}

/**
 * Panel de los complementos de Microsoft 365. En Outlook archiva el correo abierto (con sus adjuntos) en un expediente
 * o una serie; en Word guarda el documento que se está editando como documento nuevo de SGDI. Usa la sesión normal de
 * SGDI y los mismos controles de acceso; todo queda en la bitácora.
 */
@Component({
  selector: 'app-office',
  imports: [FormsModule, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="of">
      <header class="of-cab"><span class="of-logo"><img src="/iconos/sgdi-32.png" alt="" width="22" height="22" /></span>
        <div><b>SGDI</b><small>{{ modo() === 'outlook' ? 'Archivar correo' : 'Guardar documento' }}</small></div>
        <span class="of-usuario">{{ sesion.usuario()?.nombreCompleto }}</span></header>

      @if (!listo()) {
        <p class="tenue of-centro"><app-icono nombre="refresh-cw" [tam]="16" class="giro" /> Conectando con {{ modo() === 'outlook' ? 'Outlook' : 'Word' }}…</p>
      } @else if (!enOffice()) {
        <div class="aviso-banda aviso"><app-icono nombre="info" /><div>Este panel se abre desde {{ modo() === 'outlook' ? 'Outlook' : 'Word' }}, con el complemento de SGDI instalado por la persona administradora de Microsoft 365.</div></div>
      } @else if (hecho(); as h) {
        <div class="of-hecho">
          <app-icono nombre="circle-check" [tam]="34" />
          <b>Guardado como {{ h.codigo }}</b><span>{{ h.titulo }}</span>
          @if (h.extra) { <small class="tenue">{{ h.extra }}</small> }
          <a class="btn sec" [href]="h.enlace" target="_blank" rel="noopener">Abrir en SGDI</a>
          <button class="btn fantasma" type="button" (click)="hecho.set(null)">Archivar otro</button>
        </div>
      } @else {
        @if (modo() === 'outlook' && correo(); as c) {
          <div class="of-correo"><b>{{ c.asunto || '(sin asunto)' }}</b><small>De {{ c.de }}{{ c.fecha ? ' · ' + c.fecha : '' }}</small>
            @if (c.adjuntos) { <small><app-icono nombre="files" [tam]="12" /> {{ c.adjuntos }} adjunto(s)</small> }</div>
        }
        @if (modo() === 'word') {
          <label class="campo"><span>Título</span><input [ngModel]="titulo()" (ngModelChange)="titulo.set($event)" maxlength="300" /></label>
          <label class="campo"><span>Tipo documental</span><select [ngModel]="tipo()" (ngModelChange)="tipo.set($event)">
            @for (t of tipos(); track t.codigo) { <option [value]="t.codigo">{{ t.nombre }}</option> }</select></label>
        }
        <fieldset class="of-destino"><legend>¿Dónde se guarda?</legend>
          <label class="of-opcion"><input type="radio" name="dest" [checked]="destino() === 'expediente'" (change)="destino.set('expediente')" />En un expediente</label>
          <label class="of-opcion"><input type="radio" name="dest" [checked]="destino() === 'serie'" (change)="destino.set('serie')" />Suelto, en una serie</label>
        </fieldset>
        @if (destino() === 'expediente') {
          <label class="campo"><span>Buscar expediente</span><input [ngModel]="filtro()" (ngModelChange)="filtro.set($event)" placeholder="Código o título" /></label>
          <ul class="of-lista" role="listbox" aria-label="Expedientes abiertos">
            @for (e of expedientesFiltrados(); track e.id) {
              <li role="option" [attr.aria-selected]="expediente() === e.id" [class.activo]="expediente() === e.id" (click)="elegirExpediente(e)" (keydown.enter)="elegirExpediente(e)" tabindex="0">
                <code>{{ e.codigo }}</code>{{ e.titulo }}</li>
            } @empty { <li class="tenue">No hay expedientes abiertos que coincidan.</li> }
          </ul>
        } @else {
          <label class="campo"><span>Serie</span><select [ngModel]="serie()" (ngModelChange)="elegirSerie($event)">
            <option value="">— Elija la serie —</option>
            @for (s of series(); track s.codigo) { <option [value]="s.codigo">{{ s.codigo }} · {{ s.nombre }}</option> }</select></label>
        }
        <label class="campo"><span>Nivel de acceso</span><select [ngModel]="nivel()" (ngModelChange)="nivel.set($event)">
          @for (n of niveles(); track n.codigo) { <option [value]="n.codigo">{{ n.nombre }}</option> }</select></label>
        @if (modo() === 'outlook') {
          <label class="of-opcion"><input type="checkbox" [ngModel]="adjuntos()" (ngModelChange)="adjuntos.set($event)" />Guardar también los adjuntos como documentos</label>
        }
        @if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
        <button class="btn of-guardar" type="button" (click)="guardar()" [disabled]="guardando() || !puedeGuardar()">
          <app-icono [nombre]="modo() === 'outlook' ? 'archive' : 'save'" [tam]="16" />{{ guardando() ? 'Guardando…' : modo() === 'outlook' ? 'Archivar en SGDI' : 'Guardar en SGDI' }}</button>
      }
    </div>
  `,
})
export class OfficePanel {
  readonly modo = input<'outlook' | 'word'>('outlook');
  protected readonly sesion = inject(SesionService);
  private readonly http = inject(HttpClient);
  private readonly seriesSrv = inject(SeriesService);
  private readonly catalogos = inject(CatalogosService);

  protected readonly listo = signal(false);
  protected readonly enOffice = signal(false);
  protected readonly correo = signal<Correo | null>(null);
  protected readonly expedientes = signal<OpcionExpediente[]>([]);
  protected readonly series = signal<OpcionSerie[]>([]);
  protected readonly niveles = signal<ElementoCatalogo[]>([]);
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly destino = signal<'expediente' | 'serie'>('expediente');
  protected readonly filtro = signal('');
  protected readonly expediente = signal<string | null>(null);
  protected readonly serie = signal('');
  protected readonly nivel = signal('INT');
  protected readonly tipo = signal('OFI');
  protected readonly titulo = signal('');
  protected readonly adjuntos = signal(true);
  protected readonly guardando = signal(false);
  protected readonly error = signal('');
  protected readonly hecho = signal<Archivado | null>(null);

  protected readonly expedientesFiltrados = computed(() => {
    const f = this.filtro().trim().toLowerCase();
    return this.expedientes().filter((e) => !f || e.codigo.toLowerCase().includes(f) || e.titulo.toLowerCase().includes(f)).slice(0, 40);
  });
  protected readonly puedeGuardar = computed(() => (this.destino() === 'expediente' ? !!this.expediente() : !!this.serie())
    && (this.modo() === 'outlook' || this.titulo().trim().length > 0));

  constructor() { void this.iniciar(); }

  private async iniciar(): Promise<void> {
    await office();
    this.enOffice.set(typeof Office !== 'undefined' && !!(Office.context?.host || Office.context?.mailbox));
    const [exps, series, niveles, tipos] = await Promise.all([
      firstValueFrom(this.http.get<OpcionExpediente[]>('/api/expedientes/abiertos')).catch(() => []),
      this.seriesSrv.lista().catch(() => []), this.catalogos.lista('nivel_acceso').catch(() => []), this.catalogos.lista('tipo_documental').catch(() => []),
    ]);
    this.expedientes.set(exps);
    this.series.set(series.filter((s) => s.tipo !== 'Seccion'));
    this.niveles.set(niveles);
    this.tipos.set(tipos);
    if (this.enOffice()) {
      if (this.modo() === 'outlook') this.leerCorreo();
      else this.titulo.set(this.nombreWord());
    }
    this.listo.set(true);
  }

  private leerCorreo(): void {
    const it = Office.context.mailbox?.item;
    if (!it) return;
    const fecha = it.dateTimeCreated ? new Date(it.dateTimeCreated).toLocaleString('es-CR', { dateStyle: 'medium', timeStyle: 'short' }) : null;
    this.correo.set({ asunto: it.subject ?? '', de: it.from?.displayName || it.from?.emailAddress || '', fecha, adjuntos: (it.attachments ?? []).filter((a: any) => !a.isInline).length });
  }

  private nombreWord(): string {
    const url: string = Office.context.document?.url ?? '';
    const nombre = decodeURIComponent(url.split(/[\\/]/).pop() ?? '').replace(/\.docx?$/i, '');
    return nombre || 'Documento de Word';
  }

  protected elegirExpediente(e: OpcionExpediente): void { this.expediente.set(e.id); this.nivel.set(e.nivelAcceso); }
  protected elegirSerie(c: string): void {
    this.serie.set(c);
    const s = this.series().find((x) => x.codigo === c);
    if (s) this.nivel.set(s.nivelAccesoSugerido);
  }

  protected async guardar(): Promise<void> {
    this.guardando.set(true);
    this.error.set('');
    try {
      if (this.modo() === 'outlook') await this.archivarCorreo(); else await this.guardarWord();
    } catch (e) {
      this.error.set(e instanceof Error && !(e as { status?: number }).status ? e.message : mensajeError(e));
    } finally {
      this.guardando.set(false);
    }
  }

  /** El correo completo como .eml (Mailbox 1.14): conserva encabezados, cuerpo y adjuntos tal como llegaron. */
  private async archivarCorreo(): Promise<void> {
    const it = Office.context.mailbox.item;
    if (typeof it?.getAsFileAsync !== 'function') throw new Error('Esta versión de Outlook no permite obtener el correo completo. Actualice Outlook o guarde el correo como .eml y regístrelo en SGDI.');
    const b64 = await new Promise<string>((ok, mal) => it.getAsFileAsync((r: any) => (r.status === 'succeeded' ? ok(r.value) : mal(new Error(r.error?.message ?? 'Outlook no entregó el correo.')))));
    const bytes = Uint8Array.from(atob(b64), (c) => c.charCodeAt(0));
    const form = new FormData();
    form.append('archivo', new Blob([bytes], { type: 'message/rfc822' }), 'correo.eml');
    form.append('datos', JSON.stringify({ expedienteId: this.destino() === 'expediente' ? this.expediente() : null, serie: this.destino() === 'serie' ? this.serie() : null,
      nivelAcceso: this.nivel(), tipoDocumental: 'COR', adjuntos: this.adjuntos() }));
    const r = await firstValueFrom(this.http.post<{ mensaje: { id: string; codigo: string; titulo: string }; adjuntos: unknown[] }>('/api/correo/captura', form));
    this.hecho.set({ codigo: r.mensaje.codigo, titulo: r.mensaje.titulo, enlace: `${location.origin}/documentos/${r.mensaje.id}`,
      extra: r.adjuntos.length ? `Con ${r.adjuntos.length} adjunto(s) registrados en el mismo expediente.` : null });
  }

  /** El documento abierto, en .docx, en porciones de 4 MB (getFileAsync). */
  private async guardarWord(): Promise<void> {
    const archivo = await new Promise<any>((ok, mal) => Office.context.document.getFileAsync(Office.FileType.Compressed, { sliceSize: 4194304 },
      (r: any) => (r.status === 'succeeded' ? ok(r.value) : mal(new Error(r.error?.message ?? 'Word no entregó el documento.')))));
    const partes: Uint8Array[] = [];
    try {
      for (let i = 0; i < archivo.sliceCount; i++) {
        const s = await new Promise<any>((ok, mal) => archivo.getSliceAsync(i, (r: any) => (r.status === 'succeeded' ? ok(r.value) : mal(new Error('No se pudo leer el documento.')))));
        partes.push(new Uint8Array(s.data));
      }
    } finally { archivo.closeAsync(); }
    const nombre = `${this.titulo().trim().replace(/[\\/:*?"<>|]/g, '-').slice(0, 120) || 'documento'}.docx`;
    const form = new FormData();
    form.append('archivo', new Blob(partes as BlobPart[], { type: 'application/vnd.openxmlformats-officedocument.wordprocessingml.document' }), nombre);
    form.append('datos', JSON.stringify({ titulo: this.titulo().trim(), tipoDocumental: this.tipo(), nivelAcceso: this.nivel(), soporte: 'ELE', canalRecepcion: null,
      expedienteId: this.destino() === 'expediente' ? this.expediente() : null, serie: this.destino() === 'serie' ? this.serie() : null }));
    const r = await firstValueFrom(this.http.post<{ id: string; codigo: string }>('/api/documentos', form));
    this.hecho.set({ codigo: r.codigo, titulo: this.titulo().trim(), enlace: `${location.origin}/documentos/${r.id}`, extra: null });
  }
}
