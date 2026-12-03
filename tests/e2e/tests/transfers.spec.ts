// Cuentas y transferencias en el navegador (T18).
// US-18 ❌12, US-19 ❌10 y US-20 ❌3. El laboratorio se levanta una vez en beforeAll;
// las pruebas comparten esa base.
import { spawn, type ChildProcess } from 'node:child_process';
import http from 'node:http';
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

  test('el navegador no muestra la confirmación dentro de un iframe', async ({ page }) => {
    // US-18 ❌12. Con la sesión de bruno y el resumen ya armado, una página en otro
    // puerto de localhost (el mismo sitio) carga /transfers/confirm en un iframe.
    // Chromium no muestra "Confirmar transferencia": la respuesta trae
    // frame-ancestors 'none' (RS-54). Bruno no confirma, así que no mueve dinero.
    // Dora no abre sesión: no tiene TOTP (RF-12). El step-up de ana vuelve a entrar
    // como bruno con otro paso del código (RS-06).
    await login(page, bruno);
    await reviewThirdParty(page, '50,00', '4819203746');

    const messages: string[] = [];
    const policies: string[] = [];
    page.on('console', (message) => messages.push(message.text()));
    page.on('response', (response) => {
      if (!response.url().startsWith('https://localhost:7102/transfers/confirm')) {
        return;
      }

      const policy = response.headers()['content-security-policy'];
      if (policy !== undefined) {
        policies.push(policy);
      }
    });
    const port = await serve(page, `<!DOCTYPE html>
<html lang="es"><body>
<iframe title="confirmación" src="https://localhost:7102/transfers/confirm"></iframe>
<p>Página de otro puerto</p>
</body></html>`);
    await page.goto(`http://localhost:${port}/`);
    await expect(page.getByText('Página de otro puerto')).toBeVisible();
    await expect.poll(() => {
      const namesTheConfirmation = messages.some((text) =>
        text.includes('https://localhost:7102/transfers/confirm'));
      const refusesTheFrame = policies.some((policy) => policy.includes("frame-ancestors 'none'"));
      return namesTheConfirmation || refusesTheFrame;
    }).toBe(true);
    await expect(page.frameLocator('iframe[title="confirmación"]').getByText('Confirmar transferencia')).toHaveCount(0);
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

  test('un doble clic en confirmar deja un solo movimiento', async ({ page }) => {
    // US-20 ❌3. El doble clic va sobre Confirmar, en el formulario que ya trae
    // la clave del resumen. Carla no entra en las otras pruebas. El 409, si la
    // primera petición sigue abierta, lo cubre la prueba de integración: el
    // navegador no puede pausar la API.
    await login(page, carla);
    await reviewThirdParty(page, '50,00');
    await expect(page.getByText('Br*** T.')).toBeVisible();

    // El doble clic no espera a la navegación. Sin esta espera, ir a las cuentas
    // corta el POST y el dinero no llega a moverse.
    await page.locator('#confirm-transfer').getByRole('button', { name: 'Confirmar' }).dblclick();
    await page.waitForURL(/\/transfers\/done/);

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
  await page.getByRole('button', { name: 'Log in' }).click();
  await page.locator('#Input\\.TwoFactorCode').fill(code(person.totp));
  await page.getByRole('button', { name: 'Log in' }).click();
}

async function reviewThirdParty(page: Page, amount: string, destination = '7350192846'): Promise<void> {
  await page.goto('https://localhost:7102/transfers/third-party');
  await page.getByLabel('Número de cuenta').fill(destination);
  await page.getByLabel('Monto').fill(amount);
  await page.getByRole('button', { name: 'Revisar' }).click();
  await expect(page.getByRole('heading', { name: 'Confirmar transferencia' })).toBeVisible();
}

const usedTotpSteps = new Map<string, Set<number>>();

function code(secret: string): string {
  // Cada paso vale una vez (RS-06). Bruno entra en el clickjacking y otra vez
  // en el step-up de ana: el segundo inicio usa otro paso de la ventana.
  const stepMs = 30_000;
  const nowStep = Math.floor(Date.now() / stepMs);
  const used = usedTotpSteps.get(secret) ?? new Set<number>();
  const step = [nowStep, nowStep + 1, nowStep - 1].find((candidate) => candidate >= 0 && !used.has(candidate));
  if (step === undefined) {
    throw new Error('No queda un paso TOTP sin usar en esta ventana (RS-06).');
  }

  used.add(step);
  usedTotpSteps.set(secret, used);
  return new TOTP({
    secret: Secret.fromBase32(secret),
    algorithm: 'SHA1',
    digits: 6,
    period: 30,
  }).generate({ timestamp: step * stepMs + 1_000 });
}

function serve(page: Page, html: string): Promise<number> {
  const server = http.createServer((_request, response) => {
    response.writeHead(200, { 'content-type': 'text/html; charset=utf-8' });
    response.end(html);
  });
  page.on('close', () => server.close());
  return new Promise((resolve, reject) => {
    // localhost, no 127.0.0.1: otro puerto del mismo sitio (US-18 ❌12).
    server.listen(0, 'localhost', () => {
      const address = server.address();
      if (address === null || typeof address === 'string') {
        reject(new Error('No quedó un puerto para la página del iframe.'));
        return;
      }

      resolve(address.port);
    });
  });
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
