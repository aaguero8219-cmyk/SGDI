import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';

interface OrganoLibro { id: string; codigo: string; nombre: string; legaliza: boolean; abierto: boolean; porAsentar: number; tieneTomos: boolean }
interface Libro {
  id: string; organoId: string; organo: string; tomo: number; anio: number; estado: 'Abierto' | 'Cerrado'; aperturaEn: string; aperturaDocumentoId: string | null;
  cierreEn: string | null; cierreDocumentoId: string | null; indiceDocumentoId: string | null; huellaIndice: string | null; observaciones: string | null; asientos?: number;
  aperturaFirmada: boolean; cierreFirmado: boolean; deAnioAnterior: boolean;
  verificadoEn: string | null; verificacionAlteradas: number; verificacionSinLeer: number;
}
interface Asiento { numero: number; sesionId: string; sesion: string; tipo: string; fecha: string; documentoId: string; codigo: string; titulo: string; versionNumero: number; huella: string; asentado: string; anulado: boolean; selloVence: string | null }
interface Nota { id: string; asiento: number; tipo: 'Correccion' | 'Anulacion' | 'Reposicion'; texto: string; creadoEn: string; documentoId: string | null; codigo: string | null }
interface Detalle { libro: Libro; organo: { id: string; codigo: string; nombre: string }; asientos: Asiento[]; notas: Nota[]; porAsentar: number; pendientesAnio: number; legaliza: boolean }
interface Verificacion { total: number; alteradas: number; sinVerificar: number; indiceIntegro: boolean | null; sinSello: number; verificadoEn: string; asientos: { numero: number; titulo: string; integro: boolean | null }[] }

/**
 * Libro de actas electrónico: tomos abiertos y cerrados por la Auditoría Interna (art. 22 e Ley General de Control Interno),
 * actas asentadas con su huella SHA-256, verificación de integridad e índice electrónico (NTN-006).
 */
@Component({
  selector: 'app-libros-actas',
  imports: [FormsModule, RouterLink, Icono, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .la-cuerpo { display: grid; grid-template-columns: minmax(0, 20rem) minmax(0, 1fr); gap: 1rem; align-items: start; }
    @media (max-width: 900px) { .la-cuerpo { grid-template-columns: minmax(0, 1fr); } }
    .la-lista { list-style: none; margin: 0; padding: 0; }
    .la-lista button { display: block; width: 100%; text-align: left; font: inherit; background: none; border: 1px solid transparent; border-radius: 8px; padding: .55rem .7rem; cursor: pointer; color: inherit; }
    .la-lista button[aria-current="true"] { background: var(--sup-2, #eef2f8); border-color: var(--borde, #e2e7f0); }
    .la-lista small { color: var(--texto-tenue, #64748b); }
    .huella { font-family: var(--mono, monospace); font-size: .72rem; overflow-wrap: anywhere; color: var(--texto-tenue, #64748b); }
    .chip-est { display: inline-flex; align-items: center; gap: .25rem; font-size: .72rem; font-weight: 600; padding: .08rem .45rem; border-radius: 99px; background: var(--sup-2, #eef2f8); white-space: nowrap; }
    .chip-est.ok { background: #dcfce7; color: #166534; } .chip-est.mal { background: #fee2e2; color: #991b1b; }
    :host-context(.oscuro) .chip-est.ok { background: #123d24; color: #bbf7d0; } :host-context(.oscuro) .chip-est.mal { background: #4c1d1d; color: #fecaca; }
    .org { display: flex; justify-content: space-between; gap: .6rem; align-items: center; padding: .55rem 0; border-top: 1px solid var(--borde, #e2e7f0); flex-wrap: wrap; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja"><a routerLink="/acuerdos/sesiones">Sesiones y actas</a></div><h1>Libro de actas</h1>
        <p>Cada tomo agrupa las actas de un año y lo abre y lo cierra la Auditoría Interna con razones firmadas digitalmente. Las actas firmadas se asientan con su huella digital, que sustituye la foliación; al cierre se emite el índice electrónico.</p></div>
    </div>

    @for (l of anteriores(); track l.id) {
      <div class="aviso-banda aviso" role="status" style="margin-bottom:1rem"><app-icono nombre="triangle-alert" />
        <div>El tomo {{ l.tomo }} del {{ l.organo }} es del {{ l.anio }} y sigue abierto. Las actas de sesiones del {{ anio() }} no se asientan en él: la Auditoría Interna debe cerrarlo
          cuando se asiente la última acta del {{ l.anio }} y abrir el tomo del {{ anio() }}.</div></div>
    }
    <div class="la-cuerpo">
      <section class="tarjeta">
        <h2 style="font-size:1rem">Órganos</h2>
        @for (o of organos(); track o.id) {
          <div class="org"><div><b>{{ o.codigo }}</b> · {{ o.nombre }}<br /><small class="tenue">{{ o.abierto ? 'Tomo abierto' : 'Sin tomo abierto' }}{{ o.porAsentar ? ' · ' + o.porAsentar + ' acta(s) firmada(s) por asentar' : '' }}</small></div>
            @if (o.legaliza && !o.abierto) { <button class="btn chico" type="button" (click)="abrirApertura(o)"><app-icono nombre="book-open" [tam]="14" />Abrir tomo</button> }</div>
        } @empty { <p class="tenue">No hay órganos visibles.</p> }
        <h2 style="font-size:1rem;margin-top:1.2rem">Tomos</h2>
        <ul class="la-lista">
          @for (l of libros(); track l.id) {
            <li><button type="button" [attr.aria-current]="sel()?.libro.id === l.id" (click)="ver(l.id)">
              <b>Tomo {{ l.tomo }}</b> · {{ l.organo }}<br /><small>{{ l.anio }} · {{ l.estado === 'Abierto' ? 'abierto' : 'cerrado' }} · {{ l.asientos }} acta(s){{ !l.aperturaFirmada ? ' · apertura sin firmar' : l.estado === 'Cerrado' && !l.cierreFirmado ? ' · cierre sin firmar' : '' }}</small>
              @if (l.verificacionAlteradas || l.verificacionSinLeer) { <br /><span class="chip-est mal"><app-icono nombre="triangle-alert" [tam]="12" />Revisar integridad</span> }</button></li>
          } @empty { <li class="tenue">No hay tomos.</li> }
        </ul>
      </section>

      @if (sel(); as d) {
        <div>
          <section class="tarjeta">
            <div class="tarjeta-cab"><div><h2>Tomo {{ d.libro.tomo }} · {{ d.organo.nombre }}</h2>
              <p>Abierto el {{ d.libro.aperturaEn | fecha }}{{ d.libro.cierreEn ? ' · cerrado el ' + (d.libro.cierreEn | fecha) : '' }}{{ d.libro.observaciones ? ' · ' + d.libro.observaciones : '' }}</p></div>
              <div class="fila-btn">
                <button class="btn sec chico" type="button" (click)="verificar()" [disabled]="enviando()"><app-icono nombre="shield-check" [tam]="14" />Verificar integridad</button>
                <button class="btn sec chico" type="button" (click)="indice()"><app-icono nombre="file-down" [tam]="14" />Índice{{ d.libro.estado === 'Abierto' ? ' parcial' : '' }}</button>
                @if (d.legaliza && d.libro.estado === 'Abierto') { <button class="btn chico" type="button" (click)="abrirCierre()"><app-icono nombre="lock" [tam]="14" />Cerrar tomo</button> }
                @if (d.legaliza) { <button class="btn sec chico" type="button" (click)="abrirReposicion()" title="Si el tomo se perdió o se dañó"><app-icono nombre="file-text" [tam]="14" />Reposición</button> }
              </div></div>
            <div class="fila-btn">
              @if (d.libro.aperturaDocumentoId) { <a class="chip" [routerLink]="['/documentos', d.libro.aperturaDocumentoId]"><app-icono nombre="file-text" [tam]="12" />Razón de apertura</a> }
              @if (d.libro.cierreDocumentoId) { <a class="chip" [routerLink]="['/documentos', d.libro.cierreDocumentoId]"><app-icono nombre="file-text" [tam]="12" />Razón de cierre</a> }
              @if (d.libro.indiceDocumentoId) { <a class="chip" [routerLink]="['/documentos', d.libro.indiceDocumentoId]"><app-icono nombre="file-text" [tam]="12" />Índice electrónico</a> }
            </div>
            <div class="fila-btn" style="margin-top:.6rem">
              <span class="chip-est" [class.ok]="d.libro.aperturaFirmada" [class.mal]="!d.libro.aperturaFirmada">
                <app-icono [nombre]="d.libro.aperturaFirmada ? 'circle-check' : 'triangle-alert'" [tam]="12" />Razón de apertura {{ d.libro.aperturaFirmada ? 'firmada' : 'sin firmar' }}</span>
              @if (d.libro.estado === 'Cerrado') {
                <span class="chip-est" [class.ok]="d.libro.cierreFirmado" [class.mal]="!d.libro.cierreFirmado">
                  <app-icono [nombre]="d.libro.cierreFirmado ? 'circle-check' : 'triangle-alert'" [tam]="12" />Razón de cierre {{ d.libro.cierreFirmado ? 'firmada' : 'sin firmar' }}</span>
              }
            </div>
            @if (!d.libro.aperturaFirmada) {
              <div class="aviso-banda aviso" style="margin-top:.6rem" role="status"><app-icono nombre="triangle-alert" />
                <div>El tomo no recibe actas hasta que la Auditoría Interna firme digitalmente la razón de apertura.
                  @if (d.legaliza && d.libro.aperturaDocumentoId) { <a [routerLink]="['/documentos', d.libro.aperturaDocumentoId]">Abrir la razón para firmarla</a>. }
                  @if (d.porAsentar) { Hay {{ d.porAsentar }} acta(s) firmada(s) esperando. }</div></div>
            } @else if (d.libro.estado === 'Abierto' && d.porAsentar) {
              <div class="aviso-banda" style="margin-top:.6rem" role="status"><app-icono nombre="info" />
                <div>{{ d.porAsentar }} acta(s) firmada(s) esperan asiento.
                  <button class="btn chico" type="button" style="margin-left:.4rem" (click)="asentarPendientes()" [disabled]="enviando()"><app-icono nombre="check" [tam]="14" />Asentar ahora</button></div></div>
            }
            @if (d.libro.estado === 'Cerrado' && !d.libro.cierreFirmado && d.legaliza && d.libro.cierreDocumentoId) {
              <p class="tenue" style="font-size:.8rem;margin-top:.5rem">Falta firmar digitalmente la <a [routerLink]="['/documentos', d.libro.cierreDocumentoId]">razón de cierre</a> y el índice electrónico.</p>
            }
            @if (!verif()) {
              @if (d.libro.verificacionAlteradas || d.libro.verificacionSinLeer) {
                <div class="aviso-banda error" style="margin-top:.6rem" role="alert"><app-icono nombre="triangle-alert" />
                  <div>La última verificación ({{ d.libro.verificadoEn | fecha }}) encontró {{ d.libro.verificacionAlteradas }} acta(s) alterada(s) y {{ d.libro.verificacionSinLeer }} sin leer.
                    Restituya las actas desde el respaldo y vuelva a verificar; si el daño es definitivo, la Auditoría Interna consigna la razón de reposición.</div></div>
              } @else if (d.libro.verificadoEn) {
                <p class="tenue" style="font-size:.8rem;margin-top:.5rem"><app-icono nombre="shield-check" [tam]="12" /> Última verificación de integridad: {{ d.libro.verificadoEn | fecha }}{{ d.asientos.length ? ', sin novedades' : ' (aún sin actas)' }}. El sistema la repite cada día.</p>
              }
            }
            @if (d.libro.huellaIndice) { <p class="huella" style="margin-top:.5rem">Huella SHA-256 del índice: {{ d.libro.huellaIndice }}</p> }
            @if (verif(); as v) {
              <div class="aviso-banda" [class.ok]="!v.alteradas" [class.error]="v.alteradas > 0" style="margin-top:.8rem" role="status">
                <app-icono [nombre]="v.alteradas ? 'triangle-alert' : 'shield-check'" />
                <div>{{ v.alteradas ? v.alteradas + ' acta(s) no coinciden con la huella registrada.' : v.total ? 'Todas las actas verificadas coinciden con su huella.' : 'El tomo aún no tiene actas que verificar.' }}
                  {{ v.sinVerificar ? v.sinVerificar + ' no se pudieron leer.' : '' }}
                  {{ v.indiceIntegro === false ? 'El índice de cierre no conserva su huella.' : '' }}
                  {{ v.sinSello ? v.sinSello + ' acta(s) sin sello de preservación (no se volverán a sellar solas).' : '' }}</div></div>
            }
          </section>
          <section class="tarjeta" style="margin-top:1rem">
            <div class="tabla-envoltura"><table class="tabla">
              <thead><tr><th>Asiento</th><th>Acta</th><th>Sesión</th><th>Documento</th><th>Huella SHA-256</th><th>Integridad</th><th title="Vencimiento del último sello de tiempo; el sistema vuelve a sellar antes de que venza">Sello hasta</th>@if (d.legaliza) { <th><span class="sr-only">Acciones</span></th> }</tr></thead>
              <tbody>
                @for (a of d.asientos; track a.numero) {
                  <tr><td>{{ a.numero }}</td>
                    <td><a [routerLink]="['/acuerdos/sesiones', a.sesionId]" [style.text-decoration]="a.anulado ? 'line-through' : null">{{ a.titulo }}</a>
                      @if (a.anulado) { <span class="chip-est mal" style="margin-left:.3rem">Anulado</span> }
                      @if (notasDe(a.numero); as ns) { @if (ns.length) { <br /><small class="tenue">{{ ns.length }} razón(es) consignada(s)</small> } }</td>
                    <td>{{ a.fecha | fecha: false }}</td>
                    <td><a [routerLink]="['/documentos', a.documentoId]">{{ a.codigo }}</a> v{{ a.versionNumero }}</td>
                    <td class="huella">{{ a.huella }}</td>
                    <td>@if (integro(a.numero); as r) { <span class="chip-est" [class.ok]="r === 'ok'" [class.mal]="r === 'mal'">{{ r === 'ok' ? 'Íntegra' : r === 'mal' ? 'Alterada' : 'No leída' }}</span> } @else { <span class="tenue">—</span> }</td>
                    <td>@if (a.selloVence) { {{ a.selloVence | fecha: false }} } @else { <span class="tenue" title="El acta no está en el inventario de preservación">—</span> }</td>@if (d.legaliza) { <td>@if (!a.anulado) { <button class="btn sec chico" type="button" (click)="abrirNota(a)" title="Razón de corrección o de anulación"><app-icono nombre="pen-line" [tam]="14" />Razón</button> }</td> }
                  </tr>
                } @empty { <tr><td [attr.colspan]="d.legaliza ? 8 : 7" class="tenue">Sin actas asentadas.</td></tr> }
              </tbody>
            </table></div>
          </section>
          @if (d.notas.length) {
            <section class="tarjeta" style="margin-top:1rem">
              <h2 style="font-size:1rem">Razones de corrección, anulación y reposición</h2>
              <ul class="la-lista">
                @for (n of d.notas; track n.id) {
                  <li style="padding:.5rem 0;border-top:1px solid var(--borde, #e2e7f0)"><b>{{ n.asiento ? 'Asiento ' + n.asiento : 'Todo el tomo' }}</b> · {{ n.tipo === 'Anulacion' ? 'Anulación' : n.tipo === 'Reposicion' ? 'Reposición' : 'Corrección' }} · {{ n.creadoEn | fecha }}
                    @if (n.documentoId) { · <a [routerLink]="['/documentos', n.documentoId]">{{ n.codigo }}</a> }<br /><small>{{ n.texto }}</small></li>
                }
              </ul>
            </section>
          }
        </div>
      }
    </div>

    <dialog #dlg aria-labelledby="tit-la" style="width:min(34rem, 96vw)">
      <form (submit)="$event.preventDefault(); confirmar()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-la">{{ reponiendo() ? 'Reposición del tomo' : nota() ? 'Razón sobre un asiento' : cerrando() ? 'Cerrar el tomo' : 'Abrir tomo del libro de actas' }}</h2>
          <p>{{ reponiendo() ? 'Se verifica cada acta y se emiten la razón de reposición y un índice repuesto. Los asientos no cambian.' : nota() ? 'Se emite la razón como documento para que la firme digitalmente (NTN-006, 5.3.7).' : cerrando() ? 'Se verifica cada acta, se emite el índice electrónico sellado y la razón de cierre.' : 'Se emite la razón de apertura; al firmarla digitalmente, el tomo empieza a recibir las actas firmadas.' }}</p></div>
          <button class="cerrar" type="button" (click)="cerrar()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          @if (reponiendo()) {
            <p>Use la reposición si el tomo se perdió o se dañó: por ejemplo, si actas asentadas no se pueden leer o no conservan su huella y no fue posible restituirlas desde el respaldo.
              La razón consigna qué actas siguen íntegras y cuáles quedan sin reponer.</p>
            <label class="campo"><span>Motivo de la reposición</span>
              <textarea maxlength="2000" name="motivo" required [ngModel]="observaciones()" (ngModelChange)="observaciones.set($event)"></textarea></label>
          } @else if (nota(); as a) {
            <p>Asiento <b>{{ a.numero }}</b> · {{ a.titulo }}</p>
            <fieldset class="campo" style="border:0;padding:0;margin:0 0 .6rem"><legend>Tipo</legend>
              <label><input type="radio" name="tipo" value="Correccion" [checked]="tipoNota() === 'Correccion'" (change)="tipoNota.set('Correccion')" /> Corrección: el acta y su huella no cambian; la razón deja constancia del error.</label><br />
              <label><input type="radio" name="tipo" value="Anulacion" [checked]="tipoNota() === 'Anulacion'" (change)="tipoNota.set('Anulacion')" /> Anulación: el asiento queda marcado en el índice y el acta vuelve a quedar por asentar.</label>
            </fieldset>
            <label class="campo"><span>{{ tipoNota() === 'Anulacion' ? 'Motivo de la anulación' : 'Corrección' }}</span>
              <textarea maxlength="2000" name="texto" required [ngModel]="observaciones()" (ngModelChange)="observaciones.set($event)"></textarea></label>
          } @else {
          @if (!cerrando()) {
            <p><b>{{ organoSel()?.nombre }}</b></p>
            <div class="fila-btn" style="gap:1rem">
              <label class="campo"><span>Año del tomo</span>
                <select name="anio" [ngModel]="anioTomo()" (ngModelChange)="anioTomo.set(+$event)">
                  <option [value]="anio()">{{ anio() }}</option><option [value]="anio() - 1">{{ anio() - 1 }} (actas atrasadas)</option></select></label>
              @if (!organoSel()?.tieneTomos) {
                <label class="campo"><span>Número del tomo</span>
                  <input type="number" min="1" max="9999" name="tomo" [ngModel]="tomoInicial()" (ngModelChange)="tomoInicial.set(+$event || 1)" /></label>
              }
            </div>
            @if (!organoSel()?.tieneTomos) { <p class="tenue" style="font-size:.8rem">Es el primer tomo electrónico: si el órgano llevaba libros en papel, indique el número que continúa la serie (por ejemplo, 38 si el último tomo en papel fue el 37).</p> }
          } @else if (sel(); as d) {
            @if (d.pendientesAnio) {
              <div class="aviso-banda aviso" role="status"><app-icono nombre="triangle-alert" />
                <div>Quedan {{ d.pendientesAnio }} acta(s) de sesiones del {{ d.libro.anio }} sin asentar (en redacción, aprobación o firma). Si cierra ahora, se asentarán en el tomo siguiente.
                  <label style="display:block;margin-top:.4rem"><input type="checkbox" name="conf" [checked]="confirmarCierre()" (change)="confirmarCierre.set(!confirmarCierre())" /> Cerrar de todos modos</label></div></div>
            }
          }
          <label class="campo"><span>Observaciones (opcional)</span><textarea maxlength="1000" name="obs" [ngModel]="observaciones()" (ngModelChange)="observaciones.set($event)"></textarea></label>
          }
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="cerrar()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="enviando() || (cerrando() && !nota() && !reponiendo() && !!sel()?.pendientesAnio && !confirmarCierre())">{{ reponiendo() || nota() ? 'Emitir razón' : cerrando() ? 'Cerrar tomo' : 'Abrir tomo' }}</button></div>
      </form>
    </dialog>
  `,
})
export class LibrosActas {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');

  protected readonly organos = signal<OrganoLibro[]>([]);
  protected readonly libros = signal<Libro[]>([]);
  protected readonly sel = signal<Detalle | null>(null);
  protected readonly verif = signal<Verificacion | null>(null);
  protected readonly enviando = signal(false);
  protected readonly cerrando = signal(false);
  protected readonly organoSel = signal<OrganoLibro | null>(null);
  protected readonly observaciones = signal('');
  protected readonly anio = signal(new Date().getFullYear());
  protected readonly anioTomo = signal(new Date().getFullYear());
  protected readonly tomoInicial = signal(1);
  protected readonly confirmarCierre = signal(false);
  protected readonly nota = signal<Asiento | null>(null);
  protected readonly tipoNota = signal<'Correccion' | 'Anulacion'>('Correccion');
  protected readonly reponiendo = signal(false);
  protected readonly anteriores = computed(() => this.libros().filter((l) => l.deAnioAnterior));
  private readonly integridad = computed(() => new Map((this.verif()?.asientos ?? []).map((a) => [a.numero, a.integro])));

  constructor() { void this.cargar(); }

  private async cargar(): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.get<{ organos: OrganoLibro[]; libros: Libro[]; anio: number }>('/api/acuerdos/libros'));
      this.organos.set(r.organos); this.libros.set(r.libros); this.anio.set(r.anio);
      const actual = this.sel()?.libro.id ?? r.libros.find((l) => l.estado === 'Abierto')?.id ?? r.libros[0]?.id;
      if (actual) await this.ver(actual);
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async ver(id: string): Promise<void> {
    this.verif.set(null);
    try { this.sel.set(await firstValueFrom(this.http.get<Detalle>(`/api/acuerdos/libros/${id}`))); } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected integro(n: number): 'ok' | 'mal' | 'nd' | null {
    if (!this.verif()) return null;
    const v = this.integridad().get(n);
    return v === true ? 'ok' : v === false ? 'mal' : 'nd';
  }

  protected async verificar(): Promise<void> {
    const d = this.sel();
    if (!d) return;
    this.enviando.set(true);
    try {
      const v = await firstValueFrom(this.http.get<Verificacion>(`/api/acuerdos/libros/${d.libro.id}/verificar`));
      this.verif.set(v);
      const libro = { ...d.libro, verificadoEn: v.verificadoEn, verificacionAlteradas: v.alteradas, verificacionSinLeer: v.sinVerificar };
      this.sel.set({ ...d, libro });
      this.libros.update((ls) => ls.map((l) => (l.id === libro.id ? { ...l, verificadoEn: libro.verificadoEn, verificacionAlteradas: libro.verificacionAlteradas, verificacionSinLeer: libro.verificacionSinLeer } : l)));
    }
    catch (e) { this.avisos.error(mensajeError(e)); } finally { this.enviando.set(false); }
  }

  protected async indice(): Promise<void> {
    const d = this.sel();
    if (!d) return;
    try {
      const b = await firstValueFrom(this.http.get(`/api/acuerdos/libros/${d.libro.id}/indice.pdf`, { responseType: 'blob' }));
      const url = URL.createObjectURL(b);
      window.open(url, '_blank', 'noopener');
      setTimeout(() => URL.revokeObjectURL(url), 60000);
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected abrirApertura(o: OrganoLibro): void {
    this.organoSel.set(o); this.cerrando.set(false); this.nota.set(null); this.reponiendo.set(false); this.observaciones.set(''); this.anioTomo.set(this.anio()); this.tomoInicial.set(1);
    this.dlg()?.nativeElement.showModal();
  }
  protected abrirCierre(): void { this.cerrando.set(true); this.nota.set(null); this.reponiendo.set(false); this.confirmarCierre.set(false); this.observaciones.set(''); this.dlg()?.nativeElement.showModal(); }
  protected abrirReposicion(): void { this.reponiendo.set(true); this.nota.set(null); this.cerrando.set(false); this.observaciones.set(''); this.dlg()?.nativeElement.showModal(); }
  protected abrirNota(a: Asiento): void { this.reponiendo.set(false); this.nota.set(a); this.tipoNota.set('Correccion'); this.observaciones.set(''); this.dlg()?.nativeElement.showModal(); }

  protected notasDe(n: number): Nota[] { return this.sel()?.notas.filter((x) => x.asiento === n) ?? []; }

  protected async asentarPendientes(): Promise<void> {
    const d = this.sel();
    if (!d) return;
    this.enviando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ asentadas: number; quedan: number }>(`/api/acuerdos/libros/${d.libro.id}/asentar`, {}));
      if (r.asentadas) this.avisos.ok(`Se asentaron ${r.asentadas} acta(s).${r.quedan ? ` ${r.quedan} siguen esperando (son de otro año).` : ''}`);
      else this.avisos.info(`No se asentó ninguna acta${r.quedan ? ': las que esperan son de un año posterior al del tomo' : ''}.`);
      await this.cargar();
    } catch (e) { this.avisos.error(mensajeError(e)); } finally { this.enviando.set(false); }
  }
  protected cerrar(): void { this.dlg()?.nativeElement.close(); }

  protected async confirmar(): Promise<void> {
    this.enviando.set(true);
    try {
      const obs = { observaciones: this.observaciones().trim() || null };
      if (this.reponiendo()) {
        const texto = this.observaciones().trim();
        if (texto.length < 10) { this.avisos.error('Explique el motivo de la reposición (al menos 10 caracteres).'); return; }
        const r = await firstValueFrom(this.http.post<{ codigo: string; sinReponer: number }>(`/api/acuerdos/libros/${this.sel()!.libro.id}/reposicion`, { texto }));
        this.avisos.ok(`Se emitió la razón de reposición ${r.codigo} y el índice repuesto.${r.sinReponer ? ` ${r.sinReponer} acta(s) quedan sin reponer.` : ''} Fírmelos digitalmente.`);
        this.cerrar();
        await this.cargar();
        return;
      }
      const a = this.nota();
      if (a) {
        const texto = this.observaciones().trim();
        if (texto.length < 10) { this.avisos.error('Explique el motivo o la corrección (al menos 10 caracteres).'); return; }
        const r = await firstValueFrom(this.http.post<{ codigo: string }>(`/api/acuerdos/libros/${this.sel()!.libro.id}/asientos/${a.numero}/notas`, { tipo: this.tipoNota(), texto }));
        this.avisos.ok(`Se emitió la razón ${r.codigo}. Fírmela digitalmente desde el documento.`);
        this.cerrar();
        await this.cargar();
        return;
      }
      if (this.cerrando()) {
        await firstValueFrom(this.http.post(`/api/acuerdos/libros/${this.sel()!.libro.id}/cerrar`, { ...obs, confirmar: this.confirmarCierre() }));
        this.avisos.ok('Tomo cerrado: se emitieron el índice electrónico y la razón de cierre. Fírmelos digitalmente.');
      } else {
        const cuerpo = { ...obs, anio: this.anioTomo(), tomoInicial: this.organoSel()?.tieneTomos ? null : this.tomoInicial() };
        const r = await firstValueFrom(this.http.post<{ id: string; tomo: number }>(`/api/acuerdos/organos/${this.organoSel()!.id}/libros`, cuerpo));
        this.avisos.ok(`Tomo ${r.tomo} abierto. Firme digitalmente la razón de apertura: desde ese momento el tomo recibe las actas firmadas.`);
        this.sel.set(null);
        await this.cargar();
        await this.ver(r.id);
        this.cerrar();
        return;
      }
      this.cerrar();
      await this.cargar();
    } catch (e) { this.avisos.error(mensajeError(e)); } finally { this.enviando.set(false); }
  }
}
