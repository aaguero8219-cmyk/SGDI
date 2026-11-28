import { ChangeDetectionStrategy, Component, computed, inject, input, resource } from '@angular/core';
import { CatalogosService } from '@core/documentos';

/** Pastilla del nivel de acceso con el nombre y el color parametrizados en el catálogo. */
@Component({
  selector: 'app-nivel',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<span class="pastilla nivel" [style.--c]="color()">{{ nombre() }}</span>`,
})
export class Nivel {
  readonly codigo = input.required<string>();
  private readonly catalogos = inject(CatalogosService);
  private readonly niveles = resource({ loader: () => this.catalogos.mapa('nivel_acceso') });
  protected readonly nombre = computed(() => this.niveles.value()?.[this.codigo()]?.nombre ?? this.codigo());
  protected readonly color = computed(() => this.niveles.value()?.[this.codigo()]?.color ?? 'var(--icono)');
}
