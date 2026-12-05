// Host de la API para las pruebas de cuentas y transferencias (T13, T14).
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using CryptoLab.Api;
using CryptoLab.Api.Data;
using CryptoLab.Common;
using CryptoLab.Tests.Hosting;
using CryptoLab.Tests.Identity;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace CryptoLab.Tests.Api;

internal sealed class ApiFixture : IAsyncDisposable
{
    private readonly string dataDirectory;
    private readonly RSA rsa;
    private readonly RSA otherRsa;
    private readonly JsonWebTokenHandler handler = new();

    private ApiFixture(
        WebApplication app,
        string dataDirectory,
        RSA rsa,
        RSA otherRsa,
        CollectingLoggerProvider logs,
        TransferSqlCapture sql)
    {
        App = app;
        this.dataDirectory = dataDirectory;
        this.rsa = rsa;
        this.otherRsa = otherRsa;
        Logs = logs;
        Sql = sql;
        Key = new RsaSecurityKey(rsa) { KeyId = "test-signing" };
    }

    public WebApplication App { get; }

    public CollectingLoggerProvider Logs { get; }

    public RsaSecurityKey Key { get; }

    /// <summary>SQL corrido dentro de una transacción. Lo registran las pruebas de RS-28.</summary>
    public TransferSqlCapture Sql { get; }

    /// <summary>La subclase de prueba, para frenar el doble clic. En producción no existe.</summary>
    public PausableTransferInFlight InFlight =>
        (PausableTransferInFlight)App.Services.GetRequiredService<TransferInFlight>();

    public static Task<ApiFixture> StartAsync() => StartAsync(useLocalSigningKey: true);

    public static async Task<ApiFixture> StartAsync(
        bool useLocalSigningKey = true,
        MutableTimeProvider? clock = null,
        Action<Dictionary<string, string?>>? configureValues = null)
    {
        var rsa = RSA.Create(2048);
        var otherRsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "test-signing" };
        var logs = new CollectingLoggerProvider();
        var data = Path.Combine(Path.GetTempPath(), "cryptolab-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(data);
        var values = CryptoLabConfiguration.Valid();
        configureValues?.Invoke(values);
        values["ConnectionStrings:DefaultConnection"] = $"DataSource={Path.Combine(data, "api.db")}";
        var sql = new TransferSqlCapture();

        var app = CryptoLabApiHost.Create([], Configure, ConfigureServices);
        await app.StartAsync();
        return new ApiFixture(app, data, rsa, otherRsa, logs, sql);

        void Configure(WebApplicationBuilder builder)
        {
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Environment.EnvironmentName = Environments.Development;
            builder.UseComponentSettings(CryptoLabComponent.Api);
            builder.Logging.AddProvider(logs);
            CryptoLabConfiguration.Apply(builder, values);
            if (clock is not null)
            {
                // Antes de que el host añada el reloj del sistema (CryptoLabApiHost).
                builder.Services.AddSingleton<TimeProvider>(clock);
            }
        }

        void ConfigureServices(IServiceCollection services)
        {
            if (useLocalSigningKey)
            {
                ReplaceSigningKey(services);
            }

            // AddDbContext ya está. Esto solo añade el interceptor; no vuelve a elegir el proveedor.
            services.ConfigureDbContext<ApiDbContext>((_, options) => options.AddInterceptors(sql));
            // La de producción se registró antes. Esta es la que resuelve el contenedor.
            services.AddSingleton<TransferInFlight, PausableTransferInFlight>();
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

    public Account AddAccount(string subject, string kind, long balanceCents, string holderName = "")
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
            HolderName = holderName,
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

    public async Task<IReadOnlyList<AuditEvent>> AuditEventsAsync()
    {
        await using var scope = App.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<ApiDbContext>();
        return await database.AuditEvents.OrderBy(item => item.Id).ToListAsync();
    }

    public int CountTransfers()
    {
        using var scope = App.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApiDbContext>();
        return database.Transfers.Count();
    }

    public int CountIdempotency()
    {
        using var scope = App.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApiDbContext>();
        return database.IdempotencyRecords.Count();
    }

    public int CountStepUpChallenges()
    {
        using var scope = App.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApiDbContext>();
        return database.StepUpChallenges.Count();
    }

    public int CountStepUpConsumptions()
    {
        using var scope = App.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApiDbContext>();
        return database.StepUpConsumptions.Count();
    }

    public int CountMovements(Guid accountId)
    {
        using var scope = App.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApiDbContext>();
        return database.Movements.Count(movement => movement.AccountId == accountId);
    }

    public Movement FindMovement(Guid movementId)
    {
        using var scope = App.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApiDbContext>();
        return database.Movements.Single(movement => movement.Id == movementId);
    }

    public HttpClient Client(string subject, long? authTimeUnixSeconds = null, Guid? stepUpId = null)
    {
        var client = ClientWithoutToken();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            Token(subject, ApiAuthentication.AccessTokenType, authTimeUnixSeconds, stepUpId));
        return client;
    }

    public HttpClient ClientWithoutToken() => new() { BaseAddress = new Uri(App.Urls.First()) };

    public string Token(string subject, string tokenType, long? authTimeUnixSeconds = null, Guid? stepUpId = null) =>
        handler.CreateToken(Descriptor(subject, tokenType, authTimeUnixSeconds, stepUpId));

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

    private SecurityTokenDescriptor Descriptor(string subject, string tokenType, long? authTimeUnixSeconds = null, Guid? stepUpId = null)
    {
        var now = DateTime.UtcNow;
        var claims = new Dictionary<string, object>
        {
            ["scope"] = "openid " + ApiAuthentication.Scope,
        };
        if (authTimeUnixSeconds is long authTime)
        {
            // El mismo claim entero que OpenIddict pone en el access token (POC 0001).
            claims["auth_time"] = authTime;
        }

        if (stepUpId is Guid id)
        {
            claims[StepUpBinding.ParameterName] = StepUpBinding.Format(id);
        }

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
            Claims = claims,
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
