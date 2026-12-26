import { Pestanas } from '@shared/pestanas';
import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, inject, signal, viewChild, computed } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { ActaDetalle, ActaLista } from '@core/archivo';
import { descargarProtegido } from '@core/documentos';
import { ProductorService } from '@core/estructura';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { OpcionSel, Selector } from '@shared/selector';
import { opcionDe } from '@core/fuentes';

import { preguntar } from '@shared/pregunta';
interface FilaCronograma {
  id: string; anio: number; areaId: string; area: string | null; codigo: string | null; fechaProgramada: string; observaciones: string | null; actaId: string | null;
  acta: string | null; recibida: boolean; estado: 'Programada' | 'Atrasada' | 'En curso' | 'Transferida' | 'Recibida'; listos: number;
}
interface ItemCotejo { expedienteId: string; codigo: string; titulo: string; recibido: boolean; observacion: string; }
const CLASE: Record<string, string> = { Programada: '', Atrasada: 'error', 'En curso': 'aviso', Transferida: 'aviso', Recibida: 'ok' };

/** Cronograma anual de transferencias, lista de remisión, recepción con cotejo en el archivo central e inventarios. */
@Component({
  selector: 'app-transferencias',
  imports: [Pestanas, FormsModule, Icono, Vacio, FechaPipe, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Gestión de archivo</div><h1>Transferencias e inventarios</h1>
        <p>Programe las transferencias de cada área al archivo central, entregue la lista de remisión, coteje la recepción y genere los inventarios documentales y la guía del fondo.</p></div>
    </div>
    <div class="pestanas" appPestanas="panel-transferencias" aria-label="Secciones de transferencias" style="margin-bottom:1rem">
      <button type="button" role="tab" [attr.aria-selected]="pestana() === 'cronograma'" (click)="pestana.set('cronograma')"><app-icono nombre="calendar-clock" [tam]="16" />Cronograma</button>
      <button type="button" role="tab" [attr.aria-selected]="pestana() === 'recepcion'" (click)="cambiar('recepcion')"><app-icono nombre="package-check" [tam]="16" />Recepción</button>
      <button type="button" role="tab" [attr.aria-selected]="pestana() === 'inventarios'" (click)="pestana.set('inventarios')"><app-icono nombre="list-ordered" [tam]="16" />Inventarios</button>
    </div>

    <div id="panel-transferencias">
    @if (pestana() === 'cronograma') {
      <section class="tarjeta">
        <div class="fila-form" style="align-items:end;margin-bottom:1rem">
          <label class="campo"><span>Año</span><input type="number" min="2000" max="2100" [ngModel]="anio()" (ngModelChange)="anio.set(+$event); cargar()" style="max-width:7rem" /></label>
          <label class="campo" style="flex:2;min-width:16rem"><span>Áreas</span>
            <app-selector multiple [opciones]="optAreas()" placeholder="Busque y elija una o varias áreas" [ngModel]="nArea()" (ngModelChange)="nArea.set($event)" /></label>
          <label class="campo"><span>Fecha</span><input type="date" [ngModel]="nFecha()" (ngModelChange)="nFecha.set($event)" /></label>
          <button class="btn" type="button" (click)="programar()" [disabled]="!nArea().length || !nFecha()"><app-icono nombre="plus" [tam]="16" />Programar{{ nArea().length > 1 ? ' ' + nArea().length : '' }}</button>
        </div>
        <div class="tabla-envoltura"><table class="tabla">
          <thead><tr><th>Área</th><th>Fecha</th><th>Listos</th><th>Acta</th><th>Estado</th><th><span class="sr">Acciones</span></th></tr></thead>
          <tbody>
            @for (c of cronograma(); track c.id) {
              <tr><td><b>{{ c.area }}</b><br /><small class="mono tenue">{{ c.codigo }}</small></td>
                <td>{{ c.fechaProgramada | fecha: false }}</td>
                <td>@if (c.listos) { <span class="pastilla aviso" title="Expedientes cerrados con el plazo de gestión vencido">{{ c.listos }}</span> } @else { 0 }</td>
                <td class="mono" style="white-space:nowrap">{{ c.acta ?? '—' }}</td>
                <td><span [class]="'pastilla ' + clase(c.estado)">{{ c.estado }}</span></td>
                <td class="fila-btn">
                  @if (!c.actaId && vinculando() === c.id) {
                    <app-selector style="min-width:16rem" etiqueta="Acta de transferencia" [opciones]="optActas()" placeholder="Busque el acta por código"
                      vacio="No hay actas de transferencia." [ngModel]="actaElegida()" (ngModelChange)="actaElegida.set($event)" />
                    <button class="btn chico" type="button" (click)="vincular(c)" [disabled]="!actaElegida()">Vincular</button>
                    <button class="btn fantasma chico" type="button" (click)="vinculando.set(null)">Cancelar</button>
                  } @else if (!c.actaId) {
                    <button class="btn sec chico" type="button" (click)="abrirVincular(c)">Vincular acta</button>
                    <button class="btn fantasma chico" type="button" (click)="quitar(c)" [attr.aria-label]="'Quitar la transferencia de ' + c.area"><app-icono nombre="trash-2" [tam]="14" /></button>
                  } @else { <button class="btn sec chico" type="button" (click)="remision(c.actaId, c.acta!, 'pdf')"><app-icono nombre="file-down" [tam]="14" />Remisión</button> }
                </td></tr>
            } @empty { <tr><td colspan="6"><app-vacio icono="calendar-clock" titulo="Sin transferencias programadas en {{ anio() }}" /></td></tr> }
          </tbody>
        </table></div>
      </section>
    } @else if (pestana() === 'recepcion') {
      <section class="tarjeta">
        <div class="tarjeta-cab"><div><h2>Transferencias ejecutadas</h2><p>Coteje la lista de remisión con lo que llega al archivo central.</p></div></div>
        <div class="tabla-envoltura"><table class="tabla">
          <thead><tr><th>Acta</th><th>Expedientes</th><th>Ejecutada</th><th><span class="sr">Acciones</span></th></tr></thead>
          <tbody>
            @for (a of actas(); track a.id) {
              <tr><td><b>{{ a.codigo }}</b><br /><small class="tenue">{{ a.tipo === 'Transferencia' ? 'Al archivo central' : 'Al histórico' }}</small></td>
                <td>{{ a.expedientes }}</td><td>{{ a.ejecutadoEn ? (a.ejecutadoEn | fecha: false) : '—' }}</td>
                <td class="fila-btn">
                  <button class="btn fantasma chico" type="button" (click)="remision(a.id, a.codigo, 'xlsx')">Excel</button>
                  <button class="btn sec chico" type="button" (click)="remision(a.id, a.codigo, 'pdf')"><app-icono nombre="file-down" [tam]="14" />Remisión</button>
                  <button class="btn chico" type="button" (click)="abrirRecepcion(a.id)"><app-icono nombre="package-check" [tam]="14" />Recibir</button></td></tr>
            } @empty { <tr><td colspan="4"><app-vacio icono="package-check" titulo="Nada por recibir" texto="Las transferencias ejecutadas aparecen aquí hasta que se reciben." /></td></tr> }
          </tbody>
        </table></div>
      </section>
    } @else {
      <div class="rejilla r-2">
        <section class="tarjeta">
          <div class="tarjeta-cab"><div><h2>Inventario documental</h2><p>De un área o un proceso, con todo lo que está debajo. Solo incluye lo que usted puede ver.</p></div></div>
          <label class="campo"><span>Área productora</span>
            <select [ngModel]="iArea()" (ngModelChange)="iArea.set($event)"><option value="">—</option>
              @for (a of productor.opciones()?.areas ?? []; track a.id) { <option [value]="a.id">{{ a.ruta }}</option> }</select></label>
          <label class="campo"><span>Proceso productor</span>
            <select [ngModel]="iProceso()" (ngModelChange)="iProceso.set($event)"><option value="">—</option>
              @for (a of productor.opciones()?.procesos ?? []; track a.id) { <option [value]="a.id">{{ a.ruta }}</option> }</select></label>
          <label class="campo"><span>Archivo</span>
            <select [ngModel]="iFase()" (ngModelChange)="iFase.set($event)"><option value="">Todos</option><option value="Gestion">De gestión</option><option value="Central">Central</option><option value="Historico">Histórico</option></select></label>
          <div class="fila-btn">
            <button class="btn" type="button" (click)="inventario('pdf')" [disabled]="!iArea() && !iProceso()"><app-icono nombre="file-down" [tam]="16" />PDF</button>
            <button class="btn sec" type="button" (click)="inventario('csv')" [disabled]="!iArea() && !iProceso()">CSV</button>
          </div>
        </section>
        <section class="tarjeta">
          <div class="tarjeta-cab"><div><h2>Guía del fondo</h2><p>La estructura orgánica y la de procesos con sus funciones, series, volumen, fechas extremas y fases. Solo cifras: no incluye títulos.</p></div></div>
          <button class="btn" type="button" (click)="guia()"><app-icono nombre="book-open" [tam]="16" />Descargar la guía</button>
        </section>
      </div>
    }
    </div>

    <dialog #dlgRecepcion aria-labelledby="tit-rec">
      @if (recepcion(); as r) {
        <form (ngSubmit)="recibir()" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-rec">Recepción de {{ r.codigo }}</h2><p>Marque lo recibido. Lo que falte o llegue con diferencias necesita una observación.</p></div>
            <button class="cerrar" type="button" (click)="dlgRecepcion.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            @for (i of items(); track i.expedienteId; let k = $index) {
              <div class="fila-form" style="align-items:center;margin-bottom:.4rem">
                <label class="interruptor pequeno" style="flex:1"><input type="checkbox" [checked]="i.recibido" (change)="item(k, 'recibido', $any($event.target).checked)" />
                  <span><b class="mono">{{ i.codigo }}</b> {{ i.titulo }}</span></label>
                <label class="campo" style="flex:1"><span class="sr">Observación</span>
                  <input [name]="'obs' + k" maxlength="500" placeholder="Observación (caja, folios…)" [ngModel]="i.observacion" (ngModelChange)="item(k, 'observacion', $event)" /></label>
              </div>
            }
            <label class="campo"><span>Observaciones generales</span><textarea name="obs" rows="2" maxlength="2000" [ngModel]="obsGeneral()" (ngModelChange)="obsGeneral.set($event)"></textarea></label>
            @if (error()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlgRecepcion.close()">Cancelar</button>
            <button class="btn" type="submit"><app-icono nombre="package-check" [tam]="16" />Registrar recepción</button></div>
        </form>
      }
    </dialog>
  `,
})
export class Transferencias {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly productor = inject(ProductorService);
  protected readonly dlgRecepcion = viewChild<ElementRef<HTMLDialogElement>>('dlgRecepcion');

  protected readonly pestana = signal<'cronograma' | 'recepcion' | 'inventarios'>('cronograma');
  protected readonly anio = signal(new Date().getFullYear());
  protected readonly cronograma = signal<FilaCronograma[]>([]);
  protected readonly nArea = signal<string[]>([]);
  protected readonly optAreas = computed(() => (this.productor.opciones()?.areas ?? []).map(opcionDe.nodo));
  protected readonly nFecha = signal('');
  protected readonly actas = signal<(ActaLista & { ejecutadoEn?: string | null })[]>([]);
  protected readonly recepcion = signal<ActaDetalle | null>(null);
  protected readonly items = signal<ItemCotejo[]>([]);
  protected readonly obsGeneral = signal('');
  protected readonly error = signal('');
  protected readonly iArea = signal('');
  protected readonly iProceso = signal('');
  protected readonly iFase = signal('');

  protected clase = (e: string) => CLASE[e] ?? '';

  constructor() {
    void this.productor.cargar().catch(() => null);
    void this.cargar();
  }

  protected async cargar(): Promise<void> {
    try {
      this.cronograma.set(await firstValueFrom(this.http.get<FilaCronograma[]>(`/api/transferencias/cronograma?anio=${this.anio()}`)));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async cambiar(p: 'recepcion'): Promise<void> {
    this.pestana.set(p);
    try {
      const l = await firstValueFrom(this.http.get<(ActaLista & { recibidoEn?: string | null })[]>('/api/disposicion/actas'));
      // Por recibir: transferencias y paso al histórico ya ejecutados (el detalle dice si ya se recibieron).
      const candidatas = l.filter((a) => (a.tipo === 'Transferencia' || a.tipo === 'Conservacion') && a.estado === 'Ejecutada');
      const detalles = await Promise.all(candidatas.map((a) => firstValueFrom(this.http.get<ActaDetalle & { recibidoEn?: string | null }>(`/api/disposicion/actas/${a.id}`))));
      this.actas.set(candidatas.filter((_, i) => !detalles[i].recibidoEn).map((a, i) => ({ ...a, ejecutadoEn: detalles[i].ejecutadoEn })));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async programar(): Promise<void> {
    const areas = this.nArea();
    const fallidas: string[] = [];
    for (const areaId of areas) {
      try {
        await firstValueFrom(this.http.post('/api/transferencias/cronograma', { anio: this.anio(), areaId, fechaProgramada: this.nFecha(), observaciones: null }));
      } catch (e) {
        fallidas.push(areaId);
        this.avisos.error(Object.values(erroresCampo(e))[0] ?? mensajeError(e));
      }
    }
    this.nArea.set(fallidas);
    if (!fallidas.length) this.nFecha.set('');
    const hechas = areas.length - fallidas.length;
    if (hechas) this.avisos.ok(hechas === 1 ? 'Transferencia programada.' : `${hechas} transferencias programadas.`);
    await this.cargar();
  }

  protected readonly vinculando = signal<string | null>(null);
  protected readonly actaElegida = signal('');
  private readonly actasTransf = signal<ActaLista[]>([]);
  /** Actas de transferencia, las más recientes primero; las rechazadas no se ofrecen. */
  protected readonly optActas = computed(() => this.actasTransf().filter((a) => a.tipo === 'Transferencia' && a.estado !== 'Rechazada')
    .map((a): OpcionSel => ({ id: a.id, codigo: a.codigo, etiqueta: a.justificacion || 'Acta de transferencia', icono: 'scroll-text',
      detalle: `${a.expedientes} expediente(s) · ${a.estado === 'PorAprobar' ? 'por aprobar' : a.estado.toLowerCase()}` })));

  protected async abrirVincular(c: FilaCronograma): Promise<void> {
    this.actaElegida.set('');
    this.vinculando.set(c.id);
    if (!this.actasTransf().length) {
      try { this.actasTransf.set(await firstValueFrom(this.http.get<ActaLista[]>('/api/disposicion/actas'))); } catch (e) { this.avisos.error(mensajeError(e)); }
    }
  }

  protected async vincular(c: FilaCronograma): Promise<void> {
    if (!this.actaElegida()) return;
    try {
      await firstValueFrom(this.http.post(`/api/transferencias/cronograma/${c.id}/acta`, { actaId: this.actaElegida() }));
      this.vinculando.set(null);
      this.avisos.ok('Acta vinculada.');
      await this.cargar();
    } catch (e) {
      this.avisos.error(Object.values(erroresCampo(e))[0] ?? mensajeError(e));
    }
  }

  protected async quitar(c: FilaCronograma): Promise<void> {
    if (!await preguntar('¿Quitar esta transferencia del cronograma?')) return;
    try {
      await firstValueFrom(this.http.delete(`/api/transferencias/cronograma/${c.id}`));
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async remision(id: string, codigo: string, formato: 'pdf' | 'xlsx'): Promise<void> {
    try {
      await descargarProtegido(this.http, `/api/transferencias/actas/${id}/remision?formato=${formato === 'xlsx' ? 'csv&hoja=xlsx' : formato}`, `remision-${codigo}.${formato}`);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async abrirRecepcion(id: string): Promise<void> {
    try {
      const a = await firstValueFrom(this.http.get<ActaDetalle>(`/api/disposicion/actas/${id}`));
      this.recepcion.set(a);
      this.items.set(a.expedientes.map((e) => ({ expedienteId: e.expedienteId, codigo: e.codigo, titulo: e.titulo, recibido: true, observacion: '' })));
      this.obsGeneral.set('');
      this.error.set('');
      this.dlgRecepcion()?.nativeElement.showModal();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected item<K extends keyof ItemCotejo>(k: number, campo: K, v: ItemCotejo[K]): void {
    this.items.update((l) => l.map((x, i) => (i === k ? { ...x, [campo]: v } : x)));
  }

  protected async recibir(): Promise<void> {
    const a = this.recepcion();
    if (!a) return;
    try {
      const r = await firstValueFrom(this.http.post<{ recibidos: number; faltantes: string[] }>(`/api/transferencias/actas/${a.id}/recepcion`, {
        observaciones: this.obsGeneral().trim() || null,
        items: this.items().map((i) => ({ expedienteId: i.expedienteId, recibido: i.recibido, observacion: i.observacion.trim() || null })),
      }));
      this.dlgRecepcion()?.nativeElement.close();
      this.avisos.ok(r.faltantes.length ? `Recepción registrada con diferencias: faltan ${r.faltantes.join(', ')}.` : `Recepción conforme: ${r.recibidos} expediente(s).`);
      await this.cambiar('recepcion');
    } catch (e) {
      this.error.set(Object.values(erroresCampo(e))[0] ?? mensajeError(e));
    }
  }

  protected async inventario(formato: 'pdf' | 'csv'): Promise<void> {
    const p = new URLSearchParams({ formato });
    if (this.iArea()) p.set('area', this.iArea());
    if (this.iProceso()) p.set('proceso', this.iProceso());
    if (this.iFase()) p.set('fase', this.iFase());
    try {
      await descargarProtegido(this.http, `/api/inventarios/productor?${p}`, `inventario.${formato}`);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async guia(): Promise<void> {
    try {
      await descargarProtegido(this.http, '/api/inventarios/guia', 'guia-del-fondo.pdf');
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }
}
