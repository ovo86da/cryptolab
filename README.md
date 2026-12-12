# CryptoLab

Laboratorio del curso de desarrollo seguro: un banco ficticio, con datos ficticios. Inicio de sesión con passkey, o con contraseña y TOTP, sesión revocable y transferencias validadas en el servidor.

La clase corre con el SDK de .NET 10 instalado en la máquina (macOS, Linux o Windows). No hay contenedor de desarrollo en esta entrega: queda como mejora futura. No hay CI: las pruebas se corren en local y el repositorio solo guarda el código. Ningún componente envía correo; no hay buzón.

- **Sitio para los estudiantes:** [docs/site/index.html](docs/site/index.html). Se abre con doble clic, sin servidor y sin internet.
- **Guía de prueba manual:** [docs/manual-testing-guide.md](docs/manual-testing-guide.md). Para usar el banco por primera vez y probar a mano sus controles, paso a paso.
- **Guía de preparación:** [docs/preparation-guide.md](docs/preparation-guide.md)
- **Plan maestro:** [CRYPTOLAB-MASTER-PLAN.md](CRYPTOLAB-MASTER-PLAN.md)
- **Decisiones:** [docs/decision-log.md](docs/decision-log.md) y [docs/adr/](docs/adr/)

## Requisitos

| Herramienta | Versión | Para qué |
|---|---|---|
| .NET SDK | 10.0.x | Compilar y ejecutar. `global.json` pide la 10.0.100 con `rollForward: latestFeature`: dentro del repositorio vale cualquier 10.0.x y no se usa una 11 que esté instalada al lado. |
| Git | La del sistema | Clonar y cambiar de etiqueta. En Windows, Git for Windows (trae el `sh` del hook). |
| Certificado HTTPS de desarrollo | El de `dotnet dev-certs` | `https://localhost` sin advertencias. Lo necesitan OIDC, las cookies `Secure` y las passkeys. El nombre es `localhost`: no cubre la IP. |
| Node.js | 22 o superior | Solo las pruebas E2E. El laboratorio en el navegador no lo usa. |
| Playwright | 1.65.1, en `tests/e2e` | Solo las E2E, en Chromium. `npm ci` lo instala desde el lockfile; no hace falta instalarlo aparte. |
| Docker | Docker Desktop o compatible | Solo el hook de pre-commit (Gitleaks) y Semgrep. `up` no llama a Docker. |

## Instalación

Comprueba, dentro del repositorio:

```sh
dotnet --list-sdks                      # aparece una 10.0.x
dotnet --version                        # 10.0.x, por global.json
dotnet dev-certs https --check --trust
node --version                          # 22 o superior; solo si vas a correr las E2E
```

`dotnet dev-certs https --check --trust` debe decir que hay un certificado de confianza. Chrome, Edge y Safari en macOS usan el llavero del sistema. Firefox usa su propio almacén: si el candado falla solo ahí, importa el certificado en Firefox o usa Chrome para la clase.

### macOS (Apple Silicon)

Verificada el 2026-11-29.

```sh
xcode-select --install              # Git y herramientas de línea de comandos, si faltan
brew install --cask dotnet-sdk@10   # .NET 10; el cask puede instalar también la 11
brew install node                   # solo para las E2E
dotnet dev-certs https --trust      # pide la contraseña del llavero
```

### Windows

Instalación nativa, sin contenedor. Hace falta una consola nueva después de instalar, para que el `PATH` vea `dotnet`.

```powershell
winget install Microsoft.DotNet.SDK.10
winget install Git.Git
winget install OpenJS.NodeJS.LTS     # solo para las E2E; tiene que quedar en 22 o superior
dotnet dev-certs https --trust       # diálogo para confiar en el certificado del usuario actual
```

El SDK también está en [la descarga de .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0). Node.js 22 o superior, en [nodejs.org](https://nodejs.org/), si la versión de winget se queda corta.

### Linux

Instala el SDK de .NET 10 de la distribución, o el paquete de Microsoft para esa distribución: [instalar .NET en Linux](https://learn.microsoft.com/dotnet/core/install/linux). El paquete habitual, donde el feed lo publica, es `dotnet-sdk-10.0`. Node.js 22 o superior va por el mecanismo de la distribución o desde [nodejs.org](https://nodejs.org/); el `nodejs` de algunas distros es más viejo que 22.

```sh
dotnet dev-certs https --trust
```

`--trust` configura el certificado para Chromium (Chrome, Edge) y Firefox, y para los clientes de .NET. El soporte oficial de ese paso es Ubuntu y Fedora: en otras distros puede hacer falta `certutil` (paquete `libnss3-tools`) y revisar [la confianza del certificado de desarrollo](https://learn.microsoft.com/aspnet/core/security/enforcing-ssl). Para que `curl` y `HttpClient` lo acepten, el propio comando indica si hay que exportar `SSL_CERT_DIR` hacia `~/.aspnet/dev-certs/trust`.

Las E2E en Linux necesitan además las bibliotecas del navegador:

```sh
cd tests/e2e && npx playwright install-deps chromium
```

## Certificado y passkeys

```sh
dotnet dev-certs https --trust
```

Ábrelo siempre como `https://localhost`, no como `https://127.0.0.1`: el certificado no incluye la IP, el identificador de las passkeys es `localhost` y una IP es otro sitio. La única dirección en IP del laboratorio es `http://127.0.0.1:7198` (página de ataque, otro sitio). `127.0.0.1` es un contexto seguro para WebAuthn aunque sea `http`.

## Clonar y arrancar

Desde la raíz del repositorio:

```sh
git clone <url-del-repositorio> cryptolab
cd cryptolab
git config core.hooksPath .githooks          # una vez por clon; el hook exige Docker al hacer commit
dotnet run --project tools/CryptoLab.Tool -- keys init
dotnet run --project tools/CryptoLab.Tool -- up
```

`up` compila y levanta los cuatro procesos. Ctrl+C los detiene. Si faltan las claves, no arranca y no las genera.

| Qué | Dirección |
|---|---|
| Banco (web) | https://localhost:7102 |
| Servidor de identidad | https://localhost:7101 |
| API | https://localhost:7103 |
| Página de ataque, mismo sitio | https://localhost:7199 |
| Página de ataque, otro sitio | http://127.0.0.1:7198 |

Escuchan en loopback: otra máquina de la red del aula no llega. No hay puerto de correo.

### Claves

`keys init` crea `master.key`, `pepper.key` y `web-client.secret` en `~/.cryptolab/keys` (en Windows, `%USERPROFILE%\.cryptolab\keys`). Una vez por máquina. Si ya existe alguno de los tres, no crea ninguno ni cambia nada: perder una clave deja ilegibles las semillas TOTP y los hashes. En macOS y Linux los archivos quedan en modo `600` y la carpeta en `700`. En Windows no se aplica ese modo: el archivo hereda la ACL de la carpeta del usuario (limitación de RS-35).

**Usar otra carpeta (opcional).** Para guardar las claves en un sitio distinto de `~/.cryptolab/keys`, agrega `--keys-path <carpeta>` a `keys init` y también a `up`, o define la variable `CryptoLab__KeysPath` antes de ejecutarlos. Elige una carpeta fuera del repositorio.

Guardar las claves en archivos es solo para mostrar el patrón. En producción, `master.key` y `pepper.key` irían en un KMS o un HSM, y `web-client.secret` en un gestor de secretos.

### Volver al estado inicial

Detén `up` antes.

```sh
dotnet run --project tools/CryptoLab.Tool -- reset
```

Borra las bases de `data/`. Al volver a arrancar en Development, cada componente crea la suya con los usuarios y los saldos de abajo. No toca las claves. Las passkeys que el navegador guardó en el llavero siguen ahí: después de un `reset` hay que borrarlas a mano (ver la guía de preparación).

## Usuarios de laboratorio

Solo existen al arrancar en Development. Contraseñas y semillas ficticias, ya en el código del seed. `dora` no tiene TOTP: sirve para mostrar la activación con el QR.

| Quién | Correo | Contraseña | Semilla TOTP (Base32) |
|---|---|---|---|
| Ana Quispe | `ana@cryptolab.test` | `Ana-Laboratorio-1` | `AAAAAAAABBBBBBBBCCCCCCCCDDDDDDDD` |
| Bruno Torres | `bruno@cryptolab.test` | `Bruno-Laboratorio-1` | `BBBBBBBBCCCCCCCCDDDDDDDDEEEEEEEE` |
| Carla Mendoza | `carla@cryptolab.test` | `Carla-Laboratorio-1` | `CCCCCCCCDDDDDDDDEEEEEEEEFFFFFFFF` |
| Dora Vargas | `dora@cryptolab.test` | `Dora-Laboratorio-1` | ninguna |

Saldos de partida, en la cuenta corriente y en la de ahorro: Ana 15.000 y 5.000 USD, Bruno 800 y 200, Carla 100 y 1.000, Dora 1.000 y 0. Ana es quien transfiere en la demostración; Bruno recibe. Ninguno trae passkey: se registra en el navegador durante la clase.

Entra por https://localhost:7102. La contraseña sola no alcanza cuando hay TOTP: el segundo paso pide el código de la app autenticadora (o una passkey, si ya se registró).

## Pruebas

Todo en local. Las suites crean sus claves en una carpeta temporal: no hace falta `keys init` para probar. Hay que detener `up` antes de las E2E: usan los mismos puertos.

```sh
dotnet build
dotnet test
dotnet test --filter "FullyQualifiedName~PasskeyTests"   # una clase
```

E2E, la primera vez (descarga Chromium; en Linux, antes, `npx playwright install-deps chromium`):

```sh
cd tests/e2e
npm ci
npx playwright install chromium
npx playwright test
npx playwright test demo.spec.ts    # el ensayo de la demostración en clase
npx playwright show-report
```

Solo Chromium: el autenticador virtual de WebAuthn está en ese navegador. Van de a una porque los puertos son fijos. El detalle y el inventario de casos están en [docs/test-plan.md](docs/test-plan.md). La prueba de permisos `600` de los `.key` no corre en Windows.

## Semgrep

Semgrep CE 1.187.0, en Docker, con la imagen fijada el 2026-12-05. Las reglas (`p/csharp`, `p/javascript`, `p/typescript`, `p/secrets`) no van en Git: su licencia no es de código abierto. Se descargan una vez a `security/reports/rules/`, que `.gitignore` excluye. Los SHA-256 de la descarga del 2026-12-05 están en [docs/security-review.md](docs/security-review.md), sección 5.2. Si se vuelven a bajar, el contenido puede haber cambiado y el hash ya no coincide.

```sh
mkdir -p security/reports/rules
curl -fsSL -o security/reports/rules/csharp.yml https://semgrep.dev/c/p/csharp
curl -fsSL -o security/reports/rules/javascript.yml https://semgrep.dev/c/p/javascript
curl -fsSL -o security/reports/rules/typescript.yml https://semgrep.dev/c/p/typescript
curl -fsSL -o security/reports/rules/secrets.yml https://semgrep.dev/c/p/secrets

docker pull semgrep/semgrep:1.187.0@sha256:0c8dfa7aa1ca8c50233ec9110e8cd88d139dedd603d56507493f74c6f4b3e062

docker run --rm --network none \
  -v "$PWD:/repo" -w /repo \
  semgrep/semgrep:1.187.0@sha256:0c8dfa7aa1ca8c50233ec9110e8cd88d139dedd603d56507493f74c6f4b3e062 \
  semgrep \
  --config /repo/security/reports/rules \
  --metrics=off --disable-version-check --oss-only --error \
  /repo
```

Esa corrida usa el ignore por defecto de Semgrep, que se salta `tests/`, y debe terminar sin hallazgos. Para incluir las pruebas se repite con `--no-git-ignore` y un `.semgrepignore` vacío en la raíz (el de la revisión está en `security/reports/empty.semgrepignore`, fuera de Git). Esa segunda corrida tuvo 8 hallazgos, ya clasificados en la revisión: seis falsos positivos de `Path.Combine` en pruebas y dos `rejectUnauthorized: false` aceptados en las sondas E2E. Semgrep no parsea por completo algunos archivos C# recientes (constructores primarios y cadenas interpoladas): es una limitación de la 1.187.0, no un hallazgo de la aplicación.

## Etiquetas

Cada etiqueta es el repositorio al cerrar una etapa del curso. Para verla sin mover la rama: `git switch --detach <etiqueta>`. Para volver: `git switch -` (o `git switch main`). Detén `up` antes de cambiar: el código en disco deja de ser el que está corriendo.

De `stage-04-scaffolding` a `stage-07-security`, `up` todavía arranca el buzón y necesita Docker. La entrega ya no.

| Etiqueta | Qué hay |
|---|---|
| `stage-00-initial` | Plan maestro, ADR 0001, bitácora, este README en su primera versión y `global.json`. Sin aplicación. |
| `stage-01-requirements` | Requisitos e historias de usuario. |
| `stage-02-design` | Threat model, casos de abuso, contrato de la API, registro del cliente OIDC y plan de tareas. Sin CI. |
| `stage-03-agent-setup` | `AGENTS.md`, subagentes, skills, rules y el hook de Gitleaks. |
| `stage-04-scaffolding` | Solución, proyectos, herramienta local y código común (T01 a T03). Aún no está el banco. |
| `stage-05-implementation` | La aplicación de T04 a T20, con el ensayo E2E de la demostración. |
| `stage-06-testing` | Lo anterior más el plan de pruebas y el inventario de casos negativos. |
| `stage-07-security` | Revisión de seguridad y correcciones S01 a S04: reautenticación ligada a la sesión y a la acción, CSRF, política de contraseñas y la lista de rutas publicadas. |
| `v1.0.0` | La entrega de la clase: lo de `stage-07-security`, más las correcciones del ensayo (navegación de la cuenta) y sin buzón. Este README y la guía de preparación. La etiqueta está en el repositorio. |

## Usar con Claude Code o Cursor

El repositorio se abre en cualquiera de los dos. Hay una sola fuente para cada cosa:

| Qué | Archivo | Claude Code | Cursor |
|---|---|---|---|
| Instrucciones del proyecto | `AGENTS.md` | Las lee a través de `CLAUDE.md`, que solo contiene `@AGENTS.md`. | Lee `AGENTS.md` de la raíz (**por verificar**). |
| Subagentes por rol | `.claude/agents/*.md` | Los lee directamente. Usa `tools` para limitar las herramientas; ignora `readonly`. | Los lee con el ajuste de abajo (**por verificar**). Usa `readonly: true` en los de solo lectura (**por verificar**). |
| Skills | `.claude/skills/*/SKILL.md` | Las lee directamente. | Las lee con el ajuste de abajo (**por verificar**). |
| Rules por tipo de archivo | `.claude/rules/*.md` y `.cursor/rules/*.mdc` | `.claude/rules/`, con `paths`. | `.cursor/rules/`, con `globs`. |
| Hook de pre-commit | `.githooks/pre-commit` | Igual para los dos: es un hook de Git. | Igual. |

Las rules son las dos únicas copias: el mismo texto con distinta cabecera. Si cambias una, cambia la otra.

En Cursor, activa **Settings → Rules, Skills, Subagents → "Include third-party Plugins, Skills, and other configs"** (bitácora, 2026-11-30). Sin ese ajuste, Cursor no ve los subagentes ni las skills de `.claude/`. El nombre exacto del ajuste en la versión actual de Cursor está **por verificar**.

El hook corre Gitleaks v8.30.1 en Docker sobre los cambios preparados y bloquea el commit si encuentra un secreto, o si Docker no está corriendo. La primera vez descarga la imagen. En Windows, Git for Windows ejecuta el hook con su `sh` (**por verificar**). No lo saltes con `--no-verify`. `git config core.hooksPath` debe responder `.githooks`.

**Claude Code**, en una sesión abierta en la raíz:

- `/context all`: en "Memory files" aparecen `CLAUDE.md` y `AGENTS.md`. Las rules de `.claude/rules/` se cargan al leer o editar un archivo que coincide.
- Subagentes: `backend`, `frontend`, `backend-tester`, `frontend-tester` y `threat-model-reviewer`.
- Skills: `implement-task` y `threat-model`.

**Cursor** (todo **por verificar**): en Settings → Rules deben aparecer `csharp`, `tests` y `e2e`, y `AGENTS.md` como instrucciones del proyecto. Con el ajuste activado, los mismos cinco subagentes y las dos skills.
