import { HttpClient, HttpParams } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { EstadoPrestamo, ExpedienteParaPrestamo, NOMBRE_ESTADO_PRESTAMO, Prestamo, TipoPrestamo } from '@core/archivo';
import { ConfiguracionService } from '@core/configuracion.service';
import { EtiquetasService } from '@core/etiquetas.service';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { Pagina } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { FechaPipe, Paginador, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';
import { FuenteSel, Selector } from '@shared/selector';

import { preguntar } from '@shared/pregunta';
type Ambito = 'mios' | 'gestion';
type Dialogo =
  | { modo: 'solicitar' }
  | { modo: 'aprobar'; p: Prestamo }
  | { modo: 'rechazar'; p: Prestamo }
  | { modo: 'entregar'; p: Prestamo }
  | { modo: 'devolver'; p: Prestamo };

@Component({
  selector: 'app-prestamos',
  imports: [FormsModule, RouterLink, Icono, Paginador, Vacio, FechaPipe, Nivel, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Gestión de archivo</div><h1>Préstamos</h1>
        <p>El préstamo digital da acceso de solo lectura al expediente mientras esté vigente; el físico controla la salida y la devolución de la carpeta.</p></div>
      @if (sesion.tiene('prestamos.solicitar')) { <button class="btn" type="button" (click)="solicitar()"><app-icono nombre="plus" [tam]="16" />Solicitar préstamo</button> }
    </div>

    <section class="tarjeta">
      <div class="tarjeta-cab">
        <div class="pestanas" role="group" aria-label="Qué préstamos ver">
          <button type="button" [attr.aria-pressed]="ambito() === 'mios'" (click)="cambiar('mios')">Mis préstamos</button>
          @if (gestiona) { <button type="button" [attr.aria-pressed]="ambito() === 'gestion'" (click)="cambiar('gestion')">Gestión</button> }
        </div>
        <div class="chips" role="group" aria-label="Filtrar por estado">
          @for (f of filtros; track f.v) { <button type="button" class="chip" [attr.aria-pressed]="estado() === f.v" (click)="estado.set(f.v); pagina.set(1)">{{ f.t }}</button> }
        </div>
      </div>
      @if (ambito() === 'gestion') {
        <div class="filtros"><label class="campo buscar"><span class="sr">Buscar</span><app-icono nombre="search" [tam]="16" />
          <input type="search" placeholder="Préstamo, expediente o persona" [ngModel]="texto()" (ngModelChange)="texto.set($event); pagina.set(1)" /></label></div>
      }
      <div class="tabla-envoltura" [class.cargando]="cargando()" [attr.aria-busy]="cargando()">
        <table class="tabla">
          <thead><tr><th>Expediente</th>@if (ambito() === 'gestion') { <th>Solicitante</th> }<th>Tipo</th><th>Estado</th><th class="ocultar-movil">Vence</th><th><span class="sr">Acciones</span></th></tr></thead>
          <tbody>
            @for (p of datos()?.elementos; track p.id) {
              <tr>
                <td><div class="doc">
                  @if (p.tituloExpediente) { <a [routerLink]="['/expedientes', p.expedienteId]"><b>{{ p.tituloExpediente }}</b></a> } @else { <b>Expediente reservado</b> }
                  <small><span class="mono">{{ p.expediente }}</span> · <span class="mono">{{ p.codigo }}</span> · <app-nivel [codigo]="p.nivelAcceso" /></small>
                  <small class="tenue">{{ p.motivo }}</small></div></td>
                @if (ambito() === 'gestion') { <td class="pequeno">{{ p.solicitante }}<br /><span class="tenue">{{ p.unidadSolicitante }}</span></td> }
                <td style="white-space:nowrap"><span class="pastilla"><app-icono [nombre]="p.tipo === 'Digital' ? 'monitor' : 'archive'" [tam]="12" />{{ etq.nombre('tipo_prestamo', p.tipo, p.tipo === 'Digital' ? 'Digital' : 'Físico') }}</span>
                  <small class="tenue"> {{ p.dias }} d</small></td>
                <td>@if (p.vencido) { <span class="pastilla error"><app-icono nombre="clock" [tam]="12" />Vencido</span> }
                  @else { <span class="pastilla" [class]="'pastilla ' + clase(p.estado)">{{ nombreEstado(p.estado) }}</span> }</td>
                <td class="ocultar-movil pequeno">{{ p.venceEn | fecha }}</td>
                <td><div class="fila-btn" style="justify-content:flex-end">
                  @if (ambito() === 'gestion') {
                    @if (p.estado === 'Solicitado') {
                      <button class="btn chico" type="button" (click)="abrir({ modo: 'aprobar', p })"><app-icono nombre="check" [tam]="14" />Aprobar</button>
                      <button class="btn sec chico" type="button" (click)="abrir({ modo: 'rechazar', p })">Rechazar</button> }
                    @if (p.estado === 'Aprobado' && p.tipo === 'Fisico') {
                      <button class="btn chico" type="button" (click)="abrir({ modo: 'entregar', p })"><app-icono nombre="package-check" [tam]="14" />Entregar</button> }
                    @if (p.estado === 'Entregado' || (p.estado === 'Aprobado' && p.tipo === 'Digital')) {
                      <button class="btn sec chico" type="button" (click)="abrir({ modo: 'devolver', p })"><app-icono nombre="undo-2" [tam]="14" />{{ p.tipo === 'Fisico' ? 'Recibir' : 'Terminar' }}</button> }
                  } @else {
                    @if (p.estado === 'Solicitado') { <button class="btn fantasma chico" type="button" (click)="cancelar(p)">Cancelar</button> }
                    @if (p.estado === 'Aprobado' && p.tipo === 'Digital') {
                      <a class="btn chico" [routerLink]="['/expedientes', p.expedienteId]"><app-icono nombre="eye" [tam]="14" />Consultar</a>
                      <button class="btn fantasma chico" type="button" (click)="abrir({ modo: 'devolver', p })">Terminar</button> }
                  }
                </div></td>
              </tr>
            } @empty {
              <tr><td [attr.colspan]="ambito() === 'gestion' ? 6 : 5">@if (!cargando()) {
                <app-vacio icono="book-open" titulo="No hay préstamos con ese filtro" [texto]="ambito() === 'mios' ? 'Pida en préstamo un expediente con su código.' : ''" /> }</td></tr>
            }
          </tbody>
        </table>
      </div>
      <app-paginador [pagina]="pagina()" (paginaChange)="pagina.set($event)" [total]="datos()?.total ?? 0" [tamano]="tamano()" />
    </section>

    <dialog #dlg aria-labelledby="tit-pre">
      @if (dialogo(); as d) {
        <form (ngSubmit)="confirmar()" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-pre">{{ titulo() }}</h2>
            @if (d.modo !== 'solicitar') { <p><span class="mono">{{ d.p.codigo }}</span> · {{ d.p.expediente }} · {{ d.p.solicitante }}</p> }
            @else { <p>Máximo {{ diasMaximo() }} días. Lo aprueba quien gestiona los préstamos.</p> }</div>
            <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            @if (d.modo === 'solicitar') {
              <div class="rejilla-campos">
                <label class="campo"><span>Expediente <em>*</em></span>
                  <app-selector name="codigo" [fuente]="fuenteExpedientes" placeholder="Busque por código o título" [invalido]="!!errores()['expedienteId']"
                    [ngModel]="codigo()" (ngModelChange)="codigo.set($event); buscar()" />
                  <small class="ayuda">De los reservados solo se muestra el código.</small>
                  @if (errores()['expedienteId']) { <small class="error-campo">{{ errores()['expedienteId'] }}</small> }</label>
                <label class="campo"><span>Tipo</span>
                  <select name="tipo" [ngModel]="tipo()" (ngModelChange)="tipo.set($event)">@for (t of tiposPrestamo(); track t) { <option [value]="t">{{ etq.nombre('tipo_prestamo', t, t === 'Digital' ? 'Digital (consulta en el sistema)' : 'Físico (carpeta)') }}</option> }</select>
                  @if (errores()['tipo']) { <small class="error-campo">{{ errores()['tipo'] }}</small> }</label>
              </div>
              @if (expediente(); as x) {
                <div class="aviso-banda info pequeno"><app-icono nombre="folder-open" />
                  <div><b class="mono">{{ x.codigo }}</b> · {{ x.titulo ?? 'Expediente reservado: el título se mostrará al aprobarse el préstamo.' }} <app-nivel [codigo]="x.nivelAcceso" />
                    @if (x.visible && tipo() === 'Digital') { <br /><b>Ya tiene acceso digital</b>: no necesita préstamo. }</div></div>
              }
              <div class="rejilla-campos">
                <label class="campo"><span>Días <em>*</em></span>
                  <input name="dias" type="number" min="1" [attr.max]="diasMaximo()" [ngModel]="dias()" (ngModelChange)="dias.set(+$event)" />
                  @if (errores()['dias']) { <small class="error-campo">{{ errores()['dias'] }}</small> }</label>
              </div>
              <label class="campo"><span>Motivo <em>*</em></span>
                <textarea name="motivo" rows="3" maxlength="1000" [ngModel]="texto2()" (ngModelChange)="texto2.set($event)" aria-describedby="ayuda-motivo"></textarea>
                <small class="ayuda" id="ayuda-motivo">Para qué necesita el expediente (mínimo 10 caracteres).</small>
                @if (errores()['motivo']) { <small class="error-campo">{{ errores()['motivo'] }}</small> }</label>
            } @else if (d.modo === 'aprobar') {
              <p>{{ d.p.motivo }}</p>
              <div class="rejilla-campos">
                <label class="campo"><span>Días concedidos</span>
                  <input name="dias" type="number" min="1" [attr.max]="diasMaximo()" [ngModel]="dias()" (ngModelChange)="dias.set(+$event)" />
                  <small class="tenue">{{ d.p.tipo === 'Digital' ? 'Corren desde ahora.' : 'Corren desde la entrega.' }}</small></label>
              </div>
              <label class="campo"><span>Observaciones</span><textarea name="obs" rows="2" maxlength="1000" [ngModel]="texto2()" (ngModelChange)="texto2.set($event)"></textarea></label>
            } @else {
              <label class="campo"><span>{{ d.modo === 'rechazar' ? 'Motivo' : 'Observaciones' }} @if (d.modo === 'rechazar') { <em>*</em> }</span>
                <textarea name="obs" rows="3" maxlength="1000" [ngModel]="texto2()" (ngModelChange)="texto2.set($event)"
                  [placeholder]="d.modo === 'entregar' ? 'Folios, estado de la carpeta…' : d.modo === 'devolver' ? 'Estado en que se recibe' : 'Mínimo 10 caracteres'"></textarea></label>
            }
            @if (errores()['general']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] }}</div></div> }
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
            <button class="btn" type="submit" [disabled]="enviando() || (d.modo === 'rechazar' && texto2().trim().length < 10)">Confirmar</button></div>
        </form>
      }
    </dialog>
  `,
})
export class Prestamos {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly config = inject(ConfiguracionService);
  protected readonly sesion = inject(SesionService);
  protected readonly gestiona = this.sesion.tiene('prestamos.gestionar');
  protected readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');
  protected readonly filtros = [{ v: 'activos', t: 'Activos' }, { v: 'Solicitado', t: 'Por aprobar' }, { v: 'vencidos', t: 'Vencidos' }, { v: 'historial', t: 'Historial' }, { v: '', t: 'Todos' }];

  protected readonly ambito = signal<Ambito>('mios');
  protected readonly estado = signal('activos');
  protected readonly texto = signal('');
  protected readonly pagina = signal(1);
  protected readonly tamano = computed(() => this.config.filasPorPagina());
  protected readonly datos = signal<Pagina<Prestamo> | null>(null);
  protected readonly cargando = signal(false);
  protected readonly dialogo = signal<Dialogo | null>(null);
  protected readonly codigo = signal('');
  /** Expedientes que se pueden pedir: los visibles por código o título; los reservados solo por código. */
  protected readonly fuenteExpedientes: FuenteSel = {
    buscar: async (t) => (await firstValueFrom(this.http.get<ExpedienteParaPrestamo[]>('/api/prestamos/expedientes', { params: { texto: t } })))
      .map((e) => ({ id: e.codigo, codigo: e.codigo, etiqueta: e.titulo ?? 'Expediente reservado', icono: e.visible ? 'folder-open' : 'lock',
        detalle: e.visible ? 'Ya lo puede consultar en el sistema' : 'Reservado: el título se ve al aprobarse el préstamo' })),
    resolver: async (ids) => ids.map((c) => ({ id: c, codigo: c, etiqueta: this.expediente()?.codigo === c ? (this.expediente()!.titulo ?? 'Expediente reservado') : 'Expediente' })),
  };
  protected readonly expediente = signal<ExpedienteParaPrestamo | null>(null);
  protected readonly etq = inject(EtiquetasService).usar('tipo_prestamo');
  protected readonly tiposPrestamo = computed(() => this.etq.codigos<TipoPrestamo>('tipo_prestamo', ['Digital', 'Fisico']));
  protected readonly tipo = signal<TipoPrestamo>('Digital');
  protected readonly dias = signal(5);
  protected readonly texto2 = signal('');
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly enviando = signal(false);
  protected readonly diasMaximo = computed(() => Number(this.config.parametro('archivo.prestamo_dias_maximo') ?? 30));
  private espera: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    const q = inject(ActivatedRoute).snapshot.queryParamMap;
    if (q.get('ambito') === 'gestion' && this.gestiona) { this.ambito.set('gestion'); this.estado.set('Solicitado'); }
    if (q.get('expediente')) setTimeout(() => { this.solicitar(); this.codigo.set(q.get('expediente')!); void this.buscar(); });
    effect(() => {
      const t = this.texto();
      [this.ambito(), this.estado(), this.pagina(), this.tamano()].forEach(() => undefined);
      clearTimeout(this.espera);
      this.espera = setTimeout(() => void this.cargar(), t ? 300 : 0);
    });
  }

  private async cargar(): Promise<void> {
    this.cargando.set(true);
    let p = new HttpParams().set('ambito', this.ambito()).set('pagina', this.pagina()).set('tamano', this.tamano());
    if (this.estado()) p = p.set('estado', this.estado());
    if (this.texto().trim() && this.ambito() === 'gestion') p = p.set('texto', this.texto().trim());
    try {
      this.datos.set(await firstValueFrom(this.http.get<Pagina<Prestamo>>('/api/prestamos', { params: p })));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.cargando.set(false);
    }
  }

  protected cambiar(a: Ambito): void {
    this.ambito.set(a);
    this.estado.set(a === 'gestion' ? 'Solicitado' : 'activos');
    this.pagina.set(1);
  }

  protected nombreEstado = (e: EstadoPrestamo) => NOMBRE_ESTADO_PRESTAMO[e];
  protected clase = (e: EstadoPrestamo) => (e === 'Solicitado' ? 'aviso' : e === 'Aprobado' || e === 'Entregado' ? 'ok' : e === 'Rechazado' ? 'error' : '');

  protected titulo(): string {
    const d = this.dialogo();
    return !d ? '' : { solicitar: 'Solicitar préstamo', aprobar: 'Aprobar préstamo', rechazar: 'Rechazar préstamo', entregar: 'Entregar carpeta', devolver: 'Registrar devolución' }[d.modo];
  }

  protected solicitar(): void {
    this.codigo.set('');
    this.expediente.set(null);
    this.tipo.set(this.tiposPrestamo()[0] ?? 'Digital');
    this.dias.set(Number(this.config.parametro('archivo.prestamo_dias_defecto') ?? 5));
    this.abrir({ modo: 'solicitar' });
  }

  protected abrir(d: Dialogo): void {
    this.errores.set({});
    if (d.modo !== 'solicitar') {
      this.texto2.set('');
      if (d.modo === 'aprobar') this.dias.set(d.p.dias);
    } else this.texto2.set('');
    this.dialogo.set(d);
    this.dlg()?.nativeElement.showModal();
  }

  protected async buscar(): Promise<void> {
    const c = this.codigo().trim();
    this.expediente.set(null);
    if (!c) return;
    try {
      this.expediente.set(await firstValueFrom(this.http.get<ExpedienteParaPrestamo>('/api/prestamos/expediente', { params: { codigo: c } })));
      this.errores.update((e) => ({ ...e, expedienteId: '' }));
    } catch (e) {
      this.errores.update((x) => ({ ...x, expedienteId: mensajeError(e) }));
    }
  }

  protected async confirmar(): Promise<void> {
    const d = this.dialogo();
    if (!d) return;
    this.enviando.set(true);
    this.errores.set({});
    const obs = this.texto2().trim() || null;
    try {
      switch (d.modo) {
        case 'solicitar': {
          if (!this.expediente()) await this.buscar();
          const x = this.expediente();
          if (!x) { this.errores.set({ expedienteId: 'Indique un código de expediente válido.' }); return; }
          const r = await firstValueFrom(this.http.post<{ codigo: string }>('/api/prestamos', { expedienteId: x.id, tipo: this.tipo(), motivo: this.texto2().trim(), dias: this.dias() }));
          this.avisos.ok(`Préstamo ${r.codigo} solicitado.`);
          break;
        }
        case 'aprobar':
          await firstValueFrom(this.http.post(`/api/prestamos/${d.p.id}/aprobar`, { dias: this.dias(), observaciones: obs }));
          this.avisos.ok('Préstamo aprobado.');
          break;
        case 'rechazar':
          await firstValueFrom(this.http.post(`/api/prestamos/${d.p.id}/rechazar`, { motivo: obs }));
          this.avisos.ok('Préstamo rechazado.');
          break;
        case 'entregar':
          await firstValueFrom(this.http.post(`/api/prestamos/${d.p.id}/entregar`, { observaciones: obs }));
          this.avisos.ok('Entrega registrada.');
          break;
        case 'devolver':
          await firstValueFrom(this.http.post(`/api/prestamos/${d.p.id}/devolver`, { observaciones: obs }));
          this.avisos.ok(d.p.tipo === 'Fisico' ? 'Devolución registrada.' : 'Préstamo terminado.');
          break;
      }
      this.dlg()?.nativeElement.close();
      await this.cargar();
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
    } finally {
      this.enviando.set(false);
    }
  }

  protected async cancelar(p: Prestamo): Promise<void> {
    if (!await preguntar(`¿Cancelar la solicitud ${p.codigo}?`)) return;
    try {
      await firstValueFrom(this.http.post(`/api/prestamos/${p.id}/cancelar`, {}));
      this.avisos.ok('Solicitud cancelada.');
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }
}
