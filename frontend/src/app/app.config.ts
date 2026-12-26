import { provideHttpClient, withFetch, withInterceptors } from '@angular/common/http';
import { ApplicationConfig, inject, provideAppInitializer, provideBrowserGlobalErrorListeners } from '@angular/core';
import { TitleStrategy, provideRouter, withComponentInputBinding, withInMemoryScrolling, withPreloading } from '@angular/router';
import { PrecargaSegunPermisos } from '@core/precarga';
import { AccesibilidadFormularios } from '@core/accesibilidad';
import { TablasResponsivas } from '@core/tablas';
import { ConfiguracionService } from '@core/configuracion.service';
import { interceptorApi } from '@core/interceptor';
import { TituloSgdi } from '@core/titulo';
import { routes } from './app.routes';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding(), withInMemoryScrolling({ scrollPositionRestoration: 'top' }), withPreloading(PrecargaSegunPermisos)),
    provideHttpClient(withFetch(), withInterceptors([interceptorApi])),
    { provide: TitleStrategy, useClass: TituloSgdi },
    // Marca, colores y formatos parametrizados antes de mostrar la primera pantalla.
    provideAppInitializer(() => inject(ConfiguracionService).cargar()),
    // Errores enlazados a sus campos, foco al primer campo inválido y campos obligatorios anunciados.
    provideAppInitializer(() => inject(AccesibilidadFormularios).iniciar()),
    // Tablas que en pantallas angostas se muestran como tarjetas, con el nombre de cada columna.
    provideAppInitializer(() => inject(TablasResponsivas).iniciar()),
  ],
};
