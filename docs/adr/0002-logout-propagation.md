# ADR 0002: Propagación del cierre de sesión del servidor de identidad a la web

- **Estado:** Aceptado el 2026-11-30
- **Fecha:** 2026-11-30
- **Decide:** el instructor (David)
- **Relacionado:** [ADR 0001](0001-web-and-api-architecture.md), [POC 0001](../poc/0001-passkeys-openiddict.md) (comprobación 4), [requisitos](../requirements.md) RS-19, RS-22, RS-23 y RS-24, [bitácora de decisiones](../decision-log.md)

## Contexto

Con la arquitectura del ADR 0001 hay dos sesiones por usuario y dispositivo:

- **La del servidor de identidad:** cookie de ASP.NET Core Identity. Revisa el sello de seguridad en cada petición (RS-22), así que cae de inmediato cuando se revoca.
- **La de la web (BFF):** cookie con un ticket que guarda los tokens del servidor de identidad (RS-19).

Cuando el servidor de identidad revoca sesiones (eliminar una passkey, cambiar la contraseña, "cerrar las demás sesiones", restablecer la contraseña o el comando del instructor), la web tiene que enterarse. Los requisitos dejaron dos caminos:

- **RS-23, versión simple (Imprescindible):** se revocan los refresh tokens de las sesiones afectadas, y la web cierra la suya cuando falla la renovación del access token.
- **RS-24, OpenID Connect Back-Channel Logout 1.0 (Si da el tiempo):** el servidor de identidad envía a la web un logout token firmado, con `sub` y `sid`, y la web borra esos tickets de inmediato.

La POC 0001 (comprobación 4) verificó:

1. **OpenIddict 7.10.0 no emite logout tokens.** En su código no aparecen `logout_token`, `backchannel_logout` ni el claim `sid`, y la documentación no lo menciona.
   - El issue [openiddict/openiddict-core#2175](https://github.com/openiddict/openiddict-core/issues/2175) lo planea para la versión 8.0, que exige modelos nuevos de sesión.
   - `8.0.0-preview.7` y la rama `dev` (2026-11-29) ya tienen sesiones y `sid`, pero todavía no el logout token.
2. **El handler OIDC de Microsoft tampoco recibe logout tokens.** Solo tiene `RemoteSignOutPath`, que es Front-Channel Logout (`dotnet/aspnetcore`, `release/10.0`, `OpenIdConnectHandler.cs`).
3. **La versión simple funciona:**
   - Con el access token de 20 s de la POC, la web cerró su sesión unos 12 s después de revocar.
   - El servidor de identidad respondió `400 invalid_grant` a la renovación.
   - La web borró su cookie.
   - Prueba: `check4-revocation.spec.ts`.

## Criterios de decisión

Los del ADR 0001, en particular:

- **Patrón reconocido.** No inventar protocolo propio cuando hay uno estándar.
- **Código visible.** Lo que se enseña debe estar en el repositorio.
- **Revocación de sesión.** Cerrar sesión o eliminar una passkey debe invalidar la sesión.
- **Esfuerzo.**

## Opciones consideradas

### 1. Versión simple: revocar refresh tokens (RS-23)

Al revocar, el servidor de identidad revoca los refresh tokens de las sesiones afectadas (`IOpenIddictTokenManager`). Cuando el access token de la web vence, la renovación falla y la web cierra su sesión y borra su cookie.

- **A favor:**
  - Ya está probada en la POC.
  - Solo usa OAuth 2.0 estándar: refresh tokens revocables y `invalid_grant`.
  - Es poco código, basado en el `CookieOidcRefresher` del ejemplo oficial de Microsoft.
  - No agrega un límite de confianza nuevo.
- **En contra:** hay un retraso máximo igual a la vida del access token menos el margen de renovación. En el perfil de demostración el access token dura 1 minuto (RS-20).

### 2. Back-Channel Logout propio sobre OpenIddict 7.10.0 (RS-24)

Pasos:

1. Un `sid` estable en la cookie de Identity y en el ID token.
2. Una tabla de sesiones y clientes en el servidor de identidad.
3. La emisión del logout token firmado (Back-Channel Logout 1.0, §2.4) al `backchannel_logout_uri` de la web, con reintentos.
4. Un endpoint en la web que lo valide (§2.6) y borre los tickets del `SessionStore`.

- **A favor:** la propagación es inmediata, y es el estándar de OpenID Connect.
- **En contra:**
  - Es código de protocolo propio: el logout token, su validación y el registro de sesiones. OpenIddict 8.0 lo va a traer de serie.
  - La POC lo estimó en 1 a 2 días, más pruebas.
  - Agrega un límite de confianza nuevo: servidor de identidad → web.

### 3. Esperar a OpenIddict 8.0

- **A favor:** Back-Channel Logout con soporte del producto.
- **En contra:**
  - Hoy es una versión *preview*, sin la función y sin fecha de versión estable.
  - Obligaría a migrar de la 7.x a la 8.0 durante la construcción.

## Decisión

Se propone la **opción 1, la versión simple (RS-23)**.

- RS-24 pasa a **Solo documentado**. Back-Channel Logout se explica en la teoría como el mecanismo que haría la propagación inmediata, con el límite de confianza que agregaría.
- El ticket del `SessionStore` guarda igual el usuario y un identificador de sesión (RS-19), para que una migración futura sea directa.
- Si OpenIddict 8.0 sale estable con Back-Channel Logout antes de la implementación, este ADR se revisa.

## Consecuencias

- En la web, la sesión cae con un retraso de hasta la vida del access token menos el margen de renovación. En el servidor de identidad cae de inmediato (RS-22). La demostración "Eliminar una passkey con dos sesiones abiertas" lo muestra con el access token de 1 minuto.
- La web renueva el access token con un `CookieOidcRefresher` basado en el ejemplo de Microsoft (`dotnet/blazor-samples`, `10.0/BlazorWebAppOidcBffServer`), con tres ajustes:
  - el margen de renovación es configurable, menor que la vida del access token (el ejemplo usa 5 minutos);
  - si la renovación falla, la web borra su cookie con `SignOutAsync`, no solo `RejectPrincipal`, que deja la cookie en el navegador;
  - se registra el motivo del fallo, nunca el token (RS-39).
- Los refresh tokens se revocan en todos los eventos de RS-22.
- El threat model no suma el límite servidor de identidad → web por ahora. Queda como mejora documentada.
- El ADR 0001 no cambia: su comparación ya decía "refresh tokens revocables".

## Referencias

- OpenID Connect Back-Channel Logout 1.0
- RFC 6749 §5.2 (`invalid_grant`) y RFC 7009 (revocación de tokens)
- POC 0001, comprobación 4: `docs/poc/0001-passkeys-openiddict.md`
- openiddict/openiddict-core#2175, "Consider supporting backchannel logout"
- Microsoft Learn: Secure an ASP.NET Core Blazor Web App with OpenID Connect (OIDC), y el ejemplo `dotnet/blazor-samples` `10.0/BlazorWebAppOidcBffServer`
