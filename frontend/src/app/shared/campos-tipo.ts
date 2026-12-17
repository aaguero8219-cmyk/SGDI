import { ChangeDetectionStrategy, Component, effect, inject, input, model, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CampoTipoDocumental, MetadatosService } from '@core/metadatos';

/**
 * Campos propios del tipo documental elegido (los define la administración). Se usa al registrar y al editar la ficha.
 * Los errores llegan con la clave «metadatos.<campo>», como los devuelve la API.
 */
@Component({
  selector: 'app-campos-tipo',
  imports: [FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (campos().length) {
      <fieldset class="campos-tipo">
        <legend>Datos del tipo documental</legend>
        <div class="rejilla-campos">
          @for (c of campos(); track c.clave) {
            <label class="campo" [class.campo-ancho]="c.tipo === 'Texto' && !c.opciones.length">
              <span>{{ c.etiqueta }} @if (c.obligatorio) { <em>*</em> }</span>
              @switch (c.tipo) {
                @case ('Numero') {
                  <input type="text" inputmode="decimal" [name]="'meta-' + c.clave" [ngModel]="valores()[c.clave] ?? ''" (ngModelChange)="poner(c.clave, $event)"
                    [attr.aria-invalid]="!!errores()['metadatos.' + c.clave]" />
                }
                @case ('Fecha') {
                  <input type="date" [name]="'meta-' + c.clave" [ngModel]="valores()[c.clave] ?? ''" (ngModelChange)="poner(c.clave, $event)"
                    [attr.aria-invalid]="!!errores()['metadatos.' + c.clave]" />
                }
                @case ('Lista') {
                  <select [name]="'meta-' + c.clave" [ngModel]="valores()[c.clave] ?? ''" (ngModelChange)="poner(c.clave, $event)" [attr.aria-invalid]="!!errores()['metadatos.' + c.clave]">
                    <option value="">Elija…</option>
                    @for (o of c.opciones; track o) { <option [value]="o">{{ o }}</option> }
                  </select>
                }
                @case ('SiNo') {
                  <select [name]="'meta-' + c.clave" [ngModel]="valores()[c.clave] ?? ''" (ngModelChange)="poner(c.clave, $event)" [attr.aria-invalid]="!!errores()['metadatos.' + c.clave]">
                    <option value="">—</option><option value="si">Sí</option><option value="no">No</option>
                  </select>
                }
                @default {
                  <input type="text" maxlength="500" [name]="'meta-' + c.clave" [ngModel]="valores()[c.clave] ?? ''" (ngModelChange)="poner(c.clave, $event)"
                    [attr.aria-invalid]="!!errores()['metadatos.' + c.clave]" />
                }
              }
              @if (errores()['metadatos.' + c.clave]; as e) { <small class="error-campo">{{ e }}</small> }
              @else if (c.ayuda) { <small class="ayuda">{{ c.ayuda }}</small> }
            </label>
          }
        </div>
      </fieldset>
    }
  `,
})
export class CamposTipo {
  private readonly servicio = inject(MetadatosService);
  readonly tipo = input<string>('');
  readonly valores = model<Record<string, string>>({});
  readonly errores = input<Record<string, string>>({});
  protected readonly campos = signal<CampoTipoDocumental[]>([]);

  constructor() {
    effect(() => {
      const t = this.tipo();
      void this.servicio.campos(t).then((c) => { if (this.tipo() === t) this.campos.set(c); });
    });
  }

  /** Campos obligatorios sin valor (para avisar antes de enviar). */
  faltantes(): CampoTipoDocumental[] { return this.campos().filter((c) => c.obligatorio && !(this.valores()[c.clave] ?? '').trim()); }

  protected poner(clave: string, v: string): void { this.valores.update((x) => ({ ...x, [clave]: v })); }
}
