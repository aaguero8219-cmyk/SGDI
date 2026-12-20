import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';

interface OrganoLibro { id: string; codigo: string; nombre: string; legaliza: boolean; abierto: boolean; porAsentar: number }
interface Libro {
  id: string; organoId: string; organo: string; tomo: number; anio: number; estado: 'Abierto' | 'Cerrado'; aperturaEn: string; aperturaDocumentoId: string | null;
  cierreEn: string | null; cierreDocumentoId: string | null; indiceDocumentoId: string | null; huellaIndice: string | null; observaciones: string | null; asientos: number;
}
interface Asiento { numero: number; sesionId: string; sesion: string; tipo: string; fecha: string; documentoId: string; codigo: string; titulo: string; versionNumero: number; huella: string; asentado: string }
interface Detalle { libro: Libro; organo: { id: string; codigo: string; nombre: string }; asientos: Asiento[]; legaliza: boolean }
interface Verificacion { total: number; alteradas: number; sinVerificar: number; asientos: { numero: number; titulo: string; integro: boolean | null }[] }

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
        <p>Cada tomo lo abre y lo cierra la Auditoría Interna. Las actas firmadas se asientan con su huella digital, que sustituye la foliación; al cierre se emite el índice electrónico.</p></div>
    </div>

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
              <b>Tomo {{ l.tomo }}</b> · {{ l.organo }}<br /><small>{{ l.anio }} · {{ l.estado === 'Abierto' ? 'abierto' : 'cerrado' }} · {{ l.asientos }} acta(s)</small></button></li>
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
              </div></div>
            <div class="fila-btn">
              @if (d.libro.aperturaDocumentoId) { <a class="chip" [routerLink]="['/documentos', d.libro.aperturaDocumentoId]"><app-icono nombre="file-text" [tam]="12" />Razón de apertura</a> }
              @if (d.libro.cierreDocumentoId) { <a class="chip" [routerLink]="['/documentos', d.libro.cierreDocumentoId]"><app-icono nombre="file-text" [tam]="12" />Razón de cierre</a> }
              @if (d.libro.indiceDocumentoId) { <a class="chip" [routerLink]="['/documentos', d.libro.indiceDocumentoId]"><app-icono nombre="file-text" [tam]="12" />Índice electrónico</a> }
            </div>
            @if (d.libro.huellaIndice) { <p class="huella" style="margin-top:.5rem">Huella SHA-256 del índice: {{ d.libro.huellaIndice }}</p> }
            @if (d.legaliza) { <p class="tenue" style="font-size:.8rem;margin-top:.5rem">Las razones de apertura y cierre deben firmarse digitalmente por la Auditoría Interna desde el documento.</p> }
            @if (verif(); as v) {
              <div class="aviso-banda" [class.ok]="!v.alteradas" [class.error]="v.alteradas > 0" style="margin-top:.8rem" role="status">
                <app-icono [nombre]="v.alteradas ? 'triangle-alert' : 'shield-check'" />
                <div>{{ v.alteradas ? v.alteradas + ' acta(s) no coinciden con la huella registrada.' : 'Todas las actas verificadas coinciden con su huella.' }}
                  {{ v.sinVerificar ? v.sinVerificar + ' no se pudieron leer.' : '' }}</div></div>
            }
          </section>
          <section class="tarjeta" style="margin-top:1rem">
            <div class="tabla-envoltura"><table class="tabla">
              <thead><tr><th>Asiento</th><th>Acta</th><th>Sesión</th><th>Documento</th><th>Huella SHA-256</th><th>Integridad</th></tr></thead>
              <tbody>
                @for (a of d.asientos; track a.numero) {
                  <tr><td>{{ a.numero }}</td>
                    <td><a [routerLink]="['/acuerdos/sesiones', a.sesionId]">{{ a.titulo }}</a></td>
                    <td>{{ a.fecha | fecha: false }}</td>
                    <td><a [routerLink]="['/documentos', a.documentoId]">{{ a.codigo }}</a> v{{ a.versionNumero }}</td>
                    <td class="huella">{{ a.huella }}</td>
                    <td>@if (integro(a.numero); as r) { <span class="chip-est" [class.ok]="r === 'ok'" [class.mal]="r === 'mal'">{{ r === 'ok' ? 'Íntegra' : r === 'mal' ? 'Alterada' : 'No leída' }}</span> } @else { <span class="tenue">—</span> }</td></tr>
                } @empty { <tr><td colspan="6" class="tenue">Sin actas asentadas.</td></tr> }
              </tbody>
            </table></div>
          </section>
        </div>
      }
    </div>

    <dialog #dlg aria-labelledby="tit-la" style="width:min(34rem, 96vw)">
      <form (submit)="$event.preventDefault(); confirmar()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-la">{{ cerrando() ? 'Cerrar el tomo' : 'Abrir tomo del libro de actas' }}</h2>
          <p>{{ cerrando() ? 'Se verifica cada acta, se emite el índice electrónico sellado y la razón de cierre.' : 'Se emite la razón de apertura del nuevo tomo; las actas firmadas pendientes se asientan en él.' }}</p></div>
          <button class="cerrar" type="button" (click)="cerrar()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          @if (!cerrando()) { <p><b>{{ organoSel()?.nombre }}</b></p> }
          <label class="campo"><span>Observaciones (opcional)</span><textarea maxlength="1000" name="obs" [ngModel]="observaciones()" (ngModelChange)="observaciones.set($event)"></textarea></label>
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="cerrar()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="enviando()">{{ cerrando() ? 'Cerrar tomo' : 'Abrir tomo' }}</button></div>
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
  private readonly integridad = computed(() => new Map((this.verif()?.asientos ?? []).map((a) => [a.numero, a.integro])));

  constructor() { void this.cargar(); }

  private async cargar(): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.get<{ organos: OrganoLibro[]; libros: Libro[] }>('/api/acuerdos/libros'));
      this.organos.set(r.organos); this.libros.set(r.libros);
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
    try { this.verif.set(await firstValueFrom(this.http.get<Verificacion>(`/api/acuerdos/libros/${d.libro.id}/verificar`))); }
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

  protected abrirApertura(o: OrganoLibro): void { this.organoSel.set(o); this.cerrando.set(false); this.observaciones.set(''); this.dlg()?.nativeElement.showModal(); }
  protected abrirCierre(): void { this.cerrando.set(true); this.observaciones.set(''); this.dlg()?.nativeElement.showModal(); }
  protected cerrar(): void { this.dlg()?.nativeElement.close(); }

  protected async confirmar(): Promise<void> {
    this.enviando.set(true);
    try {
      const obs = { observaciones: this.observaciones().trim() || null };
      if (this.cerrando()) {
        await firstValueFrom(this.http.post(`/api/acuerdos/libros/${this.sel()!.libro.id}/cerrar`, obs));
        this.avisos.ok('Tomo cerrado: se emitieron el índice electrónico y la razón de cierre. Fírmelos digitalmente.');
      } else {
        const r = await firstValueFrom(this.http.post<{ id: string; tomo: number; asentadas: number }>(`/api/acuerdos/organos/${this.organoSel()!.id}/libros`, obs));
        this.avisos.ok(`Tomo ${r.tomo} abierto${r.asentadas ? `; se asentaron ${r.asentadas} acta(s) firmada(s)` : ''}. Firme digitalmente la razón de apertura.`);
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
