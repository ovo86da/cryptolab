// Cuentas, historial y rechazo de tokens en la API (T13).
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CryptoLab.Api;
using CryptoLab.Api.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace CryptoLab.Tests.Api;

public class AccountsApiTests
{
    private const string Ana = "ana-subject";
    private const string Bruno = "bruno-subject";

    [Fact]
    public async Task JwtBearer_MatchesTheContract()
    {
        // oidc-client-registration.md §5. ValidTypes no viene puesto: sin esta lista el handler
        // acepta cualquier typ, incluido el JWT del ID token (TokenValidationParameters).
        await using var fixture = await ApiFixture.StartAsync(useLocalSigningKey: false);
        var options = fixture.App.Services
            .GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        Assert.Equal(ApiAuthentication.Authority, options.Authority);
        Assert.Equal(ApiAuthentication.Audience, options.Audience);
        Assert.True(options.RequireHttpsMetadata);
        Assert.False(options.MapInboundClaims);
        Assert.Equal(
            [ApiAuthentication.AccessTokenType, ApiAuthentication.AccessTokenMediaType],
            options.TokenValidationParameters.ValidTypes);
        Assert.Equal([SecurityAlgorithms.RsaSha256], options.TokenValidationParameters.ValidAlgorithms);
        Assert.True(options.TokenValidationParameters.RequireSignedTokens);
        Assert.Equal(TimeSpan.FromSeconds(30), options.TokenValidationParameters.ClockSkew);
    }

    [Fact]
    public async Task ListAccounts_OwnToken_ReturnsOnlyThatOwnersAccounts()
    {
        // RF-25: ana ve sus dos cuentas. La de bruno no aparece aunque comparten la base (RS-25).
        await using var fixture = await ApiFixture.StartAsync();
        var anaChecking = fixture.AddAccount(Ana, Account.Checking, 1_500_000);
        var anaSavings = fixture.AddAccount(Ana, Account.Savings, 500_000);
        var brunoChecking = fixture.AddAccount(Bruno, Account.Checking, 80_000);

        using var client = fixture.Client(Ana);
        var accounts = await client.GetFromJsonAsync<List<AccountResponse>>("/v1/accounts");

        Assert.NotNull(accounts);
        Assert.Equal(
            [anaChecking.Id, anaSavings.Id],
            accounts.OrderBy(account => account.Kind).Select(account => account.Id));
        Assert.Equal(1_500_000, accounts.Single(account => account.Id == anaChecking.Id).BalanceCents);
        Assert.Equal("USD", accounts[0].Currency);
        Assert.DoesNotContain(accounts, account => account.Id == brunoChecking.Id);
        Assert.DoesNotContain(accounts, account => account.Number == brunoChecking.Number);
    }

    [Fact]
    public async Task ListMovements_OwnAccount_IsNewestFirstAndPaged()
    {
        // RF-30: del más reciente al más antiguo, de a 2, con hasMore en la primera página.
        await using var fixture = await ApiFixture.StartAsync();
        var account = fixture.AddAccount(Ana, Account.Checking, 1_500_000);
        var origin = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        fixture.AddMovement(account.Id, origin, 100);
        fixture.AddMovement(account.Id, origin.AddMinutes(1), 200);
        var newest = fixture.AddMovement(account.Id, origin.AddMinutes(2), 300);

        using var client = fixture.Client(Ana);
        var first = await client.GetFromJsonAsync<MovementPageResponse>(
            $"/v1/accounts/{account.Id}/movements?page=1&pageSize=2");
        var second = await client.GetFromJsonAsync<MovementPageResponse>(
            $"/v1/accounts/{account.Id}/movements?page=2&pageSize=2");

        Assert.NotNull(first);
        Assert.Equal([300L, 200L], first.Items.Select(item => item.AmountCents));
        Assert.Equal(newest.Id, first.Items[0].Id);
        Assert.True(first.HasMore);
        Assert.Equal("Br*** T.", first.Items[0].Counterparty.MaskedHolder);
        Assert.Equal("2342", first.Items[0].Counterparty.AccountLast4);
        Assert.NotNull(second);
        Assert.Equal([100L], second.Items.Select(item => item.AmountCents));
        Assert.False(second.HasMore);
    }

    [Fact]
    public async Task ListMovements_PageOutOfRange_Returns400()
    {
        // El contrato limita page a partir de 1 y pageSize a 50. Un tamaño mayor no se acepta.
        await using var fixture = await ApiFixture.StartAsync();
        var account = fixture.AddAccount(Ana, Account.Checking, 1_500_000);
        using var client = fixture.Client(Ana);

        var response = await client.GetAsync($"/v1/accounts/{account.Id}/movements?pageSize=51");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ApiProblems.ValidationType, await ProblemType(response));
    }

    [Fact]
    public async Task ListMovements_ForeignAccount_Returns404LikeAMissingOne()
    {
        // US-16 ❌3: ana pide el historial de bruno. El 404 es el mismo que el de un id que no existe,
        // para no confirmar que la cuenta está (RS-30).
        await using var fixture = await ApiFixture.StartAsync();
        var bruno = fixture.AddAccount(Bruno, Account.Checking, 80_000);
        var movement = fixture.AddMovement(bruno.Id, DateTimeOffset.UnixEpoch, 500);
        using var client = fixture.Client(Ana);

        var foreign = await client.GetAsync($"/v1/accounts/{bruno.Id}/movements");
        var missing = await client.GetAsync($"/v1/accounts/{Guid.NewGuid()}/movements");
        var foreignBody = await foreign.Content.ReadAsStringAsync();
        var missingBody = await missing.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(ProblemShape(missingBody), ProblemShape(foreignBody));
        Assert.Equal(ApiProblems.NotFoundType, ProblemShape(foreignBody).Type);
        Assert.DoesNotContain(bruno.Number, foreignBody, StringComparison.Ordinal);
        Assert.DoesNotContain(movement.Id.ToString(), foreignBody, StringComparison.Ordinal);
        Assert.DoesNotContain("403", foreignBody, StringComparison.Ordinal);
        Assert.Equal(80_000, fixture.Balance(bruno.Id));
    }

    [Fact]
    public async Task MovementUpdateOrDelete_AnyVerb_DoesNotExistAndLeavesTheRow()
    {
        // US-16 ❌4: una petición directa para cambiar el monto o borrar el cargo no tiene operación (RS-30).
        await using var fixture = await ApiFixture.StartAsync();
        var account = fixture.AddAccount(Ana, Account.Checking, 1_500_000);
        var movement = fixture.AddMovement(account.Id, DateTimeOffset.UnixEpoch, 500);
        using var client = fixture.Client(Ana);
        string[] paths =
        [
            $"/v1/accounts/{account.Id}/movements/{movement.Id}",
            $"/v1/accounts/{account.Id}/movements",
        ];
        HttpMethod[] methods = [HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete, HttpMethod.Post];

        foreach (var path in paths)
        {
            foreach (var method in methods)
            {
                using var request = new HttpRequestMessage(method, path)
                {
                    Content = JsonContent.Create(new { amountCents = 1, kind = "credit", description = "alterado" }),
                };
                var response = await client.SendAsync(request);
                Assert.True(
                    response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed,
                    $"{method} {path} respondió {(int)response.StatusCode}");
            }
        }

        var stored = fixture.FindMovement(movement.Id);
        Assert.Equal(500, stored.AmountCents);
        Assert.Equal(Movement.Debit, stored.Kind);
        Assert.Equal("Almuerzo", stored.Description);
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("other-issuer")]
    [InlineData("other-audience")]
    [InlineData("identity-token-type")]
    [InlineData("long-identity-type")]
    [InlineData("missing-scope")]
    [InlineData("altered-signature")]
    [InlineData("algorithm-none")]
    [InlineData("other-signing-key")]
    public async Task InvalidToken_DoesNotReturnAccounts(string kind)
    {
        // US-18 ❌10: vencido, otro emisor, otra audiencia (también un ID token), sin el scope,
        // firma alterada o alg none. La API responde 401 y no muestra saldos.
        // typ JWT se rechaza aunque la audiencia sea la de la API: ValidTypes no incluye JWT
        // (TokenValidationParameters, por defecto null). application/jwt es la forma larga del ID token.
        await using var fixture = await ApiFixture.StartAsync();
        var account = fixture.AddAccount(Ana, Account.Checking, 1_500_000);
        using var client = fixture.ClientWithoutToken();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fixture.InvalidToken(kind, Ana));

        var response = await client.GetAsync("/v1/accounts");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(ApiProblems.UnauthorizedType, ProblemShape(body).Type);
        using (var unauthorized = JsonDocument.Parse(body))
        {
            Assert.False(string.IsNullOrEmpty(unauthorized.RootElement.GetProperty("correlationId").GetString()));
        }
        Assert.Equal("Bearer error=\"invalid_token\"", response.Headers.WwwAuthenticate.Single().ToString());
        Assert.DoesNotContain(account.Number, body, StringComparison.Ordinal);
        Assert.DoesNotContain("1500000", body, StringComparison.Ordinal);
        Assert.DoesNotContain("IDX", body, StringComparison.Ordinal);
        Assert.DoesNotContain("SecurityToken", body, StringComparison.Ordinal);
        Assert.Equal(1_500_000, fixture.Balance(account.Id));
        // El access token es un secreto (RS-39). El log no debe copiarlo.
        Assert.DoesNotContain(fixture.Logs.Messages, message => message.Contains("eyJ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MissingToken_DoesNotReturnAccounts()
    {
        // US-18 ❌10: sin access token la API no devuelve cuentas.
        await using var fixture = await ApiFixture.StartAsync();
        var account = fixture.AddAccount(Ana, Account.Checking, 1_500_000);
        using var client = fixture.ClientWithoutToken();

        var response = await client.GetAsync("/v1/accounts");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(ApiProblems.UnauthorizedType, ProblemShape(body).Type);
        using (var unauthorized = JsonDocument.Parse(body))
        {
            Assert.False(string.IsNullOrEmpty(unauthorized.RootElement.GetProperty("correlationId").GetString()));
        }
        Assert.DoesNotContain(account.Number, body, StringComparison.Ordinal);
        Assert.Equal(1_500_000, fixture.Balance(account.Id));
    }

    [Fact]
    public async Task AccessTokenMediaType_IsAccepted()
    {
        // OpenIddict trata application/at+jwt como access token (la forma larga de at+jwt).
        // No es un ID token: typ JWT sí se rechaza en InvalidToken_DoesNotReturnAccounts.
        await using var fixture = await ApiFixture.StartAsync();
        fixture.AddAccount(Ana, Account.Checking, 1_500_000);
        using var client = fixture.ClientWithoutToken();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            fixture.Token(Ana, ApiAuthentication.AccessTokenMediaType));

        var response = await client.GetAsync("/v1/accounts");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<string> ProblemType(HttpResponseMessage response) =>
        ProblemShape(await response.Content.ReadAsStringAsync()).Type;

    private static (string Type, string Title, int Status) ProblemShape(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        return (
            root.GetProperty("type").GetString()!,
            root.GetProperty("title").GetString()!,
            root.GetProperty("status").GetInt32());
    }
}
