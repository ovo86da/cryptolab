# Plan de pruebas de CryptoLab

- **Versión:** 1.2 · 7 de diciembre de 2026. Se retira el buzón: US-21 ❌5 y US-11 ❌3 ya no aplican y no hay pruebas que lean correos. Se agregan los E2E de navegación de la cuenta (paso 11).
- **Versión 1.1** · 5 de diciembre de 2026 (S04: inventario con los casos de las historias 1.2). La 1.0 es del paso 9 del recorrido.
- **Alcance:** las pruebas que existen al cerrar las tareas Imprescindibles (T01 a T20, con T18b, T18c y T18d). Las tareas Si da el tiempo (T21 a T26) agregan sus pruebas cuando se hagan.
- **Fuentes:** [historias de usuario 1.2](user-stories.md) (casos ❌), [plan de tareas](implementation-plan.md) (qué tarea cubre cada caso) y las pruebas de `tests/`.

## Qué se prueba con cada herramienta

### xUnit (`tests/CryptoLab.Tests`)

Pruebas unitarias y de integración. Las de integración levantan cada componente en memoria (`WebApplicationFactory`) con su propia base SQLite y sus claves de prueba en una carpeta temporal.

| Carpeta | Qué cubre |
|---|---|
| `Identity/` | Servidor de identidad: TOTP y códigos de recuperación, bloqueo, pepper del hash, passkeys (con un autenticador construido en la prueba, `VirtualAuthenticator.cs`), reautenticación, revocación de sesiones, endpoints y tokens de OpenIddict, auditoría. |
| `Api/` | API: validación del token, cuentas y movimientos, transferencias (validaciones, límites, idempotencia, carreras), step-up por monto y auditoría. |
| `Web/` | Web (BFF): sesión, renovación y cierre, antiforgery, callback del step-up, formato de montos, cabeceras contra el *framing*. El servidor de identidad se simula con `FakeAuthority.cs`. |
| `Hosting/` | Lo común a los tres componentes: validación de la configuración y de las claves al arrancar, página de error genérica, cabeceras, appsettings por componente. |
| `Logs/` | Secretos en los logs de los tres componentes con los niveles de log que se entregan (RS-41). |
| `Seed/`, `Tool/` | Datos iniciales solo en Development; herramienta local: `keys init`, `reset`, `.gitignore` de las claves. `up` no usa Docker. |

### Playwright (`tests/e2e`, TypeScript)

Pruebas de punta a punta en Chromium, que es el único navegador con el autenticador virtual de WebAuthn por CDP (POC 0001). `globalSetup` compila, crea claves en una carpeta temporal y levanta la página de ataque; cada prueba arranca su propio servidor de identidad, API y web con bases nuevas (RNF-06). Los puertos son fijos, así que corren de a una.

| Archivo | Qué cubre |
|---|---|
| `demo.spec.ts` | El ensayo de la demostración en clase, en el orden en que se muestra. |
| `attack-page.spec.ts` | La página de ataque (T19): CSRF, clickjacking y passkey pedida desde otro origen. |
| `passkeys.spec.ts` | Lo que decide el navegador: UV en 0 y RP ID imposible en una IP. |
| `transfers.spec.ts` | Reautenticarse con otra cuenta y el doble clic en "Confirmar". |
| `identity-forms.spec.ts` | Los formularios del servidor de identidad desde el navegador (antiforgery duplicado, RS-53). |
| `account-navigation.spec.ts` | "Continuar al banco" tras activar el TOTP, y los enlaces de contraseña y códigos en Seguridad (paso 11). |

## Cómo se corre

Todo en local. Las claves de prueba las crea cada suite en una carpeta temporal; no hace falta `keys init` para las pruebas.

```sh
dotnet run --project tools/CryptoLab.Tool -- reset        # vuelve al estado inicial
dotnet build                                              # compila la solución
dotnet test                                               # xUnit: unitarias e integración
dotnet test --filter "FullyQualifiedName~PasskeyTests"    # una clase
(cd tests/e2e && npx playwright test)                     # E2E
(cd tests/e2e && npx playwright test demo.spec.ts)        # solo el ensayo de la demostración
(cd tests/e2e && npx playwright show-report)              # informe HTML de la última corrida
```

`GitIgnoreTests` ejecuta `git`, así que necesita el repositorio clonado. La prueba de permisos de los `.key` (US-22 ❌11) no corre en Windows: es la limitación de RS-35.

## Ensayo de la demostración

`npx playwright test demo.spec.ts` es el ensayo automático de la clase: recorre en orden el inicio con contraseña y TOTP, el registro de la passkey, UV en 0, el replay de la passkey y del TOTP, la activación de `dora`, las transferencias (USD 50, USD 2.000 con passkey, cambio de destino, USD 999 partidos, límites, saldo insuficiente, cuenta ajena, carrera de 10 transferencias, idempotencia), la eliminación de una passkey con dos sesiones, el limitador de consultas, el cierre de sesión y la base de datos. Si el ensayo pasa, la demostración sale igual en clase; antes de la clase se corre después de `reset`.

## Pruebas manuales

No se automatizan porque dependen del hardware o de un navegador que Playwright no controla con el autenticador virtual. Se hacen a mano antes de la clase, con la app levantada con `up`:

1. **Touch ID real.** Registrar una passkey de `ana` con Touch ID en Chrome y en Safari, cerrar sesión y entrar con ella sin TOTP. Confirma que el autenticador de la plataforma hace lo mismo que el virtual de las E2E.
2. **Safari desde `127.0.0.1`.** Abrir la página de ataque en `http://127.0.0.1:7198` (`127.0.0.1` es un contexto seguro para WebAuthn aunque sea `http`) en Safari y comprobar que no ofrece la passkey de `localhost` (US-02 ❌6; la E2E lo prueba en Chromium).
3. **Mostrar la base.** Abrir `identity.db` con un visor de SQLite y mostrar que la semilla TOTP y el hash de `ana` están cifrados y que los códigos de recuperación están con hash (US-22 punto 1, US-24 punto 4). La E2E `mostrar la base de datos…` hace la misma consulta; en clase se muestra en vivo.

## Inventario de casos ❌

Estados: **Cubierto** (hay una prueba automática que lo comprueba), **Manual** (solo se comprueba a mano), **Si da el tiempo** (pendiente de T21 a T26), **Sin prueba** (Imprescindible y sin prueba) y **No aplica** (el caso quedó fuera por un ADR). Los nombres de xUnit son métodos de la clase del archivo; los de Playwright son el título de `test(...)`.

| Caso | Prueba (archivo · nombre) | Estado |
|---|---|---|
| US-01 ❌3 | `Identity/TotpAndRecoveryTests.cs` · `PasswordSignIn_WithoutTotp_DoesNotOpenASession`, `PasswordSignIn_WithRememberMachineCookie_StillRequiresTotp`; E2E `demo.spec.ts` · "ana entra con contraseña y TOTP; la contraseña sola no basta" | Cubierto |
| US-01 ❌4 | `Identity/TotpAndRecoveryTests.cs` · `TotpSignIn_ReusesTheSameCode_AndRejectsIt`; E2E `demo.spec.ts` · "reutilizar un código TOTP: se rechaza" | Cubierto |
| US-01 ❌5 | `Identity/TotpAndRecoveryTests.cs` · `TotpSignIn_CodeOutsideTheOneStepWindow_IsRejected` | Cubierto |
| US-01 ❌6 | `Identity/PasswordLockoutTests.cs` · `TotpSignIn_AfterRepeatedFailures_RejectsAValidCodeWhileLocked` | Cubierto |
| US-01 ❌7 | `Identity/AuditTests.cs` · `Login_UnknownUser_LogAndAuditSayUsuarioDesconocido` | Cubierto |
| US-01 ❌8 | `Identity/AuditTests.cs` · `Login_WrongPasswordAndTotp_LogOmitsTheSecrets` | Cubierto |
| US-01 ❌9 | `Identity/PasswordLockoutTests.cs` · `PasswordSignIn_AfterRepeatedFailures_RejectsTheCorrectPasswordUntilTheLockoutGrows` | Cubierto |
| US-01 ❌10 | `Identity/TotpAndRecoveryTests.cs` · `TotpSignIn_AbsoluteReturnUrl_StaysOnThisHost`; en la web, `Web/WebBffTests.cs` · `Login_ReturnUrlWithBackslash_StaysOnThisHost`, `Login_ReturnUrlWithControlCharacter_StaysOnThisHost` (S02) | Cubierto |
| US-01 ❌11 *(Si)* | `Identity/TotpAndRecoveryTests.cs` · `TotpSignIn_TwoParallelRequestsWithTheSameCode_AcceptsOnlyOne` | Cubierto |
| US-02 ❌3 | `Identity/PasskeyTests.cs` · `AddPasskey_WithoutUserVerification_IsRejected`, `PasskeySignIn_WithoutUserVerification_IsRejected`; E2E `passkeys.spec.ts` · "el navegador bloquea la passkey si el autenticador no verificó al usuario"; `demo.spec.ts` · "respuesta con UV = 0: el navegador bloquea la ceremonia" | Cubierto |
| US-02 ❌4 | `Identity/PasskeyTests.cs` · `PasskeySignIn_WhenTheAssertionWasAlreadyUsed_IsRejected`, `PasskeySignIn_WithoutTheStateCookie_IsRejected`; E2E `demo.spec.ts` · "reenviar una respuesta de passkey: se rechaza porque el challenge ya se consumió" | Cubierto |
| US-02 ❌5 | `Identity/PasskeyTests.cs` · `PasskeySignIn_WithForeignOriginAndMatchingHeader_IsRejected`; E2E `attack-page.spec.ts` · "passkey pedida desde la página de ataque: origin rechazado en 7199, no ofrecida en 7198" | Cubierto |
| US-02 ❌6 | E2E `passkeys.spec.ts` · "el navegador no ofrece la passkey de localhost en una página servida por una IP"; `attack-page.spec.ts` · "passkey pedida desde la página de ataque…". En Safari, prueba manual 2 | Cubierto |
| US-02 ❌7 | `Identity/PasskeyTests.cs` · `PasskeySignIn_WithTamperedSignature_IsRejected` | Cubierto |
| US-02 ❌8 | `Identity/PasskeyTests.cs` · `PasskeySignIn_WithReplayedAssertionAndStateCookie_IsRejected`, `PasskeySignIn_WithReplayedAssertionWhileTheStateCookieIsStillValid_IsRejected`, `PasskeyStateCookie_WhenTheClockAdvances_IsNotRenewedAndTheAssertionIsRejected`, `PasskeySignIn_WithConcurrentReplaysOfTheStateCookie_SucceedsOnce` | Cubierto |
| US-03 ❌5 | `Identity/ReauthenticationTests.cs` · `AddPasskey_WithoutReauthentication_IsRejected` | Cubierto |
| US-03 ❌6 | `Identity/ReauthenticationTests.cs` · `AddPasskey_WhenReauthenticationIsTwoMinutesOld_IsRejected` | Cubierto |
| US-03 ❌7 | `Identity/ReauthenticationTests.cs` · `AddPasskey_WithReauthenticationAlreadyUsed_IsRejected`, `Consume_WhenTheGrantIsAlreadyUsed_IsRejected` | Cubierto |
| US-03 ❌8 | `Identity/PasskeyTests.cs` · `AddPasskey_WhenTheUserAlreadyHasTen_IsRejected` | Cubierto |
| US-03 ❌9 | `Identity/PasskeyTests.cs` · `RenamePasskey_WithScriptName_IsEncodedAndOverlongNameIsRejected` | Cubierto |
| US-03 ❌10 *(Si)* | `Identity/ReauthenticationTests.cs` · `Consume_WhenTwoCallsOverlap_ConfirmsOnlyOne` | Cubierto |
| US-04 ❌5 | `Identity/PasskeyTests.cs` · `DeletePasskey_WhenTheCredentialBelongsToAnotherUser_LeavesItInPlace` | Cubierto |
| US-04 ❌6 | `Identity/ReauthenticationTests.cs` · `DeletePasskey_WithoutReauthentication_IsRejected` | Cubierto |
| US-04 ❌7 | `Identity/SessionRevocationTests.cs` · `DeletePasskey_OtherSession_IsRejectedOnTheNextRequest`; E2E `demo.spec.ts` · "eliminar una passkey con dos sesiones abiertas" | Cubierto |
| US-05 ❌5 | `Identity/ReauthenticationTests.cs` · `Reauthenticate_WithTotpAndWithoutPassword_IsRejected` | Cubierto |
| US-05 ❌6 | `Identity/ReauthenticationTests.cs` · `Reauthenticate_WithTheTotpJustUsedToSignIn_IsRejected` | Cubierto |
| US-05 ❌7 | `Identity/PasswordLockoutTests.cs` · `PromptLogin_PasswordFailures_AddToTheSameLockoutAsSignIn` | Cubierto |
| US-05 ❌8 | `Identity/OpenIddictTokenTests.cs` · `Authorize_PromptLoginOrMaxAgeWithoutFreshSignIn_ShowsLoginAndDoesNotIssueCode`, `Authorize_ReusedMarkFromAnotherChallenge_ShowsLoginAndDoesNotIssueCode` | Cubierto |
| US-05 ❌9 | `Identity/IdentitySessionTests.cs` · `PasskeySignIn_AfterRequestsAndStampChange_KeepsAuthTimeAndUsesHwk` | Cubierto |
| US-05 ❌10 | `Identity/TemplatePagesTests.cs` · `GenerateRecoveryCodes_WithPasskeyGrantInSameSession_IsRejected` (R7), `ChangePassword_WithPasskeyGrantInSameSession_IsRejected`; `Identity/ReauthenticationTests.cs` · `DeletePasskey_WithGrantForAddingAPasskey_IsRejected`; la acción con que se consumió, en `Identity/AuditTests.cs` · `Audit_IdentityEvents_StoreTheRequiredFields` (S04) | Cubierto |
| US-05 ❌11 | `Identity/TemplatePagesTests.cs` · `GenerateRecoveryCodes_WithPasskeyGrantFromAnotherSession_IsRejected` (R6), `GenerateRecoveryCodes_WithGrantForTheSameActionFromAnotherSession_IsRejected` (S04) | Cubierto |
| US-05 ❌12 | `Identity/TemplatePagesTests.cs` · `ChangePassword_WithoutAntiforgeryToken_IsRejectedAndChangesNothing`, `GenerateRecoveryCodes_WithoutAntiforgeryToken_IsRejectedAndChangesNothing`, `CloseOtherSessions_WithoutAntiforgeryToken_IsRejectedAndChangesNothing`, `Logout_WithoutAntiforgeryToken_IsRejectedAndKeepsTheSession` (S04) | Cubierto |
| US-24 ❌5 | `Identity/TotpAndRecoveryTests.cs` · `ActivateTotp_WrongCode_DoesNotEnableAndCountsTowardLockout` | Cubierto |
| US-24 ❌6 | `Identity/TotpAndRecoveryTests.cs` · `ActivateTotp_SkippingThePage_DoesNotOpenASession` | Cubierto |
| US-24 ❌7 | `Identity/TotpAndRecoveryTests.cs` · `ActivateTotp_DoesNotPutTheSecretInTheLogTheUrlOrTheCache` | Cubierto |
| US-24 ❌8 | `Identity/TotpAndRecoveryTests.cs` · `ActivateTotp_ShowsRecoveryCodesOnce_AndStoresOnlyTheHash` | Cubierto |
| US-06 ❌3 | — | Si da el tiempo (T23) |
| US-06 ❌4 | — | Si da el tiempo (T23) |
| US-06 ❌5 | `Identity/IdentitySessionTests.cs` · `Disable2fa_DirectRequest_RouteMissingAndTotpStaysEnabled` | Cubierto |
| US-06 ❌6 | — | Si da el tiempo (T23) |
| US-07 ❌5 | — | Si da el tiempo (T22) |
| US-07 ❌6 | — | Si da el tiempo (T22) |
| US-07 ❌7 | — | Si da el tiempo (T22) |
| US-07 ❌8 | `Identity/TemplatePagesTests.cs` · `GenerateRecoveryCodes_WithoutReauthentication_IsRejected` (S01) | Cubierto |
| US-08 ❌2 | `Identity/TemplatePagesTests.cs` · `ChangePassword_WeakNewPassword_IsRejectedWithTheReason`; `Identity/PasswordPolicyTests.cs` · `Validate_WeakPassword_IsRejectedWithTheReason`, `Validate_SixEmojis_IsTooShort`, `UserManager_CreateWithShortPassword_IsRejected`, `Register_WeakPassword_IsRejectedWithTheReasonAndNoAccount` (S04) | Cubierto |
| US-08 ❌3 | `Identity/TemplatePagesTests.cs` · `ChangePassword_WithoutReauthentication_IsRejected` (S01) | Cubierto |
| US-08 ❌4 | `Identity/TemplatePagesTests.cs` · `ChangePassword_WrongCurrentPassword_CountsTowardLockout` (S01) | Cubierto |
| US-09 ❌3 | — | Si da el tiempo (T21) |
| US-09 ❌4 | — | Si da el tiempo (T21) |
| US-09 ❌5 | — | Si da el tiempo (T21) |
| US-09 ❌6 | — | Si da el tiempo (T21) |
| US-10 ❌3 | — | Si da el tiempo (T22) |
| US-10 ❌4 | — | Si da el tiempo (T22) |
| US-10 ❌5 | — | Si da el tiempo (T22) |
| US-10 ❌6 | — | Si da el tiempo (T22) |
| US-11 ❌2 | — | Si da el tiempo (T24) |
| US-11 ❌3 | — | No aplica (2026-12-07: ningún componente envía correo) |
| US-12 ❌4 | `Web/WebBffTests.cs` · `StolenCookie_AfterLogout_IsRejectedEvenIfRevocationFails` | Cubierto |
| US-12 ❌5 | `Identity/OpenIddictTokenTests.cs` · `RefreshToken_AfterRevocation_IsRejected` | Cubierto |
| US-12 ❌6 | `Identity/OpenIddictTokenTests.cs` · `EndSession_UnregisteredPostLogoutRedirectUri_DoesNotRedirectThere` | Cubierto |
| US-13 ❌3 | `Identity/OpenIddictTokenTests.cs` · `RefreshToken_EightHoursAfterAuthTime_IsRejected`; `Web/WebBffTests.cs` · `Refresh_AfterAbsoluteLifetime_DoesNotExtendTheSession`, `Refresh_WhenItSucceeds_KeepsTheOriginalAuthTime` | Cubierto |
| US-14 ❌4 | — (logout token falso: RS-24 es Solo documentado, ADR 0002) | No aplica |
| US-14 ❌5 | `Identity/SessionRevocationTests.cs` · `AddPasskey_OtherSessionAndEveryRefreshToken_AreRejectedImmediately`, `ChangePassword_OtherSession_IsRejectedOnTheNextRequest`; `Web/WebBffTests.cs` · `Refresh_WhenTheRefreshTokenIsRevoked_SignsOutAfterTheAccessTokenMargin` | Cubierto |
| US-15 ❌2 | — | Si da el tiempo (T25) |
| US-15 ❌3 | — | Si da el tiempo (T25) |
| US-16 ❌3 | `Api/AccountsApiTests.cs` · `ListMovements_ForeignAccount_Returns404LikeAMissingOne`; E2E `demo.spec.ts` · "ver el historial de una cuenta ajena responde 404" | Cubierto |
| US-16 ❌4 | `Api/AccountsApiTests.cs` · `MovementUpdateOrDelete_AnyVerb_DoesNotExistAndLeavesTheRow` | Cubierto |
| US-17 ❌2 | `Api/TransfersApiTests.cs` · `CreateTransfer_BetweenOwnAccounts_WithoutBalance_IsInsufficientFunds` | Cubierto |
| US-17 ❌3 | `Api/TransfersApiTests.cs` · `CreateTransfer_ToTheSameAccount_IsRejected` | Cubierto |
| US-18 ❌2 | `Api/TransfersApiTests.cs` · `CreateTransfer_FromSomeoneElsesAccount_ChangesNothing`; E2E `demo.spec.ts` · "transferir desde la cuenta de bruno con la sesión de ana, directo a la API: se rechaza" | Cubierto |
| US-18 ❌3 | `Api/TransfersApiTests.cs` · `CreateTransfer_SkippingTheUi_IsRejected` | Cubierto |
| US-18 ❌4 | `Api/TransfersApiTests.cs` · `CreateTransfer_AmountTheDeserializerRejects_Returns400`, `JsonSerializer_RejectsDecimalAndScientificNotationForInt64`; `Web/WebTransferTests.cs` · `TryParse_RejectsNotationZeroAndTheWrongSeparator` | Cubierto |
| US-18 ❌5 | `Api/TransfersApiTests.cs` · `CreateTransfer_ComparesTheBalanceAsANumber` | Cubierto |
| US-18 ❌6 | `Api/TransfersApiTests.cs` · `CreateTransfer_AboveFiveThousandToAThirdParty_IsRejected` | Cubierto |
| US-18 ❌7 | `Api/TransfersApiTests.cs` · `CreateTransfer_WithoutEnoughBalance_IsRejectedAndReplayed`; E2E `demo.spec.ts` · "USD 1.500 desde bruno: saldo insuficiente" | Cubierto |
| US-18 ❌8 | `Api/TransfersApiTests.cs` · `LookupRecipient_AfterTenPerMinute_StopsAndStaysGeneric`; E2E `demo.spec.ts` · "consultar muchos números de cuenta seguidos: el limitador corta la consulta del titular" | Cubierto |
| US-18 ❌9 *(Si)* | `Web/WebTransferTests.cs` · `Movements_RenderTheDescriptionAsTextAndTheInstantInUtc`; los 140 caracteres en `Api/TransfersApiTests.cs` · `CreateTransfer_SkippingTheUi_IsRejected` | Cubierto |
| US-18 ❌10 | `Api/AccountsApiTests.cs` · `InvalidToken_DoesNotReturnAccounts`, `MissingToken_DoesNotReturnAccounts` | Cubierto |
| US-18 ❌11 | `Web/WebBffTests.cs` · `TransferPost_FromAnotherPortWithoutAntiforgery_IsRejected`; E2E `attack-page.spec.ts` · "CSRF: desde el mismo sitio lo frena el antiforgery; desde otro sitio, SameSite" | Cubierto |
| US-18 ❌12 | `Web/WebTransferTests.cs` · `Confirmation_RefusesToBeFramed`; E2E `attack-page.spec.ts` · "clickjacking: el señuelo confirma en un sitio sin protección y no en CryptoLab" | Cubierto |
| US-18 ❌13 | `Api/TransfersApiTests.cs` · `CreateTransfer_OverTheDailyWindow_RejectsTheThird`, `CreateTransfer_AcrossMidnight_SharesTheSlidingWindow`; E2E `demo.spec.ts` · "USD 6.000 y luego tres de USD 4.000 desde ana: límite por operación y diario" | Cubierto |
| US-19 ❌5 | `Api/StepUpApiTests.cs` · `CreateTransfer_WithoutReauthentication_AsksForStepUpAndMovesNothing` | Cubierto |
| US-19 ❌6 | `Api/StepUpApiTests.cs` · `CreateTransfer_AfterReauthentication_RejectsADifferentDestinationOrAmount`; E2E `demo.spec.ts` · "reautenticarse para USD 2.000 a bruno y cambiar el destino: se rechaza" | Cubierto |
| US-19 ❌7 | `Api/StepUpApiTests.cs` · `CreateTransfer_SplittingTheAmount_AsksForStepUpOnTheSecond`; E2E `demo.spec.ts` · "varias transferencias de USD 999: desde la segunda se pide reautenticación" | Cubierto |
| US-19 ❌8 | `Api/StepUpApiTests.cs` · `CreateTransfer_WithAReauthenticationAlreadyUsed_IsRejected` | Cubierto |
| US-19 ❌9 | `Api/StepUpApiTests.cs` · `CreateTransfer_WithASessionJustCreated_StillAsksForStepUp` | Cubierto |
| US-19 ❌10 | `Web/WebBffTests.cs` · `StepUpCallback_WithAnotherSubject_KeepsTheCurrentSession`; `Web/WebTransferTests.cs` · `StepUp_WithAnotherSubject_DoesNotCallTheApiAgain`; E2E `transfers.spec.ts` · "reautenticarse como bruno no transfiere el dinero de ana" | Cubierto |
| US-19 ❌11 *(Si)* | `Api/StepUpApiTests.cs` · `CreateTransfer_InParallelWithTheSameReauthentication_LetsOnlyOneThrough` | Cubierto |
| US-19 ❌12 | `Api/StepUpApiTests.cs` · `CreateTransfer_WithReauthenticationOfAnotherOperation_DoesNotUnlockTheEarlierChallenge` (T18b) | Cubierto |
| US-20 ❌3 | `Api/TransfersApiTests.cs` · `CreateTransfer_SameKeyWhileTheFirstIsOpen_Returns409`; `Web/WebTransferTests.cs` · `Confirm_DoubleClick_OneMovementAnd409WhileTheFirstIsOpen`; E2E `transfers.spec.ts` · "dos envíos de confirmar dejan un solo movimiento"; `demo.spec.ts` · "la misma clave de idempotencia dos veces deja un solo movimiento" | Cubierto |
| US-20 ❌4 | `Api/TransfersApiTests.cs` · `CreateTransfer_SameKeyWithAnotherAmount_IsRejected` | Cubierto |
| US-20 ❌5 | `Api/TransfersApiTests.cs` · `CreateTransfer_KeyUsedBySomeoneElse_IsANewTransfer` | Cubierto |
| US-20 ❌6 | `Api/TransfersApiTests.cs` · `CreateTransfer_TenParallelDebits_LeaveTheBalanceAtZero`; E2E `demo.spec.ts` · "10 transferencias de USD 20 en paralelo desde la corriente de carla: pasan exactamente 5" | Cubierto |
| US-20 ❌7 | `Api/TransfersApiTests.cs` · `CreateTransfer_ParallelRequests_StopAtTheDailyLimit` | Cubierto |
| US-20 ❌8 | `Api/TransfersApiTests.cs` · `CreateTransfer_ParallelRequests_LetAtMostOneThroughWithoutStepUp` | Cubierto |
| US-21 ❌4 | `Hosting/CryptoLabStartupTests.cs` · `Ensure_DailyLimitNotAboveThreshold_RefusesAndLogsTheReason`, `Ensure_AnaCheckingBelowDemoTransfer_RefusesAndLogsTheReason` | Cubierto |
| US-21 ❌5 | — | No aplica (2026-12-07: ningún componente envía correo) |
| US-21 ❌6 | `Seed/DevelopmentSeedTests.cs` · `Start_EnvironmentOtherThanDevelopment_DoesNotCreateLabUsers` | Cubierto |
| US-21 ❌7 | `Hosting/CryptoLabPipelineTests.cs` · `Throw_Development_ReturnsGenericPageWithServerCorrelationId`, `Throw_ApiInDevelopment_ReturnsProblemWithoutTheTrace` | Cubierto |
| US-21 ❌8 | `Hosting/PublishedRoutesTests.cs` · `Identity_PublishedRoutes_AreExactlyTheExpectedOnes`, `Web_PublishedRoutes_AreExactlyTheExpectedOnes`; `Identity/TemplatePagesTests.cs` · `RemovedTemplatePage_Returns404` (con `/auth`), `AccountPages_DoNotLinkToRemovedPages` (S04) | Cubierto |
| US-22 ❌2 | `Identity/PepperedPasswordHasherTests.cs` · `Hash_WithoutThePepperKey_IsNotAPbkdf2Hash`; `Identity/PasswordLockoutTests.cs` · `StoredHash_WithoutThePepper_IsNotAPbkdf2Hash`; E2E `demo.spec.ts` · "mostrar la base de datos: la semilla está cifrada y el hash no sirve sin el pepper" | Cubierto |
| US-22 ❌3 | `Identity/PepperedPasswordHasherTests.cs` · `Verify_HashCopiedToAnotherUser_Fails`; `Identity/PasswordLockoutTests.cs` · `StoredHash_CopiedToAnotherUser_DoesNotVerify` | Cubierto |
| US-22 ❌6 | `Hosting/CryptoLabStartupTests.cs` · `Ensure_MissingKeyFile_RefusesWithoutCreatingOneAndDoesNotLogTheMaterial` | Cubierto |
| US-22 ❌7 | — | Si da el tiempo (T24) |
| US-22 ❌8 *(Si)* | `Identity/PepperedPasswordHasherTests.cs` · `Verify_UnknownKeyVersion_Fails`; `Identity/PasswordLockoutTests.cs` · `Login_UnknownPepperVersion_LooksLikeAWrongPassword` | Cubierto |
| US-22 ❌9 | — (*Si* en T03; sin hacer, queda en T24) | Si da el tiempo (T24) |
| US-22 ❌10 | `Identity/TotpAndRecoveryTests.cs` · `AuthenticatorKey_CopiedToAnotherUser_DoesNotVerify` | Cubierto |
| US-22 ❌11 | `Hosting/CryptoLabStartupTests.cs` · `Ensure_KeyFileModeMoreOpenThan600_RefusesAndLogsTheMode` (no corre en Windows, RS-35) | Cubierto |
| US-22 ❌12 | `Tool/KeyFilesTests.cs` · `Init_EmptyDirectory_CreatesThreeRandomKeysWithOwnerOnlyMode`, `Init_ExistingKeyFile_RefusesAndLeavesFilesUnchanged`, `Init_RunTwice_SecondRunKeepsFirstKeys` | Cubierto |
| US-22 ❌13 | `Tool/GitIgnoreTests.cs` · `CheckIgnore_SecretOrDatabasePath_IsIgnored`, `LsFiles_KeyOrSecretFiles_NoneTracked` | Cubierto |
| US-23 ❌3 | `Identity/AuditTests.cs` · `Audit_DirectEditOrDelete_HasNoOperation`; `Api/TransferAuditTests.cs` · `Audit_DirectEditOrDelete_HasNoOperation` | Cubierto |
| US-23 ❌4 | `Logs/LogSecretsTests.cs` · `IdentityFlows_WithShippedLogLevels_LogNoKnownSecret`, `ApiFlows_WithShippedLogLevels_LogNoKnownSecret`, `WebFlows_WithShippedLogLevels_LogNoKnownSecret` | Cubierto |
| US-23 ❌5 | `Identity/AuditTests.cs` · `Audit_UserAgentWithForgedLine_StaysOneParameter` | Cubierto |
| US-23 ❌6 | `Identity/AuditTests.cs` · `Login_UnknownUser_AuditSubjectIsUsuarioDesconocido` | Cubierto |

### Resumen del inventario

| Estado | Casos |
|---|---|
| Cubierto | 92 |
| Manual | 0 |
| Si da el tiempo (T21 a T26) | 19 |
| Sin prueba | 0 |
| No aplica (ADR 0002, y US-21 ❌5 y US-11 ❌3 desde el 2026-12-07) | 3 |
| **Total de casos ❌ en las historias 1.2** | **114** |

- Ningún caso Imprescindible quedó sin prueba. Los cuatro casos *(Si)* dentro de tareas Imprescindibles que ya se hicieron (US-01 ❌11, US-03 ❌10, US-18 ❌9, US-19 ❌11) están cubiertos, igual que US-22 ❌8; US-22 ❌9 no se hizo en T03 y queda para T24.
- Ningún caso ❌ depende solo de una prueba manual. Las pruebas manuales de arriba complementan casos ya cubiertos (US-02 ❌6 en Safari) o puntos que no son ❌.
- Las historias 1.2 agregaron 8 casos (US-05 ❌10 a ❌12, US-07 ❌8, US-08 ❌4, US-09 ❌6, US-19 ❌12 y US-21 ❌8) y volvieron Imprescindibles US-08 ❌2 a ❌4, que ya no esperan a T23. US-01 ❌10 y US-24 ❌7 se ampliaron con la misma fila.
- US-21 ❌5 y US-11 ❌3 ya no aplican: el 2026-12-07 se decidió que ningún componente envía correo, y se quitaron el buzón y sus pruebas. US-11 ❌3 probaba el enlace del comando del instructor, que ya no existe.

## Última corrida completa

5 de diciembre de 2026, 10:42 (UTC−5), sobre el commit `dc588c9` (`main` después del merge de T20), en macOS. Los comandos se ejecutaron uno tras otro, en este orden:

| Paso | Comando | Resultado |
|---|---|---|
| 1 | `dotnet run --project tools/CryptoLab.Tool -- reset` | Exit 0. "Bases borradas: api.db, identity.db." |
| 2 | `dotnet build` | Exit 0. "Build succeeded. 0 Warning(s), 0 Error(s)" (2,8 s, compilación incremental). |
| 3 | `dotnet test` | Exit 0. "Passed! - Failed: 0, Passed: 274, Skipped: 0, Total: 274, Duration: 29 s - CryptoLab.Tests.dll (net10.0)" |
| 4 | `(cd tests/e2e && npx playwright test)` | Exit 0. "28 passed (3.0m)", Chromium, un worker. |
