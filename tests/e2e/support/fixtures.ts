// `test` de las specs que usan CryptoLab: cada prueba arranca su propio servidor de
// identidad, API y web con bases nuevas (lab.ts, RNF-06) y, al terminar, revisa lo que
// escribieron en la consola: ninguna contraseña, semilla TOTP o secreto que la prueba
// haya visto puede aparecer ahí (RS-39). Es la misma comprobación de RS-41, ahora con
// los procesos reales y el navegador.
import { mkdtemp, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { expect, test as base } from '@playwright/test';
import { Lab, keysVariable, type Component } from './lab';
import { people } from './people';

export { expect };

/** Secretos que la prueba vio en pantalla (semillas, códigos de recuperación) y el log no puede tener. */
export interface Secrets {
  add(label: string, value: string): void;
}

export const test = base.extend<{ lab: Lab; secrets: Secrets }>({
  secrets: async ({}, use) => {
    await use(new SecretList());
  },
  lab: [
    async ({ secrets }, use, testInfo) => {
      const keys = process.env[keysVariable];
      if (keys === undefined) {
        throw new Error('Falta la carpeta de las claves: el laboratorio lo arranca globalSetup.');
      }

      const data = await mkdtemp(path.join(tmpdir(), 'cryptolab-e2e-data-'));
      const lab = await Lab.start(keys, data);
      try {
        await use(lab);
      } finally {
        await lab.stop();
        if (testInfo.status !== testInfo.expectedStatus) {
          // Para entender un fallo hace falta lo que respondió cada componente.
          for (const component of ['identity', 'api', 'web'] as Component[]) {
            const file = testInfo.outputPath(`${component}.log`);
            await writeFile(file, lab.output(component));
            await testInfo.attach(`consola de ${component}`, { path: file, contentType: 'text/plain' });
          }
        }

        const list = secrets as SecretList;
        for (const person of Object.values(people)) {
          list.add(`contraseña de ${person.key}`, person.password);
          if (person.totp !== undefined) {
            list.add(`semilla TOTP de ${person.key}`, person.totp);
          }
        }

        const leaks = list.findIn((['identity', 'api', 'web'] as Component[]).map((component) => ({
          component,
          text: lab.output(component),
        })));
        await rm(data, { recursive: true, force: true });
        // Si la prueba ya falló, este error se suma al suyo en el informe; no lo tapa.
        if (leaks.length > 0) {
          throw new Error(`Secretos en la consola de CryptoLab: ${leaks.join('; ')}`);
        }
      }
    },
    // El arranque de los tres procesos no cuenta para el tiempo de la prueba.
    { auto: true, timeout: 120_000 },
  ],
});

class SecretList implements Secrets {
  private readonly items: { label: string; value: string }[] = [];

  add(label: string, value: string): void {
    if (value.trim().length < 6) {
      throw new Error(`El secreto "${label}" es demasiado corto para buscarlo en la consola.`);
    }

    this.items.push({ label, value: value.trim() });
  }

  /** Nombra el secreto y el componente, nunca el valor: el informe tampoco lo repite. */
  findIn(outputs: { component: Component; text: string }[]): string[] {
    const found: string[] = [];
    for (const { label, value } of this.items) {
      for (const { component, text } of outputs) {
        if (text.includes(value)) {
          found.push(`${label} en ${component}`);
        }
      }
    }

    return found;
  }
}
