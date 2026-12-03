// Entradas de la BFF: inicio de sesión, cierre y los POST de transferencia (T17, T18).
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace CryptoLab.Web;

/// <summary>Rutas de sesión de la web, fuera de las páginas de Blazor.</summary>
public static class WebEndpoints
{
    /// <summary>Publica el inicio, el cierre y el POST de transferencia protegido.</summary>
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/login", (HttpContext http) =>
        {
            // Solo una ruta del propio sitio. Un ReturnUrl absoluto sería un open redirect
            // hacia el atacante después del código (OWASP Unvalidated Redirects).
            // /\host también: el navegador lo lee como //host (UrlHelperBase.IsLocalUrl,
            // la misma regla que LocalReturnUrl del servidor de identidad).
            var redirect = http.Request.Query["ReturnUrl"].ToString();
            if (redirect.Length == 0
                || redirect[0] != '/'
                || (redirect.Length > 1 && redirect[1] is '/' or '\\'))
            {
                redirect = "/";
            }

            return Results.Challenge(
                new AuthenticationProperties { RedirectUri = redirect },
                [OpenIdConnectDefaults.AuthenticationScheme]);
        });

        app.MapPost("/logout", (HttpContext http, WebLogout logout) => logout.SignOutAsync(http))
            .WithMetadata(new RequireAntiforgeryTokenAttribute());

        // El POST de transferencia también exige el token: otro puerto de localhost no lo tiene (US-18 ❌11).
        TransferEndpoints.Map(app);
    }

    /// <summary>
    /// Responde 400 si el token antiforgery no validó, sin llegar al endpoint.
    /// </summary>
    public static void RejectInvalidAntiforgery(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.Use(async (context, next) =>
        {
            if (context.Features.Get<IAntiforgeryValidationFeature>() is { IsValid: false })
            {
                // ContentLength corta la reejecución de la página de estado: si no, el
                // segundo paso vuelve a leer el formulario y la petición termina en 500.
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.ContentLength = 0;
                return;
            }

            await next(context);
        });
    }
}
