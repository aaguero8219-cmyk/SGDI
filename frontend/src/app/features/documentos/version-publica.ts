import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnDestroy, OnInit, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { DocumentoDetalle } from '@core/documentos';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { EtiquetasService } from '@core/etiquetas.service';
import { Icono } from '@shared/icono';

import { preguntar } from '@shared/pregunta';
interface PaginaInfo { numero: number; ancho: number; alto: number; conTexto: boolean; }
interface InfoPaginas { codigo: string; titulo: string; version: number; render: boolean; paginasMaximas: number; paginas: PaginaInfo[]; }
/** Zona a tachar en fracciones de la página (0 a 1, origen arriba a la izquierda). */
interface Marca { pagina: number; x: number; y: number; ancho: number; alto: number; texto?: string | null; }

const FUNDAMENTOS = [
  'Datos personales de acceso restringido de terceros (ley de protección de la persona frente al tratamiento de sus datos personales).',
  'Datos sensibles: salud, origen étnico, convicciones, vida sexual u otros (ley de protección de datos personales).',
  'Información confidencial por disposición legal expresa.',
  'Secreto comercial, industrial o económico de un tercero.',
  'Información que forma parte de un proceso en trámite cuya divulgación lo perjudicaría.',
];

/**
 * Preparación de una versión pública: se marcan sobre cada página las zonas a tachar (a mano o con sugerencias
 * automáticas sobre la capa de texto) y el servidor genera una copia en la que lo tachado se pinta en la imagen de la
 * página, sin capa de texto ni objetos ocultos: es irreversible.
 */
@Component({
  selector: 'app-version-publica',
  imports: [FormsModule, RouterLink, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    /* La imagen y la capa de marcas ocupan la misma celda de una rejilla: la capa mide siempre lo mismo que la imagen,
       aunque el contenedor sea más ancho o la imagen se reduzca, y las marcas (en % de la página) caen donde deben. */
    .lienzo-vp { display: grid; width: fit-content; max-width: 100%; border: 1px solid var(--borde); box-shadow: var(--sombra-1, none); touch-action: none; user-select: none; background: #fff; }
    .lienzo-vp > img, .lienzo-vp > .capa { grid-area: 1 / 1; min-width: 0; }
    .lienzo-vp img { display: block; width: 100%; max-width: 100%; height: auto; pointer-events: none; }
    .lienzo-vp .capa { position: relative; cursor: crosshair; }
    .marca { position: absolute; background: rgba(0, 0, 0, .78); outline: 1px solid #000; }
    .marca.nueva { background: rgba(220, 38, 38, .35); outline: 2px dashed #dc2626; }
    .marca.sug { background: rgba(0, 0, 0, .6); }
    .miniaturas { display: flex; flex-wrap: wrap; gap: .35rem; }
    .miniaturas button { min-width: 2.4rem; }
    .lista-marcas { max-height: 16rem; overflow: auto; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Transparencia</div><h1>Versión pública</h1>
        @if (info(); as i) { <p><a [routerLink]="['/documentos', id()]" class="mono">{{ i.codigo }}</a> · {{ i.titulo }} · versión {{ i.version }}</p> }
        <p class="pequeno tenue">Marque las zonas con datos confidenciales o personales. Al generar, cada página se convierte en imagen y lo marcado se pinta de negro: el resultado no conserva el texto original, ni siquiera oculto.</p></div>
      <a class="btn sec" [routerLink]="['/documentos', id()]"><app-icono nombre="arrow-left" [tam]="16" />Volver al documento</a>
    </div>

    @if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
    @if (info(); as i) {
      @if (!i.render) {
        <div class="aviso-banda aviso" style="margin-bottom:1rem"><app-icono nombre="triangle-alert" /><div>El servidor no tiene Poppler (pdftoppm): no se pueden mostrar las páginas ni generar la versión pública. Pídalo a la persona administradora.</div></div>
      }
      @if (i.paginas.length > i.paginasMaximas) {
        <div class="aviso-banda aviso" style="margin-bottom:1rem"><app-icono nombre="triangle-alert" /><div>El documento tiene {{ i.paginas.length }} páginas; el máximo para una versión pública es {{ i.paginasMaximas }}.</div></div>
      }
      <div class="rejilla r-principal">
        <section class="tarjeta">
          <div class="tarjeta-cab fila-entre">
            <div><h2>Página {{ pagina() }} de {{ i.paginas.length }}</h2>
              <p class="pequeno tenue">Arrastre sobre la página para marcar una zona.@if (!paginaActual()?.conTexto) { Esta página no tiene capa de texto: las sugerencias automáticas no la cubren, márquela a mano. }</p></div>
            <div class="fila-btn">
              <button class="btn sec chico" type="button" (click)="ir(pagina() - 1)" [disabled]="pagina() <= 1" aria-label="Página anterior"><app-icono nombre="chevron-left" [tam]="14" /></button>
              <button class="btn sec chico" type="button" (click)="ir(pagina() + 1)" [disabled]="pagina() >= i.paginas.length" aria-label="Página siguiente"><app-icono nombre="chevron-right" [tam]="14" /></button>
              <button class="btn sec chico" type="button" (click)="paginaCompleta()"><app-icono nombre="eraser" [tam]="14" />Tachar página completa</button>
            </div>
          </div>
          @if (i.paginas.length > 1) {
            <div class="miniaturas" role="group" aria-label="Páginas" style="margin-bottom:.8rem">
              @for (p of i.paginas; track p.numero) {
                <button type="button" class="btn chico" [class.sec]="p.numero !== pagina()" [attr.aria-current]="p.numero === pagina() ? 'page' : null" (click)="ir(p.numero)">
                  {{ p.numero }}@if (cuenta(p.numero)) { <small>· {{ cuenta(p.numero) }}</small> }</button>
              }
            </div>
          }
          @if (imagen()) {
            <div class="lienzo-vp">
              <img [src]="imagen()" [alt]="'Página ' + pagina() + ' del documento'" />
              <div class="capa" role="img" [attr.aria-label]="'Zona de marcado de la página ' + pagina() + ': ' + cuenta(pagina()) + ' zona(s) marcadas'"
                (pointerdown)="inicio($event)" (pointermove)="mover($event)" (pointerup)="fin($event)" (pointercancel)="arrastre.set(null)">
                @for (m of marcasPagina(); track $index) {
                  <span class="marca" [class.sug]="!!m.texto" [style.left.%]="m.x * 100" [style.top.%]="m.y * 100" [style.width.%]="m.ancho * 100" [style.height.%]="m.alto * 100"></span>
                }
                @if (rectArrastre(); as r) {
                  <span class="marca nueva" [style.left.%]="r.x * 100" [style.top.%]="r.y * 100" [style.width.%]="r.ancho * 100" [style.height.%]="r.alto * 100"></span>
                }
              </div>
            </div>
          } @else if (i.render) { <p class="tenue"><app-icono nombre="refresh-cw" [tam]="14" class="giro" /> Cargando la página…</p> }
        </section>

        <div class="pila">
          <section class="tarjeta">
            <div class="tarjeta-cab"><div><h2>Sugerencias automáticas</h2><p class="pequeno tenue">Busca en la capa de texto del PDF y marca lo que encuentre. Revise el resultado.</p></div></div>
            <div class="pila" style="gap:.4rem">
              <label class="interruptor"><input type="checkbox" name="ids" [ngModel]="sugIds()" (ngModelChange)="sugIds.set($event)" /><span>Números de identificación</span></label>
              <label class="interruptor"><input type="checkbox" name="correos" [ngModel]="sugCorreos()" (ngModelChange)="sugCorreos.set($event)" /><span>Correos electrónicos</span></label>
              <label class="interruptor"><input type="checkbox" name="tels" [ngModel]="sugTels()" (ngModelChange)="sugTels.set($event)" /><span>Teléfonos</span></label>
              <label class="campo"><span>Nombres u otros términos (uno por línea)</span>
                <textarea name="terminos" rows="3" [ngModel]="terminos()" (ngModelChange)="terminos.set($event)" placeholder="Ana Rodríguez Mora&#10;Finca 12345"></textarea></label>
              <button class="btn fantasma chico" type="button" (click)="detectar()" [disabled]="detectando()"><app-icono nombre="sparkles" [tam]="14" />{{ detectando() ? 'Analizando el texto…' : 'Detectar datos personales' }}</button>
              @if (detectados(); as dd) {
                @if (dd.length) {
                  <div class="vp-detectados" role="group" aria-label="Datos personales detectados">
                    <small class="tenue">Se analizó el texto en el servidor (no se envía a servicios externos). Marque los que se deben tachar:</small>
                    @for (d of dd; track d.texto) {
                      <label class="vp-dato"><input type="checkbox" [ngModel]="elegidos().includes(d.texto)" (ngModelChange)="alternarDato(d.texto)" />
                        <span><b>{{ d.texto }}</b><small>{{ d.categoria }}{{ d.apariciones > 1 ? ' · ' + d.apariciones + ' veces' : '' }}</small></span></label>
                    }
                    <button class="btn sec chico" type="button" (click)="usarDetectados()" [disabled]="!elegidos().length"><app-icono nombre="plus" [tam]="14" />Agregar {{ elegidos().length }} a los términos</button>
                  </div>
                } @else { <small class="tenue">No se detectaron nombres, direcciones ni otros datos personales en el texto. Revise igualmente el documento.</small> }
              }
              <button class="btn sec chico" type="button" (click)="sugerir()" [disabled]="buscando()"><app-icono nombre="search" [tam]="14" />Buscar y marcar</button>
            </div>
          </section>

          <section class="tarjeta">
            <div class="tarjeta-cab fila-entre"><div><h2>Zonas marcadas</h2><p class="pequeno tenue">{{ marcas().length }} en {{ paginasConMarcas() }} página(s)</p></div>
              @if (marcas().length) { <button class="btn fantasma chico" type="button" (click)="limpiar()">Quitar todas</button> }</div>
            <ul class="lista lista-marcas">
              @for (m of marcas(); track $index; let k = $index) {
                <li class="fila-entre"><span class="pequeno">Pág. {{ m.pagina }}@if (m.texto) { · <span class="mono">{{ m.texto }}</span> } @else { · zona manual }</span>
                  <button class="btn fantasma chico" type="button" (click)="quitar(k)" [attr.aria-label]="'Quitar la zona ' + (k + 1)"><app-icono nombre="x" [tam]="12" /></button></li>
              } @empty { <li class="pequeno tenue">Aún no hay zonas marcadas.</li> }
            </ul>
          </section>

          <form class="tarjeta" (ngSubmit)="generar()" novalidate>
            <div class="tarjeta-cab"><div><h2>Generar</h2><p class="pequeno tenue">Se crea un documento nuevo de nivel público, ligado a este, con el fundamento del tachado.</p></div></div>
            <label class="campo"><span>Fundamento legal del tachado <em>*</em></span>
              <select name="plantilla" [ngModel]="''" (ngModelChange)="usarFundamento($event)"><option value="">Elegir un texto frecuente…</option>
                @for (f of fundamentos(); track f.codigo) { <option [value]="f.nombre">{{ f.nombre }}</option> }</select>
              <textarea name="fundamento" rows="3" maxlength="2000" [ngModel]="fundamento()" (ngModelChange)="fundamento.set($event)" [attr.aria-invalid]="!!errores()['fundamento']"></textarea>
              @if (errores()['fundamento']) { <small class="error-campo">{{ errores()['fundamento'] }}</small> }</label>
            <label class="campo"><span>Título</span>
              <input name="titulo" maxlength="300" [ngModel]="titulo()" (ngModelChange)="titulo.set($event)" [placeholder]="'Versión pública · ' + i.titulo" /></label>
            @if (errores()['general'] || errores()['marcas']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] || errores()['marcas'] }}</div></div> }
            <button class="btn" type="submit" [disabled]="generando() || !i.render || !marcas().length || fundamento().trim().length < 10 || i.paginas.length > i.paginasMaximas">
              <app-icono [nombre]="generando() ? 'refresh-cw' : 'eraser'" [tam]="16" [class.giro]="generando()" />{{ generando() ? 'Generando…' : 'Generar versión pública' }}</button>
          </form>
        </div>
      </div>
    }
  `,
})
export class VersionPublica implements OnInit, OnDestroy {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly router = inject(Router);
  readonly id = input.required<string>();

  /** Textos frecuentes: catálogo «fundamento_reserva», editable en Parametrización › Catálogos. */
  private readonly etq = inject(EtiquetasService).usar('fundamento_reserva');
  protected readonly fundamentos = computed(() => this.etq.activos('fundamento_reserva', FUNDAMENTOS));
  protected readonly info = signal<InfoPaginas | null>(null);
  protected readonly error = signal('');
  protected readonly pagina = signal(1);
  protected readonly imagen = signal<string | null>(null);
  protected readonly marcas = signal<Marca[]>([]);
  protected readonly arrastre = signal<{ x0: number; y0: number; x1: number; y1: number } | null>(null);
  protected readonly sugIds = signal(true);
  protected readonly sugCorreos = signal(true);
  protected readonly sugTels = signal(true);
  protected readonly terminos = signal('');
  protected readonly detectando = signal(false);
  protected readonly detectados = signal<{ categoria: string; texto: string; apariciones: number }[] | null>(null);
  protected readonly elegidos = signal<string[]>([]);
  protected readonly buscando = signal(false);
  protected readonly fundamento = signal('');
  protected readonly titulo = signal('');
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly generando = signal(false);
  private version = 0;
  private readonly cache = new Map<number, string>();

  protected readonly paginaActual = computed(() => this.info()?.paginas.find((p) => p.numero === this.pagina()));
  protected readonly marcasPagina = computed(() => this.marcas().filter((m) => m.pagina === this.pagina()));
  protected readonly paginasConMarcas = computed(() => new Set(this.marcas().map((m) => m.pagina)).size);
  protected readonly rectArrastre = computed(() => {
    const a = this.arrastre();
    if (!a) return null;
    return { x: Math.min(a.x0, a.x1), y: Math.min(a.y0, a.y1), ancho: Math.abs(a.x1 - a.x0), alto: Math.abs(a.y1 - a.y0) };
  });

  ngOnInit(): void {
    void this.cargar();
  }

  ngOnDestroy(): void {
    for (const u of this.cache.values()) URL.revokeObjectURL(u);
  }

  private async cargar(): Promise<void> {
    try {
      const d = await firstValueFrom(this.http.get<DocumentoDetalle>(`/api/documentos/${this.id()}`));
      const pdf = d.versiones.find((v) => !v.destruidaEn && (v.tipoContenido === 'application/pdf' || v.nombreArchivo.toLowerCase().endsWith('.pdf')));
      if (!pdf) { this.error.set('El documento no tiene una versión en PDF.'); return; }
      this.version = pdf.numero;
      this.info.set(await firstValueFrom(this.http.get<InfoPaginas>(`/api/documentos/${this.id()}/versiones/${pdf.numero}/paginas`)));
      if (this.info()?.render) {
        await this.ir(1);
        // Propuesta automática: cédulas, correos y teléfonos se marcan solos y los demás datos personales detectados quedan
        // listos para elegir. Nada se tacha sin que la persona revise y genere la versión.
        if (this.info()?.paginas.some((p) => p.conTexto)) { await this.sugerir(); void this.detectar(); }
      }
    } catch (e) {
      this.error.set(mensajeError(e, 'No se pudo abrir el documento.'));
    }
  }

  protected cuenta(p: number): number {
    return this.marcas().filter((m) => m.pagina === p).length;
  }

  protected async ir(p: number): Promise<void> {
    const total = this.info()?.paginas.length ?? 0;
    if (p < 1 || p > total) return;
    this.pagina.set(p);
    this.arrastre.set(null);
    const guardada = this.cache.get(p);
    if (guardada) { this.imagen.set(guardada); return; }
    this.imagen.set(null);
    try {
      const blob = await firstValueFrom(this.http.get(`/api/documentos/${this.id()}/versiones/${this.version}/paginas/${p}`, { responseType: 'blob', params: { res: 110 } }));
      const url = URL.createObjectURL(blob);
      this.cache.set(p, url);
      if (this.pagina() === p) this.imagen.set(url);
    } catch (e) {
      this.avisos.error(mensajeError(e, 'No se pudo mostrar la página.'));
    }
  }

  private punto(ev: PointerEvent): { x: number; y: number } {
    const r = (ev.currentTarget as HTMLElement).getBoundingClientRect();
    return { x: Math.min(1, Math.max(0, (ev.clientX - r.left) / r.width)), y: Math.min(1, Math.max(0, (ev.clientY - r.top) / r.height)) };
  }
  protected inicio(ev: PointerEvent): void {
    (ev.currentTarget as HTMLElement).setPointerCapture(ev.pointerId);
    const p = this.punto(ev);
    this.arrastre.set({ x0: p.x, y0: p.y, x1: p.x, y1: p.y });
  }
  protected mover(ev: PointerEvent): void {
    const a = this.arrastre();
    if (!a) return;
    const p = this.punto(ev);
    this.arrastre.set({ ...a, x1: p.x, y1: p.y });
  }
  protected fin(ev: PointerEvent): void {
    this.mover(ev);
    const r = this.rectArrastre();
    this.arrastre.set(null);
    if (r && r.ancho > 0.004 && r.alto > 0.003) this.marcas.update((l) => [...l, { pagina: this.pagina(), ...r }]);
  }

  protected paginaCompleta(): void {
    this.marcas.update((l) => [...l.filter((m) => m.pagina !== this.pagina()), { pagina: this.pagina(), x: 0, y: 0, ancho: 1, alto: 1, texto: null }]);
  }
  protected quitar(k: number): void {
    this.marcas.update((l) => l.filter((_, i) => i !== k));
  }
  protected async limpiar(): Promise<void> {
    if (await preguntar('¿Quitar todas las zonas marcadas?')) this.marcas.set([]);
  }
  protected usarFundamento(f: string): void {
    if (f) this.fundamento.set(f);
  }

  /** Propone nombres, direcciones, cuentas y otros datos personales encontrados en el texto, para revisarlos y tacharlos. */
  protected async detectar(): Promise<void> {
    this.detectando.set(true);
    try {
      const r = await firstValueFrom(this.http.get<{ datos: { categoria: string; texto: string; apariciones: number }[] }>(`/api/documentos/${this.id()}/versiones/${this.version}/datos-personales`));
      const ya = new Set(this.terminos().split('\n').map((t) => t.trim().toLowerCase()));
      const nuevos = r.datos.filter((d) => !ya.has(d.texto.toLowerCase()));
      this.detectados.set(nuevos);
      this.elegidos.set(nuevos.map((d) => d.texto));
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.detectando.set(false);
    }
  }
  protected alternarDato(t: string): void { this.elegidos.update((l) => (l.includes(t) ? l.filter((x) => x !== t) : [...l, t])); }
  protected usarDetectados(): void {
    const actuales = this.terminos().trim();
    this.terminos.set([actuales, ...this.elegidos()].filter(Boolean).join('\n'));
    this.avisos.ok(`Se agregaron ${this.elegidos().length} término(s). Pulse «Buscar y marcar» para ubicarlos en las páginas.`);
    this.detectados.set(null);
    this.elegidos.set([]);
  }

  protected async sugerir(): Promise<void> {
    this.buscando.set(true);
    try {
      const terminos = this.terminos().split('\n').map((t) => t.trim()).filter((t) => t.length >= 2);
      const nuevas = await firstValueFrom(this.http.post<Marca[]>(`/api/documentos/${this.id()}/versiones/${this.version}/sugerencias`,
        { identificaciones: this.sugIds(), correos: this.sugCorreos(), telefonos: this.sugTels(), terminos }));
      const igual = (a: Marca, b: Marca) => a.pagina === b.pagina && Math.abs(a.x - b.x) < 0.002 && Math.abs(a.y - b.y) < 0.002;
      const agregar = nuevas.filter((n) => !this.marcas().some((m) => igual(m, n)));
      this.marcas.update((l) => [...l, ...agregar]);
      this.avisos.ok(agregar.length ? `Se marcaron ${agregar.length} zona(s). Revíselas página por página.` : 'No se encontraron coincidencias en la capa de texto.');
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.buscando.set(false);
    }
  }

  protected async generar(): Promise<void> {
    if (!await preguntar(`¿Generar la versión pública? Tendrá ${this.marcas().length} zona(s) tachada(s); lo tachado no se podrá recuperar de la copia.`)) return;
    this.generando.set(true);
    this.errores.set({});
    try {
      const r = await firstValueFrom(this.http.post<{ id: string; codigo: string }>(`/api/documentos/${this.id()}/versiones-publicas`, {
        version: this.version, fundamento: this.fundamento().trim(), titulo: this.titulo().trim() || null,
        marcas: this.marcas().map((m) => ({ pagina: m.pagina, x: m.x, y: m.y, ancho: m.ancho, alto: m.alto, texto: null })),
      }));
      this.avisos.ok(`Versión pública ${r.codigo} generada.`);
      await this.router.navigate(['/documentos', r.id]);
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
    } finally {
      this.generando.set(false);
    }
  }
}
