import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { CatalogosService } from '@core/documentos';
import { IaService } from '@core/ia.service';
import { mensajeError } from '@core/interceptor';
import { partesResaltadas } from '@core/produccion';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';

export interface Interpretacion {
  terminos: string; ambito: 'todo' | 'documentos' | 'expedientes'; tiposDocumentales: string[]; desde: string | null; hasta: string | null;
  remitente: string | null; serie: string | null; porIa: boolean;
}
export interface ResultadoInteligente {
  tipo: 'Documento' | 'Expediente'; id: string; codigo: string; titulo: string; nivelAcceso: string; estado: string; detalle: string | null; fragmento: string | null;
  fuentes: string[]; puntaje: number; creadoEn: string; versionNumero: number | null; expediente: string | null;
}
export interface RespuestaInteligente {
  interpretacion: Interpretacion; resultados: ResultadoInteligente[]; respuesta: string | null;
  citas: { numero: number; tipo: string; id: string; codigo: string; titulo: string }[]; semantica: boolean; aviso: string | null;
}

const FUENTES: Record<string, string> = { texto: 'Contenido', metadatos: 'Datos', significado: 'Significado' };
const EJEMPLOS = ['Contratos de mantenimiento firmados el año pasado', 'Oficios sobre vacaciones del personal', 'Expedientes de compras de equipo de cómputo'];

/**
 * Búsqueda inteligente: una pregunta en lenguaje natural sobre documentos y expedientes. La IA la convierte en términos y
 * filtros, se combina la búsqueda de texto, de datos y por significado, y opcionalmente redacta una respuesta con citas.
 */
@Component({
  selector: 'app-busqueda-ia',
  imports: [FormsModule, RouterLink, Icono, Nivel, FechaPipe, Vacio],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .pregunta { display: flex; gap: .6rem; align-items: stretch; }
    .pregunta .campo { flex: 1; }
    .pregunta input { font-size: 1.05rem; padding: .8rem 1rem .8rem 2.4rem; }
    .opciones { display: flex; flex-wrap: wrap; gap: .8rem 1.2rem; align-items: center; margin-top: .8rem; }
    .opciones .pastilla { white-space: normal; max-width: 100%; }
    .respuesta { border-left: 4px solid var(--primario, #1e4fd8); }
    .respuesta p { white-space: pre-line; line-height: 1.6; margin: .2rem 0 .8rem; }
    .cita { font-size: .75em; vertical-align: super; font-weight: 700; color: var(--primario, #1e4fd8); text-decoration: none; padding: 0 .1rem; }
    .interp { display: flex; flex-wrap: wrap; gap: .4rem; align-items: center; margin: .9rem 0 .4rem; }
    .fuentes { display: inline-flex; gap: .25rem; }
    .ejemplos { display: flex; flex-wrap: wrap; gap: .4rem; justify-content: center; margin-top: .8rem; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Consulta y análisis</div><h1>Búsqueda inteligente</h1>
        <p>Pregunte como lo haría a una persona del archivo. Se busca en el contenido, en los datos y por significado, en documentos y expedientes que usted puede ver.</p></div>
      <a class="btn sec" routerLink="/buscar"><app-icono nombre="search" [tam]="16" />Búsqueda clásica</a>
    </div>

    <section class="tarjeta">
      <form class="pregunta" (submit)="$event.preventDefault(); buscar()">
        <label class="campo buscar"><span class="sr">Pregunta</span><app-icono nombre="sparkles" [tam]="18" />
          <input type="search" [ngModel]="pregunta()" (ngModelChange)="pregunta.set($event)" name="pregunta" maxlength="500" autocomplete="off"
            placeholder="Por ejemplo: actas del comité de compras del 2025 que mencionen la licitación de vehículos" /></label>
        <button class="btn" type="submit" [disabled]="cargando() || pregunta().trim().length < 3">
          <app-icono [nombre]="cargando() ? 'refresh-cw' : 'search'" [tam]="16" [class.giro]="cargando()" />Buscar</button>
      </form>
      <div class="opciones">
        <div class="pestanas" role="group" aria-label="Dónde buscar">
          @for (a of ambitos; track a[0]) {
            <button type="button" [attr.aria-pressed]="ambito() === a[0]" (click)="ambito.set(a[0]); repetir()">{{ a[1] }}</button>
          }
        </div>
        @if (ia.estado()?.configurado) {
          <label class="interruptor"><input type="checkbox" [ngModel]="responder()" (ngModelChange)="responder.set($event); repetir()" /><span>Redactar una respuesta con citas</span></label>
        }
        @if (ia.estado(); as e) {
          @if (!e.configurado) { <span class="pastilla aviso"><app-icono nombre="triangle-alert" [tam]="12" />IA no configurada: solo búsqueda por texto y datos</span> }
          @else if (!e.busquedaSemantica) { <span class="pastilla aviso" title="Configure el despliegue de incrustaciones en Integraciones">Sin búsqueda por significado</span> }
          @else { <span class="pastilla info" title="Documentos públicos y de uso interno con su texto analizado">{{ e.indexados }} documentos analizados por la IA</span> }
        }
      </div>
    </section>

    @if (r(); as res) {
      @if (res.aviso) { <div class="aviso-banda aviso pequeno"><app-icono nombre="triangle-alert" /><div>{{ res.aviso }}</div></div> }

      @if (res.respuesta) {
        <section class="tarjeta respuesta" aria-live="polite">
          <div class="tarjeta-cab"><div><h2><app-icono nombre="sparkles" [tam]="18" /> Respuesta</h2>
            <p class="pequeno tenue">Redactada por la IA con los documentos públicos o de uso interno encontrados. Verifique en las fuentes.</p></div></div>
          <p>@for (p of partesRespuesta(); track $index) { @if (p.cita) { <a class="cita" [href]="'#res-' + p.cita" (click)="irA($event, p.cita)">[{{ p.cita }}]</a> } @else { {{ p.texto }} } }</p>
          @if (res.citas.length) {
            <ol class="pequeno">
              @for (c of res.citas; track c.numero) {
                <li [attr.value]="c.numero"><a [routerLink]="enlace(c.tipo, c.id)"><span class="mono">{{ c.codigo }}</span> · {{ c.titulo }}</a></li>
              }
            </ol>
          }
        </section>
      }

      <div class="interp" aria-label="Cómo se entendió la pregunta">
        <span class="pequeno tenue">{{ res.interpretacion.porIa ? 'La IA entendió:' : 'Se buscó:' }}</span>
        <span class="chip"><app-icono nombre="search" [tam]="12" />{{ res.interpretacion.terminos }}</span>
        @if (res.interpretacion.ambito !== 'todo') { <span class="chip">Solo {{ res.interpretacion.ambito }}</span> }
        @for (t of res.interpretacion.tiposDocumentales; track t) { <span class="chip">{{ nombreTipo(t) }}</span> }
        @if (res.interpretacion.desde) { <span class="chip">Desde {{ res.interpretacion.desde }}</span> }
        @if (res.interpretacion.hasta) { <span class="chip">Hasta {{ res.interpretacion.hasta }}</span> }
        @if (res.interpretacion.remitente) { <span class="chip">Remitente: {{ res.interpretacion.remitente }}</span> }
        @if (res.interpretacion.serie) { <span class="chip">Serie {{ res.interpretacion.serie }}</span> }
        <span class="pequeno tenue">· {{ res.resultados.length }} resultado(s)</span>
      </div>

      <ul class="lista" [class.cargando]="cargando()" [attr.aria-busy]="cargando()">
        @for (x of res.resultados; track x.tipo + x.id; let i = $index) {
          <li class="con-boton" [id]="'res-' + (i + 1)"><a class="fila-boton" [routerLink]="enlace(x.tipo, x.id)">
            <span class="ico-c"><app-icono [nombre]="x.tipo === 'Expediente' ? 'folder-open' : 'file-text'" /></span>
            <span class="txt"><b>{{ x.titulo }}</b>
              <small><span class="mono">{{ x.codigo }}</span> · {{ x.tipo === 'Expediente' ? 'Expediente' : nombreTipo(x.detalle) }}
                @if (x.tipo === 'Expediente') { · {{ x.detalle }} } @else if (x.expediente) { · en <span class="mono">{{ x.expediente }}</span> }
                · {{ x.creadoEn | fecha: false }}
                · <span class="fuentes">@for (f of x.fuentes; track f) { <span class="pastilla" [class.info]="f === 'significado'">{{ fuente(f) }}</span> }</span></small>
              @if (x.fragmento) { <small class="fragmento">@for (p of partes(x.fragmento); track $index) { @if (p.marca) { <mark>{{ p.texto }}</mark> } @else { {{ p.texto }} } }</small> }</span>
            <app-nivel [codigo]="x.nivelAcceso" />
          </a></li>
        } @empty {
          <li><app-vacio icono="search" titulo="Sin resultados" texto="Pruebe con otras palabras o sin limitar el periodo. Los documentos confidenciales y restringidos se buscan solo por sus datos." /></li>
        }
      </ul>
    } @else if (!cargando()) {
      <app-vacio icono="sparkles" titulo="Escriba su pregunta" texto="Funciona con frases completas, sinónimos y periodos («del año pasado», «en marzo»).">
        <div class="ejemplos">@for (e of ejemplos; track e) { <button class="btn sec chico" type="button" (click)="pregunta.set(e); buscar()">{{ e }}</button> }</div>
      </app-vacio>
    }
  `,
})
export class BusquedaIa {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly catalogos = inject(CatalogosService);
  protected readonly ia = inject(IaService);
  protected readonly ambitos = [['todo', 'Todo'], ['documentos', 'Documentos'], ['expedientes', 'Expedientes']] as const;
  protected readonly ejemplos = EJEMPLOS;
  protected readonly pregunta = signal(inject(ActivatedRoute).snapshot.queryParamMap.get('q') ?? '');
  protected readonly ambito = signal<'todo' | 'documentos' | 'expedientes'>('todo');
  protected readonly responder = signal(true);
  protected readonly cargando = signal(false);
  protected readonly r = signal<RespuestaInteligente | null>(null);
  private readonly tipos = signal<Record<string, string>>({});
  protected readonly partes = partesResaltadas;
  protected readonly fuente = (f: string) => FUENTES[f] ?? f;
  protected readonly nombreTipo = (c: string | null) => (c ? this.tipos()[c] ?? c : '');

  /** La respuesta partida en texto y citas [n] para enlazarlas a la lista. */
  protected readonly partesRespuesta = computed(() =>
    (this.r()?.respuesta ?? '').split(/(\[\d+\])/).filter(Boolean).map((p) => {
      const m = /^\[(\d+)\]$/.exec(p);
      return m ? { texto: '', cita: Number(m[1]) } : { texto: p, cita: 0 };
    }));

  constructor() {
    void this.ia.cargar();
    void this.catalogos.lista('tipo_documental').then((l) => this.tipos.set(Object.fromEntries(l.map((e) => [e.codigo, e.nombre]))), () => undefined);
    if (this.pregunta().trim().length >= 3) void this.buscar();
  }

  protected repetir(): void {
    if (this.r() && this.pregunta().trim().length >= 3) void this.buscar();
  }

  async buscar(): Promise<void> {
    const pregunta = this.pregunta().trim();
    if (pregunta.length < 3) return;
    this.cargando.set(true);
    void this.router.navigate([], { queryParams: { q: pregunta }, replaceUrl: true });
    try {
      this.r.set(await firstValueFrom(this.http.post<RespuestaInteligente>('/api/ia/consultar', {
        pregunta, responder: this.responder() && !!this.ia.estado()?.configurado, ambito: this.ambito() === 'todo' ? null : this.ambito(),
      })));
    } catch (e) {
      this.r.set({ interpretacion: { terminos: pregunta, ambito: this.ambito(), tiposDocumentales: [], desde: null, hasta: null, remitente: null, serie: null, porIa: false },
        resultados: [], respuesta: null, citas: [], semantica: false, aviso: mensajeError(e) });
    } finally {
      this.cargando.set(false);
    }
  }

  protected enlace(tipo: string, id: string): string[] {
    return [tipo === 'Expediente' ? '/expedientes' : '/documentos', id];
  }

  /** La cita [n] lleva al documento citado (los números de las citas no coinciden con el orden de la lista). */
  protected irA(ev: Event, n: number): void {
    ev.preventDefault();
    const c = this.r()?.citas.find((x) => x.numero === n);
    if (c) void this.router.navigate(this.enlace(c.tipo, c.id));
  }
}
