import { Routes } from '@angular/router';
import { autenticado, conPermiso, soloAnonimo } from '@core/guardas';

/** Pantallas con carga diferida: cada módulo se descarga solo cuando se usa. */
export const routes: Routes = [
  { path: 'acceso', canActivate: [soloAnonimo], title: 'Ingresar', loadComponent: () => import('./features/acceso/acceso').then((m) => m.Acceso) },
  {
    path: '',
    canActivate: [autenticado],
    loadComponent: () => import('./layout/shell').then((m) => m.Shell),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'inicio' },
      { path: 'inicio', title: 'Inicio', loadComponent: () => import('./features/inicio/inicio').then((m) => m.Inicio) },
      { path: 'perfil', title: 'Mi perfil', loadComponent: () => import('./features/perfil/perfil').then((m) => m.Perfil) },
      { path: 'usuarios', title: 'Usuarios', canActivate: [conPermiso], data: { permiso: 'usuarios.ver' }, loadComponent: () => import('./features/usuarios/usuarios').then((m) => m.Usuarios) },
      { path: 'roles', title: 'Roles y permisos', canActivate: [conPermiso], data: { permiso: 'roles.ver' }, loadComponent: () => import('./features/roles/roles').then((m) => m.Roles) },
      { path: 'bitacora', title: 'Bitácora', canActivate: [conPermiso], data: { permiso: 'bitacora.ver' }, loadComponent: () => import('./features/bitacora/bitacora').then((m) => m.Bitacora) },
      { path: 'parametros', title: 'Parametrización', canActivate: [conPermiso], data: { permiso: 'parametros.ver' }, loadComponent: () => import('./features/parametros/parametros').then((m) => m.Parametros) },
      { path: 'sin-permiso', title: 'Sin acceso', loadComponent: () => import('./features/varios').then((m) => m.SinPermiso) },
      // Módulos del menú aún en construcción.
      ...['redactar', 'captura', 'recepcion', 'expedientes', 'buscar', 'clasificacion', 'retencion', 'prestamos', 'almacenamiento', 'reportes'].map((path) => ({
        path, loadComponent: () => import('./features/varios').then((m) => m.Proximamente),
      })),
      { path: '**', title: 'No encontrado', loadComponent: () => import('./features/varios').then((m) => m.NoEncontrado) },
    ],
  },
];
