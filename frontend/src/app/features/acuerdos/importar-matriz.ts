import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { Icono } from '@shared/icono';
import { EstadoAcuerdo, NOMBRE_ESTADO, NOMBRE_TIPO, Organo, TipoAcuerdo, descargar } from './modelo';

interface FilaMatriz {
  fila: number; sesion: string | null; fecha: string | null; articulo: string | null; titulo: string | null; texto: string | null; tipo: TipoAcuerdo;
  responsable: string | null; responsableId: string | null; unidad: string | null; vence: string | null; estado: EstadoAcuerdo; avance: number; tema: string | null;
  temaId: string | null; nivelAcceso: string; cumplidoEn: string | null;
}
interface FilaAnalizada { datos: FilaMatriz; numero: string | null; responsableNombre: string | null; errores: string[]; avisos: string[] }
interface Analisis { columnas: string[]; ignoradas: string[]; filas: FilaAnalizada[] }
interface Resultado { creados: number; sesiones: number; omitidas: { fila: number; error: string }[] }

/**
 * Migración de la matriz de seguimiento en Excel: se lee el archivo, se muestra fila por fila qué se crea y qué no sirve, y
 * solo entonces se importa. Los acuerdos entran en firme con su estado; no se envían avisos ni oficios.
 */
@Component({
  selector: 'app-importar-matriz',
  imports: [FormsModule, RouterLink, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .im-form { max-width: 48rem; display: grid; gap: 1rem; }
    .im-form > * { margin: 0; }
    .im-resumen { display: flex; flex-wrap: wrap; gap: .5rem; margin: 0 0 .8rem; }
    .im-fila.mal td { background: color-mix(in srgb, #fee2e2 55%, transparent); }
    .im-notas { margin: .2rem 0 0; padding-left: 1rem; font-size: .8rem; }
    .im-notas li.err { color: #b91c1c; } .im-notas li.av { color: #92400e; }
    :host-context(.oscuro) .im-notas li.err { color: #fca5a5; } :host-context(.oscuro) .im-notas li.av { color: #fcd34d; }
    .im-tit { max-width: 26rem; overflow-wrap: anywhere; }
    .num { font-family: var(--mono, monospace); white-space: nowrap; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja"><a routerLink="/acuerdos">Control de acuerdos</a></div><h1>Importar la matriz de acuerdos</h1>
        <p>Traiga la matriz de seguimiento que lleva en Excel. Primero verá fila por fila qué se va a crear; nada se guarda hasta que confirme.
          Los acuerdos entran en firme con su estado y avance, sin avisos ni oficios: son historia que se migra.</p></div>
      <div class="fila-btn"><button class="btn sec" type="button" (click)="plantilla()"><app-icono nombre="download" [tam]="16" />Descargar plantilla</button></div>
    </div>

    @if (!analisis()) {
      <section class="tarjeta im-form">
        <label class="campo"><span>Órgano</span><select name="org" [ngModel]="organo()" (ngModelChange)="organo.set($event)">
          <option value="" disabled>Elija…</option>
          @for (o of organos(); track o.id) { <option [value]="o.id">{{ o.codigo }} · {{ o.nombre }}</option> }</select>
          @if (err()['organoId']; as e) { <small class="error-campo">{{ e }}</small> }
          <small class="ayuda">El número de cada acuerdo se arma con el código del órgano, el artículo, la sesión y el año de la sesión.</small></label>
        <label class="campo"><span>Matriz (.xlsx o .csv)</span>
          <input type="file" accept=".xlsx,.csv" (change)="archivo.set($any($event.target).files?.[0] ?? null)" />
          @if (err()['archivo']; as e) { <small class="error-campo">{{ e }}</small> }
          <small class="ayuda">Se reconocen columnas como Sesión, Fecha, Artículo, Título o Asunto, Texto, Tipo, Responsable, Vencimiento, Estado, Avance, Tema y Nivel de acceso.
            Lo demás se ignora. Máximo 2000 filas.</small></label>
        <div class="fila-btn"><button class="btn" type="button" (click)="analizar()" [disabled]="trabajando()">
          <app-icono nombre="table" [tam]="16" />{{ trabajando() ? 'Leyendo…' : 'Revisar la matriz' }}</button></div>
      </section>
    } @else if (resultado(); as r) {
      <section class="tarjeta" role="status">
        <div class="tarjeta-cab"><h2>Importación terminada</h2></div>
        <p>Se crearon <b>{{ r.creados }}</b> acuerdo(s) y <b>{{ r.sesiones }}</b> sesión(es) nueva(s).</p>
        @if (r.omitidas.length) {
          <p>Se omitieron {{ r.omitidas.length }} fila(s):</p>
          <ul>@for (o of r.omitidas; track o.fila) { <li>Fila {{ o.fila }}: {{ o.error }}</li> }</ul>
        }
        <div class="fila-btn">
          <a class="btn" routerLink="/acuerdos" [queryParams]="{ vista: 'lista' }">Ver los acuerdos</a>
          <button class="btn sec" type="button" (click)="reiniciar()">Importar otra matriz</button></div>
      </section>
    } @else if (analisis(); as a) {
      <section class="tarjeta">
        <div class="tarjeta-cab"><div><h2>Revisión de la matriz</h2>
          <p>Columnas reconocidas: {{ a.columnas.join(', ') }}.@if (a.ignoradas.length) { Se ignoran: {{ a.ignoradas.join(', ') }}. }</p></div></div>
        <div class="im-resumen">
          <span class="pastilla">{{ a.filas.length }} fila(s)</span>
          <span class="pastilla">{{ validas().length }} se importan</span>
          @if (conError().length) { <span class="pastilla">{{ conError().length }} con error (no se importan)</span> }
          @if (conAviso()) { <span class="pastilla">{{ conAviso() }} con observaciones</span> }
        </div>
        <label class="casilla"><input type="checkbox" name="soloErr" [ngModel]="soloProblemas()" (ngModelChange)="soloProblemas.set($event)" />Ver solo filas con errores u observaciones</label>
        <div class="tabla-envoltura"><table class="tabla">
          <thead><tr><th>Fila</th><th>Número</th><th>Acuerdo</th><th>Responsable</th><th>Estado</th><th>Vence</th></tr></thead>
          <tbody>
            @for (f of visibles(); track f.datos.fila) {
              <tr class="im-fila" [class.mal]="f.errores.length">
                <td>{{ f.datos.fila }}</td>
                <td class="num">{{ f.numero ?? '—' }}</td>
                <td class="im-tit"><b>{{ f.datos.titulo ?? '(sin título)' }}</b><br /><small class="tenue">{{ tipo(f.datos.tipo) }}{{ f.datos.tema ? ' · ' + f.datos.tema : '' }}</small>
                  @if (f.errores.length || f.avisos.length) {
                    <ul class="im-notas">
                      @for (e of f.errores; track e) { <li class="err">{{ e }}</li> }
                      @for (v of f.avisos; track v) { <li class="av">{{ v }}</li> }
                    </ul>
                  }</td>
                <td>{{ f.responsableNombre ?? (f.datos.responsable ? f.datos.responsable + ' (sin coincidencia)' : '—') }}</td>
                <td>{{ estado(f.datos.estado) }}@if (f.datos.avance) { · {{ f.datos.avance }} % }</td>
                <td>{{ f.datos.vence ? fecha(f.datos.vence) : '—' }}</td>
              </tr>
            } @empty { <tr><td colspan="6" class="tenue">No hay filas con problemas.</td></tr> }
          </tbody>
        </table></div>
        <div class="fila-btn" style="margin-top:1rem">
          <button class="btn" type="button" (click)="importar()" [disabled]="trabajando() || !validas().length">
            <app-icono nombre="upload" [tam]="16" />{{ trabajando() ? 'Importando…' : 'Importar ' + validas().length + ' acuerdo(s)' }}</button>
          <button class="btn sec" type="button" (click)="reiniciar()">Elegir otro archivo</button>
        </div>
      </section>
    }
  `,
})
export class ImportarMatriz {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly router = inject(Router);

  protected readonly organos = signal<Organo[]>([]);
  protected readonly organo = signal('');
  protected readonly archivo = signal<File | null>(null);
  protected readonly err = signal<Record<string, string>>({});
  protected readonly trabajando = signal(false);
  protected readonly analisis = signal<Analisis | null>(null);
  protected readonly resultado = signal<Resultado | null>(null);
  protected readonly soloProblemas = signal(false);

  protected readonly validas = computed(() => this.analisis()?.filas.filter((f) => !f.errores.length) ?? []);
  protected readonly conError = computed(() => this.analisis()?.filas.filter((f) => f.errores.length) ?? []);
  protected readonly conAviso = computed(() => this.analisis()?.filas.filter((f) => !f.errores.length && f.avisos.length).length ?? 0);
  protected readonly visibles = computed(() => {
    const l = this.analisis()?.filas ?? [];
    return this.soloProblemas() ? l.filter((f) => f.errores.length || f.avisos.length) : l;
  });

  constructor() { void this.cargar(); }

  protected tipo = (t: TipoAcuerdo) => NOMBRE_TIPO[t] ?? t;
  protected estado = (e: EstadoAcuerdo) => NOMBRE_ESTADO[e] ?? e;
  protected fecha = (f: string) => f.split('-').reverse().join('/');

  private async cargar(): Promise<void> {
    try {
      const l = await firstValueFrom(this.http.get<Organo[]>('/api/acuerdos/organos'));
      this.organos.set(l.filter((o) => o.activo && o.soySecretaria));
      if (this.organos().length === 1) this.organo.set(this.organos()[0]!.id);
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async plantilla(): Promise<void> {
    try { descargar(await firstValueFrom(this.http.get('/api/acuerdos/matriz/plantilla', { responseType: 'blob' })), 'plantilla-matriz-acuerdos.xlsx'); }
    catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async analizar(): Promise<void> {
    const err: Record<string, string> = {};
    if (!this.organo()) err['organoId'] = 'Elija el órgano.';
    if (!this.archivo()) err['archivo'] = 'Elija el archivo de la matriz.';
    this.err.set(err);
    if (Object.keys(err).length) return;
    const datos = new FormData();
    datos.append('organoId', this.organo());
    datos.append('archivo', this.archivo()!);
    this.trabajando.set(true);
    try {
      this.analisis.set(await firstValueFrom(this.http.post<Analisis>('/api/acuerdos/matriz/analizar', datos)));
      this.soloProblemas.set(false);
    } catch (e) {
      const c = erroresCampo(e);
      if (Object.keys(c).length) this.err.set(c); else this.avisos.error(mensajeError(e));
    } finally { this.trabajando.set(false); }
  }

  protected async importar(): Promise<void> {
    this.trabajando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<Resultado>('/api/acuerdos/matriz/importar', { organoId: this.organo(), filas: this.validas().map((f) => f.datos) }));
      this.resultado.set(r);
      this.avisos.ok(`Se importaron ${r.creados} acuerdo(s).`);
    } catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.trabajando.set(false); }
  }

  protected reiniciar(): void {
    this.analisis.set(null); this.resultado.set(null); this.archivo.set(null); this.err.set({});
  }
}
