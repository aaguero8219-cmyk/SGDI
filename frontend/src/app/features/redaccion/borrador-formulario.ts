import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, signal, untracked, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Destinatario } from '@core/archivo';
import { ConfiguracionService } from '@core/configuracion.service';
import { CatalogosService, descargarProtegido } from '@core/documentos';
import { EstadoSesionFirma, FirmaRubrica, SesionFirmaCreada } from '@core/firma-digital';
import { FuentesService, opcionDe } from '@core/fuentes';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { ElementoCatalogo, Unidad } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { OficinaService } from '@core/oficina';
import {
  Borrador as ModeloBorrador, CampoPlantilla, CLASE_ESTADO_BORRADOR, CorreoEnvio, DestinoEnvio, NOMBRE_ESTADO_BORRADOR, PersonaOpcion, ResultadoEnvio, atendidasTexto,
} from '@core/produccion';
import { SesionService } from '@core/sesion.service';
import { AgenteFirma } from '@shared/agente-firma';
import { FechaPipe } from '@shared/comunes';
import { Corresponsales } from '@shared/corresponsales';
import { EditorTexto, htmlConContenido } from '@shared/editor-texto';
import { Icono } from '@shared/icono';
import { Productor } from '@shared/productor';
import { OpcionSel, Selector } from '@shared/selector';
import { Visor } from '@shared/visor';
import { HistorialRevision } from './historial-revision';

import { preguntar } from '@shared/pregunta';
import { UsarComoBase } from './usar-como-base';
import { DestinosFrecuentesService } from '@core/destinos-frecuentes';
interface DestinatarioResuelto {
  texto: string; tipo: 'interno' | 'externo' | 'libre'; nombre: string; correo: string | null; usuarioId: string | null; unidadId: string | null; unidad: string | null;
}

type Paso = 'datos' | 'cuerpo' | 'envio' | 'revision';

interface Form {
  titulo: string; nivelAcceso: string; destinatario: string; asunto: string; cuerpoHtml: string; expedienteId: string; remitentes: string[];
  areaProductoraId: string; procesoProductorId: string; campos: Record<string, string>; destinos: DestinoEnvio[]; correos: CorreoEnvio[];
  unaSolaArea: boolean;
  firmaEnOrden: boolean;
}

/** Área productora de un remitente (la de su unidad). */
interface AreaRemitente { personaId: string; areaId: string | null; area: string | null; }

/** Dos fechas del servidor son el mismo instante (la base guarda microsegundos; la memoria, más precisión). */
function mismoInstante(a: string | null | undefined, b: string | null | undefined): boolean {
  if (!a || !b) return a === b;
  return new Date(a).getTime() === new Date(b).getTime();
}

interface EnteCorreo { id: string; nombre: string; correo: string | null; contacto: string | null; activo: boolean; }

/**
 * Redacción con plantilla de formulario, en una sola columna: datos del tipo documental, cuerpo con formato, destinos y
 * documento armado. Sin revisión aparte: quien firma lo emite y firma (agente o RÚBRICA), y si firma otra persona se le
 * envía directamente; ella lo emite y firma o lo devuelve. Al firmarse sale solo a sus destinos. Las acciones van en una
 * barra fija al pie.
 */
/** El borrador es de una minuta de reunión: quién cambia el cuerpo y en qué va la revisión de los participantes. */
interface InfoMinuta {
  actaId: string; cuerpoLibre: boolean; pendientes: number; circulada: boolean; puedeCircular: boolean; participantes: number; observacionesHasta: string | null;
}

@Component({
  selector: 'app-borrador-formulario',
  imports: [FormsModule, RouterLink, Icono, FechaPipe, Productor, Selector, Corresponsales, EditorTexto, Visor, AgenteFirma, HistorialRevision],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(document:keydown.control.s)': 'atajoGuardar($event)' },
  template: `
    @if (b(); as b) {
      <div class="pagina-cab">
        <div>
          <a class="btn fantasma chico" routerLink="/redactar" style="margin-left:-.6rem"><app-icono nombre="arrow-left" [tam]="14" />Redacción</a>
          <div class="ceja">{{ tipo(b.tipoDocumental) }} · {{ b.plantilla ?? 'Plantilla' }} · {{ b.autor }} @if (b.respondeAId) { · respuesta a <a class="mono" [routerLink]="['/documentos', b.respondeAId]">{{ b.respondeA }}</a> }</div>
          <h1>{{ f().titulo || f().asunto || 'Sin título' }}</h1>
          <div class="fila-btn" style="margin-top:6px"><span [class]="'pastilla ' + clase()">{{ nombreEstado() }}</span>
            @if (b.requiereFirma) { <span class="pastilla info"><app-icono nombre="signature" [tam]="12" /> Firma digital</span> }
            <small class="tenue">{{ quienFirma() }}</small>
            @if (editable()) { <small class="tenue">· {{ guardando() ? 'Guardando…' : sucio() ? 'Cambios sin guardar' : 'Guardado' }}</small> }</div>
        </div>
        @if (sesion.tiene('documentos.crear')) {
          <div class="fila-btn"><button class="btn sec" type="button" (click)="usarComoBase()" title="Borrador nuevo con el mismo tipo, destinatarios, datos y cuerpo">
            <app-icono nombre="copy" [tam]="16" />Usar como base</button>
            <button class="btn fantasma" type="button" (click)="guardarModelo()" title="Guardarlo con un nombre para empezar desde él en «Nuevo documento»">
            <app-icono nombre="star" [tam]="16" />Guardar como modelo</button></div> }
      </div>

      @if (b.estado === 'Devuelto' && b.observacionRevision) {
        <div class="aviso-banda aviso" style="margin-bottom:1rem"><app-icono nombre="undo-2" /><div><b>Devuelto por {{ b.firmante ?? b.revisor }}:</b> {{ b.observacionRevision }}</div></div> }
      @if (b.estado === 'Aprobado') {
        <div class="aviso-banda info" style="margin-bottom:1rem"><app-icono nombre="signature" />
          <div>@if (corrigiendo()) { <b>Está corrigiendo el documento.</b> Puede cambiar todo: datos, cuerpo, remitentes y envío. Al aprobarlo y firmarlo, {{ b.autor }} recibe el aviso con lo que cambió. }
            @else if (soyFirmante() && b.enSuplenciaDe) { <b>{{ b.autor }} se lo envió a {{ b.enSuplenciaDe }} para firmar; usted lo suple con firma.</b> Si está bien, apruébelo y fírmelo: queda con su firma «en suplencia de» {{ b.enSuplenciaDe }}. Si hay que corregirlo, devuélvaselo a {{ b.autor }} con un comentario.
              @if (remitentesEf().length > 1) { Al emitirlo, los demás remitentes ({{ nombres(remitentesEf(), comoRemitente()) }}) lo firman digitalmente después. } }
            @else if (soyFirmante()) { <b>{{ b.autor }} le envió este documento para firmar.</b> Revíselo: si está bien, apruébelo y fírmelo; si no, corríjalo usted mismo o devuélvaselo con un comentario.
              @if (remitentesEf().length > 1) { Al emitirlo, los demás remitentes ({{ nombres(remitentesEf(), yo()) }}) lo firman digitalmente después. } }
            @else { <b>Enviado a firma de {{ nombres(remitentesEf()) }}</b>@if (b.enviadoEn) { el {{ b.enviadoEn | fecha }}}. Si se lo devuelven, podrá corregirlo. }</div></div> }
      @if (b.estado === 'EnRevision') {
        <div class="aviso-banda info" style="margin-bottom:1rem"><app-icono nombre="eye" /><div>En revisión por {{ b.revisor }} desde {{ b.enviadoEn | fecha }} (circuito anterior).</div></div> }
      @if (b.estado === 'Emitido') {
        <div class="aviso-banda" [class.ok]="listoEnvio()" [class.aviso]="!listoEnvio()" style="margin-bottom:1rem">
          <app-icono [nombre]="listoEnvio() ? 'circle-check' : 'signature'" />
          <div><b>Emitido como <span class="mono">{{ b.codigoDocumento }}</span>.</b>
            @if (b.requiereFirma && !b.firmadoDigitalmente) {
              @if (b.firmaEnOrden && faltanFirmar().length) { Se firma en orden: ahora le toca a <b>{{ nombres([faltanFirmar()[0]!]) }}</b>@if (faltanFirmar().length > 1) {; después, {{ nombres(faltanFirmar().slice(1)) }}}. Se envía cuando hayan firmado todos. }
              @else { Falta la firma digital de {{ nombres(faltanFirmar()) }}: se envía cuando hayan firmado todos los remitentes. } }
            @else if (b.enviadoDestinosEn) { Enviado a sus destinos el {{ b.enviadoDestinosEn | fecha }}. }
            @else if (destinosTotales() > 0) { El envío tiene destinos pendientes. }
            <a [routerLink]="['/documentos', b.documentoId]">Ver el documento</a></div></div>
      }
      @if (minuta(); as mn) {
        @if (mn.puedeCircular && !mn.circulada) {
          <div class="aviso-banda aviso rev-minuta" style="margin-bottom:1rem"><app-icono nombre="users" />
            <div><b>Envíe la minuta a revisión de los participantes.</b>
              @if (mn.participantes) { Las {{ mn.participantes }} persona(s) del personal que participaron tendrán 3 días hábiles para proponer ajustes; la jefatura los aprueba o los descarta antes de firmar. }
              @else { Todavía no hay personas del personal entre los participantes: agréguelas en la minuta para que la revisen. }
              <div class="fila-btn" style="margin-top:.5rem">
                @if (mn.participantes) {
                  <button class="btn chico" type="button" (click)="enviarARevision(mn.actaId, mn.participantes)" [disabled]="enviandoRevision()"><app-icono nombre="send" [tam]="14" />{{ enviandoRevision() ? 'Enviando…' : 'Enviar a revisión' }}</button>
                }
                <a class="btn sec chico" [routerLink]="['/actas-reunion', mn.actaId]" [queryParams]="{ paso: 1 }"><app-icono nombre="user-plus" [tam]="14" />Agregar participantes</a>
              </div></div></div>
        } @else if (mn.circulada && b.estado !== 'Emitido') {
          <div class="aviso-banda info" style="margin-bottom:1rem"><app-icono nombre="message-square-text" />
            <div><b>La minuta está en revisión de los participantes</b>@if (mn.observacionesHasta) { hasta el {{ mn.observacionesHasta | fecha: false }}}.
              @if (mn.pendientes) { Hay {{ mn.pendientes }} observación(es) por resolver. }
              <a [routerLink]="['/actas-reunion', mn.actaId, 'revision']">Abrir la revisión</a>
              @if (mn.puedeCircular) { · <a [routerLink]="['/actas-reunion', mn.actaId]" [queryParams]="{ paso: 1 }">Agregar participantes</a> }</div></div>
        }
      }
      @if (rubrica(); as r) {
        <div class="aviso-banda info pequeno" style="margin-bottom:1rem"><app-icono nombre="refresh-cw" [class.giro]="r.estado === 'Pendiente'" />
          <div>Firma en RÚBRICA {{ r.codigo }}: {{ r.estado === 'Pendiente' ? 'esperando que firme en la otra pestaña…' : r.estado }}
            <div class="fila-btn" style="margin-top:.4rem">
              @if (r.urlFirma && r.estado === 'Pendiente') { <a class="btn sec chico" [href]="r.urlFirma" target="_blank" rel="noopener">Abrir RÚBRICA</a> }
              <button class="btn sec chico" type="button" (click)="consultarRubrica()">Comprobar</button>
              @if (r.estado === 'Pendiente') { <button class="btn fantasma chico" type="button" (click)="cancelarRubrica()">Cancelar</button> }</div></div></div>
      }

      <nav aria-label="Pasos de la redacción">
        <ol class="pasos-redaccion">
          @for (p of pasos; track p.v; let i = $index) {
            <li><button type="button" [attr.aria-current]="paso() === p.v ? 'step' : null" [class.listo]="pasoListo(p.v)" (click)="ir(p.v)">
              <span class="num">@if (pasoListo(p.v) && paso() !== p.v) { <app-icono nombre="check" [tam]="12" /> } @else { {{ i + 1 }} }</span>{{ p.t }}</button></li>
          }
        </ol>
      </nav>

      <section class="tarjeta pila redaccion-unica" [attr.aria-label]="nombrePaso()">
        @switch (paso()) {
          @case ('datos') {
            <div class="tarjeta-cab"><div><h2>Datos del documento</h2><p>Lo que la plantilla de {{ tipo(b.tipoDocumental) }} pone en su lugar: destinatarios, asunto y sus datos propios.</p></div></div>
            <div class="rejilla-campos">
              <label class="campo" style="grid-column:1/-1"><span>Título</span>
                <input name="titulo" maxlength="300" placeholder="Si lo deja vacío, se usa el asunto" [ngModel]="f().titulo" (ngModelChange)="campo('titulo', $event)" [disabled]="!editable()" />
                @if (errores()['titulo']) { <small class="error-campo">{{ errores()['titulo'] }}</small> }</label>
              <div class="campo" style="grid-column:1/-1"><span id="et-dest">Destinatarios</span>
                <app-corresponsales name="dest" multiple aria-labelledby="et-dest" [ngModel]="f().destinatario" (ngModelChange)="campo('destinatario', $event)" [disabled]="!editable()" /></div>
              <label class="campo" style="grid-column:1/-1"><span>Asunto</span>
                <input name="asunto" maxlength="500" [ngModel]="f().asunto" (ngModelChange)="campo('asunto', $event)" [disabled]="!editable()" /></label>
            </div>
            @if (defs().length) {
              <h3 class="subtitulo-seccion">Datos de {{ tipo(b.tipoDocumental) }}</h3>
              <div class="rejilla-campos">
                @for (c of defs(); track c.clave) {
                  <label class="campo" [style.grid-column]="c.tipo === 'TextoLargo' ? '1/-1' : null"><span>{{ c.etiqueta }} @if (c.obligatorio) { <em>*</em> }</span>
                    @switch (c.tipo) {
                      @case ('TextoLargo') { <textarea [name]="'c-' + c.clave" rows="3" maxlength="4000" [ngModel]="valor(c)" (ngModelChange)="dato(c, $event)" [disabled]="!editable()"></textarea> }
                      @case ('Fecha') { <input [name]="'c-' + c.clave" type="date" [ngModel]="valor(c)" (ngModelChange)="dato(c, $event)" [disabled]="!editable()" /> }
                      @case ('Numero') { <input [name]="'c-' + c.clave" type="number" step="any" [ngModel]="valor(c)" (ngModelChange)="dato(c, $event === null ? '' : '' + $event)" [disabled]="!editable()" /> }
                      @case ('Lista') {
                        <select [name]="'c-' + c.clave" [ngModel]="valor(c)" (ngModelChange)="dato(c, $event)" [disabled]="!editable()">
                          <option value="">Elija…</option>
                          @for (o of c.opciones ?? []; track o) { <option [value]="o">{{ o }}</option> }</select> }
                      @default { <input [name]="'c-' + c.clave" maxlength="500" [ngModel]="valor(c)" (ngModelChange)="dato(c, $event)" [disabled]="!editable()" /> }
                    }
                    @if (errores()['campos.' + c.clave]) { <small class="error-campo">{{ errores()['campos.' + c.clave] }}</small> }
                    @else if (c.ayuda) { <small class="ayuda">{{ c.ayuda }}</small> }
                  </label>
                }
              </div>
            }
            <h3 class="subtitulo-seccion">Quién firma</h3>
            <div class="rejilla-campos">
              <div class="campo" style="grid-column:1/-1"><span id="et-rem">Remitentes <em>*</em></span>
                <app-selector name="remitentes" multiple sinTodos aria-labelledby="et-rem" [opciones]="optFirmantes()" placeholder="Elija quién firma el documento (uno o varios)"
                  [disabled]="!editable()" [ngModel]="f().remitentes" (ngModelChange)="campo('remitentes', $event)" vacio="Nadie tiene permiso de firma." />
                @if (errores()['remitentes'] || errores()['firmanteId']) { <small class="error-campo">{{ errores()['remitentes'] || errores()['firmanteId'] }}</small> }
                @else if (editable()) { <small class="ayuda">{{ ayudaRemitentes() }}</small> }
                @if (f().remitentes.length > 1) {
                  <label class="interruptor" style="margin-top:.4rem">Firmar en el orden de la lista<input type="checkbox" name="firmaEnOrden" [disabled]="!editable()" [ngModel]="f().firmaEnOrden" (ngModelChange)="campo('firmaEnOrden', $event)" /></label>
                  <small class="ayuda">En orden, cada remitente recibe el aviso cuando firmó el anterior.</small>
                }</div>
              @if (unidadesAsociadas().length) {
                <div class="campo" style="grid-column:1/-1"><span>Unidades asociadas</span>
                  <div class="unidades-fijas" style="display:flex;flex-wrap:wrap;gap:.35rem;margin:.2rem 0" aria-label="Unidades que quedan asociadas al documento">
                    @for (u of unidadesAsociadas(); track u.nombre) {
                      <span class="pastilla" [class.info]="u.rol === 'Remite'" [title]="'Se asocia sola por ' + (u.rol === 'Remite' ? 'un remitente' : 'un destinatario') + '; no se puede quitar'">
                        <app-icono nombre="lock" [tam]="11" /> {{ u.nombre }} · {{ u.rol }}</span>
                    }
                  </div>
                  <small class="ayuda">Se asocian solas con las unidades de remitentes y destinatarios: no se pueden quitar.</small></div>
              }
            </div>
            <details class="mas-opciones" [open]="masAbierto()" (toggle)="masAbierto.set($any($event.target).open)">
              <summary><b>Más opciones</b> <small class="tenue">{{ resumenMas() }}</small></summary>
            <div class="rejilla-campos">
              <label class="campo"><span>Nivel de acceso</span>
                <select name="nivel" [ngModel]="f().nivelAcceso" (ngModelChange)="campo('nivelAcceso', $event)" [disabled]="!editable()">
                  @for (n of niveles(); track n.codigo) { <option [value]="n.codigo">{{ n.nombre }}</option> }</select>
                @if (errores()['nivelAcceso']) { <small class="error-campo">{{ errores()['nivelAcceso'] }}</small> }</label>
              <label class="campo" style="grid-column:1/-1"><span>Expediente</span>
                <app-selector name="exp" [fuente]="expAbiertos" placeholder="Sin expediente" [disabled]="!editable()"
                  [ngModel]="f().expedienteId" (ngModelChange)="campo('expedienteId', $event)" />
                @if (errores()['expedienteId']) { <small class="error-campo">{{ errores()['expedienteId'] }}</small> }</label>
            </div>
            @if (editable()) {
              <app-productor [heredado]="!!f().expedienteId" [sugerir]="false" [errores]="errores()" [fija]="areaFija()"
                [area]="f().areaProductoraId" (areaChange)="campo('areaProductoraId', $event)"
                [proceso]="f().procesoProductorId" (procesoChange)="campo('procesoProductorId', $event)" />
              @if (!f().expedienteId && areasDistintas().length > 1) {
                <div class="areas-rem">
                  <div class="areas-rem-cab">
                    <span class="areas-rem-tit"><app-icono nombre="network" [tam]="15" />Áreas productoras</span>
                    <label class="interruptor">Dejar una sola área productora
                      <input type="checkbox" [ngModel]="f().unaSolaArea" (ngModelChange)="unaSola($event)" /></label>
                  </div>
                  @if (f().unaSolaArea) {
                    <label class="campo"><span>Área productora del documento</span>
                      <select [ngModel]="f().areaProductoraId" (ngModelChange)="campo('areaProductoraId', $event)">
                        @for (a of areasDistintas(); track a.id) { <option [value]="a.id">{{ a.corto }}{{ a.personas ? ' (' + a.personas + ')' : '' }}</option> }</select></label>
                  } @else {
                    <p class="ayuda">Hay remitentes de distintas áreas: el documento queda con todas, en el orden de los remitentes.</p>
                    <ol class="areas-rem-lista">
                      @for (a of areasDistintas(); track a.id; let i = $index) {
                        <li><b>{{ a.corto }}</b>@if (a.personas) { <small class="tenue"> · {{ a.personas }}</small> }@if (i === 0) { <span class="pastilla info">Principal</span> }</li>
                      }
                    </ol>
                  }
                </div>
              }
            }
            </details>
          }
          @case ('cuerpo') {
            <div class="tarjeta-cab"><div><h2>Cuerpo del documento</h2><p>Escriba solo el contenido. El encabezado, los datos, la firma y el pie los pone la plantilla; el formato que dé aquí se respeta.</p></div></div>
            @if (minuta(); as mn) {
              @if (!mn.cuerpoLibre) {
                <div class="aviso-banda info"><app-icono nombre="lock" /><div><b>El cuerpo de esta minuta solo lo modifica la jefatura.</b>
                  Proponga sus cambios como observaciones: la jefatura los aprueba (pasan al documento) o los descarta.
                  <a [routerLink]="['/actas-reunion', mn.actaId, 'revision']">Ir a la revisión de la minuta</a></div></div>
              } @else if (mn.pendientes) {
                <div class="aviso-banda aviso"><app-icono nombre="message-square-text" /><div>Hay {{ mn.pendientes }} observación(es) de participantes por resolver.
                  <a [routerLink]="['/actas-reunion', mn.actaId, 'revision']">Revisarlas</a></div></div>
              }
            }
            @if (b.cuerpoEnWord) {
              <div class="cuerpo-word" role="status">
                <span class="ico-c info"><app-icono nombre="file-text" [tam]="22" /></span>
                <div class="txt">
                  <b>{{ cuerpoEditable() ? 'El cuerpo se trabaja en Word' : 'El cuerpo se trabajó en Word' }}</b>
                  <small>@if (b.cuerpoWordGuardadoEn) { Último guardado: {{ b.cuerpoWordGuardadoEn | fecha }} }
                    @if (wordAbierto()) { <span class="pastilla info"><app-icono nombre="lock" [tam]="11" /> Abierto en Word</span> }</small>
                  @if (cuerpoEditable()) {
                    <p class="pequeno tenue">Use todas las herramientas de Word y guarde con <kbd>Ctrl</kbd>+<kbd>S</kbd>: los cambios llegan solos aquí. Al armar el documento, la plantilla del tipo documental pone el membrete, los datos, la firma, la página y la tipografía institucional.</p>
                  }
                </div>
                <div class="acciones-word">
                  @if (cuerpoEditable()) { <button class="btn" type="button" (click)="abrirWord()" [disabled]="abriendoWord()"><app-icono nombre="file-text" [tam]="16" />Abrir en Word</button> }
                  <button class="btn sec" type="button" (click)="ir('revision')"><app-icono nombre="eye" [tam]="16" />Ver documento armado</button>
                </div>
              </div>
              <div class="fila-word">
                <button class="btn fantasma chico" type="button" (click)="descargarCuerpoWord()"><app-icono nombre="download" [tam]="14" />Descargar .docx</button>
                @if (cuerpoEditable()) {
                  <label class="btn fantasma chico" title="Reemplaza el cuerpo con un .docx trabajado en Word">
                    <app-icono nombre="upload" [tam]="14" />Subir .docx
                    <input type="file" accept=".docx,application/vnd.openxmlformats-officedocument.wordprocessingml.document" hidden (change)="subirCuerpoWord($any($event.target))" /></label>
                  <button class="btn fantasma chico" type="button" (click)="dejarWord()"><app-icono nombre="undo-2" [tam]="14" />Volver al editor del navegador</button>
                }
              </div>
              @if (cuerpoEditable()) {
                <small class="ayuda">¿No se abrió Word? Necesita Word de escritorio (Microsoft 365 o 2016 en adelante) y aceptar abrir el enlace. También puede descargar el .docx, trabajarlo y subirlo.</small>
              }
            } @else {
              @if (cuerpoEditable() && oficina.disponible()) {
                <div class="aviso-banda info pequeno ofrece-word"><app-icono nombre="file-text" />
                  <div><b>¿Prefiere Word?</b> Trabaje el cuerpo en el Word de su equipo, con todo su formato; al guardar vuelve aquí y el sistema lo monta en la plantilla.</div>
                  <button class="btn sec chico" type="button" (click)="abrirWord()" [disabled]="abriendoWord()"><app-icono nombre="file-text" [tam]="14" />Abrir en Word</button></div>
              }
              <app-editor-texto [valor]="f().cuerpoHtml" (cambio)="campo('cuerpoHtml', $event)" [deshabilitado]="!cuerpoEditable()" />
            }
            @if (errores()['cuerpoHtml'] || errores()['cuerpo']) { <small class="error-campo">{{ errores()['cuerpoHtml'] || errores()['cuerpo'] }}</small> }
          }
          @case ('envio') {
            <div class="tarjeta-cab"><div><h2>A dónde se envía</h2>
              <p>{{ b.requiereFirma ? 'Al completarse la firma digital, el sistema lo envía solo a estos destinos.' : 'Al emitirse, el sistema lo envía solo a estos destinos.' }}</p></div></div>
            <h3 class="pequeno" style="margin:0">Personas destinatarias</h3>
            @if (automaticos().length) {
              <p class="pequeno tenue" style="margin:.2rem 0 .4rem">Se toman de «Destinatarios» sin que tenga que agregarlas: cada persona lo recibe en su bandeja y por correo,
                y el documento queda asociado a su unidad.</p>
              <ul class="lista">
                @for (a of automaticos(); track a.texto) {
                  <li><span class="fila-boton"><span class="ico-c"><app-icono [nombre]="a.tipo === 'interno' ? 'circle-user' : a.tipo === 'externo' ? 'building-2' : 'circle-help'" /></span>
                    <span class="txt"><b>{{ a.nombre }}</b><small>{{ detalleAutomatico(a) }}</small></span></span></li>
                }
              </ul>
              @if (unidadesAutomaticas().length) {
                <div class="aviso-banda info pequeno" style="margin-top:.5rem"><app-icono nombre="building-2" /><div>Queda asociado a: <b>{{ unidadesAutomaticas().join(', ') }}</b>.</div></div>
              }
            } @else { <p class="pequeno tenue" style="margin:0">Elija las personas o entes en «Destinatarios» (paso Datos): el sistema les envía el documento.</p> }
            <h3 class="pequeno" style="margin:.8rem 0 0">Otras unidades o personas dentro de la organización</h3>
            @if (editable()) {
              @if (frecuentes().length) {
                <div class="tipos-recientes" role="group" aria-label="Destinos que usa más"><span class="pequeno tenue">Los que más usa:</span>
                  @for (x of frecuentes(); track x.clave) { <button type="button" class="chip" (click)="agregarDestinos([x.clave])" [title]="'Agregar ' + x.nombre">{{ x.nombre }}</button> }
                </div>
              }
              <label class="campo"><span>Agregar unidades o personas</span>
                <app-selector name="rapido" multiple [opciones]="optRapido()" placeholder="Busque y elija varias de una vez" [ngModel]="rapido()" (ngModelChange)="agregarDestinos($event)" /></label>
            }
            @for (d of f().destinos; track $index; let i = $index) {
              @if (!esAutomatico(d)) {
              <div class="campo-def" style="grid-template-columns:minmax(160px,2fr) minmax(120px,1fr) auto">
                <div><b class="pequeno">{{ nombreDestino(d) }}</b></div>
                <label class="campo"><span>Para</span>
                  <select [name]="'dt' + i" [ngModel]="d.tipo" (ngModelChange)="cambiarDestino(i, { tipo: $event })" [disabled]="!editable()">
                    <option value="Tramite">Trámite</option><option value="Copia">Copia informativa</option></select></label>
                @if (editable()) { <button class="btn fantasma chico" type="button" (click)="quitarDestino(i)" [attr.aria-label]="'Quitar ' + nombreDestino(d)"><app-icono nombre="trash-2" [tam]="14" /></button> } @else { <span></span> }
                <label class="campo ancho"><span class="sr">Instrucción</span>
                  <input [name]="'di' + i" maxlength="1000" placeholder="Instrucción (opcional): qué se espera de quien lo recibe" [ngModel]="d.instruccion ?? ''"
                    (ngModelChange)="cambiarDestino(i, { instruccion: $event || null })" [disabled]="!editable()" /></label>
              </div>
              }
            }
            @if (!otrosDestinos()) { <p class="pequeno tenue" style="margin:0">Sin otros destinos internos.</p> }

            <h3 class="pequeno" style="margin:.8rem 0 0">Por correo, con el PDF firmado</h3>
            @if (f().nivelAcceso === 'CON' || f().nivelAcceso === 'RES') {
              <div class="aviso-banda info pequeno"><app-icono nombre="lock" /><div>Un documento confidencial o restringido no sale por correo: distribúyalo dentro de la organización.</div></div>
            } @else {
              @if (editable()) {
                <div class="rejilla-campos">
                  <label class="campo"><span>Ente externo registrado</span>
                    <app-selector name="ente" [opciones]="optEntes()" placeholder="Busque el ente (con correo)" [ngModel]="''" (ngModelChange)="agregarEnte($event)" vacio="No hay entes externos con correo." /></label>
                  <label class="campo"><span>Nombre</span><input name="cn" maxlength="200" [ngModel]="nuevoNombre()" (ngModelChange)="nuevoNombre.set($event)" /></label>
                  <label class="campo"><span>Correo</span><input name="cc" type="email" maxlength="200" [ngModel]="nuevoCorreo()" (ngModelChange)="nuevoCorreo.set($event)" (keydown.enter)="$event.preventDefault(); agregarCorreo()" /></label>
                  <div class="campo"><span>&nbsp;</span><button class="btn sec" type="button" (click)="agregarCorreo()" [disabled]="!nuevoCorreo().trim()"><app-icono nombre="plus" [tam]="14" />Agregar</button></div>
                </div>
              }
              <ul class="lista">
                @for (c of f().correos; track c.correo; let i = $index) {
                  <li class="con-boton"><span class="fila-boton"><span class="ico-c"><app-icono nombre="mail" /></span><span class="txt"><b>{{ c.nombre }}</b><small>{{ c.correo }}</small></span>
                    @if (editable()) { <button class="btn fantasma chico" type="button" (click)="quitarCorreo(i)" [attr.aria-label]="'Quitar ' + c.correo"><app-icono nombre="trash-2" [tam]="14" /></button> }</span></li>
                } @empty { <li><small class="tenue">Sin destinatarios por correo.</small></li> }
              </ul>
            }
            @if (errores()['destinos'] || errores()['correos']) { <small class="error-campo">{{ errores()['destinos'] || errores()['correos'] }}</small> }
          }
          @case ('revision') {
            <div class="tarjeta-cab"><div><h2>{{ b.estado === 'Emitido' ? 'Documento emitido' : 'Documento armado' }}</h2>
              <p>{{ b.estado === 'Emitido' ? 'El PDF registrado, con su consecutivo y firmas.' : 'Así queda con la plantilla. Sin validez hasta emitirse: el consecutivo y la firma se agregan al emitir.' }}</p></div>
              @if (b.estado !== 'Emitido') { <button class="btn sec chico" type="button" (click)="armar()" [disabled]="armando()"><app-icono nombre="refresh-cw" [tam]="14" [class.giro]="armando()" />Volver a armar</button> }</div>
            @if (b.estado === 'Emitido' && b.documentoId) {
              <app-visor [url]="'/api/documentos/' + b.documentoId + '/versiones/' + (b.versionDocumento ?? 1) + '/contenido'" tipo="application/pdf" [nombre]="(b.codigoDocumento ?? '') + '.pdf'" />
            } @else if (urlArmado()) {
              <app-visor [url]="urlArmado()!" tipo="application/pdf" nombre="Documento armado (vista previa)" textoCarga="Armando el documento con la plantilla…" />
            } @else {
              <p class="tenue pequeno">Guardando y armando el documento…</p>
            }
            @if (devuelve() || (b.estado === 'EnRevision' && soyRevisor())) {
              <label class="campo"><span>Qué debe corregirse <em>*</em></span>
                <textarea name="obs" rows="3" maxlength="1000" [ngModel]="observacion()" (ngModelChange)="observacion.set($event)"></textarea>
                <small class="ayuda">Se le devuelve a {{ b.autor }} con esta observación.</small></label>
            }
            @if (b.estado === 'Emitido') {
              <div class="tarjeta-cab" style="margin-top:.6rem"><h2>Envío</h2></div>
              @if (b.envio?.length) {
                <div class="resultado-envio" role="list">
                  @for (r of b.envio!; track r.clave) {
                    <span role="listitem" class="contents" style="display:contents">
                      <span [class]="'pastilla ' + (r.ok ? 'ok' : 'error')">{{ r.ok ? 'Enviado' : 'Pendiente' }}</span>
                      <span><b>{{ r.destino }}</b><br /><small class="tenue">{{ r.via === 'Correo' ? 'Correo' : 'Bandeja interna' }} · {{ r.detalle }}</small></span>
                      <small class="tenue">{{ r.fecha | fecha }}</small></span>
                  }
                </div>
              } @else if (destinosTotales() === 0) { <p class="tenue pequeno">Este documento no tiene destinos: quedó registrado y puede distribuirlo desde su ficha.</p> }
              @else if (b.requiereFirma && !b.firmadoDigitalmente) { <p class="tenue pequeno">Se enviará a {{ destinosTotales() }} destino(s) al completarse la firma digital.</p> }
            }
          }
        }

        <div class="barra-guardar barra-redaccion">
          <div class="barra-izq">
            @if (anterior(); as p) { <button class="btn fantasma" type="button" (click)="ir(p.v)"><app-icono nombre="chevron-left" [tam]="16" />{{ p.t }}</button> }
            @if (faltan().length && editable()) { <small class="tenue">Falta: {{ faltan().join(', ') }}.</small> }
          </div>
          <div class="fila-btn">
            @if (editable()) {
              @if (esAutor()) { <button class="btn fantasma" type="button" (click)="descartar()">Descartar</button> }
              <button class="btn sec" type="button" (click)="guardar()" [disabled]="!sucio() || guardando()"><app-icono nombre="save" [tam]="16" />Guardar</button>
            }
            @if (siguiente(); as p) {
              <button class="btn" [class.sec]="!!accion()" type="button" (click)="ir(p.v)">{{ p.v === 'revision' ? 'Ver documento armado' : 'Siguiente: ' + p.t.toLowerCase() }}<app-icono nombre="chevron-right" [tam]="16" /></button>
            }
            @switch (accion()) {
              @case ('emitir') {
                <button class="btn" type="button" (click)="emitir()" [disabled]="ocupado() || faltan().length > 0"><app-icono nombre="signature" [tam]="16" />{{ b.requiereFirma ? 'Emitir y firmar' : 'Emitir y enviar' }}</button>
              }
              @case ('enviar-firma') {
                <button class="btn" type="button" (click)="enviarAFirma()" [disabled]="ocupado() || faltan().length > 0"><app-icono nombre="send" [tam]="16" />Enviar a firma</button>
              }
              @case ('elegir-firmante') {
                <button class="btn" type="button" (click)="ir('datos')"><app-icono nombre="user-round" [tam]="16" />Elegir quién firma</button>
              }
              @case ('firmar-recibido') {
                @if (devuelve()) {
                  <button class="btn fantasma" type="button" (click)="devuelve.set(false)">Cancelar</button>
                  <button class="btn sec" type="button" (click)="devolver()" [disabled]="ocupado() || !observacion().trim()"><app-icono nombre="undo-2" [tam]="16" />Devolver a {{ b.autor }}</button>
                } @else {
                  @if (!esAutor()) {
                    <button class="btn sec" type="button" (click)="devuelve.set(true); ir('revision')"><app-icono nombre="undo-2" [tam]="16" />Devolver</button>
                    @if (b.enSuplenciaDe) {
                    } @else if (corrigiendo()) {
                      <button class="btn sec" type="button" (click)="terminarCorreccion()" [disabled]="guardando()"><app-icono nombre="save" [tam]="16" />Terminar corrección</button>
                    } @else {
                      <button class="btn sec" type="button" (click)="corrigiendo.set(true)"><app-icono nombre="pencil" [tam]="16" />Corregir</button>
                    }
                  }
                  <button class="btn" type="button" (click)="emitir()" [disabled]="ocupado() || (corrigiendo() && faltan().length > 0)"><app-icono nombre="signature" [tam]="16" />{{ esAutor() ? (b.requiereFirma ? 'Emitir y firmar' : 'Emitir y enviar') : (b.requiereFirma ? 'Aprobar y firmar' : 'Aprobar y enviar') }}</button>
                }
              }
              @case ('firma-digital') {
                @if (config.firmaRubrica()) { <button class="btn" [class.sec]="config.firmaDigital()" type="button" (click)="firmarRubrica()" [disabled]="iniciandoRubrica() || rubrica()?.estado === 'Pendiente' || rubrica()?.estado === 'Completada'"><app-icono nombre="signature" [tam]="16" />Firmar con RÚBRICA</button> }
                @if (config.firmaDigital()) { <button class="btn" type="button" (click)="firmarAgente()" [disabled]="ocupado()"><app-icono nombre="key-round" [tam]="16" />Firmar con mi tarjeta</button> }
                @if (!config.firmaDigital() && !config.firmaRubrica()) { <small class="error-campo">La firma digital no está habilitada en Parámetros: fírmelo desde la ficha del documento.</small> }
              }
              @case ('reenviar') {
                <button class="btn" type="button" (click)="despachar()" [disabled]="ocupado()"><app-icono nombre="send" [tam]="16" />{{ (b.envio?.length ?? 0) ? 'Reintentar lo pendiente' : 'Enviar ahora' }}</button>
              }
              @case ('revisar-anterior') {
                <button class="btn sec" type="button" (click)="revisar(false)" [disabled]="ocupado() || !observacion().trim()"><app-icono nombre="undo-2" [tam]="16" />Devolver</button>
                <button class="btn" type="button" (click)="revisar(true)" [disabled]="ocupado()"><app-icono nombre="circle-check" [tam]="16" />Aprobar</button>
              }
            }
          </div>
        </div>
      </section>
      <app-historial-revision [id]="b.id" [recarga]="b.revision" />
      <app-agente-firma />
    } @else if (error()) {
      <section class="tarjeta vacio grande"><span class="ico-c error"><app-icono nombre="pen-line" [tam]="26" /></span><h1>{{ error() }}</h1>
        <a class="btn" routerLink="/redactar">Ir a redacción</a></section>
    }
  `,
})
export class BorradorFormulario {
  readonly id = input.required<string>();
  protected readonly expAbiertos = inject(FuentesService).expedientes({ estado: 'Abierto' });
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly avisos = inject(NotificacionesService);
  private readonly comoBase = inject(UsarComoBase);
  protected readonly config = inject(ConfiguracionService);
  protected readonly oficina = inject(OficinaService);
  protected readonly sesion = inject(SesionService);
  private readonly agente = viewChild(AgenteFirma);

  protected readonly pasos: { v: Paso; t: string }[] = [
    { v: 'datos', t: 'Datos' }, { v: 'cuerpo', t: 'Cuerpo' }, { v: 'envio', t: 'Envío' }, { v: 'revision', t: 'Documento' },
  ];
  protected readonly paso = signal<Paso>('datos');
  /** Destinatarios del texto ya identificados: personas internas (con su unidad), entes externos o texto libre. */
  protected readonly automaticos = signal<DestinatarioResuelto[]>([]);
  /** Destino interno que ya sale de «Destinatarios» (se muestra arriba, no en la lista de otros destinos). */
  protected readonly esAutomatico = (d: { usuarioId?: string | null }) =>
    !!d.usuarioId && this.automaticos().some((a) => a.tipo === 'interno' && a.usuarioId === d.usuarioId);
  protected readonly otrosDestinos = computed(() => this.f().destinos.filter((d) => !this.esAutomatico(d)).length);
  protected readonly unidadesAutomaticas = computed(() =>
    [...new Set(this.automaticos().filter((a) => a.tipo === 'interno' && a.unidad).map((a) => a.unidad!))]);
  protected readonly b = signal<ModeloBorrador | null>(null);
  protected readonly f = signal<Form>({
    titulo: '', nivelAcceso: 'INT', destinatario: '', asunto: '', cuerpoHtml: '', expedienteId: '', remitentes: [], areaProductoraId: '', procesoProductorId: '', unaSolaArea: false, firmaEnOrden: false,
    campos: {}, destinos: [], correos: [],
  });
  protected readonly error = signal('');
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly sucio = signal(false);
  protected readonly guardando = signal(false);
  protected readonly ocupado = signal(false);
  protected readonly armando = signal(false);
  protected readonly observacion = signal('');
  protected readonly urlArmado = signal<string | null>(null);
  private armados = 0;
  private espera: ReturnType<typeof setTimeout> | undefined;

  private readonly tipos = signal<Record<string, ElementoCatalogo>>({});
  protected readonly niveles = signal<ElementoCatalogo[]>([]);
  private readonly firmantes = signal<PersonaOpcion[]>([]);
  private readonly unidades = signal<Unidad[]>([]);
  private readonly personas = signal<Destinatario[]>([]);
  private readonly frec = inject(DestinosFrecuentesService);
  /** Los que más usa (lo que distribuye y lo que redacta), sin los que ya son destinos. */
  protected readonly frecuentes = computed(() => {
    const elegidos = new Set(this.f().destinos.map((d) => DestinosFrecuentesService.clave(d)));
    return this.frec.lista().map((d) => {
      const u = this.unidades().find((x) => x.id === d.unidadId);
      const p = d.usuarioId ? this.personas().find((x) => x.id === d.usuarioId) : null;
      return { clave: DestinosFrecuentesService.clave(d), nombre: p ? p.nombre : u ? `${u.nombre} (unidad)` : '' };
    }).filter((x) => x.nombre && !elegidos.has(x.clave)).slice(0, 6);
  });
  private readonly entes = signal<EnteCorreo[]>([]);
  protected readonly rapido = signal<string[]>([]);
  protected readonly nuevoNombre = signal('');
  protected readonly nuevoCorreo = signal('');

  protected readonly yo = computed(() => this.sesion.usuario()?.id);
  protected readonly esAutor = computed(() => this.b()?.autorId === this.yo());
  /** Remitente por el que actúo: yo, o el titular al que suplo con firma. */
  protected readonly comoRemitente = computed(() => this.b()?.enSuplenciaDeId ?? this.yo());
  protected readonly soyRevisor = computed(() => this.b()?.revisorId === this.yo());
  /** Remitentes vigentes: los de pantalla mientras se redacta; si no, los guardados (los de antes: quien firma o el autor). */
  protected readonly remitentesEf = computed(() => {
    const b = this.b();
    if (!b) return [] as string[];
    if (this.editable()) return this.f().remitentes;
    return b.remitentes?.length ? b.remitentes : [b.firmanteId ?? b.autorId];
  });
  /** Soy uno de los remitentes (y puedo firmar). */
  protected readonly soyFirmante = computed(() => !!this.comoRemitente() && this.remitentesEf().includes(this.comoRemitente()!) && this.sesion.tiene('documentos.firmar'));
  /** Remitentes que todavía no firman digitalmente el documento emitido. */
  protected readonly faltanFirmar = computed(() => this.remitentesEf().filter((r) => !(this.b()?.firmaronDigital ?? []).includes(r)));
  /** Remitentes guardados (los de antes: quien firma o el autor). */
  private readonly remitentesGuardados = computed(() => { const b = this.b(); return !b ? [] : b.remitentes?.length ? b.remitentes : [b.firmanteId ?? b.autorId]; });
  /** Le llegó para firmar y no lo redactó: lo aprueba y firma, lo corrige ahí mismo o lo devuelve. */
  protected readonly firmanteRecibe = computed(() => this.b()?.estado === 'Aprobado' && !this.esAutor() && !!this.yo()
    && this.remitentesGuardados().includes(this.comoRemitente()!) && this.puedoFirmar());
  /** Quien firma pidió corregirlo: puede cambiar todo antes de aprobarlo. */
  protected readonly corrigiendo = signal(false);
  /** Si el borrador es de una minuta: el cuerpo solo lo cambia su jefatura (las demás personas proponen observaciones). */
  protected readonly minuta = signal<InfoMinuta | null>(null);
  protected readonly enviandoRevision = signal(false);
  protected readonly cuerpoEditable = computed(() => this.editable() && (this.minuta()?.cuerpoLibre ?? true));
  protected readonly editable = computed(() => (this.esAutor() && (this.b()?.estado === 'Borrador' || this.b()?.estado === 'Devuelto'))
    || (this.firmanteRecibe() && this.corrigiendo()));
  protected readonly puedoFirmar = computed(() => this.sesion.tiene('documentos.firmar'));
  /** Quien redacta no es remitente: no lo emite, se lo envía a los remitentes. */
  protected readonly firmaOtro = computed(() => this.f().remitentes.length > 0 && !this.f().remitentes.includes(this.b()?.autorId ?? ''));
  protected readonly ayudaRemitentes = computed(() => {
    const r = this.f().remitentes;
    if (this.corrigiendo()) return 'Usted lo corrige y lo firma: debe seguir como remitente. Si lo debe firmar otra persona, devuélvalo al autor.';
    if (!r.length) return this.puedoFirmar() ? 'Agréguese usted si lo firma; puede agregar a otras personas.' : 'Usted no tiene permiso de firma: elija a quién se lo envía.';
    if (this.firmaOtro()) return r.length > 1 ? 'Usted no es remitente: se lo enviará; uno lo emite y los demás lo firman digitalmente.' : (this.puedoFirmar() ? 'Usted no es remitente: se lo enviará para que lo emita y firme.' : 'Al terminar, se lo envía para que lo emita y firme (de entrada se propone la jefatura de su unidad). Si debe firmarlo otra persona, cámbiela.');
    return r.length > 1 ? 'Usted lo emite y lo firma; los demás remitentes lo firman digitalmente después.' : 'Usted lo emite y lo firma.';
  });
  /** Área productora de cada remitente (la de su unidad), en el orden de los remitentes. */
  private readonly areasRemitentes = signal<AreaRemitente[]>([]);
  private readonly remitentesSinExpediente = computed(() => (this.f().expedienteId ? [] : this.remitentesEf()));
  /** Áreas distintas de los remitentes, en orden; la primera es la principal. */
  protected readonly areasDistintas = computed(() => {
    const r: { id: string; nombre: string; corto: string; personas: string }[] = [];
    for (const a of this.areasRemitentes()) {
      if (!a.areaId) continue;
      const persona = this.firmantes().find((x) => x.id === a.personaId)?.nombre ?? '';
      const ya = r.find((x) => x.id === a.areaId);
      if (ya) ya.personas = [ya.personas, persona].filter(Boolean).join(', ');
      else r.push({ id: a.areaId, nombre: a.area ?? 'Área', corto: (a.area ?? 'Área').split(' › ').pop() ?? 'Área', personas: persona });
    }
    return r;
  });
  protected readonly areaFija = computed(() => {
    const areas = this.areasDistintas();
    if (!areas.length) return null;
    if (areas.length > 1) return this.f().unaSolaArea ? 'Elegida entre las áreas de los remitentes (abajo).' : 'Principal: la del primer remitente. Las demás se agregan abajo.';
    const p = this.firmantes().find((x) => x.id === this.remitentesEf()[0]);
    return `Se toma de la unidad del remitente${p?.unidad ? ' (' + p.unidad + ')' : ''}.`;
  });

  /** Con varios remitentes: dejar una sola área (por omisión, la del principal) o volver a una por remitente. */
  protected unaSola(valor: boolean): void {
    this.campo('unaSolaArea', valor);
    const areas = this.areasDistintas();
    if (!valor && areas.length) this.campo('areaProductoraId', areas[0].id);
    if (valor && !areas.some((a) => a.id === this.f().areaProductoraId) && areas.length) this.campo('areaProductoraId', areas[0].id);
  }
  /** Unidades de remitentes y de personas destinatarias: se asocian solas al documento y no se pueden quitar. */
  protected readonly unidadesAsociadas = computed(() => {
    const r: { nombre: string; rol: 'Remite' | 'Recibe' }[] = [];
    for (const id of this.remitentesEf()) {
      const u = this.firmantes().find((p) => p.id === id)?.unidad;
      if (u && !r.some((x) => x.nombre === u && x.rol === 'Remite')) r.push({ nombre: u, rol: 'Remite' });
    }
    for (const u of this.unidadesAutomaticas()) if (!r.some((x) => x.nombre === u && x.rol === 'Recibe')) r.push({ nombre: u, rol: 'Recibe' });
    return r;
  });
  /** Quien firma devuelve el documento: se pide la observación en el paso Documento. */
  protected readonly devuelve = signal(false);
  protected readonly quienFirma = computed(() => {
    const b = this.b();
    if (!b) return '';
    if (this.editable()) {
      const r = this.f().remitentes;
      return r.length ? `Remite: ${this.nombres(r)}` : 'Faltan los remitentes';
    }
    return `Remite: ${this.nombres(this.remitentesEf())}`;
  });
  protected readonly anterior = computed(() => { const i = this.pasos.findIndex((p) => p.v === this.paso()); return i > 0 ? this.pasos[i - 1] : null; });
  protected readonly siguiente = computed(() => { const i = this.pasos.findIndex((p) => p.v === this.paso()); return i < this.pasos.length - 1 ? this.pasos[i + 1] : null; });
  /** La acción principal de la barra, según el estado y quién mira. */
  protected readonly accion = computed<'emitir' | 'enviar-firma' | 'elegir-firmante' | 'firmar-recibido' | 'firma-digital' | 'reenviar' | 'revisar-anterior' | null>(() => {
    const b = this.b();
    if (!b) return null;
    if (this.firmanteRecibe()) return 'firmar-recibido';
    if (this.editable()) return !this.f().remitentes.length ? 'elegir-firmante' : this.firmaOtro() ? 'enviar-firma' : 'emitir';
    if (b.estado === 'Aprobado' && this.soyFirmante()) return 'firmar-recibido';
    if (b.estado === 'EnRevision' && this.soyRevisor()) return 'revisar-anterior';
    if (b.estado === 'Emitido' && b.requiereFirma && !b.firmadoDigitalmente && this.soyFirmante() && this.faltanFirmar().includes(this.comoRemitente()!)) return 'firma-digital';
    if (this.puedeReenviar()) return 'reenviar';
    return null;
  });
  protected readonly nombreEstado = computed(() => (this.b() ? NOMBRE_ESTADO_BORRADOR[this.b()!.estado] : ''));
  protected readonly clase = computed(() => (this.b() ? CLASE_ESTADO_BORRADOR[this.b()!.estado] : ''));
  protected readonly nombrePaso = computed(() => this.pasos.find((p) => p.v === this.paso())?.t ?? '');
  /** «Más opciones» del paso Datos (nivel, expediente, productor): plegado salvo que haya un error ahí. */
  protected readonly masAbierto = signal(false);
  protected readonly resumenMas = computed(() => {
    const f = this.f();
    const nivel = this.niveles().find((n) => n.codigo === f.nivelAcceso)?.nombre ?? f.nivelAcceso;
    const area = f.expedienteId ? null : this.areasDistintas()[0]?.corto;
    return [nivel, f.expedienteId ? (this.b()?.expedienteId === f.expedienteId && this.b()?.expediente ? this.b()!.expediente! : 'En un expediente') : 'Sin expediente', area].filter(Boolean).join(' · ');
  });
  protected readonly defs = computed<CampoPlantilla[]>(() => this.b()?.camposPlantilla ?? []);
  protected readonly optFirmantes = computed(() => this.firmantes().map((p) => {
    const o = opcionDe.persona(p);
    return p.id === this.yo() ? { ...o, etiqueta: `${o.etiqueta} (usted)` } : o;
  }));
  protected readonly destinosTotales = computed(() => (this.b()?.destinos?.length ?? 0) + (this.b()?.correos?.length ?? 0));
  protected readonly listoEnvio = computed(() => this.b()?.estado === 'Emitido' && (!this.b()!.requiereFirma || !!this.b()!.firmadoDigitalmente));
  protected readonly puedeReenviar = computed(() => {
    const b = this.b();
    return !!b && this.listoEnvio() && !b.enviadoDestinosEn && this.destinosTotales() > 0 && (this.esAutor() || this.soyFirmante());
  });
  /** Lo que falta, con lo que hay en pantalla (sin esperar al guardado). */
  protected readonly faltan = computed(() => {
    const f = this.f();
    const r = this.defs().filter((c) => c.obligatorio && !(f.campos[c.clave] ?? '').trim()).map((c) => c.etiqueta);
    if (!f.titulo.trim() && !f.asunto.trim()) r.unshift('Título o asunto');
    if (!this.cuerpoListo()) r.push('Cuerpo del documento');
    return r;
  });
  /** El cuerpo tiene contenido: el del editor o, si se trabaja en Word, el texto que guardó Word. */
  protected readonly cuerpoListo = computed(() => (this.b()?.cuerpoEnWord ? !!this.b()!.cuerpo?.trim() : htmlConContenido(this.f().cuerpoHtml)));
  protected readonly abriendoWord = signal(false);
  protected readonly wordAbierto = signal(false);
  private sondeoWord: ReturnType<typeof setInterval> | null = null;
  protected readonly optRapido = computed<OpcionSel[]>(() => {
    const nombre = new Map(this.unidades().map((u) => [u.id, u.nombre]));
    return [
      ...this.unidades().map((u) => ({ ...opcionDe.unidad(u), detalle: 'Toda la unidad' })),
      ...this.personas().filter((p) => p.unidadId && nombre.has(p.unidadId)).map((p) => ({ id: 'p:' + p.id, etiqueta: p.nombre, detalle: nombre.get(p.unidadId!) ?? null, icono: 'circle-user' })),
    ];
  });
  protected readonly optEntes = computed<OpcionSel[]>(() => this.entes().filter((e) => e.activo && e.correo)
    .map((e) => ({ id: e.id, etiqueta: e.nombre, detalle: e.correo, icono: 'building-2' })));

  constructor() {
    // Al llegar al paso de envío (o cambiar los destinatarios estando ahí) se identifica a quién le llegará solo.
    effect((alLimpiar) => {
      const texto = this.f().destinatario;
      if (this.paso() === 'cuerpo' || this.paso() === 'revision') return;
      if (!texto.trim()) { this.automaticos.set([]); return; }
      const t = setTimeout(() => void firstValueFrom(this.http.post<DestinatarioResuelto[]>('/api/corresponsales/resolver', { texto }))
        .then((l) => this.automaticos.set(l)).catch(() => this.automaticos.set([])), 200);
      alLimpiar(() => clearTimeout(t));
    });
    // Las áreas productoras salen de las unidades de los remitentes: se cargan solas al elegirlos o cambiarlos.
    effect(() => {
      const ids = this.remitentesSinExpediente();
      if (!ids.length) { this.areasRemitentes.set([]); return; }
      void firstValueFrom(this.http.get<AreaRemitente[]>('/api/estructura/areas-de-personas', { params: { ids: ids.join(',') } })).then((l) => {
        this.areasRemitentes.set(l);
        const areas = untracked(() => this.areasDistintas());
        if (!areas.length || !untracked(() => this.editable())) return;
        const actual = untracked(() => this.f().areaProductoraId);
        const una = untracked(() => this.f().unaSolaArea) && areas.length > 1;
        // Una por remitente: la principal es la del primero. Una sola: se respeta la elegida si sigue siendo de un remitente.
        const destino = una && areas.some((a) => a.id === actual) ? actual : areas[0].id;
        if (destino !== actual) this.campo('areaProductoraId', destino);
      }).catch(() => this.areasRemitentes.set([]));
    });
    const cat = inject(CatalogosService);
    void cat.mapa('tipo_documental').then((m) => this.tipos.set(m));
    void cat.lista('nivel_acceso').then((l) => this.niveles.set(l.filter((n) => n.codigo !== 'RES' || this.sesion.tiene('documentos.restringidos'))));
    const lista = <T>(url: string, params: Record<string, string>, fijar: (v: T) => void) =>
      void firstValueFrom(this.http.get<T>(url, { params })).then(fijar).catch(() => undefined);
    lista<PersonaOpcion[]>('/api/borradores/personas', { permiso: 'documentos.firmar' }, (l) => this.firmantes.set(l));
    lista<Unidad[]>('/api/unidades', {}, (u) => this.unidades.set(u.filter((x) => x.activa)));
    lista<Destinatario[]>('/api/recepcion/destinatarios', {}, (p) => this.personas.set(p));
    lista<EnteCorreo[]>('/api/entes-externos', {}, (e) => this.entes.set(e));
    if (this.sesion.tiene('documentos.crear')) this.frec.cargar();
    // Guardado automático 1,5 s después del último cambio.
    effect(() => {
      this.f();
      if (!untracked(() => this.sucio() && this.editable())) return;
      clearTimeout(this.espera);
      this.espera = setTimeout(() => void this.guardar(), 1500);
    });
    // Con el cuerpo en Word, se consulta cada pocos segundos si llegaron cambios (solo con la pestaña visible).
    effect(() => {
      const b = this.b();
      const enWord = !!b?.cuerpoEnWord && b.estado !== 'Emitido' && b.estado !== 'Descartado';
      untracked(() => (enWord ? this.iniciarSondeoWord() : this.detenerSondeoWord()));
    });
    inject(DestroyRef).onDestroy(() => { clearTimeout(this.espera); this.detenerSondeo(); this.detenerSondeoWord(); });
  }

  ngOnInit(): void {
    void this.cargar(true);
  }

  protected tipo = (c: string) => this.tipos()[c]?.nombre ?? c;
  protected valor = (c: CampoPlantilla) => this.f().campos[c.clave] ?? '';

  /** Envía la minuta a revisión de los participantes (3 días hábiles) y abre la revisión. */
  protected async enviarARevision(actaId: string, n: number): Promise<void> {
    if (!await preguntar(`¿Enviar la minuta a revisión de ${n} participante(s) del personal? Tendrán 3 días hábiles para proponer ajustes; la jefatura los aprueba o los descarta.`, { aceptar: 'Enviar a revisión' })) return;
    if (this.sucio() && !(await this.guardar())) return;
    this.enviandoRevision.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/actas-reunion/${actaId}/circular`, {}));
      this.avisos.ok('Se envió a revisión: los participantes recibieron el aviso y la minuta les aparece en «Para su revisión».');
      await this.router.navigate(['/actas-reunion', actaId, 'revision']);
    } catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.enviandoRevision.set(false); }
  }

  private async cargar(inicial = false): Promise<void> {
    try {
      const b = await firstValueFrom(this.http.get<ModeloBorrador>(`/api/borradores/${this.id()}`));
      this.b.set(b);
      if (b.tipoDocumental === 'MIN') {
        this.http.get<InfoMinuta & { minuta: boolean }>(`/api/actas-reunion/de-borrador/${b.id}`).subscribe({
          next: (m) => this.minuta.set(m.minuta ? m : null),
          error: () => this.minuta.set(null),
        });
      } else this.minuta.set(null);
      if (b.estado !== 'Aprobado') { this.corrigiendo.set(false); this.devuelve.set(false); }
      const campos: Record<string, string> = {};
      for (const [k, v] of Object.entries(b.campos ?? {})) campos[k] = v ?? '';
      this.f.set({
        titulo: b.titulo, nivelAcceso: b.nivelAcceso, destinatario: b.destinatario ?? '', asunto: b.asunto ?? '', cuerpoHtml: b.cuerpoHtml ?? '',
        expedienteId: b.expedienteId ?? '',
        // Quien no puede firmar no queda como remitente por omisión (en los borradores de antes el autor era el firmante).
        remitentes: (b.remitentes?.length ? b.remitentes : b.estado === 'Aprobado' && b.firmanteId ? [b.firmanteId] : []).filter((r) => r !== b.autorId || this.puedoFirmar()), areaProductoraId: b.areaProductoraId ?? '', procesoProductorId: b.procesoProductorId ?? '',
        campos, destinos: b.destinos ?? [], correos: b.correos ?? [], unaSolaArea: !!b.unaSolaArea, firmaEnOrden: !!b.firmaEnOrden,
      });
      this.devuelve.set(false);
      this.sucio.set(false);
      // Quien revisa, firma o vuelve a un documento emitido empieza viendo el documento armado.
      if (inicial && !this.editable()) this.ir('revision');
      else if (this.paso() === 'revision' && b.estado !== 'Emitido') void this.armar();
      if (inicial && b.estado === 'Emitido' && b.requiereFirma && !b.firmadoDigitalmente) void this.retomarRubrica();
    } catch (e) {
      this.error.set(mensajeError(e, 'No se pudo abrir el borrador.'));
    }
  }

  protected campo<K extends keyof Form>(k: K, v: Form[K]): void {
    this.f.update((x) => ({ ...x, [k]: v }));
    this.sucio.set(true);
  }

  protected dato(c: CampoPlantilla, v: string): void {
    this.campo('campos', { ...this.f().campos, [c.clave]: v ?? '' });
    this.errores.update((e) => ({ ...e, ['campos.' + c.clave]: '' }));
  }

  protected pasoListo(p: Paso): boolean {
    const b = this.b();
    if (!b) return false;
    const f = this.f();
    switch (p) {
      case 'datos': return (!!f.titulo.trim() || !!f.asunto.trim()) && this.defs().every((c) => !c.obligatorio || !!(f.campos[c.clave] ?? '').trim());
      case 'cuerpo': return this.cuerpoListo();
      case 'envio': return f.destinos.length + f.correos.length > 0;
      case 'revision': return b.estado === 'Emitido' && (!b.requiereFirma || !!b.firmadoDigitalmente);
    }
  }

  protected ir(p: Paso): void {
    this.paso.set(p);
    if (p === 'revision' && this.b()?.estado !== 'Emitido') void this.armar();
  }

  /** Guarda y pide al servidor el documento armado (plantilla + datos + cuerpo) en PDF. */
  protected async armar(): Promise<void> {
    if (this.armando()) return;
    this.armando.set(true);
    try {
      if (!(await this.guardar())) return;
      this.urlArmado.set(`/api/borradores/${this.id()}/vista-previa?armado=${++this.armados}`);
    } finally {
      this.armando.set(false);
    }
  }

  protected atajoGuardar(ev: Event): void {
    ev.preventDefault();
    if (this.editable()) void this.guardar();
  }

  protected async guardarModelo(): Promise<void> {
    if (this.editable() && this.sucio() && !(await this.guardar())) return;
    await this.comoBase.guardarModelo({ borradorId: this.id() }, this.f().titulo || this.f().asunto || '');
  }

  /** Copia lo guardado: si hay cambios pendientes, se guardan antes. */
  protected async usarComoBase(): Promise<void> {
    if (this.editable() && this.sucio() && !(await this.guardar())) return;
    await this.comoBase.crear({ borradorId: this.id() });
  }

  async guardar(): Promise<boolean> {
    const b = this.b();
    if (!b || !this.editable() || !this.sucio()) return true;
    if (this.guardando()) return false;
    clearTimeout(this.espera);
    this.guardando.set(true);
    const f = this.f();
    try {
      const r = await firstValueFrom(this.http.put<{ revision: number }>(`/api/borradores/${b.id}`, {
        titulo: f.titulo.trim() || null, tipoDocumental: b.tipoDocumental, nivelAcceso: f.nivelAcceso, destinatario: f.destinatario || null,
        asunto: f.asunto || null, cuerpo: '', expedienteId: f.expedienteId || null, firmanteId: f.remitentes[0] || null, remitentes: f.remitentes, revision: b.revision,
        areaProductoraId: f.expedienteId ? null : f.areaProductoraId || null, procesoProductorId: f.expedienteId ? null : f.procesoProductorId || null,
        cuerpoHtml: f.cuerpoHtml, campos: f.campos, destinos: f.destinos, correos: f.correos, unaSolaArea: f.unaSolaArea, firmaEnOrden: f.firmaEnOrden && f.remitentes.length > 1,
      }));
      this.errores.set({});
      const igual = JSON.stringify(f) === JSON.stringify(this.f());
      const fresco = await firstValueFrom(this.http.get<ModeloBorrador>(`/api/borradores/${b.id}`));
      this.b.set({ ...fresco, revision: r.revision });
      this.sucio.set(!igual);
      return true;
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(c);
      this.avisos.error(Object.values(c)[0] ?? mensajeError(e));
      // Lleva al paso donde está el problema.
      const k = Object.keys(c)[0] ?? '';
      if (['nivelAcceso', 'expedienteId', 'areaProductoraId', 'procesoProductorId'].includes(k)) this.masAbierto.set(true);
      if (k.startsWith('campos.') || k === 'titulo' || k === 'asunto' || k === 'nivelAcceso' || k === 'expedienteId' || k === 'areaProductoraId' || k === 'procesoProductorId' || k === 'remitentes' || k === 'firmanteId') this.paso.set('datos');
      else if (k === 'cuerpoHtml') this.paso.set('cuerpo');
      else if (k === 'destinos' || k === 'correos') this.paso.set('envio');
      return false;
    } finally {
      this.guardando.set(false);
    }
  }

  // ───────────── destinos ─────────────

  protected nombreDestino(d: DestinoEnvio): string {
    const u = this.unidades().find((x) => x.id === d.unidadId)?.nombre ?? 'Unidad';
    const p = d.usuarioId ? this.personas().find((x) => x.id === d.usuarioId)?.nombre : null;
    return p ? `${p} · ${u}` : `${u} (toda la unidad)`;
  }

  protected agregarDestinos(ids: string[]): void {
    const actuales = this.f().destinos;
    const nuevos: DestinoEnvio[] = [];
    for (const id of ids) {
      const d: DestinoEnvio | null = id.startsWith('p:')
        ? (() => { const p = this.personas().find((x) => x.id === id.slice(2)); return p?.unidadId ? { unidadId: p.unidadId, usuarioId: p.id, tipo: 'Tramite', instruccion: null } : null; })()
        : { unidadId: id, usuarioId: null, tipo: 'Tramite', instruccion: null };
      if (d && ![...actuales, ...nuevos].some((x) => x.unidadId === d.unidadId && x.usuarioId === d.usuarioId)) nuevos.push(d);
    }
    if (nuevos.length) this.campo('destinos', [...actuales, ...nuevos]);
    queueMicrotask(() => this.rapido.set([]));
  }

  protected cambiarDestino(i: number, cambios: Partial<DestinoEnvio>): void {
    this.campo('destinos', this.f().destinos.map((d, j) => (j === i ? { ...d, ...cambios } : d)));
  }

  protected quitarDestino(i: number): void {
    this.campo('destinos', this.f().destinos.filter((_, j) => j !== i));
  }

  protected agregarEnte(id: string): void {
    const e = this.entes().find((x) => x.id === id);
    if (!e?.correo) return;
    this.anadirCorreo(e.contacto ? `${e.contacto} (${e.nombre})` : e.nombre, e.correo);
  }

  protected agregarCorreo(): void {
    const correo = this.nuevoCorreo().trim();
    if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(correo)) { this.errores.update((e) => ({ ...e, correos: 'Escriba un correo válido.' })); return; }
    this.anadirCorreo(this.nuevoNombre().trim() || correo, correo);
    this.nuevoNombre.set('');
    this.nuevoCorreo.set('');
  }

  private anadirCorreo(nombre: string, correo: string): void {
    if (this.f().correos.some((c) => c.correo.toLowerCase() === correo.toLowerCase())) return;
    this.errores.update((e) => ({ ...e, correos: '' }));
    this.campo('correos', [...this.f().correos, { nombre: nombre.slice(0, 200), correo }]);
  }

  protected quitarCorreo(i: number): void {
    this.campo('correos', this.f().correos.filter((_, j) => j !== i));
  }

  // ───────────── cuerpo en Word de escritorio ─────────────

  /**
   * Abre el cuerpo en el Word del equipo (la primera vez lo pasa a Word con lo ya escrito). Word lo descarga de SGDI por
   * un enlace firmado y cada «Guardar» lo devuelve.
   */
  protected async abrirWord(): Promise<void> {
    const b = this.b();
    if (!b || this.abriendoWord()) return;
    this.abriendoWord.set(true);
    try {
      // Si el guardado automático está en curso, se espera a que termine.
      while (this.guardando()) await new Promise((r) => setTimeout(r, 150));
      if (!(await this.guardar())) return;
      const r = await firstValueFrom(this.http.post<{ ruta: string; guardado: string | null; revision: number }>(`/api/borradores/${b.id}/cuerpo-word`, {}));
      this.b.update((x) => (x ? { ...x, cuerpoEnWord: true, cuerpoWordGuardadoEn: r.guardado, revision: r.revision } : x));
      location.assign('ms-word:ofe|u|' + location.origin + r.ruta);
      this.avisos.ok('Abriendo Word… Guarde con Ctrl+S y los cambios llegan aquí.');
    } catch (e) {
      this.avisos.error(mensajeError(e, 'No se pudo abrir en Word.'));
    } finally {
      this.abriendoWord.set(false);
    }
  }

  protected async dejarWord(): Promise<void> {
    if (!await preguntar('¿Volver a escribir el cuerpo en el navegador? Lo trabajado en Word se descarta y queda el texto que había antes de pasarlo a Word.', { aceptar: 'Descartar Word', peligro: true })) return;
    await this.ejecutar(() => firstValueFrom(this.http.delete(`/api/borradores/${this.id()}/cuerpo-word`)), 'El cuerpo vuelve al editor del navegador.');
  }

  protected async descargarCuerpoWord(): Promise<void> {
    try {
      await descargarProtegido(this.http, `/api/borradores/${this.id()}/cuerpo-word/archivo`, `Cuerpo - ${this.f().titulo || 'borrador'}.docx`);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async subirCuerpoWord(entrada: HTMLInputElement): Promise<void> {
    const archivo = entrada.files?.[0];
    entrada.value = '';
    if (!archivo) return;
    if (!await preguntar(`¿Reemplazar el cuerpo con «${archivo.name}»?`)) return;
    const datos = new FormData();
    datos.append('archivo', archivo);
    await this.ejecutar(() => firstValueFrom(this.http.put(`/api/borradores/${this.id()}/cuerpo-word/archivo`, datos)), 'Cuerpo cargado desde Word.');
  }

  private iniciarSondeoWord(): void {
    if (this.sondeoWord) return;
    this.sondeoWord = setInterval(() => void this.revisarWord(), 4000);
    void this.revisarWord();
  }

  private detenerSondeoWord(): void {
    if (this.sondeoWord) clearInterval(this.sondeoWord);
    this.sondeoWord = null;
    this.wordAbierto.set(false);
  }

  /** Trae los cambios que guardó Word sin tocar lo que se está editando en pantalla. */
  private async revisarWord(): Promise<void> {
    if (document.hidden) return;
    const b = this.b();
    if (!b?.cuerpoEnWord) return;
    try {
      const e = await firstValueFrom(this.http.get<{ enWord: boolean; guardado: string | null; revision: number; abierto: boolean }>(`/api/borradores/${b.id}/cuerpo-word/estado`));
      this.wordAbierto.set(e.abierto);
      if (e.enWord && mismoInstante(e.guardado, this.b()?.cuerpoWordGuardadoEn)) return;
      const fresco = await firstValueFrom(this.http.get<ModeloBorrador>(`/api/borradores/${b.id}`));
      const antes = this.b()?.cuerpoWordGuardadoEn;
      this.b.update((x) => (x ? { ...x, cuerpo: fresco.cuerpo, cuerpoEnWord: fresco.cuerpoEnWord, cuerpoWordGuardadoEn: fresco.cuerpoWordGuardadoEn,
        faltantes: fresco.faltantes, revision: this.sucio() ? x.revision : fresco.revision } : x));
      if (fresco.cuerpoWordGuardadoEn && !mismoInstante(fresco.cuerpoWordGuardadoEn, antes)) {
        this.avisos.ok('Llegaron los cambios guardados en Word.');
        if (this.paso() === 'revision') void this.armar();
      }
    } catch {
      // Se reintenta en la siguiente vuelta.
    }
  }

  // ───────────── circuito ─────────────

  private async ejecutar(fn: () => Promise<unknown>, ok: string): Promise<boolean> {
    this.ocupado.set(true);
    try {
      await fn();
      this.avisos.ok(ok);
      await this.cargar();
      return true;
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(c);
      this.avisos.error(Object.values(c)[0] ?? mensajeError(e));
      return false;
    } finally {
      this.ocupado.set(false);
    }
  }

  /** Lo firma otra persona: se le envía directamente, sin revisión aparte. */
  protected async enviarAFirma(): Promise<void> {
    if (!(await this.guardar())) return;
    await this.ejecutar(() => firstValueFrom(this.http.post(`/api/borradores/${this.id()}/enviar-firma`, {})), `Enviado a firma de ${this.nombres(this.f().remitentes)}.`);
  }

  /** Guarda lo corregido y vuelve a la lectura (sigue pendiente de su firma). */
  protected async terminarCorreccion(): Promise<void> {
    if (await this.guardar()) this.corrigiendo.set(false);
  }

  /** Quien firma lo devuelve a quien lo redactó, con la observación (lo que ya corrigió queda en el documento y en el historial). */
  protected async devolver(): Promise<void> {
    if (!(await this.guardar())) return;
    await this.ejecutar(() => firstValueFrom(this.http.post(`/api/borradores/${this.id()}/devolver-firma`, { observacion: this.observacion().trim() })),
      'Devuelto a quien lo redactó.');
  }

  protected async revisar(aprobar: boolean): Promise<void> {
    await this.ejecutar(() => firstValueFrom(this.http.post(`/api/borradores/${this.id()}/${aprobar ? 'aprobar' : 'devolver'}`, { observacion: this.observacion().trim() || null })),
      aprobar ? 'Documento aprobado.' : 'Devuelto a quien lo redactó.');
  }

  protected async descartar(): Promise<void> {
    if (!await preguntar('¿Descartar este borrador?')) return;
    if (await this.ejecutar(() => firstValueFrom(this.http.post(`/api/borradores/${this.id()}/descartar`, {})), 'Borrador descartado.')) void this.router.navigate(['/redactar']);
  }

  /** Emite (consecutivo y PDF) y, si la plantilla lo pide, sigue con la firma digital; sin firma digital sale de una vez a sus destinos. */
  protected detalleAutomatico(a: DestinatarioResuelto): string {
    const reservado = this.f().nivelAcceso === 'CON' || this.f().nivelAcceso === 'RES';
    if (a.tipo === 'interno') return `${a.unidad ?? 'Sin unidad'} · bandeja${a.correo ? ` y correo (${a.correo})` : ''}${reservado ? ', sin adjunto por su nivel de acceso' : ''}`;
    if (a.tipo === 'externo') return reservado ? `${a.unidad} · un documento confidencial o restringido no sale por correo`
      : a.correo ? `${a.unidad} · correo con el PDF a ${a.correo}` : `${a.unidad} · sin correo registrado: no se le envía`;
    return 'No está registrado en el sistema: solo aparece en el texto del documento';
  }

  /** Emite sin pedir contraseña: asigna el número oficial y genera el PDF; la firma digital (PIN de la tarjeta) va después. */
  protected async emitir(): Promise<void> {
    if (!(await this.guardar())) return;
    const b = this.b()!;
    const otros = this.remitentesEf().filter((r) => r !== this.yo());
    if (!await preguntar(b.requiereFirma
      ? `Se asignará el número oficial y se generará el PDF. Enseguida se abre su firma digital${otros.length ? '; después firma ' + this.nombres(otros) : ''}, y el sistema lo envía a sus destinatarios.`
      : 'Se asignará el número oficial, se generará el PDF y se enviará a sus destinatarios. No se podrá modificar después.',
      { titulo: `¿${this.esAutor() ? 'Emitir' : 'Aprobar'} y ${b.requiereFirma ? 'firmar' : 'enviar'} «${b.titulo || b.asunto || 'el documento'}»?`, aceptar: `${this.esAutor() ? 'Emitir' : 'Aprobar'} y ${b.requiereFirma ? 'firmar' : 'enviar'}` })) return;
    // Con solo RÚBRICA, la pestaña de firma se abre ya (aún vale el clic): si se abriera al terminar, el navegador la bloquearía.
    const conRubrica = b.requiereFirma && this.config.firmaRubrica() && !this.config.firmaDigital();
    const ventana = conRubrica ? abrirEspera() : null;
    this.ocupado.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ documentoId: string; codigo: string; numeroOficial: string | null; requiereFirmaDigital: boolean; envio: ResultadoEnvio[] | null; atendidas?: number }>(
        `/api/borradores/${this.id()}/emitir`, {}));
      const numero = r.numeroOficial ?? r.codigo;
      this.avisos.ok((r.requiereFirmaDigital ? `Emitido ${numero}. Ahora fírmelo digitalmente; si lo deja para después, el pendiente queda en sus avisos.` : `Emitido ${numero}${r.envio?.length ? ' y enviado a sus destinatarios' : ''}.`)
        + atendidasTexto(r.atendidas));
      this.paso.set('revision');
      await this.cargar();
      if (r.requiereFirmaDigital && this.config.firmaDigital()) void this.firmarAgente();
      else if (r.requiereFirmaDigital && ventana) void this.firmarRubrica(ventana);
      else ventana?.close();
    } catch (e) {
      ventana?.close();
      const c = erroresCampo(e);
      this.errores.set(c);
      this.avisos.error(Object.values(c)[0] ?? mensajeError(e));
    } finally {
      this.ocupado.set(false);
    }
  }

  /** «Ana, Luis y Marta»: nombres de personas con permiso de firma (sin la persona indicada en «sin»). */
  protected nombres(ids: readonly string[], sin?: string): string {
    const n = ids.filter((i) => i !== sin).map((i) => (i === this.yo() ? 'usted' : this.firmantes().find((p) => p.id === i)?.nombre ?? (i === this.b()?.autorId ? this.b()!.autor : null) ?? 'otra persona'));
    return n.length <= 1 ? (n[0] ?? '') : `${n.slice(0, -1).join(', ')} y ${n[n.length - 1]}`;
  }

  protected async despachar(): Promise<void> {
    await this.ejecutar(() => firstValueFrom(this.http.post(`/api/borradores/${this.id()}/despachar`, {})), 'Envío realizado.');
  }

  // ───────────── firma digital ─────────────

  protected async firmarAgente(): Promise<void> {
    const b = this.b();
    if (!b?.documentoId) return;
    let sesion: SesionFirmaCreada;
    try {
      sesion = await firstValueFrom(this.http.post<SesionFirmaCreada>(`/api/documentos/${b.documentoId}/versiones/${b.versionDocumento ?? 1}/firma-digital`, { calidad: 'Firma' }));
    } catch (e) {
      this.avisos.error(mensajeError(e));
      return;
    }
    this.agente()?.abrir<number>({
      sesion,
      consultar: async () => {
        const estado = await firstValueFrom(this.http.get<EstadoSesionFirma>(`/api/firma-digital/sesiones/${sesion.id}`));
        return { estado, resultado: estado.estado === 'Completada' ? estado.versionResultado ?? undefined : undefined };
      },
      cancelar: async () => { await firstValueFrom(this.http.post(`/api/firma-digital/sesiones/${sesion.id}/cancelar`, {})); },
      alTerminar: () => {
        this.avisos.ok('Firmado digitalmente. El documento salió a sus destinos.');
        void this.cargar();
      },
    }, 'La firma digital quedó incrustada en el PDF y validada. El sistema envió el documento a sus destinos.');
  }

  protected readonly rubrica = signal<FirmaRubrica | null>(null);
  protected readonly iniciandoRubrica = signal(false);
  private sondeoRubrica: ReturnType<typeof setInterval> | null = null;

  protected async firmarRubrica(preparada?: Window | null): Promise<void> {
    const b = this.b();
    if (!b?.documentoId) { preparada?.close(); return; }
    const ventana = preparada ?? window.open('', '_blank');
    this.iniciandoRubrica.set(true);
    try {
      const r = await firstValueFrom(this.http.post<FirmaRubrica>(`/api/documentos/${b.documentoId}/versiones/${b.versionDocumento ?? 1}/firma-rubrica`, { calidad: 'Firma' }));
      this.rubrica.set(r);
      if (ventana && r.urlFirma) { ventana.opener = null; ventana.location.href = r.urlFirma; } else ventana?.close();
      this.sondear();
    } catch (e) {
      ventana?.close();
      this.avisos.error(mensajeError(e));
    } finally {
      this.iniciandoRubrica.set(false);
    }
  }

  private sondear(): void {
    this.detenerSondeo();
    const inicio = Date.now();
    this.sondeoRubrica = setInterval(() => {
      if (Date.now() - inicio > 30 * 60_000) { this.detenerSondeo(); return; }
      void this.consultarRubrica(true);
    }, 6000);
  }

  private detenerSondeo(): void {
    if (this.sondeoRubrica) clearInterval(this.sondeoRubrica);
    this.sondeoRubrica = null;
  }

  protected async consultarRubrica(silencioso = false): Promise<void> {
    const actual = this.rubrica();
    if (!actual) return;
    try {
      const r = await firstValueFrom(this.http.get<FirmaRubrica>(`/api/firma-rubrica/${actual.id}`));
      this.rubrica.set({ ...r, urlFirma: actual.urlFirma });
      if (r.estado === 'Pendiente') { if (!silencioso) this.avisos.ok('RÚBRICA todavía no registra la firma.'); return; }
      this.detenerSondeo();
      if (r.estado === 'Completada') {
        this.avisos.ok('Firmado con RÚBRICA. El documento salió a sus destinos.');
        this.rubrica.set(null);
        await this.cargar();
      }
    } catch (e) {
      if (!silencioso) this.avisos.error(mensajeError(e));
    }
  }

  protected async cancelarRubrica(): Promise<void> {
    const actual = this.rubrica();
    if (!actual || !await preguntar('¿Cancelar el trámite de firma en RÚBRICA?')) return;
    try {
      await firstValueFrom(this.http.post<FirmaRubrica>(`/api/firma-rubrica/${actual.id}/cancelar`, {}));
      this.detenerSondeo();
      this.rubrica.set(null);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  private async retomarRubrica(): Promise<void> {
    const b = this.b();
    if (!b?.documentoId || !this.config.firmaRubrica()) return;
    try {
      const l = await firstValueFrom(this.http.get<FirmaRubrica[]>(`/api/documentos/${b.documentoId}/firma-rubrica`));
      const pendiente = l.find((x) => x.estado === 'Pendiente');
      if (pendiente) { this.rubrica.set(pendiente); await this.consultarRubrica(true); if (this.rubrica()?.estado === 'Pendiente') this.sondear(); }
    } catch { /* sin trámites */ }
  }
}

/** Pestaña abierta en el mismo clic, con un mensaje mientras se prepara la firma en RÚBRICA. */
function abrirEspera(): Window | null {
  const v = window.open('', '_blank');
  if (v) {
    v.document.title = 'Preparando la firma\u2026';
    v.document.body.style.cssText = 'font-family:system-ui,sans-serif;display:grid;place-items:center;height:100vh;margin:0;color:#1D2958';
    v.document.body.textContent = 'Preparando la firma digital en R\u00daBRICA\u2026';
  }
  return v;
}
