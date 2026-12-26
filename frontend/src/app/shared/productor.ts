import { ChangeDetectionStrategy, Component, computed, effect, inject, input, model, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { OpcionProductor, ProductorService, exigeArea, exigeProceso } from '@core/estructura';
import { Icono } from './icono';
import { Selector } from './selector';
import { opcionDe } from '@core/fuentes';

/**
 * Área productora y proceso productor de un documento o expediente, según el modelo que eligió la organización.
 * Dentro de un expediente no se elige: el documento hereda el productor del expediente.
 */
@Component({
  selector: 'app-productor',
  imports: [FormsModule, Icono, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (heredado()) {
      <div class="aviso-banda info pequeno"><app-icono nombre="folder-tree" />
        <div>Hereda el productor del expediente{{ heredado() === true ? '' : ': ' + heredado() }}.</div></div>
    } @else if (op(); as o) {
      <div class="rejilla-campos">
        @if (verArea()) {
          <label class="campo"><span>Área productora @if (pideArea() && !o.areaSugerida && !fija()) { <em>*</em> }</span>
            <app-selector name="areaProductora" [opciones]="optAreas()" [placeholder]="pideArea() ? 'Busque el área por nombre o código' : 'Sin área'"
              [ngModel]="area()" (ngModelChange)="area.set($event)" [invalido]="!!errores()['areaProductoraId']" vacio="No hay áreas vigentes." [disabled]="!!fija()" />
            @if (errores()['areaProductoraId']) { <small class="error-campo">{{ errores()['areaProductoraId'] }}</small> }
            @else if (fija()) { <small class="ayuda"><app-icono nombre="lock" /> {{ fija() }}</small> }
            @else if (pideArea() && !area() && o.areaSugerida) { <small class="ayuda">Opcional: si la deja vacía se usa el área de su unidad.</small> }
          </label>
        }
        @if (verProceso()) {
          <label class="campo"><span>Proceso productor @if (pideProceso()) { <em>*</em> }</span>
            <app-selector name="procesoProductor" [opciones]="optProcesos()" [placeholder]="pideProceso() ? 'Busque el proceso por nombre o código' : 'Sin proceso'"
              [ngModel]="proceso()" (ngModelChange)="proceso.set($event)" [invalido]="!!errores()['procesoProductorId']" vacio="No hay procesos vigentes." />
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
  /** Si el área la fija el sistema (p. ej. la unidad del remitente), el motivo: el área no se puede cambiar a mano. */
  readonly fija = input<string | null>(null);

  protected readonly op = this.srv.opciones;
  protected readonly areas = computed(() => this.unir(this.op()?.areas ?? [], this.area()));
  protected readonly procesos = computed(() => this.unir(this.op()?.procesos ?? [], this.proceso()));
  protected readonly optAreas = computed(() => this.areas().map(opcionDe.nodo));
  protected readonly optProcesos = computed(() => this.procesos().map(opcionDe.nodo));
  protected readonly pideArea = computed(() => !!this.op() && exigeArea(this.op()!.modelo));
  protected readonly pideProceso = computed(() => !!this.op() && exigeProceso(this.op()!.modelo));
  protected readonly verArea = computed(() => this.op()?.modelo !== 'Procesos' || this.areas().length > 0);
  protected readonly verProceso = computed(() => this.op()?.modelo !== 'Organico' || this.procesos().length > 0);

  constructor() {
    this.recargar();
    // Si el servidor dice que el área o el proceso elegido ya no existe, la lista quedó vieja: se vuelve a pedir.
    effect(() => {
      const e = this.errores();
      if (/no existe/.test(e['areaProductoraId'] ?? '') || /no existe/.test(e['procesoProductorId'] ?? '')) untracked(() => this.recargar());
    });
  }

  /** Pide las opciones al día y descarta una selección que ya no está en la lista (se propone de nuevo la del área de la persona). */
  private recargar(): void {
    void this.srv.cargar(true).then((o) => {
      const existe = (id: string, lista: OpcionProductor[]) => !id || lista.some((x) => x.id === id) || this.actuales().some((x) => x.id === id);
      if (!existe(this.area(), o.areas)) this.area.set('');
      if (!existe(this.proceso(), o.procesos)) this.proceso.set('');
      if (this.sugerir() && !this.area() && o.areaSugerida && o.modelo !== 'Procesos') this.area.set(o.areaSugerida);
    }).catch(() => null);
  }

  private unir(lista: OpcionProductor[], actual: string): OpcionProductor[] {
    const extra = this.actuales().filter((a) => a.id === actual && !lista.some((l) => l.id === a.id));
    return extra.length ? [...extra.map((e) => ({ ...e, ruta: `${e.ruta} (cerrado)` })), ...lista] : lista;
  }
}
