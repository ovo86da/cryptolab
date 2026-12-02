// Revocación de sesiones del servidor de identidad (T10, RS-22, RS-23).
using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CryptoLab.Identity;
using CryptoLab.Identity.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;

namespace CryptoLab.Tests.Identity;

public class SessionRevocationTests
{
    private const string Email = "ana@cryptolab.test";
    private const string Password = "Contraseña-de-prueba-1";
    private const string NextPassword = "Otra-contraseña-distinta-2";

    [Fact]
    public async Task DeletePasskey_OtherSession_IsRejectedOnTheNextRequest()
    {
        // US-04 ❌7: se eliminó una passkey. La otra sesión pide una página al servidor de
        // identidad enseguida, no 30 minutos después. Con el reloj quieto Identity no compara
        // el sello: hace falta que haya pasado algo de tiempo (SecurityStampValidator). Un
        // segundo alcanza; si el intervalo siguiera en 30 minutos, esta petición entraría.
        await using var pair = await Pair.OpenAsync();
        await pair.Lab.GrantReauthenticationAsync();
        var id = Base64Url.EncodeToString(pair.Authenticator.CredentialId);

        var deleted = await pair.Lab.DeleteAsync(id);
        Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        Assert.Empty(await pair.Lab.PasskeysAsync(Email));

        await pair.AssertOtherRejectedAndCurrentKeptAsync();
        await pair.AssertRefreshTokensRejectedAsync();
    }

    [Fact]
    public async Task AddPasskey_OtherSessionAndEveryRefreshToken_AreRejectedImmediately()
    {
        // US-14 ❌5, lado del servidor de identidad: ana agregó una passkey en un dispositivo.
        // La otra sesión se rechaza en la petición siguiente. Los refresh tokens de las dos
        // sesiones, también el de la actual, dejan de canjearse (RS-22: OpenIddict 7.10.0 no
        // tiene sid). La web no está en esta tarea: el invalid_grant es lo que la haría cerrar.
        await using var pair = await Pair.OpenAsync();
        using var second = VirtualAuthenticator.Create();

        Assert.True(await pair.Lab.AddPasskeyAsync(second, userVerified: true));
        Assert.Equal(2, (await pair.Lab.PasskeysAsync(Email)).Count);

        await pair.AssertOtherRejectedAndCurrentKeptAsync();
        await pair.AssertRefreshTokensRejectedAsync();
    }

    [Fact]
    public async Task ChangePassword_OtherSession_IsRejectedOnTheNextRequest()
    {
        // El mismo rechazo de US-14 ❌5 cuando la credencial que cambia es la contraseña (RS-22).
        // La sesión que la cambió sigue abierta.
        await using var pair = await Pair.OpenAsync(static async lab =>
        {
            using var scope = lab.Host.App.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByEmailAsync(Email);
            Assert.NotNull(user);
            var added = await users.AddPasswordAsync(user, Password);
            Assert.True(added.Succeeded, string.Join(' ', added.Errors.Select(error => error.Code)));
        });

        var changed = await pair.Lab.ChangePasswordAsync(Password, NextPassword);
        var body = await changed.Content.ReadAsStringAsync();
        Assert.True(changed.StatusCode == HttpStatusCode.Redirect, body);

        await pair.AssertOtherRejectedAndCurrentKeptAsync();
        await pair.AssertRefreshTokensRejectedAsync();
    }

    [Fact]
    public async Task GenerateRecoveryCodes_OtherSession_IsRejectedOnTheNextRequest()
    {
        // Regenerar los códigos es un evento de RS-22. Identity no rota el sello en ese
        // camino: sin UpdateSecurityStampAsync la otra sesión seguiría viva.
        await using var pair = await Pair.OpenAsync();

        var generated = await pair.Lab.GenerateRecoveryCodesAsync();
        var html = await generated.Content.ReadAsStringAsync();
        Assert.True(generated.StatusCode == HttpStatusCode.OK, html);
        Assert.Contains("recovery", html, StringComparison.OrdinalIgnoreCase);

        await pair.AssertOtherRejectedAndCurrentKeptAsync();
        await pair.AssertRefreshTokensRejectedAsync();
    }

    [Fact]
    public async Task CloseOtherSessions_KeepsTheCurrentAndRejectsTheOther()
    {
        // RF-22: el botón cierra las demás en el servidor de identidad y esta sigue.
        // Los refresh tokens de las dos dejan de servir (limitación de RS-22).
        await using var pair = await Pair.OpenAsync();

        var closed = await pair.Lab.CloseOtherSessionsAsync();
        var location = closed.Headers.Location?.OriginalString ?? "";
        Assert.Equal(HttpStatusCode.Redirect, closed.StatusCode);
        Assert.Contains("CloseOtherSessions", location, StringComparison.Ordinal);

        await pair.AssertOtherRejectedAndCurrentKeptAsync();
        await pair.AssertRefreshTokensRejectedAsync();
    }

    [Fact]
    public async Task ResetPassword_RejectsTheCurrentSessionToo()
    {
        // El restablecimiento cierra todas las sesiones, también la que envía el formulario,
        // y no renueva la cookie (RS-22). Los refresh tokens de las dos dejan de servir.
        await using var pair = await Pair.OpenAsync();
        string code;
        using (var scope = pair.Lab.Host.App.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByEmailAsync(Email);
            Assert.NotNull(user);
            code = await users.GeneratePasswordResetTokenAsync(user);
        }

        var encoded = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(code));
        var page = new Uri(pair.Lab.Host.BaseUri, "/Account/ResetPassword?code=" + Uri.EscapeDataString(encoded));
        var token = await pair.Lab.Client.AntiforgeryTokenAsync(page);
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "reset-password",
            ["__RequestVerificationToken"] = token,
            ["Input.Email"] = Email,
            ["Input.Password"] = Password,
            ["Input.ConfirmPassword"] = Password,
            ["Input.Code"] = code,
        });
        var reset = await pair.Lab.Client.PostAsync(page, body);
        var html = await reset.Content.ReadAsStringAsync();
        Assert.True(reset.StatusCode == HttpStatusCode.Redirect, html);
        Assert.Contains("ResetPasswordConfirmation", reset.Headers.Location?.OriginalString, StringComparison.Ordinal);

        pair.Lab.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False((await pair.Lab.SessionAsync()).Authenticated);
        Assert.False((await pair.ReadOtherAsync()).Authenticated);
        await pair.AssertRefreshTokensRejectedAsync();
    }

    private sealed class Pair : IAsyncDisposable
    {
        private Pair(
            PasskeyLab lab,
            SessionClient other,
            VirtualAuthenticator authenticator,
            string authTime,
            string currentRefresh,
            string otherRefresh)
        {
            Lab = lab;
            Other = other;
            Authenticator = authenticator;
            AuthTime = authTime;
            CurrentRefresh = currentRefresh;
            OtherRefresh = otherRefresh;
        }

        public PasskeyLab Lab { get; }

        public SessionClient Other { get; }

        public VirtualAuthenticator Authenticator { get; }

        public string AuthTime { get; }

        public string CurrentRefresh { get; }

        public string OtherRefresh { get; }

        public static async Task<Pair> OpenAsync(Func<PasskeyLab, Task>? afterUser = null)
        {
            var lab = await PasskeyLab.StartAsync();
            await lab.EnsureUserAsync(Email);
            if (afterUser is not null)
            {
                await afterUser(lab);
            }

            var authenticator = VirtualAuthenticator.Create();
            Assert.True(await lab.AddPasskeyAsync(authenticator, userVerified: true));
            var other = lab.CreateClient();
            await lab.SignInWithPasskeyAsync(other, authenticator, Email);
            Assert.True((await ReadAsync(other, lab.Host.BaseUri)).Authenticated);

            var currentTokens = await IssueAsync(lab.Host, lab.Client);
            var otherTokens = await IssueAsync(lab.Host, other);
            var authTime = (await lab.SessionAsync()).AuthTime;
            Assert.False(string.IsNullOrEmpty(authTime));
            return new Pair(lab, other, authenticator, authTime!, currentTokens, otherTokens);
        }

        public async Task AssertOtherRejectedAndCurrentKeptAsync()
        {
            Lab.Clock.Advance(TimeSpan.FromSeconds(1));
            var current = await Lab.SessionAsync();
            Assert.True(current.Authenticated);
            Assert.Equal(AuthTime, current.AuthTime);
            Assert.False((await ReadOtherAsync()).Authenticated);
        }

        public Task<SessionView> ReadOtherAsync() => ReadAsync(Other, Lab.Host.BaseUri);

        public async Task AssertRefreshTokensRejectedAsync()
        {
            await AssertRejectedAsync(Lab.Host, Lab.Client, CurrentRefresh);
            await AssertRejectedAsync(Lab.Host, Other, OtherRefresh);
        }

        public async ValueTask DisposeAsync()
        {
            Authenticator.Dispose();
            Other.Dispose();
            await Lab.DisposeAsync();
        }

        private static async Task<SessionView> ReadAsync(SessionClient client, Uri baseUri)
        {
            var response = await client.GetAsync(new Uri(baseUri, "/tests/session"));
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<SessionView>()
                ?? new SessionView(false, null, []);
        }

        private static async Task<string> IssueAsync(SessionHost host, SessionClient client)
        {
            var verifier = Pkce.Verifier();
            var authorize = await client.GetAsync(AuthorizeUri(host, Pkce.Challenge(verifier)));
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
            return JsonDocument.Parse(body).RootElement.GetProperty("refresh_token").GetString()!;
        }

        private static async Task AssertRejectedAsync(SessionHost host, SessionClient client, string refresh)
        {
            var response = await client.PostAsync(
                new Uri(host.BaseUri, "/connect/token"),
                Form(host, new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["refresh_token"] = refresh,
                }));
            var body = await response.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("invalid_grant", body, StringComparison.Ordinal);
            Assert.DoesNotContain(refresh, body, StringComparison.Ordinal);
            Assert.DoesNotContain("access_token", body, StringComparison.Ordinal);
        }

        private static FormUrlEncodedContent Form(SessionHost host, Dictionary<string, string> fields)
        {
            fields["client_id"] = OpenIddictServerSetup.WebClientId;
            fields["client_secret"] = host.WebClientSecret;
            return new FormUrlEncodedContent(fields);
        }

        private static Uri AuthorizeUri(SessionHost host, string challenge)
        {
            var query = new Dictionary<string, string?>
            {
                ["client_id"] = OpenIddictServerSetup.WebClientId,
                ["redirect_uri"] = OpenIddictServerSetup.RedirectUri,
                ["response_type"] = "code",
                ["scope"] = "openid offline_access cryptolab_api",
                ["code_challenge"] = challenge,
                ["code_challenge_method"] = "S256",
                ["state"] = "estado",
            };
            return new Uri(QueryHelpers.AddQueryString(new Uri(host.BaseUri, "/connect/authorize").AbsoluteUri, query));
        }
    }
}
