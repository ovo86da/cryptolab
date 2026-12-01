// Endpoints de OpenIddict: autorización con prompt=login estricto, canje, cierre y revocación (T05).
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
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
    public const string ReauthenticationMark = "cryptolab_reauth";

    private const string MarkPurpose = "CryptoLab.Identity.ReauthenticationMark";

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
        var mark = needsFresh ? ReadMark(protector, httpContext.Request) : null;
        var authTime = CryptoLabSignInManager.ReadAuthTime(httpContext.User);
        var authenticated = httpContext.User.Identity?.IsAuthenticated == true && authTime is not null;

        // El inicio de sesión anterior no cuenta: el código solo sale si auth_time es igual
        // o posterior a la marca del pedido (RS-14). Sin marca válida se vuelve al login,
        // también si alguien la altera.
        if (!authenticated || (needsFresh && (mark is null || authTime < mark)))
        {
            var returnUrl = needsFresh
                ? ReturnUrlWithMark(httpContext.Request, ProtectMark(protector, time))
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

    private static bool RequiresFreshAuthentication(OpenIddictRequest request) =>
        request.HasPromptValue(PromptValues.Login) || request.MaxAge is not null;

    private static string ProtectMark(IDataProtectionProvider provider, TimeProvider time)
    {
        var unix = time.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return provider.CreateProtector(MarkPurpose).Protect(unix);
    }

    private static long? ReadMark(IDataProtectionProvider provider, HttpRequest request)
    {
        if (!request.Query.TryGetValue(ReauthenticationMark, out var value))
        {
            return null;
        }

        try
        {
            var raw = provider.CreateProtector(MarkPurpose).Unprotect(value.ToString());
            return long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unix)
                ? unix
                : null;
        }
        catch (CryptographicException)
        {
            // Marca alterada: no es una hora de desafío (US-05 ❌8).
            return null;
        }
    }

    private static string ReturnUrlWithMark(HttpRequest request, string mark)
    {
        var pairs = QueryHelpers.ParseQuery(request.QueryString.Value)
            .Where(pair => !pair.Key.Equals(ReauthenticationMark, StringComparison.Ordinal))
            .Select(pair => new KeyValuePair<string, string?>(pair.Key, pair.Value.ToString()))
            .Append(new KeyValuePair<string, string?>(ReauthenticationMark, mark));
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
