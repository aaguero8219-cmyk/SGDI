import { HttpClient, HttpParams } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ConfiguracionService } from '@core/configuracion.service';
import { CatalogosService, DocumentoLista } from '@core/documentos';
import { ElementoCatalogo, Pagina } from '@core/modelos';
import { SesionService } from '@core/sesion.service';
import { ResultadoBusqueda, partesResaltadas } from '@core/produccion';
import { FechaPipe, Paginador, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';
import { AgenteFirma } from '@shared/agente-firma';
import { EstadoSesionFirma, SesionFirmaCreada } from '@core/firma-digital';
import { NotificacionesService } from '@core/notificaciones.service';
import { mensajeError } from '@core/interceptor';
import { ProductorService } from '@core/estructura';

@Component({
  selector: 'app-documentos',
  imports: [FormsModule, RouterLink, Icono, Paginador, Vacio, FechaPipe, Nivel, AgenteFirma],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Trabajo</div><h1>Documentos</h1>
        <p>Solo aparecen los documentos que su nivel de acceso y su unidad le permiten ver. Cada consulta de una ficha queda en la bitácora.</p></div>
      @if (sesion.tiene('documentos.crear')) { <a class="btn" routerLink="/captura"><app-icono nombre="file-plus-2" [tam]="16" />Registrar documento</a> }
    </div>
    @if (seleccion().length) {
      <div class="barra-accion" role="region" aria-label="Firma por lote">
        <span><b>{{ seleccion().length }}</b> {{ seleccion().length === 1 ? 'documento seleccionado' : 'documentos seleccionados' }} (máximo 50)</span>
        <div class="fila-btn">
          <button class="btn chico" type="button" (click)="firmarLote()" [disabled]="seleccion().length > 50"><app-icono nombre="shield-check" [tam]="14" />Firmar con firma digital</button>
          <button class="btn fantasma chico" type="button" (click)="seleccion.set([])">Quitar selección</button>
        </div>
      </div>
    }
    <section class="tarjeta">
      <div class="pestanas" role="group" aria-label="Dónde buscar" style="margin-bottom:1rem">
        <button type="button" [attr.aria-pressed]="modo() === 'datos'" (click)="filtrar(() => modo.set('datos'))"><app-icono nombre="tags" [tam]="14" />Datos del documento</button>
        <button type="button" [attr.aria-pressed]="modo() === 'contenido'" (click)="filtrar(() => modo.set('contenido'))"><app-icono nombre="file-text" [tam]="14" />Dentro del archivo</button>
      </div>
      <div class="filtros">
        <label class="campo buscar"><span class="sr">Buscar</span><app-icono nombre="search" [tam]="16" />
          <input type="search" [placeholder]="modo() === 'contenido' ? 'Palabras o «frase exacta» dentro de PDF, Word, Excel, texto o imágenes' : 'Título, código, asunto, remitente o palabra clave'"
            [ngModel]="texto()" (ngModelChange)="filtrar(() => texto.set($event))" /></label>
        @if (modo() === 'datos') {
        <label class="campo"><span>Tipo</span>
          <select [ngModel]="tipo()" (ngModelChange)="filtrar(() => tipo.set($event))"><option value="">Todos</option>
            @for (t of tipos(); track t.codigo) { <option [value]="t.codigo">{{ t.nombre }}</option> }</select></label>
        <label class="campo"><span>Nivel</span>
          <select [ngModel]="nivel()" (ngModelChange)="filtrar(() => nivel.set($event))"><option value="">Todos</option>
            @for (n of niveles(); track n.codigo) { <option [value]="n.codigo">{{ n.nombre }}</option> }</select></label>
        <label class="campo"><span>Estado</span>
          <select [ngModel]="estado()" (ngModelChange)="filtrar(() => estado.set($event))"><option value="">Todos</option><option value="Registrado">Registrados</option><option value="Anulado">Anulados</option></select></label>
        <label class="campo"><span>Desde</span><input type="date" [ngModel]="desde()" (ngModelChange)="filtrar(() => desde.set($event))" /></label>
        <label class="campo"><span>Hasta</span><input type="date" [ngModel]="hasta()" (ngModelChange)="filtrar(() => hasta.set($event))" /></label>
        }
        @if (productor.opciones(); as op) {
          @if (op.areas.length) {
            <label class="campo" style="max-width:16rem"><span>Área productora</span>
              <select [ngModel]="area()" (ngModelChange)="filtrar(() => area.set($event))"><option value="">Todas</option>
                @for (a of op.areas; track a.id) { <option [value]="a.id">{{ a.ruta }}</option> }</select></label> }
          @if (op.procesos.length) {
            <label class="campo" style="max-width:16rem"><span>Proceso</span>
              <select [ngModel]="proceso()" (ngModelChange)="filtrar(() => proceso.set($event))"><option value="">Todos</option>
                @for (a of op.procesos; track a.id) { <option [value]="a.id">{{ a.ruta }}</option> }</select></label> }
        }
      </div>
      @if (modo() === 'contenido') {
        <ul class="lista" [class.cargando]="cargando()" [attr.aria-busy]="cargando()">
          @for (r of resultados()?.elementos; track r.documentoId) {
            <li class="con-boton"><a class="fila-boton" [routerLink]="['/documentos', r.documentoId]">
              <span class="ico-c"><app-icono nombre="file-text" /></span>
              <span class="txt"><b>{{ r.titulo }} @if (r.estado !== 'Registrado') { <span class="pastilla error">{{ r.estado }}</span> }</b>
                <small><span class="mono">{{ r.codigo }}</span> · {{ nombreTipo(r.tipoDocumental) }} · versión {{ r.versionNumero }} · {{ r.creadoEn | fecha: false }}</small>
                <small class="fragmento">@for (p of partes(r.fragmento); track $index) { @if (p.marca) { <mark>{{ p.texto }}</mark> } @else { {{ p.texto }} } }</small></span>
              <app-nivel [codigo]="r.nivelAcceso" />
            </a></li>
          } @empty {
            <li>@if (!cargando()) { <app-vacio icono="search" [titulo]="texto().trim().length < 2 ? 'Escriba lo que busca dentro de los archivos' : 'Sin coincidencias en el contenido'"
              texto="Se buscan las variantes de cada palabra en español. Solo se indexan los niveles de acceso que la empresa habilitó." /> }</li>
          }
        </ul>
        <app-paginador [pagina]="pagina()" (paginaChange)="pagina.set($event)" [total]="resultados()?.total ?? 0" [tamano]="20" />
      } @else {
      <div class="tabla-envoltura" [class.cargando]="cargando()" [attr.aria-busy]="cargando()">
        <table class="tabla">
          <thead><tr>@if (puedeLote) { <th class="sel"><span class="sr">Elegir para firmar</span></th> }<th>Documento</th><th class="ocultar-movil">Tipo</th><th>Nivel</th><th class="ocultar-movil">Expediente</th><th class="ocultar-movil">Registrado</th></tr></thead>
          <tbody>
            @for (d of datos()?.elementos; track d.id) {
              <tr class="fila-click" (click)="abrir(d)" [class.anulado]="d.estado === 'Anulado'">
                @if (puedeLote) {
                  <td class="sel" (click)="$event.stopPropagation()"><label><input type="checkbox" [attr.aria-label]="'Elegir ' + d.codigo + ' para firmar'" [disabled]="d.estado !== 'Registrado'"
                    [checked]="seleccion().includes(d.id)" (change)="alternar(d.id)" /></label></td>
                }
                <td><div class="doc"><b><button type="button" class="enlace-fila" (click)="abrir(d); $event.stopPropagation()">{{ d.titulo }}</button> @if (d.estado === 'Anulado') { <span class="pastilla error">Anulado</span> }</b>
                  <small><span class="mono">{{ d.codigo }}</span>@if (d.remitente) { · {{ d.remitente }} } · {{ d.versiones }} {{ d.versiones === 1 ? 'versión' : 'versiones' }}</small></div></td>
                <td class="ocultar-movil">{{ nombreTipo(d.tipoDocumental) }}</td>
                <td><app-nivel [codigo]="d.nivelAcceso" /></td>
                <td class="ocultar-movil mono pequeno">{{ d.expediente ?? '—' }}</td>
                <td class="ocultar-movil pequeno">{{ d.creadoEn | fecha }}</td>
              </tr>
            } @empty {
              <tr><td [attr.colspan]="puedeLote ? 6 : 5">@if (!cargando()) { <app-vacio icono="file-text" titulo="No hay documentos con esos filtros" /> }</td></tr>
            }
          </tbody>
        </table>
      </div>
      <app-paginador [pagina]="pagina()" (paginaChange)="pagina.set($event)" [total]="datos()?.total ?? 0" [tamano]="tamano()" />
      }
    </section>
    <app-agente-firma titulo="Firma digital por lote" subtitulo="Una sola autorización de su tarjeta; cada documento recibe su propia firma, sello y validación." />
  `,
})
export class Documentos {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly agente = viewChild(AgenteFirma);
  protected readonly seleccion = signal<string[]>([]);

  protected alternar(id: string): void {
    this.seleccion.update((l) => (l.includes(id) ? l.filter((x) => x !== id) : [...l, id]));
  }

  protected async firmarLote(): Promise<void> {
    let sesion: SesionFirmaCreada;
    try {
      sesion = await firstValueFrom(this.http.post<SesionFirmaCreada>('/api/firma-digital/lote', { documentos: this.seleccion(), calidad: 'Firma' }));
    } catch (e) {
      this.avisos.error(mensajeError(e));
      return;
    }
    this.agente()?.abrir<EstadoSesionFirma>({
      sesion,
      consultar: async () => {
        const estado = await firstValueFrom(this.http.get<EstadoSesionFirma>(`/api/firma-digital/sesiones/${sesion.id}`));
        return { estado, resultado: estado.estado === 'Completada' ? estado : undefined };
      },
      cancelar: async () => { await firstValueFrom(this.http.post(`/api/firma-digital/sesiones/${sesion.id}/cancelar`, {})); },
      alTerminar: () => {
        this.avisos.ok(`${this.seleccion().length} documento(s) firmados con firma digital certificada.`);
        this.seleccion.set([]);
      },
    }, 'Cada documento quedó firmado (B-LTA) y validado como versión nueva.');
  }
  private readonly router = inject(Router);
  private readonly catalogos = inject(CatalogosService);
  private readonly config = inject(ConfiguracionService);
  protected readonly sesion = inject(SesionService);
  protected readonly puedeLote = this.sesion.tiene('documentos.firmar') && this.config.firmaDigital();

  protected readonly modo = signal<'datos' | 'contenido'>('datos');
  protected readonly resultados = signal<Pagina<ResultadoBusqueda> | null>(null);
  protected readonly partes = partesResaltadas;
  protected readonly texto = signal('');
  protected readonly tipo = signal('');
  protected readonly nivel = signal('');
  protected readonly estado = signal('');
  protected readonly desde = signal('');
  protected readonly hasta = signal('');
  protected readonly productor = inject(ProductorService);
  private readonly consulta = inject(ActivatedRoute).snapshot.queryParamMap;
  protected readonly area = signal(this.consulta.get('area') ?? '');
  protected readonly proceso = signal(this.consulta.get('proceso') ?? '');
  protected readonly pagina = signal(1);
  protected readonly tamano = computed(() => this.config.filasPorPagina());
  protected readonly datos = signal<Pagina<DocumentoLista> | null>(null);
  protected readonly cargando = signal(false);
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly niveles = signal<ElementoCatalogo[]>([]);
  private espera: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    void this.catalogos.lista('tipo_documental').then((l) => this.tipos.set(l));
    void this.catalogos.lista('nivel_acceso').then((l) => this.niveles.set(l));
    void this.productor.cargar().catch(() => null);
    effect(() => {
      const t = this.texto();
      [this.modo(), this.tipo(), this.nivel(), this.estado(), this.desde(), this.hasta(), this.area(), this.proceso(), this.pagina(), this.tamano()].forEach(() => undefined);
      clearTimeout(this.espera);
      this.espera = setTimeout(() => void this.cargar(), t ? 300 : 0);
    });
  }

  protected nombreTipo(c: string): string {
    return this.tipos().find((t) => t.codigo === c)?.nombre ?? c;
  }

  protected filtrar(accion: () => void): void {
    accion();
    this.pagina.set(1);
  }

  protected abrir(d: DocumentoLista): void {
    void this.router.navigate(['/documentos', d.id]);
  }

  private async cargar(): Promise<void> {
    if (this.modo() === 'contenido') return this.buscarContenido();
    this.cargando.set(true);
    let p = new HttpParams().set('pagina', this.pagina()).set('tamano', this.tamano());
    for (const [k, v] of [['texto', this.texto().trim()], ['tipo', this.tipo()], ['nivel', this.nivel()], ['estado', this.estado()], ['desde', this.desde()], ['hasta', this.hasta()], ['area', this.area()], ['proceso', this.proceso()]])
      if (v) p = p.set(k, v);
    try {
      this.datos.set(await firstValueFrom(this.http.get<Pagina<DocumentoLista>>('/api/documentos', { params: p })));
    } finally {
      this.cargando.set(false);
    }
  }

  private async buscarContenido(): Promise<void> {
    const q = this.texto().trim();
    if (q.length < 2) { this.resultados.set(null); return; }
    this.cargando.set(true);
    try {
      const params: Record<string, string | number> = { q, pagina: this.pagina(), tamano: 20 };
      if (this.area()) params['area'] = this.area();
      if (this.proceso()) params['proceso'] = this.proceso();
      this.resultados.set(await firstValueFrom(this.http.get<Pagina<ResultadoBusqueda>>('/api/busqueda', { params })));
    } finally {
      this.cargando.set(false);
    }
  }
}
