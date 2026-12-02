// Seed de desarrollo de las cuentas (RF-24, T12). Los saldos salen de la configuración
// (nota de T03); este archivo no los copia. Fuera de Development no inserta nada.
using CryptoLab.Api.Data;
using CryptoLab.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CryptoLab.Api;

/// <summary>Cuentas corrientes y de ahorro de los cuatro usuarios, con número fijo.</summary>
/// <remarks>
/// El número no cambia entre ensayos: si fuera aleatorio, <c>reset</c> dejaría otro
/// destino y la demostración no sería la misma (RF-02, RF-24). No son secuenciales.
/// El <c>sub</c> es el de <see cref="LabPeople"/>, el mismo id del servidor de identidad.
/// </remarks>
public static class LabAccounts
{
    /// <summary>Corriente de <c>ana</c>.</summary>
    public static readonly LabAccount AnaChecking = new(LabPeople.Ana, Account.Checking, "4819203746", Guid.Parse("11111111-1111-4111-8111-111111111101"));

    /// <summary>Ahorro de <c>ana</c>.</summary>
    public static readonly LabAccount AnaSavings = new(LabPeople.Ana, Account.Savings, "9028173645", Guid.Parse("11111111-1111-4111-8111-111111111102"));

    /// <summary>Corriente de <c>bruno</c>.</summary>
    public static readonly LabAccount BrunoChecking = new(LabPeople.Bruno, Account.Checking, "7350192846", Guid.Parse("22222222-2222-4222-8222-222222222201"));

    /// <summary>Ahorro de <c>bruno</c>.</summary>
    public static readonly LabAccount BrunoSavings = new(LabPeople.Bruno, Account.Savings, "1509283746", Guid.Parse("22222222-2222-4222-8222-222222222202"));

    /// <summary>Corriente de <c>carla</c>.</summary>
    public static readonly LabAccount CarlaChecking = new(LabPeople.Carla, Account.Checking, "8647201935", Guid.Parse("33333333-3333-4333-8333-333333333301"));

    /// <summary>Ahorro de <c>carla</c>.</summary>
    public static readonly LabAccount CarlaSavings = new(LabPeople.Carla, Account.Savings, "3901748265", Guid.Parse("33333333-3333-4333-8333-333333333302"));

    /// <summary>Corriente de <c>dora</c>.</summary>
    public static readonly LabAccount DoraChecking = new(LabPeople.Dora, Account.Checking, "6284019375", Guid.Parse("44444444-4444-4444-8444-444444444401"));

    /// <summary>Ahorro de <c>dora</c>. El saldo de partida es USD 0 (S-7).</summary>
    public static readonly LabAccount DoraSavings = new(LabPeople.Dora, Account.Savings, "2175938406", Guid.Parse("44444444-4444-4444-8444-444444444402"));

    /// <summary>Las ocho cuentas.</summary>
    public static readonly IReadOnlyList<LabAccount> All =
    [
        AnaChecking,
        AnaSavings,
        BrunoChecking,
        BrunoSavings,
        CarlaChecking,
        CarlaSavings,
        DoraChecking,
        DoraSavings,
    ];
}

/// <summary>Una cuenta del seed: dueño, tipo, número e id estables.</summary>
/// <param name="Person">Titular. Su <see cref="LabPerson.Subject"/> es el dueño.</param>
/// <param name="Kind"><see cref="Account.Checking"/> o <see cref="Account.Savings"/>.</param>
/// <param name="Number">Diez dígitos, no secuenciales (RF-24).</param>
/// <param name="Id">Id que usa la API. No es el número de cuenta.</param>
public sealed record LabAccount(LabPerson Person, string Kind, string Number, Guid Id);

/// <summary>Inserta las cuentas que falten, con el saldo que diga la configuración.</summary>
public static class DevelopmentSeed
{
    /// <summary>Inserta las cuentas que falten. No reescribe un saldo ya movido por un ensayo.</summary>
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
        var database = services.GetRequiredService<ApiDbContext>();
        var balances = services.GetRequiredService<IOptions<CryptoLabOptions>>().Value.Balances;
        await using var transaction = await database.Database.BeginTransactionAsync();
        var created = 0;
        foreach (var account in LabAccounts.All)
        {
            var exists = await database.Accounts.AnyAsync(row =>
                row.OwnerSubject == account.Person.Subject && row.Kind == account.Kind);
            if (exists)
            {
                continue;
            }

            database.Accounts.Add(new Account
            {
                Id = account.Id,
                OwnerSubject = account.Person.Subject,
                Number = account.Number,
                Kind = account.Kind,
                BalanceCents = Balance(account, balances),
                HolderName = account.Person.HolderName,
            });
            created++;
        }

        await database.SaveChangesAsync();
        await transaction.CommitAsync();
        if (created == 0)
        {
            logger.LogInformation("Seed de desarrollo: las cuentas de laboratorio ya estaban.");
            return;
        }

        logger.LogInformation("Seed de desarrollo: se crearon {Count} cuentas de laboratorio.", created);
    }

    private static long Balance(LabAccount account, DemoBalancesOptions balances)
    {
        // Los números viven en appsettings (nota de T03). Copiarlos aquí dejaría
        // el seed y la validación del arranque en desacuerdo (RNF-13).
        if (account.Person.Key == LabPeople.Ana.Key && account.Kind == Account.Checking)
        {
            return balances.AnaCheckingCents;
        }

        if (account.Person.Key == LabPeople.Ana.Key && account.Kind == Account.Savings)
        {
            return balances.AnaSavingsCents;
        }

        if (account.Person.Key == LabPeople.Bruno.Key && account.Kind == Account.Checking)
        {
            return balances.BrunoCheckingCents;
        }

        if (account.Person.Key == LabPeople.Bruno.Key && account.Kind == Account.Savings)
        {
            return balances.BrunoSavingsCents;
        }

        if (account.Person.Key == LabPeople.Carla.Key && account.Kind == Account.Checking)
        {
            return balances.CarlaCheckingCents;
        }

        if (account.Person.Key == LabPeople.Carla.Key && account.Kind == Account.Savings)
        {
            return balances.CarlaSavingsCents;
        }

        if (account.Person.Key == LabPeople.Dora.Key && account.Kind == Account.Checking)
        {
            return balances.DoraCheckingCents;
        }

        if (account.Person.Key == LabPeople.Dora.Key && account.Kind == Account.Savings)
        {
            return balances.DoraSavingsCents;
        }

        throw new InvalidOperationException($"No hay saldo configurado para {account.Person.Key} ({account.Kind}).");
    }
}
