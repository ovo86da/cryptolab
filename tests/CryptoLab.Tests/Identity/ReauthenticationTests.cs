// Reautenticación de un solo uso en el servidor de identidad (T09).
using System.Buffers.Text;
using System.Net;
using System.Text.RegularExpressions;
using CryptoLab.Identity;
using CryptoLab.Identity.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CryptoLab.Tests.Identity;

public class ReauthenticationTests
{
    private const string Password = "Contraseña-de-prueba-1";

    [Fact]
    public async Task LoginWith2fa_WithPasskeyCeremonyCookie_DoesNotReturnServerError()
    {
        // Hallazgo N4: la cookie de la ceremonia de passkey es la del esquema del TOTP.
        // La plantilla no encontraba al usuario y respondía 500. Tampoco debe borrar el
        // challenge: si no, la aserción que ya estaba en curso dejaría de servir (US-02).
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        using var authenticator = VirtualAuthenticator.Create();
        Assert.True(await lab.AddPasskeyAsync(authenticator, userVerified: true));
        lab.Client.ReplaceCookies(new Dictionary<string, string>());

        var options = await lab.RequestOptionsAsync("ana@cryptolab.test");
        var credential = authenticator.CreateAssertion(options, PasskeyOptions.RelyingPartyOrigin, userVerified: true);
        var totp = await lab.Client.GetAsync(new Uri(lab.Host.BaseUri, "/Account/LoginWith2fa"));
        var recovery = await lab.Client.GetAsync(new Uri(lab.Host.BaseUri, "/Account/LoginWithRecoveryCode"));

        Assert.Equal(HttpStatusCode.Redirect, totp.StatusCode);
        Assert.Contains("/Account/Login", totp.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, recovery.StatusCode);
        Assert.Contains("/Account/Login", recovery.Headers.Location?.OriginalString, StringComparison.Ordinal);
        var late = await lab.AssertAsync(credential, originHeader: null);
        Assert.True(late.Succeeded, late.Detail);
    }

    [Fact]
    public async Task AddPasskey_WithoutReauthentication_IsRejected()
    {
        // US-03 ❌5: la sesión acaba de abrirse. Agregar una passkey sin reautenticarse
        // se rechaza. El inicio no cuenta (RS-14).
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");

        var token = await lab.Client.AntiforgeryTokenAsync(new Uri(lab.Host.BaseUri, "/Account/Manage/Passkeys"));
        using var optionsBody = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
        });
        var options = await lab.Client.PostAsync(new Uri(lab.Host.BaseUri, "/Account/PasskeyCreationOptions"), optionsBody);
        var optionsText = await options.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.Forbidden, options.StatusCode);
        Assert.Contains("reautentic", optionsText, StringComparison.OrdinalIgnoreCase);

        var add = await lab.PostAddAsync("{}");
        Assert.Equal(HttpStatusCode.Redirect, add.StatusCode);
        Assert.Contains("Reauthenticate", add.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.Empty(await lab.PasskeysAsync("ana@cryptolab.test"));
    }

    [Fact]
    public async Task AddPasskey_WhenReauthenticationIsTwoMinutesOld_IsRejected()
    {
        // US-03 ❌6: a los 2 minutos la prueba ya venció. Un segundo antes todavía sirve.
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        await lab.GrantReauthenticationAsync();
        lab.Clock.Advance(TimeSpan.FromMinutes(2) - TimeSpan.FromSeconds(1));
        using var authenticator = VirtualAuthenticator.Create();
        Assert.True(await lab.AddPasskeyAsync(authenticator, userVerified: true, grant: false));

        await lab.GrantReauthenticationAsync();
        lab.Clock.Advance(TimeSpan.FromMinutes(2));
        var rejected = await lab.PostAddAsync("{}");

        Assert.Equal(HttpStatusCode.Redirect, rejected.StatusCode);
        Assert.Contains("Reauthenticate", rejected.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.Single(await lab.PasskeysAsync("ana@cryptolab.test"));
    }

    [Fact]
    public async Task AddPasskey_WithReauthenticationAlreadyUsed_IsRejected()
    {
        // US-03 ❌7: la prueba que sirvió para una passkey no sirve para la siguiente.
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        using var first = VirtualAuthenticator.Create();
        Assert.True(await lab.AddPasskeyAsync(first, userVerified: true));

        var second = await lab.PostAddAsync("{}");

        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        Assert.Contains("Reauthenticate", second.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.Single(await lab.PasskeysAsync("ana@cryptolab.test"));
    }

    [Fact]
    public async Task AddPasskey_WithTwoParallelRequests_ConsumesReauthenticationOnce()
    {
        // US-03 ❌10: dos altas a la vez, una sola reautenticación. Solo una passkey queda.
        await using var lab = await PasskeyLab.StartAsync();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var email = $"race-{attempt}@cryptolab.test";
            await lab.EnsureUserAsync(email);
            await lab.GrantReauthenticationAsync();
            var session = lab.Client.CopyCookies();
            session.Remove(IdentitySession.TwoFactorUserIdCookieName);

            using var first = VirtualAuthenticator.Create();
            using var second = VirtualAuthenticator.Create();
            var optionsA = await lab.CreationOptionsAsync();
            var credentialA = first.CreateAttestation(optionsA, PasskeyOptions.RelyingPartyOrigin, userVerified: true);
            var cookiesA = lab.Client.CopyCookies();

            session = lab.Client.CopyCookies();
            session.Remove(IdentitySession.TwoFactorUserIdCookieName);
            lab.Client.ReplaceCookies(session);
            var optionsB = await lab.CreationOptionsAsync();
            var credentialB = second.CreateAttestation(optionsB, PasskeyOptions.RelyingPartyOrigin, userVerified: true);
            var cookiesB = lab.Client.CopyCookies();

            var posts = await Task.WhenAll(
                PostAddWithCookiesAsync(lab, cookiesA, credentialA),
                PostAddWithCookiesAsync(lab, cookiesB, credentialB));
            var wins = posts.Count(response =>
                (response.Headers.Location?.OriginalString ?? "").Contains("RenamePasskey", StringComparison.Ordinal));
            foreach (var response in posts)
            {
                response.Dispose();
            }

            Assert.Equal(1, wins);
            Assert.Single(await lab.PasskeysAsync(email));
        }
    }

    [Fact]
    public async Task DeletePasskey_WithoutReauthentication_IsRejected()
    {
        // US-04 ❌6: la cookie de la sesión no alcanza para eliminar la passkey.
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        using var authenticator = VirtualAuthenticator.Create();
        Assert.True(await lab.AddPasskeyAsync(authenticator, userVerified: true));
        var id = Base64Url.EncodeToString(authenticator.CredentialId);

        var deleted = await lab.DeleteAsync(id);
        var location = deleted.Headers.Location?.OriginalString ?? "";

        Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        Assert.Contains("Reauthenticate", location, StringComparison.Ordinal);
        Assert.DoesNotContain("Se%20elimin%C3%B3", location, StringComparison.OrdinalIgnoreCase);
        Assert.Single(await lab.PasskeysAsync("ana@cryptolab.test"));
    }

    [Fact]
    public async Task DeletePasskey_AfterReauthentication_ConfirmsWithTheName()
    {
        // RS-16: la pantalla nombra la passkey, y el aviso de después también.
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        using var authenticator = VirtualAuthenticator.Create();
        Assert.True(await lab.AddPasskeyAsync(authenticator, userVerified: true));
        var renamed = await lab.RenameAsync(authenticator, "Ana-laptop");
        Assert.Equal(HttpStatusCode.Redirect, renamed.StatusCode);
        await lab.GrantReauthenticationAsync();
        var id = Base64Url.EncodeToString(authenticator.CredentialId);
        var page = new Uri(lab.Host.BaseUri, "/Account/Manage/DeletePasskey/" + id);
        var html = await (await lab.Client.GetAsync(page)).Content.ReadAsStringAsync();
        Assert.Contains("Ana-laptop", html, StringComparison.Ordinal);

        var deleted = await lab.DeleteAsync(id);
        var status = deleted.Headers.TryGetValues("Set-Cookie", out var cookies)
            ? string.Join(" | ", cookies)
            : "";

        Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        Assert.Contains("Ana-laptop", status, StringComparison.Ordinal);
        Assert.Empty(await lab.PasskeysAsync("ana@cryptolab.test"));
    }

    [Fact]
    public async Task Reauthenticate_WithPasskey_OffersItFirstAndDoesNotMoveAuthTime()
    {
        // RF-20: la passkey va primero y no es obligatoria. No es un inicio: auth_time queda.
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        using var authenticator = VirtualAuthenticator.Create();
        Assert.True(await lab.AddPasskeyAsync(authenticator, userVerified: true));
        var before = (await lab.SessionAsync()).AuthTime;
        var page = new Uri(lab.Host.BaseUri, "/Account/Manage/Reauthenticate");
        var seen = await lab.Client.GetAsync(page);
        var html = await seen.Content.ReadAsStringAsync();
        var passkeyAt = html.IndexOf("Reautenticarme con passkey", StringComparison.Ordinal);
        var passwordAt = html.IndexOf("Contraseña", StringComparison.Ordinal);
        Assert.True(passkeyAt >= 0 && passwordAt > passkeyAt, html);
        var token = AntiforgeryToken(html);

        var options = await lab.RequestOptionsAsync("ana@cryptolab.test");
        var credential = authenticator.CreateAssertion(options, PasskeyOptions.RelyingPartyOrigin, userVerified: true);
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "reauth-passkey",
            ["__RequestVerificationToken"] = token,
            ["ReturnUrl"] = "/Account/Manage/Passkeys",
            ["PasskeyInput.CredentialJson"] = credential,
        });
        var response = await lab.Client.PostAsync(page, body);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Manage/Passkeys", response.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.Equal(before, (await lab.SessionAsync()).AuthTime);
        Assert.Equal(1, await FreshGrantsAsync(lab, "ana@cryptolab.test"));
    }

    [Fact]
    public async Task Reauthenticate_WithAnotherUsersPasskey_DoesNotGrant()
    {
        // RS-14: la prueba es del mismo usuario. La passkey de bruno no reautentica a ana.
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("bruno@cryptolab.test");
        using var bruno = VirtualAuthenticator.Create();
        Assert.True(await lab.AddPasskeyAsync(bruno, userVerified: true));
        lab.Client.ReplaceCookies(new Dictionary<string, string>());
        await lab.EnsureUserAsync("ana@cryptolab.test");

        var page = new Uri(lab.Host.BaseUri, "/Account/Manage/Reauthenticate");
        var seen = await lab.Client.GetAsync(page);
        var token = AntiforgeryToken(await seen.Content.ReadAsStringAsync());
        var options = await lab.RequestOptionsAsync("bruno@cryptolab.test");
        var credential = bruno.CreateAssertion(options, PasskeyOptions.RelyingPartyOrigin, userVerified: true);
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "reauth-passkey",
            ["__RequestVerificationToken"] = token,
            ["PasskeyInput.CredentialJson"] = credential,
        });
        var response = await lab.Client.PostAsync(page, body);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Error: no se pudo reautenticar.", html, StringComparison.Ordinal);
        Assert.Equal(0, await FreshGrantsAsync(lab, "ana@cryptolab.test"));
        Assert.True(await lab.IsAuthenticatedAsync());
    }

    [Fact]
    public async Task Reauthenticate_WithTotpAndWithoutPassword_IsRejected()
    {
        // US-05 ❌5: el código TOTP solo, sin la contraseña, no reautentica. Tampoco se gasta:
        // con la contraseña, ese mismo código todavía sirve.
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero));
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        const string email = "ana@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: true);
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostLoginAsync(host.BaseUri, email, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostTotpAsync(host.BaseUri, await host.CurrentTotpAsync(email))).StatusCode);
        clock.Advance(TimeSpan.FromSeconds(30));
        var code = await host.CurrentTotpAsync(email);

        var page = await client.GetAsync(new Uri(host.BaseUri, "/Account/Manage/Reauthenticate"));
        var html = await page.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("Contraseña", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Reautenticarme con passkey", html, StringComparison.Ordinal);

        var alone = await PostFactorsAsync(client, host.BaseUri, password: "", totp: code, recovery: null);
        var aloneHtml = await alone.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, alone.StatusCode);
        Assert.Contains("no basta sin la contrase", aloneHtml, StringComparison.Ordinal);
        Assert.Equal(0, await FreshGrantsAsync(host, email));

        var withPassword = await PostFactorsAsync(client, host.BaseUri, Password, code, recovery: null);
        Assert.Equal(HttpStatusCode.Redirect, withPassword.StatusCode);
        Assert.Equal(1, await FreshGrantsAsync(host, email));
    }

    [Fact]
    public async Task Reauthenticate_WithTheTotpJustUsedToSignIn_IsRejected()
    {
        // US-05 ❌6: el código con el que acaba de entrar no sirve para reautenticarse.
        // Hace falta el del paso siguiente.
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero));
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        const string email = "ana@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: true);
        var used = await host.CurrentTotpAsync(email);
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostLoginAsync(host.BaseUri, email, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostTotpAsync(host.BaseUri, used)).StatusCode);

        var again = await PostFactorsAsync(client, host.BaseUri, Password, used, recovery: null);
        var againHtml = await again.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Contains("Error: no se pudo reautenticar.", againHtml, StringComparison.Ordinal);
        Assert.Equal(0, await FreshGrantsAsync(host, email));

        clock.Advance(TimeSpan.FromSeconds(30));
        var next = await PostFactorsAsync(client, host.BaseUri, Password, await host.CurrentTotpAsync(email), recovery: null);
        Assert.Equal(HttpStatusCode.Redirect, next.StatusCode);
        Assert.Equal(1, await FreshGrantsAsync(host, email));
    }

    [Fact]
    public async Task Reauthenticate_WithRecoveryCodeAndWithoutPassword_DoesNotSpendTheCode()
    {
        // RF-20: el código de recuperación tampoco se acepta solo, y no se canjea.
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero));
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        const string email = "ana@cryptolab.test";
        var recovery = await host.CreateUserWithRecoveryCodeAsync(email, Password);
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostLoginAsync(host.BaseUri, email, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostTotpAsync(host.BaseUri, await host.CurrentTotpAsync(email))).StatusCode);

        var alone = await PostFactorsAsync(client, host.BaseUri, password: "", totp: null, recovery);
        Assert.Equal(HttpStatusCode.OK, alone.StatusCode);
        Assert.Contains("no basta sin la contrase", await alone.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var accepted = await PostFactorsAsync(client, host.BaseUri, Password, totp: null, recovery);
        Assert.Equal(HttpStatusCode.Redirect, accepted.StatusCode);
        Assert.Equal(1, await FreshGrantsAsync(host, email));

        var reused = await PostFactorsAsync(client, host.BaseUri, Password, totp: null, recovery);
        Assert.Equal(HttpStatusCode.OK, reused.StatusCode);
        Assert.Equal(1, await FreshGrantsAsync(host, email));
    }

    [Fact]
    public async Task Reauthenticate_WithRepeatedWrongTotp_LocksTheAccountLikeSignIn()
    {
        // RS-15: los fallos de la reautenticación entran en el mismo contador que el inicio.
        // El quinto bloquea un minuto (pregunta 6).
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero));
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        const string email = "ana@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: true);
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostLoginAsync(host.BaseUri, email, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostTotpAsync(host.BaseUri, await host.CurrentTotpAsync(email))).StatusCode);

        for (var attempt = 0; attempt < 4; attempt++)
        {
            var wrong = await PostFactorsAsync(client, host.BaseUri, Password, (100_000 + attempt).ToString(), recovery: null);
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
            Assert.Contains("Error: no se pudo reautenticar.", await wrong.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        var locked = await PostFactorsAsync(client, host.BaseUri, Password, "100004", recovery: null);
        Assert.Equal(HttpStatusCode.Redirect, locked.StatusCode);
        Assert.Contains("/Account/Lockout", locked.Headers.Location?.OriginalString, StringComparison.Ordinal);
        var user = await host.ReloadAsync(email);
        Assert.Equal(1, user.LockoutCount);
        Assert.Equal(clock.GetUtcNow().AddMinutes(1), user.LockoutEnd);
    }

    private static string AntiforgeryToken(string html)
    {
        var match = Regex.Match(
            html,
            "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"",
            RegexOptions.CultureInvariant);
        Assert.True(match.Success, html);
        return match.Groups[1].Value;
    }

    private static async Task<HttpResponseMessage> PostAddWithCookiesAsync(
        PasskeyLab lab,
        IReadOnlyDictionary<string, string> cookies,
        string credential)
    {
        using var client = lab.Host.CreateClient(allowAutoRedirect: false);
        client.ReplaceCookies(cookies);
        var page = new Uri(lab.Host.BaseUri, "/Account/Manage/Passkeys");
        var token = await client.AntiforgeryTokenAsync(page);
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "add-passkey",
            ["__RequestVerificationToken"] = token,
            ["Input.CredentialJson"] = credential,
        });
        return await client.PostAsync(page, body);
    }

    private static async Task<HttpResponseMessage> PostFactorsAsync(
        SessionClient client,
        Uri baseUri,
        string? password,
        string? totp,
        string? recovery)
    {
        var page = new Uri(baseUri, "/Account/Manage/Reauthenticate?returnUrl=" + Uri.EscapeDataString("/Account/Manage/Passkeys"));
        var token = await client.AntiforgeryTokenAsync(page);
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "reauth-factors",
            ["__RequestVerificationToken"] = token,
            ["ReturnUrl"] = "/Account/Manage/Passkeys",
            ["Input.Password"] = password ?? "",
            ["Input.Totp"] = totp ?? "",
            ["Input.RecoveryCode"] = recovery ?? "",
        });
        return await client.PostAsync(page, body);
    }

    private static async Task<int> FreshGrantsAsync(PasskeyLab lab, string email)
    {
        using var scope = lab.Host.App.Services.CreateScope();
        return await CountFreshAsync(scope.ServiceProvider, email);
    }

    private static async Task<int> FreshGrantsAsync(LockoutHost host, string email)
    {
        using var scope = host.App.Services.CreateScope();
        return await CountFreshAsync(scope.ServiceProvider, email);
    }

    private static async Task<int> CountFreshAsync(IServiceProvider services, string email)
    {
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var db = services.GetRequiredService<ApplicationDbContext>();
        var user = await users.FindByEmailAsync(email);
        Assert.NotNull(user);
        return await db.ReauthenticationGrants.CountAsync(grant =>
            grant.UserId == user.Id && grant.ConsumedAtUnixMilliseconds == null);
    }
}
