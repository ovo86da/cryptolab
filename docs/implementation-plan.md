# Plan de tareas de CryptoLab

- **Versión:** 1.0 · 30 de noviembre de 2026 (paso 5)
- **Estado:** borrador para la revisión del instructor.
- **Fuentes:** [requisitos 1.3](requirements.md), [historias de usuario 1.1](user-stories.md), [threat model 0.4](threat-model.md), [`openapi.yaml`](../openapi.yaml), [registro del cliente OIDC](oidc-client-registration.md), [ADR 0001](adr/0001-web-and-api-architecture.md), [ADR 0002](adr/0002-logout-propagation.md), [POC 0001](poc/0001-passkeys-openiddict.md) y el prompt [`prompts/03-design-contracts.md`](../prompts/03-design-contracts.md).

## Cómo usar este plan

- Las tareas van en el orden en que se hacen. Cada una es lo bastante acotada para delegarla a un agente, en su propia rama local, con revisión humana y merge local a `main` (plan maestro §7). Todo corre en local y el repositorio solo guarda el código.
- **Leer:** lo mínimo que la tarea necesita de contexto: ids de requisitos y casos ❌, operaciones de `openapi.yaml` y secciones de [`oidc-client-registration.md`](oidc-client-registration.md). Además, toda tarea sigue las "Reglas para el código" de la bitácora. El threat model y los casos de abuso no se leen en la implementación: son para la revisión de seguridad.
- **Prioridad:** la del requisito más alto que cubre. Primero se terminan todas las Imprescindibles (T01 a T20, incluidas T18b, T18c y T18d, y las correcciones S01 a S03 de la revisión de seguridad); las Si da el tiempo (T21 a T26) van después.
- **Casos ❌:** los casos negativos de las historias que la tarea debe convertir en pruebas (regla 7 del código). Una tarea no está terminada hasta que sus casos ❌ pasan. Los casos marcados *(Si)* son Si da el tiempo dentro de una tarea Imprescindible.
- **Por verificar:** lo que no se pudo comprobar en el diseño. La tarea lo comprueba primero; si el resultado contradice un requisito, se detiene y se consulta al instructor.
- **Dependencias:** solo las aprobadas (bitácora, POC 0001, RS-58). Ninguna tarea agrega una dependencia sin aprobación.
- El código sigue las "Reglas para el código" de la bitácora (RNF-16).

## Valores de diseño

Las respuestas a las preguntas abiertas están en [`requirements.md`](requirements.md), sección "Preguntas abiertas". Estos son los valores que usan las tareas; todos se leen de la configuración (RNF-13).

| Valor | Normal | Perfil de demostración | Pregunta |
|---|---|---|---|
| Fallos antes del bloqueo | 5 | 5 | 6 |
| Duración del bloqueo, según cuántas veces se bloqueó desde el último inicio exitoso | 1, 5, 15 y 60 minutos (tope) | Igual | 6 |
| Fallos de TOTP que obligan a cambiar la contraseña (RS-05) | 5 desde el último inicio exitoso | Igual | 6 |
| Access token | 5 minutos | 1 minuto | 7 |
| Margen de renovación de la web | 60 segundos | 15 segundos | 7 |
| Refresh token | 8 horas, rotativo | Igual | 7 |
| Sesión de la web y del servidor de identidad | 15 minutos de inactividad, 8 horas absolutas | Igual | 7, RS-19 |
| Puertos | Identidad 7101, web 7102, API 7103, página de ataque 7199 (y `127.0.0.1:7198`) | Igual | 8 |
| Consulta del titular | 10 por minuto por usuario, ventana fija | Igual | 15 |
| Ventana del TOTP | Pasos −1, 0 y +1, cada uno una sola vez y nunca uno anterior al último aceptado | Igual | 14, RS-06 |

## Dependencias aprobadas

| Paquete | Versión | Dónde |
|---|---|---|
| `OpenIddict.AspNetCore`, `OpenIddict.EntityFrameworkCore` | 7.10.0 | Identidad |
| `Microsoft.AspNetCore.Identity.EntityFrameworkCore` | 10.0.x | Identidad |
| `Microsoft.EntityFrameworkCore.Sqlite` | 10.0.x | Identidad, API, herramienta |
| `Microsoft.AspNetCore.Authentication.OpenIdConnect` | 10.0.x | Web |
| `Microsoft.AspNetCore.Authentication.JwtBearer` | 10.0.x | API (el "handler JWT de Microsoft" de RS-58) |
| `Net.Codecrete.QrCodeGenerator` | 3.2.1 | Identidad |
| `xunit`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk` | 2.9.3, 3.1.4, 17.14.1 | Pruebas |
| `@playwright/test`, `otpauth` | 1.65.1, 9.6.0 | `tests/e2e` (desarrollo) |

`10.0.x` se fija a la última versión de parche al crear la solución (T01), con Central Package Management (`Directory.Packages.props`), que es del SDK y no agrega dependencias. Las pruebas que necesitan controlar el reloj usan una subclase propia de `TimeProvider` (en el BCL), no `Microsoft.Extensions.TimeProvider.Testing`.

## Fase 1 · Andamiaje (etiqueta `stage-04-scaffolding`)

### T01 · Solución y proyectos

- **Prioridad:** Imprescindible · **Rol:** Backend · **Depende de:** —
- **Requisitos:** RNF-06, RNF-08, RNF-16, RS-35 (`.gitignore`).
- **Leer:** RNF-06, RNF-08, RNF-16, RS-35; la sección "Dependencias aprobadas" de este plan.
- **Qué hace:** `CryptoLab.sln`, `global.json` (ya existe), `Directory.Packages.props`, `.editorconfig` y `.gitignore` (`*.key`, `*.secret`, `data/`). Proyectos:
  - `src/CryptoLab.Identity`, a partir de `dotnet new blazor -au Individual` (.NET 10), como la POC;
  - `src/CryptoLab.Web`, Blazor Web App;
  - `src/CryptoLab.Api`, ASP.NET Core con controladores o *minimal APIs*;
  - `src/CryptoLab.Common`: configuración validada, cabeceras, manejador de errores, auditoría y logging comunes;
  - `tools/CryptoLab.Tool` (consola) y `tools/CryptoLab.AttackPage` (archivos estáticos);
  - `tests/CryptoLab.Tests` (xUnit) y `tests/e2e` (Playwright, TypeScript).
- **Casos ❌:** ninguno.
- **Hecho cuando:** `dotnet build` y `dotnet test` pasan con proyectos vacíos, y `npx playwright test` corre.

### T02 · Herramienta local: claves, arranque y estado inicial

- **Prioridad:** Imprescindible · **Rol:** Backend · **Depende de:** T01
- **Requisitos:** RS-35, RNF-10, RNF-12, RF-02, RS-58 (secreto del cliente).
- **Leer:** RS-35, RS-58, RNF-10, RNF-12, RF-02; US-21 ❌5; US-22 ❌12, ❌13; `oidc-client-registration.md` §1 (puertos) y §3 (secreto del cliente).
- **Qué hace:** `tools/CryptoLab.Tool`, en C#, para que el mismo comando funcione en macOS, Windows y Linux (RNF-10):
  - `keys init`: crea en `<KeysPath>` (por defecto `~/.cryptolab/keys`) `master.key`, `pepper.key` y `web-client.secret`. Se niega a sobrescribir un archivo existente. Usa `600` en macOS y Linux (`File.SetUnixFileMode`).
  - `up`: levanta los tres proyectos y la página de ataque en sus puertos. No usa Docker: ningún componente envía correo (2026-12-07).
  - `reset`: borra las bases de `data/`. Al arrancar en Development, cada componente crea el esquema con `EnsureCreated` (como la POC, sin `dotnet-ef`) y carga el *seed*. No toca los `.key`.
- **Casos ❌:** US-22 ❌12, ❌13 (`git check-ignore`, en una prueba xUnit que corre en local). US-21 ❌5 ya no aplica: ningún componente envía correo (2026-12-07).
- **Hecho cuando:** después de `keys init`, `up` y `reset`, la app vuelve al estado inicial de RF-01 y RF-24.

### T03 · Base común: configuración, claves, errores y cabeceras

- **Prioridad:** Imprescindible · **Rol:** Backend · **Depende de:** T01, T02
- **Requisitos:** RNF-11, RNF-13, RS-35, RS-36 *(Si)*, RS-54, RS-56, RS-57.
- **Leer:** RNF-11, RNF-13, RS-35, RS-36, RS-54, RS-56, RS-57; US-21 ❌4, ❌7; US-22 ❌6, ❌9, ❌11.
- **Qué hace:** en `CryptoLab.Common`, para los tres componentes:
  - valida la configuración al arrancar (límite diario mayor que el umbral, saldos de la demostración) y el perfil (`CryptoLab:Profile = Demo`);
  - lee los `.key` (solo el servidor de identidad); si falta uno, o en macOS y Linux tiene permisos más abiertos que `600`, no arranca y el log del operador dice qué archivo, sin el material;
  - manejador de errores genérico registrado en **todos** los entornos, también en Development, con el id de correlación;
  - `Content-Security-Policy: frame-ancestors 'none'` y `X-Frame-Options: DENY`;
  - Data Protection efímero con un nombre de aplicación por componente;
  - sin CDN ni fuentes externas.
- **Casos ❌:** US-21 ❌4, ❌7; US-22 ❌6, ❌11, ❌9 *(Si)*.
- **Por verificar:** qué API de .NET 10 da un anillo de Data Protection efímero que sirva para la autenticación por cookies.
- **Pendiente (revisión de T03):** US-22 ❌9 *(Si)*. Los `.key` de T02 son 32 bytes sin versión y la base todavía no guarda cuáles usa, así que esa comprobación no se hizo aquí.

## Fase 2 · Servidor de identidad

### T04 · Identity: sesión, cookies, sello y `SignInManager` propio

- **Prioridad:** Imprescindible · **Rol:** Backend · **Depende de:** T03
- **Requisitos:** RS-14 (`amr`, `auth_time`), RS-19, RS-21, RS-22 (`ValidationInterval = 0`, `OnRefreshingPrincipal`, `RefreshSignInAsync` en cada página que cambia el sello), RF-16.
- **Leer:** RS-14, RS-19, RS-21, RS-22, RF-16; US-05 ❌9; US-06 ❌5; `oidc-client-registration.md` §2 (filas de `amr`, cookie de sesión y sello); POC 0001, comprobaciones 1 y 2.
- **Qué hace:** cookie `__Host-cryptolab-idp` (15 minutos deslizantes y 8 horas desde `auth_time`), `SignInManager` propio (passkey: `amr = ["hwk"]`; `auth_time` como claim), quitar `Disable2fa` y su botón.
- **Casos ❌:** US-05 ❌9; US-06 ❌5.

### T05 · OpenIddict: endpoints, cliente y tokens

- **Prioridad:** Imprescindible · **Rol:** Backend · **Depende de:** T04
- **Requisitos:** RF-06, RF-21, RS-14 (`prompt=login` y `max_age` estrictos), RS-19, RS-20, RS-58.
- **Leer:** RF-06, RF-21, RS-14, RS-19, RS-20, RS-58; US-05 ❌8; US-12 ❌5, ❌6; US-13 ❌3; `oidc-client-registration.md` §2, §3 y §7; POC 0001, comprobación 2.
- **Qué hace:** todo lo de [`oidc-client-registration.md`](oidc-client-registration.md), secciones 2 y 3: endpoints (con `/connect/revoke`), cliente `cryptolab-web`, claves efímeras, `DisableAccessTokenEncryption`, solo `S256`, `auth_time` y `amr` en el access token, vidas de los tokens, y el límite de 8 horas desde `auth_time` en la renovación.
- **Casos ❌:** US-05 ❌8; US-12 ❌5, ❌6; US-13 ❌3.
- **Por verificar:** los seis puntos de la sección 7 de `oidc-client-registration.md` asignados a T05, incluida la pregunta 19 (qué guardan las tablas de tokens; si guardan el contenido de los refresh tokens, se documenta como hallazgo de T-93).

### T06 · Contraseñas: hash, pepper y bloqueo

- **Prioridad:** Imprescindible · **Rol:** Backend · **Depende de:** T04
- **Requisitos:** RS-02, RS-03, RS-04, RS-05 *(Si)*, RS-59 (se documenta).
- **Leer:** RS-02, RS-03, RS-04, RS-05, RS-59; US-01 ❌6, ❌9; US-05 ❌7; US-22 ❌2, ❌3, ❌8; los "Valores de diseño" de este plan; POC 0001, comprobación 7.
- **Qué hace:** PBKDF2 con 220.000 iteraciones; `PepperedPasswordHasher` de la POC (AES-GCM, dato asociado `usuario|versión`); `lockoutOnFailure: true`; bloqueo progresivo con los valores de esta página, guardando cuántas veces se bloqueó; el bloqueo frena todos los métodos, también la passkey (pregunta 18).
- **Casos ❌:** US-01 ❌6, ❌9; US-05 ❌7; US-22 ❌2, ❌3, ❌8 *(Si)*.
- **Por verificar:** si `PasskeySignInAsync` ya respeta el bloqueo. Si no, el `SignInManager` propio lo comprueba.

### T07 · TOTP y códigos de recuperación

- **Prioridad:** Imprescindible · **Rol:** Backend · **Depende de:** T06
- **Requisitos:** RF-07, RF-12, RS-06, RS-07, RS-08, RS-09, RF-09 *(Si)*.
- **Leer:** RF-07, RF-09, RF-12, RS-06, RS-07, RS-08, RS-09; US-01 ❌3, ❌4, ❌5, ❌10, ❌11; US-24 ❌5 a ❌8; US-22 ❌10; POC 0001, comprobación 1.
- **Qué hace:**
  - inicio de sesión con contraseña y TOTP, sin camino solo con contraseña;
  - validación propia del TOTP: pasos −1, 0 y +1, cada uno una sola vez, guardando el último paso aceptado (pregunta 14); cada fallo sigue llamando a `AccessFailedAsync`, y US-01 ❌6 tiene que seguir pasando;
  - semilla cifrada en sobre con AES-GCM y el id del usuario como dato asociado;
  - activación obligatoria para `dora`, con el QR en SVG y la clave en texto, `Cache-Control: no-store`, `RefreshSignInAsync` después de cada cambio de sello (POC S4);
  - 10 códigos de recuperación guardados con hash, que se muestran una sola vez;
  - `ReturnUrl` solo local en las páginas de inicio de sesión.
- **Casos ❌:** US-01 ❌3, ❌4, ❌5, ❌10, ❌11 *(Si)*; US-24 ❌5, ❌6, ❌7, ❌8; US-22 ❌10.
- **Por verificar:** que la plantilla de Identity solo redirija a rutas locales (T-29).
- **Pruebas:** las de integración controlan el reloj con un `TimeProvider` propio; las E2E calculan con `otpauth` el código del paso siguiente, que el servidor acepta una vez, en vez de esperar 30 segundos (pregunta 14).

### T08 · Passkeys

- **Prioridad:** Imprescindible · **Rol:** Backend · **Depende de:** T04
- **Requisitos:** RF-08, RF-10, RS-10, RS-11, RS-12, RS-13.
- **Leer:** RF-08, RF-10, RS-10, RS-11, RS-12, RS-13; US-02 ❌3 a ❌8; US-03 ❌8, ❌9; US-04 ❌5; POC 0001, comprobaciones 3 y 5.
- **Qué hace:** inicio de sesión con passkey; `userVerification: required` y `attestation: none` explícitos; `ValidateOrigin` con la lista fija `https://localhost:7101`; gestión (agregar, renombrar, eliminar, máximo 10, nombre codificado, solo el dueño).
- **Casos ❌:** US-02 ❌3 (E2E e integración), ❌4, ❌5 (integración, con el header coincidente), ❌6, ❌7, ❌8 (integración; si el *replay* con la cookie pasa, se documenta como hallazgo); US-03 ❌8, ❌9; US-04 ❌5.
- **Por verificar:** que Identity verifique la firma (US-02 ❌7, T-25).

### T09 · Reautenticación en el servidor de identidad

- **Prioridad:** Imprescindible · **Rol:** Backend · **Depende de:** T07, T08
- **Requisitos:** RF-20, RS-14, RS-15, RS-16.
- **Leer:** RF-20, RS-14, RS-15, RS-16; US-03 ❌5, ❌6, ❌7, ❌10; US-04 ❌6; US-05 ❌5, ❌6.
- **Qué hace:** la página de reautenticación (passkey primero; contraseña con TOTP o con un código); para las acciones del propio servidor de identidad (agregar o eliminar una passkey), una reautenticación de un solo uso que vence en 2 minutos, guardada en la base del servidor de identidad y consumida en la misma operación; confirmación en pantalla con el nombre de la passkey.
- **Nota:** Hallazgo N4 de la revisión de T08: LoginWith2fa responde 500 cuando llega con la cookie de una ceremonia de passkey (viene de la plantilla). Corregirlo en esta tarea con una prueba que lo reproduzca.
- **Casos ❌:** US-03 ❌5, ❌6, ❌7, ❌10 *(Si)*; US-04 ❌6; US-05 ❌5, ❌6.

### T10 · Revocación de sesiones

- **Prioridad:** Imprescindible · **Rol:** Backend · **Depende de:** T05, T09
- **Requisitos:** RS-22, RS-23, RF-22 *(Si, el botón)*.
- **Leer:** RS-22, RS-23, RF-22; US-04 ❌7; US-14 ❌5; ADR 0002.
- **Qué hace:** en cada evento de RS-22, `UpdateSecurityStampAsync`, `RefreshSignInAsync` para la sesión actual (salvo restablecimiento y comando del instructor) y `RevokeBySubjectAsync` para los refresh tokens de todas las sesiones (limitación de RS-22).
- **Casos ❌:** US-04 ❌7; US-14 ❌5 (lado del servidor de identidad).

### T11 · Auditoría y logs del servidor de identidad

- **Prioridad:** Imprescindible · **Rol:** Backend · **Depende de:** T03
- **Requisitos:** RS-38, RS-39, RS-40, RS-51 *(Si)*.
- **Leer:** RS-38, RS-39, RS-40, RS-51; US-01 ❌7, ❌8; US-23 ❌3, ❌5, ❌6.
- **Qué hace:** tabla de auditoría en la base del servidor de identidad (pregunta 17), solo de inserción, con los eventos de RS-38: cambios de credenciales, inicios de sesión correctos (con el método) y fallidos, bloqueos, reautenticaciones y cierres de sesión. Logging estructurado sin secretos; "usuario desconocido".
- **Casos ❌:** US-01 ❌7, ❌8; US-23 ❌3, ❌5, ❌6.

### T12 · Datos iniciales

- **Prioridad:** Imprescindible · **Rol:** Backend · **Depende de:** T07, T08, T14
- **Requisitos:** RF-01, RF-24, S-7, RF-02.
- **Leer:** RF-01, RF-02, RF-24, S-7; US-21 ❌6.
- **Qué hace:** en Development, `ana`, `bruno`, `carla` y `dora` con sus contraseñas, los TOTP fijos de laboratorio (salvo `dora`) y sus cuentas con los saldos de RF-24 (en la base de la API, con el mismo `sub`). El cliente OIDC se registra en todos los entornos (T05).
- **Casos ❌:** US-21 ❌6.
- **Comprueba también:** el "Hecho cuando" de T02: después de `keys init`, `up` y `reset`, la app vuelve al estado inicial de RF-01 y RF-24. En T02 solo se pudo comprobar que el servidor de identidad recrea su base vacía.
- **Nota de T03:** los saldos de la demostración ya están en los tres `appsettings.json` (`CryptoLab:Balances`). El seed los lee de ahí; no los vuelvas a copiar.

## Fase 3 · API

### T13 · API: validación del token, cuentas y movimientos

- **Prioridad:** Imprescindible · **Rol:** Backend · **Depende de:** T05
- **Requisitos:** RS-20, RS-25, RS-30, RF-24, RF-25, RF-30, RS-58.
- **Leer:** RF-24, RF-25, RF-30, RS-20, RS-25, RS-30, RS-58; US-18 ❌10; US-16 ❌3, ❌4; `openapi.yaml`: `listAccounts`, `listMovements` y `components`; `oidc-client-registration.md` §5.
- **Qué hace:** JwtBearer según `oidc-client-registration.md` sección 5; `GET /v1/accounts` y `GET /v1/accounts/{accountId}/movements` según `openapi.yaml`; números de cuenta de 10 dígitos no secuenciales; 404 para cuentas ajenas; sin operaciones para editar o borrar movimientos.
- **Casos ❌:** US-18 ❌10; US-16 ❌3, ❌4.
- **Por verificar:** que la API solo acepte `typ` `at+jwt`.
- **Nota de T03:** el límite diario y el umbral ya están en los tres `appsettings.json` (`DailyLimitCents`, `ReauthenticationThresholdCents`). La API los lee de esa configuración.

### T14 · Transferencias: validaciones, concurrencia e idempotencia

- **Prioridad:** Imprescindible · **Rol:** Backend · **Depende de:** T13
- **Requisitos:** RF-26, RF-27, RF-28, RS-25, RS-26, RS-27, RS-28, RS-29, RS-33, RS-34 *(Si)*.
- **Leer:** RF-26, RF-27, RF-28, RS-25 a RS-29, RS-33, RS-34; US-17 ❌2, ❌3; US-18 ❌2 a ❌8, ❌13; US-20 ❌3 a ❌8; `openapi.yaml`: `lookupRecipient` y `createTransfer` (sin la reautenticación); `oidc-client-registration.md` §5 (rate limiting).
- **Qué hace:** `GET /v1/recipients/{accountNumber}` con el limitador de 10 por minuto; `POST /v1/transfers` con el orden de RS-25, montos en centavos, límites, ventana móvil de 24 horas, fila de bloqueo por titular, descuento con `WHERE BalanceCents >= @amount` (pregunta 9) e idempotencia.
- **Casos ❌:** US-17 ❌2, ❌3; US-18 ❌2, ❌3, ❌4, ❌5, ❌6, ❌7, ❌8, ❌13; US-20 ❌3, ❌4, ❌5, ❌6, ❌7, ❌8.
- **Por verificar:** que el deserializador rechace `50.5` y `1e5` para un `long` (US-18 ❌4).

### T15 · Reautenticación por monto (step-up) en la API

- **Prioridad:** Imprescindible · **Rol:** Backend · **Depende de:** T14
- **Requisitos:** RF-29, RS-14, RS-18, RS-48.
- **Leer:** RF-29, RS-14, RS-18; US-19 ❌5 a ❌9, ❌11; `openapi.yaml`: `createTransfer` (reautenticación); `oidc-client-registration.md` §6.
- **Qué hace:** el mecanismo de `oidc-client-registration.md` sección 6: acumulado de 24 horas sin reautenticación; `401` de RFC 9470 con `max_age=0`; desafío de step-up ligado a la clave de idempotencia y al hash de la operación; aceptar solo un `auth_time` posterior al desafío y de menos de 2 minutos; consumir `sub` + `auth_time` una vez, dentro de la transacción de T14. Una transferencia reautenticada no suma al acumulado.
- **Casos ❌:** US-19 ❌5, ❌6, ❌7, ❌8, ❌9, ❌11 *(Si)*.

### T16 · Auditoría de la API

- **Prioridad:** Imprescindible · **Rol:** Backend · **Depende de:** T14
- **Requisitos:** RS-38, RS-39, RS-40.
- **Leer:** RS-38, RS-39, RS-40; US-23 ❌3; `openapi.yaml`: esquema `Problem` (`correlationId`).
- **Qué hace:** tabla de auditoría en la base de la API, solo de inserción: transferencias aceptadas (con o sin reautenticación) y rechazadas (con el motivo, también sobre cuentas ajenas), con el mismo id de correlación que el resto.
- **Casos ❌:** US-23 ❌3 (lado de la API).

## Fase 4 · Web

### T17 · Web: BFF, sesión, renovación y cierre de sesión

- **Prioridad:** Imprescindible · **Rol:** Frontend · **Depende de:** T05, T13
- **Requisitos:** RF-06, RF-21, RS-14 (comparación del `sub`), RS-19, RS-20, RS-21, RS-23, RS-53, RS-57.
- **Leer:** RF-06, RF-21, RS-14, RS-19, RS-20, RS-21, RS-23, RS-53, RS-57; US-12 ❌4; US-13 ❌3; US-14 ❌5; US-18 ❌11; US-19 ❌10; `oidc-client-registration.md` §4 y §6; ADR 0002; POC 0001, comprobaciones 3 y 4.
- **Qué hace:** `oidc-client-registration.md` sección 4: handler OIDC, `SessionStore` en memoria, `CookieOidcRefresher` ajustado, cierre de sesión con revocación (RFC 7009) y `/connect/endsession`, antiforgery en toda acción que cambia estado, y el rechazo del callback de step-up si el `sub` no coincide.
- **Casos ❌:** US-12 ❌4; US-13 ❌3 (lado de la web); US-14 ❌5 (lado de la web); US-19 ❌10; US-18 ❌11.
- **Por verificar:** que `OnTokenValidated` rechace el callback sin tocar la sesión actual; cómo validar el origin de la conexión interactiva de Blazor, si se usa para acciones sensibles (RS-53).

### T18 · Web: cuentas y transferencias

- **Prioridad:** Imprescindible · **Rol:** Frontend · **Depende de:** T15, T17
- **Requisitos:** RF-25 a RF-31, RNF-01, RNF-15 *(Si)*, RS-34 *(Si)*.
- **Leer:** RF-25 a RF-31, RNF-01, RNF-15, RS-34; US-18 ❌9, ❌12; US-20 ❌3; `openapi.yaml` completo; `oidc-client-registration.md` §6 (flujo de la web).
- **Qué hace:** "Mis cuentas" e historial; transferencias entre cuentas propias y a terceros (resumen con el titular enmascarado); la clave de idempotencia se genera al mostrar la confirmación; el flujo de step-up (al recibir el 401, guarda la operación pendiente en la sesión, pide `prompt=login&max_age=0` y repite la misma petición con la misma clave); formato `USD 1.234,56` y hora local.
- **Casos ❌:** US-18 ❌9 *(Si)*, ❌12; US-20 ❌3 (doble clic, E2E).
- **Notas (revisión de T17):**
  - El E2E de US-19 ❌10 (reautenticarse como bruno en la sesión de ana) va en esta tarea (H4 de la revisión de T17).
  - Toda acción que cambia estado (transferencia, confirmación) va como formulario con antiforgery, no por el circuito interactivo de Blazor, que no comprueba el origen de la conexión (RS-53, ver `CryptoLabWebHost`).

### T18b · Step-up ligado al desafío

- **Prioridad:** Imprescindible · **Rol:** Backend y Frontend · **Depende de:** T15, T18
- **Requisitos:** RS-14, RS-18.
- **Leer:** RS-14, RS-18; `oidc-client-registration.md` §6.
- **Qué hace:** cada desafío de step-up lleva un id al azar, que la API devuelve en el `401`. La web lo envía al pedir la reautenticación, como parámetro `step_up_id` de la petición de autorización. El servidor de identidad lo pone como claim `step_up_id` en el access token. La API acepta la reautenticación solo para el desafío con ese id, además del `auth_time` posterior al desafío y de menos de 2 minutos que ya exige T15.
- **Casos ❌:** un desafío creado antes, para otra operación, no se desbloquea con la reautenticación de una operación distinta.

### T18c · Navegación y flujo

- **Prioridad:** Imprescindible · **Rol:** Frontend · **Depende de:** T18b
- **Requisitos:** ninguno nuevo. RS-53 sigue vigente: toda acción que cambia estado va en un formulario con antiforgery.
- **Leer:** RS-53; las páginas actuales de la web y del servidor de identidad (login, TOTP, reautenticación y passkeys).
- **Qué hace:**
  - Web sin sesión: portada con el nombre del laboratorio, una frase de qué es y dos botones, "Iniciar sesión" y "Crear cuenta". Ningún otro menú.
  - Servidor de identidad: en el login, "Entrar con passkey" como opción principal, arriba; debajo, correo y contraseña, y el enlace a "Crear cuenta". TOTP, reautenticación y gestión de passkeys con la misma estructura.
  - Web con sesión: menú lateral fijo (Mis cuentas, Transferir, Movimientos, Seguridad, que lleva a las passkeys y a las sesiones del servidor de identidad) y, arriba, el nombre del usuario y "Cerrar sesión". El inicio muestra tarjetas de cuentas y saldos, y accesos rápidos a Transferir y Movimientos.
  - Solo en el perfil Demo: una franja discreta con el componente actual ("Banco · 7102" o "Servidor de identidad · 7101").
- **Casos ❌:** ninguno.
- **Notas:** sin dependencias nuevas ni CDN; Bootstrap es el que ya está en el repositorio. Toda acción que cambia estado sigue como formulario con antiforgery, no por el circuito interactivo de Blazor. Las cabeceras de seguridad no cambian. Todas las pruebas E2E siguen pasando: si hace falta, se ajustan solo locators, nunca aserciones.

### T18d · Diseño visual

- **Prioridad:** Imprescindible · **Rol:** Frontend · **Depende de:** T18c
- **Requisitos:** ninguno nuevo.
- **Leer:** T18c; RS-53.
- **Qué hace:** una hoja de estilos de CryptoLab (colores, tipografía del sistema, espaciados) usada por la web y por el servidor de identidad. Formularios, botones y mensajes de error y de éxito consistentes; montos alineados; legible en una pantalla proyectada (letra grande, buen contraste).
- **Logs de la demostración** (aprobado por el instructor el 3 de diciembre de 2026): en los appsettings, `Microsoft.EntityFrameworkCore.Database.Command` y `OpenIddict` bajan a Warning, para que la consola muestre las líneas de auditoría (`CryptoLab.*`, que siguen en Information). Una prueba comprueba que el `code_verifier` de PKCE no aparece en el log del servidor de identidad (RS-39).
- **Casos ❌:** ninguno.
- **Notas:** las mismas de T18c. Sin dependencias nuevas ni CDN; Bootstrap es el que ya está en el repositorio. Toda acción que cambia estado sigue como formulario con antiforgery, no por el circuito interactivo. Las cabeceras de seguridad no cambian. Todas las pruebas E2E siguen pasando: si hace falta, se ajustan solo locators, nunca aserciones.

## Fase 5 · Demostración y pruebas transversales

### T19 · Página de ataque

- **Prioridad:** Imprescindible · **Rol:** Frontend Tester · **Depende de:** T08, T18
- **Requisitos:** RS-12, RS-53, RS-54.
- **Leer:** RS-12, RS-53, RS-54; US-02 ❌5, ❌6; US-18 ❌11, ❌12; `oidc-client-registration.md` §1 (puertos).
- **Qué hace:** `tools/CryptoLab.AttackPage`, en `https://localhost:7199` y `http://127.0.0.1:7198`. Tiene tres páginas: un formulario oculto que envía una transferencia a la web (CSRF), un `iframe` con la confirmación de la transferencia (clickjacking) y una página que pide la passkey (origin incorrecto y RP ID imposible). Lleva un aviso visible de que es material del curso.
- **Casos ❌:** US-02 ❌5 (E2E de la demostración), ❌6; US-18 ❌11, ❌12.
- **Por verificar:** que `http://127.0.0.1` sirva para mostrar que el navegador no ofrece la passkey (contexto seguro en Chrome y Safari).
- **Nota:** El E2E de US-18 ❌12 (clickjacking) va aquí, desde `https://localhost:7199` (mismo sitio). Debe afirmar que `/transfers/confirm` responde 200 dentro del iframe, con `frame-ancestors 'none'`, y que el mensaje de consola del navegador nombra `https://localhost:7102/transfers/confirm` (H1 de la revisión de T18).

### T20 · Pruebas transversales y recorrido de la demostración

- **Prioridad:** Imprescindible · **Rol:** Backend Tester y Frontend Tester · **Depende de:** T01 a T19
- **Requisitos:** RS-41, RNF-06, S-2.
- **Leer:** RS-41, RNF-06, S-4; US-23 ❌4; la tabla "Demostración en clase" de los requisitos.
- **Qué hace:** la prueba de integración de RS-41, que recorre los flujos principales y falla si aparece en el log un secreto conocido; y un E2E por cada fila de "Demostración en clase" de los requisitos, cada uno con su propio usuario (RNF-06). El healer de Playwright solo corrige locators (S-4).
- **Casos ❌:** US-23 ❌4.
- **Nota:** Los appsettings.json de varios componentes chocan en tests/bin (pendiente desde antes de T14). Resolverlo para que cada prueba lea la configuración de su componente.

## Correcciones de la revisión de seguridad (paso 10)

Tareas Imprescindibles, aprobadas por el instructor el 5 de diciembre de 2026, que cierran los hallazgos de [`security-review.md`](security-review.md). Van antes de las Si da el tiempo. La etiqueta `stage-07-security` se pone al cerrar S01 a S04. S04 la agregó el instructor el 5 de diciembre de 2026, al aprobar el threat model 0.5 (S03).

- **Reproducciones:** en S01 y S02, las pruebas temporales de `security/reports/repro/` (fuera de Git) se convierten en pruebas del proyecto, con el nombre y el comentario que piden las reglas de pruebas. Cada una debe fallar sin la corrección y pasar con ella; el reporte de la tarea muestra las dos corridas.
- **Leer, además:** la sección del hallazgo en `security-review.md`. El threat model y los casos de abuso siguen sin leerse en S01 y S02.

### S01 · Páginas de la plantilla de Identity

- **Prioridad:** Imprescindible · **Rol:** Backend · **Depende de:** T09, T10, T11
- **Hallazgos que cierra:** H-01, H-02, H-03, H-06, H-08.
- **Requisitos:** RF-14, RF-16, RF-17, RS-04, RS-08, RS-14, RS-16, RS-22.
- **Leer:** RF-14, RF-16, RF-17, RF-18, RS-04, RS-08, RS-14, RS-22; US-24 ❌7; T09 y T10 de este plan; `security-review.md` H-01, H-02, H-03, H-06 y H-08; `security/reports/repro/ZzReviewRepro.cs.txt` (R1, R2, R3 y R5).
- **Qué hace:**
  - Quita las páginas y endpoints de la plantilla que ningún requisito pide (H-06). Incluye "Olvidé mi contraseña" (`ForgotPassword`, `ResetPassword` y sus confirmaciones) y sus enlaces mientras T22 no exista (H-08).
  - Con el TOTP activo, la clave no se vuelve a mostrar en ninguna página y no sale en ningún export (H-01). La reconfiguración sigue siendo RF-15 (T23).
  - Regenerar los códigos de recuperación y cambiar la contraseña exigen la reautenticación de un solo uso de T09, igual que agregar o eliminar una passkey (H-02, H-03).
  - Todo fallo de contraseña en esas páginas pasa por `AccessFailedAsync` y cuenta para el bloqueo (H-03, RS-04).
- **Pruebas:** R1 y R5 (la semilla no se muestra ni se exporta), R2 (regenerar sin reautenticación se rechaza) y R3 (cambiar sin reautenticación se rechaza; los fallos de la contraseña actual suman al bloqueo). Además, que las rutas quitadas responden 404.
- **Notas:** si una página que se quita la usa una prueba E2E, se ajusta la prueba solo si cambió un locator; si cambió el comportamiento esperado, se consulta al instructor. T22 y T23 parten de lo que deje esta tarea.

### S02 · Redirecciones y página de ataque

- **Prioridad:** Imprescindible · **Rol:** Frontend · **Depende de:** T17, T19
- **Hallazgos que cierra:** H-04, H-07, H-10.
- **Requisitos:** RF-21, RS-12, RS-19.
- **Leer:** RF-21, RS-19; US-13 punto 1; US-01 ❌10; `src/CryptoLab.Identity/LocalReturnUrl.cs`; `security-review.md` H-04, H-07 y H-10; el caso R4 de H-04.
- **Qué hace:**
  - La web aplica a `ReturnUrl` la misma regla que `LocalReturnUrl` del servidor de identidad, incluidos los caracteres de control (H-04). Si se mueve a `CryptoLab.Common`, el servidor de identidad usa la misma copia.
  - Una prueba de la inactividad de 15 minutos de la web: sin peticiones durante más de 15 minutos la sesión vence; con una petición cada 10 minutos sigue, sin pasar del tope de 8 horas (H-07).
  - El relay de la página de ataque solo habla con `https://localhost:7101`: la validación de `AttackPage:IdentityOrigin` rechaza cualquier otro valor y el arranque falla (H-10).
- **Pruebas:** R4 con `/\t/`, `/\n/` y `/\r\n/` en `Login_ReturnUrlWithBackslash_StaysOnThisHost` o en una prueba nueva; la de inactividad; y una que arranque la página de ataque con otro origen y compruebe que se niega.
- **Notas:** el plan de pruebas dice `https://127.0.0.1:7198` y la página se sirve en `http://127.0.0.1:7198` (H-10). Se corrige en `test-plan.md` en esta tarea.

### S03 · Threat model 0.5

- **Prioridad:** Imprescindible · **Rol:** Seguridad (skill `threat-model`, revisada por el subagente `threat-model-reviewer`) · **Depende de:** S01, S02
- **Hallazgos que cierra:** H-12.
- **Leer:** `docs/threat-model.md` y `docs/abuse-cases.md` (0.4), `security-review.md` completo, y lo que indique la skill `threat-model`.
- **Qué hace:** actualiza `docs/threat-model.md` y `docs/abuse-cases.md` a la versión 0.5 con la skill `threat-model`:
  - Lo que cambió desde la 0.4: T18b, T18c, T18d, la página de ataque y las páginas de la plantilla de Identity.
  - Los estados comprobados en la revisión: T-93 deja de ser Hueco; T-30, T-76, T-77, T-79 y T-94 ya tienen prueba; el bloqueo también frena la passkey (T-40, AC-46).
  - Las amenazas nuevas de H-01 a H-06, con lo que dejaron S01 y S02.
  - H-05 (pendiente de T21), H-09 (aceptado) y H-11 (limitación de la herramienta), como quedaron en la revisión.
- **Notas:**
  - Los cambios que la skill proponga a requisitos o historias los decide el instructor; esta tarea no los aplica sola.
  - Registrar en el threat model 0.5: la reautenticación de T09 no está ligada a una acción; una reautenticación pedida para una passkey sirve también para cambiar la contraseña o regenerar los códigos (un solo uso y 2 minutos, como pide RS-14). Observación de la revisión de S01.
  - Actualizar en `docs/security-review.md` el estado de H-01, H-02, H-03, H-06 y H-08 a cerrados por S01, y de H-04, H-07 y H-10 cuando cierre S02.

### S04 · Reautenticación ligada y cierres

- **Prioridad:** Imprescindible · **Rol:** Backend · **Depende de:** S01, S03
- **Huecos que cierra:** H-18, H-19, H-20 (la prueba de CSRF) y H-21 del threat model 0.5 (amenazas T-100, T-99, T-32 y la fila RS-01 de su sección 5).
- **Requisitos:** RS-01, RS-04, RS-14, RS-38, RS-53, RS-63, RS-64 (requisitos 1.4).
- **Leer:** RS-01, RS-04, RS-14, RS-38, RS-53, RS-63, RS-64; US-05 ❌10, ❌11, ❌12; US-08 ❌2; US-21 ❌8; T09 y S01 de este plan; `security/reports/repro/S03-R6-R7-reauthentication-grant.diff.txt` (R6 y R7, fuera de Git).
- **Qué hace:**
  - La reautenticación de T09 guarda la sesión y la acción para la que se pidió, y solo se consume en esa sesión y para esa acción (agregar o eliminar una passkey, cambiar la contraseña, regenerar los códigos). La auditoría anota la acción con la que se consumió, no solo la que dice el `ReturnUrl` (H-18, RS-14, RS-38). La copia exacta de la cookie es la misma sesión: no se cubre (RS-64).
  - Prueba de CSRF contra el servidor de identidad: un POST sin el token antiforgery a cambiar la contraseña, regenerar los códigos, cerrar las demás sesiones y `/Account/Logout` se rechaza y no cambia nada (H-20, US-05 ❌12).
  - RS-01 aplicado a toda contraseña que se fije, incluido cambiarla y el registro de la plantilla: mínimo 12 caracteres, máximo de al menos 64, sin reglas de composición, con una lista local de contraseñas prohibidas en el repositorio, sin servicios externos (H-21, US-08 ❌2).
  - Quitar la página `/auth` (`Components/Pages/Auth.razor`), y una prueba de que solo responden las páginas y endpoints con requisito: la lista de rutas publicadas del servidor de identidad y de la web es igual a una lista esperada (RS-63, US-21 ❌8).
- **Pruebas:** R6 y R7 pasan a ser pruebas del proyecto, con el nombre y el comentario que piden las reglas de pruebas: una reautenticación pedida para passkeys no sirve para regenerar los códigos en la misma sesión (US-05 ❌10) ni desde otra sesión (US-05 ❌11). Cada una debe fallar sin la corrección y pasar con ella; el reporte muestra las dos corridas. Además, US-05 ❌12, US-08 ❌2 y US-21 ❌8, y que las pruebas de S01 (US-07 ❌8, US-08 ❌3 y ❌4) siguen pasando.
- **Casos ❌:** US-05 ❌10, ❌11, ❌12; US-08 ❌2; US-21 ❌8.
- **Notas:** el inventario de `test-plan.md` se actualiza con los casos nuevos de las historias 1.2. Si la lista de contraseñas prohibidas necesita una dependencia, se pide aprobación antes (regla 3 de `AGENTS.md`).

## Sitio de documentación para los estudiantes (paso 11)

Aprobado por el instructor el 7 de diciembre de 2026, después de `v1.0.0`. Al cerrar D03, el instructor pone la etiqueta `v1.1.0`; `v1.0.0` no se mueve. Es una sola tarea en tres partes, D01 a D03, una por sesión y en este orden: las tres editan el mismo `index.html`. Los ids empiezan con D porque T21 y T22 ya nombran dos cosas: las filas de la Fase 6 y, en la bitácora, los trabajos de la entrega. Rama de cada parte: `task/D01-site-base`, `task/D02-site-internals` y `task/D03-site-practice`.

**Qué produce:** `docs/site/`, un sitio estático que se abre con doble clic en `docs/site/index.html`, sin servidor y sin internet.

```text
docs/site/
  index.html              # todas las secciones, cada una en su <section id="...">
  assets/site.css         # modo claro y oscuro, índice fijo, impresión
  assets/site.js          # índice, buscador, tema y botón de copiar
  assets/diagrams.js      # arquitectura y flujos interactivos (D02)
  img/                    # capturas de Playwright; touch-id-*.png las aporta el instructor
tests/e2e/docs/           # capture.spec.ts (capturas) y site.spec.ts (comprobación del sitio)
tests/e2e/playwright.capture.config.ts
tests/e2e/playwright.site.config.ts
```

**Reglas de las tres partes:**

- **Contenido.** Sale del repositorio en la etiqueta `v1.0.0`. Si un documento y el código no coinciden, vale el código, y la diferencia va en el reporte de la tarea. No se cambia código funcional ni documentos aprobados. Lo que no se ejecutó se marca como no verificado.
- **Lector.** El estudiante, en español y de tú. Sin notas del instructor, guion de clase, tiempos ni rutas personales. Los comandos se ejecutan desde la raíz del repositorio.
- **Formato.** Documentación, no diapositivas: índice fijo a la izquierda, modo claro y oscuro (el del sistema, con botón), buscador, botón de copiar en los comandos y, a la vista, la fecha y la etiqueta que documenta.
- **Sin dependencias nuevas.** HTML, CSS y JavaScript escritos a mano, sin CDN, fuentes externas ni generador. Como se abre con `file://`, los scripts son clásicos: sin módulos ES y sin `fetch`. Los enlaces a archivos del repositorio son relativos; solo "Referencias" y la descarga de herramientas enlazan a internet.
- **Diagramas.** SVG dentro de la página, con colores de variables CSS. Cada diagrama interactivo tiene el mismo contenido en texto y se maneja con el teclado.
- **JavaScript sin `innerHTML` con texto variable**, ni `eval`: el sitio también pasa por Semgrep.
- **Entorno.** CryptoLab se levanta en local en una Mac. Otros sistemas operativos no están verificados, y se dice así. El devcontainer, con la frase de los demás documentos: no entra en `v1.0.0`; queda como mejora futura. Mailpit solo se nombra en "Recorrer las etapas".
- **Secretos.** Los usuarios y las semillas del laboratorio ya son públicos en el README. Las filas de ejemplo salen de un laboratorio recién creado, con hashes, cifrados e ids recortados. Nunca se muestra el contenido de un `.key` ni de `web-client.secret`.
- **Lectura.** La línea "Leer:" autoriza en D03 el threat model y los casos de abuso: es documentación, no implementación.
- **Casos ❌:** ninguno; no cambia el comportamiento de la aplicación. En su lugar, `site.spec.ts` comprueba el sitio y cada parte la deja pasando.

| Parte | Secciones |
|---|---|
| D01 | Inicio, Empezar, Recorrer las etapas, Decisiones, Cómo se construyó con IA, Problemas comunes |
| D02 | Arquitectura, Datos, Claves y secretos, Registros y auditoría, Flujos |
| D03 | Guía práctica, Pruebas y herramientas, Threat model, Glosario, Referencias |

El índice conserva el orden que pidió el instructor: inicio, empezar, etapas, arquitectura, datos, claves, registros, flujos, guía práctica, pruebas, threat model, decisiones, IA, glosario, problemas comunes y referencias. Una sección sin escribir no aparece en el índice.

### D01 · Base del sitio y secciones de entrada

- **Prioridad:** Imprescindible · **Rol:** Frontend · **Depende de:** `v1.0.0`
- **Leer:** `README.md`; `global.json`, `Directory.Packages.props` y `tests/e2e/package.json`; plan maestro §5, §6, §7 y §9; ADR 0001 y 0002; "Dónde estamos en el proceso" de la bitácora; los títulos de este plan; "Problemas conocidos" de `preparation-guide.md`; `.claude/agents/`, `.claude/skills/`, `.claude/rules/` y `.githooks/pre-commit`; `tools/CryptoLab.Tool`; los mensajes de las etiquetas (`git tag -n9`) y `git diff --stat` entre etiquetas consecutivas.
- **Qué hace:**
  - La base: `index.html`, `site.css`, `site.js` y `site.spec.ts` con su configuración.
  - **Inicio:** qué es CryptoLab y qué demuestra; que corre en local en una Mac; el stack con las versiones exactas de los archivos; las decisiones de arquitectura principales; y cómo se construyó: 11 pasos y tareas pequeñas, una por una (T01 a T20, las correcciones S01 a S04 y las de la entrega, sin sus ids repetidos).
  - **Empezar:** qué instalar y con qué versión, incluido Docker solo para el hook de Gitleaks y Semgrep; certificado, `keys init`, `up` y `reset`; direcciones y usuarios de prueba.
  - **Recorrer las etapas:** qué contiene cada etiqueta, de `stage-00-initial` a `v1.0.0`; `git worktree add`, `git diff` entre etiquetas y `git worktree remove`. Cuidados: un solo `up` a la vez (mismos puertos), un `data/` por worktree, claves de `~/.cryptolab/keys` compartidas, cookies y passkeys de `localhost` compartidas por el navegador, y Docker para el `up` de `stage-04-scaffolding` a `stage-07-security`, que todavía levanta el buzón.
  - **Decisiones:** los dos ADR resumidos (contexto, decisión, alternativas y consecuencias), con enlace al original.
  - **Cómo se construyó con IA:** los agentes y sus límites, `AGENTS.md`, la skill, las rules, el hook y la lista de tareas, con una tarea real como ejemplo.
  - **Problemas comunes:** síntoma, causa y solución.
- **Por verificar:**
  - El recorrido con worktrees, ejecutado: crear uno de `stage-07-security`, correr su `up` con las claves existentes, comprobar que crea su propio `data/`, compararlo con `v1.0.0` y quitarlo. Si `git worktree remove` pide `--force` por los archivos generados, se documenta.
  - Que copiar y recordar el tema funcionen con `file://` en Chrome y Safari. Si el navegador no lo permite, el sitio sigue funcionando sin eso. Safari lo comprueba el instructor.
- **Hecho cuando:** `site.spec.ts` pasa, abriendo el sitio con `file://` y sin red: ninguna petición fuera de `file:`, ningún error de consola, todos los enlaces internos y relativos existen, todas las imágenes cargan, el buscador encuentra un término de cada sección, el tema cambia, copiar entrega el comando exacto, no hay rutas personales y "Mailpit" solo aparece en "Recorrer las etapas". Las versiones coinciden con los archivos del repositorio y los comandos de "Empezar" y "Recorrer las etapas" se ejecutaron, con su salida en el reporte.

### D02 · CryptoLab por dentro

- **Prioridad:** Imprescindible · **Rol:** Frontend · **Depende de:** D01
- **Requisitos que explica:** RS-03, RS-07, RS-09, RS-14, RS-18 a RS-22, RS-35, RS-38 a RS-41, RS-46, RS-57, RS-58.
- **Leer:** esos requisitos; `oidc-client-registration.md`; ADR 0002; en el código, `Data/` de identidad y de la API, `LabKeys`, `CryptoLabDataProtection`, `StepUpBinding`, los protectores y hashers de identidad, `CryptoLabSignInManager`, `ReauthenticationGrantStore`, `OpenIddictEndpoints`, `SecurityAudit`, `TransferAudit`, `TransferService`, `SessionRevocation`, y la sesión, la renovación, las transferencias y el cierre de la web; `tests/CryptoLab.Tests/Logs/LogSecretsTests.cs`. Como referencia de diseño, fuera del repositorio: `~/Documents/Curso/fuente-app/src/arch.py` y `flujos.py`. Están desactualizados (antes de S01 a S04 y del retiro de Mailpit): cada paso se comprueba contra el código.
- **Qué hace:**
  - **Arquitectura:** diagrama interactivo (al elegir un componente se ven su función, su puerto y sus conexiones), tabla de componentes y puertos, y por qué la web es un BFF.
  - **Datos:** un diagrama entidad-relación por base (`identity.db` y `api.db`); las tablas importantes, qué guardan, cómo se protege cada columna sensible y filas de ejemplo.
  - **Claves y secretos:** `master.key`, `pepper.key`, `web-client.secret` y las claves efímeras: qué protege cada una, dónde vive, quién la lee y qué pasa si se pierde o se roba.
  - **Registros y auditoría:** qué va al log técnico y qué a la tabla de auditoría de cada base, el formato, el catálogo de eventos que el código emite, lo que nunca se registra, cómo se evita la inyección en el log y la prueba de RS-41.
  - **Flujos:** los seis de la referencia, paso a paso y con el porqué de cada paso: entrar con passkey, entrar con contraseña y TOTP, activar el TOTP, registrar una passkey (con la reautenticación ligada de S04), transferir con step-up y cerrar sesión.
- **Nota:** la auditoría se explica como la dejó RS-46 en los requisitos 1.6: la protegen la aplicación y los triggers `AuditEvents_NoUpdate` y `AuditEvents_NoDelete`, y quien tiene acceso directo a la base puede saltárselos.
- **Hecho cuando:** `site.spec.ts` pasa, ampliada para recorrer cada componente y cada flujo de principio a fin con el teclado; las tablas y columnas coinciden con el esquema real (`sqlite3 … .schema` sobre bases recién creadas); cada evento de auditoría listado existe en el código; y el reporte lista las diferencias con `arch.py` y `flujos.py`.

### D03 · Guía práctica, pruebas, threat model y cierre

- **Prioridad:** Imprescindible · **Rol:** Frontend Tester · **Depende de:** D02
- **Leer:** "Demostración en clase" y "Limitaciones del laboratorio que se documentan" de los requisitos; `test-plan.md` sin el inventario; `tests/e2e/support/` y las specs `demo`, `attack-page` y `account-navigation`; "Ataques" de `preparation-guide.md`; "Semgrep" del README; `security-review.md`, resumen, estado de los hallazgos y §5; `threat-model.md` §1, §2, §3, §6 y §7, y de §4 solo las amenazas que se citen; los títulos de `abuse-cases.md` y los casos que se citen. Como lista de ejercicios, fuera del repositorio: `~/Documents/Curso/guia-prueba-manual.md`, anterior al paso 11 y con notas del instructor, que no se copian.
- **Qué hace:**
  - **Capturas:** `capture.spec.ts` recorre cada pantalla con el laboratorio y los ayudantes que ya usan las E2E, y guarda los PNG en `docs/site/img/` con nombre y tamaño fijos. No entra en la corrida normal de `npx playwright test`.
  - **Guía práctica:** demostración principal, gestión de la cuenta, transferencias, ataques, sesión, mirar por dentro y pruebas automáticas. Cada ejercicio lleva objetivo, pasos, qué deberías ver (con captura), por qué y requisito. Lo que se mira en DevTools, la terminal o la base va como texto, no como captura.
  - **Pruebas y herramientas:** xUnit, Playwright con autenticador virtual, Gitleaks y Semgrep: cómo se ejecutan, qué cubren y dónde entran en el flujo de trabajo. Lo que solo está en la teoría (CI, SCA, SBOM, triage local y lo demás de §9 y §10 del plan maestro que no se hizo) va marcado "solo teoría".
  - **Threat model:** diagrama de flujo de datos con los límites de confianza, STRIDE con una amenaza real por categoría, casos de abuso elegidos con su prueba, y riesgos aceptados.
  - **Glosario** y **Referencias** de todo el sitio.
  - **Cierre:** enlace al sitio en el README; corregir en el README y en `preparation-guide.md` las frases que dicen que `v1.0.0` podría no existir; fecha final y lectura completa del sitio como estudiante.
- **Capturas que aporta el instructor**, ya entregadas en `~/Documents/Curso/capturas/` y revisadas (solo muestran `localhost` y `ana@cryptolab.test`). Se copian a `docs/site/img/`: `touch-id-register.png` (registrar la passkey), `touch-id-login.png` (entrar con ella) y `touch-id-step-up.png` (confirmar los USD 2.000).
- **Si no cabe en la sesión:** se detiene con la guía práctica y las pruebas terminadas, y el threat model, el glosario, las referencias y el cierre pasan a D04, con la aprobación del instructor.
- **Hecho cuando:** las 16 secciones están en el índice; `capture.spec.ts` regenera todas las capturas desde un laboratorio nuevo; `site.spec.ts` pasa; cada ejercicio cita un requisito que existe y se comprobó con una E2E o a mano, y lo que no se comprobó se dice; `dotnet build`, `dotnet test` y `npx playwright test` pasan, y las cantidades de pruebas del sitio son las de esa corrida; Gitleaks y la corrida de Semgrep del README terminan sin hallazgos; y `git diff v1.0.0 -- src tools openapi.yaml global.json Directory.Packages.props` sale vacío: el sitio describe la misma aplicación que la etiqueta.

## Fase 6 · Si da el tiempo

**Leer:** los requisitos y casos ❌ de su fila. T22 y T23, además, RS-14 y RS-22; T25, `listActivity` de `openapi.yaml`.

| Tarea | Requisitos | Casos ❌ |
|---|---|---|
| **T21 · Registro y alta.** Registro abierto, activación del TOTP, cuentas iniciales y oferta de passkey. Ningún componente envía correo (2026-12-07). | RF-03, RF-04, RF-05, RS-01, RS-32 | US-09 ❌3, ❌4, ❌5. US-21 ❌5 ya no aplica: no hay envío de correo. |
| **T22 · Códigos de recuperación y contraseña olvidada.** Inicio de sesión con código (con el enlace corregido de RF-09), aviso y regeneración; restablecimiento con segundo factor. Los fallos de ese segundo factor pasan por `AccessFailedAsync`: cuentan para el bloqueo (RS-04). | RF-09, RF-13, RF-14, RF-18, RS-17, RS-31 | US-07 ❌5, ❌6, ❌7; US-10 ❌3, ❌4, ❌5, ❌6 |
| **T23 · Reconfigurar el TOTP y cambiar la contraseña.** Reconfigurar el TOTP debe llamar a `SessionRevocation.RevokeOtherSessionsAsync` (RS-22). | RF-15, RF-17, RS-01 | US-06 ❌3, ❌4, ❌6; US-08 ❌2, ❌3 |
| **T24 · Comando del instructor y rotación de claves.** `user recover` y `keys rotate` en la herramienta. El comando del instructor debe llamar a `SessionRevocation.RevokeAllSessionsAsync`, que no renueva la cookie. | RF-19, RS-36, RS-37 | US-11 ❌2; US-22 ❌7, ❌8, ❌9. US-11 ❌3 ya no aplica: no hay envío de correo. |
| **T25 · Actividad y "cerrar las demás".** Página de actividad en la gestión de la cuenta (eventos de identidad) y `GET /v1/activity` en la web (eventos de transferencias); botón "Cerrar las demás sesiones". | RF-22, RF-23, RS-42, RS-51 | US-15 ❌2, ❌3 |
| **T26 · Extras.** Nombre sugerido por el AAGUID (pendiente de la licencia de la lista), señal de contraseña comprometida, descripción de la transferencia, otros navegadores, accesibilidad y tiempo restante de la reautenticación. RS-05 no se hizo en T06: tras 5 fallos de TOTP desde el último inicio exitoso, avisar por correo y exigir el cambio de contraseña. | RF-11, RF-31, RS-05, RS-34, RNF-03, RNF-07, RNF-14, RNF-15 | Ninguno propio. Los casos *(Si)* de T07, T09, T15 y T18 se terminan aquí si no se hicieron antes. |

## Fuera de este plan

- AGENTS.md, rules, hooks y MCP: paso 6 del recorrido y §13 del plan maestro. Hecho en la etiqueta `stage-03-agent-setup`.
- README de instalación nativa y guía de preparación: entrega del paso 11 (etiqueta `v1.0.0`). El devcontainer no entra en v1.0.0; queda como mejora futura (2026-12-07).
- La guía de preparación advierte que reiniciar el servidor de identidad cierra las sesiones (RS-57, RS-58). No hay buzón: ningún componente envía correo.

## Cobertura

Todos los casos ❌ de prioridad Imprescindible de las historias 1.1 tienen una tarea en T01 a T20. Los casos Si da el tiempo están en T21 a T26, o marcados *(Si)* dentro de una tarea Imprescindible. Los casos que agregaron las historias 1.2 tienen su tarea: US-01 ❌10 (ampliado), US-24 ❌7 (ampliado), US-07 ❌8 y US-08 ❌3 y ❌4 ya los prueban S01 y S02; US-19 ❌12 lo prueba T18b; US-05 ❌10 a ❌12, US-08 ❌2 y US-21 ❌8 son de S04; US-09 ❌6 es de T21.
