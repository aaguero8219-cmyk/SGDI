import { HttpClient } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ExpedienteFisico, NOMBRE_TIPO_UBICACION, TipoUbicacion, UbicacionFisica } from '@core/archivo';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { EtiquetasService } from '@core/etiquetas.service';
import { Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';
import { Selector } from '@shared/selector';
import { FuentesService } from '@core/fuentes';

import { preguntar } from '@shared/pregunta';
interface NodoUbicacion { u: UbicacionFisica; hijos: NodoUbicacion[]; }
interface FormUbicacion { id: string | null; codigo: string; nombre: string; tipo: TipoUbicacion; padreId: string; capacidad: number | null; observaciones: string; }

/** Archivo físico: árbol topográfico (edificio › depósito › estante › caja), ocupación y carpetas guardadas en cada ubicación. */
@Component({
  selector: 'app-archivo-fisico',
  imports: [FormsModule, RouterLink, NgTemplateOutlet, Icono, Vacio, Nivel, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Gestión de archivo</div><h1>Archivo físico</h1>
        <p>Dónde está cada carpeta en papel. Las cajas tienen capacidad; cada ingreso, reubicación o transferencia queda como movimiento del expediente.</p></div>
      @if (gestiona) { <button class="btn" type="button" (click)="nueva(null)"><app-icono nombre="plus" [tam]="16" />Nueva ubicación</button> }
    </div>
    @if (!gestiona) {
      <div class="aviso-banda info pequeno" style="margin-bottom:1rem"><app-icono nombre="info" /><div>Vista de consulta. Crear, editar o desactivar ubicaciones y ubicar
        expedientes requiere el permiso «Gestionar archivo físico» (rol Archivista). Si se lo acaban de asignar, cierre sesión y vuelva a ingresar.</div></div>
    }
    @if (error()) { <div class="aviso-banda error"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
    <div class="rejilla r-principal">
      <section class="tarjeta">
        <div class="tarjeta-cab fila-entre"><h2>Ubicaciones</h2>
          <label class="interruptor pequeno"><input type="checkbox" [ngModel]="verInactivas()" (ngModelChange)="verInactivas.set($event)" /> Ver inactivas</label></div>
        <ng-template #rama let-nodos>
          <ul class="arbol">
            @for (n of nodos; track n.u.id) {
              <li>
                <button type="button" class="arbol-nodo" [class.sel]="sel()?.id === n.u.id" [attr.aria-current]="sel()?.id === n.u.id" (click)="elegir(n.u)">
                  <app-icono [nombre]="icono(n.u.tipo)" [tam]="15" />
                  <span>{{ n.u.nombre }} <span class="mono tenue">{{ n.u.codigo }}</span>@if (!n.u.activa) { <span class="pastilla">inactiva</span> }</span>
                  @if (n.u.capacidad) { <small>{{ n.u.expedientes }}/{{ n.u.capacidad }}</small> } @else if (n.u.expedientes) { <small>{{ n.u.expedientes }}</small> }
                </button>
                @if (n.hijos.length) { <ng-container *ngTemplateOutlet="rama; context: { $implicit: n.hijos }" /> }
              </li>
            }
          </ul>
        </ng-template>
        @if (arbol().length) { <ng-container *ngTemplateOutlet="rama; context: { $implicit: arbol() }" /> }
        @else { <app-vacio icono="archive" titulo="Sin ubicaciones" [texto]="gestiona ? 'Cree el primer edificio o depósito.' : 'Aún no se registran ubicaciones.'" /> }
      </section>

      <section class="tarjeta">
        @if (sel(); as u) {
          <div class="tarjeta-cab fila-entre">
            <div><h2>{{ u.nombre }}</h2><p>{{ u.ruta }}</p></div>
            @if (gestiona) {
              <span class="fila-btn">
                @if (u.tipo !== 'Caja' && u.activa) { <button class="btn sec chico" type="button" (click)="nueva(u)"><app-icono nombre="plus" [tam]="14" />Dentro</button> }
                <button class="btn sec chico" type="button" (click)="editar(u)"><app-icono nombre="pencil" [tam]="14" />Editar</button>
                @if (u.activa) { <button class="btn fantasma chico" type="button" (click)="desactivar(u)"><app-icono nombre="circle-x" [tam]="14" />Desactivar</button> }
              </span>
            }
          </div>
          <dl class="dl">
            <dt>Tipo</dt><dd>{{ nombreTipo(u.tipo) }}</dd>
            <dt>Código</dt><dd class="mono">{{ u.codigo }}</dd>
            <dt>Ocupación</dt><dd>
              @if (u.capacidad) {
                {{ u.expedientes }} de {{ u.capacidad }} carpetas
                <div class="ocupacion" [class.lleno]="u.expedientes >= u.capacidad" style="margin-top:4px"><i [style.width.%]="(u.expedientes / u.capacidad) * 100"></i></div>
              } @else { {{ u.expedientes }} carpetas (sin límite) }</dd>
            @if (u.observaciones) { <dt>Observaciones</dt><dd>{{ u.observaciones }}</dd> }
          </dl>
          <div class="tarjeta-cab" style="margin:1.2rem 0 .6rem"><h2>Carpetas aquí ({{ contenido().length }})</h2></div>
          @if (gestiona && u.activa) {
            <form class="pila" style="gap:8px;margin-bottom:1rem" (ngSubmit)="guardarAqui(u)" novalidate>
              <label class="campo"><span>Ubicar carpetas aquí</span>
                <app-selector name="aqui" multiple [fuente]="expedientesFisicos" placeholder="Busque expedientes por código o título; elija uno o varios"
                  [ngModel]="aqui()" (ngModelChange)="aqui.set($event)" />
                @if (u.capacidad) { <small class="ayuda">Espacio libre: {{ libre(u) }} carpeta(s).</small> }</label>
              @if (aqui().length) {
                <label class="campo"><span>Motivo <em>*</em></span><input name="motivoAqui" maxlength="500" [ngModel]="motivoAqui()" (ngModelChange)="motivoAqui.set($event)" placeholder="Ingreso al archivo, reorganización…" /></label>
                <button class="btn chico" type="submit" style="justify-self:start" [disabled]="motivoAqui().trim().length < 5 || guardandoAqui() || (!!u.capacidad && aqui().length > libre(u))">
                  <app-icono nombre="map-pin" [tam]="14" />{{ guardandoAqui() ? 'Ubicando…' : 'Ubicar ' + aqui().length + ' carpeta(s)' }}</button>
                @if (u.capacidad && aqui().length > libre(u)) { <small class="error-campo">No caben: hay {{ libre(u) }} espacio(s) libre(s).</small> }
              }
            </form>
          }
          <ul class="lista">
            @for (e of contenido(); track e.id) {
              <li class="con-boton"><a class="fila-boton" [routerLink]="['/expedientes', e.id]">
                <span class="ico-c"><app-icono nombre="folder-open" /></span>
                <span class="txt"><b>{{ e.titulo ?? 'Expediente reservado' }}</b>
                  <small><span class="mono">{{ e.codigo }}</span> · {{ e.fase === 'Gestion' ? 'Gestión' : e.fase }}@if (e.prestadoA) { · <b>prestada a {{ e.prestadoA }}</b> }</small></span>
                <app-nivel [codigo]="e.nivelAcceso" />
              </a></li>
            } @empty { <li class="tenue pequeno">Ninguna carpeta en esta ubicación.</li> }
          </ul>
        } @else { <app-vacio icono="map-pin" titulo="Elija una ubicación" texto="Verá su ocupación y las carpetas que guarda." /> }
      </section>
    </div>

    <dialog #dlg aria-labelledby="tit-ub">
      @if (form(); as f) {
      <form (ngSubmit)="guardar()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-ub">{{ f.id ? 'Editar ubicación' : 'Nueva ubicación' }}</h2><p>Las cajas guardan carpetas; los demás tipos guardan otras ubicaciones.</p></div>
          <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          <div class="fila-form">
            <label class="campo"><span>Código <em>*</em></span><input name="codigo" maxlength="40" [ngModel]="f.codigo" (ngModelChange)="campo('codigo', $event)" [attr.aria-invalid]="!!errores()['codigo']" />
              @if (errores()['codigo']) { <small class="error-campo">{{ errores()['codigo'] }}</small> }</label>
            <label class="campo"><span>Tipo</span>
              <select name="tipo" [ngModel]="f.tipo" (ngModelChange)="campo('tipo', $event)">
                @for (t of etq.codigos('tipo_ubicacion', tipos, f.tipo); track t) { <option [value]="t">{{ nombreTipo(t) }}</option> }</select></label>
          </div>
          <label class="campo"><span>Nombre <em>*</em></span><input name="nombre" maxlength="160" [ngModel]="f.nombre" (ngModelChange)="campo('nombre', $event)" [attr.aria-invalid]="!!errores()['nombre']" />
            @if (errores()['nombre']) { <small class="error-campo">{{ errores()['nombre'] }}</small> }</label>
          <label class="campo"><span>Dentro de</span>
            <app-selector name="padre" [opciones]="optContenedores()" placeholder="Nivel superior" [invalido]="!!errores()['padreId']"
              [ngModel]="f.padreId" (ngModelChange)="campo('padreId', $event)" />
            @if (errores()['padreId']) { <small class="error-campo">{{ errores()['padreId'] }}</small> }</label>
          <div class="fila-form">
            <label class="campo"><span>Capacidad (carpetas)</span><input type="number" min="1" name="cap" [ngModel]="f.capacidad" (ngModelChange)="campo('capacidad', $event)" [attr.aria-invalid]="!!errores()['capacidad']" />
              <small class="ayuda">Vacío = sin límite.</small>
              @if (errores()['capacidad']) { <small class="error-campo">{{ errores()['capacidad'] }}</small> }</label>
          </div>
          <label class="campo"><span>Observaciones</span><textarea name="obs" rows="2" maxlength="500" [ngModel]="f.observaciones" (ngModelChange)="campo('observaciones', $event)"></textarea></label>
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="!f.codigo.trim() || !f.nombre.trim()"><app-icono nombre="save" [tam]="16" />Guardar</button></div>
      </form>
      }
    </dialog>
  `,
})
export class ArchivoFisico {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly gestiona = inject(SesionService).tiene('archivo_fisico.gestionar');
  protected readonly tipos: TipoUbicacion[] = ['Edificio', 'Deposito', 'Estante', 'Caja', 'Otro'];
  protected readonly etq = inject(EtiquetasService).usar('tipo_ubicacion');
  protected readonly nombreTipo = (t: TipoUbicacion) => this.etq.nombre('tipo_ubicacion', t, NOMBRE_TIPO_UBICACION[t]);
  protected readonly todas = signal<UbicacionFisica[]>([]);
  protected readonly verInactivas = signal(false);
  protected readonly sel = signal<UbicacionFisica | null>(null);
  protected readonly contenido = signal<ExpedienteFisico[]>([]);
  protected readonly error = signal('');
  protected readonly form = signal<FormUbicacion | null>(null);
  protected readonly errores = signal<Record<string, string>>({});
  private readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');

  protected readonly arbol = computed<NodoUbicacion[]>(() => {
    const visibles = this.todas().filter((u) => u.activa || this.verInactivas());
    const ids = new Set(visibles.map((u) => u.id));
    const nodos = new Map(visibles.map((u) => [u.id, { u, hijos: [] as NodoUbicacion[] }]));
    const raices: NodoUbicacion[] = [];
    for (const n of nodos.values()) {
      if (n.u.padreId && ids.has(n.u.padreId)) nodos.get(n.u.padreId)!.hijos.push(n);
      else raices.push(n);
    }
    return raices;
  });
  protected readonly contenedores = computed(() => this.todas().filter((u) => u.activa && u.tipo !== 'Caja'));
  protected readonly optContenedores = computed(() => this.contenedores().map((u) => ({ id: u.id, codigo: u.codigo, etiqueta: u.ruta, icono: 'map-pin',
    deshabilitada: u.id === this.form()?.id, motivo: 'Es la misma ubicación que edita.' })));

  ngOnInit(): void {
    void this.cargar();
  }

  protected icono(t: TipoUbicacion): string {
    return t === 'Edificio' ? 'building-2' : t === 'Deposito' ? 'archive' : t === 'Estante' ? 'boxes' : t === 'Caja' ? 'package-check' : 'map-pin';
  }

  private async cargar(): Promise<void> {
    try {
      this.todas.set(await firstValueFrom(this.http.get<UbicacionFisica[]>('/api/ubicaciones')));
      const s = this.sel();
      if (s) this.sel.set(this.todas().find((u) => u.id === s.id) ?? null);
    } catch (e) {
      this.error.set(mensajeError(e, 'No se pudieron cargar las ubicaciones.'));
    }
  }

  protected readonly aqui = signal<string[]>([]);
  protected readonly motivoAqui = signal('');
  protected readonly guardandoAqui = signal(false);
  /** Expedientes visibles que no están ya en la ubicación elegida. */
  protected readonly expedientesFisicos = inject(FuentesService).expedientes({ excluir: () => this.contenido().map((e) => e.id) });

  protected libre(u: UbicacionFisica): number {
    return Math.max(0, (u.capacidad ?? 0) - u.expedientes);
  }

  /** Registra el movimiento de cada carpeta elegida hacia esta ubicación. */
  protected async guardarAqui(u: UbicacionFisica): Promise<void> {
    this.guardandoAqui.set(true);
    const ids = this.aqui();
    const fallidos: string[] = [];
    for (const id of ids) {
      try {
        await firstValueFrom(this.http.post(`/api/expedientes/${id}/ubicacion`, { ubicacionId: u.id, motivo: this.motivoAqui().trim(), folios: null }));
      } catch (e) {
        fallidos.push(id);
        const c = erroresCampo(e);
        this.avisos.error(c['ubicacionId'] ?? c['motivo'] ?? mensajeError(e));
      }
    }
    this.guardandoAqui.set(false);
    const hechos = ids.length - fallidos.length;
    if (hechos) this.avisos.ok(hechos === 1 ? 'Carpeta ubicada.' : `${hechos} carpetas ubicadas.`);
    this.aqui.set(fallidos);
    if (!fallidos.length) this.motivoAqui.set('');
    await this.cargar();
    const actual = this.todas().find((x) => x.id === u.id);
    if (actual) await this.elegir(actual);
  }

  protected async elegir(u: UbicacionFisica): Promise<void> {
    this.sel.set(u);
    this.aqui.set([]);
    this.contenido.set([]);
    try {
      this.contenido.set(await firstValueFrom(this.http.get<ExpedienteFisico[]>(`/api/ubicaciones/${u.id}/expedientes`)));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected nueva(padre: UbicacionFisica | null): void {
    const tipo: TipoUbicacion = !padre ? 'Edificio' : padre.tipo === 'Edificio' ? 'Deposito' : padre.tipo === 'Deposito' ? 'Estante' : 'Caja';
    this.abrir({ id: null, codigo: '', nombre: '', tipo, padreId: padre?.id ?? '', capacidad: null, observaciones: '' });
  }

  protected editar(u: UbicacionFisica): void {
    this.abrir({ id: u.id, codigo: u.codigo, nombre: u.nombre, tipo: u.tipo, padreId: u.padreId ?? '', capacidad: u.capacidad, observaciones: u.observaciones ?? '' });
  }

  private abrir(f: FormUbicacion): void {
    this.errores.set({});
    this.form.set(f);
    this.dlg()?.nativeElement.showModal();
  }

  protected campo<K extends keyof FormUbicacion>(k: K, v: FormUbicacion[K]): void {
    this.form.update((f) => (f ? { ...f, [k]: v } : f));
  }

  protected async guardar(): Promise<void> {
    const f = this.form();
    if (!f) return;
    const cuerpo = {
      codigo: f.codigo.trim(), nombre: f.nombre.trim(), tipo: f.tipo, padreId: f.padreId || null,
      capacidad: f.capacidad ? Number(f.capacidad) : null, observaciones: f.observaciones.trim() || null,
    };
    try {
      if (f.id) await firstValueFrom(this.http.put(`/api/ubicaciones/${f.id}`, cuerpo));
      else await firstValueFrom(this.http.post('/api/ubicaciones', cuerpo));
      this.dlg()?.nativeElement.close();
      this.avisos.ok(f.id ? 'Ubicación actualizada.' : 'Ubicación creada.');
      await this.cargar();
    } catch (e) {
      this.errores.set(erroresCampo(e));
      this.avisos.error(mensajeError(e));
    }
  }

  protected async desactivar(u: UbicacionFisica): Promise<void> {
    if (!await preguntar(`¿Desactivar ${u.nombre}? Debe estar vacía; queda en el historial de movimientos.`)) return;
    try {
      await firstValueFrom(this.http.post(`/api/ubicaciones/${u.id}/desactivar`, {}));
      this.avisos.ok('Ubicación desactivada.');
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }
}
