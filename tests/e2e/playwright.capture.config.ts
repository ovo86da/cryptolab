// Capturas del sitio de documentación (D03). Va aparte de playwright.config.ts y no entra
// en `npx playwright test`: usa los mismos puertos que el laboratorio y que las E2E.
// Se corre con: npx playwright test --config playwright.capture.config.ts
import { defineConfig, devices } from '@playwright/test';

export default defineConfig({
  testDir: './docs',
  testMatch: 'capture.spec.ts',
  globalSetup: './support/global-setup.ts',
  fullyParallel: false,
  workers: 1,
  timeout: 300_000,
  forbidOnly: true,
  retries: 0,
  reporter: 'list',
  use: {
    ...devices['Desktop Chrome'],
    // Tamaño fijo de cada PNG: el viewport en píxeles CSS, sin escala de pantalla.
    viewport: { width: 1280, height: 800 },
    deviceScaleFactor: 1,
    colorScheme: 'light',
    ignoreHTTPSErrors: false,
    baseURL: 'https://localhost:7102',
  },
});
