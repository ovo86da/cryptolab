// Configuración de las pruebas E2E de CryptoLab (RNF-06). Solo Chromium: el
// autenticador virtual de WebAuthn que usan las pruebas de passkeys existe solo
// ahí, por CDP (POC 0001).
import { defineConfig, devices } from '@playwright/test';

export default defineConfig({
  testDir: './tests',
  // Un solo laboratorio para todos los archivos: identidad, API y web en sus puertos fijos.
  globalSetup: './support/global-setup.ts',
  // Cada prueba crea su propio usuario (RNF-06), así que pueden correr en paralelo.
  fullyParallel: true,
  forbidOnly: true,
  retries: 0,
  reporter: [['list'], ['html', { open: 'never' }]],
  use: {
    // La web (BFF) en su puerto del plan ("Valores de diseño").
    baseURL: 'https://localhost:7102',
    // El certificado HTTPS de desarrollo de .NET ya es de confianza en la máquina;
    // no se ignoran errores de TLS para no ocultar un certificado mal configurado.
    ignoreHTTPSErrors: false,
    trace: 'retain-on-failure',
  },
  projects: [
    { name: 'chromium', use: { ...devices['Desktop Chrome'] } },
  ],
});
