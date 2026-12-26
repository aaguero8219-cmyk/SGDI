import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Pestanas } from '@shared/pestanas';
import { pedirTexto, preguntar } from '@shared/pregunta';

type EstadoIncidente = 'Abierto' | 'Notificado' | 'Cerrado';
interface Incidente {
  id: string; codigo: string; detectadoEn: string; descripcion: string; datosAfectados: string; personasAfectadas: number | null; medidas: string | null;
  estado: EstadoIncidente; avisarAntes: string; titularesAvisadosEn: string | null; titularesAvisados: number; agenciaAvisadaEn: string | null;
  cerradoEn: string | null; cierre: string | null; vencido: boolean;
}
interface Resumen {
  aviso: { version: number; texto: string; publicado: string | null };
  versiones: { version: number; publicadoEn: string; aceptaciones: number }[];
  consentimientos: number; incidentes: Incidente[];
}
interface Consentimiento { id: string; correo: string; finalidad: string; versionAviso: number; otorgadoEn: string; ip: string | null; revocadoEn: string | null }

/**
 * Protección de datos personales (Ley 8968 y Decreto 37554-JP): aviso de privacidad versionado, consentimientos, registro de
 * vulneraciones con aviso a las personas afectadas y exportación de los datos de una persona.
 */
@Component({
  selector: 'app-privacidad',
  imports: [FormsModule, Icono, Pestanas, FechaPipe, Vacio],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Transparencia</div><h1>Datos personales</h1>
        <p>Aviso de privacidad, consentimientos, vulneraciones de seguridad y derecho de acceso de las personas (Ley 8968).</p></div>
    </div>

    <div class="pestanas" appPestanas="panel-privacidad" aria-label="Secciones" style="margin-bottom:1rem">
      <button type="button" role="tab" [attr.aria-selected]="pestana() === 'incidentes'" (click)="pestana.set('incidentes')"><app-icono nombre="shield-alert" [tam]="16" />Vulneraciones</button>
      <button type="button" role="tab" [attr.aria-selected]="pestana() === 'aviso'" (click)="pestana.set('aviso')"><app-icono nombre="file-text" [tam]="16" />Aviso de privacidad</button>
      <button type="button" role="tab" [attr.aria-selected]="pestana() === 'consentimientos'" (click)="abrirConsentimientos()"><app-icono nombre="circle-check" [tam]="16" />Consentimientos</button>
      <button type="button" role="tab" [attr.aria-selected]="pestana() === 'titular'" (click)="pestana.set('titular')"><app-icono nombre="circle-user" [tam]="16" />Datos de una persona</button>
    </div>

    <div id="panel-privacidad">
    @if (pestana() === 'incidentes') {
      <form class="tarjeta" (ngSubmit)="registrar()" novalidate style="margin-bottom:1rem">
        <div class="tarjeta-cab"><div><h2>Registrar una vulneración</h2>
          <p class="pequeno tenue">Pérdida, acceso no autorizado, divulgación o alteración de datos personales. Hay que avisar a las personas afectadas dentro de 5 días hábiles desde que se detectó (Decreto 37554-JP).</p></div></div>
        <div class="rejilla-campos">
          <label class="campo"><span>Detectada el</span><input type="datetime-local" name="iDet" [ngModel]="iDetectado()" (ngModelChange)="iDetectado.set($event)" /><small class="ayuda">Vacío: ahora.</small></label>
          <label class="campo"><span>Personas afectadas (aprox.)</span><input type="number" min="0" name="iPers" [ngModel]="iPersonas()" (ngModelChange)="iPersonas.set($event)" /></label>
        </div>
        <label class="campo"><span>Qué ocurrió <em>*</em></span><textarea name="iDesc" rows="3" maxlength="4000" [ngModel]="iDescripcion()" (ngModelChange)="iDescripcion.set($event)"></textarea></label>
        <label class="campo"><span>Datos comprometidos <em>*</em></span><input name="iDatos" maxlength="1000" placeholder="Nombre, cédula, correo…" [ngModel]="iDatos()" (ngModelChange)="iDatos.set($event)" /></label>
        <label class="campo"><span>Medidas adoptadas</span><textarea name="iMed" rows="2" maxlength="4000" [ngModel]="iMedidas()" (ngModelChange)="iMedidas.set($event)"></textarea></label>
        <button class="btn" type="submit" [disabled]="ocupado() || iDescripcion().trim().length < 10 || iDatos().trim().length < 3"><app-icono nombre="plus" [tam]="16" />Registrar</button>
      </form>
      <section class="tarjeta">
        <div class="tarjeta-cab"><h2>Registro de vulneraciones</h2></div>
        <div class="tabla-envoltura"><table class="tabla">
          <thead><tr><th>Código</th><th>Detectada</th><th>Qué ocurrió</th><th>Avisar antes del</th><th>Estado</th><th></th></tr></thead>
          <tbody>
            @for (i of resumen()?.incidentes ?? []; track i.id) {
              <tr>
                <td class="mono">{{ i.codigo }}</td><td>{{ i.detectadoEn | fecha }}</td>
                <td><b>{{ i.datosAfectados }}</b><br /><small class="tenue">{{ i.descripcion }}</small>
                  @if (i.cierre) { <br /><small>Cierre: {{ i.cierre }}</small> }</td>
                <td [style.color]="i.vencido ? 'var(--error)' : null">{{ i.avisarAntes | fecha: false }}@if (i.vencido) { <br /><small>vencido</small> }</td>
                <td>{{ nombreEstado(i) }}
                  @if (i.titularesAvisadosEn) { <br /><small class="tenue">{{ i.titularesAvisados }} avisos el {{ i.titularesAvisadosEn | fecha: false }}</small> }
                  @if (i.agenciaAvisadaEn) { <br /><small class="tenue">PRODHAB: {{ i.agenciaAvisadaEn | fecha: false }}</small> }</td>
                <td class="fila-btn">
                  @if (i.estado !== 'Cerrado') {
                    <button class="btn sec chico" type="button" (click)="avisar(i)"><app-icono nombre="mail" [tam]="14" />Avisar a afectados</button>
                    @if (!i.agenciaAvisadaEn) { <button class="btn fantasma chico" type="button" (click)="agencia(i)">Avisé a la PRODHAB</button> }
                    <button class="btn fantasma chico" type="button" (click)="cerrar(i)">Cerrar</button>
                  }
                </td>
              </tr>
            } @empty { <tr><td colspan="6"><app-vacio icono="shield-check" titulo="Sin vulneraciones registradas" texto="Si se detecta una, regístrela de inmediato: el plazo para avisar corre desde que se detectó." /></td></tr> }
          </tbody>
        </table></div>
      </section>
    } @else if (pestana() === 'aviso') {
      <section class="tarjeta">
        <div class="tarjeta-cab"><div><h2>Aviso de privacidad</h2>
          <p class="pequeno tenue">Se muestra en el portal y se enlaza al crear una cuenta o presentar sin cuenta. Cada publicación es una versión nueva; cada consentimiento guarda la versión que la persona aceptó.
            @if (resumen()?.aviso?.version === 0) { Todavía no se ha publicado ninguno: el portal muestra un texto base. }</p></div></div>
        <label class="campo"><span>Texto</span><textarea name="aviso" rows="14" maxlength="20000" [ngModel]="textoAviso()" (ngModelChange)="textoAviso.set($event)"></textarea>
          <small class="ayuda">Responsable, finalidades, destinatarios, conservación, derechos (acceso, rectificación, cancelación, oposición) y cómo ejercerlos. Mínimo 200 caracteres.</small></label>
        <button class="btn" type="button" (click)="publicar()" [disabled]="ocupado() || textoAviso().trim().length < 200"><app-icono nombre="send" [tam]="16" />Publicar nueva versión</button>
        @if (resumen()?.versiones?.length) {
          <h3 style="margin:1.2rem 0 .4rem;font-size:.95rem">Versiones</h3>
          <ul class="lista">@for (v of resumen()!.versiones; track v.version) { <li class="fila-entre"><span>Versión {{ v.version }} · {{ v.publicadoEn | fecha }}</span><small class="tenue">{{ v.aceptaciones }} aceptaciones</small></li> }</ul>
        }
      </section>
    } @else if (pestana() === 'consentimientos') {
      <section class="tarjeta">
        <div class="tarjeta-cab"><div><h2>Consentimientos</h2><p class="pequeno tenue">{{ resumen()?.consentimientos ?? 0 }} registrados. Se guardan al crear una cuenta y al presentar una solicitud sin cuenta.</p></div>
          <input class="entrada compacta" type="search" name="bCorreo" aria-label="Buscar por correo" placeholder="Buscar por correo" [ngModel]="bCorreo()" (ngModelChange)="bCorreo.set($event)" (keyup.enter)="abrirConsentimientos()" /></div>
        <div class="tabla-envoltura"><table class="tabla">
          <thead><tr><th>Correo</th><th>Finalidad</th><th>Versión del aviso</th><th>Fecha</th><th>IP</th></tr></thead>
          <tbody>
            @for (c of consentimientos(); track c.id) { <tr><td>{{ c.correo }}</td><td>{{ c.finalidad }}</td><td>{{ c.versionAviso || 'Texto base' }}</td><td>{{ c.otorgadoEn | fecha }}</td><td class="mono">{{ c.ip ?? '—' }}</td></tr> }
            @empty { <tr><td colspan="5"><app-vacio icono="circle-check" titulo="Sin consentimientos" texto="No hay consentimientos con este filtro." /></td></tr> }
          </tbody>
        </table></div>
      </section>
    } @else {
      <form class="tarjeta" (ngSubmit)="exportarTitular()" novalidate>
        <div class="tarjeta-cab"><div><h2>Datos de una persona</h2>
          <p class="pequeno tenue">Para atender una solicitud de acceso a datos personales (Ley 8968, art. 7): descarga todo lo que el sistema guarda de la persona por su correo (cuenta del portal, solicitudes, accesos a expedientes y consentimientos). Queda registrado en la bitácora.</p></div></div>
        <label class="campo"><span>Correo de la persona <em>*</em></span><input type="email" name="tCorreo" maxlength="254" [ngModel]="tCorreo()" (ngModelChange)="tCorreo.set($event)" /></label>
        <button class="btn" type="submit" [disabled]="ocupado() || !tCorreo().includes('@')"><app-icono nombre="download" [tam]="16" />Descargar sus datos</button>
      </form>
    }
    </div>
  `,
})
export class Privacidad implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly pestana = signal<'incidentes' | 'aviso' | 'consentimientos' | 'titular'>('incidentes');
  protected readonly resumen = signal<Resumen | null>(null);
  protected readonly consentimientos = signal<Consentimiento[]>([]);
  protected readonly ocupado = signal(false);
  protected readonly textoAviso = signal('');
  protected readonly bCorreo = signal('');
  protected readonly tCorreo = signal('');
  protected readonly iDetectado = signal('');
  protected readonly iPersonas = signal<number | null>(null);
  protected readonly iDescripcion = signal('');
  protected readonly iDatos = signal('');
  protected readonly iMedidas = signal('');

  ngOnInit(): void { void this.cargar(); }

  private async cargar(): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.get<Resumen>('/api/privacidad'));
      this.resumen.set(r);
      if (!this.textoAviso()) this.textoAviso.set(r.aviso.texto);
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected nombreEstado(i: Incidente): string {
    return { Abierto: 'Abierto', Notificado: 'Afectados avisados', Cerrado: 'Cerrado' }[i.estado];
  }

  private async hacer(llamada: () => Promise<unknown>, ok: string): Promise<boolean> {
    this.ocupado.set(true);
    try {
      await llamada();
      this.avisos.ok(ok);
      await this.cargar();
      return true;
    } catch (e) {
      this.avisos.error(mensajeError(e));
      return false;
    } finally { this.ocupado.set(false); }
  }

  protected async registrar(): Promise<void> {
    const cuerpo = {
      descripcion: this.iDescripcion().trim(), datosAfectados: this.iDatos().trim(), medidas: this.iMedidas().trim() || null,
      personasAfectadas: this.iPersonas() ?? null, detectadoEn: this.iDetectado() ? new Date(this.iDetectado()).toISOString() : null,
    };
    if (await this.hacer(() => firstValueFrom(this.http.post('/api/privacidad/incidentes', cuerpo)), 'Vulneración registrada.')) {
      this.iDescripcion.set(''); this.iDatos.set(''); this.iMedidas.set(''); this.iPersonas.set(null); this.iDetectado.set('');
    }
  }

  protected async avisar(i: Incidente): Promise<void> {
    const correos = await pedirTexto(`Correos de las personas afectadas por ${i.codigo}, separados por coma o uno por línea. Recibirán qué ocurrió, qué datos se comprometieron y las medidas adoptadas.`,
      { etiqueta: 'Correos', minimo: 5, maximo: 200000, ayuda: 'Se valida cada correo; los repetidos se envían una vez.' });
    if (!correos) return;
    this.ocupado.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ enviados: number; total: number }>(`/api/privacidad/incidentes/${i.id}/avisar`, { correos }));
      this.avisos.ok(`Aviso enviado a ${r.enviados} de ${r.total} personas.`);
      await this.cargar();
    } catch (e) { this.avisos.error(mensajeError(e)); } finally { this.ocupado.set(false); }
  }

  protected async agencia(i: Incidente): Promise<void> {
    if (!await preguntar(`¿Registrar que se avisó a la Agencia de Protección de Datos de los Habitantes (PRODHAB) sobre ${i.codigo}?`)) return;
    await this.hacer(() => firstValueFrom(this.http.post(`/api/privacidad/incidentes/${i.id}/agencia`, {})), 'Aviso a la PRODHAB registrado.');
  }

  protected async cerrar(i: Incidente): Promise<void> {
    const cierre = await pedirTexto(`Cómo se resolvió ${i.codigo}`, { etiqueta: 'Resolución', minimo: 10, maximo: 2000 });
    if (!cierre) return;
    await this.hacer(() => firstValueFrom(this.http.post(`/api/privacidad/incidentes/${i.id}/cerrar`, { cierre })), 'Vulneración cerrada.');
  }

  protected async publicar(): Promise<void> {
    if (!await preguntar('¿Publicar esta versión del aviso de privacidad? Se mostrará en el portal desde ahora.')) return;
    await this.hacer(() => firstValueFrom(this.http.post('/api/privacidad/aviso', { texto: this.textoAviso().trim() })), 'Aviso de privacidad publicado.');
  }

  protected async abrirConsentimientos(): Promise<void> {
    this.pestana.set('consentimientos');
    try {
      const q = this.bCorreo().trim();
      this.consentimientos.set(await firstValueFrom(this.http.get<Consentimiento[]>('/api/privacidad/consentimientos', { params: q ? { correo: q } : {} })));
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async exportarTitular(): Promise<void> {
    this.ocupado.set(true);
    try {
      const correo = this.tCorreo().trim();
      const datos = await firstValueFrom(this.http.get('/api/privacidad/titular', { params: { correo } }));
      const enlace = URL.createObjectURL(new Blob([JSON.stringify(datos, null, 2)], { type: 'application/json' }));
      Object.assign(document.createElement('a'), { href: enlace, download: `datos-${correo}.json` }).click();
      setTimeout(() => URL.revokeObjectURL(enlace), 60_000);
    } catch (e) { this.avisos.error(mensajeError(e)); } finally { this.ocupado.set(false); }
  }
}
