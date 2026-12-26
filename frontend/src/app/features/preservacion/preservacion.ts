import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { preguntar } from '@shared/pregunta';
import { descargarProtegido } from '@core/documentos';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe, HacePipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Pestanas } from '@shared/pestanas';

interface Verificacion { id: string; origen: 'Programada' | 'Manual'; iniciadaEn: string; terminadaEn: string | null; revisadas: number; integras: number; alteradas: number; formatosIdentificados: number; bytes: number; }
interface Resumen {
  total: number; bytes: number; alDia: number; nuncaVerificadas: number; alteradas: number; fallosAbiertos: number; ultima: Verificacion | null; cicloDias: number;
  activa: boolean; hora: number; riesgos: Record<string, number>; institucion: string;
}
interface Fallo {
  id: string; documentoId: string; codigoDocumento: string; numero: number; titulo: string | null; huellaRegistrada: string; huellaCalculada: string | null; detalle: string;
  detectadoEn: string; atendidoEn: string | null; atendidoPor: string | null; resolucion: string | null;
}
interface Formato { puid: string | null; nombre: string; version: string | null; riesgo: string; archivos: number; bytes: number; destino: string | null; accion: string | null; }
interface FilaPlan {
  documentoId: string; codigo: string; titulo: string; version: number; archivo: string; puid: string | null; formato: string | null; riesgo: string; fase: string;
  expediente: string | null; destino: string | null; accion: string | null; prioridad: 'Alta' | 'Media' | 'Baja';
}
interface Candidato { id: string; codigo: string; titulo: string; serie: string | null; documentos: number; cerradoEn: string | null; bloqueoLegal: boolean; }
interface Entrega {
  id: string; codigo: string; institucion: string; descripcion: string | null; estado: 'Preparada' | 'Entregada' | 'Aceptada' | 'Rechazada'; documentos: number; archivos: number;
  bytes: number; huellaPaquete: string; tamanoPaquete: number; generadoEn: string; creadoPor: string | null; entregadoEn: string | null; medioEntrega: string | null;
  oficioRemision: string | null; entregadoPor: string | null; respuestaEn: string | null; recibidoPor: string | null; numeroRecibo: string | null; observaciones: string | null;
  expedientes: string[];
}

const RIESGO: Record<string, { texto: string; clase: string }> = {
  Preferente: { texto: 'Preferente', clase: 'ok' }, Aceptable: { texto: 'Aceptable', clase: 'info' }, EnRiesgo: { texto: 'En riesgo', clase: 'error' },
  Desconocido: { texto: 'Desconocido', clase: 'aviso' }, SinIdentificar: { texto: 'Sin identificar aún', clase: '' },
};
const ESTADO: Record<Entrega['estado'], string> = { Preparada: 'aviso', Entregada: 'info', Aceptada: 'ok', Rechazada: 'error' };

/**
 * Preservación digital: verificación de integridad (periódica y a pedido) con sus fallos, formatos identificados (PRONOM)
 * con su riesgo y el plan de migración, y entregas al Archivo Nacional con su paquete BagIt/METS/PREMIS.
 */
@Component({
  selector: 'app-preservacion',
  imports: [FormsModule, RouterLink, Icono, Vacio, FechaPipe, HacePipe, Pestanas],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .kpis { display: grid; grid-template-columns: repeat(auto-fit, minmax(170px, 1fr)); gap: 12px; margin-bottom: 1rem; }
    .kpi { padding: .9rem 1rem; border: 1px solid var(--borde-suave); border-radius: var(--r-md); background: var(--blanco); }
    .kpi b { display: block; font-size: 1.45rem; line-height: 1.2; font-variant-numeric: tabular-nums; }
    .kpi span { font-size: .78rem; color: var(--texto-suave); }
    .kpi.mal b { color: var(--rojo, #b42318); }
    .barra { height: 8px; border-radius: 99px; background: var(--sup-2); overflow: hidden; margin-top: .45rem; }
    .barra i { display: block; height: 100%; background: var(--azul); border-radius: inherit; }
    .huella { font-family: var(--mono); font-size: .7rem; word-break: break-all; color: var(--texto-suave); }
    .candidatos { max-height: 320px; overflow: auto; border: 1px solid var(--borde-suave); border-radius: var(--r-md); }
    .candidatos label { display: flex; gap: 10px; align-items: flex-start; padding: .55rem .75rem; border-bottom: 1px solid var(--borde-suave); cursor: pointer; }
    .candidatos label:last-child { border-bottom: 0; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Gestión de archivo</div><h1>Preservación digital</h1>
        <p>Verifique que ningún archivo haya cambiado, conozca sus formatos y su riesgo de obsolescencia, y transfiera lo de conservación permanente al {{ resumen()?.institucion ?? 'Archivo Nacional' }} en paquetes BagIt con METS y PREMIS.</p></div>
    </div>

    <div class="pestanas" appPestanas="panel-preservacion" aria-label="Secciones de preservación" style="margin-bottom:1rem">
      <button type="button" role="tab" [attr.aria-selected]="pestana() === 'integridad'" (click)="ir('integridad')"><app-icono nombre="fingerprint" [tam]="16" />Integridad
        @if (resumen()?.fallosAbiertos) { <span class="contador" style="background:var(--rojo,#b42318)">{{ resumen()!.fallosAbiertos }}</span> }</button>
      <button type="button" role="tab" [attr.aria-selected]="pestana() === 'formatos'" (click)="ir('formatos')"><app-icono nombre="file-text" [tam]="16" />Formatos y migración</button>
      <button type="button" role="tab" [attr.aria-selected]="pestana() === 'entregas'" (click)="ir('entregas')"><app-icono nombre="landmark" [tam]="16" />Entregas al {{ resumen()?.institucion ?? 'Archivo Nacional' }}</button>
    </div>

    <div id="panel-preservacion">
    @if (pestana() === 'integridad') {
      @if (resumen(); as r) {
        <div class="kpis">
          <div class="kpi"><span>Archivos vigentes</span><b>{{ r.total }}</b><span>{{ tamano(r.bytes) }}</span></div>
          <div class="kpi"><span>Verificados en el ciclo ({{ r.cicloDias }} días)</span><b>{{ porcentaje(r.alDia, r.total) }} %</b>
            <div class="barra" role="img" [attr.aria-label]="porcentaje(r.alDia, r.total) + ' % verificado'"><i [style.width.%]="porcentaje(r.alDia, r.total)"></i></div></div>
          <div class="kpi"><span>Nunca verificados</span><b>{{ r.nuncaVerificadas }}</b><span>Se verifican primero</span></div>
          <div class="kpi" [class.mal]="r.fallosAbiertos > 0"><span>Fallos abiertos</span><b>{{ r.fallosAbiertos }}</b><span>{{ r.fallosAbiertos ? 'Requieren atención' : 'Todo íntegro' }}</span></div>
        </div>
        <section class="tarjeta" style="margin-bottom:1rem">
          <div class="fila-entre">
            <div><h2 class="h-sec">Verificación periódica</h2>
              <p class="pequeno tenue">@if (r.activa) { Cada día a las {{ r.hora }}:00 se descifra y se comprueba la huella SHA-256 de una parte del acervo; todo se revisa al menos una vez cada {{ r.cicloDias }} días. } @else { Desactivada en Parametrización › Preservación digital. }
                @if (r.ultima; as u) { Última pasada: {{ u.iniciadaEn | hace }} ({{ u.revisadas }} archivos). }</p></div>
            <button class="btn" type="button" (click)="verificar()" [disabled]="verificando()"><app-icono nombre="refresh-cw" [tam]="16" />{{ verificando() ? 'Verificando…' : 'Verificar ahora (200)' }}</button>
          </div>
        </section>
      }
      <section class="tarjeta" style="margin-bottom:1rem">
        <div class="fila-entre"><h2 class="h-sec">Fallos de integridad</h2>
          <label class="interruptor"><input type="checkbox" [ngModel]="todosFallos()" (ngModelChange)="todosFallos.set($event); cargarFallos()" /><span>Incluir atendidos</span></label></div>
        <div class="tabla-envoltura"><table class="tabla apilable">
          <thead><tr><th>Documento</th><th>Detalle</th><th>Detectado</th><th><span class="sr">Acciones</span></th></tr></thead>
          <tbody>
            @for (f of fallos(); track f.id) {
              <tr><td data-etiqueta="Documento"><a [routerLink]="['/documentos', f.documentoId]" class="mono">{{ f.codigoDocumento }}</a> v{{ f.numero }}<br /><small class="tenue">{{ f.titulo }}</small></td>
                <td data-etiqueta="Detalle">{{ f.detalle }}<br /><span class="huella">Registrada {{ f.huellaRegistrada }}@if (f.huellaCalculada) { · calculada {{ f.huellaCalculada }} }</span>
                  @if (f.atendidoEn) { <br /><small><span class="pastilla ok">Atendido</span> {{ f.resolucion }} — {{ f.atendidoPor }}, {{ f.atendidoEn | fecha }}</small> }</td>
                <td data-etiqueta="Detectado" class="pequeno">{{ f.detectadoEn | fecha }}</td>
                <td>@if (!f.atendidoEn) { <button class="btn sec chico" type="button" (click)="abrirAtender(f)">Marcar atendido</button> }</td></tr>
            } @empty { <tr><td colspan="4"><app-vacio icono="shield-check" titulo="Sin fallos de integridad" texto="Todos los archivos verificados coinciden con su huella registrada." /></td></tr> }
          </tbody>
        </table></div>
      </section>
      <section class="tarjeta">
        <h2 class="h-sec">Pasadas recientes</h2>
        <div class="tabla-envoltura"><table class="tabla apilable">
          <thead><tr><th>Inicio</th><th>Origen</th><th>Revisados</th><th>Íntegros</th><th>Alterados</th><th>Formatos nuevos</th><th>Volumen</th></tr></thead>
          <tbody>
            @for (v of verificaciones(); track v.id) {
              <tr><td data-etiqueta="Inicio">{{ v.iniciadaEn | fecha }}</td><td data-etiqueta="Origen">{{ v.origen }}</td><td data-etiqueta="Revisados">{{ v.revisadas }}</td>
                <td data-etiqueta="Íntegros">{{ v.integras }}</td>
                <td data-etiqueta="Alterados">@if (v.alteradas) { <span class="pastilla error">{{ v.alteradas }}</span> } @else { 0 }</td>
                <td data-etiqueta="Formatos nuevos">{{ v.formatosIdentificados }}</td><td data-etiqueta="Volumen">{{ tamano(v.bytes) }}</td></tr>
            } @empty { <tr><td colspan="7" class="tenue">Todavía no hay pasadas.</td></tr> }
          </tbody>
        </table></div>
      </section>
    }

    @if (pestana() === 'formatos') {
      @if (resumen(); as r) {
        <div class="kpis">
          @for (k of ['Preferente', 'Aceptable', 'EnRiesgo', 'Desconocido', 'SinIdentificar']; track k) {
            <div class="kpi" [class.mal]="k === 'EnRiesgo' && (r.riesgos[k] ?? 0) > 0"><span><span [class]="'pastilla ' + riesgo(k).clase">{{ riesgo(k).texto }}</span></span><b>{{ r.riesgos[k] ?? 0 }}</b><span>archivo(s)</span></div>
          }
        </div>
      }
      <section class="tarjeta" style="margin-bottom:1rem">
        <h2 class="h-sec">Formatos del acervo</h2>
        <p class="pequeno tenue">Identificados por su firma interna (no por la extensión) con el registro PRONOM. Lo que aún no se identificó se identifica en la próxima verificación.</p>
        <div class="tabla-envoltura"><table class="tabla apilable">
          <thead><tr><th>Formato</th><th>PUID</th><th>Riesgo</th><th>Archivos</th><th>Volumen</th><th>Recomendación</th></tr></thead>
          <tbody>
            @for (f of formatos(); track $index) {
              <tr><td data-etiqueta="Formato"><b>{{ f.nombre }}</b>@if (f.version) { <small class="tenue"> {{ f.version }}</small> }</td>
                <td data-etiqueta="PUID" class="mono">@if (f.puid && f.puid !== 'UNKNOWN') { <a [href]="'https://www.nationalarchives.gov.uk/PRONOM/' + f.puid" target="_blank" rel="noopener">{{ f.puid }}</a> } @else { — }</td>
                <td data-etiqueta="Riesgo"><span [class]="'pastilla ' + riesgo(f.riesgo).clase">{{ riesgo(f.riesgo).texto }}</span></td>
                <td data-etiqueta="Archivos">{{ f.archivos }}</td><td data-etiqueta="Volumen">{{ tamano(f.bytes) }}</td>
                <td data-etiqueta="Recomendación" class="pequeno">@if (f.destino) { <b>→ {{ f.destino }}</b><br /> }{{ f.accion ?? '—' }}</td></tr>
            } @empty { <tr><td colspan="6" class="tenue">Sin archivos.</td></tr> }
          </tbody>
        </table></div>
      </section>
      <section class="tarjeta">
        <div class="fila-entre">
          <div><h2 class="h-sec">Plan de migración</h2>
            <p class="pequeno tenue">La versión vigente de cada documento en un formato en riesgo o desconocido. Prioridad alta: lo que ya está en el archivo central o histórico.</p></div>
          <div class="fila-btn">
            <label class="interruptor"><input type="checkbox" [ngModel]="aceptables()" (ngModelChange)="aceptables.set($event); cargarPlan()" /><span>Incluir aceptables del central e histórico</span></label>
            <button class="btn sec" type="button" (click)="exportarPlan()"><app-icono nombre="file-down" [tam]="16" />Exportar CSV</button>
            <button class="btn" type="button" (click)="migrar()" [disabled]="migrando() || !plan().length" title="Convierte a PDF/A los archivos de oficina del plan (Word, Excel, PowerPoint, RTF, ODF); el original se conserva">
              <app-icono [nombre]="migrando() ? 'refresh-cw' : 'stamp'" [tam]="16" [class.giro]="migrando()" />Migrar a PDF/A</button>
          </div>
        </div>
        <div class="tabla-envoltura"><table class="tabla apilable">
          <thead><tr><th>Prioridad</th><th>Documento</th><th>Formato actual</th><th>Destino y acción</th></tr></thead>
          <tbody>
            @for (p of plan(); track p.documentoId) {
              <tr><td data-etiqueta="Prioridad"><span [class]="'pastilla ' + (p.prioridad === 'Alta' ? 'error' : p.prioridad === 'Media' ? 'aviso' : '')">{{ p.prioridad }}</span></td>
                <td data-etiqueta="Documento"><a [routerLink]="['/documentos', p.documentoId]" class="mono">{{ p.codigo }}</a> v{{ p.version }}<br /><small class="tenue">{{ p.titulo }} · {{ p.fase }}@if (p.expediente) { · {{ p.expediente }} }</small></td>
                <td data-etiqueta="Formato actual">{{ p.formato ?? '—' }}<br /><small class="tenue mono">{{ p.archivo }}</small></td>
                <td data-etiqueta="Destino y acción" class="pequeno">@if (p.destino) { <b>→ {{ p.destino }}</b><br /> }{{ p.accion }}</td></tr>
            } @empty { <tr><td colspan="4"><app-vacio icono="circle-check" titulo="Nada por migrar" texto="Ningún documento vigente está en un formato en riesgo." /></td></tr> }
          </tbody>
        </table></div>
      </section>
    }

    @if (pestana() === 'entregas') {
      <section class="tarjeta" style="margin-bottom:1rem">
        <div class="fila-entre">
          <div><h2 class="h-sec">Entregas</h2>
            <p class="pequeno tenue">Cada entrega es un paquete BagIt (RFC 8493) con los archivos originales, un METS y un PREMIS por expediente. Su huella SHA-256 queda registrada: al descargarlo se vuelve a generar idéntico y se comprueba.</p></div>
          <button class="btn" type="button" (click)="nuevaEntrega()"><app-icono nombre="plus" [tam]="16" />Preparar entrega</button>
        </div>
        <div class="tabla-envoltura"><table class="tabla apilable">
          <thead><tr><th>Entrega</th><th>Contenido</th><th>Estado</th><th><span class="sr">Acciones</span></th></tr></thead>
          <tbody>
            @for (e of entregas(); track e.id) {
              <tr><td data-etiqueta="Entrega"><b class="mono">{{ e.codigo }}</b><br /><small class="tenue">{{ e.institucion }} · preparada {{ e.generadoEn | fecha: false }} por {{ e.creadoPor }}</small>
                  @if (e.descripcion) { <br /><small>{{ e.descripcion }}</small> }</td>
                <td data-etiqueta="Contenido" class="pequeno">{{ e.expedientes.length }} expediente(s), {{ e.documentos }} documento(s), {{ e.archivos }} archivo(s) · {{ tamano(e.tamanoPaquete) }}
                  <br /><span class="mono tenue">{{ e.expedientes.slice(0, 4).join(', ') }}@if (e.expedientes.length > 4) { … }</span><br /><span class="huella">SHA-256 {{ e.huellaPaquete }}</span></td>
                <td data-etiqueta="Estado"><span [class]="'pastilla ' + claseEstado(e.estado)">{{ e.estado }}</span>
                  @if (e.entregadoEn) { <br /><small class="tenue">{{ e.entregadoEn | fecha: false }} · {{ e.medioEntrega }} · {{ e.oficioRemision }}</small> }
                  @if (e.respuestaEn) { <br /><small class="tenue">Recibió {{ e.recibidoPor }}@if (e.numeroRecibo) { · {{ e.numeroRecibo }} }</small> }
                  @if (e.observaciones) { <br /><small>{{ e.observaciones }}</small> }</td>
                <td><div class="fila-btn" style="justify-content:flex-end">
                  <button class="btn sec chico" type="button" (click)="descargar(e)" [disabled]="descargando() === e.id"><app-icono nombre="download" [tam]="14" />{{ descargando() === e.id ? 'Generando…' : 'Paquete' }}</button>
                  @if (e.estado === 'Preparada') { <button class="btn chico" type="button" (click)="abrirRegistro(e, 'entrega')">Registrar entrega</button> }
                  @if (e.estado === 'Entregada') { <button class="btn chico" type="button" (click)="abrirRegistro(e, 'respuesta')">Registrar respuesta</button> }
                </div></td></tr>
            } @empty { <tr><td colspan="4"><app-vacio icono="landmark" titulo="Todavía no hay entregas" texto="Prepare una con expedientes del archivo histórico." /></td></tr> }
          </tbody>
        </table></div>
      </section>
    }
    </div>

    <dialog #dlgAtender aria-labelledby="tit-atender">
      <div class="dlg-cab"><div><h2 id="tit-atender">Marcar fallo atendido</h2><p>Restaure el objeto cifrado desde el respaldo y anote lo que hizo. Antes de cerrar se vuelve a verificar.</p></div>
        <button class="cerrar" type="button" (click)="dlgAtender.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
      <div class="dlg-cuerpo">
        <label class="campo"><span>Resolución</span><textarea rows="3" maxlength="2000" [ngModel]="resolucion()" (ngModelChange)="resolucion.set($event)" placeholder="Restaurado desde el respaldo del…"></textarea></label>
        @if (error()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
      </div>
      <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlgAtender.close()">Cancelar</button>
        <button class="btn" type="button" (click)="atender()" [disabled]="!resolucion().trim()">Verificar y cerrar</button></div>
    </dialog>

    <dialog #dlgEntrega aria-labelledby="tit-entrega" class="ancho">
      <div class="dlg-cab"><div><h2 id="tit-entrega">Preparar entrega</h2><p>Elija expedientes del archivo histórico. Se arma el paquete para comprobarlo y se registra su huella.</p></div>
        <button class="cerrar" type="button" (click)="dlgEntrega.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
      <div class="dlg-cuerpo pila">
        <div class="rejilla-campos">
          <label class="campo"><span>Institución receptora</span><input maxlength="200" [ngModel]="institucion()" (ngModelChange)="institucion.set($event)" /></label>
          <label class="campo"><span>Descripción</span><input maxlength="2000" [ngModel]="descripcion()" (ngModelChange)="descripcion.set($event)" placeholder="Transferencia anual de…" /></label>
        </div>
        <div class="fila-entre"><b class="pequeno">{{ elegidos().length }} de {{ candidatos().length }} expediente(s)</b>
          <button class="btn fantasma chico" type="button" (click)="elegidos.set(elegidos().length === candidatos().length ? [] : candidatos().map(c => c.id))">{{ elegidos().length === candidatos().length ? 'Ninguno' : 'Todos' }}</button></div>
        <div class="candidatos" role="group" aria-label="Expedientes del archivo histórico">
          @for (c of candidatos(); track c.id) {
            <label><input type="checkbox" [checked]="elegidos().includes(c.id)" (change)="alternar(c.id)" [disabled]="c.bloqueoLegal" />
              <span><b class="mono">{{ c.codigo }}</b> {{ c.titulo }}<br /><small class="tenue">{{ c.serie }} · {{ c.documentos }} documento(s)@if (c.bloqueoLegal) { · con bloqueo legal }</small></span></label>
          } @empty { <p class="pequeno tenue" style="padding:.75rem">No hay expedientes del archivo histórico pendientes de entregar.</p> }
        </div>
        @if (error()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
      </div>
      <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlgEntrega.close()">Cancelar</button>
        <button class="btn" type="button" (click)="crearEntrega()" [disabled]="!elegidos().length || guardando()"><app-icono nombre="package-check" [tam]="16" />{{ guardando() ? 'Armando el paquete…' : 'Preparar' }}</button></div>
    </dialog>

    <dialog #dlgRegistro aria-labelledby="tit-registro">
      <div class="dlg-cab"><div><h2 id="tit-registro">{{ modoRegistro() === 'entrega' ? 'Registrar la entrega' : 'Registrar la respuesta' }} · {{ actual()?.codigo }}</h2>
        <p>{{ modoRegistro() === 'entrega' ? 'Cómo y con qué oficio se remitió el paquete.' : 'Lo que respondió la institución receptora.' }}</p></div>
        <button class="cerrar" type="button" (click)="dlgRegistro.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
      <div class="dlg-cuerpo pila">
        @if (modoRegistro() === 'entrega') {
          <label class="campo"><span>Medio de entrega</span><input maxlength="120" [ngModel]="medio()" (ngModelChange)="medio.set($event)" placeholder="Disco externo cifrado, transferencia SFTP…" /></label>
          <label class="campo"><span>Oficio de remisión</span><input maxlength="120" [ngModel]="oficio()" (ngModelChange)="oficio.set($event)" /></label>
        } @else {
          <div class="fila-btn" role="radiogroup" aria-label="Respuesta">
            <label class="interruptor"><input type="radio" name="resp" [checked]="aceptada()" (change)="aceptada.set(true)" /><span>Aceptada</span></label>
            <label class="interruptor"><input type="radio" name="resp" [checked]="!aceptada()" (change)="aceptada.set(false)" /><span>Rechazada</span></label>
          </div>
          <label class="campo"><span>Recibió (persona o dependencia)</span><input maxlength="200" [ngModel]="recibidoPor()" (ngModelChange)="recibidoPor.set($event)" /></label>
          <label class="campo"><span>Número de recibo o de oficio de respuesta</span><input maxlength="120" [ngModel]="recibo()" (ngModelChange)="recibo.set($event)" /></label>
          <label class="campo"><span>Observaciones{{ aceptada() ? '' : ' (obligatorias)' }}</span><textarea rows="3" maxlength="4000" [ngModel]="observaciones()" (ngModelChange)="observaciones.set($event)"></textarea></label>
        }
        @if (error()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
      </div>
      <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlgRegistro.close()">Cancelar</button>
        <button class="btn" type="button" (click)="registrar()">Guardar</button></div>
    </dialog>
  `,
})
export class Preservacion {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly dlgAtender = viewChild<ElementRef<HTMLDialogElement>>('dlgAtender');
  protected readonly dlgEntrega = viewChild<ElementRef<HTMLDialogElement>>('dlgEntrega');
  protected readonly dlgRegistro = viewChild<ElementRef<HTMLDialogElement>>('dlgRegistro');

  protected readonly pestana = signal<'integridad' | 'formatos' | 'entregas'>(
    (['integridad', 'formatos', 'entregas'] as const).find((p) => p === inject(ActivatedRoute).snapshot.queryParamMap.get('pestana')) ?? 'integridad');
  protected readonly resumen = signal<Resumen | null>(null);
  protected readonly verificaciones = signal<Verificacion[]>([]);
  protected readonly fallos = signal<Fallo[]>([]);
  protected readonly todosFallos = signal(false);
  protected readonly verificando = signal(false);
  protected readonly formatos = signal<Formato[]>([]);
  protected readonly plan = signal<FilaPlan[]>([]);
  protected readonly aceptables = signal(false);
  protected readonly entregas = signal<Entrega[]>([]);
  protected readonly candidatos = signal<Candidato[]>([]);
  protected readonly elegidos = signal<string[]>([]);
  protected readonly institucion = signal('');
  protected readonly descripcion = signal('');
  protected readonly guardando = signal(false);
  protected readonly descargando = signal<string | null>(null);
  protected readonly error = signal('');
  protected readonly fallo = signal<Fallo | null>(null);
  protected readonly resolucion = signal('');
  protected readonly actual = signal<Entrega | null>(null);
  protected readonly modoRegistro = signal<'entrega' | 'respuesta'>('entrega');
  protected readonly medio = signal('');
  protected readonly oficio = signal('');
  protected readonly aceptada = signal(true);
  protected readonly recibidoPor = signal('');
  protected readonly recibo = signal('');
  protected readonly observaciones = signal('');
  protected readonly hayAlertas = computed(() => (this.resumen()?.fallosAbiertos ?? 0) > 0);

  protected riesgo = (r: string) => RIESGO[r] ?? { texto: r, clase: '' };
  protected claseEstado = (e: Entrega['estado']) => ESTADO[e];
  protected porcentaje = (a: number, b: number) => (b ? Math.floor((a * 100) / b) : 100);
  protected tamano(b: number): string {
    const u = ['B', 'KB', 'MB', 'GB', 'TB'];
    let i = 0, v = b;
    while (v >= 1024 && i < u.length - 1) { v /= 1024; i++; }
    return `${v.toLocaleString('es-CR', { maximumFractionDigits: i ? 1 : 0 })} ${u[i]}`;
  }

  constructor() {
    void this.cargarResumen();
    this.ir(this.pestana());
  }

  protected ir(p: 'integridad' | 'formatos' | 'entregas'): void {
    this.pestana.set(p);
    if (p === 'integridad') { void this.cargarFallos(); void this.cargarVerificaciones(); }
    if (p === 'formatos') { void this.cargarFormatos(); void this.cargarPlan(); }
    if (p === 'entregas') void this.cargarEntregas();
  }

  private async obtener<T>(url: string, destino: { set(v: T): void }): Promise<void> {
    try { destino.set(await firstValueFrom(this.http.get<T>(url))); } catch (e) { this.avisos.error(mensajeError(e)); }
  }
  private cargarResumen = () => this.obtener<Resumen>('/api/preservacion/resumen', this.resumen);
  private cargarVerificaciones = () => this.obtener<Verificacion[]>('/api/preservacion/verificaciones', this.verificaciones);
  protected cargarFallos = () => this.obtener<Fallo[]>(`/api/preservacion/fallos?todos=${this.todosFallos()}`, this.fallos);
  private cargarFormatos = () => this.obtener<Formato[]>('/api/preservacion/formatos', this.formatos);
  protected cargarPlan = () => this.obtener<FilaPlan[]>(`/api/preservacion/migracion?aceptables=${this.aceptables()}`, this.plan);
  private cargarEntregas = () => this.obtener<Entrega[]>('/api/preservacion/entregas', this.entregas);

  protected async verificar(): Promise<void> {
    this.verificando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<Verificacion>('/api/preservacion/verificaciones?lote=200', {}));
      if (r.alteradas) this.avisos.error(`Se revisaron ${r.revisadas} archivo(s): ${r.alteradas} alterado(s).`);
      else this.avisos.ok(`Se revisaron ${r.revisadas} archivo(s): todos íntegros.`);
      await Promise.all([this.cargarResumen(), this.cargarFallos(), this.cargarVerificaciones()]);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.verificando.set(false);
    }
  }

  protected abrirAtender(f: Fallo): void {
    this.fallo.set(f); this.resolucion.set(''); this.error.set('');
    this.dlgAtender()?.nativeElement.showModal();
  }
  protected async atender(): Promise<void> {
    try {
      await firstValueFrom(this.http.post(`/api/preservacion/fallos/${this.fallo()!.id}/atender`, { resolucion: this.resolucion().trim() }));
      this.dlgAtender()?.nativeElement.close();
      this.avisos.ok('Fallo cerrado: la versión volvió a verificarse íntegra.');
      await Promise.all([this.cargarResumen(), this.cargarFallos()]);
    } catch (e) {
      this.error.set(mensajeError(e));
    }
  }

  protected readonly migrando = signal(false);

  /** Ejecuta el motor de migración sobre los documentos del plan (hasta 50 por vez). */
  protected async migrar(): Promise<void> {
    if (!await preguntar('¿Convertir a PDF/A los archivos de oficina del plan? Cada conversión queda como versión nueva y el original se conserva.')) return;
    this.migrando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ migrados: number; fallidos: number; detalle: string[] }>('/api/preservacion/migracion/ejecutar',
        { documentos: this.plan().map((p) => p.documentoId), maximo: 50 }));
      if (r.migrados + r.fallidos === 0) this.avisos.ok('No hay archivos de oficina convertibles en el plan.');
      else if (r.fallidos) this.avisos.error(`Migrados ${r.migrados}; con error ${r.fallidos}: ${r.detalle.filter((d) => !d.includes('PDF/A')).slice(0, 3).join(' · ')}`);
      else this.avisos.ok(`Se migraron ${r.migrados} archivo(s) a PDF/A.`);
      await this.cargarPlan();
    } catch (e) { this.avisos.error(mensajeError(e)); } finally { this.migrando.set(false); }
  }

  protected async exportarPlan(): Promise<void> {
    try { await descargarProtegido(this.http, `/api/preservacion/migracion?formato=csv&aceptables=${this.aceptables()}`, 'plan-migracion.csv'); }
    catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async nuevaEntrega(): Promise<void> {
    this.error.set(''); this.elegidos.set([]); this.descripcion.set(''); this.institucion.set(this.resumen()?.institucion ?? 'Archivo Nacional');
    await this.obtener<Candidato[]>('/api/preservacion/candidatos', this.candidatos);
    this.dlgEntrega()?.nativeElement.showModal();
  }
  protected alternar(id: string): void {
    this.elegidos.update((l) => (l.includes(id) ? l.filter((x) => x !== id) : [...l, id]));
  }
  protected async crearEntrega(): Promise<void> {
    this.guardando.set(true); this.error.set('');
    try {
      const r = await firstValueFrom(this.http.post<{ codigo: string; archivos: number }>('/api/preservacion/entregas',
        { institucion: this.institucion().trim() || null, descripcion: this.descripcion().trim() || null, expedientes: this.elegidos() }));
      this.dlgEntrega()?.nativeElement.close();
      this.avisos.ok(`Entrega ${r.codigo} preparada (${r.archivos} archivo(s)).`);
      await this.cargarEntregas();
    } catch (e) {
      this.error.set(Object.values(erroresCampo(e))[0] ?? mensajeError(e));
    } finally {
      this.guardando.set(false);
    }
  }
  protected async descargar(e: Entrega): Promise<void> {
    this.descargando.set(e.id);
    try { await descargarProtegido(this.http, `/api/preservacion/entregas/${e.id}/paquete`, `${e.codigo}.zip`); }
    catch (x) { this.avisos.error(mensajeError(x)); }
    finally { this.descargando.set(null); }
  }

  protected abrirRegistro(e: Entrega, modo: 'entrega' | 'respuesta'): void {
    this.actual.set(e); this.modoRegistro.set(modo); this.error.set('');
    this.medio.set(''); this.oficio.set(''); this.aceptada.set(true); this.recibidoPor.set(''); this.recibo.set(''); this.observaciones.set('');
    this.dlgRegistro()?.nativeElement.showModal();
  }
  protected async registrar(): Promise<void> {
    const e = this.actual()!;
    try {
      if (this.modoRegistro() === 'entrega')
        await firstValueFrom(this.http.post(`/api/preservacion/entregas/${e.id}/entrega`, { medio: this.medio().trim(), oficio: this.oficio().trim() }));
      else
        await firstValueFrom(this.http.post(`/api/preservacion/entregas/${e.id}/respuesta`, {
          aceptada: this.aceptada(), recibidoPor: this.recibidoPor().trim(), numeroRecibo: this.recibo().trim() || null, observaciones: this.observaciones().trim() || null,
        }));
      this.dlgRegistro()?.nativeElement.close();
      this.avisos.ok('Registrado.');
      await this.cargarEntregas();
    } catch (x) {
      this.error.set(Object.values(erroresCampo(x))[0] ?? mensajeError(x));
    }
  }
}
