// Páginas de la plantilla de Identity después de la revisión de seguridad (S01): la semilla
// no se vuelve a mostrar, regenerar los códigos y cambiar la contraseña piden reautenticación,
// y las páginas que ningún requisito pide ya no existen. Vienen de las reproducciones R1, R2,
// R3 y R5 de security-review.md (H-01, H-02, H-03, H-06 y H-08).
// S04 agrega R6 y R7 (la reautenticación queda ligada a la sesión y a la acción, H-18,
// US-05 ❌10 y ❌11), el CSRF de estos formularios (H-20, US-05 ❌12) y la contraseña
// nueva débil (H-21, US-08 ❌2).
using System.Net;
using System.Text.RegularExpressions;
using CryptoLab.Identity.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CryptoLab.Tests.Identity;

public class TemplatePagesTests
{
    private const string Email = "ana@cryptolab.test";
    private const string Password = "Contraseña-de-prueba-1";
    private const string NextPassword = "Otra-contraseña-distinta-2";
    private static readonly DateTimeOffset Start = new(2026, 11, 30, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task EnableAuthenticator_WithActiveTotp_DoesNotShowTheSeed()
    {
        // R1, H-01, US-24 ❌7: alguien con la sesión robada de ana (phishing con proxy) abre la
        // página de la app autenticadora para copiar la semilla y generar códigos cuando quiera.
        // Con el TOTP activo ninguna página la devuelve: ni en texto ni en el QR (RS-08).
        await using var signed = await SignedInAnaAsync();

        var page = await signed.Client.GetAsync(new Uri(signed.Host.BaseUri, "/Account/Manage/EnableAuthenticator"));
        var html = await page.Content.ReadAsStringAsync();

        Assert.False(page.IsSuccessStatusCode, $"La página respondió {(int)page.StatusCode}.");
        Assert.DoesNotContain(await signed.SeedAsync(), Compact(html), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DownloadPersonalData_DoesNotExportTheSeed()
    {
        // R5, H-01: con la misma sesión robada se pide el export de datos personales de la
        // plantilla, que agregaba "Authenticator Key". El endpoint ya no existe y la respuesta
        // no lleva la semilla (RS-08).
        await using var signed = await SignedInAnaAsync();
        var token = await signed.Client.AntiforgeryTokenAsync(
            new Uri(signed.Host.BaseUri, "/Account/Manage/CloseOtherSessions"));

        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
        });
        var response = await signed.Client.PostAsync(
            new Uri(signed.Host.BaseUri, "/Account/Manage/DownloadPersonalData"),
            body);
        var content = await response.Content.ReadAsStringAsync();

        Assert.False(response.IsSuccessStatusCode, $"El export respondió {(int)response.StatusCode}.");
        Assert.DoesNotContain(await signed.SeedAsync(), Compact(content), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GenerateRecoveryCodes_WithoutReauthentication_IsRejected()
    {
        // R2, H-02, RS-14: con la sesión de ana recién iniciada (el inicio no cuenta) se envía
        // el formulario de regenerar los códigos. Si pasara, el atacante tendría 10 códigos
        // para entrar sin TOTP. Se manda a reautenticarse, no aparece ningún código y los
        // códigos guardados no cambian.
        await using var signed = await SignedInAnaAsync(withRecoveryCodes: true);
        var before = await signed.Host.RecoveryCodeTokenAsync(Email);

        var response = await signed.PostGenerateRecoveryCodesAsync();
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Manage/Reauthenticate", response.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.Equal(0, RecoveryCodesShown(html));
        Assert.Equal(before, await signed.Host.RecoveryCodeTokenAsync(Email));
    }

    [Fact]
    public async Task GenerateRecoveryCodes_AfterReauthentication_WorksOnlyOnce()
    {
        // RF-14 y RS-14: con una reautenticación de ahora ana regenera sus 10 códigos. La
        // reautenticación sirve para una sola acción: quien repita el POST con la misma
        // sesión vuelve a la reautenticación y no recibe otros códigos.
        await using var signed = await SignedInAnaAsync(withRecoveryCodes: true);
        await signed.ReauthenticateAsync("/Account/Manage/GenerateRecoveryCodes");

        var first = await signed.PostGenerateRecoveryCodesAsync();
        var firstHtml = await first.Content.ReadAsStringAsync();
        Assert.True(first.StatusCode == HttpStatusCode.OK, firstHtml);
        Assert.Equal(10, RecoveryCodesShown(firstHtml));
        var afterFirst = await signed.Host.RecoveryCodeTokenAsync(Email);

        var second = await signed.PostGenerateRecoveryCodesAsync();
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        Assert.Contains("/Account/Manage/Reauthenticate", second.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.Equal(afterFirst, await signed.Host.RecoveryCodeTokenAsync(Email));
    }

    [Fact]
    public async Task ChangePassword_WithoutReauthentication_IsRejected()
    {
        // R3, H-03, RS-14: el proxy capturó la contraseña de ana y robó su sesión. Con la
        // contraseña actual correcta intenta cambiarla sin un segundo factor. Se manda a
        // reautenticarse y la contraseña no cambia.
        await using var signed = await SignedInAnaAsync();

        var response = await signed.PostChangePasswordAsync(Password, NextPassword);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Manage/Reauthenticate", response.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.True(await signed.PasswordWorksAsync(Password));
        Assert.False(await signed.PasswordWorksAsync(NextPassword));
    }

    [Fact]
    public async Task ChangePassword_WrongCurrentPassword_CountsTowardLockout()
    {
        // R3, H-03, RS-04: desde la página de cambio se prueban contraseñas actuales al azar.
        // Antes ningún fallo contaba y se podía adivinar sin límite. Ahora cada fallo pasa por
        // AccessFailedAsync: a los 5 la cuenta queda bloqueada, y durante el bloqueo tampoco
        // se acepta la contraseña correcta.
        await using var signed = await SignedInAnaAsync();
        await signed.ReauthenticateAsync("/Account/Manage/ChangePassword");

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await signed.PostChangePasswordAsync($"intento-{attempt}", NextPassword);
        }

        var user = await signed.Host.ReloadAsync(Email);
        Assert.NotNull(user.LockoutEnd);
        Assert.True(user.LockoutEnd > signed.Clock.GetUtcNow(), $"LockoutEnd = {user.LockoutEnd}");

        var duringLockout = await signed.PostChangePasswordAsync(Password, NextPassword);
        Assert.Equal(HttpStatusCode.Redirect, duringLockout.StatusCode);
        Assert.Contains("/Account/Lockout", duringLockout.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.False(await signed.PasswordWorksAsync(NextPassword));
    }

    [Fact]
    public async Task ChangePassword_AfterReauthentication_ChangesIt()
    {
        // RF-17: con la reautenticación de ahora y la contraseña actual correcta, el cambio
        // pasa. La reautenticación se consume con el cambio (RS-14).
        await using var signed = await SignedInAnaAsync();
        await signed.ReauthenticateAsync("/Account/Manage/ChangePassword");

        var response = await signed.PostChangePasswordAsync(Password, NextPassword);
        var html = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.Redirect, html);
        Assert.Contains("/Account/Manage/ChangePassword", response.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.True(await signed.PasswordWorksAsync(NextPassword));

        var again = await signed.PostChangePasswordAsync(NextPassword, Password);
        Assert.Contains("/Account/Manage/Reauthenticate", again.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.True(await signed.PasswordWorksAsync(NextPassword));
    }

    [Fact]
    public async Task GenerateRecoveryCodes_WithPasskeyGrantInSameSession_IsRejected()
    {
        // R7, US-05 ❌10, H-18: ana se reautentica para agregar una passkey. Con esa misma
        // sesión (un phishing con proxy que la acompaña, o un script en la página) se envía
        // el formulario de regenerar los códigos. La reautenticación es de otra acción: se
        // manda a reautenticarse, no aparece ningún código, los guardados no cambian y la
        // reautenticación sigue sin usar para agregar la passkey (RS-14).
        await using var signed = await SignedInAnaAsync(withRecoveryCodes: true);
        await signed.ReauthenticateAsync("/Account/Manage/Passkeys");
        var before = await signed.Host.RecoveryCodeTokenAsync(Email);

        var response = await signed.PostGenerateRecoveryCodesAsync();
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Manage/Reauthenticate", response.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.Equal(0, RecoveryCodesShown(html));
        Assert.Equal(before, await signed.Host.RecoveryCodeTokenAsync(Email));
        Assert.Equal(1, await signed.UnusedGrantsAsync());
        Assert.Equal(HttpStatusCode.OK, (await signed.PostPasskeyCreationOptionsAsync()).StatusCode);
    }

    [Fact]
    public async Task ChangePassword_WithPasskeyGrantInSameSession_IsRejected()
    {
        // US-05 ❌10, H-18: la misma reautenticación para agregar una passkey se intenta
        // gastar en cambiar la contraseña, con la contraseña actual correcta. Se manda a
        // reautenticarse, la contraseña no cambia y la reautenticación sigue sin usar.
        await using var signed = await SignedInAnaAsync();
        await signed.ReauthenticateAsync("/Account/Manage/Passkeys");

        var response = await signed.PostChangePasswordAsync(Password, NextPassword);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Manage/Reauthenticate", response.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.True(await signed.PasswordWorksAsync(Password));
        Assert.Equal(1, await signed.UnusedGrantsAsync());
    }

    [Fact]
    public async Task GenerateRecoveryCodes_WithPasskeyGrantFromAnotherSession_IsRejected()
    {
        // R6, US-05 ❌11, H-18: el atacante abrió antes otra sesión de ana (por ejemplo, con
        // la contraseña y un TOTP capturados por un proxy). ana se reautentica en su sesión
        // para agregar una passkey, y el atacante, desde la suya, regenera los códigos. Se
        // rechaza: no recibe códigos y los guardados no cambian.
        await using var signed = await SignedInAnaAsync(withRecoveryCodes: true);
        using var attacker = await signed.OtherSessionAsync();
        await signed.ReauthenticateAsync("/Account/Manage/Passkeys");
        var before = await signed.Host.RecoveryCodeTokenAsync(Email);

        var stolen = await signed.PostGenerateRecoveryCodesAsync(attacker);
        var html = await stolen.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Redirect, stolen.StatusCode);
        Assert.Contains("/Account/Manage/Reauthenticate", stolen.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.Equal(0, RecoveryCodesShown(html));
        Assert.Equal(before, await signed.Host.RecoveryCodeTokenAsync(Email));
        Assert.Equal(1, await signed.UnusedGrantsAsync());
    }

    [Fact]
    public async Task GenerateRecoveryCodes_WithGrantForTheSameActionFromAnotherSession_IsRejected()
    {
        // US-05 ❌11, H-18: la otra sesión del atacante espera a que ana se reautentique
        // justo para regenerar sus códigos y envía el formulario antes que ella. Aunque la
        // acción coincide, la reautenticación es de la sesión de ana: el atacante no recibe
        // códigos y ana todavía puede usarla en su sesión.
        await using var signed = await SignedInAnaAsync(withRecoveryCodes: true);
        using var attacker = await signed.OtherSessionAsync();
        await signed.ReauthenticateAsync("/Account/Manage/GenerateRecoveryCodes");
        var before = await signed.Host.RecoveryCodeTokenAsync(Email);

        var stolen = await signed.PostGenerateRecoveryCodesAsync(attacker);
        var stolenHtml = await stolen.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Redirect, stolen.StatusCode);
        Assert.Equal(0, RecoveryCodesShown(stolenHtml));
        Assert.Equal(before, await signed.Host.RecoveryCodeTokenAsync(Email));

        var own = await signed.PostGenerateRecoveryCodesAsync();
        Assert.Equal(10, RecoveryCodesShown(await own.Content.ReadAsStringAsync()));
    }

    [Theory]
    [InlineData("corta-de-11", "al menos 12 caracteres")]
    [InlineData("Password1234", "de las más usadas")]
    public async Task ChangePassword_WeakNewPassword_IsRejectedWithTheReason(string weak, string reason)
    {
        // US-08 ❌2, H-21: la página de cambiar la contraseña aceptaba los 6 caracteres de
        // Identity. Con la reautenticación vigente y la contraseña actual correcta, una nueva
        // de menos de 12 o de la lista local se rechaza con un mensaje que dice por qué; la
        // contraseña no cambia y la reautenticación sigue para corregirla (RS-01, RS-14).
        await using var signed = await SignedInAnaAsync();
        await signed.ReauthenticateAsync("/Account/Manage/ChangePassword");

        var response = await signed.PostChangePasswordAsync(Password, weak);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(reason, html, StringComparison.Ordinal);
        Assert.True(await signed.PasswordWorksAsync(Password));
        Assert.False(await signed.PasswordWorksAsync(weak));
        Assert.Equal(1, await signed.UnusedGrantsAsync());
    }

    [Fact]
    public async Task ChangePassword_WithoutAntiforgeryToken_IsRejectedAndChangesNothing()
    {
        // US-05 ❌12, H-20, RS-53: una página en otro puerto de localhost (same-site, así que
        // SameSite no la frena) envía el formulario de cambiar la contraseña con la cookie de
        // ana y con una reautenticación vigente de ana para esa acción, pero sin el token
        // antiforgery, que no puede leer. Se rechaza, la contraseña no cambia y la
        // reautenticación sigue sin usar.
        await using var signed = await SignedInAnaAsync();
        await signed.ReauthenticateAsync("/Account/Manage/ChangePassword");

        var response = await signed.PostCrossSiteAsync("/Account/Manage/ChangePassword", new()
        {
            ["_handler"] = "change-password",
            ["Input.OldPassword"] = Password,
            ["Input.NewPassword"] = NextPassword,
            ["Input.ConfirmPassword"] = NextPassword,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(await signed.PasswordWorksAsync(Password));
        Assert.False(await signed.PasswordWorksAsync(NextPassword));
        Assert.Equal(1, await signed.UnusedGrantsAsync());
    }

    [Fact]
    public async Task GenerateRecoveryCodes_WithoutAntiforgeryToken_IsRejectedAndChangesNothing()
    {
        // US-05 ❌12, H-20, RS-53: la página de otro puerto envía el formulario de regenerar los
        // códigos sin el token, con la cookie de ana y una reautenticación vigente. Se rechaza,
        // no aparece ningún código y los guardados no cambian.
        await using var signed = await SignedInAnaAsync(withRecoveryCodes: true);
        await signed.ReauthenticateAsync("/Account/Manage/GenerateRecoveryCodes");
        var before = await signed.Host.RecoveryCodeTokenAsync(Email);

        var response = await signed.PostCrossSiteAsync("/Account/Manage/GenerateRecoveryCodes", new()
        {
            ["_handler"] = "generate-recovery-codes",
        });
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, RecoveryCodesShown(html));
        Assert.Equal(before, await signed.Host.RecoveryCodeTokenAsync(Email));
        Assert.Equal(1, await signed.UnusedGrantsAsync());
    }

    [Fact]
    public async Task CloseOtherSessions_WithoutAntiforgeryToken_IsRejectedAndChangesNothing()
    {
        // US-05 ❌12, H-20, RS-53: la página de otro puerto envía "cerrar las demás sesiones"
        // sin el token. Si pasara, cerraría la sesión del otro dispositivo de ana y revocaría
        // sus refresh tokens. Se rechaza, el sello no cambia y la otra sesión sigue abierta.
        await using var signed = await SignedInAnaAsync();
        using var other = await signed.OtherSessionAsync();
        var stamp = (await signed.Host.ReloadAsync(Email)).SecurityStamp;

        var response = await signed.PostCrossSiteAsync("/Account/Manage/CloseOtherSessions", new()
        {
            ["_handler"] = "close-others",
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(stamp, (await signed.Host.ReloadAsync(Email)).SecurityStamp);
        signed.Clock.Advance(TimeSpan.FromSeconds(1));
        var stillOpen = await other.GetAsync(new Uri(signed.Host.BaseUri, "/Account/Manage"));
        Assert.Equal(HttpStatusCode.OK, stillOpen.StatusCode);
    }

    [Fact]
    public async Task Logout_WithoutAntiforgeryToken_IsRejectedAndKeepsTheSession()
    {
        // US-05 ❌12, H-20, RS-53: la página de otro puerto envía el cierre de sesión sin el
        // token (un "logout CSRF" que saca a ana a mitad de una operación). Se rechaza y la
        // sesión de ana sigue abierta.
        await using var signed = await SignedInAnaAsync();

        var response = await signed.PostCrossSiteAsync("/Account/Logout", new()
        {
            ["returnUrl"] = "/",
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var stillOpen = await signed.Client.GetAsync(new Uri(signed.Host.BaseUri, "/Account/Manage"));
        Assert.Equal(HttpStatusCode.OK, stillOpen.StatusCode);
    }

    [Theory]
    [InlineData("/Account/ForgotPassword")]
    [InlineData("/Account/ForgotPasswordConfirmation")]
    [InlineData("/Account/ResetPassword?code=abc")]
    [InlineData("/Account/ResetPasswordConfirmation")]
    [InlineData("/Account/InvalidPasswordReset")]
    [InlineData("/Account/ResendEmailConfirmation")]
    [InlineData("/Account/ExternalLogin")]
    [InlineData("/Account/ConfirmEmailChange")]
    [InlineData("/Account/Manage/EnableAuthenticator")]
    [InlineData("/Account/Manage/PersonalData")]
    [InlineData("/Account/Manage/DeletePersonalData")]
    [InlineData("/Account/Manage/ExternalLogins")]
    [InlineData("/Account/Manage/Email")]
    [InlineData("/Account/Manage/SetPassword")]
    [InlineData("/auth")]
    public async Task RemovedTemplatePage_Returns404(string route)
    {
        // H-06, H-08, US-21 ❌8: quien busca una página de la plantilla que ningún requisito
        // pide, con la sesión iniciada, no la encuentra. "Olvidé mi contraseña" restablecía sin el segundo
        // factor de RF-18; DeletePersonalData borraba la cuenta solo con la contraseña.
        await using var signed = await SignedInAnaAsync();

        var response = await signed.Client.GetAsync(new Uri(signed.Host.BaseUri, route));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("/Account/PerformExternalLogin")]
    [InlineData("/Account/Manage/LinkExternalLogin")]
    [InlineData("/Account/Manage/DownloadPersonalData")]
    public async Task RemovedTemplateEndpoint_DoesNotRun(string route)
    {
        // H-06: un POST directo, con el token de antiforgery válido, a un endpoint quitado no
        // tiene quién lo atienda. Si existiera, el formulario se ejecutaría.
        await using var signed = await SignedInAnaAsync();
        var token = await signed.Client.AntiforgeryTokenAsync(
            new Uri(signed.Host.BaseUri, "/Account/Manage/CloseOtherSessions"));
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["provider"] = "Ninguno",
            ["returnUrl"] = "/",
        });

        var response = await signed.Client.PostAsync(new Uri(signed.Host.BaseUri, route), body);

        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
    }

    [Fact]
    public async Task AccountPages_DoNotLinkToRemovedPages()
    {
        // H-08: mientras T22 no exista, ninguna página ofrece "Olvidé mi contraseña" ni lleva
        // a las páginas quitadas. Un enlace a una ruta inexistente confundiría en la demostración.
        await using var signed = await SignedInAnaAsync();
        using var anonymous = signed.Host.CreateClient();
        var pages = new List<string>
        {
            await (await anonymous.GetAsync(new Uri(signed.Host.BaseUri, "/Account/Login"))).Content.ReadAsStringAsync(),
        };
        foreach (var route in new[] { "/Account/Manage", "/Account/Manage/TwoFactorAuthentication", "/Account/Manage/ChangePassword" })
        {
            pages.Add(await (await signed.Client.GetAsync(new Uri(signed.Host.BaseUri, route))).Content.ReadAsStringAsync());
        }

        foreach (var html in pages)
        {
            // US-21 ❌8: tampoco a /auth, la página de la plantilla que se quitó en S04 (RS-63).
            foreach (var removed in new[] { "ForgotPassword", "ResendEmailConfirmation", "EnableAuthenticator", "PersonalData", "ExternalLogins", "Manage/Email", "SetPassword", "href=\"/auth\"", "href=\"auth\"" })
            {
                Assert.DoesNotContain(removed, html, StringComparison.Ordinal);
            }
        }
    }

    private static string Compact(string text) =>
        text.Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();

    private static int RecoveryCodesShown(string html) =>
        Regex.Matches(html, "class=\"recovery-code\"").Count;

    private static async Task<SignedInAna> SignedInAnaAsync(bool withRecoveryCodes = false)
    {
        var clock = new MutableTimeProvider(Start);
        var host = await LockoutHost.StartAsync(clock);
        try
        {
            if (withRecoveryCodes)
            {
                await host.CreateUserWithRecoveryCodeAsync(Email, Password);
            }
            else
            {
                await host.CreateUserAsync(Email, Password, twoFactor: true);
            }

            var client = host.CreateClient();
            await client.PostLoginAsync(host.BaseUri, Email, Password);
            var signedIn = await client.PostTotpAsync(host.BaseUri, await host.CurrentTotpAsync(Email));
            Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
            return new SignedInAna(host, client, clock);
        }
        catch
        {
            await host.DisposeAsync();
            throw;
        }
    }

    private sealed class SignedInAna(LockoutHost host, SessionClient client, MutableTimeProvider clock) : IAsyncDisposable
    {
        public LockoutHost Host { get; } = host;

        public SessionClient Client { get; } = client;

        public MutableTimeProvider Clock { get; } = clock;

        public async Task<string> SeedAsync() => (await Host.AuthenticatorKeyAsync(Email)).ToUpperInvariant();

        /// <summary>Pasa por la página de reautenticación con contraseña y un TOTP nuevo.</summary>
        public async Task ReauthenticateAsync(string returnUrl)
        {
            // El código del inicio ya se usó: el de la reautenticación es del paso siguiente (RS-06).
            Clock.Advance(TimeSpan.FromSeconds(30));
            var page = new Uri(Host.BaseUri, "/Account/Manage/Reauthenticate?returnUrl=" + Uri.EscapeDataString(returnUrl));
            var token = await Client.AntiforgeryTokenAsync(page);
            using var body = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["_handler"] = "reauth-factors",
                ["__RequestVerificationToken"] = token,
                ["ReturnUrl"] = returnUrl,
                ["Input.Password"] = Password,
                ["Input.Totp"] = await Host.CurrentTotpAsync(Email),
                ["Input.RecoveryCode"] = "",
            });
            var response = await Client.PostAsync(page, body);
            var html = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.Redirect, html);
            Assert.Contains(returnUrl, response.Headers.Location?.OriginalString, StringComparison.Ordinal);
        }

        public async Task<HttpResponseMessage> PostGenerateRecoveryCodesAsync(SessionClient? client = null)
        {
            client ??= Client;
            var page = new Uri(Host.BaseUri, "/Account/Manage/GenerateRecoveryCodes");
            var token = await client.AntiforgeryTokenAsync(new Uri(Host.BaseUri, "/Account/Manage/CloseOtherSessions"));
            using var body = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["_handler"] = "generate-recovery-codes",
                ["__RequestVerificationToken"] = token,
            });
            return await client.PostAsync(page, body);
        }

        /// <summary>
        /// POST como lo enviaría una página en otro puerto de localhost: con la cookie de ana
        /// (el navegador la manda, es same-site) y sin el token antiforgery, que esa página no lee.
        /// </summary>
        public async Task<HttpResponseMessage> PostCrossSiteAsync(string relative, Dictionary<string, string> fields)
        {
            using var body = new FormUrlEncodedContent(fields);
            return await Client.PostAsync(
                new Uri(Host.BaseUri, relative),
                body,
                new Dictionary<string, string> { ["Origin"] = "https://localhost:5999" });
        }

        /// <summary>Abre otra sesión de ana, con su contraseña y el TOTP del paso siguiente.</summary>
        public async Task<SessionClient> OtherSessionAsync()
        {
            // El código del inicio de ana ya se usó (RS-06): el de esta sesión es del paso siguiente.
            Clock.Advance(TimeSpan.FromSeconds(30));
            var other = Host.CreateClient();
            await other.PostLoginAsync(Host.BaseUri, Email, Password);
            var signedIn = await other.PostTotpAsync(Host.BaseUri, await Host.CurrentTotpAsync(Email));
            Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
            return other;
        }

        /// <summary>Pide el challenge de alta de passkey: 403 sin una reautenticación vigente.</summary>
        public async Task<HttpResponseMessage> PostPasskeyCreationOptionsAsync()
        {
            var token = await Client.AntiforgeryTokenAsync(new Uri(Host.BaseUri, "/Account/Manage/CloseOtherSessions"));
            using var body = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
            });
            return await Client.PostAsync(new Uri(Host.BaseUri, "/Account/PasskeyCreationOptions"), body);
        }

        /// <summary>Reautenticaciones de ana todavía sin consumir.</summary>
        public async Task<int> UnusedGrantsAsync()
        {
            await using var scope = Host.App.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = await Host.ReloadAsync(Email);
            return await db.ReauthenticationGrants.CountAsync(
                grant => grant.UserId == user.Id && grant.ConsumedAtUnixMilliseconds == null);
        }

        public async Task<HttpResponseMessage> PostChangePasswordAsync(string current, string next)
        {
            var page = new Uri(Host.BaseUri, "/Account/Manage/ChangePassword");
            var token = await Client.AntiforgeryTokenAsync(new Uri(Host.BaseUri, "/Account/Manage/CloseOtherSessions"));
            using var body = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["_handler"] = "change-password",
                ["__RequestVerificationToken"] = token,
                ["Input.OldPassword"] = current,
                ["Input.NewPassword"] = next,
                ["Input.ConfirmPassword"] = next,
            });
            return await Client.PostAsync(page, body);
        }

        public async Task<bool> PasswordWorksAsync(string password)
        {
            using var scope = Host.App.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByEmailAsync(Email);
            Assert.NotNull(user);
            return await users.CheckPasswordAsync(user, password);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await Host.DisposeAsync();
        }
    }
}
