// US-02 ❌3 y ❌6. El navegador corta la ceremonia antes de que exista una respuesta
// que enviar. El rechazo del servidor está en PasskeyTests (xUnit).
import http from 'node:http';
import { expect, test, type CDPSession, type Page } from '@playwright/test';

test('el navegador bloquea la passkey si el autenticador no verificó al usuario', async ({ page }) => {
  // US-02 ❌3. Con UV en 0, Chrome no entrega credencial (POC 0001, comprobación 5).
  // La página solo avisa al servidor si el autenticador devolvió una al pedirla.
  // El origin es localhost: en una IP la ceremonia fallaría por el RP ID (❌6), no por UV.
  const received: string[] = [];
  const port = await serve(page, 'localhost', received, ceremonyPage());
  await page.goto(`http://localhost:${port}/`);
  const authenticator = await addAuthenticator(page, true);

  const registered = await page.evaluate(createPasskeyForRp, 'localhost');
  expect(registered.ok, registered.message).toBe(true);

  await authenticator.setVerified(false);
  const blocked = await page.evaluate(requestPasskeyForRp, 'localhost');
  expect(blocked.ok).toBe(false);
  expect(blocked.name).toBe('NotAllowedError');
  expect(received).toEqual([]);
});

test('el navegador no ofrece la passkey de localhost en una página servida por una IP', async ({ page }) => {
  // US-02 ❌6. La credencial se registra en localhost, con este autenticador virtual.
  // Después se pide (credentials.get) con rpId localhost desde una página en la IP.
  // El navegador no la ofrece: una IP no es un dominio del RP ID.
  //
  // El caso dice https://127.0.0.1. Aquí la página va por http://127.0.0.1: el servidor
  // de la prueba es el de Node y no tiene certificado. El de desarrollo de .NET nombra
  // a localhost, no a la IP, y Playwright no ignora errores de TLS, así que https fallaría
  // antes de la ceremonia. Chromium trata http://127.0.0.1 como contexto seguro, y el
  // rechazo depende del origin frente al RP ID, no del esquema.
  const received: string[] = [];
  const localhostPort = await serve(page, 'localhost', [], ceremonyPage());
  await page.goto(`http://localhost:${localhostPort}/`);
  await addAuthenticator(page, true);
  const registered = await page.evaluate(createPasskeyForRp, 'localhost');
  expect(registered.ok, registered.message).toBe(true);

  const ipPort = await serve(page, '127.0.0.1', received, ceremonyPage());
  await page.goto(`http://127.0.0.1:${ipPort}/`);
  const blocked = await page.evaluate(requestPasskeyForRp, 'localhost');
  expect(blocked.ok, blocked.message).toBe(false);
  expect(blocked.name).toBe('SecurityError');
  expect(received).toEqual([]);

  // Complemento: crear con el RP ID puesto en la IP tampoco arranca.
  const createdOnIp = await page.evaluate(createPasskeyForRp, '127.0.0.1');
  expect(createdOnIp.ok).toBe(false);
  expect(received).toEqual([]);
});

async function addAuthenticator(page: Page, userVerified: boolean): Promise<{ setVerified(value: boolean): Promise<void> }> {
  const cdp: CDPSession = await page.context().newCDPSession(page);
  await cdp.send('WebAuthn.enable');
  const added = await cdp.send('WebAuthn.addVirtualAuthenticator', {
    options: {
      protocol: 'ctap2',
      transport: 'internal',
      hasResidentKey: true,
      hasUserVerification: true,
      isUserVerified: userVerified,
      automaticPresenceSimulation: true,
    },
  });
  return {
    setVerified: (value: boolean) =>
      cdp.send('WebAuthn.setUserVerified', { authenticatorId: added.authenticatorId, isUserVerified: value }),
  };
}

function serve(page: Page, host: string, received: string[], html: string): Promise<number> {
  const server = http.createServer((request, response) => {
    if (request.url === '/submitted') {
      received.push(request.url);
      response.writeHead(204).end();
      return;
    }

    response.writeHead(200, { 'content-type': 'text/html; charset=utf-8' });
    response.end(html);
  });
  page.on('close', () => server.close());
  return new Promise((resolve, reject) => {
    server.listen(0, host, () => {
      const address = server.address();
      if (address === null || typeof address === 'string') {
        reject(new Error('No quedó un puerto para la página de la ceremonia.'));
        return;
      }

      resolve(address.port);
    });
  });
}

function ceremonyPage(): string {
  return `<!DOCTYPE html>
<html lang="es">
<body><p>Ceremonia de passkey</p></body>
</html>`;
}

async function createPasskeyForRp(rpId: string): Promise<CeremonyResult> {
  try {
    const credential = await navigator.credentials.create({
      publicKey: {
        rp: { name: 'CryptoLab', id: rpId },
        user: { id: new Uint8Array([1, 2, 3, 4]), name: 'ana', displayName: 'Ana' },
        challenge: crypto.getRandomValues(new Uint8Array(32)),
        pubKeyCredParams: [{ type: 'public-key', alg: -7 }],
        authenticatorSelection: { userVerification: 'required', residentKey: 'required' },
        attestation: 'none',
      },
    });
    return { ok: credential !== null, name: '', message: '' };
  } catch (error) {
    const named = error as { name?: string; message?: string };
    return { ok: false, name: named.name ?? '', message: named.message ?? '' };
  }
}

async function requestPasskeyForRp(rpId: string): Promise<CeremonyResult> {
  try {
    const credential = await navigator.credentials.get({
      publicKey: {
        challenge: crypto.getRandomValues(new Uint8Array(32)),
        rpId,
        userVerification: 'required',
      },
    });
    if (credential) {
      await fetch('/submitted', { method: 'POST' });
    }
    return { ok: credential !== null, name: '', message: '' };
  } catch (error) {
    const named = error as { name?: string; message?: string };
    return { ok: false, name: named.name ?? '', message: named.message ?? '' };
  }
}

interface CeremonyResult {
  ok: boolean;
  name: string;
  message: string;
}
