import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, input, signal, untracked, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Selector } from '@shared/selector';
import { EstadoAcuerdo, NOMBRE_ESTADO, NOMBRE_TIPO, SEMAFORO, Semaforo, TipoAcuerdo, fuenteDocumentos, fuentePersonas } from './modelo';

import { hoyLocal } from '@core/hoy';
interface Ficha {
  id: string; numero: string; organoId: string; organo: string; organoCodigo: string; sesion: string; sesionTipo: string; fechaSesion: string; actaAprobada: boolean;
  actaDocumentoId: string | null; articulo: string; titulo: string; texto: string; considerandos: string | null; tipo: TipoAcuerdo; tema: string | null;
  votosFavor: number | null; votosContra: number | null; votantesContra: string | null; aprobacion: string; firme: boolean; firmeEn: string | null;
  excepcionFirmeza: string | null; estado: EstadoAcuerdo; avance: number; plazoTipo: string; plazoDias: number | null; venceEn: string | null; venceOriginal: string | null;
  comunicadoEn: string | null; cumplidoEn: string | null; nivelAcceso: string; expedienteId: string | null; expediente: string | null; oficioDocumentoId: string | null;
  recordatorios: number; origen: 'Manual' | 'Ia' | 'Matriz'; creadoEn: string; suspendidoEn: string | null; motivoSuspension: string | null; atrasado: boolean; diasAtraso: number; semaforo: Semaforo; cumplidoATiempo: boolean | null;
  asignaciones: { id: string; usuarioId: string; nombre: string; unidad: string | null; principal: boolean; notificadoEn: string | null; acuseEn: string | null }[];
  vinculos: { id: string; documentoId: string; relacion: string; codigo: string; titulo: string | null; puedeVer: boolean; creadoEn: string }[];
  avances: { id: string; porcentaje: number; comentario: string | null; documentoId: string | null; tipo: 'Avance' | 'Finalizacion'; creadoEn: string; persona: string }[];
  prorrogas: { id: string; fechaActual: string | null; fechaPropuesta: string; motivo: string; estado: 'Pendiente' | 'Aprobada' | 'Rechazada'; resueltoEn: string | null;
    motivoResolucion: string | null; creadoEn: string; persona: string }[];
  validaciones: { id: string; resultado: 'Aprobado' | 'Devuelto'; motivo: string | null; creadoEn: string; persona: string }[];
  historialRecordatorios: { id: string; tipo: string; mensaje: string | null; copiaJefatura: boolean; creadoEn: string; destinatario: string }[];
  suspensiones: { id: number; accion: string; descripcion: string | null; fecha: string; persona: string | null }[];
  version: number;
  recursos: { id: string; tipo: TipoRecurso; fecha: string; recurrente: string; detalle: string | null; documentoId: string | null; suspendeEjecucion: boolean;
    resultado: 'Rechazado' | 'AcogidoParcialmente' | 'Acogido' | null; resolucion: string | null; resolucionDocumentoId: string | null; resueltoEn: string | null; creadoEn: string; persona: string | null }[];
  relaciones: { id: string; tipo: TipoRelacion; nota: string | null; creadoEn: string; otroId: string; numero: string; titulo: string | null; estado: EstadoAcuerdo; sentido: 'afecta' | 'afectadoPor' }[];
  versiones: { id: string; version: number; titulo: string; texto: string; considerandos: string | null; justificacion: string; creadoEn: string; persona: string }[];
  traslados: { id: string; estado: 'Pendiente' | 'Aprobado' | 'Rechazado'; motivo: string; motivoResolucion: string | null; creadoEn: string; resueltoEn: string | null;
    solicitante: string; destino: string; unidadDestino: string | null; directo: boolean }[];
  periodicidad: Periodicidad | null; finPeriodicidad: string | null;
  informes: Informe[];
  portal: { organoPublica: boolean; publicado: boolean; retirado: boolean; motivo: string | null; retiradoEn: string | null; retiradoPor: string | null };
  puede: { editar: boolean; asignar: boolean; comunicar: boolean; avanzar: boolean; acusar: boolean; validar: boolean; prorroga: boolean; resolverProrroga: boolean; recordar: boolean;
    vincular: boolean; suspender: boolean; reactivar: boolean; recurso: boolean; resolverRecurso: boolean; relacionar: boolean; corregir: boolean; trasladar: boolean; resolverTraslado: boolean;
    programarInformes: boolean; presentarInforme: boolean; revisarInforme: boolean; portal: boolean };
}

type Modo = 'avance' | 'validar' | 'prorroga' | 'comunicar' | 'asignar' | 'vincular' | 'recordar' | 'resolver' | 'suspender' | 'reactivar'
  | 'recurso' | 'resolverRecurso' | 'relacionar' | 'corregir' | 'trasladar' | 'rechazarTraslado' | 'programar' | 'presentarInforme' | 'devolverInforme' | 'portal';

type Periodicidad = 'Mensual' | 'Bimestral' | 'Trimestral' | 'Semestral' | 'Anual';
type EstadoInforme = 'Pendiente' | 'Presentado' | 'Aceptado' | 'Devuelto';
interface Informe {
  id: string; numero: number; vence: string; estado: EstadoInforme; comentario: string | null; documentoId: string | null; documento: string | null;
  presentadoEn: string | null; presentadoPor: string | null; revisadoEn: string | null; revisadoPor: string | null; observacion: string | null;
}
const PERIODICIDAD: Record<Periodicidad, string> = { Mensual: 'Mensual', Bimestral: 'Bimestral', Trimestral: 'Trimestral', Semestral: 'Semestral', Anual: 'Anual' };
const ESTADO_INFORME: Record<EstadoInforme, string> = { Pendiente: 'Pendiente', Presentado: 'Por revisar', Aceptado: 'Aceptado', Devuelto: 'Devuelto' };

type TipoRecurso = 'Revocatoria' | 'Apelacion' | 'Revision' | 'ExtraordinarioRevision' | 'Veto';
type TipoRelacion = 'Modifica' | 'Aclara' | 'Revoca' | 'Deroga';

const RECURSO: Record<TipoRecurso, string> = {
  Revocatoria: 'Recurso de revocatoria', Apelacion: 'Recurso de apelación', Revision: 'Recurso de revisión', ExtraordinarioRevision: 'Recurso extraordinario de revisión', Veto: 'Veto',
};
const RESULTADO: Record<string, string> = { Rechazado: 'rechazado', AcogidoParcialmente: 'acogido parcialmente', Acogido: 'acogido' };
/** Cómo se lee la relación desde cada lado: «Modifica a JD-…» / «Modificado por JD-…». */
const RELACION_ACUERDO: Record<TipoRelacion, [string, string]> = {
  Modifica: ['Modifica', 'Modificado por'], Aclara: ['Aclara', 'Aclarado por'], Revoca: ['Revoca', 'Revocado por'], Deroga: ['Deroga', 'Derogado por'],
};

interface Evento { fecha: string; icono: string; titulo: string; detalle?: string | null; tono?: 'ok' | 'mal' | null }

const RELACION: Record<string, string> = { Soporte: 'Soporte', Acta: 'Acta', Oficio: 'Oficio de comunicación', Evidencia: 'Evidencia', Certificacion: 'Certificación' };

/** Ficha del acuerdo: datos, responsables, documentos vinculados, línea de tiempo y las acciones que cada persona puede hacer. */
@Component({
  selector: 'app-acuerdo-ficha',
  imports: [FormsModule, RouterLink, Icono, FechaPipe, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .af-cuerpo { display: grid; grid-template-columns: minmax(0, 2fr) minmax(0, 1fr); gap: 1rem; align-items: start; }
    @media (max-width: 960px) { .af-cuerpo { grid-template-columns: minmax(0, 1fr); } }
    .af-num { font-family: var(--mono, monospace); font-size: .9rem; color: var(--texto-tenue, #64748b); }
    .af-texto { white-space: pre-wrap; overflow-wrap: anywhere; background: var(--sup-2, #f6f8fb); border-radius: 8px; padding: .8rem 1rem; margin: .4rem 0 .8rem; }
    .datos { display: grid; grid-template-columns: max-content minmax(0, 1fr); gap: .35rem .9rem; margin: 0; font-size: .9rem; }
    .datos dt { color: var(--texto-tenue, #64748b); }
    .datos dd { margin: 0; overflow-wrap: anywhere; }
    .af-barra { display: block; height: 8px; border-radius: 99px; background: var(--sup-2, #e8edf5); overflow: hidden; margin: .3rem 0 .2rem; }
    .af-barra span { display: block; height: 100%; background: var(--primario, #1d2958); }
    .sem { display: inline-flex; gap: .25rem; align-items: center; font-size: .78rem; font-weight: 600; padding: .1rem .5rem; border-radius: 99px; white-space: nowrap; }
    .sem.rojo { background: #fee2e2; color: #991b1b; } .sem.ambar { background: #fef3c7; color: #92400e; } .sem.verde { background: #dcfce7; color: #166534; }
    :host-context(.oscuro) .sem.rojo { background: #4c1d1d; color: #fecaca; }
    :host-context(.oscuro) .sem.ambar { background: #44330f; color: #fde68a; }
    :host-context(.oscuro) .sem.verde { background: #123d24; color: #bbf7d0; }
    .acciones { display: flex; flex-wrap: wrap; gap: .5rem; margin-bottom: 1rem; }
    .linea { list-style: none; margin: 0; padding: 0; }
    .linea li { display: grid; grid-template-columns: 1.8rem minmax(0, 1fr); gap: .6rem; padding: .5rem 0; border-top: 1px solid var(--borde, #e2e7f0); }
    .linea .ico { width: 1.8rem; height: 1.8rem; border-radius: 50%; display: grid; place-items: center; background: var(--sup-2, #eef2f8); color: var(--texto-tenue, #475569); }
    .linea .ico.ok { background: #dcfce7; color: #166534; } .linea .ico.mal { background: #fee2e2; color: #991b1b; }
    .linea small { color: var(--texto-tenue, #64748b); }
    .lista-sim { list-style: none; margin: 0; padding: 0; }
    .lista-sim li { display: flex; gap: .5rem; align-items: flex-start; justify-content: space-between; padding: .45rem 0; border-top: 1px solid var(--borde, #e2e7f0); overflow-wrap: anywhere; }
    .lista-sim li > div { min-width: 0; }
    .lista-sim li > .btn { flex-shrink: 0; white-space: nowrap; }
    .prorroga { border: 1px solid #fcd34d; background: #fffbeb; border-radius: 8px; padding: .6rem .8rem; margin-bottom: .8rem; }
    :host-context(.oscuro) .prorroga { background: #2b2410; border-color: #a16207; }
    .rango { display: flex; gap: .8rem; align-items: center; } .rango input { flex: 1; } .rango output { font-weight: 650; min-width: 3.2rem; text-align: right; }
  `,
  template: `
    @if (f(); as a) {
      <div class="pagina-cab">
        <div><div class="ceja"><a routerLink="/acuerdos">Control de acuerdos</a> · {{ a.organo }}</div>
          <h1>{{ a.titulo }}</h1>
          <p><span class="af-num">{{ a.numero }}</span> · {{ nombreEstado(a.estado) }}
            @if (a.semaforo; as s) { · <span [class]="'sem ' + s"><app-icono [nombre]="sem(s).icono" [tam]="12" />{{ a.atrasado ? a.diasAtraso + ' días hábiles de atraso' : sem(s).texto }}</span> }
            @if (a.cumplidoATiempo === false) { · <span class="sem rojo">Cumplido fuera de plazo</span> }
            @if (a.origen === 'Ia') { · <span class="pastilla" title="Extraído de un acta con IA y revisado por la Secretaría"><app-icono nombre="sparkles" [tam]="12" /> Desde acta</span> }
            @if (a.origen === 'Matriz') { · <span class="pastilla" title="Migrado desde la matriz de seguimiento en Excel"><app-icono nombre="table" [tam]="12" /> Desde la matriz</span> }</p></div>
      </div>

      <div class="acciones">
        @if (a.puede.acusar) { <button class="btn" type="button" (click)="acusar()"><app-icono nombre="check" [tam]="16" />Acusar recibo</button> }
        @if (a.puede.avanzar) {
          <button class="btn" type="button" (click)="abrir('avance')"><app-icono nombre="trending-up" [tam]="16" />Registrar avance</button>
        }
        @if (a.puede.validar) { <button class="btn" type="button" (click)="abrir('validar')"><app-icono nombre="badge-check" [tam]="16" />Validar cumplimiento</button> }
        @if (a.puede.comunicar) { <button class="btn" type="button" (click)="abrir('comunicar')"><app-icono nombre="send" [tam]="16" />Comunicar</button> }
        @if (a.puede.prorroga) { <button class="btn sec" type="button" (click)="abrir('prorroga')"><app-icono nombre="calendar-clock" [tam]="16" />Pedir prórroga</button> }
        @if (a.puede.recordar) { <button class="btn sec" type="button" (click)="abrir('recordar')"><app-icono nombre="bell-ring" [tam]="16" />Recordatorio</button> }
        @if (a.puede.programarInformes) { <button class="btn sec" type="button" (click)="abrir('programar')"><app-icono nombre="calendar-days" [tam]="16" />{{ a.informes.length ? 'Reprogramar informes' : 'Programar informes' }}</button> }
        @if (a.puede.asignar) { <button class="btn sec" type="button" (click)="abrir('asignar')"><app-icono nombre="user-plus" [tam]="16" />Asignar</button> }
        @if (a.puede.vincular) { <button class="btn sec" type="button" (click)="abrir('vincular')"><app-icono nombre="paperclip" [tam]="16" />Vincular documento</button> }
        @if (a.puede.asignar && a.estado !== 'Borrador') { <button class="btn sec" type="button" (click)="certificar()"><app-icono nombre="stamp" [tam]="16" />Certificar</button> }
        @if (a.puede.reactivar) { <button class="btn" type="button" (click)="abrir('reactivar')"><app-icono nombre="play" [tam]="16" />Reactivar</button> }
        @if (a.puede.trasladar) { <button class="btn sec" type="button" (click)="abrir('trasladar')"><app-icono nombre="arrow-right-left" [tam]="16" />Trasladar</button> }
        @if (a.puede.suspender) { <button class="btn fantasma" type="button" (click)="abrir('suspender')"><app-icono nombre="pause" [tam]="16" />Suspender</button> }
        @if (a.puede.recurso) { <button class="btn fantasma" type="button" (click)="abrir('recurso')"><app-icono nombre="gavel" [tam]="16" />Registrar recurso</button> }
        @if (a.puede.relacionar) { <button class="btn fantasma" type="button" (click)="abrir('relacionar')"><app-icono nombre="link" [tam]="16" />Relacionar acuerdo</button> }
        @if (a.puede.corregir) { <button class="btn fantasma" type="button" (click)="abrir('corregir')"><app-icono nombre="pencil" [tam]="16" />Corregir error material</button> }
        @if (a.puede.portal) { <button class="btn fantasma" type="button" (click)="abrir('portal')"><app-icono [nombre]="a.portal.retirado ? 'play' : 'eye-off'" [tam]="16" />{{ a.portal.retirado ? 'Volver a publicar en el portal' : 'Retirar del portal' }}</button> }
      </div>

      @if (a.estado === 'Suspendido') {
        <div class="prorroga" role="status">
          <b>Acuerdo suspendido{{ a.suspendidoEn ? ' desde el ' + (a.suspendidoEn | fecha: false) : '' }}.</b> El plazo está congelado: {{ a.periodicidad ? 'al reactivarlo, los informes pendientes se corren los días que estuvo suspendido.' : 'al reactivarlo corre con los días hábiles que le quedaban.' }}
          @if (a.motivoSuspension) { <br />Motivo: {{ a.motivoSuspension }} }
        </div>
      }

      @for (r of recursosPendientes(); track r.id) {
        <div class="prorroga" role="status">
          <b>{{ recurso(r.tipo) }} en trámite</b>, interpuesto por {{ r.recurrente }} el {{ r.fecha | fecha: false }}{{ r.suspendeEjecucion ? ', con efecto suspensivo' : '' }}.
          @if (r.detalle) { <br />{{ r.detalle }} }
          @if (a.puede.resolverRecurso) {
            <div class="fila-btn" style="margin-top:.5rem"><button class="btn chico" type="button" (click)="recursoId.set(r.id); abrir('resolverRecurso')">Registrar la resolución</button></div>
          }
        </div>
      }

      @for (t of trasladosPendientes(); track t.id) {
        <div class="prorroga" role="status">
          <b>Traslado solicitado</b> por {{ t.solicitante }} a {{ t.destino }}{{ t.unidadDestino ? ' (' + t.unidadDestino + ')' : '' }}.
          <br />Motivo: {{ t.motivo }}
          @if (a.puede.resolverTraslado) {
            <div class="fila-btn" style="margin-top:.5rem">
              <button class="btn chico" type="button" (click)="resolverTraslado(t.id, true)">Aprobar</button>
              <button class="btn sec chico" type="button" (click)="trasladoId.set(t.id); abrir('rechazarTraslado')">Rechazar</button>
            </div>
          } @else { <br /><small class="tenue">Espera la decisión de la Secretaría del órgano.</small> }
        </div>
      }

      @for (i of informesPorRevisar(); track i.id) {
        <div class="prorroga" role="status">
          <b>Informe {{ i.numero }} presentado</b> por {{ i.presentadoPor }}{{ i.presentadoEn ? ' el ' : '' }}@if (i.presentadoEn) {<span>{{ i.presentadoEn | fecha: false }}</span>}.
          @if (i.comentario) { <br />{{ i.comentario }} }
          @if (i.documentoId) { <br /><a [routerLink]="['/documentos', i.documentoId]">{{ i.documento }}</a> }
          @if (a.puede.revisarInforme) {
            <div class="fila-btn" style="margin-top:.5rem">
              <button class="btn chico" type="button" (click)="aceptarInforme(i.id)">Aceptar</button>
              <button class="btn sec chico" type="button" (click)="informeId.set(i.id); abrir('devolverInforme')">Devolver</button>
            </div>
          } @else { <br /><small class="tenue">Espera la revisión de la Secretaría del órgano.</small> }
        </div>
      }

      @for (p of pendientes(); track p.id) {
        <div class="prorroga" role="status">
          <b>Prórroga solicitada</b> por {{ p.persona }}: del {{ p.fechaActual ? (p.fechaActual | fecha: false) : '—' }} al {{ p.fechaPropuesta | fecha: false }}.
          <br />Motivo: {{ p.motivo }}
          @if (a.puede.resolverProrroga) {
            <div class="fila-btn" style="margin-top:.5rem">
              <button class="btn chico" type="button" (click)="resolver(p.id, true)">Aprobar</button>
              <button class="btn sec chico" type="button" (click)="prorrogaId.set(p.id); abrir('resolver')">Rechazar</button>
            </div>
          }
        </div>
      }

      <div class="af-cuerpo">
        <div>
          <section class="tarjeta">
            <div class="tarjeta-cab"><h2>Acuerdo</h2>@if (a.version > 1) { <span class="pastilla" title="Se corrigió un error material del texto">Versión {{ a.version }}</span> }</div>
            <div class="af-texto">{{ a.texto }}</div>
            @if (a.versiones.length) {
              <details style="margin-bottom:.8rem"><summary>Versiones anteriores ({{ a.versiones.length }})</summary>
                @for (v of a.versiones; track v.id) {
                  <div style="margin-top:.6rem"><small class="tenue">Versión {{ v.version }} · corregida por {{ v.persona }} el {{ v.creadoEn | fecha: false }}</small>
                    <div class="af-texto" style="margin:.3rem 0">{{ v.texto }}</div>
                    <small>Justificación: {{ v.justificacion }}</small></div>
                }
              </details>
            }
            @if (a.considerandos) { <details><summary>Considerandos</summary><div class="af-texto">{{ a.considerandos }}</div></details> }
            @if (a.estado !== 'Archivado') {
              <span class="tenue">Avance: <b>{{ a.avance }} %</b></span>
              <div class="af-barra" role="progressbar" [attr.aria-valuenow]="a.avance" aria-valuemin="0" aria-valuemax="100" aria-label="Avance"><span [style.width.%]="a.avance"></span></div>
            }
          </section>
          @if (a.informes.length) {
            <section class="tarjeta" style="margin-top:1rem">
              <div class="tarjeta-cab"><h2>Informes periódicos</h2>
                @if (a.periodicidad) { <span class="pastilla">{{ periodicidad(a.periodicidad) }}@if (a.finPeriodicidad) { hasta el {{ a.finPeriodicidad | fecha: false }} }</span> }</div>
              <ul class="lista-sim">
                @for (i of a.informes; track i.id) {
                  <li><div><b>Informe {{ i.numero }}</b> · vence el {{ i.vence | fecha: false }} ·
                    <span [class]="'sem ' + tonoInforme(i)">{{ estadoInforme(i.estado) }}</span>
                    @if (i.comentario) { <br /><span>{{ i.comentario }}</span> }
                    @if (i.documentoId) { <br /><a [routerLink]="['/documentos', i.documentoId]">{{ i.documento }}</a> }
                    @if (i.presentadoPor) { <br /><small class="tenue">Presentó {{ i.presentadoPor }}@if (i.presentadoEn) { el {{ i.presentadoEn | fecha: false }} }@if (i.revisadoPor) { · revisó {{ i.revisadoPor }} }</small> }
                    @if (i.observacion) { <br /><small>Observación: {{ i.observacion }}</small> }</div>
                    @if (a.puede.presentarInforme && i.id === siguienteInforme()?.id) {
                      <button class="btn chico" type="button" (click)="informeId.set(i.id); abrir('presentarInforme')">Presentar</button>
                    }</li>
                }
              </ul>
            </section>
          } @else if (a.puede.programarInformes) {
            <div class="aviso-banda" role="note" style="margin-top:1rem"><app-icono nombre="calendar-days" /><div>Es un acuerdo de seguimiento periódico.
              Programe los informes para que cada entrega tenga su vencimiento, estado y evidencia, sin crearlos a mano.</div></div>
          }
          <section class="tarjeta" style="margin-top:1rem">
            <div class="tarjeta-cab"><h2>Historial</h2></div>
            <ol class="linea">
              @for (e of eventos(); track $index) {
                <li><span class="ico" [class.ok]="e.tono === 'ok'" [class.mal]="e.tono === 'mal'"><app-icono [nombre]="e.icono" [tam]="14" /></span>
                  <div><b>{{ e.titulo }}</b><small> · {{ e.fecha | fecha }}</small>@if (e.detalle) { <br /><span>{{ e.detalle }}</span> }</div></li>
              }
            </ol>
          </section>
        </div>
        <div>
          <section class="tarjeta">
            <dl class="datos">
              <dt>Órgano</dt><dd>{{ a.organo }}</dd>
              <dt>Sesión</dt><dd>{{ a.sesion }} ({{ a.sesionTipo === 'Ordinaria' ? 'ordinaria' : 'extraordinaria' }}) · {{ a.fechaSesion | fecha: false }}</dd>
              <dt>Artículo</dt><dd>{{ a.articulo }}</dd>
              <dt>Tipo</dt><dd>{{ nombreTipo(a.tipo) }}</dd>
              <dt>Tema</dt><dd>{{ a.tema ?? '—' }}</dd>
              <dt>Votación</dt><dd>{{ a.votosFavor ?? '—' }} a favor · {{ a.votosContra ?? '—' }} en contra{{ a.votantesContra ? ' (' + a.votantesContra + ')' : '' }}</dd>
              <dt>Firmeza</dt><dd>{{ a.firme ? 'En firme' + (a.firmeEn ? ' desde el ' : '') : 'Pendiente (acta sin aprobar)' }}@if (a.firme && a.firmeEn) { {{ a.firmeEn | fecha: false }} }</dd>
              @if (a.excepcionFirmeza) { <dt>Excepción</dt><dd>{{ a.excepcionFirmeza }}</dd> }
              <dt>Vence</dt><dd>{{ a.estado === 'Suspendido' && a.venceEn ? 'Plazo congelado' : a.venceEn ? (a.venceEn | fecha: false) : (a.plazoTipo === 'SinPlazo' ? 'Sin plazo' : a.plazoDias + ' días hábiles al comunicarse') }}
                @if (a.venceOriginal && a.venceOriginal !== a.venceEn) { <br /><small class="tenue">Original: {{ a.venceOriginal | fecha: false }}</small> }</dd>
              <dt>Acceso</dt><dd>{{ a.nivelAcceso === 'CON' ? 'Confidencial' : a.nivelAcceso === 'RES' ? 'Restringido' : a.nivelAcceso === 'PUB' ? 'Público' : 'Interno' }}</dd>
              @if (a.expedienteId) { <dt>Expediente</dt><dd><a [routerLink]="['/expedientes', a.expedienteId]">{{ a.expediente }}</a></dd> }
              <dt>Recordatorios</dt><dd>{{ a.recordatorios }}</dd>
              @if (a.portal.organoPublica) {
                <dt>Portal</dt><dd>{{ a.portal.publicado ? 'Publicado en transparencia' : a.portal.retirado ? 'Retirado' : 'No se publica' }}
                  @if (a.portal.retirado) { <br /><small class="tenue">{{ a.portal.motivo }}@if (a.portal.retiradoPor) { · {{ a.portal.retiradoPor }} }</small> }</dd>
              }
            </dl>
          </section>
          <section class="tarjeta" style="margin-top:1rem">
            <div class="tarjeta-cab"><h2>Responsables</h2></div>
            <ul class="lista-sim">
              @for (r of a.asignaciones; track r.id) {
                <li><div><b>{{ r.nombre }}</b>{{ r.principal ? '' : ' (corresponsable)' }}<br />
                  <small class="tenue">{{ r.unidad ?? 'Sin unidad' }} · {{ r.acuseEn ? 'acusó el ' : r.notificadoEn ? 'sin acuse' : 'sin comunicar' }}@if (r.acuseEn) { {{ r.acuseEn | fecha: false }} }</small></div>
                  @if (a.puede.asignar && (a.asignaciones.length > 1 || !a.comunicadoEn)) {
                    <button class="btn fantasma chico" type="button" (click)="quitar(r.id)" [attr.aria-label]="'Quitar a ' + r.nombre"><app-icono nombre="x" [tam]="14" /></button>
                  }</li>
              } @empty { <li class="tenue">Sin responsable.</li> }
            </ul>
          </section>
          @if (a.relaciones.length) {
            <section class="tarjeta" style="margin-top:1rem">
              <div class="tarjeta-cab"><h2>Otros acuerdos</h2></div>
              <ul class="lista-sim">
                @for (r of a.relaciones; track r.id) {
                  <li><div><small class="tenue">{{ relacionAcuerdo(r) }}</small><br />
                    <a [routerLink]="['/acuerdos', r.otroId]">{{ r.numero }}</a>{{ r.titulo ? ' · ' + r.titulo : '' }}
                    @if (r.nota) { <br /><small>{{ r.nota }}</small> }</div>
                    @if (a.puede.relacionar && (r.tipo === 'Modifica' || r.tipo === 'Aclara')) {
                      <button class="btn fantasma chico" type="button" (click)="quitarRelacion(r.id)" aria-label="Quitar relación"><app-icono nombre="x" [tam]="14" /></button>
                    }</li>
                }
              </ul>
            </section>
          }
          @if (a.recursos.length) {
            <section class="tarjeta" style="margin-top:1rem">
              <div class="tarjeta-cab"><h2>Recursos</h2></div>
              <ul class="lista-sim">
                @for (r of a.recursos; track r.id) {
                  <li><div><b>{{ recurso(r.tipo) }}</b><br />
                    <small class="tenue">{{ r.recurrente }} · {{ r.fecha | fecha: false }}{{ r.suspendeEjecucion ? ' · suspensivo' : '' }}</small><br />
                    @if (r.resultado) { <span>Resuelto: {{ resultado(r.resultado) }}{{ r.resueltoEn ? ' el ' : '' }}@if (r.resueltoEn) { {{ r.resueltoEn | fecha: false }} }</span> }
                    @else { <span class="tenue">En trámite</span> }</div></li>
                }
              </ul>
            </section>
          }
          <section class="tarjeta" style="margin-top:1rem">
            <div class="tarjeta-cab"><h2>Documentos</h2></div>
            <ul class="lista-sim">
              @if (a.actaDocumentoId) { <li><div><small class="tenue">Acta de la sesión</small><br /><a [routerLink]="['/documentos', a.actaDocumentoId]">Ver acta</a></div></li> }
              @for (v of a.vinculos; track v.id) {
                <li><div><small class="tenue">{{ relacion(v.relacion) }}</small><br />
                  @if (v.puedeVer) { <a [routerLink]="['/documentos', v.documentoId]">{{ v.codigo }} · {{ v.titulo }}</a> } @else { {{ v.codigo }} <small class="tenue">(sin acceso)</small> }</div>
                  @if (a.puede.editar || a.puede.asignar) { @if (v.relacion !== 'Oficio') {
                    <button class="btn fantasma chico" type="button" (click)="desvincular(v.id)" aria-label="Quitar vínculo"><app-icono nombre="x" [tam]="14" /></button> } }</li>
              } @empty { @if (!a.actaDocumentoId) { <li class="tenue">Sin documentos vinculados.</li> } }
            </ul>
          </section>
        </div>
      </div>

      <dialog #dlg aria-labelledby="tit-dlg" style="width:min(38rem, 96vw)">
        <form (submit)="$event.preventDefault(); enviar()" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-dlg">{{ tituloDialogo() }}</h2></div>
            <button class="cerrar" type="button" (click)="cerrar()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            @switch (modo()) {
              @case ('avance') {
                <fieldset class="campo opciones-si-no"><legend>¿Qué registra?</legend>
                  <label><input type="radio" name="fin" [checked]="!finalizar()" (change)="finalizar.set(false)" />Un avance</label>
                  <label><input type="radio" name="fin" [checked]="finalizar()" (change)="finalizar.set(true)" />Finalizado: pasa a validación de la Secretaría</label></fieldset>
                @if (!finalizar()) {
                  <label class="campo"><span>Porcentaje de avance</span>
                    <span class="rango"><input type="range" name="pct" min="0" max="95" step="5" [ngModel]="porcentaje()" (ngModelChange)="porcentaje.set(+$event)" />
                      <output>{{ porcentaje() }} %</output></span>
                    @if (err()['porcentaje']; as e) { <small class="error-campo">{{ e }}</small> }</label>
                }
                <label class="campo"><span>{{ finalizar() ? 'Respuesta' : 'Comentario' }}</span>
                  <textarea name="com" rows="4" maxlength="2000" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea>
                  @if (err()['comentario']; as e) { <small class="error-campo">{{ e }}</small> }</label>
                <div class="campo"><span>Evidencia (opcional)</span>
                  <app-selector name="doc" [fuente]="documentos" placeholder="Busque un documento registrado" [ngModel]="documento()" (ngModelChange)="documento.set($event)" />
                  @if (err()['documentoId']; as e) { <small class="error-campo">{{ e }}</small> } @else { <small class="ayuda">Regístrelo primero en Documentos y búsquelo aquí por código o título.</small> }</div>
              }
              @case ('validar') {
                <fieldset class="campo opciones-si-no"><legend>Resultado</legend>
                  <label><input type="radio" name="ok" [checked]="aprobar()" (change)="aprobar.set(true)" />Cumplido</label>
                  <label><input type="radio" name="ok" [checked]="!aprobar()" (change)="aprobar.set(false)" />Devolver con observaciones</label></fieldset>
                <label class="campo"><span>{{ aprobar() ? 'Observación (opcional)' : 'Motivo de la devolución' }}</span>
                  <textarea name="mot" rows="3" maxlength="1000" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea>
                  @if (err()['motivo']; as e) { <small class="error-campo">{{ e }}</small> }</label>
              }
              @case ('prorroga') {
                @if (siguienteInforme(); as inf) {
                  <p class="ayuda">Se corre solo el informe {{ inf.numero }} (vence el {{ inf.vence | fecha: false }}); los demás conservan su fecha.</p>
                }
                <label class="campo"><span>Nueva fecha</span><input type="date" name="fecha" [ngModel]="fecha()" (ngModelChange)="fecha.set($event)" />
                  @if (err()['fecha']; as e) { <small class="error-campo">{{ e }}</small> }</label>
                <label class="campo"><span>Motivo</span><textarea name="mot" rows="3" maxlength="1000" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea>
                  @if (err()['motivo']; as e) { <small class="error-campo">{{ e }}</small> }</label>
              }
              @case ('suspender') {
                <p>El acuerdo deja de correr: no genera avisos ni cuenta como vencido. Los responsables reciben un aviso.</p>
                <label class="campo"><span>Motivo y acuerdo del órgano que ordena la suspensión</span>
                  <textarea name="mot" rows="3" maxlength="1000" placeholder="Ej.: suspendido por el acuerdo JD-2-42-2026 mientras se resuelve el recurso" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea>
                  @if (err()['motivo']; as e) { <small class="error-campo">{{ e }}</small> }</label>
              }
              @case ('reactivar') {
                <p>El acuerdo vuelve a su estado anterior y el plazo corre desde hoy con los días hábiles que le quedaban al suspenderse.</p>
                <label class="campo"><span>Nota (opcional)</span><textarea name="mot" rows="2" maxlength="1000" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea></label>
              }
              @case ('resolver') {
                <label class="campo"><span>Motivo del rechazo</span><textarea name="mot" rows="3" maxlength="1000" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea>
                  @if (err()['motivo']; as e) { <small class="error-campo">{{ e }}</small> }</label>
              }
              @case ('comunicar') {
                <p>Se avisa en la bandeja y por correo a cada responsable, empieza a correr el plazo y se emite el oficio de comunicación en el expediente del acuerdo.</p>
                @if (!a.firme) {
                  <div class="aviso-banda" role="note"><app-icono nombre="triangle-alert" /><div>El acuerdo no está en firme. Solo se comunica antes con una justificación, que queda en la bitácora.</div></div>
                  <label class="campo"><span>Justificación</span><textarea name="exc" rows="3" maxlength="1000" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea></label>
                }
              }
              @case ('asignar') {
                <div class="campo"><span>Persona</span>
                  <app-selector name="per" [fuente]="personas" placeholder="Busque a la persona" [ngModel]="persona()" (ngModelChange)="persona.set($event)" />
                  @if (err()['usuarioId']; as e) { <small class="error-campo">{{ e }}</small> }</div>
                <label class="casilla"><input type="checkbox" name="prin" [ngModel]="principal()" (ngModelChange)="principal.set($event)" />Responsable principal</label>
              }
              @case ('vincular') {
                <div class="campo"><span>Documento</span>
                  <app-selector name="doc" [fuente]="documentos" placeholder="Busque por código o título" [ngModel]="documento()" (ngModelChange)="documento.set($event)" />
                  @if (err()['documentoId']; as e) { <small class="error-campo">{{ e }}</small> }</div>
                @if (a.puede.asignar) {
                  <label class="campo"><span>Relación</span><select name="rel" [ngModel]="relacionSel()" (ngModelChange)="relacionSel.set($event)">
                    <option value="Soporte">Soporte</option><option value="Acta">Acta</option><option value="Evidencia">Evidencia</option></select></label>
                }
              }
              @case ('recurso') {
                <div class="rejilla-campos">
                  <label class="campo"><span>Tipo</span><select name="trec" [ngModel]="tipoRecurso()" (ngModelChange)="tipoRecurso.set($event)">
                    @for (t of tiposRecurso; track t) { <option [value]="t">{{ recurso(t) }}</option> }</select></label>
                  <label class="campo"><span>Fecha de presentación</span><input type="date" name="frec" [ngModel]="fecha()" (ngModelChange)="fecha.set($event)" />
                    @if (err()['fecha']; as e) { <small class="error-campo">{{ e }}</small> }</label>
                </div>
                <label class="campo"><span>Quién lo interpone</span><input name="recu" maxlength="200" [ngModel]="recurrente()" (ngModelChange)="recurrente.set($event)" />
                  @if (err()['recurrente']; as e) { <small class="error-campo">{{ e }}</small> }</label>
                <label class="campo"><span>Qué alega (opcional)</span><textarea name="det" rows="3" maxlength="2000" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea></label>
                <div class="campo"><span>Escrito del recurso (opcional)</span>
                  <app-selector name="doc" [fuente]="documentos" placeholder="Busque el documento registrado" [ngModel]="documento()" (ngModelChange)="documento.set($event)" />
                  @if (err()['documentoId']; as e) { <small class="error-campo">{{ e }}</small> }</div>
                <label class="casilla"><input type="checkbox" name="susp" [ngModel]="suspende()" (ngModelChange)="suspende.set($event)" />Suspende la ejecución del acuerdo mientras se resuelve</label>
                @if (suspende()) { <small class="ayuda">El plazo queda congelado y se avisa a los responsables. Al resolverse, se reactiva solo si nada más lo mantiene suspendido.</small> }
              }
              @case ('resolverRecurso') {
                <fieldset class="campo opciones-si-no"><legend>Resultado</legend>
                  <label><input type="radio" name="res" [checked]="resultadoSel() === 'Rechazado'" (change)="resultadoSel.set('Rechazado'); archivar.set(false)" />Rechazado</label>
                  <label><input type="radio" name="res" [checked]="resultadoSel() === 'AcogidoParcialmente'" (change)="resultadoSel.set('AcogidoParcialmente')" />Acogido parcialmente</label>
                  <label><input type="radio" name="res" [checked]="resultadoSel() === 'Acogido'" (change)="resultadoSel.set('Acogido')" />Acogido</label></fieldset>
                <label class="campo"><span>Lo que resolvió el órgano</span><textarea name="reso" rows="3" maxlength="2000" placeholder="Ej.: acuerdo JD-3-43-2026, que rechaza el recurso y mantiene el avalúo" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea>
                  @if (err()['resolucion']; as e) { <small class="error-campo">{{ e }}</small> }</label>
                <div class="campo"><span>Documento de la resolución (opcional)</span>
                  <app-selector name="doc" [fuente]="documentos" placeholder="Busque el documento registrado" [ngModel]="documento()" (ngModelChange)="documento.set($event)" /></div>
                @if (resultadoSel() !== 'Rechazado') {
                  <label class="casilla"><input type="checkbox" name="arch" [ngModel]="archivar()" (ngModelChange)="archivar.set($event)" />Deja el acuerdo sin efecto: se archiva y se avisa a los responsables</label>
                  @if (err()['archivarAcuerdo']; as e) { <small class="error-campo">{{ e }}</small> }
                }
              }
              @case ('relacionar') {
                <p>Registre que este acuerdo ({{ a.numero }}) cambia un acuerdo anterior. El otro acuerdo mostrará la relación en su ficha.</p>
                <div class="rejilla-campos">
                  <label class="campo"><span>Este acuerdo…</span><select name="trel" [ngModel]="tipoRel()" (ngModelChange)="tipoRel.set($event)">
                    <option value="Modifica">Modifica</option><option value="Aclara">Aclara</option><option value="Revoca">Revoca</option><option value="Deroga">Deroga</option></select></label>
                  <label class="campo"><span>…el acuerdo número</span><input name="num" maxlength="40" placeholder="JD-5-40-2026" [ngModel]="numeroRel()" (ngModelChange)="numeroRel.set($event)" />
                    @if (err()['numero']; as e) { <small class="error-campo">{{ e }}</small> }</label>
                </div>
                @if (tipoRel() === 'Revoca' || tipoRel() === 'Deroga') {
                  <div class="aviso-banda" role="note"><app-icono nombre="triangle-alert" /><div>El acuerdo anterior queda sin efecto: si seguía en curso, se archiva y se avisa a sus responsables. No se puede deshacer.</div></div>
                }
                <label class="campo"><span>Nota (opcional)</span><textarea name="nota" rows="2" maxlength="500" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea></label>
              }
              @case ('corregir') {
                <p>Para errores materiales (de transcripción, cálculo o nombre) en un acuerdo ya comunicado. La versión actual se conserva y sigue consultable.</p>
                <label class="campo"><span>Título</span><input name="tit" maxlength="200" [ngModel]="tituloCorr()" (ngModelChange)="tituloCorr.set($event)" />
                  @if (err()['titulo']; as e) { <small class="error-campo">{{ e }}</small> }</label>
                <label class="campo"><span>Texto del acuerdo</span><textarea name="txt" rows="6" maxlength="20000" [ngModel]="textoCorr()" (ngModelChange)="textoCorr.set($event)"></textarea>
                  @if (err()['texto']; as e) { <small class="error-campo">{{ e }}</small> }</label>
                <label class="campo"><span>Considerandos</span><textarea name="cons" rows="3" maxlength="20000" [ngModel]="consCorr()" (ngModelChange)="consCorr.set($event)"></textarea></label>
                <label class="campo"><span>Justificación</span><textarea name="jus" rows="2" maxlength="1000" placeholder="Cuál es el error, qué dice el acta y quién lo advirtió" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea>
                  @if (err()['justificacion']; as e) { <small class="error-campo">{{ e }}</small> }</label>
              }
              @case ('trasladar') {
                <p>Si la persona es de su misma unidad, el traslado se aplica de una vez. Si es de otra unidad, lo aprueba la Secretaría del órgano.</p>
                <div class="campo"><span>Trasladar a</span>
                  <app-selector name="per" [fuente]="personas" placeholder="Busque a la persona" [ngModel]="persona()" (ngModelChange)="persona.set($event)" />
                  @if (err()['destinoId']; as e) { <small class="error-campo">{{ e }}</small> }</div>
                <label class="campo"><span>Motivo</span><textarea name="mot" rows="3" maxlength="1000" placeholder="Por qué el acuerdo le corresponde a esa persona" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea>
                  @if (err()['motivo']; as e) { <small class="error-campo">{{ e }}</small> }</label>
              }
              @case ('rechazarTraslado') {
                <label class="campo"><span>Motivo del rechazo</span><textarea name="mot" rows="3" maxlength="1000" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea>
                  @if (err()['motivo']; as e) { <small class="error-campo">{{ e }}</small> }</label>
              }
              @case ('programar') {
                <p>Cada informe tiene su propio vencimiento, estado y evidencia. El acuerdo vence con el próximo informe pendiente, y los avisos y el escalamiento se aplican a cada uno.</p>
                <div class="rejilla-campos">
                  <label class="campo"><span>Periodicidad</span><select name="peri" [ngModel]="periodicidadSel()" (ngModelChange)="periodicidadSel.set($event)">
                    @for (p of periodicidades; track p) { <option [value]="p">{{ periodicidad(p) }}</option> }</select></label>
                  <label class="campo"><span>Hasta</span><input type="date" name="fin" [ngModel]="fecha()" (ngModelChange)="fecha.set($event)" />
                    @if (err()['fin']; as e) { <small class="error-campo">{{ e }}</small> }</label>
                </div>
                @if (a.informes.length) { <small class="ayuda">Los informes ya presentados, revisados o vencidos se conservan; los pendientes futuros se vuelven a calcular.</small> }
              }
              @case ('presentarInforme') {
                <label class="campo"><span>Informe</span><textarea name="inf" rows="5" maxlength="2000" placeholder="Qué se hizo en el periodo y qué falta" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea>
                  @if (err()['comentario']; as e) { <small class="error-campo">{{ e }}</small> }</label>
                <div class="campo"><span>Documento del informe (opcional)</span>
                  <app-selector name="doc" [fuente]="documentos" placeholder="Busque un documento registrado" [ngModel]="documento()" (ngModelChange)="documento.set($event)" />
                  @if (err()['documentoId']; as e) { <small class="error-campo">{{ e }}</small> }</div>
              }
              @case ('devolverInforme') {
                <label class="campo"><span>Qué falta en el informe</span><textarea name="obs" rows="3" maxlength="1000" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea>
                  @if (err()['observacion']; as e) { <small class="error-campo">{{ e }}</small> }</label>
              }
              @case ('portal') {
                @if (a.portal.retirado) {
                  <p>El acuerdo vuelve a mostrarse en el portal de transparencia, solo con sus campos públicos.</p>
                  <label class="campo"><span>Nota (opcional)</span><textarea name="mot" rows="2" maxlength="1000" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea></label>
                } @else {
                  <p>El acuerdo deja de mostrarse en el portal de transparencia. La justificación queda en la bitácora y se puede volver a publicar.</p>
                  <label class="campo"><span>Justificación</span><textarea name="mot" rows="3" maxlength="1000" placeholder="Ej.: lo ordena la resolución de la Sala Constitucional n.º …" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea>
                    @if (err()['motivo']; as e) { <small class="error-campo">{{ e }}</small> }</label>
                }
              }
              @case ('recordar') {
                <label class="campo"><span>Mensaje (opcional)</span><textarea name="msg" rows="4" maxlength="2000" [ngModel]="texto()" (ngModelChange)="texto.set($event)"
                  placeholder="Si lo deja en blanco, se envía un texto con el número y el vencimiento."></textarea></label>
                <label class="casilla"><input type="checkbox" name="copia" [ngModel]="copia()" (ngModelChange)="copia.set($event)" />Con copia a la jefatura de la unidad responsable</label>
              }
            }
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="cerrar()">Cancelar</button>
            <button class="btn" type="submit" [disabled]="enviando()">{{ boton() }}</button></div>
        </form>
      </dialog>
    } @else if (error()) {
      <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }} <a routerLink="/acuerdos">Volver</a></div></div>
    } @else { <p class="tenue">Cargando…</p> }
  `,
})
export class AcuerdoFicha {
  readonly id = input.required<string>();
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');

  protected readonly personas = fuentePersonas(this.http);
  protected readonly documentos = fuenteDocumentos(this.http);
  protected readonly f = signal<Ficha | null>(null);
  protected readonly error = signal('');
  protected readonly modo = signal<Modo>('avance');
  protected readonly err = signal<Record<string, string>>({});
  protected readonly enviando = signal(false);
  protected readonly texto = signal('');
  protected readonly porcentaje = signal(0);
  protected readonly finalizar = signal(false);
  protected readonly documento = signal<string | null>(null);
  protected readonly aprobar = signal(true);
  protected readonly fecha = signal('');
  protected readonly persona = signal<string | null>(null);
  protected readonly principal = signal(false);
  protected readonly relacionSel = signal('Soporte');
  protected readonly copia = signal(false);
  protected readonly prorrogaId = signal('');
  protected readonly recursoId = signal('');
  protected readonly trasladoId = signal('');
  protected readonly tiposRecurso = Object.keys(RECURSO) as TipoRecurso[];
  protected readonly tipoRecurso = signal<TipoRecurso>('Revision');
  protected readonly recurrente = signal('');
  protected readonly suspende = signal(false);
  protected readonly resultadoSel = signal<'Rechazado' | 'AcogidoParcialmente' | 'Acogido'>('Rechazado');
  protected readonly archivar = signal(false);
  protected readonly tipoRel = signal<TipoRelacion>('Modifica');
  protected readonly numeroRel = signal('');
  protected readonly tituloCorr = signal('');
  protected readonly textoCorr = signal('');
  protected readonly consCorr = signal('');
  protected readonly informeId = signal('');
  protected readonly periodicidades = Object.keys(PERIODICIDAD) as Periodicidad[];
  protected readonly periodicidadSel = signal<Periodicidad>('Mensual');

  protected readonly pendientes = computed(() => (this.f()?.prorrogas ?? []).filter((p) => p.estado === 'Pendiente'));
  protected readonly recursosPendientes = computed(() => (this.f()?.recursos ?? []).filter((r) => !r.resultado));
  protected readonly informesPorRevisar = computed(() => (this.f()?.informes ?? []).filter((i) => i.estado === 'Presentado'));
  /** El responsable presenta en orden: primero el más antiguo que falta. */
  protected readonly siguienteInforme = computed(() => (this.f()?.informes ?? []).find((i) => i.estado === 'Pendiente' || i.estado === 'Devuelto') ?? null);
  protected readonly trasladosPendientes = computed(() => (this.f()?.traslados ?? []).filter((t) => t.estado === 'Pendiente'));
  protected readonly eventos = computed<Evento[]>(() => {
    const a = this.f();
    if (!a) return [];
    const l: Evento[] = [{ fecha: a.creadoEn, icono: a.origen === 'Ia' ? 'sparkles' : 'pen-line', titulo: a.origen === 'Ia' ? 'Registrado desde el acta (revisado por la Secretaría)' : 'Registrado' }];
    if (a.firmeEn) l.push({ fecha: a.firmeEn, icono: 'stamp', titulo: 'Quedó en firme' });
    if (a.comunicadoEn) l.push({ fecha: a.comunicadoEn, icono: 'send', titulo: 'Comunicado', detalle: a.venceEn ? `Vence el ${a.venceEn.split('-').reverse().join('/')}` : null });
    for (const r of a.asignaciones) if (r.acuseEn) l.push({ fecha: r.acuseEn, icono: 'check', titulo: `${r.nombre} acusó recibo` });
    for (const v of a.avances) l.push({ fecha: v.creadoEn, icono: v.tipo === 'Finalizacion' ? 'circle-check' : 'trending-up', titulo: v.tipo === 'Finalizacion' ? `${v.persona} lo dio por finalizado` : `${v.persona} registró ${v.porcentaje} %`, detalle: v.comentario });
    for (const p of a.prorrogas) {
      l.push({ fecha: p.creadoEn, icono: 'calendar-clock', titulo: `${p.persona} pidió prórroga al ${p.fechaPropuesta.split('-').reverse().join('/')}`, detalle: p.motivo });
      if (p.resueltoEn) l.push({ fecha: p.resueltoEn, icono: p.estado === 'Aprobada' ? 'circle-check' : 'circle-x', titulo: `Prórroga ${p.estado === 'Aprobada' ? 'aprobada' : 'rechazada'}`, detalle: p.motivoResolucion, tono: p.estado === 'Aprobada' ? 'ok' : 'mal' });
    }
    for (const v of a.validaciones) l.push({ fecha: v.creadoEn, icono: v.resultado === 'Aprobado' ? 'badge-check' : 'rotate-ccw', titulo: v.resultado === 'Aprobado' ? `${v.persona} validó el cumplimiento` : `${v.persona} lo devolvió`, detalle: v.motivo, tono: v.resultado === 'Aprobado' ? 'ok' : 'mal' });
    for (const x of a.suspensiones) {
      if (x.accion === 'acuerdo.informe_presentado' || x.accion === 'acuerdo.informe_revisado') {
        // Cada presentación y revisión queda en la bitácora: así se ven también las devoluciones de un informe que luego se aceptó.
        const n = /informe (\d+)/.exec(x.descripcion ?? '')?.[1] ?? '';
        const devuelto = (x.descripcion ?? '').startsWith('Se devolvió');
        if (x.accion === 'acuerdo.informe_presentado') {
          const texto = /Informe: ([\s\S]*)$/.exec(x.descripcion ?? '')?.[1] ?? null;
          l.push({ fecha: x.fecha, icono: 'file-text', titulo: `${x.persona ?? 'El responsable'} presentó el informe ${n}`, detalle: texto });
        } else {
          l.push({ fecha: x.fecha, icono: devuelto ? 'rotate-ccw' : 'circle-check', titulo: `Informe ${n} ${devuelto ? 'devuelto' : 'aceptado'}${x.persona ? ' por ' + x.persona : ''}`,
            detalle: devuelto ? (x.descripcion ?? '').replace(/^[^:]*: /, '') : null, tono: devuelto ? 'mal' : 'ok' });
        }
        continue;
      }
      l.push({ fecha: x.fecha, icono: x.accion === 'acuerdo.suspendido' ? 'pause' : 'play',
        titulo: `${x.accion === 'acuerdo.suspendido' ? 'Suspendido' : 'Reactivado'}${x.persona ? ' por ' + x.persona : ''}`, detalle: x.descripcion, tono: x.accion === 'acuerdo.suspendido' ? 'mal' : 'ok' });
    }
    for (const r of a.historialRecordatorios) l.push({ fecha: r.creadoEn, icono: r.tipo === 'Escalamiento' ? 'triangle-alert' : 'bell', titulo: r.tipo === 'Manual' ? `Recordatorio a ${r.destinatario}${r.copiaJefatura ? ' (con copia a la jefatura)' : ''}` : r.tipo === 'Escalamiento' ? `Escalado a ${r.destinatario}` : `Aviso automático a ${r.destinatario}`, detalle: r.mensaje });
    for (const r of a.recursos) {
      l.push({ fecha: r.creadoEn, icono: 'gavel', titulo: `${RECURSO[r.tipo]} de ${r.recurrente}${r.persona ? ' (registró ' + r.persona + ')' : ''}`, detalle: r.detalle, tono: r.suspendeEjecucion ? 'mal' : null });
      if (r.resueltoEn && r.resultado) l.push({ fecha: r.resueltoEn, icono: 'gavel', titulo: `${RECURSO[r.tipo]} ${RESULTADO[r.resultado]}`, detalle: r.resolucion, tono: r.resultado === 'Rechazado' ? 'ok' : 'mal' });
    }
    for (const v of a.versiones) l.push({ fecha: v.creadoEn, icono: 'pencil', titulo: `${v.persona} corrigió un error material (versión ${v.version} → ${v.version + 1})`, detalle: v.justificacion });
    for (const t of a.traslados) {
      l.push({ fecha: t.creadoEn, icono: 'arrow-right-left', titulo: `${t.solicitante} ${t.directo ? 'trasladó' : 'pidió trasladar'} el acuerdo a ${t.destino}`, detalle: t.motivo });
      if (!t.directo && t.resueltoEn) l.push({ fecha: t.resueltoEn, icono: t.estado === 'Aprobado' ? 'circle-check' : 'circle-x', titulo: `Traslado ${t.estado === 'Aprobado' ? 'aprobado' : 'rechazado'}`, detalle: t.motivoResolucion, tono: t.estado === 'Aprobado' ? 'ok' : 'mal' });
    }
    const enBitacora = new Set(a.suspensiones.filter((x) => x.accion.startsWith('acuerdo.informe_')).map((x) => /informe (\d+)/.exec(x.descripcion ?? '')?.[1]));
    for (const i of a.informes.filter((x) => !enBitacora.has(String(x.numero)))) {
      if (i.presentadoEn) l.push({ fecha: i.presentadoEn, icono: 'file-text', titulo: `${i.presentadoPor ?? 'El responsable'} presentó el informe ${i.numero}`, detalle: i.comentario });
      if (i.revisadoEn && i.estado !== 'Presentado') l.push({ fecha: i.revisadoEn, icono: i.estado === 'Aceptado' ? 'circle-check' : 'rotate-ccw',
        titulo: `Informe ${i.numero} ${i.estado === 'Aceptado' ? 'aceptado' : 'devuelto'}${i.revisadoPor ? ' por ' + i.revisadoPor : ''}`, detalle: i.observacion, tono: i.estado === 'Aceptado' ? 'ok' : 'mal' });
    }
    if (a.portal.retirado && a.portal.retiradoEn) l.push({ fecha: a.portal.retiradoEn, icono: 'eye-off', titulo: `Retirado del portal${a.portal.retiradoPor ? ' por ' + a.portal.retiradoPor : ''}`, detalle: a.portal.motivo, tono: 'mal' });
    for (const r of a.relaciones) l.push({ fecha: r.creadoEn, icono: 'link', titulo: this.relacionAcuerdo(r) + ' ' + r.numero, detalle: r.nota, tono: (r.tipo === 'Revoca' || r.tipo === 'Deroga') && r.sentido === 'afectadoPor' ? 'mal' : null });
    return l.sort((x, y) => y.fecha.localeCompare(x.fecha));
  });

  constructor() {
    // Recarga al pasar de un acuerdo a otro (los enlaces entre acuerdos reutilizan este componente).
    effect(() => {
      this.id();
      untracked(() => { this.f.set(null); void this.cargar(); });
    });
  }

  protected nombreEstado = (e: EstadoAcuerdo) => NOMBRE_ESTADO[e] ?? e;
  protected nombreTipo = (t: TipoAcuerdo) => NOMBRE_TIPO[t] ?? t;
  protected sem = (s: Exclude<Semaforo, null>) => SEMAFORO[s];
  protected relacion = (r: string) => RELACION[r] ?? r;
  protected recurso = (t: TipoRecurso) => RECURSO[t] ?? t;
  protected resultado = (r: string) => RESULTADO[r] ?? r;
  protected periodicidad = (p: Periodicidad) => PERIODICIDAD[p] ?? p;
  protected estadoInforme = (e: EstadoInforme) => ESTADO_INFORME[e] ?? e;
  protected tonoInforme(i: Informe): string {
    if (i.estado === 'Aceptado') return 'verde';
    if (i.estado === 'Presentado') return 'ambar';
    return i.estado === 'Devuelto' || i.vence < hoyLocal() ? 'rojo' : '';
  }
  protected relacionAcuerdo = (r: { tipo: TipoRelacion; sentido: 'afecta' | 'afectadoPor' }) => RELACION_ACUERDO[r.tipo][r.sentido === 'afecta' ? 0 : 1];

  protected tituloDialogo(): string {
    return { avance: 'Registrar avance', validar: 'Validar cumplimiento', prorroga: 'Pedir prórroga', comunicar: 'Comunicar el acuerdo', asignar: 'Asignar responsable',
      vincular: 'Vincular documento', recordar: 'Enviar recordatorio', resolver: 'Rechazar prórroga', suspender: 'Suspender el acuerdo', reactivar: 'Reactivar el acuerdo',
      recurso: 'Registrar recurso', resolverRecurso: 'Resolución del recurso', relacionar: 'Relacionar con otro acuerdo', corregir: 'Corregir error material',
      trasladar: 'Trasladar el acuerdo', rechazarTraslado: 'Rechazar traslado', programar: 'Programar informes periódicos', presentarInforme: 'Presentar informe',
      devolverInforme: 'Devolver informe', portal: this.f()?.portal.retirado ? 'Volver a publicar en el portal' : 'Retirar del portal de transparencia' }[this.modo()];
  }

  protected boton(): string {
    return { avance: 'Guardar', validar: 'Confirmar', prorroga: 'Solicitar', comunicar: 'Comunicar', asignar: 'Asignar', vincular: 'Vincular', recordar: 'Enviar', resolver: 'Rechazar', suspender: 'Suspender', reactivar: 'Reactivar',
      recurso: 'Registrar', resolverRecurso: 'Guardar resolución', relacionar: 'Relacionar', corregir: 'Guardar corrección', trasladar: 'Trasladar', rechazarTraslado: 'Rechazar',
      programar: 'Programar', presentarInforme: 'Presentar', devolverInforme: 'Devolver', portal: this.f()?.portal.retirado ? 'Publicar' : 'Retirar' }[this.modo()];
  }

  private async cargar(): Promise<void> {
    try { this.f.set(await firstValueFrom(this.http.get<Ficha>(`/api/acuerdos/${this.id()}`))); this.error.set(''); }
    catch (e) { this.error.set(mensajeError(e)); }
  }

  protected abrir(m: Modo): void {
    this.modo.set(m); this.err.set({}); this.texto.set(''); this.documento.set(null); this.persona.set(null); this.principal.set(false); this.copia.set(false);
    this.finalizar.set(false); this.aprobar.set(true); this.fecha.set(''); this.relacionSel.set(this.f()?.puede.asignar ? 'Soporte' : 'Evidencia');
    this.porcentaje.set(Math.min(95, this.f()?.avance ?? 0));
    this.tipoRecurso.set('Revision'); this.recurrente.set(''); this.suspende.set(false); this.resultadoSel.set('Rechazado'); this.archivar.set(false);
    this.tipoRel.set('Modifica'); this.numeroRel.set('');
    this.periodicidadSel.set(this.f()?.periodicidad ?? 'Mensual');
    if (m === 'programar') this.fecha.set(this.f()?.finPeriodicidad ?? '');
    this.tituloCorr.set(this.f()?.titulo ?? ''); this.textoCorr.set(this.f()?.texto ?? ''); this.consCorr.set(this.f()?.considerandos ?? '');
    this.dlg()?.nativeElement.showModal();
  }

  protected cerrar(): void { this.dlg()?.nativeElement.close(); }

  protected async enviar(): Promise<void> {
    const id = this.id();
    const t = this.texto().trim() || null;
    const llamadas: Record<Modo, () => Promise<unknown>> = {
      avance: () => firstValueFrom(this.http.post(`/api/acuerdos/${id}/avances`, { porcentaje: this.finalizar() ? 100 : this.porcentaje(), comentario: t, documentoId: this.documento(), finalizar: this.finalizar() })),
      validar: () => firstValueFrom(this.http.post(`/api/acuerdos/${id}/validacion`, { aprobado: this.aprobar(), motivo: t })),
      prorroga: () => firstValueFrom(this.http.post(`/api/acuerdos/${id}/prorrogas`, { fecha: this.fecha() || null, motivo: t ?? '' })),
      resolver: () => firstValueFrom(this.http.post(`/api/acuerdos/${id}/prorrogas/${this.prorrogaId()}/resolver`, { aprobada: false, motivo: t })),
      comunicar: () => firstValueFrom(this.http.post(`/api/acuerdos/${id}/comunicar`, { excepcion: t })),
      asignar: () => firstValueFrom(this.http.post(`/api/acuerdos/${id}/asignaciones`, { usuarioId: this.persona(), principal: this.principal() })),
      vincular: () => firstValueFrom(this.http.post(`/api/acuerdos/${id}/vinculos`, { documentoId: this.documento(), relacion: this.relacionSel() })),
      recordar: () => firstValueFrom(this.http.post<{ enviados: number }>('/api/acuerdos/recordatorios', { acuerdos: [id], mensaje: t, copiaJefatura: this.copia() })),
      suspender: () => firstValueFrom(this.http.post(`/api/acuerdos/${id}/suspension`, { motivo: t ?? '' })),
      reactivar: () => firstValueFrom(this.http.post(`/api/acuerdos/${id}/reactivacion`, { nota: t })),
      recurso: () => firstValueFrom(this.http.post(`/api/acuerdos/${id}/recursos`, { tipo: this.tipoRecurso(), fecha: this.fecha() || null, recurrente: this.recurrente().trim(),
        detalle: t, documentoId: this.documento(), suspendeEjecucion: this.suspende() })),
      resolverRecurso: () => firstValueFrom(this.http.post(`/api/acuerdos/${id}/recursos/${this.recursoId()}/resolucion`, { resultado: this.resultadoSel(), resolucion: t,
        documentoId: this.documento(), archivarAcuerdo: this.resultadoSel() !== 'Rechazado' && this.archivar() })),
      relacionar: () => firstValueFrom(this.http.post(`/api/acuerdos/${id}/relaciones`, { numero: this.numeroRel().trim(), tipo: this.tipoRel(), nota: t })),
      corregir: () => firstValueFrom(this.http.post(`/api/acuerdos/${id}/correccion`, { titulo: this.tituloCorr(), texto: this.textoCorr(), considerandos: this.consCorr() || null, justificacion: t })),
      trasladar: () => firstValueFrom(this.http.post<{ aplicado: boolean }>(`/api/acuerdos/${id}/traslados`, { destinoId: this.persona(), motivo: t })),
      rechazarTraslado: () => firstValueFrom(this.http.post(`/api/acuerdos/${id}/traslados/${this.trasladoId()}/resolucion`, { aprobado: false, motivo: t })),
      programar: () => firstValueFrom(this.http.post<{ informes: number }>(`/api/acuerdos/${id}/periodicidad`, { periodicidad: this.periodicidadSel(), fin: this.fecha() || null })),
      presentarInforme: () => firstValueFrom(this.http.post(`/api/acuerdos/${id}/informes/${this.informeId()}`, { comentario: t, documentoId: this.documento() })),
      devolverInforme: () => firstValueFrom(this.http.post(`/api/acuerdos/${id}/informes/${this.informeId()}/revision`, { aceptado: false, observacion: t })),
      portal: () => firstValueFrom(this.http.post(`/api/acuerdos/${id}/portal`, { retirar: !this.f()?.portal.retirado, motivo: t })),
    };
    this.enviando.set(true);
    this.err.set({});
    try {
      const r = await llamadas[this.modo()]();
      if (this.modo() === 'recordar' && (r as { enviados: number }).enviados === 0) { this.avisos.aviso('No se envió: el acuerdo no está en curso o no tiene responsable.'); return; }
      if (this.modo() === 'trasladar') this.avisos.ok((r as { aplicado: boolean }).aplicado ? 'Acuerdo trasladado.' : 'Traslado enviado a la Secretaría para su aprobación.');
      else if (this.modo() === 'relacionar' && (r as { archivado: boolean }).archivado) this.avisos.ok(`Relación registrada: el acuerdo ${(r as { anterior: string }).anterior} quedó sin efecto y se archivó.`);
      else if (this.modo() === 'programar') this.avisos.ok(`Se programaron ${(r as { informes: number }).informes} informes.`);
      else if (this.modo() === 'portal') this.avisos.ok(this.f()?.portal.retirado ? 'El acuerdo volvió a publicarse en el portal.' : 'El acuerdo se retiró del portal.');
      else this.avisos.ok('Listo.');
      this.cerrar();
      await this.cargar();
    } catch (e) {
      const c = erroresCampo(e);
      if (Object.keys(c).length) this.err.set(c); else this.avisos.error(mensajeError(e));
    } finally { this.enviando.set(false); }
  }

  /** Certificación del acuerdo, sellada, con su estado de firmeza; queda vinculada al acuerdo. */
  protected async certificar(): Promise<void> {
    const destino = prompt('¿A solicitud de quién se extiende la certificación? (opcional)');
    if (destino === null) return;
    try {
      const r = await firstValueFrom(this.http.post<{ codigo: string }>(`/api/acuerdos/${this.id()}/certificacion`, { destino: destino.trim() || null }));
      this.avisos.ok(`Certificación ${r.codigo} emitida: está en los documentos vinculados.`);
      await this.cargar();
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async acusar(): Promise<void> {
    try { await firstValueFrom(this.http.post(`/api/acuerdos/${this.id()}/acuse`, {})); await this.cargar(); }
    catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async resolver(pid: string, aprobada: boolean): Promise<void> {
    try { await firstValueFrom(this.http.post(`/api/acuerdos/${this.id()}/prorrogas/${pid}/resolver`, { aprobada, motivo: null })); this.avisos.ok('Prórroga aprobada.'); await this.cargar(); }
    catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async resolverTraslado(tid: string, aprobado: boolean): Promise<void> {
    try { await firstValueFrom(this.http.post(`/api/acuerdos/${this.id()}/traslados/${tid}/resolucion`, { aprobado, motivo: null })); this.avisos.ok('Traslado aprobado.'); await this.cargar(); }
    catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async aceptarInforme(iid: string): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.post<{ cumplido: boolean }>(`/api/acuerdos/${this.id()}/informes/${iid}/revision`, { aceptado: true, observacion: null }));
      this.avisos.ok(r.cumplido ? 'Informe aceptado: era el último, el acuerdo quedó cumplido.' : 'Informe aceptado.');
      await this.cargar();
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async quitarRelacion(rid: string): Promise<void> {
    try { await firstValueFrom(this.http.delete(`/api/acuerdos/${this.id()}/relaciones/${rid}`)); await this.cargar(); }
    catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async quitar(aid: string): Promise<void> {
    try { await firstValueFrom(this.http.delete(`/api/acuerdos/${this.id()}/asignaciones/${aid}`)); await this.cargar(); }
    catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async desvincular(vid: string): Promise<void> {
    try { await firstValueFrom(this.http.delete(`/api/acuerdos/${this.id()}/vinculos/${vid}`)); await this.cargar(); }
    catch (e) { this.avisos.error(mensajeError(e)); }
  }
}
