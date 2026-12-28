import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { DatePipe, NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import {
  CiudadanoService, ConsultaDocumento, EstadoSolicitud, ResultadoSolicitud, SolicitudCiudadana, SolicitudCiudadanaDetalle, TIPOS_SOLICITUD, TipoSolicitud, TramitePublico,
} from '@core/ciudadano';
import { ConfiguracionService } from '@core/configuracion.service';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { cancelado } from '@core/llaves-acceso';
import { AdjuntoLocal, PortalAppService, comprimirFoto } from '@core/portal-app';
import { Icono } from '@shared/icono';
import { PortalMarco } from './marco';
import { PortalInicio } from './portal-inicio';

interface InfoDemoPortal { activo: boolean; contrasena: string; ciudadanos: { correo: string; nombre: string; perfil: string; descripcion: string; firma: boolean }[]; }
type Vista = 'inicio' | 'ingresar' | 'registro' | 'codigo' | 'recuperar' | 'solicitudes' | 'nueva' | 'detalle' | 'consulta' | 'sinCuenta' | 'compartido';
const TIPOS_ARCHIVO = '.pdf,.jpg,.jpeg,.png,application/pdf,image/jpeg,image/png';
const CON_SESION: Vista[] = ['solicitudes', 'nueva', 'detalle'];

/**
 * Portal ciudadano: portada, creación de cuenta con verificación del correo, ingreso, recuperación de contraseña,
 * nueva solicitud de información, seguimiento y respuesta con los documentos entregados.
 */
const FIRMA_PENDIENTE = 'sgdi.portal.firma';
function leerFirmaPendiente(): { ticket: string; nombre: string; cedula: string } | null {
  try { const t = sessionStorage.getItem(FIRMA_PENDIENTE); return t ? JSON.parse(t) : null; } catch { return null; }
}

@Component({
  selector: 'app-portal',
  imports: [FormsModule, RouterLink, Icono, PortalMarco, PortalInicio, DatePipe, NgTemplateOutlet],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ng-template #botonesAdjuntar let-alElegir="alElegir" let-alFotos="alFotos">
      <div class="pt-adjuntar">
        <label class="btn sec chico" [class.deshabilitado]="subiendo()"><app-icono nombre="paperclip" [tam]="14" />Elegir archivo
          <input class="sr-solo" type="file" [accept]="tiposArchivo" [disabled]="subiendo()" (change)="alElegir($event)" /></label>
        <label class="btn sec chico" [class.deshabilitado]="subiendo()"><app-icono nombre="camera" [tam]="14" />Fotografiar un documento
          <input class="sr-solo" type="file" accept="image/*" capture="environment" multiple [disabled]="subiendo()" (change)="alFotos($event)" /></label>
      </div>
    </ng-template>
    <ng-template #listaLocales>
      @for (a of locales(); track a.id) {
        <div class="pt-doc"><span class="pt-ico"><app-icono [nombre]="a.paginas ? 'camera' : 'paperclip'" [tam]="16" /></span>
          <span style="min-width:0"><b>{{ a.nombre }}</b><small>{{ a.paginas ? a.paginas.length + ' página(s) · se unen en un PDF' : tamano(a.archivo!.size) }}</small></span>
          <button class="btn fantasma chico" type="button" (click)="quitarLocal(a.id)" [attr.aria-label]="'Quitar ' + a.nombre"><app-icono nombre="trash-2" [tam]="14" /></button></div>
      }
    </ng-template>
    <app-portal-marco [completo]="vista() === 'inicio'">
      @switch (vista()) {
        @case ('inicio') { <app-portal-inicio /> }
        @case ('compartido') { <p class="tenue" role="status">Preparando lo que compartió…</p> }
        @case ('ingresar') {
          <div class="pt-acceso-caja">
            <div class="pt-acceso-lado">
              <div><h2>Bienvenido al portal</h2><p>Ingrese para presentar solicitudes y ver sus respuestas.</p></div>
              <ul>
                <li><app-icono nombre="shield-check" [tam]="18" />Su cuenta es independiente del sistema interno de la institución.</li>
                <li><app-icono nombre="mail" [tam]="18" />Le avisamos por correo cuando su solicitud cambia de estado.</li>
              </ul>
            </div>
            @if (firmaPendiente(); as fp) {
            <form class="pt-acceso-form" (ngSubmit)="vincularFirma()" novalidate>
              <h1>Vincule su Firma Digital</h1>
              <div class="aviso-banda ok" role="status"><app-icono nombre="badge-check" /><div>Su Firma Digital es válida: <b>{{ fp.nombre }}</b> ({{ fp.cedula }}). Vincúlela a su cuenta una sola vez; después entrará solo con la tarjeta.</div></div>
              @if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
              <p><b>¿Ya tiene cuenta?</b> Confírmela con su correo y su contraseña.</p>
              <label class="campo"><span>Correo electrónico</span><input name="correo" type="email" autocomplete="email" required [ngModel]="correo()" (ngModelChange)="correo.set($event)" /></label>
              <label class="campo"><span>Contraseña</span><input name="contrasena" type="password" autocomplete="current-password" required [ngModel]="contrasena()" (ngModelChange)="contrasena.set($event)" /></label>
              <button class="btn" type="submit" [disabled]="ocupado()"><app-icono nombre="link" [tam]="16" />{{ ocupado() ? 'Vinculando…' : 'Vincular y entrar' }}</button>
              <p class="pt-alterno">¿No tiene cuenta? <a routerLink="/portal/registro">Créela con su Firma Digital</a></p>
              <p class="pt-alterno"><a href="" (click)="$event.preventDefault(); cancelarFirma()">Cancelar</a></p>
            </form>
            } @else {
            <form class="pt-acceso-form" (ngSubmit)="ingresar()" novalidate>
              <h1>Ingresar</h1><p>Con el correo y la contraseña de su cuenta.</p>
              @if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
              @if (aviso()) { <div class="aviso-banda ok" role="status"><app-icono nombre="circle-check" /><div>{{ aviso() }}</div></div> }
              <label class="campo"><span>Correo electrónico</span><input name="correo" type="email" autocomplete="email" required [ngModel]="correo()" (ngModelChange)="correo.set($event)" /></label>
              <label class="campo"><span>Contraseña</span><input name="contrasena" type="password" autocomplete="current-password" required [ngModel]="contrasena()" (ngModelChange)="contrasena.set($event)" /></label>
              <button class="btn" type="submit" [disabled]="ocupado()"><app-icono nombre="log-in" [tam]="16" />{{ ocupado() ? 'Ingresando…' : 'Ingresar' }}</button>
              @if (app.llavesSoportadas) {
                <button class="btn sec" type="button" (click)="ingresarConLlave()" [disabled]="ocupado()"><app-icono nombre="fingerprint" [tam]="16" />Ingresar con huella o rostro</button>
              }
              @if (firmaDisponible()) {
                <a class="btn sec" [href]="urlFirma()"><app-icono nombre="badge-check" [tam]="16" />Ingresar con Firma Digital</a>
              }
              <p class="pt-alterno"><a routerLink="/portal/recuperar">¿Olvidó su contraseña?</a></p>
              <p class="pt-alterno">¿No tiene cuenta? <a routerLink="/portal/registro">Créela aquí</a> o <a routerLink="/portal/presentar">presente sin cuenta</a></p>
              @if (demo(); as d) {
                <section class="pt-demo" aria-labelledby="tit-demo-portal">
                  <div class="pt-demo-cab"><h2 id="tit-demo-portal"><app-icono nombre="users" [tam]="16" />Personas de demostración</h2>
                    <small>Contraseña: <code>{{ d.contrasena }}</code></small></div>
                  <p>Elija una persona para entrar y ver el portal como ella. Los datos son ficticios y se reinician.</p>
                  <div class="pt-demo-lista">
                    @for (c of d.ciudadanos; track c.correo) {
                      <button type="button" class="pt-demo-cuenta" (click)="usarDemo(c.correo, d.contrasena)" [disabled]="ocupado()"
                        [attr.aria-label]="'Ingresar como ' + c.nombre + ' (' + c.perfil + ')'">
                        <span class="pt-demo-avatar" aria-hidden="true">{{ iniciales(c.nombre) }}</span>
                        <span class="pt-demo-txt"><b>{{ c.perfil }}@if (c.firma) { <app-icono nombre="badge-check" [tam]="13" /> }</b>
                          <small class="pt-demo-nombre">{{ c.nombre }}</small><small>{{ c.descripcion }}</small></span>
                        <app-icono nombre="chevron-right" [tam]="15" />
                      </button>
                    }
                  </div>
                </section>
              }
            </form>
            }
          </div>
        }

        @case ('registro') {
          <div class="pt-acceso-caja">
            <div class="pt-acceso-lado">
              <div><h2>Cree su cuenta</h2><p>Solo toma un minuto. Con ella presenta solicitudes y recibe las respuestas en un solo lugar.</p></div>
              <ul>
                <li><app-icono nombre="circle-check" [tam]="18" />Confirmamos su correo con un código de 6 dígitos.</li>
                <li><app-icono nombre="lock" [tam]="18" />Sus datos se usan solo para atender sus solicitudes.</li>
                <li><app-icono nombre="clock" [tam]="18" />Siga cada trámite y su plazo en línea.</li>
              </ul>
            </div>
            <form class="pt-acceso-form" (ngSubmit)="registrar()" novalidate>
              <h1>Crear cuenta</h1><p>Después le pediremos confirmar su correo.</p>
              @if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
              @if (firmaPendiente(); as fp) {
                <div class="aviso-banda ok" role="status"><app-icono nombre="badge-check" /><div>Con su Firma Digital: <b>{{ fp.nombre }}</b> ({{ fp.cedula }}). El nombre y la cédula se toman del certificado. <a href="" (click)="$event.preventDefault(); cancelarFirma()">Crear sin firma</a></div></div>
                @if (errores()['ticketFirma']) { <small class="error-campo">{{ errores()['ticketFirma'] }}</small> }
              } @else {
              <label class="campo"><span>Nombre completo <em>*</em></span><input name="nombre" autocomplete="name" required maxlength="200" [ngModel]="nombre()" (ngModelChange)="nombre.set($event)" />
                @if (errores()['nombreCompleto']) { <small class="error-campo">{{ errores()['nombreCompleto'] }}</small> }</label>
              <div class="pt-dos">
                <label class="campo"><span>Identificación</span><input name="identificacion" maxlength="40" [ngModel]="identificacion()" (ngModelChange)="identificacion.set($event)" /><small class="ayuda">Cédula, DIMEX o pasaporte.</small></label>
                <label class="campo"><span>Teléfono</span><input name="telefono" type="tel" autocomplete="tel" maxlength="40" [ngModel]="telefono()" (ngModelChange)="telefono.set($event)" /></label>
              </div>
              }
              <label class="campo"><span>Correo electrónico <em>*</em></span><input name="correo" type="email" autocomplete="email" required maxlength="254" [ngModel]="correo()" (ngModelChange)="correo.set($event)" />
                @if (errores()['correo']) { <small class="error-campo">{{ errores()['correo'] }}</small> }</label>
              <label class="campo"><span>Contraseña <em>*</em></span><input name="contrasena" type="password" autocomplete="new-password" required [ngModel]="contrasena()" (ngModelChange)="contrasena.set($event)" />
                <span class="pt-medidor" aria-hidden="true">@for (i of [1, 2, 3, 4]; track i) { <i [class.on]="fuerza() >= i"></i> }</span>
                <small class="ayuda">Al menos 10 caracteres, con letras y números.</small>
                @if (errores()['contrasena']) { <small class="error-campo">{{ errores()['contrasena'] }}</small> }</label>
              <label class="pt-check"><input type="checkbox" name="acepta" [ngModel]="acepta()" (ngModelChange)="acepta.set($event)" />
                <span>Acepto que {{ config.empresa() }} use mis datos para atender mis solicitudes y comunicarme las respuestas, según el <a routerLink="/portal/privacidad" target="_blank">aviso de privacidad</a>.</span></label>
              @if (errores()['aceptaCondiciones']) { <small class="error-campo">{{ errores()['aceptaCondiciones'] }}</small> }
              <button class="btn" type="submit" [disabled]="ocupado()"><app-icono nombre="user-plus" [tam]="16" />{{ ocupado() ? 'Creando…' : 'Crear cuenta' }}</button>
              <p class="pt-alterno">¿Ya tiene cuenta? <a routerLink="/portal/ingresar">Ingrese</a></p>
            </form>
          </div>
        }

        @case ('codigo') {
          <div class="pt-acceso-caja">
            <div class="pt-acceso-lado"><div><h2>Revise su correo</h2><p>Enviamos un código de 6 dígitos a <b>{{ correo() || 'su correo' }}</b>. Vence en 15 minutos.</p></div>
              <ul><li><app-icono nombre="mail" [tam]="18" />Si no lo ve, revise la carpeta de correo no deseado.</li></ul></div>
            <form class="pt-acceso-form" (ngSubmit)="verificar()" novalidate>
              <h1>Confirme su correo</h1><p>Escriba el código para activar la cuenta.</p>
              @if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
              @if (aviso()) { <div class="aviso-banda ok" role="status"><app-icono nombre="circle-check" /><div>{{ aviso() }}</div></div> }
              @if (!correoFijo()) { <label class="campo"><span>Correo electrónico</span><input name="correo" type="email" required [ngModel]="correo()" (ngModelChange)="correo.set($event)" /></label> }
              <label class="campo pt-codigo"><span>Código</span><input name="codigo" inputmode="numeric" autocomplete="one-time-code" maxlength="6" required [ngModel]="codigo()" (ngModelChange)="codigo.set($event)" /></label>
              <label class="campo"><span>Contraseña que eligió</span><input name="contrasena" type="password" autocomplete="current-password" required [ngModel]="contrasena()" (ngModelChange)="contrasena.set($event)" /></label>
              <button class="btn" type="submit" [disabled]="ocupado() || codigo().trim().length !== 6 || !contrasena()"><app-icono nombre="circle-check" [tam]="16" />Confirmar y entrar</button>
              <p class="pt-alterno">¿No le llegó? <a href="" (click)="$event.preventDefault(); reenviar()">Enviar otro código</a></p>
            </form>
          </div>
        }

        @case ('recuperar') {
          <div class="pt-acceso-caja">
            <div class="pt-acceso-lado"><div><h2>Cambie su contraseña</h2><p>Le enviaremos un código al correo de su cuenta. Al cambiarla se cierran las sesiones abiertas.</p></div></div>
            @if (!codigoEnviado()) {
              <form class="pt-acceso-form" (ngSubmit)="recuperar()" novalidate>
                <h1>¿Olvidó su contraseña?</h1><p>Escriba el correo de su cuenta.</p>
                <label class="campo"><span>Correo electrónico</span><input name="correo" type="email" autocomplete="email" required [ngModel]="correo()" (ngModelChange)="correo.set($event)" /></label>
                <button class="btn" type="submit" [disabled]="ocupado() || !correo().includes('@')"><app-icono nombre="mail" [tam]="16" />Enviarme un código</button>
                <p class="pt-alterno"><a routerLink="/portal/ingresar">Volver a ingresar</a></p>
              </form>
            } @else {
              <form class="pt-acceso-form" (ngSubmit)="restablecer()" novalidate>
                <h1>Contraseña nueva</h1><p>Si el correo tiene cuenta, le llegó un código.</p>
                @if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
                <label class="campo pt-codigo"><span>Código</span><input name="codigo" inputmode="numeric" autocomplete="one-time-code" maxlength="6" required [ngModel]="codigo()" (ngModelChange)="codigo.set($event)" /></label>
                <label class="campo"><span>Contraseña nueva</span><input name="contrasena" type="password" autocomplete="new-password" required [ngModel]="contrasena()" (ngModelChange)="contrasena.set($event)" />
                  <small class="ayuda">Al menos 10 caracteres, con letras y números.</small></label>
                <button class="btn" type="submit" [disabled]="ocupado()"><app-icono nombre="key-round" [tam]="16" />Cambiar y entrar</button>
              </form>
            }
          </div>
        }

        @case ('solicitudes') {
          <div class="pt-cab">
            <div><h1>Mis solicitudes</h1><p>Hola {{ ciudadano.sesion()?.nombre }}. Aquí aparece cada trámite y, cuando se atiende, su respuesta.</p></div>
            <div class="fila" style="gap:.5rem;flex-wrap:wrap">
              <button class="btn sec" type="button" (click)="misDatos()" title="Todo lo que el portal guarda sobre usted (Ley 8968, art. 7)"><app-icono nombre="download" [tam]="16" />Descargar mis datos</button>
              <a class="btn" routerLink="/portal/solicitudes/nueva"><app-icono nombre="plus" [tam]="16" />Nueva solicitud</a>
            </div>
          </div>
          @if (canales().length) {
            <form class="pt-tarjeta pt-avisos" (ngSubmit)="guardarAvisos()" novalidate>
              <div><b>¿Cómo le avisamos?</b><p class="pequeno tenue">Siempre por correo. Si quiere, también por {{ listaCanales() }} cuando su trámite cambie.</p></div>
              <label class="campo"><span>Teléfono</span><input name="telAviso" type="tel" autocomplete="tel" maxlength="40" [ngModel]="telefono()" (ngModelChange)="telefono.set($event)" />
                @if (errores()['telefono']) { <small class="error-campo">{{ errores()['telefono'] }}</small> }</label>
              <label class="campo"><span>Además del correo</span>
                <select name="canalAviso" [ngModel]="canalMovil()" (ngModelChange)="canalMovil.set($event)">
                  <option value="">Nada más</option>
                  @for (c of canales(); track c) { <option [value]="c">{{ nombreCanal(c) }}</option> }
                </select>
                @if (errores()['canalAvisoMovil']) { <small class="error-campo">{{ errores()['canalAvisoMovil'] }}</small> }</label>
              <button class="btn sec" type="submit" [disabled]="ocupado()">Guardar</button>
              @if (aviso()) { <small class="pt-ok" role="status">{{ aviso() }}</small> }
            </form>
          }
          @if (app.pushSoportado || app.llavesSoportadas) {
            <section class="pt-tarjeta pt-celular" aria-labelledby="pt-celular-t">
              <div><b id="pt-celular-t">Mi cuenta en este celular</b>
                <p class="pequeno tenue">Reciba un aviso en el celular cuando su trámite cambie e ingrese sin escribir la contraseña.</p></div>
              @if (app.pushSoportado) {
                <div class="pt-celular-fila">
                  <span><app-icono nombre="bell" [tam]="16" /> Avisos en este celular: <b>{{ app.pushActivo() ? 'activados' : 'desactivados' }}</b>
                    @if (app.dispositivos().length) { <small class="tenue"> · {{ app.dispositivos().length }} dispositivo(s)</small> }</span>
                  @if (app.pushActivo()) {
                    <button class="btn sec chico" type="button" (click)="probarAvisos()" [disabled]="ocupadoApp()">Probar</button>
                    <button class="btn fantasma chico" type="button" (click)="desactivarAvisos()" [disabled]="ocupadoApp()">Desactivar</button>
                  } @else {
                    <button class="btn chico" type="button" (click)="activarAvisos()" [disabled]="ocupadoApp()">Activar avisos</button>
                  }
                </div>
              }
              @if (app.llavesSoportadas) {
                <div class="pt-celular-fila">
                  <span><app-icono nombre="fingerprint" [tam]="16" /> Ingreso con huella o rostro:
                    <b>{{ app.llaves().length ? app.llaves().length + ' llave(s)' : 'sin configurar' }}</b></span>
                  <button class="btn sec chico" type="button" (click)="crearLlave()" [disabled]="ocupadoApp()">Agregar este celular</button>
                </div>
                @for (l of app.llaves(); track l.id) {
                  <div class="pt-celular-fila pt-celular-llave"><span>{{ l.nombre }} <small class="tenue">· creada el {{ l.creadaEn | date: 'dd/MM/yyyy' }}@if (l.ultimoUso) { · último uso {{ l.ultimoUso | date: 'dd/MM/yyyy' }} }</small></span>
                    <button class="btn fantasma chico" type="button" (click)="quitarLlave(l.id)" [attr.aria-label]="'Quitar la llave ' + l.nombre"><app-icono nombre="trash-2" [tam]="14" /></button></div>
                }
              }
              @if (avisoApp()) { <small class="pt-ok" role="status">{{ avisoApp() }}</small> }
            </section>
          }
          @if (cargando()) { <p class="tenue">Cargando…</p> }
          @else if (lista().length === 0) {
            <div class="pt-vacio"><span class="pt-ico"><app-icono nombre="inbox" [tam]="26" /></span><h2>Presente su primera solicitud</h2>
              <p>Cuando la institución la atienda, la respuesta y los documentos aparecerán aquí.</p>
              <a class="btn" routerLink="/portal/solicitudes/nueva"><app-icono nombre="send" [tam]="16" />Solicitar información</a></div>
          } @else {
            <div class="pt-lista">
              @for (s of lista(); track s.codigo) {
                <a class="pt-fila" [routerLink]="['/portal/solicitudes', s.codigo]">
                  <div><span class="pt-cod">{{ s.codigo }} · {{ s.tipoNombre }}</span><b>{{ s.asunto }}</b>
                    <span class="pt-meta"><span>Presentada el {{ s.recibidaEn | date: 'dd/MM/yyyy' }}</span>
                      @if (abierta(s.estado)) { <span>Vence el {{ s.vence | date: 'dd/MM/yyyy' }}</span> }
                      @if (s.documentos) { <span>{{ s.documentos }} documento(s) entregado(s)</span> }</span></div>
                  <span class="pt-estado" [class]="'pt-estado ' + claseEstado(s.estado, s.resultado)">{{ nombreEstado(s.estado, s.resultado) }}</span>
                  <span class="pt-progreso" [class.ok]="s.estado === 'Atendida'" [class.mal]="s.estado === 'Rechazada' || s.estado === 'Desistida'" aria-hidden="true">
                    <i class="on"></i><i [class.on]="s.estado !== 'Recibida'"></i><i [class.on]="!abierta(s.estado)"></i></span>
                </a>
              }
            </div>
          }
        }

        @case ('nueva') {
          <nav class="pt-migas" aria-label="Ruta"><a routerLink="/portal/solicitudes">Mis solicitudes</a> › Nueva</nav>
          <div class="pt-cab"><div><h1>Nueva solicitud</h1><p>Describa con claridad lo que necesita: período, tema o documento.</p></div></div>
          <form class="pt-form-sol" (ngSubmit)="solicitar()" novalidate>
            <div class="pt-tarjeta pila">
              @if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
              @if (aviso()) { <div class="aviso-banda ok" role="status"><app-icono nombre="circle-check" /><div>{{ aviso() }}</div></div> }
              @if (borradorRecuperado()) { <p class="pequeno tenue" role="status">Recuperamos el borrador que dejó en este celular. <a href="" (click)="$event.preventDefault(); descartarBorrador()">Empezar de cero</a></p> }
              @if (tramites().length) {
                <fieldset class="pt-tipos"><legend>¿Qué trámite necesita?</legend>
                  @for (t of tramites(); track t.id) {
                    <label class="pt-tipo"><input type="radio" name="tramite" [value]="t.id" [ngModel]="tramiteId()" (ngModelChange)="elegirTramite($event)" />
                      <span class="pt-ico"><app-icono nombre="list-checks" [tam]="18" /></span><span><b>{{ t.nombre }}</b><small>{{ t.descripcion ?? ('Respuesta en ' + t.plazoDias + ' días hábiles') }}</small></span></label>
                  }
                  <label class="pt-tipo"><input type="radio" name="tramite" value="" [ngModel]="tramiteId()" (ngModelChange)="elegirTramite($event)" />
                    <span class="pt-ico"><app-icono nombre="file-text" [tam]="18" /></span><span><b>Otra solicitud</b><small>Información pública, derecho de petición o sus datos personales.</small></span></label>
                </fieldset>
              }
              @if (tramiteSel(); as tr) {
                <div class="pt-tramite pila">
                  @if (tr.requisitos) { <div><b>Requisitos</b><ul>@for (r of lineas(tr.requisitos); track $index) { <li>{{ r }}</li> }</ul></div> }
                  <p class="pequeno tenue">Lo atiende {{ tr.unidad ?? 'la unidad responsable' }}. Respuesta en {{ tr.plazoDias }} días hábiles.</p>
                  @for (c of tr.campos; track c.clave) {
                    <label class="campo"><span>{{ c.etiqueta }} @if (c.obligatorio) { <em>*</em> }</span>
                      @switch (c.tipo) {
                        @case ('parrafo') { <textarea [name]="'dt-' + c.clave" rows="4" maxlength="4000" [ngModel]="datoTramite(c.clave)" (ngModelChange)="ponerDato(c.clave, $event)"></textarea> }
                        @case ('seleccion') {
                          <select [name]="'dt-' + c.clave" [ngModel]="datoTramite(c.clave)" (ngModelChange)="ponerDato(c.clave, $event)">
                            <option value="">Elija…</option>
                            @for (o of c.opciones ?? []; track o) { <option [value]="o">{{ o }}</option> }
                          </select>
                        }
                        @case ('fecha') { <input type="date" [name]="'dt-' + c.clave" [ngModel]="datoTramite(c.clave)" (ngModelChange)="ponerDato(c.clave, $event)" /> }
                        @case ('numero') { <input type="number" inputmode="decimal" [name]="'dt-' + c.clave" [ngModel]="datoTramite(c.clave)" (ngModelChange)="ponerDato(c.clave, $event)" /> }
                        @default { <input [name]="'dt-' + c.clave" maxlength="300" [ngModel]="datoTramite(c.clave)" (ngModelChange)="ponerDato(c.clave, $event)" /> }
                      }
                      @if (c.ayuda) { <small class="ayuda">{{ c.ayuda }}</small> }
                      @if (errores()['datos.' + c.clave]) { <small class="error-campo">{{ errores()['datos.' + c.clave] }}</small> }
                    </label>
                  }
                  @if (tr.documentosObligatorios.length) {
                    <div class="campo"><span>Documentos obligatorios <em>*</em></span>
                      <small class="ayuda">PDF, JPG o PNG de hasta 10 MB, uno por requisito.</small>
                      @for (d of tr.documentosObligatorios; track d) {
                        <div class="pt-req-doc">
                          <span><app-icono [nombre]="docTramite(d) ? 'circle-check' : 'circle-alert'" [tam]="16" /> {{ d }}@if (docTramite(d); as f) { <small> · {{ f.name }}</small> }</span>
                          <label class="btn sec chico">{{ docTramite(d) ? 'Cambiar' : 'Adjuntar' }}
                            <input type="file" class="sr-solo" accept="application/pdf,image/jpeg,image/png" [attr.aria-label]="'Adjuntar ' + d" (change)="elegirDocTramite(d, $event)" /></label>
                        </div>
                      }
                      @if (errores()['docsTramite']) { <small class="error-campo">{{ errores()['docsTramite'] }}</small> }
                    </div>
                  }
                </div>
              } @else {
              <fieldset class="pt-tipos"><legend>Tipo de solicitud</legend>
                @for (t of tipos; track t.valor) {
                  <label class="pt-tipo"><input type="radio" name="tipo" [value]="t.valor" [ngModel]="tipo()" (ngModelChange)="tipo.set($event)" />
                    <span class="pt-ico"><app-icono [nombre]="t.icono" [tam]="18" /></span><span><b>{{ t.nombre }}</b><small>{{ t.ayuda }}</small></span></label>
                }
              </fieldset>
              }
              <label class="campo"><span>Asunto <em>*</em></span><input name="asunto" maxlength="300" placeholder="Contratos de mantenimiento de 2025" [ngModel]="asunto()" (ngModelChange)="asunto.set($event)" />
                @if (errores()['asunto']) { <small class="error-campo">{{ errores()['asunto'] }}</small> }</label>
              <label class="campo"><span>{{ tramiteSel() ? 'Observaciones' : 'Detalle' }} @if (!tramiteSel()) { <em>*</em> }</span>
                <textarea name="detalle" rows="7" maxlength="4000" [placeholder]="tramiteSel() ? 'Algo más que la institución deba saber (opcional).' : 'Solicito copia de los contratos de mantenimiento firmados en 2025, con sus adendas.'" [ngModel]="detalle()" (ngModelChange)="detalle.set($event)"></textarea>
                <span class="pt-contador">{{ detalle().length }} / 4000</span>
                @if (errores()['detalle']) { <small class="error-campo">{{ errores()['detalle'] }}</small> }</label>
              <label class="campo"><span>¿Cómo prefiere recibir la respuesta?</span>
                <select name="medio" [ngModel]="medio()" (ngModelChange)="medio.set($event)">
                  <option value="Correo y portal ciudadano">Por correo y en este portal</option>
                  <option value="Solo en el portal ciudadano">Solo en este portal</option>
                </select></label>
              <div class="campo"><span>Adjuntos (opcional)</span>
                <small class="ayuda">PDF, JPG o PNG, hasta 3 archivos de 10 MB. Con «Fotografiar un documento» cada foto es una página de un mismo PDF.</small>
                <ng-container [ngTemplateOutlet]="listaLocales" />
                @if (locales().length < maxLocales()) { <ng-container [ngTemplateOutlet]="botonesAdjuntar" [ngTemplateOutletContext]="{ alElegir: elegirLocal, alFotos: fotosLocal }" /> }
                @if (errores()['archivo']) { <small class="error-campo">{{ errores()['archivo'] }}</small> }
              </div>
            </div>
            <aside>
              <div class="pt-tarjeta pila">
                <b>Resumen</b>
                <dl class="pt-datos">
                  <div><dt>Tipo</dt><dd>{{ tipoNombre() }}</dd></div>
                  <div><dt>Solicitante</dt><dd>{{ ciudadano.sesion()?.nombre }}</dd></div>
                  <div><dt>Respuesta a</dt><dd>{{ ciudadano.sesion()?.correo }}</dd></div>
                </dl>
                <button class="btn" type="submit" [disabled]="ocupado()"><app-icono nombre="send" [tam]="16" />{{ ocupado() ? 'Enviando…' : 'Enviar solicitud' }}</button>
              </div>
              <p class="pequeno tenue">El plazo de respuesta corre en días hábiles desde hoy. Podrá ver la fecha de vencimiento al enviarla.</p>
            </aside>
          </form>
        }

        @case ('consulta') {
          @if (docConsulta(); as dc) {
            <nav class="pt-migas" aria-label="Ruta"><a routerLink="/portal">Portal</a> › <a href="" (click)="$event.preventDefault(); docConsulta.set(null)">Consultar</a> › {{ dc.codigo }}</nav>
            <div class="pt-cab">
              <div><span class="pt-cod mono tenue">{{ dc.codigo }} · Documento recibido</span><h1>{{ dc.asunto ?? 'Su documento' }}</h1></div>
              <span [class]="'pt-estado ' + (dc.estado === 'EnTramite' || dc.estado === 'Recibido' ? '' : 'ok')">{{ nombreEstadoDoc(dc.estado) }}</span>
            </div>
            <div class="pt-detalle">
              <div class="pila">
                <section class="pt-tarjeta">
                  @if (dc.respuesta) {
                    <div class="aviso-banda ok"><app-icono nombre="circle-check" /><div>La institución emitió la respuesta <b>{{ dc.respuesta }}</b>@if (dc.respondidoEn) { el {{ dc.respondidoEn | date: 'dd/MM/yyyy' }} }. Si no la ha recibido, comuníquese con la oficina indicando ese número.</div></div>
                  } @else if (dc.estado === 'EnTramite') {
                    <div class="aviso-banda info"><app-icono nombre="hourglass" /><div>Su documento está en trámite en {{ dc.unidades.join(', ') }}.@if (dc.fechaLimite) { La unidad tiene como fecha para atenderlo el {{ dc.fechaLimite | date: 'dd/MM/yyyy' }}. }</div></div>
                  } @else if (dc.estado === 'Atendido') {
                    <div class="aviso-banda ok"><app-icono nombre="circle-check" /><div>La unidad responsable lo atendió@if (dc.atendidoEn) { el {{ dc.atendidoEn | date: 'dd/MM/yyyy' }} }.</div></div>
                  } @else {
                    <div class="aviso-banda info"><app-icono nombre="inbox" /><div>Lo recibimos y está pendiente de enviarse a la unidad responsable.</div></div>
                  }
                </section>
                @if (dc.puedeOpinar && !opinado()) {
                  <section class="pt-tarjeta encuesta" aria-labelledby="enc-t">
                    <h2 id="enc-t" style="margin:0 0 .3rem;font-size:1rem">¿Cómo le atendimos?</h2>
                    <p class="pequeno tenue" style="margin:0 0 .6rem">Su opinión es anónima para quien lo atendió y nos ayuda a mejorar.</p>
                    <div class="estrellas" role="radiogroup" aria-label="Calificación de 1 a 5">
                      @for (n of [1, 2, 3, 4, 5]; track n) {
                        <button type="button" role="radio" [attr.aria-checked]="puntaje() === n" [class.activa]="puntaje() >= n" (click)="puntaje.set(n)" [attr.aria-label]="n + (n === 1 ? ' estrella' : ' estrellas')">★</button>
                      }
                      <span class="pequeno tenue">{{ ['', 'Muy mala', 'Mala', 'Regular', 'Buena', 'Excelente'][puntaje()] }}</span>
                    </div>
                    <div class="fila" style="gap:.5rem;margin:.6rem 0;flex-wrap:wrap">
                      <span class="pequeno">¿Se resolvió lo que necesitaba?</span>
                      <button type="button" class="chip" [class.activo]="resuelto() === true" (click)="resuelto.set(true)">Sí</button>
                      <button type="button" class="chip" [class.activo]="resuelto() === false" (click)="resuelto.set(false)">No</button>
                    </div>
                    <textarea class="entrada" rows="2" maxlength="1000" aria-label="Comentario (opcional)" placeholder="Comentario (opcional)" [ngModel]="comentarioEnc()" (ngModelChange)="comentarioEnc.set($event)" name="comentarioEnc"></textarea>
                    <button class="btn prim chico" type="button" style="margin-top:.6rem" [disabled]="!puntaje() || ocupado()" (click)="opinar(dc.codigo)">Enviar opinión</button>
                  </section>
                } @else if (opinado()) {
                  <section class="pt-tarjeta"><div class="aviso-banda ok"><app-icono nombre="circle-check" /><div>¡Gracias por su opinión!</div></div></section>
                }
              </div>
              <aside>
                <section class="pt-tarjeta">
                  <h2 style="margin:0 0 1rem;font-size:1rem">Recorrido</h2>
                  <ol class="pt-linea">
                    <li class="hecho"><span class="pt-punto"><app-icono nombre="check" [tam]="14" /></span><div><b>Recibido</b><small>{{ dc.recibido | date: 'dd/MM/yyyy HH:mm' }}</small></div></li>
                    <li [class.hecho]="dc.estado !== 'Recibido'" [class.actual]="dc.estado === 'Recibido'"><span class="pt-punto"><app-icono nombre="workflow" [tam]="14" /></span>
                      <div><b>En trámite</b><small>{{ dc.unidades.length ? dc.unidades.join(', ') : (dc.estado === 'Recibido' ? 'Pendiente de enviar' : 'Unidad responsable') }}</small></div></li>
                    <li [class.hecho]="dc.estado === 'Atendido' || dc.estado === 'Respondido'" [class.ok]="dc.estado === 'Atendido' || dc.estado === 'Respondido'" [class.actual]="dc.estado === 'EnTramite'">
                      <span class="pt-punto"><app-icono [nombre]="dc.estado === 'EnTramite' || dc.estado === 'Recibido' ? 'clock' : 'circle-check'" [tam]="14" /></span>
                      <div><b>{{ nombreEstadoDoc(dc.estado) === 'En trámite' || dc.estado === 'Recibido' ? 'Atención' : nombreEstadoDoc(dc.estado) }}</b>
                        <small>{{ dc.respondidoEn ? (dc.respondidoEn | date: 'dd/MM/yyyy') : dc.atendidoEn ? (dc.atendidoEn | date: 'dd/MM/yyyy') : dc.fechaLimite ? 'A más tardar el ' + (dc.fechaLimite | date: 'dd/MM/yyyy') : 'Pendiente' }}</small></div></li>
                  </ol>
                </section>
              </aside>
            </div>
          } @else if (actual(); as s) {
            <nav class="pt-migas" aria-label="Ruta"><a routerLink="/portal">Portal</a> › <a href="" (click)="$event.preventDefault(); actual.set(null)">Consultar</a> › {{ s.codigo }}</nav>
            <ng-container *ngTemplateOutlet="detalleSol; context: { $implicit: s }" />
          } @else {
            <div class="pt-acceso-caja">
              <div class="pt-acceso-lado">
                <div><h2>Consulte su trámite</h2><p>Sin cuenta: con el número de su solicitud o del documento que presentó, y la clave de consulta que le dimos.</p></div>
                <ul>
                  <li><app-icono nombre="mail" [tam]="18" />Ambos datos vienen en el correo de recibido.</li>
                  <li><app-icono nombre="key-round" [tam]="18" />Si perdió la clave, pídala de nuevo en la oficina: le darán una nueva.</li>
                </ul>
              </div>
              <form class="pt-acceso-form" (ngSubmit)="consultar()" novalidate>
                <h1>Consultar</h1><p>Vea el estado, la respuesta y los documentos entregados.</p>
                @if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
                <label class="campo"><span>Número de solicitud o documento</span><input name="numero" autocomplete="off" maxlength="30" placeholder="SOL-2026-0001" required [ngModel]="numero()" (ngModelChange)="numero.set($event)" /></label>
                <label class="campo pt-codigo"><span>Clave de consulta</span><input name="clave" autocomplete="off" maxlength="20" placeholder="ABCDE-FGHJK" required [ngModel]="clave()" (ngModelChange)="clave.set($event)" />
                  @if (errores()['clave']) { <small class="error-campo">{{ errores()['clave'] }}</small> }</label>
                <button class="btn" type="submit" [disabled]="ocupado() || numero().trim().length < 3 || clave().trim().length < 10"><app-icono nombre="search" [tam]="16" />{{ ocupado() ? 'Consultando…' : 'Consultar' }}</button>
                <p class="pt-alterno">¿Aún no la presenta? <a routerLink="/portal/presentar">Presentar sin cuenta</a></p>
              </form>
            </div>
          }
        }

        @case ('sinCuenta') {
          @if (recibo(); as r) {
            <div class="pt-vacio"><span class="pt-ico"><app-icono nombre="circle-check" [tam]="26" /></span><h2>Solicitud {{ r.codigo }} registrada</h2>
              <p>El plazo de respuesta vence el <b>{{ r.vence | date: 'dd/MM/yyyy' }}</b>. Para consultarla sin cuenta use el número y esta clave. Guárdela: no se la volveremos a mostrar (también la enviamos a su correo).</p>
              <p class="pt-clave mono" aria-label="Clave de consulta">{{ r.clave }}</p>
              <div style="display:flex;gap:.6rem;justify-content:center;flex-wrap:wrap">
                <button class="btn sec" type="button" (click)="copiarClave(r.codigo, r.clave)"><app-icono nombre="copy" [tam]="16" />{{ copiado() ? 'Copiado' : 'Copiar número y clave' }}</button>
                <button class="btn" type="button" (click)="verRecibo(r.codigo, r.clave)"><app-icono nombre="search" [tam]="16" />Ver mi solicitud</button></div></div>
          } @else if (pendiente()) {
            <div class="pt-acceso-caja">
              <div class="pt-acceso-lado"><div><h2>Revise su correo</h2><p>Enviamos un código de 6 dígitos a <b>{{ correo() }}</b>. Vence en 30 minutos.</p></div>
                <ul><li><app-icono nombre="mail" [tam]="18" />Si no lo ve, revise la carpeta de correo no deseado.</li>
                  <li><app-icono nombre="shield-check" [tam]="18" />La solicitud se registra solo al confirmar el correo.</li></ul></div>
              <form class="pt-acceso-form" (ngSubmit)="confirmarSinCuenta()" novalidate>
                <h1>Confirme su correo</h1><p>Escriba el código para registrar la solicitud.</p>
                @if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
                <label class="campo pt-codigo"><span>Código</span><input name="codigo" inputmode="numeric" autocomplete="one-time-code" maxlength="6" required [ngModel]="codigo()" (ngModelChange)="codigo.set($event)" />
                  @if (errores()['codigo']) { <small class="error-campo">{{ errores()['codigo'] }}</small> }</label>
                <div class="campo"><span>Adjuntos (opcional)</span>
                  <small class="ayuda">PDF, JPG o PNG, hasta 3 archivos de 10 MB.</small>
                  @for (a of adjuntos(); track a.id) {
                    <div class="pt-doc"><span class="pt-ico"><app-icono nombre="paperclip" [tam]="16" /></span>
                      <span style="min-width:0"><b>{{ a.nombreArchivo }}</b><small>{{ tamano(a.tamano) }}</small></span>
                      <button class="btn fantasma chico" type="button" (click)="quitarAdjunto(a.id)" [attr.aria-label]="'Quitar ' + a.nombreArchivo"><app-icono nombre="trash-2" [tam]="14" /></button></div>
                  }
                  @if (adjuntos().length < 3) { <ng-container [ngTemplateOutlet]="botonesAdjuntar" [ngTemplateOutletContext]="{ alElegir: adjuntarSinCuentaEv, alFotos: fotosSinCuentaEv }" /> }
                  @if (subiendo()) { <small class="tenue">Subiendo…</small> }
                  @if (errores()['archivo']) { <small class="error-campo">{{ errores()['archivo'] }}</small> }
                </div>
                <button class="btn" type="submit" [disabled]="ocupado() || subiendo() || codigo().trim().length !== 6"><app-icono nombre="circle-check" [tam]="16" />Confirmar y registrar</button>
                <p class="pt-alterno"><a href="" (click)="$event.preventDefault(); pendiente.set(null)">Corregir los datos</a></p>
              </form>
            </div>
          } @else {
            <nav class="pt-migas" aria-label="Ruta"><a routerLink="/portal">Portal</a> › Presentar sin cuenta</nav>
            <div class="pt-cab"><div><h1>Presentar sin cuenta</h1><p>Le enviaremos un código para confirmar su correo y luego un número y una clave para consultarla. ¿Prefiere seguir todo en un solo lugar? <a routerLink="/portal/registro">Cree una cuenta</a>.</p></div></div>
            <form class="pt-form-sol" (ngSubmit)="presentarSinCuenta()" novalidate>
              <div class="pt-tarjeta pila">
                @if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
                <fieldset class="pt-tipos"><legend>Tipo de solicitud</legend>
                  @for (t of tipos; track t.valor) {
                    <label class="pt-tipo"><input type="radio" name="tipo" [value]="t.valor" [ngModel]="tipo()" (ngModelChange)="tipo.set($event)" />
                      <span class="pt-ico"><app-icono [nombre]="t.icono" [tam]="18" /></span><span><b>{{ t.nombre }}</b><small>{{ t.ayuda }}</small></span></label>
                  }
                </fieldset>
                <label class="campo"><span>Asunto <em>*</em></span><input name="asunto" maxlength="300" placeholder="Contratos de mantenimiento de 2025" [ngModel]="asunto()" (ngModelChange)="asunto.set($event)" />
                  @if (errores()['asunto']) { <small class="error-campo">{{ errores()['asunto'] }}</small> }</label>
                <label class="campo"><span>Detalle <em>*</em></span>
                  <textarea name="detalle" rows="6" maxlength="4000" placeholder="Solicito copia de los contratos de mantenimiento firmados en 2025, con sus adendas." [ngModel]="detalle()" (ngModelChange)="detalle.set($event)"></textarea>
                  <span class="pt-contador">{{ detalle().length }} / 4000</span>
                  @if (errores()['detalle']) { <small class="error-campo">{{ errores()['detalle'] }}</small> }</label>
              </div>
              <aside>
                <div class="pt-tarjeta pila">
                  <b>Sus datos</b>
                  <label class="campo"><span>Nombre completo <em>*</em></span><input name="nombre" autocomplete="name" maxlength="200" [ngModel]="nombre()" (ngModelChange)="nombre.set($event)" />
                    @if (errores()['nombre']) { <small class="error-campo">{{ errores()['nombre'] }}</small> }</label>
                  <label class="campo"><span>Correo electrónico <em>*</em></span><input name="correo" type="email" autocomplete="email" maxlength="254" [ngModel]="correo()" (ngModelChange)="correo.set($event)" />
                    @if (errores()['correo']) { <small class="error-campo">{{ errores()['correo'] }}</small> }</label>
                  <div class="pt-dos">
                    <label class="campo"><span>Identificación</span><input name="identificacion" maxlength="40" [ngModel]="identificacion()" (ngModelChange)="identificacion.set($event)" /></label>
                    <label class="campo"><span>Teléfono</span><input name="telefono" type="tel" autocomplete="tel" maxlength="40" [ngModel]="telefono()" (ngModelChange)="telefono.set($event)" />
                      @if (errores()['telefono']) { <small class="error-campo">{{ errores()['telefono'] }}</small> }</label>
                  </div>
                  @if (canales().length) {
                    <fieldset class="pt-canal"><legend>Avisos del trámite</legend>
                      <label><input type="radio" name="canal" value="" [ngModel]="canalMovil()" (ngModelChange)="canalMovil.set($event)" /> Solo por correo</label>
                      @for (c of canales(); track c) { <label><input type="radio" name="canal" [value]="c" [ngModel]="canalMovil()" (ngModelChange)="canalMovil.set($event)" /> Correo y {{ nombreCanal(c) }}</label> }
                      @if (errores()['canalAvisoMovil']) { <small class="error-campo">{{ errores()['canalAvisoMovil'] }}</small> }
                    </fieldset>
                  }
                  <label class="pt-check"><input type="checkbox" name="acepta" [ngModel]="acepta()" (ngModelChange)="acepta.set($event)" />
                    <span>Acepto que {{ config.empresa() }} use mis datos para atender la solicitud y comunicarme la respuesta, según el <a routerLink="/portal/privacidad" target="_blank">aviso de privacidad</a>.</span></label>
                  @if (errores()['aceptaCondiciones']) { <small class="error-campo">{{ errores()['aceptaCondiciones'] }}</small> }
                  <button class="btn" type="submit" [disabled]="ocupado()"><app-icono nombre="send" [tam]="16" />{{ ocupado() ? 'Enviando…' : 'Continuar' }}</button>
                </div>
                <p class="pequeno tenue">El plazo de respuesta corre en días hábiles desde que confirma su correo.</p>
              </aside>
            </form>
          }
        }

        @case ('detalle') {
          <nav class="pt-migas" aria-label="Ruta"><a routerLink="/portal/solicitudes">Mis solicitudes</a> › {{ codigoRuta() }}</nav>
          @if (actual(); as s) {
            <ng-container *ngTemplateOutlet="detalleSol; context: { $implicit: s }" />
          } @else if (error()) {
            <div class="pt-vacio"><span class="pt-ico"><app-icono nombre="circle-alert" [tam]="26" /></span><h2>No encontramos esa solicitud</h2><p>{{ error() }}</p>
              <a class="btn sec" routerLink="/portal/solicitudes">Ver mis solicitudes</a></div>
          } @else { <p class="tenue">Cargando…</p> }
        }
      }
    </app-portal-marco>
    <ng-template #detalleSol let-s>
            <div class="pt-cab">
              <div><span class="pt-cod mono tenue">{{ s.codigo }} · {{ s.tipoNombre }}</span><h1>{{ s.asunto }}</h1></div>
              <span [class]="'pt-estado ' + claseEstado(s.estado, s.resultado)">{{ nombreEstado(s.estado, s.resultado) }}</span>
            </div>
            <div class="pt-detalle">
              <div class="pila">
                @if (s.respuesta) {
                  <section class="pt-tarjeta">
                    <div class="pt-respuesta" [class.mal]="s.estado !== 'Atendida'">
                      <h2 style="margin:0;font-size:1.1rem">Respuesta de la institución</h2>
                      @if (s.respondidaEn) { <small class="tenue">{{ s.respondidaEn | date: 'dd/MM/yyyy HH:mm' }}</small> }
                      <p class="pt-texto">{{ s.respuesta }}</p>
                      @if (s.fundamento) { <p class="pt-texto"><b>Fundamento:</b> {{ s.fundamento }}</p> }
                    </div>
                    @if (s.documentos.length) {
                      <h3 style="margin:1.2rem 0 0;font-size:.95rem">Documentos entregados</h3>
                      <div class="pt-docs">
                        @for (d of s.documentos; track d.id) {
                          <div class="pt-doc"><span class="pt-ico"><app-icono nombre="file-text" [tam]="18" /></span>
                            <span style="min-width:0"><b>{{ d.titulo }}</b><small>{{ d.codigo }} · {{ d.nombreArchivo }} · {{ tamano(d.tamano) }}</small></span>
                            <button class="btn sec chico" type="button" (click)="vista() === 'consulta' ? descargarConClave(d.id, d.nombreArchivo) : descargar(s.codigo, d.id, d.nombreArchivo)"><app-icono nombre="download" [tam]="14" />Descargar</button></div>
                        }
                      </div>
                    }
                  </section>
                } @else {
                  <section class="pt-tarjeta"><div class="aviso-banda info"><app-icono nombre="hourglass" /><div>Su solicitud está en trámite. Le avisaremos por correo cuando tenga respuesta; también aparecerá {{ vista() === 'consulta' ? 'en esta consulta' : 'aquí' }}.</div></div></section>
                }
                @if (s.estado === 'Prevenida') {
                  <section class="pt-tarjeta" aria-labelledby="prev-t">
                    <div class="pt-aviso-mal" role="status"><app-icono nombre="circle-alert" [tam]="18" /><span><b id="prev-t">Necesitamos que aclare o complete su solicitud.</b> {{ s.prevencion }}</span></div>
                    <p class="pequeno tenue" style="margin:.6rem 0">Tiene hasta el {{ s.subsanarAntes | date: 'dd/MM/yyyy' }}. Cuando responda, el plazo para atenderla empieza a correr de nuevo; si no responde a tiempo, la solicitud se archivará (Ley 10554).</p>
                    @if (vista() !== 'consulta') {
                      <label class="campo"><span>Su respuesta <em>*</em></span>
                        <textarea name="subsanacion" rows="4" maxlength="4000" [ngModel]="subsanacion()" (ngModelChange)="subsanacion.set($event)"></textarea></label>
                      <button class="btn prim" type="button" style="margin-top:.6rem" [disabled]="subsanacion().trim().length < 3 || ocupado()" (click)="subsanar(s.codigo)">Enviar respuesta</button>
                    } @else { <p class="pequeno">Para responder, ingrese al portal con su cuenta o acuda a la ventanilla.</p> }
                  </section>
                } @else if (s.subsanacion) {
                  <section class="pt-tarjeta"><h2 style="margin:0 0 .4rem;font-size:1rem">Su aclaración</h2><p class="pt-texto">{{ s.subsanacion }}</p></section>
                }
                <section class="pt-tarjeta"><h2 style="margin:0 0 .4rem;font-size:1rem">Lo que solicitó</h2><p class="pt-texto">{{ s.detalle }}</p></section>
                @if (s.puedeOpinar && !opinado()) {
                  <section class="pt-tarjeta encuesta" aria-labelledby="enc-t">
                    <h2 id="enc-t" style="margin:0 0 .3rem;font-size:1rem">¿Cómo le atendimos?</h2>
                    <p class="pequeno tenue" style="margin:0 0 .6rem">Su opinión es anónima para quien lo atendió y nos ayuda a mejorar.</p>
                    <div class="estrellas" role="radiogroup" aria-label="Calificación de 1 a 5">
                      @for (n of [1, 2, 3, 4, 5]; track n) {
                        <button type="button" role="radio" [attr.aria-checked]="puntaje() === n" [class.activa]="puntaje() >= n" (click)="puntaje.set(n)" [attr.aria-label]="n + (n === 1 ? ' estrella' : ' estrellas')">★</button>
                      }
                      <span class="pequeno tenue">{{ ['', 'Muy mala', 'Mala', 'Regular', 'Buena', 'Excelente'][puntaje()] }}</span>
                    </div>
                    <div class="fila" style="gap:.5rem;margin:.6rem 0;flex-wrap:wrap">
                      <span class="pequeno">¿Se resolvió lo que necesitaba?</span>
                      <button type="button" class="chip" [class.activo]="resuelto() === true" (click)="resuelto.set(true)">Sí</button>
                      <button type="button" class="chip" [class.activo]="resuelto() === false" (click)="resuelto.set(false)">No</button>
                    </div>
                    <textarea class="entrada" rows="2" maxlength="1000" aria-label="Comentario (opcional)" placeholder="Comentario (opcional)" [ngModel]="comentarioEnc()" (ngModelChange)="comentarioEnc.set($event)" name="comentarioEnc"></textarea>
                    <button class="btn prim chico" type="button" style="margin-top:.6rem" [disabled]="!puntaje() || ocupado()" (click)="opinar(s.codigo)">Enviar opinión</button>
                  </section>
                } @else if (opinado()) {
                  <section class="pt-tarjeta"><div class="aviso-banda ok"><app-icono nombre="circle-check" /><div>¡Gracias por su opinión!</div></div></section>
                }
              </div>
              <aside>
                <section class="pt-tarjeta">
                  <h2 style="margin:0 0 1rem;font-size:1rem">Recorrido</h2>
                  @if (s.historial?.length) {
                    @if (s.siguiente) { <p class="pt-siguiente" role="status"><app-icono nombre="arrow-right" [tam]="16" /><span><b>Lo que sigue:</b> {{ s.siguiente }}</span></p> }
                    <ol class="pt-linea">
                      @for (h of s.historial; track $index) {
                        <li [class.hecho]="h.estado === 'hecho' || h.estado === 'observado'" [class.actual]="h.estado === 'actual'" [class.ok]="h.clave === 'cierre' && h.estado === 'hecho'">
                          <span class="pt-punto"><app-icono [nombre]="iconoHito(h.clave, h.estado)" [tam]="14" /></span>
                          <div><b>{{ h.titulo }}</b>
                            @if (h.fecha) { <small>{{ h.fecha | date: 'dd/MM/yyyy HH:mm' }}</small> }
                            @if (h.detalle) { <small class="pt-hito-det">{{ h.detalle }}</small> }</div></li>
                      }
                    </ol>
                  } @else {
                  <ol class="pt-linea">
                    <li class="hecho"><span class="pt-punto"><app-icono nombre="check" [tam]="14" /></span><div><b>Recibida</b><small>{{ s.recibidaEn | date: 'dd/MM/yyyy HH:mm' }}</small></div></li>
                    <li [class.hecho]="s.estado !== 'Recibida'" [class.actual]="s.estado === 'Recibida'"><span class="pt-punto"><app-icono nombre="workflow" [tam]="14" /></span>
                      <div><b>En trámite</b><small>{{ s.estado === 'Recibida' ? 'Pendiente de asignar' : 'Asignada a la unidad responsable' }}</small></div></li>
                    <li [class.hecho]="!abierta(s.estado)" [class.ok]="s.estado === 'Atendida'" [class.actual]="s.estado === 'EnTramite'">
                      <span class="pt-punto"><app-icono [nombre]="abierta(s.estado) ? 'clock' : 'circle-check'" [tam]="14" /></span>
                      <div><b>{{ abierta(s.estado) ? 'Respuesta' : nombreEstado(s.estado, s.resultado) }}</b>
                        <small>{{ s.respondidaEn ? (s.respondidaEn | date: 'dd/MM/yyyy HH:mm') : 'A más tardar el ' + (s.vence | date: 'dd/MM/yyyy') }}</small></div></li>
                  </ol>
                  }
                </section>
                <section class="pt-tarjeta">
                  <dl class="pt-datos">
                    <div><dt>Presentada</dt><dd>{{ s.recibidaEn | date: 'dd/MM/yyyy' }}</dd></div>
                    <div><dt>Vence</dt><dd>{{ s.vence | date: 'dd/MM/yyyy' }}</dd></div>
                    @if (s.prorrogaDias) { <div><dt>Prórroga</dt><dd>{{ s.prorrogaDias }} días hábiles</dd></div> }
                  </dl>
                  @if (s.motivoProrroga) { <p class="pequeno tenue" style="margin:.6rem 0 0">Motivo de la prórroga: {{ s.motivoProrroga }}</p> }
                </section>
              </aside>
            </div>
    </ng-template>
  `,
})
export class Portal {
  protected lineas(t: string): string[] { return t.split(/\r?\n/).map((x) => x.replace(/^[-•*]\s*/, '').trim()).filter((x) => x); }
  protected elegirTramite(id: string): void {
    this.tramiteId.set(id ?? '');
    this.datosTramite.set({}); this.docsTramite.set({});
    const tr = this.tramiteSel();
    if (tr && !this.asunto().trim()) this.asunto.set(tr.nombre);
  }
  protected datoTramite(clave: string): string { return this.datosTramite()[clave] ?? ''; }
  protected ponerDato(clave: string, valor: string | number | null): void { this.datosTramite.update((d) => ({ ...d, [clave]: valor == null ? '' : String(valor) })); }
  protected docTramite(nombre: string): File | null { return this.docsTramite()[nombre] ?? null; }
  protected elegirDocTramite(nombre: string, ev: Event): void {
    const input = ev.target as HTMLInputElement;
    const f = input.files?.[0];
    input.value = '';
    if (!f) return;
    if (f.size > 10 * 1024 * 1024) { this.errores.update((e) => ({ ...e, docsTramite: `«${f.name}» pasa de 10 MB.` })); return; }
    this.docsTramite.update((d) => ({ ...d, [nombre]: f }));
  }

  protected iconoHito(clave: string, estado: string): string {
    if (estado === 'pendiente') return 'clock';
    if (estado === 'observado') return 'circle-alert';
    return ({ recibida: 'check', asignada: 'workflow', prorroga: 'calendar-clock', prevencion: 'circle-alert', subsanada: 'pen-line',
      adjunto: 'file-plus-2', complemento: 'file-text', respuesta: 'clock', cierre: 'circle-check' } as Record<string, string>)[clave] ?? 'check';
  }

  protected readonly config = inject(ConfiguracionService);
  protected readonly ciudadano = inject(CiudadanoService);
  private readonly router = inject(Router);

  /** Del enrutador: data.vista, :codigo y los parámetros de consulta. */
  readonly vista = input<Vista>('inicio');
  readonly codigo_ = input<string | undefined>(undefined, { alias: 'codigo' });
  readonly volver = input<string | undefined>();
  private readonly volverFirma = signal<string | null>(null);
  readonly tipoInicial = input<string | undefined>(undefined, { alias: 'tipo' });
  readonly correoInicial = input<string | undefined>(undefined, { alias: 'correo' });

  protected readonly tipos = TIPOS_SOLICITUD;
  protected readonly correo = signal('');
  protected readonly contrasena = signal('');
  /** Instancia de demostración: personas del portal con la contraseña común (solo existe con Demo:Activo en el servidor). */
  protected readonly demo = signal<InfoDemoPortal | null>(null);
  private readonly http = inject(HttpClient);
  protected readonly nombre = signal('');
  protected readonly identificacion = signal('');
  protected readonly telefono = signal('');
  protected readonly canales = signal<string[]>([]);
  protected readonly canalMovil = signal('');
  protected readonly listaCanales = computed(() => this.canales().map((c) => this.nombreCanal(c)).join(' o '));
  protected nombreCanal(c: string): string { return c === 'whatsapp' ? 'WhatsApp' : c === 'sms' ? 'mensaje de texto (SMS)' : c; }
  protected readonly acepta = signal(false);
  protected readonly codigo = signal('');
  protected readonly codigoEnviado = signal(false);
  protected readonly tipo = signal<TipoSolicitud>('InformacionPublica');
  protected readonly asunto = signal('');
  protected readonly detalle = signal('');
  protected readonly medio = signal('Correo y portal ciudadano');
  protected readonly error = signal('');
  protected readonly aviso = signal('');
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly ocupado = signal(false);
  protected readonly cargando = signal(false);
  protected readonly lista = signal<SolicitudCiudadana[]>([]);
  protected readonly actual = signal<SolicitudCiudadanaDetalle | null>(null);
  protected readonly numero = signal('');
  protected readonly clave = signal('');
  protected readonly pendiente = signal<string | null>(null);
  protected readonly recibo = signal<{ codigo: string; clave: string; vence: string } | null>(null);
  protected readonly copiado = signal(false);
  protected readonly docConsulta = signal<ConsultaDocumento | null>(null);
  protected readonly puntaje = signal(0);
  protected readonly resuelto = signal<boolean | null>(null);
  protected readonly comentarioEnc = signal('');
  protected readonly opinado = signal(false);
  protected readonly subsanacion = signal('');
  protected readonly adjuntos = signal<{ id: string; nombreArchivo: string; tamano: number }[]>([]);
  protected readonly subiendo = signal(false);
  protected readonly app = inject(PortalAppService);
  protected readonly tiposArchivo = TIPOS_ARCHIVO;
  protected readonly locales = signal<AdjuntoLocal[]>([]);
  protected readonly ocupadoApp = signal(false);
  protected readonly avisoApp = signal('');
  protected readonly borradorRecuperado = signal(false);
  private readonly borradorListo = signal(false);
  private sigLocal = 0;

  protected readonly codigoRuta = computed(() => this.codigo_() ?? '');
  protected readonly correoFijo = computed(() => !!this.correoInicial());
  protected readonly tramites = signal<TramitePublico[]>([]);
  protected readonly firmaDisponible = signal(false);
  /** Identidad comprobada con la tarjeta que aún no tiene cuenta vinculada (15 minutos). */
  protected readonly firmaPendiente = signal<{ ticket: string; nombre: string; cedula: string } | null>(leerFirmaPendiente());
  protected readonly tramiteId = signal('');
  protected readonly tramiteSel = computed(() => this.tramites().find((t) => t.id === this.tramiteId()) ?? null);
  private readonly datosTramite = signal<Record<string, string>>({});
  private readonly docsTramite = signal<Record<string, File>>({});
  /** Adjuntos opcionales: con cuenta caben 6 por solicitud, menos los documentos obligatorios del trámite. */
  protected readonly maxLocales = computed(() => Math.max(0, Math.min(3, 6 - (this.tramiteSel()?.documentosObligatorios.length ?? 0))));
  protected readonly tipoNombre = computed(() => this.tramiteSel()?.nombre ?? this.tipos.find((t) => t.valor === this.tipo())?.nombre ?? '');
  protected readonly fuerza = computed(() => {
    const c = this.contrasena();
    return [c.length >= 10, /[a-zA-Z]/.test(c) && /\d/.test(c), c.length >= 14, /[^a-zA-Z0-9]/.test(c)].filter(Boolean).length;
  });

  constructor() {
    // Borrador en el celular: tipo, asunto y detalle de la solicitud nueva (nunca datos personales ni archivos).
    effect(() => {
      const datos = { tipo: this.tipo(), asunto: this.asunto(), detalle: this.detalle() };
      // Solo después de recuperar el borrador anterior: si no, el formulario vacío lo borraría al entrar.
      if (this.vista() === 'nueva' && this.borradorListo()) this.app.guardarBorrador('nueva', { ...datos, tipo: datos.asunto || datos.detalle ? datos.tipo : '' });
    });
    // Si se intentó enviar sin señal, se envía sola cuando vuelve la conexión.
    const alVolver = () => { void this.enviarPendiente(); };
    window.addEventListener('online', alVolver);
    inject(DestroyRef).onDestroy(() => window.removeEventListener('online', alVolver));
    void this.ciudadano.tramites().then((t) => this.tramites.set(t));
    void this.ciudadano.firmaDisponible().then((d) => this.firmaDisponible.set(d));
    void firstValueFrom(this.http.get<InfoDemoPortal>('/api/demo')).then((d) => this.demo.set(d?.activo && d.ciudadanos?.length ? d : null)).catch(() => undefined);
    void this.ciudadano.canales().then((c) => { this.canales.set(c); if (this.vista() === 'solicitudes') void this.cargarAvisos(); });
    effect(() => {
      const v = this.vista();
      this.error.set(''); this.aviso.set(''); this.errores.set({});
      if (CON_SESION.includes(v) && !this.ciudadano.activa()) {
        void this.router.navigate(['/portal/ingresar'], { queryParams: { volver: this.router.url } });
        return;
      }
      if (this.correoInicial()) this.correo.set(this.correoInicial()!);
      if (v === 'nueva' && this.tipos.some((t) => t.valor === this.tipoInicial())) this.tipo.set(this.tipoInicial() as TipoSolicitud);
      this.borradorListo.set(false);
      if (v === 'nueva') untracked(() => this.prepararNueva());
      if (v === 'compartido') void this.recibirCompartido();
      if (v === 'solicitudes') { void this.cargarLista(); void this.cargarAvisos(); void this.app.cargar(); }
      if (v === 'detalle' && this.codigo_()) void this.cargarDetalle(this.codigo_()!);
      this.opinado.set(false); this.puntaje.set(0); this.resuelto.set(null); this.comentarioEnc.set('');
      if (v === 'consulta' || v === 'sinCuenta') { this.actual.set(null); this.docConsulta.set(null); this.recibo.set(null); this.pendiente.set(null); }
      if (v === 'ingresar') untracked(() => this.leerRetornoFirma());
      // Desde el QR del comprobante: ?codigo=…#clave=… (la clave viaja en el fragmento, que no llega al servidor).
      if (v === 'consulta' && this.codigo_()) {
        this.numero.set(this.codigo_()!);
        const clave = new URLSearchParams(location.hash.slice(1)).get('clave');
        if (clave) {
          this.clave.set(clave);
          history.replaceState(null, '', location.pathname);
          void this.consultar();
        }
      }
    });
  }

  private fallo(e: unknown): void {
    this.errores.set(erroresCampo(e));
    this.error.set(Object.keys(this.errores()).length ? '' : mensajeError(e));
  }

  /** Si el token venció o se anuló, se vuelve a pedir el ingreso. */
  private sinSesion(e: unknown): boolean {
    if (e instanceof HttpErrorResponse && e.status === 401) {
      this.ciudadano.salir();
      void this.router.navigate(['/portal/ingresar'], { queryParams: { volver: this.router.url } });
      return true;
    }
    return false;
  }


  private destino(): string {
    const v = this.volverFirma() ?? this.volver();
    return v && v.startsWith('/portal/') ? v : '/portal/solicitudes';
  }

  /** Vuelta de RÚBRICA: viene en el fragmento (#firma-ok, #firma-vincular o #firma-error), que no llega al servidor. */
  private leerRetornoFirma(): void {
    const h = new URLSearchParams(location.hash.slice(1));
    const ok = h.get('firma-ok'), vincular = h.get('firma-vincular'), error = h.get('firma-error');
    if (!ok && !vincular && !error) return;
    history.replaceState(null, '', location.pathname);
    const volver = h.get('volver');
    if (volver) this.volverFirma.set(volver);
    if (error) { this.error.set(error); return; }
    if (vincular) {
      const fp = { ticket: vincular, nombre: h.get('nombre') ?? '', cedula: h.get('cedula') ?? '' };
      try { sessionStorage.setItem(FIRMA_PENDIENTE, JSON.stringify(fp)); } catch { /* sin almacenamiento */ }
      this.firmaPendiente.set(fp);
      return;
    }
    this.ocupado.set(true);
    void this.ciudadano.canjearFirma(ok!).then(() => this.router.navigateByUrl(this.destino()))
      .catch((e: unknown) => this.error.set(mensajeError(e, 'No se pudo completar el ingreso con Firma Digital.')))
      .finally(() => this.ocupado.set(false));
  }

  protected urlFirma(): string { return '/api/ciudadano/firma/iniciar?volver=' + encodeURIComponent(this.destino()); }

  protected cancelarFirma(): void {
    try { sessionStorage.removeItem(FIRMA_PENDIENTE); } catch { /* sin almacenamiento */ }
    this.firmaPendiente.set(null);
  }

  protected async vincularFirma(): Promise<void> {
    const fp = this.firmaPendiente();
    if (!fp) return;
    this.ocupado.set(true); this.error.set('');
    try {
      await this.ciudadano.vincularFirma(fp.ticket, this.correo().trim(), this.contrasena());
      this.cancelarFirma();
      await this.router.navigateByUrl(this.destino());
    } catch (e) { this.fallo(e); } finally { this.ocupado.set(false); this.contrasena.set(''); }
  }

  /** Llena el formulario con la persona de demostración elegida e ingresa. */
  protected async usarDemo(correo: string, contrasena: string): Promise<void> {
    this.correo.set(correo);
    this.contrasena.set(contrasena);
    await this.ingresar();
  }

  protected iniciales(nombre: string): string {
    return nombre.split(/\s+/).filter(Boolean).slice(0, 2).map((p) => p[0]).join('').toUpperCase();
  }

  protected async ingresar(): Promise<void> {
    this.ocupado.set(true); this.error.set('');
    try {
      await this.ciudadano.ingresar(this.correo().trim(), this.contrasena());
      await this.router.navigateByUrl(this.destino());
    } catch (e) {
      if (e instanceof HttpErrorResponse && e.status === 403 && (e.error as { sinVerificar?: boolean })?.sinVerificar) {
        await this.ciudadano.reenviar(this.correo().trim()).catch(() => undefined);
        await this.router.navigate(['/portal/confirmar'], { queryParams: { correo: this.correo().trim() } });
      } else this.fallo(e);
    } finally { this.ocupado.set(false); this.contrasena.set(''); }
  }

  protected async registrar(): Promise<void> {
    this.errores.set({}); this.error.set('');
    const local: Record<string, string> = {};
    const fp = this.firmaPendiente();
    if (!fp && this.nombre().trim().length < 3) local['nombreCompleto'] = 'Escriba su nombre completo.';
    if (!/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(this.correo().trim())) local['correo'] = 'Escriba un correo válido.';
    if (this.fuerza() < 2) local['contrasena'] = 'Use al menos 10 caracteres, con letras y números.';
    if (!this.acepta()) local['aceptaCondiciones'] = 'Debe aceptar el uso de sus datos para crear la cuenta.';
    if (Object.keys(local).length) { this.errores.set(local); return; }
    this.ocupado.set(true);
    try {
      await this.ciudadano.registrar({ nombreCompleto: fp ? fp.nombre || 'Firma Digital' : this.nombre().trim(), identificacion: fp ? '' : this.identificacion().trim(), correo: this.correo().trim(),
        telefono: this.telefono().trim(), contrasena: this.contrasena(), aceptaCondiciones: this.acepta(), ticketFirma: fp?.ticket ?? null });
      this.contrasena.set('');
      this.cancelarFirma();
      await this.router.navigate(['/portal/confirmar'], { queryParams: { correo: this.correo().trim() } });
    } catch (e) { this.fallo(e); } finally { this.ocupado.set(false); }
  }

  protected async verificar(): Promise<void> {
    this.ocupado.set(true); this.error.set(''); this.aviso.set('');
    try {
      await this.ciudadano.verificar(this.correo().trim(), this.codigo().trim(), this.contrasena());
      this.contrasena.set('');
      await this.router.navigateByUrl('/portal/solicitudes');
    } catch (e) { this.fallo(e); } finally { this.ocupado.set(false); }
  }

  protected async reenviar(): Promise<void> {
    if (!this.correo().includes('@')) { this.error.set('Escriba su correo primero.'); return; }
    try { await this.ciudadano.reenviar(this.correo().trim()); this.aviso.set('Le enviamos un código nuevo.'); this.error.set(''); } catch (e) { this.fallo(e); }
  }

  protected async recuperar(): Promise<void> {
    this.ocupado.set(true);
    try { await this.ciudadano.recuperar(this.correo().trim()); this.codigoEnviado.set(true); } catch (e) { this.fallo(e); } finally { this.ocupado.set(false); }
  }

  protected async restablecer(): Promise<void> {
    this.ocupado.set(true); this.error.set('');
    try {
      await this.ciudadano.restablecer(this.correo().trim(), this.codigo().trim(), this.contrasena());
      await this.router.navigateByUrl('/portal/solicitudes');
    } catch (e) { this.fallo(e); } finally { this.ocupado.set(false); }
  }

  private async cargarAvisos(): Promise<void> {
    if (!this.canales().length) return;
    try { const y = await this.ciudadano.yo(); this.telefono.set(y.telefono ?? ''); this.canalMovil.set(y.canalAvisoMovil ?? ''); } catch { /* sin datos */ }
  }

  protected async guardarAvisos(): Promise<void> {
    this.ocupado.set(true); this.errores.set({}); this.aviso.set('');
    try {
      await this.ciudadano.cambiarAvisos(this.telefono(), this.canalMovil());
      this.aviso.set('Listo: así le avisaremos.');
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { canalAvisoMovil: mensajeError(e) });
    } finally { this.ocupado.set(false); }
  }

  private async cargarLista(): Promise<void> {
    this.cargando.set(true);
    try { this.lista.set(await this.ciudadano.solicitudes()); } catch (e) { if (!this.sinSesion(e)) this.fallo(e); } finally { this.cargando.set(false); }
  }

  private async cargarDetalle(codigo: string): Promise<void> {
    this.actual.set(null);
    try { this.actual.set(await this.ciudadano.solicitud(codigo)); } catch (e) { if (!this.sinSesion(e)) this.error.set(mensajeError(e, 'La solicitud no existe o no es suya.')); }
  }

  protected async solicitar(): Promise<void> {
    const local: Record<string, string> = {};
    const tr = this.tramiteSel();
    if (this.asunto().trim().length < 5) local['asunto'] = 'Escriba un asunto de al menos 5 caracteres.';
    if (!tr && this.detalle().trim().length < 20) local['detalle'] = 'Describa lo que necesita (al menos 20 caracteres).';
    if (tr) {
      for (const c of tr.campos) if (c.obligatorio && !(this.datosTramite()[c.clave] ?? '').trim()) local['datos.' + c.clave] = `Complete «${c.etiqueta}».`;
      const faltan = tr.documentosObligatorios.filter((d) => !this.docsTramite()[d]);
      if (faltan.length) local['docsTramite'] = `Falta adjuntar: ${faltan.join('; ')}.`;
    }
    this.errores.set(local); this.error.set('');
    if (Object.keys(local).length) return;
    this.ocupado.set(true);
    try {
      if (!navigator.onLine) {
        if (tr) { this.error.set('No hay conexión. Los trámites con documentos se envían cuando vuelva la señal.'); return; }
        if (this.locales().length) { this.error.set('No hay conexión. Los adjuntos no se pueden guardar en el celular: envíe la solicitud cuando vuelva la señal.'); return; }
        this.app.marcarEnvioPendiente();
        this.aviso.set('No hay conexión. La solicitud quedó guardada en este celular y se enviará sola cuando vuelva la señal (con el portal abierto).');
        return;
      }
      const detalle = this.detalle().trim() || (tr ? `Solicito el trámite «${tr.nombre}».` : '');
      const r = await this.ciudadano.solicitar({ tipo: this.tipo(), asunto: this.asunto().trim(), detalle: detalle.length < 20 ? detalle.padEnd(20, '.') : detalle,
        medioNotificacion: this.medio(), tramiteId: tr?.id ?? null, datos: tr ? this.datosTramite() : null });
      this.app.borrarBorrador('nueva');
      this.asunto.set(''); this.detalle.set('');
      const fallidos: string[] = [];
      for (const [nombre, archivo] of Object.entries(tr ? this.docsTramite() : {})) {
        try { await this.ciudadano.adjuntarConCuenta(r.codigo, archivo); } catch (e) { fallidos.push(`${nombre} (${mensajeError(e)})`); }
      }
      this.docsTramite.set({}); this.datosTramite.set({}); this.tramiteId.set('');
      fallidos.push(...await this.subirLocales(r.codigo));
      await this.router.navigate(['/portal/solicitudes', r.codigo]);
      if (fallidos.length) alert(`La solicitud ${r.codigo} se registró, pero no se pudo adjuntar: ${fallidos.join('; ')}. Puede presentarlo de nuevo indicando el número.`);
    } catch (e) { if (!this.sinSesion(e)) this.fallo(e); } finally { this.ocupado.set(false); }
  }

  /** Sube los adjuntos elegidos antes de enviar. Devuelve los que fallaron, con el motivo. */
  private async subirLocales(codigo: string): Promise<string[]> {
    const fallidos: string[] = [];
    for (const a of this.locales()) {
      try { await this.ciudadano.adjuntarConCuenta(codigo, a.paginas ?? a.archivo!, a.paginas ? a.nombre : undefined); }
      catch (e) { fallidos.push(`${a.nombre} (${mensajeError(e)})`); }
    }
    this.locales.set([]);
    return fallidos;
  }

  private async enviarPendiente(): Promise<void> {
    if (!this.app.envioPendiente() || !this.ciudadano.activa()) return;
    const b = this.app.leerBorrador('nueva');
    if (!b?.['asunto'] || !b['detalle']) { this.app.borrarBorrador('nueva'); return; }
    try {
      const tipo = this.tipos.some((t) => t.valor === b['tipo']) ? (b['tipo'] as TipoSolicitud) : 'InformacionPublica';
      const r = await this.ciudadano.solicitar({ tipo, asunto: b['asunto'], detalle: b['detalle'], medioNotificacion: 'Correo y portal ciudadano' });
      this.app.borrarBorrador('nueva');
      this.asunto.set(''); this.detalle.set('');
      await this.router.navigate(['/portal/solicitudes', r.codigo]);
    } catch { /* se reintenta la próxima vez que vuelva la conexión */ }
  }

  private prepararNueva(): void {
    const c = this.app.compartido();
    if (c) {
      this.app.compartido.set(null);
      this.locales.set(c.archivos.map((f) => ({ id: ++this.sigLocal, nombre: f.name, archivo: f })));
      if (c.texto && !this.detalle()) this.detalle.set(c.texto.slice(0, 4000));
      this.aviso.set(c.archivos.length ? `Se agregaron ${c.archivos.length} archivo(s) compartido(s). Complete el asunto y envíe.` : 'Se agregó el texto compartido.');
    }
    const b = this.app.leerBorrador('nueva');
    if (b && !this.asunto() && !this.detalle()) {
      if (this.tipos.some((t) => t.valor === b['tipo'])) this.tipo.set(b['tipo'] as TipoSolicitud);
      this.asunto.set(b['asunto'] ?? ''); this.detalle.set(b['detalle'] ?? '');
      this.borradorRecuperado.set(!!(b['asunto'] || b['detalle']));
    }
    this.borradorListo.set(true);
    if (this.app.envioPendiente() && navigator.onLine) void this.enviarPendiente();
  }

  protected descartarBorrador(): void {
    this.app.borrarBorrador('nueva');
    this.asunto.set(''); this.detalle.set(''); this.borradorRecuperado.set(false);
  }

  private async recibirCompartido(): Promise<void> {
    await this.app.tomarCompartido();
    await this.router.navigateByUrl(this.ciudadano.activa() ? '/portal/solicitudes/nueva' : '/portal/presentar', { replaceUrl: true });
  }

  // ───────────── Adjuntos elegidos antes de enviar ─────────────

  protected readonly elegirLocal = (ev: Event): void => {
    const input = ev.target as HTMLInputElement;
    const f = input.files?.[0];
    input.value = '';
    if (!f) return;
    if (f.size > 10 * 1024 * 1024) { this.errores.set({ archivo: 'El archivo supera el máximo de 10 MB.' }); return; }
    this.errores.set({});
    this.locales.update((l) => [...l, { id: ++this.sigLocal, nombre: f.name, archivo: f }]);
  };

  protected readonly fotosLocal = async (ev: Event): Promise<void> => {
    const paginas = await this.leerFotos(ev);
    if (!paginas) return;
    const n = this.locales().filter((x) => x.paginas).length + 1;
    this.locales.update((l) => [...l, { id: ++this.sigLocal, nombre: n === 1 ? 'Documento fotografiado' : `Documento fotografiado ${n}`, paginas }]);
  };

  protected quitarLocal(id: number): void { this.locales.update((l) => l.filter((x) => x.id !== id)); }

  /** Fotos de un documento: se reducen en el celular (pesan menos y suben rápido) y el servidor las une en un PDF. */
  private async leerFotos(ev: Event): Promise<File[] | null> {
    const input = ev.target as HTMLInputElement;
    const fotos = Array.from(input.files ?? []);
    input.value = '';
    if (!fotos.length) return null;
    if (fotos.length > 20) { this.errores.set({ archivo: 'Se admiten hasta 20 fotos por documento.' }); return null; }
    this.subiendo.set(true); this.errores.set({});
    try { return await Promise.all(fotos.map((f) => comprimirFoto(f))); } finally { this.subiendo.set(false); }
  }

  // ───────────── Mi cuenta en este celular ─────────────

  private async enApp(accion: () => Promise<string | null | void>): Promise<void> {
    this.ocupadoApp.set(true); this.avisoApp.set('');
    try { const m = await accion(); if (m) this.avisoApp.set(m); }
    catch (e) { if (!this.sinSesion(e)) this.avisoApp.set(cancelado(e) ? 'Se canceló.' : mensajeError(e)); }
    finally { this.ocupadoApp.set(false); }
  }

  protected activarAvisos() { return this.enApp(async () => (await this.app.activarAvisos()) ?? 'Listo: le avisaremos en este celular cuando su trámite cambie.'); }
  protected desactivarAvisos() { return this.enApp(async () => { await this.app.desactivarAvisos(); return 'Este celular ya no recibirá avisos.'; }); }
  protected probarAvisos() { return this.enApp(async () => { await this.app.probarAvisos(); return 'Enviamos un aviso de prueba.'; }); }
  protected crearLlave() {
    return this.enApp(async () => {
      const nombre = /iphone|ipad/i.test(navigator.userAgent) ? 'iPhone o iPad' : /android/i.test(navigator.userAgent) ? 'Celular Android' : 'Este dispositivo';
      await this.app.crearLlave(nombre);
      return 'Listo: la próxima vez puede ingresar con la huella, el rostro o el PIN de este celular.';
    });
  }
  protected quitarLlave(id: string) { return this.enApp(async () => { await this.app.quitarLlave(id); return 'Se quitó la llave.'; }); }

  protected async ingresarConLlave(): Promise<void> {
    this.ocupado.set(true); this.error.set('');
    try {
      this.ciudadano.guardar(await this.app.ingresarConLlave());
      await this.router.navigateByUrl(this.destino());
    } catch (e) {
      if (!cancelado(e)) this.error.set(e instanceof HttpErrorResponse ? mensajeError(e) : 'No se pudo usar la llave de este celular. Ingrese con su contraseña.');
    } finally { this.ocupado.set(false); }
  }

  protected async descargar(codigo: string, id: string, nombre: string | null): Promise<void> {
    try {
      const blob = await this.ciudadano.descargar(codigo, id);
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url; a.download = nombre ?? 'documento';
      a.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch (e) { if (!this.sinSesion(e)) this.error.set(mensajeError(e, 'No se pudo descargar el documento.')); }
  }

  /** Derecho de acceso (Ley 8968, art. 7): descarga en JSON todo lo que el portal guarda sobre la persona. */
  protected async misDatos(): Promise<void> {
    try {
      const datos = await this.ciudadano.misDatos();
      const enlace = URL.createObjectURL(new Blob([JSON.stringify(datos, null, 2)], { type: 'application/json' }));
      Object.assign(document.createElement('a'), { href: enlace, download: 'mis-datos.json' }).click();
      setTimeout(() => URL.revokeObjectURL(enlace), 60_000);
    } catch (e) { this.fallo(e); }
  }

  protected async subsanar(codigo: string): Promise<void> {
    this.ocupado.set(true);
    try {
      this.actual.set(await this.ciudadano.subsanar(codigo, this.subsanacion().trim()));
      this.subsanacion.set('');
    } catch (e) { this.fallo(e); } finally { this.ocupado.set(false); }
  }

  protected async opinar(codigo: string): Promise<void> {
    this.ocupado.set(true);
    try {
      await this.ciudadano.opinar(codigo, this.vista() === 'consulta' ? this.clave().trim() : null, this.puntaje(), this.resuelto(), this.comentarioEnc());
      this.opinado.set(true);
    } catch (e) { this.fallo(e); } finally { this.ocupado.set(false); }
  }

  protected async consultar(): Promise<void> {
    this.ocupado.set(true); this.error.set(''); this.errores.set({});
    try {
      const r = await this.ciudadano.consultar(this.numero().trim(), this.clave().trim());
      if ('clase' in r && r.clase === 'documento') { this.docConsulta.set(r); this.actual.set(null); }
      else { this.actual.set(r as SolicitudCiudadanaDetalle); this.docConsulta.set(null); }
    } catch (e) { this.fallo(e); } finally { this.ocupado.set(false); }
  }

  protected async descargarConClave(id: string, nombre: string | null): Promise<void> {
    try { this.bajar(await this.ciudadano.descargarConClave(this.numero().trim(), this.clave().trim(), id), nombre); }
    catch (e) { this.error.set(mensajeError(e, 'No se pudo descargar el documento.')); }
  }

  protected async presentarSinCuenta(): Promise<void> {
    const local: Record<string, string> = {};
    if (this.nombre().trim().length < 3) local['nombre'] = 'Escriba su nombre completo.';
    if (!/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(this.correo().trim())) local['correo'] = 'Escriba un correo válido.';
    if (this.asunto().trim().length < 5) local['asunto'] = 'Escriba un asunto de al menos 5 caracteres.';
    if (this.detalle().trim().length < 20) local['detalle'] = 'Describa lo que necesita (al menos 20 caracteres).';
    if (!this.acepta()) local['aceptaCondiciones'] = 'Debe aceptar el uso de sus datos para presentar la solicitud.';
    this.errores.set(local); this.error.set('');
    if (Object.keys(local).length) return;
    this.ocupado.set(true);
    try {
      const r = await this.ciudadano.presentarSinCuenta({ tipo: this.tipo(), nombre: this.nombre().trim(), identificacion: this.identificacion().trim(), correo: this.correo().trim(),
        telefono: this.telefono().trim(), asunto: this.asunto().trim(), detalle: this.detalle().trim(), medioNotificacion: 'Correo electrónico', aceptaCondiciones: this.acepta(),
        canalAvisoMovil: this.canalMovil() || null });
      this.codigo.set(''); this.adjuntos.set([]); this.pendiente.set(r.id);
      const c = this.app.compartido();
      if (c?.archivos.length) {
        this.app.compartido.set(null);
        for (const f of c.archivos) await this.subirSinCuenta(f);
      }
    } catch (e) { this.fallo(e); } finally { this.ocupado.set(false); }
  }

  protected async confirmarSinCuenta(): Promise<void> {
    this.ocupado.set(true); this.error.set(''); this.errores.set({});
    try {
      this.recibo.set(await this.ciudadano.confirmarSinCuenta(this.pendiente()!, this.codigo().trim()));
      this.asunto.set(''); this.detalle.set(''); this.pendiente.set(null);
    } catch (e) { this.fallo(e); } finally { this.ocupado.set(false); }
  }

  protected readonly adjuntarSinCuentaEv = async (ev: Event): Promise<void> => {
    const input = ev.target as HTMLInputElement;
    const archivo = input.files?.[0];
    input.value = '';
    if (archivo) await this.subirSinCuenta(archivo);
  };

  protected readonly fotosSinCuentaEv = async (ev: Event): Promise<void> => {
    const paginas = await this.leerFotos(ev);
    if (paginas) await this.subirSinCuenta(paginas, 'Documento fotografiado');
  };

  private async subirSinCuenta(archivo: File | File[], titulo?: string): Promise<void> {
    if (!this.pendiente()) return;
    if (!Array.isArray(archivo) && archivo.size > 10 * 1024 * 1024) { this.errores.set({ archivo: 'El archivo supera el máximo de 10 MB.' }); return; }
    this.subiendo.set(true); this.errores.set({});
    try {
      const a = await this.ciudadano.adjuntarSinCuenta(this.pendiente()!, archivo, titulo);
      this.adjuntos.update((l) => [...l, a]);
    } catch (e) { this.fallo(e); } finally { this.subiendo.set(false); }
  }

  protected async quitarAdjunto(id: string): Promise<void> {
    try { await this.ciudadano.quitarAdjuntoSinCuenta(this.pendiente()!, id); this.adjuntos.update((l) => l.filter((x) => x.id !== id)); }
    catch (e) { this.fallo(e); }
  }

  protected async copiarClave(codigo: string, clave: string): Promise<void> {
    try { await navigator.clipboard.writeText(`Solicitud ${codigo} · clave ${clave}`); this.copiado.set(true); } catch { this.copiado.set(false); }
  }

  protected async verRecibo(codigo: string, clave: string): Promise<void> {
    this.numero.set(codigo); this.clave.set(clave);
    await this.router.navigateByUrl('/portal/consulta');
    await this.consultar();
  }

  private bajar(blob: Blob, nombre: string | null): void {
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url; a.download = nombre ?? 'documento';
    a.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  }

  protected nombreEstadoDoc(e: ConsultaDocumento['estado']): string {
    return { Recibido: 'Recibido', EnTramite: 'En trámite', Atendido: 'Atendido', Respondido: 'Respondido' }[e];
  }

  protected abierta(e: EstadoSolicitud): boolean { return e === 'Recibida' || e === 'EnTramite'; }

  protected nombreEstado(e: EstadoSolicitud, r: ResultadoSolicitud | null): string {
    if (e === 'Atendida') return r === 'Parcial' ? 'Aprobada parcialmente' : 'Aprobada';
    if (e === 'Rechazada') return r === 'Inadmisible' ? 'Inadmisible' : 'Denegada';
    return { Recibida: 'Recibida', EnTramite: 'En trámite', Desistida: 'Archivada', Prevenida: 'Requiere su aclaración' }[e] ?? e;
  }

  protected claseEstado(e: EstadoSolicitud, r: ResultadoSolicitud | null): string {
    if (e === 'Atendida') return r === 'Parcial' ? 'aviso' : 'ok';
    if (e === 'Rechazada' || e === 'Desistida') return 'neutro';
    if (e === 'Prevenida') return 'aviso';
    return '';
  }

  protected tamano(b: number): string {
    return b >= 1048576 ? `${(b / 1048576).toFixed(1)} MB` : `${Math.max(1, Math.round(b / 1024))} KB`;
  }
}
