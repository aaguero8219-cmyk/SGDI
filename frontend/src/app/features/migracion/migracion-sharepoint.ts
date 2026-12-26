import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, DestroyRef, inject, input, OnInit, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { CatalogosService } from '@core/documentos';
import { FuentesService } from '@core/fuentes';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { preguntar } from '@shared/pregunta';
import { Selector } from '@shared/selector';

interface Biblioteca { id: string; nombre: string; web: string | null; }
interface CarpetaHija { nombre: string; ruta: string; elementos: number; }
interface CarpetaInv { id: string; nombre: string; ruta: string; archivos: number; tamano: number; subcarpetas: number; desde: string | null; hasta: string | null; }
interface Inventario { id: string; biblioteca: string; raiz: string; nivel: number; sueltos: number; camposDisponibles: boolean; columnas: { nombre: string; etiqueta: string }[]; expedientes: CarpetaInv[]; }
interface ErrorFila { archivo: string; fila: number; referencia: string | null; mensaje: string; }
interface Informe { estado?: string; expedientesNuevos: number; documentosNuevos: number; versiones: number; omitidos: number; totalErrores: number; errores: ErrorFila[]; lotes?: number; ids?: string[]; }
interface Sugerencia { carpetas: { id: string; serie: string; confianza: number; motivo: string | null }[]; tipo: string | null; motivoTipo: string | null; analizadas: number; }
interface Programacion { id: string; origen: string; descripcion: string; hora: number; activa: boolean; ultimaCorrida: string | null; ultimoEstado: string | null; ultimoResumen: string | null; importaciones: string[]; creadoEn: string; }
interface Trabajo { id: string; tipo: string; estado: string; progreso: string; porcentaje: number; error: string | null; inventario: Inventario | null; informe: Informe | null; }
interface Ajuste { incluir: boolean; titulo: string; estado: string; nivel: string; serie: string; }
interface Guardado { id: string; origen: string; descripcion: string; carpetas: number; archivos: number; tamano: number; creadoEn: string; conAjuste: boolean; }
interface Mapeo {
  defecto: { serie: string | null; nivel: string | null; unidad: string | null; responsable: string | null; tipo: string | null; estado: string | null };
  carpetas: { id: string; incluir: boolean; titulo: string | null; serie: string | null; estado: string | null; nivel: string | null }[] | null;
  versiones: boolean; columnaTipo: string | null; columnaFecha: string | null; columnaAsunto: string | null;
}

/**
 * Migración desde una biblioteca de SharePoint o una carpeta de red montada en el servidor: se elige la biblioteca y el nivel de las carpetas que son expedientes, se lee
 * el inventario, se ajusta cada carpeta y se simula. La importación corre en el servidor por lotes y se sigue aquí.
 */
@Component({
  selector: 'app-migracion-sharepoint',
  imports: [FormsModule, Icono, Selector, RouterLink, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: [`
    .rejilla { display: grid; grid-template-columns: repeat(auto-fit, minmax(220px, 1fr)); gap: .75rem 1rem; }
    .ruta { display: flex; flex-wrap: wrap; align-items: center; gap: .25rem; }
    .ruta button { background: none; border: 0; color: var(--primario, #1D2958); cursor: pointer; padding: .1rem .2rem; font: inherit; }
    .hijas { display: flex; flex-wrap: wrap; gap: .4rem; }
    .barra { height: .5rem; background: var(--borde, #e5e7eb); border-radius: 999px; overflow: hidden; }
    .barra > div { height: 100%; background: var(--primario, #1D2958); transition: width .3s; }
    .tabla input[type=text] { width: 100%; min-width: 12rem; }
    .interruptor { justify-content: flex-start; }
    .serie-celda { min-width: 14rem; }
    .tabla td select { min-width: 7.5rem; }
    .motivo-ia { display: block; font-size: .78rem; color: var(--texto-tenue, #6b7280); margin-top: .15rem; }
  `],
  template: `
    @if (configurado() === false) {
      <div class="aviso-banda"><app-icono nombre="triangle-alert" />
        @if (esCarpeta()) {
          <div>Falta configurar la carpeta. En <a routerLink="/integraciones">Integraciones › Migración desde carpeta de red</a> indique la carpeta raíz tal como la ve
            el servidor (en Docker, la carpeta de red o el NAS se monta como volumen de solo lectura). Solo se lee: nada se borra ni se mueve.</div>
        } @else {
          <div>Falta configurar la conexión. En <a routerLink="/integraciones">Integraciones › Migración desde SharePoint</a> indique el inquilino, la aplicación
            de Entra ID (con permiso de lectura sobre el sitio) y la dirección del sitio. En SharePoint solo se lee: nada se borra ni se cambia.</div>
        }</div>
    } @else if (configurado()) {
      @if (guardados().length) {
        <section class="tarjeta pila">
          <div class="tarjeta-cab"><h2>Inventarios leídos antes</h2><span class="pequeno tenue">Retome uno sin volver a leer el origen; conserva el último ajuste.</span></div>
          <div class="tabla-envoltura"><table class="tabla densa">
            <thead><tr><th>Origen</th><th>Carpetas</th><th>Archivos</th><th>Leído</th><th></th></tr></thead>
            <tbody>@for (g of guardados(); track g.id) {
              <tr><td>{{ g.descripcion }}</td><td>{{ g.carpetas }}</td><td>{{ g.archivos }} · {{ mb(g.tamano) }}</td><td class="pequeno">{{ g.creadoEn | fecha }}</td>
                <td><button class="btn sec pequeno" type="button" (click)="retomar(g)" [disabled]="ocupado()"><app-icono nombre="refresh-cw" [tam]="14" />Retomar{{ g.conAjuste ? ' con su ajuste' : '' }}</button></td></tr>
            }</tbody>
          </table></div>
        </section>
      }
      @if (programaciones().length) {
        <section class="tarjeta pila">
          <div class="tarjeta-cab"><h2>Migración continua</h2><span class="pequeno tenue">Cada noche se vuelve a leer el origen y se importa solo lo nuevo, con el mismo ajuste.</span></div>
          <div class="tabla-envoltura"><table class="tabla densa">
            <thead><tr><th>Origen</th><th>Hora</th><th>Última corrida</th><th>Resultado</th><th></th></tr></thead>
            <tbody>@for (p of programaciones(); track p.id) {
              <tr [class.tenue]="!p.activa"><td>{{ p.descripcion }}</td>
                <td><select [attr.aria-label]="'Hora de ' + p.descripcion" [ngModel]="p.hora" (ngModelChange)="cambiarProgramacion(p, +$event, p.activa)">
                  @for (h of horas; track h) { <option [value]="h">{{ h }}:00</option> }</select></td>
                <td class="pequeno">{{ p.ultimaCorrida ? (p.ultimaCorrida | fecha) : 'Todavía no' }}</td>
                <td class="pequeno">@if (p.ultimoEstado) { <b>{{ p.ultimoEstado }}</b> } {{ p.ultimoResumen ?? '' }}</td>
                <td><div class="fila" style="gap:.3rem;flex-wrap:wrap">
                  <button class="btn sec pequeno" type="button" (click)="correrAhora(p)" [disabled]="ocupado()"><app-icono nombre="refresh-cw" [tam]="14" />Correr ahora</button>
                  @if (p.importaciones.length) { <button class="btn sec pequeno" type="button" (click)="acta(p.importaciones)"><app-icono nombre="file-text" [tam]="14" />Acta</button> }
                  <button class="btn fantasma pequeno" type="button" (click)="cambiarProgramacion(p, p.hora, !p.activa)">{{ p.activa ? 'Pausar' : 'Reanudar' }}</button>
                  <button class="btn fantasma pequeno" type="button" (click)="quitarProgramacion(p)" [attr.aria-label]="'Quitar la migración continua de ' + p.descripcion"><app-icono nombre="trash-2" [tam]="14" /></button>
                </div></td></tr>
            }</tbody>
          </table></div>
        </section>
      }
      <section class="tarjeta pila">
        <div class="tarjeta-cab"><h2>1. Qué leer</h2>@if (sitio()) { <span class="pequeno tenue">{{ sitio() }}</span> }</div>
        <div class="rejilla">
          @if (!esCarpeta()) {
            <label class="campo"><span>Biblioteca de documentos</span><select [ngModel]="biblioteca()" (ngModelChange)="elegirBiblioteca($event)" [disabled]="ocupado()">
                <option value="">Elija…</option>
                @for (b of bibliotecas(); track b.id) { <option [value]="b.id">{{ b.nombre }}</option> }
              </select></label>
          }
          <label class="campo"><span>Las carpetas de expediente están en el nivel</span><select [ngModel]="nivel()" (ngModelChange)="nivel.set(+$event)" [disabled]="ocupado()">
              <option [value]="1">1 · cada carpeta de la raíz es un expediente</option>
              <option [value]="2">2 · hay un nivel intermedio (por ejemplo, el año)</option>
              <option [value]="3">3 · dos niveles intermedios (año › unidad)</option>
              <option [value]="4">4</option><option [value]="5">5</option>
            </select></label>
        </div>
        @if (biblioteca() || esCarpeta()) {
          <div class="pila" style="gap:.4rem">
            <div class="ruta pequeno"><b>Carpeta raíz:</b>
              <button type="button" (click)="abrir('')">{{ nombreBiblioteca() }}</button>
              @for (p of migas(); track p.ruta) { <app-icono nombre="chevron-right" [tam]="12" /><button type="button" (click)="abrir(p.ruta)">{{ p.nombre }}</button> }
            </div>
            @if (hijas().length) {
              <div class="hijas">@for (h of hijas(); track h.ruta) {
                <button type="button" class="btn sec pequeno" (click)="abrir(h.ruta)" [disabled]="ocupado()"><app-icono nombre="folder-open" [tam]="14" />{{ h.nombre }} <span class="tenue">({{ h.elementos }})</span></button> }</div>
            } @else { <span class="pequeno tenue">Sin subcarpetas.</span> }
          </div>
        }
        <div class="fila-btn">
          <button class="btn" type="button" (click)="leer()" [disabled]="(!biblioteca() && !esCarpeta()) || ocupado()"><app-icono nombre="list-checks" [tam]="16" />{{ esCarpeta() ? 'Leer la carpeta' : 'Leer el sitio' }}</button>
          <span class="pequeno tenue">Se leen las carpetas desde «{{ migas().length ? migas()[migas().length - 1].nombre : nombreBiblioteca() }}»; las subcarpetas de cada expediente se aplanan y su nombre queda en el asunto.</span>
        </div>
      </section>
    }

    @if (trabajo(); as t) {
      @if (t.estado === 'En curso') {
        <section class="tarjeta pila">
          <span class="pequeno"><app-icono nombre="refresh-cw" [tam]="12" class="giro" /> {{ t.progreso }}</span>
          @if (t.tipo === 'importacion') { <div class="barra" role="progressbar" [attr.aria-valuenow]="t.porcentaje" aria-valuemin="0" aria-valuemax="100"><div [style.width.%]="t.porcentaje"></div></div> }
        </section>
      } @else if (t.error) {
        <div class="aviso-banda error"><app-icono nombre="circle-alert" /><div>{{ t.error }}</div></div>
      }
    }

    @if (inventario(); as inv) {
      <section class="tarjeta pila">
        <div class="tarjeta-cab"><h2>2. Cómo registrarlos</h2>
          <span class="pequeno tenue">{{ incluidas() }} de {{ inv.expedientes.length }} carpetas · {{ archivosIncluidos() }} archivos · {{ mb(tamanoIncluido()) }}</span></div>
        @if (inv.sueltos) {
          <div class="aviso-banda"><app-icono nombre="triangle-alert" /><div>{{ inv.sueltos }} archivo(s) están sueltos por encima del nivel de expediente y no se migran.
            Muévalos a una carpeta o elija otro nivel.</div></div>
        }
        <div class="rejilla">
          <label class="campo"><span>Serie documental (por defecto)</span><app-selector name="serie" [fuente]="series" placeholder="Busque la serie" [ngModel]="serie()" (ngModelChange)="serie.set($event ?? ''); cambio()" /></label>
          <label class="campo"><span>Unidad</span><app-selector name="unidad" [fuente]="unidades" placeholder="Unidad productora" [ngModel]="unidad()" (ngModelChange)="unidad.set($event ?? ''); cambio()" /></label>
          <label class="campo"><span>Responsable de los expedientes</span><app-selector name="responsable" [fuente]="personas" placeholder="Usted, si lo deja vacío" [ngModel]="responsable()" (ngModelChange)="responsable.set($event ?? ''); cambio()" /></label>
          <label class="campo"><span>Nivel de acceso</span><select [ngModel]="nivelAcceso()" (ngModelChange)="nivelAcceso.set($event); cambio()">
              @for (n of niveles(); track n.codigo) { <option [value]="n.codigo">{{ n.nombre }}</option> }</select></label>
          <label class="campo"><span>Tipo documental por defecto</span><select [ngModel]="tipo()" (ngModelChange)="tipo.set($event); cambio()">
              <option value="">Elija…</option>
              @for (n of tipos(); track n.codigo) { <option [value]="n.codigo">{{ n.nombre }}</option> }</select></label>
          <label class="campo"><span>Estado de los expedientes</span><select [ngModel]="estado()" (ngModelChange)="estado.set($event); cambio()">
              <option value="cerrado">Cerrados (archivo histórico)</option><option value="abierto">Abiertos (siguen en trámite)</option></select></label>
          @if (inv.columnas.length) {
            <label class="campo"><span>Columna con el tipo documental</span><select [ngModel]="colTipo()" (ngModelChange)="colTipo.set($event); cambio()">
                <option value="">— ninguna —</option>@for (c of inv.columnas; track c.nombre) { <option [value]="c.nombre">{{ c.etiqueta }}</option> }</select></label>
            <label class="campo"><span>Columna con la fecha del documento</span><select [ngModel]="colFecha()" (ngModelChange)="colFecha.set($event); cambio()">
                <option value="">— la del archivo —</option>@for (c of inv.columnas; track c.nombre) { <option [value]="c.nombre">{{ c.etiqueta }}</option> }</select></label>
            <label class="campo"><span>Columna con el asunto</span><select [ngModel]="colAsunto()" (ngModelChange)="colAsunto.set($event); cambio()">
                <option value="">— el nombre de la subcarpeta —</option>@for (c of inv.columnas; track c.nombre) { <option [value]="c.nombre">{{ c.etiqueta }}</option> }</select></label>
          }
          @if (!esCarpeta()) {
            <label class="interruptor" style="grid-column:1/-1"><input type="checkbox" [ngModel]="versiones()" (ngModelChange)="versiones.set($event); cambio()" />
              Traer también las versiones anteriores de cada archivo (quedan como versiones del documento)</label>
          }
        </div>
        <div class="fila-btn">
          <button class="btn sec" type="button" (click)="sugerir()" [disabled]="ocupado() || sugiriendo() || !inv.expedientes.length"><app-icono nombre="sparkles" [tam]="16" />{{ sugiriendo() ? 'Analizando…' : 'Sugerir series con IA' }}</button>
          <span class="pequeno tenue">Propone la serie de cada carpeta y el tipo documental a partir de los nombres de carpetas y archivos (no se envía el contenido). Revise antes de simular.</span>
        </div>
        <p class="pequeno tenue">El título de cada documento es el nombre del archivo; la fecha, la del archivo original (o la columna elegida). Dentro de cada expediente
          los documentos se folian en orden de fecha. Si el tipo de la columna no coincide con un tipo del catálogo, se usa el tipo por defecto.</p>

        <div class="tabla-envoltura"><table class="tabla densa">
          <thead><tr>
            <th><input type="checkbox" aria-label="Incluir todas" [checked]="incluidas() === inv.expedientes.length" (change)="todas($any($event.target).checked)" /></th>
            <th>Carpeta de origen</th><th>Título del expediente</th><th>Serie</th><th>Archivos</th><th>Fechas</th><th>Estado</th><th>Nivel</th></tr></thead>
          <tbody>
            @for (c of inv.expedientes; track c.id) {
              @let a = ajustes()[c.id];
              <tr [class.tenue]="!a.incluir">
                <td><input type="checkbox" [attr.aria-label]="'Incluir ' + c.nombre" [ngModel]="a.incluir" (ngModelChange)="ajustar(c.id, 'incluir', $event)" /></td>
                <td class="pequeno">{{ c.ruta }}@if (c.subcarpetas) { <br /><span class="tenue">{{ c.subcarpetas }} subcarpeta(s)</span> }</td>
                <td><input type="text" [attr.aria-label]="'Título de ' + c.nombre" [ngModel]="a.titulo" (ngModelChange)="ajustar(c.id, 'titulo', $event)" [disabled]="!a.incluir" /></td>
                <td class="serie-celda"><app-selector [name]="'serie-' + c.id" [fuente]="series" [etiqueta]="'Serie de ' + c.nombre" placeholder="La de por defecto"
                  [ngModel]="a.serie" (ngModelChange)="ajustar(c.id, 'serie', $event ?? '')" [disabled]="!a.incluir" />
                  @if (motivos()[c.id]; as m) { <span class="motivo-ia"><app-icono nombre="sparkles" [tam]="11" /> {{ m }}</span> }</td>
                <td>{{ c.archivos }}<br /><span class="pequeno tenue">{{ mb(c.tamano) }}</span></td>
                <td class="pequeno">{{ c.desde ?? '—' }}<br />{{ c.hasta ?? '' }}</td>
                <td><select [attr.aria-label]="'Estado de ' + c.nombre" [ngModel]="a.estado" (ngModelChange)="ajustar(c.id, 'estado', $event)" [disabled]="!a.incluir">
                  <option value="">Por defecto</option><option value="cerrado">Cerrado</option><option value="abierto">Abierto</option></select></td>
                <td><select [attr.aria-label]="'Nivel de acceso de ' + c.nombre" [ngModel]="a.nivel" (ngModelChange)="ajustar(c.id, 'nivel', $event)" [disabled]="!a.incluir">
                  <option value="">Por defecto</option>@for (n of niveles(); track n.codigo) { <option [value]="n.codigo">{{ n.codigo }}</option> }</select></td>
              </tr>
            } @empty { <tr><td colspan="8" class="tenue pequeno">No se encontraron carpetas en ese nivel. Pruebe con otro nivel o con otra carpeta raíz.</td></tr> }
          </tbody>
        </table></div>

        <div class="fila-btn">
          <button class="btn sec" type="button" (click)="simular()" [disabled]="ocupado() || !incluidas()"><app-icono nombre="list-checks" [tam]="16" />Simular</button>
          <button class="btn" type="button" (click)="importar()" [disabled]="ocupado() || !simulacionLimpia()"
            [title]="simulacionLimpia() ? '' : 'Simule primero sin errores'"><app-icono nombre="folder-input" [tam]="16" />Importar</button>
        </div>
      </section>
    }

    @if (informe(); as i) {
      <div class="aviso-banda" [class.ok]="i.totalErrores === 0" [class.error]="i.totalErrores > 0">
        <app-icono [nombre]="i.totalErrores === 0 ? 'circle-check' : 'circle-alert'" />
        <div><b>{{ i.estado ?? (importado() ? 'Importación terminada' : 'Simulación') }}.</b>
          {{ i.expedientesNuevos }} expedientes, {{ i.documentosNuevos }} documentos y {{ i.versiones }} versiones {{ importado() ? 'importados' : 'por importar' }};
          {{ i.omitidos }} ya migrados (omitidos).@if (i.lotes) { En {{ i.lotes }} lote(s). }
          @if (i.totalErrores) { <br />{{ i.totalErrores }} error(es). @if (importado()) { Corrija y vuelva a importar: lo ya migrado se omite. } }</div>
      </div>
      @if (importado() && (i.ids?.length || inventario())) {
        <div class="fila-btn">
          @if (i.ids?.length) { <button class="btn sec" type="button" (click)="acta(i.ids!)"><app-icono nombre="file-text" [tam]="16" />Descargar el acta de migración</button> }
          @if (inventario() && !programado()) {
            <label class="campo" style="max-width:9rem"><span>Hora</span><select [ngModel]="horaProgramar()" (ngModelChange)="horaProgramar.set(+$event)">
              @for (h of horas; track h) { <option [value]="h">{{ h }}:00</option> }</select></label>
            <button class="btn sec" type="button" (click)="programar()" [disabled]="ocupado()"><app-icono nombre="calendar-clock" [tam]="16" />Repetir cada noche (solo lo nuevo)</button>
          }
        </div>
      }
      @if (i.errores.length) {
        <div class="tabla-envoltura"><table class="tabla densa">
          <thead><tr><th>Origen</th><th>Fila</th><th>Referencia</th><th>Problema</th></tr></thead>
          <tbody>@for (e of i.errores; track $index) { <tr><td class="mono">{{ e.archivo }}</td><td>{{ e.fila || '—' }}</td><td class="mono">{{ e.referencia ?? '—' }}</td><td>{{ e.mensaje }}</td></tr> }</tbody>
        </table></div>
      }
    }
  `,
})
export class MigracionSharePoint implements OnInit {
  readonly origen = input<'sharepoint' | 'carpeta'>('sharepoint');
  /** Avisa que terminó una simulación o importación, para refrescar el historial. */
  readonly procesado = output<void>();
  protected readonly esCarpeta = computed(() => this.origen() === 'carpeta');
  protected readonly guardados = signal<Guardado[]>([]);
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly catalogos = inject(CatalogosService);
  private readonly fuentes = inject(FuentesService);
  protected readonly series = this.fuentes.seriesDocumentales();
  protected readonly unidades = this.fuentes.unidades();
  protected readonly personas = this.fuentes.personas();

  protected readonly configurado = signal<boolean | null>(null);
  protected readonly sitio = signal<string | null>(null);
  protected readonly bibliotecas = signal<Biblioteca[]>([]);
  protected readonly biblioteca = signal('');
  protected readonly ruta = signal('');
  protected readonly hijas = signal<CarpetaHija[]>([]);
  protected readonly nivel = signal(1);
  protected readonly trabajo = signal<Trabajo | null>(null);
  protected readonly inventario = signal<Inventario | null>(null);
  protected readonly ajustes = signal<Record<string, Ajuste>>({});
  protected readonly niveles = signal<{ codigo: string; nombre: string }[]>([]);
  protected readonly tipos = signal<{ codigo: string; nombre: string }[]>([]);
  protected readonly serie = signal('');
  protected readonly unidad = signal('');
  protected readonly responsable = signal('');
  protected readonly nivelAcceso = signal('INT');
  protected readonly tipo = signal('');
  protected readonly estado = signal('cerrado');
  protected readonly colTipo = signal('');
  protected readonly colFecha = signal('');
  protected readonly colAsunto = signal('');
  protected readonly versiones = signal(true);
  protected readonly ocupado = signal(false);
  protected readonly informe = signal<Informe | null>(null);
  protected readonly importado = signal(false);
  protected readonly simulacionLimpia = signal(false);
  private sondeo: ReturnType<typeof setTimeout> | null = null;
  protected readonly sugiriendo = signal(false);
  protected readonly motivos = signal<Record<string, string>>({});
  protected readonly programaciones = signal<Programacion[]>([]);
  protected readonly horaProgramar = signal(2);
  protected readonly horas = Array.from({ length: 24 }, (_, i) => i);
  /** Ya se programó la migración continua de este inventario (el servidor rechaza duplicados del mismo origen). */
  protected readonly programado = signal(false);

  protected readonly nombreBiblioteca = computed(() => this.esCarpeta() ? 'Carpeta raíz' : this.bibliotecas().find((b) => b.id === this.biblioteca())?.nombre ?? 'Biblioteca');
  protected readonly migas = computed(() => {
    const partes = this.ruta().split('/').filter(Boolean);
    return partes.map((nombre, i) => ({ nombre, ruta: partes.slice(0, i + 1).join('/') }));
  });
  private readonly incluidasLista = computed(() => (this.inventario()?.expedientes ?? []).filter((c) => this.ajustes()[c.id]?.incluir));
  protected readonly incluidas = computed(() => this.incluidasLista().length);
  protected readonly archivosIncluidos = computed(() => this.incluidasLista().reduce((s, c) => s + c.archivos, 0));
  protected readonly tamanoIncluido = computed(() => this.incluidasLista().reduce((s, c) => s + c.tamano, 0));

  constructor() {
    inject(DestroyRef).onDestroy(() => { if (this.sondeo) clearTimeout(this.sondeo); });
  }

  ngOnInit(): void {
    void this.iniciar();
  }

  private async iniciar(): Promise<void> {
    const e = await firstValueFrom(this.http.get<{ configurado: boolean; sitio?: string | null; ruta?: string | null }>(`/api/migracion/${this.origen()}/estado`)).catch(() => null);
    this.configurado.set(e?.configurado ?? false);
    this.sitio.set(e?.sitio ?? e?.ruta ?? null);
    void this.catalogos.lista('nivel_acceso').then((l) => this.niveles.set(l)).catch(() => undefined);
    void this.catalogos.lista('tipo_documental').then((l) => this.tipos.set(l)).catch(() => undefined);
    if (!e?.configurado) return;
    void this.cargarProgramaciones();
    void firstValueFrom(this.http.get<Guardado[]>('/api/migracion/externa/inventarios'))
      .then((l) => this.guardados.set(l.filter((g) => g.origen === this.origen()))).catch(() => undefined);
    if (this.esCarpeta()) { void this.abrir(''); return; }
    try { this.bibliotecas.set(await firstValueFrom(this.http.get<Biblioteca[]>('/api/migracion/sharepoint/bibliotecas'))); }
    catch (err) { this.avisos.error(mensajeError(err)); }
  }

  protected async retomar(g: Guardado): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.get<{ trabajo: Trabajo; mapeo: Mapeo | null }>(`/api/migracion/externa/inventarios/${g.id}`));
      this.informe.set(null);
      this.simulacionLimpia.set(false);
      this.trabajo.set(r.trabajo);
      if (r.trabajo.inventario) this.cargarInventario(r.trabajo.inventario);
      if (r.mapeo) this.aplicar(r.mapeo);
    } catch (err) { this.avisos.error(mensajeError(err)); }
  }

  /** Vuelve a poner en la pantalla el último ajuste guardado del inventario. */
  private aplicar(m: Mapeo): void {
    const d = m.defecto;
    this.serie.set(d.serie ?? ''); this.unidad.set(d.unidad ?? ''); this.responsable.set(d.responsable ?? '');
    this.nivelAcceso.set(d.nivel ?? 'INT'); this.tipo.set(d.tipo ?? ''); this.estado.set(d.estado ?? 'cerrado');
    this.versiones.set(m.versiones); this.colTipo.set(m.columnaTipo ?? ''); this.colFecha.set(m.columnaFecha ?? ''); this.colAsunto.set(m.columnaAsunto ?? '');
    const previos = new Map((m.carpetas ?? []).map((c) => [c.id, c]));
    this.ajustes.update((a) => Object.fromEntries(Object.entries(a).map(([id, v]) => {
      const p = previos.get(id);
      return [id, p ? { incluir: p.incluir, titulo: p.titulo ?? v.titulo, estado: p.estado ?? '', nivel: p.nivel ?? '', serie: p.serie ?? '' } : v];
    })));
  }

  protected elegirBiblioteca(id: string): void {
    this.biblioteca.set(id);
    void this.abrir('');
  }

  protected async abrir(ruta: string): Promise<void> {
    this.ruta.set(ruta);
    this.hijas.set([]);
    if (!this.biblioteca() && !this.esCarpeta()) return;
    try {
      this.hijas.set(await firstValueFrom(this.esCarpeta()
        ? this.http.get<CarpetaHija[]>('/api/migracion/carpeta/carpetas', { params: { ruta } })
        : this.http.get<CarpetaHija[]>('/api/migracion/sharepoint/carpetas', { params: { biblioteca: this.biblioteca(), ruta } })));
    } catch (err) { this.avisos.error(mensajeError(err)); }
  }

  protected async leer(): Promise<void> {
    this.inventario.set(null);
    this.informe.set(null);
    this.simulacionLimpia.set(false);
    try {
      const r = await firstValueFrom(this.esCarpeta()
        ? this.http.post<{ trabajo: string }>('/api/migracion/carpeta/inventario', { raiz: this.ruta(), nivel: this.nivel() })
        : this.http.post<{ trabajo: string }>('/api/migracion/sharepoint/inventario', { biblioteca: this.biblioteca(), raiz: this.ruta(), nivel: this.nivel() }));
      this.seguir(r.trabajo);
    } catch (err) { this.avisos.error(mensajeError(err)); }
  }

  private seguir(id: string): void {
    this.ocupado.set(true);
    const paso = async () => {
      try {
        const t = await firstValueFrom(this.http.get<Trabajo>(`/api/migracion/externa/trabajos/${id}`));
        this.trabajo.set(t);
        if (t.estado === 'En curso') { this.sondeo = setTimeout(paso, 2000); return; }
        this.ocupado.set(false);
        if (t.tipo === 'inventario' && t.inventario) this.cargarInventario(t.inventario);
        if (t.tipo === 'importacion' && t.informe) {
          this.informe.set(t.informe);
          this.importado.set(true);
          this.simulacionLimpia.set(false);
          this.procesado.emit();
          if (t.informe.totalErrores === 0) this.avisos.ok('Importación terminada.');
        }
      } catch (err) {
        this.ocupado.set(false);
        this.avisos.error(mensajeError(err));
      }
    };
    void paso();
  }

  private cargarInventario(inv: Inventario): void {
    this.inventario.set(inv);
    this.programado.set(false);
    this.motivos.set({});
    this.ajustes.set(Object.fromEntries(inv.expedientes.map((c) => [c.id, { incluir: c.archivos > 0, titulo: c.nombre, estado: '', nivel: '', serie: '' }])));
    this.colTipo.set(''); this.colFecha.set(''); this.colAsunto.set('');
  }

  protected ajustar(id: string, campo: keyof Ajuste, valor: string | boolean): void {
    this.ajustes.update((a) => ({ ...a, [id]: { ...a[id], [campo]: valor } }));
    this.cambio();
  }

  protected todas(incluir: boolean): void {
    this.ajustes.update((a) => Object.fromEntries(Object.entries(a).map(([k, v]) => [k, { ...v, incluir }])));
    this.cambio();
  }

  /** Cualquier cambio invalida la simulación: hay que volver a simular lo mismo que se importará. */
  protected cambio(): void {
    this.simulacionLimpia.set(false);
  }

  private mapeo(): unknown {
    const inv = this.inventario()!;
    return {
      inventario: inv.id,
      defecto: {
        serie: this.serie() || null, nivel: this.nivelAcceso(), unidad: this.unidad() || null, responsable: this.responsable() || null,
        tipo: this.tipo() || null, estado: this.estado(),
      },
      carpetas: Object.entries(this.ajustes()).map(([id, a]) => ({ id, incluir: a.incluir, titulo: a.titulo || null, serie: a.serie || null, estado: a.estado || null, nivel: a.nivel || null })),
      versiones: this.versiones() && !this.esCarpeta(), columnaTipo: this.colTipo() || null, columnaFecha: this.colFecha() || null, columnaAsunto: this.colAsunto() || null,
    };
  }

  protected async simular(): Promise<void> {
    if (!this.tipo()) { this.avisos.error('Elija el tipo documental por defecto.'); return; }
    this.ocupado.set(true);
    this.importado.set(false);
    try {
      const r = await firstValueFrom(this.http.post<Informe>('/api/migracion/externa/simular', this.mapeo()));
      this.informe.set(r);
      this.simulacionLimpia.set(r.totalErrores === 0);
      this.procesado.emit();
    } catch (err) { this.avisos.error(mensajeError(err)); }
    finally { this.ocupado.set(false); }
  }

  protected async importar(): Promise<void> {
    if (!await preguntar(`¿Importar ${this.incluidas()} expediente(s) y ${this.archivosIncluidos()} documento(s)? Se copian, se analizan con el antivirus y se cifran; en el origen no se cambia nada.`)) return;
    this.informe.set(null);
    try {
      const r = await firstValueFrom(this.http.post<{ trabajo: string }>('/api/migracion/externa/importar', this.mapeo()));
      this.seguir(r.trabajo);
    } catch (err) { this.avisos.error(mensajeError(err)); }
  }

  // ───────────── Sugerencia con IA ─────────────

  protected async sugerir(): Promise<void> {
    const inv = this.inventario();
    if (!inv) return;
    this.sugiriendo.set(true);
    try {
      const r = await firstValueFrom(this.http.post<Sugerencia>(`/api/migracion/externa/inventarios/${inv.id}/sugerir`, {}));
      // Solo se llenan las series vacías: lo que la persona ya eligió no se toca.
      this.ajustes.update((a) => {
        const n = { ...a };
        for (const c of r.carpetas) if (n[c.id] && !n[c.id].serie) n[c.id] = { ...n[c.id], serie: c.serie };
        return n;
      });
      this.motivos.set(Object.fromEntries(r.carpetas.map((c) => [c.id, `${c.motivo ?? 'Sugerida por la IA'} (${Math.round(c.confianza * 100)} %)`])));
      if (r.tipo && !this.tipo()) this.tipo.set(r.tipo);
      this.cambio();
      const extra = inv.expedientes.length > r.analizadas ? ` Se analizaron las primeras ${r.analizadas} carpetas.` : '';
      this.avisos.ok(`La IA propuso serie para ${r.carpetas.length} de ${r.analizadas} carpetas${r.tipo ? ' y el tipo documental por defecto' : ''}. Revise antes de simular.${extra}`);
    } catch (err) { this.avisos.error(mensajeError(err)); }
    finally { this.sugiriendo.set(false); }
  }

  // ───────────── Migración continua ─────────────

  private async cargarProgramaciones(): Promise<void> {
    const l = await firstValueFrom(this.http.get<Programacion[]>('/api/migracion/externa/programaciones')).catch(() => [] as Programacion[]);
    this.programaciones.set(l.filter((p) => p.origen === this.origen()));
  }

  protected async programar(): Promise<void> {
    const inv = this.inventario();
    if (!inv) return;
    try {
      await firstValueFrom(this.http.post('/api/migracion/externa/programaciones', { inventario: inv.id, hora: this.horaProgramar() }));
      this.programado.set(true);
      this.avisos.ok(`Listo: cada noche a las ${this.horaProgramar()}:00 se importará lo nuevo. Le avisaremos en la campana.`);
      await this.cargarProgramaciones();
    } catch (err) { this.avisos.error(mensajeError(err)); }
  }

  protected async cambiarProgramacion(p: Programacion, hora: number, activa: boolean): Promise<void> {
    try { await firstValueFrom(this.http.put(`/api/migracion/externa/programaciones/${p.id}`, { hora, activa })); await this.cargarProgramaciones(); }
    catch (err) { this.avisos.error(mensajeError(err)); }
  }

  protected async quitarProgramacion(p: Programacion): Promise<void> {
    if (!await preguntar(`¿Dejar de migrar cada noche desde «${p.descripcion}»? Lo ya migrado no cambia.`)) return;
    try { await firstValueFrom(this.http.delete(`/api/migracion/externa/programaciones/${p.id}`)); await this.cargarProgramaciones(); }
    catch (err) { this.avisos.error(mensajeError(err)); }
  }

  protected async correrAhora(p: Programacion): Promise<void> {
    try {
      await firstValueFrom(this.http.post(`/api/migracion/externa/programaciones/${p.id}/correr`, {}));
      this.avisos.ok('Se inició la corrida. Le avisaremos en la campana cuando termine.');
    } catch (err) { this.avisos.error(mensajeError(err)); }
  }

  // ───────────── Acta ─────────────

  protected async acta(ids: string[]): Promise<void> {
    try {
      const blob = await firstValueFrom(this.http.get('/api/migracion/acta', { params: { ids: ids.join(',') }, responseType: 'blob' }));
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url; a.download = 'acta-migracion.pdf';
      a.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch (err) { this.avisos.error(mensajeError(err, 'No se pudo generar el acta.')); }
  }

  protected mb(bytes: number): string {
    return bytes >= 1073741824 ? `${(bytes / 1073741824).toFixed(1)} GB` : `${(bytes / 1048576).toFixed(1)} MB`;
  }
}
