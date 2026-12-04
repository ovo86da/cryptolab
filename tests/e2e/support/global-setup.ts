// Arranca el laboratorio una vez para toda la corrida y lo detiene al final.
// La función que devuelve es el teardown de Playwright.
import { Lab } from './lab';

export default async function globalSetup(): Promise<() => Promise<void>> {
  const lab = await Lab.start();
  return () => lab.stop();
}
