// Configuración de la comprobación del sitio de documentación (docs/site, D01). Va aparte
// de playwright.config.ts porque no necesita compilar ni levantar CryptoLab: abre un archivo.
// Se corre con: npx playwright test --config playwright.site.config.ts
import { defineConfig, devices } from '@playwright/test';

export default defineConfig({
  testDir: './docs',
  testMatch: 'site.spec.ts',
  forbidOnly: true,
  retries: 0,
  reporter: 'list',
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
});
