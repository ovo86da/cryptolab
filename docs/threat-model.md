# Threat model de CryptoLab

- **Versión:** 0.3 · 30 de noviembre de 2026
- **Estado:** revisado por el subagente `threat-model-reviewer` (ver "Historial"). El instructor aprobó las decisiones de la sección 6 el 2026-11-30, con dos pendientes: la ubicación del anillo de Data Protection (H-07) y la revocación de las demás sesiones (H-16, POC 0002). Los requisitos y las historias todavía no se cambiaron.
- **Método:** STRIDE por límite de confianza y por almacén, según la skill `threat-model` (`.claude/skills/threat-model/SKILL.md`).
- **Fuentes:** [requisitos 1.1](requirements.md), [historias de usuario 1.0](user-stories.md), [ADR 0001](adr/0001-web-and-api-architecture.md), [ADR 0002](adr/0002-logout-propagation.md) (aceptado el 2026-11-30), [POC 0001](poc/0001-passkeys-openiddict.md), [bitácora](decision-log.md) y [plan maestro](../CRYPTOLAB-MASTER-PLAN.md) §6, §9 y §12.
- **Casos de abuso:** [`abuse-cases.md`](abuse-cases.md).

Este documento cubre la aplicación: el servidor de identidad, la web (BFF), la API, sus almacenes y la herramienta local. Los riesgos de los agentes de IA, del MCP y de los hooks van en `docs/agent-security.md`.

## Cómo leer este documento

- **T-nn:** una amenaza. **H-nn:** un hueco que necesita una decisión del instructor (sección 6). **AC-nn:** un caso de abuso.
- **Control:** el requisito que ya cubre la amenaza. Cuando lo hace el framework y ningún requisito lo dice, se indica con su fuente o como **por verificar**.
- **Prueba:** la historia y el criterio que la verifican. Un criterio verificable cuenta aunque no sea un caso ❌, siempre que verifique **ese** control. Si no hay ninguno, la celda queda vacía (—) y eso es un hueco.
- **Prioridad del control:** la del requisito, con los niveles de `requirements.md`.
- **Estado:**
  - **Cubierta:** tiene control y prueba.
  - **Hueco:** falta el control o la prueba.
  - **Riesgo aceptado:** el instructor decidió no cubrirla, con su motivo.
  - **Fuera de alcance:** ya está en "Fuera de alcance" o en las limitaciones documentadas.
- **Por verificar:** una afirmación sobre Identity, OpenIddict, Blazor, Docker o el navegador que no está en los documentos del proyecto ni se comprobó en la POC.

## Supuestos del threat model

| Id | Supuesto |
|---|---|
| TM-S1 | El aula es una red compartida. Se considera un atacante en la misma red, porque la demostración y los ensayos corren en la Mac del instructor conectada a ella. |
| TM-S2 | Quien tiene una sesión en la cuenta de macOS del instructor (malware o acceso físico) tiene todo: las bases, los archivos `.key` y los anillos de claves. Se analiza en cambio la **copia de solo lectura** de un almacén (un respaldo o un archivo robado), como en RS-47, y a **otro usuario** de la misma Mac. |
| TM-S3 | La escritura directa en una base se analiza para mostrar qué protege el dato asociado de AES-GCM. Que la escritura sea un compromiso total queda como limitación (H-12). |
| TM-S4 | Lo que el framework ya hace y ningún requisito exige (por ejemplo, el handler OIDC valida el ID token) se marca con su fuente o como por verificar, y se le pide una prueba en H-05. |
| TM-S5 | Los detalles del registro de clientes OIDC (redirect URIs, métodos PKCE, permisos del cliente, secreto) y cómo la API verifica la reautenticación se cierran en el contrato del paso 5. Aquí se registran como amenazas y van a H-06 y H-17. |

## 1. Inventario

Coincide con el ADR 0001 y el ADR 0002. Además de lo que nombra la skill, hay almacenes que los requisitos implican pero no ubican (marcados con ⚠).

### Actores

| Actor | Qué tiene | Notas |
|---|---|---|
| Cliente legítimo | Su contraseña, su app TOTP, sus passkeys y sus códigos de recuperación. | `ana`, `bruno`, `carla` y `dora` (RF-01). |
| Atacante externo | Una página web propia, que en el laboratorio se sirve en otro puerto de `localhost` o en `127.0.0.1` (demostraciones de RS-12), y sus propios clientes HTTP. Puede montar un phishing con proxy. Puede tener una cuenta propia en CryptoLab. | Por RS-43, una página en otro puerto de `localhost` es *same-site* con los tres componentes. |
| Atacante en la red del aula | Acceso de red a la Mac del instructor (TM-S1). | Solo llega a los puertos publicados en una interfaz que no sea loopback. |
| Atacante con una sesión robada | La cookie de la web o la del servidor de identidad de la víctima, recién creada o vieja. No tiene el access token: con el BFF, el navegador nunca lo recibe (RS-20). | El phishing con proxy roba sesiones recién creadas (RS-14). |
| Atacante con una copia de un almacén | Un respaldo o una copia de una base SQLite, sin los archivos `.key` (RS-47). | |
| Otro usuario o proceso local de la Mac | Una cuenta de macOS distinta de la del instructor, o un proceso que corre en la Mac. | Lo frenan los permisos de archivo (RS-35) y que los puertos solo escuchen en loopback, que no separa procesos locales. |
| Operador (instructor) | Terminal en la Mac: la herramienta local, las bases y los archivos `.key`. | No hay rol de administrador en la app (RF-10). |

### Componentes

| Componente | Qué hace | Fuente |
|---|---|---|
| Navegador | Safari o Chrome en macOS (RNF-02). Solo recibe cookies, nunca tokens (RS-20). | ADR 0001 |
| Web, `CryptoLab.Web` | Blazor Web App como BFF y cliente OIDC confidencial: flujo de código con PKCE, tokens en el servidor, `CookieOidcRefresher` ajustado. | ADR 0001, ADR 0002 |
| Servidor de identidad, `CryptoLab.Identity` | OpenIddict 7.10.0 con ASP.NET Core Identity: inicio de sesión con passkey o con contraseña y TOTP, reautenticación, gestión de credenciales, emisión y revocación de tokens. | ADR 0001, POC 0001 |
| API, `CryptoLab.Api` | Cuentas y transferencias. Valida el JWT y todas las reglas de negocio (RS-25). | ADR 0001 |
| Herramienta local | Generación de los archivos `.key` (la app nunca los genera, RS-35), rotación de claves (RS-37), comando del instructor (RF-19) y vuelta al estado inicial (RF-02). Que la generación sea un comando de esta herramienta es un supuesto: los requisitos solo prohíben que la genere la app. | Requisitos |

### Almacenes

| Id | Almacén | Qué guarda | Fuente |
|---|---|---|---|
| A1 | SQLite del servidor de identidad | Usuarios, hashes cifrados con el pepper, semillas TOTP cifradas, hashes de los códigos de recuperación, claves públicas de las passkeys, entradas de tokens y autorizaciones de OpenIddict (qué guardan exactamente: **por verificar**). | S-1, RS-03, RS-07, RS-09 |
| A2 | SQLite de la API | Cuentas, movimientos, claves de idempotencia, filas de bloqueo. | S-1, RS-28, RS-29 |
| — | Auditoría (RS-38) | Es "una tabla"; si va en A1, en A2 o en las dos está **pendiente del diseño** (ver "Cambios propuestos"). | RS-38 |
| A3 | Archivos `.key` | Clave maestra (semilla TOTP) y clave del pepper, en dos archivos. | RS-35 |
| A4 ⚠ | `SessionStore` de la web | Un ticket por sesión con el usuario, el identificador de sesión y los tokens (access, refresh e ID). **No está decidido si vive en memoria o en disco.** | RS-19, ADR 0002 |
| A5 ⚠ | Anillos de claves de Data Protection | Las claves que protegen la cookie del servidor de identidad, la de la web, los tokens antiforgery y la marca de `prompt=login` de la POC; según la documentación de ASP.NET Core, también los enlaces de confirmación y restablecimiento de Identity (**por verificar** para .NET 10). **Ningún requisito dice dónde están.** | POC 0001 (comprobación 2) |
| A6 ⚠ | Claves de firma y cifrado de OpenIddict | Firman los ID tokens y los access tokens. La POC usó claves efímeras. **No está decidido qué se usa en la app.** | POC 0001 (entorno) |
| A7 | Mailpit | Todos los correos: confirmación, restablecimiento, avisos y el enlace del comando del instructor. | RNF-12, RF-19 |
| A8 | Logs técnicos | Lo que escribe cada componente. | RS-39, RS-40 |
| A9 ⚠ | Secreto del cliente OIDC de la web | El secreto con el que la web se presenta en el endpoint de token. **No está decidido dónde se guarda.** | ADR 0001 (cliente confidencial), POC 0001 |

### Externos

| Externo | Notas |
|---|---|
| Autenticador | Touch ID con iCloud Keychain en la demostración (RNF-04). El autenticador virtual de Chrome en las pruebas (RNF-06). Las passkeys sincronizadas dependen de la cuenta de Apple o de Google (H-13). |

## 2. Diagrama de flujo de datos

Todo corre en la misma Mac. Las zonas son procesos y contenedores distintos, no máquinas. Por eso los archivos `.key` y las bases comparten disco (RS-35) y los tres componentes comparten el sitio `localhost` (RS-43).

```mermaid
flowchart LR
  subgraph Z0["Z0 · Fuera de la confianza"]
    ATK["Página de ataque<br/>(otro puerto de localhost o 127.0.0.1)"]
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

  subgraph Z5["Z5 · Mailpit (Docker)"]
    MP["Mailpit<br/>SMTP e interfaz web"]
  end

  subgraph Z6["Z6 · Operador"]
    OP["Instructor"]
    TOOL["Herramienta local<br/>generación y rotación de claves,<br/>RF-19, RF-02"]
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
  IDP -->|"L7 · SMTP"| MP
  TOOL -->|"L7 · SMTP"| MP
  BR -->|"L7 · interfaz de Mailpit"| MP
  OP -->|"L8 · terminal"| TOOL
  TOOL -->|"L8"| IDB
  TOOL -->|"L8 · crea y rota"| KEY
  TOOL -->|"L8"| ADB
  ATK -.->|"la víctima abre la página"| BR
  CLI -.->|"L10 · directo, sin pasar por la web"| API
  CLI -.->|"L10 · si un puerto no está en 127.0.0.1"| MP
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
| L7 | Servidor de identidad y herramienta → Mailpit; navegador → interfaz de Mailpit | Correos con enlaces de confirmación, restablecimiento y del comando del instructor; avisos. | SMTP local sin cifrar; interfaz HTTP de Mailpit sin autenticación. Mailpit corre en Docker (RNF-10). |
| L8 | Operador → herramienta local → almacenes | Comandos de generación y rotación de claves (crean y reescriben A3), RF-19 y RF-02 (escriben en A1 y A2). | Terminal de la Mac. |
| L9 | Navegador ↔ autenticador | Challenge, RP ID, verificación del usuario y firma. | API WebAuthn del navegador y del sistema operativo. |
| L10 | Cliente HTTP cualquiera → API y Mailpit | Peticiones que no pasan por la web: un proceso local, una prueba de integración o, si un puerto está publicado fuera de loopback, un equipo del aula. | Lo que exija cada servicio: la API exige un access token (RS-20); la interfaz de Mailpit no exige nada. |

**Límite que no existe por ahora.** Con el ADR 0002 no hay flujo servidor de identidad → web. Back-Channel Logout lo agregaría (sección 4.11).

## 4. STRIDE por límite y almacén

Nombres de las categorías: **Suplantación** (autenticación), **Manipulación** (integridad), **Repudio** (no repudio), **Divulgación** (confidencialidad), **Denegación de servicio** (disponibilidad) y **Elevación de privilegios** (autorización).

### 4.1 L1 · Navegador → web

| Id | Límite o almacén | STRIDE | Amenaza concreta en CryptoLab | Control (RS o RF) | Prueba | Prioridad del control | Estado |
|---|---|---|---|---|---|---|---|
| T-01 | L1 | Suplantación | El atacante copió la cookie de la web de `ana` y la usa después de que ella cerró sesión. | RF-21, RS-19 (el ticket se borra del servidor) | US-12 ❌4 | Imprescindible | Cubierta |
| T-02 | L1 | Suplantación | Con la cookie de `ana` **recién creada** (phishing con proxy), el atacante pide a través de la web USD 2.000 a una cuenta suya. El `auth_time` del inicio de sesión es reciente, y un *step-up* basado solo en `max_age` lo dejaría pasar. | RF-29, RS-14 ("el inicio de sesión no cuenta"), RS-18 | US-19 ❌5 no fija que la sesión sea recién creada | Imprescindible | Hueco de prueba (H-05k) |
| T-03 | L1 | Suplantación | Con la cookie vigente, el atacante transfiere montos bajo el umbral, hasta USD 1.000 acumulados en 24 horas. | RF-29 (umbral acumulado) | US-19 ❌7 (partir el monto) | Imprescindible | Fuera de alcance: lo que faltaría son los beneficiarios registrados ("Fuera de alcance") |
| T-04 | L1 | Suplantación | `ana` elimina una passkey o cierra las demás sesiones, pero la sesión robada sigue viva en la web hasta que vence su access token, y en ese tiempo transfiere bajo el umbral. | RS-22, RS-23 ([ADR 0002](adr/0002-logout-propagation.md)) | US-14 ❌5, US-04 punto 4 | Imprescindible | Riesgo aceptado por el ADR 0002. Ventana = vida del access token menos el margen de renovación (1 minuto en el perfil de demostración; el valor normal es la pregunta abierta 7). Se cerraría con RS-24 (Solo documentado). Ver 4.11 |
| T-05 | L1 | Suplantación | Una sesión olvidada en un equipo compartido sigue abierta horas después. | RS-19 (15 min de inactividad, 8 h de máximo) | US-13 puntos 1 y 2, ❌3 | Imprescindible | Cubierta |
| T-06 | L1 | Manipulación | **CSRF entre puertos.** La página de ataque, servida en otro puerto de `localhost`, envía un POST de transferencia de USD 50 a `bruno` (o un cierre de sesión) a la web. El navegador agrega la cookie de `ana`, porque la página es *same-site* (RS-43) y SameSite no la frena. Si la web usa componentes interactivos, la variante es abrir el WebSocket del circuito desde la página de ataque. | Ninguno explícito. Que Blazor valide el token antiforgery en los formularios SSR con `UseAntiforgery`, en los endpoints propios y en la conexión interactiva: **por verificar** | — | — | Hueco (H-01) |
| T-07 | L1 | Manipulación | **Clickjacking.** La página de ataque carga la confirmación de la transferencia en un `iframe` transparente y hace que `ana` pulse "Confirmar". | Ninguno | — | — | Hueco (H-02) |
| T-08 | L1 | Manipulación | Un XSS o una extensión en el navegador de `ana` cambia la cuenta de destino o el monto después de que ella se reautenticó. | RS-18 | US-19 ❌6 | Imprescindible | Cubierta |
| T-09 | L1 | Manipulación | Un doble clic, un reintento o la misma clave de idempotencia con otro monto mueven el dinero dos veces. | RF-28, RS-29 | US-20 ❌3, ❌4, ❌5 | Imprescindible | Cubierta |
| T-10 | L1 | Elevación de privilegios | XSS almacenado en la descripción de una transferencia: el script corre en la sesión de `bruno` cuando ve su historial y hace peticiones con su cookie. | RS-34 | US-18 ❌9 | Si da el tiempo (igual que RF-31, que crea el campo) | Cubierta |
| T-11 | L1 | Repudio | `ana` niega haber hecho una transferencia aceptada de USD 2.000 con reautenticación. Hay un movimiento (RS-30), pero la auditoría mínima solo guarda las transferencias **rechazadas**; las aceptadas, la reautenticación y el inicio de sesión exitoso solo están en RS-51. | RS-30, RS-51 | US-23 punto 2 | Si da el tiempo, sobre un flujo Imprescindible | Hueco por coherencia de prioridades (H-03) |
| T-12 | L1 | Divulgación | Un XSS o una extensión del navegador lee tokens de la página o del almacenamiento del navegador. | RS-20, RS-21 (BFF: el navegador nunca tiene tokens) | US-12 punto 3 (revisa lo que recibe el navegador) | Imprescindible | Cubierta |
| T-13 | L1 | Divulgación | Un error muestra al usuario una página con la traza, rutas y consultas SQL. La demostración corre en el entorno de desarrollo, donde ASP.NET Core muestra por defecto la página de excepción del desarrollador. | Ninguno. RS-35 y RS-36 solo cubren el arranque | — | — | Hueco (H-04) |
| T-14 | L1 | Elevación de privilegios | La web reenvía a la API cualquier petición del navegador (proxy genérico), así que el navegador elige la operación y la web pone el token. | RS-25 y RS-30: la API valida todo igual. Nota de diseño: la web expone solo las operaciones definidas | US-18 ❌2, ❌3 | Imprescindible | Cubierta |

- **Denegación de servicio:** no aplica en el laboratorio. Los componentes escuchan en `localhost` y hay un solo usuario. Con H-09, nada se publica en la red del aula.

### 4.2 L2 · Navegador → servidor de identidad

| Id | Límite o almacén | STRIDE | Amenaza concreta en CryptoLab | Control (RS o RF) | Prueba | Prioridad del control | Estado |
|---|---|---|---|---|---|---|---|
| T-15 | L2 | Suplantación | El atacante conoce la contraseña de `ana` e intenta entrar sin el TOTP, o abriendo directo una página protegida. | RF-07 | US-01 ❌3 | Imprescindible | Cubierta |
| T-16 | L2 | Suplantación | Fuerza bruta de códigos TOTP después de acertar la contraseña de `carla`. | RS-04 | US-01 ❌6 | Imprescindible | Cubierta |
| T-17 | L2 | Suplantación | Fuerza bruta o relleno de credenciales sobre la contraseña. | RS-04 (`lockoutOnFailure: true`) y RF-07 (siempre hace falta el TOTP) | — (US-01 ❌6 prueba el TOTP; US-05 ❌7, la reautenticación) | Imprescindible | Hueco de prueba (H-05a) |
| T-18 | L2 | Suplantación | Un phishing con proxy captura un código TOTP de `ana` y lo usa después de ella, dentro de los mismos 30 s. | RS-06 | US-01 ❌4 | Imprescindible | Cubierta |
| T-19 | L2 | Suplantación | El proxy envía el mismo código TOTP **en paralelo** con la víctima, buscando que el control de un solo uso lea antes de escribir. | RS-06 | — (US-01 ❌4 es secuencial) | Imprescindible | Hueco de prueba (H-05b) |
| T-20 | L2 | Suplantación | Un phishing con proxy retransmite en tiempo real la contraseña y el TOTP, o la reautenticación con contraseña y TOTP. | RS-44 (solo la passkey resiste); RS-06 y RS-14 limitan el daño | — | Solo documentado | Fuera de alcance (RS-44) |
| T-21 | L2 | Suplantación | **Relay del challenge.** El atacante pide con su propio cliente las opciones de passkey al servidor de identidad (challenge y cookie de estado), hace que `ana` firme ese challenge en su página de otro puerto de `localhost` (RP ID `localhost` válido ahí) y envía la respuesta con un cliente que pone `Origin` igual al de su página. Con la configuración por defecto de Identity, el origin de la respuesta se compara con el header `Origin` de la petición y **se acepta** (POC, sorpresa S2). | RS-12 (`ValidateOrigin` con lista fija) | US-02 ❌5 no exige que el header coincida, así que también pasaría con la configuración por defecto. RS-12 pide la prueba de integración con el header coincidente, pero ninguna historia la tiene | Imprescindible | Hueco de prueba (H-05l) |
| T-22 | L2 | Suplantación | La página de ataque en `https://127.0.0.1:<puerto>` pide la passkey. | RS-12 (el RP ID no puede ser una IP) | US-02 ❌6 | Imprescindible | Cubierta |
| T-23 | L2 | Suplantación | Se reenvía una respuesta de passkey ya usada (*replay*). Según la POC (prueba 3b), Identity guarda el challenge en una cookie. Si se reenvía también esa cookie, el rechazo depende de cómo Identity consume el challenge, no de que el navegador la haya borrado (**por verificar**). Por TLS, quien puede hacerlo es una extensión maliciosa o una prueba de integración, no un proxy. | RS-12 (cada challenge una sola vez) | US-02 ❌4, sin reenviar la cookie de estado | Imprescindible | Hueco de prueba (H-05c, se corre en la POC 0002) |
| T-24 | L2 | Suplantación | Un autenticador sin verificación de usuario (UV = 0) responde al challenge. | RS-10 | Prueba de integración que exige RS-10 (respuesta construida con UV = 0). US-02 ❌3, tal como está escrito, solo puede mostrar el bloqueo del navegador (POC, S8) | Imprescindible | Cubierta. Ver "Cambios propuestos" (US-02 ❌3) |
| T-25 | L2 | Suplantación | Una respuesta de passkey con la firma alterada. | Identity verifica la firma con la clave pública guardada (WebAuthn nivel 3, §7.2; **por verificar**: la POC no lo probó). Ningún RS lo dice explícito | US-02 ❌7 | Imprescindible (por el flujo) | Cubierta, si US-02 ❌7 pasa. Ver "Cambios propuestos" (RS-12) |
| T-26 | L2 | Suplantación | Alguien que vio un código TOTP o un código de recuperación de `ana` se reautentica solo con él. | RF-20, RS-15 | US-05 ❌5, US-07 ❌7 | Imprescindible | Cubierta |
| T-27 | L2 | Suplantación | El atacante controla el buzón de `ana` y restablece la contraseña solo con el enlace. | RF-18, RS-31 | US-10 ❌4, ❌5, ❌6 | Si da el tiempo (igual que el flujo) | Cubierta |
| T-28 | L2 | Suplantación | Una cuenta como la de `dora` (contraseña sin TOTP): quien conoce la contraseña asocia su propio TOTP. | RS-52 | — | Solo documentado | Fuera de alcance (RS-52) |
| T-29 | L2 | Suplantación | **Open redirect.** El atacante envía un enlace al servidor de identidad real con `ReturnUrl=https://sitio-falso`; después del inicio de sesión, `ana` termina en el sitio falso, que le pide "otra vez" el TOTP. Las mismas variantes: el `returnUrl` de los endpoints de inicio y cierre de sesión de la web, y `post_logout_redirect_uri` en `/connect/endsession`. | Que la plantilla de Identity solo redirija a rutas locales, y que OpenIddict solo acepte URIs de cierre registradas: **por verificar**. RF-09 obliga a tocar esa URL en `LoginWith2fa` | — | Imprescindible (RF-06, RF-21) | Hueco de prueba (H-05f) |
| T-30 | L2 | Suplantación | Se roba o se inyecta un código de autorización: el atacante cambia `redirect_uri`, o fuerza PKCE `plain`, que el discovery de OpenIddict anuncia (POC, sorpresa S11). | RS-20 (PKCE). Que OpenIddict compare `redirect_uri` exacta con la del cliente registrado: **por verificar**. Limitar a `S256`: pendiente (S11) | — | Imprescindible | Hueco (H-06) |
| T-31 | L2 | Suplantación | **CSRF de inicio de sesión.** El atacante hace que el navegador de `ana` termine en `/signin-oidc` con un código del atacante, y `ana` opera en la cuenta del atacante sin darse cuenta. | El handler OIDC usa cookies de correlación y de nonce (POC, comprobación 3); que con ellas, `state` y PKCE rechace el callback: **por verificar**. Ningún RS lo dice | — | Imprescindible (RF-06) | Hueco de prueba (H-05i) |
| T-32 | L2 | Manipulación | CSRF o clickjacking contra las páginas de gestión de la cuenta en el servidor de identidad (renombrar o eliminar una passkey, cerrar sesión), desde la página de ataque *same-site*. | RS-14 frena lo sensible (agregar o eliminar exige reautenticación). La plantilla usa una cookie antiforgery (`__Host-poc-idp-af` en la POC) y la POC dice que el token antiforgery frena el envío desde otro origin (§3); que cubra todas las páginas: **por verificar** | — | — | Hueco (H-01, H-02) |
| T-33 | L2 | Manipulación | `dora` intenta saltarse la activación del TOTP abriendo directo una página, o volviendo a la web. | RF-12 | US-24 ❌5, ❌6 | Imprescindible | Cubierta |
| T-34 | L2 | Manipulación | La web pide `prompt=login`, pero el atacante vuelve directo a `/connect/authorize` sin autenticarse, o manipula la marca de la hora del desafío para recibir un código con un `auth_time` viejo. | RS-14 (verificación estricta con marca protegida, POC 2) | — (US-05 punto 4 prueba la validación de `auth_time` en la **web**, no el endpoint `/connect/authorize`; la POC lo probó, pero su código es desechable) | Imprescindible | Hueco de prueba (H-05e) |
| T-35 | L2 | Repudio | `ana` niega haber agregado una passkey o cambiado su contraseña. | RS-16, RS-38 | US-23 punto 1 y ❌3 | Imprescindible | Cubierta |
| T-36 | L2 | Divulgación | La clave TOTP o la URI `otpauth://` quedan en la caché del navegador, en un log o en una URL. | RS-08, RS-39 | US-24 ❌7, US-06 ❌6 | Imprescindible | Cubierta |
| T-37 | L2 | Divulgación | Los códigos de recuperación se muestran otra vez al recargar. | RF-12 | US-24 ❌8 | Imprescindible | Cubierta |
| T-38 | L2 | Divulgación | El registro y "Olvidé mi contraseña" revelan qué correos tienen cuenta. | RS-31, RS-32 | US-09 ❌3, US-10 ❌3 | Si da el tiempo (igual que los flujos) | Cubierta. El tiempo de respuesta es la pregunta abierta 13 |
| T-39 | L2 | Divulgación | El inicio de sesión revela qué correos existen: el mensaje de bloqueo solo aparecería en cuentas reales, y con un usuario que no existe Identity no calcularía PBKDF2, así que respondería más rápido (los dos, **por verificar**). | Ninguno | — | — | Hueco (H-11) |
| T-40 | L2 | Denegación de servicio | Quien conoce el correo de `ana` escribe contraseñas incorrectas hasta bloquearla, una y otra vez. Es el costo de RS-04. Si el bloqueo de Identity también frena el inicio de sesión con passkey: **por verificar**. | Ninguno | — | — | Hueco (H-10) |
| T-41 | L2 | Denegación de servicio | Alguien llena la base de passkeys de un usuario. | RS-13 (máximo 10) | US-03 ❌8 | Imprescindible | Cubierta |
| T-42 | L2 | Elevación de privilegios | Desactivar el TOTP para dejar un camino solo con contraseña. | RF-16 | US-06 ❌5 | Imprescindible | Cubierta |
| T-43 | L2 | Elevación de privilegios | Con la sesión de `ana` recién robada, el atacante agrega su propia passkey sin reautenticarse, o con una reautenticación vencida o ya usada. | RS-14 | US-03 ❌5, ❌6, ❌7 | Imprescindible | Cubierta |
| T-44 | L2 | Elevación de privilegios | La misma reautenticación usada **en paralelo** para dos acciones (dos passkeys, o dos transferencias altas). | RS-14 (sirve para una sola acción) | — (US-03 ❌7 y US-19 ❌8 son secuenciales) | Imprescindible | Hueco de prueba (H-05d) |
| T-45 | L2 | Elevación de privilegios | `ana` elimina una passkey de `bruno` cambiando el id en la petición. | RF-10 | US-04 ❌5 | Imprescindible | Cubierta |
| T-46 | L2 | Elevación de privilegios | XSS con el nombre de una passkey en la lista. | RS-13 | US-03 ❌9 | Imprescindible | Cubierta |
| T-90 | L2 | Elevación de privilegios | **`auth_time` que avanza solo.** Con `ValidationInterval = 0`, `SecurityStampValidator` crea un principal nuevo en cada petición, pierde `amr` y reinicia `IssuedUtc` (POC, sorpresas S1 y S3). Si `auth_time` se perdiera o saliera de `IssuedUtc`, una sesión robada parecería "recién autenticada" en cada petición y pasaría `max_age`. Si `amr` queda en `pwd`, la auditoría y la web registran mal el método. | RS-14 (`auth_time` como claim, no de `IssuedUtc`), RS-22 (`OnRefreshingPrincipal` conserva `amr` y `auth_time`) | — (US-02 punto 2 pide que la web sepa el método, sin fijar el valor ni la persistencia) | Imprescindible | Hueco de prueba (H-05m) |

### 4.3 L3 · Web → servidor de identidad

| Id | Límite o almacén | STRIDE | Amenaza concreta en CryptoLab | Control (RS o RF) | Prueba | Prioridad del control | Estado |
|---|---|---|---|---|---|---|---|
| T-47 | L3 | Suplantación | Otro proceso se presenta en el endpoint de token como la web, con su `client_id` y su secreto. | Cliente confidencial con PKCE (RS-20). Dónde vive el secreto: no decidido (A9) | — | — | Hueco (H-06) |
| T-48 | L3 | Suplantación | Un refresh token de una sesión cerrada se usa en el servidor de identidad. | RF-21, RS-23 | US-12 ❌5 | Imprescindible | Cubierta |
| T-91 | L3 | Suplantación | La web acepta un ID token inválido: firmado por otra clave, de otro emisor, para otra audiencia, vencido o con otro `nonce`. | Lo valida el handler OIDC de Microsoft (framework; **por verificar** qué valida con la configuración del proyecto). Ningún RS lo dice | — | Imprescindible (RF-06) | Hueco de prueba (H-05p) |
| T-49 | L3 | Elevación de privilegios | La web renueva con el refresh token, o con la sesión del servidor de identidad, y obtiene una sesión más larga que la de la web. | RS-19 | US-13 ❌3 | Imprescindible | Cubierta |
| T-50 | L3 | Manipulación | "Cerrar las demás" o un cambio de credenciales revoca **todos** los refresh tokens del usuario, también el de la sesión actual, o no revoca ninguno. OpenIddict 7.10.0 no tiene `sid`, y `RevokeBySubjectAsync` revoca todos los tokens del usuario (POC, comprobación 4). En el primer caso la sesión actual cae en la web en la siguiente renovación; en el segundo, las demás siguen hasta 8 horas en la web. | RS-22 ("mantienen la actual"), RS-23. Mecanismo: no decidido | US-14 ❌5 prueba que la otra sesión cae, pero ningún caso prueba que la actual sobrevive a la renovación | Pendiente de la POC 0002 | Hueco (H-16) |
| T-51 | L3 | Divulgación | Al fallar la renovación, la web escribe en el log el refresh token o la respuesta del servidor de identidad. | RS-39, ADR 0002 (se registra el motivo, nunca el token) | US-23 ❌4, si su recorrido incluye una renovación fallida con `invalid_grant` (H-05s) | Imprescindible | Cubierta, con la precisión de H-05s |
| T-52 | L3 | Elevación de privilegios | El cliente de la web está registrado con más permisos de los que usa (otros grant types, scopes de más, URIs comodín). | Ninguno todavía: es el contrato del paso 5 | — | — | Hueco (H-06) |

- **Repudio:** no aplica. Es un canal entre dos componentes propios; los eventos que importan se auditan en los extremos (RS-38, RS-51).
- **Denegación de servicio:** no aplica como amenaza. Si el servidor de identidad no responde, la renovación falla y la web cierra la sesión: falla cerrada (ADR 0002).

### 4.4 L4 · Web → API

| Id | Límite o almacén | STRIDE | Amenaza concreta en CryptoLab | Control (RS o RF) | Prueba | Prioridad del control | Estado |
|---|---|---|---|---|---|---|---|
| T-53 | L4, L10 | Suplantación | Se llama a la API con un token vencido, de otro emisor, con otra audiencia (un ID token, o un token de otro recurso), sin el scope, con la firma alterada o con `alg: none`. | RS-20 | — | Imprescindible | Hueco de prueba (H-05g) |
| T-89 | L3, L4 | Elevación de privilegios | **Reautenticación con otra cuenta.** Con la cookie robada de `ana`, el atacante pide USD 2.000; la web lo manda a `/connect/authorize` con `prompt=login` y él se autentica con **su propia** cuenta de CryptoLab. Recibe un ID token con un `auth_time` reciente pero con otro `sub`. Si la web solo valida `auth_time`, o la API acepta una marca de "reautenticado" que pone la web, el *step-up* se salta. Lo mismo con una prueba de reautenticación falsificada o de otra transferencia. | RS-14 (valida `auth_time`, nada sobre `sub`), RS-18 (liga la reautenticación a la operación, no al usuario). Cómo verifica la API la prueba: pregunta abierta 12 | — (US-05 punto 4 y US-19 ❌6 no lo cubren) | Imprescindible | Hueco (H-17) |
| T-54 | L4 | Elevación de privilegios | Con la sesión de `ana`, se transfiere desde una cuenta de `bruno` cambiando el id de la cuenta de origen en la petición a la web (o, en la prueba de integración, con el token de `ana` directo a la API). | RS-25 | US-18 ❌2 | Imprescindible | Cubierta |
| T-55 | L4 | Manipulación | Una petición con datos que la interfaz no deja enviar: monto 0, negativo, con 3 decimales, `1e5`, desbordado, o la misma cuenta como origen y destino. | RS-25, RS-26 | US-18 ❌3, ❌4, ❌5; US-17 ❌3 | Imprescindible | Cubierta |
| T-56 | L4 | Manipulación | Transferencias que superan el límite por operación, el diario (USD 6.000 y después tres de USD 4.000) o la ventana móvil (a las 23:59 y otra vez a las 00:01). | RS-27 | US-18 ❌6 (por operación). El diario y la ventana móvil solo tienen la prueba en paralelo, US-20 ❌7. US-18 ❌7 y US-17 ❌2 son de saldo | Imprescindible | Hueco de prueba (H-05n) |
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
| T-63 | L5 | Suplantación, Manipulación | La API toma las claves públicas de otro emisor (autoridad mal configurada), o recibe un JWKS alterado, y acepta tokens firmados por el atacante. | RS-20 (valida `iss` y firma); HTTPS en L5. Que el handler JWT exija HTTPS para los metadatos por defecto: **por verificar** | — (la cubriría la prueba de "otro emisor" de H-05g) | Imprescindible | Hueco de prueba (H-05g) |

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
| T-93 | A1 | Divulgación | Con una copia de la base, el atacante lee las entradas de tokens de OpenIddict y encuentra refresh tokens, códigos de autorización o su contenido. Qué guarda OpenIddict 7.10.0 en esas tablas: **por verificar**. | Ninguno | — | — | Hueco (H-06) |
| T-67 | A1 | Manipulación | Con escritura en la base, el atacante copia el hash cifrado de `ana` a la fila de `bruno` y entra como `bruno` con la contraseña de `ana`. | RS-03 (el id del usuario es el dato asociado) | US-22 ❌3 | Imprescindible | Cubierta |
| T-68 | A1 | Manipulación | Con escritura en la base, el atacante copia la semilla cifrada de un usuario suyo a la fila de `ana` para generar sus códigos. | RS-07 (el id del usuario es el dato asociado) | — | Imprescindible | Hueco de prueba (H-05j) |
| T-69 | A1, A2 | Elevación de privilegios | Con escritura en la base, el atacante agrega la clave pública de su propia passkey a la fila de `ana`, o cambia un saldo. El cifrado protege la lectura, no la escritura. | Ninguno | — | — | Hueco (H-12) |
| T-70 | A1, A2 | Repudio | Con acceso directo a la base, alguien edita o borra filas de la auditoría. | RS-46 | — | Solo documentado | Fuera de alcance (RS-46) |
| T-71 | A1 | Divulgación | Un respaldo de la base se filtra **junto con** el archivo `.key`. | RS-47 | — | Solo documentado | Fuera de alcance (RS-47) |

- **Suplantación:** no aplica. Cada base es un archivo local que abre solo su componente (y la herramienta).
- **Denegación de servicio:** no aplica en el laboratorio. Borrar o corromper el archivo exige la cuenta del instructor (TM-S2); RF-02 vuelve al estado inicial.

### 4.8 A3 a A6, A9 y L8 · Claves, secretos y herramienta local

| Id | Límite o almacén | STRIDE | Amenaza concreta en CryptoLab | Control (RS o RF) | Prueba | Prioridad del control | Estado |
|---|---|---|---|---|---|---|---|
| T-72 | A3 | Divulgación | Un archivo `.key` se sube a Git por error. | RS-35 (`.gitignore` excluye `*.key`). Gitleaks es un control candidato del plan maestro (§9, "pendientes de POC"); que detecte un `.key` con bytes aleatorios: **por verificar** | — | Imprescindible | Hueco de prueba (H-05r) |
| T-73 | A3 | Divulgación | **Otro usuario de la Mac** lee el archivo `.key`. La limitación de RS-35 es que la clave y la base comparten la cuenta del instructor (TM-S2); contra otro usuario, el control es el permiso `600`. | RS-35 (permisos `600`; en Windows, ACL solo del dueño, ver "Windows" en la sección 6) | — | Imprescindible | Hueco de prueba (H-05o) |
| T-74 | A3 | Denegación de servicio, Manipulación | Falta un archivo `.key` o una versión de clave, o alguien lo reemplaza. La app genera una clave nueva en silencio y deja ilegibles las semillas y los hashes. | RS-35, RS-36 (no arranca y nunca genera una clave) | US-22 ❌6, ❌8, ❌9 | Imprescindible (RS-35); Si da el tiempo (RS-36) | Cubierta |
| T-92 | L8, A3 | Manipulación, Denegación de servicio | El comando que genera las claves **sobrescribe** un `.key` existente (todas las semillas y los hashes quedan ilegibles) o lo crea con permisos abiertos. | RS-35 (permisos `600`; la app no genera claves). Nada dice qué hace la herramienta si el archivo ya existe | — | Imprescindible | Hueco de prueba (H-05q) |
| T-75 | A4 | Divulgación | El `SessionStore` se persiste en disco con los refresh tokens en claro, y una copia de ese archivo da sesiones válidas sin credenciales. | Ninguno: la ubicación del `SessionStore` no está decidida | — | — | Hueco (H-08) |
| T-76 | A5 | Elevación de privilegios | Con el anillo de claves de Data Protection del servidor de identidad, el atacante fabrica una cookie de Identity de `ana` con `auth_time` reciente y `amr` de passkey: entra y pasa la reautenticación sin credenciales. Que también fabrique enlaces de restablecimiento con el sello de A1, y que en macOS y Linux el anillo se guarde por defecto en el perfil del usuario y sin cifrar: **por verificar**. | Ninguno | — | — | Hueco (H-07) |
| T-77 | A6 | Elevación de privilegios | Con la clave de firma de OpenIddict, el atacante firma access tokens de cualquier usuario y la API los acepta. | Ninguno: no está decidido qué claves usa la app (la POC usó claves efímeras) | — | — | Hueco (H-06) |
| T-78 | A9 | Suplantación | El secreto del cliente de la web queda en `appsettings.json` y termina en Git. | Ninguno | — | — | Hueco (H-06) |

- **A3, Suplantación:** no aplica: el archivo no identifica a nadie. **Repudio:** las rotaciones quedan en la auditoría (RS-37, RS-51). **Elevación:** queda dentro de la divulgación: quien lee la clave obtiene lo que protege (T-71).
- **A4, Suplantación y Elevación:** quedan dentro de T-75 (un ticket copiado es una sesión). **Manipulación:** alterar un ticket en memoria exige la cuenta del instructor (TM-S2). **Repudio:** no aplica. **Denegación de servicio:** un `SessionStore` en memoria que crece sin límite; no aplica en el laboratorio porque crear una sesión exige iniciar sesión.
- **A5 y A6, Suplantación, Manipulación y Divulgación:** quedan dentro de T-76 y T-77: con la clave, el atacante fabrica la credencial. **Repudio:** no aplica. **Denegación de servicio:** perder el anillo o reiniciar con claves efímeras cierra las sesiones o invalida los tokens: falla cerrada.
- **A9, Manipulación, Repudio y Denegación de servicio:** no aplican: cambiar el secreto solo impide que la web canjee códigos (falla cerrada). **Divulgación y Elevación:** dentro de T-78.
- **L8, Suplantación:** no aplica. Quien tiene una terminal en la Mac ya tiene las bases y los archivos `.key` (TM-S2). **Repudio:** cubierto; el comando del instructor queda en la auditoría (RF-19, US-11 punto 1). **Denegación de servicio:** T-92; RF-02 borra los datos a propósito y solo lo ejecuta el operador.

### 4.9 A7 y L7 · Mailpit

| Id | Límite o almacén | STRIDE | Amenaza concreta en CryptoLab | Control (RS o RF) | Prueba | Prioridad del control | Estado |
|---|---|---|---|---|---|---|---|
| T-79 | A7, L10 | Divulgación, Elevación de privilegios | Un compañero en la red del aula abre la interfaz de Mailpit y usa el enlace del comando del instructor (RF-19), que no pide un segundo factor, para tomar la cuenta de `carla`. También lee los enlaces de restablecimiento (estos sí piden un segundo factor, RS-31). Que Docker publique los puertos en todas las interfaces si no se indica la IP: **por verificar** en la documentación de Docker ("Port publishing"). | RNF-12 dice que el correo no sale de la máquina, pero no limita quién lo lee | — | — | Hueco (H-09) |
| T-94 | A7, L10 | Manipulación | Desde la misma interfaz sin autenticación, alguien borra o marca como leídos los correos (por ejemplo, el aviso de un código de recuperación usado), o lee los de otra persona del curso. | Ninguno | — | — | Hueco (H-09) |
| T-80 | A7 | Divulgación | Los enlaces y tokens de los correos terminan en los logs de la app. | RS-39 | US-23 ❌4 | Imprescindible | Cubierta |
| T-81 | L7 | Divulgación | Un correo de la app sale a internet. | RNF-12 | US-21 ❌5 | Imprescindible | Cubierta |

- **Suplantación:** no aplica. Cualquier proceso local puede dejar un correo en Mailpit, pero eso no da acceso a nada de la app.
- **Repudio y Denegación de servicio:** no aplican. Mailpit es un buzón de laboratorio.

### 4.10 A8 · Logs, L8 · Operador y L9 · Autenticador

| Id | Límite o almacén | STRIDE | Amenaza concreta en CryptoLab | Control (RS o RF) | Prueba | Prioridad del control | Estado |
|---|---|---|---|---|---|---|---|
| T-82 | A8 | Divulgación | Una contraseña, un código, una semilla, un token o un enlace queda en el log; o una contraseña escrita en el campo del usuario aparece como "usuario". | RS-39, RS-41 | US-23 ❌4, ❌6; US-01 ❌7, ❌8 | Imprescindible | Cubierta |
| T-83 | A8 | Manipulación | Un User-Agent con saltos de línea crea líneas falsas en el log. | RS-40 | US-23 ❌5 | Imprescindible | Cubierta |
| T-84 | L8 | Divulgación | El comando del instructor fija o muestra una contraseña o una semilla. | RF-19 | US-11 ❌2 | Si da el tiempo (igual que RF-19) | Cubierta |
| T-85 | L8 | Manipulación | Una rotación se corta a la mitad y retira la versión anterior con datos cifrados todavía con ella. | RS-37 | US-22 ❌7 | Si da el tiempo | Cubierta |
| T-86 | L8 | Elevación de privilegios | El *seed* de desarrollo, con contraseñas conocidas y secretos TOTP fijos, se carga fuera del entorno de desarrollo; por ejemplo, un estudiante publica la app a partir del repositorio que recibe. | RF-01 (solo en desarrollo) | — | Imprescindible | Hueco de prueba (H-05h) |
| T-87 | L9 | Suplantación | El atacante toma la cuenta de Apple de `ana` y su passkey sincronizada aparece en un dispositivo suyo. | RF-10 (eliminar la passkey), RS-22 | US-04 punto 2 | — | Hueco (H-13) |
| T-88 | L9 | Manipulación | Un autenticador declara ser otro modelo con un AAGUID falso para parecer confiable. | RS-11 (sin atestación); RF-11 (el nombre es solo una sugerencia, nunca un control) | — | Imprescindible | Fuera de alcance: la atestación está en "Fuera de alcance" |

- **A8, Suplantación:** no aplica: el log no autentica a nadie; un evento falso queda dentro de T-83. **Repudio:** el log técnico no es la auditoría (RS-38); su edición directa es la misma limitación de RS-46. **Denegación de servicio:** llenar el disco con logs exige peticiones en volumen; no aplica en el laboratorio (sección 4.1). **Elevación:** no aplica: lo que da privilegios es un secreto filtrado, y eso es T-82.
- **L9, Repudio:** la firma de la passkey liga cada inicio de sesión a la credencial, y la auditoría guarda el id truncado (RS-39). **Divulgación:** no aplica: el autenticador no entrega la clave privada y el AAGUID no es secreto (POC, comprobación 6). **Denegación de servicio:** perder el autenticador no bloquea la cuenta: queda la contraseña con TOTP (RF-10). **Elevación:** UV = 0 es T-24.

### 4.11 Cierre de sesión según el ADR 0002

El ADR 0002 se aceptó el 2026-11-30. El análisis del cierre de sesión parte de él.

**Cómo funciona.**

| Evento | Qué pasa en el servidor de identidad | Qué pasa en la web | Requisito |
|---|---|---|---|
| "Cerrar sesión" (RF-21) | RP-Initiated Logout en `/connect/endsession`: se cierra la sesión de Identity en ese dispositivo y se revocan los refresh tokens de esa sesión. | La web borra el ticket del `SessionStore` y su cookie. | RF-21, RS-19 |
| Cambio de credenciales o "cerrar las demás" | `UpdateSecurityStampAsync`; las demás sesiones de Identity caen en su siguiente petición (`ValidationInterval = 0`); la actual se renueva con `RefreshSignInAsync`. Se deben revocar los refresh tokens de las demás sesiones y no los de la actual: **el mecanismo depende de la POC 0002** (T-50, H-16). Plan B: se revocan todas y la sesión actual se reautentica. | Las demás sesiones de la web siguen hasta que vence su access token; la renovación falla con `invalid_grant` y la web borra su cookie con `SignOutAsync`. | RS-22, RS-23 |
| Restablecer la contraseña, comando del instructor | Igual, sin excepción para la sesión actual (aquí sí sirve revocar todo con `RevokeBySubjectAsync`). | Igual: todas caen al fallar la renovación. | RS-22, RS-31, RF-19 |

**Amenazas.** Están en las tablas: T-01 (cookie después del cierre), T-04 (ventana de la versión simple), T-48 (refresh token después del cierre), T-49 (sesión más larga en otra capa), T-50 (qué tokens se revocan) y T-51 (tokens en el log al fallar la renovación).

**Notas para el diseño.**

- Si en RF-21 falla la revocación (por ejemplo, el servidor de identidad no responde), la web igual borra el ticket. El refresh token solo existía en ese ticket, así que no queda a mano de nadie. La falla es cerrada.
- El cierre de sesión cambia estado: entra en H-01 (CSRF). Un cierre forzado es una molestia, no un acceso. El `returnUrl` y `post_logout_redirect_uri` entran en T-29.

**Limitación documentada: Back-Channel Logout (RS-24, Solo documentado).** OpenIddict 7.10.0 no emite logout tokens y el handler OIDC de Microsoft no los recibe (POC 0001, comprobación 4). Por eso:

- La ventana de T-04 existe: es la vida del access token menos el margen de renovación. En el perfil de demostración, menos de 1 minuto.
- Back-Channel Logout agregaría el límite **L11, servidor de identidad → web**, con amenazas propias: un logout token falsificado o de otro emisor (Suplantación), un logout token reenviado con un `jti` repetido (Manipulación), y un endpoint de la web que cualquiera puede llamar para cerrar sesiones ajenas (Denegación de servicio). Las controlarían las validaciones de Back-Channel Logout 1.0, §2.6. Hoy no se analizan, porque el límite no existe.
- US-14 punto 3 y ❌4 (logout token falso) dependen de RS-24. Con el ADR 0002 no aplican (ver "Cambios propuestos").
- Se revisa si OpenIddict 8.0 sale estable con la función antes de la implementación (ADR 0002).

## 5. Coherencia de prioridades

Se buscaron controles "Si da el tiempo" o "Solo documentado" que protegen un flujo "Imprescindible".

| Control | Flujo Imprescindible que protege | Resultado |
|---|---|---|
| RS-51 (auditoría completa) | Inicio de sesión (RF-06 a RF-08), reautenticación (RF-20), transferencias aceptadas (RF-26, RF-27, RF-29), cierre de sesión (RF-21) | **Hueco (H-03).** Sin RS-51, de estos flujos solo quedan los fallos y los rechazos. |
| RS-17 (aviso por correo) | Agregar o eliminar una passkey (RF-10) | **Hueco (H-14).** Se propone aceptar el riesgo: el control preventivo (RS-14) es Imprescindible y el aviso solo detecta. |
| RS-24 (Back-Channel Logout) | Revocación de sesiones (RS-22, RS-23) | Riesgo aceptado por el ADR 0002 (T-04). |
| RS-44 (reautenticación con TOTP no resiste el proxy) | Transferencias altas (RF-29) de un usuario sin passkey | Fuera de alcance: limitación ya aprobada (T-20). |
| RS-45 (access token filtrado) | Transferencias | Fuera de alcance: limitación ya aprobada (T-62). |
| RS-01 (política de contraseñas) | — | Coherente. Solo se aplica al fijar una contraseña (RF-03, RF-17, RF-18), y esos flujos son Si da el tiempo. Los usuarios del *seed* tienen contraseñas fijas. |
| RS-36 (versiones de clave al iniciar) | RS-35 | Coherente. Sin rotación (RS-37, Si da el tiempo) hay una sola versión; RS-35 ya impide arrancar sin el archivo. |
| RS-34 (descripción codificada) | — | Coherente. El campo existe solo si se hace RF-31 (Si da el tiempo). |
| RS-05 (señal de contraseña comprometida) | Inicio de sesión con TOTP | Coherente. La fuerza bruta la frena RS-04, que es Imprescindible. |

## 6. Huecos y decisiones del instructor

Todos los huecos, juntos, con la propuesta, su motivo y la decisión del instructor.

**Decisiones del instructor, 2026-11-30.** Aprobó las 16 recomendaciones, con estos ajustes, ya incorporados en las tablas:

1. **H-04:** la página de error genérica se fuerza también en el entorno de desarrollo, donde corre la demostración.
2. **H-06:** claves efímeras aprobadas. Queda por verificar si OpenIddict cifra los access tokens por defecto.
3. **H-07:** se comparan dos opciones (ruta fija o anillo efímero). **Decide el instructor.**
4. **H-07, H-05o y H-05q:** se define el comportamiento en Windows, que está en la matriz de la CI.
5. **H-16:** no pasa a Imprescindible hasta una mini-POC (`docs/poc/0002`), que también corre H-05c. Plan B acordado: revocar todas las sesiones y reautenticar la actual, como limitación documentada.
6. **H-17:** además, la web compara el `sub` del ID token nuevo con el de la sesión antes de llamar a la API.

Los estados de las amenazas siguen como "Hueco" hasta que los requisitos y las historias se cambien.

### Requisitos nuevos que se proponen

| Hueco | Amenazas | Propuesta | Por qué |
|---|---|---|---|
| **H-01 · CSRF entre puertos de `localhost`** · Aprobado | T-06, T-32 | **Requisito nuevo, Imprescindible:** toda petición que cambia estado en la web y en el servidor de identidad (transferencias, consulta del titular, gestión de credenciales, cierre de sesión) exige el token antiforgery. Si se usan componentes interactivos de servidor para acciones sensibles, se valida el origin de la conexión (**por verificar** cómo en Blazor). El requisito explica que SameSite no basta, por RS-43. **Prueba ❌:** la página de ataque, en otro puerto de `localhost`, envía un POST de transferencia sin el token: se rechaza y no hay movimiento. | La página de ataque de la demostración de RS-12 ya existe y es *same-site*: es el atacante exacto. Es el mismo argumento de RS-43, que hoy solo está documentado. |
| **H-02 · Clickjacking** · Aprobado | T-07, T-32 | **Requisito nuevo, Imprescindible:** los tres componentes envían `Content-Security-Policy: frame-ancestors 'none'` (y `X-Frame-Options: DENY` para navegadores viejos). Una CSP completa queda como Si da el tiempo. **Prueba ❌:** la página de ataque intenta mostrar la confirmación de la transferencia en un `iframe`, y el navegador no la carga. | Una transferencia bajo el umbral no pide reautenticación (RF-29): un clic engañado basta. Es una cabecera por componente. |
| **H-03 · Auditoría de los flujos de la demostración** · Aprobado | T-11 | **Subir a Imprescindible una parte de RS-51:** inicio de sesión exitoso (con el método), reautenticación (éxito y fallo, con la acción), transferencias aceptadas (indicando si hubo reautenticación) y cierres de sesión (con la causa). El resto de RS-51 sigue Si da el tiempo. **Prueba:** ampliar US-23 punto 1 con esos eventos. | Paso 4 de la skill: un control Si da el tiempo protege un flujo Imprescindible. Sin estos eventos, la demostración de "USD 2.000 con passkey" no deja rastro de la reautenticación. |
| **H-04 · Detalles del error** · Aprobado | T-13 | **Requisito nuevo, Imprescindible:** los tres componentes usan un manejador de errores genérico **en todos los entornos, también en Development**: el registro no depende de `IsDevelopment()`. El detalle va al log del operador con el id de correlación (RS-38), sin secretos (RS-39). **Prueba ❌:** con el entorno en Development, una petición que provoca una excepción no devuelve la traza. | La demostración corre en Development (también lo supone H-05h), y en ese entorno ASP.NET Core muestra por defecto la página de excepción del desarrollador. Es el mismo criterio de RS-35: "el usuario no ve detalles". |
| **H-07 · Anillo de claves de Data Protection** · Requisito aprobado; opción pendiente | T-76 | **Requisito nuevo, Imprescindible:** cada componente decide de forma explícita dónde vive su anillo, con un nombre de aplicación propio, y se documenta como RS-35: en producción, el anillo se cifra con una clave de un KMS. **El instructor elige entre las dos opciones de la tabla siguiente.** | El anillo vale tanto como el pepper: con él se fabrican cookies con `auth_time` y `amr`, y se salta la reautenticación. Hoy nadie sabe dónde está. |
| **H-09 · Puertos solo en loopback** · Aprobado | T-79, T-94 | **Requisito nuevo, Imprescindible, dentro de RNF-10:** el script publica solo en `127.0.0.1` todo puerto que publique: Mailpit (SMTP e interfaz) y los tres componentes si corren en el devcontainer. **Prueba:** el script se niega a arrancar si un puerto queda publicado fuera de loopback. | Lo Imprescindible es la parte de los componentes: si el devcontainer publica el servidor de identidad o la API en la red del aula, cualquiera llega al inicio de sesión y a la API. La parte de Mailpit protege flujos Si da el tiempo (RF-19, RF-18), pero es la misma línea del script. |

#### H-07: ruta fija o anillo efímero

| | **A. Ruta fija** | **B. Anillo efímero (en memoria)** |
|---|---|---|
| Qué es | Cada componente guarda su anillo en una carpeta fuera del repositorio (`PersistKeysToFileSystem`), con permisos solo para el dueño. | Cada componente genera sus claves al arrancar y las tiene solo en memoria; no escribe nada en disco. Qué API de .NET 10 lo hace (por ejemplo, `EphemeralDataProtectionProvider`) y si sirve para la autenticación por cookies: **por verificar**. |
| Qué queda que robar | Los archivos del anillo, con el mismo nivel que los `.key` (RS-35). | Nada en disco. Solo la memoria del proceso (TM-S2). |
| Qué pasa al reiniciar un componente | Las sesiones, los tokens antiforgery y los enlaces de correo siguen valiendo. | Se cierran las sesiones de ese componente, y dejan de servir los formularios abiertos y los enlaces de confirmación y restablecimiento que estén en Mailpit (si Identity los protege con Data Protection, por verificar). |
| Coherencia | Es otro archivo secreto más que documentar, como los `.key`. | Coherente con H-06 (claves de OpenIddict efímeras) y H-08 (`SessionStore` en memoria): un reinicio deja todo limpio, y el patrón de "nada secreto en disco salvo los `.key`" se explica una sola vez. |
| Riesgo para la demostración | Ninguno nuevo. | Si se reinicia el servidor de identidad entre un correo y su uso, el enlace falla. Hay que contarlo en la guía del instructor. |
| Prueba ❌ | La app no arranca si la ruta del anillo está dentro del repositorio o tiene permisos abiertos. | Después de reiniciar el servidor de identidad, una cookie anterior no da sesión. |
| Producción | Anillo en un almacén compartido, cifrado con un KMS (Solo documentado). | Igual: el anillo efímero no sirve con varias instancias ni sobrevive a un despliegue (Solo documentado). |

**Mi recomendación:** B, por coherencia con H-06 y H-08 y porque no deja material en disco. El costo es que un reinicio invalida los enlaces de correo pendientes. **Decide el instructor.**

#### Windows: permisos de los `.key` y del anillo

La CI corre en Ubuntu, Windows y macOS. Windows no tiene permisos `600`. Propuesta:

| | macOS y Linux | Windows |
|---|---|---|
| Al crear el archivo (H-05q) | La herramienta crea el `.key` con `UnixFileMode` `600` (`File.SetUnixFileMode`, .NET 7 o posterior). | La herramienta crea el `.key` con una ACL sin herencia que da acceso solo a la cuenta actual (`FileSystemAclExtensions`; **por verificar** el detalle de la API en .NET 10). |
| Al arrancar la app (H-05o) | No arranca si el archivo tiene permisos para el grupo u otros. | No arranca si la ACL da acceso a algo más que la cuenta actual, `SYSTEM` y `Administrators` (por ejemplo, `Everyone`, `Users` o `Authenticated Users`). |
| Anillo de Data Protection (H-07, opción A) | Carpeta con `700`. | Carpeta dentro del perfil del usuario, con la misma ACL. Con la opción B, no aplica. |
| Pruebas | Las de H-05o y H-05q corren en Ubuntu y macOS. | Las mismas pruebas, con la variante de ACL, corren en Windows. |

Si la variante de ACL resulta costosa, la alternativa es omitir esa comprobación en Windows con un motivo documentado en la prueba y en el README, y dejar el riesgo como limitación. Se decide al implementar, no aquí.

### Pruebas que faltan, sin requisito nuevo (H-05) · Aprobado

Cada una se agrega como caso ❌ a la historia indicada, con la prioridad de su requisito.

| Prueba | Amenaza | Historia | Requisito | Prioridad |
|---|---|---|---|---|
| **a.** Varias contraseñas incorrectas seguidas bloquean la cuenta, y durante el bloqueo se rechaza también la contraseña correcta. | T-17 | US-01 | RS-04 | Imprescindible |
| **b.** Dos peticiones en paralelo con el mismo código TOTP: solo una se acepta. | T-19 | US-01 | RS-06 | Imprescindible |
| **c.** *Replay* de una respuesta de passkey **reenviando también la cookie de estado** del challenge (prueba de integración). Se corre en la **POC 0002**, porque si se acepta hace falta guardar en el servidor los challenges consumidos, y eso cambia el diseño. | T-23 | US-02 | RS-12 | Imprescindible |
| **d.** Dos acciones en paralelo con la misma reautenticación (dos transferencias altas, o dos passkeys): solo una pasa. | T-44 | US-03, US-19 | RS-14 | Imprescindible |
| **e.** Con `prompt=login` o `max_age=0`, volver directo a `/connect/authorize` sin autenticarse no emite el código, y una marca de desafío alterada se rechaza. | T-34 | US-05 | RS-14 | Imprescindible |
| **f.** `ReturnUrl` con una URL absoluta de otro sitio (también en el enlace corregido de RF-09 y en el `returnUrl` de la web) se ignora y se vuelve a una ruta local; un `post_logout_redirect_uri` no registrado se rechaza. | T-29 | US-01, US-12 | RF-06, RF-09, RF-21 | Imprescindible |
| **g.** La API rechaza tokens vencidos, de otro emisor, con otra audiencia (incluido un ID token), sin el scope, con la firma alterada y con `alg: none`. | T-53, T-63 | US-18 | RS-20 | Imprescindible |
| **h.** Con un entorno distinto de desarrollo, el *seed* no crea usuarios. | T-86 | US-21 | RF-01 | Imprescindible |
| **i.** Un callback a `/signin-oidc` sin la cookie de correlación, o con un `state` de otra sesión, no crea sesión. | T-31 | US-12 | RF-06, RS-20 | Imprescindible |
| **j.** La semilla cifrada de un usuario, copiada a la fila de otro, no genera códigos válidos. | T-68 | US-22 | RS-07 | Imprescindible |
| **k.** Con una sesión iniciada hace menos de 2 minutos, una transferencia de USD 2.000 sigue pidiendo reautenticación. | T-02 | US-19 | RS-14 | Imprescindible |
| **l.** Prueba de integración de RS-12: una respuesta firmada desde otro origin de `localhost`, enviada con el header `Origin` igual a ese origin, se rechaza. | T-21 | US-02 | RS-12 | Imprescindible |
| **m.** Después de varias peticiones y de un cambio de sello, `auth_time` no cambia, y `prompt=login` sin autenticarse no emite código; un inicio con passkey lleva el `amr` decidido en el diseño, no `pwd`. | T-90 | US-02, US-05 | RS-14, RS-22 | Imprescindible |
| **n.** USD 6.000 y después tres de USD 4.000 desde `ana`: la tercera se rechaza por el límite diario; y una transferencia a las 00:01 cuenta las de las 23:59 del día anterior (ventana móvil). | T-56 | US-18 | RS-27 | Imprescindible |
| **o.** La app no arranca si un `.key` tiene permisos más abiertos que `600` (macOS y Linux) o una ACL con acceso para otras cuentas (Windows). | T-73 | US-22 | RS-35 | Imprescindible |
| **p.** La web rechaza un ID token firmado con otra clave, de otro emisor, para otra audiencia, vencido o con otro `nonce`. | T-91 | US-12 | RF-06, RS-20 | Imprescindible |
| **q.** El comando de generación de claves se niega a sobrescribir un `.key` existente y crea el archivo con permisos `600` (macOS y Linux) o con una ACL solo de la cuenta actual (Windows). | T-92 | US-22 | RS-35 | Imprescindible |
| **r.** `git check-ignore` confirma que `*.key` está ignorado (en la CI). Gitleaks se suma en el paso 6 si la POC de hooks lo confirma. | T-72 | US-22 | RS-35 | Imprescindible |
| **s.** El recorrido de la prueba de RS-41 incluye una renovación que falla con `invalid_grant`. | T-51 | US-23 | RS-39, RS-41 | Imprescindible |

### Al contrato y al diseño (paso 5)

| Hueco | Amenazas | Propuesta | Por qué |
|---|---|---|---|
| **H-06 · Registro de clientes OIDC y claves de OpenIddict** · Aprobado | T-30, T-47, T-52, T-77, T-78, T-93 | El contrato define, para el cliente de la web: redirect URIs y post-logout redirect URIs exactas, solo `S256` (POC, S11; **por verificar** cómo se limita en OpenIddict), solo los grant types y scopes que usa, y que el secreto vive fuera de Git con el mismo patrón que RS-35. **Claves de OpenIddict efímeras en el laboratorio**, como en la POC; si quedan solo en memoria y si reiniciar el servidor de identidad solo invalida los tokens emitidos: **por verificar**. En producción, certificados en un KMS o un HSM (Solo documentado). **Por verificar, antes del contrato:** si OpenIddict cifra los access tokens por defecto. Si lo hace, la API no los puede validar con el handler JWT de Microsoft y en clase no se pueden decodificar para mostrarlos; habría que desactivar el cifrado del access token, o usar la validación de OpenIddict en la API. También **por verificar**: qué guarda OpenIddict en la tabla de tokens (T-93). | Es justo el contenido del contrato del paso 5. Las claves efímeras son la opción más simple y, si se confirma, no dejan material que robar. |
| **H-08 · Ubicación del `SessionStore`** · Aprobado | T-75 | **Decisión que necesito.** Propongo que viva **en memoria**: los refresh tokens nunca tocan el disco, y reiniciar la web cierra todas las sesiones, que en un laboratorio es aceptable. **Prueba:** después de reiniciar la web, la cookie anterior no da sesión. Si se prefiere persistir, el ticket se cifra con Data Protection y H-07 pesa más. | Es la opción más simple y la que menos expone. |
| **H-16 · Revocar las demás sesiones y conservar la actual** · Pendiente de la POC 0002 | T-50 | **Mini-POC `docs/poc/0002`** antes de fijar la prioridad. Comprueba si cada sesión de Identity puede guardar el id de su autorización de OpenIddict, y si al revocar "las demás" se pueden revocar solo los tokens de las otras autorizaciones en OpenIddict 7.10.0. En la misma POC se corre H-05c (*replay* con la cookie de estado), porque también puede cambiar el diseño. **Si la POC pasa:** requisito Imprescindible dentro de RS-22, con la prueba ❌ "después de agregar una passkey, la sesión actual sigue en la web cuando renueva el access token, y la otra cae". **Plan B, acordado si falla:** se revocan todas las sesiones con `RevokeBySubjectAsync` y la actual se reautentica; queda como limitación documentada, y RS-22 cambia "mantienen la actual" por "la actual se reautentica". | Sin `sid` (POC 4), revocar por usuario rompe "mantienen la actual" de RS-22, y no revocar deja las demás sesiones abiertas en la web hasta 8 horas. El plan B es seguro: solo cuesta una reautenticación más. |
| **H-17 · La reautenticación es del mismo usuario y la verifica la API** · Aprobado | T-89 | **Requisito nuevo, Imprescindible, para el contrato:** dos controles, uno en cada capa. (1) La **web** compara el `sub` del ID token nuevo con el de la sesión antes de llamar a la API; si no coincide, descarta la reautenticación y no llama. (2) La **API** verifica por sí misma la prueba ligada a la operación (RS-18) y que sea del mismo usuario del access token, sin confiar en un indicador que pone la web. Se resuelve junto con la pregunta abierta 12 (RFC 9470 y la idea de RFC 9396). **Pruebas ❌:** estando en la sesión de `ana`, reautenticarse con la cuenta de `bruno` no autoriza la transferencia de USD 2.000 y la web no llama a la API (E2E); la API rechaza una prueba de reautenticación de otro usuario aunque le llegue (integración). | Es el *step-up* que se muestra en la demostración. Sin esta regla, cualquiera con una cuenta propia y una cookie robada se lo salta. |

### Limitaciones que se proponen documentar (Solo documentado)

| Hueco | Amenazas | Propuesta | Por qué |
|---|---|---|---|
| **H-10 · Bloqueo como denegación de servicio** · Aprobado | T-40 | **Limitación nueva:** quien conoce un correo puede bloquear esa cuenta. Es el costo de RS-04; un banco lo mitiga con CAPTCHA, reputación de IP o avisos. Si el bloqueo de Identity también frena el inicio de sesión con passkey: **por verificar** en el diseño. Si no lo frena, el usuario con passkey no pierde el acceso, y vale la pena decirlo en clase. | Es un efecto conocido del bloqueo por intentos. Mitigarlo agrega componentes que no aportan al curso. |
| **H-11 · Enumeración en el inicio de sesión** · Aprobado | T-39 | **Limitación nueva**, y sumar el inicio de sesión a la pregunta abierta 13: el mensaje de bloqueo y el tiempo de respuesta podrían revelar si el correo existe (por verificar). | RS-31 y RS-32 ya lo cuidan en los otros dos flujos. Los correos son ficticios. |
| **H-12 · Escritura en la base** · Aprobado | T-69 | **Limitación nueva**, junto a RS-46: quien puede escribir en la base agrega su passkey a cualquier usuario o cambia saldos. El cifrado y el dato asociado protegen contra la **lectura** de una copia y contra mover secretos entre filas, no contra la escritura. En producción: usuarios de base de datos con permisos mínimos y acceso solo desde la app. | Evita que la diapositiva de "base robada" sugiera más protección de la que hay. |
| **H-13 · Passkeys sincronizadas** · Aprobado | T-87 | **Limitación nueva:** una passkey de iCloud Keychain o de Google Password Manager es tan segura como la cuenta que la sincroniza. Si se pierde la cuenta, se elimina la passkey (RF-10) y caen las sesiones (RS-22). | Se explica en la teoría junto al *backup state* (RF-11). No es código. |

### Riesgos que se proponen aceptar

| Hueco | Amenazas | Propuesta | Motivo |
|---|---|---|---|
| **H-14 · Aviso por correo Si da el tiempo** · Aprobado | — (coherencia, sección 5) | Aceptar que RS-17 siga en Si da el tiempo. | El control preventivo, la reautenticación de RS-14, es Imprescindible. El aviso solo detecta, y la auditoría (RS-38) ya registra el cambio. |

H-15 de la versión 0.1 (`.key` en Git) pasó a H-05r: dependía de Gitleaks, que el plan maestro todavía no fija.

## 7. Resumen

| Estado | Amenazas |
|---|---|
| Cubierta | 46 |
| Hueco | 40: 8 piden un requisito nuevo (H-01 a H-04, H-07, H-09), 19 solo una prueba (H-05), 9 van al contrato o al diseño (H-06, H-08, H-16, H-17) y 4 a una limitación documentada (H-10 a H-13) |
| Riesgo aceptado | 1 (T-04, por el ADR 0002) |
| Fuera de alcance | 7 |
| **Total** | **94** |

## Cambios propuestos

No se editó ningún documento aprobado. Esto es lo que propongo, según lo que el instructor decida en la sección 6.

| Documento | Cambio | Depende de |
|---|---|---|
| `requirements.md`, RS-24 | Estado: de "Aprobado (ADR 0002 propuesto)" a "Aprobado (ADR 0002 aceptado)". | — |
| `requirements.md`, RS-12 | Agregar que el servidor verifica la firma de la respuesta con la clave pública guardada. US-02 ❌7 ya lo prueba, pero ningún requisito lo dice. | — |
| `requirements.md`, RS-14 | Agregar que la reautenticación debe ser del mismo usuario: la web compara el `sub` antes de llamar a la API, y la API verifica la prueba por sí misma. | Decisión H-17 |
| `requirements.md`, RS-22 | Estado "Pendiente (POC 0002)" en la parte de conservar la sesión actual, con el plan B escrito. Después de la POC: el mecanismo, o el plan B como limitación. | POC 0002 |
| `requirements.md` | Requisitos nuevos de H-01, H-02, H-04, H-07 y H-09. | Decisiones H-01, H-02, H-04, H-07, H-09 |
| `requirements.md`, RS-38 y RS-51 | Mover a RS-38 los eventos de H-03. | Decisión H-03 |
| `requirements.md`, "Limitaciones" | Limitaciones nuevas de H-10, H-11, H-12 y H-13. | Decisiones H-10 a H-13 |
| `requirements.md`, "Preguntas abiertas" | Agregar: ubicación del `SessionStore` (H-08); claves de OpenIddict, cifrado del access token y contenido de la tabla de tokens (H-06); dónde va la auditoría (una tabla por base o una sola); si el bloqueo de Identity frena la passkey (H-10); y sumar el inicio de sesión a la pregunta 13 (H-11). | — |
| `user-stories.md`, US-02 ❌3 | Dividirlo en dos casos: E2E (Chrome bloquea la ceremonia con UV = 0, POC S8) e integración (una respuesta construida con UV = 0 llega al servidor y se rechaza), como ya dice RS-10. | — |
| `user-stories.md`, US-02 ❌5 | Precisar que la prueba de integración envía el header `Origin` igual al origin atacante, para que pruebe `ValidateOrigin` y no el valor por defecto (H-05l). | — |
| `user-stories.md`, US-14 | El punto 3 y el ❌4 (logout token) dependen de RS-24, que el ADR 0002 deja como Solo documentado: marcarlos como "no aplica con el ADR 0002" y cambiar la prioridad de la historia, que todavía dice "Si da el tiempo (… Back-Channel Logout)" y "pendiente de la POC". | — |
| `user-stories.md` | Agregar los casos de H-05 (a–s) y las pruebas de H-01, H-02, H-04, H-07, H-08, H-09, H-16 y H-17. | Decisiones de la sección 6 |
| Contrato (paso 5) | Lo de H-06 y H-17, y lo de H-16 según la POC 0002. | Decisiones H-06, H-17; POC 0002 |
| `docs/poc/0002-…` (nuevo) | Mini-POC de H-16 (revocar por autorización en OpenIddict 7.10.0) y de H-05c (*replay* con la cookie de estado). | Decisión H-16 |
| `decision-log.md` | Marcar el paso 4 como hecho cuando se apruebe, con la etiqueta que corresponda. | Aprobación |

## Historial

- **0.3 · 30 de noviembre de 2026:** decisiones del instructor sobre la sección 6. H-04 se fuerza también en Development. H-06 aprobado con claves efímeras y el cifrado del access token por verificar. H-07 compara la ruta fija con un anillo efímero; decide el instructor. Se define el comportamiento en Windows para H-07, H-05o y H-05q. H-16 pasa a una mini-POC (0002), junto con H-05c, con un plan B acordado. H-17 agrega la comparación del `sub` en la web.
- **0.2 · 30 de noviembre de 2026:** incorpora la revisión del subagente `threat-model-reviewer` (26 hallazgos: 1 alta, 14 medias, 11 bajas). Cambios:
  - Amenazas nuevas: T-89 (reautenticación con otra cuenta, H-17), T-90 (`auth_time` y `amr`), T-91 (ID token inválido en la web), T-92 (la herramienta sobrescribe un `.key`), T-93 (tabla de tokens de OpenIddict) y T-94 (manipulación en Mailpit).
  - Límite nuevo: L10, cliente directo a la API y a Mailpit. El límite hipotético de Back-Channel Logout pasa a L11.
  - Estados corregidos: T-02, T-21, T-56 y T-73 pasan a Hueco de prueba; T-50 pasa a Hueco (H-16); T-72 y H-15 pasan a H-05r.
  - Pruebas: regla única para contar un criterio como prueba; T-24 cita la prueba de integración de RS-10; T-34 corrige la razón.
  - Afirmaciones sobre el framework sin fuente marcadas como por verificar.
  - Líneas de STRIDE que faltaban en A3 a A9, A8, L5, L8 y L9.
  - H-09 se justifica por los componentes, no solo por Mailpit. H-08 pasa de supuesto a decisión.
- **0.1 · 30 de noviembre de 2026:** primer borrador.
