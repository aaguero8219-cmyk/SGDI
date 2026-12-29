import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ConfiguracionService } from '@core/configuracion.service';
import { mensajeError } from '@core/interceptor';
import { VerificacionPades, VerificacionPublica } from '@core/produccion';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { PortalMarco } from '@features/portal/marco';
import { ResultadoFirmas } from '@shared/resultado-firmas';
import { VerificacionPdf } from '@core/firma-digital';

/** Página pública (sin sesión) para verificar la firma de un documento con su código y, opcionalmente, el archivo. */
@Component({
  selector: 'app-verificar',
  imports: [FormsModule, Icono, FechaPipe, ResultadoFirmas, PortalMarco],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-portal-marco>
    <div class="verificar">
      <header class="pt-cab">
        <div>
          <h1>Verificar un documento firmado</h1>
          <p>Compruebe que un documento emitido por {{ config.empresa() }} es auténtico y no fue modificado.</p>
        </div>
      </header>
      <section class="tarjeta pila">
        <h2 style="font-size:1.2rem">Con el código de verificación</h2>
        <p class="tenue">Escriba el código impreso en el bloque de firma (formato XXXX-XXXX-XXXX).</p>
        <form class="fila-form" (ngSubmit)="buscar()" novalidate>
          <label class="campo" style="flex:1"><span class="sr">Código</span>
            <input name="codigo" class="mono" autocomplete="off" placeholder="ABCD-EFGH-JKLM" maxlength="14" [ngModel]="texto()" (ngModelChange)="texto.set($event.toUpperCase())" /></label>
          <button class="btn" type="submit" [disabled]="buscando() || texto().trim().length < 14"><app-icono nombre="search" [tam]="16" />Verificar</button>
        </form>
        @if (error()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
        @if (r(); as r) {
          <div class="aviso-banda" [class.ok]="r.valida && r.integra && r.estadoDocumento === 'Registrado'" [class.aviso]="r.valida && (!r.integra || r.estadoDocumento !== 'Registrado')" [class.error]="!r.valida" role="status">
            <app-icono [nombre]="r.valida ? 'shield-check' : 'shield-alert'" /><div><b>{{ r.mensaje }}</b></div></div>
          <dl class="dl">
            <dt>Documento</dt><dd><span class="mono">{{ r.documento }}</span> · versión {{ r.version }}@if (r.titulo) { · {{ r.titulo }} }</dd>
            <dt>{{ r.calidad }}</dt><dd>{{ r.firmante }}@if (r.cargo) { — {{ r.cargo }} }</dd>
            <dt>Fecha</dt><dd>{{ r.firmadoEn | fecha }}</dd>
            <dt>Autenticación</dt><dd>{{ r.metodoAutenticacion === 'TOTP' ? 'Verificación en dos pasos' : 'Contraseña' }}</dd>
            <dt>Sello</dt><dd>{{ r.algoritmo }} · clave {{ r.claveId }}</dd>
            @if (r.certificadoPades) { <dt>Firma en el PDF</dt><dd>PAdES con el certificado {{ r.certificadoPades }}</dd> }
            <dt>Huella SHA-256</dt><dd class="mono hash">{{ r.huellaSha256 }}</dd>
          </dl>
          <div class="tarjeta plana pila" style="background:var(--sup-2)">
            <b>¿Tiene el archivo? Compruebe que es idéntico al firmado</b>
            <small class="tenue">El archivo no se envía a ninguna parte para guardarse: solo se calcula su huella.</small>
            <label class="btn sec" style="justify-self:start">
              <input type="file" class="sr" (change)="comparar($any($event.target).files?.[0]); $any($event.target).value = ''" />
              <app-icono nombre="file-plus-2" [tam]="16" />Elegir archivo</label>
            @if (comparacion(); as c) {
              <div class="aviso-banda pequeno" [class.ok]="c.coincide" [class.error]="!c.coincide">
                <app-icono [nombre]="c.coincide ? 'circle-check' : 'circle-x'" />
                <div>{{ c.coincide ? 'El archivo es idéntico al firmado.' : 'El archivo NO coincide con el firmado: fue modificado o es otro documento.' }}</div></div>
              @if (c.pades?.presente) {
                <div class="aviso-banda pequeno" [class.ok]="c.pades!.valida && c.pades!.cubreTodo" [class.error]="!c.pades!.valida" [class.aviso]="c.pades!.valida && !c.pades!.cubreTodo">
                  <app-icono [nombre]="c.pades!.valida ? 'fingerprint' : 'shield-alert'" /><div><b>Firma digital incrustada (PAdES):</b> {{ c.pades!.detalle }}</div></div>
              }
            }
          </div>
        }
      </section>
      <section class="tarjeta pila">
        <h2 style="font-size:1.15rem">Verificar un PDF con firma digital certificada</h2>
        <p class="tenue pequeno">Comprueba cada firma PAdES del archivo: integridad, cadena hasta la raíz de confianza, vigencia y revocación a la fecha del sello de tiempo.
          El resultado es <b>válida</b>, <b>no válida</b> o <b>indeterminada</b> (no se pudo comprobar todo). El archivo no se guarda.</p>
        <label class="btn sec" style="justify-self:start" [class.deshabilitado]="validandoPdf()">
          <input type="file" accept="application/pdf,.pdf" class="sr" [disabled]="validandoPdf()" (change)="validarPdf($any($event.target).files?.[0]); $any($event.target).value = ''" />
          <app-icono [nombre]="validandoPdf() ? 'refresh-cw' : 'file-plus-2'" [tam]="16" [class.giro]="validandoPdf()" />{{ validandoPdf() ? 'Validando…' : 'Elegir PDF firmado' }}</label>
        @if (errorPdf()) { <div class="aviso-banda error" role="alert"><app-icono nombre="circle-alert" /><div>{{ errorPdf() }}</div></div> }
        <app-resultado-firmas [r]="resultadoPdf()" />
      </section>
    </div>
    </app-portal-marco>
  `,
})
export class Verificar {
  readonly codigo = input<string>();
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  protected readonly config = inject(ConfiguracionService);
  protected readonly texto = signal('');
  protected readonly r = signal<VerificacionPublica | null>(null);
  protected readonly error = signal('');
  protected readonly buscando = signal(false);
  protected readonly comparacion = signal<{ coincide: boolean; pades: VerificacionPades | null } | null>(null);

  ngOnInit(): void {
    const c = this.codigo();
    if (c) { this.texto.set(c.toUpperCase()); void this.buscar(false); }
  }

  protected async buscar(navegar = true): Promise<void> {
    const c = this.texto().trim();
    this.buscando.set(true);
    this.error.set('');
    this.r.set(null);
    this.comparacion.set(null);
    try {
      this.r.set(await firstValueFrom(this.http.get<VerificacionPublica>(`/api/publico/verificar/${encodeURIComponent(c)}`)));
      if (navegar) void this.router.navigate(['/verificar', c], { replaceUrl: true });
    } catch (e) {
      this.error.set(mensajeError(e, 'No se encontró ese código.'));
    } finally {
      this.buscando.set(false);
    }
  }

  protected readonly resultadoPdf = signal<VerificacionPdf | null>(null);
  protected readonly validandoPdf = signal(false);
  protected readonly errorPdf = signal('');

  protected async validarPdf(f: File | undefined): Promise<void> {
    if (!f) return;
    const form = new FormData();
    form.append('archivo', f, f.name);
    this.validandoPdf.set(true);
    this.errorPdf.set('');
    this.resultadoPdf.set(null);
    try {
      this.resultadoPdf.set(await firstValueFrom(this.http.post<VerificacionPdf>('/api/publico/firma-digital/verificar', form)));
    } catch (e) {
      this.errorPdf.set(mensajeError(e, 'No se pudo validar el PDF.'));
    } finally {
      this.validandoPdf.set(false);
    }
  }

  protected async comparar(f: File | undefined): Promise<void> {
    if (!f) return;
    const form = new FormData();
    form.append('archivo', f, f.name);
    try {
      this.comparacion.set(await firstValueFrom(this.http.post<{ coincide: boolean; pades: VerificacionPades | null }>(`/api/publico/verificar/${encodeURIComponent(this.texto().trim())}/archivo`, form)));
    } catch (e) {
      this.error.set(mensajeError(e));
    }
  }
}
