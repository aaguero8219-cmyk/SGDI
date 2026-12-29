import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { CiudadanoService, TIPOS_SOLICITUD } from '@core/ciudadano';
import { ConfiguracionService } from '@core/configuracion.service';
import { Icono } from '@shared/icono';

interface Cifras {
  anio: number; recibidas: number; respondidas: number; enTramite: number; concedidasPct: number | null; enPlazoPct: number | null;
  promedioDiasHabiles: number | null; delPortal: number; porMes: { mes: string; recibidas: number; respondidas: number }[];
  porTipo: { tipo: string; total: number; plazo: number }[]; archivoActivo: boolean; seriesPublicadas: number; expedientesPublicados: number; actualizado: string;
}

const MESES = ['ene', 'feb', 'mar', 'abr', 'may', 'jun', 'jul', 'ago', 'sep', 'oct', 'nov', 'dic'];
const MESES_LARGO = ['enero', 'febrero', 'marzo', 'abril', 'mayo', 'junio', 'julio', 'agosto', 'septiembre', 'octubre', 'noviembre', 'diciembre'];

/**
 * Portada del sitio público: franja con búsqueda y panel de cifras en vivo, accesos, transparencia en números
 * (solicitudes por mes, por tipo y plazos de ley), cómo funciona, archivo histórico y preguntas frecuentes.
 * Las cifras son agregadas: nunca muestran personas ni asuntos.
 */
@Component({
  selector: 'app-portal-inicio',
  imports: [FormsModule, RouterLink, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="pt-heroe">
      <div class="pt-ancho pt-heroe-in">
        <div class="pt-heroe-texto">
          <span class="pt-etiqueta"><i></i>Transparencia y acceso a la información</span>
          <h1>La información pública de {{ config.empresa() }}, <em>a un clic</em>.</h1>
          <p class="pt-bajada">Solicite información, siga su trámite en línea y reciba la respuesta con los documentos entregados. Consulte el archivo histórico y verifique documentos firmados.</p>
          <form class="pt-buscar" role="search" (ngSubmit)="buscar()">
            <app-icono nombre="search" [tam]="18" />
            <label class="sr" for="pt-q">Buscar en el archivo histórico</label>
            <input id="pt-q" name="q" type="search" placeholder="Buscar series, expedientes, actas…" [ngModel]="q()" (ngModelChange)="q.set($event)" />
            <button class="btn" type="submit" [disabled]="q().trim().length < 3">Buscar</button>
          </form>
          <div class="pt-sugerencias" aria-label="Búsquedas sugeridas">
            <span>Sugerencias:</span>
            @for (s of sugerencias; track s) { <button type="button" (click)="q.set(s); buscar()">{{ s }}</button> }
          </div>
        </div>

        <aside class="pt-panel" aria-labelledby="pt-panel-tit">
          <div class="pt-panel-cab">
            <h2 id="pt-panel-tit">Transparencia {{ cifras()?.anio ?? anio }}</h2>
            <span class="pt-vivo"><i></i>Datos del sistema</span>
          </div>
          @if (cifras(); as c) {
            <div class="pt-panel-anillo">
              <div class="pt-anillo" [style.--pct]="c.enPlazoPct ?? 0" role="img" [attr.aria-label]="c.enPlazoPct === null ? 'Sin respuestas registradas este año' : c.enPlazoPct + ' % respondidas dentro del plazo de ley'">
                <b>{{ c.enPlazoPct === null ? '—' : c.enPlazoPct + '%' }}</b>
              </div>
              <div><b>Respondidas en plazo</b><small>Solicitudes respondidas dentro de los días hábiles que fija la ley.</small></div>
            </div>
            <dl class="pt-panel-datos">
              <div><dt>Recibidas</dt><dd>{{ n(c.recibidas) }}</dd></div>
              <div><dt>Respondidas</dt><dd>{{ n(c.respondidas) }}</dd></div>
              <div><dt>En trámite</dt><dd>{{ n(c.enTramite) }}</dd></div>
              <div><dt>Días hábiles en promedio</dt><dd>{{ c.promedioDiasHabiles ?? '—' }}</dd></div>
            </dl>
          } @else {
            <div class="pt-panel-cargando" aria-hidden="true"><span></span><span></span><span></span></div>
          }
        </aside>
      </div>
    </section>

    <div class="pt-ancho">
      <nav class="pt-mosaico" aria-label="Accesos rápidos">
        <a class="pt-acceso destacado" routerLink="/portal/solicitudes/nueva">
          <span class="pt-ico"><app-icono nombre="send" [tam]="20" /></span><b>Solicitar información</b>
          <p>Información pública, derecho de petición o sus datos personales.</p><span class="pt-ir">Empezar <app-icono nombre="arrow-right" [tam]="14" /></span>
        </a>
        <a class="pt-acceso" routerLink="/portal/consulta">
          <span class="pt-ico"><app-icono nombre="search" [tam]="20" /></span><b>Consultar sin cuenta</b>
          <p>Con el número de su solicitud y la clave de consulta.</p><span class="pt-ir">Consultar <app-icono nombre="arrow-right" [tam]="14" /></span>
        </a>
        <a class="pt-acceso" [routerLink]="ciudadano.activa() ? '/portal/solicitudes' : '/portal/ingresar'">
          <span class="pt-ico"><app-icono nombre="inbox" [tam]="20" /></span><b>Mis solicitudes</b>
          <p>Vea en qué etapa está cada trámite y lea las respuestas.</p><span class="pt-ir">{{ ciudadano.activa() ? 'Ver mis solicitudes' : 'Ingresar' }} <app-icono nombre="arrow-right" [tam]="14" /></span>
        </a>
        <a class="pt-acceso" [routerLink]="ciudadano.activa() ? '/portal/expedientes' : '/portal/ingresar'" [queryParams]="ciudadano.activa() ? null : { volver: '/portal/expedientes' }">
          <span class="pt-ico"><app-icono nombre="folder-open" [tam]="20" /></span><b>Entes y gobiernos locales</b>
          <p>Municipalidades y otras organizaciones: consulte los expedientes de su organización o pida acceso a uno.</p><span class="pt-ir">{{ ciudadano.activa() ? 'Ver expedientes' : 'Ingresar' }} <app-icono nombre="arrow-right" [tam]="14" /></span>
        </a>
        @if (config.citas()) {
          <a class="pt-acceso" routerLink="/portal/cita">
            <span class="pt-ico"><app-icono nombre="calendar-clock" [tam]="20" /></span><b>Cita para la ventanilla</b>
            <p>Reserve un espacio para entregar o retirar documentos sin hacer fila.</p><span class="pt-ir">Reservar <app-icono nombre="arrow-right" [tam]="14" /></span>
          </a>
        }
        <a class="pt-acceso" routerLink="/consulta">
          <span class="pt-ico"><app-icono nombre="landmark" [tam]="20" /></span><b>Archivo histórico</b>
          <p>Fondos, series y expedientes de conservación permanente.</p><span class="pt-ir">Explorar <app-icono nombre="arrow-right" [tam]="14" /></span>
        </a>
        <a class="pt-acceso" routerLink="/verificar">
          <span class="pt-ico"><app-icono nombre="badge-check" [tam]="20" /></span><b>Verificar un documento</b>
          <p>Compruebe la autenticidad de un documento firmado por la institución.</p><span class="pt-ir">Verificar <app-icono nombre="arrow-right" [tam]="14" /></span>
        </a>
      </nav>

      @if (cifras(); as c) {
        <section class="pt-seccion" aria-labelledby="pt-cifras-tit">
          <header>
            <div><span class="pt-ceja">Rendición de cuentas</span><h2 id="pt-cifras-tit">Transparencia en números</h2>
              <p>Cómo atiende {{ config.empresa() }} las solicitudes de información. Datos agregados, sin información de personas.</p></div>
            <small class="pt-actualizado">Actualizado {{ hora(c.actualizado) }}</small>
          </header>
          <div class="pt-kpis">
            <div class="pt-kpi"><span class="pt-ico"><app-icono nombre="inbox" [tam]="18" /></span><b>{{ n(c.recibidas) }}</b><span>Solicitudes recibidas en {{ c.anio }}</span></div>
            <div class="pt-kpi"><span class="pt-ico"><app-icono nombre="circle-check" [tam]="18" /></span><b>{{ c.concedidasPct === null ? '—' : c.concedidasPct + '%' }}</b><span>Concedidas total o parcialmente</span></div>
            <div class="pt-kpi"><span class="pt-ico"><app-icono nombre="clock" [tam]="18" /></span><b>{{ c.promedioDiasHabiles ?? '—' }}</b><span>Días hábiles promedio para responder</span></div>
            <div class="pt-kpi"><span class="pt-ico"><app-icono nombre="monitor" [tam]="18" /></span><b>{{ n(c.delPortal) }}</b><span>Presentadas en este portal en {{ c.anio }}</span></div>
          </div>
          <div class="pt-graficos">
            <figure class="pt-grafico pt-grafico-meses">
              <figcaption><b>Solicitudes recibidas por mes</b><small>Últimos 12 meses · toque o pase el cursor sobre una barra para ver las respondidas</small></figcaption>
              <div class="pt-barras" role="list">
                @for (m of meses(); track m.mes) {
                  <div class="pt-barra-col" role="listitem" tabindex="0" [attr.aria-label]="m.largo + ': ' + m.recibidas + ' recibidas, ' + m.respondidas + ' respondidas'">
                    <span class="pt-barra-val">{{ m.recibidas || '' }}</span>
                    <span class="pt-barra-fill" [style.height.%]="m.alto"></span>
                    <span class="pt-barra-mes">{{ m.corto }}</span>
                    <span class="pt-tip" aria-hidden="true"><b>{{ m.largo }}</b>{{ m.recibidas }} recibidas<br />{{ m.respondidas }} respondidas</span>
                  </div>
                }
              </div>
              @if (!c.recibidas && !totalMeses()) { <p class="pt-nota">Todavía no hay solicitudes registradas en este período.</p> }
            </figure>
            <figure class="pt-grafico">
              <figcaption><b>Por tipo de solicitud en {{ c.anio }}</b><small>Con el plazo de respuesta que fija la ley</small></figcaption>
              <ul class="pt-tipos-barra">
                @for (t of porTipo(); track t.tipo) {
                  <li>
                    <div class="pt-tipos-fila"><span>{{ t.nombre }}</span><b>{{ t.total }}</b></div>
                    <span class="pt-pista"><span [style.width.%]="t.ancho"></span></span>
                    <small>{{ t.plazo }} días hábiles</small>
                  </li>
                }
              </ul>
            </figure>
          </div>
        </section>
      }

      <section class="pt-seccion" aria-labelledby="pt-derechos">
        <header><div><span class="pt-ceja">Sus derechos</span><h2 id="pt-derechos">Qué puede solicitar</h2><p>Elija el tipo de solicitud; cada uno tiene su plazo de respuesta en días hábiles.</p></div>
          <a class="btn sec" routerLink="/portal/solicitudes/nueva">Nueva solicitud</a></header>
        <div class="pt-derechos-grid">
          @for (t of tipos; track t.valor) {
            <a class="pt-derecho" routerLink="/portal/solicitudes/nueva" [queryParams]="{ tipo: t.valor }">
              <span class="pt-ico"><app-icono [nombre]="t.icono" [tam]="18" /></span>
              <span class="pt-derecho-txt"><b>{{ t.nombre }}</b><small>{{ t.ayuda }}</small></span>
              @if (plazo(t.valor); as p) { <span class="pt-plazo">{{ p }} días</span> }
            </a>
          }
        </div>
      </section>

      <section class="pt-seccion" aria-labelledby="pt-como">
        <header><div><span class="pt-ceja">Paso a paso</span><h2 id="pt-como">Cómo funciona</h2></div></header>
        <ol class="pt-pasos">
          <li><span>1</span><b>Cree su cuenta</b><p>Con su correo electrónico. Le enviamos un código para confirmarlo.</p></li>
          <li><span>2</span><b>Presente su solicitud</b><p>Elija el tipo, describa lo que necesita y envíela. Recibe un número de seguimiento.</p></li>
          <li><span>3</span><b>Siga el trámite</b><p>Vea cuándo se recibe, cuándo se tramita y cuántos días hábiles quedan.</p></li>
          <li><span>4</span><b>Reciba la respuesta</b><p>Le avisamos por correo; en el portal lee la respuesta y descarga los documentos.</p></li>
        </ol>
      </section>

      <section class="pt-franja-archivo" aria-labelledby="pt-archivo">
        <div>
          <span class="pt-ceja">Memoria institucional</span>
          <h2 id="pt-archivo">Archivo histórico</h2>
          <p>Documentos de conservación permanente, descritos según normas archivísticas y disponibles para la consulta pública.</p>
          <a class="btn" routerLink="/consulta"><app-icono nombre="landmark" [tam]="16" />Explorar el archivo</a>
        </div>
        @if (cifras()?.archivoActivo && (cifras()!.seriesPublicadas || cifras()!.expedientesPublicados)) {
          <dl class="pt-archivo-datos">
            <div><dt>Series descritas</dt><dd>{{ n(cifras()!.seriesPublicadas) }}</dd></div>
            <div><dt>Expedientes publicados</dt><dd>{{ n(cifras()!.expedientesPublicados) }}</dd></div>
          </dl>
        } @else {
          <ul class="pt-archivo-lista">
            <li><span><app-icono nombre="landmark" [tam]="16" /></span>Fondos y series documentales de la institución</li>
            <li><span><app-icono nombre="folder-open" [tam]="16" /></span>Expedientes de conservación permanente</li>
            <li><span><app-icono nombre="users" [tam]="16" /></span>Autoridades: órganos y personas productoras</li>
          </ul>
        }
      </section>

      <section class="pt-seccion" aria-labelledby="pt-faq">
        <header><div><span class="pt-ceja">Ayuda</span><h2 id="pt-faq">Preguntas frecuentes</h2></div></header>
        <div class="pt-faq">
          <details><summary>¿Necesito una cuenta para solicitar información?</summary>
            <p>Sí. La cuenta le permite seguir su trámite, recibir la respuesta en un solo lugar y descargar los documentos entregados. Solo necesita un correo electrónico.</p></details>
          <details><summary>¿Cuánto tarda la respuesta?</summary>
            <p>Depende del tipo de solicitud: {{ textoPlazos() }}. Los plazos se cuentan en días hábiles, sin fines de semana ni feriados.</p></details>
          <details><summary>¿Qué pasa si la información contiene datos personales?</summary>
            <p>Se entrega una versión pública: una copia del documento con los datos protegidos tachados de forma irreversible, como lo exige la ley.</p></details>
          <details><summary>¿Cómo sé si un documento firmado es auténtico?</summary>
            <p>En <a routerLink="/verificar">Verificar un documento</a> puede comprobar la firma digital y el sello de un documento emitido por la institución.</p></details>
          <details><summary>¿Puedo consultar mis datos personales?</summary>
            <p>Sí. Elija «Mis datos personales» para saber qué datos suyos conserva la institución, o «Corregir» o «Eliminar» para pedir cambios.</p></details>
          <details><summary>¿Qué hago si no recibo el correo de confirmación?</summary>
            <p>Revise la carpeta de correo no deseado. Desde la pantalla de ingreso puede pedir que le enviemos un código nuevo.</p></details>
        </div>
      </section>

      <section class="pt-cta-final">
        <div><h2>¿Necesita información de {{ config.empresa() }}?</h2><p>Presente su solicitud en minutos y reciba la respuesta en este portal.</p></div>
        <a class="btn" routerLink="/portal/solicitudes/nueva"><app-icono nombre="send" [tam]="16" />Solicitar información</a>
      </section>
    </div>
  `,
})
export class PortalInicio {
  protected readonly config = inject(ConfiguracionService);
  protected readonly ciudadano = inject(CiudadanoService);
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);

  protected readonly tipos = TIPOS_SOLICITUD;
  protected readonly anio = new Date().getFullYear();
  protected readonly sugerencias = ['Actas', 'Contratos', 'Presupuesto', 'Informes'];
  protected readonly q = signal('');
  protected readonly cifras = signal<Cifras | null>(null);

  protected readonly meses = computed(() => {
    const m = this.cifras()?.porMes ?? [];
    const max = Math.max(1, ...m.map((x) => x.recibidas));
    return m.map((x) => {
      const [a, mm] = x.mes.split('-').map(Number);
      return { ...x, corto: MESES[mm! - 1], largo: `${MESES_LARGO[mm! - 1]} ${a}`, alto: x.recibidas ? Math.max(4, (x.recibidas / max) * 100) : 0 };
    });
  });
  protected readonly totalMeses = computed(() => this.meses().reduce((s, m) => s + m.recibidas, 0));
  protected readonly porTipo = computed(() => {
    const t = this.cifras()?.porTipo ?? [];
    const max = Math.max(1, ...t.map((x) => x.total));
    return t.map((x) => ({ ...x, nombre: this.tipos.find((y) => y.valor === x.tipo)?.nombre ?? x.tipo, ancho: x.total ? Math.max(2, (x.total / max) * 100) : 0 }))
      .sort((a, b) => b.total - a.total);
  });
  protected readonly textoPlazos = computed(() => {
    const t = this.cifras()?.porTipo;
    if (!t?.length) return 'cada tipo tiene su plazo de ley';
    const info = t.find((x) => x.tipo === 'InformacionPublica')?.plazo;
    const datos = t.find((x) => x.tipo === 'AccesoDatos')?.plazo;
    const pet = t.find((x) => x.tipo === 'Peticion')?.plazo;
    return `información pública, ${info} días hábiles; derecho de petición, ${pet}; datos personales, ${datos}`;
  });

  constructor() {
    firstValueFrom(this.http.get<Cifras>('/api/publico/transparencia')).then((c) => this.cifras.set(c)).catch(() => undefined);
  }

  protected plazo(tipo: string): number | null { return this.cifras()?.porTipo.find((t) => t.tipo === tipo)?.plazo ?? null; }
  protected n(v: number): string { return v.toLocaleString('es-CR'); }
  protected hora(iso: string): string {
    return new Date(iso).toLocaleString('es-CR', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });
  }
  protected buscar(): void {
    if (this.q().trim().length < 3) return;
    void this.router.navigate(['/consulta/buscar'], { queryParams: { q: this.q().trim() } });
  }
}
