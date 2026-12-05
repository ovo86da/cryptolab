// Redirecciones de las páginas de cuenta. ReturnUrl solo sigue una ruta de este sitio
// (T-29, US-01 ❌10). La cookie de mensaje usa __Host- para no mezclarse con otro
// componente en localhost (RS-21).
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Identity;
using CryptoLab.Common;
using CryptoLab.Identity.Data;

namespace CryptoLab.Identity.Components.Account;

internal sealed class IdentityRedirectManager(NavigationManager navigationManager)
{
    /// <summary>
    /// Mensaje de una redirección. <c>__Host-</c> exige Secure, Path=/ y sin Domain (RS-21):
    /// en localhost las cookies no se separan por puerto.
    /// </summary>
    public const string StatusCookieName = "__Host-cryptolab-idp-status";

    private static readonly CookieBuilder StatusCookieBuilder = new()
    {
        SameSite = SameSiteMode.Strict,
        HttpOnly = true,
        IsEssential = true,
        MaxAge = TimeSpan.FromSeconds(5),
        SecurePolicy = CookieSecurePolicy.Always,
        Path = "/",
    };

    public void RedirectTo(string? uri)
    {
        navigationManager.NavigateTo(ToLocalTarget(uri));
    }

    public void RedirectTo(string uri, Dictionary<string, object?> queryParameters)
    {
        if (queryParameters.TryGetValue("returnUrl", out var returnUrl))
        {
            queryParameters["returnUrl"] = LocalReturnUrl.Normalize(returnUrl as string);
        }

        var uriWithoutQuery = navigationManager.ToAbsoluteUri(uri).GetLeftPart(UriPartial.Path);
        var newUri = navigationManager.GetUriWithQueryParameters(uriWithoutQuery, queryParameters);
        RedirectTo(newUri);
    }

    /// <summary>
    /// La plantilla aceptaba <c>/\host</c> (T-29). Una absoluta de otro origen se descarta;
    /// una de este host se queda en su ruta. Una ruta que empieza por <c>/</c> se normaliza
    /// antes: en Unix, <c>Uri.TryCreate("/foo?next=https://x", Absolute)</c> da
    /// <c>file:///…</c> y se perdería la vuelta (US-01 ❌10).
    /// </summary>
    private string ToLocalTarget(string? uri)
    {
        if (string.IsNullOrEmpty(uri))
        {
            return "";
        }

        if (uri[0] == '/')
        {
            return LocalReturnUrl.Normalize(uri);
        }

        if (uri.Contains("://", StringComparison.Ordinal)
            && Uri.TryCreate(uri, UriKind.Absolute, out var absolute))
        {
            var baseUri = navigationManager.ToAbsoluteUri(navigationManager.BaseUri);
            var sameOrigin = string.Equals(absolute.Scheme, baseUri.Scheme, StringComparison.OrdinalIgnoreCase)
                && string.Equals(absolute.Host, baseUri.Host, StringComparison.OrdinalIgnoreCase)
                && absolute.Port == baseUri.Port;
            if (!sameOrigin)
            {
                return "";
            }

            uri = absolute.PathAndQuery;
        }

        return LocalReturnUrl.Normalize(uri);
    }

    public void RedirectToWithStatus(string uri, string message, HttpContext context)
    {
        context.Response.Cookies.Append(StatusCookieName, message, StatusCookieBuilder.Build(context));
        RedirectTo(uri);
    }

    /// <summary>Borra el mensaje con las mismas opciones con las que se escribió. Si no, el navegador no lo quita.</summary>
    public void ClearStatusMessage(HttpContext context) =>
        context.Response.Cookies.Delete(StatusCookieName, StatusCookieBuilder.Build(context));

    private string CurrentPath => navigationManager.ToAbsoluteUri(navigationManager.Uri).GetLeftPart(UriPartial.Path);

    public void RedirectToCurrentPage() => RedirectTo(CurrentPath);

    public void RedirectToCurrentPageWithStatus(string message, HttpContext context)
        => RedirectToWithStatus(CurrentPath, message, context);

    // La plantilla escribía el id del usuario en el mensaje. Es un detalle interno que la
    // persona no necesita (RS-56); userManager se queda para no cambiar a quien llama (T18d).
    public void RedirectToInvalidUser(UserManager<ApplicationUser> userManager, HttpContext context)
        => RedirectToWithStatus("Account/InvalidUser", "Error: no se pudo cargar la cuenta.", context);
}
