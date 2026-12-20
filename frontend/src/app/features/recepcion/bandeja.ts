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

type Filtro = 'pendientes' | 'atendidas' | 'devueltas' | 'todas';

interface RespuestaTipo { id: string; uso: string; titulo: string; texto: string; institucional: boolean; }

@Component({
  selector: 'app-bandeja',
  imports: [FormsModule, RouterLink, Icono, Paginador, Vacio, FechaPipe, Nivel, AcuerdosBandeja],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Mi trabajo</div><h1>Mi bandeja</h1>
        <p>Documentos distribuidos a usted o a su unidad. Acuse el recibo, atiéndalos con una respuesta o devuélvalos si no le corresponden.</p></div>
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
      <ul class="lista" [class.cargando]="cargando()" [attr.aria-busy]="cargando()">
        @for (d of datos()?.elementos; track d.id) {
          <li>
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

    <dialog #dlg aria-labelledby="tit-band">
      @if (sel(); as s) {
        <form (ngSubmit)="confirmar()" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-band">{{ modo() === 'atender' ? (s.d.tipo === 'Copia' ? 'Archivar copia' : 'Atender') : 'Devolver' }} {{ s.d.documento }}</h2>
            <p>{{ modo() === 'atender' ? 'Su respuesta queda en la trazabilidad del documento.' : 'Vuelve a quien lo distribuyó; usted deja de verlo si no le corresponde por su nivel.' }}</p></div>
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
            <button class="btn" type="submit" [disabled]="enviando() || texto().trim().length < (modo() === 'atender' ? 3 : 10)">Confirmar</button></div>
        </form>
      }
    </dialog>
  `,
})
export class Bandeja {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly config = inject(ConfiguracionService);
  protected readonly suplencias = inject(SuplenciasService);
  protected readonly corto = diaCorto;
  protected readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');
  protected readonly filtros: { v: Filtro; t: string }[] = [{ v: 'pendientes', t: 'Pendientes' }, { v: 'atendidas', t: 'Atendidas' }, { v: 'devueltas', t: 'Devueltas' }, { v: 'todas', t: 'Todas' }];
  protected readonly filtro = signal<Filtro>('pendientes');
  protected readonly pagina = signal(1);
  protected readonly tamano = computed(() => this.config.filasPorPagina());
  protected readonly datos = signal<Pagina<Distribucion> | null>(null);
  protected readonly resumen = signal<ResumenBandeja | null>(null);
  protected readonly cargando = signal(false);
  protected readonly sel = signal<{ d: Distribucion } | null>(null);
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
    this.sel.set({ d });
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
      if (this.modo() === 'atender') await firstValueFrom(this.http.post(`/api/bandeja/${s.d.id}/atender`, { respuesta: t }));
      else await firstValueFrom(this.http.post(`/api/bandeja/${s.d.id}/devolver`, { motivo: t }));
      this.dlg()?.nativeElement.close();
      this.avisos.ok(this.modo() === 'atender' ? 'Atendido.' : 'Devuelto a quien lo distribuyó.');
      await this.cargar();
    } catch (e) {
      this.error.set(mensajeError(e));
    } finally {
      this.enviando.set(false);
    }
  }
}
