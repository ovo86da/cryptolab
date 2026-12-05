// Cookie de quien escribió bien la contraseña y todavía no tiene TOTP (T07, RF-12).
using System.Security.Claims;
using CryptoLab.Common;
using CryptoLab.Identity.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;

namespace CryptoLab.Identity;

/// <summary>Marca, sin sesión, a quien debe activar el TOTP antes de usar la app.</summary>
/// <remarks>
/// Dura 5 minutos, el mismo valor que la cookie de usuario del segundo factor
/// (<c>AddTwoFactorUserIdCookie</c>, ASP.NET Core Identity 10.0.15). No es una sesión:
/// las páginas con <c>[Authorize]</c> no la aceptan (US-24 ❌6).
/// </remarks>
public static class TotpEnrollment
{
    /// <summary>Esquema de autenticación de la marca. No es el de la sesión.</summary>
    public const string Scheme = "CryptoLab.TotpEnrollment";

    /// <summary>
    /// Cookie <c>__Host-</c>: Secure, Path=/ y sin Domain, para no mezclarse con otro
    /// componente en localhost (RS-21).
    /// </summary>
    public const string CookieName = "__Host-cryptolab-idp-enroll";

    /// <summary>Diez códigos, los de RF-12. Se muestran una sola vez y se guardan con hash.</summary>
    public const int RecoveryCodeCount = 10;

    /// <summary>
    /// Vida de la marca. Identity fija 5 minutos en <c>AddTwoFactorUserIdCookie</c>
    /// (ASP.NET Core 10.0.15): el mismo margen para terminar la activación.
    /// </summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    /// <summary>Deja la marca con el id del usuario. No escribe la cookie de sesión.</summary>
    public static async Task SignInAsync(HttpContext context, string userId)
    {
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, userId)],
            authenticationType: Scheme);
        await context.SignInAsync(Scheme, new ClaimsPrincipal(identity));
    }

    /// <summary>Usuario que debe activar el TOTP, o null si no hay marca o ya lo activó.</summary>
    public static async Task<ApplicationUser?> FindUserAsync(HttpContext context, UserManager<ApplicationUser> users)
    {
        var result = await context.AuthenticateAsync(Scheme);
        var id = result.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (id is null)
        {
            return null;
        }

        var user = await users.FindByIdAsync(id);
        if (user is null || await users.GetTwoFactorEnabledAsync(user))
        {
            return null;
        }

        return user;
    }

    /// <summary>
    /// Página a la que vuelve quien pide algo protegido: el TOTP, la activación, o el inicio.
    /// </summary>
    public static async Task<string> PendingPageAsync(HttpContext context, SignInManager<ApplicationUser> signIn)
    {
        if (await signIn.GetTwoFactorAuthenticationUserAsync() is not null)
        {
            return "/Account/LoginWith2fa";
        }

        if (await FindUserAsync(context, signIn.UserManager) is not null)
        {
            return "/Account/ActivateTotp";
        }

        return "/Account/Login";
    }

    /// <summary>Redirige el challenge de la cookie de sesión a la página que toca, con una URL local.</summary>
    public static async Task RedirectUnauthenticatedAsync(RedirectContext<CookieAuthenticationOptions> context)
    {
        var signIn = context.HttpContext.RequestServices.GetRequiredService<SignInManager<ApplicationUser>>();
        var page = await PendingPageAsync(context.HttpContext, signIn);
        var returnUrl = ReturnUrlOf(context.RedirectUri);
        var target = QueryHelpers.AddQueryString(page, "ReturnUrl", returnUrl);
        context.Response.Redirect(target);
    }

    private static string ReturnUrlOf(string redirectUri)
    {
        var queryIndex = redirectUri.IndexOf('?', StringComparison.Ordinal);
        if (queryIndex < 0)
        {
            return "";
        }

        var query = QueryHelpers.ParseQuery(redirectUri[queryIndex..]);
        return query.TryGetValue(CookieAuthenticationDefaults.ReturnUrlParameter, out var value)
            ? LocalReturnUrl.Normalize(value.ToString())
            : "";
    }
}
