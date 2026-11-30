# Transcript de la entrevista de requisitos

- **Etapa:** `stage-01-requirements`
- **Fechas:** 29 y 30 de noviembre de 2026
- **Herramienta:** Claude Code, desde la raíz del repositorio
- **Prompt usado:** [`01-requirements-interview.md`](01-requirements-interview.md)
- **Resultado:** [`docs/requirements.md`](../docs/requirements.md) y [`docs/user-stories.md`](../docs/user-stories.md)
- **Versión:** editada para el curso. La conversación completa, sin editar, la conserva el instructor fuera del repositorio.

## Para qué sirve este material

Es el registro de una entrevista real entre el instructor y un agente de IA que actuaba como arquitecto de software y entrevistador de requisitos. Muestra el método que pide el prompt:

- el agente lee primero el plan maestro, la bitácora y el ADR 0001, y no vuelve a preguntar lo que ya está **Decidido**;
- hace **una pregunta a la vez**, presenta opciones, recomienda una y dice por qué;
- **se detiene cuando una respuesta contradice algo ya aprobado** y pregunta cómo seguir;
- no escribe código ni archivos hasta que el instructor aprueba el resumen.

**Cómo se editó:**

- Las preguntas del agente están resumidas: se conservan las opciones, la recomendación y el razonamiento, pero se quitaron repeticiones.
- Las respuestas del instructor se copian tal como las escribió, con mínimas correcciones de tipeo.
- En la pregunta 5, el instructor pegó por error unas indicaciones sobre la presentación del curso. Se omiten aquí porque no forman parte de la entrevista. El agente las detectó y no actuó sobre ellas.

## Momentos para comentar en clase

| Momento | Qué muestra |
|---|---|
| Pregunta 9 | **El agente detecta una contradicción.** El instructor habló de "desactivar el TOTP", pero en la pregunta 6 había aprobado que todo usuario tiene TOTP obligatorio. El agente no eligió por su cuenta: se detuvo y preguntó. |
| Pregunta 22 | **Otra contradicción, esta vez técnica.** La precisión del instructor (un acumulado "por cuenta y día") chocaba con lo aprobado en la pregunta 20 (por usuario y con ventana móvil de 24 horas), y además las dos reglas no encajan técnicamente. |
| Preguntas 26 y 27 | **El humano corrige al agente.** El agente citó mal la fuente del pepper (OWASP en vez de Dropbox 2016) y usó un valor de iteraciones desactualizado (210.000 en vez de 220.000). El instructor lo verificó y lo corrigió. Es la razón de que las fuentes las verifique una persona. |
| Preguntas 5, 13, 16 y 21 | **El humano agrega profundidad.** Las respuestas del instructor suman requisitos que el agente no había propuesto: TOTP de un solo uso, Back-Channel Logout, el hash de idempotencia calculado sobre los campos. El agente propone, y el experto completa. |
| Pregunta 24 (interrupción) | **El agente reconoce lo que no está definido.** Ante "¿cuánto saldo tienen las cuentas?", el agente responde que todavía no se había definido y propone valores pensados para cada demostración. |
| Pregunta 30 | **Control del alcance.** El instructor detecta que el alcance está creciendo más de lo que cabe en 50 minutos y cambia las reglas: el agente clasifica las prioridades y aplica supuestos simples en lugar de preguntar todo. |
| Resumen final | **Aprobación humana antes de escribir.** El instructor ajusta la clasificación y marca lo que ya estaba verificado, y recién entonces se escriben los archivos. |

---

## Inicio

**Agente:** Leí el plan maestro (v0.3), la bitácora y el ADR 0001.

- **No vuelvo a preguntar lo Decidido:** la arquitectura con OpenIddict, BFF y API; que las passkeys viven en el servidor de identidad; Playwright con TypeScript; .NET 10; las reglas del código.
- **Lo Propuesto lo confirmaremos en su tema:** el alcance base, TOTP en vez de SMS, los extras, la idempotencia y la concurrencia, la sesión con `SessionStore`, SQLite, la app móvil y el healer de Playwright.

Voy por los 12 temas, una pregunta a la vez.

---

## Tema 1: usuarios y alta

### Pregunta 1: ¿cómo se crea un usuario?

**Agente:**

| Opción | Qué implica |
|---|---|
| **A. Usuarios precargados y además registro abierto** | Hay usuarios de demo listos, y además cualquiera puede registrarse desde el servidor de identidad. |
| B. Solo usuarios precargados | Se crean con un *seed*; no hay registro. |
| C. Solo registro abierto | No hay datos de demo. |

**Recomiendo A.** Los precargados hacen la demo predecible (hay un tercero al cual transferir y una víctima para el ataque de cuenta ajena), y el registro permite mostrar el flujo completo de alta.

**Instructor:**

> A

### Pregunta 2: ¿qué usuarios se precargan y en qué estado?

**Agente:**

| Opción | Usuarios precargados |
|---|---|
| A. Dos usuarios | `ana`, con contraseña y TOTP, sin passkey; `bruno`, el tercero y la víctima. |
| **B. Tres usuarios** | Los mismos dos, más `carla` para la demo de bloqueo, sin afectar a `ana`. |
| C. Un usuario por escenario | Uno por cada demo. |

**Recomiendo B.** Limitación técnica: **una passkey no se puede precargar**, porque la clave privada la genera el autenticador. El TOTP sí se puede precargar con un secreto fijo, que sería ficticio pero estaría en el repositorio.

**Instructor:**

> B, con TOTP precargado con secreto fijo

### Pregunta 3: ¿con qué se identifica el usuario y qué pasa con la confirmación del correo?

**Agente:** La plantilla de Identity usa el correo y exige confirmarlo, pero el envío real de correo está fuera de alcance.

| Opción | Qué implica |
|---|---|
| **A. Correo ficticio, sin confirmación** | Correos `@cryptolab.test` (dominio reservado por RFC 2606). |
| B. Confirmación simulada | El enlace aparece en pantalla o en el log. |
| C. Nombre de usuario | Hay que cambiar la plantilla. |

**Recomiendo A.** B dejaría el enlace en los logs, y eso choca con el tema 9.

**Instructor:**

> Opción A: el usuario se identifica con un correo ficticio del dominio .test y no se exige confirmar el correo al registrarse. Los correos que la app sí envíe (restablecer contraseña y avisos de seguridad, según lo que definamos en recuperación) se capturan con Mailpit, que corre en un contenedor Docker con la imagen axllent/mailpit:v1.34.0@sha256:23a2ef85bc50853ab3093645d1d64679afd8887e89da5e48a88940c172591a4e en una versión fijada. No entrega nada fuera de la máquina, y las pruebas E2E leen los correos con su API. Nunca se escriben enlaces ni tokens en los logs.
>
> Preferencia del proyecto: las herramientas de desarrollo corren en contenedores, no se instalan en la máquina del desarrollador. Luego decidimos si para el desarrollo trabajamos en Devcontainer o con lo que ya tengo instalado en la Mac. Anota Mailpit como la opción a utilizar y como pendiente el uso de devcontainer, ya que también hay que validar que funcione con Cursor (no sé si eso es posible y cómo, pero lo vemos después de que la POC funcione con lo que tenemos ya instalado).

**Agente (nota):** Hay una tensión que anoto como cambio sugerido. La demo nativa (Propuesto) ahora necesita Docker para Mailpit, y el SDK de .NET ya está instalado en la Mac.

---

## Tema 2: inicio de sesión con contraseña y TOTP

### Pregunta 4: política de contraseñas

**Agente:**

| Opción | Regla |
|---|---|
| A. NIST SP 800-63B rev. 4 | Mínimo 15, u 8 con un segundo factor; máximo de al menos 64; sin reglas de composición ni caducidad; lista de prohibidas. |
| B. Predeterminada de Identity | Mínimo 6, con mayúscula, minúscula, dígito y símbolo. |
| **C. A con un mínimo de 12** | Alineado con OWASP ASVS 5.0. |

**Recomiendo C.** Permite contrastar en clase la política moderna con las reglas de composición de la plantilla. La lista de prohibidas sería local, sin consultar Have I Been Pwned.

**Instructor:**

> Sí, Docker Desktop ya está instalado en la Mac. Respecto a la nueva pregunta: C, mínimo 12, con lista local de prohibidas

### Pregunta 5: ¿es obligatorio el TOTP para un usuario nuevo?

**Agente:**

| Opción | Flujo |
|---|---|
| **A. TOTP obligatorio en el registro** | La cuenta no se activa sin confirmar el TOTP; después se ofrece la passkey. |
| B. TOTP o passkey | Al menos uno de los dos. |
| C. TOTP opcional | El comportamiento por defecto de Identity. |

**Recomiendo A.** Garantiza que la contraseña sola nunca da acceso. C contradice el alcance base.

**Instructor:**

> Opción A: el TOTP es obligatorio para quien inicia sesión con contraseña. La passkey es un camino aparte y no lleva TOTP. Agrega estos requisitos:
>
> 1. Para activar el TOTP, el usuario confirma con un código válido.
> 2. La página de activación muestra la clave de configuración en texto y un código QR con la misma clave. El QR se genera en el servidor como SVG con Net.Codecrete.QrCodeGenerator 3.2.1, como indica la guía de Microsoft para Blazor Web App. La clave en texto se muestra siempre: sirve para pegarla en la misma computadora y la usan las pruebas E2E. Dependencia aprobada por el instructor.
> 3. La clave y la URI otpauth:// son secretos: se muestran solo durante la activación, la respuesta lleva Cache-Control: no-store, y nunca van a logs, URLs ni telemetría.
> 4. La semilla se cifra en la aplicación antes de guardarla, con AES-GCM y el id del usuario como dato asociado. Se usa cifrado de sobre: la clave de datos se guarda cifrada con una clave maestra que vive fuera de la base de datos, en un servicio de claves; cuál se usa en el laboratorio se decide en el diseño. Cada registro guarda la versión de la clave para poder rotarla. El cifrado del motor de base de datos no basta, y SQLite no lo tiene.
>
> Precisión al requisito 4: en el laboratorio, la clave maestra vive en un archivo de texto aparte, fuera de la base de datos y fuera de Git, con extensión .key, que el .gitignore ya excluye. Es solo para mostrar el patrón de cifrado de sobre, no una solución real: el archivo queda en la misma máquina que la base. El código y el README deben decirlo explícitamente y explicar que en producción la clave maestra iría en un KMS o un HSM. No se usa OpenBao.
>
> 5. Un código TOTP que ya se aceptó no se acepta otra vez (RFC 6238 §5.2, NIST SP 800-63B-4), y se tolera como máximo un periodo de 30 segundos de diferencia. Identity, tal como viene, acepta el mismo código durante unos 2,5 minutos.
> 6. El límite de intentos cuenta los códigos incorrectos. El bloqueo se alarga con cada repetición (los 5 minutos fijos de Identity permiten unos 1.440 intentos al día). Un fallo de TOTP significa que la contraseña ya fue acertada: se avisa al usuario por correo y, tras varios fallos, se le exige cambiar la contraseña. Los valores exactos se definen en el diseño.
> 7. Al activar el TOTP se entregan códigos de recuperación de un solo uso, que se muestran una sola vez y se guardan con hash (NIST SP 800-63B-4). Identity, tal como viene, los guarda en texto claro. La política de uso y regeneración se define en el tema de recuperación.
> 8. Las pruebas E2E leen la clave en texto de la página y calculan el código con la librería otpauth 9.6.0 (npm), solo como dependencia de desarrollo en tests/e2e. Dependencia aprobada por el instructor. Incluye una prueba negativa: usar dos veces el mismo código debe fallar.
> 9. Los fallos de contraseña también cuentan para el bloqueo. La plantilla de Identity usa lockoutOnFailure: false.

**Agente (nota):** Comprobé que el `.gitignore` excluye `*.key`. Anoto como cambio sugerido al plan maestro (§8) la excepción del archivo `.key`.

### Pregunta 6: aclaración, ¿qué se exige en el registro?

**Agente:** "La passkey es un camino aparte" deja abierto cómo nace una cuenta.

| Opción | Flujo |
|---|---|
| **A. Siempre contraseña con TOTP** | La passkey se agrega después; todo usuario tiene los dos caminos. |
| B. Contraseña con TOTP, o solo passkey | Permite cuentas sin contraseña. |
| C. Las dos cosas obligatorias | Contraseña con TOTP y passkey en el registro. |

**Recomiendo A.** Siempre hay un respaldo, y la recuperación se simplifica. B obliga a diseñar la recuperación de cuentas que solo tienen passkey.

**Instructor:**

> Opción A. Es el flujo de la plantilla de Identity en .NET 10: el registro crea la cuenta con contraseña y la passkey se agrega después desde la gestión de la cuenta.
>
> - Al registrarse, el usuario activa el TOTP (requisitos de la pregunta 5) y recibe los códigos de recuperación. La cuenta no queda activa hasta confirmar el TOTP.
> - Después se le ofrece registrar una passkey, sin obligarlo.
> - Todo usuario tiene los dos caminos de inicio de sesión: passkey, o contraseña con TOTP.
> - Las cuentas solo con passkey quedan fuera de alcance, porque exigen diseñar una recuperación sin contraseña. Anótalo en "Fuera de alcance" con esa razón.

---

## Tema 3: passkeys

### Pregunta 7: ¿varias passkeys por usuario? ¿Cómo se nombran?

**Agente:**

| Opción | Regla |
|---|---|
| **A. Varias, con nombre editable** | Nombre sugerido por el AAGUID o "Passkey N"; la lista muestra creación, último uso y si está sincronizada; con un máximo. |
| B. Varias, con nombre obligatorio | El usuario escribe el nombre al registrarla. |
| C. Una sola | Registrar una nueva reemplaza la anterior. |

**Recomiendo A, con un máximo de 10.** El nombre es texto del usuario: se valida y se muestra codificado, para prevenir el XSS.

**Instructor:**

> A, con máximo de 10 passkeys

### Pregunta 8: ¿quién elimina una passkey y con qué confirmación?

**Agente:**

| Opción | Regla |
|---|---|
| **A. Solo el dueño, con reautenticación reciente** | Por ejemplo, de los últimos 5 minutos; con confirmación, aviso por correo y auditoría. |
| B. Solo el dueño, con un "¿Seguro?" | Basta la sesión actual. |
| C. El dueño o un administrador | Agrega un rol de administrador. |

**Recomiendo A.** Quien robe la sesión no debería poder borrar credenciales solo con la cookie.

**Instructor:**

> Opción A, con estos cambios: no hay ventana de 5 minutos. La reautenticación se pide siempre, justo antes de cada acción sensible, aunque el usuario acabe de iniciar sesión: el inicio de sesión no cuenta como reautenticación. Motivo: un phishing con proxy roba una sesión recién creada, y cualquier ventana medida desde la última autenticación lo dejaría pasar.
>
> - La reautenticación sirve para una sola acción, se consume al usarla y vence en 2 minutos si no se usa.
> - La regla (reautenticación, confirmación en pantalla, aviso por correo y registro en la auditoría) se aplica a toda acción que cambie credenciales: agregar o eliminar una passkey, cambiar la contraseña, desactivar o reconfigurar el TOTP y regenerar los códigos de recuperación. Agregar una passkey es el caso más peligroso, porque el atacante podría dejar la suya en la cuenta. Si ya respondimos algo distinto sobre agregar passkeys, ajústalo a esta regla.
> - Sin excepciones: el ofrecimiento de registrar una passkey después del alta también pide reautenticación.
> - Si la reautenticación es con TOTP, aplica el un solo uso: el código con el que el usuario inició sesión no sirve, hace falta el siguiente.
> - Si la acción la inicia la web y no el servidor de identidad, se usa el mecanismo estándar de OIDC (prompt=login o max_age=0) y se valida auth_time en el ID token. Cómo se implementa se decide en el diseño.
>
> Casos negativos adicionales: agregar una passkey con una sesión recién iniciada pero sin reautenticación; usar una reautenticación vencida; usar una misma reautenticación para dos acciones.

**Agente (nota):** Una consecuencia: justo después del alta, el usuario tiene que esperar hasta 30 segundos por un código TOTP nuevo, y a las pruebas E2E les pasa lo mismo. Queda como pendiente para el diseño.

### Pregunta 9: ⚠ contradicción detectada

**Agente:** En la pregunta 6 aprobaste que todo usuario tiene los dos caminos y que el TOTP es obligatorio. Pero ahora mencionas "**desactivar** o reconfigurar el TOTP". Si se desactiva, el usuario entraría solo con contraseña.

| Opción | Regla |
|---|---|
| **A. No se puede desactivar, solo reconfigurar** | Se reemplaza la semilla y nunca se queda sin TOTP. |
| B. Desactivar y reconfigurar en la misma acción | Equivale a A, con otra interfaz. |
| C. Se puede desactivar | Mientras tanto, solo se entra con passkey. |

**Recomiendo A.** Respeta lo aprobado y quita el botón "Disable 2FA" de la plantilla.

**Instructor:**

> Opción A. El TOTP no se puede desactivar: se quitan de la plantilla de Identity la página Disable2fa y el botón "Disable 2FA". En la pregunta 8, donde dije "desactivar o reconfigurar el TOTP", queda solo "reconfigurar el TOTP".
>
> Reconfigurar significa reemplazar la semilla, con este orden:
>
> 1. Reautenticación según la regla de la pregunta 8 (justo antes, un solo uso, 2 minutos). Puede hacerse con la semilla actual o con una passkey.
> 2. Se genera la semilla nueva y se muestra con su QR y su clave en texto.
> 3. El usuario confirma con un código de la semilla nueva.
> 4. Recién entonces se reemplaza la semilla anterior. Hasta ese momento la anterior sigue activa: si el usuario abandona a la mitad, la cuenta nunca queda solo con contraseña. La plantilla de Identity (página ResetAuthenticator) hace lo contrario: desactiva la verificación en dos pasos y borra la semilla antes de configurar la nueva. Esa página se reemplaza.
> 5. La semilla nueva se cifra con la clave de datos vigente (requisito 4), se avisa por correo y queda en la auditoría.
>
> Casos negativos: intentar desactivar el TOTP por cualquier ruta (página o petición directa); abandonar la reconfiguración a la mitad y comprobar que la semilla anterior sigue funcionando y la nueva no; usar un código de la semilla anterior después de confirmar la nueva.

### Pregunta 10: verificación de usuario (UV)

**Agente:**

| Opción | Efecto |
|---|---|
| **A. `required`** | Se rechaza UV = 0; la passkey vale como factor múltiple por sí sola. |
| B. `preferred` | Una llave sin PIN entraría solo con tocarla. |
| C. `discouraged` | Solo prueba la posesión del dispositivo. |

**Recomiendo A.** Es lo que justifica que la passkey no lleve TOTP. El caso negativo se prueba con `isUserVerified: false` en el autenticador virtual.

**Instructor:**

> Opción A, required en registro y autenticación

### Pregunta 11: atestación

**Agente:**

| Opción | Efecto |
|---|---|
| **A. `none`** | Se acepta cualquier autenticador que cumpla con UV. |
| B. `direct` con lista de permitidos | Bloquea iCloud Keychain y Google Password Manager, y necesita internet para el FIDO Metadata Service. |
| C. `direct` informativo | Se pide y se muestra, pero no bloquea. |

**Recomiendo A.** B rompería la demo con Touch ID. Consecuencia: con `none`, el navegador puede poner el AAGUID en ceros, y el nombre sugerido caería en "Passkey N". Se verifica en la POC.

**Instructor:**

> Opción A, attestation none

### Pregunta 12: RP ID en local

**Agente:** Ya está decidido que el RP ID es el dominio del servidor de identidad. Falta el nombre de host en local.

| Opción | Consecuencias |
|---|---|
| **A. `localhost` con puertos fijos** | Funciona igual en todos los sistemas operativos y en la CI. Las cookies no se separan por puerto, así que se usan nombres distintos con prefijo `__Host-`. |
| B. Dominios `.test` en `/etc/hosts` | Se parece más a producción, pero exige mkcert y editar `hosts` en cada máquina. |

**Recomiendo A.** Además, permite mostrar dos ataques que fallan: un origin incorrecto en otro puerto, y `127.0.0.1` (el RP ID no puede ser una IP).

**Instructor:**

> Opción A, localhost con puertos fijos

---

## Tema 4: recuperación

### Pregunta 13: contraseña olvidada y "lo perdí todo"

**Agente:** Varios casos ya se resuelven con lo aprobado (si se pierde la passkey, se entra con contraseña y TOTP; si se pierde el TOTP, se entra con la passkey). Faltan la contraseña olvidada y el caso de perderlo todo.

| Opción | Regla |
|---|---|
| **A. Correo más segundo factor** | El enlace por Mailpit no basta: se pide además TOTP, un código o una passkey. Si se perdió todo, el instructor restablece la cuenta con un comando. |
| B. Solo el correo | Como en la plantilla. |
| C. Sin restablecimiento | Todo pasa por el instructor. |

**Recomiendo A.** Con B, quien controle el correo entra con un solo factor.

**Instructor:**

> Opción A, con estas precisiones:
>
> 1. El enlace de restablecimiento vence en 15 minutos (Identity trae 1 día por defecto: hay que configurar TokenLifespan). Deja de servir en cuanto se cambia la contraseña, porque cambia el sello de seguridad.
> 2. El segundo factor (TOTP, código de recuperación o passkey) se pide después de abrir el enlace y antes de fijar la contraseña. Sus fallos cuentan para el límite de intentos (requisito 6 de la pregunta 5).
> 3. "Olvidé mi contraseña" responde igual exista o no la cuenta, para no revelar qué correos están registrados.
> 4. Reviso mi respuesta a la pregunta 3: al registrarse se confirma el correo con un enlace que llega por Mailpit, porque el correo ahora es parte de la recuperación. La plantilla de Identity solo envía el enlace de restablecimiento si el correo está confirmado.
> 5. Si el usuario lo perdió todo, el comando local del instructor no fija ni muestra una contraseña: elimina las passkeys, la semilla TOTP y los códigos de recuperación, cierra las sesiones y envía por Mailpit un enlace de un solo uso para configurar de nuevo la contraseña y el TOTP. Así el instructor nunca conoce la credencial del usuario. Queda en la auditoría. La verificación real de identidad queda fuera de alcance.
> 6. El restablecimiento cierra las demás sesiones del usuario. Por defecto Identity revisa el sello de seguridad cada 30 minutos, así que las otras sesiones seguirían vivas hasta media hora: los detalles van en el tema 5.
>
> Casos negativos adicionales: la respuesta de "Olvidé mi contraseña" es igual para un correo registrado y uno que no existe; usar el enlace después de que la contraseña ya cambió.

**Agente (nota):** Lo mismo aplica al registro: si alguien se registra con un correo existente, la pantalla también debería responder igual. ¿Lo decides ahora o queda para el diseño?

### Pregunta 14: uso de los códigos de recuperación

**Agente:**

| Opción | Regla |
|---|---|
| A. Reconfiguración obligatoria | Al usar un código, el usuario no puede seguir hasta reconfigurar el TOTP. |
| **B. Reconfiguración sugerida** | Cada uso consume el código, avisa por correo y muestra cuántos quedan; con 3 o menos, se sugiere regenerarlos. |
| C. Como B, sin aviso | Sin correo ni sugerencia. |

**Recomiendo B.** Quien usa un código puede no tener un autenticador nuevo a mano.

**Instructor:**

> Decídelo ya: el registro responde siempre igual en pantalla ("te enviamos un correo para confirmar tu cuenta"), exista o no el correo. Si ya existe, no se crea nada y el correo avisa que ya tiene una cuenta, con un enlace para restablecer la contraseña. Se reemplaza el mensaje de la plantilla de Identity que muestra en pantalla que el correo ya está en uso. Que el tiempo de respuesta tampoco lo delate se revisa en el diseño. Caso negativo: registrarse con un correo existente y comprobar que la pantalla es igual que con uno nuevo.
>
> Respecto a la pregunta: Opción B, con este ajuste: al entrar con un código de recuperación, además de lo que propones, se muestra un aviso visible para reconfigurar el TOTP, sin obligar. Usar un código suele significar que el usuario perdió el teléfono, y la semilla anterior sigue activa hasta que la reemplace. El correo de aviso dice lo mismo: "Si perdiste tu teléfono, reconfigura la app autenticadora; si no fuiste tú, cambia tu contraseña, porque alguien ya la conoce."
>
> Regenerar los códigos sigue la regla de la respuesta 8. Si el usuario no tiene TOTP ni passkey, la reautenticación consume otro código de recuperación.

---

## Tema 5: sesión

### Pregunta 15: tiempos de la sesión

**Agente:**

| Opción | Inactividad | Máximo |
|---|---|---|
| A. Banca típica | 10 minutos | 8 horas |
| B. Máximo permitido por NIST AAL2 | 1 hora | 24 horas |
| **C. Intermedia** | 15 minutos | 8 horas |

**Recomiendo C.** El máximo es absoluto (no se renueva con la actividad), ni el servidor de identidad ni el refresh token duran más, y el perfil de demostración acorta los tiempos.

**Instructor:**

> Sí, vamos con la C

### Pregunta 16: qué revoca la sesión

**Agente:** Propongo esta tabla. Cerrar sesión cierra la actual. Cualquier cambio de credenciales cierra las demás y mantiene la actual. Restablecer la contraseña y el comando del instructor cierran todas. "Cerrar" significa borrar el ticket de la web, cerrar la sesión del servidor de identidad y revocar los refresh tokens, sin esperar los 30 minutos del sello de seguridad.

**Instructor:**

> Apruebo la tabla, con estas precisiones:
>
> 1. Propagación a la web: los cambios de credenciales ocurren en el servidor de identidad, pero las sesiones de la web están en su propio SessionStore. El servidor de identidad avisa a la web con OpenID Connect Back-Channel Logout 1.0 (logout token firmado con sub y sid) y la web borra los tickets de esas sesiones. Para eso, cada ticket del SessionStore guarda el usuario y el sid. Verifica en la POC si OpenIddict lo soporta; si no, se decide entre implementarlo o la alternativa simple (revocar los refresh tokens y cerrar la sesión de la web cuando falle la renovación, con un retraso de lo que dure el access token).
> 2. Sello de seguridad: Identity lo actualiza al cambiar o restablecer la contraseña y al reiniciar el autenticador, pero no al agregar o eliminar una passkey ni al regenerar los códigos de recuperación. Se llama a UpdateSecurityStampAsync en todos los eventos de la tabla, incluida la reconfiguración del TOTP, que es código propio. En el servidor de identidad, el sello se revisa en cada petición (ValidationInterval = 0) para que el cierre sea inmediato, y la sesión actual se renueva después del cambio.
> 3. "Cerrar sesión" cierra también la sesión del servidor de identidad en ese dispositivo (RP-Initiated Logout, endpoint de cierre de sesión), para que el siguiente "Iniciar sesión" pida credenciales.
> 4. Riesgo residual: con el BFF el navegador nunca recibe el access token, así que al borrar el ticket la cookie robada deja de servir. El riesgo de un access token vigente solo aplica si se filtra desde el servidor. Anótalo así, con la introspección en "Fuera de alcance".
>
> Casos negativos adicionales: después de cerrar sesión, "Iniciar sesión" pide credenciales; después de agregar una passkey en un dispositivo, la sesión del otro dispositivo en la web y en el servidor de identidad deja de servir.

**Agente (nota):** Back-Channel Logout es una pieza que el ADR 0001 no menciona. Queda como cambio sugerido al ADR, después de la POC.

---

## Tema 6: cuentas y transferencias

### Pregunta 17: cuántas cuentas y cómo nacen

**Agente:**

| Opción | Regla |
|---|---|
| **A. Dos cuentas por usuario** | Corriente y ahorro. Al usuario registrado se le crean con saldo inicial. |
| B. Dos cuentas, pero saldo solo en las precargadas | El usuario registrado empieza en cero. |
| C. Una cuenta | Una cuenta con saldo. |

**Recomiendo A.** Permite transferir entre cuentas propias y a terceros, y hacer la demo completa de alta → transferencia. No hay forma de "agregar dinero". Los números de cuenta no son secuenciales, aunque eso no es un control: lo que protege es validar el dueño.

**Instructor:**

> Opción A, con dos cuentas por usuario

### Pregunta 18: moneda

**Agente:**

| Opción | Moneda |
|---|---|
| **A. Una moneda con 2 decimales** | Por ejemplo, USD. |
| B. Una moneda sin decimales | Por ejemplo, CLP o COP. |
| C. Varias monedas | Con conversión. |

**Recomiendo A.** Regla en cualquier caso: los montos se guardan como enteros en centavos (`long`), nunca en `double`. En SQLite, EF Core guarda `decimal` como texto.

**Instructor:**

> Opción A, en USD, montos en centavos como long

### Pregunta 19: transferencias a terceros

**Agente:**

| Opción | Flujo |
|---|---|
| **A. Número de cuenta libre, con confirmación** | El resumen muestra el titular enmascarado. |
| B. Beneficiarios registrados | Hay que inscribir al destinatario antes de transferirle. |
| C. Sin terceros | Solo cuentas propias. |

**Recomiendo A.** B es el control real de los bancos, pero agrega un módulo entero. C deja fuera el caso negativo central del plan maestro.

**Instructor:**

> Opción A, con beneficiarios registrados en fuera de alcance

### Pregunta 20: validaciones y límites

**Agente:** Propongo: mínimo 1 centavo, sin sobregiro, USD 5.000 por operación a terceros, USD 10.000 diarios por usuario en una **ventana móvil de 24 horas** (con el día calendario se podría transferir el límite a las 23:59 y otra vez a las 00:00), y entre cuentas propias solo se valida el saldo. Orden de las validaciones en la API: autenticación → dueño → formato → destino → límites → saldo.

**Instructor:**

> Apruebo los valores y reglas tal como están

### Pregunta 21: idempotencia y concurrencia

**Agente:** Propongo:

- **Idempotencia:** clave UUID generada por la BFF; con la misma clave y la misma petición se devuelve el resultado original, y con otra petición se rechaza; las claves duran 24 horas.
- **Concurrencia:** débito, crédito y movimiento en una transacción; el saldo se descuenta con una condición en la misma sentencia; nunca leer y después actualizar.
- **Demo:** con USD 100, 10 transferencias de USD 20 en paralelo deben dejar pasar exactamente 5.

**Instructor:**

> Apruebo la propuesta, con estas precisiones:
>
> 1. La clave de idempotencia sigue la misma regla que el saldo: índice único sobre (usuario, clave), y la clave se inserta dentro de la misma transacción que la transferencia. Si llega la misma clave mientras la primera sigue en proceso, se responde 409 Conflict sin ejecutar. Se guarda el resultado final, incluidos los rechazos de negocio como saldo insuficiente, para devolver lo mismo en un reintento. El hash se calcula sobre los campos de la transferencia (cuenta de origen, cuenta de destino, monto), no sobre el JSON tal cual llega.
> 2. El límite diario usa el mismo patrón que el saldo: un acumulado por cuenta y día que se actualiza con una condición en la misma sentencia (total + monto <= límite). Sumar los movimientos del día y después decidir no está permitido: en otros motores, como PostgreSQL con READ COMMITTED, dos transacciones pueden ver la misma suma.
> 3. Los montos se guardan como enteros en la unidad mínima (centavos, tipo long), no como decimal. En SQLite, EF Core guarda decimal como texto y solo compara bien en consultas LINQ; en SQL directo la comparación sería de texto. Las fechas, en DateTime UTC.
> 4. Si se usa otro motor, las cuentas se actualizan siempre en el mismo orden (por id) para evitar bloqueos mutuos entre A→B y B→A.
>
> Casos negativos adicionales: dos peticiones con la misma clave al mismo tiempo, que deben producir un solo movimiento; comparar montos como 100.00 y 20.00 para confirmar que no hay comparación de texto.

### Pregunta 22: ⚠ contradicción detectada

**Agente:** La precisión 2 contradice la pregunta 20.

| | Pregunta 20 (aprobada) | Precisión 2 |
|---|---|---|
| Alcance | Por usuario | Por cuenta |
| Ventana | Móvil de 24 horas | Por día |

Además, las dos reglas no encajan: una ventana móvil no tiene un único registro que actualizar con una condición.

| Opción | Cómo se hace atómico |
|---|---|
| A. Mantener la pregunta 20 y serializar por usuario | Se bloquea una fila del usuario y luego se suman las últimas 24 horas. |
| B. Por usuario y día calendario UTC | Acumulado con la condición en la sentencia; reaparece el problema de las 23:59 y las 00:00. |
| C. Por cuenta y día | El usuario duplica el límite usando sus dos cuentas. |

**Recomiendo B**, porque usa un solo patrón y es más fácil de explicar.

**Instructor:**

> Opción: A. Mantener la pregunta 20 y serializar por usuario

**Comentario para la clase:** el instructor no siguió la recomendación del agente. Prefirió mantener la regla de negocio más segura y aceptar un segundo patrón técnico. El agente propone; la decisión es humana.

### Pregunta 23: historial de movimientos

**Agente:** Propongo:

- movimientos por cuenta, paginados, con la contraparte enmascarada;
- movimientos inmutables;
- una descripción de hasta 140 caracteres, mostrada codificada (es la vía clásica de un XSS almacenado);
- si la cuenta es ajena, la respuesta es **404 y no 403**, para no confirmar que existe.

**Instructor:**

> Apruebo la propuesta del historial tal como está

---

## Tema 7: reautenticación

### Pregunta 24 (primer intento): ¿qué transferencias piden reautenticación?

**Agente:** Propongo: transferencias a terceros desde USD 1.000, con *dynamic linking* (la reautenticación queda ligada al origen, el destino y el monto).

**Instructor:**

> ¿Cuánto saldo tienen las cuentas?

### Interrupción: los saldos

**Agente:** Todavía no lo definimos. Esta es mi propuesta, pensada para cada demo:

| Usuario | Corriente | Ahorro | Demo |
|---|---:|---:|---|
| `ana` | 15.000 | 5.000 | El rechazo viene del límite y no del saldo; montos bajo y sobre el umbral. |
| `bruno` | 800 | 200 | Víctima en el ataque de cuenta ajena; saldo insuficiente. |
| `carla` | 100 | 1.000 | Carrera de concurrencia y bloqueo. |
| Usuario registrado | 2.000 | 0 | Transferencias bajo y sobre el umbral, en vivo. |

Además, un *seed* determinista y una forma documentada de volver al estado inicial.

**Instructor:**

> Sí, apruebo los saldos que dices

### Pregunta 24: ¿qué transferencias piden reautenticación?

**Agente:**

| Opción | Regla |
|---|---|
| **A. A terceros desde USD 1.000** | Las transferencias entre cuentas propias nunca la piden. |
| B. Toda transferencia a terceros | Siempre se pide. |
| C. Como A, más la primera transferencia a un destino nuevo | Se parece a los beneficiarios registrados. |

**Recomiendo A**, con *dynamic linking*.

**Instructor:**

> Opción A, con el umbral de USD 1.000 en la configuración, y con estas precisiones:
>
> 1. El umbral es acumulado, no por operación: se pide reautenticación si las transferencias a terceros hechas sin reautenticación en las últimas 24 horas, más la actual, superan el umbral. Una transferencia reautenticada no suma al acumulado. Se calcula dentro de la sección serializada por usuario de la pregunta 22. Es la misma idea que el artículo 16 de las normas técnicas de PSD2 sobre autenticación reforzada (monto acumulado desde la última autenticación reforzada), y cierra el caso de partir en varias transferencias de USD 999.
> 2. Apruebo el dynamic linking: la reautenticación queda ligada a la cuenta de origen, la de destino y el monto exactos.
> 3. El límite diario de la pregunta 20 debe ser mayor que el umbral, y los saldos de prueba deben permitir la demostración de USD 2.000.
> 4. Para el diseño, partir de los estándares: RFC 9470 (OAuth 2.0 Step Up Authentication Challenge) para que la API pida la reautenticación, y la idea de RFC 9396 (Rich Authorization Requests) para ligarla a la operación. No hace falta implementarlos completos.
>
> Casos negativos: cambia el de USD 999 por este: varias transferencias de USD 999 que juntas superan USD 1.000 deben pedir reautenticación a partir de la segunda. Las pruebas E2E usan un usuario por prueba para que el acumulado de una no afecte a otra.

**Agente (nota):** Tu regla es más estricta que PSD2, que reinicia el acumulado con cada autenticación reforzada. Lo dejo escrito para que la diapositiva no diga que es exactamente PSD2.

### Pregunta 25: ¿con qué factor se reautentica el usuario?

**Agente:** Hasta ahora quedó caso por caso: passkey, solo el TOTP (pregunta 9) o solo un código (pregunta 14).

| Opción | Factores |
|---|---|
| **A. Passkey, o contraseña con TOTP** | Como un inicio de sesión completo. |
| B. Passkey, o solo el TOTP | Sin la contraseña. |
| C. Solo passkey, con respaldo | Contraseña con TOTP si no tiene passkey. |

**Recomiendo A.** Con B, quien robe la sesión y vea un código TOTP podría hacer cambios sin la contraseña. **Habría que corregir las respuestas 9 y 14.**

**Instructor:**

> Opción A. Corrige las respuestas 9 y 14: el TOTP y el código de recuperación van siempre acompañados de la contraseña cuando se usan para reautenticarse.
>
> Agrega:
>
> - Si el usuario tiene passkey, la página de reautenticación la ofrece primero, sin obligar a usarla.
> - Los fallos en la reautenticación cuentan para el mismo límite de intentos que el inicio de sesión.
> - Se documenta como limitación que la reautenticación con contraseña y TOTP no resiste un phishing con proxy; solo la passkey lo resiste.
> - La C se descarta porque deja sin salida a quien perdió su única passkey: no podría reautenticarse para eliminarla.

---

## Tema 8: datos sensibles y secretos

### Pregunta 26: ¿cómo se aplica el pepper?

**Agente:**

| Opción | Rotación |
|---|---|
| **A. Cifrar el hash con AES-GCM** | Se vuelve a cifrar cada hash sin el usuario. |
| B. HMAC antes del hash | Solo se puede rotar cuando el usuario inicia sesión. |

**Recomiendo A.** Usa el mismo patrón que la semilla TOTP. El pepper va en un archivo `.key` distinto del de la clave maestra.

*(El agente atribuyó las dos opciones a la cheat sheet de OWASP. Se corrigió en la pregunta 27.)*

**Instructor:**

> Opción A, con el pepper en un archivo .key distinto del de la clave maestra. El cifrado del hash usa el id del usuario como dato asociado, igual que la semilla TOTP, para que un hash cifrado no se pueda copiar a la fila de otro usuario.

### Pregunta 27: algoritmo del hash

**Agente:**

| Opción | Algoritmo |
|---|---|
| **A. PBKDF2-HMAC-SHA512 de Identity** | 210.000 iteraciones. |
| B. Argon2id | Necesita una dependencia nueva. |
| C. Valor por defecto | 100.000 iteraciones. |

**Recomiendo A.** Usa el algoritmo del framework, sin dependencias nuevas.

**Instructor:**

> Opción A, pero con 220.000 iteraciones, no 210.000: es el valor actual de OWASP para PBKDF2-HMAC-SHA512 y el que usa la presentación. Ya verifiqué en el código fuente de Identity (rama release/10.0) que el valor por defecto es 100.000 y que devuelve SuccessRehashNeeded cuando el hash tiene menos iteraciones que las configuradas. En la POC solo queda comprobar que el envoltorio del pepper conserve ese flujo.
>
> Corrección a la pregunta 26: la versión actual de la cheat sheet de OWASP describe el pepper solo como HMAC antes o después del hash, y dice que cambiarlo obliga a que los usuarios restablezcan su contraseña. Cifrar el hash no está ahí: es el enfoque que publicó Dropbox en 2016 ("How Dropbox securely stores your passwords") para poder rotar el pepper. Se mantiene la opción A; corrige la fuente en los requisitos.

**Comentario para la clase:** el agente se equivocó en dos datos verificables, una fuente y un valor. Por eso la regla 4 del código exige documentar la fuente de cada valor de seguridad, y por eso una persona la verifica.

### Pregunta 28: rotación de las claves

**Agente:** Propongo:

- un comando local por clave (maestra, de datos y pepper);
- al iniciar, la app verifica que existen todas las versiones en uso;
- archivos con permisos `600`;
- rotación manual.

**Instructor:**

> Apruebo, con dos precisiones:
>
> 1. Si la aplicación no arranca porque falta una versión de clave, el usuario no ve detalles, pero el log del operador dice qué versión falta (sin el material), para poder corregirlo.
> 2. Se documenta la diferencia entre rotar por calendario y rotar por filtración: la rotación protege lo que se cifra de ahí en adelante, no deshace un robo. Si se filtró la base o un respaldo junto con la clave maestra, las semillas se consideran comprometidas y los usuarios reconfiguran el TOTP. Si se filtró junto con el pepper, los hashes quedan expuestos a fuerza bruta y se fuerza el cambio de contraseña. Rotar solo la clave maestra basta cuando no se filtraron ni la base ni un respaldo.

---

## Tema 9: auditoría y registros

### Pregunta 29: eventos y lo que nunca se registra

**Agente:** Propongo:

- **Auditoría:** una tabla a la que solo se agregan filas, separada del log técnico.
- **Eventos:** inicio de sesión, reautenticación, credenciales, cuenta, sesión, transferencias y claves.
- **Lo que nunca se registra:** contraseñas, códigos, semillas, claves, tokens, enlaces y respuestas de WebAuthn.
- **"Actividad reciente"** visible para el usuario.
- **Prueba automática** que falla si aparece un secreto de prueba en el log.

**Instructor:**

> Apruebo, con tres precisiones:
>
> 1. Si alguien intenta entrar con un usuario que no existe, no se registra el identificador tal como lo escribió (puede ser una contraseña escrita en el campo equivocado): se registra como "usuario desconocido".
> 2. Los datos que vienen del usuario (User-Agent, correo) se registran con logging estructurado, nunca concatenados, para evitar inyección en el log.
> 3. "Solo agregar filas" lo garantiza la aplicación, no la base: quien tenga acceso directo a la base puede editarla. Se documenta como limitación; en producción se usa un almacenamiento aparte de solo escritura o un usuario de base sin permisos de UPDATE ni DELETE.

---

## Tema 10: requisitos no funcionales

### Pregunta 30: idioma, navegadores, autenticadores, ejecución y accesibilidad

**Agente:** Propongo:

- interfaz en español;
- Safari y Chrome en macOS, y Chrome, Edge y Firefox en Windows y Linux;
- Touch ID para la demo;
- passkeys en E2E solo en Chromium;
- un script que levanta todo;
- funcionamiento sin internet;
- WCAG 2.2 AA en los flujos principales.

**Instructor:**

> Apruebo, con dos cambios:
>
> 1. No declaramos conformidad con WCAG 2.2 AA, porque exigiría auditarla. Se mantienen las prácticas concretas: uso con teclado, campos con etiquetas, errores anunciados a lectores de pantalla y autocomplete="one-time-code". El aviso de tiempo restante se muestra solo para la reautenticación.
> 2. El script que levanta Mailpit y los tres proyectos funciona en macOS, Windows y Linux.
>
> Indicación general: el alcance está creciendo más de lo que cabe en la práctica (50 minutos de demostración, con la aplicación construida con agentes antes de la clase).
>
> 1. No me preguntes la prioridad requisito por requisito. Al generar requirements.md, clasifica tú cada requisito en tres niveles: Imprescindible (se muestra en la demostración), Si da el tiempo (se implementa después de lo imprescindible) y Solo documentado (se explica en la teoría o queda como mejora). Yo reviso la clasificación completa una sola vez, en el documento.
> 2. Dime cuántas preguntas quedan. Para lo que falta, si hay una opción simple y correcta, aplícala y anótala como supuesto en requirements.md en lugar de preguntarme. Pregúntame solo lo que de verdad necesite una decisión mía.

---

## Temas 11 y 12, y resumen

**Agente:** No quedan preguntas que necesiten una decisión tuya. Los temas 11 (demostración en clase) y 12 (fuera de alcance) los resuelvo como supuestos: las demos salen de los casos negativos aprobados, y "Fuera de alcance" junta lo que se fue descartando. También aplico como supuestos lo Propuesto en la bitácora: SQLite, la app móvil y el healer de Playwright.

*(A continuación, el agente presentó un resumen de los 10 temas, los supuestos S-1 a S-5, los cambios sugeridos y los pendientes. El contenido aprobado está en [`docs/requirements.md`](../docs/requirements.md).)*

**Instructor:**

> Apruebo el resumen, con estos ajustes:
>
> 1. S-5: acepto el criterio, pero sin inflar lo imprescindible. Como referencia, espero en "Si da el tiempo": Back-Channel Logout (lo imprescindible es la alternativa simple), "Actividad reciente", los comandos de rotación de claves y el restablecimiento de contraseña por Mailpit. Para cada requisito imprescindible que no se vea en pantalla, anota en una línea por qué hace falta para que la demostración sea segura.
> 2. Sección 2: falta que, tras varios fallos de TOTP, se exige cambiar la contraseña (requisito 6 de la pregunta 5).
> 3. Pendientes: ya están verificados, con la fuente en la bitácora, qué eventos de Identity actualizan el sello de seguridad, la ventana del TOTP y los códigos en texto claro, las versiones de Net.Codecrete (3.2.1) y otpauth (9.6.0) y el digest de Mailpit. Márcalos como verificados.
> 4. Cambios sugeridos: el plan maestro (versión 0.4) y la bitácora ya están corregidos. El ADR 0001 se actualiza después de la POC de Back-Channel Logout; déjalo como cambio sugerido.
> 5. Las indicaciones sobre la presentación que pegué en la pregunta 5: ignóralas, la presentación se maneja aparte.
>
> Con eso, escribe docs/requirements.md y docs/user-stories.md.

## Cierre

Con la aprobación, el agente escribió:

- [`docs/requirements.md`](../docs/requirements.md): 31 requisitos funcionales, 16 no funcionales, 52 de seguridad y 7 supuestos, con la prioridad, el origen y el estado de cada uno.
- [`docs/user-stories.md`](../docs/user-stories.md): 24 historias con criterios Dado / Cuando / Entonces y casos negativos.

Al revisar los dos documentos, el instructor pidió cinco ajustes antes de aprobarlos: separar una auditoría mínima imprescindible, agregar a `dora` (una usuaria precargada sin TOTP) para mostrar la activación con el QR, limitar la frecuencia de la consulta del titular de una cuenta, precisar cuándo cae la otra sesión en la web con la versión simple de la revocación, y que la app nunca genere una clave nueva si falta un archivo `.key`.

**El único requisito que afecta al ADR 0001 es Back-Channel Logout (RS-24).** Queda como cambio sugerido, pendiente de la POC.

**En números:** 30 preguntas en 10 temas, 2 contradicciones detectadas por el agente, 2 correcciones del instructor a datos del agente y 1 cambio de reglas a mitad de la entrevista para controlar el alcance.
