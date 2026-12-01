// Página de error genérica, cabeceras anti-enmarcado y anillo en memoria (T03).
using System.Net;
using System.Security.Claims;
using CryptoLab.Common;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace CryptoLab.Tests.Hosting;

public class CryptoLabPipelineTests
{
    private const string ExceptionMarker = "detalle-interno-no-mostrar";
    private const string ClientCorrelationId = "id-elegido-por-el-cliente";

    [Theory]
    [InlineData(CryptoLabComponent.Identity)]
    [InlineData(CryptoLabComponent.Web)]
    [InlineData(CryptoLabComponent.Api)]
    public async Task Response_IncludesFrameAncestorsAndDeny(CryptoLabComponent component)
    {
        // RS-54: Content-Security-Policy frame-ancestors 'none' y X-Frame-Options DENY.
        using var keys = KeyDirectory();
        var logs = new CollectingLoggerProvider();
        await using var host = await StartedHost.StartAsync(component, logs, keys.Path);
        using var client = Client(host.App);

        var response = await client.GetAsync("/");

        AssertFraming(response);
    }

    [Theory]
    [InlineData(CryptoLabComponent.Identity)]
    [InlineData(CryptoLabComponent.Web)]
    public async Task Throw_Development_ReturnsGenericPageWithServerCorrelationId(CryptoLabComponent component)
    {
        // US-21 ❌7: en Development, como en la demostración, una excepción no devuelve la
        // traza ni el mensaje interno. El id de correlación lo genera el servidor; uno enviado
        // por el cliente no se usa. La página de error también niega el enmarcado (RS-54).
        using var keys = KeyDirectory();
        var logs = new CollectingLoggerProvider();
        await using var host = await StartedHost.StartAsync(component, logs, keys.Path, map: MapThrow);
        using var client = Client(host.App);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/throw");
        request.Headers.TryAddWithoutValidation(CryptoLabHeaders.CorrelationHeaderName, ClientCorrelationId);

        var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        var serverId = response.Headers.GetValues(CryptoLabHeaders.CorrelationHeaderName).Single();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.NotEqual(ClientCorrelationId, serverId);
        Assert.Contains(serverId, body, StringComparison.Ordinal);
        Assert.Contains("Id de correlación", body, StringComparison.Ordinal);
        Assert.DoesNotContain(ClientCorrelationId, body, StringComparison.Ordinal);
        Assert.DoesNotContain(ExceptionMarker, body, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", body, StringComparison.Ordinal);
        AssertFraming(response);
        var log = string.Join('\n', logs.Messages);
        Assert.Contains(ExceptionMarker, log, StringComparison.Ordinal);
        Assert.Contains(serverId, log, StringComparison.Ordinal);
        Assert.DoesNotContain(ClientCorrelationId, log, StringComparison.Ordinal);
        Assert.Contains("at ", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Throw_ApiInDevelopment_ReturnsProblemWithoutTheTrace()
    {
        // US-21 ❌7, lado de la API: ProblemDetails con el id que generó el servidor y sin
        // el detalle interno (RS-56). Las cabeceras anti-enmarcado van también en el error.
        var logs = new CollectingLoggerProvider();
        await using var host = await StartedHost.StartAsync(
            CryptoLabComponent.Api,
            logs,
            keysPath: null,
            map: MapThrow);
        using var client = Client(host.App);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/throw");
        request.Headers.TryAddWithoutValidation(CryptoLabHeaders.CorrelationHeaderName, ClientCorrelationId);

        var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        var serverId = response.Headers.GetValues(CryptoLabHeaders.CorrelationHeaderName).Single();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.NotEqual(ClientCorrelationId, serverId);
        Assert.Contains(serverId, body, StringComparison.Ordinal);
        Assert.Contains("correlationId", body, StringComparison.Ordinal);
        Assert.DoesNotContain(ClientCorrelationId, body, StringComparison.Ordinal);
        Assert.DoesNotContain(ExceptionMarker, body, StringComparison.Ordinal);
        AssertFraming(response);
        var log = string.Join('\n', logs.Messages);
        Assert.Contains(ExceptionMarker, log, StringComparison.Ordinal);
        Assert.Contains(serverId, log, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(CryptoLabComponent.Identity)]
    [InlineData(CryptoLabComponent.Web)]
    public async Task StaticAsset_IncludesFrameAncestorsAndDeny(CryptoLabComponent component)
    {
        // RS-54: un recurso estático real de la propia app también niega el enmarcado.
        using var keys = KeyDirectory();
        var logs = new CollectingLoggerProvider();
        await using var host = await StartedHost.StartAsync(component, logs, keys.Path);
        using var client = Client(host.App);

        var response = await client.GetAsync("/_framework/blazor.web.js");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertFraming(response);
    }

    [Theory]
    [InlineData(CryptoLabComponent.Identity)]
    [InlineData(CryptoLabComponent.Web)]
    public async Task Home_HasNoAbsoluteHttpSrcOrHref(CryptoLabComponent component)
    {
        // RNF-11: ningún src ni href de la página apunta a http(s). Bootstrap va en wwwroot.
        using var keys = KeyDirectory();
        var logs = new CollectingLoggerProvider();
        await using var host = await StartedHost.StartAsync(component, logs, keys.Path);
        using var client = Client(host.App);

        var body = await client.GetStringAsync("/");

        Assert.DoesNotMatch("""(?i)(?:src|href)\s*=\s*["']https?://""", body);
    }

    [Fact]
    public async Task InMemoryKeyRing_CookieRoundTripsAndDoesNotWriteKeys()
    {
        // El anillo en memoria cifra la cookie de autenticación y el arranque no deja un
        // key-*.xml en ~/.aspnet/DataProtection-Keys ni en LOCALAPPDATA (RS-57).
        var before = DataProtectionKeyFiles();
        using var keys = KeyDirectory();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        CryptoLabConfiguration.Apply(builder, CryptoLabConfiguration.Valid(keys.Path));
        builder.AddCryptoLab(CryptoLabComponent.Identity);
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        builder.AddCryptoLabDataProtection(CryptoLabComponent.Identity);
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
        using var handler = new HttpClientHandler { UseCookies = true, CookieContainer = new CookieContainer() };
        using var client = new HttpClient(handler) { BaseAddress = new Uri(app.Urls.First()) };

        var login = await client.GetAsync("/login");
        var me = await client.GetAsync("/me");

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal("ana", await me.Content.ReadAsStringAsync());
        Assert.Equal(before, DataProtectionKeyFiles());
    }

    [Fact]
    public void InMemoryKeyRing_SameRepositoryAndDifferentApplicationName_DoesNotUnprotect()
    {
        // El mismo anillo con dos SetApplicationName: la web no abre lo que cifró identidad.
        // Con el mismo nombre, sí. El aislamiento es el nombre, no una clave distinta.
        var repository = new MemoryXmlRepository();
        var identity = Provider(repository, CryptoLabComponent.Identity);
        var web = Provider(repository, CryptoLabComponent.Web);
        var identityAgain = Provider(repository, CryptoLabComponent.Identity);
        var plain = "dato"u8.ToArray();
        var payload = identity.CreateProtector("proposito").Protect(plain);

        Assert.Equal(plain, identityAgain.CreateProtector("proposito").Unprotect(payload));
        Assert.ThrowsAny<Exception>(() => web.CreateProtector("proposito").Unprotect(payload));
    }

    private static IDataProtectionProvider Provider(IXmlRepository repository, CryptoLabComponent component)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        CryptoLabDataProtection.AddInMemoryDataProtection(services, component, repository);
        return services.BuildServiceProvider().GetRequiredService<IDataProtectionProvider>();
    }

    private static void MapThrow(WebApplication app) =>
        app.MapGet("/throw", (HttpContext context) =>
        {
            _ = context;
            throw new InvalidOperationException(ExceptionMarker);
        });

    private static void AssertFraming(HttpResponseMessage response)
    {
        Assert.Equal(CryptoLabHeaders.ContentSecurityPolicy, response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal(CryptoLabHeaders.FrameOptions, response.Headers.GetValues("X-Frame-Options").Single());
    }

    private static Tool.TempDirectory KeyDirectory()
    {
        var temp = new Tool.TempDirectory();
        LabKeySamples.Write(temp.Path, CryptoLabStartup.MasterKeyFileName, LabKeySamples.NewKey());
        LabKeySamples.Write(temp.Path, CryptoLabStartup.PepperKeyFileName, LabKeySamples.NewKey());
        LabKeySamples.Write(temp.Path, CryptoLabStartup.WebClientSecretFileName, LabKeySamples.NewKey());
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
