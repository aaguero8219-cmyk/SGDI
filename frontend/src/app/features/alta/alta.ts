import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ConfiguracionService } from '@core/configuracion.service';
import { mensajeError } from '@core/interceptor';
import { Icono } from '@shared/icono';

import { preguntar } from '@shared/pregunta';
interface UnidadS { codigo: string; nombre: string; padre: string | null; }
interface SerieS { codigo: string; nombre: string; tipo: 'Seccion' | 'Serie' | 'Subserie'; padre: string | null; unidad: string | null; gestion: number; central: number;
  disposicion: 'Conservacion' | 'Eliminacion' | 'Seleccion'; nivel: string; justificacion: string | null; }
interface TipoS { codigo: string; nombre: string; }
interface PlantillaS { codigo: string; nombre: string; tipoDocumental: string; descripcion: string; cuerpo: string; }
interface Sector { codigo: string; nombre: string; descripcion: string; icono: string; unidades: UnidadS[]; cuadro: SerieS[]; tipos: TipoS[]; plantillas: PlantillaS[]; }
interface SectorResumen { codigo: string; nombre: string; descripcion: string; icono: string; unidades: number; series: number; plantillas: number; }
interface Rol { codigo: string; nombre: string; descripcion: string | null; categoria: string | null; }
interface Estado { completada: string | null; instalacionNueva: boolean; empresa: string; documentos: number; expedientes: number; usuarios: number; sectores: SectorResumen[]; roles: Rol[]; }
interface UsuarioF { nombreCompleto: string; correo: string; cargo: string; unidad: string; roles: string[]; }
interface Resultado { unidades: number; series: number; tipos: number; plantillas: number; usuarios: { nombreCompleto: string; nombreUsuario: string; correo: string; contrasenaTemporal: string }[]; avisos: string[]; }

const PASOS = ['Institución', 'Estructura', 'Clasificación', 'Plantillas', 'Personas', 'Revisar'];
const DISP: Record<string, string> = { Conservacion: 'Conservación', Eliminacion: 'Eliminación', Seleccion: 'Selección' };

/**
 * Asistente de alta de una institución: elige un sector y ajusta la estructura, el cuadro de clasificación, las
 * plantillas y las cuentas iniciales; al final aplica todo de una vez y entrega las contraseñas temporales.
 */
@Component({
  selector: 'app-alta',
  imports: [FormsModule, RouterLink, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Administración</div><h1>Alta de la institución</h1>
        <p>Deje lista una institución nueva en minutos: estructura, cuadro de clasificación, plantillas y cuentas, a partir de un modelo por sector que puede ajustar.</p></div>
    </div>

    @if (estado(); as e) {
      @if (resultado(); as r) {
        <section class="tarjeta al-listo">
          <span class="al-listo-ico"><app-icono nombre="circle-check" [tam]="30" /></span>
          <h2>¡{{ nombre() }} está lista!</h2>
          <p>Se aplicaron {{ r.unidades }} unidades, {{ r.series }} series y subseries, {{ r.tipos }} tipos documentales y {{ r.plantillas }} plantillas nuevas.</p>
          @for (a of r.avisos; track a) { <div class="aviso-banda aviso"><app-icono nombre="info" />{{ a }}</div> }
          @if (r.usuarios.length) {
            <div class="aviso-banda aviso" role="note"><app-icono nombre="key-round" /><div><b>Copie o descargue estas contraseñas ahora:</b> no se vuelven a mostrar. Cada persona deberá cambiarla en su primer ingreso.</div></div>
            <div class="tabla-envoltura"><table class="tabla">
              <thead><tr><th>Persona</th><th>Usuario</th><th>Correo</th><th>Contraseña temporal</th></tr></thead>
              <tbody>@for (u of r.usuarios; track u.nombreUsuario) { <tr><td>{{ u.nombreCompleto }}</td><td class="mono">{{ u.nombreUsuario }}</td><td>{{ u.correo }}</td><td class="mono">{{ u.contrasenaTemporal }}</td></tr> }</tbody>
            </table></div>
            <div class="fila-acciones"><button class="btn sec" type="button" (click)="descargarCuentas()"><app-icono nombre="download" [tam]="16" />Descargar cuentas (CSV)</button></div>
          }
          <div class="al-siguientes">
            <a routerLink="/estructura" class="al-sig"><app-icono nombre="network" /><span><b>Revisar la estructura</b><small>Responsables y niveles</small></span></a>
            <a routerLink="/clasificacion" class="al-sig"><app-icono nombre="folder-tree" /><span><b>Cuadro de clasificación</b><small>Validar plazos con la comisión</small></span></a>
            <a routerLink="/plantillas" class="al-sig"><app-icono nombre="file-text" /><span><b>Plantillas</b><small>Subir el membrete en Word</small></span></a>
            <a routerLink="/preparacion" class="al-sig"><app-icono nombre="badge-check" /><span><b>Preparación para producción</b><small>Correo, firma y respaldos</small></span></a>
          </div>
        </section>
      } @else {
        @if (e.completada) { <div class="aviso-banda aviso" style="margin-bottom:1rem"><app-icono nombre="info" /><div>El asistente ya se aplicó el {{ e.completada }}. Puede volver a usarlo para agregar unidades, series, plantillas o cuentas; lo existente se actualiza y no se borra nada.</div></div> }

        <ol class="al-pasos" aria-label="Pasos del asistente">
          @for (p of pasos; track p; let i = $index) {
            <li [class.hecho]="i < paso()" [class.actual]="i === paso()"><button type="button" (click)="ir(i)" [disabled]="i > 0 && !sector()" [attr.aria-current]="i === paso() ? 'step' : null">
              <span>@if (i < paso()) { <app-icono nombre="check" [tam]="14" /> } @else { {{ i + 1 }} }</span>{{ p }}</button></li>
          }
        </ol>

        <section class="tarjeta al-cuerpo">
          @switch (paso()) {
            @case (0) {
              <h2>¿Qué tipo de institución es?</h2>
              <p class="tenue">El sector define la estructura, las series con sus plazos y las plantillas de partida. Todo se puede cambiar en los pasos siguientes.</p>
              <div class="al-sectores" role="radiogroup" aria-label="Sector">
                @for (s of e.sectores; track s.codigo) {
                  <button type="button" class="al-sector" role="radio" [attr.aria-checked]="sector()?.codigo === s.codigo" [class.activo]="sector()?.codigo === s.codigo" (click)="elegir(s.codigo)">
                    <span class="al-sector-ico"><app-icono [nombre]="s.icono" [tam]="22" /></span>
                    <b>{{ s.nombre }}</b><small>{{ s.descripcion }}</small>
                    <span class="al-sector-num">{{ s.unidades }} unidades · {{ s.series }} series · {{ s.plantillas }} plantillas</span>
                  </button>
                }
              </div>
              <div class="rejilla r-2" style="margin-top:1.2rem">
                <div class="campo"><label for="al-nombre">Nombre de la institución</label><input id="al-nombre" [ngModel]="nombre()" (ngModelChange)="nombre.set($event)" maxlength="120" /></div>
                <div class="campo"><label for="al-siglas">Siglas (opcional)</label><input id="al-siglas" [ngModel]="siglas()" (ngModelChange)="siglas.set($event)" maxlength="20" /></div>
                <div class="campo"><label for="al-c1">Color principal</label><div class="al-color"><input id="al-c1" type="color" [ngModel]="color1()" (ngModelChange)="color1.set($event)" /><code>{{ color1() }}</code></div></div>
                <div class="campo"><label for="al-c2">Color de acento</label><div class="al-color"><input id="al-c2" type="color" [ngModel]="color2()" (ngModelChange)="color2.set($event)" /><code>{{ color2() }}</code></div></div>
              </div>
              @if (e.instalacionNueva) {
                <label class="al-check"><input type="checkbox" [ngModel]="reemplazar()" (ngModelChange)="reemplazar.set($event)" />
                  <span><b>Reemplazar la configuración de ejemplo</b><small>La instalación todavía no tiene documentos: las unidades y series de ejemplo que no estén en el modelo se desactivan.</small></span></label>
              } @else {
                <div class="aviso-banda" style="margin-top:1rem"><app-icono nombre="info" /><div>Ya hay {{ e.documentos }} documentos y {{ e.expedientes }} expedientes: el asistente solo agrega y actualiza, no desactiva lo existente.</div></div>
              }
            }
            @case (1) {
              <div class="al-cab"><div><h2>Estructura orgánica</h2><p class="tenue">Unidades administrativas y de quién depende cada una. Cada unidad se vuelve un área productora del fondo.</p></div>
                <button class="btn sec" type="button" (click)="agregarUnidad()"><app-icono nombre="plus" [tam]="16" />Agregar unidad</button></div>
              <div class="tabla-envoltura"><table class="tabla al-tabla">
                <thead><tr><th style="width:8rem">Código</th><th>Nombre</th><th style="width:14rem">Depende de</th><th style="width:3rem"><span class="sr">Quitar</span></th></tr></thead>
                <tbody>
                  @for (u of unidades(); track $index; let i = $index) {
                    <tr>
                      <td><input [attr.aria-label]="'Código de la unidad ' + (i + 1)" [ngModel]="u.codigo" (ngModelChange)="editarUnidad(i, 'codigo', $event)" maxlength="30" /></td>
                      <td><input [attr.aria-label]="'Nombre de la unidad ' + (i + 1)" [ngModel]="u.nombre" (ngModelChange)="editarUnidad(i, 'nombre', $event)" maxlength="150" /></td>
                      <td><select [attr.aria-label]="'Unidad superior de ' + u.nombre" [ngModel]="u.padre ?? ''" (ngModelChange)="editarUnidad(i, 'padre', $event || null)">
                        <option value="">— Ninguna (nivel superior) —</option>
                        @for (o of unidades(); track $index) { @if (o.codigo !== u.codigo) { <option [value]="o.codigo">{{ o.codigo }} · {{ o.nombre }}</option> } }
                      </select></td>
                      <td><button class="btn fantasma icono" type="button" (click)="quitarUnidad(i)" [attr.aria-label]="'Quitar ' + u.nombre"><app-icono nombre="trash-2" [tam]="16" /></button></td>
                    </tr>
                  }
                </tbody>
              </table></div>
            }
            @case (2) {
              <div class="al-cab"><div><h2>Cuadro de clasificación</h2><p class="tenue">Secciones, series y subseries con su unidad responsable, plazos de retención (años en gestión y en central), disposición final y nivel de acceso.</p></div>
                <div class="fila-acciones"><button class="btn sec" type="button" (click)="agregarSerie('Seccion')"><app-icono nombre="plus" [tam]="16" />Sección</button>
                  <button class="btn sec" type="button" (click)="agregarSerie('Serie')"><app-icono nombre="plus" [tam]="16" />Serie</button></div></div>
              <div class="aviso-banda" style="margin-bottom:.8rem"><app-icono nombre="info" /><div>Los plazos son una referencia: valídelos con la comisión de selección y eliminación documental antes de aplicar la primera eliminación.</div></div>
              <div class="tabla-envoltura"><table class="tabla al-tabla al-cuadro">
                <thead><tr><th>Código</th><th>Nombre</th><th>Tipo</th><th>Dentro de</th><th>Unidad</th><th title="Años en el archivo de gestión">Gestión</th><th title="Años en el archivo central">Central</th><th>Disposición</th><th>Acceso</th><th><span class="sr">Quitar</span></th></tr></thead>
                <tbody>
                  @for (n of cuadro(); track $index; let i = $index) {
                    <tr [class.al-seccion]="n.tipo === 'Seccion'">
                      <td><input [attr.aria-label]="'Código ' + (i + 1)" [ngModel]="n.codigo" (ngModelChange)="editarSerie(i, 'codigo', $event)" maxlength="30" /></td>
                      <td><input [attr.aria-label]="'Nombre ' + (i + 1)" [ngModel]="n.nombre" (ngModelChange)="editarSerie(i, 'nombre', $event)" maxlength="200" [style.padding-left.rem]="n.tipo === 'Seccion' ? 0.5 : n.tipo === 'Serie' ? 1.2 : 2" /></td>
                      <td><select [attr.aria-label]="'Tipo de ' + n.codigo" [ngModel]="n.tipo" (ngModelChange)="editarSerie(i, 'tipo', $event)"><option value="Seccion">Sección</option><option value="Serie">Serie</option><option value="Subserie">Subserie</option></select></td>
                      <td><select [attr.aria-label]="'Dentro de, para ' + n.codigo" [ngModel]="n.padre ?? ''" (ngModelChange)="editarSerie(i, 'padre', $event || null)">
                        <option value="">—</option>
                        @for (o of cuadro(); track $index) { @if (o.codigo !== n.codigo && o.tipo !== 'Subserie') { <option [value]="o.codigo">{{ o.codigo }}</option> } }
                      </select></td>
                      <td><select [attr.aria-label]="'Unidad de ' + n.codigo" [ngModel]="n.unidad ?? ''" (ngModelChange)="editarSerie(i, 'unidad', $event || null)">
                        <option value="">{{ n.tipo === 'Seccion' ? '—' : 'La de la sección' }}</option>
                        @for (u of unidades(); track $index) { <option [value]="u.codigo">{{ u.codigo }}</option> }
                      </select></td>
                      @if (n.tipo === 'Seccion') { <td colspan="4" class="tenue al-nota">Agrupa series; no lleva plazos.</td> }
                      @else {
                        <td><input type="number" min="0" max="100" [attr.aria-label]="'Años en gestión de ' + n.codigo" [ngModel]="n.gestion" (ngModelChange)="editarSerie(i, 'gestion', +$event)" /></td>
                        <td><input type="number" min="0" max="100" [attr.aria-label]="'Años en central de ' + n.codigo" [ngModel]="n.central" (ngModelChange)="editarSerie(i, 'central', +$event)" /></td>
                        <td><select [attr.aria-label]="'Disposición de ' + n.codigo" [ngModel]="n.disposicion" (ngModelChange)="editarSerie(i, 'disposicion', $event)">
                          @for (d of disposiciones; track d) { <option [value]="d">{{ disp[d] }}</option> }</select></td>
                        <td><select [attr.aria-label]="'Acceso de ' + n.codigo" [ngModel]="n.nivel" (ngModelChange)="editarSerie(i, 'nivel', $event)">
                          @for (v of niveles; track v) { <option [value]="v">{{ v }}</option> }</select></td>
                      }
                      <td><button class="btn fantasma icono" type="button" (click)="quitarSerie(i)" [attr.aria-label]="'Quitar ' + n.codigo"><app-icono nombre="trash-2" [tam]="16" /></button></td>
                    </tr>
                  }
                </tbody>
              </table></div>
            }
            @case (3) {
              <h2>Plantillas y tipos documentales</h2>
              <p class="tenue">Modelos de redacción del sector. Oficio, memorando y acta ya vienen con el sistema. Después puede subir el membrete en Word a cada plantilla.</p>
              <div class="al-plantillas">
                @for (p of sector()?.plantillas ?? []; track p.codigo) {
                  <label class="al-plantilla" [class.activo]="plantillas().includes(p.codigo)">
                    <input type="checkbox" [ngModel]="plantillas().includes(p.codigo)" (ngModelChange)="alternarPlantilla(p.codigo)" />
                    <span><b>{{ p.nombre }}</b><small>{{ p.descripcion }}</small><pre>{{ p.cuerpo }}</pre></span>
                  </label>
                }
              </div>
              <h3 style="margin-top:1.4rem">Tipos documentales que se agregan</h3>
              <div class="al-chips">
                @for (t of tipos(); track t.codigo; let i = $index) {
                  <span class="al-chip"><code>{{ t.codigo }}</code>{{ t.nombre }}<button type="button" (click)="quitarTipo(i)" [attr.aria-label]="'Quitar ' + t.nombre"><app-icono nombre="x" [tam]="12" /></button></span>
                }
                <form class="al-chip-nuevo" (ngSubmit)="agregarTipo()">
                  <input aria-label="Código del tipo" placeholder="Código" maxlength="10" name="tc" [ngModel]="tipoCodigo()" (ngModelChange)="tipoCodigo.set($event)" />
                  <input aria-label="Nombre del tipo" placeholder="Nombre" maxlength="80" name="tn" [ngModel]="tipoNombre()" (ngModelChange)="tipoNombre.set($event)" />
                  <button class="btn sec" type="submit" [disabled]="!tipoCodigo().trim() || !tipoNombre().trim()"><app-icono nombre="plus" [tam]="14" />Agregar</button>
                </form>
              </div>
            }
            @case (4) {
              <div class="al-cab"><div><h2>Personas</h2><p class="tenue">Cuentas iniciales con su unidad y roles. Reciben una contraseña temporal que deben cambiar al ingresar. Puede pegar una lista desde Excel.</p></div>
                <button class="btn sec" type="button" (click)="agregarUsuario()"><app-icono nombre="user-plus" [tam]="16" />Agregar persona</button></div>
              <details class="al-pegar"><summary><app-icono nombre="upload" [tam]="14" />Pegar una lista (nombre, correo, cargo, código de unidad)</summary>
                <textarea rows="4" aria-label="Lista de personas" placeholder="Ana Mora	ana.mora@institucion.go.cr	Jefa de Archivo	ARC" [ngModel]="pegado()" (ngModelChange)="pegado.set($event)"></textarea>
                <button class="btn sec" type="button" (click)="importarPegado()" [disabled]="!pegado().trim()">Agregar a la lista</button></details>
              @if (!usuarios().length) { <p class="tenue al-vacio">Todavía no hay personas. Las cuentas también se pueden crear después en Usuarios.</p> }
              @for (u of usuarios(); track $index; let i = $index) {
                <div class="al-persona">
                  <div class="rejilla r-4">
                    <div class="campo"><label [for]="'au-n' + i">Nombre completo</label><input [id]="'au-n' + i" [ngModel]="u.nombreCompleto" (ngModelChange)="editarUsuario(i, 'nombreCompleto', $event)" /></div>
                    <div class="campo"><label [for]="'au-c' + i">Correo</label><input [id]="'au-c' + i" type="email" [ngModel]="u.correo" (ngModelChange)="editarUsuario(i, 'correo', $event)" /></div>
                    <div class="campo"><label [for]="'au-g' + i">Cargo</label><input [id]="'au-g' + i" [ngModel]="u.cargo" (ngModelChange)="editarUsuario(i, 'cargo', $event)" /></div>
                    <div class="campo"><label [for]="'au-u' + i">Unidad</label><select [id]="'au-u' + i" [ngModel]="u.unidad" (ngModelChange)="editarUsuario(i, 'unidad', $event)">
                      <option value="">—</option>@for (x of unidades(); track $index) { <option [value]="x.codigo">{{ x.codigo }} · {{ x.nombre }}</option> }</select></div>
                  </div>
                  <div class="al-roles" role="group" [attr.aria-label]="'Roles de ' + (u.nombreCompleto || 'la persona')">
                    @for (r of rolesSugeridos(); track r.codigo) {
                      <label class="al-rol" [class.activo]="u.roles.includes(r.codigo)" [title]="r.descripcion ?? ''"><input type="checkbox" [ngModel]="u.roles.includes(r.codigo)" (ngModelChange)="alternarRol(i, r.codigo)" />{{ r.nombre }}</label>
                    }
                    <button class="btn fantasma icono al-quitar" type="button" (click)="quitarUsuario(i)" [attr.aria-label]="'Quitar a ' + (u.nombreCompleto || 'la persona')"><app-icono nombre="trash-2" [tam]="16" /></button>
                  </div>
                </div>
              }
            }
            @case (5) {
              <h2>Revisar y aplicar</h2>
              <p class="tenue">Esto es lo que se va a configurar en {{ nombre() }}. Se aplica todo junto: si algo falla, no se cambia nada.</p>
              <div class="al-resumen">
                <div><app-icono nombre="building-2" /><b class="al-texto">{{ sector()?.nombre }}</b><small>Sector</small></div>
                <div><app-icono nombre="network" /><b>{{ unidades().length }}</b><small>Unidades</small></div>
                <div><app-icono nombre="folder-tree" /><b>{{ totalSeries() }}</b><small>Series y subseries en {{ cuadro().length - totalSeries() }} secciones</small></div>
                <div><app-icono nombre="file-text" /><b>{{ plantillas().length }}</b><small>Plantillas · {{ tipos().length }} tipos documentales</small></div>
                <div><app-icono nombre="users" /><b>{{ usuarios().length }}</b><small>Cuentas nuevas</small></div>
                <div><app-icono nombre="sliders-horizontal" /><span><span class="al-muestra" [style.background]="color1()"></span><span class="al-muestra" [style.background]="color2()"></span></span><small>Colores</small></div>
              </div>
              @if (reemplazar()) { <div class="aviso-banda aviso"><app-icono nombre="triangle-alert" /><div>Se desactivarán las unidades y series de ejemplo que no estén en este modelo.</div></div> }
            }
          }
          @if (error()) { <div class="aviso-banda error" role="alert" style="margin-top:1rem"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
          <div class="al-nav">
            <button class="btn sec" type="button" (click)="ir(paso() - 1)" [disabled]="paso() === 0"><app-icono nombre="arrow-left" [tam]="16" />Anterior</button>
            @if (paso() < pasos.length - 1) {
              <button class="btn" type="button" (click)="ir(paso() + 1)" [disabled]="!sector() || !nombre().trim()">Siguiente<app-icono nombre="arrow-right" [tam]="16" /></button>
            } @else {
              <button class="btn" type="button" (click)="aplicar()" [disabled]="aplicando()"><app-icono nombre="rocket" [tam]="16" />{{ aplicando() ? 'Aplicando…' : 'Aplicar configuración' }}</button>
            }
          </div>
        </section>
      }
    } @else if (error()) {
      <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div>
    }
  `,
})
export class Alta {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfiguracionService);

  protected readonly pasos = PASOS;
  protected readonly disp = DISP;
  protected readonly disposiciones = Object.keys(DISP);
  protected readonly niveles = ['PUB', 'INT', 'CON', 'RES'];
  protected readonly estado = signal<Estado | null>(null);
  protected readonly sector = signal<Sector | null>(null);
  protected readonly paso = signal(0);
  protected readonly nombre = signal('');
  protected readonly siglas = signal('');
  protected readonly color1 = signal('#1d4ed8');
  protected readonly color2 = signal('#c9a84c');
  protected readonly reemplazar = signal(true);
  protected readonly unidades = signal<UnidadS[]>([]);
  protected readonly cuadro = signal<SerieS[]>([]);
  protected readonly tipos = signal<TipoS[]>([]);
  protected readonly plantillas = signal<string[]>([]);
  protected readonly usuarios = signal<UsuarioF[]>([]);
  protected readonly tipoCodigo = signal('');
  protected readonly tipoNombre = signal('');
  protected readonly pegado = signal('');
  protected readonly aplicando = signal(false);
  protected readonly error = signal('');
  protected readonly resultado = signal<Resultado | null>(null);

  protected readonly totalSeries = computed(() => this.cuadro().filter((n) => n.tipo !== 'Seccion').length);
  protected readonly rolesSugeridos = computed(() => this.estado()?.roles.filter((r) => r.codigo !== 'administrador' && r.codigo !== 'seguridad') ?? []);

  constructor() {
    firstValueFrom(this.http.get<Estado>('/api/alta')).then((e) => {
      this.estado.set(e);
      this.nombre.set(e.empresa === 'Empresa' ? '' : e.empresa);
      this.reemplazar.set(e.instalacionNueva);
      const c = getComputedStyle(document.documentElement);
      const azul = c.getPropertyValue('--azul').trim();
      if (/^#[0-9a-f]{6}$/i.test(azul)) this.color1.set(azul);
    }).catch((e) => this.error.set(mensajeError(e)));
  }

  protected async elegir(codigo: string): Promise<void> {
    this.error.set('');
    try {
      const s = await firstValueFrom(this.http.get<Sector>(`/api/alta/sectores/${codigo}`));
      this.sector.set(s);
      this.unidades.set(s.unidades.map((u) => ({ ...u })));
      this.cuadro.set(s.cuadro.map((n) => ({ ...n })));
      this.tipos.set(s.tipos.map((t) => ({ ...t })));
      this.plantillas.set(s.plantillas.map((p) => p.codigo));
    } catch (e) { this.error.set(mensajeError(e)); }
  }

  protected ir(i: number): void {
    if (i < 0 || i >= PASOS.length) return;
    if (i > 0 && (!this.sector() || !this.nombre().trim())) { this.error.set('Elija el sector y escriba el nombre de la institución.'); return; }
    this.error.set('');
    this.paso.set(i);
    document.querySelector('.al-cuerpo')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  // ── Estructura ──
  protected editarUnidad(i: number, campo: keyof UnidadS, valor: string | null): void {
    const antes = this.unidades()[i].codigo;
    const v = campo === 'codigo' ? (valor ?? '').toUpperCase() : valor;
    this.unidades.update((l) => l.map((u, j) => (j === i ? { ...u, [campo]: v } : campo === 'codigo' && u.padre === antes ? { ...u, padre: v } : u)));
    if (campo === 'codigo') this.cuadro.update((l) => l.map((n) => (n.unidad === antes ? { ...n, unidad: v } : n)));
  }
  protected agregarUnidad(): void { this.unidades.update((l) => [...l, { codigo: '', nombre: '', padre: l[0]?.codigo ?? null }]); }
  protected quitarUnidad(i: number): void {
    const c = this.unidades()[i].codigo;
    this.unidades.update((l) => l.filter((_, j) => j !== i).map((u) => (u.padre === c ? { ...u, padre: null } : u)));
    this.cuadro.update((l) => l.map((n) => (n.unidad === c ? { ...n, unidad: null } : n)));
  }

  // ── Cuadro ──
  protected editarSerie(i: number, campo: keyof SerieS, valor: unknown): void {
    const antes = this.cuadro()[i].codigo;
    const v = campo === 'codigo' ? String(valor ?? '').toUpperCase() : valor;
    this.cuadro.update((l) => l.map((n, j) => (j === i ? { ...n, [campo]: v } : campo === 'codigo' && n.padre === antes ? { ...n, padre: v as string } : n)));
  }
  protected agregarSerie(tipo: 'Seccion' | 'Serie'): void {
    const seccion = [...this.cuadro()].reverse().find((n) => n.tipo === 'Seccion')?.codigo ?? null;
    this.cuadro.update((l) => [...l, { codigo: '', nombre: '', tipo, padre: tipo === 'Serie' ? seccion : null, unidad: null, gestion: tipo === 'Serie' ? 5 : 0,
      central: tipo === 'Serie' ? 10 : 0, disposicion: 'Conservacion', nivel: 'INT', justificacion: null }]);
  }
  protected async quitarSerie(i: number): Promise<void> {
    const c = this.cuadro()[i].codigo;
    const hijos = this.cuadro().filter((n) => n.padre === c).length;
    if (hijos && !await preguntar(`${c} tiene ${hijos} elemento(s) dentro, que también se quitarán. ¿Continuar?`)) return;
    const quitar = new Set([c]);
    let creció = true;
    while (creció) { creció = false; for (const n of this.cuadro()) if (n.padre && quitar.has(n.padre) && !quitar.has(n.codigo)) { quitar.add(n.codigo); creció = true; } }
    this.cuadro.update((l) => l.filter((n, j) => j !== i && !quitar.has(n.codigo)));
  }

  // ── Plantillas y tipos ──
  protected alternarPlantilla(c: string): void { this.plantillas.update((l) => (l.includes(c) ? l.filter((x) => x !== c) : [...l, c])); }
  protected agregarTipo(): void {
    const codigo = this.tipoCodigo().trim().toUpperCase();
    if (!codigo || this.tipos().some((t) => t.codigo === codigo)) return;
    this.tipos.update((l) => [...l, { codigo, nombre: this.tipoNombre().trim() }]);
    this.tipoCodigo.set(''); this.tipoNombre.set('');
  }
  protected quitarTipo(i: number): void { this.tipos.update((l) => l.filter((_, j) => j !== i)); }

  // ── Personas ──
  protected agregarUsuario(): void { this.usuarios.update((l) => [...l, { nombreCompleto: '', correo: '', cargo: '', unidad: '', roles: ['colaborador'] }]); }
  protected editarUsuario(i: number, campo: 'nombreCompleto' | 'correo' | 'cargo' | 'unidad', valor: string): void {
    this.usuarios.update((l) => l.map((u, j) => (j === i ? { ...u, [campo]: valor } : u)));
  }
  protected alternarRol(i: number, r: string): void {
    this.usuarios.update((l) => l.map((u, j) => (j === i ? { ...u, roles: u.roles.includes(r) ? u.roles.filter((x) => x !== r) : [...u.roles, r] } : u)));
  }
  protected quitarUsuario(i: number): void { this.usuarios.update((l) => l.filter((_, j) => j !== i)); }
  /** Filas copiadas de Excel (tabulador) o CSV (coma o punto y coma): nombre, correo, cargo, unidad. */
  protected importarPegado(): void {
    const codigos = new Set(this.unidades().map((u) => u.codigo));
    const nuevas = this.pegado().split(/\r?\n/).map((f) => f.split(/\t|;|,/).map((x) => x.trim())).filter((c) => c.length >= 2 && c[1].includes('@'))
      .map(([nombreCompleto, correo, cargo = '', unidad = '']) => ({ nombreCompleto, correo, cargo, unidad: codigos.has(unidad.toUpperCase()) ? unidad.toUpperCase() : '', roles: ['colaborador'] }));
    if (!nuevas.length) { this.error.set('No se reconoció ninguna fila: use nombre, correo, cargo y código de unidad, separados por tabulador, coma o punto y coma.'); return; }
    this.error.set('');
    this.usuarios.update((l) => [...l, ...nuevas]);
    this.pegado.set('');
  }

  protected async aplicar(): Promise<void> {
    const s = this.sector();
    if (!s) return;
    this.aplicando.set(true);
    this.error.set('');
    try {
      const r = await firstValueFrom(this.http.post<Resultado>('/api/alta', {
        institucion: { nombre: this.nombre().trim(), siglas: this.siglas().trim() || null, colorPrimario: this.color1(), colorSecundario: this.color2() },
        sector: s.codigo, unidades: this.unidades(), cuadro: this.cuadro(), tipos: this.tipos(), plantillas: this.plantillas(),
        usuarios: this.usuarios().filter((u) => u.correo.trim()).map((u) => ({ ...u, unidad: u.unidad || null })), reemplazarEjemplo: this.reemplazar(),
      }));
      this.resultado.set(r);
      await this.config.refrescar();
      window.scrollTo({ top: 0, behavior: 'smooth' });
    } catch (e) { this.error.set(mensajeError(e)); } finally { this.aplicando.set(false); }
  }

  protected descargarCuentas(): void {
    const r = this.resultado();
    if (!r) return;
    const q = (x: string) => `"${x.replace(/"/g, '""')}"`;
    const csv = ['Nombre;Usuario;Correo;Contraseña temporal', ...r.usuarios.map((u) => [u.nombreCompleto, u.nombreUsuario, u.correo, u.contrasenaTemporal].map(q).join(';'))].join('\r\n');
    const a = document.createElement('a');
    a.href = URL.createObjectURL(new Blob(['﻿' + csv], { type: 'text/csv;charset=utf-8' }));
    a.download = 'cuentas-iniciales.csv';
    a.click();
    URL.revokeObjectURL(a.href);
  }
}
