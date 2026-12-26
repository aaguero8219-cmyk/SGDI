import { ColaPendientes } from '@core/cola-pendientes';
import { HttpClient, HttpParams } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Distribucion, ResumenBandeja } from '@core/archivo';
import { ConfiguracionService } from '@core/configuracion.service';
import { mensajeError } from '@core/interceptor';
import { Pagina } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { SuplenciasService, diaCorto } from '@core/suplencias.service';
import { FechaPipe, Paginador, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';
import { AcuerdosBandeja } from '@features/acuerdos/acuerdos-bandeja';
import { Distribuir } from './distribuir';
import { FuentesService } from '@core/fuentes';
import { SesionService } from '@core/sesion.service';
import { Selector } from '@shared/selector';

type Filtro = 'pendientes' | 'atendidas' | 'devueltas' | 'todas';

interface RespuestaTipo { id: string; uso: string; titulo: string; texto: string; institucional: boolean; }

@Component({
  selector: 'app-bandeja',
  imports: [FormsModule, RouterLink, Icono, Paginador, Vacio, FechaPipe, Nivel, AcuerdosBandeja, Distribuir, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Mi trabajo</div><h1>Mi bandeja</h1>
        <p>Documentos distribuidos a usted o a su unidad. Acuse el recibo, atiéndalos con una respuesta o devuélvalos si no le corresponden.</p></div>
      @if (resumen()?.pendientes) {
        <div class="fila-btn"><button class="btn" type="button" (click)="cola.iniciar()" [disabled]="cola.buscando()" title="Abre el primer pendiente y, desde cada documento, pasa al siguiente sin volver a la lista">
          <app-icono nombre="list-ordered" [tam]="16" />Atender en orden</button></div>
      }
    </div>
    @for (a of suplencias.atiende(); track a.delegacionId) {
      <p class="tarjeta" role="status" style="margin:0 0 1rem;display:flex;gap:.6rem;align-items:center;padding:.8rem 1rem;font-size:.9rem"><app-icono nombre="user-check" [tam]="18" />
        <span>
        Hoy también atiende la bandeja de <b>{{ a.titular }}</b>{{ a.unidad ? ' y la jefatura de ' + a.unidad : '' }} hasta el {{ corto(a.hasta) }}.
        Sus pendientes aparecen marcados «En suplencia». <a routerLink="/suplencias">Ver suplencias</a></span></p>
    }
    @if (resumen(); as r) {
      <section class="rejilla r-4 kpis" style="margin-bottom:1.2rem">
        <div class="tarjeta kpi compacto" [class.aviso]="r.pendientes > 0"><span class="etq"><app-icono nombre="inbox" />Sin leer</span><span class="val">{{ r.pendientes }}</span><small>pendientes de acuse</small></div>
        <div class="tarjeta kpi compacto"><span class="etq"><app-icono nombre="eye" />En trámite</span><span class="val">{{ r.recibidas }}</span><small>recibidas, por atender</small></div>
        <div class="tarjeta kpi compacto" [class.urgente]="r.vencidas > 0"><span class="etq"><app-icono nombre="clock" />Vencidas</span><span class="val">{{ r.vencidas }}</span><small>pasó la fecha límite</small></div>
        <div class="tarjeta kpi compacto" [class.aviso]="r.porVencer > 0"><span class="etq"><app-icono nombre="calendar-clock" />Por vencer</span><span class="val">{{ r.porVencer }}</span><small>en los próximos 2 días</small></div>
      </section>
    }
    <app-acuerdos-bandeja />
    <section class="tarjeta">
      <div class="tarjeta-cab">
        <div class="pestanas" role="group" aria-label="Filtrar la bandeja">
          @for (f of filtros; track f.v) { <button type="button" [attr.aria-pressed]="filtro() === f.v" (click)="filtro.set(f.v); pagina.set(1)">{{ f.t }}</button> }
        </div>
      </div>
      @if (abiertas().length > 1) {
        <div class="lote" role="group" aria-label="Acciones sobre varios documentos">
          <label class="casilla"><input type="checkbox" [checked]="todasMarcadas()" [indeterminate]="marcadas().length > 0 && !todasMarcadas()" (change)="marcarTodas()" />
            {{ marcadas().length ? marcadas().length + ' seleccionado' + (marcadas().length === 1 ? '' : 's') : 'Seleccionar todos' }}</label>
          @if (marcadas().length) {
            <span class="fila-btn">
              @if (porRecibir().length) { <button class="btn sec chico" type="button" [disabled]="enviando()" (click)="recibirVarios()"><app-icono nombre="check" [tam]="14" />Acusar recibo ({{ porRecibir().length }})</button> }
              <button class="btn chico" type="button" [disabled]="enviando()" (click)="abrirLote('atender')"><app-icono nombre="reply" [tam]="14" />Atender o archivar ({{ marcadas().length }})</button>
              <button class="btn fantasma chico" type="button" [disabled]="enviando()" (click)="abrirLote('devolver')">Devolver ({{ marcadas().length }})</button>
              @if (sesion.tiene('documentos.crear')) {
                <button class="btn fantasma chico" type="button" [disabled]="enviando()" (click)="abrirArchivar()"><app-icono nombre="folder-input" [tam]="14" />Archivar en expediente</button> }
              @if (sesion.tiene('documentos.crear') || sesion.tiene('recepcion.gestionar')) {
                <button class="btn fantasma chico" type="button" [disabled]="enviando()" (click)="redistribuir()"><app-icono nombre="send" [tam]="14" />Redistribuir</button> }
              <button class="btn fantasma chico" type="button" (click)="marca.set([])">Quitar selección</button>
            </span>
          }
        </div>
      }
      <ul class="lista" [class.cargando]="cargando()" [attr.aria-busy]="cargando()">
        @for (d of datos()?.elementos; track d.id) {
          <li [class.marcada]="marca().includes(d.id)">
            @if (abiertas().length > 1) {
              @if (d.estado === 'Pendiente' || d.estado === 'Recibida') {
                <input class="marca" type="checkbox" [checked]="marca().includes(d.id)" (change)="alternar(d.id)" [attr.aria-label]="'Seleccionar ' + d.documento" />
              } @else { <span class="marca"></span> }
            }
            <span class="ico-c" [class.error]="d.vencida"><app-icono [nombre]="d.tipo === 'Tramite' ? 'file-text' : 'copy'" /></span>
            <span class="txt">
              <b><a [routerLink]="['/documentos', d.documentoId]">{{ d.tituloDocumento }}</a>
                @if (d.suplencia) { <span class="pastilla aviso">En suplencia de {{ d.suplencia }}</span> }
                @if (d.asignacion) { <span class="pastilla oro">{{ d.suplencia ? 'Asignado a ' + d.usuarioDestino : 'Asignado a usted' }}</span> }
                @if (d.estado === 'Pendiente') { <span class="pastilla info">Nuevo</span> }
                @if (d.vencida) { <span class="pastilla error">Vencida</span> }</b>
              <small><span class="mono">{{ d.documento }}</span> · {{ d.tipo === 'Tramite' ? 'Para trámite' : 'Copia informativa' }}
                @if (d.remitente) { · De: {{ d.remitente }} } · {{ d.asignacion ? 'Asignó' : 'Envió' }} {{ d.enviadoPor }} {{ d.creadoEn | fecha }}
                @if (d.usuarioDestino) { · A {{ d.suplencia ? d.usuarioDestino : 'usted' }} } @else { · A {{ d.unidadDestino }} }</small>
              @if (d.instruccion) { <small><b>{{ d.asignacion ? 'Indicaciones' : 'Instrucción' }}:</b> {{ d.instruccion }}</small> }
              @if (d.fechaLimite && (d.estado === 'Pendiente' || d.estado === 'Recibida')) { <small><b>Fecha límite:</b> {{ d.fechaLimite | fecha: false }}</small> }
              @if (d.respuesta) { <small><b>{{ d.estado === 'Devuelta' ? 'Devuelta' : 'Respuesta' }}:</b> {{ d.respuesta }} — {{ d.atendidoPor }}, {{ d.atendidoEn | fecha }}</small> }
            </span>
            <span class="fila-btn" style="align-self:center">
              <app-nivel [codigo]="d.nivelAcceso" />
              @if (d.estado === 'Pendiente') { <button class="btn sec chico" type="button" (click)="recibir(d)"><app-icono nombre="check" [tam]="14" />Acusar recibo</button> }
              @if (d.estado === 'Pendiente' || d.estado === 'Recibida') {
                <button class="btn chico" type="button" (click)="abrir(d, 'atender')"><app-icono nombre="reply" [tam]="14" />{{ d.tipo === 'Copia' ? 'Archivar' : 'Atender' }}</button>
                <button class="btn fantasma chico" type="button" (click)="abrir(d, 'devolver')">Devolver</button> }
            </span>
          </li>
        } @empty {
          <li>@if (!cargando()) { <app-vacio icono="inbox" [titulo]="filtro() === 'pendientes' ? 'Bandeja al día' : 'Nada por aquí'" [texto]="filtro() === 'pendientes' ? 'No tiene documentos pendientes de atender.' : ''" /> }</li>
        }
      </ul>
      <app-paginador [pagina]="pagina()" (paginaChange)="pagina.set($event)" [total]="datos()?.total ?? 0" [tamano]="tamano()" />
    </section>

    <app-distribuir #dist (distribuidoVarios)="trasRedistribuir($event)" (distribuido)="trasRedistribuir(marcadas().slice(0, 1).map(d => d.documentoId))" />

    <dialog #dlgExp aria-labelledby="tit-exp">
      <form (ngSubmit)="archivar()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-exp">Archivar {{ loteExp().length }} documento{{ loteExp().length === 1 ? '' : 's' }} en un expediente</h2>
          <p>Cada uno queda foliado en el expediente; si ya estaba en otro, se mueve.</p></div>
          <button class="cerrar" type="button" (click)="dlgExp.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          <label class="campo"><span>Expediente <em>*</em></span>
            <app-selector name="exp" [fuente]="expedientes" placeholder="Busque el expediente por código o título" [ngModel]="expediente()" (ngModelChange)="expediente.set($event)" />
            <small class="ayuda">Solo expedientes abiertos en los que usted puede agregar documentos.</small></label>
          <label class="campo"><span>Motivo <em>*</em></span>
            <input name="motivoExp" maxlength="500" [ngModel]="motivoExp()" (ngModelChange)="motivoExp.set($event)" placeholder="Ej.: Pertenece al trámite de la licitación 2026-LN-004" /></label>
          <label class="casilla"><input type="checkbox" name="atenderExp" [ngModel]="atenderTras()" (ngModelChange)="atenderTras.set($event)" />Marcarlos además como atendidos</label>
          @if (errorExp()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div style="white-space:pre-line">{{ errorExp() }}</div></div> }
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlgExp.close()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="enviando() || !expediente() || motivoExp().trim().length < 3">{{ enviando() ? 'Archivando ' + avance() + ' de ' + loteExp().length + '…' : 'Archivar' }}</button></div>
      </form>
    </dialog>

    <dialog #dlg aria-labelledby="tit-band">
      @if (sel(); as s) {
        <form (ngSubmit)="confirmar()" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-band">@if (s.lote.length > 1) { {{ modo() === 'atender' ? 'Atender o archivar' : 'Devolver' }} {{ s.lote.length }} documentos }
              @else { {{ modo() === 'atender' ? (s.d.tipo === 'Copia' ? 'Archivar copia' : 'Atender') : 'Devolver' }} {{ s.d.documento }} }</h2>
            <p>{{ s.lote.length > 1 ? (modo() === 'atender' ? 'La misma respuesta queda en la trazabilidad de cada uno.' : 'Cada uno vuelve a quien lo distribuyó, con el mismo motivo.')
              : (modo() === 'atender' ? 'Su respuesta queda en la trazabilidad del documento.' : 'Vuelve a quien lo distribuyó; usted deja de verlo si no le corresponde por su nivel.') }}</p></div>
            <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            <label class="campo"><span>{{ modo() === 'atender' ? 'Respuesta o gestión realizada' : 'Motivo' }} <em>*</em></span>
              <textarea name="t" rows="4" maxlength="2000" [ngModel]="texto()" (ngModelChange)="texto.set($event)"
                [placeholder]="modo() === 'atender' ? (s.d.tipo === 'Copia' ? 'Ej.: Leído, sin acciones.' : 'Qué se hizo, documento de respuesta…') : 'Mínimo 10 caracteres'"></textarea></label>
            @if (respuestasDelModo().length) {
              <div class="resp-tipo" role="group" aria-label="Respuestas tipo">
                @for (r of respuestasDelModo(); track r.id) {
                  <span class="chip"><button type="button" class="enlace" (click)="usarRespuesta(r.texto)" [title]="r.texto">{{ r.titulo }}</button>
                    @if (!r.institucional) { <button type="button" (click)="borrarRespuesta(r)" [attr.aria-label]="'Borrar la respuesta ' + r.titulo"><app-icono nombre="x" [tam]="11" /></button> }</span>
                }
              </div>
            }
            @if (texto().trim().length >= 3) {
              @if (nombrandoRespuesta()) {
                <div class="resp-guardar">
                  <input class="entrada compacta" name="tituloResp" maxlength="80" placeholder="Nombre corto" [ngModel]="tituloRespuesta()" (ngModelChange)="tituloRespuesta.set($event)" aria-label="Nombre de la respuesta tipo" />
                  <button class="btn sec chico" type="button" (click)="guardarRespuesta()" [disabled]="!tituloRespuesta().trim()">Guardar</button>
                  <button class="btn fantasma chico" type="button" (click)="nombrandoRespuesta.set(false)">Cancelar</button>
                </div>
              } @else {
                <button type="button" class="btn fantasma chico" style="align-self:flex-start" (click)="nombrandoRespuesta.set(true)"><app-icono nombre="message-square-quote" [tam]="14" />Guardar como respuesta tipo</button>
              }
            }
            @if (error()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
            <button class="btn" type="submit" [disabled]="enviando() || texto().trim().length < (modo() === 'atender' ? 3 : 10)">{{ enviando() && s.lote.length > 1 ? 'Procesando ' + avance() + ' de ' + s.lote.length + '…' : 'Confirmar' }}</button></div>
        </form>
      }
    </dialog>
  `,
  styles: `
    .lote { display: flex; flex-wrap: wrap; gap: .6rem; align-items: center; justify-content: space-between; padding: .5rem .8rem; margin-bottom: .4rem; border-radius: var(--r-md); background: var(--sup-2); }
    .casilla { display: inline-flex; gap: .5rem; align-items: center; font-size: .88rem; font-weight: 600; cursor: pointer; }
    .marca { width: 18px; height: 18px; flex: 0 0 18px; align-self: center; margin: 0; }
    li.marcada { background: color-mix(in srgb, var(--primario, #1d4ed8) 6%, transparent); border-radius: var(--r-md); }
  `,
})
export class Bandeja {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly config = inject(ConfiguracionService);
  protected readonly suplencias = inject(SuplenciasService);
  protected readonly corto = diaCorto;
  protected readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');
  protected readonly dlgExp = viewChild<ElementRef<HTMLDialogElement>>('dlgExp');
  private readonly dist = viewChild<Distribuir>('dist');
  protected readonly sesion = inject(SesionService);
  protected readonly expedientes = inject(FuentesService).expedientes({ estado: 'Abierto' });
  protected readonly loteExp = signal<Distribucion[]>([]);
  protected readonly expediente = signal('');
  protected readonly motivoExp = signal('');
  protected readonly atenderTras = signal(true);
  protected readonly errorExp = signal('');
  protected readonly filtros: { v: Filtro; t: string }[] = [{ v: 'pendientes', t: 'Pendientes' }, { v: 'atendidas', t: 'Atendidas' }, { v: 'devueltas', t: 'Devueltas' }, { v: 'todas', t: 'Todas' }];
  protected readonly cola = inject(ColaPendientes);
  protected readonly filtro = signal<Filtro>('pendientes');
  protected readonly pagina = signal(1);
  protected readonly tamano = computed(() => this.config.filasPorPagina());
  protected readonly datos = signal<Pagina<Distribucion> | null>(null);
  protected readonly resumen = signal<ResumenBandeja | null>(null);
  protected readonly cargando = signal(false);
  protected readonly sel = signal<{ d: Distribucion; lote: Distribucion[] } | null>(null);
  /** Selección para trabajar varios a la vez (ids de distribución abiertas de la página actual). */
  protected readonly marca = signal<string[]>([]);
  protected readonly avance = signal(0);
  protected readonly abiertas = computed(() => (this.datos()?.elementos ?? []).filter((d) => d.estado === 'Pendiente' || d.estado === 'Recibida'));
  protected readonly marcadas = computed(() => this.abiertas().filter((d) => this.marca().includes(d.id)));
  protected readonly porRecibir = computed(() => this.marcadas().filter((d) => d.estado === 'Pendiente'));
  protected readonly todasMarcadas = computed(() => this.abiertas().length > 0 && this.marcadas().length === this.abiertas().length);
  protected readonly modo = signal<'atender' | 'devolver'>('atender');
  protected readonly texto = signal('');
  protected readonly error = signal('');
  protected readonly enviando = signal(false);

  constructor() {
    effect(() => {
      [this.filtro(), this.pagina(), this.tamano()].forEach(() => undefined);
      void this.cargar();
    });
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    const p = new HttpParams().set('estado', this.filtro()).set('pagina', this.pagina()).set('tamano', this.tamano());
    try {
      const [d, r] = await Promise.all([
        firstValueFrom(this.http.get<Pagina<Distribucion>>('/api/bandeja', { params: p })),
        firstValueFrom(this.http.get<ResumenBandeja>('/api/bandeja/resumen')),
      ]);
      this.datos.set(d);
      this.resumen.set(r);
      const vivas = new Set(d.elementos.map((x) => x.id));
      this.marca.update((m) => m.filter((id) => vivas.has(id)));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.cargando.set(false);
    }
  }

  protected async recibir(d: Distribucion): Promise<void> {
    try {
      await firstValueFrom(this.http.post(`/api/bandeja/${d.id}/recibir`, {}));
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected alternar(id: string): void {
    this.marca.update((m) => (m.includes(id) ? m.filter((x) => x !== id) : [...m, id]));
  }

  protected marcarTodas(): void {
    this.marca.set(this.todasMarcadas() ? [] : this.abiertas().map((d) => d.id));
  }

  /** Recorre la lista uno por uno (así cada acción queda en la bitácora como siempre) y junta los que fallen. */
  private async enLote(lista: Distribucion[], accion: (d: Distribucion) => Promise<unknown>): Promise<string[]> {
    const fallos: string[] = [];
    this.avance.set(0);
    for (const d of lista) {
      try { await accion(d); } catch (e) { fallos.push(`${d.documento}: ${mensajeError(e)}`); }
      this.avance.update((n) => n + 1);
    }
    return fallos;
  }

  protected async recibirVarios(): Promise<void> {
    const lista = this.porRecibir();
    this.enviando.set(true);
    try {
      const fallos = await this.enLote(lista, (d) => firstValueFrom(this.http.post(`/api/bandeja/${d.id}/recibir`, {})));
      if (fallos.length) this.avisos.error(`No se pudo acusar ${fallos.length} de ${lista.length}. ${fallos[0]}`);
      else this.avisos.ok(`Acuse de recibo de ${lista.length} documento${lista.length === 1 ? '' : 's'}.`);
      await this.cargar();
    } finally {
      this.enviando.set(false);
    }
  }

  protected abrirArchivar(): void {
    this.loteExp.set(this.marcadas());
    this.expediente.set(''); this.motivoExp.set(''); this.errorExp.set(''); this.atenderTras.set(true);
    this.dlgExp()?.nativeElement.showModal();
  }

  /** Mueve cada documento al expediente y, si se pidió, cierra su distribución con esa gestión como respuesta. */
  protected async archivar(): Promise<void> {
    const lista = this.loteExp();
    const exp = this.expediente();
    const motivo = this.motivoExp().trim();
    this.enviando.set(true);
    this.errorExp.set('');
    try {
      const fallos = await this.enLote(lista, async (d) => {
        await firstValueFrom(this.http.post(`/api/documentos/${d.documentoId}/mover`, { expedienteId: exp, motivo }));
        if (this.atenderTras()) await firstValueFrom(this.http.post(`/api/bandeja/${d.id}/atender`, { respuesta: `Archivado en expediente. ${motivo}`.slice(0, 2000) }));
      });
      if (fallos.length) {
        this.loteExp.set(lista.filter((d) => fallos.some((f) => f.startsWith(`${d.documento}:`))));
        this.errorExp.set(`${lista.length - fallos.length ? (lista.length - fallos.length) + ' archivados. ' : ''}No se pudieron archivar ${fallos.length}:\n${fallos.join('\n')}`);
      } else {
        this.dlgExp()?.nativeElement.close();
        this.marca.set([]);
        this.avisos.ok(`${lista.length} documento${lista.length === 1 ? '' : 's'} archivado${lista.length === 1 ? '' : 's'} en el expediente.`);
      }
      await this.cargar();
    } finally {
      this.enviando.set(false);
    }
  }

  protected redistribuir(): void {
    const docs = this.marcadas();
    if (docs.length === 1) this.dist()?.abrir(docs[0].documentoId, docs[0].documento);
    else this.dist()?.abrirVarios(docs.map((d) => ({ id: d.documentoId, codigo: d.documento })));
  }

  protected async trasRedistribuir(documentos: string[]): Promise<void> {
    this.avisos.ok(`Redistribuido${documentos.length === 1 ? '' : 's'} ${documentos.length} documento${documentos.length === 1 ? '' : 's'}.`);
    this.marca.update((m) => m.filter((id) => !this.marcadas().some((d) => d.id === id && documentos.includes(d.documentoId))));
    await this.cargar();
  }

  protected abrirLote(modo: 'atender' | 'devolver'): void {
    const lote = this.marcadas();
    if (!lote.length) return;
    if (lote.length === 1) { this.abrir(lote[0], modo); return; }
    this.abrir(lote[0], modo);
    this.sel.set({ d: lote[0], lote });
  }

  // ── Respuestas tipo ──
  protected readonly respuestas = signal<RespuestaTipo[]>([]);
  private respuestasCargadas = false;
  protected readonly respuestasDelModo = computed(() => this.respuestas().filter((r) => r.uso === this.modo() || r.uso === 'ambos'));
  protected readonly nombrandoRespuesta = signal(false);
  protected readonly tituloRespuesta = signal('');

  protected usarRespuesta(t: string): void {
    const actual = this.texto().trim();
    this.texto.set(actual ? `${actual}\n${t}` : t);
  }

  protected async guardarRespuesta(): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.post<RespuestaTipo>('/api/respuestas-tipo', { uso: this.modo(), titulo: this.tituloRespuesta().trim(), texto: this.texto().trim(), institucional: false }));
      this.respuestas.update((l) => [...l, r]);
      this.nombrandoRespuesta.set(false); this.tituloRespuesta.set('');
    } catch (e) { this.error.set(mensajeError(e)); }
  }

  protected async borrarRespuesta(r: RespuestaTipo): Promise<void> {
    try { await firstValueFrom(this.http.delete(`/api/respuestas-tipo/${r.id}`)); this.respuestas.update((l) => l.filter((x) => x.id !== r.id)); }
    catch (e) { this.error.set(mensajeError(e)); }
  }

  protected abrir(d: Distribucion, modo: 'atender' | 'devolver'): void {
    if (!this.respuestasCargadas) {
      this.respuestasCargadas = true;
      void firstValueFrom(this.http.get<RespuestaTipo[]>('/api/respuestas-tipo')).then((l) => this.respuestas.set(l)).catch(() => (this.respuestasCargadas = false));
    }
    this.nombrandoRespuesta.set(false);
    this.sel.set({ d, lote: [d] });
    this.modo.set(modo);
    this.texto.set('');
    this.error.set('');
    this.dlg()?.nativeElement.showModal();
  }

  protected async confirmar(): Promise<void> {
    const s = this.sel();
    if (!s) return;
    this.enviando.set(true);
    try {
      const t = this.texto().trim();
      const atender = this.modo() === 'atender';
      const enviar = (d: Distribucion) => firstValueFrom(atender
        ? this.http.post(`/api/bandeja/${d.id}/atender`, { respuesta: t })
        : this.http.post(`/api/bandeja/${d.id}/devolver`, { motivo: t }));
      if (s.lote.length === 1) {
        await enviar(s.d);
        this.dlg()?.nativeElement.close();
        this.avisos.ok(atender ? 'Atendido.' : 'Devuelto a quien lo distribuyó.');
      } else {
        const fallos = await this.enLote(s.lote, enviar);
        const listos = s.lote.length - fallos.length;
        if (fallos.length) {
          // Se queda abierto con solo los que fallaron, para corregir y reintentar.
          const pendientes = s.lote.filter((d) => fallos.some((f) => f.startsWith(`${d.documento}:`)));
          this.sel.set({ d: pendientes[0], lote: pendientes });
          this.error.set(`${listos ? listos + ' listos. ' : ''}Fallaron ${fallos.length}: ${fallos.join(' · ')}`);
        } else {
          this.dlg()?.nativeElement.close();
          this.marca.set([]);
          this.avisos.ok(`${atender ? 'Atendidos' : 'Devueltos'} ${listos} documentos.`);
        }
      }
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeError(e));
    } finally {
      this.enviando.set(false);
    }
  }
}
