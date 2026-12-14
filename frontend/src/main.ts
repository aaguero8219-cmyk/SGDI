import { isDevMode } from '@angular/core';
import { bootstrapApplication } from '@angular/platform-browser';
import { appConfig } from './app/app.config';
import { App } from './app/app';

bootstrapApplication(App, appConfig)
  .catch((err) => console.error(err));

// Aplicación instalable: el service worker solo guarda los archivos de la aplicación, nunca datos ni documentos.
// No se registra dentro de los complementos de Office (corren en un marco del cliente de correo o de Word).
if (!isDevMode() && 'serviceWorker' in navigator && !location.pathname.startsWith('/office/')) {
  addEventListener('load', () => navigator.serviceWorker.register('/sw.js').catch(() => undefined));
}
