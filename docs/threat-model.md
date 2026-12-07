# Threat model de CryptoLab

- **Versión:** 0.6 · 7 de diciembre de 2026. Se retira el buzón (A7, L7): ningún componente envía correo y `up` no usa Docker. T-79, T-81 y T-94 quedan fuera de alcance. Precisión del mismo día, pedida por el instructor: el comando del instructor (`user recover`, RF-19) y la rotación de claves (`keys rotate`, RS-37) no están implementados en `v1.0.0`; son la tarea T24, "Si da el tiempo". La herramienta solo tiene `keys init`, `up` y `reset`. Lo que este documento dice de esos dos comandos describe el diseño, no el código. Por eso T-84 y T-85 pasan de Cubierta a Fuera de alcance hasta que se haga T24.
- **Versión 0.5** · 5 de diciembre de 2026 (tarea S03)
- **Estado:** aprobado por el instructor el 5 de diciembre de 2026, al cerrar S03. El subagente `threat-model-reviewer` revisó el primer borrador de la 0.5 (21 hallazgos: 1 alto, 11 medios y 9 bajos) y sus hallazgos están incorporados. Las decisiones del instructor están aplicadas en los [requisitos 1.4](requirements.md) y las [historias de usuario 1.2](user-stories.md); las correcciones son la tarea S04. La versión 0.4 se aprobó el 30 de noviembre de 2026, y sus decisiones están en los [requisitos 1.2](requirements.md) y las [historias de usuario 1.1](user-stories.md). 
- **Método:** STRIDE por límite de confianza y por almacén, según la skill `threat-model` (`.claude/skills/threat-model/SKILL.md`).
- **Fuentes:** [requisitos 1.4](requirements.md), [historias de usuario 1.2](user-stories.md) (al escribir la 0.5, 1.3 y 1.1), [ADR 0001](adr/0001-web-and-api-architecture.md), [ADR 0002](adr/0002-logout-propagation.md) (aceptado el 2026-11-30), [POC 0001](poc/0001-passkeys-openiddict.md), [registro del cliente OIDC](oidc-client-registration.md) §6, [bitácora](decision-log.md), [plan maestro](../CRYPTOLAB-MASTER-PLAN.md) §6, §9 y §12 y, desde la 0.5, la [revisión de seguridad 1.2](security-review.md) y el código de `main` después de S02 (`c8c1e34`).
- **Casos de abuso:** [`abuse-cases.md`](abuse-cases.md).

Este documento cubre la aplicación: el servidor de identidad, la web (BFF), la API, sus almacenes y la herramienta local. Los riesgos de los agentes de IA, del MCP y de los hooks van en `docs/agent-security.md`, que todavía no existe.

## Cómo leer este documento

- **T-nn:** una amenaza. **H-nn:** un hueco que necesita una decisión del instructor (sección 6). **AC-nn:** un caso de abuso.
- **rev. H-nn:** un hallazgo de la [revisión de seguridad](security-review.md) del paso 10. No es el mismo H-nn de la sección 6: las dos numeraciones empezaron por separado.
- **Desde la 0.5**, la columna "Prueba" de las amenazas nuevas o cambiadas cita también el nombre de la prueba xUnit o E2E.
- **Control:** el requisito que ya cubre la amenaza. Cuando lo hace el framework y ningún requisito lo dice, se indica con su fuente o como **por verificar**.
- **Prueba:** la historia y el criterio que la verifican. Un criterio verificable cuenta aunque no sea un caso ❌, siempre que verifique **ese** control. Desde la 0.5 también cuenta una prueba xUnit o E2E que existe y pasa aunque ninguna historia tenga el caso; la fila lo dice y el caso va a "Cambios propuestos". Si no hay ninguna, la celda queda vacía (—) y eso es un hueco.
- **Prioridad del control:** la del requisito, con los niveles de `requirements.md`.
- **Estado:**
  - **Cubierta:** tiene control y prueba. Desde la 0.5, el control puede estar solo en el código cuando ningún requisito lo dice; la fila lo marca "sin requisito" y el requisito va a "Cambios propuestos" (T-99), o dice que es de una herramienta del curso y no del banco (T-103).
  - **Hueco:** falta el control o la prueba.
  - **Riesgo aceptado:** el instructor decidió no cubrirla, con su motivo.
  - **Fuera de alcance:** ya está en "Fuera de alcance" o en las limitaciones documentadas.
  - **Control sin prueba:** tiene un requisito, y el instructor decidió no agregar una prueba propia, porque la cubre el framework o la configuración, o porque no aporta a la clase.
- **Por verificar:** una afirmación sobre Identity, OpenIddict, Blazor, Docker o el navegador que no está en los documentos del proyecto ni se comprobó en la POC.

## Supuestos del threat model

| Id | Supuesto |
|---|---|
| TM-S1 | El aula es una red compartida. Se considera un atacante en la misma red, porque la demostración y los ensayos corren en la Mac del instructor conectada a ella. |
| TM-S2 | Quien tiene una sesión en la cuenta de macOS del instructor (malware o acceso físico) tiene todo: las bases, los archivos `.key` y los anillos de claves. Se analiza en cambio la **copia de solo lectura** de un almacén (un respaldo o un archivo robado), como en RS-47, y a **otro usuario** de la misma Mac. |
| TM-S3 | La escritura directa en una base se analiza para mostrar qué protege el dato asociado de AES-GCM. Que la escritura sea un compromiso total queda como limitación (H-12). |
| TM-S4 | Lo que el framework ya hace y ningún requisito exige (por ejemplo, el handler OIDC valida el ID token) se marca con su fuente o como por verificar, y se le pide una prueba en H-05. |
| TM-S5 | Los detalles del registro de clientes OIDC (redirect URIs, métodos PKCE, permisos del cliente, secreto) y cómo la API verifica la reautenticación se cierran en el contrato del paso 5. Aquí se registran como amenazas y van a H-06 y H-17. Desde la 0.5 están cerrados en [`oidc-client-registration.md`](oidc-client-registration.md) (§6 con el `step_up_id` de T18b). |
| TM-S6 | Desde la 0.5, el inventario sale también del código. Lo que la aplicación publica cuenta como superficie aunque ningún requisito lo pida: así quedaron fuera del análisis las páginas de la plantilla de Identity hasta la revisión del paso 10 (rev. H-12). |

## 1. Inventario

Coincide con el ADR 0001 y el ADR 0002. Además de lo que nombra la skill, hay almacenes que los requisitos implican pero no ubican (marcados con ⚠). La 0.5 agrega la página de ataque (T19) y las páginas de la plantilla de Identity que siguen publicadas (TM-S6).

### Actores

| Actor | Qué tiene | Notas |
|---|---|---|
| Cliente legítimo | Su contraseña, su app TOTP, sus passkeys y sus códigos de recuperación. | `ana`, `bruno`, `carla` y `dora` (RF-01). |
| Atacante externo | Una página web propia, que en el laboratorio se sirve en otro puerto de `localhost` o en `127.0.0.1` (demostraciones de RS-12), y sus propios clientes HTTP. Puede montar un phishing con proxy. Puede tener una cuenta propia en CryptoLab. | Por RS-43, una página en otro puerto de `localhost` es *same-site* con los tres componentes. Desde T19 esa página existe: es la página de ataque. |
| Atacante en la red del aula | Acceso de red a la Mac del instructor (TM-S1). | Solo llega a los puertos publicados en una interfaz que no sea loopback. |
| Atacante con una sesión robada | La cookie de la web o la del servidor de identidad de la víctima, recién creada o vieja. No tiene el access token: con el BFF, el navegador nunca lo recibe (RS-20). | El phishing con proxy roba sesiones recién creadas (RS-14). |
| Atacante con una copia de un almacén | Un respaldo o una copia de una base SQLite, sin los archivos `.key` (RS-47). | |
| Otro usuario o proceso local de la Mac | Una cuenta de macOS distinta de la del instructor, o un proceso que corre en la Mac. | Lo frenan los permisos de archivo (RS-35) y que los puertos solo escuchen en loopback, que no separa procesos locales. |
| Operador (instructor) | Terminal en la Mac: la herramienta local, las bases y los archivos `.key`. | Es quien ejecuta el laboratorio en su equipo: el instructor en clase, o cada estudiante en el suyo. No hay rol de administrador en la app (RF-10). |

### Componentes

| Componente | Qué hace | Fuente |
|---|---|---|
| Navegador | Safari o Chrome en macOS (RNF-02). Solo recibe cookies, nunca tokens (RS-20). | ADR 0001 |
| Web, `CryptoLab.Web` | Blazor Web App como BFF y cliente OIDC confidencial: flujo de código con PKCE, tokens en el servidor, `CookieOidcRefresher` ajustado. | ADR 0001, ADR 0002 |
| Servidor de identidad, `CryptoLab.Identity` | OpenIddict 7.10.0 con ASP.NET Core Identity: inicio de sesión con passkey o con contraseña y TOTP, reautenticación, gestión de credenciales, emisión y revocación de tokens. | ADR 0001, POC 0001 |
| API, `CryptoLab.Api` | Cuentas y transferencias. Valida el JWT y todas las reglas de negocio (RS-25). | ADR 0001 |
| Herramienta local | Generación de los archivos `.key` (la app nunca los genera, RS-35), levantar los componentes (`up`) y vuelta al estado inicial (`reset`, RF-02). **No implementados en `v1.0.0` (T24):** rotación de claves (`keys rotate`, RS-37) y comando del instructor (`user recover`, RF-19). Que la generación sea un comando de esta herramienta es un supuesto: los requisitos solo prohíben que la genere la app. Desde T02 lo es: `tools/CryptoLab.Tool`, `keys init`. | Requisitos |
| Página de ataque, `CryptoLab.AttackPage` | El sitio del atacante de la demostración (T19), en `https://localhost:7199` (mismo sitio, otro origen) y `http://127.0.0.1:7198` (otro sitio). Sirve las páginas de CSRF, clickjacking y passkey pedida desde otro origen, y un relay que pide challenges al servidor de identidad y le reenvía la respuesta de la passkey (phishing con proxy). Desde S02 solo habla con `https://localhost:7101`. | T19, S02, pregunta 8 de los requisitos |
| Páginas de la plantilla de Identity | Las que quedaron después de S01: inicio de sesión, TOTP, código de recuperación, activación del TOTP, registro y su confirmación, confirmación del correo, bloqueo; en la gestión, passkeys, reautenticación, cambiar la contraseña, regenerar los códigos, "cerrar las demás" y la página del segundo factor. Sigue también `/auth` (`Components/Pages/Auth.razor`), que solo saluda al usuario con sesión: ningún requisito la pide (P-03). S01 quitó las demás (`EnableAuthenticator`, datos personales y su export, borrado de la cuenta, inicios externos, cambio de correo, `SetPassword`, "Olvidé mi contraseña" y el restablecimiento, reenvío de la confirmación). | `blazor -au Individual`, S01 |

### Almacenes

| Id | Almacén | Qué guarda | Fuente |
|---|---|---|---|
| A1 | SQLite del servidor de identidad | Usuarios, hashes cifrados con el pepper, semillas TOTP cifradas, hashes de los códigos de recuperación, claves públicas de las passkeys, reautenticaciones de un solo uso (T09), entradas de tokens y autorizaciones de OpenIddict y la auditoría de identidad. Sin tokens de referencia, la tabla de tokens no guarda el refresh token (T05; ver T-93). | S-1, RS-03, RS-07, RS-09, pregunta 19 |
| A2 | SQLite de la API | Cuentas, movimientos, claves de idempotencia, filas de bloqueo, desafíos de *step-up* con su id (T18b) y la auditoría de transferencias. | S-1, RS-28, RS-29 |
| — | Auditoría (RS-38) | Una tabla en cada base (A1 y A2), con la misma estructura y el mismo id de correlación. | RS-38, pregunta 17 |
| A3 | Archivos `.key` | Clave maestra (semilla TOTP) y clave del pepper, en dos archivos. | RS-35 |
| A4 ⚠ | `SessionStore` de la web | Un ticket por sesión con el usuario, el identificador de sesión y los tokens (access, refresh e ID). Vive en memoria (RS-19, desde la versión 1.2): `MemoryTicketStore`. | RS-19, ADR 0002 |
| A5 ⚠ | Anillos de claves de Data Protection | Las claves que protegen la cookie del servidor de identidad, la de la web, los tokens antiforgery y la marca de `prompt=login` de la POC; según la documentación de ASP.NET Core, también los enlaces de confirmación y restablecimiento de Identity (**por verificar** para .NET 10). Efímero, en memoria (RS-57). | POC 0001 (comprobación 2), RS-57 |
| A6 ⚠ | Claves de firma y cifrado de OpenIddict | Firman los ID tokens y los access tokens. Efímeras en el laboratorio, como en la POC (RS-58). Los access tokens van sin cifrar. | POC 0001 (entorno), RS-58 |
| A7 | Retirado (2026-12-07) | Ningún componente envía correo. La recuperación es con códigos y TOTP. No hay buzón. | RNF-12 |
| A8 | Logs técnicos | Lo que escribe cada componente. | RS-39, RS-40 |
| A9 ⚠ | Secreto del cliente OIDC de la web | El secreto con el que la web se presenta en el endpoint de token. Fuera de Git (RS-58), en `web-client.secret`, en la misma carpeta que los `.key`. | ADR 0001 (cliente confidencial), RS-58 |

### Externos

| Externo | Notas |
|---|---|
| Autenticador | Touch ID con iCloud Keychain en la demostración (RNF-04). El autenticador virtual de Chrome en las pruebas (RNF-06). Las passkeys sincronizadas dependen de la cuenta de Apple o de Google (H-13). |

## 2. Diagrama de flujo de datos

Todo corre en la misma Mac. Las zonas son procesos distintos, no máquinas. Por eso los archivos `.key` y las bases comparten disco (RS-35) y los tres componentes comparten el sitio `localhost` (RS-43).

```mermaid
flowchart LR
  subgraph Z0["Z0 · Fuera de la confianza"]
    ATK["Página de ataque, T19<br/>(localhost:7199 y 127.0.0.1:7198)<br/>con el relay de passkey"]
    CLI["Cliente HTTP del atacante<br/>(proceso local o equipo del aula)"]
  end

  subgraph Z1["Z1 · Navegador del usuario"]
    BR["Safari o Chrome"]
    AUTH["Autenticador<br/>(Touch ID + iCloud Keychain;<br/>virtual en las pruebas)"]
  end

  subgraph Z2["Z2 · Web (BFF)"]
    WEB["CryptoLab.Web<br/>Blazor Web App, cliente OIDC"]
    SS[("A4 · SessionStore<br/>tickets con tokens")]
    DPW[("A5 · Data Protection<br/>de la web")]
    CS[("A9 · secreto del cliente")]
  end

  subgraph Z3["Z3 · Servidor de identidad"]
    IDP["CryptoLab.Identity<br/>OpenIddict + Identity"]
    IDB[("A1 · SQLite identidad")]
    KEY[("A3 · archivos .key<br/>clave maestra y pepper")]
    OIK[("A6 · claves de OpenIddict")]
    DPI[("A5 · Data Protection<br/>del servidor")]
  end

  subgraph Z4["Z4 · API"]
    API["CryptoLab.Api"]
    ADB[("A2 · SQLite API")]
  end

  subgraph Z6["Z6 · Operador"]
    OP["Instructor"]
    TOOL["Herramienta local<br/>keys init, up y reset (RF-02)<br/>Sin implementar (T24): RF-19 y RS-37"]
  end

  BR -->|"L1 · HTTPS, cookie __Host- de la web"| WEB
  BR -->|"L2 · HTTPS, cookie __Host- del servidor,<br/>formularios, WebAuthn, authorize y endsession"| IDP
  BR <-->|"L9 · WebAuthn"| AUTH
  WEB -->|"L3 · token, renovación, revocación<br/>(secreto del cliente + PKCE)"| IDP
  WEB -->|"L4 · HTTPS, access token JWT,<br/>Idempotency-Key"| API
  API -->|"L5 · discovery y claves públicas"| IDP
  IDP -->|"L6"| IDB
  IDP -->|"L6"| KEY
  IDP -->|"L6"| OIK
  IDP -->|"L6"| DPI
  WEB -->|"L6"| SS
  WEB -->|"L6"| DPW
  WEB -->|"L6"| CS
  API -->|"L6"| ADB
  OP -->|"L8 · terminal"| TOOL
  TOOL -->|"L8"| IDB
  TOOL -->|"L8 · crea"| KEY
  TOOL -->|"L8"| ADB
  ATK -.->|"la víctima abre la página"| BR
  ATK -.->|"L12 · relay: pide el challenge<br/>y reenvía la respuesta"| IDP
  CLI -.->|"L10 · directo, sin pasar por la web"| API
```

## 3. Límites de confianza

| Id | De → a | Qué cruza | Protocolo y protección |
|---|---|---|---|
| L1 | Navegador → web | Cookie de sesión de la web, formularios y acciones (transferencias, consulta del titular, cierre de sesión), redirecciones al servidor de identidad. Nunca tokens. Si se usan componentes interactivos de servidor, también una conexión WebSocket. | HTTPS con el certificado de desarrollo; cookie `__Host-`, `HttpOnly` y `Secure` (RS-21); cookies temporales de correlación y nonce en `/signin-oidc` (excepción de RS-21). |
| L2 | Navegador → servidor de identidad | Correo, contraseña, códigos TOTP y de recuperación, ceremonias WebAuthn (challenge, respuesta firmada), cookie de Identity, `/connect/authorize` (código de autorización en la redirección), `/connect/endsession`, gestión de credenciales, reautenticación, enlaces de correo. | HTTPS; cookie `__Host-` propia (RS-21); RP ID `localhost` y origin fijo (RS-12). |
| L3 | Web → servidor de identidad | Canje del código con `code_verifier` y el secreto del cliente; renovación con el refresh token; revocación (RF-21). Respuestas con access, refresh e ID token. | HTTPS de servidor a servidor; cliente confidencial con PKCE (RS-20). |
| L4 | Web → API | Access token JWT de vida corta, `Idempotency-Key` (RF-28), datos de la transferencia, prueba de reautenticación ligada a la operación (RS-18). | HTTPS; `Authorization: Bearer`; la API valida `iss`, `aud`, `exp`, firma y scopes (RS-20). |
| L5 | API → servidor de identidad | Documento de discovery y claves públicas de firma (JWKS). | HTTPS. La API no consulta al servidor de identidad por cada token (RS-45). |
| L6 | Componentes → sus almacenes en disco | Lectura y escritura de A1, A2, A4 a A6 y A9; lectura de A3. | Sistema de archivos local; permisos `600` en A3 (RS-35). |
| L7 | Retirado el 2026-12-07 | Ningún componente envía correo. No hay buzón ni SMTP. La recuperación es con códigos y TOTP. | — |
| L8 | Operador → herramienta local → almacenes | `keys init` crea A3 y A9, y `reset` borra A1 y A2 (RF-02). No implementados en `v1.0.0` (T24): la rotación de claves, que reescribiría A3 (RS-37), y el comando del instructor, que escribiría en A1 (RF-19). | Terminal de la Mac. |
| L9 | Navegador ↔ autenticador | Challenge, RP ID, verificación del usuario y firma. | API WebAuthn del navegador y del sistema operativo. |
| L10 | Cliente HTTP cualquiera → API | Peticiones que no pasan por la web: un proceso local, una prueba de integración o, si un puerto está publicado fuera de loopback, un equipo del aula. | La API exige un access token (RS-20). |
| L12 | Página de ataque → servidor de identidad | El relay pide las opciones de passkey (challenge y cookie de estado) y envía la respuesta que firmó la víctima con la cookie de estado y el token antiforgery. No pone header `Origin` (`PasskeyRelay.cs`): el `clientDataJSON.origin` es el de la página de ataque. Es T-21 hecho herramienta, sin la variante del header coincidente, que solo prueba la integración de US-02 ❌5. | HTTPS. El servidor de identidad rechaza el origin por RS-12. El destino del relay solo puede ser `https://localhost:7101` (S02). |

**Límite que no existe por ahora.** Con el ADR 0002 no hay flujo servidor de identidad → web. Back-Channel Logout lo agregaría como L11 (sección 4.11). Por eso el límite nuevo de la 0.5 es L12.

## 4. STRIDE por límite y almacén

Nombres de las categorías: **Suplantación** (autenticación), **Manipulación** (integridad), **Repudio** (no repudio), **Divulgación** (confidencialidad), **Denegación de servicio** (disponibilidad) y **Elevación de privilegios** (autorización).

### 4.1 L1 · Navegador → web

| Id | Límite o almacén | STRIDE | Amenaza concreta en CryptoLab | Control (RS o RF) | Prueba | Prioridad del control | Estado |
|---|---|---|---|---|---|---|---|
| T-01 | L1 | Suplantación | El atacante copió la cookie de la web de `ana` y la usa después de que ella cerró sesión. | RF-21, RS-19 (el ticket se borra del servidor) | US-12 ❌4 | Imprescindible | Cubierta |
| T-02 | L1 | Suplantación | Con la cookie de `ana` **recién creada** (phishing con proxy), el atacante pide a través de la web USD 2.000 a una cuenta suya. El `auth_time` del inicio de sesión es reciente, y un *step-up* basado solo en `max_age` lo dejaría pasar. | RF-29, RS-14 ("el inicio de sesión no cuenta"), RS-18 | US-19 ❌5, ❌9 | Imprescindible | Cubierta |
| T-03 | L1 | Suplantación | Con la cookie vigente, el atacante transfiere montos bajo el umbral, hasta USD 1.000 acumulados en 24 horas. | RF-29 (umbral acumulado) | US-19 ❌7 (partir el monto) | Imprescindible | Fuera de alcance: lo que faltaría son los beneficiarios registrados ("Fuera de alcance") |
| T-04 | L1 | Suplantación | `ana` elimina una passkey o cierra las demás sesiones, pero la sesión robada sigue viva en la web hasta que vence su access token, y en ese tiempo transfiere bajo el umbral. | RS-22, RS-23 ([ADR 0002](adr/0002-logout-propagation.md)) | US-14 ❌5, US-04 punto 4 | Imprescindible | Riesgo aceptado por el ADR 0002. Ventana = vida del access token menos el margen de renovación (1 minuto en el perfil de demostración; el valor normal es la pregunta abierta 7). Se cerraría con RS-24 (Solo documentado). Ver 4.11 |
| T-05 | L1 | Suplantación | Una sesión olvidada en un equipo compartido sigue abierta horas después. | RS-19 (15 min de inactividad, 8 h de máximo) | US-13 puntos 1 y 2, ❌3. Desde S02, la inactividad de la web también: `Session_WithoutRequestsForMoreThan15Minutes_Expires`, `Session_WithARequestEvery10Minutes_StaysUntilTheAbsoluteLimit` (rev. H-07) | Imprescindible | Cubierta |
| T-06 | L1 | Manipulación | **CSRF entre puertos.** La página de ataque, servida en otro puerto de `localhost`, envía un POST de transferencia de USD 50 a `bruno` (o un cierre de sesión) a la web. El navegador agrega la cookie de `ana`, porque la página es *same-site* (RS-43) y SameSite no la frena. Si la web usa componentes interactivos, la variante es abrir el WebSocket del circuito desde la página de ataque. | RS-53 (token antiforgery; origin en la conexión interactiva). Resuelto en T17: los POST de la web exigen el token antiforgery (`TransferPost_FromAnotherPortWithoutAntiforgery_IsRejected`) | US-18 ❌11; E2E `attack-page.spec.ts` "CSRF" | Imprescindible | Cubierta para los formularios. La variante del circuito: los dos componentes publican `/_blazor` y ASP.NET Core 10 no compara el `Origin`, pero ninguna página usa el modo interactivo. Riesgo aceptado por el instructor el 2026-12-05 (rev. H-09); se reabre si una acción pasa al circuito. Ver la sección 5 |
| T-07 | L1 | Manipulación | **Clickjacking.** La página de ataque carga la confirmación de la transferencia en un `iframe` transparente y hace que `ana` pulse "Confirmar". | RS-54 | US-18 ❌12 | Imprescindible | Cubierta |
| T-08 | L1 | Manipulación | Un XSS o una extensión en el navegador de `ana` cambia la cuenta de destino o el monto después de que ella se reautenticó. | RS-18 | US-19 ❌6 | Imprescindible | Cubierta |
| T-09 | L1 | Manipulación | Un doble clic, un reintento o la misma clave de idempotencia con otro monto mueven el dinero dos veces. | RF-28, RS-29 | US-20 ❌3, ❌4, ❌5 | Imprescindible | Cubierta |
| T-10 | L1 | Elevación de privilegios | XSS almacenado en la descripción de una transferencia: el script corre en la sesión de `bruno` cuando ve su historial y hace peticiones con su cookie. | RS-34 | US-18 ❌9 | Si da el tiempo (igual que RF-31, que crea el campo) | Cubierta |
| T-11 | L1 | Repudio | `ana` niega haber hecho una transferencia aceptada de USD 2.000 con reautenticación. Hay un movimiento (RS-30), pero la auditoría mínima solo guarda las transferencias **rechazadas**; las aceptadas, la reautenticación y el inicio de sesión exitoso solo están en RS-51. | RS-38 (desde la versión 1.2), RS-30 | US-23 punto 1 | Imprescindible | Cubierta |
| T-12 | L1 | Divulgación | Un XSS o una extensión del navegador lee tokens de la página o del almacenamiento del navegador. | RS-20, RS-21 (BFF: el navegador nunca tiene tokens) | US-12 punto 3 (revisa lo que recibe el navegador) | Imprescindible | Cubierta |
| T-13 | L1 | Divulgación | Un error muestra al usuario una página con la traza, rutas y consultas SQL. La demostración corre en el entorno de desarrollo, donde ASP.NET Core muestra por defecto la página de excepción del desarrollador. | RS-56 | US-21 ❌7 | Imprescindible | Cubierta |
| T-14 | L1 | Elevación de privilegios | La web reenvía a la API cualquier petición del navegador (proxy genérico), así que el navegador elige la operación y la web pone el token. | RS-25 y RS-30: la API valida todo igual. Nota de diseño: la web expone solo las operaciones definidas | US-18 ❌2, ❌3 | Imprescindible | Cubierta |

- **Denegación de servicio:** no aplica en el laboratorio. Los componentes escuchan en `localhost` y hay un solo usuario. Con H-09, nada se publica en la red del aula.

### 4.2 L2 · Navegador → servidor de identidad

| Id | Límite o almacén | STRIDE | Amenaza concreta en CryptoLab | Control (RS o RF) | Prueba | Prioridad del control | Estado |
|---|---|---|---|---|---|---|---|
| T-15 | L2 | Suplantación | El atacante conoce la contraseña de `ana` e intenta entrar sin el TOTP, o abriendo directo una página protegida. | RF-07 | US-01 ❌3 | Imprescindible | Cubierta |
| T-16 | L2 | Suplantación | Fuerza bruta de códigos TOTP después de acertar la contraseña de `carla`. | RS-04 | US-01 ❌6 | Imprescindible | Cubierta |
| T-17 | L2 | Suplantación | Fuerza bruta o relleno de credenciales sobre la contraseña. | RS-04 (`lockoutOnFailure: true`) y RF-07 (siempre hace falta el TOTP) | US-01 ❌9. La variante con la sesión robada, en la página de cambiar la contraseña, es T-98 | Imprescindible | Cubierta |
| T-18 | L2 | Suplantación | Un phishing con proxy captura un código TOTP de `ana` y lo usa después de ella, dentro de los mismos 30 s. | RS-06 | US-01 ❌4 | Imprescindible | Cubierta |
| T-19 | L2 | Suplantación | El proxy envía el mismo código TOTP **en paralelo** con la víctima, buscando que el control de un solo uso lea antes de escribir. | RS-06 | US-01 ❌11 (*Si da el tiempo*); el reuso secuencial es US-01 ❌4 | Imprescindible; la prueba en paralelo, Si da el tiempo | Cubierta (prueba Si da el tiempo, decisión del instructor) |
| T-20 | L2 | Suplantación | Un phishing con proxy retransmite en tiempo real la contraseña y el TOTP, o la reautenticación con contraseña y TOTP. | RS-44 (solo la passkey resiste); RS-06 y RS-14 limitan el daño | — | Solo documentado | Fuera de alcance (RS-44) |
| T-21 | L2 | Suplantación | **Relay del challenge.** El atacante pide con su propio cliente las opciones de passkey al servidor de identidad (challenge y cookie de estado), hace que `ana` firme ese challenge en su página de otro puerto de `localhost` (RP ID `localhost` válido ahí) y envía la respuesta con un cliente que pone `Origin` igual al de su página. Con la configuración por defecto de Identity, el origin de la respuesta se compara con el header `Origin` de la petición y **se acepta** (POC, sorpresa S2). | RS-12 (`ValidateOrigin` con lista fija) | US-02 ❌5 (integración, con el header coincidente). Desde T19, también la E2E de la página de ataque: el relay hace el ataque desde 7199, sin header `Origin`, y el servidor de identidad lo rechaza por la lista fija (`attack-page.spec.ts`, "passkey pedida desde la página de ataque"). Qué haría la validación por defecto de Identity sin header `Origin`: **por verificar**; con la lista fija no importa | Imprescindible | Cubierta |
| T-22 | L2 | Suplantación | La página de ataque en `http://127.0.0.1:7198` pide la passkey (`127.0.0.1` es un contexto seguro para WebAuthn aunque sea `http`). | RS-12 (el RP ID no puede ser una IP) | US-02 ❌6; E2E `passkeys.spec.ts` y `attack-page.spec.ts` en Chromium; en Safari, la prueba manual 2 del plan de pruebas | Imprescindible | Cubierta |
| T-23 | L2 | Suplantación | Se reenvía una respuesta de passkey ya usada (*replay*). Según la POC (prueba 3b), Identity guarda el challenge en una cookie. Si se reenvía también esa cookie, el rechazo depende de cómo Identity consume el challenge, no de que el navegador la haya borrado. Resuelto en T08: Identity no lo impedía y lo impide `ConsumedPasskeyChallenges` (`PasskeySignIn_WithReplayedAssertionAndStateCookie_IsRejected`). Por TLS, quien puede hacerlo es una extensión maliciosa o una prueba de integración, no un proxy. | RS-12 (cada challenge una sola vez) | US-02 ❌8 (integración). Si el *replay* pasa, se documenta como hallazgo | Imprescindible | Cubierta |
| T-24 | L2 | Suplantación | Un autenticador sin verificación de usuario (UV = 0) responde al challenge. | RS-10 | US-02 ❌3 (E2E: lo bloquea el navegador; integración: el servidor rechaza UV = 0) | Imprescindible | Cubierta |
| T-25 | L2 | Suplantación | Una respuesta de passkey con la firma alterada. | RS-12 (desde la versión 1.2). Lo implementa Identity (WebAuthn nivel 3, §7.2); comprobado en T08 con `PasskeySignIn_WithTamperedSignature_IsRejected` | US-02 ❌7 | Imprescindible | Cubierta |
| T-26 | L2 | Suplantación | Alguien que vio un código TOTP o un código de recuperación de `ana` se reautentica solo con él. | RF-20, RS-15 | US-05 ❌5, US-07 ❌7 | Imprescindible | Cubierta |
| T-27 | L2 | Suplantación | El atacante controla el buzón de `ana` y restablece la contraseña solo con el enlace. | RF-18, RS-31 | US-10 ❌4, ❌5, ❌6 | Si da el tiempo (igual que el flujo) | Cubierta en los requisitos; en el código, pendiente de T22. Las páginas de la plantilla ("Olvidé mi contraseña" sin segundo factor y con un enlace de 1 día) se quitaron en S01 (rev. H-08): hasta T22 el flujo no existe |
| T-28 | L2 | Suplantación | Una cuenta como la de `dora` (contraseña sin TOTP): quien conoce la contraseña asocia su propio TOTP. | RS-52 | — | Solo documentado | Fuera de alcance (RS-52) |
| T-29 | L2, L1 | Suplantación | **Open redirect.** El atacante envía un enlace al servidor de identidad real con `ReturnUrl=https://sitio-falso`; después del inicio de sesión, `ana` termina en el sitio falso, que le pide "otra vez" el TOTP. Las mismas variantes: el `returnUrl` de los endpoints de inicio y cierre de sesión de la web, `post_logout_redirect_uri` en `/connect/endsession` y el `returnUrl` de `POST /Account/Logout` del servidor de identidad (usa `LocalRedirect`: con una URL que no es local lanza una excepción y responde la página de error genérica, no redirige). Desde la 0.5, también la variante con un carácter de control: `/login?ReturnUrl=/%09/sitio-falso` en la web pasaba un filtro que solo miraba `//` y `/\`, y el navegador quita el tabulador (WHATWG URL) y navega a `//sitio-falso` (rev. H-04). | La plantilla aceptaba cualquier URI relativa; la regla propia es `LocalReturnUrl` (T07), que desde S02 está en `CryptoLab.Common` y la usan el servidor de identidad y `/login` de la web. OpenIddict solo acepta las URIs de cierre registradas (T05). RF-09 obliga a tocar esa URL en `LoginWith2fa` | US-01 ❌10 (ampliado en la 1.2 a la web y los caracteres de control), US-12 ❌6. `TotpSignIn_AbsoluteReturnUrl_StaysOnThisHost`, `EndSession_UnregisteredPostLogoutRedirectUri_DoesNotRedirectThere`; en la web, `Login_ReturnUrlWithBackslash_StaysOnThisHost` y `Login_ReturnUrlWithControlCharacter_StaysOnThisHost` (S02, con `\t`, `\n` y `\r\n`) | Imprescindible (RF-06, RF-21) | Cubierta |
| T-30 | L2 | Suplantación | Se roba o se inyecta un código de autorización: el atacante cambia `redirect_uri`, o fuerza PKCE `plain`, que el discovery de OpenIddict anuncia (POC, sorpresa S11). | RS-58 (URIs exactas, solo `S256`, PKCE) | PKCE `plain`: `Discovery_AdvertisesOnlyS256_AndPlainIsRejected` (T05). Cambiar `redirect_uri`: sin prueba (la de `post_logout_redirect_uri` es otra URI). Ninguna historia tiene el caso | Imprescindible | Control sin prueba para `redirect_uri` (decisión del instructor de la 0.4); la variante de PKCE `plain` ya tiene prueba (rev. H-12) |
| T-31 | L2 | Suplantación | **CSRF de inicio de sesión.** El atacante hace que el navegador de `ana` termine en `/signin-oidc` con un código del atacante, y `ana` opera en la cuenta del atacante sin darse cuenta. | El handler OIDC usa cookies de correlación y de nonce (POC, comprobación 3); que con ellas, `state` y PKCE rechace el callback: **por verificar**. Ningún RS lo dice | — (decisión del instructor: lo cubre el framework) | Imprescindible (RF-06) | Control sin prueba |
| T-32 | L2 | Manipulación | CSRF o clickjacking contra las páginas de gestión de la cuenta en el servidor de identidad (renombrar o eliminar una passkey, cerrar sesión), desde la página de ataque *same-site*. | RS-53, RS-54; RS-14 frena lo sensible | US-18 ❌11, ❌12 (sobre la web). En el servidor de identidad, el enmarcado está probado en los tres componentes (`Response_IncludesFrameAncestorsAndDeny`), pero el CSRF no: los formularios de Blazor llevan el token antiforgery y `PasskeyRequestOptions` lo valida (leído en el código), y ninguna prueba envía un POST sin él. Desde S01 hay más formularios que cambian estado: cambiar la contraseña, regenerar los códigos, reautenticación, "cerrar las demás" y `/Account/Logout` | Imprescindible | Control sin prueba en el servidor de identidad hasta S04, que escribe la prueba de US-05 ❌12 (era Cubierta) |
| T-33 | L2 | Manipulación | `dora` intenta saltarse la activación del TOTP abriendo directo una página, o volviendo a la web. | RF-12 | US-24 ❌5, ❌6 | Imprescindible | Cubierta |
| T-34 | L2 | Manipulación | La web pide `prompt=login`, pero el atacante vuelve directo a `/connect/authorize` sin autenticarse, o manipula la marca de la hora del desafío para recibir un código con un `auth_time` viejo. | RS-14 (verificación estricta con marca protegida, POC 2) | US-05 ❌8 | Imprescindible | Cubierta |
| T-35 | L2 | Repudio | `ana` niega haber agregado una passkey o cambiado su contraseña. | RS-16, RS-38 | US-23 punto 1 y ❌3 | Imprescindible | Cubierta |
| T-36 | L2 | Divulgación | La clave TOTP o la URI `otpauth://` quedan en la caché del navegador, en un log o en una URL. | RS-08, RS-39 | US-24 ❌7, US-06 ❌6 | Imprescindible | Cubierta. La semilla activa mostrada otra vez por una página de la plantilla es T-95 |
| T-37 | L2 | Divulgación | Los códigos de recuperación se muestran otra vez al recargar. | RF-12 | US-24 ❌8 | Imprescindible | Cubierta |
| T-38 | L2 | Divulgación | El registro y "Olvidé mi contraseña" revelan qué correos tienen cuenta. | RS-31, RS-32 | US-09 ❌3, US-10 ❌3 | Si da el tiempo (igual que los flujos) | Hueco: pendiente de T21, por decisión del instructor del 2026-12-05, igual que T-101 (era Cubierta: los requisitos y las historias lo cubren, pero la página publicada no cumple). El tiempo de respuesta es la pregunta abierta 13. En el código, el registro de la plantilla está publicado y enlazado desde la web (T18c) y revela qué correos tienen cuenta: pendiente de T21, por decisión del instructor del 2026-12-05 (rev. H-05). "Olvidé mi contraseña" se quitó en S01. Ver T-101 |
| T-39 | L2 | Divulgación | El inicio de sesión revela qué correos existen: el mensaje de bloqueo solo aparecería en cuentas reales, y con un usuario que no existe Identity no calcularía PBKDF2, así que respondería más rápido (los dos, **por verificar**). | RS-60 | — | Solo documentado | Fuera de alcance (RS-60) |
| T-40 | L2 | Denegación de servicio | Quien conoce el correo de `ana` escribe contraseñas incorrectas hasta bloquearla, una y otra vez. Es el costo de RS-04. El bloqueo también frena el inicio de sesión con passkey (pregunta 18; comprobado en T06 con `PasskeySignIn_WhileAccountIsLocked_IsRejected`): bloqueada, `ana` no entra por ningún método. | RS-59 | — | Solo documentado | Fuera de alcance (RS-59) |
| T-41 | L2 | Denegación de servicio | Alguien llena la base de passkeys de un usuario. | RS-13 (máximo 10) | US-03 ❌8 | Imprescindible | Cubierta |
| T-42 | L2 | Elevación de privilegios | Desactivar el TOTP para dejar un camino solo con contraseña. | RF-16 | US-06 ❌5 | Imprescindible | Cubierta |
| T-43 | L2 | Elevación de privilegios | Con la sesión de `ana` recién robada, el atacante agrega su propia passkey sin reautenticarse, o con una reautenticación vencida o ya usada. | RS-14 | US-03 ❌5, ❌6, ❌7 | Imprescindible | Cubierta. Las otras acciones de RS-14 son T-96 y T-97; usar la reautenticación que la víctima hizo para otra acción es T-100 |
| T-44 | L2 | Elevación de privilegios | La misma reautenticación usada **en paralelo** para dos acciones (dos passkeys, o dos transferencias altas). | RS-14 (sirve para una sola acción) | US-03 ❌10, US-19 ❌11 (*Si da el tiempo*); los secuenciales son US-03 ❌7 y US-19 ❌8 | Imprescindible; la prueba en paralelo, Si da el tiempo | Cubierta (prueba Si da el tiempo, decisión del instructor) |
| T-45 | L2 | Elevación de privilegios | `ana` elimina una passkey de `bruno` cambiando el id en la petición. | RF-10 | US-04 ❌5 | Imprescindible | Cubierta |
| T-46 | L2 | Elevación de privilegios | XSS con el nombre de una passkey en la lista. | RS-13 | US-03 ❌9 | Imprescindible | Cubierta |
| T-90 | L2 | Elevación de privilegios | **`auth_time` que avanza solo.** Con `ValidationInterval = 0`, `SecurityStampValidator` crea un principal nuevo en cada petición, pierde `amr` y reinicia `IssuedUtc` (POC, sorpresas S1 y S3). Si `auth_time` se perdiera o saliera de `IssuedUtc`, una sesión robada parecería "recién autenticada" en cada petición y pasaría `max_age`. Si `amr` queda en `pwd`, la auditoría y la web registran mal el método. | RS-14 (`auth_time` como claim, no de `IssuedUtc`), RS-22 (`OnRefreshingPrincipal` conserva `amr` y `auth_time`) | US-05 ❌9 | Imprescindible | Cubierta |
| T-95 | L2 | Divulgación | **La semilla TOTP activa, otra vez.** Con la sesión del servidor de identidad de `ana` (phishing con proxy o extensión), el atacante abre `EnableAuthenticator` de la plantilla, que descifraba la semilla activa y la mostraba con su QR aunque el TOTP ya estuviera activo, o descarga "datos personales", que la exportaba en el JSON. Ninguna de las dos pedía reautenticación. Con la contraseña que capturó el mismo proxy, genera códigos cuando quiera: entra y se reautentica para transferencias altas. El cifrado de la semilla en la base (RS-07) no protege este camino (rev. H-01). | RS-08 (la clave se muestra solo durante la activación). S01 quitó `EnableAuthenticator`, los datos personales y su export; la reconfiguración es RF-15 (T23), con reautenticación y una semilla nueva | `EnableAuthenticator_WithActiveTotp_DoesNotShowTheSeed`, `DownloadPersonalData_DoesNotExportTheSeed` (S01). US-24 ❌7, ampliado en la 1.2 | Imprescindible | Cubierta |
| T-96 | L2 | Elevación de privilegios | **Códigos de recuperación nuevos con la sesión robada.** El atacante regenera los 10 códigos de `ana` sin reautenticarse. Con la contraseña capturada entra después con un código, sin TOTP: es persistencia. Además invalida los códigos de `ana` y cierra sus demás sesiones (rev. H-02). | RS-14 (regenerar los códigos es una acción sensible). Desde S01, la página consume la reautenticación de un solo uso de T09 | `GenerateRecoveryCodes_WithoutReauthentication_IsRejected`, `GenerateRecoveryCodes_AfterReauthentication_WorksOnlyOnce` (S01). US-07 ❌8 (desde la 1.2) | Imprescindible (RS-14); el flujo, RF-14, es Si da el tiempo (sección 5) | Cubierta |
| T-97 | L2 | Elevación de privilegios | **Cambiar la contraseña con la sesión robada.** Con la sesión de `ana` y la contraseña que capturó el proxy, el atacante la cambia sin un segundo factor; eso además cierra las demás sesiones de `ana` (rev. H-03). | RS-14. Desde S01, la página consume la reautenticación de T09 | US-08 ❌3: `ChangePassword_WithoutReauthentication_IsRejected`; `ChangePassword_AfterReauthentication_ChangesIt` (S01) | Imprescindible (RS-14); el flujo, RF-17, es Si da el tiempo (sección 5) | Cubierta |
| T-98 | L2 | Suplantación | **Adivinar la contraseña desde la sesión robada.** El atacante tiene la sesión de `ana` pero no su contraseña. Antes de S01 probaba contraseñas en el campo "contraseña actual" de la página de cambiarla o de la de borrar la cuenta, que no las contaban para el bloqueo; cuando acertaba, la cambiaba o borraba la cuenta (rev. H-03). Desde S01 la página compara la contraseña solo si hay una reautenticación vigente, que el atacante no puede hacer sin credenciales: el único camino que queda es con la reautenticación de la víctima (T-100), y ahí cada fallo cuenta. | RS-04 (cuentan los fallos de contraseña) y RS-14. Desde S01, `ChangePassword.razor` exige la reautenticación antes de comparar, y `CryptoLabSignInManager.CheckCurrentPasswordAsync` cuenta cada fallo con `AccessFailedAsync`; la página de borrar la cuenta se quitó | `ChangePassword_WithoutReauthentication_IsRejected` (sin reautenticación no se compara) y `ChangePassword_WrongCurrentPassword_CountsTowardLockout` (con reautenticación, cada fallo cuenta), de S01. US-08 ❌4 (desde la 1.2) | Imprescindible | Cubierta |
| T-99 | L2 | Elevación de privilegios, Manipulación | **Páginas de la plantilla que nadie pidió.** El generador `blazor -au Individual` publica páginas que ningún requisito pide ni ninguna tarea revisó: borrar la cuenta solo con la contraseña, cambiar el correo, `SetPassword`, inicios externos, reenviar la confirmación y "Olvidé mi contraseña" sin segundo factor. Cada una es un camino que salta un control que el resto de la app respeta; de dos de ellas salieron T-95 y T-98 (rev. H-06, rev. H-08). | RS-63 (desde la 1.4). S01 quitó las páginas y los endpoints que ningún requisito pide, como antes `Disable2fa` y `ResetAuthenticator` (bitácora, 2026-12-05). S04 quita `/auth` | `RemovedTemplatePage_Returns404`, `RemovedTemplateEndpoint_DoesNotRun`, `AccountPages_DoNotLinkToRemovedPages` (S01). US-21 ❌8 (desde la 1.2) | Imprescindible | Cubierta |
| T-100 | L2 | Elevación de privilegios, Denegación de servicio, Repudio | **Usar la reautenticación que hizo la víctima.** La reautenticación de T09 se guarda con el usuario y la hora, nada más: no está ligada a la acción para la que se pidió ni a la sesión que la hizo. El atacante tiene una sesión de `ana` (robada antes, o la copia que guardó el proxy) y la vigila: la página de passkeys muestra si hay una reautenticación vigente. Cuando `ana` se reautentica para agregar una passkey, en los 2 minutos siguientes el atacante la gasta antes que ella: regenera los códigos (no pide la contraseña), agrega **su** passkey, elimina una de `ana` o, con la contraseña capturada, la cambia. Cada una cierra las demás sesiones, también la de `ana`. Las páginas de passkeys, de cambiar la contraseña y de regenerar los códigos muestran si hay una reautenticación vigente (`canAdd`, `canChange`, `canGenerate`). **Variantes:** sin la contraseña, el atacante prueba contraseñas en la página de cambiarla mientras la reautenticación siga vigente, porque un fallo no la consume (`ChangePassword.razor`): no acierta antes del bloqueo de RS-04, pero bloquea a `ana` (Denegación de servicio). Y la auditoría anota la reautenticación con la acción que dice el `ReturnUrl` (`SecurityAudit.ReauthenticationAction`), no con la que la usó: dirá "agregar passkey" aunque se gastara en los códigos (Repudio, RS-38). RS-14 se cumple al pie de la letra (un solo uso, 2 minutos), pero el inicio de sesión robado vuelve a alcanzar. Las transferencias no tienen este problema: su *step-up* está ligado al desafío (T18b, T-102). | RS-14 desde la 1.4: la reautenticación queda ligada a la sesión y a la acción, y la auditoría anota la acción con la que se consumió. La copia exacta de la cookie es la misma sesión: limitación RS-64 | US-05 ❌10 y ❌11 (S04; las reproducciones pasan a ser pruebas del proyecto). Reproducido el 2026-12-05 con dos pruebas temporales que no se versionan, `R6_GrantForPasskey_UsedFromAnotherSessionForRecoveryCodes` y `R7_GrantForPasskey_UsedInTheSameSessionForRecoveryCodes` (diff en `security/reports/repro/S03-R6-R7-reauthentication-grant.diff.txt`, fuera de Git): una reautenticación pedida para passkeys regenera los códigos desde otra sesión de `ana` y desde la misma (10 códigos nuevos en las dos). Agregar o eliminar una passkey y las variantes, leyendo el código: usan la misma consulta | Imprescindible | Hueco hasta S04: el control está decidido (RS-14 1.4) y falta en el código. Lo de la copia de la cookie queda como limitación documentada (RS-64) |
| T-101 | L2 | Manipulación, Divulgación | **Registro de la plantilla.** Según `RegisterConfirmation.razor` (leído en el código, como en rev. H-05; no se ejecutó), `RegisterConfirmation?email=X` responde 404 si el correo no tiene cuenta y, si la tiene, muestra en la pantalla un enlace de confirmación válido, porque el emisor de correos de la plantilla (`IdentityNoOpEmailSender`) no envía nada. El enlace sale para cualquier cuenta que exista, no solo para las que registró el atacante. El atacante registra el correo de otra persona y lo confirma él mismo, sin acceso al buzón, o confirma cualquier cuenta sin confirmar; y con la diferencia entre las dos respuestas sabe qué correos tienen cuenta (T-38). El alta acepta cualquier dominio, y RF-03 pide `.test` (rev. H-05). | RF-03 (ningún componente envía correo, 2026-12-07; dominio `.test`), RS-32. Los dos son Si da el tiempo (T21), pero la página está publicada y la web la enlaza desde T18c | US-09 ❌6 (desde la 1.2; se implementa en T21) | Si da el tiempo | Hueco: pendiente de T21, por decisión del instructor del 2026-12-05 (rev. H-05). Ver la sección 5 |
| T-104 | L2 | Elevación de privilegios, Denegación de servicio | **Quedarse con la sesión robada y echar a la víctima.** Con una sesión de `ana` (la copia de su cookie o una sesión robada antes), el atacante pulsa "Cerrar las demás". El sello de seguridad cambia, la sesión del atacante se renueva con `RefreshSignInAsync` y la de `ana`, con el sello viejo, cae en su siguiente petición; también se revocan los refresh tokens (RS-22). La sesión robada queda como la única, y `ana` tiene que volver a entrar. No pide reautenticación: RS-14 no incluye "cerrar las demás". | RF-22 (Si da el tiempo; la página existe desde T10). RS-14 no lo cubre | — (`CloseOtherSessions_KeepsTheCurrentAndRejectsTheOther` prueba la función, no el abuso) | Si da el tiempo (RF-22) | Riesgo aceptado por el instructor el 2026-12-05 (H-22): "cerrar las demás" es una acción defensiva; pedir reautenticación frenaría a la víctima justo cuando tiene que echar a un intruso, y el atacante no gana más que la sesión que ya tenía |
| T-105 | L2 | Divulgación | **Opciones de passkey por nombre de usuario.** `POST /Account/PasskeyRequestOptions?username=X` no exige sesión (sí el token antiforgery, que se obtiene de la página de inicio) y llama a `MakePasskeyRequestOptionsAsync` con el usuario que encuentra. Si la respuesta incluye `allowCredentials` con los ids de las passkeys del usuario, revela qué cuentas existen y los ids completos de sus credenciales (RS-39 los trunca en el log). Qué devuelve Identity en .NET 10 para un usuario existente y para uno que no existe: **por verificar**. | RS-60 (enumeración en el inicio de sesión, Solo documentado) | — | Solo documentado | Fuera de alcance (RS-60), decisión del instructor del 2026-12-05. El contenido de la respuesta sigue por verificar |

### 4.3 L3 · Web → servidor de identidad

| Id | Límite o almacén | STRIDE | Amenaza concreta en CryptoLab | Control (RS o RF) | Prueba | Prioridad del control | Estado |
|---|---|---|---|---|---|---|---|
| T-47 | L3 | Suplantación | Otro proceso se presenta en el endpoint de token como la web, con su `client_id` y su secreto. | RS-58 (secreto fuera de Git) | — (decisión del instructor) | Imprescindible | Control sin prueba |
| T-48 | L3 | Suplantación | Un refresh token de una sesión cerrada se usa en el servidor de identidad. | RF-21, RS-23 | US-12 ❌5 | Imprescindible | Cubierta |
| T-91 | L3 | Suplantación | La web acepta un ID token inválido: firmado por otra clave, de otro emisor, para otra audiencia, vencido o con otro `nonce`. | Lo valida el handler OIDC de Microsoft (framework; **por verificar** qué valida con la configuración del proyecto). Ningún RS lo dice | — (decisión del instructor: lo cubre el framework) | Imprescindible (RF-06) | Control sin prueba |
| T-49 | L3 | Elevación de privilegios | La web renueva con el refresh token, o con la sesión del servidor de identidad, y obtiene una sesión más larga que la de la web. | RS-19 | US-13 ❌3 | Imprescindible | Cubierta |
| T-50 | L3 | Manipulación | "Cerrar las demás" o un cambio de credenciales revoca **todos** los refresh tokens del usuario, también el de la sesión actual, o no revoca ninguno. OpenIddict 7.10.0 no tiene `sid`, y `RevokeBySubjectAsync` revoca todos los tokens del usuario (POC, comprobación 4). En el primer caso la sesión actual cae en la web en la siguiente renovación; en el segundo, las demás siguen hasta 8 horas en la web. | RS-22 (desde la versión 1.2: se revocan los refresh tokens de todas las sesiones) | US-14 punto 2, ❌5 | Imprescindible | Fuera de alcance: limitación documentada en RS-22 (la sesión actual de la web también vuelve a pasar por el servidor de identidad) |
| T-51 | L3 | Divulgación | Al fallar la renovación, la web escribe en el log el refresh token o la respuesta del servidor de identidad. | RS-39, ADR 0002 (se registra el motivo, nunca el token) | US-23 ❌4 | Imprescindible | Cubierta |
| T-52 | L3 | Elevación de privilegios | El cliente de la web está registrado con más permisos de los que usa (otros grant types, scopes de más, URIs comodín). | RS-58 (solo los grant types y scopes que usa) | — (decisión del instructor) | Imprescindible | Control sin prueba |

- **Repudio:** no aplica. Es un canal entre dos componentes propios; los eventos que importan se auditan en los extremos (RS-38, RS-51).
- **Denegación de servicio:** no aplica como amenaza. Si el servidor de identidad no responde, la renovación falla y la web cierra la sesión: falla cerrada (ADR 0002).

### 4.4 L4 · Web → API

| Id | Límite o almacén | STRIDE | Amenaza concreta en CryptoLab | Control (RS o RF) | Prueba | Prioridad del control | Estado |
|---|---|---|---|---|---|---|---|
| T-53 | L4, L10 | Suplantación | Se llama a la API con un token vencido, de otro emisor, con otra audiencia (un ID token, o un token de otro recurso), sin el scope, con la firma alterada o con `alg: none`. | RS-20 | US-18 ❌10 | Imprescindible | Cubierta |
| T-89 | L3, L4 | Elevación de privilegios | **Reautenticación con otra cuenta.** Con la cookie robada de `ana`, el atacante pide USD 2.000; la web lo manda a `/connect/authorize` con `prompt=login` y él se autentica con **su propia** cuenta de CryptoLab. Recibe un ID token con un `auth_time` reciente pero con otro `sub`. Si la web solo valida `auth_time`, o la API acepta una marca de "reautenticado" que pone la web, el *step-up* se salta. Lo mismo con una prueba de reautenticación falsificada o de otra transferencia. | RS-14 (desde la versión 1.2: la web compara el `sub` y la API verifica la prueba) | US-19 ❌10 (E2E) | Imprescindible | Cubierta |
| T-102 | L3, L4 | Elevación de privilegios | **Desbloquear un desafío viejo con la reautenticación de otra operación.** Con la sesión robada de `ana`, el atacante pide USD 2.000 a su cuenta y deja el desafío de *step-up* pendiente. Cuando `ana` se reautentica para otra transferencia suya, el atacante repite la suya: si la API solo mira que el `auth_time` sea posterior al desafío y reciente, la reautenticación de `ana` le sirve a él. Es el hueco de la revisión de T15 (bitácora, 2026-12-02). Variante: cambiar el `step_up_id` en `/connect/authorize` después de autenticarse. | RS-14, RS-18 (dynamic linking). Desde T18b, cada desafío lleva un id al azar que la web envía como `step_up_id`; el servidor de identidad lo copia al access token solo con `prompt=login` o `max_age`, y lo incluye en la marca de `prompt=login`; la API acepta la reautenticación solo para ese desafío ([`oidc-client-registration.md`](oidc-client-registration.md) §6) | `CreateTransfer_WithReauthenticationOfAnotherOperation_DoesNotUnlockTheEarlierChallenge`, `Authorize_StepUpIdChangedAfterSignIn_ShowsLoginAndDoesNotIssueCode`, `Authorize_WithStepUpId_CopiesItToTheAccessTokenOnly` (va en el access token, no en el ID token), `Authorize_NormalSignInWithStepUpId_OmitsTheClaim` (sin `prompt=login` ni `max_age` no se copia), `StepUp_WithoutChallengeId_DoesNotStartReauthentication` (T18b). US-19 ❌12 (desde la 1.2) | Imprescindible | Cubierta |
| T-54 | L4 | Elevación de privilegios | Con la sesión de `ana`, se transfiere desde una cuenta de `bruno` cambiando el id de la cuenta de origen en la petición a la web (o, en la prueba de integración, con el token de `ana` directo a la API). | RS-25 | US-18 ❌2 | Imprescindible | Cubierta |
| T-55 | L4 | Manipulación | Una petición con datos que la interfaz no deja enviar: monto 0, negativo, con 3 decimales, `1e5`, desbordado, o la misma cuenta como origen y destino. | RS-25, RS-26 | US-18 ❌3, ❌4, ❌5; US-17 ❌3 | Imprescindible | Cubierta |
| T-56 | L4 | Manipulación | Transferencias que superan el límite por operación, el diario (USD 6.000 y después tres de USD 4.000) o la ventana móvil (a las 23:59 y otra vez a las 00:01). | RS-27 | US-18 ❌6, ❌13; US-20 ❌7 | Imprescindible | Cubierta |
| T-57 | L4 | Manipulación | Carreras: 10 transferencias en paralelo contra un saldo de USD 100, contra el límite diario o contra el umbral de reautenticación. | RS-28 | US-20 ❌6, ❌7, ❌8 | Imprescindible | Cubierta |
| T-58 | L4 | Manipulación | Una petición directa para editar o borrar un movimiento. | RS-30 | US-16 ❌4 | Imprescindible | Cubierta |
| T-59 | L4 | Repudio | Una transferencia rechazada (también sobre una cuenta ajena) no deja rastro. | RS-38 | US-23 punto 1 | Imprescindible | Cubierta. Las aceptadas: T-11 |
| T-60 | L4 | Divulgación | `ana` pide el historial de una cuenta de `bruno`, y la respuesta confirma que la cuenta existe. | RS-30 (404) | US-16 ❌3 | Imprescindible | Cubierta |
| T-61 | L4 | Divulgación | Recorrer números de cuenta con la consulta del titular para armar una lista de clientes. | RS-33 | US-18 ❌8 | Imprescindible | Cubierta |
| T-62 | L4 | Suplantación | Un access token filtrado desde el servidor de la web sigue valiendo en la API hasta que vence. | RS-45 | — | Solo documentado | Fuera de alcance (RS-45; introspección fuera de alcance) |

- **Denegación de servicio:** no aplica. Las transferencias se serializan por titular (RS-28), así que un usuario solo puede frenarse a sí mismo.

### 4.5 L5 · API → servidor de identidad

| Id | Límite o almacén | STRIDE | Amenaza concreta en CryptoLab | Control (RS o RF) | Prueba | Prioridad del control | Estado |
|---|---|---|---|---|---|---|---|
| T-63 | L5 | Suplantación, Manipulación | La API toma las claves públicas de otro emisor (autoridad mal configurada), o recibe un JWKS alterado, y acepta tokens firmados por el atacante. | RS-20 (valida `iss` y firma); HTTPS en L5. La API fija `RequireHttpsMetadata = true` y el emisor (T13), así que ya no depende del valor por defecto | US-18 ❌10 (otro emisor) | Imprescindible | Cubierta |

- **Repudio:** no aplica. Es una lectura de metadatos públicos, sin acción de un usuario.
- **Divulgación:** no aplica. Solo cruzan metadatos y claves públicas.
- **Elevación de privilegios:** queda dentro de T-63: la integridad del JWKS es justamente lo que decide qué tokens acepta la API.
- **Denegación de servicio:** no aplica como amenaza. Sin las claves, la API rechaza los tokens: falla cerrada.

### 4.6 L10 · Cliente HTTP directo a la API

Las amenazas de L4 valen igual para quien llama a la API sin pasar por la web, porque la API no sabe quién la llama: T-53 (tokens inválidos), T-54 a T-58 y T-60 a T-61 (reglas de negocio con un token válido). Un atacante con una cookie robada **no** está aquí: no tiene el access token (RS-20) y entra por L1.

- **Suplantación, Manipulación, Divulgación y Elevación:** cubiertas por las filas de L4.
- **Repudio:** igual que L4 (T-59, T-11).
- **Denegación de servicio:** desde un proceso local, no aplica (TM-S2). Desde la red del aula solo si la API se publica fuera de loopback: H-09.

### 4.7 A1 y A2 · Bases SQLite

| Id | Límite o almacén | STRIDE | Amenaza concreta en CryptoLab | Control (RS o RF) | Prueba | Prioridad del control | Estado |
|---|---|---|---|---|---|---|---|
| T-64 | A1 | Divulgación | Con una copia de la base sin el archivo del pepper, el atacante prueba un diccionario contra los hashes. | RS-02, RS-03, RS-35 | US-22 ❌2 | Imprescindible | Cubierta |
| T-65 | A1 | Divulgación | Con una copia de la base, el atacante lee las semillas TOTP y genera códigos. | RS-07 | US-22 punto 1 (inspección de la base) | Imprescindible | Cubierta |
| T-66 | A1 | Divulgación | Con una copia de la base, el atacante usa los códigos de recuperación. | RS-09 | US-24 punto 4 | Imprescindible | Cubierta |
| T-93 | A1 | Divulgación | Con una copia de la base, el atacante lee las entradas de tokens de OpenIddict y encuentra refresh tokens, códigos de autorización o su contenido. | Pregunta 19 de los requisitos: sin tokens de referencia. T05 comprobó en la base que la tabla de tokens no guarda el refresh token | `AccessToken_IncludesAuthTimeAmrAndAudience_AndDatabaseOmitsRefreshToken` (T05). Ninguna historia tiene el caso | Imprescindible | Cubierta (era Hueco; rev. H-12) |
| T-67 | A1 | Manipulación | Con escritura en la base, el atacante copia el hash cifrado de `ana` a la fila de `bruno` y entra como `bruno` con la contraseña de `ana`. | RS-03 (el id del usuario es el dato asociado) | US-22 ❌3 | Imprescindible | Cubierta |
| T-68 | A1 | Manipulación | Con escritura en la base, el atacante copia la semilla cifrada de un usuario suyo a la fila de `ana` para generar sus códigos. | RS-07 (el id del usuario es el dato asociado) | US-22 ❌10 | Imprescindible | Cubierta |
| T-69 | A1, A2 | Elevación de privilegios | Con escritura en la base, el atacante agrega la clave pública de su propia passkey a la fila de `ana`, o cambia un saldo. El cifrado protege la lectura, no la escritura. | RS-61 | — | Solo documentado | Fuera de alcance (RS-61) |
| T-70 | A1, A2 | Repudio | Con acceso directo a la base, alguien edita o borra filas de la auditoría. | RS-46 | — | Solo documentado | Fuera de alcance (RS-46) |
| T-71 | A1 | Divulgación | Un respaldo de la base se filtra **junto con** el archivo `.key`. | RS-47 | — | Solo documentado | Fuera de alcance (RS-47) |

- **Suplantación:** no aplica. Cada base es un archivo local que abre solo su componente (y la herramienta).
- **Denegación de servicio:** no aplica en el laboratorio. Borrar o corromper el archivo exige la cuenta del instructor (TM-S2); RF-02 vuelve al estado inicial.

### 4.8 A3 a A6, A9 y L8 · Claves, secretos y herramienta local

| Id | Límite o almacén | STRIDE | Amenaza concreta en CryptoLab | Control (RS o RF) | Prueba | Prioridad del control | Estado |
|---|---|---|---|---|---|---|---|
| T-72 | A3 | Divulgación | Un archivo `.key` se sube a Git por error. | RS-35 (`.gitignore` excluye `*.key`) | US-22 ❌13 | Imprescindible | Cubierta |
| T-73 | A3 | Divulgación | **Otro usuario de la Mac** lee el archivo `.key`. La limitación de RS-35 es que la clave y la base comparten la cuenta del instructor (TM-S2); contra otro usuario, el control es el permiso `600`. | RS-35 (`600` en macOS y Linux; en Windows, limitación documentada) | US-22 ❌11 (macOS y Linux) | Imprescindible | Cubierta (en Windows, fuera de alcance por RS-35) |
| T-74 | A3 | Denegación de servicio, Manipulación | Falta un archivo `.key` o una versión de clave, o alguien lo reemplaza. La app genera una clave nueva en silencio y deja ilegibles las semillas y los hashes. | RS-35, RS-36 (no arranca y nunca genera una clave) | US-22 ❌6, ❌8, ❌9 | Imprescindible (RS-35); Si da el tiempo (RS-36) | Cubierta |
| T-92 | L8, A3 | Manipulación, Denegación de servicio | El comando que genera las claves **sobrescribe** un `.key` existente (todas las semillas y los hashes quedan ilegibles) o lo crea con permisos abiertos. | RS-35 (desde la versión 1.2: la herramienta no sobrescribe y crea con `600`) | US-22 ❌12 | Imprescindible | Cubierta |
| T-75 | A4 | Divulgación | El `SessionStore` se persiste en disco con los refresh tokens en claro, y una copia de ese archivo da sesiones válidas sin credenciales. | RS-19 (`SessionStore` en memoria) | — (decisión del instructor) | Imprescindible | Control sin prueba |
| T-76 | A5 | Elevación de privilegios | Con el anillo de claves de Data Protection del servidor de identidad, el atacante fabrica una cookie de Identity de `ana` con `auth_time` reciente y `amr` de passkey: entra y pasa la reautenticación sin credenciales. Que también fabrique enlaces de restablecimiento con el sello de A1, y que en macOS y Linux el anillo se guarde por defecto en el perfil del usuario y sin cifrar: **por verificar**. | RS-57 (anillo efímero: no hay claves de Data Protection en disco) | `InMemoryKeyRing_CookieRoundTripsAndDoesNotWriteKeys`, `InMemoryKeyRing_SameRepositoryAndDifferentApplicationName_DoesNotUnprotect` (T03). El instructor no pidió prueba; T03 la agregó | Imprescindible | Cubierta (era Control sin prueba; rev. H-12) |
| T-77 | A6 | Elevación de privilegios | Con la clave de firma de OpenIddict, el atacante firma access tokens de cualquier usuario y la API los acepta. | RS-58 (claves efímeras) | `EphemeralKeys_DoNotWriteCertificateFiles` (T05). El instructor no pidió prueba; T05 la agregó | Imprescindible | Cubierta (era Control sin prueba; rev. H-12) |
| T-78 | A9 | Suplantación | El secreto del cliente de la web queda en `appsettings.json` y termina en Git. | RS-58 (secreto fuera de Git) | — (decisión del instructor) | Imprescindible | Control sin prueba |

- **A3, Suplantación:** no aplica: el archivo no identifica a nadie. **Repudio:** las rotaciones quedan en la auditoría (RS-37, RS-51; no implementado en `v1.0.0`, T24). **Elevación:** queda dentro de la divulgación: quien lee la clave obtiene lo que protege (T-71).
- **A4, Suplantación y Elevación:** quedan dentro de T-75 (un ticket copiado es una sesión). **Manipulación:** alterar un ticket en memoria exige la cuenta del instructor (TM-S2). **Repudio:** no aplica. **Denegación de servicio:** un `SessionStore` en memoria que crece sin límite; no aplica en el laboratorio porque crear una sesión exige iniciar sesión.
- **A5 y A6, Suplantación, Manipulación y Divulgación:** quedan dentro de T-76 y T-77: con la clave, el atacante fabrica la credencial. **Repudio:** no aplica. **Denegación de servicio:** perder el anillo o reiniciar con claves efímeras cierra las sesiones o invalida los tokens: falla cerrada.
- **A9, Manipulación, Repudio y Denegación de servicio:** no aplican: cambiar el secreto solo impide que la web canjee códigos (falla cerrada). **Divulgación y Elevación:** dentro de T-78.
- **L8, Suplantación:** no aplica. Quien tiene una terminal en la Mac ya tiene las bases y los archivos `.key` (TM-S2). **Repudio:** cubierto; el comando del instructor queda en la auditoría (RF-19, US-11 punto 1; no implementado en `v1.0.0`, T24). **Denegación de servicio:** T-92; RF-02 borra los datos a propósito y solo lo ejecuta el operador.

### 4.9 A7 y L7 · Buzón retirado

El 2026-12-07 se quitó el buzón: ningún componente envía correo, la recuperación es con códigos y TOTP, y `up` no llama a Docker. T-79, T-80, T-81 y T-94 dejan de tener un almacén.

| Id | Límite o almacén | STRIDE | Amenaza concreta en CryptoLab | Control (RS o RF) | Prueba | Prioridad del control | Estado |
|---|---|---|---|---|---|---|---|
| T-79 | A7, L10 | Divulgación, Elevación de privilegios | Un compañero en la red del aula abría la interfaz del buzón y usaba el enlace del comando del instructor (RF-19) para tomar la cuenta de `carla`. | RNF-12 (no hay envío) | El componente y sus pruebas se eliminaron en el paso 11 | Imprescindible | Fuera de alcance |
| T-94 | A7, L10 | Manipulación | Desde esa interfaz, alguien borraba o leía los mensajes de otra persona del curso. | RNF-12 | Igual que T-79 | Imprescindible | Fuera de alcance |
| T-80 | A7 | Divulgación | Los enlaces y tokens de los correos terminan en los logs de la app. | RS-39 | US-23 ❌4. No hay correos que registrar | Imprescindible | Cubierta |
| T-81 | L7 | Divulgación | Un correo de la app sale a internet. | RNF-12 | US-21 ❌5 ya no aplica: no hay envío | Imprescindible | Fuera de alcance |

- **Suplantación, repudio y denegación de servicio:** no aplican. No hay buzón.

### 4.10 A8 · Logs, L8 · Operador y L9 · Autenticador

| Id | Límite o almacén | STRIDE | Amenaza concreta en CryptoLab | Control (RS o RF) | Prueba | Prioridad del control | Estado |
|---|---|---|---|---|---|---|---|
| T-82 | A8 | Divulgación | Una contraseña, un código, una semilla, un token o un enlace queda en el log; o una contraseña escrita en el campo del usuario aparece como "usuario". | RS-39, RS-41 | US-23 ❌4, ❌6; US-01 ❌7, ❌8 | Imprescindible | Cubierta |
| T-83 | A8 | Manipulación | Un User-Agent con saltos de línea crea líneas falsas en el log. | RS-40 | US-23 ❌5 | Imprescindible | Cubierta |
| T-84 | L8 | Divulgación | El comando del instructor fija o muestra una contraseña o una semilla. | RF-19 (no implementado en `v1.0.0`, T24) | US-11 ❌2 (pendiente, T24) | Si da el tiempo (igual que RF-19) | Fuera de alcance (hasta T24): el comando no existe en `v1.0.0` |
| T-85 | L8 | Manipulación | Una rotación se corta a la mitad y retira la versión anterior con datos cifrados todavía con ella. | RS-37 (no implementado en `v1.0.0`, T24) | US-22 ❌7 (pendiente, T24) | Si da el tiempo | Fuera de alcance (hasta T24): el comando no existe en `v1.0.0` |
| T-86 | L8 | Elevación de privilegios | El *seed* de desarrollo, con contraseñas conocidas y secretos TOTP fijos, se carga fuera del entorno de desarrollo; por ejemplo, un estudiante publica la app a partir del repositorio que recibe. | RF-01 (solo en desarrollo) | US-21 ❌6 | Imprescindible | Cubierta |
| T-87 | L9 | Suplantación | El atacante toma la cuenta de Apple de `ana` y su passkey sincronizada aparece en un dispositivo suyo. | RS-62 | — | Solo documentado | Fuera de alcance (RS-62) |
| T-88 | L9 | Manipulación | Un autenticador declara ser otro modelo con un AAGUID falso para parecer confiable. | RS-11 (sin atestación); RF-11 (el nombre es solo una sugerencia, nunca un control) | — | Imprescindible | Fuera de alcance: la atestación está en "Fuera de alcance" |

- **A8, Suplantación:** no aplica: el log no autentica a nadie; un evento falso queda dentro de T-83. **Repudio:** el log técnico no es la auditoría (RS-38); su edición directa es la misma limitación de RS-46. **Denegación de servicio:** llenar el disco con logs exige peticiones en volumen; no aplica en el laboratorio (sección 4.1). **Elevación:** no aplica: lo que da privilegios es un secreto filtrado, y eso es T-82.
- **L9, Repudio:** la firma de la passkey liga cada inicio de sesión a la credencial, y la auditoría guarda el id truncado (RS-39). **Divulgación:** no aplica: el autenticador no entrega la clave privada y el AAGUID no es secreto (POC, comprobación 6). **Denegación de servicio:** perder el autenticador no bloquea la cuenta: queda la contraseña con TOTP (RF-10). **Elevación:** UV = 0 es T-24.

### 4.11 Cierre de sesión según el ADR 0002

El ADR 0002 se aceptó el 2026-11-30. El análisis del cierre de sesión parte de él.

**Cómo funciona.**

| Evento | Qué pasa en el servidor de identidad | Qué pasa en la web | Requisito |
|---|---|---|---|
| "Cerrar sesión" (RF-21) | RP-Initiated Logout en `/connect/endsession`: se cierra la sesión de Identity en ese dispositivo y se revocan los refresh tokens de esa sesión. | La web borra el ticket del `SessionStore` y su cookie. | RF-21, RS-19 |
| Cambio de credenciales o "cerrar las demás" | `UpdateSecurityStampAsync`; las demás sesiones de Identity caen en su siguiente petición (`ValidationInterval = 0`); la actual se renueva con `RefreshSignInAsync`. Se revocan los refresh tokens de **todas** las sesiones del usuario, también los de la actual (`RevokeBySubjectAsync`), porque sin `sid` no se pueden separar (limitación de RS-22). | Todas las sesiones de la web, también la actual, caen cuando vence su access token: la renovación falla con `invalid_grant` y la web borra su cookie con `SignOutAsync`. La actual vuelve a pasar por `/connect/authorize`. | RS-22, RS-23 |
| Restablecer la contraseña, comando del instructor (el comando: no implementado en `v1.0.0`, T24) | Igual, y también se cierra la sesión actual de Identity. | Igual: todas caen al fallar la renovación. | RS-22, RS-31, RF-19 |

**Amenazas.** Están en las tablas: T-01 (cookie después del cierre), T-04 (ventana de la versión simple), T-48 (refresh token después del cierre), T-49 (sesión más larga en otra capa), T-50 (qué tokens se revocan) y T-51 (tokens en el log al fallar la renovación).

**Notas para el diseño.**

- Si en RF-21 falla la revocación (por ejemplo, el servidor de identidad no responde), la web igual borra el ticket. El refresh token solo existía en ese ticket, así que no queda a mano de nadie. La falla es cerrada.
- El cierre de sesión cambia estado: entra en H-01 (CSRF). Un cierre forzado es una molestia, no un acceso. El `returnUrl` y `post_logout_redirect_uri` entran en T-29.

**Limitación documentada: Back-Channel Logout (RS-24, Solo documentado).** OpenIddict 7.10.0 no emite logout tokens y el handler OIDC de Microsoft no los recibe (POC 0001, comprobación 4). Por eso:

- La ventana de T-04 existe: es la vida del access token menos el margen de renovación. En el perfil de demostración, menos de 1 minuto.
- Back-Channel Logout agregaría el límite **L11, servidor de identidad → web**, con amenazas propias: un logout token falsificado o de otro emisor (Suplantación), un logout token reenviado con un `jti` repetido (Manipulación), y un endpoint de la web que cualquiera puede llamar para cerrar sesiones ajenas (Denegación de servicio). Las controlarían las validaciones de Back-Channel Logout 1.0, §2.6. Hoy no se analizan, porque el límite no existe.
- US-14 punto 3 y ❌4 (logout token falso) dependen de RS-24. Con el ADR 0002 no aplican (ver "Cambios propuestos").
- Se revisa si OpenIddict 8.0 sale estable con la función antes de la implementación (ADR 0002).

### 4.12 L12 · Página de ataque → servidor de identidad

La página de ataque es una herramienta del curso, no un componente del banco: no tiene `frame-ancestors` ni antiforgery a propósito (RS-54 no la incluye). Lo que importa aquí es que no sirva para atacar algo fuera del laboratorio.

| Id | Límite o almacén | STRIDE | Amenaza concreta en CryptoLab | Control (RS o RF) | Prueba | Prioridad del control | Estado |
|---|---|---|---|---|---|---|---|
| T-103 | L12 | Suplantación | **La herramienta del curso, contra un sitio real.** El relay de la página de ataque es un phishing con proxy que funciona: pide challenges y reenvía respuestas de passkey a `AttackPage:IdentityOrigin`. Hasta S02, la configuración aceptaba cualquier URL `https`, así que un estudiante podía apuntarlo a otro sitio cambiando un valor (rev. H-10). | Ninguno de los requisitos lo dice. Desde S02, la página no arranca si `IdentityOrigin` no es exactamente `https://localhost:7101` (con o sin `/` final): ni otro host, ni otro puerto, ni `http`, ni ruta, ni usuario | `Start_WithAnotherIdentityOrigin_Fails` (siete variantes), `Start_WithTheLabIdentityOrigin_Runs` (S02) | — (herramienta) | Cubierta. Lo que queda se acepta por decisión del instructor del 2026-12-05: sigue siendo un proxy funcional contra el laboratorio, que es lo que muestra la demostración, y los intentos abiertos no tienen tope (se borran a los 5 minutos) |

- **Manipulación, Repudio y Divulgación:** no aplican al banco: el relay solo ve lo que la víctima firma en la página del atacante, y el servidor de identidad lo rechaza por el origin (T-21).
- **Denegación de servicio:** sin tope de intentos abiertos, alguien con acceso a `localhost` puede llenar la memoria del proceso de la página de ataque. No aplica en el laboratorio (sección 4.1) y no afecta a los componentes del banco.
- **Elevación de privilegios:** no aplica: el relay no tiene credenciales propias.

## 5. Coherencia de prioridades

Se buscaron controles "Si da el tiempo" o "Solo documentado" que protegen un flujo "Imprescindible".

| Control | Flujo Imprescindible que protege | Resultado |
|---|---|---|
| RS-51 (auditoría completa) | Inicio de sesión (RF-06 a RF-08), reautenticación (RF-20), transferencias aceptadas (RF-26, RF-27, RF-29), cierre de sesión (RF-21) | **Resuelto:** esos eventos pasaron a RS-38 en los requisitos 1.2 (H-03). |
| RS-17 (aviso por correo) | Agregar o eliminar una passkey (RF-10) | **Riesgo aceptado (H-14):** el control preventivo (RS-14) es Imprescindible y el aviso solo detecta. |
| Pruebas en paralelo de RS-06 y RS-14 (US-01 ❌11, US-03 ❌10, US-19 ❌11) | Inicio de sesión con TOTP y acciones con reautenticación | **Riesgo aceptado por el instructor:** las pruebas en paralelo son Si da el tiempo. El control es Imprescindible y se prueba de forma secuencial (US-01 ❌4, US-03 ❌7, US-19 ❌8). |
| RS-24 (Back-Channel Logout) | Revocación de sesiones (RS-22, RS-23) | Riesgo aceptado por el ADR 0002 (T-04). |
| RS-44 (reautenticación con TOTP no resiste el proxy) | Transferencias altas (RF-29) de un usuario sin passkey | Fuera de alcance: limitación ya aprobada (T-20). |
| RS-45 (access token filtrado) | Transferencias | Fuera de alcance: limitación ya aprobada (T-62). |
| RS-01 (política de contraseñas) | Las páginas de cambiar la contraseña y de registro, publicadas y enlazadas | **Resuelto:** RS-01 pasa a Imprescindible en los requisitos 1.4 y la aplica S04 a toda contraseña que se fije. Lo que encontró la 0.5: Se aplica al fijar una contraseña (RF-03, RF-17, RF-18), que son Si da el tiempo, pero `ChangePassword` y `Register` están publicadas. No hay configuración de la política en `src/`, así que rigen los valores por defecto de Identity (6 caracteres): US-08 ❌2 y RS-01 no se cumplen en páginas vivas. Ver H-21. |
| RS-36 (versiones de clave al iniciar) | RS-35 | Coherente. Sin rotación (RS-37, Si da el tiempo) hay una sola versión; RS-35 ya impide arrancar sin el archivo. |
| RS-34 (descripción codificada) | — | Coherente. El campo existe solo si se hace RF-31 (Si da el tiempo). |
| RS-05 (señal de contraseña comprometida) | Inicio de sesión con TOTP | Coherente. La fuerza bruta la frena RS-04, que es Imprescindible. |
| RF-14 y RF-17 (regenerar los códigos, cambiar la contraseña), Si da el tiempo | Las páginas de la plantilla están publicadas y enlazadas desde la gestión de la cuenta, y RS-14 (Imprescindible) las cubre | **Nuevo en la 0.5.** S01 les aplicó la reautenticación de T09 y el conteo de fallos, con pruebas (T-96, T-97, T-98). El flujo sigue siendo Si da el tiempo y sus controles ya están probados: ver H-21. |
| RF-03 y RS-32 (registro), Si da el tiempo | El registro de la plantilla está publicado y la web lo enlaza (T18c) | **Nuevo en la 0.5.** Pendiente de T21 por decisión del instructor del 2026-12-05 (rev. H-05): T-38 y T-101 quedan abiertos en el código hasta entonces. |
| RS-53, la parte de "origin en la conexión interactiva" | Cualquier acción que pase al modo interactivo de Blazor | **Nuevo en la 0.5.** No está implementada: los dos componentes publican `/_blazor` y ASP.NET Core 10 no compara el `Origin`. Riesgo aceptado por el instructor el 2026-12-05 (rev. H-09) mientras ninguna página use el modo interactivo; se reabre si una acción pasa al circuito. |

## 6. Huecos y decisiones del instructor

Las versiones 0.1 a 0.3 propusieron 17 huecos (H-01 a H-17). El instructor los decidió el 30 de noviembre de 2026, en dos rondas, y simplificó lo que no aporta a la clase. Las decisiones están aplicadas en los [requisitos 1.2](requirements.md) y las [historias de usuario 1.1](user-stories.md).

| Hueco | Amenazas | Decisión | Dónde quedó |
|---|---|---|---|
| H-01 · CSRF entre puertos de `localhost` | T-06, T-32 | Requisito nuevo, Imprescindible. | RS-53; US-18 ❌11 |
| H-02 · Clickjacking | T-07, T-32 | `frame-ancestors 'none'` y `X-Frame-Options`, Imprescindible. La CSP completa no se agrega. | RS-54; US-18 ❌12; "Fuera de alcance" |
| H-03 · Auditoría de los flujos de la demostración | T-11 | Los inicios de sesión exitosos, las reautenticaciones, las transferencias aceptadas y los cierres pasan a la auditoría mínima. | RS-38, RS-51; US-23 punto 1 |
| H-04 · Detalles del error | T-13 | Manejador genérico en todos los entornos, también en Development. | RS-56; US-21 ❌7 |
| H-05 · Pruebas que faltan | Varias | Se agregan a, c, e, f, g, h, j, k, l, m, n, o, q y r. b y d (en paralelo) pasan a Si da el tiempo. **No se agregan** i, p y s: las cubre el framework o no aportan a la clase. c (*replay* con la cookie de estado) es de integración; si pasa, se documenta como hallazgo. | Ver la tabla siguiente |
| H-06 · Cliente OIDC y claves de OpenIddict | T-30, T-47, T-52, T-77, T-78 | Claves efímeras; access tokens **sin cifrar** (`DisableAccessTokenEncryption`), para validarlos con el handler JWT y decodificarlos en clase. Sin pruebas propias. | RS-58; el detalle va al contrato del paso 5 |
| H-07 · Anillo de Data Protection | T-76 | Anillo **efímero**, en memoria. Sin pruebas de ruta ni de permisos. | RS-57 |
| H-08 · `SessionStore` | T-75 | En memoria. Sin la prueba de reiniciar la web. | RS-19 |
| H-09 · Puertos en loopback | T-79, T-94 | El script publica en `127.0.0.1`, sin una comprobación que se niegue a arrancar. | RNF-10 |
| H-10 · Bloqueo a propósito | T-40 | Limitación documentada. | RS-59; pregunta abierta 18 |
| H-11 · Enumeración en el inicio de sesión | T-39 | Limitación documentada. | RS-60; pregunta abierta 13 |
| H-12 · Escritura en la base | T-69 | Limitación documentada. | RS-61 |
| H-13 · Passkeys sincronizadas | T-87 | Limitación documentada. | RS-62 |
| H-14 · Aviso por correo | — | Riesgo aceptado: RS-17 sigue en Si da el tiempo. | Sección 5 |
| H-15 · `.key` en Git | T-72 | Pasó a H-05r en la versión 0.2. | US-22 ❌13 |
| H-16 · Revocar las demás sesiones y conservar la actual | T-50 | **Sin POC 0002.** Plan B: se revocan los refresh tokens de todas las sesiones y la actual de la web vuelve a pasar por el servidor de identidad, como limitación documentada. | RS-22, RF-22; US-14 puntos 1 y 2 |
| H-17 · Reautenticación del mismo usuario | T-89 | La web compara el `sub` antes de llamar a la API, y la API verifica la prueba por sí misma. Una sola prueba E2E. | RS-14; US-19 ❌10 |

### Huecos de la versión 0.5

Salen de la revisión de seguridad del paso 10 y de la observación de la revisión de S01. Ninguno está aplicado: los cambios a los requisitos y a las historias los decide el instructor (ver "Cambios propuestos").

| Hueco | Amenazas | Propuesta | Por qué |
|---|---|---|---|
| H-18 · La reautenticación de T09 no está ligada a la operación | T-100 | **Requisito modificado y una tarea de corrección.** RS-14 agrega: "la reautenticación queda ligada a la operación concreta que la pidió", como el `step_up_id` de T18b (T-102). Por ejemplo: la página que pide la reautenticación crea un id al azar; el id vuelve en un campo del formulario, no en una cookie, y se exige al pedir `/Account/PasskeyCreationOptions` y al consumir, junto con la acción. La auditoría anota la acción con la que se consumió. Casos ❌ nuevos en US-05 (P-02). Los detalles se deciden en la tarea. | Es el ataque que RS-14 quiere frenar: un phishing con proxy roba una sesión, y con ella el atacante gasta la reautenticación de la víctima. Ya se reprodujo. Ligarla a la acción y a la sesión **no alcanza**: con la copia exacta de la cookie, el atacante agrega su passkey en la misma sesión y para la misma acción. Con el id de la operación, el atacante necesita además el id que solo vio la página de `ana`. **Límite que queda:** un proxy en el camino ve todo, también ese id (RS-44, T-20). **Otra opción:** aceptar el riesgo porque necesita una sesión robada y coincidir con los 2 minutos de la víctima; no la recomiendo, porque tres páginas le muestran al atacante cuándo hay una reautenticación vigente. |
| H-19 · Superficie que ningún requisito pide | T-99 | **Requisito nuevo, Imprescindible.** "El servidor de identidad y la web solo publican las páginas y los endpoints que pide un requisito. Lo que trae una plantilla y ningún requisito pide se quita." Un caso ❌ en US-21: "Dado una página de la plantilla de Identity que ningún requisito pide, cuando se abre, entonces responde 404 y ninguna página la enlaza". | Por la regla de la diapositiva de STRIDE, la amenaza aceptada se convierte en un requisito y en una prueba. Las pruebas ya existen (S01); falta el requisito que las sostenga, para que una tarea futura no vuelva a publicar páginas de la plantilla. |
| H-20 · Pruebas que existen sin su caso ❌ en las historias, y una que falta | T-95, T-96, T-98, T-101, T-102, T-29, T-32 | **Agregar los casos a las historias** (ver "Cambios propuestos"). Para T-101 el caso es de T21; las demás pruebas ya pasan, salvo la de T-32: un POST sin token antiforgery al servidor de identidad (P-12), que hay que escribir. | El plan de pruebas cuenta los casos ❌ de las historias. Sin el caso, la prueba existe pero ningún documento aprobado la pide. T-30 y T-93 también tienen prueba sin caso; para ellas no se propone nada: el instructor decidió en la 0.4 no pedirles prueba. |
| H-21 · Flujos Si da el tiempo publicados | T-96, T-97, T-98 | **Documentarlo, y decidir sobre la política de contraseñas.** Anotar en RF-14 y RF-17, o en T23, que las páginas existen desde S01 con la reautenticación de RS-14 y el conteo de RS-04, y que T23 conserva lo que falta. Hoy la página de cambiar la contraseña acepta 6 caracteres (sección 5, RS-01): o se adelanta RS-01 a una tarea de corrección, o se acepta hasta T23 (P-11). | Así T23 no rehace lo que hizo S01 y nadie cree que esas páginas no tienen control. Subir RF-14 y RF-17 a Imprescindible no hace falta: lo Imprescindible de esos flujos (RS-14, RS-04) ya está hecho. |
| H-22 · "Cerrar las demás" sin reautenticación | T-104 | **Aceptar el riesgo, con el motivo,** o agregar "cerrar las demás sesiones" a la lista de RS-14 (P-13). Recomiendo aceptarlo: el atacante ya tiene una sesión válida, y cerrar las demás no le da más que eso; `ana` vuelve a entrar y puede cambiar sus credenciales, lo que cierra la sesión del atacante. | Si se agrega a RS-14, la víctima también tiene que reautenticarse para echar a un intruso, que es justo cuando más rápido tiene que actuar. |

**Decisiones del instructor (5 de diciembre de 2026).**

| Hueco | Decisión |
|---|---|
| H-18 | La reautenticación se liga a la sesión y a la acción (RS-14 1.4; US-05 ❌10 y ❌11). La variante con id de operación no se hace: la copia exacta de la cookie queda como limitación documentada (RS-64). Se corrige en S04. |
| H-19 | Requisito nuevo RS-63, Imprescindible; US-21 ❌8. S04 quita `/auth` y agrega la prueba de que solo responden las páginas con requisito. |
| H-20 | Casos agregados a las historias 1.2. La prueba de CSRF contra el servidor de identidad (US-05 ❌12) es de S04. |
| H-21 | RS-01 pasa a Imprescindible y S04 la aplica a toda contraseña que se fije. RF-14 y RF-17 anotan lo que ya hizo S01. |
| H-22 | Riesgo aceptado: "cerrar las demás" es una acción defensiva (T-104). P-13 no aplica. |
| T-105 | Fuera de alcance con RS-60. |

### Hallazgos de la revisión de seguridad (paso 10)

Cómo quedó cada hallazgo de [`security-review.md`](security-review.md) en este threat model.

| Hallazgo | Estado | Amenazas |
|---|---|---|
| rev. H-01 · Semilla TOTP otra vez | Cerrado en S01 | T-95, T-36 |
| rev. H-02 · Códigos sin reautenticación | Cerrado en S01 | T-96 |
| rev. H-03 · Contraseña sin reautenticación ni bloqueo | Cerrado en S01 | T-97, T-98, T-17 |
| rev. H-04 · Open redirect con un tabulador | Cerrado en S02 | T-29 |
| rev. H-05 · El registro revela correos | Pendiente de T21 (decisión del instructor) | T-38, T-101 |
| rev. H-06 · Páginas de la plantilla | Cerrado en S01 | T-99 (falta el requisito: H-19) |
| rev. H-07 · Inactividad de la web sin prueba | Cerrado en S02 | T-05 |
| rev. H-08 · "Olvidé mi contraseña" de la plantilla | Cerrado en S01 | T-27, T-99 |
| rev. H-09 · Circuito de Blazor sin `Origin` | Aceptado: ninguna acción usa el circuito | T-06, sección 5 |
| rev. H-10 · Página de ataque como proxy | Cerrado en S02 para otro servidor; lo que queda se acepta | T-103 |
| rev. H-11 · Semgrep no parsea 11 archivos C# | Limitación de la herramienta | Ninguna: no es una amenaza de la aplicación |
| rev. H-12 · Threat model atrasado | Cerrado con esta versión (S03) | T-30, T-76, T-77, T-79, T-93, T-94, T-40 |

**Windows.** RS-35 exige `600` solo en macOS y Linux. En Windows no se comprueban los permisos de los `.key`: es una limitación documentada en RS-35, y US-22 ❌11 no corre ahí.

### Dónde quedaron las pruebas de H-05

| Prueba | Amenaza | Caso | Prioridad |
|---|---|---|---|
| a. Fuerza bruta de la contraseña | T-17 | US-01 ❌9 | Imprescindible |
| b. Mismo TOTP en paralelo | T-19 | US-01 ❌11 | Si da el tiempo |
| c. *Replay* con la cookie de estado | T-23 | US-02 ❌8 (integración) | Imprescindible |
| d. Misma reautenticación en paralelo | T-44 | US-03 ❌10, US-19 ❌11 | Si da el tiempo |
| e. Saltarse `prompt=login` | T-34 | US-05 ❌8 | Imprescindible |
| f. Redirecciones a otro sitio | T-29 | US-01 ❌10, US-12 ❌6 | Imprescindible |
| g. Tokens inválidos en la API | T-53, T-63 | US-18 ❌10 | Imprescindible |
| h. *Seed* fuera de Development | T-86 | US-21 ❌6 | Imprescindible |
| i. Callback OIDC sin correlación | T-31 | No se agrega | — |
| j. Semilla copiada a otra fila | T-68 | US-22 ❌10 | Imprescindible |
| k. Sesión recién creada | T-02 | US-19 ❌9 | Imprescindible |
| l. Origin con el header coincidente | T-21 | US-02 ❌5 | Imprescindible |
| m. `auth_time` y `amr` | T-90 | US-05 ❌9 | Imprescindible |
| n. Límite diario secuencial y ventana móvil | T-56 | US-18 ❌13 | Imprescindible |
| o. Permisos del `.key` | T-73 | US-22 ❌11 (macOS y Linux) | Imprescindible |
| p. ID token inválido en la web | T-91 | No se agrega | — |
| q. La herramienta no sobrescribe | T-92 | US-22 ❌12 | Imprescindible |
| r. `*.key` ignorado por Git | T-72 | US-22 ❌13 | Imprescindible |
| s. Renovación fallida en la prueba de RS-41 | T-51 | No se agrega | — |

## 7. Resumen

| Estado | Amenazas |
|---|---|
| Cubierta | 74 (2 con la prueba en paralelo como Si da el tiempo: T-19 y T-44; T-99 sin requisito, H-19; T-103 de la herramienta del curso) |
| Control sin prueba | 8 (T-30, T-31, T-32, T-47, T-52, T-75, T-78, T-91) |
| Fuera de alcance | 18 (con T-105; desde la 0.6, T-79, T-81 y T-94 por el retiro del buzón, y T-84 y T-85 hasta T24) |
| Riesgo aceptado | 2 (T-04, por el ADR 0002; T-104, H-22) |
| Hueco | 3 (T-100: reautenticación no ligada, hasta S04; T-38 y T-101: registro de la plantilla, pendientes de T21) |
| **Total** | **105** |

**Qué cambió desde la 0.4.**

- **Amenazas nuevas (11):** T-95 a T-101, T-104 y T-105 en L2, T-102 en L3 y L4, T-103 en el límite nuevo L12.
- **De Control sin prueba a Cubierta (4):** T-76, T-77, T-79 y T-94. Las pruebas las agregaron T02, T03 y T05 sin que el threat model lo pidiera. T-30 sigue en Control sin prueba: solo la variante de PKCE `plain` tiene prueba.
- **De Cubierta a Control sin prueba (1):** T-32: en el servidor de identidad no hay prueba de CSRF.
- **De Cubierta a Hueco (1):** T-38, pendiente de T21 como T-101.
- **De Hueco a Cubierta (1):** T-93. Sin tokens de referencia, la tabla de OpenIddict no guarda el refresh token.
- **Mismo estado, con la variante nueva o la prueba nueva:** T-05 (inactividad de la web, S02), T-06 (circuito aceptado), T-17 (T-98), T-21 (relay de la página de ataque), T-27 (página quitada), T-29 (caracteres de control, S02; `/Account/Logout`), T-36 (T-95), T-40 (el bloqueo frena la passkey) y T-43 (T-96, T-97, T-100).
- **Por verificar resueltos:** T-06, T-23, T-25, T-29, T-40, T-63, T-79 y T-93, y en el inventario A1 y la auditoría. Siguen por verificar T-31 y T-91 (el handler OIDC, sin prueba por decisión del instructor) y lo de A5 sobre los enlaces de Identity. Nuevos por verificar: T-21 (Identity sin header `Origin`) y T-105 (qué devuelve `PasskeyRequestOptions`).

## Cambios aplicados y pendientes

| Documento | Cambio | Estado |
|---|---|---|
| `requirements.md` 1.2 | RF-22, RS-12, RS-14, RS-19, RS-22, RS-24, RS-35, RS-38, RS-51 y RNF-10 modificados; RS-53, RS-54 y RS-56 a RS-58 nuevos; limitaciones RS-59 a RS-62; preguntas abiertas 17 a 19; CSP completa en "Fuera de alcance". RS-55 no se usa. | Aplicado |
| `user-stories.md` 1.1 | Casos nuevos en US-01, US-02, US-03, US-05, US-12, US-18, US-19, US-21 y US-22; US-02 ❌3 y ❌5 precisados; US-14 ajustada al ADR 0002 y a RS-22; US-23 con la auditoría de RS-38; orden de US-22 corregido. | Aplicado |
| Contrato (paso 5) | Lo de RS-58 (registro del cliente, claves y `DisableAccessTokenEncryption`) y cómo se transporta la prueba de reautenticación (RS-14, RS-18, pregunta abierta 12). | Aplicado en [`oidc-client-registration.md`](oidc-client-registration.md) y [`openapi.yaml`](../openapi.yaml); el `step_up_id` de T18b, el 2026-12-03 |
| `decision-log.md` | Marcar el paso 4 como hecho, con la etiqueta que corresponda. | Aplicado por el instructor |

## Cambios propuestos (0.5)

**Aplicados el 5 de diciembre de 2026** en los requisitos 1.4 y las historias 1.2, salvo P-13, que no aplica porque el instructor aceptó H-22. Diferencias con lo propuesto: P-01 liga la reautenticación a la sesión y a la acción, no a un id de operación (RS-64 documenta lo que queda); P-02 quedó como US-05 ❌10 (otra acción) y ❌11 (otra sesión); P-12 es US-05 ❌12; P-14 va en S04 y no en el texto de RS-63.

| # | Documento | Cambio propuesto | Hueco | Amenaza |
|---|---|---|---|---|
| P-01 | `requirements.md`, RS-14 | Agregar: "La reautenticación queda ligada a la operación concreta que la pidió (un id al azar que vuelve con el formulario, como el `step_up_id` de las transferencias), y la auditoría anota la acción con la que se consumió". Necesita una tarea de corrección en `ReauthenticationGrantStore` y en las páginas que la usan. | H-18 | T-100 |
| P-02 | `user-stories.md`, US-05 | Dos casos ❌ nuevos. **Reautenticación de otra acción:** "Dado que `ana` se reautenticó para agregar una passkey, cuando la misma sesión u otra sesión suya intenta regenerar los códigos, cambiar la contraseña o eliminar una passkey con esa reautenticación, entonces se rechaza y la reautenticación sigue sin usar". **La misma acción desde la copia de la sesión:** "Dado que `ana` se reautenticó para agregar una passkey, cuando otra petición con su misma cookie, pero sin el id de la operación, intenta agregar una passkey, entonces se rechaza". | H-18 | T-100 |
| P-03 | `requirements.md`, RS nuevo (RS-63) | "El servidor de identidad y la web solo publican las páginas y los endpoints que pide un requisito. Lo que trae una plantilla y ningún requisito pide se quita." Imprescindible. | H-19 | T-99 |
| P-04 | `user-stories.md`, US-21 | Caso ❌ nuevo, **Páginas de la plantilla:** "Dado una página de la plantilla de Identity que ningún requisito pide, cuando se abre, entonces responde 404 y ninguna página la enlaza". Ya lo prueban `RemovedTemplatePage_Returns404`, `RemovedTemplateEndpoint_DoesNotRun` y `AccountPages_DoNotLinkToRemovedPages`. | H-19 | T-99 |
| P-05 | `user-stories.md`, US-24 ❌7 | Ampliar el caso (la prueba ya lo cita), **Clave activa otra vez:** "Dado que `ana` ya tiene el TOTP activo, cuando busca una página que muestre o exporte la clave, entonces ninguna la devuelve; para una clave nueva está RF-15". Ya lo prueban `EnableAuthenticator_WithActiveTotp_DoesNotShowTheSeed` y `DownloadPersonalData_DoesNotExportTheSeed`. | H-20 | T-95 |
| P-06 | `user-stories.md`, US-07 | Caso ❌ nuevo, **Regenerar sin reautenticación:** "Dado un atacante con la cookie de `ana`, cuando intenta regenerar los códigos sin reautenticarse, entonces se rechaza y los códigos no cambian". Ya lo prueba `GenerateRecoveryCodes_WithoutReauthentication_IsRejected`. | H-20 | T-96 |
| P-07 | `user-stories.md`, US-08 | Caso ❌ nuevo, **Adivinar la contraseña actual:** "Dado un atacante con la cookie de `ana` y una reautenticación vigente, que no sabe la contraseña, cuando prueba contraseñas en el campo de la contraseña actual, entonces cada fallo cuenta para el bloqueo (RS-04)". Ya lo prueba `ChangePassword_WrongCurrentPassword_CountsTowardLockout`. | H-20 | T-98 |
| P-08 | `user-stories.md`, US-19 | Caso ❌ nuevo, **Reautenticación de otra transferencia:** "Dado un desafío de *step-up* pendiente para una transferencia del atacante, cuando `ana` se reautentica para otra transferencia suya, entonces esa reautenticación no desbloquea el desafío del atacante". Ya lo prueba `CreateTransfer_WithReauthenticationOfAnotherOperation_DoesNotUnlockTheEarlierChallenge`. | H-20 | T-102 |
| P-09 | `user-stories.md`, US-09 | Caso ❌ nuevo, para T21, **Confirmar una cuenta ajena:** "Dado que alguien registró el correo de `ana`, cuando abre la página que sigue al alta, entonces no ve ningún enlace de confirmación. Ningún componente envía correo". | H-20 | T-101 |
| P-10 | `user-stories.md`, US-01 ❌10 | Precisar que vale también para `/login` de la web y para un `ReturnUrl` con caracteres de control (`/%09/sitio`). Ya lo prueba `Login_ReturnUrlWithControlCharacter_StaysOnThisHost`. | H-20 | T-29 |
| P-11 | `requirements.md`, RF-14 y RF-17 (o la tarea T23) | Anotar que las páginas existen desde S01 con la reautenticación de RS-14 y el conteo de RS-04, y que T23 conserva lo que falta. Decidir si RS-01 (política de contraseñas) se adelanta a una tarea de corrección, porque la página de cambiarla está publicada. | H-21 | T-96, T-97, T-98 |
| P-12 | `user-stories.md`, US-18 ❌11, o una historia del servidor de identidad | Caso ❌ (o ampliar ❌11): "Dado una página en otro puerto de `localhost`, cuando envía al servidor de identidad un POST que cambia estado (cambiar la contraseña, regenerar los códigos, cerrar las demás, cerrar sesión) sin el token antiforgery, entonces se rechaza". La prueba hay que escribirla. | H-20 | T-32 |
| P-13 | `requirements.md`, RS-14, solo si el instructor no acepta H-22 | Agregar "cerrar las demás sesiones" a la lista de acciones sensibles, con un caso ❌ en US-14. | H-22 | T-104 |
| P-14 | `requirements.md`, RS-63 de P-03 | Incluir `/auth` (`Components/Pages/Auth.razor`) entre lo que se quita: ningún requisito la pide. | H-19 | T-99 |

## Historial

- **0.5 · 5 de diciembre de 2026 (S03):** se actualiza con el código después de T18b, T18c, T18d, T19, S01 y S02 y con la revisión de seguridad del paso 10. Cierra rev. H-12. Cambios:
  - Inventario: la página de ataque y las páginas de la plantilla de Identity que quedan (TM-S6). A1, A2, A4, A9 y la auditoría con lo que decidió el diseño.
  - Límite nuevo: L12, página de ataque → servidor de identidad.
  - Amenazas nuevas: T-95 a T-105. T-100 es la observación de la revisión de S01 (la reautenticación no está ligada a la acción), comprobada con dos reproducciones: tampoco está ligada a la sesión.
  - Estados: T-76, T-77, T-79 y T-94 pasan a Cubierta; T-93 deja de ser Hueco; T-32 pasa a Control sin prueba en el servidor de identidad; T-38 pasa a Hueco hasta T21. Por verificar resueltos en T-06, T-23, T-25, T-29, T-40, T-63, T-79 y T-93.
  - Sección 5 con tres filas nuevas y RS-01 actualizada; huecos H-18 a H-22 y "Cambios propuestos" P-01 a P-14, sin aplicar.
  - Decisiones del instructor al aprobar S03: H-18 con sesión y acción (RS-14 1.4, limitación RS-64), H-19 con RS-63, H-20 con los casos nuevos, H-21 con RS-01 Imprescindible, H-22 aceptado, T-105 fuera de alcance. Requisitos 1.4 e historias 1.2 aplicados; las correcciones son S04.
  - Revisión del subagente `threat-model-reviewer` sobre el primer borrador: 21 hallazgos (1 alto, 11 medios y 9 bajos), todos incorporados. El alto: ligar la reautenticación a la acción y a la sesión no frena al atacante con la copia de la cookie en la misma acción; H-18 propone ligarla a la operación.
- **0.4 · 30 de noviembre de 2026:** el instructor simplifica y aprueba. H-07: anillo efímero. RS-58: access tokens sin cifrar. H-16: sin POC 0002; se aplica el plan B en RS-22. Windows sin comprobación de permisos. Sin CSP completa. RNF-10 sin comprobación en el script. No se agregan H-05i, H-05p, H-05s ni la prueba de reiniciar la web. H-05b y H-05d pasan a Si da el tiempo. H-17 con una sola prueba E2E. Estado nuevo "Control sin prueba". Requisitos 1.2 e historias 1.1 aplicados.
- **0.3 · 30 de noviembre de 2026:** decisiones del instructor sobre la sección 6. H-04 se fuerza también en Development. H-06 aprobado con claves efímeras y el cifrado del access token por verificar. H-07 compara la ruta fija con un anillo efímero; decide el instructor. Se define el comportamiento en Windows para H-07, H-05o y H-05q. H-16 pasa a una mini-POC (0002), junto con H-05c, con un plan B acordado. H-17 agrega la comparación del `sub` en la web.
- **0.2 · 30 de noviembre de 2026:** incorpora la revisión del subagente `threat-model-reviewer` (26 hallazgos: 1 alta, 14 medias, 11 bajas). Cambios:
  - Amenazas nuevas: T-89 (reautenticación con otra cuenta, H-17), T-90 (`auth_time` y `amr`), T-91 (ID token inválido en la web), T-92 (la herramienta sobrescribe un `.key`), T-93 (tabla de tokens de OpenIddict) y T-94 (manipulación del buzón, retirado el 2026-12-07).
  - Límite nuevo: L10, cliente directo a la API. El buzón que también citaba L10 se retiró el 2026-12-07. El límite hipotético de Back-Channel Logout pasa a L11.
  - Estados corregidos: T-02, T-21, T-56 y T-73 pasan a Hueco de prueba; T-50 pasa a Hueco (H-16); T-72 y H-15 pasan a H-05r.
  - Pruebas: regla única para contar un criterio como prueba; T-24 cita la prueba de integración de RS-10; T-34 corrige la razón.
  - Afirmaciones sobre el framework sin fuente marcadas como por verificar.
  - Líneas de STRIDE que faltaban en A3 a A9, A8, L5, L8 y L9.
  - H-09 se justifica por los componentes, no solo por el buzón. H-08 pasa de supuesto a decisión.
- **0.1 · 30 de noviembre de 2026:** primer borrador.
