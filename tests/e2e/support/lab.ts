// Laboratorio de las pruebas E2E. globalSetup compila una vez, crea las claves en una
// carpeta temporal y levanta la página de ataque (T19), que no guarda estado. Cada
// prueba que lo pide arranca su propio servidor de identidad, API y web con bases
// nuevas (fixtures.ts): ana, bruno, carla y dora empiezan sin historia de otra prueba,
// ni acumulado de RF-29, ni bloqueo, ni pasos TOTP usados (RNF-06; decisión de T20,
// mientras T21 no permita crear un usuario por prueba). Los puertos son fijos, así que
// las pruebas corren de a una.
import { spawn, type ChildProcess } from 'node:child_process';
import https from 'node:https';
import { existsSync } from 'node:fs';
import { mkdtemp, mkdir, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';

export const repo = findRepo();

/** Variable con la que globalSetup pasa la carpeta de las claves a los workers. */
export const keysVariable = 'CRYPTOLAB_E2E_KEYS';

function findRepo(): string {
  const candidates = [path.resolve(process.cwd(), '../..'), process.cwd()];
  const found = candidates.find((candidate) => existsSync(path.join(candidate, 'CryptoLab.sln')));
  if (found === undefined) {
    throw new Error('No se encontró CryptoLab.sln desde el directorio de las pruebas.');
  }

  return found;
}

/** Lo que vive toda la corrida: la compilación, las claves y la página de ataque. */
export class LabBase {
  private constructor(
    readonly directory: string,
    readonly keys: string,
    private readonly attackPage: ChildProcess,
  ) {}

  static async start(): Promise<LabBase> {
    for (const port of [7101, 7102, 7103, 7199]) {
      await listenFree(port);
    }

    const directory = await mkdtemp(path.join(tmpdir(), 'cryptolab-e2e-'));
    const keys = path.join(directory, 'keys');
    await mkdir(keys);
    await run('dotnet', ['build', path.join(repo, 'CryptoLab.sln'), '--nologo'], repo);
    await run(
      'dotnet',
      ['run', '--project', path.join(repo, 'tools/CryptoLab.Tool'), '--no-build', '--', 'keys', 'init', '--keys-path', keys],
      repo,
    );

    // Escucha en https://localhost:7199 y http://127.0.0.1:7198 (launchSettings).
    const attackPage = startProject('tools/CryptoLab.AttackPage', { ASPNETCORE_ENVIRONMENT: 'Development' });
    const base = new LabBase(directory, keys, attackPage);
    try {
      await waitForHttps('https://localhost:7199/');
    } catch (error) {
      await base.stop();
      throw new Error(`${error instanceof Error ? error.message : error}\n${tail(attackPage)}`);
    }

    return base;
  }

  async stop(): Promise<void> {
    stopProcess(this.attackPage);
    await exited(this.attackPage);
    await rm(this.directory, { recursive: true, force: true });
  }
}

/** Identidad, API y web de una prueba, con su carpeta de bases. */
export class Lab {
  private constructor(
    readonly keys: string,
    readonly data: string,
    private readonly processes: Map<Component, ChildProcess>,
  ) {}

  /**
   * Arranca los tres componentes con bases nuevas en <paramref name="data"/>. Con
   * <c>keys</c> distinto del de la corrida se puede arrancar sobre una base ya usada
   * con otra clave (la fila "Mostrar la base de datos").
   */
  static async start(keys: string, data: string): Promise<Lab> {
    await mkdir(data, { recursive: true });
    for (const port of [7101, 7102, 7103]) {
      await waitForFree(port);
    }

    const common = {
      ASPNETCORE_ENVIRONMENT: 'Development',
      CryptoLab__KeysPath: keys,
    };
    const processes = new Map<Component, ChildProcess>([
      ['identity', startProject('src/CryptoLab.Identity', {
        ...common,
        ConnectionStrings__DefaultConnection: `DataSource=${path.join(data, 'identity.db')};Cache=Shared`,
      })],
      ['api', startProject('src/CryptoLab.Api', {
        ...common,
        ConnectionStrings__DefaultConnection: `DataSource=${path.join(data, 'api.db')};Cache=Shared`,
      })],
      ['web', startProject('src/CryptoLab.Web', common)],
    ]);
    const lab = new Lab(keys, data, processes);
    try {
      await Promise.all([
        waitForHttps('https://localhost:7101/'),
        waitForHttps('https://localhost:7103/'),
        waitForHttps('https://localhost:7102/'),
      ]);
    } catch (error) {
      const logs = [...processes.values()].map((child) => child.spawnargs.join(' ') + '\n' + tail(child)).join('\n---\n');
      await lab.stop();
      throw new Error(`${error instanceof Error ? error.message : error}\n${logs}`);
    }

    return lab;
  }

  /** Todo lo que escribió en la consola un componente, desde que arrancó. */
  output(component: Component): string {
    return lines(this.processes.get(component)!).join('\n');
  }

  async stop(): Promise<void> {
    for (const child of this.processes.values()) {
      stopProcess(child);
    }

    await Promise.all([...this.processes.values()].map((child) => exited(child)));
  }
}

export type Component = 'identity' | 'api' | 'web';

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
  // Se guarda toda la salida: fixtures.ts la revisa en busca de secretos (RS-39).
  const kept: string[] = [];
  const keep = (chunk: Buffer) => {
    for (const line of chunk.toString().split('\n')) {
      if (line.length > 0) {
        kept.push(line);
      }
    }
  };
  child.stdout?.on('data', keep);
  child.stderr?.on('data', keep);
  (child as ChildProcess & { log?: string[] }).log = kept;
  return child;
}

function lines(child: ChildProcess): string[] {
  return (child as ChildProcess & { log?: string[] }).log ?? [];
}

function tail(child: ChildProcess): string {
  return lines(child).slice(-40).join('\n');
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

function answers(port: number): Promise<boolean> {
  return new Promise((resolve) => {
    const probe = https.request({ host: '127.0.0.1', port, method: 'GET', rejectUnauthorized: false, timeout: 500 });
    probe.on('response', (response) => {
      response.resume();
      probe.destroy();
      resolve(true);
    });
    probe.on('error', () => resolve(false));
    probe.on('timeout', () => {
      probe.destroy();
      resolve(false);
    });
    probe.end();
  });
}

async function listenFree(port: number): Promise<void> {
  if (await answers(port)) {
    throw new Error(`El puerto ${port} ya está en uso. Detén el laboratorio antes de las pruebas E2E.`);
  }
}

async function waitForFree(port: number): Promise<void> {
  // El laboratorio de la prueba anterior ya recibió SIGTERM y salió; el puerto puede
  // tardar un instante en quedar libre.
  const started = Date.now();
  while (await answers(port)) {
    if (Date.now() - started > 15_000) {
      throw new Error(`El puerto ${port} sigue ocupado: quedó un proceso de otra prueba.`);
    }

    await delay(250);
  }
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

      delay(250).then(attempt);
    };
    attempt();
  });
}
