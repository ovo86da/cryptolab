# Casos de abuso de CryptoLab

- **Versión:** 0.6 · 7 de diciembre de 2026. AC-39 deja de tener un buzón que abrir: ningún componente envía correo. AC-41 queda pendiente de T24: sus dos comandos no están implementados en `v1.0.0`.
- **Versión 0.5** · 5 de diciembre de 2026 (tarea S03)
- **Estado:** aprobado por el instructor el 5 de diciembre de 2026, junto con el [threat model](threat-model.md) 0.5 (S03). Las pruebas citadas son las de las [historias de usuario 1.2](user-stories.md). Desde la 0.5 se cita también el nombre de la prueba.
- **Fuentes:** [requisitos 1.4](requirements.md), [historias de usuario 1.2](user-stories.md), [ADR 0002](adr/0002-logout-propagation.md), [POC 0001](poc/0001-passkeys-openiddict.md) y, desde la 0.5, la [revisión de seguridad](security-review.md) del paso 10. "rev. H-nn" es un hallazgo de esa revisión.

Cada caso está escrito desde el atacante. Hay uno por cada amenaza del threat model que se puede demostrar o probar; varias amenazas parecidas comparten un caso. Cuando una amenaza no tiene prueba propia por decisión del instructor, el caso lo dice.

"En la demostración" dice si el caso aparece en la tabla "Demostración en clase" de los requisitos.

## Sesión robada

### AC-01: Usar la cookie de la web después del cierre de sesión

- **Atacante y punto de partida:** copió la cookie `__Host-` de la web de `ana` antes de que ella cerrara sesión.
- **Pasos:** `ana` cierra sesión. El atacante pone la cookie en su navegador y abre "Mis cuentas".
- **Qué debe pasar:** la web no encuentra el ticket en el `SessionStore` y lo manda a iniciar sesión.
- **Requisitos:** RF-21, RS-19.
- **Prueba:** US-12 ❌4. Amenaza T-01.
- **En la demostración:** no. La demostración muestra que "Iniciar sesión" vuelve a pedir credenciales (RF-21).

### AC-02: Vaciar la cuenta con una sesión robada

- **Atacante y punto de partida:** tiene la sesión de `ana` recién iniciada, robada con un phishing con proxy.
- **Pasos:** con esa cookie, pide a través de la web una transferencia de USD 2.000 a una cuenta suya, sin reautenticarse. No tiene el access token (RS-20), así que no puede ir directo a la API.
- **Qué debe pasar:** la API responde pidiendo reautenticación (*step-up*) y no transfiere, aunque el `auth_time` del inicio de sesión sea de hace segundos: el inicio de sesión no cuenta como reautenticación.
- **Requisitos:** RF-29, RS-14, RS-18.
- **Prueba:** US-19 ❌5, ❌9 (sesión de menos de 2 minutos). Amenaza T-02.
- **En la demostración:** sí ("Transferir USD 2.000 a `bruno`").

### AC-03: Partir el monto para no llegar al umbral

- **Atacante y punto de partida:** la sesión robada de `ana`.
- **Pasos:** transfiere USD 999 a una cuenta suya; después, otros USD 999.
- **Qué debe pasar:** la primera pasa; la segunda pide reautenticación, porque el acumulado de 24 horas supera USD 1.000. Lo que el atacante se lleva sin reautenticarse queda limitado al umbral. Ir más lejos necesitaría beneficiarios registrados, que están fuera de alcance.
- **Requisitos:** RF-29.
- **Prueba:** US-19 ❌7. Amenaza T-03.
- **En la demostración:** sí ("Varias transferencias de USD 999").

### AC-04: Cambiar el destino después de reautenticarse

- **Atacante y punto de partida:** un XSS o una extensión maliciosa en el navegador de `ana`, que se reautenticó para USD 2.000 a `bruno`.
- **Pasos:** cambia en la petición la cuenta de destino por la del atacante, o el monto.
- **Qué debe pasar:** la API rechaza la transferencia, porque la reautenticación está ligada al origen, el destino y el monto exactos.
- **Requisitos:** RS-18.
- **Prueba:** US-19 ❌6. Amenaza T-08.
- **En la demostración:** sí ("Reautenticarse para USD 2.000 a `bruno` y cambiar el destino").

### AC-05: Reutilizar una reautenticación, también en paralelo

- **Atacante y punto de partida:** la sesión de `ana`, justo después de que ella se reautenticó para una acción.
- **Pasos:**
  1. Usa la misma reautenticación para una segunda acción (otra transferencia alta, otra passkey).
  2. Envía dos acciones **al mismo tiempo** con la misma reautenticación, esperando que las dos lean "sin usar" antes de que alguna la marque.
- **Qué debe pasar:** en los dos casos, solo una acción pasa.
- **Requisitos:** RS-14.
- **Prueba:** US-03 ❌7 y US-19 ❌8 (secuenciales); en paralelo, US-03 ❌10 y US-19 ❌11 (*Si da el tiempo*). Amenaza T-44.
- **En la demostración:** no.

### AC-06: Seguir dentro de la web después de que la víctima revoca

- **Atacante y punto de partida:** la sesión robada de `ana` en la web.
- **Pasos:** `ana` elimina una passkey (o elige "Cerrar las demás sesiones") desde su dispositivo. El atacante sigue usando la web.
- **Qué debe pasar:** la sesión del atacante en el servidor de identidad cae de inmediato. En la web sigue hasta que vence su access token (1 minuto en el perfil de demostración): en ese momento la renovación falla con `invalid_grant` y la web borra la cookie. En esa ventana el atacante puede transferir bajo el umbral. Es el riesgo que acepta el ADR 0002; con Back-Channel Logout (RS-24, Solo documentado) caería de inmediato. Como se revocan todos los refresh tokens (RS-22), la sesión de `ana` en la web también vuelve a pasar por el servidor de identidad.
- **Requisitos:** RS-22, RS-23.
- **Prueba:** US-14 ❌5, US-04 punto 4. Amenaza T-04.
- **En la demostración:** sí ("Eliminar una passkey con dos sesiones abiertas").

### AC-07: Renovar más allá de la sesión de la web

- **Atacante y punto de partida:** una sesión de la web que ya venció, o un refresh token de una sesión cerrada.
- **Pasos:** intenta renovar con el refresh token, o usar la sesión del servidor de identidad para obtener una sesión nueva más larga.
- **Qué debe pasar:** el servidor de identidad rechaza el refresh token revocado, y ninguna capa da una sesión que dure más que la de la web.
- **Requisitos:** RF-21, RS-19, RS-23.
- **Prueba:** US-12 ❌5, US-13 ❌3. Amenazas T-48 y T-49.
- **En la demostración:** no.

## Ataques desde otra página

### AC-08: Transferencia forzada desde otro puerto de `localhost` (CSRF)

- **Atacante y punto de partida:** una página propia servida en otro puerto de `localhost`, que `ana` abre con su sesión de la web activa.
- **Pasos:**
  1. La página envía a la web un formulario oculto con un POST de transferencia de USD 50 a una cuenta del atacante. Como la página es *same-site* (RS-43), el navegador agrega la cookie de `ana`.
  2. Si la web usa componentes interactivos de servidor, la página abre el WebSocket del circuito con la cookie de `ana` y envía los eventos de la transferencia.
- **Qué debe pasar:** la web rechaza el POST porque no trae el token antiforgery. No hay movimiento. Desde 7198 (otro sitio) la cookie ni siquiera viaja, por `SameSite=Lax`. El paso 2 **no tiene defensa hoy**: ASP.NET Core 10 no compara el `Origin` del circuito, pero ninguna página usa el modo interactivo, así que el circuito no dispara ninguna acción. Riesgo aceptado por el instructor el 2026-12-05 (rev. H-09); se reabre si una acción pasa al circuito.
- **Requisitos:** RS-53.
- **Prueba:** US-18 ❌11 (el POST): `TransferPost_FromAnotherPortWithoutAntiforgery_IsRejected`; E2E `attack-page.spec.ts`, "CSRF". Contra el servidor de identidad, US-05 ❌12 (S04). Amenazas T-06 y T-32.
- **En la demostración:** sí, desde T19 (página de ataque, CSRF).

### AC-09: Clic engañado en la confirmación (clickjacking)

- **Atacante y punto de partida:** la misma página de ataque.
- **Pasos:** carga la pantalla de confirmación de la web en un `iframe` transparente, encima de un botón "Reclamar premio". `ana` pulsa.
- **Qué debe pasar:** el navegador no carga la web dentro del `iframe`, por `frame-ancestors 'none'`.
- **Requisitos:** RS-54.
- **Prueba:** US-18 ❌12. Amenazas T-07 y T-32.
- **En la demostración:** no.

### AC-10: Pedir la passkey desde otro origin

- **Atacante y punto de partida:** una página en otro puerto de `localhost`, donde el RP ID `localhost` es válido, y un cliente HTTP propio; también una página en `http://127.0.0.1:7198`. Desde T19 es la página de ataque, y el cliente HTTP es su relay.
- **Pasos:**
  1. Con su cliente, pide al servidor de identidad las opciones de passkey: recibe el challenge y la cookie de estado. Una página de otro origin no podría leerlos, ni el token antiforgery.
  2. Su página hace que `ana` firme ese challenge con Touch ID.
  3. Su cliente envía la respuesta a `/Account/Login` con la cookie de estado, el token antiforgery y el header `Origin` igual al de su página. El relay de la página de ataque hace este paso sin header `Origin`; la variante con el header coincidente la prueba solo la integración de US-02 ❌5.
  4. Desde `127.0.0.1`, intenta lo mismo.
- **Qué debe pasar:** el servidor rechaza la respuesta porque `clientDataJSON.origin` no está en la lista fija de `ValidateOrigin`, aunque coincida con el header. Sin la lista, Identity la aceptaría (POC, sorpresa S2). Desde `127.0.0.1`, el navegador ni siquiera ofrece la passkey.
- **Requisitos:** RS-12.
- **Prueba:** US-02 ❌5 (integración, con el header coincidente), ❌6; E2E `attack-page.spec.ts`, "passkey pedida desde la página de ataque". Amenazas T-21 y T-22. Que el relay no sirva contra otro sitio es AC-56.
- **En la demostración:** sí (dos filas).

### AC-11: Redirigir al usuario a un sitio falso después del inicio de sesión

- **Atacante y punto de partida:** un enlace al servidor de identidad real, con `ReturnUrl=https://sitio-falso.example`.
- **Pasos:** `ana` abre el enlace, ve el dominio correcto e inicia sesión. El atacante espera que la redirección la lleve a su sitio, que le pide "otra vez" el TOTP.
- **Variante (0.5):** el enlace va a `/login` de la web con `ReturnUrl=/%09/sitio-falso.example`. Empieza con `/` y el segundo carácter es un tabulador, no `/` ni `\`; el navegador quita el tabulador y navega a `//sitio-falso.example` (rev. H-04). Con `\n` o `\r\n`, la web respondía 500.
- **Qué debe pasar:** el servidor de identidad ignora la URL absoluta y vuelve a una ruta local. Lo mismo con el enlace corregido de `LoginWith2fa` a `LoginWithRecoveryCode` (RF-09). La web aplica la misma regla, `LocalReturnUrl`, y con un carácter de control vuelve a `/` con un 302.
- **Requisitos:** RF-06, RF-09, RF-21.
- **Prueba:** US-01 ❌10, US-12 ❌6 (`post_logout_redirect_uri`); en la web, `Login_ReturnUrlWithControlCharacter_StaysOnThisHost` (S02; US-01 ❌10 ampliado en la 1.2). Amenaza T-29.
- **En la demostración:** no.

### AC-12: Hacer que la víctima opere en la cuenta del atacante (CSRF de inicio de sesión)

- **Atacante y punto de partida:** un código de autorización válido de su propia cuenta.
- **Pasos:** lleva el navegador de `ana` a `https://localhost:<web>/signin-oidc?code=<código del atacante>&state=<cualquiera>`.
- **Qué debe pasar:** la web rechaza el callback porque no hay una cookie de correlación que coincida con el `state`, y `ana` no queda con la sesión del atacante.
- **Requisitos:** ninguno lo dice explícito; lo hace el handler OIDC (framework, por verificar). RF-06 es el flujo.
- **Prueba:** sin prueba propia: la cubre el handler OIDC (decisión del instructor). Amenaza T-31.
- **En la demostración:** no.

## Credenciales

### AC-13: Entrar solo con la contraseña

- **Atacante y punto de partida:** conoce la contraseña de `ana`.
- **Pasos:** la escribe y, en vez del TOTP, abre directo una página protegida o vuelve a la web.
- **Qué debe pasar:** no tiene sesión y vuelve a la pantalla del TOTP.
- **Requisitos:** RF-07.
- **Prueba:** US-01 ❌3. Amenaza T-15.
- **En la demostración:** sí ("`ana` entra con contraseña y TOTP").

### AC-14: Fuerza bruta de la contraseña y del TOTP

- **Atacante y punto de partida:** el correo de `carla`, y después también su contraseña.
- **Pasos:** prueba contraseñas; con la correcta, prueba códigos TOTP; y también falla reautenticaciones. Con una sesión robada, prueba contraseñas en la página de cambiarla (AC-52).
- **Qué debe pasar:** cada fallo cuenta para el mismo límite; la cuenta se bloquea por un tiempo que crece, y durante el bloqueo se rechaza incluso el valor correcto.
- **Requisitos:** RS-04, RS-15.
- **Prueba:** US-01 ❌9 (contraseña), ❌6 (TOTP); US-05 ❌7 (reautenticación); `ChangePassword_WrongCurrentPassword_CountsTowardLockout` (S01, rev. H-03). Amenazas T-16, T-17 y T-98.
- **En la demostración:** no.

### AC-15: Reutilizar un código TOTP capturado

- **Atacante y punto de partida:** un phishing con proxy que capturó el código que `ana` escribió.
- **Pasos:**
  1. Lo usa después de ella, dentro de los mismos 30 segundos.
  2. Lo envía **al mismo tiempo** que ella.
  3. Lo usa para reautenticarse justo después de que ella entró.
- **Qué debe pasar:** el código vale una sola vez; en paralelo, solo se acepta una petición.
- **Requisitos:** RS-06.
- **Prueba:** US-01 ❌4, US-05 ❌6; en paralelo, US-01 ❌11 (*Si da el tiempo*). Amenazas T-18 y T-19.
- **En la demostración:** sí ("Reutilizar un código TOTP").

### AC-16: Reenviar una respuesta de passkey (*replay*)

- **Atacante y punto de partida:** una respuesta de passkey de `ana` que ya se usó, y la cookie de estado del challenge que la acompañó. Por TLS, solo las obtiene una extensión maliciosa en el navegador de `ana`; en la práctica, es una prueba de integración.
- **Pasos:** reenvía la respuesta al servidor de identidad; primero sola, y después junto con la cookie de estado original.
- **Qué debe pasar:** se rechaza en los dos casos, porque el challenge ya se consumió. Si la prueba de integración muestra que el segundo caso se acepta, se documenta como hallazgo de seguridad.
- **Requisitos:** RS-12.
- **Prueba:** US-02 ❌4 (sin la cookie) y ❌8 (con la cookie, integración). Amenaza T-23.
- **En la demostración:** sí ("Reenviar una respuesta de passkey").

### AC-17: Autenticador sin verificación de usuario y firma alterada

- **Atacante y punto de partida:** un autenticador que no verifica al usuario (el virtual con `isUserVerified: false`), o una respuesta capturada que modifica.
- **Pasos:** responde al challenge con UV = 0; o cambia un byte de la firma.
- **Qué debe pasar:** Chrome bloquea la ceremonia con UV = 0; si la respuesta llega igual al servidor (prueba de integración), se rechaza. La firma alterada se rechaza.
- **Requisitos:** RS-10, RS-12.
- **Prueba:** US-02 ❌3 (E2E e integración), ❌7. Amenazas T-24 y T-25.
- **En la demostración:** sí, UV = 0 con el autenticador virtual. La firma alterada, no.

### AC-18: Agregar una passkey propia con la sesión robada

- **Atacante y punto de partida:** la sesión del servidor de identidad de `ana`, recién robada con un phishing con proxy.
- **Pasos:** abre "Passkeys" y agrega una passkey suya, sin reautenticarse, con una reautenticación de hace más de 2 minutos o con una ya usada.
- **Qué debe pasar:** se rechaza y se le pide reautenticarse. El inicio de sesión no cuenta.
- **Requisitos:** RS-14.
- **Prueba:** US-03 ❌5, ❌6, ❌7. Amenaza T-43. Las otras acciones de RS-14 con la sesión robada son AC-52; esperar a que la víctima se reautentique y gastar su reautenticación es AC-53.
- **En la demostración:** sí ("`ana` registra una passkey con Touch ID").

### AC-19: Reautenticarse con un solo factor

- **Atacante y punto de partida:** vio un código TOTP o un código de recuperación de `ana`, pero no sabe su contraseña.
- **Pasos:** lo usa solo, en la página de reautenticación.
- **Qué debe pasar:** se rechaza: el TOTP y el código nunca se aceptan solos.
- **Requisitos:** RF-20, RS-15.
- **Prueba:** US-05 ❌5, US-07 ❌7. Amenaza T-26.
- **En la demostración:** no.

### AC-20: Saltarse la reautenticación que pide la web

- **Atacante y punto de partida:** la sesión de `ana` en la web y en el servidor de identidad.
- **Pasos:** la web lo manda a `/connect/authorize` con `prompt=login`. En vez de autenticarse, vuelve directo a esa URL, o altera la marca con la hora del desafío.
- **Qué debe pasar:** el servidor de identidad vuelve a mostrar la página de inicio de sesión, y no emite un código hasta que haya una autenticación posterior al pedido.
- **Requisitos:** RS-14.
- **Prueba:** US-05 ❌8. Amenaza T-34.
- **En la demostración:** no.

### AC-21: Quitarle el TOTP a la cuenta

- **Atacante y punto de partida:** la sesión de `ana`.
- **Pasos:** busca la página `Disable2fa` o envía la petición directa para desactivar el TOTP.
- **Qué debe pasar:** la ruta no existe o se rechaza, y el TOTP sigue activo.
- **Requisitos:** RF-16.
- **Prueba:** US-06 ❌5. Amenaza T-42.
- **En la demostración:** no.

### AC-22: Saltarse la activación del TOTP

- **Atacante y punto de partida:** la contraseña de `dora`, que todavía no tiene TOTP.
- **Pasos:** escribe la contraseña y, en vez de activar el TOTP, abre directo una página de la app; o envía un código incorrecto en la activación.
- **Qué debe pasar:** no tiene sesión y vuelve a la activación; el código incorrecto no activa nada y cuenta para el bloqueo. Que el atacante active **su** TOTP en la cuenta de `dora` es la limitación RS-52.
- **Requisitos:** RF-12, RS-04.
- **Prueba:** US-24 ❌5, ❌6. Amenazas T-33 y T-28.
- **En la demostración:** sí ("`dora` entra con su contraseña").

### AC-23: Eliminar la passkey de otro usuario

- **Atacante y punto de partida:** la sesión de `ana` y el id de una passkey de `bruno`.
- **Pasos:** envía la petición de eliminar con ese id.
- **Qué debe pasar:** se rechaza, y la passkey de `bruno` sigue intacta.
- **Requisitos:** RF-10.
- **Prueba:** US-04 ❌5. Amenaza T-45.
- **En la demostración:** no.

### AC-24: Restablecer la contraseña con solo el correo

- **Atacante y punto de partida:** controla el buzón de `ana`.
- **Pasos:** pide "Olvidé mi contraseña", abre el enlace y fija una contraseña sin segundo factor; o usa un enlace vencido o ya usado.
- **Qué debe pasar:** sin TOTP, código de recuperación o passkey no puede fijar la contraseña, y sus fallos cuentan para el bloqueo. El enlace vencido o reutilizado se rechaza.
- **Requisitos:** RF-18, RS-31.
- **Prueba:** US-10 ❌4, ❌5, ❌6. Amenaza T-27. Pendiente de T22. Hasta S01, la página de la plantilla hacía justo esto (enlace de 1 día, sin segundo factor), aunque sin envío de correos no se podía explotar; S01 la quitó (rev. H-08).
- **En la demostración:** no.

### AC-25: Saber qué correos tienen cuenta

- **Atacante y punto de partida:** una lista de correos `@cryptolab.test`.
- **Pasos:** prueba cada uno en el registro y en "Olvidé mi contraseña".
- **Qué debe pasar:** la pantalla responde igual exista o no la cuenta. El tiempo de respuesta es la pregunta abierta 13, y el inicio de sesión es la limitación RS-60.
- **Requisitos:** RS-31, RS-32, RS-60.
- **Prueba:** US-09 ❌3, US-10 ❌3. Amenazas T-38 y T-39. **Hoy no se cumple en el registro:** la página de la plantilla responde 404 si el correo no existe. Pendiente de T21, por decisión del instructor (rev. H-05); ver AC-55.
- **En la demostración:** no.

## Transferencias

### AC-26: Transferir desde la cuenta de otro

- **Atacante y punto de partida:** la sesión de `ana` en la web (en la prueba de integración, el access token de `ana`).
- **Pasos:** envía una transferencia con una cuenta de `bruno` como origen, cambiando el id en la petición a la web (o directo a la API, con el token de `ana`).
- **Qué debe pasar:** se rechaza, ningún saldo cambia y el intento queda en la auditoría.
- **Requisitos:** RS-25, RS-38.
- **Prueba:** US-18 ❌2. Amenazas T-54 y T-59.
- **En la demostración:** sí.

### AC-27: Ver el historial de otro

- **Atacante y punto de partida:** la sesión de `ana` y el id de una cuenta de `bruno`.
- **Pasos:** pide el historial de esa cuenta a través de la web (o a la API con el token de `ana`).
- **Qué debe pasar:** recibe 404, igual que si la cuenta no existiera.
- **Requisitos:** RS-30.
- **Prueba:** US-16 ❌3. Amenaza T-60.
- **En la demostración:** sí.

### AC-28: Montos y datos que la interfaz no deja enviar

- **Atacante y punto de partida:** la sesión de `ana` y una herramienta para modificar las peticiones a la web (en la prueba de integración, el token de `ana` directo a la API).
- **Pasos:** envía montos de 0, negativos, con 3 decimales, `1e5` o que desbordan un `long`; la misma cuenta como origen y destino; USD 20 contra un saldo de USD 100, esperando una comparación de texto.
- **Qué debe pasar:** la API rechaza los inválidos y compara los montos como números.
- **Requisitos:** RS-25, RS-26.
- **Prueba:** US-18 ❌3, ❌4, ❌5; US-17 ❌3. Amenaza T-55.
- **En la demostración:** no.

### AC-29: Pasar los límites

- **Atacante y punto de partida:** la sesión de `ana` (con saldo de sobra) o la de `bruno` (con poco).
- **Pasos:** USD 6.000 en una operación; después tres de USD 4.000; una transferencia a las 23:59 y otra a las 00:01; desde `bruno`, USD 1.500.
- **Qué debe pasar:** se rechazan por el límite por operación, por el diario (la tercera de USD 4.000), por la ventana móvil (la de las 00:01 suma la de las 23:59) y por saldo insuficiente.
- **Requisitos:** RS-25, RS-27.
- **Prueba:** US-18 ❌6 (por operación), ❌13 (diario y ventana móvil), ❌7 y US-17 ❌2 (saldo). Amenaza T-56.
- **En la demostración:** sí.

### AC-30: Carreras contra el saldo, el límite y el umbral

- **Atacante y punto de partida:** la sesión de `carla` (USD 100) o la de `ana`.
- **Pasos:** 10 transferencias de USD 20 en paralelo; transferencias en paralelo desde las dos cuentas de `ana` que juntas pasan USD 10.000; varias de USD 600 en paralelo sin reautenticación.
- **Qué debe pasar:** pasan exactamente 5 y el saldo queda en USD 0; solo pasan las que caben en el límite; como máximo una pasa sin reautenticación.
- **Requisitos:** RS-28.
- **Prueba:** US-20 ❌6, ❌7, ❌8. Amenaza T-57.
- **En la demostración:** sí (la de `carla`).

### AC-31: Mover el dinero dos veces

- **Atacante y punto de partida:** la sesión de `ana`, o la de `bruno` con una clave de idempotencia de `ana`.
- **Pasos:** doble clic en "Confirmar"; la misma clave con otro monto; la clave de `ana` enviada por `bruno`.
- **Qué debe pasar:** un solo movimiento (409 si la primera sigue en proceso); otra cantidad con la misma clave se rechaza; la clave de `bruno` es independiente y nunca devuelve el resultado de `ana`.
- **Requisitos:** RF-28, RS-29.
- **Prueba:** US-20 ❌3, ❌4, ❌5. Amenaza T-09.
- **En la demostración:** sí.

### AC-32: Recorrer números de cuenta

- **Atacante y punto de partida:** la sesión de `ana`.
- **Pasos:** consulta el titular de muchos números de cuenta seguidos.
- **Qué debe pasar:** el limitador de frecuencia corta las consultas, y un número que no existe da un error genérico.
- **Requisitos:** RS-33.
- **Prueba:** US-18 ❌8. Amenaza T-61.
- **En la demostración:** sí.

### AC-33: Editar o borrar movimientos y auditoría

- **Atacante y punto de partida:** la sesión de `ana`.
- **Pasos:** envía peticiones directas para editar o borrar un movimiento o un evento de auditoría.
- **Qué debe pasar:** esas operaciones no existen. Quien tiene acceso directo a la base sí puede editar: es la limitación RS-46.
- **Requisitos:** RS-30, RS-38.
- **Prueba:** US-16 ❌4, US-23 ❌3, US-15 ❌3. Amenaza T-58.
- **En la demostración:** no.

### AC-34: XSS almacenado entre usuarios

- **Atacante y punto de partida:** una cuenta propia (o la sesión de `ana`).
- **Pasos:** transfiere USD 1 a `bruno` con la descripción `<script>…</script>`; o nombra una passkey así.
- **Qué debe pasar:** se muestra como texto en el historial de `bruno` y en la lista de passkeys; un texto más largo que el máximo se rechaza.
- **Requisitos:** RS-13, RS-34.
- **Prueba:** US-18 ❌9, US-03 ❌9. Amenazas T-10 y T-46.
- **En la demostración:** no.

### AC-35: Tokens falsos o ajenos en la API

- **Atacante y punto de partida:** acceso de red a la API en `localhost`.
- **Pasos:** llama a la API con un access token vencido, con un ID token, con un token de otro emisor o de otra audiencia, sin el scope, con la firma alterada o con `alg: none`.
- **Qué debe pasar:** la API los rechaza con 401, sin detalles.
- **Requisitos:** RS-20.
- **Prueba:** US-18 ❌10. Amenazas T-53 y T-63.
- **En la demostración:** no.

## Almacenes y operación

### AC-36: Base robada

- **Atacante y punto de partida:** una copia de la base del servidor de identidad, sin los archivos `.key`; en el último paso, con escritura en una copia.
- **Pasos:**
  1. Busca las semillas TOTP y los códigos de recuperación.
  2. Prueba un diccionario contra los hashes.
  3. Copia el hash cifrado de `ana` a la fila de `bruno`, y la semilla de un usuario suyo a la fila de `ana`.
- **Qué debe pasar:** las semillas están cifradas y los códigos guardados con hash; sin el pepper no hay un hash PBKDF2 sobre el que probar; los datos copiados a otra fila no verifican, por el dato asociado. Que la escritura permita agregar una passkey propia es la limitación RS-61.
- **Requisitos:** RS-02, RS-03, RS-07, RS-09, RS-35.
- **Prueba:** US-22 punto 1, ❌2, ❌3, ❌10; US-24 punto 4. Amenazas T-64 a T-68.
- **En la demostración:** sí ("Mostrar la base de datos").

### AC-37: Que la app arranque con otra clave

- **Atacante y punto de partida:** puede borrar o reemplazar un archivo `.key`.
- **Pasos:** borra el archivo del pepper, o deja uno sin la versión que usa la base, y espera que la app genere una clave nueva en silencio. O ejecuta el comando de generación sobre un `.key` que ya existe. O, como otro usuario de la Mac, intenta leer un `.key` creado con permisos abiertos.
- **Qué debe pasar:** la app no arranca y nunca genera una clave; el log del operador dice qué archivo o versión falta, sin el material. El comando se niega a sobrescribir y crea los archivos con `600`; en macOS y Linux, la app no arranca con un `.key` más abierto. En Windows no se comprueban los permisos (limitación de RS-35).
- **Requisitos:** RS-35, RS-36.
- **Prueba:** US-22 ❌6, ❌8, ❌9, ❌11 (macOS y Linux), ❌12. Amenazas T-73, T-74 y T-92.
- **En la demostración:** no.

### AC-38: Leer secretos en los logs o falsificar líneas

- **Atacante y punto de partida:** acceso de lectura a los logs; o control de su propio User-Agent.
- **Pasos:** busca contraseñas, códigos, semillas, tokens o enlaces en los logs; escribe su contraseña en el campo del usuario esperando que quede registrada; envía un User-Agent con saltos de línea.
- **Qué debe pasar:** ningún secreto aparece en el log; el usuario inexistente aparece como "usuario desconocido"; el User-Agent queda como un solo parámetro.
- **Requisitos:** RS-39, RS-40, RS-41.
- **Prueba:** US-23 ❌4, ❌5, ❌6; US-01 ❌7, ❌8; US-24 ❌7. Amenazas T-36, T-51, T-80, T-82 y T-83.
- **En la demostración:** no.

### AC-39: Leer el buzón desde la red del aula

- **Atacante y punto de partida:** un equipo en la misma red que la Mac del instructor.
- **Pasos:** busca un buzón en la Mac del instructor para leer el enlace del comando del instructor para `carla`.
- **Qué debe pasar:** no hay buzón. Ningún componente envía correo (2026-12-07) y `up` no publica un puerto de correo.
- **Requisitos:** RNF-12.
- **Prueba:** US-21 ❌5 ya no aplica: no hay envío. Amenazas T-79 y T-94, fuera de alcance desde el 2026-12-07.
- **En la demostración:** no.

### AC-40: Usuarios de laboratorio fuera del laboratorio

- **Atacante y punto de partida:** tiene el repositorio que reciben los estudiantes, con la contraseña y el secreto TOTP fijo de `ana`.
- **Pasos:** busca una instancia de CryptoLab publicada por un estudiante y entra como `ana` con la contraseña y el secreto del repositorio.
- **Qué debe pasar:** fuera del entorno de desarrollo el *seed* no se carga, así que `ana` no existe.
- **Requisitos:** RF-01.
- **Prueba:** US-21 ❌6. Amenaza T-86.
- **En la demostración:** no.

### AC-41: El comando del instructor y la rotación

- **Estado:** pendiente de T24. `user recover` (RF-19) y `keys rotate` (RS-37) no están implementados en `v1.0.0`; el caso describe el diseño y hoy no se puede ejecutar.
- **Atacante y punto de partida:** la salida del comando del instructor, o una rotación que se cortó.
- **Pasos:** busca en la salida de RF-19 una contraseña o una semilla; vuelve a ejecutar una rotación interrumpida esperando perder datos.
- **Qué debe pasar:** el comando no fija ni muestra credenciales, y no envía ningún enlace; la rotación termina sin perder datos y no retira la versión anterior mientras quede algo cifrado con ella.
- **Requisitos:** RF-19, RS-37.
- **Prueba:** US-11 ❌2 y US-22 ❌7, pendientes de T24. US-11 ❌3 ya no aplica: no hay enlace. Amenazas T-84 y T-85, fuera de alcance hasta T24.
- **En la demostración:** no.

## Casos agregados en la revisión

### AC-42: Reautenticarse con la cuenta del atacante

- **Atacante y punto de partida:** la cookie robada de la web de `ana` y una cuenta propia en CryptoLab.
- **Pasos:** pide USD 2.000 a una cuenta suya. La web lo manda a `/connect/authorize` con `prompt=login`, y él inicia sesión con **su** cuenta. Vuelve a la web con un ID token con `auth_time` reciente, pero con su `sub`.
- **Qué debe pasar:** la web compara el `sub` del ID token nuevo con el de la sesión, ve que no coincide y no llama a la API. Si una prueba de reautenticación ajena llegara igual a la API, la API la rechaza, porque la verifica por sí misma y no acepta un indicador de "reautenticado" de la web. No hay transferencia.
- **Requisitos:** RS-14, RS-18.
- **Prueba:** US-19 ❌10 (E2E). Amenaza T-89.
- **En la demostración:** no hoy. Es un buen ejemplo para explicar por qué el *step-up* se liga al usuario y a la operación.

### AC-43: Que la sesión robada parezca recién autenticada

- **Atacante y punto de partida:** la sesión del servidor de identidad de `ana`, de hace una hora.
- **Pasos:** hace varias peticiones (cada una renueva la cookie, porque `ValidationInterval = 0`) y espera que `auth_time` avance; después pide una acción con `max_age` corto.
- **Qué debe pasar:** `auth_time` sigue siendo la hora del inicio de sesión, así que se le pide reautenticarse. Un inicio con passkey conserva el `amr` decidido en el diseño, no `pwd`.
- **Requisitos:** RS-14, RS-22.
- **Prueba:** US-05 ❌9. Amenaza T-90.
- **En la demostración:** no.

### AC-44: La revocación se lleva también la sesión actual

- **Atacante y punto de partida:** ninguno. Es la limitación de RS-22, y se documenta para que nadie la confunda con una falla.
- **Pasos:** `ana` agrega una passkey con dos sesiones abiertas. El servidor de identidad revoca los refresh tokens de todas sus sesiones, porque sin `sid` no puede separarlos.
- **Qué debe pasar:** la otra sesión cae en el servidor de identidad de inmediato y en la web al vencer su access token. La sesión actual de `ana` sigue en el servidor de identidad; en la web, también cae al vencer su access token y vuelve a pasar por `/connect/authorize`.
- **Requisitos:** RS-22, RS-23.
- **Prueba:** US-14 punto 2, ❌5. Amenaza T-50.
- **En la demostración:** sí, como parte de "Eliminar una passkey con dos sesiones abiertas".

### AC-45: Fabricar una cookie con el anillo de claves

- **Atacante y punto de partida:** las claves de Data Protection del servidor de identidad.
- **Pasos:** fabrica una cookie de Identity para `ana`, con `auth_time` de ahora y el `amr` de passkey, y la pone en su navegador.
- **Qué debe pasar:** con RS-57 el anillo es efímero: no hay claves de Data Protection en disco que copiar. Si el atacante obtiene la memoria del proceso, el ataque funciona: por eso el anillo se protege como el pepper y en producción va cifrado con un KMS.
- **Requisitos:** RS-57.
- **Prueba:** el instructor no pidió prueba, pero T03 agregó `InMemoryKeyRing_CookieRoundTripsAndDoesNotWriteKeys`: el anillo no escribe claves en disco. Amenaza T-76.
- **En la demostración:** no. Sirve para la teoría: el anillo vale tanto como cualquier otra clave.

### AC-46: Bloquear la cuenta de otra persona

- **Atacante y punto de partida:** el correo de `ana`.
- **Pasos:** escribe contraseñas incorrectas hasta bloquear la cuenta, y lo repite cada vez que vence el bloqueo.
- **Qué debe pasar:** la cuenta se bloquea (es el costo de RS-04). El bloqueo también frena la passkey (pregunta 18 de los requisitos; comprobado en T06 con `PasskeySignIn_WhileAccountIsLocked_IsRejected`): mientras dure, `ana` no entra por ningún método. Queda como limitación documentada.
- **Requisitos:** RS-04, RS-59.
- **Prueba:** no aplica: se documenta, no se corrige.
- **En la demostración:** no.

### AC-47: Leer la traza de un error

- **Atacante y punto de partida:** la sesión de `ana`, o ninguna.
- **Pasos:** envía datos que provocan una excepción (por ejemplo, un parámetro con un tipo inesperado) y lee la respuesta.
- **Qué debe pasar:** ve una página de error genérica con un id de correlación, también con el entorno en Development, donde corre la demostración; la traza solo está en el log del operador.
- **Requisitos:** RS-56.
- **Prueba:** US-21 ❌7. Amenaza T-13.
- **En la demostración:** no.

### AC-48: Sesión olvidada en un equipo compartido

- **Atacante y punto de partida:** se sienta en el equipo donde `ana` dejó la sesión abierta.
- **Pasos:** vuelve 20 minutos después; o usa una sesión activa que lleva más de 8 horas.
- **Qué debe pasar:** la sesión venció por inactividad o por el máximo absoluto, y se le piden credenciales.
- **Requisitos:** RS-19.
- **Prueba:** US-13 puntos 1 y 2, ❌3. La inactividad de la web: `Session_WithoutRequestsForMoreThan15Minutes_Expires` y `Session_WithARequestEvery10Minutes_StaysUntilTheAbsoluteLimit` (S02, rev. H-07). Amenaza T-05.
- **En la demostración:** no.

### AC-49: Buscar tokens y secretos en el navegador

- **Atacante y punto de partida:** un XSS o una extensión en el navegador de `ana`, o acceso al navegador después de que `dora` activó el TOTP.
- **Pasos:** busca access, refresh o ID tokens en la página, en `localStorage` o en las cookies; vuelve a la página de activación de `dora` o mira su caché para ver otra vez la clave y los códigos de recuperación.
- **Qué debe pasar:** el navegador solo tiene cookies `HttpOnly`; la clave y los códigos no se muestran de nuevo y la respuesta lleva `Cache-Control: no-store`.
- **Requisitos:** RS-08, RS-20, RS-21, RF-12.
- **Prueba:** US-12 punto 3, US-24 ❌7, ❌8. Amenazas T-12, T-36 y T-37. Pedirle la clave activa a una página de la plantilla es AC-51.
- **En la demostración:** no.

### AC-50: ID token falso en la web y passkeys de más

- **Atacante y punto de partida:** un cliente HTTP propio; o la sesión de `ana` con 10 passkeys.
- **Pasos:** envía a `/signin-oidc` un ID token firmado por él, de otro emisor o con otro `nonce`; o intenta registrar una passkey número 11.
- **Qué debe pasar:** la web rechaza el ID token y no crea sesión; el servidor de identidad rechaza la passkey número 11.
- **Requisitos:** RF-06 (el ID token lo valida el handler OIDC, por verificar) y RS-13.
- **Prueba:** el ID token no tiene prueba propia: lo cubre el handler OIDC (decisión del instructor); US-03 ❌8 para las passkeys. Amenazas T-91 y T-41.
- **En la demostración:** no.

## Casos agregados en la versión 0.5

### AC-51: Llevarse la semilla TOTP activa con la sesión robada

- **Atacante y punto de partida:** la sesión del servidor de identidad de `ana` y su contraseña, capturadas por un phishing con proxy.
- **Pasos:** abre `EnableAuthenticator` de la plantilla o descarga "datos personales", y copia la clave TOTP.
- **Qué debe pasar:** ninguna página devuelve la clave activa; esas páginas no existen (S01). Una clave nueva solo se obtiene con RF-15, con reautenticación.
- **Requisitos:** RS-08.
- **Prueba:** US-24 ❌7: `EnableAuthenticator_WithActiveTotp_DoesNotShowTheSeed`, `DownloadPersonalData_DoesNotExportTheSeed`. Amenaza T-95 (rev. H-01).
- **En la demostración:** no.

### AC-52: Persistencia con la sesión robada: códigos y contraseña nuevos

- **Atacante y punto de partida:** la sesión de `ana`, con o sin su contraseña.
- **Pasos:** regenera los códigos de recuperación; cambia la contraseña; sin la contraseña, la adivina en el campo "contraseña actual".
- **Qué debe pasar:** las dos acciones piden una reautenticación de un solo uso, que el atacante no puede hacer sin credenciales; sin ella, la página ni siquiera compara la contraseña actual. Con la reautenticación de la víctima (AC-53), cada fallo de la contraseña actual cuenta para el bloqueo.
- **Requisitos:** RS-14, RS-04.
- **Prueba:** US-08 ❌3, ❌4 y US-07 ❌8: `ChangePassword_WithoutReauthentication_IsRejected`, `ChangePassword_WrongCurrentPassword_CountsTowardLockout`, `GenerateRecoveryCodes_WithoutReauthentication_IsRejected`. Amenazas T-96, T-97 y T-98 (rev. H-02, rev. H-03).
- **En la demostración:** no.

### AC-53: Gastar la reautenticación que hizo la víctima

- **Atacante y punto de partida:** una sesión de `ana` (robada antes, o la copia del proxy).
- **Pasos:** vigila las páginas de passkeys, de cambiar la contraseña o de regenerar los códigos hasta que muestran una reautenticación vigente; en los 2 minutos siguientes regenera los códigos, agrega su passkey, elimina una de `ana` o, con la contraseña, la cambia. Sin la contraseña, prueba contraseñas en la página de cambiarla hasta bloquear a `ana`.
- **Qué debe pasar (RS-14 desde la 1.4; se implementa en S04):** la reautenticación solo sirve en la sesión que la pidió y para la acción para la que se pidió, y la auditoría anota la acción con la que se consumió. Con la copia exacta de la cookie de `ana`, el atacante está en la misma sesión y puede gastarla en la misma acción (agregar su passkey) antes que ella: es la limitación RS-64; `ana` ve que su acción falla. **Hoy no se cumple:** reproducido el 2026-12-05 con `R6_…` y `R7_…`, que no se versionan (`security/reports/repro/S03-R6-R7-reauthentication-grant.diff.txt`): 10 códigos nuevos desde otra sesión y desde la misma. 
- **Requisitos:** RS-14, RS-64.
- **Prueba:** US-05 ❌10 y ❌11 (S04; R6 y R7 pasan a ser pruebas del proyecto). Amenaza T-100.
- **En la demostración:** no.

### AC-54: Desbloquear un desafío viejo con la reautenticación de otra transferencia

- **Atacante y punto de partida:** la cookie robada de la web de `ana`.
- **Pasos:** pide USD 2.000 a su cuenta y deja el desafío pendiente; cuando `ana` se reautentica para otra transferencia, repite la suya. O cambia el `step_up_id` en `/connect/authorize`.
- **Qué debe pasar:** la API acepta la reautenticación solo para el desafío cuyo id viene en el access token (T18b); el servidor de identidad vuelve a pedir credenciales si el `step_up_id` cambió.
- **Requisitos:** RS-14, RS-18.
- **Prueba:** US-19 ❌12: `CreateTransfer_WithReauthenticationOfAnotherOperation_DoesNotUnlockTheEarlierChallenge`, `Authorize_StepUpIdChangedAfterSignIn_ShowsLoginAndDoesNotIssueCode`. Amenaza T-102.
- **En la demostración:** no.

### AC-55: Registrar y confirmar el correo de otra persona

- **Atacante y punto de partida:** el correo de alguien, sin acceso a su buzón.
- **Pasos:** se registra con ese correo y abre `RegisterConfirmation`, que muestra el enlace; o compara la respuesta con un correo que no existe.
- **Qué debe pasar (T21):** la pantalla no muestra un enlace de confirmación y responde igual exista o no la cuenta. Ningún componente envía correo (2026-12-07). **Hoy no se cumple:** pendiente de T21 por decisión del instructor (rev. H-05).
- **Requisitos:** RF-03, RS-32.
- **Prueba:** US-09 ❌3, ❌6 (T21). Amenazas T-101 y T-38.
- **En la demostración:** no.

### AC-56: Usar la página de ataque contra otro sitio

- **Atacante y punto de partida:** el repositorio del curso.
- **Pasos:** cambia `AttackPage:IdentityOrigin` a otro sitio y usa el relay como phishing con proxy.
- **Qué debe pasar:** la página no arranca con un origen distinto de `https://localhost:7101`. Lo que queda (proxy contra el laboratorio, sin tope de intentos) se acepta.
- **Requisitos:** ninguno; control de S02.
- **Prueba:** `Start_WithAnotherIdentityOrigin_Fails`, `Start_WithTheLabIdentityOrigin_Runs`. Amenaza T-103 (rev. H-10).
- **En la demostración:** no.

### AC-57: Usar una página de la plantilla que nadie pidió

- **Atacante y punto de partida:** la sesión de `ana`, o ninguna.
- **Pasos:** busca páginas de la plantilla de Identity: borrar la cuenta, cambiar el correo, `SetPassword`, inicios externos, "Olvidé mi contraseña".
- **Qué debe pasar:** responden 404 y ninguna página las enlaza.
- **Requisitos:** RS-63.
- **Prueba:** US-21 ❌8: `RemovedTemplatePage_Returns404`, `RemovedTemplateEndpoint_DoesNotRun`, `AccountPages_DoNotLinkToRemovedPages`; S04 quita `/auth` y agrega la prueba de que solo responden las páginas con requisito. Amenaza T-99 (rev. H-06, rev. H-08).
- **En la demostración:** no.

### AC-58: Quedarse con la sesión robada y echar a la víctima

- **Atacante y punto de partida:** una sesión de `ana` en el servidor de identidad (la copia de su cookie o una sesión robada antes).
- **Pasos:** abre "Cerrar las demás sesiones" y lo confirma.
- **Qué debe pasar:** hoy, la sesión del atacante se renueva y la de `ana` cae en su siguiente petición. Es lo que hace RF-22, y RS-14 no lo incluye. Riesgo aceptado por el instructor el 2026-12-05 (H-22): es una acción defensiva. `ana` puede volver a entrar y cambiar sus credenciales, lo que cierra la sesión del atacante.
- **Requisitos:** RF-22, RS-22.
- **Prueba:** ninguna del abuso; `CloseOtherSessions_KeepsTheCurrentAndRejectsTheOther` prueba la función. Amenaza T-104.
- **En la demostración:** no.

### AC-59: Pedir las opciones de passkey de otra persona

- **Atacante y punto de partida:** un correo, sin sesión; el token antiforgery de la página de inicio.
- **Pasos:** envía `POST /Account/PasskeyRequestOptions?username=<correo>` con distintos correos y compara las respuestas.
- **Qué debe pasar:** es la limitación RS-60: el inicio de sesión puede revelar qué cuentas existen. Si la respuesta trae `allowCredentials` con los ids de las passkeys, también los revela. Qué devuelve Identity en .NET 10: **por verificar**.
- **Requisitos:** RS-60.
- **Prueba:** no aplica: se documenta. Amenaza T-105.
- **En la demostración:** no.
