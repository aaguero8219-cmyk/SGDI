import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe, HacePipe } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { ArchivadoSistema } from './archivado';

import { preguntar } from '@shared/pregunta';
interface Cliente {
  id: string; nombre: string; descripcion: string | null; tipo: 'Api' | 'Scim'; prefijo: string; activo: boolean; venceEn: string | null; ipsPermitidas: string | null;
  ultimoUso: string | null; ultimaIp: string | null; creadoEn: string; cuentaServicio: string; roles: string[]; webhooks: number;
}
interface Webhook { id: string; clienteApiId: string; url: string; eventos: string[]; activa: boolean; fallosSeguidos: number; ultimaEntrega: string | null; creadoEn: string; }
interface Entrega { id: string; evento: string; estado: string; intentos: number; codigoRespuesta: number | null; ultimoError: string | null; creadoEn: string; proximoIntento: string; }
interface Evento { codigo: string; nombre: string; }
interface Rol { id: string; codigo: string; nombre: string; }

/** Sistemas conectados: claves de API (con cuenta de servicio y roles), aprovisionamiento SCIM y webhooks firmados. */
@Component({
  selector: 'app-sistemas',
  imports: [FormsModule, Icono, FechaPipe, HacePipe, ArchivadoSistema],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Administración</div><h1>Sistemas conectados</h1>
        <p>Otros sistemas usan la API con su propia clave y una cuenta de servicio: aplican sus roles y los accesos por documento como a cualquier persona.
          El directorio de la empresa puede crear y desactivar cuentas por SCIM.</p></div>
      <button class="btn" type="button" (click)="abrirNuevo()"><app-icono nombre="plus" [tam]="16" />Conectar sistema</button>
    </div>
    <details class="tarjeta ayuda-api">
      <summary><b>Registrar documentos desde otra aplicación</b> <span class="tenue">— los mismos pasos que «Registrar documento» y «Recepción»</span></summary>
      <p>Conecte la aplicación como sistema de tipo API, con un rol que pueda crear documentos (por ejemplo, Gestor documental o Colaborador), y
        use su clave en el encabezado <code>X-Api-Key</code>:</p>
      <ul>
        <li><code>GET /api/registro-externo/esquema</code>: campos, obligatorios y valores admitidos (tipos, niveles, canales, series, unidades).</li>
        <li><code>GET /api/registro-externo/personas</code>, <code>/entes-externos</code> y <code>/expedientes</code>: búsqueda de remitentes, destinatarios y expedientes abiertos.</li>
        <li><code>POST /api/registro-externo/documentos</code>: registra el documento (multipart o JSON con Base64), con remitente y destinatarios
          internos o externos, expediente o serie, y distribución a unidades o personas. No duplica: la misma referencia devuelve «Duplicado».</li>
        <li><code>GET /api/registro-externo/documentos/&#123;referencia&#125;</code>: estado del documento y de su distribución, con las respuestas.</li>
      </ul>
      <p class="tenue">Documentación técnica completa en <code>docs/API-REGISTRO-EXTERNO.md</code> y especificación OpenAPI en <code>docs/openapi-registro-externo.yaml</code>. Para que SGDI archive solo, con perfil y metadatos propios, use «Archivado automático».</p>
    </details>
    <details class="tarjeta ayuda-api">
      <summary><b>Control de acuerdos desde otro sistema</b> <span class="tenue">— actas, sitio web, ERP</span></summary>
      <p>Conecte el sistema como tipo API con un rol que tenga los permisos de acuerdos que necesite y, para registrar o dar seguimiento, agregue su cuenta de
        servicio como Secretaría del órgano. Se aplican los mismos permisos y la misma confidencialidad que a las personas.</p>
      <ul>
        <li><code>GET /api/acuerdos</code> y <code>GET /api/acuerdos/&#123;id&#125;</code>: búsqueda y ficha completa.</li>
        <li><code>POST /api/acuerdos</code>, <code>/comunicar</code>, <code>/avances</code>, <code>/informes</code>: registro y seguimiento.</li>
        <li>Webhooks: <code>acuerdo.registro</code>, <code>acuerdo.comunicado</code>, <code>acuerdo.cumplido</code>, <code>acuerdo.sin_efecto</code> y otros.</li>
      </ul>
      <p class="tenue">Especificación OpenAPI en <span class="mono">/openapi/acuerdos.json</span> (con la clave) y guía en <code>docs/API-ACUERDOS.md</code>.</p>
    </details>
    <section class="tarjeta">
      <div class="tabla-envoltura">
        <table class="tabla">
          <thead><tr><th>Sistema</th><th>Tipo</th><th class="ocultar-movil">Cuenta y roles</th><th>Último uso</th><th><span class="sr">Acciones</span></th></tr></thead>
          <tbody>
            @for (c of clientes(); track c.id) {
              <tr [class.anulado]="!c.activo">
                <td><b>{{ c.nombre }}</b>@if (!c.activo) { <span class="pastilla error">Desactivado</span> }<br />
                  <small class="mono tenue">sgdi_{{ c.prefijo }}_…</small>@if (c.descripcion) { <small class="tenue"> · {{ c.descripcion }}</small> }</td>
                <td><span class="pastilla">{{ c.tipo === 'Scim' ? 'SCIM' : 'API' }}</span></td>
                <td class="ocultar-movil pequeno"><span class="mono">{{ c.cuentaServicio }}</span><br />{{ c.roles.join(', ') || '—' }}
                  @if (c.ipsPermitidas) { <br /><small class="tenue">Solo desde {{ c.ipsPermitidas }}</small> }
                  @if (c.venceEn) { <br /><small class="tenue">Vence {{ c.venceEn | fecha: false }}</small> }</td>
                <td class="pequeno">@if (c.ultimoUso) { {{ c.ultimoUso | hace }}<br /><small class="tenue mono">{{ c.ultimaIp }}</small> } @else { <span class="tenue">Nunca</span> }</td>
                <td><div class="fila-btn" style="justify-content:flex-end">
                  @if (c.tipo === 'Api') { <button class="btn sec chico" type="button" (click)="archivado()?.abrir(c.id, c.nombre)"><app-icono nombre="archive" [tam]="14" />Archivado automático</button> }
                  @if (c.tipo === 'Api') { <button class="btn sec chico" type="button" (click)="verWebhooks(c)"><app-icono nombre="send" [tam]="14" />Webhooks ({{ c.webhooks }})</button> }
                  <button class="btn fantasma chico" type="button" (click)="regenerar(c)"><app-icono nombre="key-round" [tam]="14" />Nueva clave</button>
                  <button class="btn fantasma chico" type="button" (click)="estado(c)"><app-icono [nombre]="c.activo ? 'circle-x' : 'circle-check'" [tam]="14" />{{ c.activo ? 'Desactivar' : 'Activar' }}</button>
                </div></td>
              </tr>
            } @empty { <tr><td colspan="5" class="tenue pequeno">Aún no hay sistemas conectados.</td></tr> }
          </tbody>
        </table>
      </div>
    </section>
    <section class="tarjeta pila pequeno">
      <b>Cómo conectar</b>
      <span><b>API:</b> envíe la clave en <span class="mono">X-Api-Key: sgdi_…</span> o <span class="mono">Authorization: Bearer sgdi_…</span>. La documentación OpenAPI está en <span class="mono">/openapi/v1.json</span>.</span>
      <span><b>SCIM (Entra ID, Okta…):</b> URL del inquilino <span class="mono">{{ origen }}/scim/v2</span> y como token secreto la clave del sistema de tipo SCIM.
        Las cuentas creadas reciben el rol de Parametrización → «Rol de las cuentas aprovisionadas» y entran con OpenID Connect o firma digital.</span>
      <span><b>Webhooks:</b> POST con <span class="mono">X-Sgdi-Firma: t=…,v1=…</span> = HMAC-SHA256 del secreto sobre <span class="mono">t + "." + cuerpo</span>. El cuerpo lleva solo identificadores: consulte el detalle con la API.</span>
    </section>

    <app-archivado-sistema />
    <dialog #dlgNuevo aria-labelledby="tit-nuevo-sis">
      <form (ngSubmit)="crear()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-nuevo-sis">Conectar sistema</h2><p>La clave se muestra una sola vez.</p></div>
          <button class="cerrar" type="button" (click)="dlgNuevo.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          <div class="fila-form">
            <label class="campo"><span>Nombre <em>*</em></span><input name="nombre" maxlength="160" [ngModel]="nombre()" (ngModelChange)="nombre.set($event)" [attr.aria-invalid]="!!errores()['nombre']" /></label>
            <label class="campo"><span>Tipo</span><select name="tipo" [ngModel]="tipo()" (ngModelChange)="tipo.set($event)"><option value="Api">API (otro sistema)</option><option value="Scim">SCIM (directorio de usuarios)</option></select></label>
          </div>
          <label class="campo"><span>Descripción</span><input name="desc" maxlength="500" [ngModel]="descripcion()" (ngModelChange)="descripcion.set($event)" /></label>
          @if (tipo() === 'Api') {
            <fieldset class="grupo-campos"><legend>Roles de la cuenta de servicio</legend>
              @for (r of roles(); track r.id) {
                <label class="interruptor pequeno"><input type="checkbox" [checked]="rolesSel().includes(r.id)" (change)="alternarRol(r.id)" /> {{ r.nombre }}</label>
              }
              <small class="ayuda">No se admiten roles que administren cuentas, roles, parámetros o integraciones.</small>
              @if (errores()['roles']) { <small class="error-campo">{{ errores()['roles'] }}</small> }
            </fieldset>
          }
          <div class="fila-form">
            <label class="campo"><span>Vence</span><input type="date" name="vence" [ngModel]="vence()" (ngModelChange)="vence.set($event)" /></label>
            <label class="campo"><span>Solo desde (IP o red CIDR)</span><input name="ips" placeholder="10.0.0.0/24, 192.168.1.5" [ngModel]="ips()" (ngModelChange)="ips.set($event)" [attr.aria-invalid]="!!errores()['ipsPermitidas']" />
              @if (errores()['ipsPermitidas']) { <small class="error-campo">{{ errores()['ipsPermitidas'] }}</small> }</label>
          </div>
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlgNuevo.close()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="!nombre().trim()"><app-icono nombre="key-round" [tam]="16" />Crear y generar clave</button></div>
      </form>
    </dialog>

    <dialog #dlgSecreto aria-labelledby="tit-secreto">
      <div class="dlg-cab"><div><h2 id="tit-secreto">{{ secretoTitulo() }}</h2><p>Cópiela ahora y guárdela en la bóveda del otro sistema: no se vuelve a mostrar.</p></div></div>
      <div class="dlg-cuerpo">
        <div class="codigo-secreto mono">{{ secreto() }}</div>
        <button class="btn sec chico" type="button" (click)="copiar()"><app-icono nombre="copy" [tam]="14" />Copiar</button>
      </div>
      <div class="dlg-pie"><button class="btn" type="button" (click)="cerrarSecreto()">Ya la guardé</button></div>
    </dialog>

    <dialog #dlgWebhooks aria-labelledby="tit-wh" class="ancho">
      <div class="dlg-cab"><div><h2 id="tit-wh">Webhooks de {{ actual()?.nombre }}</h2><p>Avisos firmados cuando ocurren eventos. Solo HTTPS y fuera de la red interna.</p></div>
        <button class="cerrar" type="button" (click)="dlgWebhooks.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
      <div class="dlg-cuerpo">
        @for (w of webhooks(); track w.id) {
          <article class="firma-verificada" [class.ok]="w.activa" [class.error]="!w.activa">
            <header><b class="mono" style="overflow-wrap:anywhere">{{ w.url }}</b>
              <span class="pastilla" [class.ok]="w.activa" [class.error]="!w.activa">{{ w.activa ? 'Activa' : 'Pausada (' + w.fallosSeguidos + ' fallos)' }}</span></header>
            <small>{{ nombresEventos(w.eventos) }}</small>
            <div class="fila-btn">
              <button class="btn sec chico" type="button" (click)="probar(w)"><app-icono nombre="send" [tam]="14" />Enviar prueba</button>
              <button class="btn fantasma chico" type="button" (click)="verEntregas(w)"><app-icono nombre="list-checks" [tam]="14" />Entregas</button>
              @if (!w.activa) { <button class="btn fantasma chico" type="button" (click)="reactivar(w)"><app-icono nombre="rotate-ccw" [tam]="14" />Reactivar</button> }
              <button class="btn fantasma chico" type="button" (click)="quitarWebhook(w)"><app-icono nombre="trash-2" [tam]="14" />Quitar</button>
            </div>
            @if (entregasDe() === w.id) {
              <table class="tabla densa"><thead><tr><th>Evento</th><th>Estado</th><th>Intentos</th><th>Fecha</th></tr></thead><tbody>
                @for (e of entregas(); track e.id) {
                  <tr><td class="mono">{{ e.evento }}</td><td><span class="pastilla" [class.ok]="e.estado === 'Entregada'" [class.error]="e.estado === 'Fallida'" [title]="e.ultimoError ?? ''">{{ e.estado }}@if (e.codigoRespuesta) { · {{ e.codigoRespuesta }} }</span></td>
                    <td>{{ e.intentos }}</td><td class="pequeno">{{ e.creadoEn | fecha }}</td></tr>
                } @empty { <tr><td colspan="4" class="tenue pequeno">Sin entregas.</td></tr> }
              </tbody></table>
            }
          </article>
        } @empty { <p class="tenue pequeno">Sin suscripciones.</p> }
        <fieldset class="grupo-campos" style="margin-top:1rem"><legend>Nueva suscripción</legend>
          <label class="campo"><span>URL de destino</span><input name="urlwh" placeholder="https://erp.empresa.com/sgdi/eventos" [ngModel]="urlWebhook()" (ngModelChange)="urlWebhook.set($event)" [attr.aria-invalid]="!!errores()['url']" />
            @if (errores()['url']) { <small class="error-campo">{{ errores()['url'] }}</small> }</label>
          <div class="rejilla-ajustes">
            @for (e of eventos(); track e.codigo) {
              <label class="interruptor pequeno" style="justify-content:flex-start;flex-direction:row-reverse;gap:8px"><input type="checkbox" [checked]="eventosSel().includes(e.codigo)" (change)="alternarEvento(e.codigo)" /> {{ e.nombre }}</label>
            }
          </div>
          <button class="btn sec" type="button" (click)="crearWebhook()" [disabled]="!urlWebhook().trim() || !eventosSel().length" style="justify-self:start"><app-icono nombre="plus" [tam]="16" />Suscribir</button>
        </fieldset>
      </div>
    </dialog>
  `,
})
export class Sistemas {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly origen = location.origin;
  protected readonly archivado = viewChild(ArchivadoSistema);
  protected readonly clientes = signal<Cliente[]>([]);
  protected readonly roles = signal<Rol[]>([]);
  protected readonly eventos = signal<Evento[]>([]);
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly nombre = signal('');
  protected readonly descripcion = signal('');
  protected readonly tipo = signal<'Api' | 'Scim'>('Api');
  protected readonly rolesSel = signal<string[]>([]);
  protected readonly vence = signal('');
  protected readonly ips = signal('');
  protected readonly secreto = signal('');
  protected readonly secretoTitulo = signal('');
  protected readonly actual = signal<Cliente | null>(null);
  protected readonly webhooks = signal<Webhook[]>([]);
  protected readonly urlWebhook = signal('');
  protected readonly eventosSel = signal<string[]>([]);
  protected readonly entregas = signal<Entrega[]>([]);
  protected readonly entregasDe = signal<string | null>(null);
  private readonly dlgNuevo = viewChild<ElementRef<HTMLDialogElement>>('dlgNuevo');
  private readonly dlgSecreto = viewChild<ElementRef<HTMLDialogElement>>('dlgSecreto');
  private readonly dlgWebhooks = viewChild<ElementRef<HTMLDialogElement>>('dlgWebhooks');

  constructor() {
    void this.cargar();
    void firstValueFrom(this.http.get<Rol[]>('/api/roles')).then((r) => this.roles.set(r)).catch(() => undefined);
    void firstValueFrom(this.http.get<Evento[]>('/api/sistemas/eventos')).then((e) => this.eventos.set(e)).catch(() => undefined);
  }

  private async cargar(): Promise<void> {
    try { this.clientes.set(await firstValueFrom(this.http.get<Cliente[]>('/api/sistemas'))); } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected nombresEventos(c: string[]): string {
    return c.map((x) => this.eventos().find((e) => e.codigo === x)?.nombre ?? x).join(' · ');
  }

  protected abrirNuevo(): void {
    this.nombre.set(''); this.descripcion.set(''); this.tipo.set('Api'); this.rolesSel.set([]); this.vence.set(''); this.ips.set(''); this.errores.set({});
    this.dlgNuevo()?.nativeElement.showModal();
  }

  protected alternarRol(id: string): void {
    this.rolesSel.update((l) => (l.includes(id) ? l.filter((x) => x !== id) : [...l, id]));
  }

  protected alternarEvento(c: string): void {
    this.eventosSel.update((l) => (l.includes(c) ? l.filter((x) => x !== c) : [...l, c]));
  }

  private mostrarSecreto(titulo: string, valor: string): void {
    this.secretoTitulo.set(titulo);
    this.secreto.set(valor);
    this.dlgSecreto()?.nativeElement.showModal();
  }

  protected cerrarSecreto(): void {
    this.secreto.set('');
    this.dlgSecreto()?.nativeElement.close();
  }

  protected async copiar(): Promise<void> {
    try { await navigator.clipboard.writeText(this.secreto()); this.avisos.ok('Copiado.'); } catch { this.avisos.error('No se pudo copiar: selecciónela a mano.'); }
  }

  protected async crear(): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.post<{ id: string; clave: string }>('/api/sistemas', {
        nombre: this.nombre().trim(), descripcion: this.descripcion().trim() || null, tipo: this.tipo(), roles: this.rolesSel(),
        venceEn: this.vence() ? new Date(`${this.vence()}T23:59:59`).toISOString() : null, ipsPermitidas: this.ips().trim() || null,
      }));
      this.dlgNuevo()?.nativeElement.close();
      this.mostrarSecreto(`Clave de ${this.nombre().trim()}`, r.clave);
      await this.cargar();
    } catch (e) {
      this.errores.set(erroresCampo(e));
      this.avisos.error(mensajeError(e));
    }
  }

  protected async regenerar(c: Cliente): Promise<void> {
    if (!await preguntar(`¿Generar una clave nueva para «${c.nombre}»? La actual deja de funcionar de inmediato.`)) return;
    try {
      const r = await firstValueFrom(this.http.post<{ clave: string }>(`/api/sistemas/${c.id}/clave`, {}));
      this.mostrarSecreto(`Nueva clave de ${c.nombre}`, r.clave);
      await this.cargar();
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async estado(c: Cliente): Promise<void> {
    try { await firstValueFrom(this.http.post(`/api/sistemas/${c.id}/${c.activo ? 'desactivar' : 'activar'}`, {})); await this.cargar(); } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async verWebhooks(c: Cliente): Promise<void> {
    this.actual.set(c);
    this.urlWebhook.set(''); this.eventosSel.set([]); this.entregasDe.set(null); this.errores.set({});
    await this.cargarWebhooks();
    this.dlgWebhooks()?.nativeElement.showModal();
  }

  private async cargarWebhooks(): Promise<void> {
    const c = this.actual();
    if (c) this.webhooks.set(await firstValueFrom(this.http.get<Webhook[]>(`/api/sistemas/${c.id}/webhooks`)));
  }

  protected async crearWebhook(): Promise<void> {
    const c = this.actual();
    if (!c) return;
    try {
      const r = await firstValueFrom(this.http.post<{ secreto: string }>(`/api/sistemas/${c.id}/webhooks`, { url: this.urlWebhook().trim(), eventos: this.eventosSel() }));
      this.urlWebhook.set(''); this.eventosSel.set([]);
      await this.cargarWebhooks();
      this.mostrarSecreto('Secreto de firma del webhook', r.secreto);
      void this.cargar();
    } catch (e) {
      this.errores.set(erroresCampo(e));
      this.avisos.error(mensajeError(e));
    }
  }

  protected async probar(w: Webhook): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.post<Entrega>(`/api/sistemas/webhooks/${w.id}/probar`, {}));
      if (r.estado === 'Entregada') this.avisos.ok(`Prueba entregada (HTTP ${r.codigoRespuesta}).`);
      else this.avisos.error(`No se entregó: ${r.ultimoError ?? r.estado}`);
      await this.verEntregas(w, true);
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async verEntregas(w: Webhook, forzar = false): Promise<void> {
    if (this.entregasDe() === w.id && !forzar) { this.entregasDe.set(null); return; }
    this.entregas.set(await firstValueFrom(this.http.get<Entrega[]>(`/api/sistemas/webhooks/${w.id}/entregas`)));
    this.entregasDe.set(w.id);
  }

  protected async reactivar(w: Webhook): Promise<void> {
    await firstValueFrom(this.http.post(`/api/sistemas/webhooks/${w.id}/reactivar`, {}));
    await this.cargarWebhooks();
  }

  protected async quitarWebhook(w: Webhook): Promise<void> {
    if (!await preguntar('¿Quitar la suscripción? Dejarán de enviarse estos eventos.')) return;
    await firstValueFrom(this.http.delete(`/api/sistemas/webhooks/${w.id}`));
    await this.cargarWebhooks();
    void this.cargar();
  }
}
