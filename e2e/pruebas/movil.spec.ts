import { expect, test } from '@playwright/test';
import { ingresar, ir } from './apoyo';

test('mis pendientes en pantalla de celular, sin desplazamiento horizontal @movil', async ({ page }) => {
  await ingresar(page);
  await ir(page, '/movil');
  await expect(page.getByText('Pendientes', { exact: true })).toBeVisible();
  const sobra = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  expect(sobra, 'sin desplazamiento horizontal').toBeLessThanOrEqual(1);
});
