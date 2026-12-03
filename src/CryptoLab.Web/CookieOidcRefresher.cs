// Renovación del access token de la BFF. Si el refresh token ya no sirve, cierra la sesión
// de la web en vez de dejar la cookie en el navegador (T17, RS-23, ADR 0002).
using System.Globalization;
using System.Security.Claims;
using CryptoLab.Common;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace CryptoLab.Web;

/// <summary>
/// Renueva los tokens guardados en el ticket cuando el access token entra en el margen.
/// </summary>
/// <remarks>
/// Parte del <c>CookieOidcRefresher</c> de <c>dotnet/blazor-samples</c> 10.0
/// (<c>BlazorWebAppOidcBff</c>). El margen es el de la pregunta 7, no los 5 minutos del
/// ejemplo. Si el servidor de identidad responde <c>invalid_grant</c>, se llama a
/// <c>SignOutAsync</c>: <c>RejectPrincipal</c> solo trataría esta petición como anónima
/// y la cookie seguiría en el navegador (ADR 0002, POC 0001 comprobación 4).
/// </remarks>
public sealed class CookieOidcRefresher(
    IOptionsMonitor<OpenIdConnectOptions> oidcOptions,
    IOptions<CryptoLabOptions> labOptions,
    ILogger<CookieOidcRefresher> logger)
{

    /// <summary>
    /// Renueva el access token si falta menos que el margen. Si no se puede, cierra la sesión.
    /// </summary>
    public async Task ValidateOrRefreshCookieAsync(CookieValidatePrincipalContext context)
    {
        var expiresText = context.Properties.GetTokenValue("expires_at");
        if (!DateTimeOffset.TryParse(
                expiresText,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var expiresAt))
        {
            // Sin vencimiento no se puede saber si el access token sigue vigente (RS-23).
            await SignOutAsync(context, "expires_at no es una fecha", error: null);
            return;
        }

        var options = oidcOptions.Get(OpenIdConnectDefaults.AuthenticationScheme);
        var now = options.TimeProvider?.GetUtcNow() ?? TimeProvider.System.GetUtcNow();
        var margin = WebSession.RefreshMargin(labOptions.Value.Profile);
        if (now + margin < expiresAt)
        {
            return;
        }

        var refreshToken = context.Properties.GetTokenValue("refresh_token");
        if (string.IsNullOrEmpty(refreshToken))
        {
            await SignOutAsync(context, "no hay refresh token", error: null);
            return;
        }

        if (options.ConfigurationManager is null || options.Backchannel is null)
        {
            await SignOutAsync(context, "el handler OIDC no está listo", error: null);
            return;
        }

        OpenIdConnectConfiguration configuration;
        try
        {
            configuration = await options.ConfigurationManager.GetConfigurationAsync(context.HttpContext.RequestAborted);
        }
        catch (Exception exception)
        {
            await SignOutAsync(context, exception.GetType().Name, error: null);
            return;
        }

        if (string.IsNullOrEmpty(configuration.TokenEndpoint))
        {
            await SignOutAsync(context, "falta el endpoint de token", error: null);
            return;
        }

        using var response = await options.Backchannel.PostAsync(
            configuration.TokenEndpoint,
            new FormUrlEncodedContent(new Dictionary<string, string?>
            {
                ["grant_type"] = "refresh_token",
                ["client_id"] = options.ClientId,
                ["client_secret"] = options.ClientSecret,
                ["scope"] = string.Join(" ", options.Scope),
                ["refresh_token"] = refreshToken,
            }),
            context.HttpContext.RequestAborted);

        if (!response.IsSuccessStatusCode)
        {
            var error = await ReadErrorCodeAsync(response, refreshToken);
            // El cuerpo no se registra: puede hacer eco del token (RS-39).
            await SignOutAsync(context, ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture), error);
            return;
        }

        var payload = await response.Content.ReadAsStringAsync(context.HttpContext.RequestAborted);
        OpenIdConnectMessage message;
        try
        {
            message = new OpenIdConnectMessage(payload);
            await AcceptRefreshAsync(context, options, configuration, message, now, refreshToken);
        }
        catch (Exception exception)
        {
            await SignOutAsync(context, exception.GetType().Name, error: null);
        }
    }

    private async Task AcceptRefreshAsync(
        CookieValidatePrincipalContext context,
        OpenIdConnectOptions options,
        OpenIdConnectConfiguration configuration,
        OpenIdConnectMessage message,
        DateTimeOffset now,
        string previousRefreshToken)
    {
        if (string.IsNullOrEmpty(message.IdToken) || string.IsNullOrEmpty(message.AccessToken))
        {
            await SignOutAsync(context, "la respuesta no trae tokens", error: null);
            return;
        }

        var validationParameters = options.TokenValidationParameters.Clone();
        if (options.ConfigurationManager is BaseConfigurationManager baseConfigurationManager)
        {
            validationParameters.ConfigurationManager = baseConfigurationManager;
        }
        else
        {
            validationParameters.ValidIssuer = configuration.Issuer;
            validationParameters.IssuerSigningKeys = configuration.SigningKeys;
        }

        var validation = await options.TokenHandler.ValidateTokenAsync(message.IdToken, validationParameters);
        if (!validation.IsValid || validation.ClaimsIdentity is null)
        {
            await SignOutAsync(context, "el id_token de la renovación no es válido", error: null);
            return;
        }

        // El handler ya comprobó firma, emisor, audiencia y vencimiento. El nonce no
        // aplica: era del id_token del código, no del de esta renovación.
        var identity = validation.ClaimsIdentity.Clone();

        // El refresh token no reautentica. Un auth_time nuevo alargaría las 8 horas
        // sin un inicio de sesión (RS-19, US-13 ❌3). El sid de la web tampoco cambia.
        // El step-up del mismo usuario sí trae un auth_time nuevo: ahí hay autenticación
        // y el tope vuelve a empezar, como en el servidor de identidad.
        CopyClaim(context.Principal, identity, WebSession.AuthTimeClaim);
        CopyClaim(context.Principal, identity, WebSession.SidClaim);
        context.ReplacePrincipal(new ClaimsPrincipal(identity));

        if (!int.TryParse(message.ExpiresIn, NumberStyles.Integer, CultureInfo.InvariantCulture, out var expiresIn))
        {
            await SignOutAsync(context, "expires_in no es un entero", error: null);
            return;
        }

        var refresh = string.IsNullOrEmpty(message.RefreshToken) ? previousRefreshToken : message.RefreshToken;
        var expiresAt = now + TimeSpan.FromSeconds(expiresIn);
        context.Properties.StoreTokens(
        [
            new AuthenticationToken { Name = "access_token", Value = message.AccessToken },
            new AuthenticationToken { Name = "id_token", Value = message.IdToken },
            new AuthenticationToken { Name = "refresh_token", Value = refresh },
            new AuthenticationToken { Name = "token_type", Value = message.TokenType },
            new AuthenticationToken { Name = "expires_at", Value = expiresAt.ToString("o", CultureInfo.InvariantCulture) },
        ]);
        context.ShouldRenew = true;
    }

    private async Task SignOutAsync(CookieValidatePrincipalContext context, string status, string? error)
    {
        // status es un código o el nombre de la excepción, nunca el token (RS-39).
        logger.LogWarning(
            "La renovación falló ({Status}, error={Error}): se cierra la sesión de la web.",
            status,
            error ?? "desconocido");
        context.RejectPrincipal();
        context.ShouldRenew = false;
        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }

    private static void CopyClaim(ClaimsPrincipal? source, ClaimsIdentity target, string type)
    {
        var value = source?.FindFirst(type)?.Value;
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        var previous = target.FindFirst(type);
        if (previous is not null)
        {
            target.RemoveClaim(previous);
        }

        target.AddClaim(new Claim(type, value));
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
            if (string.IsNullOrEmpty(error) || error.Length > 40 || error.Contains(secret, StringComparison.Ordinal))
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
