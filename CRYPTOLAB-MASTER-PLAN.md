# CryptoLab — Plan maestro

**Versión:** 0.7 · 3 de diciembre de 2026  
**Estado:** pasos 1 a 8 hechos (etiqueta `stage-05-implementation`): la aplicación está completa y probada. Siguen las pruebas (paso 9), la revisión de seguridad (paso 10) y la entrega (paso 11). El detalle de cada paso está en la tabla "Dónde estamos en el proceso" de `docs/decision-log.md`.

## 1. Objetivo y autoridad del documento
Preparar un curso práctico de cuatro horas sobre desarrollo seguro asistido por IA, criptografía y autenticación moderna. Simular un proyecto empresarial real: requisitos, diseño, implementación, pruebas, seguridad y aprobación humana. Este documento es la referencia general para instructor y agentes; no autoriza implementar decisiones pendientes. Los ADR aprobados y contratos detallarán las decisiones técnicas. Ante contradicciones, detener la tarea y consultar al instructor. Actualizar este plan cuando se aprueben cambios; conservar historial en Git. Las decisiones del día a día se registran en `docs/decision-log.md`.

## 2. Entregables y metodología acordada
- Presentación HTML interactiva, autocontenida y disponible offline; teoría principal, ampliaciones desplegables y ejemplos.
- CryptoLab: aplicación terminada, compilada, probada y revisada antes de clase. Los estudiantes reciben el repositorio completo, con etiquetas por etapa; sin secretos ni soluciones del examen.
- Mini app de passkeys: se genera en vivo en clase con unos pocos prompts (ver §5). Repositorio aparte, con punto de partida preparado, prompts en orden y etiquetas de respaldo.
- Documentación, configuraciones, prompts, scripts, pruebas y evidencias reales reutilizables.
- Guía del instructor: instalación, comandos, demostraciones, resultados esperados y alternativas ante fallos.
- Examen de selección múltiple de 25 minutos, con 20 preguntas, y solucionario separado.

Trabajar teoría y proyecto en paralelo: discutir concepto → aprobar decisión → producir archivos → delegar tarea acotada → comprobar resultados → actualizar presentación.

La práctica es una demostración del instructor de cómo se construye la aplicación con IA. No hay retos ni misiones para los estudiantes. Generar código en vivo es un requisito del curso: se cumple con la mini app de passkeys (§5). CryptoLab llega terminada y se recorre por etapas. Lo que se genera en vivo se ensaya antes y su resultado queda en una etiqueta de respaldo.

Usar tags de recuperación (propuesta: stage-00-initial, stage-01-requirements, stage-02-design, stage-03-agent-setup, stage-04-scaffolding, stage-05-implementation, stage-06-testing, stage-07-security, v1.0.0). Verificar cada tag antes de clase.

## 3. Idioma y convenciones acordadas
Documentación, comentarios, prompts, rules, skills, instrucciones, commits, interfaz y evaluación en español. Identificadores técnicos (clases, métodos, variables, endpoints, tablas, columnas, nombres técnicos de archivos y pruebas) en inglés. Mantener términos estándar como Passkey, Hook, MCP, Challenge y Sandbox en inglés cuando traducirlos confunda. Seguir convenciones de C# y frameworks.

El código debe estar bien comentado y explicar las cosas: el porqué y no el qué; cada decisión de seguridad con qué protege y dónde se explica; valores de seguridad con su fuente; documentación XML en lo público; encabezado por archivo; pruebas negativas que describen el ataque. Reglas completas en `docs/decision-log.md`, sección "Reglas para el código"; se trasladan a `AGENTS.md`.

## 4. Agenda (240 minutos)
| Sesión | Tema | Minutos |
|---|---|---:|
| 1 | IA, agentes, contexto, gobernanza, SDD, threat modeling, MCP, hooks y modelos locales | 80 |
| 1 | Criptografía, certificados y claves | 25 |
| 1 | Introducción a FIDO2/WebAuthn/Passkeys | 15 |
| 2 | WebAuthn y Passkeys (continuación) | 10 |
| 2 | OAuth 2.0 y OIDC | 15 |
| 2 | Proyecto práctico | 50 |
| 2 | Validación y seguridad | 20 |
| 2 | Evaluación | 25 |

El bloque del proyecto práctico abre con la mini app de passkeys generada en vivo (unos 15 minutos, a medir en el ensayo; ver §5) y sigue con el recorrido de CryptoLab.

Reservar aproximadamente 10 minutos del bloque IA para modelos locales/híbridos; integrar MCP y hooks en el resto del bloque y la práctica. Priorizar conceptos y demostraciones preparadas; detalles ampliados como material de consulta. Las diapositivas que no alcancen a verse en clase quedan en la presentación como material de consulta.

## 5. Alcance funcional y stack
Aplicación web de laboratorio que simula un banco: inicio de sesión resistente al phishing con passkeys, o con contraseña y TOTP; contraseñas con hash, sal y pepper; sesión revocable; transferencias con todas las validaciones en el servidor. Alcance propuesto; se formaliza en la entrevista de requisitos.

Explicar hash, KDF, cifrado simétrico/asimétrico, firmas, TLS y gestión de claves sin implementar criptografía propia. FIDO2, WebAuthn, registro/autenticación, challenge, RP ID, origin, verificación de firma, replay, sesiones y gestión de credenciales. OAuth 2.0 y OIDC se usan en la aplicación, entre la web y el servidor de identidad. SAML y webhooks solo en teoría. PRF como ampliación opcional. No incluir MAUI ni firma documental como objetivo principal. La app móvil no se construye, pero la API se diseña para poder atenderla (ver ADR 0001).

| Componente | Decisión / estado |
|---|---|
| C#, Blazor, ASP.NET Core | Base acordada |
| .NET 10 LTS | Acordado (ADR 0001). Se fija con `global.json`; .NET 11 (STS) salió el 10 de noviembre de 2026 y no se usa |
| Arquitectura | Servidor de identidad + web Blazor Web App como BFF + API de cuentas y transferencias (ADR 0001) |
| Servidor de identidad | OpenIddict con ASP.NET Core Identity: passkeys integradas de .NET 10 y TOTP (ADR 0001). Fido2NetLib como alternativa si falla la POC |
| Keycloak | Descartado para el curso: las passkeys quedarían en su configuración. Se menciona como alternativa empresarial |
| Blazor WebAssembly separado / SPA con tokens en el navegador | Descartados (ADR 0001) |
| SQLite, EF Core | SQLite propuesto: no requiere servidor en ningún sistema operativo |
| Pruebas | xUnit para unitarias e integración; Playwright con TypeScript para E2E, con autenticador virtual. bUnit opcional |
| Git y GitHub | Base de trabajo; configurar repositorio dedicado |
| Entorno del instructor | macOS Apple Silicon, con las herramientas de desarrollo en contenedores cuando sea posible. La POC usa el .NET 10 instalado en la Mac; si la demostración corre en un devcontainer (validando también Cursor) o con el SDK instalado se decide después de la POC. Mailpit corre siempre en Docker |
| Entorno de los estudiantes | Devcontainer recomendado, que funciona igual en los tres sistemas; README con instalación nativa para Windows, macOS y Linux, sin verificar en cada sistema |
| CI | Sin CI en el laboratorio: todo corre en local y el repositorio solo guarda el código. La CI se explica en la teoría |

**Mini app de passkeys (generación en vivo).** Se genera en clase con tres prompts mientras el instructor explica. Muestra que con IA una app así sale en minutos; CryptoLab muestra lo que le falta para un banco.
- Funciones: un usuario por defecto que entra con usuario y contraseña (sin TOTP); registrar una passkey después de entrar; iniciar sesión con la passkey sin escribir el usuario (credencial descubrible).
- Stack: Node, Express, express-session y SimpleWebAuthn (servidor y navegador). Contraseña con scrypt de `node:crypto`. Datos en `data/users.json`, sin base de datos: se abre en clase para mostrar que el servidor solo guarda la clave pública. El challenge vive en la sesión, en memoria.
- Formato visual con el skill `frontend-design` de Anthropic, que se lee en clase antes de copiarlo a `.claude/skills/`: un skill es texto que el agente obedece y se revisa como cualquier dependencia.
- Corre con `npm start` desde la terminal del editor, en `http://localhost:3000` (no `127.0.0.1`: el RP ID no puede ser una IP). Se ensaya con el mismo navegador de la clase y después se borran las passkeys de prueba.
- Repositorio aparte (`passkey-demo/`), que también reciben los estudiantes, con los prompts en `prompts/`. Punto de partida en la etiqueta `demo-inicio` (dependencias fijadas e instaladas con su lockfile, un `CLAUDE.md` corto y el skill descargado sin instalar); resultado del ensayo en `demo-final`.
- Prioridades. Imprescindible: el recorrido completo y la etiqueta de respaldo. Si da el tiempo: un prompt de revisión de seguridad que sirva de puente a CryptoLab. Solo documentado: autocompletado de passkeys y desactivar la contraseña.

Evaluar mantenimiento, licencias, compatibilidad, documentación, riesgos y complejidad. Registrar versiones exactas en configuración y lockfiles cuando corresponda.

## 6. Gobernanza y Spec-Driven Development
Principios propuestos para ratificar: Security by Design, Least Privilege, Specification Before Implementation, Testable Requirements, Human Accountability, Simplicity y Evidence-Based Validation. Principios orientan; rules concretan; AGENTS.md dirige al agente a fuentes aprobadas; skills describen procedimientos; hooks ejecutan acciones por eventos; MCP expone herramientas; permisos y sandbox restringen técnicamente. No son conceptos intercambiables ni todos los clientes los implementan igual.

Flujo: entrevista → requisitos e historias de usuario → criterios de aceptación → evaluación tecnológica → ADR y arquitectura → threat model (STRIDE, límites de confianza, flujos) y casos de abuso → contratos → plan de tareas → implementación → pruebas → revisión humana. No introducir dependencias, cambios de arquitectura o alcance sin aprobación. No inventar resultados de pruebas. La evaluación de arquitectura (ADR 0001) se adelantó a la entrevista formal; el ADR se revisa contra los requisitos aprobados.

## 7. Separación de agentes (acordada)
| Rol | Responsabilidad y límite |
|---|---|
| Arquitectura | Requisitos, ADR, contratos; no aprobar sus propios cambios |
| Frontend | UI según contrato aprobado |
| Backend | API, persistencia y autenticación |
| Frontend Tester | UI/E2E; no modificar código funcional para ocultar fallos; el healer de Playwright solo corrige locators, nunca aserciones |
| Backend Tester | Unitarias/integración y casos negativos |
| Security | Revisar código, threat model, evidencias y hallazgos |
| Security Triage local | Explicar hallazgos seleccionados, sin escritura de código ni herramientas externas |
| Humano | Aprobar decisiones, cambios y merges |

Usar ramas/worktrees independientes y contratos compartidos; worktrees no son sandboxes. Separar permisos y tareas, evitar autoaprobación. Codex, Claude Code y Cursor son candidatos para desarrollo remoto; verificar capacidades de cada harness. No exigir que todos los roles sean procesos simultáneos.

## 8. Integraciones seguras (acordado como enfoque)
GitHub, Semgrep y Snyk (no SendGrid como herramienta de seguridad). MCP para consultas interactivas; CLI para escaneos automáticos; API/SDK para funciones de aplicación o integraciones justificadas. No introducir servicios externos innecesarios.

Probar Docker Desktop MCP Toolkit como gateway local con perfil cryptolab, servidores evaluados, versiones fijadas cuando sea posible, herramientas permitidas explícitamente y logging sin secretos. Verificar disponibilidad, aislamiento y compatibilidad real; los perfiles no garantizan separación de identidades. No habilitar Dynamic MCP sin aprobación. No montar Docker socket, HOME ni credenciales globales en servidores no confiables. Limitar filesystem y red. Aislar también al agente: el gateway no evita que un agente con shell libre lo eluda.

Credenciales: OAuth de alcance limitado cuando proceda, token granular con expiración o API key específica. GitHub: repositorio de laboratorio, lectura de contents/issues/PR inicialmente, sin administración ni workflows; escritura solo con aprobación y necesidad demostrada. Secret Store de Docker para MCP; Keychain o gestor dedicado para aplicaciones/scripts; secretos CI o federación OIDC cuando esté soportada. Nunca en prompts, Git, logs, frontend ni variables globales compartidas. .NET User Secrets no cifra y no constituye un vault. No usar credenciales empresariales. Revocar tras laboratorio. Probar acceso autorizado, denegación de escritura y repositorios ajenos, revocación y tratamiento de contenido no confiable. No realizar operaciones destructivas reales.

Excepción del laboratorio: la clave maestra de la semilla TOTP y el pepper van en archivos `.key` aparte, fuera de la base de datos y de Git, solo para mostrar el patrón; en producción irían en un KMS o un HSM (bitácora). Las claves de firma de OpenIddict y el anillo de Data Protection son efímeros en el laboratorio (requisitos RS-57 y RS-58). No desplegar inicialmente AgentGateway, Obot, OpenBao ni LiteLLM; mencionarlos como alternativas empresariales. No requerir LLM Gateway adicional para el laboratorio. Verificar documentación oficial antes de configurar.

## 9. Automatización de seguridad (enfoque aprobado; eventos exactos pendientes de POC)
| Evento | Control candidato | Comportamiento |
|---|---|---|
| Agent Hook PostToolUse o equivalente | Semgrep rápido sobre cambios | Informativo; compatibilidad por cliente |
| Git pre-commit | Gitleaks sobre cambios preparados | Bloqueante local |
| Git post-commit | Semgrep CLI sobre snapshot del SHA | Asíncrono, informativo |
| Pull Request | SAST, SCA, secretos, pruebas | Checks obligatorios protegidos (solo teoría: sin CI en el laboratorio) |
| Push a main tras merge | Escaneo completo, SARIF, SBOM | Evidencia del commit final (solo teoría) |
| Nightly | Reevaluación de dependencias | Opcional / posterior |

Post-merge local no equivale a merge remoto; usar CI para este último. Hooks locales son modificables y no sustituyen controles independientes. Reutilizar scripts, fijar versiones/reglas, evitar duplicación, limitar concurrencia y registrar errores. Escanear snapshot inmutable del commit, asociar SHA, versión de herramienta/reglas, fecha, estado y reporte. Distinguir fallo de escaneo de ausencia de hallazgos. Proteger configuración CI, reglas y ramas. No dejar al LLM decidir bloqueos. Semgrep CE, Gitleaks, NuGet Audit como candidatos base; Snyk, Trivy, Syft, ZAP y Burp para complementar según alcance. Evaluar cobertura C# y licencias; no asumir equivalencia entre motores. SARIF/JSON y SBOM sin secretos, acceso y retención controlados; firma/attestation opcional si aporta valor.

## 10. Modelos locales e híbridos (acordado)
Demostración real de Security Triage local: commit → escaneo asíncrono → SARIF/JSON → seleccionar y minimizar hallazgos → API local → reporte Markdown por SHA → revisión humana. No modificar código, acceder a credenciales, ejecutar comandos ni hacer commits. Tratar snippets y reportes como datos no confiables; validar salida estructurada, limitar tamaño y tiempo, registrar modelo/versión, no ocultar hallazgos originales. Si falla el modelo, conservar reporte del scanner y continuar revisión manual. Una llamada simple a un LLM no es necesariamente un agente autónomo; explicar la diferencia.

Ollama preferido para automatización; LM Studio como alternativa gráfica. API en loopback (127.0.0.1), inferencia realmente local, sin fallback cloud automático, sin herramientas ni red externa para el proceso de triage cuando sea viable. Verificar que el runtime no usa modelos remotos. Modelo candidato Qwen3 8B/14B, Qwen3-Coder 30B-A3B o Gemma 3 12B; elegir tras medir calidad, latencia y memoria en Mac M5 64 GB. Script C# o Python pendiente. Evaluar integración con OpenCode/Codex CLI u otros clientes como demostración secundaria; no asumir compatibilidad directa de Cursor/Claude Code.

Solo teoría: Amazon Bedrock (servicio gestionado de modelos), NVIDIA NIM (microservicios de inferencia desplegables, también disponibles mediante servicios NVIDIA API Catalog), proveedores cloud y endpoints compatibles. NIM no es equivalente exacto a Bedrock; distinguir servicio gestionado, runtime y hosting. No desplegar ni contratar estos servicios para el curso. Local no implica seguro: prompt injection, alucinaciones, acceso a datos y exfiltración mediante herramientas siguen siendo riesgos.

## 11. Estructura propuesta del repositorio
```text
cryptolab/
  CRYPTOLAB-MASTER-PLAN.md
  README.md                     # incluye la instalación nativa por sistema operativo
  AGENTS.md
  .editorconfig
  global.json                   # fija el SDK de .NET 10
  .devcontainer/
  docs/
    decision-log.md
    principles.md
    requirements.md
    user-stories.md
    technology-assessment.md
    architecture.md
    adr/
    poc/
    threat-model.md
    abuse-cases.md
    security-requirements.md
    agent-security.md
    secrets-management.md
    local-llm.md
    implementation-plan.md
    test-plan.md
    security-testing.md
  agents/                       # roles y límites
  skills/                       # SKILL.md; adaptar a cada cliente
  prompts/                      # prompts y transcripts usados, en orden
  config/models.example.yaml
  openapi.yaml                  # contrato de la API de cuentas y transferencias
  src/CryptoLab.Identity/       # servidor de identidad: OpenIddict + Identity
  src/CryptoLab.Web/            # Blazor Web App (BFF)
  src/CryptoLab.Api/            # API de cuentas y transferencias
  tests/                        # xUnit: unitarias e integración
  tests/e2e/                    # Playwright con TypeScript
  .githooks/
  .pre-commit-config.yaml
  security/
    mcp/                        # servidores, permisos, perfil de ejemplo
    rules/
    scripts/                    # scan-fast, scan-background, scan-full, triage
    prompts/security-triage.md
    reports/                    # fuera de Git si contienen datos sensibles
```
Estructura orientativa; no crear archivos vacíos sin función. Configuraciones de agentes y hooks específicas por cliente tras verificar documentación. Material docente y solucionario separados del repositorio que se comparte con los estudiantes.

## 12. Validación y preparación de clase
Pruebas positivas y negativas: challenge consumido/replay, origin/RP ID incorrectos, firma alterada, registro sin autorización, eliminación de credencial, sesiones y revocación, transferencia desde una cuenta ajena. Passkeys no impiden por sí solas robo de sesión. Usar laboratorio autorizado, datos ficticios y Burp/ZAP cuando proceda. Verificar build limpio, pruebas, instalación reproducible, HTTPS local, compatibilidad navegador/autenticador, escaneos, permisos MCP y triage local. Preparar reportes de ejemplo etiquetados como simulados, copias offline y tags de recuperación. El instructor debe poder continuar si falla internet, modelo o compilación.

## 13. Próximos pasos y decisiones pendientes
1. Preparar el entorno .NET 10 nativo en la Mac: SDK, editor, NuGet, HTTPS, Node y Playwright.
2. Entrevista formal de requisitos en Claude Code, con el prompt de la diapositiva "El punto de partida: un prompt y una entrevista"; generar `requirements.md` y `user-stories.md` y guardar el transcript en `prompts/`.
3. POC de passkeys de Identity en el servidor OpenIddict, condición del ADR 0001; resultado en `docs/poc/`.
4. Threat model con STRIDE sobre los límites navegador → web, web → servidor de identidad y web → API; casos de abuso.
5. Contratos (`openapi.yaml`, registro de clientes OIDC) y plan de tareas.
6. Configurar agentes en el repositorio: AGENTS.md con las reglas de comentarios, rules, skills y hooks.
7. POC Docker MCP, credenciales dedicadas, permisos y aislamiento; seleccionar servidores reales.
8. POC hooks y escaneo asíncrono por SHA; definir cola y reportes.
9. POC Ollama/LM Studio y triage; seleccionar modelo y script.
10. Implementar por tareas aprobadas, revisar y probar; devcontainer y README de instalación nativa.
11. Mini app de passkeys: punto de partida, prompts, ensayo con tiempos medidos y etiquetas `demo-inicio` y `demo-final`.
12. Revisar la presentación: ajustar el bloque 3 con la evidencia real, decidir qué diapositivas quedan como consulta, ensayar la clase y preparar el examen de 20 preguntas y su solucionario.

No se han ejecutado estas POC ni verificado herramientas en este documento. No interpretar propuestas como resultados de pruebas.

## 14. Referencias para validar durante las POC
- https://docs.docker.com/ai/mcp-catalog-and-toolkit/
- https://github.com/github/github-mcp-server
- https://semgrep.dev/docs/
- https://docs.ollama.com/
- https://lmstudio.ai/docs/
- https://aws.amazon.com/bedrock/
- https://developer.nvidia.com/nim
- https://learn.microsoft.com/aspnet/core/security/authentication/passkeys/
- https://learn.microsoft.com/aspnet/core/blazor/security/blazor-web-app-with-oidc
- https://documentation.openiddict.com/
- https://playwright.dev/docs/test-agents
- https://www.w3.org/TR/webauthn-3/
- https://www.rfc-editor.org/rfc/rfc9700.html
- https://www.rfc-editor.org/rfc/rfc10017.html
- https://www.rfc-editor.org/rfc/rfc8252.html

## Historial de cambios
- **0.7 · 3 de diciembre de 2026:** generar código en vivo pasa a ser requisito del curso; se cumple con la mini app de passkeys (§2, §4, §5 y §13). Estado actualizado: implementación en curso (paso 8).
- **0.6 · 30 de noviembre de 2026:** se quita la CI: todo corre en local (§5, §9, §11, §12 y §13). Estado tras el paso 5.
- **0.5 · 30 de noviembre de 2026:** estado tras el threat model (paso 4); §8, claves efímeras de OpenIddict y de Data Protection.
- **0.4 · 30 de noviembre de 2026:**
  - Entorno del instructor: se quita "la demostración corre de forma nativa", que contradecía la bitácora. Contenedores cuando sea posible; devcontainer o SDK instalado se decide después de la POC; Mailpit en Docker.
  - §8: excepción de las claves en archivos `.key` en el laboratorio.
  - Estado actualizado tras la POC 0001. §13 cita la diapositiva del prompt por su título, porque los números cambian.
- **0.3 · 29 de noviembre de 2026:**
  - Se quita Linux CachyOS: el entorno del instructor es solo macOS.
  - La práctica pasa a ser una demostración del instructor, sin retos; los estudiantes reciben el repositorio completo en lugar de un Starter.
  - Examen: 20 preguntas.
  - Arquitectura según el ADR 0001: servidor de identidad con OpenIddict, web como BFF y API aparte. Keycloak, la SPA y Blazor WebAssembly separado quedan descartados.
  - Pruebas E2E en TypeScript.
  - Entorno de los estudiantes: devcontainer, instalación nativa y CI con matriz.
  - Regla de comentarios en el código.
  - Se agregan la bitácora de decisiones y la estructura de repositorio con tres proyectos.
- **0.2 · 24 de noviembre de 2026:** versión anterior.
