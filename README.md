# CryptoLab

Aplicación de laboratorio del curso de desarrollo seguro con IA, criptografía y passkeys. Simula un banco: inicio de sesión con passkeys, o con contraseña y TOTP, y transferencias validadas en el servidor.

- **Plan maestro:** [CRYPTOLAB-MASTER-PLAN.md](CRYPTOLAB-MASTER-PLAN.md)
- **Decisiones:** [docs/decision-log.md](docs/decision-log.md) y [docs/adr/](docs/adr/)

> Estado: en preparación. Todavía no hay código; el repositorio contiene la planificación aprobada.

## Requisitos

| Herramienta | Versión | Para qué |
|---|---|---|
| .NET SDK | 10.0.x (LTS) | Compilar y ejecutar los proyectos. `global.json` fija la versión 10 aunque haya otras instaladas. |
| Certificado HTTPS de desarrollo | El de `dotnet dev-certs` | Servir `https://localhost` sin advertencias. Lo necesitan OIDC, las cookies `Secure` y las passkeys. |
| Node.js | 22 o superior | Pruebas E2E con Playwright. |
| Git | La del sistema | Control de versiones. |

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

Pendiente. Se documenta junto con el devcontainer y la CI con matriz de sistemas operativos.
