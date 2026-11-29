# Bitácora de decisiones de CryptoLab

Registro de lo que se discute y decide durante la preparación del curso y de la aplicación.

- **Decisiones de arquitectura:** van en un ADR en `docs/adr/` y aquí se enlazan.
- **El resto de decisiones:** queda en esta tabla.
- **Estados posibles:**
  - **Decidido:** el instructor lo aprobó.
  - **Propuesto:** está planteado y espera aprobación.
  - **Pendiente:** falta decidir.
  - **Descartado:** se evaluó y no se usa.

## Dónde estamos en el proceso

| Paso | Estado | Evidencia |
|---|---|---|
| 1. Entrevista y alcance | En curso. El alcance se discutió en conversación; falta la entrevista formal con el prompt de la diapositiva 101. | `docs/requirements.md` (pendiente) |
| 2. Historias de usuario y criterios de aceptación | Pendiente | `docs/user-stories.md` |
| 3. Evaluación tecnológica y ADR | ADR 0001 aceptado; falta la POC | [ADR 0001](adr/0001-web-and-api-architecture.md) |
| 4. Threat model y casos de abuso | Pendiente | `docs/threat-model.md` |
| 5. Contratos y plan de tareas | Pendiente | `openapi.yaml`, `docs/implementation-plan.md` |
| 6. Implementación con agentes | Pendiente | ramas, PR, etiquetas `stage-*` |
| 7. Pruebas y revisión de seguridad | Pendiente | `docs/test-plan.md`, reportes |

La evaluación de arquitectura se adelantó a la entrevista formal. Cuando los requisitos estén aprobados, el ADR 0001 se revisa contra ellos.

## Decisiones

| Fecha | Tema | Decisión | Estado |
|---|---|---|---|
| 2026-11-28 | Práctica | La práctica es una demostración del instructor de cómo se construye la app con IA. Los estudiantes reciben el repositorio completo. | Decidido |
| 2026-11-28 | Práctica | No hay retos ni misiones para los estudiantes. | Decidido |
| 2026-11-28 | Evaluación | 20 preguntas de selección múltiple, ya reflejadas en la presentación. | Decidido |
| 2026-11-28 | Presentación | Las diapositivas que no alcancen a verse quedan como material de consulta. El "modo clase" se evalúa después de ensayar. | Pendiente |
| 2026-11-28 | Alcance | Base funcional: inicio de sesión con passkey, inicio de sesión con contraseña y OTP, contraseña con hash, sal y pepper, manejo de sesión, y transferencia validada en el servidor (cuenta, monto, saldo). | Propuesto por el instructor |
| 2026-11-28 | Alcance | OTP con app autenticadora (TOTP), que ya viene en Identity, en vez de SMS o correo. | Propuesto |
| 2026-11-28 | Alcance | Extras sugeridos: pedir la passkey otra vez para montos altos, gestionar passkeys con cierre de las demás sesiones, límite de intentos, un dato cifrado en reposo. | Propuesto |
| 2026-11-28 | Alcance | Transferencias con clave de idempotencia, control de concurrencia y registro de auditoría. | Propuesto |
| 2026-11-28 | Alcance | OIDC, SAML y webhooks solo en la teoría. | Propuesto |
| 2026-11-28 | Sesión | Sesión con estado, para poder revocarla de inmediato. En ASP.NET Core, la cookie es sin estado por defecto: hace falta `SessionStore` (`ITicketStore`). | Propuesto |
| 2026-11-28 | Pruebas | Playwright para las pruebas E2E, con un autenticador virtual para las passkeys. xUnit para las pruebas unitarias y de integración. | Decidido (Playwright) |
| 2026-11-29 | Pruebas | Las pruebas E2E se escriben en TypeScript, para poder mostrar los agentes de Playwright. | Decidido |
| 2026-11-28 | Pruebas | Si se usa el healer de Playwright, solo puede corregir locators, nunca aserciones. | Propuesto |
| 2026-11-29 | Arquitectura | Debe ser un patrón reconocido en la industria, no una combinación hecha solo para la clase. | Decidido (criterio) |
| 2026-11-29 | Arquitectura | Keycloak no se usa en el curso: las passkeys quedarían en su configuración y no en el código. | Decidido |
| 2026-11-29 | Arquitectura | SPA con tokens en el navegador (B pura). | Descartado |
| 2026-11-29 | Arquitectura | BFF con un JWT emitido por la propia web: no es el patrón estándar. | Descartado |
| 2026-11-29 | Arquitectura | B con BFF y OpenIddict: servidor de identidad propio (OpenIddict con Identity, passkeys y TOTP), web Blazor como BFF y API aparte. Ver [ADR 0001](adr/0001-web-and-api-architecture.md). | Decidido, condicionado a la POC |
| 2026-11-29 | Arquitectura | Las passkeys viven en el servidor de identidad; el RP ID es su dominio. | Decidido |
| 2026-11-29 | Código | El código debe estar bien comentado y explicar las cosas. Ver "Reglas para el código". | Decidido |
| 2026-11-29 | Arquitectura | La app móvil no se construye, pero la API se diseña para poder atenderla. | Propuesto |
| 2026-11-29 | POC | Antes de construir, una POC corta y desechable, en una rama `poc/`, que pruebe la combinación exacta: passkeys de Identity (.NET 10) en la página de inicio de sesión del servidor OpenIddict, regreso a `/connect/authorize`, claims del token (incluido cómo se autenticó el usuario), RP ID con la web y el servidor de identidad en puertos distintos, y Playwright con el autenticador virtual a través de las redirecciones. Cada pieza está documentada por separado, pero la combinación no. El resultado queda en `docs/poc/`. | Propuesto |
| 2026-11-29 | Entorno | El entorno del instructor es solo la Mac. Hay que corregir el plan maestro, que menciona también Linux CachyOS. | Decidido |
| 2026-11-29 | Entorno | Para los estudiantes (sistema operativo desconocido): devcontainer como camino recomendado, README con la instalación nativa para Windows, macOS y Linux como alternativa, y CI con matriz Ubuntu, Windows y macOS para comprobar que compila y que las pruebas pasan en los tres. | Decidido |
| 2026-11-29 | Entorno | La demostración en clase corre de forma nativa en la Mac (Touch ID, menos piezas en vivo). El devcontainer queda de respaldo. | Propuesto |
| 2026-11-29 | Entorno | SQLite como base de datos, porque no requiere servidor en ningún sistema operativo. | Propuesto |
| 2026-11-29 | Entorno | Se mantiene .NET 10 (LTS), fijado con `global.json` (`10.0.100` con `rollForward: latestFeature`): usa la 10.0.x más reciente instalada y nunca la 11. .NET 11 (STS) salió el 10 de noviembre de 2026. En la Mac quedaron instaladas la 10.0.404 y la 11.0.100. | Decidido |
| 2026-11-29 | Entorno | Entorno de la Mac verificado: .NET SDK 10.0.404, certificado HTTPS de desarrollo confiable (válido hasta el 2027-11-29), Node 22 y npm 10. Pasos en el README. | Decidido |
| 2026-11-29 | Plan maestro | Versión 0.3: se quita CachyOS y se reflejan las decisiones aprobadas. | Decidido |

## Reglas para el código

Decididas el 2026-11-29. Se trasladan a `AGENTS.md` y a las rules de cada agente cuando se configure el repositorio.

1. **Idioma.** Los comentarios van en español y los identificadores en inglés.
2. **El porqué, no el qué.** El comentario explica por qué el código es así, no repite lo que ya dice la línea.
3. **Cada decisión de seguridad lleva su comentario.** Qué protege, qué ataque evita y dónde se explica: la diapositiva del curso, el RFC o la guía de OWASP. Por ejemplo: por qué se compara en tiempo constante, por qué la cookie es `HttpOnly`, por qué se valida `aud`.
4. **Los valores de seguridad llevan su fuente.** Iteraciones, tiempos de sesión, tamaños de clave o límites de intentos se documentan con el valor y de dónde sale.
5. **Documentación XML.** Las clases y los métodos públicos llevan comentarios `///`, con `<summary>` y, cuando hace falta, `<remarks>` con la explicación.
6. **Encabezado por archivo.** Cada archivo empieza con un comentario breve: qué hace y qué parte del flujo cubre (registro de passkey, canje del código, validación de la transferencia).
7. **Pruebas que se explican solas.** Cada prueba negativa describe en un comentario el ataque que simula y qué debe pasar.
8. **Sin comentarios vacíos.** Nada de comentarios obvios ni código comentado; si algo se deja a medias, se marca con `TODO` y un issue.
