// Validación del access token en la API (oidc-client-registration.md §5, RS-20, RS-58, T13).
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.IdentityModel.Tokens;

namespace CryptoLab.Api;

/// <summary>JwtBearer contra el servidor de identidad y la política del scope <c>cryptolab_api</c>.</summary>
public static class ApiAuthentication
{
    /// <summary>Emisor. El contrato fija <c>https://localhost:7101/</c>, con la barra final.</summary>
    public const string Authority = "https://localhost:7101/";

    /// <summary>Audiencia del access token. Un ID token trae la del cliente y no esta.</summary>
    public const string Audience = "cryptolab-api";

    /// <summary>Scope que exige la API. Sin él el token no sirve, aunque la firma sea válida (US-18 ❌10).</summary>
    public const string Scope = "cryptolab_api";

    /// <summary>
    /// <c>typ</c> del access token. OpenIddict 7.10.0 lo escribe así
    /// (<c>JsonWebTokenTypes.AccessToken</c> en <c>SecurityTokenDescriptor.TokenType</c>).
    /// El ID token lleva <c>JWT</c>.
    /// </summary>
    public const string AccessTokenType = "at+jwt";

    /// <summary>
    /// La forma larga del mismo tipo. OpenIddict la acepta al validar un access token
    /// (<c>application/</c> + <c>at+jwt</c>, RFC 9068) aunque emite la corta.
    /// </summary>
    public const string AccessTokenMediaType = "application/at+jwt";

    /// <summary>Política de las operaciones de cuentas. Exige el scope, no solo un JWT firmado.</summary>
    public const string PolicyName = "ApiAccess";

    /// <summary>Registra el handler y la política.</summary>
    public static void Add(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.Authority = Authority;
                options.Audience = Audience;
                // La metadata trae las claves efímeras. Por HTTP un proceso local podría sustituirlas (RS-58).
                options.RequireHttpsMetadata = true;
                // Con el valor por defecto, sub pasa a ser el URI largo de NameIdentifier y el dueño
                // dejaría de leerse del claim que emite OpenIddict (oidc-client-registration.md §5).
                options.MapInboundClaims = false;

                var validation = options.TokenValidationParameters;
                // ValidTypes nace en null: sin esta lista el handler acepta cualquier typ,
                // incluido el JWT de un ID token (TokenValidationParameters, Microsoft.IdentityModel.Tokens).
                // La comparación es ordinal y distingue mayúsculas. El ID token (typ JWT) no entra
                // aunque alguien le copie aud (US-18 ❌10).
                validation.ValidTypes = [AccessTokenType, AccessTokenMediaType];
                // AddEphemeralSigningKey() firma con RS256 (OpenIddict.Server 7.10.0).
                // alg none ya cae porque RequireSignedTokens es true; limitar el algoritmo
                // evita presentar la clave RSA como HMAC.
                validation.ValidAlgorithms = [SecurityAlgorithms.RsaSha256];
                // El defecto son 5 minutos (TokenValidationParameters.DefaultClockSkew).
                // En Demo el access token dura 1 minuto (pregunta 7): con ese margen seguiría
                // aceptado después de vencer y no se vería la revocación. Identidad, web y API
                // corren en la misma máquina y comparten reloj, así que 30 segundos alcanzan.
                validation.ClockSkew = TimeSpan.FromSeconds(30);
                options.Events = new JwtBearerEvents
                {
                    OnChallenge = OnChallenge,
                };
            });

        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(PolicyName, policy =>
            {
                policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme);
                policy.RequireAuthenticatedUser();
                // El scope llega en un solo claim, separado por espacios (OpenIddict).
                policy.RequireAssertion(context => HasScope(context.User));
            });

        // Sin esto, un token firmado pero sin el scope termina en 403. US-18 ❌10 pide 401.
        builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, ApiAccessResultHandler>();
    }

    /// <summary><c>true</c> si algún claim <c>scope</c> contiene <see cref="Scope"/>.</summary>
    public static bool HasScope(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        foreach (var claim in principal.FindAll("scope"))
        {
            foreach (var part in claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (string.Equals(part, Scope, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static Task OnChallenge(JwtBearerChallengeContext context)
    {
        // El texto de la excepción diría si falló la firma o el emisor. El cuerpo es el mismo (RS-56).
        context.HandleResponse();
        if (context.Response.HasStarted)
        {
            return Task.CompletedTask;
        }

        context.Response.Headers.WWWAuthenticate = "Bearer error=\"invalid_token\"";
        return ApiProblems.WriteAsync(context.HttpContext, ApiProblems.Unauthorized(context.HttpContext));
    }
}

/// <summary>
/// Convierte un rechazo de la política en el mismo 401 que un token inválido.
/// </summary>
/// <remarks>
/// El middleware responde 403 cuando el usuario ya está autenticado y le falta el scope.
/// El contrato trata ese caso como no autorizado (US-18 ❌10).
/// </remarks>
public sealed class ApiAccessResultHandler : IAuthorizationMiddlewareResultHandler
{
    /// <inheritdoc />
    public Task HandleAsync(
        RequestDelegate next,
        HttpContext httpContext,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(authorizeResult);

        if (authorizeResult.Succeeded)
        {
            return next(httpContext);
        }

        return httpContext.ChallengeAsync(JwtBearerDefaults.AuthenticationScheme);
    }
}
