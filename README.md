# CryptoLab

Aplicación de laboratorio del curso de desarrollo seguro con IA, criptografía y passkeys. Simula un banco: inicio de sesión con passkeys, o con contraseña y TOTP, y transferencias validadas en el servidor.

- **Plan maestro:** [CRYPTOLAB-MASTER-PLAN.md](CRYPTOLAB-MASTER-PLAN.md)
- **Decisiones:** [docs/decision-log.md](docs/decision-log.md) y [docs/adr/](docs/adr/)

> Estado: en preparación. Todavía no hay código; el repositorio contiene la planificación aprobada y la configuración de los agentes.

## Requisitos

| Herramienta | Versión | Para qué |
|---|---|---|
| .NET SDK | 10.0.x (LTS) | Compilar y ejecutar los proyectos. `global.json` fija la versión 10 aunque haya otras instaladas. |
| Certificado HTTPS de desarrollo | El de `dotnet dev-certs` | Servir `https://localhost` sin advertencias. Lo necesitan OIDC, las cookies `Secure` y las passkeys. |
| Node.js | 22 o superior | Pruebas E2E con Playwright. |
| Git | La del sistema | Control de versiones. |
| Docker | Docker Desktop o compatible | Mailpit (RNF-10) y Gitleaks en el hook de pre-commit. |

## Instalación en macOS (Apple Silicon)

Verificada el 2026-11-29.

```bash
xcode-select --install              # Git y herramientas de línea de comandos, si faltan
brew install --cask dotnet-sdk@10   # .NET 10; puede instalar también la 11 como dependencia
brew install node                   # Node.js para Playwright
dotnet dev-certs https --trust      # crea el certificado de localhost y lo marca como confiable (pide la contraseña del llavero)
```

Comprobación:

```bash
dotnet --list-sdks                      # debe aparecer una 10.0.x
dotnet --version                        # dentro del repositorio debe mostrar 10.0.x, por global.json
dotnet dev-certs https --check --trust  # "A trusted certificate was found ... CN=localhost"
node --version
```

Chrome, Edge y Safari usan el llavero de macOS y confían en el certificado. Firefox usa su propio almacén de certificados.

## Instalación en Windows y Linux

Pendiente. Se documenta junto con el devcontainer.

## Herramienta local

`tools/CryptoLab.Tool` prepara y levanta el laboratorio con los mismos comandos en macOS, Windows y Linux. Se ejecuta desde la raíz del repositorio.

```bash
dotnet run --project tools/CryptoLab.Tool -- keys init   # crea las claves fuera del repositorio
dotnet run --project tools/CryptoLab.Tool -- up          # levanta Mailpit y los componentes; Ctrl+C detiene todo
dotnet run --project tools/CryptoLab.Tool -- reset       # vuelve al estado inicial
```

- **`keys init`** crea `master.key`, `pepper.key` y `web-client.secret` en `~/.cryptolab/keys`, con permisos `600` en macOS y Linux. Se ejecuta una vez por máquina. Si ya existe alguno de los tres archivos, no crea ninguno ni cambia nada: perder una clave deja ilegibles las semillas TOTP y los hashes (RS-35). Las claves en un archivo son solo para mostrar el patrón; en producción irían en un KMS o un HSM.
- **`up`** levanta Mailpit en Docker, con los puertos publicados solo en `127.0.0.1` (SMTP 1025, interfaz http://127.0.0.1:8025), y los componentes en sus puertos: identidad https://localhost:7101, web https://localhost:7102, API https://localhost:7103 y página de ataque https://localhost:7199. Si faltan las claves, no arranca. Necesita Docker en ejecución.
- **`reset`** borra las bases de `data/`. Al volver a arrancar en Development, cada componente crea su base con los datos iniciales. No toca las claves. Detén `up` antes de ejecutarlo.

Para usar otra carpeta de claves, agrega `--keys-path <carpeta>` o define la variable `CryptoLab__KeysPath`.

## Usar con Claude Code o Cursor

El repositorio funciona igual abierto en cualquiera de los dos, sin depender del otro. Hay una sola fuente para cada cosa:

| Qué | Archivo | Claude Code | Cursor |
|---|---|---|---|
| Instrucciones del proyecto | `AGENTS.md` | Lo lee a través de `CLAUDE.md`, que solo contiene `@AGENTS.md` (patrón de la documentación de Claude Code). | Lee `AGENTS.md` de la raíz (**por verificar**). |
| Subagentes por rol | `.claude/agents/*.md` | Los lee directamente. Usa `tools` para limitar las herramientas; ignora `readonly`. | Los lee con el ajuste de abajo (**por verificar**). Usa `readonly: true` en los de solo lectura (**por verificar**). |
| Skills | `.claude/skills/*/SKILL.md` | Las lee directamente. | Las lee con el ajuste de abajo (**por verificar**). |
| Rules por tipo de archivo | `.claude/rules/*.md` y `.cursor/rules/*.mdc` | `.claude/rules/`, con `paths`. | `.cursor/rules/`, con `globs`. |
| Hook de pre-commit | `.githooks/pre-commit` | Igual para los dos: es un hook de Git, no del cliente. | Igual. |

Las rules son las dos únicas copias: el mismo texto con distinta cabecera. Si cambias una, cambia la otra.

### Cursor: ajuste para leer `.claude/`

En Cursor, activa **Settings → Rules, Skills, Subagents → "Include third-party Plugins, Skills, and other configs"** (bitácora, 2026-11-30). Sin ese ajuste, Cursor no ve los subagentes ni las skills de `.claude/`. El nombre y la ubicación exactos del ajuste en la versión actual de Cursor están **por verificar**.

### Activar el hook de Git

Una vez por clon:

```bash
git config core.hooksPath .githooks
```

El hook corre Gitleaks v8.30.1 en Docker sobre los cambios preparados y bloquea el commit si encuentra un secreto, o si Docker no está corriendo. La primera vez descarga la imagen. En Windows, Git for Windows ejecuta el hook con su `sh` (**por verificar**). No lo saltes con `--no-verify`.

### Comprobar que todo se cargó

**Claude Code**, en una sesión abierta en la raíz del repositorio:

- `/context all`: en "Memory files" aparecen `CLAUDE.md` y `AGENTS.md`. Las rules de `.claude/rules/` tienen `paths`, así que se cargan solo al leer o editar un archivo que coincide (por ejemplo, un `.cs`).
- Subagentes: pregunta "¿Qué subagentes tienes disponibles?" y deben aparecer `backend`, `frontend`, `backend-tester`, `frontend-tester` y `threat-model-reviewer`. Si falta uno, reinicia Claude Code.
- Skills: `/skills`, o pregunta "¿Qué skills tienes disponibles?"; deben aparecer `implement-task` y `threat-model`. Si falta una, `/reload-skills`.

**Cursor** (todo **por verificar**):

- Rules: en Settings → Rules deben aparecer `csharp`, `tests` y `e2e`, y `AGENTS.md` como instrucciones del proyecto.
- Subagentes y skills: con el ajuste activado, deben aparecer los mismos cinco subagentes y las dos skills.
- Si Cursor también lee `CLAUDE.md` o `.claude/rules/` con el ajuste activado, las instrucciones podrían cargarse dos veces; hay que comprobarlo.

**Hook**, en cualquiera de los dos: `git config core.hooksPath` debe responder `.githooks`.
