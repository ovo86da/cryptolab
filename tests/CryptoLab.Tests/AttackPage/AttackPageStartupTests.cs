// Arranque de la página de ataque: el relay de passkey solo habla con el servidor de
// identidad del laboratorio (S02, H-10).
using CryptoLab.AttackPage;
using Microsoft.Extensions.Options;

namespace CryptoLab.Tests.AttackPage;

public class AttackPageStartupTests
{
    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("https://banco-real.example:7101")]
    [InlineData("https://localhost:7102")]
    [InlineData("http://localhost:7101")]
    [InlineData("https://127.0.0.1:7101")]
    [InlineData("https://localhost:7101/otra-ruta")]
    [InlineData("https://usuario@localhost:7101")]
    public async Task Start_WithAnotherIdentityOrigin_Fails(string origin)
    {
        // H-10: el relay pide challenges y reenvía respuestas de passkey a
        // AttackPage:IdentityOrigin. Si acepta cualquier URL https, la herramienta del
        // curso sirve de proxy de phishing contra un sitio real. Con un origen distinto de
        // https://localhost:7101 la página no arranca.
        await using var app = AttackPageHost.Create([], builder => Configure(builder, origin));

        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => app.StartAsync());
        Assert.Contains("https://localhost:7101", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://localhost:7101")]
    [InlineData("https://localhost:7101/")]
    public async Task Start_WithTheLabIdentityOrigin_Runs(string origin)
    {
        await using var app = AttackPageHost.Create([], builder => Configure(builder, origin));

        await app.StartAsync();
        await app.StopAsync();
    }

    private static void Configure(WebApplicationBuilder builder, string origin)
    {
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration["AttackPage:IdentityOrigin"] = origin;
    }
}
