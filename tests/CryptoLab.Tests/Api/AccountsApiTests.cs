// Cuentas, historial y rechazo de tokens en la API (T13).
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using CryptoLab.Api;
using CryptoLab.Api.Data;
using CryptoLab.Tests.Hosting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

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

    private sealed class ApiFixture : IAsyncDisposable
    {
        private readonly string dataDirectory;
        private readonly RSA rsa;
        private readonly RSA otherRsa;
        private readonly JsonWebTokenHandler handler = new();

        private ApiFixture(WebApplication app, string dataDirectory, RSA rsa, RSA otherRsa, CollectingLoggerProvider logs)
        {
            App = app;
            this.dataDirectory = dataDirectory;
            this.rsa = rsa;
            this.otherRsa = otherRsa;
            Logs = logs;
            Key = new RsaSecurityKey(rsa) { KeyId = "test-signing" };
        }

        public WebApplication App { get; }

        public CollectingLoggerProvider Logs { get; }

        public RsaSecurityKey Key { get; }

        public static Task<ApiFixture> StartAsync() => StartAsync(useLocalSigningKey: true);

        public static async Task<ApiFixture> StartAsync(bool useLocalSigningKey)
        {
            var rsa = RSA.Create(2048);
            var otherRsa = RSA.Create(2048);
            var key = new RsaSecurityKey(rsa) { KeyId = "test-signing" };
            var logs = new CollectingLoggerProvider();
            var data = Path.Combine(Path.GetTempPath(), "cryptolab-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(data);
            var values = CryptoLabConfiguration.Valid();
            values["ConnectionStrings:DefaultConnection"] = $"DataSource={Path.Combine(data, "api.db")}";

            var app = CryptoLabApiHost.Create([], Configure, useLocalSigningKey ? ReplaceSigningKey : null);
            await app.StartAsync();
            return new ApiFixture(app, data, rsa, otherRsa, logs);

            void Configure(WebApplicationBuilder builder)
            {
                builder.WebHost.UseUrls("http://127.0.0.1:0");
                builder.Environment.EnvironmentName = Environments.Development;
                builder.Logging.AddProvider(logs);
                CryptoLabConfiguration.Apply(builder, values);
            }

            void ReplaceSigningKey(IServiceCollection services)
            {
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    // La prueba no llama a localhost:7101. La clave es la de este proceso;
                    // en la aplicación la trae la metadata del emisor.
                    var configuration = new OpenIdConnectConfiguration { Issuer = ApiAuthentication.Authority };
                    configuration.SigningKeys.Add(key);
                    options.Authority = null;
                    options.ConfigurationManager = null;
                    options.Configuration = configuration;
                    options.TokenValidationParameters.ValidIssuer = ApiAuthentication.Authority;
                    options.TokenValidationParameters.ValidateIssuer = true;
                    options.TokenValidationParameters.IssuerSigningKey = key;
                });
            }
        }

        public Account AddAccount(string subject, string kind, long balanceCents)
        {
            using var scope = App.Services.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<ApiDbContext>();
            var account = new Account
            {
                Id = Guid.NewGuid(),
                OwnerSubject = subject,
                Number = AccountNumbers.Create(),
                Kind = kind,
                BalanceCents = balanceCents,
            };
            database.Accounts.Add(account);
            database.SaveChanges();
            return account;
        }

        public Movement AddMovement(Guid accountId, DateTimeOffset occurredAt, long amountCents)
        {
            using var scope = App.Services.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<ApiDbContext>();
            var movement = new Movement
            {
                Id = Guid.NewGuid(),
                AccountId = accountId,
                OccurredAt = occurredAt,
                Kind = Movement.Debit,
                AmountCents = amountCents,
                CounterpartyMaskedHolder = "Br*** T.",
                CounterpartyAccountLast4 = "2342",
                BalanceAfterCents = 1_000,
                Description = "Almuerzo",
            };
            database.Movements.Add(movement);
            database.SaveChanges();
            return movement;
        }

        public long Balance(Guid accountId)
        {
            using var scope = App.Services.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<ApiDbContext>();
            return database.Accounts.Single(account => account.Id == accountId).BalanceCents;
        }

        public Movement FindMovement(Guid movementId)
        {
            using var scope = App.Services.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<ApiDbContext>();
            return database.Movements.Single(movement => movement.Id == movementId);
        }

        public HttpClient Client(string subject)
        {
            var client = ClientWithoutToken();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(subject, ApiAuthentication.AccessTokenType));
            return client;
        }

        public HttpClient ClientWithoutToken() => new() { BaseAddress = new Uri(App.Urls.First()) };

        public string Token(string subject, string tokenType) =>
            handler.CreateToken(Descriptor(subject, tokenType));

        public string InvalidToken(string kind, string subject) => kind switch
        {
            "expired" => handler.CreateToken(Expired(subject)),
            "other-issuer" => handler.CreateToken(With(subject, descriptor => descriptor.Issuer = "https://evil.example/")),
            "other-audience" => handler.CreateToken(With(subject, descriptor =>
            {
                descriptor.Audience = "cryptolab-web";
                descriptor.TokenType = "JWT";
            })),
            "identity-token-type" => handler.CreateToken(With(subject, descriptor => descriptor.TokenType = "JWT")),
            "long-identity-type" => handler.CreateToken(With(subject, descriptor => descriptor.TokenType = "application/jwt")),
            "missing-scope" => handler.CreateToken(With(subject, descriptor =>
            {
                descriptor.Claims = new Dictionary<string, object> { ["scope"] = "openid" };
            })),
            "altered-signature" => Alter(Token(subject, ApiAuthentication.AccessTokenType)),
            "algorithm-none" => Unsigned(subject),
            "other-signing-key" => handler.CreateToken(With(subject, descriptor =>
            {
                descriptor.SigningCredentials = new SigningCredentials(
                    new RsaSecurityKey(otherRsa),
                    SecurityAlgorithms.RsaSha256);
            })),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

        public async ValueTask DisposeAsync()
        {
            await App.DisposeAsync();
            rsa.Dispose();
            otherRsa.Dispose();
            if (Directory.Exists(dataDirectory))
            {
                Directory.Delete(dataDirectory, recursive: true);
            }
        }

        private SecurityTokenDescriptor Descriptor(string subject, string tokenType)
        {
            var now = DateTime.UtcNow;
            return new SecurityTokenDescriptor
            {
                Issuer = ApiAuthentication.Authority,
                Audience = ApiAuthentication.Audience,
                NotBefore = now.AddMinutes(-1),
                Expires = now.AddMinutes(5),
                IssuedAt = now.AddMinutes(-1),
                SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.RsaSha256),
                TokenType = tokenType,
                Subject = new ClaimsIdentity([new Claim("sub", subject)]),
                Claims = new Dictionary<string, object>
                {
                    ["scope"] = "openid " + ApiAuthentication.Scope,
                },
            };
        }

        private SecurityTokenDescriptor With(string subject, Action<SecurityTokenDescriptor> change)
        {
            var descriptor = Descriptor(subject, ApiAuthentication.AccessTokenType);
            change(descriptor);
            return descriptor;
        }

        private SecurityTokenDescriptor Expired(string subject)
        {
            // US-18 ❌10. Vencido hace 1 minuto: con el margen de 30 segundos se rechaza.
            // Con los 5 minutos de fábrica (TokenValidationParameters.DefaultClockSkew) todavía entraría.
            var descriptor = Descriptor(subject, ApiAuthentication.AccessTokenType);
            var now = DateTime.UtcNow;
            descriptor.IssuedAt = now.AddMinutes(-2);
            descriptor.NotBefore = now.AddMinutes(-2);
            descriptor.Expires = now.AddMinutes(-1);
            return descriptor;
        }

        private static string Alter(string token)
        {
            var last = token[^1] == 'a' ? 'b' : 'a';
            return token[..^1] + last;
        }

        private static string Unsigned(string subject)
        {
            var exp = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
            var header = Base64UrlEncoder.Encode("""{"alg":"none","typ":"at+jwt"}""");
            var payload = Base64UrlEncoder.Encode(
                $$"""{"sub":"{{subject}}","scope":"openid cryptolab_api","iss":"{{ApiAuthentication.Authority}}","aud":"{{ApiAuthentication.Audience}}","exp":{{exp}},"nbf":{{exp - 30}}}""");
            return header + "." + payload + ".";
        }
    }
}
