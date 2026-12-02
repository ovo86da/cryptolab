// Cookie de sesión del servidor de identidad: nombre __Host-, inactividad y tope desde auth_time.
// La cookie de estado del challenge no se renueva al usarla (US-02 ❌8).
// El cierre de la cookie de aplicación queda en la auditoría, con la causa (T11, RS-38).
using System.Security.Claims;
using CryptoLab.Common;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace CryptoLab.Identity;

/// <summary>Cookies y revisión del sello en el servidor de identidad (RS-19, RS-21, RS-22).</summary>
public static class IdentitySession
{
    /// <summary>
    /// Cookie de sesión. <c>__Host-</c> exige <c>Secure</c>, <c>Path=/</c> y que no haya <c>Domain</c>
    /// (RFC 6265bis). En localhost las cookies no se separan por puerto (RS-21).
    /// </summary>
    public const string ApplicationCookieName = "__Host-cryptolab-idp";

    /// <summary>Antiforgery del mismo componente, con el mismo prefijo (RS-21).</summary>
    public const string AntiforgeryCookieName = "__Host-cryptolab-idp-af";

    /// <summary>
    /// Cookie del esquema <c>TwoFactorUserIdScheme</c>: el estado del challenge y,
    /// en el otro flujo, el usuario que ya escribió la contraseña.
    /// </summary>
    public const string TwoFactorUserIdCookieName = "__Host-cryptolab-idp-2fa";

    /// <summary>
    /// Vida de <see cref="TwoFactorUserIdCookieName"/>. Identity fija 5 minutos en
    /// <c>AddTwoFactorUserIdCookie</c> (ASP.NET Core Identity 10.0.15). Aquí queda
    /// explícito y sin deslizamiento.
    /// </summary>
    public static readonly TimeSpan TwoFactorUserIdLifetime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Aplica los nombres, la inactividad deslizante, el tope desde <c>auth_time</c> y
    /// <c>ValidationInterval = 0</c>.
    /// </summary>
    public static void Add(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Las cookies intermedias también llevan el prefijo: si no, el flujo de passkey
        // o de TOTP compartiría el nombre con otro proceso en localhost (RS-21).
        foreach (var (scheme, name) in new (string Scheme, string Name)[]
        {
            (IdentityConstants.ApplicationScheme, ApplicationCookieName),
            (IdentityConstants.ExternalScheme, "__Host-cryptolab-idp-ext"),
            (IdentityConstants.TwoFactorUserIdScheme, TwoFactorUserIdCookieName),
            (IdentityConstants.TwoFactorRememberMeScheme, "__Host-cryptolab-idp-2fa-remember"),
        })
        {
            services.AddOptions<CookieAuthenticationOptions>(scheme)
                .PostConfigure<TimeProvider>(ApplyHostPrefix(name));
        }

        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme)
            .PostConfigure<IOptions<CryptoLabOptions>, TimeProvider>(ApplySessionLifetime);

        // CookieAuthenticationOptions trae SlidingExpiration = true. A mitad de vida, un GET
        // que autentica este esquema reemitía el ticket: el atacante esperaba a que el
        // registro del challenge venciera y repetía el replay (US-02 ❌8).
        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme)
            .PostConfigure(static options =>
            {
                options.SlidingExpiration = false;
                options.ExpireTimeSpan = TwoFactorUserIdLifetime;
            });

        // Quien acertó la contraseña y no tiene TOTP. No autoriza las páginas de la app (RF-12).
        services.AddAuthentication()
            .AddCookie(TotpEnrollment.Scheme, options =>
            {
                options.Cookie.Name = TotpEnrollment.CookieName;
                options.ExpireTimeSpan = TotpEnrollment.Lifetime;
                options.SlidingExpiration = false;
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.Path = "/";
            });
        services.AddOptions<CookieAuthenticationOptions>(TotpEnrollment.Scheme)
            .PostConfigure<TimeProvider>((options, time) => options.TimeProvider = time);

        services.AddAntiforgery(options =>
        {
            options.Cookie.Name = AntiforgeryCookieName;
            // HttpOnly: un script de la página no lee la cookie (OWASP Session Management, RS-21).
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.Path = "/";
        });

        services.AddOptions<SecurityStampValidatorOptions>()
            .Configure<TimeProvider>(static (options, time) =>
            {
                // El valor de Identity es 30 minutos. Con cero, la petición siguiente a un
                // cambio de sello ya no acepta la cookie vieja (RS-22).
                options.ValidationInterval = TimeSpan.Zero;
                options.TimeProvider = time;
                options.OnRefreshingPrincipal = CryptoLabSignInManager.PreserveAuthenticationClaims;
            });
    }

    private static Action<CookieAuthenticationOptions, TimeProvider> ApplyHostPrefix(string name) =>
        (options, time) =>
        {
            options.Cookie.Name = name;
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.Path = "/";
            options.TimeProvider = time;
        };

    private static void ApplySessionLifetime(
        CookieAuthenticationOptions options,
        IOptions<CryptoLabOptions> labOptions,
        TimeProvider time)
    {
        var session = labOptions.Value;
        options.SlidingExpiration = true;
        options.ExpireTimeSpan = TimeSpan.FromMinutes(session.SessionIdleMinutes);
        options.TimeProvider = time;
        options.Events.OnValidatePrincipal = RejectWhenAbsoluteLifetimeEnds;
        options.Events.OnSigningOut = RecordApplicationSignOutAsync;
        // Sin sesión, una página protegida vuelve al TOTP o a la activación, no a un acceso a medias.
        options.Events.OnRedirectToLogin = TotpEnrollment.RedirectUnauthenticatedAsync;
    }

    /// <summary>
    /// Rechaza la cookie cuando pasaron las horas de tope desde <c>auth_time</c>.
    /// La expiración deslizante, sola, renovaría la sesión mientras hubiera actividad (RS-19).
    /// </summary>
    private static async Task RejectWhenAbsoluteLifetimeEnds(CookieValidatePrincipalContext context)
    {
        // El validador del sello cierra la cookie sin decir por qué. El id se guarda antes,
        // porque en ese momento HttpContext.User todavía no está (RS-22, RS-38).
        var userId = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrEmpty(userId))
        {
            context.HttpContext.Items[SecurityAudit.SignOutUserItem] = userId;
        }

        await SecurityStampValidator.ValidatePrincipalAsync(context);
        if (context.Principal?.Identity?.IsAuthenticated != true)
        {
            return;
        }

        var services = context.HttpContext.RequestServices;
        var time = services.GetRequiredService<TimeProvider>();
        var session = services.GetRequiredService<IOptions<CryptoLabOptions>>().Value;
        var authTime = CryptoLabSignInManager.ReadAuthTime(context.Principal);
        var now = time.GetUtcNow().ToUnixTimeSeconds();
        var limitSeconds = (long)TimeSpan.FromHours(session.SessionAbsoluteHours).TotalSeconds;

        // Sin auth_time no hay tope que aplicar: la cookie no se acepta.
        if (authTime is null || now - authTime.Value >= limitSeconds)
        {
            context.HttpContext.Items[SecurityAudit.SignOutCauseItem] = SecurityAudit.CauseAbsoluteLifetime;
            context.RejectPrincipal();
            context.ShouldRenew = false;
            await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        }
    }

    /// <summary>
    /// Anota el cierre de la cookie de aplicación. Si nadie dejó una causa, fue el sello:
    /// es el otro camino que llama a <c>SignOut</c> durante la validación (RS-22).
    /// </summary>
    private static async Task RecordApplicationSignOutAsync(CookieSigningOutContext context)
    {
        var http = context.HttpContext;
        var userId = http.Items[SecurityAudit.SignOutUserItem] as string
            ?? http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var cause = http.Items[SecurityAudit.SignOutCauseItem] as string ?? SecurityAudit.CauseSecurityStamp;
        if (string.IsNullOrEmpty(userId) && cause == SecurityAudit.CauseSecurityStamp)
        {
            return;
        }

        var audit = http.RequestServices.GetRequiredService<SecurityAudit>();
        await audit.RecordAsync(new AuditEntry(
            SecurityAudit.SignOut,
            SecurityAudit.Success,
            userId,
            Cause: cause));
    }
}
