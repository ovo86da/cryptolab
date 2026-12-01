// Web de CryptoLab: Blazor Web App que hace de BFF (ADR 0001). La sesión OIDC, la
// renovación y el cierre llegan en T17. La configuración, las cabeceras y el error
// genérico son los comunes (T03).
using CryptoLab.Common;
using CryptoLab.Web.Components;

namespace CryptoLab.Web;

/// <summary>Construye la web.</summary>
public static class CryptoLabWebHost
{
    /// <summary>
    /// Arma la aplicación. <paramref name="configure"/> lo usan las pruebas para cambiar
    /// la configuración antes de validar el arranque.
    /// </summary>
    public static WebApplication Create(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);
        builder.AddCryptoLab(CryptoLabComponent.Web);
        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents();
        builder.AddCryptoLabDataProtection(CryptoLabComponent.Web);

        var app = builder.Build();
        app.UseCryptoLab(CryptoLabComponent.Web);

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
        app.UseHttpsRedirection();
        app.UseAntiforgery();
        app.MapStaticAssets(StaticAssetsManifest());
        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode();
        return app;
    }

    /// <summary>
    /// El manifiesto junto al ensamblado, no el del proceso que hospeda las pruebas:
    /// <c>MapStaticAssets</c> si no, busca el del entry point (<c>testhost</c>).
    /// </summary>
    private static string StaticAssetsManifest()
    {
        var directory = Path.GetDirectoryName(typeof(CryptoLabWebHost).Assembly.Location)!;
        return Path.Combine(directory, "CryptoLab.Web.staticwebassets.endpoints.json");
    }
}
