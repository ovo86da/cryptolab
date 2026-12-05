// Cuentas y transferencias en el navegador (T18).
// US-19 ❌10 y US-20 ❌3. Los E2E de US-18 ❌11 y ❌12 están en attack-page.spec.ts (T19):
// hace falta https://localhost:7199 para que sea el mismo sitio que la web.
// Cada prueba tiene su propio laboratorio con bases nuevas (support/fixtures.ts, RNF-06).
import { type Locator, type Page } from '@playwright/test';
import { expect, test } from '../support/fixtures';
import { Secret, TOTP } from 'otpauth';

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
    await expect(accountCard(page, carla.checking)).toContainText('USD 50,00');
    await openHistory(page, carla.checking);
    const debit = page.getByRole('row', { name: /Cargo/ });
    await expect(debit).toHaveCount(1);
    await expect(debit).toContainText('USD 50,00');

    // T18d: desde el menú lateral, Blazor navega sin recargar (navegación mejorada). La
    // hora del historial tiene que pasar igual a la del navegador (RNF-01) y no quedarse
    // en el texto de reserva en UTC que pinta el servidor.
    await page.getByRole('navigation', { name: 'Secciones' }).getByRole('link', { name: 'Movimientos' }).click();
    await page.getByRole('row').filter({ hasText: `•••• ${carla.checking.slice(-4)}` }).getByRole('link', { name: 'Historial' }).click();
    const time = page.getByRole('row', { name: /Cargo/ }).locator('time');
    await expect(time).not.toContainText('UTC');
    expect(await time.evaluate((element: HTMLTimeElement) =>
      element.textContent === new Intl.DateTimeFormat('es', { dateStyle: 'short', timeStyle: 'medium' })
        .format(new Date(element.dateTime)))).toBe(true);
  });
});

async function openHistory(page: Page, accountNumber: string): Promise<void> {
  await accountCard(page, accountNumber).getByRole('link', { name: 'Historial' }).click();
}

// Mis cuentas muestra cada cuenta en una tarjeta con el número enmascarado, "•••• 3746" (T18d).
function accountCard(page: Page, accountNumber: string): Locator {
  return page.getByRole('listitem').filter({ hasText: `•••• ${accountNumber.slice(-4)}` });
}

async function login(page: Page, person: typeof ana): Promise<void> {
  await page.goto('https://localhost:7102/login');
  await signIn(page, person);
  if (await page.getByText('el código de la app autenticadora no es válido.').isVisible()) {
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
