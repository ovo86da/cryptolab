// Sesión del servidor de identidad: auth_time, amr de la passkey y TOTP que no se desactiva (T04).
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using CryptoLab.Common;
using CryptoLab.Identity;
using CryptoLab.Identity.Data;
using CryptoLab.Tests.Hosting;
using CryptoLab.Tests.Tool;
using CryptoLab.Tool;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace CryptoLab.Tests.Identity;

public class IdentitySessionTests
{
    [Fact]
    public async Task PasskeySignIn_AfterRequestsAndStampChange_KeepsAuthTimeAndUsesHwk()
    {
        // US-05 ❌9: quien tiene la cookie hace peticiones y provoca un cambio de sello
        // para que auth_time pase a "ahora" y una reautenticación vieja parezca reciente.
        // auth_time sigue siendo el del inicio. La passkey no queda como amr = pwd.
        // A las 8 horas, aunque la cookie se haya ido renovando, la sesión muere (RS-19).
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        await using var host = await SessionHost.StartAsync(clock);
        using var client = host.CreateClient();

        var sessionCookie = await client.SignInWithPasskeyAsync(host.BaseUri);
        Assert.Contains("secure", sessionCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", sessionCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", sessionCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", sessionCookie, StringComparison.OrdinalIgnoreCase);

        var signedIn = await client.GetSessionAsync();
        Assert.True(signedIn.Authenticated);
        Assert.Equal(["hwk"], signedIn.Amr);
        Assert.DoesNotContain("pwd", signedIn.Amr);
        var authTime = signedIn.AuthTime;
        Assert.Equal(clock.GetUtcNow().ToUnixTimeSeconds().ToString(), authTime);

        clock.Advance(TimeSpan.FromMinutes(3));
        for (var request = 0; request < 3; request++)
        {
            var during = await client.GetSessionAsync();
            Assert.True(during.Authenticated);
            Assert.Equal(authTime, during.AuthTime);
            Assert.Equal(["hwk"], during.Amr);
        }

        // RS-22: la cookie anterior al cambio de sello se rechaza en cuanto pasa algo de tiempo.
        // Con el reloj quieto, Identity no valida (el transcurrido tiene que ser mayor que cero).
        var beforeStamp = client.CopyCookies();
        var stamp = await client.PostAsync(new Uri(host.BaseUri, "/tests/change-stamp"), null);
        Assert.Equal(HttpStatusCode.NoContent, stamp.StatusCode);
        var afterStampCookies = client.CopyCookies();

        clock.Advance(TimeSpan.FromSeconds(1));
        client.ReplaceCookies(beforeStamp);
        var rejected = await client.GetSessionAsync();
        Assert.False(rejected.Authenticated);

        client.ReplaceCookies(afterStampCookies);
        var afterStamp = await client.GetSessionAsync();
        Assert.True(afterStamp.Authenticated);
        Assert.Equal(authTime, afterStamp.AuthTime);
        Assert.Equal(["hwk"], afterStamp.Amr);

        var step = TimeSpan.FromMinutes(10);
        var limit = TimeSpan.FromHours(8);
        var elapsed = TimeSpan.FromMinutes(3);
        while (elapsed + step < limit)
        {
            clock.Advance(step);
            elapsed += step;
            var renewed = await client.GetSessionAsync();
            Assert.True(renewed.Authenticated);
            Assert.Equal(authTime, renewed.AuthTime);
            Assert.Equal(["hwk"], renewed.Amr);
        }

        clock.Advance(limit - elapsed);
        var expired = await client.GetSessionAsync();
        Assert.False(expired.Authenticated);
        Assert.Empty(expired.Amr);
        Assert.Null(expired.AuthTime);
    }

    [Fact]
    public async Task Disable2fa_DirectRequest_RouteMissingAndTotpStaysEnabled()
    {
        // US-06 ❌5: una petición directa a Disable2fa o a ResetAuthenticator dejaría la
        // cuenta solo con contraseña. Las dos rutas no existen y el TOTP sigue activo (RF-16).
        // El POST lleva el token de antiforgery: si la página existiera, el formulario se ejecutaría.
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 30, 15, 0, 0, TimeSpan.Zero));
        await using var host = await SessionHost.StartAsync(clock);
        using var client = host.CreateClient();

        await client.SignInWithPasskeyAsync(host.BaseUri);

        using var scope = host.App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(SessionHost.AnaEmail);
        Assert.NotNull(user);
        Assert.True(await users.GetTwoFactorEnabledAsync(user));

        var manage = await client.GetAsync(new Uri(host.BaseUri, "/Account/Manage/TwoFactorAuthentication"));
        var manageBody = await manage.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, manage.StatusCode);
        Assert.DoesNotContain("Disable2fa", manageBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Disable 2FA", manageBody, StringComparison.Ordinal);
        Assert.DoesNotContain("ResetAuthenticator", manageBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Reset authenticator", manageBody, StringComparison.OrdinalIgnoreCase);

        var token = await client.AntiforgeryTokenAsync(new Uri(host.BaseUri, "/Account/Manage/GenerateRecoveryCodes"));
        foreach (var route in new[] { "/Account/Manage/Disable2fa", "/Account/Manage/ResetAuthenticator" })
        {
            var get = await client.GetAsync(new Uri(host.BaseUri, route));
            Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
            using var body = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
            });
            // Sin la página, el POST no tiene acción: 405. Si existiera, el formulario se ejecutaría.
            var posted = await client.PostAsync(new Uri(host.BaseUri, route), body);
            Assert.Equal(HttpStatusCode.MethodNotAllowed, posted.StatusCode);
        }

        using var check = host.App.Services.CreateScope();
        var again = check.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var stored = await again.FindByEmailAsync(SessionHost.AnaEmail);
        Assert.NotNull(stored);
        Assert.True(await again.GetTwoFactorEnabledAsync(stored));
    }
}

/// <summary>Reloj que las pruebas adelantan. No espera tiempo real.</summary>
internal sealed class MutableTimeProvider : TimeProvider
{
    private DateTimeOffset _utcNow;

    public MutableTimeProvider(DateTimeOffset utcNow) => _utcNow = utcNow;

    public void Advance(TimeSpan by) => _utcNow = _utcNow.Add(by);

    public override DateTimeOffset GetUtcNow() => _utcNow;
}

internal static class CookieAssertions
{
    public static string SessionCookie(HttpResponseMessage response)
    {
        Assert.True(response.Headers.TryGetValues("Set-Cookie", out var cookies));
        var session = cookies!.FirstOrDefault(cookie => cookie.StartsWith("__Host-cryptolab-idp=", StringComparison.Ordinal));
        Assert.NotNull(session);
        return session;
    }
}

/// <summary>Cliente que reenvía las cookies que el servidor acaba de escribir.</summary>
internal sealed class SessionClient : IDisposable
{
    private readonly HttpClient _client;
    private readonly Dictionary<string, string> _cookies = new(StringComparer.Ordinal);

    public SessionClient(HttpClient client) => _client = client;

    public void SetUserAgent(string value) =>
        _client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", value);

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, Uri uri)
    {
        using var request = new HttpRequestMessage(method, uri);
        Apply(request);
        var response = await _client.SendAsync(request);
        Collect(response);
        return response;
    }

    public Task<HttpResponseMessage> PostAsync(Uri uri, HttpContent? content) =>
        PostAsync(uri, content, headers: null);

    /// <summary>
    /// <paramref name="headers"/> deja poner <c>Origin</c> en la prueba del origin fijo (US-02 ❌5).
    /// </summary>
    public async Task<HttpResponseMessage> PostAsync(
        Uri uri,
        HttpContent? content,
        IReadOnlyDictionary<string, string>? headers)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = content };
        if (headers is not null)
        {
            foreach (var header in headers)
            {
                request.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        Apply(request);
        var response = await _client.SendAsync(request);
        Collect(response);
        return response;
    }

    public async Task<HttpResponseMessage> GetAsync(Uri uri)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        Apply(request);
        var response = await _client.SendAsync(request);
        Collect(response);
        return response;
    }

    public async Task<string> SignInWithPasskeyAsync(Uri baseUri)
    {
        // Dos peticiones, como el navegador: la primera deja la cookie con el estado
        // de la aserción y la segunda la presenta. En la misma petición Identity no la ve.
        var begin = await PostAsync(new Uri(baseUri, "/tests/passkey-begin"), null);
        var beginBody = await begin.Content.ReadAsStringAsync();
        Assert.True(begin.StatusCode == HttpStatusCode.NoContent, beginBody);
        var complete = await PostAsync(new Uri(baseUri, "/tests/passkey-complete"), null);
        var completeBody = await complete.Content.ReadAsStringAsync();
        Assert.True(complete.StatusCode == HttpStatusCode.NoContent, completeBody);
        return CookieAssertions.SessionCookie(complete);
    }

    public async Task SignInAgainAsync(Uri baseUri)
    {
        var begin = await PostAsync(new Uri(baseUri, "/tests/passkey-again"), null);
        var beginBody = await begin.Content.ReadAsStringAsync();
        Assert.True(begin.StatusCode == HttpStatusCode.NoContent, beginBody);
        var complete = await PostAsync(new Uri(baseUri, "/tests/passkey-complete"), null);
        var completeBody = await complete.Content.ReadAsStringAsync();
        Assert.True(complete.StatusCode == HttpStatusCode.NoContent, completeBody);
    }

    public Dictionary<string, string> CopyCookies() => new(_cookies, StringComparer.Ordinal);

    public void ReplaceCookies(IReadOnlyDictionary<string, string> cookies)
    {
        _cookies.Clear();
        foreach (var cookie in cookies)
        {
            _cookies[cookie.Key] = cookie.Value;
        }
    }

    public async Task<string> AntiforgeryTokenAsync(Uri page)
    {
        var response = await GetAsync(page);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var match = Regex.Match(
            html,
            "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"",
            RegexOptions.CultureInvariant);
        Assert.True(match.Success);
        return match.Groups[1].Value;
    }

    public async Task<SessionView> GetSessionAsync()
    {
        var response = await GetAsync(new Uri(_client.BaseAddress!, "/tests/session"));
        response.EnsureSuccessStatusCode();
        var view = await response.Content.ReadFromJsonAsync<SessionView>();
        return view ?? new SessionView(false, null, []);
    }

    public void Dispose() => _client.Dispose();

    private void Apply(HttpRequestMessage request)
    {
        if (_cookies.Count == 0)
        {
            return;
        }

        request.Headers.TryAddWithoutValidation(
            "Cookie",
            string.Join("; ", _cookies.Select(cookie => $"{cookie.Key}={cookie.Value}")));
    }

    private void Collect(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var values))
        {
            return;
        }

        foreach (var value in values)
        {
            var pair = value.Split(';', 2)[0];
            var separator = pair.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            var name = pair[..separator];
            var cookie = pair[(separator + 1)..];
            if (cookie.Length == 0)
            {
                _cookies.Remove(name);
            }
            else
            {
                _cookies[name] = cookie;
            }
        }
    }
}

internal sealed record SessionView(bool Authenticated, string? AuthTime, string[] Amr);

internal sealed class SessionHost : IAsyncDisposable
{
    public const string AnaEmail = "ana@cryptolab.test";

    private readonly string _dataDirectory;

    private SessionHost(WebApplication app, string dataDirectory, Uri baseUri, string webClientSecret)
    {
        App = app;
        _dataDirectory = dataDirectory;
        BaseUri = baseUri;
        WebClientSecret = webClientSecret;
    }

    public WebApplication App { get; }

    public Uri BaseUri { get; }

    /// <summary>Texto de <c>web-client.secret</c> de este host. No se escribe en el log.</summary>
    public string WebClientSecret { get; }

    public string DatabasePath => Path.Combine(_dataDirectory, "identity.db");

    public SessionClient CreateClient(bool allowAutoRedirect = true)
    {
        var client = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = allowAutoRedirect,
            UseCookies = false,
            ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
        })
        {
            BaseAddress = BaseUri,
        };
        return new SessionClient(client);
    }

    public static Task<SessionHost> StartAsync(MutableTimeProvider clock) =>
        StartAsync(clock, useRealPasskeyHandler: false, configureApp: null);

    /// <summary>
    /// <paramref name="useRealPasskeyHandler"/> deja el <c>PasskeyHandler</c> de Identity.
    /// Las pruebas de T04 y T06 lo sustituyen: no tienen una firma que presentar.
    /// <paramref name="configureApp"/> corre antes de escuchar.
    /// <paramref name="logs"/> recibe el log con los niveles de los appsettings del
    /// servidor de identidad, para buscar secretos (RS-39).
    /// </summary>
    public static async Task<SessionHost> StartAsync(
        MutableTimeProvider clock,
        bool useRealPasskeyHandler,
        Action<WebApplication>? configureApp,
        CollectingLoggerProvider? logs = null)
    {
        using var keys = new TempDirectory();
        var master = LabKeySamples.NewKey();
        var pepper = LabKeySamples.NewKey();
        LabKeySamples.Write(keys.Path, CryptoLabStartup.MasterKeyFileName, master);
        LabKeySamples.Write(keys.Path, CryptoLabStartup.PepperKeyFileName, pepper);
        var secretBytes = LabKeySamples.NewKey();
        LabKeySamples.Write(keys.Path, CryptoLabStartup.WebClientSecretFileName, secretBytes);
        var webClientSecret = File.ReadAllText(Path.Combine(keys.Path, CryptoLabStartup.WebClientSecretFileName)).Trim();
        var data = Path.Combine(Path.GetTempPath(), "cryptolab-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(data);
        var values = CryptoLabConfiguration.Valid(keys.Path);
        values["ConnectionStrings:DefaultConnection"] = $"DataSource={Path.Combine(data, "identity.db")}";

        var app = CryptoLabIdentityHost.Create([], builder =>
        {
            // SecurePolicy = Always rechaza el antiforgery si la petición no es HTTPS (RS-21).
            builder.WebHost.UseUrls("https://127.0.0.1:0");
            builder.Environment.EnvironmentName = Environments.Development;
            builder.Services.AddSingleton<TimeProvider>(clock);
            CryptoLabConfiguration.Apply(builder, values);
            if (logs is not null)
            {
                // Los niveles son los que trae el servidor de identidad, no unos de la
                // prueba: así se ve lo que la consola de la demostración mostraría (RS-39).
                builder.Configuration.AddInMemoryCollection(ShippedLogLevels());
                builder.Logging.AddProvider(logs);
            }
        }, services =>
        {
            if (!useRealPasskeyHandler)
            {
                // AddSignInManager registra el handler real. Aquí no hay firma que presentar.
                services.RemoveAll<IPasskeyHandler<ApplicationUser>>();
                services.AddScoped<IPasskeyHandler<ApplicationUser>, AcceptingPasskeyHandler>();
            }
        });
        app.MapPost("/tests/passkey-begin", BeginPasskeySignInAsync).DisableAntiforgery();
        app.MapPost("/tests/passkey-again", BeginPasskeySignInAgainAsync).DisableAntiforgery();
        app.MapPost("/tests/passkey-complete", CompletePasskeySignInAsync).DisableAntiforgery();
        app.MapPost("/tests/change-stamp", ChangeStampAsync).DisableAntiforgery();
        app.MapGet("/tests/session", ReadSession);
        configureApp?.Invoke(app);
        await app.StartAsync();
        var address = app.Urls.Single();
        return new SessionHost(app, data, new Uri(address), webClientSecret);
    }

    /// <summary>
    /// Sección <c>Logging</c> de <c>appsettings.json</c> y <c>appsettings.Development.json</c>
    /// del servidor de identidad, en ese orden: la demostración corre en Development.
    /// Solo esa sección: el resto (la semilla, la base) lo fija la prueba.
    /// </summary>
    private static Dictionary<string, string?> ShippedLogLevels()
    {
        var root = RepositoryLayout.Find(AppContext.BaseDirectory)?.Root
            ?? throw new InvalidOperationException("La prueba debe correr dentro del repositorio.");
        var project = Path.Combine(root, "src", "CryptoLab.Identity");
        var shipped = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(project, "appsettings.json"), optional: false)
            .AddJsonFile(Path.Combine(project, "appsettings.Development.json"), optional: false)
            .Build();
        return shipped.GetSection("Logging").AsEnumerable()
            .Where(pair => pair.Value is not null)
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
    }

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();
        if (Directory.Exists(_dataDirectory))
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
    }

    private static async Task<IResult> BeginPasskeySignInAsync(
        UserManager<ApplicationUser> users,
        SignInManager<ApplicationUser> signIn)
    {
        var user = new ApplicationUser
        {
            UserName = AnaEmail,
            Email = AnaEmail,
            EmailConfirmed = true,
            TwoFactorEnabled = true,
        };
        var created = await users.CreateAsync(user);
        if (!created.Succeeded)
        {
            return Results.BadRequest(string.Join(' ', created.Errors.Select(error => error.Code)));
        }

        // La gestión del TOTP muestra la sección del autenticador solo si hay clave.
        // Así la prueba ve el sitio donde la plantilla enlazaba ResetAuthenticator.
        var key = await users.ResetAuthenticatorKeyAsync(user);
        if (!key.Succeeded)
        {
            return Results.BadRequest(string.Join(' ', key.Errors.Select(error => error.Code)));
        }

        // Deja en la cookie el id del usuario. La firma de la passkey se comprueba en T08.
        await signIn.MakePasskeyRequestOptionsAsync(user);
        return Results.NoContent();
    }

    private static async Task<IResult> BeginPasskeySignInAgainAsync(
        HttpContext httpContext,
        UserManager<ApplicationUser> users,
        SignInManager<ApplicationUser> signIn)
    {
        var user = await users.GetUserAsync(httpContext.User);
        if (user is null)
        {
            return Results.Unauthorized();
        }

        // Misma cuenta, inicio nuevo: auth_time pasa a ser ahora (prompt=login).
        await signIn.MakePasskeyRequestOptionsAsync(user);
        return Results.NoContent();
    }

    private static async Task<IResult> CompletePasskeySignInAsync(SignInManager<ApplicationUser> signIn)
    {
        var result = await signIn.PasskeySignInAsync("{}");
        return result.Succeeded
            ? Results.NoContent()
            : Results.BadRequest(result.ToString());
    }

    private static async Task<IResult> ChangeStampAsync(
        HttpContext httpContext,
        UserManager<ApplicationUser> users,
        SignInManager<ApplicationUser> signIn)
    {
        var user = await users.GetUserAsync(httpContext.User);
        if (user is null)
        {
            return Results.Unauthorized();
        }

        // Igual que una página que cambia el sello y renueva la cookie actual (RS-22).
        await users.UpdateSecurityStampAsync(user);
        await signIn.RefreshSignInAsync(user);
        return Results.NoContent();
    }

    private static IResult ReadSession(HttpContext httpContext)
    {
        if (httpContext.User.Identity?.IsAuthenticated != true)
        {
            return Results.Json(new SessionView(false, null, []));
        }

        var amr = httpContext.User.FindAll("amr").Select(claim => claim.Value).ToArray();
        var authTime = httpContext.User.FindFirst("auth_time")?.Value;
        return Results.Json(new SessionView(true, authTime, amr));
    }
}

/// <summary>
/// Sustituye al verificador de passkeys solo en la prueba, para que <c>PasskeySignInAsync</c>
/// llegue a escribir los claims. No está registrado en la aplicación.
/// </summary>
public sealed class AcceptingPasskeyHandler(UserManager<ApplicationUser> users) : IPasskeyHandler<ApplicationUser>
{
    /// <summary>La prueba no registra passkeys. T08 cubre el alta.</summary>
    public Task<PasskeyCreationOptionsResult> MakeCreationOptionsAsync(PasskeyUserEntity userEntity, HttpContext httpContext) =>
        throw new NotSupportedException();

    /// <summary>Guarda el id del usuario en el estado que viaja en la cookie de la aserción.</summary>
    public Task<PasskeyRequestOptionsResult> MakeRequestOptionsAsync(ApplicationUser? user, HttpContext httpContext) =>
        Task.FromResult(new PasskeyRequestOptionsResult
        {
            RequestOptionsJson = "{}",
            AssertionState = user?.Id,
        });

    /// <summary>La prueba no atestigua passkeys. T08 cubre el alta.</summary>
    public Task<PasskeyAttestationResult> PerformAttestationAsync(PasskeyAttestationContext context) =>
        throw new NotSupportedException();

    /// <summary>No verifica la firma. La comprobación criptográfica es de T08.</summary>
    public async Task<PasskeyAssertionResult<ApplicationUser>> PerformAssertionAsync(PasskeyAssertionContext context)
    {
        var user = await users.FindByIdAsync(context.AssertionState!);
        if (user is null)
        {
            return PasskeyAssertionResult.Fail<ApplicationUser>(new PasskeyException("No está el usuario de la prueba."));
        }

        var passkey = new UserPasskeyInfo(
            credentialId: [1, 2, 3, 4],
            publicKey: [5, 6, 7, 8],
            createdAt: DateTimeOffset.UnixEpoch,
            signCount: 1,
            transports: [],
            isUserVerified: true,
            isBackupEligible: false,
            isBackedUp: false,
            attestationObject: [9],
            clientDataJson: [10]);
        return PasskeyAssertionResult.Success(passkey, user);
    }
}
