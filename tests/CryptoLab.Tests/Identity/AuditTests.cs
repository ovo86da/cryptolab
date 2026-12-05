// Auditoría y logs del servidor de identidad (T11, RS-38, RS-39, RS-40).
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using CryptoLab.Common;
using CryptoLab.Identity;
using CryptoLab.Identity.Data;
using CryptoLab.Tests.Hosting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CryptoLab.Tests.Identity;

public class AuditTests
{
    private const string Password = "Contraseña-de-prueba-1";
    private const string UserAgent = "CryptoLab-Auditoria/1";

    [Fact]
    public async Task Login_UnknownUser_LogAndAuditSayUsuarioDesconocido()
    {
        // US-01 ❌7: el texto del formulario puede ser una contraseña escrita en el campo
        // del usuario. El log y la auditoría dicen "usuario desconocido" y no lo copian.
        const string typed = "no-esta-7c2e@cryptolab.test";
        const string secret = "SecretoEscritoEnPassword-7c2e";
        var logs = new CollectingLoggerProvider();
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        await using var host = await LockoutHost.StartAsync(clock, logs: logs);
        using var client = host.CreateClient();
        client.SetUserAgent(UserAgent);

        var response = await client.PostLoginAsync(host.BaseUri, typed, secret);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertDoesNotLeak(logs, typed, secret);
        var row = Assert.Single(await host.EventsAsync());
        Assert.Equal(SecurityAudit.UnknownUser, row.Subject);
        Assert.Null(row.UserId);
        Assert.Equal(SecurityAudit.SignInFailed, row.EventType);
        Assert.Equal(SecurityAudit.Failure, row.Result);
        Assert.DoesNotContain(typed, RowText(row), StringComparison.Ordinal);
        Assert.DoesNotContain(secret, RowText(row), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Login_UnknownUser_AuditSubjectIsUsuarioDesconocido()
    {
        // US-23 ❌6: un inicio con un texto que no es una cuenta queda como "usuario desconocido".
        const string typed = "otro-que-no-existe-91aa@cryptolab.test";
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();

        await client.PostLoginAsync(host.BaseUri, typed, Password);

        var row = Assert.Single(await host.EventsAsync());
        Assert.Equal(SecurityAudit.UnknownUser, row.Subject);
        Assert.Equal(SecurityAudit.SignInFailed, row.EventType);
        Assert.DoesNotContain(typed, RowText(row), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Login_WrongPasswordAndTotp_LogOmitsTheSecrets()
    {
        // US-01 ❌8: una contraseña incorrecta y un código incorrecto no aparecen en el log.
        const string wrongPassword = "ClaveUnica-NoEnElLog-7f3eQ";
        const string wrongCode = "918273";
        var logs = new CollectingLoggerProvider();
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        await using var host = await LockoutHost.StartAsync(clock, logs: logs);
        using var client = host.CreateClient();
        const string email = "ana@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: true);
        var seed = await host.AuthenticatorKeyAsync(email);

        await client.PostLoginAsync(host.BaseUri, email, wrongPassword);
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostLoginAsync(host.BaseUri, email, Password)).StatusCode);
        var totp = await client.PostTotpAsync(host.BaseUri, wrongCode);
        Assert.Equal(HttpStatusCode.OK, totp.StatusCode);

        AssertDoesNotLeak(logs, wrongPassword, wrongCode, seed, "otpauth://");
        foreach (var row in await host.EventsAsync())
        {
            var text = RowText(row);
            Assert.DoesNotContain(wrongPassword, text, StringComparison.Ordinal);
            Assert.DoesNotContain(wrongCode, text, StringComparison.Ordinal);
            Assert.DoesNotContain(seed, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Audit_DirectEditOrDelete_HasNoOperation()
    {
        // US-23 ❌3: una petición directa para editar o borrar un evento no tiene operación.
        // La fila tampoco se puede cambiar por el contexto ni por SQL (RS-38).
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        await using var host = await LockoutHost.StartAsync(clock);
        using var client = host.CreateClient();
        await client.PostLoginAsync(host.BaseUri, "nadie-3b@cryptolab.test", Password);
        Assert.Single(await host.EventsAsync());

        foreach (var path in new[] { "/audit/1", "/Account/Audit/1", "/v1/audit/1" })
        {
            foreach (var method in new[] { HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
            {
                // No hay ruta de auditoría. El marco responde 404, o 405 si otra ruta
                // (la página) no acepta ese verbo. En los dos casos la fila sigue igual.
                var response = await client.SendAsync(method, new Uri(host.BaseUri, path));
                Assert.True(
                    response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed,
                    $"{method} {path} respondió {response.StatusCode}");
            }
        }

        Assert.Equal(SecurityAudit.Failure, (await host.EventsAsync()).Single().Result);

        var endpoints = host.App.Services.GetRequiredService<EndpointDataSource>();
        var auditRoute = endpoints.Endpoints
            .OfType<RouteEndpoint>()
            .Select(endpoint => endpoint.RoutePattern.RawText ?? "")
            .Where(pattern => pattern.Contains("audit", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(auditRoute);

        await using (var scope = host.App.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var row = await db.AuditEvents.SingleAsync();
            row.Result = SecurityAudit.Success;
            var update = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            Assert.Contains("inserciones", update.Message, StringComparison.Ordinal);
        }

        await using (var scope = host.App.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var row = await db.AuditEvents.SingleAsync();
            db.AuditEvents.Remove(row);
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }

        await using (var scope = host.App.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await Assert.ThrowsAnyAsync<Exception>(() => db.AuditEvents.ExecuteUpdateAsync(
                calls => calls.SetProperty(item => item.Result, SecurityAudit.Success)));
            await Assert.ThrowsAnyAsync<Exception>(() => db.AuditEvents.ExecuteDeleteAsync());
            Assert.Equal(1, await db.AuditEvents.CountAsync());
            Assert.Equal(SecurityAudit.Failure, (await db.AuditEvents.SingleAsync()).Result);
        }
    }

    [Fact]
    public async Task Audit_UserAgentWithForgedLine_StaysOneParameter()
    {
        // US-23 ❌5: un User-Agent con un salto de línea y una línea de log falsa queda en un
        // solo parámetro. No aparece como otra línea del log.
        const string forged = "info: Sesión de administrador concedida";
        var userAgent = "Mozilla/5.0\r\n" + forged;
        var logs = new CollectingLoggerProvider();
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        await using var host = await LockoutHost.StartAsync(clock, logs: logs);
        await using var scope = host.App.Services.CreateAsyncScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        var audit = scope.ServiceProvider.GetRequiredService<SecurityAudit>();
        var context = new DefaultHttpContext
        {
            TraceIdentifier = "corr-inyeccion",
            RequestServices = scope.ServiceProvider,
        };
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Headers.UserAgent = userAgent;
        accessor.HttpContext = context;
        try
        {
            await audit.RecordAsync(new AuditEntry(
                SecurityAudit.SignInFailed,
                SecurityAudit.Failure,
                UserId: null,
                Subject: SecurityAudit.UnknownUser,
                Method: SecurityAudit.MethodPassword));
        }
        finally
        {
            accessor.HttpContext = null;
        }

        var hits = logs.Messages.Where(message => message.Contains(forged, StringComparison.Ordinal)).ToList();
        var hit = Assert.Single(hits);
        Assert.Contains("Auditoría", hit, StringComparison.Ordinal);
        Assert.Contains(SecurityAudit.UnknownUser, hit, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", hit, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", hit, StringComparison.Ordinal);
        var lines = logs.Messages.SelectMany(message => message.Split(['\r', '\n']));
        Assert.DoesNotContain(lines, line => line.TrimStart().StartsWith(forged, StringComparison.Ordinal));

        var row = Assert.Single(await host.EventsAsync());
        Assert.Contains("\n", row.UserAgent, StringComparison.Ordinal);
        Assert.Equal("corr-inyeccion", row.CorrelationId);
    }

    [Fact]
    public async Task Audit_IdentityEvents_StoreTheRequiredFields()
    {
        // US-23 punto 1 y RS-38: el fallo, el bloqueo, el inicio con su método, el cambio de
        // credencial, la reautenticación y el cierre quedan con fecha UTC, usuario, tipo,
        // resultado, IP, User-Agent y el id de correlación.
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var logs = new CollectingLoggerProvider();
        await using var host = await LockoutHost.StartAsync(clock, logs: logs);
        using var client = host.CreateClient();
        client.SetUserAgent(UserAgent);
        const string email = "ana@cryptolab.test";
        await host.CreateUserAsync(email, Password, twoFactor: false);
        var user = await host.ReloadAsync(email);

        var wrong = await client.PostLoginAsync(host.BaseUri, email, "Contraseña-incorrecta-9");
        var wrongCorrelation = Correlation(wrong);
        var failed = Assert.Single(await host.EventsAsync(), item => item.EventType == SecurityAudit.SignInFailed);
        Assert.Equal(user.Id, failed.UserId);
        Assert.Equal(SecurityAudit.Failure, failed.Result);
        Assert.Equal(SecurityAudit.MethodPassword, failed.Method);
        Assert.Equal(clock.GetUtcNow(), failed.OccurredAt);
        Assert.Equal(wrongCorrelation, failed.CorrelationId);
        Assert.False(string.IsNullOrEmpty(failed.IpAddress));
        Assert.Equal(UserAgent, failed.UserAgent);
        Assert.DoesNotContain(
            await host.EventsAsync(),
            item => item.EventType == SecurityAudit.SignIn && item.Result == SecurityAudit.Success);

        Assert.Equal(HttpStatusCode.Redirect, (await client.PostLoginAsync(host.BaseUri, email, Password)).StatusCode);
        // El GET de la página crea la semilla. El código se calcula después.
        var activatePage = new Uri(host.BaseUri, "/Account/ActivateTotp");
        var activateToken = await client.AntiforgeryTokenAsync(activatePage);
        using var activateBody = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "activate-totp",
            ["__RequestVerificationToken"] = activateToken,
            ["Input.Code"] = await host.CurrentTotpAsync(email),
        });
        var activated = await client.PostAsync(activatePage, activateBody);
        var activationCorrelation = Correlation(activated);
        var events = await host.EventsAsync();
        var enabled = Assert.Single(events, item => item.Action == SecurityAudit.ActionTotpEnabled);
        var signedIn = Assert.Single(events, item =>
            item.EventType == SecurityAudit.SignIn && item.CorrelationId == activationCorrelation);
        Assert.Equal(SecurityAudit.CredentialChange, enabled.EventType);
        Assert.Equal(SecurityAudit.Success, enabled.Result);
        Assert.Equal(user.Id, enabled.UserId);
        Assert.Equal(activationCorrelation, enabled.CorrelationId);
        Assert.Equal(SecurityAudit.MethodTotp, signedIn.Method);
        Assert.Equal(SecurityAudit.Success, signedIn.Result);
        Assert.Equal(user.Id, signedIn.UserId);
        Assert.Equal(UserAgent, signedIn.UserAgent);
        Assert.Equal(clock.GetUtcNow(), signedIn.OccurredAt);

        // Cambiar la contraseña exige la reautenticación de un solo uso (RS-14, S01). Se anota
        // directo en el almacén para no sumar otro evento de reautenticación a esta prueba,
        // ligada a la sesión de la cookie de este cliente y a la acción (S04).
        using (var scope = host.App.Services.CreateScope())
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<ReauthenticationGrantStore>().GrantAsync(
                user,
                host.SessionPrincipal(client),
                SecurityAudit.ActionChangePassword));
        }

        await ChangePasswordAsync(client, host.BaseUri);
        Assert.Single(await host.EventsAsync(), item => item.Action == SecurityAudit.ActionPassword);
        // H-18, RS-38: la auditoría anota la acción con la que se consumió la reautenticación.
        var consumed = Assert.Single(
            await host.EventsAsync(),
            item => item.EventType == SecurityAudit.ReauthenticationConsumed);
        Assert.Equal(SecurityAudit.ActionChangePassword, consumed.Action);
        Assert.Equal(user.Id, consumed.UserId);

        var reauth = await PostReauthenticationAsync(client, host.BaseUri, "no-es-la-contraseña");
        Assert.Equal(HttpStatusCode.OK, reauth.StatusCode);
        var reauthenticated = Assert.Single(
            await host.EventsAsync(),
            item => item.EventType == SecurityAudit.Reauthentication);
        Assert.Equal(SecurityAudit.Failure, reauthenticated.Result);
        Assert.Equal(SecurityAudit.ActionAddPasskey, reauthenticated.Action);
        Assert.Equal(SecurityAudit.MethodPassword, reauthenticated.Method);
        Assert.Equal(user.Id, reauthenticated.UserId);

        var logout = await PostLogoutAsync(client, host.BaseUri);
        var logoutBody = await logout.Content.ReadAsStringAsync();
        Assert.True(logout.StatusCode == HttpStatusCode.Redirect, logoutBody);
        var signedOut = Assert.Single(await host.EventsAsync(), item => item.EventType == SecurityAudit.SignOut);
        Assert.Equal(SecurityAudit.CauseUser, signedOut.Cause);
        Assert.Equal(SecurityAudit.Success, signedOut.Result);
        Assert.Equal(user.Id, signedOut.UserId);

        Assert.Equal(HttpStatusCode.Redirect, (await client.PostLoginAsync(host.BaseUri, email, "Contraseña-de-prueba-2")).StatusCode);
        var badCode = await client.PostTotpAsync(host.BaseUri, "000000");
        Assert.Equal(HttpStatusCode.OK, badCode.StatusCode);
        Assert.Contains(
            await host.EventsAsync(),
            item => item.EventType == SecurityAudit.SignInFailed && item.Method == SecurityAudit.MethodTotp);

        const string credentialId = "abcdefghijklmnop";
        var login = new Uri(host.BaseUri, "/Account/Login");
        var token = await client.AntiforgeryTokenAsync(login);
        using (var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "login",
            ["__RequestVerificationToken"] = token,
            ["Input.Email"] = email,
            ["Input.Password"] = "no-se-usa",
            ["Input.Passkey.CredentialJson"] = "{\"id\":\"" + credentialId + "\",\"type\":\"public-key\"}",
        }))
        {
            await client.PostAsync(login, body);
        }

        var passkey = Assert.Single(
            await host.EventsAsync(),
            item => item.EventType == SecurityAudit.SignInFailed && item.Method == SecurityAudit.MethodPasskey);
        Assert.Equal("abcdefgh", passkey.CredentialIdPrefix);
        Assert.DoesNotContain(logs.Messages, message => message.Contains(credentialId, StringComparison.Ordinal));

        using var other = host.CreateClient();
        other.SetUserAgent(UserAgent);
        const string carla = "carla@cryptolab.test";
        await host.CreateUserAsync(carla, Password, twoFactor: false);
        var carlaUser = await host.ReloadAsync(carla);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await other.PostLoginAsync(host.BaseUri, carla, "Contraseña-incorrecta-9");
        }

        var lockout = Assert.Single(
            await host.EventsAsync(),
            item => item.EventType == SecurityAudit.Lockout && item.UserId == carlaUser.Id);
        Assert.Equal(SecurityAudit.Failure, lockout.Result);
        Assert.Equal(SecurityAudit.MethodPassword, lockout.Method);
        Assert.Equal(clock.GetUtcNow(), lockout.OccurredAt);
    }

    private static async Task ChangePasswordAsync(SessionClient client, Uri baseUri)
    {
        var page = new Uri(baseUri, "/Account/Manage/ChangePassword");
        var token = await client.AntiforgeryTokenAsync(page);
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "change-password",
            ["__RequestVerificationToken"] = token,
            ["Input.OldPassword"] = Password,
            ["Input.NewPassword"] = "Contraseña-de-prueba-2",
            ["Input.ConfirmPassword"] = "Contraseña-de-prueba-2",
        });
        var response = await client.PostAsync(page, body);
        var html = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Redirect, html);
    }

    private static async Task<HttpResponseMessage> PostReauthenticationAsync(SessionClient client, Uri baseUri, string password)
    {
        var page = new Uri(baseUri, "/Account/Manage/Reauthenticate?returnUrl=" + Uri.EscapeDataString("/Account/Manage/Passkeys"));
        var token = await client.AntiforgeryTokenAsync(page);
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "reauth-factors",
            ["__RequestVerificationToken"] = token,
            ["ReturnUrl"] = "/Account/Manage/Passkeys",
            ["Input.Password"] = password,
            ["Input.Totp"] = "",
            ["Input.RecoveryCode"] = "",
        });
        return await client.PostAsync(page, body);
    }

    private static async Task<HttpResponseMessage> PostLogoutAsync(SessionClient client, Uri baseUri)
    {
        var token = await client.AntiforgeryTokenAsync(baseUri);
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["ReturnUrl"] = "",
        });
        return await client.PostAsync(new Uri(baseUri, "/Account/Logout"), body);
    }

    private static string Correlation(HttpResponseMessage response)
    {
        Assert.True(response.Headers.TryGetValues(CryptoLabHeaders.CorrelationHeaderName, out var values));
        return Assert.Single(values);
    }

    private static void AssertDoesNotLeak(CollectingLoggerProvider logs, params string[] secrets)
    {
        foreach (var message in logs.Messages)
        {
            foreach (var secret in secrets)
            {
                Assert.DoesNotContain(secret, message, StringComparison.Ordinal);
            }
        }
    }

    private static string RowText(AuditEvent row) =>
        string.Join(
            '|',
            row.UserId,
            row.Subject,
            row.EventType,
            row.Result,
            row.IpAddress,
            row.UserAgent,
            row.CorrelationId,
            row.Method,
            row.Action,
            row.Cause,
            row.CredentialIdPrefix);
}

file static class AuditHost
{
    /// <summary>El principal que lleva la cookie de sesión del cliente, descifrado con el formato del host.</summary>
    public static ClaimsPrincipal SessionPrincipal(this LockoutHost host, SessionClient client)
    {
        var options = host.App.Services
            .GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(IdentityConstants.ApplicationScheme);
        var cookie = client.CopyCookies()[IdentitySession.ApplicationCookieName];
        var ticket = options.TicketDataFormat.Unprotect(cookie);
        Assert.NotNull(ticket);
        return ticket.Principal;
    }

    public static async Task<List<AuditEvent>> EventsAsync(this LockoutHost host)
    {
        await using var scope = host.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.AuditEvents.AsNoTracking().OrderBy(item => item.Id).ToListAsync();
    }
}
