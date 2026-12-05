// Hash con pepper, bloqueo progresivo y passkey bloqueada (T06).
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using CryptoLab.Common;
using CryptoLab.Identity;
using CryptoLab.Identity.Data;
using CryptoLab.Tests.Hosting;
using CryptoLab.Tests.Tool;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace CryptoLab.Tests.Identity;

public class PasswordLockoutTests
{
    private const string Password = "Contraseña-de-prueba-1";
    private const string OtherPassword = "Otra-contraseña-distinta-2";
    private const string WrongPassword = "Contraseña-incorrecta-9";

    [Fact]
    public async Task PasswordSignIn_AfterRepeatedFailures_RejectsTheCorrectPasswordUntilTheLockoutGrows()
    {
        // US-01 ❌9: varias contraseñas incorrectas bloquean la cuenta. Durante el bloqueo
        // también se rechaza la correcta. La duración crece (1, luego 5 minutos). El inicio
        // que vuelve a dejarla en 1 minuto es el que termina el TOTP, no la contraseña sola
        // (pregunta 6, RS-04, T07).
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        const string email = "carla@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: false);

        for (var attempt = 0; attempt < 4; attempt++)
        {
            var rejected = await client.PostLoginAsync(host.BaseUri, email, WrongPassword);
            Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
            Assert.Contains("no se pudo iniciar sesión.", WebUtility.HtmlDecode(await rejected.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        var locked = await client.PostLoginAsync(host.BaseUri, email, WrongPassword);
        AssertLockedOut(locked);
        var correctWhileLocked = await client.PostLoginAsync(host.BaseUri, email, Password);
        AssertLockedOut(correctWhileLocked);
        var first = await host.ReloadAsync(email);
        Assert.Equal(1, first.LockoutCount);
        Assert.Equal(clock.GetUtcNow().AddMinutes(1), first.LockoutEnd);

        clock.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await client.PostLoginAsync(host.BaseUri, email, WrongPassword);
        }

        var stillShort = await client.PostLoginAsync(host.BaseUri, email, Password);
        AssertLockedOut(stillShort);
        var second = await host.ReloadAsync(email);
        Assert.Equal(2, second.LockoutCount);
        Assert.Equal(clock.GetUtcNow().AddMinutes(5), second.LockoutEnd);

        clock.Advance(TimeSpan.FromMinutes(1));
        AssertLockedOut(await client.PostLoginAsync(host.BaseUri, email, Password));

        clock.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(1));
        // La contraseña sola no termina el inicio ni reinicia la escala (T07, pregunta 6).
        var entered = await client.PostLoginAsync(host.BaseUri, email, Password);
        Assert.Equal(HttpStatusCode.Redirect, entered.StatusCode);
        Assert.Contains("/Account/ActivateTotp", entered.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.Equal(2, (await host.ReloadAsync(email)).LockoutCount);
        await client.ActivateTotpAsync(host, email);
        Assert.Equal(0, (await host.ReloadAsync(email)).LockoutCount);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await client.PostLoginAsync(host.BaseUri, email, WrongPassword);
        }

        var afterSuccess = await host.ReloadAsync(email);
        Assert.Equal(1, afterSuccess.LockoutCount);
        Assert.Equal(clock.GetUtcNow().AddMinutes(1), afterSuccess.LockoutEnd);
    }

    [Fact]
    public async Task TotpSignIn_AfterRepeatedFailures_RejectsAValidCodeWhileLocked()
    {
        // US-01 ❌6: con la contraseña ya acertada, varios TOTP incorrectos bloquean la
        // cuenta por un tiempo que crece. Durante el bloqueo se rechaza hasta un código
        // válido. Acertar la contraseña no reinicia la escala; solo el inicio completo.
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        const string email = "carla@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: true);

        AssertNotLockedOut(await client.PostLoginAsync(host.BaseUri, email, Password));
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var wrong = await client.PostTotpAsync(host.BaseUri, WrongCode(attempt));
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
            Assert.Contains("el código de la app autenticadora no es válido.", WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        AssertLockedOut(await client.PostTotpAsync(host.BaseUri, WrongCode(4)));
        AssertLockedOut(await client.PostTotpAsync(host.BaseUri, await host.CurrentTotpAsync(email)));
        var first = await host.ReloadAsync(email);
        Assert.Equal(1, first.LockoutCount);
        Assert.Equal(clock.GetUtcNow().AddMinutes(1), first.LockoutEnd);

        clock.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));
        AssertNotLockedOut(await client.PostLoginAsync(host.BaseUri, email, Password));
        Assert.Equal(1, (await host.ReloadAsync(email)).LockoutCount);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await client.PostTotpAsync(host.BaseUri, WrongCode(attempt));
        }

        var second = await host.ReloadAsync(email);
        Assert.Equal(2, second.LockoutCount);
        Assert.Equal(clock.GetUtcNow().AddMinutes(5), second.LockoutEnd);
        AssertLockedOut(await client.PostTotpAsync(host.BaseUri, await host.CurrentTotpAsync(email)));

        clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        // La cookie del TOTP dura 5 minutos. Al adelantar el reloj hay que volver a
        // escribir la contraseña, como haría la persona cuando el bloqueo ya pasó.
        AssertNotLockedOut(await client.PostLoginAsync(host.BaseUri, email, Password));
        var entered = await client.PostTotpAsync(host.BaseUri, await host.CurrentTotpAsync(email));
        AssertNotLockedOut(entered);
        Assert.Equal(0, (await host.ReloadAsync(email)).LockoutCount);
    }

    [Fact]
    public async Task PromptLogin_PasswordFailures_AddToTheSameLockoutAsSignIn()
    {
        // US-05 ❌7, por la contraseña: prompt=login vuelve a Login.razor (T05). Tres fallos
        // en el inicio y dos en esa página son los mismos cinco, y el quinto bloquea al minuto.
        // Los fallos de TOTP en la página de reautenticación los cuenta T09 (RS-15).
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        const string email = "ana@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: false);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            var rejected = await client.PostLoginAsync(host.BaseUri, email, WrongPassword);
            Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
            Assert.Contains("no se pudo iniciar sesión.", WebUtility.HtmlDecode(await rejected.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        Assert.Equal(3, (await host.ReloadAsync(email)).AccessFailedCount);
        var authorize = await client.GetAsync(AuthorizeWithPromptLogin(host.BaseUri));
        Assert.Equal(HttpStatusCode.Found, authorize.StatusCode);
        var location = authorize.Headers.Location ?? throw new InvalidOperationException("prompt=login no redirigió.");
        Assert.Contains("/Account/Login", location.ToString(), StringComparison.Ordinal);
        var login = new Uri(host.BaseUri, location);

        var fourth = await client.PostLoginAsync(login, email, WrongPassword);
        Assert.Equal(HttpStatusCode.OK, fourth.StatusCode);
        Assert.Contains("no se pudo iniciar sesión.", WebUtility.HtmlDecode(await fourth.Content.ReadAsStringAsync()), StringComparison.Ordinal);

        AssertLockedOut(await client.PostLoginAsync(login, email, WrongPassword));
        var locked = await host.ReloadAsync(email);
        Assert.Equal(1, locked.LockoutCount);
        Assert.Equal(clock.GetUtcNow().AddMinutes(1), locked.LockoutEnd);
        AssertLockedOut(await client.PostLoginAsync(login, email, Password));
    }

    private static Uri AuthorizeWithPromptLogin(Uri baseUri)
    {
        var query = new Dictionary<string, string?>
        {
            ["client_id"] = OpenIddictServerSetup.WebClientId,
            ["redirect_uri"] = OpenIddictServerSetup.RedirectUri,
            ["response_type"] = "code",
            ["scope"] = "openid",
            ["code_challenge"] = Pkce.Challenge(Pkce.Verifier()),
            ["code_challenge_method"] = "S256",
            ["state"] = "estado",
            ["prompt"] = "login",
        };
        return new Uri(QueryHelpers.AddQueryString(new Uri(baseUri, "/connect/authorize").AbsoluteUri, query));
    }

    [Fact]
    public async Task PasskeySignIn_WhileAccountIsLocked_IsRejected()
    {
        // Pregunta 18 y RS-59: el bloqueo frena también la passkey. Identity 10.0 lo hace
        // en PreSignInCheck, después de la aserción; esta prueba lo confirma. Cuando el
        // minuto pasa, la misma passkey entra.
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        await using var host = await LockoutHost.StartAsync(clock, acceptPasskeys: true);
        using var client = host.CreateClient();
        const string email = "ana@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: false);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await client.PostLoginAsync(host.BaseUri, email, WrongPassword);
        }

        Assert.Equal(1, (await host.ReloadAsync(email)).LockoutCount);
        var locked = await client.PasskeySignInAsync(host.BaseUri, email);
        Assert.True(locked.IsLockedOut);
        Assert.False(locked.Succeeded);

        clock.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));
        var entered = await client.PasskeySignInAsync(host.BaseUri, email);
        Assert.True(entered.Succeeded);
        Assert.False(entered.IsLockedOut);
    }

    [Fact]
    public async Task PasskeySignIn_AfterFailuresAndLockout_ResetsBothCounts()
    {
        // Pregunta 6: el último inicio exitoso incluye la passkey. Si no se reinician
        // los contadores, los fallos viejos se suman y quien entra siempre con passkey
        // llega a 60 minutos sin volver a empezar.
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        await using var host = await LockoutHost.StartAsync(clock, acceptPasskeys: true);
        using var client = host.CreateClient();
        const string email = "ana@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: false);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            await client.PostLoginAsync(host.BaseUri, email, WrongPassword);
        }

        Assert.Equal(3, (await host.ReloadAsync(email)).AccessFailedCount);
        var afterThree = await client.PasskeySignInAsync(host.BaseUri, email);
        Assert.True(afterThree.Succeeded);
        var reset = await host.ReloadAsync(email);
        Assert.Equal(0, reset.AccessFailedCount);
        Assert.Equal(0, reset.LockoutCount);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await client.PostLoginAsync(host.BaseUri, email, WrongPassword);
        }

        Assert.Equal(1, (await host.ReloadAsync(email)).LockoutCount);
        clock.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));
        var afterLock = await client.PasskeySignInAsync(host.BaseUri, email);
        Assert.True(afterLock.Succeeded);
        var cleared = await host.ReloadAsync(email);
        Assert.Equal(0, cleared.AccessFailedCount);
        Assert.Equal(0, cleared.LockoutCount);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await client.PostLoginAsync(host.BaseUri, email, WrongPassword);
        }

        var again = await host.ReloadAsync(email);
        Assert.Equal(1, again.LockoutCount);
        Assert.Equal(clock.GetUtcNow().AddMinutes(1), again.LockoutEnd);
    }

    [Fact]
    public async Task RecoveryCode_Failures_CountTowardTheSameLockout()
    {
        // RS-04: Identity no cuenta un código de recuperación mal puesto. Aquí sí, y uno
        // que sí es válido no entra mientras la cuenta está bloqueada ni se consume.
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        const string email = "bruno@cryptolab.test";
        var code = await host.CreateUserWithRecoveryCodeAsync(email, Password);

        AssertNotLockedOut(await client.PostLoginAsync(host.BaseUri, email, Password));
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var wrong = await client.PostRecoveryCodeAsync(host.BaseUri, $"no-es-codigo-{attempt}");
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        }

        AssertLockedOut(await client.PostRecoveryCodeAsync(host.BaseUri, "tampoco-este"));
        AssertLockedOut(await client.PostRecoveryCodeAsync(host.BaseUri, code));
        Assert.Equal(1, (await host.ReloadAsync(email)).LockoutCount);

        clock.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));
        AssertNotLockedOut(await client.PostLoginAsync(host.BaseUri, email, Password));
        var entered = await client.PostRecoveryCodeAsync(host.BaseUri, code);
        Assert.Equal(HttpStatusCode.Redirect, entered.StatusCode);
        var enteredLocation = entered.Headers.Location;
        Assert.NotNull(enteredLocation);
        var enteredPath = enteredLocation.IsAbsoluteUri ? enteredLocation.AbsolutePath : enteredLocation.OriginalString;
        Assert.Equal("/", enteredPath);
        Assert.Equal(0, (await host.ReloadAsync(email)).LockoutCount);
    }

    [Fact]
    public async Task Login_UnknownPepperVersion_LooksLikeAWrongPassword()
    {
        // US-22 ❌8: el hash guardado pasa a pep1:99. Quien escribe la contraseña buena
        // ve lo mismo que con una contraseña mala, sin la versión ni una excepción.
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        const string email = "ana@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: false);

        var wrong = await client.PostLoginAsync(host.BaseUri, email, WrongPassword);
        var wrongBody = await wrong.Content.ReadAsStringAsync();

        using (var scope = host.App.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByEmailAsync(email);
            Assert.NotNull(user);
            user.PasswordHash = user.PasswordHash!.Replace("pep1:1:", "pep1:99:", StringComparison.Ordinal);
            Assert.True((await users.UpdateAsync(user)).Succeeded);
        }

        var unknown = await client.PostLoginAsync(host.BaseUri, email, Password);
        var unknownBody = await unknown.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Equal(unknown.StatusCode, wrong.StatusCode);
        Assert.Contains("no se pudo iniciar sesión.", WebUtility.HtmlDecode(wrongBody), StringComparison.Ordinal);
        Assert.Contains("no se pudo iniciar sesión.", WebUtility.HtmlDecode(unknownBody), StringComparison.Ordinal);
        // El token de antiforgery puede contener "99" por azar. El mensaje visible no.
        var message = MessageAround(WebUtility.HtmlDecode(unknownBody), "no se pudo iniciar sesión.");
        Assert.DoesNotContain("pep1", message, StringComparison.Ordinal);
        Assert.DoesNotContain("99", message, StringComparison.Ordinal);
        Assert.DoesNotContain("versión", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Exception", unknownBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StoredHash_WithoutThePepper_IsNotAPbkdf2Hash()
    {
        // US-22 ❌2: en la base queda el sobre, no el PBKDF2. Con otra clave de pepper
        // la contraseña no verifica y no hay un hash de Identity que atacar.
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        await using var host = await LockoutHost.StartAsync(clock);
        const string email = "ana@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: false);
        var stored = (await host.ReloadAsync(email)).PasswordHash!;

        Assert.StartsWith("pep1:1:", stored, StringComparison.Ordinal);
        Assert.DoesNotContain("AQAAAA", stored, StringComparison.Ordinal);
        Assert.ThrowsAny<FormatException>(() => Convert.FromBase64String(stored));

        var user = await host.ReloadAsync(email);
        var other = new PepperKeyRing(1, new Dictionary<int, byte[]> { [1] = RandomNumberGenerator.GetBytes(32) });
        var hasher = new PepperedPasswordHasher<ApplicationUser>(
            new PasswordHasher<ApplicationUser>(Microsoft.Extensions.Options.Options.Create(new PasswordHasherOptions())),
            other);
        Assert.Equal(PasswordVerificationResult.Failed, hasher.VerifyHashedPassword(user, stored, Password));
    }

    [Fact]
    public async Task StoredHash_CopiedToAnotherUser_DoesNotVerify()
    {
        // US-22 ❌3: se copia el hash cifrado de ana a la fila de bruno. La contraseña
        // de ana no abre la cuenta de bruno.
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        await using var host = await LockoutHost.StartAsync(clock);
        await host.CreateUserAsync("ana@cryptolab.test", Password, twoFactor: false);
        await host.CreateUserAsync("bruno@cryptolab.test", OtherPassword, twoFactor: false);

        using var scope = host.App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var ana = await users.FindByEmailAsync("ana@cryptolab.test");
        var bruno = await users.FindByEmailAsync("bruno@cryptolab.test");
        Assert.NotNull(ana);
        Assert.NotNull(bruno);
        bruno.PasswordHash = ana.PasswordHash;
        var updated = await users.UpdateAsync(bruno);
        Assert.True(updated.Succeeded, string.Join(' ', updated.Errors.Select(error => error.Code)));

        Assert.False(await users.CheckPasswordAsync(bruno, Password));
        Assert.True(await users.CheckPasswordAsync(ana, Password));
    }

    [Fact]
    public async Task CheckPassword_WhenStoredIterationsAreLower_RehashesAt220000()
    {
        // RS-02: un hash de 100.000 iteraciones, al verificar, se vuelve a guardar cifrado
        // y con 220.000. El sobre sigue siendo pep1.
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        await using var host = await LockoutHost.StartAsync(clock);
        const string email = "ana@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: false);

        using var scope = host.App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var holder = scope.ServiceProvider.GetRequiredService<LabKeyHolder>();
        var user = await users.FindByEmailAsync(email);
        Assert.NotNull(user);
        var pepper = holder.Current!.Pepper;
        var weak = new PepperedPasswordHasher<ApplicationUser>(
            new PasswordHasher<ApplicationUser>(Microsoft.Extensions.Options.Options.Create(
                new PasswordHasherOptions { IterationCount = 100_000 })),
            PepperKeyRing.FromCurrentKey(pepper));
        user.PasswordHash = weak.HashPassword(user, Password);
        Assert.True((await users.UpdateAsync(user)).Succeeded);

        Assert.True(await users.CheckPasswordAsync(user, Password));
        var stored = (await users.FindByIdAsync(user.Id))!.PasswordHash!;
        Assert.StartsWith("pep1:1:", stored, StringComparison.Ordinal);
        Assert.Equal(220_000, InnerIterations(user.Id, stored, pepper));
    }

    private static string MessageAround(string html, string marker)
    {
        var index = html.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(index >= 0);
        var start = Math.Max(0, index - 40);
        var end = Math.Min(html.Length, index + marker.Length + 40);
        return html[start..end];
    }

    private static void AssertLockedOut(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("Account/Lockout", response.Headers.Location?.OriginalString, StringComparison.Ordinal);
    }

    private static void AssertNotLockedOut(HttpResponseMessage response)
    {
        var location = response.Headers.Location?.OriginalString ?? "";
        Assert.DoesNotContain("Account/Lockout", location, StringComparison.Ordinal);
    }

    private static string WrongCode(int attempt) => (100_000 + attempt).ToString();

    private static int InnerIterations(string userId, string stored, byte[] key)
    {
        var blob = Convert.FromBase64String(stored.Split(':')[2]);
        var plaintext = new byte[blob.Length - 28];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(
            blob.AsSpan(0, 12),
            blob.AsSpan(28),
            blob.AsSpan(12, 16),
            plaintext,
            Encoding.UTF8.GetBytes($"{userId}|1"));
        var inner = Convert.FromBase64String(Encoding.UTF8.GetString(plaintext));
        return (inner[5] << 24) | (inner[6] << 16) | (inner[7] << 8) | inner[8];
    }
}

/// <summary>Respuesta de los endpoints de prueba que no son la página de inicio.</summary>
internal sealed record LockoutSignInView(bool Succeeded, bool IsLockedOut);

internal sealed class LockoutHost : IAsyncDisposable
{
    private readonly string _dataDirectory;

    private LockoutHost(WebApplication app, string dataDirectory, Uri baseUri, IReadOnlyList<string> keyFiles)
    {
        App = app;
        _dataDirectory = dataDirectory;
        BaseUri = baseUri;
        KeyFiles = keyFiles;
    }

    public WebApplication App { get; }

    public Uri BaseUri { get; }

    /// <summary>
    /// Contenido de <c>master.key</c>, <c>pepper.key</c> y <c>web-client.secret</c>, en ese
    /// orden. La prueba de RS-41 los busca en el log.
    /// </summary>
    public IReadOnlyList<string> KeyFiles { get; }

    /// <summary>Secreto del cliente <c>cryptolab-web</c>, para pedir tokens como la web.</summary>
    public string WebClientSecret => KeyFiles[2];

    public static async Task<LockoutHost> StartAsync(
        MutableTimeProvider clock,
        bool acceptPasskeys = false,
        CollectingLoggerProvider? logs = null)
    {
        using var keys = new TempDirectory();
        LabKeySamples.Write(keys.Path, CryptoLabStartup.MasterKeyFileName, LabKeySamples.NewKey());
        LabKeySamples.Write(keys.Path, CryptoLabStartup.PepperKeyFileName, LabKeySamples.NewKey());
        LabKeySamples.Write(keys.Path, CryptoLabStartup.WebClientSecretFileName, LabKeySamples.NewKey());
        var data = Path.Combine(Path.GetTempPath(), "cryptolab-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(data);
        var keyFiles = new[]
        {
            CryptoLabStartup.MasterKeyFileName,
            CryptoLabStartup.PepperKeyFileName,
            CryptoLabStartup.WebClientSecretFileName,
        }.Select(name => File.ReadAllText(Path.Combine(keys.Path, name)).Trim()).ToArray();
        var values = CryptoLabConfiguration.Valid(keys.Path);
        values["ConnectionStrings:DefaultConnection"] = $"DataSource={Path.Combine(data, "identity.db")}";

        var app = CryptoLabIdentityHost.Create([], builder =>
        {
            builder.WebHost.UseUrls("https://127.0.0.1:0");
            builder.Environment.EnvironmentName = Environments.Development;
            builder.UseComponentSettings(CryptoLabComponent.Identity);
            builder.Services.AddSingleton<TimeProvider>(clock);
            if (logs is not null)
            {
                builder.Logging.AddProvider(logs);
                builder.Logging.SetMinimumLevel(LogLevel.Debug);
            }

            CryptoLabConfiguration.Apply(builder, values);
        }, services =>
        {
            if (!acceptPasskeys)
            {
                return;
            }

            // La firma de la passkey se prueba en T08. Aquí solo importa el bloqueo.
            services.RemoveAll<IPasskeyHandler<ApplicationUser>>();
            services.AddScoped<IPasskeyHandler<ApplicationUser>, AcceptingPasskeyHandler>();
        });
        app.MapPost("/tests/passkey-begin", BeginPasskeyAsync).DisableAntiforgery();
        app.MapPost("/tests/passkey-complete", CompletePasskeyAsync).DisableAntiforgery();
        // La casilla ya no escribe esta cookie. La prueba de US-01 ❌3 la pide como la dejaba Identity.
        app.MapPost("/tests/remember-machine", RememberMachineAsync).DisableAntiforgery();
        await app.StartAsync();
        return new LockoutHost(app, data, new Uri(app.Urls.Single()), keyFiles);
    }

    public SessionClient CreateClient() =>
        new(new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
        })
        {
            BaseAddress = BaseUri,
        });

    public async Task CreateUserAsync(string email, string password, bool twoFactor)
    {
        using var scope = App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
        };
        var created = await users.CreateAsync(user, password);
        Assert.True(created.Succeeded, string.Join(' ', created.Errors.Select(error => error.Code)));
        if (!twoFactor)
        {
            return;
        }

        Assert.True((await users.ResetAuthenticatorKeyAsync(user)).Succeeded);
        Assert.True((await users.SetTwoFactorEnabledAsync(user, true)).Succeeded);
    }

    public async Task<string> CreateUserWithRecoveryCodeAsync(string email, string password)
    {
        using var scope = App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            TwoFactorEnabled = true,
        };
        var created = await users.CreateAsync(user, password);
        Assert.True(created.Succeeded, string.Join(' ', created.Errors.Select(error => error.Code)));
        Assert.True((await users.ResetAuthenticatorKeyAsync(user)).Succeeded);
        Assert.True((await users.SetTwoFactorEnabledAsync(user, true)).Succeeded);
        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10);
        Assert.NotNull(codes);
        return codes.First();
    }

    public async Task<string> AuthenticatorKeyAsync(string email)
    {
        using var scope = App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email);
        Assert.NotNull(user);
        var key = await users.GetAuthenticatorKeyAsync(user);
        Assert.False(string.IsNullOrEmpty(key));
        return key;
    }

    public async Task<string> AuthenticatorTokenAsync(string email) =>
        await TokenAsync(email, "AuthenticatorKey");

    public async Task<string> RecoveryCodeTokenAsync(string email) =>
        await TokenAsync(email, "RecoveryCodes");

    public async Task CopyAuthenticatorTokenAsync(string fromEmail, string toEmail)
    {
        using var scope = App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var from = await users.FindByEmailAsync(fromEmail);
        var to = await users.FindByEmailAsync(toEmail);
        Assert.NotNull(from);
        Assert.NotNull(to);
        var tokens = db.Set<IdentityUserToken<string>>();
        var source = await tokens.AsNoTracking().SingleAsync(token =>
            token.UserId == from.Id && token.Name == "AuthenticatorKey");
        var target = await tokens.SingleAsync(token => token.UserId == to.Id && token.Name == "AuthenticatorKey");
        target.Value = source.Value;
        await db.SaveChangesAsync();
    }

    private async Task<string> TokenAsync(string email, string name)
    {
        using var scope = App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email);
        Assert.NotNull(user);
        var token = await db.Set<IdentityUserToken<string>>().AsNoTracking().SingleAsync(item =>
            item.UserId == user.Id && item.Name == name);
        return token.Value!;
    }

    public async Task<string> CurrentTotpAsync(string email)
    {
        using var scope = App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email);
        Assert.NotNull(user);
        // GenerateAsync del proveedor de Identity devuelve vacío: el código no se envía,
        // lo calcula la app autenticadora. La prueba usa el mismo HMAC-SHA1 y el paso
        // de 30 s que ValidateAsync (.NET 10), con el reloj real.
        var key = await users.GetAuthenticatorKeyAsync(user);
        Assert.False(string.IsNullOrEmpty(key));
        // El proveedor usa el TimeProvider inyectado, no el reloj del sistema (pregunta 14).
        var time = App.Services.GetRequiredService<TimeProvider>();
        var step = (ulong)TotpCode.StepAt(time.GetUtcNow());
        return TotpCode.Format(TotpCode.Compute(key, step));
    }

    public async Task<ApplicationUser> ReloadAsync(string email)
    {
        using var scope = App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email);
        Assert.NotNull(user);
        return user;
    }

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();
        if (Directory.Exists(_dataDirectory))
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
    }

    private static async Task<IResult> RememberMachineAsync(
        string email,
        SignInManager<ApplicationUser> signIn,
        UserManager<ApplicationUser> users)
    {
        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            return Results.NotFound();
        }

        await signIn.RememberTwoFactorClientAsync(user);
        return Results.NoContent();
    }

    private static async Task<IResult> BeginPasskeyAsync(
        HttpContext httpContext,
        UserManager<ApplicationUser> users,
        SignInManager<ApplicationUser> signIn)
    {
        var user = await users.FindByEmailAsync(httpContext.Request.Query["email"].ToString());
        if (user is null)
        {
            return Results.NotFound();
        }

        await signIn.MakePasskeyRequestOptionsAsync(user);
        return Results.NoContent();
    }

    private static async Task<IResult> CompletePasskeyAsync(SignInManager<ApplicationUser> signIn)
    {
        var result = await signIn.PasskeySignInAsync("{}");
        return Results.Json(new LockoutSignInView(result.Succeeded, result.IsLockedOut));
    }
}

internal static class LockoutClient
{
    public static async Task<HttpResponseMessage> PostLoginAsync(this SessionClient client, Uri target, string email, string password)
    {
        // target es la raíz del host, o la página de inicio a la que llevó prompt=login.
        var loginPage = target.AbsolutePath.Contains("/Account/Login", StringComparison.Ordinal)
            ? target
            : new Uri(target, "/Account/Login");
        var token = await client.AntiforgeryTokenAsync(loginPage);
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "login",
            ["__RequestVerificationToken"] = token,
            ["Input.Email"] = email,
            ["Input.Password"] = password,
        });
        return await client.PostAsync(loginPage, body);
    }

    public static Task<HttpResponseMessage> PostTotpAsync(this SessionClient client, Uri baseUri, string code) =>
        client.PostTotpAsync(baseUri, code, rememberMachine: false);

    public static async Task<HttpResponseMessage> PostTotpAsync(
        this SessionClient client,
        Uri baseUri,
        string code,
        bool rememberMachine)
    {
        var page = new Uri(baseUri, "/Account/LoginWith2fa");
        var token = await client.AntiforgeryTokenAsync(page);
        var fields = new Dictionary<string, string>
        {
            ["_handler"] = "login-with-2fa",
            ["__RequestVerificationToken"] = token,
            ["Input.TwoFactorCode"] = code,
        };
        if (rememberMachine)
        {
            // La página ya no tiene la casilla. Un cliente viejo todavía puede mandar el campo.
            fields["Input.RememberMachine"] = "true";
        }

        using var body = new FormUrlEncodedContent(fields);
        return await client.PostAsync(page, body);
    }

    public static async Task ActivateTotpAsync(this SessionClient client, LockoutHost host, string email)
    {
        var page = new Uri(host.BaseUri, "/Account/ActivateTotp");
        // El GET crea la semilla. El código se calcula después, con el reloj de la prueba.
        var token = await client.AntiforgeryTokenAsync(page);
        var code = await host.CurrentTotpAsync(email);
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "activate-totp",
            ["__RequestVerificationToken"] = token,
            ["Input.Code"] = code,
        });
        var response = await client.PostAsync(page, body);
        var html = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, html);
        Assert.Contains("recovery-code", html, StringComparison.Ordinal);
    }

    public static async Task<HttpResponseMessage> PostActivateAsync(this SessionClient client, Uri baseUri, string code)
    {
        var page = new Uri(baseUri, "/Account/ActivateTotp");
        var token = await client.AntiforgeryTokenAsync(page);
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "activate-totp",
            ["__RequestVerificationToken"] = token,
            ["Input.Code"] = code,
        });
        return await client.PostAsync(page, body);
    }

    public static async Task<HttpResponseMessage> PostTotpToAsync(this SessionClient client, Uri baseUri, string relative, string code)
    {
        var page = new Uri(baseUri, relative);
        var token = await client.AntiforgeryTokenAsync(page);
        return await client.PostTotpWithTokenAsync(page, token, code);
    }

    public static async Task<HttpResponseMessage> PostTotpWithTokenAsync(this SessionClient client, Uri page, string token, string code)
    {
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "login-with-2fa",
            ["__RequestVerificationToken"] = token,
            ["Input.TwoFactorCode"] = code,
        });
        return await client.PostAsync(page, body);
    }

    public static async Task<HttpResponseMessage> PostRecoveryCodeAsync(this SessionClient client, Uri baseUri, string code)
    {
        var page = new Uri(baseUri, "/Account/LoginWithRecoveryCode");
        var token = await client.AntiforgeryTokenAsync(page);
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "login-with-recovery-code",
            ["__RequestVerificationToken"] = token,
            ["Input.RecoveryCode"] = code,
        });
        return await client.PostAsync(page, body);
    }

    public static async Task<LockoutSignInView> PasskeySignInAsync(this SessionClient client, Uri baseUri, string email)
    {
        var begin = await client.PostAsync(new Uri(baseUri, "/tests/passkey-begin?email=" + Uri.EscapeDataString(email)), null);
        Assert.Equal(HttpStatusCode.NoContent, begin.StatusCode);
        var complete = await client.PostAsync(new Uri(baseUri, "/tests/passkey-complete"), null);
        var body = await complete.Content.ReadAsStringAsync();
        Assert.True(complete.StatusCode == HttpStatusCode.OK, body);
        return JsonSerializer.Deserialize<LockoutSignInView>(body, JsonOptions)
            ?? throw new InvalidOperationException(body);
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
}
