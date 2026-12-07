// Navegación de la cuenta después del ensayo manual (paso 11).
// Dora activa el TOTP y no puede irse de los códigos hasta marcar que los guardó;
// el botón sigue el ReturnUrl del inicio, que es el authorize pendiente, y la web
// abre sesión con la cookie que ya dejó la activación.
// Ana, que ya tiene TOTP, entra a Seguridad y llega a contraseña y códigos
// con el mismo marco que las passkeys.
import { Secret, TOTP } from 'otpauth';
import { expect, test } from '../support/fixtures';
import { login, TotpClock, web } from '../support/bank';
import { ana, dora } from '../support/people';

const shots = 'test-results/t21-capturas';

test('continuar al banco queda deshabilitado hasta guardar los códigos', async ({ page }) => {
  // Quien termina de activar el TOTP ve los códigos una sola vez. Sin la casilla,
  // el botón no navega; con ella, sigue el flujo de inicio que ya estaba en curso.
  const totp = new EnrollmentClock();
  await page.goto(`${web}/login`);
  await page.waitForURL(/localhost:7101\/Account\/Login/);
  await page.locator('#Input\\.Email').fill(dora.email);
  await page.locator('#Input\\.Password').fill(dora.password);
  await page.getByRole('button', { name: 'Entrar', exact: true }).click();
  await page.waitForURL(/\/Account\/ActivateTotp/);
  totp.secret = (await page.locator('#totp-key').innerText()).replace(/\s/g, '');
  await page.getByRole('textbox', { name: 'Código', exact: true }).fill(totp.next());
  await page.getByRole('button', { name: 'Activar' }).click();
  await expect(page.getByText('La app autenticadora quedó activa.')).toBeVisible();

  const continuar = page.getByRole('button', { name: 'Continuar al banco' });
  await expect(continuar).toBeDisabled();
  await page.screenshot({ path: `${shots}/codigos.png`, fullPage: true });

  await page.getByRole('checkbox', { name: 'Ya guardé mis códigos' }).check();
  await expect(continuar).toBeEnabled();
  await continuar.click();
  await page.waitForURL(/https:\/\/localhost:7102\/(?!signin-oidc)/, { timeout: 20_000 });
  await expect(page.getByRole('heading', { name: 'Inicio' })).toBeVisible();
  await expect(page.getByText('Dora Vargas')).toBeVisible();
});

test('seguridad enlaza contraseña y códigos de recuperación', async ({ page }) => {
  // Los dos destinos están en el servidor de identidad, con el mismo marco que
  // passkeys: barra para volver al banco, y textos en español.
  await login(page, ana, new TotpClock(ana.totp!));
  await page.goto(`${web}/security`);
  await expect(page.getByRole('link', { name: 'Contraseña' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Códigos de recuperación' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Passkeys' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Sesiones' })).toBeVisible();
  await page.screenshot({ path: `${shots}/seguridad.png`, fullPage: true });

  await page.getByRole('link', { name: 'Contraseña' }).click();
  await page.waitForURL(/localhost:7101\/Account\/Manage\/ChangePassword/);
  await expect(page.getByRole('heading', { name: 'Cambiar la contraseña' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Volver al banco' })).toBeVisible();
  await expect(page.getByText('Manage your account')).toHaveCount(0);
  await page.screenshot({ path: `${shots}/cambiar-contrasena.png`, fullPage: true });

  await page.goto(`${web}/security`);
  await page.getByRole('link', { name: 'Códigos de recuperación' }).click();
  await page.waitForURL(/localhost:7101\/Account\/Manage\/GenerateRecoveryCodes/);
  await expect(page.getByRole('heading', { name: 'Códigos de recuperación' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Reautenticarme para regenerar los códigos' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Volver al banco' })).toBeVisible();
  await expect(page.getByText('Manage your account')).toHaveCount(0);
});

class EnrollmentClock {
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
