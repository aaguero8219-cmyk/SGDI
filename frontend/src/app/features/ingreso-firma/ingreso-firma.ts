import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { FechaPipe, HacePipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { pedirTexto, preguntar } from '@shared/pregunta';

interface Paso { clave: string; titulo: string; estado: 'ok' | 'pendiente' | 'aviso'; detalle: string; enlace: string | null; }
interface EstadoIngreso {
  rubrica: { url: string; configurada: boolean; conSecreto: boolean; errorMetadatos: string | null };
  retornos: { personal: string; portal: string };
  parametros: {
    ingreso: boolean; portal: boolean; soloFirma: boolean; agente: boolean; roles: string[]; unidades: string[]; desde: string | null; desdeValida: boolean;
    rolesDesconocidos: string[]; unidadesDesconocidas: string[];
  };
  cuentas: { activas: number; sinIdentificacion: number; vinculadas: number; pendientes: number; exigidas: number; exigidasSinCedula: number };
  ultimoIngreso: string | null;
  probar: string | null;
  pasos: Paso[];
}
interface Vinculo {
  id: string; usuarioId: string; usuario: string; nombreCuenta: string; unidad: string | null; nombreCertificado: string; identificacion: string;
  serieCertificado: string | null; estado: string; creadoEn: string;
}
interface Intento { id: string; identificacion: string; nombreCertificado: string; medio: string; veces: number; primeroEn: string; ultimoEn: string; }
interface CuentaSinCedula { id: string; nombreUsuario: string; nombreCompleto: string; correo: string; unidad: string | null; }
interface MesAdopcion { mes: string; firma: number; contrasena: number; otro: number; personasFirma: number; personas: number; }
interface UnidadAdopcion { unidad: string; ingresos: number; firma: number; contrasena: number; otro: number; personas: number; soloFirma: number; usaContrasena: number; }
interface Adopcion { desde: string; meses: number; total: number; firma: number; contrasena: number; otro: number; porcentajeFirma: number; porMes: MesAdopcion[]; porUnidad: UnidadAdopcion[]; }

const MESES = ['ene', 'feb', 'mar', 'abr', 'may', 'jun', 'jul', 'ago', 'sep', 'oct', 'nov', 'dic'];

/**
 * Puesta en marcha del ingreso con firma digital (RÚBRICA): qué paso falta, las direcciones de retorno para registrar en
 * RÚBRICA, los vínculos de firma por aprobar y cuánto se usa ya la firma frente a la contraseña, por mes y por unidad.
 */
@Component({
  selector: 'app-ingreso-firma',
  imports: [FormsModule, RouterLink, Icono, Vacio, HacePipe, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .disposicion { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: 1.2rem; align-items: start; }
    @media (max-width: 1050px) { .disposicion { grid-template-columns: minmax(0, 1fr); } }
    .etapas { list-style: none; margin: 0; padding: 0; display: grid; gap: .2rem; }
    .paso { display: grid; grid-template-columns: auto minmax(0, 1fr) auto; gap: .7rem; align-items: start; padding: .7rem 0; border-bottom: 1px solid var(--borde-suave); }
    .paso:last-child { border-bottom: 0; }
    .paso p { margin: .15rem 0 0; font-size: .86rem; color: var(--texto-suave); }
    .marca { width: 26px; height: 26px; border-radius: 50%; display: grid; place-items: center; color: #fff; }
    .marca.ok { background: var(--ok); }
    .marca.pendiente { background: var(--texto-tenue); }
    .marca.aviso { background: var(--aviso); }
    .retorno { display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: .5rem; align-items: center; padding: .45rem .6rem; border: 1px solid var(--borde); border-radius: var(--r-md); margin-top: .4rem; }
    .retorno code { overflow-wrap: anywhere; font-size: .82rem; }
    .cifras { display: grid; grid-template-columns: repeat(auto-fit, minmax(130px, 1fr)); gap: .7rem; margin-bottom: 1rem; }
    .cifra { padding: .7rem .8rem; border: 1px solid var(--borde-suave); border-radius: var(--r-md); }
    .cifra b { display: block; font-size: 1.5rem; line-height: 1.1; }
    .cifra small { color: var(--texto-tenue); }
    .leyenda { display: flex; flex-wrap: wrap; gap: .9rem; font-size: .82rem; margin: .2rem 0 .6rem; }
    .leyenda span { display: inline-flex; align-items: center; gap: .35rem; }
    .muestra { width: 12px; height: 12px; border-radius: 3px; display: inline-block; }
    .s-firma { background: var(--azul); }
    .s-contrasena { background: var(--oro); }
    .s-otro { background: var(--borde); }
    .barras { display: grid; gap: .45rem; }
    .barra-fila { display: grid; grid-template-columns: 64px minmax(0, 1fr) 92px; gap: .6rem; align-items: center; font-size: .84rem; }
    .barra { display: flex; gap: 2px; height: 18px; border-radius: 4px; overflow: hidden; background: var(--fondo-suave); }
    .barra > i { display: block; height: 100%; }
    .barra-fila .dato { text-align: right; font-variant-numeric: tabular-nums; color: var(--texto-suave); }
    .vinc { display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: .7rem; padding: .7rem 0; border-bottom: 1px solid var(--borde-suave); }
    .vinc:last-child { border-bottom: 0; }
    .vinc dl { display: grid; grid-template-columns: auto minmax(0, 1fr); gap: .1rem .6rem; margin: .3rem 0 0; font-size: .84rem; }
    .vinc dt { color: var(--texto-tenue); }
    .vinc dd { margin: 0; }
    .acciones { display: flex; gap: .3rem; flex-wrap: wrap; align-items: start; }
    .num { text-align: right; font-variant-numeric: tabular-nums; }
    .invitar { display: grid; gap: .6rem; }
    .cuentas { list-style: none; margin: .5rem 0 0; padding: 0; display: grid; gap: .3rem; max-height: 320px; overflow: auto; }
    .cuentas button { width: 100%; text-align: left; display: grid; gap: .1rem; padding: .5rem .7rem; border: 1px solid var(--borde); border-radius: var(--r-md); background: var(--superficie); cursor: pointer; font: inherit; color: inherit; }
    .cuentas button:hover, .cuentas button:focus-visible { border-color: var(--azul); }
    .cuentas button[aria-pressed="true"] { border-color: var(--azul); box-shadow: 0 0 0 2px color-mix(in srgb, var(--azul) 25%, transparent); }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Seguridad y cumplimiento</div><h1>Ingreso con firma digital</h1>
        <p>Ponga en marcha el ingreso con la tarjeta de firma digital (RÚBRICA): vea qué paso falta, apruebe los vínculos de firma y mida cuánto se usa la firma frente a la contraseña antes de exigirla.</p></div>
      @if (estado()?.probar; as url) {
        <a class="btn" [href]="url"><app-icono nombre="fingerprint" [tam]="16" />Probar ingreso</a>
      }
    </div>

    @if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }

    <div class="disposicion">
      <section class="tarjeta">
        <div class="tarjeta-cab"><h2>Puesta en marcha</h2>
          @if (estado(); as e) { <small class="tenue">{{ listos() }} de {{ e.pasos.length }} listos</small> }</div>
        @if (estado(); as e) {
          <ul class="etapas">
            @for (p of e.pasos; track p.clave) {
              <li class="paso">
                <span class="marca" [class]="'marca ' + p.estado" [attr.aria-label]="p.estado === 'ok' ? 'Listo' : p.estado === 'aviso' ? 'Revisar' : 'Pendiente'">
                  <app-icono [nombre]="p.estado === 'ok' ? 'check' : p.estado === 'aviso' ? 'triangle-alert' : 'clock'" [tam]="14" /></span>
                <div><b>{{ p.titulo }}</b><p>{{ p.detalle }}</p></div>
                @if (p.enlace) { <a class="btn fantasma chico" [routerLink]="ruta(p.enlace)" [queryParams]="consulta(p.enlace)">Ir</a> }
              </li>
            }
          </ul>

          <h3 class="pequeno" style="margin:1rem 0 .2rem">Direcciones de retorno para registrar en RÚBRICA</h3>
          <p class="tenue pequeno" style="margin:0">En RÚBRICA › Ingreso con Firma Digital, la aplicación del sistema debe tener estas dos, escritas exactamente así.</p>
          <div class="retorno"><div><small class="tenue">Personal</small><br /><code>{{ e.retornos.personal }}</code></div>
            <button class="btn fantasma chico" type="button" (click)="copiar(e.retornos.personal)" aria-label="Copiar la dirección del personal"><app-icono nombre="copy" [tam]="14" />Copiar</button></div>
          <div class="retorno"><div><small class="tenue">Portal ciudadano</small><br /><code>{{ e.retornos.portal }}</code></div>
            <button class="btn fantasma chico" type="button" (click)="copiar(e.retornos.portal)" aria-label="Copiar la dirección del portal"><app-icono nombre="copy" [tam]="14" />Copiar</button></div>

          <h3 class="pequeno" style="margin:1rem 0 .4rem">Exigencia</h3>
          <ul class="pequeno" style="margin:0;padding-left:1.1rem;display:grid;gap:.25rem">
            <li>{{ e.parametros.soloFirma ? 'Todas las cuentas entran solo con firma digital (la administración conserva la contraseña de emergencia).' : 'La contraseña sigue habilitada para quien no tenga una exigencia.' }}</li>
            @if (!e.parametros.soloFirma) {
              <li>Por rol: {{ e.parametros.roles.length ? e.parametros.roles.join(', ') : 'ninguno' }}. Por unidad: {{ e.parametros.unidades.length ? e.parametros.unidades.join(', ') : 'ninguna' }}.
                @if (e.parametros.desde) { Desde el {{ fechaCorta(e.parametros.desde) }}. }</li>
            }
            @if (e.cuentas.exigidas) { <li>Alcanza a {{ e.cuentas.exigidas }} cuenta(s); {{ e.cuentas.exigidasSinCedula }} sin identificación.</li> }
          </ul>
          @if (e.parametros.rolesDesconocidos.length || e.parametros.unidadesDesconocidas.length || !e.parametros.desdeValida) {
            <div class="aviso-banda aviso pequeno" style="margin-top:.6rem"><app-icono nombre="triangle-alert" /><div>
              @if (e.parametros.rolesDesconocidos.length) { No existen los roles: {{ e.parametros.rolesDesconocidos.join(', ') }}. }
              @if (e.parametros.unidadesDesconocidas.length) { No existen las unidades: {{ e.parametros.unidadesDesconocidas.join(', ') }}. }
              @if (!e.parametros.desdeValida) { La fecha «{{ e.parametros.desde }}» no tiene el formato AAAA-MM-DD: la exigencia rige desde ya. }
            </div></div>
          }
          <p class="tenue pequeno" style="margin:.6rem 0 0">Se configura en <a routerLink="/parametros">Parametrización › Firma digital</a>.</p>
        } @else if (!error()) { <p class="tenue">Cargando…</p> }
      </section>

      <div style="display:grid;gap:1.2rem">
        @if (puedeAprobar() && estado(); as e) {
          <section class="tarjeta invitar">
            <div class="tarjeta-cab"><h2>Invitar a vincular la firma</h2>
              @if (e.cuentas.sinIdentificacion) { <span class="pastilla aviso">{{ e.cuentas.sinIdentificacion }} sin cédula</span> }</div>
            <p class="tenue pequeno" style="margin:0">Envía por correo, a cada cuenta activa sin identificación, una invitación a «Vincular mi firma digital» desde Mi perfil.
              Además, 7 días y 1 día antes de la fecha de exigencia el sistema recuerda solo a quienes aún no la tengan.</p>
            @if (e.cuentas.sinIdentificacion) {
              <div class="fila-btn">
                <button class="btn chico" type="button" (click)="invitar(false)" [disabled]="ocupado() || !e.rubrica.configurada"><app-icono nombre="mail" [tam]="14" />Invitar a todas ({{ e.cuentas.sinIdentificacion }})</button>
                @if (e.cuentas.exigidasSinCedula) {
                  <button class="btn sec chico" type="button" (click)="invitar(true)" [disabled]="ocupado() || !e.rubrica.configurada">Solo a quienes se exige ({{ e.cuentas.exigidasSinCedula }})</button>
                }
              </div>
              @if (!e.rubrica.configurada) { <small class="tenue">Primero registre el sistema en RÚBRICA: sin eso no pueden vincular su firma.</small> }
            } @else {
              <small class="tenue">Todas las cuentas activas tienen su identificación.</small>
            }
          </section>

          <section class="tarjeta">
            <div class="tarjeta-cab"><h2>Tarjetas sin cuenta</h2>
              @if (intentos().length) { <span class="pastilla aviso">{{ intentos().length }}</span> }</div>
            <p class="tenue pequeno" style="margin-top:0">Personas que se identificaron con una firma digital válida, pero ninguna cuenta tiene su cédula. Asigne la cédula a la cuenta correcta o descarte el intento.</p>
            @for (i of intentos(); track i.id) {
              <div class="vinc">
                <div>
                  <b>{{ i.nombreCertificado }}</b>
                  <dl>
                    <dt>Cédula</dt><dd class="mono">{{ i.identificacion }}</dd>
                    <dt>Intentos</dt><dd>{{ i.veces }} · {{ i.medio === 'rubrica' ? 'por RÚBRICA' : 'con el agente' }}</dd>
                    <dt>Primero</dt><dd>{{ i.primeroEn | fecha }}</dd>
                    <dt>Último</dt><dd>{{ i.ultimoEn | hace }}</dd>
                  </dl>
                </div>
                <div class="acciones">
                  <button class="btn chico" type="button" (click)="abrirAsignar(i)" [disabled]="ocupado()" [attr.aria-label]="'Asignar la cédula de ' + i.nombreCertificado + ' a una cuenta'"><app-icono nombre="user-check" [tam]="14" />Asignar</button>
                  <button class="btn sec chico" type="button" (click)="descartar(i)" [disabled]="ocupado()" [attr.aria-label]="'Descartar el intento de ' + i.nombreCertificado">Descartar</button>
                </div>
              </div>
            } @empty {
              <app-vacio icono="fingerprint" titulo="No hay intentos con tarjetas sin cuenta" />
            }
          </section>
        }

        @if (puedeAprobar()) {
          <section class="tarjeta">
            <div class="tarjeta-cab"><h2>Vínculos por aprobar</h2>
              @if (vinculos().length) { <span class="pastilla aviso">{{ vinculos().length }}</span> }</div>
            <p class="tenue pequeno" style="margin-top:0">Personas que vincularon desde Mi perfil una firma cuyo nombre no coincide del todo con el de su cuenta. Compare los nombres antes de aprobar.</p>
            @for (v of vinculos(); track v.id) {
              <div class="vinc">
                <div>
                  <b>{{ v.nombreCuenta }}</b> <small class="mono tenue">{{ v.usuario }}</small>
                  <dl>
                    <dt>Certificado</dt><dd>{{ v.nombreCertificado }}</dd>
                    <dt>Cédula</dt><dd class="mono">{{ v.identificacion }}</dd>
                    @if (v.unidad) { <dt>Unidad</dt><dd>{{ v.unidad }}</dd> }
                    <dt>Pedido</dt><dd>{{ v.creadoEn | hace }}</dd>
                  </dl>
                </div>
                <div class="acciones">
                  <button class="btn chico" type="button" (click)="aprobar(v)" [disabled]="ocupado()" [attr.aria-label]="'Aprobar el vínculo de ' + v.nombreCuenta"><app-icono nombre="check" [tam]="14" />Aprobar</button>
                  <button class="btn sec chico" type="button" (click)="rechazar(v)" [disabled]="ocupado()" [attr.aria-label]="'Rechazar el vínculo de ' + v.nombreCuenta"><app-icono nombre="x" [tam]="14" />Rechazar</button>
                </div>
              </div>
            } @empty {
              <app-vacio icono="user-check" titulo="No hay vínculos esperando aprobación" />
            }
          </section>
        }

        <section class="tarjeta">
          <div class="tarjeta-cab"><h2>Adopción</h2>
            <label class="campo" style="margin:0"><span class="sr">Período</span>
              <select [ngModel]="meses()" (ngModelChange)="cambiarMeses(+$event)">
                <option [value]="3">Últimos 3 meses</option><option [value]="6">Últimos 6 meses</option><option [value]="12">Últimos 12 meses</option>
              </select></label></div>
          @if (adopcion(); as a) {
            <div class="cifras">
              <div class="cifra"><b>{{ a.porcentajeFirma }} %</b><small>de los ingresos, con firma</small></div>
              <div class="cifra"><b>{{ a.firma }}</b><small>ingresos con firma</small></div>
              <div class="cifra"><b>{{ a.contrasena }}</b><small>con contraseña</small></div>
              @if (estado(); as e) { <div class="cifra"><b>{{ e.cuentas.vinculadas }}</b><small>cuentas ya usaron RÚBRICA</small></div> }
            </div>
            @if (a.total) {
              <h3 class="pequeno" style="margin:0">Ingresos por mes y método</h3>
              <div class="leyenda" aria-hidden="true">
                <span><i class="muestra s-firma"></i>Firma digital</span><span><i class="muestra s-contrasena"></i>Contraseña</span><span><i class="muestra s-otro"></i>Otro (llave, proveedor)</span>
              </div>
              <div class="barras" aria-hidden="true">
                @for (m of a.porMes; track m.mes) {
                  <div class="barra-fila" [title]="detalleMes(m)">
                    <span>{{ nombreMes(m.mes) }}</span>
                    <div class="barra">
                      @if (m.firma) { <i class="s-firma" [style.flex]="m.firma"></i> }
                      @if (m.contrasena) { <i class="s-contrasena" [style.flex]="m.contrasena"></i> }
                      @if (m.otro) { <i class="s-otro" [style.flex]="m.otro"></i> }
                    </div>
                    <span class="dato">{{ porcentaje(m.firma, m.firma + m.contrasena + m.otro) }} con firma</span>
                  </div>
                }
              </div>
              <details style="margin-top:.6rem"><summary class="pequeno">Ver como tabla</summary>
                <div class="tabla-envoltura"><table class="tabla">
                  <thead><tr><th>Mes</th><th class="num">Firma</th><th class="num">Contraseña</th><th class="num">Otro</th><th class="num">Personas con firma</th></tr></thead>
                  <tbody>@for (m of a.porMes; track m.mes) {
                    <tr><td>{{ nombreMes(m.mes) }}</td><td class="num">{{ m.firma }}</td><td class="num">{{ m.contrasena }}</td><td class="num">{{ m.otro }}</td><td class="num">{{ m.personasFirma }} de {{ m.personas }}</td></tr>
                  }</tbody>
                </table></div>
              </details>

              <h3 class="pequeno" style="margin:1rem 0 .3rem">Por unidad</h3>
              <p class="tenue pequeno" style="margin:0 0 .4rem">Una unidad donde nadie usa ya la contraseña está lista para exigirle la firma.</p>
              <div class="tabla-envoltura"><table class="tabla">
                <thead><tr><th>Unidad</th><th class="num">Ingresos</th><th class="num">Con firma</th><th class="num">Personas</th><th class="num">Aún con contraseña</th></tr></thead>
                <tbody>@for (u of a.porUnidad; track u.unidad) {
                  <tr><td>{{ u.unidad }}</td><td class="num">{{ u.ingresos }}</td><td class="num">{{ porcentaje(u.firma, u.ingresos) }}</td><td class="num">{{ u.personas }}</td>
                    <td class="num">@if (u.usaContrasena) { {{ u.usaContrasena }} } @else { <span class="pastilla ok">Lista</span> }</td></tr>
                }</tbody>
              </table></div>
            } @else {
              <app-vacio icono="chart-column" titulo="Sin ingresos en el período" />
            }
          } @else if (!error()) { <p class="tenue">Cargando…</p> }
        </section>
      </div>
    </div>

    <dialog #dlgAsignar aria-labelledby="tit-asignar" (close)="asignando.set(null)">
      @if (asignando(); as i) {
        <form (submit)="$event.preventDefault(); asignar()" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-asignar">Asignar la cédula</h2>
            <p>La cédula {{ i.identificacion }} del certificado de <b>{{ i.nombreCertificado }}</b> quedará en la cuenta que elija, y esa persona podrá ingresar y firmar con su tarjeta.</p></div>
            <button class="cerrar" type="button" (click)="dlgAsignar.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            <label class="campo"><span>Buscar la cuenta (solo las que no tienen identificación)</span>
              <input type="search" name="buscar" autocomplete="off" [ngModel]="buscar()" (ngModelChange)="buscarCuentas($event)" placeholder="Nombre, usuario o correo" /></label>
            <ul class="cuentas" aria-label="Cuentas sin identificación">
              @for (c of cuentas(); track c.id) {
                <li><button type="button" [attr.aria-pressed]="elegida() === c.id" (click)="elegida.set(c.id)">
                  <b>{{ c.nombreCompleto }}</b><small class="tenue">{{ c.nombreUsuario }} · {{ c.correo }}@if (c.unidad) { · {{ c.unidad }} }</small></button></li>
              } @empty { <li class="tenue pequeno">{{ buscar() ? 'Ninguna cuenta sin identificación coincide.' : 'Escriba para buscar.' }}</li> }
            </ul>
          </div>
          <div class="dlg-pie">
            <button class="btn sec" type="button" (click)="dlgAsignar.close()">Cancelar</button>
            <button class="btn" type="submit" [disabled]="!elegida() || ocupado()">Asignar</button>
          </div>
        </form>
      }
    </dialog>
  `,
})
export class IngresoFirma {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly sesion = inject(SesionService);

  protected readonly estado = signal<EstadoIngreso | null>(null);
  protected readonly vinculos = signal<Vinculo[]>([]);
  protected readonly intentos = signal<Intento[]>([]);
  protected readonly asignando = signal<Intento | null>(null);
  protected readonly buscar = signal('');
  protected readonly cuentas = signal<CuentaSinCedula[]>([]);
  protected readonly elegida = signal<string | null>(null);
  private readonly dlgAsignar = viewChild<ElementRef<HTMLDialogElement>>('dlgAsignar');
  private busqueda: ReturnType<typeof setTimeout> | null = null;
  protected readonly adopcion = signal<Adopcion | null>(null);
  protected readonly meses = signal(6);
  protected readonly error = signal('');
  protected readonly ocupado = signal(false);
  protected readonly puedeAprobar = computed(() => this.sesion.tiene('usuarios.gestionar'));
  protected readonly listos = computed(() => this.estado()?.pasos.filter((p) => p.estado === 'ok').length ?? 0);

  constructor() {
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    this.error.set('');
    try {
      const [estado, vinculos, intentos] = await Promise.all([
        firstValueFrom(this.http.get<EstadoIngreso>('/api/ingreso-firma/estado')),
        this.puedeAprobar() ? firstValueFrom(this.http.get<Vinculo[]>('/api/ingreso-firma/vinculos')) : Promise.resolve([] as Vinculo[]),
        this.puedeAprobar() ? firstValueFrom(this.http.get<Intento[]>('/api/ingreso-firma/intentos')) : Promise.resolve([] as Intento[]),
        this.cargarAdopcion(),
      ]);
      this.estado.set(estado);
      this.vinculos.set(vinculos);
      this.intentos.set(intentos);
    } catch (e) {
      this.error.set(mensajeError(e, 'No se pudo cargar el estado del ingreso con firma digital.'));
    }
  }

  private async cargarAdopcion(): Promise<void> {
    this.adopcion.set(await firstValueFrom(this.http.get<Adopcion>('/api/ingreso-firma/adopcion', { params: { meses: this.meses() } })));
  }

  protected cambiarMeses(m: number): void {
    this.meses.set(m);
    this.adopcion.set(null);
    void this.cargarAdopcion().catch((e) => this.error.set(mensajeError(e)));
  }

  protected ruta(enlace: string): string { return enlace.split('?')[0]; }
  protected consulta(enlace: string): Record<string, string> {
    return Object.fromEntries(new URLSearchParams(enlace.split('?')[1] ?? ''));
  }

  protected async copiar(texto: string): Promise<void> {
    try { await navigator.clipboard.writeText(texto); this.avisos.ok('Dirección copiada.'); } catch { this.avisos.aviso('No se pudo copiar: selecciónela y cópiela.'); }
  }

  protected nombreMes(m: string): string {
    const [a, n] = m.split('-').map(Number);
    return `${MESES[n - 1]} ${String(a).slice(2)}`;
  }

  protected fechaCorta(iso: string): string {
    const [a, m, d] = iso.split('-');
    return d && m && a ? `${d}/${m}/${a}` : iso;
  }

  protected porcentaje(parte: number, total: number): string {
    return total ? `${Math.round((100 * parte) / total)} %` : '—';
  }

  protected detalleMes(m: MesAdopcion): string {
    return `${this.nombreMes(m.mes)}: ${m.firma} con firma, ${m.contrasena} con contraseña, ${m.otro} otros`;
  }

  protected async aprobar(v: Vinculo): Promise<void> {
    if (!(await preguntar(`La cuenta de ${v.nombreCuenta} quedará con la cédula ${v.identificacion} del certificado de ${v.nombreCertificado}, y podrá ingresar y firmar con esa tarjeta.`,
      { titulo: 'Aprobar el vínculo', aceptar: 'Aprobar' }))) return;
    await this.resolver(v, 'aprobar', {}, 'Vínculo aprobado.');
  }

  protected async rechazar(v: Vinculo): Promise<void> {
    const motivo = await pedirTexto(`La persona verá el motivo en Mi perfil.`,
      { etiqueta: 'Motivo del rechazo', valor: 'El nombre del certificado no corresponde a la persona de la cuenta.', maximo: 500 },
      { titulo: `Rechazar el vínculo de ${v.nombreCuenta}`, aceptar: 'Rechazar', peligro: true });
    if (motivo === null) return;
    await this.resolver(v, 'rechazar', { motivo }, 'Vínculo rechazado.');
  }

  private async resolver(v: Vinculo, accion: 'aprobar' | 'rechazar', cuerpo: object, mensaje: string): Promise<void> {
    this.ocupado.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/ingreso-firma/vinculos/${v.id}/${accion}`, cuerpo));
      this.avisos.ok(mensaje);
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.ocupado.set(false);
    }
  }
  protected async invitar(soloExigidas: boolean): Promise<void> {
    const n = soloExigidas ? this.estado()?.cuentas.exigidasSinCedula : this.estado()?.cuentas.sinIdentificacion;
    if (!(await preguntar(`Se enviará por correo una invitación a vincular la firma digital a ${n} cuenta(s) sin identificación${soloExigidas ? ' a las que se exige la firma' : ''}.`,
      { titulo: 'Invitar a vincular la firma', aceptar: 'Enviar' }))) return;
    this.ocupado.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ enviadas: number }>('/api/ingreso-firma/invitar', { soloExigidas }));
      this.avisos.ok(r.enviadas ? `Invitación enviada a ${r.enviadas} cuenta(s).` : 'No había cuentas para invitar.');
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.ocupado.set(false);
    }
  }

  protected abrirAsignar(i: Intento): void {
    this.asignando.set(i);
    this.elegida.set(null);
    this.cuentas.set([]);
    this.buscar.set('');
    this.dlgAsignar()?.nativeElement.showModal();
    this.buscarCuentas(IngresoFirma.sugerencia(i.nombreCertificado));
  }

  /**
   * Primera búsqueda a partir del nombre del certificado («NOMBRE APELLIDO1 APELLIDO2 (FIRMA)»): el primer apellido, en
   * minúsculas y sin la parte entre paréntesis. Las tildes no vienen en el certificado, así que se buscan aparte si hace falta.
   */
  static sugerencia(nombre: string): string {
    const p = nombre.replace(/\(.*?\)/g, ' ').trim().split(/\s+/).filter((x) => x.length > 1);
    const palabra = p.length >= 3 ? p[p.length - 2] : (p[p.length - 1] ?? '');
    return palabra.toLowerCase();
  }

  protected buscarCuentas(texto: string): void {
    this.buscar.set(texto);
    if (this.busqueda) clearTimeout(this.busqueda);
    this.busqueda = setTimeout(() => void this.consultarCuentas(texto.trim()), 250);
  }

  private async consultarCuentas(texto: string): Promise<void> {
    if (!texto) { this.cuentas.set([]); return; }
    try {
      const p = await firstValueFrom(this.http.get<{ elementos: CuentaSinCedula[] }>('/api/usuarios',
        { params: { texto, activo: true, sinIdentificacion: true, tamano: 10 } }));
      if (this.buscar().trim() === texto) this.cuentas.set(p.elementos);
    } catch {
      this.cuentas.set([]);
    }
  }

  protected async asignar(): Promise<void> {
    const i = this.asignando();
    const id = this.elegida();
    if (!i || !id) return;
    this.ocupado.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/ingreso-firma/intentos/${i.id}/asignar`, { usuarioId: id }));
      this.dlgAsignar()?.nativeElement.close();
      this.avisos.ok('Cédula asignada. La persona ya puede ingresar con su tarjeta.');
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.ocupado.set(false);
    }
  }

  protected async descartar(i: Intento): Promise<void> {
    if (!(await preguntar(`El intento de ${i.nombreCertificado} saldrá de la lista. Si vuelve a intentarlo, aparecerá de nuevo.`,
      { titulo: 'Descartar el intento', aceptar: 'Descartar' }))) return;
    this.ocupado.set(true);
    try {
      await firstValueFrom(this.http.post(`/api/ingreso-firma/intentos/${i.id}/descartar`, {}));
      this.avisos.ok('Intento descartado.');
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    } finally {
      this.ocupado.set(false);
    }
  }
}
