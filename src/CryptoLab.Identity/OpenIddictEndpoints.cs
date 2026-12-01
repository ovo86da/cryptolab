// Endpoints de OpenIddict: autorización con prompt=login estricto, canje, cierre y revocación (T05).
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using CryptoLab.Common;
using CryptoLab.Identity.Data;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace CryptoLab.Identity;

/// <summary>Respuestas de <c>/connect/authorize</c>, <c>/connect/token</c> y <c>/connect/endsession</c>.</summary>
public static class OpenIddictEndpoints
{
    /// <summary>
    /// Marca de la hora del desafío en la URL de regreso. Va protegida con Data Protection
    /// para que cambiarla no adelante <c>auth_time</c> (RS-14, POC 0001 comprobación 2).
    /// </summary>
    /// <summary>Nombre del parámetro con la marca en la URL de regreso a <c>/connect/authorize</c>.</summary>
    public const string ReauthenticationMarkParameter = "cryptolab_reauth";

    /// <summary>Publica los endpoints que OpenIddict deja en passthrough.</summary>
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapMethods("/connect/authorize", [HttpMethods.Get, HttpMethods.Post], (Delegate)AuthorizeAsync)
            .DisableAntiforgery();
        app.MapPost("/connect/token", (Delegate)ExchangeAsync)
            .DisableAntiforgery();
        app.MapMethods("/connect/endsession", [HttpMethods.Get, HttpMethods.Post], (Delegate)EndSessionAsync)
            .DisableAntiforgery();
    }

    private static async Task<IResult> AuthorizeAsync(HttpContext httpContext)
    {
        var request = httpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("No está la petición de autorización.");
        var time = httpContext.RequestServices.GetRequiredService<TimeProvider>();
        var protector = httpContext.RequestServices.GetRequiredService<IDataProtectionProvider>();
        var users = httpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
        var scopes = httpContext.RequestServices.GetRequiredService<IOpenIddictScopeManager>();

        var needsFresh = RequiresFreshAuthentication(request);
        var binding = ReauthenticationMark.Binding(request);
        var mark = needsFresh ? ReadMark(protector, httpContext.Request, binding) : null;
        var authTime = CryptoLabSignInManager.ReadAuthTime(httpContext.User);
        var authenticated = httpContext.User.Identity?.IsAuthenticated == true && authTime is not null;

        // El inicio de sesión anterior no cuenta: el código solo sale si auth_time es igual
        // o posterior a la marca de esta petición (RS-14). Sin marca válida se vuelve al login.
        // Una marca pedida sin sesión, dentro de su vida y con los mismos client_id,
        // redirect_uri, code_challenge, state y nonce, sigue sirviendo si la víctima entra
        // después. Eso lo cubre la API: exige un auth_time posterior a su propio desafío
        // (RS-18, oidc-client-registration.md §6).
        if (!authenticated || (needsFresh && (mark is null || authTime < mark)))
        {
            var returnUrl = needsFresh
                ? ReturnUrlWithMark(httpContext.Request, ProtectMark(protector, time, binding))
                : httpContext.Request.PathBase + httpContext.Request.Path + httpContext.Request.QueryString;
            return Results.Challenge(
                new AuthenticationProperties { RedirectUri = returnUrl.ToString() },
                [IdentityConstants.ApplicationScheme]);
        }

        var user = await users.GetUserAsync(httpContext.User);
        if (user is null)
        {
            return Results.Challenge(authenticationSchemes: [IdentityConstants.ApplicationScheme]);
        }

        var source = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new System.Security.Claims.Claim(Claims.Subject, await users.GetUserIdAsync(user)),
            new System.Security.Claims.Claim(Claims.AuthenticationTime, authTime!.Value.ToString(CultureInfo.InvariantCulture)),
            .. httpContext.User.FindAll(CryptoLabSignInManager.AmrClaim),
        ],
        authenticationType: IdentityConstants.ApplicationScheme));

        var principal = await OpenIddictServerSetup.CreatePrincipalAsync(source, request.GetScopes(), scopes);
        return Results.SignIn(principal, authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private static async Task<IResult> ExchangeAsync(HttpContext httpContext)
    {
        var request = httpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("No está la petición de token.");
        if (!request.IsAuthorizationCodeGrantType() && !request.IsRefreshTokenGrantType())
        {
            return Reject(Errors.UnsupportedGrantType);
        }

        var result = await httpContext.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        if (!result.Succeeded || result.Principal is null)
        {
            return Reject(Errors.InvalidGrant);
        }

        var time = httpContext.RequestServices.GetRequiredService<TimeProvider>();
        var options = httpContext.RequestServices.GetRequiredService<IOptions<CryptoLabOptions>>().Value;
        if (request.IsRefreshTokenGrantType()
            && OpenIddictServerSetup.RefreshExtendsPastAbsoluteLifetime(
                result.Principal,
                time,
                options.SessionAbsoluteHours))
        {
            // Un refresh token rotado seguiría vigente, pero la sesión de la web ya no (RS-19, US-13 ❌3).
            return Reject(Errors.InvalidGrant);
        }

        var users = httpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
        var subject = result.Principal.FindFirst(Claims.Subject)?.Value;
        var user = subject is null ? null : await users.FindByIdAsync(subject);
        if (user is null)
        {
            return Reject(Errors.InvalidGrant);
        }

        var scopes = httpContext.RequestServices.GetRequiredService<IOpenIddictScopeManager>();
        var principal = await OpenIddictServerSetup.CreatePrincipalAsync(
            result.Principal,
            result.Principal.GetScopes(),
            scopes);
        return Results.SignIn(principal, authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private static async Task<IResult> EndSessionAsync(HttpContext httpContext)
    {
        // OpenIddict ya rechazó un post_logout_redirect_uri que no está registrado (US-12 ❌6).
        // Aquí solo se cierra la cookie de este dispositivo (RF-21).
        await httpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        return Results.SignOut(
            authenticationSchemes: [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
    }

    /// <summary>
    /// <c>prompt=login</c> o cualquier <c>max_age</c> obligan a iniciar sesión otra vez.
    /// OpenID Connect aceptaría una autenticación dentro de la ventana de <c>max_age</c>;
    /// RS-14 pide que <c>prompt=login</c> y <c>max_age</c> sean estrictos.
    /// </summary>
    private static bool RequiresFreshAuthentication(OpenIddictRequest request) =>
        request.HasPromptValue(PromptValues.Login) || request.MaxAge is not null;

    private static string ProtectMark(IDataProtectionProvider provider, TimeProvider time, string binding)
    {
        var unix = time.GetUtcNow().ToUnixTimeSeconds();
        return ReauthenticationMark.Protect(provider, unix, binding);
    }

    private static long? ReadMark(IDataProtectionProvider provider, HttpRequest request, string binding)
    {
        if (!request.Query.TryGetValue(ReauthenticationMarkParameter, out var value))
        {
            return null;
        }

        return ReauthenticationMark.TryRead(provider, value.ToString(), binding, out var unix)
            ? unix
            : null;
    }

    private static string ReturnUrlWithMark(HttpRequest request, string mark)
    {
        var pairs = QueryHelpers.ParseQuery(request.QueryString.Value)
            .Where(pair => !pair.Key.Equals(ReauthenticationMarkParameter, StringComparison.Ordinal))
            .Select(pair => new KeyValuePair<string, string?>(pair.Key, pair.Value.ToString()))
            .Append(new KeyValuePair<string, string?>(ReauthenticationMarkParameter, mark));
        return (request.PathBase + request.Path).ToString() + QueryString.Create(pairs);
    }

    private static IResult Reject(string error) =>
        Results.Forbid(
            new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
            }),
            [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
}

/// <summary>
/// Marca de <c>prompt=login</c> y <c>max_age</c>: hora del pedido y un hash de la petición,
/// con vencimiento (RS-14, revisión de T05).
/// </summary>
internal static class ReauthenticationMark
{
    private const string Purpose = "CryptoLab.Identity.ReauthenticationMark";

    /// <summary>
    /// Cuánto puede reutilizarse la marca. El plan no lo fija. En la revisión de T05 el
    /// humano eligió 2 minutos, la ventana de la reautenticación (RS-14). No es el mismo
    /// control: allí la prueba se consume; aquí solo caduca el enlace de regreso.
    /// <c>ToTimeLimitedDataProtector</c> cuenta esa vida con <c>DateTimeOffset.UtcNow</c>,
    /// no con el <c>TimeProvider</c> de la aplicación (ASP.NET Core 10,
    /// <c>TimeLimitedDataProtector.UnprotectCore</c>).
    /// </summary>
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Hash de lo que identifica la petición de autorización. Una marca de otra petición,
    /// o una filtrada del historial con otro <c>code_challenge</c>, no coincide.
    /// </summary>
    internal static string Binding(OpenIddictRequest request) =>
        Binding(request.ClientId, request.RedirectUri, request.CodeChallenge, request.State, request.Nonce);

    internal static string Binding(
        string? clientId,
        string? redirectUri,
        string? codeChallenge,
        string? state,
        string? nonce)
    {
        var material = string.Join(
            '\u001f',
            clientId ?? "",
            redirectUri ?? "",
            codeChallenge ?? "",
            state ?? "",
            nonce ?? "");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material)));
    }

    internal static string Protect(IDataProtectionProvider provider, long unixSeconds, string binding)
    {
        var payload = string.Create(CultureInfo.InvariantCulture, $"{unixSeconds}.{binding}");
        return Protector(provider).Protect(payload, Lifetime);
    }

    /// <summary>
    /// Marca ya vencida, para la prueba. El reloj de la aplicación no mueve el vencimiento
    /// de Data Protection, que compara contra <c>DateTimeOffset.UtcNow</c>.
    /// </summary>
    internal static string ProtectExpired(IDataProtectionProvider provider, long unixSeconds, string binding)
    {
        var payload = string.Create(CultureInfo.InvariantCulture, $"{unixSeconds}.{binding}");
        return Protector(provider).Protect(payload, DateTimeOffset.UtcNow.AddMinutes(-1));
    }

    internal static bool TryRead(IDataProtectionProvider provider, string protectedMark, string binding, out long unixSeconds)
    {
        unixSeconds = 0;
        try
        {
            var raw = Protector(provider).Unprotect(protectedMark, out _);
            var separator = raw.IndexOf('.');
            if (separator <= 0
                || !long.TryParse(raw[..separator], NumberStyles.Integer, CultureInfo.InvariantCulture, out unixSeconds))
            {
                return false;
            }

            var actual = Encoding.UTF8.GetBytes(raw[(separator + 1)..]);
            var expected = Encoding.UTF8.GetBytes(binding);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (CryptographicException)
        {
            // Alterada o vencida: no es una hora de este pedido (US-05 ❌8).
            return false;
        }
    }

    private static ITimeLimitedDataProtector Protector(IDataProtectionProvider provider) =>
        provider.CreateProtector(Purpose).ToTimeLimitedDataProtector();
}
