# Prompt 02: POC de passkeys en el servidor de identidad OpenIddict

Etapa: POC previa a `stage-02-design`. Condición del [ADR 0001](../docs/adr/0001-web-and-api-architecture.md). Se ejecuta en Claude Code, desde la raíz del repositorio, en una rama `poc/passkeys-openiddict`.

---

## Rol

Actúa como ingeniero de backend que hace una prueba de concepto corta y desechable. Tu trabajo es **comprobar y documentar**, no construir el producto.

## Contexto que debes leer antes de empezar

1. `docs/adr/0001-web-and-api-architecture.md`: la arquitectura y la condición de la POC.
2. `docs/decision-log.md`: la fila "POC" y las decisiones de autenticación.
3. `docs/requirements.md`: sobre todo la sección "Preguntas abiertas → Pendientes de la POC", y los requisitos RF-06, RF-11, RS-03, RS-10, RS-12, RS-14, RS-23 y RS-24.
4. `CRYPTOLAB-MASTER-PLAN.md`, §5 (stack) y §12 (validación).

## Objetivo

Comprobar que la combinación exacta del ADR 0001 funciona: **passkeys de ASP.NET Core Identity (.NET 10) en la página de inicio de sesión de un servidor OpenIddict**, con una web cliente OIDC en otro puerto de `localhost`. Cada pieza está documentada por separado, pero la combinación no.

El resultado decide tres cosas:

- si el ADR 0001 queda aceptado sin condición;
- cómo se propaga el cierre de sesión a la web: con Back-Channel Logout o con la versión simple (RS-23), en un ADR nuevo;
- con qué valores y advertencias se diseñan RS-03, RS-10 y RF-11.

## Las siete comprobaciones

Para cada una, el informe dice: **Pasa**, **Falla**, **Parcial** o **No verificado**, con su evidencia. "No verificado" es un resultado válido; inventar uno no lo es.

| # | Qué se comprueba | Cómo | Criterio para "Pasa" | Requisitos |
|---|---|---|---|---|
| 1 | Los dos caminos de inicio de sesión en la página de OpenIddict | Desde la página del servidor de identidad, que sale de `/connect/authorize` y vuelve a él: (a) un usuario registra una passkey e inicia sesión con ella; (b) un usuario inicia sesión con contraseña y TOTP. | En los dos casos, la web cliente recibe el código, lo canjea con PKCE y queda con la sesión iniciada. En el camino (b), la página del segundo paso (`LoginWith2fa`) conserva la URL de regreso a `/connect/authorize`. No hace falta tocar el código interno de Identity ni de OpenIddict. | RF-06, RF-07, RF-08, ADR 0001 |
| 2 | Claims del token y `auth_time` | Inspeccionar el ID token después de entrar con passkey y con contraseña y TOTP. Repetir con `prompt=login` y con `max_age=0`. | El token dice cómo se autenticó el usuario (por ejemplo, con `amr`), y `auth_time` se actualiza cuando hay reautenticación. Si `prompt=login` o `max_age=0` no fuerzan una nueva autenticación, es Falla. | RS-14 |
| 3 | RP ID `localhost` con puertos distintos, y Playwright a través de las redirecciones | El servidor de identidad y la web en puertos fijos distintos. Una prueba Playwright en TypeScript, con el autenticador virtual de Chromium, recorre web → servidor de identidad → passkey → web. Otra prueba sirve una página desde el puerto de la web que intenta usar la passkey. El servidor de identidad y la web usan nombres de cookie distintos, con prefijo `__Host-`. | La prueba completa pasa. La passkey pedida desde el origin de la web se rechaza por el origin, aunque el RP ID sea válido. Las cookies de los dos componentes no se pisan: con las dos sesiones abiertas en el mismo navegador, iniciar o cerrar sesión en uno no borra ni reemplaza la cookie del otro. | RS-12, RS-21, RNF-06 |
| 4 | Back-Channel Logout en OpenIddict | Buscar en la documentación y en el código fuente de OpenIddict (versión que se use) si emite logout tokens de OpenID Connect Back-Channel Logout 1.0. Si existe, probarlo: cerrar la sesión en el servidor de identidad y comprobar que la web recibe el logout token con `sub` y `sid`. | Lo soporta y funciona. Si no lo soporta, el resultado es Falla y el informe estima qué haría falta para implementarlo. **En ese caso, probar la versión simple**, que es la imprescindible: revocar el refresh token en el servidor de identidad y comprobar que la web cierra la sesión cuando intenta renovarlo. La versión simple tiene su propio resultado en el informe. | RS-23, RS-24 |
| 5 | Verificación de usuario | Revisar el valor por defecto de `userVerification` en las opciones de passkeys de Identity. Configurar `required` y probar con el autenticador virtual con `isUserVerified: false`. Si el navegador bloquea la ceremonia antes de enviar la respuesta, eso no prueba la validación del servidor: agregar una prueba de integración (xUnit) que envíe al servidor una respuesta construida con el flag UV en 0 y compruebe que la rechaza. | Con `required`, **el servidor** rechaza la respuesta con UV = 0, tanto en el registro como en la autenticación. El informe distingue lo que bloqueó el navegador de lo que rechazó el servidor. | RS-10 |
| 6 | AAGUID con `attestation: none` | Registrar una passkey con Touch ID en Safari y en Chrome y ver qué AAGUID llega al servidor. **Este paso lo ejecuta el instructor**: el agente deja preparada la página y el lugar donde se ve el AAGUID. | Se documenta qué llega en cada navegador (el AAGUID real o ceros). No hay "Falla": el resultado decide si RF-11 sugiere nombres o usa siempre "Passkey N". | RF-11 |
| 7 | Envoltorio del pepper y `SuccessRehashNeeded` | Un `IPasswordHasher` que envuelve al de Identity y cifra el hash con AES-GCM (id del usuario como dato asociado). Pruebas xUnit: con 100.000 iteraciones guardadas y 220.000 configuradas, la verificación devuelve `SuccessRehashNeeded` y el hash se recalcula cifrado. | La prueba pasa, y un hash cifrado copiado a otro usuario no verifica. | RS-02, RS-03 |

Si una comprobación necesita una decisión que no está en los documentos, detente y pregunta. Si una falla, no busques un rodeo que cambie la arquitectura: documéntala y sigue con las demás.

## Qué se construye (lo mínimo)

- **Servidor de identidad:** OpenIddict con ASP.NET Core Identity y SQLite, con la página de inicio de sesión (passkey, o contraseña con TOTP) y un usuario de prueba.
- **Web cliente:** una Blazor Web App mínima, cliente OIDC con el flujo de código y PKCE, que muestre los claims del ID token. Sin cuentas ni transferencias.
- **Pruebas:** las pruebas Playwright de las comprobaciones 1 y 3, la prueba de integración de la comprobación 5 y las pruebas xUnit de la comprobación 7.

## Qué no se construye

- La API de cuentas y transferencias.
- Cuentas, saldos, transferencias, historial, reautenticación por monto ni idempotencia.
- El cifrado de la semilla TOTP, la rotación de claves, la auditoría ni los avisos por correo. Mailpit no hace falta.
- El *seed* con `ana`, `bruno`, `carla` y `dora`, el script de arranque ni el devcontainer.
- Diseño visual. La interfaz puede ser la de la plantilla.

## Reglas

- **Rama:** todo se hace en `poc/passkeys-openiddict`. El código de la POC **no se fusiona a `main`**: solo el informe de `docs/poc/`.
- **Entorno:** el .NET 10 ya instalado en la Mac (el que fija `global.json`). No instales nada en la máquina sin preguntar. En concreto:
  - **OpenIddict** usa claves efímeras (`AddEphemeralSigningKey` y `AddEphemeralEncryptionKey`), no certificados de desarrollo, que en macOS se guardan en el llavero.
  - **Playwright** usa el Chrome ya instalado (`channel: "chrome"`), sin descargar Chromium con `npx playwright install`. Si el autenticador virtual no funciona con ese canal, detente y pregunta.
  - **`dotnet-ef`** se instala como herramienta local del repositorio (con un manifiesto `.config/dotnet-tools.json`), no como herramienta global.
- **Dependencias:** solo las que la POC necesita: OpenIddict, ASP.NET Core Identity, EF Core con SQLite, xUnit y Playwright con TypeScript. Anota la versión exacta de cada una. Cualquier otra dependencia, pregunta antes.
- **Secretos:** nada de secretos reales. Las claves de firma y cifrado son de desarrollo y no van a Git. La clave del pepper de prueba se genera en la prueba.
- **Fuentes:** cada afirmación sobre el comportamiento de Identity u OpenIddict lleva su fuente: la documentación oficial, o el archivo y la rama del código fuente.
- **Resultados:** no inventes resultados de pruebas. Si algo no se pudo ejecutar, el resultado es "No verificado", con el motivo.
- **Documentos aprobados:** no modifiques el ADR, la bitácora, el plan maestro ni los requisitos. Lo que deba cambiar va en la sección "Cambios propuestos" del informe.
- **Comentarios:** el código de la POC es desechable. Basta con un encabezado por archivo y comentarios donde la decisión no sea obvia.
- **Documentación:** en español; identificadores en inglés.

## Entregable: `docs/poc/0001-passkeys-openiddict.md`

1. **Resumen:** una tabla con las siete comprobaciones y su resultado.
2. **Entorno:** sistema operativo, versión del SDK de .NET, versiones exactas de las dependencias, navegadores y sus versiones, y el SHA del último commit de la rama de la POC.
3. **Detalle por comprobación:**
   - qué se hizo;
   - qué pasó;
   - evidencia: el comando y su salida relevante, el nombre de la prueba, o una captura sin secretos en `docs/poc/evidence/`;
   - fuente de cada afirmación;
   - qué significa para los requisitos.
4. **Sorpresas:** lo que no se esperaba, aunque no estuviera en las siete comprobaciones.
5. **Cambios propuestos:**
   - **ADR nuevo, 0002, "Propagación del cierre de sesión":** Back-Channel Logout o la versión simple, según el resultado de la comprobación 4. Los ADR no se editan para agregar decisiones.
   - **ADR 0001:** solo cambia su estado (aceptado sin condición, o lo que corresponda).
   - **Bitácora y requisitos:** RS-10, RS-23, RS-24, RF-11 y RS-03.
6. **Recomendación:** aceptar el ADR 0001 sin condición, aceptarlo con cambios, o ir a una alternativa (Fido2NetLib o la opción A).

Las capturas y los logs no pueden contener contraseñas, códigos TOTP, semillas, tokens completos ni cookies. Si un token hace falta como evidencia, se muestran solo sus claims decodificados.

## Cierre

Al terminar, muéstrame el resumen del informe y **espera mi revisión** antes de hacer commit del informe en `main`. El paso 6 (AAGUID en Safari y Chrome) lo ejecuto yo: avísame cuando esté listo para probarlo y dime qué tengo que mirar.
