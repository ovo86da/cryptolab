# Historias de usuario de CryptoLab

- **Versión:** 1.3 · 7 de diciembre de 2026. Ningún componente envía correo (decisión del 2026-12-07). Los criterios que pedían un buzón pasan a decir que no hay envío. US-21 ❌5 y US-11 ❌3 ya no aplican. US-10 queda pendiente de decisión para T22.
- **Versión 1.2** · 5 de diciembre de 2026. Agrega los casos negativos que pidió el [threat model](threat-model.md) 0.5, aprobados por el instructor al cerrar S03: US-05 ❌10 a ❌12, US-07 ❌8, US-08 ❌4, US-09 ❌6, US-19 ❌12 y US-21 ❌8; amplía US-01 ❌10 y US-24 ❌7. US-07 ❌8 y US-08 ❌2 a ❌4 son Imprescindibles aunque la historia sea Si da el tiempo, porque las páginas están publicadas.
- **Versión 1.1** · 30 de noviembre de 2026. Agrega los casos negativos que pidió el [threat model](threat-model.md) 0.4 y ajusta US-02, US-04, US-14, US-21, US-22 y US-23 a los [requisitos](requirements.md) 1.2. Los casos marcados *Si da el tiempo* tienen esa prioridad aunque la historia sea Imprescindible.
- **Estado:** aprobadas por el instructor el 30 de noviembre de 2026, junto con los [requisitos](requirements.md) (etapa `stage-01-requirements`). Los cambios de la 1.2, el 5 de diciembre de 2026, junto con los requisitos 1.4.
- **Origen:** entrevista de requisitos, con el prompt [`prompts/01-requirements-interview.md`](../prompts/01-requirements-interview.md).

## Cómo leer este documento

Cada historia tiene:

- un identificador;
- la prioridad del requisito más alto que cubre, con los niveles de `requirements.md`;
- los requisitos que cubre;
- sus criterios de aceptación en formato Dado / Cuando / Entonces.

Las historias de autenticación, sesión y transferencias incluyen al menos un **caso negativo**, marcado con ❌. Cada caso negativo describe el ataque o el error que simula y lo que debe pasar, y se convierte en una prueba (regla 7 del código).

**Usuarios y saldos de referencia** (RF-01, RF-24): `ana` tiene USD 15.000 en la corriente y USD 5.000 en el ahorro; `bruno`, USD 800 y USD 200; `carla`, USD 100 y USD 1.000; `dora`, que todavía no tiene TOTP, USD 1.000 y USD 0. El umbral de reautenticación es USD 1.000 acumulados en 24 horas. Los límites a terceros son USD 5.000 por operación y USD 10.000 por usuario en 24 horas.

---

## Inicio de sesión

### US-01: Iniciar sesión con contraseña y TOTP

**Prioridad:** Imprescindible · **Cubre:** RF-06, RF-07, RF-09, RS-04, RS-06, RS-39

Como cliente del banco, quiero iniciar sesión con mi contraseña y un código de mi app autenticadora, para entrar a mis cuentas aunque no tenga mi passkey a mano.

1. Dado que `ana` está en la página de inicio de sesión del servidor de identidad, cuando escribe su correo y su contraseña correctos, entonces se le pide el código TOTP y todavía no tiene sesión.
2. Dado que `ana` escribió bien la contraseña, cuando escribe un código TOTP válido que no se ha usado, entonces vuelve a la web con la sesión iniciada y ve sus cuentas.
3. ❌ **Solo la contraseña.** Dado que `ana` escribió bien la contraseña, cuando intenta llegar a la web sin escribir el TOTP (por ejemplo, abriendo directamente una página protegida), entonces no tiene sesión y vuelve a la pantalla del TOTP.
4. ❌ **Código reutilizado.** Dado que `ana` inició sesión con un código TOTP, cuando alguien usa ese mismo código otra vez dentro de su periodo de 30 segundos (como haría un phishing con proxy que lo capturó), entonces se rechaza.
5. ❌ **Código fuera de la ventana.** Dado un código de hace más de un periodo de 30 segundos, cuando se envía, entonces se rechaza.
6. ❌ **Fuerza bruta.** Dado que `carla` escribió bien la contraseña, cuando envía varios códigos TOTP incorrectos seguidos, entonces la cuenta se bloquea por un tiempo que crece con cada repetición, y los intentos durante el bloqueo se rechazan aunque el código sea correcto.
7. ❌ **Contraseña en el campo equivocado.** Dado un intento con un usuario que no existe, cuando se registra en el log y en la auditoría, entonces aparece como "usuario desconocido" y nunca con el texto que se escribió.
8. ❌ **Secretos en el log.** Dado un intento con una contraseña incorrecta, cuando se revisa el log, entonces no aparece ni la contraseña ni el código.
9. ❌ **Fuerza bruta de la contraseña.** Dado el correo de `carla`, cuando se envían varias contraseñas incorrectas seguidas, entonces la cuenta se bloquea y, durante el bloqueo, también se rechaza la contraseña correcta.
10. ❌ **Redirección a otro sitio.** Dado un enlace a la página de inicio de sesión con `ReturnUrl=https://sitio-falso.example` (también en el enlace de `LoginWith2fa` a `LoginWithRecoveryCode`), cuando `ana` inicia sesión, entonces el servidor de identidad ignora la URL absoluta y la lleva a una ruta local. Lo mismo en `/login` de la web, y con un `ReturnUrl` que empieza con `/` y sigue con un carácter de control (`/%09/sitio-falso.example`, también `\n` y `\r\n`), que el navegador convierte en `//sitio-falso.example`: vuelve a una ruta del propio sitio, sin error.
11. ❌ **Código en paralelo** (*Si da el tiempo*). Dado un código TOTP válido de `ana`, cuando llegan dos peticiones con ese código al mismo tiempo, entonces solo una se acepta.

### US-02: Iniciar sesión con passkey

**Prioridad:** Imprescindible · **Cubre:** RF-06, RF-08, RS-10, RS-11, RS-12, RS-14

Como cliente del banco, quiero iniciar sesión con mi passkey (Touch ID), para entrar sin escribir una contraseña y sin que un sitio falso pueda robarme la credencial.

1. Dado que `ana` tiene una passkey registrada, cuando elige "Iniciar sesión con passkey" y confirma con Touch ID, entonces vuelve a la web con la sesión iniciada sin que se le pida TOTP.
2. Dado que el inicio de sesión fue con passkey, cuando la web recibe el token, entonces sabe con qué método se autenticó el usuario.
3. ❌ **Sin verificación de usuario.**
   - **E2E:** dado un autenticador virtual configurado con `isUserVerified: false`, cuando se pide la passkey, entonces el navegador bloquea la ceremonia y no llega nada al servidor (POC 0001, comprobación 5).
   - **Integración:** dada una respuesta construida con el flag UV en 0, cuando llega al servidor, entonces se rechaza.
4. ❌ **Replay.** Dada una respuesta de passkey válida que ya se usó para iniciar sesión, cuando se reenvía al servidor, entonces se rechaza porque el challenge ya se consumió.
5. ❌ **Origin incorrecto.** Dada una respuesta firmada desde otro puerto de `localhost` (RP ID `localhost`), cuando llega al servidor con el header `Origin` **igual** a ese origin (prueba de integración), entonces la rechaza porque el origin no está en la lista fija de `ValidateOrigin`. Con la configuración por defecto, Identity la aceptaría (POC 0001, sorpresa S2).
6. ❌ **RP ID imposible.** Dada una página en `https://127.0.0.1:<puerto>`, cuando intenta pedir la passkey, entonces el navegador no la ofrece, porque el RP ID no puede ser una IP.
7. ❌ **Firma alterada.** Dada una respuesta de passkey con la firma modificada, cuando llega al servidor, entonces se rechaza.
8. ❌ **Replay con la cookie de estado** (integración). Dada una respuesta de passkey ya usada y la cookie de estado del challenge que la acompañó, cuando se reenvían juntas, entonces se rechaza. Si la prueba muestra que se acepta, se documenta como hallazgo de seguridad y se decide qué hacer.

---

## Passkeys y credenciales

### US-03: Registrar una passkey

**Prioridad:** Imprescindible · **Cubre:** RF-05, RF-10, RF-11, RS-10, RS-13, RS-14, RS-16, RS-17, RS-22

Como cliente, quiero registrar una passkey en mi cuenta, para poder entrar con Touch ID en vez de con contraseña y TOTP.

1. Dado que `ana` inició sesión y abre "Passkeys" en la gestión de la cuenta, cuando elige "Agregar passkey", entonces se le pide reautenticarse antes de crear la credencial, y la passkey se ofrece primero si ya tiene otra.
2. Dado que `ana` se reautenticó hace menos de 2 minutos, cuando confirma con Touch ID, entonces la passkey queda en la lista con un nombre sugerido (o "Passkey N" si no se reconoce el autenticador), su fecha de creación y, si da el tiempo, la fecha del último uso y si está sincronizada.
3. Dado que la passkey se agregó, entonces queda en la auditoría y se cierran las demás sesiones de `ana` (en la web, también la actual vuelve a pasar por el servidor de identidad, RS-22). No hay aviso por correo: ningún componente envía correo.
4. Dado un usuario recién registrado, cuando se le ofrece registrar una passkey, entonces también se le pide reautenticación, y si la hace con TOTP necesita el código siguiente al que usó para activar la cuenta.
5. ❌ **Sesión recién robada.** Dado un atacante con la sesión de `ana` recién iniciada (por ejemplo, con un phishing con proxy), cuando intenta agregar su propia passkey sin reautenticarse, entonces se rechaza: el inicio de sesión no cuenta como reautenticación.
6. ❌ **Reautenticación vencida.** Dado que `ana` se reautenticó hace más de 2 minutos, cuando intenta agregar la passkey, entonces se rechaza y se le pide reautenticarse otra vez.
7. ❌ **Reautenticación reutilizada.** Dado que `ana` usó una reautenticación para agregar una passkey, cuando intenta agregar una segunda con esa misma reautenticación, entonces se rechaza.
8. ❌ **Límite de passkeys.** Dado que `ana` ya tiene 10 passkeys, cuando intenta agregar otra, entonces se rechaza.
9. ❌ **Nombre malicioso.** Dado un nombre de passkey con `<script>alert(1)</script>`, cuando se muestra en la lista, entonces se ve como texto y no se ejecuta. Un nombre que supera la longitud máxima se rechaza.
10. ❌ **Reautenticación en paralelo** (*Si da el tiempo*). Dado que `ana` se reautenticó una vez, cuando llegan al mismo tiempo dos peticiones para agregar una passkey con esa reautenticación, entonces solo una pasa.

### US-04: Eliminar o renombrar una passkey

**Prioridad:** Imprescindible · **Cubre:** RF-10, RS-14, RS-16, RS-17, RS-22, RS-23

Como cliente, quiero eliminar una passkey que perdí y cambiar el nombre de las que tengo, para que un dispositivo perdido no pueda entrar a mi cuenta.

1. Dado que `ana` tiene dos passkeys, cuando cambia el nombre de una, entonces el nombre nuevo aparece en la lista.
2. Dado que `ana` se reautenticó, cuando elige eliminar una passkey y confirma en la pantalla que muestra su nombre, entonces la passkey desaparece, ya no sirve para iniciar sesión, queda en la auditoría y, si da el tiempo, le llega un aviso por correo.
3. Dado que `ana` tiene una sola passkey, cuando la elimina, entonces se permite, porque todavía puede entrar con contraseña y TOTP.
4. Dado que `ana` tiene la sesión abierta en dos dispositivos, cuando elimina una passkey desde uno, entonces en el servidor de identidad la sesión del otro cae de inmediato. En la web, con la versión simple (RS-23), cae cuando vence su access token, que en el perfil de demostración dura 1 minuto. Con Back-Channel Logout (RS-24), caería de inmediato también en la web. Como se revocan todos los refresh tokens (RS-22), la sesión actual de la web también vuelve a pasar por el servidor de identidad.
5. ❌ **Passkey ajena.** Dado que `ana` conoce el id de una passkey de `bruno`, cuando envía la petición para eliminarla cambiando el id, entonces se rechaza y la passkey de `bruno` sigue intacta.
6. ❌ **Sin reautenticación.** Dado un atacante con la cookie de `ana`, cuando intenta eliminar sus passkeys sin reautenticarse, entonces se rechaza.
7. ❌ **Sello sin actualizar.** Dado que se eliminó una passkey, cuando la otra sesión hace una petición al servidor de identidad, entonces se rechaza en esa misma petición y no 30 minutos después.

### US-05: Reautenticarse para una acción sensible

**Prioridad:** Imprescindible · **Cubre:** RF-20, RNF-15, RS-04, RS-14, RS-15, RS-22, RS-44, RS-53, RS-64

Como cliente, quiero que el banco me pida confirmar quién soy justo antes de cambiar mis credenciales o de transferir un monto alto, para que alguien con mi sesión no pueda hacerlo.

1. Dado que `ana` tiene passkey, cuando se le pide reautenticarse, entonces la página ofrece primero la passkey y también permite contraseña con TOTP o contraseña con un código de recuperación.
2. Dado que `ana` no tiene passkey, cuando se le pide reautenticarse, entonces se le piden la contraseña y el TOTP.
3. Dado que `ana` se reautenticó, entonces la reautenticación sirve para una sola acción y vence en 2 minutos y, si da el tiempo, la pantalla muestra el tiempo que queda.
4. Dado que la acción la inicia la web, cuando vuelve del servidor de identidad, entonces la web valida `auth_time` en el ID token y rechaza un `auth_time` anterior a la petición.
5. ❌ **TOTP solo.** Dado un atacante que vio un código TOTP de `ana`, cuando intenta reautenticarse solo con ese código, sin la contraseña, entonces se rechaza.
6. ❌ **Código de inicio de sesión.** Dado que `ana` acaba de entrar con un código TOTP, cuando intenta reautenticarse con ese mismo código, entonces se rechaza y necesita el siguiente.
7. ❌ **Fuerza bruta en la reautenticación.** Dado varios fallos de reautenticación, cuando se suman a los del inicio de sesión, entonces la cuenta se bloquea según la misma regla.
8. ❌ **Saltarse `prompt=login`.** Dado que la web mandó a `ana` a `/connect/authorize` con `prompt=login` o `max_age=0`, cuando vuelve directo a esa URL sin autenticarse, o con la marca de la hora del desafío alterada, entonces el servidor de identidad no emite el código y vuelve a mostrar la página de inicio de sesión.
9. ❌ **`auth_time` que avanza solo.** Dado que `ana` inició sesión hace más de 2 minutos, cuando hace varias peticiones al servidor de identidad y cambia el sello de seguridad, entonces `auth_time` sigue siendo la hora del inicio de sesión. Un inicio con passkey lleva el `amr` decidido en el diseño, nunca `pwd`.
10. ❌ **Reautenticación de otra acción.** Dado que `ana` se reautenticó para agregar una passkey, cuando la misma sesión intenta regenerar los códigos, cambiar la contraseña o eliminar una passkey con esa reautenticación, entonces se rechaza, se le pide reautenticarse y la reautenticación sigue sin usar. La auditoría anota la acción con la que se consumió cada reautenticación.
11. ❌ **Reautenticación de otra sesión.** Dado que `ana` se reautenticó en una sesión, cuando otra sesión suya (por ejemplo, la de un atacante que la robó antes) intenta cualquier acción sensible con esa reautenticación, entonces se rechaza. Con la copia exacta de la cookie de `ana`, el atacante está en la misma sesión: es la limitación RS-64.
12. ❌ **CSRF en el servidor de identidad.** Dado una página en otro puerto de `localhost` que `ana` abre con su sesión del servidor de identidad activa, cuando envía un POST que cambia estado (cambiar la contraseña, regenerar los códigos, cerrar las demás sesiones o cerrar sesión) sin el token antiforgery, entonces se rechaza y no cambia nada.

### US-24: Activar el TOTP por primera vez

**Prioridad:** Imprescindible · **Cubre:** RF-01, RF-12, RS-07, RS-08, RS-09, RS-38, RS-52

Como cliente que todavía no tiene app autenticadora, quiero activarla escaneando un QR, para que mi contraseña nunca sea suficiente para entrar.

1. Dado que `dora` tiene contraseña pero no TOTP, cuando escribe su contraseña correcta, entonces se le lleva a activar el TOTP y no puede usar ninguna otra parte de la app hasta terminar.
2. Dado la página de activación, entonces muestra el QR (SVG generado en el servidor) y la clave en texto, y la respuesta lleva `Cache-Control: no-store`.
3. Dado que `dora` escanea el QR y escribe un código válido, entonces el TOTP queda activo, la semilla se guarda cifrada, la activación queda en la auditoría y recibe 10 códigos de recuperación que se muestran una sola vez.
4. Dado la base de datos después de la activación, cuando se abre, entonces los códigos de recuperación están guardados con hash, nunca en texto claro.
5. ❌ **Activar sin confirmar.** Dado que `dora` vio el QR pero envía un código incorrecto, entonces el TOTP no se activa, el fallo cuenta para el bloqueo (RS-04) y sigue sin acceso a la app.
6. ❌ **Saltarse la activación.** Dado que `dora` escribió bien la contraseña, cuando intenta abrir directamente una página de la app o volver a la web, entonces no tiene sesión y vuelve a la activación.
7. ❌ **Secretos expuestos.** Dado que se mostró la clave, cuando se revisan los logs, la URL, la telemetría y la caché del navegador, entonces no aparecen ni la clave ni la URI `otpauth://`. Y dado que `ana` ya tiene el TOTP activo, cuando busca una página que muestre o exporte la clave, entonces ninguna la devuelve: una clave nueva solo se obtiene con RF-15.
8. ❌ **Códigos otra vez.** Dado que `dora` ya vio sus códigos, cuando vuelve a la página o recarga, entonces no se muestran de nuevo.

### US-06: Reconfigurar el TOTP

**Prioridad:** Si da el tiempo (salvo el punto 5, que es Imprescindible) · **Cubre:** RF-12, RF-15, RF-16, RS-07, RS-08, RS-14, RS-22

Como cliente que cambió de teléfono, quiero reconfigurar mi app autenticadora, para seguir entrando con contraseña y TOTP sin quedar nunca protegido solo por la contraseña.

1. Dado que `ana` se reautenticó (con la semilla actual más la contraseña, o con una passkey), cuando elige "Reconfigurar la app autenticadora", entonces ve una semilla nueva con su QR y su clave en texto, y la respuesta lleva `Cache-Control: no-store`.
2. Dado que `ana` confirma con un código de la semilla nueva, entonces la nueva reemplaza a la anterior, se guarda cifrada con la clave de datos vigente, se cierran sus demás sesiones, queda en la auditoría y le llega un aviso por correo.
3. ❌ **Abandono a la mitad.** Dado que `ana` vio la semilla nueva pero no la confirmó, cuando vuelve a iniciar sesión, entonces la semilla anterior sigue funcionando y la nueva no.
4. ❌ **Semilla anterior después del cambio.** Dado que `ana` confirmó la semilla nueva, cuando usa un código de la anterior, entonces se rechaza.
5. ❌ **Desactivar el TOTP.** Dado cualquier usuario, cuando intenta desactivar el TOTP (buscando la página `Disable2fa` o con una petición directa), entonces no existe la ruta o se rechaza, y el TOTP sigue activo.
6. ❌ **Secretos expuestos.** Dado que se mostró la semilla nueva, cuando se revisan los logs, la URL y la telemetría, entonces no aparecen ni la clave ni la URI `otpauth://`.

### US-07: Usar y regenerar los códigos de recuperación

**Prioridad:** Si da el tiempo (salvo ❌8, Imprescindible: la página está publicada desde S01) · **Cubre:** RF-09, RF-13, RF-14, RS-09, RS-14, RS-17

Como cliente que perdió el teléfono, quiero entrar con un código de recuperación, para no quedar fuera de mi cuenta.

1. Dado que `ana` activó el TOTP, entonces recibe 10 códigos que se muestran una sola vez, y en la base de datos solo queda su hash.
2. Dado que `ana` entra con contraseña y un código de recuperación, entonces el código se consume, ve cuántos le quedan, ve un aviso visible para reconfigurar el TOTP (sin obligar), le llega un correo con el texto aprobado y el uso queda en la auditoría.
3. Dado que a `ana` le quedan 3 códigos o menos, entonces se le sugiere regenerarlos.
4. Dado que `ana` se reautenticó (si no tiene a mano el TOTP ni una passkey, la reautenticación consume otro código), cuando regenera los códigos, entonces recibe 10 nuevos y los anteriores dejan de servir.
5. ❌ **Código reutilizado.** Dado un código ya usado, cuando se intenta otra vez, entonces se rechaza.
6. ❌ **Código anterior a la regeneración.** Dado que `ana` regeneró los códigos, cuando usa uno de la lista anterior, entonces se rechaza.
7. ❌ **Código sin contraseña.** Dado un código de recuperación válido, cuando se usa sin la contraseña, ya sea para iniciar sesión o para reautenticarse, entonces se rechaza.
8. ❌ **Regenerar sin reautenticación** (Imprescindible). Dado un atacante con la cookie de `ana`, cuando intenta regenerar los códigos sin reautenticarse, entonces se rechaza y los códigos no cambian.

### US-08: Cambiar la contraseña

**Prioridad:** Si da el tiempo (salvo ❌2 a ❌4, Imprescindibles: la página está publicada desde S01) · **Cubre:** RF-17, RS-01, RS-02, RS-03, RS-04, RS-14, RS-22

Como cliente, quiero cambiar mi contraseña, para sacar de mi cuenta a quien la haya conocido.

1. Dado que `ana` se reautenticó, cuando escribe una contraseña nueva que cumple la política, entonces se guarda con el hash de Identity cifrado con el pepper, se cierran sus demás sesiones, queda en la auditoría y le llega un aviso por correo.
2. ❌ **Contraseña débil.** Dado una contraseña de menos de 12 caracteres, o una que está en la lista local de prohibidas, cuando se envía, entonces se rechaza con un mensaje que dice por qué.
3. ❌ **Sin reautenticación.** Dado un atacante con la cookie de `ana`, cuando intenta cambiar la contraseña sin reautenticarse, entonces se rechaza.
4. ❌ **Adivinar la contraseña actual** (Imprescindible). Dado un atacante con la cookie de `ana` y una reautenticación vigente, que no sabe la contraseña, cuando prueba contraseñas en el campo de la contraseña actual, entonces cada fallo cuenta para el bloqueo (RS-04). Sin una reautenticación vigente, la contraseña actual ni siquiera se compara.

---

## Alta y recuperación

### US-09: Registrarme

**Prioridad:** Si da el tiempo · **Cubre:** RF-03, RF-04, RF-05, RF-12, RF-13, RS-01, RS-32, RNF-12

Como persona nueva, quiero abrir una cuenta en CryptoLab, para tener mis propias cuentas y probar las transferencias.

1. Dado un correo `@cryptolab.test` nuevo y una contraseña que cumple la política, cuando me registro, entonces la pantalla pide activar el TOTP. Ningún componente envía correo.
2. Dado que confirmé el correo, cuando activo el TOTP con un código válido, entonces recibo los 10 códigos de recuperación, la cuenta queda activa, se crean una cuenta corriente con USD 2.000 y una de ahorro con USD 0, y se me ofrece registrar una passkey.
3. ❌ **Enumeración en el registro.** Dado un correo que ya tiene cuenta, cuando alguien intenta registrarse con él, entonces la pantalla es igual que con un correo nuevo y no se crea nada. No se envía un aviso: ningún componente envía correo.
4. ❌ **Cuenta sin TOTP.** Dado que confirmé el correo pero no activé el TOTP, cuando intento iniciar sesión, entonces no tengo acceso a la app hasta terminar la activación.
5. ❌ **Correo sin confirmar.** Dado que no confirmé el correo, cuando intento continuar el alta, entonces no se puede.
6. ❌ **Confirmar una cuenta ajena.** Dado que alguien registró un correo que no es suyo, cuando ve la página que sigue al alta, entonces no ve ningún enlace de confirmación. Ningún componente envía correo.

### US-10: Restablecer una contraseña olvidada

**Prioridad:** Si da el tiempo · **Cubre:** RF-18, RS-04, RS-22, RS-31

> **Pendiente de decisión (T22).** No está implementada en `v1.0.0`. La descripción, el punto 2 y los casos ❌4, ❌5 y ❌6 todavía suponen un enlace por correo, y desde el 2026-12-07 ningún componente envía correo. Antes de empezar T22, el instructor decide cómo se restablece la contraseña sin ese enlace, y se reescriben esos criterios.

Como cliente que olvidó su contraseña, quiero restablecerla con un enlace por correo y mi segundo factor, para volver a entrar sin que el correo solo baste.

1. Dado que `ana` pide "Olvidé mi contraseña", entonces la pantalla responde lo mismo que para cualquier correo. No se envía un enlace: ningún componente envía correo. Quien conserva un segundo factor se recupera con TOTP, un código o una passkey.
2. Dado que `ana` abre el enlace antes de 15 minutos, cuando presenta un TOTP, un código de recuperación o una passkey, y luego una contraseña nueva, entonces la contraseña cambia y se cierran todas sus sesiones.
3. ❌ **Enumeración.** Dado un correo registrado y otro que no existe, cuando se pide "Olvidé mi contraseña" con cada uno, entonces la respuesta en pantalla es la misma.
4. ❌ **Solo el correo.** Dado un atacante que controla el buzón de `ana`, cuando abre el enlace pero no presenta un segundo factor, entonces no puede fijar la contraseña, y sus fallos cuentan para el bloqueo.
5. ❌ **Enlace vencido.** Dado un enlace de hace más de 15 minutos, cuando se abre, entonces se rechaza.
6. ❌ **Enlace reutilizado.** Dado un enlace con el que ya se cambió la contraseña, cuando se vuelve a usar, entonces se rechaza, porque cambió el sello de seguridad.

### US-11: Recuperar el acceso cuando lo perdí todo

**Prioridad:** Si da el tiempo · **Cubre:** RF-19, RS-22, RS-38, RS-51

Como instructor, quiero restablecer los factores de un usuario que perdió la passkey, el TOTP y los códigos, para devolverle el acceso sin llegar a conocer su credencial.

1. Dado que `carla` lo perdió todo, cuando el instructor ejecuta el comando local, entonces se eliminan sus passkeys, su semilla TOTP y sus códigos de recuperación, se cierran sus sesiones y queda en la auditoría. No se envía un enlace: ningún componente envía correo.
2. ❌ **El instructor conoce la credencial.** Dado el comando, cuando termina, entonces no fijó ni mostró ninguna contraseña ni ninguna semilla.
3. ❌ **Enlace reutilizado.** Ya no aplica (2026-12-07): ningún componente envía correo, así que el comando no envía un enlace que se pueda reutilizar.

---

## Sesión

### US-12: Cerrar sesión

**Prioridad:** Imprescindible · **Cubre:** RF-21, RS-19, RS-20, RS-21, RS-45, RS-58

Como cliente, quiero cerrar sesión, para que nadie pueda seguir usando mi cuenta en este dispositivo.

1. Dado que `ana` tiene la sesión iniciada, cuando elige "Cerrar sesión", entonces se borra el ticket de la web, se cierra la sesión del servidor de identidad en ese dispositivo y se revocan sus refresh tokens.
2. Dado que `ana` cerró sesión, cuando elige "Iniciar sesión", entonces se le piden las credenciales otra vez.
3. Dado cualquier momento de la sesión, cuando se revisa lo que recibe el navegador, entonces solo tiene cookies `__Host-`, `HttpOnly` y `Secure`, y nunca un access token, un refresh token ni un ID token.
4. ❌ **Cookie robada después del cierre.** Dado que un atacante copió la cookie de `ana` antes de que cerrara sesión, cuando la usa después, entonces la web no la acepta, porque el ticket ya no existe.
5. ❌ **Refresh token después del cierre.** Dado un refresh token de una sesión cerrada, cuando se usa en el servidor de identidad, entonces se rechaza.
6. ❌ **Redirección después del cierre.** Dado un pedido a `/connect/endsession` con un `post_logout_redirect_uri` que no está registrado para la web, cuando llega al servidor de identidad, entonces no redirige ahí.

### US-13: Sesión que vence

**Prioridad:** Imprescindible · **Cubre:** RS-19, RNF-13

Como banco, quiero que la sesión venza por inactividad y por duración máxima, para limitar el daño de una sesión olvidada o robada.

1. Dado que `ana` no hace nada durante 15 minutos (o el tiempo del perfil de demostración), cuando vuelve a la web, entonces se le pide iniciar sesión otra vez.
2. Dado que `ana` lleva 8 horas con la sesión iniciada aunque esté activa, cuando hace una petición, entonces la sesión vence: la actividad no renueva el máximo.
3. ❌ **Sesión más larga en otra capa.** Dado que la sesión de la web venció, cuando se intenta renovar con el refresh token o con la sesión del servidor de identidad, entonces no se obtiene una sesión que dure más que la de la web.

### US-14: Cerrar las demás sesiones y revocar por cambios de credenciales

**Prioridad:** Imprescindible (la revocación por cambios de credenciales); Si da el tiempo (el botón "Cerrar las demás"); Back-Channel Logout es Solo documentado (ADR 0002) · **Cubre:** RF-22, RS-22, RS-23, RS-24

Como cliente que sospecha que alguien entró a su cuenta, quiero cerrar todas mis otras sesiones, para sacar al intruso sin cerrar la mía.

1. Dado que `ana` tiene sesiones en dos dispositivos, cuando elige "Cerrar las demás sesiones" en uno, entonces la otra deja de servir en la web y en el servidor de identidad. Su sesión actual sigue en el servidor de identidad; en la web vuelve a pasar por el servidor de identidad cuando falla su renovación, porque se revocan todos los refresh tokens (limitación de RS-22).
2. Dado cualquier cambio de credenciales de la tabla de RS-22, entonces se llama a `UpdateSecurityStampAsync`, se cierran las demás sesiones, la actual se renueva en el servidor de identidad y se revocan los refresh tokens de todas las sesiones.
3. ~~Back-Channel Logout.~~ **No aplica con el ADR 0002:** RS-24 es Solo documentado, porque OpenIddict 7.10.0 no emite logout tokens.
4. ~~❌ Logout token falso.~~ **No aplica con el ADR 0002**, por la misma razón.
5. ❌ **Sesión vieja después de un cambio.** Dado que `ana` cambió una credencial en un dispositivo, cuando la otra sesión hace una petición al servidor de identidad, entonces se rechaza de inmediato. Cuando hace una petición a la web, con la versión simple (RS-23) se rechaza en cuanto vence su access token (1 minuto en el perfil de demostración), porque la renovación falla. Con Back-Channel Logout (RS-24) se rechazaría de inmediato.

### US-15: Ver mi actividad reciente

**Prioridad:** Si da el tiempo · **Cubre:** RF-23, RS-38, RS-42, RS-51

Como cliente, quiero ver los eventos de seguridad de mi cuenta, para detectar un acceso o un cambio que no hice.

1. Dado que `ana` abre "Actividad reciente", entonces ve sus inicios de sesión (con el método), sus reautenticaciones, sus cambios de credenciales y sus cierres de sesión, con la fecha en hora local.
2. ❌ **Actividad ajena.** Dado que `ana` cambia el id de usuario en la petición, cuando pide la actividad de `bruno`, entonces no la recibe.
3. ❌ **Editar la auditoría.** Dado una petición directa para editar o borrar un evento, cuando llega, entonces no existe esa operación.

---

## Cuentas y transferencias

### US-16: Ver mis cuentas y su historial

**Prioridad:** Imprescindible · **Cubre:** RF-24, RF-25, RF-30, RS-30, RNF-01

Como cliente, quiero ver mis cuentas, sus saldos y sus movimientos, para saber cuánto dinero tengo y en qué se movió.

1. Dado que `ana` inició sesión, cuando abre "Mis cuentas", entonces ve su cuenta corriente y la de ahorro con el saldo en formato `USD 15.000,00`.
2. Dado que `ana` abre una cuenta, entonces ve los movimientos del más reciente al más antiguo, paginados, con la fecha en hora local, el tipo, el monto, la contraparte enmascarada y el saldo resultante.
3. ❌ **Historial ajeno.** Dado que `ana` conoce el id de una cuenta de `bruno`, cuando pide su historial a la API, entonces recibe 404, igual que si la cuenta no existiera.
4. ❌ **Editar un movimiento.** Dado una petición directa para editar o borrar un movimiento, cuando llega a la API, entonces no existe esa operación.

### US-17: Transferir entre mis cuentas

**Prioridad:** Imprescindible · **Cubre:** RF-26, RS-25, RS-26, RS-27

Como cliente, quiero mover dinero entre mi cuenta corriente y la de ahorro, para organizar mi dinero sin trámites.

1. Dado que `ana` elige su cuenta corriente como origen y la de ahorro como destino, cuando transfiere USD 6.000, entonces se hace sin reautenticación y sin aplicar los límites a terceros, porque el dinero no sale de `ana`.
2. ❌ **Sin saldo.** Dado que el ahorro de `ana` tiene USD 5.000, cuando intenta transferir USD 5.000,01 a su cuenta corriente, entonces se rechaza por saldo insuficiente.
3. ❌ **Misma cuenta.** Dado que el origen y el destino son la misma cuenta, cuando se envía, entonces se rechaza.

### US-18: Transferir a un tercero

**Prioridad:** Imprescindible (salvo el punto 9, que es Si da el tiempo) · **Cubre:** RF-27, RF-31, RS-20, RS-25, RS-26, RS-27, RS-33, RS-34, RS-53, RS-54

Como cliente, quiero transferir dinero a la cuenta de otra persona, para pagarle.

1. Dado que `ana` escribe el número de la cuenta corriente de `bruno` y USD 50, cuando revisa el resumen, entonces ve el titular enmascarado ("Br*** T.") y, al confirmar, la transferencia se hace: su saldo baja y el de `bruno` sube en la misma transacción.
2. ❌ **Cuenta de origen ajena.** Dado que `ana` tiene la sesión iniciada, cuando envía a la API una transferencia con la cuenta de `bruno` como origen (cambiando el id en la petición), entonces se rechaza y ningún saldo cambia.
3. ❌ **Sin pasar por la interfaz.** Dado una petición directa a la API que se salta las validaciones de la interfaz, cuando trae datos inválidos, entonces la API la rechaza igual.
4. ❌ **Monto inválido.** Dado un monto de 0, negativo, con más de 2 decimales, en notación científica (`1e5`) o que desborda un `long`, cuando se envía, entonces se rechaza.
5. ❌ **Comparación de texto.** Dado un saldo de USD 100,00 y una transferencia de USD 20,00, cuando se compara el monto con el saldo, entonces la comparación es numérica y la transferencia pasa: con una comparación de texto, "20.00" > "100.00" la rechazaría.
6. ❌ **Límite por operación.** Dado que `ana` tiene saldo suficiente, cuando transfiere USD 6.000 a `bruno`, entonces se rechaza por el límite de USD 5.000.
7. ❌ **Sin saldo.** Dado que `bruno` tiene USD 800 en la corriente, cuando intenta transferir USD 1.500, entonces se rechaza por saldo insuficiente.
8. ❌ **Recorrer números de cuenta.** Dado que `ana` consulta muchos números de cuenta seguidos, existan o no, cuando supera el límite, entonces el limitador de frecuencia de ASP.NET Core rechaza las consultas siguientes y no muestra más titulares. Si un número no existe, el error es genérico.
9. ❌ **XSS en la descripción.** Dado una descripción con `<script>`, cuando `bruno` ve su historial, entonces se muestra como texto. Una descripción de más de 140 caracteres se rechaza.
10. ❌ **Tokens inválidos en la API.** Dado un access token vencido, de otro emisor, con otra audiencia (incluido un ID token), sin el scope, con la firma alterada o con `alg: none`, cuando llega a la API, entonces responde 401 y no hace nada.
11. ❌ **CSRF desde otro puerto.** Dado que `ana` tiene la sesión iniciada y abre una página servida en otro puerto de `localhost`, cuando esa página envía a la web un POST de transferencia de USD 50 sin el token antiforgery, entonces la web lo rechaza y no hay movimiento.
12. ❌ **Clickjacking.** Dado una página en otro puerto de `localhost` que carga la confirmación de la transferencia en un `iframe`, cuando se abre, entonces el navegador no muestra la web dentro del `iframe`.
13. ❌ **Límite diario.** Dado que `ana` tiene saldo de sobra, cuando transfiere USD 6.000 y después tres de USD 4.000 a `bruno`, entonces la de USD 6.000 se rechaza por el límite por operación y la tercera de USD 4.000 por el diario. Y dado una transferencia a las 23:59, cuando se hace otra a las 00:01, entonces cuentan juntas para el límite (ventana móvil, no por día calendario).

### US-19: Confirmar con passkey una transferencia alta

**Prioridad:** Imprescindible · **Cubre:** RF-29, RS-14, RS-18, RS-48

Como cliente, quiero que las transferencias altas a terceros me pidan confirmar con mi passkey, para que alguien con mi sesión no pueda vaciar mi cuenta.

1. Dado que `ana` no ha hecho transferencias a terceros en 24 horas, cuando transfiere USD 50 a `bruno`, entonces pasa sin reautenticación.
2. Dado que `ana` transfiere USD 2.000 a `bruno`, entonces se le pide reautenticarse, y la reautenticación queda ligada a esa cuenta de origen, ese destino y ese monto.
3. Dado que `ana` se reautenticó para esa transferencia, cuando la confirma, entonces se hace, y esos USD 2.000 no suman al acumulado.
4. Dado una transferencia entre las cuentas propias de `ana` por cualquier monto, entonces nunca se pide reautenticación.
5. ❌ **Sin reautenticación.** Dado un atacante con la sesión de `ana`, cuando envía USD 2.000 a la API sin reautenticación, entonces la API responde pidiendo la reautenticación (*step-up*) y no transfiere.
6. ❌ **Cambiar los datos después de reautenticarse.** Dado que `ana` se reautenticó para USD 2.000 a `bruno`, cuando la petición llega con otro destino o con otro monto, entonces se rechaza.
7. ❌ **Partir el monto.** Dado que `ana` transfiere USD 999 a `bruno` sin reautenticarse, cuando transfiere otros USD 999, entonces se le pide reautenticación, porque el acumulado de 24 horas supera USD 1.000.
8. ❌ **Reautenticación reutilizada.** Dado una reautenticación que ya se usó para una transferencia, cuando se presenta para otra, entonces se rechaza.
9. ❌ **Sesión recién creada.** Dado que `ana` inició sesión hace menos de 2 minutos (como pasa con una sesión robada por un phishing con proxy), cuando transfiere USD 2.000 a `bruno`, entonces igual se le pide reautenticación: el inicio de sesión no cuenta.
10. ❌ **Reautenticarse con otra cuenta.** Dado un atacante con la sesión de `ana` en la web, cuando la web le pide reautenticarse para USD 2.000 y él lo hace con la cuenta de `bruno`, entonces la web ve que el `sub` del ID token nuevo no es el de la sesión, no llama a la API y no hay transferencia (E2E).
11. ❌ **Reautenticación en paralelo** (*Si da el tiempo*). Dado que `ana` se reautenticó para una transferencia, cuando llegan al mismo tiempo dos transferencias con esa reautenticación, entonces solo una pasa.
12. ❌ **Reautenticación de otra transferencia.** Dado un desafío de *step-up* pendiente para una transferencia del atacante, hecha con la sesión robada de `ana`, cuando `ana` se reautentica para otra transferencia suya, entonces esa reautenticación no desbloquea el desafío del atacante.

### US-20: Transferencias sin duplicados y sin carreras

**Prioridad:** Imprescindible · **Cubre:** RF-28, RS-27, RS-28, RS-29, RS-49

Como cliente, quiero que un doble clic, un reintento o varias peticiones simultáneas no muevan mi dinero dos veces ni me dejen en negativo, para confiar en el saldo que veo.

1. Dado que `ana` confirma una transferencia y la red falla, cuando la BFF reintenta con la misma clave de idempotencia y los mismos datos, entonces la API devuelve el resultado original y hay un solo movimiento.
2. Dado que la primera petición fue rechazada por saldo insuficiente, cuando se reintenta con la misma clave, entonces se devuelve el mismo rechazo sin volver a evaluar.
3. ❌ **Doble clic.** Dado que `ana` hace doble clic en "Confirmar", cuando llegan dos peticiones con la misma clave, entonces hay un solo movimiento. Si la segunda llega mientras la primera sigue en proceso, recibe 409.
4. ❌ **Misma clave con otro monto.** Dado una clave ya usada para USD 50, cuando llega con USD 500, entonces se rechaza.
5. ❌ **Clave de otro usuario.** Dado que `bruno` envía una clave que usó `ana`, cuando llega a la API, entonces se trata como una clave nueva de `bruno` y nunca devuelve el resultado de `ana`.
6. ❌ **Carrera de saldo.** Dado que la corriente de `carla` tiene USD 100, cuando llegan 10 transferencias de USD 20 en paralelo, con claves distintas, entonces pasan exactamente 5 y el saldo queda en USD 0, nunca negativo.
7. ❌ **Carrera contra el límite diario.** Dado que `ana` tiene saldo de sobra, cuando llegan en paralelo, desde sus dos cuentas, transferencias que juntas superan USD 10.000, entonces solo pasan las que caben en el límite.
8. ❌ **Carrera contra el umbral.** Dado varias transferencias de USD 600 sin reautenticación que llegan en paralelo, cuando se evalúan, entonces como máximo una pasa sin reautenticación.

---

## Operación y preparación de la clase

### US-21: Preparar y repetir la demostración

**Prioridad:** Imprescindible · **Cubre:** RF-01, RF-02, RNF-10, RNF-11, RNF-12, RNF-13, RS-56, RS-57, RS-63

Como instructor, quiero levantar todo con un comando y volver al estado inicial cuando quiera, para que la demostración salga igual en cada ensayo y en clase, aunque no haya internet.

1. Dado un repositorio recién clonado con las dependencias restauradas, cuando ejecuto el script en macOS, Windows o Linux, entonces arrancan los proyectos en sus puertos fijos, publicados solo en `127.0.0.1`. `up` no usa Docker.
2. Dado que hice transferencias durante un ensayo, cuando vuelvo al estado inicial, entonces `ana`, `bruno` y `carla` tienen los saldos de referencia.
3. Dado que la máquina no tiene internet, cuando uso la app, entonces todo funciona: no hay CDN, fuentes externas ni servicios en la nube.
4. ❌ **Configuración incoherente.** Dado un límite diario menor que el umbral de reautenticación, o saldos que no alcanzan para la demostración de USD 2.000, cuando la app arranca, entonces se niega a iniciar y lo explica en el log del operador.
5. ❌ **Correo que sale.** Ya no aplica (2026-12-07): ningún componente envía correo, así que no hay un mensaje que pueda salir de la máquina.
6. ❌ **Usuarios de laboratorio fuera del laboratorio.** Dado un entorno distinto de Development, cuando la app arranca, entonces el *seed* no crea usuarios.
7. ❌ **Traza de un error.** Dado el entorno en Development, como en la demostración, cuando una petición provoca una excepción, entonces la respuesta es una página de error genérica con el id de correlación, sin la traza; la traza queda en el log del operador.
8. ❌ **Páginas sin requisito.** Dado una página o un endpoint de una plantilla que ningún requisito pide (RS-63), cuando se abre, entonces responde 404 y ninguna página lo enlaza.

### US-22: Proteger las claves y rotarlas

**Prioridad:** Imprescindible (puntos 1 a 3, 6 y 10 a 13); Si da el tiempo (el resto) · **Cubre:** RS-03, RS-07, RS-35, RS-36, RS-37, RS-47

Como operador, quiero que la semilla TOTP y el hash de las contraseñas dependan de claves que no están en la base de datos, y poder rotarlas, para que robar la base no baste.

1. Dado la base de datos del servidor de identidad, cuando se abre con un visor de SQLite, entonces la semilla TOTP de `ana` está cifrada y su hash de contraseña también.
2. ❌ **Base robada sin el pepper.** Dado una copia de la base sin el archivo `.key` del pepper, cuando se intenta un ataque de diccionario, entonces no hay un hash PBKDF2 sobre el que probar contraseñas.
3. ❌ **Hash copiado a otra fila.** Dado que se copia el hash cifrado de `ana` a la fila de `bruno`, cuando alguien intenta entrar como `bruno` con la contraseña de `ana`, entonces se rechaza, porque el dato asociado es el id del usuario.
4. Dado que roto la clave maestra, cuando reviso la base, entonces ninguna semilla cambió: solo se volvió a cifrar la clave de datos.
5. Dado que roto el pepper, cuando `ana` inicia sesión, entonces entra, y su hash quedó cifrado con la versión nueva.
6. ❌ **Falta el archivo de la clave.** Dado que falta el archivo `.key` de la clave maestra o del pepper, cuando la app arranca, entonces no inicia y **no genera una clave nueva**; el usuario no ve detalles y el log del operador dice qué archivo falta, sin el material.
7. ❌ **Rotación interrumpida.** Dado una rotación que se cortó a la mitad, cuando se vuelve a ejecutar el comando, entonces termina sin perder datos y la versión anterior no se retira mientras quede algo cifrado con ella.
8. ❌ **Versión desconocida.** Dado un hash marcado con una versión de clave que no existe, cuando se valida una contraseña, entonces se rechaza sin mostrar detalles del error.
9. ❌ **Falta una versión.** Dado que existe el archivo pero no tiene una versión de clave que la base usa, cuando la app arranca, entonces no inicia y el log del operador dice qué versión falta.
10. ❌ **Semilla copiada a otra fila.** Dado que se copia la semilla cifrada de un usuario a la fila de `ana`, cuando se calcula un código con la semilla del primero, entonces no sirve para `ana`, porque el dato asociado es el id del usuario.
11. ❌ **Permisos abiertos** (macOS y Linux). Dado un `.key` con permisos más abiertos que `600`, cuando la app arranca, entonces no inicia y el log del operador dice qué archivo y qué permisos. En Windows esta prueba no corre: es la limitación de RS-35.
12. ❌ **Sobrescribir una clave.** Dado que ya existe un `.key`, cuando se ejecuta el comando que genera las claves, entonces se niega y no cambia el archivo. Cuando crea uno nuevo, lo crea con `600` (en macOS y Linux).
13. ❌ **Clave en Git.** Dado el repositorio, cuando se pregunta a Git si un archivo `.key` está ignorado (`git check-ignore`), entonces lo está.

### US-23: Registrar sin filtrar secretos

**Prioridad:** Imprescindible (puntos 1 y 3 a 6); Si da el tiempo (punto 2) · **Cubre:** RS-38, RS-39, RS-40, RS-41, RS-46, RS-51

Como operador, quiero una auditoría útil y logs sin secretos, para investigar un incidente sin crear uno nuevo.

1. Dado un cambio de credenciales, un inicio de sesión (correcto, con el método, o fallido), un bloqueo, una reautenticación (con la acción), una transferencia aceptada (indicando si hubo reautenticación) o rechazada (incluido un intento sobre una cuenta ajena), o un cierre de sesión (con la causa), cuando ocurre, entonces queda en la auditoría con la fecha UTC, el usuario, el tipo, el resultado, la IP, el User-Agent y el id de correlación (auditoría mínima, RS-38).
2. Dado el resto de los eventos (uso de un código de recuperación, registro, confirmación del correo, activación de la cuenta, comando del instructor, reintentos con la misma clave de idempotencia, rotaciones de claves y arranques fallidos), cuando ocurren, entonces también quedan en la auditoría (catálogo completo, RS-51).
3. ❌ **Editar la auditoría.** Dado una petición directa para editar o borrar un evento, cuando llega, entonces no existe esa operación.
4. ❌ **Secretos en los logs.** Dado la prueba de integración que recorre los flujos principales, cuando revisa todo lo que se escribió en el log, entonces no encuentra ninguno de los secretos de prueba conocidos (por ejemplo, la contraseña y la semilla de `ana`, códigos TOTP, tokens o enlaces de restablecimiento), y si encuentra uno, la prueba falla.
5. ❌ **Inyección en el log.** Dado un User-Agent con saltos de línea y texto que imita una línea del log, cuando se registra, entonces queda como un solo parámetro y no crea líneas falsas.
6. ❌ **Usuario desconocido.** Dado un intento de inicio de sesión con un texto que no es un usuario registrado, cuando se registra, entonces aparece "usuario desconocido".
