// Passkeys: UV, origin fijo, firma, replay y gestión (T08).
using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CryptoLab.Identity;
using CryptoLab.Identity.Data;
using Microsoft.AspNetCore.Identity;

namespace CryptoLab.Tests.Identity;

public class PasskeyTests
{
    [Fact]
    public async Task PasskeyOptions_SentToTheBrowser_RequireUserVerificationAndNoAttestation()
    {
        // RS-10 y RS-11: las opciones que ve el navegador piden UV y no piden atestación.
        // Con "preferred" el servidor aceptaría UV = 0 (POC 0001, comprobación 5).
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        await lab.GrantReauthenticationAsync();

        using var creation = JsonDocument.Parse(await lab.CreationOptionsAsync());
        Assert.Equal("required", creation.RootElement.GetProperty("authenticatorSelection").GetProperty("userVerification").GetString());
        Assert.Equal("none", creation.RootElement.GetProperty("attestation").GetString());
        Assert.Equal(PasskeyOptions.RelyingPartyId, creation.RootElement.GetProperty("rp").GetProperty("id").GetString());

        using var authenticator = VirtualAuthenticator.Create();
        await lab.AddPasskeyAsync(authenticator, userVerified: true);
        using var request = JsonDocument.Parse(await lab.RequestOptionsAsync("ana@cryptolab.test"));
        Assert.Equal("required", request.RootElement.GetProperty("userVerification").GetString());
        Assert.Equal(PasskeyOptions.RelyingPartyId, request.RootElement.GetProperty("rpId").GetString());
    }

    [Fact]
    public async Task AddPasskey_WithoutUserVerification_IsRejected()
    {
        // RS-10: el registro con el flag UV en 0 no crea la credencial. La misma regla que
        // US-02 ❌3, del lado del alta (POC 0001, comprobación 5).
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        using var authenticator = VirtualAuthenticator.Create();

        var added = await lab.AddPasskeyAsync(authenticator, userVerified: false);

        Assert.False(added);
        Assert.Empty(await lab.PasskeysAsync("ana@cryptolab.test"));
    }

    [Fact]
    public async Task PasskeySignIn_WithoutUserVerification_IsRejected()
    {
        // US-02 ❌3: una aserción construida con UV en 0. El navegador ni la envía (la E2E);
        // el servidor la rechaza igual (POC 0001, comprobación 5).
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        using var authenticator = VirtualAuthenticator.Create();
        Assert.True(await lab.AddPasskeyAsync(authenticator, userVerified: true));

        lab.Client.ReplaceCookies(new Dictionary<string, string>());
        var options = await lab.RequestOptionsAsync("ana@cryptolab.test");
        var credential = authenticator.CreateAssertion(options, PasskeyOptions.RelyingPartyOrigin, userVerified: false);
        var result = await lab.ReadAssertionAsync(credential);

        Assert.False(result.Succeeded);
        Assert.Equal(
            "User verification is required, but the authenticator data flags did not have the 'UserVerified' flag.",
            result.Detail);
        Assert.False(await lab.IsAuthenticatedAsync());
    }

    [Fact]
    public async Task PasskeySignIn_ThroughTheLoginForm_StartsASessionWithoutTotp()
    {
        // RF-08: la passkey entra sola, sin TOTP, y la cookie queda con amr hwk.
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        using var authenticator = VirtualAuthenticator.Create();
        Assert.True(await lab.AddPasskeyAsync(authenticator, userVerified: true));
        lab.Client.ReplaceCookies(new Dictionary<string, string>());

        var options = await lab.RequestOptionsAsync("ana@cryptolab.test");
        var credential = authenticator.CreateAssertion(options, PasskeyOptions.RelyingPartyOrigin, userVerified: true);
        var login = await lab.PostLoginAsync(credential);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        var session = await lab.SessionAsync();
        Assert.True(session.Authenticated);
        Assert.Equal(["hwk"], session.Amr);
    }

    [Fact]
    public async Task PasskeySignIn_WhenTheAssertionWasAlreadyUsed_IsRejected()
    {
        // US-02 ❌4: la misma respuesta, otra vez, por /Account/Login y sin la cookie del
        // challenge. El primer inicio ya reservó el challenge, así que este reenvío lo
        // frena el registro y no llega al catch. Ese catch lo cubre
        // PasskeySignIn_WithoutTheStateCookie_IsRejected.
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        using var authenticator = VirtualAuthenticator.Create();
        Assert.True(await lab.AddPasskeyAsync(authenticator, userVerified: true));
        lab.Client.ReplaceCookies(new Dictionary<string, string>());

        var options = await lab.RequestOptionsAsync("ana@cryptolab.test");
        var credential = authenticator.CreateAssertion(options, PasskeyOptions.RelyingPartyOrigin, userVerified: true);
        var first = await lab.PostLoginAsync(credential);
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);

        // El reenvío va por el formulario real, sin la cookie del challenge. /tests/passkey-assert
        // tragaba la excepción y la prueba pasaba aunque se quitara el catch de PasskeySignInAsync.
        lab.Client.ReplaceCookies(new Dictionary<string, string>());
        var replay = await lab.PostLoginAsync(credential);
        var html = await replay.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Contains("Error: no se pudo iniciar sesión.", WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        Assert.False(await lab.IsAuthenticatedAsync());
    }

    [Fact]
    public async Task PasskeySignIn_WithoutTheStateCookie_IsRejected()
    {
        // US-02 ❌4: aserción con un challenge que nadie usó, por /Account/Login, sin la
        // cookie de estado. Identity lanza porque no hay ceremonia. Sin el catch de
        // PasskeySignInAsync el formulario responde 500. Un challenge ya reservado no
        // llega al catch.
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        using var authenticator = VirtualAuthenticator.Create();
        Assert.True(await lab.AddPasskeyAsync(authenticator, userVerified: true));
        lab.Client.ReplaceCookies(new Dictionary<string, string>());

        var options = await lab.RequestOptionsAsync("ana@cryptolab.test");
        var credential = authenticator.CreateAssertion(options, PasskeyOptions.RelyingPartyOrigin, userVerified: true);
        lab.Client.ReplaceCookies(new Dictionary<string, string>());
        var login = await lab.PostLoginAsync(credential);
        var html = await login.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Contains("Error: no se pudo iniciar sesión.", WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        Assert.False(await lab.IsAuthenticatedAsync());
    }

    [Fact]
    public async Task PasskeySignIn_WithForeignOriginAndMatchingHeader_IsRejected()
    {
        // US-02 ❌5: la firma es de https://localhost:7102 y el header Origin dice lo mismo.
        // Sin lista fija, Identity la aceptaría (POC 0001, sorpresa S2). El antiforgery del
        // formulario frenaría este header antes; el endpoint de la prueba llega a ValidateOrigin.
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        using var authenticator = VirtualAuthenticator.Create();
        Assert.True(await lab.AddPasskeyAsync(authenticator, userVerified: true));

        const string ForeignOrigin = "https://localhost:7102";
        var rejectedOptions = await lab.RequestOptionsAsync("ana@cryptolab.test");
        var rejectedCredential = authenticator.CreateAssertion(rejectedOptions, ForeignOrigin, userVerified: true);
        var rejected = await lab.AssertAsync(rejectedCredential, ForeignOrigin);
        Assert.False(rejected.Succeeded);

        var allowedOptions = await lab.RequestOptionsAsync("ana@cryptolab.test");
        var allowedCredential = authenticator.CreateAssertion(
            allowedOptions,
            PasskeyOptions.RelyingPartyOrigin,
            userVerified: true);
        var allowed = await lab.AssertAsync(allowedCredential, PasskeyOptions.RelyingPartyOrigin);
        Assert.True(allowed.Succeeded);
    }

    [Fact]
    public async Task PasskeySignIn_WithTamperedSignature_IsRejected()
    {
        // US-02 ❌7: se cambia un byte de la firma. Identity la verifica con la clave pública
        // guardada (PasskeyHandler.PerformAssertionCoreAsync, release/10.0) y la rechaza.
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        using var authenticator = VirtualAuthenticator.Create();
        Assert.True(await lab.AddPasskeyAsync(authenticator, userVerified: true));

        lab.Client.ReplaceCookies(new Dictionary<string, string>());
        var options = await lab.RequestOptionsAsync("ana@cryptolab.test");
        var credential = authenticator.CreateAssertion(
            options,
            PasskeyOptions.RelyingPartyOrigin,
            userVerified: true,
            tamperSignature: true);
        var result = await lab.ReadAssertionAsync(credential);

        Assert.False(result.Succeeded);
        Assert.Equal("The assertion signature was invalid.", result.Detail);
        Assert.False(await lab.IsAuthenticatedAsync());
    }

    [Fact]
    public async Task PasskeySignIn_WithReplayedAssertionAndStateCookie_IsRejected()
    {
        // US-02 ❌8: la respuesta ya usada, junto con la cookie de estado del challenge.
        // Identity no invalida el ticket al borrar la cookie y con signCount 0 el contador
        // no frena el replay. Lo frena la reserva del challenge (ConsumedPasskeyChallenges):
        // si se quita TryReserve, esta aserción vuelve a ver el segundo inicio como válido.
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        using var authenticator = VirtualAuthenticator.Create();
        Assert.True(await lab.AddPasskeyAsync(authenticator, userVerified: true));
        lab.Client.ReplaceCookies(new Dictionary<string, string>());

        var options = await lab.RequestOptionsAsync("ana@cryptolab.test");
        var stateCookie = lab.Client.CopyCookies();
        var credential = authenticator.CreateAssertion(options, PasskeyOptions.RelyingPartyOrigin, userVerified: true);
        var first = await lab.AssertAsync(credential, originHeader: null);
        Assert.True(first.Succeeded);

        using var attacker = lab.Host.CreateClient(allowAutoRedirect: false);
        attacker.ReplaceCookies(stateCookie);
        var replay = await attacker.PostAsync(
            new Uri(lab.Host.BaseUri, "/tests/passkey-assert"),
            new StringContent(credential, Encoding.UTF8, "application/json"));
        var body = await replay.Content.ReadAsStringAsync();
        var result = JsonSerializer.Deserialize<AssertionView>(body, JsonOptions);
        Assert.NotNull(result);
        // La sesión del primer inicio sigue en el otro cliente. Esta respuesta no abre otra.
        Assert.False(result.Succeeded, body);
    }

    [Fact]
    public async Task PasskeySignIn_WithReplayedAssertionWhileTheStateCookieIsStillValid_IsRejected()
    {
        // US-02 ❌8: a los 4 minutos la cookie de estado sigue viva (vence a los 5).
        // El registro tiene que seguir rechazando el replay. Si TryReserve guarda el
        // challenge solo 1 minuto, esta aserción vuelve a ver el segundo inicio como válido.
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        using var authenticator = VirtualAuthenticator.Create();
        Assert.True(await lab.AddPasskeyAsync(authenticator, userVerified: true));
        lab.Client.ReplaceCookies(new Dictionary<string, string>());

        var options = await lab.RequestOptionsAsync("ana@cryptolab.test");
        var stateCookie = lab.Client.CopyCookies();
        var credential = authenticator.CreateAssertion(options, PasskeyOptions.RelyingPartyOrigin, userVerified: true);
        var first = await lab.AssertAsync(credential, originHeader: null);
        Assert.True(first.Succeeded);

        lab.Clock.Advance(TimeSpan.FromMinutes(4));
        using var attacker = lab.Host.CreateClient(allowAutoRedirect: false);
        attacker.ReplaceCookies(stateCookie);
        var replay = await attacker.PostAsync(
            new Uri(lab.Host.BaseUri, "/tests/passkey-assert"),
            new StringContent(credential, Encoding.UTF8, "application/json"));
        var body = await replay.Content.ReadAsStringAsync();
        var result = JsonSerializer.Deserialize<AssertionView>(body, JsonOptions);
        Assert.NotNull(result);
        Assert.False(result.Succeeded, body);
    }

    [Fact]
    public async Task PasskeyStateCookie_WhenTheClockAdvances_IsNotRenewedAndTheAssertionIsRejected()
    {
        // US-02 ❌8: la cookie de estado traía expiración deslizante. A los 4 minutos, un GET
        // a /Account/LoginWith2fa la reemitía (la página respondía 500: hallazgo N4, corregido en T09) y, a los 8,
        // la aserción de esa ceremonia todavía abría sesión.
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        using var authenticator = VirtualAuthenticator.Create();
        Assert.True(await lab.AddPasskeyAsync(authenticator, userVerified: true));
        lab.Client.ReplaceCookies(new Dictionary<string, string>());

        var options = await lab.RequestOptionsAsync("ana@cryptolab.test");
        var issued = lab.Client.CopyCookies();
        Assert.True(issued.TryGetValue(IdentitySession.TwoFactorUserIdCookieName, out var state));
        var credential = authenticator.CreateAssertion(options, PasskeyOptions.RelyingPartyOrigin, userVerified: true);

        var lifetime = IdentitySession.TwoFactorUserIdLifetime;
        lab.Clock.Advance(lifetime - TimeSpan.FromMinutes(1));
        var touch = await lab.Client.GetAsync(new Uri(lab.Host.BaseUri, "/Account/LoginWith2fa"));
        var setCookies = touch.Headers.TryGetValues("Set-Cookie", out var values)
            ? string.Join(" | ", values)
            : "";
        Assert.DoesNotContain(IdentitySession.TwoFactorUserIdCookieName + "=", setCookies, StringComparison.Ordinal);
        Assert.Equal(state, lab.Client.CopyCookies()[IdentitySession.TwoFactorUserIdCookieName]);

        lab.Clock.Advance(TimeSpan.FromMinutes(2));
        var late = await lab.AssertAsync(credential, originHeader: null);
        Assert.False(late.Succeeded, late.Detail);
        Assert.False(await lab.IsAuthenticatedAsync());
    }

    [Fact]
    public async Task PasskeySignIn_WithConcurrentReplaysOfTheStateCookie_SucceedsOnce()
    {
        // US-02 ❌8: ocho replays a la vez, misma cookie de estado y misma aserción.
        // Si la reserva no es atómica, entra más de uno. Se repite porque la carrera
        // no sale en cada corrida.
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        using var authenticator = VirtualAuthenticator.Create();
        Assert.True(await lab.AddPasskeyAsync(authenticator, userVerified: true));

        for (var attempt = 0; attempt < 3; attempt++)
        {
            lab.Client.ReplaceCookies(new Dictionary<string, string>());
            var options = await lab.RequestOptionsAsync("ana@cryptolab.test");
            var cookies = lab.Client.CopyCookies();
            var credential = authenticator.CreateAssertion(options, PasskeyOptions.RelyingPartyOrigin, userVerified: true);
            var wins = await CountParallelSignInsAsync(lab, cookies, credential);
            Assert.Equal(1, wins);
        }
    }

    private static async Task<int> CountParallelSignInsAsync(
        PasskeyLab lab,
        IReadOnlyDictionary<string, string> cookies,
        string credential)
    {
        var attempts = Enumerable.Range(0, 8).Select(async _ =>
        {
            using var client = lab.Host.CreateClient(allowAutoRedirect: false);
            client.ReplaceCookies(cookies);
            using var body = new StringContent(credential, Encoding.UTF8, "application/json");
            var response = await client.PostAsync(new Uri(lab.Host.BaseUri, "/tests/passkey-assert"), body);
            var json = await response.Content.ReadAsStringAsync();
            var view = JsonSerializer.Deserialize<AssertionView>(json, JsonOptions);
            return view?.Succeeded == true;
        });
        var results = await Task.WhenAll(attempts);
        return results.Count(succeeded => succeeded);
    }

    [Fact]
    public async Task AddPasskey_WhenTheUserAlreadyHasTen_IsRejected()
    {
        // US-03 ❌8: la undécima passkey no se guarda (RF-10, RS-13).
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        for (var index = 0; index < PasskeyOptions.MaxPasskeysPerUser; index++)
        {
            using var authenticator = VirtualAuthenticator.Create();
            Assert.True(await lab.AddPasskeyAsync(authenticator, userVerified: true));
        }

        using var extra = VirtualAuthenticator.Create();
        var added = await lab.AddPasskeyAsync(extra, userVerified: true);

        Assert.False(added);
        Assert.Equal(PasskeyOptions.MaxPasskeysPerUser, (await lab.PasskeysAsync("ana@cryptolab.test")).Count);
    }

    [Fact]
    public async Task RenamePasskey_WithScriptName_IsEncodedAndOverlongNameIsRejected()
    {
        // US-03 ❌9: el nombre es texto del usuario. Un script se ve codificado, y un nombre
        // por encima del tope no se guarda (RS-13).
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("ana@cryptolab.test");
        using var authenticator = VirtualAuthenticator.Create();
        Assert.True(await lab.AddPasskeyAsync(authenticator, userVerified: true));

        const string Script = "<script>alert(1)</script>";
        var renamed = await lab.RenameAsync(authenticator, Script);
        Assert.Equal(HttpStatusCode.Redirect, renamed.StatusCode);

        var html = await lab.PasskeysHtmlAsync();
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>alert(1)</script>", html, StringComparison.Ordinal);
        var created = (await lab.PasskeysAsync("ana@cryptolab.test")).Single().CreatedAt.UtcDateTime
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Assert.Contains("Creada el " + created, html, StringComparison.Ordinal);

        var tooLong = new string('a', PasskeyOptions.MaxPasskeyNameLength + 1);
        var rejected = await lab.RenameAsync(authenticator, tooLong);
        var rejectedHtml = await rejected.Content.ReadAsStringAsync();
        Assert.Contains("El nombre no puede pasar de 200 caracteres.", rejectedHtml, StringComparison.Ordinal);
        var stored = await lab.PasskeysAsync("ana@cryptolab.test");
        Assert.Equal(Script, Assert.Single(stored).Name);
    }

    [Fact]
    public async Task DeletePasskey_WhenTheCredentialBelongsToAnotherUser_LeavesItInPlace()
    {
        // US-04 ❌5: ana conoce el id de una passkey de bruno y manda el formulario de borrado.
        // La de bruno sigue en la cuenta.
        await using var lab = await PasskeyLab.StartAsync();
        await lab.EnsureUserAsync("bruno@cryptolab.test");
        using var brunoKey = VirtualAuthenticator.Create();
        Assert.True(await lab.AddPasskeyAsync(brunoKey, userVerified: true));
        var brunoId = Base64Url.EncodeToString(brunoKey.CredentialId);

        lab.Client.ReplaceCookies(new Dictionary<string, string>());
        await lab.EnsureUserAsync("ana@cryptolab.test");
        var deleted = await lab.DeleteAsync(brunoId);
        var status = deleted.Headers.TryGetValues("Set-Cookie", out var cookies)
            ? string.Join(" | ", cookies)
            : "";

        // El formulario se ejecuta: redirige con el error, no con "Passkey eliminada".
        Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        Assert.Contains("no%20se%20pudo%20eliminar", status, StringComparison.OrdinalIgnoreCase);
        var remaining = await lab.PasskeysAsync("bruno@cryptolab.test");
        Assert.Equal(brunoKey.CredentialId, Assert.Single(remaining).CredentialId);
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
}

internal sealed record AssertionView(bool Succeeded, string Detail);

internal sealed class PasskeyLab : IAsyncDisposable
{
    private PasskeyLab(SessionHost host, SessionClient client, MutableTimeProvider clock)
    {
        Host = host;
        Client = client;
        Clock = clock;
    }

    public SessionHost Host { get; }

    public SessionClient Client { get; }

    public MutableTimeProvider Clock { get; }

    public static async Task<PasskeyLab> StartAsync()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero));
        var host = await SessionHost.StartAsync(clock, useRealPasskeyHandler: true, Map);
        return new PasskeyLab(host, host.CreateClient(allowAutoRedirect: false), clock);
    }

    public async Task EnsureUserAsync(string email)
    {
        var response = await Client.PostAsync(
            new Uri(Host.BaseUri, "/tests/ensure-user?email=" + Uri.EscapeDataString(email)),
            content: null);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, body);
    }

    public async Task<string> CreationOptionsAsync()
    {
        var token = await Client.AntiforgeryTokenAsync(new Uri(Host.BaseUri, "/Account/Manage/Passkeys"));
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
        });
        var response = await Client.PostAsync(new Uri(Host.BaseUri, "/Account/PasskeyCreationOptions"), body);
        var json = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, json);
        return json;
    }

    public async Task<string> RequestOptionsAsync(string email)
    {
        var token = await Client.AntiforgeryTokenAsync(new Uri(Host.BaseUri, "/Account/Login"));
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
        });
        var response = await Client.PostAsync(
            new Uri(Host.BaseUri, "/Account/PasskeyRequestOptions?username=" + Uri.EscapeDataString(email)),
            body);
        var json = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, json);
        return json;
    }

    public async Task<bool> AddPasskeyAsync(
        VirtualAuthenticator authenticator,
        bool userVerified,
        bool grant = true)
    {
        if (grant)
        {
            await GrantReauthenticationAsync();
        }

        var options = await CreationOptionsAsync();
        var credential = authenticator.CreateAttestation(options, PasskeyOptions.RelyingPartyOrigin, userVerified);
        var token = await Client.AntiforgeryTokenAsync(new Uri(Host.BaseUri, "/Account/Manage/Passkeys"));
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "add-passkey",
            ["__RequestVerificationToken"] = token,
            ["Input.CredentialJson"] = credential,
        });
        var response = await Client.PostAsync(new Uri(Host.BaseUri, "/Account/Manage/Passkeys"), body);
        if (response.StatusCode != HttpStatusCode.Redirect)
        {
            return false;
        }

        var location = response.Headers.Location?.OriginalString ?? "";
        return location.Contains("RenamePasskey", StringComparison.Ordinal);
    }

    /// <summary>
    /// Lee el fallo de <c>PerformPasskeyAssertionAsync</c>, sin abrir sesión.
    /// El mensaje es el de Identity (POC 0001, comprobación 5, y la firma de US-02 ❌7).
    /// </summary>
    public async Task<AssertionView> ReadAssertionAsync(string credentialJson)
    {
        using var body = new StringContent(credentialJson, Encoding.UTF8, "application/json");
        var response = await Client.PostAsync(new Uri(Host.BaseUri, "/tests/passkey-assertion"), body);
        var json = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, json);
        return JsonSerializer.Deserialize<AssertionView>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? new AssertionView(false, json);
    }

    public async Task<AssertionView> AssertAsync(string credentialJson, string? originHeader)
    {
        using var body = new StringContent(credentialJson, Encoding.UTF8, "application/json");
        Dictionary<string, string>? headers = originHeader is null
            ? null
            : new Dictionary<string, string> { ["Origin"] = originHeader };
        var response = await Client.PostAsync(new Uri(Host.BaseUri, "/tests/passkey-assert"), body, headers);
        var json = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, json);
        return JsonSerializer.Deserialize<AssertionView>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? new AssertionView(false, json);
    }

    public Task<HttpResponseMessage> PostLoginAsync(string credentialJson)
    {
        return PostFormAsync("/Account/Login", new Dictionary<string, string>
        {
            ["_handler"] = "login",
            ["Input.Email"] = "ana@cryptolab.test",
            ["Input.Password"] = "no-se-usa",
            ["Input.Passkey.CredentialJson"] = credentialJson,
        });
    }

    public async Task<HttpResponseMessage> RenameAsync(VirtualAuthenticator authenticator, string name)
    {
        var id = Base64Url.EncodeToString(authenticator.CredentialId);
        return await PostFormAsync("/Account/Manage/RenamePasskey/" + id, new Dictionary<string, string>
        {
            ["_handler"] = "rename-passkey",
            ["Input.Name"] = name,
        });
    }

    /// <summary>Reautenticación de esta sesión para <paramref name="action"/> (RS-14, S04).</summary>
    public Task<HttpResponseMessage> GrantReauthenticationAsync(string action = SecurityAudit.ActionAddPasskey) =>
        PostWithoutTokenAsync("/tests/grant-reauthentication?action=" + Uri.EscapeDataString(action));

    public Task<HttpResponseMessage> PostAddAsync(string credentialJson) =>
        PostFormAsync("/Account/Manage/Passkeys", new Dictionary<string, string>
        {
            ["_handler"] = "add-passkey",
            ["Input.CredentialJson"] = credentialJson,
        });

    public Task<HttpResponseMessage> DeleteAsync(string credentialId) =>
        PostFormAsync("/Account/Manage/DeletePasskey/" + credentialId, new Dictionary<string, string>
        {
            ["_handler"] = "confirm-delete",
        });

    public SessionClient CreateClient() => Host.CreateClient(allowAutoRedirect: false);

    /// <summary>Inicia sesión con la passkey en otro cliente: es el otro dispositivo.</summary>
    public async Task SignInWithPasskeyAsync(SessionClient client, VirtualAuthenticator authenticator, string email)
    {
        var login = new Uri(Host.BaseUri, "/Account/Login");
        var token = await client.AntiforgeryTokenAsync(login);
        using var optionsBody = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
        });
        var optionsResponse = await client.PostAsync(
            new Uri(Host.BaseUri, "/Account/PasskeyRequestOptions?username=" + Uri.EscapeDataString(email)),
            optionsBody);
        var options = await optionsResponse.Content.ReadAsStringAsync();
        Assert.True(optionsResponse.StatusCode == HttpStatusCode.OK, options);

        var credential = authenticator.CreateAssertion(options, PasskeyOptions.RelyingPartyOrigin, userVerified: true);
        var loginToken = await client.AntiforgeryTokenAsync(login);
        using var loginBody = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "login",
            ["__RequestVerificationToken"] = loginToken,
            ["Input.Email"] = email,
            ["Input.Password"] = "no-se-usa",
            ["Input.Passkey.CredentialJson"] = credential,
        });
        var signedIn = await client.PostAsync(login, loginBody);
        var body = await signedIn.Content.ReadAsStringAsync();
        Assert.True(signedIn.StatusCode == HttpStatusCode.Redirect, body);
    }

    public Task<HttpResponseMessage> CloseOtherSessionsAsync() =>
        PostFormAsync("/Account/Manage/CloseOtherSessions", new Dictionary<string, string>
        {
            ["_handler"] = "close-others",
        });

    public Task<HttpResponseMessage> ChangePasswordAsync(string current, string next) =>
        PostFormAsync("/Account/Manage/ChangePassword", new Dictionary<string, string>
        {
            ["_handler"] = "change-password",
            ["Input.OldPassword"] = current,
            ["Input.NewPassword"] = next,
            ["Input.ConfirmPassword"] = next,
        });

    public Task<HttpResponseMessage> GenerateRecoveryCodesAsync() =>
        PostFormAsync("/Account/Manage/GenerateRecoveryCodes", new Dictionary<string, string>
        {
            ["_handler"] = "generate-recovery-codes",
        });

    public async Task<string> PasskeysHtmlAsync()
    {
        var response = await Client.GetAsync(new Uri(Host.BaseUri, "/Account/Manage/Passkeys"));
        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return html;
    }

    public async Task<IList<UserPasskeyInfo>> PasskeysAsync(string email)
    {
        using var scope = Host.App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email);
        Assert.NotNull(user);
        return await users.GetPasskeysAsync(user);
    }

    public async Task<SessionView> SessionAsync()
    {
        var response = await Client.GetAsync(new Uri(Host.BaseUri, "/tests/session"));
        response.EnsureSuccessStatusCode();
        var view = await response.Content.ReadFromJsonAsync<SessionView>();
        return view ?? new SessionView(false, null, []);
    }

    public async Task<bool> IsAuthenticatedAsync() => (await SessionAsync()).Authenticated;

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await Host.DisposeAsync();
    }

    private async Task<HttpResponseMessage> PostFormAsync(string relative, Dictionary<string, string> fields)
    {
        var page = new Uri(Host.BaseUri, relative);
        fields["__RequestVerificationToken"] = await Client.AntiforgeryTokenAsync(page);
        using var body = new FormUrlEncodedContent(fields);
        return await Client.PostAsync(page, body);
    }

    private async Task<HttpResponseMessage> PostWithoutTokenAsync(string relative)
    {
        var response = await Client.PostAsync(new Uri(Host.BaseUri, relative), content: null);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, body);
        return response;
    }

    private static void Map(WebApplication app)
    {
        app.MapPost("/tests/ensure-user", async (
            HttpContext http,
            UserManager<ApplicationUser> users,
            SignInManager<ApplicationUser> signIn) =>
        {
            var email = http.Request.Query["email"].ToString();
            var user = await users.FindByEmailAsync(email);
            if (user is null)
            {
                user = new ApplicationUser
                {
                    UserName = email,
                    Email = email,
                    EmailConfirmed = true,
                    TwoFactorEnabled = true,
                };
                var created = await users.CreateAsync(user);
                if (!created.Succeeded)
                {
                    return Results.BadRequest(string.Join(' ', created.Errors.Select(error => error.Code)));
                }
            }

            await signIn.SignInAsync(user, isPersistent: false);
            return Results.NoContent();
        }).DisableAntiforgery();

        app.MapPost("/tests/grant-reauthentication", async (
            HttpContext http,
            UserManager<ApplicationUser> users,
            ReauthenticationGrantStore grants,
            string action) =>
        {
            var user = await users.GetUserAsync(http.User);
            if (user is null)
            {
                return Results.Unauthorized();
            }

            // La fila queda ligada a la sesión de la cookie que llegó, como la de la página.
            return await grants.GrantAsync(user, http.User, action)
                ? Results.NoContent()
                : Results.BadRequest();
        }).DisableAntiforgery();

        app.MapPost("/tests/passkey-assertion", async (HttpContext http, SignInManager<ApplicationUser> signIn) =>
        {
            using var reader = new StreamReader(http.Request.Body);
            var credential = await reader.ReadToEndAsync();
            var result = await signIn.PerformPasskeyAssertionAsync(credential);
            return Results.Json(new AssertionView(result.Succeeded, result.Failure?.Message ?? ""));
        }).DisableAntiforgery();

        app.MapPost("/tests/passkey-assert", async (HttpContext http, SignInManager<ApplicationUser> signIn) =>
        {
            using var reader = new StreamReader(http.Request.Body);
            var credential = await reader.ReadToEndAsync();
            try
            {
                var result = await signIn.PasskeySignInAsync(credential);
                return Results.Json(new AssertionView(result.Succeeded, result.ToString() ?? ""));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return Results.Json(new AssertionView(false, exception.GetType().Name + ": " + exception.Message));
            }
        }).DisableAntiforgery();
    }
}
