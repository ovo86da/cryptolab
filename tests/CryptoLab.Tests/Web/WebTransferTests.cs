// Cuentas, confirmación, step-up y doble clic de la web (T18).
using System.Net;
using System.Text.RegularExpressions;
using CryptoLab.Api;
using CryptoLab.Api.Data;
using CryptoLab.Tests.Api;
using CryptoLab.Tests.Hosting;
using CryptoLab.Tests.Identity;
using CryptoLab.Web;
using Microsoft.Extensions.Logging;

namespace CryptoLab.Tests.Web;

public class MoneyTextTests
{
    [Theory]
    [InlineData(123456, "USD 1.234,56")]
    [InlineData(150050, "USD 1.500,50")]
    [InlineData(0, "USD 0,00")]
    [InlineData(50, "USD 0,50")]
    [InlineData(5000, "USD 50,00")]
    [InlineData(200000, "USD 2.000,00")]
    [InlineData(1500000, "USD 15.000,00")]
    public void Format_UsesGroupingAndComma(long cents, string expected) =>
        Assert.Equal(expected, MoneyText.Format(cents));

    [Theory]
    [InlineData("1.234,56", 123456)]
    [InlineData("50", 5000)]
    [InlineData("50,00", 5000)]
    [InlineData("USD 2.000,00", 200000)]
    public void TryParse_AcceptsTheScreenFormat(string text, long expected)
    {
        Assert.True(MoneyText.TryParse(text, out var cents));
        Assert.Equal(expected, cents);
    }

    // US-18 ❌4. Notación científica, cero, negativo o el separador al revés no son
    // un monto: TryParse devuelve false y no sale ningún centavo.
    [Theory]
    [InlineData("1e5")]
    [InlineData("50,5")]
    [InlineData("50.00")]
    [InlineData("0")]
    [InlineData("0,00")]
    [InlineData("-1")]
    [InlineData("")]
    [InlineData("12.34,56")]
    public void TryParse_RejectsNotationZeroAndTheWrongSeparator(string text) =>
        Assert.False(MoneyText.TryParse(text, out _));
}

public class WebTransferTests
{
    [Fact]
    public async Task Accounts_ShowBalancesInTheScreenFormat()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        await using var authority = await FakeAuthority.StartAsync();
        await using var bank = await FakeBank.StartAsync();
        bank.BalanceCents = 123456;
        await using var host = await WebLab.StartAsync(clock, authority, bank.BaseAddress);
        using var client = host.CreateClient();
        await client.EstablishAsync(host, expiresInSeconds: 3600);

        var page = await client.GetAsync(new Uri(host.BaseUri, "/accounts"));
        var html = await page.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("USD 1.234,56", html, StringComparison.Ordinal);
        Assert.Contains("Mis cuentas", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Movements_RenderTheDescriptionAsTextAndTheInstantInUtc()
    {
        // US-18 ❌9, lado de la web: la descripción con <script> que guardó otro usuario
        // se ve como texto. El atributo datetime queda en UTC; el navegador lo pasa a
        // su hora (RNF-01, RS-34).
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        await using var authority = await FakeAuthority.StartAsync();
        await using var bank = await FakeBank.StartAsync();
        bank.MovementDescription = "<script>alert(1)</script>";
        bank.MovementAt = new DateTimeOffset(2026, 12, 2, 15, 4, 5, TimeSpan.Zero);
        await using var host = await WebLab.StartAsync(clock, authority, bank.BaseAddress);
        using var client = host.CreateClient();
        await client.EstablishAsync(host, expiresInSeconds: 3600);

        var page = await client.GetAsync(new Uri(host.BaseUri, "/accounts/" + bank.CheckingId.ToString("D")));
        var html = await page.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("datetime=\"2026-12-02T15:04:05Z\"", html, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>alert(1)</script>", html, StringComparison.Ordinal);
        Assert.Contains("Br*** T.", html, StringComparison.Ordinal);
        Assert.Contains("Cargo", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Confirmation_RefusesToBeFramed()
    {
        // US-18 ❌12: la confirmación lleva frame-ancestors 'none' y X-Frame-Options DENY.
        // Un iframe en otro puerto de localhost no puede mostrar la página (RS-54).
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        await using var authority = await FakeAuthority.StartAsync();
        await using var bank = await FakeBank.StartAsync();
        await using var host = await WebLab.StartAsync(clock, authority, bank.BaseAddress);
        using var client = host.CreateClient();
        await client.EstablishAsync(host, expiresInSeconds: 3600);

        var page = await client.GetAsync(new Uri(host.BaseUri, "/transfers/confirm"));
        var html = await page.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("Confirmar transferencia", html, StringComparison.Ordinal);
        Assert.Equal("frame-ancestors 'none'", Header(page, "Content-Security-Policy"));
        Assert.Equal("DENY", Header(page, "X-Frame-Options"));
    }

    [Fact]
    public async Task ThirdPartyPreview_ShowsTheMaskedHolderAndAServerKey()
    {
        // La clave nace al abrir la confirmación. El formulario de revisión no la trae (RF-28).
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        await using var authority = await FakeAuthority.StartAsync();
        await using var bank = await FakeBank.StartAsync();
        await using var host = await WebLab.StartAsync(clock, authority, bank.BaseAddress);
        using var client = host.CreateClient();
        await client.EstablishAsync(host, expiresInSeconds: 3600);

        var first = await PreviewThirdPartyAsync(client, host, bank);
        var second = await PreviewThirdPartyAsync(client, host, bank);

        Assert.Contains("Br*** T.", first.Html, StringComparison.Ordinal);
        Assert.Contains("USD 50,00", first.Html, StringComparison.Ordinal);
        Assert.NotEqual(first.Key, second.Key);
        Assert.Equal(2, bank.Lookups);
        Assert.Empty(bank.Transfers);
    }

    [Fact]
    public async Task StepUp_RepeatsTheSameKeyAfterPromptLogin()
    {
        // Al 401, la web pide prompt=login y max_age=0 y, ya con el sub de ana, repite
        // la misma clave (RF-29, oidc-client-registration.md §6).
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        await using var authority = await FakeAuthority.StartAsync();
        authority.CodeSubject = "ana";
        await using var bank = await FakeBank.StartAsync();
        bank.StepUpOnce = true;
        await using var host = await WebLab.StartAsync(clock, authority, bank.BaseAddress);
        host.UseTestCallback();
        using var client = host.CreateClient();
        await client.EstablishAsync(host, expiresInSeconds: 3600);
        var preview = await PreviewThirdPartyAsync(client, host, bank);

        var confirm = await client.PostAsync(
            new Uri(host.BaseUri, "/transfers"),
            new FormUrlEncodedContent(preview.Fields));
        var authorize = confirm.Headers.Location?.ToString() ?? "";

        Assert.Equal(HttpStatusCode.Redirect, confirm.StatusCode);
        Assert.Contains("prompt=login", authorize, StringComparison.Ordinal);
        Assert.Contains("max_age=0", authorize, StringComparison.Ordinal);
        Assert.Contains("step_up_id=" + FakeBank.ChallengeId.ToString("D"), authorize, StringComparison.Ordinal);
        var callback = await FollowAuthorizeAsync(client, confirm);
        Assert.Contains("/transfers/continue", callback.Headers.Location?.ToString(), StringComparison.Ordinal);
        // Lo que el autorizador recibió, no solo el Location que armó la web.
        Assert.Contains("prompt=login", authority.LastAuthorizeQuery, StringComparison.Ordinal);
        Assert.Contains("max_age=0", authority.LastAuthorizeQuery, StringComparison.Ordinal);
        Assert.Contains("step_up_id=" + FakeBank.ChallengeId.ToString("D"), authority.LastAuthorizeQuery, StringComparison.Ordinal);

        var resume = await client.GetAsync(new Uri(host.BaseUri, callback.Headers.Location!));
        var html = await resume.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, resume.StatusCode);
        Assert.Contains("id=\"resume-transfer\"", html, StringComparison.Ordinal);
        var fields = Fields(html);
        Assert.Equal("1", fields["resume"]);
        var done = await client.PostAsync(new Uri(host.BaseUri, "/transfers"), new FormUrlEncodedContent(fields));

        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        Assert.Contains("/transfers/done", done.Headers.Location?.ToString(), StringComparison.Ordinal);
        Assert.Equal(2, bank.Transfers.Count);
        Assert.Equal(preview.Key.ToString("D"), bank.Transfers[0].Key);
        Assert.Equal(preview.Key.ToString("D"), bank.Transfers[1].Key);
        Assert.Equal("access-ana", bank.Transfers[0].Token);
        Assert.Equal("access-del-callback", bank.Transfers[1].Token);

        var later = await client.GetAsync(new Uri(host.BaseUri, "/transfers/continue"));
        var laterHtml = await later.Content.ReadAsStringAsync();
        Assert.DoesNotContain("id=\"resume-transfer\"", laterHtml, StringComparison.Ordinal);
        var replay = Fields(laterHtml);
        replay["resume"] = "1";
        var rejected = await client.PostAsync(
            new Uri(host.BaseUri, "/transfers"),
            new FormUrlEncodedContent(replay));
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Equal(2, bank.Transfers.Count);
    }

    [Fact]
    public async Task StepUp_WithoutChallengeId_DoesNotStartReauthentication()
    {
        // T18b: el 401 no trae el id del desafío. La web no pide reautenticación.
        // Un prompt=login sin step_up_id dejaría un token que no está ligado a esta operación.
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        await using var authority = await FakeAuthority.StartAsync();
        await using var bank = await FakeBank.StartAsync();
        bank.StepUpOnce = true;
        bank.OmitStepUpId = true;
        await using var host = await WebLab.StartAsync(clock, authority, bank.BaseAddress);
        host.UseTestCallback();
        using var client = host.CreateClient();
        await client.EstablishAsync(host, expiresInSeconds: 3600);
        var preview = await PreviewThirdPartyAsync(client, host, bank);

        var confirm = await client.PostAsync(
            new Uri(host.BaseUri, "/transfers"),
            new FormUrlEncodedContent(preview.Fields));

        Assert.Equal(HttpStatusCode.Redirect, confirm.StatusCode);
        Assert.Contains("/transfers/done", confirm.Headers.Location?.ToString(), StringComparison.Ordinal);
        Assert.Null(authority.LastAuthorizeQuery);
        Assert.Single(bank.Transfers);
    }

    [Fact]
    public async Task StepUp_WithAnotherSubject_DoesNotCallTheApiAgain()
    {
        // US-19 ❌10: con la sesión de ana, la reautenticación se completa como bruno.
        // La web no repite la transferencia. El saldo no se toca porque no hay segunda llamada.
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        await using var authority = await FakeAuthority.StartAsync();
        authority.CodeSubject = "bruno";
        await using var bank = await FakeBank.StartAsync();
        bank.StepUpOnce = true;
        await using var host = await WebLab.StartAsync(clock, authority, bank.BaseAddress);
        host.UseTestCallback();
        using var client = host.CreateClient();
        await client.EstablishAsync(host, expiresInSeconds: 3600);
        var before = await client.ReadMeAsync(host);
        var preview = await PreviewThirdPartyAsync(client, host, bank);

        var confirm = await client.PostAsync(
            new Uri(host.BaseUri, "/transfers"),
            new FormUrlEncodedContent(preview.Fields));
        var callback = await FollowAuthorizeAsync(client, confirm);

        Assert.Contains("/signin-rejected", callback.Headers.Location?.ToString(), StringComparison.Ordinal);
        Assert.Single(bank.Transfers);
        var after = await client.ReadMeAsync(host);
        Assert.Equal("ana", after.Subject);
        Assert.Equal(before.AccessToken, after.AccessToken);
        Assert.Equal(before.Sid, after.Sid);
    }

    [Fact]
    public async Task Continue_AfterReviewAndAccounts_DoesNotMoveMoney()
    {
        // Tras Revisar, el borrador queda en la sesión y Cancelar no lo retira. Una página
        // de otro origen puede navegar, en primer nivel, a /transfers/continue: la cookie
        // es SameSite=Lax y entra. Si esa URL enviara sola, se saltaría el resumen del
        // titular (RF-27) y el POST cruzado que US-18 ❌11 ya rechaza. Sin la marca de un
        // solo uso del callback, no hay transferencia.
        await using var fixture = await ApiFixture.StartAsync();
        var source = fixture.AddAccount("ana", Account.Checking, 1_500_000, "Ana Quispe");
        var destination = fixture.AddAccount("ana", Account.Savings, 500_000, "Ana Quispe");
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        await using var authority = await FakeAuthority.StartAsync();
        await using var host = await WebLab.StartAsync(clock, authority, new Uri(fixture.App.Urls.First().TrimEnd('/') + "/"));
        using var client = host.CreateClient();
        await client.EstablishAsync(host, 3600, fixture.Token("ana", ApiAuthentication.AccessTokenType));

        var token = await client.AntiforgeryTokenAsync(new Uri(host.BaseUri, "/transfers/own"));
        var preview = await client.PostAsync(
            new Uri(host.BaseUri, "/transfers/own/preview"),
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["sourceAccountId"] = source.Id.ToString("D"),
                ["destinationAccountId"] = destination.Id.ToString("D"),
                ["amount"] = "50,00",
            }));
        Assert.Equal(HttpStatusCode.Redirect, preview.StatusCode);

        var accounts = await client.GetAsync(new Uri(host.BaseUri, "/accounts"));
        Assert.Equal(HttpStatusCode.OK, accounts.StatusCode);
        var continued = await client.GetAsync(new Uri(host.BaseUri, "/transfers/continue"));
        var html = await continued.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, continued.StatusCode);
        if (html.Contains("id=\"resume-transfer\"", StringComparison.Ordinal))
        {
            // Lo que haría cryptolab.js al cargar la página.
            var auto = Fields(html);
            await client.PostAsync(new Uri(host.BaseUri, "/transfers"), new FormUrlEncodedContent(auto));
        }

        Assert.Equal(1_500_000, fixture.Balance(source.Id));
        Assert.Equal(500_000, fixture.Balance(destination.Id));
        Assert.Equal(0, fixture.CountTransfers());
        Assert.DoesNotContain("id=\"resume-transfer\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"resume\"", html, StringComparison.Ordinal);

        var confirm = await client.GetAsync(new Uri(host.BaseUri, "/transfers/confirm"));
        var confirmHtml = await confirm.Content.ReadAsStringAsync();
        Assert.Contains("USD 50,00", confirmHtml, StringComparison.Ordinal);
        Assert.Contains("id=\"confirm-transfer\"", confirmHtml, StringComparison.Ordinal);
        var forged = Fields(confirmHtml);
        forged["resume"] = "1";
        var rejected = await client.PostAsync(
            new Uri(host.BaseUri, "/transfers"),
            new FormUrlEncodedContent(forged));
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Contains(
            "No hay una transferencia para confirmar.",
            await rejected.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
        Assert.Equal(1_500_000, fixture.Balance(source.Id));
        Assert.Equal(500_000, fixture.Balance(destination.Id));
        Assert.Equal(0, fixture.CountTransfers());
    }

    [Fact]
    public async Task Confirm_DoubleClick_OneMovementAnd409WhileTheFirstIsOpen()
    {
        // US-20 ❌3: los dos POST llevan la clave que se generó al mostrar la confirmación.
        // La segunda llega con la primera todavía en curso y recibe 409. Hay un movimiento.
        await using var fixture = await ApiFixture.StartAsync();
        var source = fixture.AddAccount("ana", Account.Checking, 1_500_000, "Ana Quispe");
        var destination = fixture.AddAccount("ana", Account.Savings, 500_000, "Ana Quispe");
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        await using var authority = await FakeAuthority.StartAsync();
        await using var host = await WebLab.StartAsync(clock, authority, new Uri(fixture.App.Urls.First().TrimEnd('/') + "/"));
        using var client = host.CreateClient();
        await client.EstablishAsync(host, 3600, fixture.Token("ana", ApiAuthentication.AccessTokenType));

        var token = await client.AntiforgeryTokenAsync(new Uri(host.BaseUri, "/transfers/own"));
        var preview = await client.PostAsync(
            new Uri(host.BaseUri, "/transfers/own/preview"),
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["sourceAccountId"] = source.Id.ToString("D"),
                ["destinationAccountId"] = destination.Id.ToString("D"),
                ["amount"] = "50,00",
            }));
        Assert.Equal(HttpStatusCode.Redirect, preview.StatusCode);
        var confirm = await client.GetAsync(new Uri(host.BaseUri, "/transfers/confirm"));
        var html = await confirm.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        Assert.Contains("USD 50,00", html, StringComparison.Ordinal);
        var fields = Fields(html);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waits = 0;
        fixture.InFlight.Hold(cancellationToken =>
        {
            if (Interlocked.Increment(ref waits) > 1)
            {
                return Task.CompletedTask;
            }

            entered.TrySetResult();
            return release.Task.WaitAsync(cancellationToken);
        });

        using var other = host.CreateClient();
        other.ReplaceCookies(client.CopyCookies());
        var first = client.PostAsync(new Uri(host.BaseUri, "/transfers"), new FormUrlEncodedContent(fields));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var second = await other.PostAsync(new Uri(host.BaseUri, "/transfers"), new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Contains("un solo movimiento", await second.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        release.TrySetResult();
        var completed = await first;
        fixture.InFlight.Hold(null);

        Assert.Equal(HttpStatusCode.Redirect, completed.StatusCode);
        Assert.Equal(1_500_000 - 5_000, fixture.Balance(source.Id));
        Assert.Equal(500_000 + 5_000, fixture.Balance(destination.Id));
        Assert.Equal(1, fixture.CountTransfers());
        Assert.Equal(1, fixture.CountMovements(source.Id));
    }

    [Fact]
    public async Task Accounts_WithoutASession_RedirectToLogin()
    {
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);
        await using var authority = await FakeAuthority.StartAsync();
        await using var host = await WebLab.StartAsync(clock, authority);
        using var client = host.CreateClient();

        var page = await client.GetAsync(new Uri(host.BaseUri, "/accounts"));

        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.DoesNotContain("USD ", await page.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    private static async Task<Preview> PreviewThirdPartyAsync(SessionClient client, WebLab host, FakeBank bank)
    {
        var token = await client.AntiforgeryTokenAsync(new Uri(host.BaseUri, "/transfers/third-party"));
        var preview = await client.PostAsync(
            new Uri(host.BaseUri, "/transfers/third-party/preview"),
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["sourceAccountId"] = bank.CheckingId.ToString("D"),
                ["destinationAccountNumber"] = "7350192846",
                ["amount"] = "50,00",
            }));
        var previewBody = await preview.Content.ReadAsStringAsync();
        Assert.True(
            preview.StatusCode == HttpStatusCode.Redirect,
            previewBody + "\n" + string.Join('\n', host.Logs.Messages));
        var confirm = await client.GetAsync(new Uri(host.BaseUri, "/transfers/confirm"));
        var html = await confirm.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        var fields = Fields(html);
        Assert.True(Guid.TryParse(fields["idempotencyKey"], out var key));
        return new Preview(html, fields, key);
    }

    private static async Task<HttpResponseMessage> FollowAuthorizeAsync(SessionClient client, HttpResponseMessage challenge)
    {
        var authorize = challenge.Headers.Location
            ?? throw new InvalidOperationException("No redirigió al servidor de identidad.");
        var back = await client.GetAsync(authorize);
        var callback = back.Headers.Location
            ?? throw new InvalidOperationException("El código no volvió a la web.");
        return await client.GetAsync(callback);
    }

    private static Dictionary<string, string> Fields(string html)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in Regex.Matches(
                     html,
                     "name=\"([^\"]+)\" value=\"([^\"]*)\"",
                     RegexOptions.CultureInvariant))
        {
            fields[match.Groups[1].Value] = match.Groups[2].Value;
        }

        Assert.True(fields.ContainsKey("__RequestVerificationToken"));
        return fields;
    }

    private static string Header(HttpResponseMessage response, string name)
    {
        Assert.True(response.Headers.TryGetValues(name, out var values));
        return values!.Single();
    }

    private sealed record Preview(string Html, Dictionary<string, string> Fields, Guid Key);
}

/// <summary>API mínima para las pantallas. El doble clic de verdad usa <see cref="ApiFixture"/>.</summary>
internal sealed class FakeBank : IAsyncDisposable
{
    private readonly WebApplication _app;

    private FakeBank(WebApplication app) => _app = app;

    public Uri BaseAddress { get; private set; } = new("http://127.0.0.1/");

    public Guid CheckingId { get; } = Guid.Parse("11111111-1111-4111-8111-111111111101");

    public long BalanceCents { get; set; } = 123456;

    public string? MovementDescription { get; set; }

    public DateTimeOffset MovementAt { get; set; } = new(2026, 12, 2, 15, 4, 5, TimeSpan.Zero);

    public bool StepUpOnce { get; set; }

    /// <summary>Si es <c>true</c>, el 401 de step-up no trae <c>step_up_id</c>.</summary>
    public bool OmitStepUpId { get; set; }

    /// <summary>Id que el 401 de esta API falsa devuelve, el mismo que la web tiene que reenviar.</summary>
    public static readonly Guid ChallengeId = Guid.Parse("cccccccc-cccc-4ccc-8ccc-ccccccccccc1");

    public int Lookups { get; private set; }

    public List<RecordedTransfer> Transfers { get; } = [];

    public static async Task<FakeBank> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        var app = builder.Build();
        var bank = new FakeBank(app);
        app.MapGet("/v1/accounts", () => Results.Json(new[]
        {
            new
            {
                id = bank.CheckingId,
                number = "4819203746",
                kind = "checking",
                balanceCents = bank.BalanceCents,
                currency = "USD",
            },
        }));
        app.MapGet("/v1/accounts/{id:guid}/movements", (Guid id) =>
        {
            if (id != bank.CheckingId)
            {
                return Results.NotFound();
            }

            return Results.Json(new
            {
                items = new[]
                {
                    new
                    {
                        id = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaa1"),
                        occurredAt = bank.MovementAt,
                        kind = "debit",
                        amountCents = 5000,
                        counterparty = new { maskedHolder = "Br*** T.", accountLast4 = "2846" },
                        balanceAfterCents = 100000,
                        description = bank.MovementDescription,
                    },
                },
                page = 1,
                pageSize = 20,
                hasMore = false,
            });
        });
        app.MapGet("/v1/recipients/{accountNumber}", (string accountNumber) =>
        {
            bank.Lookups++;
            return Results.Json(new { accountNumber, maskedHolder = "Br*** T." });
        });
        app.MapPost("/v1/transfers", async (HttpRequest request) =>
        {
            var token = request.Headers.Authorization.ToString();
            var bearer = token.StartsWith("Bearer ", StringComparison.Ordinal) ? token["Bearer ".Length..] : token;
            var key = request.Headers["Idempotency-Key"].ToString();
            using var reader = new StreamReader(request.Body);
            var body = await reader.ReadToEndAsync();
            bank.Transfers.Add(new RecordedTransfer(key, bearer, body));
            if (bank.StepUpOnce && bank.Transfers.Count == 1)
            {
                var header = "Bearer error=\"insufficient_user_authentication\", error_description=\"Confirma tu identidad para esta transferencia.\", max_age=0";
                if (!bank.OmitStepUpId)
                {
                    header += ", step_up_id=\"" + ChallengeId.ToString("D") + "\"";
                }

                request.HttpContext.Response.Headers.WWWAuthenticate = header;
                return Results.Json(
                    new
                    {
                        type = "https://cryptolab.test/problems/step-up-required",
                        title = "Confirma tu identidad para esta transferencia.",
                        status = 401,
                    },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            return Results.Json(new
            {
                transferId = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbb1"),
                sourceAccountId = bank.CheckingId,
                destinationAccountNumber = "7350192846",
                amountCents = 5000,
                sourceBalanceAfterCents = 118456,
                createdAt = bank.MovementAt,
                kind = "third-party",
                stepUpUsed = bank.StepUpOnce,
            }, statusCode: StatusCodes.Status201Created);
        });
        await app.StartAsync();
        bank.BaseAddress = new Uri(app.Urls.Single().TrimEnd('/') + "/");
        return bank;
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    internal sealed record RecordedTransfer(string Key, string Token, string Body);
}
