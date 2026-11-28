import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { SesionService } from './sesion.service';

/** Exige sesión. Si hay que cambiar la contraseña o configurar MFA, lleva primero a Mi perfil. */
export const autenticado: CanActivateFn = async (_ruta, estado) => {
  const sesion = inject(SesionService);
  const router = inject(Router);
  if (!sesion.autenticado() && !(await sesion.renovar())) {
    return router.createUrlTree(['/acceso'], { queryParams: { volver: estado.url } });
  }
  const u = sesion.usuario()!;
  if ((u.debeCambiarContrasena || u.debeConfigurarMfa) && !estado.url.startsWith('/perfil')) {
    return router.createUrlTree(['/perfil'], { queryParams: { obligatorio: u.debeCambiarContrasena ? 'contrasena' : 'mfa' } });
  }
  return true;
};

/** Exige el permiso indicado en data.permiso de la ruta. */
export const conPermiso: CanActivateFn = (ruta) => {
  const sesion = inject(SesionService);
  const permiso = ruta.data['permiso'] as string | undefined;
  return sesion.tiene(permiso) ? true : inject(Router).createUrlTree(['/sin-permiso']);
};

export const soloAnonimo: CanActivateFn = async () => {
  const sesion = inject(SesionService);
  if (sesion.autenticado() || (await sesion.renovar())) return inject(Router).createUrlTree(['/inicio']);
  return true;
};
