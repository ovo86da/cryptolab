// Handler OIDC de la BFF, cookie de sesión y antiforgery (T17, oidc-client-registration.md §4).
using CryptoLab.Common;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace CryptoLab.Web;

/// <summary>Registra la cookie de sesión y el cliente OIDC confidencial.</summary>
public static class WebAuthentication
{
    /// <summary>
    /// Flujo de código con PKCE. Los tokens quedan en el ticket del servidor, no en el
    /// navegador (RS-20). El emisor es el de oidc-client-registration.md §1.
    /// </summary>
    public static void Add(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddMemoryCache();
        builder.Services.AddSingleton<MemoryTicketStore>();
        builder.Services.AddSingleton<CookieOidcRefresher>();
        builder.Services.AddScoped<WebLogout>();
        // La base se lee al crear el cliente: las pruebas la cambian antes de la primera llamada.
        builder.Services.AddHttpClient<BankApiClient>((services, client) =>
        {
            client.BaseAddress = services.GetRequiredService<IOptions<BankApiOptions>>().Value.BaseAddress;
        });
        builder.Services.AddAuthorization();
        builder.Services.AddCascadingAuthenticationState();

        builder.Services.AddAuthentication(options =>
            {
                options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
                options.DefaultSignOutScheme = OpenIdConnectDefaults.AuthenticationScheme;
            })
            .AddCookie()
            .AddOpenIdConnect(options =>
            {
                options.Authority = "https://localhost:7101/";
                options.ClientId = WebSession.ClientId;
                options.ResponseType = OpenIdConnectResponseType.Code;
                options.ResponseMode = OpenIdConnectResponseMode.Query;
                options.UsePkce = true;
                options.SaveTokens = true;
                options.MapInboundClaims = false;
                options.RequireHttpsMetadata = true;
                // El contrato es el redirect a /connect/authorize, no PAR (oidc-client-registration.md §4).
                options.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;
                options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.SignOutScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.CallbackPath = "/signin-oidc";
                options.SignedOutCallbackPath = "/signout-callback-oidc";
                options.CorrelationCookie.Name = WebSession.CorrelationCookiePrefix;
                options.NonceCookie.Name = WebSession.NonceCookiePrefix;
                options.Scope.Clear();
                options.Scope.Add("openid");
                options.Scope.Add("offline_access");
                options.Scope.Add("cryptolab_api");
                options.TokenValidationParameters.NameClaimType = WebSession.SubjectClaim;
                options.Backchannel = new HttpClient(options.BackchannelHttpHandler ?? new HttpClientHandler(), disposeHandler: false)
                {
                    Timeout = options.BackchannelTimeout,
                };
                options.Events = new OpenIdConnectEvents
                {
                    OnTokenValidated = WebSession.OnTokenValidatedAsync,
                    OnRedirectToIdentityProvider = WebSession.OnRedirectToIdentityProvider,
                    OnRedirectToIdentityProviderForSignOut = context =>
                    {
                        if (context.HttpContext.Items[WebSession.IdTokenHintItem] is string hint)
                        {
                            context.ProtocolMessage.IdTokenHint = hint;
                        }

                        // La URI registrada, no la que saldría del Host de esta petición (RF-21).
                        context.ProtocolMessage.PostLogoutRedirectUri = WebSession.PostLogoutRedirectUri;
                        return Task.CompletedTask;
                    },
                };
            });

        builder.Services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
            .PostConfigure<MemoryTicketStore, TimeProvider, IOptions<CryptoLabOptions>>((options, store, time, lab) =>
            {
                options.SessionStore = store;
                options.TimeProvider = time;
                options.Cookie.Name = WebSession.CookieName;
                // HttpOnly: un script de la página no lee la sesión (OWASP Session Management, RS-21).
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.Path = "/";
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.LoginPath = "/login";
                // El handler no desliza solo: su renovación mueve IssuedUtc y perderíamos el tope.
                // ValidateAsync pide la renovación y el tope se mira con auth_time (RS-19).
                options.SlidingExpiration = false;
                options.ExpireTimeSpan = TimeSpan.FromMinutes(lab.Value.SessionIdleMinutes);
                options.Events.OnValidatePrincipal = WebSession.ValidateAsync;
            });

        builder.Services.AddOptions<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme)
            .PostConfigure<WebClientSecretHolder, TimeProvider>((options, secret, time) =>
            {
                options.TimeProvider = time;
                options.ClientSecret = secret.Current
                    ?? throw new InvalidOperationException("No está cargado el secreto del cliente de la web.");
            });

        builder.Services.AddAntiforgery(options =>
        {
            options.Cookie.Name = WebSession.AntiforgeryCookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.Path = "/";
        });
    }
}
