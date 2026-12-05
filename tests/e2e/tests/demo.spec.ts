// Recorrido de la demostración en clase (T20, S-2): un E2E por fila de la tabla
// "Demostración en clase" de los requisitos, en el mismo orden. Cada prueba tiene su
// laboratorio con bases nuevas (support/fixtures.ts): sus personas no traen historia de
// otra prueba (RNF-06). Al terminar, el fixture revisa que la consola de los tres
// componentes no tenga contraseñas, semillas ni los secretos que la prueba vio (RS-39).
//
// Filas que ya tienen su E2E en otra spec, y no se repiten aquí:
// - "Página en otro origin de localhost" y "Página en https://127.0.0.1:<puerto>":
//   attack-page.spec.ts, prueba de la passkey (T19, US-02 ❌5 y ❌6). La segunda va por
//   http://127.0.0.1:7198 (decidido en T19); passkeys.spec.ts la repite sin la app.
// - "Doble clic": transfers.spec.ts, "dos envíos de confirmar dejan un solo movimiento"
//   (US-20 ❌3). Aquí está la otra mitad de la fila: la misma clave dos veces en la API.
//
// La passkey es la del autenticador virtual de Chromium (RNF-06). Touch ID y Safari no
// se pueden automatizar: la guía del instructor los comprueba a mano.
import { cp, writeFile } from 'node:fs/promises';
import { randomBytes, randomUUID } from 'node:crypto';
import path from 'node:path';
import { expect, test } from '../support/fixtures';
import {
  accessToken,
  accountCard,
  apiClient,
  api,
  confirm,
  debits,
  identity,
  login,
  logout,
  openPasskeys,
  postTransfer,
  queryDatabase,
  receipt,
  registerPasskey,
  reviewThirdParty,
  signInWithPassword,
  stepUpWithPasskey,
  stepUpWithTotp,
  submitTotp,
  TotpClock,
  totpAt,
  usePasskey,
  web,
} from '../support/bank';
import { Lab } from '../support/lab';
import { ana, bruno, carla, dora } from '../support/people';

const totpError = 'Error: el código de la app autenticadora no es válido.';
const loginError = 'Error: no se pudo iniciar sesión.';
const stepUpRedirect = /https:\/\/localhost:7101\/Account\/Login/;

test.describe('demostración en clase', () => {
  test('ana entra con contraseña y TOTP; la contraseña sola no basta', async ({ page }) => {
    // RF-06, RF-07. Con la contraseña bien escrita, el servidor de identidad pide el
    // código y todavía no hay sesión: ni la gestión de la cuenta ni la web la aceptan.
    const totp = new TotpClock(ana.totp!);
    await page.goto(`${web}/login`);
    await signInWithPassword(page, ana);
    await page.waitForURL(/\/Account\/LoginWith2fa/);

    // Sin el código no hay sesión: la gestión de la cuenta y la web vuelven al inicio
    // (al formulario del código, mientras la contraseña aceptada siga pendiente).
    for (const protectedPage of [`${identity}/Account/Manage`, `${web}/accounts`]) {
      await page.goto(protectedPage);
      await page.waitForURL(/localhost:7101\/Account\/(Login|LoginWith2fa)\b/);
      console.log(`${protectedPage} → ${new URL(page.url()).pathname}`);
      await expect(page.getByRole('heading', { name: 'Mis cuentas' })).toHaveCount(0);
    }

    if (!page.url().includes('/Account/LoginWith2fa')) {
      await signInWithPassword(page, ana);
      await page.waitForURL(/\/Account\/LoginWith2fa/);
    }

    await submitTotp(page, await totp.next());
    await page.waitForURL(`${web}/accounts`);
    await expect(page.getByRole('heading', { name: 'Mis cuentas' })).toBeVisible();
  });

  test('ana registra una passkey: se le pide reautenticación y después entra sin TOTP', async ({ page }) => {
    // RF-08, RF-10, RS-14. Acaba de entrar y aun así "Agregar passkey" no está: primero
    // tiene que reautenticarse. Con la passkey, el inicio no pasa por el código TOTP.
    // En clase la passkey es Touch ID; aquí, el autenticador virtual con UV = 1.
    const totp = new TotpClock(ana.totp!);
    await login(page, ana, totp);
    await openPasskeys(page);
    await expect(page.getByRole('link', { name: 'Reautenticarme para agregar una passkey' })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Agregar passkey' })).toHaveCount(0);
    const authenticator = await registerPasskey(page, ana, totp, 'Touch ID de ana');

    await logout(page);
    await authenticator.setPresence(false);
    const visited: string[] = [];
    page.on('framenavigated', (frame) => visited.push(frame.url()));
    await page.goto(`${web}/login`);
    await usePasskey(page, authenticator, 'Entrar con passkey');
    await page.waitForURL(/https:\/\/localhost:7102\/(?!signin-oidc)/, { timeout: 20_000 });
    await page.goto(`${web}/accounts`);
    await expect(page.getByRole('heading', { name: 'Mis cuentas' })).toBeVisible();
    expect(visited.filter((url) => url.includes('/Account/LoginWith2fa'))).toEqual([]);
  });

  test('respuesta con UV = 0: el navegador bloquea la ceremonia', async ({ page }) => {
    // RS-10, US-02 ❌3. La passkey de ana existe, pero el autenticador no verifica a la
    // persona. Chrome no entrega la credencial con userVerification required, así que no
    // hay respuesta que enviar: el formulario solo lleva el error. El rechazo del servidor
    // a una respuesta con UV = 0 está en PasskeyTests (xUnit).
    const totp = new TotpClock(ana.totp!);
    await login(page, ana, totp);
    const authenticator = await registerPasskey(page, ana, totp, 'Llave sin verificación');
    await logout(page);
    await authenticator.setVerified(false);

    const credentials: string[] = [];
    page.on('request', (request) => {
      if (request.method() === 'POST' && (request.postData() ?? '').includes('CredentialJson')) {
        credentials.push(request.url());
      }
    });
    await page.goto(`${web}/login`);
    await page.locator('#Input\\.Email').waitFor();
    await page.getByRole('button', { name: 'Entrar con passkey' }).click();
    await expect(page.getByText('Error: No passkey was provided by the authenticator.')).toBeVisible();
    expect(credentials).toEqual([]);
    await page.goto(`${identity}/Account/Manage`);
    await page.waitForURL(/localhost:7101\/Account\/Login/);
  });

  test('reenviar una respuesta de passkey: se rechaza porque el challenge ya se consumió', async ({ page }) => {
    // RS-12, US-02 ❌4. Alguien copió el POST del inicio con passkey de ana (la respuesta
    // firmada, el token antiforgery y las cookies, incluida la del challenge) y lo envía
    // otra vez después de que ella cerró sesión. El challenge ya se usó: no hay sesión.
    const totp = new TotpClock(ana.totp!);
    await login(page, ana, totp);
    const authenticator = await registerPasskey(page, ana, totp, 'Llave de ana');
    await logout(page);
    await authenticator.setPresence(false);

    let captured: { url: string; body: string; headers: Promise<Record<string, string>> } | undefined;
    page.on('request', (request) => {
      const body = request.postData() ?? '';
      if (request.method() === 'POST' && request.url().startsWith(`${identity}/Account/Login`) && body.includes('CredentialJson')) {
        captured = { url: request.url(), body, headers: request.allHeaders() };
      }
    });
    await page.goto(`${web}/login`);
    await usePasskey(page, authenticator, 'Entrar con passkey');
    await page.waitForURL(/https:\/\/localhost:7102\/(?!signin-oidc)/, { timeout: 20_000 });
    expect(captured).toBeDefined();
    await logout(page);

    const headers = await captured!.headers;
    const attacker = await apiClient();
    try {
      const replay = await attacker.post(captured!.url, {
        headers: { cookie: headers['cookie'] ?? '', 'content-type': headers['content-type'] ?? '' },
        data: captured!.body,
        maxRedirects: 0,
      });
      console.log(`reenvío del POST de la passkey: ${replay.status()}`);
      expect(replay.status()).toBe(200);
      // Es el HTML del servidor: Blazor escribe la "ó" como entidad.
      const html = (await replay.text()).replace(/&#x([0-9a-f]+);/gi, (_, hex: string) => String.fromCodePoint(parseInt(hex, 16)));
      expect(html).toContain(loginError);
      // La cookie de sesión del servidor de identidad (IdentitySession) no se emite.
      const cookies = replay.headersArray().filter((header) => header.name.toLowerCase() === 'set-cookie');
      expect(cookies.filter((header) => /^__Host-cryptolab-idp=[^;]/.test(header.value))).toEqual([]);
    } finally {
      await attacker.dispose();
    }
  });

  test('reutilizar un código TOTP: se rechaza', async ({ page, browser }) => {
    // RS-06, US-01 ❌4. Alguien vio el código que ana acaba de usar y lo escribe en otro
    // navegador, dentro de los mismos 30 segundos. Se rechaza; el paso siguiente sí entra,
    // así que el rechazo es por repetirlo y no porque el código esté mal.
    const step = Math.floor(Date.now() / 1000 / 30);
    const used = totpAt(ana.totp!, step);
    await page.goto(`${web}/login`);
    await signInWithPassword(page, ana);
    await page.waitForURL(/\/Account\/LoginWith2fa/);
    await submitTotp(page, used);
    await page.waitForURL(/https:\/\/localhost:7102\/(?!signin-oidc)/, { timeout: 20_000 });

    const context = await browser.newContext();
    try {
      const other = await context.newPage();
      await other.goto(`${web}/login`);
      await signInWithPassword(other, ana);
      await other.waitForURL(/\/Account\/LoginWith2fa/);
      await submitTotp(other, used);
      await expect(other.getByText(totpError)).toBeVisible();
      await expect(other).toHaveURL(/\/Account\/LoginWith2fa/);

      await submitTotp(other, totpAt(ana.totp!, step + 1));
      await other.waitForURL(/https:\/\/localhost:7102\/(?!signin-oidc)/, { timeout: 20_000 });
    } finally {
      await context.close();
    }
  });

  test('dora activa el TOTP con el QR y la base guarda los códigos de recuperación con hash', async ({ page, lab, secrets }) => {
    // RF-12, RS-08, RS-09. dora solo tiene contraseña: el servidor de identidad no le abre
    // sesión hasta que activa la app autenticadora. Ve la clave una vez y sus códigos de
    // recuperación una vez; la base no tiene ninguno de los dos en claro.
    await page.goto(`${web}/login`);
    await signInWithPassword(page, dora);
    await page.waitForURL(/\/Account\/ActivateTotp/);
    await expect(page.getByRole('img', { name: 'Código QR de la clave TOTP' })).toBeVisible();
    const seed = (await page.locator('#totp-key').innerText()).replace(/\s/g, '');
    secrets.add('semilla TOTP de dora', seed);
    const totp = new TotpClock(seed);
    await page.getByRole('textbox', { name: 'Código', exact: true }).fill(await totp.next());
    await page.getByRole('button', { name: 'Activar' }).click();
    await expect(page.getByText('La app autenticadora quedó activa.')).toBeVisible();
    const codes = await page.locator('code.recovery-code').allInnerTexts();
    expect(codes.length).toBeGreaterThanOrEqual(2);
    for (const code of codes) {
      secrets.add('código de recuperación de dora', code);
    }

    const stored = queryDatabase<{ Name: string; Value: string }>(
      lab,
      'identity.db',
      `SELECT t.Name, t.Value FROM AspNetUserTokens t JOIN AspNetUsers u ON u.Id = t.UserId
       WHERE u.NormalizedEmail = ? AND t.Name IN ('RecoveryCodes', 'AuthenticatorKey')`,
      dora.email.toUpperCase(),
    );
    expect(stored.map((row) => row.Name).sort()).toEqual(['AuthenticatorKey', 'RecoveryCodes']);
    for (const row of stored) {
      expect(row.Value).not.toContain(seed);
      for (const code of codes) {
        expect(row.Value).not.toContain(code.trim());
      }
    }

    // Con el TOTP ya activo, la web abre sesión.
    await page.goto(`${web}/login`);
    await page.waitForURL(/https:\/\/localhost:7102\/(?!signin-oidc)/, { timeout: 20_000 });
  });

  test('transferir USD 50 a bruno pasa sin reautenticación', async ({ page }) => {
    // RF-27, RF-29. Debajo del umbral de USD 1.000: la confirmación no avisa y la
    // transferencia sale sin pasar por el servidor de identidad.
    await login(page, ana, new TotpClock(ana.totp!));
    await reviewThirdParty(page, bruno.checking.number, '50,00');
    await expect(page.getByText('Br*** T.')).toBeVisible();
    await expect(page.getByText('te pedirá que confirmes que eres tú')).toHaveCount(0);
    const identityVisits: string[] = [];
    page.on('framenavigated', (frame) => {
      if (frame.url().startsWith(identity)) {
        identityVisits.push(frame.url());
      }
    });
    await confirm(page);
    await expect(await receipt(page)).toContainText('La transferencia se hizo.');
    expect(identityVisits).toEqual([]);
    await expect(await debits(page, ana.checking.id)).toHaveCount(1);
  });

  test('transferir USD 2.000 a bruno pide la passkey', async ({ page }) => {
    // RF-29, RS-14. Por encima de USD 1.000 la web avisa y, al confirmar, el servidor de
    // identidad pide un inicio nuevo (prompt=login). ana lo hace con su passkey, sin TOTP,
    // y la transferencia sigue sola.
    const totp = new TotpClock(ana.totp!);
    await login(page, ana, totp);
    const authenticator = await registerPasskey(page, ana, totp, 'Touch ID de ana');
    await authenticator.setPresence(false);
    await reviewThirdParty(page, bruno.checking.number, '2.000,00');
    await expect(page.getByText('te pedirá que confirmes que eres tú')).toBeVisible();
    const visited: string[] = [];
    page.on('framenavigated', (frame) => visited.push(frame.url()));
    await confirm(page);
    await stepUpWithPasskey(page, authenticator);
    await expect(await receipt(page)).toContainText('La transferencia se hizo.');
    expect(visited.filter((url) => url.includes('/Account/LoginWith2fa'))).toEqual([]);
    const rows = await debits(page, ana.checking.id);
    await expect(rows).toHaveCount(1);
    await expect(rows).toContainText('USD 2.000,00');
  });

  test('reautenticarse para USD 2.000 a bruno y cambiar el destino: se rechaza', async ({ page }) => {
    // RS-18 (dynamic linking), US-19 ❌6. ana confirma USD 2.000 a bruno y el servidor de
    // identidad le pide reautenticarse. Mientras tanto, en otra pestaña de la misma sesión,
    // la confirmación pendiente pasa a ser de USD 2.000 a carla. La reautenticación quedó
    // ligada al desafío de bruno: la de carla no sale y no hay movimiento.
    const totp = new TotpClock(ana.totp!);
    await login(page, ana, totp);
    await reviewThirdParty(page, bruno.checking.number, '2.000,00');
    await confirm(page);
    await page.waitForURL(stepUpRedirect);

    // Sin la segunda pestaña, este mismo paso transfiere: lo muestra la prueba del límite diario.
    const other = await page.context().newPage();
    await reviewThirdParty(other, carla.checking.number, '2.000,00');
    await expect(other.getByText(carla.checking.number)).toBeVisible();
    await other.close();

    await stepUpWithTotp(page, ana, totp);
    await expect(await receipt(page)).toContainText('No se pudo confirmar la identidad para esta transferencia.');
    await expect(await debits(page, ana.checking.id)).toHaveCount(0);
  });

  test('varias transferencias de USD 999: desde la segunda se pide reautenticación', async ({ page }) => {
    // RF-29. El umbral es el acumulado de 24 horas sin reautenticación, no el monto suelto:
    // la primera de USD 999 pasa; con la segunda el acumulado supera USD 1.000.
    await login(page, ana, new TotpClock(ana.totp!));
    await reviewThirdParty(page, bruno.checking.number, '999,00');
    await confirm(page);
    await expect(await receipt(page)).toContainText('La transferencia se hizo.');

    await reviewThirdParty(page, bruno.checking.number, '999,00');
    await confirm(page);
    await page.waitForURL(stepUpRedirect);
    await expect(page.locator('#Input\\.Password')).toBeVisible();
    await expect(await debits(page, ana.checking.id)).toHaveCount(1);
  });

  test('USD 6.000 y luego tres de USD 4.000 desde ana: límite por operación y diario', async ({ page }) => {
    // RS-27. USD 6.000 supera el máximo de USD 5.000 por operación. Las dos primeras de
    // USD 4.000 pasan con reautenticación; la tercera llevaría el día a USD 12.000, por
    // encima de USD 10.000, y se rechaza sin pedir la reautenticación.
    const totp = new TotpClock(ana.totp!);
    await login(page, ana, totp);
    await reviewThirdParty(page, bruno.checking.number, '6.000,00');
    await confirm(page);
    await expect(await receipt(page)).toContainText('Superas el límite de USD 5.000 por transferencia a un tercero.');

    for (let index = 0; index < 2; index++) {
      await reviewThirdParty(page, bruno.checking.number, '4.000,00');
      await confirm(page);
      await stepUpWithTotp(page, ana, totp);
      await expect(await receipt(page)).toContainText('La transferencia se hizo.');
    }

    await reviewThirdParty(page, bruno.checking.number, '4.000,00');
    await confirm(page);
    await expect(await receipt(page)).toContainText('Superas el límite diario de transferencias a terceros.');
    await expect(await debits(page, ana.checking.id)).toHaveCount(2);
  });

  test('USD 1.500 desde bruno: saldo insuficiente', async ({ page }) => {
    // RS-25, RS-27. La corriente de bruno tiene USD 800. El saldo se revisa antes que la
    // reautenticación: se rechaza sin pasar por el servidor de identidad.
    await login(page, bruno, new TotpClock(bruno.totp!));
    await reviewThirdParty(page, ana.checking.number, '1.500,00');
    await confirm(page);
    await expect(await receipt(page)).toContainText('La cuenta no tiene saldo suficiente.');
    await page.goto(`${web}/accounts`);
    await expect(accountCard(page, bruno.checking.number)).toContainText('USD 800,00');
  });

  test('transferir desde la cuenta de bruno con la sesión de ana, directo a la API: se rechaza', async ({ page, lab }) => {
    // RS-25. Con el access token de ana, alguien manda a la API un POST con el id de la
    // corriente de bruno como origen. La API comprueba el dueño: responde 404, como si no
    // existiera, y bruno conserva su saldo.
    await login(page, ana, new TotpClock(ana.totp!));
    const token = await accessToken(page, lab);
    const client = await apiClient();
    try {
      const own = await client.get(`${api}/v1/accounts`, { headers: { Authorization: `Bearer ${token}` } });
      expect(own.status()).toBe(200);

      const attack = await postTransfer(client, token, {
        sourceAccountId: bruno.checking.id,
        destinationAccountNumber: ana.checking.number,
        amountCents: 50_000,
      }, randomUUID());
      console.log(`POST /v1/transfers desde la cuenta de bruno: ${attack.status()}`);
      expect(attack.status()).toBe(404);
    } finally {
      await client.dispose();
    }

    const balances = queryDatabase<{ BalanceCents: number }>(lab, 'api.db', 'SELECT BalanceCents FROM Accounts WHERE Id = ?', bruno.checking.id);
    expect(balances.map((row) => Number(row.BalanceCents))).toEqual([80_000]);
  });

  test('ver el historial de una cuenta ajena responde 404', async ({ page, lab }) => {
    // RS-30. ana escribe en la URL el id de la corriente de bruno. La web no muestra
    // movimientos, y la API responde 404 igual que para un id que no existe: no confirma
    // que la cuenta sea de otra persona.
    await login(page, ana, new TotpClock(ana.totp!));
    await page.goto(`${web}/accounts/${bruno.checking.id}`);
    await expect(page.getByText('No se encontró la cuenta.')).toBeVisible();

    const token = await accessToken(page, lab);
    const client = await apiClient();
    try {
      const headers = { Authorization: `Bearer ${token}` };
      const foreign = await client.get(`${api}/v1/accounts/${bruno.checking.id}/movements`, { headers });
      const missing = await client.get(`${api}/v1/accounts/${randomUUID()}/movements`, { headers });
      expect(foreign.status()).toBe(404);
      expect(missing.status()).toBe(404);
      const shape = (body: Record<string, unknown>) => ({ type: body.type, title: body.title, status: body.status });
      expect(shape(await foreign.json())).toEqual(shape(await missing.json()));
    } finally {
      await client.dispose();
    }
  });

  test('10 transferencias de USD 20 en paralelo desde la corriente de carla: pasan exactamente 5', async ({ page, lab }) => {
    // RS-28. carla tiene USD 100. Diez peticiones a la vez, cada una con su clave, no
    // pueden gastar el mismo saldo dos veces: cinco pasan, cinco se rechazan por saldo,
    // y el saldo final es 0, no negativo.
    await login(page, carla, new TotpClock(carla.totp!));
    const token = await accessToken(page, lab);
    const client = await apiClient();
    let statuses: number[];
    try {
      const responses = await Promise.all(Array.from({ length: 10 }, () => postTransfer(client, token, {
        sourceAccountId: carla.checking.id,
        destinationAccountNumber: bruno.checking.number,
        amountCents: 2_000,
      }, randomUUID())));
      statuses = responses.map((response) => response.status());
    } finally {
      await client.dispose();
    }

    console.log(`respuestas en paralelo: ${statuses.join(', ')}`);
    expect(statuses.filter((status) => status === 201)).toHaveLength(5);
    expect(statuses.filter((status) => status === 422)).toHaveLength(5);
    await page.goto(`${web}/accounts`);
    await expect(accountCard(page, carla.checking.number)).toContainText('USD 0,00');
    await expect(await debits(page, carla.checking.id)).toHaveCount(5);
  });

  test('la misma clave de idempotencia dos veces deja un solo movimiento', async ({ page, lab }) => {
    // RF-28, RS-29. El reintento de una transferencia ya hecha (la red cortó la respuesta
    // y el cliente repite) lleva la misma clave: la API devuelve el resultado guardado y
    // no mueve el dinero otra vez. El doble clic en la web está en transfers.spec.ts.
    await login(page, carla, new TotpClock(carla.totp!));
    const token = await accessToken(page, lab);
    const client = await apiClient();
    try {
      const key = randomUUID();
      const body = { sourceAccountId: carla.checking.id, destinationAccountNumber: bruno.checking.number, amountCents: 5_000 };
      const first = await postTransfer(client, token, body, key);
      const second = await postTransfer(client, token, body, key);
      expect(first.status()).toBe(201);
      expect(second.status()).toBe(201);
      expect(second.headers()['idempotent-replayed']).toBe('true');
      expect((await second.json()).transferId).toBe((await first.json()).transferId);
    } finally {
      await client.dispose();
    }

    await expect(await debits(page, carla.checking.id)).toHaveCount(1);
  });

  test('eliminar una passkey con dos sesiones abiertas', async ({ page, browser }) => {
    // RS-22, RS-23. ana tiene dos sesiones (dos navegadores) y desde la primera elimina su
    // passkey. En el servidor de identidad, la otra sesión cae de inmediato. En la web, la
    // otra cae cuando vence su access token (1 minuto en el perfil de demostración): la
    // renovación falla porque se revocaron todos los refresh tokens. La sesión actual de
    // la web también vuelve a pasar por el servidor de identidad, que sí la reconoce.
    test.setTimeout(240_000);
    const totp = new TotpClock(ana.totp!);
    await login(page, ana, totp);
    const authenticator = await registerPasskey(page, ana, totp, 'Passkey que se elimina');
    await authenticator.setPresence(false);

    const context = await browser.newContext();
    try {
      const other = await context.newPage();
      await login(other, ana, totp);
      await other.goto(`${identity}/Account/Manage`);
      await expect(other).toHaveURL(/\/Account\/Manage/);

      await page.getByRole('row', { name: /Passkey que se elimina/ }).getByRole('link', { name: 'Eliminar' }).click();
      await page.getByRole('link', { name: 'Reautenticarme' }).click();
      await page.waitForURL(/\/Account\/Manage\/Reauthenticate/);
      await usePasskey(page, authenticator, 'Reautenticarme con passkey');
      await page.waitForURL(/\/Account\/Manage\/DeletePasskey\//);
      await page.getByRole('button', { name: 'Eliminar' }).click();
      await page.waitForURL(/\/Account\/Manage\/Passkeys/);
      await expect(page.getByRole('cell', { name: 'Passkey que se elimina' })).toHaveCount(0);
      const deletedAt = Date.now();

      // Servidor de identidad: de inmediato.
      await other.goto(`${identity}/Account/Manage`);
      await other.waitForURL(/localhost:7101\/Account\/Login/);

      // Web: la otra sesión cae al vencer su access token y no poder renovarlo.
      await expect.poll(async () => {
        await other.goto(`${web}/accounts`);
        return new URL(other.url()).host;
      }, { timeout: 120_000, intervals: [5_000] }).toBe('localhost:7101');
      await expect(other.locator('#Input\\.Email')).toBeVisible();
      console.log(`la otra sesión de la web cayó a los ${Math.round((Date.now() - deletedAt) / 1000)} s`);

      // La sesión actual vuelve a pasar por el servidor de identidad y sigue.
      const authorizations: string[] = [];
      page.on('request', (request) => {
        if (request.url().startsWith(`${identity}/connect/authorize`)) {
          authorizations.push(request.url());
        }
      });
      await page.goto(`${web}/accounts`);
      await expect(page.getByRole('heading', { name: 'Mis cuentas' })).toBeVisible();
      expect(authorizations.length).toBeGreaterThanOrEqual(1);
    } finally {
      await context.close();
    }
  });

  test('consultar muchos números de cuenta seguidos: el limitador corta la consulta del titular', async ({ page }) => {
    // RS-33. Cada "Revisar" consulta el titular del número. Quien prueba números para
    // descubrir titulares choca con el límite de 10 por minuto: la undécima no se hace.
    await login(page, ana, new TotpClock(ana.totp!));
    for (let index = 0; index < 10; index++) {
      await reviewThirdParty(page, bruno.checking.number, '10,00');
    }

    await page.goto(`${web}/transfers/third-party`);
    await page.getByLabel('Número de cuenta').fill(carla.checking.number);
    await page.getByLabel('Monto').fill('10,00');
    await page.getByRole('button', { name: 'Revisar' }).click();
    await expect(page.getByText('Demasiadas consultas del titular. Espera un momento.')).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Confirmar transferencia' })).toHaveCount(0);
  });

  test('cerrar sesión y volver a "Iniciar sesión" pide credenciales', async ({ page }) => {
    // RF-21. El cierre de la web revoca los tokens y cierra también la sesión del servidor
    // de identidad: "Iniciar sesión" muestra el formulario, no vuelve a entrar solo.
    await login(page, ana, new TotpClock(ana.totp!));
    await logout(page);
    await page.getByRole('link', { name: 'Iniciar sesión' }).click();
    await page.waitForURL(/localhost:7101\/Account\/Login/);
    await expect(page.locator('#Input\\.Email')).toBeVisible();
    await expect(page.locator('#Input\\.Password')).toBeVisible();
    await page.goto(`${web}/accounts`);
    await page.waitForURL(/localhost:7101\/Account\/Login/);
  });

  test('mostrar la base de datos: la semilla está cifrada y el hash no sirve sin el pepper', async ({ page, lab }) => {
    // RS-03, RS-07, RS-35. Quien se lleva identity.db no encuentra la semilla TOTP de ana
    // ni su contraseña. Y si arranca el servidor de identidad con esa base pero con otro
    // pepper.key, la contraseña correcta de ana ya no entra: el hash está cifrado con el
    // archivo, que no está en la base.
    await login(page, ana, new TotpClock(ana.totp!));
    const rows = queryDatabase<{ PasswordHash: string; Value: string }>(
      lab,
      'identity.db',
      `SELECT u.PasswordHash, t.Value FROM AspNetUsers u JOIN AspNetUserTokens t ON t.UserId = u.Id
       WHERE u.NormalizedEmail = ? AND t.Name = 'AuthenticatorKey'`,
      ana.email.toUpperCase(),
    );
    expect(rows).toHaveLength(1);
    expect(rows[0].Value).not.toContain(ana.totp!);
    expect(rows[0].PasswordHash).not.toContain(ana.password);

    await lab.stop();
    const keys = path.join(lab.data, 'otras-claves');
    await cp(lab.keys, keys, { recursive: true });
    await writeFile(path.join(keys, 'pepper.key'), randomBytes(32).toString('base64url'), { mode: 0o600 });
    const thief = await Lab.start(keys, lab.data);
    try {
      await page.context().clearCookies();
      await page.goto(`${identity}/Account/Login`);
      await signInWithPassword(page, ana);
      await expect(page.getByText(loginError)).toBeVisible();
      await expect(page).toHaveURL(/\/Account\/Login/);
    } finally {
      await thief.stop();
    }
  });
});
