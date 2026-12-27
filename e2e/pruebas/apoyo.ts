import { expect, type Page } from '@playwright/test';
import AxeBuilder from '@axe-core/playwright';

/**
 * Ingreso con el «Proveedor de pruebas» del entorno de desarrollo (OIDC simulado). En la demo o en un servidor real,
 * use SGDI_USUARIO y SGDI_CLAVE (cuenta de pruebas sin MFA).
 */
export async function ingresar(page: Page, cuenta?: string): Promise<void> {
  await page.goto('/acceso');
  let usuario = cuenta ?? process.env['SGDI_USUARIO'];
  let clave = process.env['SGDI_CLAVE'];
  // En el demo las cuentas y su contraseña son públicas (/api/demo): no hace falta ponerlas en variables.
  if (!clave) {
    const demo = await page.request.get('/api/demo').then((r) => (r.ok() ? r.json() : null)).catch(() => null);
    if (demo?.activo) { clave = demo.contrasena; usuario ??= 'ana.rojas'; }
  }
  if (usuario) {
    await page.getByLabel(/usuario|correo/i).first().fill(usuario);
    await page.getByRole('textbox', { name: /contraseña/i }).fill(clave ?? '');
    await page.getByRole('button', { name: 'Ingresar', exact: true }).click();
  } else {
    await page.getByRole('link', { name: /proveedor de pruebas/i }).click();
  }
  await page.waitForURL((u) => !u.pathname.startsWith('/acceso'), { timeout: 30_000 });
  await cerrarResumen(page);
}

/** El resumen al ingresar y el recorrido guiado de la primera vez se abren solos; las pruebas los cierran para seguir. */
export async function cerrarResumen(page: Page): Promise<void> {
  await page.waitForTimeout(800);
  await page.evaluate(() => document.querySelector<HTMLDialogElement>('dialog.ri')?.close());
  const salir = page.locator('.rec-tarjeta button.salir');
  if (await salir.isVisible().catch(() => false)) await salir.click();
}

/** Navega dentro de la aplicación sin recargar (conserva la sesión, que vive en memoria). */
export async function ir(page: Page, ruta: string): Promise<void> {
  await page.evaluate((r) => { history.pushState({}, '', r); dispatchEvent(new PopStateEvent('popstate')); }, ruta);
  await page.waitForLoadState('networkidle');
  await cerrarResumen(page);
}

/**
 * Revisión automática WCAG 2.2 A/AA con axe-core. Falla con las infracciones serias o críticas; las moderadas
 * quedan adjuntas al informe para revisión manual (no todo lo de axe es un error: ver docs/cumplimiento/accesibilidad-wcag.md).
 */
export async function revisarAccesibilidad(page: Page, nombre: string): Promise<void> {
  const r = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'])
    .exclude('iframe')
    .analyze();
  const graves = r.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical');
  const resumen = r.violations.map((v) => `${v.impact} · ${v.id}: ${v.help} (${v.nodes.length})`).join('\n');
  console.log(`[a11y] ${nombre}: ${r.violations.length} hallazgo(s)${resumen ? '\n' + resumen : ''}`);
  expect(graves.map((v) => `${v.id} (${v.nodes.length}): ${v.nodes.slice(0, 3).map((n) => n.target.join(' ')).join(' | ')}`), `Infracciones graves en ${nombre}`).toEqual([]);
}
