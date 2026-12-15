import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, signal, viewChild } from '@angular/core';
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

type Bandeja = 'mios' | 'revisar' | 'firmar' | 'emitidos';

@Component({
  selector: 'app-redaccion',
  imports: [FormsModule, RouterLink, Icono, Vacio, HacePipe, Nivel],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Producción documental</div><h1>Redactar documento</h1>
        <p>Elija el tipo documental, llene los datos y escriba el cuerpo: el sistema lo arma con la plantilla, quien firma lo firma con firma digital y se envía.</p></div>
      @if (sesion.tiene('documentos.crear')) { <button class="btn" type="button" (click)="abrirNuevo()"><app-icono nombre="plus" [tam]="16" />Nuevo documento</button> }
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
            <span class="txt"><b>{{ b.titulo }}</b>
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
          <p>{{ tipoElegido() ? 'Elija la plantilla de «' + tipo(tipoElegido()!) + '».' : '¿Qué tipo de documento va a redactar? El sistema toma la plantilla de ese tipo.' }}</p></div>
        <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
      <div class="dlg-cuerpo">
        @if (respondeA()) {
          <div class="aviso-banda info" style="margin-bottom:.8rem"><app-icono nombre="reply" />
            <div>La respuesta queda ligada a <b class="mono">{{ respondeA()!.codigo }}</b>: toma su asunto, su remitente como destinatario y su expediente.
              Al emitirla, lo que ese documento tenga pendiente para usted se da por atendido.</div></div>
        }
        <label class="campo"><span>Título</span><input name="titulo" maxlength="300" placeholder="Puede definirlo después" [ngModel]="titulo()" (ngModelChange)="titulo.set($event)" /></label>
        @if (!tipoElegido()) {
          <div class="tarjetas-tipo" style="margin-top:.8rem" role="list" aria-label="Tipos documentales con plantilla">
            @for (t of tiposConPlantilla(); track t.codigo) {
              <button type="button" class="acceso" role="listitem" (click)="elegirTipo(t.codigo)" [disabled]="creando()">
                <span class="ico-c"><app-icono [nombre]="t.formulario ? 'pen-line' : 'file-text'" /></span>
                <span><b>{{ tipo(t.codigo) }}</b><small class="tenue">{{ t.plantillas.length === 1 ? t.plantillas[0].nombre : t.plantillas.length + ' plantillas' }}@if (t.firma) { · firma digital }</small></span>
              </button>
            }
            <button type="button" class="acceso" role="listitem" (click)="crear(null)" [disabled]="creando()">
              <span class="ico-c"><app-icono nombre="plus" /></span><span><b>En blanco</b><small class="tenue">Sin plantilla</small></span>
            </button>
          </div>
          @if (cargandoPlantillas()) { <p class="tenue pequeno">Cargando plantillas…</p> }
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
    })).sort((a, b) => (this.tipos()[a.codigo]?.orden ?? 0) - (this.tipos()[b.codigo]?.orden ?? 0) || this.tipo(a.codigo).localeCompare(this.tipo(b.codigo)));
  });
  protected readonly plantillasDelTipo = computed(() => this.plantillas().filter((p) => p.tipoDocumental === this.tipoElegido()));

  constructor() {
    void inject(CatalogosService).mapa('tipo_documental').then((m) => this.tipos.set(m));
    effect(() => void this.cargar(this.bandeja()));
    const responde = this.consulta.get('responde');
    if (responde && this.sesion.tiene('documentos.crear'))
      queueMicrotask(() => void this.abrirNuevo({ id: responde, codigo: this.consulta.get('codigo') ?? 'el documento' }));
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
  protected estado = (e: EstadoBorrador) => NOMBRE_ESTADO_BORRADOR[e];
  protected clase = (e: EstadoBorrador) => CLASE_ESTADO_BORRADOR[e];
  protected vacio = () => ({ mios: 'No tiene borradores en curso', revisar: 'Nada pendiente de su revisión', firmar: 'Nada pendiente de su firma', emitidos: 'Aún no hay documentos emitidos' })[this.bandeja()];

  protected async abrirNuevo(responde: { id: string; codigo: string } | null = null): Promise<void> {
    this.respondeA.set(responde);
    this.titulo.set('');
    this.tipoElegido.set(null);
    this.dlg().nativeElement.showModal();
    if (!this.plantillas().length) {
      this.cargandoPlantillas.set(true);
      this.plantillas.set(await firstValueFrom(this.http.get<Plantilla[]>('/api/plantillas', { params: { soloActivas: true } })).catch(() => []));
      this.cargandoPlantillas.set(false);
    }
  }

  /** Con una sola plantilla (o una predeterminada), el tipo documental basta para empezar. */
  protected elegirTipo(codigo: string): void {
    const lista = this.plantillas().filter((p) => p.tipoDocumental === codigo);
    if (lista.length === 1) { void this.crear(lista[0].id); return; }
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
