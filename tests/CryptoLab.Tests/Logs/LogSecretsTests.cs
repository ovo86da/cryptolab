// Prueba automática de secretos en los logs (RS-41, US-23 ❌4, T20). Recorre los flujos
// principales de cada componente con los niveles de log que trae su appsettings (los de
// la consola de la demostración) y falla si alguno de los secretos de prueba aparece en
// lo que se escribió. Es la evidencia de RS-39.
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CryptoLab.Api;
using CryptoLab.Api.Data;
using CryptoLab.Common;
using CryptoLab.Identity;
using CryptoLab.Tests.Api;
using CryptoLab.Tests.Hosting;
using CryptoLab.Tests.Identity;
using CryptoLab.Tests.Web;
using Microsoft.AspNetCore.WebUtilities;

namespace CryptoLab.Tests.Logs;

public class LogSecretsTests
{
    private const string AnaEmail = "ana@cryptolab.test";
    private const string AnaPassword = "Ana-Laboratorio-1";
    private const string DoraEmail = "dora@cryptolab.test";
    private const string DoraPassword = "Dora-Laboratorio-1";

    [Fact]
    public async Task IdentityFlows_WithShippedLogLevels_LogNoKnownSecret()
    {
        // US-23 ❌4. Quien lee la consola del servidor de identidad no puede sacar de ahí
        // nada que le sirva para entrar como ana o dora: contraseñas (también una
        // equivocada, que suele ser casi la buena), semilla TOTP guardada y en claro,
        // códigos TOTP y de recuperación, código de autorización, verificador PKCE,
        // tokens, secreto del cliente ni las claves de los .key. Recorre el inicio con
        // contraseña y TOTP, el rechazo del código repetido, el usuario desconocido, el
        // código de recuperación, la activación del TOTP de dora, la reautenticación y el
        // canje, la renovación y la revocación de tokens.
        var logs = new CollectingLoggerProvider();
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        await using var host = await LockoutHost.StartAsync(clock, logs: logs);
        var secrets = new KnownSecrets();
        foreach (var keyFile in host.KeyFiles)
        {
            secrets.Add("contenido de un .key", keyFile);
        }

        secrets.Add("contraseña de ana", AnaPassword);
        secrets.Add("contraseña de dora", DoraPassword);
        var recoveryCode = await host.CreateUserWithRecoveryCodeAsync(AnaEmail, AnaPassword);
        secrets.Add("código de recuperación de ana", recoveryCode);
        secrets.Add("semilla TOTP de ana", await host.AuthenticatorKeyAsync(AnaEmail));
        secrets.Add("semilla TOTP de ana, cifrada en la base", await host.AuthenticatorTokenAsync(AnaEmail));
        secrets.Add("códigos de recuperación de ana, guardados", await host.RecoveryCodeTokenAsync(AnaEmail));

        // Contraseña equivocada y usuario desconocido: los dos quedan en el log (RS-38),
        // sin el texto que se escribió.
        const string wrongPassword = "Ana-Laboratorio-2";
        secrets.Add("contraseña equivocada", wrongPassword);
        using (var attacker = host.CreateClient())
        {
            Assert.Equal(HttpStatusCode.OK, (await attacker.PostLoginAsync(host.BaseUri, AnaEmail, wrongPassword)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await attacker.PostLoginAsync(host.BaseUri, "nadie@cryptolab.test", wrongPassword)).StatusCode);
        }

        // Inicio con contraseña y TOTP; el mismo código en otra sesión se rechaza (RS-06).
        using var ana = host.CreateClient();
        Assert.Equal(HttpStatusCode.Redirect, (await ana.PostLoginAsync(host.BaseUri, AnaEmail, AnaPassword)).StatusCode);
        var signInCode = await host.CurrentTotpAsync(AnaEmail);
        secrets.AddCode("código TOTP del inicio", signInCode);
        Assert.Equal(HttpStatusCode.Redirect, (await ana.PostTotpAsync(host.BaseUri, signInCode)).StatusCode);
        using (var replay = host.CreateClient())
        {
            Assert.Equal(HttpStatusCode.Redirect, (await replay.PostLoginAsync(host.BaseUri, AnaEmail, AnaPassword)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await replay.PostTotpAsync(host.BaseUri, signInCode)).StatusCode);
        }

        // Inicio con código de recuperación, en otra sesión.
        using (var recovery = host.CreateClient())
        {
            Assert.Equal(HttpStatusCode.Redirect, (await recovery.PostLoginAsync(host.BaseUri, AnaEmail, AnaPassword)).StatusCode);
            Assert.Equal(HttpStatusCode.Redirect, (await recovery.PostRecoveryCodeAsync(host.BaseUri, recoveryCode)).StatusCode);
        }

        // Reautenticación con contraseña y un código nuevo (RS-14).
        clock.Advance(TimeSpan.FromSeconds(30));
        var reauthCode = await host.CurrentTotpAsync(AnaEmail);
        secrets.AddCode("código TOTP de la reautenticación", reauthCode);
        Assert.Equal(HttpStatusCode.Redirect, (await PostReauthenticationAsync(ana, host.BaseUri, AnaPassword, reauthCode)).StatusCode);

        // Canje del código con PKCE, renovación y revocación, como lo hace la web.
        var tokens = await IssueTokensAsync(host, ana, secrets);
        var refreshed = await TokenRequestAsync(host, ana, new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = tokens.RefreshToken,
        });
        secrets.AddTokens("renovación", refreshed);
        var revoked = await ana.PostAsync(new Uri(host.BaseUri, "/connect/revoke"), ClientForm(host, new Dictionary<string, string>
        {
            ["token"] = refreshed.RefreshToken,
            ["token_type_hint"] = "refresh_token",
        }));
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);

        // dora entra solo con contraseña y activa el TOTP (RF-12): la semilla y los códigos
        // de recuperación se muestran en la página, nunca en el log.
        await host.CreateUserAsync(DoraEmail, DoraPassword, twoFactor: false);
        using var dora = host.CreateClient();
        Assert.Equal(HttpStatusCode.Redirect, (await dora.PostLoginAsync(host.BaseUri, DoraEmail, DoraPassword)).StatusCode);
        var activation = new Uri(host.BaseUri, "/Account/ActivateTotp");
        var token = await dora.AntiforgeryTokenAsync(activation);
        secrets.Add("semilla TOTP de dora", await host.AuthenticatorKeyAsync(DoraEmail));
        var activationCode = await host.CurrentTotpAsync(DoraEmail);
        secrets.AddCode("código TOTP de la activación", activationCode);
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "activate-totp",
            ["__RequestVerificationToken"] = token,
            ["Input.Code"] = activationCode,
        });
        var activated = await dora.PostAsync(activation, body);
        var html = await activated.Content.ReadAsStringAsync();
        Assert.True(activated.StatusCode == HttpStatusCode.OK, html);
        var shown = Regex.Matches(html, "class=\"recovery-code\"[^>]*>([^<]+)<", RegexOptions.CultureInvariant);
        Assert.NotEmpty(shown);
        foreach (Match code in shown)
        {
            secrets.Add("código de recuperación de dora", code.Groups[1].Value.Trim());
        }

        secrets.AssertAbsentFrom(logs);
    }

    [Fact]
    public async Task ApiFlows_WithShippedLogLevels_LogNoKnownSecret()
    {
        // US-23 ❌4. La consola de la API no copia el access token (de quien sea, también
        // el de la reautenticación) ni la descripción, que la escribe quien transfiere y
        // puede ser una contraseña (RS-39). Recorre las cuentas, el historial, la consulta
        // del titular, una transferencia aceptada, el step-up y su repetición, una
        // repetición idempotente y los rechazos (cuenta ajena, límite).
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        await using var fixture = await ApiFixture.StartAsync(clock: clock);
        var source = fixture.AddAccount(LabPeople.Ana.Subject, Account.Checking, 1_500_000, LabPeople.Ana.HolderName);
        var bruno = fixture.AddAccount(LabPeople.Bruno.Subject, Account.Checking, 80_000, LabPeople.Bruno.HolderName);
        var secrets = new KnownSecrets();
        var accessToken = fixture.Token(LabPeople.Ana.Subject, ApiAuthentication.AccessTokenType);
        secrets.Add("access token de ana", accessToken);
        secrets.Add("firma del access token de ana", accessToken[(accessToken.LastIndexOf('.') + 1)..]);
        using var ana = Bearer(fixture, accessToken);

        Assert.Equal(HttpStatusCode.OK, (await ana.GetAsync("/v1/accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ana.GetAsync($"/v1/accounts/{source.Id:D}/movements")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync($"/v1/accounts/{bruno.Id:D}/movements")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ana.GetAsync($"/v1/recipients/{bruno.Number}")).StatusCode);

        const string description = "Ana-Laboratorio-1";
        secrets.Add("descripción con la contraseña de ana", description);
        var key = Guid.NewGuid();
        var accepted = await PostTransferAsync(ana, source.Id, bruno.Number, 5_000, key, description);
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
        var replayed = await PostTransferAsync(ana, source.Id, bruno.Number, 5_000, key, description);
        Assert.Equal("true", replayed.Headers.GetValues("Idempotent-Replayed").Single());

        Assert.Equal(HttpStatusCode.NotFound, (await PostTransferAsync(ana, bruno.Id, source.Number, 5_000, Guid.NewGuid(), description)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await PostTransferAsync(ana, source.Id, bruno.Number, 600_000, Guid.NewGuid(), description)).StatusCode);

        // Step-up: el 401 trae el id del desafío y el token nuevo lo repite (T18b).
        var stepUpKey = Guid.NewGuid();
        var challenged = await PostTransferAsync(ana, source.Id, bruno.Number, 200_000, stepUpKey, description);
        Assert.Equal(HttpStatusCode.Unauthorized, challenged.StatusCode);
        Assert.True(StepUpBinding.TryReadChallengeId(challenged.Headers.WwwAuthenticate.ToString(), out var challengeId));
        // auth_time posterior al desafío y no en el futuro: se adelanta el reloj de la API.
        clock.Advance(TimeSpan.FromSeconds(1));
        var stepUpToken = fixture.Token(
            LabPeople.Ana.Subject,
            ApiAuthentication.AccessTokenType,
            clock.GetUtcNow().ToUnixTimeSeconds(),
            challengeId);
        secrets.Add("access token de la reautenticación", stepUpToken);
        using var reauthenticated = Bearer(fixture, stepUpToken);
        var stepUp = await PostTransferAsync(reauthenticated, source.Id, bruno.Number, 200_000, stepUpKey, description);
        Assert.Equal(HttpStatusCode.Created, stepUp.StatusCode);

        // Un token inválido también llega a la consola como rechazo, no como texto.
        var forged = fixture.InvalidToken("other-signing-key", LabPeople.Ana.Subject);
        secrets.Add("token falsificado", forged);
        using var attacker = Bearer(fixture, forged);
        Assert.Equal(HttpStatusCode.Unauthorized, (await attacker.GetAsync("/v1/accounts")).StatusCode);

        secrets.AssertAbsentFrom(fixture.Logs);
    }

    [Fact]
    public async Task WebFlows_WithShippedLogLevels_LogNoKnownSecret()
    {
        // US-23 ❌4. La consola de la web (BFF) no copia los tokens que guarda en el
        // servidor, el código de autorización del callback, el secreto del cliente ni la
        // cookie de sesión. Recorre la sesión, el callback con el código, la renovación
        // y el cierre de sesión con la revocación.
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        await using var authority = await FakeAuthority.StartAsync();
        authority.CodeSubject = "ana";
        authority.RevokeStatus = StatusCodes.Status200OK;
        await using var host = await WebLab.StartAsync(clock, authority);
        host.UseTestCallback();
        var secrets = new KnownSecrets();
        secrets.Add("secreto del cliente", host.ClientSecret);
        foreach (var token in new[] { "access-ana", "refresh-ana", "id-ana" })
        {
            secrets.Add("token de la sesión", token);
        }

        using var client = host.CreateClient();
        await client.EstablishAsync(host, expiresInSeconds: 3600);
        foreach (var cookie in client.CopyCookies().Values)
        {
            secrets.Add("cookie de la web", cookie);
        }

        var challenge = await client.GetAsync(new Uri(host.BaseUri, "/login"));
        var authorize = challenge.Headers.Location ?? throw new InvalidOperationException("No redirigió al servidor de identidad.");
        var back = await client.GetAsync(authorize);
        var callback = back.Headers.Location ?? throw new InvalidOperationException("El código no volvió a la web.");
        secrets.Add("código de autorización", QueryHelpers.ParseQuery(callback.Query)["code"].ToString());
        var accepted = await client.GetAsync(callback);
        Assert.Equal(HttpStatusCode.Redirect, accepted.StatusCode);
        secrets.Add("access token del callback", authority.LastIssuedAccessToken!);
        secrets.Add("refresh token del callback", authority.LastIssuedRefreshToken!);

        // Renovación: el access token del callback dura 60 s y el margen de la demostración es de 15 s.
        clock.Advance(TimeSpan.FromSeconds(50));
        var refreshed = await client.ReadMeAsync(host);
        Assert.True(refreshed.Authenticated);
        Assert.Equal(1, authority.RefreshCalls);
        secrets.Add("access token renovado", "access-refrescado");
        secrets.Add("refresh token renovado", "refresh-refrescado");

        var antiforgery = await client.AntiforgeryTokenAsync(new Uri(host.BaseUri, "/"));
        var logout = await client.PostAsync(
            new Uri(host.BaseUri, "/logout"),
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = antiforgery }));
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.Equal("refresh-refrescado", authority.LastRevokedToken);

        secrets.AssertAbsentFrom(host.Logs);
    }

    private static HttpClient Bearer(ApiFixture fixture, string token)
    {
        var client = fixture.ClientWithoutToken();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<HttpResponseMessage> PostTransferAsync(
        HttpClient client,
        Guid sourceId,
        string destinationNumber,
        long amountCents,
        Guid key,
        string description)
    {
        var json = JsonSerializer.Serialize(new
        {
            sourceAccountId = sourceId,
            destinationAccountNumber = destinationNumber,
            amountCents,
            description,
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/transfers")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", key.ToString("D"));
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> PostReauthenticationAsync(
        SessionClient client,
        Uri baseUri,
        string password,
        string totp)
    {
        var page = new Uri(baseUri, "/Account/Manage/Reauthenticate?returnUrl=" + Uri.EscapeDataString("/Account/Manage/Passkeys"));
        var token = await client.AntiforgeryTokenAsync(page);
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "reauth-factors",
            ["__RequestVerificationToken"] = token,
            ["ReturnUrl"] = "/Account/Manage/Passkeys",
            ["Input.Password"] = password,
            ["Input.Totp"] = totp,
            ["Input.RecoveryCode"] = "",
        });
        return await client.PostAsync(page, body);
    }

    private static async Task<IssuedTokens> IssueTokensAsync(LockoutHost host, SessionClient client, KnownSecrets secrets)
    {
        var verifier = Pkce.Verifier();
        secrets.Add("verificador PKCE", verifier);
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
        var authorize = await client.GetAsync(new Uri(QueryHelpers.AddQueryString(
            new Uri(host.BaseUri, "/connect/authorize").AbsoluteUri,
            query)));
        Assert.True(authorize.StatusCode == HttpStatusCode.Found, authorize.Headers.Location?.ToString());
        var code = QueryHelpers.ParseQuery(authorize.Headers.Location!.Query)["code"].ToString();
        Assert.False(string.IsNullOrEmpty(code));
        secrets.Add("código de autorización", code);

        var tokens = await TokenRequestAsync(host, client, new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = OpenIddictServerSetup.RedirectUri,
            ["code_verifier"] = verifier,
        });
        secrets.AddTokens("canje del código", tokens);
        return tokens;
    }

    private static async Task<IssuedTokens> TokenRequestAsync(LockoutHost host, SessionClient client, Dictionary<string, string> fields)
    {
        var response = await client.PostAsync(new Uri(host.BaseUri, "/connect/token"), ClientForm(host, fields));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        var json = JsonDocument.Parse(body).RootElement;
        return new IssuedTokens(
            json.GetProperty("access_token").GetString()!,
            json.GetProperty("refresh_token").GetString()!,
            json.GetProperty("id_token").GetString()!);
    }

    private static FormUrlEncodedContent ClientForm(LockoutHost host, Dictionary<string, string> fields)
    {
        fields["client_id"] = OpenIddictServerSetup.WebClientId;
        fields["client_secret"] = host.WebClientSecret;
        return new FormUrlEncodedContent(fields);
    }

    private sealed record IssuedTokens(string AccessToken, string RefreshToken, string IdToken);

    /// <summary>Secretos de prueba que el log no puede contener, con un nombre para el fallo.</summary>
    private sealed class KnownSecrets
    {
        private readonly List<(string Label, string Value, bool Numeric)> _items = [];

        public void Add(string label, string value)
        {
            Assert.False(string.IsNullOrWhiteSpace(value), label);
            _items.Add((label, value, false));
        }

        /// <summary>
        /// Un código TOTP son seis cifras: se busca como número entero, no dentro de otro
        /// (un id de correlación o un puerto pueden contener esas seis cifras seguidas).
        /// </summary>
        public void AddCode(string label, string code)
        {
            Assert.Matches("^[0-9]{6}$", code);
            _items.Add((label, code, true));
        }

        public void AddTokens(string label, IssuedTokens tokens)
        {
            Add("access token del " + label, tokens.AccessToken);
            Add("refresh token del " + label, tokens.RefreshToken);
            Add("ID token del " + label, tokens.IdToken);
            // La firma sola ya es el secreto: sin ella, el resto del JWT se puede leer.
            Add("firma del access token del " + label, tokens.AccessToken[(tokens.AccessToken.LastIndexOf('.') + 1)..]);
        }

        /// <summary>
        /// Falla con el nombre del secreto, no con su valor: el informe de la prueba
        /// tampoco debe repetirlo.
        /// </summary>
        /// <param name="logs">Todo lo que el host escribió en el log.</param>
        public void AssertAbsentFrom(CollectingLoggerProvider logs)
        {
            var messages = logs.Messages.ToList();
            // Un log vacío pasaría solo: la prueba exige que el host haya escrito.
            Assert.Contains(messages, message => message.Contains("Now listening on", StringComparison.Ordinal));

            var found = new List<string>();
            foreach (var (label, value, numeric) in _items)
            {
                var pattern = numeric
                    ? new Regex("(?<![0-9])" + value + "(?![0-9])", RegexOptions.CultureInvariant)
                    : null;
                var leaked = messages.Count(message => pattern is null
                    ? message.Contains(value, StringComparison.Ordinal)
                    : pattern.IsMatch(message));
                if (leaked > 0)
                {
                    found.Add($"{label} ({leaked} líneas)");
                }
            }

            Assert.True(found.Count == 0, "Secretos en el log: " + string.Join("; ", found));
        }
    }
}
