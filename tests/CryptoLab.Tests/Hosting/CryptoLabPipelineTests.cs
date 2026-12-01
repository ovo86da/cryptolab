// Página de error genérica, cabeceras anti-enmarcado y anillo efímero (T03).
using System.Net;
using System.Security.Claims;
using CryptoLab.Common;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;

namespace CryptoLab.Tests.Hosting;

public class CryptoLabPipelineTests
{
    [Theory]
    [InlineData(CryptoLabComponent.Identity)]
    [InlineData(CryptoLabComponent.Web)]
    [InlineData(CryptoLabComponent.Api)]
    public async Task Response_IncludesFrameAncestorsAndDeny(CryptoLabComponent component)
    {
        // RS-54: Content-Security-Policy frame-ancestors 'none' y X-Frame-Options DENY.
        using var keys = KeyDirectory();
        var logs = new CollectingLoggerProvider();
        await using var app = await StartedHost.StartAsync(component, logs, keys.Path);
        using var client = Client(app);

        var response = await client.GetAsync("/");

        Assert.Equal(CryptoLabHeaders.ContentSecurityPolicy, response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal(CryptoLabHeaders.FrameOptions, response.Headers.GetValues("X-Frame-Options").Single());
    }

    [Theory]
    [InlineData(CryptoLabComponent.Identity)]
    [InlineData(CryptoLabComponent.Web)]
    public async Task Throw_Development_ReturnsGenericPageWithCorrelationIdAndLogsTheTrace(CryptoLabComponent component)
    {
        // US-21 ❌7: en Development, como en la demostración, una excepción no devuelve la
        // traza ni el mensaje interno. La página trae el id de correlación y el log, la traza.
        using var keys = KeyDirectory();
        var logs = new CollectingLoggerProvider();
        const string correlationId = "correlacion-us21-7";
        await using var app = await StartedHost.StartAsync(component, logs, keys.Path, values =>
        {
            values["CryptoLab:ThrowOnPath"] = "/throw";
        });
        using var client = Client(app);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/throw");
        request.Headers.TryAddWithoutValidation(CorrelationIds.HeaderName, correlationId);

        var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains(correlationId, body, StringComparison.Ordinal);
        Assert.Contains("Id de correlación", body, StringComparison.Ordinal);
        Assert.DoesNotContain(CryptoLabExceptionHandler.TestExceptionMarker, body, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", body, StringComparison.Ordinal);
        Assert.Equal(correlationId, response.Headers.GetValues(CorrelationIds.HeaderName).Single());
        var log = string.Join('\n', logs.Messages);
        Assert.Contains(CryptoLabExceptionHandler.TestExceptionMarker, log, StringComparison.Ordinal);
        Assert.Contains(correlationId, log, StringComparison.Ordinal);
        Assert.Contains("at ", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Throw_ApiInDevelopment_ReturnsProblemWithoutTheTrace()
    {
        // US-21 ❌7, lado de la API: el mismo fallo sale como ProblemDetails, con el id de
        // correlación y sin el detalle interno (RS-56).
        var logs = new CollectingLoggerProvider();
        const string correlationId = "correlacion-api-us21-7";
        await using var app = await StartedHost.StartAsync(CryptoLabComponent.Api, logs, keysPath: null, values =>
        {
            values["CryptoLab:ThrowOnPath"] = "/throw";
        });
        using var client = Client(app);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/throw");
        request.Headers.TryAddWithoutValidation(CorrelationIds.HeaderName, correlationId);

        var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(correlationId, body, StringComparison.Ordinal);
        Assert.Contains("correlationId", body, StringComparison.Ordinal);
        Assert.DoesNotContain(CryptoLabExceptionHandler.TestExceptionMarker, body, StringComparison.Ordinal);
        Assert.Equal(CryptoLabHeaders.ContentSecurityPolicy, response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal(CryptoLabHeaders.FrameOptions, response.Headers.GetValues("X-Frame-Options").Single());
        var log = string.Join('\n', logs.Messages);
        Assert.Contains(CryptoLabExceptionHandler.TestExceptionMarker, log, StringComparison.Ordinal);
        Assert.Contains(correlationId, log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Home_DoesNotReferenceExternalFontsOrCdn()
    {
        // RNF-11: la página no pide fuentes ni bibliotecas a un CDN. Bootstrap va en wwwroot.
        using var keys = KeyDirectory();
        var logs = new CollectingLoggerProvider();
        await using var app = await StartedHost.StartAsync(CryptoLabComponent.Web, logs, keys.Path);
        using var client = Client(app);

        var body = await client.GetStringAsync("/");

        Assert.DoesNotContain("fonts.googleapis.com", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cdn.jsdelivr.net", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("unpkg.com", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EphemeralProtector_CookiePurposeRoundTripsAndDoesNotWriteKeys()
    {
        // Por verificar de T03: el anillo efímero con nombre de aplicación cifra y descifra
        // el propósito que usa la cookie de autenticación, y el arranque no deja un key-*.xml.
        var before = DataProtectionKeyFiles();
        using var keys = KeyDirectory();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        CryptoLabConfiguration.Apply(builder, CryptoLabConfiguration.Valid(keys.Path));
        builder.AddCryptoLab(CryptoLabComponent.Identity);
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        builder.SealCryptoLab(CryptoLabComponent.Identity);
        builder.Services.AddAuthorization();
        await using var app = builder.Build();
        app.UseCryptoLab(CryptoLabComponent.Identity);
        app.UseAuthentication();
        app.MapGet("/login", async (HttpContext context) =>
        {
            var identity = new ClaimsIdentity(
                [new Claim("sub", "ana")],
                CookieAuthenticationDefaults.AuthenticationScheme);
            await context.SignInAsync(new ClaimsPrincipal(identity));
            return Results.Text("ok");
        });
        app.MapGet("/me", (HttpContext context) =>
            context.User.Identity?.IsAuthenticated == true
                ? Results.Text(context.User.FindFirst("sub")!.Value)
                : Results.Unauthorized());
        await app.StartAsync();
        using var handler = new HttpClientHandler { UseCookies = true, CookieContainer = new System.Net.CookieContainer() };
        using var client = new HttpClient(handler) { BaseAddress = new Uri(app.Urls.First()) };

        var login = await client.GetAsync("/login");
        var me = await client.GetAsync("/me");

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal("ana", await me.Content.ReadAsStringAsync());
        Assert.Equal(before, DataProtectionKeyFiles());

        var provider = app.Services.GetRequiredService<IDataProtectionProvider>();
        var other = new ApplicationNamedEphemeralDataProtectionProvider(
            new EphemeralDataProtectionProvider(),
            CryptoLabComponent.Web.ApplicationName());
        var payload = provider.CreateProtector("proposito").Protect("dato"u8.ToArray());
        Assert.ThrowsAny<Exception>(() => other.CreateProtector("proposito").Unprotect(payload));
    }

    private static Tool.TempDirectory KeyDirectory()
    {
        var temp = new Tool.TempDirectory();
        var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        foreach (var name in new[] { CryptoLabStartup.MasterKeyFileName, CryptoLabStartup.PepperKeyFileName })
        {
            var path = Path.Combine(temp.Path, name);
            File.WriteAllText(path, "clave-ficticia");
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, mode);
            }
        }

        return temp;
    }

    private static HttpClient Client(WebApplication app) =>
        new() { BaseAddress = new Uri(app.Urls.First()) };

    private static HashSet<string> DataProtectionKeyFiles()
    {
        var roots = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ASP.NET", "DataProtection-Keys"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".aspnet", "DataProtection-Keys"),
        };
        var files = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in roots)
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(root, "key-*.xml"))
            {
                files.Add(file);
            }
        }

        return files;
    }
}
