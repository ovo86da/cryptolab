// Cuentas y transferencias en el navegador (T18).
// US-19 ❌10 y US-20 ❌3. El E2E de US-18 ❌12 pasa a T19: hace falta
// https://localhost:7199 para que sea el mismo sitio que la web.
// El laboratorio se levanta una vez en beforeAll; las pruebas comparten esa base.
import { spawn, type ChildProcess } from 'node:child_process';
import https from 'node:https';
import { existsSync } from 'node:fs';
import { mkdtemp, mkdir, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { expect, test, type Page } from '@playwright/test';
import { Secret, TOTP } from 'otpauth';

const repo = findRepo();

function findRepo(): string {
  const candidates = [path.resolve(process.cwd(), '../..'), process.cwd()];
  const found = candidates.find((candidate) => existsSync(path.join(candidate, 'CryptoLab.sln')));
  if (found === undefined) {
    throw new Error('No se encontró CryptoLab.sln desde el directorio de las pruebas.');
  }

  return found;
}

const ana = {
  email: 'ana@cryptolab.test',
  password: 'Ana-Laboratorio-1',
  totp: 'AAAAAAAABBBBBBBBCCCCCCCCDDDDDDDD',
};

const bruno = {
  email: 'bruno@cryptolab.test',
  password: 'Bruno-Laboratorio-1',
  totp: 'BBBBBBBBCCCCCCCCDDDDDDDDEEEEEEEE',
};

const carla = {
  email: 'carla@cryptolab.test',
  password: 'Carla-Laboratorio-1',
  totp: 'CCCCCCCCDDDDDDDDEEEEEEEEFFFFFFFF',
  checking: '8647201935',
};

test.describe('cuentas y transferencias', () => {
  test.describe.configure({ mode: 'serial', timeout: 180_000 });

  let lab: Lab;

  test.beforeAll(async () => {
    lab = await Lab.start();
  });

  test.afterAll(async () => {
    await lab?.stop();
  });

  test('reautenticarse como bruno no transfiere el dinero de ana', async ({ page }) => {
    // US-19 ❌10. La web pide reautenticación para USD 2.000. Quien completa el
    // inicio es bruno. El sub no coincide: no hay transferencia y la sesión sigue siendo ana.
    await login(page, ana);
    await reviewThirdParty(page, '2.000,00');
    await expect(page.getByText('Br*** T.')).toBeVisible();
    await page.getByRole('button', { name: 'Confirmar' }).click();
    await page.waitForURL(/localhost:7101/);
    await signIn(page, bruno);
    await page.waitForURL(/signin-rejected/);
    await expect(page.getByRole('heading', { name: 'No se cambió la sesión.' })).toBeVisible();

    await page.goto('https://localhost:7102/accounts');
    await expect(page.getByText('USD 15.000,00')).toBeVisible();
    await openHistory(page, '4819203746');
    await expect(page.getByText('Esta cuenta no tiene movimientos.')).toBeVisible();
  });

  test('dos envíos de confirmar dejan un solo movimiento', async ({ page }) => {
    // US-20 ❌3. Chromium cancela la segunda navegación del mismo documento
    // mientras la primera no responde: un segundo click() o requestSubmit no
    // llega a salir (queda un solo POST). El clic en Confirmar envía el mismo
    // formulario dos veces, cada una a un iframe, con la confirmación todavía
    // en pantalla. Las dos llevan la clave del resumen. Carla no entra en la
    // otra prueba.
    await login(page, carla);
    await reviewThirdParty(page, '50,00');
    await expect(page.getByText('Br*** T.')).toBeVisible();

    const keys: string[] = [];
    const finished: string[] = [];
    page.on('request', (request) => {
      if (request.method() !== 'POST' || request.url() !== 'https://localhost:7102/transfers') {
        return;
      }

      const key = new URLSearchParams(request.postData() ?? '').get('idempotencyKey') ?? '';
      keys.push(key);
      console.log(`POST /transfers ${keys.length} idempotencyKey=${key}`);
    });
    page.on('response', (response) => {
      if (response.request().method() !== 'POST' || response.url() !== 'https://localhost:7102/transfers') {
        return;
      }

      finished.push(String(response.status()));
      console.log(`respuesta /transfers ${response.status()}`);
    });
    await page.locator('#confirm-transfer').evaluate((form) => {
      form.addEventListener('submit', (event) => {
        event.preventDefault();
        for (const name of ['envio-1', 'envio-2']) {
          const frame = document.createElement('iframe');
          frame.name = name;
          frame.hidden = true;
          document.body.appendChild(frame);
          form.target = name;
          form.submit();
        }
      }, { once: true });
    });
    await page.locator('#confirm-transfer').getByRole('button', { name: 'Confirmar' }).click();
    await expect.poll(() => keys.length, { timeout: 8_000 }).toBe(2);
    expect(keys[0]).toBe(keys[1]);
    expect(keys[0]).toMatch(/^[0-9a-f-]{36}$/i);
    await expect.poll(() => finished.length, { timeout: 8_000 }).toBe(2);
    console.log(`respuestas /transfers: ${finished.join(', ')}`);
    await expect(page.getByRole('heading', { name: 'Confirmar transferencia' })).toBeVisible();

    await page.goto('https://localhost:7102/accounts');
    await expect(page.getByRole('row', { name: carla.checking })).toContainText('USD 50,00');
    await openHistory(page, carla.checking);
    const debit = page.getByRole('row', { name: /Cargo/ });
    await expect(debit).toHaveCount(1);
    await expect(debit).toContainText('USD 50,00');
  });
});

async function openHistory(page: Page, accountNumber: string): Promise<void> {
  await page.getByRole('row', { name: accountNumber }).getByRole('link', { name: 'Historial' }).click();
}

async function login(page: Page, person: typeof ana): Promise<void> {
  await page.goto('https://localhost:7102/login');
  await signIn(page, person);
  if (await page.getByText('Invalid authenticator code.').isVisible()) {
    throw new Error('El código TOTP no sirvió. Cada paso solo vale una vez (RS-06).');
  }

  await page.waitForURL(/https:\/\/localhost:7102\/(?!signin-oidc)/, { timeout: 20_000 });
}

async function signIn(page: Page, person: typeof ana): Promise<void> {
  await page.locator('#Input\\.Email').waitFor();
  await page.locator('#Input\\.Email').fill(person.email);
  await page.locator('#Input\\.Password').fill(person.password);
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();
  await page.locator('#Input\\.TwoFactorCode').fill(code(person.totp));
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();
}

async function reviewThirdParty(page: Page, amount: string): Promise<void> {
  await page.goto('https://localhost:7102/transfers/third-party');
  await page.getByLabel('Número de cuenta').fill('7350192846');
  await page.getByLabel('Monto').fill(amount);
  await page.getByRole('button', { name: 'Revisar' }).click();
  await expect(page.getByRole('heading', { name: 'Confirmar transferencia' })).toBeVisible();
}

function code(secret: string): string {
  return new TOTP({
    secret: Secret.fromBase32(secret),
    algorithm: 'SHA1',
    digits: 6,
    period: 30,
  }).generate();
}

class Lab {
  private constructor(
    private readonly directory: string,
    private readonly processes: ChildProcess[],
  ) {}

  static async start(): Promise<Lab> {
    await listenFree(7101);
    await listenFree(7102);
    await listenFree(7103);
    const directory = await mkdtemp(path.join(tmpdir(), 'cryptolab-e2e-'));
    const keys = path.join(directory, 'keys');
    const data = path.join(directory, 'data');
    await mkdir(keys);
    await mkdir(data);
    await run('dotnet', ['build', path.join(repo, 'CryptoLab.sln'), '--nologo'], repo);
    await run(
      'dotnet',
      ['run', '--project', path.join(repo, 'tools/CryptoLab.Tool'), '--no-build', '--', 'keys', 'init', '--keys-path', keys],
      repo,
    );

    const common = {
      ASPNETCORE_ENVIRONMENT: 'Development',
      CryptoLab__KeysPath: keys,
    };
    const processes = [
      startProject('src/CryptoLab.Identity', {
        ...common,
        ConnectionStrings__DefaultConnection: `DataSource=${path.join(data, 'identity.db')};Cache=Shared`,
      }),
      startProject('src/CryptoLab.Api', {
        ...common,
        ConnectionStrings__DefaultConnection: `DataSource=${path.join(data, 'api.db')};Cache=Shared`,
      }),
      startProject('src/CryptoLab.Web', common),
    ];
    const lab = new Lab(directory, processes);
    try {
      await Promise.all([
        waitForHttps('https://localhost:7101/'),
        waitForHttps('https://localhost:7103/'),
        waitForHttps('https://localhost:7102/'),
      ]);
    } catch (error) {
      const logs = processes.map((child) => child.spawnargs.join(' ') + '\n' + tail(child)).join('\n---\n');
      await lab.stop();
      throw new Error(`${error instanceof Error ? error.message : error}\n${logs}`);
    }

    return lab;
  }

  async stop(): Promise<void> {
    for (const child of this.processes) {
      stopProcess(child);
    }

    await Promise.all(this.processes.map((child) => exited(child)));
    await rm(this.directory, { recursive: true, force: true });
  }
}

function exited(child: ChildProcess): Promise<void> {
  if (child.exitCode !== null || child.signalCode !== null) {
    return Promise.resolve();
  }

  return new Promise((resolve) => {
    child.once('exit', () => resolve());
  });
}

function startProject(project: string, env: NodeJS.ProcessEnv): ChildProcess {
  const child = spawn(
    'dotnet',
    ['run', '--project', path.join(repo, project), '--launch-profile', 'https', '--no-build'],
    {
      cwd: repo,
      detached: true,
      env: { ...process.env, ...env },
      stdio: ['ignore', 'pipe', 'pipe'],
    },
  );
  const lines: string[] = [];
  const keep = (chunk: Buffer) => {
    for (const line of chunk.toString().split('\n')) {
      if (line.length === 0) {
        continue;
      }

      lines.push(line);
      if (lines.length > 40) {
        lines.shift();
      }
    }
  };
  child.stdout?.on('data', keep);
  child.stderr?.on('data', keep);
  (child as ChildProcess & { log?: string[] }).log = lines;
  return child;
}

function tail(child: ChildProcess): string {
  const lines = (child as ChildProcess & { log?: string[] }).log ?? [];
  return lines.join('\n');
}

function stopProcess(child: ChildProcess): void {
  if (child.pid === undefined || child.exitCode !== null) {
    return;
  }

  try {
    process.kill(-child.pid, 'SIGTERM');
  } catch {
    child.kill('SIGTERM');
  }
}

function run(command: string, args: string[], cwd: string): Promise<void> {
  return new Promise((resolve, reject) => {
    const child = spawn(command, args, { cwd, stdio: 'inherit' });
    child.on('exit', (code) => {
      if (code === 0) {
        resolve();
      } else {
        reject(new Error(`${command} terminó con código ${code}.`));
      }
    });
  });
}

function listenFree(port: number): Promise<void> {
  return new Promise((resolve, reject) => {
    const probe = https.request({ host: '127.0.0.1', port, method: 'GET', rejectUnauthorized: false, timeout: 500 });
    probe.on('response', () => {
      probe.destroy();
      reject(new Error(`El puerto ${port} ya está en uso. Detén el laboratorio antes de las pruebas E2E.`));
    });
    probe.on('error', () => resolve());
    probe.on('timeout', () => {
      probe.destroy();
      resolve();
    });
    probe.end();
  });
}

function waitForHttps(url: string): Promise<void> {
  return new Promise((resolve, reject) => {
    const started = Date.now();
    const attempt = () => {
      // Node no usa el llavero del sistema. La sonda solo comprueba que el proceso
      // contesta; Playwright sigue rechazando un certificado que no sea de confianza.
      const request = https.get(url, { rejectUnauthorized: false, timeout: 2000 }, (response) => {
        response.resume();
        if ((response.statusCode ?? 500) < 500) {
          resolve();
          return;
        }

        retry();
      });
      request.on('error', retry);
      request.on('timeout', () => {
        request.destroy();
        retry();
      });
    };
    const retry = () => {
      if (Date.now() - started > 60_000) {
        reject(new Error(`No arrancó ${url}.`));
        return;
      }

      delay(500).then(attempt);
    };
    attempt();
  });
}
