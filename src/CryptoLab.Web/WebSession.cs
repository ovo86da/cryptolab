// Sesión de la BFF: cookie __Host-, tope desde auth_time y rechazo del step-up ajeno.
// Cubre el arranque de sesión, la inactividad y el callback de reautenticación (T17).
using System.Globalization;
using System.Security.Claims;
using CryptoLab.Common;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CryptoLab.Web;

/// <summary>Nombres, vidas y validación de la sesión de la web (RS-19, RS-21, RS-14).</summary>
public static class WebSession
{
    /// <summary>Cliente confidencial de esta web. El mismo id que registra el servidor de identidad.</summary>
    public const string ClientId = "cryptolab-web";

    /// <summary>
    /// Redirect URI exacta. No se arma con el Host de la petición: un Host falso apuntaría
    /// el código a otro origen (oidc-client-registration.md §3).
    /// </summary>
    public const string RedirectUri = "https://localhost:7102/signin-oidc";

    /// <summary>Post-logout redirect URI exacta, registrada para la web.</summary>
    public const string PostLogoutRedirectUri = "https://localhost:7102/signout-callback-oidc";

    /// <summary>
    /// Cookie de sesión. <c>__Host-</c> exige <c>Secure</c>, <c>Path=/</c> y que no haya
    /// <c>Domain</c> (RFC 6265bis). En localhost las cookies no se separan por puerto (RS-21).
    /// </summary>
    public const string CookieName = "__Host-cryptolab-web";

    /// <summary>Antiforgery del mismo componente, con el mismo prefijo (RS-21, RS-53).</summary>
    public const string AntiforgeryCookieName = "__Host-cryptolab-web-af";

    /// <summary>
    /// Prefijo de la cookie de correlación. Vive en <c>/signin-oidc</c>, así que no puede
    /// llevar <c>__Host-</c>, que exige <c>Path=/</c> (RS-21, POC 0001 comprobación 3).
    /// </summary>
    public const string CorrelationCookiePrefix = "cryptolab-web-correlation.";

    /// <summary>Prefijo de la cookie de nonce, también en <c>/signin-oidc</c> (RS-21).</summary>
    public const string NonceCookiePrefix = "cryptolab-web-nonce.";

    /// <summary>Identificador de la sesión de la web, guardado en el ticket (RS-19).</summary>
    public const string SidClaim = "sid";

    /// <summary>Claim de OpenID Connect con la hora de la autenticación, en segundos Unix.</summary>
    public const string AuthTimeClaim = "auth_time";

    /// <summary>Subject del ID token. Con <c>MapInboundClaims = false</c> no se reescribe.</summary>
    public const string SubjectClaim = "sub";

    /// <summary>
    /// Dónde el cierre deja el <c>id_token</c> para el <c>id_token_hint</c>, después de
    /// borrar el ticket. No es un secreto que se registre.
    /// </summary>
    public const string IdTokenHintItem = "CryptoLab.Web.IdTokenHint";

    /// <summary>
    /// Margen de renovación en el perfil normal. Pregunta 7: 60 segundos, menor que los
    /// 5 minutos del access token (oidc-client-registration.md §2, ADR 0002).
    /// </summary>
    public static readonly TimeSpan NormalRefreshMargin = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Margen en el perfil de demostración. Pregunta 7: 15 segundos, menor que el minuto
    /// del access token. El retraso máximo de la revocación queda en 45 segundos (RS-23).
    /// </summary>
    public static readonly TimeSpan DemoRefreshMargin = TimeSpan.FromSeconds(15);

    /// <summary>Elige el margen según el perfil ya validado al arrancar.</summary>
    public static TimeSpan RefreshMargin(string profile) =>
        profile == "Demo" ? DemoRefreshMargin : NormalRefreshMargin;

    /// <summary>
    /// Rechaza la cookie cuando pasó el tope desde <c>auth_time</c> y, si no, renueva
    /// el access token o desliza la inactividad sin pasar de ese tope.
    /// </summary>
    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var time = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>();
        var session = context.HttpContext.RequestServices.GetRequiredService<IOptions<CryptoLabOptions>>().Value;
        var authTime = ReadAuthTime(context.Principal);
        var now = time.GetUtcNow();
        var limit = TimeSpan.FromHours(session.SessionAbsoluteHours);

        // Sin auth_time no hay tope. La actividad no puede alargar las 8 horas (RS-19, US-13 ❌3).
        if (authTime is null || now - DateTimeOffset.FromUnixTimeSeconds(authTime.Value) >= limit)
        {
            context.RejectPrincipal();
            context.ShouldRenew = false;
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        var refresher = context.HttpContext.RequestServices.GetRequiredService<CookieOidcRefresher>();
        await refresher.ValidateOrRefreshCookieAsync(context);
        if (context.Principal?.Identity?.IsAuthenticated != true)
        {
            return;
        }

        // SlidingExpiration del handler mediría el plazo desde IssuedUtc, que él mismo
        // mueve en cada renovación. Aquí el deslizamiento lo pedimos nosotros y el tope
        // lo vuelve a mirar la petición siguiente, con el auth_time que no se movió.
        context.ShouldRenew = true;
    }

    /// <summary>
    /// Si ya hay sesión y el ID token es de otra cuenta, termina el callback sin firmar
    /// la cookie nueva. El <c>SignIn</c> del handler solo corre si este evento no deja
    /// un resultado (OpenIdConnectHandler, flujo de código, ASP.NET Core 10.0).
    /// </summary>
    public static async Task OnTokenValidatedAsync(TokenValidatedContext context)
    {
        var current = await context.HttpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        var incoming = context.Principal?.FindFirst(SubjectClaim)?.Value;
        if (current.Succeeded)
        {
            var currentSubject = current.Principal?.FindFirst(SubjectClaim)?.Value;
            if (!string.Equals(currentSubject, incoming, StringComparison.Ordinal))
            {
                // Quien tiene la cookie de ana no puede canjear el step-up con la cuenta
                // de bruno: no se reemplaza el ticket y no hay llamada a la API (US-19 ❌10).
                // El código ya se canjeó. Ese refresh token no entra al ticket y se revoca
                // para que no quede vivo (RFC 7009). La operación pendiente se queda en el
                // ticket viejo y esta rama no llega a /transfers/continue.
                var logger = context.HttpContext.RequestServices
                    .GetRequiredService<ILoggerFactory>()
                    .CreateLogger("CryptoLab.Web.StepUp");
                logger.LogWarning("Se rechazó el callback: el sub del ID token no es el de la sesión.");
                await RevokeRefreshTokenAsync(context, context.TokenEndpointResponse?.RefreshToken);
                context.HandleResponse();
                context.Response.Redirect("/signin-rejected");
                return;
            }

            // El sub coincide: es una autenticación nueva, no una renovación. El auth_time
            // del ID token sustituye al anterior y el tope de 8 horas vuelve a empezar,
            // igual que en el servidor de identidad (RS-19). El sid de la web se conserva.
            // El refresh token que deja de estar en el ticket se revoca (RFC 7009).
            // El ticket nuevo no hereda solo las entradas: sin copiar el borrador, el
            // reintento perdería la clave generada al confirmar (RF-28).
            TransferSession.CopyPending(current, context);
            // La marca nace aquí, al volver del step-up, no al pulsar Revisar. Sin este
            // callback, /transfers/continue no tiene permiso para enviar (RF-27).
            TransferSession.ArmResume(context);
            var previousRefresh = current.Properties?.GetTokenValue("refresh_token");
            var issuedRefresh = context.TokenEndpointResponse?.RefreshToken;
            if (!string.IsNullOrEmpty(previousRefresh)
                && !string.Equals(previousRefresh, issuedRefresh, StringComparison.Ordinal))
            {
                await RevokeRefreshTokenAsync(context, previousRefresh);
            }
        }
        else if (string.IsNullOrEmpty(incoming))
        {
            await RevokeRefreshTokenAsync(context, context.TokenEndpointResponse?.RefreshToken);
            context.HandleResponse();
            context.Response.Redirect("/signin-rejected");
            return;
        }

        EnsureSid(current.Succeeded ? current.Principal : null, context);
    }

    /// <summary>
    /// Fija el redirect registrado y, si el challenge es de step-up, pide una
    /// autenticación nueva. El inicio de la ventana no cuenta (RS-14).
    /// </summary>
    public static Task OnRedirectToIdentityProvider(RedirectContext context)
    {
        context.ProtocolMessage.RedirectUri = RedirectUri;
        if (context.Properties.Items.TryGetValue(TransferSession.StepUpItem, out var stepUp) && stepUp == "1")
        {
            // prompt=login y max_age=0 juntos: OpenID Connect, con solo max_age, aceptaría
            // una sesión recién creada dentro de la ventana. RS-14 no la acepta
            // (oidc-client-registration.md §6, US-19 ❌9).
            context.ProtocolMessage.Prompt = "login";
            context.ProtocolMessage.MaxAge = "0";
            if (context.Properties.Items.TryGetValue(TransferSession.StepUpIdItem, out var stepUpId)
                && StepUpBinding.TryParse(stepUpId, out var id))
            {
                // La API solo acepta el access token que repite este id (T18b).
                context.ProtocolMessage.SetParameter(StepUpBinding.ParameterName, StepUpBinding.Format(id));
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>Segundos Unix de <c>auth_time</c>, o null si no está o no es un entero.</summary>
    public static long? ReadAuthTime(ClaimsPrincipal? principal)
    {
        var value = principal?.FindFirst(AuthTimeClaim)?.Value;
        return long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unix)
            ? unix
            : null;
    }

    private static void EnsureSid(ClaimsPrincipal? current, TokenValidatedContext context)
    {
        if (context.Principal?.Identity is not ClaimsIdentity identity)
        {
            return;
        }

        // El principal del token puede compartirse. Se clona antes de poner el sid.
        identity = identity.Clone();
        context.Principal = new ClaimsPrincipal(identity);

        var sid = current?.FindFirst(SidClaim)?.Value;
        if (string.IsNullOrEmpty(sid))
        {
            // La sesión nace aquí. OpenIddict 7.10.0 no emite sid; lo guarda el ticket
            // para una migración futura (RS-19, ADR 0002).
            sid = Guid.NewGuid().ToString("N");
        }

        var previous = identity.FindFirst(SidClaim);
        if (previous is not null)
        {
            identity.RemoveClaim(previous);
        }

        identity.AddClaim(new Claim(SidClaim, sid));
    }

    private static async Task RevokeRefreshTokenAsync(TokenValidatedContext context, string? refreshToken)
    {
        if (string.IsNullOrEmpty(refreshToken))
        {
            return;
        }

        var logout = context.HttpContext.RequestServices.GetRequiredService<WebLogout>();
        await logout.RevokeRefreshTokenAsync(context.HttpContext, refreshToken);
    }
}
