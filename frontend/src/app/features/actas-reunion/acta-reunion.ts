import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { Icono } from '@shared/icono';
import { preguntar } from '@shared/pregunta';
import { CLASE_ESTADO_ACTA, EstadoActa, NOMBRE_ESTADO_ACTA, duracion } from './actas-reunion';
import { Grabadora, MetaGrabacion } from './grabadora';

type Papel = 'Preside' | 'Secretaría' | 'Asistente' | 'Invitado';
type Asistencia = 'Presente' | 'Ausente' | 'Justificada';
interface Participante { usuarioId: string | null; nombre: string; cargo: string | null; entidad: string | null; papel: Papel; asistencia: Asistencia; }
interface Punto { titulo: string; desarrollo: string; segundo: number | null; }
interface Acuerdo { texto: string; responsable: string | null; plazo: string | null; segundo: number | null; }
interface Propuesta { resumen: string | null; puntos: Punto[]; acuerdos: Acuerdo[]; pendientes: string[]; faltantes: string[]; }
interface Turno { indice: number; segundo: number; marca: string; hablante: string; nombre: string | null; texto: string; }
interface Servicios { transcripcion: boolean; proveedor: string | null; maximoMb: number; ia: boolean; demostracion: boolean; limiteDemoMb: number | null; }
interface Acta {
  id: string; titulo: string; fecha: string; horaInicio: string | null; horaFin: string | null; lugar: string | null; modalidad: string; literal: boolean;
  estado: EstadoActa; error: string | null; duracionSegundos: number | null; borradorId: string; conFirma: string[];
  participantes: Participante[]; agenda: string[]; firmantes: { id: string; nombre: string; cargo: string | null }[]; firmaEnOrden: boolean; estadoBorrador: string;
  expediente: { id: string; codigo: string; titulo: string } | null; documento: { id: string; codigo: string } | null;
  grabacion: { nombre: string | null; tipo: string | null; tamano: number } | null; partes: number; consentimientoEn: string | null;
  hablantes: Record<string, string>; turnos: Turno[]; propuesta: Propuesta | null; porIa: boolean; servicios: Servicios;
  circuladaEn: string | null; observacionesHasta: string | null; observacionesPendientes: number; creadoPor: string;
}
interface PersonaBuscada { id: string; nombre: string; cargo: string | null; unidad: string | null; miUnidad: boolean; firma: boolean; }


function normalizar(t: string): string { return t.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase(); }

const PASOS = [
  { n: 1, t: 'Preparar', i: 'users' },
  { n: 2, t: 'Grabar', i: 'mic' },
  { n: 3, t: 'Revisar', i: 'sparkles' },
  { n: 4, t: 'Firmas y documento', i: 'signature' },
] as const;

/**
 * Minuta de reunión asistida, en cuatro pasos: preparar (participantes y agenda), grabar (o subir el audio, o pegar la
 * transcripción), revisar la propuesta de la IA junto a la transcripción con su audio, y elegir quiénes firman antes de
 * pasarla al documento, que sigue la revisión y las firmas de siempre y al emitirse se archiva con sus anexos.
 */
/** Respuesta al guardar los datos de la minuta. */
interface ResultadoGuardar { documentoActualizado: boolean | null; avisados: number; observacionesHasta: string | null; }

@Component({
  selector: 'app-acta-reunion',
  imports: [FormsModule, RouterLink, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .pasos-acta { display: flex; gap: .4rem; flex-wrap: wrap; margin: 0 0 1rem; padding: 0; list-style: none; }
    .pasos-acta button { display: inline-flex; align-items: center; gap: .45rem; padding: .5rem .85rem; border-radius: 999px; border: 1px solid var(--borde); background: var(--sup-1); color: var(--texto-suave); font: inherit; font-size: .88rem; cursor: pointer; }
    .pasos-acta button[aria-current='step'] { background: var(--marca); border-color: var(--marca); color: #fff; }
    .pasos-acta .num { font-weight: 700; }
    .ar-rejilla { display: grid; grid-template-columns: repeat(auto-fit, minmax(160px, 1fr)); gap: .7rem; }
    .ar-tabla-part { width: 100%; border-collapse: collapse; font-size: .9rem; }
    .ar-tabla-part th { text-align: left; font-size: .76rem; text-transform: uppercase; letter-spacing: .04em; color: var(--texto-tenue); padding: .3rem .4rem; }
    .ar-tabla-part td { padding: .3rem .4rem; border-top: 1px solid var(--borde-suave); vertical-align: middle; }
    .ar-tabla-part input, .ar-tabla-part select { width: 100%; min-width: 0; }
    .ar-circular { display: flex; gap: .7rem; align-items: end; flex-wrap: wrap; margin-top: .6rem; }
    .ar-oculto { position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%); white-space: nowrap; }
    .ar-agregar { display: grid; grid-template-columns: minmax(0, 3fr) minmax(0, 2fr); gap: 1rem; margin-top: 1rem; align-items: start; }
    @media (max-width: 900px) { .ar-agregar { grid-template-columns: minmax(0, 1fr); } }
    .ar-agregar h3 { font-size: .95rem; margin: 0; }
    .ar-agregar-cab { display: flex; justify-content: space-between; align-items: baseline; gap: .5rem; margin-bottom: .5rem; }
    .ar-usuarios, .ar-externo { border: 1px solid var(--borde-suave); border-radius: var(--r-md); padding: .8rem; background: var(--sup-1); }
    .ar-filtros { display: flex; gap: .7rem; align-items: center; flex-wrap: wrap; margin-bottom: .5rem; }
    .ar-lista-usuarios { list-style: none; margin: 0 0 .5rem; padding: 0; max-height: 300px; overflow: auto; border: 1px solid var(--borde-suave); border-radius: var(--r-md); background: var(--sup-0, #fff); }
    .ar-usuario { display: grid; grid-template-columns: auto minmax(0, 1fr) auto; gap: .6rem; align-items: center; padding: .45rem .7rem; cursor: pointer; border-bottom: 1px solid var(--borde-suave); }
    .ar-lista-usuarios li:last-child .ar-usuario { border-bottom: 0; }
    .ar-usuario:hover { background: var(--sup-2); }
    .ar-usuario span { display: grid; min-width: 0; }
    .ar-usuario small { color: var(--texto-suave); font-size: .8rem; }
    .ar-agenda { list-style: none; margin: 0 0 .7rem; padding: 0; display: grid; gap: .5rem; }
    .ar-punto, .ar-nuevo-punto { display: grid; grid-template-columns: 2.25rem minmax(0, 1fr) auto; gap: .7rem; align-items: center; padding: .55rem .7rem; border: 1px solid var(--borde-suave); border-radius: var(--r-md); background: var(--sup-1); }
    .ar-punto:focus-within, .ar-nuevo-punto:focus-within { border-color: var(--marca); box-shadow: 0 0 0 3px color-mix(in srgb, var(--marca) 15%, transparent); }
    .ar-punto input, .ar-nuevo-punto input { width: 100%; font: inherit; font-size: 1rem; padding: .6rem .75rem; min-height: 2.75rem; border: 1px solid var(--borde); border-radius: var(--r-md); background: var(--sup-0, #fff); color: inherit; }
    .ar-punto-num { display: inline-grid; place-items: center; width: 2.25rem; height: 2.25rem; border-radius: 999px; background: var(--marca); color: #fff; font-weight: 700; }
    .ar-punto-num.nuevo { background: transparent; color: var(--marca); border: 2px dashed var(--marca); }
    .ar-nuevo-punto { border-style: dashed; grid-template-columns: 2.25rem minmax(0, 1fr) auto; }
    .ar-punto-acciones { display: inline-flex; gap: .25rem; }
    .ar-icono-btn { display: inline-grid; place-items: center; width: 2.5rem; height: 2.5rem; border: 1px solid transparent; border-radius: var(--r-md); background: transparent; color: var(--texto-suave); cursor: pointer; }
    .ar-icono-btn:hover:not(:disabled), .ar-icono-btn:focus-visible { background: var(--sup-2); color: var(--texto); }
    .ar-icono-btn.peligro:hover:not(:disabled) { color: var(--error, #b42318); }
    .ar-icono-btn:disabled { opacity: .35; cursor: default; }
    @media (max-width: 600px) {
      .ar-punto { grid-template-columns: 2.25rem minmax(0, 1fr); }
      .ar-punto-acciones { grid-column: 1 / -1; justify-content: flex-end; }
      .ar-nuevo-punto { grid-template-columns: minmax(0, 1fr) auto; }
      .ar-nuevo-punto .ar-punto-num { display: none; }
    }
    .ar-agenda-fila { display: grid; grid-template-columns: auto minmax(0, 1fr) auto; gap: .5rem; align-items: center; margin-bottom: .4rem; }
    .ar-grabar { display: grid; justify-items: center; gap: .9rem; padding: 1.4rem 1rem; text-align: center; }
    .ar-boton-grabar { width: 96px; height: 96px; border-radius: 50%; border: 0; background: #c62828; color: #fff; display: grid; place-items: center; cursor: pointer; box-shadow: 0 6px 18px rgba(198, 40, 40, .35); }
    .ar-boton-grabar:disabled { background: var(--texto-tenue); box-shadow: none; cursor: not-allowed; }
    .ar-boton-grabar.activo { animation: latido 1.6s ease-in-out infinite; }
    @keyframes latido { 50% { box-shadow: 0 0 0 14px rgba(198, 40, 40, .12); } }
    @media (prefers-reduced-motion: reduce) { .ar-boton-grabar.activo { animation: none; } }
    .ar-reloj { font-size: 2.2rem; font-variant-numeric: tabular-nums; font-weight: 600; letter-spacing: .02em; }
    .ar-medidor { width: min(320px, 90%); height: 10px; border-radius: 999px; background: var(--sup-2); overflow: hidden; }
    .ar-medidor span { display: block; height: 100%; background: linear-gradient(90deg, #2e7d32, #f9a825 70%, #c62828); transition: width .08s linear; }
    .ar-alternativas { display: grid; grid-template-columns: repeat(auto-fit, minmax(260px, 1fr)); gap: 1rem; }
    .ar-revision { display: grid; grid-template-columns: minmax(0, 5fr) minmax(0, 7fr); gap: 1.2rem; align-items: start; }
    @media (max-width: 1100px) { .ar-revision { grid-template-columns: minmax(0, 1fr); } }
    .ar-transcripcion { max-height: 70vh; overflow: auto; padding-right: .3rem; }
    .ar-turno { display: grid; grid-template-columns: auto minmax(0, 1fr); gap: .55rem; padding: .45rem 0; border-bottom: 1px solid var(--borde-suave); font-size: .9rem; }
    .ar-marca { font-family: var(--mono, monospace); font-size: .78rem; border: 1px solid var(--borde); border-radius: 6px; background: var(--sup-1); padding: .1rem .35rem; cursor: pointer; height: fit-content; }
    .ar-marca:disabled { cursor: default; }
    .ar-quien { font-weight: 600; font-size: .82rem; color: var(--marca); }
    .ar-voces { display: grid; gap: .45rem; margin-bottom: .8rem; }
    .ar-voz { display: grid; grid-template-columns: auto minmax(0, 1fr); gap: .5rem; align-items: center; }
    .ar-bloque { border: 1px solid var(--borde-suave); border-radius: var(--r-md); padding: .7rem .8rem; margin-bottom: .6rem; background: var(--sup-1); }
    .ar-bloque-cab { display: flex; justify-content: space-between; gap: .5rem; align-items: center; margin-bottom: .4rem; }
    .ar-acuerdo-datos { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: .5rem; margin-top: .4rem; }
    @media (max-width: 560px) { .ar-acuerdo-datos { grid-template-columns: minmax(0, 1fr); } }
    textarea { width: 100%; resize: vertical; font: inherit; }
    .ar-firmante { display: grid; grid-template-columns: auto minmax(0, 1fr) auto; gap: .6rem; align-items: center; padding: .45rem 0; border-bottom: 1px solid var(--borde-suave); }
    .ar-orden { display: inline-flex; gap: .2rem; align-items: center; }
    .ar-firmante label small { margin-left: .4rem; }
    .ar-procesando { display: grid; justify-items: center; gap: .6rem; padding: 2rem 1rem; text-align: center; }
    .ar-girar { animation: girar 1.2s linear infinite; display: inline-flex; }
    @keyframes girar { to { transform: rotate(360deg); } }
    @media (prefers-reduced-motion: reduce) { .ar-girar { animation: none; } }
    .ar-pie-paso { display: flex; justify-content: space-between; gap: .6rem; flex-wrap: wrap; margin-top: 1rem; }
  `,
  template: `
    @if (acta(); as a) {
      <div class="pagina-cab">
        <div><div class="ceja"><a routerLink="/actas-reunion">Minutas de reunión</a></div><h1>{{ a.titulo }}</h1>
          <p><span [class]="'pastilla ' + clase(a.estado)">{{ nombre(a.estado) }}</span>
            @if (a.expediente) { <span class="tenue pequeno"> · se archiva en <span class="mono">{{ a.expediente.codigo }}</span> «{{ a.expediente.titulo }}»</span> }</p></div>
        @if (a.documento) { <a class="btn" [routerLink]="['/documentos', a.documento.id]"><app-icono nombre="file-text" [tam]="16" />Ver minuta {{ a.documento.codigo }}</a> }
        @else if (a.estado === 'EnDocumento') { <a class="btn" [routerLink]="['/redactar', a.borradorId]"><app-icono nombre="pen-line" [tam]="16" />Abrir el documento</a> }
      </div>

      @if (a.estado === 'Archivada') {
        <div class="aviso-banda ok"><app-icono nombre="circle-check" />
          <div>La minuta quedó emitida y archivada en su expediente, con la grabación y la transcripción como anexos confidenciales. Los participantes del personal recibieron aviso y acceso.</div></div>
      } @else if (a.estado === 'EnDocumento') {
        <div class="aviso-banda info"><app-icono nombre="info" />
          <div>La propuesta ya está en el documento de la minuta.
            @if (a.circuladaEn) { Está en revisión de los participantes@if (a.observacionesHasta) { hasta el {{ fechaCorta(a.observacionesHasta) }}}: sus observaciones las aprueba o descarta la jefatura.
              <a [routerLink]="['/actas-reunion', a.id, 'revision']">Abrir la revisión</a> }
            @else if (!bloqueada()) { El siguiente paso es <b>enviarla a revisión de los participantes</b>: tienen 3 días hábiles para proponer ajustes y la jefatura los aprueba o los descarta antes de firmar. }
            @if (!bloqueada() && !a.circuladaEn) {
              <div class="fila-btn" style="margin-top:.5rem">
                <button class="btn chico" type="button" (click)="circular()" [disabled]="circulando() || !internos().length"><app-icono nombre="send" [tam]="14" />{{ circulando() ? 'Enviando…' : 'Enviar a revisión' }}</button>
                @if (!internos().length) { <span class="tenue pequeno">Agregue en el paso 1 a las personas del personal que participaron.</span> }
              </div>
            }
            Los participantes se pueden agregar o quitar en el paso 1: la lista del documento se actualiza sola.</div></div>
      }

      <ol class="pasos-acta" aria-label="Pasos de la minuta">
        @for (p of pasos; track p.n) {
          <li><button type="button" [attr.aria-current]="paso() === p.n ? 'step' : null" (click)="irA(p.n)">
            <app-icono [nombre]="p.i" [tam]="15" /><span class="num">{{ p.n }}.</span> {{ p.t }}</button></li>
        }
      </ol>

      <!-- ── 1. Preparar ── -->
      @if (paso() === 1) {
        <section class="tarjeta">
          <div class="tarjeta-cab"><h2>Datos de la reunión</h2></div>
          <label class="campo"><span>Nombre de la reunión</span><input name="titulo" maxlength="300" [disabled]="bloqueada()" [ngModel]="titulo()" (ngModelChange)="titulo.set($event); sucio.set(true)" /></label>
          <div class="ar-rejilla">
            <label class="campo"><span>Fecha</span><input name="fecha" type="date" [disabled]="bloqueada()" [ngModel]="fecha()" (ngModelChange)="fecha.set($event); sucio.set(true)" /></label>
            <label class="campo"><span>Inicio</span><input name="horaInicio" type="time" [disabled]="bloqueada()" [ngModel]="horaInicio()" (ngModelChange)="horaInicio.set($event); sucio.set(true)" /></label>
            <label class="campo"><span>Fin</span><input name="horaFin" type="time" [disabled]="bloqueada()" [ngModel]="horaFin()" (ngModelChange)="horaFin.set($event); sucio.set(true)" /></label>
            <label class="campo"><span>Modalidad</span>
              <select name="modalidad" [disabled]="bloqueada()" [ngModel]="modalidad()" (ngModelChange)="modalidad.set($event); sucio.set(true)">
                <option value="Presencial">Presencial</option><option value="Virtual">Virtual</option><option value="Mixta">Mixta</option></select></label>
          </div>
          <label class="campo"><span>Lugar o enlace</span><input name="lugar" maxlength="300" [disabled]="bloqueada()" [ngModel]="lugar()" (ngModelChange)="lugar.set($event); sucio.set(true)" /></label>
          <label class="casilla"><input type="checkbox" name="literal" [disabled]="bloqueada()" [ngModel]="literal()" (ngModelChange)="literal.set($event); sucio.set(true)" />
            <span>Desarrollo detallado, cercano a lo literal (si no, la IA resume cada punto)</span></label>
        </section>

        <section class="tarjeta">
          <div class="tarjeta-cab"><h2>Participantes</h2><span class="tenue pequeno">{{ participantes().length }} en la lista</span></div>
          @if (participantes().length) {
            <div style="overflow-x:auto">
              <table class="ar-tabla-part">
                <thead><tr><th>Nombre</th><th>Cargo</th><th>Entidad</th><th>Asistencia</th><th><span class="ar-oculto">Quitar</span></th></tr></thead>
                <tbody>
                  @for (p of participantes(); track $index; let i = $index) {
                    <tr>
                      <td>@if (p.usuarioId) { <b>{{ p.nombre }}</b> } @else {
                        <input [attr.name]="'pn' + i" maxlength="200" [attr.aria-label]="'Nombre del participante ' + (i + 1)" [disabled]="bloqueada()" [ngModel]="p.nombre" (ngModelChange)="cambiar(i, { nombre: $event })" /> }</td>
                      <td><input [attr.name]="'pc' + i" maxlength="200" [attr.aria-label]="'Cargo de ' + (p.nombre || 'el participante')" [disabled]="bloqueada()" [ngModel]="p.cargo ?? ''" (ngModelChange)="cambiar(i, { cargo: $event })" /></td>
                      <td>@if (p.usuarioId) { <span class="tenue pequeno">Personal</span> } @else {
                        <input [attr.name]="'pe' + i" maxlength="200" placeholder="Externa" [attr.aria-label]="'Entidad de ' + (p.nombre || 'el participante')" [disabled]="bloqueada()" [ngModel]="p.entidad ?? ''" (ngModelChange)="cambiar(i, { entidad: $event })" /> }</td>
                      <td><select [attr.name]="'pa' + i" [attr.aria-label]="'Asistencia de ' + (p.nombre || 'el participante')" [disabled]="bloqueada()" [ngModel]="p.asistencia" (ngModelChange)="cambiar(i, { asistencia: $event })">
                        @for (x of asistencias; track x) { <option [value]="x">{{ x }}</option> }</select></td>
                      <td><button class="btn fantasma chico" type="button" [disabled]="bloqueada()" (click)="quitar(i)" [attr.aria-label]="'Quitar a ' + (p.nombre || 'el participante')"><app-icono nombre="x" [tam]="14" /></button></td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          }
          @if (!bloqueada()) {
            <div class="ar-agregar">
              <div class="ar-usuarios">
                <div class="ar-agregar-cab"><h3>Usuarios del sistema</h3>
                  <span class="tenue pequeno">{{ marcados() }} de {{ usuarios().length }} en la reunión</span></div>
                <div class="ar-filtros">
                  <label class="campo" style="margin:0;flex:1">
                    <input name="filtroUsuarios" type="search" aria-label="Filtrar usuarios" autocomplete="off" placeholder="Filtrar por nombre, cargo o unidad…" [ngModel]="buscar()" (ngModelChange)="buscar.set($event)" /></label>
                  <label class="casilla" style="margin:0"><input type="checkbox" name="soloUnidad" [ngModel]="soloUnidad()" (ngModelChange)="soloUnidad.set($event)" /><span>Solo mi unidad</span></label>
                </div>
                <ul class="ar-lista-usuarios" aria-label="Usuarios del sistema">
                  @for (u of usuariosVisibles(); track u.id) {
                    <li><label class="ar-usuario">
                      <input type="checkbox" [checked]="esAsistente(u.id)" (change)="alternarUsuario(u)" />
                      <span><b>{{ u.nombre }}</b><small>{{ u.cargo ?? 'Sin cargo' }}@if (u.unidad) { · {{ u.unidad }} }</small></span>
                      @if (u.firma) { <span class="pastilla" title="Puede firmar la minuta">Firma</span> }
                    </label></li>
                  } @empty {
                    <li class="tenue pequeno" style="padding:.6rem">{{ cargandoUsuarios() ? 'Cargando usuarios…' : 'Ningún usuario coincide.' }}</li>
                  }
                </ul>
                @if (pendientesUnidad() > 0) {
                  <button class="btn fantasma chico" type="button" (click)="agregarMiUnidad()"><app-icono nombre="users" [tam]="14" />Agregar a toda mi unidad ({{ pendientesUnidad() }})</button>
                }
              </div>
              <form class="ar-externo" (submit)="$event.preventDefault(); agregarExterno()">
                <div class="ar-agregar-cab"><h3>Persona externa</h3></div>
                <p class="tenue pequeno" style="margin:0 0 .5rem">Para quien no tiene cuenta en el sistema: invitados, proveedores, otras instituciones.</p>
                <label class="campo"><span>Nombre completo</span><input name="extNombre" maxlength="200" required [ngModel]="extNombre()" (ngModelChange)="extNombre.set($event)" /></label>
                <label class="campo"><span>Cargo</span><input name="extCargo" maxlength="200" [ngModel]="extCargo()" (ngModelChange)="extCargo.set($event)" /></label>
                <label class="campo"><span>Institución o empresa</span><input name="extEntidad" maxlength="200" [ngModel]="extEntidad()" (ngModelChange)="extEntidad.set($event)" /></label>
                <button class="btn sec" type="submit" [disabled]="extNombre().trim().length < 3"><app-icono nombre="user-plus" [tam]="16" />Agregar persona externa</button>
              </form>
            </div>
          }
        </section>

        <section class="tarjeta">
          <div class="tarjeta-cab"><h2>Agenda</h2><span class="tenue pequeno">{{ agenda().length }} {{ agenda().length === 1 ? 'punto' : 'puntos' }} · la IA ordena la minuta según ellos</span></div>
          @if (agenda().length) {
            <ol class="ar-agenda" aria-label="Puntos de agenda">
              @for (x of agenda(); track $index; let i = $index; let ultimo = $last) {
                <li class="ar-punto">
                  <span class="ar-punto-num" aria-hidden="true">{{ i + 1 }}</span>
                  <input [attr.name]="'ag' + i" maxlength="300" [attr.aria-label]="'Punto de agenda ' + (i + 1)" [disabled]="bloqueada()" [ngModel]="x" (ngModelChange)="cambiarAgenda(i, $event)" placeholder="Escriba el punto…" />
                  @if (!bloqueada()) {
                    <span class="ar-punto-acciones">
                      <button class="ar-icono-btn" type="button" [disabled]="i === 0" (click)="moverAgenda(i, -1)" [attr.aria-label]="'Subir el punto ' + (i + 1)" title="Subir"><app-icono nombre="chevron-up" [tam]="18" /></button>
                      <button class="ar-icono-btn" type="button" [disabled]="ultimo" (click)="moverAgenda(i, 1)" [attr.aria-label]="'Bajar el punto ' + (i + 1)" title="Bajar"><app-icono nombre="chevron-down" [tam]="18" /></button>
                      <button class="ar-icono-btn peligro" type="button" (click)="quitarAgenda(i)" [attr.aria-label]="'Quitar el punto ' + (i + 1)" title="Quitar"><app-icono nombre="trash-2" [tam]="18" /></button>
                    </span>
                  }
                </li>
              }
            </ol>
          } @else {
            <p class="tenue" style="margin:.2rem 0 .8rem">Todavía no hay puntos. Escriba el primero abajo y pulse <b>Enter</b>.</p>
          }
          @if (!bloqueada()) {
            <form class="ar-nuevo-punto" (submit)="$event.preventDefault(); agregarAgenda()">
              <span class="ar-punto-num nuevo" aria-hidden="true"><app-icono nombre="plus" [tam]="18" /></span>
              <input name="nuevoPunto" maxlength="2000" autocomplete="off" aria-label="Nuevo punto de agenda" placeholder="Nuevo punto de agenda (Enter para agregar)"
                [ngModel]="nuevoPunto()" (ngModelChange)="nuevoPunto.set($event)" (paste)="pegarAgenda($event)" />
              <button class="btn" type="submit" [disabled]="!nuevoPunto().trim()">Agregar</button>
            </form>
            <p class="tenue pequeno" style="margin:.4rem 0 0">Consejo: puede pegar una lista (un punto por línea) y se agregan todos.</p>
          }
        </section>
        <div class="ar-pie-paso">
          @if (a.estado === 'EnDocumento' && !bloqueada()) {
            <button class="btn" type="button" (click)="guardarParticipantes()" [disabled]="guardando() || !sucio()"><app-icono nombre="save" [tam]="16" />
              {{ guardando() ? 'Guardando…' : 'Guardar y actualizar el documento' }}</button>
          } @else { <span></span> }
          <button class="btn" [class.sec]="a.estado === 'EnDocumento'" type="button" (click)="irA(2)" [disabled]="guardando()">Siguiente: grabar<app-icono nombre="arrow-right" [tam]="16" /></button></div>
      }

      <!-- ── 2. Grabar ── -->
      @if (paso() === 2) {
        @if (a.servicios.demostracion) {
          <div class="aviso-banda aviso"><app-icono nombre="triangle-alert" /><div><b>Este sitio de demostración no transcribe audio real.</b> La grabación se guarda, pero la transcripción y la minuta que verá son <b>de ejemplo</b> y no corresponden a lo que se diga. En el sistema de su organización, con la transcripción configurada, la minuta sale de la grabación.</div></div>
        } @else if (a.servicios.limiteDemoMb) {
          <div class="aviso-banda info"><app-icono nombre="info" /><div>Sitio de demostración: la grabación se transcribe de verdad, hasta unos 15 minutos ({{ a.servicios.limiteDemoMb }} MB).</div></div>
        } @else if (!a.servicios.transcripcion) {
          <div class="aviso-banda aviso"><app-icono nombre="triangle-alert" /><div>La transcripción automática no está configurada (Administración › Integraciones › Transcripción de audio). Puede grabar y guardar el audio, o pegar la transcripción o las notas.</div></div>
        }
        @if (procesando()) {
          <section class="tarjeta ar-procesando" aria-live="polite">
            <span class="ar-girar"><app-icono nombre="refresh-cw" [tam]="30" /></span>
            <b>{{ a.estado === 'Transcribiendo' ? 'Transcribiendo la grabación…' : 'La IA está redactando la propuesta de la minuta…' }}</b>
            <p class="tenue">Puede salir de esta pantalla: le llegará un aviso cuando esté lista.</p>
          </section>
        } @else if (pendienteLocal(); as pl) {
          <section class="tarjeta">
            <div class="aviso-banda aviso"><app-icono nombre="cloud-upload" />
              <div>Hay una grabación de {{ dur(pl.segundos) }} guardada en este equipo que no terminó de subir.</div></div>
            <div class="ar-pie-paso"><button class="btn fantasma" type="button" (click)="descartarLocal()">Descartarla</button>
              <button class="btn" type="button" (click)="recuperar(pl)" [disabled]="grab.estado() === 'terminando'">{{ grab.estado() === 'terminando' ? 'Subiendo…' : 'Subir y transcribir' }}</button></div>
          </section>
        } @else {
          <section class="tarjeta">
            <div class="tarjeta-cab"><h2>Grabar desde el sistema</h2>@if (a.grabacion && grab.estado() === 'inactiva') { <span class="pastilla ok">Grabación guardada · {{ mb(a.grabacion.tamano) }}</span> }</div>
            @if (!disponible) {
              <p class="tenue">Este navegador no permite grabar. Use Chrome, Edge, Firefox o Safari actualizados, o suba el archivo de audio.</p>
            } @else {
              <div class="ar-grabar">
                @if (grab.estado() === 'inactiva') {
                  <label class="casilla" style="max-width:520px;text-align:left"><input type="checkbox" name="consentimiento" [ngModel]="consentimiento()" (ngModelChange)="consentimiento.set($event)" />
                    <span>Avisé a los participantes que la reunión se graba y para qué se usará la grabación.</span></label>
                  <button class="ar-boton-grabar" type="button" (click)="grabar()" [disabled]="!consentimiento() || bloqueada()" aria-label="Iniciar grabación"><app-icono nombre="mic" [tam]="40" /></button>
                  <span class="tenue pequeno">{{ a.grabacion ? 'Una grabación nueva reemplaza la anterior.' : 'La grabación se guarda en partes de 30 segundos: si se cae la red, no se pierde.' }}</span>
                } @else {
                  <div class="ar-reloj" aria-live="off">{{ reloj() }}</div>
                  <div class="ar-medidor" role="meter" aria-label="Nivel del micrófono" aria-valuemin="0" aria-valuemax="100" [attr.aria-valuenow]="nivelPct()"><span [style.width.%]="nivelPct()"></span></div>
                  <span class="tenue pequeno" aria-live="polite">
                    @if (grab.estado() === 'pausada') { En pausa · } @else if (grab.estado() === 'terminando') { Terminando de subir · }
                    {{ grab.subidas() }} de {{ grab.partes() }} partes subidas@if (grab.sinRed()) { · <b>sin conexión: se reintenta sola</b> }</span>
                  <div style="display:flex;gap:.6rem;flex-wrap:wrap;justify-content:center">
                    @if (grab.estado() === 'grabando') { <button class="btn sec" type="button" (click)="grab.pausar()"><app-icono nombre="pause" [tam]="16" />Pausar</button> }
                    @if (grab.estado() === 'pausada') { <button class="btn sec" type="button" (click)="grab.reanudar()"><app-icono nombre="play" [tam]="16" />Reanudar</button> }
                    <button class="btn" type="button" (click)="detener()" [disabled]="grab.estado() === 'terminando'"><app-icono nombre="square" [tam]="16" />{{ grab.estado() === 'terminando' ? 'Subiendo…' : 'Terminar y transcribir' }}</button>
                    @if (grab.estado() !== 'terminando') { <button class="btn fantasma" type="button" (click)="cancelarGrabacion()">Cancelar</button> }
                  </div>
                }
              </div>
            }
          </section>

          @if (grab.estado() === 'inactiva') {
            <div class="ar-alternativas">
              <section class="tarjeta">
                <div class="tarjeta-cab"><h2>Subir el audio</h2></div>
                <p class="tenue pequeno">Grabación del celular o de Teams: mp3, m4a, wav, webm, ogg, flac, aac o mp4, hasta {{ a.servicios.maximoMb }} MB.</p>
                <input #archivo type="file" accept=".mp3,.m4a,.wav,.webm,.ogg,.opus,.flac,.aac,.mp4,.amr,.wma,audio/*" (change)="subir(archivo)" [disabled]="subiendo() || bloqueada()" aria-label="Archivo de audio de la reunión" />
                @if (subiendo()) { <p class="tenue pequeno" aria-live="polite">Subiendo… {{ progreso() }} %</p> }
              </section>
              <section class="tarjeta">
                <div class="tarjeta-cab"><h2>Pegar transcripción o notas</h2></div>
                <p class="tenue pequeno">La transcripción de Teams o Zoom («[00:01:05] Nombre: texto») o sus notas: la IA arma la minuta igual.</p>
                <textarea name="texto" rows="5" maxlength="200000" aria-label="Transcripción o notas de la reunión" [disabled]="bloqueada()" [ngModel]="texto()" (ngModelChange)="texto.set($event)"></textarea>
                <button class="btn sec" type="button" style="margin-top:.5rem" (click)="enviarTexto()" [disabled]="texto().trim().length < 20 || bloqueada()"><app-icono nombre="sparkles" [tam]="16" />Proponer la minuta</button>
              </section>
            </div>
          }
          @if (a.estado === 'Error') {
            <div class="aviso-banda error"><app-icono nombre="circle-alert" /><div><b>No se pudo procesar:</b> {{ a.error }}</div>
              <button class="btn sec chico" type="button" (click)="reprocesar()">Reintentar</button></div>
          }
        }
        <div class="ar-pie-paso"><button class="btn fantasma" type="button" (click)="irA(1)"><app-icono nombre="arrow-left" [tam]="16" />Preparar</button>
          @if (a.turnos.length || a.propuesta) { <button class="btn" type="button" (click)="irA(3)">Revisar la propuesta<app-icono nombre="arrow-right" [tam]="16" /></button> }</div>
      }

      <!-- ── 3. Revisar ── -->
      @if (paso() === 3) {
        @if (a.servicios.demostracion && a.turnos.length) {
          <div class="aviso-banda aviso"><app-icono nombre="triangle-alert" /><div><b>Transcripción y propuesta de ejemplo.</b> Este sitio de demostración no tiene servicio de transcripción: su grabación quedó guardada (puede escucharla), pero el texto y los acuerdos de abajo son ficticios.</div></div>
        }
        @if (procesando()) {
          <section class="tarjeta ar-procesando" aria-live="polite"><span class="ar-girar"><app-icono nombre="refresh-cw" [tam]="30" /></span>
            <b>{{ a.estado === 'Transcribiendo' ? 'Transcribiendo la grabación…' : 'La IA está redactando la propuesta de la minuta…' }}</b></section>
        } @else if (!propuesta()) {
          <section class="tarjeta"><p class="tenue">Todavía no hay propuesta: grabe la reunión, suba el audio o pegue la transcripción.</p>
            <button class="btn" type="button" (click)="irA(2)">Ir a grabar</button></section>
        } @else {
          <div class="ar-revision">
            <section class="tarjeta">
              <div class="tarjeta-cab"><h2>Transcripción</h2><span class="tenue pequeno">{{ a.turnos.length }} intervenciones@if (a.duracionSegundos) { · {{ dur(a.duracionSegundos) }} }</span></div>
              @if (audioUrl()) { <audio #reproductor controls preload="metadata" [src]="audioUrl()" style="width:100%;margin-bottom:.7rem" aria-label="Grabación de la reunión"></audio> }
              @else if (a.grabacion) { <button class="btn fantasma chico" type="button" (click)="cargarAudio()" style="margin-bottom:.7rem"><app-icono nombre="volume-2" [tam]="14" />Escuchar la grabación</button> }
              @if (voces().length) {
                <div class="ar-voces">
                  <span class="tenue pequeno">¿Quién es cada voz? (corríjalo si la IA se equivocó)</span>
                  @for (v of voces(); track v) {
                    <label class="ar-voz"><span class="pastilla">Voz {{ v }}</span>
                      <select [attr.name]="'voz' + v" [ngModel]="hablantes()[v] ?? ''" (ngModelChange)="asignarVoz(v, $event)" [attr.aria-label]="'Persona de la voz ' + v">
                        <option value="">Sin identificar</option>
                        @if (hablantes()[v] && !esParticipante(hablantes()[v])) { <option [value]="hablantes()[v]">{{ hablantes()[v] }}</option> }
                        @for (p of participantes(); track p.nombre) { <option [value]="p.nombre">{{ p.nombre }}</option> }
                      </select></label>
                  }
                </div>
              }
              <div class="ar-transcripcion">
                @for (t of a.turnos; track t.indice) {
                  <div class="ar-turno"><button class="ar-marca" type="button" (click)="saltar(t.segundo)" [disabled]="!a.grabacion" [attr.aria-label]="'Escuchar desde ' + t.marca">{{ t.marca }}</button>
                    <div><div class="ar-quien">{{ hablantes()[t.hablante] ?? (t.hablante === '?' ? 'Sin voz' : 'Voz ' + t.hablante) }}</div>{{ t.texto }}</div></div>
                }
              </div>
            </section>

            <section class="tarjeta">
              <div class="tarjeta-cab"><h2>Propuesta de la minuta</h2>
                <span class="pastilla" [class.info]="a.porIa">{{ a.porIa ? 'Propuesta por IA: revísela' : 'Para redactar a mano' }}</span></div>
              @if (propuesta()!.faltantes.length) {
                <div class="aviso-banda aviso"><app-icono nombre="triangle-alert" />
                  <div><b>Datos por completar</b> (no se dijeron en la reunión):<ul style="margin:.3rem 0 0">@for (f of propuesta()!.faltantes; track $index) { <li>{{ f }}</li> }</ul></div></div>
              }
              <label class="campo"><span>Resumen</span>
                <textarea name="resumen" rows="3" maxlength="4000" [ngModel]="propuesta()!.resumen ?? ''" (ngModelChange)="editar({ resumen: $event })"></textarea></label>

              <h3 class="pequeno" style="margin:1rem 0 .4rem">Acuerdos ({{ propuesta()!.acuerdos.length }})</h3>
              @for (x of propuesta()!.acuerdos; track $index; let i = $index) {
                <div class="ar-bloque">
                  <div class="ar-bloque-cab"><b class="pequeno">Acuerdo {{ i + 1 }}</b>
                    <span>@if (x.segundo !== null && a.grabacion) { <button class="ar-marca" type="button" (click)="saltar(x.segundo)" [attr.aria-label]="'Escuchar el acuerdo ' + (i + 1)">{{ marcaDe(x.segundo) }}</button> }
                      <button class="btn fantasma chico" type="button" (click)="quitarAcuerdo(i)" [attr.aria-label]="'Quitar el acuerdo ' + (i + 1)"><app-icono nombre="trash-2" [tam]="14" /></button></span></div>
                  <textarea [attr.name]="'act' + i" rows="2" maxlength="4000" [attr.aria-label]="'Texto del acuerdo ' + (i + 1)" [ngModel]="x.texto" (ngModelChange)="editarAcuerdo(i, { texto: $event })"></textarea>
                  <div class="ar-acuerdo-datos">
                    <label class="campo"><span>Responsable</span><input [attr.name]="'acr' + i" maxlength="200" list="lista-participantes" placeholder="Por definir" [ngModel]="x.responsable ?? ''" (ngModelChange)="editarAcuerdo(i, { responsable: $event || null })" /></label>
                    <label class="campo"><span>Plazo</span><input [attr.name]="'acp' + i" maxlength="100" placeholder="Por definir" [ngModel]="x.plazo ?? ''" (ngModelChange)="editarAcuerdo(i, { plazo: $event || null })" /></label>
                  </div>
                </div>
              }
              <datalist id="lista-participantes">@for (p of participantes(); track p.nombre) { <option [value]="p.nombre"></option> }</datalist>
              <button class="btn fantasma chico" type="button" (click)="agregarAcuerdo()"><app-icono nombre="plus" [tam]="14" />Agregar acuerdo</button>

              <h3 class="pequeno" style="margin:1rem 0 .4rem">Desarrollo por punto</h3>
              @for (x of propuesta()!.puntos; track $index; let i = $index) {
                <div class="ar-bloque">
                  <div class="ar-bloque-cab"><input [attr.name]="'pt' + i" maxlength="300" [attr.aria-label]="'Título del punto ' + (i + 1)" [ngModel]="x.titulo" (ngModelChange)="editarPunto(i, { titulo: $event })" style="font-weight:600" />
                    <span>@if (x.segundo !== null && a.grabacion) { <button class="ar-marca" type="button" (click)="saltar(x.segundo)" [attr.aria-label]="'Escuchar el punto ' + (i + 1)">{{ marcaDe(x.segundo) }}</button> }
                      <button class="btn fantasma chico" type="button" (click)="quitarPunto(i)" [attr.aria-label]="'Quitar el punto ' + (i + 1)"><app-icono nombre="trash-2" [tam]="14" /></button></span></div>
                  <textarea [attr.name]="'pd' + i" rows="4" maxlength="20000" [attr.aria-label]="'Desarrollo del punto ' + (i + 1)" [ngModel]="x.desarrollo" (ngModelChange)="editarPunto(i, { desarrollo: $event })"></textarea>
                </div>
              }
              <button class="btn fantasma chico" type="button" (click)="agregarPunto()"><app-icono nombre="plus" [tam]="14" />Agregar punto</button>

              <h3 class="pequeno" style="margin:1rem 0 .4rem">Temas pendientes</h3>
              @for (x of propuesta()!.pendientes; track $index; let i = $index) {
                <div class="ar-agenda-fila"><span class="tenue">•</span>
                  <input [attr.name]="'pen' + i" maxlength="1000" [attr.aria-label]="'Tema pendiente ' + (i + 1)" [ngModel]="x" (ngModelChange)="editarPendiente(i, $event)" />
                  <button class="btn fantasma chico" type="button" (click)="quitarPendiente(i)" [attr.aria-label]="'Quitar el pendiente ' + (i + 1)"><app-icono nombre="x" [tam]="14" /></button></div>
              }
              <button class="btn fantasma chico" type="button" (click)="agregarPendiente()"><app-icono nombre="plus" [tam]="14" />Agregar pendiente</button>
            </section>
          </div>
        }
        <div class="ar-pie-paso">
          <span style="display:flex;gap:.5rem;flex-wrap:wrap"><button class="btn fantasma" type="button" (click)="irA(2)"><app-icono nombre="arrow-left" [tam]="16" />Grabar</button>
            @if (propuesta() && !procesando() && a.turnos.length && !bloqueada()) { <button class="btn fantasma" type="button" (click)="reproponer()"><app-icono nombre="sparkles" [tam]="16" />Volver a proponer</button> }</span>
          <span style="display:flex;gap:.5rem;flex-wrap:wrap">
            @if (propuestaSucia()) { <button class="btn sec" type="button" (click)="guardarPropuesta()" [disabled]="guardando()">Guardar cambios</button> }
            <button class="btn" type="button" (click)="irA(4)" [disabled]="!propuesta()">Siguiente: firmas<app-icono nombre="arrow-right" [tam]="16" /></button></span>
        </div>
      }

      <!-- ── 4. Firmas y documento ── -->
      @if (paso() === 4) {
        <section class="tarjeta">
          <div class="tarjeta-cab"><h2>¿Quiénes firman la minuta?</h2>
            @if (!bloqueada()) {
              <span style="display:flex;gap:.4rem;flex-wrap:wrap">
                <button class="btn fantasma chico" type="button" (click)="sugerirFirmantes()">Todos los presentes</button></span>
            }</div>
          <p class="tenue pequeno">Firman con firma digital desde el documento. El primero de la lista emite la minuta; los demás la firman después{{ firmaEnOrden() ? ', en este orden' : '' }}.
            Solo pueden firmar las personas del personal con permiso de firma.</p>
          @for (p of internos(); track p.usuarioId) {
            <div class="ar-firmante">
              <input type="checkbox" [id]="'f-' + p.usuarioId" [disabled]="!puedeFirmar(p.usuarioId!) || bloqueada()" [checked]="firmantes().includes(p.usuarioId!)" (change)="alternarFirmante(p.usuarioId!)" />
              <label [for]="'f-' + p.usuarioId"><b>{{ p.nombre }}</b> <small class="tenue">{{ p.cargo ?? (p.entidad ?? '') }}@if (!puedeFirmar(p.usuarioId!)) { · sin permiso de firma }</small></label>
              @if (firmantes().includes(p.usuarioId!)) {
                <span class="ar-orden"><span class="pastilla">{{ firmantes().indexOf(p.usuarioId!) + 1 }}</span>
                  <button class="btn fantasma chico" type="button" [disabled]="bloqueada() || firmantes().indexOf(p.usuarioId!) === 0" (click)="mover(p.usuarioId!, -1)" [attr.aria-label]="'Subir a ' + p.nombre"><app-icono nombre="chevron-up" [tam]="14" /></button>
                  <button class="btn fantasma chico" type="button" [disabled]="bloqueada() || firmantes().indexOf(p.usuarioId!) === firmantes().length - 1" (click)="mover(p.usuarioId!, 1)" [attr.aria-label]="'Bajar a ' + p.nombre"><app-icono nombre="chevron-down" [tam]="14" /></button></span>
              }
            </div>
          } @empty { <p class="tenue">Agregue participantes del personal en «Preparar».</p> }
          <label class="casilla" style="margin-top:.7rem"><input type="checkbox" name="enOrden" [disabled]="bloqueada()" [ngModel]="firmaEnOrden()" (ngModelChange)="firmaEnOrden.set($event); sucio.set(true)" />
            <span>Firmar en orden (cada persona recibe el aviso cuando le toca)</span></label>
        </section>
        @if (a.estado === 'EnDocumento') {
          <section class="tarjeta">
            <div class="tarjeta-cab"><h2>Observaciones de los participantes</h2>
              @if (a.observacionesPendientes) { <span class="pastilla aviso">{{ a.observacionesPendientes }} pendiente(s)</span> }</div>
            @if (a.circuladaEn) {
              <p>Se envió a los participantes el {{ fechaHora(a.circuladaEn) }}.
                @if (a.observacionesHasta) { Tienen hasta el <strong>{{ fechaCorta(a.observacionesHasta) }}</strong> (3 días hábiles) para revisarla. }
                Proponen ajustes por párrafo; la jefatura los aprueba (pasan al documento) o los descarta. Vencido el plazo, o cuando todos respondieron,
                la jefatura puede enviarla a firma aunque alguien no haya respondido; nunca con observaciones pendientes.</p>
              <a class="btn" [routerLink]="['/actas-reunion', a.id, 'revision']"><app-icono nombre="message-square-text" [tam]="16" />Abrir la revisión</a>
            } @else {
              <p class="tenue pequeno">Antes de firmar, envíe el texto a los participantes del personal: tienen <strong>3 días hábiles</strong> para revisarlo.
                Cada persona puede proponer cambios por párrafo o comentarios generales; solo la jefatura modifica el cuerpo directamente y aprueba o descarta lo
                propuesto. Si alguien no responde en el plazo, la jefatura puede enviarla a firma con el texto vigente.</p>
              <div class="ar-circular">
                <button class="btn" type="button" (click)="circular()" [disabled]="bloqueada() || circulando() || !internos().length">
                  <app-icono nombre="send" [tam]="16" />{{ circulando() ? 'Enviando…' : 'Enviar a revisión' }}</button>
                <a class="btn fantasma" [routerLink]="['/actas-reunion', a.id, 'revision']">Ver la revisión</a>
              </div>
            }
          </section>
        }
        <section class="tarjeta">
          <div class="tarjeta-cab"><h2>Archivo</h2></div>
          @if (a.expediente) {
            <p>Al emitirse, la minuta queda en <a [routerLink]="['/expedientes', a.expediente.id]"><span class="mono">{{ a.expediente.codigo }}</span> «{{ a.expediente.titulo }}»</a>,
              con la grabación y la transcripción como anexos confidenciales. Los participantes del personal reciben aviso y acceso.</p>
          } @else { <p class="tenue">No hay expediente asignado: elíjalo en el documento antes de emitir.</p> }
        </section>
        <div class="ar-pie-paso"><button class="btn fantasma" type="button" (click)="irA(3)"><app-icono nombre="arrow-left" [tam]="16" />Revisar</button>
          @if (a.estado === 'Archivada') { }
          @else if (bloqueada() || a.circuladaEn) { <a class="btn" [routerLink]="['/redactar', a.borradorId]">Abrir el documento</a> }
          @else { <button class="btn" type="button" (click)="pasarAlDocumento()" [disabled]="guardando() || !firmantes().length">
            <app-icono nombre="file-text" [tam]="16" />{{ a.estado === 'EnDocumento' ? 'Volver a pasar al documento' : 'Pasar al documento y revisar' }}</button> }
        </div>
      }
    } @else if (!cargando()) {
      <section class="tarjeta"><p>No se encontró la minuta.</p><a class="btn" routerLink="/actas-reunion">Volver</a></section>
    }
  `,
})
export class ActaReunion {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly avisos = inject(NotificacionesService);
  protected readonly grab = inject(Grabadora);
  private readonly reproductor = viewChild<ElementRef<HTMLAudioElement>>('reproductor');
  private readonly ruta = inject(ActivatedRoute).snapshot;
  private readonly id = this.ruta.paramMap.get('id')!;

  protected readonly pasos = PASOS;
  protected readonly asistencias: Asistencia[] = ['Presente', 'Ausente', 'Justificada'];
  protected readonly disponible = Grabadora.disponible();

  protected readonly acta = signal<Acta | null>(null);
  protected readonly cargando = signal(true);
  protected readonly paso = signal(1);
  protected readonly guardando = signal(false);
  protected readonly sucio = signal(false);
  protected readonly titulo = signal('');
  protected readonly fecha = signal('');
  protected readonly horaInicio = signal('');
  protected readonly horaFin = signal('');
  protected readonly lugar = signal('');
  protected readonly modalidad = signal('Presencial');
  protected readonly literal = signal(false);
  protected readonly participantes = signal<Participante[]>([]);
  protected readonly agenda = signal<string[]>([]);
  protected readonly firmantes = signal<string[]>([]);
  protected readonly firmaEnOrden = signal(false);
  protected readonly conFirma = signal<Set<string>>(new Set());
  protected readonly buscar = signal('');
  protected readonly usuarios = signal<PersonaBuscada[]>([]);
  protected readonly cargandoUsuarios = signal(true);
  protected readonly soloUnidad = signal(false);
  protected readonly extNombre = signal('');
  protected readonly extCargo = signal('');
  protected readonly extEntidad = signal('');
  protected readonly usuariosVisibles = computed(() => {
    const q = normalizar(this.buscar().trim());
    return this.usuarios().filter((u) => (!this.soloUnidad() || u.miUnidad)
      && (!q || normalizar(`${u.nombre} ${u.cargo ?? ''} ${u.unidad ?? ''}`).includes(q)));
  });
  protected readonly marcados = computed(() => this.usuarios().filter((u) => this.participantes().some((p) => p.usuarioId === u.id)).length);
  protected readonly pendientesUnidad = computed(() => this.usuarios().filter((u) => u.miUnidad && !this.participantes().some((p) => p.usuarioId === u.id)).length);
  protected readonly consentimiento = signal(false);
  protected readonly texto = signal('');
  protected readonly subiendo = signal(false);
  protected readonly progreso = signal(0);
  protected readonly propuesta = signal<Propuesta | null>(null);
  protected readonly propuestaSucia = signal(false);
  protected readonly hablantes = signal<Record<string, string>>({});
  protected readonly audioUrl = signal<string | null>(null);
  protected readonly pendienteLocal = signal<MetaGrabacion | null>(null);

  protected readonly procesando = computed(() => ['Transcribiendo', 'Redactando'].includes(this.acta()?.estado ?? ''));
  /** El documento ya salió de la redacción (en revisión, firma o emitido): los datos se cambian ahí. */
  protected readonly bloqueada = computed(() => {
    const a = this.acta();
    return !a || a.estado === 'Archivada' || !['Borrador', 'Devuelto'].includes(a.estadoBorrador);
  });
  protected readonly internos = computed(() => this.participantes().filter((p) => p.usuarioId));
  protected readonly voces = computed(() => [...new Set((this.acta()?.turnos ?? []).map((t) => t.hablante).filter((h) => h !== '?'))]);
  protected readonly reloj = computed(() => {
    const s = this.grab.segundos(), h = Math.floor(s / 3600), m = Math.floor((s % 3600) / 60), x = s % 60;
    return `${h ? h + ':' : ''}${String(m).padStart(2, '0')}:${String(x).padStart(2, '0')}`;
  });
  protected readonly nivelPct = computed(() => Math.round(this.grab.nivel() * 100));

  private sondeo: ReturnType<typeof setInterval> | null = null;
  protected readonly circulando = signal(false);

  constructor() {
    void this.cargar(true);
    void this.cargarUsuarios();
    inject(DestroyRef).onDestroy(() => {
      if (this.sondeo) clearInterval(this.sondeo);
      const u = this.audioUrl();
      if (u) URL.revokeObjectURL(u);
      if (this.grab.estado() === 'grabando' || this.grab.estado() === 'pausada') this.avisos.aviso('La grabación sigue en curso: vuelva a la minuta para terminarla.');
    });
  }

  private async cargar(inicial = false): Promise<void> {
    try {
      const a = await firstValueFrom(this.http.get<Acta>(`/api/actas-reunion/${this.id}`));
      this.acta.set(a);
      if (inicial || !this.sucio()) {
        this.titulo.set(a.titulo); this.fecha.set(a.fecha); this.horaInicio.set(a.horaInicio ?? ''); this.horaFin.set(a.horaFin ?? '');
        this.lugar.set(a.lugar ?? ''); this.modalidad.set(a.modalidad); this.literal.set(a.literal);
        this.participantes.set(a.participantes); this.agenda.set(a.agenda);
        this.firmantes.set(a.firmantes.map((f) => f.id)); this.firmaEnOrden.set(a.firmaEnOrden);
        this.conFirma.set(new Set(a.conFirma));
        this.sucio.set(false);
      }
      if (!this.propuestaSucia()) { this.propuesta.set(a.propuesta); this.hablantes.set(a.hablantes ?? {}); }
      if (inicial) {
        const pedido = Number(this.ruta.queryParamMap.get('paso'));
        this.paso.set(pedido >= 1 && pedido <= 4 ? pedido
          : a.estado === 'EnDocumento' || a.estado === 'Archivada' ? 4 : a.propuesta && a.estado === 'Lista' ? 3 : a.estado === 'Preparacion' && !a.agenda.length ? 1 : 2);
        if (a.estado === 'Grabando' && this.grab.estado() === 'inactiva') this.pendienteLocal.set(await this.grab.pendiente(a.id));
      }
      this.vigilar();
    } catch (e) { if (inicial) this.avisos.error(mensajeError(e)); }
    finally { this.cargando.set(false); }
  }

  /** Mientras se transcribe o redacta, se consulta cada pocos segundos. */
  private vigilar(): void {
    if (this.procesando() && !this.sondeo) this.sondeo = setInterval(() => void this.cargar(), 4000);
    else if (!this.procesando() && this.sondeo) {
      clearInterval(this.sondeo); this.sondeo = null;
      const a = this.acta();
      if (a?.estado === 'Lista') { this.avisos.ok('La propuesta de la minuta está lista.'); this.paso.set(3); }
    }
  }

  protected async irA(n: number): Promise<void> {
    if (this.sucio() && !this.bloqueada() && !(await this.guardar())) return;
    if (this.propuestaSucia() && !(await this.guardarPropuesta())) return;
    this.paso.set(n);
    if (n === 3 && this.acta()?.grabacion && !this.audioUrl()) void this.cargarAudio();
  }

  protected async guardar(): Promise<boolean> {
    this.guardando.set(true);
    try {
      const r = await firstValueFrom(this.http.put<ResultadoGuardar | null>(`/api/actas-reunion/${this.id}`, {
        titulo: this.titulo().trim(), fecha: this.fecha(), horaInicio: this.horaInicio() || null, horaFin: this.horaFin() || null, lugar: this.lugar().trim() || null,
        modalidad: this.modalidad(), literal: this.literal(), participantes: this.participantes().filter((p) => p.nombre.trim()), agenda: this.agenda().filter((x) => x.trim()),
        firmantes: this.firmantes(), firmaEnOrden: this.firmaEnOrden(),
      }));
      this.sucio.set(false);
      this.ultimoGuardado = r;
      await this.cargar();
      return true;
    } catch (e) { this.avisos.error(mensajeError(e)); return false; }
    finally { this.guardando.set(false); }
  }

  private ultimoGuardado: ResultadoGuardar | null = null;

  /** Con la minuta en el documento: guarda y la lista de participantes del documento se actualiza sola. */
  protected async guardarParticipantes(): Promise<void> {
    if (!(await this.guardar())) return;
    const r = this.ultimoGuardado;
    if (r?.documentoActualizado === false) this.avisos.aviso('Se guardó, pero el documento no tiene la tabla de participantes: la jefatura debe agregarla en el cuerpo.');
    else this.avisos.ok(r?.avisados
      ? `Se actualizó el documento y se envió la minuta a ${r.avisados} persona(s) nueva(s) para su revisión (hasta el ${this.fechaCorta(r.observacionesHasta!)}).`
      : 'Se guardó y se actualizó la lista de participantes en el documento.');
  }

  // ── Participantes y agenda ──

  protected cambiar(i: number, c: Partial<Participante>): void {
    this.participantes.update((l) => l.map((p, j) => (j === i ? { ...p, ...c } : p)));
    this.sucio.set(true);
  }

  protected async quitar(i: number): Promise<void> {
    const p = this.participantes()[i];
    this.participantes.update((l) => l.filter((_, j) => j !== i));
    if (p.usuarioId) this.firmantes.update((f) => f.filter((x) => x !== p.usuarioId));
    this.sucio.set(true);
  }

  private async cargarUsuarios(): Promise<void> {
    try { this.usuarios.set(await firstValueFrom(this.http.get<PersonaBuscada[]>('/api/actas-reunion/personas'))); }
    catch { this.usuarios.set([]); }
    finally { this.cargandoUsuarios.set(false); }
  }

  protected esAsistente(id: string): boolean { return this.participantes().some((p) => p.usuarioId === id); }

  /** Marcar agrega a la persona a la reunión; desmarcar la quita (y de las firmas). */
  protected alternarUsuario(u: PersonaBuscada): void {
    const i = this.participantes().findIndex((p) => p.usuarioId === u.id);
    if (i >= 0) { void this.quitar(i); return; }
    this.participantes.update((l) => [...l, { usuarioId: u.id, nombre: u.nombre, cargo: u.cargo, entidad: null, papel: 'Asistente', asistencia: 'Presente' }]);
    if (u.firma) this.conFirma.update((s) => new Set([...s, u.id]));
    this.sucio.set(true);
  }

  protected agregarMiUnidad(): void {
    for (const u of this.usuarios().filter((x) => x.miUnidad && !this.esAsistente(x.id))) this.alternarUsuario(u);
  }

  protected agregarExterno(): void {
    const nombre = this.extNombre().trim();
    if (nombre.length < 3) return;
    this.participantes.update((l) => [...l, { usuarioId: null, nombre, cargo: this.extCargo().trim() || null, entidad: this.extEntidad().trim() || null, papel: 'Asistente', asistencia: 'Presente' }]);
    this.extNombre.set(''); this.extCargo.set(''); this.extEntidad.set('');
    this.sucio.set(true);
    this.enfocar('extNombre');
  }

  protected cambiarAgenda(i: number, v: string): void { this.agenda.update((l) => l.map((x, j) => (j === i ? v : x))); this.sucio.set(true); }
  protected quitarAgenda(i: number): void { this.agenda.update((l) => l.filter((_, j) => j !== i)); this.sucio.set(true); }
  protected readonly nuevoPunto = signal('');

  /** Agrega lo escrito en «Nuevo punto» (una línea = un punto) y deja el cursor ahí para seguir escribiendo. */
  protected agregarAgenda(texto = this.nuevoPunto()): void {
    const puntos = texto.split(/\r?\n/).map((x) => x.replace(/^\s*(\d+[.)-]|[-•*])\s*/, '').trim()).filter((x) => x.length > 0);
    if (!puntos.length) return;
    this.agenda.update((l) => [...l.filter((x) => x.trim()), ...puntos.map((x) => x.slice(0, 300))]);
    this.nuevoPunto.set('');
    this.sucio.set(true);
    this.enfocar('nuevoPunto');
  }

  /** Pegar una lista de varias líneas agrega un punto por línea. */
  protected pegarAgenda(e: ClipboardEvent): void {
    const texto = e.clipboardData?.getData('text') ?? '';
    if (!/\r?\n/.test(texto.trim())) return;
    e.preventDefault();
    this.agregarAgenda(texto);
  }

  protected moverAgenda(i: number, d: number): void {
    const j = i + d;
    this.agenda.update((l) => { const c = [...l]; [c[i], c[j]] = [c[j], c[i]]; return c; });
    this.sucio.set(true);
  }

  /** Lleva el cursor al campo recién agregado. */
  private enfocar(nombre: string): void {
    setTimeout(() => document.querySelector<HTMLInputElement>(`[name="${nombre}"]`)?.focus());
  }

  // ── Grabación ──

  protected async grabar(): Promise<void> {
    if (this.sucio() && !(await this.guardar())) return;
    try {
      await this.grab.iniciar(this.id, () => firstValueFrom(this.http.post(`/api/actas-reunion/${this.id}/grabacion/iniciar`, {})));
      await this.cargar();
    } catch (e) {
      this.avisos.error(await this.motivoMicrofono(e));
      await this.grab.descartar();
    }
  }

  /** Explica por qué no se pudo usar el micrófono y qué hacer, según el navegador. */
  private async motivoMicrofono(e: unknown): Promise<string> {
    if (!window.isSecureContext) return 'El micrófono solo funciona con una conexión segura (https). Abra el SGDI con https.';
    if (!navigator.mediaDevices?.getUserMedia || typeof MediaRecorder === 'undefined')
      return 'Este navegador no permite grabar audio. Use Edge, Chrome, Firefox o Safari actualizados, o suba el audio grabado con el celular.';
    const nombre = e instanceof DOMException ? e.name : '';
    if (nombre === 'NotAllowedError' || nombre === 'SecurityError') {
      let estado = '';
      try { estado = (await navigator.permissions.query({ name: 'microphone' as PermissionName })).state; } catch { /* sin consulta de permisos */ }
      return estado === 'denied'
        ? 'El micrófono está bloqueado para este sitio. Pulse el candado (o el ícono del micrófono) en la barra de direcciones, elija «Permitir» en Micrófono y recargue la página.'
        : 'El navegador no dio permiso para usar el micrófono. Pulse de nuevo «Grabar» y elija «Permitir» cuando el navegador lo pregunte. Revise también que Windows permita el micrófono a su navegador (Configuración › Privacidad › Micrófono).';
    }
    if (nombre === 'NotFoundError' || nombre === 'OverconstrainedError') return 'No se encontró un micrófono. Conecte uno o revise que esté habilitado en el equipo.';
    if (nombre === 'NotReadableError' || nombre === 'AbortError') return 'El micrófono está ocupado por otra aplicación (Teams, Zoom…). Ciérrela o suelte el micrófono e intente de nuevo.';
    return mensajeError(e);
  }

  protected async detener(): Promise<void> {
    try {
      const meta = await this.grab.detener();
      await this.terminarEnServidor(meta);
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  private async terminarEnServidor(meta: MetaGrabacion): Promise<void> {
    try {
      await firstValueFrom(this.http.post(`/api/actas-reunion/${this.id}/grabacion/terminar`, { partes: meta.partes, duracionSegundos: meta.segundos, tipo: meta.tipo }));
      await this.grab.limpiarLocal(this.id);
      this.pendienteLocal.set(null);
      this.avisos.ok('Grabación guardada: se está transcribiendo.');
    } catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.grab.terminar(); await this.cargar(); }
  }

  protected async cancelarGrabacion(): Promise<void> {
    if (!(await preguntar('¿Cancelar la grabación? Se pierde lo grabado hasta ahora.', { aceptar: 'Cancelar grabación', peligro: true }))) return;
    await this.grab.descartar();
  }

  protected async recuperar(meta: MetaGrabacion): Promise<void> {
    try { await this.terminarEnServidor(await this.grab.recuperar(meta)); }
    catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async descartarLocal(): Promise<void> {
    if (!(await preguntar('¿Descartar la grabación guardada en este equipo?', { aceptar: 'Descartar', peligro: true }))) return;
    await this.grab.limpiarLocal(this.id);
    this.pendienteLocal.set(null);
  }

  protected subir(input: HTMLInputElement): void {
    const f = input.files?.[0];
    if (!f) return;
    const datos = new FormData();
    datos.append('archivo', f, f.name);
    this.subiendo.set(true); this.progreso.set(0);
    this.http.post(`/api/actas-reunion/${this.id}/grabacion`, datos, { reportProgress: true, observe: 'events' }).subscribe({
      next: (ev) => { if (ev.type === 1 && ev.total) this.progreso.set(Math.round((ev.loaded / ev.total) * 100)); },
      error: (e) => { this.avisos.error(mensajeError(e)); this.subiendo.set(false); input.value = ''; void this.cargar(); },
      complete: () => { this.subiendo.set(false); input.value = ''; this.avisos.ok('Audio recibido: se está transcribiendo.'); void this.cargar(); },
    });
  }

  protected async enviarTexto(): Promise<void> {
    if (this.sucio() && !(await this.guardar())) return;
    try {
      await firstValueFrom(this.http.post(`/api/actas-reunion/${this.id}/texto`, { texto: this.texto() }));
      this.texto.set('');
      await this.cargar();
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async reprocesar(): Promise<void> {
    try { await firstValueFrom(this.http.post(`/api/actas-reunion/${this.id}/procesar`, {})); await this.cargar(); }
    catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async reproponer(): Promise<void> {
    if (!(await preguntar('¿Volver a proponer la minuta? Se reemplazan los cambios hechos a la propuesta (las voces que asignó se conservan).', { aceptar: 'Volver a proponer' }))) return;
    if (this.propuestaSucia()) { this.propuestaSucia.set(false); }
    await firstValueFrom(this.http.put(`/api/actas-reunion/${this.id}/propuesta`, { propuesta: this.propuesta(), hablantes: this.hablantes() })).catch(() => undefined);
    await this.reprocesar();
  }

  // ── Revisión ──

  protected async cargarAudio(): Promise<void> {
    try {
      const b = await firstValueFrom(this.http.get(`/api/actas-reunion/${this.id}/grabacion`, { responseType: 'blob' }));
      const previa = this.audioUrl();
      if (previa) URL.revokeObjectURL(previa);
      this.audioUrl.set(URL.createObjectURL(b));
    } catch (e) { this.avisos.error(mensajeError(e, 'No se pudo cargar la grabación.')); }
  }

  protected async saltar(segundo: number | null): Promise<void> {
    if (segundo === null) return;
    if (!this.audioUrl()) await this.cargarAudio();
    setTimeout(() => {
      const r = this.reproductor()?.nativeElement;
      if (!r) return;
      r.currentTime = segundo;
      void r.play().catch(() => undefined);
    });
  }

  protected asignarVoz(v: string, nombre: string): void {
    this.hablantes.update((h) => { const c = { ...h }; if (nombre) c[v] = nombre; else delete c[v]; return c; });
    this.propuestaSucia.set(true);
  }

  protected editar(c: Partial<Propuesta>): void { this.propuesta.update((p) => (p ? { ...p, ...c } : p)); this.propuestaSucia.set(true); }
  protected editarAcuerdo(i: number, c: Partial<Acuerdo>): void { this.editar({ acuerdos: this.propuesta()!.acuerdos.map((x, j) => (j === i ? { ...x, ...c } : x)) }); }
  protected quitarAcuerdo(i: number): void { this.editar({ acuerdos: this.propuesta()!.acuerdos.filter((_, j) => j !== i) }); }
  protected agregarAcuerdo(): void { this.editar({ acuerdos: [...this.propuesta()!.acuerdos, { texto: 'Se acuerda ', responsable: null, plazo: null, segundo: null }] }); this.enfocar(`act${this.propuesta()!.acuerdos.length - 1}`); }
  protected editarPunto(i: number, c: Partial<Punto>): void { this.editar({ puntos: this.propuesta()!.puntos.map((x, j) => (j === i ? { ...x, ...c } : x)) }); }
  protected quitarPunto(i: number): void { this.editar({ puntos: this.propuesta()!.puntos.filter((_, j) => j !== i) }); }
  protected agregarPunto(): void { this.editar({ puntos: [...this.propuesta()!.puntos, { titulo: 'Asuntos varios', desarrollo: '', segundo: null }] }); }
  protected editarPendiente(i: number, v: string): void { this.editar({ pendientes: this.propuesta()!.pendientes.map((x, j) => (j === i ? v : x)) }); }
  protected quitarPendiente(i: number): void { this.editar({ pendientes: this.propuesta()!.pendientes.filter((_, j) => j !== i) }); }
  protected agregarPendiente(): void { this.editar({ pendientes: [...this.propuesta()!.pendientes, ''] }); this.enfocar(`pen${this.propuesta()!.pendientes.length - 1}`); }

  protected async guardarPropuesta(): Promise<boolean> {
    const p = this.propuesta();
    if (!p) return true;
    this.guardando.set(true);
    try {
      await firstValueFrom(this.http.put(`/api/actas-reunion/${this.id}/propuesta`, { propuesta: p, hablantes: this.hablantes() }));
      this.propuestaSucia.set(false);
      return true;
    } catch (e) { this.avisos.error(mensajeError(e)); return false; }
    finally { this.guardando.set(false); }
  }

  // ── Firmas ──

  protected esParticipante(nombre: string): boolean { return this.participantes().some((p) => p.nombre === nombre); }

  protected puedeFirmar(id: string): boolean { return this.conFirma().has(id); }

  protected alternarFirmante(id: string): void {
    this.firmantes.update((f) => (f.includes(id) ? f.filter((x) => x !== id) : [...f, id]));
    this.sucio.set(true);
  }

  protected mover(id: string, d: number): void {
    this.firmantes.update((f) => {
      const i = f.indexOf(id), j = i + d;
      if (i < 0 || j < 0 || j >= f.length) return f;
      const c = [...f];
      [c[i], c[j]] = [c[j], c[i]];
      return c;
    });
    this.sucio.set(true);
  }

  /** Todos los presentes del personal con permiso de firma, en el orden de la lista de participantes. */
  protected sugerirFirmantes(): void {
    const lista = this.internos().filter((p) => this.puedeFirmar(p.usuarioId!) && p.asistencia === 'Presente').map((p) => p.usuarioId!);
    if (!lista.length) { this.avisos.aviso('Ninguna persona presente del personal puede firmar.'); return; }
    this.firmantes.set(lista);
    this.sucio.set(true);
  }

  protected async pasarAlDocumento(): Promise<void> {
    const a = this.acta()!;
    if (a.estado === 'EnDocumento' && !(await preguntar('¿Volver a pasar la propuesta? Reemplaza el cuerpo actual del documento de la minuta.', { aceptar: 'Reemplazar' }))) return;
    if (this.sucio() && !(await this.guardar())) return;
    if (this.propuestaSucia() && !(await this.guardarPropuesta())) return;
    this.guardando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ borradorId: string }>(`/api/actas-reunion/${this.id}/documento`, {}));
      this.avisos.ok('La minuta está en el documento: revísela y envíela a firma.');
      await this.router.navigate(['/redactar', r.borradorId]);
    } catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.guardando.set(false); }
  }

  protected async circular(): Promise<void> {
    const yo = this.acta()?.creadoPor;
    const n = this.internos().filter((p) => p.usuarioId !== yo).length;
    if (!(await preguntar(`¿Enviar la minuta a revisión de ${n} participante(s) del personal? Tendrán 3 días hábiles para proponer ajustes; la jefatura los aprueba o los descarta.`, { aceptar: 'Enviar' }))) return;
    this.circulando.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/actas-reunion/${this.id}/circular`, {}));
      this.avisos.ok('Se avisó a los participantes. Las observaciones llegan a la jefatura para aprobarlas o descartarlas.');
      await this.router.navigate(['/actas-reunion', this.id, 'revision']);
    } catch (e) { this.avisos.error(mensajeError(e)); }
    finally { this.circulando.set(false); }
  }

  // ── Formato ──

  protected fechaCorta(iso: string): string { return new Date(`${iso}T12:00:00`).toLocaleDateString('es-CR', { weekday: 'long', day: 'numeric', month: 'long' }); }
  protected fechaHora(iso: string): string { return new Date(iso).toLocaleString('es-CR', { dateStyle: 'medium', timeStyle: 'short' }); }

  protected nombre(e: EstadoActa): string { return NOMBRE_ESTADO_ACTA[e] ?? e; }
  protected clase(e: EstadoActa): string { return CLASE_ESTADO_ACTA[e] ?? ''; }
  protected dur(s: number): string { return duracion(s); }
  protected mb(b: number): string { return b < 1024 * 1024 ? `${Math.max(1, Math.round(b / 1024))} KB` : `${(b / (1024 * 1024)).toFixed(1)} MB`; }
  protected marcaDe(s: number): string { const m = Math.floor(s / 60), x = s % 60; return `${String(m).padStart(2, '0')}:${String(x).padStart(2, '0')}`; }
}
