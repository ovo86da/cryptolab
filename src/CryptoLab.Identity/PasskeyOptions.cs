// Opciones de passkey del servidor de identidad: UV, atestación y origin (T08).
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;

namespace CryptoLab.Identity;

/// <summary>
/// Límites y opciones de passkey. No salen de la configuración: un appsettings podría
/// ampliar la lista de origins o el máximo de credenciales (RS-12, RS-13).
/// </summary>
public static class PasskeyOptions
{
    /// <summary>
    /// RP ID. RS-12: el dominio del servidor de identidad, sin puerto. Identity, si no se fija,
    /// usa el host de la petición, así que un header <c>Host</c> distinto cambiaría el RP ID.
    /// </summary>
    public const string RelyingPartyId = "localhost";

    /// <summary>
    /// Único origin de la lista fija. Puertos del plan: el servidor de identidad es
    /// <c>https://localhost:7101</c>. Sin esta lista, Identity acepta el origin cuando coincide
    /// con el header <c>Origin</c> de la misma petición (POC 0001, sorpresa S2, RS-12).
    /// </summary>
    public const string RelyingPartyOrigin = "https://localhost:7101";

    /// <summary>
    /// Verificación de usuario. RS-10: se fija aunque sea el valor por defecto, porque con
    /// <c>preferred</c> el servidor acepta el flag UV en 0 (POC 0001, comprobación 5).
    /// </summary>
    public const string UserVerificationRequired = "required";

    /// <summary>
    /// Sin atestación. RS-11: se acepta cualquier autenticador que cumpla con UV. Se fija
    /// explícito; si queda vacío, el navegador igual usa <c>none</c>, pero las opciones
    /// que se le envían no lo dirían.
    /// </summary>
    public const string AttestationNone = "none";

    /// <summary>RF-10 y RS-13: como máximo 10 passkeys por usuario.</summary>
    public const int MaxPasskeysPerUser = 10;

    /// <summary>
    /// RS-13: el nombre es texto del usuario. 200 es el tope de la plantilla de Identity;
    /// uno más largo se rechaza.
    /// </summary>
    public const int MaxPasskeyNameLength = 200;

    /// <summary>Registra las opciones en Identity.</summary>
    public static void Add(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // IMemoryCache viene con ASP.NET Core. El registro de challenges (RS-12) vive ahí.
        // El reloj es el de la app: si la caché usara el del sistema, la prueba adelantaría
        // la cookie y la entrada seguiría vigente.
        services.AddMemoryCache();
        services.AddOptions<MemoryCacheOptions>()
            .Configure<TimeProvider>(static (options, time) => options.Clock = new MemoryCacheClock(time));
        services.AddSingleton<ConsumedPasskeyChallenges>();

        services.Configure<IdentityPasskeyOptions>(options =>
        {
            options.ServerDomain = RelyingPartyId;
            options.UserVerificationRequirement = UserVerificationRequired;
            options.AttestationConveyancePreference = AttestationNone;
            // La lista es de un solo origin. crossOrigin es un iframe de otro sitio
            // (WebAuthn nivel 3): tampoco entra, aunque el origin del cliente coincidiera.
            options.ValidateOrigin = static context => ValueTask.FromResult(
                !context.CrossOrigin
                && string.Equals(context.Origin, RelyingPartyOrigin, StringComparison.Ordinal));
        });
    }

    /// <summary>
    /// Reloj de <see cref="IMemoryCache"/>. La propiedad sigue siendo
    /// <c>ISystemClock</c> y no acepta el <see cref="TimeProvider"/> de la app.
    /// </summary>
    private sealed class MemoryCacheClock(TimeProvider time) : Microsoft.Extensions.Internal.ISystemClock
    {
        public DateTimeOffset UtcNow => time.GetUtcNow();
    }
}
