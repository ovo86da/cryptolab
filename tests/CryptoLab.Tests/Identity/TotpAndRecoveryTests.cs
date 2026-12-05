// TOTP de un solo uso, activación obligatoria y códigos de recuperación (T07).
using System.Net;
using System.Text.RegularExpressions;
using CryptoLab.Common;
using CryptoLab.Identity;
using CryptoLab.Identity.Data;
using CryptoLab.Tests.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace CryptoLab.Tests.Identity;

public class TotpAndRecoveryTests
{
    private const string Password = "Contraseña-de-prueba-1";

    private const string RememberMachineCookie = "__Host-cryptolab-idp-2fa-remember";

    private static readonly DateTimeOffset Start = new(2026, 11, 30, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Normalize_RejectsTheTemplateBypassAndAbsoluteUrls()
    {
        // Por verificar (T-29), .NET 10.0.15: "https://…" es absoluta y "//…" es relativa.
        // La plantilla manda esos casos a NavigationManager.ToBaseRelativePath, que lanza
        // ArgumentException si la URI no está bajo la base (aspnetcore v10.0.15,
        // NavigationManager.cs): no sale del sitio, pero tampoco elige una ruta local.
        // "/\sitio" ni siquiera es relativa bien formada en esta versión.
        Assert.False(Uri.IsWellFormedUriString("https://sitio-falso.example", UriKind.Relative));
        Assert.True(Uri.IsWellFormedUriString("//sitio-falso.example", UriKind.Relative));
        Assert.False(Uri.IsWellFormedUriString("/\\sitio-falso.example", UriKind.Relative));
        Assert.Equal("", LocalReturnUrl.Normalize("/\\sitio-falso.example"));
        Assert.Equal("", LocalReturnUrl.Normalize("https://sitio-falso.example"));
        Assert.Equal("", LocalReturnUrl.Normalize("//sitio-falso.example"));
        Assert.Equal("/connect/authorize?client_id=cryptolab-web", LocalReturnUrl.Normalize("/connect/authorize?client_id=cryptolab-web"));
        Assert.Equal("Account/Lockout", LocalReturnUrl.Normalize("Account/Lockout"));
    }

    [Fact]
    public void Compute_MatchesRfc6238AppendixB()
    {
        // Vectores SHA-1 del RFC 6238, apéndice B, semilla "12345678901234567890".
        // El cálculo es el de TotpCode, no el del proveedor: si el código se desvía, se ve aquí.
        const string seed = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        Assert.Equal(287082, TotpCode.Compute(seed, 59 / 30));
        Assert.Equal("081804", TotpCode.Format(TotpCode.Compute(seed, 1111111109L / 30)));
        Assert.Equal(279037, TotpCode.Compute(seed, 2000000000L / 30));
    }

    [Fact]
    public async Task PasswordSignIn_WithoutTotp_DoesNotOpenASession()
    {
        // US-01 ❌3: con la contraseña ya escrita, abrir una página protegida o volver a la
        // web no crea sesión y devuelve a la pantalla del TOTP.
        var clock = new MutableTimeProvider(Start);
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        const string email = "ana@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: true);

        var password = await client.PostLoginAsync(host.BaseUri, email, Password);
        Assert.Equal(HttpStatusCode.Redirect, password.StatusCode);
        Assert.Contains("/Account/LoginWith2fa", password.Headers.Location?.OriginalString, StringComparison.Ordinal);
        AssertNoApplicationCookie(password);

        // Una página que exige sesión. /auth, la de la plantilla, se quitó en S04 (RS-63).
        var page = await client.GetAsync(new Uri(host.BaseUri, "/Account/Manage"));
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.Contains("/Account/LoginWith2fa", page.Headers.Location?.OriginalString, StringComparison.Ordinal);

        var authorize = await client.GetAsync(Authorize(host));
        Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);
        var location = authorize.Headers.Location?.OriginalString ?? "";
        Assert.Contains("/Account/LoginWith2fa", location, StringComparison.Ordinal);
        Assert.DoesNotContain("code=", location, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PasswordSignIn_WithRememberMachineCookie_StillRequiresTotp()
    {
        // US-01 ❌3: "Remember this machine" dejaba __Host-cryptolab-idp-2fa-remember.
        // Un cliente que solo presenta esa cookie y envía la contraseña abría sesión
        // sin el TOTP (RF-07). El formulario sigue mandando el campo; no debe escribir la cookie.
        // La petición de prueba la deja como la dejaba Identity, para una cookie ya emitida.
        var clock = new MutableTimeProvider(Start);
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        const string email = "ana@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: true);

        Assert.Equal(HttpStatusCode.Redirect, (await client.PostLoginAsync(host.BaseUri, email, Password)).StatusCode);
        var remembered = await client.PostTotpAsync(
            host.BaseUri,
            await host.CurrentTotpAsync(email),
            rememberMachine: true);
        AssertSignedIn(remembered);
        Assert.False(SetsCookie(remembered, RememberMachineCookie));

        var issued = await client.PostAsync(
            new Uri(host.BaseUri, "/tests/remember-machine?email=" + Uri.EscapeDataString(email)),
            null);
        Assert.Equal(HttpStatusCode.NoContent, issued.StatusCode);
        Assert.True(client.CopyCookies().TryGetValue(RememberMachineCookie, out var remember));

        using var other = host.CreateClient();
        other.ReplaceCookies(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [RememberMachineCookie] = remember,
        });
        var password = await other.PostLoginAsync(host.BaseUri, email, Password);
        Assert.Equal(HttpStatusCode.Redirect, password.StatusCode);
        Assert.Contains("/Account/LoginWith2fa", password.Headers.Location?.OriginalString, StringComparison.Ordinal);
        AssertNoApplicationCookie(password);
    }

    [Fact]
    public async Task TotpSignIn_ReusesTheSameCode_AndRejectsIt()
    {
        // US-01 ❌4: el mismo código, dentro de sus 30 segundos, no sirve otra vez. Es lo que
        // reenviaría un phishing con proxy. Tampoco un paso anterior al último aceptado.
        var clock = new MutableTimeProvider(Start);
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        const string email = "ana@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: true);
        var key = await host.AuthenticatorKeyAsync(email);
        var step = TotpCode.StepAt(clock.GetUtcNow());

        Assert.Equal(HttpStatusCode.Redirect, (await client.PostLoginAsync(host.BaseUri, email, Password)).StatusCode);
        var first = await client.PostTotpAsync(host.BaseUri, TotpCode.Format(TotpCode.Compute(key, (ulong)step)));
        AssertSignedIn(first);

        using var again = host.CreateClient();
        Assert.Equal(HttpStatusCode.Redirect, (await again.PostLoginAsync(host.BaseUri, email, Password)).StatusCode);
        var replay = await again.PostTotpAsync(host.BaseUri, TotpCode.Format(TotpCode.Compute(key, (ulong)step)));
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Contains("el código de la app autenticadora no es válido.", WebUtility.HtmlDecode(await replay.Content.ReadAsStringAsync()), StringComparison.Ordinal);

        var earlier = await again.PostTotpAsync(host.BaseUri, TotpCode.Format(TotpCode.Compute(key, (ulong)(step - 1))));
        Assert.Equal(HttpStatusCode.OK, earlier.StatusCode);
        Assert.Contains("el código de la app autenticadora no es válido.", WebUtility.HtmlDecode(await earlier.Content.ReadAsStringAsync()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TotpSignIn_CodeOutsideTheOneStepWindow_IsRejected()
    {
        // US-01 ❌5: un código de más de un periodo de 30 segundos, hacia atrás o hacia adelante, se rechaza.
        var clock = new MutableTimeProvider(Start);
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        const string email = "ana@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: true);
        var key = await host.AuthenticatorKeyAsync(email);
        var step = TotpCode.StepAt(clock.GetUtcNow());

        Assert.Equal(HttpStatusCode.Redirect, (await client.PostLoginAsync(host.BaseUri, email, Password)).StatusCode);
        foreach (var delta in new[] { -2, 2 })
        {
            var response = await client.PostTotpAsync(
                host.BaseUri,
                TotpCode.Format(TotpCode.Compute(key, (ulong)(step + delta))));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("el código de la app autenticadora no es válido.", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        var inside = await client.PostTotpAsync(host.BaseUri, TotpCode.Format(TotpCode.Compute(key, (ulong)(step + 1))));
        AssertSignedIn(inside);
    }

    [Fact]
    public async Task TotpSignIn_AbsoluteReturnUrl_StaysOnThisHost()
    {
        // US-01 ❌10: ReturnUrl absoluto, también en el enlace al código de recuperación, no saca
        // del servidor. Una ruta local sí se conserva. "/\sitio" es el hueco de la plantilla (T-29).
        var clock = new MutableTimeProvider(Start);
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        const string email = "ana@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: true);

        var login = new Uri(host.BaseUri, "/Account/Login?ReturnUrl=https://sitio-falso.example");
        var password = await client.PostLoginAsync(login, email, Password);
        var toTotp = password.Headers.Location?.OriginalString ?? "";
        Assert.DoesNotContain("sitio-falso.example", toTotp, StringComparison.Ordinal);

        var totpPage = await client.GetAsync(new Uri(host.BaseUri, "/Account/LoginWith2fa?ReturnUrl=https://sitio-falso.example"));
        var html = await totpPage.Content.ReadAsStringAsync();
        var recovery = Regex.Match(html, "href=\"([^\"]*LoginWithRecoveryCode[^\"]*)\"");
        Assert.True(recovery.Success, html);
        Assert.DoesNotContain("sitio-falso.example", recovery.Groups[1].Value, StringComparison.Ordinal);

        var slashCode = await host.CurrentTotpAsync(email);
        var slash = await client.PostTotpToAsync(
            host.BaseUri,
            "/Account/LoginWith2fa?ReturnUrl=" + Uri.EscapeDataString("/\\sitio-falso.example"),
            slashCode);
        Assert.DoesNotContain("sitio-falso.example", slash.Headers.Location?.OriginalString ?? "", StringComparison.Ordinal);
        AssertSignedIn(slash);

        using var local = host.CreateClient();
        // "://" en la query no convierte la ruta en absoluta: si no, el inicio cae en "/".
        var localLogin = new Uri(host.BaseUri, "/Account/Login?ReturnUrl=" + Uri.EscapeDataString("/Account/Manage?next=https://x"));
        var toLocal = await local.PostLoginAsync(localLogin, email, Password);
        var toLocalText = toLocal.Headers.Location?.OriginalString ?? "";
        Assert.True(
            toLocalText.Contains("%2FAccount%2FManage", StringComparison.OrdinalIgnoreCase)
            || toLocalText.Contains("returnUrl=/Account/Manage", StringComparison.OrdinalIgnoreCase),
            toLocalText);
        // El código del paso anterior ya se usó en esta prueba. El siguiente periodo sí entra.
        clock.Advance(TimeSpan.FromSeconds(30));
        var entered = await local.PostTotpToAsync(
            host.BaseUri,
            "/Account/LoginWith2fa?ReturnUrl=" + Uri.EscapeDataString("/Account/Manage?next=https://x"),
            await host.CurrentTotpAsync(email));
        AssertSignedIn(entered);
        var enteredAt = entered.Headers.Location ?? throw new InvalidOperationException("El TOTP no redirigió.");
        var enteredUri = enteredAt.IsAbsoluteUri ? enteredAt : new Uri(host.BaseUri, enteredAt);
        Assert.Equal(host.BaseUri.Host, enteredUri.Host);
        Assert.Equal(host.BaseUri.Port, enteredUri.Port);
        Assert.StartsWith("/Account/Manage", enteredUri.PathAndQuery, StringComparison.Ordinal);
        Assert.Contains("next=", enteredUri.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TotpSignIn_TwoParallelRequestsWithTheSameCode_AcceptsOnlyOne()
    {
        // US-01 ❌11: dos peticiones a la vez con el mismo código. Solo una entra.
        var clock = new MutableTimeProvider(Start);
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        const string email = "ana@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: true);
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostLoginAsync(host.BaseUri, email, Password)).StatusCode);
        var code = await host.CurrentTotpAsync(email);
        var page = new Uri(host.BaseUri, "/Account/LoginWith2fa");
        var token = await client.AntiforgeryTokenAsync(page);

        using var other = host.CreateClient();
        other.ReplaceCookies(client.CopyCookies());
        var first = client.PostTotpWithTokenAsync(page, token, code);
        var second = other.PostTotpWithTokenAsync(page, token, code);
        var results = await Task.WhenAll(first, second);
        Assert.Equal(1, results.Count(response => IsSignedIn(response)));
    }

    [Fact]
    public async Task ActivateTotp_WrongCode_DoesNotEnableAndCountsTowardLockout()
    {
        // US-24 ❌5: un código incorrecto no activa el TOTP, cuenta para el bloqueo y no da acceso.
        var clock = new MutableTimeProvider(Start);
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        const string email = "dora@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: false);

        Assert.Contains(
            "/Account/ActivateTotp",
            (await client.PostLoginAsync(host.BaseUri, email, Password)).Headers.Location?.OriginalString,
            StringComparison.Ordinal);
        // El GET crea la semilla. Hasta entonces no hay clave que calcular.
        await client.GetAsync(new Uri(host.BaseUri, "/Account/ActivateTotp"));
        var real = await host.CurrentTotpAsync(email);
        var wrong = real == "000000" ? "000001" : "000000";
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var rejected = await client.PostActivateAsync(host.BaseUri, wrong);
            Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
            var rejectedHtml = await rejected.Content.ReadAsStringAsync();
            Assert.True(
                rejectedHtml.Contains("El código no es válido.", StringComparison.Ordinal)
                || rejectedHtml.Contains("c&#xF3;digo no es v&#xE1;lido", StringComparison.Ordinal)
                || rejectedHtml.Contains("c&#243;digo no es v&#225;lido", StringComparison.Ordinal),
                rejectedHtml.Length > 1800 ? rejectedHtml[..1800] : rejectedHtml);
        }

        var locked = await client.PostActivateAsync(host.BaseUri, wrong);
        Assert.Equal(HttpStatusCode.Redirect, locked.StatusCode);
        Assert.Contains("Account/Lockout", locked.Headers.Location?.OriginalString, StringComparison.Ordinal);
        var user = await host.ReloadAsync(email);
        Assert.False(user.TwoFactorEnabled);
        Assert.Equal(1, user.LockoutCount);

        // Una página que exige sesión. /auth, la de la plantilla, se quitó en S04 (RS-63).
        var page = await client.GetAsync(new Uri(host.BaseUri, "/Account/Manage"));
        Assert.NotEqual(HttpStatusCode.OK, page.StatusCode);
    }

    [Fact]
    public async Task ActivateTotp_SkippingThePage_DoesNotOpenASession()
    {
        // US-24 ❌6: después de la contraseña, abrir la app o volver a la web no da sesión
        // y devuelve a la activación.
        var clock = new MutableTimeProvider(Start);
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        const string email = "dora@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: false);

        var password = await client.PostLoginAsync(host.BaseUri, email, Password);
        AssertNoApplicationCookie(password);
        Assert.Contains("/Account/ActivateTotp", password.Headers.Location?.OriginalString, StringComparison.Ordinal);

        // Una página que exige sesión. /auth, la de la plantilla, se quitó en S04 (RS-63).
        var page = await client.GetAsync(new Uri(host.BaseUri, "/Account/Manage"));
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.Contains("/Account/ActivateTotp", page.Headers.Location?.OriginalString, StringComparison.Ordinal);

        var authorize = await client.GetAsync(Authorize(host));
        var location = authorize.Headers.Location?.OriginalString ?? "";
        Assert.Contains("/Account/ActivateTotp", location, StringComparison.Ordinal);
        Assert.DoesNotContain("code=", location, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ActivateTotp_DoesNotPutTheSecretInTheLogTheUrlOrTheCache()
    {
        // US-24 ❌7: la clave y la URI otpauth:// no van al log, a la URL ni a la caché.
        // En la página sí está la clave: hace falta para pegarla (RF-12).
        var logs = new CollectingLoggerProvider();
        var clock = new MutableTimeProvider(Start);
        await using var host = await LockoutHost.StartAsync(clock, logs: logs);
        using var client = host.CreateClient();
        const string email = "dora@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: false);

        var password = await client.PostLoginAsync(host.BaseUri, email, Password);
        var page = await client.GetAsync(new Uri(host.BaseUri, "/Account/ActivateTotp"));
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("no-store", page.Headers.CacheControl?.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("otpauth://", html, StringComparison.Ordinal);
        var key = Regex.Match(html, "id=\"totp-key\">([^<]+)<").Groups[1].Value;
        Assert.False(string.IsNullOrWhiteSpace(key));
        var compact = key.Replace(" ", "", StringComparison.Ordinal);
        AssertLocationHidesSecret(password, compact);
        var activated = await client.PostActivateAsync(host.BaseUri, await host.CurrentTotpAsync(email));
        AssertLocationHidesSecret(activated, compact);
        var again = await client.GetAsync(new Uri(host.BaseUri, "/Account/ActivateTotp"));
        Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);
        AssertLocationHidesSecret(again, compact);
        var written = string.Join('\n', logs.Messages);
        Assert.DoesNotContain(compact, written, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("otpauth://", written, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ActivateTotp_ShowsRecoveryCodesOnce_AndStoresOnlyTheHash()
    {
        // US-24 ❌8: los códigos se ven una sola vez. Al volver, no están. En la base solo queda el hash.
        var clock = new MutableTimeProvider(Start);
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        const string email = "dora@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: false);

        await client.PostLoginAsync(host.BaseUri, email, Password);
        await client.GetAsync(new Uri(host.BaseUri, "/Account/ActivateTotp"));
        var activated = await client.PostActivateAsync(host.BaseUri, await host.CurrentTotpAsync(email));
        var html = await activated.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, activated.StatusCode);
        Assert.Contains("no-store", activated.Headers.CacheControl?.ToString(), StringComparison.Ordinal);
        var codes = Regex.Matches(html, "class=\"recovery-code\">([^<]+)<")
            .Select(match => match.Groups[1].Value)
            .ToArray();
        Assert.Equal(TotpEnrollment.RecoveryCodeCount, codes.Length);

        var again = await client.GetAsync(new Uri(host.BaseUri, "/Account/ActivateTotp"));
        var second = again.Headers.Location?.OriginalString ?? await again.Content.ReadAsStringAsync();
        foreach (var code in codes)
        {
            Assert.DoesNotContain(code, second, StringComparison.Ordinal);
        }

        var stored = await host.RecoveryCodeTokenAsync(email);
        Assert.Contains("rc1:", stored, StringComparison.Ordinal);
        foreach (var code in codes)
        {
            Assert.DoesNotContain(code, stored, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AuthenticatorKey_CopiedToAnotherUser_DoesNotVerify()
    {
        // US-22 ❌10: la semilla cifrada de bruno, copiada a la fila de ana, no sirve para ana.
        // El dato asociado es el id del usuario.
        var clock = new MutableTimeProvider(Start);
        await using var host = await LockoutHost.StartAsync(clock);
        await host.CreateUserAsync("ana@cryptolab.test", Password, twoFactor: true);
        await host.CreateUserAsync("bruno@cryptolab.test", Password, twoFactor: true);
        var brunoKey = await host.AuthenticatorKeyAsync("bruno@cryptolab.test");
        await host.CopyAuthenticatorTokenAsync("bruno@cryptolab.test", "ana@cryptolab.test");
        var stored = await host.AuthenticatorTokenAsync("ana@cryptolab.test");
        Assert.StartsWith("totp1:1:", stored, StringComparison.Ordinal);
        Assert.DoesNotContain(brunoKey, stored, StringComparison.Ordinal);

        using var client = host.CreateClient();
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostLoginAsync(host.BaseUri, "ana@cryptolab.test", Password)).StatusCode);
        var code = TotpCode.Format(TotpCode.Compute(brunoKey, (ulong)TotpCode.StepAt(clock.GetUtcNow())));
        var rejected = await client.PostTotpAsync(host.BaseUri, code);
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        Assert.Contains("el código de la app autenticadora no es válido.", WebUtility.HtmlDecode(await rejected.Content.ReadAsStringAsync()), StringComparison.Ordinal);
    }

    private static Uri Authorize(LockoutHost host)
    {
        var verifier = Pkce.Verifier();
        var query = new Dictionary<string, string?>
        {
            ["client_id"] = OpenIddictServerSetup.WebClientId,
            ["redirect_uri"] = OpenIddictServerSetup.RedirectUri,
            ["response_type"] = "code",
            ["scope"] = "openid offline_access cryptolab_api",
            ["code_challenge"] = Pkce.Challenge(verifier),
            ["code_challenge_method"] = "S256",
            ["state"] = "estado",
        };
        return new Uri(QueryHelpers.AddQueryString(new Uri(host.BaseUri, "/connect/authorize").AbsoluteUri, query));
    }

    private static void AssertLocationHidesSecret(HttpResponseMessage response, string compactKey)
    {
        var location = response.Headers.Location?.OriginalString ?? "";
        Assert.DoesNotContain(compactKey, location, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("otpauth", location, StringComparison.OrdinalIgnoreCase);
    }

    private static bool SetsCookie(HttpResponseMessage response, string name)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            return false;
        }

        return cookies.Any(cookie => cookie.StartsWith(name + "=", StringComparison.Ordinal));
    }

    private static void AssertNoApplicationCookie(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            return;
        }

        Assert.DoesNotContain(
            cookies,
            cookie => cookie.StartsWith(IdentitySession.ApplicationCookieName + "=", StringComparison.Ordinal));
    }

    private static void AssertSignedIn(HttpResponseMessage response)
    {
        Assert.True(IsSignedIn(response), response.Headers.Location?.OriginalString);
    }

    private static bool IsSignedIn(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.Redirect
        && response.Headers.Location is { } location
        && !location.OriginalString.Contains("Account/Login", StringComparison.Ordinal)
        && !location.OriginalString.Contains("Account/Lockout", StringComparison.Ordinal)
        && !location.OriginalString.Contains("ActivateTotp", StringComparison.Ordinal);
}
