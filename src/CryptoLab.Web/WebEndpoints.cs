// Entradas de la BFF: inicio, alta, cierre, accesos al servidor de identidad y los POST de transferencia (T17, T18, T18c, S02).
using CryptoLab.Common;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace CryptoLab.Web;

/// <summary>Rutas de sesión de la web, fuera de las páginas de Blazor.</summary>
public static class WebEndpoints
{
    /// <summary>Publica el inicio, el alta, el cierre, los accesos de seguridad y el POST de transferencia.</summary>
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // El HTML sigue en este origen (RNF-11). El destino es el origen fijo del contrato,
        // no un valor de la petición: no hay open redirect.
        app.MapGet("/register", () => Results.Redirect(IdentityLinks.Register));
        app.MapGet("/security/passkeys", () => Results.Redirect(IdentityLinks.Passkeys))
            .RequireAuthorization();
        app.MapGet("/security/password", () => Results.Redirect(IdentityLinks.ChangePassword))
            .RequireAuthorization();
        app.MapGet("/security/recovery-codes", () => Results.Redirect(IdentityLinks.RecoveryCodes))
            .RequireAuthorization();
        app.MapGet("/security/sessions", () => Results.Redirect(IdentityLinks.Sessions))
            .RequireAuthorization();

        app.MapGet("/login", (HttpContext http) =>
        {
            // Solo una ruta del propio sitio. Un ReturnUrl absoluto sería un open redirect
            // hacia el atacante después del código (OWASP Unvalidated Redirects). Se usa
            // la misma regla que el servidor de identidad: /\host, //host y los caracteres
            // de control (/%09/host) el navegador los lleva a otro host (H-04, S02).
            // Además se exige la "/" inicial, como antes: la web solo enlaza rutas desde la
            // raíz, y LocalReturnUrl acepta también las relativas de las páginas de Identity.
            var redirect = LocalReturnUrl.Normalize(http.Request.Query["ReturnUrl"].ToString());
            if (!redirect.StartsWith('/'))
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
