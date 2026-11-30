# Threat model de CryptoLab

- **Versión:** 0.4 · 30 de noviembre de 2026
- **Estado:** aprobado por el instructor el 30 de noviembre de 2026. Revisado por el subagente `threat-model-reviewer`. Sus decisiones están aplicadas en los [requisitos 1.2](requirements.md) y las [historias de usuario 1.1](user-stories.md).
- **Método:** STRIDE por límite de confianza y por almacén, según la skill `threat-model` (`.claude/skills/threat-model/SKILL.md`).
- **Fuentes:** [requisitos 1.2](requirements.md), [historias de usuario 1.1](user-stories.md) (antes, 1.1 y 1.0), [ADR 0001](adr/0001-web-and-api-architecture.md), [ADR 0002](adr/0002-logout-propagation.md) (aceptado el 2026-11-30), [POC 0001](poc/0001-passkeys-openiddict.md), [bitácora](decision-log.md) y [plan maestro](../CRYPTOLAB-MASTER-PLAN.md) §6, §9 y §12.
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
  - **Control sin prueba:** tiene un requisito, y el instructor decidió no agregar una prueba propia, porque la cubre el framework o la configuración, o porque no aporta a la clase.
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
| A4 ⚠ | `SessionStore` de la web | Un ticket por sesión con el usuario, el identificador de sesión y los tokens (access, refresh e ID). Vive en memoria (RS-19, desde la versión 1.2). | RS-19, ADR 0002 |
| A5 ⚠ | Anillos de claves de Data Protection | Las claves que protegen la cookie del servidor de identidad, la de la web, los tokens antiforgery y la marca de `prompt=login` de la POC; según la documentación de ASP.NET Core, también los enlaces de confirmación y restablecimiento de Identity (**por verificar** para .NET 10). Efímero, en memoria (RS-57). | POC 0001 (comprobación 2), RS-57 |
| A6 ⚠ | Claves de firma y cifrado de OpenIddict | Firman los ID tokens y los access tokens. Efímeras en el laboratorio, como en la POC (RS-58). Los access tokens van sin cifrar. | POC 0001 (entorno), RS-58 |
| A7 | Mailpit | Todos los correos: confirmación, restablecimiento, avisos y el enlace del comando del instructor. | RNF-12, RF-19 |
| A8 | Logs técnicos | Lo que escribe cada componente. | RS-39, RS-40 |
| A9 ⚠ | Secreto del cliente OIDC de la web | El secreto con el que la web se presenta en el endpoint de token. Fuera de Git (RS-58); el lugar exacto va en el contrato. | ADR 0001 (cliente confidencial), RS-58 |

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
| T-02 | L1 | Suplantación | Con la cookie de `ana` **recién creada** (phishing con proxy), el atacante pide a través de la web USD 2.000 a una cuenta suya. El `auth_time` del inicio de sesión es reciente, y un *step-up* basado solo en `max_age` lo dejaría pasar. | RF-29, RS-14 ("el inicio de sesión no cuenta"), RS-18 | US-19 ❌5, ❌9 | Imprescindible | Cubierta |
| T-03 | L1 | Suplantación | Con la cookie vigente, el atacante transfiere montos bajo el umbral, hasta USD 1.000 acumulados en 24 horas. | RF-29 (umbral acumulado) | US-19 ❌7 (partir el monto) | Imprescindible | Fuera de alcance: lo que faltaría son los beneficiarios registrados ("Fuera de alcance") |
| T-04 | L1 | Suplantación | `ana` elimina una passkey o cierra las demás sesiones, pero la sesión robada sigue viva en la web hasta que vence su access token, y en ese tiempo transfiere bajo el umbral. | RS-22, RS-23 ([ADR 0002](adr/0002-logout-propagation.md)) | US-14 ❌5, US-04 punto 4 | Imprescindible | Riesgo aceptado por el ADR 0002. Ventana = vida del access token menos el margen de renovación (1 minuto en el perfil de demostración; el valor normal es la pregunta abierta 7). Se cerraría con RS-24 (Solo documentado). Ver 4.11 |
| T-05 | L1 | Suplantación | Una sesión olvidada en un equipo compartido sigue abierta horas después. | RS-19 (15 min de inactividad, 8 h de máximo) | US-13 puntos 1 y 2, ❌3 | Imprescindible | Cubierta |
| T-06 | L1 | Manipulación | **CSRF entre puertos.** La página de ataque, servida en otro puerto de `localhost`, envía un POST de transferencia de USD 50 a `bruno` (o un cierre de sesión) a la web. El navegador agrega la cookie de `ana`, porque la página es *same-site* (RS-43) y SameSite no la frena. Si la web usa componentes interactivos, la variante es abrir el WebSocket del circuito desde la página de ataque. | RS-53 (token antiforgery; origin en la conexión interactiva). Cómo lo hace Blazor: **por verificar** al implementar | US-18 ❌11 | Imprescindible | Cubierta |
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
| T-17 | L2 | Suplantación | Fuerza bruta o relleno de credenciales sobre la contraseña. | RS-04 (`lockoutOnFailure: true`) y RF-07 (siempre hace falta el TOTP) | US-01 ❌9 | Imprescindible | Cubierta |
| T-18 | L2 | Suplantación | Un phishing con proxy captura un código TOTP de `ana` y lo usa después de ella, dentro de los mismos 30 s. | RS-06 | US-01 ❌4 | Imprescindible | Cubierta |
| T-19 | L2 | Suplantación | El proxy envía el mismo código TOTP **en paralelo** con la víctima, buscando que el control de un solo uso lea antes de escribir. | RS-06 | US-01 ❌11 (*Si da el tiempo*); el reuso secuencial es US-01 ❌4 | Imprescindible; la prueba en paralelo, Si da el tiempo | Cubierta (prueba Si da el tiempo, decisión del instructor) |
| T-20 | L2 | Suplantación | Un phishing con proxy retransmite en tiempo real la contraseña y el TOTP, o la reautenticación con contraseña y TOTP. | RS-44 (solo la passkey resiste); RS-06 y RS-14 limitan el daño | — | Solo documentado | Fuera de alcance (RS-44) |
| T-21 | L2 | Suplantación | **Relay del challenge.** El atacante pide con su propio cliente las opciones de passkey al servidor de identidad (challenge y cookie de estado), hace que `ana` firme ese challenge en su página de otro puerto de `localhost` (RP ID `localhost` válido ahí) y envía la respuesta con un cliente que pone `Origin` igual al de su página. Con la configuración por defecto de Identity, el origin de la respuesta se compara con el header `Origin` de la petición y **se acepta** (POC, sorpresa S2). | RS-12 (`ValidateOrigin` con lista fija) | US-02 ❌5 (integración, con el header coincidente) | Imprescindible | Cubierta |
| T-22 | L2 | Suplantación | La página de ataque en `https://127.0.0.1:<puerto>` pide la passkey. | RS-12 (el RP ID no puede ser una IP) | US-02 ❌6 | Imprescindible | Cubierta |
| T-23 | L2 | Suplantación | Se reenvía una respuesta de passkey ya usada (*replay*). Según la POC (prueba 3b), Identity guarda el challenge en una cookie. Si se reenvía también esa cookie, el rechazo depende de cómo Identity consume el challenge, no de que el navegador la haya borrado (**por verificar**). Por TLS, quien puede hacerlo es una extensión maliciosa o una prueba de integración, no un proxy. | RS-12 (cada challenge una sola vez) | US-02 ❌8 (integración). Si el *replay* pasa, se documenta como hallazgo | Imprescindible | Cubierta |
| T-24 | L2 | Suplantación | Un autenticador sin verificación de usuario (UV = 0) responde al challenge. | RS-10 | US-02 ❌3 (E2E: lo bloquea el navegador; integración: el servidor rechaza UV = 0) | Imprescindible | Cubierta |
| T-25 | L2 | Suplantación | Una respuesta de passkey con la firma alterada. | RS-12 (desde la versión 1.2). Lo implementa Identity (WebAuthn nivel 3, §7.2; **por verificar**: la POC no lo probó) | US-02 ❌7 | Imprescindible | Cubierta |
| T-26 | L2 | Suplantación | Alguien que vio un código TOTP o un código de recuperación de `ana` se reautentica solo con él. | RF-20, RS-15 | US-05 ❌5, US-07 ❌7 | Imprescindible | Cubierta |
| T-27 | L2 | Suplantación | El atacante controla el buzón de `ana` y restablece la contraseña solo con el enlace. | RF-18, RS-31 | US-10 ❌4, ❌5, ❌6 | Si da el tiempo (igual que el flujo) | Cubierta |
| T-28 | L2 | Suplantación | Una cuenta como la de `dora` (contraseña sin TOTP): quien conoce la contraseña asocia su propio TOTP. | RS-52 | — | Solo documentado | Fuera de alcance (RS-52) |
| T-29 | L2 | Suplantación | **Open redirect.** El atacante envía un enlace al servidor de identidad real con `ReturnUrl=https://sitio-falso`; después del inicio de sesión, `ana` termina en el sitio falso, que le pide "otra vez" el TOTP. Las mismas variantes: el `returnUrl` de los endpoints de inicio y cierre de sesión de la web, y `post_logout_redirect_uri` en `/connect/endsession`. | Que la plantilla de Identity solo redirija a rutas locales, y que OpenIddict solo acepte URIs de cierre registradas: **por verificar**. RF-09 obliga a tocar esa URL en `LoginWith2fa` | US-01 ❌10, US-12 ❌6 | Imprescindible (RF-06, RF-21) | Cubierta |
| T-30 | L2 | Suplantación | Se roba o se inyecta un código de autorización: el atacante cambia `redirect_uri`, o fuerza PKCE `plain`, que el discovery de OpenIddict anuncia (POC, sorpresa S11). | RS-58 (URIs exactas, solo `S256`, PKCE) | — (decisión del instructor) | Imprescindible | Control sin prueba |
| T-31 | L2 | Suplantación | **CSRF de inicio de sesión.** El atacante hace que el navegador de `ana` termine en `/signin-oidc` con un código del atacante, y `ana` opera en la cuenta del atacante sin darse cuenta. | El handler OIDC usa cookies de correlación y de nonce (POC, comprobación 3); que con ellas, `state` y PKCE rechace el callback: **por verificar**. Ningún RS lo dice | — (decisión del instructor: lo cubre el framework) | Imprescindible (RF-06) | Control sin prueba |
| T-32 | L2 | Manipulación | CSRF o clickjacking contra las páginas de gestión de la cuenta en el servidor de identidad (renombrar o eliminar una passkey, cerrar sesión), desde la página de ataque *same-site*. | RS-53, RS-54; RS-14 frena lo sensible | US-18 ❌11, ❌12 (sobre la web; las páginas del servidor de identidad usan el mismo mecanismo) | Imprescindible | Cubierta |
| T-33 | L2 | Manipulación | `dora` intenta saltarse la activación del TOTP abriendo directo una página, o volviendo a la web. | RF-12 | US-24 ❌5, ❌6 | Imprescindible | Cubierta |
| T-34 | L2 | Manipulación | La web pide `prompt=login`, pero el atacante vuelve directo a `/connect/authorize` sin autenticarse, o manipula la marca de la hora del desafío para recibir un código con un `auth_time` viejo. | RS-14 (verificación estricta con marca protegida, POC 2) | US-05 ❌8 | Imprescindible | Cubierta |
| T-35 | L2 | Repudio | `ana` niega haber agregado una passkey o cambiado su contraseña. | RS-16, RS-38 | US-23 punto 1 y ❌3 | Imprescindible | Cubierta |
| T-36 | L2 | Divulgación | La clave TOTP o la URI `otpauth://` quedan en la caché del navegador, en un log o en una URL. | RS-08, RS-39 | US-24 ❌7, US-06 ❌6 | Imprescindible | Cubierta |
| T-37 | L2 | Divulgación | Los códigos de recuperación se muestran otra vez al recargar. | RF-12 | US-24 ❌8 | Imprescindible | Cubierta |
| T-38 | L2 | Divulgación | El registro y "Olvidé mi contraseña" revelan qué correos tienen cuenta. | RS-31, RS-32 | US-09 ❌3, US-10 ❌3 | Si da el tiempo (igual que los flujos) | Cubierta. El tiempo de respuesta es la pregunta abierta 13 |
| T-39 | L2 | Divulgación | El inicio de sesión revela qué correos existen: el mensaje de bloqueo solo aparecería en cuentas reales, y con un usuario que no existe Identity no calcularía PBKDF2, así que respondería más rápido (los dos, **por verificar**). | RS-60 | — | Solo documentado | Fuera de alcance (RS-60) |
| T-40 | L2 | Denegación de servicio | Quien conoce el correo de `ana` escribe contraseñas incorrectas hasta bloquearla, una y otra vez. Es el costo de RS-04. Si el bloqueo de Identity también frena el inicio de sesión con passkey: **por verificar**. | RS-59 | — | Solo documentado | Fuera de alcance (RS-59) |
| T-41 | L2 | Denegación de servicio | Alguien llena la base de passkeys de un usuario. | RS-13 (máximo 10) | US-03 ❌8 | Imprescindible | Cubierta |
| T-42 | L2 | Elevación de privilegios | Desactivar el TOTP para dejar un camino solo con contraseña. | RF-16 | US-06 ❌5 | Imprescindible | Cubierta |
| T-43 | L2 | Elevación de privilegios | Con la sesión de `ana` recién robada, el atacante agrega su propia passkey sin reautenticarse, o con una reautenticación vencida o ya usada. | RS-14 | US-03 ❌5, ❌6, ❌7 | Imprescindible | Cubierta |
| T-44 | L2 | Elevación de privilegios | La misma reautenticación usada **en paralelo** para dos acciones (dos passkeys, o dos transferencias altas). | RS-14 (sirve para una sola acción) | US-03 ❌10, US-19 ❌11 (*Si da el tiempo*); los secuenciales son US-03 ❌7 y US-19 ❌8 | Imprescindible; la prueba en paralelo, Si da el tiempo | Cubierta (prueba Si da el tiempo, decisión del instructor) |
| T-45 | L2 | Elevación de privilegios | `ana` elimina una passkey de `bruno` cambiando el id en la petición. | RF-10 | US-04 ❌5 | Imprescindible | Cubierta |
| T-46 | L2 | Elevación de privilegios | XSS con el nombre de una passkey en la lista. | RS-13 | US-03 ❌9 | Imprescindible | Cubierta |
| T-90 | L2 | Elevación de privilegios | **`auth_time` que avanza solo.** Con `ValidationInterval = 0`, `SecurityStampValidator` crea un principal nuevo en cada petición, pierde `amr` y reinicia `IssuedUtc` (POC, sorpresas S1 y S3). Si `auth_time` se perdiera o saliera de `IssuedUtc`, una sesión robada parecería "recién autenticada" en cada petición y pasaría `max_age`. Si `amr` queda en `pwd`, la auditoría y la web registran mal el método. | RS-14 (`auth_time` como claim, no de `IssuedUtc`), RS-22 (`OnRefreshingPrincipal` conserva `amr` y `auth_time`) | US-05 ❌9 | Imprescindible | Cubierta |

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
| T-63 | L5 | Suplantación, Manipulación | La API toma las claves públicas de otro emisor (autoridad mal configurada), o recibe un JWKS alterado, y acepta tokens firmados por el atacante. | RS-20 (valida `iss` y firma); HTTPS en L5. Que el handler JWT exija HTTPS para los metadatos por defecto: **por verificar** | US-18 ❌10 (otro emisor) | Imprescindible | Cubierta |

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
| T-93 | A1 | Divulgación | Con una copia de la base, el atacante lee las entradas de tokens de OpenIddict y encuentra refresh tokens, códigos de autorización o su contenido. Qué guarda OpenIddict 7.10.0 en esas tablas: **por verificar**. | Ninguno | — | — | Hueco (pregunta abierta 19 de los requisitos) |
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
| T-76 | A5 | Elevación de privilegios | Con el anillo de claves de Data Protection del servidor de identidad, el atacante fabrica una cookie de Identity de `ana` con `auth_time` reciente y `amr` de passkey: entra y pasa la reautenticación sin credenciales. Que también fabrique enlaces de restablecimiento con el sello de A1, y que en macOS y Linux el anillo se guarde por defecto en el perfil del usuario y sin cifrar: **por verificar**. | RS-57 (anillo efímero: no hay claves de Data Protection en disco) | — (decisión del instructor) | Imprescindible | Control sin prueba |
| T-77 | A6 | Elevación de privilegios | Con la clave de firma de OpenIddict, el atacante firma access tokens de cualquier usuario y la API los acepta. | RS-58 (claves efímeras) | — (decisión del instructor) | Imprescindible | Control sin prueba |
| T-78 | A9 | Suplantación | El secreto del cliente de la web queda en `appsettings.json` y termina en Git. | RS-58 (secreto fuera de Git) | — (decisión del instructor) | Imprescindible | Control sin prueba |

- **A3, Suplantación:** no aplica: el archivo no identifica a nadie. **Repudio:** las rotaciones quedan en la auditoría (RS-37, RS-51). **Elevación:** queda dentro de la divulgación: quien lee la clave obtiene lo que protege (T-71).
- **A4, Suplantación y Elevación:** quedan dentro de T-75 (un ticket copiado es una sesión). **Manipulación:** alterar un ticket en memoria exige la cuenta del instructor (TM-S2). **Repudio:** no aplica. **Denegación de servicio:** un `SessionStore` en memoria que crece sin límite; no aplica en el laboratorio porque crear una sesión exige iniciar sesión.
- **A5 y A6, Suplantación, Manipulación y Divulgación:** quedan dentro de T-76 y T-77: con la clave, el atacante fabrica la credencial. **Repudio:** no aplica. **Denegación de servicio:** perder el anillo o reiniciar con claves efímeras cierra las sesiones o invalida los tokens: falla cerrada.
- **A9, Manipulación, Repudio y Denegación de servicio:** no aplican: cambiar el secreto solo impide que la web canjee códigos (falla cerrada). **Divulgación y Elevación:** dentro de T-78.
- **L8, Suplantación:** no aplica. Quien tiene una terminal en la Mac ya tiene las bases y los archivos `.key` (TM-S2). **Repudio:** cubierto; el comando del instructor queda en la auditoría (RF-19, US-11 punto 1). **Denegación de servicio:** T-92; RF-02 borra los datos a propósito y solo lo ejecuta el operador.

### 4.9 A7 y L7 · Mailpit

| Id | Límite o almacén | STRIDE | Amenaza concreta en CryptoLab | Control (RS o RF) | Prueba | Prioridad del control | Estado |
|---|---|---|---|---|---|---|---|
| T-79 | A7, L10 | Divulgación, Elevación de privilegios | Un compañero en la red del aula abre la interfaz de Mailpit y usa el enlace del comando del instructor (RF-19), que no pide un segundo factor, para tomar la cuenta de `carla`. También lee los enlaces de restablecimiento (estos sí piden un segundo factor, RS-31). Que Docker publique los puertos en todas las interfaces si no se indica la IP: **por verificar** en la documentación de Docker ("Port publishing"). | RNF-10 (puertos solo en `127.0.0.1`) | — (decisión del instructor: el script no lo comprueba) | Imprescindible | Control sin prueba |
| T-94 | A7, L10 | Manipulación | Desde la misma interfaz sin autenticación, alguien borra o marca como leídos los correos (por ejemplo, el aviso de un código de recuperación usado), o lee los de otra persona del curso. | RNF-10 (puertos solo en `127.0.0.1`) | — (decisión del instructor: el script no lo comprueba) | Imprescindible | Control sin prueba |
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
| Restablecer la contraseña, comando del instructor | Igual, y también se cierra la sesión actual de Identity. | Igual: todas caen al fallar la renovación. | RS-22, RS-31, RF-19 |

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
| RS-51 (auditoría completa) | Inicio de sesión (RF-06 a RF-08), reautenticación (RF-20), transferencias aceptadas (RF-26, RF-27, RF-29), cierre de sesión (RF-21) | **Resuelto:** esos eventos pasaron a RS-38 en los requisitos 1.2 (H-03). |
| RS-17 (aviso por correo) | Agregar o eliminar una passkey (RF-10) | **Riesgo aceptado (H-14):** el control preventivo (RS-14) es Imprescindible y el aviso solo detecta. |
| Pruebas en paralelo de RS-06 y RS-14 (US-01 ❌11, US-03 ❌10, US-19 ❌11) | Inicio de sesión con TOTP y acciones con reautenticación | **Riesgo aceptado por el instructor:** las pruebas en paralelo son Si da el tiempo. El control es Imprescindible y se prueba de forma secuencial (US-01 ❌4, US-03 ❌7, US-19 ❌8). |
| RS-24 (Back-Channel Logout) | Revocación de sesiones (RS-22, RS-23) | Riesgo aceptado por el ADR 0002 (T-04). |
| RS-44 (reautenticación con TOTP no resiste el proxy) | Transferencias altas (RF-29) de un usuario sin passkey | Fuera de alcance: limitación ya aprobada (T-20). |
| RS-45 (access token filtrado) | Transferencias | Fuera de alcance: limitación ya aprobada (T-62). |
| RS-01 (política de contraseñas) | — | Coherente. Solo se aplica al fijar una contraseña (RF-03, RF-17, RF-18), y esos flujos son Si da el tiempo. Los usuarios del *seed* tienen contraseñas fijas. |
| RS-36 (versiones de clave al iniciar) | RS-35 | Coherente. Sin rotación (RS-37, Si da el tiempo) hay una sola versión; RS-35 ya impide arrancar sin el archivo. |
| RS-34 (descripción codificada) | — | Coherente. El campo existe solo si se hace RF-31 (Si da el tiempo). |
| RS-05 (señal de contraseña comprometida) | Inicio de sesión con TOTP | Coherente. La fuerza bruta la frena RS-04, que es Imprescindible. |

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
| Cubierta | 69 (2 con la prueba en paralelo como Si da el tiempo: T-19 y T-44) |
| Control sin prueba | 11 (T-30, T-31, T-47, T-52, T-75 a T-79, T-91, T-94) |
| Fuera de alcance | 12 |
| Riesgo aceptado | 1 (T-04, por el ADR 0002) |
| Hueco | 1 (T-93: qué guarda OpenIddict en sus tablas; pregunta abierta 19) |
| **Total** | **94** |

## Cambios aplicados y pendientes

| Documento | Cambio | Estado |
|---|---|---|
| `requirements.md` 1.2 | RF-22, RS-12, RS-14, RS-19, RS-22, RS-24, RS-35, RS-38, RS-51 y RNF-10 modificados; RS-53, RS-54 y RS-56 a RS-58 nuevos; limitaciones RS-59 a RS-62; preguntas abiertas 17 a 19; CSP completa en "Fuera de alcance". RS-55 no se usa. | Aplicado |
| `user-stories.md` 1.1 | Casos nuevos en US-01, US-02, US-03, US-05, US-12, US-18, US-19, US-21 y US-22; US-02 ❌3 y ❌5 precisados; US-14 ajustada al ADR 0002 y a RS-22; US-23 con la auditoría de RS-38; orden de US-22 corregido. | Aplicado |
| Contrato (paso 5) | Lo de RS-58 (registro del cliente, claves y `DisableAccessTokenEncryption`) y cómo se transporta la prueba de reautenticación (RS-14, RS-18, pregunta abierta 12). | Pendiente |
| `decision-log.md` | Marcar el paso 4 como hecho, con la etiqueta que corresponda. | Pendiente (lo actualiza el instructor) |

## Historial

- **0.4 · 30 de noviembre de 2026:** el instructor simplifica y aprueba. H-07: anillo efímero. RS-58: access tokens sin cifrar. H-16: sin POC 0002; se aplica el plan B en RS-22. Windows sin comprobación de permisos. Sin CSP completa. RNF-10 sin comprobación en el script. No se agregan H-05i, H-05p, H-05s ni la prueba de reiniciar la web. H-05b y H-05d pasan a Si da el tiempo. H-17 con una sola prueba E2E. Estado nuevo "Control sin prueba". Requisitos 1.2 e historias 1.1 aplicados.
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
