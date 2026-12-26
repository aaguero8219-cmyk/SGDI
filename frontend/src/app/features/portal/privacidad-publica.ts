import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { PortalMarco } from './marco';

interface Aviso { version: number; texto: string; publicado: string | null }

/** Aviso de privacidad vigente (Ley 8968, art. 5): lo que se informa a la persona antes de que aporte sus datos. */
@Component({
  selector: 'app-privacidad-publica',
  imports: [RouterLink, PortalMarco, DatePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <app-portal-marco>
      <nav class="pt-migas" aria-label="Ruta"><a routerLink="/portal">Portal</a> › Aviso de privacidad</nav>
      <div class="pt-cab"><div><h1>Aviso de privacidad</h1>
        @if (aviso(); as a) { <p class="pequeno tenue">@if (a.version) { Versión {{ a.version }}, publicada el {{ a.publicado | date: 'dd/MM/yyyy' }}. } Ley 8968 de Protección de la Persona frente al Tratamiento de sus Datos Personales.</p> }
      </div></div>
      <section class="pt-tarjeta"><p class="pt-texto" style="white-space:pre-line">{{ aviso()?.texto ?? 'Cargando…' }}</p></section>
    </app-portal-marco>
  `,
})
export class PrivacidadPublica {
  protected readonly aviso = signal<Aviso | null>(null);

  constructor() {
    firstValueFrom(inject(HttpClient).get<Aviso>('/api/publico/privacidad')).then((a) => this.aviso.set(a)).catch(() => undefined);
  }
}
