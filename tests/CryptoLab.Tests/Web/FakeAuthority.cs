// Servidor OIDC mínimo para las pruebas de la BFF. No es el servidor de identidad:
// firma ID tokens y anota revocaciones y renovaciones (T17).
using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace CryptoLab.Tests.Web;

internal sealed class FakeAuthority : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly RSA _rsa;
    private readonly RsaSecurityKey _key;
    private readonly Dictionary<string, string> _nonces = new(StringComparer.Ordinal);

    private FakeAuthority(WebApplication app, RSA rsa, RsaSecurityKey key)
    {
        _app = app;
        _rsa = rsa;
        _key = key;
    }

    public string Issuer { get; private set; } = "";

    public string MetadataAddress => Issuer + "/.well-known/openid-configuration";

    public int RefreshCalls { get; private set; }

    public int RevokeCalls { get; private set; }

    public string? LastRevokedToken { get; private set; }

    public string? LastClientSecret { get; private set; }

    public string? LastCodeSubject { get; private set; }

    public string? LastIssuedAccessToken { get; private set; }

    public string? LastIssuedRefreshToken { get; private set; }

    public bool RefreshReturnsInvalidGrant { get; set; }

    /// <summary>
    /// <c>auth_time</c> del ID token de una renovación exitosa. Si es null, usa el reloj
    /// del sistema: así una prueba puede traer uno distinto del que ya tiene la sesión.
    /// </summary>
    public long? RefreshAuthTime { get; set; }

    public int RevokeStatus { get; set; } = StatusCodes.Status500InternalServerError;

    public string CodeSubject { get; set; } = "bruno";

    /// <summary>Query de la última <c>/connect/authorize</c>, para ver <c>prompt</c> y <c>max_age</c>.</summary>
    public string? LastAuthorizeQuery { get; private set; }

    public static async Task<FakeAuthority> StartAsync()
    {
        var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "fake" };
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("https://127.0.0.1:0");
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        var app = builder.Build();
        var authority = new FakeAuthority(app, rsa, key);
        app.MapGet("/.well-known/openid-configuration", () => Results.Json(new
        {
            issuer = authority.Issuer,
            authorization_endpoint = authority.Issuer + "/connect/authorize",
            token_endpoint = authority.Issuer + "/connect/token",
            revocation_endpoint = authority.Issuer + "/connect/revoke",
            end_session_endpoint = authority.Issuer + "/connect/endsession",
            jwks_uri = authority.Issuer + "/.well-known/jwks",
            response_types_supported = new[] { "code" },
            subject_types_supported = new[] { "public" },
            id_token_signing_alg_values_supported = new[] { "RS256" },
        }));
        app.MapGet("/.well-known/jwks", () =>
        {
            var parameters = authority._rsa.ExportParameters(false);
            return Results.Json(new
            {
                keys = new[]
                {
                    new
                    {
                        kty = "RSA",
                        use = "sig",
                        alg = "RS256",
                        kid = "fake",
                        n = Base64UrlEncoder.Encode(parameters.Modulus),
                        e = Base64UrlEncoder.Encode(parameters.Exponent),
                    },
                },
            });
        });
        app.MapGet("/connect/authorize", (HttpRequest request) =>
        {
            authority.LastAuthorizeQuery = request.QueryString.Value;
            var code = Guid.NewGuid().ToString("N");
            authority._nonces[code] = request.Query["nonce"].ToString();
            var location = QueryHelpers.AddQueryString(request.Query["redirect_uri"].ToString(), new Dictionary<string, string?>
            {
                ["code"] = code,
                ["state"] = request.Query["state"].ToString(),
            });
            return Results.Redirect(location);
        });
        app.MapPost("/connect/token", async (HttpRequest request) =>
        {
            var form = await request.ReadFormAsync();
            if (form["grant_type"] == "refresh_token")
            {
                authority.RefreshCalls++;
                if (authority.RefreshReturnsInvalidGrant)
                {
                    return Results.Json(new { error = "invalid_grant" }, statusCode: StatusCodes.Status400BadRequest);
                }

                var authTime = authority.RefreshAuthTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var idToken = authority.CreateIdToken("ana", nonce: null, authTime);
                return Results.Json(new Dictionary<string, object>
                {
                    ["access_token"] = "access-refrescado",
                    ["id_token"] = idToken,
                    ["refresh_token"] = "refresh-refrescado",
                    ["token_type"] = "Bearer",
                    ["expires_in"] = 3600,
                });
            }

            var code = form["code"].ToString();
            if (!authority._nonces.Remove(code, out var nonce))
            {
                return Results.Json(new { error = "invalid_grant" }, statusCode: StatusCodes.Status400BadRequest);
            }

            authority.LastCodeSubject = authority.CodeSubject;
            authority.LastIssuedAccessToken = "access-del-callback";
            authority.LastIssuedRefreshToken = "refresh-del-callback";
            var issued = authority.CreateIdToken(authority.CodeSubject, nonce, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            return Results.Json(new Dictionary<string, object>
            {
                ["access_token"] = authority.LastIssuedAccessToken,
                ["id_token"] = issued,
                ["refresh_token"] = authority.LastIssuedRefreshToken,
                ["token_type"] = "Bearer",
                ["expires_in"] = 60,
            });
        });
        app.MapPost("/connect/revoke", async (HttpRequest request) =>
        {
            var form = await request.ReadFormAsync();
            authority.RevokeCalls++;
            authority.LastRevokedToken = form["token"].ToString();
            authority.LastClientSecret = form["client_secret"].ToString();
            if (authority.RevokeStatus == StatusCodes.Status200OK)
            {
                return Results.Ok();
            }

            return Results.Json(new { error = "server_error" }, statusCode: authority.RevokeStatus);
        });
        app.MapGet("/connect/endsession", () => Results.NoContent());
        await app.StartAsync();
        authority.Issuer = app.Urls.Single().TrimEnd('/');
        return authority;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        _rsa.Dispose();
    }

    private string CreateIdToken(string subject, string? nonce, long authTime)
    {
        var now = DateTime.UtcNow;
        var claims = new Dictionary<string, object>
        {
            ["sub"] = subject,
            ["auth_time"] = authTime,
        };
        if (!string.IsNullOrEmpty(nonce))
        {
            claims["nonce"] = nonce;
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = CryptoLab.Web.WebSession.ClientId,
            NotBefore = now.AddMinutes(-1),
            Expires = now.AddMinutes(5),
            IssuedAt = now,
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256),
            Claims = claims,
        };
        return new Microsoft.IdentityModel.JsonWebTokens.JsonWebTokenHandler().CreateToken(descriptor);
    }
}
