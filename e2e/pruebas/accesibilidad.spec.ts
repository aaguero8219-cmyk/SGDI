import { test, type Page } from '@playwright/test';
import { ingresar, ir, revisarAccesibilidad } from './apoyo';

/** Pantallas que se auditan con axe-core (WCAG 2.2 AA). Agregar aquí cada pantalla nueva. */
const PANTALLAS = ['/inicio', '/buscar', '/expedientes', '/bandeja', '/tareas', '/tablero', '/alta', '/movil', '/reportes', '/perfil'];

test.describe('Pantallas públicas @a11y', () => {
  for (const ruta of ['/acceso', '/verificar', '/portal']) {
    test(`${ruta} @a11y`, async ({ page }) => {
      await page.goto(ruta);
      await page.waitForLoadState('networkidle');
      await revisarAccesibilidad(page, ruta);
    });
  }
});

test.describe('Pantallas con sesión @a11y', () => {
  test.describe.configure({ mode: 'serial' });
  let page: Page;
  test.beforeAll(async ({ browser }) => { page = await (await browser.newContext()).newPage(); await ingresar(page); });
  test.afterAll(async () => { await page.close(); });
  for (const ruta of PANTALLAS) {
    test(`${ruta} @a11y`, async () => {
      await ir(page, ruta);
      await revisarAccesibilidad(page, ruta);
    });
  }
});
