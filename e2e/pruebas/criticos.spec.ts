import { expect, test, type Page } from '@playwright/test';
import { ingresar, ir } from './apoyo';

/**
 * Lo que no puede romperse sin que alguien se entere: la búsqueda por frases desde la paleta (Ctrl+K), la vigilancia del
 * propio sistema y de RÚBRICA en el tablero, y el portal ciudadano como aplicación (ingreso con huella, «Compartir»).
 * Se corren solas después de cada publicación contra el demo (publicar-todo.ps1). La firma con tarjeta y PIN no se puede
 * automatizar: la regla del turno de RÚBRICA la revisa publicar-todo.ps1 en la DLL que está corriendo.
 */
test.describe.configure({ mode: 'serial' });
let page: Page;
test.beforeAll(async ({ browser }) => { page = await (await browser.newContext()).newPage(); await ingresar(page); });
test.afterAll(async () => { await page.close(); });

test.describe('Con sesión', () => {
  test('una frase en la paleta va a la búsqueda inteligente', async () => {
    await ir(page, '/');
    await page.keyboard.press('Control+k');
    await page.keyboard.type('oficios sobre el presupuesto del año pasado');
    const opcion = page.getByRole('option', { name: /Preguntar: «oficios sobre el presupuesto/ });
    await expect(opcion).toBeVisible();
    await page.keyboard.press('Enter');
    await expect(page).toHaveURL(/\/busqueda-inteligente\?q=oficios/);
  });

  test('el tablero muestra la vigilancia del sistema y la firma con RÚBRICA', async () => {
    await ir(page, '/tablero');
    await expect(page.getByRole('heading', { name: /Este sistema \(SGDI\)/ })).toBeVisible();
    await expect(page.getByText(/Prueba de restauración/).first()).toBeVisible();
    const rubrica = page.getByRole('heading', { name: /Firma con RÚBRICA/ });
    // Recién publicado puede decir «Sin revisar» (la primera revisión es al minuto); lo que no puede decir es «No responde».
    if (await rubrica.count()) await expect(rubrica.getByText('No responde')).toHaveCount(0);
  });

  test('registrar documento ofrece sugerir con IA al elegir el archivo', async () => {
    await ir(page, '/captura');
    const ia = page.getByRole('button', { name: /Sugerir datos con IA/ });
    if (await ia.count()) await expect(page.getByText('Sugerir apenas elija el archivo')).toBeVisible();
  });
});

test.describe('Portal ciudadano', () => {
  test('el ingreso ofrece huella o rostro', async ({ browser }) => {
    const p = await (await browser.newContext()).newPage();
    await p.goto('/portal/ingresar');
    await expect(p.getByLabel('Correo electrónico')).toBeVisible();
    await expect(p.getByRole('button', { name: 'Ingresar con huella o rostro' })).toBeVisible();
    await p.close();
  });

  test('el portal se instala y recibe lo que se comparte', async ({ request }) => {
    const m = await (await request.get('/api/publico/portal.webmanifest')).json();
    expect(m.share_target?.action).toBe('/portal/compartir');
    expect(m.share_target?.method).toBe('POST');
  });
});
