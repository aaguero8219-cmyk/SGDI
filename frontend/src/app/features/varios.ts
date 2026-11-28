import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { SesionService } from '@core/sesion.service';
import { Icono } from '@shared/icono';

/** Módulos del menú que aún no se construyen: se muestran para que la hoja de ruta sea visible. */
@Component({
  selector: 'app-proximamente',
  imports: [Icono, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab"><div><div class="ceja">{{ opcion()?.grupo }}</div><h1>{{ opcion()?.titulo ?? 'Módulo' }}</h1></div></div>
    <section class="tarjeta vacio grande">
      <span class="ico-c oro"><app-icono [nombre]="opcion()?.icono ?? 'hourglass'" [tam]="26" /></span>
      <h2>Este módulo está en desarrollo</h2>
      <p class="tenue">Ya forma parte del menú y respeta sus permisos. Se habilitará en una próxima entrega, sobre la base de seguridad, bitácora y parametrización que ya está en funcionamiento.</p>
      <a class="btn sec" routerLink="/inicio"><app-icono nombre="house" [tam]="16" />Volver al inicio</a>
    </section>
  `,
})
export class Proximamente {
  private readonly ruta = inject(ActivatedRoute);
  private readonly sesion = inject(SesionService);
  protected readonly opcion = computed(() => this.sesion.menu().find((o) => o.ruta === '/' + (this.ruta.snapshot.url[0]?.path ?? '')));
}

@Component({
  selector: 'app-sin-permiso',
  imports: [Icono, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="tarjeta vacio grande">
      <span class="ico-c error"><app-icono nombre="shield-off" [tam]="26" /></span>
      <h1>No tiene acceso a esta sección</h1>
      <p class="tenue">Sus roles actuales no incluyen el permiso necesario. Si lo requiere para su trabajo, solicítelo a su jefatura o al oficial de seguridad.</p>
      <a class="btn" routerLink="/inicio"><app-icono nombre="house" [tam]="16" />Ir al inicio</a>
    </section>
  `,
})
export class SinPermiso {}

@Component({
  selector: 'app-no-encontrado',
  imports: [Icono, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="tarjeta vacio grande">
      <span class="ico-c"><app-icono nombre="search" [tam]="26" /></span>
      <h1>Página no encontrada</h1>
      <p class="tenue">La dirección no existe o fue movida.</p>
      <a class="btn" routerLink="/inicio"><app-icono nombre="house" [tam]="16" />Ir al inicio</a>
    </section>
  `,
})
export class NoEncontrado {}
