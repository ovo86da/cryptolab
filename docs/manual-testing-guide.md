# Guía de prueba manual

Recorrido para usar CryptoLab por primera vez y comprobar a mano sus controles de seguridad. CryptoLab es un banco ficticio: las personas, las cuentas y el dinero son inventados. No hace falta conocer el código.

- **Tiempo:** unos 45 minutos completo. Para una primera idea bastan las secciones 1 a 3.
- **Orden:** sigue las secciones en orden. Algunas usan lo que dejó la anterior, como la passkey de la sección 2.
- **Si algo no coincide** con "Deberías ver", mira primero [Problemas frecuentes](#problemas-frecuentes).

| Sección | Qué pruebas |
|---|---|
| [1](#1-entrar-con-contraseña-y-código) | Entrar con contraseña y código |
| [2](#2-registrar-una-passkey-y-entrar-con-ella) | Registrar una passkey y entrar con ella |
| [3](#3-transferir-dinero) | Transferencias, reautenticación y límites |
| [4](#4-gestionar-la-cuenta) | Contraseña y códigos de recuperación |
| [5](#5-atacar-el-banco) | CSRF, clickjacking, phishing de passkeys y acceso a una cuenta ajena |
| [6](#6-cerrar-sesiones-a-distancia) | Revocar las demás sesiones |
| [7](#7-activar-el-código-desde-cero) | Activar la app autenticadora desde cero |
| [8](#8-bloqueo-por-intentos-fallidos) | Bloqueo por intentos fallidos |
| [9](#9-mirar-por-dentro-opcional) | Los logs y la base de datos (opcional) |

## Antes de empezar

### Qué necesitas

- El laboratorio instalado como indica el [README](../README.md): .NET 10 y el certificado de desarrollo aceptado. Docker y Node.js no hacen falta para esta guía.
- **Chrome**, con un perfil nuevo y sin extensiones. Un gestor de contraseñas puede interponerse al crear la passkey.
- **Una app autenticadora** que genere códigos de 6 dígitos (TOTP): Contraseñas en la Mac o cualquiera de tu teléfono.
- **Algo que guarde passkeys**: Touch ID, Windows Hello, un teléfono o una llave de seguridad con PIN.

La guía dice "Touch ID" porque el laboratorio se preparó en una Mac. En otro equipo, usa su equivalente; Windows y Linux no están verificados.

**Si no tienes dónde guardar passkeys**, Chrome puede simularlo: abre DevTools → menú ⋮ → *More tools* → *WebAuthn*, activa el entorno virtual y agrega un autenticador `ctap2`, `internal`, con *resident keys* y *user verification*. Trabaja siempre en esa pestaña y no cierres DevTools: la passkey simulada se pierde.

### Usuarios

| Usuario | Correo | Contraseña | Clave TOTP | Cuenta corriente | Saldo inicial |
|---|---|---|---|---|---|
| Ana | `ana@cryptolab.test` | `Ana-Laboratorio-1` | `AAAAAAAABBBBBBBBCCCCCCCCDDDDDDDD` | `4819203746` | USD 15.000 |
| Bruno | `bruno@cryptolab.test` | `Bruno-Laboratorio-1` | `BBBBBBBBCCCCCCCCDDDDDDDDEEEEEEEE` | `7350192846` | USD 800 |
| Dora | `dora@cryptolab.test` | `Dora-Laboratorio-1` | La activas en la sección 7 | `6284019375` | USD 1.000 |

Agrega **Ana** y **Bruno** a tu app autenticadora: elige introducir la clave a mano, por tiempo, y pega su clave TOTP. Estas credenciales son públicas a propósito y solo existen en el laboratorio. El README lista también a Carla, que aquí no se usa.

> **Cada código sirve una sola vez.** Si acabas de usar uno y te piden otro, espera a que la app muestre el siguiente (hasta 30 segundos). Repetirlo da error: es una protección, no un fallo.

### Claves del laboratorio

El laboratorio usa tres archivos secretos, que se crean con `keys init` en el paso siguiente:

| Clave | Para qué se usa aquí | En producción, dónde vive | En producción, ¿la cifras tú? |
|---|---|---|---|
| `master.key` | Cifra la clave de datos, que a su vez cifra las semillas TOTP | KMS o HSM. Es el caso típico: se crea ahí y nunca sale; la app le pide descifrar la clave de datos | No |
| Clave de datos (no es un archivo) | Cifra las semillas TOTP. Se guarda en la base de datos, cifrada con `master.key` | En tu base de datos, cifrada por la clave maestra | Sí, pidiéndoselo al KMS |
| `pepper.key` | Cifra los hashes de las contraseñas | KMS o HSM: se crea ahí y no sale. También sirve un gestor de secretos, pero entonces la clave llega a la memoria de la app | No |
| `web-client.secret` | Es la "contraseña" con la que el banco se identifica ante el servidor de identidad | Gestor de secretos (AWS Secrets Manager, Azure Key Vault Secrets, Vault), que lo cifra al guardarlo | No |

En este laboratorio, los tres archivos se guardan sin cifrar en la carpeta `~/.cryptolab/keys` (en Windows, `%USERPROFILE%\.cryptolab\keys`), fuera del repositorio. Tenerlos en archivos es solo para mostrar el patrón. Los permisos y cómo usar otra carpeta están en la sección [Claves del README](../README.md#claves).

### Arrancar

Desde la raíz del repositorio:

```sh
dotnet run --project tools/CryptoLab.Tool -- keys init   # solo la primera vez en esta máquina
dotnet run --project tools/CryptoLab.Tool -- reset       # borra los datos de pruebas anteriores
dotnet run --project tools/CryptoLab.Tool -- up          # arranca todo; Ctrl+C lo detiene
```

Si las claves ya existen, `keys init` se niega y no cambia nada. Deja `up` corriendo y espera las líneas "Now listening".

| Qué es | Dirección |
|---|---|
| **Banco** (empieza aquí) | https://localhost:7102 |
| Servidor de identidad: contraseñas, códigos y passkeys | https://localhost:7101 |
| Página de ataque, mismo sitio que el banco | https://localhost:7199 |
| Página de ataque, otro sitio | http://127.0.0.1:7198 |

Una franja arriba de cada página indica dónde estás: "Banco · 7102" o "Servidor de identidad · 7101".

## 1. Entrar con contraseña y código

| # | Qué haces | Deberías ver |
|---|---|---|
| 1.1 | Abre https://localhost:7102 | La portada, con "Iniciar sesión" y "Crear cuenta" |
| 1.2 | Pulsa "Iniciar sesión" | Pasas al servidor de identidad: la franja cambia de color |
| 1.3 | Escribe el correo y la contraseña de Ana y pulsa "Entrar" | Te pide el código de la app autenticadora. Todavía no hay sesión |
| 1.4 | Escribe el código | Vuelves al banco, con las cuentas de Ana y el menú Mis cuentas, Transferir, Movimientos y Seguridad |

**Qué demuestra:** la contraseña sola no basta. Además, el banco nunca la ve: solo la recibe el servidor de identidad.

## 2. Registrar una passkey y entrar con ella

| # | Qué haces | Deberías ver |
|---|---|---|
| 2.1 | Seguridad → Passkeys | "No hay passkeys" y el botón "Reautenticarme para agregar una passkey" |
| 2.2 | Pulsa ese botón. Escribe la contraseña y un código **nuevo** de la app; deja vacío el código de recuperación | Vuelves a Passkeys, ahora con el botón "Agregar passkey". Tienes 2 minutos para usarlo |
| 2.3 | "Agregar passkey" y acepta con Touch ID | Te pide un nombre |
| 2.4 | Escribe un nombre, por ejemplo "Mi equipo", y pulsa "Continuar" | La passkey aparece en la lista, con su fecha |
| 2.5 | "Volver al banco" y "Cerrar sesión" | La portada, sin menú |
| 2.6 | "Iniciar sesión" → "Entrar con passkey" | Solo Touch ID, sin contraseña ni código. Entras al banco |

**Qué demuestra:** agregar una credencial exige confirmar tu identidad en ese momento. Quien encuentre tu sesión abierta no puede registrar su propia passkey.

## 3. Transferir dinero

Con la sesión de Ana, anota el saldo de su cuenta corriente. Todas las transferencias son a la cuenta de Bruno: `7350192846`.

| # | Qué haces | Deberías ver |
|---|---|---|
| 3.1 | Transferir → "A un tercero": USD 50 (`50,00`) → "Revisar" | El resumen, con el titular enmascarado: "Br*** T." |
| 3.2 | "Confirmar" | "La transferencia se hizo.", sin pedirte nada más |
| 3.3 | Otra, de USD 2.000 (`2.000,00`) → "Revisar" | Un aviso: supera USD 1.000 y tendrás que confirmar que eres tú |
| 3.4 | "Confirmar" y usa la passkey | Pasas por el servidor de identidad y, al volver, la transferencia termina sola |
| 3.5 | Otra, de USD 999 (`999,00`) → "Confirmar" | También te pide confirmar tu identidad, aunque no llegue a USD 1.000. No lo hagas: vuelve a https://localhost:7102 |
| 3.6 | Otra, de USD 6.000 (`6.000,00`) → "Confirmar" | Se rechaza: el límite es de USD 5.000 por transferencia a un tercero |
| 3.7 | Movimientos → "Historial" de la cuenta corriente | Dos cargos, de USD 50 y USD 2.000. El saldo bajó USD 2.050 |

**Qué demuestra:** en el paso 3.5 cuenta el acumulado de 24 horas hecho sin reautenticación: 50 + 999 pasa de 1.000. Partir un monto grande en varios pequeños no evita el control.

## 4. Gestionar la cuenta

Todo empieza en **Seguridad**, en el banco. Cuando te pida reautenticarte, puedes usar la passkey.

| # | Qué haces | Deberías ver |
|---|---|---|
| 4.1 | Seguridad → Contraseña → reautentícate | El formulario para cambiarla, que antes no aparecía |
| 4.2 | Contraseña actual de Ana y, como nueva, `Corta-123` | Se rechaza: hacen falta al menos 12 caracteres |
| 4.3 | Lo mismo, con `password1234` como nueva | Se rechaza por ser una contraseña común |
| 4.4 | Contraseña actual **equivocada** y una nueva válida | "La contraseña actual no es correcta". Hazlo una sola vez: cuenta para el bloqueo |
| 4.5 | "Volver al banco" → Seguridad → Códigos de recuperación | Te pide reautenticarte **otra vez** |
| 4.6 | Reautentícate y pulsa "Generar códigos de recuperación" | 10 códigos nuevos, que no se vuelven a mostrar |

Si pasan más de 2 minutos entre la reautenticación y el cambio, te la pide de nuevo. No cambies de verdad la contraseña de Ana: la usas en la sección 6.

**Qué demuestra:** cada reautenticación vale para una sola acción. La que hiciste para la contraseña no sirve para los códigos.

## 5. Atacar el banco

Aquí haces de víctima: Ana tiene su sesión abierta y cae en una página maliciosa. Usa pestañas de la **misma ventana**; una de incógnito no comparte la sesión.

**Prepara la pestaña 1:** con Ana, haz una transferencia de USD 50 a Bruno, pulsa "Revisar" y **déjala sin confirmar**.

**Prepara la pestaña 2:** abre DevTools → Red (*Network*) y activa "Conservar registro" (*Preserve log*). Haz ahí los ataques.

### CSRF: una transferencia enviada por otra página

| # | Qué haces | Deberías ver |
|---|---|---|
| 5.1 | Abre https://localhost:7199/csrf.html y pulsa "Reclamar mi premio" | En Red, un POST a `transfers` con respuesta **400**. La cookie de sesión **sí** viajó |
| 5.2 | Repite en http://127.0.0.1:7198/csrf.html | El POST responde **302** hacia el inicio de sesión. La cookie **no** viajó |

**Qué demuestra:** son dos defensas distintas. Otro puerto de `localhost` sigue siendo el mismo *sitio*, así que `SameSite` deja pasar la cookie y lo que frena el ataque es el token antiforgery. Desde otro sitio, actúa `SameSite`.

### Clickjacking: un botón escondido bajo otro

| # | Qué haces | Deberías ver |
|---|---|---|
| 5.3 | Abre https://localhost:7199/clickjacking.html. En "Contra un sitio sin protección", pulsa "¡Juega y gana!" y sube la opacidad | "Transferencia enviada (simulada)": tu clic cayó en un botón "Confirmar" invisible |
| 5.4 | Haz lo mismo en "Contra CryptoLab" | No se confirma nada. Al subir la opacidad, la página del banco no aparece |

**Qué demuestra:** el banco prohíbe que otra página lo muestre dentro de un marco (`frame-ancestors 'none'` y `X-Frame-Options: DENY`). La consola de DevTools muestra el aviso del navegador.

### Phishing de la passkey

| # | Qué haces | Deberías ver |
|---|---|---|
| 5.5 | Abre https://localhost:7199/passkey.html → "Entrar con passkey" | Puede pedirte Touch ID, pero el servidor de identidad rechaza la respuesta: el *origin* no es el suyo |
| 5.6 | Repite en http://127.0.0.1:7198/passkey.html | "El navegador no ofreció la passkey" |

**Qué demuestra:** la passkey está ligada al dominio y la respuesta firmada lleva la dirección de la página que la pidió. Aunque engañen a la persona, la respuesta no sirve en el sitio real.

### Ver la cuenta de otra persona

| # | Qué haces | Deberías ver |
|---|---|---|
| 5.7 | Con la sesión de Ana, abre https://localhost:7102/accounts/22222222-2222-4222-8222-222222222201, la cuenta de Bruno | "No se encontró la cuenta." |
| 5.8 | En la pestaña 1, pulsa "Cancelar" y mira el historial de Ana | El mismo saldo que al terminar la sección 3 y ningún movimiento nuevo |

**Qué demuestra:** el servidor comprueba de quién es la cuenta, y la respuesta no revela que exista.

## 6. Cerrar sesiones a distancia

Necesitas dos sesiones de Ana que no compartan cookies: **A** en la ventana normal y **B** en una de incógnito o en otro navegador.

| # | Qué haces | Deberías ver |
|---|---|---|
| 6.1 | En B, entra como Ana con contraseña y código | Las cuentas de Ana en las dos ventanas |
| 6.2 | En A: Seguridad → Sesiones → "Cerrar las demás sesiones" | "Se cerraron las demás sesiones. Esta sigue abierta." |
| 6.3 | En B, espera entre 1 y 2 minutos y recarga Mis cuentas | B perdió la sesión y te pide iniciarla |
| 6.4 | En A, vuelve al banco y recarga | Sigue funcionando |
| 6.5 | Vuelve a entrar en B. En A: Seguridad → Passkeys → "Eliminar", reautentícate y confirma | La passkey sale de la lista y, tras la misma espera, B vuelve a quedar fuera |

**Qué demuestra:** las sesiones se pueden revocar, y cambiar una credencial cierra las demás. La espera es la vida del token de acceso: 1 minuto en el laboratorio.

## 7. Activar el código desde cero

Dora todavía no tiene app autenticadora.

| # | Qué haces | Deberías ver |
|---|---|---|
| 7.1 | Cierra sesión y entra como Dora con su contraseña | Un QR y la clave en texto. No puedes seguir sin activarla |
| 7.2 | Escanea el QR, o copia la clave en tu app, escribe el código y pulsa "Activar" | 10 códigos de recuperación. "Continuar al banco" está desactivado |
| 7.3 | Marca "Ya guardé mis códigos" y pulsa "Continuar al banco" | Las cuentas de Dora |
| 7.4 | Cierra sesión y vuelve a entrar como Dora, con un código nuevo | Ahora pide el código, no el QR |

**Qué demuestra:** el segundo factor es obligatorio y su clave se muestra solo al activarlo.

## 8. Bloqueo por intentos fallidos

| # | Qué haces | Deberías ver |
|---|---|---|
| 8.1 | Cierra sesión. Intenta entrar como Bruno con una contraseña equivocada, 5 veces | "Cuenta bloqueada" |
| 8.2 | Enseguida, prueba con la contraseña **correcta** | También se rechaza |
| 8.3 | Espera algo más de 1 minuto y entra con la contraseña correcta y el código | Entras con normalidad |

**Qué demuestra:** probar contraseñas en serie no funciona. Si los fallos continúan, el bloqueo crece: 1, 5, 15 y 60 minutos.

## 9. Mirar por dentro (opcional)

**Los logs.** En la terminal de `up` hay líneas con la palabra "Auditoría" que registran los inicios de sesión, las reautenticaciones y las transferencias. No debería aparecer ninguna contraseña, código ni token.

Cada línea empieza con el programa que la escribió, entre corchetes: `[identity]`, `[web]`, `[api]` o `[attack]`. **`[attack]` no significa que el banco haya detectado un ataque**: es el servidor de la página de ataque contando lo que hace él mismo.

El banco no tiene una lista de páginas maliciosas. Rechaza esas peticiones porque no cumplen sus reglas: falta el token antiforgery, no llega la cookie de sesión o el *origin* de la passkey no es el suyo. Por eso las mismas defensas sirven contra una página que nadie conoce.

**La base de datos.** Abre `data/identity.db` con un visor de SQLite, en modo de solo lectura:

| Dónde | Qué verás |
|---|---|
| `AspNetUsers`, columna `PasswordHash` | Empieza por `pep1:`. Es el hash de la contraseña, cifrado además con una clave que no está en la base |
| `AspNetUserTokens`, filas `AuthenticatorKey` | Empiezan por `totp1:`. Es la clave TOTP cifrada |
| `AspNetUserTokens`, filas `RecoveryCodes` | Empiezan por `rc1:`. Son los códigos de recuperación, guardados solo como hash |

**Qué demuestra:** quien robe la base no obtiene con ella contraseñas ni claves TOTP utilizables. Las claves de cifrado están aparte, en `~/.cryptolab/keys`.

## Al terminar

1. Detén `up` con Ctrl+C.
2. Borra de tu equipo las passkeys de `localhost` (en la Mac, en la app Contraseñas) y las entradas de la app autenticadora.
3. Para volver al estado inicial, ejecuta `reset`.

## Problemas frecuentes

| Qué pasa | Qué hacer |
|---|---|
| El código correcto se rechaza | Ya lo usaste: espera al siguiente. Si sigue igual, comprueba que la hora del equipo y la del teléfono sean automáticas |
| La passkey no funciona después de un `reset` | El servidor ya no la conoce, pero tu equipo la conserva. Bórrala y registra otra |
| Tu gestor de contraseñas aparece en lugar de Touch ID | Usa un perfil de Chrome sin extensiones |
| El navegador avisa de que el certificado no es seguro | Ejecuta `dotnet dev-certs https --trust` y reinicia el navegador |
| `up` no arranca porque faltan claves | Ejecuta `keys init` |
| `up` no arranca porque un puerto está en uso | Busca otro `up` abierto o unas pruebas E2E en marcha: usan los mismos puertos |
| Te pide iniciar sesión de repente | La sesión vence tras 15 minutos sin uso. También se pierde al reiniciar `up` |
| Los ataques no encuentran la sesión de Ana | Abriste la página de ataque en otra ventana o perfil. Usa la misma ventana del banco |
| Los saldos no coinciden | Quedan datos de una prueba anterior: detén `up`, ejecuta `reset` y arranca de nuevo |

## Para seguir

- [Sitio para los estudiantes](site/index.html): explica cómo funciona cada control. Se abre con doble clic.
- [Plan de pruebas](test-plan.md): las pruebas automáticas, cómo correrlas y qué caso cubre cada una.
