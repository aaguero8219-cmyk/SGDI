import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { SesionService } from '@core/sesion.service';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { FilaAcuerdo, NOMBRE_ESTADO, SEMAFORO } from './modelo';

/** Sección «Acuerdos asignados» de Mi bandeja: solo aparece si la persona tiene acuerdos en curso. */
@Component({
  selector: 'app-acuerdos-bandeja',
  imports: [RouterLink, Icono, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    ul { list-style: none; margin: 0; padding: 0; }
    li a { display: grid; grid-template-columns: minmax(0, 1fr) auto; gap: .2rem .8rem; padding: .55rem .2rem; border-top: 1px solid var(--borde, #e2e7f0); color: inherit; text-decoration: none; }
    li a:hover, li a:focus-visible { background: var(--sup-2, #f3f6fb); }
    .num { font-family: var(--mono, monospace); font-size: .78rem; color: var(--texto-tenue, #64748b); }
    .sem { display: inline-flex; gap: .25rem; align-items: center; font-size: .74rem; font-weight: 600; padding: .08rem .45rem; border-radius: 99px; white-space: nowrap; align-self: center; }
    .sem.rojo { background: #fee2e2; color: #991b1b; } .sem.ambar { background: #fef3c7; color: #92400e; } .sem.verde { background: #dcfce7; color: #166534; }
    :host-context(.oscuro) .sem.rojo { background: #4c1d1d; color: #fecaca; }
    :host-context(.oscuro) .sem.ambar { background: #44330f; color: #fde68a; }
    :host-context(.oscuro) .sem.verde { background: #123d24; color: #bbf7d0; }
  `,
  template: `
    @if (filas().length) {
      <section class="tarjeta" style="margin-bottom:1.2rem" aria-labelledby="tit-acb">
        <div class="tarjeta-cab"><div><h2 id="tit-acb"><app-icono nombre="landmark" [tam]="17" /> Acuerdos asignados</h2>
          <p>Acuerdos de órganos colegiados que usted debe atender.</p></div>
          <a class="btn sec chico" routerLink="/acuerdos" [queryParams]="{ vista: 'mis' }">Ver todos</a></div>
        <ul>
          @for (a of filas().slice(0, 5); track a.id) {
            <li><a [routerLink]="['/acuerdos', a.id]">
              <span><span class="num">{{ a.numero }}</span> · {{ estado(a) }}<br /><b>{{ a.titulo }}</b>
                @if (a.venceEn) { <br /><small class="tenue">Vence el {{ a.venceEn | fecha: false }} · avance {{ a.avance }} %</small> }</span>
              @if (a.semaforo; as s) { <span [class]="'sem ' + s"><app-icono [nombre]="sem[s].icono" [tam]="12" />{{ a.atrasado ? a.diasAtraso + ' d de atraso' : sem[s].texto }}</span> }
            </a></li>
          }
        </ul>
      </section>
    }
  `,
})
export class AcuerdosBandeja {
  private readonly http = inject(HttpClient);
  protected readonly filas = signal<FilaAcuerdo[]>([]);
  protected readonly sem = SEMAFORO;

  constructor() {
    if (inject(SesionService).tiene('acuerdos.ver'))
      void firstValueFrom(this.http.get<FilaAcuerdo[]>('/api/mis-acuerdos')).then((f) => this.filas.set(f)).catch(() => undefined);
  }

  protected estado = (a: FilaAcuerdo) => NOMBRE_ESTADO[a.estado];
}
