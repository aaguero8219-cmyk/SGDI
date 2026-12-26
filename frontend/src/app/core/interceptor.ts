import { HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, from, switchMap, throwError } from 'rxjs';
import { Problema } from './modelos';
import { NotificacionesService } from './notificaciones.service';
import { SesionService } from './sesion.service';
import { ConfirmacionService, PedidoConfirmacion } from './confirmacion.service';
import { cerrarSesionCiudadana, tokenCiudadano } from './ciudadano';

const SIN_TOKEN = ['/api/auth/ingresar', '/api/auth/mfa', '/api/auth/renovar', '/api/auth/salir', '/api/publico/', '/api/firma-externa/', '/api/sala/'];

function conToken(req: HttpRequest<unknown>, token: string | null): HttpRequest<unknown> {
  return token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req;
}

/**
 * Agrega el token, renueva una vez ante un 401 y reintenta; muestra los errores de servidor y de permisos.
 * Los errores de validación (400) los maneja cada formulario.
 */
export const interceptorApi: HttpInterceptorFn = (req, next) => {
  const sesion = inject(SesionService);
  const avisos = inject(NotificacionesService);
  const confirmaciones = inject(ConfirmacionService);
  if (!req.url.startsWith('/api/')) return next(req);

  // Portal ciudadano: su propio token y sin la renovación de la sesión interna.
  if (req.url.startsWith('/api/ciudadano/')) {
    return next(conToken(req, tokenCiudadano())).pipe(
      catchError((err: unknown) => {
        if (!(err instanceof HttpErrorResponse)) return throwError(() => err);
        const p = (err.error ?? {}) as Problema;
        if (err.status === 401 && tokenCiudadano() && !/\/api\/ciudadano\/(ingresar|registro|verificar|restablecer|llave)/.test(req.url)) cerrarSesionCiudadana();
        if (err.status === 429) avisos.aviso(p.detail ?? 'Demasiados intentos seguidos. Espere un minuto e intente de nuevo.');
        else if (err.status === 0) avisos.error('No hay conexión con el servidor. Revise su red e intente de nuevo.');
        else if (err.status >= 500) avisos.error(p.detail ?? 'Error del servidor. Intente de nuevo en unos minutos.');
        return throwError(() => err);
      }),
    );
  }
  const publica = SIN_TOKEN.some((r) => req.url.startsWith(r));

  return next(publica ? req : conToken(req, sesion.token())).pipe(
    catchError((err: unknown) => {
      if (!(err instanceof HttpErrorResponse)) return throwError(() => err);
      const p = (err.error ?? {}) as Problema;

      // Cambio sensible: confirmar con la tarjeta y repetir la MISMA solicitud con la confirmación.
      if (err.status === 428 && (err.error as { confirmacion?: PedidoConfirmacion })?.confirmacion) {
        const pedido = (err.error as { confirmacion: PedidoConfirmacion }).confirmacion;
        return from(confirmaciones.confirmar(pedido)).pipe(
          switchMap((ok) => (ok ? next(conToken(req.clone({ setHeaders: { 'X-Confirmacion': pedido.id } }), sesion.token())) : throwError(() => err))),
        );
      }
      if (err.status === 401 && !publica) {
        return from(sesion.renovar()).pipe(
          switchMap((ok) => {
            if (ok) return next(conToken(req, sesion.token()));
            void sesion.salir('expirada');
            return throwError(() => err);
          }),
        );
      }
      if (err.status === 403) avisos.error(p.detail ?? 'No tiene permiso para esta acción.');
      else if (err.status === 429) avisos.aviso('Demasiados intentos seguidos. Espere un minuto e intente de nuevo.');
      else if (err.status === 0) avisos.error('No hay conexión con el servidor. Revise su red e intente de nuevo.');
      else if (err.status >= 500) avisos.error(`${p.detail ?? 'Error del servidor.'}${p.correlacion ? ` (ref. ${p.correlacion.slice(0, 8)})` : ''}`);
      return throwError(() => err);
    }),
  );
};

/** Extrae un mensaje legible de un error HTTP (validaciones incluidas). */
export function mensajeError(err: unknown, porDefecto = 'No se pudo completar la acción.'): string {
  if (err instanceof HttpErrorResponse) {
    const p = (err.error ?? {}) as Problema;
    const campos = p.errors ? Object.values(p.errors).flat() : [];
    if (campos.length) return campos.join(' ');
    return p.detail ?? p.title ?? porDefecto;
  }
  return porDefecto;
}

/** Errores de validación por campo (claves en minúscula inicial, como las envía la API). */
export function erroresCampo(err: unknown): Record<string, string> {
  if (!(err instanceof HttpErrorResponse)) return {};
  const p = (err.error ?? {}) as Problema;
  const r: Record<string, string> = {};
  for (const [k, v] of Object.entries(p.errors ?? {})) r[k.charAt(0).toLowerCase() + k.slice(1)] = v.join(' ');
  return r;
}
