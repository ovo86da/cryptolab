# Registro del cliente OIDC y configuración del servidor de identidad

- **Versión:** 1.1 · 7 de diciembre de 2026. Se quita el buzón de la tabla de puertos: ningún componente envía correo y `up` no usa Docker.
- **Versión 1.0** · 30 de noviembre de 2026 (paso 5)
- **Requisitos:** RS-14, RS-18, RS-19, RS-20, RS-21, RS-22, RS-23, RS-57, RS-58 y RF-21 de los [requisitos 1.3](requirements.md).
- **Relacionado:** [ADR 0001](adr/0001-web-and-api-architecture.md), [ADR 0002](adr/0002-logout-propagation.md), [POC 0001](poc/0001-passkeys-openiddict.md), [threat model 0.4](threat-model.md), [`openapi.yaml`](../openapi.yaml), [plan de tareas](implementation-plan.md).

Este documento es el contrato entre los tres componentes: qué registra el servidor de identidad, qué tokens emite y cómo los usan la web y la API. Lo que no se pudo comprobar está marcado **por verificar**, con la tarea del plan que lo resuelve.

## 1. Componentes y puertos

Puertos fijos (pregunta 8, RNF-10). `up` publica estas URLs en loopback, no en la red del aula. El banco y el mismo sitio de la página de ataque van en `https://localhost`; el otro sitio es `http://127.0.0.1:7198` porque el certificado de desarrollo no cubre la IP.

| Componente | URL | Notas |
|---|---|---|
| Servidor de identidad (`CryptoLab.Identity`) | `https://localhost:7101` | Emisor (`iss`): `https://localhost:7101/`. RP ID de las passkeys: `localhost`. |
| Web (`CryptoLab.Web`) | `https://localhost:7102` | Cliente OIDC confidencial y BFF. |
| API (`CryptoLab.Api`) | `https://localhost:7103` | Recurso `cryptolab-api`. |
| Página de ataque (`tools/CryptoLab.AttackPage`) | `https://localhost:7199` y `http://127.0.0.1:7198` | Solo para la demostración de RS-12, RS-53 y RS-54. Nunca está en una lista de permitidos. |

## 2. Servidor de identidad (OpenIddict 7.10.0)

| Tema | Configuración | Requisito |
|---|---|---|
| Endpoints | `/connect/authorize` (con *passthrough*), `/connect/token`, `/connect/endsession` (con *passthrough*), `/connect/revoke` (RFC 7009), discovery y JWKS. | ADR 0001, RF-21 |
| Flujos | Solo código de autorización y `refresh_token`. Sin implícito, sin *client credentials*, sin *password*. | RS-58 |
| PKCE | Obligatorio para todos los clientes, solo `S256`. El discovery anuncia hoy también `plain` (POC, S11); cómo quitarlo es **por verificar** (T05). | RS-58, T-30 |
| Claves de firma y cifrado | **Efímeras** (`AddEphemeralSigningKey`, `AddEphemeralEncryptionKey`), como en la POC. Reiniciar el servidor de identidad invalida todos los tokens emitidos. En producción: certificados en un KMS o un HSM. Que no queden en disco: **por verificar** (T05). | RS-58 |
| Access token | JWT **sin cifrar** (`DisableAccessTokenEncryption`), para que la API lo valide con el handler JWT de Microsoft y se pueda decodificar en clase. | RS-58 |
| Tokens de referencia | No se usan. Qué guarda OpenIddict en sus tablas (pregunta 19): T05 lo comprueba en la base. Si guarda el contenido de los refresh tokens, se documenta como hallazgo. | T-93 |
| Claims del access token | `sub`, `aud` = `cryptolab-api`, `scope`, `auth_time` y `amr`. Que `auth_time` y `amr` lleguen al access token hay que configurarlo con los *destinations* de OpenIddict (**por verificar**, T05). | RS-14, RS-20 |
| Claims del ID token | `sub`, `auth_time`, `amr`, `sid` no (OpenIddict 7.10.0 no lo tiene). | RS-14 |
| Valores de `amr` | Passkey: `["hwk"]` (RFC 8176 §2; lo fija el `SignInManager` propio, porque Identity pone `pwd`, POC S1). Contraseña con TOTP o con código de recuperación: `["mfa"]`, el valor que ya pone Identity. El método exacto (passkey, TOTP o código) va en la auditoría (RS-38), no en `amr`. | RS-14, US-02 punto 2, US-05 ❌9 |
| `prompt=login` y `max_age` | Verificación estricta en `/connect/authorize` con la marca protegida de la POC: el código solo se emite si `auth_time` es igual o posterior a la hora del pedido. | RS-14 |
| Data Protection | Anillo **efímero**, en memoria, con nombre de aplicación `CryptoLab.Identity`. | RS-57 |
| Cookie de sesión | `__Host-cryptolab-idp`. Vence a los 15 minutos de inactividad (expiración deslizante) y a las 8 horas desde `auth_time` (se comprueba al validar la cookie), para no durar más que la sesión de la web. Antiforgery: `__Host-cryptolab-idp-af`. | RS-19, RS-21 |
| Sello de seguridad | `ValidationInterval = 0`; `OnRefreshingPrincipal` conserva `amr` y `auth_time`. | RS-22 |
| Origins de las passkeys | `ValidateOrigin` con la lista fija `https://localhost:7101`. | RS-12 |

### Vidas de los tokens (pregunta 7)

| Valor | Normal | Perfil de demostración | Motivo |
|---|---|---|---|
| Access token | 5 minutos | 1 minuto | Corto, porque la API no consulta al servidor de identidad (RS-45). En la demostración se ve la revocación (RS-23). |
| Margen de renovación de la web | 60 segundos | 15 segundos | Menor que la vida del access token (ADR 0002). Retraso máximo de la revocación en la web: 4 minutos normal, 45 segundos en la demostración. |
| Refresh token | 8 horas, rotativo | Igual | Nunca más que la sesión de la web (RS-19). Además, el servidor de identidad rechaza la renovación si pasaron 8 horas desde `auth_time` (con el *passthrough* del endpoint de token; **por verificar**, T05). |
| Código de autorización | Valor por defecto de OpenIddict (**por verificar**, T05) | Igual | |
| Sesión de la web | 15 minutos de inactividad, 8 horas absolutas | Igual | RS-19. |

## 3. Cliente `cryptolab-web`

Se registra al arrancar el servidor de identidad, en todos los entornos (los usuarios del *seed* solo en Development, RF-01).

| Campo | Valor |
|---|---|
| `client_id` | `cryptolab-web` |
| Tipo | Confidencial |
| Consentimiento | Implícito: es una aplicación propia, sin pantalla de consentimiento |
| Secreto | 32 bytes aleatorios en base64url. Lo genera la herramienta local (`keys init`) en `<KeysPath>/web-client.secret`, con `600` en macOS y Linux, igual que los `.key` (RS-35). El servidor de identidad lo lee al arrancar y lo registra (OpenIddict lo guarda con hash); la web lo lee del mismo archivo. Nunca en Git ni en `appsettings.json`. |
| Redirect URIs | `https://localhost:7102/signin-oidc` (exacta) |
| Post-logout redirect URIs | `https://localhost:7102/signout-callback-oidc` (exacta) |
| Grant types | `authorization_code`, `refresh_token` |
| Response types | `code` |
| Endpoints permitidos | autorización, token, cierre de sesión, revocación |
| Scopes | `openid`, `offline_access`, `cryptolab_api`. Qué permisos de scope exige OpenIddict para `offline_access`: **por verificar** (T05). |
| Requisitos | PKCE obligatorio (`S256`) |

Ilustración, no código definitivo (lo escribe T05):

```csharp
// Registro del cliente de la web: permisos mínimos (RS-58, threat model T-52).
new OpenIddictApplicationDescriptor
{
    ClientId = "cryptolab-web",
    ClientType = ClientTypes.Confidential,
    ConsentType = ConsentTypes.Implicit,
    ClientSecret = webClientSecret, // leído de <KeysPath>/web-client.secret, nunca de Git
    RedirectUris = { new Uri("https://localhost:7102/signin-oidc") },
    PostLogoutRedirectUris = { new Uri("https://localhost:7102/signout-callback-oidc") },
    Permissions =
    {
        Permissions.Endpoints.Authorization,
        Permissions.Endpoints.Token,
        Permissions.Endpoints.EndSession,
        Permissions.Endpoints.Revocation,
        Permissions.GrantTypes.AuthorizationCode,
        Permissions.GrantTypes.RefreshToken,
        Permissions.ResponseTypes.Code,
        Permissions.Prefixes.Scope + "cryptolab_api"
    },
    Requirements = { Requirements.Features.ProofKeyForCodeExchange }
}
```

El scope `cryptolab_api` se registra con el recurso `cryptolab-api`, que pasa a ser el `aud` del access token.

## 4. Web (BFF)

| Tema | Configuración | Requisito |
|---|---|---|
| Handler OIDC | `Microsoft.AspNetCore.Authentication.OpenIdConnect` 10.0.x, `ResponseType = "code"`, PKCE, `SaveTokens = true` en el ticket, scopes `openid offline_access cryptolab_api`, `MapInboundClaims = false`. | ADR 0001, bitácora |
| Cookie de sesión | `__Host-cryptolab-web`, `HttpOnly`, `Secure`. Ticket en un `SessionStore` **en memoria** con el usuario y un identificador de sesión. 15 minutos de inactividad, 8 horas absolutas. | RS-19, RS-21 |
| Cookies temporales | `cryptolab-web-correlation.<id>` y `cryptolab-web-nonce.<id>`, en `/signin-oidc` (sin `__Host-`, excepción de RS-21). | RS-21 |
| Renovación | `CookieOidcRefresher` ajustado (ADR 0002): margen configurable; si falla, `SignOutAsync` y se registra el motivo, nunca el token. | RS-23 |
| Cerrar sesión (RF-21) | 1. Revoca su refresh token en `/connect/revoke` (RFC 7009). 2. Borra el ticket y la cookie. 3. Redirige a `/connect/endsession` con `id_token_hint` y el `post_logout_redirect_uri` registrado. Si la revocación falla, igual borra el ticket (falla cerrada). | RF-21, RS-23 |
| Data Protection | Anillo efímero, nombre de aplicación `CryptoLab.Web`. Antiforgery: `__Host-cryptolab-web-af`. | RS-57, RS-53 |
| Cabeceras | `Content-Security-Policy: frame-ancestors 'none'` y `X-Frame-Options: DENY` en los tres componentes. | RS-54 |

## 5. API

| Tema | Configuración | Requisito |
|---|---|---|
| Validación | `Microsoft.AspNetCore.Authentication.JwtBearer` 10.0.x. `Authority = https://localhost:7101/`, `Audience = cryptolab-api`, `RequireHttpsMetadata = true`, `MapInboundClaims = false`. Política que exige `cryptolab_api` en `scope`. Rechaza `alg: none` y otros emisores (US-18 ❌10). Que solo acepte `typ` `at+jwt` (y así nunca un ID token): **por verificar** (T13); el ID token igual se rechaza por la audiencia. | RS-20, RS-58 |
| Dueño | El claim `sub` del token. | RS-25 |
| Rate limiting | `AddRateLimiter` de ASP.NET Core, ventana fija, 10 consultas por minuto por `sub`, solo en `/v1/recipients/{accountNumber}`. Responde 429 con `Retry-After`. | RS-33 |

## 6. Reautenticación de una transferencia (pregunta 12)

El mecanismo usa el `401` con `insufficient_user_authentication` y `max_age` de RFC 9470, `prompt=login` y `max_age=0` de OpenID Connect, y los claims `sub` y `auth_time` del access token. No implementa RFC 9396 completo. La idea de RFC 9396 (ligar la autorización a la operación) la cumple la API con un **desafío de step-up** que guarda ella misma: cuando pide reautenticación, anota el usuario, la `Idempotency-Key`, el hash de (origen, destino, monto), la hora y un id al azar. Ese id va en el `401`. La web lo envía al pedir la reautenticación, como parámetro `step_up_id` de `/connect/authorize`. El servidor de identidad lo copia al access token en el claim `step_up_id`. Es el único claim propio de este flujo; lo aprobó el instructor para T18b. T15 guarda el desafío sin ese id.

La prueba de que el usuario se reautenticó es un access token nuevo cuyo `auth_time` es posterior a la hora del desafío, tiene menos de 2 minutos y trae el `step_up_id` de ese desafío. La API la acepta solo para esa transferencia, y la consume en la misma transacción (`sub` + `auth_time`, una sola vez). Un desafío creado antes, para otra operación, no se desbloquea con la reautenticación de una operación distinta: el claim no es su id. Si el atacante cambia el destino o el monto, no hay desafío que coincida y la API vuelve a pedir reautenticación (RS-18). Antes de llamar a la API, la web comprueba que el `sub` del ID token nuevo es el de su sesión. Si alguien se reautenticó con otra cuenta, el handler OIDC rechaza el callback en `OnTokenValidated`, la sesión de la web no cambia y no hay transferencia (RS-14, US-19 ❌10). Que `OnTokenValidated` pueda rechazar sin reemplazar la cookie actual es **por verificar** (T17).

```text
Web ──POST /v1/transfers (Idempotency-Key K)──────────────────▶ API
Web ◀─401 insufficient_user_authentication, max_age=0, id ───── API  (guarda el desafío: usuario, K, hash, hora, id)
Web ──/connect/authorize?prompt=login&max_age=0&step_up_id=id──▶ Servidor de identidad (passkey, o contraseña con TOTP)
Web ◀─código → tokens nuevos (auth_time reciente, claim step_up_id) ── Servidor de identidad
Web: ¿sub del ID token nuevo == sub de la sesión? Si no, descarta y no llama.
Web ──POST /v1/transfers (misma K, mismos datos, access token nuevo)──▶ API
API: desafío con ese id, hora < auth_time y auth_time de hace < 2 min, sin consumir → transfiere y consume.
```

## 7. Por verificar (resueltos en el plan de tareas)

| Qué | Tarea |
|---|---|
| Quitar `plain` de los métodos PKCE de OpenIddict. | T05 |
| Que las claves efímeras de OpenIddict no queden en disco. | T05 |
| Llevar `auth_time` y `amr` al access token con los *destinations*. | T05 |
| Rechazar la renovación si pasaron 8 horas desde `auth_time`. | T05 |
| Permiso de scope para `offline_access`; vida por defecto del código de autorización. | T05 |
| Qué guarda OpenIddict en sus tablas de tokens y autorizaciones (pregunta 19). | T05 |
| Que la API solo acepte `typ` `at+jwt`. | T13 |
| Que `OnTokenValidated` rechace el callback sin tocar la sesión actual de la web. | T17 |
