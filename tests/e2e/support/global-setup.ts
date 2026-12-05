// Compila, crea las claves y levanta la página de ataque una vez para toda la corrida.
// Cada prueba arranca su propio servidor de identidad, API y web (fixtures.ts). La
// función que devuelve es el teardown de Playwright.
import { LabBase, keysVariable } from './lab';

export default async function globalSetup(): Promise<() => Promise<void>> {
  const base = await LabBase.start();
  // Los workers heredan el entorno del proceso principal.
  process.env[keysVariable] = base.keys;
  return () => base.stop();
}
