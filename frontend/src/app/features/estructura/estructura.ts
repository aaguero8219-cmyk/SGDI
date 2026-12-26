import { Pestanas } from '@shared/pestanas';
import { HttpClient } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Nodo } from '@core/archivo';
import {
  DimensionProductor, Estructura, ModeloProductor, NOMBRE_DIMENSION, NOMBRE_MODELO, NivelEstructura, NodoProductor, ProductorService,
} from '@core/estructura';
import { descargarProtegido } from '@core/documentos';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { Unidad } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Selector } from '@shared/selector';
import { opcionDe } from '@core/fuentes';

import { preguntar } from '@shared/pregunta';
import { hoyLocal } from '@core/hoy';
type Pestana = DimensionProductor | 'Pendientes';
interface FormNodo {
  id: string | null; dimension: DimensionProductor; nivelId: string; codigo: string; nombre: string; descripcion: string; padreId: string;
  unidadId: string; responsableId: string; vigenteDesde: string;
}
interface Persona { id: string; nombre: string; cargo: string | null; unidad: string | null; }
interface ErrorCarga { fila: number; codigo: string | null; mensaje: string; }
interface ResultadoCarga { simulacion: boolean; nuevos: number; actualizados: number; totalErrores: number; errores: ErrorCarga[]; }
interface FilaNivel { id: string | null; nombre: string; admiteDocumentos: boolean; }
interface Pendiente { id: string; codigo: string; titulo: string; unidad: string | null; areaProductoraId: string | null; procesoProductorId: string | null; }
interface Pendientes { modelo: ModeloProductor; totalExpedientes: number; totalDocumentos: number; expedientes: Pendiente[]; documentos: Pendiente[]; }

/**
 * Estructura archivística parametrizable: la orgánica (áreas productoras) y la de procesos, con niveles definidos por la
 * organización, vigencia de cada nodo y la regla de que todo documento y expediente esté ligado a su productor.
 */
@Component({
  selector: 'app-estructura',
  imports: [Pestanas, FormsModule, NgTemplateOutlet, RouterLink, Icono, Vacio, FechaPipe, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Gestión de archivo</div><h1>Estructura archivística</h1>
        <p>Todo documento y expediente queda ligado a su productor: el área de la estructura orgánica, el proceso, o ambos, según el modelo que elija la organización.</p></div>
      @if (gestiona && pestana() !== 'Pendientes') {
        <div class="fila-btn">
          <button class="btn sec" type="button" (click)="abrirCarga()"><app-icono nombre="file-down" [tam]="16" />Carga masiva</button>
          <button class="btn sec" type="button" (click)="abrirNiveles()"><app-icono nombre="list-tree" [tam]="16" />Niveles</button>
          <button class="btn" type="button" (click)="nuevo(null)"><app-icono nombre="plus" [tam]="16" />{{ nivelesDe(dim())[0]?.nombre ?? 'Nodo' }}</button>
        </div>
      }
    </div>
    @if (!gestiona) {
      <div class="aviso-banda info pequeno" style="margin-bottom:1rem"><app-icono nombre="info" /><div>Vista de consulta. Agregar, editar o cerrar nodos y la carga masiva
        requieren el permiso «Gestionar la estructura archivística» (rol Archivista). Si se lo acaban de asignar, cierre sesión y vuelva a ingresar.</div></div>
    }

    <section class="tarjeta" style="margin-bottom:1rem">
      <div class="fila-entre" style="gap:1rem;flex-wrap:wrap">
        <div><span class="etiqueta">Modelo de trabajo</span><h2 style="margin-top:2px">{{ nombreModelo(modelo()) }}</h2>
          <p class="tenue pequeno">{{ explicacion(modelo()) }}</p></div>
        @if (puedeModelo) {
          <label class="campo" style="min-width:260px"><span>Cambiar el modelo</span>
            <select [ngModel]="modelo()" (ngModelChange)="cambiarModelo($event)">
              @for (m of modelos; track m) { <option [value]="m">{{ nombreModelo(m) }}</option> }</select>
            <small class="ayuda">Lo ya registrado que no cumpla aparece en «Pendientes».</small></label>
        }
      </div>
    </section>

    <div class="pestanas" appPestanas="panel-estructura" aria-label="Vista de la estructura" style="margin-bottom:1rem">
      <button type="button" role="tab" [attr.aria-selected]="pestana() === 'Organica'" (click)="cambiarPestana('Organica')"><app-icono nombre="network" [tam]="16" />Orgánica</button>
      <button type="button" role="tab" [attr.aria-selected]="pestana() === 'Procesos'" (click)="cambiarPestana('Procesos')"><app-icono nombre="workflow" [tam]="16" />Por procesos</button>
      @if (gestiona) {
        <button type="button" role="tab" [attr.aria-selected]="pestana() === 'Pendientes'" (click)="cambiarPestana('Pendientes')"><app-icono nombre="circle-alert" [tam]="16" />Pendientes
          @if (pend(); as p) { @if (p.totalExpedientes + p.totalDocumentos) { <span class="pastilla aviso">{{ p.totalExpedientes + p.totalDocumentos }}</span> } }</button>
      }
    </div>

    <div id="panel-estructura">
    @if (pestana() !== 'Pendientes') {
      <div class="rejilla r-lateral-izq">
        <section class="tarjeta">
          <div class="filtros">
            <label class="campo buscar"><span class="sr">Buscar</span><app-icono nombre="search" [tam]="16" />
              <input type="search" placeholder="Código o nombre" [ngModel]="texto()" (ngModelChange)="texto.set($event)" /></label>
            <label class="interruptor pequeno"><input type="checkbox" [ngModel]="verCerrados()" (ngModelChange)="verCerrados.set($event)" /><span>Ver cerrados</span></label>
          </div>
          <p class="pequeno tenue" style="margin:.2rem 0 .6rem">Niveles: @for (n of nivelesDe(dim()); track n.id) { @if (!$first) { › } <span [class.tenue]="!n.admiteDocumentos">{{ n.nombre }}</span> }</p>
          <div style="margin:0 -.5rem">
            @if (raices().length) {
              <ul class="arbol" [attr.aria-label]="nombreDim(dim())">
                <ng-container *ngTemplateOutlet="rama; context: { $implicit: raices() }" />
              </ul>
            } @else if (!cargando()) {
              <app-vacio [icono]="dim() === 'Procesos' ? 'workflow' : 'network'" titulo="Sin nodos"
                [texto]="dim() === 'Procesos' ? 'Defina los macroprocesos y procesos de la organización.' : 'Defina las áreas de la estructura orgánica.'" />
            }
          </div>
          <ng-template #rama let-nodos>
            @for (n of nodos; track n.id) {
              <li>
                <div class="arbol-fila">
                  @if (tieneHijos(n)) {
                    <button type="button" class="arbol-alternar" [attr.aria-expanded]="abiertos().has(n.id) || filtrando()"
                      [attr.aria-label]="(abiertos().has(n.id) || filtrando() ? 'Contraer ' : 'Expandir ') + n.nombre" (click)="alternar(n, $event)">
                      <app-icono [nombre]="abiertos().has(n.id) || filtrando() ? 'chevron-down' : 'chevron-right'" [tam]="14" /></button>
                  } @else { <span class="arbol-hueco"></span> }
                  <button type="button" class="arbol-elegir" [attr.aria-current]="sel()?.id === n.id" (click)="elegir(n)" [style.opacity]="n.vigente ? 1 : .55">
                    <app-icono [nombre]="n.admiteDocumentos ? 'folder-open' : 'folder-tree'" />
                    <span style="flex:1;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap">{{ n.nombre }}</span>
                    <span class="cod">{{ n.codigo }}</span>
                  </button>
                </div>
                @if (tieneHijos(n) && (abiertos().has(n.id) || filtrando())) {
                  <ul><ng-container *ngTemplateOutlet="rama; context: { $implicit: hijos(n.id) }" /></ul>
                }
              </li>
            }
          </ng-template>
        </section>

        <section class="tarjeta">
          @if (sel(); as n) {
            <div class="tarjeta-cab">
              <div><span class="etiqueta">{{ n.nivel }} · <span class="mono">{{ n.codigo }}</span></span><h2 style="margin-top:2px">{{ n.nombre }}</h2>
                <small class="tenue">{{ n.ruta }}</small></div>
              @if (gestiona) {
                <div class="fila-btn">
                  @if (nivelSiguiente(n) && n.vigente) {
                    <button class="btn sec chico" type="button" (click)="nuevo(n)"><app-icono nombre="plus" [tam]="14" />{{ nivelSiguiente(n)!.nombre }}</button> }
                  <button class="btn sec chico" type="button" (click)="editar(n)"><app-icono nombre="pen-line" [tam]="14" />Editar</button>
                  <button class="btn sec chico" type="button" (click)="abrirSeries(n)"><app-icono nombre="folder-open" [tam]="14" />Series</button>
                  @if (n.vigente) { <button class="btn fantasma chico" type="button" (click)="abrirCerrar(n)">Cerrar vigencia</button> }
                </div>
              }
            </div>
            @if (!n.vigente) {
              <div class="aviso-banda aviso pequeno" style="margin-bottom:1rem"><app-icono nombre="info" />
                <div>Cerrado desde {{ n.vigenteHasta | fecha: false }}: lo producido lo conserva como productor, pero ya no se usa para lo nuevo.</div></div> }
            @if (!n.admiteDocumentos) {
              <div class="aviso-banda info pequeno" style="margin-bottom:1rem"><app-icono nombre="folder-tree" />
                <div>En el nivel «{{ n.nivel }}» no se asocian documentos: se eligen los nodos de niveles inferiores.</div></div> }
            @if (n.descripcion) { <p class="tenue" style="margin-bottom:1rem">{{ n.descripcion }}</p> }
            <div class="rejilla r-2" style="margin-bottom:1.2rem">
              <div class="tarjeta kpi"><span class="etq"><app-icono nombre="folder-open" />Expedientes</span><span class="val">{{ n.expedientes }}</span>
                <small><a [routerLink]="['/expedientes']" [queryParams]="filtro(n)">Ver, con lo de abajo</a></small></div>
              <div class="tarjeta kpi"><span class="etq"><app-icono nombre="file-text" />Documentos</span><span class="val">{{ n.documentos }}</span><small>ligados directamente · <a [routerLink]="['/buscar']" [queryParams]="filtro(n)">ver, con lo de abajo</a></small></div>
            </div>
            <dl class="dl" style="margin-bottom:1.2rem">
              @if (n.dimension === 'Organica') { <dt>Unidad administrativa</dt><dd>{{ n.unidad ?? '—' }}</dd> }
              <dt>Responsable</dt><dd>{{ n.responsable ?? '—' }}</dd>
              <dt>Vigencia</dt><dd>@if (n.vigenteHasta) { Cerrado el {{ n.vigenteHasta | fecha: false }} } @else { Vigente }@if (n.vigenteDesde) { · desde {{ n.vigenteDesde | fecha: false }} }</dd>
              <dt>Series que produce</dt><dd>@for (s of n.series; track s) { <span class="pastilla mono" style="margin:0 .25rem .25rem 0">{{ s }}</span> } @empty { Sin series asociadas }</dd>
            </dl>
            @if (hijos(n.id).length) {
              <div class="tarjeta-cab"><h3 style="font-size:.95rem">Contiene</h3></div>
              <ul class="lista">
                @for (h of hijos(n.id); track h.id) {
                  <li class="con-boton"><button type="button" class="fila-boton" (click)="elegir(h)">
                    <span class="ico-c"><app-icono [nombre]="h.admiteDocumentos ? 'folder-open' : 'folder-tree'" /></span>
                    <span class="txt"><b>{{ h.nombre }}</b><small><span class="mono">{{ h.codigo }}</span> · {{ h.nivel }} · {{ h.expedientes }} exp.@if (!h.vigente) { · cerrado }</small></span></button></li>
                }
              </ul>
            }
          } @else {
            <app-vacio icono="network" titulo="Elija un nodo" texto="Verá su ruta, su vigencia, las series que produce y cuántos expedientes y documentos tiene." />
          }
        </section>
      </div>
    } @else {
      <section class="tarjeta">
        @if (pend(); as p) {
          <div class="tarjeta-cab"><div><h2>Sin productor según el modelo</h2>
            <p>{{ p.totalExpedientes }} expediente(s) y {{ p.totalDocumentos }} documento(s) suelto(s) no cumplen «{{ nombreModelo(p.modelo) }}». Los documentos de un expediente heredan lo que se le asigne.</p></div></div>
          <div class="pestanas" role="group" aria-label="Qué mostrar" style="margin-bottom:.8rem">
            <button type="button" [attr.aria-pressed]="tipoPend() === 'Expediente'" (click)="tipoPend.set('Expediente'); marcados.set([])">Expedientes ({{ p.totalExpedientes }})</button>
            <button type="button" [attr.aria-pressed]="tipoPend() === 'Documento'" (click)="tipoPend.set('Documento'); marcados.set([])">Documentos sueltos ({{ p.totalDocumentos }})</button>
          </div>
          <div class="fila-form" style="align-items:end;margin-bottom:.8rem">
            <label class="campo"><span>Área productora</span>
              <select [ngModel]="asigArea()" (ngModelChange)="asigArea.set($event)"><option value="">No cambiar</option>
                @for (a of productor.opciones()?.areas ?? []; track a.id) { <option [value]="a.id">{{ a.ruta }}</option> }</select></label>
            <label class="campo"><span>Proceso productor</span>
              <select [ngModel]="asigProceso()" (ngModelChange)="asigProceso.set($event)"><option value="">No cambiar</option>
                @for (a of productor.opciones()?.procesos ?? []; track a.id) { <option [value]="a.id">{{ a.ruta }}</option> }</select></label>
            <button class="btn" type="button" (click)="asignar()" [disabled]="!marcados().length || (!asigArea() && !asigProceso()) || ocupado()">
              <app-icono nombre="check" [tam]="16" />Asignar a {{ marcados().length }}</button>
          </div>
          <div class="tabla-envoltura">
            <table class="tabla">
              <thead><tr><th style="width:2rem"><input type="checkbox" aria-label="Marcar todos" [checked]="todosMarcados()" (change)="marcarTodos($any($event.target).checked)" /></th>
                <th>{{ tipoPend() === 'Expediente' ? 'Expediente' : 'Documento' }}</th><th class="ocultar-movil">Unidad</th><th>Tiene</th></tr></thead>
              <tbody>
                @for (x of filasPend(); track x.id) {
                  <tr>
                    <td><input type="checkbox" [attr.aria-label]="'Marcar ' + x.codigo" [checked]="marcados().includes(x.id)" (change)="marcar(x.id, $any($event.target).checked)" /></td>
                    <td><a [routerLink]="[tipoPend() === 'Expediente' ? '/expedientes' : '/documentos', x.id]"><b>{{ x.titulo }}</b></a><br /><small class="mono tenue">{{ x.codigo }}</small></td>
                    <td class="ocultar-movil">{{ x.unidad ?? '—' }}</td>
                    <td class="pequeno">@if (x.areaProductoraId) { <span class="pastilla">Área</span> } @if (x.procesoProductorId) { <span class="pastilla">Proceso</span> }
                      @if (!x.areaProductoraId && !x.procesoProductorId) { <span class="pastilla aviso">Nada</span> }</td>
                  </tr>
                } @empty { <tr><td colspan="4"><app-vacio icono="circle-check" titulo="Todo está ligado a su productor" /></td></tr> }
              </tbody>
            </table>
          </div>
          @if ((tipoPend() === 'Expediente' ? p.totalExpedientes : p.totalDocumentos) > filasPend().length) {
            <small class="tenue">Se muestran los primeros {{ filasPend().length }}; al asignarlos aparecen los siguientes.</small> }
        }
      </section>
    }
    </div>

    <dialog #dlgNodo aria-labelledby="tit-nodo">
      @if (form(); as f) {
        <form (ngSubmit)="guardar()" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-nodo">{{ f.id ? 'Editar' : 'Nuevo' }} · {{ nombreNivel(f.nivelId) }}</h2>
            <p>@if (padreDe(f); as p) { Dentro de {{ p.nombre }} (<span class="mono">{{ p.codigo }}</span>) } @else { En la raíz de la {{ nombreDim(f.dimension).toLowerCase() }} }</p></div>
            <button class="cerrar" type="button" (click)="cerrarDlg(dlgNodo)" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            <div class="rejilla-campos">
              <label class="campo"><span>Nivel <em>*</em></span>
                <select name="nivel" [ngModel]="f.nivelId" (ngModelChange)="campo('nivelId', $event)" [attr.aria-invalid]="!!errores()['nivelId']">
                  @for (n of nivelesPosibles(f); track n.id) { <option [value]="n.id">{{ n.nombre }}</option> }</select>
                @if (errores()['nivelId']) { <small class="error-campo">{{ errores()['nivelId'] }}</small> }</label>
              <label class="campo"><span>Código <em>*</em></span>
                <input name="codigo" maxlength="40" class="mono" [ngModel]="f.codigo" (ngModelChange)="campo('codigo', $event.toUpperCase())" [attr.aria-invalid]="!!errores()['codigo']" />
                @if (errores()['codigo']) { <small class="error-campo">{{ errores()['codigo'] }}</small> }</label>
            </div>
            <label class="campo"><span>Nombre <em>*</em></span>
              <input name="nombre" maxlength="200" [ngModel]="f.nombre" (ngModelChange)="campo('nombre', $event)" [attr.aria-invalid]="!!errores()['nombre']" />
              @if (errores()['nombre']) { <small class="error-campo">{{ errores()['nombre'] }}</small> }</label>
            <label class="campo"><span>{{ f.dimension === 'Procesos' ? 'Objetivo o alcance' : 'Funciones' }}</span>
              <textarea name="descripcion" rows="2" maxlength="1000" [ngModel]="f.descripcion" (ngModelChange)="campo('descripcion', $event)"></textarea></label>
            <div class="rejilla-campos">
              @if (f.dimension === 'Organica') {
                <label class="campo"><span>Unidad administrativa</span>
                  <app-selector name="unidad" [opciones]="optUnidades()" placeholder="Ninguna" [ngModel]="f.unidadId" (ngModelChange)="campo('unidadId', $event)" />
                  <small class="ayuda">Sirve para proponer el área a quienes trabajan en esa unidad.</small></label>
              }
              <label class="campo"><span>Responsable</span>
                <app-selector name="responsable" [opciones]="optPersonas()" placeholder="Nadie (busque por nombre o cargo)" [invalido]="!!errores()['responsableId']"
                  [ngModel]="f.responsableId" (ngModelChange)="campo('responsableId', $event)" />
                @if (errores()['responsableId']) { <small class="error-campo">{{ errores()['responsableId'] }}</small> }</label>
              <label class="campo"><span>Vigente desde</span>
                <input name="desde" type="date" [ngModel]="f.vigenteDesde" (ngModelChange)="campo('vigenteDesde', $event)" /></label>
            </div>
            @if (errores()['padreId'] || errores()['unidadId'] || errores()['general']) {
              <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['padreId'] || errores()['unidadId'] || errores()['general'] }}</div></div> }
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="cerrarDlg(dlgNodo)">Cancelar</button>
            <button class="btn" type="submit" [disabled]="ocupado()"><app-icono nombre="save" [tam]="16" />Guardar</button></div>
        </form>
      }
    </dialog>

    <dialog #dlgCarga aria-labelledby="tit-carga">
      <div class="dlg-cab"><div><h2 id="tit-carga">Carga masiva de la estructura</h2>
        <p>Un CSV con las dos estructuras: crea los nodos nuevos y actualiza los existentes por código. Primero se simula; nada se guarda si hay errores.</p></div>
        <button class="cerrar" type="button" (click)="cerrarDlg(dlgCarga)" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
      <div class="dlg-cuerpo">
        <p class="pequeno">Columnas: <span class="mono">dimension; codigo; nombre; nivel; padre; unidad; responsable; descripcion; vigente_desde</span>.
          El nivel va por su nombre, el padre por su código, la unidad por su código y el responsable por su nombre de usuario.
          <button class="btn fantasma chico" type="button" (click)="plantilla()"><app-icono nombre="download" [tam]="14" />Descargar plantilla</button></p>
        <label class="campo"><span>Archivo CSV</span>
          <input type="file" accept=".csv,text/csv" (change)="elegirCsv($any($event.target).files?.[0])" /></label>
        @if (carga(); as c) {
          @if (c.totalErrores) {
            <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ c.totalErrores }} error(es): corríjalos y vuelva a cargar el archivo.</div></div>
            <ul class="lista" style="max-height:40vh;overflow:auto">
              @for (e of c.errores; track $index) { <li><span class="txt"><b>Fila {{ e.fila }}@if (e.codigo) { · <span class="mono">{{ e.codigo }}</span> }</b><small>{{ e.mensaje }}</small></span></li> }
            </ul>
          } @else if (c.simulacion) {
            <div class="aviso-banda ok pequeno"><app-icono nombre="circle-check" /><div>Simulación correcta: {{ c.nuevos }} nodo(s) nuevo(s) y {{ c.actualizados }} actualizado(s).</div></div>
          } @else {
            <div class="aviso-banda ok pequeno"><app-icono nombre="circle-check" /><div>Estructura cargada: {{ c.nuevos }} nuevo(s) y {{ c.actualizados }} actualizado(s).</div></div>
          }
        }
      </div>
      <div class="dlg-pie"><button class="btn sec" type="button" (click)="cerrarDlg(dlgCarga)">Cerrar</button>
        <button class="btn sec" type="button" (click)="cargarCsv(true)" [disabled]="!csv() || ocupado()"><app-icono nombre="list-checks" [tam]="16" />Simular</button>
        <button class="btn" type="button" (click)="cargarCsv(false)" [disabled]="!csv() || ocupado() || !carga()?.simulacion || !!carga()?.totalErrores">
          <app-icono nombre="save" [tam]="16" />Cargar</button></div>
    </dialog>

    <dialog #dlgNiveles aria-labelledby="tit-niveles">
      <form (ngSubmit)="guardarNiveles()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-niveles">Niveles de la {{ nombreDim(dim()).toLowerCase() }}</h2>
          <p>Del más general al más específico. Marque en cuáles se pueden asociar documentos y expedientes.</p></div>
          <button class="cerrar" type="button" (click)="cerrarDlg(dlgNiveles)" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          <ol class="lista" style="list-style:none;padding:0">
            @for (n of filasNivel(); track $index; let i = $index) {
              <li class="fila-form" style="align-items:center;gap:.5rem">
                <span class="mono tenue" style="width:1.5rem">{{ i + 1 }}</span>
                <label class="campo" style="flex:1"><span class="sr">Nombre del nivel {{ i + 1 }}</span>
                  <input [name]="'nivel' + i" maxlength="80" [ngModel]="n.nombre" (ngModelChange)="nivelCampo(i, 'nombre', $event)" /></label>
                <label class="interruptor pequeno"><input type="checkbox" [name]="'admite' + i" [ngModel]="n.admiteDocumentos" (ngModelChange)="nivelCampo(i, 'admiteDocumentos', $event)" /><span>Admite documentos</span></label>
                <button class="btn fantasma chico" type="button" (click)="moverNivel(i, -1)" [disabled]="i === 0" [attr.aria-label]="'Subir el nivel ' + (i + 1)"><app-icono nombre="chevron-up" [tam]="14" /></button>
                <button class="btn fantasma chico" type="button" (click)="moverNivel(i, 1)" [disabled]="i === filasNivel().length - 1" [attr.aria-label]="'Bajar el nivel ' + (i + 1)"><app-icono nombre="chevron-down" [tam]="14" /></button>
                <button class="btn fantasma chico" type="button" (click)="quitarNivel(i)" [disabled]="filasNivel().length === 1" [attr.aria-label]="'Quitar el nivel ' + (i + 1)"><app-icono nombre="trash-2" [tam]="14" /></button>
              </li>
            }
          </ol>
          <button class="btn sec chico" type="button" (click)="agregarNivel()" [disabled]="filasNivel().length >= 8"><app-icono nombre="plus" [tam]="14" />Agregar nivel</button>
          @if (errores()['niveles']) { <div class="aviso-banda error pequeno" role="alert" style="margin-top:.8rem"><app-icono nombre="circle-alert" /><div>{{ errores()['niveles'] }}</div></div> }
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="cerrarDlg(dlgNiveles)">Cancelar</button>
          <button class="btn" type="submit" [disabled]="ocupado()"><app-icono nombre="save" [tam]="16" />Guardar niveles</button></div>
      </form>
    </dialog>

    <dialog #dlgCerrar aria-labelledby="tit-cerrar">
      @if (aCerrar(); as n) {
        <form (ngSubmit)="cerrarNodo()" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-cerrar">Cerrar la vigencia de {{ n.nombre }}</h2>
            <p>Para reestructuraciones: lo ya producido conserva este productor; desde la fecha de cierre no se usa para lo nuevo.</p></div>
            <button class="cerrar" type="button" (click)="cerrarDlg(dlgCerrar)" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            <label class="campo"><span>Fecha de cierre</span><input name="fecha" type="date" [ngModel]="fechaCierre()" (ngModelChange)="fechaCierre.set($event)" /></label>
            <label class="campo"><span>Motivo <em>*</em></span>
              <textarea name="motivo" rows="2" maxlength="500" [ngModel]="motivoCierre()" (ngModelChange)="motivoCierre.set($event)" placeholder="Ej.: fusión con otra área según el acuerdo de reorganización"></textarea>
              <small class="ayuda">Mínimo 10 caracteres. Queda en la bitácora.</small></label>
            @if (errores()['general'] || errores()['motivo']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] || errores()['motivo'] }}</div></div> }
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="cerrarDlg(dlgCerrar)">Cancelar</button>
            <button class="btn peligro" type="submit" [disabled]="motivoCierre().trim().length < 10 || ocupado()">Cerrar vigencia</button></div>
        </form>
      }
    </dialog>

    <dialog #dlgSeries aria-labelledby="tit-series">
      @if (aSeries(); as n) {
        <form (ngSubmit)="guardarSeries()" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-series">Series que produce {{ n.nombre }}</h2>
            <p>Del cuadro de clasificación. Si la organización lo exige en Parámetros, solo se aceptan estas series para su productor.</p></div>
            <button class="cerrar" type="button" (click)="cerrarDlg(dlgSeries)" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            <label class="campo buscar"><span class="sr">Buscar serie</span><app-icono nombre="search" [tam]="16" />
              <input type="search" placeholder="Código o nombre" [ngModel]="textoSerie()" (ngModelChange)="textoSerie.set($event)" [ngModelOptions]="{ standalone: true }" /></label>
            <ul class="lista" style="max-height:50vh;overflow:auto">
              @for (s of seriesVisibles(); track s.id) {
                <li><label class="interruptor pequeno"><input type="checkbox" [checked]="seriesSel().includes(s.id)" (change)="marcarSerie(s.id, $any($event.target).checked)" />
                  <span><span class="mono">{{ s.codigo }}</span> {{ s.nombre }}</span></label></li>
              } @empty { <li><app-vacio icono="folder-open" titulo="Sin series" /></li> }
            </ul>
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="cerrarDlg(dlgSeries)">Cancelar</button>
            <button class="btn" type="submit" [disabled]="ocupado()"><app-icono nombre="save" [tam]="16" />Guardar ({{ seriesSel().length }})</button></div>
        </form>
      }
    </dialog>
  `,
})
export class EstructuraArchivistica {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly productor = inject(ProductorService);
  private readonly sesion = inject(SesionService);
  protected readonly gestiona = this.sesion.tiene('estructura.gestionar');
  protected readonly puedeModelo = this.sesion.tiene('parametros.gestionar');
  protected readonly modelos: ModeloProductor[] = ['Organico', 'Procesos', 'Ambos', 'Cualquiera'];

  private readonly dlgNodo = viewChild<ElementRef<HTMLDialogElement>>('dlgNodo');
  private readonly dlgNiveles = viewChild<ElementRef<HTMLDialogElement>>('dlgNiveles');
  private readonly dlgCerrar = viewChild<ElementRef<HTMLDialogElement>>('dlgCerrar');
  private readonly dlgSeries = viewChild<ElementRef<HTMLDialogElement>>('dlgSeries');
  private readonly dlgCarga = viewChild<ElementRef<HTMLDialogElement>>('dlgCarga');
  protected readonly personas = signal<Persona[]>([]);
  protected readonly optPersonas = computed(() => this.personas().map((p) => ({ id: p.id, etiqueta: p.nombre, detalle: p.cargo ?? null, icono: 'circle-user' })));
  protected readonly optUnidades = computed(() => this.unidades().map(opcionDe.unidad));
  protected readonly csv = signal<File | null>(null);
  protected readonly carga = signal<ResultadoCarga | null>(null);

  protected readonly datos = signal<Estructura | null>(null);
  protected readonly cargando = signal(true);
  protected readonly ocupado = signal(false);
  protected readonly pestana = signal<Pestana>('Organica');
  protected readonly dim = signal<DimensionProductor>('Organica');
  protected readonly texto = signal('');
  protected readonly verCerrados = signal(false);
  protected readonly abiertos = signal(new Set<string>());
  protected readonly sel = signal<NodoProductor | null>(null);
  protected readonly form = signal<FormNodo | null>(null);
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly unidades = signal<Unidad[]>([]);
  protected readonly filasNivel = signal<FilaNivel[]>([]);
  protected readonly aCerrar = signal<NodoProductor | null>(null);
  protected readonly fechaCierre = signal('');
  protected readonly motivoCierre = signal('');
  protected readonly aSeries = signal<NodoProductor | null>(null);
  protected readonly todasSeries = signal<Nodo[]>([]);
  protected readonly seriesSel = signal<string[]>([]);
  protected readonly textoSerie = signal('');
  protected readonly pend = signal<Pendientes | null>(null);
  protected readonly tipoPend = signal<'Expediente' | 'Documento'>('Expediente');
  protected readonly marcados = signal<string[]>([]);
  protected readonly asigArea = signal('');
  protected readonly asigProceso = signal('');

  protected readonly modelo = computed<ModeloProductor>(() => this.datos()?.modelo ?? 'Organico');
  protected readonly filtrando = computed(() => this.texto().trim().length > 0);
  private readonly visibles = computed(() => {
    const todos = (this.datos()?.nodos ?? []).filter((n) => n.dimension === this.dim() && (n.vigente || this.verCerrados()));
    const t = this.texto().trim().toLowerCase();
    if (!t) return todos;
    const porId = new Map(todos.map((n) => [n.id, n]));
    const incluir = new Set<string>();
    for (const n of todos) {
      if (n.codigo.toLowerCase().includes(t) || n.nombre.toLowerCase().includes(t)) {
        for (let x: NodoProductor | undefined = n; x; x = x.padreId ? porId.get(x.padreId) : undefined) incluir.add(x.id);
      }
    }
    return todos.filter((n) => incluir.has(n.id));
  });
  protected readonly raices = computed(() => this.visibles().filter((n) => !n.padreId || !this.visibles().some((p) => p.id === n.padreId)));
  protected readonly filasPend = computed(() => (this.tipoPend() === 'Expediente' ? this.pend()?.expedientes : this.pend()?.documentos) ?? []);
  protected readonly todosMarcados = computed(() => this.filasPend().length > 0 && this.filasPend().every((x) => this.marcados().includes(x.id)));
  protected readonly seriesVisibles = computed(() => {
    const t = this.textoSerie().trim().toLowerCase();
    return this.todasSeries().filter((s) => s.tipo !== 'Seccion' && (!t || s.codigo.toLowerCase().includes(t) || s.nombre.toLowerCase().includes(t)));
  });

  constructor() {
    void this.cargar();
    void firstValueFrom(this.http.get<Unidad[]>('/api/unidades')).then((u) => this.unidades.set(u.filter((x) => x.activa))).catch(() => null);
    if (this.gestiona) {
      void this.cargarPendientes();
      void firstValueFrom(this.http.get<Persona[]>('/api/estructura/personas')).then((p) => this.personas.set(p)).catch(() => null);
    }
  }

  protected abrirCarga(): void {
    this.csv.set(null);
    this.carga.set(null);
    this.dlgCarga()?.nativeElement.showModal();
  }
  protected elegirCsv(f: File | undefined): void {
    this.csv.set(f ?? null);
    this.carga.set(null);
  }
  protected async plantilla(): Promise<void> {
    try {
      await descargarProtegido(this.http, '/api/estructura/plantilla', 'plantilla-estructura.csv');
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }
  protected async cargarCsv(simular: boolean): Promise<void> {
    const f = this.csv();
    if (!f) return;
    const form = new FormData();
    form.append('archivo', f, f.name);
    this.ocupado.set(true);
    try {
      const r = await firstValueFrom(this.http.post<ResultadoCarga>(`/api/estructura/importar?simular=${simular}`, form));
      this.carga.set(r);
      if (!r.simulacion) {
        this.avisos.ok(`Estructura cargada: ${r.nuevos} nuevo(s) y ${r.actualizados} actualizado(s).`);
        this.productor.invalidar();
        this.csv.set(null);
        await this.cargar();
      }
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.ocupado.set(false);
    }
  }

  private async cargar(seleccionar?: string): Promise<void> {
    try {
      const e = await firstValueFrom(this.http.get<Estructura>('/api/estructura'));
      this.datos.set(e);
      if (!this.sel() && !seleccionar) this.abiertos.set(new Set(e.nodos.filter((n) => !n.padreId).map((n) => n.id)));
      const id = seleccionar ?? this.sel()?.id;
      this.sel.set(id ? (e.nodos.find((n) => n.id === id) ?? null) : null);
    } catch (err) {
      this.avisos.error(mensajeError(err));
    } finally {
      this.cargando.set(false);
    }
  }

  private async cargarPendientes(): Promise<void> {
    try {
      this.pend.set(await firstValueFrom(this.http.get<Pendientes>('/api/estructura/pendientes')));
      this.marcados.set([]);
      void this.productor.cargar().catch(() => null);
    } catch {
      this.pend.set(null);
    }
  }

  protected nombreModelo = (m: ModeloProductor) => NOMBRE_MODELO[m];
  protected nombreDim = (d: DimensionProductor) => NOMBRE_DIMENSION[d];
  protected explicacion(m: ModeloProductor): string {
    switch (m) {
      case 'Organico': return 'Cada documento y expediente se liga al área de la estructura orgánica que lo produce. Los procesos son opcionales.';
      case 'Procesos': return 'Cada documento y expediente se liga al proceso que lo produce, sin importar qué área lo ejecuta.';
      case 'Ambos': return 'Cada documento y expediente lleva su área productora y su proceso productor.';
      default: return 'Cada documento y expediente lleva al menos uno: su área productora o su proceso productor.';
    }
  }
  protected nivelesDe(d: DimensionProductor): NivelEstructura[] {
    return (this.datos()?.niveles ?? []).filter((n) => n.dimension === d).sort((a, b) => a.orden - b.orden);
  }
  protected nombreNivel(id: string): string {
    return this.datos()?.niveles.find((n) => n.id === id)?.nombre ?? 'nodo';
  }
  protected hijos(id: string): NodoProductor[] {
    return this.visibles().filter((n) => n.padreId === id);
  }
  protected tieneHijos(n: NodoProductor): boolean {
    return this.visibles().some((x) => x.padreId === n.id);
  }
  protected nivelSiguiente(n: NodoProductor): NivelEstructura | undefined {
    const niveles = this.nivelesDe(n.dimension);
    const i = niveles.findIndex((x) => x.id === n.nivelId);
    return i >= 0 ? niveles[i + 1] : undefined;
  }
  protected filtro(n: NodoProductor): Record<string, string> {
    return { [n.dimension === 'Organica' ? 'area' : 'proceso']: n.id, nombre: n.nombre };
  }
  protected padreDe(f: FormNodo): NodoProductor | undefined {
    return this.datos()?.nodos.find((n) => n.id === f.padreId);
  }
  /** Niveles admitidos para el nodo: los inferiores al del padre (o el primero, en la raíz). */
  protected nivelesPosibles(f: FormNodo): NivelEstructura[] {
    const niveles = this.nivelesDe(f.dimension);
    const p = this.padreDe(f);
    if (!p) return niveles.slice(0, 1);
    const orden = niveles.find((n) => n.id === p.nivelId)?.orden ?? 0;
    return niveles.filter((n) => n.orden > orden);
  }

  protected cambiarPestana(p: Pestana): void {
    this.pestana.set(p);
    if (p !== 'Pendientes') {
      if (p !== this.dim()) this.sel.set(null);
      this.dim.set(p);
    } else void this.cargarPendientes();
  }

  protected alternar(n: NodoProductor, ev: Event): void {
    ev.stopPropagation();
    this.abiertos.update((s) => {
      const c = new Set(s);
      if (c.has(n.id)) c.delete(n.id);
      else c.add(n.id);
      return c;
    });
  }

  protected elegir(n: NodoProductor): void {
    this.sel.set(n);
    this.abiertos.update((s) => {
      const c = new Set(s);
      for (let x: NodoProductor | undefined = n; x?.padreId; x = this.datos()?.nodos.find((p) => p.id === x!.padreId)) c.add(x.padreId);
      return c;
    });
  }

  protected cerrarDlg(d: HTMLDialogElement): void {
    d.close();
  }

  protected campo<K extends keyof FormNodo>(k: K, v: FormNodo[K]): void {
    this.form.update((f) => (f ? { ...f, [k]: v } : f));
  }

  protected nuevo(padre: NodoProductor | null): void {
    const dim = padre?.dimension ?? this.dim();
    const nivel = padre ? this.nivelSiguiente(padre) : this.nivelesDe(dim)[0];
    this.errores.set({});
    this.form.set({
      id: null, dimension: dim, nivelId: nivel?.id ?? '', codigo: padre ? `${padre.codigo}-` : '', nombre: '', descripcion: '', padreId: padre?.id ?? '',
      unidadId: '', responsableId: '', vigenteDesde: hoyLocal(),
    });
    this.dlgNodo()?.nativeElement.showModal();
  }

  protected editar(n: NodoProductor): void {
    this.errores.set({});
    this.form.set({
      id: n.id, dimension: n.dimension, nivelId: n.nivelId, codigo: n.codigo, nombre: n.nombre, descripcion: n.descripcion ?? '', padreId: n.padreId ?? '',
      unidadId: n.unidadId ?? '', responsableId: n.responsableId ?? '', vigenteDesde: n.vigenteDesde ?? '',
    });
    this.dlgNodo()?.nativeElement.showModal();
  }

  protected async guardar(): Promise<void> {
    const f = this.form();
    if (!f) return;
    this.ocupado.set(true);
    const cuerpo = {
      dimension: f.dimension, nivelId: f.nivelId, codigo: f.codigo.trim(), nombre: f.nombre.trim(), descripcion: f.descripcion.trim() || null, padreId: f.padreId || null,
      unidadId: f.dimension === 'Organica' ? f.unidadId || null : null, responsableId: f.responsableId || null, vigenteDesde: f.vigenteDesde || null,
    };
    try {
      let id = f.id;
      if (id) await firstValueFrom(this.http.put(`/api/estructura/nodos/${id}`, cuerpo));
      else id = (await firstValueFrom(this.http.post<{ id: string }>('/api/estructura/nodos', cuerpo))).id;
      this.dlgNodo()?.nativeElement.close();
      this.avisos.ok(f.id ? 'Cambios guardados.' : `${this.nombreNivel(f.nivelId)} creado.`);
      this.productor.invalidar();
      await this.cargar(id);
      const n = this.datos()?.nodos.find((x) => x.id === id);
      if (n) this.elegir(n);
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
    } finally {
      this.ocupado.set(false);
    }
  }

  protected abrirNiveles(): void {
    this.errores.set({});
    this.filasNivel.set(this.nivelesDe(this.dim()).map((n) => ({ id: n.id, nombre: n.nombre, admiteDocumentos: n.admiteDocumentos })));
    this.dlgNiveles()?.nativeElement.showModal();
  }
  protected nivelCampo<K extends keyof FilaNivel>(i: number, k: K, v: FilaNivel[K]): void {
    this.filasNivel.update((l) => l.map((x, j) => (j === i ? { ...x, [k]: v } : x)));
  }
  protected moverNivel(i: number, d: number): void {
    this.filasNivel.update((l) => {
      const c = [...l];
      [c[i], c[i + d]] = [c[i + d], c[i]];
      return c;
    });
  }
  protected quitarNivel(i: number): void {
    this.filasNivel.update((l) => l.filter((_, j) => j !== i));
  }
  protected agregarNivel(): void {
    this.filasNivel.update((l) => [...l, { id: null, nombre: '', admiteDocumentos: true }]);
  }
  protected async guardarNiveles(): Promise<void> {
    this.ocupado.set(true);
    try {
      await firstValueFrom(this.http.put(`/api/estructura/niveles/${this.dim()}`, this.filasNivel().map((n) => ({ ...n, nombre: n.nombre.trim() }))));
      this.dlgNiveles()?.nativeElement.close();
      this.avisos.ok('Niveles guardados.');
      this.productor.invalidar();
      await this.cargar();
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { niveles: mensajeError(e) });
    } finally {
      this.ocupado.set(false);
    }
  }

  protected abrirCerrar(n: NodoProductor): void {
    this.errores.set({});
    this.aCerrar.set(n);
    this.fechaCierre.set(hoyLocal());
    this.motivoCierre.set('');
    this.dlgCerrar()?.nativeElement.showModal();
  }
  protected async cerrarNodo(): Promise<void> {
    const n = this.aCerrar();
    if (!n) return;
    this.ocupado.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ expedientesAbiertos: number }>(`/api/estructura/nodos/${n.id}/cerrar`,
        { fecha: this.fechaCierre() || null, motivo: this.motivoCierre().trim() }));
      this.dlgCerrar()?.nativeElement.close();
      this.avisos.ok(r.expedientesAbiertos
        ? `Vigencia cerrada. Tiene ${r.expedientesAbiertos} expediente(s) abierto(s): conservan este productor; reasígnelos si corresponde.`
        : 'Vigencia cerrada.');
      this.productor.invalidar();
      await this.cargar(n.id);
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
    } finally {
      this.ocupado.set(false);
    }
  }

  protected async abrirSeries(n: NodoProductor): Promise<void> {
    this.aSeries.set(n);
    this.textoSerie.set('');
    if (!this.todasSeries().length) {
      try {
        this.todasSeries.set((await firstValueFrom(this.http.get<Nodo[]>('/api/clasificacion'))).filter((s) => s.activo));
      } catch (e) {
        this.avisos.error(mensajeError(e));
        return;
      }
    }
    this.seriesSel.set(this.todasSeries().filter((s) => n.series.includes(s.codigo)).map((s) => s.id));
    this.dlgSeries()?.nativeElement.showModal();
  }
  protected marcarSerie(id: string, si: boolean): void {
    this.seriesSel.update((l) => (si ? [...l, id] : l.filter((x) => x !== id)));
  }
  protected async guardarSeries(): Promise<void> {
    const n = this.aSeries();
    if (!n) return;
    this.ocupado.set(true);
    try {
      await firstValueFrom(this.http.put(`/api/estructura/nodos/${n.id}/series`, this.seriesSel()));
      this.dlgSeries()?.nativeElement.close();
      this.avisos.ok('Series guardadas.');
      await this.cargar(n.id);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.ocupado.set(false);
    }
  }

  protected async cambiarModelo(m: ModeloProductor): Promise<void> {
    const antes = this.modelo();
    if (m === antes) return;
    if (!await preguntar(`¿Cambiar el modelo a «${NOMBRE_MODELO[m]}»? Desde ahora se exigirá a todo documento y expediente nuevo.`)) {
      // La lista ya muestra lo elegido: se pasa por ese valor y se vuelve al anterior para que la pantalla lo refleje.
      this.datos.update((d) => (d ? { ...d, modelo: m } : d));
      setTimeout(() => this.datos.update((d) => (d ? { ...d, modelo: antes } : d)));
      return;
    }
    try {
      await firstValueFrom(this.http.put('/api/parametros/archivo.modelo_productor', { valor: m }));
      this.datos.update((d) => (d ? { ...d, modelo: m } : d));
      this.productor.invalidar();
      this.avisos.ok('Modelo actualizado.');
      if (this.gestiona) await this.cargarPendientes();
    } catch (e) {
      this.avisos.error(mensajeError(e));
      this.datos.update((d) => (d ? { ...d, modelo: antes } : d));
    }
  }

  protected marcar(id: string, si: boolean): void {
    this.marcados.update((l) => (si ? [...l, id] : l.filter((x) => x !== id)));
  }
  protected marcarTodos(si: boolean): void {
    this.marcados.set(si ? this.filasPend().map((x) => x.id) : []);
  }
  protected async asignar(): Promise<void> {
    this.ocupado.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ asignados: number }>('/api/estructura/asignar', {
        tipo: this.tipoPend(), ids: this.marcados(), areaProductoraId: this.asigArea() || null, procesoProductorId: this.asigProceso() || null,
      }));
      this.avisos.ok(`Productor asignado a ${r.asignados} ${this.tipoPend() === 'Expediente' ? 'expediente(s) y sus documentos' : 'documento(s)'}.`);
      await Promise.all([this.cargarPendientes(), this.cargar()]);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.ocupado.set(false);
    }
  }
}
