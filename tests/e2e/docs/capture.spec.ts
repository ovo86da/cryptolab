// Recorre las pantallas del laboratorio y guarda un PNG por pantalla en docs/site/img/.
// Usa el mismo arranque que las E2E (support/global-setup.ts y support/fixtures.ts): bases
// nuevas en una carpeta temporal, no el data/ de quien desarrolla. No forma parte de
// `npx playwright test`. Las tres capturas de Touch ID las aporta el instructor y no se
// regeneran aquí: el autenticador virtual no muestra ese diálogo.
import { readFileSync } from 'node:fs';
import { mkdir } from 'node:fs/promises';
import path from 'node:path';
import { expect, test } from '../support/fixtures';
import { repo } from '../support/lab';
import {
  confirm,
  identity,
  openPasskeys,
  reauthenticateWithTotp,
  addAuthenticator,
  receipt,
  reviewThirdParty,
  signInWithPassword,
  submitTotp,
  TotpClock,
  web,
} from '../support/bank';
import { ana, bruno, dora } from '../support/people';
import type { Page } from '@playwright/test';

const img = path.join(repo, 'docs', 'site', 'img');
const width = 1280;
const height = 800;

const shots = [
  'web-landing.png',
  'idp-login.png',
  'idp-home.png',
  'idp-register.png',
  'idp-totp.png',
  'web-home.png',
  'web-accounts.png',
  'web-security.png',
  'web-transfer.png',
  'web-own.png',
  'web-movements.png',
  'idp-passkeys.png',
  'idp-reauthenticate.png',
  'idp-passkeys-list.png',
  'idp-password.png',
  'idp-recovery.png',
  'idp-sessions.png',
  'web-confirm-50.png',
  'web-done.png',
  'web-history.png',
  'web-confirm-2000.png',
  'web-limit.png',
  'web-logout.png',
  'attack-home.png',
  'attack-csrf.png',
  'attack-clickjack.png',
  'attack-passkey.png',
  'idp-activate.png',
  'idp-lockout.png',
];

async function shot(page: Page, name: string): Promise<void> {
  await page.screenshot({
    path: path.join(img, name),
    animations: 'disabled',
    caret: 'hide',
  });
}

test('recorre las pantallas y deja PNG de 1280×800', async ({ page, browser, secrets }) => {
  test.setTimeout(240_000);
  page.setDefaultNavigationTimeout(20_000);
  page.setDefaultTimeout(20_000);
  await mkdir(img, { recursive: true });
  const totp = new TotpClock(ana.totp!);

  await page.goto(`${web}/`);
  await expect(page.getByRole('heading', { name: 'CryptoLab' })).toBeVisible();
  await shot(page, 'web-landing.png');

  await page.goto(`${web}/login`);
  await page.waitForURL(/localhost:7101\/Account\/Login/);
  await expect(page.getByRole('heading', { name: 'Iniciar sesión' })).toBeVisible();
  await shot(page, 'idp-login.png');

  await page.goto(`${identity}/`);
  await expect(page.getByRole('heading', { name: 'Servidor de identidad' })).toBeVisible();
  await shot(page, 'idp-home.png');

  await page.goto(`${identity}/Account/Register`);
  await expect(page.getByRole('heading', { name: 'Crear cuenta' })).toBeVisible();
  await shot(page, 'idp-register.png');

  await page.goto(`${web}/login`);
  await page.waitForURL(/localhost:7101\/Account\/Login/);
  await signInWithPassword(page, ana);
  await page.waitForURL(/\/Account\/LoginWith2fa/);
  await expect(page.getByRole('heading', { name: 'Código de la app autenticadora' })).toBeVisible();
  await shot(page, 'idp-totp.png');

  await submitTotp(page, await totp.next());
  // /login sin ReturnUrl vuelve a la portada con sesión, no a /accounts.
  await page.waitForURL(/https:\/\/localhost:7102\/(?!signin-oidc)/, { timeout: 20_000 });
  await expect(page.getByRole('heading', { name: 'Inicio' })).toBeVisible();
  await shot(page, 'web-home.png');
  await page.goto(`${web}/accounts`);
  await expect(page.getByRole('heading', { name: 'Mis cuentas' })).toBeVisible();
  await shot(page, 'web-accounts.png');

  await page.goto(`${web}/security`);
  await expect(page.getByRole('heading', { name: 'Seguridad' })).toBeVisible();
  await shot(page, 'web-security.png');

  await page.goto(`${web}/transfers/new`);
  await expect(page.getByRole('heading', { name: 'Transferir', exact: true })).toBeVisible();
  await shot(page, 'web-transfer.png');

  await page.goto(`${web}/transfers/own`);
  await expect(page.getByRole('heading', { name: 'Transferir entre mis cuentas' })).toBeVisible();
  await shot(page, 'web-own.png');

  await page.goto(`${web}/movements`);
  await expect(page.getByRole('heading', { name: 'Movimientos' })).toBeVisible();
  await shot(page, 'web-movements.png');

  await openPasskeys(page);
  await expect(page.getByRole('link', { name: 'Reautenticarme para agregar una passkey' })).toBeVisible();
  await shot(page, 'idp-passkeys.png');

  await page.getByRole('link', { name: 'Reautenticarme para agregar una passkey' }).click();
  await page.waitForURL(/\/Account\/Manage\/Reauthenticate/);
  await expect(page.getByRole('heading', { name: 'Confirma que eres tú' })).toBeVisible();
  await shot(page, 'idp-reauthenticate.png');
  await reauthenticateWithTotp(page, ana, totp);
  await page.waitForURL(/\/Account\/Manage\/Passkeys/);

  await addAuthenticator(page);
  await page.getByRole('button', { name: 'Agregar passkey' }).click();
  await page.waitForURL(/\/Account\/Manage\/RenamePasskey\//);
  await page.getByLabel('Nombre').fill('Mac de ana');
  await page.getByRole('button', { name: 'Continuar' }).click();
  await expect(page.getByRole('cell', { name: 'Mac de ana' })).toBeVisible();
  await shot(page, 'idp-passkeys-list.png');

  await page.goto(`${web}/security`);
  await page.getByRole('link', { name: 'Contraseña' }).click();
  await page.waitForURL(/\/Account\/Manage\/ChangePassword/);
  await expect(page.getByRole('heading', { name: 'Cambiar la contraseña' })).toBeVisible();
  await shot(page, 'idp-password.png');

  await page.goto(`${web}/security`);
  await page.getByRole('link', { name: 'Códigos de recuperación' }).click();
  await page.waitForURL(/\/Account\/Manage\/GenerateRecoveryCodes/);
  await expect(page.getByRole('heading', { name: 'Códigos de recuperación' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Reautenticarme para regenerar los códigos' })).toBeVisible();
  await shot(page, 'idp-recovery.png');

  await page.goto(`${web}/security`);
  await page.getByRole('link', { name: 'Sesiones' }).click();
  await page.waitForURL(/\/Account\/Manage\/CloseOtherSessions/);
  await expect(page.getByRole('heading', { name: 'Cerrar las demás sesiones' })).toBeVisible();
  await shot(page, 'idp-sessions.png');

  await reviewThirdParty(page, bruno.checking.number, '50,00');
  await expect(page.getByText('Br*** T.')).toBeVisible();
  await expect(page.getByText('USD 50,00')).toBeVisible();
  await shot(page, 'web-confirm-50.png');
  await confirm(page);
  await expect(await receipt(page)).toContainText('La transferencia se hizo.');
  await shot(page, 'web-done.png');

  await page.goto(`${web}/accounts/${ana.checking.id}`);
  await expect(page.getByRole('heading', { name: 'Historial' })).toBeVisible();
  await expect(page.getByRole('row', { name: /Cargo/ })).toHaveCount(1);
  await shot(page, 'web-history.png');

  await reviewThirdParty(page, bruno.checking.number, '2.000,00');
  await expect(page.getByText('te pedirá que confirmes que eres tú')).toBeVisible();
  await shot(page, 'web-confirm-2000.png');
  await page.goto(`${web}/accounts`);

  await reviewThirdParty(page, bruno.checking.number, '6.000,00');
  await confirm(page);
  await expect(await receipt(page)).toContainText('Superas el límite de USD 5.000 por transferencia a un tercero.');
  await shot(page, 'web-limit.png');

  await page.goto(`${web}/logout/confirm`);
  await expect(page.getByRole('heading', { name: '¿Cerrar la sesión?' })).toBeVisible();
  await shot(page, 'web-logout.png');

  await page.goto('https://localhost:7199/');
  await expect(page.getByRole('heading', { name: 'Página de ataque' })).toBeVisible();
  await shot(page, 'attack-home.png');
  await page.goto('https://localhost:7199/csrf.html');
  await expect(page.getByText('SITIO ATACANTE')).toBeVisible();
  await shot(page, 'attack-csrf.png');
  await page.goto('https://localhost:7199/clickjacking.html');
  await expect(page.getByText('SITIO ATACANTE')).toBeVisible();
  await shot(page, 'attack-clickjack.png');
  await page.goto('https://localhost:7199/passkey.html');
  await expect(page.getByRole('button', { name: 'Entrar con passkey' })).toBeVisible();
  await shot(page, 'attack-passkey.png');

  // El contexto de ana ya tiene su passkey en el autenticador virtual. La página de
  // inicio pide la passkey con conditional UI y ese autenticador la completa solo:
  // borrar las cookies no basta, porque la credencial no es una cookie. Dora y el
  // bloqueo van en un contexto limpio, sin autenticador (RF-12, RS-04).
  const clean = await browser.newContext({
    viewport: { width, height },
    deviceScaleFactor: 1,
    colorScheme: 'light',
  });
  const other = await clean.newPage();
  other.setDefaultNavigationTimeout(20_000);
  other.setDefaultTimeout(20_000);
  try {
    await other.goto(`${web}/login`);
    await other.waitForURL(/localhost:7101\/Account\/Login(?:\?|#|$)/);
    await signInWithPassword(other, dora);
    await other.waitForURL(/\/Account\/ActivateTotp/);
    await expect(other.getByRole('heading', { name: 'Activa la app autenticadora' })).toBeVisible();
    const key = (await other.locator('#totp-key').innerText()).replace(/\s/g, '');
    secrets.add('semilla de la activación de dora', key);
    // La clave y el QR son de esta base temporal. No van al repositorio.
    await other.locator('#totp-key').evaluate((node) => {
      node.textContent = '(oculta en la captura)';
    });
    await other.getByRole('img', { name: 'Código QR de la clave TOTP' }).evaluate((node) => {
      node.replaceChildren();
      node.textContent = 'El QR se ve en tu pantalla y no se guarda en la captura.';
    });
    await shot(other, 'idp-activate.png');

    for (let attempt = 0; attempt < 5; attempt++) {
      await other.goto(`${identity}/Account/Login`);
      await other.locator('#Input\\.Email').fill(bruno.email);
      await other.locator('#Input\\.Password').fill('clave-que-no-es');
      await other.getByRole('button', { name: 'Entrar', exact: true }).click();
    }
    await other.waitForURL(/\/Account\/Lockout/);
    await expect(other.getByRole('heading', { name: 'Cuenta bloqueada' })).toBeVisible();
    await shot(other, 'idp-lockout.png');
  } finally {
    await clean.close();
  }

  for (const name of shots) {
    const file = path.join(img, name);
    const bytes = readFileSync(file);
    expect(bytes.readUInt32BE(16), name).toBe(width);
    expect(bytes.readUInt32BE(20), name).toBe(height);
  }
});
