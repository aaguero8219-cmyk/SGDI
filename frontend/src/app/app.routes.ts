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
      { path: 'captura', title: 'Registrar documento', canActivate: [conPermiso], data: { permiso: 'documentos.crear' }, loadComponent: () => import('./features/documentos/captura').then((m) => m.Captura) },
      { path: 'buscar', title: 'Documentos', canActivate: [conPermiso], data: { permiso: 'documentos.ver' }, loadComponent: () => import('./features/documentos/documentos').then((m) => m.Documentos) },
      { path: 'documentos/:id', title: 'Documento', canActivate: [conPermiso], data: { permiso: 'documentos.ver' }, loadComponent: () => import('./features/documentos/documento').then((m) => m.Documento) },
      { path: 'expedientes', title: 'Expedientes', canActivate: [conPermiso], data: { permiso: 'expedientes.ver' }, loadComponent: () => import('./features/expedientes/expedientes').then((m) => m.Expedientes) },
      { path: 'expedientes/:id', title: 'Expediente', canActivate: [conPermiso], data: { permiso: 'expedientes.ver' }, loadComponent: () => import('./features/expedientes/expedientes').then((m) => m.Expediente) },
      { path: 'almacenamiento', title: 'Almacenamiento', canActivate: [conPermiso], data: { permiso: 'almacenamiento.ver' }, loadComponent: () => import('./features/almacenamiento/almacenamiento').then((m) => m.Almacenamiento) },
      { path: 'clasificacion', title: 'Cuadro de clasificación', canActivate: [conPermiso], data: { permiso: 'expedientes.ver' }, loadComponent: () => import('./features/clasificacion/clasificacion').then((m) => m.Clasificacion) },
      { path: 'retencion', title: 'Retención y disposición', canActivate: [conPermiso], data: { permiso: 'disposicion.gestionar|disposicion.aprobar' }, loadComponent: () => import('./features/retencion/retencion').then((m) => m.Retencion) },
      { path: 'prestamos', title: 'Préstamos', canActivate: [conPermiso], data: { permiso: 'prestamos.solicitar|prestamos.gestionar' }, loadComponent: () => import('./features/prestamos/prestamos').then((m) => m.Prestamos) },
      { path: 'recepcion', title: 'Recepción y distribución', canActivate: [conPermiso], data: { permiso: 'recepcion.gestionar' }, loadComponent: () => import('./features/recepcion/recepcion').then((m) => m.Recepcion) },
      { path: 'bandeja', title: 'Mi bandeja', canActivate: [conPermiso], data: { permiso: 'documentos.ver' }, loadComponent: () => import('./features/recepcion/bandeja').then((m) => m.Bandeja) },
      { path: 'sin-permiso', title: 'Sin acceso', loadComponent: () => import('./features/varios').then((m) => m.SinPermiso) },
      // Módulos del menú aún en construcción.
      ...['redactar', 'reportes'].map((path) => ({
        path, loadComponent: () => import('./features/varios').then((m) => m.Proximamente),
      })),
      { path: '**', title: 'No encontrado', loadComponent: () => import('./features/varios').then((m) => m.NoEncontrado) },
    ],
  },
];
