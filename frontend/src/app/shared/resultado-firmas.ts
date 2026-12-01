import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { CLASE_RESULTADO, ICONO_RESULTADO, VerificacionPdf } from '@core/firma-digital';
import { FechaPipe } from './comunes';
import { Icono } from './icono';

/** Resultado de validar las firmas PAdES de un PDF: válida, no válida o indeterminada, con explicación en palabras simples. */
@Component({
  selector: 'app-resultado-firmas',
  imports: [Icono, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (r(); as v) {
      <div class="aviso-banda" [class]="'aviso-banda ' + clase(v.resultadoGeneral)">
        <app-icono [nombre]="icono(v.resultadoGeneral)" />
        <div><b>{{ v.firmas === 0 ? 'El PDF no tiene firmas digitales.' : v.resultadoGeneral + ' · ' + v.firmas + (v.firmas === 1 ? ' firma' : ' firmas') }}</b>
          @if (v.resultadoGeneral === 'Indeterminada') { <br /><span class="pequeno">No se pudo comprobar todo lo necesario: no la tenga por válida hasta resolverlo.</span> }</div>
      </div>
      @for (f of v.detalle; track $index) {
        <article class="firma-verificada" [class]="'firma-verificada ' + clase(f.resultado)">
          <header><app-icono [nombre]="icono(f.resultado)" [tam]="16" /><b>{{ f.firmante ?? 'Firmante desconocido' }}</b>
            <span [class]="'pastilla ' + clase(f.resultado)">{{ f.resultado }}</span></header>
          <p class="pequeno">{{ f.explicacion }}</p>
          <dl class="dl pequeno">
            @if (f.identificacion) { <dt>Identificación</dt><dd class="mono">{{ f.identificacion }}</dd> }
            @if (f.fechaFirma) { <dt>Firmado</dt><dd>{{ f.fechaFirma | fecha }} <span class="tenue">(hora del sello de tiempo)</span></dd> }
            @if (f.nivelExplicado) { <dt>Nivel</dt><dd>{{ f.nivelExplicado }}</dd> }
            @if (f.certificadoVence) { <dt>Certificado vence</dt><dd>{{ f.certificadoVence | fecha: false }}</dd> }
            @if (f.sellos.length) { <dt>Sellos de tiempo</dt><dd>@for (s of f.sellos; track $index) { <span class="pastilla">{{ s.tsa }} · {{ s.fecha | fecha }}</span> }</dd> }
          </dl>
          @if (f.detalles.length) {
            <details class="pequeno"><summary>Detalle técnico</summary><ul>@for (d of f.detalles; track $index) { <li>{{ d }}</li> }</ul></details>
          }
        </article>
      }
      <p class="pequeno tenue" style="margin-top:.6rem">{{ v.aviso }}</p>
    }
  `,
})
export class ResultadoFirmas {
  readonly r = input.required<VerificacionPdf | null>();
  protected readonly clase = (x: string) => CLASE_RESULTADO[x] ?? '';
  protected readonly icono = (x: string) => ICONO_RESULTADO[x] ?? 'file-text';
}
