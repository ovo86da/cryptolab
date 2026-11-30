# POC 0001: passkeys de ASP.NET Core Identity en el servidor de identidad OpenIddict

- **Fecha:** 30 de noviembre de 2026
- **Prompt:** [`prompts/02-poc-passkeys-openiddict.md`](../../prompts/02-poc-passkeys-openiddict.md)
- **Condición que resuelve:** [ADR 0001](../adr/0001-web-and-api-architecture.md)
- **Código:** rama `poc/passkeys-openiddict`, carpeta `poc/passkeys-openiddict/` (desechable, no se fusiona a `main`)
- **Estado:** revisado y aprobado por el instructor el 2026-11-30. La comprobación 6 la ejecutó el instructor. Los cambios aprobados se aplicaron al [ADR 0001](../adr/0001-web-and-api-architecture.md) (estado), al [ADR 0002](../adr/0002-logout-propagation.md) (Propuesto) y a [`requirements.md`](../requirements.md) (versión 1.1); la bitácora la actualiza el instructor.

## 1. Resumen

| # | Comprobación | Resultado | En una línea |
|---|---|---|---|
| 1 | Los dos caminos de inicio de sesión en la página de OpenIddict | **Pasa** | Passkey y contraseña con TOTP salen de `/connect/authorize` y vuelven a él; la web canjea el código con PKCE. `LoginWith2fa` conserva la URL de regreso. Requiere dos ajustes en páginas de la plantilla por `ValidationInterval = 0`. |
| 2 | Claims del token y `auth_time` | **Pasa** (con código de la aplicación) | `amr` y `auth_time` correctos, y `prompt=login` y `max_age=0` fuerzan la reautenticación. Sin corregirlo, Identity marca la passkey como `amr: ["pwd"]` (verificado). |
| 3 | RP ID `localhost` con puertos distintos y Playwright | **Pasa** | Flujo web → servidor de identidad → passkey → web en Playwright; la passkey pedida desde el origin de la web se rechaza por el origin; las cookies `__Host-` no se pisan. |
| 4 | Back-Channel Logout en OpenIddict | **Falla** | OpenIddict 7.10.0 no emite logout tokens. Está planeado para 8.0 (hoy en *preview*, sin la función todavía). |
| 4-simple | Versión simple: revocar el refresh token | **Pasa** | Tras revocar, la web cerró su sesión al fallar la renovación (`invalid_grant`), unos 12 s después con un access token de 20 s. |
| 5 | Verificación de usuario | **Pasa** | `required` es el valor por defecto. El servidor rechaza UV = 0 en el registro y en la autenticación (xUnit). Chrome bloquea esas ceremonias antes de enviarlas. |
| 6 | AAGUID con `attestation: none` | **Documentado** | Con Touch ID, Safari y Chrome enviaron el AAGUID real de Apple Passwords (iCloud Keychain), no ceros, con `fmt: none`. RF-11 puede sugerir nombres. |
| 7 | Envoltorio del pepper y `SuccessRehashNeeded` | **Pasa** | Con 100.000 guardadas y 220.000 configuradas, `SuccessRehashNeeded` y el hash se vuelve a guardar cifrado. Un hash copiado a otro usuario no verifica. |

**Recomendación:** aceptar el ADR 0001 **con cambios**, sin la condición. La combinación funciona con APIs públicas de Identity y OpenIddict. Los cambios son los ajustes de la sección 5, y la propagación del cierre de sesión va en un ADR 0002 con la versión simple.

## 2. Entorno

| Elemento | Versión |
|---|---|
| Sistema operativo | macOS 27.2.1 (build 26B131), Apple Silicon (arm64) |
| SDK de .NET | 10.0.404 (lo elige `global.json`: `10.0.100` con `latestFeature`) |
| Runtime | Microsoft.NETCore.App y Microsoft.AspNetCore.App 10.0.15 |
| Node / npm | 22.22.3 / 10.9.8 |
| Chrome | 158.0.8127.37 (usado por Playwright con `channel: "chrome"`) |
| Safari | 27.2 (comprobación 6) |
| Commit de la POC | `2ddeafb2cecddc4ab551b476bf62d4c851a28c9d` (rama `poc/passkeys-openiddict`) |

**Dependencias (versiones exactas):**

| Paquete | Versión | Dónde | Nota |
|---|---|---|---|
| `OpenIddict.AspNetCore` | 7.10.0 | servidor de identidad | Metapaquete: también trae `OpenIddict.Client` 7.10.0 como transitiva, aunque no se usa. |
| `OpenIddict.EntityFrameworkCore` | 7.10.0 | servidor de identidad | |
| `Microsoft.AspNetCore.Identity.EntityFrameworkCore` | 10.0.15 | servidor de identidad | |
| `Microsoft.EntityFrameworkCore.Sqlite` | 10.0.15 | servidor de identidad | |
| `Microsoft.AspNetCore.Authentication.OpenIdConnect` | 10.0.15 | web | Aprobada por el instructor el 2026-11-30, con `ResponseType = "code"`, `offline_access` y la renovación basada en `CookieOidcRefresher`. |
| `xunit` / `xunit.runner.visualstudio` / `Microsoft.NET.Test.Sdk` | 2.9.3 / 3.1.4 / 17.14.1 | pruebas | Versiones de la plantilla `xunit` del SDK 10.0.404, sin `coverlet`. |
| `@playwright/test` | 1.65.1 | `tests/e2e` | Instalado sin descargar navegadores (`PLAYWRIGHT_SKIP_BROWSER_DOWNLOAD=1`). |

**Qué no se instaló:** nada global. No se usó `dotnet-ef`: la base se crea con `EnsureCreated` y no hacen falta migraciones. No se descargó Chromium. La caché `~/Library/Caches/ms-playwright` ya existía antes de la POC. OpenIddict usa claves efímeras (`AddEphemeralSigningKey` y `AddEphemeralEncryptionKey`). Los servidores usan el certificado HTTPS de desarrollo de .NET que ya estaba confiable.

**Puertos de la POC:** servidor de identidad `https://localhost:7101` y web `https://localhost:7102`. Los puertos definitivos se deciden en el diseño.

**Fuentes de código consultadas (clones de solo lectura):**

| Repositorio | Rama o etiqueta | Commit |
|---|---|---|
| `dotnet/aspnetcore` (`src/Identity`, `src/Security/Authentication/OpenIdConnect`) | `release/10.0` | `500a5c64` |
| `openiddict/openiddict-core` | `7.10.0` | `a8d7fdb5` |
| `openiddict/openiddict-core` | `8.0.0-preview.7` | `2588802a` |
| `openiddict/openiddict-core` | `dev` | `1cdcaaac` |
| `openiddict/openiddict-samples` | `dev` | `6481a153` |
| `openiddict/openiddict-documentation` | `main` | `e5358d2f` |
| `dotnet/blazor-samples` (`10.0/BlazorWebAppOidcBffServer`) | `main` | `c5875367` |
| `passkeydeveloper/passkey-authenticator-aaguids` (`aaguid.json`, lista comunitaria de AAGUID) | `main` | `cd4f847a` (2026-11-15) |

**Evidencia:** [`evidence/e2e-playwright-run.txt`](evidence/e2e-playwright-run.txt) (salida de Playwright), [`evidence/xunit-run.txt`](evidence/xunit-run.txt) (salida de xUnit) y [`evidence/server-log-excerpts.txt`](evidence/server-log-excerpts.txt) (extractos de logs). No contienen contraseñas, códigos, semillas, tokens ni cookies: se revisaron buscando `eyJ`, cadenas Base32 de 32 caracteres, `otpauth`, `refresh_token` y `code_verifier`. Resultado de la última ejecución completa: **13 de 13 pruebas Playwright** (12 de la ejecución completa más la preparación de la comprobación 6) y **18 de 18 pruebas xUnit**.

## 3. Detalle por comprobación

### Comprobación 1: los dos caminos de inicio de sesión

**Qué se hizo.**

- El servidor de identidad parte de la plantilla `dotnet new blazor -au Individual` de .NET 10, que ya trae `Login.razor` con passkey (`PasskeySubmit`), `LoginWith2fa` y la gestión de passkeys.
- Se agregó OpenIddict con passthrough en `/connect/authorize` y `/connect/endsession` (`OpenId/OpenIdEndpoints.cs`).
- La web es una Blazor Web App con el handler OIDC de Microsoft: `ResponseType = code`, PKCE y cliente confidencial.
- Playwright crea un usuario nuevo en cada prueba, por la interfaz (registro, confirmación del correo con el enlace que muestra la plantilla, activación del TOTP o registro de la passkey).

**Qué pasó.**

- **1a, passkey:** web → `/connect/authorize` → `/Account/Login?ReturnUrl=%2Fconnect%2Fauthorize…` → passkey → `/connect/authorize` → web con sesión. El ID token trae `iss`, `aud = poc-web` y `sub`.
- **1b, contraseña y TOTP:** después de la contraseña, la URL de `LoginWith2fa` lleva `returnUrl=%2Fconnect%2Fauthorize…` y el campo oculto `ReturnUrl` empieza con `/connect/authorize?`. Con el código TOTP, la web queda con sesión.
- No hubo que tocar el código interno de Identity ni de OpenIddict. Sí hubo que cambiar dos líneas de una página de la plantilla (ver "Ajustes" abajo).

**Evidencia.** Pruebas `check1-login-paths.spec.ts › 1a` y `› 1b` (pasan).

**Ajustes necesarios en la plantilla.** Con `ValidationInterval = 0` (RS-22), `EnableAuthenticator.razor` cerraba la sesión del usuario a mitad de la activación del TOTP:

- al abrir la página sin clave, llama a `ResetAuthenticatorKeyAsync`;
- al confirmar, llama a `SetTwoFactorEnabledAsync`.

Las dos cambian el sello de seguridad (`UserManager.cs`, `release/10.0`) y la página no llama a `RefreshSignInAsync`. La POC agrega `RefreshSignInAsync` después de cada una. `Disable2fa.razor` tiene el mismo patrón, pero RF-16 la elimina.

**Fuentes.**

- `SignInManager.PasskeySignInAsync`, `PasswordSignInAsync` y `SignInOrTwoFactorAsync`: `dotnet/aspnetcore`, `release/10.0`, `src/Identity/Core/src/SignInManager.cs`.
- Passthrough y canje automático del código y del refresh token: OpenIddict 7.10.0, `src/OpenIddict.Server/OpenIddictServerHandlers.Exchange.cs` (`AttachPrincipal`). El endpoint de token no necesita passthrough.

**Qué significa para los requisitos.** RF-06, RF-07 y RF-08 se pueden construir sobre la plantilla. RS-22 obliga a revisar **todas** las páginas que cambian el sello, no solo las de passkeys: cada cambio debe renovar la cookie actual.

**Hallazgo relacionado (1c).** El enlace "log in with a recovery code" de `LoginWith2fa` arma la URL con `?ReturnUrl=@ReturnUrl` sin codificarla, y los `&` de `/connect/authorize?client_id=…&redirect_uri=…` parten el parámetro: de 11 parámetros llega 1. Afecta a RF-09. Prueba: `check1-login-paths.spec.ts › 1c` (documenta el defecto).

### Comprobación 2: claims del token y `auth_time`

**Qué se hizo.**

- `OpenIdEndpoints.AuthorizeAsync` copia los `amr` de la cookie de Identity al ID token y agrega `auth_time`.
- Para que eso sea confiable hizo falta `Identity/PocSignInManager.cs`, una subclase de `SignInManager` que usa solo miembros públicos y virtuales:
  - con passkey, reemplaza el `amr = "pwd"` que pone Identity por `"hwk"` (valor provisional, ver abajo);
  - guarda `auth_time` como claim en la cookie en el momento del inicio de sesión;
  - en `RefreshSignInAsync` y en `SecurityStampValidatorOptions.OnRefreshingPrincipal` conserva `auth_time` y todos los `amr`.
- `prompt=login` y `max_age`: el endpoint pide un inicio de sesión nuevo si `prompt=login`, si `max_age=0` o si `auth_time` es más viejo que `max_age`. Para que no se pueda saltar, la URL de regreso lleva una marca protegida con Data Protection con la hora del desafío, y el código solo se emite si `auth_time` es igual o posterior a esa hora.

**Qué pasó** (ejecución completa):

| Caso | `amr` | `auth_time` |
|---|---|---|
| Passkey | `["hwk"]` | 1796064122 |
| Pedir el código otra vez, sin forzar (SSO) | `["hwk"]` | igual (1796064122), con `iat` nuevo |
| `prompt=login` + passkey | `["hwk"]` | 1796064122 → 1796064128 |
| `max_age=0` + passkey | `["hwk"]` | 1796064128 → 1796064130 |
| Contraseña + TOTP | `["mfa"]` | 1796064151 |
| `prompt=login` + contraseña + TOTP | `["mfa"]` | 1796064151 → 1796064180 |

- **Intento de saltar la reautenticación:** con la página de inicio de sesión abierta por `prompt=login` (o `max_age=0`), volver directo a la URL de `/connect/authorize` sin autenticarse vuelve a mostrar la página de inicio de sesión.
- **Sin la corrección** (`Poc:FixPasskeyAmr=false`): la misma prueba 2a recibe `amr: ["pwd"]` para un inicio de sesión con passkey.

**Evidencia.** Pruebas `check2-claims-auth-time.spec.ts › 2a` y `› 2b`. Salida en `evidence/e2e-playwright-run.txt`; la ejecución sin la corrección está en `evidence/server-log-excerpts.txt`.

**Fuentes.**

- Identity pone `amr = "pwd"` en `SignInOrTwoFactorAsync` cuando no hay proveedor externo, y `PasskeySignInCoreAsync` llega ahí con `bypassTwoFactor: true`. Con contraseña y TOTP, `DoTwoFactorSignInAsync` pone `amr = "mfa"`. Fuente: `SignInManager.cs`, `release/10.0`.
- `RefreshSignInAsync` conserva solo el **primer** `amr` (`FindFirst("amr")`). Fuente: `SignInManager.cs`, `RefreshSignInCoreAsync`.
- `SecurityStampValidator` crea un principal nuevo y vuelve a emitir la cookie. Su propio código lo comenta: "REVIEW: note we lost login authentication method". Además fija `IssuedUtc = ahora` si la expiración no es deslizante. Fuente: `src/Identity/Core/src/SecurityStampValidator.cs`. Con `ValidationInterval = 0` eso pasa en cada petición, así que `IssuedUtc` no sirve como `auth_time`.
- OpenIddict emite `amr` siempre como arreglo en el ID token y exige que `auth_time` sea un entero. Fuente: OpenIddict 7.10.0, `OpenIddictServerHandlers.Protection.cs` (`AttachTokenMetadata`) y `OpenIddictServerHandlers.cs` (`ValidateClaimGroup`).
- OpenIddict no aplica `prompt` ni `max_age` por su cuenta: lo hace el endpoint de autorización de la aplicación. El ejemplo oficial Velusia (`samples/Velusia/Velusia.Server/Controllers/AuthorizationController.cs`) usa `Properties.IssuedUtc` y un indicador en `TempData`, y su propio comentario advierte que ese indicador "doesn't guarantee that the user has accepted to re-authenticate". La POC lo reemplazó por la marca protegida.
- Valores de `amr`: RFC 8176 §2. No define un valor específico para passkeys. `"hwk"` (prueba de posesión de una clave protegida por hardware) es una elección provisional: una passkey sincronizada en iCloud Keychain no está estrictamente ligada al hardware.

**Qué significa para los requisitos.** RS-14 es viable tal como está escrito, pero el diseño debe incluir:

- un `SignInManager` propio (o equivalente) que fije `amr` y `auth_time`;
- `auth_time` guardado como claim, no derivado de `IssuedUtc`;
- la verificación estricta de `prompt=login` y `max_age` en `/connect/authorize`;
- la elección definitiva de los valores de `amr`.

### Comprobación 3: RP ID `localhost` con puertos distintos, y Playwright a través de las redirecciones

**Qué se hizo.**

- **Prueba 3a:** el flujo completo con el autenticador virtual de Chrome (CDP `WebAuthn.addVirtualAuthenticator`), y después las cookies:
  - con las dos sesiones abiertas;
  - al cerrar solo la de la web (`/authentication/logout-local`);
  - al volver a entrar (SSO);
  - al cerrar solo la del servidor de identidad.
- **Prueba 3b:**
  1. Se piden las opciones de la passkey al servidor de identidad, que guarda el challenge en su cookie.
  2. La ceremonia se hace en `https://localhost:7102/passkey-probe.html`, una página servida por la web.
  3. La credencial se envía por el formulario real de `/Account/Login`.
  4. Se bloquea la petición de opciones nuevas de la mediación condicional, para que el challenge no cambie. Identity valida el challenge **antes** que el origin (`PasskeyHandler.VerifyClientDataAsync`), así que sin este bloqueo el rechazo sería por el challenge y no probaría nada sobre el origin.
- **Prueba 3b-control:** el mismo procedimiento, con la ceremonia en el origin del servidor de identidad.

**Qué pasó.**

- **3a:** las dos sesiones conviven. Nombres de cookie: `__Host-poc-idp`, `__Host-poc-idp-af`, `__Host-poc-web` (en trozos `C1`–`C3`), `__Host-poc-web-af`, y las temporales del flujo OIDC `poc-web-correlation.<id>` y `poc-web-nonce.<id>`. Todas las de sesión son `Secure`, `HttpOnly`, `Path=/` y sin `Domain`. Cerrar la sesión de la web no cambia la cookie del servidor de identidad, y cerrar la del servidor de identidad no cambia ningún trozo de la cookie de la web (la web sigue con sesión).
- **3b:** el navegador **sí** firma desde el origin de la web, porque el RP ID `localhost` es válido ahí; `clientDataJSON.origin` es `https://localhost:7102`. El servidor rechaza la respuesta y el log dice: `Passkey assertion failed: The authenticator response had an invalid origin 'https://localhost:7102'.`
- **3b-control:** inicia sesión. El rechazo de 3b se debe solo al origin.

**Evidencia.** Pruebas `check3-origin-cookies.spec.ts › 3a`, `› 3b` y `› 3b-control`, y `evidence/server-log-excerpts.txt`.

**Sorpresa: Identity no compara con una lista fija de origins.** Si `ValidateOrigin` no está configurado, `PasskeyHandler.ValidateOriginAsync` acepta cuando `clientData.origin` es igual al header `Origin` de **la misma petición**. Fuente: `PasskeyHandler.cs`, `release/10.0`. Las pruebas xUnit de `OriginValidationTests` lo muestran:

| Prueba | Resultado |
|---|---|
| `Default_RejectsWebOrigin_WhenSubmittedFromTheIdentityServerPage` | Firma de 7102 enviada con `Origin: 7101`: se rechaza, como en 3b. |
| `Default_AcceptsWebOrigin_WhenTheRequestOriginHeaderMatches` | Firma de 7102 enviada con `Origin: 7102`: **se acepta**. |
| `ExplicitAllowList_RejectsWebOrigin_EvenWhenTheRequestOriginHeaderMatches` | Con `IdentityPasskeyOptions.ValidateOrigin` y el origin fijo del servidor de identidad, se rechaza, y el inicio de sesión legítimo sigue funcionando. |

En el flujo real, la segunda prueba la frenan el token antiforgery y el challenge guardado en la cookie del servidor de identidad, porque una página de otro origin no puede leerlos. Aun así, RS-12 pide aceptar **solo** el origin del servidor de identidad, y eso exige configurar `ValidateOrigin`.

**Otras fuentes.**

- Prefijo `__Host-`: RFC 6265bis, §4.1.3.2.
- Las cookies de correlación y de nonce del handler OIDC usan por defecto la ruta del callback (`/signin-oidc`), así que no pueden llevar `__Host-`, que exige `Path=/`. En la POC se renombraron con el prefijo `poc-web-`.

**Qué significa para los requisitos.**

- RS-12: agregar `ValidateOrigin` con una lista fija.
- RS-21: se cumple, con una excepción que hay que documentar: las cookies temporales del flujo OIDC no pueden llevar `__Host-`.
- RNF-06: Playwright atraviesa las redirecciones con el autenticador virtual, sin problemas con el Chrome instalado.

### Comprobación 4: Back-Channel Logout en OpenIddict

**Qué se hizo.** Se buscó en el código y en la documentación de OpenIddict.

| Dónde | Qué se encontró |
|---|---|
| Código 7.10.0 | No aparecen `logout_token` ni `backchannel_logout`, ni el claim `sid`. El discovery de la POC no anuncia `backchannel_logout_supported`. |
| Documentación (`openiddict-documentation`, `main`) | "backchannel" aparece solo en el sentido de comunicación servidor a servidor (PAR, flujo de código), nunca como cierre de sesión. |
| Issue [#2175](https://github.com/openiddict/openiddict-core/issues/2175), "Consider supporting backchannel logout" | Abierto, con el hito `8.0.0-preview.7`. El mantenedor dice que hacen falta modelos nuevos de sesión, posibles solo en una versión mayor; que las sesiones (`sid`) se agregaron en 8.0.0-preview.3; y que Back-Channel Logout llegaría en una *preview* de 8.0. También dice que Front-Channel Logout no se va a implementar. |
| `8.0.0-preview.7` y rama `dev` (2026-11-29) | Ya están `IOpenIddictSessionManager` y el claim `sid`, pero **todavía no** hay `logout_token` ni `backchannel_logout`. |

Del lado de la web, el handler OIDC de Microsoft tampoco recibe logout tokens. Solo tiene `RemoteSignOutPath` (`/signout-oidc`), que es Front-Channel Logout. Fuente: `dotnet/aspnetcore`, `release/10.0`, `src/Security/Authentication/OpenIdConnect/src/OpenIdConnectHandler.cs`.

**Resultado: Falla.** No se probó un logout token porque no hay nada que lo emita.

**Qué haría falta para implementarlo sobre 7.10.0** (estimación, no verificada):

1. **Identificador de sesión estable.** Un claim `sid` en la cookie de Identity, creado al iniciar sesión y conservado en las renovaciones, con el mismo mecanismo que `auth_time` en `PocSignInManager`, y copiado al ID token.
2. **Registro de sesiones** en el servidor de identidad: qué clientes recibieron tokens en cada `sid`. Sería una tabla propia, porque 7.10.0 no tiene entidad de sesión.
3. **Emisión del logout token** (OpenID Connect Back-Channel Logout 1.0, §2.4): un JWT firmado con `iss`, `aud`, `iat`, `jti`, `sub`, `sid` y `events`, enviado por POST al `backchannel_logout_uri` del cliente cada vez que se revoca una sesión. Hay que acceder a las credenciales de firma de OpenIddict y manejar reintentos.
4. **Endpoint en la web** que valide el logout token según §2.6 (firma, `iss`, `aud`, `events`, sin `nonce`, `jti` no repetido) y borre del `SessionStore` los tickets de ese `sid` o `sub`. Depende de RS-19.
5. **Pruebas de integración** de cada validación, más un límite de confianza nuevo en el threat model.

Estimación: de 1 a 2 días de trabajo, más pruebas. El riesgo es mantener código propio de protocolo que OpenIddict 8.0 va a traer de serie.

**Versión simple (RS-23): Pasa.**

- **Qué se hizo:** la POC fija el access token en 20 s (`Poc:AccessTokenLifetimeSeconds`). La web renueva con el refresh token cuando faltan 5 s (`Oidc:RefreshSkewSeconds`), con un `CookieOidcRefresher` adaptado del ejemplo de Microsoft. La página `/poc/tokens` del servidor de identidad revoca todos los tokens del usuario con `IOpenIddictTokenManager.RevokeBySubjectAsync`.
- **Control (4-control):** sin revocar, al vencer el access token la web renueva y sigue con sesión (contador de renovaciones: 1).
- **Con revocación (4-simple):** se revocaron 4 tokens. Justo después, la web **seguía** con sesión: es el retraso que describe RS-23. Al tocar la renovación, el servidor de identidad respondió `400 invalid_grant` y la web cerró la sesión y **borró** su cookie, unos 12 s después de revocar. Log de la web: `La renovación falló (400, error=invalid_grant): se cierra la sesión de la web.`
- **Evidencia:** pruebas `check4-revocation.spec.ts › 4-control` y `› 4-simple`, y `evidence/server-log-excerpts.txt`.
- **Fuentes:** `CookieOidcRefresher` en `dotnet/blazor-samples`, `10.0/BlazorWebAppOidcBffServer/BlazorWebAppOidcServer/CookieOidcRefresher.cs`, que acompaña a la guía de Microsoft Learn citada en el ADR 0001. `RevokeBySubjectAsync`: OpenIddict 7.10.0, `IOpenIddictTokenManager.cs`.

**Cambios al ejemplo de Microsoft, cada uno con su motivo:**

| Cambio | Motivo |
|---|---|
| Margen configurable | El ejemplo renueva 5 minutos antes del vencimiento, más que la vida del access token de la demostración. |
| `SignOutAsync` además de `RejectPrincipal` | `RejectPrincipal` solo trata la petición como anónima y deja la cookie en el navegador. |
| Registro del motivo del fallo, sin el token | RS-39. |

**Qué significa para los requisitos.** RS-23 se confirma: el retraso máximo es la vida del access token menos el margen de renovación. RS-24 no se puede cumplir con OpenIddict 7.10.0 sin código propio. Ver el ADR 0002 propuesto en la sección 5.

### Comprobación 5: verificación de usuario

**Qué se hizo.**

1. Se revisó el valor por defecto en `IdentityPasskeyOptions` (`release/10.0`): `UserVerificationRequirement = "required"`. La POC lo fija explícito en `Identity/PocPasskeyOptions.cs`, junto con `AttestationConveyancePreference = "none"`.
2. Playwright, con el autenticador virtual en `isUserVerified: false`: registrar una passkey, y usar sin UV una passkey registrada con UV.
3. xUnit: `FakeAuthenticator.cs` arma respuestas WebAuthn reales (CBOR, clave COSE ES256 y firma ECDSA P-256) con UV en 1 o en 0, y las pasa por el `PasskeyHandler` de Identity, el mismo que usa `SignInManager`. Usa la configuración del servidor de identidad y EF Core sobre SQLite en memoria.

**Qué pasó.**

| Ceremonia | Navegador (Chrome 158, Playwright) | Servidor (xUnit) |
|---|---|---|
| Registro con UV = 0 | **Lo bloqueó el navegador.** "Error: No passkey was provided by the authenticator." (`NotAllowedError`). El autenticador no creó la credencial y el servidor no registró nada. | **Rechazado:** "User verification is required, but the authenticator data flags did not have the 'UserVerified' flag." |
| Autenticación con UV = 0 | **Lo bloqueó el navegador.** Mismo mensaje; ningún intento llegó al servidor. | **Rechazado:** mismo mensaje. |
| Controles con UV = 1 | — | Registro y autenticación aceptados. |
| Opciones que se envían al navegador | — | `authenticatorSelection.userVerification = "required"`, `attestation = "none"`, y `userVerification = "required"` en la autenticación. |
| Con `"preferred"` | — | UV = 0 **se acepta**. El rechazo depende de la configuración. |

**Evidencia.** Pruebas Playwright `check5-user-verification.spec.ts › 5-registro` y `› 5-autenticación`. Pruebas xUnit de `UserVerificationTests`: `Default_UserVerificationRequirement_IsRequired`, `Options_SentToTheBrowser_AskForRequiredUserVerification`, `Registration_WithUserVerified_IsAccepted`, `Registration_WithoutUserVerification_IsRejectedByServer`, `Authentication_WithUserVerified_IsAccepted`, `Authentication_WithoutUserVerification_IsRejectedByServer` y `Authentication_WithoutUserVerification_IsAccepted_WhenConfiguredAsPreferred`.

**Fuente.** `PasskeyHandler.VerifyAuthenticatorData`, `release/10.0`: si el requisito es `"required"` y el flag UV no está, lanza `PasskeyException.UserNotVerified()`. Se aplica al registro y a la autenticación.

**Qué significa para los requisitos.** RS-10 se cumple, con dos notas:

- Se fija `"required"` explícito aunque sea el valor por defecto, porque con `"preferred"` el servidor acepta UV = 0.
- La fila de la demostración "Respuesta con UV = 0 (autenticador virtual) → se rechaza" muestra el **rechazo del navegador**, no el del servidor. El del servidor se demuestra con la prueba de integración.

### Comprobación 6: AAGUID con `attestation: none`

**Resultado: Documentado.** Esta comprobación no tiene "Falla": registra qué llega al servidor.

**Qué se hizo.**

- La POC preparó la página `https://localhost:7101/Account/Manage/PasskeyDetails`. Lee el AAGUID del `attestationObject` que guarda Identity, con un lector CBOR mínimo (`Identity/AttestationObjectReader.cs`).
- Se probó primero con el autenticador virtual de Chrome: `fmt=none` y AAGUID `01020304-0506-0708-0102-030405060708`, el valor fijo del autenticador virtual. Prueba `check6-aaguid-page.spec.ts`.
- El instructor registró una passkey con Touch ID en Safari y otra en Chrome, cada una con un usuario distinto, el 2026-11-30.
- El formato (`fmt`) se leyó además directamente del `attestationObject` guardado en la base SQLite de la POC.

**Qué pasó.**

| Navegador | `fmt` | AAGUID | Autenticador según el AAGUID | UV | BE | BS | Transports |
|---|---|---|---|---|---|---|---|
| Safari 27.2 | `none` (`attStmt` vacío) | `fbfc3007-154e-4ecc-8c0b-6e020557d7bd` | Apple Passwords (iCloud Keychain) | sí | sí | sí | `internal`, `hybrid` |
| Chrome 158 | `none` (`attStmt` vacío) | `fbfc3007-154e-4ecc-8c0b-6e020557d7bd` | Apple Passwords (iCloud Keychain) | sí | sí | sí | `internal`, `hybrid` |

- Con `attestation: none`, **los dos navegadores envían el AAGUID real**, no ceros. Lo que se omite es la declaración de atestación: `attStmt` va vacío, así que el AAGUID **no está firmado** y no prueba qué autenticador se usó.
- En Chrome, la passkey quedó en iCloud Keychain: el AAGUID es el de Apple Passwords. Chrome también puede guardar passkeys en el administrador de contraseñas de Google, cuyo AAGUID es `ea9b8d66-4d01-1d21-3ce4-b6b48cb575d4` según la misma lista. **Esa variante no se probó.**
- BE y BS en 1: las passkeys son sincronizables y están sincronizadas. Es el *backup state* que RF-11 quiere mostrar.

**Evidencia.** Valores leídos por el instructor en la página de detalles. No se anotaron credenciales: el id de la credencial se muestra truncado y el AAGUID no es un secreto. `fmt` y `attStmt` se leyeron de la base de la POC. Los nombres vienen de `aaguid.json` de `passkeydeveloper/passkey-authenticator-aaguids` (commit `cd4f847a`).

**Fuentes.**

- Estructura del `attestationObject` y posición del AAGUID: WebAuthn nivel 3, §6.1 (authenticator data), §6.5 (attestation object) y §8.7 (formato `none`).
- Correspondencia entre AAGUID y nombre: la lista comunitaria citada arriba. No es una fuente oficial de Apple ni de Google.

**Qué significa para los requisitos.**

- **RF-11 puede sugerir nombres** a partir del AAGUID ("Apple Passwords", "Google Password Manager"…), con "Passkey N" cuando el AAGUID no está en la lista o es todo ceros.
- Por RNF-11 (sin internet), la lista tiene que ir **copiada en el repositorio**, con su versión y su licencia revisadas, no consultada en línea.
- Como el AAGUID no viene firmado, el nombre es solo una sugerencia de interfaz y **nunca** una decisión de seguridad. Eso es coherente con RS-11 (sin atestación).
- El *backup state* (BS) está disponible y se puede mostrar en la lista.

### Comprobación 7: envoltorio del pepper y `SuccessRehashNeeded`

**Qué se hizo.**

- `Identity/PepperedPasswordHasher.cs` envuelve un `IPasswordHasher` y cifra con AES-GCM el hash que produce el de Identity. Usa nonce de 96 bits y tag de 128 bits.
- El dato asociado es `"<id del usuario>|<versión de la clave>"`, y el formato guardado es `pep1:<versión>:<base64(nonce||tag||cifrado)>`.
- Si el hash interno pide recalcularse, devuelve `SuccessRehashNeeded`. También lo devuelve si el hash está cifrado con una versión anterior del pepper, para rotarlo sin el usuario.
- La clave se genera en cada prueba. El envoltorio no se registra en el servidor de identidad de la POC.

**Qué pasó.** Las 9 pruebas de `PepperedPasswordHasherTests` pasan:

| Prueba | Qué comprueba |
|---|---|
| `Verify_With100kStoredAnd220kConfigured_ReturnsSuccessRehashNeeded` | El resultado esperado. |
| `UserManager_RehashesWith220k_AndKeepsTheHashEncrypted` | De punta a punta con `UserManager`: usuario creado con 100.000 iteraciones; con 220.000 configuradas, `CheckPasswordAsync` devuelve verdadero y el hash guardado cambia. Sigue con el prefijo `pep1:1:` y, descifrado, el formato v3 de Identity indica 220.000 iteraciones. |
| `EncryptedHash_CopiedToAnotherUser_DoesNotVerify` | El hash del atacante, copiado a la fila de la víctima, devuelve `Failed`. |
| `Hash_WithoutThePepperKey_DoesNotVerify` | Sin la clave del pepper, el hash no sirve. |
| `PepperRotation_ReturnsSuccessRehashNeeded_ForOldKeyVersion` | Rotación del pepper sin el usuario. |
| `TamperedKeyVersion_DoesNotVerify` | Cambiar el número de versión guardado hace fallar la verificación. |
| `WrongPassword_Fails` y `Hash_Stored_IsEncrypted_NotTheIdentityFormat` | Controles. |

**Fuentes.**

- `PasswordHasher<TUser>` devuelve `SuccessRehashNeeded` cuando las iteraciones guardadas son menos que las configuradas, y `UserManager.CheckPasswordAsync` llama entonces a `UpdatePasswordHash`. Fuentes: `src/Identity/Extensions.Core/src/PasswordHasher.cs` y `UserManager.cs`, `release/10.0`. Este comportamiento ya estaba registrado en la bitácora.
- Enfoque del pepper: RS-03 (Dropbox, 2016). Tamaño del nonce de GCM: NIST SP 800-38D, §8.2.

**Qué significa para los requisitos.** RS-02 y RS-03 se confirman tal como están escritos. Detalle para el diseño: la versión de la clave también entra en el dato asociado, para que no se pueda cambiar el número de versión guardado.

## 4. Sorpresas

| # | Hallazgo | Dónde se vio | Impacto |
|---|---|---|---|
| S1 | Identity marca el inicio de sesión con passkey como `amr = "pwd"`. | Comprobación 2 (prueba con `Poc:FixPasskeyAmr=false`) | RS-14: hace falta un `SignInManager` propio. |
| S2 | Por defecto, el origin de la passkey se compara con el header `Origin` de la petición, no con una lista fija. | Comprobación 3 (xUnit) | RS-12: configurar `ValidateOrigin`. |
| S3 | `SecurityStampValidator` pierde `amr` y reinicia `IssuedUtc`. `RefreshSignInAsync` conserva solo el primer `amr`. Con `ValidationInterval = 0` pasa en cada petición. | Comprobación 2 (código fuente) | RS-14 y RS-22: `auth_time` como claim y `OnRefreshingPrincipal`. |
| S4 | Con `ValidationInterval = 0`, `EnableAuthenticator.razor` de la plantilla cierra la sesión durante la activación del TOTP, porque cambia el sello sin renovar la cookie. | Comprobación 1 | RS-22: revisar todas las páginas que cambian el sello. |
| S5 | El ejemplo oficial de OpenIddict para `prompt=login` no garantiza la reautenticación (lo dice su propio comentario) y usa `IssuedUtc`. | Comprobación 2 | RS-14: usar la verificación estricta de la POC. |
| S6 | La página de inicio de sesión de la plantilla intenta la passkey con mediación condicional (autofill) al cargar, y el autenticador virtual de Chrome la completa sin interacción. | Comprobación 1 | Las pruebas E2E deben controlarlo (`WebAuthn.setAutomaticPresenceSimulation`). En la demostración, el navegador ofrece la passkey en el campo de correo. |
| S7 | El enlace a "código de recuperación" de `LoginWith2fa` pierde la URL de regreso. | Comprobación 1 (1c) | RF-09: corregir la página (codificar la URL). |
| S8 | Chrome bloquea las ceremonias con UV = 0 antes de enviarlas. | Comprobación 5 | La demostración de RS-10 muestra el rechazo del navegador; el del servidor, la prueba xUnit. |
| S9 | El handler OIDC de Microsoft guarda los tokens en la cookie (3 trozos) y no recibe logout tokens. Sus cookies de nonce y correlación no pueden llevar `__Host-`. | Comprobaciones 3 y 4 | Confirma la necesidad de `SessionStore` (RS-19); RS-21 con excepción documentada. |
| S10 | El `CookieOidcRefresher` de Microsoft renueva 5 minutos antes del vencimiento y `RejectPrincipal` no borra la cookie. | Comprobación 4 | Ajustes ya hechos en la POC; van al diseño. |
| S11 | El discovery de OpenIddict anuncia `code_challenge_methods_supported: ["plain", "S256"]`. El handler de Microsoft usa `S256`. | Prueba de humo | Revisar en el diseño si se limita a `S256` (RFC 9700 §2.1.1). **No se verificó cómo hacerlo.** |
| S12 | Back-Channel Logout está en camino en OpenIddict 8.0 (sesiones y `sid` ya en `8.0.0-preview.7`). | Comprobación 4 | El ADR 0002 puede dejar abierta la puerta a migrar. |
| S13 | `OpenIddict.AspNetCore` trae también `OpenIddict.Client` como dependencia transitiva. | Entorno | Ninguno funcional; se nota en el inventario de dependencias. |
| S14 | Con `attestation: none`, Safari y Chrome envían el AAGUID real (Apple Passwords), no ceros; solo omiten la declaración firmada. Chrome guardó la passkey en iCloud Keychain. | Comprobación 6 | RF-11 puede sugerir nombres; el AAGUID no sirve como control. |

## 5. Cambios propuestos

No se modificó ningún documento aprobado. Esto es lo que propongo para que el instructor decida.

### ADR nuevo, 0002, "Propagación del cierre de sesión"

Aprobado por el instructor con la opción 1 y escrito como [ADR 0002](../adr/0002-logout-propagation.md), en estado Propuesto hasta su revisión.

- **Contexto:** RS-23 y RS-24 y el resultado de la comprobación 4. OpenIddict 7.10.0 no emite logout tokens, el handler OIDC de Microsoft no los recibe, y OpenIddict 8.0 los planea pero hoy está en *preview* y sin la función.
- **Opciones:**
  1. **Versión simple:** revocar refresh tokens, y la web cae al fallar la renovación.
  2. **Back-Channel Logout propio sobre 7.10.0:** estimado de 1 a 2 días más pruebas, con código de protocolo propio.
  3. **Esperar a OpenIddict 8.0:** dependencia en *preview*, sin fecha de versión estable.
- **Decisión propuesta:** opción 1 para el curso. Ya está probada (comprobación 4-simple), el retraso se controla con la vida del access token (1 minuto en el perfil de demostración) y no agrega código de protocolo. Back-Channel Logout queda como "Solo documentado": se explica en la teoría, con el límite de confianza servidor de identidad → web que agregaría. Se revisa si OpenIddict 8.0 sale estable con la función antes de la implementación.
- **Consecuencias:** cierre de sesión en la web con retraso de hasta la vida del access token. `CookieOidcRefresher` con margen configurable y cierre que borra la cookie. RS-24 pasa a "Solo documentado". El ticket del `SessionStore` puede guardar igual el `sid` (RS-19), para que una migración futura sea directa.

### ADR 0001

- **Estado:** cambiar de "Aceptada el 2026-11-29, condicionada a la POC…" a "Aceptada; condición cumplida por la POC 0001 (2026-11-30)". Que sea "con cambios" se refleja en los requisitos y en el ADR 0002, no editando la decisión.

### Bitácora y requisitos

| Documento | Cambio propuesto |
|---|---|
| RS-10 | Agregar que el valor por defecto `"required"` se verificó y se fija explícito (con `"preferred"` el servidor acepta UV = 0), y que la demostración con el autenticador virtual muestra el rechazo del navegador; el del servidor se cubre con una prueba de integración. Estado: Aprobado (verificado en la POC). |
| RS-12 | Agregar `IdentityPasskeyOptions.ValidateOrigin` con el origin fijo del servidor de identidad, porque por defecto Identity compara con el header `Origin` de la petición. Agregar una prueba de integración que lo verifique. |
| RS-14 | Agregar al diseño: `amr` y `auth_time` los fija la aplicación (Identity pone `"pwd"` para passkeys); `auth_time` se guarda como claim en la cookie y se conserva en las renovaciones; `/connect/authorize` verifica `prompt=login` y `max_age` de forma estricta (marca protegida), no como el ejemplo Velusia. Los valores de `amr` se deciden en el diseño (decisión del instructor; RFC 8176 no tiene uno para passkeys). |
| RS-21 | Agregar la excepción: las cookies de nonce y de correlación del handler OIDC usan la ruta del callback y no pueden llevar `__Host-`; se les pone un nombre propio. |
| RS-22 | Agregar: con `ValidationInterval = 0`, toda página que cambie el sello debe llamar a `RefreshSignInAsync` para la sesión actual, incluidas `EnableAuthenticator` (al generar la clave y al activar) y la reconfiguración del TOTP; y `OnRefreshingPrincipal` debe conservar `amr` y `auth_time`. |
| RS-23 | Estado: Aprobado (verificado en la POC). Agregar: el retraso es la vida del access token menos el margen de renovación, y al fallar la renovación la web borra su cookie (`SignOutAsync`), no solo rechaza el principal. |
| RS-24 | Pasar a **Solo documentado**, según el ADR 0002. Origen: POC 0001. |
| RF-11 | Sigue en **Si da el tiempo**. Safari y Chrome envían el AAGUID real con `attestation: none`. El nombre se sugiere con una copia local de una lista de AAGUID, y "Passkey N" si no está en la lista o es todo ceros. El AAGUID no está firmado: es solo una sugerencia, nunca un control. Copiar la lista (por ejemplo, `passkeydeveloper/passkey-authenticator-aaguids`) es una dependencia nueva: queda **Pendiente** de revisar su versión y su licencia (decisión del instructor). |
| RF-09 | Agregar: corregir el enlace de `LoginWith2fa` a `LoginWithRecoveryCode`, que hoy pierde la URL de regreso a `/connect/authorize`. |
| RS-03 | Estado: Aprobado (verificado en la POC). Agregar que la versión de la clave también va en el dato asociado. |
| Bitácora (la actualiza el instructor) | Nueva fila "POC 0001 terminada", con enlace a este informe. Actualizar la fila del paso 3 de "Dónde estamos en el proceso". Nuevas filas para la dependencia `Microsoft.AspNetCore.Authentication.OpenIdConnect` 10.0.15 (aprobada el 2026-11-30) y para el ADR 0002 cuando se decida. |
| Bitácora, fila de la pregunta 16 | Dice "verificar en la POC si OpenIddict lo soporta; si no, implementarlo o revocar refresh tokens con retraso": actualizar con el resultado. |
| Requisitos, "Pendientes de la POC" | Marcar como resueltas las cinco preguntas. |

## 6. Recomendación

**Aceptar el ADR 0001 con cambios, sin la condición.** No hace falta ir a Fido2NetLib ni a la opción A.

- La combinación exacta funciona: passkeys de Identity (.NET 10) en la página de inicio de sesión de un servidor OpenIddict 7.10.0, con una web cliente OIDC en otro puerto. Funciona con las APIs públicas de los dos productos y con la plantilla oficial como base (comprobaciones 1, 2, 3, 5 y 7).
- Los cambios no afectan la arquitectura; son código de la aplicación que el diseño debe incluir:
  - un `SignInManager` propio para `amr` y `auth_time`;
  - la verificación estricta de `prompt` y `max_age`;
  - `ValidateOrigin` con lista fija;
  - `RefreshSignInAsync` después de cada cambio de sello;
  - el `CookieOidcRefresher` ajustado.
- La única pieza que falla, Back-Channel Logout (comprobación 4), tiene una alternativa probada que ya era la imprescindible en los requisitos (RS-23). Se decide en el ADR 0002.

## Cierre

La comprobación 6 la ejecutó el instructor el 2026-11-30 con Touch ID en Safari 27.2 y en Chrome 158. Los resultados están en la sección 3. Falta la revisión del informe antes de hacer el commit en `main`.
