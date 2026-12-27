import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { FormsModule } from '@angular/forms';
import { bajarArchivo } from '@core/archivo';
import { RouterLink } from '@angular/router';
import { DatePipe } from '@angular/common';
import { Icono } from '@shared/icono';
import { SesionService } from '@core/sesion.service';
import { CatalogosService } from '@core/documentos';
import { NotificacionesService } from '@core/notificaciones.service';

interface Mapa { semanas: { inicio: string; etiqueta: string; pasada: boolean; actual: boolean }[];
  filas: { unidadId: string; unidad: string; anteriores: number; celdas: number[]; vencidos: number; total: number }[]; maximo: number; hoy: string; }
interface MedidaEtapa { etapa: string; casos: number; promedio: number | null; mediana: number | null; }
interface EtapasUnidad { unidadId: string | null; unidad: string; tramites: number; etapas: MedidaEtapa[]; cuello: string | null; totalPromedio: number | null; }
interface Etapas { meses: number; tipoDocumental: string | null; nombres: string[]; general: EtapasUnidad; porUnidad: EtapasUnidad[]; nombresRedaccion: string[]; redaccion: EtapasUnidad; }
interface Chequeo { ok: boolean; detalle: string | null; revisadoEn: string; ultimoOk: string | null; }
interface Servicios {
  correo: { configurado: boolean; buzonPrueba: string | null; ultimaPrueba: Chequeo | null; enviados24h: number; errores24h: number; pendientes: number; ultimoError: string | null; ultimoErrorEn: string | null };
  antivirus: { configurado: boolean; obligatorio: boolean; ultimaPrueba: Chequeo | null; bloqueados30d: number };
  mensajeria?: { canales: string[]; enviados30d: number; fallidos30d: number } | null;
  rubrica?: { configurado: boolean; ultimaPrueba: Chequeo | null; version: string | null } | null;
  sistema?: { ultimaRevision: Chequeo | null; arranque: string | null; restauracion?: Chequeo | null; actaRestauracion?: number | null } | null;
}

interface Satisfaccion {
  respuestas: number; promedio: number | null; pctResuelto: number | null; distribucion: number[];
  comentarios: { puntaje: number; comentario: string; creadoEn: string; unidad: string | null }[];
}
interface Indicador { clave: string; etiqueta: string; valor: number | null; anterior: number | null; unidad: string; mayorEsMejor: boolean; }
interface UnidadG { codigo: string; unidad: string; recibidos: number; atendidos: number; pendientes: number; vencidos: number; enPlazoPct: number | null; diasPromedio: number | null; unidadId?: string | null; }
interface Cuello { flujo: string; paso: string; atendidas: number; pendientes: number; vencidas: number; horasPromedio: number | null; horasMaximo: number | null; }
interface Mes { mes: string; documentos: number; firmas: number; atendidos: number; vencidos: number; }
interface Papel { documentosElectronicos: number; pctElectronicos: number | null; paginas: number; hojas: number; arboles: number; aguaLitros: number; co2Kg: number; colones: number; }
interface PlazoU { codigo: string; unidad: string; abiertos: number; vencidos: number; vencenHoy: number; proximos: number; enPlazo: number; sinFecha: number;
  escalados: number; mayorAtraso: number | null; diasEscalamiento: number; unidadId?: string | null; }
interface TramiteAbierto { documentoId: string; codigo: string; titulo: string | null; responsable: string; recibido: string; fechaLimite: string | null; dias: number | null; escalamiento: number; }
interface MesTendencia { mes: string; recibidos: number; atendidos: number; conLimite: number; enPlazo: number; pctEnPlazo: number | null; }
interface DetalleUnidad { unidad: string; habiles: boolean; tramites: TramiteAbierto[]; }
interface DatosTablero { meses: number; desde: string; hasta: string; indicadores: Indicador[]; porUnidad: UnidadG[]; cuellos: Cuello[]; porMes: Mes[]; papel: Papel; generado: string;
  plazosHoy?: PlazoU[]; }
type Tramo = 'vencidos' | 'porVencer' | 'enPlazo' | 'sinFecha';
type Serie = 'documentos' | 'firmas' | 'atendidos';

const ICONOS: Record<string, string> = { cumplimiento: 'timer', dias: 'clock', vencidos: 'triangle-alert', solicitudes: 'message-square-text', documentos: 'file-text',
  firmas: 'signature', expedientes: 'folder-open', uso: 'users' };
const MESES = ['ene', 'feb', 'mar', 'abr', 'may', 'jun', 'jul', 'ago', 'sep', 'oct', 'nov', 'dic'];
const TRAMOS: { clave: Tramo; nombre: string; icono: string }[] = [
  { clave: 'vencidos', nombre: 'Vencidos', icono: 'triangle-alert' }, { clave: 'porVencer', nombre: 'Vencen hoy o en 3 días', icono: 'timer' },
  { clave: 'enPlazo', nombre: 'En plazo', icono: 'circle-check' }, { clave: 'sinFecha', nombre: 'Sin fecha límite', icono: 'circle' }];
const SERIES: { clave: Serie; nombre: string }[] = [{ clave: 'documentos', nombre: 'Documentos registrados' }, { clave: 'firmas', nombre: 'Firmas digitales' }, { clave: 'atendidos', nombre: 'Trámites atendidos' }];

/**
 * Tablero de gestión para la gerencia: cumplimiento de plazos, cuellos de botella de los flujos, volumen por mes,
 * uso del sistema y ahorro de papel estimado. Cada indicador compara con el período anterior de igual duración.
 */
@Component({
  selector: 'app-tablero',
  imports: [Icono, RouterLink, FormsModule, DatePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Gerencia</div><h1>Tablero de gestión</h1>
        <p>Cómo se está atendiendo el trabajo documental: plazos por unidad, dónde se detienen las aprobaciones y cuánto papel se dejó de imprimir.</p></div>
      <div class="tg-periodo" role="group" aria-label="Período">
        @for (m of [3, 6, 12]; track m) { <button type="button" class="btn" [class.sec]="meses() !== m" [attr.aria-pressed]="meses() === m" (click)="cargar(m)">{{ m }} meses</button> }
      </div>
    </div>

    @if (t(); as x) {
      <div class="tg-kpis">
        @for (k of x.indicadores; track k.clave) {
          <div class="tarjeta tg-kpi">
            <span class="tg-kpi-etq"><app-icono [nombre]="icono(k.clave)" [tam]="15" />{{ k.etiqueta }}</span>
            <b>{{ valor(k) }}</b>
            @if (tendencia(k); as tn) {
              <span class="tg-tend" [class.bien]="tn.bien" [class.mal]="!tn.bien && tn.delta !== 0"><app-icono [nombre]="tn.delta === 0 ? 'arrow-right' : 'trending-up'" [tam]="13" [class.tg-baja]="tn.delta < 0" />{{ tn.texto }}</span>
            } @else { <span class="tg-tend">{{ k.clave === 'uso' ? 'del total de cuentas activas' : k.clave === 'vencidos' ? 'pendientes con fecha límite pasada' : 'sin período anterior' }}</span> }
          </div>
        }
      </div>

      <div class="tg-dos">
        <section class="tarjeta">
          <div class="tarjeta-cab tg-cab"><h2>{{ nombreSerie() }} por mes</h2>
            <div class="tg-chips" role="group" aria-label="Serie">
              @for (s of series; track s.clave) { <button type="button" [class.activo]="serie() === s.clave" [attr.aria-pressed]="serie() === s.clave" (click)="serie.set(s.clave)">{{ s.nombre }}</button> }
            </div></div>
          <div class="tg-barras" role="list" [attr.aria-label]="nombreSerie() + ' por mes'">
            @for (m of barras(); track m.mes) {
              <div class="tg-col" role="listitem" tabindex="0" [attr.aria-label]="m.largo + ': ' + m.valor">
                <span class="tg-val">{{ m.valor || '' }}</span><span class="tg-fill" [style.height.%]="m.alto"></span><span class="tg-mes">{{ m.corto }}</span>
                <span class="tg-tip" aria-hidden="true"><b>{{ m.largo }}</b>{{ m.documentos }} documentos · {{ m.firmas }} firmas<br />{{ m.atendidos }} atendidos · {{ m.vencidos }} vencidos</span>
              </div>
            }
          </div>
        </section>

        <section class="tarjeta tg-papel">
          <div class="tarjeta-cab"><h2><app-icono nombre="leaf" [tam]="18" />Cero papel</h2></div>
          <p class="tenue">{{ x.papel.documentosElectronicos }} documentos electrónicos en el período{{ x.papel.pctElectronicos !== null ? ' (' + x.papel.pctElectronicos + ' % del total)' : '' }}.</p>
          <dl>
            <div><dt>Hojas sin imprimir</dt><dd>{{ n(x.papel.hojas) }}</dd></div>
            <div><dt>Ahorro estimado</dt><dd>₡{{ n(x.papel.colones) }}</dd></div>
            <div><dt>Árboles</dt><dd>{{ x.papel.arboles }}</dd></div>
            <div><dt>Agua</dt><dd>{{ n(x.papel.aguaLitros) }} L</dd></div>
            <div><dt>CO₂ evitado</dt><dd>{{ x.papel.co2Kg }} kg</dd></div>
          </dl>
          <small class="tenue">Estimación con factores de referencia por hoja carta de 75 g/m²: 8 333 hojas por árbol, 10 L de agua, 4,6 g de CO₂ y ₡35 entre papel, tóner y manejo.</small>
        </section>
      </div>

      <section class="tarjeta">
        <div class="tarjeta-cab"><h2>Plazos por unidad, hoy</h2><small class="tenue">Trámites abiertos según su fecha límite, sin importar el período · primero las que tienen vencidos</small></div>
        @if (x.plazosHoy?.length) {
          <ul class="pz-leyenda" aria-label="Leyenda">
            @for (tr of tramos; track tr.clave) { <li><span class="pz-muestra" [attr.data-tramo]="tr.clave"></span><app-icono [nombre]="tr.icono" [tam]="13" />{{ tr.nombre }}</li> }
          </ul>
          <div class="tabla-envoltura"><table class="tabla pz-tabla">
            <thead><tr><th>Unidad</th><th style="min-width:16rem">Trámites abiertos</th><th class="num">Vencidos</th><th class="num">Escalados</th><th class="num">Mayor atraso</th><th class="num">Escala a los</th></tr></thead>
            <tbody>
              @for (p of x.plazosHoy; track p.codigo + p.unidad) {
                <tr>
                  <td>@if (p.unidadId) {
                        <button type="button" class="pz-unidad" [attr.aria-expanded]="abierta() === p.unidadId" (click)="verUnidad(p.unidadId)">
                          <app-icono [nombre]="abierta() === p.unidadId ? 'chevron-down' : 'chevron-right'" [tam]="14" /><b>{{ p.unidad }}</b></button>
                      } @else { <b>{{ p.unidad }}</b> } <small class="tenue mono">{{ p.codigo }}</small></td>
                  <td><div class="pz-fila" role="img" [attr.aria-label]="resumenPlazo(p)">
                    <span class="pz-barra" [style.width.%]="anchoPlazo(p)">
                      @for (tr of tramos; track tr.clave) { @if (cuenta(p, tr.clave)) { <span class="pz-seg" [attr.data-tramo]="tr.clave" [style.flex-grow]="cuenta(p, tr.clave)"></span> } }
                    </span><b>{{ p.abiertos }}</b>
                  </div>
                  <small class="pz-detalle" aria-hidden="true">@for (tr of tramos; track tr.clave; let primero = $first) { @if (cuenta(p, tr.clave)) { <span>{{ tr.nombre }}: {{ cuenta(p, tr.clave) }}{{ tr.clave === 'porVencer' && p.vencenHoy ? ' (hoy ' + p.vencenHoy + ')' : '' }}</span> } }</small></td>
                  <td class="num">@if (p.vencidos) { <span class="pastilla error"><app-icono nombre="triangle-alert" [tam]="12" />{{ p.vencidos }}</span> } @else { 0 }</td>
                  <td class="num">{{ p.vencidos ? p.escalados : '—' }}</td>
                  <td class="num">{{ p.mayorAtraso !== null ? p.mayorAtraso + (p.mayorAtraso === 1 ? ' día' : ' días') : '—' }}</td>
                  <td class="num">{{ p.diasEscalamiento ? p.diasEscalamiento + ' días' : 'No escala' }}</td>
                </tr>
                @if (abierta() === p.unidadId) {
                  <tr class="pz-det-fila"><td colspan="6">
                    @if (detalle(); as dt) {
                      <div class="barra pz-exportar">
                        <small class="tenue">Informe de la unidad, comparado con el período anterior:</small>
                        <select class="entrada compacta" [ngModel]="periodoInf()" (ngModelChange)="periodoInf.set($event)" aria-label="Período del informe">
                          <option value="semana">Últimos 7 días</option><option value="mes">Mes anterior</option><option value="trimestre">Trimestre anterior</option>
                        </select>
                        <button class="btn sec chico" type="button" (click)="exportar('xlsx')"><app-icono nombre="file-down" [tam]="14" />Excel</button>
                        <button class="btn sec chico" type="button" (click)="exportar('pdf')"><app-icono nombre="file-down" [tam]="14" />PDF</button>
                      </div>
                      <table class="tabla pz-det">
                        <caption class="sr">Trámites abiertos de {{ dt.unidad }}</caption>
                        <thead><tr><th>Documento</th><th>A cargo de</th><th>Recibido</th><th>Fecha límite</th><th class="num">{{ dt.habiles ? 'Días hábiles' : 'Días' }}</th><th>Escalado</th></tr></thead>
                        <tbody>
                          @for (t of dt.tramites; track t.documentoId + t.responsable + t.recibido) {
                            <tr>
                              <td><a class="mono" [routerLink]="['/documentos', t.documentoId]">{{ t.codigo }}</a>@if (t.titulo) { <small class="tenue"> · {{ t.titulo }}</small> }</td>
                              <td>{{ t.responsable }}</td><td>{{ corta(t.recibido) }}</td><td>{{ t.fechaLimite ? corta(t.fechaLimite) : 'Sin fecha' }}</td>
                              <td class="num">@if (t.dias === null) { — } @else if (t.dias < 0) { <span class="pastilla error">{{ -t.dias }} de atraso</span> } @else if (t.dias === 0) { <span class="pastilla aviso">Vence hoy</span> } @else { faltan {{ t.dias }} }</td>
                              <td>{{ t.escalamiento === 2 ? 'A la jefatura superior' : t.escalamiento === 1 ? 'A la jefatura' : '—' }}</td>
                            </tr>
                          } @empty { <tr><td colspan="6" class="tenue">No tiene trámites abiertos.</td></tr> }
                        </tbody>
                      </table>
                      <small class="tenue">El título se muestra solo si usted tiene acceso al documento.</small>
                    } @else if (errorDetalle()) { <p class="error-campo">{{ errorDetalle() }}</p> } @else { <p class="tenue">Cargando…</p> }
                  </td></tr>
                }
              }
            </tbody>
          </table></div>
          <small class="tenue">Los vencidos se avisan a la jefatura de la unidad al cumplir el plazo de escalamiento, y a la jefatura superior al doble. El plazo se ajusta por unidad en Parametrización.</small>
        } @else { <p class="tenue">No hay trámites abiertos en las unidades.</p> }
      </section>

      <section class="tarjeta">
        <div class="tarjeta-cab tg-cab"><div><h2>Atendidos en plazo, últimos 12 meses</h2><small class="tenue">Porcentaje de lo atendido con fecha límite que se atendió a tiempo, por mes de atención</small></div>
          <select class="entrada compacta" [ngModel]="unidadTendencia()" (ngModelChange)="verTendencia($event)" aria-label="Unidad de la tendencia">
            <option value="">Toda la institución</option>
            @for (u of unidadesTendencia(); track u.id) { <option [value]="u.id">{{ u.nombre }}</option> }
          </select></div>
        @if (meses12().length) {
          <div class="tg-barras tg-tendencia" role="list" aria-label="Porcentaje atendido en plazo por mes">
            @for (m of barrasTendencia(); track m.mes) {
              <div class="tg-col" role="listitem" tabindex="0" [attr.aria-label]="m.largo + ': ' + (m.pctEnPlazo === null ? 'sin atendidos con fecha límite' : m.pctEnPlazo + ' % en plazo, ' + m.enPlazo + ' de ' + m.conLimite)">
                <span class="tg-val">{{ m.pctEnPlazo === null ? '' : m.pctEnPlazo + '%' }}</span>
                @if (m.pctEnPlazo === null) { <span class="tg-vacio" aria-hidden="true"></span> } @else { <span class="tg-fill" [style.height.%]="m.alto"></span> }
                <span class="tg-mes">{{ m.corto }}</span>
                <span class="tg-tip" aria-hidden="true"><b>{{ m.largo }}</b>@if (m.pctEnPlazo !== null) { {{ m.enPlazo }} de {{ m.conLimite }} en plazo ({{ m.pctEnPlazo }} %)<br /> } @else { Sin atendidos con fecha límite<br /> }{{ m.recibidos }} recibidos · {{ m.atendidos }} atendidos</span>
              </div>
            }
          </div>
          <details class="tg-tabla-tend"><summary>Ver como tabla</summary>
            <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Mes</th><th class="num">Recibidos</th><th class="num">Atendidos</th><th class="num">En plazo</th><th class="num">%</th></tr></thead>
              <tbody>@for (m of barrasTendencia(); track m.mes) { <tr><td>{{ m.largo }}</td><td class="num">{{ m.recibidos }}</td><td class="num">{{ m.atendidos }}</td><td class="num">{{ m.enPlazo }} de {{ m.conLimite }}</td><td class="num">{{ m.pctEnPlazo === null ? '—' : m.pctEnPlazo + ' %' }}</td></tr> }</tbody></table></div>
          </details>
        } @else { <p class="tenue">Cargando…</p> }
      </section>

      <section class="tarjeta">
        <div class="tarjeta-cab"><div><h2>Satisfacción de la ciudadanía, últimos 6 meses</h2><small class="tenue">Encuesta breve que se ofrece en el portal al resolverse una solicitud o atenderse un documento</small></div></div>
        @if (satisfaccion(); as sa) {
          @if (sa.respuestas) {
            <div class="sat-resumen">
              <div class="sat-dato"><b>{{ sa.promedio }}</b><small>de 5 en promedio</small></div>
              <div class="sat-dato"><b>{{ sa.respuestas }}</b><small>{{ sa.respuestas === 1 ? 'opinión' : 'opiniones' }}</small></div>
              <div class="sat-dato"><b>{{ sa.pctResuelto === null ? '—' : sa.pctResuelto + ' %' }}</b><small>dijo que se resolvió lo que necesitaba</small></div>
            </div>
            <div class="sat-dist" role="list" aria-label="Opiniones por calificación">
              @for (p of [5, 4, 3, 2, 1]; track p) {
                <div class="sat-fila" role="listitem" [attr.aria-label]="p + ' estrellas: ' + sa.distribucion[p - 1]">
                  <span class="sat-et">{{ p }} ★</span><span class="sat-barra"><span [style.width.%]="(sa.distribucion[p - 1] / maxSat()) * 100"></span></span><span class="num">{{ sa.distribucion[p - 1] }}</span>
                </div>
              }
            </div>
            @if (sa.comentarios.length) {
              <h3 class="sat-sub">Comentarios recientes</h3>
              <ul class="sat-coment">
                @for (c of sa.comentarios; track $index) { <li><span class="sat-p">{{ c.puntaje }} ★</span> «{{ c.comentario }}» <small class="tenue">{{ c.creadoEn | date: 'dd/MM/yyyy' }}@if (c.unidad) { · {{ c.unidad }} }</small></li> }
              </ul>
            }
          } @else { <p class="tenue">Todavía no hay opiniones en el período.</p> }
        } @else { <p class="tenue">Cargando…</p> }
      </section>

      <section class="tarjeta">
        <div class="tarjeta-cab"><div><h2>Mapa de vencimientos</h2><small class="tenue">Trámites abiertos por semana de vencimiento · las semanas pasadas son atrasos</small></div></div>
        @if (mapa(); as mp) {
          @if (mp.filas.length) {
            <div class="tabla-envoltura"><table class="tabla mapa-calor">
              <caption class="sr-solo">Trámites abiertos por unidad y semana de vencimiento</caption>
              <thead><tr><th>Unidad</th><th class="num" title="Vencieron antes de la primera semana mostrada">Antes</th>
                @for (s of mp.semanas; track s.inicio) { <th class="num" [class.mc-pasada]="s.pasada" [class.mc-hoy]="s.actual">{{ s.actual ? 'Esta sem.' : s.etiqueta }}</th> }
                <th class="num">Vencidos</th></tr></thead>
              <tbody>
                @for (f of mp.filas; track f.unidadId) {
                  <tr>
                    <th scope="row">{{ f.unidad }}</th>
                    <td class="num mc-celda" [style.background]="colorCalor(f.anteriores, mp.maximo)" [class.mc-oscura]="oscura(f.anteriores, mp.maximo)"
                        [attr.title]="f.unidad + ': ' + f.anteriores + ' vencidos hace más de 8 semanas'">{{ f.anteriores || '' }}</td>
                    @for (n of f.celdas; track $index) {
                      <td class="num mc-celda" [class.mc-hoy]="mp.semanas[$index].actual" [style.background]="colorCalor(n, mp.maximo)" [class.mc-oscura]="oscura(n, mp.maximo)"
                          [attr.title]="f.unidad + ' · semana del ' + mp.semanas[$index].etiqueta + ': ' + n + (mp.semanas[$index].pasada ? ' vencidos sin atender' : ' por vencer')">{{ n || '' }}</td>
                    }
                    <td class="num">@if (f.vencidos) { <span class="pastilla error">{{ f.vencidos }}</span> } @else { 0 }</td>
                  </tr>
                }
              </tbody>
            </table></div>
            <p class="pequeno tenue mc-leyenda"><span class="mc-muestra" [style.background]="colorCalor(1, 4)"></span>pocos
              <span class="mc-muestra" [style.background]="colorCalor(4, 4)"></span>muchos · el número es la cantidad de trámites; pase el cursor para ver el detalle.</p>
          } @else { <p class="tenue">No hay trámites abiertos con fecha límite.</p> }
        } @else { <p class="tenue">Cargando…</p> }
      </section>

      <section class="tarjeta">
        <div class="tarjeta-cab"><div><h2>Tiempos por etapa</h2><small class="tenue">Días corridos promedio (mediana entre paréntesis) de los trámites distribuidos en el período · se marca la etapa más lenta de cada unidad</small></div>
          <label class="campo-linea">Tipo documental
            <select [ngModel]="tipoEtapas()" (ngModelChange)="verEtapas($event)"><option value="">Todos</option>
              @for (c of tipos(); track c.codigo) { <option [value]="c.codigo">{{ c.nombre }}</option> }</select></label></div>
        @if (etapas(); as e) {
          @if (e.general.tramites) {
            <div class="tabla-envoltura"><table class="tabla">
              <thead><tr><th>Unidad</th><th class="num">Trámites</th>@for (n of e.nombres; track n) { <th class="num">{{ n }}</th> }</tr></thead>
              <tbody>
                @for (u of [e.general].concat(e.porUnidad); track u.unidad; let primera = $first) {
                  <tr [class.fila-total]="primera">
                    <th scope="row">{{ u.unidad }}</th><td class="num">{{ u.tramites }}</td>
                    @for (m of u.etapas; track m.etapa) {
                      <td class="num" [class.et-cuello]="u.cuello === m.etapa">
                        @if (m.promedio !== null) { <b>{{ m.promedio }}</b> <small class="tenue">({{ m.mediana }})</small>
                          @if (u.cuello === m.etapa) { <span class="sr-solo"> (etapa más lenta)</span> } } @else { <span class="tenue">—</span> }
                      </td>
                    }
                  </tr>
                }
              </tbody>
            </table></div>
          } @else { <p class="tenue">No hubo trámites distribuidos en el período.</p> }
          @if (e.redaccion.tramites) {
            <h3 class="sat-sub">Producción documental ({{ e.redaccion.tramites }} documentos emitidos)</h3>
            <div class="et-red">
              @for (m of e.redaccion.etapas; track m.etapa) {
                <div class="sat-dato" [class.et-cuello]="e.redaccion.cuello === m.etapa"><b>{{ m.promedio ?? '—' }}</b><small>{{ m.etapa }} · días promedio</small></div>
              }
            </div>
          }
        } @else { <p class="tenue">Cargando…</p> }
      </section>

      @if (servicios(); as sv) {
        <section class="tarjeta">
          <div class="tarjeta-cab"><div><h2>Estado de los servicios</h2><small class="tenue">Lo que necesita el sistema para que los avisos lleguen y los archivos entren revisados</small></div></div>
          <div class="sv-grid">
            <div class="sv-item">
              <h3><app-icono nombre="mail" [tam]="16" />Correo
                @if (!sv.correo.configurado) { <span class="pastilla error">Sin configurar</span> }
                @else if (sv.correo.ultimaPrueba; as p) { <span class="pastilla" [class.ok]="p.ok" [class.error]="!p.ok">{{ p.ok ? 'Funciona' : 'Falla' }}</span> }
                @else { <span class="pastilla">Sin probar</span> }</h3>
              <p class="pequeno">Últimas 24 h: <b>{{ sv.correo.enviados24h }}</b> enviados · <b [class.texto-error]="sv.correo.errores24h">{{ sv.correo.errores24h }}</b> con error · {{ sv.correo.pendientes }} en cola</p>
              @if (sv.correo.ultimaPrueba; as p) { <p class="pequeno tenue">Última prueba {{ p.revisadoEn | date: 'dd/MM/yyyy HH:mm' }}: {{ p.detalle }}</p> }
              @if (sv.correo.ultimoError) { <p class="pequeno tenue">Último error ({{ sv.correo.ultimoErrorEn | date: 'dd/MM HH:mm' }}): {{ sv.correo.ultimoError }}</p> }
              <p class="pequeno tenue">{{ sv.correo.buzonPrueba ? 'Prueba diaria a ' + sv.correo.buzonPrueba + '.' : 'Sin prueba diaria: indique un buzón en Parámetros › Notificaciones.' }}</p>
              @if (puedeProbar) { <button class="btn sec chico" type="button" (click)="probar('correo')" [disabled]="probando()"><app-icono nombre="send" [tam]="14" />Enviar prueba ahora</button> }
            </div>
            <div class="sv-item">
              <h3><app-icono nombre="shield-check" [tam]="16" />Antivirus
                @if (!sv.antivirus.configurado) { <span class="pastilla aviso">Sin configurar</span> }
                @else if (sv.antivirus.ultimaPrueba; as p) { <span class="pastilla" [class.ok]="p.ok" [class.error]="!p.ok">{{ p.ok ? 'Activo' : 'No responde' }}</span> }
                @else { <span class="pastilla">Sin probar</span> }</h3>
              <p class="pequeno">{{ sv.antivirus.obligatorio ? 'Obligatorio: si no responde, no se acepta ningún archivo.' : 'Si no responde, los archivos se aceptan sin analizar y queda registrado.' }}</p>
              <p class="pequeno">Archivos bloqueados en 30 días: <b [class.texto-error]="sv.antivirus.bloqueados30d">{{ sv.antivirus.bloqueados30d }}</b></p>
              @if (sv.antivirus.ultimaPrueba; as p) { <p class="pequeno tenue">Revisado {{ p.revisadoEn | date: 'dd/MM/yyyy HH:mm' }}: {{ p.detalle }}</p> }
              @if (puedeProbar && sv.antivirus.configurado) { <button class="btn sec chico" type="button" (click)="probar('antivirus')" [disabled]="probando()"><app-icono nombre="refresh-cw" [tam]="14" />Revisar ahora</button> }
            </div>
            @if (sv.sistema; as si) {
              <div class="sv-item">
                <h3><app-icono nombre="activity" [tam]="16" />Este sistema (SGDI)
                  @if (si.ultimaRevision; as p) { <span class="pastilla" [class.ok]="p.ok" [class.error]="!p.ok">{{ p.ok ? 'En orden' : 'Con problemas' }}</span> }
                  @else { <span class="pastilla">Sin revisar</span> }</h3>
                <p class="pequeno">Cada 10 minutos se revisan los errores, la lentitud, la base de datos y el disco. Si algo falla, avisamos en la campana.</p>
                @if (si.ultimaRevision; as p) { <p class="pequeno tenue">Revisado {{ p.revisadoEn | date: 'dd/MM/yyyy HH:mm' }}: {{ p.detalle }}</p> }
                @if (si.arranque) { <p class="pequeno tenue">{{ si.arranque }}</p> }
                <p class="pequeno"><b>Prueba de restauración</b> (mensual):
                  @if (si.restauracion; as r) {
                    <span class="pastilla" [class.ok]="r.ok" [class.error]="!r.ok">{{ r.ok ? 'Correcta' : 'Con problemas' }}</span>
                    {{ r.revisadoEn | date: 'dd/MM/yyyy' }}
                  } @else { todavía no se ha probado restaurar un respaldo. }
                </p>
                @if (si.restauracion; as r) { <p class="pequeno tenue">{{ r.detalle }}</p> }
                @if (si.actaRestauracion) {
                  <button class="btn sec chico" type="button" (click)="actaRestauracion(si.actaRestauracion!)"><app-icono nombre="file-text" [tam]="14" />Acta de la prueba</button>
                }
              </div>
            }
            @if (sv.rubrica?.configurado) {
              <div class="sv-item">
                <h3><app-icono nombre="pen-line" [tam]="16" />Firma con RÚBRICA
                  @if (sv.rubrica!.ultimaPrueba; as p) { <span class="pastilla" [class.ok]="p.ok" [class.error]="!p.ok">{{ p.ok ? 'En línea' : 'No responde' }}</span> }
                  @else { <span class="pastilla">Sin revisar</span> }</h3>
                <p class="pequeno">Se revisa cada 30 minutos. Si deja de responder o se vuelve a publicar, avisamos en la campana para probar una firma.</p>
                @if (sv.rubrica!.version) { <p class="pequeno">Versión publicada: <span class="mono">{{ sv.rubrica!.version }}</span></p> }
                @if (sv.rubrica!.ultimaPrueba; as p) { <p class="pequeno tenue">Revisado {{ p.revisadoEn | date: 'dd/MM/yyyy HH:mm' }}: {{ p.detalle }}</p> }
                @if (puedeProbar) { <button class="btn sec chico" type="button" (click)="probar('rubrica')" [disabled]="probando()"><app-icono nombre="refresh-cw" [tam]="14" />Revisar ahora</button> }
              </div>
            }
            @if (sv.mensajeria; as m) {
              <div class="sv-item">
                <h3><app-icono nombre="message-square-quote" [tam]="16" />Avisos SMS / WhatsApp
                  @if (m.canales.length) { <span class="pastilla ok">{{ m.canales.length === 2 ? 'SMS y WhatsApp' : m.canales[0] === 'sms' ? 'SMS' : 'WhatsApp' }}</span> }
                  @else { <span class="pastilla">Desactivados</span> }</h3>
                <p class="pequeno">{{ m.canales.length ? 'La ciudadanía puede elegir recibir avisos también por mensaje.' : 'Solo se avisa por correo. Se activan configurando un proveedor de mensajería en el servidor.' }}</p>
                @if (m.canales.length || m.enviados30d || m.fallidos30d) {
                  <p class="pequeno">En 30 días: <b>{{ m.enviados30d }}</b> enviados · <b [class.texto-error]="m.fallidos30d">{{ m.fallidos30d }}</b> fallidos</p>
                }
              </div>
            }
          </div>
        </section>
      }

      <section class="tarjeta">
        <div class="tarjeta-cab"><h2>Cumplimiento de plazos por unidad</h2><small class="tenue">Trámites recibidos por distribución en el período · primero las que tienen vencidos</small></div>
        @if (x.porUnidad.length) {
          <div class="tabla-envoltura"><table class="tabla">
            <thead><tr><th>Unidad</th><th class="num">Recibidos</th><th class="num">Atendidos</th><th class="num">Pendientes</th><th class="num">Vencidos</th><th style="min-width:12rem">En plazo</th><th class="num">Días promedio</th></tr></thead>
            <tbody>
              @for (u of x.porUnidad; track u.codigo) {
                <tr>
                  <td><b>{{ u.unidad }}</b> <small class="tenue mono">{{ u.codigo }}</small></td>
                  <td class="num">{{ u.recibidos }}</td><td class="num">{{ u.atendidos }}</td><td class="num">{{ u.pendientes }}</td>
                  <td class="num">@if (u.vencidos) { <span class="pastilla error"><app-icono nombre="triangle-alert" [tam]="12" />{{ u.vencidos }}</span> } @else { 0 }</td>
                  <td>@if (u.enPlazoPct !== null) { <span class="tg-medidor"><span class="tg-pista"><span [style.width.%]="u.enPlazoPct" [class.bajo]="u.enPlazoPct < 70"></span></span><b>{{ u.enPlazoPct }} %</b></span> }
                      @else { <span class="tenue">sin trámites con plazo atendidos</span> }</td>
                  <td class="num">{{ u.diasPromedio ?? '—' }}</td>
                </tr>
              }
            </tbody>
          </table></div>
        } @else { <p class="tenue">No hubo trámites distribuidos en el período.</p> }
      </section>

      <section class="tarjeta">
        <div class="tarjeta-cab"><h2>Cuellos de botella en las aprobaciones</h2><small class="tenue">Pasos de los flujos con más tareas vencidas y mayor tiempo de atención</small></div>
        @if (x.cuellos.length) {
          <div class="tabla-envoltura"><table class="tabla">
            <thead><tr><th>Flujo</th><th>Paso</th><th class="num">Atendidas</th><th class="num">Pendientes</th><th class="num">Vencidas</th><th style="min-width:12rem">Tiempo promedio</th><th class="num">Espera máxima</th></tr></thead>
            <tbody>
              @for (c of x.cuellos; track c.flujo + c.paso) {
                <tr>
                  <td>{{ c.flujo }}</td><td><b>{{ c.paso }}</b></td><td class="num">{{ c.atendidas }}</td><td class="num">{{ c.pendientes }}</td>
                  <td class="num">@if (c.vencidas) { <span class="pastilla error">{{ c.vencidas }}</span> } @else { 0 }</td>
                  <td>@if (c.horasPromedio !== null) { <span class="tg-medidor"><span class="tg-pista"><span [style.width.%]="anchoHoras(c.horasPromedio)"></span></span><b>{{ duracion(c.horasPromedio) }}</b></span> } @else { <span class="tenue">—</span> }</td>
                  <td class="num">{{ c.horasMaximo !== null ? duracion(c.horasMaximo) : '—' }}</td>
                </tr>
              }
            </tbody>
          </table></div>
        } @else { <p class="tenue">No hay flujos de aprobación con actividad en el período.</p> }
      </section>
      <p class="tenue tg-pie">Del {{ fecha(x.desde) }} al {{ fecha(x.hasta) }}. Solo conteos y tiempos: el tablero no muestra títulos ni contenido de documentos.</p>
    } @else if (error()) {
      <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div>
    } @else {
      <div class="tg-kpis" aria-hidden="true">@for (i of [1, 2, 3, 4]; track i) { <div class="tarjeta tg-kpi tg-cargando"></div> }</div>
    }
  `,
})
export class Tablero {
  private readonly http = inject(HttpClient);
  protected readonly t = signal<DatosTablero | null>(null);
  protected readonly meses = signal(6);
  protected readonly serie = signal<Serie>('documentos');
  protected readonly error = signal('');
  protected readonly series = SERIES;
  protected readonly tramos = TRAMOS;
  protected readonly abierta = signal<string | null>(null);
  protected readonly detalle = signal<DetalleUnidad | null>(null);
  protected readonly errorDetalle = signal('');
  private readonly maxAbiertos = computed(() => Math.max(1, ...(this.t()?.plazosHoy ?? []).map((p) => p.abiertos)));

  protected readonly nombreSerie = computed(() => SERIES.find((s) => s.clave === this.serie())!.nombre);
  protected readonly barras = computed(() => {
    const m = this.t()?.porMes ?? [];
    const s = this.serie();
    const max = Math.max(1, ...m.map((x) => x[s]));
    return m.map((x) => {
      const [a, mm] = x.mes.split('-').map(Number);
      return { ...x, valor: x[s], alto: x[s] ? Math.max(3, (x[s] / max) * 100) : 0, corto: MESES[mm! - 1], largo: `${MESES[mm! - 1]} ${a}` };
    });
  });
  private readonly maxHoras = computed(() => Math.max(1, ...(this.t()?.cuellos ?? []).map((c) => c.horasPromedio ?? 0)));

  constructor() {
    void this.cargar(6); void this.verTendencia('');
    firstValueFrom(this.http.get<Satisfaccion>('/api/tablero/gestion/satisfaccion')).then((r) => this.satisfaccion.set(r), () => undefined);
    firstValueFrom(this.http.get<Mapa>('/api/tablero/gestion/mapa-vencimientos')).then((r) => this.mapa.set(r), () => undefined);
    void this.verEtapas('');
    this.catalogos.lista('tipo_documental').then((t) => this.tipos.set(t), () => undefined);
    if (this.sesion.tiene('parametros.ver')) void this.cargarServicios();
  }

  private readonly sesion = inject(SesionService);
  private readonly catalogos = inject(CatalogosService);
  private readonly avisos = inject(NotificacionesService);
  protected readonly mapa = signal<Mapa | null>(null);
  protected readonly etapas = signal<Etapas | null>(null);
  protected readonly tipoEtapas = signal('');
  protected readonly tipos = signal<{ codigo: string; nombre: string }[]>([]);
  protected readonly servicios = signal<Servicios | null>(null);
  protected readonly probando = signal(false);
  protected readonly puedeProbar = this.sesion.tiene('parametros.gestionar');

  protected async verEtapas(tipo: string): Promise<void> {
    this.tipoEtapas.set(tipo);
    const q = tipo ? `?meses=${this.meses()}&tipo=${encodeURIComponent(tipo)}` : `?meses=${this.meses()}`;
    try { this.etapas.set(await firstValueFrom(this.http.get<Etapas>('/api/tablero/gestion/etapas' + q))); } catch { this.etapas.set(null); }
  }

  private async cargarServicios(): Promise<void> {
    try { this.servicios.set(await firstValueFrom(this.http.get<Servicios>('/api/estado-servicios'))); } catch { /* sin permiso o sin servicio */ }
  }

  protected async actaRestauracion(id: number): Promise<void> {
    try {
      const pdf = await firstValueFrom(this.http.get(`/api/respaldos/restauraciones/${id}/acta`, { responseType: 'blob' }));
      const url = URL.createObjectURL(pdf);
      const a = document.createElement('a');
      a.href = url; a.download = `acta-prueba-restauracion-${id}.pdf`; a.click();
      setTimeout(() => URL.revokeObjectURL(url), 10_000);
    } catch (e) {
      this.avisos.error(mensajeError(e, 'No se pudo descargar el acta.'));
    }
  }

  protected async probar(servicio: 'correo' | 'antivirus' | 'rubrica'): Promise<void> {
    this.probando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ ok: boolean; detalle: string | null }>(`/api/estado-servicios/${servicio}/probar`, {}));
      if (r.ok) this.avisos.ok(r.detalle ?? 'Prueba correcta.'); else this.avisos.error(r.detalle ?? 'La prueba falló.');
      await this.cargarServicios();
    } catch (e) {
      this.avisos.error(mensajeError(e, 'No se pudo hacer la prueba.'));
    } finally {
      this.probando.set(false);
    }
  }

  /** Escala secuencial de un solo tono (azul institucional): de casi blanco a oscuro según la cantidad. */
  protected colorCalor(n: number, max: number): string {
    if (!n) return 'transparent';
    const t = Math.min(1, n / Math.max(1, max));
    const l = 94 - t * 62;
    return `hsl(222 62% ${l}%)`;
  }

  protected oscura(n: number, max: number): boolean {
    return !!n && n / Math.max(1, max) > 0.5;
  }

  protected readonly satisfaccion = signal<Satisfaccion | null>(null);
  protected readonly maxSat = computed(() => Math.max(1, ...(this.satisfaccion()?.distribucion ?? [])));

  protected readonly meses12 = signal<MesTendencia[]>([]);
  protected readonly unidadTendencia = signal('');
  /** Unidades que aparecen en el tablero (con trámites en el período o abiertos hoy). */
  protected readonly unidadesTendencia = computed(() => {
    const m = new Map<string, string>();
    for (const u of this.t()?.porUnidad ?? []) if (u.unidadId) m.set(u.unidadId, u.unidad);
    for (const p of this.t()?.plazosHoy ?? []) if (p.unidadId) m.set(p.unidadId, p.unidad);
    return [...m].map(([id, nombre]) => ({ id, nombre })).sort((a, b) => a.nombre.localeCompare(b.nombre, 'es'));
  });
  protected readonly barrasTendencia = computed(() => this.meses12().map((x) => {
    const [a, mm] = x.mes.split('-').map(Number);
    return { ...x, alto: x.pctEnPlazo === null ? 0 : Math.max(3, x.pctEnPlazo), corto: MESES[mm! - 1], largo: `${MESES[mm! - 1]} ${a}` };
  }));

  protected async verTendencia(unidad: string): Promise<void> {
    this.unidadTendencia.set(unidad);
    try {
      const r = await firstValueFrom(this.http.get<MesTendencia[]>('/api/tablero/gestion/tendencia' + (unidad ? `?unidadId=${unidad}` : '')));
      if (this.unidadTendencia() === unidad) this.meses12.set(r);
    } catch (e) { this.error.set(mensajeError(e)); }
  }

  protected async cargar(m: number): Promise<void> {
    this.meses.set(m);
    this.error.set('');
    if (this.etapas()) void this.verEtapas(this.tipoEtapas());
    try { this.t.set(await firstValueFrom(this.http.get<DatosTablero>(`/api/tablero/gestion?meses=${m}`))); }
    catch (e) { this.error.set(mensajeError(e)); }
  }

  protected icono(c: string): string { return ICONOS[c] ?? 'chart-column'; }
  protected n(v: number): string { return Math.round(v).toLocaleString('es-CR'); }
  protected valor(k: Indicador): string {
    if (k.valor === null) return '—';
    return k.unidad === '%' ? `${k.valor} %` : k.unidad === 'días' ? `${k.valor.toLocaleString('es-CR')} d` : this.n(k.valor);
  }
  /** Cambio contra el período anterior; «bien» según si subir es bueno para el indicador. */
  protected tendencia(k: Indicador): { delta: number; bien: boolean; texto: string } | null {
    if (k.valor === null || k.anterior === null) return null;
    const delta = k.valor - k.anterior;
    const bien = delta === 0 ? true : (delta > 0) === k.mayorEsMejor;
    const abs = Math.abs(delta);
    const cuanto = k.unidad === '%' ? `${abs} pts` : k.unidad === 'días' ? `${abs.toFixed(1)} d` : k.anterior ? `${Math.round((abs / k.anterior) * 100)} %` : this.n(abs);
    return { delta, bien, texto: delta === 0 ? 'igual que el período anterior' : `${delta > 0 ? '+' : '−'}${cuanto} vs. período anterior` };
  }
  protected readonly periodoInf = signal<'semana' | 'mes' | 'trimestre'>('mes');
  protected async exportar(formato: 'xlsx' | 'pdf'): Promise<void> {
    const id = this.abierta();
    if (!id) return;
    try { await bajarArchivo(this.http, `/api/tablero/gestion/unidades/${id}/informe?periodo=${this.periodoInf()}&formato=${formato === 'xlsx' ? 'csv&hoja=xlsx' : formato}`, `informe.${formato}`); }
    catch (e) { this.errorDetalle.set(mensajeError(e)); }
  }

  /** Abre (o cierra) el detalle de los trámites abiertos de una unidad. */
  protected async verUnidad(id: string): Promise<void> {
    if (this.abierta() === id) { this.abierta.set(null); return; }
    this.abierta.set(id); this.detalle.set(null); this.errorDetalle.set('');
    try {
      const d = await firstValueFrom(this.http.get<DetalleUnidad>(`/api/tablero/gestion/unidades/${id}/abiertos`));
      if (this.abierta() === id) this.detalle.set(d);
    } catch (e) { this.errorDetalle.set(mensajeError(e)); }
  }
  protected corta(f: string): string {
    const d = f.length === 10 ? new Date(`${f}T12:00:00`) : new Date(f);
    return d.toLocaleDateString('es-CR', { day: '2-digit', month: '2-digit', year: 'numeric' });
  }
  /** Largo de la barra según cuántos trámites abiertos tiene la unidad (misma escala para todas). */
  protected anchoPlazo(p: PlazoU): number { return Math.max(4, (p.abiertos / this.maxAbiertos()) * 100); }
  protected resumenPlazo(p: PlazoU): string {
    return `${p.unidad}: ${p.abiertos} abiertos; ` + TRAMOS.filter((t) => this.cuenta(p, t.clave)).map((t) => `${t.nombre.toLowerCase()} ${this.cuenta(p, t.clave)}`).join(', ')
      + (p.vencenHoy ? `; vencen hoy ${p.vencenHoy}` : '');
  }
  protected cuenta(p: PlazoU, t: Tramo): number { return t === 'porVencer' ? p.vencenHoy + p.proximos : p[t]; }
  protected anchoHoras(h: number): number { return Math.max(3, (h / this.maxHoras()) * 100); }
  protected duracion(h: number): string { return h < 24 ? `${h.toLocaleString('es-CR')} h` : `${(h / 24).toLocaleString('es-CR', { maximumFractionDigits: 1 })} días`; }
  protected fecha(iso: string): string { return new Date(iso).toLocaleDateString('es-CR', { day: 'numeric', month: 'long', year: 'numeric' }); }
}
