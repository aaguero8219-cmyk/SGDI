import { ChangeDetectionStrategy, Component, computed, inject, input, model } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { OpcionProductor, ProductorService, exigeArea, exigeProceso } from '@core/estructura';
import { Icono } from './icono';

/**
 * Área productora y proceso productor de un documento o expediente, según el modelo que eligió la organización.
 * Dentro de un expediente no se elige: el documento hereda el productor del expediente.
 */
@Component({
  selector: 'app-productor',
  imports: [FormsModule, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (heredado()) {
      <div class="aviso-banda info pequeno"><app-icono nombre="folder-tree" />
        <div>Hereda el productor del expediente{{ heredado() === true ? '' : ': ' + heredado() }}.</div></div>
    } @else if (op(); as o) {
      <div class="rejilla-campos">
        @if (verArea()) {
          <label class="campo"><span>Área productora @if (pideArea()) { <em>*</em> }</span>
            <select name="areaProductora" [ngModel]="area()" (ngModelChange)="area.set($event)" [attr.aria-invalid]="!!errores()['areaProductoraId']">
              <option value="">{{ pideArea() ? 'Elija…' : 'Sin área' }}</option>
              @for (a of areas(); track a.id) { <option [value]="a.id">{{ a.ruta }}</option> }
            </select>
            @if (errores()['areaProductoraId']) { <small class="error-campo">{{ errores()['areaProductoraId'] }}</small> }
            @else if (pideArea() && !area() && o.areaSugerida) { <small class="ayuda">Si la deja vacía se usa el área de su unidad.</small> }
          </label>
        }
        @if (verProceso()) {
          <label class="campo"><span>Proceso productor @if (pideProceso()) { <em>*</em> }</span>
            <select name="procesoProductor" [ngModel]="proceso()" (ngModelChange)="proceso.set($event)" [attr.aria-invalid]="!!errores()['procesoProductorId']">
              <option value="">{{ pideProceso() ? 'Elija…' : 'Sin proceso' }}</option>
              @for (p of procesos(); track p.id) { <option [value]="p.id">{{ p.ruta }}</option> }
            </select>
            @if (errores()['procesoProductorId']) { <small class="error-campo">{{ errores()['procesoProductorId'] }}</small> }
          </label>
        }
      </div>
      @if (o.modelo === 'Cualquiera') { <small class="ayuda">Indique el área productora, el proceso productor o ambos.</small> }
    }
  `,
})
export class Productor {
  private readonly srv = inject(ProductorService);
  readonly area = model('');
  readonly proceso = model('');
  readonly errores = input<Record<string, string>>({});
  /** true (o el texto del productor) cuando el registro está en un expediente y hereda su productor. */
  readonly heredado = input<boolean | string>(false);
  /** Al crear, propone el área de la unidad de la persona. */
  readonly sugerir = input(true);
  /** Nodos ya asignados que quizá cerraron su vigencia: se siguen mostrando para no perderlos al editar. */
  readonly actuales = input<OpcionProductor[]>([]);

  protected readonly op = this.srv.opciones;
  protected readonly areas = computed(() => this.unir(this.op()?.areas ?? [], this.area()));
  protected readonly procesos = computed(() => this.unir(this.op()?.procesos ?? [], this.proceso()));
  protected readonly pideArea = computed(() => !!this.op() && exigeArea(this.op()!.modelo));
  protected readonly pideProceso = computed(() => !!this.op() && exigeProceso(this.op()!.modelo));
  protected readonly verArea = computed(() => this.op()?.modelo !== 'Procesos' || this.areas().length > 0);
  protected readonly verProceso = computed(() => this.op()?.modelo !== 'Organico' || this.procesos().length > 0);

  constructor() {
    void this.srv.cargar().then((o) => {
      if (this.sugerir() && !this.area() && o.areaSugerida && o.modelo !== 'Procesos') this.area.set(o.areaSugerida);
    }).catch(() => null);
  }

  private unir(lista: OpcionProductor[], actual: string): OpcionProductor[] {
    const extra = this.actuales().filter((a) => a.id === actual && !lista.some((l) => l.id === a.id));
    return extra.length ? [...extra.map((e) => ({ ...e, ruta: `${e.ruta} (cerrado)` })), ...lista] : lista;
  }
}
