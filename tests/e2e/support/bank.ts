// Pasos que repiten los E2E de la demostración (T20): inicio de sesión, TOTP, passkeys,
// transferencias y un access token propio para pedirle cosas a la API directamente.
// Cada prueba tiene su laboratorio (fixtures.ts), así que los pasos TOTP empiezan sin usar.
import { createHash, randomBytes } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { DatabaseSync } from 'node:sqlite';
import { expect, request, type APIRequestContext, type CDPSession, type Locator, type Page } from '@playwright/test';
import { Secret, TOTP } from 'otpauth';
import type { Lab } from './lab';
import type { Person } from './people';

export const web = 'https://localhost:7102';
export const identity = 'https://localhost:7101';
export const api = 'https://localhost:7103';

/**
 * Códigos TOTP de pasos que el servidor todavía no vio. Acepta el paso anterior, el
 * actual y el siguiente, cada uno una vez y nunca uno anterior al último aceptado
 * (RS-06): con una base nueva se empieza en el anterior y se avanza un paso por código.
 * Si el siguiente todavía no entra en la ventana, se espera a que entre.
 */
export class TotpClock {
  private lastStep = -Infinity;

  constructor(private readonly secret: string) {}

  async next(): Promise<string> {
    const step = Math.max(this.lastStep + 1, currentStep() - 1);
    while (step > currentStep() + 1) {
      await delay(1_000);
    }

    this.lastStep = step;
    return totpAt(this.secret, step);
  }
}

export function totpAt(secret: string, step: number): string {
  return new TOTP({
    secret: Secret.fromBase32(secret),
    algorithm: 'SHA1',
    digits: 6,
    period: 30,
  }).generate({ timestamp: step * 30 * 1000 });
}

function currentStep(): number {
  return Math.floor(Date.now() / 1000 / 30);
}

/** Inicio en la web: la manda al servidor de identidad y vuelve con la sesión. */
export async function login(page: Page, person: Person, totp: TotpClock): Promise<void> {
  await page.goto(`${web}/login`);
  await signIn(page, person, totp);
  await page.waitForURL(/https:\/\/localhost:7102\/(?!signin-oidc)/, { timeout: 20_000 });
}

/** Contraseña y código en el formulario del servidor de identidad que ya está en pantalla. */
export async function signIn(page: Page, person: Person, totp: TotpClock): Promise<void> {
  await signInWithPassword(page, person);
  await page.waitForURL(/\/Account\/LoginWith2fa/);
  await submitTotp(page, await totp.next());
}

export async function signInWithPassword(page: Page, person: Person): Promise<void> {
  await page.locator('#Input\\.Email').waitFor();
  await page.locator('#Input\\.Email').fill(person.email);
  await page.locator('#Input\\.Password').fill(person.password);
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();
}

export async function submitTotp(page: Page, code: string): Promise<void> {
  await page.getByRole('textbox', { name: 'Código', exact: true }).fill(code);
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();
}

/** "Cerrar sesión" de la web: revoca los tokens y cierra también en el servidor de identidad (T17). */
export async function logout(page: Page): Promise<void> {
  await page.goto(`${web}/accounts`);
  await page.getByRole('button', { name: 'Cerrar sesión' }).click();
  await page.waitForURL(`${web}/`);
  await expect(page.getByRole('link', { name: 'Iniciar sesión' })).toBeVisible();
}

export interface VirtualAuthenticator {
  setVerified(value: boolean): Promise<void>;
  setPresence(value: boolean): Promise<void>;
}

/**
 * Autenticador virtual de Chromium por CDP (POC 0001). Hace las veces de Touch ID:
 * con isUserVerified en true, la ceremonia sale con UV = 1.
 */
export async function addAuthenticator(page: Page): Promise<VirtualAuthenticator> {
  const cdp: CDPSession = await page.context().newCDPSession(page);
  await cdp.send('WebAuthn.enable');
  const { authenticatorId } = await cdp.send('WebAuthn.addVirtualAuthenticator', {
    options: {
      protocol: 'ctap2',
      transport: 'internal',
      hasResidentKey: true,
      hasUserVerification: true,
      isUserVerified: true,
      automaticPresenceSimulation: true,
    },
  });
  return {
    setVerified: async (value) => {
      await cdp.send('WebAuthn.setUserVerified', { authenticatorId, isUserVerified: value });
    },
    setPresence: async (value) => {
      await cdp.send('WebAuthn.setAutomaticPresenceSimulation', { authenticatorId, enabled: value });
    },
  };
}

/** Abre la lista de passkeys del servidor de identidad desde Seguridad, en la web. */
export async function openPasskeys(page: Page): Promise<void> {
  await page.goto(`${web}/security`);
  await page.getByRole('link', { name: 'Passkeys' }).click();
  await page.waitForURL(/localhost:7101\/Account\/Manage\/Passkeys/);
}

/** Reautenticación con contraseña y TOTP en la página que ya está en pantalla. */
export async function reauthenticateWithTotp(page: Page, person: Person, totp: TotpClock): Promise<void> {
  await page.waitForURL(/\/Account\/Manage\/Reauthenticate/);
  await page.getByLabel('Contraseña').fill(person.password);
  await page.getByLabel('Código de la app autenticadora').fill(await totp.next());
  await page.getByRole('button', { name: 'Reautenticarme', exact: true }).click();
}

/** Seguridad → Passkeys → reautenticarse → agregar, con el autenticador virtual. */
export async function registerPasskey(page: Page, person: Person, totp: TotpClock, name: string): Promise<VirtualAuthenticator> {
  await openPasskeys(page);
  await page.getByRole('link', { name: 'Reautenticarme para agregar una passkey' }).click();
  await reauthenticateWithTotp(page, person, totp);
  await page.waitForURL(/\/Account\/Manage\/Passkeys/);

  const authenticator = await addAuthenticator(page);
  await page.getByRole('button', { name: 'Agregar passkey' }).click();
  await page.waitForURL(/\/Account\/Manage\/RenamePasskey\//);
  await page.getByLabel('Nombre').fill(name);
  await page.getByRole('button', { name: 'Continuar' }).click();
  await expect(page.getByRole('cell', { name })).toBeVisible();
  return authenticator;
}

/**
 * Usa la passkey en la página del servidor de identidad que está en pantalla (inicio o
 * reautenticación). Quien llama apaga antes la presencia del autenticador: si no, la
 * mediación condicional firma sola al cargar la página (POC 0001, sorpresa S6) y la
 * prueba no sabe en qué página está. Aquí se enciende: la mediación condicional termina
 * sola o, si no lo hace en unos segundos, se pulsa el botón.
 */
export async function usePasskey(page: Page, authenticator: VirtualAuthenticator, button: string): Promise<void> {
  await page.getByRole('button', { name: button }).waitFor();
  const start = page.url();
  await authenticator.setPresence(true);
  try {
    await page.waitForURL((url) => url.href !== start, { timeout: 5_000 });
  } catch {
    await page.getByRole('button', { name: button }).click();
    await page.waitForURL((url) => url.href !== start);
  }
}

/**
 * Espera a que cambie el segundo desde <paramref name="since"/>. auth_time va en segundos
 * enteros y la API exige que sea posterior a la hora de su desafío, que guarda con
 * milisegundos (RS-14). Una persona tarda más de un segundo en reautenticarse; la prueba,
 * no siempre, y entonces la API rechaza con razón un auth_time del mismo segundo.
 */
export async function nextSecond(since: number): Promise<void> {
  while (Math.floor(Date.now() / 1000) <= Math.floor(since / 1000)) {
    await delay(100);
  }
}

/** Step-up con contraseña y TOTP, desde la página de inicio a la que llevó la confirmación. */
export async function stepUpWithTotp(page: Page, person: Person, totp: TotpClock): Promise<void> {
  await page.waitForURL(/https:\/\/localhost:7101\/Account\/Login/);
  const challenged = Date.now();
  await signInWithPassword(page, person);
  await page.waitForURL(/\/Account\/LoginWith2fa/);
  await page.getByRole('textbox', { name: 'Código', exact: true }).fill(await totp.next());
  await nextSecond(challenged);
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();
}

/** Step-up con passkey. La presencia del autenticador tiene que estar apagada antes de confirmar. */
export async function stepUpWithPasskey(page: Page, authenticator: VirtualAuthenticator): Promise<void> {
  await page.waitForURL(/https:\/\/localhost:7101\/Account\/Login/);
  const challenged = Date.now();
  await page.getByRole('button', { name: 'Entrar con passkey' }).waitFor();
  await nextSecond(challenged);
  await usePasskey(page, authenticator, 'Entrar con passkey');
}

/** Transferencia a un tercero hasta la confirmación. Sin <c>source</c>, la corriente (la primera de la lista). */
export async function reviewThirdParty(page: Page, destination: string, amount: string, source?: string): Promise<void> {
  await page.goto(`${web}/transfers/third-party`);
  if (source !== undefined) {
    await page.getByLabel('Cuenta de origen').selectOption(source);
  }

  await page.getByLabel('Número de cuenta').fill(destination);
  await page.getByLabel('Monto').fill(amount);
  await page.getByRole('button', { name: 'Revisar' }).click();
  await expect(page.getByRole('heading', { name: 'Confirmar transferencia' })).toBeVisible();
}

export async function confirm(page: Page): Promise<void> {
  await page.locator('#confirm-transfer').getByRole('button', { name: 'Confirmar' }).click();
}

/** Mensaje de /transfers/done: el resultado que la web leyó de la API. */
export async function receipt(page: Page): Promise<Locator> {
  await page.waitForURL(`${web}/transfers/done`);
  return page.locator('.notice[role="alert"], .notice[role="status"]').first();
}

/** Mis cuentas muestra cada cuenta en una tarjeta con el número enmascarado (T18d). */
export function accountCard(page: Page, accountNumber: string): Locator {
  return page.getByRole('listitem').filter({ hasText: `•••• ${accountNumber.slice(-4)}` });
}

/** Filas de cargo del historial de una cuenta propia. */
export async function debits(page: Page, accountId: string): Promise<Locator> {
  await page.goto(`${web}/accounts/${accountId}`);
  await expect(page.getByRole('heading', { name: 'Historial' })).toBeVisible();
  return page.getByRole('row', { name: /Cargo/ });
}

/**
 * Access token de quien tiene la sesión del servidor de identidad en este navegador,
 * pedido como lo pide la web: código con PKCE y el secreto del cliente, que la prueba lee
 * de la carpeta de claves del laboratorio. La web nunca entrega su token al navegador
 * (BFF); así la prueba hace la "petición directa a la API" de la demostración con la
 * sesión de esa persona.
 */
export async function accessToken(page: Page, lab: Lab): Promise<string> {
  const verifier = randomBytes(32).toString('base64url');
  const challenge = createHash('sha256').update(verifier).digest('base64url');
  const redirectUri = `${web}/signin-oidc`;
  const authorize = new URL(`${identity}/connect/authorize`);
  authorize.search = new URLSearchParams({
    client_id: 'cryptolab-web',
    redirect_uri: redirectUri,
    response_type: 'code',
    scope: 'openid offline_access cryptolab_api',
    code_challenge: challenge,
    code_challenge_method: 'S256',
    state: randomBytes(8).toString('hex'),
  }).toString();
  // Playwright no intercepta la redirección del servidor de identidad: se lee el código
  // de la petición. La web lo recibe con un state que no es suyo, lo rechaza y no lo canjea.
  const callback = page.waitForRequest((sent) => sent.url().startsWith(`${redirectUri}?`));
  await page.goto(authorize.toString());
  const code = new URL((await callback).url()).searchParams.get('code');
  expect(code).not.toBeNull();

  const secret = (await readFile(path.join(lab.keys, 'web-client.secret'), 'utf8')).trim();
  const client = await apiClient();
  try {
    const response = await client.post(`${identity}/connect/token`, {
      form: {
        grant_type: 'authorization_code',
        code: code!,
        redirect_uri: redirectUri,
        code_verifier: verifier,
        client_id: 'cryptolab-web',
        client_secret: secret,
      },
    });
    expect(response.status(), await response.text()).toBe(200);
    return (await response.json()).access_token as string;
  } finally {
    await client.dispose();
  }
}

/**
 * Cliente HTTP de Node para hablar con la API sin navegador. Node no lee el llavero del
 * sistema, donde está el certificado de desarrollo de .NET; por eso este cliente, y solo
 * este, no valida el certificado. El navegador de las pruebas sí lo valida.
 * Es solo para las pruebas E2E contra los componentes del laboratorio en localhost
 * (identidad en 7101, API en 7103); ningún código de la aplicación lo usa.
 */
export function apiClient(): Promise<APIRequestContext> {
  return request.newContext({ ignoreHTTPSErrors: true });
}

/** POST /v1/transfers con el token de la persona (openapi.yaml, createTransfer). */
export function postTransfer(
  client: APIRequestContext,
  token: string,
  body: { sourceAccountId: string; destinationAccountNumber: string; amountCents: number },
  idempotencyKey: string,
) {
  return client.post(`${api}/v1/transfers`, {
    headers: { Authorization: `Bearer ${token}`, 'Idempotency-Key': idempotencyKey },
    data: body,
  });
}

/** Lee la base SQLite de un componente del laboratorio, solo para mirar (la fila "Mostrar la base de datos"). */
export function queryDatabase<T>(lab: Lab, file: 'identity.db' | 'api.db', sql: string, ...params: string[]): T[] {
  const database = new DatabaseSync(path.join(lab.data, file), { readOnly: true });
  try {
    return database.prepare(sql).all(...params) as T[];
  } finally {
    database.close();
  }
}
