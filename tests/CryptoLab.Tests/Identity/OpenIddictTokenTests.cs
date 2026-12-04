// Endpoints, cliente y tokens de OpenIddict (T05). step_up_id entra al access token (T18b).
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CryptoLab.Common;
using CryptoLab.Identity;
using CryptoLab.Tests.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;

namespace CryptoLab.Tests.Identity;

public class OpenIddictTokenTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 30, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Authorize_PromptLoginOrMaxAgeWithoutFreshSignIn_ShowsLoginAndDoesNotIssueCode()
    {
        // US-05 ❌8: la web pidió prompt=login o max_age=0. Volver a /connect/authorize sin
        // autenticarse, o con la marca de la hora del desafío alterada, no emite el código
        // y vuelve a la página de inicio de sesión (RS-14).
        var clock = new MutableTimeProvider(Start);
        await using var host = await SessionHost.StartAsync(clock);
        using var client = host.CreateClient(allowAutoRedirect: false);
        await client.SignInWithPasskeyAsync(host.BaseUri);
        clock.Advance(TimeSpan.FromSeconds(1));

        foreach (var (prompt, maxAge) in new (string? Prompt, string? MaxAge)[]
        {
            ("login", null),
            (null, "0"),
        })
        {
            var authorize = AuthorizeUri(host, Pkce.Challenge(Pkce.Verifier()), prompt, maxAge);
            var direct = await client.GetAsync(authorize);
            AssertShowsLogin(direct);

            var tampered = TamperMark(host, direct);
            var altered = await client.GetAsync(tampered);
            AssertShowsLogin(altered);

            var cookies = client.CopyCookies();
            client.ReplaceCookies(new Dictionary<string, string>());
            var anonymous = await client.GetAsync(authorize);
            AssertShowsLogin(anonymous);
            client.ReplaceCookies(cookies);
        }
    }

    [Fact]
    public async Task Authorize_ReusedMarkFromAnotherChallenge_ShowsLoginAndDoesNotIssueCode()
    {
        // US-05 ❌8: sin sesión, a las 15:00, se pide prompt=login y se guarda la marca.
        // ana entra a las 15:10. A las 16:00, con su cookie y esa marca vieja pero otro
        // code_challenge, no se entrega el código: la marca no es de esta petición.
        // La cookie de inactividad vence a los 15 minutos (RS-19). Se renueva cada 10 para
        // que el rechazo sea por el hash y no por una sesión vencida.
        var clock = new MutableTimeProvider(Start);
        await using var host = await SessionHost.StartAsync(clock);
        using var client = host.CreateClient(allowAutoRedirect: false);

        var stolen = await client.GetAsync(AuthorizeUri(host, Pkce.Challenge(Pkce.Verifier()), "login", null));
        AssertShowsLogin(stolen);
        var mark = Mark(host, stolen);

        clock.Advance(TimeSpan.FromMinutes(10));
        await client.SignInWithPasskeyAsync(host.BaseUri);

        // La sesión sigue activa. Lo único que cambia respecto de la marca guardada es el code_challenge.
        var idle = TimeSpan.Zero;
        while (idle < TimeSpan.FromMinutes(50))
        {
            clock.Advance(TimeSpan.FromMinutes(10));
            idle += TimeSpan.FromMinutes(10);
            Assert.True((await client.GetSessionAsync()).Authenticated);
        }

        Assert.True((await client.GetSessionAsync()).Authenticated);
        var replay = WithMark(
            AuthorizeUri(host, Pkce.Challenge(Pkce.Verifier()), "login", null),
            mark);
        var response = await client.GetAsync(replay);
        AssertShowsLogin(response);
    }

    [Theory]
    [InlineData("login", null)]
    [InlineData(null, "0")]
    public async Task Authorize_AfterFreshSignInWithPromptOrMaxAge_IssuesCodeWithNewAuthTime(string? prompt, string? maxAge)
    {
        // prompt=login y max_age=0, cuando sí hay un inicio nuevo: se entrega el código y
        // auth_time del ID token y del access token es el de ese inicio, no el anterior.
        var clock = new MutableTimeProvider(Start);
        await using var host = await SessionHost.StartAsync(clock);
        using var client = host.CreateClient(allowAutoRedirect: false);
        await client.SignInWithPasskeyAsync(host.BaseUri);
        var previous = (await client.GetSessionAsync()).AuthTime;

        clock.Advance(TimeSpan.FromMinutes(10));
        var verifier = Pkce.Verifier();
        var challenge = await client.GetAsync(AuthorizeUri(host, Pkce.Challenge(verifier), prompt, maxAge));
        AssertShowsLogin(challenge);
        await client.SignInAgainAsync(host.BaseUri);
        var freshAuthTime = long.Parse((await client.GetSessionAsync()).AuthTime!, System.Globalization.CultureInfo.InvariantCulture);

        var back = await client.GetAsync(new Uri(host.BaseUri, LoginReturnUrl(host, challenge)));
        var location = back.Headers.Location?.ToString() ?? "";
        Assert.True(back.StatusCode == HttpStatusCode.Found, location);
        var code = QueryHelpers.ParseQuery(back.Headers.Location!.Query)["code"].ToString();
        Assert.False(string.IsNullOrEmpty(code));

        var tokens = await ExchangeAsync(host, client, code, verifier);
        Assert.Equal(freshAuthTime, Payload(tokens.AccessToken).GetProperty("auth_time").GetInt64());
        Assert.Equal(freshAuthTime, Payload(tokens.IdToken).GetProperty("auth_time").GetInt64());
        Assert.NotEqual(previous, freshAuthTime.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.False(Payload(tokens.AccessToken).TryGetProperty(StepUpBinding.ParameterName, out _));
    }

    [Fact]
    public async Task Authorize_WithStepUpId_CopiesItToTheAccessTokenOnly()
    {
        // T18b: la web manda step_up_id en /connect/authorize. El access token lo trae
        // como claim y el ID token no. Un inicio sin ese parámetro no lo inventa.
        // El refresh lo conserva: si no, una renovación dentro de los 2 minutos ya no
        // serviría para el desafío que pidió la reautenticación (RS-18).
        var stepUpId = "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaa1";
        var clock = new MutableTimeProvider(Start);
        await using var host = await SessionHost.StartAsync(clock);
        using var client = host.CreateClient(allowAutoRedirect: false);
        await client.SignInWithPasskeyAsync(host.BaseUri);
        clock.Advance(TimeSpan.FromMinutes(10));

        var verifier = Pkce.Verifier();
        var challenge = await client.GetAsync(AuthorizeUri(host, Pkce.Challenge(verifier), "login", "0", stepUpId: stepUpId));
        AssertShowsLogin(challenge);
        await client.SignInAgainAsync(host.BaseUri);
        var back = await client.GetAsync(new Uri(host.BaseUri, LoginReturnUrl(host, challenge)));
        var location = back.Headers.Location?.ToString() ?? "";
        Assert.True(back.StatusCode == HttpStatusCode.Found, location);
        var code = QueryHelpers.ParseQuery(back.Headers.Location!.Query)["code"].ToString();
        var tokens = await ExchangeAsync(host, client, code, verifier);

        Assert.Equal(stepUpId, Payload(tokens.AccessToken).GetProperty(StepUpBinding.ParameterName).GetString());
        Assert.False(Payload(tokens.IdToken).TryGetProperty(StepUpBinding.ParameterName, out _));

        var refreshed = await RefreshAsync(host, client, tokens.RefreshToken);
        var refreshedBody = await refreshed.Content.ReadAsStringAsync();
        Assert.True(refreshed.StatusCode == HttpStatusCode.OK, refreshedBody);
        var refreshedAccess = JsonDocument.Parse(refreshedBody).RootElement.GetProperty("access_token").GetString()!;
        Assert.Equal(stepUpId, Payload(refreshedAccess).GetProperty(StepUpBinding.ParameterName).GetString());

        var plain = await IssueTokensAsync(host, client);
        Assert.False(Payload(plain.AccessToken).TryGetProperty(StepUpBinding.ParameterName, out _));
    }

    [Fact]
    public async Task Authorize_NormalSignInWithStepUpId_OmitsTheClaim()
    {
        // H1 de T18b: la sesión ya existe y /connect/authorize no pide prompt=login ni
        // max_age. Aunque la URL traiga step_up_id, el access token no lleva el claim.
        // Si lo llevara, un auth_time que no es una reautenticación quedaría ligado a un desafío.
        var stepUpId = "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbb1";
        var clock = new MutableTimeProvider(Start);
        await using var host = await SessionHost.StartAsync(clock);
        using var client = host.CreateClient(allowAutoRedirect: false);
        await client.SignInWithPasskeyAsync(host.BaseUri);

        var verifier = Pkce.Verifier();
        var authorize = await client.GetAsync(
            AuthorizeUri(host, Pkce.Challenge(verifier), prompt: null, maxAge: null, stepUpId: stepUpId));
        var location = authorize.Headers.Location?.ToString() ?? "";
        Assert.True(authorize.StatusCode == HttpStatusCode.Found, location);
        Assert.Contains("code=", location, StringComparison.Ordinal);
        var code = QueryHelpers.ParseQuery(authorize.Headers.Location!.Query)["code"].ToString();
        var tokens = await ExchangeAsync(host, client, code, verifier);

        Assert.False(Payload(tokens.AccessToken).TryGetProperty(StepUpBinding.ParameterName, out _));
        Assert.False(Payload(tokens.IdToken).TryGetProperty(StepUpBinding.ParameterName, out _));
    }

    [Fact]
    public async Task Authorize_StepUpIdChangedAfterSignIn_ShowsLoginAndDoesNotIssueCode()
    {
        // T18b: ana se reautenticó para un desafío. Cambiar step_up_id por el de otro,
        // en la vuelta a /connect/authorize, no emite el código. La marca de prompt=login
        // queda ligada a ese id. Si no, el access token llevaría el id que el atacante
        // eligió después del inicio (RS-18).
        var original = "11111111-1111-4111-8111-111111111111";
        var swapped = "22222222-2222-4222-8222-222222222222";
        var clock = new MutableTimeProvider(Start);
        await using var host = await SessionHost.StartAsync(clock);
        using var client = host.CreateClient(allowAutoRedirect: false);
        await client.SignInWithPasskeyAsync(host.BaseUri);
        clock.Advance(TimeSpan.FromMinutes(10));

        var challenge = await client.GetAsync(AuthorizeUri(host, Pkce.Challenge(Pkce.Verifier()), "login", "0", stepUpId: original));
        AssertShowsLogin(challenge);
        await client.SignInAgainAsync(host.BaseUri);
        var changed = SwapStepUpId(LoginReturnUrl(host, challenge), swapped);
        var response = await client.GetAsync(new Uri(host.BaseUri, changed));
        AssertShowsLogin(response);
    }

    [Fact]
    public async Task Authorize_ExpiredReauthenticationMark_ShowsLoginAndDoesNotIssueCode()
    {
        // La marca venció. Aunque la hora y el hash coinciden con esta petición, no se
        // entrega el código. El vencimiento lo aplica Data Protection con el reloj del
        // sistema, no con el TimeProvider de la prueba.
        var clock = new MutableTimeProvider(Start);
        await using var host = await SessionHost.StartAsync(clock);
        using var client = host.CreateClient(allowAutoRedirect: false);
        await client.SignInWithPasskeyAsync(host.BaseUri);

        var challenge = Pkce.Challenge(Pkce.Verifier());
        var authorize = AuthorizeUri(host, challenge, "login", null);
        var binding = ReauthenticationMark.Binding(
            OpenIddictServerSetup.WebClientId,
            OpenIddictServerSetup.RedirectUri,
            challenge,
            "estado",
            nonce: null);
        // El vencimiento lo pone Data Protection con el reloj del sistema. El propósito es
        // el de producción para que el servidor acepte descifrarla y la rechace por caducada.
        var payload = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{Start.ToUnixTimeSeconds()}.{binding}");
        var expired = host.App.Services.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector(ReauthenticationMark.Purpose)
            .ToTimeLimitedDataProtector()
            .Protect(payload, DateTimeOffset.UtcNow.AddMinutes(-1));
        var response = await client.GetAsync(WithMark(authorize, expired));
        AssertShowsLogin(response);
    }

    [Fact]
    public async Task Token_CodeExchangeWithShippedLogLevels_LogOmitsCodeVerifier()
    {
        // RS-39 (T18d): quien lee la consola del servidor de identidad en la demostración
        // no puede sacar de ahí el code_verifier de PKCE, ni el código, el secreto del
        // cliente o los tokens del canje. Con el verificador y un código robado, otro
        // canjearía el código. OpenIddict 7.10 escribe la petición de token completa,
        // con el code_verifier, en Information, y el código en Debug: lo que lo impide
        // es "OpenIddict": "Warning" en los appsettings, y esta prueba usa esos niveles.
        var logs = new CollectingLoggerProvider();
        var clock = new MutableTimeProvider(Start);
        await using var host = await SessionHost.StartAsync(clock, useRealPasskeyHandler: false, configureApp: null, logs);
        using var client = host.CreateClient(allowAutoRedirect: false);
        await client.SignInWithPasskeyAsync(host.BaseUri);
        var verifier = Pkce.Verifier();
        var authorize = await client.GetAsync(AuthorizeUri(host, Pkce.Challenge(verifier), prompt: null, maxAge: null));
        Assert.Equal(HttpStatusCode.Found, authorize.StatusCode);
        var code = QueryHelpers.ParseQuery(authorize.Headers.Location!.Query)["code"].ToString();
        Assert.False(string.IsNullOrEmpty(code));

        var tokens = await ExchangeAsync(host, client, code, verifier);

        // El log de la prueba sí recibe las líneas de Information: la ausencia no es un log vacío.
        Assert.Contains(logs.Messages, message => message.Contains("Now listening on", StringComparison.Ordinal));
        foreach (var message in logs.Messages)
        {
            Assert.DoesNotContain(verifier, message, StringComparison.Ordinal);
            Assert.DoesNotContain(code, message, StringComparison.Ordinal);
            Assert.DoesNotContain(host.WebClientSecret, message, StringComparison.Ordinal);
            Assert.DoesNotContain(tokens.AccessToken, message, StringComparison.Ordinal);
            Assert.DoesNotContain(tokens.RefreshToken, message, StringComparison.Ordinal);
            Assert.DoesNotContain(tokens.IdToken, message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task RefreshToken_AfterRevocation_IsRejected()
    {
        // US-12 ❌5: un refresh token de una sesión ya cerrada (revocado en /connect/revoke)
        // no puede canjearse por tokens nuevos.
        var clock = new MutableTimeProvider(Start);
        await using var host = await SessionHost.StartAsync(clock);
        using var client = host.CreateClient(allowAutoRedirect: false);
        await client.SignInWithPasskeyAsync(host.BaseUri);
        var tokens = await IssueTokensAsync(host, client);

        var revoke = await client.PostAsync(
            new Uri(host.BaseUri, "/connect/revoke"),
            Form(host, new Dictionary<string, string>
            {
                ["token"] = tokens.RefreshToken,
                ["token_type_hint"] = "refresh_token",
            }));
        var revokeBody = await revoke.Content.ReadAsStringAsync();
        Assert.True(revoke.StatusCode == HttpStatusCode.OK, revokeBody);

        var again = await RefreshAsync(host, client, tokens.RefreshToken);
        var body = await again.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Contains("invalid_grant", body, StringComparison.Ordinal);
        Assert.DoesNotContain(tokens.RefreshToken, body, StringComparison.Ordinal);
        Assert.DoesNotContain("access_token", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EndSession_UnregisteredPostLogoutRedirectUri_DoesNotRedirectThere()
    {
        // US-12 ❌6: /connect/endsession con un post_logout_redirect_uri que no está
        // registrado para la web no redirige a ese sitio (T-29).
        var clock = new MutableTimeProvider(Start);
        await using var host = await SessionHost.StartAsync(clock);
        using var client = host.CreateClient(allowAutoRedirect: false);
        await client.SignInWithPasskeyAsync(host.BaseUri);
        var tokens = await IssueTokensAsync(host, client);

        var evil = "https://evil.example/phish";
        var uri = new Uri(
            host.BaseUri,
            "/connect/endsession?id_token_hint=" + Uri.EscapeDataString(tokens.IdToken)
            + "&post_logout_redirect_uri=" + Uri.EscapeDataString(evil)
            + "&client_id=" + OpenIddictServerSetup.WebClientId);
        var response = await client.GetAsync(uri);
        var location = response.Headers.Location?.ToString() ?? "";
        Assert.DoesNotContain("evil.example", location, StringComparison.Ordinal);
        Assert.DoesNotContain(evil, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefreshToken_EightHoursAfterAuthTime_IsRejected()
    {
        // US-13 ❌3: la sesión de la web ya cumplió 8 horas desde auth_time. Renovar con el
        // refresh token no entrega otra sesión más larga. El token se rotó a la hora, así
        // que su propia vida de 8 horas todavía no venció: lo que frena es auth_time (RS-19).
        var clock = new MutableTimeProvider(Start);
        await using var host = await SessionHost.StartAsync(clock);
        using var client = host.CreateClient(allowAutoRedirect: false);
        await client.SignInWithPasskeyAsync(host.BaseUri);
        var tokens = await IssueTokensAsync(host, client);
        var authTime = Payload(tokens.AccessToken).GetProperty("auth_time").GetInt64();
        Assert.Equal(Start.ToUnixTimeSeconds(), authTime);

        clock.Advance(TimeSpan.FromHours(1));
        var rotated = await RefreshAsync(host, client, tokens.RefreshToken);
        var rotatedBody = await rotated.Content.ReadAsStringAsync();
        Assert.True(rotated.StatusCode == HttpStatusCode.OK, rotatedBody);
        var rotatedRefresh = JsonDocument.Parse(rotatedBody).RootElement.GetProperty("refresh_token").GetString();
        Assert.False(string.IsNullOrEmpty(rotatedRefresh));

        clock.Advance(TimeSpan.FromHours(7));
        var rejected = await RefreshAsync(host, client, rotatedRefresh!);
        var body = await rejected.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Contains("invalid_grant", body, StringComparison.Ordinal);
        Assert.DoesNotContain("access_token", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AccessToken_IncludesAuthTimeAmrAndAudience_AndDatabaseOmitsRefreshToken()
    {
        // Por verificar (T05): auth_time y amr llegan al access token solo con destino, y las
        // tablas no guardan el contenido del refresh token (pregunta 19, T-93).
        var clock = new MutableTimeProvider(Start);
        await using var host = await SessionHost.StartAsync(clock);
        using var client = host.CreateClient(allowAutoRedirect: false);
        await client.SignInWithPasskeyAsync(host.BaseUri);
        var tokens = await IssueTokensAsync(host, client);

        var access = Payload(tokens.AccessToken);
        Assert.Equal(Start.ToUnixTimeSeconds(), access.GetProperty("auth_time").GetInt64());
        // Un solo amr sale como string en el access token: el writer del JWT no lo envuelve.
        // En el ID token OpenIddict 7.10.0 lo fuerza a arreglo (POC 0001, comprobación 2).
        Assert.Equal("hwk", Amr(access));
        Assert.Equal(OpenIddictServerSetup.ApiAudience, Audience(access));
        Assert.Contains("cryptolab_api", access.GetProperty("scope").GetString(), StringComparison.Ordinal);
        Assert.Equal(60, access.GetProperty("exp").GetInt64() - access.GetProperty("iat").GetInt64());

        var id = Payload(tokens.IdToken);
        Assert.Equal(Start.ToUnixTimeSeconds(), id.GetProperty("auth_time").GetInt64());
        Assert.Equal(JsonValueKind.Array, id.GetProperty("amr").ValueKind);
        Assert.Equal("hwk", Amr(id));

        var stored = string.Concat(Directory.EnumerateFiles(Path.GetDirectoryName(host.DatabasePath)!)
            .Select(path => Encoding.Latin1.GetString(File.ReadAllBytes(path))));
        Assert.Contains("refresh_token", stored, StringComparison.Ordinal);
        Assert.DoesNotContain(tokens.RefreshToken, stored, StringComparison.Ordinal);
        Assert.DoesNotContain(tokens.AccessToken, stored, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Discovery_AdvertisesOnlyS256_AndPlainIsRejected()
    {
        // Por verificar (T05): quitar plain de los métodos PKCE. El discovery de 7.10.0 lo
        // anuncia hasta que se elimina de CodeChallengeMethods (POC 0001, S11, RS-58).
        var clock = new MutableTimeProvider(Start);
        await using var host = await SessionHost.StartAsync(clock);
        using var client = host.CreateClient(allowAutoRedirect: false);

        var discovery = await client.GetAsync(new Uri(host.BaseUri, "/.well-known/openid-configuration"));
        var document = JsonDocument.Parse(await discovery.Content.ReadAsStringAsync());
        var methods = document.RootElement.GetProperty("code_challenge_methods_supported")
            .EnumerateArray()
            .Select(item => item.GetString())
            .ToArray();
        Assert.Single(methods);
        Assert.Equal("S256", methods[0]);

        var plain = AuthorizeUri(host, "desafio-en-claro", prompt: null, maxAge: null, method: "plain");
        var response = await client.GetAsync(plain);
        var location = response.Headers.Location?.ToString() ?? "";
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("code=", location, StringComparison.Ordinal);
        Assert.True(
            location.Contains("error=", StringComparison.Ordinal) || body.Contains("error", StringComparison.Ordinal),
            location + body);
    }

    [Fact]
    public async Task EphemeralKeys_DoNotWriteCertificateFiles()
    {
        // Por verificar (T05): AddEphemeralSigningKey y AddEphemeralEncryptionKey generan la
        // clave con RSA.Create en memoria (OpenIddict.Server 7.10.0). No es el certificado
        // de desarrollo, que sí queda en el perfil del usuario.
        var roots = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "openiddict"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenIddict"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OpenIddict"),
        };
        var before = Snapshot(roots);
        var clock = new MutableTimeProvider(Start);
        await using var host = await SessionHost.StartAsync(clock);
        Assert.Equal(before, Snapshot(roots));

        var created = Directory.EnumerateFiles(Path.GetDirectoryName(host.DatabasePath)!, "*", SearchOption.AllDirectories)
            .Select(Path.GetFileName)
            .ToArray();
        Assert.DoesNotContain(created, name => name!.EndsWith(".pfx", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(created, name => name!.EndsWith(".key", StringComparison.OrdinalIgnoreCase));
    }

    private static string LoginReturnUrl(SessionHost host, HttpResponseMessage loginRedirect)
    {
        Assert.NotNull(loginRedirect.Headers.Location);
        var login = new Uri(host.BaseUri, loginRedirect.Headers.Location);
        return QueryHelpers.ParseQuery(login.Query)["ReturnUrl"].ToString();
    }

    private static string Mark(SessionHost host, HttpResponseMessage loginRedirect)
    {
        var returnUrl = LoginReturnUrl(host, loginRedirect);
        var queryIndex = returnUrl.IndexOf('?', StringComparison.Ordinal);
        var query = queryIndex < 0 ? "" : returnUrl[queryIndex..];
        return QueryHelpers.ParseQuery(query)[OpenIddictEndpoints.ReauthenticationMarkParameter].ToString();
    }

    private static Uri WithMark(Uri authorize, string mark) =>
        new(QueryHelpers.AddQueryString(
            authorize.AbsoluteUri,
            OpenIddictEndpoints.ReauthenticationMarkParameter,
            mark));

    private static async Task<IssuedTokens> ExchangeAsync(
        SessionHost host,
        SessionClient client,
        string code,
        string verifier)
    {
        var response = await client.PostAsync(
            new Uri(host.BaseUri, "/connect/token"),
            Form(host, new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = OpenIddictServerSetup.RedirectUri,
                ["code_verifier"] = verifier,
            }));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        var json = JsonDocument.Parse(body).RootElement;
        return new IssuedTokens(
            json.GetProperty("access_token").GetString()!,
            json.GetProperty("refresh_token").GetString()!,
            json.GetProperty("id_token").GetString()!);
    }

    private static void AssertShowsLogin(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        var location = response.Headers.Location?.ToString() ?? "";
        Assert.Contains("/Account/Login", location, StringComparison.Ordinal);
        Assert.DoesNotContain("code=", location, StringComparison.Ordinal);
    }

    private static Uri TamperMark(SessionHost host, HttpResponseMessage loginRedirect)
    {
        Assert.NotNull(loginRedirect.Headers.Location);
        var login = new Uri(host.BaseUri, loginRedirect.Headers.Location);
        var returnUrl = QueryHelpers.ParseQuery(login.Query)["ReturnUrl"].ToString();
        var queryIndex = returnUrl.IndexOf('?', StringComparison.Ordinal);
        var path = queryIndex < 0 ? returnUrl : returnUrl[..queryIndex];
        var pairs = QueryHelpers.ParseQuery(queryIndex < 0 ? "" : returnUrl[queryIndex..])
            .ToDictionary(pair => pair.Key, pair => pair.Value.ToString(), StringComparer.Ordinal);
        pairs[OpenIddictEndpoints.ReauthenticationMarkParameter] = "marca-alterada";
        return new Uri(host.BaseUri, path + QueryString.Create(pairs.Select(pair => new KeyValuePair<string, string?>(pair.Key, pair.Value))));
    }

    private static string SwapStepUpId(string returnUrl, string stepUpId)
    {
        var queryIndex = returnUrl.IndexOf('?', StringComparison.Ordinal);
        var path = queryIndex < 0 ? returnUrl : returnUrl[..queryIndex];
        var pairs = QueryHelpers.ParseQuery(queryIndex < 0 ? "" : returnUrl[queryIndex..])
            .ToDictionary(pair => pair.Key, pair => pair.Value.ToString(), StringComparer.Ordinal);
        pairs[StepUpBinding.ParameterName] = stepUpId;
        return path + QueryString.Create(pairs.Select(pair => new KeyValuePair<string, string?>(pair.Key, pair.Value)));
    }

    private static async Task<IssuedTokens> IssueTokensAsync(SessionHost host, SessionClient client)
    {
        var verifier = Pkce.Verifier();
        var authorize = await client.GetAsync(AuthorizeUri(host, Pkce.Challenge(verifier), prompt: null, maxAge: null));
        var location = authorize.Headers.Location?.ToString() ?? "";
        Assert.True(authorize.StatusCode == HttpStatusCode.Found, location);
        var code = QueryHelpers.ParseQuery(authorize.Headers.Location!.Query)["code"].ToString();
        Assert.False(string.IsNullOrEmpty(code));

        var response = await client.PostAsync(
            new Uri(host.BaseUri, "/connect/token"),
            Form(host, new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = OpenIddictServerSetup.RedirectUri,
                ["code_verifier"] = verifier,
            }));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        var json = JsonDocument.Parse(body).RootElement;
        return new IssuedTokens(
            json.GetProperty("access_token").GetString()!,
            json.GetProperty("refresh_token").GetString()!,
            json.GetProperty("id_token").GetString()!);
    }

    private static Task<HttpResponseMessage> RefreshAsync(SessionHost host, SessionClient client, string refreshToken) =>
        client.PostAsync(
            new Uri(host.BaseUri, "/connect/token"),
            Form(host, new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = refreshToken,
            }));

    private static FormUrlEncodedContent Form(SessionHost host, Dictionary<string, string> fields)
    {
        fields["client_id"] = OpenIddictServerSetup.WebClientId;
        fields["client_secret"] = host.WebClientSecret;
        return new FormUrlEncodedContent(fields);
    }

    private static Uri AuthorizeUri(
        SessionHost host,
        string challenge,
        string? prompt,
        string? maxAge,
        string method = "S256",
        string? stepUpId = null)
    {
        var query = new Dictionary<string, string?>
        {
            ["client_id"] = OpenIddictServerSetup.WebClientId,
            ["redirect_uri"] = OpenIddictServerSetup.RedirectUri,
            ["response_type"] = "code",
            ["scope"] = "openid offline_access cryptolab_api",
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = method,
            ["state"] = "estado",
        };
        if (prompt is not null)
        {
            query["prompt"] = prompt;
        }

        if (maxAge is not null)
        {
            query["max_age"] = maxAge;
        }

        if (stepUpId is not null)
        {
            query[StepUpBinding.ParameterName] = stepUpId;
        }

        return new Uri(QueryHelpers.AddQueryString(new Uri(host.BaseUri, "/connect/authorize").AbsoluteUri, query));
    }

    private static string Amr(JsonElement token)
    {
        var amr = token.GetProperty("amr");
        return amr.ValueKind == JsonValueKind.Array
            ? amr.EnumerateArray().Single().GetString()!
            : amr.GetString()!;
    }

    private static string Audience(JsonElement token)
    {
        var audience = token.GetProperty("aud");
        return audience.ValueKind == JsonValueKind.Array
            ? audience.EnumerateArray().Single().GetString()!
            : audience.GetString()!;
    }

    private static JsonElement Payload(string jwt)
    {
        var segment = jwt.Split('.')[1];
        var bytes = WebEncoders.Base64UrlDecode(segment);
        return JsonDocument.Parse(bytes).RootElement.Clone();
    }

    private static Dictionary<string, string[]> Snapshot(IEnumerable<string> roots)
    {
        var snapshot = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var root in roots)
        {
            snapshot[root] = Directory.Exists(root)
                ? Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray()
                : [];
        }

        return snapshot;
    }

    private sealed record IssuedTokens(string AccessToken, string RefreshToken, string IdToken);
}

internal static class Pkce
{
    public static string Verifier() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    public static string Challenge(string verifier) =>
        WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
}
