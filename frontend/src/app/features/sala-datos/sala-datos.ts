import { HttpClient, HttpHeaders } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { ConfiguracionService } from '@core/configuracion.service';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { tamanoLegible } from '@core/documentos';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';

interface Sala { empresa: string; titulo: string; codigo: string; tipo: string; nombre: string; correo: string; venceEn: string; compartio: string | null; codigoEnviado: boolean }
interface DocumentoSala { id: string; codigo: string; titulo: string; tipoDocumental: string | null; fecha: string | null; archivo: string; tamano: number; disponible: boolean }

/**
 * Página pública (sin cuenta) de una sala de datos: la persona invitada entra con un código que llega a su correo y consulta,
 * solo para lectura, los documentos que le compartieron. Cada PDF lleva una marca de agua con su nombre.
 */
@Component({
  selector: 'app-sala-datos-publica',
  imports: [FormsModule, Icono, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .codigo { letter-spacing: .4em; font-size: 1.3rem; text-align: center; max-width: 12rem; }
    .docs { list-style: none; margin: 0; padding: 0; }
    .docs li { display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: .3rem .8rem; align-items: center; padding: .6rem 0; border-bottom: 1px solid var(--borde, #e2e7f0); }
    .docs li:last-child { border-bottom: 0; }
  `,
  template: `
    <main class="verificar">
      <header class="verificar-cab">
        <span class="ico-c"><app-icono nombre="door-open" [tam]="22" /></span>
        <div><b>{{ sala()?.empresa || config.empresa() }}</b><small>Sala de datos · solo consulta</small></div>
      </header>
      @if (cargando()) { <section class="tarjeta"><p class="tenue">Cargando…</p></section> }
      @else if (error()) { <section class="tarjeta"><div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div></section> }
      @else if (sala(); as s) {
        <section class="tarjeta pila">
          <h1 style="font-size:1.35rem">{{ s.titulo }}</h1>
          <p class="tenue">{{ s.compartio ?? 'La institución' }} le dio acceso de consulta a <b>{{ s.nombre }}</b> hasta el {{ s.venceEn | fecha: false }}.</p>
          <dl class="dl"><dt>{{ s.tipo === 'Expediente' ? 'Expediente' : 'Documento' }}</dt><dd class="mono">{{ s.codigo }}</dd></dl>
        </section>
        @if (!sesion()) {
          <section class="tarjeta pila">
            <h2 style="font-size:1.1rem">Entrar</h2>
            <p class="tenue pequeno">Le enviaremos un código de un solo uso a {{ s.correo }} para confirmar que es usted.</p>
            @if (!codigoEnviado()) {
              <div class="fila-btn"><button class="btn" type="button" (click)="pedirCodigo()" [disabled]="enviando()"><app-icono nombre="mail" [tam]="16" />Enviarme el código</button></div>
            } @else {
              <form class="pila" (ngSubmit)="ingresar()" novalidate>
                <label class="campo"><span>Código que llegó a su correo <em>*</em></span>
                  <input class="mono codigo" name="codigo" inputmode="numeric" autocomplete="one-time-code" maxlength="6" [ngModel]="codigo()" (ngModelChange)="codigo.set($event)" [attr.aria-invalid]="!!errores()['codigo']" />
                  @if (errores()['codigo']) { <small class="error-campo">{{ errores()['codigo'] }}</small> } @else { <small class="ayuda">Vence en 15 minutos. <a href="" (click)="$event.preventDefault(); pedirCodigo()">Enviar otro</a></small> }</label>
                <div class="fila-btn"><button class="btn" type="submit" [disabled]="enviando() || codigo().trim().length < 6"><app-icono nombre="log-in" [tam]="16" />Entrar</button></div>
              </form>
            }
            @if (errores()['general']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] }}</div></div> }
          </section>
        } @else {
          <section class="tarjeta pila">
            <div class="fila-entre"><h2 style="font-size:1.1rem">Documentos ({{ docs().length }})</h2>
              <button class="btn fantasma chico" type="button" (click)="salir()"><app-icono nombre="log-out" [tam]="14" />Salir</button></div>
            @if (errores()['general']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] }}</div></div> }
            <ul class="docs">
              @for (d of docs(); track d.id) {
                <li>
                  <div><span class="mono">{{ d.codigo }}</span> · <b>{{ d.titulo }}</b><br />
                    <small class="tenue">{{ d.tipoDocumental ?? '' }}{{ d.fecha ? ' · ' + d.fecha : '' }} · {{ d.archivo }} · {{ tamano(d.tamano) }}</small></div>
                  @if (d.disponible) {
                    <button class="btn sec chico" type="button" (click)="abrir(d)" [disabled]="abriendo() === d.id"><app-icono nombre="eye" [tam]="14" />Consultar</button>
                  } @else { <small class="tenue">No disponible en la sala</small> }
                </li>
              } @empty { <li><span class="tenue">No hay documentos para consultar.</span></li> }
            </ul>
            <small class="tenue">Cada consulta queda registrada y cada copia lleva una marca de agua con su nombre. No la difunda.</small>
          </section>
        }
      }
    </main>
  `,
})
export class SalaDatosPublica {
  readonly token = input.required<string>();
  private readonly http = inject(HttpClient);
  protected readonly config = inject(ConfiguracionService);
  protected readonly sala = signal<Sala | null>(null);
  protected readonly docs = signal<DocumentoSala[]>([]);
  protected readonly cargando = signal(true);
  protected readonly error = signal('');
  protected readonly enviando = signal(false);
  protected readonly abriendo = signal<string | null>(null);
  protected readonly codigoEnviado = signal(false);
  protected readonly codigo = signal('');
  protected readonly sesion = signal<string | null>(null);
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly tamano = tamanoLegible;

  private get base(): string { return `/api/sala/${encodeURIComponent(this.token())}`; }
  private get clave(): string { return `sgdi-sala-${this.token().slice(0, 12)}`; }
  private cabeceras(): HttpHeaders { return new HttpHeaders({ 'X-Sesion-Sala': this.sesion() ?? '' }); }

  ngOnInit(): void {
    this.sesion.set(sessionStorage.getItem(this.clave));
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      const s = await firstValueFrom(this.http.get<Sala>(this.base));
      this.sala.set(s);
      if (s.codigoEnviado) this.codigoEnviado.set(true);
      if (this.sesion()) await this.listar();
    } catch (e) { this.error.set(mensajeError(e)); }
    finally { this.cargando.set(false); }
  }

  private async listar(): Promise<void> {
    try { this.docs.set(await firstValueFrom(this.http.get<DocumentoSala[]>(`${this.base}/documentos`, { headers: this.cabeceras() }))); }
    catch (e) { this.olvidar(); this.errores.set({ general: mensajeError(e) }); }
  }

  private olvidar(): void { sessionStorage.removeItem(this.clave); this.sesion.set(null); this.codigoEnviado.set(false); this.codigo.set(''); }

  protected async pedirCodigo(): Promise<void> {
    this.enviando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ correo: string }>(`${this.base}/codigo`, {}));
      this.codigoEnviado.set(true);
      this.errores.set({});
      this.sala.update((s) => (s ? { ...s, correo: r.correo } : s));
    } catch (e) { this.errores.set({ general: mensajeError(e) }); }
    finally { this.enviando.set(false); }
  }

  protected async ingresar(): Promise<void> {
    this.enviando.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ sesion: string }>(`${this.base}/ingresar`, { codigo: this.codigo().trim() }));
      sessionStorage.setItem(this.clave, r.sesion);
      this.sesion.set(r.sesion);
      this.errores.set({});
      await this.listar();
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
    } finally { this.enviando.set(false); }
  }

  protected async abrir(d: DocumentoSala): Promise<void> {
    const ventana = window.open('', '_blank');
    this.abriendo.set(d.id);
    try {
      const b = await firstValueFrom(this.http.get(`${this.base}/documentos/${d.id}`, { headers: this.cabeceras(), responseType: 'blob' }));
      const url = URL.createObjectURL(b);
      if (ventana) { ventana.opener = null; ventana.location.href = url; } else window.open(url, '_blank', 'noopener');
      setTimeout(() => URL.revokeObjectURL(url), 120_000);
    } catch (e) {
      ventana?.close();
      const m = mensajeError(e);
      if (/sesi[oó]n/i.test(m)) this.olvidar();
      this.errores.set({ general: m });
    } finally { this.abriendo.set(null); }
  }

  protected salir(): void { this.olvidar(); this.docs.set([]); }
}
