import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, ViewEncapsulation, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe } from '@shared/comunes';
import { EditorTexto, depurarHtml } from '@shared/editor-texto';
import { Icono } from '@shared/icono';
import { pedirTexto, preguntar } from '@shared/pregunta';

type TipoObs = 'Cambio' | 'Agregar' | 'Eliminar' | 'General';
type EstadoObs = 'Pendiente' | 'Aprobada' | 'Descartada' | 'Retirada';
interface Observacion {
  id: string; usuarioId: string; nombre: string; tipo: TipoObs; bloque: number | null; textoOriginal: string | null; textoPropuesto: string | null;
  motivo: string | null; estado: EstadoObs; respuesta: string | null; textoAplicado: string | null; aplicadaAMano: boolean; resueltoPorNombre: string | null;
  resueltoEn: string | null; creadoEn: string; mia: boolean;
}
interface Revision {
  id: string; titulo: string; fecha: string; horaInicio: string | null; lugar: string | null; modalidad: string; estado: string; borradorId: string;
  circuladaEn: string | null; observacionesHasta: string | null; yo: string;
  documento: { estado: string; revision: number; cuerpoHtml: string | null; enWord: boolean };
  editable: boolean; rol: { creador: boolean; jefatura: boolean; participante: boolean };
  puedeCircular: boolean; puedeObservar: boolean; puedeResolver: boolean; jefaturas: string[];
  plazo: { dias: number; hasta: string | null; vencido: boolean; restantes: number; terminada: boolean; revisores: number; sinResponder: number };
  puedeEnviarFirma: boolean; bloqueoFirma: string | null;
  participantes: { id: string; nombre: string; asistencia: string; observaciones: number; conforme: string | null }[];
  observaciones: Observacion[];
}
interface Pieza { t: string; k: 'igual' | 'quita' | 'pone'; }

/** El mismo selector usa el servidor (BloquesCuerpo.Selector): no cambiar uno sin el otro. */
const SELECTOR = 'p,h1,h2,h3,h4,li,td,th,blockquote,div';

/** Texto visible de un párrafo, igual que el servidor: los saltos de línea se conservan y los espacios se juntan. */
function textoDe(e: Element): string {
  let s = '';
  const recorrer = (n: Node): void => {
    for (const h of Array.from(n.childNodes)) {
      if (h.nodeType === Node.ELEMENT_NODE && (h as Element).tagName === 'BR') s += '\n';
      else if (h.nodeType === Node.TEXT_NODE) s += h.textContent ?? '';
      else recorrer(h);
    }
  };
  recorrer(e);
  return s.replace(/\r/g, '').split('\n').map((l) => l.replace(/\s+/g, ' ').trim()).join('\n').trim();
}

/** Diferencias por palabra entre dos textos (lo que se quita y lo que se pone). */
export function diferencias(a: string, b: string): Pieza[] {
  const x = a.split(/(\s+)/).filter((t) => t.length), y = b.split(/(\s+)/).filter((t) => t.length);
  if (x.length * y.length > 2_000_000) return [{ t: a, k: 'quita' }, { t: b, k: 'pone' }];
  const n = x.length, m = y.length;
  const l: Uint32Array[] = Array.from({ length: n + 1 }, () => new Uint32Array(m + 1));
  for (let i = n - 1; i >= 0; i--) for (let j = m - 1; j >= 0; j--) l[i][j] = x[i] === y[j] ? l[i + 1][j + 1] + 1 : Math.max(l[i + 1][j], l[i][j + 1]);
  const r: Pieza[] = [];
  const poner = (t: string, k: Pieza['k']): void => { const u = r[r.length - 1]; if (u && u.k === k) u.t += t; else r.push({ t, k }); };
  let i = 0, j = 0;
  while (i < n && j < m) {
    if (x[i] === y[j]) { poner(x[i], 'igual'); i++; j++; }
    else if (l[i + 1][j] >= l[i][j + 1]) poner(x[i++], 'quita');
    else poner(y[j++], 'pone');
  }
  while (i < n) poner(x[i++], 'quita');
  while (j < m) poner(y[j++], 'pone');
  return r;
}

const NOMBRE_TIPO: Record<TipoObs, string> = { Cambio: 'Cambio de texto', Agregar: 'Agregar párrafo', Eliminar: 'Quitar párrafo', General: 'Observación general' };
const CLASE_ESTADO: Record<EstadoObs, string> = { Pendiente: 'aviso', Aprobada: 'ok', Descartada: 'error', Retirada: '' };

/**
 * Revisión del cuerpo de la minuta por los participantes. Quien participa hace clic en un párrafo y propone reescribirlo,
 * agregar otro después o quitarlo (o deja una observación general). La jefatura ve lo propuesto con las diferencias marcadas
 * y lo aprueba (pasa al documento, tal cual o ajustado) o lo descarta; es la única que cambia el cuerpo directamente.
 */
@Component({
  selector: 'app-revision-minuta',
  imports: [FormsModule, RouterLink, Icono, FechaPipe, EditorTexto],
  changeDetection: ChangeDetectionStrategy.OnPush,
  // El texto de la minuta se pinta fuera de la plantilla (innerHTML): los estilos no se encapsulan; todas las clases llevan «rm-».
  encapsulation: ViewEncapsulation.None,
  styles: `
    .rm-cab { display: flex; justify-content: space-between; gap: 1rem; flex-wrap: wrap; align-items: flex-start; margin-bottom: .8rem; }
    .rm-cab h1 { margin: .15rem 0 .2rem; }
    .rm-meta { display: flex; gap: .5rem; flex-wrap: wrap; align-items: center; color: var(--texto-suave); font-size: .9rem; }
    .rm-rejilla { display: grid; grid-template-columns: minmax(0, 1.55fr) minmax(320px, 1fr); gap: 1rem; align-items: start; }
    @media (max-width: 1000px) { .rm-rejilla { grid-template-columns: minmax(0, 1fr); } }
    .rm-lateral { display: grid; gap: 1rem; position: sticky; top: 1rem; max-height: calc(100vh - 2rem); overflow: auto; padding-bottom: .2rem; }
    @media (max-width: 1000px) { .rm-lateral { position: static; max-height: none; } }
    .rm-hoja { background: #fff; color: #1f2937; border: 1px solid var(--borde); border-radius: 12px; padding: clamp(1rem, 3vw, 2.4rem); box-shadow: 0 1px 3px rgba(15, 23, 42, .06);
      line-height: 1.6; font-size: .98rem; overflow-x: auto; }
    .rm-hoja :is(table) { border-collapse: collapse; width: 100%; margin: .5rem 0; }
    .rm-hoja :is(td, th) { border: 1px solid #d6dbe4; padding: .3rem .5rem; vertical-align: top; }
    .rm-hoja .rm-bloque { border-radius: 6px; transition: background-color .12s, box-shadow .12s; scroll-margin: 6rem; position: relative; }
    .rm-hoja.rm-observable .rm-bloque { cursor: pointer; }
    .rm-hoja.rm-observable .rm-bloque:hover, .rm-hoja .rm-bloque:focus-visible { background: #eef3fb; box-shadow: 0 0 0 3px #eef3fb; outline: none; }
    .rm-hoja .rm-bloque.rm-con-obs { background: #fff7e0; box-shadow: 0 0 0 3px #fff7e0; }
    .rm-hoja .rm-bloque.rm-con-obs::after { content: attr(data-n); position: absolute; right: -.4rem; top: -.55rem; min-width: 1.2rem; height: 1.2rem; padding: 0 .3rem;
      border-radius: 999px; background: #C9A84C; color: #1D2958; font: 700 .7rem/1.2rem system-ui, sans-serif; text-align: center; }
    .rm-hoja .rm-bloque.rm-sel { background: #e3ebfa; box-shadow: 0 0 0 3px #1D2958; }
    .rm-firma { display: flex; gap: .6rem; align-items: center; justify-content: space-between; flex-wrap: wrap; width: 100%; }
    .rm-firma .btn { white-space: nowrap; }
    .rm-guia { display: flex; flex-wrap: wrap; gap: .5rem; align-items: center; font-size: .86rem; color: var(--texto-suave); margin: 0 0 .6rem; }
    .rm-guia .btn { white-space: nowrap; }
    .rm-compositor textarea { width: 100%; min-height: 7rem; font: inherit; line-height: 1.5; }
    .rm-tipos { display: flex; gap: .35rem; flex-wrap: wrap; margin: .3rem 0 .6rem; }
    .rm-tipos button { border: 1px solid var(--borde); background: var(--sup-1); border-radius: 999px; padding: .35rem .8rem; font: inherit; font-size: .85rem; cursor: pointer; color: var(--texto); }
    .rm-tipos button[aria-pressed='true'] { background: var(--marca); border-color: var(--marca); color: #fff; }
    .rm-cita { border-left: 3px solid var(--borde); padding: .25rem .6rem; color: var(--texto-suave); font-size: .88rem; white-space: pre-wrap; margin: .3rem 0 .5rem;
      max-height: 7.5rem; overflow: auto; }
    .rm-dif { white-space: pre-wrap; font-size: .9rem; line-height: 1.55; background: var(--sup-2, #f7f8fb); border-radius: 8px; padding: .5rem .65rem; margin: .4rem 0; }
    .rm-dif del, .rm-quita { background: #fde2e1; color: #8a1c1c; text-decoration: line-through; text-decoration-thickness: 1px; }
    .rm-dif ins, .rm-pone { background: #dcf5e3; color: #14532d; text-decoration: none; }
    .rm-obs { border: 1px solid var(--borde); border-radius: 10px; padding: .7rem .8rem; display: grid; gap: .25rem; background: var(--sup-1); }
    .rm-obs.rm-activa { border-color: #1D2958; box-shadow: 0 0 0 2px rgba(29, 41, 88, .15); }
    .rm-obs-cab { display: flex; justify-content: space-between; gap: .5rem; align-items: center; flex-wrap: wrap; }
    .rm-obs-cab b { font-size: .92rem; }
    .rm-ir { background: none; border: 0; padding: 0; color: var(--marca); font: inherit; font-size: .82rem; cursor: pointer; text-decoration: underline; }
    .rm-acciones { display: flex; gap: .4rem; flex-wrap: wrap; margin-top: .3rem; }
    .rm-motivo { font-size: .86rem; color: var(--texto-suave); font-style: italic; }
    .rm-resolucion { font-size: .82rem; color: var(--texto-suave); border-top: 1px dashed var(--borde); padding-top: .35rem; margin-top: .2rem; }
    .rm-filtros { display: flex; gap: .3rem; flex-wrap: wrap; }
    .rm-lista { display: grid; gap: .6rem; }
    .rm-persona { display: flex; justify-content: space-between; gap: .5rem; padding: .35rem 0; border-top: 1px solid var(--borde-suave); font-size: .9rem; }
    .rm-persona:first-of-type { border-top: 0; }
    .rm-campo { display: grid; gap: .25rem; font-size: .86rem; margin-top: .5rem; }
    .rm-campo input { font: inherit; }
    .rm-oculto { position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%); white-space: nowrap; }
  `,
  template: `
    @if (r(); as m) {
      <div class="rm-cab">
        <div>
          @if (m.rol.creador) { <a class="tenue pequeno" [routerLink]="['/actas-reunion', m.id]"><app-icono nombre="arrow-left" [tam]="14" /> Volver a la minuta</a> }
          <h1>{{ m.titulo }}</h1>
          <div class="rm-meta">
            <span>{{ m.fecha | fecha: false }}@if (m.horaInicio) { · {{ m.horaInicio }} }@if (m.lugar) { · {{ m.lugar }} }</span>
            @if (m.editable && m.circuladaEn && m.plazo.vencido) { <span class="pastilla">Plazo de revisión vencido</span> }
            @else if (m.editable) { <span class="pastilla info">En redacción · recibe observaciones</span> }
            @else if (m.estado === 'Archivada') { <span class="pastilla ok">Emitida y archivada</span> }
            @else { <span class="pastilla">Enviada a firma · ya no recibe observaciones</span> }
            @if (m.observacionesHasta && m.editable && !m.plazo.vencido) {
              <span class="pastilla aviso">Hasta el {{ m.observacionesHasta | fecha: false }} · {{ textoRestantes(m.plazo.restantes) }}</span>
            }
          </div>
        </div>
        <div class="rm-acciones">
          <button class="btn fantasma chico" type="button" (click)="cargar()"><app-icono nombre="refresh-cw" [tam]="14" />Actualizar</button>
          @if (m.rol.creador) { <a class="btn sec chico" [routerLink]="['/redactar', m.borradorId]"><app-icono nombre="file-text" [tam]="14" />Abrir el documento</a> }
        </div>
      </div>

      @if (m.rol.jefatura) {
        <div class="aviso-banda info"><app-icono nombre="shield-check" /><div><b>Usted es la jefatura de esta minuta.</b> Es la única persona que modifica el cuerpo directamente.
          Lo que propongan los participantes no entra al documento hasta que usted lo apruebe; lo que descarte no se aplica.</div></div>
      } @else if (m.puedeObservar) {
        <div class="aviso-banda info"><app-icono nombre="message-square-text" /><div><b>Haga clic en un párrafo para proponer un cambio</b>, o deje una observación general.
          {{ m.jefaturas.length > 1 ? 'Las jefaturas' : 'La jefatura' }} ({{ m.jefaturas.join(', ') }}) {{ m.jefaturas.length > 1 ? 'aprueban o descartan' : 'aprueba o descarta' }} cada propuesta antes de que pase al documento.</div></div>
      }
      @if (m.puedeCircular && !m.circuladaEn) {
        <div class="aviso-banda aviso"><app-icono nombre="triangle-alert" /><div>Los participantes todavía no han recibido la minuta.
          <button class="btn chico" type="button" style="margin-left:.4rem" (click)="circular()"><app-icono nombre="send" [tam]="14" />Enviar a los participantes</button></div></div>
      }
      @if (m.rol.jefatura && m.editable && m.circuladaEn) {
        <div class="aviso-banda" [class.ok]="m.puedeEnviarFirma" [class.info]="!m.puedeEnviarFirma">
          <app-icono [nombre]="m.puedeEnviarFirma ? 'circle-check' : 'clock'" />
          <div class="rm-firma">
            @if (m.puedeEnviarFirma) {
              <span><b>Terminó la revisión.</b>
                @if (m.plazo.vencido && m.plazo.sinResponder) { Venció el plazo y {{ m.plazo.sinResponder }} persona(s) no respondieron: se entiende que no tienen observaciones. }
                @else if (m.plazo.vencido) { Venció el plazo de revisión. }
                @else { Respondieron todos los participantes. }
                Ya puede enviarla a firma.</span>
              <button class="btn chico" type="button" (click)="enviarAFirma()" [disabled]="ocupado()"><app-icono nombre="pen-line" [tam]="14" />Enviar a firma</button>
            } @else {
              <span>{{ m.bloqueoFirma }}</span>
            }
          </div>
        </div>
      } @else if (m.editable && m.circuladaEn && m.plazo.vencido && !m.rol.jefatura) {
        <div class="aviso-banda aviso"><app-icono nombre="clock" /><div>El plazo para revisar la minuta venció el {{ m.observacionesHasta | fecha: false }}: ya no se reciben observaciones.
          {{ m.jefaturas.length > 1 ? 'Las jefaturas pueden' : 'La jefatura puede' }} enviarla a firma con el texto vigente.</div></div>
      }
      @if (m.documento.enWord && m.editable) {
        <div class="aviso-banda aviso"><app-icono nombre="triangle-alert" /><div>El cuerpo se está trabajando en Word: solo se reciben observaciones generales, que la jefatura incorpora en Word.</div></div>
      }

      <div class="rm-rejilla">
        <section aria-labelledby="t-doc">
          <h2 id="t-doc" class="rm-oculto">Texto de la minuta</h2>
          @if (editando()) {
            <div class="tarjeta">
              <div class="tarjeta-cab"><h2>Editar el cuerpo</h2>
                <span class="rm-acciones"><button class="btn fantasma chico" type="button" (click)="editando.set(false)">Cancelar</button>
                  <button class="btn chico" type="button" (click)="guardarCuerpo()" [disabled]="ocupado()"><app-icono nombre="save" [tam]="14" />Guardar</button></span></div>
              <app-editor-texto [valor]="borradorCuerpo()" (cambio)="borradorCuerpo.set($event)" etiqueta="Cuerpo de la minuta" />
            </div>
          } @else {
            @if (m.puedeObservar && !m.documento.enWord) { <p class="rm-guia"><app-icono nombre="pencil" [tam]="14" />Seleccione un párrafo, un punto o una celda para proponer un cambio.</p> }
            @if (m.rol.jefatura && m.editable && !m.documento.enWord) {
              <p class="rm-guia"><button class="btn sec chico" type="button" (click)="editar()"><app-icono nombre="pen-line" [tam]="14" />Editar el cuerpo directamente</button>
                <span>Los párrafos marcados en dorado tienen observaciones pendientes.</span></p>
            }
            <div #hoja class="rm-hoja" [class.rm-observable]="observable()" (click)="clicHoja($event)" (keydown)="teclaHoja($event)"></div>
          }
        </section>

        <aside class="rm-lateral" aria-label="Observaciones">
          @if (componiendo(); as c) {
            <section class="tarjeta rm-compositor" aria-labelledby="t-comp">
              <div class="tarjeta-cab"><h2 id="t-comp">{{ c.tipo === 'General' ? 'Observación general' : 'Proponer un cambio' }}</h2>
                <button class="btn fantasma chico" type="button" (click)="cancelarComposicion()" aria-label="Cerrar sin enviar"><app-icono nombre="x" [tam]="14" /></button></div>
              @if (c.tipo !== 'General') {
                <div class="rm-tipos" role="group" aria-label="Qué propone">
                  <button type="button" [attr.aria-pressed]="c.tipo === 'Cambio'" (click)="tipo('Cambio')">Reescribir</button>
                  @if (!celda()) { <button type="button" [attr.aria-pressed]="c.tipo === 'Agregar'" (click)="tipo('Agregar')">Agregar después</button> }
                  <button type="button" [attr.aria-pressed]="c.tipo === 'Eliminar'" (click)="tipo('Eliminar')">{{ celda() ? 'Vaciar la celda' : 'Quitar' }}</button>
                </div>
                <div class="pequeno tenue">Texto actual:</div>
                <div class="rm-cita">{{ c.original }}</div>
              }
              @if (c.tipo === 'Eliminar') {
                <p class="pequeno">Se propone {{ celda() ? 'dejar vacía esta celda' : 'quitar este párrafo del documento' }}.</p>
              } @else {
                <label class="rm-campo">{{ c.tipo === 'Cambio' ? 'Cómo debe quedar' : c.tipo === 'Agregar' ? 'Texto que se agrega después' : 'Su observación' }}
                  <textarea name="propuesto" maxlength="8000" [ngModel]="c.texto" (ngModelChange)="texto($event)"></textarea></label>
                @if (c.tipo === 'Cambio' && c.texto.trim() && c.texto.trim() !== c.original) {
                  <div class="pequeno tenue" style="margin-top:.4rem">Así se verá el cambio:</div>
                  <div class="rm-dif">@for (p of diferenciasDe(c.original, c.texto); track $index) {@if (p.k === 'quita') {<del>{{ p.t }}</del>} @else if (p.k === 'pone') {<ins>{{ p.t }}</ins>} @else {<span>{{ p.t }}</span>}}</div>
                }
              }
              @if (c.tipo !== 'General') {
                <label class="rm-campo">Motivo (opcional)<input name="motivo" maxlength="2000" [ngModel]="c.motivo" (ngModelChange)="motivo($event)" placeholder="Por qué se propone" /></label>
              }
              <div class="rm-acciones" style="margin-top:.7rem">
                <button class="btn" type="button" (click)="enviar()" [disabled]="ocupado() || !listo()"><app-icono nombre="send" [tam]="14" />Enviar a la jefatura</button>
                <button class="btn fantasma" type="button" (click)="cancelarComposicion()">Cancelar</button>
              </div>
            </section>
          } @else if (m.puedeObservar) {
            <section class="tarjeta">
              <div class="rm-acciones">
                <button class="btn sec" type="button" (click)="general()"><app-icono nombre="message-square-text" [tam]="16" />Observación general</button>
                @if (m.rol.participante) {
                  <button class="btn fantasma" type="button" (click)="conforme()" [disabled]="ocupado()"><app-icono nombre="circle-check" [tam]="16" />{{ yaConforme() ? 'Revisado: sin más observaciones' : 'Revisé: sin observaciones' }}</button>
                }
              </div>
            </section>
          }

          @if (resolviendo(); as z) {
            <section class="tarjeta rm-compositor" aria-labelledby="t-ajuste">
              <div class="tarjeta-cab"><h2 id="t-ajuste">Ajustar y aprobar</h2></div>
              <p class="pequeno tenue">Propuesta de {{ z.o.nombre }}. Corrija el texto antes de pasarlo al documento.</p>
              <label class="rm-campo">Texto que pasa al documento<textarea name="ajuste" maxlength="8000" [ngModel]="z.texto" (ngModelChange)="ajuste($event)"></textarea></label>
              <label class="rm-campo">Nota para {{ z.o.nombre }} (opcional)<input name="nota" maxlength="2000" [ngModel]="z.respuesta" (ngModelChange)="nota($event)" /></label>
              <div class="rm-acciones" style="margin-top:.7rem">
                <button class="btn" type="button" (click)="aprobar(z.o, z.texto, z.respuesta)" [disabled]="ocupado() || !z.texto.trim()"><app-icono nombre="check" [tam]="14" />Aprobar con este texto</button>
                <button class="btn fantasma" type="button" (click)="resolviendo.set(null)">Cancelar</button>
              </div>
            </section>
          }

          <section class="tarjeta" aria-labelledby="t-obs">
            <div class="tarjeta-cab"><h2 id="t-obs">Observaciones</h2>
              <div class="rm-filtros" role="group" aria-label="Filtrar observaciones">
                <button class="btn chico" [class.fantasma]="filtro() !== 'pendientes'" type="button" [attr.aria-pressed]="filtro() === 'pendientes'" (click)="filtro.set('pendientes')">Pendientes ({{ pendientes().length }})</button>
                <button class="btn chico" [class.fantasma]="filtro() !== 'todas'" type="button" [attr.aria-pressed]="filtro() === 'todas'" (click)="filtro.set('todas')">Todas ({{ m.observaciones.length }})</button>
              </div></div>
            @if (bloqueFiltro() !== null) {
              <p class="pequeno">Del párrafo seleccionado · <button class="rm-ir" type="button" (click)="bloqueFiltro.set(null); seleccionado.set(null)">ver todas</button></p>
            }
            <div class="rm-lista">
              @for (o of visibles(); track o.id) {
                <article class="rm-obs" [class.rm-activa]="o.bloque !== null && o.bloque === seleccionado()">
                  <div class="rm-obs-cab">
                    <b>{{ o.nombre }}@if (o.mia) { <small class="tenue"> (usted)</small> }</b>
                    <span class="pastilla {{ claseEstado(o.estado) }}">{{ o.estado }}</span>
                  </div>
                  <div class="pequeno tenue">{{ nombreTipo(o.tipo) }} · {{ o.creadoEn | fecha }}
                    @if (o.bloque !== null) { · <button class="rm-ir" type="button" (click)="irAlBloque(o)">ver en el texto</button> }</div>
                  @switch (o.tipo) {
                    @case ('Cambio') {
                      <div class="rm-dif">@for (p of diferenciasDe(o.textoOriginal ?? '', o.textoAplicado ?? o.textoPropuesto ?? ''); track $index) {@if (p.k === 'quita') {<del>{{ p.t }}</del>} @else if (p.k === 'pone') {<ins>{{ p.t }}</ins>} @else {<span>{{ p.t }}</span>}}</div>
                    }
                    @case ('Agregar') {
                      <div class="rm-cita">Después de: {{ recortar(o.textoOriginal) }}</div>
                      <div class="rm-dif"><ins>{{ o.textoAplicado ?? o.textoPropuesto }}</ins></div>
                    }
                    @case ('Eliminar') { <div class="rm-dif"><del>{{ o.textoOriginal }}</del></div> }
                    @default { <div class="rm-dif">{{ o.textoPropuesto }}</div> }
                  }
                  @if (o.motivo) { <div class="rm-motivo">Motivo: {{ o.motivo }}</div> }
                  @if (o.estado !== 'Pendiente' && o.resueltoPorNombre) {
                    <div class="rm-resolucion">{{ o.estado === 'Aprobada' ? 'Aprobada' : 'Descartada' }} por {{ o.resueltoPorNombre }} · {{ o.resueltoEn | fecha }}
                      @if (o.aplicadaAMano) { · incorporada a mano }
                      @if (o.textoAplicado && o.textoAplicado !== o.textoPropuesto) { · con ajustes }
                      @if (o.respuesta) { <br />«{{ o.respuesta }}» }</div>
                  }
                  @if (o.estado === 'Pendiente') {
                    <div class="rm-acciones">
                      @if (m.puedeResolver && m.editable) {
                        @if (o.tipo === 'General') {
                          <button class="btn chico" type="button" (click)="aprobar(o, null, null, true)" [disabled]="ocupado()"><app-icono nombre="check" [tam]="14" />Aceptar (la incorporo)</button>
                        } @else {
                          <button class="btn chico" type="button" (click)="aprobar(o, null, null)" [disabled]="ocupado()"><app-icono nombre="check" [tam]="14" />Aprobar</button>
                          @if (o.tipo !== 'Eliminar') { <button class="btn sec chico" type="button" (click)="ajustar(o)" [disabled]="ocupado()"><app-icono nombre="pencil" [tam]="14" />Ajustar y aprobar</button> }
                        }
                        <button class="btn fantasma chico" type="button" (click)="descartar(o)" [disabled]="ocupado()"><app-icono nombre="x" [tam]="14" />Descartar</button>
                      }
                      @if (o.mia) { <button class="btn fantasma chico" type="button" (click)="retirar(o)" [disabled]="ocupado()"><app-icono nombre="undo-2" [tam]="14" />Retirar</button> }
                    </div>
                  }
                </article>
              } @empty {
                <p class="tenue pequeno">{{ filtro() === 'pendientes' ? 'No hay observaciones pendientes.' : 'Todavía no hay observaciones.' }}</p>
              }
            </div>
          </section>

          @if ((m.rol.jefatura || m.rol.creador) && m.participantes.length) {
            <section class="tarjeta" aria-labelledby="t-part">
              <div class="tarjeta-cab"><h2 id="t-part">Participantes</h2>
                <small class="tenue">{{ revisaron() }} de {{ m.participantes.length }} revisaron</small></div>
              @for (p of m.participantes; track p.id) {
                <div class="rm-persona"><span>{{ p.nombre }}</span>
                  @if (p.conforme) { <span class="pastilla ok">Conforme</span> }
                  @else if (p.observaciones) { <span class="pastilla info">{{ p.observaciones }} observación(es)</span> }
                  @else { <span class="tenue pequeno">{{ m.circuladaEn ? 'Sin respuesta' : 'No enviada' }}</span> }
                </div>
              }
            </section>
          }
        </aside>
      </div>
    } @else if (!cargando()) {
      <section class="tarjeta"><p>{{ error() ?? 'No se encontró la minuta.' }}</p><a class="btn" routerLink="/inicio">Volver al inicio</a></section>
    }
  `,
})
export class RevisionMinuta {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly router = inject(Router);
  private readonly id = inject(ActivatedRoute).snapshot.paramMap.get('id')!;
  private readonly hoja = viewChild<ElementRef<HTMLDivElement>>('hoja');

  protected readonly r = signal<Revision | null>(null);
  protected readonly cargando = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly ocupado = signal(false);
  protected readonly filtro = signal<'pendientes' | 'todas'>('pendientes');
  protected readonly seleccionado = signal<number | null>(null);
  protected readonly bloqueFiltro = signal<number | null>(null);
  protected readonly editando = signal(false);
  protected readonly borradorCuerpo = signal('');
  protected readonly componiendo = signal<{ tipo: TipoObs; bloque: number | null; original: string; texto: string; motivo: string } | null>(null);
  protected readonly resolviendo = signal<{ o: Observacion; texto: string; respuesta: string } | null>(null);
  private bloques: { el: HTMLElement; texto: string; etiqueta: string }[] = [];

  protected readonly pendientes = computed(() => (this.r()?.observaciones ?? []).filter((o) => o.estado === 'Pendiente'));
  protected readonly visibles = computed(() => {
    const b = this.bloqueFiltro();
    const lista = this.filtro() === 'pendientes' ? this.pendientes() : (this.r()?.observaciones ?? []);
    return [...(b === null ? lista : lista.filter((o) => o.bloque === b))].reverse();
  });
  protected readonly observable = computed(() => {
    const m = this.r();
    return !!m && (m.puedeObservar || m.rol.jefatura) && !m.documento.enWord;
  });
  protected readonly revisaron = computed(() => (this.r()?.participantes ?? []).filter((p) => p.conforme || p.observaciones).length);
  protected readonly yaConforme = computed(() => {
    const m = this.r();
    return !!m && !!m.participantes.find((p) => p.id === m.yo)?.conforme;
  });
  protected readonly celda = computed(() => {
    const c = this.componiendo();
    return !!c && c.bloque !== null && ['td', 'th'].includes(this.bloques[c.bloque]?.etiqueta ?? '');
  });
  protected readonly listo = computed(() => {
    const c = this.componiendo();
    if (!c) return false;
    if (c.tipo === 'Eliminar') return true;
    if (!c.texto.trim()) return false;
    return c.tipo !== 'Cambio' || c.texto.trim() !== c.original;
  });

  constructor() {
    void this.cargar();
    // Cada vez que cambia el cuerpo (o se sale de la edición), se vuelve a pintar la hoja y a numerar sus párrafos.
    effect(() => {
      const m = this.r(), h = this.hoja(), editando = this.editando();
      if (!m || !h || editando) return;
      untracked(() => this.pintar(h.nativeElement, m));
    });
    // Las marcas de selección y de observaciones pendientes se actualizan sin volver a pintar.
    effect(() => {
      const sel = this.seleccionado(), pend = this.pendientes();
      untracked(() => this.marcar(sel, pend));
    });
  }

  protected async cargar(): Promise<void> {
    try {
      const m = await firstValueFrom(this.http.get<Revision>(`/api/actas-reunion/${this.id}/revision`));
      this.r.set(m);
      this.error.set(null);
    } catch (e) { this.error.set(mensajeError(e)); }
    finally { this.cargando.set(false); }
  }

  private pintar(h: HTMLDivElement, m: Revision): void {
    h.innerHTML = m.documento.cuerpoHtml ? depurarHtml(m.documento.cuerpoHtml) : '<p><em>El documento todavía no tiene cuerpo.</em></p>';
    const todos = Array.from(h.querySelectorAll<HTMLElement>(SELECTOR)).filter((e) => !e.querySelector(SELECTOR));
    this.bloques = todos.map((el, i) => {
      el.classList.add('rm-bloque');
      el.dataset['i'] = String(i);
      if (this.observable()) { el.tabIndex = 0; el.setAttribute('aria-label', `Párrafo ${i + 1}: ${textoDe(el).slice(0, 80)}`); }
      return { el, texto: textoDe(el), etiqueta: el.tagName.toLowerCase() };
    });
    this.marcar(this.seleccionado(), this.pendientes());
  }

  private marcar(sel: number | null, pend: Observacion[]): void {
    const cuenta = new Map<number, number>();
    for (const o of pend) if (o.bloque !== null) cuenta.set(o.bloque, (cuenta.get(o.bloque) ?? 0) + 1);
    this.bloques.forEach((b, i) => {
      b.el.classList.toggle('rm-sel', i === sel);
      const n = cuenta.get(i) ?? 0;
      b.el.classList.toggle('rm-con-obs', n > 0 && i !== sel);
      if (n) b.el.dataset['n'] = String(n); else delete b.el.dataset['n'];
    });
  }

  protected clicHoja(ev: Event): void {
    const el = (ev.target as HTMLElement).closest<HTMLElement>('.rm-bloque');
    if (!el || !this.observable()) return;
    ev.preventDefault();
    this.elegir(Number(el.dataset['i']));
  }

  protected teclaHoja(ev: KeyboardEvent): void {
    if (ev.key !== 'Enter' && ev.key !== ' ') return;
    this.clicHoja(ev);
  }

  private elegir(i: number): void {
    const m = this.r()!;
    this.seleccionado.set(i);
    if (m.rol.jefatura) {
      // La jefatura ve lo que se propuso para ese párrafo.
      this.bloqueFiltro.set(i);
      this.filtro.set('todas');
      return;
    }
    if (!m.puedeObservar) return;
    const b = this.bloques[i];
    this.componiendo.set({ tipo: 'Cambio', bloque: i, original: b.texto, texto: b.texto, motivo: '' });
    this.mostrarCompositor();
  }

  protected general(): void {
    this.seleccionado.set(null);
    this.componiendo.set({ tipo: 'General', bloque: null, original: '', texto: '', motivo: '' });
    this.mostrarCompositor();
  }

  /** En pantallas angostas el panel queda debajo del texto: se lleva a la vista y se enfoca el campo. */
  private mostrarCompositor(): void {
    setTimeout(() => {
      const c = document.querySelector<HTMLElement>('.rm-compositor');
      if (!c) return;
      if (window.innerWidth <= 1000) c.scrollIntoView({ behavior: 'smooth', block: 'start' });
      c.querySelector<HTMLTextAreaElement>('textarea')?.focus({ preventScroll: true });
    });
  }

  protected tipo(t: TipoObs): void {
    this.componiendo.update((c) => c && { ...c, tipo: t, texto: t === 'Cambio' ? c.original : t === 'Agregar' ? '' : c.texto });
  }
  protected texto(v: string): void { this.componiendo.update((c) => c && { ...c, texto: v }); }
  protected motivo(v: string): void { this.componiendo.update((c) => c && { ...c, motivo: v }); }
  protected ajuste(v: string): void { this.resolviendo.update((z) => z && { ...z, texto: v }); }
  protected nota(v: string): void { this.resolviendo.update((z) => z && { ...z, respuesta: v }); }

  protected cancelarComposicion(): void { this.componiendo.set(null); this.seleccionado.set(null); }

  protected async enviar(): Promise<void> {
    const c = this.componiendo();
    if (!c) return;
    this.ocupado.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/actas-reunion/${this.id}/observaciones`, {
        tipo: c.tipo, bloque: c.bloque, textoOriginal: c.tipo === 'General' ? null : c.original,
        textoPropuesto: c.tipo === 'Eliminar' ? null : c.texto, motivo: c.motivo || null,
      }));
      this.avisos.ok('Observación enviada a la jefatura.');
      this.componiendo.set(null);
      this.seleccionado.set(null);
      this.filtro.set('pendientes');
      await this.cargar();
    } catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.ocupado.set(false); }
  }

  protected async retirar(o: Observacion): Promise<void> {
    if (!(await preguntar('¿Retirar su observación? La jefatura ya no la verá.', { aceptar: 'Retirar' }))) return;
    await this.accion(() => this.http.post(`/api/actas-reunion/${this.id}/observaciones/${o.id}/retirar`, {}), 'Observación retirada.');
  }

  protected ajustar(o: Observacion): void {
    this.resolviendo.set({ o, texto: o.textoPropuesto ?? '', respuesta: '' });
  }

  protected async aprobar(o: Observacion, texto: string | null, respuesta: string | null, manual = false): Promise<void> {
    this.ocupado.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/actas-reunion/${this.id}/observaciones/${o.id}/aprobar`, { texto, manual, respuesta: respuesta || null }));
      this.avisos.ok(manual ? 'Observación aceptada: incorpórela en el cuerpo.' : 'Aprobada: el cambio pasó al documento.');
      this.resolviendo.set(null);
      await this.cargar();
      if (manual && o.tipo === 'General' && this.r()?.editable && !this.r()?.documento.enWord) this.editar();
    } catch (e) {
      const conflicto = e instanceof HttpErrorResponse && e.status === 409 && e.error?.conflicto;
      if (conflicto && (await preguntar(`${mensajeError(e)} ¿La marca como aprobada porque ya la incorporó a mano?`, { aceptar: 'Marcar como aprobada' }))) {
        this.ocupado.set(false);
        await this.aprobar(o, null, respuesta, true);
        return;
      }
      if (!conflicto) this.avisos.error(mensajeError(e));
    } finally { this.ocupado.set(false); }
  }

  protected async descartar(o: Observacion): Promise<void> {
    const motivo = await pedirTexto(`¿Descartar la observación de ${o.nombre}? El cambio no se aplica al documento.`,
      { etiqueta: 'Motivo para quien la hizo (opcional)', minimo: 0, maximo: 2000 }, { aceptar: 'Descartar', peligro: true });
    if (motivo === null) return;
    await this.accion(() => this.http.post(`/api/actas-reunion/${this.id}/observaciones/${o.id}/descartar`, { respuesta: motivo || null }), 'Observación descartada.');
  }

  protected async conforme(): Promise<void> {
    await this.accion(() => this.http.post(`/api/actas-reunion/${this.id}/conforme`, {}), 'Gracias: la jefatura verá que revisó el texto.');
  }

  protected async circular(): Promise<void> {
    if (!(await preguntar('¿Enviar la minuta a los participantes del personal? Tendrán 3 días hábiles para revisarla y enviar sus observaciones.', { aceptar: 'Enviar' }))) return;
    await this.accion(() => this.http.post(`/api/actas-reunion/${this.id}/circular`, {}), 'Se avisó a los participantes.');
  }

  protected textoRestantes(n: number): string {
    return n <= 0 ? 'vence hoy' : n === 1 ? 'queda 1 día hábil' : `quedan ${n} días hábiles`;
  }

  protected async enviarAFirma(): Promise<void> {
    const m = this.r();
    if (!m) return;
    const sin = m.plazo.sinResponder;
    const aviso = sin && m.plazo.vencido ? ` ${sin} participante(s) no respondieron en el plazo.` : '';
    if (!(await preguntar(`¿Enviar la minuta a firma con el texto vigente?${aviso} Después ya no se reciben observaciones.`, { aceptar: 'Enviar a firma' }))) return;
    this.ocupado.set(true);
    try {
      const res = await firstValueFrom(this.http.post<{ borradorId: string; remitente: boolean }>(`/api/actas-reunion/${this.id}/enviar-firma`, {}));
      if (res.remitente) {
        this.avisos.ok('La minuta quedó lista para firmar: emítala y fírmela desde el documento.');
        await this.router.navigate(['/redactar', res.borradorId]);
      } else {
        this.avisos.ok('Se envió a firma: las personas firmantes recibieron el aviso.');
        await this.cargar();
      }
    } catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.ocupado.set(false); }
  }

  protected editar(): void {
    this.borradorCuerpo.set(this.r()?.documento.cuerpoHtml ?? '');
    this.componiendo.set(null);
    this.editando.set(true);
  }

  protected async guardarCuerpo(): Promise<void> {
    const m = this.r()!;
    this.ocupado.set(true);
    try {
      await firstValueFrom(this.http.put(`/api/actas-reunion/${this.id}/cuerpo`, { cuerpoHtml: this.borradorCuerpo(), revision: m.documento.revision }));
      this.avisos.ok('Cuerpo guardado.');
      this.editando.set(false);
      await this.cargar();
    } catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.ocupado.set(false); }
  }

  protected irAlBloque(o: Observacion): void {
    const b = o.bloque === null ? undefined : this.bloqueDe(o);
    if (b === undefined) { this.avisos.error('Ese párrafo ya no está en el texto (cambió o se quitó).'); return; }
    this.seleccionado.set(b);
    this.bloques[b].el.scrollIntoView({ behavior: 'smooth', block: 'center' });
    this.bloques[b].el.focus({ preventScroll: true });
  }

  /** El párrafo de la observación: por su posición si el texto coincide; si no, por su texto. */
  private bloqueDe(o: Observacion): number | undefined {
    const norm = (t: string): string => t.replace(/\s+/g, ' ').trim();
    const orig = norm(o.textoOriginal ?? '');
    if (o.bloque !== null && this.bloques[o.bloque] && norm(this.bloques[o.bloque].texto) === orig) return o.bloque;
    const i = this.bloques.findIndex((b) => norm(b.texto) === orig);
    return i >= 0 ? i : (o.bloque !== null && this.bloques[o.bloque] ? o.bloque : undefined);
  }

  private async accion(f: () => ReturnType<HttpClient['post']>, ok: string): Promise<void> {
    this.ocupado.set(true);
    try { await firstValueFrom(f()); this.avisos.ok(ok); await this.cargar(); }
    catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.ocupado.set(false); }
  }

  protected diferenciasDe(a: string, b: string): Pieza[] { return diferencias(a, b); }
  protected nombreTipo(t: TipoObs): string { return NOMBRE_TIPO[t]; }
  protected claseEstado(e: EstadoObs): string { return CLASE_ESTADO[e]; }
  protected recortar(t: string | null): string { return !t ? '' : t.length > 140 ? t.slice(0, 140) + '…' : t; }
}
