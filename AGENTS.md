# CryptoLab: instrucciones para los agentes

CryptoLab es la aplicación de laboratorio de un curso de desarrollo seguro: un banco ficticio con passkeys, contraseña con TOTP, sesión revocable y transferencias validadas en el servidor. Solo datos ficticios. Este archivo es la fuente única para Claude Code y Cursor; `CLAUDE.md` solo lo importa.

## Idioma

- Documentación, comentarios, mensajes de commit, interfaz, mensajes de error y pruebas (sus comentarios y descripciones) en español.
- Identificadores técnicos en inglés: clases, métodos, variables, endpoints, tablas, columnas, nombres de archivos y de pruebas.
- Términos estándar en inglés cuando traducirlos confunde: passkey, challenge, hook, token, refresh token.

## Reglas del proceso

1. **Una tarea por sesión.** Trabajas una sola tarea de [`docs/implementation-plan.md`](docs/implementation-plan.md) (T01, T02…), en su propia rama local `task/Tnn-<nombre-corto>`. No empiezas la siguiente.
2. **Lee solo lo que indica la línea "Leer:" de la tarea**, más este archivo. Si te falta algo, pregunta antes de leer otros documentos. El threat model y los casos de abuso no se leen en la implementación: son para la revisión de seguridad.
3. **No agregues dependencias** (paquetes NuGet o npm, imágenes de Docker, herramientas) que no estén en "Dependencias aprobadas" del plan. Si hace falta una, detente y pide aprobación.
4. **No cambies requisitos, historias, contratos ni ADR**, ni amplíes el alcance. Si la tarea contradice un documento aprobado, o un punto "por verificar" sale distinto de lo esperado, detente y consulta al humano.
5. **No inventes resultados de pruebas.** Reporta lo que de verdad ejecutaste, con la salida. Si algo no se ejecutó o falló, dilo.
6. **Una tarea no está terminada hasta que pasan sus casos ❌.** Cada caso ❌ de la tarea es una prueba.
7. **No hagas merge ni push.** El humano revisa la rama y hace el merge local a `main`. No pongas etiquetas.
8. **Sin secretos en el repositorio**: ni contraseñas, ni semillas, ni tokens, ni claves. Los archivos `.key` y `web-client.secret` viven fuera del repositorio (RS-35, RS-58). La app nunca genera una clave: si falta, no arranca. El hook de pre-commit (Gitleaks) bloquea un commit con secretos; no lo saltes con `--no-verify`.
9. **No modifiques código funcional para que una prueba pase sin corregir el fallo**, ni debilites una aserción. El healer de Playwright solo corrige locators (S-4).

## Reglas para el código

Decididas el 2026-11-29 (bitácora, "Reglas para el código").

1. **Idioma.** Los comentarios van en español y los identificadores en inglés.
2. **El porqué, no el qué.** El comentario explica por qué el código es así, no repite lo que ya dice la línea.
3. **Cada decisión de seguridad lleva su comentario.** Qué protege, qué ataque evita y dónde se explica: la diapositiva del curso, el RFC o la guía de OWASP. Por ejemplo: por qué se compara en tiempo constante, por qué la cookie es `HttpOnly`, por qué se valida `aud`.
4. **Los valores de seguridad llevan su fuente.** Iteraciones, tiempos de sesión, tamaños de clave o límites de intentos se documentan con el valor y de dónde sale.
5. **Documentación XML.** Las clases y los métodos públicos llevan comentarios `///`, con `<summary>` y, cuando hace falta, `<remarks>` con la explicación.
6. **Encabezado por archivo.** Cada archivo empieza con un comentario breve: qué hace y qué parte del flujo cubre (registro de passkey, canje del código, validación de la transferencia). Un archivo que viene de una plantilla recibe su encabezado en español cuando una tarea lo modifica.
7. **Pruebas que se explican solas.** Cada prueba negativa describe en un comentario el ataque que simula y qué debe pasar.
8. **Sin comentarios vacíos.** Nada de comentarios obvios ni código comentado; si algo se deja a medias, se marca con `TODO` y el id de la tarea.

## Dónde está cada cosa

No copies su contenido aquí ni en el código: cita el id (RS-14, US-19 ❌10, T05).

| Qué | Dónde |
|---|---|
| Tareas, orden, valores de diseño y dependencias aprobadas | [`docs/implementation-plan.md`](docs/implementation-plan.md) |
| Requisitos (RF, RNF, RS) y respuestas de diseño | [`docs/requirements.md`](docs/requirements.md) |
| Historias y casos negativos (❌) | [`docs/user-stories.md`](docs/user-stories.md) |
| Contrato de la API | [`openapi.yaml`](openapi.yaml) |
| Cliente OIDC, tokens, puertos y reautenticación | [`docs/oidc-client-registration.md`](docs/oidc-client-registration.md) |
| Arquitectura | [`docs/adr/`](docs/adr/) |
| Lo que ya se probó en la POC | [`docs/poc/0001-passkeys-openiddict.md`](docs/poc/0001-passkeys-openiddict.md) |
| Decisiones del día a día | [`docs/decision-log.md`](docs/decision-log.md) (solo lo edita el humano) |

## Estructura

Tres componentes .NET 10 (ADR 0001): `src/CryptoLab.Identity` (servidor de identidad, OpenIddict con ASP.NET Core Identity), `src/CryptoLab.Web` (Blazor Web App como BFF) y `src/CryptoLab.Api` (cuentas y transferencias). Código común en `src/CryptoLab.Common`; herramienta local en `tools/CryptoLab.Tool`; página de ataque de la demostración en `tools/CryptoLab.AttackPage`; pruebas xUnit en `tests/CryptoLab.Tests` y E2E con Playwright (TypeScript) en `tests/e2e`. Los proyectos se crean en T01.

## Comandos

Todo corre en local. No hay CI: el repositorio solo guarda el código y las pruebas se ejecutan en la máquina. `up` no usa Docker.

```sh
dotnet build                                              # compila la solución
dotnet test                                               # pruebas unitarias y de integración
(cd tests/e2e && npx playwright test)                     # pruebas E2E
dotnet run --project tools/CryptoLab.Tool -- keys init    # crea las claves fuera del repositorio
dotnet run --project tools/CryptoLab.Tool -- up           # los componentes
dotnet run --project tools/CryptoLab.Tool -- reset        # vuelve al estado inicial
```

Antes de reportar una tarea como terminada, `dotnet build` y las pruebas de la tarea pasan, y lo muestras con la salida real.

## Agentes y skills

- Subagentes por rol en `.claude/agents/`: `backend`, `frontend`, `backend-tester`, `frontend-tester` y `threat-model-reviewer` (solo lectura). Cada tarea del plan indica su rol.
- Skill `implement-task` (`.claude/skills/implement-task/`): el procedimiento para trabajar una tarea del plan.
- Rules por tipo de archivo en `.claude/rules/` y `.cursor/rules/` (mismo contenido).
