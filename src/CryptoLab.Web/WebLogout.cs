// Cierre de sesión de la web: revoca el refresh token, borra el ticket y pide el
// cierre en el servidor de identidad (T17, RF-21, RFC 7009).
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace CryptoLab.Web;

/// <summary>Cierra la sesión de este dispositivo en la web y en el servidor de identidad.</summary>
public sealed class WebLogout(
    IOptionsMonitor<OpenIdConnectOptions> oidcOptions,
    ILogger<WebLogout> logger)
{
    /// <summary>
    /// Revoca el refresh token, borra el ticket y redirige a <c>/connect/endsession</c>.
    /// Si la revocación falla, el ticket se borra igual (RF-21, falla cerrada).
    /// </summary>
    public async Task SignOutAsync(HttpContext http)
    {
        var auth = await http.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        var refresh = auth.Properties?.GetTokenValue("refresh_token");
        var idToken = auth.Properties?.GetTokenValue("id_token");
        if (!string.IsNullOrEmpty(idToken))
        {
            http.Items[WebSession.IdTokenHintItem] = idToken;
        }

        if (!string.IsNullOrEmpty(refresh))
        {
            await RevokeRefreshTokenAsync(http, refresh);
        }

        // Primero el ticket. Si el endsession no responde, la cookie copiada ya no sirve
        // (US-12 ❌4). El hint queda en la petición porque el ticket ya no está.
        await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

        try
        {
            await http.SignOutAsync(OpenIdConnectDefaults.AuthenticationScheme);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                "El cierre en el servidor de identidad no completó la redirección ({ErrorType}). La sesión de la web ya se borró.",
                exception.GetType().Name);
            if (!http.Response.HasStarted)
            {
                http.Response.Redirect("/");
            }
        }
    }

    /// <summary>
    /// Revoca un refresh token en el servidor de identidad (RFC 7009).
    /// </summary>
    /// <remarks>
    /// Si el endpoint falla, no lanza: el cierre borra el ticket igual, y el step-up
    /// no deja de guardar la sesión nueva por un fallo de revocación. El token no se
    /// escribe en el log (RS-39).
    /// </remarks>
    public Task RevokeRefreshTokenAsync(HttpContext http, string refreshToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentException.ThrowIfNullOrEmpty(refreshToken);
        return RevokeAsync(http, refreshToken);
    }

    private async Task RevokeAsync(HttpContext http, string refreshToken)
    {
        try
        {
            var options = oidcOptions.Get(OpenIdConnectDefaults.AuthenticationScheme);
            if (options.ConfigurationManager is null || options.Backchannel is null)
            {
                logger.LogWarning("La revocación no tiene handler OIDC: se cierra la sesión de la web igual.");
                return;
            }

            var configuration = await options.ConfigurationManager.GetConfigurationAsync(http.RequestAborted);
            if (string.IsNullOrEmpty(configuration.RevocationEndpoint))
            {
                logger.LogWarning("La revocación no tiene endpoint: se cierra la sesión de la web igual.");
                return;
            }

            using var response = await options.Backchannel.PostAsync(
                configuration.RevocationEndpoint,
                new FormUrlEncodedContent(new Dictionary<string, string?>
                {
                    ["token"] = refreshToken,
                    ["token_type_hint"] = "refresh_token",
                    ["client_id"] = options.ClientId,
                    ["client_secret"] = options.ClientSecret,
                }),
                http.RequestAborted);

            if (response.IsSuccessStatusCode)
            {
                return;
            }

            var error = await ReadErrorCodeAsync(response, refreshToken);
            logger.LogWarning(
                "La revocación falló ({Status}, error={Error}): se cierra la sesión de la web igual.",
                (int)response.StatusCode,
                error ?? "desconocido");
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                "La revocación falló ({ErrorType}): se cierra la sesión de la web igual.",
                exception.GetType().Name);
        }
    }

    private static async Task<string?> ReadErrorCodeAsync(HttpResponseMessage response, string secret)
    {
        var body = await response.Content.ReadAsStringAsync();
        if (body.Length > 512)
        {
            return null;
        }

        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("error", out var property))
            {
                return null;
            }

            var error = property.GetString();
            if (string.IsNullOrEmpty(error)
                || error.Length > 40
                || error.Contains(secret, StringComparison.Ordinal))
            {
                return null;
            }

            return error;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
