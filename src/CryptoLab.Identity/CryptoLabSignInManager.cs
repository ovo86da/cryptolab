// Inicio de sesión del servidor de identidad: amr, auth_time y contraseña que no entra sola (T04, T07).
// Un replay de passkey sin la cookie del challenge no abre sesión (T08, US-02 ❌4).
// Un challenge ya usado tampoco, aunque se reenvíe esa cookie (US-02 ❌8).
// La reautenticación llega en T09. El TOTP de un solo uso está en ReplayResistantTotpProvider.
using System.Globalization;
using System.Security.Claims;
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

    private readonly TimeProvider _time;

    private readonly ConsumedPasskeyChallenges _consumedChallenges;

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
        ConsumedPasskeyChallenges consumedChallenges)
        : base(userManager, contextAccessor, claimsFactory, optionsAccessor, logger, schemes, confirmation)
    {
        _time = time;
        _consumedChallenges = consumedChallenges;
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

    /// <summary>Valida el TOTP sin dejar la cookie que se salta el segundo factor.</summary>
    /// <remarks>El parámetro <paramref name="rememberClient"/> se ignora: la página ya no lo ofrece (RF-07).</remarks>
    public override Task<SignInResult> TwoFactorAuthenticatorSignInAsync(
        string code,
        bool isPersistent,
        bool rememberClient) =>
        base.TwoFactorAuthenticatorSignInAsync(code, isPersistent, rememberClient: false);

    /// <inheritdoc />
    public override async Task<SignInResult> PasswordSignInAsync(
        ApplicationUser user,
        string password,
        bool isPersistent,
        bool lockoutOnFailure)
    {
        if (await UserManager.GetTwoFactorEnabledAsync(user))
        {
            return await base.PasswordSignInAsync(user, password, isPersistent, lockoutOnFailure);
        }

        // Sin TOTP la contraseña no abre sesión (RF-07, RF-12). CheckPasswordSignInAsync
        // reinicia el bloqueo cuando el segundo factor no está activo; aquí no, porque
        // acertar la contraseña todavía no es un inicio (pregunta 6, nota de T06).
        var blocked = await PreSignInCheck(user);
        if (blocked is not null)
        {
            return blocked;
        }

        if (!await UserManager.CheckPasswordAsync(user, password))
        {
            return await CountFailureAsync(user, lockoutOnFailure);
        }

        await TotpEnrollment.SignInAsync(Context, await UserManager.GetUserIdAsync(user));
        return CryptoLabSignInResult.EnrollmentRequired;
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
    }

    /// <summary>
    /// Un código TOTP inválido en la activación. El inicio de sesión ya suma en
    /// <c>TwoFactorAuthenticatorSignInAsync</c>; esta vía no pasa por ahí (nota de T06, US-24 ❌5).
    /// </summary>
    public async Task<SignInResult> RecordTotpFailureAsync(ApplicationUser user) =>
        await CountFailureAsync(user, lockoutOnFailure: true);

    /// <inheritdoc />
    public override async Task<SignInResult> PasskeySignInAsync(string credentialJson)
    {
        // La bandera se ve en SignInWithClaimsAsync, que es el único punto público
        // por el que pasa el amr = pwd que pone Identity.
        // T06: PasskeySignInCoreAsync de Identity 10.0 llama a PreSignInCheck después de
        // la aserción, y PreSignInCheck rechaza IsLockedOut. No hace falta otro chequeo.
        // Una cuenta bloqueada no entra con passkey (pregunta 18, RS-04, RS-59).
        _passkeySignIn = true;
        try
        {
            // La cookie de estado es un ticket: borrarla no impide volver a presentarla.
            // El challenge, una vez usado, queda anotado (RS-12, US-02 ❌8).
            if (_consumedChallenges.WasUsed(credentialJson))
            {
                Logger.LogWarning("Inicio con passkey rechazado: el challenge ya se usó.");
                return SignInResult.Failed;
            }

            var result = await base.PasskeySignInAsync(credentialJson);
            if (result.Succeeded)
            {
                _consumedChallenges.Remember(credentialJson);
            }

            return result;
        }
        catch (InvalidOperationException exception)
            when (exception.Message.StartsWith("No passkey assertion is underway", StringComparison.Ordinal))
        {
            // Solo falta la cookie del challenge: Identity lanza en vez de devolver un fallo
            // (PerformPasskeyAssertionAsync). Otra InvalidOperationException sigue subiendo.
            // El mensaje no lleva la credencial ni la cookie (RS-39, US-02 ❌4).
            Logger.LogWarning("Inicio con passkey rechazado: no hay ceremonia en curso.");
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
        if (user is not null && await IsLockedOut(user))
        {
            return await LockedOut(user);
        }

        var result = await base.TwoFactorRecoveryCodeSignInAsync(recoveryCode);
        if (result.Succeeded || result.IsLockedOut || user is null)
        {
            return result;
        }

        var increment = await UserManager.AccessFailedAsync(user);
        if (!increment.Succeeded || await IsLockedOut(user))
        {
            return increment.Succeeded ? await LockedOut(user) : SignInResult.Failed;
        }

        return result;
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
            claims.RemoveAll(claim => claim.Type is AuthTimeClaim or AmrClaim);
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

            claims.RemoveAll(claim => claim.Type == AuthTimeClaim);
            claims.Add(new Claim(
                AuthTimeClaim,
                _time.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
                ClaimValueTypes.Integer64));
        }

        await base.SignInWithClaimsAsync(user, authenticationProperties, claims);
    }

    /// <summary>
    /// Conserva <c>amr</c> y <c>auth_time</c> cuando el validador del sello arma un principal nuevo.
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

    private static List<Claim> CopyAuthenticationClaims(ClaimsPrincipal? principal) =>
        principal?.Claims
            .Where(claim => claim.Type is AuthTimeClaim or AmrClaim)
            .Select(claim => new Claim(claim.Type, claim.Value, claim.ValueType))
            .ToList()
        ?? [];
}
