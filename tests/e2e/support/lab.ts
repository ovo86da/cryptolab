// Laboratorio de las pruebas E2E: compila, crea las claves en una carpeta temporal y
// levanta identidad, API, web y la página de ataque (T19) con bases nuevas. globalSetup
// lo arranca una vez para todos los archivos: dos specs no pueden abrir los mismos
// puertos a la vez.
import { spawn, type ChildProcess } from 'node:child_process';
import https from 'node:https';
import { existsSync } from 'node:fs';
import { mkdtemp, mkdir, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';

const repo = findRepo();

function findRepo(): string {
  const candidates = [path.resolve(process.cwd(), '../..'), process.cwd()];
  const found = candidates.find((candidate) => existsSync(path.join(candidate, 'CryptoLab.sln')));
  if (found === undefined) {
    throw new Error('No se encontró CryptoLab.sln desde el directorio de las pruebas.');
  }

  return found;
}

export class Lab {
  private constructor(
    private readonly directory: string,
    private readonly processes: ChildProcess[],
  ) {}

  static async start(): Promise<Lab> {
    await listenFree(7101);
    await listenFree(7102);
    await listenFree(7103);
    await listenFree(7199);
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
      // Escucha en https://localhost:7199 y http://127.0.0.1:7198 (launchSettings).
      startProject('tools/CryptoLab.AttackPage', { ASPNETCORE_ENVIRONMENT: 'Development' }),
    ];
    const lab = new Lab(directory, processes);
    try {
      await Promise.all([
        waitForHttps('https://localhost:7101/'),
        waitForHttps('https://localhost:7103/'),
        waitForHttps('https://localhost:7102/'),
        waitForHttps('https://localhost:7199/'),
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
