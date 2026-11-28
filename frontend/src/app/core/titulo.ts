import { Injectable, inject } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { RouterStateSnapshot, TitleStrategy } from '@angular/router';
import { ConfiguracionService } from './configuracion.service';

/** Título de la pestaña: «Pantalla · SGDI» con el nombre parametrizado. */
@Injectable()
export class TituloSgdi extends TitleStrategy {
  private readonly titulo = inject(Title);
  private readonly config = inject(ConfiguracionService);

  override updateTitle(estado: RouterStateSnapshot): void {
    const t = this.buildTitle(estado);
    this.titulo.setTitle(t ? `${t} · ${this.config.nombreSistema()}` : `${this.config.nombreSistema()} · ${this.config.empresa()}`);
  }
}
