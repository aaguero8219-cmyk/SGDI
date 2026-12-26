import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, output, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { CatalogosService } from '@core/documentos';
import { CalendarioService } from '@core/calendario.service';
import { Destinatario, TipoDistribucion } from '@core/archivo';
import { ConfiguracionService } from '@core/configuracion.service';
import { EtiquetasService } from '@core/etiquetas.service';
import { mensajeError } from '@core/interceptor';
import { Unidad } from '@core/modelos';
import { Icono } from '@shared/icono';
import { OpcionSel, Selector } from '@shared/selector';
import { opcionDe } from '@core/fuentes';
import { DestinosFrecuentesService } from '@core/destinos-frecuentes';

export interface DestinoSugerido { reglaId: string; regla: string; unidadId: string; unidad: string; tipo: TipoDistribucion; plazoDias: number | null; instruccion: string | null; }
export interface FilaDestino { unidadId: string; usuarioId: string; tipo: TipoDistribucion; instruccion: string; fechaLimite: string; }

/** Fecha local (yyyy-MM-dd) a N días de hoy, para la fecha límite sugerida. */
export function fechaEnDias(dias: number): string {
  const d = new Date();
  d.setDate(d.getDate() + dias);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

/**
 * Editor de destinos de una distribución (unidad, persona opcional, trámite o copia, instrucción y fecha límite).
 * Lo usan la recepción de correspondencia y la ficha del documento.
 */
@Component({
  selector: 'app-destinos',
  imports: [FormsModule, Icono, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="destinos">
      @if (sugeridas().length) {
        <div class="aviso-banda info pequeno"><app-icono nombre="signpost" /><div>Destinos sugeridos por las reglas de distribución:
          @for (r of sugeridas(); track r.reglaId; let ultima = $last) { <b>{{ r.unidad }}</b> <span class="tenue">({{ r.regla }})</span>{{ ultima ? '.' : ', ' }} }
          Puede cambiarlos o quitarlos.</div></div>
      }
      @if (frecuentes().length) {
        <div class="tipos-recientes" role="group" aria-label="Destinos que usa más"><span class="pequeno tenue">Los que más usa:</span>
          @for (x of frecuentes(); track x.clave) { <button type="button" class="chip" (click)="agregarVarios([x.clave])" [title]="'Agregar ' + x.nombre">{{ x.nombre }}</button> }
        </div>
      }
      <label class="campo"><span>Agregar destinos</span>
        <app-selector name="rapido" multiple [opciones]="optRapido()" placeholder="Busque unidades o personas y elija varias de una vez"
          [ngModel]="rapido()" (ngModelChange)="agregarVarios($event)" />
        <small class="ayuda">Cada unidad o persona elegida se agrega como un destino; luego ajuste el trámite, la instrucción y la fecha de cada uno.</small></label>
      @for (d of filas(); track $index; let i = $index) {
        <div class="destino">
          <label class="campo"><span>Unidad <em>*</em></span>
            <app-selector [name]="'u' + i" [opciones]="optUnidades()" placeholder="Busque la unidad" [limpiable]="false"
              [ngModel]="d.unidadId" (ngModelChange)="cambiar(i, 'unidadId', $event); cambiar(i, 'usuarioId', '')" /></label>
          <label class="campo"><span>Persona</span>
            <app-selector [name]="'p' + i" [opciones]="porUnidad().get(d.unidadId) ?? []" placeholder="Toda la unidad" [disabled]="!d.unidadId"
              vacio="Nadie en esta unidad." [ngModel]="d.usuarioId" (ngModelChange)="cambiar(i, 'usuarioId', $event)" /></label>
          <label class="campo"><span>Para</span>
            <select [name]="'t' + i" [ngModel]="d.tipo" (ngModelChange)="cambiar(i, 'tipo', $event)">
              @for (t of etq.codigos('tipo_distribucion', tiposDistribucion, d.tipo); track t) { <option [value]="t">{{ etq.nombre('tipo_distribucion', t, t === 'Tramite' ? 'Trámite' : 'Copia informativa') }}</option> }</select></label>
          <label class="campo"><span>Fecha límite</span>
            <input [name]="'f' + i" type="date" [ngModel]="d.fechaLimite" (ngModelChange)="cambiar(i, 'fechaLimite', $event)" [disabled]="d.tipo === 'Copia'" />
            @if (d.tipo !== 'Copia') {
              <span class="plazos-rapidos" role="group" [attr.aria-label]="'Plazos del destino ' + (i + 1)">
                @if (plazoTipo(); as pt) { <button type="button" class="del-tipo" [attr.aria-pressed]="d.fechaLimite === calendario.mas(pt.dias)" (click)="cambiar(i, 'fechaLimite', calendario.mas(pt.dias))" [title]="'Plazo de ' + pt.tipo">{{ pt.tipo }}: {{ pt.dias }}{{ calendario.habiles() ? ' háb.' : ' d' }}</button> }
                @for (n of [3, 5, 10]; track n) { <button type="button" [attr.aria-pressed]="d.fechaLimite === calendario.mas(n)" (click)="cambiar(i, 'fechaLimite', calendario.mas(n))">{{ n }}{{ calendario.habiles() ? ' háb.' : ' d' }}</button> }
              </span>
              @if (calendario.inhabil(d.fechaLimite)) { <small class="ayuda">No es día hábil.</small> }
            }</label>
          <button class="btn fantasma chico" type="button" (click)="quitar(i)" [disabled]="filas().length === 1" [attr.aria-label]="'Quitar el destino ' + (i + 1)"><app-icono nombre="trash-2" [tam]="15" /></button>
          <label class="campo ancho"><span class="sr">Instrucción</span>
            <input [name]="'i' + i" maxlength="1000" placeholder="Instrucción (opcional): qué se espera de quien lo recibe" [ngModel]="d.instruccion" (ngModelChange)="cambiar(i, 'instruccion', $event)" /></label>
        </div>
      }
      <button class="btn sec chico" type="button" (click)="agregar()" style="justify-self:start"><app-icono nombre="plus" [tam]="14" />Otro destino</button>
    </div>
  `,
})
export class Destinos {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfiguracionService);
  protected readonly calendario = inject(CalendarioService);
  protected readonly etq = inject(EtiquetasService).usar('tipo_distribucion');
  protected readonly tiposDistribucion: TipoDistribucion[] = ['Tramite', 'Copia'];
  protected readonly unidades = signal<Unidad[]>([]);
  private readonly personas = signal<Destinatario[]>([]);
  readonly filas = signal<FilaDestino[]>([]);
  private readonly frec = inject(DestinosFrecuentesService);
  /** Los que más usa, sin los que ya están elegidos (hasta seis). */
  protected readonly frecuentes = computed(() => {
    const elegidos = new Set(this.filas().map((f) => (f.usuarioId ? `p:${f.usuarioId}` : f.unidadId)));
    return this.frec.lista().map((d) => {
      const u = this.unidades().find((x) => x.id === d.unidadId);
      const p = d.usuarioId ? this.personas().find((x) => x.id === d.usuarioId) : null;
      return { clave: DestinosFrecuentesService.clave(d), nombre: p ? p.nombre : u ? `${u.nombre} (unidad)` : '' };
    }).filter((x) => x.nombre && !elegidos.has(x.clave)).slice(0, 6);
  });

  constructor() {
    this.frec.cargar();
    this.reiniciar();
    void this.calendario.cargar();
    void firstValueFrom(this.http.get<Unidad[]>('/api/unidades')).then((u) => this.unidades.set(u.filter((x) => x.activa)));
    void firstValueFrom(this.http.get<Destinatario[]>('/api/recepcion/destinatarios')).then((p) => this.personas.set(p)).catch(() => undefined);
  }

  private readonly catalogos = inject(CatalogosService);
  /** Plazo sugerido por el tipo documental del documento (días hábiles), si el tipo lo tiene. */
  protected readonly plazoTipo = signal<{ dias: number; tipo: string } | null>(null);

  private nueva(): FilaDestino {
    const p = this.plazoTipo();
    return { unidadId: '', usuarioId: '', tipo: 'Tramite', instruccion: '',
      fechaLimite: p ? this.calendario.mas(p.dias) : fechaEnDias(Number(this.config.parametro('archivo.distribucion_dias_atencion') ?? 5)) };
  }

  /** Destinos que sugirieron las reglas para el documento abierto. */
  protected readonly sugeridas = signal<DestinoSugerido[]>([]);

  async reiniciar(tipoDocumental?: string | null, documentoId?: string): Promise<void> {
    this.plazoTipo.set(null);
    this.sugeridas.set([]);
    this.filas.set([this.nueva()]);
    if (tipoDocumental) {
      const t = (await this.catalogos.lista('tipo_documental').catch(() => [])).find((x) => x.codigo === tipoDocumental);
      if (t?.plazoDias) {
        this.plazoTipo.set({ dias: t.plazoDias, tipo: t.nombre });
        this.filas.update((l) => l.map((f) => (f.tipo === 'Tramite' ? { ...f, fechaLimite: this.calendario.mas(t.plazoDias!) } : f)));
      }
    }
    if (!documentoId) return;
    this.aplicar(await firstValueFrom(this.http.get<DestinoSugerido[]>(`/api/documentos/${documentoId}/distribuciones/sugeridas`)).catch(() => []));
  }

  /** Al registrar correspondencia: sugiere destinos según remitente, asunto y tipo, mientras no se hayan elegido a mano. */
  async sugerirPara(remitente: string, asunto: string, tipoDocumental: string): Promise<void> {
    if (!remitente.trim() && !asunto.trim() && !tipoDocumental) return;
    if (this.filas().some((f) => f.unidadId) && !this.sugeridas().length) return;
    const r = await firstValueFrom(this.http.post<DestinoSugerido[]>('/api/reglas-distribucion/probar', { remitente, asunto, tipoDocumental: tipoDocumental || null })).catch(() => null);
    if (r === null) return;
    // Si lo actual vino de una sugerencia anterior y nadie lo cambió, se reemplaza.
    const previas = this.sugeridas().map((s) => s.unidadId).join();
    if (this.filas().some((f) => f.unidadId) && this.filas().map((f) => f.unidadId).join() !== previas) return;
    if (!r.length) { if (previas) { this.sugeridas.set([]); this.filas.set([this.nueva()]); } return; }
    this.aplicar(r, true);
  }

  /** Destinos propuestos por la IA: solo si el formulario está vacío. */
  proponerUnidades(ids: string[]): void {
    if (this.filas().some((f) => f.unidadId)) return;
    const validas = ids.filter((id) => this.unidades().some((u) => u.id === id));
    if (validas.length) this.filas.set(validas.map((id) => ({ ...this.nueva(), unidadId: id })));
  }

  private aplicar(r: DestinoSugerido[], reemplazar = false): void {
    // Solo si nadie tocó todavía el formulario.
    if (!r.length || (!reemplazar && this.filas().some((f) => f.unidadId))) return;
    this.sugeridas.set(r);
    this.filas.set(r.map((s) => {
      const f = this.nueva();
      return { ...f, unidadId: s.unidadId, tipo: s.tipo, instruccion: s.instruccion ?? '',
        fechaLimite: s.tipo === 'Copia' ? '' : s.plazoDias ? this.calendario.mas(s.plazoDias) : f.fechaLimite };
    }));
  }

  protected readonly rapido = signal<string[]>([]);
  protected readonly optUnidades = computed(() => this.unidades().map(opcionDe.unidad));
  /** Personas por unidad, para el selector de cada fila. */
  protected readonly porUnidad = computed(() => {
    const m = new Map<string, OpcionSel[]>();
    for (const p of this.personas()) {
      if (!p.unidadId) continue;
      const l = m.get(p.unidadId) ?? [];
      l.push({ id: p.id, etiqueta: p.nombre, icono: 'circle-user' });
      m.set(p.unidadId, l);
    }
    return m;
  });
  /** Unidades y personas juntas para agregar varios destinos de una vez (las personas llevan el prefijo «p:»). */
  protected readonly optRapido = computed<OpcionSel[]>(() => {
    const nombre = new Map(this.unidades().map((u) => [u.id, u.nombre]));
    return [
      ...this.unidades().map((u) => ({ ...opcionDe.unidad(u), detalle: 'Toda la unidad' })),
      ...this.personas().filter((p) => p.unidadId && nombre.has(p.unidadId))
        .map((p) => ({ id: 'p:' + p.id, etiqueta: p.nombre, detalle: nombre.get(p.unidadId!) ?? null, icono: 'circle-user' })),
    ];
  });

  protected agregarVarios(ids: string[]): void {
    const nuevas = ids.map((id) => {
      const f = this.nueva();
      if (id.startsWith('p:')) {
        const p = this.personas().find((x) => x.id === id.slice(2));
        return { ...f, unidadId: p?.unidadId ?? '', usuarioId: p?.id ?? '' };
      }
      return { ...f, unidadId: id };
    }).filter((f) => f.unidadId);
    // Las filas vacías se reemplazan; las ya llenas se conservan.
    this.filas.update((l) => [...l.filter((f) => f.unidadId), ...nuevas]);
    if (!this.filas().length) this.reiniciar();
    queueMicrotask(() => this.rapido.set([]));
  }

  protected cambiar<K extends keyof FilaDestino>(i: number, k: K, v: FilaDestino[K]): void {
    this.filas.update((l) => l.map((f, j) => (j === i ? { ...f, [k]: v } : f)));
  }

  protected agregar(): void {
    this.filas.update((l) => [...l, this.nueva()]);
  }

  protected quitar(i: number): void {
    this.filas.update((l) => l.filter((_, j) => j !== i));
  }

  /** Destinos completos listos para la API (las filas sin unidad se ignoran). */
  destinos(): object[] {
    return this.filas().filter((f) => f.unidadId).map((f) => ({
      unidadId: f.unidadId, usuarioId: f.usuarioId || null, tipo: f.tipo, instruccion: f.instruccion.trim() || null,
      fechaLimite: f.tipo === 'Tramite' && f.fechaLimite ? f.fechaLimite : null,
    }));
  }
}

/** Diálogo para distribuir un documento ya registrado. */
@Component({
  selector: 'app-distribuir',
  imports: [Destinos, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <dialog #dlg aria-labelledby="tit-dist" style="max-width:880px">
      <div class="dlg-cab"><div><h2 id="tit-dist">{{ lote().length > 1 ? 'Redistribuir ' + lote().length + ' documentos' : 'Distribuir ' + codigo() }}</h2>
        <p>Quien lo recibe podrá consultarlo aunque sea confidencial; los restringidos siguen exigiendo su permiso.</p></div>
        <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
      <div class="dlg-cuerpo">
        <app-destinos #dest />
        @if (error()) { <div class="aviso-banda error pequeno" role="alert" style="margin-top:.8rem"><app-icono nombre="circle-alert" /><div style="white-space:pre-line">{{ error() }}</div></div> }
      </div>
      <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
        <button class="btn" type="button" (click)="enviar()" [disabled]="enviando() || !hayDestinos()"><app-icono nombre="send" [tam]="16" />{{ enviando() && lote().length > 1 ? 'Distribuyendo ' + avance() + ' de ' + lote().length + '…' : 'Distribuir' }}</button></div>
    </dialog>
  `,
})
export class Distribuir {
  private readonly http = inject(HttpClient);
  readonly distribuido = output<number>();
  protected readonly dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  protected readonly dest = viewChild.required<Destinos>('dest');
  protected readonly codigo = signal('');
  protected readonly error = signal('');
  protected readonly enviando = signal(false);
  private documentoId = '';
  /** Varios documentos a la vez (desde Mi bandeja): los mismos destinos para todos. */
  protected readonly lote = signal<{ id: string; codigo: string }[]>([]);
  protected readonly avance = signal(0);
  /** Al terminar un lote: cuántos salieron y qué documentos se distribuyeron. */
  readonly distribuidoVarios = output<string[]>();
  protected readonly hayDestinos = computed(() => this.dest().filas().some((f) => f.unidadId));

  abrirVarios(docs: { id: string; codigo: string }[]): void {
    this.lote.set(docs);
    this.documentoId = docs[0]?.id ?? '';
    this.codigo.set(docs[0]?.codigo ?? '');
    this.error.set('');
    void this.dest().reiniciar();
    this.dlg().nativeElement.showModal();
  }

  abrir(documentoId: string, codigo: string, tipoDocumental?: string | null): void {
    this.lote.set([]);
    this.documentoId = documentoId;
    this.codigo.set(codigo);
    this.error.set('');
    void this.dest().reiniciar(tipoDocumental, documentoId);
    this.dlg().nativeElement.showModal();
  }

  protected async enviar(): Promise<void> {
    this.enviando.set(true);
    this.error.set('');
    if (this.lote().length > 1) {
      // Uno por uno (cada distribución con su bitácora y sus avisos); quedan en el diálogo solo los que fallen.
      const destinos = this.dest().destinos();
      const fallos: { d: { id: string; codigo: string }; m: string }[] = [];
      const listos: string[] = [];
      this.avance.set(0);
      for (const d of this.lote()) {
        try { await firstValueFrom(this.http.post(`/api/documentos/${d.id}/distribuciones`, { destinos })); listos.push(d.id); }
        catch (e) {
          const lista = (e as { error?: { errors?: Record<string, string[]> } })?.error?.errors;
          fallos.push({ d, m: lista ? Object.values(lista).flat().join(' ') : mensajeError(e) });
        }
        this.avance.update((n) => n + 1);
      }
      this.enviando.set(false);
      if (listos.length) this.distribuidoVarios.emit(listos);
      if (fallos.length) {
        this.lote.set(fallos.map((f) => f.d));
        this.error.set(`${listos.length ? listos.length + ' distribuidos. ' : ''}No se pudieron distribuir ${fallos.length}:\n` + fallos.map((f) => `${f.d.codigo}: ${f.m}`).join('\n'));
      } else this.dlg().nativeElement.close();
      return;
    }
    try {
      const r = await firstValueFrom(this.http.post<{ distribuidas: number }>(`/api/documentos/${this.documentoId}/distribuciones`, { destinos: this.dest().destinos() }));
      this.dlg().nativeElement.close();
      this.distribuido.emit(r.distribuidas);
    } catch (e) {
      const lista = (e as { error?: { errors?: Record<string, string[]> } })?.error?.errors;
      this.error.set(lista ? Object.values(lista).flat().join('\n') : mensajeError(e));
    } finally {
      this.enviando.set(false);
    }
  }
}
