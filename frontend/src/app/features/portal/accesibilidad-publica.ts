import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ConfiguracionService } from '@core/configuracion.service';
import { PortalMarco } from './marco';

/**
 * Declaración de accesibilidad (Ley 7600 de Igualdad de Oportunidades para las Personas con Discapacidad, Ley 8661 que aprueba
 * la Convención sobre los derechos de las personas con discapacidad, y la directriz de accesibilidad web del Poder Ejecutivo):
 * nivel de conformidad, ayudas disponibles, limitaciones conocidas y cómo reportar una barrera.
 */
@Component({
  selector: 'app-accesibilidad-publica',
  imports: [RouterLink, PortalMarco],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-portal-marco>
      <nav class="pt-migas" aria-label="Ruta"><a routerLink="/portal">Portal</a> › Declaración de accesibilidad</nav>
      <div class="pt-cab"><div><h1>Declaración de accesibilidad</h1>
        <p class="pequeno tenue">{{ config.empresa() }} se compromete a que este portal y el sistema {{ config.nombreSistema() }} puedan usarse por todas las personas.</p></div></div>
      <section class="pt-tarjeta pt-texto">
        <h2>Nivel de conformidad</h2>
        <p>El sistema se diseña para cumplir las Pautas de Accesibilidad para el Contenido Web (WCAG) 2.2, nivel AA, como piden la Ley 7600, la Ley 8661 y la
          directriz de accesibilidad web del Poder Ejecutivo. Cada versión pasa una revisión automática de accesibilidad antes de publicarse.</p>
        <h2>Qué puede hacer</h2>
        <ul>
          <li>Usar todo el sistema solo con el teclado; el enlace «Saltar al contenido» aparece al pulsar Tab.</li>
          <li>Usar lectores de pantalla (NVDA, JAWS, VoiceOver, TalkBack): los formularios anuncian los campos obligatorios y los errores.</li>
          <li>Ampliar el texto hasta el 200 % sin perder contenido, y usar el modo oscuro o el de alto contraste de su equipo.</li>
          <li>Descargar los documentos públicos en PDF con texto seleccionable y los datos abiertos en CSV o JSON.</li>
        </ul>
        <h2>Limitaciones conocidas</h2>
        <ul>
          <li>Los documentos digitalizados antiguos pueden no tener texto reconocible; solicite una versión accesible y se la entregaremos.</li>
          <li>Las grabaciones de sesiones anteriores a la transcripción automática pueden no tener subtítulos.</li>
          <li>Los documentos que aportan terceras personas se publican tal como se recibieron.</li>
        </ul>
        <h2>Reportar una barrera</h2>
        <p>Si encuentra contenido que no puede usar, preséntelo como <a routerLink="/portal/solicitudes/nueva">solicitud</a> indicando la página o el documento;
          se atiende dentro de los plazos de ley y, si corresponde, se le entrega el contenido en un formato accesible.</p>
      </section>
    </app-portal-marco>
  `,
  styles: [`.pt-texto h2 { font-size: 1.05rem; margin: 1.4rem 0 .4rem; } .pt-texto h2:first-child { margin-top: 0; } .pt-texto ul { margin: .3rem 0; }`],
})
export class AccesibilidadPublica {
  protected readonly config = inject(ConfiguracionService);
}
