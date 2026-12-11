# Requisitos de CryptoLab

- **Versión:** 1.6 · 7 de diciembre de 2026. RS-46 dice lo que ya hace el código: la auditoría también la protegen los triggers de cada base, y quien tiene acceso directo a la base puede saltárselos. No cambia el comportamiento.
- **Versión 1.5** · 7 de diciembre de 2026. Ningún componente envía correo: se retira el buzón (decisión del 2026-12-07). RNF-10 ya no levanta un contenedor; RNF-12 deja de pedir captura de correo. La recuperación es con códigos y TOTP.
- **Versión 1.4** · 5 de diciembre de 2026. Incorpora las decisiones del instructor sobre el [threat model](threat-model.md) 0.5 (tarea S03): RS-14 liga la reautenticación a la sesión y a la acción, RS-01 pasa a Imprescindible, RF-14 y RF-17 anotan lo que ya hizo S01, el requisito nuevo RS-63 y la limitación RS-64. Las correcciones son la tarea S04 de [`implementation-plan.md`](implementation-plan.md).
- **Versión 1.3** · 30 de noviembre de 2026. Responde las preguntas abiertas de diseño 6 a 12, 14, 15 y 17 a 19 (paso 5, [`prompts/03-design-contracts.md`](../prompts/03-design-contracts.md)). No cambia ningún requisito.
- **Versión 1.2** · 30 de noviembre de 2026. Incorpora las decisiones del [threat model](threat-model.md) 0.4, aprobadas por el instructor: RF-22, RS-12, RS-14, RS-19, RS-22, RS-24, RS-35, RS-38, RS-51, RNF-10, los requisitos nuevos RS-53, RS-54 y RS-56 a RS-58, las limitaciones RS-59 a RS-62 y las preguntas 17 a 19. RS-55 no se usa: la CSP completa se descartó.
- **Versión 1.1** · 30 de noviembre de 2026. Incorporó los resultados de la [POC 0001](poc/0001-passkeys-openiddict.md): RF-09, RF-11, RS-03, RS-10, RS-12, RS-14, RS-21, RS-22, RS-23, RS-24 y las preguntas de la POC.
- **Estado:** aprobado por el instructor el 30 de noviembre de 2026, después de revisar este documento (etapa `stage-01-requirements`). Los cambios de la versión 1.2 los decidió el instructor al revisar el threat model, el mismo día; los de la 1.4, al aprobar S03, el 5 de diciembre de 2026.
- **Origen:** entrevista con el agente en Claude Code, con el prompt [`prompts/01-requirements-interview.md`](../prompts/01-requirements-interview.md).
- **Relacionado:** [plan maestro](../CRYPTOLAB-MASTER-PLAN.md), [bitácora de decisiones](decision-log.md), [ADR 0001](adr/0001-web-and-api-architecture.md), [historias de usuario](user-stories.md), [POC 0001](poc/0001-passkeys-openiddict.md), [ADR 0002](adr/0002-logout-propagation.md), [threat model](threat-model.md), [casos de abuso](abuse-cases.md).

CryptoLab es la aplicación de laboratorio del curso. Simula un banco y solo usa datos ficticios. Tiene tres componentes, según el ADR 0001:

- servidor de identidad (OpenIddict con ASP.NET Core Identity);
- web Blazor Web App como BFF;
- API de cuentas y transferencias.

Todos corren sobre .NET 10.

## Cómo leer este documento

**Identificadores:**

- `RF`: requisitos funcionales;
- `RNF`: requisitos no funcionales;
- `RS`: requisitos de seguridad;
- `S`: supuestos.

**Prioridad.** El instructor reemplazó la escala Debe, Debería y Podría del prompt por tres niveles, que reflejan que la práctica es una demostración de 50 minutos:

| Nivel | Significado |
|---|---|
| **Imprescindible** | Se muestra en la demostración, o hace falta para que lo que se muestra sea seguro. Si no se ve en pantalla, el requisito trae una línea *Sin verse:* con la razón. |
| **Si da el tiempo** | Se implementa después de todo lo imprescindible. |
| **Solo documentado** | Se explica en la teoría, o queda documentado como limitación o mejora. No se implementa. |

**Origen:** `P-n` es la pregunta *n* de la entrevista. `Resumen` se refiere al ajuste hecho al aprobar el resumen final. También pueden aparecer documentos.

**Estado:**

- **Aprobado:** el instructor lo aprobó.
- **Pendiente:** depende de una POC o de una decisión posterior, indicada en el requisito.

Los valores numéricos (tiempos, límites, umbral, saldos) se leen de la configuración, y el perfil de demostración puede cambiarlos sin tocar el código. Los valores que se dan aquí son los de partida. Las versiones de las dependencias y las comprobaciones hechas en el código fuente de Identity están registradas en la bitácora, con su fuente.

## Supuestos

El instructor pidió aplicar la opción simple y correcta en lo que quedaba por preguntar, y anotarla aquí como supuesto.

| Id | Supuesto | Origen |
|---|---|---|
| S-1 | La base de datos es SQLite, con EF Core, porque no requiere servidor en ningún sistema operativo. Cada componente que persiste datos (el servidor de identidad y la API) tiene su propia base. | Bitácora (Propuesto), Resumen |
| S-2 | Las demostraciones de clase salen de los casos negativos aprobados en la entrevista. Están listadas en la sección "Demostración en clase". | Resumen |
| S-3 | "Fuera de alcance" junta lo que se fue descartando durante la entrevista, con su razón. | Resumen |
| S-4 | El healer de Playwright solo puede corregir locators, nunca aserciones. | Bitácora (Propuesto), Resumen |
| S-5 | Criterio de prioridad: es **Imprescindible** lo que se muestra en la demostración, o lo que hace falta para que eso sea seguro, sin inflar la lista. | Resumen |
| S-6 | La app móvil no se construye, pero la API se diseña para poder atenderla, como describe el ADR 0001. | Bitácora (Propuesto), plan maestro §5 |
| S-7 | Los saldos de `dora` son USD 1.000 en la corriente y USD 0 en el ahorro. Ninguna demostración depende de ellos. | Revisión del instructor |

## Requisitos funcionales

### Usuarios y alta

| Id | Requisito | Prioridad | Origen | Estado |
|---|---|---|---|---|
| RF-01 | **Usuarios precargados.** El *seed* de desarrollo crea cuatro usuarios con correos `@cryptolab.test` ya confirmados, contraseña y dos cuentas cada uno (ver RF-24). <br>- `ana`, `bruno` y `carla` tienen el TOTP activo, con un secreto fijo de laboratorio. El secreto fijo es ficticio, solo se carga en desarrollo y está documentado como tal. `bruno` recibe las transferencias y es la víctima en el ataque de cuenta ajena; `carla` se usa para el bloqueo y la carrera de concurrencia. <br>- `dora` tiene contraseña pero **no tiene TOTP**: sirve para mostrar la activación con el QR (RF-12). Al volver al estado inicial (RF-02), queda otra vez sin TOTP. | Imprescindible | P1, P2, P24 (saldos), revisión del instructor | Aprobado |
| RF-02 | **Estado inicial reproducible.** El *seed* deja siempre los mismos datos, y hay una forma documentada de volver al estado inicial antes de clase o entre ensayos. El mecanismo se decide en el diseño. | Imprescindible | P24 (saldos) | Aprobado |
| RF-03 | **Registro abierto.** El usuario se registra con un correo del dominio `.test` y una contraseña, y activa el TOTP para recibir los códigos de recuperación (RF-12). La cuenta no queda activa hasta que se confirma el TOTP. Ningún componente envía correo (2026-12-07). | Si da el tiempo | P1, P3, P6, P13 | Aprobado |
| RF-04 | **Cuentas del usuario registrado.** Al activarse la cuenta se le crean una cuenta corriente con USD 2.000 y una de ahorro con USD 0 (valores de configuración). | Si da el tiempo | P17, P24 (saldos) | Aprobado |
| RF-05 | **Oferta de passkey después del alta.** Una vez activa la cuenta, se ofrece registrar una passkey, sin obligar. La oferta también exige reautenticación (RS-14). | Si da el tiempo | P6, P8 | Aprobado |

### Inicio de sesión

| Id | Requisito | Prioridad | Origen | Estado |
|---|---|---|---|---|
| RF-06 | **Página de inicio de sesión del servidor de identidad.** Ofrece dos caminos: passkey, o contraseña con TOTP. La web inicia el flujo de código con PKCE, y al terminar el servidor vuelve a `/connect/authorize`. | Imprescindible | ADR 0001, P5 | Aprobado |
| RF-07 | **Inicio de sesión con contraseña y TOTP.** La contraseña sola nunca da acceso: después de la contraseña siempre se pide el TOTP. | Imprescindible | P5, P6 | Aprobado |
| RF-08 | **Inicio de sesión con passkey.** Es un camino aparte y no pide TOTP, porque la verificación de usuario es obligatoria (RS-10). | Imprescindible | P5, P10 | Aprobado |
| RF-09 | **Inicio de sesión con código de recuperación.** En lugar del TOTP se puede usar contraseña con un código de recuperación (RF-13). El enlace de `LoginWith2fa` a `LoginWithRecoveryCode` debe conservar la URL de regreso a `/connect/authorize`: la plantilla de Identity la pone en la URL sin codificar y la pierde (POC 0001, prueba 1c). | Si da el tiempo | P13, P14, POC 0001 | Aprobado |

### Passkeys

| Id | Requisito | Prioridad | Origen | Estado |
|---|---|---|---|---|
| RF-10 | **Registrar y administrar passkeys.** Desde la gestión de la cuenta, el usuario registra passkeys (hasta 10), las ve en una lista con nombre y fecha de creación, les cambia el nombre y las elimina. Registrar y eliminar siguen la regla de las acciones sensibles (RS-14). Se puede eliminar la última, porque el usuario siempre tiene la contraseña con TOTP. Solo el dueño puede hacerlo: no hay rol de administrador. | Imprescindible | P7, P8 | Aprobado |
| RF-11 | **Nombre sugerido y datos extra de la passkey.** Al registrarla se propone un nombre según el AAGUID del autenticador (por ejemplo, "iCloud Keychain"), o "Passkey N" si el AAGUID no está en la lista o es todo ceros. La lista también muestra la fecha del último uso y si la passkey está sincronizada (*backup state*). Verificado en la POC 0001: con `attestation: none`, Safari y Chrome envían el AAGUID real (Apple Passwords, iCloud Keychain), no ceros, y los flags BE y BS. El AAGUID no viene firmado: el nombre es solo una sugerencia de interfaz, nunca un control. Por RNF-11, la lista de AAGUID iría copiada en el repositorio (por ejemplo, la lista comunitaria `passkeydeveloper/passkey-authenticator-aaguids`); es una dependencia nueva y queda pendiente de revisar su versión y su licencia. | Si da el tiempo | P7, P11, POC 0001 | Pendiente (versión y licencia de la lista de AAGUID) |

### TOTP y códigos de recuperación

| Id | Requisito | Prioridad | Origen | Estado |
|---|---|---|---|---|
| RF-12 | **Activar el TOTP.** Un usuario sin TOTP (`dora`, o quien termina el alta de RF-03) que escribe bien su contraseña es llevado a activarlo y no puede usar la app hasta terminar. La página muestra la clave de configuración en texto y un código QR con la misma clave, generado en el servidor como SVG con `Net.Codecrete.QrCodeGenerator` 3.2.1. La clave en texto se muestra siempre: sirve para pegarla en la misma computadora y la usan las pruebas E2E. El TOTP se activa solo después de que el usuario confirma un código válido. Al activarlo se entregan 10 códigos de recuperación de un solo uso, que se muestran una sola vez. | Imprescindible | P5 (1, 2, 7), revisión del instructor | Aprobado |
| RF-13 | **Uso de los códigos de recuperación.** Cada uso consume el código, avisa por correo, queda en la auditoría y muestra cuántos quedan; con 3 o menos se sugiere regenerarlos. Al entrar con un código, se muestra un aviso visible para reconfigurar el TOTP, sin obligar. El correo dice: "Si perdiste tu teléfono, reconfigura la app autenticadora; si no fuiste tú, cambia tu contraseña, porque alguien ya la conoce." | Si da el tiempo | P5 (7), P14 | Aprobado |
| RF-14 | **Regenerar los códigos de recuperación.** Sigue la regla de las acciones sensibles (RS-14) e invalida todos los códigos anteriores. *Desde la 1.4:* la página existe desde S01, con la reautenticación de RS-14; T23 conserva lo que falta (el aviso por correo de RS-17). | Si da el tiempo | P14, threat model 0.5 (H-21) | Aprobado |
| RF-15 | **Reconfigurar el TOTP.** El orden es: reautenticación (RS-14) → semilla nueva con su QR y su clave en texto → confirmación con un código de la semilla nueva → recién entonces se reemplaza la anterior. Si el usuario abandona a la mitad, la semilla anterior sigue activa. Se reemplaza la página `ResetAuthenticator` de la plantilla de Identity, que borra la semilla antes de configurar la nueva. | Si da el tiempo | P9 | Aprobado |
| RF-16 | **El TOTP no se puede desactivar.** Se quitan de la plantilla de Identity la página `Disable2fa` y el botón "Disable 2FA", y ninguna petición directa lo desactiva. *Sin verse:* si se pudiera desactivar, existiría un camino de inicio de sesión solo con contraseña, que es lo que la demostración dice que no existe. | Imprescindible | P9 | Aprobado |

### Recuperación y cambio de contraseña

| Id | Requisito | Prioridad | Origen | Estado |
|---|---|---|---|---|
| RF-17 | **Cambiar la contraseña** desde la gestión de la cuenta, con la regla de las acciones sensibles (RS-14). *Desde la 1.4:* la página existe desde S01, con la reautenticación de RS-14 y el conteo de fallos de RS-04; la política de RS-01 la aplica S04. T23 conserva lo que falta (el aviso por correo). | Si da el tiempo | P8, threat model 0.5 (H-21) | Aprobado |
| RF-18 | **"Olvidé mi contraseña".** No hay enlace por correo: ningún componente envía correo (2026-12-07). Quien conserva un segundo factor se recupera con TOTP, código de recuperación o passkey. Las reglas de seguridad están en RS-31. | Si da el tiempo | P13 | Aprobado |
| RF-19 | **Comando del instructor para quien lo perdió todo.** Un comando local elimina las passkeys, la semilla TOTP y los códigos de recuperación del usuario y cierra sus sesiones. No envía un enlace: ningún componente envía correo (2026-12-07). No fija ni muestra ninguna contraseña: el instructor nunca conoce la credencial. Queda en la auditoría. | Si da el tiempo | P13 | Aprobado |

### Reautenticación

| Id | Requisito | Prioridad | Origen | Estado |
|---|---|---|---|---|
| RF-20 | **Página de reautenticación.** Si el usuario tiene passkey, la ofrece primero, sin obligar. También acepta contraseña con TOTP, o contraseña con un código de recuperación. El TOTP y el código nunca se aceptan solos. Las reglas de seguridad están en RS-14 y RS-15. | Imprescindible | P8, P25 | Aprobado |

### Sesión

| Id | Requisito | Prioridad | Origen | Estado |
|---|---|---|---|---|
| RF-21 | **Cerrar sesión.** Cierra la sesión de la web y también la del servidor de identidad en ese dispositivo (RP-Initiated Logout), y revoca los refresh tokens de esa sesión. El siguiente "Iniciar sesión" pide credenciales. | Imprescindible | P16 | Aprobado |
| RF-22 | **"Cerrar las demás sesiones".** La sesión actual sigue activa en el servidor de identidad y se cierran todas las demás del usuario. En la web, la sesión actual también vuelve a pasar por el servidor de identidad, por la limitación de RS-22. | Si da el tiempo | P16 | Aprobado |
| RF-23 | **"Actividad reciente".** En la gestión de la cuenta, el usuario ve sus propios eventos de seguridad de la auditoría (RS-38 y RS-51), para detectar un acceso que no hizo. | Si da el tiempo | P29, Resumen | Aprobado |

### Cuentas y transferencias

| Id | Requisito | Prioridad | Origen | Estado |
|---|---|---|---|---|
| RF-24 | **Cuentas y saldos.** Cada usuario tiene una cuenta corriente y una de ahorro, en USD. Los números de cuenta son ficticios y no secuenciales. Saldos iniciales de los usuarios precargados: `ana` USD 15.000 y USD 5.000; `bruno` USD 800 y USD 200; `carla` USD 100 y USD 1.000; `dora` USD 1.000 y USD 0 (S-7). No existe ningún flujo para "agregar dinero": el dinero solo se mueve con transferencias. | Imprescindible | P17, P18, P24 (saldos) | Aprobado |
| RF-25 | **Ver las cuentas propias** con su saldo. | Imprescindible | P17 | Aprobado |
| RF-26 | **Transferencia entre cuentas propias.** El origen y el destino se eligen de una lista de las cuentas del usuario. Solo se valida el saldo: no hay límites ni reautenticación. | Imprescindible | P19, P20, P24 | Aprobado |
| RF-27 | **Transferencia a un tercero.** El usuario escribe el número de la cuenta de destino. Antes de confirmar ve un resumen con el titular enmascarado (por ejemplo, "Br*** T.") y confirma. Esa consulta del titular tiene un límite de frecuencia (RS-33). | Imprescindible | P19 | Aprobado |
| RF-28 | **Clave de idempotencia.** La BFF genera la clave (un UUID) al mostrar la pantalla de confirmación, no el navegador al enviar, y la manda a la API en `Idempotency-Key`. | Imprescindible | P21 | Aprobado |
| RF-29 | **Reautenticación por monto acumulado.** Una transferencia a un tercero pide reautenticación (RF-20) si las transferencias a terceros hechas sin reautenticación en las últimas 24 horas, más la actual, superan USD 1.000. Una transferencia reautenticada no suma al acumulado. Las transferencias entre cuentas propias nunca la piden. | Imprescindible | P24 | Aprobado |
| RF-30 | **Historial de movimientos.** Por cada cuenta propia, del más reciente al más antiguo, paginado. Cada movimiento muestra la fecha y hora, el tipo (cargo o abono), el monto, la contraparte enmascarada (titular y últimos 4 dígitos), el saldo resultante y la descripción, si la hay. | Imprescindible | P23 | Aprobado |
| RF-31 | **Descripción de la transferencia.** Texto libre opcional de hasta 140 caracteres, que también ve quien la recibe. | Si da el tiempo | P23 | Aprobado |

## Requisitos no funcionales

| Id | Requisito | Prioridad | Origen | Estado |
|---|---|---|---|---|
| RNF-01 | **Idioma y formatos.** La interfaz, los mensajes y los correos están en español. Los montos se muestran como `USD 1.234,56`. Las fechas se guardan en UTC y se muestran en la hora local del navegador. | Imprescindible | P18, P30 | Aprobado |
| RNF-02 | **Navegadores de la demostración:** Safari y Chrome actuales en macOS. | Imprescindible | P30 | Aprobado |
| RNF-03 | **Otros navegadores:** Chrome, Edge y Firefox actuales de escritorio en Windows y Linux. No hay soporte móvil, aunque la página no se rompe en pantallas angostas. | Si da el tiempo | P30 | Aprobado |
| RNF-04 | **Autenticador de la demostración:** Touch ID con iCloud Keychain en la Mac del instructor. | Imprescindible | P30 | Aprobado |
| RNF-05 | **Otros autenticadores.** Windows Hello, Google Password Manager, llaves FIDO2 con PIN (por la verificación de usuario obligatoria) y el teléfono por QR (*hybrid*) funcionan por el estándar, pero no se prueban a mano ni se muestran. El QR no se muestra porque depende de Bluetooth. | Solo documentado | P30 | Aprobado |
| RNF-06 | **Pruebas E2E** en TypeScript con Playwright. Las de passkeys usan el autenticador virtual, que solo existe en Chromium (por CDP). Cada prueba usa su propio usuario, para que el acumulado de RF-29 o el bloqueo de una no afecten a otra. | Imprescindible | Bitácora, P10, P24 | Aprobado |
| RNF-07 | **E2E en otros motores:** las pruebas que no usan passkeys corren también en WebKit y Firefox. | Si da el tiempo | P30 | Aprobado |
| RNF-08 | **Pruebas unitarias y de integración** con xUnit. Cada prueba negativa describe el ataque que simula. | Imprescindible | Plan maestro §5, reglas del código | Aprobado |
| RNF-09 | **TOTP en las pruebas E2E.** Las pruebas leen la clave en texto de la página y calculan el código con `otpauth` 9.6.0 (npm), que es solo una dependencia de desarrollo en `tests/e2e`. | Imprescindible | P5 (8) | Aprobado |
| RNF-10 | **Ejecución local.** Un solo script, que funciona en macOS, Windows y Linux, levanta los proyectos en puertos fijos de `localhost`. `up` no usa Docker (2026-12-07). Escuchan solo en loopback, para que nadie en la red del aula llegue a los componentes. No hay devcontainer en v1.0.0; queda como mejora futura y, si se agrega, sus puertos también quedan solo en `127.0.0.1`. No se agrega una dependencia de orquestación como .NET Aspire. | Imprescindible | P3, P12, P30, threat model (T-79) | Aprobado |
| RNF-11 | **Sin internet.** Una vez restauradas las dependencias, la app funciona sin red: no usa CDN, fuentes externas ni servicios en la nube. | Imprescindible | P30, plan maestro §12 | Aprobado |
| RNF-12 | **Sin correo.** La app no envía correo. La recuperación es con códigos de recuperación y TOTP (2026-12-07). No hay buzón ni pruebas que lean mensajes. | Imprescindible | P3 | Aprobado |
| RNF-13 | **Configuración validada al iniciar.** Los tiempos de sesión, los límites, el umbral, el saldo inicial y las versiones de clave se leen de la configuración. Al iniciar, la app verifica que el límite diario sea mayor que el umbral de reautenticación y que los saldos alcancen para la demostración de USD 2.000; si no se cumple, no arranca. | Imprescindible | P15, P20, P24 | Aprobado |
| RNF-14 | **Accesibilidad**, con prácticas concretas: todo se usa con el teclado, los campos tienen etiquetas, los errores se anuncian a los lectores de pantalla y los campos de código llevan `autocomplete="one-time-code"`. No se declara conformidad con WCAG, porque eso exigiría auditarla. | Si da el tiempo | P30 | Aprobado |
| RNF-15 | **Tiempo restante de la reautenticación.** La pantalla muestra cuánto falta para que venza. | Si da el tiempo | P30 | Aprobado |
| RNF-16 | **Código comentado** según las "Reglas para el código" de la bitácora. Cada valor de seguridad lleva su fuente. | Imprescindible | Bitácora | Aprobado |

## Requisitos de seguridad

### Contraseñas

| Id | Requisito | Prioridad | Origen | Estado |
|---|---|---|---|---|
| RS-01 | **Política de contraseñas:** mínimo 12 caracteres y máximo de al menos 64, sin reglas de composición, sin caducidad periódica y con una lista local de contraseñas prohibidas. No se consulta ningún servicio externo. Fuente: NIST SP 800-63B-4 y OWASP ASVS 5.0 (V6.2.1). Se aplica a toda contraseña que se fije, también al cambiarla. *Desde la 1.4 es Imprescindible:* la página de cambiar la contraseña está publicada (S01) y aceptaba los 6 caracteres por defecto de Identity. | Imprescindible | P4, threat model 0.5 (H-21) | Aprobado |
| RS-02 | **Hash de las contraseñas:** PBKDF2-HMAC-SHA512 de Identity, con `PasswordHasherOptions.IterationCount = 220_000`, que es el valor de OWASP. Identity trae 100.000 por defecto y devuelve `SuccessRehashNeeded` cuando un hash tiene menos iteraciones, así que el hash se recalcula en el siguiente inicio de sesión. *Sin verse:* el valor por defecto queda por debajo de OWASP, y los hashes de los usuarios de la demostración no pueden quedar con él. | Imprescindible | P27 | Aprobado |
| RS-03 | **Pepper.** El hash de Identity se cifra con AES-GCM usando la clave del pepper, con el id del usuario como dato asociado (así un hash cifrado no sirve en la fila de otro usuario), y se guarda la versión de la clave. Se implementa envolviendo el `IPasswordHasher`, que conserva el flujo de `SuccessRehashNeeded` (verificado en la POC 0001: con 100.000 iteraciones guardadas y 220.000 configuradas, el hash se recalcula y se guarda cifrado; un hash copiado a otro usuario no verifica). La versión de la clave también va en el dato asociado, para que no se pueda cambiar el número de versión guardado. Fuente: el enfoque que publicó Dropbox en 2016 ("How Dropbox securely stores your passwords"), elegido porque permite rotar el pepper sin el usuario. La *Password Storage Cheat Sheet* de OWASP describe el pepper solo como un HMAC aplicado antes o después del hash, y dice que cambiarlo obliga a restablecer las contraseñas. | Imprescindible | P26, Resumen, POC 0001 | Aprobado (verificado en la POC 0001) |
| RS-04 | **Bloqueo por intentos fallidos.** Cuentan los fallos de contraseña (`lockoutOnFailure: true`; la plantilla de Identity usa `false`), de TOTP, de códigos de recuperación, de reautenticación y del segundo factor del restablecimiento. El bloqueo se alarga con cada repetición; Identity trae un bloqueo fijo de 5 minutos, que permite unos 1.440 intentos al día. Los valores exactos se definen en el diseño. *Sin verse:* sin este límite, un código TOTP de 6 dígitos se puede adivinar por fuerza bruta. | Imprescindible | P5 (6, 9), P13, P14, P25 | Aprobado |
| RS-05 | **Señal de contraseña comprometida.** Un fallo de TOTP significa que la contraseña ya fue acertada, así que se avisa al usuario por correo, y después de varios fallos se le exige cambiar la contraseña. El número de fallos se define en el diseño. | Si da el tiempo | P5 (6), Resumen | Aprobado |

### TOTP y códigos de recuperación

| Id | Requisito | Prioridad | Origen | Estado |
|---|---|---|---|---|
| RS-06 | **Cada código TOTP vale una sola vez.** Un código ya aceptado no se acepta otra vez, ni siquiera para reautenticarse (hace falta el siguiente), y se tolera como máximo un periodo de 30 s de diferencia. Fuentes: RFC 6238 §5.2 y NIST SP 800-63B-4. Identity, tal como viene, acepta el mismo código durante unos 2,5 minutos. *Sin verse:* sin esto, un código capturado con un phishing con proxy se puede volver a usar. Hay una prueba negativa que lo muestra. | Imprescindible | P5 (5), P8 | Aprobado |
| RS-07 | **Semilla TOTP cifrada por la aplicación.** Se cifra con AES-GCM antes de guardarla, con el id del usuario como dato asociado y en cifrado de sobre: una clave de datos que se guarda cifrada con una clave maestra externa. Cada registro guarda la versión de la clave. Identity, tal como viene, guarda la semilla en texto claro en `AspNetUserTokens`. El cifrado del motor de base de datos no basta, y SQLite no lo tiene. | Imprescindible | P5 (4) | Aprobado |
| RS-08 | **La clave TOTP y la URI `otpauth://` son secretos.** Se muestran solo durante la activación, la respuesta lleva `Cache-Control: no-store`, y nunca van a logs, URLs ni telemetría. *Sin verse:* en la demostración la clave de `dora` aparece en pantalla, y si quedara en la caché del navegador o en un log, cualquiera con acceso podría generar sus códigos. | Imprescindible | P5 (3), revisión del instructor | Aprobado |
| RS-09 | **Códigos de recuperación guardados con hash** (NIST SP 800-63B-4). Identity, tal como viene, los guarda en texto claro. Cada código se consume con el primer uso. *Sin verse:* `dora` recibe sus códigos en la demostración, y guardados en texto claro, una base de datos robada entregaría un segundo factor listo para usar. | Imprescindible | P5 (7), P14, revisión del instructor | Aprobado |

### Passkeys

| Id | Requisito | Prioridad | Origen | Estado |
|---|---|---|---|---|
| RS-10 | **Verificación de usuario obligatoria:** `userVerification: required` en el registro y en la autenticación, y el servidor rechaza cualquier respuesta con el flag UV en 0. Verificado en la POC 0001: `"required"` es el valor por defecto de Identity en .NET 10, y el servidor rechaza UV = 0 en el registro y en la autenticación. Se fija explícito en la configuración, porque con `"preferred"` el servidor acepta UV = 0. Chrome bloquea las ceremonias con UV = 0 antes de enviarlas, así que la demostración con el autenticador virtual muestra el rechazo del navegador; el rechazo del servidor lo cubre una prueba de integración que envía una respuesta construida con UV = 0. *Sin verse:* es lo que hace que la passkey valga como factor múltiple por sí sola, y justifica que no lleve TOTP. | Imprescindible | P10, POC 0001 | Aprobado (verificado en la POC 0001) |
| RS-11 | **Sin atestación:** `attestation: none`. Se acepta cualquier autenticador que cumpla con UV. | Imprescindible | P11 | Aprobado |
| RS-12 | **RP ID y origin.** El RP ID es `localhost`, el dominio del servidor de identidad en local. Solo se acepta el origin del servidor de identidad (`https://localhost:<puerto>`), configurado como lista fija en `IdentityPasskeyOptions.ValidateOrigin`: por defecto, Identity compara el origin de la respuesta con el header `Origin` de la misma petición, no con una lista (POC 0001). Una prueba de integración verifica que se rechaza otro origin de `localhost` aunque el header coincida. Cada challenge sirve una sola vez, y una respuesta reenviada (*replay*) se rechaza. El servidor verifica la firma de la respuesta con la clave pública guardada de la credencial. | Imprescindible | P12, plan maestro §12, POC 0001, threat model (T-25) | Aprobado |
| RS-13 | **Nombre de la passkey.** Es texto del usuario: se valida su longitud y se muestra codificado, para prevenir el XSS. El máximo de 10 passkeys por usuario evita que alguien llene la base de datos de credenciales. *Sin verse:* la lista de passkeys que se muestra en la demostración pinta ese texto. | Imprescindible | P7 | Aprobado |

### Acciones sensibles y reautenticación

| Id | Requisito | Prioridad | Origen | Estado |
|---|---|---|---|---|
| RS-14 | **Regla de las acciones sensibles.** Agregar o eliminar una passkey, cambiar la contraseña, reconfigurar el TOTP, regenerar los códigos de recuperación y las transferencias que superan el umbral (RF-29) exigen reautenticarse justo antes, aunque el usuario acabe de iniciar sesión: el inicio de sesión no cuenta, porque un phishing con proxy roba sesiones recién creadas. La reautenticación sirve para una sola acción, se consume al usarla y vence en 2 minutos. Queda ligada a la sesión que la pidió y a la acción para la que se pidió: solo se consume en esa sesión y para esa acción, y la auditoría anota la acción con la que se consumió (desde la 1.4; threat model 0.5, T-100). Con la copia exacta de la cookie, el atacante está en la misma sesión: ese caso es la limitación RS-64. No hay excepciones, tampoco al ofrecer la passkey después del alta. Si la acción la inicia la web, se usa `prompt=login` o `max_age=0`, y se valida `auth_time` en el ID token. Condiciones que verificó la POC 0001: <br>- Identity marca el inicio de sesión con passkey como `amr = "pwd"`, así que la aplicación fija `amr` (por ejemplo, con un `SignInManager` propio); los valores de `amr` se deciden en el diseño (RFC 8176 no tiene uno para passkeys). <br>- `auth_time` se guarda como claim en la cookie del servidor de identidad al iniciar sesión y se conserva en las renovaciones; no se deriva de `IssuedUtc`, que cambia cada vez que la cookie se renueva. <br>- `/connect/authorize` verifica `prompt=login` y `max_age` de forma estricta: solo emite el código si la autenticación es posterior al pedido. El ejemplo oficial de OpenIddict (Velusia) no lo garantiza. <br>**La reautenticación es del mismo usuario.** La web compara el `sub` del ID token nuevo con el de la sesión antes de llamar a la API, y si no coincide, la descarta. La API verifica por sí misma la prueba ligada a la operación (RS-18) y que sea del usuario del access token; nunca confía en un indicador de "reautenticado" que pone la web. *Sin verse:* sin esto, quien tenga una cookie robada se reautentica con su propia cuenta y se salta el *step-up*. <br>La implementación se decide en el diseño. | Imprescindible | P8, P25, POC 0001, threat model (T-89; T-100 en la 0.5) | Aprobado |
| RS-15 | **Factores de la reautenticación:** passkey, contraseña con TOTP, o contraseña con un código de recuperación. Sus fallos cuentan para el mismo límite que el inicio de sesión (RS-04). | Imprescindible | P25 | Aprobado |
| RS-16 | **Confirmación y aviso de los cambios de credenciales.** Cada cambio se confirma en pantalla (al eliminar una passkey, con su nombre) y queda en la auditoría. | Imprescindible | P8 | Aprobado |
| RS-17 | **Sin aviso por correo.** Ningún componente envía correo (2026-12-07). La recuperación es con códigos y TOTP. | Solo documentado | P8, P14 | Aprobado |
| RS-18 | **La reautenticación queda ligada a la transferencia** (*dynamic linking*): a la cuenta de origen, la de destino y el monto exactos. Si la petición cambia cualquiera de esos datos, se rechaza. Referencias para el diseño: RFC 9470 (OAuth 2.0 Step Up Authentication Challenge), para que la API pida la reautenticación, y la idea de RFC 9396 (Rich Authorization Requests), para ligarla a la operación. No hace falta implementarlos completos. | Imprescindible | P24 | Aprobado |

### Sesión y tokens

| Id | Requisito | Prioridad | Origen | Estado |
|---|---|---|---|---|
| RS-19 | **Sesión con estado en la web.** La cookie de la BFF referencia un ticket en un `SessionStore` (`ITicketStore`), y cada ticket guarda el usuario y el `sid`. La sesión vence a los 15 minutos de inactividad y dura como máximo 8 horas en términos absolutos: el máximo no se renueva con la actividad. Ni la sesión del servidor de identidad ni el refresh token duran más que la de la web. El `SessionStore` vive en memoria: los tokens nunca se escriben en disco, y reiniciar la web cierra todas sus sesiones. | Imprescindible | P15, P16, bitácora, threat model (T-75) | Aprobado |
| RS-20 | **BFF sin tokens en el navegador.** Se usa el flujo de código con PKCE, y los tokens quedan en el servidor de la web. El access token es de vida corta: el valor se define en el diseño, y en el perfil de demostración dura poco (por ejemplo, 1 minuto) para que se vea la revocación de RS-23. La API valida `iss`, `aud`, `exp`, la firma y los scopes del JWT. | Imprescindible | ADR 0001 | Aprobado |
| RS-21 | **Cookies.** Cada componente usa su propio nombre de cookie con prefijo `__Host-`, `HttpOnly` y `Secure`, porque en `localhost` las cookies no se separan por puerto. Excepción: las cookies temporales de correlación y de nonce del handler OIDC de la web usan la ruta del callback (`/signin-oidc`) y no pueden llevar `__Host-`, que exige `Path=/`; llevan un nombre propio del componente. Verificado en la POC 0001: con las dos sesiones abiertas, iniciar o cerrar sesión en un componente no toca la cookie del otro. | Imprescindible | P12, POC 0001 | Aprobado (verificado en la POC 0001) |
| RS-22 | **Qué revoca la sesión.** Agregar o eliminar una passkey, cambiar la contraseña, reconfigurar el TOTP, regenerar los códigos y "cerrar las demás" cierran las demás sesiones del usuario en el servidor de identidad y mantienen la actual. Restablecer la contraseña y el comando del instructor cierran todas. <br>**Refresh tokens: se revocan todos.** En todos esos eventos se revocan los refresh tokens de **todas** las sesiones del usuario, también los de la actual (`RevokeBySubjectAsync`), porque OpenIddict 7.10.0 no tiene un identificador de sesión (`sid`) para separarlas (POC 0001). En la web, la sesión actual cae cuando falla su renovación, igual que las demás, y vuelve a pasar por `/connect/authorize`. **Limitación documentada:** con un `sid` (OpenIddict 8.0, en *preview*) se revocarían solo los tokens de las demás sesiones. En cada uno de esos eventos se llama a `UpdateSecurityStampAsync`, porque Identity no lo hace al agregar o quitar passkeys ni al regenerar los códigos. El servidor de identidad revisa el sello en cada petición (`ValidationInterval = 0`; por defecto lo hace cada 30 minutos), y la sesión actual se renueva después del cambio. Condiciones que verificó la POC 0001: <br>- Toda página que cambie el sello llama a `RefreshSignInAsync` para la sesión actual. Con `ValidationInterval = 0`, si no lo hace, el usuario pierde su propia sesión en la petición siguiente: le pasa a `EnableAuthenticator` de la plantilla, que cambia el sello al generar la clave y al activar el TOTP. <br>- `SecurityStampValidatorOptions.OnRefreshingPrincipal` conserva `amr` y `auth_time`, porque la validación del sello crea un principal nuevo sin ellos (RS-14). | Imprescindible | P16, POC 0001, threat model (T-50) | Aprobado |
| RS-23 | **Propagación a la web, versión simple.** Al revocar, se revocan los refresh tokens de las sesiones afectadas, y la web cierra su sesión cuando falla la renovación. En el servidor de identidad la otra sesión cae de inmediato (RS-22), pero en la web cae cuando vence su access token: ese es el retraso máximo. En el perfil de demostración el access token dura poco (por ejemplo, 1 minuto). El retraso máximo es la vida del access token menos el margen de renovación, que se configura menor que esa vida. Si la renovación falla, la web borra su cookie (`SignOutAsync`), no solo rechaza el principal. Verificado en la POC 0001: con un access token de 20 s, la web cerró su sesión unos 12 s después de revocar (`invalid_grant`). Con Back-Channel Logout (RS-24) sería inmediato. Decisión: [ADR 0002](adr/0002-logout-propagation.md). | Imprescindible | P16, Resumen, POC 0001 | Aprobado (verificado en la POC 0001) |
| RS-24 | **Propagación a la web con OpenID Connect Back-Channel Logout 1.0.** El servidor de identidad envía a la web un logout token firmado, con `sub` y `sid`, y la web borra de inmediato los tickets de esas sesiones. Resultado de la POC 0001: OpenIddict 7.10.0 no emite logout tokens (está planeado para la versión 8.0) y el handler OIDC de Microsoft no los recibe. Según el [ADR 0002](adr/0002-logout-propagation.md), se explica en la teoría y no se implementa; se revisa si OpenIddict 8.0 sale estable con la función antes de la implementación. | Solo documentado | P16, Resumen, POC 0001 | Aprobado (ADR 0002 aceptado) |

### Transferencias

| Id | Requisito | Prioridad | Origen | Estado |
|---|---|---|---|---|
| RS-25 | **Todas las validaciones en la API, en este orden:** autenticación → dueño de la cuenta de origen → formato del monto → cuenta de destino (que exista y sea distinta de la de origen) → límites → saldo. La interfaz puede avisar antes, pero eso no es un control de seguridad. | Imprescindible | P19, P20 | Aprobado |
| RS-26 | **Formato del monto.** Se guarda como entero en centavos (`long`), nunca en `double` ni en `decimal`: en SQLite, EF Core guarda `decimal` como texto, y en SQL directo la comparación sería de texto. Se rechazan los montos menores a 1 centavo, con más de 2 decimales, negativos, en notación científica o que desbordan el entero. Si la API recibe centavos o un decimal estricto se decide en el contrato. | Imprescindible | P18, P21 | Aprobado |
| RS-27 | **Límites.** No hay sobregiro. Para transferencias a terceros, el máximo por operación es USD 5.000, y el diario es USD 10.000 por usuario, sumando todas sus cuentas, en una ventana móvil de 24 horas (no por día calendario, para que no se pueda transferir a las 23:59 y otra vez a las 00:00). | Imprescindible | P20, P22 | Aprobado |
| RS-28 | **Concurrencia.** El débito, el crédito, el movimiento y la revisión de los límites van en una sola transacción. El saldo se descuenta con una condición en la misma sentencia (`... WHERE balance >= @amount`) o con una columna de versión, y se decide en el diseño. El límite diario y el umbral acumulado (RF-29) se calculan dentro de una sección serializada por usuario: la primera sentencia de la transacción actualiza una fila de bloqueo del titular, y recién entonces se suman las últimas 24 horas y se decide. Nunca se lee y después se actualiza sin serializar. En otros motores, las cuentas se actualizan en orden de id, para evitar bloqueos mutuos. | Imprescindible | P21, P22 | Aprobado |
| RS-29 | **Idempotencia.** Hay un índice único sobre (usuario, clave), y la clave se inserta en la misma transacción que la transferencia. Si llega la misma clave mientras la primera sigue en proceso, se responde 409 sin ejecutar. Si llega la misma clave con los mismos campos, se devuelve el resultado guardado, incluidos los rechazos de negocio. Si llega con otros campos, se rechaza. El hash se calcula sobre la cuenta de origen, la de destino y el monto, no sobre el JSON tal cual llega. Las claves duran 24 horas. | Imprescindible | P21 | Aprobado |
| RS-30 | **Cuentas ajenas y movimientos.** Pedir el historial o los datos de una cuenta que no es del usuario responde 404, no 403, para no confirmar que la cuenta existe. Los movimientos solo se agregan: no existe ninguna operación para editarlos ni borrarlos. | Imprescindible | P23 | Aprobado |
| RS-31 | **Restablecimiento de la contraseña.** El enlace vence en 15 minutos (Identity trae 1 día: hay que configurar `TokenLifespan`) y deja de servir en cuanto cambia el sello de seguridad. Se exige un segundo factor (RF-18), y el correo debe estar confirmado. "Olvidé mi contraseña" responde igual exista o no la cuenta. El restablecimiento cierra todas las sesiones (RS-22). | Si da el tiempo | P13 | Aprobado |
| RS-32 | **El registro no revela qué correos tienen cuenta.** La pantalla responde siempre "te enviamos un correo para confirmar tu cuenta". Si el correo ya existe, no se crea nada y el correo avisa que ya tiene cuenta, con un enlace para restablecer la contraseña. Se reemplaza el mensaje de la plantilla de Identity que dice que el correo ya está en uso. Que el tiempo de respuesta tampoco lo delate se revisa en el diseño. | Si da el tiempo | P13, P14 | Aprobado |
| RS-33 | **Límite de frecuencia en la consulta del destino.** La consulta que muestra el titular enmascarado (RF-27) tiene un límite de frecuencia por usuario, exista o no la cuenta, con el limitador de frecuencia que trae ASP.NET Core (sin dependencias nuevas). Si el destino no existe, el error es genérico. Así no se pueden recorrer números de cuenta ni nombres de titulares. *Sin verse:* sin el límite, el resumen de RF-27 sería un buscador de clientes del banco. | Imprescindible | P19, revisión del instructor | Aprobado |
| RS-34 | **Descripción de la transferencia.** Se valida que no pase de 140 caracteres y se muestra codificada, también en la pantalla de quien la recibe, porque es la vía clásica de un XSS almacenado entre usuarios. | Si da el tiempo | P23 | Aprobado |

### Claves y secretos

| Id | Requisito | Prioridad | Origen | Estado |
|---|---|---|---|---|
| RS-35 | **Archivos de claves del laboratorio.** La clave maestra (de la semilla TOTP) y la del pepper están en dos archivos `.key` distintos, fuera de la base de datos y de Git (`.gitignore` excluye `*.key`), con permisos solo para el dueño (`600` en macOS y Linux). El código y el README dicen que es solo para mostrar el patrón, porque el archivo queda en la misma máquina que la base, y que en producción iría en un KMS o un HSM. No se usa OpenBao. Si falta un archivo `.key`, la aplicación no arranca y **nunca genera una clave nueva**: el usuario no ve detalles y el log del operador dice qué archivo falta, sin el material. Los archivos los crea un comando de la herramienta local, que se niega a sobrescribir un `.key` existente (perdería todas las semillas y los hashes) y lo crea con `600`. En macOS y Linux, la aplicación no arranca si un `.key` tiene permisos más abiertos que `600`. **Limitación documentada:** en Windows no se comprueban los permisos (no hay `600`, y comprobar la ACL no aporta a la clase); el archivo hereda la ACL de la carpeta del usuario. *Sin verse:* sin esto, la demostración de "base de datos robada sin el pepper" no tendría sentido; y una clave nueva generada en silencio dejaría ilegibles las semillas y los hashes, escondiendo el problema. | Imprescindible | P5 (4), P26, plan maestro §8, threat model (T-73, T-92) | Aprobado |
| RS-36 | **Versiones de clave al iniciar.** La app verifica que tiene todas las versiones de clave que usa la base de datos. Si falta alguna, no arranca: el usuario no ve detalles, y el log del operador dice qué versión falta, sin el material. | Si da el tiempo | P28 | Aprobado |
| RS-37 | **Rotación de las claves.** Hay un comando local por clave: la maestra (se vuelve a cifrar solo la clave de datos), la de datos (se vuelven a cifrar las semillas) y la del pepper (se vuelven a cifrar los hashes, sin el usuario). El comando marca la versión anterior como retirada solo cuando ya no queda nada cifrado con ella, y se puede reanudar si se interrumpe. La rotación es manual. La auditoría registra la rotación y la versión, nunca el material. | Si da el tiempo | P28 | Aprobado |

### Auditoría y registros

| Id | Requisito | Prioridad | Origen | Estado |
|---|---|---|---|---|
| RS-38 | **Auditoría mínima.** Es una tabla, separada del log técnico, a la que solo se agregan filas: la app no tiene ninguna operación para editarla ni borrarla. Cada evento guarda la fecha UTC, el id del usuario, el tipo de evento, el resultado, la IP, el User-Agent y un id de correlación. Registra como mínimo: <br>- los **cambios de credenciales** (RS-16), incluida la activación del TOTP; <br>- los **fallos de inicio de sesión** (contraseña, TOTP y passkey) y los **bloqueos**; <br>- las **transferencias rechazadas**, con el motivo, incluidos los intentos sobre cuentas ajenas; <br>- los **inicios de sesión exitosos**, con el método; <br>- las **reautenticaciones**, con éxito y fallo y la acción para la que se pidieron; <br>- las **transferencias aceptadas**, indicando si hubo reautenticación; <br>- los **cierres de sesión**, con su causa. <br>*Sin verse:* RS-16 exige que cada cambio de credenciales quede en la auditoría, y sin estos eventos los ataques que la demostración hace fallar no dejarían rastro. | Imprescindible | P29, revisión del instructor, threat model (T-11) | Aprobado |
| RS-51 | **Catálogo completo de la auditoría**, sobre la misma tabla de RS-38. Los inicios de sesión exitosos, las reautenticaciones, las transferencias aceptadas y los cierres de sesión pasaron a RS-38 en la versión 1.2. Aquí quedan: <br>- **inicio de sesión:** uso de un código de recuperación; <br>- **cuenta:** registro, confirmación del correo, activación de la cuenta y comando del instructor; <br>- **transferencias:** reintentos con la misma clave de idempotencia; <br>- **claves:** rotaciones y arranques fallidos. | Si da el tiempo | P29, revisión del instructor | Aprobado |
| RS-39 | **Lo que nunca se registra**, ni en la auditoría, ni en el log, ni en una excepción, ni en la telemetría: <br>- contraseñas, aunque sean incorrectas; <br>- códigos TOTP, semillas, URIs `otpauth://` y códigos de recuperación; <br>- material de las claves y el pepper; <br>- cookies, tokens (access, refresh e ID), códigos de autorización y el `code_verifier`; <br>- enlaces de confirmación o restablecimiento y sus tokens; <br>- challenges y respuestas completas de WebAuthn. <br>El id de la credencial de una passkey se registra truncado. Si alguien intenta entrar con un usuario que no existe, se registra "usuario desconocido" y nunca el texto que escribió, porque puede ser una contraseña escrita en el campo equivocado. *Sin verse:* en la demostración se escriben contraseñas y códigos reales del laboratorio, y un log con ellos anularía todo lo demás. | Imprescindible | P3, P5 (3), P29 | Aprobado |
| RS-40 | **Logging estructurado.** Los datos que vienen del usuario (el User-Agent, el correo) se registran como parámetros, nunca concatenados, para evitar la inyección en el log. *Sin verse:* es la forma de cumplir RS-39 sin que un valor manipulado falsifique líneas del log. | Imprescindible | P29 | Aprobado |
| RS-41 | **Prueba automática de secretos en los logs.** Una prueba de integración recorre los flujos principales, captura todo lo que se escribe en el log y falla si aparece alguno de los secretos de prueba conocidos (por ejemplo, la contraseña y la semilla de `ana`). *Sin verse:* es la evidencia de RS-39. | Imprescindible | P29 | Aprobado |
| RS-42 | **Cada usuario ve solo su propia actividad** en "Actividad reciente" (RF-23). | Si da el tiempo | P29 | Aprobado |

### Protección de la web y del protocolo

Agregados en la versión 1.2, a partir del [threat model](threat-model.md).

| Id | Requisito | Prioridad | Origen | Estado |
|---|---|---|---|---|
| RS-53 | **Protección contra CSRF.** Toda petición que cambia estado en la web y en el servidor de identidad (transferencias, consulta del titular, gestión de credenciales, cierre de sesión) exige el token antiforgery. Si se usan componentes interactivos de servidor para acciones sensibles, se valida el origin de la conexión. SameSite no basta: por RS-43, una página en otro puerto de `localhost` es *same-site*. | Imprescindible | Threat model (T-06, T-32) | Aprobado |
| RS-54 | **Sin enmarcado.** Los tres componentes envían `Content-Security-Policy: frame-ancestors 'none'` y `X-Frame-Options: DENY`, para que otra página no pueda cargarlos en un `iframe` y engañar un clic (*clickjacking*). Una transferencia bajo el umbral no pide reautenticación, así que un clic basta. | Imprescindible | Threat model (T-07) | Aprobado |
| RS-56 | **Errores sin detalles, en todos los entornos.** Los tres componentes usan un manejador de errores genérico, registrado también en Development, donde corre la demostración y donde ASP.NET Core muestra por defecto la página de excepción del desarrollador. El detalle va al log del operador con el id de correlación (RS-38), sin secretos (RS-39). | Imprescindible | Threat model (T-13) | Aprobado |
| RS-57 | **Anillo de claves de Data Protection efímero.** Cada componente usa un anillo que solo vive en memoria y un nombre de aplicación propio, así que no hay claves de Data Protection en disco. Al reiniciar un componente se cierran sus sesiones y dejan de servir sus formularios abiertos y, si Identity los protege con Data Protection, los enlaces de correo pendientes; la guía de preparación lo advierte. En producción, el anillo va en un almacén compartido cifrado con un KMS. *Sin verse:* con el anillo se fabrican cookies con `auth_time` y `amr`, y se salta la reautenticación. | Imprescindible | Threat model (T-76) | Aprobado |
| RS-58 | **Cliente OIDC de la web y claves de OpenIddict.** El cliente de la web se registra con redirect URIs y post-logout redirect URIs exactas, solo PKCE `S256` (el discovery de OpenIddict anuncia también `plain`, POC 0001), solo los grant types y scopes que usa, y su secreto fuera de Git. OpenIddict usa claves de firma y cifrado efímeras en el laboratorio; en producción irían certificados en un KMS o un HSM. Los access tokens van **sin cifrar** (`DisableAccessTokenEncryption`), para que la API los valide con el handler JWT de Microsoft y se puedan decodificar en clase. El detalle va en el contrato. | Imprescindible | Threat model (T-30, T-47, T-52, T-77, T-78) | Aprobado |
| RS-63 | **Solo lo que pide un requisito.** El servidor de identidad y la web solo publican las páginas y los endpoints que pide un requisito. Lo que trae una plantilla (por ejemplo, `blazor -au Individual`) y ningún requisito pide se quita, y ninguna página lo enlaza. *Sin verse:* las páginas de la plantilla que nadie revisó mostraban la semilla TOTP activa y cambiaban la contraseña sin reautenticación (revisión de seguridad, H-01 a H-03). | Imprescindible | Threat model 0.5 (T-99, H-19) | Aprobado |

### Limitaciones del laboratorio que se documentan

| Id | Limitación | Prioridad | Origen | Estado |
|---|---|---|---|---|
| RS-43 | En `localhost`, las cookies no se separan por puerto y los tres componentes son *same-site*, así que SameSite no los separa entre sí. En producción, cada componente estaría en su propio host. | Solo documentado | P12 | Aprobado |
| RS-44 | La reautenticación con contraseña y TOTP no resiste un phishing con proxy; solo la passkey lo resiste. | Solo documentado | P25 | Aprobado |
| RS-45 | **Riesgo residual del access token.** Con el BFF, el navegador nunca recibe el access token, así que al borrar el ticket la cookie robada deja de servir. Un access token vigente solo es un riesgo si se filtra desde el servidor, y la API lo acepta hasta que vence porque no consulta al servidor de identidad. La introspección queda fuera de alcance. | Solo documentado | P16 | Aprobado |
| RS-46 | Que la auditoría solo agregue filas lo garantizan la aplicación, que no tiene ninguna operación para editarla ni borrarla, y dos triggers en cada base (`AuditEvents_NoUpdate` y `AuditEvents_NoDelete`), que rechazan todo `UPDATE` y `DELETE` sobre la tabla. No alcanza contra quien tenga acceso directo a la base: puede quitar los triggers, o reemplazar el archivo, y editarla igual. En producción se usaría un almacenamiento aparte de solo escritura, o un usuario de base de datos sin permisos de `UPDATE` ni `DELETE`. | Solo documentado | P29 | Aprobado |
| RS-47 | Rotar por calendario no es lo mismo que rotar por filtración: la rotación protege lo que se cifra después, pero no deshace un robo. <br>- Si se filtró la base de datos o un respaldo junto con la clave maestra, las semillas se consideran comprometidas y los usuarios reconfiguran el TOTP. <br>- Si se filtró junto con el pepper, los hashes quedan expuestos a fuerza bruta y se fuerza el cambio de contraseña. <br>- Rotar solo la clave maestra basta cuando no se filtraron ni la base ni un respaldo. | Solo documentado | P28 | Aprobado |
| RS-48 | El umbral acumulado de RF-29 se inspira en el artículo 16 de las normas técnicas de PSD2 (monto acumulado desde la última autenticación reforzada), pero es más estricto: el acumulado no se reinicia con una reautenticación y usa una ventana de 24 horas. La diapositiva no debe decir que es exactamente PSD2. | Solo documentado | P24 | Aprobado |
| RS-49 | Hay dos patrones de concurrencia: una condición en la misma sentencia cuando la regla cabe en una fila (el saldo), y una serialización con fila de bloqueo cuando depende de muchas filas (la ventana de 24 horas). SQLite serializa las escrituras, pero eso no protege contra la secuencia leer → decidir → escribir. Que el bloqueo cubra toda la base (SQLite) o una fila (PostgreSQL) afecta al rendimiento, no a la corrección. | Solo documentado | P21, P22 | Aprobado |
| RS-50 | Los números de cuenta no secuenciales no son un control de seguridad: lo que protege es la validación del dueño en el servidor (RS-25). | Solo documentado | P17 | Aprobado |
| RS-52 | El estado de `dora` (contraseña sin TOTP) existe solo en el *seed* del laboratorio. Una cuenta así permite que quien conozca la contraseña asocie su propio TOTP. En el alta real (RF-03) ese estado no queda abierto: el TOTP se activa en la misma sesión, justo después de confirmar el correo. | Solo documentado | Revisión del instructor | Aprobado |
| RS-59 | **Bloqueo a propósito.** Quien conoce un correo puede bloquear esa cuenta con contraseñas incorrectas: es el costo de RS-04. Un banco lo mitiga con CAPTCHA, reputación de IP o avisos. Si el bloqueo de Identity también frena la passkey es la pregunta 18. | Solo documentado | Threat model (T-40) | Aprobado |
| RS-60 | **Enumeración en el inicio de sesión.** El mensaje de bloqueo y el tiempo de respuesta podrían revelar si un correo existe. RS-31 y RS-32 lo cuidan en los otros dos flujos (pregunta 13). | Solo documentado | Threat model (T-39) | Aprobado |
| RS-61 | **Escritura en la base.** Quien puede escribir en la base agrega su passkey a cualquier usuario o cambia saldos. El cifrado y el dato asociado protegen contra la lectura de una copia y contra mover secretos entre filas, no contra la escritura. En producción: usuarios de base de datos con permisos mínimos y acceso solo desde la app. | Solo documentado | Threat model (T-69) | Aprobado |
| RS-62 | **Passkeys sincronizadas.** Una passkey de iCloud Keychain o de Google Password Manager es tan segura como la cuenta que la sincroniza. Si se pierde la cuenta, se elimina la passkey (RF-10) y caen las sesiones (RS-22). | Solo documentado | Threat model (T-87) | Aprobado |
| RS-64 | **Reautenticación con la copia de la sesión.** RS-14 liga la reautenticación a la sesión y a la acción. Quien tiene la copia exacta de la cookie (un phishing con proxy) está en la misma sesión: si la víctima se reautentica para agregar una passkey, el atacante puede gastar esa reautenticación en agregar la suya antes que ella. Lo cerraría ligarla a la operación concreta, con un id al azar que vuelve en el formulario, como el `step_up_id` de las transferencias; se decidió no hacerlo en el laboratorio. La víctima ve que su acción falla, y la auditoría anota la acción. | Solo documentado | Threat model 0.5 (T-100, H-18) | Aprobado |

## Demostración en clase

Los escenarios que deben poder mostrarse (S-2) son los de los requisitos **Imprescindibles**. El orden y el guion se definen en la guía de preparación.

| Escenario | Qué debe pasar | Requisitos |
|---|---|---|
| `ana` entra con contraseña y TOTP | Entra. La contraseña sola no basta. | RF-06, RF-07 |
| `ana` registra una passkey con Touch ID | Se le pide reautenticación aunque acaba de entrar, y después entra con la passkey sin TOTP. | RF-08, RF-10, RS-14 |
| Respuesta con UV = 0 (autenticador virtual) | Se rechaza: el navegador bloquea la ceremonia. El rechazo del servidor lo muestra la prueba de integración. | RS-10 |
| Página en otro origin de `localhost` | La passkey se rechaza por el origin. | RS-12 |
| Página en `https://127.0.0.1:<puerto>` | El navegador ni siquiera ofrece la passkey. | RS-12 |
| Reenviar una respuesta de passkey (*replay*) | Se rechaza porque el challenge ya se consumió. | RS-12 |
| Reutilizar un código TOTP | Se rechaza. | RS-06 |
| `dora` entra con su contraseña | Se le obliga a activar el TOTP con el QR, y recibe los códigos de recuperación, que la base guarda con hash. | RF-12, RS-08, RS-09 |
| Transferir USD 50 a `bruno` | Pasa sin reautenticación. | RF-27, RF-29 |
| Transferir USD 2.000 a `bruno` | Pide la passkey. | RF-29, RS-14 |
| Reautenticarse para USD 2.000 a `bruno` y cambiar el destino | Se rechaza (*dynamic linking*). | RS-18 |
| Varias transferencias de USD 999 | Desde la segunda se pide reautenticación. | RF-29 |
| USD 6.000 y luego tres de USD 4.000 desde `ana` | Se rechazan por el límite por operación y por el diario. | RS-27 |
| USD 1.500 desde `bruno` | Se rechaza por saldo insuficiente. | RS-25, RS-27 |
| Transferir desde la cuenta de `bruno` estando con la sesión de `ana` (petición directa a la API) | Se rechaza. | RS-25 |
| Ver el historial de una cuenta ajena | Responde 404. | RS-30 |
| 10 transferencias de USD 20 en paralelo desde la corriente de `carla` (USD 100) | Pasan exactamente 5. | RS-28 |
| Doble clic, o la misma clave de idempotencia dos veces | Hay un solo movimiento. | RF-28, RS-29 |
| Eliminar una passkey con dos sesiones abiertas | En el servidor de identidad, la otra sesión cae de inmediato. En la web, cae cuando vence su access token (1 minuto en el perfil de demostración). La sesión actual de la web también vuelve a pasar por el servidor de identidad, porque se revocan todos los refresh tokens. Con Back-Channel Logout sería inmediato. | RS-22, RS-23 |
| Consultar muchos números de cuenta seguidos | El limitador de frecuencia corta la consulta del titular. | RS-33 |
| Cerrar sesión y volver a "Iniciar sesión" | Pide credenciales. | RF-21 |
| Mostrar la base de datos | La semilla está cifrada, y el hash cifrado no sirve sin el archivo del pepper. | RS-03, RS-07, RS-35 |

## Preguntas abiertas

### Pendientes de la POC (resueltas)

Todas quedaron resueltas por la [POC 0001](poc/0001-passkeys-openiddict.md) el 30 de noviembre de 2026.

1. ~~Si OpenIddict soporta OpenID Connect Back-Channel Logout 1.0.~~ **Resuelta:** OpenIddict 7.10.0 no lo soporta. Se usa la versión simple (RS-23); RS-24 queda como Solo documentado ([ADR 0002](adr/0002-logout-propagation.md)).
2. ~~Cuál es el valor por defecto de `userVerification` en .NET 10, y si el servidor valida el flag UV.~~ **Resuelta:** el valor por defecto es `"required"` y el servidor rechaza UV = 0 (RS-10).
3. ~~Qué hacen Safari y Chrome con el AAGUID cuando `attestation` es `none`.~~ **Resuelta:** los dos envían el AAGUID real, sin firmar (RF-11).
4. ~~Que el envoltorio del pepper conserve el flujo de `SuccessRehashNeeded`.~~ **Resuelta:** lo conserva (RS-02, RS-03).
5. ~~Passkeys en la página de inicio de sesión del servidor OpenIddict, regreso a `/connect/authorize`, claims del token, RP ID con puertos distintos y Playwright a través de las redirecciones.~~ **Resuelta:** la combinación funciona, con las condiciones agregadas a RS-12, RS-14, RS-21 y RS-22.

### Para el diseño y el contrato

Resueltas en el paso 5 el 30 de noviembre de 2026, salvo la 13. El detalle está en [`oidc-client-registration.md`](oidc-client-registration.md), [`openapi.yaml`](../openapi.yaml) y [`implementation-plan.md`](implementation-plan.md).

6. ~~Valores exactos del bloqueo progresivo, y número de fallos de TOTP que obligan a cambiar la contraseña (RS-04, RS-05).~~ **Resuelta:** 5 fallos bloquean la cuenta; el bloqueo dura 1, 5, 15 y 60 minutos (tope) según cuántas veces se bloqueó desde el último inicio exitoso. 5 fallos de TOTP desde el último inicio exitoso obligan a cambiar la contraseña (RS-05).
7. ~~Vida del access token y del refresh token (RS-19, RS-20).~~ **Resuelta:** access token de 5 minutos (1 minuto en el perfil de demostración); margen de renovación de 60 segundos (15 en la demostración); refresh token rotativo de 8 horas, que el servidor de identidad no renueva si pasaron 8 horas desde `auth_time`. La cookie del servidor de identidad vence a los 15 minutos de inactividad y a las 8 horas, igual que la de la web.
8. ~~Puertos fijos de los tres componentes (RNF-10, RS-12).~~ **Resuelta:** servidor de identidad `https://localhost:7101`, web `https://localhost:7102`, API `https://localhost:7103`, página de ataque `https://localhost:7199` y `http://127.0.0.1:7198`. Loopback: no se publican en la red del aula. El certificado de desarrollo es de `localhost`; la IP va en claro en el 7198 porque el certificado no la cubre. El 2026-12-07 se quitaron los puertos de correo: ningún componente envía correo.
9. ~~Si el saldo se descuenta con una condición en la sentencia o con una columna de versión (RS-28).~~ **Resuelta:** con una condición en la misma sentencia (`... WHERE BalanceCents >= @amount`), como ya decía la bitácora (pregunta 21 de la entrevista).
10. ~~Si la API recibe el monto en centavos o como decimal estricto (RS-26).~~ **Resuelta:** entero en centavos (`amountCents`, `int64`) en la API y en la base.
11. ~~Cómo se vuelve al estado inicial (RF-02).~~ **Resuelta:** el comando `reset` de la herramienta local borra las bases; al arrancar en Development, cada componente crea el esquema con `EnsureCreated` y carga el *seed*. Los `.key` no se tocan.
12. ~~Cómo implementar la reautenticación con RFC 9470 y la idea de RFC 9396 (RS-14, RS-18).~~ **Resuelta:** la API responde `401` con `insufficient_user_authentication` y `max_age=0` (RFC 9470) y guarda un desafío ligado a la clave de idempotencia y al hash de (origen, destino, monto). La web pide `prompt=login&max_age=0`, comprueba el `sub` del ID token nuevo y repite la misma petición con el access token nuevo. La API acepta un `auth_time` posterior al desafío y de menos de 2 minutos, y lo consume una vez. Solo usa claims estándar (`sub`, `auth_time`); ver la sección 6 de `oidc-client-registration.md`.
13. Que el tiempo de respuesta del registro, de "Olvidé mi contraseña" y del inicio de sesión no delate si la cuenta existe (RS-31, RS-32, RS-60).
14. ~~Cómo evitar la espera de hasta 30 segundos por el siguiente código TOTP en las pruebas, por ejemplo controlando el reloj en las de integración (RS-06, RNF-09).~~ **Resuelta:** el servidor acepta los pasos −1, 0 y +1, cada uno una vez y nunca uno anterior al último aceptado. Las pruebas de integración controlan el reloj con una subclase propia de `TimeProvider`; las E2E calculan con `otpauth` el código del paso siguiente.
15. ~~Los valores del limitador de frecuencia en la consulta del destino (RS-33).~~ **Resuelta:** ventana fija de 10 consultas por minuto por usuario; la siguiente responde 429 con `Retry-After`.

### Del entorno, ya registrado en la bitácora

16. ~~Si el desarrollo y la demostración corren en el devcontainer (validando también Cursor) o con el SDK instalado en la Mac.~~ **Resuelta (2026-12-07):** la clase corre con el SDK de .NET 10 instalado en la máquina. El devcontainer no entra en v1.0.0; queda como mejora futura.

### Del threat model, para el diseño

17. ~~Dónde va la auditoría: una tabla en cada base o una sola (RS-38).~~ **Resuelta:** una tabla en cada base, con la misma estructura y el mismo id de correlación: los eventos de identidad en la del servidor de identidad y los de transferencias en la de la API. "Actividad reciente" (RF-23) muestra los de identidad en la gestión de la cuenta y los de transferencias en la web, con `GET /v1/activity`.
18. ~~Si el bloqueo de Identity también frena el inicio de sesión con passkey (RS-04, RS-59).~~ **Resuelta:** sí: una cuenta bloqueada está bloqueada para todos los métodos. Si Identity no lo hace para la passkey (por verificar en T06), lo comprueba el `SignInManager` propio.
19. ~~Qué guarda OpenIddict 7.10.0 en sus tablas de tokens y autorizaciones, y si una copia de la base expone algo útil (threat model, T-93).~~ **Resuelta como tarea:** no se usan tokens de referencia; T05 comprueba en la base qué guardan las tablas. Si guardan el contenido de los refresh tokens, se documenta como hallazgo (T-93).

### Ya verificado, con la fuente en la bitácora

- Qué eventos de Identity actualizan el sello de seguridad.
- La ventana de aceptación del TOTP de Identity, y que guarda los códigos de recuperación en texto claro.
- El valor por defecto de PBKDF2 (100.000) y `SuccessRehashNeeded`.
- Las versiones de `Net.Codecrete.QrCodeGenerator` (3.2.1) y de `otpauth` (9.6.0).
- ~~El digest de la imagen del buzón.~~ Retirado el 2026-12-07: no hay buzón.

## Fuera de alcance

| Qué | Por qué |
|---|---|
| App móvil | No se construye; la API se diseña para poder atenderla (ADR 0001). |
| SAML y webhooks | Solo en la teoría. |
| Envío real de correo o SMS | Ningún componente envía correo ni SMS. La recuperación es con códigos y TOTP. |
| Pagos reales y datos reales | Es un laboratorio con datos ficticios. |
| Cuentas solo con passkey | Exigen diseñar una recuperación sin contraseña (P6). |
| Atestación con lista de autenticadores permitidos | Bloquearía las passkeys de iCloud Keychain y Google Password Manager, y dependería de internet para el FIDO Metadata Service. Se explica como el control que agregaría un banco (P11). |
| Beneficiarios registrados | Es el control real de los bancos contra una sesión robada; aquí lo cubren la reautenticación por monto y la revocación. Se explica en la teoría (P19). |
| Regla de la primera transferencia a un destino nuevo | Se parece a los beneficiarios registrados (P24). |
| Introspección del access token | Agrega una llamada por petición; el riesgo residual se documenta en RS-45 (P16). |
| Argon2id | Es la primera opción de OWASP, pero requiere una dependencia nueva; se explica en la teoría (P27). |
| Varias monedas | Suma tipos de cambio sin aportar a la seguridad (P18). |
| Exportar el historial y filtros avanzados | No aportan a la seguridad (P23). |
| Rol de administrador | Agrega superficie de ataque y un panel que no aporta al curso (P8). |
| Verificación real de identidad para recuperar una cuenta | En el laboratorio la reemplaza el comando del instructor (P13). |
| Conformidad formal con WCAG 2.2 AA | Exigiría auditarla; se aplican prácticas concretas (P30). |
| Rotación automática de claves | La rotación es manual; su periodicidad es una decisión de producción (P28). |
| KMS, HSM y OpenBao | La clave maestra y el pepper van en archivos `.key` solo para mostrar el patrón (P5, plan maestro §8). |
| Dominios `.test` en `/etc/hosts` y `*.dev.localhost` | Exigen instalar herramientas o no funcionan en Safari (P12, bitácora). |
| Orquestación con .NET Aspire | Sería una dependencia nueva; basta un script (P30). |
| CSP completa | `frame-ancestors` (RS-54) cubre el clickjacking; una política completa para Blazor exige ajustes que no aportan a la clase (threat model). |

## Cambios sugeridos al plan maestro, la bitácora o el ADR 0001

| Documento | Cambio | Estado |
|---|---|---|
| ADR 0001 | Agregar OpenID Connect Back-Channel Logout 1.0 entre el servidor de identidad y la web, y que el ticket del `SessionStore` guarde el usuario y el `sid` (RS-19, RS-24). Hoy el ADR solo menciona "cookie con `SessionStore` y refresh tokens revocables". Se actualiza después de la POC de Back-Channel Logout. | Resuelto por la POC 0001: los ADR no se editan para agregar decisiones; la propagación va en el [ADR 0002](adr/0002-logout-propagation.md), con la versión simple. |
| ADR 0001 | Agregar en "Consecuencias" el flujo servidor de identidad → web (Back-Channel Logout) como un límite de confianza más del threat model, junto a navegador → web y web → API. | No aplica por ahora: con la versión simple no hay flujo servidor de identidad → web ([ADR 0002](adr/0002-logout-propagation.md)). |
| ADR 0001 | Revisar el ADR contra estos requisitos, como pide la bitácora. No se encontró ninguna contradicción: los requisitos se apoyan en las tres piezas del ADR. | Hecho |
| Plan maestro y bitácora | El buzón en Docker se retiró el 2026-12-07. El devcontainer no entra en v1.0.0: queda como mejora futura, no como camino de la clase. La excepción de los archivos `.key` sigue. | El retiro del buzón y el devcontainer están en la bitácora (2026-12-07). El plan maestro no se edita en la entrega |
| Bitácora | La fila "OIDC, SAML y webhooks solo en la teoría". | Ya corregida por el instructor |
| Bitácora | Pasar a **Decidido** las filas que siguen como Propuesto y que esta entrevista confirmó: alcance base, TOTP en vez de SMS, extras (reautenticación por monto, gestión de passkeys con cierre de sesiones, límite de intentos, dato cifrado en reposo), idempotencia, concurrencia y auditoría, sesión con `SessionStore`, SQLite (S-1), app móvil (S-6) y healer de Playwright (S-4). | Sugerido |
| Bitácora | En la fila de la pregunta 8, la lista de acciones todavía dice "desactivar o reconfigurar el TOTP". La misma fila aclara que desactivar se quitó en la pregunta 9, pero conviene dejar solo "reconfigurar". | Sugerido |
| Bitácora | Agregar las decisiones de esta entrevista que aún no tienen fila: P7, P10, P15, P17 a P19, P23, saldos, P25 a P30 y los supuestos S-1 a S-6. | Sugerido |
| Bitácora | En "Dónde estamos en el proceso", marcar los pasos 1 y 2 como hechos, con `docs/requirements.md` y `docs/user-stories.md` como evidencia. | Sugerido |
