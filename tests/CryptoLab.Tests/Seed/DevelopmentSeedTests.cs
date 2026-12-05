// Seed de desarrollo (T12): usuarios de RF-01, cuentas de RF-24 y el rechazo fuera
// de Development (US-21 ❌6). reset borra la base; el arranque vuelve al estado inicial.
using System.Text.Json;
using CryptoLab.Api;
using CryptoLab.Api.Data;
using CryptoLab.Common;
using CryptoLab.Identity;
using CryptoLab.Identity.Data;
using CryptoLab.Tests.Hosting;
using CryptoLab.Tool;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OpenIddict.Abstractions;
using IdentitySeed = CryptoLab.Identity.DevelopmentSeed;

namespace CryptoLab.Tests.Seed;

public class DevelopmentSeedTests
{
    [Fact]
    public void DevelopmentSettings_TurnTheSeedOn()
    {
        // up y dotnet run cargan este archivo solo en Development. Sin la clave, el
        // arranque real no crearía a los cuatro (RF-01).
        var layout = RepositoryLayout.Find(AppContext.BaseDirectory)!;
        foreach (var project in new[] { "CryptoLab.Identity", "CryptoLab.Api" })
        {
            using var json = JsonDocument.Parse(File.ReadAllText(
                Path.Combine(layout.Root, "src", project, "appsettings.Development.json")));
            Assert.True(json.RootElement.GetProperty("CryptoLab").GetProperty(LabSeed.ConfigurationKey).GetBoolean());
        }
    }

    [Fact]
    public void LabAccounts_AreStableTenDigitsAndNotSequential()
    {
        // RF-24: diez dígitos, no secuenciales, y el mismo número después de reset.
        var numbers = LabAccounts.All.Select(account => account.Number).ToList();
        Assert.Equal(LabAccounts.All.Count, numbers.Distinct().Count());
        Assert.Equal(LabPeople.All.Count * 2, LabAccounts.All.Count);
        Assert.All(numbers, number => Assert.Matches("^[0-9]{10}$", number));
        var ordered = numbers.Select(long.Parse).Order().ToArray();
        for (var index = 1; index < ordered.Length; index++)
        {
            Assert.NotEqual(ordered[index - 1] + 1, ordered[index]);
        }

        Assert.Equal(LabPeople.All.Count, LabPeople.All.Select(person => person.Subject).Distinct().Count());
        Assert.All(LabPeople.All, person => Assert.EndsWith("@cryptolab.test", person.Email, StringComparison.Ordinal));
        // El ejemplo de RF-27 sale del nombre de bruno, no de un texto armado en la prueba.
        Assert.Equal("Br*** T.", HolderNames.Mask(LabPeople.Bruno.HolderName));
    }

    [Fact]
    public async Task Start_EnvironmentOtherThanDevelopment_DoesNotCreateLabUsers()
    {
        // US-21 ❌6: un entorno que no es Development no precarga ana, bruno, carla ni dora,
        // aunque la clave del seed esté encendida (alguien copió appsettings de Development).
        // El cliente OIDC sí se registra: lo necesita cualquier entorno (T05).
        using var lab = new SeedLab(seed: true, environment: Environments.Production);

        await using (var identity = lab.CreateIdentity())
        {
            AssertDoesNotLeak(lab.IdentityLogs);
            await using var scope = identity.Services.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Empty(database.Users);
            Assert.Null(await users.FindByEmailAsync(LabPeople.Ana.Email));
            Assert.Null(await users.FindByEmailAsync(LabPeople.Dora.Email));
            var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
            Assert.NotNull(await applications.FindByClientIdAsync(OpenIddictServerSetup.WebClientId));
        }

        await using (var api = lab.CreateApi())
        {
            AssertDoesNotLeak(lab.ApiLogs);
            await using var scope = api.Services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<ApiDbContext>();
            Assert.Empty(database.Accounts);
            Assert.Empty(database.Movements);
        }
    }

    [Fact]
    public async Task Start_DevelopmentWithoutTheFlag_DoesNotCreateLabUsers()
    {
        // Las pruebas de identidad arrancan en Development y dan de alta a ana. Si el seed
        // corriera solo por el entorno, esa alta chocaría con la usuaria precargada.
        using var lab = new SeedLab(seed: false, environment: Environments.Development);

        await using var identity = lab.CreateIdentity();
        await using var scope = identity.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Empty(database.Users);

        await using var api = lab.CreateApi();
        await using var apiScope = api.Services.CreateAsyncScope();
        Assert.Empty(apiScope.ServiceProvider.GetRequiredService<ApiDbContext>().Accounts);
    }

    [Fact]
    public async Task Start_Development_CreatesUsersTotpAndConfiguredBalances()
    {
        // RF-01 y RF-24. El saldo de bruno no es el de appsettings.json: el seed tiene
        // que leer CryptoLab:Balances (nota de T03), no un literal copiado.
        using var lab = new SeedLab(seed: true, environment: Environments.Development);
        lab.Values["CryptoLab:Balances:BrunoCheckingCents"] = "424242";

        await using var identity = lab.CreateIdentity();
        AssertDoesNotLeak(lab.IdentityLogs);
        await using (var scope = identity.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(LabPeople.All.Count, database.Users.Count());
            foreach (var person in LabPeople.All)
            {
                var user = await users.FindByEmailAsync(person.Email);
                Assert.NotNull(user);
                Assert.Equal(person.Subject, user.Id);
                Assert.Equal(person.Email, user.UserName);
                Assert.True(user.EmailConfirmed);
                Assert.True(await users.CheckPasswordAsync(user, IdentitySeed.PasswordFor(person)));
                Assert.DoesNotContain(IdentitySeed.PasswordFor(person), user.PasswordHash, StringComparison.Ordinal);
                var seed = IdentitySeed.TotpSeedFor(person);
                var key = await users.GetAuthenticatorKeyAsync(user);
                if (seed is null)
                {
                    Assert.False(await users.GetTwoFactorEnabledAsync(user));
                    Assert.Null(key);
                    Assert.False(database.UserTokens.Any(token => token.UserId == user.Id && token.Name == "AuthenticatorKey"));
                    continue;
                }

                Assert.True(await users.GetTwoFactorEnabledAsync(user));
                Assert.Equal(seed, key);
                var stored = database.UserTokens.Single(token => token.UserId == user.Id && token.Name == "AuthenticatorKey");
                Assert.StartsWith("totp1:", stored.Value, StringComparison.Ordinal);
                Assert.DoesNotContain(seed, stored.Value, StringComparison.Ordinal);
            }

            var ana = (await users.FindByEmailAsync(LabPeople.Ana.Email))!;
            var time = identity.Services.GetRequiredService<TimeProvider>();
            var code = TotpCode.Format(TotpCode.Compute(
                IdentitySeed.AnaTotpSeed,
                (ulong)TotpCode.StepAt(time.GetUtcNow())));
            Assert.True(await users.VerifyTwoFactorTokenAsync(
                ana,
                ReplayResistantTotpProvider.ProviderName,
                code));
        }

        await using var api = lab.CreateApi();
        AssertDoesNotLeak(lab.ApiLogs);
        await using var apiScope = api.Services.CreateAsyncScope();
        var accounts = apiScope.ServiceProvider.GetRequiredService<ApiDbContext>();
        Assert.Equal(LabAccounts.All.Count, accounts.Accounts.Count());
        Assert.Empty(accounts.Movements);
        foreach (var expected in LabAccounts.All)
        {
            var row = accounts.Accounts.Single(account => account.Id == expected.Id);
            Assert.Equal(expected.Person.Subject, row.OwnerSubject);
            Assert.Equal(expected.Number, row.Number);
            Assert.Equal(expected.Kind, row.Kind);
            Assert.Equal(expected.Person.HolderName, row.HolderName);
        }

        Assert.Equal(1_500_000, accounts.Accounts.Single(account => account.Id == LabAccounts.AnaChecking.Id).BalanceCents);
        Assert.Equal(500_000, accounts.Accounts.Single(account => account.Id == LabAccounts.AnaSavings.Id).BalanceCents);
        Assert.Equal(424_242, accounts.Accounts.Single(account => account.Id == LabAccounts.BrunoChecking.Id).BalanceCents);
        Assert.Equal(20_000, accounts.Accounts.Single(account => account.Id == LabAccounts.BrunoSavings.Id).BalanceCents);
        Assert.Equal(10_000, accounts.Accounts.Single(account => account.Id == LabAccounts.CarlaChecking.Id).BalanceCents);
        Assert.Equal(100_000, accounts.Accounts.Single(account => account.Id == LabAccounts.CarlaSavings.Id).BalanceCents);
        Assert.Equal(100_000, accounts.Accounts.Single(account => account.Id == LabAccounts.DoraChecking.Id).BalanceCents);
        Assert.Equal(0, accounts.Accounts.Single(account => account.Id == LabAccounts.DoraSavings.Id).BalanceCents);
    }

    [Fact]
    public async Task Reset_AfterDemoChanges_RestoresInitialUsersAndBalances()
    {
        // Hecho cuando de T02, que allí solo pudo ver la base vacía: keys init (lo hace
        // el montaje, con la herramienta), cambios de un ensayo, reset y un arranque en
        // Development devuelven RF-01 y RF-24. Un reinicio sin reset no deshace el ensayo.
        using var lab = new SeedLab(seed: true, environment: Environments.Development);

        await using (var identity = lab.CreateIdentity())
        await using (var api = lab.CreateApi())
        {
            await using var scope = identity.Services.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var dora = (await users.FindByEmailAsync(LabPeople.Dora.Email))!;
            Assert.True((await users.SetTwoFactorEnabledAsync(dora, true)).Succeeded);

            await using var apiScope = api.Services.CreateAsyncScope();
            var database = apiScope.ServiceProvider.GetRequiredService<ApiDbContext>();
            var bruno = database.Accounts.Single(account => account.Id == LabAccounts.BrunoChecking.Id);
            bruno.BalanceCents = 1;
            database.Movements.Add(new Movement
            {
                Id = Guid.NewGuid(),
                AccountId = bruno.Id,
                OccurredAt = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero),
                Kind = Movement.Debit,
                AmountCents = 1,
                CounterpartyMaskedHolder = "An*** Q.",
                CounterpartyAccountLast4 = "3746",
                BalanceAfterCents = 1,
            });
            database.SaveChanges();
        }

        await using (var identity = lab.CreateIdentity())
        {
            // El ensayo le activó el TOTP. Un reinicio no vuelve a imponer el estado
            // inicial: eso solo lo hace reset, que borra la base (RF-02).
            await using var scope = identity.Services.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var dora = (await users.FindByEmailAsync(LabPeople.Dora.Email))!;
            Assert.True(await users.GetTwoFactorEnabledAsync(dora));
        }

        await using (var api = lab.CreateApi())
        {
            await using var scope = api.Services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<ApiDbContext>();
            Assert.Equal(1, database.Accounts.Single(account => account.Id == LabAccounts.BrunoChecking.Id).BalanceCents);
            Assert.Single(database.Movements);
        }

        // El pool de este proceso seguiría viendo la base ya borrada. "up" no tiene ese
        // problema: reset se ejecuta con los componentes detenidos.
        SqliteConnection.ClearAllPools();
        DataReset.DeleteDatabases(lab.DataDirectory);

        await using (var identity = lab.CreateIdentity())
        {
            await using var scope = identity.Services.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var dora = (await users.FindByEmailAsync(LabPeople.Dora.Email))!;
            Assert.False(await users.GetTwoFactorEnabledAsync(dora));
            Assert.Null(await users.GetAuthenticatorKeyAsync(dora));
            var ana = (await users.FindByEmailAsync(LabPeople.Ana.Email))!;
            Assert.True(await users.CheckPasswordAsync(ana, IdentitySeed.AnaPassword));
            Assert.True(await users.GetTwoFactorEnabledAsync(ana));
        }

        await using (var api = lab.CreateApi())
        {
            await using var scope = api.Services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<ApiDbContext>();
            Assert.Equal(80_000, database.Accounts.Single(account => account.Id == LabAccounts.BrunoChecking.Id).BalanceCents);
            Assert.Equal(0, database.Accounts.Single(account => account.Id == LabAccounts.DoraSavings.Id).BalanceCents);
            Assert.Empty(database.Movements);
            Assert.Equal(LabAccounts.All.Count, database.Accounts.Count());
        }

        Assert.True(File.Exists(Path.Combine(lab.DataDirectory, "keys", KeyFiles.MasterKeyFileName)));
    }

    private static void AssertDoesNotLeak(CollectingLoggerProvider logs)
    {
        foreach (var text in logs.Messages)
        {
            Assert.DoesNotContain(IdentitySeed.AnaPassword, text, StringComparison.Ordinal);
            Assert.DoesNotContain(IdentitySeed.BrunoPassword, text, StringComparison.Ordinal);
            Assert.DoesNotContain(IdentitySeed.CarlaPassword, text, StringComparison.Ordinal);
            Assert.DoesNotContain(IdentitySeed.DoraPassword, text, StringComparison.Ordinal);
            Assert.DoesNotContain(IdentitySeed.AnaTotpSeed, text, StringComparison.Ordinal);
            Assert.DoesNotContain(IdentitySeed.BrunoTotpSeed, text, StringComparison.Ordinal);
            Assert.DoesNotContain(IdentitySeed.CarlaTotpSeed, text, StringComparison.Ordinal);
            Assert.DoesNotContain("otpauth://", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    private sealed class SeedLab : IDisposable
    {
        public SeedLab(bool seed, string environment)
        {
            DataDirectory = Path.Combine(Path.GetTempPath(), "cryptolab-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(DataDirectory);
            var keys = Path.Combine(DataDirectory, "keys");
            var created = KeyFiles.Init(keys);
            Assert.True(created.Succeeded, string.Join(", ", created.AlreadyExisting));
            Values = CryptoLabConfiguration.Valid(keys);
            Values["CryptoLab:LoadDevelopmentSeed"] = seed ? "true" : "false";
            EnvironmentName = environment;
        }

        public string DataDirectory { get; }

        public Dictionary<string, string?> Values { get; }

        public CollectingLoggerProvider IdentityLogs { get; } = new();

        public CollectingLoggerProvider ApiLogs { get; } = new();

        private string EnvironmentName { get; }

        public WebApplication CreateIdentity()
        {
            var values = new Dictionary<string, string?>(Values)
            {
                ["ConnectionStrings:DefaultConnection"] = $"DataSource={Path.Combine(DataDirectory, "identity.db")}",
            };
            return CryptoLabIdentityHost.Create([], builder => Configure(builder, CryptoLabComponent.Identity, values, IdentityLogs));
        }

        public WebApplication CreateApi()
        {
            var values = new Dictionary<string, string?>(Values)
            {
                ["ConnectionStrings:DefaultConnection"] = $"DataSource={Path.Combine(DataDirectory, "api.db")}",
            };
            return CryptoLabApiHost.Create([], builder => Configure(builder, CryptoLabComponent.Api, values, ApiLogs));
        }

        public void Dispose()
        {
            if (Directory.Exists(DataDirectory))
            {
                Directory.Delete(DataDirectory, recursive: true);
            }
        }

        private void Configure(
            WebApplicationBuilder builder,
            CryptoLabComponent component,
            Dictionary<string, string?> values,
            CollectingLoggerProvider logs)
        {
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Environment.EnvironmentName = EnvironmentName;
            builder.UseComponentSettings(component);
            builder.Logging.AddProvider(logs);
            builder.Logging.SetMinimumLevel(LogLevel.Information);
            CryptoLabConfiguration.Apply(builder, values);
        }
    }
}
