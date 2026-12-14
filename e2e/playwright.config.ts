import { defineConfig, devices } from '@playwright/test';

/**
 * Pruebas de punta a punta de SGDI contra una instalación en marcha (por defecto, el entorno local de desarrollo:
 * API en :5450 y web en :4410). Usa Microsoft Edge instalado en el equipo, así no hay que descargar navegadores.
 *
 *   SGDI_URL=https://demo-sgdi.crinnovasoft.com npx playwright test
 */
export default defineConfig({
  testDir: './pruebas',
  timeout: 60_000,
  expect: { timeout: 10_000 },
  fullyParallel: false,
  workers: 1,
  retries: process.env['CI'] ? 1 : 0,
  reporter: [['list'], ['html', { open: 'never', outputFolder: 'informe' }]],
  outputDir: 'resultados',
  use: {
    baseURL: process.env['SGDI_URL'] ?? 'http://localhost:4410',
    locale: 'es-CR',
    timezoneId: 'America/Costa_Rica',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  projects: [
    { name: 'escritorio', use: { ...devices['Desktop Edge'], channel: 'msedge' }, grepInvert: /@movil/ },
    { name: 'celular', use: { ...devices['Pixel 7'], channel: 'msedge' }, grep: /@movil/ },
    { name: 'oscuro', use: { ...devices['Desktop Edge'], channel: 'msedge', colorScheme: 'dark' }, grep: /@a11y/ },
  ],
});
