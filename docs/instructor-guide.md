# Guía del instructor

Consulta para el día de la clase. La instalación completa, los usuarios y las etiquetas están en el [README](../README.md). Aquí solo está lo que se hace en el aula.

## Antes de entrar

En la Mac de la clase: .NET 10 (`dotnet --version` dentro del repositorio muestra 10.0.x), `dotnet dev-certs https --trust` ya aceptado, y el repositorio en la entrega (`main` después del merge, o `v1.0.0` cuando la etiqueta exista). Docker no hace falta para la demostración: `up` no lo usa. Hace falta solo si durante la clase se hace un commit (el hook corre Gitleaks) o un Semgrep.

Una vez por máquina, si `~/.cryptolab/keys` no existe:

```sh
dotnet run --project tools/CryptoLab.Tool -- keys init
```

Perfil de Chrome dedicado para el aula, o una ventana de incógnito. Un gestor de contraseñas instalado en el perfil de todos los días intercepta la ceremonia de la passkey y el diálogo deja de ser el del sistema.

## Comandos

Desde la raíz, con el laboratorio detenido:

```sh
dotnet run --project tools/CryptoLab.Tool -- reset   # borra data/; no borra las claves ni el llavero
dotnet run --project tools/CryptoLab.Tool -- up      # Ctrl+C detiene los cuatro procesos
```

Abre el banco en https://localhost:7102. Identidad https://localhost:7101, API https://localhost:7103, ataque https://localhost:7199 y http://127.0.0.1:7198.

Reiniciar el servidor de identidad (Ctrl+C y otra vez `up`, o que ese proceso muera) cierra las sesiones y deja de valer cualquier token ya emitido: las claves de firma y el almacén de sesión están en memoria y no quedan en disco. Quien estaba dentro tiene que entrar otra vez. No hay enlaces de correo que invalidar: ningún componente envía correo.

`reset` no borra las passkeys del llavero. Si el navegador ofrece una passkey de un ensayo anterior y el servidor la rechaza, bórrala (más abajo) y vuelve a registrarla.

## Recorrido por etapas

Para mostrar cómo se armó el repositorio, sin mover la rama de trabajo:

```sh
git switch --detach stage-00-initial
```

Sustituye la etiqueta. Detén `up` antes: el código en disco deja de ser el que está corriendo. Para volver a la rama en la que estabas, `git switch -`. No hagas commit en HEAD desprendido.

| Orden | Etiqueta | Qué se muestra |
|---|---|---|
| 1 | `stage-00-initial` | El plan, el ADR y `global.json`. No hay aplicación. |
| 2 | `stage-01-requirements` | Requisitos e historias. |
| 3 | `stage-02-design` | Threat model, contratos y plan de tareas. Sin CI. |
| 4 | `stage-03-agent-setup` | Instrucciones de los agentes y el hook. |
| 5 | `stage-04-scaffolding` | La solución y la herramienta. Aún no está el banco. |
| 6 | `stage-05-implementation` | La aplicación, hasta el ensayo de la demostración. |
| 7 | `stage-06-testing` | El plan de pruebas, encima de esa aplicación. |
| 8 | `stage-07-security` | Las correcciones de la revisión (rutas publicadas, CSRF, reautenticación ligada). |
| 9 | `v1.0.0` | La clase: lo anterior, sin buzón, con la navegación de la cuenta corregida. |

De `stage-04-scaffolding` a `stage-07-security`, `up` todavía levanta el buzón y pide Docker. No hace falta arrancarlo para enseñar el diff. La demostración en vivo del banco se hace en la entrega, no en `stage-07-security`.

`v1.0.0` la pone el instructor al aceptar la entrega. Hasta ese momento el mismo contenido es `main` y `git switch --detach v1.0.0` no encuentra la etiqueta.

## Ataques

La portada está en https://localhost:7199 (mismo sitio que el banco: otro puerto, otro origen) y en http://127.0.0.1:7198 (otro sitio). La franja dice «SITIO ATACANTE». Entra antes como `ana` en https://localhost:7102, en la misma ventana: la ventana normal y la de incógnito no comparten cookies, y un ataque abierto en el otro perfil no ve la sesión.

### CSRF

Página `csrf.html`. El botón «Reclamar mi premio» envía, en un iframe oculto, un POST de USD 50 desde la corriente de Ana hacia la corriente de Bruno (`7350192846`), sin el token antiforgery.

- Desde https://localhost:7199 el navegador sí manda la cookie de sesión. La web responde **400** y en el banco no hay cargo. En DevTools → Red, la petición a `/transfers` lleva la cookie y ese 400.
- Desde http://127.0.0.1:7198 la cookie no viaja (`SameSite=Lax`, otro sitio). La web no transfiere: pide iniciar sesión. En el banco tampoco hay cargo.

### Clickjacking

Prepara antes, en el banco, una transferencia por debajo de USD 1.000 y deja abierta la confirmación: con ese monto basta un clic en «Confirmar». Luego abre `clickjacking.html`.

Hay dos paneles con el mismo señuelo («¡Juega y gana!»), la barra de opacidad del iframe en 0 y la casilla «Mostrar señuelo» marcada.

- Contra el sitio sin protección: el iframe muestra la pantalla simulada. Al subir la opacidad se ve el botón «Confirmar» debajo del señuelo. El clic cae en ese botón.
- Contra CryptoLab: el iframe de https://localhost:7102/transfers/confirm queda en blanco. La web envía `Content-Security-Policy: frame-ancestors 'none'` y `X-Frame-Options: DENY`. La consola del navegador anota el bloqueo. El clic en el señuelo no confirma nada.

Quitar «Mostrar señuelo» deja ver el iframe entero, para explicar el truco después del clic.

La tercera página, `passkey.html`, pide la passkey desde el sitio atacante. No hace falta recorrerla si el tiempo no da: desde 7199 el servidor rechaza el origin; desde 7198 el navegador ni la ofrece.

## Problemas conocidos

**El gestor de contraseñas se mete en la passkey.** En el perfil de Chrome de todos los días, el gestor ofrece o sustituye la ceremonia y Touch ID no aparece como en la demostración. Usa un perfil de Chrome nuevo (sin ese gestor) o una ventana de incógnito. La sesión y las passkeys de ese perfil no están en el otro.

**Después de `reset`, el llavero sigue teniendo la passkey.** El servidor ya no la conoce y el inicio con passkey falla, o el navegador ofrece una credencial que el servidor rechaza. En la Mac, borra las passkeys de prueba de `localhost` en la app Contraseñas (iCloud Keychain): busca `localhost` y elimina las de CryptoLab. Luego regístrala otra vez en el ensayo.

**La ventana normal y la de incógnito no comparten cookies.** Quien entró al banco en una no está dentro en la otra. El CSRF y el clickjacking hay que abrirlos en la misma ventana en la que Ana tiene la sesión. Un perfil dedicado y una ventana de incógnito tampoco comparten nada entre sí.
