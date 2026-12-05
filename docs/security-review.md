# Revisión de seguridad de CryptoLab

- **Versión:** 1.2 · 5 de diciembre de 2026 (paso 10 del recorrido). La 1.2 actualiza el estado de los hallazgos después de S01, S02 y S03.
- **Estado:** aprobada por el instructor el 5 de diciembre de 2026. Las correcciones son las tareas S01 a S03 de [`implementation-plan.md`](implementation-plan.md) (ver "Estado de los hallazgos").
- **Commit revisado:** `de012ca81cb096fa1bee968854c6796c61c89054` (`main` después del cierre del paso 9), en la rama `step-10-security`.
- **Alcance:** las tareas Imprescindibles (T01 a T20, con T18b, T18c y T18d) y la página de ataque (T19). Las tareas Si da el tiempo (T21 a T26) no están hechas: sus casos figuran como pendientes, no como hallazgos.
- **Fuentes:** [threat model 0.4](threat-model.md), [casos de abuso 0.4](abuse-cases.md), [plan de pruebas 1.0](test-plan.md), [requisitos 1.2](requirements.md) y el código.
- **Método:** para cada amenaza se buscó el control en el código y la prueba que lo verifica, y se corrieron las pruebas. Los hallazgos se reprodujeron con pruebas de integración temporales, que no se versionan (ver "Reproducciones"). En esta revisión no se corrigió código.

## Resumen

| Qué | Resultado |
|---|---|
| Amenazas del threat model | 94 revisadas: 66 cumplen con control y prueba, 2 cumplen en parte, 2 no cumplen, 6 cumplen sin prueba propia (control comprobado en el código), 5 quedan pendientes de una tarea Si da el tiempo y 13 están fuera de alcance o son riesgo aceptado (no se comprueban) |
| Casos de abuso | 50 revisados: 44 se cumplen, 3 no se cumplen o se cumplen en parte (AC-11, AC-14, AC-49), 3 dependen de tareas pendientes o de limitaciones documentadas (AC-24, AC-25, AC-46) |
| Hallazgos | 12: **1 Alta, 3 Medias, 3 Bajas, 5 Informativas** |
| `dotnet test` | 274 de 274 pasan (5 de diciembre de 2026) |
| Gitleaks 8.30.1, toda la historia | 0 resultados |
| Semgrep CE 1.187.0 | 0 resultados en el código de la app; 8 en el código de pruebas (6 falsos positivos y 2 aceptados) |

## 1. Pruebas ejecutadas

| Comando | Resultado |
|---|---|
| `dotnet build` | Exit 0. "Build succeeded. 0 Warning(s), 0 Error(s)". |
| `dotnet test --no-build` | Exit 0. "Passed! - Failed: 0, Passed: 274, Skipped: 0, Total: 274, Duration: 28 s - CryptoLab.Tests.dll (net10.0)". |
| E2E (`npx playwright test`) | No se corrió en esta revisión. La última corrida es la del plan de pruebas: 28 de 28 sobre `dc588c9`. Desde ese commit solo cambió documentación. |

Además, un script comprobó que **los 112 nombres de métodos xUnit y los 26 títulos de Playwright que cita el inventario del plan de pruebas existen en `tests/`**. No falta ninguno.

## 2. Amenazas: estado comprobado

Valores de **Resultado**:

- **Cumple:** el control está en el código y la prueba que lo verifica existe y pasa.
- **Cumple en parte** o **No cumple:** hay un hallazgo (H-nn).
- **Cumple sin prueba:** "Control sin prueba" del threat model. El control se comprobó leyendo el código.
- **Pendiente (Tnn):** el caso que lo prueba es de una tarea Si da el tiempo que no se hizo.
- **No se comprueba:** fuera de alcance o riesgo aceptado en el threat model.

Las rutas de las pruebas son relativas a `tests/CryptoLab.Tests/`; "E2E" es `tests/e2e/tests/`.

### 2.1 L1 · Navegador → web

| Id | Control comprobado | Prueba (archivo · nombre) | Resultado |
|---|---|---|---|
| T-01 | `src/CryptoLab.Web/WebLogout.cs` borra el ticket de `MemoryTicketStore` aunque falle la revocación | `Web/WebBffTests.cs` · `StolenCookie_AfterLogout_IsRejectedEvenIfRevocationFails` | Cumple |
| T-02 | `src/CryptoLab.Api/TransferService.cs` · `HasFreshStepUpAsync`: `auth_time` posterior al desafío | `Api/StepUpApiTests.cs` · `CreateTransfer_WithoutReauthentication_AsksForStepUpAndMovesNothing`, `CreateTransfer_WithASessionJustCreated_StillAsksForStepUp` | Cumple |
| T-03 | Umbral acumulado en `TransferService.ExceedsStepUpThresholdAsync` | `Api/StepUpApiTests.cs` · `CreateTransfer_SplittingTheAmount_AsksForStepUpOnTheSecond` | No se comprueba (fuera de alcance); el umbral sí funciona |
| T-04 | ADR 0002: ventana de la vida del access token | `Web/WebBffTests.cs` · `Refresh_WhenTheRefreshTokenIsRevoked_SignsOutAfterTheAccessTokenMargin` | No se comprueba (riesgo aceptado); la ventana es la esperada |
| T-05 | `src/CryptoLab.Web/WebSession.cs` · `ValidateAsync` (tope de 8 h desde `auth_time`); inactividad con `ExpireTimeSpan` | `Web/WebBffTests.cs` · `Refresh_AfterAbsoluteLifetime_DoesNotExtendTheSession`; `Identity/OpenIddictTokenTests.cs` · `RefreshToken_EightHoursAfterAuthTime_IsRejected` | Cumple en parte: la inactividad de 15 minutos de la web no tiene prueba (H-07) |
| T-06 | `src/CryptoLab.Web/WebEndpoints.cs` · `RejectInvalidAntiforgery`; `TransferEndpoints.cs` exige el token | `Web/WebBffTests.cs` · `TransferPost_FromAnotherPortWithoutAntiforgery_IsRejected`, `LogoutPost_WithoutAntiforgery_IsRejectedAndTheSessionStays`; E2E `attack-page.spec.ts` · "CSRF: …" | Cumple. Ninguna acción usa el circuito interactivo (H-09) |
| T-07 | `src/CryptoLab.Common/CryptoLabHostExtensions.cs` · `CryptoLabHeaders` en los tres componentes | `Web/WebTransferTests.cs` · `Confirmation_RefusesToBeFramed`; `Hosting/CryptoLabPipelineTests.cs` · `Response_IncludesFrameAncestorsAndDeny`, `StaticAsset_IncludesFrameAncestorsAndDeny`; E2E `attack-page.spec.ts` · "clickjacking: …" | Cumple |
| T-08 | `src/CryptoLab.Common/StepUpBinding.cs`; desafío ligado a origen, destino y monto en `TransferService` | `Api/StepUpApiTests.cs` · `CreateTransfer_AfterReauthentication_RejectsADifferentDestinationOrAmount`; E2E `demo.spec.ts` | Cumple |
| T-09 | Idempotencia y bloqueo en `TransferService` | `Api/TransfersApiTests.cs` · `CreateTransfer_SameKeyWhileTheFirstIsOpen_Returns409`, `CreateTransfer_SameKeyWithAnotherAmount_IsRejected`, `CreateTransfer_KeyUsedBySomeoneElse_IsANewTransfer`; `Web/WebTransferTests.cs` · `Confirm_DoubleClick_OneMovementAnd409WhileTheFirstIsOpen` | Cumple |
| T-10 | `Movements.razor` pinta la descripción como texto; máximo de 140 caracteres en la API | `Web/WebTransferTests.cs` · `Movements_RenderTheDescriptionAsTextAndTheInstantInUtc`; `Api/TransfersApiTests.cs` · `CreateTransfer_SkippingTheUi_IsRejected` | Cumple |
| T-11 | `src/CryptoLab.Api/TransferAudit.cs`; `src/CryptoLab.Identity/SecurityAudit.cs` | `Api/TransferAuditTests.cs` · `CreateTransfer_AcceptedWithStepUp_RecordsThatReauthenticationWasUsed`; `Identity/AuditTests.cs` · `Audit_IdentityEvents_StoreTheRequiredFields` | Cumple |
| T-12 | `WebAuthentication.cs`: `SaveTokens` en el ticket del servidor, cookie `HttpOnly` | `Web/WebBffTests.cs` (cookies `HttpOnly`, `AssertCorrelationCookies`); `Identity/IdentitySessionTests.cs` · `PasskeySignIn_AfterRequestsAndStampChange_KeepsAuthTimeAndUsesHwk` | Cumple |
| T-13 | `UseExceptionHandler` en todos los entornos (`CryptoLabHostExtensions.UseCryptoLab`) | `Hosting/CryptoLabPipelineTests.cs` · `Throw_Development_ReturnsGenericPageWithServerCorrelationId`, `Throw_ApiInDevelopment_ReturnsProblemWithoutTheTrace` | Cumple |
| T-14 | La web solo expone tres POST de transferencia (`TransferEndpoints.cs`); la API valida todo | `Api/TransfersApiTests.cs` · `CreateTransfer_FromSomeoneElsesAccount_ChangesNothing`, `CreateTransfer_SkippingTheUi_IsRejected` | Cumple |

### 2.2 L2 · Navegador → servidor de identidad

| Id | Control comprobado | Prueba (archivo · nombre) | Resultado |
|---|---|---|---|
| T-15 | `CryptoLabSignInManager` exige el TOTP; sin "recordar este equipo" | `Identity/TotpAndRecoveryTests.cs` · `PasswordSignIn_WithoutTotp_DoesNotOpenASession`, `PasswordSignIn_WithRememberMachineCookie_StillRequiresTotp` | Cumple |
| T-16 | `CryptoLabUserManager.AccessFailedAsync` (bloqueo progresivo) | `Identity/PasswordLockoutTests.cs` · `TotpSignIn_AfterRepeatedFailures_RejectsAValidCodeWhileLocked` | Cumple |
| T-17 | `lockoutOnFailure` en el inicio de sesión | `Identity/PasswordLockoutTests.cs` · `PasswordSignIn_AfterRepeatedFailures_RejectsTheCorrectPasswordUntilTheLockoutGrows` | Cumple en parte: `ChangePassword` y `DeletePersonalData` verifican la contraseña sin contar el fallo (H-03) |
| T-18 | `ReplayResistantTotpProvider` (último paso aceptado) | `Identity/TotpAndRecoveryTests.cs` · `TotpSignIn_ReusesTheSameCode_AndRejectsIt`; E2E `demo.spec.ts` | Cumple |
| T-19 | `CryptoLabUserStore.TryAdvanceTotpStepAsync` (actualización condicional) | `Identity/TotpAndRecoveryTests.cs` · `TotpSignIn_TwoParallelRequestsWithTheSameCode_AcceptsOnlyOne` | Cumple |
| T-20 | — | — | No se comprueba (RS-44) |
| T-21 | `src/CryptoLab.Identity/PasskeyOptions.cs` · `ValidateOrigin` con lista fija | `Identity/PasskeyTests.cs` · `PasskeySignIn_WithForeignOriginAndMatchingHeader_IsRejected`; E2E `attack-page.spec.ts` · "passkey pedida desde la página de ataque: …" | Cumple |
| T-22 | RP ID `localhost` | E2E `passkeys.spec.ts` · "el navegador no ofrece la passkey de localhost en una página servida por una IP" | Cumple (Safari: prueba manual 2 del plan de pruebas) |
| T-23 | `ConsumedPasskeyChallenges.cs` | `Identity/PasskeyTests.cs` · `PasskeySignIn_WithReplayedAssertionAndStateCookie_IsRejected`, `PasskeySignIn_WithConcurrentReplaysOfTheStateCookie_SucceedsOnce` y dos más | Cumple |
| T-24 | `PasskeyOptions.cs` (UV requerido) | `Identity/PasskeyTests.cs` · `AddPasskey_WithoutUserVerification_IsRejected`, `PasskeySignIn_WithoutUserVerification_IsRejected`; E2E `passkeys.spec.ts` | Cumple |
| T-25 | Identity verifica la firma | `Identity/PasskeyTests.cs` · `PasskeySignIn_WithTamperedSignature_IsRejected` | Cumple |
| T-26 | `Reauthenticate.razor` exige contraseña con el segundo factor | `Identity/ReauthenticationTests.cs` · `Reauthenticate_WithTotpAndWithoutPassword_IsRejected`, `Reauthenticate_WithRecoveryCodeAndWithoutPassword_DoesNotSpendTheCode` | Cumple (US-07 ❌7 queda para T22) |
| T-27 | — | US-10 ❌4 a ❌6 | Pendiente (T22). Las páginas de la plantilla siguen activas (H-08) |
| T-28 | — | — | No se comprueba (RS-52) |
| T-29 | `LocalReturnUrl.cs` e `IdentityRedirectManager.cs` en el servidor de identidad; `WebEndpoints.cs` en la web; post-logout URI exacta en OpenIddict | `Identity/TotpAndRecoveryTests.cs` · `TotpSignIn_AbsoluteReturnUrl_StaysOnThisHost`; `Web/WebBffTests.cs` · `Login_ReturnUrlWithBackslash_StaysOnThisHost`; `Identity/OpenIddictTokenTests.cs` · `EndSession_UnregisteredPostLogoutRedirectUri_DoesNotRedirectThere` | **No cumple** en la web: `/login` acepta `/\t/host` (H-04) |
| T-30 | `OpenIddictServerSetup.cs`: sin `plain`, PKCE obligatorio, URIs exactas | `Identity/OpenIddictTokenTests.cs` · `Discovery_AdvertisesOnlyS256_AndPlainIsRejected` | Cumple (ya tiene prueba, H-12) |
| T-31 | Handler OIDC con cookies de correlación y nonce (`WebAuthentication.cs`) | — (decisión del instructor) | Cumple sin prueba |
| T-32 | Antiforgery de Blazor en los formularios del servidor de identidad; cabeceras RS-54 | E2E `identity-forms.spec.ts`; `Hosting/CryptoLabPipelineTests.cs` · `Response_IncludesFrameAncestorsAndDeny` | Cumple |
| T-33 | `CryptoLabSignInManager` y `ActivateTotp.razor` | `Identity/TotpAndRecoveryTests.cs` · `ActivateTotp_SkippingThePage_DoesNotOpenASession`, `ActivateTotp_WrongCode_DoesNotEnableAndCountsTowardLockout` | Cumple |
| T-34 | `OpenIddictEndpoints.cs` · `ReauthenticationMark` | `Identity/OpenIddictTokenTests.cs` · `Authorize_PromptLoginOrMaxAgeWithoutFreshSignIn_ShowsLoginAndDoesNotIssueCode`, `Authorize_ReusedMarkFromAnotherChallenge_ShowsLoginAndDoesNotIssueCode`, `Authorize_ExpiredReauthenticationMark_ShowsLoginAndDoesNotIssueCode` | Cumple |
| T-35 | `SecurityAudit.cs`, triggers de solo inserción | `Identity/AuditTests.cs` · `Audit_IdentityEvents_StoreTheRequiredFields`, `Audit_DirectEditOrDelete_HasNoOperation` | Cumple |
| T-36 | `ActivateTotp.razor` con `no-store`; el SVG no lleva la URI | `Identity/TotpAndRecoveryTests.cs` · `ActivateTotp_DoesNotPutTheSecretInTheLogTheUrlOrTheCache` | **No cumple**: la semilla activa se muestra otra vez en `EnableAuthenticator` y se exporta en `DownloadPersonalData` (H-01) |
| T-37 | `ActivateTotp.razor` muestra los códigos una vez | `Identity/TotpAndRecoveryTests.cs` · `ActivateTotp_ShowsRecoveryCodesOnce_AndStoresOnlyTheHash` | Cumple (ver H-02 para la regeneración) |
| T-38 | — | US-09 ❌3, US-10 ❌3 | Pendiente (T21, T22). El registro de la plantilla está activo y revela cuentas (H-05) |
| T-39 | — | — | No se comprueba (RS-60) |
| T-40 | — | — | No se comprueba (RS-59). `PasskeySignIn_WhileAccountIsLocked_IsRejected` muestra que el bloqueo también frena la passkey: la pregunta de AC-46 queda respondida |
| T-41 | Tope de 10 en `Passkeys.razor` | `Identity/PasskeyTests.cs` · `AddPasskey_WhenTheUserAlreadyHasTen_IsRejected` | Cumple |
| T-42 | No existen `Disable2fa` ni `ResetAuthenticator` | `Identity/IdentitySessionTests.cs` · `Disable2fa_DirectRequest_RouteMissingAndTotpStaysEnabled` | Cumple |
| T-43 | `ReauthenticationGrantStore.cs` en agregar y eliminar passkeys | `Identity/ReauthenticationTests.cs` · `AddPasskey_WithoutReauthentication_IsRejected`, `AddPasskey_WhenReauthenticationIsTwoMinutesOld_IsRejected`, `AddPasskey_WithReauthenticationAlreadyUsed_IsRejected` | Cumple para passkeys. Las otras acciones de RS-14 no lo exigen (H-02, H-03) |
| T-44 | `ReauthenticationGrantStore.Consume`; consumo único en la API | `Identity/ReauthenticationTests.cs` · `Consume_WhenTwoCallsOverlap_ConfirmsOnlyOne`; `Api/StepUpApiTests.cs` · `CreateTransfer_InParallelWithTheSameReauthentication_LetsOnlyOneThrough` | Cumple |
| T-45 | `DeletePasskey.razor` busca la credencial del usuario actual | `Identity/PasskeyTests.cs` · `DeletePasskey_WhenTheCredentialBelongsToAnotherUser_LeavesItInPlace` | Cumple |
| T-46 | `RenamePasskey.razor` (longitud y codificación) | `Identity/PasskeyTests.cs` · `RenamePasskey_WithScriptName_IsEncodedAndOverlongNameIsRejected` | Cumple |
| T-90 | `IdentitySession.cs` y `CryptoLabSignInManager.cs` conservan `auth_time` y `amr` | `Identity/IdentitySessionTests.cs` · `PasskeySignIn_AfterRequestsAndStampChange_KeepsAuthTimeAndUsesHwk` | Cumple |

### 2.3 L3 · Web → servidor de identidad

| Id | Control comprobado | Prueba (archivo · nombre) | Resultado |
|---|---|---|---|
| T-47 | Secreto en `web-client.secret`, fuera del repositorio; OpenIddict guarda el hash | `Tool/GitIgnoreTests.cs` · `LsFiles_KeyOrSecretFiles_NoneTracked`; Gitleaks (sección 4) | Cumple sin prueba propia |
| T-48 | `SessionRevocation.cs` · `RevokeBySubjectAsync`; `WebLogout.cs` revoca | `Identity/OpenIddictTokenTests.cs` · `RefreshToken_AfterRevocation_IsRejected` | Cumple |
| T-91 | Handler OIDC de Microsoft (`WebAuthentication.cs`) | — (decisión del instructor) | Cumple sin prueba |
| T-49 | `OpenIddictEndpoints.ExchangeAsync` · `RefreshExtendsPastAbsoluteLifetime` | `Identity/OpenIddictTokenTests.cs` · `RefreshToken_EightHoursAfterAuthTime_IsRejected`; `Web/WebBffTests.cs` · `Refresh_WhenItSucceeds_KeepsTheOriginalAuthTime` | Cumple |
| T-50 | — | `Identity/SessionRevocationTests.cs` · `AddPasskey_OtherSessionAndEveryRefreshToken_AreRejectedImmediately` | No se comprueba (limitación de RS-22); el comportamiento es el documentado |
| T-51 | `CookieOidcRefresher.cs` registra el motivo, no el token | `Logs/LogSecretsTests.cs` · `WebFlows_WithShippedLogLevels_LogNoKnownSecret` | Cumple |
| T-52 | `OpenIddictServerSetup.EnsureClientAsync`: código y refresh, un scope, URIs exactas | — (decisión del instructor) | Cumple sin prueba |

### 2.4 L4 y L10 · Web → API y cliente directo

| Id | Control comprobado | Prueba (archivo · nombre) | Resultado |
|---|---|---|---|
| T-53 | `src/CryptoLab.Api/ApiAuthentication.cs`: `iss`, `aud`, `typ at+jwt`, solo RS256, 30 s de margen, scope | `Api/AccountsApiTests.cs` · `InvalidToken_DoesNotReturnAccounts`, `MissingToken_DoesNotReturnAccounts` | Cumple |
| T-89 | `WebSession.OnTokenValidatedAsync` compara el `sub`; la API verifica la prueba | `Web/WebBffTests.cs` · `StepUpCallback_WithAnotherSubject_KeepsTheCurrentSession`; `Web/WebTransferTests.cs` · `StepUp_WithAnotherSubject_DoesNotCallTheApiAgain`; E2E `transfers.spec.ts` | Cumple |
| T-54 | Dueño de la cuenta desde `sub` (`ApiSubject.cs`, `TransferService`) | `Api/TransfersApiTests.cs` · `CreateTransfer_FromSomeoneElsesAccount_ChangesNothing` | Cumple |
| T-55 | `TransferPayload.cs` (enteros en centavos, sin notación) | `Api/TransfersApiTests.cs` · `CreateTransfer_SkippingTheUi_IsRejected`, `CreateTransfer_AmountTheDeserializerRejects_Returns400`, `CreateTransfer_ComparesTheBalanceAsANumber`, `CreateTransfer_ToTheSameAccount_IsRejected` | Cumple |
| T-56 | `TransferRules.cs` | `Api/TransfersApiTests.cs` · `CreateTransfer_AboveFiveThousandToAThirdParty_IsRejected`, `CreateTransfer_OverTheDailyWindow_RejectsTheThird`, `CreateTransfer_AcrossMidnight_SharesTheSlidingWindow` | Cumple |
| T-57 | Fila de bloqueo y débito condicional en `TransferService` | `Api/TransfersApiTests.cs` · `CreateTransfer_TenParallelDebits_LeaveTheBalanceAtZero`, `CreateTransfer_ParallelRequests_StopAtTheDailyLimit`, `CreateTransfer_ParallelRequests_LetAtMostOneThroughWithoutStepUp` | Cumple |
| T-58 | No hay endpoints de edición; `ApiDbContext` | `Api/AccountsApiTests.cs` · `MovementUpdateOrDelete_AnyVerb_DoesNotExistAndLeavesTheRow` | Cumple |
| T-59 | `TransferAudit.cs` | `Api/TransferAuditTests.cs` · `CreateTransfer_FromSomeoneElsesAccount_RecordsTheReasonAndTheCorrelationId` | Cumple |
| T-60 | `AccountsEndpoints.cs` responde 404 | `Api/AccountsApiTests.cs` · `ListMovements_ForeignAccount_Returns404LikeAMissingOne` | Cumple |
| T-61 | Limitador `TransferRules.RecipientLookupPolicy` | `Api/TransfersApiTests.cs` · `LookupRecipient_AfterTenPerMinute_StopsAndStaysGeneric` | Cumple |
| T-62 | — | — | No se comprueba (RS-45) |
| T-63 | `RequireHttpsMetadata = true` y emisor fijo | `Api/AccountsApiTests.cs` · `InvalidToken_DoesNotReturnAccounts` | Cumple |

### 2.5 Almacenes, claves, Mailpit, logs y operador

| Id | Control comprobado | Prueba (archivo · nombre) | Resultado |
|---|---|---|---|
| T-64 | `PepperedPasswordHasher.cs` | `Identity/PepperedPasswordHasherTests.cs` · `Hash_WithoutThePepperKey_IsNotAPbkdf2Hash`; `Identity/PasswordLockoutTests.cs` · `StoredHash_WithoutThePepper_IsNotAPbkdf2Hash` | Cumple |
| T-65 | `TotpSeedProtector.cs` | E2E `demo.spec.ts` · "mostrar la base de datos: …" | Cumple. La semilla está cifrada en la base, pero la app la muestra descifrada (H-01) |
| T-66 | `RecoveryCodeHasher.cs` | `Identity/TotpAndRecoveryTests.cs` · `ActivateTotp_ShowsRecoveryCodesOnce_AndStoresOnlyTheHash` | Cumple |
| T-93 | Sin tokens de referencia: la tabla no guarda el JWT del refresh token | `Identity/OpenIddictTokenTests.cs` · `AccessToken_IncludesAuthTimeAmrAndAudience_AndDatabaseOmitsRefreshToken` | Cumple (era Hueco en el threat model, H-12) |
| T-67 | Id del usuario como dato asociado | `Identity/PepperedPasswordHasherTests.cs` · `Verify_HashCopiedToAnotherUser_Fails`; `Identity/PasswordLockoutTests.cs` · `StoredHash_CopiedToAnotherUser_DoesNotVerify` | Cumple |
| T-68 | Ídem para la semilla | `Identity/TotpAndRecoveryTests.cs` · `AuthenticatorKey_CopiedToAnotherUser_DoesNotVerify` | Cumple |
| T-69, T-70, T-71 | — | — | No se comprueban (RS-61, RS-46, RS-47) |
| T-72 | `.gitignore` | `Tool/GitIgnoreTests.cs` · `CheckIgnore_SecretOrDatabasePath_IsIgnored`, `LsFiles_KeyOrSecretFiles_NoneTracked` | Cumple |
| T-73 | `CryptoLabStartup.cs` rechaza un modo más abierto que `600` | `Hosting/CryptoLabStartupTests.cs` · `Ensure_KeyFileModeMoreOpenThan600_RefusesAndLogsTheMode` | Cumple (macOS y Linux) |
| T-74 | `CryptoLabStartup.Ensure` no arranca y no genera claves | `Hosting/CryptoLabStartupTests.cs` · `Ensure_MissingKeyFile_RefusesWithoutCreatingOneAndDoesNotLogTheMaterial`; `Identity/PepperedPasswordHasherTests.cs` · `Verify_UnknownKeyVersion_Fails` | Cumple (US-22 ❌9 pendiente de T24) |
| T-92 | `tools/CryptoLab.Tool/KeyFiles.cs` | `Tool/KeyFilesTests.cs` · `Init_ExistingKeyFile_RefusesAndLeavesFilesUnchanged`, `Init_EmptyDirectory_CreatesThreeRandomKeysWithOwnerOnlyMode` | Cumple |
| T-75 | `MemoryTicketStore.cs` sobre `IMemoryCache` | — (decisión del instructor) | Cumple sin prueba |
| T-76 | `CryptoLabDataProtection.cs` · `MemoryXmlRepository` | `Hosting/CryptoLabPipelineTests.cs` · `InMemoryKeyRing_CookieRoundTripsAndDoesNotWriteKeys`, `InMemoryKeyRing_SameRepositoryAndDifferentApplicationName_DoesNotUnprotect` | Cumple (ya tiene prueba, H-12) |
| T-77 | `AddEphemeralSigningKey`, `AddEphemeralEncryptionKey` | `Identity/OpenIddictTokenTests.cs` · `EphemeralKeys_DoNotWriteCertificateFiles` | Cumple (ya tiene prueba, H-12) |
| T-78 | Secreto leído de `web-client.secret` (`CryptoLabStartup.ReadWebClientSecret`); no está en ningún `appsettings*.json` | Gitleaks; `Tool/GitIgnoreTests.cs` | Cumple sin prueba propia |
| T-79, T-94 | `tools/CryptoLab.Tool/Mailpit.cs` publica en `127.0.0.1`; los componentes escuchan en `localhost` | `Tool/MailpitTests.cs` · `RunArguments_PublishedPorts_OnlyOnLoopback` | Cumple (ya tiene prueba, H-12) |
| T-80 | RS-39 en los logs | `Logs/LogSecretsTests.cs` (tres pruebas) | Cumple. La app todavía no envía correos (T21) |
| T-81 | `Mailpit.cs` sin relay | `Tool/MailpitTests.cs` · `RunArguments_NoRelayConfigured_MailStaysInMailpit` | Pendiente (T21: US-21 ❌5 completo) |
| T-82 | RS-39 y RS-41 | `Logs/LogSecretsTests.cs`; `Identity/AuditTests.cs` · `Login_UnknownUser_LogAndAuditSayUsuarioDesconocido`, `Login_WrongPasswordAndTotp_LogOmitsTheSecrets` | Cumple |
| T-83 | Parámetros estructurados | `Identity/AuditTests.cs` · `Audit_UserAgentWithForgedLine_StaysOneParameter`; `Api/TransferAuditTests.cs` · ídem | Cumple |
| T-84 | — | US-11 ❌2 | Pendiente (T24) |
| T-85 | — | US-22 ❌7 | Pendiente (T24) |
| T-86 | `DevelopmentSeed.cs` solo en Development y con la bandera | `Seed/DevelopmentSeedTests.cs` · `Start_EnvironmentOtherThanDevelopment_DoesNotCreateLabUsers`, `Start_DevelopmentWithoutTheFlag_DoesNotCreateLabUsers` | Cumple |
| T-87, T-88 | — | — | No se comprueban (RS-62, atestación fuera de alcance) |

### 2.6 Conteo

| Resultado | Amenazas |
|---|---|
| Cumple | 66 |
| Cumple en parte | 2 (T-05, T-17) |
| No cumple | 2 (T-29, T-36) |
| Cumple sin prueba propia | 6 (T-31, T-47, T-52, T-75, T-78, T-91) |
| Pendiente de una tarea Si da el tiempo | 5 (T-27, T-38, T-81, T-84, T-85) |
| No se comprueba (fuera de alcance o riesgo aceptado) | 13 (T-03, T-04, T-20, T-28, T-39, T-40, T-50, T-62, T-69, T-70, T-71, T-87, T-88) |

Total: 66 + 2 + 2 + 6 + 5 + 13 = 94. T-26 y T-74 cuentan como Cumple: su parte Imprescindible está probada, y lo que falta (US-07 ❌7, US-22 ❌9) es de T22 y T24. T-65 y T-80 también cuentan como Cumple; sus notas apuntan a H-01 y a T21.

## 3. Casos de abuso

| Caso | Resultado | Nota |
|---|---|---|
| AC-01 a AC-10 | Se cumplen | Las mismas pruebas que T-01 a T-09, T-21 y T-22. AC-08: la conexión interactiva no la usa ninguna acción (H-09) |
| AC-11 | **No se cumple** en la web | H-04. En el servidor de identidad sí se cumple |
| AC-12 | Se cumple sin prueba | Handler OIDC (T-31) |
| AC-13 | Se cumple | |
| AC-14 | **Se cumple en parte** | El inicio de sesión, el TOTP y la reautenticación cuentan para el bloqueo; `ChangePassword` y `DeletePersonalData` no (H-03) |
| AC-15 a AC-23 | Se cumplen | AC-18 vale para passkeys; las otras acciones de RS-14 son H-02 y H-03 |
| AC-24 | Pendiente (T22) | H-08 |
| AC-25 | Pendiente (T21, T22) | H-05: hoy el registro sí revela cuentas |
| AC-26 a AC-45 | Se cumplen | AC-36 vale para la base robada; la semilla se obtiene por otro camino (H-01) |
| AC-46 | Limitación documentada | Respondido el "por verificar": el bloqueo también frena la passkey (`PasskeySignIn_WhileAccountIsLocked_IsRejected`) |
| AC-47, AC-48 | Se cumplen | AC-48: la inactividad de la web sin prueba (H-07) |
| AC-49 | **No se cumple** | La clave TOTP se vuelve a mostrar (H-01) |
| AC-50 | Se cumple | El ID token, sin prueba propia (T-91) |

## 4. Hallazgos

### Estado de los hallazgos

Decidido por el instructor el 5 de diciembre de 2026.

| Hallazgo | Gravedad | Estado |
|---|---|---|
| H-01 | Alta | Cerrado en S01 |
| H-02 | Media | Cerrado en S01 |
| H-03 | Media | Cerrado en S01 |
| H-04 | Media | Cerrado en S02 |
| H-05 | Baja | Pendiente de T21 |
| H-06 | Baja | Cerrado en S01 |
| H-07 | Baja | Cerrado en S02 |
| H-08 | Informativa | Cerrado en S01 |
| H-09 | Informativa | Aceptado: ninguna acción usa el circuito interactivo |
| H-10 | Informativa | Cerrado en S02: el relay solo habla con `https://localhost:7101`. Lo que queda (proxy funcional contra el laboratorio, sin tope de intentos abiertos) se acepta (decisión del instructor, 2026-12-05) |
| H-11 | Informativa | Limitación de la herramienta |
| H-12 | Informativa | Cerrado en S03 (threat model 0.5) |

S01 y S02 se comprobaron con las reproducciones originales. La observación de la revisión de S01 (la reautenticación de T09 no está ligada a una acción) quedó en el threat model 0.5 como T-100, hueco H-18: tampoco está ligada a la sesión.

Gravedad: **Alta** (un atacante obtiene un secreto o salta un control Imprescindible con lo que el threat model le da), **Media** (salta un control con condiciones adicionales, o hay un camino de ataque realista con menos impacto), **Baja** (impacto limitado o un hueco de prueba), **Informativa** (sin impacto hoy, conviene registrarlo).

### H-01 · Alta · La semilla TOTP activa se muestra otra vez y se exporta

- **Archivos:**
  - `src/CryptoLab.Identity/Components/Account/Pages/Manage/EnableAuthenticator.razor`, `LoadSharedKeyAndQrCodeUriAsync`.
  - `src/CryptoLab.Identity/Components/Account/IdentityComponentsEndpointRouteBuilderExtensions.cs`, `/Account/Manage/DownloadPersonalData`.
- **Descripción:**
  - `EnableAuthenticator` hace un GET de la plantilla que llama a `GetAuthenticatorKeyAsync`. `CryptoLabUserStore` descifra la semilla y la página la pinta en `#totp-key` y en el QR, aunque el usuario ya tenga el TOTP activo.
  - `DownloadPersonalData` agrega `"Authenticator Key"` al JSON, sin `Cache-Control: no-store`.
  - Ninguna de las dos pide reautenticación.
  - Incumple RS-08 ("se muestran solo durante la activación"), T-36 y AC-49.
- **Impacto:** con la sesión del servidor de identidad robada (phishing con proxy o la extensión de AC-49), el atacante se lleva la semilla. Junto con la contraseña que capturó el mismo proxy, genera códigos cuando quiera: inicia sesión y se reautentica con contraseña y TOTP (RF-20) para transferencias altas, hasta que `ana` cambie la contraseña. El cifrado de la semilla en la base (RS-07) no protege este camino.
- **Cómo se reproduce:** se inicia sesión como `ana` con contraseña y TOTP.
  1. GET `/Account/Manage/EnableAuthenticator`: el texto de `#totp-key`, sin espacios, es igual a `GetAuthenticatorKeyAsync` (32 caracteres).
  2. POST `/Account/Manage/DownloadPersonalData` con el token antiforgery de `/Account/Manage/PersonalData`: el JSON contiene la semilla.
  - Reproducido con `R1_EnableAuthenticator_ShowsActiveSeed` y `R5_DownloadPersonalData_ExportsSeed`: las dos pasan, o sea que la semilla aparece.
- **Propuesta:**
  - Si el usuario ya tiene el TOTP activo, `EnableAuthenticator` redirige y no muestra la clave. La reconfiguración es RF-15 (T23), con reautenticación y una semilla nueva.
  - Quitar la semilla de `DownloadPersonalData`, o quitar el endpoint: ningún requisito lo pide.
  - Agregar el caso a US-24 ❌7 o a una historia nueva: "con el TOTP activo, ninguna página devuelve la semilla".

### H-02 · Media · Regenerar los códigos de recuperación sin reautenticación

- **Archivo:** `src/CryptoLab.Identity/Components/Account/Pages/Manage/GenerateRecoveryCodes.razor`, `OnSubmitAsync`.
- **Descripción:**
  - RS-14 (Imprescindible) exige reautenticarse para "regenerar los códigos de recuperación". RF-14 es Si da el tiempo, pero la página de la plantilla está activa y enlazada desde `TwoFactorAuthentication`.
  - El POST genera 10 códigos nuevos, invalida los anteriores y cierra **las demás** sesiones (`RevokeOtherSessionsAsync`), sin `ReauthenticationGrantStore`.
- **Impacto:**
  - Con la sesión robada, el atacante obtiene 10 códigos nuevos. Con la contraseña capturada por el proxy, entra después con `LoginWithRecoveryCode` sin TOTP: es persistencia.
  - Además deja sin sesión a la víctima en sus otros dispositivos y le invalida sus códigos.
- **Cómo se reproduce:** con la sesión de `ana` recién iniciada, se envía un POST a `/Account/Manage/GenerateRecoveryCodes` con `_handler=generate-recovery-codes` y el token antiforgery. Responde 200 con 10 elementos `.recovery-code`. Reproducido con `R2_GenerateRecoveryCodes_WithoutReauthentication`.
- **Propuesta:**
  - Exigir una reautenticación de un solo uso con `ReauthenticationGrantStore`, igual que `Passkeys.razor`.
  - Mientras T23 no esté, otra opción es quitar la página y su enlace.
  - Agregar el caso ❌ que falta en US-08.

### H-03 · Media · Cambiar la contraseña sin reautenticación, y la contraseña se puede probar sin bloqueo

- **Archivos:**
  - `src/CryptoLab.Identity/Components/Account/Pages/Manage/ChangePassword.razor`, `OnValidSubmitAsync`.
  - `src/CryptoLab.Identity/Components/Account/Pages/Manage/DeletePersonalData.razor`.
- **Descripción:**
  - RS-14 exige reautenticarse para cambiar la contraseña. La página solo pide la contraseña actual, con `UserManager.ChangePasswordAsync`.
  - Ni `ChangePasswordAsync` ni `CheckPasswordAsync` (en `DeletePersonalData`) llaman a `AccessFailedAsync`. Un fallo no cuenta para el bloqueo de RS-04, y AC-14 dice que cada fallo cuenta.
- **Impacto:**
  - Con una sesión robada pero **sin** la contraseña, el atacante puede probar contraseñas sin límite desde estas dos páginas.
  - Cuando acierta, cambia la contraseña, lo que cierra las demás sesiones de la víctima, o borra la cuenta.
  - Con la contraseña conocida (proxy), la cambia sin un segundo factor.
- **Cómo se reproduce:** con la sesión de `ana`, se envían 12 POST a `/Account/Manage/ChangePassword` con `Input.OldPassword` incorrecta. Después, `AccessFailedCount = 0` y `LockoutEnd` queda vacío. El POST con la contraseña correcta responde 302, y la contraseña nueva verifica. Reproducido con `R3_ChangePassword_OldPasswordGuessesDoNotLock_AndNoReauthentication`. `DeletePersonalData` se revisó leyendo el código; no se ejecutó.
- **Propuesta:**
  - Exigir la reautenticación de RS-14 en `ChangePassword` (es RF-17, T23), o quitar la página hasta entonces.
  - Contar los fallos de la contraseña actual con `AccessFailedAsync`, en las dos páginas.
  - Evaluar si `DeletePersonalData` se queda en el laboratorio: ningún requisito la pide.

### H-04 · Media · Open redirect en `/login` de la web con un tabulador

- **Archivo:** `src/CryptoLab.Web/WebEndpoints.cs`, `MapGet("/login")`.
- **Descripción:**
  - El filtro rechaza lo que no empieza con `/` y lo que sigue con `/` o `\`, pero no los caracteres de control.
  - `ReturnUrl=/%09/evil.example/rob` pasa el filtro y el handler OIDC devuelve `Location: /\t/evil.example/rob` después del código.
  - El parser de URL del navegador (WHATWG URL, "remove all ASCII tab or newline") quita el tabulador y navega a `//evil.example/rob`.
  - `LocalReturnUrl` del servidor de identidad sí rechaza los caracteres de control (`HasControl`). Incumple T-29 y AC-11 en la web.
- **Impacto:** `ana` abre un enlace al dominio real de la web, inicia sesión y termina en el sitio del atacante, que le pide "otra vez" el TOTP.
- **Cómo se reproduce:**
  - Con `FakeAuthority`, el flujo de `Login_ReturnUrlWithBackslash_StaysOnThisHost` con `/\t/evil.example/rob` termina en 302 con ese `Location`.
  - En Node, `new URL("/\t/evil.example/rob", "https://localhost:7102/").href` da `https://evil.example/rob`.
  - Con `\n` o `\r\n`, Kestrel rechaza la cabecera y responde 500: no hay redirección, pero se registra un error no controlado.
- **Propuesta:**
  - Usar la misma regla que el servidor de identidad: mover `LocalReturnUrl` a `CryptoLab.Common` y reutilizarla, o rechazar los caracteres de control.
  - Agregar `/\t/` y `/\n/` a `Login_ReturnUrlWithBackslash_StaysOnThisHost`.

### H-05 · Baja · El registro de la plantilla está activo y revela qué correos tienen cuenta

- **Archivos:** `src/CryptoLab.Identity/Components/Account/Pages/Register.razor` y `RegisterConfirmation.razor`.
- **Descripción:**
  - `RegisterConfirmation?email=X` responde 404 ("no se encontró la cuenta") si el correo no existe. Si existe, muestra un enlace de confirmación válido, porque el emisor es `IdentityNoOpEmailSender`.
  - El alta acepta cualquier dominio; RF-03 pide `.test`.
  - Cualquiera puede confirmar el correo de cualquier cuenta sin confirmar.
  - RF-03, RS-32 y T-38 son Si da el tiempo (T21), pero la página ya está publicada y enlazada desde la web (`/register`).
- **Impacto:** enumeración de cuentas (T-38). Una cuenta registrada así no puede usar la app sin activar el TOTP (RF-12), y el atacante ya puede tener una cuenta propia.
- **Cómo se reproduce:** GET `/Account/RegisterConfirmation?email=ana@cryptolab.test` contra el mismo GET con un correo inexistente. Revisado leyendo el código; no se ejecutó.
- **Propuesta:** quitar el enlace de confirmación de `RegisterConfirmation` y responder igual exista o no la cuenta. Completar T21, o desactivar `/register` hasta entonces.
- **Estado:** pendiente de T21 (decisión del instructor, 2026-12-05).

### H-06 · Baja · Páginas de la plantilla fuera de los requisitos

- **Archivos:** `Manage/DeletePersonalData.razor`, `Manage/PersonalData.razor`, `Manage/ExternalLogins.razor`, `ExternalLogin.razor`, `Manage/Email.razor`, `Manage/SetPassword.razor`.
- **Descripción:**
  - Siguen publicadas aunque ningún requisito las pide. No hay proveedores externos, así que `ExternalLogin*` no hace nada.
  - Son superficie extra que el threat model no analizó: H-01 y H-03 salen de dos de ellas.
  - `DeletePersonalData` borra la cuenta solo con la contraseña. Deja el cierre de sesión en la auditoría, pero no un evento propio de borrado.
- **Propuesta:** quitar las páginas que ningún requisito pide, como se hizo con `Disable2fa` y `ResetAuthenticator`, o agregarlas al threat model.

### H-07 · Baja · La inactividad de 15 minutos de la web no tiene prueba

- **Archivo:** `src/CryptoLab.Web/WebAuthentication.cs` (`ExpireTimeSpan` con `SlidingExpiration = false`) y `WebSession.ValidateAsync` (`ShouldRenew = true`).
- **Descripción:**
  - US-13 punto 1 y T-05 piden que la sesión de la web venza a los 15 minutos sin actividad.
  - El tope de 8 horas está probado. La inactividad solo se ejercita, de paso, en la cookie del servidor de identidad (`OpenIddictTokenTests`).
  - Por el código, el deslizamiento depende de que `ShouldRenew` vuelva a fijar `ExpiresUtc`: es justo lo que una prueba debería fijar.
- **Propuesta:** agregar en `Web/WebBffTests.cs` una prueba que avance el reloj 16 minutos sin peticiones y espere la redirección a `/login`, y otra con una petición cada 10 minutos que siga dentro.

### H-08 · Informativa · "Olvidé mi contraseña" de la plantilla sigue activo sin segundo factor

- **Archivos:** `ForgotPassword.razor` y `ResetPassword.razor`.
- **Descripción:**
  - El flujo de la plantilla restablece la contraseña solo con el enlace, sin el segundo factor de RF-18 y RS-31, y con la vida por defecto del token (1 día; RS-31 pide 15 minutos).
  - Hoy no se puede explotar: `IdentityNoOpEmailSender` no envía el enlace.
  - Si se conecta Mailpit antes de terminar T22, T-27 queda abierto.
- **Propuesta:** en T22, no conectar el envío de correos sin cambiar a la vez `ResetPassword` y `TokenLifespan`. Mientras tanto, quitar el enlace a "Olvidé mi contraseña".

### H-09 · Informativa · El circuito interactivo de Blazor no valida el `Origin`

- **Archivos:** `src/CryptoLab.Web/CryptoLabWebHost.cs` y `src/CryptoLab.Identity/CryptoLabIdentityHost.cs` (`AddInteractiveServerRenderMode`).
- **Descripción:**
  - Los dos componentes publican `/_blazor`, y ASP.NET Core 10 no compara el `Origin` del WebSocket.
  - Hoy ninguna página declara `@rendermode`: todas las acciones son formularios con antiforgery. El comentario de `CryptoLabWebHost.cs` ya lo advierte.
  - El servidor de identidad no tiene ese comentario.
- **Propuesta:**
  - Copiar la advertencia al servidor de identidad.
  - Si no se usa el modo interactivo, quitar `AddInteractiveServerComponents`, y con eso desaparece la superficie del circuito (AC-08 paso 2).
- **Estado:** aceptado (decisión del instructor, 2026-12-05): ninguna acción usa el circuito. Si una tarea mueve una acción sensible al circuito, se reabre.

### H-10 · Informativa · La página de ataque es un proxy de phishing funcional

- **Archivo:** `tools/CryptoLab.AttackPage/PasskeyRelay.cs` y `Program.cs`.
- **Descripción:**
  - El relay pide challenges y reenvía respuestas de passkey a `AttackPage:IdentityOrigin`. La validación solo exige una URL `https` de cualquier host.
  - `/relay/options` crea un `HttpClient` por llamada, sin límite, hasta que vence a los 5 minutos.
  - Escucha solo en `localhost:7199` y `127.0.0.1:7198`.
  - El plan de pruebas (prueba manual 2) dice `https://127.0.0.1:7198`, pero `launchSettings.json` publica `http://127.0.0.1:7198`. Para WebAuthn da igual, porque `127.0.0.1` es un contexto seguro.
- **Propuesta:**
  - Limitar `IdentityOrigin` a `https://localhost:<puerto>`, para que la herramienta no sirva contra otro sitio.
  - Poner un tope de intentos abiertos.
  - Corregir el esquema en el plan de pruebas.

### H-11 · Informativa · Semgrep CE no parsea por completo 11 archivos C#

- **Descripción:** Semgrep 1.187.0 informa `PartialParsing` en 11 archivos. Son sintaxis recientes de C#: constructores primarios, expresiones de colección y cadenas sin procesar interpoladas. Entre ellos están `IdentityRedirectManager.cs`, `BankApiClient.cs`, `ApiDbContext.cs` y `DevelopmentSeed.cs` de la API. Las partes no parseadas no se analizaron.
- **Propuesta:** tenerlo en cuenta al leer "0 resultados". La revisión manual de esta sección cubre esos archivos.
- **Estado:** limitación de la herramienta (decisión del instructor, 2026-12-05). Se revisa al actualizar la imagen de Semgrep.

### H-12 · Informativa · El threat model 0.4 quedó atrás respecto del código

- **Descripción:** varias amenazas "Control sin prueba" o "Hueco" ya tienen control y prueba:
  - T-30: `Discovery_AdvertisesOnlyS256_AndPlainIsRejected`.
  - T-76: `InMemoryKeyRing_CookieRoundTripsAndDoesNotWriteKeys`.
  - T-77: `EphemeralKeys_DoNotWriteCertificateFiles`.
  - T-79 y T-94: `RunArguments_PublishedPorts_OnlyOnLoopback`.
  - T-93: `AccessToken_IncludesAuthTimeAmrAndAudience_AndDatabaseOmitsRefreshToken`.
  - Además, el "por verificar" de T-40 y AC-46 quedó respondido: el bloqueo frena la passkey.
  - Las páginas de la plantilla de H-01, H-03, H-05 y H-06 no están en el inventario del threat model.
- **Propuesta:** una versión 0.5 del threat model, a cargo del instructor, con estos estados y las amenazas nuevas de H-01 a H-06. Esta revisión no edita el threat model.

### Riesgos nuevos en lo agregado después del threat model

| Tarea | Qué se revisó | Resultado |
|---|---|---|
| T18b | `step_up_id` solo con `prompt=login` o `max_age`, dentro del hash de la marca, UUID canónico, solo en el access token; la API lo compara con su desafío | Sin hallazgos. Pruebas: `Authorize_WithStepUpId_CopiesItToTheAccessTokenOnly`, `Authorize_NormalSignInWithStepUpId_OmitsTheClaim`, `Authorize_StepUpIdChangedAfterSignIn_ShowsLoginAndDoesNotIssueCode`, `StepUp_WithoutChallengeId_DoesNotStartReauthentication` |
| T18c | Barra de gestión con cierre de sesión, un solo token antiforgery, redirecciones `/register` y `/security/*` a URLs fijas | Sin hallazgos propios. El enlace a `/register` expone H-05 |
| T18d | Textos en español, franja Demo, logs de la demostración, recursos estáticos | Sin hallazgos. `Stylesheet_NoExternalResources`, `Home_HasNoAbsoluteHttpSrcOrHref` y `LogSecretsTests` siguen pasando |
| T19 | Página de ataque | H-10 |
| Plantilla de Identity | Páginas que siguen activas | H-01, H-02, H-03, H-05, H-06, H-08 |

## 5. Escaneos automáticos

Los reportes crudos están en `security/reports/`, que `.gitignore` excluye (línea "security/reports/").

### 5.1 Gitleaks

| Dato | Valor |
|---|---|
| Commit revisado | `de012ca81cb096fa1bee968854c6796c61c89054` (todas las ramas, `--log-opts="--all"`) |
| Imagen | `zricethezav/gitleaks:v8.30.1@sha256:c00b6bd0aeb3071cbcb79009cb16a60dd9e0a7c60e2be9ab65d25e6bc8abbb7f` (la del hook de pre-commit, aprobada el 2026-11-30) |
| Versión | `v8.30.1` (`gitleaks version`) |
| Comando | `docker run --rm --network none -v "$PWD:/repo" … detect --source /repo --log-opts="--all" --redact --no-banner --report-format sarif\|json` |
| Alcance | 106 commits con diff, 37,27 MB. Los 24 merges no tienen diff propio con `git log -p`; su contenido está en los commits que unen |
| Resultado | Exit 0, "no leaks found". `gitleaks-history.json` = `[]` |
| Reportes | `security/reports/gitleaks-history.sarif`, `security/reports/gitleaks-history.json` |
| Clasificación | No hay resultados que clasificar |

### 5.2 Semgrep CE

| Dato | Valor |
|---|---|
| Commit revisado | `de012ca81cb096fa1bee968854c6796c61c89054` |
| Imagen | `semgrep/semgrep:1.187.0@sha256:0c8dfa7aa1ca8c50233ec9110e8cd88d139dedd603d56507493f74c6f4b3e062` (índice multiplataforma amd64 y arm64, verificado con `docker buildx imagetools inspect`; aprobada por el instructor el 2026-12-05) |
| Versión | `1.187.0` (`semgrep --version`) |
| Red | `--network none`, `--metrics=off`, `--disable-version-check`, `--oss-only`. Las reglas se leen de archivos locales |
| Corrida 1 | Sobre el repositorio, en solo lectura, con la `.semgrepignore` por defecto. 255 archivos de Git; la `.semgrepignore` por defecto saltea 139, entre ellos `tests/`. **0 resultados**, 132 reglas. Reportes: `semgrep.sarif`, `semgrep.json` |
| Corrida 2 | Sobre `git archive de012ca` con una `.semgrepignore` vacía, para incluir `tests/` (excluye `wwwroot/lib`). 395 archivos, 138 reglas, **8 resultados**, 11 avisos `PartialParsing` (H-11). Reportes: `semgrep-all.sarif`, `semgrep-all.json`, `semgrep-all.txt` |

**Archivos de reglas.** Se descargaron una sola vez el 2026-12-05 a las 18:08:30 UTC, con `curl -sSfL https://semgrep.dev/c/p/<conjunto>`, a `security/reports/rules/`.

| Conjunto | Archivo | SHA-256 | Reglas |
|---|---|---|---|
| `p/csharp` | `csharp.yml` | `112d3c3fd64f58b3cff14e4863e900dca6cfa43784f92411d1c93a25f7b62c93` | 27 |
| `p/javascript` | `javascript.yml` | `51d46dd13e59ca19d49e4e0d1152e15a08b5c67fad8b951cc1c103e5eb59e0b0` | 74 |
| `p/typescript` | `typescript.yml` | `745b13761f38588a36695be1da76b251369d4f6f61c22122a21e4386eae46b90` | 74 |
| `p/secrets` | `secrets.yml` | `64bc763d47a751a9950705cad60c4d840e598409700b2f01ab0fb249f51a880c` | 52 |

**Licencia de las reglas.** Todas las reglas descargadas declaran en `metadata.license`: "Semgrep Rules License v1.0. For more details, visit semgrep.dev/legal/rules-license". No es una licencia de código abierto. Según su resumen, permite usar las reglas para analizar código propio y restringe redistribuirlas o incluirlas en un producto o servicio; en esta revisión no se leyó el texto completo. Por eso los archivos quedan en `security/reports/rules/`, fuera de Git, y no se copian al repositorio. El motor Semgrep CE es LGPL 2.1, pero esa licencia no cubre las reglas.

**Clasificación de los 8 resultados (corrida 2).**

| # | Regla | Archivo:línea | Clasificación | Motivo |
|---|---|---|---|---|
| 1–2 | `csharp.lang.security.filesystem.unsafe-path-combine` | `tests/CryptoLab.Tests/Hosting/CryptoLabStartupTests.cs:362`, `:380` | Falso positivo | `Path.Combine` de un directorio temporal de la prueba con un nombre constante de la misma prueba. No hay entrada externa |
| 3–4 | ídem | `tests/CryptoLab.Tests/Hosting/TestHost.cs:116` (dos coincidencias) | Falso positivo | `LabKeySamples.Write`: directorio temporal y nombre de archivo de `CryptoLabStartup` (constantes) |
| 5–6 | ídem | `tests/CryptoLab.Tests/Tool/KeyFilesTests.cs:56`, `:64` | Falso positivo | Directorio de `TempDirectory` y nombres de `KeyFiles.FileNames` |
| 7–8 | `problem-based-packs.insecure-transport.js-node.bypass-tls-verification` | `tests/e2e/support/lab.ts:211`, `:251` | Aceptado | `rejectUnauthorized: false` solo en las sondas que esperan a que `127.0.0.1` y `localhost` respondan antes de la prueba. No viajan datos, y Playwright sigue validando el certificado de desarrollo (decisión de T20, commit `387959b`). En la línea 211 falta el comentario que sí tiene la 251 (regla 3 del código) |

En el código de la app (`src/`, `tools/`), Semgrep no encontró nada con estas reglas.

## 6. Reproducciones

Los hallazgos H-01 a H-04 se confirmaron con pruebas xUnit temporales que reutilizan `LockoutHost`, `WebLab` y `FakeAuthority`:

- **`R1_EnableAuthenticator_ShowsActiveSeed`**: imprimió `R1 status=OK shownLen=32 equal=True`.
- **`R2_GenerateRecoveryCodes_WithoutReauthentication`**: imprimió `R2 status=OK codes=10`.
- **`R3_ChangePassword_OldPasswordGuessesDoNotLock_AndNoReauthentication`**: imprimió `R3 accessFailed=0 lockoutEnd=` y después `R3 change status=Found newPasswordWorks=True`.
- **`R4_LoginReturnUrlWithControlCharacter`**: imprimió `R4 in=%2F%09%2Fevil.example%2Frob status=Found location=%2F%09%2Fevil.example%2Frob browserResolves=https://evil.example/rob`.
- **`R5_DownloadPersonalData_ExportsSeed`**: imprimió `R5 status=OK containsSeed=True cache=`.

Se sacaron del proyecto de pruebas antes del commit: esta revisión no agrega pruebas ni cambia código. R1, R2, R3 y R5 quedaron en `security/reports/repro/ZzReviewRepro.cs.txt`, fuera de Git, para convertirlos en casos ❌ cuando se corrijan. R4 está descrito en H-04.
