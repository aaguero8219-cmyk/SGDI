import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { Icono } from '@shared/icono';
import { Selector } from '@shared/selector';
import { NIVELES, NOMBRE_TIPO, Organo, Sesion, TIPOS, TipoAcuerdo, fuenteDocumentos, fuentePersonas } from './modelo';

interface Borrador {
  id: string; orden: number; articulo: string | null; titulo: string; texto: string; tipo: TipoAcuerdo; unidad: string | null; responsableId: string | null;
  responsable: string | null; plazoDias: number | null; firme: boolean; votacion: string | null; confianza: number; cita: string | null; incluir: boolean;
  acuerdoId: string | null; numero: string | null;
}
interface Importacion {
  id: string; organoId: string; sesionId: string | null; nombreArchivo: string | null; estado: 'Procesando' | 'EnRevision' | 'Aceptada' | 'Descartada' | 'Error';
  error: string | null; modeloIa: string | null; sesionDetectada: string | null; borradores: Borrador[];
}

/**
 * Importación de un acta: la IA propone los acuerdos como borradores y la Secretaría los revisa, corrige y acepta.
 * Nada se registra ni se comunica sin esa revisión.
 */
@Component({
  selector: 'app-importar-acta',
  imports: [FormsModule, RouterLink, Icono, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .ia-form { max-width: 48rem; display: grid; gap: 1rem; }
    .ia-form > * { margin: 0; }
    .ia-borr { border: 1px solid var(--borde, #e2e7f0); border-radius: 10px; padding: .8rem .9rem; margin-bottom: .8rem; }
    .ia-borr.fuera { opacity: .6; }
    .ia-cab { display: flex; gap: .6rem; align-items: center; justify-content: space-between; flex-wrap: wrap; margin-bottom: .5rem; }
    .conf { font-size: .76rem; font-weight: 600; padding: .1rem .5rem; border-radius: 99px; background: var(--sup-2, #eef2f8); }
    .conf.baja { background: #fef3c7; color: #92400e; }
    .cita { font-size: .82rem; color: var(--texto-tenue, #64748b); border-left: 3px solid var(--borde, #e2e7f0); padding-left: .6rem; margin: .4rem 0 0; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja"><a routerLink="/acuerdos">Control de acuerdos</a></div><h1>Importar acuerdos de un acta</h1>
        <p>La IA lee el acta y propone cada acuerdo como borrador. Usted revisa, corrige y acepta: nada se registra ni se comunica sin su revisión.</p></div>
    </div>

    @if (!imp()) {
      <section class="tarjeta ia-form">
        <div class="rejilla r-2">
          <label class="campo"><span>Órgano</span><select name="org" [ngModel]="organo()" (ngModelChange)="elegirOrgano($event)">
            <option value="" disabled>Elija…</option>@for (o of organos(); track o.id) { <option [value]="o.id">{{ o.codigo }} · {{ o.nombre }}</option> }</select></label>
          <label class="campo"><span>Sesión (opcional)</span><select name="ses" [ngModel]="sesion()" (ngModelChange)="sesion.set($event)">
            <option value="">La detecta la IA</option>@for (s of sesiones(); track s.id) { <option [value]="s.id">{{ s.numero }}</option> }</select></label>
        </div>
        <fieldset class="campo opciones-si-no"><legend>Origen del acta</legend>
          <label><input type="radio" name="org2" [checked]="desdeDoc()" (change)="desdeDoc.set(true)" />Un documento ya registrado</label>
          <label><input type="radio" name="org2" [checked]="!desdeDoc()" (change)="desdeDoc.set(false)" />Subir un archivo (PDF o Word)</label></fieldset>
        @if (desdeDoc()) {
          <div class="campo"><span>Documento del acta</span><app-selector name="doc" [fuente]="documentos" placeholder="Busque el acta por código o título" [ngModel]="documento()" (ngModelChange)="documento.set($event)" /></div>
        } @else {
          <label class="campo"><span>Archivo</span><input type="file" accept=".pdf,.docx,.doc,.txt" (change)="archivo.set($any($event.target).files?.[0] ?? null)" /></label>
          <label class="campo"><span>Nivel de acceso del acta</span><select name="niv" [ngModel]="nivelArchivo()" (ngModelChange)="nivelArchivo.set($event)">
            @for (n of niveles; track n.v) { <option [value]="n.v">{{ n.t }}</option> }</select>
            <small class="ayuda">Por política, la IA no recibe documentos confidenciales ni restringidos.</small></label>
        }
        <div class="fila-btn"><button class="btn" type="button" (click)="importar()" [disabled]="procesando() || !organo()">
          <app-icono nombre="sparkles" [tam]="16" />{{ procesando() ? 'Leyendo el acta…' : 'Extraer acuerdos' }}</button></div>
      </section>
    } @else {
      @let i = imp()!;
      @if (i.error) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ i.error }}</div></div> }
      @if (i.estado === 'EnRevision') {
        <section class="tarjeta" style="margin-bottom:1rem">
          <div class="rejilla r-3">
            <label class="campo"><span>Sesión</span><select name="ses2" [ngModel]="sesion()" (ngModelChange)="sesion.set($event)">
              <option value="" disabled>Elija…</option>@for (s of sesiones(); track s.id) { <option [value]="s.id">{{ s.numero }}</option> }</select>
              @if (detectada()) { <small class="ayuda">En el acta: {{ detectada() }}</small> }</label>
            <label class="campo"><span>Nivel de acceso de los acuerdos</span><select name="niv2" [ngModel]="nivel()" (ngModelChange)="nivel.set($event)">
              @for (n of niveles; track n.v) { <option [value]="n.v">{{ n.t }}</option> }</select></label>
            <div class="fila-btn" style="align-self:end">
              <button class="btn sec" type="button" (click)="descartar()">Descartar</button>
              <button class="btn" type="button" (click)="aceptar()" [disabled]="procesando() || !sesion() || !marcados()"><app-icono nombre="check" [tam]="16" />Registrar {{ marcados() }}</button></div>
          </div>
          <p class="tenue" style="margin:.4rem 0 0">Modelo: {{ i.modeloIa }} · {{ i.nombreArchivo }}. Revise especialmente los de confianza baja.</p>
        </section>
      }
      @for (b of i.borradores; track b.id) {
        <article class="ia-borr" [class.fuera]="!b.incluir && !b.acuerdoId">
          <div class="ia-cab">
            <label class="casilla"><input type="checkbox" [disabled]="!!b.acuerdoId || i.estado !== 'EnRevision'" [checked]="b.incluir" (change)="b.incluir = !b.incluir; guardarBorrador(b)" />
              <b>Artículo {{ b.articulo ?? '¿?' }}</b></label>
            <span class="fila-btn">
              <span class="conf" [class.baja]="b.confianza < .7">Confianza {{ (b.confianza * 100).toFixed(0) }} %</span>
              @if (b.acuerdoId) { <a class="pastilla" [routerLink]="['/acuerdos', b.acuerdoId]">Registrado: {{ b.numero }}</a> }
            </span>
          </div>
          @if (!b.acuerdoId && i.estado === 'EnRevision') {
            <div class="rejilla r-3">
              <label class="campo"><span>Artículo</span><input maxlength="20" [ngModel]="b.articulo" (ngModelChange)="b.articulo = $event" (blur)="guardarBorrador(b)" /></label>
              <label class="campo"><span>Tipo</span><select [ngModel]="b.tipo" (ngModelChange)="b.tipo = $event; guardarBorrador(b)">
                @for (t of tipos; track t) { <option [value]="t">{{ nombreTipo(t) }}</option> }</select></label>
              <label class="campo"><span>Plazo (días hábiles)</span><input type="number" min="1" max="365" [ngModel]="b.plazoDias" (ngModelChange)="b.plazoDias = $event" (blur)="guardarBorrador(b)" /></label>
            </div>
            <label class="campo"><span>Título</span><input maxlength="200" [ngModel]="b.titulo" (ngModelChange)="b.titulo = $event" (blur)="guardarBorrador(b)" /></label>
            <label class="campo"><span>Texto</span><textarea rows="3" maxlength="20000" [ngModel]="b.texto" (ngModelChange)="b.texto = $event" (blur)="guardarBorrador(b)"></textarea></label>
            <div class="rejilla r-2">
              <div class="campo"><span>Responsable{{ b.unidad ? ' (unidad sugerida: ' + b.unidad + ')' : '' }}</span>
                <app-selector [fuente]="personas" [placeholder]="b.responsable ?? 'Busque a la persona'" [ngModel]="b.responsableId" (ngModelChange)="b.responsableId = $event; guardarBorrador(b)" /></div>
              <label class="casilla" style="align-self:end"><input type="checkbox" [checked]="b.firme" (change)="b.firme = !b.firme; guardarBorrador(b)" />Definitivamente aprobado (en firme)</label>
            </div>
          } @else {
            <b>{{ b.titulo }}</b><p style="margin:.3rem 0">{{ b.texto }}</p>
          }
          @if (b.cita) { <p class="cita">«{{ b.cita }}»</p> }
          @if (errores()[b.id]; as e) { <small class="error-campo">{{ e }}</small> }
        </article>
      }
      <div class="fila-btn"><button class="btn sec" type="button" (click)="imp.set(null)">Importar otra acta</button><a class="btn sec" routerLink="/acuerdos">Volver a los acuerdos</a></div>
    }
  `,
})
export class ImportarActa {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly router = inject(Router);

  protected readonly tipos = TIPOS;
  protected readonly niveles = NIVELES;
  protected readonly personas = fuentePersonas(this.http);
  protected readonly documentos = fuenteDocumentos(this.http);
  protected readonly organos = signal<Organo[]>([]);
  protected readonly sesiones = signal<Sesion[]>([]);
  protected readonly organo = signal('');
  protected readonly sesion = signal('');
  protected readonly desdeDoc = signal(true);
  protected readonly documento = signal<string | null>(null);
  protected readonly archivo = signal<File | null>(null);
  protected readonly nivelArchivo = signal('INT');
  protected readonly nivel = signal('INT');
  protected readonly procesando = signal(false);
  protected readonly imp = signal<Importacion | null>(null);
  protected readonly errores = signal<Record<string, string>>({});

  protected readonly marcados = computed(() => (this.imp()?.borradores ?? []).filter((b) => b.incluir && !b.acuerdoId).length);
  protected readonly detectada = computed(() => {
    const t = this.imp()?.sesionDetectada;
    if (!t) return '';
    const d = JSON.parse(t) as { numero: string | null; tipo: string | null; fecha: string | null };
    return [d.numero, d.tipo, d.fecha].filter(Boolean).join(' · ');
  });

  constructor() { void this.iniciar(); }

  protected nombreTipo = (t: TipoAcuerdo) => NOMBRE_TIPO[t];

  private async iniciar(): Promise<void> {
    try {
      this.organos.set((await firstValueFrom(this.http.get<Organo[]>('/api/acuerdos/organos'))).filter((o) => o.soySecretaria && o.activo));
      if (this.organos().length === 1) await this.elegirOrgano(this.organos()[0].id);
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async elegirOrgano(id: string): Promise<void> {
    this.organo.set(id);
    this.sesion.set('');
    this.sesiones.set(await firstValueFrom(this.http.get<Sesion[]>(`/api/acuerdos/organos/${id}/sesiones`)));
  }

  protected async importar(): Promise<void> {
    const f = new FormData();
    f.append('organoId', this.organo());
    if (this.sesion()) f.append('sesionId', this.sesion());
    if (this.desdeDoc()) {
      if (!this.documento()) { this.avisos.aviso('Elija el documento del acta.'); return; }
      f.append('documentoId', this.documento()!);
    } else {
      if (!this.archivo()) { this.avisos.aviso('Adjunte el archivo del acta.'); return; }
      f.append('archivo', this.archivo()!);
      f.append('nivelAcceso', this.nivelArchivo());
    }
    this.procesando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ id: string }>('/api/actas/importaciones', f));
      await this.abrir(r.id);
    } catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.procesando.set(false); }
  }

  private async abrir(id: string): Promise<void> {
    const i = await firstValueFrom(this.http.get<Importacion>(`/api/actas/importaciones/${id}`));
    this.imp.set(i);
    if (i.sesionId) this.sesion.set(i.sesionId);
  }

  protected async guardarBorrador(b: Borrador): Promise<void> {
    try {
      await firstValueFrom(this.http.patch(`/api/actas/importaciones/${this.imp()!.id}/borradores/${b.id}`, {
        articulo: b.articulo, titulo: b.titulo, texto: b.texto, tipo: b.tipo, responsableId: b.responsableId, plazoDias: b.plazoDias || null, firme: b.firme, incluir: b.incluir,
      }));
      this.errores.update((e) => { const n = { ...e }; delete n[b.id]; return n; });
      this.imp.update((i) => (i ? { ...i, borradores: [...i.borradores] } : i));
    } catch (e) { this.errores.update((x) => ({ ...x, [b.id]: mensajeError(e) })); }
  }

  protected async aceptar(): Promise<void> {
    this.procesando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ creados: number; errores: { id: string; error: string }[] }>(`/api/actas/importaciones/${this.imp()!.id}/aceptar`,
        { sesionId: this.sesion(), nivelAcceso: this.nivel() }));
      this.errores.set(Object.fromEntries(r.errores.map((x) => [x.id, x.error])));
      if (r.errores.length) this.avisos.aviso(`Se registraron ${r.creados}; ${r.errores.length} necesitan corrección.`);
      else this.avisos.ok(`Se registraron ${r.creados} acuerdo(s).`);
      await this.abrir(this.imp()!.id);
    } catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.procesando.set(false); }
  }

  protected async descartar(): Promise<void> {
    try { await firstValueFrom(this.http.post(`/api/actas/importaciones/${this.imp()!.id}/descartar`, {})); await this.router.navigate(['/acuerdos']); }
    catch (e) { this.avisos.error(mensajeError(e)); }
  }
}
