# ADR 0001: Arquitectura de la aplicación web, la API y la autenticación

- **Estado:** Aceptada el 2026-11-29. Condición cumplida por la [POC 0001](../poc/0001-passkeys-openiddict.md) el 2026-11-30.
- **Fecha:** 2026-11-29
- **Decide:** el instructor (David)
- **Relacionado:** [bitácora de decisiones](../decision-log.md)

## Contexto

CryptoLab es la aplicación de laboratorio del curso. Simula una aplicación bancaria con estas funciones:

- Inicio de sesión con passkeys, o con contraseña y un código TOTP.
- Contraseñas guardadas con hash, sal y pepper.
- Sesión que se puede revocar.
- Transferencias con todas las validaciones en el servidor: dueño de la cuenta, monto, saldo y límites.

Stack acordado: C#, Blazor y ASP.NET Core sobre .NET 10.

La aplicación se construye antes del curso con agentes de IA y se muestra en una demostración. Los estudiantes reciben el repositorio completo.

## Criterios de decisión

1. **Patrón reconocido en la industria.** No debe ser una combinación hecha solo para la clase, que en la exposición haya que justificar como "solo didáctica".
2. **Código visible.** Lo que se enseña (passkeys, sesión, tokens, validaciones) debe estar en el código del repositorio, no escondido en la configuración de un producto.
3. **Seguro por defecto.** Que las opciones por defecto del framework no dejen credenciales en el navegador.
4. **Revocación de sesión.** Cerrar sesión o eliminar una passkey debe invalidar la sesión de inmediato.
5. **Preparada para un segundo canal.** Una futura app móvil no debe obligar a rediseñar. La app móvil no se construye en el curso.
6. **Esfuerzo** razonable para construir y explicar.

## Opciones consideradas

### A. Un solo proyecto Blazor Web App con ASP.NET Core Identity

La interfaz y la lógica viven en la misma aplicación de servidor. La sesión es una cookie en el mismo dominio. Passkeys, TOTP y bloqueo por intentos vienen en la plantilla de .NET 10.

- **A favor:** es el patrón de la plantilla oficial, así que es reconocido. Es lo más simple de construir, mostrar y probar, y no hay tokens en el navegador.
- **En contra:** la lógica queda atada a la web; una app móvil necesitaría agregar una API. Se parece menos a la arquitectura habitual de los canales bancarios.

### B pura. SPA y API, con tokens en el navegador

- **A favor:** separa el frontend del backend.
- **En contra:** el access token vive en el navegador, donde un XSS o una dependencia maliciosa pueden robarlo. RFC 10017 dice que este patrón es vulnerable a todos los escenarios de ataque que analiza. Cerrar sesión no revoca el token. CORS y CSRF se configuran a mano. Las passkeys no vienen hechas para una SPA.
- **Resultado:** descartada.

### Mezcla inicial. Blazor Web App como BFF y API aparte, con un JWT emitido por la propia web

- **A favor:** la parte de BFF con API aparte es un patrón documentado.
- **En contra:** que la web emita sus propios JWT para la API no es el patrón estándar. En el patrón documentado, el token lo emite un proveedor de identidad.
- **Resultado:** descartada por no cumplir el criterio 1.

### B con BFF y servidor de identidad propio (OpenIddict)

Tres proyectos:

| Proyecto | Qué hace |
|---|---|
| **Servidor de identidad** | OpenIddict (OAuth 2.0 y OpenID Connect, licencia Apache 2.0) con ASP.NET Core Identity: passkeys, contraseña con TOTP, hash con sal y pepper. Emite los tokens. |
| **Web (BFF)** | Blazor Web App como cliente OIDC: flujo de código con PKCE, tokens guardados en el servidor y cookie de sesión en el navegador. |
| **API de cuentas y transferencias** | Valida los JWT del servidor de identidad (`iss`, `aud`, `exp`, firma) y vuelve a validar el dueño de la cuenta, el monto y el saldo. |

**Dónde viven las passkeys.** En el servidor de identidad, que ocupa el mismo lugar que tendría Keycloak. Su página de inicio de sesión ofrece entrar con passkey o con contraseña y TOTP, usando ASP.NET Core Identity. OpenIddict solo implementa el protocolo: autorización, token, discovery, claves públicas y PKCE.

El RP ID de las passkeys es el dominio del servidor de identidad. Por eso todas las aplicaciones que inician sesión a través de él comparten las mismas passkeys.

Si en producción se usara un producto (Keycloak, Entra ID u Okta), solo se reemplazaría el servidor de identidad. La web y la API no cambian, porque hablan OIDC estándar.

- **A favor:**
  - Cada pieza es un patrón reconocido. Microsoft documenta la Blazor Web App como BFF que llama a una API separada con JWT, y RFC 10017 pone el BFF como el patrón más seguro para aplicaciones de negocio.
  - Todo es código .NET visible.
  - Las diapositivas de OAuth, OIDC y PKCE se ven funcionando en la demostración.
  - Una app móvil sería solo otro cliente registrado, de tipo público con PKCE (RFC 8252).
- **En contra:**
  - Tres proyectos y más configuración.
  - Hay que probar con una POC que las passkeys de Identity de .NET 10 funcionen en la página de inicio de sesión del servidor de identidad. Hay un antecedente con otro producto: Duende IdentityServer con passkeys de ASP.NET Identity.

### Keycloak como proveedor de identidad

- **A favor:** es un producto maduro, con passkeys, OTP y códigos de recuperación.
- **En contra:** las passkeys y el inicio de sesión quedarían en la consola de Keycloak, no en el código. No cumple el criterio 2.
- **Resultado:** descartada para el curso. Se menciona como alternativa empresarial.

## Comparación

| Criterio | A | B pura | Mezcla inicial | B con BFF y OpenIddict | Keycloak |
|---|---|---|---|---|---|
| Patrón reconocido | Sí | Sí, pero desaconsejado | Parcial | Sí | Sí |
| Código visible | Sí | Sí | Sí | Sí | No |
| Seguro por defecto | Sí | No | Sí | Sí | Sí |
| Revocación de sesión | Con `SessionStore` | Requiere estado extra | Con `SessionStore` | Cookie con `SessionStore` y refresh tokens revocables | En Keycloak |
| Segundo canal | Requiere agregar una API | Sí | Parcial | Sí | Sí |
| Esfuerzo | Bajo | Alto | Medio | Medio-alto | Bajo en código, alto en configuración |

## Decisión

Se elige **B con BFF y OpenIddict**:

- **Servidor de identidad:** OpenIddict con ASP.NET Core Identity. Ofrece passkeys, contraseña con TOTP, y hash con sal y pepper.
- **Web:** Blazor Web App como BFF y cliente OIDC, con el flujo de código y PKCE.
- **API de cuentas y transferencias:** valida los JWT emitidos por el servidor de identidad.

Las pruebas E2E se escriben en TypeScript con Playwright. Las unitarias y de integración, en C# con xUnit.

**Condición:** la aceptación depende de la POC de passkeys de Identity en el servidor de identidad. Si la POC falla, las alternativas son:

1. Fido2NetLib para las passkeys dentro del servidor de identidad.
2. Volver a la opción A.

## Consecuencias

- Cambian las diapositivas del bloque 3 que muestran la estructura del repositorio, los roles y "La aplicación funcionando".
- Hay que hacer una POC de passkeys de Identity dentro del servidor OpenIddict antes de aprobar este ADR.
- La sesión del navegador es con estado (cookie con `SessionStore`), los access tokens son de vida corta y los refresh tokens se pueden revocar en el servidor de identidad.
- El threat model gana dos límites de confianza explícitos: navegador → web y web → API.

## Cómo se sumaría una app móvil

La app móvil no se construye en el curso. Si se sumara, se hace así:

1. **Registrar un cliente nuevo en el servidor de identidad.** Es un cliente público (sin secreto, porque una app se puede descompilar), con el flujo de código y PKCE obligatorio. Su URL de retorno debe ser HTTPS asociada a la app (Universal Links o App Links) y pide los mismos scopes de la API.
2. **Iniciar sesión con el navegador del sistema.** La app abre la misma página de inicio de sesión del servidor de identidad (`ASWebAuthenticationSession` en iOS, Custom Tabs en Android), como pide RFC 8252. Las passkeys del usuario funcionan sin cambios, porque el RP ID sigue siendo el dominio del servidor de identidad.
3. **Guardar los tokens en el almacén seguro del dispositivo.** Keychain en iOS, Keystore en Android. El access token es de vida corta, el refresh token rota en cada uso, y al cerrar sesión se revoca en el servidor de identidad.
4. **La API no cambia.** Valida los mismos tokens (`iss`, `aud`, scopes) y ya revisa el dueño de la cuenta, el monto y el saldo en cada operación. Si alguna operación se quiere limitar por canal, se revisa el cliente que pidió el token.
5. **La web (BFF) no cambia.**

Opcional, con más trabajo: usar la interfaz nativa de passkeys (Credential Manager en Android, AuthenticationServices en iOS) en vez del navegador. Requiere asociar la app con el dominio del servidor de identidad (`assetlinks.json` y `apple-app-site-association`) y exponer endpoints de inicio de sesión para la app.

El threat model suma un límite de confianza nuevo, dispositivo → API, con sus propios riesgos:

- dispositivos con root o jailbreak;
- robo de tokens del dispositivo;
- ingeniería inversa de la app;
- la atestación de la app (Play Integrity, App Attest), que se discute como control adicional.

## Referencias

- RFC 10017, OAuth 2.0 for Browser-Based Applications (BFF, agosto de 2026)
- RFC 8252, OAuth 2.0 for Native Apps
- RFC 9700, OAuth 2.0 Security Best Current Practice
- Microsoft Learn: Secure an ASP.NET Core Blazor Web App with OpenID Connect, patrón BFF
- Microsoft Learn: passkeys en ASP.NET Core Identity (.NET 10)
- OpenIddict: documentation.openiddict.com
