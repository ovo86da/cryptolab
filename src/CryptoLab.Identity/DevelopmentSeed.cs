// Seed de desarrollo del servidor de identidad (RF-01, T12). Fuera de Development
// no crea usuarios (US-21 ❌6). El cliente OIDC lo registra T05 en todos los entornos.
using CryptoLab.Common;
using CryptoLab.Identity.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CryptoLab.Identity;

/// <summary>Crea <c>ana</c>, <c>bruno</c>, <c>carla</c> y <c>dora</c> si todavía no están.</summary>
/// <remarks>
/// Las contraseñas y las semillas TOTP son ficticias y solo se escriben cuando
/// <see cref="LabSeed.IsEnabled"/> es verdadero (RF-01). No son claves del sistema:
/// esas siguen fuera del repositorio (RS-35). No se registran (RS-39).
/// Un reinicio no las vuelve a imponer: <c>reset</c> borra la base y el arranque
/// siguiente, ya vacía, las crea otra vez (RF-02).
/// </remarks>
public static class DevelopmentSeed
{
    /// <summary>Contraseña ficticia de <c>ana</c>. Cumple el validador de Identity y pasa de 12 caracteres (RS-01).</summary>
    public const string AnaPassword = "Ana-Laboratorio-1";

    /// <summary>Contraseña ficticia de <c>bruno</c>.</summary>
    public const string BrunoPassword = "Bruno-Laboratorio-1";

    /// <summary>Contraseña ficticia de <c>carla</c>.</summary>
    public const string CarlaPassword = "Carla-Laboratorio-1";

    /// <summary>Contraseña ficticia de <c>dora</c>. No tiene semilla TOTP (RF-12).</summary>
    public const string DoraPassword = "Dora-Laboratorio-1";

    /// <summary>
    /// Semilla TOTP ficticia de <c>ana</c>, en Base32, el formato de la app autenticadora.
    /// No es un secreto de producción: es el valor fijo del laboratorio (RF-01).
    /// </summary>
    public const string AnaTotpSeed = "AAAAAAAABBBBBBBBCCCCCCCCDDDDDDDD";

    /// <summary>Semilla TOTP ficticia de <c>bruno</c>. Distinta de la de <c>ana</c> (US-22 ❌10).</summary>
    public const string BrunoTotpSeed = "BBBBBBBBCCCCCCCCDDDDDDDDEEEEEEEE";

    /// <summary>Semilla TOTP ficticia de <c>carla</c>.</summary>
    public const string CarlaTotpSeed = "CCCCCCCCDDDDDDDDEEEEEEEEFFFFFFFF";

    /// <summary>Inserta a quien falte. Si ya está, no toca su contraseña ni su TOTP.</summary>
    public static async Task EnsureAsync(
        IServiceProvider services,
        IHostEnvironment environment,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (!LabSeed.IsEnabled(environment, configuration))
        {
            return;
        }

        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("CryptoLab.Seed");
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var store = (IUserAuthenticatorKeyStore<ApplicationUser>)services.GetRequiredService<IUserStore<ApplicationUser>>();
        var database = services.GetRequiredService<ApplicationDbContext>();

        // Una sola transacción: si falla a la mitad, el siguiente arranque no se encuentra
        // a ana creada y sin TOTP y se salta el arreglo (RF-02).
        await using var transaction = await database.Database.BeginTransactionAsync();
        var created = 0;
        foreach (var person in LabPeople.All)
        {
            if (await users.FindByEmailAsync(person.Email) is not null)
            {
                continue;
            }

            await CreateAsync(users, store, person);
            created++;
        }

        await transaction.CommitAsync();
        if (created == 0)
        {
            logger.LogInformation("Seed de desarrollo: los usuarios de laboratorio ya estaban.");
            return;
        }

        // Sin correos, contraseñas ni semillas: el log del operador no es un almacén (RS-39).
        logger.LogInformation("Seed de desarrollo: se crearon {Count} usuarios de laboratorio.", created);
    }

    /// <summary>Contraseña ficticia de esa persona. La de <c>dora</c> también: entra para activar el TOTP.</summary>
    public static string PasswordFor(LabPerson person)
    {
        ArgumentNullException.ThrowIfNull(person);

        if (person.Key == LabPeople.Ana.Key)
        {
            return AnaPassword;
        }

        if (person.Key == LabPeople.Bruno.Key)
        {
            return BrunoPassword;
        }

        if (person.Key == LabPeople.Carla.Key)
        {
            return CarlaPassword;
        }

        if (person.Key == LabPeople.Dora.Key)
        {
            return DoraPassword;
        }

        throw new InvalidOperationException($"No hay contraseña de laboratorio para {person.Key}.");
    }

    /// <summary>Semilla ficticia, o <c>null</c> si esa persona no lleva TOTP (<c>dora</c>).</summary>
    public static string? TotpSeedFor(LabPerson person)
    {
        ArgumentNullException.ThrowIfNull(person);

        if (person.Key == LabPeople.Ana.Key)
        {
            return AnaTotpSeed;
        }

        if (person.Key == LabPeople.Bruno.Key)
        {
            return BrunoTotpSeed;
        }

        if (person.Key == LabPeople.Carla.Key)
        {
            return CarlaTotpSeed;
        }

        if (person.Key == LabPeople.Dora.Key)
        {
            return null;
        }

        throw new InvalidOperationException($"No hay semilla de laboratorio para {person.Key}.");
    }

    private static async Task CreateAsync(
        UserManager<ApplicationUser> users,
        IUserAuthenticatorKeyStore<ApplicationUser> store,
        LabPerson person)
    {
        var user = new ApplicationUser
        {
            // El mismo texto que la API guarda como dueño. Si cada arranque inventara un GUID,
            // las cuentas quedarían de otra persona (RF-01).
            Id = person.Subject,
            UserName = person.Email,
            Email = person.Email,
            EmailConfirmed = true,
        };
        Require(await users.CreateAsync(user, PasswordFor(person)), person.Key);

        var seed = TotpSeedFor(person);
        if (seed is null)
        {
            return;
        }

        // El almacén cifra la semilla con el id del usuario (RS-07). SetTwoFactorEnabledAsync
        // guarda el usuario y el token pendiente en el mismo SaveChanges.
        await store.SetAuthenticatorKeyAsync(user, seed, CancellationToken.None);
        Require(await users.SetTwoFactorEnabledAsync(user, true), person.Key);
    }

    private static void Require(IdentityResult result, string key)
    {
        if (result.Succeeded)
        {
            return;
        }

        var codes = string.Join(", ", result.Errors.Select(error => error.Code));
        throw new InvalidOperationException($"No se pudo preparar el usuario de laboratorio {key}: {codes}.");
    }
}
