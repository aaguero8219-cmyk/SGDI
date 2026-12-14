import { expect, test, type Page } from '@playwright/test';
import { ingresar, ir } from './apoyo';

// Una sola sesión para todo el archivo: el servidor limita los ingresos seguidos (protección contra fuerza bruta).
test.describe.configure({ mode: 'serial' });
let page: Page;
test.beforeAll(async ({ browser }) => { page = await (await browser.newContext()).newPage(); await ingresar(page); });
test.afterAll(async () => { await page.close(); });

test.describe('Flujos principales', () => {
  test('inicio muestra el marco de la aplicación', async () => {
    await expect(page.locator('#contenido-principal')).toBeVisible();
    await expect(page.getByRole('navigation', { name: 'Menú principal' })).toBeVisible();
  });

  test('buscar documentos y abrir uno', async () => {
    await ir(page, '/buscar');
    const filas = page.locator('#contenido-principal tbody tr');
    await expect(filas.first()).toBeVisible();
    await filas.first().click();
    await expect(page).toHaveURL(/\/documentos\/[0-9a-f-]{36}/);
  });

  test('expedientes: lista y detalle con su índice de documentos', async () => {
    await ir(page, '/expedientes');
    await page.locator('#contenido-principal tbody tr').first().click();
    await expect(page).toHaveURL(/\/expedientes\/[0-9a-f-]{36}/);
    await expect(page.getByRole('heading', { name: /Documentos \(\d+\)/ })).toBeVisible();
  });

  test('tablero de gestión: indicadores y cambio de periodo', async () => {
    await ir(page, '/tablero');
    await expect(page.getByText('Cumplimiento de plazos').first()).toBeVisible();
    const doce = page.getByRole('button', { name: '12 meses' });
    await doce.click();
    await expect(doce).toHaveAttribute('aria-pressed', 'true');
  });

  test('asistente de alta: carga la plantilla del sector (sin aplicar)', async () => {
    await ir(page, '/alta');
    await page.getByRole('radio', { name: /Municipalidad/ }).click();
    await expect(page.getByRole('radio', { name: /Municipalidad/ })).toHaveAttribute('aria-checked', 'true');
    await page.getByLabel('Nombre de la institución').fill('Municipalidad de Prueba');
    await page.getByRole('button', { name: 'Siguiente' }).click();
    await expect(page.locator('#contenido-principal table tbody tr').first()).toBeVisible();
  });

  test('mis pendientes (vista para celular)', async () => {
    await ir(page, '/movil');
    await expect(page.getByText('Pendientes', { exact: true })).toBeVisible();
  });

  test('panel del complemento de Outlook fuera de Office avisa cómo instalarlo', async () => {
    await ir(page, '/office/outlook');
    await expect(page.getByText(/Este panel se abre desde Outlook/)).toBeVisible();
  });
});

test.describe('Sin sesión', () => {
  test('verificación pública de documentos', async ({ browser }) => {
    const anonimo = await browser.newPage();
    await anonimo.goto('/verificar');
    await expect(anonimo.getByRole('heading').first()).toBeVisible();
    await anonimo.close();
  });

  test('aplicación instalable: manifiesto y service worker', async ({ request }) => {
    const m = await request.get('/manifest.webmanifest');
    expect(m.ok()).toBeTruthy();
    const datos = await m.json();
    expect(datos.short_name).toBe('SGDI');
    expect(datos.icons.some((i: { purpose: string }) => i.purpose === 'maskable')).toBeTruthy();
    expect((await request.get('/sw.js')).ok()).toBeTruthy();
  });
});
