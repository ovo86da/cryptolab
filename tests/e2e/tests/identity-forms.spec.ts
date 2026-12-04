// Formularios del servidor de identidad que usan AuthLayout, enviados por el navegador (T18c).
// Las pruebas de integración arman el POST a mano con un solo token antiforgery; aquí
// el formulario sale tal como Blazor lo pinta. Así apareció el fallo de la
// reautenticación: el EditForm ya trae su token y la página agregaba otro, y el
// servidor recibía dos valores en __RequestVerificationToken (RS-53).
//
// La persona es dora: es la única sembrada sin TOTP y ninguna otra prueba la usa
// (RNF-06). Ana, Bruno y Carla son de transfers.spec.ts, que corre en paralelo, y
// un código TOTP solo vale una vez por persona (RS-06).
import { expect, test, type Browser, type CDPSession, type Page } from '@playwright/test';
import { Secret, TOTP } from 'otpauth';

const dora = {
  email: 'dora@cryptolab.test',
  password: 'Dora-Laboratorio-1',
};

const antiforgeryError = 'A valid antiforgery token was not provided with the request';

test.describe('formularios del servidor de identidad', () => {
  test.describe.configure({ mode: 'serial', timeout: 120_000 });

  test('inicio, TOTP, reautenticación, passkey y código de recuperación desde el navegador', async ({ page, browser }) => {
    // Simula a una persona real: cada formulario se envía con el botón, sin armar
    // el POST. Si un formulario lleva el token antiforgery mal, el servidor responde
    // 400 con el mensaje de antiforgery y la prueba falla en ese paso.
    const totp = new TotpClock();
    let recoveryCodes: string[] = [];

    await test.step('inicio con contraseña y activación del TOTP', async () => {
      await page.goto('https://localhost:7102/login');
      await page.waitForURL(/localhost:7101\/Account\/Login/);
      await fillLogin(page);
      await page.waitForURL(/\/Account\/ActivateTotp/);
      totp.secret = (await page.locator('#totp-key').innerText()).replace(/\s/g, '');
      await page.getByRole('textbox', { name: 'Código', exact: true }).fill(totp.next());
      await page.getByRole('button', { name: 'Activar' }).click();
      await expectNoAntiforgeryError(page);
      await expect(page.getByText('La app autenticadora quedó activa.')).toBeVisible();
      recoveryCodes = await page.locator('code.recovery-code').allInnerTexts();
      expect(recoveryCodes.length).toBeGreaterThanOrEqual(2);
    });

    await test.step('la web abre sesión con la del servidor de identidad', async () => {
      await page.goto('https://localhost:7102/login');
      await page.waitForURL(/https:\/\/localhost:7102\/(?!signin-oidc)/, { timeout: 20_000 });
    });

    await test.step('el código TOTP del inicio en otro navegador', async () => {
      // Otra sesión sin cookies: con el TOTP ya activo, el inicio pasa por LoginWith2fa.
      await withFreshPage(browser, async (other) => {
        await other.goto('https://localhost:7101/Account/Login');
        await fillLogin(other);
        await other.waitForURL(/\/Account\/LoginWith2fa/);
        await other.getByRole('textbox', { name: 'Código', exact: true }).fill(totp.next());
        await other.getByRole('button', { name: 'Entrar', exact: true }).click();
        await expectNoAntiforgeryError(other);
        await expect(other).not.toHaveURL(/\/Account\/(Login|LoginWith2fa)/);
      });
    });

    await test.step('reautenticación con contraseña y TOTP para agregar una passkey', async () => {
      // El recorrido del fallo: Seguridad → Passkeys → reautenticarse → agregar.
      await page.goto('https://localhost:7102/security');
      await page.getByRole('link', { name: 'Passkeys' }).click();
      await page.waitForURL(/localhost:7101\/Account\/Manage\/Passkeys/);
      await page.getByRole('link', { name: 'Reautenticarme para agregar una passkey' }).click();
      await page.waitForURL(/\/Account\/Manage\/Reauthenticate/);
      await page.getByLabel('Contraseña').fill(dora.password);
      await expectOneTokenPerForm(page);
      await page.getByLabel('Código de la app autenticadora').fill(totp.next());
      await page.getByRole('button', { name: 'Reautenticarme', exact: true }).click();
      await expectNoAntiforgeryError(page);
      await page.waitForURL(/\/Account\/Manage\/Passkeys/);

      const authenticator = await addAuthenticator(page);
      await page.getByRole('button', { name: 'Agregar passkey' }).click();
      await page.waitForURL(/\/Account\/Manage\/RenamePasskey\//);
      await page.getByLabel('Nombre').fill('Llave de la prueba');
      await page.getByRole('button', { name: 'Continuar' }).click();
      await expectNoAntiforgeryError(page);
      await expect(page.getByRole('cell', { name: 'Llave de la prueba' })).toBeVisible();
      // Con la passkey ya creada, la mediación condicional de la reautenticación la usaría
      // sola y no pasaríamos por la contraseña (POC 0001, sorpresa S6).
      await authenticator.stopPresence();
    });

    await test.step('reautenticación con contraseña y código de recuperación para eliminarla', async () => {
      // DeletePasskey tenía el mismo token duplicado que la reautenticación.
      await page.getByRole('row', { name: /Llave de la prueba/ }).getByRole('link', { name: 'Eliminar' }).click();
      await page.getByRole('link', { name: 'Reautenticarme' }).click();
      await page.waitForURL(/\/Account\/Manage\/Reauthenticate/);
      await page.getByLabel('Contraseña').fill(dora.password);
      await page.getByLabel('Código de recuperación').fill(recoveryCodes[0]);
      await page.getByRole('button', { name: 'Reautenticarme', exact: true }).click();
      await expectNoAntiforgeryError(page);
      await page.waitForURL(/\/Account\/Manage\/DeletePasskey\//);
      await expectOneTokenPerForm(page);
      await page.getByRole('button', { name: 'Eliminar' }).click();
      await expectNoAntiforgeryError(page);
      await page.waitForURL(/\/Account\/Manage\/Passkeys/);
      await expect(page.getByRole('cell', { name: 'Llave de la prueba' })).toHaveCount(0);
    });

    await test.step('inicio con un código de recuperación en otro navegador', async () => {
      await withFreshPage(browser, async (other) => {
        await other.goto('https://localhost:7101/Account/Login');
        await fillLogin(other);
        await other.waitForURL(/\/Account\/LoginWith2fa/);
        await other.getByRole('link', { name: 'Entrar con un código de recuperación' }).click();
        await other.waitForURL(/\/Account\/LoginWithRecoveryCode/);
        await other.getByLabel('Código de recuperación').fill(recoveryCodes[1]);
        await other.getByRole('button', { name: 'Entrar', exact: true }).click();
        await expectNoAntiforgeryError(other);
        await expect(other).not.toHaveURL(/\/Account\/(Login|LoginWith2fa|LoginWithRecoveryCode)/);
      });
    });

    await test.step('desde passkeys, volver al banco y cerrar sesión hasta la portada', async () => {
      // La barra de gestión lleva al origen configurado de la web (CryptoLab:WebOrigin).
      await page.waitForURL(/localhost:7101\/Account\/Manage\/Passkeys/);
      await page.getByRole('link', { name: 'Volver al banco' }).click();
      await page.waitForURL('https://localhost:7102/');
      await expect(page.getByRole('heading', { name: 'Inicio' })).toBeVisible();
      await expect(page.getByText('Dora Vargas')).toBeVisible();

      // "Cerrar sesión" del servidor de identidad no cierra allí: lleva al cierre de la
      // web (T17), que revoca los tokens y pasa por /connect/endsession.
      await page.goto('https://localhost:7102/security');
      await page.getByRole('link', { name: 'Passkeys' }).click();
      await page.waitForURL(/localhost:7101\/Account\/Manage\/Passkeys/);
      await page.getByRole('link', { name: 'Cerrar sesión' }).click();
      await page.waitForURL('https://localhost:7102/logout/confirm');
      await page.getByRole('button', { name: 'Sí, cerrar sesión' }).click();
      await expectNoAntiforgeryError(page);
      await page.waitForURL('https://localhost:7102/');
      await expect(page.getByRole('heading', { name: 'CryptoLab' })).toBeVisible();
      await expect(page.getByRole('link', { name: 'Iniciar sesión' })).toBeVisible();

      // Las dos sesiones quedaron cerradas: el servidor de identidad pide entrar otra vez.
      await page.goto('https://localhost:7101/Account/Manage/Passkeys');
      await page.waitForURL(/localhost:7101\/Account\/Login/);
    });
  });
});

async function fillLogin(page: Page): Promise<void> {
  await page.locator('#Input\\.Email').fill(dora.email);
  await page.locator('#Input\\.Password').fill(dora.password);
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();
  await expectNoAntiforgeryError(page);
}

async function expectNoAntiforgeryError(page: Page): Promise<void> {
  await page.waitForLoadState();
  await expect(page.getByText(antiforgeryError)).toHaveCount(0);
}

async function expectOneTokenPerForm(page: Page): Promise<void> {
  // Dos campos __RequestVerificationToken en un formulario llegan como dos valores
  // y el servidor rechaza el envío. El mensaje dice cuál formulario los repite.
  for (const form of await page.locator('form[method="post"]').all()) {
    const handler = await form.locator('input[name="_handler"]').getAttribute('value', { timeout: 1_000 }).catch(() => '(sin nombre)');
    await expect(form.locator('input[name="__RequestVerificationToken"]'), `formulario ${handler}`).toHaveCount(1);
  }
}

async function withFreshPage(browser: Browser, action: (page: Page) => Promise<void>): Promise<void> {
  const context = await browser.newContext();
  try {
    await action(await context.newPage());
  } finally {
    await context.close();
  }
}

async function addAuthenticator(page: Page): Promise<{ stopPresence(): Promise<void> }> {
  const cdp: CDPSession = await page.context().newCDPSession(page);
  await cdp.send('WebAuthn.enable');
  const added = await cdp.send('WebAuthn.addVirtualAuthenticator', {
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
    stopPresence: async () => {
      await cdp.send('WebAuthn.setAutomaticPresenceSimulation', { authenticatorId: added.authenticatorId, enabled: false });
    },
  };
}

/**
 * Da un código de un paso que el servidor todavía no vio. El servidor acepta el paso
 * anterior, el actual y el siguiente, y no vuelve a uno ya usado (RS-06): la prueba
 * avanza un paso por código en lugar de esperar 30 s.
 */
class TotpClock {
  secret = '';
  private lastStep = -Infinity;

  next(): string {
    const now = Math.floor(Date.now() / 1000 / 30);
    const step = Math.max(this.lastStep + 1, now - 1);
    if (step > now + 1) {
      throw new Error('No quedan pasos TOTP sin usar en la ventana del servidor.');
    }

    this.lastStep = step;
    return new TOTP({
      secret: Secret.fromBase32(this.secret),
      algorithm: 'SHA1',
      digits: 6,
      period: 30,
    }).generate({ timestamp: step * 30 * 1000 });
  }
}
