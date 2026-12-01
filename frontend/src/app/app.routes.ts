import { Routes } from '@angular/router';
import { autenticado, conPermiso, soloAnonimo } from '@core/guardas';

/** Pantallas con carga diferida: cada módulo se descarga solo cuando se usa. */
export const routes: Routes = [
  { path: 'acceso', canActivate: [soloAnonimo], title: 'Ingresar', loadComponent: () => import('./features/acceso/acceso').then((m) => m.Acceso) },
  // Verificación pública de firmas: sin sesión.
  { path: 'verificar', title: 'Verificar documento', loadComponent: () => import('./features/verificar/verificar').then((m) => m.Verificar) },
  { path: 'verificar/:codigo', title: 'Verificar documento', loadComponent: () => import('./features/verificar/verificar').then((m) => m.Verificar) },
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
      { path: 'archivo-fisico', title: 'Archivo físico', canActivate: [conPermiso], data: { permiso: 'expedientes.ver' }, loadComponent: () => import('./features/archivo-fisico/archivo-fisico').then((m) => m.ArchivoFisico) },
      { path: 'digitalizacion', title: 'Digitalización', canActivate: [conPermiso], data: { permiso: 'digitalizacion.gestionar|digitalizacion.controlar' }, loadComponent: () => import('./features/digitalizacion/digitalizacion').then((m) => m.Digitalizacion) },
      { path: 'digitalizacion/:id', title: 'Lote de digitalización', canActivate: [conPermiso], data: { permiso: 'digitalizacion.gestionar|digitalizacion.controlar' }, loadComponent: () => import('./features/digitalizacion/digitalizacion').then((m) => m.LoteDigitalizacion) },
      { path: 'sistemas', title: 'Sistemas conectados', canActivate: [conPermiso], data: { permiso: 'integraciones.gestionar' }, loadComponent: () => import('./features/sistemas/sistemas').then((m) => m.Sistemas) },
      { path: 'migracion', title: 'Migración de datos', canActivate: [conPermiso], data: { permiso: 'migracion.ejecutar' }, loadComponent: () => import('./features/migracion/migracion').then((m) => m.Migracion) },
      { path: 'preparacion', title: 'Preparación para producción', canActivate: [conPermiso], data: { permiso: 'parametros.gestionar' }, loadComponent: () => import('./features/preparacion/preparacion').then((m) => m.Preparacion) },
      { path: 'integraciones', title: 'Integraciones', canActivate: [conPermiso], data: { permiso: 'integraciones.gestionar' }, loadComponent: () => import('./features/integraciones/integraciones').then((m) => m.Integraciones) },
      { path: 'almacenamiento', title: 'Almacenamiento', canActivate: [conPermiso], data: { permiso: 'almacenamiento.ver' }, loadComponent: () => import('./features/almacenamiento/almacenamiento').then((m) => m.Almacenamiento) },
      { path: 'estructura', title: 'Estructura archivística', canActivate: [conPermiso], data: { permiso: 'expedientes.ver' }, loadComponent: () => import('./features/estructura/estructura').then((m) => m.EstructuraArchivistica) },
      { path: 'clasificacion', title: 'Cuadro de clasificación', canActivate: [conPermiso], data: { permiso: 'expedientes.ver' }, loadComponent: () => import('./features/clasificacion/clasificacion').then((m) => m.Clasificacion) },
      { path: 'retencion', title: 'Retención y disposición', canActivate: [conPermiso], data: { permiso: 'disposicion.gestionar|disposicion.aprobar' }, loadComponent: () => import('./features/retencion/retencion').then((m) => m.Retencion) },
      { path: 'prestamos', title: 'Préstamos', canActivate: [conPermiso], data: { permiso: 'prestamos.solicitar|prestamos.gestionar' }, loadComponent: () => import('./features/prestamos/prestamos').then((m) => m.Prestamos) },
      { path: 'recepcion', title: 'Recepción y distribución', canActivate: [conPermiso], data: { permiso: 'recepcion.gestionar' }, loadComponent: () => import('./features/recepcion/recepcion').then((m) => m.Recepcion) },
      { path: 'bandeja', title: 'Mi bandeja', canActivate: [conPermiso], data: { permiso: 'documentos.ver' }, loadComponent: () => import('./features/recepcion/bandeja').then((m) => m.Bandeja) },
      { path: 'redactar', title: 'Redactar documento', canActivate: [conPermiso], data: { permiso: 'documentos.crear|documentos.revisar|documentos.firmar' }, loadComponent: () => import('./features/redaccion/redaccion').then((m) => m.Redaccion) },
      { path: 'redactar/:id', title: 'Borrador', canActivate: [conPermiso], data: { permiso: 'documentos.crear|documentos.revisar|documentos.firmar' }, loadComponent: () => import('./features/redaccion/borrador').then((m) => m.Borrador) },
      { path: 'plantillas', title: 'Plantillas', canActivate: [conPermiso], data: { permiso: 'plantillas.gestionar' }, loadComponent: () => import('./features/redaccion/plantillas').then((m) => m.Plantillas) },
      { path: 'reportes', title: 'Reportes', canActivate: [conPermiso], data: { permiso: 'reportes.ver' }, loadComponent: () => import('./features/reportes/reportes').then((m) => m.Reportes) },
      { path: 'sin-permiso', title: 'Sin acceso', loadComponent: () => import('./features/varios').then((m) => m.SinPermiso) },
      { path: '**', title: 'No encontrado', loadComponent: () => import('./features/varios').then((m) => m.NoEncontrado) },
    ],
  },
];
