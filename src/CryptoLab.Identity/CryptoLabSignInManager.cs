// Inicio de sesión del servidor de identidad: amr, auth_time y contraseña que no entra sola (T04, T07).
// Un replay de passkey sin la cookie del challenge no abre sesión (T08, US-02 ❌4).
// Un challenge ya usado tampoco, aunque se reenvíe esa cookie (US-02 ❌8).
// La reautenticación (T09) reserva el challenge de la passkey antes de verificar y
// guarda el signCount. El TOTP de un solo uso está en ReplayResistantTotpProvider.
// No abre otra sesión: auth_time seguiría siendo el del inicio (US-05 ❌9).
// Cada inicio, fallo y bloqueo queda en la auditoría, sin el secreto (T11, RS-38, RS-39).
// Cada inicio lleva un id de sesión al azar, al que se liga la reautenticación (S04, RS-14).
using System.Buffers.Text;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using CryptoLab.Identity.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CryptoLab.Identity;

/// <summary>
/// <see cref="SignInManager{TUser}"/> de CryptoLab. Fija <c>amr</c> en un inicio con passkey,
/// guarda <c>auth_time</c> como claim de la cookie y hace que el bloqueo cubra la passkey
/// y el código de recuperación.
/// </summary>
/// <remarks>
/// Identity marca el inicio con passkey como <c>amr = pwd</c> (<c>SignInOrTwoFactorAsync</c>,
/// .NET 10) y <c>RefreshSignInAsync</c> conserva solo el primer <c>amr</c>. Con
/// <c>ValidationInterval = 0</c> el sello reescribe el principal en cada petición y
/// <c>IssuedUtc</c> pasa a ser "ahora", así que no sirve como hora de autenticación
/// (RS-14, RS-22, POC 0001 comprobación 2).
/// </remarks>
public sealed class CryptoLabSignInManager : SignInManager<ApplicationUser>
{
    /// <summary>Claim con la hora del inicio de sesión, en segundos Unix.</summary>
    public const string AuthTimeClaim = "auth_time";

    /// <summary>Claim del método de autenticación (RFC 8176).</summary>
    public const string AmrClaim = "amr";

    /// <summary>
    /// Passkey: prueba de posesión de una clave protegida por hardware (RFC 8176 §2).
    /// El diseño lo elige porque el RFC no tiene un valor para passkeys.
    /// </summary>
    public const string PasskeyAmr = "hwk";

    /// <summary>
    /// Claim con el id al azar de esta sesión del servidor de identidad. Solo vive en la
    /// cookie: los tokens se arman claim por claim y no lo llevan.
    /// </summary>
    /// <remarks>
    /// La reautenticación queda ligada a este id (RS-14, H-18, T-100). El id de usuario no
    /// basta: otra sesión del mismo usuario, la de quien robó una cookie antes, gastaría la
    /// reautenticación que la víctima hizo en la suya (US-05 ❌11).
    /// </remarks>
    public const string SessionIdClaim = "cryptolab_session";

    /// <summary>
    /// Bytes al azar del id de sesión: 128 bits, el mínimo de entropía que pide la OWASP
    /// Session Management Cheat Sheet para un identificador de sesión.
    /// </summary>
    public const int SessionIdBytes = 16;

    private readonly TimeProvider _time;

    private readonly ConsumedPasskeyChallenges _consumedChallenges;

    private readonly SecurityAudit _audit;

    // Vale solo para la petición actual: el manager es scoped.
    private bool _passkeySignIn;

    private IReadOnlyList<Claim>? _claimsToPreserve;

    /// <summary>Crea el manager. <paramref name="time"/> es el reloj inyectado, también en las pruebas.</summary>
    public CryptoLabSignInManager(
        UserManager<ApplicationUser> userManager,
        IHttpContextAccessor contextAccessor,
        IUserClaimsPrincipalFactory<ApplicationUser> claimsFactory,
        IOptions<IdentityOptions> optionsAccessor,
        ILogger<SignInManager<ApplicationUser>> logger,
        IAuthenticationSchemeProvider schemes,
        IUserConfirmation<ApplicationUser> confirmation,
        TimeProvider time,
        ConsumedPasskeyChallenges consumedChallenges,
        SecurityAudit audit)
        : base(userManager, contextAccessor, claimsFactory, optionsAccessor, logger, schemes, confirmation)
    {
        _time = time;
        _consumedChallenges = consumedChallenges;
        _audit = audit;
    }

    /// <summary>Lee el id de la sesión de la cookie. Devuelve null si falta.</summary>
    public static string? ReadSessionId(ClaimsPrincipal? principal)
    {
        var value = principal?.FindFirst(SessionIdClaim)?.Value;
        return string.IsNullOrEmpty(value) ? null : value;
    }

    /// <summary>Lee <c>auth_time</c> de la cookie. Devuelve null si falta o no es un entero.</summary>
    public static long? ReadAuthTime(ClaimsPrincipal? principal)
    {
        var value = principal?.FindFirst(AuthTimeClaim)?.Value;
        return long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unix)
            ? unix
            : null;
    }

    /// <summary>
    /// El navegador nunca queda "recordado". Una cookie de ese esquema abriría sesión solo con la contraseña.
    /// </summary>
    /// <remarks>
    /// Protege RF-07. Identity, en <c>PasswordSignInAsync</c>, si
    /// <c>IsTwoFactorClientRememberedAsync</c> es verdadero firma la cookie de aplicación
    /// sin pedir el TOTP. Devolver falso también anula una cookie
    /// <c>__Host-cryptolab-idp-2fa-remember</c> emitida antes (US-01 ❌3).
    /// </remarks>
    public override Task<bool> IsTwoFactorClientRememberedAsync(ApplicationUser user) =>
        Task.FromResult(false);

    /// <summary>
    /// Busca la cuenta y, si no está, registra "usuario desconocido".
    /// El texto escrito no entra al log ni a la auditoría: puede ser una contraseña (RS-39, US-01 ❌7).
    /// </summary>
    public override async Task<SignInResult> PasswordSignInAsync(
        string userName,
        string password,
        bool isPersistent,
        bool lockoutOnFailure)
    {
        var user = await UserManager.FindByNameAsync(userName);
        if (user is null)
        {
            await _audit.RecordAsync(new AuditEntry(
                SecurityAudit.SignInFailed,
                SecurityAudit.Failure,
                UserId: null,
                Subject: SecurityAudit.UnknownUser,
                Method: SecurityAudit.MethodPassword));
            return SignInResult.Failed;
        }

        return await PasswordSignInAsync(user, password, isPersistent, lockoutOnFailure);
    }

    /// <inheritdoc />
    public override async Task<SignInResult> PasswordSignInAsync(
        ApplicationUser user,
        string password,
        bool isPersistent,
        bool lockoutOnFailure)
    {
        SignInResult result;
        if (await UserManager.GetTwoFactorEnabledAsync(user))
        {
            result = await base.PasswordSignInAsync(user, password, isPersistent, lockoutOnFailure);
        }
        else
        {
            // Sin TOTP la contraseña no abre sesión (RF-07, RF-12). CheckPasswordSignInAsync
            // reinicia el bloqueo cuando el segundo factor no está activo; aquí no, porque
            // acertar la contraseña todavía no es un inicio (pregunta 6, nota de T06).
            var blocked = await PreSignInCheck(user);
            if (blocked is not null)
            {
                result = blocked;
            }
            else if (!await UserManager.CheckPasswordAsync(user, password))
            {
                result = await CountFailureAsync(user, lockoutOnFailure);
            }
            else
            {
                await TotpEnrollment.SignInAsync(Context, await UserManager.GetUserIdAsync(user));
                result = CryptoLabSignInResult.EnrollmentRequired;
            }
        }

        // La contraseña correcta que solo abre el TOTP o la activación todavía no es un inicio.
        await RecordSignInAsync(user.Id, result, SecurityAudit.MethodPassword);
        return result;
    }

    /// <summary>
    /// Cierra la activación: reinicia la escala de bloqueo y abre la sesión con <c>amr = mfa</c>.
    /// El sello ya cambió en esta petición; la cookie sale después, así que no hace falta
    /// <see cref="RefreshSignInAsync"/> (a diferencia de la página de gestión, POC S4).
    /// </summary>
    public async Task FinishPasswordAndTotpSignInAsync(ApplicationUser user)
    {
        await Context.SignOutAsync(TotpEnrollment.Scheme);
        await ResetLockout(user);
        await SignInWithClaimsAsync(
            user,
            new AuthenticationProperties(),
            [new Claim(AmrClaim, "mfa")]);
        await _audit.RecordAsync(new AuditEntry(
            SecurityAudit.SignIn,
            SecurityAudit.Success,
            user.Id,
            Method: SecurityAudit.MethodTotp));
    }

    /// <summary>
    /// Un código TOTP inválido en la activación. El inicio de sesión ya suma en
    /// <c>TwoFactorAuthenticatorSignInAsync</c>; esta vía no pasa por ahí (nota de T06, US-24 ❌5).
    /// </summary>
    public async Task<SignInResult> RecordTotpFailureAsync(ApplicationUser user)
    {
        var result = await CountFailureAsync(user, lockoutOnFailure: true);
        await RecordSignInAsync(user.Id, result, SecurityAudit.MethodTotp);
        return result;
    }

    /// <summary>
    /// Comprueba la contraseña actual en una página de la cuenta (cambiar la contraseña) y
    /// cuenta el fallo para el bloqueo.
    /// </summary>
    /// <remarks>
    /// <c>ChangePasswordAsync</c> y <c>CheckPasswordAsync</c> de Identity no llaman a
    /// <c>AccessFailedAsync</c>: con una sesión robada se podían probar contraseñas sin
    /// límite desde la página de cambio (H-03, RS-04). Con la cuenta bloqueada ni siquiera
    /// se compara: tampoco vale la correcta, igual que en el inicio de sesión.
    /// </remarks>
    public async Task<SignInResult> CheckCurrentPasswordAsync(ApplicationUser user, string? password)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (await IsLockedOut(user))
        {
            return await LockedOut(user);
        }

        if (string.IsNullOrEmpty(password) || !await UserManager.CheckPasswordAsync(user, password))
        {
            Logger.LogWarning("Cambio de contraseña rechazado: la contraseña actual no coincide.");
            return await CountFailureAsync(user, lockoutOnFailure: true);
        }

        return SignInResult.Success;
    }

    /// <summary>Valida el TOTP sin dejar la cookie que se salta el segundo factor.</summary>
    /// <remarks>
    /// El parámetro <paramref name="rememberClient"/> se ignora: la página ya no lo ofrece (RF-07).
    /// El código no se registra (RS-39).
    /// </remarks>
    public override async Task<SignInResult> TwoFactorAuthenticatorSignInAsync(
        string code,
        bool isPersistent,
        bool rememberClient)
    {
        var user = await GetTwoFactorAuthenticationUserAsync();
        var result = await base.TwoFactorAuthenticatorSignInAsync(code, isPersistent, rememberClient: false);
        var userId = user is null ? null : await UserManager.GetUserIdAsync(user);
        await RecordSignInAsync(userId, result, SecurityAudit.MethodTotp);
        return result;
    }

    /// <inheritdoc />
    public override async Task<SignInResult> PasskeySignInAsync(string credentialJson)
    {
        // La bandera se ve en SignInWithClaimsAsync, que es el único punto público
        // por el que pasa el amr = pwd que pone Identity.
        // T06: PasskeySignInCoreAsync de Identity 10.0 llama a PreSignInCheck después de
        // la aserción, y PreSignInCheck rechaza IsLockedOut. No hace falta otro chequeo.
        // Una cuenta bloqueada no entra con passkey (pregunta 18, RS-04, RS-59).
        // Solo el prefijo del id: el JSON trae el challenge y la firma (RS-39).
        var prefix = SecurityAudit.CredentialPrefixFromJson(credentialJson);
        _passkeySignIn = true;
        try
        {
            // La cookie de estado es un ticket: borrarla no impide volver a presentarla.
            // El challenge se reserva antes de verificar, en el mismo paso (RS-12, US-02 ❌8).
            // Si la verificación falla, la reserva se queda: el challenge es de un solo uso.
            if (!_consumedChallenges.TryReserve(credentialJson))
            {
                Logger.LogWarning("Inicio con passkey rechazado: el challenge ya se usó.");
                await RecordSignInAsync(null, SignInResult.Failed, SecurityAudit.MethodPasskey, prefix);
                return SignInResult.Failed;
            }

            var result = await base.PasskeySignInAsync(credentialJson);
            var userId = result.Succeeded ? UserManager.GetUserId(Context.User) : null;
            await RecordSignInAsync(userId, result, SecurityAudit.MethodPasskey, prefix);
            return result;
        }
        catch (InvalidOperationException exception)
            when (exception.Message.StartsWith("No passkey assertion is underway", StringComparison.Ordinal))
        {
            // Solo falta la cookie del challenge: Identity lanza en vez de devolver un fallo
            // (PerformPasskeyAssertionAsync). Otra InvalidOperationException sigue subiendo.
            // El mensaje no lleva la credencial ni la cookie (RS-39, US-02 ❌4).
            Logger.LogWarning("Inicio con passkey rechazado: no hay ceremonia en curso.");
            await RecordSignInAsync(null, SignInResult.Failed, SecurityAudit.MethodPasskey, prefix);
            return SignInResult.Failed;
        }
        finally
        {
            _passkeySignIn = false;
        }
    }

    /// <inheritdoc />
    public override async Task<SignInResult> TwoFactorRecoveryCodeSignInAsync(string recoveryCode)
    {
        // Identity no cuenta estos fallos ni mira el bloqueo antes de canjear el código
        // (TwoFactorRecoveryCodeSignInCoreAsync, .NET 10). RS-04 sí: el fallo suma, y un
        // código correcto no entra mientras la cuenta está bloqueada.
        var user = await GetTwoFactorAuthenticationUserAsync();
        var userId = user is null ? null : await UserManager.GetUserIdAsync(user);
        if (user is not null && await IsLockedOut(user))
        {
            var locked = await LockedOut(user);
            await RecordSignInAsync(userId, locked, SecurityAudit.MethodRecoveryCode);
            return locked;
        }

        var result = await base.TwoFactorRecoveryCodeSignInAsync(recoveryCode);
        if (!(result.Succeeded || result.IsLockedOut || user is null))
        {
            var increment = await UserManager.AccessFailedAsync(user!);
            if (!increment.Succeeded || await IsLockedOut(user!))
            {
                result = increment.Succeeded ? await LockedOut(user!) : SignInResult.Failed;
            }
        }

        // El código no entra al log (RS-39). El método sí, porque RS-38 pide con qué se entró.
        await RecordSignInAsync(userId, result, SecurityAudit.MethodRecoveryCode);
        return result;
    }

    /// <summary>
    /// Anota el inicio, el fallo y, si corresponde, el bloqueo. No anota el paso intermedio
    /// en el que la contraseña fue bien y todavía falta el TOTP o activarlo.
    /// </summary>
    private async Task RecordSignInAsync(
        string? userId,
        SignInResult result,
        string method,
        string? credentialIdPrefix = null)
    {
        if (result is CryptoLabSignInResult { RequiresTotpEnrollment: true } || result.RequiresTwoFactor)
        {
            return;
        }

        if (result.Succeeded)
        {
            await _audit.RecordAsync(new AuditEntry(
                SecurityAudit.SignIn,
                SecurityAudit.Success,
                userId,
                Method: method,
                CredentialIdPrefix: credentialIdPrefix));
            return;
        }

        await _audit.RecordAsync(new AuditEntry(
            SecurityAudit.SignInFailed,
            SecurityAudit.Failure,
            userId,
            Method: method,
            CredentialIdPrefix: credentialIdPrefix));
        if (result.IsLockedOut)
        {
            await _audit.RecordAsync(new AuditEntry(
                SecurityAudit.Lockout,
                SecurityAudit.Failure,
                userId,
                Method: method));
        }
    }

    /// <summary>
    /// Comprueba una passkey de quien ya tiene sesión. No firma la cookie de aplicación:
    /// un inicio nuevo pondría <c>auth_time</c> en este instante (RS-14, US-05 ❌9).
    /// </summary>
    /// <remarks>
    /// La aserción tiene que ser del mismo usuario. Si no, quien robó la sesión se
    /// reautentica con su propia passkey (RS-14). El challenge se reserva antes de
    /// verificar, igual que en el inicio: la cookie se puede reenviar mientras viva
    /// y, con <c>signCount</c> 0, el contador no frena ese replay (US-02 ❌8).
    /// </remarks>
    public async Task<SignInResult> ReauthenticateWithPasskeyAsync(ApplicationUser user, string credentialJson)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (await IsLockedOut(user))
        {
            return await LockedOut(user);
        }

        // Un POST capturado no puede abrir otra prueba durante la vida de la cookie
        // (RS-14). No suma al bloqueo: reenviarlo a propósito bloquearía la cuenta.
        if (!_consumedChallenges.TryReserve(credentialJson))
        {
            Logger.LogWarning("Reautenticación con passkey rechazada: el challenge ya se usó.");
            return SignInResult.Failed;
        }

        PasskeyAssertionResult<ApplicationUser> assertion;
        try
        {
            assertion = await PerformPasskeyAssertionAsync(credentialJson);
        }
        catch (InvalidOperationException exception)
            when (exception.Message.StartsWith("No passkey assertion is underway", StringComparison.Ordinal))
        {
            // Falta la cookie del challenge. No se registra el JSON (RS-39).
            // La reserva, si el JSON traía challenge, se queda (un solo uso).
            Logger.LogWarning("Reautenticación con passkey rechazada: no hay ceremonia en curso.");
            return await CountFailureAsync(user, lockoutOnFailure: true);
        }

        if (!assertion.Succeeded)
        {
            Logger.LogWarning("Reautenticación con passkey rechazada.");
            return await CountFailureAsync(user, lockoutOnFailure: true);
        }

        var assertedId = await UserManager.GetUserIdAsync(assertion.User);
        if (!string.Equals(assertedId, user.Id, StringComparison.Ordinal))
        {
            // La passkey es de otra cuenta. El fallo cuenta para quien tiene la sesión.
            Logger.LogWarning("Reautenticación con passkey rechazada: la credencial es de otro usuario.");
            return await CountFailureAsync(user, lockoutOnFailure: true);
        }

        // PasskeySignInCoreAsync guarda el signCount que trae el handler. Sin esto, el
        // autenticador ya avanzó y el registro sigue en el valor anterior (.NET 10).
        var saved = await UserManager.AddOrUpdatePasskeyAsync(assertion.User, assertion.Passkey);
        if (!saved.Succeeded)
        {
            Logger.LogWarning("Reautenticación con passkey rechazada: no se guardó el contador de firmas.");
            return SignInResult.Failed;
        }

        return SignInResult.Success;
    }

    /// <summary>
    /// Contraseña más TOTP, o contraseña más un código de recuperación. Ninguno de los
    /// dos códigos se acepta solo, y sin la contraseña no se canjean (RF-20, US-05 ❌5).
    /// </summary>
    /// <remarks>
    /// Un fallo suma en el mismo contador que el inicio (RS-15). Acertar no reinicia la
    /// escala: eso lo hace el inicio de sesión, no esta prueba (pregunta 6).
    /// </remarks>
    public async Task<SignInResult> ReauthenticateWithPasswordAsync(
        ApplicationUser user,
        string? password,
        string? authenticatorCode,
        string? recoveryCode)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (await IsLockedOut(user))
        {
            return await LockedOut(user);
        }

        var totp = Digits(authenticatorCode);
        var recovery = Compact(recoveryCode);
        if (string.IsNullOrWhiteSpace(password))
        {
            // Verificar el TOTP o canjear el código los gastaría sin la contraseña
            // (US-05 ❌5, RS-06, RS-09).
            if (totp.Length > 0 || recovery.Length > 0)
            {
                Logger.LogWarning("Reautenticación rechazada: el código llegó sin contraseña.");
                return await CountFailureAsync(user, lockoutOnFailure: true);
            }

            return SignInResult.Failed;
        }

        if (!await UserManager.CheckPasswordAsync(user, password))
        {
            Logger.LogWarning("Reautenticación rechazada: la contraseña no coincide.");
            return await CountFailureAsync(user, lockoutOnFailure: true);
        }

        if (totp.Length > 0)
        {
            var valid = await UserManager.VerifyTwoFactorTokenAsync(
                user,
                UserManager.Options.Tokens.AuthenticatorTokenProvider,
                totp);
            if (!valid)
            {
                // El mismo código del inicio ya quedó anotado: hace falta el paso siguiente (US-05 ❌6).
                Logger.LogWarning("Reautenticación rechazada: el TOTP no sirve.");
                return await CountFailureAsync(user, lockoutOnFailure: true);
            }

            return SignInResult.Success;
        }

        if (recovery.Length > 0)
        {
            var redeemed = await UserManager.RedeemTwoFactorRecoveryCodeAsync(user, recovery);
            if (!redeemed.Succeeded)
            {
                Logger.LogWarning("Reautenticación rechazada: el código de recuperación no sirve.");
                return await CountFailureAsync(user, lockoutOnFailure: true);
            }

            return SignInResult.Success;
        }

        Logger.LogWarning("Reautenticación rechazada: la contraseña llegó sin el segundo factor.");
        return await CountFailureAsync(user, lockoutOnFailure: true);
    }

    /// <inheritdoc />
    public override async Task RefreshSignInAsync(ApplicationUser user)
    {
        // Renovar la cookie después de cambiar el sello no es un inicio nuevo.
        // Si aquí se escribiera auth_time = ahora, una página que cambia el sello
        // adelantaría la hora y una reautenticación vieja parecería reciente (US-05 ❌9).
        var current = await Context.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        _claimsToPreserve = current.Succeeded
            ? CopyAuthenticationClaims(current.Principal)
            : null;
        try
        {
            await base.RefreshSignInAsync(user);
        }
        finally
        {
            _claimsToPreserve = null;
        }
    }

    /// <inheritdoc />
    protected override async Task ResetLockout(ApplicationUser user)
    {
        await base.ResetLockout(user);
        if (UserManager is CryptoLabUserManager users)
        {
            // El inicio exitoso es el que vuelve a empezar la escala de 1, 5, 15 y 60 minutos.
            // Acertar la contraseña cuando todavía falta el TOTP no pasa por aquí (pregunta 6).
            var reset = await users.ResetLockoutCountAsync(user);
            if (!reset.Succeeded)
            {
                throw new InvalidOperationException(string.Join(' ', reset.Errors.Select(error => error.Code)));
            }
        }
    }

    /// <inheritdoc />
    public override async Task SignInWithClaimsAsync(
        ApplicationUser user,
        AuthenticationProperties? authenticationProperties,
        IEnumerable<Claim> additionalClaims)
    {
        var claims = additionalClaims.ToList();
        if (_claimsToPreserve is not null)
        {
            claims.RemoveAll(claim => claim.Type is AuthTimeClaim or AmrClaim or SessionIdClaim);
            claims.AddRange(_claimsToPreserve);
        }
        else
        {
            if (_passkeySignIn)
            {
                claims.RemoveAll(claim => claim.Type == AmrClaim);
                claims.Add(new Claim(AmrClaim, PasskeyAmr));
                // Identity no llama a ResetLockout en el camino de la passkey (entra por
                // SignInOrTwoFactorAsync con bypassTwoFactor). Sin esto, los fallos viejos
                // se suman y la escala de quien entra siempre con passkey no vuelve a
                // empezar (pregunta 6).
                await ResetLockout(user);
            }

            claims.RemoveAll(claim => claim.Type is AuthTimeClaim or SessionIdClaim);
            claims.Add(new Claim(
                AuthTimeClaim,
                _time.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
                ClaimValueTypes.Integer64));
            // Un inicio nuevo es otra sesión: una reautenticación de la anterior no le sirve (RS-14).
            claims.Add(new Claim(
                SessionIdClaim,
                Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(SessionIdBytes))));
        }

        await base.SignInWithClaimsAsync(user, authenticationProperties, claims);
    }

    /// <summary>
    /// Conserva <c>amr</c>, <c>auth_time</c> y el id de sesión cuando el validador del sello arma un principal nuevo.
    /// </summary>
    /// <remarks>
    /// Sin esto, cada petición (ValidationInterval = 0) pierde el método y la hora. El comentario
    /// del propio validador dice que se pierde el método de autenticación (RS-14, RS-22).
    /// </remarks>
    public static Task PreserveAuthenticationClaims(SecurityStampRefreshingPrincipalContext context)
    {
        if (context.NewPrincipal?.Identity is ClaimsIdentity identity)
        {
            foreach (var claim in CopyAuthenticationClaims(context.CurrentPrincipal))
            {
                identity.AddClaim(claim);
            }
        }

        return Task.CompletedTask;
    }

    private async Task<SignInResult> CountFailureAsync(ApplicationUser user, bool lockoutOnFailure)
    {
        if (!lockoutOnFailure)
        {
            return SignInResult.Failed;
        }

        var increment = await UserManager.AccessFailedAsync(user);
        if (!increment.Succeeded || await IsLockedOut(user))
        {
            return increment.Succeeded ? await LockedOut(user) : SignInResult.Failed;
        }

        return SignInResult.Failed;
    }

    private static string Digits(string? value) =>
        Compact(value).Replace("-", "", StringComparison.Ordinal);

    private static string Compact(string? value) =>
        (value ?? "").Replace(" ", "", StringComparison.Ordinal).Trim();

    private static List<Claim> CopyAuthenticationClaims(ClaimsPrincipal? principal) =>
        principal?.Claims
            .Where(claim => claim.Type is AuthTimeClaim or AmrClaim or SessionIdClaim)
            .Select(claim => new Claim(claim.Type, claim.Value, claim.ValueType))
            .ToList()
        ?? [];
}
