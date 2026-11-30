# Prompt 01: entrevista de requisitos

Etapa: `stage-01-requirements`. Se ejecuta en Claude Code, desde la raíz del repositorio.

---

## Rol

Actúa como arquitecto de software y entrevistador de requisitos.

## Contexto que debes leer antes de preguntar

1. `CRYPTOLAB-MASTER-PLAN.md`: el plan maestro del curso y del proyecto.
2. `docs/decision-log.md`: lo que ya está decidido, propuesto, pendiente o descartado.
3. `docs/adr/0001-web-and-api-architecture.md`: la arquitectura aceptada.

CryptoLab es la aplicación de laboratorio de un curso de desarrollo seguro. Simula un banco y solo usa datos ficticios. Arquitectura aceptada: servidor de identidad (OpenIddict con ASP.NET Core Identity), web Blazor Web App como BFF y API de cuentas y transferencias, sobre .NET 10.

## Qué no se reabre

- Lo marcado como **Decidido** en la bitácora no se vuelve a preguntar.
- Si una respuesta mía contradice algo decidido, detente, señálalo y pregúntame cómo seguir.
- Lo marcado como **Propuesto** sí se confirma o se ajusta en esta entrevista.

## Temas que debe cubrir la entrevista

1. **Usuarios y alta:** quién usa la app, cómo se crea un usuario (registro abierto o usuarios precargados), y qué datos ficticios se precargan.
2. **Inicio de sesión con contraseña y TOTP:** política de contraseñas, alta del TOTP, bloqueo por intentos fallidos y límite de intentos.
3. **Passkeys:**
   - cuándo se registra la primera passkey;
   - si un usuario puede tener varias y cómo se nombran;
   - quién puede eliminarlas y con qué confirmación;
   - verificación de usuario;
   - atestación;
   - RP ID.
4. **Recuperación:** qué pasa si el usuario pierde su única passkey o su TOTP.
5. **Sesión:** tiempo de inactividad y duración máxima; qué la revoca (cerrar sesión, cerrar todas, eliminar una passkey, cambiar la contraseña).
6. **Cuentas y transferencias:**
   - cuántas cuentas tiene cada usuario y su saldo inicial;
   - moneda;
   - transferencias a cuentas propias y de terceros;
   - validaciones (monto, saldo, límite por operación y diario);
   - idempotencia y concurrencia;
   - historial de movimientos.
7. **Reautenticación:** desde qué monto se pide la passkey otra vez.
8. **Datos sensibles y secretos:** qué dato se cifra en reposo, dónde vive el pepper y cómo se rota.
9. **Auditoría y registros:** qué eventos se registran y qué nunca debe aparecer en un log.
10. **Requisitos no funcionales:** idioma, navegadores y autenticadores soportados, ejecución local, accesibilidad.
11. **Demostración en clase:** qué escenarios, incluidos los ataques que fallan, deben poder mostrarse.
12. **Fuera de alcance:** confirmar lo que no se construye (app móvil, SAML, envío real de correo o SMS, pagos reales).

## Reglas

- Entrevístame antes de proponer nada, con **una pregunta a la vez**.
- Cuando haya opciones, preséntalas, recomienda una y explica por qué en una o dos líneas.
- Si algo no está definido, pregunta. No lo supongas.
- No escribas código ni instales nada. No agregues dependencias.
- No modifiques el plan maestro, la bitácora ni el ADR. Si algo debería cambiar en ellos, anótalo en la sección de pendientes de `docs/requirements.md`.
- Documentación en español; identificadores en inglés.
- Al terminar las preguntas, muéstrame un resumen y **espera mi aprobación** antes de escribir los archivos.

## Entregables

### `docs/requirements.md`

- **Requisitos numerados:** funcionales (`RF-01`, …), no funcionales (`RNF-01`, …) y de seguridad (`RS-01`, …).
- **Por cada requisito:** descripción, prioridad (Debe, Debería, Podría), origen (el número de pregunta de la entrevista o el documento) y estado (Aprobado o Pendiente).
- **Secciones finales:**
  - preguntas abiertas;
  - fuera de alcance;
  - cambios sugeridos al plan maestro, la bitácora o el ADR 0001.

### `docs/user-stories.md`

- **Formato:** cada historia como "Como… quiero… para…", con su identificador (`US-01`, …) y los requisitos que cubre.
- **Criterios de aceptación:** en formato Dado / Cuando / Entonces.
- **Casos negativos:** cada historia de autenticación, sesión o transferencias incluye al menos uno; por ejemplo, transferir desde una cuenta ajena o reenviar una respuesta de passkey.

## Cierre

Cuando yo apruebe, escribe los dos archivos. Después dame una lista de lo que quedó pendiente y de los requisitos que afectan al ADR 0001.
