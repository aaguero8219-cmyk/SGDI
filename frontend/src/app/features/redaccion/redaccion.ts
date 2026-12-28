import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, signal, viewChild } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { CatalogosService } from '@core/documentos';
import { mensajeError } from '@core/interceptor';
import { ElementoCatalogo } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { BorradorLista, CLASE_ESTADO_BORRADOR, EstadoBorrador, NOMBRE_ESTADO_BORRADOR, Plantilla } from '@core/produccion';
import { SesionService } from '@core/sesion.service';
import { HacePipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';
import { ModeloPersonal, UsarComoBase } from './usar-como-base';

type Bandeja = 'mios' | 'revisar' | 'firmar' | 'emitidos';

@Component({
  selector: 'app-redaccion',
  imports: [FormsModule, NgTemplateOutlet, RouterLink, Icono, Vacio, HacePipe, Nivel],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .grupo-tipos { font-size: .8rem; text-transform: uppercase; letter-spacing: .04em; color: var(--texto-tenue); margin: .9rem 0 .4rem; }
    .buscar-tipo { margin-bottom: .2rem; }
    .tipo-tarjeta { position: relative; display: grid; }
    .tipo-tarjeta .acceso { width: 100%; text-align: left; justify-content: flex-start; align-items: flex-start; }
    .tipo-tarjeta:has(.otra-plantilla) .acceso { padding-bottom: 2rem; }
    .otra-plantilla { position: absolute; right: .4rem; bottom: .3rem; font-size: .75rem; }
    .modelo .acceso { padding-right: 2.2rem; }
    .quitar-modelo { position: absolute; top: .35rem; right: .35rem; border: 0; background: transparent; color: var(--texto-tenue); border-radius: 6px; padding: .2rem; cursor: pointer; line-height: 0; }
    .quitar-modelo:hover { background: var(--sup-2); color: var(--texto); }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Producción documental</div><h1>Redactar documento</h1>
        <p>Elija el tipo documental, llene los datos y escriba el cuerpo: el sistema lo arma con la plantilla, quien firma lo firma con firma digital y se envía.</p></div>
      @if (sesion.tiene('documentos.crear')) {
        <div style="display:flex;gap:.5rem;flex-wrap:wrap"><a class="btn sec" routerLink="/actas-reunion"><app-icono nombre="mic" [tam]="16" />Minuta de reunión</a>
          <button class="btn" type="button" (click)="abrirNuevo()"><app-icono nombre="plus" [tam]="16" />Nuevo documento</button></div> }
    </div>
    <section class="tarjeta">
      <div class="tarjeta-cab">
        <div class="pestanas" role="group" aria-label="Bandeja de borradores">
          @for (b of bandejas; track b.v) {
            @if (!b.permiso || sesion.tiene(b.permiso)) {
              <button type="button" [attr.aria-pressed]="bandeja() === b.v" (click)="bandeja.set(b.v)">{{ b.t }}</button> }
          }
        </div>
      </div>
      <ul class="lista" [class.cargando]="cargando()" [attr.aria-busy]="cargando()">
        @for (b of lista(); track b.id) {
          <li class="con-boton"><a class="fila-boton" [routerLink]="b.estado === 'Emitido' && b.documentoId ? ['/documentos', b.documentoId] : ['/redactar', b.id]">
            <span class="ico-c" [class.ok]="b.estado === 'Emitido'"><app-icono [nombre]="b.estado === 'Emitido' ? 'circle-check' : 'pen-line'" /></span>
            <span class="txt"><b>{{ b.titulo || 'Sin título' }}</b>
              <small>{{ tipo(b.tipoDocumental) }}@if (b.plantilla) { · plantilla {{ b.plantilla }} }@if (bandeja() !== 'mios') { · de {{ b.autor }} }
                @if (b.codigoDocumento) { · <span class="mono">{{ b.codigoDocumento }}</span> } · {{ (b.modificadoEn ?? b.creadoEn) | hace }}</small></span>
            <span class="fila-btn" style="align-self:center"><app-nivel [codigo]="b.nivelAcceso" /><span [class]="'pastilla ' + clase(b.estado)">{{ estado(b.estado) }}</span></span>
          </a></li>
        } @empty {
          <li>@if (!cargando()) { <app-vacio icono="pen-line" [titulo]="vacio()" /> }</li>
        }
      </ul>
    </section>

    <dialog #dlg aria-labelledby="tit-nuevo" style="max-width:820px">
      <div class="dlg-cab"><div><h2 id="tit-nuevo">{{ respondeA() ? 'Responder a ' + respondeA()!.codigo : 'Nuevo documento' }}</h2>
          <p>{{ tipoElegido() ? 'Elija la plantilla de «' + tipo(tipoElegido()!) + '».' : '¿Qué tipo de documento va a redactar? Se abre con su plantilla: solo llena los datos y escribe el contenido.' }}</p></div>
        <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
      <div class="dlg-cuerpo">
        @if (respondeA()) {
          <div class="aviso-banda info" style="margin-bottom:.8rem"><app-icono nombre="reply" />
            <div>La respuesta queda ligada a <b class="mono">{{ respondeA()!.codigo }}</b>: toma su asunto, su remitente como destinatario y su expediente.
              Al emitirla, lo que ese documento tenga pendiente para usted se da por atendido.</div></div>
        }
        @if (!tipoElegido()) {
          @if (tiposConPlantilla().length > 6) {
            <label class="campo buscar-tipo"><span class="sr">Buscar tipo documental</span>
              <input name="buscarTipo" type="search" placeholder="Buscar el tipo de documento (oficio, informe, constancia…)" autocomplete="off"
                [ngModel]="filtro()" (ngModelChange)="filtro.set($event)" (keydown.enter)="$event.preventDefault(); primero()" /></label>
          }
          @if (!respondeA() && !filtro().trim()) {
            <div class="aviso-banda ia" style="margin-bottom:.6rem"><app-icono nombre="mic" />
              <div><b>¿Es la minuta de una reunión?</b> Grábela desde el sistema: la IA reconoce quién habla, propone los acuerdos y la minuta se archiva sola.</div>
              <a class="btn chico" routerLink="/actas-reunion" [queryParams]="{ nueva: 1 }" (click)="dlg.close()">Minuta de reunión</a></div>
          }
          @if (modelos().length && !respondeA()) {
            <h3 class="grupo-tipos">Mis modelos</h3>
            <div class="tarjetas-tipo" role="list" aria-label="Modelos personales">
              @for (m of modelos(); track m.id) {
                <div class="tipo-tarjeta modelo" role="listitem">
                  <button type="button" class="acceso" (click)="usarModelo(m)" [disabled]="creando()">
                    <span class="ico-c"><app-icono nombre="copy" /></span>
                    <span><b>{{ m.nombre }}</b><small class="tenue">{{ tipo(m.tipoDocumental) }}@if (m.asunto) { · {{ m.asunto }} }</small></span>
                  </button>
                  <button type="button" class="quitar-modelo" (click)="comoBase.quitarModelo(m)" [attr.aria-label]="'Quitar el modelo ' + m.nombre" title="Quitar el modelo"><app-icono nombre="x" [tam]="14" /></button>
                </div>
              }
            </div>
          }
          @if (frecuentes().length && !filtro().trim()) {
            <h3 class="grupo-tipos">Los que más usa</h3>
            <div class="tarjetas-tipo" role="list" aria-label="Tipos documentales que más usa">
              @for (t of frecuentes(); track t.codigo) { <ng-container *ngTemplateOutlet="tarjeta; context: { $implicit: t }" /> }
            </div>
            <h3 class="grupo-tipos">Todos los tipos</h3>
          }
          <div class="tarjetas-tipo" role="list" aria-label="Tipos documentales con plantilla">
            @for (t of visibles(); track t.codigo) { <ng-container *ngTemplateOutlet="tarjeta; context: { $implicit: t }" /> }
            @if (!filtro().trim()) {
              <div class="tipo-tarjeta" role="listitem"><button type="button" class="acceso" (click)="crear(null)" [disabled]="creando()">
                <span class="ico-c"><app-icono nombre="plus" /></span><span><b>En blanco</b><small class="tenue">Sin plantilla: escribe todo el texto</small></span>
              </button></div>
            } @else if (!visibles().length) { <p class="tenue pequeno">Ningún tipo coincide con «{{ filtro() }}».</p> }
          </div>
          @if (cargandoPlantillas()) { <p class="tenue pequeno">Cargando plantillas…</p> }
          <details class="pequeno" style="margin-top:.8rem"><summary class="tenue">Ponerle título desde ya (opcional)</summary>
            <label class="campo" style="margin-top:.4rem"><span>Título</span><input name="titulo" maxlength="300" placeholder="Si lo deja vacío, se usa el asunto" [ngModel]="titulo()" (ngModelChange)="titulo.set($event)" /></label>
          </details>
          <ng-template #tarjeta let-t>
            <div class="tipo-tarjeta" role="listitem">
              <button type="button" class="acceso" (click)="elegirTipo(t.codigo)" [disabled]="creando()">
                <span class="ico-c"><app-icono [nombre]="t.formulario ? 'pen-line' : 'file-text'" /></span>
                <span><b>{{ tipo(t.codigo) }}</b>
                  <small class="tenue">{{ descripcion(t.codigo) ?? (t.plantillas.length === 1 ? t.plantillas[0].nombre : (t.predeterminada?.nombre ?? t.plantillas.length + ' plantillas')) }}@if (t.firma) { · firma digital }</small></span>
              </button>
              @if (t.plantillas.length > 1) {
                <button type="button" class="btn fantasma chico otra-plantilla" (click)="tipoElegido.set(t.codigo)" [disabled]="creando()"
                  [attr.aria-label]="'Elegir otra plantilla de ' + tipo(t.codigo)">{{ t.predeterminada ? 'Otra plantilla' : 'Elegir plantilla' }}</button>
              }
            </div>
          </ng-template>
        } @else {
          <div class="accesos" style="margin-top:.6rem">
            @for (p of plantillasDelTipo(); track p.id) {
              <button type="button" class="acceso" (click)="crear(p.id)" [disabled]="creando()">
                <span class="ico-c"><app-icono [nombre]="p.word && !p.soloCuerpo ? 'file-text' : 'pen-line'" /></span>
                <span><b>{{ p.nombre }}@if (p.predeterminada) { <span class="pastilla ok" style="margin-left:.4rem">Predeterminada</span> }</b>
                  <small class="tenue">{{ p.descripcion ?? (p.word && !p.soloCuerpo ? 'Documento completo en Word' : 'Datos, remitentes y cuerpo') }}@if (p.requiereFirma) { · firma digital }</small></span>
              </button>
            }
          </div>
          <button type="button" class="btn fantasma chico" style="margin-top:.6rem" (click)="tipoElegido.set(null)"><app-icono nombre="arrow-left" [tam]="14" />Otro tipo</button>
        }
      </div>
    </dialog>
  `,
})
export class Redaccion {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  protected readonly comoBase = inject(UsarComoBase);
  protected readonly modelos = this.comoBase.modelos;
  private readonly avisos = inject(NotificacionesService);
  protected readonly sesion = inject(SesionService);
  protected readonly dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  protected readonly bandejas: { v: Bandeja; t: string; permiso?: string }[] = [
    { v: 'mios', t: 'Mis borradores' }, { v: 'revisar', t: 'Por revisar', permiso: 'documentos.revisar' },
    { v: 'firmar', t: 'Por firmar', permiso: 'documentos.firmar' }, { v: 'emitidos', t: 'Emitidos' },
  ];
  private readonly consulta = inject(ActivatedRoute).snapshot.queryParamMap;
  protected readonly bandeja = signal<Bandeja>((this.consulta.get('bandeja') as Bandeja) ?? 'mios');
  protected readonly lista = signal<BorradorLista[]>([]);
  protected readonly cargando = signal(false);
  protected readonly plantillas = signal<Plantilla[]>([]);
  protected readonly titulo = signal('');
  protected readonly creando = signal(false);
  protected readonly cargandoPlantillas = signal(false);
  protected readonly tipoElegido = signal<string | null>(null);
  /** Documento al que se responde (botón «Responder» de la ficha). */
  protected readonly respondeA = signal<{ id: string; codigo: string } | null>(null);
  private readonly tipos = signal<Record<string, ElementoCatalogo>>({});
  /** Tipos documentales que tienen al menos una plantilla activa, en el orden del catálogo. */
  protected readonly tiposConPlantilla = computed(() => {
    const m = new Map<string, Plantilla[]>();
    for (const p of this.plantillas()) m.set(p.tipoDocumental, [...(m.get(p.tipoDocumental) ?? []), p]);
    return [...m.entries()].map(([codigo, plantillas]) => ({
      codigo, plantillas, formulario: plantillas.some((p) => p.soloCuerpo), firma: plantillas.some((p) => p.soloCuerpo && p.requiereFirma),
      predeterminada: plantillas.find((p) => p.predeterminada) ?? null,
    })).sort((a, b) => (this.tipos()[a.codigo]?.orden ?? 0) - (this.tipos()[b.codigo]?.orden ?? 0) || this.tipo(a.codigo).localeCompare(this.tipo(b.codigo)));
  });
  protected readonly filtro = signal('');
  /** Tipos que la persona redactó más (en el último año), con plantilla activa. */
  private readonly usos = signal<{ tipo: string; usos: number }[]>([]);
  protected readonly frecuentes = computed(() => {
    const todos = this.tiposConPlantilla();
    if (todos.length <= 4) return [];
    return this.usos().map((u) => todos.find((t) => t.codigo === u.tipo)).filter((t) => !!t).slice(0, 4);
  });
  protected readonly visibles = computed(() => {
    const q = this.normal(this.filtro());
    return q ? this.tiposConPlantilla().filter((t) => this.normal(`${this.tipo(t.codigo)} ${this.descripcion(t.codigo) ?? ''} ${t.plantillas.map((p) => p.nombre).join(' ')}`).includes(q))
      : this.tiposConPlantilla();
  });
  protected readonly plantillasDelTipo = computed(() => this.plantillas().filter((p) => p.tipoDocumental === this.tipoElegido()));

  constructor() {
    void inject(CatalogosService).mapa('tipo_documental').then((m) => this.tipos.set(m));
    effect(() => void this.cargar(this.bandeja()));
    const responde = this.consulta.get('responde');
    if (responde && this.sesion.tiene('documentos.crear'))
      queueMicrotask(() => void this.abrirNuevo({ id: responde, codigo: this.consulta.get('codigo') ?? 'el documento' }));
    // «Nuevo documento» desde la paleta (Ctrl+K): abre directo el diálogo para elegir el tipo.
    else if (this.consulta.get('nuevo') && this.sesion.tiene('documentos.crear')) queueMicrotask(() => void this.abrirNuevo());
  }

  private async cargar(b: Bandeja): Promise<void> {
    this.cargando.set(true);
    try {
      this.lista.set(await firstValueFrom(this.http.get<BorradorLista[]>('/api/borradores', { params: { bandeja: b } })));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.cargando.set(false);
    }
  }

  protected tipo = (c: string) => this.tipos()[c]?.nombre ?? c;
  protected descripcion = (c: string) => this.tipos()[c]?.descripcion?.trim() || null;
  private normal = (t: string) => t.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().trim();
  /** Enter en el buscador: abre el primer tipo que coincide. */
  protected primero(): void {
    const t = this.visibles()[0];
    if (t) this.elegirTipo(t.codigo);
  }
  protected estado = (e: EstadoBorrador) => NOMBRE_ESTADO_BORRADOR[e];
  protected clase = (e: EstadoBorrador) => CLASE_ESTADO_BORRADOR[e];
  protected vacio = () => ({ mios: 'No tiene borradores en curso', revisar: 'Nada pendiente de su revisión', firmar: 'Nada pendiente de su firma', emitidos: 'Aún no hay documentos emitidos' })[this.bandeja()];

  protected async abrirNuevo(responde: { id: string; codigo: string } | null = null): Promise<void> {
    this.respondeA.set(responde);
    this.titulo.set('');
    this.tipoElegido.set(null);
    this.filtro.set('');
    this.dlg().nativeElement.showModal();
    void this.comoBase.cargarModelos();
    void firstValueFrom(this.http.get<{ tipo: string; usos: number }[]>('/api/borradores/tipos-frecuentes')).then((u) => this.usos.set(u)).catch(() => undefined);
    if (!this.plantillas().length) {
      this.cargandoPlantillas.set(true);
      this.plantillas.set(await firstValueFrom(this.http.get<Plantilla[]>('/api/plantillas', { params: { soloActivas: true } })).catch(() => []));
      this.cargandoPlantillas.set(false);
    }
  }

  protected async usarModelo(m: ModeloPersonal): Promise<void> {
    this.creando.set(true);
    try {
      this.dlg().nativeElement.close();
      await this.comoBase.crear({ borradorId: m.borradorId });
    } finally {
      this.creando.set(false);
    }
  }

  /** Con una sola plantilla, o con una predeterminada, el tipo documental basta para empezar. */
  protected elegirTipo(codigo: string): void {
    const lista = this.plantillas().filter((p) => p.tipoDocumental === codigo);
    const directa = lista.length === 1 ? lista[0] : lista.find((p) => p.predeterminada);
    if (directa) { void this.crear(directa.id); return; }
    this.tipoElegido.set(codigo);
  }

  protected async crear(plantillaId: string | null): Promise<void> {
    this.creando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ id: string }>('/api/borradores', { plantillaId, titulo: this.titulo().trim() || null, respondeA: this.respondeA()?.id ?? null }));
      this.dlg().nativeElement.close();
      void this.router.navigate(['/redactar', r.id]);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.creando.set(false);
    }
  }
}
