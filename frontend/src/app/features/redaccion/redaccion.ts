import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, effect, inject, signal, viewChild } from '@angular/core';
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
      <div><div class="ceja">Trabajo</div><h1>Redactar documento</h1>
        <p>Redacte desde una plantilla, envíe a revisión y emita con firma: el sistema asigna el consecutivo, genera el PDF y lo cifra.</p></div>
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

    <dialog #dlg aria-labelledby="tit-nuevo" style="max-width:760px">
      <div class="dlg-cab"><div><h2 id="tit-nuevo">Nuevo documento</h2><p>Elija una plantilla; las variables (empresa, fecha, su nombre…) se completan solas.</p></div>
        <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
      <div class="dlg-cuerpo">
        <label class="campo"><span>Título</span><input name="titulo" maxlength="300" placeholder="Puede definirlo después" [ngModel]="titulo()" (ngModelChange)="titulo.set($event)" /></label>
        <div class="accesos" style="margin-top:.6rem">
          @for (p of plantillas(); track p.id) {
            <button type="button" class="acceso" (click)="crear(p.id)" [disabled]="creando()">
              <span class="ico-c"><app-icono nombre="file-text" /></span>
              <span><b>{{ p.nombre }}</b><small class="tenue">{{ p.descripcion ?? tipo(p.tipoDocumental) }}</small></span>
            </button>
          }
          <button type="button" class="acceso" (click)="crear(null)" [disabled]="creando()">
            <span class="ico-c"><app-icono nombre="plus" /></span><span><b>En blanco</b><small class="tenue">Sin plantilla</small></span>
          </button>
        </div>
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
  protected readonly bandeja = signal<Bandeja>((inject(ActivatedRoute).snapshot.queryParamMap.get('bandeja') as Bandeja) ?? 'mios');
  protected readonly lista = signal<BorradorLista[]>([]);
  protected readonly cargando = signal(false);
  protected readonly plantillas = signal<Plantilla[]>([]);
  protected readonly titulo = signal('');
  protected readonly creando = signal(false);
  private readonly tipos = signal<Record<string, ElementoCatalogo>>({});

  constructor() {
    void inject(CatalogosService).mapa('tipo_documental').then((m) => this.tipos.set(m));
    effect(() => void this.cargar(this.bandeja()));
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

  protected async abrirNuevo(): Promise<void> {
    this.titulo.set('');
    this.dlg().nativeElement.showModal();
    if (!this.plantillas().length)
      this.plantillas.set(await firstValueFrom(this.http.get<Plantilla[]>('/api/plantillas', { params: { soloActivas: true } })).catch(() => []));
  }

  protected async crear(plantillaId: string | null): Promise<void> {
    this.creando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ id: string }>('/api/borradores', { plantillaId, titulo: this.titulo().trim() || null }));
      this.dlg().nativeElement.close();
      void this.router.navigate(['/redactar', r.id]);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.creando.set(false);
    }
  }
}
