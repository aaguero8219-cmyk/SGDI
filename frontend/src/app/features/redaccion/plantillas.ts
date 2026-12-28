import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { CampoTipoDocumental, MetadatosService } from '@core/metadatos';
import { firstValueFrom } from 'rxjs';
import { CatalogosService } from '@core/documentos';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { ElementoCatalogo } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { CampoPlantilla, MargenesFondo, NOMBRE_TIPO_CAMPO, Plantilla, TipoCampo, VariablePlantilla } from '@core/produccion';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';
import { descargarProtegido } from '@core/documentos';
import { OficinaService } from '@core/oficina';
import { EditorOficinaComponente } from '@shared/editor-oficina';

import { preguntar } from '@shared/pregunta';
interface CampoForm extends CampoPlantilla { opcionesTexto: string; claveManual?: boolean; }

/** Letras para distinguir variables repetidas (las variables no llevan dígitos). */
const SUFIJOS = 'bcdefghijklmnopqrstuvwxyz';

function claveLibre(base: string, usadas: Set<string>, reservadas: readonly string[]): string {
  // Si el nombre coincide con una variable del sistema ({{destinatario}}, {{fecha}}…), se le agrega «_dato».
  if (reservadas.includes(base)) base = `${base}_dato`;
  if (!usadas.has(base)) return base;
  for (const l of SUFIJOS) if (!usadas.has(`${base}_${l}`)) return `${base}_${l}`;
  return base;
}
interface Form {
  id: string | null; codigo: string; nombre: string; descripcion: string; tipoDocumental: string; nivelAccesoSugerido: string; asuntoSugerido: string; cuerpo: string; activa: boolean;
  soloCuerpo: boolean; predeterminada: boolean; requiereFirma: boolean; campos: CampoForm[]; codigoManual: boolean; margenesFondo: MargenesFondo | null;
}

const sinTildes = (t: string) => t.normalize('NFD').replace(/\p{M}/gu, '');

/** Variable a partir del nombre del dato: minúsculas, sin tildes, con guion bajo. */
export function claveDe(etiqueta: string): string {
  return sinTildes(etiqueta).toLowerCase().replace(/[^a-z]+/g, '_').replace(/^_+|_+$/g, '').slice(0, 40) || 'dato';
}

/** Código de la plantilla a partir de su nombre: mayúsculas, sin tildes, con guion bajo. */
export function codigoDe(nombre: string): string {
  return sinTildes(nombre).toUpperCase().replace(/[^A-Z0-9]+/g, '_').replace(/^_+|_+$/g, '').slice(0, 40);
}

// Tres pasos y todo con valores listos: con el nombre basta para crearla (el modelo del tipo ya trae los elementos obligatorios).
type Paso = 'base' | 'datos' | 'diseno';
const PASOS: { id: Paso; titulo: string; sub: string }[] = [
  { id: 'base', titulo: 'Lo básico', sub: 'Nombre, tipo y firma' },
  { id: 'datos', titulo: 'Datos a pedir', sub: 'Opcional' },
  { id: 'diseno', titulo: 'Diseño y fondo', sub: 'Texto y hoja membretada' },
];

/** Lo que se reconoce en un oficio modelo (respuesta del servidor). */
interface ElementoModelo { elemento: string; variable: string; original: string; }
/** Partes que se esperan en un oficio modelo, para avisar las que no se encontraron. */
const ESPERADOS_MODELO = [
  { variable: 'consecutivo', nombre: 'el número del oficio' }, { variable: 'fecha', nombre: 'la fecha' },
  { variable: 'destinatario', nombre: 'el destinatario (Para)' }, { variable: 'asunto', nombre: 'el asunto' },
  { variable: 'bloque_firma', nombre: 'la firma' },
];

/** Datos frecuentes que se agregan con un clic. */
const SUGERENCIAS: CampoPlantilla[] = [
  { clave: 'referencia', etiqueta: 'Referencia', tipo: 'Texto', obligatorio: false, ayuda: 'Oficio o expediente al que responde.' },
  { clave: 'plazo_respuesta', etiqueta: 'Plazo de respuesta', tipo: 'Fecha', obligatorio: false },
  { clave: 'prioridad', etiqueta: 'Prioridad', tipo: 'Lista', obligatorio: true, opciones: ['Normal', 'Alta', 'Urgente'] },
  { clave: 'expediente_relacionado', etiqueta: 'Expediente relacionado', tipo: 'Texto', obligatorio: false },
  { clave: 'fecha_sesion', etiqueta: 'Fecha de la sesión', tipo: 'Fecha', obligatorio: true },
  { clave: 'lugar_sesion', etiqueta: 'Lugar de la sesión', tipo: 'Texto', obligatorio: false },
  { clave: 'monto', etiqueta: 'Monto', tipo: 'Numero', obligatorio: false },
  { clave: 'observaciones', etiqueta: 'Observaciones', tipo: 'TextoLargo', obligatorio: false },
];

interface Modelo { campos: CampoPlantilla[]; cuerpo: string; asunto?: string; }
const sug = (clave: string) => SUGERENCIAS.find((s) => s.clave === clave)!;
/** Modelos de partida por tipo documental (el resto usa el genérico). */
const MODELOS: Record<string, Modelo> = {
  OFI: {
    campos: [sug('referencia'), sug('plazo_respuesta')],
    cuerpo: '{{consecutivo}}\n\n{{lugar}}, {{fecha}}\n\n**De:** {{remitente}}\n\n**Para:** {{destinatario}}\n\n**Asunto:** {{asunto}}\n\n**Referencia:** {{referencia}}\n\nEstimado(a) señor(a):\n\n{{cuerpo}}\n\n**Plazo de respuesta:** {{plazo_respuesta}}\n\nAtentamente,',
  },
  MEM: {
    campos: [sug('prioridad'), { clave: 'fecha_limite', etiqueta: 'Atender a más tardar', tipo: 'Fecha', obligatorio: false }],
    cuerpo: '**MEMORANDO {{consecutivo}}**\n\nPARA: {{destinatario}}\nDE: {{remitente}}\nFECHA: {{fecha}}\nASUNTO: {{asunto}}\nPRIORIDAD: {{prioridad}}\n\n{{cuerpo}}\n\n**Atender a más tardar:** {{fecha_limite}}',
  },
  ACT: {
    campos: [sug('fecha_sesion'), { clave: 'hora_inicio', etiqueta: 'Hora de inicio', tipo: 'Texto', obligatorio: false }, sug('lugar_sesion'),
      { clave: 'asistentes', etiqueta: 'Asistentes', tipo: 'TextoLargo', obligatorio: true, ayuda: 'Nombre y cargo, uno por línea.' }],
    cuerpo: '**ACTA {{consecutivo}}**\n\n{{lugar}}, {{fecha}}\n\n**De:** {{remitente}}\n\n**Para:** {{destinatario}}\n\n**Asunto:** {{asunto}}\n\n**Fecha de la sesión:** {{fecha_sesion}}\n\n**Hora de inicio:** {{hora_inicio}}\n\n**Lugar:** {{lugar_sesion}}\n\n**Asistentes**\n\n{{asistentes}}\n\n**Desarrollo y acuerdos**\n\n{{cuerpo}}',
  },
  MIN: {
    campos: [],
    cuerpo: '**MINUTA DE REUNIÓN {{consecutivo}}**\n\n{{lugar}}, {{fecha}}\n\n**De:** {{remitente}}\n\n**Asunto:** {{asunto}}\n\n{{minuta_datos}}\n\n**Participantes**\n\n{{minuta_participantes}}\n\n**Agenda**\n\n{{minuta_agenda}}\n\n**Resumen**\n\n{{minuta_resumen}}\n\n**Desarrollo**\n\n{{minuta_desarrollo}}\n\n**Acuerdos**\n\n{{minuta_acuerdos}}\n\n**Temas pendientes**\n\n{{minuta_pendientes}}\n\n{{minuta_cierre}}',
  },
  INF: {
    campos: [{ clave: 'periodo', etiqueta: 'Período del informe', tipo: 'Texto', obligatorio: false }],
    cuerpo: '**INFORME {{consecutivo}}**\n\nPARA: {{destinatario}}\nDE: {{remitente}}\nFECHA: {{fecha}}\nASUNTO: {{asunto}}\n\n**Período:** {{periodo}}\n\n{{cuerpo}}',
  },
};
const MODELO_GENERICO: Modelo = { campos: [], cuerpo: '{{consecutivo}}\n\n{{lugar}}, {{fecha}}\n\n**De:** {{remitente}}\n\n**Para:** {{destinatario}}\n\n**Asunto:** {{asunto}}\n\n{{cuerpo}}\n\nAtentamente,' };

/** Lo que todo documento debe tener; cualquiera de sus variables cuenta. */
const OBLIGATORIOS: { nombre: string; vars: string[]; texto: string }[] = [
  { nombre: 'Consecutivo', vars: ['consecutivo', 'numero'], texto: '{{consecutivo}}' },
  { nombre: 'Fecha', vars: ['fecha', 'fecha_emision'], texto: '{{lugar}}, {{fecha}}' },
  { nombre: 'Remitente', vars: ['remitente', 'autor'], texto: '**De:** {{remitente}}' },
  { nombre: 'Destinatario', vars: ['destinatario'], texto: '**Para:** {{destinatario}}' },
  { nombre: 'Asunto', vars: ['asunto'], texto: '**Asunto:** {{asunto}}' },
];

/** Variables del sistema agrupadas para el panel de inserción. */
const GRUPOS_VAR: { titulo: string; nombres: string[] }[] = [
  { titulo: 'Encabezado del documento', nombres: ['consecutivo', 'fecha', 'lugar', 'remitente', 'destinatario', 'asunto'] },
  { titulo: 'De quien redacta', nombres: ['autor', 'cargo_autor', 'unidad', 'empresa'] },
  { titulo: 'Al emitir', nombres: ['fecha_emision', 'codigo_registro'] },
];

const VARIABLE = /\{\{\s*([a-zA-Z_]+)\s*\}\}/g;

function escapar(t: string): string {
  return t.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
}

@Component({
  selector: 'app-plantillas',
  imports: [FormsModule, RouterLink, Icono, Vacio, FechaPipe, Nivel, EditorOficinaComponente],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .dlg-pl { width: min(1180px, calc(100vw - 32px)); max-width: none !important; height: min(880px, calc(100dvh - 40px)); }
    .dlg-pl form { display: grid; grid-template-rows: auto auto 1fr auto; height: 100%; min-height: 0; }
    .dlg-pl .dlg-cuerpo { overflow: auto; align-content: start; gap: 18px; padding: 1.4rem 1.6rem; }
    .pl-pasos { display: grid; grid-template-columns: repeat(4, 1fr); gap: 6px; padding: .7rem 1.6rem; margin: 0; list-style: none; border-bottom: 1px solid var(--borde-suave); background: var(--fondo, #f7f8fb); }
    .pl-pasos button { display: flex; align-items: center; gap: 10px; width: 100%; padding: .45rem .6rem; border: 0; border-radius: var(--r-md); background: none; cursor: pointer; text-align: left; font: inherit; color: var(--texto-suave); }
    .pl-pasos button:hover:not(:disabled) { background: var(--blanco); }
    .pl-pasos button:disabled { cursor: default; opacity: .45; }
    .pl-pasos .n { flex: none; display: grid; place-items: center; width: 28px; height: 28px; border-radius: 50%; border: 1.5px solid var(--borde-campo); font-weight: 700; font-size: .8rem; background: var(--blanco); }
    .pl-pasos .t { display: grid; line-height: 1.2; min-width: 0; }
    .pl-pasos .t b { font-size: .84rem; color: var(--texto); }
    .pl-pasos .t small { font-size: .72rem; color: var(--texto-tenue); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .pl-pasos [aria-current="step"] { background: var(--blanco); box-shadow: 0 1px 2px rgba(15, 22, 48, .08); }
    .pl-pasos [aria-current="step"] .n { background: var(--azul); border-color: var(--azul); color: #fff; }
    .pl-pasos .hecho .n { background: var(--realce); border-color: var(--azul); color: var(--azul); }
    .pl-sec { display: grid; gap: 10px; }
    .pl-sec > h3 { font-size: .95rem; margin: 0; }
    .pl-sec > p.tenue { margin: -4px 0 0; font-size: .82rem; }
    .pl-modos { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; }
    .pl-modo { position: relative; display: grid; grid-template-columns: auto 1fr; gap: 4px 12px; padding: 1rem 1.1rem; border: 1.5px solid var(--borde); border-radius: var(--r-lg); cursor: pointer; background: var(--blanco); }
    .pl-modo:hover { border-color: var(--borde-campo); }
    .pl-modo:has(input:checked) { border-color: var(--azul); background: var(--realce); }
    .pl-modo:has(input:focus-visible) { outline: 2px solid var(--azul); outline-offset: 2px; }
    .pl-modo input { position: absolute; opacity: 0; pointer-events: none; }
    .pl-modo .ic { grid-row: span 2; display: grid; place-items: center; width: 40px; height: 40px; border-radius: 10px; background: var(--fondo, #f1f3f8); color: var(--azul); }
    .pl-modo b { font-size: .92rem; }
    .pl-modo small { color: var(--texto-tenue); font-size: .8rem; line-height: 1.4; }
    .pl-modo .pastilla { position: absolute; top: .7rem; right: .8rem; }
    .pl-partida { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }
    .pl-partida select { max-width: 320px; }
    .pl-codigo { font-size: .8rem; color: var(--texto-tenue); display: flex; align-items: center; gap: 6px; flex-wrap: wrap; }
    .pl-codigo input { width: 240px; min-height: 32px; padding: .2rem .5rem; font-size: .82rem; }
    .pl-dos { display: grid; grid-template-columns: minmax(0, 1.25fr) minmax(300px, 1fr); gap: 22px; align-items: start; }
    .pl-col { display: grid; gap: 12px; min-width: 0; }
    .pl-campo { border: 1px solid var(--borde); border-radius: var(--r-lg); padding: .8rem .9rem; display: grid; gap: 10px; background: var(--blanco); }
    .pl-campo-cab { display: flex; align-items: center; gap: 8px; }
    .pl-campo-cab .num { flex: none; display: grid; place-items: center; width: 22px; height: 22px; border-radius: 6px; background: var(--fondo, #f1f3f8); font-size: .72rem; font-weight: 700; color: var(--texto-suave); }
    .pl-campo-cab .mono { font-size: .76rem; color: var(--texto-tenue); }
    .pl-campo-cab .acc { margin-left: auto; display: flex; gap: 2px; }
    .pl-campo-fila { display: grid; grid-template-columns: minmax(0, 1.6fr) minmax(0, 1fr) auto; gap: 10px; align-items: end; }
    .pl-sugerencias { display: flex; flex-wrap: wrap; gap: 6px; align-items: center; }
    .pl-sugerencias > span { font-size: .78rem; color: var(--texto-tenue); margin-right: 2px; }
    .pl-panel { border: 1px solid var(--borde); border-radius: var(--r-lg); background: var(--fondo, #f7f8fb); padding: .9rem 1rem; display: grid; gap: 10px; position: sticky; top: 0; }
    .pl-panel > h4 { margin: 0; font-size: .8rem; text-transform: uppercase; letter-spacing: .04em; color: var(--texto-tenue); display: flex; align-items: center; gap: 6px; }
    .pl-simul { display: grid; gap: 9px; background: var(--blanco); border-radius: var(--r-md); padding: .8rem; border: 1px solid var(--borde-suave); }
    .pl-simul label { display: grid; gap: 3px; font-size: .76rem; font-weight: 600; color: var(--texto-suave); }
    .pl-simul .ph { min-height: 30px; border: 1px solid var(--borde-campo); border-radius: 6px; background: #fbfcfe; font-size: .74rem; font-weight: 400; color: var(--texto-tenue); padding: .35rem .5rem; }
    .pl-simul .ph.largo { min-height: 52px; }
    .pl-simul .fijo { opacity: .6; }
    .pl-simul em { color: var(--error, #c0392b); font-style: normal; }
    .pl-simul .cuerpo-ph { min-height: 70px; border-style: dashed; display: grid; place-items: center; text-align: center; }
    .pl-barra { display: flex; flex-wrap: wrap; align-items: center; gap: 4px; padding: .35rem; border: 1px solid var(--borde-campo); border-bottom: 0; border-radius: var(--r-md) var(--r-md) 0 0; background: var(--fondo, #f7f8fb); }
    .pl-barra .sep { width: 1px; height: 20px; background: var(--borde); margin: 0 4px; }
    .pl-editor { width: 100%; display: block; border-radius: 0 0 var(--r-md) var(--r-md) !important; min-height: 340px; font-family: var(--mono); font-size: .84rem; line-height: 1.55; resize: vertical; }
    .pl-vars { display: grid; gap: 8px; }
    .pl-vars > div { display: grid; gap: 4px; }
    .pl-vars small { font-size: .72rem; font-weight: 600; color: var(--texto-tenue); text-transform: uppercase; letter-spacing: .03em; }
    .pl-vars .chip.propio { border-color: var(--azul); color: var(--azul); }
    .pl-vars .chip.clave { background: var(--azul); border-color: var(--azul); color: #fff; }
    .pl-hoja { background: #fff; border: 1px solid var(--borde); border-radius: 4px; box-shadow: 0 6px 18px rgba(15, 22, 48, .08); padding: 1.6rem 1.7rem; font-family: Georgia, 'Times New Roman', serif; font-size: .8rem; line-height: 1.55; color: #1c2333; min-height: 420px; }
    :host ::ng-deep .pl-hoja :is(p, ul) { margin: 0 0 .7em; }
    :host ::ng-deep .pl-hoja ul { padding-left: 1.2em; }
    .pl-hoja .membrete { display: flex; justify-content: space-between; border-bottom: 2px solid var(--azul); padding-bottom: .5rem; margin-bottom: 1rem; font-family: var(--fuente, system-ui); font-size: .7rem; color: var(--texto-tenue); }
    .pl-hoja .membrete b { color: var(--azul); font-size: .78rem; }
    .pl-hoja .firma { margin-top: 1.6rem; padding-top: .4rem; border-top: 1px solid #c9cfdc; width: 55%; font-family: var(--fuente, system-ui); font-size: .7rem; color: var(--texto-tenue); }
    :host ::ng-deep .pl-hoja .v { background: #e8eefc; color: #1e3a8a; border-radius: 3px; padding: 0 3px; font-family: var(--fuente, system-ui); font-size: .92em; }
    :host ::ng-deep .pl-hoja .v.sis { background: #eef7ee; color: #1f6b33; }
    :host ::ng-deep .pl-hoja .v.mal { background: #fdecec; color: #b42318; text-decoration: wavy underline; }
    :host ::ng-deep .pl-hoja .v.cuerpo { display: block; padding: .7rem; margin: .2rem 0; border: 1.5px dashed #9db1e8; background: #f3f6fe; text-align: center; font-style: italic; }
    .pl-alerta { display: flex; gap: 8px; align-items: flex-start; font-size: .82rem; padding: .6rem .75rem; border-radius: var(--r-md); background: #fff7e6; color: #8a5a00; }
    .pl-alerta.error { background: #fdecec; color: #b42318; }
    .pl-alerta .fila-btn { margin-top: 4px; }
    .pl-opciones { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; }
    .pl-opcion { display: grid; grid-template-columns: auto 1fr; gap: 3px 12px; padding: .9rem 1rem; border: 1px solid var(--borde); border-radius: var(--r-lg); cursor: pointer; }
    .pl-opcion:has(input:checked) { border-color: var(--azul); background: var(--realce); }
    .pl-opcion input { grid-row: span 2; margin-top: 3px; width: 18px; height: 18px; accent-color: var(--azul); }
    .pl-opcion b { font-size: .88rem; }
    .pl-opcion small { color: var(--texto-tenue); font-size: .79rem; line-height: 1.4; }
    .pl-resumen { list-style: none; margin: 0; padding: 0; display: grid; gap: 8px; }
    .pl-resumen li { display: flex; gap: 10px; align-items: flex-start; font-size: .86rem; }
    .pl-resumen .ok { color: var(--ok, #1f7a3a); }
    .pl-resumen .no { color: #b7791f; }
    .pl-word { display: flex; gap: 14px; align-items: flex-start; border: 1px solid var(--borde); border-radius: var(--r-lg); padding: .9rem 1rem; }
    .pl-word .ic { flex: none; display: grid; place-items: center; width: 40px; height: 40px; border-radius: 10px; background: #e8f0fe; color: #1a56db; }
    .pl-word p { margin: 2px 0 8px; font-size: .82rem; color: var(--texto-suave); }
    .pl-oblig { display: flex; flex-wrap: wrap; gap: 6px 12px; align-items: center; padding: .6rem .8rem; border: 1px solid var(--borde); border-radius: var(--r-md); background: var(--fondo, #f7f8fb); font-size: .8rem; }
    .pl-oblig > b { font-size: .78rem; margin-right: 2px; }
    .pl-oblig-i { display: inline-flex; align-items: center; gap: 4px; color: #b42318; font-weight: 600; }
    .pl-oblig-i.ok { color: var(--ok, #1f7a3a); font-weight: 500; }
    .pl-oblig .btn { margin-left: auto; }
    .pl-fondo .ic { background: #fbf3e0; color: #9a7420; }
    .pl-fondo-act { display: flex; gap: 8px; align-items: center; font-size: .85rem; margin-bottom: .55rem; }
    .pl-fondo-act .ok { color: var(--ok, #1f7a3a); }
    .pl-margenes { display: flex; flex-wrap: wrap; gap: 8px 14px; align-items: center; margin-bottom: .7rem; }
    .pl-margenes label { display: inline-flex; align-items: center; gap: 6px; font-size: .78rem; color: var(--texto-suave); }
    .pl-margenes input { width: 74px; min-height: 32px; padding: .2rem .45rem; font-size: .82rem; }
    .pl-hoja.con-fondo { background: repeating-linear-gradient(135deg, #fff, #fff 14px, #fbf8ef 14px, #fbf8ef 28px); }
    .pl-hoja .membrete.fondo { border-bottom-color: #c9a84c; }
    .pl-hoja .membrete.fondo b { color: #9a7420; }
    .pl-pie { justify-content: space-between !important; align-items: center; }
    .pl-pie .der { display: flex; gap: 8px; flex-wrap: wrap; }
    @media (max-width: 960px) {
      .pl-dos, .pl-modos, .pl-opciones { grid-template-columns: 1fr; }
      .pl-panel { position: static; }
      .pl-pasos .t small { display: none; }
    }
    @media (max-width: 640px) {
      .dlg-pl { height: calc(100dvh - 20px); width: calc(100vw - 16px); }
      .pl-pasos { padding: .5rem .8rem; }
      .pl-pasos .t { display: none; }
      .pl-pasos button { justify-content: center; }
      .dlg-pl .dlg-cuerpo { padding: 1rem; }
      .pl-campo-fila { grid-template-columns: 1fr; }
    }
    .pl-modelo { border-color: var(--azul); background: var(--realce, #eef3ff); }
    .pl-reconocidos { list-style: none; margin: .5rem 0; padding: 0; display: grid; gap: 4px; font-size: .84rem; }
    .pl-reconocidos li { display: flex; align-items: baseline; gap: 6px; min-width: 0; }
    .pl-reconocidos li span { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Administración</div><h1>Plantillas de redacción</h1>
        <p>Modelos de oficios, memorandos y actas. Las variables entre llaves dobles se completan solas al redactar o al emitir.</p></div>
      <div class="fila-btn">
        <label class="btn" title="Suba un oficio que ya haya enviado: se conserva su membrete y su acomodo"><app-icono nombre="upload" [tam]="16" />Crear desde un oficio en Word
          <input type="file" accept=".docx" hidden (change)="desdeOficio($any($event.target))" /></label>
        <button class="btn sec" type="button" (click)="nueva()"><app-icono nombre="plus" [tam]="16" />Nueva plantilla</button>
      </div>
    </div>
    <section class="tarjeta">
      <div class="tabla-envoltura">
        <table class="tabla">
          <thead><tr><th>Plantilla</th><th>Tipo</th><th>Formato</th><th>Firma</th><th>Nivel sugerido</th><th>Estado</th><th class="ocultar-movil">Modificada</th></tr></thead>
          <tbody>
            @for (p of lista(); track p.id) {
              <tr class="fila-click" (click)="editar(p)">
                <td><div class="doc"><b><button type="button" class="enlace-fila" (click)="editar(p); $event.stopPropagation()">{{ p.nombre }}</button></b><small><span class="mono">{{ p.codigo }}</span>@if (p.descripcion) { · {{ p.descripcion }} }</small></div></td>
                <td>{{ tipo(p.tipoDocumental) }}@if (p.predeterminada) { <br /><small class="tenue">Predeterminada</small> }</td>
                <td>@if (p.soloCuerpo) { <span class="pastilla ok">Formulario</span> } @else if (p.word) { <span class="pastilla info">Word</span> } @else { <span class="pastilla">Texto</span> }
                  @if (p.soloCuerpo && p.campos?.length) { <br /><small class="tenue">{{ p.campos!.length }} dato(s)</small> }</td>
                <td>@if (p.soloCuerpo) { @if (p.requiereFirma) { <span class="pastilla info">Digital</span> } @else { <span class="pastilla">Sin firma</span> } } @else { <span class="tenue">—</span> }</td>
                <td><app-nivel [codigo]="p.nivelAccesoSugerido" /></td>
                <td>@if (p.activa) { <span class="pastilla ok">Activa</span> } @else { <span class="pastilla">Inactiva</span> }</td>
                <td class="ocultar-movil pequeno">{{ p.modificadoEn | fecha }}</td>
              </tr>
            } @empty { <tr><td colspan="7"><app-vacio icono="file-text" titulo="Sin plantillas" /></td></tr> }
          </tbody>
        </table>
      </div>
    </section>

    <dialog #dlg aria-labelledby="tit-pl" class="dlg-pl">
      @if (form(); as f) {
        <form (ngSubmit)="guardar()" novalidate>
          <div class="dlg-cab">
            <div><h2 id="tit-pl">{{ f.id ? 'Editar plantilla' : 'Nueva plantilla' }}@if (f.nombre.trim()) { <span class="tenue" style="font-weight:500"> · {{ f.nombre }}</span> }</h2>
              <p>Paso {{ indice() + 1 }} de {{ pasos.length }} · {{ pasos[indice()].sub }}</p></div>
            <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button>
          </div>

          <ol class="pl-pasos" aria-label="Pasos para crear la plantilla">
            @for (p of pasos; track p.id; let i = $index) {
              <li><button type="button" [attr.aria-current]="paso() === p.id ? 'step' : null" [class.hecho]="i < indice()"
                  [disabled]="!f.id && i > indice() + 1" (click)="irA(p.id)">
                <span class="n">@if (i < indice()) { <app-icono nombre="check" [tam]="14" /> } @else { {{ i + 1 }} }</span>
                <span class="t"><b>{{ p.titulo }}</b><small>{{ p.id === 'datos' && !f.soloCuerpo ? 'No aplica a texto libre' : p.sub }}</small></span>
              </button></li>
            }
          </ol>

          <div class="dlg-cuerpo">
            @switch (paso()) {
              @case ('base') {
                <section class="pl-sec">
                  <h3>Identificación</h3>
                  <div class="rejilla-campos">
                    <label class="campo"><span>Nombre de la plantilla <em>*</em></span>
                      <input name="nombre" maxlength="160" placeholder="Por ejemplo: Oficio de respuesta a solicitudes" [ngModel]="f.nombre" (ngModelChange)="cambiarNombre($event)" />
                      @if (errores()['nombre']) { <small class="error-campo">{{ errores()['nombre'] }}</small> }</label>
                    <label class="campo"><span>Tipo documental</span>
                      <select name="tipo" [ngModel]="f.tipoDocumental" (ngModelChange)="cambiarTipo($event)">
                        @for (t of tipos(); track t.codigo) { <option [value]="t.codigo">{{ t.nombre }}</option> }</select></label>
                  </div>
                  <label class="campo"><span>Para qué sirve <small class="tenue">(opcional, se muestra al elegir la plantilla)</small></span>
                    <input name="desc" maxlength="500" placeholder="Por ejemplo: Respuesta formal a solicitudes de información de otras instituciones" [ngModel]="f.descripcion" (ngModelChange)="campo('descripcion', $event)" /></label>
                  <div class="pl-opciones">
                    <label class="pl-opcion"><input type="checkbox" name="firma" [ngModel]="f.requiereFirma" (ngModelChange)="campo('requiereFirma', $event)" />
                      <b>Lleva firma digital</b><small>Los remitentes lo firman con su certificado (tarjeta o RÚBRICA) antes de enviarse.</small></label>
                    <label class="pl-opcion"><input type="checkbox" name="pred" [ngModel]="f.predeterminada" (ngModelChange)="campo('predeterminada', $event)" />
                      <b>Predeterminada para {{ tipo(f.tipoDocumental) }}</b><small>Se usa sola al elegir ese tipo documental.</small></label>
                  </div>
                  <details class="pequeno" [open]="!!errores()['codigo']">
                    <summary class="tenue" style="cursor:pointer">Más opciones (código, nivel de acceso, activa)</summary>
                    <div class="pl-codigo" style="margin-top:.5rem">
                      <span>Código interno:</span>
                      <input name="codigo" class="mono entrada" maxlength="40" aria-label="Código interno de la plantilla" [ngModel]="f.codigo" (ngModelChange)="cambiarCodigo($event)" />
                      <span>{{ f.codigoManual ? 'Escrito a mano.' : 'Se arma solo con el nombre.' }}</span>
                    </div>
                    @if (errores()['codigo']) { <small class="error-campo">{{ errores()['codigo'] }}</small> }
                    <div class="rejilla-campos" style="margin-top:.5rem">
                      <label class="campo"><span>Nivel de acceso sugerido</span>
                        <select name="nivel" [ngModel]="f.nivelAccesoSugerido" (ngModelChange)="campo('nivelAccesoSugerido', $event)">
                          @for (n of niveles(); track n.codigo) { <option [value]="n.codigo">{{ n.nombre }}</option> }</select></label>
                      <label class="interruptor-linea" style="align-self:end;padding-bottom:.55rem"><input type="checkbox" name="activa" [ngModel]="f.activa" (ngModelChange)="campo('activa', $event)" /> Activa (se ofrece al redactar)</label>
                    </div>
                  </details>
                </section>

                @if (!f.id) {
                  <section class="pl-sec">
                    <h3>Punto de partida</h3>
                    <p class="tenue">Empiece con un modelo y ajústelo; nada queda fijo.</p>
                    <div class="pl-partida">
                      <button class="chip" type="button" [attr.aria-pressed]="partida() === 'modelo'" (click)="usarModelo()"><app-icono nombre="sparkles" [tam]="13" />Modelo sugerido de {{ tipo(f.tipoDocumental) }}</button>
                      <button class="chip" type="button" [attr.aria-pressed]="partida() === 'blanco'" (click)="enBlanco()"><app-icono nombre="file-plus-2" [tam]="13" />En blanco</button>
                      <label class="chip" [attr.aria-pressed]="!!modeloPendiente()"><app-icono nombre="upload" [tam]="13" />Desde un oficio en Word
                        <input type="file" accept=".docx" hidden (change)="elegirModelo($any($event.target))" /></label>
                      @if (lista().length) {
                        <select name="copiar" class="entrada" style="width:auto;min-height:34px;padding:.3rem .6rem;font-size:.8rem" aria-label="Copiar de una plantilla existente" [ngModel]="''" (ngModelChange)="copiarDe($event)">
                          <option value="">Copiar de una plantilla existente…</option>
                          @for (p of lista(); track p.id) { <option [value]="p.id">{{ p.nombre }}</option> }
                        </select>
                      }
                    </div>
                    @if (partida() === 'copia') { <p class="pequeno tenue" style="margin:0">Se copiaron los datos y el texto. El documento de Word, si lo tiene, no se copia.</p> }
                    @if (modeloPendiente(); as mp) { <p class="pequeno" style="margin:0"><app-icono nombre="circle-check" [tam]="14" class="ok" /> <b>{{ mp.name }}</b>: se convierte en la plantilla al crearla, con su membrete y su acomodo.</p> }
                  </section>
                }
              }

              @case ('datos') {
                @if (!f.soloCuerpo) {
                  <div class="aviso-banda pequeno"><app-icono nombre="info" /><div>Las plantillas de <b>texto libre</b> no piden datos aparte: quien redacta edita el texto completo.
                    Si quiere pedir datos, vuelva al primer paso y elija <b>Formulario guiado</b>.</div></div>
                } @else {
                  <div class="pl-dos">
                    <div class="pl-col">
                      <section class="pl-sec">
                        <h3>Datos de {{ tipo(f.tipoDocumental) }}</h3>
                        <p class="tenue">Título, destinatarios y asunto se piden siempre. Los datos del tipo documental también: se llenan al redactar y quedan en la ficha para buscar.</p>
                        @if (camposTipo().length) {
                          <ul class="pl-del-tipo" aria-label="Datos que pide el tipo documental">
                            @for (c of camposTipo(); track c.id) {
                              <li><app-icono nombre="lock" [tam]="12" /><b>{{ c.etiqueta }}</b> <span class="mono tenue">{{ llave(c.clave) }}</span>
                                @if (c.obligatorio) { <span class="pastilla aviso">Obligatorio</span> }</li>
                            }
                          </ul>
                        } @else { <p class="pequeno tenue" style="margin:.2rem 0">{{ tipo(f.tipoDocumental) }} todavía no tiene datos propios.</p> }
                        <a class="btn fantasma chico" [routerLink]="['/tipos-documentales', f.tipoDocumental]" [queryParams]="{ pestana: 'datos' }" (click)="dlg.close()">
                          <app-icono nombre="list-checks" [tam]="14" />Configurar los datos del tipo</a>
                        <h3 style="margin-top:1rem">Datos extra de esta plantilla</h3>
                        <p class="tenue">Solo si esta plantilla necesita algo más que no aplica a todo {{ tipo(f.tipoDocumental) }}. No quedan para buscar.</p>
                      </section>
                      @for (c of f.campos; track $index; let i = $index) {
                        <div class="pl-campo">
                          <div class="pl-campo-cab">
                            <span class="num">{{ i + 1 }}</span>
                            <span class="mono" title="Variable para ubicarlo en el diseño">{{ llave(c.clave) }}</span>
                            <span class="acc">
                              <button class="btn fantasma chico" type="button" (click)="moverCampo(i, -1)" [disabled]="i === 0" aria-label="Subir el dato"><app-icono nombre="chevron-up" [tam]="14" /></button>
                              <button class="btn fantasma chico" type="button" (click)="moverCampo(i, 1)" [disabled]="i === f.campos.length - 1" aria-label="Bajar el dato"><app-icono nombre="chevron-down" [tam]="14" /></button>
                              <button class="btn fantasma chico" type="button" (click)="quitarCampo(i)" [attr.aria-label]="'Quitar el dato ' + c.etiqueta"><app-icono nombre="trash-2" [tam]="14" /></button>
                            </span>
                          </div>
                          <div class="pl-campo-fila">
                            <label class="campo"><span>Nombre del dato</span><input [name]="'ce' + i" maxlength="80" [ngModel]="c.etiqueta" (ngModelChange)="cambiarCampo(i, 'etiqueta', $event)" /></label>
                            <label class="campo"><span>Tipo de respuesta</span>
                              <select [name]="'ct' + i" [ngModel]="c.tipo" (ngModelChange)="cambiarCampo(i, 'tipo', $event)">
                                @for (t of tiposCampo; track t) { <option [value]="t">{{ nombreTipoCampo[t] }}</option> }</select></label>
                            <label class="interruptor-linea" style="padding-bottom:.55rem"><input type="checkbox" [name]="'co' + i" [ngModel]="c.obligatorio" (ngModelChange)="cambiarCampo(i, 'obligatorio', $event)" /> Obligatorio</label>
                          </div>
                          @if (c.tipo === 'Lista') {
                            <label class="campo"><span>Opciones (una por línea)</span>
                              <textarea [name]="'cl' + i" rows="3" [ngModel]="c.opcionesTexto" (ngModelChange)="cambiarCampo(i, 'opcionesTexto', $event)"></textarea></label>
                          }
                          <label class="campo"><span class="sr">Ayuda</span><input [name]="'ca' + i" maxlength="300" placeholder="Ayuda para quien redacta (opcional)" [ngModel]="c.ayuda ?? ''" (ngModelChange)="cambiarCampo(i, 'ayuda', $event)" /></label>
                          <details class="pequeno"><summary class="tenue" style="cursor:pointer">Variable avanzada</summary>
                            <label class="campo" style="margin-top:.4rem"><span>Variable</span><input [name]="'cc' + i" class="mono" maxlength="40" [ngModel]="c.clave" (ngModelChange)="cambiarCampo(i, 'clave', $event)" /></label>
                          </details>
                        </div>
                      } @empty {
                        <div class="pl-campo" style="text-align:center;color:var(--texto-tenue)"><span class="pequeno">Todavía no hay datos propios. Puede seguir sin ellos o agregar uno.</span></div>
                      }
                      <div class="fila-btn"><button class="btn sec chico" type="button" (click)="agregarCampo()" [disabled]="f.campos.length >= 30"><app-icono nombre="plus" [tam]="14" />Agregar dato</button></div>
                      @if (sugerencias().length) {
                        <div class="pl-sugerencias"><span>Agregar rápido:</span>
                          @for (s of sugerencias(); track s.clave) { <button class="chip" type="button" (click)="agregarSugerencia(s)"><app-icono nombre="plus" [tam]="12" />{{ s.etiqueta }}</button> }
                        </div>
                      }
                      @if (errores()['campos']) { <small class="error-campo">{{ errores()['campos'] }}</small> }
                    </div>
                    <aside class="pl-panel" aria-label="Así lo verá quien redacta">
                      <h4><app-icono nombre="eye" [tam]="14" />Así lo verá quien redacta</h4>
                      <div class="pl-simul">
                        <label class="fijo">Título <span class="ph">Título del documento</span></label>
                        <label class="fijo">Destinatarios <span class="ph">Unidades o personas</span></label>
                        <label class="fijo">Asunto <span class="ph">{{ f.asuntoSugerido || 'Asunto' }}</span></label>
                        @for (c of camposTipo(); track c.id) {
                          <label><span>{{ c.etiqueta }}@if (c.obligatorio) { <em> *</em> }</span><span class="ph">{{ c.ayuda || c.etiqueta }}</span></label>
                        }
                        @for (c of f.campos; track $index) {
                          <label><span>{{ c.etiqueta || 'Sin nombre' }}@if (c.obligatorio) { <em> *</em> }</span>
                            <span class="ph" [class.largo]="c.tipo === 'TextoLargo'">{{ ejemplo(c) }}</span>
                            @if (c.ayuda) { <small class="tenue" style="font-weight:400">{{ c.ayuda }}</small> }</label>
                        }
                        <label>Cuerpo <span class="ph cuerpo-ph">Aquí escribe el contenido, con negritas, viñetas y tablas</span></label>
                      </div>
                    </aside>
                  </div>
                }
              }

              @case ('diseno') {
                <div class="pl-word pl-modelo">
                  <span class="ic"><app-icono nombre="upload" [tam]="20" /></span>
                  <div style="flex:1;min-width:0">
                    <b>Oficio modelo en Word (lo más fácil)</b>
                    <p>Suba un oficio que ya haya enviado, tal como está en Word. <b>Se conserva todo</b>: membrete, logotipos, tablas, márgenes, letra y acomodo.
                      El sistema reconoce solo dónde van el número, la fecha, De, Para, Asunto, el texto y la firma, y los cambia por los datos de cada documento.</p>
                    @if (reconocidos(); as rs) {
                      <ul class="pl-reconocidos" aria-label="Lo que se reconoció en el oficio">
                        @for (r of rs; track $index) {
                          <li><app-icono [nombre]="r.variable ? 'circle-check' : 'circle'" [tam]="14" [class.ok]="!!r.variable" />
                            <b>{{ r.elemento }}</b>@if (r.original) { <span class="tenue"> · «{{ r.original }}»</span> }</li>
                        }
                      </ul>
                      @if (faltantesModelo().length) {
                        <div class="pl-alerta"><app-icono nombre="triangle-alert" [tam]="16" /><div>No se encontró: <b>{{ faltantesModelo().join(', ') }}</b>.
                          Si su oficio lo lleva, revise que tenga su etiqueta (por ejemplo «De:» o «Asunto:») o escríbalo en el Word con llaves dobles.</div></div>
                      }
                    }
                    <div class="fila-btn">
                      <label class="btn chico" [class.deshabilitado]="subiendoModelo()"><app-icono nombre="upload" [tam]="14" />{{ esWord(f.id) ? 'Subir otro oficio modelo' : 'Subir oficio modelo (.docx)' }}
                        <input type="file" accept=".docx" hidden [disabled]="subiendoModelo()" (change)="elegirModelo($any($event.target))" /></label>
                      @if (f.id && esWord(f.id)) { <button class="btn sec chico" type="button" (click)="verMuestra()"><app-icono nombre="eye" [tam]="14" />Ver cómo queda (PDF)</button> }
                      @if (modeloPendiente(); as mp) { <span class="pequeno tenue">{{ mp.name }} · se carga al crear la plantilla</span> }
                    </div>
                    @if (subiendoModelo()) { <p class="pequeno tenue" style="margin:.4rem 0 0">Leyendo el oficio y reconociendo sus partes…</p> }
                    @if (errores()['modelo']) { <small class="error-campo">{{ errores()['modelo'] }}</small> }
                  </div>
                </div>

                @if (esWord(f.id)) {
                <label class="campo"><span>Asunto sugerido <small class="tenue">(opcional)</small></span>
                  <input name="asunto" maxlength="500" placeholder="Se propone al redactar; quien redacta puede cambiarlo" [ngModel]="f.asuntoSugerido" (ngModelChange)="campo('asuntoSugerido', $event)" /></label>
                } @else {
                <div class="pl-dos">
                  <div class="pl-col">
                    <label class="campo"><span>Asunto sugerido <small class="tenue">(opcional)</small></span>
                      <input name="asunto" maxlength="500" placeholder="Se propone al redactar; quien redacta puede cambiarlo" [ngModel]="f.asuntoSugerido" (ngModelChange)="campo('asuntoSugerido', $event)" /></label>
                    <div>
                      <div class="campo" style="margin-bottom:.35rem"><span>{{ f.soloCuerpo ? 'Encabezado y cierre del documento' : 'Texto modelo' }} <em>*</em></span></div>
                      <div class="pl-barra" role="toolbar" aria-label="Formato">
                        <button class="btn fantasma chico" type="button" title="Negrita: **texto**" aria-label="Negrita" (click)="negrita()"><app-icono nombre="bold" [tam]="14" /></button>
                        <button class="btn fantasma chico" type="button" title="Viñeta: «- » al inicio de la línea" aria-label="Viñeta" (click)="vineta()"><app-icono nombre="list" [tam]="14" /></button>
                        <button class="btn fantasma chico" type="button" title="Nuevo párrafo (línea en blanco)" aria-label="Nuevo párrafo" (click)="parrafo()"><app-icono nombre="corner-down-left" [tam]="14" /></button>
                        <span class="sep"></span>
                        <span class="pequeno tenue">Haga clic en una variable para insertarla donde está el cursor.</span>
                      </div>
                      <textarea #txt name="cuerpo" aria-label="Cuerpo de la plantilla" rows="16" class="entrada pl-editor" maxlength="50000" spellcheck="true" [ngModel]="f.cuerpo" (ngModelChange)="campo('cuerpo', $event)"></textarea>
                      @if (errores()['cuerpo']) { <small class="error-campo">{{ errores()['cuerpo'] }}</small> }
                    </div>
                    @if (!esWord(f.id)) {
                      <div class="pl-oblig" aria-label="Elementos obligatorios del documento">
                        <b>Obligatorios:</b>
                        @for (o of obligatorios(); track o.nombre) {
                          <span class="pl-oblig-i" [class.ok]="o.ok"><app-icono [nombre]="o.ok ? 'circle-check' : 'circle-x'" [tam]="14" />{{ o.nombre }}</span>
                        }
                        @if (faltanObligatorios().length) { <button class="btn chico" type="button" (click)="agregarObligatorios()"><app-icono nombre="plus" [tam]="14" />Agregar los que faltan</button> }
                      </div>
                    }
                    @if (problemasDiseno(); as pr) {
                      @if (pr.faltaCuerpo) {
                        <div class="pl-alerta error" role="alert"><app-icono nombre="circle-alert" [tam]="16" /><div>Falta indicar dónde va el texto que escribe quien redacta.
                          <div class="fila-btn"><button class="btn chico" type="button" (click)="insertar(llave('cuerpo'))">Insertar {{ llave('cuerpo') }} aquí</button></div></div></div>
                      }
                      @if (pr.desconocidas.length) {
                        <div class="pl-alerta error" role="alert"><app-icono nombre="circle-alert" [tam]="16" /><div>Variables que el sistema no conoce: <b class="mono">{{ pr.desconocidas.join(', ') }}</b>. Corríjalas o agréguelas como dato.</div></div>
                      }
                      @if (pr.sinUbicar.length) {
                        <div class="pl-alerta"><app-icono nombre="triangle-alert" [tam]="16" /><div>Estos datos se piden pero no tienen lugar en el diseño: <b>{{ pr.sinUbicar.map(nombreCampo).join(', ') }}</b>. Si no los ubica, se agregan solos al inicio del cuerpo.
                          <div class="fila-btn"><button class="btn sec chico" type="button" (click)="ubicarFaltantes()">Agregarlos antes del cuerpo</button></div></div></div>
                      }
                    }
                    <div class="pl-vars" aria-label="Variables disponibles">
                      @if (f.soloCuerpo) {
                        <div><small>Lo que escribe quien redacta</small>
                          <div class="chips"><button type="button" class="chip clave" title="Donde va el cuerpo que escribe la persona" (click)="insertar(llave('cuerpo'))">{{ llave('cuerpo') }}</button></div></div>
                        @if (camposTipo().length) {
                          <div><small>Datos de {{ tipo(f.tipoDocumental) }}</small><div class="chips">
                            @for (c of camposTipo(); track c.id) { <button type="button" class="chip propio" [title]="c.etiqueta" (click)="insertar(llave(c.clave))">{{ c.etiqueta }}</button> }</div></div>
                        }
                        @if (f.campos.length) {
                          <div><small>Datos de esta plantilla</small><div class="chips">
                            @for (c of f.campos; track c.clave) { <button type="button" class="chip propio" [title]="c.etiqueta" (click)="insertar(llave(c.clave))">{{ c.etiqueta || c.clave }}</button> }</div></div>
                        }
                      }
                      @for (g of gruposVar(); track g.titulo) {
                        <div><small>{{ g.titulo }}</small><div class="chips">
                          @for (v of g.vars; track v.nombre) { <button type="button" class="chip" [title]="llave(v.nombre) + ' · ' + v.descripcion" (click)="insertar(llave(v.nombre))">{{ v.descripcion }}</button> }</div></div>
                      }
                    </div>
                    <p class="pequeno tenue" style="margin:0">Una línea como «**Referencia:** {{ llave('referencia') }}» se quita sola si el dato queda vacío.</p>
                  </div>
                  <aside class="pl-panel" aria-label="Vista previa">
                    <h4><app-icono nombre="eye" [tam]="14" />Vista previa</h4>
                    <div class="pl-hoja" [class.con-fondo]="!!fondoActual()">
                      @if (fondoActual(); as fn) { <div class="membrete fondo"><b>Hoja membretada</b><span>{{ fn }} · detrás del texto</span></div> }
                      @else if (!esWord(f.id)) { <div class="membrete"><b>Membrete institucional</b><span>{{ tipo(f.tipoDocumental) }} · N.º al emitir</span></div> }
                      <div [innerHTML]="vistaPrevia()"></div>
                      <div class="firma">Firma de quien emite</div>
                    </div>
                    <p class="pequeno tenue" style="margin:0"><span class="pastilla info" style="font-size:.68rem">azul</span> datos de la plantilla ·
                      <span class="pastilla ok" style="font-size:.68rem">verde</span> se completan solos</p>
                    @if (f.id) { <button class="btn sec chico" type="button" (click)="verMuestra()"><app-icono nombre="eye" [tam]="14" />Ver muestra en PDF</button> }
                  </aside>
                </div>
                }

                @if (!esWord(f.id)) {
                <div class="pl-word pl-fondo">
                  <span class="ic"><app-icono nombre="file-text" [tam]="20" /></span>
                  <div style="flex:1;min-width:0">
                    <b>Fondo del documento (hoja membretada)</b>
                    <p>Suba <b>cualquier archivo que ya tenga el membrete</b>: un oficio anterior en Word, la hoja en blanco en PDF o una imagen (PNG o JPG) de la hoja.
                      Del Word se toman solo el encabezado, el pie, los logotipos y la marca de agua: <b>el texto que traiga se quita</b>. El membrete va detrás del texto en cada
                      página (si la primera página es distinta, las demás hojas llevan el suyo) y los márgenes del Word marcan dónde va el texto.</p>
                    @if (fondoActual(); as fn) {
                      <div class="pl-fondo-act"><app-icono nombre="circle-check" [tam]="16" class="ok" /><span><b>{{ fn }}</b>@if (fondoPendiente()) { · se cargará al crear la plantilla }</span></div>
                      @if (f.margenesFondo; as m) {
                        <div class="pl-margenes">
                          <span class="pequeno tenue">Área del texto, en cm:</span>
                          <label>Arriba <input type="number" step="0.1" min="0" max="12" class="entrada" name="mSup" [ngModel]="m.superior" (ngModelChange)="margen('superior', $event)" /></label>
                          <label>Abajo <input type="number" step="0.1" min="0" max="12" class="entrada" name="mInf" [ngModel]="m.inferior" (ngModelChange)="margen('inferior', $event)" /></label>
                          <label>Izquierda <input type="number" step="0.1" min="0" max="12" class="entrada" name="mIzq" [ngModel]="m.izquierdo" (ngModelChange)="margen('izquierdo', $event)" /></label>
                          <label>Derecha <input type="number" step="0.1" min="0" max="12" class="entrada" name="mDer" [ngModel]="m.derecho" (ngModelChange)="margen('derecho', $event)" /></label>
                        </div>
                      }
                      <div class="fila-btn">
                        @if (f.id && !fondoPendiente()) {
                          <button class="btn chico" type="button" (click)="verMuestra()"><app-icono nombre="eye" [tam]="14" />Ver muestra con el texto</button>
                          <button class="btn sec chico" type="button" (click)="verFondo(f.id)"><app-icono nombre="file-text" [tam]="14" />Ver el fondo</button>
                        }
                        <label class="btn sec chico"><app-icono nombre="upload" [tam]="14" />Reemplazar
                          <input type="file" accept=".docx,.pdf,.png,.jpg,.jpeg" hidden (change)="elegirFondo($any($event.target))" /></label>
                        <button class="btn fantasma chico" type="button" (click)="quitarFondo()">Quitar el fondo</button>
                      </div>
                    } @else {
                      <div class="fila-btn">
                        <label class="btn chico" [class.deshabilitado]="subiendoFondo()"><app-icono nombre="upload" [tam]="14" />Subir archivo con el membrete
                          <input type="file" accept=".docx,.pdf,.png,.jpg,.jpeg" hidden [disabled]="subiendoFondo()" (change)="elegirFondo($any($event.target))" /></label>
                        <span class="pequeno tenue">Sin fondo, el documento lleva el membrete del sistema.</span>
                      </div>
                    }
                    @if (subiendoFondo()) { <p class="pequeno tenue" style="margin:.4rem 0 0">Tomando el membrete del archivo…</p> }
                    @if (errores()['fondo']) { <small class="error-campo">{{ errores()['fondo'] }}</small> }
                    @if (errores()['margenesFondo']) { <small class="error-campo">{{ errores()['margenesFondo'] }}</small> }
                  </div>
                </div>
                }

                <div class="pl-word">
                  <span class="ic"><app-icono nombre="file-text" [tam]="20" /></span>
                  <div style="flex:1;min-width:0">
                    <b>Documento de Word (opcional)</b>
                    @if (f.id && esWord(f.id)) {
                      <p>Los borradores nuevos parten de este documento de Word, con su membrete, estilos y acomodo. Si quiere retocarlo, edítelo en el navegador o descárguelo y vuelva a subirlo.</p>
                      <div class="fila-btn">
                        @if (oficina.disponible()) { <button class="btn chico" type="button" (click)="abrirEditor(f.id)"><app-icono nombre="pen-line" [tam]="14" />Editar en el navegador</button> }
                        <button class="btn sec chico" type="button" (click)="descargar(f.id, f.nombre)"><app-icono nombre="download" [tam]="14" />Descargar .docx</button>
                        <label class="btn sec chico"><app-icono nombre="upload" [tam]="14" />Reemplazar .docx
                          <input type="file" accept=".docx" hidden (change)="subir(f.id, $any($event.target))" /></label>
                        <button class="btn fantasma chico" type="button" (click)="quitarWord(f.id)">Volver a texto</button>
                      </div>
                    } @else {
                      <p>¿Necesita logotipo, encabezado, pie, tablas o estilos propios? Diséñela en Word con las mismas variables entre llaves dobles,
                        y {{ llave('bloque_firma') }} donde va la firma.@if (f.soloCuerpo) { Ponga {{ llave('cuerpo') }} solo en un párrafo, con la fuente que debe tener el texto. }</p>
                      <div class="fila-btn">
                        @if (f.id) {
                          @if (oficina.disponible()) { <button class="btn chico" type="button" (click)="disenar(f.id)"><app-icono nombre="pen-line" [tam]="14" />Diseñar en el navegador</button> }
                          <label class="btn sec chico"><app-icono nombre="upload" [tam]="14" />Subir .docx desde Word
                            <input type="file" accept=".docx" hidden (change)="subir(f.id, $any($event.target))" /></label>
                        } @else {
                          @if (oficina.disponible()) { <button class="btn sec chico" type="button" (click)="guardarYDisenar()"><app-icono nombre="pen-line" [tam]="14" />Guardar y diseñar en Word</button> }
                          <span class="pequeno tenue">También puede subir un .docx después de guardar.</span>
                        }
                      </div>
                    }
                    @if (errores()['archivo']) { <small class="error-campo">{{ errores()['archivo'] }}</small> }
                  </div>
                </div>
              }

            }
            @if (errores()['general']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] }}</div></div> }
          </div>

          <div class="dlg-pie pl-pie">
            <button class="btn fantasma" type="button" (click)="dlg.close()">Cancelar</button>
            <div class="der">
              @if (indice() > 0) { <button class="btn sec" type="button" (click)="anterior()"><app-icono nombre="arrow-left" [tam]="16" />Atrás</button> }
              @if (indice() < pasos.length - 1) {
                <button class="btn sec" type="submit"><app-icono nombre="save" [tam]="16" />{{ f.id ? 'Guardar' : 'Crear ya' }}</button>
                <button class="btn" type="button" (click)="siguiente()">Siguiente<app-icono nombre="arrow-right" [tam]="16" /></button>
              } @else {
                <button class="btn" type="submit"><app-icono nombre="save" [tam]="16" />{{ f.id ? 'Guardar cambios' : 'Crear plantilla' }}</button>
              }
            </div>
          </div>
        </form>
      }
    </dialog>

    <dialog #dlgWord aria-label="Editor de la plantilla" class="dlg-editor" (close)="editorPlantilla.set(null)">
      @if (editorPlantilla(); as id) {
        <app-editor-oficina [url]="'/api/plantillas/' + id + '/word/editor'">
          <button class="btn chico" type="button" (click)="dlgWord.close()"><app-icono nombre="check" [tam]="14" />Listo</button>
        </app-editor-oficina>
      }
    </dialog>
  `,
})
export class Plantillas {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly catalogos = inject(CatalogosService);
  protected readonly dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  protected readonly dlgWord = viewChild.required<ElementRef<HTMLDialogElement>>('dlgWord');
  private readonly txt = viewChild<ElementRef<HTMLTextAreaElement>>('txt');
  protected readonly oficina = inject(OficinaService);
  protected readonly editorPlantilla = signal<string | null>(null);
  protected readonly lista = signal<Plantilla[]>([]);
  protected readonly form = signal<Form | null>(null);
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  /** Datos propios del tipo documental de la plantilla: se piden siempre al redactar, antes de los de la plantilla. */
  protected readonly camposTipo = signal<CampoTipoDocumental[]>([]);
  private readonly metadatos = inject(MetadatosService);
  private readonly tipoForm = computed(() => this.form()?.tipoDocumental ?? null);
  protected readonly niveles = signal<ElementoCatalogo[]>([]);
  protected readonly variables = signal<VariablePlantilla[]>([]);
  protected readonly pasos = PASOS;
  protected readonly paso = signal<Paso>('base');
  protected readonly indice = computed(() => PASOS.findIndex((p) => p.id === this.paso()));
  protected readonly partida = signal<'modelo' | 'blanco' | 'copia' | null>(null);
  /** Oficio modelo elegido para una plantilla nueva: se convierte al crearla. */
  protected readonly modeloPendiente = signal<File | null>(null);
  protected readonly subiendoModelo = signal(false);
  /** Lo que se reconoció en el último oficio modelo subido. */
  protected readonly reconocidos = signal<ElementoModelo[] | null>(null);
  protected readonly faltantesModelo = computed(() => {
    const rs = this.reconocidos();
    if (!rs) return [];
    const hay = new Set(rs.map((r) => r.variable));
    return ESPERADOS_MODELO.filter((e) => !hay.has(e.variable)).map((e) => e.nombre);
  });
  /** Fondo elegido para una plantilla nueva: se sube al crearla. */
  protected readonly fondoPendiente = signal<File | null>(null);
  protected readonly subiendoFondo = signal(false);
  protected readonly fondoActual = computed(() => {
    const f = this.form();
    if (!f) return null;
    const pendiente = this.fondoPendiente();
    if (pendiente) return pendiente.name;
    const p = f.id ? this.lista().find((x) => x.id === f.id) : null;
    return p?.fondo ? p.fondoNombre || 'Fondo' : null;
  });
  protected readonly obligatorios = computed(() => {
    const f = this.form();
    if (!f) return [];
    const usadas = this.usadasEn(f.cuerpo);
    // Una minuta no tiene destinatario: la reciben los participantes.
    return OBLIGATORIOS.filter((o) => !(f.tipoDocumental === 'MIN' && o.nombre === 'Destinatario')).map((o) => ({ nombre: o.nombre, ok: o.vars.some((v) => usadas.has(v)) }));
  });
  protected readonly faltanObligatorios = computed(() => this.obligatorios().filter((o) => !o.ok).map((o) => o.nombre));
  /** Variables del sistema que un dato propio no puede ocupar. */
  private readonly reservadas = computed(() => ['cuerpo', 'bloque_firma', ...this.variables().map((v) => v.nombre)]);
  protected readonly tiposCampo: TipoCampo[] = ['Texto', 'TextoLargo', 'Fecha', 'Numero', 'Lista'];
  protected readonly nombreTipoCampo = NOMBRE_TIPO_CAMPO;

  protected readonly gruposVar = computed(() => {
    const todas = this.variables();
    const usadas = new Set(GRUPOS_VAR.flatMap((g) => g.nombres));
    const grupos = GRUPOS_VAR.map((g) => ({ titulo: g.titulo, vars: g.nombres.map((n) => todas.find((v) => v.nombre === n)).filter((v): v is VariablePlantilla => !!v) }));
    // «numero» repite a «consecutivo»; cualquier otra variable nueva del servidor cae en «Otras».
    // Los bloques de la minuta solo se ofrecen en plantillas de minuta.
    const minuta = todas.filter((v) => v.nombre.startsWith('minuta_'));
    if (this.form()?.tipoDocumental === 'MIN' && minuta.length) grupos.push({ titulo: 'Minuta de reunión (se llenan al pasar la propuesta)', vars: minuta });
    const otras = todas.filter((v) => !usadas.has(v.nombre) && v.nombre !== 'numero' && !v.nombre.startsWith('minuta_'));
    if (otras.length) grupos.push({ titulo: 'Otras', vars: otras });
    return grupos.filter((g) => g.vars.length);
  });

  protected readonly sugerencias = computed(() => {
    const f = this.form();
    if (!f) return [];
    const usadas = new Set([...f.campos.map((c) => c.clave), ...this.camposTipo().map((c) => c.clave)]);
    const etiquetas = new Set(f.campos.map((c) => c.etiqueta.trim().toLowerCase()));
    return SUGERENCIAS.filter((s) => !usadas.has(s.clave) && !etiquetas.has(s.etiqueta.toLowerCase()));
  });

  /** Lo que hay que corregir o completar en el diseño. */
  protected readonly problemasDiseno = computed(() => {
    const f = this.form();
    if (!f) return null;
    const usadas = this.usadasEn(f.cuerpo);
    const delTipo = f.soloCuerpo ? this.camposTipo().map((c) => c.clave) : [];
    const conocidas = new Set([...this.reservadas(), ...delTipo, ...(f.soloCuerpo ? f.campos.map((c) => c.clave) : [])]);
    return {
      faltaCuerpo: f.soloCuerpo && !usadas.has('cuerpo'),
      desconocidas: [...usadas].filter((v) => !conocidas.has(v)).map((v) => this.llave(v)),
      // Los del tipo primero: si no se ubican, el sistema los pone solos al inicio del cuerpo.
      sinUbicar: f.soloCuerpo ? [...new Set([...delTipo, ...f.campos.map((c) => c.clave)])].filter((c) => !usadas.has(c)) : [],
    };
  });

  protected readonly vistaPrevia = computed(() => {
    const f = this.form();
    if (!f) return '';
    const sistema = new Map(this.variables().map((v) => [v.nombre, v.descripcion]));
    const propios = new Map(f.soloCuerpo ? [...this.camposTipo().map((c) => [c.clave, c.etiqueta] as [string, string]), ...f.campos.map((c) => [c.clave, c.etiqueta || c.clave] as [string, string])] : []);
    const enLinea = (t: string) => escapar(t)
      .replace(/\*\*(.+?)\*\*/g, '<strong>$1</strong>')
      .replace(VARIABLE, (_m, n: string) => {
        const v = n.toLowerCase();
        if (v === 'cuerpo') return f.soloCuerpo ? '<span class="v cuerpo">Aquí va el texto que escribe quien redacta</span>' : '<span class="v mal">cuerpo</span>';
        if (v === 'bloque_firma') return '<span class="v sis">Firma</span>';
        if (propios.has(v)) return `<span class="v">${escapar(propios.get(v)!)}</span>`;
        if (sistema.has(v)) return `<span class="v sis">${escapar(sistema.get(v)!)}</span>`;
        return `<span class="v mal">${escapar(n)}</span>`;
      });
    const bloques = f.cuerpo.replace(/\r/g, '').split(/\n\s*\n/).map((b) => b.trim()).filter(Boolean);
    if (!bloques.length) return '<p style="color:#8a93a6">El documento está vacío.</p>';
    return bloques.map((b) => {
      const lineas = b.split('\n');
      if (lineas.every((l) => /^\s*[-*] /.test(l))) return '<ul>' + lineas.map((l) => `<li>${enLinea(l.replace(/^\s*[-*] /, ''))}</li>`).join('') + '</ul>';
      return `<p>${lineas.map(enLinea).join('<br>')}</p>`;
    }).join('');
  });

  protected readonly resumen = computed(() => {
    const f = this.form();
    if (!f) return [];
    const pr = this.problemasDiseno()!;
    const r: { ok: boolean; texto: string; paso?: Paso }[] = [
      { ok: !!f.nombre.trim() && !!f.codigo.trim(), texto: f.nombre.trim() ? `«${f.nombre.trim()}» (${f.codigo || 'sin código'}) para ${this.tipo(f.tipoDocumental)}` : 'Falta el nombre de la plantilla', paso: 'base' },
      { ok: true, texto: f.soloCuerpo ? 'Formulario guiado: quien redacta llena los datos y escribe el cuerpo' : 'Texto libre: quien redacta edita el texto modelo completo' },
    ];
    if (f.soloCuerpo) {
      const sinNombre = f.campos.some((c) => !c.etiqueta.trim());
      r.push({ ok: !sinNombre, texto: sinNombre ? 'Hay datos sin nombre' : f.campos.length ? `${f.campos.length} dato(s) propio(s): ${f.campos.map((c) => c.etiqueta).join(', ')}` : 'Sin datos propios (solo título, destinatarios y asunto)', paso: 'datos' });
    }
    const disenoOk = !!f.cuerpo.trim() && !pr.faltaCuerpo && !pr.desconocidas.length;
    r.push({ ok: disenoOk && !pr.sinUbicar.length, texto: !f.cuerpo.trim() ? 'El diseño está vacío' : !disenoOk ? 'El diseño tiene variables por corregir' : pr.sinUbicar.length ? 'Hay datos que no aparecen en el documento' : 'Diseño completo', paso: 'diseno' });
    if (f.soloCuerpo) r.push({ ok: true, texto: f.requiereFirma ? 'Se firma con firma digital' : 'Se emite sin firma digital' });
    if (!this.esWord(f.id)) {
      const faltan = this.faltanObligatorios();
      r.push({ ok: !faltan.length, texto: faltan.length ? `Faltan elementos obligatorios: ${faltan.join(', ')}` : (this.form()?.tipoDocumental === 'MIN' ? 'Lleva consecutivo, fecha, remitente y asunto' : 'Lleva consecutivo, fecha, remitente, destinatario y asunto'), paso: 'diseno' });
    }
    const fondo = this.fondoActual();
    r.push({ ok: true, texto: fondo ? `Fondo «${fondo}» detrás del texto` : 'Sin fondo: lleva el membrete del sistema' });
    r.push({ ok: true, texto: f.activa ? 'Se ofrecerá al redactar' : 'Quedará inactiva' });
    return r;
  });

  constructor() {
    effect(() => {
      const t = this.tipoForm();
      if (!t) { this.camposTipo.set([]); return; }
      void this.metadatos.campos(t).then((l) => { if (this.tipoForm() === t) this.camposTipo.set(l.filter((c) => c.activo)); });
    });
    void this.catalogos.lista('tipo_documental').then((l) => this.tipos.set(l));
    void this.catalogos.lista('nivel_acceso').then((l) => this.niveles.set(l));
    void firstValueFrom(this.http.get<VariablePlantilla[]>('/api/plantillas/variables')).then((l) => this.variables.set(l));
    // Desde la ficha del tipo documental: ?editar=<id> abre esa plantilla; ?nueva=<tipo> abre una nueva de ese tipo.
    const q = inject(ActivatedRoute).snapshot.queryParamMap;
    void this.cargar().then(() => {
      const editar = q.get('editar'), nueva = q.get('nueva');
      const p = editar ? this.lista().find((x) => x.id === editar) : null;
      if (p) this.editar(p);
      else if (nueva) { this.nueva(); this.cambiarTipo(nueva); }
    });
    void this.oficina.estado();
  }

  protected esWord = (id: string | null) => !!id && !!this.lista().find((p) => p.id === id)?.word;
  protected nombreCampo = (clave: string) => this.camposTipo().find((c) => c.clave === clave)?.etiqueta || this.form()?.campos.find((c) => c.clave === clave)?.etiqueta || clave;

  protected ejemplo(c: CampoForm): string {
    switch (c.tipo) {
      case 'Fecha': return 'dd/mm/aaaa';
      case 'Numero': return '0';
      case 'Lista': return (c.opcionesTexto.split('\n').map((o) => o.trim()).filter(Boolean).join(' · ')) || 'Elija una opción';
      case 'TextoLargo': return 'Texto de varias líneas';
      default: return 'Texto';
    }
  }

  private usadasEn(texto: string): Set<string> {
    return new Set([...texto.matchAll(VARIABLE)].map((m) => m[1].toLowerCase()));
  }

  // ---------- Pasos ----------

  protected irA(p: Paso): void {
    const destino = PASOS.findIndex((x) => x.id === p);
    // Hacia adelante solo si los pasos intermedios están bien.
    for (let i = this.indice(); i < destino; i++) if (!this.validarPaso(PASOS[i].id)) return;
    this.paso.set(p);
  }

  protected siguiente(): void {
    if (!this.validarPaso(this.paso())) return;
    const f = this.form()!;
    let i = this.indice() + 1;
    if (PASOS[i]?.id === 'datos' && !f.soloCuerpo) i++;
    this.paso.set(PASOS[Math.min(i, PASOS.length - 1)].id);
  }

  protected anterior(): void {
    const f = this.form()!;
    let i = this.indice() - 1;
    if (PASOS[i]?.id === 'datos' && !f.soloCuerpo) i--;
    this.paso.set(PASOS[Math.max(i, 0)].id);
  }

  private validarPaso(p: Paso): boolean {
    const f = this.form();
    if (!f) return false;
    const e: Record<string, string> = {};
    if (p === 'base') {
      if (!f.nombre.trim()) e['nombre'] = 'Escriba el nombre de la plantilla.';
      if (!f.codigo.trim()) e['codigo'] = 'Falta el código interno.';
      else if (!/^[A-Za-z0-9_-]+$/.test(f.codigo)) e['codigo'] = 'El código solo admite letras sin tildes, números, guion y guion bajo.';
    }
    if (p === 'datos' && f.soloCuerpo) {
      if (f.campos.some((c) => !c.etiqueta.trim())) e['campos'] = 'Cada dato necesita un nombre.';
      else if (f.campos.some((c) => c.tipo === 'Lista' && !c.opcionesTexto.trim())) e['campos'] = 'Las listas necesitan al menos una opción.';
    }
    if (p === 'diseno') {
      const pr = this.problemasDiseno()!;
      if (!f.cuerpo.trim()) e['cuerpo'] = 'Escriba el texto del documento.';
      else if (pr.faltaCuerpo || pr.desconocidas.length) e['cuerpo'] = 'Corrija lo señalado antes de seguir.';
      else if (!this.esWord(f.id) && this.faltanObligatorios().length) e['cuerpo'] = `Faltan elementos obligatorios: ${this.faltanObligatorios().join(', ')}.`;
    }
    this.errores.set(e);
    return !Object.keys(e).length;
  }

  // ---------- Paso 1 ----------

  protected cambiarNombre(v: string): void {
    this.form.update((f) => (f ? { ...f, nombre: v, codigo: f.codigoManual ? f.codigo : codigoDe(v) } : f));
    if (this.errores()['nombre']) this.errores.update((e) => ({ ...e, nombre: '', codigo: '' }));
  }

  /** Con el modelo sugerido elegido, cambiar el tipo trae el modelo del nuevo tipo. */
  protected cambiarTipo(v: string): void {
    this.campo('tipoDocumental', v);
    if (this.partida() === 'modelo') this.usarModelo();
  }

  protected cambiarCodigo(v: string): void {
    const codigo = String(v).toUpperCase().replace(/\s+/g, '_');
    this.form.update((f) => (f ? { ...f, codigo, codigoManual: codigo !== '' } : f));
  }

  /** Al pasar a formulario, el diseño trae los datos y el lugar del cuerpo. */
  protected modoFormulario(v: boolean): void {
    this.form.update((f) => {
      if (!f) return f;
      let cuerpo = f.cuerpo;
      if (v && !cuerpo.includes(this.llave('cuerpo'))) cuerpo = cuerpo.trim() ? cuerpo.trimEnd() + '\n\n' + this.llave('cuerpo') : this.cuerpoBase(f.campos);
      if (!v) cuerpo = cuerpo.replace(/\{\{\s*cuerpo\s*\}\}/g, '[Desarrolle aquí el contenido.]');
      return { ...f, soloCuerpo: v, cuerpo };
    });
  }

  protected usarModelo(): void {
    const f = this.form();
    if (!f) return;
    const m = MODELOS[f.tipoDocumental] ?? MODELO_GENERICO;
    const campos = f.soloCuerpo ? m.campos.map((c) => this.aCampoForm(c)) : [];
    let cuerpo = m.cuerpo;
    if (!f.soloCuerpo) {
      cuerpo = cuerpo.replace('{{cuerpo}}', '[Desarrolle aquí el contenido.]');
      // Sin datos propios, las líneas con sus variables no tienen de dónde llenarse.
      for (const c of m.campos) cuerpo = cuerpo.split('\n').filter((l) => !l.includes(`{{${c.clave}}}`)).join('\n');
      cuerpo = cuerpo.replace(/\n{3,}/g, '\n\n');
    }
    this.form.set({ ...f, campos, cuerpo, asuntoSugerido: m.asunto ?? f.asuntoSugerido });
    this.partida.set('modelo');
  }

  protected enBlanco(): void {
    this.form.update((f) => (f ? { ...f, campos: [], cuerpo: f.soloCuerpo ? this.llave('cuerpo') : '' } : f));
    this.partida.set('blanco');
  }

  protected copiarDe(id: string): void {
    const p = this.lista().find((x) => x.id === id);
    const f = this.form();
    if (!p || !f) return;
    const nombre = f.nombre.trim() || `Copia de ${p.nombre}`;
    this.form.set({
      ...f, nombre, codigo: f.codigoManual ? f.codigo : codigoDe(nombre), descripcion: f.descripcion || (p.descripcion ?? ''), tipoDocumental: p.tipoDocumental,
      nivelAccesoSugerido: p.nivelAccesoSugerido, asuntoSugerido: p.asuntoSugerido ?? '', cuerpo: p.cuerpo, soloCuerpo: !!p.soloCuerpo, requiereFirma: p.requiereFirma ?? true,
      campos: (p.campos ?? []).map((c) => this.aCampoForm(c)),
    });
    this.partida.set('copia');
  }

  private cuerpoBase(campos: CampoPlantilla[]): string {
    return campos.map((c) => `**${c.etiqueta}:** ${this.llave(c.clave)}\n\n`).join('') + this.llave('cuerpo');
  }

  // ---------- Paso 2 ----------

  private aCampoForm(c: CampoPlantilla): CampoForm {
    return { ...c, ayuda: c.ayuda ?? null, opciones: c.opciones ?? null, opcionesTexto: (c.opciones ?? []).join('\n'), claveManual: c.clave !== claveDe(c.etiqueta) };
  }

  protected agregarCampo(): void {
    this.form.update((f) => {
      if (!f) return f;
      const usadas = new Set(f.campos.map((c) => c.clave));
      const n = f.campos.length + 1;
      return { ...f, campos: [...f.campos, { clave: claveLibre(`dato_${SUFIJOS[n - 1] ?? 'x'}`, usadas, this.reservadas()), etiqueta: '', tipo: 'Texto', obligatorio: false, ayuda: null, opciones: null, opcionesTexto: '' }] };
    });
    // Lleva el foco al nombre del nuevo dato.
    setTimeout(() => {
      const ins = this.dlg().nativeElement.querySelectorAll<HTMLInputElement>('.pl-campo input[name^="ce"]');
      ins[ins.length - 1]?.focus();
    });
  }

  protected agregarSugerencia(s: CampoPlantilla): void {
    this.form.update((f) => {
      if (!f || f.campos.length >= 30) return f;
      const clave = claveLibre(s.clave, new Set(f.campos.map((c) => c.clave)), this.reservadas());
      return { ...f, campos: [...f.campos, this.aCampoForm({ ...s, clave })] };
    });
  }

  protected cambiarCampo<K extends keyof CampoForm>(i: number, k: K, v: CampoForm[K]): void {
    this.form.update((f) => {
      if (!f) return f;
      let cuerpo = f.cuerpo;
      const campos = f.campos.map((c, j) => {
        if (j !== i) return c;
        const nuevo = { ...c, [k]: v };
        // La variable sigue al nombre mientras no se haya cambiado a mano.
        if (k === 'etiqueta' && !c.claveManual)
          nuevo.clave = claveLibre(claveDe(String(v)), new Set(f.campos.filter((_, x) => x !== i).map((o) => o.clave)), this.reservadas());
        if (k === 'clave') { nuevo.clave = String(v).toLowerCase().replace(/[^a-z_]/g, ''); nuevo.claveManual = true; }
        // Si la variable cambia, el diseño la sigue.
        if (nuevo.clave !== c.clave && nuevo.clave) cuerpo = cuerpo.replace(new RegExp(`\\{\\{\\s*${c.clave}\\s*\\}\\}`, 'gi'), this.llave(nuevo.clave));
        return nuevo;
      });
      return { ...f, campos, cuerpo };
    });
    if (this.errores()['campos']) this.errores.update((e) => ({ ...e, campos: '' }));
  }

  protected moverCampo(i: number, d: number): void {
    this.form.update((f) => {
      if (!f) return f;
      const campos = [...f.campos];
      [campos[i], campos[i + d]] = [campos[i + d], campos[i]];
      return { ...f, campos };
    });
  }

  protected quitarCampo(i: number): void {
    this.form.update((f) => {
      if (!f) return f;
      const quitado = f.campos[i];
      // Se quita también la línea del diseño que solo mostraba ese dato.
      const cuerpo = f.cuerpo.split('\n').filter((l) => !(new RegExp(`\\{\\{\\s*${quitado.clave}\\s*\\}\\}`, 'i').test(l) && l.replace(VARIABLE, '').replace(/[*:\s]/g, '').length <= quitado.etiqueta.replace(/\s/g, '').length + 2)).join('\n').replace(/\n{3,}/g, '\n\n');
      return { ...f, campos: f.campos.filter((_, j) => j !== i), cuerpo };
    });
  }

  // ---------- Paso 3 ----------

  /** Inserta en la posición del cursor (o al final si el editor no tiene foco). */
  protected insertar(texto: string, envolver?: [string, string]): void {
    const f = this.form();
    if (!f) return;
    const ta = this.txt()?.nativeElement;
    const ini = ta ? ta.selectionStart : f.cuerpo.length;
    const fin = ta ? ta.selectionEnd : f.cuerpo.length;
    const sel = f.cuerpo.slice(ini, fin);
    const nuevo = envolver ? envolver[0] + (sel || texto) + envolver[1] : texto;
    this.campo('cuerpo', f.cuerpo.slice(0, ini) + nuevo + f.cuerpo.slice(fin));
    if (ta) setTimeout(() => {
      ta.focus();
      const pos = envolver && !sel ? ini + envolver[0].length : ini + nuevo.length;
      ta.setSelectionRange(envolver && !sel ? pos : pos, envolver && !sel ? pos + texto.length : pos);
    });
  }

  protected parrafo(): void { this.insertar(String.fromCharCode(10, 10)); }

  protected negrita(): void { this.insertar('texto en negrita', ['**', '**']); }

  protected vineta(): void {
    const f = this.form();
    const ta = this.txt()?.nativeElement;
    if (!f || !ta) return;
    const ini = f.cuerpo.lastIndexOf('\n', ta.selectionStart - 1) + 1;
    const fin = ta.selectionEnd;
    const bloque = f.cuerpo.slice(ini, fin).split('\n').map((l) => (l.startsWith('- ') ? l : '- ' + l)).join('\n');
    this.campo('cuerpo', f.cuerpo.slice(0, ini) + bloque + f.cuerpo.slice(fin));
    setTimeout(() => { ta.focus(); ta.setSelectionRange(ini + bloque.length, ini + bloque.length); });
  }

  protected ubicarFaltantes(): void {
    const f = this.form();
    const pr = this.problemasDiseno();
    if (!f || !pr) return;
    const lineas = pr.sinUbicar.map((c) => `**${this.nombreCampo(c)}:** ${this.llave(c)}\n\n`).join('');
    const marca = this.llave('cuerpo');
    const cuerpo = f.cuerpo.includes(marca) ? f.cuerpo.replace(marca, lineas + marca) : f.cuerpo.trimEnd() + '\n\n' + lineas.trimEnd();
    this.campo('cuerpo', cuerpo);
  }

  /** Agrega al inicio los elementos obligatorios que falten, en el orden habitual. */
  protected agregarObligatorios(): void {
    const f = this.form();
    if (!f) return;
    const faltan = new Set(this.faltanObligatorios());
    const bloque = OBLIGATORIOS.filter((o) => faltan.has(o.nombre)).map((o) => o.texto).join('\n\n');
    this.campo('cuerpo', bloque + (f.cuerpo.trim() ? '\n\n' + f.cuerpo.trimStart() : ''));
    if (this.errores()['cuerpo']) this.errores.update((e) => ({ ...e, cuerpo: '' }));
  }

  // ---------- Fondo ----------

  protected async elegirFondo(entrada: HTMLInputElement): Promise<void> {
    const archivo = entrada.files?.[0];
    entrada.value = '';
    if (!archivo) return;
    if (!/\.(docx|pdf|png|jpe?g)$/i.test(archivo.name)) { this.errores.update((e) => ({ ...e, fondo: 'Elija un Word (.docx), un PDF o una imagen (PNG o JPG) que tenga el membrete.' })); return; }
    if (archivo.size > 20 * 1024 * 1024) { this.errores.update((e) => ({ ...e, fondo: 'El fondo puede pesar hasta 20 MB.' })); return; }
    this.errores.update((e) => ({ ...e, fondo: '' }));
    const f = this.form();
    if (!f?.id) { this.fondoPendiente.set(archivo); return; }
    await this.subirFondo(f.id, archivo);
  }

  private async subirFondo(id: string, archivo: File): Promise<boolean> {
    this.subiendoFondo.set(true);
    const datos = new FormData();
    datos.append('archivo', archivo);
    try {
      const r = await firstValueFrom(this.http.put<{ nombre: string; margenes: MargenesFondo | null }>(`/api/plantillas/${id}/fondo`, datos));
      this.form.update((x) => (x ? { ...x, margenesFondo: r.margenes } : x));
      this.avisos.ok('Fondo cargado: va detrás del texto en cada página.');
      await this.cargar();
      return true;
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.update((x) => ({ ...x, fondo: c['fondo'] ?? mensajeError(e) }));
      return false;
    } finally {
      this.subiendoFondo.set(false);
    }
  }

  protected async quitarFondo(): Promise<void> {
    const f = this.form();
    if (!f) return;
    if (this.fondoPendiente()) { this.fondoPendiente.set(null); return; }
    if (!f.id || !await preguntar('¿Quitar el fondo? Los documentos nuevos saldrán con el membrete del sistema.')) return;
    try {
      await firstValueFrom(this.http.delete(`/api/plantillas/${f.id}/fondo`));
      this.form.update((x) => (x ? { ...x, margenesFondo: null } : x));
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected margen(k: keyof MargenesFondo, v: number): void {
    this.form.update((f) => (f?.margenesFondo ? { ...f, margenesFondo: { ...f.margenesFondo, [k]: Number(v) } } : f));
  }

  // ---------- Oficio modelo ----------

  /** Desde la lista: un clic y el archivo. Se crea la plantilla con el nombre del archivo y se convierte el oficio. */
  protected async desdeOficio(entrada: HTMLInputElement): Promise<void> {
    const archivo = this.archivoModelo(entrada);
    if (!archivo) return;
    this.nueva();
    this.cambiarNombre(archivo.name.replace(/\.docx$/i, '').replace(/[_]+/g, ' ').trim().slice(0, 160) || 'Oficio');
    // Del oficio sale todo: no se piden datos de un modelo sugerido que el Word no tiene.
    this.campo('campos', []);
    this.modeloPendiente.set(archivo);
    await this.guardar(false);
  }

  protected async elegirModelo(entrada: HTMLInputElement): Promise<void> {
    const archivo = this.archivoModelo(entrada);
    if (!archivo) return;
    const f = this.form();
    if (!f?.id) { this.modeloPendiente.set(archivo); return; }
    await this.subirModelo(f.id, archivo);
  }

  private archivoModelo(entrada: HTMLInputElement): File | null {
    const archivo = entrada.files?.[0] ?? null;
    entrada.value = '';
    if (!archivo) return null;
    if (!/\.docx$/i.test(archivo.name)) { this.avisos.error('Elija el oficio en Word (.docx). Si lo tiene en .doc, ábralo en Word y guárdelo como .docx.'); return null; }
    if (archivo.size > 50 * 1024 * 1024) { this.avisos.error('El oficio puede pesar hasta 50 MB.'); return null; }
    this.errores.update((e) => ({ ...e, modelo: '' }));
    return archivo;
  }

  private async subirModelo(id: string, archivo: File): Promise<boolean> {
    this.subiendoModelo.set(true);
    const datos = new FormData();
    datos.append('archivo', archivo);
    try {
      const r = await firstValueFrom(this.http.put<{ elementos: ElementoModelo[] }>(`/api/plantillas/${id}/modelo`, datos));
      this.reconocidos.set(r.elementos);
      this.avisos.ok('Oficio modelo cargado: se conserva su membrete y su acomodo.');
      await this.cargar();
      // Los datos que el oficio no muestra se quitaron en el servidor.
      const p = this.lista().find((x) => x.id === id);
      this.form.update((x) => (x ? { ...x, soloCuerpo: true, margenesFondo: null, campos: (p?.campos ?? []).map((c) => this.aCampoForm(c)) } : x));
      return true;
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.update((x) => ({ ...x, modelo: c['archivo'] ?? mensajeError(e) }));
      this.paso.set('diseno');
      return false;
    } finally {
      this.subiendoModelo.set(false);
    }
  }

  protected async verFondo(id: string): Promise<void> {
    try { await descargarProtegido(this.http, `/api/plantillas/${id}/fondo`, 'fondo.pdf', true); } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  /** Guarda los cambios y abre la plantilla armada con datos de ejemplo sobre su fondo. */
  protected async verMuestra(): Promise<void> {
    const id = await this.guardar(false);
    if (!id) return;
    try { await descargarProtegido(this.http, `/api/plantillas/${id}/muestra`, 'muestra.pdf', true); } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  // ---------- Word ----------

  protected abrirEditor(id: string): void {
    this.editorPlantilla.set(id);
    this.dlgWord().nativeElement.showModal();
  }

  protected async disenar(id: string): Promise<void> {
    try {
      await firstValueFrom(this.http.post(`/api/plantillas/${id}/word`, {}));
      await this.cargar();
      this.abrirEditor(id);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async guardarYDisenar(): Promise<void> {
    const id = await this.guardar(false);
    if (id) await this.disenar(id);
  }

  protected async subir(id: string, entrada: HTMLInputElement): Promise<void> {
    const archivo = entrada.files?.[0];
    entrada.value = '';
    if (!archivo) return;
    const datos = new FormData();
    datos.append('archivo', archivo);
    try {
      await firstValueFrom(this.http.put(`/api/plantillas/${id}/word`, datos));
      this.errores.update((e) => ({ ...e, archivo: '' }));
      this.avisos.ok('Documento de Word de la plantilla cargado.');
      await this.cargar();
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.update((x) => ({ ...x, archivo: c['archivo'] ?? mensajeError(e) }));
    }
  }

  protected async descargar(id: string, nombre: string): Promise<void> {
    try { await descargarProtegido(this.http, `/api/plantillas/${id}/word`, `${nombre}.docx`); } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async quitarWord(id: string): Promise<void> {
    if (!await preguntar('¿Quitar el documento de Word? Los borradores nuevos usarán el cuerpo de texto.')) return;
    try {
      await firstValueFrom(this.http.delete(`/api/plantillas/${id}/word`));
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  private async cargar(): Promise<void> {
    this.lista.set(await firstValueFrom(this.http.get<Plantilla[]>('/api/plantillas')));
  }

  protected tipo = (c: string) => this.tipos().find((t) => t.codigo === c)?.nombre ?? c;
  protected llave = (v: string) => '{' + '{' + v + '}' + '}';

  protected campo<K extends keyof Form>(k: K, v: Form[K]): void {
    this.form.update((f) => (f ? { ...f, [k]: v } : f));
  }

  protected nueva(): void {
    this.abrir({ id: null, codigo: '', nombre: '', descripcion: '', tipoDocumental: 'OFI', nivelAccesoSugerido: 'INT', asuntoSugerido: '', cuerpo: '', activa: true,
      soloCuerpo: true, predeterminada: false, requiereFirma: true, campos: [], codigoManual: false, margenesFondo: null });
    this.usarModelo();
  }

  protected editar(p: Plantilla): void {
    this.abrir({ id: p.id, codigo: p.codigo, nombre: p.nombre, descripcion: p.descripcion ?? '', tipoDocumental: p.tipoDocumental, nivelAccesoSugerido: p.nivelAccesoSugerido,
      asuntoSugerido: p.asuntoSugerido ?? '', cuerpo: p.cuerpo, activa: p.activa, soloCuerpo: !!p.soloCuerpo, predeterminada: !!p.predeterminada,
      requiereFirma: p.requiereFirma ?? true, campos: (p.campos ?? []).map((c) => this.aCampoForm(c)), codigoManual: true, margenesFondo: p.margenesFondo ?? null });
    this.partida.set(null);
    if (!p.word && !p.soloCuerpo) this.modoFormulario(true);
  }

  private abrir(f: Form): void {
    this.errores.set({});
    this.form.set(f);
    this.paso.set('base');
    this.fondoPendiente.set(null);
    this.modeloPendiente.set(null);
    this.reconocidos.set(null);
    this.dlg().nativeElement.showModal();
  }

  /** Guarda; devuelve el id de la plantilla, o null si hubo errores. */
  protected async guardar(cerrar = true): Promise<string | null> {
    const f = this.form();
    if (!f) return null;
    for (const p of PASOS) {
      if (!this.validarPaso(p.id)) { this.paso.set(p.id); return null; }
    }
    const campos = f.soloCuerpo ? f.campos.map((c) => ({
      clave: c.clave, etiqueta: c.etiqueta.trim(), tipo: c.tipo, obligatorio: c.obligatorio, ayuda: c.ayuda?.trim() || null,
      opciones: c.tipo === 'Lista' ? c.opcionesTexto.split('\n').map((o) => o.trim()).filter(Boolean) : null,
    })) : [];
    const { codigoManual: _cm, ...resto } = f;
    const cuerpo = { ...resto, id: undefined, nombre: f.nombre.trim(), descripcion: f.descripcion.trim() || null, asuntoSugerido: f.asuntoSugerido.trim() || null,
      predeterminada: f.soloCuerpo && f.predeterminada, campos };
    try {
      let id = f.id;
      if (id) await firstValueFrom(this.http.put(`/api/plantillas/${id}`, cuerpo));
      else id = (await firstValueFrom(this.http.post<{ id: string }>('/api/plantillas', cuerpo))).id;
      this.avisos.ok(f.id ? 'Plantilla guardada.' : 'Plantilla creada.');
      await this.cargar();
      const pendiente = this.fondoPendiente();
      if (!f.id && pendiente) {
        this.form.update((x) => (x ? { ...x, id } : x));
        const ok = await this.subirFondo(id!, pendiente);
        this.fondoPendiente.set(null);
        if (!ok) { this.paso.set('diseno'); return id; }
      }
      const modelo = this.modeloPendiente();
      if (!f.id && modelo) {
        // Con un oficio modelo se queda abierta en el diseño, para ver lo que se reconoció.
        this.form.update((x) => (x ? { ...x, id } : x));
        this.modeloPendiente.set(null);
        await this.subirModelo(id!, modelo);
        this.paso.set('diseno');
        return id;
      }
      if (cerrar) this.dlg().nativeElement.close();
      else this.form.update((x) => (x ? { ...x, id } : x));
      return id;
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
      // Lleva al paso donde está el error.
      const k = Object.keys(c)[0];
      if (k === 'codigo' || k === 'nombre' || k === 'tipoDocumental') this.paso.set('base');
      else if (k === 'campos') this.paso.set('datos');
      else if (k === 'cuerpo') this.paso.set('diseno');
      return null;
    }
  }
}
