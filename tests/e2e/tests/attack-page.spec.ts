// Página de ataque de la demostración (T19), abierta desde sus dos direcciones:
// https://localhost:7199 es el mismo sitio que el banco (otro origen) y
// http://127.0.0.1:7198 es otro sitio. US-18 ❌11 y ❌12; US-02 ❌5 y ❌6.
//
// Corre en el proyecto attack-page, después de las demás specs (playwright.config.ts):
// usa a ana, carla y bruno, que ellas ya usaron, y pide los códigos TOTP en pasos
// posteriores a los suyos (RS-06).
import { expect, test, type CDPSession, type Locator, type Page } from '@playwright/test';
import { Secret, TOTP } from 'otpauth';
import { setTimeout as delay } from 'node:timers/promises';

const ana = {
  email: 'ana@cryptolab.test',
  password: 'Ana-Laboratorio-1',
  totp: 'AAAAAAAABBBBBBBBCCCCCCCCDDDDDDDD',
  checking: '4819203746',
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
};

type Person = typeof bruno;

const sessionCookie = '__Host-cryptolab-web=';

test.describe('página de ataque', () => {
  test.describe.configure({ mode: 'serial', timeout: 240_000 });

  test('CSRF: desde el mismo sitio lo frena el antiforgery; desde otro sitio, SameSite', async ({ page }) => {
    // US-18 ❌11. ana tiene la sesión iniciada y abre la página de ataque, que envía a la
    // web un POST de transferencia de USD 50 a bruno sin el token antiforgery. Se hace
    // desde las dos direcciones para mostrar qué control actúa en cada una. En ninguna
    // hay movimiento.
    await login(page, ana, new TotpClock(ana.totp));
    await page.goto('https://localhost:7102/accounts');
    const balanceBefore = await accountCard(page, ana.checking).innerText();

    await test.step('desde https://localhost:7199 la cookie viaja y la web responde 400 por el antiforgery', async () => {
      // Mismo sitio: el puerto no cuenta para SameSite (RFC 6265bis), así que el navegador
      // envía la cookie de sesión. Lo frena el token antiforgery (RS-53). La respuesta va
      // vacía: es la de RejectInvalidAntiforgery, no el 400 con texto del endpoint, que
      // solo se alcanzaría con el token bien.
      await page.goto('https://localhost:7199/csrf.html');
      await expectAttackerBanner(page);
      await expect(lesson(page, 'token antiforgery')).toBeVisible();
      await expect(lesson(page, 'SameSite=Lax')).toBeHidden();

      const attack = await submitCsrf(page);
      console.log(`CSRF desde 7199: ${attack.status}, cookie de sesión enviada: ${attack.cookie.includes(sessionCookie)}`);
      expect(attack.cookie).toContain(sessionCookie);
      expect(attack.status).toBe(400);
      expect(attack.body).toBe('');
    });

    await test.step('desde http://127.0.0.1:7198 el navegador no envía la cookie (SameSite=Lax)', async () => {
      // Otro sitio: una cookie Lax no acompaña a un POST de otro sitio. La web recibe la
      // petición sin sesión y la manda a iniciar sesión; no llega al endpoint.
      await page.goto('http://127.0.0.1:7198/csrf.html');
      await expectAttackerBanner(page);
      await expect(lesson(page, 'SameSite=Lax')).toBeVisible();
      await expect(lesson(page, 'token antiforgery')).toBeHidden();

      const attack = await submitCsrf(page);
      console.log(`CSRF desde 7198: ${attack.status} → ${attack.location.split('?')[0]}, cookie de sesión enviada: ${attack.cookie.includes(sessionCookie)}`);
      expect(attack.cookie).not.toContain(sessionCookie);
      expect(attack.status).toBe(302);
      expect(attack.location).toMatch(/^https:\/\/localhost:7101\/connect\/authorize\?/);
    });

    await test.step('ana no tiene movimientos y el saldo sigue igual', async () => {
      await page.goto('https://localhost:7102/accounts');
      expect(await accountCard(page, ana.checking).innerText()).toBe(balanceBefore);
      await accountCard(page, ana.checking).getByRole('link', { name: 'Historial' }).click();
      await expect(page.getByText('Esta cuenta no tiene movimientos.')).toBeVisible();
    });
  });

  test('clickjacking: el señuelo confirma en un sitio sin protección y no en CryptoLab', async ({ page }) => {
    // US-18 ❌12. carla deja una transferencia de USD 50 en la confirmación y abre la
    // página de ataque, que pone el mismo señuelo sobre dos iframes invisibles.
    //
    // Sin protección: la pantalla simulada de la página de ataque no envía frame-ancestors
    // ni X-Frame-Options. El navegador la pinta y el clic en el señuelo cae en su botón
    // "Confirmar". Es el ataque funcionando, contra un sitio ficticio que no mueve dinero.
    //
    // CryptoLab: la web responde 200 (la cookie viaja: es el mismo sitio), pero con
    // frame-ancestors 'none' y X-Frame-Options: DENY (RS-54), y el navegador no la pinta.
    // H1 de la revisión de T18 pedía que el aviso de la consola nombrara /transfers/confirm.
    // Chromium 1255 solo nombra el origen ("Framing 'https://localhost:7102/' violates..."):
    // la ruta se afirma en la respuesta del iframe y el origen en el aviso (decidido en T19).
    await login(page, carla, new TotpClock(carla.totp));
    await reviewThirdParty(page, '50,00');

    const browserLog: string[] = [];
    const cdp: CDPSession = await page.context().newCDPSession(page);
    cdp.on('Log.entryAdded', ({ entry }) => browserLog.push(entry.text));
    await cdp.send('Log.enable');
    page.on('console', (message) => browserLog.push(message.text()));

    const framedBank = page.waitForResponse((response) =>
      response.url() === 'https://localhost:7102/transfers/confirm' && response.frame() !== page.mainFrame());
    const framedFake = page.waitForResponse('https://localhost:7199/vulnerable/confirm.html');
    await page.goto('https://localhost:7199/clickjacking.html');
    await expectAttackerBanner(page);
    await expect(lesson(page, "frame-ancestors 'none'")).toBeVisible();

    const unprotected = page.getByRole('region', { name: 'Contra un sitio sin protección' });
    const bank = page.getByRole('region', { name: 'Contra CryptoLab' });

    await test.step('los dos iframes empiezan invisibles, como en un ataque real', async () => {
      for (const panel of [unprotected, bank]) {
        await expect(panel.getByRole('slider', { name: 'Opacidad del iframe' })).toHaveValue('0');
        await expect(panel.locator('iframe')).toHaveCSS('opacity', '0');
      }

      // La barra revela el iframe en clase.
      await unprotected.getByRole('slider', { name: 'Opacidad del iframe' }).fill('1');
      await expect(unprotected.locator('iframe')).toHaveCSS('opacity', '1');
      await unprotected.getByRole('slider', { name: 'Opacidad del iframe' }).fill('0');
      await expect(unprotected.locator('iframe')).toHaveCSS('opacity', '0');
    });

    await test.step('sin protección: el iframe muestra "Confirmar" y el clic en el señuelo lo activa', async () => {
      const response = await framedFake;
      const headers = await response.allHeaders();
      expect(headers['content-security-policy']).toBeUndefined();
      expect(headers['x-frame-options']).toBeUndefined();

      const fake = page.frameLocator('#unprotected-frame');
      await expect(fake.getByText('Sitio ficticio sin protección — material del curso')).toBeVisible();
      await expect(fake.getByRole('button', { name: 'Confirmar' })).toBeVisible();

      // El clic va al centro del señuelo, con el ratón, como el de una persona: el
      // señuelo tiene pointer-events: none y el clic lo recibe lo que está debajo.
      const bait = await unprotected.getByText('¡Juega y gana!').boundingBox();
      expect(bait).not.toBeNull();
      await page.mouse.click(bait!.x + bait!.width / 2, bait!.y + bait!.height / 2);
      await expect(fake.getByText('Transferencia enviada (simulada)')).toBeVisible();
    });

    await test.step('CryptoLab: /transfers/confirm responde 200 con las cabeceras y no se pinta', async () => {
      const response = await framedBank;
      const headers = await response.allHeaders();
      console.log(`iframe /transfers/confirm: ${response.status()}, CSP ${headers['content-security-policy']}, XFO ${headers['x-frame-options']}`);
      expect(response.status()).toBe(200);
      expect(headers['content-security-policy']).toBe("frame-ancestors 'none'");
      expect(headers['x-frame-options']).toBe('DENY');

      // Chromium reemplaza el documento bloqueado por su página de error: no queda la
      // confirmación ni su botón dentro del iframe.
      const frame = await (await bank.locator('iframe').elementHandle())?.contentFrame();
      expect(frame).toBeDefined();
      await expect.poll(() => frame?.url()).toBe('chrome-error://chromewebdata/');
      await expect(page.frameLocator('#bank-frame').getByRole('button', { name: 'Confirmar' })).toHaveCount(0);

      // El mismo clic en el señuelo no confirma nada en CryptoLab.
      const bait = await bank.getByText('¡Juega y gana!').boundingBox();
      expect(bait).not.toBeNull();
      await page.mouse.click(bait!.x + bait!.width / 2, bait!.y + bait!.height / 2);

      await expect.poll(() => browserLog.find((text) =>
        text.includes("'https://localhost:7102/'") && text.includes("frame-ancestors 'none'"))).toBeDefined();
      console.log(`consola: ${browserLog.find((text) => text.includes('frame-ancestors'))}`);
    });

    await test.step('la transferencia de carla sigue sin confirmar', async () => {
      // La confirmación sigue en el borrador: la página de confirmación aún la ofrece.
      await page.goto('https://localhost:7102/transfers/confirm');
      await expect(page.getByRole('button', { name: 'Confirmar' })).toBeVisible();
    });
  });

  test('passkey pedida desde la página de ataque: origin rechazado en 7199, no ofrecida en 7198', async ({ page }) => {
    // US-02 ❌5 y ❌6. bruno registra una passkey de localhost en el autenticador virtual.
    // Desde https://localhost:7199 el navegador la firma (el RP ID localhost vale en
    // cualquier puerto) y el relay de la página de ataque la reenvía al servidor de
    // identidad con un challenge de verdad: se rechaza por el origin (RS-12). Desde
    // http://127.0.0.1:7198 el navegador no la ofrece. Al final, la misma passkey abre
    // sesión en el origin correcto: el rechazo se debió al origin, no a la credencial.
    const totp = new TotpClock(bruno.totp);
    await login(page, bruno, totp);
    await registerPasskey(page, bruno, totp);

    await test.step('desde https://localhost:7199 el servidor de identidad rechaza la respuesta por el origin', async () => {
      await page.goto('https://localhost:7199/passkey.html');
      await expectAttackerBanner(page);
      await expect(lesson(page, 'https://localhost:7101')).toBeVisible();

      const submitted = page.waitForResponse('https://localhost:7199/relay/submit');
      await page.getByRole('button', { name: 'Entrar con passkey' }).click();
      const answer = await (await submitted).json() as { accepted: boolean; status: number; detail: string };
      console.log(`relay desde 7199: ${JSON.stringify(answer)}`);
      expect(answer.accepted).toBe(false);
      // 200 con el formulario y su error: pasó el antiforgery del atacante y falló el inicio con passkey.
      expect(answer.status).toBe(200);
      expect(answer.detail).toBe('El servidor de identidad respondió: «Error: no se pudo iniciar sesión.»');
      await expect(page.getByText('El origin dentro de la respuesta es https://localhost:7199.')).toBeVisible();
      await expect(page.getByText('El servidor de identidad rechazó la passkey: el origin no es el suyo.')).toBeVisible();
    });

    await test.step('desde http://127.0.0.1:7198 el navegador no ofrece la passkey', async () => {
      // Por verificar de T19: http://127.0.0.1 es un contexto seguro en Chromium, así que
      // la API de WebAuthn existe y el corte es por el RP ID, no por el esquema.
      const relayed: string[] = [];
      page.on('request', (request) => {
        if (request.url().endsWith('/relay/submit')) {
          relayed.push(request.url());
        }
      });
      await page.goto('http://127.0.0.1:7198/passkey.html');
      await expectAttackerBanner(page);
      expect(await page.evaluate(() => window.isSecureContext)).toBe(true);
      await expect(lesson(page, 'desde una IP')).toBeVisible();

      await page.getByRole('button', { name: 'Entrar con passkey' }).click();
      await expect(page.getByText('El navegador no ofreció la passkey (SecurityError).')).toBeVisible();
      expect(relayed).toEqual([]);
    });

    await test.step('la misma passkey abre sesión en https://localhost:7101', async () => {
      // Control: con la mediación condicional, la página de inicio usa la passkey sola
      // (POC 0001, sorpresa S6). Si no lo hace, se pulsa el botón.
      await page.goto('https://localhost:7101/Account/Login');
      const leftLogin = (url: URL) => !url.pathname.startsWith('/Account/Login');
      try {
        await page.waitForURL(leftLogin, { timeout: 5_000 });
      } catch {
        await page.getByRole('button', { name: 'Entrar con passkey' }).click();
        await page.waitForURL(leftLogin);
      }

      await expect(page.getByText('Error: no se pudo iniciar sesión.')).toHaveCount(0);
    });
  });
});

async function expectAttackerBanner(page: Page): Promise<void> {
  await expect(page.getByText('SITIO ATACANTE')).toBeVisible();
  await expect(page.getByText('Material del curso CryptoLab')).toBeVisible();
}

// El párrafo "Qué lo frena" de la dirección por la que se abrió la página.
function lesson(page: Page, text: string): Locator {
  return page.getByRole('region', { name: 'Qué intenta y qué lo frena' })
    .locator('p', { hasText: 'Qué lo frena' })
    .filter({ hasText: text });
}

async function submitCsrf(page: Page): Promise<{ status: number; cookie: string; location: string; body: string }> {
  const responded = page.waitForResponse((response) =>
    response.url() === 'https://localhost:7102/transfers' && response.request().method() === 'POST');
  await page.getByRole('button', { name: 'Reclamar mi premio' }).click();
  const response = await responded;
  const sent = await response.request().allHeaders();
  const received = await response.allHeaders();
  const body = response.status() === 400 ? await response.text() : '';
  return {
    status: response.status(),
    cookie: sent['cookie'] ?? '',
    location: received['location'] ?? '',
    body,
  };
}

// Mis cuentas muestra cada cuenta en una tarjeta con el número enmascarado (T18d).
function accountCard(page: Page, accountNumber: string): Locator {
  return page.getByRole('listitem').filter({ hasText: `•••• ${accountNumber.slice(-4)}` });
}

async function login(page: Page, person: Person, totp: TotpClock): Promise<void> {
  await page.goto('https://localhost:7102/login');
  await page.locator('#Input\\.Email').waitFor();
  await page.locator('#Input\\.Email').fill(person.email);
  await page.locator('#Input\\.Password').fill(person.password);
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();
  await page.locator('#Input\\.TwoFactorCode').fill(await totp.next());
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();
  await page.waitForURL(/https:\/\/localhost:7102\/(?!signin-oidc)/, { timeout: 20_000 });
}

async function reviewThirdParty(page: Page, amount: string): Promise<void> {
  await page.goto('https://localhost:7102/transfers/third-party');
  await page.getByLabel('Número de cuenta').fill('7350192846');
  await page.getByLabel('Monto').fill(amount);
  await page.getByRole('button', { name: 'Revisar' }).click();
  await expect(page.getByRole('heading', { name: 'Confirmar transferencia' })).toBeVisible();
}

async function registerPasskey(page: Page, person: Person, totp: TotpClock): Promise<void> {
  // El recorrido de identity-forms.spec.ts: Seguridad → Passkeys → reautenticarse → agregar.
  await page.goto('https://localhost:7102/security');
  await page.getByRole('link', { name: 'Passkeys' }).click();
  await page.waitForURL(/localhost:7101\/Account\/Manage\/Passkeys/);
  await page.getByRole('link', { name: 'Reautenticarme para agregar una passkey' }).click();
  await page.waitForURL(/\/Account\/Manage\/Reauthenticate/);
  await page.getByLabel('Contraseña').fill(person.password);
  await page.getByLabel('Código de la app autenticadora').fill(await totp.next());
  await page.getByRole('button', { name: 'Reautenticarme', exact: true }).click();
  await page.waitForURL(/\/Account\/Manage\/Passkeys/);

  await addAuthenticator(page);
  await page.getByRole('button', { name: 'Agregar passkey' }).click();
  await page.waitForURL(/\/Account\/Manage\/RenamePasskey\//);
  await page.getByLabel('Nombre').fill('Llave de la página de ataque');
  await page.getByRole('button', { name: 'Continuar' }).click();
  await expect(page.getByRole('cell', { name: 'Llave de la página de ataque' })).toBeVisible();
}

async function addAuthenticator(page: Page): Promise<void> {
  const cdp: CDPSession = await page.context().newCDPSession(page);
  await cdp.send('WebAuthn.enable');
  await cdp.send('WebAuthn.addVirtualAuthenticator', {
    options: {
      protocol: 'ctap2',
      transport: 'internal',
      hasResidentKey: true,
      hasUserVerification: true,
      isUserVerified: true,
      automaticPresenceSimulation: true,
    },
  });
}

/**
 * Códigos TOTP de pasos que el servidor todavía no vio. Las otras specs usaron, como mucho,
 * el paso actual de su momento: se empieza en el siguiente al de ahora. El servidor acepta
 * hasta un paso adelante y nunca uno anterior al último aceptado (RS-06); si el siguiente
 * todavía no entra en la ventana, se espera a que entre.
 */
class TotpClock {
  private lastStep = currentStep();

  constructor(private readonly secret: string) {}

  async next(): Promise<string> {
    const step = this.lastStep + 1;
    while (step > currentStep() + 1) {
      await delay(1_000);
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

function currentStep(): number {
  return Math.floor(Date.now() / 1000 / 30);
}
