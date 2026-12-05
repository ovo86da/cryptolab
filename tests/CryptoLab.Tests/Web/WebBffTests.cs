// Sesión de la BFF: cookie robada, inactividad de 15 minutos, tope de 8 horas, renovación
// revocada, ReturnUrl de /login, step-up ajeno y CSRF (T17, S02).
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using CryptoLab.Common;
using CryptoLab.Tests.Hosting;
using CryptoLab.Tests.Identity;
using CryptoLab.Tests.Tool;
using CryptoLab.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace CryptoLab.Tests.Web;

public class WebBffTests
{
    private const string AccessToken = "access-ana";
    private const string RefreshToken = "refresh-ana";
    private const string IdToken = "id-ana";

    [Fact]
    public async Task StolenCookie_AfterLogout_IsRejectedEvenIfRevocationFails()
    {
        // US-12 ❌4: el atacante copió la cookie de ana antes del cierre. La revocación
        // en el servidor de identidad falla y, aun así, el ticket ya no está: la web
        // no acepta la copia. El log no recibe el refresh token ni el secreto (RS-39).
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        await using var authority = await FakeAuthority.StartAsync();
        authority.RevokeStatus = StatusCodes.Status500InternalServerError;
        await using var host = await WebLab.StartAsync(clock, authority);
        using var client = host.CreateClient();
        await client.EstablishAsync(host, expiresInSeconds: 3600);

        var stolen = client.CopyCookies();
        var token = await client.AntiforgeryTokenAsync(new Uri(host.BaseUri, "/"));
        var logout = await client.PostAsync(
            new Uri(host.BaseUri, "/logout"),
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
            }));
        var location = logout.Headers.Location?.ToString() ?? "";

        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.Contains("/connect/endsession", location, StringComparison.Ordinal);
        Assert.Contains("id_token_hint=" + IdToken, location, StringComparison.Ordinal);
        Assert.Contains(
            Uri.EscapeDataString(WebSession.PostLogoutRedirectUri),
            location,
            StringComparison.Ordinal);
        Assert.Equal(1, authority.RevokeCalls);
        Assert.Equal(RefreshToken, authority.LastRevokedToken);
        Assert.Equal(host.ClientSecret, authority.LastClientSecret);

        client.ReplaceCookies(stolen);
        var replay = await client.ReadMeAsync(host);
        Assert.False(replay.Authenticated);
        var log = string.Join('\n', host.Logs.Messages);
        Assert.DoesNotContain(RefreshToken, log, StringComparison.Ordinal);
        Assert.DoesNotContain(host.ClientSecret, log, StringComparison.Ordinal);
        Assert.Contains("se cierra la sesión de la web igual", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refresh_AfterAbsoluteLifetime_DoesNotExtendTheSession()
    {
        // US-13 ❌3, lado de la web: ana sigue activa casi 8 horas y el servidor de
        // tokens entregaría un access token nuevo. Al cumplirse el tope desde auth_time
        // la web no renueva: la actividad no alarga la sesión (RS-19).
        var start = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(start);
        await using var authority = await FakeAuthority.StartAsync();
        authority.RefreshReturnsInvalidGrant = false;
        await using var host = await WebLab.StartAsync(clock, authority);
        using var client = host.CreateClient();
        await client.EstablishAsync(host, expiresInSeconds: 9 * 60 * 60);

        var limit = start.AddHours(8);
        while (clock.GetUtcNow().AddMinutes(14) < limit.AddMinutes(-1))
        {
            clock.Advance(TimeSpan.FromMinutes(14));
            var during = await client.ReadMeAsync(host);
            Assert.True(during.Authenticated);
            Assert.Equal("ana", during.Subject);
        }

        var stolen = client.CopyCookies();
        var refreshes = authority.RefreshCalls;
        clock.Advance(limit - clock.GetUtcNow());
        var expired = await client.ReadMeAsync(host);
        Assert.False(expired.Authenticated);
        Assert.Equal(refreshes, authority.RefreshCalls);

        client.ReplaceCookies(stolen);
        var replay = await client.ReadMeAsync(host);
        Assert.False(replay.Authenticated);
    }

    [Fact]
    public async Task Refresh_WhenTheRefreshTokenIsRevoked_SignsOutAfterTheAccessTokenMargin()
    {
        // US-14 ❌5, lado de la web: el refresh token ya fue revocado. Mientras el access
        // token está fuera del margen, la web sigue. Al entrar en el margen la renovación
        // recibe invalid_grant y borra el ticket. Si después el endpoint vuelve a entregar
        // tokens, la cookie copiada no entra: RejectPrincipal solo haría anónima esta
        // petición y la siguiente renovaría (RS-23).
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        await using var authority = await FakeAuthority.StartAsync();
        authority.RefreshReturnsInvalidGrant = true;
        await using var host = await WebLab.StartAsync(clock, authority);
        using var client = host.CreateClient();
        await client.EstablishAsync(host, expiresInSeconds: 70);

        var before = await client.ReadMeAsync(host);
        Assert.True(before.Authenticated);
        Assert.Equal(0, authority.RefreshCalls);

        var stolen = client.CopyCookies();
        clock.Advance(TimeSpan.FromSeconds(60));
        var after = await client.ReadMeAsync(host);
        Assert.False(after.Authenticated);
        Assert.Equal(1, authority.RefreshCalls);

        authority.RefreshReturnsInvalidGrant = false;
        client.ReplaceCookies(stolen);
        var replay = await client.ReadMeAsync(host);
        Assert.False(replay.Authenticated);
        Assert.Equal(1, authority.RefreshCalls);
        var log = string.Join('\n', host.Logs.Messages);
        Assert.Contains("invalid_grant", log, StringComparison.Ordinal);
        Assert.Contains("se cierra la sesión de la web", log, StringComparison.Ordinal);
        Assert.DoesNotContain(RefreshToken, log, StringComparison.Ordinal);
        Assert.Contains("se cierra la sesión de la web", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LogoutPost_WithoutAntiforgery_IsRejectedAndTheSessionStays()
    {
        // Sin el token antiforgery el POST no es el cierre: otra página del mismo sitio
        // no puede borrar la sesión de ana (RS-53). La cookie sigue y no hay revocación.
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        await using var authority = await FakeAuthority.StartAsync();
        await using var host = await WebLab.StartAsync(clock, authority);
        using var client = host.CreateClient();
        await client.EstablishAsync(host, expiresInSeconds: 3600);

        var logout = await client.PostAsync(
            new Uri(host.BaseUri, "/logout"),
            new FormUrlEncodedContent(new Dictionary<string, string>()));

        Assert.Equal(HttpStatusCode.BadRequest, logout.StatusCode);
        Assert.Equal(0, authority.RevokeCalls);
        var still = await client.ReadMeAsync(host);
        Assert.True(still.Authenticated);
        Assert.Equal("ana", still.Subject);
        Assert.Equal(AccessToken, still.AccessToken);
    }

    [Fact]
    public async Task Refresh_WhenItSucceeds_KeepsTheOriginalAuthTime()
    {
        // US-13 ❌3, lado de la web: el access token entra en el margen y el ID token de
        // la renovación trae un auth_time nuevo. La web se queda con el de la sesión.
        // Si aceptara el del ID token, las 8 horas se contarían desde esa renovación
        // y la actividad alargaría la sesión (RS-19).
        var start = DateTimeOffset.UtcNow;
        var clock = new MutableTimeProvider(start);
        await using var authority = await FakeAuthority.StartAsync();
        authority.RefreshAuthTime = start.AddHours(24).ToUnixTimeSeconds();
        await using var host = await WebLab.StartAsync(clock, authority);
        using var client = host.CreateClient();
        await client.EstablishAsync(host, expiresInSeconds: 20);

        clock.Advance(TimeSpan.FromSeconds(10));
        var refreshed = await client.ReadMeAsync(host);
        Assert.True(refreshed.Authenticated);
        Assert.Equal("ana", refreshed.Subject);
        Assert.Equal("access-refrescado", refreshed.AccessToken);
        Assert.Equal(1, authority.RefreshCalls);

        var limit = start.AddHours(8);
        while (clock.GetUtcNow().AddMinutes(14) < limit.AddMinutes(-1))
        {
            clock.Advance(TimeSpan.FromMinutes(14));
            var during = await client.ReadMeAsync(host);
            Assert.True(during.Authenticated);
            Assert.Equal("ana", during.Subject);
        }

        clock.Advance(limit - clock.GetUtcNow());
        var expired = await client.ReadMeAsync(host);
        Assert.False(expired.Authenticated);
    }

    [Fact]
    public async Task Login_ReturnUrlWithBackslash_StaysOnThisHost()
    {
        // /\evil.com y /\\evil.com pasan un filtro que solo mira "//": el navegador los
        // lee como //evil.com y el handler OIDC redirige ahí después del código
        // (OWASP Unvalidated Redirects, la misma regla que LocalReturnUrl).
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        await using var authority = await FakeAuthority.StartAsync();
        await using var host = await WebLab.StartAsync(clock, authority);
        host.UseTestCallback();

        foreach (var evil in new[] { "/\\evil.com", "/\\\\evil.com", "//evil.example/rob", "https://evil.example/rob" })
        {
            using var client = host.CreateClient();
            var location = await LoginReturnLocationAsync(client, host, evil);
            Assert.DoesNotContain("evil", location, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("\\", location, StringComparison.Ordinal);
            Assert.True(location == "/" || location.EndsWith('/'), location);
        }

        using var local = host.CreateClient();
        var kept = await LoginReturnLocationAsync(local, host, "/cuenta");
        Assert.True(kept == "/cuenta" || kept.EndsWith("/cuenta", StringComparison.Ordinal), kept);
    }

    [Fact]
    public async Task Login_ReturnUrlWithControlCharacter_StaysOnThisHost()
    {
        // US-01 ❌10 en la web, R4 de la revisión de seguridad (H-04): /%09/evil.example
        // empieza con "/" y su segundo carácter es un tabulador, así que pasaba un filtro
        // que solo mira "//" y "/\". El parser de URL del navegador quita tabuladores y
        // saltos de línea (WHATWG URL) y navega a //evil.example después del código. Con
        // \n o \r\n Kestrel rechazaba la cabecera Location y respondía 500. Debe volver a
        // una ruta de este sitio, con 302, en los tres casos.
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        await using var authority = await FakeAuthority.StartAsync();
        await using var host = await WebLab.StartAsync(clock, authority);
        host.UseTestCallback();

        foreach (var evil in new[] { "/\t/evil.example/rob", "/\n/evil.example/rob", "/\r\n/evil.example/rob" })
        {
            using var client = host.CreateClient();
            var location = await LoginReturnLocationAsync(client, host, evil);
            var resolved = new Uri(host.BaseUri, location);
            Assert.Equal(host.BaseUri.Authority, resolved.Authority);
            Assert.DoesNotContain("evil", location, StringComparison.OrdinalIgnoreCase);
            Assert.False(location.Any(char.IsControl), Uri.EscapeDataString(location));
        }
    }

    [Fact]
    public async Task Session_WithoutRequestsForMoreThan15Minutes_Expires()
    {
        // US-13 punto 1 y H-07: una cookie olvidada en un equipo compartido. Sin
        // peticiones durante más de 15 minutos la sesión de la web vence, aunque el
        // access token siga vigente y falten horas para el tope de 8 (RS-19).
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        await using var authority = await FakeAuthority.StartAsync();
        authority.RefreshReturnsInvalidGrant = false;
        await using var host = await WebLab.StartAsync(clock, authority);
        using var client = host.CreateClient();
        await client.EstablishAsync(host, expiresInSeconds: 9 * 60 * 60);

        clock.Advance(TimeSpan.FromMinutes(14));
        Assert.True((await client.ReadMeAsync(host)).Authenticated);

        clock.Advance(TimeSpan.FromMinutes(16));
        var idle = await client.ReadMeAsync(host);
        Assert.False(idle.Authenticated);
    }

    [Fact]
    public async Task Session_WithARequestEvery10Minutes_StaysUntilTheAbsoluteLimit()
    {
        // US-13 puntos 1 y 2 y H-07: la inactividad se mide desde la última petición,
        // no desde el inicio. Con una petición cada 10 minutos la sesión sigue, pero la
        // actividad no la lleva más allá de las 8 horas desde auth_time (RS-19).
        var start = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(start);
        await using var authority = await FakeAuthority.StartAsync();
        authority.RefreshReturnsInvalidGrant = false;
        await using var host = await WebLab.StartAsync(clock, authority);
        using var client = host.CreateClient();
        await client.EstablishAsync(host, expiresInSeconds: 9 * 60 * 60);

        var limit = start.AddHours(8);
        while (clock.GetUtcNow().AddMinutes(10) < limit)
        {
            clock.Advance(TimeSpan.FromMinutes(10));
            Assert.True((await client.ReadMeAsync(host)).Authenticated, clock.GetUtcNow().ToString("o"));
        }

        clock.Advance(limit - clock.GetUtcNow());
        Assert.False((await client.ReadMeAsync(host)).Authenticated);
    }

    private static async Task<string> LoginReturnLocationAsync(SessionClient client, WebLab host, string returnUrl)
    {
        var challenge = await client.GetAsync(
            new Uri(host.BaseUri, "/login?ReturnUrl=" + Uri.EscapeDataString(returnUrl)));
        var authorize = challenge.Headers.Location
            ?? throw new InvalidOperationException("No redirigió al servidor de identidad.");
        var back = await client.GetAsync(authorize);
        var callback = back.Headers.Location
            ?? throw new InvalidOperationException("El código no volvió a la web.");
        var done = await client.GetAsync(callback);
        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        return done.Headers.Location?.OriginalString ?? "";
    }

    [Fact]
    public async Task StepUpCallback_WithAnotherSubject_KeepsTheCurrentSession()
    {
        // US-19 ❌10: el atacante, con la sesión de ana, completa el callback de
        // reautenticación con la cuenta de bruno. OnTokenValidated rechaza antes de
        // reemplazar la cookie: ana sigue, el access token no cambia y el refresh
        // token de ese callback se revoca (RFC 7009).
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        await using var authority = await FakeAuthority.StartAsync();
        authority.CodeSubject = "bruno";
        await using var host = await WebLab.StartAsync(clock, authority);
        host.UseTestCallback();
        using var client = host.CreateClient();
        await client.EstablishAsync(host, expiresInSeconds: 3600);
        var before = await client.ReadMeAsync(host);

        var challenge = await client.GetAsync(new Uri(host.BaseUri, "/login"));
        AssertCorrelationCookies(challenge);
        var authorize = challenge.Headers.Location ?? throw new InvalidOperationException("No redirigió al servidor de identidad.");
        var back = await client.GetAsync(authorize);
        var callback = back.Headers.Location ?? throw new InvalidOperationException("El código no volvió a la web.");
        var rejected = await client.GetAsync(callback);

        Assert.Equal(HttpStatusCode.Redirect, rejected.StatusCode);
        Assert.Contains("/signin-rejected", rejected.Headers.Location?.ToString(), StringComparison.Ordinal);
        Assert.Equal("bruno", authority.LastCodeSubject);
        Assert.Equal(1, authority.RevokeCalls);
        Assert.Equal(authority.LastIssuedRefreshToken, authority.LastRevokedToken);
        Assert.NotEqual(RefreshToken, authority.LastRevokedToken);
        var after = await client.ReadMeAsync(host);
        Assert.True(after.Authenticated);
        Assert.Equal("ana", after.Subject);
        Assert.Equal(before.Sid, after.Sid);
        Assert.Equal(AccessToken, after.AccessToken);
    }

    [Fact]
    public async Task StepUpCallback_WithTheSameSubject_ReplacesTokensAndRevokesThePreviousRefreshToken()
    {
        // El step-up de ana se acepta: el sid de la web no cambia y el access token sí.
        // El auth_time nuevo reinicia el tope de 8 horas, como en el servidor de identidad.
        // El refresh token anterior ya no está en el ticket y se revoca (RFC 7009).
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        await using var authority = await FakeAuthority.StartAsync();
        authority.CodeSubject = "ana";
        await using var host = await WebLab.StartAsync(clock, authority);
        host.UseTestCallback();
        using var client = host.CreateClient();
        await client.EstablishAsync(host, expiresInSeconds: 3600);
        var before = await client.ReadMeAsync(host);

        var challenge = await client.GetAsync(new Uri(host.BaseUri, "/login"));
        var authorize = challenge.Headers.Location ?? throw new InvalidOperationException("No redirigió al servidor de identidad.");
        var back = await client.GetAsync(authorize);
        var callback = back.Headers.Location ?? throw new InvalidOperationException("El código no volvió a la web.");
        var accepted = await client.GetAsync(callback);

        Assert.Equal(HttpStatusCode.Redirect, accepted.StatusCode);
        Assert.DoesNotContain("/signin-rejected", accepted.Headers.Location?.ToString(), StringComparison.Ordinal);
        Assert.Equal("ana", authority.LastCodeSubject);
        Assert.Equal(1, authority.RevokeCalls);
        Assert.Equal(RefreshToken, authority.LastRevokedToken);
        Assert.NotEqual(authority.LastIssuedRefreshToken, authority.LastRevokedToken);
        var after = await client.ReadMeAsync(host);
        Assert.True(after.Authenticated);
        Assert.Equal("ana", after.Subject);
        Assert.Equal(before.Sid, after.Sid);
        Assert.Equal(authority.LastIssuedAccessToken, after.AccessToken);
        Assert.NotEqual(AccessToken, after.AccessToken);
    }

    [Fact]
    public async Task TransferPost_FromAnotherPortWithoutAntiforgery_IsRejected()
    {
        // US-18 ❌11: ana tiene la sesión y una página en otro puerto de localhost envía
        // el POST de USD 50. SameSite no separa esos puertos (RS-43); sin el token
        // antiforgery la web no ejecuta el POST y no hay movimiento (RS-53).
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        await using var authority = await FakeAuthority.StartAsync();
        await using var host = await WebLab.StartAsync(clock, authority);
        using var client = host.CreateClient();
        await client.EstablishAsync(host, expiresInSeconds: 3600);
        var origin = new UriBuilder(host.BaseUri) { Port = 7199 }.Uri.GetLeftPart(UriPartial.Authority);

        var attack = await client.PostAsync(
            new Uri(host.BaseUri, "/transfers"),
            new FormUrlEncodedContent(new Dictionary<string, string> { ["amount"] = "50.00" }),
            new Dictionary<string, string>
            {
                ["Origin"] = origin,
                ["Sec-Fetch-Site"] = "same-site",
            });

        Assert.Equal(HttpStatusCode.BadRequest, attack.StatusCode);
        Assert.Equal("", await attack.Content.ReadAsStringAsync());

        var token = await client.AntiforgeryTokenAsync(new Uri(host.BaseUri, "/"));
        var allowed = await client.PostAsync(
            new Uri(host.BaseUri, "/transfers"),
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["amount"] = "50.00",
            }),
            new Dictionary<string, string>
            {
                ["Origin"] = origin,
                ["Sec-Fetch-Site"] = "same-site",
            });
        // El token deja pasar el POST. Sin la confirmación guardada en la sesión no hay
        // llamada a la API: el monto suelto no es una transferencia (RF-28).
        Assert.Equal(HttpStatusCode.BadRequest, allowed.StatusCode);
        Assert.Contains("No hay una transferencia para confirmar.", await allowed.Content.ReadAsStringAsync());
    }

    private static void AssertCorrelationCookies(HttpResponseMessage response)
    {
        Assert.True(response.Headers.TryGetValues("Set-Cookie", out var cookies));
        var all = cookies!.ToArray();
        Assert.Contains(all, cookie => cookie.StartsWith(WebSession.CorrelationCookiePrefix, StringComparison.Ordinal));
        Assert.Contains(all, cookie => cookie.StartsWith(WebSession.NonceCookiePrefix, StringComparison.Ordinal));
        foreach (var cookie in all.Where(cookie =>
                     cookie.StartsWith("cryptolab-web-", StringComparison.Ordinal)))
        {
            Assert.Contains("path=/signin-oidc", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("__Host-", cookie, StringComparison.Ordinal);
        }
    }
}

internal sealed class WebLab : IAsyncDisposable
{
    private WebLab(WebApplication app, Uri baseUri, string clientSecret, string dataDirectory, CollectingLoggerProvider logs)
    {
        App = app;
        BaseUri = baseUri;
        ClientSecret = clientSecret;
        _dataDirectory = dataDirectory;
        Logs = logs;
    }

    private readonly string _dataDirectory;

    public WebApplication App { get; }

    public Uri BaseUri { get; }

    public string ClientSecret { get; }

    public CollectingLoggerProvider Logs { get; }

    public static async Task<WebLab> StartAsync(MutableTimeProvider clock, FakeAuthority authority, Uri? bank = null)
    {
        using var keys = new TempDirectory();
        var secretBytes = LabKeySamples.NewKey();
        LabKeySamples.Write(keys.Path, CryptoLabStartup.WebClientSecretFileName, secretBytes);
        var clientSecret = File.ReadAllText(Path.Combine(keys.Path, CryptoLabStartup.WebClientSecretFileName)).Trim();
        var logs = new CollectingLoggerProvider();
        var values = CryptoLabConfiguration.Valid(keys.Path);
        var data = Path.Combine(Path.GetTempPath(), "cryptolab-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(data);

        var app = CryptoLabWebHost.Create([], builder =>
        {
            builder.WebHost.UseUrls("https://127.0.0.1:0");
            builder.Environment.EnvironmentName = Environments.Development;
            builder.UseComponentSettings(CryptoLabComponent.Web);
            builder.Logging.AddProvider(logs);
            builder.Services.AddSingleton<TimeProvider>(clock);
            CryptoLabConfiguration.Apply(builder, values);
            if (bank is not null)
            {
                builder.Services.Configure<BankApiOptions>(options => options.BaseAddress = bank);
            }

            builder.Services.PostConfigure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, options =>
            {
                options.Authority = authority.Issuer;
                var handler = new HttpClientHandler
                {
                    ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
                };
                options.BackchannelHttpHandler = handler;
                options.Backchannel = new HttpClient(handler, disposeHandler: false)
                {
                    Timeout = options.BackchannelTimeout,
                };
            });
        });
        app.MapPost("/tests/establish", async (HttpContext http, TimeProvider time, EstablishBody body) =>
        {
            var identity = new ClaimsIdentity(
                [
                    new System.Security.Claims.Claim(WebSession.SubjectClaim, "ana"),
                    new System.Security.Claims.Claim(WebSession.SidClaim, Guid.NewGuid().ToString("N")),
                    new System.Security.Claims.Claim(
                        WebSession.AuthTimeClaim,
                        time.GetUtcNow().ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ],
                CookieAuthenticationDefaults.AuthenticationScheme);
            var properties = new AuthenticationProperties();
            var expiresAt = time.GetUtcNow().AddSeconds(body.ExpiresInSeconds);
            properties.StoreTokens(
            [
                new AuthenticationToken { Name = "access_token", Value = body.AccessToken },
                new AuthenticationToken { Name = "refresh_token", Value = body.RefreshToken },
                new AuthenticationToken { Name = "id_token", Value = body.IdToken },
                new AuthenticationToken { Name = "token_type", Value = "Bearer" },
                new AuthenticationToken { Name = "expires_at", Value = expiresAt.ToString("o", System.Globalization.CultureInfo.InvariantCulture) },
            ]);
            await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity), properties);
            return Results.NoContent();
        }).DisableAntiforgery();
        app.MapGet("/tests/me", async (HttpContext http) =>
        {
            if (http.User.Identity?.IsAuthenticated != true)
            {
                return Results.Json(new MeView(false, null, null, null));
            }

            var access = await http.GetTokenAsync("access_token");
            return Results.Json(new MeView(
                true,
                http.User.FindFirst(WebSession.SubjectClaim)?.Value,
                http.User.FindFirst(WebSession.SidClaim)?.Value,
                access));
        });
        await app.StartAsync();
        return new WebLab(app, new Uri(app.Urls.Single()), clientSecret, data, logs);
    }

    public void UseTestCallback()
    {
        var options = App.Services.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(OpenIdConnectDefaults.AuthenticationScheme);
        var previous = options.Events.OnRedirectToIdentityProvider;
        options.Events.OnRedirectToIdentityProvider = async context =>
        {
            if (previous is not null)
            {
                await previous(context);
            }

            context.ProtocolMessage.RedirectUri = new Uri(BaseUri, "signin-oidc").ToString();
        };
    }

    public SessionClient CreateClient()
    {
        var client = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
        })
        {
            BaseAddress = BaseUri,
        };
        return new SessionClient(client);
    }

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();
        if (Directory.Exists(_dataDirectory))
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
    }
}

internal sealed record EstablishBody(int ExpiresInSeconds, string AccessToken, string RefreshToken, string IdToken);

internal sealed record MeView(bool Authenticated, string? Subject, string? Sid, string? AccessToken);

internal static class WebClientExtensions
{
    public static async Task EstablishAsync(
        this SessionClient client,
        WebLab host,
        int expiresInSeconds,
        string accessToken = "access-ana")
    {
        var response = await client.PostAsync(
            new Uri(host.BaseUri, "/tests/establish"),
            JsonContent.Create(new EstablishBody(expiresInSeconds, accessToken, "refresh-ana", "id-ana")));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, body);
        Assert.Contains(
            response.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : [],
            cookie => cookie.StartsWith(WebSession.CookieName + "=", StringComparison.Ordinal)
                && cookie.Contains("httponly", StringComparison.OrdinalIgnoreCase)
                && cookie.Contains("secure", StringComparison.OrdinalIgnoreCase)
                && cookie.Contains("path=/", StringComparison.OrdinalIgnoreCase));
    }

    public static async Task<MeView> ReadMeAsync(this SessionClient client, WebLab host)
    {
        var response = await client.GetAsync(new Uri(host.BaseUri, "/tests/me"));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        return JsonSerializer.Deserialize<MeView>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? new MeView(false, null, null, null);
    }
}
