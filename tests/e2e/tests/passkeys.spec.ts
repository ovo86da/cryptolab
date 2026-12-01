// US-02 ❌3 y ❌6. El navegador corta la ceremonia antes de que exista una respuesta
// que enviar. El rechazo del servidor está en PasskeyTests (xUnit).
import http from 'node:http';
import { expect, test, type CDPSession, type Page } from '@playwright/test';

test('el navegador bloquea la passkey si el autenticador no verificó al usuario', async ({ page }) => {
  // US-02 ❌3. Con UV en 0, Chrome no entrega credencial (POC 0001, comprobación 5).
  // La página solo avisa al servidor si el autenticador devolvió una al pedirla.
  // El origin es localhost: en una IP la ceremonia fallaría por el RP ID (❌6), no por UV.
  const received: string[] = [];
  const port = await serve(page, 'localhost', received, ceremonyPage('localhost'));
  await page.goto(`http://localhost:${port}/`);
  const authenticator = await addAuthenticator(page, true);

  const registered = await page.evaluate(createPasskey);
  expect(registered.ok, registered.message).toBe(true);

  await authenticator.setVerified(false);
  const blocked = await page.evaluate(requestPasskey);
  expect(blocked.ok).toBe(false);
  expect(blocked.name).toBe('NotAllowedError');
  expect(received).toEqual([]);
});

test('el navegador no ofrece la passkey en una página servida por una IP', async ({ page }) => {
  // US-02 ❌6. El RP ID no puede ser una dirección IP, así que la ceremonia ni empieza.
  const received: string[] = [];
  const port = await serve(page, '127.0.0.1', received, ceremonyPage('127.0.0.1'));
  await page.goto(`http://127.0.0.1:${port}/`);
  await addAuthenticator(page, true);

  const explicit = await page.evaluate(createPasskey);
  expect(explicit.ok).toBe(false);
  expect(explicit.name === 'SecurityError' || explicit.name === 'NotAllowedError').toBe(true);

  const implicit = await page.evaluate(createPasskeyWithoutRpId);
  expect(implicit.ok).toBe(false);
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

function ceremonyPage(rpId: string): string {
  return `<!DOCTYPE html>
<html lang="es">
<body>
<p id="rp">${rpId}</p>
</body>
</html>`;
}

async function createPasskey(): Promise<CeremonyResult> {
  const rpId = document.getElementById('rp')?.textContent ?? '';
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

async function createPasskeyWithoutRpId(): Promise<CeremonyResult> {
  try {
    const credential = await navigator.credentials.create({
      publicKey: {
        rp: { name: 'CryptoLab' },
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

async function requestPasskey(): Promise<CeremonyResult> {
  const rpId = document.getElementById('rp')?.textContent ?? '';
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
