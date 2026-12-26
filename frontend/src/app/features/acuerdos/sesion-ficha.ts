import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, input, signal, untracked, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { EditorOficinaComponente } from '@shared/editor-oficina';
import { Selector } from '@shared/selector';
import {
  Asistente, EstadoAsistencia, EstadoPunto, FichaSesion, Mayoria, ModalidadSesion, NOMBRE_ASISTENCIA, NOMBRE_ESTADO_ACTA, NOMBRE_ESTADO_PUNTO, NOMBRE_ESTADO_SESION,
  NOMBRE_MAYORIA, NOMBRE_MODALIDAD, NOMBRE_SENTIDO, NOMBRE_TIPO_PUNTO, PASOS, Punto, Sentido, TIPOS_PUNTO, TipoAsistente, TipoPunto, TipoSesion, TipoVotacion, Votacion,
  aHora, ahora, hora, pasoActual,
} from './actas-modelo';
import { NIVELES, NOMBRE_TIPO, TIPOS, TipoAcuerdo, fuenteDocumentos, fuentePersonas } from './modelo';
import { TranscripcionSesion } from './transcripcion-sesion';

import { preguntar } from '@shared/pregunta';
type Pestana = 'preparacion' | 'asistencia' | 'desarrollo' | 'acta' | 'expediente';
type Dialogo = 'punto' | 'urgente' | 'documento' | 'convocar' | 'iniciar' | 'votar' | 'finalizar' | 'circular' | 'cancelar' | 'observacion' | 'resolver' | 'intervencion' | 'retirar';

interface FilaVoto { usuarioId: string; nombre: string; sentido: Sentido; razonamiento: string }

type AccionGuia = 'capitulos' | 'punto' | 'convocar' | 'asistencia' | 'iniciar' | 'desarrollo' | 'finalizar' | 'circular' | 'acta' | 'observar' | 'emitir'
  | 'revisar' | 'asentar' | 'firmar';
interface Guia { texto: string; accion?: AccionGuia; boton?: string; icono?: string; hecho?: boolean }

/** Fecha local de hoy, «aaaa-mm-dd». */
function hoyIso(): string {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

/** «2026-12-22» → «22/12/2026». */
const fechaCorta = (f: string): string => f.split('-').reverse().join('/');

/** Pestaña que conviene abrir según el momento de la sesión. */
function pestanaInicial(d: FichaSesion): Pestana {
  const s = d.sesion;
  if (s.estado === 'EnCurso') return 'desarrollo';
  if (s.estado === 'Programada' || s.estado === 'Convocada') return 'preparacion';
  if (s.estado === 'Cancelada') return 'preparacion';
  return 'acta';
}

/**
 * Ficha de una sesión: preparación (datos, orden del día y convocatoria), asistencia y quórum, desarrollo (deliberación,
 * intervenciones y votaciones que generan los acuerdos), acta (borrador, observaciones, aprobación, firmas y asiento) y expediente.
 */
@Component({
  selector: 'app-sesion-ficha',
  imports: [FormsModule, RouterLink, Icono, FechaPipe, Selector, EditorOficinaComponente, TranscripcionSesion],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(window:beforeunload)': 'antesDeSalir($event)' },
  styles: `
    .sf-pasos { list-style: none; margin: 0 0 1rem; padding: 0; display: flex; flex-wrap: wrap; gap: .35rem; }
    .sf-pasos li { display: inline-flex; align-items: center; gap: .3rem; font-size: .74rem; font-weight: 600; padding: .25rem .6rem; border-radius: 99px;
      background: var(--sup-2, #eef2f8); color: var(--texto-tenue, #64748b); }
    .sf-pasos li.hecho { background: #dcfce7; color: #166534; }
    .sf-pasos li.actual { background: var(--marino, #1d2958); color: #fff; }
    :host-context(.oscuro) .sf-pasos li.hecho { background: #123d24; color: #bbf7d0; }
    .sf-meta { display: flex; flex-wrap: wrap; gap: .3rem 1rem; font-size: .84rem; color: var(--texto-suave, #334155); margin-top: .35rem; }
    .sf-meta span { display: inline-flex; gap: .3rem; align-items: center; }
    .sf-bloques { display: grid; gap: 1rem; }
    .sf-cap { margin: 1.1rem 0 .4rem; font-size: .78rem; font-weight: 700; letter-spacing: .06em; text-transform: uppercase; color: var(--texto-tenue, #64748b); }
    .sf-punto { border: 1px solid var(--borde-suave, #e2e7f0); border-radius: 10px; padding: .75rem .9rem; margin-bottom: .6rem; }
    .sf-punto.retirado { opacity: .6; }
    .sf-punto-cab { display: flex; gap: .6rem; align-items: flex-start; justify-content: space-between; flex-wrap: wrap; }
    .sf-punto-cab h3 { font-size: .95rem; margin: 0; overflow-wrap: anywhere; }
    .sf-punto p { margin: .3rem 0 0; font-size: .85rem; color: var(--texto-suave, #334155); white-space: pre-line; overflow-wrap: anywhere; }
    .chip-est { display: inline-flex; align-items: center; gap: .25rem; font-size: .72rem; font-weight: 600; padding: .08rem .45rem; border-radius: 99px; background: var(--sup-2, #eef2f8); color: var(--texto-suave, #334155); white-space: nowrap; }
    .chip-est.ok { background: #dcfce7; color: #166534; } .chip-est.mal { background: #fee2e2; color: #991b1b; } .chip-est.aviso { background: #fef3c7; color: #92400e; }
    :host-context(.oscuro) .chip-est.ok { background: #123d24; color: #bbf7d0; } :host-context(.oscuro) .chip-est.mal { background: #4c1d1d; color: #fecaca; }
    :host-context(.oscuro) .chip-est.aviso { background: #44330f; color: #fde68a; }
    .sf-quorum { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 9rem), 1fr)); gap: .6rem; }
    .sf-quorum div { border: 1px solid var(--borde-suave, #e2e7f0); border-radius: 10px; padding: .55rem .75rem; }
    .sf-quorum b { display: block; font-size: 1.35rem; font-variant-numeric: tabular-nums; }
    .sf-quorum small { color: var(--texto-tenue, #64748b); font-size: .74rem; }
    .sf-asis td { vertical-align: top; }
    .sf-asis input, .sf-asis select { min-height: 34px; font-size: .8rem; padding: .3rem .45rem; width: 100%; box-sizing: border-box; border: 1px solid var(--borde-control, #cbd5e1); border-radius: 8px; background: var(--blanco, #fff); color: inherit; }
    .sf-asis td.c { text-align: center; }
    .sf-interv { list-style: none; margin: .5rem 0 0; padding: 0; }
    .sf-interv li { padding: .4rem 0; border-top: 1px dashed var(--borde-suave, #e2e7f0); font-size: .85rem; display: flex; gap: .5rem; justify-content: space-between; }
    .sf-interv li > div { min-width: 0; overflow-wrap: anywhere; white-space: pre-line; }
    .sf-vot { margin-top: .6rem; padding: .6rem .75rem; border-radius: 8px; background: var(--niebla, #f6f8fb); font-size: .84rem; }
    .sf-vot .fila { display: flex; gap: .5rem; flex-wrap: wrap; align-items: center; justify-content: space-between; }
    .sf-votos { display: grid; gap: .35rem; }
    .sf-votos .v { display: grid; grid-template-columns: minmax(8rem, 1fr) auto; gap: .35rem .8rem; align-items: center; padding: .4rem 0; border-top: 1px solid var(--borde-suave, #e2e7f0); }
    .sf-votos .v .op { display: flex; gap: .7rem; flex-wrap: wrap; font-size: .82rem; }
    .sf-votos .v input[type=text] { grid-column: 1 / -1; }
    .sf-res { display: flex; gap: .8rem; flex-wrap: wrap; align-items: center; font-size: .85rem; padding: .5rem .7rem; border-radius: 8px; background: var(--niebla, #f6f8fb); }
    .lista-sim { list-style: none; margin: 0; padding: 0; }
    .lista-sim li { display: flex; gap: .5rem; align-items: center; justify-content: space-between; padding: .5rem 0; border-top: 1px solid var(--borde, #e2e7f0); flex-wrap: wrap; }
    .lista-sim li > div { min-width: 0; overflow-wrap: anywhere; }
    .sf-firmas li b { font-weight: 600; }
    .sf-nota-word { display: flex; gap: .4rem; align-items: flex-start; margin: .2rem 0 .6rem; font-size: .85rem; color: var(--texto-tenue, #5b6474); }
    .sf-nota-word app-icono { flex: none; margin-top: .15rem; color: var(--aviso, #b45309); }
    .sf-editor { margin-top: .8rem; }
    textarea.largo { min-height: 9rem; }
    .sf-guia { display: flex; gap: .7rem; align-items: center; flex-wrap: wrap; padding: .7rem .9rem; margin-bottom: 1rem; border-radius: 10px;
      border: 1px solid #bfdbfe; background: #eff6ff; color: #1e3a8a; font-size: .9rem; }
    .sf-guia > div { flex: 1 1 16rem; min-width: 0; }
    :host-context(.oscuro) .sf-guia { background: #1e2a4a; border-color: #2c3f6b; color: #dbeafe; }
    .sf-sucio { display: inline-block; width: .5rem; height: .5rem; border-radius: 50%; background: #d97706; margin-left: .2rem; }
    .sf-asis select { min-width: 8.5rem; }
    .sf-asis td:first-child { min-width: 9rem; }
    .sf-asis td:nth-child(2) { min-width: 8rem; }
  `,
  template: `
    @if (f(); as d) {
      <div class="pagina-cab">
        <div><div class="ceja"><a routerLink="/acuerdos/sesiones">Sesiones y actas</a></div>
          <h1>{{ d.sesion.titulo }}</h1>
          <div class="sf-meta">
            <span><app-icono nombre="landmark" [tam]="14" />{{ d.organo.nombre }}</span>
            <span><app-icono nombre="calendar" [tam]="14" />{{ d.sesion.fecha | fecha: false }}{{ d.sesion.horaConvocada ? ' · ' + h(d.sesion.horaConvocada) : '' }}</span>
            <span><app-icono [nombre]="d.sesion.modalidad === 'Presencial' ? 'map-pin' : 'monitor'" [tam]="14" />{{ nombreModalidad[d.sesion.modalidad] }}{{ d.sesion.lugar ? ' · ' + d.sesion.lugar : '' }}</span>
            <span><app-icono nombre="users" [tam]="14" />{{ d.quorum.integrantes }} integrantes · quórum {{ d.quorum.requerido }}</span>
          </div>
        </div>
        <div class="fila-btn">
          @if (d.sesion.estado !== 'Programada' && d.sesion.estado !== 'Convocada' && d.sesion.estado !== 'Cancelada') {
            <button class="btn sec" type="button" (click)="verActa()"><app-icono nombre="file-down" [tam]="16" />{{ d.sesion.estadoActa === 'EnRedaccion' || d.sesion.estadoActa === 'EnRevision' ? 'Borrador del acta' : 'Acta (PDF)' }}</button>
          }
          @if (d.puede.gestionar) {
            @switch (d.sesion.estado) {
              @case ('Programada') {
                <button class="btn sec" type="button" (click)="abrir('cancelar')"><app-icono nombre="circle-x" [tam]="16" />Cancelar</button>
                <!-- Antes del día de la sesión lo que sigue es convocar; ese día, iniciarla. -->
                <button class="btn" [class.sec]="esElDia()" type="button" (click)="abrir('convocar')"><app-icono nombre="send" [tam]="16" />Convocar</button>
                <button class="btn" [class.sec]="!esElDia()" type="button" (click)="abrirIniciar()"><app-icono nombre="play" [tam]="16" />Iniciar sesión</button>
              }
              @case ('Convocada') {
                <button class="btn sec" type="button" (click)="abrir('cancelar')"><app-icono nombre="circle-x" [tam]="16" />Cancelar</button>
                <button class="btn sec" type="button" (click)="abrir('convocar')"><app-icono nombre="send" [tam]="16" />Actualizar convocatoria</button>
                <button class="btn" type="button" (click)="abrirIniciar()"><app-icono nombre="play" [tam]="16" />Iniciar sesión</button>
              }
              @case ('EnCurso') { <button class="btn" type="button" (click)="horaSel.set(ahoraHm()); abrir('finalizar')"><app-icono nombre="pause" [tam]="16" />Levantar la sesión</button> }
            }
            @if (d.sesion.estadoActa === 'EnRedaccion') { <button class="btn" type="button" (click)="abrir('circular')"><app-icono nombre="send" [tam]="16" />Circular borrador</button> }
            @if (d.sesion.estadoActa === 'Aprobada' && !d.sesion.actaDocumentoId && d.sesion.consecutivo > 0) { <button class="btn" type="button" (click)="emitir()"><app-icono nombre="signature" [tam]="16" />Emitir para firma</button> }
            @if (d.sesion.estadoActa === 'Firmada') { <button class="btn" type="button" (click)="asentar()"><app-icono nombre="book-text" [tam]="16" />Asentar en el libro</button> }
          }
          @if (d.sesion.actaDocumentoId && d.sesion.estadoActa === 'Aprobada') {
            <a class="btn" [routerLink]="['/documentos', d.sesion.actaDocumentoId]"><app-icono nombre="signature" [tam]="16" />Firmar el acta</a>
          }
        </div>
      </div>

      <ol class="sf-pasos" aria-label="Avance de la sesión y su acta">
        @for (p of pasos; track p.clave; let i = $index) {
          <li [class.hecho]="i < paso()" [class.actual]="i === paso()" [attr.aria-current]="i === paso() ? 'step' : null">
            @if (i < paso()) { <app-icono nombre="check" [tam]="12" /> }{{ p.texto }}</li>
        }
      </ol>

      @if (d.sesion.estado === 'Cancelada') {
        <div class="aviso-banda error" role="status" style="margin-bottom:1rem"><app-icono nombre="circle-x" /><div><b>Sesión cancelada.</b> {{ d.sesion.motivoCancelacion }}</div></div>
      }
      @if (guia(); as g) {
        <div class="sf-guia" role="status">
          <app-icono [nombre]="g.hecho ? 'circle-check' : 'compass'" />
          <div><b>{{ g.hecho ? 'Listo:' : 'Siguiente paso:' }}</b> {{ g.texto }}</div>
          @if (g.accion; as a) {
            @if (a === 'firmar') { <a class="btn chico" [routerLink]="['/documentos', d.sesion.actaDocumentoId]"><app-icono nombre="signature" [tam]="14" />Firmar el acta</a> }
            @else { <button class="btn chico" type="button" (click)="seguirGuia(a)" [disabled]="enviando()"><app-icono [nombre]="g.icono ?? 'arrow-right'" [tam]="14" />{{ g.boton }}</button> }
          }
        </div>
      }
      @if (d.aviso) { <div class="aviso-banda ok" role="status" style="margin-bottom:1rem"><app-icono nombre="circle-check" /><div>{{ d.aviso }}</div></div> }
      @for (a of advertencias(); track a) {
        <div class="aviso-banda aviso" role="status" style="margin-bottom:.6rem"><app-icono nombre="triangle-alert" /><div>{{ a }}</div></div>
      }

      <div class="pestanas" role="tablist" aria-label="Secciones de la sesión" style="margin:.6rem 0 1rem">
        @for (p of pestanas; track p.v) {
          <button type="button" role="tab" [attr.aria-selected]="pestanaSel() === p.v" (click)="pestanaSel.set(p.v)"><app-icono [nombre]="p.i" [tam]="14" />{{ p.t }}
            @if (p.v === 'acta' && pendientesObs()) { <span class="n">{{ pendientesObs() }}</span> }
            @if ((p.v === 'asistencia' && asisSucia()) || (p.v === 'preparacion' && datosSucios()) || (p.v === 'desarrollo' && deliberacionSucia())) {
              <span class="sf-sucio" title="Cambios sin guardar" aria-label="cambios sin guardar"></span> }</button>
        }
      </div>

      @switch (pestanaSel()) {
        @case ('preparacion') {
          <div class="sf-bloques">
            <section class="tarjeta">
              <div class="tarjeta-cab"><div><h2>Datos de la sesión</h2><p>Número {{ d.sesion.numero }} · {{ nombreEstado[d.sesion.estado] }}{{ d.sesion.convocadaEn ? ' · convocada el ' + (d.sesion.convocadaEn | fecha) : '' }}</p></div>
                @if (datosAbiertos()) {
                  <div class="fila-btn">
                    @if (datosSucios()) { <span class="chip-est aviso">Cambios sin guardar</span> }
                    <button class="btn chico" [class.sec]="!datosSucios()" type="button" (click)="guardarDatos()" [disabled]="enviando() || !datosSucios()"><app-icono nombre="save" [tam]="14" />Guardar datos</button>
                  </div> }</div>
              <div class="rejilla r-3">
                <label class="campo"><span>Número</span><input [disabled]="!editableDatos()" maxlength="20" [ngModel]="dNumero()" (ngModelChange)="dNumero.set($event)" /></label>
                <label class="campo"><span>Tipo</span><select [disabled]="!editableDatos()" [ngModel]="dTipo()" (ngModelChange)="dTipo.set($event)">
                  <option value="Ordinaria">Ordinaria</option><option value="Extraordinaria">Extraordinaria</option></select></label>
                <label class="campo"><span>Fecha</span><input type="date" [disabled]="!editableDatos()" [ngModel]="dFecha()" (ngModelChange)="dFecha.set($event)" /></label>
                <label class="campo"><span>Hora convocada</span><input type="time" [disabled]="!datosAbiertos()" [ngModel]="dHora()" (ngModelChange)="dHora.set($event)" /></label>
                <label class="campo"><span>Modalidad</span><select [disabled]="!datosAbiertos()" [ngModel]="dModalidad()" (ngModelChange)="dModalidad.set($event)">
                  <option value="Presencial">Presencial</option><option value="Virtual">Virtual</option><option value="Hibrida">Híbrida</option></select></label>
                <label class="campo"><span>Preside</span><select [disabled]="!datosAbiertos()" [ngModel]="dPreside()" (ngModelChange)="dPreside.set($event)">
                  <option value="">Presidencia del órgano</option>@for (m of d.miembros; track m.usuarioId) { <option [value]="m.usuarioId">{{ m.nombre }}{{ m.cargo ? ' · ' + m.cargo : '' }}</option> }</select></label>
              </div>
              <div class="rejilla r-2" style="margin-top:.6rem">
                <label class="campo"><span>Lugar</span><input [disabled]="!datosAbiertos()" maxlength="300" [ngModel]="dLugar()" (ngModelChange)="dLugar.set($event)" /></label>
                <label class="campo"><span>Enlace de la plataforma</span><input [disabled]="!datosAbiertos()" maxlength="500" [ngModel]="dEnlace()" (ngModelChange)="dEnlace.set($event)" placeholder="https://…" /></label>
              </div>
            </section>

            <section class="tarjeta">
              <div class="tarjeta-cab"><div><h2>Orden del día</h2>
                <p>Capítulo I: orden del día; capítulo II: actas; del III en adelante, los temas. Cada punto es un artículo del acta (NTN-006).</p></div>
                @if (d.puede.gestionar) {
                  <div class="fila-btn">
                    @if (planificada()) {
                      <button class="btn sec chico" type="button" (click)="seguimiento()"><app-icono nombre="list-checks" [tam]="14" />Seguimiento de acuerdos</button>
                      <button class="btn sec chico" type="button" (click)="renumerar()"><app-icono nombre="list-ordered" [tam]="14" />Renumerar</button>
                      <button class="btn chico" type="button" (click)="abrirPunto(null)"><app-icono nombre="plus" [tam]="14" />Punto</button>
                    }
                    @if (d.sesion.estado === 'EnCurso') { <button class="btn chico" type="button" (click)="abrirUrgente()"><app-icono nombre="plus" [tam]="14" />Asunto urgente</button> }
                  </div>
                }</div>
              @for (g of capitulos(); track g.capitulo) {
                <div class="sf-cap">Capítulo {{ g.romano }}</div>
                @for (p of g.puntos; track p.id) {
                  <div class="sf-punto" [class.retirado]="p.estado === 'Retirado'">
                    <div class="sf-punto-cab">
                      <div><h3>Artículo {{ p.numero }}. {{ p.titulo }}</h3>
                        <small class="tenue">{{ nombreTipoPunto[p.tipo] }}{{ p.expositor ? ' · presenta ' + p.expositor : '' }}</small>
                        @if (p.urgente) { <span class="chip-est aviso" style="margin-left:.4rem">Urgente (art. 54.4)</span> }
                        @if (p.estado !== 'Pendiente') { <span class="chip-est" [class.ok]="p.estado === 'Conocido'" [class.mal]="p.estado === 'Retirado'" style="margin-left:.4rem">{{ nombreEstadoPunto[p.estado] }}</span> }</div>
                      @if (d.puede.redactar) {
                        <div class="fila-btn">
                          @if (planificada()) {
                            <button class="btn fantasma chico" type="button" (click)="mover(p, -1)" [attr.aria-label]="'Subir el punto ' + p.numero"><app-icono nombre="chevron-up" [tam]="14" /></button>
                            <button class="btn fantasma chico" type="button" (click)="mover(p, 1)" [attr.aria-label]="'Bajar el punto ' + p.numero"><app-icono nombre="chevron-down" [tam]="14" /></button>
                          }
                          <button class="btn fantasma chico" type="button" (click)="abrirDocumento(p.id)" [attr.aria-label]="'Documento para el punto ' + p.numero"><app-icono nombre="paperclip" [tam]="14" /></button>
                          <button class="btn fantasma chico" type="button" (click)="abrirPunto(p)" [attr.aria-label]="'Editar el punto ' + p.numero"><app-icono nombre="pencil" [tam]="14" /></button>
                          @if (planificada()) { <button class="btn fantasma chico" type="button" (click)="quitarPunto(p)" [attr.aria-label]="'Quitar el punto ' + p.numero"><app-icono nombre="trash-2" [tam]="14" /></button> }
                        </div>
                      }
                    </div>
                    @if (p.descripcion) { <p>{{ p.descripcion }}</p> }
                    @if (docsDe(p.id).length) {
                      <div class="chips" style="margin-top:.4rem">@for (x of docsDe(p.id); track x.id) { <a class="chip" [routerLink]="['/documentos', x.documentoId]"><app-icono nombre="file-text" [tam]="12" />{{ x.codigo }}</a> }</div>
                    }
                  </div>
                }
              } @empty { <p class="tenue">Sin puntos.</p> }
            </section>
          </div>
        }

        @case ('asistencia') {
          <div class="sf-bloques">
            <section class="tarjeta">
              <div class="tarjeta-cab"><div><h2>Quórum</h2><p>Mayoría absoluta de los integrantes con voto; en segunda convocatoria, la tercera parte (art. 53 LGAP).</p></div>
                <span class="chip-est" [class.ok]="presentesConVoto() >= requerido()" [class.mal]="presentesConVoto() < requerido()">
                  <app-icono [nombre]="presentesConVoto() >= requerido() ? 'circle-check' : 'triangle-alert'" [tam]="12" />{{ presentesConVoto() >= requerido() ? 'Hay quórum' : 'Sin quórum' }}</span></div>
              <div class="sf-quorum">
                <div><b>{{ d.quorum.integrantes }}</b><small>Integrantes con voto</small></div>
                <div><b>{{ presentesConVoto() }}</b><small>Presentes con voto</small></div>
                <div><b>{{ requerido() }}</b><small>Requeridos{{ d.sesion.segundaConvocatoria ? ' (2.ª convocatoria)' : '' }}</small></div>
                <div><b>{{ d.quorum.segunda }}</b><small>En segunda convocatoria</small></div>
                <div><b>{{ d.quorum.dosTercios }}</b><small>Dos tercios (firmeza)</small></div>
              </div>
            </section>
            <section class="tarjeta">
              <div class="tarjeta-cab"><div><h2>Registro de asistencia</h2><p>En orden jerárquico. Quien asiste a distancia indica desde dónde se conecta (cantón y provincia).</p></div>
                @if (d.puede.redactar) {
                  <div class="fila-btn">
                    <button class="btn sec chico" type="button" (click)="todosPresentes()"><app-icono nombre="user-check" [tam]="14" />Todos presentes</button>
                    <button class="btn sec chico" type="button" (click)="agregarAsistente('Invitado')"><app-icono nombre="user-plus" [tam]="14" />Invitado</button>
                    <button class="btn sec chico" type="button" (click)="agregarAsistente('Funcionario')"><app-icono nombre="user-plus" [tam]="14" />Funcionario</button>
                    @if (asisSucia()) { <span class="chip-est aviso">Cambios sin guardar</span> }
                    <button class="btn chico" type="button" (click)="guardarAsistencia()" [disabled]="enviando() || !asisSucia()"><app-icono nombre="save" [tam]="14" />Guardar</button>
                  </div>
                }</div>
              <div class="tabla-envoltura"><table class="tabla sf-asis">
                <thead><tr><th>Persona</th><th>Cargo</th><th>Asistencia</th><th>Modalidad</th>@if (hayVirtual()) { <th>Ubicación</th> }<th>Ingreso</th><th>Salida</th><th>Voto</th><th></th></tr></thead>
                <tbody>
                  @for (a of asistencia(); track $index; let i = $index) {
                    <tr>
                      <td>@if (a.tipo === 'Miembro') { <b>{{ a.nombre }}</b> } @else {
                          <input [disabled]="!d.puede.redactar" [ngModel]="a.nombre" (ngModelChange)="cambiarAsis(i, 'nombre', $event)" aria-label="Nombre" />
                          <small class="tenue">{{ a.tipo }}</small> }</td>
                      <td><input [disabled]="!d.puede.redactar" [ngModel]="a.cargo" (ngModelChange)="cambiarAsis(i, 'cargo', $event)" aria-label="Cargo" /></td>
                      <td><select [disabled]="!d.puede.redactar" [ngModel]="a.estado" (ngModelChange)="cambiarAsis(i, 'estado', $event)" aria-label="Asistencia">
                          @for (e of estadosAsis; track e) { <option [value]="e">{{ nombreAsistencia[e] }}</option> }</select>
                        @if (a.estado === 'AusenteJustificado') { <input style="margin-top:.3rem" [disabled]="!d.puede.redactar" placeholder="Justificación" [ngModel]="a.justificacion" (ngModelChange)="cambiarAsis(i, 'justificacion', $event)" aria-label="Justificación" /> }</td>
                      <td><select [disabled]="!d.puede.redactar || a.estado !== 'Presente'" [ngModel]="a.modalidad" (ngModelChange)="cambiarAsis(i, 'modalidad', $event)" aria-label="Modalidad">
                          <option value="Presencial">Presencial</option><option value="Virtual">Virtual</option></select></td>
                      @if (hayVirtual()) {
                        <td>@if (a.modalidad === 'Virtual' && a.estado === 'Presente') {
                            <input [disabled]="!d.puede.redactar" placeholder="Cantón, provincia" [ngModel]="a.ubicacion" (ngModelChange)="cambiarAsis(i, 'ubicacion', $event)" aria-label="Ubicación" /> }</td>
                      }
                      <td><input type="time" [disabled]="!d.puede.redactar || a.estado !== 'Presente'" [ngModel]="h(a.horaIngreso)" (ngModelChange)="cambiarAsis(i, 'horaIngreso', $event)" aria-label="Hora de ingreso" /></td>
                      <td><input type="time" [disabled]="!d.puede.redactar || a.estado !== 'Presente'" [ngModel]="h(a.horaSalida)" (ngModelChange)="cambiarAsis(i, 'horaSalida', $event)" aria-label="Hora de salida" /></td>
                      <td class="c">@if (a.tipo === 'Miembro') { <input type="checkbox" style="width:auto;min-height:0" [disabled]="!d.puede.redactar" [ngModel]="a.conVoto" (ngModelChange)="cambiarAsis(i, 'conVoto', $event)" aria-label="Con voto" /> }</td>
                      <td>@if (d.puede.redactar && a.tipo !== 'Miembro') {
                        <button class="btn fantasma chico" type="button" (click)="quitarAsistente(i)" [attr.aria-label]="'Quitar a ' + a.nombre"><app-icono nombre="x" [tam]="14" /></button> }</td>
                    </tr>
                  }
                </tbody>
              </table></div>
            </section>
          </div>
        }

        @case ('desarrollo') {
          @if (d.sesion.estado === 'Programada' || d.sesion.estado === 'Convocada') {
            <div class="aviso-banda info"><app-icono nombre="info" /><div>El desarrollo se registra una vez iniciada la sesión, después de comprobar el quórum.</div></div>
          } @else {
            <p class="tenue" style="margin:0 0 .8rem">{{ d.organo.modalidadActa === 'TranscripcionLiteral'
              ? 'Las intervenciones se transcriben de forma literal (art. 56.2 LGAP); marque el minuto de la grabación para cotejarlas.'
              : 'Las intervenciones se consignan en un resumen fiel, cotejable con la grabación.' }}</p>
            @for (g of capitulos(); track g.capitulo) {
              <div class="sf-cap">Capítulo {{ g.romano }}</div>
              @for (p of g.puntos; track p.id) {
                @if (p.estado !== 'Retirado') {
                  <section class="tarjeta" style="margin-bottom:.8rem">
                    <div class="sf-punto-cab">
                      <div><h3>Artículo {{ p.numero }}. {{ p.titulo }}</h3><small class="tenue">{{ nombreTipoPunto[p.tipo] }}{{ p.expositor ? ' · presenta ' + p.expositor : '' }}</small></div>
                      @if (d.puede.redactar) {
                        <div class="fila-btn">
                          @if (d.sesion.estado === 'EnCurso') {
                            @switch (p.tipo) {
                              @case ('AprobacionOrdenDelDia') { <button class="btn chico" type="button" (click)="abrirVotar(p, 'OrdenDelDia')"><app-icono nombre="check" [tam]="14" />Votar el orden del día</button> }
                              @case ('AprobacionActas') { <button class="btn chico" type="button" (click)="abrirVotar(p, 'AprobacionActa')" [disabled]="!d.actasPendientes.length"><app-icono nombre="stamp" [tam]="14" />Aprobar actas</button> }
                              @default { <button class="btn chico" type="button" (click)="abrirVotar(p, 'Acuerdo')"><app-icono nombre="gavel" [tam]="14" />Votar acuerdo</button> }
                            }
                            <button class="btn sec chico" type="button" (click)="abrirVotar(p, 'Otro')">Otra votación</button>
                          }
                          <button class="btn sec chico" type="button" (click)="abrirIntervencion(p, null)"><app-icono nombre="message-square-quote" [tam]="14" />Intervención</button>
                        </div>
                      }
                    </div>
                    @if (p.descripcion) { <p class="tenue" style="white-space:pre-line;margin:.4rem 0 0;font-size:.85rem">{{ p.descripcion }}</p> }
                    <label class="campo" style="margin-top:.6rem"><span>Deliberación</span>
                      <textarea [disabled]="!d.puede.redactar" [ngModel]="deliberacion()[p.id] ?? p.deliberacion ?? ''" (ngModelChange)="cambiarDeliberacion(p.id, $event)"
                        (blur)="guardarDeliberacionAlSalir(p)" placeholder="Exposición y discusión del asunto"></textarea>
                      @if (d.puede.redactar) { <small class="ayuda">Se guarda sola al salir del campo.</small> }</label>
                    @if (d.puede.redactar) {
                      <div class="fila-btn" style="margin-top:.4rem">
                        @if (deliberacion()[p.id] !== undefined) { <button class="btn sec chico" type="button" (click)="guardarDeliberacion(p)"><app-icono nombre="save" [tam]="14" />Guardar deliberación</button> }
                        <label class="campo" style="flex-direction:row;display:flex;gap:.4rem;align-items:center"><span>Estado</span>
                          <select style="min-height:32px" [ngModel]="p.estado" (ngModelChange)="cambiarEstadoPunto(p, $event)">
                            @for (e of estadosPunto; track e) { <option [value]="e">{{ nombreEstadoPunto[e] }}</option> }</select></label>
                      </div>
                    }
                    @if (p.intervenciones.length) {
                      <ul class="sf-interv">
                        @for (i of p.intervenciones; track i.id) {
                          <li><div><b>{{ i.orador }}</b>{{ i.marcaTiempo ? ' [' + i.marcaTiempo + ']' : '' }}: {{ i.texto }}</div>
                            @if (d.puede.redactar) {
                              <div class="fila-btn" style="flex-wrap:nowrap">
                                <button class="btn fantasma chico" type="button" (click)="abrirIntervencion(p, i)" aria-label="Editar intervención"><app-icono nombre="pencil" [tam]="14" /></button>
                                <button class="btn fantasma chico" type="button" (click)="quitarIntervencion(i.id)" aria-label="Quitar intervención"><app-icono nombre="trash-2" [tam]="14" /></button>
                              </div> }</li>
                        }
                      </ul>
                    }
                    @for (v of votacionesDe(p.id); track v.id) {
                      <div class="sf-vot">
                        <div class="fila">
                          <div><b>{{ v.numeroEnActa ? 'Acuerdo ' + v.numeroEnActa + ' · ' : '' }}{{ v.objeto }}</b></div>
                          <div class="fila-btn">
                            <span class="chip-est" [class.ok]="v.resultado === 'Aprobada'" [class.mal]="v.resultado === 'Rechazada'">{{ v.resultado === 'Aprobada' ? 'Aprobado' : 'Rechazado' }}</span>
                            @if (v.firme) { <span class="chip-est ok">Firme</span> }
                            @if (v.votoCalidad) { <span class="chip-est aviso">Voto de calidad</span> }
                            @if (v.acuerdoId) { <a class="chip-est" [routerLink]="['/acuerdos', v.acuerdoId]">{{ v.acuerdoNumero }}</a> }
                            @if (d.puede.gestionar && d.sesion.estado === 'EnCurso' && v.tipo !== 'AprobacionActa' && v.tipo !== 'Urgencia') {
                              <button class="btn fantasma chico" type="button" (click)="anularVotacion(v)" aria-label="Anular votación"><app-icono nombre="undo-2" [tam]="14" /></button> }
                          </div>
                        </div>
                        <div style="margin-top:.3rem">{{ v.aFavor }} a favor · {{ v.enContra }} en contra{{ v.inhibidos ? ' · ' + v.inhibidos + ' inhibidos' : '' }} · {{ nombreMayoria[v.mayoria] }}</div>
                        <div class="tenue" style="font-size:.8rem;margin-top:.2rem">
                          @for (x of v.votos; track x.usuarioId; let ult = $last) { {{ x.nombre }}: {{ nombreSentido[x.sentido] }}{{ x.razonamiento ? ' («' + x.razonamiento + '»)' : '' }}{{ ult ? '' : ' · ' }} }</div>
                      </div>
                    }
                  </section>
                }
              }
            }
          }
        }

        @case ('acta') {
          <div class="sf-bloques">
            <section class="tarjeta">
              <div class="tarjeta-cab"><div><h2>Acta · {{ nombreActa[d.sesion.estadoActa] }}</h2>
                <p>{{ d.sesion.actaAprobada ? 'Aprobada' + (d.sesion.aprobadaEn ? ' en la sesión ' + d.sesion.aprobadaEn : '') + (d.sesion.actaAprobadaEn ? ' el ' + (d.sesion.actaAprobadaEn | fecha: false) : '') + '.'
                  : 'Se aprueba en la siguiente sesión ordinaria; hasta entonces sus acuerdos no están en firme, salvo los declarados firmes (art. 56.2 LGAP).' }}
                  @if (d.sesion.asiento) { Asentada en el tomo {{ d.sesion.tomo }}, asiento {{ d.sesion.asiento }}. }</p></div>
                @if (d.sesion.estado !== 'Programada' && d.sesion.estado !== 'Convocada' && d.sesion.estado !== 'Cancelada') {
                  <button class="btn sec chico" type="button" (click)="verActa()"><app-icono nombre="eye" [tam]="14" />Ver {{ d.sesion.actaAprobada ? 'acta' : 'borrador' }}</button> }</div>
              @if (d.sesion.actaCirculadaEn) { <p class="tenue" style="margin:0">Borrador circulado el {{ d.sesion.actaCirculadaEn | fecha }}{{ d.sesion.observacionesHasta ? '; observaciones hasta el ' + (d.sesion.observacionesHasta | fecha: false) : '' }}.</p> }
              @if (d.puede.gestionar && d.sesion.estadoActa !== 'Firmada' && d.sesion.estadoActa !== 'Asentada' && d.sesion.estado !== 'Programada' && d.sesion.estado !== 'Convocada') {
                <label class="campo" style="margin-top:.8rem"><span>Nota de corrección (se consigna antes de las firmas; no se enmienda el texto)</span>
                  <textarea maxlength="4000" [ngModel]="nota()" (ngModelChange)="nota.set($event)"></textarea></label>
                <div class="fila-btn" style="margin-top:.4rem"><button class="btn sec chico" type="button" (click)="guardarNota()"><app-icono nombre="save" [tam]="14" />Guardar nota</button></div>
              } @else if (d.sesion.notaCorreccion) { <p style="margin-top:.6rem"><b>Nota de corrección:</b> {{ d.sesion.notaCorreccion }}</p> }
            </section>

            @if (d.puede.gestionar && d.sesion.estado === 'Finalizada' && !d.sesion.actaAprobada) {
              @defer (on immediate) {
                <app-transcripcion-sesion [sesionId]="d.sesion.id" [puntos]="d.puntos" [asistentes]="d.asistentes" [actaEnWord]="d.sesion.actaEnWord"
                  [circulada]="!!d.sesion.actaCirculadaEn" (incorporado)="recargar()" />
              }
            }

            @if (d.sesion.actaEnWord || wordEditable()) {
              <section class="tarjeta">
                <div class="tarjeta-cab"><div><h2>Texto del acta en Word</h2>
                  <p>@if (d.sesion.actaEnWord) { La Secretaría depura el acta en Word{{ d.sesion.actaDocxGuardadoEn ? '; último guardado el ' + (d.sesion.actaDocxGuardadoEn | fecha) : '' }}. De este documento salen el borrador que se circula, el acta para firma y la que se publica en el portal. }
                    @else { El acta se arma sola con los datos de la sesión (asistencia, artículos, deliberación y votaciones).{{ wordEditable() && d.puede.gestionar && oficina() ? ' Pásela a Word para depurar la redacción mientras es borrador.' : '' }} }</p></div>
                  <div class="fila-btn">
                    @if (d.sesion.actaEnWord) {
                      <button class="btn sec chico" type="button" (click)="alternarEditor()" [disabled]="enviando()">
                        <app-icono [nombre]="editorAbierto() ? 'x' : wordEditable() && d.puede.gestionar ? 'pen-line' : 'eye'" [tam]="14" />{{ editorAbierto() ? 'Cerrar el editor' : wordEditable() && d.puede.gestionar ? 'Editar en Word' : 'Ver en Word' }}</button>
                      <button class="btn fantasma chico" type="button" (click)="descargarWord()"><app-icono nombre="file-down" [tam]="14" />Descargar .docx</button>
                    } @else if (wordEditable() && d.puede.gestionar && oficina()) {
                      <button class="btn chico" type="button" (click)="pasarAWord()" [disabled]="enviando()"><app-icono nombre="pen-line" [tam]="14" />Editar en Word</button>
                    }
                  </div></div>
                @if (d.sesion.actaEnWord && wordEditable() && d.puede.gestionar) {
                  <p class="sf-nota-word"><app-icono nombre="triangle-alert" [tam]="14" />Lo que cambie después en asistencia, deliberación o votaciones ya no pasa solo al acta: escríbalo en el Word o vuelva a generarlo.</p>
                  <div class="fila-btn">
                    <label class="btn fantasma chico"><app-icono nombre="upload" [tam]="14" />Subir .docx
                      <input type="file" hidden accept=".docx,application/vnd.openxmlformats-officedocument.wordprocessingml.document" (change)="subirWord($event)" /></label>
                    <button class="btn fantasma chico" type="button" (click)="regenerarWord()" [disabled]="enviando()"><app-icono nombre="refresh-cw" [tam]="14" />Volver a generar con los datos</button>
                    <button class="btn fantasma chico" type="button" (click)="descartarWord()" [disabled]="enviando()"><app-icono nombre="trash-2" [tam]="14" />Descartar el Word</button>
                  </div>
                }
                @if (editorAbierto() && d.sesion.actaEnWord) {
                  <app-editor-oficina class="sf-editor" [url]="urlEditor()" [recarga]="recargaEditor()" aria-label="Texto del acta" />
                }
              </section>
            }

            <section class="tarjeta">
              <div class="tarjeta-cab"><div><h2>Observaciones de los miembros</h2><p>Se resuelven antes de aprobar el acta. Las de forma no son recurso de revisión (art. 55.3 LGAP).</p></div>
                @if (d.puede.observar) { <button class="btn sec chico" type="button" (click)="abrir('observacion')"><app-icono nombre="message-square-quote" [tam]="14" />Hacer una observación</button> }</div>
              <ul class="lista-sim">
                @for (o of d.observaciones; track o.id) {
                  <li><div><b>{{ o.usuario }}</b> <small class="tenue">· {{ o.creadoEn | fecha }}</small><br />{{ o.texto }}
                      @if (o.respuesta) { <br /><small class="tenue">Respuesta: {{ o.respuesta }}</small> }</div>
                    <div class="fila-btn">
                      <span class="chip-est" [class.ok]="o.estado === 'Incorporada'" [class.mal]="o.estado === 'Rechazada'" [class.aviso]="o.estado === 'Pendiente'">{{ o.estado }}</span>
                      @if (d.puede.gestionar && o.estado === 'Pendiente') { <button class="btn sec chico" type="button" (click)="abrirResolver(o.id)">Resolver</button> }
                    </div></li>
                } @empty { <li class="tenue">Sin observaciones.</li> }
              </ul>
            </section>

            <section class="tarjeta">
              <div class="tarjeta-cab"><div><h2>Firmas</h2><p>Firman quien presidió y quienes votaron en contra (art. 56.3 LGAP){{ d.organo.firmaSecretariaEnActa ? ', y la Secretaría' : '' }}, con firma digital.</p></div>
                @if (d.sesion.actaDocumentoId) {
                  <div class="fila-btn">
                    <a class="btn sec chico" [routerLink]="['/documentos', d.sesion.actaDocumentoId]"><app-icono nombre="file-text" [tam]="14" />Documento del acta</a>
                    @if (d.sesion.estadoActa === 'Aprobada') { <button class="btn sec chico" type="button" (click)="revisarFirmas()"><app-icono nombre="refresh-cw" [tam]="14" />Revisar firmas</button> }
                  </div>
                }</div>
              @if (!d.sesion.actaDocumentoId) {
                <p class="tenue">{{ d.sesion.actaAprobada ? 'Emita el acta para recoger las firmas.' : 'Las firmas se recogen una vez aprobada el acta.' }}</p>
              } @else {
                <ul class="lista-sim sf-firmas">
                  @for (x of d.firmantes; track x.usuarioId) {
                    <li><div><b>{{ x.nombre }}</b> <small class="tenue">· {{ x.calidad }}</small></div>
                      <span class="chip-est" [class.ok]="x.firmo" [class.aviso]="!x.firmo"><app-icono [nombre]="x.firmo ? 'circle-check' : 'clock'" [tam]="12" />{{ x.firmo ? 'Firmó' : 'Pendiente' }}</span></li>
                  }
                </ul>
              }
            </section>

            @if (d.sesion.actaAprobada) {
              <section class="tarjeta">
                <div class="tarjeta-cab"><div><h2>Portal de transparencia</h2>
                  <p>@if (!d.organo.publicarEnPortal) { Este órgano no publica sus actas en el portal; se activa en Órganos colegiados. }
                    @else if (d.sesion.actaPublicadaEn) { Publicada el {{ d.sesion.actaPublicadaEn | fecha }}{{ d.sesion.estadoActa === 'Firmada' || d.sesion.estadoActa === 'Asentada' ? ', versión firmada.' : '. Al quedar firmada se sustituye por la versión firmada.' }} }
                    @else { El acta aprobada aún no está publicada en el portal. }</p></div>
                  <div class="fila-btn">
                    @if (d.sesion.actaPublicadaEn) { <a class="btn sec chico" href="/portal/acuerdos?vista=actas" target="_blank" rel="noopener"><app-icono nombre="link" [tam]="14" />Ver en el portal</a> }
                    @if (d.puede.gestionar && d.organo.publicarEnPortal) {
                      <button class="btn chico" [class.sec]="!!d.sesion.actaPublicadaEn" type="button" (click)="publicar()" [disabled]="enviando()"><app-icono nombre="upload" [tam]="14" />{{ d.sesion.actaPublicadaEn ? 'Volver a publicar' : 'Publicar en el portal' }}</button>
                      @if (d.sesion.actaPublicadaEn) { <button class="btn fantasma chico" type="button" (click)="abrir('retirar')"><app-icono nombre="eye-off" [tam]="14" />Retirar del portal</button> }
                    }
                  </div></div>
              </section>
            }
          </div>
        }

        @case ('expediente') {
          <section class="tarjeta">
            <div class="tarjeta-cab"><div><h2>Expediente de la sesión</h2><p>Convocatoria, documentos de cada punto y acta (NTN-001 y NTN-006). La grabación apoya la redacción y no integra el expediente del acta.</p></div>
              <div class="fila-btn">
                @if (d.sesion.expedienteId) { <a class="btn sec chico" [routerLink]="['/expedientes', d.sesion.expedienteId]"><app-icono nombre="folder-open" [tam]="14" />Abrir expediente</a> }
                @if (d.puede.gestionar) { <button class="btn chico" type="button" (click)="abrirDocumento(null)"><app-icono nombre="paperclip" [tam]="14" />Vincular documento</button> }
              </div></div>
            <ul class="lista-sim">
              @for (x of d.documentos; track x.id) {
                <li><div><a [routerLink]="['/documentos', x.documentoId]">{{ x.codigo }}</a> · {{ x.titulo }}<br />
                    <small class="tenue">{{ tipoDoc(x.tipo) }}{{ x.puntoId ? ' · artículo ' + numeroPunto(x.puntoId) : '' }}</small></div>
                  @if (d.puede.gestionar && x.tipo !== 'Acta' && x.tipo !== 'Convocatoria') {
                    <button class="btn fantasma chico" type="button" (click)="desvincular(x.id)" [attr.aria-label]="'Quitar ' + x.codigo"><app-icono nombre="x" [tam]="14" /></button> }</li>
              } @empty { <li class="tenue">Sin documentos.</li> }
            </ul>
          </section>
        }
      }
    } @else if (error()) {
      <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div>
    } @else { <p class="tenue">Cargando…</p> }

    <dialog #dlg aria-labelledby="tit-sf" [style.width]="dialogo() === 'votar' ? 'min(46rem, 96vw)' : 'min(36rem, 96vw)'">
      <form (submit)="$event.preventDefault(); confirmar()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-sf">{{ tituloDialogo() }}</h2></div>
          <button class="cerrar" type="button" (click)="cerrar()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          @if (errorDlg()) { <div class="aviso-banda error" role="alert" style="margin-bottom:.8rem"><app-icono nombre="circle-alert" /><div>{{ errorDlg() }}</div></div> }
          @switch (dialogo()) {
            @case ('punto') {
              <label class="campo"><span>Título</span><input name="tit" maxlength="300" [ngModel]="ptTitulo()" (ngModelChange)="ptTitulo.set($event)" /></label>
              <div class="rejilla r-3">
                <label class="campo"><span>Tipo</span><select name="tipo" [ngModel]="ptTipo()" (ngModelChange)="cambiarTipoPunto($event)">
                  @for (t of tiposPunto; track t) { <option [value]="t">{{ nombreTipoPunto[t] }}</option> }</select></label>
                <label class="campo"><span>Capítulo</span><input type="number" min="1" max="50" name="cap" [ngModel]="ptCapitulo()" (ngModelChange)="ptCapitulo.set($event)" />
                  <small class="ayuda">I: orden del día · II: actas · III en adelante: temas.</small></label>
                @if (puntoSel()) { <label class="campo"><span>Artículo</span><input name="num" maxlength="12" [ngModel]="ptNumero()" (ngModelChange)="ptNumero.set($event)" /></label> }
              </div>
              <label class="campo"><span>Presenta</span><input name="exp" maxlength="200" [ngModel]="ptExpositor()" (ngModelChange)="ptExpositor.set($event)" placeholder="Gerencia General, Asesoría Legal…" /></label>
              <label class="campo"><span>Descripción</span><textarea name="des" maxlength="4000" [ngModel]="ptDescripcion()" (ngModelChange)="ptDescripcion.set($event)"></textarea></label>
              @if (puntoSel()) {
                <label class="campo"><span>Estado</span><select name="est" [ngModel]="ptEstado()" (ngModelChange)="ptEstado.set($event)">
                  @for (e of estadosPunto; track e) { <option [value]="e">{{ nombreEstadoPunto[e] }}</option> }</select></label>
              }
            }
            @case ('urgente') {
              <div class="aviso-banda info" style="margin-bottom:.8rem"><app-icono nombre="info" /><div>Un asunto fuera del orden del día requiere que estén presentes al menos
                <b>{{ f()?.quorum.dosTercios }}</b> integrantes y que todos los presentes declaren la urgencia (art. 54.4 LGAP).</div></div>
              <label class="campo"><span>Asunto</span><input name="tit" maxlength="300" [ngModel]="ptTitulo()" (ngModelChange)="ptTitulo.set($event)" /></label>
              <label class="campo"><span>Tipo</span><select name="tipo" [ngModel]="ptTipo()" (ngModelChange)="ptTipo.set($event)">
                @for (t of tiposPunto; track t) { <option [value]="t">{{ nombreTipoPunto[t] }}</option> }</select></label>
              <label class="campo"><span>Descripción</span><textarea name="des" maxlength="4000" [ngModel]="ptDescripcion()" (ngModelChange)="ptDescripcion.set($event)"></textarea></label>
              <div class="sf-votos">
                <b style="font-size:.85rem">Declaratoria de urgencia</b>
                @for (v of votos(); track v.usuarioId; let i = $index) {
                  <div class="v"><span>{{ v.nombre }}</span>
                    <span class="op"><label><input type="radio" [name]="'u' + i" [checked]="v.sentido === 'AFavor'" (change)="votar(i, 'AFavor')" />A favor</label>
                      <label><input type="radio" [name]="'u' + i" [checked]="v.sentido === 'EnContra'" (change)="votar(i, 'EnContra')" />En contra</label></span></div>
                }
              </div>
            }
            @case ('documento') {
              <div class="campo"><span>Documento</span><app-selector name="doc" [fuente]="documentos" placeholder="Busque por código o título" [ngModel]="docSel()" (ngModelChange)="docSel.set($event)" /></div>
              <div class="rejilla r-2">
                <label class="campo"><span>Tipo</span><select name="tdoc" [ngModel]="docTipo()" (ngModelChange)="docTipo.set($event)">
                  <option value="Soporte">Soporte del punto</option><option value="Grabacion">Grabación</option><option value="Otro">Otro</option></select></label>
                <label class="campo"><span>Punto</span><select name="pdoc" [ngModel]="docPunto()" (ngModelChange)="docPunto.set($event)">
                  <option value="">De la sesión</option>@for (p of f()?.puntos ?? []; track p.id) { <option [value]="p.id">{{ p.numero }}. {{ p.titulo }}</option> }</select></label>
              </div>
            }
            @case ('convocar') {
              <p>Se genera la convocatoria con el orden del día, sellada, en el expediente de la sesión, y se avisa a cada miembro por la aplicación y por correo.</p>
              @if (f()?.sesion.tipo === 'Extraordinaria') { <div class="aviso-banda info" style="margin-bottom:.6rem"><app-icono nombre="info" /><div>Debe enviarse con al menos 24 horas de antelación (art. 52.2 LGAP).</div></div> }
              <label class="campo"><span>Mensaje adicional (opcional)</span><textarea name="msg" maxlength="2000" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea></label>
            }
            @case ('iniciar') {
              <div class="sf-res" style="margin-bottom:.8rem"><span><b>{{ presentesConVoto() }}</b> presentes con voto</span><span>Quórum: <b>{{ segunda() ? f()?.quorum.segunda : f()?.quorum.requerido }}</b></span>
                <span>de {{ f()?.quorum.integrantes }} integrantes</span></div>
              <label class="campo"><span>Hora de inicio</span><input type="time" name="hi" [ngModel]="horaSel()" (ngModelChange)="horaSel.set($event)" /></label>
              <label class="casilla"><input type="checkbox" name="seg" [ngModel]="segunda()" (ngModelChange)="segunda.set($event)" />Segunda convocatoria (24 horas después de la primera, o media hora en caso de urgencia: basta la tercera parte)</label>
              @if (requiereDispensa()) {
                <label class="casilla"><input type="checkbox" name="disp" [ngModel]="dispensa()" (ngModelChange)="dispensa.set($event)" />Asisten todos los integrantes y dispensan por unanimidad el requisito de convocatoria (art. 52.4 LGAP)</label>
              }
              <label class="casilla"><input type="checkbox" name="sq" [ngModel]="sinQuorum()" (ngModelChange)="sinQuorum.set($event)" />No hay quórum: dejar constancia de que la sesión no se celebra</label>
              <p class="tenue" style="font-size:.8rem">Revise antes la asistencia: el quórum se calcula con los miembros con voto marcados como presentes.</p>
            }
            @case ('votar') {
              @switch (votTipo()) {
                @case ('Acuerdo') {
                  <label class="campo"><span>Título del acuerdo</span><input name="at" maxlength="200" [ngModel]="acTitulo()" (ngModelChange)="acTitulo.set($event)" /></label>
                  <label class="campo"><span>Considerandos (opcional)</span><textarea name="ac" maxlength="20000" [ngModel]="acConsiderandos()" (ngModelChange)="acConsiderandos.set($event)"></textarea></label>
                  <label class="campo"><span>Por tanto, se acuerda</span><textarea class="largo" name="ax" maxlength="20000" [ngModel]="acTexto()" (ngModelChange)="acTexto.set($event)"></textarea></label>
                  <div class="rejilla r-3">
                    <label class="campo"><span>Tipo</span><select name="atp" [ngModel]="acTipo()" (ngModelChange)="acTipo.set($event)">
                      @for (t of tiposAcuerdo; track t) { <option [value]="t">{{ nombreTipo[t] }}</option> }</select></label>
                    <label class="campo"><span>Nivel de acceso</span><select name="an" [ngModel]="acNivel()" (ngModelChange)="acNivel.set($event)">
                      @for (n of niveles; track n.v) { <option [value]="n.v">{{ n.t }}</option> }</select></label>
                    <label class="campo"><span>Mayoría</span><select name="am" [ngModel]="mayoria()" (ngModelChange)="mayoria.set($event)">
                      <option value="Absoluta">{{ nombreMayoria.Absoluta }}</option><option value="DosTerciosTotalidad">{{ nombreMayoria.DosTerciosTotalidad }}</option></select></label>
                  </div>
                  @if (acTipo() === 'Ejecucion' || acTipo() === 'SeguimientoPeriodico') {
                    <div class="rejilla r-3">
                      <div class="campo"><span>Responsable</span><app-selector name="ar" [fuente]="personas" placeholder="Persona responsable" [ngModel]="acResponsable()" (ngModelChange)="acResponsable.set($event)" /></div>
                      <label class="campo"><span>Plazo</span><select name="ap" [ngModel]="acPlazo()" (ngModelChange)="acPlazo.set($event)">
                        <option value="DiasHabiles">Días hábiles</option><option value="FechaFija">Fecha fija</option><option value="SinPlazo">Sin plazo</option></select></label>
                      @if (acPlazo() === 'DiasHabiles') { <label class="campo"><span>Días hábiles</span><input type="number" min="1" max="365" name="ad" [ngModel]="acDias()" (ngModelChange)="acDias.set($event)" /></label> }
                      @if (acPlazo() === 'FechaFija') { <label class="campo"><span>Vence</span><input type="date" name="af" [ngModel]="acFecha()" (ngModelChange)="acFecha.set($event)" /></label> }
                    </div>
                  }
                }
                @case ('AprobacionActa') {
                  <fieldset class="campo" style="border:0;padding:0;margin:0"><legend style="font-size:.8rem;font-weight:600">Actas que se someten a aprobación</legend>
                    @for (a of f()?.actasPendientes ?? []; track a.id) {
                      <label class="casilla"><input type="checkbox" [checked]="actasSel().includes(a.id)" (change)="alternarActa(a.id)" />Sesión {{ a.tipo === 'Ordinaria' ? 'ordinaria' : 'extraordinaria' }} {{ a.numero }} del {{ a.fecha | fecha: false }}</label>
                    }</fieldset>
                  <p class="tenue" style="font-size:.8rem">Al aprobarse, los acuerdos ordinarios de esas sesiones quedan en firme y se comunican a sus responsables. Los recursos de revisión deben resolverse antes (art. 55 LGAP).</p>
                }
                @case ('OrdenDelDia') { <label class="campo"><span>Se somete a votación</span><input name="obj" maxlength="500" [ngModel]="objeto()" (ngModelChange)="objeto.set($event)" /></label> }
                @default {
                  <label class="campo"><span>Se somete a votación</span><input name="obj" maxlength="500" [ngModel]="objeto()" (ngModelChange)="objeto.set($event)" placeholder="Moción de orden, alteración del orden del día…" /></label>
                  <label class="campo"><span>Mayoría</span><select name="am2" [ngModel]="mayoria()" (ngModelChange)="mayoria.set($event)">
                    <option value="Absoluta">{{ nombreMayoria.Absoluta }}</option><option value="DosTerciosTotalidad">{{ nombreMayoria.DosTerciosTotalidad }}</option><option value="Unanimidad">{{ nombreMayoria.Unanimidad }}</option></select></label>
                }
              }
              <div class="sf-votos" style="margin-top:.8rem">
                <div style="display:flex;justify-content:space-between;align-items:center;gap:.5rem;flex-wrap:wrap"><b style="font-size:.85rem">Votación nominal</b>
                  <button class="btn sec chico" type="button" (click)="todosAFavor()">Todos a favor</button></div>
                @for (v of votos(); track v.usuarioId; let i = $index) {
                  <div class="v"><span>{{ v.nombre }}{{ v.usuarioId === presideId() ? ' (preside)' : '' }}</span>
                    <span class="op">
                      <label><input type="radio" [name]="'v' + i" [checked]="v.sentido === 'AFavor'" (change)="votar(i, 'AFavor')" />A favor</label>
                      <label><input type="radio" [name]="'v' + i" [checked]="v.sentido === 'EnContra'" (change)="votar(i, 'EnContra')" />En contra</label>
                      <label><input type="radio" [name]="'v' + i" [checked]="v.sentido === 'Inhibido'" (change)="votar(i, 'Inhibido')" />Se inhibe</label></span>
                    @if (v.sentido !== 'AFavor' || v.razonamiento) {
                      <input type="text" class="entrada" [attr.aria-label]="'Razonamiento del voto ' + (i + 1)" [name]="'r' + i" maxlength="10000" [ngModel]="v.razonamiento" (ngModelChange)="razonar(i, $event)"
                        [placeholder]="v.sentido === 'EnContra' ? 'Voto salvado: motivos (art. 57 LGAP, opcional)' : v.sentido === 'Inhibido' ? 'Motivo del impedimento (obligatorio)' : 'Voto razonado'" />
                    }
                  </div>
                } @empty { <p class="tenue">No hay miembros con voto presentes: registre la asistencia.</p> }
              </div>
              <div class="sf-res" style="margin-top:.8rem" aria-live="polite">
                <span><b>{{ conteo().favor }}</b> a favor</span><span><b>{{ conteo().contra }}</b> en contra</span>@if (conteo().inhibidos) { <span><b>{{ conteo().inhibidos }}</b> inhibidos</span> }
                <span class="chip-est" [class.ok]="resultado().aprobada" [class.mal]="!resultado().aprobada">{{ resultado().texto }}</span>
              </div>
              @if (votTipo() === 'Acuerdo') {
                <label class="casilla" style="margin-top:.6rem"><input type="checkbox" name="firme" [ngModel]="firmeza()" (ngModelChange)="firmeza.set($event)" />Declarar el acuerdo firme
                  (requiere {{ f()?.quorum.dosTercios }} votos de los {{ f()?.quorum.integrantes }} integrantes: art. 56.2 LGAP)</label>
                @if (firmeza() && conteo().favor < (f()?.quorum.dosTercios ?? 0)) { <small class="error-campo">Con {{ conteo().favor }} votos a favor no alcanza la firmeza.</small> }
              }
            }
            @case ('finalizar') {
              <p>Se levanta la sesión y el acta pasa a redacción. Los puntos sin tratar quedan pospuestos.</p>
              <label class="campo"><span>Hora de cierre</span><input type="time" name="hf" [ngModel]="horaSel()" (ngModelChange)="horaSel.set($event)" /></label>
            }
            @case ('circular') {
              <p>Se avisa a los miembros para que revisen el borrador y envíen sus observaciones antes de la aprobación.</p>
              <label class="campo"><span>Observaciones hasta (opcional)</span><input type="date" name="hasta" [ngModel]="fechaSel()" (ngModelChange)="fechaSel.set($event)" /></label>
            }
            @case ('cancelar') { <label class="campo"><span>Motivo</span><textarea name="mot" maxlength="1000" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea></label> }
            @case ('retirar') { <label class="campo"><span>Motivo (queda en la bitácora)</span><textarea name="motivo" maxlength="500" [ngModel]="texto()" (ngModelChange)="texto.set($event)" placeholder="Por ejemplo: contiene datos personales que deben suprimirse"></textarea></label> }
            @case ('observacion') { <label class="campo"><span>Observación al borrador</span><textarea name="obs" maxlength="4000" [ngModel]="texto()" (ngModelChange)="texto.set($event)" placeholder="Artículo, texto actual y texto propuesto"></textarea></label> }
            @case ('resolver') {
              <fieldset style="border:0;padding:0;margin:0 0 .6rem;display:flex;gap:1rem">
                <label><input type="radio" name="inc" [checked]="incorporar()" (change)="incorporar.set(true)" />Se incorpora</label>
                <label><input type="radio" name="inc" [checked]="!incorporar()" (change)="incorporar.set(false)" />No se incorpora</label></fieldset>
              <label class="campo"><span>Respuesta{{ incorporar() ? ' (opcional)' : '' }}</span><textarea name="res" maxlength="2000" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea></label>
            }
            @case ('intervencion') {
              <div class="rejilla r-2">
                <label class="campo"><span>Persona</span><select name="ora" [ngModel]="inUsuario()" (ngModelChange)="elegirOrador($event)">
                  <option value="">Otra (escriba el nombre)</option>@for (a of presentes(); track a.nombre) { <option [value]="a.usuarioId ?? 'n:' + a.nombre">{{ a.nombre }}</option> }</select></label>
                <label class="campo"><span>Minuto de la grabación</span><input name="mt" maxlength="12" placeholder="01:12:30" [ngModel]="inMarca()" (ngModelChange)="inMarca.set($event)" /></label>
              </div>
              <label class="campo"><span>Nombre</span><input name="nom" maxlength="200" [ngModel]="inOrador()" (ngModelChange)="inOrador.set($event)" /></label>
              <label class="campo"><span>{{ f()?.organo.modalidadActa === 'TranscripcionLiteral' ? 'Transcripción literal' : 'Resumen fiel' }}</span>
                <textarea class="largo" name="txt" maxlength="50000" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea></label>
            }
          }
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="cerrar()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="enviando()">{{ textoConfirmar() }}</button></div>
      </form>
    </dialog>
  `,
})
export class SesionFicha {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly sesionUsuario = inject(SesionService);
  private readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');
  /** Tras guardar los datos se toman los del servidor aunque difieran de lo escrito (por ejemplo, espacios recortados). */
  private reiniciarDatos = false;

  readonly id = input.required<string>();
  readonly pestana = input<string | undefined>();

  protected readonly pasos = PASOS;
  protected readonly nombreEstado = NOMBRE_ESTADO_SESION;
  protected readonly nombreActa = NOMBRE_ESTADO_ACTA;
  protected readonly nombreModalidad = NOMBRE_MODALIDAD;
  protected readonly nombreTipoPunto = NOMBRE_TIPO_PUNTO;
  protected readonly nombreEstadoPunto = NOMBRE_ESTADO_PUNTO;
  protected readonly nombreAsistencia = NOMBRE_ASISTENCIA;
  protected readonly nombreSentido = NOMBRE_SENTIDO;
  protected readonly nombreMayoria = NOMBRE_MAYORIA;
  protected readonly nombreTipo = NOMBRE_TIPO;
  protected readonly tiposPunto = TIPOS_PUNTO;
  protected readonly tiposAcuerdo = TIPOS;
  protected readonly niveles = NIVELES;
  protected readonly estadosPunto: EstadoPunto[] = ['Pendiente', 'Conocido', 'Pospuesto', 'Retirado'];
  protected readonly estadosAsis: EstadoAsistencia[] = ['Presente', 'AusenteJustificado', 'AusenteSinJustificar'];
  protected readonly pestanas: { v: Pestana; t: string; i: string }[] = [
    { v: 'preparacion', t: 'Orden del día', i: 'list-ordered' }, { v: 'asistencia', t: 'Asistencia y quórum', i: 'users' },
    { v: 'desarrollo', t: 'Desarrollo', i: 'gavel' }, { v: 'acta', t: 'Acta', i: 'scroll-text' }, { v: 'expediente', t: 'Expediente', i: 'folder-open' },
  ];
  protected readonly personas = fuentePersonas(this.http);
  protected readonly documentos = fuenteDocumentos(this.http);
  protected readonly h = hora;
  protected readonly ahoraHm = ahora;

  protected readonly f = signal<FichaSesion | null>(null);
  protected readonly error = signal('');
  protected readonly pestanaSel = signal<Pestana>('preparacion');
  protected readonly enviando = signal(false);
  protected readonly dialogo = signal<Dialogo>('punto');
  protected readonly errorDlg = signal('');

  // Datos de la sesión
  protected readonly dNumero = signal(''); protected readonly dTipo = signal<TipoSesion>('Ordinaria'); protected readonly dFecha = signal('');
  protected readonly dHora = signal(''); protected readonly dModalidad = signal<ModalidadSesion>('Presencial'); protected readonly dLugar = signal('');
  protected readonly dEnlace = signal(''); protected readonly dPreside = signal('');
  // Asistencia (copia editable)
  protected readonly asistencia = signal<Asistente[]>([]);
  // Deliberación editada por punto (sin guardar)
  protected readonly deliberacion = signal<Record<string, string>>({});
  protected readonly nota = signal('');
  // Diálogos
  protected readonly puntoSel = signal<Punto | null>(null);
  protected readonly ptTitulo = signal(''); protected readonly ptTipo = signal<TipoPunto>('Resolucion'); protected readonly ptCapitulo = signal(3);
  protected readonly ptNumero = signal(''); protected readonly ptExpositor = signal(''); protected readonly ptDescripcion = signal(''); protected readonly ptEstado = signal<EstadoPunto>('Pendiente');
  protected readonly docSel = signal<string | null>(null); protected readonly docTipo = signal('Soporte'); protected readonly docPunto = signal('');
  protected readonly texto = signal(''); protected readonly horaSel = signal(''); protected readonly fechaSel = signal('');
  protected readonly segunda = signal(false); protected readonly dispensa = signal(false); protected readonly sinQuorum = signal(false);
  protected readonly votTipo = signal<TipoVotacion>('Acuerdo'); protected readonly votPunto = signal<Punto | null>(null);
  protected readonly votos = signal<FilaVoto[]>([]); protected readonly mayoria = signal<Mayoria>('Absoluta'); protected readonly firmeza = signal(false);
  protected readonly objeto = signal(''); protected readonly actasSel = signal<string[]>([]);
  protected readonly acTitulo = signal(''); protected readonly acTexto = signal(''); protected readonly acConsiderandos = signal(''); protected readonly acTipo = signal<TipoAcuerdo>('Ejecucion');
  protected readonly acNivel = signal('INT'); protected readonly acResponsable = signal<string | null>(null); protected readonly acPlazo = signal('DiasHabiles');
  protected readonly acDias = signal(10); protected readonly acFecha = signal('');
  protected readonly obsSel = signal(''); protected readonly incorporar = signal(true);
  protected readonly inPunto = signal(''); protected readonly inId = signal<string | null>(null); protected readonly inUsuario = signal(''); protected readonly inOrador = signal('');
  protected readonly inMarca = signal('');

  /** La asistencia tiene cambios que aún no se guardan. */
  protected readonly asisSucia = signal(false);
  /** Sesión ya mostrada: al recargarla se conservan los cambios sin guardar; al cambiar de sesión, no. */
  private cargadaId: string | null = null;

  protected readonly paso = computed(() => { const d = this.f(); return d ? pasoActual(d.sesion.estado, d.sesion.estadoActa) : 0; });
  /** Hoy es el día de la sesión o ya pasó: lo que sigue es iniciarla, no convocarla. */
  protected readonly esElDia = computed(() => { const d = this.f(); return !!d && d.sesion.fecha <= hoyIso(); });
  protected readonly datosAbiertos = computed(() => {
    const d = this.f();
    return !!d && d.puede.redactar && !['Finalizada', 'SinQuorum', 'Cancelada'].includes(d.sesion.estado);
  });
  protected readonly datosSucios = computed(() => {
    const s = this.f()?.sesion;
    if (!s || !this.datosAbiertos()) return false;
    return this.dNumero() !== s.numero || this.dTipo() !== s.tipo || this.dFecha() !== s.fecha || this.dHora() !== hora(s.horaConvocada)
      || this.dModalidad() !== s.modalidad || this.dLugar() !== (s.lugar ?? '') || this.dEnlace() !== (s.enlaceVirtual ?? '') || this.dPreside() !== (s.presidePorId ?? '');
  });
  protected readonly deliberacionSucia = computed(() => {
    const m = this.deliberacion();
    return (this.f()?.puntos ?? []).some((p) => m[p.id] !== undefined && m[p.id] !== (p.deliberacion ?? ''));
  });
  protected readonly hayVirtual = computed(() => this.asistencia().some((a) => a.estado === 'Presente' && a.modalidad === 'Virtual'));
  /** La advertencia de emitir el acta ya la da la guía del siguiente paso. */
  protected readonly advertencias = computed(() => (this.f()?.advertencias ?? []).filter((a) => !a.startsWith('El acta está aprobada')));

  /** Qué toca hacer ahora con la sesión, según su estado y quién la mira. */
  protected readonly guia = computed<Guia | null>(() => {
    const d = this.f();
    if (!d) return null;
    const s = d.sesion;
    const yo = this.sesionUsuario.usuario()?.id;
    const firmaPendiente = !!s.actaDocumentoId && s.estadoActa === 'Aprobada' && d.firmantes.some((x) => x.usuarioId === yo && !x.firmo);
    if (firmaPendiente) return { texto: 'Su firma digital está pendiente en el acta.', accion: 'firmar' };
    if (!d.puede.gestionar) {
      if (d.puede.observar) return { texto: 'Revise el borrador del acta y envíe sus observaciones a la Secretaría.', accion: 'observar', boton: 'Hacer una observación', icono: 'message-square-quote' };
      return null;
    }
    if (s.estado === 'Cancelada') return null;
    if (s.estado === 'Programada' || s.estado === 'Convocada') {
      const base = d.puntos.some((p) => p.tipo === 'AprobacionOrdenDelDia');
      if (!base) return { texto: 'Al orden del día le faltan los capítulos I (aprobación del orden del día) y II (actas anteriores), necesarios para votarlos en la sesión.', accion: 'capitulos', boton: 'Agregar capítulos I y II', icono: 'list-ordered' };
      if (!d.puntos.some((p) => p.capitulo >= 3)) return { texto: 'Agregue los temas que conocerá la sesión (capítulo III en adelante).', accion: 'punto', boton: 'Agregar un tema', icono: 'plus' };
      if (s.estado === 'Programada' && !this.esElDia()) return { texto: 'Convoque a los miembros: reciben el orden del día sellado por la aplicación y por correo.', accion: 'convocar', boton: 'Convocar', icono: 'send' };
      if (!this.esElDia()) return { texto: `Sesión convocada para el ${fechaCorta(s.fecha)}. Ese día confirme la asistencia e iníciela.`, accion: 'asistencia', boton: 'Ver la asistencia', icono: 'users' };
      return { texto: 'Confirme quiénes están presentes y luego inicie la sesión: se comprueba el quórum.', accion: 'iniciar', boton: 'Iniciar sesión', icono: 'play' };
    }
    if (s.estado === 'EnCurso') {
      const pendientes = d.puntos.filter((p) => p.estado === 'Pendiente' && !d.votaciones.some((v) => v.puntoId === p.id)).length;
      if (pendientes && this.pestanaSel() !== 'desarrollo')
        return { texto: `Quedan ${pendientes} artículo(s) sin tratar: registre la deliberación y las votaciones.`, accion: 'desarrollo', boton: 'Ir al desarrollo', icono: 'gavel' };
      return { texto: pendientes ? `Registre la deliberación y las votaciones de cada artículo (quedan ${pendientes} sin tratar). Al terminar, levante la sesión: lo que falte queda pospuesto.`
        : 'Todos los artículos se trataron. Levante la sesión para pasar el acta a redacción.',
        accion: 'finalizar', boton: 'Levantar la sesión', icono: 'pause' };
    }
    switch (s.estadoActa) {
      case 'EnRedaccion': return { texto: 'Redacte el acta (puede transcribir la grabación aquí abajo), revise el borrador y circúlelo a los miembros para que envíen sus observaciones.', accion: 'circular', boton: 'Circular borrador', icono: 'send' };
      case 'EnRevision':
        if (this.pendientesObs()) return { texto: `Hay ${this.pendientesObs()} observación(es) de los miembros por resolver.`, accion: 'acta', boton: 'Ver observaciones', icono: 'message-square-quote' };
        return { texto: 'El acta se aprueba en la siguiente sesión ordinaria, en el capítulo II.' };
      case 'Aprobada':
        if (!s.actaDocumentoId) return s.consecutivo > 0 ? { texto: 'El acta está aprobada: emítala para recoger las firmas digitales.', accion: 'emitir', boton: 'Emitir para firma', icono: 'signature' } : null;
        return { texto: `Faltan ${d.firmantes.filter((x) => !x.firmo).length} firma(s) del acta.`, accion: 'revisar', boton: 'Revisar firmas', icono: 'refresh-cw' };
      case 'Firmada': return { texto: 'El acta está firmada: asiéntela en el libro de actas.', accion: 'asentar', boton: 'Asentar en el libro', icono: 'book-text' };
      case 'Asentada': return { texto: `Acta asentada en el tomo ${s.tomo}, asiento ${s.asiento}.`, hecho: true };
      default:
        return s.estado === 'SinQuorum' ? null : { texto: 'El acta de esta sesión se aprueba en la siguiente sesión ordinaria, en el capítulo II.' };
    }
  });
  protected readonly planificada = computed(() => ['Programada', 'Convocada'].includes(this.f()?.sesion.estado ?? ''));
  protected readonly editableDatos = computed(() => !!this.f()?.puede.redactar && this.planificada());
  protected readonly pendientesObs = computed(() => this.f()?.observaciones.filter((o) => o.estado === 'Pendiente').length ?? 0);
  protected readonly capitulos = computed(() => {
    const grupos = new Map<number, { capitulo: number; romano: string; puntos: Punto[] }>();
    for (const p of [...(this.f()?.puntos ?? [])].sort((a, b) => a.orden - b.orden)) {
      if (!grupos.has(p.capitulo)) grupos.set(p.capitulo, { capitulo: p.capitulo, romano: p.capituloRomano, puntos: [] });
      grupos.get(p.capitulo)!.puntos.push(p);
    }
    return [...grupos.values()].sort((a, b) => a.capitulo - b.capitulo);
  });
  protected readonly presentes = computed(() => this.asistencia().filter((a) => a.estado === 'Presente'));
  protected readonly presentesConVoto = computed(() => this.asistencia().filter((a) => a.tipo === 'Miembro' && a.estado === 'Presente' && a.conVoto).length);
  protected readonly requerido = computed(() => {
    const d = this.f();
    if (!d) return 0;
    return d.sesion.quorumRequerido || (d.sesion.segundaConvocatoria ? d.quorum.segunda : d.quorum.requerido);
  });
  protected readonly presideId = computed(() => this.f()?.sesion.presidePorId ?? null);
  protected readonly requiereDispensa = computed(() => this.f()?.advertencias.some((a) => a.includes('convoc')) ?? false);
  protected readonly conteo = computed(() => {
    const v = this.votos();
    return { favor: v.filter((x) => x.sentido === 'AFavor').length, contra: v.filter((x) => x.sentido === 'EnContra').length, inhibidos: v.filter((x) => x.sentido === 'Inhibido').length };
  });
  /** Vista previa del resultado con las mismas reglas del servidor (el servidor decide). */
  protected readonly resultado = computed(() => {
    const c = this.conteo();
    const base = c.favor + c.contra;
    const integrantes = this.f()?.quorum.integrantes ?? 0;
    if (this.votTipo() === 'AprobacionActa' || this.votTipo() === 'OrdenDelDia' || this.mayoria() === 'Absoluta') {
      if (base > 0 && c.favor === c.contra) {
        const p = this.votos().find((x) => x.usuarioId === this.presideId());
        if (p && p.sentido !== 'Inhibido') return { aprobada: p.sentido === 'AFavor', texto: `Empate: decide la Presidencia (${p.sentido === 'AFavor' ? 'aprobado' : 'rechazado'})` };
      }
      const ok = base > 0 && c.favor >= Math.floor(base / 2) + 1;
      return { aprobada: ok, texto: ok ? 'Aprobado' : 'Rechazado' };
    }
    if (this.mayoria() === 'DosTerciosTotalidad') {
      const ok = c.favor >= Math.ceil((2 * integrantes) / 3);
      return { aprobada: ok, texto: ok ? 'Aprobado (dos tercios)' : `Rechazado: requiere ${Math.ceil((2 * integrantes) / 3)}` };
    }
    const ok = base > 0 && c.contra === 0;
    return { aprobada: ok, texto: ok ? 'Aprobado por unanimidad' : 'Rechazado: no hay unanimidad' };
  });

  constructor() {
    firstValueFrom(this.http.get<{ disponible: boolean }>('/api/oficina/estado')).then((r) => this.oficina.set(r.disponible), () => this.oficina.set(false));
    effect(() => {
      const id = this.id();
      const p = this.pestana();
      untracked(() => {
        if (p && this.pestanas.some((x) => x.v === p)) this.pestanaSel.set(p as Pestana);
        void this.cargar(id);
      });
    });
  }

  protected recargar(): void { void this.cargar(); }

  private async cargar(id = this.id()): Promise<void> {
    try {
      const d = await firstValueFrom(this.http.get<FichaSesion>(`/api/acuerdos/sesiones/${id}`));
      // Al recargar la misma sesión (tras otra acción) no se pierde lo que la persona escribía y aún no guardó.
      const misma = this.cargadaId === id;
      const conservarDatos = misma && this.datosSucios() && !this.reiniciarDatos;
      this.reiniciarDatos = false;
      const conservarAsis = misma && this.asisSucia();
      const previa = misma ? this.deliberacion() : {};
      const primera = !misma;
      this.cargadaId = id;
      this.f.set(d);
      this.error.set('');
      const s = d.sesion;
      if (!conservarDatos) {
        this.dNumero.set(s.numero); this.dTipo.set(s.tipo); this.dFecha.set(s.fecha); this.dHora.set(hora(s.horaConvocada)); this.dModalidad.set(s.modalidad);
        this.dLugar.set(s.lugar ?? ''); this.dEnlace.set(s.enlaceVirtual ?? ''); this.dPreside.set(s.presidePorId ?? '');
      }
      if (!conservarAsis) { this.asistencia.set(d.asistentes.map((a) => ({ ...a }))); this.asisSucia.set(false); }
      const sigue: Record<string, string> = {};
      for (const p of d.puntos) if (previa[p.id] !== undefined && previa[p.id] !== (p.deliberacion ?? '')) sigue[p.id] = previa[p.id];
      this.deliberacion.set(sigue);
      this.nota.set(s.notaCorreccion ?? '');
      // Sin pestaña pedida en la dirección, se abre la que corresponde al momento de la sesión.
      if (primera && !(this.pestana() && this.pestanas.some((x) => x.v === this.pestana()))) this.pestanaSel.set(pestanaInicial(d));
    } catch (e) { this.error.set(mensajeError(e)); }
  }

  /** Avisa al salir de la página si quedan cambios sin guardar. */
  protected antesDeSalir(ev: BeforeUnloadEvent): void {
    if (this.asisSucia() || this.datosSucios() || this.deliberacionSucia()) ev.preventDefault();
  }

  protected seguirGuia(a: AccionGuia): void {
    switch (a) {
      case 'capitulos': void this.agregarCapitulos(); return;
      case 'punto': this.pestanaSel.set('preparacion'); this.abrirPunto(null); return;
      case 'convocar': this.abrir('convocar'); return;
      case 'asistencia': this.pestanaSel.set('asistencia'); return;
      case 'iniciar': void this.abrirIniciar(); return;
      case 'desarrollo': this.pestanaSel.set('desarrollo'); return;
      case 'finalizar': this.horaSel.set(this.ahoraHm()); this.abrir('finalizar'); return;
      case 'circular': this.abrir('circular'); return;
      case 'acta': this.pestanaSel.set('acta'); return;
      case 'observar': this.pestanaSel.set('acta'); this.abrir('observacion'); return;
      case 'emitir': this.emitir(); return;
      case 'revisar': this.pestanaSel.set('acta'); this.revisarFirmas(); return;
      case 'asentar': this.asentar(); return;
      case 'firmar': return;
    }
  }

  /** Sesiones registradas sin el orden del día base: agrega los capítulos I y II y los deja al inicio. */
  protected agregarCapitulos(): void {
    void this.accion(async () => {
      const d = this.f()!;
      const tiene = (t: TipoPunto) => d.puntos.some((p) => p.tipo === t);
      if (!tiene('AprobacionOrdenDelDia'))
        await firstValueFrom(this.http.post(`${this.base}/puntos`, { titulo: 'Comprobación del quórum y aprobación del orden del día', tipo: 'AprobacionOrdenDelDia', capitulo: 1 }));
      if (d.sesion.tipo === 'Ordinaria' && !tiene('AprobacionActas'))
        await firstValueFrom(this.http.post(`${this.base}/puntos`, { titulo: 'Lectura, discusión y aprobación de actas anteriores', tipo: 'AprobacionActas', capitulo: 2 }));
      const r = await firstValueFrom(this.http.get<FichaSesion>(this.base));
      const ids = [...r.puntos].sort((a, b) => a.capitulo - b.capitulo || a.orden - b.orden).map((p) => p.id);
      await firstValueFrom(this.http.post(`${this.base}/puntos/orden`, { ids, renumerar: true }));
    }, 'Se agregaron los capítulos I y II al orden del día.');
  }

  protected cambiarTipoPunto(t: TipoPunto): void {
    this.ptTipo.set(t);
    if (t === 'AprobacionOrdenDelDia') this.ptCapitulo.set(1);
    else if (t === 'AprobacionActas') this.ptCapitulo.set(2);
    else if (this.ptCapitulo() < 3) this.ptCapitulo.set(Math.max(3, ...(this.f()?.puntos.map((x) => x.capitulo) ?? [3])));
  }

  private async accion(fn: () => Promise<unknown>, ok?: string): Promise<boolean> {
    this.enviando.set(true);
    try {
      await fn();
      if (ok) this.avisos.ok(ok);
      await this.cargar();
      return true;
    } catch (e) { this.avisos.error(mensajeError(e)); return false; } finally { this.enviando.set(false); }
  }

  private get base(): string { return `/api/acuerdos/sesiones/${this.id()}`; }

  // ── Datos y orden del día ──

  protected guardarDatos(): void {
    void this.accion(async () => {
      await firstValueFrom(this.http.put(this.base, {
        tipo: this.dTipo(), fecha: this.dFecha(), hora: aHora(this.dHora()), modalidad: this.dModalidad(), lugar: this.dLugar().trim() || null,
        enlaceVirtual: this.dEnlace().trim() || null, numero: this.dNumero().trim(), presidePorId: this.dPreside() || null,
      }));
      this.reiniciarDatos = true;
    }, 'Datos guardados.');
  }

  protected docsDe(puntoId: string) { return this.f()?.documentos.filter((x) => x.puntoId === puntoId) ?? []; }
  protected votacionesDe(puntoId: string): Votacion[] { return this.f()?.votaciones.filter((v) => v.puntoId === puntoId) ?? []; }
  protected numeroPunto(id: string): string { return this.f()?.puntos.find((p) => p.id === id)?.numero ?? ''; }
  protected tipoDoc(t: string): string { return ({ Soporte: 'Soporte', Convocatoria: 'Convocatoria', Grabacion: 'Grabación', Acta: 'Acta', Otro: 'Otro' } as Record<string, string>)[t] ?? t; }

  protected async mover(p: Punto, delta: number): Promise<void> {
    const lista = [...(this.f()?.puntos ?? [])].sort((a, b) => a.orden - b.orden);
    const i = lista.findIndex((x) => x.id === p.id);
    const j = i + delta;
    if (j < 0 || j >= lista.length) return;
    [lista[i], lista[j]] = [lista[j], lista[i]];
    await this.accion(() => firstValueFrom(this.http.post(`${this.base}/puntos/orden`, { ids: lista.map((x) => x.id), renumerar: false })));
  }

  protected renumerar(): void {
    const ids = [...(this.f()?.puntos ?? [])].sort((a, b) => a.orden - b.orden).map((x) => x.id);
    void this.accion(() => firstValueFrom(this.http.post(`${this.base}/puntos/orden`, { ids, renumerar: true })), 'Artículos renumerados.');
  }

  protected seguimiento(): void {
    void this.accion(async () => {
      const r = await firstValueFrom(this.http.post<{ puntos: number }>(`${this.base}/puntos/seguimiento`, {}));
      this.avisos.ok(`Se agregó el informe de seguimiento con ${r.puntos} asunto(s).`);
    });
  }

  protected async quitarPunto(p: Punto): Promise<void> {
    if (!await preguntar(`¿Quitar el punto ${p.numero} «${p.titulo}» del orden del día?`)) return;
    void this.accion(() => firstValueFrom(this.http.delete(`${this.base}/puntos/${p.id}`)));
  }

  protected abrirPunto(p: Punto | null): void {
    this.puntoSel.set(p);
    this.ptTitulo.set(p?.titulo ?? ''); this.ptTipo.set(p?.tipo ?? 'Resolucion'); this.ptCapitulo.set(p?.capitulo ?? Math.max(3, ...(this.f()?.puntos.map((x) => x.capitulo) ?? [3])));
    this.ptNumero.set(p?.numero ?? ''); this.ptExpositor.set(p?.expositor ?? ''); this.ptDescripcion.set(p?.descripcion ?? ''); this.ptEstado.set(p?.estado ?? 'Pendiente');
    this.abrir('punto');
  }

  protected abrirUrgente(): void {
    this.puntoSel.set(null); this.ptTitulo.set(''); this.ptTipo.set('Resolucion'); this.ptDescripcion.set('');
    this.prepararVotos();
    this.abrir('urgente');
  }

  protected abrirDocumento(puntoId: string | null): void { this.docSel.set(null); this.docTipo.set('Soporte'); this.docPunto.set(puntoId ?? ''); this.abrir('documento'); }

  protected desvincular(id: string): void { void this.accion(() => firstValueFrom(this.http.delete(`${this.base}/documentos/${id}`))); }

  // ── Asistencia ──

  protected cambiarAsis(i: number, campo: keyof Asistente, valor: unknown): void {
    this.asistencia.update((l) => l.map((a, k) => (k === i ? { ...a, [campo]: valor } : a)));
    this.asisSucia.set(true);
  }

  protected todosPresentes(): void {
    this.asistencia.update((l) => l.map((a) => (a.tipo === 'Miembro' ? { ...a, estado: 'Presente' as EstadoAsistencia, justificacion: null } : a)));
    this.asisSucia.set(true);
  }

  protected agregarAsistente(tipo: TipoAsistente): void {
    this.asistencia.update((l) => [...l, { usuarioId: null, nombre: '', cargo: null, tipo, estado: 'Presente', justificacion: null, modalidad: 'Presencial', ubicacion: null,
      horaIngreso: null, horaSalida: null, conVoto: false }]);
    this.asisSucia.set(true);
  }

  protected quitarAsistente(i: number): void { this.asistencia.update((l) => l.filter((_, k) => k !== i)); this.asisSucia.set(true); }

  protected async guardarAsistencia(silencioso = false): Promise<boolean> {
    return this.accion(async () => {
      await firstValueFrom(this.http.put(`${this.base}/asistencia`, this.asistencia().map((a) => ({
        usuarioId: a.usuarioId, nombre: a.nombre.trim(), cargo: a.cargo?.trim() || null, tipo: a.tipo, estado: a.estado, justificacion: a.justificacion?.trim() || null,
        modalidad: a.estado === 'Presente' ? a.modalidad : 'Presencial', ubicacion: a.ubicacion?.trim() || null, horaIngreso: aHora(hora(a.horaIngreso)),
        horaSalida: aHora(hora(a.horaSalida)), conVoto: a.tipo === 'Miembro' && a.conVoto,
      }))));
      this.asisSucia.set(false);
    }, silencioso ? undefined : 'Asistencia guardada.');
  }

  protected async abrirIniciar(): Promise<void> {
    // La asistencia se guarda antes de comprobar el quórum (también la propuesta para sesiones registradas sin ella).
    if (!(await this.guardarAsistencia(true))) return;
    this.horaSel.set(this.ahoraHm()); this.segunda.set(false); this.dispensa.set(false); this.sinQuorum.set(false);
    this.abrir('iniciar');
  }

  // ── Desarrollo ──

  protected cambiarDeliberacion(id: string, v: string): void { this.deliberacion.update((d) => ({ ...d, [id]: v })); }

  private editarPunto(p: Punto, cambios: Partial<Punto>): Promise<boolean> {
    const x = { ...p, ...cambios };
    return this.accion(() => firstValueFrom(this.http.put(`${this.base}/puntos/${p.id}`, {
      titulo: x.titulo, descripcion: x.descripcion, tipo: x.tipo, capitulo: x.capitulo, expositor: x.expositor, deliberacion: x.deliberacion, estado: x.estado, numero: x.numero,
    })));
  }

  protected guardarDeliberacion(p: Punto): void { void this.editarPunto(p, { deliberacion: this.deliberacion()[p.id] ?? p.deliberacion }).then((ok) => ok && this.avisos.ok('Deliberación guardada.')); }

  /** Guarda la deliberación al salir del campo, solo si cambió. */
  protected guardarDeliberacionAlSalir(p: Punto): void {
    const v = this.deliberacion()[p.id];
    if (v === undefined || v === (p.deliberacion ?? '') || this.enviando()) return;
    void this.editarPunto(p, { deliberacion: v });
  }

  protected cambiarEstadoPunto(p: Punto, e: EstadoPunto): void { void this.editarPunto(p, { estado: e, deliberacion: this.deliberacion()[p.id] ?? p.deliberacion }); }

  private prepararVotos(): void {
    this.votos.set(this.asistencia().filter((a) => a.tipo === 'Miembro' && a.estado === 'Presente' && a.conVoto && a.usuarioId)
      .map((a) => ({ usuarioId: a.usuarioId!, nombre: a.nombre, sentido: 'AFavor' as Sentido, razonamiento: '' })));
  }

  protected abrirVotar(p: Punto, tipo: TipoVotacion): void {
    this.votPunto.set(p); this.votTipo.set(tipo); this.mayoria.set('Absoluta'); this.firmeza.set(false);
    this.objeto.set(tipo === 'OrdenDelDia' ? 'Aprobación del orden del día' : '');
    this.actasSel.set(tipo === 'AprobacionActa' ? (this.f()?.actasPendientes.map((a) => a.id) ?? []) : []);
    this.acTitulo.set(p.tipo === 'Resolucion' || p.tipo === 'Mocion' ? p.titulo : ''); this.acTexto.set(''); this.acConsiderandos.set(''); this.acTipo.set('Ejecucion');
    this.acNivel.set('INT'); this.acResponsable.set(null); this.acPlazo.set('DiasHabiles'); this.acDias.set(10); this.acFecha.set('');
    this.prepararVotos();
    this.abrir('votar');
  }

  protected votar(i: number, s: Sentido): void { this.votos.update((l) => l.map((v, k) => (k === i ? { ...v, sentido: s } : v))); }
  protected razonar(i: number, t: string): void { this.votos.update((l) => l.map((v, k) => (k === i ? { ...v, razonamiento: t } : v))); }
  protected todosAFavor(): void { this.votos.update((l) => l.map((v) => ({ ...v, sentido: 'AFavor' as Sentido }))); }
  protected alternarActa(id: string): void { this.actasSel.update((l) => (l.includes(id) ? l.filter((x) => x !== id) : [...l, id])); }

  protected async anularVotacion(v: Votacion): Promise<void> {
    if (!await preguntar(`¿Anular la votación «${v.objeto}»?${v.acuerdoNumero ? ` También se elimina el registro del acuerdo ${v.acuerdoNumero}.` : ''}`)) return;
    void this.accion(() => firstValueFrom(this.http.delete(`${this.base}/votaciones/${v.id}`)), 'Votación anulada.');
  }

  protected abrirIntervencion(p: Punto, i: { id: string; usuarioId: string | null; orador: string; texto: string; marcaTiempo: string | null } | null): void {
    this.inPunto.set(p.id); this.inId.set(i?.id ?? null); this.inUsuario.set(i?.usuarioId ?? ''); this.inOrador.set(i?.orador ?? ''); this.inMarca.set(i?.marcaTiempo ?? '');
    this.texto.set(i?.texto ?? '');
    this.abrir('intervencion');
  }

  protected elegirOrador(v: string): void {
    this.inUsuario.set(v);
    if (!v) return;
    const a = this.presentes().find((x) => x.usuarioId === v || 'n:' + x.nombre === v);
    if (a) this.inOrador.set(a.cargo ? `${a.nombre}, ${a.cargo}` : a.nombre);
  }

  protected async quitarIntervencion(id: string): Promise<void> {
    if (!await preguntar('¿Quitar esta intervención?')) return;
    void this.accion(() => firstValueFrom(this.http.delete(`${this.base}/intervenciones/${id}`)));
  }

  // ── Acta ──

  protected async verActa(): Promise<void> {
    try {
      const b = await firstValueFrom(this.http.get(`${this.base}/acta.pdf`, { responseType: 'blob' }));
      const url = URL.createObjectURL(b);
      window.open(url, '_blank', 'noopener');
      setTimeout(() => URL.revokeObjectURL(url), 60000);
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected guardarNota(): void {
    void this.accion(async () => {
      const r = await firstValueFrom(this.http.put<{ reemitir: boolean }>(`${this.base}/acta/nota`, { nota: this.nota().trim() || null }));
      this.avisos.ok(r.reemitir ? 'Nota guardada. Vuelva a emitir el acta para que la incluya.' : 'Nota guardada.');
    });
  }

  protected async emitir(): Promise<void> {
    if (!await preguntar('¿Emitir el acta para firma digital? Se emite el acta aprobada como documento y se avisa a quienes deben firmarla.')) return;
    void this.accion(() => firstValueFrom(this.http.post(`${this.base}/acta/emitir`, {})), 'Acta emitida para firma.');
  }

  protected revisarFirmas(): void {
    void this.accion(async () => {
      const r = await firstValueFrom(this.http.post<{ mensaje: string | null }>(`${this.base}/acta/revisar-firmas`, {}));
      this.avisos.info(r.mensaje ?? 'Aún faltan firmas.');
    });
  }

  // ── Acta en Word y portal ──

  protected readonly editorAbierto = signal(false);
  protected readonly recargaEditor = signal(0);
  /** El Word del acta se edita mientras es borrador: en redacción o circulado para observaciones. */
  protected readonly wordEditable = computed(() => {
    const e = this.f()?.sesion.estadoActa;
    return e === 'EnRedaccion' || e === 'EnRevision';
  });
  /** ¿Hay servidor de documentos? Sin él no se ofrece pasar el acta a Word. */
  protected readonly oficina = signal(false);
  protected readonly urlEditor = computed(() => `/api/acuerdos/sesiones/${this.id()}/acta/editor`);

  protected pasarAWord(): void {
    void this.accion(async () => {
      await firstValueFrom(this.http.post(`${this.base}/acta/word`, {}));
      this.recargaEditor.update((n) => n + 1);
      this.editorAbierto.set(true);
    }, 'El acta quedó en Word: depúrela en el editor; los cambios se guardan solos.');
  }

  /** Al cerrar el editor se pide que entregue lo último escrito, para que el PDF y la ficha lo reflejen. */
  protected alternarEditor(): void {
    if (!this.editorAbierto()) { this.recargaEditor.update((n) => n + 1); this.editorAbierto.set(true); return; }
    this.editorAbierto.set(false);
    if (this.wordEditable() && this.f()?.puede.gestionar) void this.accion(() => firstValueFrom(this.http.post(`${this.base}/acta/word/guardar`, {})));
  }

  protected async descargarWord(): Promise<void> {
    try {
      const b = await firstValueFrom(this.http.get(`${this.base}/acta/word`, { responseType: 'blob' }));
      const d = this.f();
      const a = document.createElement('a');
      a.href = URL.createObjectURL(b);
      a.download = `acta-${d?.organo.codigo ?? ''}-${d?.sesion.numero ?? ''}.docx`;
      a.click();
      setTimeout(() => URL.revokeObjectURL(a.href), 60000);
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async subirWord(ev: Event): Promise<void> {
    const input = ev.target as HTMLInputElement;
    const f = input.files?.[0];
    input.value = '';
    if (!f) return;
    if (!await preguntar(`¿Reemplazar el texto del acta con «${f.name}»?`)) return;
    const fd = new FormData();
    fd.append('archivo', f);
    void this.accion(async () => {
      await firstValueFrom(this.http.put(`${this.base}/acta/word`, fd));
      this.recargaEditor.update((n) => n + 1);
    }, 'Word del acta cargado.');
  }

  protected async regenerarWord(): Promise<void> {
    if (!await preguntar('¿Regenerar el Word del acta? Se arma de nuevo con los datos actuales de la sesión y se pierde lo editado en él.', { aceptar: 'Regenerar', peligro: true })) return;
    void this.accion(async () => {
      await firstValueFrom(this.http.post(`${this.base}/acta/word?regenerar=true`, {}));
      this.recargaEditor.update((n) => n + 1);
    }, 'Word del acta generado de nuevo.');
  }

  protected async descartarWord(): Promise<void> {
    if (!await preguntar('¿Descartar el Word del acta? El acta vuelve a armarse sola con los datos de la sesión.')) return;
    this.editorAbierto.set(false);
    void this.accion(() => firstValueFrom(this.http.delete(`${this.base}/acta/word`)), 'Se descartó el Word del acta.');
  }

  protected publicar(): void {
    void this.accion(() => firstValueFrom(this.http.post(`${this.base}/acta/publicar`, {})), 'Acta publicada en el portal de transparencia.');
  }

  protected asentar(): void { void this.accion(() => firstValueFrom(this.http.post(`${this.base}/acta/asentar`, {})), 'Acta asentada en el libro.'); }

  protected abrirResolver(id: string): void { this.obsSel.set(id); this.incorporar.set(true); this.texto.set(''); this.abrir('resolver'); }

  // ── Diálogo ──

  protected abrir(d: Dialogo): void {
    if (d === 'convocar' || d === 'cancelar' || d === 'observacion' || d === 'retirar') this.texto.set('');
    if (d === 'circular') this.fechaSel.set('');
    this.errorDlg.set('');
    this.dialogo.set(d);
    this.dlg()?.nativeElement.showModal();
  }

  protected cerrar(): void { this.dlg()?.nativeElement.close(); }

  protected tituloDialogo(): string {
    switch (this.dialogo()) {
      case 'punto': return this.puntoSel() ? `Artículo ${this.puntoSel()!.numero}` : 'Nuevo punto del orden del día';
      case 'urgente': return 'Asunto fuera del orden del día';
      case 'documento': return 'Vincular documento';
      case 'convocar': return 'Convocar la sesión';
      case 'iniciar': return 'Iniciar la sesión';
      case 'votar': return `Votación · artículo ${this.votPunto()?.numero ?? ''}`;
      case 'finalizar': return 'Levantar la sesión';
      case 'circular': return 'Circular el borrador del acta';
      case 'cancelar': return 'Cancelar la sesión';
      case 'observacion': return 'Observación al acta';
      case 'retirar': return 'Retirar el acta del portal';
      case 'resolver': return 'Resolver la observación';
      case 'intervencion': return this.inId() ? 'Editar intervención' : 'Nueva intervención';
    }
  }

  protected textoConfirmar(): string {
    switch (this.dialogo()) {
      case 'convocar': return 'Convocar';
      case 'iniciar': return this.sinQuorum() ? 'Dejar constancia' : 'Iniciar';
      case 'votar': return 'Registrar votación';
      case 'urgente': return 'Incluir asunto';
      case 'finalizar': return 'Levantar la sesión';
      case 'circular': return 'Circular';
      case 'cancelar': return 'Cancelar la sesión';
      case 'observacion': return 'Enviar';
      case 'retirar': return 'Retirar';
      default: return 'Guardar';
    }
  }

  protected async confirmar(): Promise<void> {
    this.errorDlg.set('');
    this.enviando.set(true);
    try {
      await this.ejecutar();
      this.cerrar();
      await this.cargar();
    } catch (e) { this.errorDlg.set(e instanceof Error ? e.message : mensajeError(e)); } finally { this.enviando.set(false); }
  }

  private async ejecutar(): Promise<void> {
    const votos = () => this.votos().map((v) => ({ usuarioId: v.usuarioId, sentido: v.sentido, razonamiento: v.razonamiento.trim() || null }));
    switch (this.dialogo()) {
      case 'punto': {
        const p = this.puntoSel();
        if (p) {
          await firstValueFrom(this.http.put(`${this.base}/puntos/${p.id}`, {
            titulo: this.ptTitulo().trim(), descripcion: this.ptDescripcion().trim() || null, tipo: this.ptTipo(), capitulo: +this.ptCapitulo(), expositor: this.ptExpositor().trim() || null,
            deliberacion: this.deliberacion()[p.id] ?? p.deliberacion, estado: this.ptEstado(), numero: this.ptNumero().trim(),
          }));
        } else {
          const r = await firstValueFrom(this.http.post<{ advertencia: string | null }>(`${this.base}/puntos`, {
            titulo: this.ptTitulo().trim(), descripcion: this.ptDescripcion().trim() || null, tipo: this.ptTipo(), capitulo: +this.ptCapitulo() || null,
            expositor: this.ptExpositor().trim() || null,
          }));
          if (r.advertencia) this.avisos.info(r.advertencia);
        }
        return;
      }
      case 'urgente':
        await firstValueFrom(this.http.post(`${this.base}/puntos`, { titulo: this.ptTitulo().trim(), descripcion: this.ptDescripcion().trim() || null, tipo: this.ptTipo(), votosUrgencia: votos() }));
        this.avisos.ok('Asunto incluido por urgencia.');
        return;
      case 'documento':
        if (!this.docSel()) throw new Error('Elija el documento.');
        await firstValueFrom(this.http.post(`${this.base}/documentos`, { documentoId: this.docSel(), puntoId: this.docPunto() || null, tipo: this.docTipo() }));
        return;
      case 'convocar': {
        const r = await firstValueFrom(this.http.post<{ convocados: number; advertencia: string | null }>(`${this.base}/convocar`, { mensaje: this.texto().trim() || null }));
        this.avisos.ok(`Convocatoria enviada a ${r.convocados} persona(s).`);
        if (r.advertencia) this.avisos.info(r.advertencia);
        return;
      }
      case 'iniciar':
        await firstValueFrom(this.http.post(`${this.base}/iniciar`, { hora: aHora(this.horaSel()), segundaConvocatoria: this.segunda(), dispensaUnanime: this.dispensa(), sinQuorum: this.sinQuorum() }));
        this.pestanaSel.set(this.sinQuorum() ? 'acta' : 'desarrollo');
        return;
      case 'votar': {
        const p = this.votPunto()!;
        const t = this.votTipo();
        const cuerpo: Record<string, unknown> = { puntoId: p.id, tipo: t, mayoria: this.mayoria(), votos: votos(), firmeza: t === 'Acuerdo' && this.firmeza() };
        if (t === 'Acuerdo') {
          const conTareas = this.acTipo() === 'Ejecucion' || this.acTipo() === 'SeguimientoPeriodico';
          cuerpo['acuerdo'] = {
            titulo: this.acTitulo().trim(), texto: this.acTexto().trim(), considerandos: this.acConsiderandos().trim() || null, tipo: this.acTipo(), temaId: null,
            responsableId: conTareas ? this.acResponsable() : null, corresponsables: null, plazoTipo: conTareas ? this.acPlazo() : 'SinPlazo',
            plazoDias: conTareas && this.acPlazo() === 'DiasHabiles' ? +this.acDias() : null, fechaFija: conTareas && this.acPlazo() === 'FechaFija' ? this.acFecha() || null : null,
            nivelAcceso: this.acNivel(),
          };
        } else if (t === 'AprobacionActa') cuerpo['actas'] = this.actasSel();
        else cuerpo['objeto'] = this.objeto().trim() || null;
        const r = await firstValueFrom(this.http.post<{ resultado: string; acuerdoNumero?: string | null; firmes?: number; comunicados?: number }>(`${this.base}/votaciones`, cuerpo));
        if (t === 'AprobacionActa' && r.resultado === 'Aprobada') this.avisos.ok(`Actas aprobadas: ${r.firmes ?? 0} acuerdo(s) en firme, ${r.comunicados ?? 0} comunicado(s).`);
        else if (r.acuerdoNumero) this.avisos.ok(`Acuerdo ${r.acuerdoNumero} registrado.`);
        else this.avisos.info(r.resultado === 'Aprobada' ? 'Votación aprobada.' : 'La propuesta fue rechazada.');
        return;
      }
      case 'finalizar':
        await firstValueFrom(this.http.post(`${this.base}/finalizar`, { hora: aHora(this.horaSel()) }));
        this.pestanaSel.set('acta');
        return;
      case 'circular':
        await firstValueFrom(this.http.post(`${this.base}/acta/circular`, { hasta: this.fechaSel() || null }));
        this.avisos.ok('Borrador circulado a los miembros.');
        return;
      case 'cancelar':
        await firstValueFrom(this.http.post(`${this.base}/cancelar`, { motivo: this.texto().trim() || null }));
        return;
      case 'retirar':
        await firstValueFrom(this.http.post(`${this.base}/acta/retirar-portal`, { motivo: this.texto().trim() }));
        this.avisos.ok('Acta retirada del portal.');
        return;
      case 'observacion':
        await firstValueFrom(this.http.post(`${this.base}/observaciones`, { texto: this.texto().trim() }));
        this.avisos.ok('Observación enviada a la Secretaría.');
        return;
      case 'resolver':
        await firstValueFrom(this.http.post(`${this.base}/observaciones/${this.obsSel()}/resolver`, { incorporada: this.incorporar(), respuesta: this.texto().trim() || null }));
        return;
      case 'intervencion': {
        const u = this.inUsuario();
        const cuerpo = { usuarioId: u && !u.startsWith('n:') ? u : null, orador: this.inOrador().trim(), texto: this.texto().trim(), marcaTiempo: this.inMarca().trim() || null };
        if (this.inId()) await firstValueFrom(this.http.put(`${this.base}/intervenciones/${this.inId()}`, cuerpo));
        else await firstValueFrom(this.http.post(`${this.base}/puntos/${this.inPunto()}/intervenciones`, cuerpo));
        return;
      }
    }
  }
}
