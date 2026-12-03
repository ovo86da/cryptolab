// OpenIddict en el servidor de identidad: endpoints, cliente de la web y vidas de los tokens (T05).
// Copia step_up_id al access token cuando la autorización lo trajo (T18b).
using System.Collections.Immutable;
using System.Security.Claims;
using CryptoLab.Common;
using CryptoLab.Identity.Data;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace CryptoLab.Identity;

/// <summary>Cliente OIDC de la web y opciones del servidor de OpenIddict (RS-58).</summary>
public static class OpenIddictServerSetup
{
    /// <summary>Cliente confidencial de la BFF.</summary>
    public const string WebClientId = "cryptolab-web";

    /// <summary>Scope de la API. El recurso asociado es la audiencia del access token.</summary>
    public const string ApiScope = "cryptolab_api";

    /// <summary>Audiencia (<c>aud</c>) del access token.</summary>
    public const string ApiAudience = "cryptolab-api";

    /// <summary>Redirect URI exacta de la web (oidc-client-registration.md §3).</summary>
    public const string RedirectUri = "https://localhost:7102/signin-oidc";

    /// <summary>Post-logout redirect URI exacta de la web.</summary>
    public const string PostLogoutRedirectUri = "https://localhost:7102/signout-callback-oidc";

    /// <summary>
    /// Access token en el perfil normal. Pregunta 7: 5 minutos, porque la API no consulta
    /// al servidor de identidad (RS-20, RS-45).
    /// </summary>
    public static readonly TimeSpan NormalAccessTokenLifetime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Access token en el perfil de demostración. Pregunta 7: 1 minuto, para ver la
    /// revocación de RS-23.
    /// </summary>
    public static readonly TimeSpan DemoAccessTokenLifetime = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Vida del código de autorización. Es el valor por defecto de OpenIddict 7.10.0
    /// (<c>OpenIddictServerOptions.AuthorizationCodeLifetime</c>, 5 minutos).
    /// </summary>
    public static readonly TimeSpan AuthorizationCodeLifetime = TimeSpan.FromMinutes(5);

    /// <summary>Registra el servidor, las claves efímeras y el passthrough de los endpoints.</summary>
    public static void Add(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var profile = builder.Configuration[$"{CryptoLabOptions.SectionName}:Profile"];
        var accessTokenLifetime = profile == "Demo" ? DemoAccessTokenLifetime : NormalAccessTokenLifetime;

        builder.Services.AddOpenIddict()
            .AddCore(options =>
            {
                options.UseEntityFrameworkCore()
                    .UseDbContext<ApplicationDbContext>();
            })
            .AddServer(options =>
            {
                options.SetAuthorizationEndpointUris("/connect/authorize")
                    .SetTokenEndpointUris("/connect/token")
                    .SetEndSessionEndpointUris("/connect/endsession")
                    .SetRevocationEndpointUris("/connect/revoke");

                // Solo código con PKCE y refresh token. Sin implícito, sin client credentials
                // y sin contraseña (RS-58).
                options.AllowAuthorizationCodeFlow()
                    .AllowRefreshTokenFlow();

                options.RegisterScopes(Scopes.OpenId, Scopes.OfflineAccess, ApiScope);

                // El discovery anuncia plain y S256 (POC 0001, S11). Se quita plain para que
                // un code_challenge_method=plain no sirva (RS-58, T-30).
                options.Configure(server =>
                    server.CodeChallengeMethods.Remove(CodeChallengeMethods.Plain));
                options.RequireProofKeyForCodeExchange();

                // Efímeras: RSA.Create en memoria (OpenIddictServerBuilder.AddEphemeralSigningKey,
                // 7.10.0). No es el certificado de desarrollo, que sí se escribe en el almacén
                // del usuario. Reiniciar invalida los tokens (RS-58).
                options.AddEphemeralSigningKey()
                    .AddEphemeralEncryptionKey();

                // La API valida el JWT con el handler de Microsoft y en clase se puede decodificar
                // (RS-58). El refresh token sigue cifrado con la clave efímera.
                options.DisableAccessTokenEncryption();

                options.SetAccessTokenLifetime(accessTokenLifetime)
                    .SetAuthorizationCodeLifetime(AuthorizationCodeLifetime)
                    // Rotativo, y nunca más que la sesión de la web (RS-19). El tope desde
                    // auth_time se aplica en el endpoint de token: la vida deslizante, sola,
                    // alargaría el refresh más allá de esas 8 horas.
                    .SetRefreshTokenLifetime(TimeSpan.FromHours(CryptoLabOptions.DesignSessionAbsoluteHours));

                // No se activan los tokens de referencia. En 7.10.0 el payload del refresh
                // token solo se persiste si UseReferenceRefreshTokens es true
                // (GenerateRefreshToken.PersistTokenPayload). Con el valor por defecto la
                // tabla guarda sujeto, tipo y estado, no el JWT (pregunta 19, T-93).
                options.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableEndSessionEndpointPassthrough()
                    .EnableTokenEndpointPassthrough();
            });
    }

    /// <summary>
    /// Crea o actualiza el scope de la API y el cliente <c>cryptolab-web</c>.
    /// El secreto sale de <c>web-client.secret</c>; OpenIddict guarda su hash.
    /// </summary>
    public static async Task EnsureClientAsync(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);

        var keys = services.GetRequiredService<LabKeyHolder>().Current
            ?? throw new InvalidOperationException("El servidor de identidad no cargó el secreto del cliente.");
        var applications = services.GetRequiredService<IOpenIddictApplicationManager>();
        var scopes = services.GetRequiredService<IOpenIddictScopeManager>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("CryptoLab.OpenIddict");

        var scopeDescriptor = new OpenIddictScopeDescriptor
        {
            Name = ApiScope,
            DisplayName = "API de CryptoLab",
        };
        scopeDescriptor.Resources.Add(ApiAudience);
        var scope = await scopes.FindByNameAsync(ApiScope);
        if (scope is null)
        {
            await scopes.CreateAsync(scopeDescriptor);
        }
        else
        {
            await scopes.UpdateAsync(scope, scopeDescriptor);
        }

        // Permisos mínimos (RS-58, T-52). openid y offline_access no llevan permiso scp:
        // ValidateScopePermissions de OpenIddict 7.10.0 los trata como scopes de protocolo
        // y no los compara. offline_access sí exige el grant refresh_token
        // (ValidateGrantTypePermissions).
        var client = new OpenIddictApplicationDescriptor
        {
            ClientId = WebClientId,
            ClientType = ClientTypes.Confidential,
            ConsentType = ConsentTypes.Implicit,
            ClientSecret = keys.WebClientSecret,
            DisplayName = "CryptoLab Web",
        };
        client.RedirectUris.Add(new Uri(RedirectUri));
        client.PostLogoutRedirectUris.Add(new Uri(PostLogoutRedirectUri));
        client.Permissions.Add(Permissions.Endpoints.Authorization);
        client.Permissions.Add(Permissions.Endpoints.Token);
        client.Permissions.Add(Permissions.Endpoints.EndSession);
        client.Permissions.Add(Permissions.Endpoints.Revocation);
        client.Permissions.Add(Permissions.GrantTypes.AuthorizationCode);
        client.Permissions.Add(Permissions.GrantTypes.RefreshToken);
        client.Permissions.Add(Permissions.ResponseTypes.Code);
        client.Permissions.Add(Permissions.Prefixes.Scope + ApiScope);
        client.Requirements.Add(Requirements.Features.ProofKeyForCodeExchange);

        try
        {
            var existing = await applications.FindByClientIdAsync(WebClientId);
            if (existing is null)
            {
                await applications.CreateAsync(client);
            }
            else
            {
                await applications.UpdateAsync(existing, client);
            }
        }
        catch (Exception exception) when (LogRegistrationFailure(logger, exception, keys.WebClientSecret))
        {
            throw new InvalidOperationException(CryptoLabStartup.RefusedMessage);
        }
    }

    /// <summary>
    /// Copia al access token los recursos del scope, que OpenIddict emite como <c>aud</c>.
    /// </summary>
    public static async Task SetResourcesAsync(ClaimsIdentity identity, IOpenIddictScopeManager scopes)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(scopes);

        var resources = new List<string>();
        await foreach (var resource in scopes.ListResourcesAsync(identity.GetScopes()))
        {
            resources.Add(resource);
        }

        identity.SetResources(resources);
    }

    /// <summary>
    /// <c>auth_time</c> y <c>amr</c> no entran en el access token si no tienen destino:
    /// OpenIddict 7.10.0 solo copia los claims con destino, además de <c>sub</c>
    /// (oidc-client-registration.md §2).
    /// </summary>
    public static void SetAuthenticationDestinations(ClaimsIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);

        foreach (var claim in identity.FindAll(Claims.AuthenticationTime)
            .Concat(identity.FindAll(Claims.AuthenticationMethodReference)))
        {
            claim.SetDestinations(Destinations.AccessToken, Destinations.IdentityToken);
        }

        foreach (var claim in identity.FindAll(StepUpBinding.ParameterName))
        {
            // Solo el access token: lo comprueba la API. El ID token no lleva el id de la
            // operación (oidc-client-registration.md §6). Sin destino, OpenIddict no lo copia.
            claim.SetDestinations(Destinations.AccessToken);
        }
    }

    /// <summary>Arma el principal que firma el código y, en el canje, los tokens.</summary>
    public static async Task<ClaimsPrincipal> CreatePrincipalAsync(
        ClaimsPrincipal source,
        IEnumerable<string> scopes,
        IOpenIddictScopeManager scopeManager)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(scopeManager);

        var identity = new ClaimsIdentity(
            authenticationType: "OpenIddict",
            nameType: Claims.Name,
            roleType: Claims.Role);

        var subject = source.FindFirstValue(Claims.Subject)
            ?? source.FindFirstValue(ClaimTypes.NameIdentifier);
        identity.SetClaim(Claims.Subject, subject);

        var authTime = CryptoLabSignInManager.ReadAuthTime(source);
        if (authTime is not null)
        {
            // Entero: OpenIddict rechaza auth_time si no lo es (POC 0001, comprobación 2).
            identity.SetClaim(Claims.AuthenticationTime, authTime.Value);
        }

        var amr = source.FindAll(CryptoLabSignInManager.AmrClaim).Select(claim => claim.Value).ToArray();
        if (amr.Length == 0)
        {
            amr = source.GetClaims(Claims.AuthenticationMethodReference).ToArray();
        }

        if (amr.Length > 0)
        {
            // Un solo valor queda como string en el access token. En el ID token, OpenIddict
            // 7.10.0 lo normaliza a un arreglo JSON (ValidateClaimGroup, comprobación 2 de la POC).
            identity.SetClaims(Claims.AuthenticationMethodReference, amr.ToImmutableArray());
        }

        var stepUpId = source.FindFirst(StepUpBinding.ParameterName)?.Value;
        if (StepUpBinding.TryParse(stepUpId, out var parsedStepUpId))
        {
            // El canje y el refresh rearman el access token desde el principal guardado.
            // Si aquí se perdiera, una renovación dentro de los 2 minutos ya no traería
            // el id del desafío que pidió la reautenticación (T18b).
            identity.SetClaim(StepUpBinding.ParameterName, StepUpBinding.Format(parsedStepUpId));
        }

        identity.SetScopes(scopes);
        await SetResourcesAsync(identity, scopeManager);
        SetAuthenticationDestinations(identity);
        return new ClaimsPrincipal(identity);
    }

    /// <summary>
    /// La renovación no puede pasar de las horas de tope desde <c>auth_time</c>.
    /// La vida deslizante del refresh token, sola, sí podría (RS-19).
    /// </summary>
    public static bool RefreshExtendsPastAbsoluteLifetime(
        ClaimsPrincipal principal,
        TimeProvider time,
        int absoluteHours)
    {
        var authTime = CryptoLabSignInManager.ReadAuthTime(principal);
        if (authTime is null)
        {
            return true;
        }

        var elapsed = time.GetUtcNow().ToUnixTimeSeconds() - authTime.Value;
        var limit = (long)TimeSpan.FromHours(absoluteHours).TotalSeconds;
        return elapsed >= limit;
    }

    private static bool LogRegistrationFailure(ILogger logger, Exception exception, string secret)
    {
        var detail = exception.Message;
        if (detail.Contains(secret, StringComparison.Ordinal))
        {
            detail = "el mensaje mencionaba el secreto del cliente y no se registró";
        }

        logger.LogError(
            "No se pudo registrar el cliente {ClientId}: {ErrorType}. {Detail}",
            WebClientId,
            exception.GetType().Name,
            detail);
        return true;
    }
}
